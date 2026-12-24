using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The engine's facts about a run (<see cref="FlowStatus"/>, pure but for the keys row, which looks for each step's
/// directory): computed from the run's records and never guessed - how the run stands, what is running, what it waits
/// for, what is done, what is left at least and at most with the
/// bound that gave the most, and when it may finish as a range that rests on this run's own times, with a step that
/// never ran named and left out, and no estimate at all where nothing has ended or the run has ended.
/// </summary>
public sealed class FlowStatusTests
{
    /// <summary>One moment every fact of these tests is stamped with.</summary>
    private static readonly DateTimeOffset AsOf = new(2026, 10, 30, 10, 10, 0, TimeSpan.Zero);

    /// <summary>The run's one engine, live: named once so its saying is one text.</summary>
    private static FlowEngineState Engine => new(FlowEngineState.Running, "process 7", []);

    /// <summary>No engine: what a run between sessions, and one a person asks about after its engine ended, is read by.</summary>
    private static FlowEngineState NoEngine => new(FlowEngineState.None, null, []);

    /// <summary>A definition parsed from its yml, as the run's frozen definition reads it.</summary>
    private static WorkflowDefinition Definition(string yaml)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", yaml);

    private static DateTimeOffset At(int hour, int minute, int second = 0)
        => new(2026, 10, 30, hour, minute, second, TimeSpan.Zero);

    /// <summary>
    /// One step instance's record, in the shape flow.json holds it: its declaration path the one its id spells, unless
    /// <paramref name="declared"/> says another - a step of the recovery taken inside a group is declared at
    /// <c>recover.&lt;step&gt;</c> though its id nests where the failure was taken, and the visit itself is held under the
    /// scope of that failure, <c>&lt;group&gt;.recover</c>. A visit <paramref name="raisedBy"/> raised holds what the engine
    /// records of one (<see cref="RaisedRecords.RaisedFor"/>), a visit of the recovery with the failure it puts right, or with the
    /// issue it <paramref name="fixes"/>.
    /// </summary>
    private static FlowStepRecord Step(
        string instance,
        string state,
        string? type = null,
        bool group = false,
        DateTimeOffset? started = null,
        DateTimeOffset? finished = null,
        int attempt = 1,
        int visit = 1,
        string? agent = null,
        string? model = null,
        int? iteration = null,
        IReadOnlyList<string>? waitsOn = null,
        string? handledBy = null,
        string? failure = null,
        string? raisedBy = null,
        string? declared = null,
        IReadOnlyList<FlowHandlerState>? handlers = null,
        FlowPreExistingReport? fixes = null)
    {
        var step = new FlowStepRecord(
            instance,
            declared ?? OrchestrationKit.Spelt.PathOf(instance),
            group,
            state,
            attempt,
            visit,
            [],
            waitsOn ?? [],
            type,
            started,
            finished,
            Agent: agent,
            Model: model,
            Iteration: iteration,
            Handlers: handlers,
            HandledBy: handledBy,
            Failure: failure);

        return raisedBy is null ? step : step.RaisedFor(raisedBy, fixes);
    }

    /// <summary>
    /// The status's facts of a run, asked of its records as the row writes them - each instance named by its spelling, as an
    /// earlier release's run names it - and of the same run's as this build records it, each named by its key and its declared
    /// step, and the failed step a visit of the recovery puts right, by its place, a step a plan
    /// update names that has no record yet linked by <c>updates.jsonl</c> alone: the same text of both.
    /// </summary>
    private static IReadOnlyList<string> FactsOfBoth(WorkflowDefinition definition, FlowFile flow, FlowQuestionsFile? questions, FlowUpdatesFile? updates, FlowEngineState engine)
    {
        var ids = new FlowInstanceTree(keyed: true);
        var linked = updates is null
            ? null
            : FlowUpdatesFile.Begun(updates.Run).Put([.. updates.Updates.Select(update => update with { Step = update.Step is { } step ? ids.Named(step) : null })], ids);
        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions, updates, engine, AsOf);

        Assert.Equal(facts, FlowStatus.Facts(SpeltRun.Keyed(flow, flow).ByPlace(definition).PlacedIn(definition), questions, linked, engine, AsOf));

