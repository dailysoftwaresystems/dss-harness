using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// <c>fix</c>, the answer that carries a solution out: offered on each question about something to put right that something in
/// the run could carry one out for, saying why where none could; the recommended solution or the person's own; and what each
/// step makes of it - an agent's step starts over told it, a loop goes round once more, a handler at its bound runs once
/// more, and any other step's failure goes to the run's recovery.
/// </summary>
public sealed class FlowSolutionsTests
{
    private const string Told = "\n\nThis work was asked of a person, and the solution to carry out was chosen. It decides how you do it:\n\n";

    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDefinition Parse(string text) => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>Answers each step by its script, and every other done; keeps each step asked with the prompt it was sent.</summary>
    private sealed class Runner : IFlowStepRunner
    {
        private readonly Dictionary<string, Func<FlowStepRun, int, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Task> _after = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _asked = new(StringComparer.Ordinal);

        public List<(string Step, string Prompt)> Runs { get; } = [];

        /// <summary>Answers <paramref name="step"/> by how often it was asked, from 1.</summary>
        public Runner On(string step, Func<int, FlowStepResult> script)
        {
            _scripts[step] = (_, times) => script(times);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by the run of it asked, the same however often it is.</summary>
        public Runner As(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = (run, _) => script(run);
            return this;
        }

        /// <summary>Holds each run of <paramref name="step"/> until <paramref name="gate"/> opens.</summary>
        public Runner After(string step, Task gate)
        {
            _after[step] = gate;
            return this;
        }

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            int times;

            lock (Runs)
            {
                Runs.Add((run.Spelling, run.Prompts is { } prompts ? FlowTemplate.Joined(prompts["prompt"]) : string.Empty));
                times = _asked[run.Step.Name] = _asked.GetValueOrDefault(run.Step.Name) + 1;
            }

            if (_after.TryGetValue(run.Step.Name, out var gate))
            {
                await gate.WaitAsync(cancellationToken);
            }

            return _scripts.TryGetValue(run.Step.Name, out var script) ? script(run, times) : Done;
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>An advisor that gives one advice, and says one thing of each idea a person gives.</summary>
    private sealed class Advisor(FlowAdvice advice, FlowAdvice? weighed = null) : IFlowAdvisorRunner
    {
        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <summary>What it answers after.</summary>
        public Task After { get; init; } = Task.CompletedTask;

        /// <inheritdoc/>
        public async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            Asked.Add(call);
            await After.WaitAsync(cancellationToken);
            return await Task.FromResult(call.Idea is null ? advice : weighed!);
        }
    }

    private static FlowStepResult Done => FlowStepResult.Ended(passed: true, HarnessExit.Success);

    private static FlowStepResult Red => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it is red");

    private static FlowCoordinator Coordinator(WorkflowDefinition definition, Runner runner, IFlowAdvisorRunner? advisor = null, IFlowRecords? records = null, FlowResumeState? resume = null, string prompt = "Do the work.")
        => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, resume: resume, advisor: advisor, workflowFile: (_, _) => prompt);

    private static async Task<FlowQuestion> AskedAsync(FlowCoordinator coordinator)
    {
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        return coordinator.OpenQuestions.Single();
    }

    private static async Task GoneOnAsync(FlowCoordinator coordinator, FlowQuestion asked, string? solution)
    {
        Assert.True(coordinator.TryAnswer(asked.Id, "fix", solution, out var problem), problem);
        var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
        Assert.True(end.Status == FlowRunStatus.Done, end.Summary);
    }

