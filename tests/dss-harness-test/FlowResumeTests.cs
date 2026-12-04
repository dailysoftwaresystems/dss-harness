using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// Recovery from the state a run left: the index reconciled against every step's own record - the step's own taken
/// where the two differ, what only a step's directory holds adopted - the graph rebuilt over the items and iterations
/// the records name, what a stop stopped running again with its handoff, a crash cut off given one the engine writes,
/// the definition frozen as it ran, the owner claimed and reclaimed, and a resume beside an open question refused only
/// where nothing can run until it is answered.
/// </summary>
public sealed class FlowResumeTests
{
    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The run's records in a directory of their own.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of(run, definition)));
    }

    /// <summary>What a run left, taken up under <paramref name="definition"/> as the repository's entry: the records read, reconciled, and handed back with the handoffs of its stopped steps.</summary>
    private static FlowResumeState TakeUp(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition);

    /// <summary>
    /// The repository's bar for a recommendation is read live, each time it is given: the orchestrator's
    /// <c>recommendations.md</c> as the workflow's file seam reads it, so a change holds from the next question on and
    /// a run does not keep the bar it started with.
    /// </summary>
    [Fact]
    public async Task TheRepositorysBarForARecommendation_IsReadLiveEachTimeItIsGiven()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: pause
                question: '{recommendations}'
                options: [approve, revise]
              - name: second
                type: pause
                dependsOn: [first]
                question: '{recommendations}'
                options: [approve, revise]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var bar = Path.Combine(temp.Path, ".harness-config", "workflows", "flow", "recommendations.md");

        Directory.CreateDirectory(Path.GetDirectoryName(bar)!);
        File.WriteAllText(bar, "Prefer the cheaper answer.\n");

        string? ReadBar(string named)
            => new WorkflowNamedFiles(harness.FileSystem, harness.Platform.PathComparison).ReadTextIfThere(new HarnessLayout(temp.Path, temp.Path), "flow", named, "a workflow file");

        using (records)
        {
            // Each session is waited out - its question recommended before it ends paused - so the answer is given between
            // sessions, never beside one still running.
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records, workflowFileIfThere: ReadBar);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            var first = coordinator.OpenQuestions.Single();

            Assert.Contains("cheaper", first.Problem, StringComparison.Ordinal);

            File.WriteAllText(bar, "Prefer the safer answer.\n");

            Assert.True(coordinator.TryAnswer(first.Id, "approve", null, out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // The change holds from the next question on: the second question reads the bar as it is now.
            Assert.Contains("safer", coordinator.OpenQuestions.Single().Problem, StringComparison.Ordinal);
            Assert.DoesNotContain("cheaper", coordinator.OpenQuestions.Single().Problem, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A workflow's texts are read in a prompt by their name - <c>{text.&lt;name&gt;}</c> - as the bar is, live each
    /// time one is given: the file the workflow declares, in its own directory; a name it declares none for reads
    /// nothing, saying why.
    /// </summary>
    [Fact]
    public async Task AWorkflowsText_IsReadInAPromptByItsName()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            texts:
              closure: texts/closure.md
            steps:
              - name: first
                type: pause
                question: '{text.closure}'
                options: [approve, revise]
              - name: second
                type: pause
                dependsOn: [first]
                question: '{text.closure}'
                options: [approve, revise]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var closure = Path.Combine(temp.Path, ".harness-config", "workflows", "flow", "texts", "closure.md");

        Directory.CreateDirectory(Path.GetDirectoryName(closure)!);
        File.WriteAllText(closure, "formats x targets, both directions");

        string ReadText(string named)
            => new WorkflowNamedFiles(harness.FileSystem, harness.Platform.PathComparison)
                .ReadText(new HarnessLayout(temp.Path, temp.Path), "flow", named, "a workflow file");

        using (records)
        {
            // Each session is waited out - its question recommended before it ends paused - so the answer is given between
            // sessions, never beside one still running.
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records, workflowFile: (_, named) => ReadText(named));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            var first = coordinator.OpenQuestions.Single();

            Assert.Equal("formats x targets, both directions", first.Problem);

            File.WriteAllText(closure, "formats x targets x tiers, both directions");

            Assert.True(coordinator.TryAnswer(first.Id, "approve", null, out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // The change holds from the next question on: a text is read live, as the bar is.
            Assert.Equal("formats x targets x tiers, both directions", coordinator.OpenQuestions.Single().Problem);
        }

        // A name the workflow declares none for reads nothing, saying why: the step fails as an unreadable question.
        var undeclared = Parse("""
            name: flow
            texts:
              closure: texts/closure.md
            steps:
              - name: ask
                type: pause
                question: '{text.nope}'
                options: [approve, revise]
            """);
        var failing = TestAdvice.Coordinator(undeclared, new Runner(), new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => ReadText(named));

        var end = await failing.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Contains("the workflow 'flow' declares no text 'nope'", failing.Instances["ask"].Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step of others a crash cut off goes on at the resume from its record alone: at the first target whose turn had
    /// not ended, the ones that ended never asked again, and its every target's count of attempts carried on.
    /// </summary>
    [Fact]
    public async Task AStepOfOthers_GoesOnAtTheResume_AtTheFirstTargetWhoseTurnHadNotEnded()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [three]
            """);
        var runner = new Runner().OnAsync("rebase", (run, cancellationToken) => run.Target == "a2"
            ? Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success))
            : new TaskCompletionSource<FlowStepResult>().Task.WaitAsync(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(Token);
            await runner.StartedAsync("rebase", attempt: 2).WaitAsync(Bound, Token);

            // The crash, while a3 has its turn.
        }

        var targets = new List<string?>();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("rebase", run =>
            {
                lock (targets)
                {
                    targets.Add(run.Target);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            var rebase = coordinator.Instances["rebase"];

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["a3"], targets);
            Assert.Equal([("a2", FlowTargetRecord.Done, 1), ("a3", FlowTargetRecord.Done, 2)], rebase.Targets!.Select(target => (target.Agent, target.State, target.Attempts)));
        }

        Assert.Equal(
            [FlowTargetRecord.Done, FlowTargetRecord.Done],
            harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("rebase"))!.Targets!.Select(target => target.State));
    }

    /// <summary>
    /// A step of others whose failure ended the run runs again at the resume, giving each target that failed on its own
    /// its turn again - and leaving the one a fail answer ended standing, as a step one ended stands.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersThatEndedTheRun_GivesItsFailedTargetsTheirTurnAtTheResume_SaveOneAFailAnswerEnded()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [three]
                answers:
                  foldConflicts: fail
            """);
        var runner = new Runner().On("rebase", run => run.Target == "a2"
            ? FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "a key was filled wrong")
            : FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/a.cs"], Agent = run.Target, Target = run.Target }));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
        }

        var targets = new List<string?>();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("rebase", run =>
            {
                lock (targets)
                {
                    targets.Add(run.Target);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            var rebase = coordinator.Instances["rebase"];

            Assert.Equal(["a2"], targets);
            Assert.Equal(
                [("a2", FlowTargetRecord.Done, null), ("a3", FlowTargetRecord.Failed, "foldConflicts")],
                rebase.Targets!.Select(target => (target.Agent, target.State, target.EndedByQuestion)));
            Assert.Equal(("foldConflicts", HarnessExit.Refused), (rebase.EndedByQuestion, rebase.Exit));
        }
    }

    /// <summary>A run that ends writes its state whole: every instance with its state and what it waits on, next empty, the pause it ended by, and the events in order.</summary>
    [Fact]
    public async Task ARunThatEnds_WritesItsStateWhole()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var file = harness.OrchestrationStore.ReadFlow(layout);

        Assert.NotNull(file);
        Assert.Equal("r1", file.Run);
        Assert.Equal("flow", file.Definition);
        Assert.Equal("Done", file.Status);
        Assert.Equal(["one", "two"], file.Steps.Select(step => step.Instance));
        Assert.All(file.Steps, step => Assert.Equal("Done", step.State));
        Assert.Empty(file.Next);
        Assert.Null(file.Pause);

        var (events, torn) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Null(torn);
        Assert.Equal("sessionBegan", events[0].Kind);
        Assert.Equal("sessionEnded", events[^1].Kind);
        Assert.Equal("Done", events[^1].To);
    }

    /// <summary>The state a pause left is taken up whole: the stopped step runs again as a new attempt, its handoff read from its own directory and given to the attempt, and the file removed.</summary>
    [Fact]
    public async Task TheStateAPauseLeft_IsTakenUpWhole_TheHandoffGivenAndRemoved()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new Runner().Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            runner.HandsOff("think", "halfway through the reasoning");
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("think");
            coordinator.RequestPause("command");
            var end = await session;

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var taken = TakeUp(harness, layout, definition);
        var handoff = layout.HandoffFile("a1", "think");

        Assert.Equal(["think"], taken.File.Pause!.Handoffs);
        Assert.NotNull(taken.File.Pause.CompletedAt);
        Assert.True(taken.Handoffs.TryGetValue("think", out var account));
        Assert.Equal("halfway through the reasoning", account);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["think"].State);
            Assert.Equal(2, coordinator.Instances["think"].Attempt);
            Assert.True(harness.FileSystem.KindOf(handoff) == PathKind.None, "the handoff file is removed once the attempt is given it");
        }

        var file = harness.OrchestrationStore.ReadFlow(layout);

        Assert.NotNull(file);
        Assert.Null(file.Pause);
    }

    /// <summary>
    /// The resume that takes the run up writes its state reconciled - nothing starting now - and leaves everything else as
    /// the session before and the claim left it: a stop the session before ended with, its pause, and the claim's mark of
    /// this engine's start, which alone tells a reader none of the rest is this engine's (<see cref="FlowFile.Starting"/>),
    /// until this session's own first write says what its engine does.
    /// </summary>
    [Fact]
    public async Task TheResume_TakesTheRunUp_LeavingWhatTheSessionBeforeLeftOfItsEngine_AndTheClaimsMarkAsWritten()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        // The state as a stop once the run's pause was complete leaves it - the stop and the pause kept past the session's
        // end - and as the next session's claim marks it.
        var at = DateTimeOffset.UnixEpoch;
        var left = harness.OrchestrationStore.ReadFlow(layout)! with { Pause = new FlowPauseRecord("command", true, at, [], at), StoppingSince = at, Starting = true };
        harness.OrchestrationStore.WriteFlow(layout, left);

        var taken = TakeUp(harness, layout, definition);
        var written = harness.OrchestrationStore.ReadFlow(layout)!;
        var reconciled = JsonSerializer.Serialize(left with { Next = [] }, JsonStateFile.Options);

        Assert.Equal(reconciled, JsonSerializer.Serialize(written, JsonStateFile.Options));
        Assert.Equal(reconciled, JsonSerializer.Serialize(taken.File, JsonStateFile.Options));
    }

    /// <summary>
    /// Every write of a start says the engine is starting - an answer weighed before its first drive, which is written at
    /// once, and the writes its start held alike - over what the session before left of its engine, here a complete pause
    /// and its stop, so a reader never takes those for this engine's own: <c>flow.json</c> says the start the whole while,
    /// and the first write once the start is over says what the engine does then.
    /// </summary>
    [Fact]
    public async Task EveryWriteOfAStart_SaysTheEngineIsStarting_OverWhatTheSessionBeforeLeft_UntilTheStartIsOver()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: pause
                question: what now?
                options: [stay, go]
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        // The session before ended with a complete pause and a stop once it was complete, both kept past its end.
        var at = DateTimeOffset.UnixEpoch;
        var left = harness.OrchestrationStore.ReadFlow(layout)! with { Pause = new FlowPauseRecord("command", true, at, [], at), StoppingSince = at };
        harness.OrchestrationStore.WriteFlow(layout, left);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var written = new List<(FlowChangeKind Kind, bool Starting)>();
        bool? markedBeforeTheDrive;

        using (again)
        {
            var told = new Intercepted(again, (kind, _, _, snapshot) => written.Add((kind, snapshot.Starting)));
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: told, resume: TakeUp(harness, layout, definition), runName: "r1");

            // The pause step's question owes nothing: its answer is weighed, and written, before the session is driven.
            Assert.True(coordinator.TryAnswer("q1", "go", null, out var problem), problem);
            Assert.NotEmpty(written);
            markedBeforeTheDrive = harness.OrchestrationStore.ReadFlow(layout)!.Starting;

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var resumedAt = written.FindIndex(write => write.Kind == FlowChangeKind.SessionBegan);

        Assert.True(markedBeforeTheDrive);
        Assert.InRange(resumedAt, 1, written.Count - 2);
        Assert.All(written[..(resumedAt + 1)], write => Assert.True(write.Starting));
        Assert.All(written[(resumedAt + 1)..], write => Assert.False(write.Starting));
        Assert.Null(harness.OrchestrationStore.ReadFlow(layout)!.Starting);
    }

    /// <summary>A workflow whose one reason step stops at its limit, asking a question its advisor recommends.</summary>
    private const string AskedAtItsLimit = """
        name: flow
        advisor:
          agent: advisor
          prompt: prompts/recommend.md
          tier: best
        steps:
          - name: asker
            type: reason
            prompt: work.md
            outputs: work.json
        """;

    /// <summary>
    /// The run of <see cref="AskedAtItsLimit"/> as an engine left it that crashed while its advisor sought <c>q1</c>'s
    /// recommendation - <paramref name="state"/> and <paramref name="why"/> written over it where given, as a stop or a
    /// pause leaves it - and taken up for the next session.
    /// </summary>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, WorkflowDefinition Definition)> CrashedWhileSeekingAsync(string directory, string? state = null, string? why = null)
    {
        var definition = Parse(AskedAtItsLimit);
        var first = new HeldAdvisor();
        var (harness, layout, records) = Records("r1", directory, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns")), new RunnerFacts(), records: records, advisor: first);
            _ = coordinator.RunAsync(Token);
            await first.Begun.Task.WaitAsync(Bound, Token);
        }

        if (state is not null)
        {
            var file = JsonNode.Parse(File.ReadAllText(layout.QuestionsFile))!;
            file["questions"]![0]!["recommendation"] = new JsonObject { ["state"] = state, ["why"] = why };
            File.WriteAllText(layout.QuestionsFile, file.ToJsonString());
        }

        return (harness, layout, definition);
    }

    /// <summary>
    /// A start that writes nothing after it - a resume beside a question a stop left owing its recommendation, which it
    /// seeks and then waits on, its advisor running - ends with a write of its own: every write the start held says the
    /// engine is starting, and its last, made once the hold is made, the advice sought and what waited for it weighed, says
    /// it is not - so the run's state says the engine runs all the while the advisor does, never that it is starting.
    /// </summary>
    [Fact]
    public async Task AStartThatWritesNothingAfterIt_EndsWithAWriteOfItsOwn_SoTheRunsStateNeverStaysStarting()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWhileSeekingAsync(temp.Path, "deferred", "the run was stopped while the advisor ran: the recommendation is sought when the run is resumed with this question still open");
        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumed = new HeldAdvisor();

        using (again)
        {
            var watched = new PassWatched(again);
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched, runName: "r1", advisor: resumed);
            var session = coordinator.RunAsync(Token);

            // The loop's first wait - on the advisor, which nothing else ends - with the advice asked.
            await watched.Flushed.Task.WaitAsync(Bound, Token);
            await resumed.Begun.Task.WaitAsync(Bound, Token);

            var written = watched.Written;

            Assert.Equal((FlowChangeKind.StartEnded, false), written[^1]);
            Assert.All(written[..^1], write => Assert.True(write.Starting));
            Assert.Null(harness.OrchestrationStore.ReadFlow(layout)!.Starting);
            Assert.Equal("sought", harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation!.State);

            coordinator.RequestStop();
            Assert.Equal(FlowRunStatus.Stopped, (await session.WaitAsync(Bound, Token)).Status);
        }
    }

    /// <summary>
    /// A pause asked as a session starts - before the start has sought the recommendation an open question owes - is one
    /// the start refuses an answer handed to it over, as a stop is: the answer that waited for that advice is refused
    /// naming the pause, which defers the advice, its why kept with what it is settled with; and no write of the start says
    /// the engine is starting, for the one rule that decides what an answer handed to the start meets decides what the
    /// run's state says it does - so a reader never names that answer taken now.
    /// </summary>
    [Fact]
    public async Task APauseAskedAsAStartBegins_RefusesTheAnswerThatWaitedForItsAdvice_AndNoWriteOfTheStartSaysStarting()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWhileSeekingAsync(temp.Path);
        var (_, _, again) = Records("r1", temp.Path, definition);
        var answering = new AnsweringAdvisor("more");
        FlowWeighed weighed;

        using (again)
        {
            var watched = new PassWatched(again);
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched, runName: "r1", advisor: answering);

            // Handed over as the session begins, the answer waits for the recommendation the start seeks; then a pause is asked.
            var handed = coordinator.WeighHandedOver("q1", "retry", null, "answer-orchestrator", "e1");

            Assert.False(handed.IsCompleted);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            weighed = await handed.WaitAsync(Bound, Token);
            Assert.All(watched.Written, write => Assert.False(write.Starting));
        }

        var why = "question 'q1' of run 'r1' still owes the recommendation it is answered with, so nothing was answered - the run seeks it once its pause is complete; "
            + "answer with answer-orchestrator r1 <answer> --question q1 then, and answer-orchestrator r1 abort --question q1 is taken now";
        var questions = harness.OrchestrationStore.ReadFlowQuestions(layout)!;
        var refused = Assert.Single(questions.Refused!);

        Assert.Equal(new FlowWeighed(FlowHandedOver.Refused, why), weighed);
        Assert.Equal(("e1", "q1", why), (refused.Inbox, refused.Question, refused.Why));

        // The pause, once complete, sought the recommendation the answer was refused over.
        Assert.Equal(("given", "more"), (questions.Open.Single().Recommendation!.State, questions.Open.Single().Recommendation!.Answer));
    }

    /// <summary>
    /// A pause asked while a resume's start is under way - its writes held, here as it completes the attempts a crash cut
    /// off - takes the start's mark back from the run's state at once, the claim's among it, for from that moment the start
    /// refuses what it is handed for the advice it would have sought: the run's state says the engine is not starting from
    /// then on, and no write the start held from before the pause says it is once the hold is made.
    /// </summary>
    [Fact]
    public async Task APauseAskedWhileAStartIsUnderWay_TakesItsMarkBackAtOnce_AndNoWriteItHeldSaysStartingAfter()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, new Runner().Hold("one").Hold("two"), new RunnerFacts(), records: watched);
            _ = coordinator.RunAsync(Token);

            // The crash, with both steps running.
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2).WaitAsync(Bound, Token);
        }

        // The next session's claim marks the run's state as its start.
        harness.OrchestrationStore.WriteFlow(layout, harness.OrchestrationStore.ReadFlow(layout)! with { Starting = true });

        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowCoordinator? resumed = null;
        bool? markedAsThePauseWasAsked = true;
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestPause("command");
            markedAsThePauseWasAsked = harness.OrchestrationStore.ReadFlow(layout)!.Starting;
        });

        using (again)
        {
            var watched = new PassWatched(again);
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched, runName: "r1", streamAccount: account);

            Assert.Equal(FlowRunStatus.Paused, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // The first cut attempt's own record was held before the pause was asked, and is written after it.
            Assert.Equal(2, account.Asked);
            Assert.Contains((FlowChangeKind.Step, false), watched.Written);
            Assert.All(watched.Written, write => Assert.False(write.Starting));
        }

        Assert.Null(markedAsThePauseWasAsked);
        Assert.Null(harness.OrchestrationStore.ReadFlow(layout)!.Starting);
    }

    /// <summary>A run of two machine steps that a crash ended with both running, and the next session's claim of its state: what each test of a start that takes a stop or a pause resumes.</summary>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, WorkflowDefinition Definition)> CrashedWithBothRunningAsync(TempDirectory temp)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, new Runner().Hold("one").Hold("two"), new RunnerFacts(), records: watched);
            _ = coordinator.RunAsync(Token);

            // The crash, with both steps running.
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2).WaitAsync(Bound, Token);
        }

        // The next session's claim marks the run's state as its start.
        harness.OrchestrationStore.WriteFlow(layout, harness.OrchestrationStore.ReadFlow(layout)! with { Starting = true });
        return (harness, layout, definition);
    }

    /// <summary>
    /// A stop or a pause asked while a resume's start is under way - its writes held, here as it completes the attempts a crash
    /// cut off - is what the start stands on from that moment, in the run's state at once and in every write the session
    /// makes after it, a write the start held from before it among them: the stop applied at the moment it was asked, or the
    /// pause asked then, which the loop begins at that moment - so no write says the engine starting, nor running with no
    /// stop and no pause, while the start refuses what it is handed for the advice it would have sought.
    /// </summary>
    /// <param name="stop">Whether a stop is asked; else a pause.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopOrAPauseAskedWhileAStartIsUnderWay_IsSaidByEveryWriteFromThen_ItsHeldOnesAmongThem(bool stop)
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWithBothRunningAsync(temp);
        var (_, _, again) = Records("r1", temp.Path, definition);
        var clock = new ManualClock();
        var asked = clock.GetUtcNow();
        FlowCoordinator? resumed = null;
        FlowFile? stood = null;

        // Asked as the second cut attempt is completed, the first's record held already; the clock moves on after it.
        var account = new AskingAtTheSecondCut(() =>
        {
            if (stop)
            {
                resumed!.RequestStop();
            }
            else
            {
                resumed!.RequestPause("command");
            }

            stood = harness.OrchestrationStore.ReadFlow(layout);
            clock.Advance(TimeSpan.FromMinutes(1));
        });

        using (again)
        {
            var kept = new Standings(again);
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: kept, runName: "r1", streamAccount: account);

            Assert.Equal(stop ? FlowRunStatus.Stopped : FlowRunStatus.Paused, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(2, account.Asked);

            // The first cut attempt's own record was held before the ask, and is written after it; every write says the
            // standing, at the moment it was asked.
            Assert.Contains(kept.Written, write => write.Kind == FlowChangeKind.Step);
            Assert.All(kept.Written, write => Assert.Equal(
                (false, stop ? asked : (DateTimeOffset?)null, stop ? null : asked),
                (write.Starting, write.StoppingSince, write.Pause?.At)));
        }

        // The state said it as it was asked, before anything the start held was written.
        Assert.Equal(
            ((bool?)null, stop ? asked : (DateTimeOffset?)null, stop ? null : "command", stop ? null : asked),
            (stood!.Starting, stood.StoppingSince, stood.Pause?.Cause, stood.Pause?.At));
    }

    /// <summary>
    /// A stop asked once a start has made what it held - each held write saying the engine starting, its own end not written
    /// yet - is what the engine stands on in the run's state at once: the state may still say starting, which the start no
    /// longer is, so the stop is written over it then, never left until the start's end.
    /// </summary>
    [Fact]
    public async Task AStopAskedAfterAStartMadeWhatItHeld_BeforeItsOwnEnd_IsInTheStateAtOnce()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWithBothRunningAsync(temp);
        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowCoordinator? resumed = null;
        FlowFile? stood = null;

        using (again)
        {
            var kept = new Standings(again);

            // Asked once the first held write saying the engine starting is made, from inside the making of the hold.
            kept.AfterAWrite = (kind, starting) =>
            {
                if (starting && stood is null)
                {
                    resumed!.RequestStop();
                    stood = harness.OrchestrationStore.ReadFlow(layout);
                }
            };

            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Stopped, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // The hold said starting until the stop, and nothing after it did.
            var written = kept.Written;
            var first = written.FindIndex(write => write.Starting);
            Assert.True(first >= 0);
            Assert.All(written.Skip(first + 1), write => Assert.Equal((false, true), (write.Starting, write.StoppingSince is not null)));
            Assert.Contains(written, write => write.Kind == FlowChangeKind.StartEnded);
        }

        Assert.Equal(((bool?)null, true), (stood!.Starting, stood.StoppingSince is not null));
    }

    /// <summary>
    /// A stop asked of an engine between two of its sessions - before the next one's start is under way, as a session's token
    /// already ended asks it as the session is driven - is what that start stands on from its beginning: the run's state says
    /// the stop at once, before anything the start holds is written, and every write of the session says it at that moment.
    /// </summary>
    [Fact]
    public async Task AStopAskedBeforeASessionsStartIsUnderWay_IsWhatThatStartStandsOn_AtOnce()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new ManualClock();

        using (records)
        {
            var kept = new Standings(records, () => harness.OrchestrationStore.ReadFlow(layout));
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Empty(kept.Stood);

            // Between the sessions: the stop is asked, and the next session is driven a while after.
            coordinator.RequestStop();
            Assert.Empty(kept.Stood);
            clock.Advance(TimeSpan.FromMinutes(1));
            var driven = clock.GetUtcNow();
            var before = kept.Written.Count;

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // The state said the stop as the start began, before the session's first write.
            var stood = Assert.Single(kept.Stood);
            Assert.Equal((before, (bool?)null, (DateTimeOffset?)driven), (stood.Writes, stood.Flow.Starting, stood.Flow.StoppingSince));
            Assert.All(kept.Written.Skip(before), write => Assert.Equal((false, (DateTimeOffset?)driven), (write.Starting, write.StoppingSince)));
        }
    }

    /// <summary>
    /// What a session's start stood on is that session's, let go as the session ends: a session its token ends once its
    /// start is over, the pause that start took still to be carried out - the run's state saying it begun and not complete
    /// - leaves no standing behind it, so a stop asked of the engine between that session and the next writes nothing, as it
    /// writes nothing where no earlier start took a standing, and the next session's start stands on the stop from the moment
    /// it begins, alike.
    /// </summary>
    /// <param name="earlier">Whether the first session's start took a pause.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStopAskedBetweenSessions_WritesTheSame_WhetherOrNotAnEarlierStartTookAStanding(bool earlier)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var store = harness.OrchestrationStore;
        var clock = new ManualClock();
        var asked = clock.GetUtcNow();

        using (records)
        {
            var kept = new Standings(records, () => store.ReadFlow(layout));
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: kept, runName: "r1");
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

            // The session's token ends it as its start's own end is written, before its loop takes anything up.
            kept.AfterAWrite = (kind, _) =>
            {
                if (kind == FlowChangeKind.StartEnded)
                {
                    ending.Cancel();
                }
            };

            if (earlier)
            {
                coordinator.RequestPause("command");
            }

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.RunAsync(ending.Token).WaitAsync(Bound, Token));
            kept.AfterAWrite = null;

            var left = store.ReadFlow(layout)!;
            Assert.Equal((earlier ? "command" : null, earlier ? asked : (DateTimeOffset?)null, (DateTimeOffset?)null), (left.Pause?.Cause, left.Pause?.At, left.Pause?.CompletedAt));

            // Between the sessions, a while after the first ended: the stop is asked, and stands on nothing yet.
            clock.Advance(TimeSpan.FromMinutes(1));
            var before = (kept.Stood.Count, kept.Written.Count);
            coordinator.RequestStop();

            Assert.Equal(before, (kept.Stood.Count, kept.Written.Count));
            Assert.Null(store.ReadFlow(layout)!.StoppingSince);

            // The next session's start stands on it from the moment it begins.
            clock.Advance(TimeSpan.FromMinutes(1));
            var driven = clock.GetUtcNow();

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            var stood = Assert.Single(kept.Stood.Skip(before.Item1));
            Assert.Equal((before.Item2, (DateTimeOffset?)driven), (stood.Writes, stood.Flow.StoppingSince));
            Assert.All(kept.Written.Skip(before.Item2), write => Assert.Equal((DateTimeOffset?)driven, write.StoppingSince));
        }
    }

    /// <summary>
    /// A start that takes a stop and then never goes on - a defect ends it before its hold is made - writes nothing of
    /// itself: what its standing wrote at once over the run's state and its questions - the stop applied, and the question
    /// the crashed session left sought deferred as the start defers it - is put back as the claim found them.
    /// </summary>
    [Fact]
    public async Task AStartThatTookAStopAndNeverWentOn_PutsBackWhatItsStandingWroteOver()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: asker
                type: reason
                prompt: work.md
                outputs: work.json
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var advisor = new HeldAdvisor();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var store = harness.OrchestrationStore;

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns")).Hold("one").Hold("two"), new RunnerFacts(), records: watched, advisor: advisor);
            _ = coordinator.RunAsync(Token);

            // The crash, while the advisor seeks q1 and both machine steps run.
            await advisor.Begun.Task.WaitAsync(Bound, Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2).WaitAsync(Bound, Token);
        }

        // The next session's claim marks the run's state as its start.
        store.WriteFlow(layout, store.ReadFlow(layout)! with { Starting = true });
        var left = (store.ReadFlow(layout)!.StoppingSince, store.ReadFlowQuestions(layout)!.Of("q1")!.Recommendation);
        Assert.Equal("sought", left.Recommendation!.State);

        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowCoordinator? resumed = null;
        (DateTimeOffset? StoppingSince, FlowRecommendation? Recommendation)? stood = null;

        // The stop is asked as the second cut attempt is completed, and a defect ends the start there.
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestStop();
            stood = (store.ReadFlow(layout)!.StoppingSince, store.ReadFlowQuestions(layout)!.Of("q1")!.Recommendation);
            throw new InvalidOperationException("a defect of the test's");
        });

        using (again)
        {
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, runName: "r1", streamAccount: account, advisor: new HeldAdvisor());

            Assert.Equal("a defect of the test's", (await Assert.ThrowsAsync<InvalidOperationException>(() => resumed.RunAsync(Token).WaitAsync(Bound, Token))).Message);
        }

        // The standing was written at once, and put back as the start ended.
        Assert.Equal((true, FlowRecommendation.Withheld), (stood!.Value.StoppingSince is not null, stood.Value.Recommendation));
        Assert.Equal(left, (store.ReadFlow(layout)!.StoppingSince, store.ReadFlowQuestions(layout)!.Of("q1")!.Recommendation));
    }

    /// <summary>
    /// A start that never goes on - refused, for nothing of the run can run until its question, its advice sought already, is
    /// answered - stands for nothing once it has ended: a pause or a stop asked of its engine after that, while its caller
    /// still holds it bound - a poll under way, an interrupt or the session's token, until its drive ends - writes nothing
    /// over the run's state, which keeps the complete pause the session before left and says no stop, whether it is asked
    /// as the session's end is still under way, before its drive lets go of anything, or once the drive has returned; and
    /// where the start took a pause as it began, a stop asked as that standing is put back - from inside the putting back,
    /// before anything else of the start's end - stands for nothing either. So the status, the pause command and the next
    /// resume read the pause the run was left in, never one no engine will carry out.
    /// </summary>
    /// <param name="askedOfTheStart">Whether a pause was asked of the start as it began, its standing put back as the start ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStartThatNeverWentOn_StandsForNothingOnceItHasEnded(bool askedOfTheStart)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var store = harness.OrchestrationStore;

        using (records)
        {
            var first = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records, runName: "r1");
            Assert.Equal(FlowRunStatus.Paused, (await first.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        // The session before left the run by a safe pause, complete with its handoff, and q1's advice sought already; the
        // next session's claim marks the run's state as its start.
        var at = new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
        store.WriteFlow(layout, store.ReadFlow(layout)! with { Pause = new FlowPauseRecord("interrupt", false, at, ["holding"], at), StoppingSince = null, Starting = true });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var kept = new Standings(again, () => store.ReadFlow(layout));
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: kept, runName: "r1");

            if (askedOfTheStart)
            {
                resumed.RequestPause("command");
                kept.AfterPuttingBack = resumed.RequestStop;
            }

            // Asked once the start has ended, as the session's end is still under way - before the drive lets go of what
            // the start stood on, where a start that stood on nothing has nothing to let go of.
            var asked = 0;
            resumed.BeforeTheDriveEnds = () =>
            {
                resumed.RequestPause("command");
                resumed.RequestStop();
                asked++;
            };

            var refused = await Assert.ThrowsAsync<HarnessException>(() => resumed.RunAsync(Token).WaitAsync(Bound, Token));
            Assert.Equal((HarnessExit.Refused, "nothing of this run can run until the question of step 'holding' is answered; answer-orchestrator answers it"), (refused.ExitCode, refused.Message));
            Assert.Equal(1, asked);

            // Asked once the start has ended, as the engine's caller still holds it bound.
            resumed.RequestPause("command");
            resumed.RequestStop();

            // Only the pause asked as the start began stood, and nothing after the start's end did.
            string[] stood = askedOfTheStart ? ["command"] : [];
            Assert.Equal(stood, kept.Stood.Select(standing => standing.Flow.Pause!.Cause));
            Assert.Empty(kept.Written);
        }

        var flow = store.ReadFlow(layout)!;
        Assert.Equal(
            ((DateTimeOffset?)null, "interrupt", false, at, (DateTimeOffset?)at),
            (flow.StoppingSince, flow.Pause!.Cause, flow.Pause.All, flow.Pause.At, flow.Pause.CompletedAt));
        Assert.Equal(["holding"], flow.Pause.Handoffs);
    }

    /// <summary>
    /// A stop the loop applies before its asker has taken what the start stands on - the asker held between its ask and its
    /// taking, here until the session has ended - stands from the moment the loop takes it, which the loop applies and every
    /// write says: the start took a pause as it began, and no write from the stop's own on says that pause beside the stop,
    /// nor does the asker's taking, after the session, write another moment over it. So the run is left stopped as its
    /// events say, its <c>stoppingSince</c> the stop's own event's time, with no pause.
    /// </summary>
    [Fact]
    public async Task AStopTheLoopAppliesBeforeItsAskerTakesTheStanding_StandsFromTheLoopsMoment_WithNoPauseBesideIt()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWithBothRunningAsync(temp);
        var store = harness.OrchestrationStore;
        var clock = new ManualClock();
        var asked = clock.GetUtcNow();
        FlowCoordinator? resumed = null;
        Task? stopping = null;
        using var atTheStanding = new SemaphoreSlim(0);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // As the second cut attempt is completed: the pause asked of the start, which stands on it at once, then the stop,
        // asked from another thread, its asker held once it has asked.
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestPause("command");
            stopping = Task.Run(resumed.RequestStop, Token);
            Assert.True(atTheStanding.Wait(Bound, Token));
        });

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var kept = new Standings(again);
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: kept, runName: "r1", streamAccount: account);

            // The asker takes the standing only once the session has ended, the clock moved on.
            resumed.BeforeTheStopStands = () =>
            {
                _ = atTheStanding.Release();
                Assert.True(ended.Task.Wait(Bound, Token));
                clock.Advance(TimeSpan.FromMinutes(1));
            };

            Assert.Equal(FlowRunStatus.Stopped, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            ended.SetResult();
            await stopping!.WaitAsync(Bound, Token);

            // The stop's own record on, every write says the stop at the moment the loop took it, and no pause.
            var written = kept.Written;
            var stop = written.FindIndex(write => write.Kind == FlowChangeKind.StopApplied);
            Assert.True(stop >= 0);
            Assert.All(written.Skip(stop), write => Assert.Equal(((DateTimeOffset?)asked, (FlowPauseRecord?)null), (write.StoppingSince, write.Pause)));
        }

        var flow = store.ReadFlow(layout)!;
        var applied = Assert.Single(FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events, read => read.Kind == FlowEvent.KindOf(FlowChangeKind.StopApplied));
        Assert.Equal((nameof(FlowRunStatus.Stopped), (DateTimeOffset?)applied.At, (FlowPauseRecord?)null), (flow.Status, flow.StoppingSince, flow.Pause));
        Assert.Equal(asked, applied.At);
    }

    /// <summary>
    /// Every event of a run names the run's session it belongs to, one more for each session its engines drive: what is
    /// written after a session's end and before the next's - an answer given between them - is the ended session's, and what
    /// an engine writes before it drives its first session - an answer it takes as it begins - is that session's; a later
    /// engine counts on from the sessions the run's events tell of.
    /// </summary>
    [Fact]
    public async Task ARunsEvents_NameTheSessionEachBelongsTo()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: pause
                question: what first?
                options: [stay, go]
              - name: second
                type: pause
                question: what second?
                options: [stay, go]
                dependsOn: [first]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        int written;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records, runName: "r1");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.True(coordinator.TryAnswer("q1", "go", out var none), none);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            written = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events.Count;
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, runName: "r1");

            Assert.True(resumed.TryAnswer("q2", "go", out var none), none);
            Assert.Equal(FlowRunStatus.Done, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var events = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events;
        var sessions = events.Select(read => read.Session ?? 0).ToArray();
        var firstEnd = events.ToList().FindIndex(read => read.Kind == FlowEvent.KindOf(FlowChangeKind.SessionEnded));

        // In order, each session's events together: the first engine's two sessions, then the resume's.
        Assert.Equal(sessions.Order(), sessions);
        Assert.Equal([1, 2, 3], sessions.Distinct());

        // What the answer between the first engine's sessions wrote is the first's; what the resume wrote as it took its own
        // answer, before it drove its session, the third's.
        var between = events.ToList().FindIndex(read => read.Detail == "'q1' answered 'go'");
        var taken = events.ToList().FindIndex(read => read.Detail == "'q2' answered 'go'");
        Assert.InRange(between, firstEnd + 1, written - 1);
        Assert.All(sessions[(firstEnd + 1)..(between + 1)], session => Assert.Equal(1, session));
        Assert.Equal(2, sessions[between + 1]);
        Assert.Equal(2, sessions[written - 1]);
        Assert.InRange(taken, written, events.Count - 1);
        Assert.All(sessions[written..], session => Assert.Equal(3, session));
        Assert.Equal(FlowEvent.KindOf(FlowChangeKind.SessionBegan), events.Skip(taken).First(read => read.Kind is "sessionBegan" or "resumed").Kind);
    }

    /// <summary>
    /// A crash leaves no last record, and the resume's start writes what it takes up - the attempts the crash cut off, run
    /// again - before it records that it began: the run's report counts its pause from the crashed session's last event to
    /// the resume's first, the hour between them, never the instant before the record of the resume's beginning.
    /// </summary>
    [Fact]
    public async Task AfterACrash_TheReportsPause_RunsToTheResumesFirstEvent()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, new Runner().Hold("one").Hold("two"), new RunnerFacts(), clock, records: watched);
            _ = coordinator.RunAsync(Token);

            // The crash, with both steps running.
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2).WaitAsync(Bound, Token);
        }

        clock.Advance(TimeSpan.FromHours(1));

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var kept = new Standings(again);
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Done, (await resumed.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            // The resume's first write is a step's, before the record of its beginning.
            Assert.Equal(FlowChangeKind.Step, kept.Written[0].Kind);
        }

        var events = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events;
        var run = FlowRunReport.Of(new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, Events: events))["theRun"]!;

        Assert.Equal((2, 3600.0), (run["sessions"]!.GetValue<int>(), run["pausedSeconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// An abort a session's start takes - the command's own answer, given as the session begins - is the stop that start
    /// applies before anything else, and it seeks no advice after it: the run's state says the engine is stopping from the
    /// abort's own record on, at the moment it was taken, never that it is starting, and an answer handed to the start
    /// meanwhile, to the question still owing its recommendation, is refused naming the resume once the engine has gone -
    /// the step that state names - never the resume this session itself is. No advisor is started.
    /// </summary>
    [Fact]
    public async Task AnAbortAStartTakes_SaysStoppingFromItsOwnRecord_AndAnAnswerHandedMeanwhileIsRefusedNamingTheResumeOnceGone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: asker
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var first = new HeldAdvisor();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns")), new RunnerFacts(), records: records, advisor: first);
            _ = coordinator.RunAsync(Token);
            await first.Begun.Task.WaitAsync(Bound, Token);

            // The crash, while the advisor runs: the question is written marked sought.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var clock = new ManualClock();
        var abortedAt = clock.GetUtcNow();
        var resumed = new HeldAdvisor();
        var written = new List<(FlowChangeKind Kind, DateTimeOffset? StoppingSince, bool Starting)>();
        FlowHandedOver handed;

        using (again)
        {
            var told = new Intercepted(again, (kind, _, _, snapshot) => written.Add((kind, snapshot.StoppingSince, snapshot.Starting)));
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: told, resume: TakeUp(harness, layout, definition), runName: "r1", advisor: resumed);

            Assert.True(coordinator.TryAnswer("q1", "abort", null, out var none));
            Assert.Null(none);

            // The session is driven a while after: the stop it applies is the one taken then.
            clock.Advance(TimeSpan.FromMinutes(1));
            var offered = coordinator.OfferAnswerAsync("q1", "retry", inbox: "e1");

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            handed = (await offered.WaitAsync(Bound, Token)).How;
        }

        var refused = Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Refused!);

        Assert.Equal(FlowHandedOver.Refused, handed);
        Assert.Equal(
            ("e1", "question 'q1' of run 'r1' still owes the recommendation it is answered with, so nothing was answered - the stop under way seeks none, and resume-orchestrator r1 seeks it first once the engine has gone; "
                + "answer with answer-orchestrator r1 <answer> --question q1 then, and answer-orchestrator r1 abort --question q1 is taken now"),
            (refused.Inbox, refused.Why));

        // Every write of the session - the abort's own first - says the one stop, taken with the abort, and none says the
        // engine is starting.
        Assert.Contains(written, write => write.Kind == FlowChangeKind.StopApplied);
        Assert.All(written, write => Assert.Equal(((DateTimeOffset?)abortedAt, false), (write.StoppingSince, write.Starting)));
        Assert.Empty(resumed.Asked);
    }

    /// <summary>
    /// The skills a reason step's agent was given are the step's own record's - each once, with the place it was found,
    /// its file, both digests and where its folder was put, in <c>step.json</c> and <c>flow.json</c> alike - and a resume
    /// takes them up with the record, so what the next session writes still names them.
    /// </summary>
    [Fact]
    public async Task TheSkillsAStepWasGiven_AreItsRecords_AndAResumeKeepsThem()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
            """);
        var review = new DssHarness.Core.Agents.AgentSkill("review", ".harness-config/skills", "/repo/.harness-config/skills/review/SKILL.md", "digest one", "folder one", "/work/a1/skills/review");
        var plan = new DssHarness.Core.Agents.AgentSkill("plan", ".claude/skills", "/repo/.claude/skills/plan/SKILL.md", "digest two", "folder two", "/work/a1/skills/plan");
        var runner = new Runner()
            .On("think", _ => FlowStepResult.Ended(passed: true, 0) with { Skills = [review, plan, review] })
            .Hold("after");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("after").WaitAsync(Bound, Token);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal([review, plan], harness.OrchestrationStore.ReadStepRecord(layout.AgentStepRecordFile("a1", "think"))!.Skills!);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps;

        Assert.Equal([review, plan], steps.Single(step => step.Instance == "think").Skills!);
        Assert.Null(steps.Single(step => step.Instance == "after").Skills);
        Assert.Equal([review, plan], harness.OrchestrationStore.ReadStepRecord(layout.AgentStepRecordFile("a1", "think"))!.Skills!);
    }

    /// <summary>What a crash cut off is taken up: it runs again as a new attempt, and the engine writes the handoff its agent never gave - for the next attempt is told what the cut-off one had done.</summary>
    [Fact]
    public async Task WhatACrashCutOff_RunsAgainWithAHandoffTheEngineWrites()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new Runner().Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("think");

            // The crash: the engine's process ended, and its records stand as its last whole writes left them.
        }

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal("Running", taken.File.Steps.Single(step => step.Instance == "think").State);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(2, coordinator.Instances["think"].Attempt);
        }

        Assert.Equal("Written by the engine: the engine's process ended.", next.Given[2]);
    }

    /// <summary>
    /// A stop asked between sessions - abort answered with no engine running the run - ends the session it begins where
    /// the run stands, stopped, as a stop in a session ends it: what a pause stopped stays stopped with the agent's own
    /// account, its attempt as it was, no handoff of the engine's in its place, the abort's question open again - and the
    /// session after it goes on with all of it.
    /// </summary>
    [Fact]
    public async Task AStopAskedBetweenSessions_EndsWhereTheRunStands_NothingRunAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: asker
                type: pause
                question: which way?
                options: [left, right]
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var first = new Runner().HandsOff("think", "what the agent did").Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await first.StartedAsync("think").WaitAsync(Bound, Token);
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1).WaitAsync(Bound, Token);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        var thinkBefore = File.ReadAllText(layout.StepRecordFile("think"));
        var aborted = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, aborted, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "abort", out var problem), problem);

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Stopped, end.Status);
            Assert.Empty(aborted.Started);
            Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["think"].State);
            Assert.Equal(1, coordinator.Instances["think"].Attempt);
            Assert.Equal(new FlowHandoff("what the agent did", "agent"), coordinator.Instances["think"].Handoff);
            Assert.Equal(["q1"], coordinator.OpenQuestions.Select(question => question.Id));
        }

        Assert.Equal(thinkBefore, File.ReadAllText(layout.StepRecordFile("think")));

        var next = new Runner();
        var (_, _, last) = Records("r1", temp.Path, definition);

        using (last)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: last);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal(["think"], next.Started);
        Assert.Equal("what the agent did", next.Given[2]);
    }

    /// <summary>
    /// An agent's account an attempt still holds - an earlier pause wrote it, and no prompt holds it yet - is never
    /// written over by the engine: not by a later pause whose turn gives none, and not by the resume after a crash.
    /// Each next attempt is given the agent's account as it wrote it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAgentsAccountNoPromptHoldsYet_IsNeverWrittenOverByTheEngine(bool pausedAgain)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        const string account = "what the agent did:\n- read the parser\n";
        var first = new Runner().HandsOff("think", account).Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await first.StartedAsync("think").WaitAsync(Bound, Token);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        // The next attempt starts with the account, and is cut off before its prompt holds it - by a pause whose turn
        // gives no account, or by a crash.
        var second = new Runner().Hold("think");
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, second, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var session = coordinator.RunAsync(Token);
            await second.StartedAsync("think", 2).WaitAsync(Bound, Token);

            Assert.Equal(account, second.Given[2]);

            if (pausedAgain)
            {
                coordinator.RequestPause("command");
                var paused = await session.WaitAsync(Bound, Token);

                Assert.Equal(FlowRunStatus.Paused, paused.Status);
                Assert.Empty(paused.Pause!.Handoffs);
                Assert.Equal(new FlowHandoff(account, "agent"), coordinator.Instances["think"].Handoff);
            }
        }

        Assert.Equal(account + "\n", File.ReadAllText(layout.HandoffFile("a1", "think")));

        var third = new Runner();
        var (_, _, last) = Records("r1", temp.Path, definition);

        using (last)
        {
            var coordinator = TestAdvice.Coordinator(definition, third, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: last);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal(account, third.Given[3]);
    }

    /// <summary>The index is reconciled against the step's own record - written first, so the truth where the two differ - and a step directory the index does not name is adopted.</summary>
    [Fact]
    public async Task TheIndexIsReconciledAgainstTheStepsOwnRecords_AndAdoptsWhatOnlyADirectoryNames()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            await coordinator.RunAsync(TestContext.Current.CancellationToken);
        }

        // The index is made to say less than the step's own record does, as a crash between the two writes would:
        // the step ended, its own record says so, and the index was never written over it.
        var file = harness.OrchestrationStore.ReadFlow(layout)!;
        var lying = file with
        {
            Steps = [.. file.Steps.Select(step => step.Instance == "two" ? step with { State = "NotStarted", FinishedAt = null } : step)],
        };
        harness.OrchestrationStore.WriteFlow(layout, lying);

        // A step directory the index does not name, holding a record of its own.
        var orphan = layout.StepRecordFile("extra");
        harness.FileSystem.CreateDirectory(Path.GetDirectoryName(orphan)!);
        harness.OrchestrationStore.WriteStepRecord(orphan, new FlowStepRecord("extra", "extra", false, "Done", 1, 1, [], []));

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(["two"], taken.Differing);
        Assert.Equal(["extra"], taken.Adopted);
        Assert.Equal(["one", "two", "extra"], taken.File.Steps.Select(step => step.Instance));

        var written = harness.OrchestrationStore.ReadFlow(layout);

        Assert.NotNull(written);
        Assert.Equal(["one", "two", "extra"], written.Steps.Select(step => step.Instance));
        Assert.Equal("Done", written.Steps.Single(step => step.Instance == "two").State);
    }

    /// <summary>
    /// The index's own order is kept - the order the run made its steps - never sorted again: <c>b+10</c> stays after
    /// <c>b+2</c> where the run made it so, and what the index never named goes after all it did.
    /// </summary>
    [Fact]
    public async Task TheIndexsOwnOrderIsKept_NeverSortedAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: z
                type: orient
              - name: a
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        var file = harness.OrchestrationStore.ReadFlow(layout)!;
        harness.OrchestrationStore.WriteFlow(layout, file with { Steps = [.. file.Steps.OrderByDescending(step => step.Instance, StringComparer.Ordinal)] });

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(["z", "a"], taken.File.Steps.Select(step => step.Instance));
        Assert.Equal(["z", "a"], harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => step.Instance));
    }

    /// <summary>
    /// A step's own record is taken whole wherever it says anything the index does not - not only its state, attempt,
    /// exit, question or output: a crash after a handler was written owed, before the index was, leaves the five equal and
    /// the record ahead, and the record is the truth.
    /// </summary>
    [Fact]
    public async Task AStepsOwnRecordIsTakenWhole_WhereItSaysAnythingTheIndexDoesNot()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        // The crash's cut: the step's own record written with its handler owed and an answer it was given, the index not.
        var own = harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("one"))!;
        harness.OrchestrationStore.WriteStepRecord(layout.StepRecordFile("one"), own with { Handlers = [new FlowHandlerState("tidy", "owed")], Answers = [new FlowAnswerGiven("q1", "go")] });

        var taken = TakeUp(harness, layout, definition);
        var step = Assert.Single(taken.File.Steps);

        Assert.Equal(["one"], taken.Differing);
        Assert.Equal([new FlowHandlerState("tidy", "owed")], step.Handlers);
        Assert.Equal("go", Assert.Single(step.Answers).Answer);
    }

    /// <summary>
    /// The cut between the run's state and its status, and the one before the event: a resume reads neither the status
    /// nor the events, so it goes on from the state alone - its start taken from the state, never from the status a person
    /// reads - and the events go on numbered from their last whole line.
    /// </summary>
    [Fact]
    public async Task AResumeGoesOnFromTheStateAlone_WhereTheStatusOrTheLastEventIsMissing()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        var began = harness.OrchestrationStore.ReadFlow(layout)!.StartedAt;
        var (events, _) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);
        var lines = File.ReadAllLines(layout.EventsFile);

        File.Delete(layout.WorkflowStatusFile);
        File.WriteAllText(layout.EventsFile, string.Join("\n", lines[..^1]) + "\n");

        var taken = TakeUp(harness, layout, definition);
        var context = FlowRunContext.Resumed(definition, taken.File);

        Assert.Equal(began, context.StartedAt);
        Assert.Equal(FlowRunContext.DigestOf(definition), context.DefinitionDigest);

        using (var again = FlowEventLog.Open(harness.FileSystem, layout.EventsFile))
        {
            Assert.Equal(events.Count, again.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed).Seq);
        }
    }

    /// <summary>A step directory inside an agent's that the index does not name is adopted too, after every step the index named.</summary>
    [Fact]
    public async Task AStepRecordInsideAnAgentsDirectory_TheIndexMissed_IsAdopted()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        var inAgent = layout.AgentStepRecordFile("a1", "work");
        Directory.CreateDirectory(Path.GetDirectoryName(inAgent)!);
        harness.OrchestrationStore.WriteStepRecord(inAgent, new FlowStepRecord("work", "work", false, "Running", 1, 1, [], [], Type: "build", Agent: "a1"));

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(["work"], taken.Adopted);
        Assert.Equal(["one", "work"], taken.File.Steps.Select(step => step.Instance));
        Assert.Equal("a1", taken.File.Steps[1].Agent);
    }

    /// <summary>
    /// A run's questions, issues or affected tests missing are refused by name, never made again empty: a step waiting on a
    /// question would wait for ever, and a gate reading run.affectedTests would run none of the tests the run's work affects.
    /// </summary>
    [Theory]
    [InlineData("questions.json", "its questions and answers")]
    [InlineData("pre-existing-issues.json", "its pre-existing issues")]
    [InlineData(OrchestratorLayout.AffectedTestsFileName, "its affected tests")]
    public async Task ARunsQuestionsIssuesOrAffectedTestsMissing_AreRefusedByName(string missing, string what)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(TestContext.Current.CancellationToken);
        }

        var file = Path.Combine(layout.Directory, missing);
        File.Delete(file);

        var refused = Assert.Throws<HarnessException>(() => TakeUp(harness, layout, definition));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{file}' is not there, so run 'r1' holds no record of {what}", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(file));

        using (new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            // Opened over a run already made: nothing is created in the missing one's place.
        }

        Assert.False(File.Exists(file));
    }

    /// <summary>A record that names a handoff its directory does not hold is refused, naming the file: the engine never writes one of its own in the place of the agent's account.</summary>
    [Fact]
    public async Task ARecordNamingAHandoffItsDirectoryDoesNotHold_IsRefusedNamingTheFile()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner().Hold("think").HandsOff("think", "halfway through");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("think").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            coordinator.RequestPause("command");
            _ = await session.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }

        File.Delete(layout.HandoffFile("a1", "think"));

        var refused = Assert.Throws<HarnessException>(() => TakeUp(harness, layout, definition));

        Assert.Equal(
            $"step 'think' of run 'r1' holds a handoff written by the agent, and '{layout.HandoffFile("a1", "think")}' is not there. "
            + "Nothing was changed: a handoff is never written again in the place of one that was lost; put the file back to go on with the run, "
            + "or delete-orchestrator r1 ends it.",
            refused.Message);
    }

    /// <summary>
    /// A handoff's file a crash left beside a record that does not name it yet - the file is written first - is taken
    /// back: the agent's, or the engine's where its first line says the engine wrote it, and why.
    /// </summary>
    [Theory]
    [InlineData("what the agent said it was doing", "agent", null)]
    [InlineData("what the agent did:\n- read the parser\n", "agent", null)]
    [InlineData("Written by the engine: the run was stopped.\nAttempt 1 was cut off.", "engine", "the run was stopped")]
    public async Task AHandoffACrashLeftBesideItsRecord_IsTakenBack(string text, string by, string? why)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner().Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("think").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            // The crash, between the handoff's file and the record that would name it.
        }

        File.WriteAllText(layout.HandoffFile("a1", "think"), text + "\n");

        var taken = TakeUp(harness, layout, definition);
        var step = Assert.Single(taken.File.Steps);

        Assert.Equal(new FlowHandoffRecord(by, why), step.Handoff);
        Assert.Equal(text, taken.Handoffs["think"]);
    }

    /// <summary>A config whose entry now differs from the one the run began under is refused with a pointer to a new run.</summary>
    [Fact]
    public async Task AConfigWhoseEntryNowDiffersIsRefusedWithAPointerToANewRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            await coordinator.RunAsync(TestContext.Current.CancellationToken);
        }

        var changed = definition with { Steps = [.. definition.Steps, new WorkflowStep { Name = "added", Type = "orient" }] };
        var raised = Assert.Throws<HarnessException>(() => TakeUp(harness, layout, changed));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Equal(
            "workflow 'flow', as the repository's config declares it now, has changed since run 'r1' began, and a run goes on only under the definition it began with; "
            + "run-orchestrator flow starts a new run of it. Nothing of run 'r1' was changed.",
            raised.Message);
    }

    /// <summary>
    /// The help, the README and the architecture say what a resume compares, as the rule does: what the repository's
    /// entry and the run's frozen definition say, each as this build reads it - a run an earlier release began no change,
    /// a key retired since read and ignored, a key reshaped since read as this build reads the same words, and the digest
    /// <c>flow.json</c> holds kept as the record of what it began with.
    /// </summary>
    [Fact]
    public void TheHelpTheReadmeAndTheArchitecture_SayAResumeComparesWhatEachDefinitionSays()
    {
        var help = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators"));
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            $"the entry and the run's frozen {OrchestratorLayout.DefinitionFileName} are compared each as this build reads it, so a run an earlier release began, which wrote its definition its own way, "
                + "is no change, a key retired since that it froze is read and ignored, a key reshaped since is read in the shape it froze as this build reads the same words, "
                + "and the digest its flow.json holds stays the record of what it began with",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "What an earlier release kept that this build retired since - a key of the frozen definition that held a value, a Run(...) rule of the frozen definition, "
                + "and one of a remote workflow the run began with, read at the commit it recorded, or of its agents' files - is dropped, never refused, and said as a "
                + "warning by each session that goes on with the run.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "refused (13) too where what the repository's entry for it says changed since - the entry and the run's frozen definition compared each as this build reads it, so a run an earlier release began is no change -",
            readme,
            StringComparison.Ordinal);
        Assert.Contains($"(`{nameof(FlowResume)}.{nameof(FlowResume.RefuseAChangedDefinition)}` over `{nameof(FlowRunContext)}.{nameof(FlowRunContext.DigestOf)}`)", architecture, StringComparison.Ordinal);
        Assert.Contains($"(`{nameof(FrozenDefinition)}.{nameof(FrozenDefinition.Retired)}`: the advisor's `kinds`, the codebase graph's `maxFileBytes`)", architecture, StringComparison.Ordinal);
        Assert.Contains($"(`{nameof(FrozenDefinition)}.{nameof(FrozenDefinition.RetiredValues)}`: a step's `Run(...)` rule)", architecture, StringComparison.Ordinal);
        Assert.Contains($"(`{nameof(FrozenDefinition)}.{nameof(FrozenDefinition.Reshaped)}`: a sweep's `arms`, a test step's `filter`)", architecture, StringComparison.Ordinal);
        Assert.Contains($"each said by the session that reads it to go on (`{nameof(FrozenDefinition)}.{nameof(FrozenDefinition.Dropped)}`)", architecture, StringComparison.Ordinal);
        Assert.Contains($"(`{nameof(WorkflowRemoteResolution)}.{nameof(WorkflowRemoteResolution.BegunWith)}`, `{nameof(DefinitionReading)}.{nameof(DefinitionReading.Kept)}`)", architecture, StringComparison.Ordinal);
        Assert.Contains($"compared there (`{nameof(FlowResume)}.{nameof(FlowResume.Said)}`)", architecture, StringComparison.Ordinal);
    }

    /// <summary>The graph is rebuilt over the items and iterations the records name: a taken-up forEach holds each item's value, and what a finished item wrote is read by what comes after.</summary>
    [Fact]
    public async Task TheGraphIsRebuiltOverTheItemsTheRecordsName()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: round
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: work
                    type: reason
                    prompt: work.md
                    outputs: work.json
            """);
        var inputs = new Dictionary<string, string>();
        var runner = new Runner()
            .Hold("round[1].work")
            .On("plan", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": ["a", "b"]}""")));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), inputs: inputs, records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("round[0].work");
            runner.Complete("round[0].work");
            await runner.StartedAsync("round[1].work");

            // The crash, between one item's end and another's.
        }

        var taken = TakeUp(harness, layout, definition);
        var next = new Runner().On("work", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("{\"done\": \"" + run.Item.AsTemplateText() + "\"}")));
        var (_, _, again) = Records("r1", temp.Path, definition);

        string? lastOutput = null;

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                next,
                new RunnerFacts(),
                inputs: inputs,
                resume: taken,
                records: again);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round[0].work"].State);
            Assert.Equal(["b"], next.ItemsWorked);

            // The groups the resume took up end as they would have: each item, and the loop over them.
            Assert.Equal(
                [FlowInstanceState.Done, FlowInstanceState.Done, FlowInstanceState.Done],
                new[] { "round[0]", "round[1]", "round" }.Select(id => coordinator.Instances[id].State));
            lastOutput = coordinator.Instances["round[1].work"].Output?["done"]?.GetValue<string>();
        }

        Assert.Equal("b", lastOutput);
    }

    /// <summary>
    /// A hard stop is gone on from by a new engine from the records alone: what it stopped runs again as a new attempt -
    /// a reason step given the handoff the engine writes for it - and what never started runs as drawn.
    /// </summary>
    [Fact]
    public async Task AHardStop_IsGoneOnFrom_WhatItStoppedRunsAgain_AndWhatNeverStartedRunsAsDrawn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: side
                type: build
              - name: after
                type: orient
                dependsOn: [think, side]
            """);
        var first = new Runner().Hold("think").Hold("side");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await first.StartedAsync("think").WaitAsync(Bound, Token);
            await first.StartedAsync("side").WaitAsync(Bound, Token);
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await session.WaitAsync(Bound, Token)).Status);
        }

        string? given = null;
        var next = new Runner().On("think", run =>
        {
            given = run.Handoff;
            return FlowStepResult.Ended(passed: true, 0);
        });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal([2, 2, 1], new[] { "think", "side", "after" }.Select(id => coordinator.Instances[id].Attempt));
        }

        Assert.Equal(["after", "side", "think"], next.Started.Order(StringComparer.Ordinal));
        Assert.Equal("Written by the engine: the run was stopped.", given);
    }

    /// <summary>
    /// The agents a run holds open are read back from its records: an agent a create-agent step made and no deletion
    /// deleted still holds its slot after a resume, so a second making waits for one; one a deletion deleted holds none.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAgentsARunHoldsOpen_AreReadBackFromItsRecords(bool deleted)
    {
        using var temp = new TempDirectory();
        var definition = Parse($"""
            name: flow
            maxOpenAgents: 1
            steps:
              - name: one
                type: create-agent
                agent: one.md
              - name: going
                type: {(deleted ? "delete-agent" : "fold")}
                of: one
                dependsOn: [one]
              - name: holding
                type: pause
                question: go on?
                options: [go, stay]
                dependsOn: [going]
              - name: two
                type: create-agent
                agent: two.md
                dependsOn: [holding]
            """);
        var first = new Runner().On("one", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["agent"] = "a1" }));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var next = new Runner().On("two", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["agent"] = "a2" }));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "go", out var problem), problem);

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            if (deleted)
            {
                Assert.Equal(FlowRunStatus.Done, end.Status);
                Assert.Equal(["two"], next.Started);
            }
            else
            {
                Assert.Equal(FlowRunStatus.Failed, end.Status);
                Assert.Empty(next.Started);
                Assert.Equal("it could not start: it waits on open agents, and nothing left in the run frees it", coordinator.Instances["two"].Error);
            }
        }
    }

    /// <summary>
    /// A create-agent step cut off before any model resolved for it is run again for the model that resolves then, under
    /// the name it was given - its record's, not one named anew: nothing was made without a model.
    /// </summary>
    [Fact]
    public async Task ACreateAgentStepCutOffWithNoModel_IsRunAgainForTheModelThatResolvesThen()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: worker.md
            """);
        var runner = new Runner().Hold("work");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("work").WaitAsync(Bound, Token);

            // The crash, with the agent named and no model resolved for it.
        }

        var cut = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "work");
        Assert.Equal("a1", cut.Made);
        Assert.Null(cut.Model);

        // An agent directory the making left: a name given anew would be one past it.
        harness.FileSystem.CreateDirectory(layout.AgentDirectory("a1"));

        FlowMadeAgent? asked = null;
        var next = new Runner().On("work", run =>
        {
            asked = run.Made;
            return FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["agent"] = run.Made!.Name });
        });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["work"] = "model-one" });

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal(new FlowMadeAgent("a1", "model-one"), asked);
    }

    /// <summary>The advisor as a fake: every asking kept, each held until its token ends it.</summary>
    private sealed class HeldAdvisor : IFlowAdvisorRunner
    {
        /// <summary>Every asking, in order.</summary>
        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <summary>Completes once the first asking has begun.</summary>
        public TaskCompletionSource Begun { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(call);
            }

            Begun.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new FlowAdvice(null, null, null, NotObtained: "never");
        }
    }

    /// <summary>An advisor that recommends at once, keeping every asking.</summary>
    private sealed class AnsweringAdvisor(string answer) : IFlowAdvisorRunner
    {
        /// <summary>Every asking, in order.</summary>
        public List<FlowAdvisorCall> Asked { get; } = [];

        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(call);
            }

            return Task.FromResult(new FlowAdvice(answer, "the work is nearly done", null));
        }
    }

    /// <summary>
    /// A resume beside an open question that still owes its recommendation is never refused, though nothing else of the
    /// run can run: the question - left sought by a crash while the advisor ran, deferred by a pause or a stop, or never
    /// sought in a questions file an earlier build wrote, which reads as it was written - has its recommendation sought,
    /// and the session ends paused on it recommended, for a person is never left to answer a question without. A resume
    /// beside it then owes nothing, and is refused as any is where nothing can run, starting no advisor: the advisor is a
    /// paid run, and a refused resume writes and starts nothing of its own.
    /// </summary>
    /// <param name="state">The recommendation's state as the file holds it at the resume; null for the one the crash left.</param>
    /// <param name="why">Why, as the file holds it.</param>
    [Theory]
    [InlineData(null, null)]
    [InlineData("deferred", "the run paused while the advisor ran: the recommendation is sought when the run is resumed with this question still open")]
    [InlineData("notSought", "no recommendation was sought: orchestrator 'flow' names no advisor")]
    [InlineData("notSought", "no recommendation was sought: this run starts no advisor")]
    [InlineData("notSought", "no recommendation was sought: the advisor's kinds leave out 'turnLimit'")]
    public async Task AResumeBesideAQuestionOwingItsRecommendation_SeeksIt_AndOneBesideItThenIsRefused(string? state, string? why)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: asker
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var first = new HeldAdvisor();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns")), new RunnerFacts(), records: records, advisor: first);
            _ = coordinator.RunAsync(Token);
            await first.Begun.Task.WaitAsync(Bound, Token);

            // The crash, while the advisor runs: the question is written marked sought.
        }

        if (state is not null)
        {
            // The file as a pause or a stop, or an earlier build, left it.
            var file = JsonNode.Parse(File.ReadAllText(layout.QuestionsFile))!;
            file["questions"]![0]!["recommendation"] = new JsonObject { ["state"] = state, ["why"] = why };
            File.WriteAllText(layout.QuestionsFile, file.ToJsonString());
        }

        var read = harness.OrchestrationStore.ReadFlowQuestions(layout)!;

        Assert.Null(read.Problem());
        Assert.Equal(state ?? "sought", read.Open.Single().Recommendation!.State);
        Assert.Equal(why ?? read.Open.Single().Recommendation!.Why, read.Open.Single().Recommendation!.Why);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var answering = new AnsweringAdvisor("more");

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, advisor: answering);

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        Assert.Equal("turnLimit", answering.Asked.Single().Kind);
        Assert.Equal(
            ("given", "more", "the work is nearly done"),
            (harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation!.State,
                harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation!.Answer,
                harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation!.Why));

        var (_, _, last) = Records("r1", temp.Path, definition);
        var resumed = new HeldAdvisor();

        using (last)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: last, advisor: resumed);

            var raised = await Assert.ThrowsAsync<HarnessException>(() => coordinator.RunAsync(Token)).WaitAsync(Bound, Token);

            Assert.Equal(
                (HarnessExit.Refused, "nothing of this run can run until the question of step 'asker' is answered; answer-orchestrator answers it"),
                (raised.ExitCode, raised.Message));
        }

        // An advisor started on the thread pool would be asked within moments: none is.
        _ = await Task.WhenAny(resumed.Begun.Task, Task.Delay(TimeSpan.FromSeconds(2), Token));
        Assert.Empty(resumed.Asked);
    }

    /// <summary>
    /// An advisor that answers with what it spent: at once, or - held - once its asking is ended, as a real one answers
    /// whose run had its answer as its token ended it, doing what the test gives it to do first. Every asking kept, and
    /// told once one has begun.
    /// </summary>
    /// <param name="answer">The answer it recommends; null for none, its asking ended before it had one.</param>
    /// <param name="held">Whether it answers only once its asking is ended.</param>
    /// <param name="then">What it does once ended, before it answers; nothing where null.</param>
    private sealed class SpendingAdvisor(string? answer, bool held, Func<Task>? then = null) : IFlowAdvisorRunner
    {
        /// <summary>What every asking spends, as the asking step's measure holds it.</summary>
        public static FlowStepAdvice Spent { get; } = new("model-a", 1500, 0.02);

        /// <summary>The recommendation every asking that has one gives, as its question holds it.</summary>
        public static FlowRecommendation Given(string answer) => new("given", answer, null, "the work is nearly done", "advisor", "advisor", "model-a", "steps/think/advice/1");

        /// <summary>Every asking, in order.</summary>
        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <summary>Completes once the first asking has begun.</summary>
        public TaskCompletionSource Begun { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(call);
            }

            Begun.TrySetResult();

            if (held)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    // Ended: it answers with what it holds.
                }
            }

            if (then is not null)
            {
                await then();
            }

            return new FlowAdvice(
                answer,
                answer is null ? null : "the work is nearly done",
                null,
                Model: "model-a",
                Directory: "steps/think/advice/1",
                NotObtained: answer is null ? "the asking was ended before the advisor answered" : null,
                Usd: Spent.Usd,
                Tokens: Spent.Tokens);
        }
    }

    /// <summary>One reason step under the run's advisor, which asks at its turns on its first attempt.</summary>
    private static WorkflowDefinition AdvisedThink(string more = "")
        => Parse($"""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            {more}
            """);

    /// <summary>A runner whose reason step reaches its turns on its first attempt, a question the engine raises, and passes on every later one.</summary>
    private static Runner AtItsTurnsFirst()
        => new Runner().On("think", run => run.Attempt == 1 ? FlowStepResult.AtLimit("turns", "12 turns") : FlowStepResult.Ended(passed: true, 0));

    /// <summary>
    /// A session its cancellation token ends while the advisor runs ends now, and writes what it charged and holds all the
    /// same: the advice it ends - waited for as a stop's drain waits, returning once ended its recommendation or none - is
    /// spent in flow.json and on the asking step's own record, which a resume takes for the truth; the question holds the
    /// recommendation it returned, or says the recommendation is deferred to the resume; and the session's last record says
    /// it was cancelled, waiting on the question. The resume never pays for a recommendation obtained again - refused where
    /// one was returned, for nothing else can run - and seeks one, once, where none was, the first advice's spend counted
    /// once beside it.
    /// </summary>
    /// <param name="recommended">The answer the ended advice returns; null for none.</param>
    [Theory]
    [InlineData("more")]
    [InlineData(null)]
    public async Task ASessionItsTokenEnds_WritesWhatItsAdviceReturned_AndItsLastRecord_SoTheResumePaysForNoneAgain(string? recommended)
    {
        using var temp = new TempDirectory();
        var definition = AdvisedThink();
        var first = new SpendingAdvisor(recommended, held: true);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), records: records, advisor: first);
            var session = coordinator.RunAsync(ending.Token);

            await first.Begun.Task.WaitAsync(Bound, Token);
            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var (events, torn) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Equal((nameof(FlowRunStatus.Paused), 0.02, 1500L), (flow.Status, flow.Spent.Usd, flow.Spent.Tokens));
        Assert.Equal(SpendingAdvisor.Spent, flow.Steps.Single().Measure!.Advice);
        Assert.Equal(
            recommended is null
                ? new FlowRecommendation("deferred", Why: "the session was ended while the advisor ran: the recommendation is sought when the run is resumed with this question still open")
                : SpendingAdvisor.Given(recommended),
            harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation);
        Assert.Null(torn);
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Paused), "cancelled; waiting on q1"), (events[^1].Kind, events[^1].To, events[^1].Detail));

        // The step's own record holds the spend, for the resume takes it over flow.json's wherever there is one.
        Assert.Equal(SpendingAdvisor.Spent, TakeUp(harness, layout, definition).File.Steps.Single().Measure!.Advice);

        var resumed = new SpendingAdvisor("more", held: false);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, advisor: resumed);

            if (recommended is null)
            {
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            }
            else
            {
                var refused = await Assert.ThrowsAsync<HarnessException>(() => coordinator.RunAsync(Token)).WaitAsync(Bound, Token);

                Assert.Equal(
                    (HarnessExit.Refused, "nothing of this run can run until the question of step 'think' is answered; answer-orchestrator answers it"),
                    (refused.ExitCode, refused.Message));
            }
        }

        // A refused resume starts nothing, so nothing is asked of its advisor; one where none was obtained asks once, and
        // what the run spent is the two advices' together, the first counted once.
        Assert.Equal(recommended is null ? 1 : 0, resumed.Asked.Count);
        Assert.Equal(
            recommended is null ? (0.04, 3000L) : (0.02, 1500L),
            (Math.Round(harness.OrchestrationStore.ReadFlow(layout)!.Spent.Usd, 6), harness.OrchestrationStore.ReadFlow(layout)!.Spent.Tokens));
        Assert.Equal(SpendingAdvisor.Given(recommended ?? "more"), harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation);
    }

    /// <summary>
    /// What an advice spent on a step's question is on that step's own record as it is taken, beside flow.json's: a resume
    /// takes the step's own record for the truth, so the spend is never lost from the step's measure, nor from the run's
    /// total, which the resume sums from them.
    /// </summary>
    [Fact]
    public async Task WhatAnAdviceSpent_IsOnTheAskingStepsOwnRecord_SoAResumeKeepsIt()
    {
        using var temp = new TempDirectory();
        var definition = AdvisedThink();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), records: records, advisor: new SpendingAdvisor("fail", held: false));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(SpendingAdvisor.Spent, taken.File.Steps.Single().Measure!.Advice);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), resume: taken, records: again);

            Assert.True(coordinator.TryAnswer("q1", "fail", null, out var refused), refused);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal((0.02, 1500L), (flow.Spent.Usd, flow.Spent.Tokens));
        Assert.Equal(SpendingAdvisor.Spent, flow.Steps.Single().Measure!.Advice);
    }

    /// <summary>
    /// What a reason step's agent spends once its attempt has ended - its handoff turn, answered as a safe pause hands it
    /// off - is on the step's own record with what the attempt spent, beside flow.json's: a resume sums the run's spend
    /// from the steps' own records and gives back from a stream only what an attempt still running spent, so the turn is
    /// never lost from the step's measure, nor from the run's total.
    /// </summary>
    [Fact]
    public async Task WhatAHandoffTurnSpent_IsOnTheStepsOwnRecord_SoAResumeKeepsIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Runner().OnAsync("think", async (run, token) =>
        {
            if (run.Attempt > 1)
            {
                return FlowStepResult.Ended(passed: true, 0);
            }

            run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
            working.TrySetResult();

            // The handoff turn, which spends as any turn does and ends the attempt.
            _ = await run.Telling!.Handoff.WhenAsked.WaitAsync(token);
            run.Events.Used(new FlowTurnSpend(new AgentUsage(50, 0, 0, 0, 0, 0), 0.0625));
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off");
        }).HandsOff("think", "the work so far");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);

            await working.Task.WaitAsync(Bound, Token);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        var cut = Assert.Single(TakeUp(harness, layout, definition).File.Steps.Single().Measure!.Attempts!);

        Assert.Equal((new AgentUsage(150, 0, 0, 0, 0, 0), 0.1875, 2), (cut.Tokens, cut.Usd, cut.Reports));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal((0.1875, 150L), (flow.Spent.Usd, flow.Spent.Tokens));
    }

    /// <summary>
    /// What reaches the engine of a step still running as its session's token ends it - while the session waits for the
    /// advice it ends - is the run's all the same: a turn the step's agent spent is charged and in the session's last
    /// record, which says what the session left - the run and the step running, no session having ended the run, and the
    /// question it waits on - and the step's answer is kept for the coordinator's next session, which takes it first: the
    /// step ends as it answered, never left running for ever over an answer the ending session read.
    /// </summary>
    [Fact]
    public async Task WhatAStepStillRunningSaysAsItsSessionsTokenEndsIt_IsCountedAndTakenByTheNextSession()
    {
        using var temp = new TempDirectory();
        var definition = AdvisedThink("""
              - name: write
                type: reason
                prompt: write.md
                outputs: write.json
            """);
        var writing = new TaskCompletionSource<FlowStepRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = AtItsTurnsFirst().OnAsync("write", async (run, _) =>
        {
            writing.TrySetResult(run);
            await written.Task;
            return FlowStepResult.Ended(passed: true, 0);
        });
        FlowCoordinator? coordinator = null;

        // Once ended, the advice has the other step spend a turn and answer, and waits for its answer to reach the engine
        // before it answers too: both come while the ending session waits for the advice.
        var advisor = new SpendingAdvisor("more", held: true, then: async () =>
        {
            (await writing.Task).Events.Used(new FlowTurnSpend(new AgentUsage(400, 0, 0, 0, 0, 0), 0.5));
            written.SetResult();
            await coordinator!.Instances["write"].Runner!;
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records, advisor: advisor);
            var session = coordinator.RunAsync(ending.Token);

            await advisor.Begun.Task.WaitAsync(Bound, Token);
            _ = await writing.Task.WaitAsync(Bound, Token);
            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));

            var cancelled = harness.OrchestrationStore.ReadFlow(layout)!;
            var (events, _) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

            Assert.Equal(
                (nameof(FlowRunStatus.Running), nameof(FlowInstanceState.Running), 0.52, 1900L),
                (cancelled.Status, cancelled.Steps.Single(step => step.Instance == "write").State, Math.Round(cancelled.Spent.Usd, 6), cancelled.Spent.Tokens));
            Assert.Null(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);
            Assert.Equal(
                ("sessionEnded", nameof(FlowRunStatus.Running), "cancelled; 1 step still running: write, and waiting on q1"),
                (events[^1].Kind, events[^1].To, events[^1].Detail));

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal((FlowRunStatus.Paused, FlowInstanceState.Done), (end.Status, coordinator.Instances["write"].State));
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Single(advisor.Asked);
        Assert.Equal((nameof(FlowInstanceState.Done), 0.52, 1900L), (flow.Steps.Single(step => step.Instance == "write").State, Math.Round(flow.Spent.Usd, 6), flow.Spent.Tokens));
    }

    /// <summary>
    /// An advisor that answers only once its asking is ended - at that moment, on the thread that ends it, with no
    /// recommendation and what every asking spends - so whatever reads the asking next finds it answered. Every asking
    /// kept, and told once one has begun.
    /// </summary>
    private sealed class AnswersOnceEnded : IFlowAdvisorRunner
    {
        /// <summary>Every asking, in order.</summary>
        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <summary>Completes once the first asking has begun.</summary>
        public TaskCompletionSource Begun { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(call);
            }

            var answered = new TaskCompletionSource<FlowAdvice>();
            _ = cancellationToken.Register(
                () => answered.TrySetResult(new FlowAdvice(null, null, null, Model: SpendingAdvisor.Spent.Model, NotObtained: "the asking was ended before the advisor answered", Usd: SpendingAdvisor.Spent.Usd, Tokens: SpendingAdvisor.Spent.Tokens)),
                useSynchronizationContext: false);
            Begun.TrySetResult();
            return answered.Task;
        }
    }

    /// <summary>
    /// A session its cancellation token ends while a safe pause waits on a reason step's handoff turn ends once the turn
    /// has answered, and the token ends no advice of its own: the advice of the question raised before, still running, is
    /// ended by the session's end and deferred to the resume - never left saying it was not obtained, which no resume
    /// would seek again - what it spent counted all the same. Nothing more is decided or started: the handoff the turn
    /// gave is kept, the pause never completes, and no step starts after the token. The resume seeks the recommendation,
    /// once.
    /// </summary>
    [Fact]
    public async Task ASessionItsTokenEndsWhileAPausesHandoffTurnRuns_DefersTheAdviceItEnds_AndDecidesNothingMore()
    {
        using var temp = new TempDirectory();
        var definition = AdvisedThink("""
              - name: write
                type: reason
                prompt: write.md
                outputs: write.json
            """);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handingOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handedOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = AtItsTurnsFirst().OnAsync("write", async (run, _) =>
        {
            if (run.Attempt > 1)
            {
                return FlowStepResult.Ended(passed: true, 0);
            }

            writing.TrySetResult();

            // Its handoff turn, answered only once the test lets it: the session waits on it as the token ends it.
            await run.Telling!.Handoff.WhenAsked.WaitAsync(Token);
            handingOff.TrySetResult();
            await handedOff.Task.WaitAsync(Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off");
        }).HandsOff("write", "the work so far");
        var advisor = new AnswersOnceEnded();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

            // A clock that passes no bound of its own: the turn ends only as the step's runner answers it.
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records, advisor: advisor);
            var session = coordinator.RunAsync(ending.Token);

            await advisor.Begun.Task.WaitAsync(Bound, Token);
            await writing.Task.WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            await handingOff.Task.WaitAsync(Bound, Token);
            List<string> startedBefore = [.. runner.Started];

            await ending.CancelAsync();
            handedOff.SetResult();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
            Assert.Equal(startedBefore, runner.Started);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var write = flow.Steps.Single(step => step.Instance == "write");
        var (events, torn) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the session was ended while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation);
        Assert.Equal((0.02, 1500L), (flow.Spent.Usd, flow.Spent.Tokens));
        Assert.Equal((nameof(FlowInstanceState.Stopped), "agent"), (write.State, write.Handoff?.By));
        Assert.Null(torn);

        // The pause began and handed write off; the token came before it completed, and the session's end took the advice.
        Assert.Equal(
            [("handoff", "write"), ("advised", "think"), ("sessionEnded", null)],
            events.SkipWhile(each => each.Kind != "pauseBegan").Skip(1).Select(each => (each.Kind, each.Instance)));
        Assert.Equal((nameof(FlowRunStatus.Paused), "cancelled; waiting on q1"), (events[^1].To, events[^1].Detail));

        var resumed = new SpendingAdvisor("more", held: false);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, advisor: resumed);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Single(resumed.Asked);
        Assert.Equal(SpendingAdvisor.Given("more"), harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation);
    }

    /// <summary>
    /// A session its cancellation token ends in the middle of a pass - a step's runner ends it as the step starts - draws,
    /// decides and starts nothing more, though the pass goes round again over a pause step a configuration answered at
    /// once: the step that waits on that answer starts at the next session, which takes the first step's answer the
    /// ending session read. Its last record says the step it left running, with no end time while it runs.
    /// </summary>
    [Fact]
    public async Task ASessionItsTokenEndsInThePassThatStartsAStep_StartsNothingMore()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: orient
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
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        // Ended where the step is asked, on the loop's own thread, in the pass that starts it.
        var runner = new Runner().On("first", _ =>
        {
            ending.Cancel();
            return FlowStepResult.Ended(passed: true, 0);
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.RunAsync(ending.Token)).WaitAsync(Bound, Token);

            var (events, _) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

            Assert.Equal(["first"], runner.Started);
            Assert.DoesNotContain("after", coordinator.Instances.Keys);
            Assert.Equal(
                ("sessionEnded", nameof(FlowRunStatus.Running), "cancelled; 1 step still running: first"),
                (events[^1].Kind, events[^1].To, events[^1].Detail));
            Assert.Null(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["first", "after"], runner.Started);
        }
    }

    /// <summary>
    /// An advice still running as the session's token ends the session, or a stop is asked, in the middle of a pass - a
    /// step's runner asks it as the step starts - is ended by the loop alone, which marks it ended first: the pass that
    /// goes on to take what the advice answered never takes its asking ended for one that obtained nothing, so its
    /// question is deferred to the resume, which seeks it, and what it spent is counted all the same.
    /// </summary>
    /// <param name="byItsToken">Whether the session's token ends the session, rather than a stop.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAdviceRunningAsTheTokenOrAStopEndsThePass_IsDeferred_NeverLeftNotObtained(bool byItsToken)
    {
        using var temp = new TempDirectory();
        var definition = AdvisedThink("""
              - name: gate
                type: orient
              - name: second
                type: orient
                dependsOn: [gate]
            """);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        FlowCoordinator? coordinator = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = AtItsTurnsFirst()
            .OnAsync("gate", async (_, _) =>
            {
                await gate.Task.WaitAsync(Token);
                return FlowStepResult.Ended(passed: true, 0);
            })
            .On("second", _ =>
            {
                // Asked where the step is asked, on the loop's own thread, in the pass that starts it.
                if (byItsToken)
                {
                    ending.Cancel();
                }
                else
                {
                    coordinator!.RequestStop();
                }

                return FlowStepResult.Ended(passed: true, 0);
            });
        var advisor = new AnswersOnceEnded();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records, advisor: advisor);
            var session = coordinator.RunAsync(ending.Token);

            await advisor.Begun.Task.WaitAsync(Bound, Token);
            gate.SetResult();

            if (byItsToken)
            {
                _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
            }
            else
            {
                Assert.Equal(FlowRunStatus.Stopped, (await session.WaitAsync(Bound, Token)).Status);
            }
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(
            new FlowRecommendation("deferred", Why: $"{(byItsToken ? "the session was ended" : "the run was stopped")} while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            harness.OrchestrationStore.ReadFlowQuestions(layout)!.Open.Single().Recommendation);
        Assert.Equal((0.02, 1500L), (flow.Spent.Usd, flow.Spent.Tokens));
        Assert.Single(advisor.Asked);
    }

    /// <summary>
    /// A session its cancellation token ends while the advisor runs on a question a step inside a group asked records the
    /// standing it ends with, as one with no group around the step does: the group stands open over its member, which runs
    /// nothing until the question is answered, so nothing of the run still runs - its last record says it paused, with its
    /// end time, never running beside one.
    /// </summary>
    [Fact]
    public async Task ASessionItsTokenEndsOnAQuestionInsideAGroup_RecordsItPaused_WithItsEndTime()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: round
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
            """);
        var advisor = new SpendingAdvisor("more", held: true);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), records: records, advisor: advisor);
            var session = coordinator.RunAsync(ending.Token);

            await advisor.Begun.Task.WaitAsync(Bound, Token);
            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var status = harness.OrchestrationStore.ReadWorkflowStatus(layout)!;
        var (events, torn) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Equal(
            [("round", nameof(FlowInstanceState.Running)), ("round.think", nameof(FlowInstanceState.Paused))],
            flow.Steps.Select(step => (step.Instance, step.State)));
        Assert.Equal(nameof(FlowRunStatus.Paused), flow.Status);
        Assert.Equal(nameof(FlowRunStatus.Paused), status.Status);
        Assert.NotNull(status.FinishedAt);
        Assert.Null(torn);
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Paused), "cancelled; waiting on q1"), (events[^1].Kind, events[^1].To, events[^1].Detail));
    }

    /// <summary>
    /// The loop's wait for what the run learns to arrive outlives the session that armed it, and each session's token ends
    /// its own wait: a session that ended in order with that wait still armed - its stop's drain gave up on a runner deaf
    /// to the stop - leaves it to the next session, whose token ends that session at once as it waits, its last record
    /// written; and the token of the session before, cancelled meanwhile, ends nothing of it - never a defect that writes
    /// nothing of the session's end.
    /// </summary>
    /// <param name="firstCancelled">Whether the first session's token is cancelled while the second waits, before the second's own.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLoopsWaitForAnArrivalOutlivesItsSession_AndEachSessionsTokenEndsItsOwnWait(bool firstCancelled)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Deaf to every stop, and held until the test is over: the first attempt's runner, which the stop's drain gives up
        // on, and the resume's, which the second session waits for.
        var runner = new Runner().OnAsync("build", async (_, _) =>
        {
            await released.Task;
            return FlowStepResult.Ended(passed: true, 0);
        });
        var clock = new TimerClock();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);

        try
        {
            using (records)
            {
                using var first = CancellationTokenSource.CreateLinkedTokenSource(Token);
                using var second = CancellationTokenSource.CreateLinkedTokenSource(Token);
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
                var stopping = coordinator.RunAsync(first.Token);

                await runner.StartedAsync("build", 1).WaitAsync(Bound, Token);
                coordinator.RequestStop();

                // The stop applied and its drain's bound armed, then passed: the first session ends in order, stopped, with
                // the wait for an arrival it waited on still armed.
                await watched.SeenAsync(snapshot => snapshot.Status is FlowRunStatus.Stopped).WaitAsync(Bound, Token);
                await clock.WaitingAsync().WaitAsync(Bound, Token);
                clock.Advance(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
                Assert.Equal(FlowRunStatus.Stopped, (await stopping.WaitAsync(Bound, Token)).Status);

                var resumed = coordinator.RunAsync(second.Token);
                await runner.StartedAsync("build", 2).WaitAsync(Bound, Token);

                if (firstCancelled)
                {
                    await first.CancelAsync();
                }

                await second.CancelAsync();
                var ended = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resumed.WaitAsync(Bound, Token));

                // The second session's own token ended it, as its catch takes one: never the first's, which ends a defect.
                Assert.Equal(second.Token, ended.CancellationToken);
            }

            var (events, torn) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

            Assert.Null(torn);
            Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Running), "cancelled; 1 step still running: build"), (events[^1].Kind, events[^1].To, events[^1].Detail));
            Assert.Equal((nameof(FlowRunStatus.Running), (DateTimeOffset?)null), (harness.OrchestrationStore.ReadWorkflowStatus(layout)!.Status, harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt));
        }
        finally
        {
            released.TrySetResult();
        }
    }

    /// <summary>
    /// A session its cancellation token ends while a step still runs - a machine step a pause leaves running, or one whose
    /// runner a stop's drain waits on - has not ended the run, whatever the pause or the stop makes its status: its last
    /// record has no end time, and says the step it left running, by the one rule of what still runs.
    /// </summary>
    /// <param name="stopped">Whether a stop, rather than a pause, is in force as the token ends the session.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionItsTokenEndsWithAStepStillRunning_UnderAPauseOrAStop_WritesNoEndTime(bool stopped)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Deaf to its stop: a runner a stop's drain waits on, as a pause leaves one to finish.
        var runner = new Runner().OnAsync("build", async (_, _) =>
        {
            await released.Task;
            return FlowStepResult.Ended(passed: true, 0);
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);
        var standing = stopped ? FlowRunStatus.Stopped : FlowRunStatus.Paused;

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

            // A clock that passes no bound of its own: the stop's drain never gives up on the runner while the test runs.
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: watched);
            var session = coordinator.RunAsync(ending.Token);

            await runner.StartedAsync("build").WaitAsync(Bound, Token);

            if (stopped)
            {
                coordinator.RequestStop();
                await watched.SeenAsync(snapshot => snapshot.Status is FlowRunStatus.Stopped).WaitAsync(Bound, Token);
            }
            else
            {
                coordinator.RequestPause("command");
                await watched.SeenAsync(snapshot => snapshot.Pause?.CompletedAt is not null).WaitAsync(Bound, Token);
            }

            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        released.SetResult();
        var status = harness.OrchestrationStore.ReadWorkflowStatus(layout)!;
        var (events, _) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Equal((standing.ToString(), (DateTimeOffset?)null), (status.Status, status.FinishedAt));
        Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single().State);
        Assert.Equal(("sessionEnded", standing.ToString(), "cancelled; 1 step still running: build"), (events[^1].Kind, events[^1].To, events[^1].Detail));
    }

    /// <summary>A resume beside an open question is not refused where something can run; it is refused only where nothing can until the question is answered, naming answer-orchestrator.</summary>
    [Fact]
    public async Task AResumeBesideAnOpenQuestionIsRefusedOnlyWhereNothingCanRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: asker
                type: reason
                prompt: work.md
                outputs: work.json
              - name: gate
                type: build
            """);
        var runner = new Runner().Asking("asker").Hold("gate");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("asker");
            await runner.StartedAsync("gate");

            // The crash, with the question open and the build still running.
        }

        var taken = TakeUp(harness, layout, definition);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            // Something beside the question could run - the build the crash cut off - so the resume ran it; the
            // question is still open.
            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["gate"].State);
            Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["asker"].State);
        }

        // Now nothing is left but the question: the resume is refused, naming the way on.
        var besideOnly = Parse("""
            name: flow
            steps:
              - name: asker
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        using var other = new TempDirectory();
        var (harness2, layout2, records2) = Records("r2", other.Path, besideOnly);

        using (records2)
        {
            var coordinator = TestAdvice.Coordinator(besideOnly, new Runner().Asking("asker"), new RunnerFacts(), records: records2);
            var session = await coordinator.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, session.Status);
        }

        var taken2 = TakeUp(harness2, layout2, besideOnly);
        var flowBefore = File.ReadAllText(layout2.FlowFile);
        var statusBefore = File.ReadAllText(layout2.WorkflowStatusFile);
        var eventsBefore = File.ReadAllLines(layout2.EventsFile);
        var (_, _, again2) = Records("r2", other.Path, besideOnly);

        using (again2)
        {
            var coordinator = TestAdvice.Coordinator(besideOnly, new Runner(), new RunnerFacts(), resume: taken2, records: again2);

            var raised = await Assert.ThrowsAsync<HarnessException>(() => coordinator.RunAsync(TestContext.Current.CancellationToken));

            Assert.Equal(HarnessExit.Refused, raised.ExitCode);
            Assert.Equal("nothing of this run can run until the question of step 'asker' is answered; answer-orchestrator answers it", raised.Message);
        }

        // The refusal came before anything of the session was written: no event of it, the run's state and status as
        // the last session left them.
        Assert.Equal(eventsBefore, File.ReadAllLines(layout2.EventsFile));
        Assert.Equal(flowBefore, File.ReadAllText(layout2.FlowFile));
        Assert.Equal(statusBefore, File.ReadAllText(layout2.WorkflowStatusFile));
    }

    /// <summary>
    /// A resume refused writes nothing of what its start changed: a failure a pause left owed is decided by the start -
    /// passed over - and with nothing able to run beside the question, its record still says it is owed, for the next
    /// session to decide.
    /// </summary>
    [Fact]
    public async Task ARefusedResume_WritesNothingItsStartChanged()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: asker
                type: pause
                question: which way?
                options: [left, right]
              - name: gate
                type: build
                onFailure: continue
            """);
        var runner = new Runner().Hold("gate");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate").WaitAsync(Bound, Token);
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1).WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            runner.Fail("gate", "a leg failed");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        var gateBefore = File.ReadAllText(layout.StepRecordFile("gate"));
        var eventsBefore = File.ReadAllLines(layout.EventsFile);
        var (_, _, again) = Records("r1", temp.Path, definition);

        Assert.Equal("owed", harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("gate"))!.Failure);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            var raised = await Assert.ThrowsAsync<HarnessException>(() => coordinator.RunAsync(Token)).WaitAsync(Bound, Token);

            Assert.Equal(HarnessExit.Refused, raised.ExitCode);
            Assert.True(coordinator.Instances["gate"].PassedOver);
        }

        Assert.Equal(gateBefore, File.ReadAllText(layout.StepRecordFile("gate")));
        Assert.Equal(eventsBefore, File.ReadAllLines(layout.EventsFile));
    }

    /// <summary>
    /// An answer offered before a resume begins is taken at its start, before anything is admitted: the resume is not
    /// refused over the question the answer settles, and the run goes on with it.
    /// </summary>
    [Fact]
    public async Task AnAnswerOfferedBeforeAResume_IsTakenAtItsStart_NeverRefused()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var offered = coordinator.OfferAnswerAsync("q1", "go");
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(FlowHandedOver.Taken, (await offered.WaitAsync(Bound, Token)).How);
        }
    }

    /// <summary>
    /// An answer offered as a resume begins is weighed at its start, whose writes are held - and is settled only once they
    /// are made: a resume refused, which writes nothing, hands it back cancelled, so it stays where it was handed over and
    /// nothing says it was weighed; a resume that goes on settles it after what became of it is on disk, its event the
    /// last of it.
    /// </summary>
    [Fact]
    public async Task AnAnswerWeighedAtAResumesStart_IsSettledOnlyOnceTheStartIsWritten()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var (_, _, refusedResume) = Records("r1", temp.Path, definition);

        using (refusedResume)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: refusedResume);
            var offered = coordinator.OfferAnswerAsync("q9", "go", inbox: "e-refused");

            var raised = await Assert.ThrowsAsync<HarnessException>(() => coordinator.RunAsync(Token)).WaitAsync(Bound, Token);

            Assert.Equal(HarnessExit.Refused, raised.ExitCode);
            Assert.Equal(TaskStatus.Canceled, offered.Status);
        }

        Assert.Null(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Refused);

        var (_, _, again) = Records("r1", temp.Path, definition);
        Task<FlowWeighed>? refusedOffer = null;
        var settledAtItsEvent = new List<bool>();

        using (again)
        {
            var told = new Intercepted(again, (kind, _, _, _) =>
            {
                if (kind is FlowChangeKind.Answer)
                {
                    settledAtItsEvent.Add(refusedOffer!.IsCompleted);
                }
            });
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: told);
            refusedOffer = coordinator.OfferAnswerAsync("q9", "go", inbox: "e-refused");
            var taken = coordinator.OfferAnswerAsync("q1", "go", inbox: "e-taken");

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(FlowHandedOver.Refused, (await refusedOffer.WaitAsync(Bound, Token)).How);
            Assert.Equal(FlowHandedOver.Taken, (await taken.WaitAsync(Bound, Token)).How);
        }

        var written = harness.OrchestrationStore.ReadFlowQuestions(layout)!;

        Assert.Equal([false], settledAtItsEvent);
        Assert.Equal(["e-refused"], written.Refused!.Select(entry => entry.Inbox));
        Assert.Equal("e-taken", Assert.Single(written.Of("q1")!.Answers).By!.Inbox);
    }

    /// <summary>
    /// Answers weighed at a resume's start whose held writes fail as they are made are handed back cancelled - the one
    /// whose own event failed, and the one after it - never settled and never left waiting: what records them is not
    /// all written, so each stays where it was handed over for whoever takes it next.
    /// </summary>
    [Fact]
    public async Task AnswersWeighedAtAResumesStart_WhoseWritesFailAsTheyAreMade_AreHandedBack()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var failing = new Intercepted(again, (kind, _, _, _) =>
            {
                if (kind is FlowChangeKind.Answer)
                {
                    throw new IOException("the disk is full");
                }
            });
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: failing);
            var refused = coordinator.OfferAnswerAsync("q9", "go", inbox: "e-refused");
            var taken = coordinator.OfferAnswerAsync("q1", "go", inbox: "e-taken");

            var failed = await Assert.ThrowsAsync<IOException>(() => coordinator.RunAsync(Token)).WaitAsync(Bound, Token);

            Assert.Equal("the disk is full", failed.Message);
            Assert.Equal((TaskStatus.Canceled, TaskStatus.Canceled), (refused.Status, taken.Status));
        }
    }

    /// <summary>
    /// An answer left unread as a session ends - here one that ends by a write that failed - is handed back cancelled,
    /// never refused and never left waiting: it stays where it was handed over, for whoever takes it next.
    /// </summary>
    [Fact]
    public async Task AnAnswerLeftUnreadAsASessionEnds_IsHandedBackCancelled()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
              - name: gate
                type: build
            """);
        var (_, _, records) = Records("r1", temp.Path, definition);
        FlowCoordinator coordinator = null!;
        Task<FlowWeighed>? offered = null;

        using (records)
        {
            var failing = new Intercepted(records, (kind, instance, to, _) =>
            {
                if (kind is FlowChangeKind.Step && instance == "gate" && to == nameof(FlowInstanceState.Running))
                {
                    // An answer comes in as the session's write fails: it is on the channel, and the loop never reads
                    // it again.
                    offered = coordinator.OfferAnswerAsync("q1", "go");
                    throw new IOException("the disk is full");
                }
            });
            coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: failing);

            var failed = await Assert.ThrowsAsync<IOException>(() => coordinator.RunAsync(Token)).WaitAsync(Bound, Token);

            Assert.Equal("the disk is full", failed.Message);
        }

        Assert.NotNull(offered);
        Assert.True(offered.IsCanceled);
    }

    /// <summary>
    /// What the run did with an answer handed over is written under its inbox entry's id - the answer taken with it, the
    /// refusal in the run's file of questions before the event that tells of it - so an answer handed over again under an
    /// entry the run recorded, by a later session's poll or its take between two drives, is never weighed again, and
    /// nothing more is written of it.
    /// </summary>
    [Fact]
    public async Task AnAnswerHandedOverUnderAnEntryTheRunRecorded_IsNeverWeighedAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
              - name: closing
                type: pause
                question: is it done?
                options: [yes, no]
                dependsOn: [holding]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var refusedAtEachEvent = new List<IReadOnlyList<FlowRefusedAnswer>?>();

        using (records)
        {
            var told = new Intercepted(records, (kind, _, _, _) =>
            {
                if (kind is FlowChangeKind.Answer)
                {
                    refusedAtEachEvent.Add(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Refused);
                }
            });
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: told);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AnswerHandedOver("q1", "go", null, out var none, inbox: "e-taken"));
            Assert.Null(none);
            Assert.Equal(FlowHandedOver.Refused, coordinator.AnswerHandedOver("q1", "stay", null, out var refusal, inbox: "e-refused"));
            Assert.Equal("'q1' is not a question this run leaves open", refusal);
        }

        var written = harness.OrchestrationStore.ReadFlowQuestions(layout)!;
        var refused = Assert.Single(written.Refused!);

        Assert.Equal(["e-refused"], Assert.Single(refusedAtEachEvent)!.Select(entry => entry.Inbox));
        Assert.Equal(("e-refused", "q1", "stay", "'q1' is not a question this run leaves open"), (refused.Inbox, refused.Question, refused.Answer, refused.Why));
        Assert.Equal("e-taken", Assert.Single(written.Of("q1")!.Answers).By!.Inbox);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var offered = coordinator.OfferAnswerAsync("q1", "go", inbox: "e-taken");

            Assert.Equal(FlowHandedOver.RecordedAlready, coordinator.AnswerHandedOver("q1", "stay", null, out var said, inbox: "e-refused"));
            Assert.Null(said);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(FlowHandedOver.RecordedAlready, (await offered.WaitAsync(Bound, Token)).How);
        }

        var after = harness.OrchestrationStore.ReadFlowQuestions(layout)!;
        var (events, _) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Equal(["e-refused"], after.Refused!.Select(entry => entry.Inbox));
        Assert.Equal("e-taken", Assert.Single(after.Of("q1")!.Answers).By!.Inbox);
        Assert.Equal(["'q1' is not a question this run leaves open"], events.Where(read => read.Kind == "answer").Select(read => read.Detail));
    }

    /// <summary>
    /// A session an answer began is never refused: the answer was taken, and where another question holds all that is
    /// left the session ends paused on it, as any session does.
    /// </summary>
    [Fact]
    public async Task ASessionAnAnswerBegan_EndsPausedOnTheQuestionLeft_NeverRefused()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: pause
                question: which way?
                options: [left, right]
              - name: second
                type: pause
                question: how far?
                options: [near, far]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            var paused = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
        }

        var taken = TakeUp(harness, layout, definition);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);

            Assert.True(coordinator.TryAnswer("q1", "left", out var problem), problem);

            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first"].State);
            Assert.Equal(["q2"], coordinator.OpenQuestions.Select(question => question.Id));
        }
    }

    /// <summary>
    /// A resume with the budget's question open is never refused, though nothing else can run: it is paused again on
    /// that question, which a person answers.
    /// </summary>
    [Fact]
    public async Task AResumeWithTheBudgetsQuestionOpen_PausesAgain_NeverRefused()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: asker
                type: pause
                question: which way?
                options: [left, right]
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: gate
                type: build
            """);
        IFlowRunEvents? spending = null;
        var runner = new Runner().On("think", run =>
        {
            spending = run.Events;
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }).Hold("gate");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate").WaitAsync(Bound, Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "think" && step.State == FlowInstanceState.Done)).WaitAsync(Bound, Token);

            // What the reasoning spent is counted once it has ended, so the reserve is reached with nothing left that
            // can run but the build the pause leaves to finish.
            spending!.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            await watched.SeenAsync(snapshot => snapshot.Pause is not null).WaitAsync(Bound, Token);
            runner.Complete("gate");
            var first = await session.WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, first.Status);
            Assert.Equal(["pause", "runBudget"], coordinator.OpenQuestions.Select(question => question.Kind));
        }

        var taken = TakeUp(harness, layout, definition);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal("budget", end.Pause!.Cause);
            Assert.Equal(["q1", "q2"], coordinator.OpenQuestions.Select(question => question.Id));
        }
    }

    /// <summary>
    /// What a run spent is written as the one fold holds it: a turn whose cost could not be counted leaves
    /// <c>flow.json</c> holding the dollars counted and why the rest is not known, a resume reads it back so, and the
    /// parts its session counts add to what was counted while the dollars stay not known. A run whose every part was
    /// counted writes no such member - the shape every record written before a part could go uncounted has - and a
    /// record without one reads as counted whole.
    /// </summary>
    [Fact]
    public async Task WhatARunSpent_IsWrittenWithWhatItCouldNotCount_AndAResumeGoesOnFromIt()
    {
        const string Why = "no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)";
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: gate
                type: build
              - name: after
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [think, gate]
            """);
        var runner = new Runner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 1.25));
            run.Events.Used(new FlowTurnSpend(new AgentUsage(500, 0, 0, 0, 0, 0), null, Uncounted: Why));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }).Hold("gate");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate").WaitAsync(Bound, Token);
            await watched.SeenAsync(snapshot => snapshot.Spent.Tokens == 1_500 && snapshot.Steps.Any(step => step.Instance == "think" && step.State == FlowInstanceState.Done)).WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            runner.Complete("gate");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        var written = JsonNode.Parse(File.ReadAllText(layout.FlowFile))!["spent"]!;
        Assert.Equal((1.25, 1_500L, Why), (written["usd"]!.GetValue<double>(), written["tokens"]!.GetValue<long>(), written["uncounted"]!.GetValue<string>()));

        var taken = TakeUp(harness, layout, definition);
        Assert.Equal(new FlowDollars(1.25, Why), taken.File.Spent.Dollars);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("after", run =>
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 0, 0, 0, 0, 0), 0.25));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var end = await TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: taken, records: again).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        Assert.Equal((new FlowDollars(1.5, Why), 1_600L), (harness.OrchestrationStore.ReadFlow(layout)!.Spent.Dollars, harness.OrchestrationStore.ReadFlow(layout)!.Spent.Tokens));

        // A run whose every part was counted writes no member for what it could not count, and reads back counted whole.
        using var counted = new TempDirectory();
        var whole = new Runner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 1.25));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var (wholeHarness, wholeLayout, wholeRecords) = Records("r1", counted.Path, definition);

        using (wholeRecords)
        {
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, whole, new RunnerFacts(), records: wholeRecords).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal(["usd", "tokens", "minutes"], JsonNode.Parse(File.ReadAllText(wholeLayout.FlowFile))!["spent"]!.AsObject().Select(member => member.Key));
        Assert.Equal(new FlowDollars(1.25), wholeHarness.OrchestrationStore.ReadFlow(wholeLayout)!.Spent.Dollars);
    }

    /// <summary>
    /// The questions a run raised survive every session: a question answered, the session that answered it stopped, and
    /// a resume that asks again - the answered question is still in the run's file with who answered it and through
    /// what, and the new question takes the id after the highest any question took, never one a record already names.
    /// </summary>
    [Fact]
    public async Task AnsweredQuestionsSurviveEverySession_AndIdsGoOnFromTheHighest()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: approval
                type: pause
                question: go on?
                options: [yes, no]
              - name: work
                type: build
                dependsOn: [approval]
              - name: second
                type: pause
                question: and now?
                options: [yes, no]
                dependsOn: [work]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var end = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        // The answer's own session: the question answered through the command, the build it frees started, and the
        // session stopped while the build runs.
        var held = new Runner().Hold("work");
        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, held, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "yes", null, out _, FlowService.AnswerCommand));

            var session = coordinator.RunAsync(Token);
            await held.StartedAsync("work").WaitAsync(Bound, Token);
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await session.WaitAsync(Bound, Token)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal("q2", Assert.Single(end.OpenQuestions).Id);
        }

        var questions = harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions;

        Assert.Equal(["q1", "q2"], questions.Select(question => question.Id));
        Assert.Equal(["answered", "open"], questions.Select(question => question.State));
        Assert.Equal(["approval", "second"], questions.Select(question => question.RaisedBy!.Step));

        var answer = Assert.Single(questions[0].Answers);

        Assert.Equal("yes", answer.Answer);
        Assert.Equal(new FlowAnswerBy("person", FlowService.AnswerCommand), answer.By);
        Assert.Empty(questions[1].Answers);
    }

    /// <summary>
    /// A counted answer a configuration gave is spent across sessions as within one: <c>retry</c> given its one time,
    /// the run cut off, and at the resume the same question is given the entry's <c>then</c> - never the counted answer
    /// again, which would let a configuration go on for ever across resumes.
    /// </summary>
    [Fact]
    public async Task ACountedAnswerTheConfigurationSpent_IsNotGivenAgainAfterAResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: fold
                of: made
                answers:
                  foldNewRows:
                    answer: retry
                    times: 1
                    then: fail
              - name: made
                type: create-agent
                agent: worker.md
            """);
        var lacking = FlowStepResult.Standing(new FlowDryRun(RequestStanding.NeedsConsent, [ConsentKind.FoldNewRows], [new FlowNamed(ConsentKind.FoldNewRows, ["row 12"])], [], "1 new row"));
        var runner = new Runner().OnAsync("fold", (run, cancellationToken) => run.Attempt == 1
            ? Task.FromResult(lacking)
            : new TaskCompletionSource<FlowStepResult>().Task.WaitAsync(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(Token);
            await runner.StartedAsync("fold", attempt: 2).WaitAsync(Bound, Token);

            // The crash, while the attempt the configured retry made runs.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("fold", _ => lacking), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            var fold = coordinator.Instances["fold"];

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(3, fold.Attempt);
            Assert.Equal(FlowInstanceState.Failed, fold.State);
            Assert.Equal("foldNewRows", fold.EndedByQuestion);
        }

        var questions = harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions;

        Assert.Equal(["retry", "fail"], questions.Select(question => Assert.Single(question.Answers).Answer));
        Assert.All(questions, question => Assert.Equal(new FlowAnswerBy("configuration", Where: "step 'fold'"), question.Answers[0].By));
    }

    /// <summary>
    /// A run a failure's stop ended goes on at the resume from its records alone: the failure that ended it runs again as
    /// a new attempt, what it blocked and what the run ended before are drawn again, and the run ends done - never taken
    /// as done over the failure, nor left with work NotRun that the stop alone kept from running.
    /// </summary>
    [Fact]
    public async Task ARunAStopEnded_RunsItsFailureAgainAtTheResume_AndWhatTheStopLeftNotRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
                onFailure: stop
              - name: after
                type: orient
                dependsOn: [broke]
              - name: slow
                type: build
              - name: later
                type: orient
                dependsOn: [slow]
            """);
        var runner = new Runner()
            .On("broke", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .Hold("slow");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);

            // The failure's ending is read before the build's: what the build frees is drawn while the run stops.
            await runner.StartedAsync("slow").WaitAsync(Bound, Token);
            runner.Complete("slow");

            Assert.Equal(FlowRunStatus.Failed, (await session.WaitAsync(Bound, Token)).Status);
        }

        var stood = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

        Assert.Equal(("Failed", "endedRun"), (stood["broke"].State, stood["broke"].Failure));
        Assert.Equal(("NotRun", "DependencyFailed"), (stood["after"].State, stood["after"].NotRunCause));
        Assert.Equal(("NotRun", "RunEnded"), (stood["later"].State, stood["later"].NotRunCause));

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done", end.Summary);
            Assert.Equal(["broke", "later", "after"], next.Started);
            Assert.Equal(2, coordinator.Instances["broke"].Attempt);
        }

        var file = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal("Done", file.Status);
        Assert.Equal(["broke", "slow", "later", "after"], file.Steps.Select(step => step.Instance));
        Assert.All(file.Steps, step => Assert.Equal(("Done", null, null), (step.State, step.Failure, step.NotRunCause)));
    }

    /// <summary>
    /// A group whose member's stop ended the run stands open over what the stop left - the failure and what it blocked -
    /// and is never ended done over them: the resume runs the member again, draws what it blocked, and ends the group
    /// done once they have.
    /// </summary>
    [Fact]
    public async Task AGroupAStopLeftUnfinished_StandsOpen_AndTheResumeFinishesIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: broke
                    type: orient
                    onFailure: stop
                  - name: side
                    type: orient
                    dependsOn: [broke]
              - name: after
                type: orient
                dependsOn: [work]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("broke", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke")), new RunnerFacts(), records: records);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["work"].State);
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["work.broke", "work.side", "after"], next.Started);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["work"].State);
        }
    }

    /// <summary>
    /// A failure the run passed over is said so in the step's own record the moment it is decided, so a resume - which
    /// takes the step's own record over the index - reads it passed over: what depends on it runs, and the run is done
    /// with it counted.
    /// </summary>
    [Fact]
    public async Task AFailurePassedOver_IsPassedOverStill_AfterACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: flaky
                type: orient
                onFailure: continue
              - name: slow
                type: build
              - name: after
                type: orient
                dependsOn: [flaky, slow]
            """);
        var runner = new Runner()
            .On("flaky", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "flaked"))
            .Hold("slow");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            _ = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "flaky", Failure: FlowFailure.PassedOver })).WaitAsync(Bound, Token);

            // The crash, with the build still running.
        }

        Assert.Equal("passedOver", harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("flaky"))!.Failure);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 step failed and was passed over: flaky", end.Summary);
            Assert.Equal(["flaky"], end.PassedOver);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        }
    }

    /// <summary>
    /// The answers a step's questions were given are read back with its record: the attempt a resume runs again is
    /// given them, as the attempt the answer made was, and the record keeps them.
    /// </summary>
    [Fact]
    public async Task TheAnswersAStepWasGiven_AreGivenToTheAttemptAResumeRunsAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: fold
                type: fold
                of: made
                dependsOn: [made]
            """);
        var lacking = FlowStepResult.Standing(new FlowDryRun(RequestStanding.NeedsConsent, [ConsentKind.FoldNewRows], [new FlowNamed(ConsentKind.FoldNewRows, ["row 12"])], [], "1 new row"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var end = await TestAdvice.Coordinator(definition, new Runner().On("fold", _ => lacking), new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var held = new Runner().Hold("fold");
        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, held, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "allow", null, out _, FlowService.AnswerCommand));
            _ = coordinator.RunAsync(Token);
            await held.StartedAsync("fold").WaitAsync(Bound, Token);

            // The crash, while the attempt the answer let go on runs.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        // The answer carries its question's kind and the attempt it was given to, so the attempt a resume runs again
        // knows what it answers and each attempt serves only its own.
        Assert.Equal([new FlowAnswerGiven("q1", "allow", Kind: "foldNewRows", Attempt: 1)], next.Answers["fold@2"]);
        Assert.Equal([new FlowAnswerGiven("q1", "allow", Kind: "foldNewRows", Attempt: 1)], harness.OrchestrationStore.ReadStepRecord(Path.Combine(layout.InstanceDirectory("fold", "a1"), OrchestratorLayout.StepRecordFileName))!.Answers);
    }

    /// <summary>
    /// The handoff a limit's question wrote survives the crash that comes while the question waits: a step paused on
    /// its own question keeps it, and the answer <c>retry</c> begins the next attempt told why the one before it ended.
    /// </summary>
    [Fact]
    public async Task TheHandoffALimitsQuestionWrote_SurvivesTheCrashWhileTheQuestionWaits()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var end = await TestAdvice.Coordinator(
                definition,
                new Runner().On("think", _ => FlowStepResult.AtLimit("turns", "20 turns")),
                new RunnerFacts(),
                records: records).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var next = new Runner().On("think", run => FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "retry", null, out _, FlowService.AnswerCommand));

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);

            // The resumed attempt was told why the one before it ended: the engine's one-line handoff of the limit.
            Assert.Contains("reached its turns", next.Given[2], StringComparison.Ordinal);
        }
    }

    /// <summary>A work item that is JSON null is read back null, never Missing: the item a resume runs again is the one the run expanded.</summary>
    [Fact]
    public async Task AWorkItemThatIsNull_IsReadBackNull()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: round
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: work
                    type: reason
                    prompt: work.md
                    outputs: work.json
            """);
        var runner = new Runner()
            .Hold("round[0].work")
            .On("plan", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": [null, "b"]}""")));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("round[0].work").WaitAsync(Bound, Token);
            await runner.StartedAsync("round[1].work").WaitAsync(Bound, Token);
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var (instance, item) = next.Items[0];

        Assert.Equal("round[0].work", instance);
        Assert.Equal((true, false), (item.IsNull, item.IsMissing));
    }

    /// <summary>
    /// A machine step that fails while a pause records what it left running owes its policy to the next session, and
    /// its own record says so: a resume by a new engine makes the policy - here, passing it over - from that record.
    /// </summary>
    [Fact]
    public async Task AFailureOwedByAPause_IsMadeByTheResume_FromItsRecord()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
                onFailure: continue
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var runner = new Runner().Hold("gate");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate").WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            runner.Fail("gate", "a leg failed");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal("owed", harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("gate"))!.Failure);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 step failed and was passed over: gate", end.Summary);
            Assert.Equal(["after"], next.Started);
        }

        Assert.Equal("passedOver", harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("gate"))!.Failure);
    }

    /// <summary>
    /// An ending whose handler is at its bound waits on the question the bound asked, its other handlers owed until the
    /// answer: a resume that goes on beside the question raises nothing of it again and asks nothing again, and the
    /// session that answers it takes the ending as the answer says.
    /// </summary>
    [Fact]
    public async Task AnEndingWaitingOnItsBound_IsNotRaisedAgainByALaterSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
              - name: after
                type: orient
                dependsOn: [build]
              - name: side
                type: build
            """);
        var failing = new Runner().On("build", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red")).Hold("side");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, failing, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Contains("q1")).WaitAsync(Bound, Token);
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await session.WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal("q1", harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("build+2"))!.Question);

        // The resume goes on beside the question - the build the stop stopped runs again - and raises nothing of the
        // ending that waits on it.
        var (_, _, beside) = Records("r1", temp.Path, definition);

        using (beside)
        {
            var next = new Runner();
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: beside).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(["q1"], end.OpenQuestions.Select(question => question.Id));
            Assert.Equal(["side"], next.Started);
        }

        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "accept", null, out _, FlowService.AnswerCommand));

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("q1", coordinator.Instances["build+2"].HandledBy);
        }

        Assert.Equal(["q1"], harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Select(question => question.Id));
    }

    /// <summary>
    /// What raised a handler is read back from the handler's record: a handler a crash cut off runs again at the resume
    /// and, ending, settles the failure it was raised for - which counts as handled, so what depends on it runs.
    /// </summary>
    [Fact]
    public async Task AHandlerACrashCutOff_SettlesItsSourceAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: build
                on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner().On("build", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red")).Hold("fix");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("fix").WaitAsync(Bound, Token);

            // The crash, while the handler runs.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
            Assert.Equal(["fix", "after"], next.Started);
        }
    }

    /// <summary>
    /// A bound answered fail gives up the handlers its ending still owed, in the source's own record: the failure goes to
    /// its own policy, and no later session finds a handler owed and raises it, or asks the bound again.
    /// </summary>
    [Fact]
    public async Task ABoundAnsweredFail_LeavesNothingOwedForALaterSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
            """);
        var failing = new Runner().On("build", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, failing, new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "fail", null, out _, FlowService.AnswerCommand));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal([new FlowHandlerState("fix", "passed")], harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("build+2"))!.Handlers);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Empty(next.Started);
        }

        Assert.Equal(["q1"], harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Select(question => question.Id));
    }

    /// <summary>
    /// A member's failure its group took is said in the member's own record: a crash while the group's other members
    /// run leaves the group open, and the resume ends it failed once they have ended - never done over the failure.
    /// </summary>
    [Fact]
    public async Task AFailureAGroupTook_FailsTheGroupStill_AfterACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: gate
                    type: orient
                  - name: slow
                    type: build
              - name: after
                type: orient
                dependsOn: [work]
            """);
        var runner = new Runner()
            .On("gate", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .Hold("slow");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "work.gate", Failure: FlowFailure.TakenByGroup })).WaitAsync(Bound, Token);

            // The crash, with the group's other member still running.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(["work"], end.Failed);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["work.slow"].State);
            Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["after"].State);
        }
    }

    /// <summary>
    /// Every redirect the run owes is in its records, in the order decided - not the first alone - and a resume by a new
    /// engine makes each in its turn: the second, queued behind the first, is made once the first is.
    /// </summary>
    [Fact]
    public async Task EveryRedirectOwed_IsWrittenAndMadeInItsTurn_ByAResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
              - name: round
                steps:
                  - name: member
                    type: build
              - name: tail
                type: orient
              - name: mendone
                type: orient
                on: {step: one, outcome: failure}
                then: round
              - name: mendtwo
                type: orient
                on: {step: two, outcome: failure}
                then: tail
            """);
        var runner = new Runner()
            .On("one", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"))
            .On("two", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"))
            .Hold("round.member");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Redirects is { Count: 2 }).WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            runner.Complete("round.member");

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal(["mendone", "mendtwo"], harness.OrchestrationStore.ReadFlow(layout)!.Redirects!.Select(redirect => redirect.Handler));

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["round+2.member", "tail+2"], next.Started);
        }

        Assert.Null(harness.OrchestrationStore.ReadFlow(layout)!.Redirects);
    }

    /// <summary>
    /// Which of two waiting steps was drawn first is the run's own order, kept in each step's record (<c>drawnIn</c>): a
    /// resume ranks them as the session before did, so an agent's making drawn before a reader declared ahead of it
    /// still goes first, never overtaken because the new session found both waiting at once.
    /// </summary>
    [Fact]
    public async Task TheOrderWaitingStepsWereDrawnIn_IsKeptAcrossAResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: orient
              - name: second
                type: orient
              - name: late
                type: orient
                dependsOn: [second]
              - name: quick
                type: orient
              - name: making
                type: create-agent
                agent: worker.md
                dependsOn: [quick]
            """);
        var runner = new Runner().Hold("first").Hold("second");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(records);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "making", DrawnIn: not null })).WaitAsync(Bound, Token);
            runner.Complete("second");
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "late", DrawnIn: not null })).WaitAsync(Bound, Token);

            // The crash, the making and the reader drawn after it both waiting on the claim the first reader holds.
        }

        var making = harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("making"))!.DrawnIn;
        var late = harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("late"))!.DrawnIn;

        Assert.True(making < late, $"the making was drawn in {making}, the reader in {late}");

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["first", "making", "late"], next.Started);
        }
    }

    /// <summary>
    /// The issues a step reported while the run stopped are owed in its own record, and the issue a triage instance was
    /// raised for is in that instance's record: a resume by a new engine raises the owed triage, and one a crash cut off
    /// runs again with its issue.
    /// </summary>
    [Fact]
    public async Task IssuesOwedAndTheIssueATriageTakes_AreReadBackFromTheRecords()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: broke
                type: orient
                onFailure: stop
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
        var issue = new FlowPreExistingReport("a broken test", "what it is", "src/Parser.cs", "read the file and saw it", false);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            // The failure ends the run as the issue is read: its triage is owed.
            var first = new Runner()
                .On("broke", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
                .On("think", run => FlowStepResult.Ended(passed: true, 0, preExisting: [issue]));

            Assert.Equal(FlowRunStatus.Failed, (await TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal([issue], harness.OrchestrationStore.ReadStepRecord(layout.AgentStepRecordFile("a1", "think"))!.IssuesOwed);

        var held = new Runner().Hold("triage");
        var (_, _, raising) = Records("r1", temp.Path, definition);

        using (raising)
        {
            _ = TestAdvice.Coordinator(definition, held, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: raising).RunAsync(Token);
            await held.StartedAsync("triage").WaitAsync(Bound, Token);

            // The crash, while the owed triage runs.
        }

        Assert.Null(harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("think"))!.IssuesOwed);
        Assert.Equal(issue, harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("triage"))!.Issue);

        var next = new Runner().On("triage", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject
        {
            ["course"] = "unproven",
            ["title"] = run.Issue!.Title,
            ["description"] = "what it is",
            ["why"] = "not related to the work",
            ["where"] = new JsonArray("src/Parser.cs"),
            ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "src/Parser.cs", ["lines"] = "10-14", ["quote"] = "the broken thing" },
        }));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal([("broke", null), ("triage", "a broken test")], held.Issues);
        Assert.Equal([("triage", "a broken test")], next.Issues);
    }

    /// <summary>
    /// A refusal whose only obstacle was a held lock keeps its cause in the step's own record: the run that ends on it,
    /// its retries spent, ends incomplete (21) from the records alone, and a resume reads the cause back.
    /// </summary>
    [Fact]
    public async Task ARefusalOverAHeldLock_KeepsItsCauseInItsRecord_AndTheRunEndsIncomplete()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: ci-read
            """);
        var runner = new Runner().On("holding", run => new FlowStepResult { Asked = null, Passed = false, Exit = HarnessExit.Refused, Cause = OutcomeCause.LockHeld });
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        FlowSessionEnd end;

        using (records)
        {
            end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records).RunAsync(Token).WaitAsync(Bound, Token);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(nameof(OutcomeCause.LockHeld), harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("holding"))!.Cause);
        Assert.Equal(HarnessExit.Incomplete, FlowService.ExitOf(end, flow));

        var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition));

        Assert.Equal(OutcomeCause.LockHeld, coordinator.Instances["holding"].Cause);
    }

    /// <summary>
    /// The issue a triage lists is in its end's one write, in the one order - its record, then the run's state and
    /// status, then the run's file of issues: a crash before that file leaves the triage's end written, and a resume
    /// lists the issue from it, once; a resume after it lists nothing again.
    /// </summary>
    [Fact]
    public async Task AnIssueATriageListed_IsInItsEndsOneWrite_AndListedOnceByAResume()
    {
        using var temp = new TempDirectory();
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new Runner()
            .On("think", run => FlowStepResult.Ended(passed: true, 0, preExisting: [new FlowPreExistingReport("a broken test", "what it is", "src/Parser.cs", "read the file and saw it", false)]))
            .On("triage", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject
            {
                ["course"] = "list",
                ["title"] = run.Issue!.Title,
                ["description"] = "what it is",
                ["why"] = "not related to the work",
                ["where"] = new JsonArray("src/Parser.cs"),
                ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "src/Parser.cs", ["lines"] = "10-14", ["quote"] = "the broken thing" },
            }));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var none = File.ReadAllText(layout.PreExistingIssuesFile);
        IReadOnlyList<PreExistingIssue>? atTheEnd = null;

        using (records)
        {
            var watched = new Intercepted(records, (kind, instance, to, snapshot) =>
            {
                if (kind is FlowChangeKind.Step && instance == "triage" && to == nameof(FlowInstanceState.Done))
                {
                    atTheEnd = snapshot.Issues;
                }
            });

            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal(["a broken test"], atTheEnd!.Select(issue => issue.Title));

        // The crash, between the triage's record and the run's file of issues, written after it in the same change.
        File.WriteAllText(layout.PreExistingIssuesFile, none);

        for (var resume = 0; resume < 2; resume++)
        {
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).RunAsync(Token).WaitAsync(Bound, Token)).Status);
            }

            var listed = harness.OrchestrationStore.ReadPreExistingIssues(layout)!.Issues;

            Assert.Equal([("pe-1", "a broken test", "think")], listed.Select(issue => (issue.Id, issue.Title, issue.FoundBy)));
        }
    }

    /// <summary>
    /// An issue a triage answered fix for whose recovery was never raised - a crash came between the triage's end and
    /// the raise - is given to the recovery by the resume, from the triage's record, and counted fixed once it is.
    /// </summary>
    [Fact]
    public async Task AFixWhoseRecoveryWasNeverRaised_IsGivenToItByAResume()
    {
        using var temp = new TempDirectory();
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
              - name: tell
                type: pause
                always: true
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new Runner()
            .On("think", run => FlowStepResult.Ended(passed: true, 0, preExisting: [new FlowPreExistingReport("a broken test", "what it is", "src/Parser.cs", "read the file and saw it", false)]))
            .On("triage", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject
            {
                ["course"] = "fix",
                ["title"] = run.Issue!.Title,
                ["description"] = "what it is",
                ["why"] = "not related to the work",
                ["where"] = new JsonArray("src/Parser.cs"),
                ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "src/Parser.cs", ["lines"] = "10-14", ["quote"] = "the broken thing" },
            }));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var cut = new Cut(records, int.MaxValue);
        var triageDone = 0;

        using (records)
        {
            // How many writes the run makes up to the triage's end, the write that records it among them.
            var counted = new Intercepted(cut, (kind, instance, to, _) =>
            {
                if (kind is FlowChangeKind.Step && instance == "triage" && to == nameof(FlowInstanceState.Done))
                {
                    triageDone = cut.Made + 1;
                }
            });

            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: counted).RunAsync(Token).WaitAsync(Bound, Token);
        }

        Assert.True(triageDone > 0, "the triage ended done");

        // The same run, cut right after the triage's end: the recovery it asks for is never raised.
        using var crashed = new TempDirectory();
        var (crashedHarness, crashedLayout, crashedRecords) = Records("r1", crashed.Path, definition);

        using (crashedRecords)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: new Cut(crashedRecords, triageDone)).RunAsync(Token).WaitAsync(Bound, Token);
        }

        Assert.Equal(nameof(FlowInstanceState.Done), crashedHarness.OrchestrationStore.ReadStepRecord(crashedLayout.AgentStepRecordFile("a2", "triage"))!.State);
        Assert.Null(crashedHarness.OrchestrationStore.ReadFlow(crashedLayout)!.Steps.FirstOrDefault(step => step.Instance == "recover"));

        var next = new Runner();
        var (_, _, again) = Records("r1", crashed.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(crashedHarness, crashedLayout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover"].State);
            Assert.Equal(
                "what was there before: triage: fixed - a broken test (src/Parser.cs)",
                coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        Assert.Equal(["recover.mend"], next.Started);
    }

    /// <summary>
    /// Which visit an instance is, is read from its record - never worked out again from its id: the recovery's visits
    /// are counted for each failure it takes, and a resume holds each failure to the recovery's bound by its own count.
    /// </summary>
    [Fact]
    public async Task TheRecoverysVisits_AreCountedForEachFailure_AcrossACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              maxVisits: 2
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: build
            steps:
              - name: first
                type: orient
                onFailure: recover
              - name: second
                type: orient
                onFailure: recover
                dependsOn: [first]
            """);

        // Each fails on its first visit; the second fails on its second too.
        Runner Scripted()
            => new Runner()
                .On("first", run => run.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red") : FlowStepResult.Ended(passed: true, 0))
                .On("second", run => run.Visit <= 2 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red") : FlowStepResult.Ended(passed: true, 0));

        var runner = Scripted().Hold("recover+2.mend");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("recover+2.mend").WaitAsync(Bound, Token);

            // The crash, while the recovery's first visit for the second failure runs.
        }

        Assert.Equal(1, harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("recover+2"))!.Visit);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            // The second failure of 'second' is the recovery's second visit for it - within its bound - and never a third.
            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Empty(end.OpenQuestions);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+3"].State);
        }
    }

    /// <summary>
    /// The records are taken in the order the run made them, never sorted again: with ten visits and more of a step,
    /// the newest is still the one its name reads, and what depends on it reads that visit.
    /// </summary>
    [Fact]
    public async Task TenVisitsAndMore_AreTakenUpInTheOrderTheRunMadeThem()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 12
              - name: after
                type: orient
                dependsOn: [build]
                when: build.code == 0
            """);
        var runner = new Runner().OnAsync("build", (run, cancellationToken) => run.Visit switch
        {
            <= 10 => Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red")),
            _ => new TaskCompletionSource<FlowStepResult>().Task.WaitAsync(cancellationToken),
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("build+11").WaitAsync(Bound, Token);

            // The crash, while the eleventh visit runs.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["build+11", "after"], next.Started);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        }
    }

    /// <summary>
    /// A repeat's iterations are taken up in the order the run made them: with ten and more, the newest is the one its
    /// until reads, and the loop goes on from it - never from the ninth, which an ordinal sort puts last.
    /// </summary>
    [Fact]
    public async Task TenIterationsAndMore_GoOnFromTheNewest()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: attempt.ok
                  maxIterations: 12
                steps:
                  - name: attempt
                    type: orient
            """);
        var runner = new Runner().OnAsync("attempt", (run, cancellationToken) => run.Iteration switch
        {
            <= 10 => Task.FromResult(FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"ok": false}"""))),
            _ => new TaskCompletionSource<FlowStepResult>().Task.WaitAsync(cancellationToken),
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("rounds#11.attempt").WaitAsync(Bound, Token);

            // The crash, while the eleventh iteration runs.
        }

        var next = new Runner().On("attempt", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"ok": true}""")));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["rounds#11.attempt"], next.Started);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["rounds"].State);
        }
    }

    /// <summary>
    /// A loop the run was sent back to is its own visit - rounds+2, a member like any other, never an iteration of
    /// rounds - and its iterations are taken up under it.
    /// </summary>
    [Fact]
    public async Task ALoopVisitedAgain_IsTakenUpAsItsOwnVisit()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: attempt.ok
                  maxIterations: 3
                steps:
                  - name: attempt
                    type: orient
              - name: verify
                type: orient
                dependsOn: [rounds]
              - name: mend
                type: orient
                on: {step: verify, outcome: failure}
                then: rounds
            """);
        var ok = JsonNode.Parse("""{"ok": true}""");
        var runner = new Runner()
            .On("verify", run => run.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red") : FlowStepResult.Ended(passed: true, 0))
            .OnAsync("attempt", (run, cancellationToken) => run.Instance == "rounds#1.attempt"
                ? Task.FromResult(FlowStepResult.Ended(passed: true, 0, output: ok))
                : new TaskCompletionSource<FlowStepResult>().Task.WaitAsync(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("rounds+2#1.attempt").WaitAsync(Bound, Token);

            // The crash, while the loop's second visit runs its first iteration.
        }

        var next = new Runner()
            .On("attempt", run => FlowStepResult.Ended(passed: true, 0, output: ok))
            .On("verify", run => FlowStepResult.Ended(passed: true, 0));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["rounds+2#1.attempt", "verify+2"], next.Started);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["rounds+2"].State);
        }
    }

    /// <summary>
    /// A block that failed holds the records of its members, and they are taken up in its scope: the failure its member
    /// handed it ended the run, and the resume runs the block again as a new visit, whole.
    /// </summary>
    [Fact]
    public async Task AFailedBlocksMembers_AreTakenUp_AndTheBlockRunsAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: gate
                    type: orient
                  - name: side
                    type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var first = new Runner().On("gate", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));

            Assert.Equal(FlowRunStatus.Failed, (await TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token)).Status);
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            Assert.Equal(["work+2.gate", "work+2.side"], next.Started);
            Assert.Equal(FlowFailure.TakenByGroup, coordinator.Instances["work.gate"].Failure);
        }
    }

    /// <summary>
    /// A write a session's start holds says the run exactly as it stood when its change was taken: what was spent, and the
    /// pause, held by value beside the grants of that moment, never what changed before the write was made. A run paused
    /// on its budget's question is offered more between sessions, and a runner that outlived its attempt then reports a
    /// turn with no cost: the next session's start holds its writes, the answer raises the grant, the late turn meets the
    /// reserve under the new grant - and the held writes are made as they stood, the session going on to ask again, never
    /// refused as a record whose reserve was met past the grants it holds.
    /// </summary>
    [Fact]
    public async Task AWriteHeldAtASessionsStart_SaysTheRunAsItStood_NeverWhatWasSpentSince()
    {
        using var temp = new TempDirectory();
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
              - name: after
                type: orient
                dependsOn: [think]
            """);
        IFlowRunEvents? kept = null;
        var runner = new Runner().On("think", run =>
        {
            if (kept is null)
            {
                kept = run.Events;
                run.Events.Used(new FlowTurnSpend(new AgentUsage(500, 0, 0, 0, 0, 0), null, Uncounted: "no price for the first turn"));
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var written = new List<FlowSnapshot>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: new Intercepted(records, (_, _, _, snapshot) => written.Add(snapshot)));
            var first = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            var asked = Assert.Single(coordinator.OpenQuestions);

            Assert.Equal((FlowRunStatus.Paused, "runBudget"), (first.Status, asked.Kind));

            // An answer offered between sessions, then a turn a runner that outlived its attempt reports with no cost.
            var offered = coordinator.OfferAnswerAsync(asked.Id, "more");
            kept!.Used(new FlowTurnSpend(new AgentUsage(10, 0, 0, 0, 0, 0), null, Uncounted: "a late turn came with no cost"));
            written.Clear();

            var second = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowHandedOver.Taken, (await offered.WaitAsync(Bound, Token)).How);
            Assert.Equal(FlowRunStatus.Paused, second.Status);
            Assert.Equal(["q1 runBudget answered more", "q2 runBudget open "], coordinator.Questions.Select(question => $"{question.Id} {question.Kind} {question.State} {string.Join("/", question.Given.Select(given => given.Answer))}"));
        }

        // The session's first write, held at its start, keeps the run as it stood then: no reserve met past the grant it holds.
        Assert.Equal((500L, "no price for the first turn", (int?)0, 0), (written[0].Spent.Tokens, written[0].Spent.Uncounted, written[0].Spent.ReserveMetAt, written[0].BudgetGranted));

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal((1, 1, "no price for the first turn", 510L), (flow.Spent.ReserveMetAt, flow.BudgetGranted, flow.Spent.Uncounted, flow.Spent.Tokens));
    }

    /// <summary>
    /// The grant a run's reserve was met under is read strictly: one below the first grant, or past the grants the run
    /// was given, is no record; none at all is a run whose reserve nothing met past its count, as every record written
    /// before the mark was kept is read.
    /// </summary>
    [Fact]
    public void AReserveMetAtAGrantTheRunWasNeverGiven_IsNoRecord()
    {
        static FlowFile Holding(int? met, int granted)
            => new(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(2, 0, 0, ReserveMetAt: met), granted, [], [], DateTimeOffset.UnixEpoch);

        Assert.Equal<string?>(
            [null, null, "its budget's reserve was met at a negative grant", "its budget's reserve was met at grant 2, past the 1 it was granted"],
            new[] { Holding(null, 0), Holding(1, 1), Holding(-1, 0), Holding(2, 1) }.Select(file => file.Problem()));
    }

    /// <summary>A record's state is read by the engine's one strict reader of its names: one it does not have is refused, never taken for a step that runs again.</summary>
    [Fact]
    public void AStateTheEngineDoesNotHave_IsRefused_NeverTakenForOneThatRunsAgain()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var state = new FlowResumeState(
            new FlowFile(1, "r1", "flow", FlowRunContext.DigestOf(definition), new Dictionary<string, string>(), "Done", new FlowBudgetRecord(0, 0, 0), 0, [new FlowStepRecord("one", "one", false, "Finished", 1, 1, [], [], "orient")], [], DateTimeOffset.UnixEpoch),
            [],
            [],
            new Dictionary<string, string>(),
            [],
            []);

        var refused = Assert.Throws<InvalidOperationException>(() => TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: state));

        Assert.Equal("'Finished' is not one of the FlowInstanceState names a run's records hold: NotStarted, Running, Done, Skipped, Failed, Paused, Stopped, NotRun.", refused.Message);
    }

    /// <summary>
    /// A resume never ends done over a step it never drew: a record of a failure nothing decided - which this engine never
    /// leaves, for a failure is recorded owed until something decides it - leaves what depends on it waiting, and the
    /// session says so, failed - its last record too, which says the standing the session ends with, never one read again
    /// of what it left.
    /// </summary>
    [Fact]
    public async Task AResumeNeverEndsDone_OverAStepItNeverDrew()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
              - name: after
                type: orient
                dependsOn: [broke]
            """);
        var state = new FlowResumeState(
            new FlowFile(1, "r1", "flow", FlowRunContext.DigestOf(definition), new Dictionary<string, string>(), "Failed", new FlowBudgetRecord(0, 0, 0), 0, [new FlowStepRecord("broke", "broke", false, "Failed", 1, 1, [], [], "orient", Exit: HarnessExit.CommandFailed, Error: "it broke")], [], DateTimeOffset.UnixEpoch),
            [],
            [],
            new Dictionary<string, string>(),
            [],
            []);

        var (harness, layout, records) = Records("r1", temp.Path, definition);
        FlowSessionEnd end;

        using (records)
        {
            end = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: state, records: records).RunAsync(Token).WaitAsync(Bound, Token);
        }

        var (events, _) = FlowEventLog.Read(harness.FileSystem, layout.EventsFile);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal("failed; the session ended with steps that never ended: after", end.Summary);
        Assert.Equal(nameof(FlowRunStatus.Failed), harness.OrchestrationStore.ReadFlow(layout)!.Status);
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Failed), end.Summary), (events[^1].Kind, events[^1].To, events[^1].Detail));
    }

    /// <summary>
    /// A crash at every cut point of the coordinator's writes - after each record it hands its records, whole - leaves
    /// records a resume goes on from as the run would have gone on: a failure a handler takes and sends back, one passed
    /// over, a limit the configuration answers more once, and what depends on them. Whichever write was the last, the
    /// resume ends the run done, every step where the run uncut left it, the configured answer given once.
    /// </summary>
    [Fact]
    public async Task ACrashAtEveryCutPoint_IsGoneOnFromAsTheRunWouldHaveGoneOn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
              - name: flaky
                type: orient
                onFailure: continue
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                answers:
                  turnLimit:
                    answer: more
                    times: 1
                    then: fail
              - name: after
                type: orient
                dependsOn: [build, flaky, think]
            """);

        Runner Scripted()
            => new Runner()
                .On("build", run => run.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red") : FlowStepResult.Ended(passed: true, 0))
                .On("flaky", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "flaked"))
                .On("think", run => run.Answers.Count == 0 ? FlowStepResult.AtLimit("turns") with { StoredConversation = true } : FlowStepResult.Ended(passed: true, 0));

        async Task<(FlowSessionEnd End, IReadOnlyList<FlowStepRecord> Steps, IReadOnlyList<FlowQuestionEntry> Questions, int Writes)> RunCutAsync(int writes)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            var cut = new Cut(records, writes);

            using (records)
            {
                // The run as far as the cut lets its records go: the engine goes on in memory, and nothing it does after
                // the cut reaches the disk - as nothing does once its process has ended.
                _ = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: cut).RunAsync(Token).WaitAsync(Bound, Token);
            }

            if (writes == int.MaxValue)
            {
                return (null!,harness.OrchestrationStore.ReadFlow(layout)!.Steps, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, cut.Made);
            }

            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                var end = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).RunAsync(Token).WaitAsync(Bound, Token);
                return (end, harness.OrchestrationStore.ReadFlow(layout)!.Steps, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, cut.Made);
            }
        }

        // Each step as it stands, in instance order, with the answers the run's questions were given and the status the
        // session ended with: one line, so a cut that leaves anything else says which write it was.
        static string Standing(FlowSessionEnd? end, IReadOnlyList<FlowStepRecord> steps, IReadOnlyList<FlowQuestionEntry> questions)
            => $"{end?.Status.ToString() ?? "Done"} | "
                + string.Join(", ", steps.OrderBy(step => step.Instance, StringComparer.Ordinal).Select(step => $"{step.Instance} {step.State} {step.Failure} {step.HandledBy}"))
                + " | " + string.Join(", ", questions.Select(question => $"{question.Id} {question.State} {string.Join("/", question.Answers.Select(answer => answer.Answer))}"));

        var uncut = await RunCutAsync(int.MaxValue);
        var expected = Standing(null, uncut.Steps, uncut.Questions);

        Assert.Equal("Done | after Done  , build Failed  fix, build+2 Done  , fix Done  , flaky Failed passedOver , think Done   | q1 answered more", expected);

        for (var writes = 1; writes < uncut.Writes; writes++)
        {
            var (end, steps, questions, _) = await RunCutAsync(writes);

            var actual = Standing(end, steps, questions);

            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                Assert.Fail($"a crash after write {writes} of {uncut.Writes} was gone on from otherwise than the run would have gone on:\nexpected {expected}\nactual   {actual}");
            }
        }
    }

    /// <summary>
    /// The reserve a run budgeted in dollars met whatever its count says - by a part whose cost could not be counted, or
    /// by a launch the run's share ended - is kept in <c>flow.json</c> with what was spent, never in the engine's memory
    /// alone: a crash at any write from the first that holds it - the part on disk, or the launch's end - with the
    /// budget's check not yet made, or made and its question not yet written, is gone on from by a resume that asks once,
    /// as the run uncut asked, before anything starts again - never by running the step past the reserve to meet it a
    /// second time; and once a grant of more is recorded the run goes on to its end and asks nothing more.
    /// </summary>
    /// <param name="by">What meets the reserve: <c>uncounted</c>, a part whose cost could not be counted; <c>share</c>, a launch the run's share ended.</param>
    [Theory]
    [InlineData("uncounted")]
    [InlineData("share")]
    public async Task AReserveMetWhateverTheCountSays_IsAskedOnceAtTheResumeAfterACrash_AndAGrantGoesOn(string by)
    {
        const string Why = "no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)";
        const string Asked = "Paused | started none | q1 runBudget open ";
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
              - name: after
                type: orient
                dependsOn: [think]
            """);

        // The conversation reports what it spent once, and its launch meets the reserve once, in the run's first session:
        // every later attempt - a resume's among them, for what the first spent is on disk - goes on in it, reports nothing
        // more and ends.
        Runner Scripted(bool first = false)
            => new Runner().On("think", run =>
            {
                if (!first)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                first = false;

                if (by == "share")
                {
                    run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 44.0));
                    return FlowStepResult.AtTheRunsReserve("'think' spent what was left of the run's budget before its reserve");
                }

                run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 2.0));
                run.Events.Used(new FlowTurnSpend(new AgentUsage(500, 0, 0, 0, 0, 0), null, Uncounted: Why));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        // Where the write the reserve is first met in is: the part on disk, or the write that records the launch's end.
        bool Meets(FlowChangeKind kind, FlowSnapshot snapshot)
            => by == "share" ? kind == FlowChangeKind.Handoff : snapshot.Spent.Uncounted is not null;

        static string Standing(FlowSessionEnd end, IReadOnlyList<string> started, IReadOnlyList<FlowQuestionEntry> questions)
            => $"{end.Status} | started {(started.Count == 0 ? "none" : string.Join(", ", started))} | "
                + string.Join(", ", questions.Select(question => $"{question.Id} {question.Kind} {question.State} {string.Join("/", question.Answers.Select(answer => answer.Answer))}"));

        async Task<(string Standing, int Writes, int Met)> RunCutAsync(TempDirectory temp, int writes)
        {
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            var cut = new Cut(records, writes, Meets);
            FlowSessionEnd end;

            using (records)
            {
                end = await TestAdvice.Coordinator(definition, Scripted(first: true), new RunnerFacts(), records: cut).RunAsync(Token).WaitAsync(Bound, Token);
            }

            // The run uncut says what its one session started as none, for only a resume's starts are looked at.
            IReadOnlyList<string> started = [];

            if (writes != int.MaxValue)
            {
                var (_, _, again) = Records("r1", temp.Path, definition);
                var resumed = Scripted();

                using (again)
                {
                    end = await TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).RunAsync(Token).WaitAsync(Bound, Token);
                }

                started = resumed.Started;
            }

            return (Standing(end, started, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions), cut.Made, cut.Marked ?? 0);
        }

        using var whole = new TempDirectory();
        var uncut = await RunCutAsync(whole, int.MaxValue);

        Assert.Equal(Asked, uncut.Standing);
        Assert.InRange(uncut.Met, 1, uncut.Writes - 1);

        for (var writes = uncut.Met; writes < uncut.Writes; writes++)
        {
            using var temp = new TempDirectory();
            var (actual, _, _) = await RunCutAsync(temp, writes);

            if (actual != Asked)
            {
                Assert.Fail($"a crash after write {writes} of {uncut.Writes}, the reserve met from write {uncut.Met}, was gone on from otherwise than asking once:\n{actual}");
            }
        }

        // The reserve met on disk and nothing after it, the resume asking; then more answered and recorded: the run goes on
        // to its end and asks nothing more.
        using var crashed = new TempDirectory();

        Assert.Equal(Asked, (await RunCutAsync(crashed, uncut.Met)).Standing);

        var (harness, layout, records) = Records("r1", crashed.Path, definition);
        var granted = Scripted();
        FlowSessionEnd end;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, granted, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: records);

            Assert.True(coordinator.TryAnswer("q1", "more", null, out var problem, FlowService.AnswerCommand), problem);
            end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
        }

        Assert.Equal("Done | started think, after | q1 runBudget answered more", Standing(end, granted.Started, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions));
    }

    /// <summary>The loop of the deciding-step resume tests: review, revise and commit, its until read on what revise did, deciding at review.</summary>
    private static WorkflowDefinition DecidingLoop(int bound, bool accepts)
        => Parse($$"""
            name: flow{{(accepts ? "\nanswers:\n  loopBound: accept" : string.Empty)}}
            steps:
              - name: fix
                repeat:
                  until: 'revise.done ?? false'
                  maxIterations: {{bound}}
                  decideAfter: review
                steps:
                  - name: review
                    type: orient
                  - name: revise
                    type: orient
                    dependsOn: [review]
                  - name: commit
                    type: orient
                    dependsOn: [revise]
            """);

    /// <summary>
    /// A loop that decides after a step decides once for that step's visit, and a resume never decides it again over
    /// what has run since: the first session read its until at review, before revise turned it true, and went on; the
    /// crash came while the iteration's commit ran, and the resume finishes the iteration and makes the next one - it
    /// never reads the until again on the iteration as it now stands, which would end the loop the first session went on
    /// with.
    /// </summary>
    [Fact]
    public async Task ALoopsDecisionAtItsDecidingStep_IsTheResumesToo_NeverReadAgainOverWhatRanSince()
    {
        using var temp = new TempDirectory();
        var definition = DecidingLoop(bound: 2, accepts: true);
        var first = new Runner()
            .On("revise", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["done"] = true }))
            .Hold("commit");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(Token);
            await first.StartedAsync("fix#1.commit").WaitAsync(Bound, Token);

            // The crash, with the commit running and revise's done standing.
        }

        var next = new Runner().On("revise", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["done"] = true }));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            // The first iteration ran to its end, none of it withdrawn, and the second was made and decided at its own
            // review - at the loop's bound, which its answers accept, so its rest never ran.
            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["fix#1.commit", "fix#2.review"], next.Started);
            Assert.DoesNotContain(coordinator.Instances, instance => instance.Key.StartsWith("fix#1.", StringComparison.Ordinal) && instance.Value.State != FlowInstanceState.Done);
            Assert.Equal((FlowInstanceState.NotRun, FlowNotRunCause.LoopDecided), (coordinator.Instances["fix#2.revise"].State, coordinator.Instances["fix#2.revise"].NotRunCause));
        }
    }

    /// <summary>
    /// A loop that asked at its bound where its deciding step ended asks once: the session ends paused with the question
    /// open, the resume finds it still open rather than asking again, and the answer <c>more</c> runs the rest of that
    /// iteration once - then the next iteration, which asks at its own deciding step.
    /// </summary>
    [Fact]
    public async Task ABoundAskedAtTheDecidingStep_IsAskedOnce_AndMoreRunsTheRestOfTheIterationOnceAfterAResume()
    {
        using var temp = new TempDirectory();
        var definition = DecidingLoop(bound: 1, accepts: false);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var end = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var bound = Assert.Single(coordinator.OpenQuestions);

            Assert.Equal("loopBound", bound.Kind);
            Assert.True(coordinator.TryAnswer(bound.Id, "more", null, out _));

            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(["fix#1.revise", "fix#1.commit", "fix#2.review"], next.Started);
            Assert.Equal(2, coordinator.Questions.Count);
        }
    }

    /// <summary>
    /// A decision read at a loop's deciding step is written before what follows from it, and a session that ends between
    /// the two - the decision on disk, the rest of the ending iteration not yet NotRun, or the bound's question not yet
    /// asked - is gone on from by a resume that makes what follows as the session that read it would have: the rest
    /// NotRun and the loop ended, or the question asked with nothing more of the iteration started. Never a loop that
    /// hangs over an iteration nothing ends, nor one that runs the rest its decision held and then stalls on a question
    /// never asked.
    /// </summary>
    /// <param name="decided">The decision the crash comes right after: <c>ends</c>, the review clean; <c>asks</c>, at the loop's bound of one.</param>
    [Theory]
    [InlineData(FlowLoopDecision.Ends)]
    [InlineData(FlowLoopDecision.Asks)]
    public async Task ADecisionWrittenBeforeWhatFollowsFromIt_IsFollowedByTheResume_AsTheRunUncutWouldHave(string decided)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fix
                repeat:
                  until: 'review.clean ?? false'
                  maxIterations: 1
                  decideAfter: review
                steps:
                  - name: review
                    type: orient
                  - name: revise
                    type: orient
                    dependsOn: [review]
              - name: after
                type: orient
                dependsOn: [fix]
            """);

        Runner Scripted()
            => new Runner().On("review", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["clean"] = decided == FlowLoopDecision.Ends }));

        // Each step as it stands, in instance order, with the run's questions and the status its session ended with.
        static string Standing(FlowSessionEnd end, IReadOnlyList<FlowStepRecord> steps, IReadOnlyList<FlowQuestionEntry> questions)
            => $"{end.Status} | "
                + string.Join(", ", steps.OrderBy(step => step.Instance, StringComparer.Ordinal).Select(step => $"{step.Instance} {step.State} {step.NotRunCause}"))
                + " | " + string.Join(", ", questions.Select(question => $"{question.Id} {question.Kind} {question.State}"));

        string uncut;
        using (var whole = new TempDirectory())
        {
            var (store, place, records) = Records("r1", whole.Path, definition);

            using (records)
            {
                var end = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: records).RunAsync(Token).WaitAsync(Bound, Token);
                uncut = Standing(end, store.OrchestrationStore.ReadFlow(place)!.Steps, store.OrchestrationStore.ReadFlowQuestions(place)?.Questions ?? []);
            }
        }

        Assert.Equal(
            decided == FlowLoopDecision.Ends
                ? "Done | after Done , fix Done , fix#1 Done , fix#1.review Done , fix#1.revise NotRun LoopDecided | "
                : "Paused | fix Paused , fix#1 Running , fix#1.review Done  | q1 loopBound open",
            uncut);

        int written;
        using (var counted = new TempDirectory())
        {
            // Where the decision first reaches the disk: the run that wrote it, every write counted, to find that one.
            var (_, _, records) = Records("r1", counted.Path, definition);
            var counting = new Cut(records, int.MaxValue, marks: (_, snapshot) => snapshot.Steps.Any(step => step.Decided?.To == decided));

            using (records)
            {
                _ = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: counting).RunAsync(Token).WaitAsync(Bound, Token);
            }

            written = counting.Marked ?? throw new InvalidOperationException($"no write held the decision '{decided}'");
        }

        using var crashed = new TempDirectory();
        var (harness, layout, cutRecords) = Records("r1", crashed.Path, definition);

        using (cutRecords)
        {
            // The run again, its records cut right after the decision's write: what followed it never reached the disk.
            _ = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: new Cut(cutRecords, written)).RunAsync(Token).WaitAsync(Bound, Token);
        }

        Assert.Equal(decided, harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "fix#1").Decided?.To);

        var next = Scripted();
        var (_, _, again) = Records("r1", crashed.Path, definition);

        using (again)
        {
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).RunAsync(Token).WaitAsync(Bound, Token);

            // The resume made what followed from the decision, and nothing the decision held started.
            Assert.Equal(uncut, Standing(end, harness.OrchestrationStore.ReadFlow(layout)!.Steps, harness.OrchestrationStore.ReadFlowQuestions(layout)?.Questions ?? []));
            Assert.Equal(decided == FlowLoopDecision.Ends ? ["after"] : [], next.Started);
        }
    }

    /// <summary>
    /// The inputs a use's with filled are the use's own from the session that filled them: a resume takes them back from
    /// the use's record, never fills them again from what the with reads now - a text that changed since, here, which a
    /// step of the use still to run would otherwise read in their place.
    /// </summary>
    [Fact]
    public async Task TheInputsAUseFilled_AreTakenBackByAResume_NeverFilledAgain()
    {
        using var temp = new TempDirectory();
        var pipeline = """
            name: pipeline
            inputs:
              - name: title
                kind: text
                required: true
            steps:
              - name: first
                type: orient
              - name: second
                type: orient
                dependsOn: [first]
                when: 'input.title == "the first session''s"'
            """;
        var definition = WorkflowResolver.Resolve(
            Parse("""
                name: flow
                texts:
                  title: texts/title.md
                steps:
                  - name: items
                    use: ./pipeline/pipeline.yml
                    with:
                      title: '{text.title}'
                """),
            "flow",
            path => path == "flow/pipeline/pipeline.yml" ? pipeline : null).Definition;
        var first = new Runner().Hold("first");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records, workflowFile: (_, _) => "the first session's");
            _ = coordinator.RunAsync(Token);
            await first.StartedAsync("items.first").WaitAsync(Bound, Token);

            // The crash, with the use's first step running on the inputs its with filled.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The text the with reads changed since: the use's steps still read what the first session filled.
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, workflowFile: (_, _) => "changed since");
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["items.first", "items.second"], next.Started);
        }
    }

    /// <summary>The recovery that puts right a step working in an agent, and takes what it put right into that agent.</summary>
    private const string TakingIn = """
        name: flow
        maxOpenAgents: 3
        recover:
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
          - name: two
            type: create-agent
            agent: worker.md
          - name: check
            type: build
            in: two
            dependsOn: [two]
            onFailure: recover
          - name: long
            type: build
            in: two
            dependsOn: [two]
        """;

    /// <summary>
    /// A take-in of the recovery's source that waits for its agent's tree - another step of that agent still runs on it -
    /// when the run is paused stays raised and unstarted, and so does the redirect it holds back: the resume runs it once,
    /// on the agent its record names, and only then sends the failed step back to run again; nothing is raised twice.
    /// </summary>
    [Fact]
    public async Task ATakeInThatWaitsWhenTheRunPauses_RunsOnceAtTheResume_ThenItsStepRunsAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(TakingIn);
        var runner = new Runner()
            .On("check", run => run.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "leg 'windows' ended Red (20)") : FlowStepResult.Ended(passed: true, 0))
            .Hold("long");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var running = coordinator.RunAsync(Token);

            // The take-in is raised as the recovery sends the check back, and waits: the long step holds the agent's tree.
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.take-in")).WaitAsync(Token);
            coordinator.RequestPause("command");
            runner.Complete("long");

            Assert.Equal(FlowRunStatus.Paused, (await running.WaitAsync(Token)).Status);
        }

        Assert.DoesNotContain("recover.take-in", runner.Started);
        Assert.DoesNotContain("check+2", runner.Started);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Token)).Status);
            Assert.Equal([new FlowTargetRecord("a1", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["recover.take-in"].Targets);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["check+2"].State);
            Assert.DoesNotContain(coordinator.Instances.Keys, instance => instance.StartsWith("recover+2", StringComparison.Ordinal) || instance == "recover.take-in+2");
        }

        Assert.Equal(["recover.take-in", "check+2"], next.Started);
    }

    /// <summary>
    /// A take-in of the recovery's source is raised in the very write that holds the redirect sending its step back: the
    /// write before it holds neither. So a crash just before that write leaves neither - the resume decides the send-back
    /// again and raises one take-in - and a crash just after it leaves both: either way the resume runs the take-in once,
    /// then sends the step back to run again, and the run holds one take-in.
    /// </summary>
    [Fact]
    public async Task ATakeInIsRaisedInTheWriteOfItsRedirect_AndACrashOnEitherSideOfItRunsItOnce()
    {
        var definition = Parse(TakingIn);
        Runner Failing() => new Runner().On("check", run => run.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "leg 'windows' ended Red (20)") : FlowStepResult.Ended(passed: true, 0));
        var snapshots = new List<FlowSnapshot>();
        int raisedAt;

        using (var whole = new TempDirectory())
        {
            var (_, _, records) = Records("r1", whole.Path, definition);

            using (records)
            {
                var cut = new Cut(new Intercepted(records, (_, _, _, snapshot) => snapshots.Add(snapshot)), int.MaxValue, (_, snapshot) => snapshot.Steps.Any(step => step.Instance == "recover.take-in"));

                Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, Failing(), new RunnerFacts(), records: cut).RunAsync(Token).WaitAsync(Token)).Status);
                raisedAt = cut.Marked!.Value;
            }
        }

        var at = snapshots.FindIndex(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.take-in"));

        Assert.Contains(snapshots[at].Redirects ?? [], redirect => redirect.SentBack == "check");
        Assert.DoesNotContain(snapshots[at - 1].Redirects ?? [], redirect => redirect.SentBack == "check");

        foreach (var cutAt in new[] { raisedAt - 1, raisedAt })
        {
            using var crashed = new TempDirectory();
            var (harness, layout, records) = Records("r1", crashed.Path, definition);

            using (records)
            {
                _ = await TestAdvice.Coordinator(definition, Failing(), new RunnerFacts(), records: new Cut(records, cutAt)).RunAsync(Token).WaitAsync(Token);
            }

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps;

            Assert.Equal(cutAt == raisedAt, steps.Any(step => step.Instance == "recover.take-in"));

            var next = new Runner();
            var (_, _, again) = Records("r1", crashed.Path, definition);

            using (again)
            {
                var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

                Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Token)).Status);
                Assert.Equal(FlowInstanceState.Done, coordinator.Instances["check+2"].State);
                Assert.Single(coordinator.Instances.Values, instance => instance.Step.Name == "take-in");
            }

            Assert.Single(next.Started, instance => instance == "recover.take-in");
            Assert.True(next.Started.IndexOf("recover.take-in") < next.Started.IndexOf("check+2"), string.Join(", ", next.Started));
        }
    }

    /// <summary>The run's records, cut: the writes up to the cut reach the disk, and none after it - a process ended there.</summary>
    /// <param name="inner">The records the writes up to the cut reach.</param>
    /// <param name="writes">How many writes reach them.</param>
    /// <param name="marks">What a change and its snapshot hold whose write's number <see cref="Marked"/> says, the first such; null where none is looked for.</param>
    private sealed class Cut(IFlowRecords inner, int writes, Func<FlowChangeKind, FlowSnapshot, bool>? marks = null) : IFlowRecords
    {
        private int _made;

        /// <summary>How many writes the run handed its records, cut or not.</summary>
        public int Made => _made;

        /// <summary>The number of the first write whose change and snapshot hold what <c>marks</c> looks for; null where none did.</summary>
        public int? Marked { get; private set; }

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            var made = Interlocked.Increment(ref _made);

            if (Marked is null && marks?.Invoke(kind, snapshot) == true)
            {
                Marked = made;
            }

            if (made <= writes)
            {
                inner.Write(kind, snapshot, instance, from, to, attempt, detail);
            }
        }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                inner.Question(questions, refused);
            }
        }

        public void Updates(FlowUpdatesFile updates)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                inner.Updates(updates);
            }
        }

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                inner.AffectedTests(entries);
            }
        }

        public void Flush()
        {
            if (Volatile.Read(ref _made) <= writes)
            {
                inner.Flush();
            }
        }
    }

    /// <summary>
    /// The run's records, each change written through and kept with whether its snapshot says the engine is starting, and the
    /// first end of a pass told: the start ends no pass, so the first is the loop's first wait.
    /// </summary>
    private sealed class PassWatched(IFlowRecords inner) : IFlowRecords
    {
        private readonly List<(FlowChangeKind Kind, bool Starting)> _written = [];

        /// <summary>Completes once a pass of the loop has ended.</summary>
        public TaskCompletionSource Flushed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Every change written so far, in order, with whether it said the engine is starting.</summary>
        public List<(FlowChangeKind Kind, bool Starting)> Written
        {
            get
            {
                lock (_written)
                {
                    return [.. _written];
                }
            }
        }

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            lock (_written)
            {
                _written.Add((kind, snapshot.Starting));
            }

            inner.Write(kind, snapshot, instance, from, to, attempt, detail);
        }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
            => inner.Question(questions, refused);

        public void Updates(FlowUpdatesFile updates)
            => inner.Updates(updates);

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
            => inner.AffectedTests(entries);

        public void Flush()
        {
            inner.Flush();
            _ = Flushed.TrySetResult();
        }

        public void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
            => inner.Stand(standing, leftSought);

        public void Unstand()
            => inner.Unstand();
    }

    /// <summary>
    /// The run's records, each change written through and kept with what its snapshot says of the engine - then told to the
    /// test (<see cref="AfterAWrite"/>) - and each standing a start takes written through and kept with the run's state as it
    /// left it.
    /// </summary>
    /// <param name="inner">The records written through.</param>
    /// <param name="read">Reads the run's state; null where the test keeps none.</param>
    private sealed class Standings(IFlowRecords inner, Func<FlowFile?>? read = null) : IFlowRecords
    {
        private readonly List<(FlowChangeKind Kind, bool Starting, DateTimeOffset? StoppingSince, FlowPauseRecord? Pause)> _written = [];
        private readonly List<(int Writes, FlowFile Flow)> _stood = [];

        /// <summary>What is done once a change is written through: its kind, and whether it said the engine is starting.</summary>
        public Action<FlowChangeKind, bool>? AfterAWrite { get; set; }

        /// <summary>Every change written so far, in order, with what it said of the engine.</summary>
        public List<(FlowChangeKind Kind, bool Starting, DateTimeOffset? StoppingSince, FlowPauseRecord? Pause)> Written
        {
            get
            {
                lock (_written)
                {
                    return [.. _written];
                }
            }
        }

        /// <summary>Each standing written, with how many changes were written before it and the run's state as it left it.</summary>
        public List<(int Writes, FlowFile Flow)> Stood
        {
            get
            {
                lock (_written)
                {
                    return [.. _stood];
                }
            }
        }

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            lock (_written)
            {
                _written.Add((kind, snapshot.Starting, snapshot.StoppingSince, snapshot.Pause));
            }

            inner.Write(kind, snapshot, instance, from, to, attempt, detail);
            AfterAWrite?.Invoke(kind, snapshot.Starting);
        }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
            => inner.Question(questions, refused);

        public void Updates(FlowUpdatesFile updates)
            => inner.Updates(updates);

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
            => inner.AffectedTests(entries);

        public void Flush()
            => inner.Flush();

        public void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
        {
            inner.Stand(standing, leftSought);

            if (read?.Invoke() is { } flow)
            {
                lock (_written)
                {
                    _stood.Add((_written.Count, flow));
                }
            }
        }

        /// <summary>What is done once a standing is put back through, from inside the putting back.</summary>
        public Action? AfterPuttingBack { get; set; }

        public void Unstand()
        {
            inner.Unstand();
            AfterPuttingBack?.Invoke();
        }
    }

    /// <summary>The account of each attempt a crash cut off - none read from its stream - doing what the test asks as the second is asked for.</summary>
    /// <param name="second">What is done as the second attempt's account is asked for.</param>
    private sealed class AskingAtTheSecondCut(Action second) : IFlowStreamAccount
    {
        private int _asked;

        /// <summary>How many attempts' accounts were asked for.</summary>
        public int Asked => Volatile.Read(ref _asked);

        public string? Account(FlowStepRun run) => null;

        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _asked) == 2)
            {
                second();
            }

            return Task.FromResult<FlowCutAttempt?>(null);
        }
    }

    /// <summary>The run's records, each change shown to the test before it is written through - which may fail it there.</summary>
    private sealed class Intercepted(IFlowRecords inner, Action<FlowChangeKind, string?, string?, FlowSnapshot> before) : IFlowRecords
    {
        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            before(kind, instance, to, snapshot);
            inner.Write(kind, snapshot, instance, from, to, attempt, detail);
        }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
            => inner.Question(questions, refused);

        public void Updates(FlowUpdatesFile updates)
            => inner.Updates(updates);

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
            => inner.AffectedTests(entries);

        public void Flush()
            => inner.Flush();
    }

    /// <summary>The run's records, watched: each change is written through, and a test waits on the change it times.</summary>
    private sealed class Watched(IFlowRecords inner) : IFlowRecords
    {
        private readonly List<(Func<FlowSnapshot, bool> Holds, TaskCompletionSource Seen)> _waits = [];
        private readonly List<FlowSnapshot> _written = [];

        /// <summary>Completes once a change is written - or has been - whose snapshot <paramref name="holds"/> says.</summary>
        public Task SeenAsync(Func<FlowSnapshot, bool> holds)
        {
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_waits)
            {
                if (_written.Any(holds))
                {
                    seen.TrySetResult();
                }
                else
                {
                    _waits.Add((holds, seen));
                }
            }

            return seen.Task;
        }

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            inner.Write(kind, snapshot, instance, from, to, attempt, detail);

            lock (_waits)
            {
                _written.Add(snapshot);

                foreach (var (holds, seen) in _waits.Where(wait => wait.Holds(snapshot)))
                {
                    seen.TrySetResult();
                }
            }
        }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
            => inner.Question(questions, refused);

        public void Updates(FlowUpdatesFile updates)
            => inner.Updates(updates);

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
            => inner.AffectedTests(entries);

        public void Flush()
            => inner.Flush();
    }

    /// <summary>The owner of a run is claimed at the start of a session: a live owner refuses it, a dead one is reclaimed and said, and the run is released where its session leaves it.</summary>
    [Fact]
    public void TheOwnerIsClaimed_ALiveOwnerRefusesAndADeadOneIsReclaimed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var owner = new FlowRunOwner(harness.OrchestrationStore, harness.Identity);

        _ = owner.Claim(layout);

        var held = harness.OrchestrationStore.ReadOwner(layout);

        Assert.NotNull(held);
        Assert.Equal(Environment.ProcessId, held.ProcessId);

        var identity = Substitute.For<IProcessIdentity>();

        // A live owner: another process that still stands.
        identity.CurrentMachine.Returns(held!.Machine);
        identity.IsAlive(Arg.Any<int>(), Arg.Any<string?>()).Returns(true);

        var refused = Assert.Throws<HarnessException>(() => new FlowRunOwner(harness.OrchestrationStore, identity).Claim(layout));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("owned by a live engine", refused.Message, StringComparison.Ordinal);

        // A dead one: reclaimed and said.
        identity.IsAlive(Arg.Any<int>(), Arg.Any<string?>()).Returns(false);
        identity.CurrentId.Returns(99);
        identity.Current.Returns((string?)"stamp");
        var reclaimed = new FlowRunOwner(harness.OrchestrationStore, identity).Claim(layout);

        Assert.NotNull(reclaimed);
        Assert.Contains("reclaimed", reclaimed, StringComparison.Ordinal);
        Assert.Equal(99, harness.OrchestrationStore.ReadOwner(layout)!.ProcessId);

        new FlowRunOwner(harness.OrchestrationStore, identity).Release(layout);

        Assert.Null(harness.OrchestrationStore.ReadOwner(layout));
    }

    /// <summary>A runner that answers each step as its test scripted it, holding open the steps the test wants to time.</summary>
    private sealed class Runner : IFlowStepRunner
    {
        private readonly Dictionary<string, TaskCompletionSource<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _starts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>>> _asyncScripts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _asking = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in order.</summary>
        public List<string> Started { get; } = [];

        /// <summary>The handoff each attempt was given, by attempt number from 1.</summary>
        public Dictionary<int, string?> Given { get; } = new();

        /// <summary>Each item a work step saw, in order.</summary>
        public List<string> ItemsWorked { get; } = [];

        /// <summary>The item each instance was given, as the run holds it, in the order asked.</summary>
        public List<(string Instance, FlowValue Item)> Items { get; } = [];

        /// <summary>The answers each attempt was given, by instance and attempt.</summary>
        public Dictionary<string, IReadOnlyList<FlowAnswerGiven>> Answers { get; } = new(StringComparer.Ordinal);

        /// <summary>The pre-existing issue each instance was given to triage, in the order asked; null for every other step.</summary>
        public List<(string Instance, string? Issue)> Issues { get; } = [];

        public Task StartedAsync(string instance)
            => StartOf(instance).Task;

        /// <summary>Completes once the runner has been asked for <paramref name="attempt"/> of <paramref name="instance"/>.</summary>
        public Task StartedAsync(string instance, int attempt)
            => StartOf($"{instance}@{attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)}").Task;

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run and may hold it on a task of its own.</summary>
        public Runner OnAsync(string step, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> script)
        {
            _asyncScripts[step] = script;
            return this;
        }

        private TaskCompletionSource StartOf(string instance)
        {
            lock (_starts)
            {
                if (!_starts.TryGetValue(instance, out var started))
                {
                    started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _starts.Add(instance, started);
                }

                return started;
            }
        }

        private TaskCompletionSource<FlowStepResult> Gate(string instance)
        {
            lock (_gates)
            {
                if (!_gates.TryGetValue(instance, out var gate))
                {
                    gate = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _gates.Add(instance, gate);
                }

                return gate;
            }
        }

        public Runner Hold(string step)
        {
            _ = Gate(step);
            return this;
        }

        public Runner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        public Runner Asking(string step)
        {
            _ = _asking.Add(step);
            return this;
        }

        public void Complete(string instance)
            => Gate(instance).TrySetResult(FlowStepResult.Ended(passed: true, 0));

        /// <summary>Ends the held <paramref name="instance"/> failed, with <paramref name="error"/>.</summary>
        public void Fail(string instance, string error)
            => Gate(instance).TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error));

        public Runner HandsOff(string step, string account)
        {
            _handoffs[step] = account;
            return this;
        }

        private readonly Dictionary<string, string?> _handoffs = new(StringComparer.Ordinal);

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (_starts)
            {
                Started.Add(run.Instance);
                Items.Add((run.Instance, run.Item));
                Issues.Add((run.Instance, run.Issue?.Title));
                Answers[$"{run.Instance}@{run.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)}"] = run.Answers;
                StartOf(run.Instance).TrySetResult();
                StartOf($"{run.Instance}@{run.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)}").TrySetResult();
                Given[run.Attempt] = run.Handoff;

                if (run.Step.Name == "work")
                {
                    ItemsWorked.Add(run.Item.AsTemplateText());
                }
            }

            if (_asyncScripts.TryGetValue(run.Step.Name, out var held))
            {
                return held(run, cancellationToken);
            }

            if (_asking.Contains(run.Step.Name))
            {
                return Task.FromResult(FlowStepResult.AtLimit("turns"));
            }

            if (_scripts.TryGetValue(run.Step.Name, out var script))
            {
                return Task.FromResult(script(run));
            }

            if (_gates.TryGetValue(run.Instance, out var gate) || _gates.TryGetValue(run.Step.Name, out gate))
            {
                return HeldAsync(gate.Task, run, cancellationToken);
            }

            return Task.FromResult(FlowStepResult.Ended(passed: true, 0));
        }

        /// <summary>A held step's answer: its gate's, or - for a reason step the engine asks for its handoff - the attempt ended by the turn its client answers.</summary>
        private static async Task<FlowStepResult> HeldAsync(Task<FlowStepResult> gate, FlowStepRun run, CancellationToken cancellationToken)
        {
            if (run.Telling is not { } telling)
            {
                return await gate.WaitAsync(cancellationToken);
            }

            var first = await Task.WhenAny(gate, telling.Handoff.WhenAsked).WaitAsync(cancellationToken);
            return first == gate ? await gate : FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off");
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (_handoffs)
            {
                return Task.FromResult(_handoffs.TryGetValue(run.Step.Name, out var account) ? account : null);
            }
        }
    }

    /// <summary>The facts every run of these tests asks of its runners.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }
}
