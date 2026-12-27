using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The engine's half of a reason step: the agent a step that names none is given - the engine's own read-only one,
/// named with its model before its record - the agent a step that goes on with another's work works as, the prompt
/// files read and filled where the step starts with each skill's name left for its runner, and the read-only agent
/// deleted once no step can go on with its work.
/// </summary>
public sealed class FlowReasonStepTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A runner that answers each step by its script, keeping every run it was asked.</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every run asked, in order.</summary>
        public List<FlowStepRun> Runs { get; } = [];

        public Runner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Runs.Add(run);
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            return Task.FromResult(script(run));
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>The deletions the engine asked for, as a test reads them.</summary>
    private sealed class Deletions
    {
        /// <summary>Every agent the engine asked to delete, in order.</summary>
        public List<string> Agents { get; } = [];

        /// <summary>What the deleter does with each agent before it answers deleted: nothing, save where a test makes it throw.</summary>
        public Func<string, Task>? Before { get; init; }

        public async Task<CommandOutcome> DeleteAsync(string run, string agent, CancellationToken cancellationToken)
        {
            Agents.Add(agent);

            if (Before is { } before)
            {
                await before(agent);
            }

            return new CommandOutcome(0, "deleted");
        }
    }

    /// <summary>
    /// The run's records as a test reads them: each change's kind in order and the standing the last one said - and, where a
    /// test says, a write that throws in its place, once, the first made once <see cref="When"/> holds.
    /// </summary>
    private sealed class Written : IFlowRecords
    {
        private readonly StepsOwed _owed = new();
        private bool _failed;

        /// <inheritdoc/>
        public bool Owes(string instance) => _owed.Owes(instance);

        /// <summary>Every change written, in order.</summary>
        public List<FlowChangeKind> Kinds { get; } = [];

        /// <summary>The run's standing as the last change wrote it.</summary>
        public FlowRunStatus? Status { get; private set; }

        /// <summary>What a write throws in its place, where a test says.</summary>
        public Exception? Fails { get; init; }

        /// <summary>From when a write throws <see cref="Fails"/>.</summary>
        public Func<bool> When { get; init; } = () => false;

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (Fails is { } failure && !_failed && When())
            {
                _failed = true;
                throw _owed.Refused(instance, failure);
            }

            _owed.Written(instance);
            Kinds.Add(kind);
            Status = snapshot.Status;
        }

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

    private static FlowCoordinator Coordinator(
        WorkflowDefinition definition,
        Runner runner,
        IReadOnlyDictionary<string, string>? models = null,
        Func<string?, string, string>? workflowFile = null,
        Deletions? deletions = null,
        IFlowRecords? records = null,
        Action? beforeTheDeletionsAreWaitedFor = null)
        => TestAdvice.Held(runner, (held, looks) => new(
            definition,
            held,
            new ConfiguredRunnerFacts(new HarnessConfig()),
            new JumpingClock(),
            inputs: null,
            records: records,
            runName: "r1",
            agentModels: definition.ModelsOf(models),
            workflowFile: workflowFile,
            deleteAgent: deletions is null ? null : (run, agent, token) => deletions.DeleteAsync(run, agent, token))
        {
            Looks = looks,
            BeforeTheDeletionsAreWaitedFor = beforeTheDeletionsAreWaitedFor,
        });

    /// <summary>
    /// A reason step that names no agent is given the engine's own read-only one - named a1, with the model resolved
    /// for it, both in its record before its runner is asked - and works in it.
    /// </summary>
    [Fact]
    public async Task AReasonStepThatNamesNoAgent_IsGivenTheEnginesOwnReadOnlyAgent()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
            """);
        var runner = new Runner();
        var coordinator = Coordinator(definition, runner, new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "model-one" });

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(new FlowMadeAgent("a1", "model-one"), runner.Runs.Single().Made);
        Assert.Equal("a1", runner.Runs.Single().WorksIn);
        Assert.Equal("a1", coordinator.Instances["plan"].Made);
    }

    /// <summary>A reason step that works in an agent (in) works in that create-agent's and makes none of its own.</summary>
    [Fact]
    public async Task AReasonStepThatNamesAnAgent_WorksInIt_AndMakesNoneOfItsOwn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: worker.md
              - name: think
                type: reason
                in: work
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [work]
            """);
        var runner = new Runner().On("work", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }));
        var coordinator = Coordinator(definition, runner);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var think = runner.Runs.Single(asked => asked.Step.Name == "think");
        Assert.Equal("a1", think.WorksIn);
        Assert.Null(think.Made);
        Assert.Null(coordinator.Instances["think"].Made);
    }

    /// <summary>
    /// A reason step that goes on with another's work (resume) works as that step's agent - the engine's own read-only
    /// one the resumed step was given - and makes none of its own.
    /// </summary>
    [Fact]
    public async Task AReasonStepThatGoesOnWithAnothersWork_WorksAsThatStepsAgent()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: check
                type: reason
                prompt: prompts/plan.md
                resume: plan
                resumePrompt: prompts/check.md
                outputs: schemas/check.schema.json
                dependsOn: [plan]
            """);
        var runner = new Runner();
        var coordinator = Coordinator(definition, runner);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("a1", runner.Runs.Single(asked => asked.Step.Name == "check").WorksIn);
        Assert.Null(coordinator.Instances["check"].Made);
    }

    /// <summary>
    /// A reason step's prompt file is read and filled where the step starts, every name but a skill's filled by the
    /// same roots an expression reads, and handed to its runner under prompt as pieces - the filled text, and each skill
    /// kept in its place for the runner to hand over - never as text to be read as a template again; and beside them the
    /// values it was filled with alone, which its context pack is seeded from, the template's own words none of them.
    /// </summary>
    [Fact]
    public async Task AReasonStepsPromptFile_IsReadAndFilledWhereTheStepStarts_SkillsLeftForItsRunner()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
            """);
        var runner = new Runner();
        var coordinator = Coordinator(
            definition,
            runner,
            workflowFile: (owner, named) => named == "prompts/plan.md" ? "Plan the work for run {run.name} with {skill.planning}." : throw new ArgumentException(named));

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var prompts = runner.Runs.Single().Prompts!;
        Assert.Equal(
            [(FlowTemplate.PieceKind.Text, "Plan the work for run r1 with "), (FlowTemplate.PieceKind.Placeholder, "skill.planning"), (FlowTemplate.PieceKind.Text, ".")],
            prompts["prompt"].Select(piece => (piece.Kind, piece.Text)));
        Assert.Equal("Plan the work for run r1 with {skill.planning}.", FlowTemplate.Joined(prompts["prompt"]));
        Assert.Equal(["r1"], runner.Runs.Single().PromptValues!["prompt"]);
        Assert.False(prompts.ContainsKey("resumePrompt"));
        Assert.False(runner.Runs.Single().Read?.ContainsKey("prompt") ?? false);
    }

    /// <summary>
    /// A reason step of a used workflow whose prompt reads <c>{input.item.classes}</c> is handed, under <c>classes</c>,
    /// the very classes its prompt shows - read through the use's own binding of <c>item</c>, here a member of the
    /// <c>forEach</c> item (<c>item: 'item.work'</c>), never the <c>forEach</c> item's own <c>classes</c> - so its pack is
    /// seeded from the classes the agent reads; a step whose prompt reads no classes is handed none.
    /// </summary>
    [Fact]
    public async Task AUsedReasonStepWhosePromptReadsTheItemsClasses_IsHandedTheClassesItsPromptShows()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/pipeline/pipeline.yml"] = """
                name: pipeline
                inputs:
                  - name: item
                    kind: value
                steps:
                  - name: implement
                    type: reason
                    prompt: prompts/implement.md
                    outputs: schemas/implement.json
                  - name: summarise
                    type: reason
                    prompt: prompts/summarise.md
                    outputs: schemas/implement.json
                    dependsOn: [implement]
                """,
        };
        var (definition, problems) = WorkflowResolver.Resolve(
            Parse("""
                name: flow
                steps:
                  - name: listing
                    type: orient
                  - name: items
                    use: ./pipeline/pipeline.yml
                    forEach: listing.list
                    dependsOn: [listing]
                    with:
                      item: 'item.work'
                """),
            "flow",
            path => files.GetValueOrDefault(path));

        Assert.Empty(problems);

        var work = JsonNode.Parse("""{"title": "the rate", "classes": [{"id": "C1", "home": {"path": "src/Rate.cs", "symbol": "Of"}, "sites": [{"path": "src/Old.cs", "symbol": "Rate"}]}]}""")!;
        var runner = new Runner().On("listing", _ => FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: new JsonObject { ["list"] = new JsonArray(new JsonObject { ["work"] = work.DeepClone(), ["classes"] = new JsonArray(new JsonObject { ["id"] = "NOT-THE-ITEMS" }) }) }));
        var end = await Coordinator(
            definition,
            runner,
            workflowFile: (owner, named) => named switch
            {
                "prompts/implement.md" => "Close the classes:\n{input.item.classes}\n",
                "prompts/summarise.md" => "Summarise {input.item.title}.\n",
                _ => throw new ArgumentException(named),
            }).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        var implement = runner.Runs.Single(asked => asked.Step.Name == "implement");

        Assert.Equal(work["classes"]!.ToJsonString(), implement.Read!["classes"].ToNode()!.ToJsonString());
        Assert.Contains(work["classes"]!.ToJsonString(), FlowTemplate.Joined(implement.Prompts!["prompt"]), StringComparison.Ordinal);
        Assert.False(runner.Runs.Single(asked => asked.Step.Name == "summarise").Read?.ContainsKey("classes") ?? false);
    }

    /// <summary>
    /// A resume prompt is read and filled in place of the step's own where the step goes on with another's work; the
    /// step that begins its own work is handed its own prompt, never the resumed one.
    /// </summary>
    [Fact]
    public async Task AResumePromptIsReadInPlaceOfTheStepsOwn_WhereTheStepGoesOnWithAnothersWork()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: check
                type: reason
                prompt: prompts/plan.md
                resume: plan
                resumePrompt: prompts/again.md
                outputs: schemas/again.schema.json
                dependsOn: [plan]
            """);
        var runner = new Runner();
        var end = await Coordinator(
            definition,
            runner,
            workflowFile: (owner, named) => named == "prompts/plan.md" ? "First attempt."
                : named == "prompts/again.md" ? "Going on with {run.name}."
                : throw new ArgumentException(named)).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("First attempt.", FlowTemplate.Joined(runner.Runs.Single(asked => asked.Step.Name == "plan").Prompts!["prompt"]));
        Assert.Equal("Going on with r1.", FlowTemplate.Joined(runner.Runs.Single(asked => asked.Step.Name == "check").Prompts!["resumePrompt"]));
    }

    /// <summary>
    /// A placeholder that names a step that left no output is filled with the sentence saying so and why, naming the step
    /// as the placeholder spells it - its members left out, and <c>previous.</c> before it where it reads the iteration
    /// before: in a loop's first iteration a <c>previous</c> read says there is none before it, never reading the
    /// iteration it is in, and in the next it says why the step left nothing in the iteration before.
    /// </summary>
    [Fact]
    public async Task APlaceholderOfAStepThatLeftNoOutput_NamesTheStepAsItIsSpelled_AndPreviousReadsTheIterationBefore()
    {
        var rounds = 0;
        var definition = Parse("""
            name: flow
            steps:
              - name: loop
                repeat:
                  until: think.done
                  maxIterations: 2
                steps:
                  - name: review
                    type: orient
                    when: 'false'
                  - name: think
                    type: reason
                    prompt: prompts/plan.md
                    resumePrompt: prompts/again.md
                    outputs: schemas/plan.schema.json
                    resume: think
                    dependsOn: [review]
            """);
        var runner = new Runner().On("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["done"] = ++rounds == 2 }));
        var end = await Coordinator(
            definition,
            runner,
            workflowFile: (owner, named) => named == "prompts/plan.md" ? "First."
                : named == "prompts/again.md" ? "{previous.review} | {previous.review.findings} | {review.findings}"
                : throw new ArgumentException(named)).EndsAsync(Token);

        const string Skipped = "skipped: its when read false";
        const string NoneBefore = "there is no iteration before this one";

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [
                $"(step 'previous.review' left no output: {NoneBefore}) | (step 'previous.review' left no output: {NoneBefore}) | (step 'review' left no output: {Skipped})",
                $"(step 'previous.review' left no output: {Skipped}) | (step 'previous.review' left no output: {Skipped}) | (step 'review' left no output: {Skipped})",
            ],
            runner.Runs.Where(asked => asked.Step.Name == "think").Select(asked => FlowTemplate.Joined(asked.Prompts!["resumePrompt"])));
    }

    /// <summary>
    /// The reason a step left no output is said by the state its newest visit stands in, every state a step stands in
    /// having its own - one owner, read off the engine's instance and off a step's record alike.
    /// </summary>
    [Fact]
    public void WhyAStepLeftNoOutput_IsSaidForEveryStateAStepStandsIn()
    {
        Assert.Equal("it has not run", FlowNoOutput.Why(state: null, passedOver: false, null, null, null));
        Assert.Equal(
            [
                "it has not ended",
                "it has not ended",
                "it ended done and wrote none",
                "skipped: its when read false",
                "it failed: a leg was red",
                "it has not ended",
                "it was stopped before it ended",
                "the run never reached it: its dependency failed",
            ],
            Enum.GetValues<FlowInstanceState>().Select(state => FlowNoOutput.Why(state, passedOver: false, skippedBecause: null, error: "a leg was red", notRunBecause: "its dependency failed")));
        Assert.Equal("it failed and was passed over: a leg was red", FlowNoOutput.Why(FlowInstanceState.Failed, passedOver: true, null, "a leg was red", null));
        Assert.Equal("(step 'codebase' left no output: it has not run)", FlowNoOutput.Sentence("codebase", FlowNoOutput.Why(record: null)));
    }

    /// <summary>
    /// A read-only agent no step goes on with is deleted when its step ends done and the run goes on; one a later step
    /// goes on with is kept until that step has ended, and then deleted.
    /// </summary>
    [Fact]
    public async Task AReadOnlyAgentIsDeletedWhenNoStepCanGoOnWithItsWork()
    {
        var alone = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
            """);
        var aloneDeletions = new Deletions();
        var end = await Coordinator(alone, new Runner(), deletions: aloneDeletions).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a1"], aloneDeletions.Agents);

        var resumed = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: check
                type: reason
                prompt: prompts/plan.md
                resume: plan
                resumePrompt: prompts/check.md
                outputs: schemas/check.schema.json
                dependsOn: [plan]
            """);
        var resumedDeletions = new Deletions();
        var endTwo = await Coordinator(resumed, new Runner(), deletions: resumedDeletions).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, endTwo.Status);
        Assert.Equal(["a1"], resumedDeletions.Agents);
    }

    /// <summary>
    /// A read-only agent is deleted once, however many later endings find its work over: each step's own agent is asked
    /// for deletion as its work ends, and never again.
    /// </summary>
    [Fact]
    public async Task AReadOnlyAgentIsDeletedOnce_HoweverManyEndingsFindItsWorkOver()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: two
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [one]
              - name: three
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [two]
            """);
        var deletions = new Deletions();

        var end = await Coordinator(definition, new Runner(), deletions: deletions).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a1", "a2", "a3"], deletions.Agents);
    }

    /// <summary>
    /// A place a read-only agent's deletion could not see past goes beside the session's end once its last record is
    /// written, which says how the run ended - the end standing, for its caller to say the place after it, ending 13 -
    /// never passed over as a failure of the deletion's, nor thrown over the end.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceAReadOnlyAgentsDeletionMeets_GoesBesideTheSessionsEnd_OnceItsLastRecordIsWritten()
    {
        var untold = Untold();
        var deletions = new Deletions
        {
            Before = async _ =>
            {
                await Task.Yield();
                throw untold;
            },
        };
        var records = new Written();
        var coordinator = Coordinator(Planned(), new Runner(), deletions: deletions, records: records);

        var end = await coordinator.EndsAsync(Token);

        Assert.Same(untold, end.MetOnTheWayOut);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a1"], deletions.Agents);
        Assert.Equal((FlowChangeKind.SessionEnded, FlowRunStatus.Done), (records.Kinds[^1], records.Status));
    }

    /// <summary>
    /// Every place the read-only agents' deletions could not see past goes beside the session's end once its last record is
    /// written, in the order met, each in the words of the refusal that carried it - never the first alone, a later
    /// deletion's dropped (FlowCoordinator.KeepOnTheWayOut, KnownCauses.Together). Red where only the first place the
    /// session's way out met is kept.
    /// </summary>
    [Fact]
    public async Task EveryPlaceTheDeletionsMet_GoesBesideTheSessionsEnd_InTheOrderMet()
    {
        var firstUntold = Untold();
        var secondUntold = new UntoldPathException("/repo/.orchestrators/r1/agents/a2/tree/x", "/repo/.orchestrators/r1/agents/a2/tree", "is a directory this process may not look in");
        var first = KnownCauses.RefusalOf(
            KnownCauses.PartWay(firstUntold, HarnessExit.Incomplete).Outcome("stopped part way"),
            "Agent 'a1' of 'r1' is not deleted yet: its tree could not be looked into");
        var second = KnownCauses.RefusalOf(
            KnownCauses.PartWay(secondUntold, HarnessExit.Incomplete).Outcome("stopped part way"),
            "Agent 'a2' of 'r1' is not deleted yet: its tree could not be looked into");
        var deletions = new Deletions { Before = agent => Task.FromException(agent == "a1" ? first : second) };
        var records = new Written();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: two
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [one]
            """);

        var end = await Coordinator(definition, new Runner(), deletions: deletions, records: records).EndsAsync(Token);
        var met = Assert.IsType<HarnessException>(end.MetOnTheWayOut);

        Assert.Equal(["a1", "a2"], deletions.Agents);
        Assert.Equal<Exception>([first, second], KnownCauses.EachKept(met));
        Assert.Same(firstUntold, KnownCauses.PlaceAmong(met));
        Assert.Equal((FlowChangeKind.SessionEnded, FlowRunStatus.Done), (records.Kinds[^1], records.Status));
    }

    /// <summary>
    /// A deletion under way as the run pauses is seen to before the session ends, as on every other end: the session waits
    /// for it, writes its last record - paused - and only then answers, the place the deletion could not see past beside
    /// its end.
    /// </summary>
    [Fact]
    public async Task ADeletionUnderWayAsTheRunPauses_IsSeenToBeforeTheSessionEnds_ThePlaceItMetBesideItsEnd()
    {
        var untold = Untold();
        var runner = new Runner();
        var gate = new StepStarts.Gate(runner.Starts);
        var waited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FlowCoordinator? coordinator = null;
        var deletions = new Deletions
        {
            Before = async _ =>
            {
                coordinator!.RequestPause("command");
                await gate.Hand();
                throw untold;
            },
        };
        var records = new Written();
        coordinator = Coordinator(Planned(), runner, deletions: deletions, records: records, beforeTheDeletionsAreWaitedFor: () => waited.TrySetResult());

        var session = coordinator.RunAsync(Token);
        await runner.Starts.Until(waited.Task, "the session's end never waited for the deletion under way");
        gate.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Same(untold, end.MetOnTheWayOut);
        Assert.Equal((FlowChangeKind.SessionEnded, FlowRunStatus.Paused), (records.Kinds[^1], records.Status));
    }

    /// <summary>
    /// Where a defect is already ending the session as a deletion meets a place it could not see past, neither hides the
    /// other: both are raised together, which ends the command as the defect it is (70), saying both.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceADeletionMeetsAsADefectEndsTheSession_IsRaisedBesideTheDefect_NeitherHidden()
    {
        var untold = Untold();
        var broke = new InvalidOperationException("the records broke");
        var deletions = new Deletions { Before = _ => throw untold };
        var records = new Written { Fails = broke, When = () => deletions.Agents.Count > 0 };
        var coordinator = Coordinator(Planned(), new Runner(), deletions: deletions, records: records);

        var both = await Assert.ThrowsAsync<AggregateException>(async () => await coordinator.EndsAsync(Token));
        var meaning = KnownCauses.Meaning(both);

        Assert.Equal<Exception>([broke, untold], both.InnerExceptions);
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
        Assert.Contains("the records broke", meaning.Message, StringComparison.Ordinal);
        Assert.Contains(untold.Message.TrimEnd('.'), meaning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where an end that is no defect is already ending the session - a write of its records failed, a failure of a file and
    /// no refusal of the run, which would keep its own code - as a read-only agent's deletion raises a refusal in words of
    /// its own that carries a place, neither hides the other: the end keeps its words, the place it carries makes the code a
    /// refusal's (13), and the refusal is said whole after them in the one sentence of an end and what was met
    /// beside it, its capital as it is - never spliced in mid-sentence - the place carried on.
    /// </summary>
    [Fact]
    public async Task ARefusalInWordsOfItsOwn_ADeletionRaisesAsAnotherEndEndsTheSession_IsSaidWholeAfterThatEnd_InOneSentence()
    {
        var untold = Untold();
        var refused = KnownCauses.RefusalOf(
            KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped part way"),
            "Agent 'a1' of 'r1' is not deleted yet: its tree could not be looked into");
        var deletions = new Deletions { Before = _ => throw refused };
        var records = new Written { Fails = new HarnessException(HarnessExit.FileFailed, "the run's records could not be written"), When = () => deletions.Agents.Count > 0 };
        var coordinator = Coordinator(Planned(), new Runner(), deletions: deletions, records: records);

        var said = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

        // A place among what ends the session ends it refused, whatever it was met beside (KnownCauses.MeaningAmong): the
        // end's words kept first, its code the place's.
        Assert.Equal(
            (HarnessExit.Refused, "the run's records could not be written. Then, met beside it: Agent 'a1' of 'r1' is not deleted yet: its tree could not be looked into."),
            (said.ExitCode, said.Message));
        Assert.Same(untold, said.Untold);
    }

    /// <summary>
    /// A defect a read-only agent's deletion raises past its deleter's own log stops nothing of the run as it goes, and is
    /// never dropped: raised as it came once the session's last record is written, which says how the run ended.
    /// </summary>
    [Fact]
    public async Task ADefectAReadOnlyAgentsDeletionRaises_IsRaisedOnceTheSessionsLastRecordIsWritten_NeverDropped()
    {
        var broke = new InvalidOperationException("the deleter broke");
        var deletions = new Deletions
        {
            Before = async _ =>
            {
                await Task.Yield();
                throw broke;
            },
        };
        var records = new Written();
        var coordinator = Coordinator(Planned(), new Runner(), deletions: deletions, records: records);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(broke, raised);
        Assert.Equal(["a1"], deletions.Agents);
        Assert.Equal((FlowChangeKind.SessionEnded, FlowRunStatus.Done), (records.Kinds[^1], records.Status));
    }

    /// <summary>
    /// Where a defect is already ending the session as a deletion raises a defect past its deleter's own log, neither hides
    /// the other: both are raised together, the session's first, which ends the command as the defect it is (70).
    /// </summary>
    [Fact]
    public async Task ADefectADeletionRaisesAsADefectEndsTheSession_IsRaisedBesideIt_NeitherHidden()
    {
        var broke = new InvalidOperationException("the deleter broke");
        var writes = new InvalidOperationException("the records broke");
        var deletions = new Deletions { Before = _ => throw broke };
        var records = new Written { Fails = writes, When = () => deletions.Agents.Count > 0 };
        var coordinator = Coordinator(Planned(), new Runner(), deletions: deletions, records: records);

        var both = await Assert.ThrowsAsync<AggregateException>(async () => await coordinator.EndsAsync(Token));
        var meaning = KnownCauses.Meaning(both);

        Assert.Equal<Exception>([writes, broke], both.InnerExceptions);
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
    }

    /// <summary>
    /// Where a defect is already ending the session, one agent's deletion met a place and another's raised a defect past its
    /// deleter's own log, all three are raised together once - the session's end, then the place, then the deletion's
    /// defect - none hiding another, the place carried on, ending the command as the defect it is (70). Red where any of
    /// them is dropped, or the three are raised out of the order met (FlowCoordinator.RunAsync, KnownCauses.Together).
    /// </summary>
    [Fact]
    public async Task AnEndAPlaceAndADeletionsDefect_AreRaisedTogetherOnce_InTheOrderMet()
    {
        var untold = Untold();
        var refused = KnownCauses.RefusalOf(
            KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped part way"),
            "Agent 'a1' of 'r1' is not deleted yet: its tree could not be looked into");
        var broke = new InvalidOperationException("the deleter broke");
        var writes = new InvalidOperationException("the records broke");
        var deletions = new Deletions { Before = agent => Task.FromException(agent == "a1" ? refused : broke) };
        var records = new Written { Fails = writes, When = () => deletions.Agents.Count > 1 };
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: two
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [one]
            """);
        var coordinator = Coordinator(definition, new Runner(), deletions: deletions, records: records);

        var all = await Assert.ThrowsAsync<AggregateException>(async () => await coordinator.EndsAsync(Token));
        var meaning = KnownCauses.Meaning(all);

        Assert.Equal(["a1", "a2"], deletions.Agents);
        Assert.Equal<Exception>([writes, refused, broke], KnownCauses.EachKept(all));
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
        Assert.Same(untold, KnownCauses.PlaceAmong(all));
    }

    /// <summary>
    /// A session that ends in order while two read-only agents' deletions each raise a defect past their deleter's own log
    /// and a third's meets a place raises every one once its last record is written - the defects in the order met, then
    /// the place - none dropped, ending the command as the defect it is (70), the place carried on. Red where the session's
    /// end in order raises its first kept failure alone (FlowCoordinator.RunAsync, KnownCauses.Together).
    /// </summary>
    [Fact]
    public async Task TwoDeletionsDefectsAndAPlace_OfASessionEndingInOrder_AreRaisedTogetherOnce_NoneDropped()
    {
        var untold = Untold();
        var refused = KnownCauses.RefusalOf(
            KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped part way"),
            "Agent 'a2' of 'r1' is not deleted yet: its tree could not be looked into");
        var first = new InvalidOperationException("the first deleter broke");
        var second = new InvalidOperationException("the second deleter broke");
        var deletions = new Deletions { Before = agent => Task.FromException(agent switch { "a1" => first, "a2" => refused, _ => second }) };
        var records = new Written();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: two
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [one]
              - name: three
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                dependsOn: [two]
            """);
        var coordinator = Coordinator(definition, new Runner(), deletions: deletions, records: records);

        var all = await Assert.ThrowsAsync<AggregateException>(async () => await coordinator.EndsAsync(Token));
        var meaning = KnownCauses.MeaningAmong(all);

        Assert.Equal(["a1", "a2", "a3"], deletions.Agents);
        Assert.Equal<Exception>([first, second, refused], KnownCauses.EachKept(all));
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
        Assert.Same(untold, KnownCauses.PlaceAmong(all));
        Assert.Equal((FlowChangeKind.SessionEnded, FlowRunStatus.Done), (records.Kinds[^1], records.Status));
    }

    /// <summary>One reason step, whose read-only agent's work is over once it ends done.</summary>
    private static WorkflowDefinition Planned()
        => Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
            """);

    /// <summary>A place inside the agent's tree the deletion could not see past.</summary>
    private static UntoldPathException Untold()
        => new("/repo/.orchestrators/r1/agents/a1/tree/x", "/repo/.orchestrators/r1/agents/a1/tree", "is a directory this process may not look in");

    /// <summary>
    /// A step whose done record meets a full disk begins no deletion of the read-only agent it worked in: the session ends
    /// on the disk's failure in its own code (16), its last record written, and the agent is left live for the run taken up,
    /// for what the deletion was begun for may not be on the disk. Red where a deletion is begun past a write that failed
    /// earlier in the change (FlowCoordinator.ReadOnlyAgentsOver's StartsNothing).
    /// </summary>
    [Fact]
    public async Task AStepWhoseDoneRecordMetAFullDisk_BeginsNoDeletionOfItsReadOnlyAgent()
    {
        var full = new IOException("There is not enough space on the disk.");
        FlowCoordinator? coordinator = null;
        var deletions = new Deletions();
        var records = new Written { Fails = full, When = () => coordinator!.Instances.GetValueOrDefault("plan") is { State: FlowInstanceState.Done } };
        coordinator = Coordinator(Planned(), new Runner(), deletions: deletions, records: records);

        var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

        Assert.Contains(full, KnownCauses.EachKept(raised));
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
        Assert.Empty(deletions.Agents);
        Assert.Equal(FlowChangeKind.SessionEnded, records.Kinds[^1]);
    }

    /// <summary>
    /// The agent a step of the recovery made, which its next visit would go on with, is kept to the end of the session, whichever
    /// way the run ended: the engine deletes it nowhere, and an end that is done, alone, names it, for its caller to delete once
    /// the run's records say so. An agent a create-agent step made, whose work a person may still want, is never named.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAgentARaisedStepMayGoOnWith_IsNamedByADoneEndAlone_AndDeletedByNoSession(bool done)
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  resume: diagnose
                  prompt: prompts/plan.md
                  outputs: schemas/plan.schema.json
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: builder
                type: create-agent
                agent: agents/implementer.md
              - name: last
                type: orient
                onFailure: stop
                dependsOn: [build, builder]
            """);
        var deletions = new Deletions();
        var built = 0;
        var runner = new Runner()
            .On("build", _ => ++built > 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"))
            .On("last", _ => done ? FlowStepResult.Ended(passed: true, HarnessExit.Success, "ok") : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));

        var end = await Coordinator(definition, runner, deletions: deletions).EndsAsync(Token);

        Assert.Equal(done ? FlowRunStatus.Done : FlowRunStatus.Failed, end.Status);

        var diagnostician = Assert.Single(runner.Runs, run => run.Step.Name == "diagnose").Made!.Name;

        Assert.Empty(deletions.Agents);
        Assert.Equal(done ? [diagnostician] : [], end.ReadOnlyAgents);
    }

    /// <summary>A step that fails keeps its agent live, for its work may yet be gone on with.</summary>
    [Fact]
    public async Task AReasonStepThatFails_KeepsItsAgentLive()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
            """);
        var deletions = new Deletions();
        var end = await Coordinator(definition, new Runner().On("plan", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed")), deletions: deletions).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Empty(deletions.Agents);
    }

    /// <summary>
    /// A step that resumes itself begins work of its own again, and is given the engine's read-only agent like one
    /// that resumes nothing: named, with its model, and working in it.
    /// </summary>
    [Fact]
    public async Task AStepThatResumesItself_IsGivenTheEnginesOwnAgent()
    {
        var rounds = 0;
        var definition = Parse("""
            name: flow
            steps:
              - name: loop
                repeat:
                  until: think.done
                  maxIterations: 2
                steps:
                  - name: think
                    type: reason
                    prompt: prompts/plan.md
                    resumePrompt: prompts/again.md
                    outputs: schemas/plan.schema.json
                    resume: think
            """);
        var runner = new Runner().On("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["done"] = ++rounds == 2 }));
        var coordinator = Coordinator(definition, runner, new Dictionary<string, string>(StringComparer.Ordinal) { ["loop.think"] = "model-one" });

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.All(runner.Runs, run => Assert.Equal(("a1", "model-one"), (run.Made!.Name, run.Made.Model)));
        Assert.All(runner.Runs, run => Assert.Equal("a1", run.WorksIn));
    }

    /// <summary>
    /// A chain of resumed work keeps its agent until the chain's last step has ended: the step that goes on with a
    /// resumer - two links from the maker - holds the agent as a direct resumer does, and the group it sat in settling
    /// is what deletes it.
    /// </summary>
    [Fact]
    public async Task AChainOfResumedWork_KeepsItsAgent_UntilTheChainsLastStepHasEnded()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: fix
                dependsOn: [plan]
                steps:
                  - name: check
                    type: reason
                    prompt: prompts/plan.md
                    resume: plan
                    outputs: schemas/check.schema.json
                  - name: mend
                    type: reason
                    prompt: prompts/plan.md
                    resume: check
                    outputs: schemas/mend.schema.json
                    dependsOn: [check]
            """);
        var deletions = new Deletions();
        var end = await Coordinator(definition, new Runner(), deletions: deletions).EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a1"], deletions.Agents);
    }

    /// <summary>A step that goes on with the work of one the flow never ran is never run itself, saying why - not failed as the engine's fault.</summary>
    [Fact]
    public async Task AStepThatGoesOnWithWorkThatNeverRan_IsNeverRun_SayingWhy()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                when: run.name == 'nobody'
              - name: check
                type: reason
                prompt: prompts/plan.md
                resume: plan
                outputs: schemas/check.schema.json
                dependsOn: [plan]
            """);
        var runner = new Runner();
        var coordinator = Coordinator(definition, runner);
        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.DoesNotContain(runner.Runs, asked => asked.Step.Name == "check");
        Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["check"].State);
        Assert.StartsWith("the step it goes on with never made an agent", coordinator.Instances["check"].NotRunBecause, StringComparison.Ordinal);
    }
}
