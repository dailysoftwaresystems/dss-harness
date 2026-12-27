using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A person's disagreement with how one work item is being done: the step that plans an update judges their way before it
/// plans anything. One that holds is planned as any amendment; one that does not, or is not clear, changes nothing, the run
/// going on with the item as it is, and the person is asked whether it stays so - and what they decide is carried out against
/// the item as it then stands, once, whatever a crash cuts off. All over fake step runners and the run's real records in a
/// directory of their own.
/// </summary>
public sealed class FlowDisagreementTests
{
    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A planning block whose <c>planupdate</c> plans an update; rounds of work items, one round with none an update may add,
    /// each item built and then asked about at its <c>probe</c>; and the run's end, which <c>notes</c> begins.
    /// </summary>
    private const string Flow = """
        name: flow
        inputs:
          - name: request
        amend:
          input: request
          before: notes
          step: planning.planupdate
          judged: disagreement
          then: check
          scope: 'planning.plan.latest.scope'
          whenAddScope: rounds.items.build
          whenChangeScope: rounds.items.rebuild
          whenRemoveScope: rounds.items.withdraw
          maxAddedIterations: 0
        steps:
          - name: planning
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
            repeat:
              until: 'true'
              maxIterations: 1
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
                  - name: rebuild
                    type: reason
                    agent: builder
                    prompt: rebuild.md
                    outputs: out.json
                  - name: withdraw
                    type: reason
                    agent: builder
                    prompt: withdraw.md
                    outputs: out.json
                  - name: probe
                    type: pause
                    question: '{piece.kind}'
                    options: [go, stop]
                    dependsOn: [build]
          - name: notes
            type: orient
            dependsOn: [rounds]
          - name: send
            type: orient
            dependsOn: [notes]
        """;

    private static readonly FlowDisagreement WithOne = new("one", "rounds#1.items[0]");

    private const string TheirWay = "keep the rows in one map";

    private static WorkflowDefinition Parse(string text = Flow) => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    private static JsonObject Item(string name, string? title = null)
        => new()
        {
            ["name"] = name,
            ["title"] = title ?? $"The {name} item",
            ["ownedPaths"] = new JsonArray($"src/{name}/**"),
            ["classes"] = new JsonArray(),
            ["noClass"] = $"the {name} item decides nothing: it adds a file",
        };

    private static JsonObject Judged(string verdict, string why, string? shown = null)
        => new() { ["verdict"] = verdict, ["why"] = why, ["shown"] = shown is null ? new JsonArray() : new JsonArray(shown), ["keepDays"] = 0.5, ["mineDays"] = 2 };

    /// <summary>What the planning step answers where the person's way holds: the item changed to it.</summary>
    private static JsonObject Holding(string why = "a map keeps their order")
        => new()
        {
            ["items"] = new JsonArray(Item("one", "The one item, their way")),
            ["scope"] = new JsonArray(new JsonObject { ["kind"] = "changed", ["item"] = Item("one", "The one item, their way"), ["changed"] = "one map", ["keep"] = "", ["undo"] = "", ["instead"] = "" }),
            ["disagreement"] = Judged("holds", why),
        };

    /// <summary>What it answers where it turns the person's way down: no plan beside its judgement.</summary>
    private static JsonObject TurningDown(string verdict = "doesNotHold", string why = "two rows of one name would be one", string? shown = "src/one/Rows.cs:12")
        => new() { ["items"] = new JsonArray(), ["scope"] = new JsonArray(), ["disagreement"] = Judged(verdict, why, shown) };

    /// <summary>One run in a directory of its own, taken up from its records as often as a test asks.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly List<FlowRunRecords> _opened = [];
        private readonly WorkflowDefinition _definition;

        public Scene(string flow, params JsonObject[] planned)
            : this(Parse(flow), planned)
        {
        }

        public Scene(WorkflowDefinition definition, params JsonObject[] planned)
        {
            _definition = definition;
            Harness = new HarnessFactory();
            Layout = OrchestratorLayout.Of(new HarnessLayout(_temp.Path, _temp.Path), "r1");
            Runner = new Runner(planned);
        }

        public HarnessFactory Harness { get; }

        public OrchestratorLayout Layout { get; }

        public Runner Runner { get; }

        public IReadOnlyList<FlowUpdateEntry> Updates => Harness.OrchestrationStore.ReadSpeltUpdates(Layout)?.Updates ?? [];

        public IReadOnlyList<FlowQuestionEntry> Questions => Harness.OrchestrationStore.ReadSpeltQuestions(Layout)?.Questions ?? [];

        public FlowStepRecord Step(string instance) => Harness.OrchestrationStore.ReadSpeltFlow(Layout)!.Steps.Single(step => step.Instance == instance);