        return facts;
    }

    /// <summary>What may still come of a run no ending of which owes a raise, as the status counts it of its records.</summary>
    private static FlowComing Coming(WorkflowDefinition definition, FlowFile flow, IReadOnlyList<FlowStepRecord> left, FlowQuestionsFile? questions = null, FlowUpdatesFile? updates = null)
        => new(flow.PlacedIn(definition), FlowInstanceTree.Of(flow, updates), left, raises: [], questions, updates);

    /// <summary>The run's state in one file, in the shape flow.json holds it.</summary>
    private static FlowFile File(string status, IReadOnlyList<FlowStepRecord> steps, DateTimeOffset? started = null, double usd = 0, FlowPauseRecord? pause = null)
        => new(
            1,
            "r1",
            "flow",
            "digest",
            new Dictionary<string, string>(StringComparer.Ordinal),
            status,
            new FlowBudgetRecord(usd, 0, 0),
            0,
            steps,
            [],
            started ?? At(10, 0),
            Pause: pause);

    /// <summary>The runners a workflow names, as these tests answer them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>A runner that answers each step by one script, which sees the whole run.</summary>
    /// <param name="script">What a step's run ends as.</param>
    private sealed class FakeRunner(Func<FlowStepRun, FlowStepResult> script) : IFlowStepRunner
    {
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult(script(run));

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>
    /// What is left of a run as the engine itself writes its records: <paramref name="definition"/> run over a fake runner that
    /// answers each step by <paramref name="answer"/>, and the facts read of the records as the visit <paramref name="at"/>,
    /// by its spelling, starts.
    /// </summary>
    private static async Task<string> LeftAsync(WorkflowDefinition definition, string at, Func<FlowStepRun, FlowStepResult> answer)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var facts = new List<string>();
        var runner = new FakeRunner(run =>
        {
            if (run.Spelling == at)
            {
                facts.AddRange(FlowStatus.Facts(store.ReadFlow(layout)!.PlacedIn(definition), store.ReadFlowQuestions(layout), store.ReadFlowUpdates(layout), Engine, clock.GetUtcNow()));
            }

            return answer(run);
        });

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records)
                .RunAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        return Assert.Single(facts, fact => fact.StartsWith("left", StringComparison.Ordinal));
    }

    /// <summary>A step ended passed, with <paramref name="output"/>, JSON text, where one is given.</summary>
    private static FlowStepResult Passed(string? output = null)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output is null ? null : JsonNode.Parse(output));

    /// <summary>A step ended failed.</summary>
    private static FlowStepResult Broken()
        => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");

    /// <summary>
    /// The keys row an agent that reads a run's records is given names each step by the directory its records are in, its
    /// own name after it, whatever release began the run, as the one owner of where a step is kept finds it
    /// (OrchestratorLayout.InstanceDirectory): a run an earlier release began and this build goes on with names a step that
    /// release kept by the dotted directory it made - an item's brackets written <c>@</c>, inside the agent the step names -
    /// and one this build is still to make by the key of its spelling, where it will make it; a run this build began names
    /// each by its key. Red where the row names each step by the name this build gives a directory alone
    /// (OrchestratorLayout.StepDirectoryName), a directory an earlier release's step is not in, so the prompts' sentence on
    /// where each step's records are would be false of it. The run holds the loop and the item its item step stands in, as
    /// every run does, so the keyed half links each step to what holds it.
    /// </summary>
    [Fact]
    public void TheKeysRow_NamesTheDirectoryEachStepsRecordsAreIn_AnEarlierReleasesStepsDottedOnes()
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var spelt = File(
            nameof(FlowRunStatus.Running),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient"),
                Step("items", nameof(FlowInstanceState.Done), group: true),
                Step("items[1]", nameof(FlowInstanceState.Done), group: true),
                Step("items[1].implement", nameof(FlowInstanceState.Done), "reason", agent: "a1"),
                Step("verify", nameof(FlowInstanceState.Running), "test"),
            ]);

        // Where the earlier release kept its two ended steps: the run's own steps, and the agent's.
        Directory.CreateDirectory(Path.Combine(layout.StepsDirectory, "build"));
        Directory.CreateDirectory(Path.Combine(layout.AgentStepsDirectory("a1"), "items@1.implement"));

        var row = FlowStatus.Keys(spelt, layout, files);

        Assert.Equal(
            [
                "keys      steps/build build",
                $"          steps/{FlowInstanceId.KeyOf("items")} items",
                $"          steps/{FlowInstanceId.KeyOf("items[1]")} items[1]",
                "          agents/a1/steps/items@1.implement items[1].implement",
                $"          steps/{FlowInstanceId.KeyOf("verify")} verify",
            ],
            row);

        // Each directory the row names is the one the step's records are in, or - a step not yet kept - the one it is made in.
        Assert.True(Directory.Exists(Path.Combine(layout.Directory, row[0][FlowStatus.LabelWidth..].Split(' ')[0])));
        Assert.True(Directory.Exists(Path.Combine(layout.Directory, row[3][FlowStatus.LabelWidth..].Split(' ')[0])));
        Assert.Equal(layout.InstanceDirectory(files, "verify", agent: null), Path.GetFullPath(Path.Combine(layout.Directory, row[4][FlowStatus.LabelWidth..].Split(' ')[0])));

        var keyed = SpeltRun.Keyed(spelt, spelt);

        Assert.Equal(
            [
                $"keys      steps/{keyed.Steps[0].Instance} build",
                $"          steps/{keyed.Steps[1].Instance} items",
                $"          steps/{keyed.Steps[2].Instance} items[1]",
                $"          agents/a1/steps/{keyed.Steps[3].Instance} items[1].implement",
                $"          steps/{keyed.Steps[4].Instance} verify",
            ],
            FlowStatus.Keys(keyed, layout, files));
        Assert.Empty(FlowStatus.Keys(File(nameof(FlowRunStatus.Running), []), layout, files));
    }

    /// <summary>
    /// The facts of a run in flight: the header with the moment, the run's standing and its engine; what is running
    /// with its type, agent, model, attempt and for how long; what is done and what was spent of the budget; what is
    /// left, with nothing more that can come; and the estimate's two ends, a step in progress counted with what is
    /// left of the time its own earlier visit took.
    /// </summary>
    [Fact]
    public void TheFactsOfARunInFlight()
    {
        var definition = Definition("""
            name: flow
            budget: { usd: 10 }
            steps:
              - name: build
                type: orient
              - name: verify
                type: test
                dependsOn: [build]
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("verify", nameof(FlowInstanceState.Done), "test", started: At(10, 1), finished: At(10, 6)),
                Step("verify+2", nameof(FlowInstanceState.Running), "test", started: At(10, 6), attempt: 1, visit: 2, agent: "v", model: "glm-5.3"),
            ],
            usd: 1.5);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            """
            run 'r1' (workflow 'flow'), as of 10:10:00Z: running, for 10m00s; its engine (process 7) is running
            running   verify+2 (test, agent 'v', model glm-5.3, attempt 1) for 4m00s
            waits     nothing
            done      2 step instances done; 1.50 of 10.00 USD, 0 tokens spent
            left      at least 1 step instance, at most 1 step instance (nothing more can come)
            estimate  between 1m00s and 1m00s more, from the 2 step instances that ended Done in this run
            """,
            string.Join("\n", facts));
    }

    /// <summary>
    /// A run a part of whose cost could not be counted says its dollars as at least what was counted, and why the rest is
    /// not known - never the counted sum as though it were the whole.
    /// </summary>
    [Fact]
    public void ARunAPartOfWhoseCostWasNotCounted_SaysAtLeastWhatWas_AndWhy()
    {
        var definition = Definition("""
            name: flow
            budget: { usd: 10 }
            steps:
              - name: build
                type: orient
            """);
        var flow = File(nameof(FlowRunStatus.Running), [Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1))]) with
        {
            Spent = new FlowBudgetRecord(1.5, 900, 0, "no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)"),
        };

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            "done      1 step instance done; at least 1.50 of 10.00 USD (the rest is not known: no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)), 900 tokens spent",
            facts.Single(line => line.StartsWith("done ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The facts of a run that waits: each open question with since when and the command that answers it, a plan update
    /// under way and one queued, an instance waiting on a claim - and the estimate leaving out, and saying it does, the
    /// time a person takes to answer and the wait for the claim. A plan update still to be planned has its planner visit
    /// past any number, so the most is the run's own bound - a run's plan updates are planned by the step its amend block
    /// names, which a definition that takes none has none of.
    /// </summary>
    [Fact]
    public void TheFactsOfARunThatWaits()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: gate
                type: pause
                question: what now?
                options: [stay, go]
                dependsOn: [build]
              - name: hold
                type: orient
                dependsOn: [gate]
              - name: plan
                type: orient
            """) with
        {
            Amend = new FlowAmend("request", null, null, "plan", null, "plan.scope", "hold", "hold", "hold", null),
        };
        var flow = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 2)),
                Step("gate", nameof(FlowInstanceState.Done), "pause", started: At(10, 1), finished: At(10, 2)),
                Step("gate+2", nameof(FlowInstanceState.Paused), "pause", started: At(10, 2), visit: 2),
                Step("hold", nameof(FlowInstanceState.NotStarted), waitsOn: [FlowWaits.Claim]),
            ]);
        var questions = new FlowQuestionsFile(
            1,
            "r1",
            AsOf,
            [
                new FlowQuestionEntry(
                    "q1",
                    "open",
                    "ask",
                    At(10, 2),
                    [],
                    [new FlowQuestionOption("stay", "it stays"), new FlowQuestionOption("go", "it goes")],
                    []),
            ]);
        var updates = new FlowUpdatesFile(
            1,
            "r1",
            AsOf,
            [
                new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.UnderWay, At(10, 3), Amendment: "narrow it", Step: "plan+2"),
                new FlowUpdateEntry("u2", FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, At(10, 4), Amendment: "widen it again"),
            ]);

        var facts = FactsOfBoth(definition, flow, questions, updates, NoEngine);

        Assert.Equal(
            """
            run 'r1' (workflow 'flow'), as of 10:10:00Z: paused, for 10m00s; no engine
            running   nothing is running
            waits     question q1 (ask) since 10:02:00Z: answer with 'dssharness answer-orchestrator r1 <answer> --question q1'
                      plan update u1 under way: the run is held while 'plan+2' plans it
                      plan update u2 is recorded and waits for the run to be gone on with
                      hold waits for a claim
            done      2 step instances done; 0.00 USD, 0 tokens spent
            left      at least 2 step instances; no number holds what may still come: plan updates u1 and u2 are still to be planned
            estimate  between 1m00s and 1m00s more, from the 2 step instances that ended Done in this run; what no numeric bound holds is not in the estimate; 1 step of what is left has not run to an end in this run and is not in the estimate: hold; not counting the time a person takes to answer q1; not counting a wait for a claim, for the run to be quiet, for room under its limits or for the admission walk to weigh a step
            """,
            string.Join("\n", facts));
    }

    /// <summary>
    /// A ci-wait step under way is said to read the checks of the commit the run last pushed, named as the run's steps are -
    /// by its spelling, whichever way its records name it.
    /// </summary>
    [Fact]
    public void AWatchUnderWay_IsSaidByItsSpelling_WithTheCommitItReads()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: publish
                steps:
                  - name: push
                    type: push
                  - name: wait
                    type: ci-wait
                    dependsOn: [push]
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("publish", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("publish.push", nameof(FlowInstanceState.Done), "push", started: At(10, 0), finished: At(10, 2)) with { Output = new System.Text.Json.Nodes.JsonObject { ["sha"] = "c1" } },
                Step("publish.wait", nameof(FlowInstanceState.Running), "ci-wait", started: At(10, 2)),
            ]);

        var facts = FactsOfBoth(definition, flow, questions: null, updates: null, Engine);

        Assert.Equal(
            "waits     publish.wait is reading the checks of commit c1",
            facts.First(fact => fact.StartsWith("waits", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What an open question waits on is its next step, by the one rule of it over what the engine is doing: a question
    /// still owing the recommendation it is answered with waits on the resume, which seeks it first, where no engine runs
    /// the run or a gone one - the answer command refuses any answer but abort until then; on its answer, taken now and
    /// ending the asking, where a live engine's advisor seeks it now - and wherever a live engine is starting, whatever the
    /// session before it left the question saying, for the start seeks every recommendation the run owes and takes an
    /// answer then; on the pause's advice, then its answer, where a live engine's pause defers it; and on the resume once
    /// the engine has gone where the live engine is stopping. A question recommended waits on its answer whatever the
    /// engine does.
    /// </summary>
    [Fact]
    public void AnOpenQuestion_WaitsOnItsNextStep_ByWhatTheEngineIsDoing()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: gate
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var flow = File(nameof(FlowRunStatus.Paused), [Step("gate", nameof(FlowInstanceState.Paused), "pause", started: At(10, 2))]);
        FlowQuestionEntry Open(string id, FlowRecommendation recommendation)
            => new(id, "open", "pause", At(10, 2), [], [new FlowQuestionOption("stay", "it stays"), new FlowQuestionOption("go", "it goes")], [], Recommendation: recommendation);
        var questions = new FlowQuestionsFile(
            1,
            "r1",
            AsOf,
            [
                Open("q1", new FlowRecommendation("deferred", Why: "the run is pausing, and no reason step is started before its pause is complete: the recommendation is sought then, or when the run is resumed where a stop came first")),
                Open("q2", new FlowRecommendation("given", "go", Why: "it is ready", By: "advisor", Agent: "advisor")),
                Open("q3", new FlowRecommendation("sought", Why: "a recommendation is being sought from the advisor")),
            ]);
        string[] Waits(string engine)
            => [.. FlowStatus.Facts(flow.PlacedIn(definition), questions, updates: null, new FlowEngineState(engine, engine == FlowEngineState.None ? null : "pid 7 on this machine", []), AsOf)
                .Where(fact => fact.StartsWith("waits", StringComparison.Ordinal) || fact.StartsWith("          question", StringComparison.Ordinal))];

        const string Answer = "          question q2 (pause) since 10:02:00Z: answer with 'dssharness answer-orchestrator r1 <answer> --question q2'";
        string Resume(string id, string start)
            => $"{start}question {id} (pause) since 10:02:00Z: its recommendation is still owed - no advisor seeks one between sessions, and 'dssharness resume-orchestrator r1' seeks it first; "
                + $"answer with 'dssharness answer-orchestrator r1 <answer> --question {id}' then, and 'dssharness answer-orchestrator r1 abort --question {id}' is taken now";

        foreach (var between in new[] { FlowEngineState.None, FlowEngineState.Gone })
        {
            Assert.Equal([Resume("q1", "waits     "), Answer, Resume("q3", "          ")], Waits(between));
        }

        const string PauseQ1 = "waits     question q1 (pause) since 10:02:00Z: its recommendation is still owed - the run seeks it once its pause is complete; "
            + "answer with 'dssharness answer-orchestrator r1 <answer> --question q1' then, and 'dssharness answer-orchestrator r1 abort --question q1' is taken now";
        const string AdvisedQ3 = "          question q3 (pause) since 10:02:00Z: its recommendation is being sought: answer with 'dssharness answer-orchestrator r1 <answer> --question q3', taken now and ending the asking";

        foreach (var live in new[] { FlowEngineState.Running, FlowEngineState.Pausing, FlowEngineState.Recording })
        {
            Assert.Equal([PauseQ1, Answer, AdvisedQ3], Waits(live));
        }

        const string AdvisedQ1 = "waits     question q1 (pause) since 10:02:00Z: its recommendation is being sought: answer with 'dssharness answer-orchestrator r1 <answer> --question q1', taken now and ending the asking";

        Assert.Equal([AdvisedQ1, Answer, AdvisedQ3], Waits(FlowEngineState.Starting));

        string OnceGone(string id, string start)
            => $"{start}question {id} (pause) since 10:02:00Z: its recommendation is still owed - the stop under way seeks none, and 'dssharness resume-orchestrator r1' seeks it first once the engine has gone; "
                + $"answer with 'dssharness answer-orchestrator r1 <answer> --question {id}' then, and 'dssharness answer-orchestrator r1 abort --question {id}' is taken now";

        Assert.Equal([OnceGone("q1", "waits     "), Answer, OnceGone("q3", "          ")], Waits(FlowEngineState.Stopping));

        // An idea that waits is said, and the resume that has it weighed where no engine goes on; a live engine weighs it.
        const string Typed = "waits     question q2 (pause) since 10:02:00Z: your idea \"by the north door\" waits to be weighed, by the run's engine or, where none runs the run, by the next session: "
            + "the run then goes on by the answer that carries it out, or asks again saying why not; ";
        const string Given = "answer with 'dssharness answer-orchestrator r1 <answer> --question q2'";
        questions = questions with { Questions = [questions.Questions[1] with { Ideas = [new FlowIdea("by the north door", AsOf)] }] };

        foreach (var gone in new[] { FlowEngineState.None, FlowEngineState.Gone, FlowEngineState.Stopping })
        {
            Assert.Equal([$"{Typed}'dssharness resume-orchestrator r1' has your idea weighed, once no engine runs the run, or {Given}"], Waits(gone));
        }

        Assert.Equal([$"{Typed}{Given}"], Waits(FlowEngineState.Running));
    }

    /// <summary>
    /// Least and most of what is left with a loop at each bound: a <c>repeat</c> at its <c>maxIterations</c> adds the
    /// iterations left to its bound times the steps its group holds, and a <c>repeat</c> with no numeric bound of its
    /// own, like a <c>forEach</c> not yet expanded, is bounded only by the run's own bound of instances, which the
    /// facts name.
    /// </summary>
    [Fact]
    public void LeastAndMostOfWhatIsLeft_WithALoopAtEachBound()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'rounds.done'
                  maxIterations: 3
                steps:
                  - name: build
                    type: orient
                  - name: verify
                    type: orient
                    dependsOn: [build]
              - name: sweep
                repeat:
                  until: 'sweep.done'
                  rounds: 1
                  blocking: 'sweep.done'
                  blockersLimitRounds: false
                steps:
                  - name: clean
                    type: orient
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 0, 30), iteration: 1),
                Step("rounds#1.build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 0, 10)),
                Step("rounds#1.verify", nameof(FlowInstanceState.Done), "orient", started: At(10, 0, 10), finished: At(10, 0, 30)),
                Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), iteration: 2),
                Step("rounds#2.build", nameof(FlowInstanceState.NotStarted), "orient", iteration: 2),
                Step("rounds#2.verify", nameof(FlowInstanceState.NotStarted), "orient", iteration: 2),
                Step("sweep", nameof(FlowInstanceState.Running), group: true),
                Step("sweep#1", nameof(FlowInstanceState.NotStarted), group: true),
                Step("sweep#1.clean", nameof(FlowInstanceState.NotStarted), "orient"),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            """
            run 'r1' (workflow 'flow'), as of 10:10:00Z: running, for 10m00s; its engine (process 7) is running
            running   nothing is running
            waits     nothing
            done      3 step instances done; 0.00 USD, 0 tokens spent
            left      at least 7 step instances; no number holds what may still come: 'sweep' repeats with no numeric bound of its own
            estimate  between 30s and 1m00s more, from the 3 step instances that ended Done in this run; what no numeric bound holds is not in the estimate; 1 step of what is left has not run to an end in this run and is not in the estimate: sweep.clean
            """,
            string.Join("\n", facts));
    }

    /// <summary>
    /// A loop at its numeric bound with no <c>forEach</c> open beside it: the most counts only what its bound allows,
    /// said to be the engine's bounds alone, and the estimate's upper end holds the iterations left at the longest of
    /// the group's steps.
    /// </summary>
    [Fact]
    public void ALoopAtItsOwnBound_GivesTheMostAlone()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'rounds.done'
                  maxIterations: 3
                steps:
                  - name: build
                    type: orient
                  - name: verify
                    type: orient
                    dependsOn: [build]
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 0, 30), iteration: 1),
                Step("rounds#1.build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 0, 10)),
                Step("rounds#1.verify", nameof(FlowInstanceState.Done), "orient", started: At(10, 0, 10), finished: At(10, 0, 30)),
                Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), iteration: 2),
                Step("rounds#2.build", nameof(FlowInstanceState.NotStarted), "orient", iteration: 2),
                Step("rounds#2.verify", nameof(FlowInstanceState.NotStarted), "orient", iteration: 2),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            "left      at least 4 step instances, at most 7 step instances (the engine's bounds)",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
        Assert.Equal(
            "estimate  between 30s and 1m00s more, from the 3 step instances that ended Done in this run",
            facts.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What an iteration under way may still make is counted of its own record, whichever way this names the loop it is one
    /// turn of: by its name and its number, as this build writes it, or by the dotted path a release up to 0.7.2 wrote for
    /// it, the loop's name in it twice. The second of three iterations at the first of its two steps may still make the
    /// other, beside the third iteration, its record and both its steps.
    /// </summary>
    /// <param name="placed">Whether the records name each step by its place.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatAnIterationUnderWayMayStillMake_IsCounted_WhicheverWayItsRecordNamesTheLoop(bool placed)
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'gate.ok'
                  maxIterations: 3
                steps:
                  - name: build
                    type: orient
                  - name: gate
                    type: orient
                    dependsOn: [build]
            """);
        var tree = FlowScope.Of(definition);
        var ids = OrchestrationKit.Spelt;
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                .. new[]
                {
                    Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                    Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 0, 30), iteration: 1),
                    Step("rounds#1.build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 0, 10)),
                    Step("rounds#1.gate", nameof(FlowInstanceState.Done), "orient", started: At(10, 0, 10), finished: At(10, 0, 30)),
                    Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), iteration: 2),
                    Step("rounds#2.build", nameof(FlowInstanceState.Running), "orient", started: At(10, 1), iteration: 2),
                }
                .Select(step => (Step: step, Place: tree.PlaceOf(step)!))
                .Select(step => step.Step with
                {
                    Step = placed ? step.Place.Name : EarlierRelease.PathOf(step.Step.Instance, step.Place, ids),
                    Place = placed ? step.Place.Index : null,
                }),
            ]);

        Assert.Equal(placed ? "rounds" : "rounds.rounds", flow.Steps[1].Step);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            "left      at least 3 step instances, at most 7 step instances (the engine's bounds)",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A loop's bound is widened by what was granted past it - each <c>more</c> a person answered its bound with, in
    /// <c>questions.jsonl</c>, and each iteration a plan update added to it - and counted past the iterations the loop has
    /// made, its own record standing for it whatever iteration is under way: the most is the bound the engine holds it
    /// to.
    /// </summary>
    [Fact]
    public void ALoopsBound_IsWidenedByWhatItsAnswersAndUpdatesGranted()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'rounds.done'
                  maxIterations: 2
                steps:
                  - name: build
                    type: orient
                  - name: verify
                    type: orient
                    dependsOn: [build]
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 0, 30), iteration: 1),
                Step("rounds#1.build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 0, 10)),
                Step("rounds#1.verify", nameof(FlowInstanceState.Done), "orient", started: At(10, 0, 10), finished: At(10, 0, 30)),
                Step("rounds#2", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 1, 30), iteration: 2),
                Step("rounds#3", nameof(FlowInstanceState.Running), group: true, started: At(10, 2), iteration: 3),
                Step("rounds#3.build", nameof(FlowInstanceState.NotStarted), "orient", iteration: 3),
                Step("rounds#3.verify", nameof(FlowInstanceState.NotStarted), "orient", iteration: 3),
            ]);
        var questions = new FlowQuestionsFile(
            1,
            "r1",
            AsOf,
            [
                new FlowQuestionEntry(
                    "q1",
                    "answered",
                    "loopBound",
                    At(10, 1, 30),
                    [],
                    [new FlowQuestionOption("more", "one more iteration"), new FlowQuestionOption("accept", "the loop ends")],
                    [new FlowAnswerRecord("more", At(10, 2))],
                    RaisedBy: new FlowQuestionRaisedBy("engine", "rounds")),
            ]);
        var updates = new FlowUpdatesFile(
            1,
            "r1",
            AsOf,
            [new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(10, 3), Amendment: "one more round", AddedIteration: "rounds#4")]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions, updates, Engine, AsOf);

        // Its bound, 2, a person's more and an update's iteration: 4, three of them made - one more of three instances.
        Assert.Equal(
            "left      at least 4 step instances, at most 7 step instances (the engine's bounds); update u1 added round 4 of 'rounds', and it is not made yet",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));

        // At its bound with its question open, the loop's own record is all that is left of it: no iteration is counted
        // past the ones it made, and the question is said to be what can grant more.
        var asking = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("rounds", nameof(FlowInstanceState.Paused), group: true, started: At(10, 0)) with { Question = "q2" },
                Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 0, 30), iteration: 1),
                Step("rounds#2", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 1, 30), iteration: 2),
            ]);
        var open = new FlowQuestionsFile(
            1,
            "r1",
            AsOf,
            [
                new FlowQuestionEntry(
                    "q2",
                    "open",
                    "loopBound",
                    At(10, 1, 30),
                    [],
                    [new FlowQuestionOption("more", "one more iteration"), new FlowQuestionOption("accept", "the loop ends")],
                    [],
                    RaisedBy: new FlowQuestionRaisedBy("engine", "rounds")),
            ]);

        Assert.Equal(
            "left      at least 1 step instance, at most 1 step instance (the engine's bounds); question q2 (loopBound) can be answered with more past its bound",
            FlowStatus.Facts(asking.PlacedIn(definition), open, updates: null, NoEngine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A handler granted one more visit by an answer the run has not carried out yet - the source's record still waits
    /// on the question, its ending stands - is counted in the scope it was granted in, though its source is under way no
    /// longer: the visit is the engine's to raise when the run goes on.
    /// </summary>
    [Fact]
    public void AHandlerGrantedAVisitNotCarriedOutYet_IsCountedInTheScopeItWasGranted()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on:
                  step: build
                  outcome: failure
                maxVisits: 1
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var flow = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), handledBy: "fix"),
                Step("fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 3), raisedBy: "build"),
                Step("build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 3), finished: At(10, 4), visit: 2) with { Question = "q1" },
                Step("after", nameof(FlowInstanceState.NotStarted), "orient"),
            ]);
        var questions = new FlowQuestionsFile(
            1,
            "r1",
            AsOf,
            [
                new FlowQuestionEntry(
                    "q1",
                    "answered",
                    "visitBound",
                    At(10, 4),
                    [],
                    [new FlowQuestionOption("more", "one more visit"), new FlowQuestionOption("accept", "the ending stands")],
                    [new FlowAnswerRecord("more", At(10, 5))],
                    RaisedBy: new FlowQuestionRaisedBy("engine", "build+2"),
                    Handler: "fix"),
            ]);

        Assert.Equal(
            "left      at least 1 step instance, at most 2 step instances (the engine's bounds)",
            FlowStatus.Facts(flow.PlacedIn(definition), questions, updates: null, NoEngine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A step whose failure the recovery can take counts, to the recovery's bound, a visit of the recovery - its record
    /// and its steps - and the step itself again at each visit; what waits for it has waited since the step last ran, so
    /// it counts once, as a step not drawn yet: the most is what the engine can make.
    /// </summary>
    [Fact]
    public void AFailureTheRecoveryCanTake_CountsItsVisitsAndTheStepAgain_AndWhatWaitsForItOnce()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 2
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: verify
                type: orient
                dependsOn: [build]
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2), raisedBy: "build"),
                Step("recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2)),
                Step("build+2", nameof(FlowInstanceState.Running), "orient", started: At(10, 9), visit: 2),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        // The build under way; verify, not drawn yet, 1; one more visit of the recovery, its record and mend, 2, and build
        // again, 1.
        Assert.Equal(
            "left      at least 1 step instance, at most 5 step instances (the engine's bounds)",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A step of the recovery taken inside a group is timed and ordered by its declaration, as its record holds it, never
    /// by the path its id spells where the failure was taken: the second visit's mend waits for its diagnose, so the
    /// estimate's lower end lays the two one after the other, each at the time the first visit's took.
    /// </summary>
    [Fact]
    public void AStepOfTheRecoveryTakenInsideAGroup_IsTimedAndOrderedByItsDeclaration()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 2
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
            """);
        Assert.Empty(WorkflowValidator.Validate(TestAdvice.Named(definition), hasCommitTemplate: false));
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("stage.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage.recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 5), raisedBy: "stage.build", declared: "stage.recover"),
                Step("stage.recover.diagnose", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), declared: "recover.diagnose"),
                Step("stage.recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 5), declared: "recover.mend"),
                Step("stage.build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 5), finished: At(10, 6), visit: 2),
                Step("stage.recover+2", nameof(FlowInstanceState.Running), group: true, started: At(10, 6), visit: 2, raisedBy: "stage.build+2", declared: "stage.recover"),
                Step("stage.recover+2.diagnose", nameof(FlowInstanceState.NotStarted), "orient", declared: "recover.diagnose"),
                Step("stage.recover+2.mend", nameof(FlowInstanceState.NotStarted), "orient", declared: "recover.mend"),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            "estimate  between 4m00s and 4m00s more, from the 3 step instances that ended Done in this run",
            facts.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A group of the recovery taken inside another group counts what it may still make by its declaration, as its record
    /// holds it, never by the path its id spells where the failure was taken: a repeat of the recovery at its first of
    /// three iterations may still make two, each its record and its step - and the step the visit puts right runs again.
    /// </summary>
    [Fact]
    public void AGroupOfTheRecoveryTakenInsideAnother_CountsWhatItMayStillMake()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: retry
                  repeat:
                    until: 'again.hasLegs'
                    maxIterations: 3
                  steps:
                    - name: again
                      type: orient
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
            """);
        Assert.Empty(WorkflowValidator.Validate(TestAdvice.Named(definition), hasCommitTemplate: false));
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("stage.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage.recover", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), raisedBy: "stage.build", declared: "stage.recover"),
                Step("stage.recover.retry", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), declared: "recover.retry"),
                Step("stage.recover.retry#1", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), iteration: 1, declared: "recover.retry"),
                Step("stage.recover.retry#1.again", nameof(FlowInstanceState.Running), "orient", started: At(10, 1), declared: "recover.retry.again"),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        // The five under way; two iterations of retry past the one it made, each its record and again, 4; and build again, 1.
        Assert.Equal(
            "left      at least 5 step instances, at most 10 step instances (the engine's bounds)",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A visit of the recovery under way inside a group counts and times its steps not drawn yet, its record held under the
    /// group the failure it took stands in, where no step is declared: the second visit's mend, which waits for the
    /// diagnose under way, is among the most and in the estimate's upper end at the time the first visit's took.
    /// </summary>
    [Fact]
    public void ARecoveryUnderWayInsideAGroup_CountsAndTimesItsStepsNotDrawnYet()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 2
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("stage.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage.recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 5), raisedBy: "stage.build", declared: "stage.recover"),
                Step("stage.recover.diagnose", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), declared: "recover.diagnose"),
                Step("stage.recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 5), declared: "recover.mend"),
                Step("stage.build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 5), finished: At(10, 6), visit: 2),
                Step("stage.recover+2", nameof(FlowInstanceState.Running), group: true, started: At(10, 6), visit: 2, raisedBy: "stage.build+2", declared: "stage.recover"),
                Step("stage.recover+2.diagnose", nameof(FlowInstanceState.NotStarted), "orient", declared: "recover.diagnose"),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        // The stage, the visit and its diagnose; its mend, and the build it puts right again.
        Assert.Equal(
            """
            left      at least 3 step instances, at most 5 step instances (the engine's bounds)
            estimate  between 1m00s and 4m00s more, from the 3 step instances that ended Done in this run
            """,
            string.Join("\n", facts.Skip(4)));
    }

    /// <summary>
    /// A handler inside a group of the recovery, whose <c>then</c> sends the run back over that group, is held to its bound
    /// in the visit of the recovery its loop goes round in, wherever the failure that visit took stands: of its two visits
    /// one was made in the group's visit before, so one turn is left: its visit in the group's visit under way, the step it goes
    /// back to and the group whole, where it has a record of its own again; and the step the recovery puts right runs again.
    /// </summary>
    [Fact]
    public void AHandlersTurns_InARecoveryUnderWayInsideAGroup_AreCountedInThatVisit()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: prepare
                  type: orient
                - name: check
                  dependsOn: [prepare]
                  steps:
                    - name: test
                      type: orient
                    - name: fix
                      type: orient
                      on: {step: test, outcome: failure}
                      maxVisits: 2
                      then: prepare
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("stage.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage.recover", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), raisedBy: "stage.build", declared: "stage.recover"),
                Step("stage.recover.prepare", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), declared: "recover.prepare"),
                Step("stage.recover.check", nameof(FlowInstanceState.Skipped), group: true, started: At(10, 2), finished: At(10, 4), declared: "recover.check"),
                Step("stage.recover.check.test", nameof(FlowInstanceState.Failed), "orient", started: At(10, 2), finished: At(10, 3), declared: "recover.check.test"),
                Step("stage.recover.check.fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 3), finished: At(10, 4), raisedBy: "stage.recover.check.test", declared: "recover.check.fix"),
                Step("stage.recover.prepare+2", nameof(FlowInstanceState.Done), "orient", started: At(10, 4), finished: At(10, 5), visit: 2, declared: "recover.prepare"),
                Step("stage.recover.check+2", nameof(FlowInstanceState.Running), group: true, started: At(10, 5), visit: 2, declared: "recover.check"),
                Step("stage.recover.check+2.test", nameof(FlowInstanceState.Running), "orient", started: At(10, 5), declared: "recover.check.test"),
            ]);

        // The four under way; fix in the check under way, 1; its one turn left, prepare and the check whole - its record, test
        // and fix, passed by there at its bound - 4; and build again, 1.
        Assert.Equal(
            "left      at least 4 step instances, at most 10 step instances (the engine's bounds)",
            FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A visit of a recovery is found in the records the engine itself writes, wherever the failure it took stands - in a
    /// group, in an item, in a group of a used workflow, whose own recovery takes it and not the flow's: as the recovery's
    /// mend starts, its patch, which mend's failure would raise, is among the most that is left - once by the flow's
    /// recovery, twice by the used workflow's - and the step the visit puts right runs again.
    /// </summary>
    /// <param name="steps">The flow's steps, under its recovery.</param>
    /// <param name="mend">The recovery's step whose start the records are read at.</param>
    /// <param name="least">How many instances are left as it starts: each scope around it, the visit and itself.</param>
    /// <param name="most">Those, and what may still come.</param>
    [Theory]
    [InlineData(
        """
          - name: stage
            steps:
              - name: build
                type: orient
                onFailure: recover
        """,
        "stage.recover.mend",
        3,
        5)]
    [InlineData(
        """
          - name: plan
            type: orient
          - name: items
            forEach: plan.list
            dependsOn: [plan]
            steps:
              - name: build
                type: orient
                onFailure: recover
        """,
        "items[0].recover.mend",
        4,
        6)]
    [InlineData(
        """
          - name: used
            use: ./w/w.yml
        """,
        "used.stage.recover.mend",
        4,
        7)]
    public async Task ARecoveryUnderWay_IsCountedOfTheRecordsTheEngineWrites_WhereverTheFailureItTookStands(string steps, string mend, int least, int most)
    {
        const string Recovery = """
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
                - name: patch
                  type: orient
                  on: {step: mend, outcome: failure}
            """;
        var (definition, problems) = WorkflowResolver.Resolve(
            Definition($"name: flow\n{Recovery}\n      maxVisits: 1\nsteps:\n{steps}\n"),
            "flow",
            path => path == "flow/w/w.yml"
                ? $"name: w\n{Recovery}\n      maxVisits: 2\nsteps:\n  - name: stage\n    steps:\n      - name: build\n        type: orient\n        onFailure: recover\n"
                : null);

        Assert.Empty(problems);
        Assert.Equal(
            $"left      at least {least} step instances, at most {most} step instances (the engine's bounds)",
            await LeftAsync(definition, mend, run => run switch
            {
                { Step.Name: "plan" } => Passed("""{"list": ["a"]}"""),
                { Step.Name: "build", Visit: 1 } => Broken(),
                _ => Passed(),
            }));
    }

    /// <summary>
    /// A handler that can still be raised counts, to its bound, its own visits and the steps its <c>then</c> sends the
    /// run back over - the step it names and what depends on it in its scope - at each visit; one that sends the run back
    /// over the group it is in is held to its bound in the scope its loop goes round in, as the engine counts it: past
    /// its visits made in every visit of that group, each turn a new visit of the group whole, which holds it once. Red where
    /// each visit of the group is counted with the handler's visits to its bound, or a turn with a visit beside the group's
    /// (FlowComing.PartsOf, FlowComing.ScopeAt).
    /// </summary>
    [Fact]
    public void AHandlersRedirect_CountsWhatItSendsTheRunBackOver_AtEachVisit()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: test
                type: orient
                dependsOn: [build]
              - name: fix
                type: orient
                on: {step: test, outcome: failure}
                maxVisits: 2
                then: build
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("test", nameof(FlowInstanceState.Running), "orient", started: At(10, 9)),
            ]);

        // Two visits of fix, each with build and test again: 6.
        Assert.Equal(
            "left      at least 1 step instance, at most 7 step instances (the engine's bounds)",
            FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));

        var outward = Definition("""
            name: flow
            steps:
              - name: prepare
                type: orient
              - name: stage
                dependsOn: [prepare]
                steps:
                  - name: test
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: test, outcome: failure}
                    then: prepare
            """);
        var staged = File(
            nameof(FlowRunStatus.Running),
            [
                Step("prepare", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage", nameof(FlowInstanceState.Skipped), group: true, started: At(10, 1), finished: At(10, 4)),
                Step("stage.test", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2)),
                Step("stage.fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3), raisedBy: "stage.test"),
                Step("prepare+2", nameof(FlowInstanceState.Done), "orient", started: At(10, 4), finished: At(10, 5), visit: 2),
                Step("stage+2", nameof(FlowInstanceState.Running), group: true, started: At(10, 5), visit: 2),
                Step("stage+2.test", nameof(FlowInstanceState.Running), "orient", started: At(10, 9)),
            ]);

        // The two instances under way, with fix in that stage visit, 1; and fix's loop going round at the top, where one of its
        // three visits was made: two turns left, each prepare and the stage whole - its record, test and fix - 2 x 4.
        Assert.Equal(
            "left      at least 2 step instances, at most 11 step instances (the engine's bounds)",
            FlowStatus.Facts(staged.PlacedIn(outward), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Where nothing has ended there is no estimate and the facts say which - and where the run has ended there is
    /// none either, said as its own reason, the run said to have run for the time its steps' endings name.
    /// </summary>
    [Fact]
    public void NoEstimateWhereNothingHasEnded_AndNoneWhereTheRunHasEnded()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var nothing = FlowStatus.Facts(
            File(nameof(FlowRunStatus.Running), [Step("build", nameof(FlowInstanceState.NotStarted), "orient")]).PlacedIn(definition),
            questions: null,
            updates: null,
            Engine,
            AsOf);

        Assert.Equal(
            "estimate  none: no step instance has ended Done in this run yet, so there is no time of its own to go by",
            nothing.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));

        var ended = FlowStatus.Facts(
            File(
                nameof(FlowRunStatus.Done),
                [Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 2))]).PlacedIn(definition),
            questions: null,
            updates: null,
            NoEngine,
            AsOf);

        Assert.Equal("run 'r1' (workflow 'flow'), as of 10:10:00Z: done, ran for 2m00s; no engine", ended[0]);
        Assert.Equal("estimate  none: the run has ended", ended.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A step that ended an instance Done within the second it began - the records keep times to the second - is a step
    /// that ended Done all the same: its next instance is measured, at no time, and never said to be of a step that has
    /// ended nothing.
    /// </summary>
    [Fact]
    public void AStepThatEndedDoneWithinASecond_IsMeasured_NeverSaidToHaveEndedNothing()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
                maxVisits: 2
            """);
        var facts = FlowStatus.Facts(
            File(
                nameof(FlowRunStatus.Running),
                [
                    Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 0)),
                    Step("build+2", nameof(FlowInstanceState.NotStarted), "orient", visit: 2),
                ]).PlacedIn(definition),
            questions: null,
            updates: null,
            Engine,
            AsOf);
        var estimate = facts.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal));

        Assert.StartsWith("estimate  between 0s and 0s more, from the 1 step instance that ended Done in this run", estimate, StringComparison.Ordinal);
        Assert.DoesNotContain("ended no instance Done", estimate, StringComparison.Ordinal);
        Assert.DoesNotContain("has not run to an end", estimate, StringComparison.Ordinal);
    }

    /// <summary>
    /// A piece of a plan update not carried out to an end and an iteration an update added and the run has not made yet
    /// - of a loop, or a round of a work-item group with no loop around it - are named among what is left, and a failure
    /// a handler took is counted among what is done.
    /// </summary>
    /// <param name="added">The iteration the update added, as its entry holds it.</param>
    /// <param name="said">How what is left says it.</param>
    [Theory]
    [InlineData("rounds#2", "round 2 of 'rounds'")]
    [InlineData("rounds.items+2", "round 2 of 'rounds.items'")]
    public void APieceNotCarriedOutAndAnOwedIteration_AreNamedAmongWhatIsLeft(string added, string said)
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: again
                type: orient
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1), handledBy: "again+1", failure: "endedRun"),
                Step("again+1", nameof(FlowInstanceState.Done), "orient", visit: 2, started: At(10, 1), finished: At(10, 2)),
                Step("build+2", nameof(FlowInstanceState.NotStarted), "orient", visit: 2),
            ]);
        var updates = new FlowUpdatesFile(
            1,
            "r1",
            AsOf,
            [
                new FlowUpdateEntry(
                    "u1",
                    FlowUpdateCauses.Amendment,
                    FlowUpdateStates.Done,
                    At(10, 3),
                    Amendment: "narrow it",
                    Pieces: [new FlowUpdatePiece(FlowUpdatePieceKinds.Added, Item: new System.Text.Json.Nodes.JsonObject { ["name"] = "the parser" }, Changed: "only the parser")],
                    AddedIteration: added),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates, Engine, AsOf);

        Assert.Equal(
            "done      2 step instances done, 1 failure a handler took; 0.00 USD, 0 tokens spent",
            facts.First(fact => fact.StartsWith("done", StringComparison.Ordinal)));
        Assert.Equal(
            $"left      at least 1 step instance, at most 1 step instance (nothing more can come); 1 piece of plan updates not carried out to an end yet; update u1 added {said}, and it is not made yet",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A stopped run has not ended - it goes on at its resume - and a stopped instance, which runs again there, is among
    /// what is left and in the estimate, waiting for the resume: never counted as ended.
    /// </summary>
    [Fact]
    public void AStoppedRun_HasNotEnded_ItsStoppedInstancesAreLeft()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: verify
                type: test
                dependsOn: [build]
            """);
        var flow = File(
            nameof(FlowRunStatus.Stopped),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 2)),
                Step("verify", nameof(FlowInstanceState.Done), "test", started: At(10, 2), finished: At(10, 4)),
                Step("verify+2", nameof(FlowInstanceState.Stopped), "test", started: At(10, 4), visit: 2, waitsOn: [FlowWaits.Resume]),
            ]);

        var facts = FactsOfBoth(definition, flow, questions: null, updates: null, NoEngine);

        Assert.Equal(
            """
            run 'r1' (workflow 'flow'), as of 10:10:00Z: stopped, for 10m00s; no engine
            running   nothing is running
            waits     verify+2 waits for the resume
            done      2 step instances done; 0.00 USD, 0 tokens spent
            left      at least 1 step instance, at most 1 step instance (nothing more can come)
            estimate  between 2m00s and 2m00s more, from the 2 step instances that ended Done in this run
            """,
            string.Join("\n", facts));
    }

    /// <summary>
    /// A run paused with nothing left but a failure its ending owes the session that goes on - a pause recorded the step's
    /// failure while it drained, and raised nothing - has work left by the engine's own rule of what keeps a run from done
    /// (<see cref="FlowInstance.IsUnended"/>): the failure is counted and named among what is left, and the estimate says it
    /// has no time to go by - never that nothing is left, which a run its engine still owes work never is.
    /// </summary>
    [Fact]
    public void AFailureOwedToTheSessionThatGoesOn_IsLeft_AndHasNoTimeToGoBy()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: verify
                type: test
                dependsOn: [build]
                onFailure: pause
            """);
        var flow = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 2)),
                Step("verify", nameof(FlowInstanceState.Failed), "test", started: At(10, 2), finished: At(10, 4), failure: FlowStepRecord.NameOf(FlowFailure.Owed)),
            ]);

        var facts = FactsOfBoth(definition, flow, questions: null, updates: null, NoEngine);

        Assert.Equal(
            """
            left      at least 1 step instance, at most 1 step instance (nothing more can come); 1 failure owed to the session that goes on, which its handlers, its policy or the recovery decide: verify
            estimate  none: what is left has no time of this run to go by - 1 failure owed to the session that goes on, which its handlers, its policy or the recovery decide: verify
            """,
            string.Join("\n", facts.Skip(4)));
    }

    /// <summary>
    /// A handler an ending owes a raise - a pause recorded its source's ending and raised nothing - is left by the engine's
    /// own rule of what keeps a run from done (<see cref="FlowInstance.RaisesOwed"/>), as the instance the resume raises:
    /// counted and named among what is left by the visit the resume makes - <c>fix+2</c>, for the scope holds the visit
    /// <c>fix</c> an earlier ending raised - and timed in the estimate by its step's own earlier visit, never left out as
    /// though nothing were left. What comes of that visit counts too: the step it goes back to, and the handler's last visit
    /// with that step once more.
    /// </summary>
    [Fact]
    public void AHandlerAnEndingOwesARaise_IsLeft_AndTimedByItsStep()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on:
                  step: build
                  outcome: failure
                then: build
                maxVisits: 3
            """);
        var flow = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), handledBy: "fix"),
                Step("fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 4), raisedBy: "build"),
                Step("build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 4), finished: At(10, 5), visit: 2, handlers: [new FlowHandlerState("fix", "owed")]),
            ]);

        var facts = FactsOfBoth(definition, flow, questions: null, updates: null, NoEngine);

        // fix+2, which is left, and build again; fix's third visit, and build after it.
        Assert.Equal(
            """
            left      at least 1 step instance, at most 4 step instances (the engine's bounds); 1 handler an ending owes a raise: fix+2
            estimate  between 3m00s and 6m00s more, from the 1 step instance that ended Done in this run
            """,
            string.Join("\n", facts.Skip(4)));
    }

    /// <summary>
    /// A handler owed its raise inside a visit of the recovery is declared beside its source - <c>recover.mend</c> - though
    /// the visit stands in the group the failure was taken in: it is timed by what its own step took before, never left out
    /// as a step that ran to no end. The same of a run whose records name their instances by keys.
    /// </summary>
    [Fact]
    public void AHandlerOwedInsideARecoveryTakenInAGroup_IsTimedByTheStepItIsDeclaredAs()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 2
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: mend
                  type: orient
                  on:
                    step: diagnose
                    outcome: failure
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
            """);
        var flow = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("stage.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage.recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 5), raisedBy: "stage.build", declared: "recover"),
                Step("stage.recover.diagnose", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), declared: "recover.diagnose", handledBy: "mend", handlers: [new FlowHandlerState("mend", "done")]),
                Step("stage.recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 5), raisedBy: "stage.recover.diagnose", declared: "recover.mend"),
                Step("stage.build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 5), finished: At(10, 6), visit: 2),
                Step("stage.recover+2", nameof(FlowInstanceState.Running), group: true, started: At(10, 6), visit: 2, raisedBy: "stage.build+2", declared: "recover"),
                Step("stage.recover+2.diagnose", nameof(FlowInstanceState.Failed), "orient", started: At(10, 6), finished: At(10, 7), declared: "recover.diagnose", handlers: [new FlowHandlerState("mend", "owed")]),
            ]);

        foreach (var held in new[] { flow, SpeltRun.Keyed(flow, flow), SpeltRun.Keyed(flow, flow).ByPlace(definition) })
        {
            var facts = FlowStatus.Facts(held.PlacedIn(definition), questions: null, updates: null, NoEngine, AsOf);

            Assert.Contains("1 handler an ending owes a raise: stage.recover+2.mend", facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)), StringComparison.Ordinal);
            Assert.Equal(
                "estimate  between 3m00s and 3m00s more, from the 2 step instances that ended Done in this run",
                facts.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// A raise whose visit is in the records is made, whatever its source's record still says - an older build wrote the
    /// visit before it wrote its source's raise, so a crash between the two, or a status read between them, finds the raise
    /// owed beside the visit it made: the visit is counted once, as itself, never beside a raise of the same id the facts
    /// would invent - which counted it twice and, both timed by the handler's step, failed the whole facts call - and no
    /// handler is said to be owed a raise. Here a loop's second iteration, whose failed build's handler a crash cut off
    /// after its visit was recorded.
    /// </summary>
    [Fact]
    public void ARaiseWhoseVisitIsRecorded_IsCountedOnceAsThatVisit_EvenWhereItsSourceStillSaysItOwed()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'rounds.done'
                  maxIterations: 2
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on:
                      step: build
                      outcome: failure
            """);
        var flow = File(
            nameof(FlowRunStatus.Paused),
            [
                Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 4), iteration: 1),
                Step("rounds#1.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), handledBy: "fix", handlers: [new FlowHandlerState("fix", "done")]),
                Step("rounds#1.fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 4), raisedBy: "rounds#1.build"),
                Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 4), iteration: 2),
                Step("rounds#2.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 4), finished: At(10, 5), handlers: [new FlowHandlerState("fix", "owed")]),
                Step("rounds#2.fix", nameof(FlowInstanceState.NotStarted), "orient", raisedBy: "rounds#2.build"),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, NoEngine, AsOf);

        Assert.Equal(
            """
            left      at least 3 step instances, at most 3 step instances (nothing more can come)
            estimate  between 3m00s and 3m00s more, from the 2 step instances that ended Done in this run
            """,
            string.Join("\n", facts.Skip(4)));
    }

    /// <summary>
    /// A raise its source's record says with no visit of it recorded - this build writes the source's raise before the
    /// visit's first record, and a crash came between the two, or the status was read between them - is a raise still
    /// owed, by the engine's own rule (<see cref="FlowInstance.RaisesOwed"/>): counted and named by the visit the resume
    /// raises, with what comes of it, never taken for a raise made, which no visit stands for.
    /// </summary>
    [Fact]
    public void ARaiseSaidWithNoVisitRecorded_IsStillOwed_AndNamedByTheVisitTheResumeRaises()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on:
                  step: build
                  outcome: failure
                then: build
                maxVisits: 3
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), handledBy: "fix", handlers: [new FlowHandlerState("fix", "done")]),
                Step("fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 4), raisedBy: "build"),
                Step("build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 4), finished: At(10, 5), visit: 2, handlers: [new FlowHandlerState("fix", "raised")]),
            ]);

        var facts = FactsOfBoth(definition, flow, questions: null, updates: null, NoEngine);

        // fix+2, which is left, and build again; fix's third visit, and build after it.
        Assert.Equal(
            "left      at least 1 step instance, at most 4 step instances (the engine's bounds); 1 handler an ending owes a raise: fix+2",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A handler whose source is under way can still be raised, though it has no instance until it is: in each scope the
    /// source is under way in, the visits its bound leaves there - counted as the engine counts them, the visits raised
    /// in that scope alone - are among the most that is left and in the estimate's upper end, each at the handler's
    /// longest. Two items of a <c>forEach</c> run beside each other, so neither is laid after the other.
    /// </summary>
    [Fact]
    public void AHandlerWhoseSourceIsUnderWay_IsCountedInEachScopeAtItsBound()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on:
                      step: build
                      outcome: failure
                    maxVisits: 2
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("items[0]", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                Step("items[0].build", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2)),
                Step("items[0].fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 4), raisedBy: "items[0].build"),
                Step("items[0].build+2", nameof(FlowInstanceState.Running), "orient", started: At(10, 9, 30), visit: 2),
                Step("items[1]", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                Step("items[1].build", nameof(FlowInstanceState.Running), "orient", started: At(10, 9, 30)),
            ]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf);

        Assert.Equal(
            "left      at least 4 step instances, at most 7 step instances (the engine's bounds)",
            facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
        Assert.Equal(
            "estimate  between 30s and 7m00s more, from the 3 step instances that ended Done in this run",
            facts.First(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The estimate's lower end lays what waits for a group after all that is left in it: the last step after the loop's two,
    /// though the step between them has no time of its own - and, where a failure in the group was taken by the recovery, after
    /// the recovery's steps, which stand in it. Red where a wait is laid only between steps that have a time, or a recovery's
    /// steps are looked for by where they stand.
    /// </summary>
    [Fact]
    public void WhatWaitsForAGroup_IsLaidAfterAllThatIsLeftInIt_ItsRecoverysStepsToo()
    {
        var looped = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'gate.ok'
                  maxIterations: 3
                steps:
                  - name: change
                    type: orient
                  - name: gate
                    type: orient
                    dependsOn: [change]
              - name: between
                type: orient
                dependsOn: [rounds]
              - name: ship
                type: orient
                dependsOn: [between]
            """);
        var recovered = Definition("""
            name: flow
            recover:
              maxVisits: 2
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
              - name: ship
                type: orient
                dependsOn: [stage]
            """);

        Assert.StartsWith(
            "estimate  between 7m00s and ",
            EstimateOf(
                looped,
                Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 3), iteration: 1),
                Step("rounds#1.change", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("rounds#1.gate", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 3)),
                Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 3), iteration: 2),
                Step("rounds#2.change", nameof(FlowInstanceState.NotStarted), "orient"),
                Step("rounds#2.gate", nameof(FlowInstanceState.NotStarted), "orient"),
                Step("between", nameof(FlowInstanceState.NotStarted), "orient"),
                Step("ship", nameof(FlowInstanceState.Done), "orient", started: At(10, 3), finished: At(10, 7)),
                Step("ship+2", nameof(FlowInstanceState.NotStarted), "orient", visit: 2)),
            StringComparison.Ordinal);
        Assert.StartsWith(
            "estimate  between 6m00s and ",
            EstimateOf(
                recovered,
                Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                Step("stage.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("stage.recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 5), raisedBy: "stage.build", declared: "recover"),
                Step("stage.recover.diagnose", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), declared: "recover.diagnose"),
                Step("stage.recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 5), declared: "recover.mend"),
                Step("stage.build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 5), finished: At(10, 6), visit: 2),
                Step("stage.recover+2", nameof(FlowInstanceState.Running), group: true, started: At(10, 6), visit: 2, raisedBy: "stage.build+2", declared: "recover"),
                Step("stage.recover+2.diagnose", nameof(FlowInstanceState.NotStarted), "orient", declared: "recover.diagnose"),
                Step("stage.recover+2.mend", nameof(FlowInstanceState.NotStarted), "orient", declared: "recover.mend"),
                Step("ship", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 2)),
                Step("ship+2", nameof(FlowInstanceState.NotStarted), "orient", visit: 2)),
            StringComparison.Ordinal);

        static string EstimateOf(WorkflowDefinition definition, params FlowStepRecord[] steps)
            => FactsOfBoth(definition, File(nameof(FlowRunStatus.Running), steps), questions: null, updates: null, Engine).First(fact => fact.StartsWith("estimate", StringComparison.Ordinal));
    }

    /// <summary>
    /// The estimate's lower end is laid over what is left with each step read once and each wait once, on no thread's stack: of
    /// 10, 1,000 and 100,000 steps left, the last first, each waiting for the one before it, each a visit of one step after the
    /// one before, or each in an iteration after the one before's, their times one after another; of as many items of a list,
    /// which run beside each other, the longest. Red where every step is asked whether it waits for every other, or a chain is
    /// walked by a call for each step of it.
    /// </summary>
    /// <param name="left">What the steps left are.</param>
    [Theory]
    [InlineData("waits")]
    [InlineData("visits")]
    [InlineData("iterations")]
    [InlineData("items")]
    public void TheEstimatesLowerEnd_IsLaid_InWorkLinearInTheStepsLeft(string left)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(left switch
                {
                    "waits" => DeepFlow.List(
                    [
                        DeepFlow.Step(DeepFlow.Name("s", 1), "orient"),
                        .. Enumerable.Range(2, size - 1).Select(at => DeepFlow.Step(DeepFlow.Name("s", at), "orient", ("dependsOn", DeepFlow.List(DeepFlow.Text(DeepFlow.Name("s", at - 1)))))),
                    ]),
                    "visits" => DeepFlow.List(DeepFlow.Step("work", "orient")),
                    "iterations" => DeepFlow.List(DeepFlow.Map(
                        ("name", DeepFlow.Text("rounds")),
                        ("repeat", DeepFlow.Map(("until", DeepFlow.Text("work.ok")), ("maxIterations", DeepFlow.Text("3")))),
                        ("steps", DeepFlow.List(DeepFlow.Step("work", "orient"))))),
                    _ => DeepFlow.List(
                        DeepFlow.Step("plan", "orient"),
                        DeepFlow.Map(("name", DeepFlow.Text("items")), ("forEach", DeepFlow.Text("plan.list")), ("dependsOn", DeepFlow.List(DeepFlow.Text("plan"))), ("steps", DeepFlow.List(DeepFlow.Step("work", "orient"))))),
                });
                var ids = new FlowInstanceTree(keyed: true);
                var first = ids.Member(null, left switch { "visits" => "work", "iterations" => "rounds", _ => "items" }, 1);
                List<FlowStepRecord> steps = [.. Enumerable.Range(1, size).Reverse().Select(at => left switch
                {
                    "waits" => Left(ids.Member(null, DeepFlow.Name("s", at), 1), DeepFlow.Name("s", at)),
                    "visits" => Left(ids.OfVisit(first, at), "work"),
                    "iterations" => Left(ids.Member(ids.IterationAt(first, at), "work", 1), "rounds.work"),
                    _ => Left(ids.Member(ids.ItemAt(first, at - 1), "work", 1), "items.work"),
                })];
                var tree = FlowScope.Of(definition);
                List<FlowStatus.Measured> measured = [.. steps.Select(step => new FlowStatus.Measured(step, tree.PlaceOf(step)!))];
                var times = measured.Select(step => step.Place).Distinct().ToDictionary(place => place, _ => (TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)));
                var flow = File(nameof(FlowRunStatus.Running), steps);

                return () => Assert.Equal(TimeSpan.FromMinutes(left == "items" ? 1 : size), FlowStatus.ChainOf(flow.PlacedIn(definition), ids, measured, times, AsOf));

                static FlowStepRecord Left(string instance, string declared) => Step(instance, nameof(FlowInstanceState.NotStarted), "orient", declared: declared);
            },
            $"the estimate's lower end over {left}");

    /// <summary>
    /// The steps the estimate leaves out are named as many as fit its line, and for the rest it says how many there are and
    /// where every one is: the run's listing of its steps, which names it - never <c>workflow.json</c>, which names none. A
    /// visit of a step that ended Done is left too, so the estimate has a time to go by and says what it leaves out beside
    /// it: where nothing left has one, the estimate is none, and says that instead.
    /// </summary>
    [Fact]
    public void StepsTheEstimateLeavesOut_PastItsLine_AreSaidListedByTheRunsListingOfItsSteps()
    {
        // More names than a line has room for (PageRoom.Line): 300 of 14 characters each, with what goes between them.
        var names = Enumerable.Range(1, 300).Select(at => DeepFlow.Name("waiting", at)).ToList();
        var definition = Definition($"""
            name: flow
            steps:
              - name: first
                type: orient
            {string.Concat(names.Select(name => $"  - name: {name}\n    type: orient\n    dependsOn: [first]\n"))}
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("first", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("first+2", nameof(FlowInstanceState.NotStarted), "orient", visit: 2),
                .. names.Select(name => Step(name, nameof(FlowInstanceState.NotStarted), "orient")),
            ]);

        var estimate = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("estimate", StringComparison.Ordinal));

        Assert.Matches("""300 steps of what is left have not run to an end in this run and are not in the estimate: waiting0000001, .* and \d+ more \(all in 'dssharness list-orchestrator r1 --steps'\)""", estimate);
    }

    /// <summary>
    /// A wait for room is read as the admission classes its own words: a claim, the run to be quiet, each counter of the run's
    /// limits, the first look of a walk that has not weighed the step yet, and each word of the machine its legs run on are
    /// ones, left out of the estimate and said to be; a dependency whose name holds the word of a claim is a step, and is not.
    /// Red for each word the estimate takes for a step's.
    /// </summary>
    [Fact]
    public void AWaitForRoom_IsReadAsTheAdmissionClassesIt()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: claims
                type: orient
              - name: think
                type: orient
                dependsOn: [claims]
            """);
        FlowFile Waiting(string wait)
            => File(
                nameof(FlowRunStatus.Running),
                [
                    Step("claims", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("claims+2", nameof(FlowInstanceState.Running), "orient", started: At(10, 9, 30), visit: 2),
                    Step("think", nameof(FlowInstanceState.NotStarted), "orient", waitsOn: [wait]),
                ]);
        string EstimateOf(FlowFile flow)
            => FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("estimate", StringComparison.Ordinal));

        Assert.All(
            new[] { FlowWaits.Claim, FlowWaits.Quiet, FlowWaits.NotWeighed, FlowWaits.ReasoningAgents, FlowWaits.ParallelProcesses, FlowWaits.OpenAgents, FlowWaits.MachineQueue, FlowWaits.MachineMemory, FlowWaits.MachineRoom, FlowWaits.AnotherRun },
            word => Assert.Equal(
                "estimate  between 30s and 30s more, from the 1 step instance that ended Done in this run; 1 step of what is left has not run to an end in this run and is not in the estimate: think; not counting a wait for a claim, for the run to be quiet, for room under its limits or for the admission walk to weigh a step",
                EstimateOf(Waiting(word))));
        Assert.Equal(
            "estimate  between 30s and 30s more, from the 1 step instance that ended Done in this run; 1 step of what is left has not run to an end in this run and is not in the estimate: think",
            EstimateOf(Waiting("claims")));
    }

    /// <summary>
    /// What a scope at any depth may still make is read with the groups around it read once: of a group 10, 1,000 and 100,000
    /// deep whose step a handler sends the run back to, what may come is the step, the handler's two visits and the step
    /// again at each - five instances - and with the outermost group an always one, whose steps no redirect resets, the
    /// step and the two visits, in work and text linear in the depth. Red where an always group past the scope's own is not
    /// found, or is looked for by walking out from it (FlowScope.Tree.AlwaysAround).
    /// </summary>
    /// <param name="always">Whether the outermost group says <c>always</c>.</param>
    /// <param name="instances">How many instances may still come of the scope.</param>
    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 3)]
    public void WhatMayComeOfAScopeAtAnyDepth_IsRead_WithTheGroupsAroundItReadOnce(bool always, int instances)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) => [DeepFlow.Map(
                    [
                        ("name", DeepFlow.Text(DeepFlow.Name("g", level))),
                        .. always && level == 1 ? [("always", DeepFlow.Text("true"))] : Array.Empty<(string, YamlDotNet.RepresentationModel.YamlNode)>(),
                        ("steps", inner),
                    ])],
                    DeepFlow.Step("work", "orient"),
                    DeepFlow.Step(
                        "again",
                        "orient",
                        ("on", DeepFlow.Map(("step", DeepFlow.Text("work")), ("outcome", DeepFlow.Text("failure")))),
                        ("then", DeepFlow.Text("work")),
                        ("maxVisits", DeepFlow.Text("2")))));
                var scope = Step(string.Join('.', Enumerable.Range(1, size).Select(level => DeepFlow.Name("g", level))), nameof(FlowInstanceState.Running), group: true);

                // The run's own top level is ended, so what may come is the one scope's.
                var flow = File(nameof(FlowRunStatus.Done), [scope]);

                return () => Assert.Equal(instances, Coming(definition, flow, [scope]).Count);
            },
            "what may come of a scope at any depth");

    /// <summary>
    /// What no numeric bound holds is said once for its step, however many instances of it are open, and its path is made that
    /// once alone: 10, 1,000 and 100,000 items under way as many groups deep, each holding an open repeat no number bounds, say
    /// the one repeat in work and text linear in the items and the depth. Red where the words are made for each instance and
    /// then dropped (FlowComing.Unbound).
    /// </summary>
    [Fact]
    public void WhatNoBoundHolds_IsSaidOnceForItsStep_InWorkLinearInItsInstancesAndItsDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) => [DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner))],
                    DeepFlow.Map(
                        ("name", DeepFlow.Text("items")),
                        ("forEach", DeepFlow.Text("input.list")),
                        ("steps", DeepFlow.List(DeepFlow.Map(
                            ("name", DeepFlow.Text("sweep")),
                            ("repeat", DeepFlow.Map(
                                ("until", DeepFlow.Text("sweep.done")),
                                ("rounds", DeepFlow.Text("1")),
                                ("blocking", DeepFlow.Text("sweep.done")),
                                ("blockersLimitRounds", DeepFlow.Text("false")))),
                            ("steps", DeepFlow.List(DeepFlow.Step("clean", "orient")))))))));
                var sweep = FlowScope.Of(definition).All.Single(placed => placed.Name == "sweep");
                var ids = new FlowInstanceTree(keyed: true);
                string? scope = null;

                for (var level = 1; level <= size; level++)
                {
                    scope = ids.Member(scope, DeepFlow.Name("g", level), 1);
                }

                var items = ids.Member(scope, "items", 1);
                var open = Enumerable.Range(0, size)
                    .Select(at => new FlowStepRecord(ids.Member(ids.ItemAt(items, at), "sweep", 1), "sweep", Group: true, nameof(FlowInstanceState.Running), Attempt: 1, Visit: 1, Answers: [], WaitsOn: []) { Place = sweep.Index })
                    .ToList();

                // The run's own top level is ended, so what may come is the open repeats'.
                var flow = File(nameof(FlowRunStatus.Done), open);

                return () => Assert.EndsWith(
                    ".items.sweep' repeats with no numeric bound of its own",
                    Assert.Single(new FlowComing(flow.PlacedIn(definition), ids, open, raises: [], questions: null, updates: null).Unbounded),
                    StringComparison.Ordinal);
            },
            "what no bound holds");

    /// <summary>
    /// What a run just begun may still make is counted at any depth of its workflow with no stack spent on the depth: groups
    /// 10, 1,000 and 100,000 deep, each holding a step, a handler that sends the run back to it twice, and the next group - of
    /// each level the step, the handler's two visits, the step again at each, and the group - and where the group waits for
    /// the step, the group again at each too, so what each level makes is made three times over, to the most a count holds.
    /// Red where a level is weighed again each time one above it asks (FlowComing.DependsOn).
    /// </summary>
    /// <param name="waits">Whether each level's group waits for its step.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatARunJustBegunMayMake_IsCounted_InWorkLinearInTheDepth(bool waits)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) =>
                    [
                        DeepFlow.Step(DeepFlow.Name("x", level), "orient"),
                        DeepFlow.Step(
                            DeepFlow.Name("h", level),
                            "orient",
                            ("on", DeepFlow.Map(("step", DeepFlow.Text(DeepFlow.Name("x", level))), ("outcome", DeepFlow.Text("failure")))),
                            ("then", DeepFlow.Text(DeepFlow.Name("x", level))),
                            ("maxVisits", DeepFlow.Text("2"))),
                        waits
                            ? DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("dependsOn", DeepFlow.List(DeepFlow.Text(DeepFlow.Name("x", level)))), ("steps", inner))
                            : DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner)),
                    ],
                    DeepFlow.Step("leaf", "orient")));
                var flow = File(nameof(FlowRunStatus.Running), []);

                // From the deepest out: the step, its handler's two visits and the step again at each are five; the group is
                // its own record and what is below it, made once - or once more at each of the handler's visits.
                var instances = 1L;

                for (var level = size; level > 0; level--)
                {
                    instances = FlowComing.Add(5, FlowComing.Times(waits ? 3 : 1, FlowComing.Add(1, instances)));
                }

                return () => Assert.Equal(instances, Coming(definition, flow, []).Count);
            },
            "what a run just begun may make");

    /// <summary>
    /// The longest a step may take is found at any depth of its workflow with no stack spent on the depth: groups 10, 1,000
    /// and 100,000 deep around one step that took 30 seconds take 30 seconds each, and how long each of them takes is asked in
    /// work linear in the groups. Red where each group asked of is timed
    /// again (FlowComing.LongestOf).
    /// </summary>
    [Fact]
    public void TheLongestEachGroupMayTake_IsFound_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) => [DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner))],
                    DeepFlow.Step("leaf", "orient")));
                var flow = File(nameof(FlowRunStatus.Running), []);
                var groups = FlowScope.Of(definition).All.Where(placed => placed.Members.Count > 0).ToList();
                var times = new Dictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)>(ReferenceEqualityComparer.Instance)
                {
                    [FlowScope.Of(definition).All[^1]] = (TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)),
                };

                return () =>
                {
                    var coming = Coming(definition, flow, []);

                    Assert.Equal(size, groups.Count);
                    Assert.All(groups, group => Assert.Equal(TimeSpan.FromSeconds(30).Ticks, coming.LongestOf(new FlowComing.Unit(FlowComing.Made.Visit, group, 1), times)));
                };
            },
            "the longest each group may take");

    /// <summary>
    /// What each step of a chain sends the run back over is weighed without being listed: 10, 1,000 and 100,000 steps of one
    /// scope, each waiting for the one before it and each with a handler that sends the run back to it twice, over the step
    /// and every step after it - and all of it timed alike - in work linear in the steps. Red where what a step sends the run
    /// back over is gone through for each step that can be sent back to (FlowComing, by FlowScopeResets and ReachedWeights),
    /// or where who sends the run back over a step is found for each handler that does (FlowComing.SentBackBy).
    /// </summary>
    [Fact]
    public void WhatEachStepOfAChainSendsTheRunBackOver_IsWeighed_InWorkLinearInTheChain()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(
                    new YamlDotNet.RepresentationModel.YamlSequenceNode(Enumerable.Range(1, size).SelectMany(at => (YamlDotNet.RepresentationModel.YamlNode[])
                    [
                        at == 1
                            ? DeepFlow.Step(DeepFlow.Name("s", at), "orient")
                            : DeepFlow.Step(DeepFlow.Name("s", at), "orient", ("dependsOn", DeepFlow.List(DeepFlow.Text(DeepFlow.Name("s", at - 1))))),
                        DeepFlow.Step(
                            DeepFlow.Name("h", at),
                            "orient",
                            ("on", DeepFlow.Map(("step", DeepFlow.Text(DeepFlow.Name("s", at))), ("outcome", DeepFlow.Text("failure")))),
                            ("then", DeepFlow.Text(DeepFlow.Name("s", at))),
                            ("maxVisits", DeepFlow.Text("2"))),
                    ])));
                var flow = File(nameof(FlowRunStatus.Running), []);
                var times = Enumerable.Range(1, size).ToDictionary(at => definition.PlaceOf(DeepFlow.Name("s", at)), _ => (TimeSpan.FromTicks(1), TimeSpan.FromTicks(1)));

                return () =>
                {
                    var coming = Coming(definition, flow, []);

                    // Each step once, each handler twice, and the steps from each on, twice, n + 2n + n(n + 1); and each handler
                    // but the first passed by once, as the step it is on ends well having been sent back over by another's.
                    Assert.Equal(((long)size * size) + (5L * size) - 1, coming.Count);
                    Assert.Equal(((long)size * size) + (2L * size), coming.Units.Sum(unit => unit.Times * coming.LongestOf(unit, times)));
                };
            },
            "what each step of a chain sends the run back over");

    /// <summary>
    /// The run's records are read once for every scope still open and every loop still going round: of 10, 1,000 and 100,000
    /// records, five of each item under way - the item, a stage whose handler sends the run back over it and was raised
    /// once, and a loop that made one of its three rounds - the handler's visits made in each item, and the rounds each loop
    /// made and was granted past its bound, are taken from one pass of them, and what each item may still make is counted.
    /// Red where the records or the answers are gone through for each scope, for each loop or for each handler
    /// (FlowComing.Records, FlowGrants.Iterations).
    /// </summary>
    [Fact]
    public void WhatManyOpenScopesMayStillMake_IsCounted_InWorkLinearInTheRecords()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Definition("""
                    name: flow
                    steps:
                      - name: plan
                        type: orient
                      - name: items
                        forEach: plan.list
                        dependsOn: [plan]
                        steps:
                          - name: prepare
                            type: orient
                          - name: stage
                            dependsOn: [prepare]
                            steps:
                              - name: test
                                type: orient
                              - name: fix
                                type: orient
                                on: {step: test, outcome: failure}
                                then: prepare
                          - name: rounds
                            repeat:
                              until: 'rounds.done'
                              maxIterations: 3
                            steps:
                              - name: work
                                type: orient
                    """);
                var flow = File(
                    nameof(FlowRunStatus.Running),
                    [
                        Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                        Step("items", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                        .. Enumerable.Range(1, size / 5).SelectMany(at =>
                        {
                            // Each item's index of one width, so no id grows longer as the sizes do.
                            var item = $"items[{1_000_000 + at}]";

                            return (FlowStepRecord[])
                            [
                                Step(item, nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                                Step($"{item}.stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 2)),
                                Step($"{item}.stage.fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 3), finished: At(10, 4), raisedBy: $"{item}.stage.test"),
                                Step($"{item}.rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                                Step($"{item}.rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2), iteration: 1),
                            ];
                        }),
                    ]);
                var left = flow.Steps.Where(step => step.State == nameof(FlowInstanceState.Running)).ToList();
                var questions = new FlowQuestionsFile(
                    1,
                    "r1",
                    AsOf,
                    [
                        .. Enumerable.Range(1, size / 5).Select(at => new FlowQuestionEntry(
                            $"q{1_000_000 + at}",
                            "answered",
                            "loopBound",
                            At(10, 4),
                            [],
                            [new FlowQuestionOption("more", "one more round"), new FlowQuestionOption("accept", "what is left is accepted")],
                            [new FlowAnswerRecord("more", At(10, 5))],
                            RaisedBy: new FlowQuestionRaisedBy("engine", $"items[{1_000_000 + at}].rounds"))),
                    ]);

                // Of each item: prepare 1; in the stage under way, test and fix once more, 2; two turns of fix's loop, each
                // prepare and the stage whole, 2 x 4; and three rounds, the one granted among them, each its record and work, 6.
                return () => Assert.Equal(17L * (size / 5), Coming(definition, flow, left, questions).Count);
            },
            "what many open scopes may still make");

    /// <summary>
    /// A workflow used as a step counts what it may still make as the run makes it: a failure of its step reaches the
    /// recovery it declares, though the flow declares none, where the policy that says so is the one the use fills its input
    /// with; and its handler sends the run back to the step the use names in the same way, over the use itself. Just begun:
    /// the step before it and the use whole - its build and check, two visits of its recovery with build again after each, and
    /// fix - and fix's one turn, with both of the flow's steps again. With its recovery under way: the recovery's own step and
    /// build again, its second visit and build after it, check, fix in the scope it stands in, and the one turn.
    /// </summary>
    [Fact]
    public void AUsedWorkflow_CountsTheRecoveryItsFailuresReach_AndTheStepsTheUseNames()
    {
        var (definition, problems) = WorkflowResolver.Resolve(
            Definition("""
                name: flow
                steps:
                  - name: plan
                    type: orient
                  - name: items
                    dependsOn: [plan]
                    use: ./w/w.yml
                    with:
                      failTo: recover
                      back: plan
                """),
            "flow",
            path => path == "flow/w/w.yml"
                ? """
                  name: w
                  inputs:
                    - name: failTo
                      kind: step
                      default: pause
                    - name: back
                      kind: step
                      required: true
                  steps:
                    - name: build
                      type: orient
                      onFailure: '{input.failTo}'
                    - name: check
                      type: orient
                      dependsOn: [build]
                    - name: fix
                      type: orient
                      on: {step: check, outcome: failure}
                      then: '{input.back}'
                      maxVisits: 1
                  recover:
                    maxVisits: 2
                    onSuccess: failed-step
                    onFailure: pause
                    steps:
                      - name: mend
                        type: orient
                  """
                : null);

        Assert.Empty(problems);

        // plan 1; items 1 + build 1 + (2 x (recover + mend + build)) 6 + check 1 + fix 1 = 10; fix's turn at the top, plan 1 +
        // items 10 = 11, fix passed by at its bound there.
        Assert.Equal(
            "left      at least 0 step instances, at most 22 step instances (the engine's bounds)",
            Left(File(nameof(FlowRunStatus.Running), [])));

        // The two under way; mend 1 and build 1; a second visit, recover + mend + build, 3; check 1; fix 1; fix's turn 11.
        Assert.Equal(
            "left      at least 2 step instances, at most 20 step instances (the engine's bounds)",
            Left(File(
                nameof(FlowRunStatus.Running),
                [
                    Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("items", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("items.build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2)),
                    Step("items.recover", nameof(FlowInstanceState.Running), group: true, started: At(10, 2), raisedBy: "items.build"),
                ])));

        string Left(FlowFile flow)
            => FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal));
    }

    /// <summary>
    /// A step made again by what its own making sends the run back over has no numeric bound, for each time it is made its
    /// handlers' bounds begin again: two groups, each with a handler that sends the run back to the step the other waits for,
    /// are said to come back to themselves, and the run's own bound is the most - never counted as though the second group
    /// made nothing. Red where what is weighed while it is being weighed is nothing said (FlowComing, by Memo.Cycles).
    /// </summary>
    [Fact]
    public void GroupsWhoseHandlersSendTheRunBackOverEachOther_HaveNoNumericBound()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: x
                type: orient
              - name: y
                type: orient
              - name: one
                dependsOn: [y]
                steps:
                  - name: test
                    type: orient
                  - name: mend
                    type: orient
                    on: {step: test, outcome: failure}
                    then: x
              - name: two
                dependsOn: [x]
                steps:
                  - name: check
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: check, outcome: failure}
                    then: y
            """);

        Assert.Equal(
            "left      at least 0 step instances; no number holds what may still come: 'one' can send the run back over itself, made anew each time with every bound in it",
            FlowStatus.Facts(File(nameof(FlowRunStatus.Running), []).PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A handler of the recovery that sends the run back to a step of the flow makes what that resets again, and what can end
    /// again raises its own handlers: with build under way, whose failure the recovery takes once, and prepare done, which
    /// passed late by, the recovery's handler going back to prepare counts prepare and build at its visit, and late, which
    /// prepare's ending can raise now, counts too. Red where what the recovery's handlers reset is not found to end again
    /// (FlowComing.ScopeAt).
    /// </summary>
    [Fact]
    public void AHandlerOfTheRecovery_MakesAStepItGoesBackToEndAgain()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
                - name: again
                  type: orient
                  on: {step: mend, outcome: failure}
                  then: prepare
                  maxVisits: 1
            steps:
              - name: prepare
                type: orient
              - name: late
                type: orient
                on: {step: prepare, outcome: failure}
                maxVisits: 1
              - name: build
                type: orient
                dependsOn: [prepare]
                onFailure: recover
            """);
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("prepare", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("late", nameof(FlowInstanceState.Skipped), "orient"),
                Step("build", nameof(FlowInstanceState.Running), "orient", started: At(10, 1)),
            ]);

        // The build under way; late 1; the recovery once - its record, mend, again, and prepare and build - 5, with build
        // again 1.
        Assert.Equal(
            "left      at least 1 step instance, at most 8 step instances (the engine's bounds)",
            FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Engine, AsOf).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What is left of a run with <paramref name="steps"/> for its records, as its facts say it - the same of a run whose
    /// records name their instances by keys (<see cref="FactsOfBoth"/>).
    /// </summary>
    private static string MostOf(WorkflowDefinition definition, IReadOnlyList<FlowStepRecord> steps, IReadOnlyList<FlowRedirectRecord>? redirects = null)
        => FactsOfBoth(definition, File(nameof(FlowRunStatus.Running), steps) with { Redirects = redirects }, questions: null, updates: null, Engine)
            .First(fact => fact.StartsWith("left", StringComparison.Ordinal));

    /// <summary>
    /// The most a run's status says is left is a bound, and one the engine can come to: a run driven by the engine to all its
    /// declarations allow - a handler passed by and raised after all, with the handler of its own ending, one whose loop makes
    /// the group it stands in anew, a handler the recovery puts right past its own bound, a step the recovery puts right and what waits for it, and what waits for one in a group that failed beside it, left a
    /// record that it never ran at each visit, and a handler, a loop and a step of the recovery's given more past their bounds
    /// by the workflow's own answers - makes exactly what its first step's start said it may, and at
    /// each step's start after it what was made by then and the most said to come hold what the run makes in the end.
    /// </summary>
    /// <param name="steps">The flow's steps, under a recovery of one step to its bound of two.</param>
    /// <param name="fail">The visits that end failed; every other ends done.</param>
    /// <param name="made">How many instances the run makes.</param>
    /// <param name="outputs">The output each visit named ends done with, <c>visit=json</c> apart by spaces; none where none has one.</param>
    [Theory]
    [InlineData(
        """
          - name: build
            type: orient
            onFailure: recover
          - name: verify
            type: orient
            dependsOn: [build]
        """,
        "build build+2",
        8)]
    [InlineData(
        """
          - name: build
            type: orient
          - name: fix
            type: orient
            on: {step: build, outcome: failure}
            maxVisits: 1
            onFailure: recover
        """,
        "build fix fix+2",
        8)]
    [InlineData(
        """
          - name: build
            type: orient
          - name: late
            type: orient
            on: {step: build, outcome: failure}
            maxVisits: 1
          - name: test
            type: orient
            dependsOn: [build]
          - name: fix
            type: orient
            on: {step: test, outcome: failure}
            then: build
            maxVisits: 1
        """,
        "test build+2",
        7)]
    [InlineData(
        """
          - name: build
            type: orient
          - name: late
            type: orient
            on: {step: build, outcome: failure}
            maxVisits: 1
          - name: last
            type: orient
            on: {step: late, outcome: end}
            maxVisits: 1
          - name: test
            type: orient
            dependsOn: [build]
          - name: fix
            type: orient
            on: {step: test, outcome: failure}
            then: build
            maxVisits: 1
        """,
        "test build+2",
        9)]
    [InlineData(
        """
          - name: stage
            onFailure: continue
            steps:
              - name: beside
                type: orient
              - name: work
                type: orient
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [work, beside]
        """,
        "stage.beside stage.work stage.work+2",
        12)]
    [InlineData(
        """
          - name: prepare
            type: orient
          - name: stage
            dependsOn: [prepare]
            steps:
              - name: test
                type: orient
              - name: fix
                type: orient
                on: {step: test, outcome: failure}
                then: prepare
                maxVisits: 2
        """,
        "stage.test stage+2.test",
        12)]
    [InlineData(
        """
          - name: build
            type: orient
          - name: polish
            type: orient
            on: {step: build, outcome: success}
            then: build
            maxVisits: 1
            answers:
              visitBound: {answer: more, times: 2, then: accept}
        """,
        "none",
        7)]

    // build four times and polish three, each turn of polish raising note or passing it by as its when reads: note passed by
    // and note raised, 2.
    [InlineData(
        """
          - name: build
            type: orient
          - name: polish
            type: orient
            on: {step: build, outcome: success}
            then: build
            maxVisits: 1
            answers:
              visitBound: {answer: more, times: 2, then: accept}
          - name: note
            type: orient
            on: {step: polish, outcome: end}
            when: 'polish.go'
            maxVisits: 1
        """,
        "none",
        9,
        """polish={"go":false} polish+2={"go":true} polish+3={"go":false}""")]
    [InlineData(
        """
          - name: rounds
            repeat:
              until: 'work.done ?? false'
              maxIterations: 1
            answers:
              loopBound: {answer: more, times: 2, then: accept}
            steps:
              - name: work
                type: orient
        """,
        "none",
        7)]
    [InlineData(
        """
          - name: build
            type: orient
            onFailure: recover
            answers:
              recoveryBound: {answer: more, times: 1, then: fail}
        """,
        "build build+2 build+3",
        10)]
    public async Task TheMostSaidToBeLeft_IsWhatTheEngineMakesAtItsMost_AndNeverLess(string steps, string fail, int made, string? outputs = null)
    {
        var definition = Definition($"name: flow\nrecover:\n  maxVisits: 2\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n{steps}\n");
        var failing = fail.Split(' ').ToHashSet(StringComparer.Ordinal);
        var output = (outputs ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var bounds = new List<int>();
        var runner = new FakeRunner(run =>
        {
            // What is recorded by now, and what may come past the instances that are left, each of which is recorded.
            var flow = store.ReadFlow(layout)!;
            var said = System.Text.RegularExpressions.Regex.Match(
                FlowStatus.Facts(flow.PlacedIn(definition), store.ReadFlowQuestions(layout), updates: null, Engine, clock.GetUtcNow()).First(fact => fact.StartsWith("left", StringComparison.Ordinal)),
                "^left      at least ([0-9]+) step instances?, at most ([0-9]+) step instances? ");

            bounds.Add(flow.Steps.Count
                + int.Parse(said.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)
                - int.Parse(said.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            return failing.Contains(run.Spelling) ? Broken() : Passed(output.GetValueOrDefault(run.Spelling));
        });

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records)
                .RunAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        Assert.Equal(made, store.ReadFlow(layout)!.Steps.Count);
        Assert.Equal(made, bounds[0]);
        Assert.All(bounds, bound => Assert.True(bound >= made, $"{bound} said at most, and {made} made"));
    }

    /// <summary>
    /// A handler the recovery takes is raised again past its own bound at each visit of it, and counted so wherever what
    /// raises it stands: at the top level and in a group not begun alike - build, the handler, and at each of the recovery's
    /// two visits its record, its step and the handler again. Red where a handler is held to its own bound whatever the
    /// recovery puts right (FlowComing.PartsOf, FlowComing.ScopeAt).
    /// </summary>
    /// <param name="grouped">Whether the two stand in a group.</param>
    /// <param name="most">How many instances may come, the group's own record among them.</param>
    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 9)]
    public void AHandlerTheRecoveryTakes_IsCountedAgainPastItsBound(bool grouped, int most)
    {
        const string Steps = """
            - name: build
              type: orient
            - name: fix
              type: orient
              on: {step: build, outcome: failure}
              maxVisits: 1
              onFailure: recover
            """;
        var definition = Definition(
            "name: flow\nrecover:\n  maxVisits: 2\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n"
            + (grouped ? $"  - name: stage\n    steps:\n      {Steps.Replace("\n", "\n      ", StringComparison.Ordinal)}\n" : $"  {Steps.Replace("\n", "\n  ", StringComparison.Ordinal)}\n"));

        Assert.Equal($"left      at least 0 step instances, at most {most} step instances (the engine's bounds)", MostOf(definition, []));
    }

    /// <summary>
    /// What a visit of the recovery sends back is the step it puts right and all that depends on it, and each of that which
    /// holds a record by then is drawn again: in a group whose other step can fail beside the one being put right, what waits
    /// for it is left a record that it never ran, and a handler of that one with it, and both run after all. Once the group
    /// failed so, what it left is counted once more, and no more than that. Red where what depends on the step is taken to have
    /// waited for it whatever its group did (FlowComing.CutBeside, FlowComing.CutIn), or a record is looked for by what left
    /// it alone.
    /// </summary>
    [Fact]
    public void WhatWaitsForAStepTheRecoveryTakes_IsCountedAgain_WhereItsGroupFailsBesideIt()
    {
        static WorkflowDefinition Staged(string others)
            => Definition("name: flow\nrecover:\n  maxVisits: 1\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n"
                + "steps:\n  - name: stage\n    steps:\n"
                + "      - name: work\n        type: orient\n        onFailure: recover\n"
                + "      - name: after\n        type: orient\n        dependsOn: [work]\n"
                + others);

        const string Beside = "      - name: beside\n        type: orient\n";

        // The stage, work and after; the recovery once, its record and mend, and work again.
        Assert.Equal("left      at least 0 step instances, at most 6 step instances (the engine's bounds)", MostOf(Staged(string.Empty), []));

        // With beside, 1, whose failure fails the stage while work is at work: after's record that it never ran, 1.
        Assert.Equal("left      at least 0 step instances, at most 8 step instances (the engine's bounds)", MostOf(Staged(Beside), []));

        // A handler each ending of after raises follows that record with one of its own, 1, and is raised after all, 1.
        Assert.Equal(
            "left      at least 0 step instances, at most 10 step instances (the engine's bounds)",
            MostOf(Staged($"{Beside}      - name: late\n        type: orient\n        on: {{step: after, outcome: end}}\n        maxVisits: 1\n"), []));

        // A handler work's being done raises can fail beside what waits for work, and not beside work: itself, 1, and its record
        // as work's failure passes it by, 1.
        Assert.Equal(
            "left      at least 0 step instances, at most 8 step instances (the engine's bounds)",
            MostOf(Staged("      - name: note\n        type: orient\n        on: {step: work, outcome: success}\n        maxVisits: 1\n"), []));

        // The stage and work are left; the recovery once, its record and mend, and work again, 3; and after again, 1.
        Assert.Equal(
            "left      at least 2 step instances, at most 6 step instances (the engine's bounds)",
            MostOf(
                Staged(Beside),
                [
                    Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                    Step("stage.work", nameof(FlowInstanceState.Running), "orient", started: At(10, 0)),
                    Step("stage.after", nameof(FlowInstanceState.NotRun), "orient") with { NotRunCause = nameof(FlowNotRunCause.GroupFailed) },
                    Step("stage.beside", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), failure: FlowStepRecord.NameOf(FlowFailure.TakenByGroup)),
                ]));
    }

    /// <summary>
    /// A work item's step the recovery takes can be cut off by its group failing while it is at work, though nothing of its
    /// own item is at work beside it: another item of the forEach can fail and end the group, leaving what waits for the step
    /// a record that it never ran, drawn again once the step is put right. Red where only a step of the same item at work
    /// beside it is taken to cut it off (FlowComing.CutBeside).
    /// </summary>
    [Fact]
    public void WhatWaitsForAWorkItemsStepTheRecoveryTakes_IsCountedAgain_ForAnotherItemCanFailBesideIt()
    {
        static WorkflowDefinition Grouped(string over)
            => Definition("name: flow\nrecover:\n  maxVisits: 1\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n"
                + "steps:\n  - name: plan\n    type: orient\n  - name: items\n" + over + "    dependsOn: [plan]\n    steps:\n"
                + "      - name: work\n        type: orient\n        onFailure: recover\n"
                + "      - name: after\n        type: orient\n        dependsOn: [work]\n");

        var plan = Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1));

        // A group of one visit, nothing beside work: the group and work are left; after, 1; the recovery once, its record and
        // mend, and work again, 3 - after waited for work, and its one visit is counted already.
        Assert.Equal(
            "left      at least 2 step instances, at most 6 step instances (the engine's bounds)",
            MostOf(
                Grouped(string.Empty),
                [
                    plan,
                    Step("items", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("items.work", nameof(FlowInstanceState.Running), "orient", started: At(10, 1)),
                ]));

        // A work item: the forEach, the item and work are left; after, 1; the recovery once, its record and mend, and work
        // again, 3; and after's record that it never ran, as another item's failure ends the group, 1.
        Assert.Equal(
            "left      at least 3 step instances, at most 8 step instances (the engine's bounds)",
            MostOf(
                Grouped("    forEach: plan.items\n"),
                [
                    plan,
                    Step("items", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("items[0]", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("items[0].work", nameof(FlowInstanceState.Running), "orient", started: At(10, 1)),
                ]));
    }

    /// <summary>
    /// A step an issue stopped takes what depends on it with it as it is sent back, though that ran: the recovery's two visits
    /// for the issue, each its record and its step, and then the reporter and the build after it again. Red where the reporter
    /// is counted alone (FlowComing.ScopeAt, by what a step sent back takes along).
    /// </summary>
    [Fact]
    public void AStepAnIssueStopped_IsCountedAgain_WithWhatDependsOnIt()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 2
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
              - name: build
                type: orient
                dependsOn: [think]
              - name: ship
                type: orient
                dependsOn: [build]
            """);
        var triage = Step("triage", nameof(FlowInstanceState.Running), "reason", started: At(10, 2), raisedBy: "think") with
        {
            Issue = new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: true),
        };
        FlowStepRecord[] began =
        [
            Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
            triage,
            Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2)),
        ];

        // The two visits, 4, think and build again, 2, and ship, not drawn yet, 1; and ship again, where it ran too, the same.
        Assert.Equal(7, Coming(definition, File(nameof(FlowRunStatus.Running), began), [triage]).Count);
        Assert.Equal(
            7,
            Coming(definition, File(nameof(FlowRunStatus.Running), [.. began, Step("ship", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3))]), [triage]).Count);
    }

    /// <summary>
    /// What each step of a chain takes along as the recovery puts it right is counted without being listed for each: 10, 1,000
    /// and 100,000 steps of one group, each waiting for the one before it, beside one that can fail while any of them is at
    /// work - in a run not begun and in a group under way alike. Red where what depends on each step is gone through for each
    /// step the recovery can take, or what can be at work beside it is (FlowComing.CutBeside, FlowComing.ScopeAt).
    /// </summary>
    /// <param name="open">Whether the group is under way.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatEachStepOfAChainTakesAlong_IsCounted_InWorkLinearInTheChain(bool open)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(
                    DeepFlow.List(DeepFlow.Map(
                        ("name", DeepFlow.Text("stage")),
                        ("steps", new YamlDotNet.RepresentationModel.YamlSequenceNode(
                        [
                            DeepFlow.Step("beside", "orient"),
                            .. Enumerable.Range(1, size).Select(at => DeepFlow.Step(
                                DeepFlow.Name("s", at),
                                "orient",
                                [("onFailure", DeepFlow.Text("recover")), .. at == 1 ? Array.Empty<(string, YamlDotNet.RepresentationModel.YamlNode)>() : [("dependsOn", DeepFlow.List(DeepFlow.Text(DeepFlow.Name("s", at - 1))))]])),
                        ])))),
                    ("recover", DeepFlow.Map(
                        ("maxVisits", DeepFlow.Text("1")),
                        ("onSuccess", DeepFlow.Text("failed-step")),
                        ("onFailure", DeepFlow.Text("pause")),
                        ("steps", DeepFlow.List(DeepFlow.Step("diagnose", "orient"))))));
                FlowStepRecord[] left = open ? [Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0))] : [];
                var flow = File(nameof(FlowRunStatus.Running), left);

                // The stage, where it is not under way, and the one beside; each step, its visit of the recovery, two, and itself
                // again; and, as each is put right, a record of each step after it.
                var most = (open ? 1 : 2) + (4L * size) + ((long)size * (size - 1) / 2);

                return () => Assert.Equal(most, Coming(definition, flow, left).Count);
            },
            "what each step of a chain takes along");

    /// <summary>
    /// A step of the recovery that works on its source (<see cref="WorkflowStep.RaisedBySendBack"/>) is raised for each step a
    /// visit sends back, which no bound of the recovery's schedule counts: it counts once in each visit that may come, and
    /// once for a visit that ended done and has not sent its step back yet, where that step works in an agent - with the
    /// step again - and none once the visit's record says it did.
    /// </summary>
    [Fact]
    public void AStepOfTheRecoveryRaisedByASendBack_IsCountedForEachStepSentBack()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
                - name: take-in
                  type: refresh
                  of: source
                  all: true
            steps:
              - name: worker
                type: create-agent
                agent: worker.md
              - name: check
                type: build
                in: worker
                dependsOn: [worker]
                onFailure: recover
            """);

        // worker and check; the recovery once, its record, mend and take-in, 3; and check again, 1.
        Assert.Equal("left      at least 0 step instances, at most 6 step instances (the engine's bounds)", MostOf(definition, []));

        IReadOnlyList<FlowStepRecord> Mended(string? agent, IReadOnlyList<string> sentBack)
            =>
            [
                Step("worker", nameof(FlowInstanceState.Done), "create-agent", started: At(10, 0), finished: At(10, 1)),
                Step("check", nameof(FlowInstanceState.Failed), "build", started: At(10, 1), finished: At(10, 2), agent: agent),
                Step("recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 2), finished: At(10, 3), raisedBy: "check") with { Reruns = sentBack },
                Step("recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3)),
            ];

        // check again, and the take-in into the tree of its agent; none for a step that works in the main tree.
        Assert.Equal("left      at least 0 step instances, at most 2 step instances (the engine's bounds)", MostOf(definition, Mended("worker-1", sentBack: [])));
        Assert.Equal("left      at least 0 step instances, at most 1 step instance (the engine's bounds)", MostOf(definition, Mended(agent: null, sentBack: [])));

        // The visit's record says it sent check back, whose next visit a redirect's record or its own holds.
        Assert.Equal("left      at least 0 step instances, at most 0 step instances (nothing more can come)", MostOf(definition, Mended("worker-1", sentBack: ["check"])));
    }

    /// <summary>
    /// A pre-existing issue still to settle counts what the engine may make of it: its triage, where none is raised for it
    /// yet; the recovery its triage can send it to, to its bound, once for the issue; and where one's triage can name
    /// another's, as a repeat of it or of one root cause, a triage of its own once for any two, for the one named may end
    /// without what the name needs. An issue a visit of the recovery fixed makes nothing more, one that joined it only where
    /// that visit began before it did, and an issue that stops its reporter has it run again, whose own issues no number
    /// holds.
    /// </summary>
    [Fact]
    public void AnIssueStillToSettle_CountsItsTriage_AndTheRecoveryItCanBeSentTo()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 2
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);

        static FlowPreExistingReport Issue(string title, bool blocks = false) => new(title, "what it is", "src/Parser.cs", "read the file and saw it", blocks);

        static FlowStepRecord Triage(string instance, string state, string? output = null, bool blocks = false)
            => Step(instance, state, "reason", started: At(10, 2), raisedBy: "think") with
            {
                Issue = Issue(instance, blocks),
                Output = output is null ? null : JsonNode.Parse(output),
                EndedIn = state == nameof(FlowInstanceState.Done) ? 5 : null,
            };

        static FlowStepRecord[] Fix(string state, long began, string visit = "recover")
            =>
            [
                Step(visit, state, group: true, started: At(10, 3), raisedBy: "triage", fixes: Issue("triage")),
                Step($"{visit}.mend", state, "orient", started: At(10, 3)) with { AttemptBegan = began },
            ];

        var think = Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1));
        var sent = Triage("triage", nameof(FlowInstanceState.Done), """{"course":"fix"}""");
        var joins = Triage("triage+2", nameof(FlowInstanceState.Done), """{"course":"join","joins":"triage"}""");

        // Reported, and no triage raised for it: its triage, 1, and two visits of the recovery, each its record and mend, 4.
        Assert.Equal(
            "left      at least 0 step instances, at most 5 step instances (the engine's bounds)",
            MostOf(definition, [think with { IssuesOwed = [Issue("the first hole")] }]));

        // Its triage at work: the two visits, 4.
        Assert.Equal(
            "left      at least 1 step instance, at most 5 step instances (the engine's bounds)",
            MostOf(definition, [think, Triage("triage", nameof(FlowInstanceState.Running))]));

        // Two at work: two visits for each, 8, and one triaged again, as the one it names ends without what it needs, 1.
        Assert.Equal(
            "left      at least 2 step instances, at most 11 step instances (the engine's bounds)",
            MostOf(definition, [think, Triage("triage", nameof(FlowInstanceState.Running)), Triage("triage+2", nameof(FlowInstanceState.Running))]));

        // Sent to fix, the first of its two visits at work: the second, 2; and once that visit ended done, nothing.
        Assert.Equal(
            "left      at least 2 step instances, at most 4 step instances (the engine's bounds)",
            MostOf(definition, [think, sent, .. Fix(nameof(FlowInstanceState.Running), began: 6)]));
        Assert.Equal(
            "left      at least 0 step instances, at most 0 step instances (nothing more can come)",
            MostOf(definition, [think, sent, .. Fix(nameof(FlowInstanceState.Done), began: 6)]));

        // One that joined it as its fix was at work or after: two visits of its own; one whose join the fix read, nothing.
        Assert.Equal(
            "left      at least 0 step instances, at most 4 step instances (the engine's bounds)",
            MostOf(definition, [think, sent, joins, .. Fix(nameof(FlowInstanceState.Done), began: 3)]));
        Assert.Equal(
            "left      at least 0 step instances, at most 0 step instances (nothing more can come)",
            MostOf(definition, [think, sent, joins, .. Fix(nameof(FlowInstanceState.Done), began: 6)]));

        // One that joined that one before the fix began, which itself joined the fix only once it had: neither was read by it, so
        // two visits of its own for each.
        Assert.Equal(
            "left      at least 0 step instances, at most 8 step instances (the engine's bounds)",
            MostOf(definition, [think, sent, joins with { EndedIn = 8 }, Triage("triage+3", nameof(FlowInstanceState.Done), """{"course":"join","joins":"triage+2"}"""), .. Fix(nameof(FlowInstanceState.Done), began: 6)]));

        // A repeat of one whose triage failed is triaged on its own, 1, and may be sent to fix, 4.
        Assert.Equal(
            "left      at least 0 step instances, at most 5 step instances (the engine's bounds)",
            MostOf(definition, [think, Triage("triage", nameof(FlowInstanceState.Failed)), Triage("triage+2", nameof(FlowInstanceState.Done), """{"course":"duplicate","duplicates":"triage"}""")]));

        // Two the run's end kept from being triaged: each owed its triage, 2, and the two visits each may be sent to, 8, and one
        // triaged again, 1.
        Assert.Equal(
            "left      at least 0 step instances, at most 11 step instances (the engine's bounds)",
            MostOf(definition, [think, .. new[] { "triage", "triage+2" }.Select(triage => Triage(triage, nameof(FlowInstanceState.NotRun)) with { NotRunCause = nameof(FlowNotRunCause.RunEnded) })]));

        // One sent to fix beside one at work, which may name it: two visits for each, 8, and that one triaged again, 1 - never
        // the one sent, which names none.
        Assert.Equal(
            "left      at least 1 step instance, at most 10 step instances (the engine's bounds)",
            MostOf(definition, [think, sent, Triage("triage+2", nameof(FlowInstanceState.Running))]));

        // One that joined one whose two visits of the recovery both failed, with nothing of them to decide: triaged on its
        // own, 1, and sent to fix, 4.
        Assert.Equal(
            "left      at least 0 step instances, at most 5 step instances (the engine's bounds)",
            MostOf(definition, [think, sent, joins, .. Fix(nameof(FlowInstanceState.Failed), began: 6), .. Fix(nameof(FlowInstanceState.Failed), began: 7, visit: "recover+2")]));

        // A repeat of one whose triage failed that was triaged again already, its triage at work: what that one may make, 4.
        Assert.Equal(
            "left      at least 1 step instance, at most 5 step instances (the engine's bounds)",
            MostOf(
                definition,
                [
                    think,
                    Triage("triage", nameof(FlowInstanceState.Failed)),
                    Triage("triage+2", nameof(FlowInstanceState.Done), """{"course":"duplicate","duplicates":"triage"}"""),
                    Triage("triage+3", nameof(FlowInstanceState.Running)) with { Issue = Issue("triage+2") },
                ]));

        // The same where the triage raised again holds the issue in other words: an issue is the one its key says
        // (FlowPreExistingReport.Key), its title at its place, so that triage is still the issue's last, and the repeat is
        // never counted as triaged again once more.
        Assert.Equal(
            "left      at least 1 step instance, at most 5 step instances (the engine's bounds)",
            MostOf(
                definition,
                [
                    think,
                    Triage("triage", nameof(FlowInstanceState.Failed)),
                    Triage("triage+2", nameof(FlowInstanceState.Done), """{"course":"duplicate","duplicates":"triage"}"""),
                    Triage("triage+3", nameof(FlowInstanceState.Running)) with { Issue = Issue("triage+2") with { Description = "what it is, said again", Evidence = "ran it" } },
                ]));

        // One reported that stops its reporter, no triage raised for it yet: the same step runs again, and may report more.
        Assert.Equal(
            "left      at least 0 step instances; no number holds what may still come: 'think' raises a triage for each pre-existing issue it reports",
            MostOf(definition, [think with { IssuesOwed = [Issue("the first hole", blocks: true)] }]));

        // One that stops its reporter: the step that reported it runs again, and may report more.
        Assert.Equal(
            "left      at least 1 step instance; no number holds what may still come: 'think' raises a triage for each pre-existing issue it reports",
            MostOf(definition, [think, Triage("triage", nameof(FlowInstanceState.Running), blocks: true)]));
    }

    /// <summary>
    /// Of two issues triaged by different steps either may name the other, so each of the two steps counts one triage more: two
    /// visits of the recovery for each, 8, and the two, beside the two at work. Red where a triage is counted to name what the
    /// same step triages alone (FlowComing.Issues).
    /// </summary>
    [Fact]
    public void TwoIssuesTriagedByDifferentSteps_MayEachNameTheOther()
    {
        static FlowStepRecord Triage(string step, string reporter) => Step(step, nameof(FlowInstanceState.Running), "reason", started: At(10, 2), raisedBy: reporter) with
        {
            Issue = new FlowPreExistingReport(step, "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false),
        };

        Assert.Equal(
            "left      at least 2 step instances, at most 12 step instances (the engine's bounds)",
            MostOf(
                Definition("""
                    name: flow
                    recover:
                      maxVisits: 2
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
                      - name: look
                        type: reason
                        prompt: look.md
                        outputs: work.json
                        onPreExisting: settle
                      - name: triage
                        type: reason
                        prompt: triage.md
                        outputs: pre-existing.json
                        raised: preExisting
                        onAddress: recover
                      - name: settle
                        type: reason
                        prompt: triage.md
                        outputs: pre-existing.json
                        raised: preExisting
                        onAddress: recover
                    """),
                [
                    Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                    Step("look", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                    Triage("triage", "think"),
                    Triage("settle", "look"),
                ]));
    }

    /// <summary>
    /// What the issues a run took may still make is counted in work linear in them: of 10, 1,000 and 100,000 triages, the
    /// first at work and each after it ended as of one root cause with the one before it, what each leads to is found in one
    /// look at the one it names, two visits of the recovery counted for each, and a triage of its own again for any two. Red
    /// where what an issue names is followed from one to the next for each (FlowComing.Issues).
    /// </summary>
    [Fact]
    public void WhatTheIssuesARunTookMayStillMake_IsCounted_InWorkLinearInThem()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Definition("""
                    name: flow
                    recover:
                      maxVisits: 2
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
                        prompt: triage.md
                        outputs: pre-existing.json
                        raised: preExisting
                        onAddress: recover
                    """);

                // Each visit's number of one width, so no id grows longer as the sizes do.
                static string Visit(int at) => $"triage+{1_000_000 + at}";

                var flow = File(
                    nameof(FlowRunStatus.Running),
                    [
                        Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                        .. Enumerable.Range(1, size).Select(at => Step(Visit(at), at == 1 ? nameof(FlowInstanceState.Running) : nameof(FlowInstanceState.Done), "reason", started: At(10, 2), visit: 1_000_000 + at, raisedBy: "think") with
                        {
                            Issue = new FlowPreExistingReport($"hole {at}", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false),
                            Output = at == 1 ? null : new JsonObject { ["course"] = "join", ["joins"] = Visit(at - 1) },
                        }),
                    ]);
                var left = flow.Steps.Where(step => step.State == nameof(FlowInstanceState.Running)).ToList();

                return () => Assert.Equal((4L * size) + ((long)size * (size - 1) / 2), Coming(definition, flow, left).Count);
            },
            "what the issues a run took may still make");

    /// <summary>
    /// A member of a scope still open whose newest visit is owed another counts it, by what its own record says: a group
    /// whose failure was answered to be tried again, a visit a redirect left, one whose failure ended the session before - with
    /// the step that failure kept from running - and one that session's end kept from starting. A failure its group took, one
    /// an answer let stand and one a handler took, and what each kept from running, make nothing more.
    /// </summary>
    /// <param name="owes">What the records say.</param>
    /// <param name="most">How many instances may be left, the stage's own record among them.</param>
    [Theory]
    [InlineData("answered to be tried again", 4)]
    [InlineData("left by a redirect", 4)]
    [InlineData("ended the session before", 4)]
    [InlineData("kept from starting", 2)]
    [InlineData("taken by its group", 1)]
    [InlineData("ended the session before by an answer", 1)]
    [InlineData("ended the session before, a handler having taken it", 1)]
    public void AMemberOwedAnotherVisit_IsCountedByWhatItsRecordSays(string owes, int most)
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: build
                    steps:
                      - name: compile
                        type: orient
                  - name: verify
                    type: orient
                    dependsOn: [build]
            """);
        FlowStepRecord Build(bool failed)
            => Step("stage.build", failed ? nameof(FlowInstanceState.Failed) : nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 1));
        FlowStepRecord Compile(bool failed)
            => Step("stage.build.compile", failed ? nameof(FlowInstanceState.Failed) : nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1), failure: failed ? FlowStepRecord.NameOf(FlowFailure.TakenByGroup) : null);
        FlowStepRecord NeverRan(FlowNotRunCause cause) => Step("stage.verify", nameof(FlowInstanceState.NotRun), "orient") with { NotRunCause = cause.ToString() };

        // build is two instances, its own record and compile, and verify one.
        FlowStepRecord[] members = owes switch
        {
            "answered to be tried again" => [Build(failed: true) with { Retried = true }, Compile(failed: true)],
            "left by a redirect" =>
            [
                Build(failed: false) with { LeftBy = "fix" },
                Compile(failed: false),
                Step("stage.verify", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), handledBy: "fix") with { LeftBy = "fix" },
            ],
            "ended the session before" => [Build(failed: true) with { Failure = FlowStepRecord.NameOf(FlowFailure.EndedRun) }, Compile(failed: true), NeverRan(FlowNotRunCause.DependencyFailed)],
            "ended the session before by an answer" =>
                [Build(failed: true) with { Failure = FlowStepRecord.NameOf(FlowFailure.EndedRun), EndedByQuestion = "failure" }, Compile(failed: true), NeverRan(FlowNotRunCause.DependencyFailed)],
            "ended the session before, a handler having taken it" =>
                [Build(failed: true) with { Failure = FlowStepRecord.NameOf(FlowFailure.EndedRun), HandledBy = "fix" }, Compile(failed: true), NeverRan(FlowNotRunCause.DependencyFailed)],
            "kept from starting" => [Build(failed: false), Compile(failed: false), NeverRan(FlowNotRunCause.RunEnded)],
            _ => [Build(failed: true) with { Failure = FlowStepRecord.NameOf(FlowFailure.TakenByGroup) }, Compile(failed: true), NeverRan(FlowNotRunCause.GroupFailed)],
        };

        Assert.Equal(
            most == 1
                ? "left      at least 1 step instance, at most 1 step instance (nothing more can come)"
                : $"left      at least 1 step instance, at most {most} step instances (the engine's bounds)",
            MostOf(definition, [Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)), .. members]));
    }

    /// <summary>
    /// What a redirect under way sends the run back over is counted once, however far it has come: while its handler is at
    /// work; once the handler ended and the ending it was raised for is not settled yet; and once the redirect is decided and
    /// each step it resets is said, its next visit not drawn. Past the handler's bound no other turn of it is counted.
    /// </summary>
    [Fact]
    public void ARedirectUnderWay_CountsWhatItSendsTheRunBackOver_HoweverFarItHasCome()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: test
                type: orient
                dependsOn: [build]
              - name: fix
                type: orient
                on: {step: test, outcome: failure}
                then: build
                maxVisits: 1
            """);

        IReadOnlyList<FlowStepRecord> Records(string raise, string fix)
            =>
            [
                Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("test", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), handledBy: "fix", handlers: [new FlowHandlerState("fix", raise)]),
                Step("fix", fix, "orient", started: At(10, 2), raisedBy: "test"),
            ];

        Assert.Equal("left      at least 1 step instance, at most 3 step instances (the engine's bounds)", MostOf(definition, Records("raised", nameof(FlowInstanceState.Running))));
        Assert.Equal("left      at least 0 step instances, at most 2 step instances (the engine's bounds)", MostOf(definition, Records("raised", nameof(FlowInstanceState.Done))));
        Assert.Equal(
            "left      at least 0 step instances, at most 2 step instances (the engine's bounds)",
            MostOf(definition, Records("done", nameof(FlowInstanceState.Done)), redirects: [new FlowRedirectRecord("fix", "build", ["build", "test"])]));
    }

    /// <summary>
    /// What is left of a run that owes a redirect is the same whichever visit of a step the redirect names: the one that stood as it
    /// was decided, or the one another redirect made since. Red where the visit named is taken for the one sent back.
    /// </summary>
    [Fact]
    public void ARedirectOwed_SaysTheSameOfWhatIsLeft_WhicheverVisitOfAStepItNames()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: test
                type: orient
                dependsOn: [build]
              - name: fix
                type: orient
                on: {step: test, outcome: failure}
                then: build
                maxVisits: 2
            """);

        IReadOnlyList<FlowStepRecord> records =
        [
            Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
            Step("test", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), handledBy: "fix", handlers: [new FlowHandlerState("fix", "done")]),
            Step("fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3), raisedBy: "test"),
            Step("build+2", nameof(FlowInstanceState.Done), "orient", started: At(10, 3), finished: At(10, 4)),
            Step("test+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 4), finished: At(10, 5), handledBy: "fix", handlers: [new FlowHandlerState("fix", "done")]),
            Step("fix+2", nameof(FlowInstanceState.Done), "orient", started: At(10, 5), finished: At(10, 6), raisedBy: "test+2"),
        ];

        var none = MostOf(definition, records);
        var first = MostOf(definition, records, redirects: [new FlowRedirectRecord("fix+2", "build", ["build", "test"])]);

        Assert.NotEqual(none, first);
        Assert.Equal(first, MostOf(definition, records, redirects: [new FlowRedirectRecord("fix+2", "build", ["build+2", "test+2"])]));
    }

    /// <summary>
    /// A step of the always phase counts where it has not run yet: in a group whose visit ended, after which it runs; and at
    /// the top level, where it ended in a session before, once more, for each session runs it. A visit of the recovery taken
    /// for its failure does not have it run again.
    /// </summary>
    [Fact]
    public void AStepOfTheAlwaysPhase_IsCountedAfterItsGroupEnded_AndOnceMoreForTheSessionThatGoesOn()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: work
                    type: orient
                  - name: clean
                    type: orient
                    always: true
              - name: report
                type: orient
                always: true
            """);

        // clean, after the stage that ended, and report.
        Assert.Equal(
            "left      at least 0 step instances, at most 2 step instances (the engine's bounds)",
            MostOf(
                definition,
                [
                    Step("stage", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 1)),
                    Step("stage.work", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                ]));

        // report once more; clean ended with its group.
        Assert.Equal(
            "left      at least 0 step instances, at most 1 step instance (the engine's bounds)",
            MostOf(
                definition,
                [
                    Step("stage", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 1)),
                    Step("stage.work", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("stage.clean", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2)),
                    Step("report", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3)),
                ]));

        // One whose failure the recovery takes: itself, and the recovery's visit with its mend - which nothing sends it back for.
        Assert.Equal(
            "left      at least 0 step instances, at most 3 step instances (the engine's bounds)",
            MostOf(
                Definition("""
                    name: flow
                    recover:
                      maxVisits: 1
                      onSuccess: failed-step
                      onFailure: pause
                      steps:
                        - name: mend
                          type: orient
                    steps:
                      - name: report
                        type: orient
                        always: true
                        onFailure: recover
                    """),
                []));
    }

    /// <summary>One question of the run's, answered, as <c>questions.jsonl</c> holds it.</summary>
    /// <param name="kind">The bound it was asked at.</param>
    /// <param name="about">The instance it is about.</param>
    /// <param name="answer">What it was answered.</param>
    /// <param name="handler">The handler whose visits it is about, where it is about one's.</param>
    /// <param name="by">Who answered.</param>
    private static FlowQuestionsFile Answered(string kind, string about, string answer, string? handler = null, string by = "person")
        => new(
            1,
            "r1",
            AsOf,
            [
                new FlowQuestionEntry(
                    "q1",
                    "answered",
                    kind,
                    At(10, 4),
                    [],
                    [new FlowQuestionOption("more", "one more"), new FlowQuestionOption("fix", "one more, told how"), new FlowQuestionOption("accept", "what is left is accepted")],
                    [new FlowAnswerRecord(answer, At(10, 5), By: new FlowAnswerBy(by))],
                    RaisedBy: new FlowQuestionRaisedBy("engine", about),
                    Handler: handler),
            ]);

    /// <summary>
    /// An answer the workflow gives beforehand grants past a bound with no person asked, so what it will still give is counted
    /// in the most and said, with what writes it: its times at each bound - a loop's, a handler's, one whose loop goes round
    /// outside its group, a recovery's for a failure and for an issue - less those given there already, and none where no
    /// question is asked, a handler of failures alone where a recovery reaches them. A person's answer spends none of it. Red
    /// where the count asks no answer given beforehand (FlowComing.Beforehand), or takes none given off; or where the turns of a
    /// handler whose loop goes round outside its group, or the visits of the recovery an issue is sent to, are counted without
    /// it, or without taking off the one given there already.
    /// </summary>
    /// <param name="steps">The flow's steps, with what else it declares before them.</param>
    /// <param name="given">How many were given already: 1 by the workflow's answer, 0 none, -1 by a person.</param>
    /// <param name="said">What is left, past its first word.</param>
    [Theory]
    [InlineData("rounds", 0, "at least 1 step instance, at most 13 step instances (the engine's bounds); loopBound is answered more by step 'rounds', at most 5 times more at a bound, counted")]
    [InlineData("rounds", 1, "at least 1 step instance, at most 13 step instances (the engine's bounds); loopBound is answered more by step 'rounds', at most 4 times more at a bound, counted")]
    [InlineData("rounds", -1, "at least 1 step instance, at most 15 step instances (the engine's bounds); loopBound is answered more by step 'rounds', at most 5 times more at a bound, counted")]
    [InlineData("handler", 0, "at least 1 step instance, at most 13 step instances (the engine's bounds); visitBound is answered more by the orchestrator's answers, at most 5 times more at a bound, counted")]
    [InlineData("recovered handler", 0, "at least 1 step instance, at most 6 step instances (the engine's bounds)")]
    [InlineData("failure", 0, "at least 1 step instance, at most 20 step instances (the engine's bounds); recoveryBound is answered more by group 'stage', at most 5 times more at a bound, counted")]
    [InlineData("outside", 0, "at least 2 step instances, at most 18 step instances (the engine's bounds); 1 handler an ending owes a raise: stage.fix; visitBound is answered more by the orchestrator's answers, at most twice more at a bound, counted")]
    [InlineData("outside", 1, "at least 2 step instances, at most 18 step instances (the engine's bounds); 1 handler an ending owes a raise: stage.fix; visitBound is answered more by the orchestrator's answers, at most once more at a bound, counted")]
    [InlineData("issue", 0, "at least 0 step instances, at most 6 step instances (the engine's bounds); recoveryBound is answered more by the orchestrator's answers, at most twice more at a bound, counted")]
    [InlineData("issue", 1, "at least 0 step instances, at most 6 step instances (the engine's bounds); recoveryBound is answered more by the orchestrator's answers, at most once more at a bound, counted")]
    public void WhatAnAnswerGivenBeforehandStillGrants_IsCountedAndSaid(string steps, int given, string said)
    {
        const string Running = nameof(FlowInstanceState.Running);
        const string Recovery = "recover:\n  maxVisits: 1\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n";
        const string Handled = "answers:\n  visitBound: {answer: more, times: 5, then: fail}\nsteps:\n  - name: build\n    type: orient\n"
            + "  - name: fix\n    type: orient\n    on: {step: build, outcome: failure}\n    then: build\n    maxVisits: 1\n";
        var (definition, records) = steps switch
        {
            // The loop, left; its one iteration and the five given it, the record and work of each: 12 - and 14 past one a person gave.
            "rounds" => (
                "steps:\n  - name: rounds\n    repeat: {until: 'work.done ?? false', maxIterations: 1}\n    answers:\n      loopBound: {answer: more, times: 5, then: accept}\n"
                    + "    steps:\n      - name: work\n        type: orient\n",
                new[] { Step("rounds", Running, group: true, started: At(10, 0)) }),

            // build, left; fix's one visit and the five given it, each with build again: 12.
            "handler" => (Handled, new[] { Step("build", Running, "orient", started: At(10, 0)) }),

            // No question is asked about fix: the recovery takes the failure past its bound. fix and build again, 2; the recovery's record, mend and build again, 3.
            "recovered handler" => (Recovery + Handled.Replace("  - name: fix", "    onFailure: recover\n  - name: fix", StringComparison.Ordinal), new[] { Step("build", Running, "orient", started: At(10, 0)) }),

            // The stage and fix, left; what fix sends the run back over, prepare and the stage whole - its record, test and fix -
            // 4; and a turn more for the one its bound allows past it and each of the two given beforehand, 4 each: 12.
            "outside" => (
                "answers:\n  visitBound: {answer: more, times: 2, then: fail}\nsteps:\n  - name: prepare\n    type: orient\n"
                    + "  - name: stage\n    dependsOn: [prepare]\n    steps:\n      - name: test\n        type: orient\n"
                    + "      - name: fix\n        type: orient\n        on: {step: test, outcome: failure}\n        then: prepare\n        maxVisits: 2\n",
                new[]
                {
                    Step("prepare", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("stage", Running, group: true, started: At(10, 1)),
                    Step("stage.test", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), handlers: [new FlowHandlerState("fix", "owed")]),
                }),

            // An issue its triage sent to fix, no visit made yet: the one visit the recovery's bound allows and the two given
            // beforehand, its record and mend each: 6.
            "issue" => (
                Recovery + "answers:\n  recoveryBound: {answer: more, times: 2, then: fail}\nsteps:\n  - name: think\n    type: reason\n    prompt: work.md\n"
                    + "    outputs: work.json\n    onPreExisting: triage\n  - name: triage\n    type: reason\n    prompt: triage.md\n"
                    + "    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n",
                new[]
                {
                    Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                    Step("triage", nameof(FlowInstanceState.Done), "reason", started: At(10, 1), finished: At(10, 2), raisedBy: "think") with
                    {
                        Issue = new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false),
                        Output = new JsonObject { ["course"] = "fix" },
                    },
                }),

            // The stage, left; build, 1; six visits of the recovery, its record, mend and build again each: 18.
            _ => (
                Recovery + "steps:\n  - name: stage\n    answers:\n      recoveryBound: {answer: more, times: 5, then: fail}\n    steps:\n      - name: build\n        type: orient\n        onFailure: recover\n",
                new[] { Step("stage", Running, group: true, started: At(10, 0)) }),
        };

        // The question one given already answered: a loop's, at its bound; the handler's whose ending asked, with the
        // handler; the triage's whose issue the recovery is sent to. One the workflow gave moves from what it will still give
        // to what was given, so the most stays.
        var (kind, about, handler) = steps switch
        {
            "outside" => ("visitBound", "stage.test", (string?)"fix"),
            "issue" => ("recoveryBound", "triage", null),
            _ => ("loopBound", "rounds", null),
        };

        if (kind == "recoveryBound" && given > 0)
        {
            // The visit that answer gave is still to be made: the triage's record names the question yet.
            records[^1] = records[^1] with { Question = "q1" };
        }

        Assert.Equal(
            $"left      {said}",
            LeftWith(Definition($"name: flow\n{definition}"), records, given == 0 ? null : Answered(kind, about, "more", handler, by: given > 0 ? "configuration" : "person")));
    }

    /// <summary>
    /// What an answer given beforehand still grants is said as counted, never as a reading that only asks whether a handler can
    /// end again finds it: a handler on another step, not yet recorded, makes the status ask whether the handler fix sent the
    /// run back can end again, and the sentence still says the one time left of the two given, one given already. The answer
    /// is fix's own: one the orchestrator gives every handler would grant the other handler its whole times too, which the
    /// most counts and the sentence says. Red where that asking says the answer's whole times over the number counted
    /// (FlowComing.PassedIn, FlowComing.LeftBeforehand).
    /// </summary>
    [Fact]
    public void WhatAnAnswerGivenBeforehandStillGrants_IsSaidAsCounted_WhereAHandlerIsOnlyAskedWhetherItCanEndAgain()
    {
        var left = LeftWith(
            Definition("""
                name: flow
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure}
                    then: build
                    maxVisits: 1
                    answers:
                      visitBound: {answer: more, times: 2, then: fail}
                  - name: ship
                    type: orient
                    dependsOn: [build]
                  - name: tell
                    type: orient
                    on: {step: ship, outcome: end}
                """),
            [
                Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), handlers: [new FlowHandlerState("fix", "done")]),
                Step("fix", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), raisedBy: "build"),
                Step("build+2", nameof(FlowInstanceState.Running), "orient", started: At(10, 2), visit: 2),
            ],
            Answered("visitBound", "build", "more", "fix", by: "configuration"));

        // The most is the count's; this row holds the words of what the answer still grants, which a reading that only asks
        // must never raise.
        Assert.EndsWith("; visitBound is answered more by step 'fix', at most once more at a bound, counted", left, StringComparison.Ordinal);
    }

    /// <summary>What is left of a run with <paramref name="steps"/>, <paramref name="questions"/> and <paramref name="updates"/> for its records, as its facts say it.</summary>
    private static string LeftWith(WorkflowDefinition definition, IReadOnlyList<FlowStepRecord> steps, FlowQuestionsFile? questions = null, FlowUpdatesFile? updates = null)
        => FlowStatus.Facts(File(nameof(FlowRunStatus.Running), steps).PlacedIn(definition), questions, updates, Engine, AsOf)
            .First(fact => fact.StartsWith("left", StringComparison.Ordinal));

    /// <summary>
    /// The check drawn again before its round opens, for what an update owes the round is not what it was handed, is counted as
    /// a step sent back is: its visit, what depends on it, and all its new ending can raise - here a handler on its ending, one
    /// visit left of its bound. Red where the check drawn again is counted as a redirect's resets alone, none of its endings
    /// (FlowComing.SentBackByUpdates).
    /// </summary>
    [Fact]
    public void ACheckAPlanUpdateDrawsAgain_CountsWhatItsNewEndingRaises()
        => Assert.Equal(
            // The check again and the group that opens from it, 2; the visit of its handler its bound still allows, 1; and the
            // work item the update owes the round, its record and its step, 2.
            (5L, "the items of 'items' are not drawn yet"),
            ComingOf(
                CheckHandled(),
                [
                    Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1), handlers: [new FlowHandlerState("seen", "raised")]),
                    Step("seen", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), raisedBy: "check"),
                ],
                Planned() with
                {
                    Pieces = [new FlowUpdatePiece(FlowUpdatePieceKinds.Added, Item: new JsonObject { ["name"] = "the parser" }, Changed: "the parser is built too", OwedTo: "the round 'items' when it opens")],
                }));

    /// <summary>A flow a person amends, the check that opens its rounds of work items raising a handler as it ends, twice at most.</summary>
    private static WorkflowDefinition CheckHandled() => Definition("""
        name: flow
        steps:
          - name: plan
            type: orient
          - name: check
            type: validate-plan
            items: 'plan.items'
            dependsOn: [plan]
          - name: items
            forEach: check.items
            dependsOn: [check]
            steps:
              - name: build
                type: orient
          - name: seen
            type: orient
            on: {step: check, outcome: end}
            maxVisits: 2
          - name: planupdate
            type: orient
        """) with
    {
        Amend = AmendOf("items.build"),
    };

    /// <summary>
    /// The round a plan update adds to a work-item group with no repeat around it is counted as what it draws again, sent
    /// back: the check that opens it, with what depends on it and all its new ending raises; where a group around it is
    /// recorded ended, that group's visit, which the engine puts in progress again and which ends anew, with all its new
    /// ending raises; and where that is an item of a loop still open, one item of the loop. Red where the round is counted as
    /// a redirect's resets alone, none of the endings (FlowComing.RoundDrawnAgain).
    /// </summary>
    [Fact]
    public void ARoundAPlanUpdateAddsWithNoLoopAroundIt_CountsWhatItsNewEndingsRaise()
    {
        var staged = Definition("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: stage
                dependsOn: [plan]
                steps:
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                  - name: items
                    forEach: check.items
                    dependsOn: [check]
                    steps:
                      - name: build
                        type: orient
              - name: told
                type: orient
                on: {step: stage, outcome: end}
                maxVisits: 2
              - name: planupdate
                type: orient
            """) with
        {
            Amend = AmendOf("stage.items.build"),
        };
        var areas = Definition("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: areas
                forEach: plan.areas
                dependsOn: [plan]
                steps:
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                  - name: items
                    forEach: check.items
                    dependsOn: [check]
                    steps:
                      - name: build
                        type: orient
              - name: planupdate
                type: orient
            """) with
        {
            Amend = AmendOf("areas.items.build"),
        };

        // The check again, the group that depends on it, and the visit of its handler its bound still allows: 3.
        Assert.Equal(
            (3L, "the items of 'items' are not drawn yet"),
            ComingOf(
                CheckHandled(),
                [
                    Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1), handlers: [new FlowHandlerState("seen", "raised")]),
                    Step("seen", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2), raisedBy: "check"),
                    Step("items", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
                ],
                Planned() with { AddedIteration = "items+2" }));

        // The stage around it ended and ends anew: its visit whole - its record, the check and the group - and the visit of
        // its handler its bound still allows: 4.
        Assert.Equal(
            (4L, "the items of 'stage.items' are not drawn yet"),
            ComingOf(
                staged,
                [
                    Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("stage", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2), handlers: [new FlowHandlerState("told", "raised")]),
                    Step("stage.check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)),
                    Step("stage.items", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
                    Step("told", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3), raisedBy: "stage"),
                ],
                Planned() with { AddedIteration = "stage.items+2" }));

        // The item around it ended inside the loop still at work: one item more, its record, the check and the group: 3.
        Assert.Equal(
            (3L, "the items of 'areas.items' are not drawn yet"),
            ComingOf(
                areas,
                [
                    Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("areas", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("areas[0]", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
                    Step("areas[0].check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)),
                    Step("areas[0].items", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
                ],
                Planned() with { AddedIteration = "areas[0].items+2" }));
    }

    /// <summary>
    /// A raise an ending owes a handler whose loop makes its group anew is one of the turns of that loop: with a bound of two,
    /// its visit is left, and what that sends the run back over and one turn more may come. Red where the turns are counted
    /// past the visits recorded alone (FlowComing.Records.Turns).
    /// </summary>
    [Fact]
    public void ARaiseOwedToAHandlerWhoseLoopGoesRoundOutside_IsOneOfItsTurns()
        => Assert.Equal(
            // The stage and fix, left; what fix sends the run back over, prepare and the stage whole - its record, test and fix -
            // 4; and the one turn more, 4.
            "left      at least 2 step instances, at most 10 step instances (the engine's bounds); 1 handler an ending owes a raise: stage.fix",
            MostOf(
                Definition("""
                    name: flow
                    steps:
                      - name: prepare
                        type: orient
                      - name: stage
                        dependsOn: [prepare]
                        steps:
                          - name: test
                            type: orient
                          - name: fix
                            type: orient
                            on: {step: test, outcome: failure}
                            then: prepare
                            maxVisits: 2
                    """),
                [
                    Step("prepare", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("stage.test", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), handlers: [new FlowHandlerState("fix", "owed")]),
                ]));

    /// <summary>
    /// A visit granted to a handler whose <c>then</c> sends the run back over the group it is in is granted in the scope its
    /// loop goes round in, as the engine counts the visits there: with its three visits made, one in each visit of the group,
    /// and the question its source's fourth failure asked answered with one more, one turn is left - the handler in the group's
    /// visit under way, the step it goes back to and the group whole. Red where a grant stands in the
    /// scope it was asked in alone (FlowComing.Records.Turns).
    /// </summary>
    [Fact]
    public void AVisitGrantedToAHandlerWhoseLoopGoesRoundOutside_IsCountedWhereItsLoopGoesRound()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: prepare
                type: orient
              - name: stage
                dependsOn: [prepare]
                steps:
                  - name: test
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: test, outcome: failure}
                    then: prepare
            """);
        var steps = new List<FlowStepRecord>();

        for (var visit = 1; visit <= 4; visit++)
        {
            var (prepare, stage) = visit == 1 ? ("prepare", "stage") : ($"prepare+{visit}", $"stage+{visit}");

            steps.Add(Step(prepare, nameof(FlowInstanceState.Done), "orient", started: At(10, visit), finished: At(10, visit), visit: visit));
            steps.Add(Step(stage, visit == 4 ? nameof(FlowInstanceState.Running) : nameof(FlowInstanceState.Skipped), group: true, started: At(10, visit), visit: visit));
            steps.Add(Step($"{stage}.test", nameof(FlowInstanceState.Failed), "orient", started: At(10, visit), finished: At(10, visit), handledBy: visit == 4 ? null : "fix"));

            if (visit < 4)
            {
                steps.Add(Step($"{stage}.fix", nameof(FlowInstanceState.Done), "orient", started: At(10, visit), finished: At(10, visit), raisedBy: $"{stage}.test"));
            }
        }

        steps[^1] = steps[^1] with { Question = "q1" };

        // The stage under way, 1, and fix in it, 1; the turn granted, prepare 1 and the stage whole, its record, test and fix, 3.
        Assert.Equal(
            "left      at least 1 step instance, at most 6 step instances (the engine's bounds)",
            LeftWith(definition, steps, Answered("visitBound", "stage+4.test", "more", handler: "fix")));
    }

    /// <summary>
    /// A visit of the recovery granted past its bound, by either answer that grants one, is counted for what it was granted: a
    /// failure - its record and its step, and the step it puts right again - or an issue its triage sent to fix.
    /// </summary>
    /// <param name="answer">The answer the bound's question was given.</param>
    [Theory]
    [InlineData("more")]
    [InlineData("fix")]
    public void AVisitOfTheRecoveryGrantedPastItsBound_IsCounted(string answer)
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);

        Assert.Equal(
            "left      at least 0 step instances, at most 3 step instances (the engine's bounds)",
            LeftWith(
                definition,
                [
                    Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)) with { LeftBy = "recover" },
                    Step("recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2), raisedBy: "build") with { Reruns = ["build"] },
                    Step("recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2)),
                    Step("build+2", nameof(FlowInstanceState.Failed), "orient", started: At(10, 2), finished: At(10, 3), visit: 2) with { Question = "q1" },
                ],
                Answered("recoveryBound", "build+2", answer)));

        var triaging = Definition("""
            name: flow
            recover:
              maxVisits: 1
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);

        Assert.Equal(
            "left      at least 0 step instances, at most 2 step instances (the engine's bounds)",
            LeftWith(
                triaging,
                [
                    Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                    Step("triage", nameof(FlowInstanceState.Done), "reason", started: At(10, 1), finished: At(10, 2), raisedBy: "think") with
                    {
                        Issue = new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false),
                        Output = new JsonObject { ["course"] = "fix" },
                        Question = "q1",
                    },
                    Step("recover", nameof(FlowInstanceState.Failed), group: true, started: At(10, 2), finished: At(10, 3), raisedBy: "triage", fixes: new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false)),
                    Step("recover.mend", nameof(FlowInstanceState.Failed), "orient", started: At(10, 2), finished: At(10, 3)),
                ],
                Answered("recoveryBound", "triage", answer)));
    }

    /// <summary>
    /// A visit of the recovery an answer gave is one, whatever the answer was changed to before it was made, and is still to
    /// come only until it is: past it nothing is left of the bound. Red where the answer a change replaced is counted beside
    /// the one that stands (FlowComing.RecoveriesLeft, FlowGrants.Grants).
    /// </summary>
    /// <param name="waits">Whether the visit waits still, the triage's record naming the question; else it was made, and failed, its failure asked about.</param>
    /// <param name="most">How many instances may come: the visit's record and its step, or none.</param>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void AVisitOfTheRecoveryAnAnswerGave_IsCountedUntilItIsMade(bool waits, int most)
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var answered = Answered("recoveryBound", "triage", "more");
        var first = answered.Questions[0];
        var changed = first with
        {
            Answers = [first.Answers[0] with { ReplacedAt = At(10, 6) }, first.Answers[0] with { Answer = "fix", Text = "read the file whole", Update = "u1" }],
        };

        var left = LeftWith(
            definition,
            [
                Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                Step("triage", nameof(FlowInstanceState.Done), "reason", started: At(10, 1), finished: At(10, 2), raisedBy: "think") with
                {
                    Issue = new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false),
                    Output = new JsonObject { ["course"] = "fix" },
                    Question = waits ? "q1" : null,
                },
                Step("recover", nameof(FlowInstanceState.Failed), group: true, started: At(10, 2), finished: At(10, 3), raisedBy: "triage", fixes: new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false)),
                Step("recover.mend", nameof(FlowInstanceState.Failed), "orient", started: At(10, 2), finished: At(10, 3)),
                .. waits
                    ? Array.Empty<FlowStepRecord>()
                    :
                    [
                        Step("recover+2", nameof(FlowInstanceState.Failed), group: true, started: At(10, 6), finished: At(10, 7), raisedBy: "triage", visit: 2, fixes: new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false)) with { Question = "q2" },
                        Step("recover+2.mend", nameof(FlowInstanceState.Failed), "orient", started: At(10, 6), finished: At(10, 7)),
                    ],
            ],
            answered with { Questions = [changed] });

        Assert.Equal(
            $"left      at least 0 step instances, at most {most} step instances ({(most == 0 ? "nothing more can come" : "the engine's bounds")})",
            left);
    }

    /// <summary>
    /// The visit a <c>fix</c> of a failed visit of the recovery gives is still to come until it is made, past the bound where that
    /// is met, and is one of those the bound leaves where it leaves any. An answer changed to another gives none. Red where that
    /// visit is counted by the bound alone (FlowGrants.FailuresFixed).
    /// </summary>
    /// <param name="maxVisits">The recovery's bound.</param>
    /// <param name="stands">The answer that stands.</param>
    /// <param name="most">How many instances may come: each visit's record and its step.</param>
    [Theory]
    [InlineData(1, "fix", 2)]
    [InlineData(2, "fix", 2)]
    [InlineData(3, "fix", 4)]
    [InlineData(1, "retry", 0)]
    public void TheVisitAFixOfAFailedVisitOwes_IsCountedUntilItIsMade(int maxVisits, string stands, int most)
    {
        var definition = Definition($$"""
            name: flow
            recover:
              maxVisits: {{maxVisits}}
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var hole = new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false);

        var left = LeftWith(
            definition,
            [
                Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)),
                Step("triage", nameof(FlowInstanceState.Done), "reason", started: At(10, 1), finished: At(10, 2), raisedBy: "think") with { Issue = hole, Output = new JsonObject { ["course"] = "fix" } },
                Step("recover", nameof(FlowInstanceState.Failed), group: true, started: At(10, 2), finished: At(10, 3), raisedBy: "triage", fixes: hole) with
                {
                    Retried = true,
                    Answers = [new FlowAnswerGiven("q1", "fix", "read the file whole", "failure", 1)],
                },
                Step("recover.mend", nameof(FlowInstanceState.Failed), "orient", started: At(10, 2), finished: At(10, 3)),
            ],
            Answered("failure", "recover", stands));

        // The bound's own visit where no fix gives it: its retry is asked about at the bound, and gives none past it.
        Assert.Equal($"left      at least 0 step instances, at most {most} step instances (the engine's bounds)", left.Replace("nothing more can come", "the engine's bounds", StringComparison.Ordinal));
    }

    /// <summary>
    /// A handler an ending can pass by before another raises it counts the record that leaves beside its visits, in a group not
    /// begun as at the top level: where another handler sends the run back over its source, or the recovery puts right a
    /// failure it does not answer - never where each ending of its source raises it, nor where it answers each failure the
    /// recovery would put right (FlowComing.PassedBeside).
    /// </summary>
    /// <param name="on">What raises the handler.</param>
    /// <param name="recovers">Whether its source's failure goes to the recovery; else another handler sends the run back to it.</param>
    /// <param name="most">How many instances may come, the group's own record among them.</param>
    [Theory]
    [InlineData("{step: build, outcome: failure}", false, 8)]
    [InlineData("{step: build, outcome: end}", false, 7)]
    [InlineData("{step: build, outcome: failure, codes: [3]}", true, 7)]
    [InlineData("{step: build, outcome: failure}", true, 6)]
    public void AHandlerPassedByBeforeItIsRaised_IsCountedInAGroupNotBegun(string on, bool recovers, int most)
    {
        // The stage, build, late to its one visit; and test with fix's turn - fix, build and test again - or the recovery's
        // visit, its record and mend, with build again.
        var definition = Definition(
            "name: flow\nrecover:\n  maxVisits: 1\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n"
            + "steps:\n  - name: stage\n    steps:\n"
            + $"      - name: build\n        type: orient\n{(recovers ? "        onFailure: recover\n" : string.Empty)}"
            + $"      - name: late\n        type: orient\n        on: {on}\n        maxVisits: 1\n"
            + (recovers
                ? string.Empty
                : "      - name: test\n        type: orient\n        dependsOn: [build]\n"
                    + "      - name: fix\n        type: orient\n        on: {step: test, outcome: failure}\n        then: build\n        maxVisits: 1\n"));

        Assert.Equal($"left      at least 0 step instances, at most {most} step instances (the engine's bounds)", MostOf(definition, []));
    }

    /// <summary>
    /// What can pass a handler by before another ending raises it is read of every handler that sends the run back over its
    /// source, one inside a group beside it as one beside it; of a <c>when</c> of the handler's or of its source's, which may
    /// leave an ending that raises none; and never of the <c>when</c> of a source that is a handler which only its own loop
    /// raises again: one it keeps from running sends nothing back, so no ending comes after it (FlowComing.PassedBy).
    /// </summary>
    /// <param name="steps">The flow's steps.</param>
    /// <param name="most">How many instances may come.</param>
    /// <param name="granted">What the line says after the bounds of what an answer given beforehand still grants; none where none is given.</param>
    [Theory]

    // prepare and late, 2, and late passed by, 1; the stage, its test and fix, 3; fix's turn, prepare and the stage whole, 4.
    [InlineData(
        """
          - name: prepare
            type: orient
          - name: late
            type: orient
            on: {step: prepare, outcome: failure}
            maxVisits: 1
          - name: stage
            dependsOn: [prepare]
            steps:
              - name: test
                type: orient
              - name: fix
                type: orient
                on: {step: test, outcome: failure}
                then: prepare
                maxVisits: 1
        """,
        10)]

    // build; fix and build again, 2; note, and note passed by where its when read false before, 2.
    [InlineData(
        """
          - name: build
            type: orient
          - name: fix
            type: orient
            on: {step: build, outcome: failure}
            then: build
            maxVisits: 1
          - name: note
            type: orient
            on: {step: build, outcome: end}
            when: 'input.wide'
            maxVisits: 1
        """,
        5)]

    // build and later, 2; again, build and later again, 3; note, and note passed by where build's when read false before, 2.
    [InlineData(
        """
          - name: build
            type: orient
            when: 'input.wide'
          - name: later
            type: orient
            dependsOn: [build]
          - name: again
            type: orient
            on: {step: later, outcome: failure}
            then: build
            maxVisits: 1
          - name: note
            type: orient
            on: {step: build, outcome: end}
            maxVisits: 1
        """,
        7)]

    // build; fix three times by the answer given beforehand, each with build again, 6; note, and note passed by where its
    // when read false before, 2: a handler the answers send back again can end again, as one whose own bound does.
    [InlineData(
        """
          - name: build
            type: orient
          - name: fix
            type: orient
            on: {step: build, outcome: failure}
            then: build
            maxVisits: 1
            answers:
              visitBound: {answer: more, times: 2, then: fail}
          - name: note
            type: orient
            on: {step: fix, outcome: end}
            when: 'input.wide'
            maxVisits: 1
        """,
        9,
        "; visitBound is answered more by step 'fix', at most twice more at a bound, counted")]

    // build; fix twice, each with build again, 4; tell, 1.
    [InlineData(
        """
          - name: build
            type: orient
          - name: fix
            type: orient
            on: {step: build, outcome: failure}
            when: 'input.wide'
            then: build
            maxVisits: 2
          - name: tell
            type: orient
            on: {step: fix, outcome: end}
            maxVisits: 1
        """,
        6)]
    public void WhatCanPassAHandlerByBeforeItIsRaised_IsReadOfWhatSendsTheRunBack_AndOfEachWhen(string steps, int most, string granted = "")
        => Assert.Equal($"left      at least 0 step instances, at most {most} step instances (the engine's bounds){granted}", MostOf(Definition($"name: flow\nsteps:\n{steps}"), []));

    /// <summary>
    /// What a visit of the recovery taken for a failure leaves its step to make is read from the visit's own record: one that
    /// ended done and has not sent its handler back yet owes that handler a visit, where one whose record says it did owes it
    /// none; and one that failed and asks may be taken again, to the recovery's bound with the step again.
    /// </summary>
    [Fact]
    public void AVisitOfTheRecovery_SaysWhatTheStepItTookMayStillMake()
    {
        static WorkflowDefinition Recovering(int visits, string steps)
            => Definition($"name: flow\nrecover:\n  maxVisits: {visits}\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n{steps}");

        var handled = Recovering(1, """
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                maxVisits: 1
                onFailure: recover
            """);

        IReadOnlyList<FlowStepRecord> Mended(IReadOnlyList<string> sentBack)
            =>
            [
                Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("fix", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2), raisedBy: "build"),
                Step("recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 2), finished: At(10, 3), raisedBy: "fix") with { Reruns = sentBack },
                Step("recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 2), finished: At(10, 3)),
            ];

        Assert.Equal("left      at least 0 step instances, at most 1 step instance (the engine's bounds)", MostOf(handled, Mended(sentBack: [])));
        Assert.Equal("left      at least 0 step instances, at most 0 step instances (nothing more can come)", MostOf(handled, Mended(sentBack: ["fix"])));

        // The second of its two visits, its record and mend, and build again.
        Assert.Equal(
            "left      at least 0 step instances, at most 3 step instances (the engine's bounds)",
            MostOf(
                Recovering(2, "  - name: build\n    type: orient\n    onFailure: recover\n"),
                [
                    Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("recover", nameof(FlowInstanceState.Failed), group: true, started: At(10, 1), finished: At(10, 2), raisedBy: "build") with { Question = "q1" },
                    Step("recover.mend", nameof(FlowInstanceState.Failed), "orient", started: At(10, 1), finished: At(10, 2)),
                ]));
    }

    /// <summary>
    /// A handler that is a group, owed its raise by an ending, is among what is left as the visit the resume raises, and what
    /// is in that visit is still to come.
    /// </summary>
    [Fact]
    public void AGroupOwedItsRaise_CountsWhatIsInIt()
        => Assert.Equal(
            "left      at least 1 step instance, at most 2 step instances (the engine's bounds); 1 handler an ending owes a raise: fix",
            MostOf(
                Definition("""
                    name: flow
                    steps:
                      - name: build
                        type: orient
                      - name: fix
                        on: {step: build, outcome: failure}
                        maxVisits: 1
                        steps:
                          - name: patch
                            type: orient
                    """),
                [Step("build", nameof(FlowInstanceState.Failed), "orient", started: At(10, 0), finished: At(10, 1), handlers: [new FlowHandlerState("fix", "owed")])]));

    /// <summary>
    /// A handler the run's end kept from starting, never raised, is owed nothing itself: the step it is on runs again, whose
    /// ending may raise it, to its bound.
    /// </summary>
    [Fact]
    public void AHandlerTheRunsEndPassedBy_IsCountedByItsSourceAlone()
        => Assert.Equal(
            // test 1; fix 1, and build and test again after it, 2.
            "left      at least 0 step instances, at most 4 step instances (the engine's bounds)",
            MostOf(
                Definition("""
                    name: flow
                    steps:
                      - name: build
                        type: orient
                      - name: test
                        type: orient
                        dependsOn: [build]
                      - name: fix
                        type: orient
                        on: {step: test, outcome: failure}
                        then: build
                        maxVisits: 1
                    """),
                [
                    Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("test", nameof(FlowInstanceState.NotRun), "orient") with { NotRunCause = nameof(FlowNotRunCause.RunEnded) },
                    Step("fix", nameof(FlowInstanceState.NotRun), "orient") with { NotRunCause = nameof(FlowNotRunCause.RunEnded) },
                ]));

    /// <summary>
    /// A step an issue stopped runs again once a visit of the recovery fixed the issue, and its agent takes in what the main
    /// tree holds first: both counted where that visit's record does not say the step was sent back, and neither where it does;
    /// the step alone where it works in no agent. While the issue is triaged, the visit that may fix it holds that take-in.
    /// </summary>
    [Fact]
    public void AStepAnIssueStopped_RunsAgainOnceTheIssueIsFixed_AfterATakeInForItsAgent()
    {
        var definition = Definition("""
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
                - name: take-in
                  type: refresh
                  of: source
                  all: true
            steps:
              - name: worker
                type: create-agent
                agent: worker.md
              - name: think
                type: reason
                in: worker
                dependsOn: [worker]
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);

        const string Said = "'think' raises a triage for each pre-existing issue it reports";

        static FlowStepRecord[] Triaged(string? agent, string state)
            =>
            [
                Step("worker", nameof(FlowInstanceState.Done), "create-agent", started: At(10, 0), finished: At(10, 1)),
                Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 1), finished: At(10, 2), agent: agent),
                Step("triage", state, "reason", started: At(10, 2), raisedBy: "think") with
                {
                    Issue = new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: true),
                    Output = state == nameof(FlowInstanceState.Done) ? new JsonObject { ["course"] = "fix" } : null,
                },
            ];

        static FlowStepRecord[] Fixed(string? agent, IReadOnlyList<string> sentBack)
            =>
            [
                .. Triaged(agent, nameof(FlowInstanceState.Done)),
                Step("recover", nameof(FlowInstanceState.Done), group: true, started: At(10, 3), finished: At(10, 4), raisedBy: "triage", fixes: new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: true)) with { Reruns = sentBack },
                Step("recover.mend", nameof(FlowInstanceState.Done), "orient", started: At(10, 3), finished: At(10, 4)),
            ];

        // think again and the take-in; think alone; nothing.
        Assert.Equal((2L, Said), ComingOf(definition, Fixed("worker-1", sentBack: [])));
        Assert.Equal((1L, Said), ComingOf(definition, Fixed(agent: null, sentBack: [])));
        Assert.Equal((0L, string.Empty), ComingOf(definition, Fixed("worker-1", sentBack: ["think"])));

        // The recovery's one visit, its record, mend and the take-in, 3; and think again, 1.
        Assert.Equal((4L, Said), ComingOf(definition, Triaged("worker-1", nameof(FlowInstanceState.Running))));
    }

    /// <summary>
    /// A handler of the step that triages an issue is counted where a triage may still come of an issue reported, though none
    /// is raised yet: the triage's ending raises it.
    /// </summary>
    [Fact]
    public void AHandlerOfATriage_IsCounted_WhereTheTriageIsStillToCome()
        => Assert.Equal(
            // The triage 1; the recovery's one visit, its record and mend, 2; and note 1.
            "left      at least 0 step instances, at most 4 step instances (the engine's bounds)",
            MostOf(
                Definition("""
                    name: flow
                    recover:
                      maxVisits: 1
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
                        prompt: triage.md
                        outputs: pre-existing.json
                        raised: preExisting
                        onAddress: recover
                      - name: note
                        type: orient
                        on: {step: triage, outcome: end}
                        maxVisits: 1
                    """),
                [
                    Step("think", nameof(FlowInstanceState.Done), "reason", started: At(10, 0), finished: At(10, 1)) with
                    {
                        IssuesOwed = [new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false)],
                    },
                ]));

    /// <summary>What may still come of a run with <paramref name="steps"/> and <paramref name="updates"/> for its records: how many at most by the engine's bounds, and what no number holds.</summary>
    private static (long Count, string Unbounded) ComingOf(WorkflowDefinition definition, IReadOnlyList<FlowStepRecord> steps, params FlowUpdateEntry[] updates)
    {
        var left = steps.Where(step => step.State is nameof(FlowInstanceState.NotStarted) or nameof(FlowInstanceState.Running)).ToList();
        var coming = Coming(definition, File(nameof(FlowRunStatus.Running), steps), left, updates: new FlowUpdatesFile(1, "r1", AsOf, updates));

        return (coming.Count, string.Join("; ", coming.Unbounded));
    }

    /// <summary>The flow a person amends, whose work-item group carries what an update adds, changes and withdraws.</summary>
    private static WorkflowDefinition Amended() => Definition("""
        name: flow
        steps:
          - name: plan
            type: orient
          - name: check
            type: validate-plan
            items: 'plan.items'
            dependsOn: [plan]
          - name: items
            forEach: check.items
            dependsOn: [check]
            steps:
              - name: build
                type: orient
          - name: planupdate
            type: orient
        """) with
    {
        Amend = AmendOf("items.build"),
    };

    /// <summary>What a person's amendment of a flow is planned by, and the step <paramref name="built"/> that carries each piece out.</summary>
    private static FlowAmend AmendOf(string built) => new("request", null, null, "planupdate", null, "planupdate.scope", built, built, built, null);

    /// <summary>One plan update done, as <c>updates.jsonl</c> holds it.</summary>
    private static FlowUpdateEntry Planned(string id = "u1") => new(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(10, 3), Amendment: "narrow it");

    /// <summary>
    /// Each piece of a plan update not carried out to an end counts one item of the work-item group, its record and its
    /// steps; one that ended, and one told to work under way, count none. The step that plans an update is raised by it, and
    /// never drawn by the schedule: with no update it counts nothing.
    /// </summary>
    [Fact]
    public void APieceNotCarriedOut_CountsOneItemOfTheWorkGroup_AndTheStepThatPlansAnUpdateNothing()
    {
        IReadOnlyList<FlowStepRecord> steps =
        [
            Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
            Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)),
            Step("items", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
            Step("items[0]", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
            Step("items[0].build", nameof(FlowInstanceState.Running), "orient", started: At(10, 1)),
        ];

        Assert.Equal("left      at least 3 step instances, at most 3 step instances (nothing more can come)", LeftWith(Amended(), steps));

        // Two items, each its record and build.
        Assert.Equal(
            "left      at least 3 step instances, at most 7 step instances (the engine's bounds); 2 pieces of plan updates not carried out to an end yet",
            LeftWith(
                Amended(),
                steps,
                updates: new FlowUpdatesFile(
                    1,
                    "r1",
                    AsOf,
                    [
                        Planned() with
                        {
                            Pieces =
                            [
                                new FlowUpdatePiece(FlowUpdatePieceKinds.Added, Item: new JsonObject { ["name"] = "the parser" }, Changed: "the parser is built too"),
                                new FlowUpdatePiece(FlowUpdatePieceKinds.Changed, Item: new JsonObject { ["name"] = "the reader" }, Changed: "the reader reads lines"),
                                new FlowUpdatePiece(FlowUpdatePieceKinds.Removed, Item: new JsonObject { ["name"] = "the writer" }, Changed: "nothing is written", Ended: "done"),
                                new FlowUpdatePiece(FlowUpdatePieceKinds.Told, For: "items[0].build", Changed: "the parser comes"),
                            ],
                        },
                    ])));
    }

    /// <summary>
    /// A round of the work-item group a plan update added and the run has not opened yet may make whatever its list holds,
    /// though every step the run drew has ended: it is said, never that nothing more can come.
    /// </summary>
    [Fact]
    public void ARoundAPlanUpdateAdded_NotOpenedYet_MayStillMakeItsItems()
        => Assert.Equal(
            "left      at least 0 step instances; no number holds what may still come: the items of 'items' are not drawn yet; update u1 added round 2 of 'items', and it is not made yet",
            LeftWith(
                Amended(),
                [
                    Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)),
                    Step("items", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
                    Step("items[0]", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
                    Step("items[0].build", nameof(FlowInstanceState.Done), "orient", started: At(10, 1), finished: At(10, 2)),
                ],
                updates: new FlowUpdatesFile(1, "r1", AsOf, [Planned() with { AddedIteration = "items+2" }])));

    /// <summary>
    /// What a plan update's work waits for is counted with what opens it: a round of the work-item group with the check that
    /// opens its rounds, where one does, and the group alone where none does; and an iteration of the loop around the group,
    /// with each piece of the update one item - and no iteration where the loop asks at its bound. No number holds the items
    /// each opens with (FlowComing.Updates, FlowComing.RoundDrawnAgain).
    /// </summary>
    [Fact]
    public void TheRoundAPlanUpdatesWorkWaitsFor_IsCountedWithWhatOpensIt()
    {
        IReadOnlyList<FlowStepRecord> steps =
        [
            Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
            Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)),
            Step("items", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
        ];
        var uncheckedItems = Definition("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: orient
                dependsOn: [plan]
              - name: items
                forEach: check.items
                dependsOn: [check]
                steps:
                  - name: build
                    type: orient
              - name: planupdate
                type: orient
            """) with
        {
            Amend = AmendOf("items.build"),
        };
        var looped = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'check.ok'
                  maxIterations: 2
                steps:
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                  - name: items
                    forEach: check.items
                    dependsOn: [check]
                    steps:
                      - name: build
                        type: orient
              - name: planupdate
                type: orient
            """) with
        {
            Amend = AmendOf("rounds.items.build"),
        };
        IReadOnlyList<FlowStepRecord> ended =
        [
            Step("rounds", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 2)),
            Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 2), iteration: 1),
            Step("rounds#1.check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 0), finished: At(10, 1)),
            Step("rounds#1.items", nameof(FlowInstanceState.Done), group: true, started: At(10, 1), finished: At(10, 2)),
        ];
        var owing = Planned() with
        {
            Pieces = [new FlowUpdatePiece(FlowUpdatePieceKinds.Added, Item: new JsonObject { ["name"] = "the parser" }, Changed: "the parser is built too", OwedTo: "rounds#2")],
        };

        // The check and the group; the group.
        Assert.Equal((2L, "the items of 'items' are not drawn yet"), ComingOf(Amended(), steps, Planned() with { AddedIteration = "items+2" }));
        Assert.Equal((1L, "the items of 'items' are not drawn yet"), ComingOf(uncheckedItems, steps, Planned() with { AddedIteration = "items+2" }));

        // The piece, its item and build; and the iteration, its record, the check and the group.
        Assert.Equal((5L, "the items of 'rounds.items' are not drawn yet"), ComingOf(looped, ended, owing));

        // Two updates whose work waits for the loop's next iteration: each one's piece, its item and build; and the one
        // iteration both wait for, as the engine owes one for all of them - its record, the check and the group.
        Assert.Equal((7L, "the items of 'rounds.items' are not drawn yet"), ComingOf(looped, ended, owing, owing with { Id = "u2" }));
        Assert.Equal((2L, string.Empty), ComingOf(looped, ended, owing with { AskedAtBound = "rounds" }));

        // The iteration an update added to the loop, at its bound: its record, the check and the group, 3 - what widens the
        // loop's bound, and never an iteration beside it.
        Assert.Equal(
            (3L, "the items of 'rounds.items' are not drawn yet"),
            ComingOf(
                looped,
                [
                    Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)),
                    .. ended.Skip(1),
                    Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 2), iteration: 2),
                    Step("rounds#2.check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 2), finished: At(10, 3)),
                    Step("rounds#2.items", nameof(FlowInstanceState.Done), group: true, started: At(10, 3), finished: At(10, 4)),
                ],
                Planned() with { AddedIteration = "rounds#3" }));
    }

    /// <summary>
    /// A check whose visit the plan update it raised ended runs again on the list that update makes, and is counted once: by
    /// the update its record says it ended for, which names that visit as the check it answers.
    /// </summary>
    [Fact]
    public void ACheckThePlanUpdateItRaisedEnded_IsCountedAgain()
    {
        IReadOnlyList<FlowStepRecord> steps =
        [
            Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
            Step("check", nameof(FlowInstanceState.Stopped), "validate-plan", started: At(10, 1), finished: At(10, 1)) with { EndedFor = "u1" },
            Step("items", nameof(FlowInstanceState.NotStarted), group: true),
        ];
        var raised = Planned() with { Cause = FlowUpdateCauses.PlanCheck, Amendment = null };

        Assert.Equal((1L, "the items of 'items' are not drawn yet"), ComingOf(Amended(), steps, raised with { Check = "check" }));
        Assert.Equal((0L, "the items of 'items' are not drawn yet"), ComingOf(Amended(), steps, raised with { Check = "check+2" }));
    }

    /// <summary>
    /// The check drawn again before its round opens, for what updates owe the round is not what it was handed, counts once
    /// with the group that waits for it - while its redirect is not decided, and once it is. One handed what is owed still is
    /// not drawn again, and counts no more. Red where the check's record of what it was handed is not read
    /// (<c>FlowComing.CheckToDrawAgain</c>).
    /// </summary>
    /// <param name="decided">Whether the redirect to the check is decided, its steps not drawn again yet.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCheckAPlanUpdateDrawsAgain_IsCountedOnce_WithWhatWaitsForIt(bool decided)
    {
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)) with { Joined = [new FlowJoined("the parser", "u1")] },
            ]) with
        {
            Redirects = decided ? [new FlowRedirectRecord("planupdate", "check", ["check", "items"])] : null,
        };

        // The group still to be drawn, and the one owed work item, its record and its step, whether or not the check is drawn
        // again; and, where it is, the check. The items the group opens are named, for no number holds them.
        Assert.Equal((4L, "the items of 'items' are not drawn yet"), Owing("u2"));

        if (!decided)
        {
            Assert.Equal((3L, "the items of 'items' are not drawn yet"), Owing("u1"));
        }

        (long Count, string Unbounded) Owing(string update)
        {
            var piece = new FlowUpdatePiece(FlowUpdatePieceKinds.Added, Item: new JsonObject { ["name"] = "the parser" }, Changed: "the parser is built too", OwedTo: "the round 'items' when it opens");
            var coming = Coming(Amended(), flow, [], updates: new FlowUpdatesFile(1, "r1", AsOf, [Planned(update) with { Pieces = [piece], AskedAtBound = "rounds" }]));

            return (coming.Count, string.Join("; ", coming.Unbounded));
        }
    }

    /// <summary>
    /// The check drawn again before its round opens counts once with what waits for it where a round was drawn after the check
    /// and may still open from it - every round drawn since whose failure did not end the run for good, for only the engine
    /// holds whether one may yet be replaced: one that failed, one that never ran, one paused, one still at work - its failure
    /// may be under way, which no record says - and one done, which a redirect from a handler, the recovery or an answer may
    /// reset; where a handler's <c>then</c> would send the round back over the group and not over the check, that handler
    /// is counted too. Each is counted though it may never go, more than the engine makes, never less. One handed what is
    /// owed still is not drawn again, and counts no more. A round whose failure ended the run for good - a person's fail
    /// answer, while the run still runs - opened from the check for good: nothing draws the check again, and only the owed
    /// work item counts. Red where a round that may still open from the check is read as one that opened from it for good
    /// (<c>FlowComing.CheckToDrawAgain</c>); and where a round that ended the run for good is not
    /// (<c>CheckToDrawAgain</c> weighing no round's failure): the check is counted again past a round that never opens anew.
    /// </summary>
    /// <param name="round">How the round drawn after the check stands.</param>
    /// <param name="sentBack">Whether a handler's <c>then</c> sends the round back over the group and not over the check.</param>
    /// <param name="forGood">Whether the round's failure ended the run for good.</param>
    [Theory]
    [InlineData(nameof(FlowInstanceState.Failed), false, false)]
    [InlineData(nameof(FlowInstanceState.Failed), false, true)]
    [InlineData(nameof(FlowInstanceState.NotRun), false, false)]
    [InlineData(nameof(FlowInstanceState.Paused), false, false)]
    [InlineData(nameof(FlowInstanceState.Running), false, false)]
    [InlineData(nameof(FlowInstanceState.Done), false, false)]
    [InlineData(nameof(FlowInstanceState.Done), true, false)]
    public void TheCheckAPlanUpdateDrawsAgain_IsCountedOnce_WhereTheRoundDrawnAfterItMayStillOpenFromIt(string round, bool sentBack, bool forGood)
    {
        var definition = sentBack
            ? Definition("""
                name: flow
                steps:
                  - name: plan
                    type: orient
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: items
                    forEach: check.items
                    dependsOn: [check]
                    steps:
                      - name: build
                        type: orient
                  - name: mend
                    type: pause
                    on: {step: items, outcome: failure}
                    then: items
                    question: mend?
                    options: [go, stop]
                  - name: planupdate
                    type: orient
                """) with
            {
                Amend = AmendOf("items.build"),
            }
            : Amended();
        var flow = File(
            nameof(FlowRunStatus.Running),
            [
                Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                Step("check", nameof(FlowInstanceState.Done), "validate-plan", started: At(10, 1), finished: At(10, 1)) with { Joined = [new FlowJoined("the parser", "u1")] },
                Step(
                    "items",
                    round,
                    group: true,
                    started: round == nameof(FlowInstanceState.NotRun) ? null : At(10, 2),
                    finished: round is nameof(FlowInstanceState.Done) or nameof(FlowInstanceState.Failed) ? At(10, 2) : null,
                    failure: forGood ? FlowStepRecord.NameOf(FlowFailure.EndedRun) : null) with
                {
                    EndedByQuestion = forGood ? "failure" : null,
                },
            ]);

        // The one owed work item, its record and its step, whether or not the check is drawn again; and, where it is, the check
        // with what its new ending takes along - the group, whose items no number holds, and where a handler sends the round
        // back, that handler to its bound with what each of its visits sends back.
        Assert.Equal((2L, string.Empty), Owing("u1"));
        Assert.Equal(forGood ? (2L, string.Empty) : (sentBack ? 10L : 4L, "the items of 'items' are not drawn yet"), Owing("u2"));

        (long Count, string Unbounded) Owing(string update)
        {
            // Its work left to a bound's question, so no round added for it is counted: what the check draws is counted alone.
            var piece = new FlowUpdatePiece(FlowUpdatePieceKinds.Added, Item: new JsonObject { ["name"] = "the parser" }, Changed: "the parser is built too", OwedTo: "'items', which opens again");
            var coming = Coming(definition, flow, [], updates: new FlowUpdatesFile(1, "r1", AsOf, [Planned(update) with { Pieces = [piece], AskedAtBound = "rounds" }]));

            return (coming.Count, string.Join("; ", coming.Unbounded));
        }
    }

    /// <summary>
    /// What no number holds is said wherever it may come: a step whose pre-existing issues each raise a triage, as it is at
    /// work and in a group not begun, and a <c>forEach</c> whose items are not drawn, as it waits and not begun alike.
    /// </summary>
    [Fact]
    public void WhatNoNumberHolds_IsSaid_WhetherItsStepIsAtWorkOrNotBegun()
    {
        var reporting = Definition("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
            """);
        var grouped = Definition("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
            """);
        var listing = Definition("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: build
                    type: orient
            """);
        const string Said = "; no number holds what may still come: ";

        Assert.Equal(
            $"left      at least 1 step instance{Said}'think' raises a triage for each pre-existing issue it reports",
            LeftWith(reporting, [Step("think", nameof(FlowInstanceState.Running), "reason", started: At(10, 0))]));
        Assert.Equal(
            $"left      at least 0 step instances{Said}'stage.think' raises a triage for each pre-existing issue it reports",
            LeftWith(grouped, []));
        Assert.Equal(
            $"left      at least 1 step instance{Said}the items of 'items' are not drawn yet",
            LeftWith(listing, [Step("plan", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)), Step("items", nameof(FlowInstanceState.NotStarted), group: true)]));
        Assert.Equal(
            $"left      at least 0 step instances{Said}the items of 'items' are not drawn yet",
            LeftWith(listing, []));
    }

    /// <summary>
    /// What is the same for many is said once: two steps that each raise a triage for every pre-existing issue they report are
    /// one reason, counted, and no number of what may come is given beside it. Red where each step is said in words of its
    /// own, or where the room the run's cap leaves is said to be what may come.
    /// </summary>
    [Fact]
    public void WhatNoNumberHolds_IsSaidOnceForAllItIsTheReasonOf()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
            """);

        Assert.Equal(
            "left      at least 0 step instances; no number holds what may still come: "
                + "2 steps raise a triage for each pre-existing issue they report",
            LeftWith(definition, []));
    }

    /// <summary>
    /// The facts of a run whose steps the flow passed by tell what was done from what was skipped, and agree with each other on
    /// what is left: with it, they are every instance of the run, and the estimate says which of it are groups, whose end is
    /// their members' - so the one step left to time is not said to be all five. Red where a skipped step is counted as done
    /// (FlowStatus.Done), or where the estimate says of every instance left what holds of the one step alone.
    /// </summary>
    [Fact]
    public void WhatIsDone_WhatWasSkipped_AndWhatIsLeft_AreToldApart_AndAgree()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: ci
                type: orient
              - name: rounds
                steps:
                  - name: stage
                    steps:
                      - name: audit
                        type: orient
                      - name: implement
                        type: orient
            """);
        var facts = FlowStatus.Facts(
            File(
                nameof(FlowRunStatus.Running),
                [
                    Step("build", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("ci", nameof(FlowInstanceState.Skipped), "orient"),
                    Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("rounds.stage", nameof(FlowInstanceState.Running), group: true, started: At(10, 1)),
                    Step("rounds.stage.audit", nameof(FlowInstanceState.Skipped), "orient"),
                    Step("rounds.stage.implement", nameof(FlowInstanceState.Running), "orient", started: At(10, 1)),
                ]).PlacedIn(definition),
            questions: null,
            updates: null,
            Engine,
            AsOf);

        Assert.Equal(
            [
                "done      1 step instance done, 2 skipped; 0.00 USD, 0 tokens spent",
                "left      at least 3 step instances, at most 3 step instances (nothing more can come)",
                "estimate  none: 2 of the 3 step instances left are groups, which end with their members, and every other is of a step that has ended no instance Done in this run: rounds.stage.implement",
            ],
            facts.Skip(facts.Count - 3));
    }

    /// <summary>
    /// A loop a plan update was planned in counts its bound from that iteration on, and of those granted before it none that
    /// was taken back since: of at most two iterations, the first before the update and the second the one it was planned in,
    /// with the one an update before it added taken back, one is left. Red where the iterations made before the count are
    /// counted, or where what it left out is left out though it was taken back (FlowComing.Group, by FlowLoopCount).
    /// </summary>
    [Fact]
    public void ALoopAPlanUpdateWasPlannedIn_IsCountedFromThatIteration_LessNoneTakenBack()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'rounds.done'
                  maxIterations: 2
                steps:
                  - name: work
                    type: orient
            """);

        // The loop, its second iteration and the work under way; and one iteration more, its record and work.
        Assert.Equal(
            "left      at least 3 step instances, at most 5 step instances (the engine's bounds)",
            LeftWith(
                definition,
                [
                    Step("rounds", nameof(FlowInstanceState.Running), group: true, started: At(10, 0)) with { Counted = new FlowLoopCount("u2", Before: 1, Granted: 1, AddedBy: ["u1"]) },
                    Step("rounds#1", nameof(FlowInstanceState.Done), group: true, started: At(10, 0), finished: At(10, 1), iteration: 1),
                    Step("rounds#1.work", nameof(FlowInstanceState.Done), "orient", started: At(10, 0), finished: At(10, 1)),
                    Step("rounds#2", nameof(FlowInstanceState.Running), group: true, started: At(10, 1), iteration: 2),
                    Step("rounds#2.work", nameof(FlowInstanceState.Running), "orient", started: At(10, 1)),
                ],
                updates: new FlowUpdatesFile(1, "r1", AsOf, [Planned() with { AddedIteration = "rounds#2", AddedWithdrawnBy = "u2" }, Planned("u2")])));
    }

    /// <summary>
    /// How many of a loop's iterations its count holds is read in work linear in the updates and in those it names: of 10,
    /// 1,000 and 100,000 iterations each added by an update before the count began and each taken back since, none is left
    /// out. Red where the ids a count names are gone through for each update (FlowLoopCount.TakenBackOf).
    /// </summary>
    [Fact]
    public void TheIterationsALoopsCountHolds_AreRead_InWorkLinearInTheUpdates()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var updates = Enumerable.Range(1, size).Select(at => Planned($"u{at}") with { AddedWithdrawnBy = $"u{size + 1}" }).ToList();
                var count = new FlowLoopCount($"u{size + 1}", Before: 0, Granted: size, AddedBy: [.. updates.Select(update => update.Id)]);

                return () => Assert.Equal(3, FlowLoopCount.Given(3, count, updates));
            },
            "the iterations a loop's count holds");
}