    /// <summary>
    /// An agent's failed step starts over told the solution at its prompt's end: <c>fix</c> alone is the one recommended, with
    /// its days on the answer, and a text is the person's own in its place.
    /// </summary>
    [Theory]
    [InlineData(null, "read the file once")]
    [InlineData("keep the reader open", "keep the reader open")]
    public async Task AFailedAgentsStep_StartsOverToldTheSolution_TheRecommendedOneOrThePersons(string? given, string told)
    {
        var runner = new Runner().On("think", times => times == 1 ? Red : Done);
        var advisor = new Advisor(new FlowAdvice("fix", "it reads it twice", "read the file once", Days: 2));
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onFailure: pause
                """),
            runner,
            advisor);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(["fix", "retry", "abort", "idea"], asked.Held.Select(option => option.Answer));
        Assert.Equal((false, true, 2m), (asked.Held[0].Text, asked.Held[0].TextOptional, asked.Held[0].Days));

        await GoneOnAsync(coordinator, asked, given);

        Assert.Equal([("think", "Do the work."), ("think", "Do the work." + Told + told)], runner.Runs);
        Assert.Equal(("fix", told), (asked.Given.Single().Answer, asked.Given.Single().Text));
    }

    /// <summary>
    /// After a plan was made of a question, <c>fix</c> alone carries out what was planned - the person's own solution, or what the
    /// plan itself found where none was recommended - and the agent is given the plan with it.
    /// </summary>
    /// <param name="given">The solution given with the plan; null for none.</param>
    [Theory]
    [InlineData("keep the reader open")]
    [InlineData(null)]
    public async Task AFixAfterAPlan_CarriesOutWhatWasPlanned_ItsAgentGivenThePlan(string? given)
    {
        var runner = new Runner()
            .On("think", times => times == 1 ? Red : Done)
            .On("planner", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: System.Text.Json.Nodes.JsonNode.Parse("""{"title": "Read it once", "days": 3, "plan": "Open it, then pass it on."}""")));
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onFailure: pause
                  - name: planner
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    raised: plan
                """),
            runner,
            new Advisor(new FlowAdvice("retry", "it may pass", null)));
        var asked = await AskedAsync(coordinator);
        Assert.Equal(["fix", "retry", "plan", "abort", "idea"], asked.Held.Select(option => option.Answer));

        Assert.True(coordinator.TryAnswer(asked.Id, "plan", given, out var problem), problem);
        Assert.Same(asked, await AskedAsync(coordinator));
        Assert.Equal((false, true, 3m), (asked.Held[0].Text, asked.Held[0].TextOptional, asked.Held[0].Days));

        await GoneOnAsync(coordinator, asked, null);

        Assert.Equal(
            "Do the work." + Told + (given ?? $"the one planned in {asked.Plan}") + "\n\nThe plan made of it, which the person was given:\n\nOpen it, then pass it on.",
            runner.Runs.Last(run => run.Step == "think").Prompt);
    }

    /// <summary>Where no solution is recommended, <c>fix</c> takes the person's and is refused without one.</summary>
    [Fact]
    public async Task AFixWithNoSolutionRecommended_IsRefusedWithoutAText()
    {
        var coordinator = Coordinator(Looped(), new Runner().On("think", _ => Goes(false)), new Advisor(new FlowAdvice("more", "one more shows it", null)));
        var asked = await AskedAsync(coordinator);

        Assert.False(coordinator.TryAnswer(asked.Id, "fix", null, out var problem));
        Assert.Equal($"'fix' is an answer '{asked.Id}' takes with a text; give one", problem);
    }

    private static WorkflowDefinition Looped(string type = "reason\n                    prompt: work.md\n                    outputs: work.json") => Parse($$"""
        name: flow
        steps:
          - name: rounds
            repeat:
              until: 'think.go'
              maxIterations: 1
            steps:
              - name: think
                type: {{type.Replace("                    ", "        ", StringComparison.Ordinal)}}
        """);

    private static FlowStepResult Goes(bool go) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: System.Text.Json.Nodes.JsonNode.Parse($$"""{"go": {{(go ? "true" : "false")}}}"""));

    /// <summary>
    /// A loop at its bound goes round once more, its agents told the solution; over records, the session that takes the run
    /// up after the answer tells it as the one that took the answer would.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoopAtItsBound_GoesRoundOnceMore_ItsAgentsToldTheSolution_OverAResumeToo(bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = Looped();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var runner = new Runner().On("think", times => Goes(times > 1));
        FlowQuestion asked;

        using (var records = Records())
        {
            var coordinator = Coordinator(definition, runner, records: records);
            asked = await AskedAsync(coordinator);
            Assert.Equal(["fix", "more", "accept", "abort", "idea"], asked.Held.Select(option => option.Answer));

            if (!resumed)
            {
                await GoneOnAsync(coordinator, asked, "split the file");
            }
            else
            {
                Assert.True(coordinator.TryAnswer(asked.Id, "fix", "split the file", out var problem), problem);
            }
        }

        if (resumed)
        {
            using var again = Records();
            var next = Coordinator(definition, runner, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            Assert.Equal(FlowRunStatus.Done, (await next.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal([("rounds#1.think", "Do the work."), ("rounds#2.think", "Do the work." + Told + "split the file")], runner.Runs);
    }

    /// <summary>
    /// What a person approves is each submodule the approval's question showed, with its repository, and no other: a step that is to change another asks of it, one question
    /// for each that waits on the same, and each step is told what was approved, over a resume too. Their no fails the steps, exit 13, and nothing is approved.
    /// </summary>
    [Theory]
    [InlineData("yes", false)]
    [InlineData("yes", true)]
    [InlineData("no", false)]
    public async Task ASubmoduleNobodyApproved_IsAskedOf_Once_AndEachStepIsToldWhatWasApproved(string answer, bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: check
                type: orient
              - name: approval
                type: pause
                person: true
                dependsOn: [check]
                question: 'Build it?'
                options: [approve, revise]
                approves: [approve]
                submodules: 'check.submodules'
              - name: first
                type: orient
                dependsOn: [approval]
              - name: second
                type: orient
                dependsOn: [approval]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        FlowSubmodule lib = new("lib", "forge.example/team/lib"), other = new("other", "forge.example/team/other");
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();

        FlowStepResult Changes(FlowStepRun run)
        {
            told.Enqueue($"{run.Spelling}: {string.Join(", ", run.Approved.Select(one => one.Path))}");

            return run.Approved.Contains(other) ? Done
                : new() { Asked = new FlowQuestion("submodule", FlowQuestions.Submodule, run.Instance, "it is to change other", FlowQuestions.OptionsOf(FlowQuestions.Submodule, run.Step)) { Approves = new(["yes"], [other]) }, Passed = false, Exit = HarnessExit.Refused };
        }

        var runner = new Runner()
            .As("check", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: System.Text.Json.Nodes.JsonNode.Parse("""{"submodules":[{"path":"lib","repository":"forge.example/team/lib","ssh":"its push is said"}]}""")))
            .As("first", Changes)
            .As("second", Changes);
        FlowCoordinator coordinator;

        using (var records = Records())
        {
            coordinator = Coordinator(definition, runner, records: records);
            var approval = await AskedAsync(coordinator);
            Assert.Equal(
                "Build it?\nBeside this repository it changes a submodule, which gets a branch and a pull request of its own: 'lib', which is forge.example/team/lib, and its push is said. "
                    + "The title and the commit messages go there as they are written; nothing else there names this repository.",
                approval.Problem);
            Assert.True(coordinator.TryAnswer(approval.Id, "approve", null, out var problem), problem);
            var asked = await AskedAsync(coordinator);
            Assert.Equal((FlowQuestions.Submodule, "yes, no, abort"), (asked.Kind, string.Join(", ", asked.Options)));
            Assert.Equal(["first: lib", "second: lib"], told.Order(StringComparer.Ordinal));

            if (!resumed)
            {
                await AnsweredAsync(asked);
            }
        }

        if (resumed)
        {
            using var again = Records();
            coordinator = Coordinator(definition, runner, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            await AnsweredAsync(coordinator.OpenQuestions.Single());
        }

        async Task AnsweredAsync(FlowQuestion asked)
        {
            told.Clear();
            Assert.True(coordinator.TryAnswer(asked.Id, answer, null, out var problem), problem);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            if (answer == "yes")
            {
                Assert.True(end.Status == FlowRunStatus.Done, end.Summary);
                Assert.Equal(["first: lib, other", "second: lib, other"], told.Order(StringComparer.Ordinal));
                return;
            }

            Assert.Empty(told);
            Assert.All(["first", "second"], step => Assert.Equal(
                (FlowInstanceState.Failed, HarnessExit.Refused, $"a person answered that this run is not to change submodule 'other', which is forge.example/team/other, whose files '{step}' is to write"),
                (coordinator.Instances[step].State, coordinator.Instances[step].Exit!.Value, coordinator.Instances[step].Error)));
        }
    }

    /// <summary>A person's answer approves, as it stands now; one the run's input or its configuration gave approves nothing, for nobody was shown the repository.</summary>
    [Fact]
    public void OnlyAPersonsAnswerApprovesASubmodule()
    {
        static FlowQuestion Asked(string answer, string by)
        {
            var asked = new FlowQuestion("q1", "pause", "approval", "Build it?", ["approve", "revise"]) { Approves = new(["approve"], [new("lib", "forge.example/team/lib")]), State = "answered" };
            asked.Give(new FlowAnswerEntry(answer, null, by, null));
            return FlowQuestion.FromEntry(asked.ToEntry());
        }

        Assert.Equal([new FlowSubmodule("lib", "forge.example/team/lib")], FlowApproves.By([Asked("approve", "person")]));
        Assert.Empty(FlowApproves.By([Asked("approve", "input"), Asked("approve", "configuration"), Asked("revise", "person")]));
        Assert.Empty(FlowApproves.By([new FlowQuestion("q1", "pause", "approval", "Build it?", ["approve"]) { Approves = new(["approve"], [new("lib", null)]) }]));
    }

    /// <summary>
    /// An answer of a pause step that gives another round (<c>anotherRound</c>) has the loop around it go round once more, past
    /// its bound and with no question of the bound, though the workflow answers that one accept - one round for the question,
    /// counted back by the session that takes the run up, before the answer is carried out or after; and an answer that gives
    /// none leaves the loop to its until.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("before")]
    [InlineData("after")]
    public async Task APersonsAnswerThatGivesAnotherRound_GoesPastTheLoopsBound_OverAResumeToo(string? resumed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'check.go'
                  maxIterations: 1
                  leftover: check.go
                answers:
                  loopBound: accept
                steps:
                  - name: check
                    type: orient
                  - name: asked
                    type: pause
                    person: true
                    dependsOn: [check]
                    question: '{run.name} is red'
                    options: [on, enough]
                    text: ['on']
                    anotherRound: ['on']
                    endsTheLoop: [enough]
                  - name: way
                    type: orient
                    dependsOn: [asked]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        FlowResumeState Taken() => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var way = new TaskCompletionSource();
        var runner = new Runner().On("check", _ => Goes(false)).After("way", way.Task);
        FlowQuestion asked;

        using (var records = Records())
        {
            var coordinator = Coordinator(definition, runner, records: records);
            asked = await AskedAsync(coordinator);
            Assert.Equal([("on", true), ("enough", null), ("abort", null), ("idea", (bool?)null)], asked.Held.Select(option => (option.Answer, option.Round)));
            Assert.Equal(coordinator.Instances["rounds"].Id, asked.Loop);
            Assert.Equal("the work goes round once more, past its bound too, and the steps after this one go by the answer 'on' and by the text you give with it", asked.Held[0].Does);
            Assert.True(coordinator.TryAnswer(asked.Id, "on", "swap the parser", out var problem), problem);

            if (resumed != "before")
            {
                var session = coordinator.RunAsync(Token);

                if (resumed == "after")
                {
                    // The answer is carried out, and the round it gave not made: what follows it is at work as the session ends.
                    await TestWaits.UntilAsync(() => coordinator.Instances.GetValueOrDefault("rounds#1.way")?.State == FlowInstanceState.Running, Token, beside: session);

                    coordinator.RequestPause("interrupt", all: true);
                }
                else
                {
                    way.SetResult();
                }

                Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
                asked = coordinator.OpenQuestions.SingleOrDefault() ?? asked;

                if (resumed is null)
                {
                    await EndedAsync(coordinator);
                }
            }
        }

        if (resumed is not null)
        {
            _ = way.TrySetResult();
            using var again = Records();
            var next = Coordinator(definition, runner, records: again, resume: Taken());
            Assert.Equal(FlowRunStatus.Paused, (await next.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            asked = next.OpenQuestions.Single();
            await EndedAsync(next);
        }

        async Task EndedAsync(FlowCoordinator coordinator)
        {
            Assert.Equal("rounds#2.asked", asked.AskedBy(coordinator));
            Assert.True(coordinator.TryAnswer(asked.Id, "enough", null, out var problem), problem);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // Ended by the answer with its until false, so it says what it left.
            Assert.Equal("false", coordinator.Instances["rounds"].Leftover?.ToJsonString());

            // One round for the one answer that gave it, the bound never asked of.
            Assert.False(coordinator.Instances.ContainsKey("rounds#3"));
            Assert.DoesNotContain(coordinator.Questions, question => question.Kind == "loopBound");
        }
    }

    /// <summary>
    /// An answer that ended the loop is not changed to one that gives it another round, for nothing would make it: the change is
    /// refused, naming what does. Changed while the loop's iteration goes on still, it gives the round.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerChangedToAnotherRound_GivesIt_WhileTheLoopGoesOn_AndIsRefusedOnceItEnded(bool ended)
    {
        var beside = new TaskCompletionSource();
        var last = new TaskCompletionSource();
        var runner = new Runner().On("check", _ => Goes(false)).After("beside", beside.Task).After("last", last.Task);
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var definition = Parse("""
                name: flow
                amend:
                  changedAnswerMinutes: 5
                  step: planning.plan
                  scope: 'plan.scope'
                  whenAddScope: planning.settle
                  whenChangeScope: planning.settle
                  whenRemoveScope: planning.settle
                steps:
                  - name: rounds
                    repeat:
                      until: 'check.go'
                      maxIterations: 1
                    answers:
                      loopBound: accept
                    steps:
                      - name: check
                        type: orient
                      - name: beside
                        type: orient
                      - name: asked
                        type: pause
                        person: true
                        dependsOn: [check]
                        question: how does it go on?
                        options: [on, enough]
                        anotherRound: ['on']
                        endsTheLoop: [enough]
                  - name: last
                    type: orient
                    dependsOn: [rounds]
                  - name: planning
                    dependsOn: [last]
                    steps:
                      - name: settle
                        type: orient
                      - name: plan
                        type: orient
                """);
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1"), FlowRunContext.Of("r1", definition));
        var coordinator = Coordinator(definition, runner, records: records);
        var session = coordinator.RunAsync(Token);
        FlowQuestion? asked = null;

        await TestWaits.UntilAsync(() => (asked = coordinator.OpenQuestions.SingleOrDefault()) is not null, Token);
        var weighed = await coordinator.Weighed(coordinator.OfferAnswerAsync(asked!.Id, "enough"));
        Assert.Null(weighed.Problem);

        if (ended)
        {
            beside.SetResult();
            await TestWaits.UntilAsync(() => coordinator.Instances.GetValueOrDefault("last")?.State == FlowInstanceState.Running, Token);
            weighed = await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "on", again: true));
            Assert.Contains("'on' gives 'rounds' another round, and it has ended by the answer 'enough', which stands.", weighed.Problem, StringComparison.Ordinal);
            Assert.False(coordinator.Instances.ContainsKey("rounds#2"));
            last.SetResult();
            Assert.Equal(FlowRunStatus.Done, (await session.WaitAsync(Bound, Token)).Status);
            return;
        }

        weighed = await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "on", again: true));
        Assert.Null(weighed.Problem);
        beside.SetResult();
        last.SetResult();
        Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        asked = coordinator.OpenQuestions.Single();
        Assert.Equal("rounds#2.asked", asked.AskedBy(coordinator));
        Assert.True(coordinator.TryAnswer(asked.Id, "enough", null, out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.False(coordinator.Instances.ContainsKey("rounds#3"));
    }

    /// <summary>What a run's records say its loops were given counts a question's round once, whichever of its answers gave it and whatever that was changed to.</summary>
    [Fact]
    public void ARoundAnAnswerGives_IsCountedOnceForItsQuestion()
    {
        var at = DateTimeOffset.UnixEpoch;
        var person = new FlowAnswerBy("person");
        FlowQuestionEntry Asked(string id, params FlowAnswerRecord[] answers) => new(id, "answered", "pause", at, [], [new("on", "goes on", Round: true), new("enough", "ends")], answers, new FlowQuestionRaisedBy("step", "rounds#1.asked"), Loop: "rounds");
        IReadOnlyList<string> Given(params FlowAnswerRecord[] answers) => [.. FlowGrants.In(new FlowQuestionsFile(1, "r1", at, [Asked("q1", answers)])).Select(granted => $"{granted.About} {granted.Grant}")];

        Assert.Empty(Given(new FlowAnswerRecord("enough", at, By: person)));
        Assert.Equal(["rounds Iteration"], Given(new FlowAnswerRecord("on", at, By: person)));
        Assert.Equal(["rounds Iteration"], Given(new FlowAnswerRecord("on", at, By: person, ReplacedAt: at), new FlowAnswerRecord("enough", at, By: person, Update: "u1")));
        Assert.Equal(["rounds Iteration"], Given(new FlowAnswerRecord("enough", at, By: person, ReplacedAt: at), new FlowAnswerRecord("on", at, By: person, Update: "u1")));
        Assert.Equal(["rounds Iteration"], Given(new FlowAnswerRecord("on", at, By: person, ReplacedAt: at), new FlowAnswerRecord("on", at, By: person, Update: "u1")));
        Assert.Equal("an answer that gives a loop another round names the loop, and no other question does", (Asked("q1") with { Loop = null }).Problem());
    }

    /// <summary>A handler at its bound runs once more for the ending that waits on it, its agent told the solution, and no other visit of it is.</summary>
    [Fact]
    public async Task AHandlerAtItsBound_RunsOnceMore_ItsAgentToldTheSolution()
    {
        var runner = new Runner().On("build", times => times < 3 ? Red : Done);
        var coordinator = Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: build
                    type: orient
                  - name: mend
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    on: {step: build, outcome: failure}
                    then: build
                    maxVisits: 1
                """),
            runner);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(("visitBound", "fix"), (asked.Kind, asked.Held[0].Answer));
        await GoneOnAsync(coordinator, asked, "pin the compiler");

        Assert.Equal(
            [("build", string.Empty), ("mend", "Do the work."), ("build+2", string.Empty), ("mend+2", "Do the work." + Told + "pin the compiler"), ("build+3", string.Empty)],
            runner.Runs);
    }

    private static string Recovered(string onFailure) => $$"""
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          maxVisits: 1
          steps:
            - name: diagnose
              type: reason
              prompt: work.md
              outputs: work.json
        steps:
          - name: build
            type: orient
            onFailure: {{onFailure}}
        """;

    /// <summary>A step no agent works in goes to the run's recovery with the solution, though its own onFailure asks a person, and runs again once it ended.</summary>
    [Fact]
    public async Task AFailedStepOfNoAgent_GoesToTheRecoveryWithTheSolution_AndRunsAgain()
    {
        var runner = new Runner().On("build", times => times == 1 ? Red : Done);
        var coordinator = Coordinator(Parse(Recovered("pause")), runner);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(("failure", "fix"), (asked.Kind, asked.Held[0].Answer));
        await GoneOnAsync(coordinator, asked, "declare the header");

        Assert.Equal([("build", string.Empty), ("recover.diagnose", "Do the work." + Told + "declare the header"), ("build+2", string.Empty)], runner.Runs);
    }

    /// <summary>
    /// A visit of the recovery that failed is followed by one told the solution, past the bound the recovery is held to: the
    /// person who gave it is not asked at the bound for the same visit again.
    /// </summary>
    [Fact]
    public async Task AFailedVisitOfTheRecovery_IsFollowedByOneToldTheSolution_PastItsBound()
    {
        var runner = new Runner().On("build", times => times == 1 ? Red : Done).On("diagnose", times => times == 1 ? Red : Done);
        var coordinator = Coordinator(Parse(Recovered("recover")), runner);
        var asked = await AskedAsync(coordinator);

        Assert.Equal("failure", asked.Kind);
        await GoneOnAsync(coordinator, asked, "look at the linker");

        Assert.Equal(
            [("build", string.Empty), ("recover.diagnose", "Do the work."), ("recover+2.diagnose", "Do the work." + Told + "look at the linker"), ("build+2", string.Empty)],
            runner.Runs);
    }

    /// <summary>
    /// A prompt that reads the visit's solution itself says it once, and its agent's own - a step in the recovery that failed
    /// and starts over - is told at its end all the same: the visit's place in the prompt holds none of it.
    /// </summary>
    [Fact]
    public async Task APromptThatReadsTheVisitsSolution_SaysItOnce_AndIsToldTheStepsOwnToo()
    {
        var once = new Runner().On("build", times => times == 1 ? Red : Done);
        var coordinator = Coordinator(Parse(Recovered("pause")), once, prompt: "Given: {source.direction}.");
        await GoneOnAsync(coordinator, await AskedAsync(coordinator), "declare the header");
        Assert.Equal("Given: declare the header.", once.Runs[1].Prompt);

        var own = new Runner().On("build", times => times == 1 ? Red : Done).On("diagnose", times => times == 1 ? Red : Done);
        coordinator = Coordinator(
            Parse(Recovered("recover").Replace("      outputs: work.json\n", "      outputs: work.json\n      onFailure: pause\n", StringComparison.Ordinal)),
            own,
            prompt: "Given: {source.direction}.");
        var asked = await AskedAsync(coordinator);
        Assert.Equal(("failure", "recover.diagnose"), (asked.Kind, own.Runs[^1].Step));
        await GoneOnAsync(coordinator, asked, "read the map file");
        Assert.Equal(["Given: .", "Given: ." + Told + "read the map file"], own.Runs.Where(run => run.Step == "recover.diagnose").Select(run => run.Prompt));
    }

    /// <summary>A fold that conflicts goes to the recovery with the solution, as the failure its question says, and is tried again once it ended.</summary>
    [Fact]
    public async Task AFoldThatConflicts_GoesToTheRecoveryWithTheSolution_AndIsTriedAgain()
    {
        var runner = new Runner().On(
            "fold",
            times => times > 1 ? Done : FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/A.cs"] }));
        var coordinator = Coordinator(
            Parse(Recovered("pause").Replace("  - name: build\n    type: orient\n    onFailure: pause", "  - name: fold\n    type: fold\n    of: made\n  - name: made\n    type: create-agent\n    agent: worker.md", StringComparison.Ordinal)),
            runner);
        var asked = await AskedAsync(coordinator);

        Assert.Equal(("foldConflicts", "fix"), (asked.Kind, asked.Held[0].Answer));
        await GoneOnAsync(coordinator, asked, "keep both lists");

        Assert.Contains(("recover.diagnose", "Do the work." + Told + "keep both lists"), runner.Runs);
        Assert.Equal(["fold", "fold+2"], runner.Runs.Select(run => run.Step).Where(step => step.StartsWith("fold", StringComparison.Ordinal)));
        Assert.Equal(asked.Problem, coordinator.Instances["fold"].Error);
    }

    /// <summary>The run's recovery beside <c>fold</c>, a fold that conflicts the first time it is tried.</summary>
    private static string Folding => Recovered("pause").Replace(
        "  - name: build\n    type: orient\n    onFailure: pause",
        "  - name: fold\n    type: fold\n    of: made\n  - name: made\n    type: create-agent\n    agent: worker.md",
        StringComparison.Ordinal);

    private static FlowStepResult Conflicts
        => FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/A.cs"] });

    /// <summary>
    /// A fold fixed while its session runs - by the idea its advisor said holds, or by an answer given while its recommendation is sought - is
    /// over once the recovery put it right: the run ends done, and a session after it asks and runs nothing. Red where its
    /// failure stays owed, which ends the run failed and is decided once more by the next session.
    /// </summary>
    /// <param name="idea">Whether by an idea; else by the answer itself.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFoldFixedWithinASession_IsOver_AndTheNextSessionAsksNothingOfIt(bool idea)
    {
        using var stood = new Stood(Parse(Folding));
        var runner = new Runner().On("fold", times => times > 1 ? Done : Conflicts);
        var advisor = new Advisor(new FlowAdvice("retry", "it may pass", null), new FlowAdvice("fix", "both are kept", "keep both lists") { Idea = new(FlowIdea.Taken, []) })
        {
            After = idea ? Task.CompletedTask : new TaskCompletionSource().Task,
        };
        var coordinator = stood.Session(runner, advisor);
        FlowSessionEnd end;

        if (idea)
        {
            var asked = await AskedAsync(coordinator);
            Assert.True(coordinator.TryAnswer(asked.Id, "idea", "keep what both added", out var problem), problem);
            end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
        }
        else
        {
            var session = coordinator.RunAsync(Token);

            await TestWaits.UntilAsync(
                () => coordinator.OpenQuestions is [_] && advisor.Asked.Count > 0,
                Token,
                session,
                () => string.Join("; ", coordinator.Instances.Values.Select(step => $"{step.Spelling} {step.State}")) + " | " + string.Join("; ", coordinator.OpenQuestions.Select(open => $"{open.Kind} {open.Recommendation.State}")));

            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync(coordinator.OpenQuestions.Single().Id, "fix", "keep both lists").WaitAsync(Bound, Token)).How);
            end = await session.WaitAsync(Bound, Token);
        }

        Assert.True(end.Status == FlowRunStatus.Done, end.Summary);
        Assert.Contains(("recover.diagnose", "Do the work." + Told + "keep both lists"), runner.Runs);

        var ran = runner.Runs.Count;
        var next = stood.Session(runner, advisor);
        Assert.Equal(FlowRunStatus.Done, (await next.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        Assert.Equal((ran, 1), (runner.Runs.Count, next.Questions.Count));
    }

    /// <summary>A run kept on disk, gone on by one session after another: each but the first takes it up as a resume does.</summary>
    private sealed class Stood(WorkflowDefinition definition) : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();
        private FlowRunRecords? _records;

        public OrchestratorLayout Layout => OrchestratorLayout.Of(new HarnessLayout(_temp.Path, _temp.Path), "r1");

        /// <summary>The next session's engine, the one before it let go as its process would.</summary>
        /// <param name="runner">What runs the steps.</param>
        /// <param name="advisor">What advises; null for one that gives none.</param>
        /// <param name="over">What the engine writes through, over the run's records; null for those themselves.</param>
        public FlowCoordinator Session(Runner runner, IFlowAdvisorRunner? advisor = null, Func<IFlowRecords, IFlowRecords>? over = null)
        {
            var store = _harness.OrchestrationStore;
            FlowResumeState? resume = null;

            if (_records is not null)
            {
                _records.Dispose();
                resume = new FlowResume(store, Layout, _harness.FileSystem).Load(definition, store.ReadDefinition(Layout)!);
            }

            _records = new(_harness.FileSystem, store, Layout, FlowRunContext.Of("r1", definition));

            return Coordinator(definition, runner, advisor, over?.Invoke(_records) ?? _records, resume);
        }

        public void Dispose()
        {
            _records?.Dispose();
            _temp.Dispose();
        }
    }

    private static string Mending(string handler) => $$"""
        name: flow
        steps:
          - name: build
            type: orient
          - name: mend
            {{handler}}
            on: {step: build, outcome: failure}
            then: build
            maxVisits: 1
        """;

    private const string Agent = "type: reason\n    prompt: work.md\n    outputs: work.json";

    /// <summary>
    /// A <c>fix</c> is carried out whole wherever a crash cuts the run after the answer: the process ends at each write of a step
    /// in turn, that write never landing, and the session that takes the run up ends it as the run never cut does - the same
    /// visits, each with the solution it was given, that agent told it, and nothing asked again.
    /// </summary>
    /// <param name="what">What was asked about.</param>
    [Theory]
    [InlineData("step")]
    [InlineData("handler")]
    [InlineData("sent")]
    [InlineData("fold")]
    [InlineData("visit")]
    public async Task AFixIsCarriedOutOnce_WhereverACrashCutsTheRunsWrites(string what)
    {
        const string Solution = "pin the compiler";
        var definition = Parse(what switch
        {
            "step" => $"name: flow\nsteps:\n  - name: think\n    {Agent}\n    onFailure: pause\n",
            "handler" => Mending(Agent),
            "sent" => Recovered("pause"),
            "fold" => Folding,
            _ => Recovered("recover"),
        });
        (string? Stands, string Told) whole = (null, string.Empty);

        for (var cut = 0; ; cut++)
        {
            using var stood = new Stood(definition);
            var runner = new Runner()
                .As("think", run => run.Attempt == 1 ? Red : Done)
                .As("build", run => run.Visit < (what == "handler" ? 3 : 2) ? Red : Done)
                .As("fold", run => run.Visit == 1 ? Conflicts : Done)
                .As("diagnose", run => what == "visit" && run.Spelling == "recover.diagnose" ? Red : Done);
            var (writes, counts) = (0, false);
            CrashingRecords? crashing = null;
            var coordinator = stood.Session(runner, over: records => crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (_, _) => counts && ++writes == cut));
            var asked = await AskedAsync(coordinator);
            counts = true;
            Assert.True(coordinator.TryAnswer(asked.Id, "fix", Solution, out var problem), problem);

            if (!crashing!.Ended)
            {
                _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            }

            var crashed = crashing.Ended;

            if (crashed)
            {
                coordinator = stood.Session(runner);
                var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
                Assert.True(end.Status == FlowRunStatus.Done, $"cut at write {cut}: {end.Summary}");
            }

            var stands = string.Join("; ", coordinator.Instances.Values.Select(step => $"{step.Spelling} {step.State} '{step.Direction}'").Order(StringComparer.Ordinal))
                + " | " + string.Join("; ", coordinator.Questions.Select(question => $"{question.Kind}: {string.Join(", ", question.Given.Select(given => given.Answer))}"));

            if (whole.Stands is null)
            {
                whole = (stands, runner.Runs.Single(run => run.Prompt == "Do the work." + Told + Solution).Step);
                Assert.EndsWith(": fix", stands, StringComparison.Ordinal);
                continue;
            }

            Assert.True(whole.Stands == stands, $"cut at write {cut}:\n{stands}\nand not\n{whole.Stands}");
            Assert.Equal((whole.Told, "Do the work." + Told + Solution), runner.Runs.Last(run => run.Step == whole.Told));

            if (!crashed)
            {
                Assert.True(cut > 2, $"only {cut - 1} writes were cut at");
                break;
            }
        }
    }

    /// <summary>
    /// A triage whose answer the run refused is decided by the solution a person gives: its issue is fixed by it, its agent is not asked
    /// again, and the person is asked once - whole or cut at any write after the answer, the write never landing. Red where the agent
    /// starts over told the solution: one that answers as before has the same question asked again, without end.
    /// </summary>
    /// <param name="blocks">Whether the issue stops the step that met it, which then runs again once it is fixed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATriageWhoseAnswerWasRefused_IsDecidedByThePersonsSolution_AskedOnce_WhereverACrashCutsTheRunsWrites(bool blocks)
    {
        const string Solution = "pin the compiler";
        var definition = Parse($"""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: work.md
                outputs: work.json
                raised: preExisting
            """);
        string? whole = null;

        for (var cut = 0; ; cut++)
        {
            using var stood = new Stood(definition);
            var runner = new Runner()
                .As("think", run => run.Visit == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [FlowPreExistingTests.Issue("a broken test", blocks: blocks)]) : Done)
                .As("triage", run =>
                {
                    var answer = FlowPreExistingTests.Course("duplicate", run.Issue!.Title);
                    (answer.Output!["duplicates"], answer.Output["blocks"]) = ("pe-9", blocks);
                    return answer;
                });
            var (writes, counts) = (0, false);
            CrashingRecords? crashing = null;
            var coordinator = stood.Session(runner, over: records => crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (_, _) => counts && ++writes == cut));
            var asked = await AskedAsync(coordinator);
            Assert.Contains("which no issue of the run's has", asked.Problem, StringComparison.Ordinal);

            // One that says no solution, where none was recommended, is refused and decides nothing.
            Assert.False(coordinator.TryAnswer(asked.Id, "fix", null, out var problem));
            Assert.NotNull(problem);
            counts = true;
            Assert.True(coordinator.TryAnswer(asked.Id, "fix", Solution, out problem), problem);

            if (!crashing!.Ended)
            {
                _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            }

            var crashed = crashing.Ended;

            if (crashed)
            {
                coordinator = stood.Session(runner);
                _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            }

            var stands = string.Join("; ", coordinator.Instances.Values.Select(step => $"{step.Spelling} {step.State} {step.Exit} {step.Error}").Order(StringComparer.Ordinal))
                + " | " + string.Join("; ", coordinator.Questions.Select(question => $"{question.Kind} {question.State}: {string.Join(", ", question.Given.Select(given => given.Answer))}"));
            var output = coordinator.Instances["triage"].Output!;

            Assert.True(runner.Runs.Count(run => run.Step == "triage") == 1, $"cut at write {cut}: the triage's agent was asked again: {stands}");
            Assert.Equal(("fix", Solution, "a person"), (output["course"]!.GetValue<string>(), output["solution"]!.GetValue<string>(), output["decidedBy"]!.GetValue<string>()));
            Assert.Equal((FlowInstanceState.Done, (int?)HarnessExit.Success, null), (coordinator.Instances["triage"].State, coordinator.Instances["triage"].Exit, coordinator.Instances["triage"].Error));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover.mend"].State);
            Assert.Equal(blocks, coordinator.Instances.ContainsKey("think+2"));
            Assert.Single(coordinator.Questions);
            Assert.True((whole ??= stands) == stands, $"cut at write {cut}:\n{stands}\nand not\n{whole}");

            if (cut > 0 && !crashed)
            {
                Assert.True(cut > 2, $"only {cut - 1} writes were cut at");
                break;
            }
        }
    }

    /// <summary>
    /// What a refused answer of a triage named as its issue says nothing of it once a person gives the solution: the issue it named is asked about still,
    /// and is not fixed by that solution - in the session that took the answer, and in one that takes the run up after it. Red where the
    /// name stays in what the triage ended with: the question of the other issue is withdrawn for a fix that was never told of it.
    /// </summary>
    /// <param name="course">The course, which cannot say that two issues are one.</param>
    /// <param name="takenUp">Whether another session takes the run up before the other issue is answered.</param>
    [Theory]
    [InlineData("join", false)]
    [InlineData("join", true)]
    [InlineData("unproven", false)]
    [InlineData("unproven", true)]
    public async Task WhatARefusedAnswerNamed_SettlesNoOtherIssue_OnceAPersonGivesTheSolution(string course, bool takenUp)
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: work.md
                outputs: work.json
                raised: preExisting
            """);
        using var stood = new Stood(definition);
        var runner = new Runner()
            .As("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [FlowPreExistingTests.Issue("a broken test"), FlowPreExistingTests.Issue("a slow test")]))
            .As("triage", run =>
            {
                if (run.Spelling == "triage")
                {
                    return FlowPreExistingTests.AsksAbout(run.Issue!.Title);
                }

                var answer = FlowPreExistingTests.Course(course, run.Issue!.Title);
                (answer.Output!["joins"], answer.Output["duplicates"]) = (course == "join" ? "triage" : "", "triage");
                return answer;
            });
        var coordinator = stood.Session(runner);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        var failed = coordinator.OpenQuestions.Single(asked => asked.Kind == "failure");
        Assert.Contains("its answer's duplicates names 'triage'", failed.Problem, StringComparison.Ordinal);
        Assert.True(coordinator.TryAnswer(failed.Id, "fix", "pin the compiler", out var problem), problem);

        if (takenUp)
        {
            coordinator = stood.Session(runner);
        }

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        var open = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal((FlowQuestions.OlderIssue, coordinator.Instances["triage"].Id), (open.Kind, open.Instance));
        Assert.Same(coordinator.Instances["triage+2"], coordinator.Instances["recover"].RaisedBy);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover.mend"].State);

        Assert.True(coordinator.TryAnswer(open.Id, "ignore", null, out problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
    }

    /// <summary>
    /// A prompt that reads <c>source.direction</c> says the solution of the visit that is of, and its agent is told any other at
    /// its end: a handler that is an agent's step itself reads another's; one that loops reads its own; and one inside the
    /// recovery reads the recovery's.
    /// </summary>
    /// <param name="what">Which handler it is.</param>
    /// <param name="step">The agent's step told the solution.</param>
    /// <param name="atTheEnd">Whether at its prompt's end; else where the prompt reads it.</param>
    [Theory]
    [InlineData("alone", "mend+2", true)]
    [InlineData("loop", "mend+2#1.think", false)]
    [InlineData("inside", "recover.look", false)]
    public async Task APromptThatReadsTheVisitsSolution_IsToldEveryOtherAtItsEnd_AndNoneTwice(string what, string step, bool atTheEnd)
    {
        var definition = Parse(what switch
        {
            "alone" => Mending(Agent),
            "loop" => Mending("repeat:\n      until: 'think.go'\n      maxIterations: 1\n    steps:\n      - name: think\n        type: reason\n        prompt: work.md\n        outputs: work.json"),
            _ => Recovered("pause").Replace(
                "      type: reason\n      prompt: work.md\n      outputs: work.json\n",
                "      type: orient\n    - name: look\n      type: reason\n      prompt: work.md\n      outputs: work.json\n      on: {step: diagnose, outcome: success}\n",
                StringComparison.Ordinal),
        });
        var runner = new Runner().As("build", run => run.Visit < (what == "inside" ? 2 : 3) ? Red : Done).On("think", _ => Goes(true));
        var coordinator = Coordinator(definition, runner, prompt: "Given: {source.direction}.");
        await GoneOnAsync(coordinator, await AskedAsync(coordinator), "pin the compiler");

        Assert.Equal(atTheEnd ? "Given: ." + Told + "pin the compiler" : "Given: pin the compiler.", runner.Runs.Single(run => run.Step == step).Prompt);
    }

    /// <summary>
    /// <c>fix</c> alone is the solution recommended until a plan is there to be carried out: with the plan of another still at
    /// work, and where none was made of it.
    /// </summary>
    /// <param name="failed">Whether the step that plans failed; else it is at work.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFixBeforeAPlanIsMade_IsTheOneRecommended_AsItsQuestionSays(bool failed)
    {
        var planned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Runner()
            .On("think", times => times == 1 ? Red : Done)
            .On("planner", _ => failed ? Red : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: System.Text.Json.Nodes.JsonNode.Parse("""{"title": "t", "days": 3, "plan": "p"}""")))
            .After("planner", planned.Task);
        var coordinator = Coordinator(
            Parse($"name: flow\nsteps:\n  - name: think\n    {Agent}\n    onFailure: pause\n  - name: planner\n    {Agent}\n    raised: plan\n    skippable: true\n    onFailure: pause\n"),
            runner,
            new Advisor(new FlowAdvice("fix", "it reads it twice", "read the file once", Days: 2)));
        var asked = await AskedAsync(coordinator);
        Assert.True(coordinator.TryAnswer(asked.Id, "plan", "keep the reader open", out var problem), problem);

        if (failed)
        {
            planned.SetResult();
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            var plans = coordinator.OpenQuestions.Single(question => question.Id != asked.Id);
            Assert.Equal(["retry", "abort", "skip", "idea"], plans.Held.Select(option => option.Answer).Where(answer => answer != "workaround"));
            Assert.Equal("No 'fix' is offered: the step plans a solution chosen already", plans.Means);
            Assert.True(coordinator.TryAnswer(plans.Id, "skip", null, out problem), problem);
            Assert.Same(asked, await AskedAsync(coordinator));
        }

        Assert.Equal((true, 2m), (asked.Held[0].TextOptional, asked.Held[0].Days));
        Assert.True(coordinator.TryAnswer(asked.Id, "fix", null, out problem), problem);
        planned.TrySetResult();
        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

        Assert.Equal("Do the work." + Told + "read the file once", runner.Runs.Last(run => run.Step == "think").Prompt);
    }

    /// <summary>
    /// Each reason a question offers no <c>fix</c> for, said on it. A recovery of machine steps offers it once one of them reads
    /// the solution.
    /// </summary>
    /// <param name="what">What stands in the way.</param>
    /// <param name="why">What the question says; null where it offers one.</param>
    [Theory]
    [InlineData("configuration", "what is missing is yours to say in config.json, and no agent's work gives it")]
    [InlineData("always", "the step runs at the end of the run, where nothing sends the run back to it")]
    [InlineData("alwaysFold", "the step runs at the end of the run, where nothing sends the run back to it")]
    [InlineData("alwaysBound", "the step runs at the end of the run, where nothing sends the run back to it")]
    [InlineData("alwaysVisit", "the step runs at the end of the run, where nothing sends the run back to it")]
    [InlineData("targets", "the step works on one agent after another, and the answer is about one of them")]
    [InlineData("recoverys", "the step is one of the run's recovery, which never calls itself")]
    [InlineData("handler", "no agent works in 'mend', so it could carry no solution out")]
    [InlineData("machines", "no agent works in the run's recovery and no step of it reads source.direction, so nothing in it could carry a solution out")]
    [InlineData("machinesBound", "no agent works in the run's recovery and no step of it reads source.direction, so nothing in it could carry a solution out")]
    [InlineData("machinesVisit", "no agent works in the run's recovery and no step of it reads source.direction, so nothing in it could carry a solution out")]
    [InlineData("machinesReading", null)]
    public async Task EachReasonNoFixIsOffered_IsSaidOnTheQuestion(string what, string? why)
    {
        string Machines(string onFailure, string more = "") => Recovered(onFailure).Replace("type: reason\n      prompt: work.md\n      outputs: work.json\n", "type: orient\n" + more, StringComparison.Ordinal);

        var definition = Parse(what switch
        {
            "always" => Recovered("pause") + "\n    always: true",
            "alwaysBound" or "alwaysVisit" => Recovered("recover") + "\n    always: true",
            "alwaysFold" => Folding.Replace("    of: made\n", "    of: made\n    always: true\n", StringComparison.Ordinal),
            "targets" => Recovered("pause").Replace(
                "  - name: build\n    type: orient\n",
                "  - name: one\n    type: create-agent\n    agent: worker.md\n  - name: two\n    type: create-agent\n    agent: worker.md\n    dependsOn: [one]\n  - name: build\n    type: rebase\n    others: one\n    dependsOn: [two]\n",
                StringComparison.Ordinal),
            "recoverys" => Machines("recover", "      onFailure: pause\n"),
            "handler" => Mending("type: orient"),
            "machines" => Machines("pause"),
            "machinesBound" or "machinesVisit" => Machines("recover"),
            "machinesReading" => Machines("pause", "      when: \"source.direction != 'none'\"\n"),
            _ => Recovered("pause"),
        });
        var runner = new Runner()
            .On("build", _ => what == "configuration" ? Red with { Cause = OutcomeCause.Configuration } : Red)
            .On("fold", _ => Conflicts)
            .On("diagnose", _ => what is "recoverys" or "machinesVisit" or "alwaysBound" or "alwaysVisit" ? Red : Done);

        var coordinator = Coordinator(definition, runner);
        var asked = await AskedAsync(coordinator);

        if (what == "alwaysBound")
        {
            // The visit that failed is tried again, and the recovery is at its bound.
            Assert.True(coordinator.TryAnswer(asked.Id, "retry", null, out var problem), problem);
            asked = await AskedAsync(coordinator);
        }

        Assert.Equal(what is "alwaysBound" or "machinesBound" ? "recoveryBound" : what == "alwaysFold" ? "foldConflicts" : what == "handler" ? "visitBound" : "failure", asked.Kind);
        Assert.Equal(why is null, asked.Held.Any(option => option.Answer == "fix"));
        Assert.Equal(why is null ? null : $"No 'fix' is offered: {why}", asked.Means);
    }

    /// <summary>Where nothing in the run could carry a solution out, no <c>fix</c> is offered and the question says why.</summary>
    [Fact]
    public async Task WhereNothingCouldCarryASolutionOut_NoFixIsOffered_AndTheQuestionSaysWhy()
    {
        var alone = await AskedAsync(Coordinator(Parse("name: flow\nsteps:\n  - name: build\n    type: orient\n    onFailure: pause\n"), new Runner().On("build", _ => Red)));
        Assert.Equal(["retry", "abort", "idea"], alone.Held.Select(option => option.Answer));
        Assert.Equal("No 'fix' is offered: the workflow has no recovery, which would carry a solution out", alone.Means);

        var loop = await AskedAsync(Coordinator(Looped("orient"), new Runner().On("think", _ => Goes(false))));
        Assert.Equal(["more", "accept", "abort", "idea"], loop.Held.Select(option => option.Answer));
        Assert.Equal("No 'fix' is offered: no agent works in the loop, so nothing in it could carry a solution out", loop.Means);
    }

    /// <summary>A quick win stands straight after the solution it is beside, and is carried out as it is: the step told it, and what it leaves.</summary>
    [Fact]
    public async Task AQuickWin_StandsAfterTheSolution_AndIsToldAsTheWorkaroundItIs()
    {
        var runner = new Runner().On("think", times => Goes(times > 1));
        var quick = new FlowWorkaround("fix", "raise the limit", 0.5m, "why it is slow");
        var coordinator = Coordinator(Looped(), runner, new Advisor(new FlowAdvice("fix", "it is the cause", "split the file", Days: 1, Workaround: quick)));
        var asked = await AskedAsync(coordinator);

        Assert.Equal(["fix", "workaround", "more", "accept", "abort", "idea"], asked.Held.Select(option => option.Answer));
        Assert.True(coordinator.TryAnswer(asked.Id, "workaround", null, out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

        Assert.Equal("Do the work." + Told + quick.Told(), runner.Runs[^1].Prompt);
        Assert.Equal(("fix", "workaround", "why it is slow"), (asked.Given.Single().Answer, asked.Given.Single().Chosen, asked.Given.Single().Leaves));
    }

    /// <summary>No configuration answers <c>fix</c>, whose solution is a person's; and a word no question offers is refused, naming those it does.</summary>
    [Fact]
    public void AConfigurationAnswersNoFix_NorAWordNoQuestionOffers()
    {
        string[] Problems(string answer) => [.. WorkflowValidator.Validate(TestAdvice.Named(Parse(Recovered("recover") + $"\nanswers:\n  recoveryBound: {answer}\n")), hasCommitTemplate: true).Where(problem => problem.Contains("recoveryBound", StringComparison.Ordinal))];

        const string Persons = ": the solution it carries out is a person's to give or to take, and no line of a workflow says it. Its answers: 'more', 'skip', 'abort'.";

        Assert.Equal(["the workflow answers 'recoveryBound' with 'fix'" + Persons], Problems("fix"));
        Assert.Equal(["the workflow answers 'recoveryBound' with 'direct', which it does not offer. Its answers: 'more', 'skip', 'abort'."], Problems("direct"));
    }
}
