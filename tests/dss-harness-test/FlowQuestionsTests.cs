using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Every kind of question, its answers, and the answers a configuration gives: the nearest <c>answers</c> with
/// <c>times</c> and <c>then</c>, what a <c>fail</c> answer ends a step with, the kinds no configuration answers, the
/// fold family's questions over the verbs' own facts, and a <c>pause</c> step's answer with its text - all over fake
/// step runners, in memory.
/// </summary>
public sealed class FlowQuestionsTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A runner that answers each step as its test scripted it.</summary>
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <summary>Every run asked, whole.</summary>
        public List<FlowStepRun> Runs { get; } = [];

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = run => Task.FromResult(script(run));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script's latest word: a queue of results, each asked once.</summary>
        public FakeRunner Queue(string step, params FlowStepResult[] results)
        {
            var at = 0;
            _scripts[step] = run => Task.FromResult(results[Math.Min(at++, results.Length - 1)]);
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);
            Runs.Add(run);
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            return script(run);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// A fold family step's dry run, as its runner reports it over the verbs' own facts: each consent about the name at its
    /// place among <paramref name="named"/>, and a refusal's names the paths its merges conflict on.
    /// </summary>
    private static FlowStepResult Dry(RequestStanding standing, ConsentKind[] consents, string[] named, RefusalKind[] refusals, string summary)
        => FlowStepResult.Standing(new FlowDryRun(standing, consents, [.. consents.Select((consent, at) => new FlowNamed(consent, at < named.Length ? [named[at]] : []))], refusals, summary)
        {
            Conflicting = standing == RequestStanding.Refused ? named : [],
        });

    /// <summary>
    /// A question's record read back as the question the engine holds and written again is the same record, every member
    /// of it - who raised it and the agent, what an agent asked, the answers it takes with their texts, every answer with
    /// who gave it, through what, where, from which input and when it was replaced, the recommendation and the handler a
    /// bound is about: the one pair of conversions loses nothing, so no later write of the run's file ever does.
    /// </summary>
    [Fact]
    public void AQuestionsRecord_ReadAsAQuestionAndWrittenAgain_IsTheSameRecord()
    {
        var at = new DateTimeOffset(2026, 10, 21, 8, 30, 0, TimeSpan.Zero);
        var entry = new FlowQuestionEntry(
            "q7",
            "answered",
            "visitBound",
            at,
            [new AgentQuestion("which way?", "two ways stand", "the map", "the route", ["left", "right"], "left", "it is shorter")],
            [
                new FlowQuestionOption("more", "one more of what was bounded"),
                new FlowQuestionOption("fix", "the fix given", Text: true, TextOptional: true, Days: 1.5m),
                new FlowQuestionOption("workaround", "the check is loosened", Days: 0.5m, Leaves: "the cause"),
                new FlowQuestionOption("abort", "the run ends"),
                FlowQuestions.HeldOptionsOf("visitBound", null, [])[0],
            ],
            [
                new FlowAnswerRecord("more", at.AddMinutes(1), "go on", new FlowAnswerBy("person", "front-end"), "one more visit", at.AddMinutes(5)),
                new FlowAnswerRecord("more", at.AddMinutes(2), By: new FlowAnswerBy("configuration", Where: "step 'fix'")),
                new FlowAnswerRecord("accept", at.AddMinutes(3), By: new FlowAnswerBy("input", Input: "preapproved")),
                new FlowAnswerRecord("fix", at.AddMinutes(4), "mend the reader", new FlowAnswerBy("person"), Chosen: "idea", Idea: "the reader is wrong", Because: "the log shows it"),
                new FlowAnswerRecord("fix", at.AddMinutes(4), "the check is loosened", new FlowAnswerBy("person"), Chosen: "workaround", Leaves: "the cause"),
            ],
            new FlowQuestionRaisedBy("step", "rounds#2.items[1].build", "a3"),
            new FlowQuestionProblem("it failed again", "two visits of the fix", "'ship' waits on this"),
            new FlowRecommendation("given", "more", "go on", "the last visit narrowed it", "advisor", "advisor", "the advisor's model", "steps/build/advice/1", 1.5m, new FlowWorkaround("fix", "the check is loosened", 0.5m, "the cause")),
            "fix",
            FlowQuestions.How,
            [new FlowIdea("turn it off", at, FlowIdea.DoesNotHold, "front-end", "i1", "the check found a real fault", ["src/a.cs:12"], Advice: "steps/build/advice/2", Model: "the advisor's model")],
            [new FlowAsking("steps/build/advice/2", 1, 0.02, 1500), new FlowAsking("steps/build/advice/3", Uncounted: "its records do not read")]);

        var again = FlowQuestion.FromEntry(entry).ToEntry();

        Assert.Equal(JsonSerializer.Serialize(entry, JsonStateFile.Options), JsonSerializer.Serialize(again, JsonStateFile.Options));
    }

    /// <summary>
    /// The questions an agent asked are held, in a run's questions, to their record's own rule, as the answer that held them
    /// was: every text written, options no two alike, the recommendation among them; those a step's output wrote to less.
    /// </summary>
    [Fact]
    public void TheQuestionsAnAgentWrote_AreHeldToTheirRecordsOwnRule()
    {
        FlowQuestionEntry Of(string kind, params AgentQuestion?[] asked)
            => new(
                "q1",
                "open",
                kind,
                new DateTimeOffset(2026, 10, 21, 8, 30, 0, TimeSpan.Zero),
                asked!,
                [new FlowQuestionOption("approve", "the plan goes on"), new FlowQuestionOption("revise", "the plan is written again")],
                []);
        FlowQuestionEntry Entry(params AgentQuestion?[] asked) => Of("ask", asked);
        var asked = new AgentQuestion("which way?", "two ways stand", "the map", "the route", ["left", "right"], "left", "it is shorter");

        Assert.Null(Entry(asked).Problem());
        Assert.Equal("its questions[1].tried: is empty; say it, as the schema describes it", Entry(asked, asked with { Tried = "\t" }).Problem());
        Assert.Equal("its questions[0].options: holds 1 option, and a question offers at least 2", Entry(asked with { Options = ["left"] }).Problem());
        Assert.Equal("its questions[0]: is null", Entry([null]).Problem());
        Assert.Equal(
            "its question 'q1': its questions[0].recommended: \"up\" is none of the 2 options; recommend one of them, word for word",
            new FlowQuestionsFile(1, "r1", new DateTimeOffset(2026, 10, 21, 8, 30, 0, TimeSpan.Zero), [Entry(asked with { Recommended = "up" })]).Problem());

        // One a step's output wrote is shown as it stands, and held to what shows it alone.
        Assert.Null(Of("pause", asked with { Tried = "", Recommended = "up", Why = "" }).Problem());
        Assert.Equal("its questions[0].options: holds 1 option, and a question offers at least 2", Of("pause", asked with { Options = ["left"] }).Problem());
        Assert.Equal("its questions[1].problem: is empty; say it, as the schema describes it", Of("pause", asked, asked with { Problem = " " }).Problem());
        Assert.Equal("its questions[0]: is null", Of("pause", [null]).Problem());
    }

    /// <summary>Each kind's answers, as the coordinator offers them: the kind's own, and skip only where the step is skippable.</summary>
    [Fact]
    public void EachKindOffersItsOwnAnswers_AndSkipOnlyWhereTheStepIsSkippable()
    {
        var skippable = new WorkflowStep { Name = "s", Skippable = true };
        var plain = new WorkflowStep { Name = "s" };

        Assert.Equal(["retry", "more", "skip", "fail", "abort"], FlowQuestions.OptionsOf("turnLimit", skippable));
        Assert.Equal(["retry", "more", "fail", "abort"], FlowQuestions.OptionsOf("turnLimit", plain));
        Assert.Equal(["retry", "compact", "fail", "abort"], FlowQuestions.OptionsOf("contextLimit", plain));
        Assert.Equal(["fix", "merge", "retry", "fail", "abort"], FlowQuestions.OptionsOf("foldTwoChanges", plain));
        Assert.Equal(["fix", "retry", "fail", "abort"], FlowQuestions.OptionsOf("foldConflicts", plain));
        Assert.Equal(["more", "accept", "fail", "abort"], FlowQuestions.OptionsOf("checksPending", plain));
        Assert.Equal(["retry", "accept", "fail", "abort"], FlowQuestions.OptionsOf("noChecks", plain));
        Assert.Equal(["fix", "retry", "abort", "skip"], FlowQuestions.OptionsOf("failure", skippable));
        Assert.Equal(["fix", "retry", "abort"], FlowQuestions.OptionsOf("failure", plain));

        // A pause's options are its step's own, with abort - a first answer's - among them, so even a pause of one
        // option takes two.
        Assert.Equal(["approve", "revise", "abort"], FlowQuestions.OptionsOf("pause", new WorkflowStep { Name = "s", Options = ["approve", "revise"] }));
        Assert.Equal(["continue", "abort"], FlowQuestions.OptionsOf("pause", new WorkflowStep { Name = "s", Options = ["continue"] }));
    }

    /// <summary>A dry run that lacks consents raises the question of the first it lacks, a person's first among them.</summary>
    [Fact]
    public async Task ADryRunNeedingConsents_AsksOneAtATime_APersonsFirst()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: fold
                of: made
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var runner = new FakeRunner().On(
            "fold",
            Dry(
                RequestStanding.NeedsConsent,
                [ConsentKind.FoldNewRows, ConsentKind.FoldLostRows],
                ["row 12", "cell x"],
                [],
                "2 new rows, 1 lost cell"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var question = coordinator.OpenQuestions.Single();
        Assert.Equal("foldLostRows", question.Kind);
        Assert.Equal(["allow", "retry", "abort"], question.Options);
        Assert.Contains("2 new rows, 1 lost cell", question.Problem);
    }

    /// <summary>A dry run refused for conflicting merges alone raises foldConflicts, which is never answered merge; any other refusal fails the step 13.</summary>
    [Fact]
    public async Task ConflictingMergesAloneAskFoldConflicts_AnyOtherRefusalFailsTheStep()
    {
        var conflicts = Parse("""
            name: flow
            steps:
              - name: fold
                type: fold
                of: made
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var conflictRunner = new FakeRunner().On(
            "fold",
            Dry(RequestStanding.Refused, [], ["src/A.cs", "src/B.cs"], [RefusalKind.Conflict, RefusalKind.Conflict], "2 paths conflict"));
        var conflict = TestAdvice.Coordinator(conflicts, conflictRunner, new RunnerFacts(), new JumpingClock());

        var end = await conflict.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var question = conflict.OpenQuestions.Single();
        Assert.Equal("foldConflicts", question.Kind);
        Assert.Equal(["retry", "fail", "abort"], question.Options);
        Assert.Contains("src/A.cs", question.Problem);

        var refused = Parse("""
            name: flow
            steps:
              - name: fold
                type: fold
                of: made
                onFailure: continue
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var refusedRunner = new FakeRunner().On(
            "fold",
            Dry(RequestStanding.Refused, [], [], [RefusalKind.Conflict, RefusalKind.Other], "a path is refused"));
        var failed = TestAdvice.Coordinator(refused, refusedRunner, new RunnerFacts(), new JumpingClock());

        var other = await failed.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, other.Status);
        Assert.Empty(failed.OpenQuestions);
        var fold = failed.Instances["fold"];
        Assert.Equal(FlowInstanceState.Failed, fold.State);
        Assert.Equal(HarnessExit.Refused, fold.Exit);
        Assert.Equal("a path is refused", fold.Error);
    }

    /// <summary>The nearest answers wins: the step's own, then each group around it from the inside out, then the workflow's.</summary>
    [Fact]
    public async Task TheNearestAnswersWins_TheStepsThenTheGroupsThenTheOrchestrators()
    {
        var definition = Parse("""
            name: flow
            answers:
              loopBound: more
            steps:
              - name: rounds
                repeat:
                  until: done.ok
                  maxIterations: 1
                steps:
                  - name: done
                    type: orient
            """);
        var runner = new FakeRunner().On("done", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The workflow's answers gave one more; with no more to give and no then, the question is a person's.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);
        Assert.Equal(2, coordinator.Instances["rounds"].Children.Count);
    }

    /// <summary>A group's answers stand between its members' and the workflow's: a member with none of its own reads its group's.</summary>
    [Fact]
    public async Task AGroupSAnswersStandBetweenItsMembers_AndTheOrchestrators()
    {
        var definition = Parse("""
            name: flow
            answers:
              loopBound: more
            steps:
              - name: work
                steps:
                  - name: rounds
                    repeat:
                      until: done.ok
                      maxIterations: 1
                    steps:
                      - name: done
                        type: orient
                answers:
                  loopBound: accept
            """);
        var runner = new FakeRunner().On("done", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The group's accept ended the loop as it stood; no person was asked and no more iteration ran.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        var rounds = coordinator.Instances["work.rounds"];
        Assert.Single(rounds.Children);
        Assert.Equal(FlowInstanceState.Done, rounds.State);
        var given = coordinator.Questions.Single().Given.Single();
        Assert.Equal("accept", given.Answer);
        Assert.Equal("group 'work'", given.Where);
    }

    /// <summary>A counted answer is given its times and no more, and then what then names - and where none is named the question is a person's.</summary>
    [Fact]
    public async Task ACountedAnswerIsGivenItsTimes_ThenItsThen_OrAskedOfAPerson()
    {
        var definition = Parse("""
            name: flow
            answers:
              loopBound:
                answer: more
                times: 2
                then: accept
            steps:
              - name: rounds
                repeat:
                  until: done.ok
                  maxIterations: 1
                steps:
                  - name: done
                    type: orient
            """);
        var runner = new FakeRunner().On("done", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // Two mores were given (three iterations in all) and the third bound was answered accept: nobody was asked.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(coordinator.OpenQuestions);
        var rounds = coordinator.Instances["rounds"];
        Assert.Equal(3, rounds.Children.Count);
        Assert.Equal(FlowInstanceState.Done, rounds.State);

        // Every one of the three questions was answered by the configuration, and says so with where it is configured.
        Assert.Equal(3, coordinator.Questions.Count);
        Assert.All(coordinator.Questions, question =>
        {
            Assert.Equal("answered", question.State);
            var given = question.Given.Single();
            Assert.Equal("configuration", given.By);
            Assert.Equal("the orchestrator's answers", given.Where);
        });
        Assert.Equal(["more", "more", "accept"], coordinator.Questions.Select(question => question.Given[0].Answer));
    }

    /// <summary>The configuration's answer is given at once, and the step is never paused for it.</summary>
    [Fact]
    public async Task AConfiguredAnswerIsGivenAtOnce_AndTheStepIsNeverPausedForIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: fold
                of: made
                answers:
                  foldNewRows: allow
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var runner = new FakeRunner().Queue(
            "fold",
            Dry(RequestStanding.NeedsConsent, [ConsentKind.FoldNewRows], ["row 12"], [], "1 new row"),
            FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"rows": ["12"]}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var fold = coordinator.Instances["fold"];
        Assert.Equal(FlowInstanceState.Done, fold.State);
        Assert.Single(coordinator.Questions);
        Assert.Equal("answered", coordinator.Questions[0].State);
        Assert.Equal("allow", coordinator.Questions[0].Given[0].Answer);
        Assert.Equal("step 'fold'", coordinator.Questions[0].Given[0].Where);
        // The answer was handed to the runner, in the same attempt.
        var again = runner.Runs.Last(run => run.Step.Name == "fold");
        Assert.Equal(1, again.Attempt);
        Assert.Equal(["allow"], again.Answers.Select(answer => answer.Answer));
    }

    /// <summary>A lost row and a cell both changed are a person's alone: no answers anywhere give them.</summary>
    [Fact]
    public async Task ALostRowAndAnOverCellAreAPersons_WhateverTheConfigurationSays()
    {
        var definition = Parse("""
            name: flow
            answers:
              foldLostRows: allow
            steps:
              - name: fold
                type: fold
                of: made
                answers:
                  foldOverCells: allow
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var runner = new FakeRunner().Queue(
            "fold",
            Dry(RequestStanding.NeedsConsent, [ConsentKind.FoldLostRows], ["cell x"], [], "1 lost cell"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var question = coordinator.OpenQuestions.Single();
        Assert.Equal("foldLostRows", question.Kind);
        Assert.Empty(question.Given);
    }

    /// <summary>
    /// A configured answer is given only where the question offers it: a then of skip, on a step that is not skippable,
    /// is no answer the question takes, so a person is asked - the step is never ended skipped against its own word.
    /// </summary>
    [Fact]
    public async Task AConfiguredAnswerTheQuestionDoesNotOffer_IsAskedOfAPerson()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                answers:
                  turnLimit:
                    answer: retry
                    times: 1
                    then: skip
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new FakeRunner().On("think", FlowStepResult.AtLimit("turns", "12 turns"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The counted retry was given once; the then is no answer of this question, so it is open for a person.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal("turnLimit", asked.Kind);
        Assert.Empty(asked.Given);
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["think"].State);
        Assert.Equal(["think", "think"], runner.Started);
        Assert.False(coordinator.Instances.ContainsKey("after"));
    }

    /// <summary>
    /// Two sets a person answered in one second - which their times, kept to the second, cannot tell apart - are told
    /// apart by the order the run recorded them in: the last set answered is the one recorded last, wherever the file
    /// holds it.
    /// </summary>
    [Fact]
    public void TheLastSetAnswered_InOneSecond_IsTheOneRecordedLast()
    {
        var second = new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.Zero);

        FlowQuestionEntry Answered(string id, int order)
            => new(id, "answered", "pause", second, [], [new("go", "goes on"), new("stay", "stays")], [new FlowAnswerRecord("go", second, By: new FlowAnswerBy("person"), Order: order)]);

        Assert.Equal("q2", FlowAnswerRules.LastSetAnswered([Answered("q1", 1), Answered("q2", 2)])!.Id);
        Assert.Equal("q1", FlowAnswerRules.LastSetAnswered([Answered("q1", 2), Answered("q2", 1)])!.Id);
    }

    /// <summary>
    /// The engine numbers every answer it records in the order it records them, and its record keeps the number: two
    /// questions open at once, answered in one instant, leave as the last set the one answered last - in the engine, and
    /// read back from <c>questions.jsonl</c> as the command reads it.
    /// </summary>
    [Fact]
    public async Task AnswersRecordedInOneInstant_AreNumberedInTheOrderTaken_AndTheLastSetIsTheOneAnsweredLast()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: pause
                question: the first?
                options: [go, stay]
              - name: second
                type: pause
                question: the second?
                options: [go, stay]
            """);
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new ManualClock());

        await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var first = coordinator.OpenQuestions.Single(question => question.AskedBy(coordinator) == "first");
        var second = coordinator.OpenQuestions.Single(question => question.AskedBy(coordinator) == "second");

        // The first raised is answered first, the second last: file order and answer order agree, and only the order
        // the answers were recorded in can say which is last, for both carry the one instant.
        Assert.Equal(["q1", "q2"], coordinator.Questions.Select(question => question.Id));
        Assert.True(coordinator.TryAnswer(first.Id, "go", out _));
        Assert.True(coordinator.TryAnswer(second.Id, "stay", out _));

        var entries = coordinator.Questions.Select(question => question.ToEntry()).ToList();
        var file = new FlowQuestionsFile(1, "r1", DateTimeOffset.UnixEpoch, entries);
        var read = JsonSerializer.Deserialize<FlowQuestionsFile>(JsonSerializer.Serialize(file, JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Equal([1, 2], entries.Select(entry => Assert.Single(entry.Answers).Order));
        Assert.Equal(second.Id, FlowAnswerRules.LastSetAnswered(entries)!.Id);
        Assert.Equal(second.Id, FlowAnswerRules.LastSetAnswered(read.Questions)!.Id);
    }

    /// <summary>Each change a question makes of what its record says, by the member or the method that makes it.</summary>
    private static readonly Dictionary<string, Action<FlowQuestion>> QuestionChanges = new(StringComparer.Ordinal)
    {
        [nameof(FlowQuestion.State)] = question => question.State = "withdrawn",
        [nameof(FlowQuestion.RaisedAt)] = question => question.RaisedAt = DateTimeOffset.UnixEpoch.AddDays(1),
        [nameof(FlowQuestion.Tried)] = question => question.Tried = "it was asked again",
        [nameof(FlowQuestion.Means)] = question => question.Means = "the run goes on",
        [nameof(FlowQuestion.Held)] = question => question.Held = [new FlowQuestionOption("go", "go on"), new FlowQuestionOption("end", "end here")],
        [nameof(FlowQuestion.Handler)] = question => question.Handler = "repair",
        [nameof(FlowQuestion.Loop)] = question => question.Loop = "rounds",
        [nameof(FlowQuestion.RaisedBy)] = question => question.RaisedBy = new FlowQuestionRaisedBy("agent", "one", "a1"),
        [nameof(FlowQuestion.AgentQuestions)] = question => question.AgentQuestions = [new DssHarness.Core.Agents.AgentQuestion("Which?", "two fit", "nothing", "the plan", ["one", "two"], "one", "it is smaller")],
        [nameof(FlowQuestion.Recommendation)] = question => question.Recommendation = new FlowRecommendation("given", "go", Why: "the work is done"),
        [nameof(FlowQuestion.Type)] = question => question.Type = FlowQuestions.YesNo,
        [nameof(FlowQuestion.Ideas)] = question => question.Ideas = [new FlowIdea("wait a day", DateTimeOffset.UnixEpoch)],
        [nameof(FlowQuestion.Askings)] = question => question.Askings = [new FlowAsking("steps/one/advice/1")],
        [nameof(FlowQuestion.Plan)] = question => question.Plan = OrchestratorLayout.FixPlanNameOf(question.Id),
        [nameof(FlowQuestion.Blocks)] = question => question.SayItIsFixedNow(new FlowBlocker("one", "it stops", "a hole")),
        [nameof(FlowQuestion.Approves)] = question => question.Approves = new FlowApproves(["go"], [new FlowSubmodule("lib", "forge.example/team/lib")]),
        [nameof(FlowQuestion.Before)] = question => question.Before = "two",
        [nameof(FlowQuestion.Withdrawn)] = question => question.WithdrawnFor("it was fixed"),
        [nameof(FlowQuestion.Problem)] = question => question.SayItIsFixedNow(new FlowBlocker("two", "it stops", "a hole")),
        [nameof(FlowQuestion.Give)] = question => question.Give(new FlowAnswerEntry("go", null, "person", null)),
        [nameof(FlowQuestion.Change)] = question => question.Change(question.Given[^1], "stay", null, "front-end", DateTimeOffset.UnixEpoch.AddDays(2), "u1", null, 2),
    };

    /// <summary>The name of each change a question makes of what its record says.</summary>
    public static TheoryData<string> QuestionChangeNames() => [.. QuestionChanges.Keys];

    private static FlowQuestion Raised(string id)
        => new(id, "pause", "one", "may it go ahead?", ["go", "stay"]) { RaisedAt = DateTimeOffset.UnixEpoch };

    private static string Text(object? written) => JsonSerializer.Serialize(written, JsonStateFile.Options);

    /// <summary>
    /// A question the run holds tells of each change of what its record says, whatever makes it: the next time the questions
    /// are said, it stands there as it is, every other as it was said before, the very entry.
    /// </summary>
    [Theory]
    [MemberData(nameof(QuestionChangeNames))]
    public void AQuestionThatChanges_IsSaidAgainAsItStands_AndNoOther(string change)
    {
        var said = new FlowQuestionsSaid();
        var asked = Raised("q1");
        asked.Give(new FlowAnswerEntry("go", null, "person", null, Order: 1));
        said.Hold(asked);
        said.Hold(Raised("q2"));
        var before = said.Say();

        QuestionChanges[change](asked);
        var after = said.Say();

        Assert.Equal(["q1", "q2"], after.Questions.Select(question => question.Id));
        Assert.NotEqual(Text(before.Of("q1")), Text(after.Of("q1")));
        Assert.Equal(Text(asked.ToEntry()), Text(after.Of("q1")));
        Assert.Same(before.Of("q2"), after.Of("q2"));
        Assert.Same(after, said.Say());
    }

    /// <summary>Every member of a question that is set anew is one the row above changes, so none is ever set untold.</summary>
    [Fact]
    public void EveryMemberOfAQuestionSetAnew_IsHeldToTellOfIt()
        => Assert.Equal(
            QuestionChanges.Keys.Except([nameof(FlowQuestion.Give), nameof(FlowQuestion.Change)]).Order(StringComparer.Ordinal),
            typeof(FlowQuestion).GetProperties().Where(member => member.CanWrite).Select(member => member.Name).Order(StringComparer.Ordinal));

    /// <summary>
    /// The questions a session takes up from its record are said as the record holds them until one changes - the same value,
    /// so a write of them writes nothing - and one raised after stands after them; an answer refused is said after those the
    /// record refused.
    /// </summary>
    [Fact]
    public void QuestionsTakenUpFromTheirRecord_AreSaidAgainOnlyOnceTheyChange()
    {
        FlowRefusedAnswer Refusal(string inbox) => new(inbox, "q1", "go", DateTimeOffset.UnixEpoch, "it is not open");
        FlowQuestionEntry[] held = [Raised("q1").ToEntry(), Raised("q2").ToEntry()];
        var said = new FlowQuestionsSaid();
        said.GoOnWith(held, [Refusal("e1")]);
        var taken = held.Select(FlowQuestion.FromEntry).ToList();
        taken.ForEach(said.Hold);

        var first = said.Say();

        Assert.Same(held[0], first.Questions[0]);
        Assert.Same(held[1], first.Questions[1]);
        Assert.Same(first, said.Say());

        taken[1].State = "answered";
        said.Hold(Raised("q3"));
        said.Refuse(Refusal("e2"));
        var then = said.Say();

        Assert.Equal([("q1", "open"), ("q2", "answered"), ("q3", "open")], then.Questions.Select(question => (question.Id, question.State)));
        Assert.Same(held[0], then.Questions[0]);
        Assert.Equal(["e1", "e2"], then.Refused!.Select(refused => refused.Inbox));
        Assert.Equal(["e1", "e2"], new[] { "e1", "e2" }.Select(inbox => said.Weighed(inbox).Refused?.Inbox));

        said.Refuse(Refusal("e3"));

        Assert.Equal(["e1", "e2", "e3"], said.Say().Refused!.Select(refused => refused.Inbox));
    }

    /// <summary>What saying one question that changed costs, the steps it takes, is the same among ten questions and among ten thousand.</summary>
    [Fact]
    public void SayingAQuestionThatChanged_CostsTheSame_HoweverManyTheRunRaised()
    {
        var costs = new List<long>();

        foreach (var held in new[] { 10, 10_000 })
        {
            var said = new FlowQuestionsSaid();
            var raised = Enumerable.Range(1, held).Select(n => Raised(FlowQuestionIds.Of(n))).ToList();
            raised.ForEach(said.Hold);
            _ = said.Say();

            raised[6].State = "answered";
            costs.Add(DssHarness.Core.Work.Counted(() => Assert.Equal("answered", said.Say().Of("q7")!.State)));
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0] > 0);
    }

    /// <summary>A pause step answered with no text holds an empty text, as the plan says: a prompt that reads it reads nothing, never "null".</summary>
    [Fact]
    public async Task APauseAnsweredWithNoText_HoldsAnEmptyText()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: may it go ahead?
                options: [approve, revise]
            """);
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());

        await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "approve", out _));

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(string.Empty, coordinator.Instances["approval"].Output!["text"]!.GetValue<string>());
    }

    /// <summary>A fail answer ends the step failed with the question's text, its kind as its question fact, and the code the table of codes gives.</summary>
    [Fact]
    public async Task AFailAnswerEndsTheStepFailed_WithItsKindAndCode_AndTheOnFailureDecides()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onFailure: continue
                answers:
                  turnLimit: fail
              - name: reads
                type: orient
                dependsOn: [think]
                when: think.question == 'turnLimit'
            """);
        var runner = new FakeRunner().On("think", FlowStepResult.AtLimit("turns", "12 turns"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Failed, think.State);
        Assert.Equal(HarnessExit.CommandFailed, think.Exit);
        Assert.Equal("turnLimit", think.EndedByQuestion);
        Assert.Contains("12 turns", think.Error);
        // The failure was passed over, not retried and not stopped for: the answer was that the step fails.
        Assert.True(think.PassedOver);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 step failed and was passed over: think", end.Summary);
        // The fact a handler reads: the kind of the question that ended it.
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["reads"].State);
    }

    /// <summary>A reason step's limit asks and is no failure: more goes on in the same attempt, retry begins a new one, compact keeps the attempt.</summary>
    [Fact]
    public async Task AReasonStepAtItsLimit_AsksAndIsNoFailure()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().Queue(
            "think",
            FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true },
            FlowStepResult.AtLimit("context", "the conversation filled it") with { StoredConversation = true },
            FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var first = coordinator.OpenQuestions.Single();
        Assert.Equal("turnLimit", first.Kind);
        // A stored conversation of the attempt can be handed, so more of it is offered.
        Assert.Equal(["retry", "more", "fail", "abort"], first.Options);

        Assert.True(coordinator.TryAnswer(first.Id, "more", out var more));
        Assert.Null(more);

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var second = coordinator.OpenQuestions.Single();
        Assert.Equal("contextLimit", second.Kind);
        Assert.Equal(["retry", "compact", "fail", "abort"], second.Options);

        Assert.True(coordinator.TryAnswer(second.Id, "compact", out _));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // more and compact went on in the same attempt: the step finished on its first, and the whole run is done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Done, think.State);
        Assert.Equal(1, think.Attempt);
        var asked = runner.Runs.Where(run => run.Step.Name == "think").ToList();
        Assert.Equal(3, asked.Count);
        Assert.All(asked, run => Assert.Equal(1, run.Attempt));
        Assert.Equal(["more", "compact"], asked[2].Answers.Select(answer => answer.Answer));
    }

    /// <summary>
    /// A context's limit answered compact while progress goes on as long as each conversation came further, however many they
    /// are, and is asked of a person at the first that did not, the question saying so. Red where a count ends it, or a
    /// conversation that came to nothing is compacted again.
    /// </summary>
    [Fact]
    public async Task AContextAnsweredWhileProgress_GoesOnWhileTheWorkMoves_AndAsksOnceItDoesNot()
    {
        var definition = Parse("""
            name: flow
            answers:
              contextLimit:
                answer: compact
                while: progress
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        static FlowStepResult Full(params string[] came) => FlowStepResult.AtLimit("context", "nearly full") with
        {
            Attempt = new FlowStepAttempt(1) { Conversations = [new FlowStepConversation(900, 1000, FlowStepConversation.HandedOff, came)] },
        };
        var runner = new FakeRunner().Queue("think", Full("its tree changed"), Full("its tree changed"), Full("it read 1 place(s) of the code no conversation before it had"), Full());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(4, runner.Runs.Count(run => run.Step.Name == "think"));
        Assert.All(runner.Runs.Where(run => run.Step.Name == "think"), run => Assert.Equal(1, run.Attempt));
        var asked = coordinator.OpenQuestions.Single();
        Assert.Equal($"'think' reached its context (nearly full); {FlowStepConversation.CameNoFurther}", asked.Problem);
        Assert.Equal([1, 1, 1, 0], coordinator.Instances["think"].Measure!.EntryOf(1)!.Conversations!.Select(one => one.Progress!.Count));
    }

    /// <summary>
    /// A step whose agent handed its work off as its conversation came near its context goes on by what the agent left: the
    /// attempt after it is given the agent's own account, never the engine's line in its place. Red where the coordinator writes
    /// its own (FlowStepResult.LimitHandoff).
    /// </summary>
    [Fact]
    public async Task AStepHandedOffAtItsContext_GivesTheNextAttemptWhatItsAgentLeft()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().Queue(
            "think",
            FlowStepResult.AtLimit("context", "nearly full") with { LimitHandoff = "Done: a. Left: b." },
            FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var asked = coordinator.OpenQuestions.Single();

        Assert.Equal(("contextLimit", "'think' reached its context (nearly full)"), (asked.Kind, asked.Problem));
        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Done: a. Left: b.", runner.Runs.Last(run => run.Step.Name == "think").Handoff);
    }

    /// <summary>
    /// A reason step's limit offers <c>more</c> only where a stored conversation of the attempt can be handed: a runner
    /// that says one is there offers it, and the answer goes on in the same attempt as every answer that lets the step's
    /// work go on does.
    /// </summary>
    [Fact]
    public async Task AReasonStepAtItsLimit_WhereAStoredConversationCanBeHanded_OffersMore()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().Queue(
            "think",
            FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true },
            FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var first = coordinator.OpenQuestions.Single();
        Assert.Equal("turnLimit", first.Kind);
        Assert.Equal(["retry", "more", "fail", "abort"], first.Options);

        Assert.True(coordinator.TryAnswer(first.Id, "more", out _));
        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A wait for checks asks by what it found, and its fail answer ends the step with the code each reading gives.</summary>
    [Fact]
    public async Task AWaitForChecks_AsksByWhatItFound_AndFailsWithTheCodeOfItsReading()
    {
        var none = Parse("""
            name: flow
            steps:
              - name: wait
                type: ci-wait
                answers:
                  noChecks: fail
            """);
        var noneCoordinator = TestAdvice.Coordinator(
            none,
            new FakeRunner().On("wait", FlowStepResult.Found("none", "no check appeared in 300 s")),
            new RunnerFacts(),
            new JumpingClock());

        await noneCoordinator.EndsAsync(TestContext.Current.CancellationToken);

        var wait = noneCoordinator.Instances["wait"];
        Assert.Equal(FlowInstanceState.Failed, wait.State);
        Assert.Equal(2, wait.Exit);
        Assert.Equal("noChecks", wait.EndedByQuestion);

        var pending = Parse("""
            name: flow
            steps:
              - name: wait
                type: ci-wait
                answers:
                  checksPending: fail
            """);
        var pendingCoordinator = TestAdvice.Coordinator(
            pending,
            new FakeRunner().On("wait", FlowStepResult.Found("pending", "still running at 60 minutes")),
            new RunnerFacts(),
            new JumpingClock());

        await pendingCoordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(21, pendingCoordinator.Instances["wait"].Exit);
        Assert.Equal("checksPending", pendingCoordinator.Instances["wait"].EndedByQuestion);
    }

    /// <summary>A pause step's option that names its text needs one, and one that names none refuses it; its answer and text are its output.</summary>
    [Fact]
    public async Task APauseStepOptionThatNamesItsTextNeedsIt_AndItsAnswerAndTextAreItsOutput()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
                required: true
            steps:
              - name: approval
                type: pause
                question: may the plan go ahead, given {input.request}?
                options: [approve, revise]
                text: [revise]
              - name: after
                type: orient
                dependsOn: [approval]
                when: approval.text != null
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), new Dictionary<string, string> { ["request"] = "the parser item" });

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = coordinator.OpenQuestions.Single();
        Assert.Equal("pause", asked.Kind);
        Assert.Equal("may the plan go ahead, given the parser item?", asked.Problem);

        Assert.False(coordinator.TryAnswer(asked.Id, "revise", out var without));
        Assert.Equal("'revise' is an answer 'q1' takes with a text; give one", without);
        Assert.False(coordinator.TryAnswer(asked.Id, "approve", "words", out var with));
        Assert.Equal("'approve' is an answer 'q1' takes with no text; give none", with);
        Assert.True(coordinator.TryAnswer(asked.Id, "revise", "split the parser item in two", out _));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var approval = coordinator.Instances["approval"];
        Assert.Equal(FlowInstanceState.Done, approval.State);
        Assert.Null(approval.Exit);
        Assert.Equal("""{"answer":"revise","text":"split the parser item in two"}""", approval.Output!.ToJsonString());
        // The steps after it read the text as any output.
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>A pause step that says person takes no configured answer - not its own, and none from outside it.</summary>
    [Fact]
    public async Task APauseStepThatSaysPerson_TakesNoConfiguredAnswer()
    {
        var definition = Parse("""
            name: flow
            answers:
              pause: revise
            steps:
              - name: approval
                type: pause
                question: may it go ahead?
                options: [approve, revise]
                person: true
                answers:
                  pause: approve
            """);
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The step says a person answers it: neither the workflow's answer nor its own is given.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = coordinator.OpenQuestions.Single();
        Assert.Empty(asked.Given);
        Assert.True(coordinator.TryAnswer(asked.Id, "approve", out _));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("person", coordinator.Questions[0].Given[0].By);
    }

    /// <summary>A configured pause answer on the step alone is given at once; abort is taken for any question, a pause step's among them.</summary>
    [Fact]
    public async Task APauseStepIsAnsweredOnItself_Alone_AndAbortIsAlwaysTaken()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: may it go ahead?
                options: [approve, revise]
                answers:
                  pause: approve
            """);
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("approve", coordinator.Instances["approval"].Output!["answer"]!.GetValue<string>());

        var abortable = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: may it go ahead?
                options: [approve, revise]
            """);
        var aborting = TestAdvice.Coordinator(abortable, new FakeRunner(), new RunnerFacts(), new JumpingClock());

        await aborting.EndsAsync(TestContext.Current.CancellationToken);

        // abort stands among no options, and is taken all the same: it ends the run as a hard stop does - stopped - and
        // settles nothing: the question is open again, with the abort kept among its answers, and its step waits on it.
        Assert.True(aborting.TryAnswer(aborting.OpenQuestions.Single().Id, "abort", out _));

        end = await aborting.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal("stopped", end.Summary);
        var approval = aborting.Instances["approval"];
        Assert.Equal(FlowInstanceState.Paused, approval.State);
        var reopened = Assert.Single(aborting.OpenQuestions);
        Assert.Equal("q1", reopened.Id);
        Assert.Equal("q1", approval.WaitingQuestion);
        Assert.Equal(["abort"], reopened.Given.Select(given => given.Answer));

        // The resume waits on it, and goes on once it is answered.
        end = await aborting.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("paused; waiting on q1", end.Summary);
        Assert.True(aborting.TryAnswer("q1", "approve", out _));

        end = await aborting.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["abort", "approve"], reopened.Given.Select(given => given.Answer));
    }

    /// <summary>A counted answer is counted per place - one step instance - so a retry it itself creates spends the same count.</summary>
    [Fact]
    public async Task ACountedAnswerIsCountedPerPlace_OfOneStepInstance()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: fold
                of: made
                answers:
                  foldConflicts:
                    answer: retry
                    times: 2
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var runner = new FakeRunner().Queue(
            "fold",
            Dry(RequestStanding.Refused, [], ["src/A.cs"], [RefusalKind.Conflict], "1 path conflicts"),
            Dry(RequestStanding.Refused, [], ["src/A.cs"], [RefusalKind.Conflict], "1 path conflicts"),
            Dry(RequestStanding.Refused, [], ["src/A.cs"], [RefusalKind.Conflict], "1 path conflicts"),
            Dry(RequestStanding.Refused, [], ["src/A.cs"], [RefusalKind.Conflict], "1 path conflicts"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        // Two conflicts were retried by the configuration, across the attempts its answers created; the third, with
        // the count spent and no then, is a person's.
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var questions = coordinator.Questions;
        Assert.Equal(3, questions.Count);
        Assert.Equal("configuration", questions[0].Given[0].By);
        Assert.Equal("configuration", questions[1].Given[0].By);
        Assert.Empty(questions[2].Given);
        Assert.Equal(3, coordinator.Instances["fold"].Attempt);
    }

    /// <summary>A question a pause step's template cannot fill fails the step, as any step its template breaks.</summary>
    [Fact]
    public async Task APauseStepWhoseQuestionCannotBeFilled_FailsTheStep()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: may {nothing.here} go ahead?
                options: [approve]
                onFailure: continue
            """);
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var approval = coordinator.Instances["approval"];
        Assert.Equal(FlowInstanceState.Failed, approval.State);
        Assert.Equal(HarnessExit.ConfigInvalid, approval.Exit);
        Assert.Equal("expression 'question' of 'approval': '{nothing.here}' reads nothing", approval.Error);
    }

    /// <summary>A pause step answered at once does not end the session over what follows it: its dependents run.</summary>
    [Fact]
    public async Task APauseStepAnsweredAtOnce_ItsDependentsRun()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: may it go ahead?
                options: [approve, revise]
                answers:
                  pause: approve
              - name: after
                type: orient
                dependsOn: [approval]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["after"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>A pause step whose question cannot be filled, inside a group that passes failures over: the group ends, what follows runs, and the failure is counted.</summary>
    [Fact]
    public async Task AnUnfillablePauseStepInsideAGroup_TheGroupEndsAndWhatFollowsRuns()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                onFailure: continue
                steps:
                  - name: approval
                    type: pause
                    question: may {nothing.here} go ahead?
                    options: [approve]
              - name: after
                type: orient
                dependsOn: [work]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["after"], runner.Started);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["work.approval"].State);
        Assert.True(coordinator.Instances["work"].PassedOver);
        Assert.Contains("work", end.Summary);
    }

    /// <summary>A repeat whose until reads nothing - a member no step wrote - fails its group, as an unreadable expression fails any step.</summary>
    [Fact]
    public async Task ARepeatWhoseUntilReadsNothing_FailsItsGroup()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: done.absent
                  maxIterations: 2
                steps:
                  - name: done
                    type: orient
            """);
        var runner = new FakeRunner().On("done", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        var rounds = coordinator.Instances["rounds"];
        Assert.Equal(FlowInstanceState.Failed, rounds.State);
        Assert.Equal(HarnessExit.ConfigInvalid, rounds.Exit);
        Assert.Equal("expression 'repeat.until' of 'rounds#1': 'done.absent' reads nothing", rounds.Error);
    }

    /// <summary>An agent's questions are left to it or answered in the person's own words: <c>idea</c> takes a text, <c>decide</c> and <c>abort</c> take none.</summary>
    [Fact]
    public void AnAgentsAnswer_IsThePersonsOwnWords_AndDecideTakesNone()
        => Assert.Equal(
            [("decide", false), ("abort", false), ("idea", true)],
            FlowQuestions.HeldOptionsOf("ask", step: null, ["decide", "abort"]).Select(option => (option.Answer, option.Text)));

    /// <summary>
    /// Each answer of every kind of question the engine asks says what it does, in words of its own kind's: none is left to
    /// what is said of an option a workflow declares, and no two answers of one question say the same. A pause step's own
    /// options, whatever they are called, are said by what the run does with them, and with a text where they take one.
    /// </summary>
    [Fact]
    public void EveryAnswerOfEveryKind_SaysWhatItDoes()
    {
        var steps = Parse("""
            name: flow
            steps:
              - name: work
                type: ci-read
                skippable: true
              - name: approval
                type: pause
                question: 'Answer approve to have it built, or revise with what to change.'
                options: [approve, revise, skip]
                text: [revise]
            """).Steps;

        foreach (var kind in WorkflowValidator.QuestionKinds.Where(kind => kind != "pause"))
        {
            var held = FlowQuestions.HeldOptionsOf(kind, steps[0], FlowQuestions.OptionsOf(kind, steps[0]));

            Assert.All(held, option => Assert.False(
                string.IsNullOrWhiteSpace(option.Does) || option.Does == FlowAnswerDoes.OfAPause(option.Answer, option.Text),
                $"{kind}: '{option.Answer}' says nothing of its own: {option.Does}"));
            Assert.Equal(held.Count, held.Select(option => option.Does).Distinct(StringComparer.Ordinal).Count());
        }

        Assert.Equal(
            [
                ("approve", "the run goes on, and the steps after this one go by the answer 'approve'", false),
                ("revise", "the run goes on, and the steps after this one go by the answer 'revise' and by the text you give with it", true),
                ("skip", "the run goes on, and the steps after this one go by the answer 'skip'", false),
                ("abort", "the run stops here: what is running is ended, and nothing more is started", false),
                ("idea", FlowAnswerDoes.Of("pause", "idea"), true),
            ],
            FlowQuestions.HeldOptionsOf("pause", steps[1], FlowQuestions.OptionsOf("pause", steps[1])).Select(option => (option.Answer, option.Does, option.Text)));
    }

    /// <summary>
    /// The questions a pause step shows under its own are read from the upstream output its <c>questions</c> names,
    /// each element in the shape of a question; one that recommends outside its choices is shown as it is with a line
    /// under it saying so, and a list that is not questions fails the step.
    /// </summary>
    [Fact]
    public async Task APauseStepShowsTheQuestionsAnUpstreamStepWrote_UnderItsOwn()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: intake
                type: reason
                prompt: work.md
                outputs: work.json
              - name: blocked
                type: pause
                dependsOn: [intake]
                question: 'Answer continue, with what you decide for each.'
                questions: 'intake.stops'
                options: [continue]
            """);
        var runner = new FakeRunner().On("intake", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""
            {"stops": [
              {"question": "which database?", "problem": "two are configured", "tried": "the config", "means": "the item waits",
               "options": ["postgres", "sqlite"], "recommended": "postgres", "why": "it is already running"},
              {"question": "whose sign-off?", "problem": "none named", "tried": "the plan", "means": "the merge waits",
               "options": ["yours", "mine"], "recommended": "theirs", "why": "a person said so"},
              {"question": "which region?", "problem": "two are named", "options": ["east", "west"], "recommended": 2, "why": "it is nearer"},
              {"question": "which size?", "problem": "two are named", "options": ["small", "large"], "recommended": 3, "why": ""},
              {"question": "drop it?", "problem": "it is old", "options": ["yes: it goes", "no: it stays"], "recommended": 2, "why": "it is read", "type": "yesNo", "days": 2, "workaround": null},
              {"question": "which way?", "problem": "two stand", "options": ["yes: left", "no: right"], "recommended": 1, "why": "it is shorter", "type": "yesNo", "days": 1,
               "workaround": {"does": "go round", "days": 0.5, "leaves": "it stays shut"}},
              {"question": "which door?", "problem": "two stand", "options": ["left", "right"], "recommended": 1, "why": "it is open", "type": "maybe", "days": "two",
               "workaround": {"does": "go round", "days": 0, "leaves": "it stays shut"}}
            ]}
            """)));
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var open = coordinator.OpenQuestions.Single();

        Assert.Equal("pause", open.Kind);
        Assert.Equal("which database?", open.AgentQuestions[0].Question);
        Assert.Equal("postgres", open.AgentQuestions[0].Recommended);
        Assert.Equal("whose sign-off?", open.AgentQuestions[1].Question);

        // A recommendation outside its own choices is shown as it stands, with a line under it saying so.
        Assert.Contains("'theirs', which is not among its own choices", open.AgentQuestions[1].Why, StringComparison.Ordinal);

        // One named by its place among the choices is shown by its words.
        Assert.Equal("west", open.AgentQuestions[2].Recommended);
        Assert.Contains("'choice 3', which is not among its own choices", open.AgentQuestions[3].Why, StringComparison.Ordinal);

        // Its type, its days and its quick win are shown where they are one: a yes and a no beside a quick win is asked how, and
        // what is none of them is left out, as a schema that asks for none leaves it.
        Assert.Equal(
            [(null, null, null), (null, null, null), (null, null, null), (null, null, null), ("yesNo", 2m, null), ("how", 1m, new AgentWorkaround("go round", 0.5m, "it stays shut")), (null, null, (AgentWorkaround?)null)],
            open.AgentQuestions.Select(question => (question.Type, question.Days, question.Workaround)));
        Assert.Equal(open.AgentQuestions.Select(question => question.Recommended), harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Single().Questions.Select(question => question.Recommended));

        Assert.True(coordinator.TryAnswer(open.Id, "continue", null, out _));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A pause step's <c>questions</c> that yields an element no question is fails the step, as a template that breaks does.</summary>
    [Fact]
    public async Task APauseStepsQuestionsThatYieldNoQuestion_FailsTheStep()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: intake
                type: reason
                prompt: work.md
                outputs: work.json
              - name: blocked
                type: pause
                dependsOn: [intake]
                question: 'Answer continue.'
                questions: 'intake.stops'
                options: [continue]
            """);
        var runner = new FakeRunner().On("intake", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"stops": ["just a string"]}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(HarnessExit.ConfigInvalid, coordinator.Instances["blocked"].Exit);
        Assert.Contains("is not a question of the shape", coordinator.Instances["blocked"].Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the person gave the run answers a pause step's question beforehand: the first entry whose <c>when</c>
    /// holds answers at once - no person asked - and an entry that quotes words holds only where they stand in the
    /// input, every run of white space as one space; reported words that do not stand there pass it by, the record
    /// says so, and the person is asked.
    /// </summary>
    [Fact]
    public async Task WhatThePersonGaveTheRun_AnswersAPauseStepBeforehand()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: preapproved
              - name: request
            steps:
              - name: intake
                type: reason
                prompt: work.md
                outputs: work.json
              - name: approval
                type: pause
                dependsOn: [intake]
                preAnswer:
                  - when: "input.preapproved == 'yes'"
                    answer: approve
                  - when: "input.preapproved != 'no' && intake.triage.preapproval.given"
                    answer: approve
                    quote:
                      text: 'intake.triage.preapproval.sentence'
                      input: request
                question: 'Approve the plan?'
                options: [approve, revise]
                text: [revise]
            """);
        var approved = Output("""{"triage": {"preapproval": {"given": true, "sentence": "Build it without waiting for me to approve the plan."}}}""");

        // The first entry's when holds outright: answered at once, no person asked, the input named with its value -
        // and the run goes on, the pause step done with the answer as its output.
        var runner = new FakeRunner().On("intake", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: approved));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["preapproved"] = "yes", ["request"] = "do it" });

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["approval"].State);
        Assert.Equal("approve", (string?)coordinator.Instances["approval"].Output!["answer"]!);

        var answered = coordinator.Questions.Single();

        Assert.Equal("approve", answered.Given.Single().Answer);
        Assert.Equal("input", answered.Given.Single().By);
        Assert.Equal("preapproved = 'yes'", answered.Given.Single().Input);

        // A quote that stands in the input holds: the person's own words, white space runs as one space - and the run
        // goes on with the answer as it did with the first entry's.
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["preapproved"] = "maybe", ["request"] = "Please   Build it without waiting\n for me to approve the plan. Thanks." });

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        var quoted = coordinator.Questions.Single();

        Assert.Equal("approve", quoted.Given.Single().Answer);
        Assert.Equal("input", quoted.Given.Single().By);
        Assert.Contains("in input 'request'", quoted.Given.Single().Input, StringComparison.Ordinal);
        Assert.Contains("Build it without waiting for me to approve the plan.", quoted.Given.Single().Input, StringComparison.Ordinal);

        // Reported words the input does not hold answer nothing: the person is asked.
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["preapproved"] = "maybe", ["request"] = "something else entirely" });

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(coordinator.OpenQuestions.Single().Given);
    }

    /// <summary>
    /// A quote of a pre-answer is looked for in the value the run was started with, never in an amendment: words an
    /// amendment added answer nothing, and the person is asked - while the input itself reads the request with its
    /// amendments, in every prompt and every expression alike.
    /// </summary>
    [Fact]
    public async Task APreAnswersQuote_IsLookedForInTheValueAsGiven_NeverInAnAmendment()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: intake
                type: orient
              - name: approval
                type: pause
                dependsOn: [intake]
                preAnswer:
                  - when: 'input.request != ""'
                    answer: approve
                    quote:
                      text: 'intake.sentence'
                      input: request
                question: 'the request says: {input.request}'
                options: [approve, revise]
              - name: replan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
            """) with
        {
            Amend = new FlowAmend("request", null, null, "replan", null, "x", "replan", "replan", "replan", null),
        };
        var amendmentAt = DateTimeOffset.UtcNow;
        FlowUpdatesFile taken = new(1, "r1", amendmentAt, [new FlowUpdateEntry("u1", "amendment", "done", amendmentAt, Amendment: "in fact, build the parser and nothing else", Through: "amend-orchestrator-request")]);

        // The quoted words are the amendment's, read out of the input with its amendments - and a quote is looked for
        // in the value as given, never in an amendment: the quote does not hold, the person is asked, and the question
        // itself shows the request with its amendment.
        var runner = new FakeRunner().On("intake", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"sentence": "in fact, build the parser and nothing else"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, updates: () => taken);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(coordinator.OpenQuestions.Single().Given);
        Assert.Equal(
            "the request says: build the tool\n\namended at " + FlowTimeConverter.Written(amendmentAt) + ":\nin fact, build the parser and nothing else",
            coordinator.OpenQuestions.Single().Problem);

        // The quoted words of the value as given hold as they always did, amendments beside them or not.
        FlowUpdatesFile none = new(1, "r1", DateTimeOffset.UtcNow, []);
        runner = new FakeRunner().On("intake", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"sentence": "Build the parser   and nothing else, please"}""")));
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "Build the parser   and nothing else, please" }, updates: () => none);

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("approve", coordinator.Questions.Single().Given.Single().Answer);
    }

    /// <summary>
    /// The repository's bar for a recommendation is read by <c>{recommendations}</c> wherever a template may name it:
    /// the file the orchestrator names, or its folder's own <c>recommendations.md</c> - and where neither is, a
    /// sentence that says so, for a recommendation then says it follows none.
    /// </summary>
    [Fact]
    public async Task TheRepositorysBarForARecommendation_IsReadByItsName()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: '{recommendations}'
                options: [approve, revise]
                text: [revise]
            """);

        // A run held in memory reads no files: no bar is there, and the placeholder says so, naming the orchestrator.
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            "(orchestrator 'flow' has no recommendations file: no bar was written for this repository)",
            coordinator.OpenQuestions.Single().Problem);
    }
}
