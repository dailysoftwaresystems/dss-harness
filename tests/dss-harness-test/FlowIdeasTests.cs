using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a person types to a question in their own words, weighed by the run's advisor before the run goes on by it; the type
/// each question has; the estimate its recommendation gives; and the quick win beside it, a workaround and never the solution.
/// </summary>
public sealed class FlowIdeasTests
{
    private const string Holds = "the step's log shows the turns ran out on the last file";

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDefinition Parse(string text) => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A flow whose one reason step reaches its turns first, which the run asks of.</summary>
    private static WorkflowDefinition Limited() => Parse("""
        name: flow
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
        """);

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>Answers each step by its script, and every other done, one held once its test lets it go, saying each start to its starts (<see cref="StepStarts"/>).</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);

        private readonly Dictionary<string, StepStarts.Gate> _held = new(StringComparer.Ordinal);

        public List<FlowStepRun> Runs { get; } = [];

        /// <summary>Holds every run of <paramref name="step"/> until the test opens what this gives.</summary>
        public StepStarts.Gate Hold(string step) => _held[step] = new(Starts);

        public Runner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <summary>Waits until <paramref name="name"/>, a step or an asking, has started (<see cref="StepStarts.WaitAsync(string)"/>).</summary>
        public RunWait<string> StartedAsync(string name) => Starts.WaitAsync(name);

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (Runs)
            {
                Runs.Add(run);
            }

            var gate = _held.GetValueOrDefault(run.Step.Name);
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => Done);

            Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            if (gate is not null)
            {
                await gate.Hand(cancellationToken);
            }

            return script(run);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private static FlowStepResult Done => FlowStepResult.Ended(passed: true, HarnessExit.Success);

    private static Runner AtItsTurnsFirst() => new Runner().On("think", run => run.Attempt == 1 ? FlowStepResult.AtLimit("turns", "12 turns") : Done);

    /// <summary>The advisor as a script: what it recommends, and what it says of each idea, in order; where a row waits on its askings, each is said to the run's starts as <c>asking 1</c>, <c>asking 2</c>.</summary>
    private sealed class Advisor(FlowAdvice recommends, params FlowAdvice[] ofIdeas) : IFlowAdvisorRunner
    {
        private int _ideas;

        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <summary>The starts of the run's runner, where a row waits on an asking.</summary>
        public StepStarts? Starts { get; init; }

        /// <summary>Where set, each asking for a recommendation is held on it.</summary>
        public StepStarts.Gate? RecommendsAfter { get; init; }

        /// <summary>Where set, each weighing of an idea is held on it.</summary>
        public StepStarts.Gate? WeighsAfter { get; init; }

        /// <inheritdoc/>
        public async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            int at;

            lock (Asked)
            {
                Asked.Add(call);
                at = Asked.Count;
            }

            Starts?.Made($"asking {at}");

            if ((call.Idea is null ? RecommendsAfter : WeighsAfter) is { } gate)
            {
                await gate.Hand(cancellationToken);
            }

            return (call.Idea is null ? recommends : ofIdeas[_ideas++]) with { Directory = $"steps/think/advice/{at}", Usd = 0.01, Tokens = 100 };
        }
    }

    private static FlowAdvice Recommends(string answer) => new(answer, "it is the better one", null);

    private static FlowAdvice Taken(string answer, string? text = null) => new(answer, Holds, text) { Idea = new(FlowIdea.Taken, []) };

    private static FlowAdvice Not(string why, params string[] shown) => new(null, why, null) { Idea = new(FlowIdea.DoesNotHold, shown) };

    private static FlowAdvice Unclear(string why) => new(null, why, null) { Idea = new(FlowIdea.Unclear, []) };

    private static FlowCoordinator Coordinator(WorkflowDefinition definition, Runner runner, IFlowAdvisorRunner advisor, IFlowRecords? records = null, FlowResumeState? resume = null, Func<FlowUpdatesFile?>? updates = null)
        => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, resume: resume, advisor: advisor, updates: updates);

    private static IEnumerable<string> Told(FlowQuestionEntry question)
        => QuestionsText.Of(File(question), new OrchestratorLayout("r1", Path.Combine(Path.GetTempPath(), "r1")));

    private static async Task<FlowQuestion> AskedAsync(FlowCoordinator coordinator)
    {
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        return coordinator.OpenQuestions.Single();
    }

    /// <summary>
    /// Words that hold, and that an answer carries out, are that answer from there: the run goes on by it, and the question
    /// keeps the person's words, the answer they became and why, in the record, the listing and the report alike.
    /// </summary>
    [Fact]
    public async Task AnIdeaThatHolds_IsTheAnswerThatCarriesItOut_AndTheRunGoesOn()
    {
        var advisor = new Advisor(Recommends("more"), Taken("retry"));
        var coordinator = Coordinator(Limited(), AtItsTurnsFirst(), advisor);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(("idea", true), (asked.Held[^1].Answer, asked.Held[^1].Text));
        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "start it over from nothing", out var problem), problem);
        Assert.Equal(("open", FlowIdea.Waiting), (asked.State, asked.Ideas.Single().State));

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(2, coordinator.Instances["think"].Attempt);

        var given = asked.Given.Single();
        Assert.Equal(
            ("retry", "idea", "start it over from nothing", Holds, "person"),
            (given.Answer, given.Chosen, given.Idea, given.Because, given.By));
        Assert.Equal((FlowIdea.Taken, "retry"), (asked.Ideas.Single().State, asked.Ideas.Single().Answer));
        Assert.Equal((1, "start it over from nothing"), (advisor.Asked[^1].Idea!.Place, advisor.Asked[^1].Idea!.Words));

        var entry = asked.ToEntry();
        Assert.Null(entry.Problem());
        Assert.Contains($"  answered by a person in their own words, \"start it over from nothing\", which became 'retry': {Holds}", Told(entry));
        Assert.Equal([("steps/think/advice/1", null), ("steps/think/advice/2", 1)], entry.Askings!.Select(asking => (asking.Advice, asking.Idea)));
    }

    /// <summary>
    /// Words something read contradicts leave the question open, asked again saying so with why and where that is shown, its
    /// recommendation, its answers and their estimates the very ones it had; a second idea is weighed by itself, its advisor
    /// told of the first, and goes on where it holds.
    /// </summary>
    [Fact]
    public async Task AnIdeaThatDoesNotHold_IsSaidSo_AndAskedAgainAsItStood_AndTheNextIsWeighedByItself()
    {
        var advisor = new Advisor(Recommends("more"), Not("the step has no cache to clear", "src/think.cs:12"), Taken("retry"));
        var coordinator = Coordinator(Limited(), AtItsTurnsFirst(), advisor);
        var asked = await AskedAsync(coordinator);
        var (recommendation, answers) = (asked.Recommendation, asked.Held);

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "clear its cache", out _));
        Assert.Same(asked, await AskedAsync(coordinator));

        Assert.Equal("open", asked.State);
        Assert.Same(recommendation, asked.Recommendation);
        Assert.Same(answers, asked.Held);
        Assert.Empty(asked.Given);
        Assert.Equal(
            [
                "question q1: your idea \"clear its cache\" does not hold: the step has no cache to clear (shown by src/think.cs:12)",
                $"question q1 (turnLimit, open), asked again: {asked.Problem}",
                "  recommended: 'more', it is the better one (by advisor)",
            ],
            Told(asked.ToEntry()).Take(3));

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "start over", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

        Assert.Equal([FlowIdea.DoesNotHold, FlowIdea.Taken], asked.Ideas.Select(idea => idea.State));
        Assert.Equal(["clear its cache"], advisor.Asked[^1].Idea!.Before.Select(before => before.Words));
        Assert.Equal(3, advisor.Asked.Count);
    }

    /// <summary>Words that fit no answer, or could be two, leave the question open as it stood, saying what is not clear; words that could not be weighed, saying why.</summary>
    [Fact]
    public async Task AnIdeaThatIsNotClear_OrNotWeighed_LeavesTheQuestionOpen_SayingWhy()
    {
        var advisor = new Advisor(Recommends("more"), Unclear("it could mean more turns or a new start"), new FlowAdvice(null, null, null, NotObtained: "the advisor failed past its 3 retries"));
        var coordinator = Coordinator(Limited(), AtItsTurnsFirst(), advisor);
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "go on", out _));
        _ = await AskedAsync(coordinator);
        Assert.Equal("your idea \"go on\" is not clear: it could mean more turns or a new start", asked.Ideas.Single().Said());

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "again", out _));
        _ = await AskedAsync(coordinator);
        Assert.Equal((FlowIdea.NotWeighed, "the advisor failed past its 3 retries"), (asked.Ideas[1].State, asked.Ideas[1].Why));
        Assert.Equal(("open", "more"), (asked.State, asked.Recommendation.Answer));
    }

    /// <summary>
    /// An idea the advisor says holds, with an answer the question does not take as it was given - one that takes a text with
    /// none, one with a text it takes none of, one it does not offer - is not weighed, saying so, and the question stays open.
    /// </summary>
    [Theory]
    [InlineData("revise", " ", "'revise' is an answer 'q1' takes with a text; give one")]
    [InlineData("approve", "at once", "'approve' is an answer 'q1' takes with no text; give none")]
    [InlineData("wait", null, "'wait' is not one of the answers 'q1' takes: approve, revise, abort, idea")]
    public async Task AnIdeaThatBecameNoAnswerTheQuestionTakes_LeavesItOpen_SayingWhy(string answer, string? text, string why)
    {
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: approval
                    type: pause
                    question: may it go ahead?
                    options: [approve, revise]
                    text: [revise]
                """),
            new Runner(),
            new Advisor(Recommends("approve"), Taken(answer, text)));
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "not the reader please", out _));
        Assert.Same(asked, await AskedAsync(coordinator));

        Assert.Equal((FlowIdea.NotWeighed, $"the advisor said it holds, and gave no answer the run can go on by: {why}"), (asked.Ideas.Single().State, asked.Ideas.Single().Why));
        Assert.Equal("open", asked.State);
        Assert.Empty(asked.Given);
    }

    /// <summary>
    /// A pause step whose option takes a text is answered in a person's words too: what they came to goes on with the text the
    /// words were read as, which the steps after it read as any answer's.
    /// </summary>
    [Fact]
    public async Task AnIdeaToAPause_BecomesTheOptionThatTakesItsText()
    {
        var advisor = new Advisor(Recommends("approve"), Taken("revise", "leave the reader alone"));
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: approval
                    type: pause
                    question: may it go ahead?
                    options: [approve, revise]
                    text: [revise]
                """),
            new Runner(),
            advisor);
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "not the reader please", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal("""{"answer":"revise","text":"leave the reader alone"}""", coordinator.Instances["approval"].Output!.ToJsonString());
    }

    /// <summary>An agent that asked is handed what the person's words became; and the words as they stand, where they could not be weighed.</summary>
    [Theory]
    [InlineData(true, "the left one, by the river")]
    [InlineData(false, "left, by the river")]
    public async Task AnIdeaToAnAgentsOwnQuestion_IsHandedToTheAgent(bool weighed, string told)
    {
        var advisor = new Advisor(Recommends("never"), weighed ? Taken("answer", told) : new FlowAdvice(null, null, null, NotObtained: "no model to run on"));
        var runner = new Runner().On("think", run => run.Answers.Count == 0 ? Asking(Way()) : Done);
        var coordinator = Coordinator(Asks(), runner, advisor);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(["decide", "abort", "idea"], asked.Held.Select(option => option.Answer));
        Assert.Empty(advisor.Asked);
        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "left, by the river", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

        var given = runner.Runs[^1].Answers.Single();
        Assert.Equal(("answer", told), (given.Answer, given.Text));
        Assert.Equal("left, by the river", asked.Given.Single().Idea);
        Assert.Contains(
            "What the person was asked, which their idea answers:\n\n"
                + "asked: which way?\n  two ways stand\n  - the left one\n  - the right one\n  recommended: 'the left one', it is shorter\n",
            FlowAdviceWords.After(advisor.Asked.Single()),
            StringComparison.Ordinal);
    }

    /// <summary>The questions a pause step shows are given to the advisor that weighs what a person typed to them, each whole, whatever the repository's own prompt says.</summary>
    [Fact]
    public async Task AnIdeaToTheQuestionsAPauseShows_IsWeighedWithEachOfThemWhole()
    {
        var advisor = new Advisor(Recommends("never"), Taken("continue", "the second one for both"));
        var runner = new Runner().On("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: System.Text.Json.Nodes.JsonNode.Parse(
            """
            {"stops":[
              {"question":"which key?","problem":"two keys stand","tried":"both","means":"the build","options":["the old key","the new key"],"recommended":1,"why":"it is known"},
              {"question":"which table?","problem":"two tables stand","tried":"both","means":"the data","options":["the old table","the new table"],"recommended":2,"why":"it is whole"}]}
            """)!.AsObject()));
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: blocked
                    type: pause
                    dependsOn: [think]
                    question: answer continue, with what you decide for each
                    questions: 'think.stops'
                    options: [continue]
                    text: [continue]
                """),
            runner,
            advisor);
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "the second one for both", out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

        Assert.Contains(
            "asked: which key?\n  two keys stand\n  - the old key\n  - the new key\n  recommended: 'the old key', it is known\n"
                + "asked: which table?\n  two tables stand\n  - the old table\n  - the new table\n  recommended: 'the new table', it is whole\n",
            FlowAdviceWords.After(advisor.Asked.Single()),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent's one question of whether one thing is done is answered yes or no, each as the agent wrote it, its days beside
    /// the yes; what it is handed is the choice in its own words.
    /// </summary>
    [Fact]
    public async Task AnAgentsYesNoQuestion_IsAnsweredYesOrNo()
    {
        var runner = new Runner().On("think", run => run.Answers.Count == 0
            ? Asking(Way() with { Type = FlowQuestions.YesNo, Options = ["yes: the old table is dropped", "no: it stays"], Recommended = "no: it stays", Days = 0.5m })
            : Done);
        var coordinator = Coordinator(Asks(), runner, new Advisor(Recommends("never")));
        var asked = await AskedAsync(coordinator);

        Assert.Equal(FlowQuestions.YesNo, asked.Type);
        Assert.Equal(
            ["asked: which way?", "  two ways stand", "  - yes: the old table is dropped (0.5 days of a person's work)", "  - no: it stays", "  recommended: 'no: it stays', it is shorter"],
            asked.AgentQuestions.Single().Said());
        Assert.Equal(
            ["yes: yes: the old table is dropped (0.5 days of a person's work)", "no: no: it stays"],
            asked.Held.Take(2).Select(option => option.Said()));
        Assert.True(coordinator.TryAnswer(asked.Id, "no", null, out _));
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(("answer", "no: it stays"), (runner.Runs[^1].Answers.Single().Answer, runner.Runs[^1].Answers.Single().Text));
        Assert.Equal(("answer", "no"), (asked.Given.Single().Answer, asked.Given.Single().Chosen));
    }

    /// <summary>
    /// An agent's several questions are answered together: what the agent recommended takes the sum of what each recommended
    /// choice does - a recommended no none, whatever its yes would - and the workaround is each one's own, or what is recommended
    /// where a question gives none; chosen, the agent is handed it, told that it is a workaround and what it leaves.
    /// </summary>
    [Fact]
    public async Task AnAgentsQuestions_TakeTheirDaysAndTheirWorkaroundTogether()
    {
        AgentQuestion[] questions =
        [
            Way() with { Days = 2, Workaround = new AgentWorkaround("go round", 0.5m, "the way stays shut") },
            Way() with { Question = "drop it?", Type = FlowQuestions.YesNo, Options = ["yes: it is dropped", "no: it stays"], Recommended = "no: it stays", Days = 4 },
            Way() with { Question = "which size?", Options = ["small", "large"], Recommended = "large", Days = 1 },
        ];
        var runner = new Runner().On("think", run => run.Answers.Count == 0
            ? FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "think", "the agent asked", FlowQuestions.OptionsOf("ask", step: null)) { AgentQuestions = questions })
            : Done);
        var coordinator = Coordinator(Asks(), runner, new Advisor(Recommends("never")));
        var asked = await AskedAsync(coordinator);

        Assert.Equal(["decide", "abort", "workaround", "idea"], asked.Held.Select(option => option.Answer));
        Assert.Equal(3m, asked.Held[0].Days);
        Assert.Equal(
            "workaround: a workaround, not a solution: For \"which way?\": go round. For \"drop it?\": no: it stays. For \"which size?\": large. 1.5 days of a person's work. It leaves unsolved: the way stays shut.",
            asked.Held[2].Said());

        Assert.True(coordinator.TryAnswer(asked.Id, "workaround", null, out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

        var given = runner.Runs[^1].Answers.Single();
        Assert.Equal(("answer", asked.Recommendation.Workaround!.Told()), (given.Answer, given.Text));
        Assert.Equal(("workaround", "the way stays shut."), (asked.Given.Single().Chosen, asked.Given.Single().Leaves));
    }

    /// <summary>
    /// A quick win a recommendation gives is an answer of its own, before the person's own idea, always said to be a workaround
    /// with its days and what it leaves; chosen, the run goes on by the answer that carries it out, told what it is, and the
    /// record and the report keep what it leaves unsolved.
    /// </summary>
    [Fact]
    public async Task AQuickWinChosen_IsCarriedOut_AndWhatItLeavesIsKept()
    {
        var quick = new FlowWorkaround("revise", "skip the slow check", 0.5m, "the check is still slow");
        var advisor = new Advisor(Recommends("approve") with { Days = 3, Workaround = quick });
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: approval
                    type: pause
                    question: the check is slow. How is it put right?
                    options: [approve, revise]
                    text: [revise]
                """),
            new Runner(),
            advisor);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(["approve", "revise", "abort", "workaround", "idea"], asked.Held.Select(option => option.Answer));
        Assert.Equal(["revise"], advisor.Asked.Single().Workarounds);
        Assert.Contains("  recommended: 'approve', it is the better one (3 days of a person's work) (by advisor)", Told(asked.ToEntry()));
        Assert.Contains(
            "  workaround: a workaround, not a solution: skip the slow check. 0.5 days of a person's work. It leaves unsolved: the check is still slow.",
            Told(asked.ToEntry()));

        Assert.True(coordinator.TryAnswer(asked.Id, "workaround", null, out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(quick.Told(), coordinator.Instances["approval"].Output!["text"]!.GetValue<string>());
        Assert.Equal(("revise", "workaround", "the check is still slow"), (asked.Given.Single().Answer, asked.Given.Single().Chosen, asked.Given.Single().Leaves));

        var layout = OrchestratorLayout.Of(new HarnessLayout("C:/r", "C:/r"), "r1");
        Assert.Contains(
            "a workaround was chosen for question q1 (pause), and leaves unsolved: the check is still slow",
            FlowReports.LeftForAPerson(layout, new FlowFile(1, "r1", "flow", "d", new Dictionary<string, string>(), "Done", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch), File(asked.ToEntry()), FlowEngineState.NoEngine));
    }

    /// <summary>No record recommends a workaround, and none is offered on a question of whether one thing is done, nor where no answer can carry one out.</summary>
    [Fact]
    public void AWorkaround_IsNeverRecommended_AndOfferedOnlyWhereAnAnswerCarriesItOut()
    {
        FlowQuestionOption[] held = [new("fix", "mends it", TextOptional: true, Days: 2), new("workaround", "hides it", Days: 1, Leaves: "the cause"), new("idea", "yours", Text: true)];
        FlowQuestionEntry Entry(string recommended) => new("q1", "open", FlowQuestions.OlderIssue, DateTimeOffset.UnixEpoch, [], held, [], Recommendation: new("given", recommended));

        Assert.Null(Entry("fix").Problem());
        Assert.Equal("it recommends 'workaround', which is a workaround", Entry("workaround").Problem());
        Assert.Empty(FlowQuestions.CarriesAWorkaround(FlowQuestions.OlderIssue, FlowQuestions.How, held));
        Assert.Empty(FlowQuestions.CarriesAWorkaround("turnLimit", FlowQuestions.How, FlowQuestions.HeldOptionsOf("turnLimit", null, FlowQuestions.OptionsOf("turnLimit", null))));
        Assert.Equal(["fix"], FlowQuestions.CarriesAWorkaround("recoveryBound", FlowQuestions.How, FlowQuestions.HeldOptionsOf("recoveryBound", null, FlowQuestions.OptionsOf("recoveryBound", null))));
        Assert.Equal("'fix': its estimate is 0 days, and work takes more than none", new FlowQuestionOption("fix", "mends it", Days: 0).Problem());
    }

    /// <summary>
    /// The answer a question already has is told by what the run carried out, whatever word it was given in: the answer an
    /// idea became, the workaround, and the yes of an agent's question, given again, change nothing; another does.
    /// </summary>
    [Fact]
    public void TheAnswerAQuestionAlreadyHas_IsToldByWhatTheRunCarriedOut()
    {
        static FlowQuestion Answered(FlowQuestion asked, string answer, string? text, FlowIdea? idea = null)
        {
            var taken = FlowAnswerTaken.Of(asked, answer, text, idea);
            asked.Give(new FlowAnswerEntry(taken.Answer, taken.Text, "person", Where: null, Chosen: taken.Chosen, Idea: taken.Idea?.Words, Leaves: taken.Leaves));
            return asked;
        }

        FlowQuestion Limit() => new("q1", "turnLimit", "think", "it stopped", ["retry", "more"]);
        FlowQuestion Pause() => new("q1", "pause", "gate", "how?", ["approve", "revise"])
        {
            Held = [new("approve", "go"), new("revise", "again", Text: true), new("idea", "yours", Text: true)],
            Recommendation = new("given", "approve", Workaround: new FlowWorkaround("revise", "skip the check", 1, "the check is slow")),
        };
        FlowQuestion Agents() => new("q1", "ask", "think", "the agent asked", ["decide"]) { Held = [new("yes", "yes: drop it"), new("no", "no: it stays"), new("idea", "yours", Text: true)] };

        Assert.Equal("'retry' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.ProblemOfAChange(Answered(Limit(), "retry", null, new FlowIdea("start over", DateTimeOffset.UnixEpoch)), "retry", null));
        Assert.Equal("'workaround' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.ProblemOfAChange(Answered(Pause(), "workaround", null), "workaround", null));
        Assert.Equal("'yes' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.ProblemOfAChange(Answered(Agents(), "yes", null), "yes", null));
        Assert.Equal("'revise' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.ProblemOfAChange(Answered(Pause(), "revise", "the reader"), "revise", "the reader"));

        Assert.Null(FlowAnswerRules.ProblemOfAChange(Answered(Limit(), "retry", null, new FlowIdea("start over", DateTimeOffset.UnixEpoch)), "more", null));
        Assert.Null(FlowAnswerRules.ProblemOfAChange(Answered(Pause(), "workaround", null), "revise", "the reader"));

        // A text an earlier release kept as it was typed is the same text given again, masked.
        Assert.Equal("'revise' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.ProblemOfAChange(Answered(Pause(), "revise", "use k-123"), "revise", "use ***", words => words.Replace("k-123", "***", StringComparison.Ordinal)));
        Assert.Null(FlowAnswerRules.ProblemOfAChange(Answered(Agents(), "yes", null), "no", null));
    }

    /// <summary>
    /// A changed answer keeps the word the person chose, in the update and in the question's record, and the step reads what
    /// it is carried out as; one that would stop the run is no change of an answer.
    /// </summary>
    [Theory]
    [InlineData("workaround", null, "revise", "workaround")]
    [InlineData("revise", "leave the reader", "revise", null)]
    public async Task AChangedAnswer_KeepsTheWordThePersonChose(string changed, string? text, string carried, string? chosen)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var quick = new FlowWorkaround("revise", "skip the slow check", 0.5m, "the check is still slow");
        var definition = Parse("""
                name: flow
                steps:
                  - name: approval
                    type: pause
                    question: how?
                    options: [approve, revise]
                    text: [revise]
                  - name: later
                    type: pause
                    dependsOn: [approval]
                    question: go on?
                    options: [go, stay]
                  - name: replan
                    type: orient
                """) with
        {
            Amend = new FlowAmend(Input: null, ChangedAnswerMinutes: 5, Before: null, Step: "replan", Then: null, Scope: "replan.scope", WhenAddScope: "later", WhenChangeScope: "later", WhenRemoveScope: "later", MaxAddedIterations: null),
        };
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = Coordinator(definition, new Runner(), new Advisor(Recommends("approve") with { Workaround = quick }), records);
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out var problem), problem);
        _ = await AskedAsync(coordinator);
        Assert.True(coordinator.TryChangeAnswer(changed, text, out problem, "front-end"), problem);

        var update = Assert.Single(harness.OrchestrationStore.ReadFlowUpdates(layout)!.Updates);
        Assert.Equal(("approve", changed, text), (update.FromAnswer, update.ToAnswer, update.Text));
        Assert.Equal((carried, chosen, text ?? quick.Told()), (asked.Given[^1].Answer, asked.Given[^1].Chosen, asked.Given[^1].Text));
        Assert.Equal(changed, asked.Given[^1].Shown);
        Assert.Equal(text is null ? quick.Leaves : null, asked.Given[^1].Leaves);
    }

    /// <summary>
    /// An answer is changed in the person's own words too: they are weighed first, the answer standing meanwhile, told that it
    /// was answered already and by what; words that hold change it as that answer given would, one update with the words, what
    /// they became and why; words that do not hold, or came to the answer it has, leave it standing and the question says why.
    /// </summary>
    [Fact]
    public async Task AnAnswerIsChangedInAPersonsOwnWords_OnceTheyHold_AndStandsWhereTheyDoNot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Changeable();
        var advisor = new Advisor(Recommends("approve"), Not("there is no reader", "src/a.cs:1"), Taken("approve"), Taken("revise", "leave the reader"));
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = Coordinator(definition, new Runner(), advisor, records);
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out var problem), problem);
        _ = await AskedAsync(coordinator);

        async Task<FlowIdea> ChangedByAsync(string words)
        {
            Assert.True(coordinator.TryChangeAnswer("idea", words, out var refused, "front-end"), refused);
            Assert.Equal((FlowIdea.Waiting, "approve", "approve"), (asked.Ideas[^1].State, asked.Ideas[^1].Changes, asked.Given[^1].Shown));
            _ = await AskedAsync(coordinator);
            return asked.Ideas[^1];
        }

        var not = await ChangedByAsync("not the reader");
        Assert.Equal("your idea \"not the reader\", to change the answer 'approve', does not hold: there is no reader (shown by src/a.cs:1)", not.Said());
        Assert.Contains("The person answered it 'approve' before, and the run goes on by that", FlowAdviceWords.After(advisor.Asked[^1]), StringComparison.Ordinal);

        var same = await ChangedByAsync("as it is");
        Assert.Equal((FlowIdea.NotTaken, "it is the answer 'q1' already has"), (same.State, same.Why));
        Assert.Equal(["approve"], asked.Given.Select(given => given.Answer));
        Assert.Empty(harness.OrchestrationStore.ReadFlowUpdates(layout)?.Updates ?? []);

        Assert.Equal(FlowIdea.Taken, (await ChangedByAsync("the reader stays")).State);
        var update = Assert.Single(harness.OrchestrationStore.ReadFlowUpdates(layout)!.Updates);
        Assert.Equal(("approve", "revise", "leave the reader", "the reader stays", Holds), (update.FromAnswer, update.ToAnswer, update.Text, update.Idea, update.Because));
        Assert.Equal(("revise", "idea", "the reader stays", Holds, "u1"), (asked.Given[^1].Answer, asked.Given[^1].Chosen, asked.Given[^1].Idea, asked.Given[^1].Because, asked.Given[^1].Update));
        Assert.NotNull(asked.Given[0].ReplacedAt);
        Assert.Equal("""{"answer":"revise","text":"leave the reader"}""", coordinator.Instances["approval+2"].Output!.ToJsonString());

        Assert.False(coordinator.TryChangeAnswer("idea", "once more", out problem));
        Assert.Equal(3, asked.Ideas.Count);
        Assert.EndsWith("a set is changed one time", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step given back to run by an answer, and ready, waits while the person's own words to change that answer are weighed -
    /// the advice of its own question, which it never works beside - and goes on by the answer once they do not hold. Red where
    /// an asking that begins does not ask again what holds the step that was ready before it (FlowCoordinator.HoldTheAdvice).
    /// </summary>
    [Fact]
    public async Task AStepAnAnswerGaveBack_WaitsWhileThePersonsWordsToChangeItAreWeighed()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: later
                type: pause
                dependsOn: [think]
                question: go on?
                options: [go, stay]
              - name: replan
                type: orient
            """) with
        {
            Amend = new FlowAmend(Input: null, ChangedAnswerMinutes: 5, Before: null, Step: "replan", Then: null, Scope: "replan.scope", WhenAddScope: "later", WhenChangeScope: "later", WhenRemoveScope: "later", MaxAddedIterations: null),
        };
        StepStarts.Gate? weighs = null;
        bool? besideTheWeighing = null;
        var waits = new List<string>();

        // The weighing ends as the step is left waiting for it - or, where nothing holds the step, as it starts beside it.
        var runner = new Runner().On("think", run =>
        {
            if (run.Attempt == 1)
            {
                return FlowStepResult.AtLimit("turns", "12 turns");
            }

            besideTheWeighing = weighs!.TrySetResult();
            return Done;
        });
        weighs = new(runner.Starts);
        var advisor = new Advisor(Recommends("more"), Not("it kept nothing")) { WeighsAfter = weighs };
        var changed = false;
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), advisor: advisor, leftWaiting: (instance, waitsOn) =>
        {
            if (changed && instance.Spelling == "think")
            {
                waits.Add(string.Join(", ", waitsOn));
                _ = weighs.TrySetResult();
            }
        });
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", null, out var problem), problem);
        Assert.True(coordinator.TryChangeAnswer("idea", "keep what it made", out problem), problem);
        changed = true;

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal([FlowWaits.Advice], waits);
        Assert.False(besideTheWeighing);
        Assert.Equal((2, FlowInstanceState.Done), (coordinator.Instances["think"].Attempt, coordinator.Instances["think"].State));
        Assert.Equal((FlowIdea.DoesNotHold, "retry"), (asked.Ideas.Single().State, asked.Given.Single().Answer));
    }

    /// <summary>An answer given with --again while words typed before it wait changes the answer at once: the words are said overtaken, and no advisor is asked of them.</summary>
    [Fact]
    public async Task AnAnswerGivenAgain_OvertakesTheWordsThatWaitToChangeIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Changeable();
        var advisor = new Advisor(Recommends("approve"));
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = Coordinator(definition, new Runner(), advisor, records);
        var asked = await AskedAsync(coordinator);
        Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out _));
        _ = await AskedAsync(coordinator);

        Assert.True(coordinator.TryChangeAnswer("idea", "the reader stays", out var problem), problem);
        Assert.True(coordinator.TryChangeAnswer("revise", "the reader", out problem), problem);
        _ = await AskedAsync(coordinator);

        Assert.Equal(FlowIdea.Overtaken, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions[0].Ideas!.Single().State);
        Assert.Equal(["approve", "revise"], asked.Given.Select(given => given.Shown));
        Assert.DoesNotContain(advisor.Asked, call => call.Idea is not null);
    }

    /// <summary>
    /// An idea typed to change an answer is on the disk before it is weighed: the session that takes the run up weighs it, once,
    /// and one whose update was written before the process ended, and its question's record not, is finished from the update.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIdeaToChangeAnAnswer_ASessionWasEndedOver_IsFinishedByTheNext(bool updated)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Changeable();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var coordinator = Coordinator(definition, new Runner(), new Advisor(Recommends("approve")), records);
            var asked = await AskedAsync(coordinator);
            Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out _));
            _ = await AskedAsync(coordinator);
            Assert.True(coordinator.TryChangeAnswer("idea", "the reader stays", out var problem), problem);
        }

        Assert.Equal(FlowIdea.Waiting, store.ReadFlowQuestions(layout)!.Questions[0].Ideas!.Single().State);

        if (updated)
        {
            store.WriteFlowUpdates(layout, new FlowUpdatesFile(1, "r1", DateTimeOffset.UnixEpoch,
                [new("u1", FlowUpdateCauses.ChangedAnswer, FlowUpdateStates.Done, DateTimeOffset.UnixEpoch, Question: "q1", FromAnswer: "approve", ToAnswer: "revise", Text: "leave the reader", Idea: "the reader stays", Because: Holds)]));
        }

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var advisor = new Advisor(Recommends("go"), Taken("revise", "leave the reader"));
            var resumed = Coordinator(definition, new Runner(), advisor, again, new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), () => store.ReadFlowUpdates(layout));

            if (updated)
            {
                // Nothing of the run goes on beside its open question, and no idea is owed: the session is its answer's.
                Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out var refused), refused);
                Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
            }
            else
            {
                _ = await AskedAsync(resumed);
            }

            Assert.Equal(updated ? 0 : 1, advisor.Asked.Count(call => call.Idea is not null));
        }

        var question = store.ReadFlowQuestions(layout)!.Questions[0];
        Assert.Equal((FlowIdea.Taken, "revise", "idea", "u1"), (question.Ideas!.Single().State, question.Answers[^1].Answer, question.Answers[^1].Chosen, question.Answers[^1].Update));
        Assert.Single(store.ReadFlowUpdates(layout)!.Updates);
    }

    /// <summary>
    /// A change of an answer a session was ended in the middle of is lost nowhere: its update is written before its question says
    /// what became of the words typed to change it, so the next session finishes it, whichever of the two writes was the last -
    /// words that held are taken and never weighed again, and words an answer overtook are overtaken.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AChangeCutBetweenItsTwoWrites_IsFinishedByTheNextSession(bool held, bool atTheQuestion)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Changeable();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var crashing = new CrashingRecords(
                records,
                updates => !atTheQuestion && updates.Updates.Count > 0,
                picksQuestions: questions => atTheQuestion && questions[0].Ideas is [{ State: FlowIdea.Taken or FlowIdea.Overtaken }]);
            var coordinator = Coordinator(definition, new Runner(), new Advisor(Recommends("approve"), Taken("revise", "leave the reader")), crashing);
            var asked = await AskedAsync(coordinator);
            Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out _));
            _ = await AskedAsync(coordinator);
            Assert.True(coordinator.TryChangeAnswer("idea", "the reader stays", out var problem), problem);

            if (held)
            {
                _ = await AskedAsync(coordinator);
            }
            else
            {
                Assert.True(coordinator.TryChangeAnswer("revise", "leave the reader", out problem), problem);
            }

            Assert.True(crashing.Ended);
        }

        Assert.Single(store.ReadFlowUpdates(layout)!.Updates);
        await FinishedAsync(harness, layout, definition);

        var question = store.ReadFlowQuestions(layout)!.Questions[0];
        Assert.Equal(
            (held ? FlowIdea.Taken : FlowIdea.Overtaken, "revise", "leave the reader", "u1"),
            (question.Ideas!.Single().State, question.Answers[^1].Answer, question.Answers[^1].Text, question.Answers[^1].Update));
    }

    /// <summary>
    /// Words that held, whose update the disk refused, are not said taken by any later write of the questions - another
    /// question's asking, deferred as the session ends, among them: they wait still, and the next session changes the answer.
    /// </summary>
    [Fact]
    public async Task AChangeWhoseUpdateTheDiskRefuses_LeavesItsWordsWaiting_WhateverWritesTheQuestionsAfter()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Changeable();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var runner = new Runner();
            var advisor = new HoldsTheRecommendationOf("q2", new Advisor(Recommends("approve"), Taken("revise", "leave the reader")), runner.Starts);
            var coordinator = Coordinator(definition, runner, advisor, new UpdatesRefused(records));
            var asked = await AskedAsync(coordinator);
            Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out _));
            var session = coordinator.RunAsync(Token);
            _ = await runner.StartedAsync("asking of q2");

            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync("q1", "idea", "the reader stays", again: true).WaitAsync(Bound, Token)).How);
            _ = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        }

        var questions = store.ReadFlowQuestions(layout)!.Questions;
        Assert.Equal("deferred", questions[1].Recommendation!.State);
        Assert.Equal((FlowIdea.Waiting, "approve"), (questions[0].Ideas!.Single().State, questions[0].Answers[^1].Answer));
        Assert.Empty(store.ReadFlowUpdates(layout)?.Updates ?? []);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var advisor = new Advisor(Recommends("go"), Taken("revise", "leave the reader"));
            _ = await AskedAsync(Coordinator(definition, new Runner(), advisor, again, new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), () => store.ReadFlowUpdates(layout)));
        }

        var idea = store.ReadFlowQuestions(layout)!.Questions[0].Ideas!.Single();
        Assert.Equal((FlowIdea.Taken, "revise"), (idea.State, store.ReadFlowQuestions(layout)!.Questions[0].Answers[^1].Answer));
        Assert.NotNull(idea.Advice);
    }

    /// <summary>An advisor whose recommendation of one question comes only as its asking is ended, that asking said to the run's starts and held on a hand no test opens.</summary>
    private sealed class HoldsTheRecommendationOf(string question, Advisor inner, StepStarts starts) : IFlowAdvisorRunner
    {
        private readonly StepStarts.Gate _never = new(starts);

        /// <inheritdoc/>
        public async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            if (call.QuestionId == question && call.Idea is null)
            {
                starts.Made($"asking of {question}");
                await _never.Hand(cancellationToken);
            }

            return await inner.AdviseAsync(call, cancellationToken);
        }
    }

    /// <summary>The run's records on a disk that refuses each write of its updates, and takes every other.</summary>
    private sealed class UpdatesRefused(IFlowRecords inner) : RecordsOver(inner)
    {
        /// <inheritdoc/>
        public override void Updates(FlowUpdatesFile updates)
        {
            if (updates.Updates.Count > 0)
            {
                throw new IOException("the disk refused the updates");
            }

            base.Updates(updates);
        }
    }

    /// <summary>
    /// Words a queued update holds are taken as the session that takes the run up reads them, the question having said nothing yet:
    /// they are never weighed a second time, and refused as changed already.
    /// </summary>
    [Fact]
    public async Task WordsAQueuedUpdateHolds_AreNotWeighedAgain()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Changeable();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var coordinator = Coordinator(definition, new Runner(), new Advisor(Recommends("approve")), records);
            var asked = await AskedAsync(coordinator);
            Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out _));
            _ = await AskedAsync(coordinator);
            Assert.True(coordinator.TryChangeAnswer("idea", "the reader stays", out var problem), problem);
        }

        store.WriteFlowUpdates(layout, new FlowUpdatesFile(1, "r1", DateTimeOffset.UnixEpoch,
            [new("u1", FlowUpdateCauses.ChangedAnswer, FlowUpdateStates.Queued, DateTimeOffset.UnixEpoch, Question: "q1", FromAnswer: "approve", ToAnswer: "revise", Text: "leave the reader", Idea: "the reader stays", Because: Holds)]));
        await FinishedAsync(harness, layout, definition);

        Assert.Equal((FlowIdea.Taken, "revise"), (store.ReadFlowQuestions(layout)!.Questions[0].Ideas!.Single().State, store.ReadFlowQuestions(layout)!.Questions[0].Ideas!.Single().Answer));
    }

    /// <summary>Goes on with the run of <paramref name="definition"/> a session was ended over, answering what it waits on: it ends done, and no words are weighed.</summary>
    private static async Task FinishedAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
    {
        var store = harness.OrchestrationStore;
        using var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition));
        var advisor = new Advisor(Recommends("go"));
        var resumed = Coordinator(definition, new Runner(), advisor, again, new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), () => store.ReadFlowUpdates(layout));

        Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out var refused), refused);
        Assert.Equal(FlowRunStatus.Done, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        Assert.DoesNotContain(advisor.Asked, call => call.Idea is not null);
    }

    /// <summary>
    /// A plan is what an open question is decided by, so it changes no answer: given with --again, or as what the person's words
    /// became, the answer stands and the refusal says so.
    /// </summary>
    [Fact]
    public async Task APlan_ChangesNoAnswer()
    {
        const string Stands = "'plan' leaves its question open, for a person to decide by the plan, and 'q1' is decided: the answer stands";
        var definition = Changeable("\n  - name: planner\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n");
        var coordinator = Coordinator(definition, new Runner(), new Advisor(Recommends("approve"), Taken("plan")));
        var asked = await AskedAsync(coordinator);

        Assert.Contains("plan", asked.Held.Select(option => option.Answer));
        Assert.True(coordinator.TryAnswer(asked.Id, "approve", null, out var problem), problem);
        _ = await AskedAsync(coordinator);

        Assert.False(coordinator.TryChangeAnswer("plan", null, out problem));
        Assert.Equal(Stands, problem);

        Assert.True(coordinator.TryChangeAnswer("idea", "plan it first", out problem), problem);
        _ = await AskedAsync(coordinator);
        Assert.Equal((FlowIdea.NotTaken, Stands), (asked.Ideas.Single().State, asked.Ideas.Single().Why));
        Assert.Equal(["approve"], asked.Given.Select(given => given.Shown));
    }

    /// <summary>A pause whose answer may be changed, and one after it that keeps the run paused.</summary>
    private static WorkflowDefinition Changeable(string more = "") => Parse("""
        name: flow
        steps:
          - name: approval
            type: pause
            question: how?
            options: [approve, revise]
            text: [revise]
          - name: later
            type: pause
            dependsOn: [approval]
            question: go on?
            options: [go, stay]
          - name: replan
            type: orient
        """ + more) with
    {
        Amend = new FlowAmend(Input: null, ChangedAnswerMinutes: 5, Before: null, Step: "replan", Then: null, Scope: "replan.scope", WhenAddScope: "later", WhenChangeScope: "later", WhenRemoveScope: "later", MaxAddedIterations: null),
    };

    /// <summary>A budget's no stops the run, which a changed answer never does: it is refused, naming the command that does, and the yes stands.</summary>
    [Fact]
    public async Task AChangedAnswerThatWouldStopTheRun_IsRefused()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: later
                type: pause
                dependsOn: [think]
                question: go on?
                options: [go, stay]
              - name: replan
                type: orient
            """) with
        {
            Amend = new FlowAmend(Input: null, ChangedAnswerMinutes: 5, Before: null, Step: "replan", Then: null, Scope: "replan.scope", WhenAddScope: "later", WhenChangeScope: "later", WhenRemoveScope: "later", MaxAddedIterations: null),
        };
        var runner = new Runner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            return Done;
        });
        var coordinator = Coordinator(definition, runner, new Advisor(Recommends("yes")));
        var asked = await AskedAsync(coordinator);

        Assert.Equal("runBudget", asked.Kind);
        Assert.True(coordinator.TryAnswer(asked.Id, "yes", null, out var problem), problem);
        _ = await AskedAsync(coordinator);

        Assert.False(coordinator.TryChangeAnswer("no", null, out problem));
        Assert.Equal("'no' would stop the run, and a changed answer does not: a run is ended by stop-orchestrator, and one that ended so is gone on with by resume-orchestrator", problem);
        Assert.Equal(["yes"], asked.Given.Select(given => given.Shown));
    }

    /// <summary>An abort settles nothing of its question: an idea that waits on it waits still, and is weighed as the run is gone on with.</summary>
    [Fact]
    public async Task AnAbort_LeavesAnIdeaThatWaits_ForTheNextSession()
    {
        var advisor = new Advisor(Recommends("more"), Taken("retry"));
        var coordinator = Coordinator(Limited(), AtItsTurnsFirst(), advisor);
        var asked = await AskedAsync(coordinator);

        Assert.True(coordinator.TryAnswer(asked.Id, "idea", "start it over", out _));
        Assert.True(coordinator.TryAnswer(asked.Id, "abort", null, out var problem), problem);
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(("open", FlowIdea.Waiting), (asked.State, asked.Ideas.Single().State));
        Assert.Single(advisor.Asked);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal((FlowIdea.Taken, "retry"), (asked.Ideas.Single().State, asked.Given[^1].Answer));
    }

    /// <summary>An idea typed while the run pauses is weighed once the pause is complete, never before, for no reason step is started under a pause.</summary>
    [Fact]
    public async Task AnIdeaTypedWhileTheRunPauses_IsWeighedOnceThePauseIsComplete()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: slow
                type: orient
            """);
        var advisor = new Advisor(Recommends("more"), Not("nothing was cached", "steps/think/result.json"));
        var runner = AtItsTurnsFirst();
        var slow = runner.Hold("slow");
        var given = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new FlowCoordinatorTests.Snapshots(runner.Starts)
        {
            Writing = (kind, _, _) => _ = kind == FlowChangeKind.Advised && given.TrySetResult(),
        };
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
        var session = coordinator.RunAsync(Token);
        await runner.StartedAsync("slow");
        await runner.Starts.Until(given.Task, "the recommendation was never given");
        var asked = coordinator.OpenQuestions.Single();
        Assert.Equal("given", asked.Recommendation.State);

        coordinator.RequestPause("command");
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "idea", "clear its cache"))).How);
        Assert.Equal(FlowIdea.Waiting, asked.Ideas.Single().State);
        Assert.Single(advisor.Asked);

        slow.SetResult();
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        Assert.Equal((2, FlowIdea.DoesNotHold), (advisor.Asked.Count, asked.Ideas.Single().State));
    }

    /// <summary>The document of a question names what was typed to it, what was said of that and what each asking cost, its type and its answers' forms, and what each answer was carried out as.</summary>
    [Fact]
    public void TheDocumentOfAQuestion_SaysItsIdeas_ItsAskings_AndWhatEachAnswerWasCarriedOutAs()
    {
        var entry = new FlowQuestionEntry(
            "q1", "answered", "recoveryBound", DateTimeOffset.UnixEpoch, [Way() with { Days = 2, Workaround = new AgentWorkaround("go round", 0.5m, "it stays shut") }],
            [new("mend", "mends it", TextOptional: true, Days: 2), new("workaround", "hides it", Days: 1, Leaves: "the cause"), new("idea", "yours", Text: true)],
            [new FlowAnswerRecord("mend", DateTimeOffset.UnixEpoch, "the reader", new FlowAnswerBy("person"), Chosen: "idea", Idea: "only the reader", Because: "it is the one at fault")],
            Recommendation: new("given", "mend", Days: 2),
            Type: FlowQuestions.How,
            Ideas: [new("clear it", DateTimeOffset.UnixEpoch, FlowIdea.DoesNotHold, Why: "no cache", Shown: ["src/a.cs:1"]), new("only the reader", DateTimeOffset.UnixEpoch, FlowIdea.Taken, Answer: "mend", Text: "the reader")],
            Askings: [new FlowAsking("steps/a/advice/1", 1, 0.01, 100)]);
        var said = Assert.Single(System.Text.Json.Nodes.JsonNode.Parse(FlowReports.Document(new FlowRunResult("Paused", "r1", "paused", [entry], [], [], [], [], null, 1, [])))!["questions"]!.AsArray())!.AsObject();

        Assert.Equal("how", said["type"]!.GetValue<string>());
        Assert.Equal(("which way?", "how", 2m, "go round"), (said["questions"]![0]!["question"]!.GetValue<string>(), said["questions"]![0]!["type"]!.GetValue<string>(), said["questions"]![0]!["days"]!.GetValue<decimal>(), said["questions"]![0]!["workaround"]!["does"]!.GetValue<string>()));
        Assert.Equal([(false, true), (false, false), (true, false)], said["options"]!.AsArray().Select(option => (option!["text"]!.GetValue<bool>(), option["textOptional"]!.GetValue<bool>())));
        Assert.Equal(["clear it doesNotHold no cache", "only the reader taken "], said["ideas"]!.AsArray().Select(idea => $"{idea!["words"]} {idea["state"]} {idea["why"]}"));
        Assert.Equal("src/a.cs:1", said["ideas"]![0]!["shown"]![0]!.GetValue<string>());
        Assert.Equal(("steps/a/advice/1", 1, 0.01, 100L), (said["askings"]![0]!["advice"]!.GetValue<string>(), said["askings"]![0]!["idea"]!.GetValue<int>(), said["askings"]![0]!["usd"]!.GetValue<double>(), said["askings"]![0]!["tokens"]!.GetValue<long>()));
        Assert.Equal(
            ("idea", "mend", "the reader", "only the reader", "it is the one at fault"),
            (said["answers"]![0]!["answer"]!.GetValue<string>(), said["answers"]![0]!["carriedOutAs"]!.GetValue<string>(), said["answers"]![0]!["text"]!.GetValue<string>(), said["answers"]![0]!["idea"]!.GetValue<string>(), said["answers"]![0]!["because"]!.GetValue<string>()));
    }

    /// <summary>Each kind's type: yes or no where one thing is done or not, and how to go on for every other; a pause step's as it says.</summary>
    [Fact]
    public void EachKindHasItsType()
    {
        string[] yesNo = [.. WorkflowValidator.QuestionKinds.Where(kind => kind != "pause" && FlowQuestions.TypeOf(kind, null, FlowQuestions.OptionsOf(kind, null)) == FlowQuestions.YesNo)];

        Assert.Equal(["openAgents", "runBudget", "compilerId"], yesNo);
        Assert.Equal(FlowQuestions.How, FlowQuestions.TypeOf("pause", new WorkflowStep { Name = "s" }, ["yes", "no"]));
        Assert.Equal(FlowQuestions.YesNo, FlowQuestions.TypeOf("pause", new WorkflowStep { Name = "s", QuestionType = "yesNo" }, ["yes", "no", "abort"]));
        Assert.Equal(
            "'more' is not one of the answers 'q1' takes: yes, no, idea",
            FlowAnswerRules.Problem("q1", FlowQuestions.HeldOptionsOf("runBudget", null, FlowQuestions.OptionsOf("runBudget", null)), "more", null));
        Assert.Null(
            FlowAnswerRules.Problem("q1", FlowQuestions.HeldOptionsOf("runBudget", null, FlowQuestions.OptionsOf("runBudget", null)), "idea", "wait", change: true));
        Assert.Equal((null, "idea", "yes"), (FlowAnswerRules.WordOf(null, " "), FlowAnswerRules.WordOf(null, "wait"), FlowAnswerRules.WordOf("yes", "wait")));
    }

    /// <summary>
    /// What a release up to 0.7.2 left of a run's questions is read in this release's words by whoever reads it: each question's
    /// answers, the one recommended, those it was given and its type; the changed answers of its updates; and the answers its
    /// inbox holds still. A word another kind takes to this day stands.
    /// </summary>
    [Fact]
    public void TheRecordsOfAnEarlierRelease_AreReadInTheWordsOfThisOne()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);

        FlowQuestionEntry Entry(string id, string kind, string recommended, string answered, params string[] options)
            => new(id, "open", kind, DateTimeOffset.UnixEpoch, [], [.. options.Select(option => new FlowQuestionOption(option, "as it was said"))], [new FlowAnswerRecord(answered, DateTimeOffset.UnixEpoch)], Recommendation: new("given", recommended));

        FlowUpdateEntry Changed(string id, string question, string from, string to)
            => new(id, FlowUpdateCauses.ChangedAnswer, FlowUpdateStates.Done, DateTimeOffset.UnixEpoch, Question: question, FromAnswer: from, ToAnswer: to);

        _ = EarlierRelease.KeepWhole(layout.QuestionsFile, new FlowQuestionsFile(1, "r1", DateTimeOffset.UnixEpoch,
        [
            Entry("q1", "runBudget", "abort", "more", "more", "abort"),
            Entry("q2", "openAgents", "retry", "stay", "retry", "stay", "abort"),
            Entry("q3", "turnLimit", "more", "retry", "retry", "more", "abort"),
            Entry("q4", "ask", "decide", "answer", "answer", "decide", "abort"),
            Entry("q5", "recoveryBound", "direct", "direct", "more", "direct", "abort"),
        ]));
        _ = EarlierRelease.KeepWhole(layout.UpdatesFile, new FlowUpdatesFile(1, "r1", DateTimeOffset.UnixEpoch, [Changed("u1", "q2", "stay", "retry"), Changed("u2", "q3", "more", "retry")]));
        System.IO.File.WriteAllText(layout.InboxFile, """
            {"schema":1,"answers":[
              {"id":"a","question":"q1","answer":"more","at":"2026-12-01 00:00:00"},
              {"id":"b","question":"q3","answer":"more","at":"2026-12-01 00:00:00"},
              {"id":"c","question":"q4","answer":"answer","at":"2026-12-01 00:00:00","text":"the left one"}]}
            """);

        Assert.Equal(
            [
                "runBudget yesNo: yes, no, idea; recommended no; answered yes",
                "openAgents yesNo: yes, no, abort, idea; recommended yes; answered no",
                "turnLimit how: retry, more, abort, idea; recommended more; answered retry",
                "ask how: decide, abort, idea; recommended decide; answered answer",
                "recoveryBound how: more, fix, abort, idea; recommended fix; answered fix",
            ],
            store.ReadFlowQuestions(layout)!.Questions.Select(question =>
                $"{question.Kind} {question.Type}: {string.Join(", ", question.Options.Select(option => option.Answer))}; recommended {question.Recommendation!.Answer}; answered {question.Answers.Single().Answer}"));
        Assert.Equal(["no to yes", "more to retry"], store.ReadFlowUpdates(layout)!.Updates.Select(update => $"{update.FromAnswer} to {update.ToAnswer}"));
        Assert.Equal(["yes", "more", "idea"], store.ReadInbox(layout)!.Answers.Select(answer => answer.Answer));

        // An update taken over that document turns the log it makes too.
        _ = store.AddUpdate(layout, DateTimeOffset.UnixEpoch, id => new(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, DateTimeOffset.UnixEpoch, Amendment: "only the parser"));
        Assert.False(System.IO.File.Exists(OrchestratorLayout.EarlierFileOf(layout.UpdatesFile)));
        Assert.Equal(["no to yes", "more to retry", " to "], store.ReadFlowUpdates(layout)!.Updates.Select(update => $"{update.FromAnswer} to {update.ToAnswer}"));
    }

    /// <summary>An idea typed while the recommendation is sought is weighed once that is given, which it is told; any other answer meanwhile settles the question, and the idea is said overtaken.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIdeaTypedWhileTheRecommendationIsSought_WaitsForIt(bool overtaken)
    {
        var runner = AtItsTurnsFirst();
        var recommended = new StepStarts.Gate(runner.Starts);
        var advisor = new Advisor(Recommends("more"), Taken("retry")) { Starts = runner.Starts, RecommendsAfter = recommended };
        var coordinator = TestAdvice.Coordinator(Limited(), runner, new RunnerFacts(), advisor: advisor);
        var session = coordinator.RunAsync(Token);
        await runner.StartedAsync("asking 1");
        var asked = coordinator.OpenQuestions.Single();

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "idea", "start it over", inbox: "i1"))).How);
        Assert.Single(advisor.Asked);

        if (overtaken)
        {
            _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "retry"));
        }

        recommended.SetResult();
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);

        Assert.Equal(overtaken ? FlowIdea.Overtaken : FlowIdea.Taken, asked.Ideas.Single().State);
        Assert.Equal(overtaken ? 1 : 2, advisor.Asked.Count);

        if (!overtaken)
        {
            Assert.Equal("more", advisor.Asked[1].Idea!.Recommendation.Answer);
        }

        Assert.Equal(["i1"], asked.ToEntry().Inboxes);
    }

    /// <summary>
    /// The person's words are in the run's records before the advisor is asked of them: a session ended while it weighs them
    /// leaves the idea to wait, and the session that takes the run up weighs it, once, and goes on by what it became.
    /// </summary>
    [Fact]
    public async Task AnIdeaASessionWasEndedOver_IsWeighedByTheNext()
    {
        using var temp = new TempDirectory();
        var definition = Limited();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        FlowQuestionEntry Asked() => harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Single();

        using (var records = Records())
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var runner = AtItsTurnsFirst();
            var advisor = new Advisor(Recommends("more"), Taken("retry")) { Starts = runner.Starts, WeighsAfter = new(runner.Starts) };
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records, advisor: advisor);
            var asked = await AskedAsync(coordinator);

            Assert.True(coordinator.TryAnswer(asked.Id, "idea", "start it over", out _));
            Assert.Equal((FlowIdea.Waiting, "start it over"), (Asked().Ideas!.Single().State, Asked().Ideas!.Single().Words));

            var session = coordinator.RunAsync(ending.Token);
            await runner.StartedAsync("asking 2");
            await ending.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        Assert.Equal(("open", FlowIdea.Waiting, "given"), (Asked().State, Asked().Ideas!.Single().State, Asked().Recommendation!.State));

        using (var again = Records())
        {
            var advisor = new Advisor(Recommends("never"), Taken("retry"));
            var resume = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            var resumed = Coordinator(definition, new Runner(), advisor, again, resume);

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal("start it over", advisor.Asked.Single().Idea!.Words);
        }

        var answered = Asked();
        Assert.Equal(("answered", "retry", "idea", "start it over"), (answered.State, answered.Answers.Single().Answer, answered.Answers.Single().Chosen, answered.Answers.Single().Idea));
    }

    /// <summary>
    /// A question an idea waits on is not asked again: every document says the idea waits, and where no engine goes on to weigh
    /// it the resume is the next step, any other answer taken now. One whose newest idea came back is asked again; an older
    /// idea that came back beneath a waiting one does not make it so.
    /// </summary>
    [Fact]
    public void AWaitingIdea_IsSaidToWait_AndTheResumeWeighsItWhereNoEngineRuns()
    {
        const string Waits = "your idea \"start over\" waits to be weighed, by the run's engine or, where none runs the run, by the next session: the run then goes on by the answer that carries it out, or asks again saying why not";
        var back = new FlowIdea("clear it", DateTimeOffset.UnixEpoch, FlowIdea.DoesNotHold, Why: "there is no cache");
        var waiting = new FlowIdea("start over", DateTimeOffset.UnixEpoch);
        FlowQuestionEntry Entry(params FlowIdea[] ideas)
            => new("q1", "open", "turnLimit", DateTimeOffset.UnixEpoch, [], FlowQuestions.HeldOptionsOf("turnLimit", null, ["retry", "more"]), [], ProblemShown: new("it stopped"), Recommendation: new("given", "more", Why: "it is near"), Type: FlowQuestions.How, Ideas: ideas);
        var flow = new FlowFile(1, "r1", "flow", "d", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var layout = OrchestratorLayout.Of(new HarnessLayout("C:/r", "C:/r"), "r1");
        string Left(FlowQuestionEntry entry) => Assert.Single(FlowReports.LeftForAPerson(layout, flow, File(entry), FlowEngineState.NoEngine));

        Assert.Equal([$"question q1: {Waits}", "question q1 (turnLimit, open): it stopped"], QuestionsText.Of(File(Entry(back, waiting)), layout).Take(2));
        Assert.Equal("question q1 (turnLimit, open), asked again: it stopped", QuestionsText.Of(File(Entry(back)), layout).ElementAt(1));

        // One that was answered since, or whose answer stands beside words that did not change it, asks nothing again.
        Assert.Equal("question q1 (turnLimit, answered): it stopped", QuestionsText.Of(File(Entry(back) with { State = "answered" }), layout).ElementAt(1));
        Assert.Equal(
            $"question q1 (turnLimit) is open: {Waits}; it stopped; recommended: 'more', it is near - resume-orchestrator r1 has your idea weighed, once no engine runs the run, or answer with answer-orchestrator r1 <answer> --question q1",
            Left(Entry(back, waiting)));
        Assert.Equal(
            "question q1 (turnLimit) is open: your idea \"clear it\" does not hold: there is no cache; asked again: it stopped; recommended: 'more', it is near - answer with answer-orchestrator r1 <answer> --question q1",
            Left(Entry(back)));
        Assert.Null(FlowAnswerRules.Unrecommended("r1", "q1", "more", FlowAnswerRules.NextStepOf(Entry(waiting), FlowEngineState.NoEngine)));
    }

    /// <summary>A pause step's type and its options: yes and no for a question of whether one thing is done, and no option spelled as a word every question gives a meaning.</summary>
    [Fact]
    public void APauseStepsTypeAndOptions_AreHeldTogether()
    {
        string[] Problems(string keys) => [.. WorkflowValidator.Validate(TestAdvice.Named(Parse($"name: flow\nsteps:\n  - name: ask\n    type: pause\n    question: go on?\n{keys}")), hasCommitTemplate: true).Where(problem => problem.Contains("ask", StringComparison.Ordinal))];

        Assert.Empty(Problems("    questionType: yesNo\n    options: ['yes', 'no']\n"));
        Assert.Contains(Problems("    questionType: yesNo\n    options: [go, stay]\n"), problem => problem.Contains("whose options are yes and no", StringComparison.Ordinal));
        Assert.Contains(Problems("    questionType: maybe\n    options: [go, stay]\n"), problem => problem.Contains("its questionType is 'maybe'; it is yesNo or how", StringComparison.Ordinal));
        Assert.Contains(Problems("    options: [go, idea]\n"), problem => problem.Contains("offers the option 'idea'", StringComparison.Ordinal));
    }

    private static FlowQuestionsFile File(FlowQuestionEntry entry) => new(1, "r1", DateTimeOffset.UnixEpoch, [entry]);

    private static WorkflowDefinition Asks() => Parse("""
        name: flow
        steps:
          - name: think
            type: reason
            ask: true
            prompt: work.md
            outputs: work.json
        """);

    private static AgentQuestion Way() => new("which way?", "two ways stand", "the map", "the route", ["the left one", "the right one"], "the left one", "it is shorter");

    private static FlowStepResult Asking(AgentQuestion question)
        => FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "think", "the agent asked", FlowQuestions.OptionsOf("ask", step: null)) { AgentQuestions = [question] });

    /// <summary>A flow of <paramref name="step"/> and, where it <paramref name="plans"/>, a step that makes fix plans.</summary>
    private static WorkflowDefinition Planning(string step, bool plans = true) => Parse(
        "name: flow\nsteps:\n" + step + (plans ? "  - name: planner\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n" : string.Empty));

    private const string Pauses = "  - name: work\n    type: pause\n    question: How is it put right?\n    options: [skip, go]\n";

    private const string Works = "  - name: work\n    type: orient\n    skippable: true\n    onFailure: pause\n";

    /// <summary>What the step that makes plans answers.</summary>
    private static FlowStepResult PlanMade
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new System.Text.Json.Nodes.JsonObject { ["title"] = "Read it once", ["days"] = 2, ["plan"] = "Read it, then write it." });

    /// <summary>
    /// A fix plan is offered by every kind that asks how something is put right or decided, straight before the first answer
    /// that leaves it as it is - a pause step's own options, whatever they are spelled as, all before it - and by no other: not
    /// one of a limit, of the checks or of what the build makes, nor any asked whether one thing is done. Red where a kind is
    /// lost, or one with nothing to plan gains it.
    /// </summary>
    [Fact]
    public void AFixPlan_IsOfferedByTheKindsThatAskHowSomethingIsPutRight_BeforeTheWaysToLeaveIt()
    {
        string[] kinds = ["failure", "loopBound", "visitBound", "recoveryBound", "foldConflicts", "foldTwoChanges", "foldOutside", "foldNewRows", "foldLostRows", "foldOverCells", "ask", "pause"];

        Assert.All(kinds, kind => Assert.True(FlowQuestions.TakesAPlan(kind, FlowQuestions.How), kind));
        Assert.All(kinds, kind => Assert.False(FlowQuestions.TakesAPlan(kind, FlowQuestions.YesNo), kind));
        Assert.Equal(
            [],
            WorkflowValidator.AnswersOf.Keys.Except(kinds).Concat([FlowQuestions.BuildOutputs, FlowQuestions.CompilerId]).Where(kind => FlowQuestions.TakesAPlan(kind, FlowQuestions.How)));

        string Offered(string kind, params string[] answers)
            => string.Join(' ', FlowQuestions.WithAPlan(kind, [.. answers.Select(answer => new FlowQuestionOption(answer, "it does"))]).Select(option => option.Answer));

        Assert.Equal("retry plan abort skip idea", Offered("failure", "retry", "abort", "skip", "idea"));
        Assert.Equal("more plan accept abort idea", Offered("loopBound", "more", "accept", "abort", "idea"));
        Assert.Equal("allow retry plan fail abort idea", Offered("foldOutside", "allow", "retry", "fail", "abort", "idea"));
        Assert.Equal("skip go plan abort idea", Offered("pause", "skip", "go", "abort", "idea"));
    }

    /// <summary>
    /// A question answered <c>plan</c> has the plan made of what was recommended, or of the solution the answer gave, and stays
    /// open for the person to decide by it: the same question, its recommendation as it was, naming the plan, asking for no
    /// other, and its step waiting still - then answered, the run goes on. No plan is offered where no step makes one. Red where
    /// the plan settles the question, or is offered again.
    /// </summary>
    /// <param name="step">The step that asks.</param>
    /// <param name="recommended">What the advisor recommends.</param>
    /// <param name="text">The solution given with the plan; null for none.</param>
    /// <param name="planned">What the plan is of.</param>
    [Theory]
    [InlineData(Works, "retry", null, "'retry': it is the better one")]
    [InlineData(Works, "retry", "Read it once", "Read it once")]
    [InlineData(Pauses, "go", null, "'go': it is the better one")]
    public async Task AQuestionAnsweredWithAPlan_StaysOpen_NamingThePlan_AndIsThenDecided(string step, string recommended, string? text, string planned)
    {
        Runner Working() => new Runner()
            .On("work", run => run.Attempt == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed") : Done)
            .On("planner", _ => PlanMade);
        var advisor = new Advisor(Recommends(recommended));
        var runner = Working();
        var coordinator = Coordinator(Planning(step), runner, advisor);
        var asked = await AskedAsync(coordinator);
        var before = asked.Held.Select(option => option.Answer).ToList();

        Assert.Contains("plan", before);
        Assert.DoesNotContain("plan", FlowAdviceWordsAnswers(advisor.Asked.Single()));
        Assert.True(coordinator.TryAnswer(asked.Id, "plan", text, out var problem), problem);
        Assert.Same(asked, await AskedAsync(coordinator));

        Assert.Equal(("open", OrchestratorLayout.FixPlanNameOf(asked.Id), recommended), (asked.State, asked.Plan, asked.Recommendation.Answer));
        Assert.Equal(before.Where(answer => answer != "plan"), asked.Held.Select(option => option.Answer));
        Assert.Equal(asked.Id, coordinator.Instances["work"].WaitingQuestion);
        Assert.Equal((planned, asked.Id), (coordinator.Instances["planner"].Direction, coordinator.Instances["planner"].PlansFor));
        Assert.Null(asked.ToEntry().Problem());
        Assert.Contains(Told(asked.ToEntry()), line => line.StartsWith("  fix plan: ", StringComparison.Ordinal));
        Assert.False(coordinator.TryAnswer(asked.Id, "plan", null, out _));

        Assert.True(coordinator.TryAnswer(asked.Id, recommended, null, out problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(["plan", recommended], asked.Given.Select(given => given.Answer));
        Assert.Equal(1, coordinator.Instances.Values.Count(made => made.Step.Name == "planner"));

        var without = await AskedAsync(Coordinator(Planning(step, plans: false), Working(), new Advisor(Recommends(recommended))));
        Assert.DoesNotContain("plan", without.Held.Select(option => option.Answer));
    }

    private static IEnumerable<string> FlowAdviceWordsAnswers(FlowAdvisorCall call) => FlowAdviceWords.Answers(call).Select(option => option.Answer);

    /// <summary>
    /// A plan asked for while the advisor still looks waits for what it recommends, and is of that: the asking goes on, and its
    /// recommendation is the question's. Red where the answer ends the asking, for the plan is then of nothing.
    /// </summary>
    [Fact]
    public async Task APlanAskedForWhileTheAdvisorLooks_IsOfWhatItRecommends()
    {
        var runner = new Runner()
            .On("work", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed"))
            .On("planner", _ => PlanMade);
        var looks = new StepStarts.Gate(runner.Starts);
        var advisor = new Advisor(Recommends("retry")) { Starts = runner.Starts, RecommendsAfter = looks };
        var coordinator = Coordinator(Planning(Works), runner, advisor);
        var session = coordinator.RunAsync(Token);

        await runner.StartedAsync("asking 1");

        var asked = coordinator.OpenQuestions.Single();
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "plan"))).How);
        await coordinator.SettledAsync(Token);
        Assert.False(coordinator.Instances.ContainsKey("planner"));
        looks.SetResult();

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        Assert.Equal(("given", "retry"), (asked.Recommendation.State, asked.Recommendation.Answer));
        Assert.Equal("'retry': it is the better one", coordinator.Instances["planner"].Direction);
        Assert.Single(advisor.Asked);
        Assert.NotNull(asked.Plan);
    }

    /// <summary>
    /// A plan asked for while the advisor looked goes on where the session that seeks the recommendation again cannot ask for it:
    /// the advisor's prompt is not there. Red where the plan waits for an asking nobody makes, the question offering it no more.
    /// </summary>
    [Fact]
    public async Task APlanWhoseRecommendationCannotBeSoughtAgain_IsMadeAllTheSame()
    {
        var runner = new Runner().On("work", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed")).On("planner", _ => PlanMade);
        var advisor = new Advisor(Recommends("retry")) { Starts = runner.Starts, RecommendsAfter = new(runner.Starts) };
        var there = true;
        var coordinator = TestAdvice.Coordinator(
            Parse("""
                name: flow
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  tier: best
                steps:

                """ + Works + "  - name: planner\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n"),
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, named) => there || named != "prompts/recommend.md" ? "Do the work." : throw new HarnessException(HarnessExit.ConfigInvalid, $"'{named}' is not there"),
            advisor: advisor);
        var session = coordinator.RunAsync(Token);
        await runner.StartedAsync("asking 1");
        var asked = coordinator.OpenQuestions.Single();
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "plan"))).How);
        await coordinator.SettledAsync(Token);
        coordinator.RequestStop();
        Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
        Assert.False(coordinator.Instances.ContainsKey("planner"));

        there = false;
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal("notObtained", asked.Recommendation.State);
        Assert.NotNull(asked.Plan);
    }
}