        /// <summary>An engine over the run: its first, or - once it has records - one that takes it up from the disk.</summary>
        public FlowCoordinator Begin(Func<IFlowRecords, IFlowRecords>? over = null)
        {
            var resume = _opened.Count == 0 ? null : new FlowResume(Harness.OrchestrationStore, Layout, Harness.FileSystem).Load(_definition, Harness.OrchestrationStore.ReadDefinition(Layout)!);
            _opened.ForEach(opened => opened.Dispose());
            var records = new FlowRunRecords(Harness.FileSystem, Harness.OrchestrationStore, Layout, FlowRunContext.Of("r1", _definition));
            _opened.Add(records);

            return TestAdvice.Coordinator(
                _definition,
                Runner,
                new RunnerFacts(),
                new JumpingClock(),
                inputs: new Dictionary<string, string> { ["request"] = "build the tool" },
                runName: "r1",
                records: over?.Invoke(records) ?? records,
                resume: resume,
                updates: () => Harness.OrchestrationStore.ReadFlowUpdates(Layout));
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            _opened.ForEach(opened => opened.Dispose());
            _temp.Dispose();
        }
    }

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>A runner whose planner gives one item and whose planning step answers each update in the order given.</summary>
    private sealed class Runner(IReadOnlyList<JsonObject> planned) : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly StepStarts _starts = new();
        private int _planned;

        public List<FlowStepRun> Runs { get; } = [];

        /// <summary>Held open at each planning of an update, where a test sets it.</summary>
        public StepStarts.Gate? Planning { get; set; }

        /// <summary>What a step answers in the place of what this runner would, where a test gives it one.</summary>
        public Func<FlowStepRun, FlowStepResult?>? Over { get; set; }

        /// <summary>The items the run's plan begins with.</summary>
        public string[] Items { get; set; } = ["one"];

        /// <summary>How often the planning step was run.</summary>
        public int Judgements => Runs.Count(run => run.Step.Name == "planupdate");

        public FlowStepRun Of(string spelling) => Runs.Last(run => run.Spelling == spelling);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Runs.Add(run);
            var (planning, instead) = (Planning, Over);

            _starts.Made(run.Spelling);

            if (run.Step.Name == "planupdate" && planning is { } held)
            {
                await held.Hand(cancellationToken).ConfigureAwait(false);
            }

            if (instead?.Invoke(run) is { } over)
            {
                return over;
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: run.Step.Name switch
            {
                "plan" => new JsonObject { ["items"] = new JsonArray([.. Items.Select(name => Item(name))]), ["scope"] = new JsonArray() },
                "planupdate" => planned[_planned++].DeepClone(),
                "item-check" => new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = ItemsOf(run) },
                _ => null,
            });
        }

        /// <summary>The list the check that opens a round answers: what plan updates owe it in the place of its own of one name.</summary>
        private static JsonArray ItemsOf(FlowStepRun run)
            => run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing && owing.ToNode() is JsonArray { Count: > 0 } owed
                ? (JsonArray)owed.DeepClone()
                : (JsonArray)run.Read["items"]!.ToNode()!.DeepClone();

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>("what I did");
    }

    private static void Disagree(FlowCoordinator coordinator, string words = TheirWay, FlowDisagreement? with = null)
        => Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver(words, "amend-orchestrator-request", out var problem, disagreement: with ?? WithOne), problem ?? "taken");

    private static readonly FlowStepResult Red = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red");

    /// <summary>What the item 'one' is titled in the plan <paramref name="planner"/>'s answer stands as; null where it holds none.</summary>
    private static string? PlanOf(Scene scene, string planner)
        => scene.Step(planner).Output!["items"]?[0]!["title"]!.GetValue<string>();

    /// <summary>Answers the item's probe, so it is over.</summary>
    private static void Go(FlowCoordinator coordinator)
        => Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Kind == "pause").Id, "go", null, out var refused), refused);

    private static FlowQuestion Asked(FlowCoordinator coordinator) => coordinator.OpenQuestions.Single(asked => asked.Kind == FlowQuestions.Disagreement);

    private static void Answer(FlowCoordinator coordinator, string answer, string? text = null)
        => Assert.True(coordinator.TryAnswer(Asked(coordinator).Id, answer, text, out var refused), refused);

    /// <summary>A run whose person's way was turned down while its item stood at its probe.</summary>
    private static async Task<FlowCoordinator> TurnedDownAsync(Scene scene, FlowDisagreement? with = null)
    {
        var coordinator = scene.Begin();
        _ = await coordinator.EndsAsync(Token);
        Disagree(coordinator, with: with);
        _ = await coordinator.EndsAsync(Token);
        return coordinator;
    }

    /// <summary>
    /// A way that holds is planned as any amendment: the plan checked, the item done again, nobody asked - and the update says
    /// what was judged. Red where the verdict is not taken, for the update then never goes on to its plan.
    /// </summary>
    [Fact]
    public async Task AWayThatHolds_IsPlannedAsAnyAmendment_AndNobodyIsAsked()
    {
        using var scene = new Scene(Flow, Holding());
        var coordinator = scene.Begin();
        _ = await coordinator.EndsAsync(Token);

        Disagree(coordinator);
        _ = await coordinator.EndsAsync(Token);

        var update = Assert.Single(scene.Updates);
        Assert.Equal(("done", "one", "rounds#1.items[0]", "holds", "a map keeps their order"), (update.State, update.Disagreement!.Item, update.Disagreement.Instance, update.Disagreement.Verdict, update.Disagreement.Why));
        Assert.Null(update.Disagreement.Question);
        Assert.Contains(scene.Runner.Runs, run => run.Step.Name == "rebuild");
        Assert.DoesNotContain(scene.Questions, asked => asked.Kind == FlowQuestions.Disagreement);
        Assert.Equal("on work item 'one': it holds: a map keeps their order.", update.Disagreement.Said());
    }

    /// <summary>
    /// A way turned down changes nothing of the plan: no check runs again and no item is done again, the hold ends and the run
    /// goes on, and the person is asked - told first that it does not hold or is not clear, why and by which place, with the
    /// item as it is recommended, what each way takes, and what goes on meanwhile. Kept, the run ends as it was going to.
    /// </summary>
    [Theory]
    [InlineData("doesNotHold", "src/one/Rows.cs:12", "Your way does not hold: two rows of one name would be one. Shown by src/one/Rows.cs:12.")]
    [InlineData("unclear", null, "Whether your way holds is not clear: two rows of one name would be one.")]
    public async Task AWayTurnedDown_ChangesNothing_AndThePersonIsAsked(string verdict, string? shown, string said)
    {
        using var scene = new Scene(Flow, TurningDown(verdict, shown: shown));
        var coordinator = await TurnedDownAsync(scene);

        var update = Assert.Single(scene.Updates);
        Assert.Equal(("refused", said, "q2"), (update.State, update.Why, update.Disagreement!.Question));
        Assert.Null(update.Then);
        Assert.Empty(update.ThePieces);
        Assert.Single(scene.Runner.Runs, run => run.Step.Name == "check");
        Assert.DoesNotContain(scene.Runner.Runs, run => run.Step.Name == "rebuild");

        var asked = scene.Questions.Single(question => question.Kind == FlowQuestions.Disagreement);
        Assert.Equal(("q2", "open", "how", "engine"), (asked.Id, asked.State, asked.Type, asked.RaisedBy!.Who));
        Assert.Equal($"{said}\nThe work item: 'one'.\nWhat you said: {TheirWay}.", asked.ProblemShown!.Happened);
        Assert.Equal(
            "'one' keeps its present way meanwhile, and the rest of the run goes on; only the run's end waits for your answer. Your way is taken against the item as it stands when you answer, built and folded work included.",
            asked.ProblemShown.Means);
        Assert.Equal([("keep", 0.5m), ("mine", 2m), ("abort", null), ("idea", null)], asked.Options.Select(option => (option.Answer, option.Days)));
        Assert.Equal(
            "your own words in the text: the step that plans an update weighs them against the code and the run's record, and the run goes on by the answer that carries them out, or asks again saying why they do not hold",
            asked.Options[^1].Does);
        Assert.StartsWith("your own words in the text: the run's advisor weighs them ", FlowAnswerDoes.Of("failure", FlowQuestions.Idea), StringComparison.Ordinal);
        Assert.Equal(("given", "keep", "two rows of one name would be one", 0.5m), (asked.Recommendation!.State, asked.Recommendation.Answer, asked.Recommendation.Why, asked.Recommendation.Days));

        Answer(coordinator, FlowQuestions.Keep);
        Go(coordinator);
        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Single(scene.Updates);
        Assert.Equal(1, scene.Runner.Judgements);
        Assert.Contains(scene.Runner.Runs, run => run.Spelling == "send");
    }

    /// <summary>
    /// Every step that reads the plan after a way was turned down reads it as it was, and the issues the judging met are kept:
    /// a planner's answer that holds no plan never empties the run's.
    /// </summary>
    [Fact]
    public async Task ThePlanAsItWas_IsWhatIsReadAfterAWayWasTurnedDown()
    {
        var turning = TurningDown();
        turning["preExisting"] = new JsonArray();
        using var scene = new Scene(Flow, turning);
        _ = await TurnedDownAsync(scene);

        var output = scene.Step("planning.planupdate").Output!;

        Assert.Equal("""["one"]""", new JsonArray([.. output["items"]!.AsArray().Select(item => item!["name"]!.DeepClone())]).ToJsonString());
        Assert.Equal("doesNotHold", output["disagreement"]!["verdict"]!.GetValue<string>());
        Assert.Empty(output["preExisting"]!.AsArray());
    }

    /// <summary>
    /// An open disagreement holds the run's end alone: with the item over, the step <c>amend.before</c> names waits for the
    /// answer, and so does all after it, the session ending paused on it.
    /// </summary>
    [Fact]
    public async Task ARunAtItsEnd_WaitsForTheAnswer()
    {
        using var scene = new Scene(Flow, TurningDown());
        var coordinator = await TurnedDownAsync(scene);

        Go(coordinator);
        var end = await coordinator.EndsAsync(Token);

        Assert.Equal((FlowRunStatus.Paused, "q2"), (end.Status, Assert.Single(end.OpenQuestions).Id));
        Assert.Equal("Done", scene.Step("rounds").State);
        Assert.Equal(("NotStarted", "the answer to q2"), (scene.Step("notes").State, Assert.Single(scene.Step("notes").WaitsOn)));

        // Taken up from its records, it waits as it did, and an answer lets it go.
        var resumed = scene.Begin();
        Answer(resumed, FlowQuestions.Keep);

        Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        Assert.Equal(1, scene.Runner.Judgements);
    }

    /// <summary>
    /// The person's way all the same is planned as an amendment given as they answer, against the item as it then stands:
    /// here over, with no round left and none an update may add, so a round of its own is opened for it and counts against
    /// nothing. The planning step is told what was said against it and may not turn it down again, and the report keeps that.
    /// </summary>
    [Fact]
    public async Task ThePersonsWayAllTheSame_IsCarriedOut_ThoughTheItemIsOver_AndTheRoundsAreSpent()
    {
        using var scene = new Scene(Flow, TurningDown(), Holding("they decided for it; two rows of one name would be one"));
        var coordinator = await TurnedDownAsync(scene);
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);

        // An amendment of the request is past the run's work items here.
        Assert.Equal(FlowHandedOver.Refused, coordinator.AmendmentHandedOver("something else", "amend-orchestrator-request", out var past));
        Assert.Contains("is past the work items of round 1 of 'rounds', the last it can run (1 by its own bound, and the 0 that amend.maxAddedIterations lets updates add)", past!, StringComparison.Ordinal);

        Answer(coordinator, FlowQuestions.Mine);
        _ = await coordinator.EndsAsync(Token);

        const string Against = "Your way does not hold: two rows of one name would be one. Shown by src/one/Rows.cs:12.";
        var update = scene.Updates[1];
        Assert.Equal(("done", TheirWay, "answer-orchestrator", "q2", Against, "rounds#2"), (update.State, update.Amendment, update.Through ?? "answer-orchestrator", update.Disagreement!.Question, update.Disagreement.Against, update.AddedIteration));
        Assert.Equal([("rounds#2.items[0].build", "rebuild")], scene.Runner.Runs.Where(run => run.Spelling.StartsWith("rounds#2.items", StringComparison.Ordinal)).Select(run => (run.Spelling, run.Step.Name)));
        Assert.Equal(
            $"on work item 'one', your way all the same, answered to 'q2': it holds: they decided for it; two rows of one name would be one. Against it: {Against}",
            update.Disagreement.Said());

        // Its answer is held to carrying the way out.
        var holds = scene.Runner.Runs.Last(run => run.Step.Name == "planupdate").AnswerHolds!;
        Assert.Equal(["disagreement turns down a way the person decided for: carry it out as they ask, with the verdict holds and what speaks against it in why"], holds(TurningDown()));
        Assert.Empty(holds(Holding()));

        Go(coordinator);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(2, scene.Runner.Judgements);
    }

    /// <summary>
    /// The person's way, and an idea of theirs, that nothing of the run would carry out - another answer ended the run over a
    /// step - is refused at the answer, saying why: nothing of it is recorded or judged, by this session or the next, and the
    /// question stands open as it did, taking the answer that changes nothing. Red where only the update they come to is
    /// weighed, for the question would then read answered and nothing would be done.
    /// </summary>
    [Fact]
    public async Task AnAnswerNothingWouldCarryOut_IsRefused_AndTheQuestionStaysOpen()
    {
        const string Over = "run 'r1' is over: 'beside+2' failed and an answer ended the run over it, which stands, so no session goes on past it and nothing would carry the change out. Start a run for the request";
        using var scene = new Scene(
            Flow + "\n  - name: beside\n    type: orient\n    onFailure: stop\n  - name: again\n    type: orient\n    on: {step: beside, outcome: failure}\n    maxVisits: 1\n    then: beside",
            TurningDown());
        scene.Runner.Over = run => run.Step.Name == "beside" ? Red : null;
        var coordinator = await TurnedDownAsync(scene);
        var before = scene.Questions.Single(asked => asked.Kind == FlowQuestions.Disagreement);

        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Kind == "visitBound").Id, "fail", null, out var refused), refused);
        _ = await coordinator.EndsAsync(Token);

        foreach (var engine in new[] { coordinator, null })
        {
            var asks = engine ?? scene.Begin();

            Assert.False(asks.TryAnswer(before.Id, FlowQuestions.Mine, null, out var mine));
            Assert.Equal(Over, mine);
            Assert.False(asks.TryAnswer(before.Id, FlowQuestions.Idea, "a list for each name then", out var idea));
            Assert.Equal(Over, idea);

            var stands = scene.Questions.Single(asked => asked.Kind == FlowQuestions.Disagreement);
            Assert.Equal(("open", 0, 0), (stands.State, stands.Answers.Count, stands.Ideas?.Count ?? 0));
            Assert.Equal(before.Recommendation, stands.Recommendation);
            Assert.Single(scene.Updates);
            coordinator = asks;
        }

        Answer(coordinator, FlowQuestions.Keep);

        Assert.Equal("answered", scene.Questions.Single(asked => asked.Kind == FlowQuestions.Disagreement).State);
        Assert.Equal(1, scene.Runner.Judgements);
    }

    /// <summary>An idea typed to the question is judged as the first way was, by the same step; one that holds becomes the person's answer, and its plan is carried out.</summary>
    [Fact]
    public async Task AnIdeaThatHolds_BecomesTheAnswer_AndIsCarriedOut()
    {
        using var scene = new Scene(Flow, TurningDown(), Holding("a list a name keeps both"));
        var coordinator = await TurnedDownAsync(scene);

        Answer(coordinator, FlowQuestions.Idea, "a list for each name then");
        _ = await coordinator.EndsAsync(Token);

        var question = scene.Questions.Single(asked => asked.Kind == FlowQuestions.Disagreement);
        var answer = Assert.Single(question.Answers);
        Assert.Equal(("answered", "mine", "a list for each name then", "a list a name keeps both"), (question.State, answer.Answer, answer.Idea, answer.Because));
        var update = scene.Updates[1];
        Assert.Equal(("done", "a list for each name then", 1, "holds"), (update.State, update.Amendment, update.Disagreement!.Idea, update.Disagreement.Verdict));
        Assert.Equal(2, scene.Updates.Count);
        Assert.Contains(scene.Runner.Runs, run => run.Step.Name == "rebuild");
    }

    /// <summary>
    /// An idea turned down leaves the question open as it stood - its recommendation, its answers and their days - saying of the
    /// idea why; the next one's judging is told it, and the plan stays what it was.
    /// </summary>
    [Fact]
    public async Task AnIdeaTurnedDown_IsSaidOnTheQuestion_WhichStandsAsItDid()
    {
        using var scene = new Scene(Flow, TurningDown(), TurningDown(why: "a list is walked for each row", shown: "src/one/Rows.cs:40"), TurningDown("unclear", "it names no type", null));
        var coordinator = await TurnedDownAsync(scene);
        var before = scene.Questions.Single(asked => asked.Kind == FlowQuestions.Disagreement);

        Answer(coordinator, FlowQuestions.Idea, "a list for each name then");
        _ = await coordinator.EndsAsync(Token);
        Answer(coordinator, FlowQuestions.Idea, "something else");
        _ = await coordinator.EndsAsync(Token);

        var question = scene.Questions.Single(asked => asked.Kind == FlowQuestions.Disagreement);
        Assert.Equal("open", question.State);
        Assert.Equal(before.Recommendation, question.Recommendation);
        Assert.Equal(before.Options, question.Options);
        Assert.Equal(
            [
                "your idea \"a list for each name then\" does not hold: a list is walked for each row (shown by src/one/Rows.cs:40)",
                "your idea \"something else\" is not clear: it names no type",
            ],
            question.Ideas!.Select(idea => idea.Said()));
        Assert.Equal(["refused", "refused", "refused"], scene.Updates.Select(update => update.State));
        Assert.DoesNotContain(scene.Runner.Runs, run => run.Step.Name == "rebuild");
        Assert.Equal(3, scene.Runner.Judgements);
    }

    /// <summary>An idea typed while the run is pausing is judged by no paused run: it waits on its question, and the session that goes on has it judged, once.</summary>
    [Fact]
    public async Task AnIdeaTypedAsTheRunPauses_IsJudgedByTheSessionThatGoesOn()
    {
        using var scene = new Scene(Flow, TurningDown(), TurningDown(why: "two maps drift apart"), TurningDown(why: "a list is walked for each row"));
        var coordinator = await TurnedDownAsync(scene);
        var question = Asked(coordinator).Id;
        scene.Runner.Planning = new StepStarts.Gate(scene.Runner.Starts);

        // The run works on another way of theirs as it is asked to pause.
        Disagree(coordinator, "two maps, then");
        var session = coordinator.RunAsync(Token);
        await scene.Runner.Starts.WaitAsync("planning.planupdate+2");
        coordinator.RequestPause("interrupt");
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync(question, FlowQuestions.Idea, "a list for each name then").WaitAsync(Bound, Token)).How);
        var paused = await session.WaitAsync(Bound, Token);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(FlowIdea.Waiting, Assert.Single(scene.Questions.Single(asked => asked.Id == question).Ideas!).State);
        Assert.Equal(("queued", "a list for each name then"), (scene.Updates[2].State, scene.Updates[2].Amendment));
        Assert.Equal(2, scene.Runner.Judgements);

        scene.Runner.Planning = null;
        _ = await scene.Begin().EndsAsync(Token);

        Assert.Equal(
            "your idea \"a list for each name then\" does not hold: a list is walked for each row (shown by src/one/Rows.cs:12)",
            Assert.Single(scene.Questions.Single(asked => asked.Id == question).Ideas!).Said());
        Assert.Equal([TheirWay, "two maps, then", "a list for each name then"], scene.Updates.Select(update => update.Amendment));
        Assert.Equal(["refused", "refused", "refused"], scene.Updates.Select(update => update.State));
    }

    /// <summary>An answer given while an idea is being judged settles the question: the idea is taken no further whatever is judged of it, and nothing it planned is placed.</summary>
    [Fact]
    public async Task AnAnswerGivenWhileAnIdeaIsJudged_OvertakesIt()
    {
        using var scene = new Scene(Flow, TurningDown(), Holding());
        var coordinator = await TurnedDownAsync(scene);
        var question = Asked(coordinator).Id;
        scene.Runner.Planning = new StepStarts.Gate(scene.Runner.Starts);

        Answer(coordinator, FlowQuestions.Idea, "a list for each name then");
        var session = coordinator.RunAsync(Token);
        await scene.Runner.Starts.WaitAsync("planning.planupdate+2");
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync(question, FlowQuestions.Keep).WaitAsync(Bound, Token)).How);
        scene.Runner.Planning.TrySetResult();
        _ = await session.WaitAsync(Bound, Token);

        var update = scene.Updates[1];
        Assert.Equal(("refused", "question 'q2' was settled by another answer before this idea was"), (update.State, update.Why));
        Assert.Equal(["keep"], scene.Questions.Single(asked => asked.Id == question).Answers.Select(answer => answer.Answer));
        Assert.DoesNotContain(scene.Runner.Runs, run => run.Step.Name == "rebuild");
        Assert.Single(scene.Runner.Runs, run => run.Step.Name == "check");

        // Nothing changed: what every step reads as the plan is the one the person kept, not the idea's.
        Assert.Equal("The one item", PlanOf(scene, "planning.planupdate+2"));
        Assert.Equal("holds", scene.Step("planning.planupdate+2").Output!["disagreement"]!["verdict"]!.GetValue<string>());
    }

    /// <summary>
    /// An idea that waits in the queue, behind another update, is settled too by an answer given meanwhile: it is refused at its
    /// turn, saying so, and never judged.
    /// </summary>
    [Fact]
    public async Task AnIdeaStillQueuedAsAnotherAnswerSettlesItsQuestion_IsNeverJudged()
    {
        using var scene = new Scene(Flow, TurningDown(), TurningDown(why: "two maps drift apart"));
        var coordinator = await TurnedDownAsync(scene);
        var question = Asked(coordinator).Id;
        scene.Runner.Planning = new StepStarts.Gate(scene.Runner.Starts);

        Disagree(coordinator, "two maps, then");
        var session = coordinator.RunAsync(Token);
        await scene.Runner.Starts.WaitAsync("planning.planupdate+2");
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync(question, FlowQuestions.Idea, "a list for each name then").WaitAsync(Bound, Token)).How);
        Assert.Equal("queued", scene.Updates[2].State);
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync(question, FlowQuestions.Keep).WaitAsync(Bound, Token)).How);
        scene.Runner.Planning.TrySetResult();
        _ = await session.WaitAsync(Bound, Token);

        Assert.Equal(("refused", $"question '{question}' was settled by another answer before this idea was"), (scene.Updates[2].State, scene.Updates[2].Why));
        Assert.Equal(2, scene.Runner.Judgements);
    }

    /// <summary>
    /// Updates are planned in the order given, whichever way each comes: an idea typed while the one before it is judged is
    /// planned after an amendment given before it, and before one given after it.
    /// </summary>
    /// <param name="ideaFirst">Whether the idea is typed before the amendment is given.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIdeaAndAnAmendment_ArePlannedInTheOrderGiven(bool ideaFirst)
    {
        var plain = Holding();
        plain["disagreement"] = null;
        var unclear = TurningDown("unclear", "it names no type", null);
        using var scene = new Scene(Flow, TurningDown(), TurningDown(why: "a list is walked for each row"), ideaFirst ? unclear : plain, ideaFirst ? plain : unclear);
        var coordinator = await TurnedDownAsync(scene);
        var question = Asked(coordinator).Id;
        scene.Runner.Planning = new StepStarts.Gate(scene.Runner.Starts);

        Answer(coordinator, FlowQuestions.Idea, "a list for each name then");
        var session = coordinator.RunAsync(Token);
        await scene.Runner.Starts.WaitAsync("planning.planupdate+2");

        foreach (var idea in new[] { ideaFirst, !ideaFirst })
        {
            Assert.Equal(FlowHandedOver.Taken, (idea
                ? await coordinator.OfferAnswerAsync(question, FlowQuestions.Idea, "something else").WaitAsync(Bound, Token)
                : await coordinator.OfferAmendmentAsync("say it in the notes too").WaitAsync(Bound, Token)).How);
        }

        scene.Runner.Planning.TrySetResult();
        scene.Runner.Planning = null;
        _ = await session.WaitAsync(Bound, Token);
        _ = await coordinator.EndsAsync(Token);

        (string?, string)[] later = [("say it in the notes too", "done"), ("something else", "refused")];
        Assert.Equal(
            [(TheirWay, "refused", "planning.planupdate"), ("a list for each name then", "refused", "planning.planupdate+2"), (later[ideaFirst ? 1 : 0].Item1, later[ideaFirst ? 1 : 0].Item2, "planning.planupdate+3"), (later[ideaFirst ? 0 : 1].Item1, later[ideaFirst ? 0 : 1].Item2, "planning.planupdate+4")],
            scene.Updates.Select(update => (update.Amendment, update.State, update.Step!)));
    }

    /// <summary>
    /// A planning step that goes on with no other's work is held to the same: with its way turned down it holds no plan where it
    /// had planned none, so what falls back to the first plan reads that, and the plan of its own visit before where it had one.
    /// </summary>
    [Fact]
    public async Task APlanningStepThatResumesNone_LeavesThePlanAsItWas()
    {
        var flow = Flow
            .Replace("        agent: planner\n        resume: plan\n        prompt: plan-update.md", "        agent: planner\n        prompt: plan-update.md", StringComparison.Ordinal)
            .Replace("'planning.plan.latest.", "'planning.planupdate.latest.", StringComparison.Ordinal)
            .Replace("'planning.planupdate.latest.items'", "'planning.planupdate.latest.items ?? planning.plan.items'", StringComparison.Ordinal)
            .Replace("- name: notes\n    type: orient", "- name: notes\n    type: pause\n    question: '{planning.planupdate.latest.items ?? planning.plan.items}'\n    options: [ok]", StringComparison.Ordinal);
        Assert.NotEqual(Flow.Length, flow.Length);
        using var first = new Scene(flow, TurningDown());
        var coordinator = await TurnedDownAsync(first);

        Assert.Null(PlanOf(first, "planning.planupdate"));
        Answer(coordinator, FlowQuestions.Keep);
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.Contains("The one item", Assert.Single(coordinator.OpenQuestions).Problem, StringComparison.Ordinal);

        using var second = new Scene(flow, Holding(), TurningDown());
        coordinator = await TurnedDownAsync(second);
        Disagree(coordinator, "two maps, then");
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal("doesNotHold", second.Step("planning.planupdate+2").Output!["disagreement"]!["verdict"]!.GetValue<string>());
        Assert.Equal("The one item, their way", PlanOf(second, "planning.planupdate+2"));
    }

    /// <summary>
    /// An update given up after its planning step ended done - its plan refused by the check it is held to - leaves the plan as
    /// it was, as its entry says, and a session that takes the run up as that is being written ends it for the same reason,
    /// planning nothing again.
    /// </summary>
    /// <param name="crashes">Whether the process ends once the entry says why, before the plan is put back.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateGivenUpOnceItWasPlanned_LeavesThePlanAsItWas(bool crashes)
    {
        const string Why = "'check' refused its plan, and nothing around its planning step 'planning.planupdate' plans it again: the request is recorded and no plan holds it";
        using var scene = new Scene(Flow, Holding());
        scene.Runner.Over = run => run.Spelling == "planning.check+2"
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = false, ["problems"] = new JsonArray("two items own one file"), ["items"] = new JsonArray() })
            : null;
        var coordinator = scene.Begin(crashes ? records => new CrashingRecords(records, updates => updates.Updates is [{ State: FlowUpdateStates.UnderWay, Why: not null }]) : null);
        _ = await coordinator.EndsAsync(Token);
        Disagree(coordinator);
        _ = await coordinator.EndsAsync(Token);

        if (crashes)
        {
            Assert.Equal((FlowUpdateStates.UnderWay, Why), (Assert.Single(scene.Updates).State, scene.Updates[0].Why));
            Assert.Equal("The one item, their way", PlanOf(scene, "planning.planupdate"));
            _ = await scene.Begin().EndsAsync(Token);
        }

        Assert.Equal((FlowUpdateStates.Failed, Why), (Assert.Single(scene.Updates).State, scene.Updates[0].Why));
        Assert.Equal("The one item", PlanOf(scene, "planning.planupdate"));
        Assert.Equal(1, scene.Runner.Judgements);
        Assert.DoesNotContain(scene.Runner.Runs, run => run.Step.Name == "rebuild");
    }

    /// <summary>
    /// A loop that judges the plan plans the update again in its next iteration, and ends over that plan where a person accepts
    /// it at its bound: given up then, the update leaves the plan as it was there too - in the answer that iteration's planner
    /// gave, in the outputs the ended loop read of it, and in what a step after it reads - whoever puts it back: the session
    /// that gave the update up, or the one that takes the run up after a crash, before any of it was written or once the
    /// visits were and the loop was not.
    /// </summary>
    /// <param name="crash">Where the process ends: once the entry says why, once the last visit is put back; null for nowhere.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("why")]
    [InlineData("visits")]
    public async Task APlanMadeInTheNextIteration_OfAnUpdateGivenUp_IsPutBackToo(string? crash)
    {
        // The planning is a workflow of its own, used in a loop that judges the plan, whose output says the items planned.
        var begins = Flow.IndexOf("  - name: planning\n", StringComparison.Ordinal);
        var steps = Flow.IndexOf("      - name: plan\n", StringComparison.Ordinal);
        var ends = Flow.IndexOf("  - name: rounds\n", StringComparison.Ordinal);
        var used = "name: planning\noutputs:\n  - name: planned\n    from: plan.latest.items\nsteps:\n" + Flow[steps..ends].Replace("'planning.plan.", "'plan.", StringComparison.Ordinal);
        var flow = (Flow[..begins] + "  - name: planning\n    use: ./planning/planning.yml\n    repeat:\n      until: 'check.ok'\n      maxIterations: 2\n" + Flow[ends..])
            .Replace("- name: notes\n    type: orient", "- name: notes\n    type: pause\n    question: '{planning.planned}'\n    options: [ok]", StringComparison.Ordinal);
        using var scene = new Scene(WorkflowResolver.Resolve(Parse(flow), "flow", path => path == "flow/planning/planning.yml" ? used : null).Definition, Holding());
        scene.Runner.Over = run => (run.Step.Name, run.Spelling) switch
        {
            ("check", var spelling) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = spelling == "planning#1.check", ["problems"] = new JsonArray(), ["items"] = new JsonArray() }),
            (_, "planning#2.plan") => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Holding()),
            _ => null,
        };
        var decided = false;
        var gathered = string.Empty;
        var coordinator = scene.Begin(records => new CrashingRecords(
            records,
            updates =>
            {
                if (!decided && updates.Updates is [{ State: FlowUpdateStates.UnderWay, Why: not null }])
                {
                    (decided, gathered) = (true, Gathered());
                    return crash == "why";
                }

                return false;
            },
            picksStep: (instance, _) => decided && crash == "visits" && instance == "planning#2.plan"));
        _ = await coordinator.EndsAsync(Token);
        Disagree(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Kind == "loopBound").Id, "accept", null, out var refused), refused);
        _ = await coordinator.EndsAsync(Token);

        // The loop had ended, and read its outputs over the plan of the update.
        Assert.Equal("The one item, their way", gathered);

        if (crash is not null)
        {
            Assert.Equal("The one item, their way", Gathered());
            coordinator = scene.Begin();
            _ = await coordinator.EndsAsync(Token);
        }

        Assert.Equal(FlowUpdateStates.Failed, Assert.Single(scene.Updates).State);
        Assert.Equal(("The one item", "The one item"), (PlanOf(scene, "planning#1.planupdate"), PlanOf(scene, "planning#2.plan")));
        Assert.Equal("The one item", Gathered());

        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        var read = Assert.Single(coordinator.OpenQuestions).Problem;
        Assert.Contains("The one item", read, StringComparison.Ordinal);
        Assert.DoesNotContain("their way", read, StringComparison.Ordinal);

        string Gathered() => string.Join('|', scene.Step("planning").Output!["planned"]!.AsArray().Select(item => item!["title"]!.GetValue<string>()));
    }

    /// <summary>
    /// The person's way all the same opens the round it needs where the loop stands on the question its bound asked, none of
    /// the rounds updates may add left: the loop goes on for it, and asks again at that round's end.
    /// </summary>
    [Fact]
    public async Task ThePersonsWay_OpensARound_WhereTheLoopAsksAtItsBound()
    {
        using var scene = new Scene(Flow.Replace("until: 'true'", "until: 'false'", StringComparison.Ordinal), TurningDown(), Holding());
        var coordinator = await TurnedDownAsync(scene);
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.Equal(["disagreement", "loopBound"], coordinator.OpenQuestions.Select(asked => asked.Kind).Order(StringComparer.Ordinal));

        Answer(coordinator, FlowQuestions.Mine);
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(("done", "rounds#2"), (scene.Updates[1].State, scene.Updates[1].AddedIteration));
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.Contains(scene.Runner.Runs, run => run.Spelling == "rounds#2.items[0].build" && run.Step.Name == "rebuild");
        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions, asked => asked.Kind == "loopBound").Id, "accept", null, out var refused), refused);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
    }

    /// <summary>The person's way all the same is given a round of its own where the work items have no loop around them and updates may add none.</summary>
    [Fact]
    public async Task ThePersonsWay_OpensARound_WhereNoLoopIsAroundTheItems()
    {
        using var scene = new Scene(Flow.Replace("    repeat:\n      until: 'true'\n      maxIterations: 1\n", string.Empty, StringComparison.Ordinal), TurningDown(), Holding());
        var coordinator = await TurnedDownAsync(scene, new FlowDisagreement("one", "rounds.items[0]"));
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.Equal(FlowHandedOver.Refused, coordinator.AmendmentHandedOver("something else", "amend-orchestrator-request", out _));

        Answer(coordinator, FlowQuestions.Mine);
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(("done", "rounds.items+2"), (scene.Updates[1].State, scene.Updates[1].AddedIteration));
        Go(coordinator);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Contains(scene.Runner.Runs, run => run.Step.Name == "rebuild");
    }

    /// <summary>Two ways turned down, of one work item or of two, are two questions, and the run's end waits for both: one answered leaves it waiting for the other.</summary>
    /// <param name="second">The item the second is of.</param>
    [Theory]
    [InlineData("one")]
    [InlineData("two")]
    public async Task TwoDisagreements_AreTwoQuestions_AndTheRunsEndWaitsForBoth(string second)
    {
        using var scene = new Scene(Flow, TurningDown(), TurningDown(why: "two maps drift apart"));
        scene.Runner.Items = second == "one" ? ["one"] : ["one", "two"];
        var coordinator = await TurnedDownAsync(scene);
        Disagree(coordinator, "two maps, then", new FlowDisagreement(second, second == "one" ? "rounds#1.items[0]" : "rounds#1.items[1]"));
        _ = await coordinator.EndsAsync(Token);

        foreach (var probe in coordinator.OpenQuestions.Where(asked => asked.Kind == "pause").ToList())
        {
            Assert.True(coordinator.TryAnswer(probe.Id, "go", null, out var refused), refused);
        }

        _ = await coordinator.EndsAsync(Token);
        var asked = coordinator.OpenQuestions.Select(question => question.Id).ToList();
        Assert.Equal(2, asked.Count);
        Assert.Equal([("one", asked[0]), (second, asked[1])], scene.Updates.Select(update => (update.Disagreement!.Item, update.Disagreement.Question!)));
        Assert.Equal(asked.Select(id => $"the answer to {id}"), scene.Step("notes").WaitsOn);

        Assert.True(coordinator.TryAnswer(asked[0], FlowQuestions.Keep, null, out var problem), problem);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal([$"the answer to {asked[1]}"], scene.Step("notes").WaitsOn);
        Assert.True(coordinator.TryAnswer(asked[1], FlowQuestions.Keep, null, out problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
    }

    /// <summary>A disagreement and an older issue nobody decided hold the run's end at once: whichever is decided first, it waits for the other alone.</summary>
    /// <param name="first">The kind answered first.</param>
    [Theory]
    [InlineData(FlowQuestions.Disagreement)]
    [InlineData(FlowQuestions.OlderIssue)]
    public async Task ADisagreementAndAnOlderIssue_EachHoldTheRunsEnd(string first)
    {
        using var scene = new Scene(
            Flow
                .Replace("prompt: build.md\n", "prompt: build.md\n            onPreExisting: triage\n", StringComparison.Ordinal)
                .Replace("- name: notes\n    type: orient", "- name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true", StringComparison.Ordinal)
                + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting",
            TurningDown());
        scene.Runner.Over = run => run.Step.Name switch
        {
            "build" => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [FlowPreExistingTests.Issue("a hole in the parser")]),
            "triage" => FlowPreExistingTests.AsksAbout(run.Issue!.Title),
            "notes" => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }),
            _ => null,
        };
        var coordinator = await TurnedDownAsync(scene);
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.Equal([FlowQuestions.Disagreement, FlowQuestions.OlderIssue], coordinator.OpenQuestions.Select(asked => asked.Kind).Order(StringComparer.Ordinal));

        var disagreement = Asked(coordinator).Id;
        Decide(first);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal([first == FlowQuestions.Disagreement ? FlowWaits.IssuesDecided : FlowWaits.Answer(disagreement)], scene.Step("notes").WaitsOn);
        Decide(coordinator.OpenQuestions.Single().Kind);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

        void Decide(string kind)
            => Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Kind == kind).Id, kind == FlowQuestions.Disagreement ? FlowQuestions.Keep : "ignore", null, out var refused), refused);
    }

    /// <summary>
    /// The step the run's end begins with, having run and waiting for its next attempt, has begun: an amendment is refused as
    /// it is once that step runs - by the engine, and by the run's records - and one it never began takes it.
    /// </summary>
    [Fact]
    public async Task AnAmendmentGivenAsTheRunsEndIsToBeTriedAgain_IsRefused()
    {
        using var scene = new Scene(Flow.Replace("- name: notes\n    type: orient", "- name: notes\n    type: orient\n    onFailure: pause", StringComparison.Ordinal).Replace("maxAddedIterations: 0", "maxAddedIterations: 5", StringComparison.Ordinal));
        scene.Runner.Over = run => run.Step.Name == "notes" ? Red : null;
        var coordinator = scene.Begin();
        _ = await coordinator.EndsAsync(Token);
        Go(coordinator);
        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", null, out var refused), refused);
        Assert.Equal("NotStarted", scene.Step("notes").State);

        const string Begun = "run 'r1' has started 'notes': what it built is being written down, and its plan is no longer changed. Start a run for the request once this one has ended";
        Assert.Equal(FlowHandedOver.Refused, coordinator.AmendmentHandedOver("one map", "amend-orchestrator-request", out var problem));
        Assert.Equal(Begun, problem);

        var flow = scene.Harness.OrchestrationStore.ReadFlow(scene.Layout)!;
        var definition = Parse(Flow.Replace("maxAddedIterations: 0", "maxAddedIterations: 5", StringComparison.Ordinal));
        Assert.Equal(Begun, FlowUpdateGates.Refused(flow.PlacedIn(definition), null, FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused((flow with { Steps = [.. flow.Steps.Select(step => step.StartedAt is not null && step.State == "NotStarted" ? step with { StartedAt = null } : step)] }).PlacedIn(definition), null, FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// Whatever a crash cuts off is made once by the session that takes the run up, and nothing judged is judged again: after
    /// the update says its question and before that is raised; after an answer and before the update it comes to; after an
    /// idea was judged and before its question was told.
    /// </summary>
    [Theory]
    [InlineData("asked")]
    [InlineData("answered")]
    [InlineData("judged")]
    public async Task WhatACrashCutsOff_IsMadeOnce_AndJudgedOnce(string point)
    {
        using var scene = new Scene(Flow, TurningDown(), point == "judged" ? TurningDown(why: "a list is walked for each row") : Holding());

        if (point == "asked")
        {
            var crashing = scene.Begin(records => new CrashingRecords(records, updates => updates.Updates is [{ State: "refused" }]));
            _ = await crashing.EndsAsync(Token);
            Disagree(crashing);
            _ = await crashing.EndsAsync(Token);
            Assert.DoesNotContain(scene.Questions, asked => asked.Kind == FlowQuestions.Disagreement);
        }
        else
        {
            _ = await TurnedDownAsync(scene);
            var crashing = scene.Begin(records => point == "answered"
                ? new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Any(asked => asked is { Kind: FlowQuestions.Disagreement, State: "answered" }))
                : new CrashingRecords(records, updates => updates.Updates is [_, { State: "refused" }]));
            Answer(crashing, point == "answered" ? FlowQuestions.Mine : FlowQuestions.Idea, point == "answered" ? null : "a list for each name then");
            _ = await crashing.EndsAsync(Token);
            Assert.Equal(point == "answered" ? 1 : 2, scene.Updates.Count);
        }

        var judged = point == "judged" ? 2 : 1;
        var asked = scene.Runner.Judgements;
        var resumed = scene.Begin();
        _ = await resumed.EndsAsync(Token);

        var question = scene.Questions.Single(raised => raised.Kind == FlowQuestions.Disagreement);

        switch (point)
        {
            case "asked":
                Assert.Equal(("q2", "open"), (question.Id, question.State));
                Assert.Equal(judged, scene.Runner.Judgements);
                break;
            case "judged":
                Assert.Equal(("open", FlowIdea.DoesNotHold), (question.State, Assert.Single(question.Ideas!).State));
                Assert.Equal(judged, scene.Runner.Judgements);
                break;
            default:
                // The engine that crashed went on in memory alone: what it judged is on no disk, so it is judged by this one.
                Assert.Equal(("answered", 2), (question.State, scene.Updates.Count));
                Assert.Equal(asked + 1, scene.Runner.Judgements);
                break;
        }

        // Taken up once more, nothing is made again: what is open is answered, and the run ends.
        var updates = scene.Updates.Count;
        var again = scene.Begin();
        Go(again);

        if (point != "answered")
        {
            Answer(again, FlowQuestions.Keep);
        }

        Assert.Equal(FlowRunStatus.Done, (await again.EndsAsync(Token)).Status);
        Assert.Equal(updates, scene.Updates.Count);
        Assert.Single(scene.Questions, raised => raised.Kind == FlowQuestions.Disagreement);
    }

    /// <summary>A workflow that names nothing that judges a disagreement plans it at once, as any amendment, its planning step told which item it is of.</summary>
    [Fact]
    public async Task AWorkflowThatJudgesNone_PlansItAsAnyAmendment()
    {
        var holding = Holding();
        _ = holding.Remove("disagreement");
        using var scene = new Scene(Flow.Replace("  judged: disagreement\n", string.Empty, StringComparison.Ordinal), holding);
        var coordinator = scene.Begin();
        _ = await coordinator.EndsAsync(Token);

        Disagree(coordinator);
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(("done", (string?)null), (scene.Updates[0].State, scene.Updates[0].Disagreement!.Verdict));
        Assert.Null(scene.Runner.Runs.Last(run => run.Step.Name == "planupdate").AnswerHolds);
        Assert.Contains(scene.Runner.Runs, run => run.Step.Name == "rebuild");
    }

    /// <summary>What a person's way comes to is read with the request under a line that names its work item, and one turned down is read by nothing.</summary>
    [Fact]
    public void AWayPlanned_IsReadWithTheRequest_NamingItsItem()
    {
        static FlowUpdateEntry Taken(string id, string state) => new(id, FlowUpdateCauses.Amendment, state, DateTimeOffset.UnixEpoch, Amendment: TheirWay, Why: "why", Disagreement: WithOne);

        Assert.Equal(
            $"build the tool\n\namended at {FlowTimeConverter.Written(DateTimeOffset.UnixEpoch)} for work item 'one':\n{TheirWay}",
            FlowAmendedInput.Of("build the tool", [Taken("u1", FlowUpdateStates.Refused), Taken("u2", FlowUpdateStates.Done)]).Whole());
    }

    /// <summary>An amendment of the whole request, given to a workflow that judges a disagreement, is held to no verdict and asks nobody.</summary>
    [Fact]
    public async Task AnAmendmentOfTheWholeRequest_IsJudgedByNothing()
    {
        var holding = Holding();
        holding["disagreement"] = null;
        using var scene = new Scene(Flow, holding);
        var coordinator = scene.Begin();
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("one map", "amend-orchestrator-request", out _));
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal("done", Assert.Single(scene.Updates).State);
        Assert.Null(scene.Updates[0].Disagreement);
        Assert.Null(scene.Runner.Runs.Last(run => run.Step.Name == "planupdate").AnswerHolds);
    }

    /// <summary>
    /// The door the planning step's answer passes: a judgement whole, or what is wrong with it, said as the step puts it right -
    /// and where the person's way holds, a piece of their item.
    /// </summary>
    [Fact]
    public async Task TheJudgement_IsHeldWhole_AtTheAnswer()
    {
        using var scene = new Scene(Flow, Holding());
        var coordinator = scene.Begin();
        _ = await coordinator.EndsAsync(Token);
        Disagree(coordinator);
        _ = await coordinator.EndsAsync(Token);
        var run = scene.Runner.Runs.Last(run => run.Step.Name == "planupdate");

        string Held(Action<JsonObject> change, JsonObject? of = null)
        {
            var answer = of ?? TurningDown();
            change(answer);
            return Assert.Single(run.AnswerHolds!(answer));
        }

        Assert.Empty(run.AnswerHolds!(TurningDown()));
        Assert.Empty(run.AnswerHolds(Holding()));
        Assert.True(run.AnswerTurnsDown!(TurningDown()));
        Assert.False(run.AnswerTurnsDown(Holding()));

        Assert.Equal("disagreement is empty, and the person disagrees with how 'one' is being done: say first whether their way holds", Held(answer => answer["disagreement"] = null));
        Assert.Equal("disagreement has the verdict 'maybe': it is one of holds, doesNotHold, unclear", Held(answer => answer["disagreement"]!["verdict"] = "maybe"));
        Assert.Equal("disagreement says no why", Held(answer => answer["disagreement"]!["why"] = " - "));
        Assert.Equal("disagreement says the person's way does not hold and shows it by no place: name each in shown, a file with its line or a record of the run", Held(answer => answer["disagreement"]!["shown"] = new JsonArray(" ")));
        Assert.Equal("disagreement says not what each way takes: keepDays and mineDays, in a person's working days, each more than none", Held(answer => answer["disagreement"]!["mineDays"] = null));
        Assert.Equal("disagreement does not stand: its estimate is 0 days, and work takes more than none", Held(answer => answer["disagreement"]!["keepDays"] = 0));
        Assert.Equal("disagreement says the person's way holds, and scope holds no piece of 'one': say what it changes there", Held(answer => answer["scope"] = new JsonArray(), Holding()));
    }

    /// <summary>A person's word counts against none of the rounds updates may add, and is refused by no count of them; every other gate stands.</summary>
    [Fact]
    public void ARoundAPersonDecidedFor_CountsAgainstNothing()
    {
        FlowUpdateEntry Added(string id, FlowDisagreement? held)
            => new(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Done, DateTimeOffset.UnixEpoch, Amendment: "a", AddedIteration: $"rounds#{id[1..]}", Disagreement: held);

        var file = FlowUpdatesFile.Begun("r1").Put([Added("u1", null), Added("u2", WithOne with { Question = "q1", Against = "why" }), Added("u3", WithOne with { Question = "q1", Idea = 1 }), Added("u4", WithOne)], OrchestrationKit.Spelt);

        Assert.Equal((2, 2, 4), (file.StandingCount(), file.ThePersonsCount(), file.Standing().Count));
        var added = FlowAddedRounds.Of(file.Updates);
        Assert.Equal((2, 2), (added.Standing, added.ThePersons));
    }

    /// <summary>What a record of a disagreement may not say, each refused by name.</summary>
    [Fact]
    public void ADisagreementThatDoesNotReadBack_IsSaid()
    {
        Assert.Null(WithOne.Problem());
        Assert.Equal("its disagreement names no work item", (WithOne with { Item = " " }).Problem());
        Assert.Equal("'x' is not a question's id", (WithOne with { Question = "x" }).Problem());
        Assert.Equal("its idea is none of a question's", (WithOne with { Idea = 1 }).Problem());
        Assert.Equal("it was decided for all the same, and says not what was said against it or in which question", (WithOne with { Against = "why" }).Problem());
        Assert.Equal("'maybe' is no verdict of a disagreement", (WithOne with { Verdict = "maybe" }).Problem());
        Assert.Equal("it says not why the person's way was turned down", (WithOne with { Verdict = FlowDisagreement.Unclear }).Problem());
        Assert.Equal(
            "it holds a disagreement, and it is no amendment",
            new FlowUpdateEntry("u1", FlowUpdateCauses.ChangedAnswer, FlowUpdateStates.Done, DateTimeOffset.UnixEpoch, Question: "q1", FromAnswer: "a", ToAnswer: "b", Disagreement: WithOne).Problem());
    }
}
