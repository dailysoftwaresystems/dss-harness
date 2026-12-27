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

    /// <summary>
    /// <paramref name="caller"/>, the workflow of the directory 'flow', resolved against the files
    /// <paramref name="readFile"/> reads: a used file its reader refuses is a problem of the resolution, and a row never
    /// takes a definition whose resolution said one.
    /// </summary>
    private static WorkflowDefinition Resolved(WorkflowDefinition caller, Func<string, string?> readFile)
    {
        var (definition, problems) = WorkflowResolver.Resolve(caller, "flow", readFile);

        Assert.Empty(problems);
        return definition;
    }

    /// <summary>The run's records in a directory of their own.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of(run, definition)));
    }

    /// <summary>What a run left, taken up under <paramref name="definition"/> as the repository's entry: the records read, reconciled, and handed back with the handoffs of its stopped steps.</summary>
    private static FlowResumeState TakeUp(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

    /// <summary>
    /// A step's output is the run's however deep it nests - 1,001 levels, one past the most .NET writes left to itself, and
    /// 20,000: kept on one line in its file and in the step's record, for an indent a level would make a file grow as the square of the depth, and
    /// no file of the run past what a few copies of it take, read into a question's words, written with the run's records, taken up from them, read again by the steps after
    /// it and said by the run's report. Done in a child, so a reading or a writing that went one call per level would end that
    /// child, never this run.
    /// </summary>
    [Fact]
    public async Task AStepsOutput_IsTheRuns_HoweverDeepItNests()
    {
        var answer = await ChildRun.MethodAsync(typeof(FlowResumeTests), nameof(OutputDeep), Token);

        Assert.Equal(new ChildRunAnswer(0, "1001: Paused, asked whole, on one line, in its record, taken up, Paused, read whole, reported whole\n20000: Paused, asked whole, on one line, in its record, taken up, Paused, read whole, reported whole\n", string.Empty), answer);
    }

    /// <summary><see cref="AStepsOutput_IsTheRuns_HoweverDeepItNests"/>'s child.</summary>
    private static async Task<string> OutputDeep()
    {
        var said = new System.Text.StringBuilder();

        foreach (var deep in new[] { 1_001, 20_000 })
        {
            using var temp = new TempDirectory();
            var definition = Parse("""
                name: flow
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: hold
                    type: pause
                    question: "go on with {think.tree}?"
                    options: [go]
                    dependsOn: [think]
                  - name: after
                    type: pause
                    question: "and on with {think.tree}?"
                    options: [go]
                    dependsOn: [hold]
                """);
            var tree = new string('[', deep) + new string(']', deep);
            var (harness, layout, records) = Records("r1", temp.Path, definition);

            using (records)
            {
                var first = TestAdvice.Coordinator(
                    definition,
                    new Runner().On("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: DssHarness.Core.Json.JsonDepth.ParseNode($"{{\"tree\":{tree}}}"))),
                    new RunnerFacts(),
                    records: records);
                said.Append(System.Globalization.CultureInfo.InvariantCulture, $"{deep}: {(await first.EndsAsync(Token)).Status}, {(first.OpenQuestions.Single().Problem.Contains(tree, StringComparison.Ordinal) ? "asked whole" : first.OpenQuestions.Single().Problem)}, ");
            }

            var state = TakeUp(harness, layout, definition);
            var kept = File.ReadAllText(Assert.Single(Directory.GetFiles(temp.Path, OrchestratorLayout.StepOutputFileName, SearchOption.AllDirectories)));
            said.Append(kept == $"{{\"tree\":{tree}}}\n" ? "on one line, " : "kept otherwise, ");
            var record = File.ReadAllText(Assert.Single(Directory.GetFiles(temp.Path, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories), file => file.Contains("think", StringComparison.Ordinal) || File.ReadAllText(file).Contains(tree, StringComparison.Ordinal)));
            said.Append(record.Contains($"\n  \"output\": {{\"tree\":{tree}}},\n", StringComparison.Ordinal) ? "in its record, " : "in its record otherwise, ");
            said.Append(Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories).Where(file => new FileInfo(file).Length > 100_000 + (4L * tree.Length)).Select(Path.GetFileName).ToList() is [_, ..] large ? $"too large: {string.Join(", ", large)}, " : string.Empty).Append("taken up, ");

            using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
            {
                var second = TestAdvice.Coordinator(
                    definition,
                    new Runner(),
                    new RunnerFacts(),
                    resume: state,
                    records: again);
                Assert.True(second.TryAnswer("q1", "go", null, out var problem), problem);
                said.Append((await second.EndsAsync(Token)).Status).Append(", ").Append(second.OpenQuestions.Single().Problem.Contains(tree, StringComparison.Ordinal) ? "read whole, " : $"read {second.OpenQuestions.Single().Problem}, ");
            }

            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var reported = System.Text.Json.JsonSerializer.Serialize(flow, DssHarness.Core.Output.ReportJson.LineOptions);
            said.Append(reported.Contains(tree, StringComparison.Ordinal) ? "reported whole\n" : "reported otherwise\n");
        }

        return said.ToString();
    }

    /// <summary>
    /// A take-up goes on with the definition the resume read once it claimed the run, handed to it, never reading
    /// 'definition.json' again: one gone since that read takes nothing from the resume. Red where the take-up reads the
    /// definition again (FlowResume.Load), which refuses the run as one holding no definition to go on with.
    /// </summary>
    [Fact]
    public async Task ATakeUp_GoesOnWithTheDefinitionTheResumeRead_NeverReadingItAgain()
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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var frozen = harness.OrchestrationStore.ReadDefinition(layout)!;
        File.Delete(layout.DefinitionFile);

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, frozen);

        Assert.Equal(["holding"], taken.Said().File.Steps.Select(step => step.Instance));
        Assert.False(File.Exists(layout.DefinitionFile));
    }

    /// <summary>
    /// A take-up over a run whose events this process cannot read fails (16) in the store's words naming the run's events -
    /// the one reading of them every reader goes through - before anything of the run is written, never the file's own
    /// failure raised past it: no write is asked at all, whether or not it would change the state's bytes. Red where the
    /// take-up reads the events past the store's door (FlowResume.Load's own read of them), which raises the file's failure
    /// as it came; red too where it reads them after its write of the state (FlowResume.Load's WriteFlowOver), a write seen.
    /// </summary>
    [Fact]
    public async Task ATakeUpOverEventsThatCannotBeRead_FailsInTheStoresWords_NothingWritten()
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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.True(File.Exists(layout.EventsFile));
        var frozen = harness.OrchestrationStore.ReadDefinition(layout)!;
        var state = File.ReadAllBytes(layout.FlowFile);
        var written = new List<string>();
        var held = new Held(new Writing(harness.FileSystem, written.Add), layout.EventsFile);

        var refused = Assert.Throws<HarnessException>(() => new FlowResume(new OrchestrationStore(held, harness.Output), layout, held).Load(definition, frozen));

        Assert.Equal(
            (HarnessExit.FileFailed, $"'{layout.EventsFile}', {OrchestrationStore.EventsKind}, could not be read: {Held.Why}. Nothing was changed."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(written);
        Assert.Equal(state, File.ReadAllBytes(layout.FlowFile));
    }

    /// <summary>
    /// A take-up over a run whose agents' directory, or an agent's in it, is a link - to another run's agent's steps among what
    /// it leads to - is refused (13), naming the link and where it leads, before anything is written: the records behind it are
    /// never read, nor passed over, which would take their steps up again as never run. Red where the take-up lists the run's
    /// agents and goes on past the link (FlowResume.StepRecords through OrchestratorLayout.RefuseAnAgentLink).
    /// </summary>
    /// <param name="whole">Whether the link stands at the agents' directory, rather than at an agent's in it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATakeUpOverALinkAmongTheRunsAgents_IsRefused_NothingWritten(bool whole)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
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
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        var kept = elsewhere.Combine("kept");
        Directory.CreateDirectory(Path.Combine(kept, OrchestratorLayout.StepsDirectoryName));
        var link = whole ? layout.AgentsDirectory : layout.AgentDirectory("a1");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        TestLinks.DirectoryLink(link, kept);
        var frozen = harness.OrchestrationStore.ReadDefinition(layout)!;
        var state = File.ReadAllBytes(layout.FlowFile);
        var written = new List<string>();
        var files = new Writing(harness.FileSystem, written.Add);

        var refused = Assert.Throws<HarnessException>(() => new FlowResume(new OrchestrationStore(files, harness.Output), layout, files).Load(definition, frozen));

        Assert.Equal((HarnessExit.Refused, $"No agent of '{layout.Name}' is reached through a link: '{link}' is a link to '{harness.FileSystem.ResolveLinks(link)}'. Nothing was read, written or run through it; remove the link, or put the agent's directory back in its place."), (refused.ExitCode, refused.Message));
        Assert.Empty(written);
        Assert.Equal(state, File.ReadAllBytes(layout.FlowFile));
        Assert.Equal([Path.Combine(kept, OrchestratorLayout.StepsDirectoryName)], Directory.EnumerateFileSystemEntries(kept));
        TestLinks.RemoveDirectoryLink(link);
    }

    /// <summary>
    /// A session's records open the run's event log on the read its take-up made through the store's door
    /// (FlowResumeState.EventsRead): the session reads its events once, so a log that changes between two reads can never
    /// be read two ways, nor fail the second in its own words. Red where the records read the events again as they open the
    /// log (FlowRunRecords), a second read.
    /// </summary>
    [Fact]
    public async Task ASessionsRecords_OpenTheEventsOnTheTakeUpsRead_ReadingThemOnce()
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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.True(File.Exists(layout.EventsFile));
        var counted = new CountedReads(harness.FileSystem, layout.EventsFile);
        var store = new OrchestrationStore(counted, harness.Output);
        var frozen = store.ReadDefinition(layout)!;
        var taken = new FlowResume(store, layout, counted).Load(definition, frozen);

        using (new FlowRunRecords(counted, store, layout, FlowRunContext.Resumed(frozen, taken.File), events: taken.EventsRead))
        {
            Assert.Equal(1, counted.Reads);
        }

        Assert.NotEmpty(Assert.NotNull(taken.EventsRead).Events);
    }

    /// <summary>
    /// A take-up's state made otherwise than by a take-up's read holds no read of the events (FlowResumeState.EventsRead
    /// null), and a session's records handed it read the run's events themselves, once - never an empty read standing for a
    /// log that holds events, which would begin the session's events again at the first. Red where the state's read of the
    /// events defaults to an empty one, which the records take for the log's.
    /// </summary>
    [Fact]
    public async Task AStateMadeWithNoTakeUpsRead_HoldsNone_AndTheSessionsRecordsReadTheEventsThemselves()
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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var counted = new CountedReads(harness.FileSystem, layout.EventsFile);
        var store = new OrchestrationStore(counted, harness.Output);
        var frozen = store.ReadDefinition(layout)!;
        var state = new FlowResumeState(store.ReadFlow(layout)!, [], [], new Dictionary<string, string>());

        Assert.Null(state.EventsRead);

        using (new FlowRunRecords(counted, store, layout, FlowRunContext.Resumed(frozen, state.File), events: state.EventsRead))
        {
            Assert.Equal(1, counted.Reads);
        }
    }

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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            var first = coordinator.OpenQuestions.Single();

            Assert.Contains("cheaper", first.Problem, StringComparison.Ordinal);

            File.WriteAllText(bar, "Prefer the safer answer.\n");

            Assert.True(coordinator.TryAnswer(first.Id, "approve", null, out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            var first = coordinator.OpenQuestions.Single();

            Assert.Equal("formats x targets, both directions", first.Problem);

            File.WriteAllText(closure, "formats x targets x tiers, both directions");

            Assert.True(coordinator.TryAnswer(first.Id, "approve", null, out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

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

        var end = await failing.EndsAsync(Token);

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
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("rebase", (run, cancellationToken) => run.Target == "a2"
            ? Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success))
            : never.Hand(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(Token);
            await runner.StartedAsync("rebase", attempt: 2);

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
            var end = await coordinator.EndsAsync(Token);
            var rebase = coordinator.Instances["rebase"];

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["a3"], targets);
            Assert.Equal([("a2", FlowTargetRecord.Done, 1), ("a3", FlowTargetRecord.Done, 2)], rebase.Targets!.Select(target => (target.Agent, target.State, target.Attempts)));
        }

        Assert.Equal(
            [FlowTargetRecord.Done, FlowTargetRecord.Done],
            harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("rebase"))!.Targets!.Select(target => target.State));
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
            var end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).EndsAsync(Token);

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
            _ = await coordinator.EndsAsync(Token);
            var rebase = coordinator.Instances["rebase"];

            Assert.Equal(["a2"], targets);
            Assert.Equal(
                [("a2", FlowTargetRecord.Done, null), ("a3", FlowTargetRecord.Failed, "foldConflicts")],
                rebase.Targets!.Select(target => (target.Agent, target.State, target.EndedByQuestion)));
            Assert.Equal(("foldConflicts", HarnessExit.Refused), (rebase.EndedByQuestion, rebase.Exit));
        }
    }

    /// <summary>
    /// A failure that ended the run is the run's failure for every step that reads the run's values - <c>run.failed</c>
    /// true, <c>run.status</c> 'failed' and <c>run.done</c> false for its always steps - until the resume's new attempt of
    /// it lets it go: the run that attempt goes on to is done for the always steps that session draws again.
    /// </summary>
    [Fact]
    public async Task AFailureThatEndedTheRun_IsTheRunsFailure_UntilTheResumesNewAttemptOfItLetsItGo()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
              - name: failed-report
                type: orient
                always: true
                when: run.failed && run.status == 'failed' && !run.done
              - name: done-report
                type: orient
                always: true
                when: run.done && !run.failed && run.status == 'done'
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("gate", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the gate failed")), new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(
                (FlowInstanceState.Failed, FlowInstanceState.Done, FlowInstanceState.Skipped),
                (coordinator.Instances["gate"].State, coordinator.Instances["failed-report"].State, coordinator.Instances["done-report"].State));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(
                (FlowInstanceState.Done, 2, FlowInstanceState.Skipped, FlowInstanceState.Done),
                (coordinator.Instances["gate"].State, coordinator.Instances["gate"].Attempt, coordinator.Instances["failed-report+2"].State, coordinator.Instances["done-report+2"].State));
        }
    }

    /// <summary>
    /// A check a stop left never reached, which the session that goes on draws again, is the run's no more: what the run
    /// checked reads its new visit alone - never the one the stop left as one that did not check.
    /// </summary>
    [Fact]
    public async Task ACheckTheStopLeftAndTheResumeDrawsAgain_IsReadByItsNewVisitAlone_NeverAsOneThatDidNotCheck()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
              - name: later
                type: build
                dependsOn: [gate]
              - name: save
                type: commit
                message: "ran: {run.ran} | not: {run.notRun}"
                dependsOn: [later]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("gate", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the gate failed")), new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["later"].State);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var said = new List<string?>();

        using (again)
        {
            var runner = new Runner().On("save", run =>
            {
                lock (said)
                {
                    said.Add(run.Step.Message);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        Assert.Equal(["ran: later (build) in the main tree: done | not: none"], said);
    }

    /// <summary>
    /// What a stop left that the session taking the run up draws again is taken back, and said so once in the run's records
    /// among what holds the steps as one, where each stood: its place in admission's order and its record's in the records -
    /// so a turn of a queue's word or of the quiet before it that named the step is read as it stood, on the engine's side
    /// and a reader's alike, never as the step drawn under its id after it. Nothing else the session takes up is said so.
    /// </summary>
    [Fact]
    public async Task WhatTheStopLeftAndTheResumeDrawsAgain_IsSaidTakenBackOnce_WhereEachStood()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
              - name: later
                type: build
                dependsOn: [gate]
              - name: save
                type: commit
                message: "saved"
                dependsOn: [later]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("gate", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the gate failed")), new RunnerFacts(), records: records);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var left = harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps;
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var said = File.ReadAllLines(layout.StepsFile)
            .SelectMany(line => JsonNode.Parse(line)!["waits"]?.AsArray() ?? [])
            .Where(entry => entry!["tookBack"] is not null)
            .Select(entry => JsonSerializer.Deserialize<FlowWaitEntry>(entry!.ToJsonString(), Core.FileSystem.JsonStateFile.LineOptions)!)
            .ToList();

        // Each as its record stood as the session took the run up: where it stands in admission's order and in the records -
        // the records and the entries naming each step by its id, told here by its spelling.
        var ids = SpeltRun.IdsOf(layout);
        Assert.Equal(
            [.. new[] { "later", "save" }.Select(name => SpeltRun.IdOf(layout, name)).Select(id => (ids.Said(id), FlowAdmissionOrder.Of(RecordEntries<FlowStepRecord>.Of(left, id)!), RecordEntries<FlowStepRecord>.Over(left).PlaceOf(id)))],
            said.Select(entry => (ids.Said(entry.TookBack!), new FlowAdmissionOrder(entry.Raised == true, entry.DrawnIn ?? 0, entry.Place!.Value), entry.Made)).OrderBy(entry => entry.Item1, StringComparer.Ordinal));
        Assert.All(said, entry => Assert.Null(entry.Problem()));
    }

    /// <summary>
    /// A step taken back is said where its record stood as the run's step log places it - the one measure the engine takes
    /// the run up by and every reader of the log tells it by - however the session before left the log: one that took back
    /// and drew again what a stop left leaves the places those records took empty, and puts them again after every other, so
    /// a record's place in the log is no longer where it stands in the list of the run's steps. Every write of each session is
    /// held to what a reader reads then (the kit's StepsLogHeld), the words of every step that waits among it. Red where the
    /// take-up places the records by where each stands in the list the resume reconciled, which says 'save' made at 2 where
    /// the log, and a reader, place it at 4.
    /// </summary>
    [Fact]
    public async Task AStepTakenBack_IsSaidWhereTheLogPlacesItsRecord_AfterAnEarlierSessionLeftAGapInIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
              - name: later
                type: orient
                dependsOn: [gate]
              - name: save
                type: commit
                message: "saved"
                dependsOn: [later]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("gate", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the gate failed")), new RunnerFacts(), records: records);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var (_, _, second) = Records("r1", temp.Path, definition);

        using (second)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("later", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "later failed")), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: second);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var lines = File.ReadAllLines(layout.StepsFile).Length;
        var left = RecordEntries<FlowStepRecord>.Over(harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps);

        // The second session took 'later' and 'save' back and drew them again: their first places stay empty, and the log puts
        // them after every other, so where 'save' stands in the list (2) is not where its record stands in the log.
        var ids = SpeltRun.IdsOf(layout);
        Assert.Equal(
            [("gate", 0L), ("later", 3L), ("save", 4L)],
            left.Select(step => (ids.Said(step.Instance), left.PlaceOf(step.Instance)!.Value)));

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: third);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var said = File.ReadAllLines(layout.StepsFile)
            .Skip(lines)
            .SelectMany(line => JsonNode.Parse(line)!["waits"]?.AsArray() ?? [])
            .Where(entry => entry!["tookBack"] is not null)
            .Select(entry => JsonSerializer.Deserialize<FlowWaitEntry>(entry!.ToJsonString(), Core.FileSystem.JsonStateFile.LineOptions)!)
            .ToList();

        Assert.Equal(
            [("save", FlowAdmissionOrder.Of(left.Of(SpeltRun.IdOf(layout, "save"))!), (long?)4)],
            said.Select(entry => (ids.Said(entry.TookBack!), new FlowAdmissionOrder(entry.Raised == true, entry.DrawnIn ?? 0, entry.Place!.Value), entry.Made)));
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
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var file = harness.OrchestrationStore.ReadSpeltFlow(layout);

        Assert.NotNull(file);
        Assert.Equal("r1", file.Run);
        Assert.Equal("flow", file.Definition);
        Assert.Equal("Done", file.Status);
        Assert.Equal(["one", "two"], file.Steps.Select(step => step.Instance));
        Assert.All(file.Steps, step => Assert.Equal("Done", step.State));
        Assert.Empty(file.Next);
        Assert.Null(file.Pause);

        var (events, torn) = SpeltRun.ReadEvents(layout);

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
            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var taken = TakeUp(harness, layout, definition);
        var handoff = layout.HandoffFile("a1", "think");

        Assert.Equal(["think"], taken.Said().File.Pause!.Handoffs);
        Assert.NotNull(taken.File.Pause!.CompletedAt);
        Assert.True(taken.Said().Handoffs.TryGetValue("think", out var account));
        Assert.Equal("halfway through the reasoning", account);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["think"].State);
            Assert.Equal(2, coordinator.Instances["think"].Attempt);
            Assert.True(harness.FileSystem.KindOf(handoff) == PathKind.None, "the handoff file is removed once the attempt is given it");
        }

        var file = harness.OrchestrationStore.ReadSpeltFlow(layout);

        Assert.NotNull(file);
        Assert.Null(file.Pause);
    }

    /// <summary>
    /// A failed step's handoff is given back at a later session's retry: a stopped step resumed with its handoff fails before
    /// a launch took it, its failure ends the run, and the session after - which draws the step again - reads the handoff
    /// back from the step's own directory and gives it to the retry, never a retry that lost the account of the attempts
    /// before it, nor a record whose next write deleted the file under it. Red where the resume gives a failed record's
    /// handoff back to no attempt.
    /// </summary>
    [Fact]
    public async Task AFailedStepsKeptHandoff_IsGivenToItsRetryInALaterSession()
    {
        using var temp = new TempDirectory();
        const string Account = "halfway through the reasoning";
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onFailure: stop
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var paused = new Runner().Hold("think").HandsOff("think", Account);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, paused, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await paused.StartedAsync("think");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The attempt given the handoff fails before a launch took it, and its failure ends the run.
        var failing = new Runner().On("think", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the client ended before its prompt"));
        var (_, _, second) = Records("r1", temp.Path, definition);

        using (second)
        {
            var coordinator = TestAdvice.Coordinator(definition, failing, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: second);

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var failed = Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "think");

        Assert.Equal([(string?)Account], failing.Given.Values.ToList());
        Assert.Equal("Failed", failed.State);
        Assert.NotNull(failed.Handoff);

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(Account, taken.Said().Handoffs.GetValueOrDefault("think"));

        var retried = new Runner();
        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            var coordinator = TestAdvice.Coordinator(definition, retried, new RunnerFacts(), resume: taken, records: third);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["think", "after"], retried.Started);
        }

        // What each attempt the session ran was given, in the order they ran: the retry of think its kept handoff, and after,
        // which kept none, nothing.
        Assert.Equal([(string?)Account, null], retried.Given.Values.ToList());
    }

    /// <summary>
    /// The resume that takes the run up writes its state reconciled - nothing starting now - and leaves everything else as
    /// the session before and the claim left it: a stop the session before ended with, its pause, and the claim's mark of
    /// this engine's start, which alone tells a reader none of the rest is this engine's (<see cref="FlowState.Starting"/>),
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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        // The state as a stop once the run's pause was complete leaves it - the stop and the pause kept past the session's
        // end - and as the next session's claim marks it.
        var at = DateTimeOffset.UnixEpoch;
        harness.OrchestrationStore.WriteFlow(layout, harness.OrchestrationStore.ReadFlow(layout)! with { Pause = new FlowPauseRecord("command", true, at, [], at), StoppingSince = at, Starting = true });
        var left = harness.OrchestrationStore.ReadFlow(layout)!;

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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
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
            markedBeforeTheDrive = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Starting;

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var resumedAt = written.FindIndex(write => write.Kind == FlowChangeKind.SessionBegan);

        Assert.True(markedBeforeTheDrive);
        Assert.InRange(resumedAt, 1, written.Count - 2);
        Assert.All(written[..(resumedAt + 1)], write => Assert.True(write.Starting));
        Assert.All(written[(resumedAt + 1)..], write => Assert.False(write.Starting));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Starting);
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
        var asking = new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns"));
        var first = new HeldAdvisor(asking.Starts);
        var (harness, layout, records) = Records("r1", directory, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, asking, new RunnerFacts(), records: records, advisor: first);
            _ = coordinator.RunAsync(Token);
            await first.Begun.Task.WaitAsync(Bound, Token);
        }

        if (state is not null)
        {
            var left = harness.OrchestrationStore.ReadFlowQuestions(layout)!;
            harness.OrchestrationStore.WriteFlowQuestions(layout, left with { Questions = [left.Questions[0] with { Recommendation = new FlowRecommendation(state, Why: why) }] });
        }

        return (harness, layout, definition);
    }

    /// <summary>
    /// A step that waits in a queue whose number its record named says the tree of its own it claims there anew where what it
    /// claims of that tree turned between two sessions, though the number is the same: the runner its type runs writes the
    /// tree by the configuration the resume reads, and did not by the one before, so the queue it stands in is another, given
    /// the number the records named, which no other queue took. Its record then names that number with the claim it makes now, so a
    /// reader tells its word by the place of that claim. Red where a record whose queue's number and words stand is never
    /// compared by the tree it names.
    /// </summary>
    [Fact]
    public async Task AStepWhoseClaimOfItsOwnTreeTurnedBetweenSessions_SaysItAnew_ThoughItsQueueKeepsItsNumber()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxParallelProcesses: 1
            steps:
              - name: make
                type: create-agent
                agent: builder
              - name: hog
                type: build
                dependsOn: [make]
              - name: second
                type: run
                runner: tool
                in: make
                dependsOn: [make]
              - name: third
                type: run
                runner: tool
                in: make
                dependsOn: [make]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        // A session stopped while hog holds the run's one process, the two others behind it in one queue, whose number each
        // one's record names as the stop leaves it parked there: in the second session, where the two write the tree, they
        // stand in another, and no step of the run is left in the first to take that number. What third's record - the one no
        // walk looks at - says as the session left it, as it is written.
        async Task<FlowStepRecord> ThirdAsync(RunnerFacts facts, FlowResumeState? resume)
        {
            using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
            var runner = new Runner().Hold("hog");
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, facts, resume: resume, records: watched);
            var session = coordinator.RunAsync(Token);

            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "hog", State: FlowInstanceState.Running })
                && snapshot.Steps.Any(step => step is { Instance: "third", WaitsOn: [FlowWaits.ParallelProcesses] }));
            coordinator.RequestStop();
            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);

            var ids = SpeltRun.IdsOf(layout);
            return harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps.Single(step => ids.Spelt(step.Instance) == "third");
        }

        var ran = await ThirdAsync(new RunnerFacts(), resume: null);
        var writes = await ThirdAsync(new RunnerFacts("tool"), TakeUp(harness, layout, definition));

        Assert.True(ran.Queue > 0);
        Assert.Equal(FlowStepOwnTree.Of("a1", FlowClaimKind.Run), ran.OwnTree);
        Assert.Equal((ran.Queue, FlowStepOwnTree.Of("a1", FlowClaimKind.Write)), (writes.Queue, writes.OwnTree));
    }

    /// <summary>
    /// The tree of its own a step claims in its queue is written in its record and read back with it, so a reader of the run's
    /// records on disk, and the session that takes the run up, tell the step by that tree's place as the engine that wrote them
    /// did: a build in an agent a reason step writes, behind the run's one process, is read waiting on a claim, as the engine
    /// says it, and a build in the agent beside it on the process; and what each waited before the run was stopped is, once the
    /// next session has run it, the seconds of that wait by that word. Red where the record does not name the tree, where a
    /// reader tells its word without it, or where a resume splits its wait without it.
    /// </summary>
    [Fact]
    public async Task AStepPastThePlaceOfItsOwnTree_IsReadFromTheRecordsAsTheEngineSaysIt_AndItsWaitSplitSoAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxParallelProcesses: 1
            maxOpenAgents: 2
            steps:
              - name: make-x
                type: create-agent
                agent: x
              - name: make-y
                type: create-agent
                agent: y
              - name: hog
                type: build
              - name: think
                type: reason
                in: make-y
                dependsOn: [make-x, make-y]
                prompt: think.md
                outputs: think.json
              - name: b-x
                type: build
                in: make-x
                dependsOn: [make-x, make-y]
              - name: b-x2
                type: build
                in: make-x
                dependsOn: [make-x, make-y]
              - name: b-y
                type: build
                in: make-y
                dependsOn: [make-x, make-y]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        string[] waiting = ["b-x2", "b-y"];

        // The records on disk, each step by its spelling, as any reader reads them.
        FlowStepRecord Read(string step)
        {
            var ids = SpeltRun.IdsOf(layout);
            return harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(record => ids.Spelt(record.Instance) == step);
        }

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var runner = new Runner().Hold("hog").Hold("think");
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(Token);

            await watched.SeenAsync(snapshot => new[] { "hog", "think" }.All(name => snapshot.Steps.Any(step => step.Instance == name && step.State == FlowInstanceState.Running))
                && snapshot.Steps.Any(step => step is { Instance: "b-y", WaitsOn: [FlowWaits.Claim] }));
            await coordinator.SettledAsync(Token);

            // Neither was decided by the walk: each record names its queue and the tree of its own.
            Assert.All(
                harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps.Where(step => waiting.Contains(SpeltRun.IdsOf(layout).Spelt(step.Instance))),
                step => Assert.NotNull(step.OwnTree));

            Assert.Equal(
                watched.Last.Steps.Where(step => waiting.Contains(step.Instance)).Select(step => (step.Instance, string.Join(", ", step.WaitsOn))),
                waiting.Select(step => (step, string.Join(", ", Read(step).WaitsOn))));
            Assert.Equal([FlowWaits.ParallelProcesses, FlowWaits.Claim], waiting.Select(step => Read(step).WaitsOn.Single()));

            clock.Advance(TimeSpan.FromSeconds(60));
            coordinator.RequestStop();
            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
        }

        // The session that goes on runs them to the end, the clock standing still: all they waited is what they waited before.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: records);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(
            [("b-x2", FlowWaits.ParallelProcesses, 60d), ("b-y", FlowWaits.Claim, 60d)],
            waiting.SelectMany(step => Read(step).Measure!.Waited!.Where(wait => wait.Seconds > 0).Select(wait => (step, wait.Cause, wait.Seconds))));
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
        var runner = new Runner();
        var resumed = new HeldAdvisor(runner.Starts);

        using (again)
        {
            var watched = new PassWatched(again);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched, runName: "r1", advisor: resumed);
            var session = coordinator.RunAsync(Token);

            // The loop's first wait - on the advisor, which nothing else ends - with the advice asked.
            await watched.Flushed.Task.WaitAsync(Bound, Token);
            await resumed.Begun.Task.WaitAsync(Bound, Token);

            var written = watched.Written;

            Assert.Equal((FlowChangeKind.StartEnded, false), written[^1]);
            Assert.All(written[..^1], write => Assert.True(write.Starting));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Starting);
            Assert.Equal("sought", harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation!.State);

            coordinator.RequestStop();
            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            weighed = await handed.WaitAsync(Bound, Token);
            Assert.All(watched.Written, write => Assert.False(write.Starting));
        }

        var why = "question 'q1' of run 'r1' still owes the recommendation it is answered with, so nothing was answered - the run seeks it once its pause is complete; "
            + "answer with answer-orchestrator r1 <answer> --question q1 then, and answer-orchestrator r1 abort --question q1 is taken now";
        var questions = harness.OrchestrationStore.ReadSpeltQuestions(layout)!;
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
            var runner = new Runner().Hold("one").Hold("two");
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            _ = coordinator.RunAsync(Token);

            // The crash, with both steps running.
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2);
        }

        // The next session's claim marks the run's state as its start.
        harness.OrchestrationStore.WriteFlow(layout, harness.OrchestrationStore.ReadFlow(layout)! with { Starting = true });

        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowCoordinator? resumed = null;
        bool? markedAsThePauseWasAsked = true;
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestPause("command");
            markedAsThePauseWasAsked = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Starting;
        });

        using (again)
        {
            var watched = new PassWatched(again);
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched, runName: "r1", streamAccount: account);

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);

            // The first cut attempt's own record was held before the pause was asked, and is written after it.
            Assert.Equal(2, account.Asked);
            Assert.Contains((FlowChangeKind.Step, false), watched.Written);
            Assert.All(watched.Written, write => Assert.False(write.Starting));
        }

        Assert.Null(markedAsThePauseWasAsked);
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Starting);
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
            var runner = new Runner().Hold("one").Hold("two");
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            _ = coordinator.RunAsync(Token);

            // The crash, with both steps running.
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2);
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

            stood = harness.OrchestrationStore.ReadSpeltFlow(layout);
            clock.Advance(TimeSpan.FromMinutes(1));
        });

        using (again)
        {
            var kept = new Standings(again);
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: kept, runName: "r1", streamAccount: account);

            Assert.Equal(stop ? FlowRunStatus.Stopped : FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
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
    /// A stop or a pause asked while a start is under way, whose write of what the start stands on meets a refusal carrying a
    /// place, never throws it at whoever asked - an interrupt's handler, the engine's poller, a cancelled token's callback,
    /// none of which can answer it: the ask is made whole, the run ending as it asked, and the place is kept as the first
    /// one the session's way out met, beside that end, for the session's caller to say after it.
    /// </summary>
    /// <param name="stop">Whether a stop is asked; else a pause.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStandingWhoseWriteMeetsAPlace_IsNeverThrownAtWhoeverAsked_ThePlaceKeptBesideTheEnd(bool stop)
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWithBothRunningAsync(temp);
        var (_, _, again) = Records("r1", temp.Path, definition);
        var carried = KnownCauses.Refusal(new UntoldPathException(layout.FlowFile, layout.Directory, UntoldPast.Why));
        FlowCoordinator? resumed = null;
        Exception? thrown = null;

        // Asked as the second cut attempt is completed, the start under way.
        var account = new AskingAtTheSecondCut(() => thrown = Record.Exception(() =>
        {
            if (stop)
            {
                resumed!.RequestStop();
            }
            else
            {
                resumed!.RequestPause("command");
            }
        }));

        using (again)
        {
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: new StandingMeets(again, carried), runName: "r1", streamAccount: account);

            var end = await resumed.EndsAsync(Token);

            Assert.Equal(2, account.Asked);
            Assert.Null(thrown);
            Assert.Equal(stop ? FlowRunStatus.Stopped : FlowRunStatus.Paused, end.Status);
            Assert.Same(carried, end.MetOnTheWayOut);
        }
    }

    /// <summary>
    /// A stop asked as the session's end is under way - its token ended it before the pause its start stood on was carried
    /// out, and the drive has not let go of that standing yet - changes the standing to the stop, whose write meets a refusal
    /// carrying a place: never thrown at whoever asked, and never kept past the session unsaid - raised beside what ended
    /// the session, for what the way out met is read once the standing has gone. (A stop asked once a pause is complete
    /// changes no standing - the run stays paused, as the pause left it - so only an end before the pause is carried out
    /// leaves a standing an ask can change.)
    /// </summary>
    [Fact]
    public async Task AStandingAnAskChangesAsTheSessionEnds_WhoseWriteMeetsAPlace_IsSaidBesideTheEnd()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashedWithBothRunningAsync(temp);
        var (_, _, again) = Records("r1", temp.Path, definition);
        var untold = new UntoldPathException(layout.FlowFile, layout.Directory, UntoldPast.Why);
        var carried = KnownCauses.Refusal(untold);
        FlowCoordinator? resumed = null;
        Exception? thrown = null;
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        // The pause asked of the start, and the session's token ended before the loop carries it out.
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestPause("command");
            ending.Cancel();
        });

        using (again)
        {
            // The pause asked of the start is written through; the stop asked as the session ends meets the place.
            resumed = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                resume: TakeUp(harness, layout, definition),
                records: new StandingMeets(again, carried, standing => standing.Pause is null),
                runName: "r1",
                streamAccount: account,
                beforeTheDriveEnds: () => thrown = Record.Exception(resumed!.RequestStop));

            var raised = await Assert.ThrowsAsync<HarnessException>(async () => await resumed.EndsAsync(ending.Token)).WaitAsync(Bound, Token);

            Assert.Equal(2, account.Asked);
            Assert.Null(thrown);
            Assert.Equal((HarnessExit.Cancelled, untold), (raised.ExitCode, KnownCauses.Meaning(raised).Untold));
            Assert.Same(carried, Assert.IsType<AggregateException>(raised.InnerException).InnerExceptions[1]);
        }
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
                    stood = harness.OrchestrationStore.ReadSpeltFlow(layout);
                }
            };

            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Stopped, (await resumed.EndsAsync(Token)).Status);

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
            var kept = new Standings(records, () => harness.OrchestrationStore.ReadSpeltFlow(layout));
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Empty(kept.Stood);

            // Between the sessions: the stop is asked, and the next session is driven a while after.
            coordinator.RequestStop();
            Assert.Empty(kept.Stood);
            clock.Advance(TimeSpan.FromMinutes(1));
            var driven = clock.GetUtcNow();
            var before = kept.Written.Count;

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.EndsAsync(Token)).Status);

            // The state said the stop as the start began, before the session's first write.
            var stood = Assert.Single(kept.Stood);
            Assert.Equal((before, (bool?)null, (DateTimeOffset?)driven), (stood.Writes, stood.Flow.Starting, stood.Flow.StoppingSince));
            Assert.All(kept.Written.Skip(before), write => Assert.Equal((false, (DateTimeOffset?)driven), (write.Starting, write.StoppingSince)));
        }
    }

    /// <summary>
    /// An engine with a stop or a pause still to carry out never reads done, though every step of its run has ended: one
    /// built from a run left paused so reads done until it is asked, paused from then on - standing still between two
    /// sessions - and the session that goes on carries the ask out, the run's state closing nothing of it.
    /// </summary>
    /// <param name="stop">Whether a stop is asked; else a pause.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEngineWithAnAskStillToCarryOut_NeverReadsDone_ThoughEveryStepOfItsRunEnded(bool stop)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var store = harness.OrchestrationStore;

        using (records)
        {
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records, runName: "r1").EndsAsync(Token)).Status);
        }

        // Left paused once its last step ended, as a pause taken up while that step ran leaves it.
        store.WriteFlow(layout, store.ReadFlow(layout)! with { Status = nameof(FlowRunStatus.Paused) });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, runName: "r1");
            Assert.Equal(FlowRunStatus.Done, resumed.Status);

            if (stop)
            {
                resumed.RequestStop();
            }
            else
            {
                resumed.RequestPause("command");
            }

            Assert.Equal(FlowRunStatus.Paused, resumed.Status);

            var carriedOut = stop ? FlowRunStatus.Stopped : FlowRunStatus.Paused;
            Assert.Equal(carriedOut, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal((carriedOut.ToString(), (FlowStopFile?)null), (store.ReadSpeltFlow(layout)!.Status, store.ReadSpeltFlow(layout)!.Closed));
        }
    }

    /// <summary>
    /// A request the engine's poll takes as the run's last step ends is closed by no write of that step's end the engine is
    /// asked it after: the write says the run going on, never done, whether the change was taken before the request was -
    /// nothing of the run left to run then, its write waiting for the take's - or is made while the request, taken into the
    /// run's state, is on its way to the engine. Only a session that ended done before it was asked closes it, and one closed
    /// is never carried out: the run ends paused with nothing closed, or done with the pause closed, never both.
    /// </summary>
    /// <param name="onItsWay">Whether the step ends once the request is taken and before the engine is asked it; else within the take.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARequestTakenAsTheLastStepEnds_IsClosedByNoWriteMadeBeforeTheEngineIsAskedIt(bool onItsWay)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        harness.RunStands(layout);
        var store = harness.OrchestrationStore;
        var runner = new Runner().Hold("one");
        var engine = new RunOwner(harness.Identity.CurrentMachine, harness.Identity.CurrentId, DateTimeOffset.UnixEpoch, "its start");
        var asked = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch), stop: null);
        using var changed = new ManualResetEventSlim();
        using var written = new ManualResetEventSlim();
        List<(string Status, FlowStopFile? Closed, FlowStopFile? Asked)> ended = [];

        using (records)
        {
            var kept = new Standings(records)
            {
                // The step ends within the take, whose section the write of its end waits for, the change taken.
                WithinATake = onItsWay ? null : () => EndsTheStep(changed),
            };
            kept.AfterAWrite = (kind, _) =>
            {
                if (kind == FlowChangeKind.Step && store.ReadSpeltFlow(layout) is { } flow && flow.Steps.All(step => step.State == nameof(FlowInstanceState.Done)))
                {
                    ended.Add((flow.Status, flow.Closed, flow.Handed?.Asked));
                    written.Set();
                }
            };

            var coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                records: kept,
                runName: "r1",
                beforeATakenAskIsMade: onItsWay ? () => EndsTheStep(written) : null,
                taken: snapshot =>
                {
                    // The change of the step's end: the run's first, taken before any step is drawn, holds no step at all.
                    if (snapshot.Steps is { Count: > 0 } steps && steps.All(step => step.State == FlowInstanceState.Done))
                    {
                        changed.Set();
                    }
                });

            var driving = coordinator.RunAsync(Token);
            await runner.StartedAsync("one");
            _ = store.AskStopFile(layout, asked);

            var took = await Task.Run(() => coordinator.TakeAsked(engine), Token).WaitAsync(Bound, Token);
            var end = await coordinator.Ends(driving);
            var flow = store.ReadSpeltFlow(layout)!;

            Assert.Equal((new FlowTake(asked, FlowTaken.Handed), (FlowAsked?)FlowAsked.Pause, (Exception?)null), (took.Taken, took.Asked, took.Unremoved));

            // The write of the step's end, the first that says it ended, has the run go on with the request still handed to its
            // engine; any made of the step after it - its ending settled, the pause perhaps taken by then - says no run done either.
            Assert.Equal((nameof(FlowRunStatus.Running), null, asked), ended[0]);
            Assert.All(ended, write => Assert.Equal((false, null), (write.Status == nameof(FlowRunStatus.Done), write.Closed)));
            Assert.Equal((end.Status == FlowRunStatus.Done ? asked : null, (FlowHanded?)null), (flow.Closed, flow.Handed));
            Assert.Equal(end.Status.ToString(), flow.Status);
        }

        // Ends the step, and waits until the loop says it has done what it does of it.
        void EndsTheStep(ManualResetEventSlim said)
        {
            runner.Complete("one");
            Assert.True(said.Wait(Bound, Token));
        }
    }

    /// <summary>
    /// A pause the engine's poll took into the run's state as the run's last step was ending, which the engine is asked only
    /// once its loop has made its last pass - as the session's end waits for its deletions - is closed by the session's own
    /// end: that end is done, carries no pause out, and is the run's standing whatever was asked past the loop's last look, so
    /// its last record says the run done with the pause closed - never the run left paused, the pause handed on, by a session
    /// that answered done.
    /// </summary>
    [Fact]
    public async Task APauseTheEngineIsAskedAfterTheLoopsLastPass_IsClosedByTheSessionsDoneEnd_NeverLeftHanded()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        harness.RunStands(layout);
        var store = harness.OrchestrationStore;
        var runner = new Runner().Hold("one");
        var engine = new RunOwner(harness.Identity.CurrentMachine, harness.Identity.CurrentId, DateTimeOffset.UnixEpoch, "its start");
        var pause = FlowStopFile.Asked(new FlowStopPause(All: false, DateTimeOffset.UnixEpoch), stop: null);
        using var past = new ManualResetEventSlim();
        using var asked = new ManualResetEventSlim();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                records: records,
                runName: "r1",
                beforeATakenAskIsMade: () =>
                {
                    // Taken, the pause is on its way while the step ends and the loop makes its last pass.
                    runner.Complete("one");
                    Assert.True(past.Wait(Bound, Token));
                },
                beforeTheDeletionsAreWaitedFor: () =>
                {
                    past.Set();
                    Assert.True(asked.Wait(Bound, Token));
                });

            var driving = coordinator.RunAsync(Token);
            await runner.StartedAsync("one");
            _ = store.AskStopFile(layout, pause);

            var took = await Task.Run(() => coordinator.TakeAsked(engine), Token).WaitAsync(Bound, Token);
            var between = store.ReadSpeltFlow(layout)!;
            asked.Set();
            var end = await coordinator.Ends(driving);

            Assert.Equal((new FlowTake(pause, FlowTaken.Handed), (FlowAsked?)FlowAsked.Pause, (Exception?)null), (took.Taken, took.Asked, took.Unremoved));
            Assert.Equal((nameof(FlowRunStatus.Running), pause, (FlowStopFile?)null), (between.Status, between.Handed?.Asked, between.Closed));
            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var flow = store.ReadSpeltFlow(layout)!;

        Assert.Equal(
            (nameof(FlowRunStatus.Done), pause, (FlowHanded?)null, (FlowPauseRecord?)null, (FlowStopFile?)null),
            (flow.Status, flow.Closed, flow.Handed, flow.Pause, store.ReadStopFile(layout)));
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
            var kept = new Standings(records, () => store.ReadSpeltFlow(layout));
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

            var left = store.ReadSpeltFlow(layout)!;
            Assert.Equal((earlier ? "command" : null, earlier ? asked : (DateTimeOffset?)null, (DateTimeOffset?)null), (left.Pause?.Cause, left.Pause?.At, left.Pause?.CompletedAt));

            // Between the sessions, a while after the first ended: the stop is asked, and stands on nothing yet.
            clock.Advance(TimeSpan.FromMinutes(1));
            var before = (kept.Stood.Count, kept.Written.Count);
            coordinator.RequestStop();

            Assert.Equal(before, (kept.Stood.Count, kept.Written.Count));
            Assert.Null(store.ReadSpeltFlow(layout)!.StoppingSince);

            // The next session's start stands on it from the moment it begins.
            clock.Advance(TimeSpan.FromMinutes(1));
            var driven = clock.GetUtcNow();

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.EndsAsync(Token)).Status);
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
        var runner = new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns")).Hold("one").Hold("two");
        var advisor = new HeldAdvisor(runner.Starts);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var store = harness.OrchestrationStore;

        using (records)
        {
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched, advisor: advisor);
            _ = coordinator.RunAsync(Token);

            // The crash, while the advisor seeks q1 and both machine steps run.
            await advisor.Begun.Task.WaitAsync(Bound, Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2);
        }

        // The next session's claim marks the run's state as its start.
        store.WriteFlow(layout, store.ReadFlow(layout)! with { Starting = true });
        var left = (store.ReadSpeltFlow(layout)!.StoppingSince, store.ReadSpeltQuestions(layout)!.Of("q1")!.Recommendation);
        Assert.Equal("sought", left.Recommendation!.State);

        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowCoordinator? resumed = null;
        (DateTimeOffset? StoppingSince, FlowRecommendation? Recommendation)? stood = null;

        // The stop is asked as the second cut attempt is completed, and a defect ends the start there.
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestStop();
            stood = (store.ReadSpeltFlow(layout)!.StoppingSince, store.ReadSpeltQuestions(layout)!.Of("q1")!.Recommendation);
            throw new InvalidOperationException("a defect of the test's");
        });

        using (again)
        {
            var next = new Runner();
            resumed = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, runName: "r1", streamAccount: account, advisor: new HeldAdvisor(next.Starts));

            Assert.Equal("a defect of the test's", (await Assert.ThrowsAsync<InvalidOperationException>(async () => await resumed.EndsAsync(Token))).Message);
        }

        // The standing was written at once, and put back as the start ended.
        Assert.Equal((true, FlowRecommendation.Withheld), (stood!.Value.StoppingSince is not null, stood.Value.Recommendation));
        Assert.Equal(left, (store.ReadSpeltFlow(layout)!.StoppingSince, store.ReadSpeltQuestions(layout)!.Of("q1")!.Recommendation));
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
            Assert.Equal(FlowRunStatus.Paused, (await first.EndsAsync(Token)).Status);
        }

        // The session before left the run by a safe pause, complete with its handoff, and q1's advice sought already; the
        // next session's claim marks the run's state as its start.
        var at = new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
        store.WriteFlow(layout, store.ReadFlow(layout)! with { Pause = new FlowPauseRecord("interrupt", false, at, ["holding"], at), StoppingSince = null, Starting = true });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var kept = new Standings(again, () => store.ReadSpeltFlow(layout));

            // Asked once the start has ended, as the session's end is still under way - before the drive lets go of what
            // the start stood on, where a start that stood on nothing has nothing to let go of.
            var asked = 0;
            FlowCoordinator resumed = null!;
            resumed = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                resume: TakeUp(harness, layout, definition),
                records: kept,
                runName: "r1",
                beforeTheDriveEnds: () =>
                {
                    resumed.RequestPause("command");
                    resumed.RequestStop();
                    asked++;
                });

            if (askedOfTheStart)
            {
                resumed.RequestPause("command");
                kept.AfterPuttingBack = resumed.RequestStop;
            }

            var refused = await Assert.ThrowsAsync<HarnessException>(async () => await resumed.EndsAsync(Token));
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

        var flow = store.ReadSpeltFlow(layout)!;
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
        var runner = new Runner();
        using var atTheStanding = new SemaphoreSlim(0);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // As the second cut attempt is completed: the pause asked of the start, which stands on it at once, then the stop,
        // asked from another thread, its asker held once it has asked.
        var account = new AskingAtTheSecondCut(() =>
        {
            resumed!.RequestPause("command");
            stopping = runner.Starts.Beside(() => Task.Run(resumed.RequestStop, Token));
            Assert.True(atTheStanding.Wait(Bound, Token));
        });

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var kept = new Standings(again);
            // The asker takes the standing only once the session has ended, the clock moved on.
            resumed = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                clock,
                resume: TakeUp(harness, layout, definition),
                records: kept,
                runName: "r1",
                streamAccount: account,
                beforeTheStopStands: () =>
                {
                    _ = atTheStanding.Release();
                    Assert.True(ended.Task.Wait(Bound, Token));
                    clock.Advance(TimeSpan.FromMinutes(1));
                });

            Assert.Equal(FlowRunStatus.Stopped, (await resumed.EndsAsync(Token)).Status);
            ended.SetResult();
            await stopping!.WaitAsync(Bound, Token);

            // The stop's own record on, every write says the stop at the moment the loop took it, and no pause.
            var written = kept.Written;
            var stop = written.FindIndex(write => write.Kind == FlowChangeKind.StopApplied);
            Assert.True(stop >= 0);
            Assert.All(written.Skip(stop), write => Assert.Equal(((DateTimeOffset?)asked, (FlowPauseRecord?)null), (write.StoppingSince, write.Pause)));
        }

        var flow = store.ReadSpeltFlow(layout)!;
        var applied = Assert.Single(SpeltRun.ReadEvents(layout).Events, read => read.Kind == FlowEvent.KindOf(FlowChangeKind.StopApplied));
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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.True(coordinator.TryAnswer("q1", "go", out var none), none);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            written = SpeltRun.ReadEvents(layout).Events.Count;
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, runName: "r1");

            Assert.True(resumed.TryAnswer("q2", "go", out var none), none);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        var events = SpeltRun.ReadEvents(layout).Events;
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
            var runner = new Runner().Hold("one").Hold("two");
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            _ = coordinator.RunAsync(Token);

            // The crash, with both steps running.
            await watched.SeenAsync(snapshot => snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2);
        }

        clock.Advance(TimeSpan.FromHours(1));

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var kept = new Standings(again);
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);

            // The resume's first write is a step's, before the record of its beginning.
            Assert.Equal(FlowChangeKind.Step, kept.Written[0].Kind);
        }

        var events = SpeltRun.ReadEvents(layout).Events;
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
        var asking = new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns"));
        var first = new HeldAdvisor(asking.Starts);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, asking, new RunnerFacts(), records: records, advisor: first);
            _ = coordinator.RunAsync(Token);
            await first.Begun.Task.WaitAsync(Bound, Token);

            // The crash, while the advisor runs: the question is written marked sought.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var clock = new ManualClock();
        var abortedAt = clock.GetUtcNow();
        var runner = new Runner();
        var resumed = new HeldAdvisor(runner.Starts);
        var written = new List<(FlowChangeKind Kind, DateTimeOffset? StoppingSince, bool Starting)>();
        FlowHandedOver handed;

        using (again)
        {
            var told = new Intercepted(again, (kind, _, _, snapshot) => written.Add((kind, snapshot.StoppingSince, snapshot.Starting)));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: told, resume: TakeUp(harness, layout, definition), runName: "r1", advisor: resumed);

            Assert.True(coordinator.TryAnswer("q1", "abort", null, out var none));
            Assert.Null(none);

            // The session is driven a while after: the stop it applies is the one taken then.
            clock.Advance(TimeSpan.FromMinutes(1));
            var offered = coordinator.OfferAnswerAsync("q1", "retry", inbox: "e1");

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.EndsAsync(Token)).Status);
            handed = (await offered.WaitAsync(Bound, Token)).How;
        }

        var refused = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Refused!);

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
    /// A question <c>abort</c> opened again keeps its place among the open ones, the one it was raised at: before every one
    /// raised after it, as the run says them live and as the run taken up reads them. Red where one opened again is put last
    /// (FlowOpenQuestions.With).
    /// </summary>
    [Fact]
    public async Task AQuestionAnAbortOpenedAgain_KeepsItsPlaceAmongTheOpenOnes_LiveAndAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: pause
                question: which first?
                options: [stay, go]
              - name: second
                type: pause
                question: which second?
                options: [stay, go]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.True(coordinator.TryAnswer("q1", "abort", out var problem), problem);
            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["q1", "q2"], coordinator.OpenQuestions.Select(question => question.Id));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(["q1", "q2"], resumed.OpenQuestions.Select(question => question.Id));
        }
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
            await runner.StartedAsync("after");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal([review, plan], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.AgentStepRecordFile("a1", "think"))!.Skills!);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;

        Assert.Equal([review, plan], steps.Single(step => step.Instance == "think").Skills!);
        Assert.Null(steps.Single(step => step.Instance == "after").Skills);
        Assert.Equal([review, plan], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.AgentStepRecordFile("a1", "think"))!.Skills!);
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

        Assert.Equal("Running", taken.Said().File.Steps.Single(step => step.Instance == "think").State);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
            var watched = new Watched(first.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await first.StartedAsync("think");
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var thinkBefore = File.ReadAllText(layout.OwnStepRecordFile("think"));
        var aborted = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, aborted, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "abort", out var problem), problem);

            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Stopped, end.Status);
            Assert.Empty(aborted.Started);
            Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["think"].State);
            Assert.Equal(1, coordinator.Instances["think"].Attempt);
            Assert.Equal(new FlowHandoff("what the agent did", "agent"), coordinator.Instances["think"].Handoff);
            Assert.Equal(["q1"], coordinator.OpenQuestions.Select(question => question.Id));
        }

        Assert.Equal(thinkBefore, File.ReadAllText(layout.OwnStepRecordFile("think")));

        var next = new Runner();
        var (_, _, last) = Records("r1", temp.Path, definition);

        using (last)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: last);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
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
            await first.StartedAsync("think");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The next attempt starts with the account, and is cut off before its prompt holds it - by a pause whose turn
        // gives no account, or by a crash.
        var second = new Runner().Hold("think");
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, second, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var session = coordinator.RunAsync(Token);
            await second.StartedAsync("think", 2);

            Assert.Equal(account, second.Given[2]);

            if (pausedAgain)
            {
                coordinator.RequestPause("command");
                var paused = await coordinator.Ends(session);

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

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(account, third.Given[3]);
    }

    /// <summary>
    /// An agent's account the next attempt's prompt held is spent however that attempt is cut off - by a pause whose turn
    /// gives no account, by a stop while that turn is under way, by a crash once its launch began - so the attempt after it
    /// is told what the cut one did, by the engine's account of its stream, never the older account in its place. One whose
    /// launch had not begun as the crash came holds the account still: its stream's newest launch is an earlier run's. Red
    /// where the handoff turn's end, or the resume, leaves the account standing (FlowCoordinator.AfterTheHandoffTurn,
    /// CompleteTheCutAttemptAsync).
    /// </summary>
    /// <param name="cut">What cuts the second attempt off.</param>
    /// <param name="told">The first line the third attempt is given; null for the agent's account.</param>
    [Theory]
    [InlineData("pause", "Written by the engine: the agent's answer to its handoff turn held no account.")]
    [InlineData("stop", "Written by the engine: the run was stopped.")]
    [InlineData("crash", "Written by the engine: the engine's process ended.")]
    [InlineData("crash before its launch", null)]
    public async Task AnAgentsAccountTheNextAttemptsPromptHeld_IsSpent_HoweverThatAttemptIsCutOff(string cut, string? told)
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
        const string made = "- src/one.cs (create_file)";
        var before = DateTimeOffset.UtcNow.AddMinutes(-1);
        var first = new Runner().HandsOff("think", account).Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await first.StartedAsync("think");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The second attempt's launch begins, its prompt holding the account, and its agent answers no handoff turn.
        var turning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Runner? second = null;
        second = new Runner().OnAsync("think", async (run, stopped) =>
        {
            _ = await second!.Starts.AskedAsync(run.Telling!.Handoff, stopped);
            turning.SetResult();

            if (cut == "stop")
            {
                await ((Task)new StepStarts.Gate(second!.Starts).Hand(stopped)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            run.Events.HandoffTaken();
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true };
        });
        DateTimeOffset launched;
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, second, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, streamAccount: new CutOff(made, null));
            var session = coordinator.RunAsync(Token);
            await second.StartedAsync("think", 2);
            launched = cut == "crash" ? DateTimeOffset.UtcNow : before;

            Assert.Equal(account, second.Given[2]);

            if (cut is "pause" or "stop")
            {
                coordinator.RequestPause("command");
                await turning.Task.WaitAsync(Bound, Token);

                if (cut == "stop")
                {
                    coordinator.RequestStop();
                }

                var end = await coordinator.Ends(session);

                Assert.Equal(cut == "stop" ? FlowRunStatus.Stopped : FlowRunStatus.Paused, end.Status);
                Assert.Equal(cut == "stop" ? null : $"{told}\n{made}", coordinator.Instances["think"].Handoff?.Text);
            }
        }

        var third = new Runner();
        var (_, _, last) = Records("r1", temp.Path, definition);

        using (last)
        {
            var stream = new CutOff(made, new FlowCutAttempt(new FlowStepAttempt(0), [], launched) { LaunchBeganAt = launched });
            var coordinator = TestAdvice.Coordinator(definition, third, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: last, streamAccount: stream);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(told is null ? account : $"{told}\n{made}", third.Given[3]);
    }

    /// <summary>The stored stream of a step cut off, as a test says it: what the engine's handoff says of it, and the account of the attempt a crash cut.</summary>
    /// <param name="made">What the stream shows the attempt made.</param>
    /// <param name="cut">The cut-off attempt's account; null where none is read.</param>
    private sealed class CutOff(string made, FlowCutAttempt? cut) : IFlowStreamAccount
    {
        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => made;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult(cut);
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
              - name: extra
                type: orient
                dependsOn: [two]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        // The index is made to say less than the step's own record does, as a crash between the two writes would:
        // the step ended, its own record says so, and the index was never written over it. Nor does it name the last step.
        var file = harness.OrchestrationStore.ReadFlow(layout)!;
        var lying = file with
        {
            Steps = [.. file.Steps.Where(step => !step.Is("extra")).Select(step => step.Is("two") ? step with { State = "NotStarted", FinishedAt = null } : step)],
        };
        harness.OrchestrationStore.WriteFlow(layout, lying);

        // A step directory the index does not name, holding a record of its own.
        var orphan = layout.StepRecordFile("extra");
        harness.FileSystem.CreateDirectory(Path.GetDirectoryName(orphan)!);
        harness.OrchestrationStore.WriteStepRecord(orphan, SpeltRun.Own(layout, new FlowStepRecord("extra", "extra", false, "Done", 1, 1, [], [])));

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(["two"], taken.Said().Differing);
        Assert.Equal(["extra"], taken.Said().Adopted);
        Assert.Equal(["one", "two", "extra"], taken.Said().File.Steps.Select(step => step.Instance));

        var written = harness.OrchestrationStore.ReadSpeltFlow(layout);

        Assert.NotNull(written);
        Assert.Equal(["one", "two", "extra"], written.Steps.Select(step => step.Instance));
        Assert.Equal("Done", written.Steps.Single(step => step.Instance == "two").State);
    }

    /// <summary>
    /// A resume reads its run's step records in work linear in them, in whatever order it takes them out of the order they
    /// were found in: each kept, taken out and walked in one counted step - taken out here last first, the order a search
    /// of the kept order pays most for - and what is left walked in the order kept.
    /// </summary>
    [Fact]
    public void TheStepRecordsAResumeReads_AreTakenOutInWorkLinearInThem()
    {
        var left = new List<string>();

        LinearWork.HoldsAtAnySize(
            size => () =>
            {
                var records = new FlowResume.OrderedRecords();

                for (var at = 0; at < 2 * size; at++)
                {
                    records.Add($"s{at}", new FlowStepRecord($"s{at}", "s", false, "Done", 1, 1, [], []));
                }

                for (var at = 2 * size - 1; at >= size; at--)
                {
                    Assert.True(records.Remove($"s{at}", out _));
                }

                left = [.. records.Select(record => record.Key)];
            },
            "a resume's step records");

        Assert.Equal([.. Enumerable.Range(0, 100_000).Select(at => $"s{at}")], left);
    }

    /// <summary>Leaves the run's state naming <paramref name="instance"/> alone, as a crash before every other was written to it would.</summary>
    private static void NamesAlone(HarnessFactory harness, OrchestratorLayout layout, string instance)
    {
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Where(step => step.Is(instance))] });
    }

    /// <summary>
    /// What only a step's directory names is adopted each after the one it stands in where that one is adopted too - the
    /// run's steps each parent before its children, as the index keeps them - whatever order their own names, or their
    /// directories', would put them in: here the child's name stands before its parent's, and its directory is found first.
    /// </summary>
    [Fact]
    public async Task WhatOnlyADirectoryNames_IsAdoptedEachParentBeforeItsChildren()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: extra
                dependsOn: [one]
                steps:
                  - name: build
                    type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        NamesAlone(harness, layout, "one");

        foreach (var orphan in new[] { new FlowStepRecord("extra", "extra", true, "Running", 1, 1, [], []), new FlowStepRecord("extra.build", "extra.build", false, "Done", 1, 1, [], []) })
        {
            var file = layout.StepRecordFile(orphan.Instance);
            harness.FileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            harness.OrchestrationStore.WriteStepRecord(file, SpeltRun.Own(layout, orphan));
        }

        Assert.True(string.CompareOrdinal(Path.GetFileName(layout.StepDirectory("extra.build")), Path.GetFileName(layout.StepDirectory("extra"))) < 0);

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(["extra", "extra.build"], taken.Said().Adopted);
        Assert.Equal(["one", "extra", "extra.build"], taken.Said().File.Steps.Select(step => step.Instance));
    }

    /// <summary>
    /// What only its step's directory names is adopted in the order the run makes such instances - a list's items, a step's
    /// visits, each by its number - and not in the order their directories' names sort, which a key's text makes another:
    /// the third item's here stands before the first's, and the tenth's before the fourth's. Each is the run's state's own
    /// from then on, linked to where it stands and spelt by no record but its own. Red where they are adopted as they are
    /// found, or where the state is handed the spelling only a step's own record keeps.
    /// </summary>
    [Fact]
    public async Task WhatOnlyADirectoryNames_IsAdoptedInTheOrderTheRunMakesSuchInstances()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: extra
                forEach: one.list
                dependsOn: [one]
                steps:
                  - name: build
                    type: orient
              - name: redo
                type: orient
                dependsOn: [one]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var runner = new Runner().On("one", _ => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": []}""")));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            await coordinator.EndsAsync(Token);
        }

        FlowStepRecord[] orphans =
        [
            new("extra", "extra", true, "Running", 1, 1, [], []),
            .. Enumerable.Range(0, 11).Select(at => new FlowStepRecord($"extra[{at}]", "extra", true, "Running", 1, 1, [], [])),
            .. Enumerable.Range(1, 10).Select(visit => new FlowStepRecord(visit == 1 ? "redo" : $"redo+{visit}", "redo", false, "Done", 1, visit, [], [])),
        ];
        var found = new List<string>();

        NamesAlone(harness, layout, "one");

        foreach (var own in orphans.Select(orphan => SpeltRun.Own(layout, orphan)))
        {
            var file = layout.StepRecordFile(own.Instance);
            harness.FileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            harness.OrchestrationStore.WriteStepRecord(file, own);
            found.Add(own.Instance);
        }

        // As the directories' names sort, the third item comes before the first, and the tenth before the fourth.
        Assert.True(string.CompareOrdinal(found[3], found[1]) < 0 && string.CompareOrdinal(found[10], found[4]) < 0, string.Join(" ", found));

        var taken = TakeUp(harness, layout, definition);
        string[] made = ["extra", "extra[0]", .. Enumerable.Range(1, 10).SelectMany(at => new[] { $"extra[{at}]", at == 1 ? "redo" : $"redo+{at}" })];

        Assert.Equal(made, taken.Said().Adopted);
        Assert.Equal(["one", .. made], taken.Said().File.Steps.Select(step => step.Instance));
        Assert.Null(taken.File.Problem());
    }

    /// <summary>A workflow whose every kind of instance a run records: a round, an item of a list in it, a step of the item that fails once, the recovery's visit for it there with its step, and a question.</summary>
    private const string EveryKindOfInstance = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: mend
              type: orient
        steps:
          - name: plan
            type: orient
          - name: rounds
            dependsOn: [plan]
            repeat:
              until: gate.ok
              maxIterations: 2
            steps:
              - name: items
                forEach: plan.list
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
                  - name: ask
                    type: pause
                    question: go on?
                    options: [go]
                    dependsOn: [build]
              - name: gate
                type: orient
                dependsOn: [items]
        """;

    /// <summary>A run of <see cref="EveryKindOfInstance"/> in <paramref name="directory"/>, its first session ended paused at the item's question: every record but the gate's is made.</summary>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, WorkflowDefinition Definition)> PausedInAnItemAsync(string directory)
    {
        var definition = Parse(EveryKindOfInstance);
        var runner = new Runner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": ["a"]}""")))
            .On("build", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, 0));
        var (harness, layout, records) = Records("r1", directory, definition);

        using (records)
        {
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        return (harness, layout, definition);
    }

    /// <summary>The question of a run <see cref="PausedInAnItemAsync"/> left answered, and the run driven to its end.</summary>
    private static async Task AnsweredToItsEndAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition, string directory)
    {
        var (_, _, again) = Records("r1", directory, definition);

        using (again)
        {
            var next = new Runner().On("gate", _ => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"ok": true}""")));
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "go", null, out var problem), problem);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["rounds#1.gate"], next.Started);
        }
    }

    /// <summary>How <paramref name="records"/> name the declared step of each instance: its spelling, what the record calls the step, and the place beside it.</summary>
    private static IEnumerable<(string Instance, string Step, int? Place)> DeclaredIn(IEnumerable<FlowStepRecord> records, FlowInstanceTree ids)
        => records.Select(step => (ids.Spelt(step.Instance), step.Step, step.Place)).OrderBy(step => step.Item1, StringComparer.Ordinal);

    /// <summary>
    /// The questions a resume takes up from the steps' own records are put after the run's own in the order they were raised,
    /// whatever order the steps stand in: the step that stands first and asked last has its question put last, so the loop,
    /// the status and every reader list them as the session that asked would have; none of the steps says one after. Red
    /// where they are put in the order the run's steps stand (FlowResume.TakeUpTheAsking).
    /// </summary>
    [Fact]
    public void QuestionsTakenUpFromTheStepsRecords_ArePutInTheOrderRaised_NeverTheOrderTheStepsStand()
    {
        var keys = new FlowInstanceTree(keyed: true);
        var (late, early) = (keys.Member(null, "late", 1), keys.Member(null, "early", 1));
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var held = Asked("q1", keys.Member(null, "first", 1), 0) with { State = "answered" };
        var questions = new FlowQuestionsFile(1, "r1", at, [held]);
        var reconciled = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(StringComparer.Ordinal), "Running", new FlowBudgetRecord(0, 0, 0), 0, [Running(late, "late", Asked("q3", late, 2)), Running(early, "early", Asked("q2", early, 1))], [], at);

        var (taken, steps, put) = FlowResume.TakeUpTheAsking(questions, reconciled);

        Assert.True(put);
        Assert.Equal(["q1", "q2", "q3"], taken.Questions.Select(question => question.Id));
        Assert.Equal(at.AddMinutes(2), taken.UpdatedAt);
        Assert.Equal([late, early], steps.Steps.Select(step => step.Instance));
        Assert.All(steps.Steps, step => Assert.Null(step.Asking));

        FlowQuestionEntry Asked(string id, string step, int minutes)
            => new(id, "open", "ask", at.AddMinutes(minutes), [], [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")], [], RaisedBy: new FlowQuestionRaisedBy("step", step, "watcher"));

        FlowStepRecord Running(string id, string step, FlowQuestionEntry asking)
            => new(id, step, false, "Running", 1, 1, [], []) { Parent = keys.LinkOf(id).Parent, Mark = keys.LinkOf(id).Mark, Asking = asking };
    }

    /// <summary>Every step's own record of the run, as it is on the disk.</summary>
    private static IReadOnlyList<(string File, FlowStepRecord Record)> OwnRecords(HarnessFactory harness, OrchestratorLayout layout)
        => [.. Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Select(file => (file, harness.OrchestrationStore.ReadStepRecord(file)!))];

    /// <summary>
    /// A run names each declared step in its records by the step's own name and its number in the definition, never by its
    /// dotted path - in the run's state, in the step's own record, in each event and in the thread of the failure a visit of
    /// the recovery puts right: an iteration's and an item's record by the loop it is one turn of, and a visit of the
    /// recovery by the recovery, whatever scope it was taken in. Red where a record names a step by where its instance
    /// stands, or by a path.
    /// </summary>
    [Fact]
    public async Task ARunsRecords_NameEachDeclaredStep_ByItsNameAndItsPlace()
    {
        using var temp = new TempDirectory();
        var (harness, layout, _) = await PausedInAnItemAsync(temp.Path);
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var ids = FlowInstanceTree.Of(flow);
        (string, string, int?)[] named =
        [
            ("plan", "plan", 0),
            ("rounds", "rounds", 1),
            ("rounds#1", "rounds", 1),
            ("rounds#1.items", "items", 2),
            ("rounds#1.items[0]", "items", 2),
            ("rounds#1.items[0].ask", "ask", 4),
            ("rounds#1.items[0].build", "build", 3),
            ("rounds#1.items[0].build+2", "build", 3),
            ("rounds#1.items[0].recover", "recover", 6),
            ("rounds#1.items[0].recover.mend", "mend", 7),
        ];

        Assert.Equal(named, DeclaredIn(flow.Steps, ids));
        Assert.Equal(named, DeclaredIn(OwnRecords(harness, layout).Select(own => own.Record), ids));

        var visit = Assert.Single(flow.Steps, step => step.Thread is not null);

        Assert.Equal("rounds#1.items[0].recover", ids.Spelt(visit.Instance));
        Assert.Equal(new FlowRecoveryThread(visit.Parent!) { Place = 3 }, visit.Thread);

        var told = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events;

        var said = told.Where(happened => happened.Instance is not null).Select(happened => (ids.Spelt(happened.Instance!), happened.Step!, happened.Place)).ToHashSet();

        Assert.Subset(named.ToHashSet(), said);
        Assert.Contains(("rounds#1.items[0].build", "build", 3), said);
        Assert.Contains(("rounds#1.items[0].recover.mend", "mend", 7), said);
        Assert.All(told.Where(happened => happened.Instance is null), happened => Assert.Equal<(string?, int?)>((null, null), (happened.Step, happened.Place)));
    }

    /// <summary>
    /// A run a release up to 0.7.2 began named each declared step by its dotted path alone - an iteration's and an item's
    /// own by one with the loop's name twice, a visit of the recovery by one through the scope of the failure - and is read
    /// so for ever: it is resumed, its state then names every step by its place, the thread of the failure the recovery put
    /// right among them, and its event log goes on with events that name their step so beside the ones that release wrote.
    /// Each record says which way it names its step, never the run.
    /// </summary>
    [Fact]
    public async Task ARunRelease072Began_IsReadByItsDottedPaths_AndGoesOnByPlaces_InOneEventLog()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await PausedInAnItemAsync(temp.Path);

        _ = EarlierRelease.NamesOf072(layout);

        var spelt = OrchestrationKit.Spelt;
        (string Instance, string Step, int Place, string Path)[] named =
        [
            ("plan", "plan", 0, "plan"),
            ("rounds", "rounds", 1, "rounds"),
            ("rounds#1", "rounds", 1, "rounds.rounds"),
            ("rounds#1.items", "items", 2, "rounds.items"),
            ("rounds#1.items[0]", "items", 2, "rounds.items.items"),
            ("rounds#1.items[0].ask", "ask", 4, "rounds.items.ask"),
            ("rounds#1.items[0].build", "build", 3, "rounds.items.build"),
            ("rounds#1.items[0].build+2", "build", 3, "rounds.items.build"),
            ("rounds#1.items[0].recover", "recover", 6, "rounds.items.recover"),
            ("rounds#1.items[0].recover.mend", "mend", 7, "recover.mend"),
        ];
        var asWritten = named.Select(step => (step.Instance, step.Path, (int?)null)).ToList();
        var left = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(asWritten, DeclaredIn(left.Steps, spelt));
        Assert.Equal(asWritten, DeclaredIn(OwnRecords(harness, layout).Select(own => own.Record), spelt));
        Assert.Equal(new FlowRecoveryThread("rounds#1.items[0]", Step: "rounds.items.build"), Assert.Single(left.Steps, step => step.Thread is not null).Thread);

        var before = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events;

        await AnsweredToItsEndAsync(harness, layout, definition, temp.Path);

        var done = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(
            named.Select(step => (step.Instance, step.Step, (int?)step.Place)).Append(("rounds#1.gate", "gate", 5)).OrderBy(step => step.Item1, StringComparer.Ordinal),
            DeclaredIn(done.Steps, spelt));
        Assert.Equal(new FlowRecoveryThread("rounds#1.items[0]") { Place = 3 }, Assert.Single(done.Steps, step => step.Thread is not null).Thread);
        Assert.Equal<(string, int?)>(("gate", 5), Assert.Single(OwnRecords(harness, layout), own => own.Record.Instance == "rounds#1.gate").Record is var gate ? (gate.Step, gate.Place) : default);

        var told = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events;

        Assert.Equal(before, told.Take(before.Count));
        Assert.All(before.Where(happened => happened.Instance is not null), happened => Assert.Equal((named.Single(step => step.Instance == happened.Instance).Path, (int?)null), (happened.Step, happened.Place)));

        var after = told.Skip(before.Count).Where(happened => happened.Instance is not null).Select(happened => (happened.Instance!, happened.Step!, happened.Place)).Distinct().ToList();

        Assert.Contains(("rounds#1.gate", "gate", 5), after);
        Assert.Contains(("rounds#1.items[0].ask", "ask", 4), after);
        Assert.All(after, happened => Assert.Equal(FlowScope.Of(definition).All[happened.Place!.Value].Name, happened.Item2));
    }

    /// <summary>
    /// A record that names a step the run's frozen definition does not hold, or holds under another name, is refused before
    /// anything goes on - in the run's state and in a step's own record alike, the failed step a visit of the recovery puts
    /// right among them, and whether it is named by its place or by the path a release up to 0.7.2 wrote - naming the file,
    /// the instance as a person reads it, and what the definition holds there.
    /// </summary>
    /// <param name="own">Whether the step's own record holds it; false where the run's state does.</param>
    /// <param name="instance">The instance whose record it is.</param>
    /// <param name="named">The step in it, its place or its path; null where it stays.</param>
    /// <param name="failed">The failed step its thread names, its place or its path; null where it stays.</param>
    /// <param name="why">What is said of it.</param>
    [Theory]
    [InlineData(false, "rounds#1.items[0].build", "4", null, "names step 4 of the run's definition, which is 'ask' and not 'build'")]
    [InlineData(true, "rounds#1.items[0].build", "4", null, "names step 4 of the run's definition, which is 'ask' and not 'build'")]
    [InlineData(false, "rounds#1.items[0].build", "nowhere.build", null, "names step 'nowhere.build', and the run's definition holds none there")]
    [InlineData(true, "rounds#1.items[0].build", "nowhere.build", null, "names step 'nowhere.build', and the run's definition holds none there")]
    [InlineData(false, "rounds#1.items[0].recover.mend", "8", null, "names step 8 of the run's definition, and the definition holds 8")]
    [InlineData(true, "rounds#1.items[0].recover.mend", "8", null, "names step 8 of the run's definition, and the definition holds 8")]
    [InlineData(false, "rounds#1.items[0].recover", null, "8", "puts right the failure of a step, and names step 8 of the run's definition, and the definition holds 8")]
    [InlineData(true, "rounds#1.items[0].recover", null, "8", "puts right the failure of a step, and names step 8 of the run's definition, and the definition holds 8")]
    [InlineData(false, "rounds#1.items[0].recover", null, "nowhere.build", "puts right the failure of a step, and names step 'nowhere.build', and the run's definition holds none there")]
    [InlineData(true, "rounds#1.items[0].recover", null, "nowhere.build", "puts right the failure of a step, and names step 'nowhere.build', and the run's definition holds none there")]
    public async Task ARecordThatNamesNoStepOfTheRunsDefinition_IsRefused_NeverGuessedAt(bool own, string instance, string? named, string? failed, string why)
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await PausedInAnItemAsync(temp.Path);
        var store = harness.OrchestrationStore;
        var flow = store.ReadFlow(layout)!;
        var ids = FlowInstanceTree.Of(flow);
        FlowStepRecord Misplaced(FlowStepRecord record)
        {
            var misplaced = named is null ? record
                : int.TryParse(named, System.Globalization.CultureInfo.InvariantCulture, out var place) ? record with { Place = place }
                : record with { Step = named, Place = null };

            return failed is null ? misplaced
                : int.TryParse(failed, System.Globalization.CultureInfo.InvariantCulture, out var at) ? misplaced with { Thread = record.Thread! with { Place = at } }
                : misplaced with { Thread = record.Thread! with { Step = failed, Place = null } };
        }

        string path;

        if (own)
        {
            var (file, record) = OwnRecords(harness, layout).Single(held => ids.Spelt(held.Record.Instance) == instance);

            path = file;
            store.WriteStepRecord(file, Misplaced(record));
        }
        else
        {
            path = layout.StepsFile;
            store.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => ids.Spelt(step.Instance) == instance ? Misplaced(step) : step)] });
        }

        var refused = Assert.Throws<HarnessException>(() => TakeUp(harness, layout, definition));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"'{path}', the record of '{instance}', {why}. The run's records and its definition do not agree, and a record is never guessed at; nothing was changed.", refused.Message);
    }

    /// <summary>
    /// An engine handed a state no reader held to the definition holds it itself: a visit of the recovery whose thread names,
    /// by a path a release up to 0.7.2 wrote, a step the definition does not hold is refused as the run is rebuilt, never
    /// taken for a thread no other visit works on.
    /// </summary>
    [Fact]
    public async Task AnEngineHandedAThreadOfNoStepOfItsDefinition_RefusesIt()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await PausedInAnItemAsync(temp.Path);
        var state = TakeUp(harness, layout, definition);
        var misplaced = state with
        {
            File = state.File with
            {
                Steps = [.. state.File.Steps.Select(step => step.Thread is { } thread ? step with { Thread = thread with { Step = "nowhere.build", Place = null } } : step)],
            },
        };

        var refused = Assert.Throws<HarnessException>(() => TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: misplaced));

        Assert.Equal(
            (HarnessExit.Refused, "'rounds#1.items[0].recover' puts right the failure of a step, and names step 'nowhere.build', and the run's definition holds none there; the run's state and the definition do not agree, and a record is never guessed at"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A record that names another step of the same name - by its place, or by the path a release up to 0.7.2 wrote - is
    /// refused as the run is rebuilt: its id says where its instance stands, and of two groups that each declare a build, the
    /// second's is none of the first's.
    /// </summary>
    /// <param name="earlier">Whether the record names its step by its path.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordWhosePlaceIsNotWhereItsInstanceStands_IsRefused(bool earlier)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                steps:
                  - name: build
                    type: orient
              - name: two
                dependsOn: [one]
                steps:
                  - name: build
                    type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var ids = FlowInstanceTree.Of(flow);
        var (file, own) = OwnRecords(harness, layout).Single(held => ids.Spelt(held.Record.Instance) == "one.build");

        Assert.Equal(1, own.Place);
        harness.OrchestrationStore.WriteStepRecord(file, earlier ? own with { Step = "two.build", Place = null } : own with { Place = 3 });

        var refused = Assert.Throws<HarnessException>(() => TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition)));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"'one.build' names step {(earlier ? "'two.build'" : "3")} of the run's definition, and stands where step 1, 'one.build', is declared; the run's state and the definition do not agree, and a record is never guessed at",
            refused.Message);
    }

    /// <summary>
    /// A question its record says was raised by no step of the run - the step's spelling written in the place of its
    /// instance's key, or a step no session of the run made - is refused at the take-up, naming the file, the question and
    /// what it names, nothing of the run written: taken up, it would be raised of no step, an answer to it applied to
    /// nothing and the run waiting on it for ever. The same file naming the step by its key is taken up. Red where the
    /// take-up raises a question beside no step (FlowResume.RefuseAQuestionOfNoStep).
    /// </summary>
    /// <param name="spelt">Whether the question names its step by its spelling, else by a step the run never made.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestionRaisedByNoStepOfTheRun_IsRefusedAtTheTakeUp_NothingWritten(bool spelt)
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
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        var store = harness.OrchestrationStore;
        var asWritten = store.ReadFlowQuestions(layout)!;
        var asked = Assert.Single(asWritten.Questions);
        var named = spelt ? "holding" : "elsewhere";

        // The run names its step by a key of its own, so the spelling is no step's id.
        Assert.NotEqual(named, asked.RaisedBy!.Step);
        store.WriteFlowQuestions(layout, asWritten with { Questions = [asked with { RaisedBy = asked.RaisedBy with { Step = named } }] });

        var frozen = store.ReadDefinition(layout)!;
        var state = File.ReadAllBytes(layout.FlowFile);
        var written = new List<string>();
        var files = new Writing(harness.FileSystem, written.Add);

        var refused = Assert.Throws<HarnessException>(() => new FlowResume(new OrchestrationStore(files, harness.Output), layout, files).Load(definition, frozen));

        Assert.Equal(
            (HarnessExit.Refused, $"'{layout.QuestionsFile}' says question 'q1' was raised by '{named}', which names no step of run 'r1': the run's questions and its state do not agree, and a record is never guessed at; "
                + "nothing was changed, for a resume over it would apply its answer to no step and wait on it for ever. Put the file back as the run wrote it to go on with the run, or delete-orchestrator r1 ends it."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(written);
        Assert.Equal(state, File.ReadAllBytes(layout.FlowFile));

        // Put back as the run wrote it, the question is taken up, waiting on its step as it did.
        store.WriteFlowQuestions(layout, asWritten);
        var taken = TakeUp(harness, layout, definition);

        Assert.Equal([("q1", asked.RaisedBy.Step)], (taken.Questions ?? []).Select(question => (question.Id, question.RaisedBy!.Step)));
    }

    /// <summary>
    /// A run a release up to 0.7.2 began goes on under the dotted ids it began with to its end: every instance a session of
    /// this build makes in it is named so in the run's state, its events and its own record - none linked, none spelt beside
    /// its id - and kept under the fixed-length name this build gives a step's directory. One run's ids are all of one form.
    /// Red where a session names what it makes by keys whatever the run's records do.
    /// </summary>
    [Fact]
    public async Task ARunRelease072Began_GoesOnUnderItsDottedIdsToItsEnd()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: build
                    type: orient
                    dependsOn: [hold]
              - name: ship
                type: orient
                dependsOn: [items]
            """);
        var runner = new Runner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": ["a"]}""")))
            .Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("items[0].hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.NotEqual(0, EarlierRelease.NamesOf072(layout));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(["items", "items[0]", "items[0].build", "items[0].hold", "plan", "ship"], flow.Steps.Select(step => step.Instance).Order(StringComparer.Ordinal));
        Assert.All(flow.Steps, step => Assert.Equal<(string?, string?)>((null, null), (step.Parent, step.Mark)));
        Assert.DoesNotContain(FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events, read => read.Instance is { } instance && FlowInstanceId.IsKey(instance));

        foreach (var made in new[] { "items[0].build", "ship" })
        {
            var file = Assert.Single(
                Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories),
                file => Path.GetFileName(Path.GetDirectoryName(file)) == OrchestratorLayout.StepDirectoryName(made));
            var own = harness.OrchestrationStore.ReadStepRecord(file)!;

            Assert.Equal<(string, string?)>((made, null), (own.Instance, own.Mark));
        }
    }

    /// <summary>
    /// The index's own order is kept - the order the run made its steps - never sorted again, by a spelling or by a key:
    /// <c>b+10</c> stays after <c>b+2</c> where the run made it so, and what the index never named goes after all it did.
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
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(TestContext.Current.CancellationToken);
        }

        // The order the run made them, and then the other one: whatever either is sorted by, one of the two is not sorted.
        IsKept(["z", "a"]);

        var file = harness.OrchestrationStore.ReadFlow(layout)!;
        harness.OrchestrationStore.WriteFlow(layout, file with { Steps = [.. file.Steps.Reverse()] });

        IsKept(["a", "z"]);

        void IsKept(string[] order)
        {
            Assert.Equal(order, TakeUp(harness, layout, definition).Said().File.Steps.Select(step => step.Instance));
            Assert.Equal(order, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance));
        }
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
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(TestContext.Current.CancellationToken);
        }

        // The crash's cut: the step's own record written with its handler owed and an answer it was given, the index not.
        var own = harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile("one"))!;
        harness.OrchestrationStore.WriteStepRecord(layout.StepRecordFile("one"), own with { Handlers = [new FlowHandlerState("tidy", "owed")], Answers = [new FlowAnswerGiven("q1", "go")] });

        var taken = TakeUp(harness, layout, definition);
        var step = Assert.Single(taken.Said().File.Steps);

        Assert.Equal(["one"], taken.Said().Differing);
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
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(TestContext.Current.CancellationToken);
        }

        var began = harness.OrchestrationStore.ReadSpeltFlow(layout)!.StartedAt;
        var (events, _) = SpeltRun.ReadEvents(layout);
        var lines = File.ReadAllLines(layout.EventsFile);

        File.Delete(layout.WorkflowStatusFile);
        File.WriteAllText(layout.EventsFile, string.Join("\n", lines[..^1]) + "\n");

        var taken = TakeUp(harness, layout, definition);
        var context = FlowRunContext.Resumed(definition, taken.File);

        Assert.Equal(began, context.StartedAt);
        Assert.Equal(FlowRunContext.DigestOf(definition), context.DefinitionDigest);

        using (var again = FlowEventLog.Open(harness.FileSystem, layout.EventsFile, FlowEventLog.Read(harness.FileSystem, layout.EventsFile)))
        {
            Assert.Equal(events.Count, again.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 2).Seq);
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
              - name: work
                type: orient
                dependsOn: [one]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(TestContext.Current.CancellationToken);
        }

        NamesAlone(harness, layout, "one");

        var inAgent = layout.AgentStepRecordFile("a1", "work");
        Directory.CreateDirectory(Path.GetDirectoryName(inAgent)!);
        harness.OrchestrationStore.WriteStepRecord(inAgent, SpeltRun.Own(layout, new FlowStepRecord("work", "work", false, "Running", 1, 1, [], [], Type: "build", Agent: "a1")));

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(["work"], taken.Said().Adopted);
        Assert.Equal(["one", "work"], taken.Said().File.Steps.Select(step => step.Instance));
        Assert.Equal("a1", taken.Said().File.Steps[1].Agent);
    }

    /// <summary>
    /// A session writes of the run's questions those it changed alone: an answer says its own question again and no other,
    /// a session that takes the run up and goes on with an answer writes nothing of the one still open until that one is
    /// answered, and one that takes it up with nothing to go on with is refused, writing none.
    /// </summary>
    [Fact]
    public async Task ASession_WritesOfTheRunsQuestionsThoseItChangedAlone()
    {
        using var temp = new TempDirectory();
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
              - name: third
                type: pause
                question: the third?
                options: [go, stay]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        List<string> saidAfter(int lines)
            => [.. File.ReadLines(layout.QuestionsFile).Skip(lines).SelectMany(line => JsonNode.Parse(line)!["put"]!.AsArray()).Select(question => question!["id"]!.GetValue<string>()).Distinct()];
        string[] left;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["q1", "q2", "q3"], saidAfter(1).Order(StringComparer.Ordinal));

            var asked = File.ReadAllLines(layout.QuestionsFile).Length;

            Assert.True(coordinator.TryAnswer("q3", "go", out var none), none);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["q3"], saidAfter(asked));

            left = File.ReadAllLines(layout.QuestionsFile);
        }

        var (_, _, refused) = Records("r1", temp.Path, definition);

        using (refused)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: refused, resume: TakeUp(harness, layout, definition));

            Assert.Equal(
                "nothing of this run can run until the question of step 'first' is answered; answer-orchestrator answers it",
                (await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token))).Message);
            Assert.Equal(left, File.ReadAllLines(layout.QuestionsFile));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: again, resume: TakeUp(harness, layout, definition));

            Assert.True(coordinator.TryAnswer("q2", "go", out var none), none);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["q2"], saidAfter(left.Length));

            var asked = File.ReadAllLines(layout.QuestionsFile).Length;

            Assert.True(coordinator.TryAnswer("q1", "go", out none), none);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["q1"], saidAfter(asked));
        }
    }

    /// <summary>
    /// A session writes of the run's record of affected tests the entry a step keeps alone, however many the record holds: one
    /// kept, one joined to what its key held, with each why it says first, and one a step its when skips takes out, by its
    /// key; and one that takes the run up goes on from there.
    /// </summary>
    [Fact]
    public async Task ASession_WritesOfTheRunsAffectedTestsTheEntryItKeptAlone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: test
                filter: [A.1]
                affected: 'a'
              - name: two
                type: test
                dependsOn: [one]
                filter: [B.1]
                filterWhen: 'false'
                affected: 'b'
              - name: again
                type: test
                dependsOn: [two]
                filter: [A.2]
                affected: 'a'
              - name: hold
                type: reason
                dependsOn: [again]
                prompt: work.md
                outputs: work.json
              - name: gone
                type: test
                dependsOn: [hold]
                filter: [B.1]
                affected: 'b'
                when: 'false'
            """);
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(["put a", "put b, unknownsSaid", "put a"], Said());

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: again, resume: TakeUp(harness, layout, definition));

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(["put a", "put b, unknownsSaid", "put a", "drop b"], Said());
        Assert.Equal(["A.1", "A.2"], Assert.Single(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries).Filters);

        // Each change of the record as its line says it: what it puts and takes out by key, and that it says a why first.
        IReadOnlyList<string> Said()
            => [.. File.ReadLines(layout.AffectedTestsFile).Skip(1).Select(line => string.Join(", ", JsonNode.Parse(line)!.AsObject().Where(member => member.Key != "at").Select(member => member.Key switch
            {
                "put" => "put " + string.Join(" ", member.Value!.AsArray().Select(entry => entry!["key"]!.GetValue<string>())),
                "drop" => "drop " + string.Join(" ", member.Value!.AsArray().Select(key => key!.GetValue<string>())),
                var other => other,
            })))];
    }

    /// <summary>
    /// A run's questions, issues or affected tests missing are refused by name, never made again empty: a step waiting on a
    /// question would wait for ever, and a gate reading run.affectedTests would run none of the tests the run's work affects.
    /// </summary>
    [Theory]
    [InlineData("questions.jsonl", "its questions and answers")]
    [InlineData("pre-existing-issues.jsonl", "its pre-existing issues")]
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
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(TestContext.Current.CancellationToken);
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

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began resumes with its record of affected tests read as what it says: each unit a step kept there
    /// - a filter a person wrote out as a list, or the names an agent's expression yielded, that release saying nothing of
    /// which - is one of no known giver, so no leg's runner is given any of it as its filter, run.affectedTests hands none
    /// on, and a step that runs the run's work items together runs every leg whole for it, saying why.
    /// </summary>
    [Fact]
    public async Task ARunRelease072Began_ResumesWithItsAffectedTestsOfNoKnownGiver_NoneHandedOnAndEveryLegWhole()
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
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(TestContext.Current.CancellationToken);
        }

        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*",
                    "Cart.Adds"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var entry = Assert.Single(TakeUp(harness, layout, definition).AffectedTests!);
        var leg = FlowAffectedTestsFile.Together([entry]).Of("native");

        Assert.Empty(entry.Units);
        Assert.Empty(entry.Filters);
        Assert.Equal(["Parser.*", "Cart.Adds"], entry.Unsourced);
        Assert.Equal(
            new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { [FlowAffectedTestsFile.UnknownMember] = FlowAffectedTestsFile.UnknownOf(entry) }).ToJsonString(),
            FlowAffectedTestsFile.ValueOf([entry]).ToJsonString());
        Assert.Empty(leg.Filters);
        Assert.Empty(leg.Named);
        Assert.Empty(leg.Units);
        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            leg.WholeBecause);
    }

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began resumes with each entry of its record of affected tests of the work item
    /// of the step that kept it, which that release never said: a later step of that item that fills the key joins the
    /// entry, as it did then, never refused as another owner's, and one its when skips takes the entry out; a step of no
    /// work item that fills the key then fails 12, naming the item whose entry it is, or keeps it anew where it was taken
    /// out. Red where the entry is read as one of no work item.
    /// </summary>
    /// <param name="skipped">Whether the item's later step is skipped by its when.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunRelease072Began_ResumesWithEachEntryOfTheItemOfTheStepThatKeptIt_ItsLaterStepJoiningIt(bool skipped)
    {
        using var temp = new TempDirectory();
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: verify
                    type: test
                    dependsOn: [hold]
                    when: '{{(skipped ? "false" : "true")}}'
                    filter: [B.1]
                    affected: 'a'
              - name: other
                type: test
                dependsOn: [items]
                filter: [C.1]
                affected: 'a'
            """);
        var runner = new Runner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": ["a"]}""")))
            .Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("items[0].hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // That release kept the item's units under 'a', saying no owner, for the item's step.
        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);
            var verify = coordinator.Instances["items[0].verify"];
            var other = coordinator.Instances["other"];

            if (skipped)
            {
                Assert.Equal((FlowRunStatus.Done, "its when read false", FlowInstanceState.Done), (end.Status, verify.SkippedBecause, other.State));
            }
            else
            {
                Assert.Equal((FlowRunStatus.Failed, FlowInstanceState.Done), (end.Status, verify.State));
                Assert.Equal(
                    (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'affected' of 'other': 'a' fills to 'a', under which the run's record of affected tests keeps the units of work item 'items[0]', and this step is one of no work item: a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone - fill a key of its own"),
                    (other.State, other.Exit, other.Error));
            }
        }

        // The item's later step joined its entry, which stays the item's; taken out by the skip, the entry is the step's of
        // no work item that kept the key anew.
        var entry = Assert.Single(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries);

        if (skipped)
        {
            Assert.Equal(((string?)null, "other"), (entry.Item, entry.By));
            Assert.Empty(entry.Unsourced);
            Assert.Equal(["C.1"], entry.Filters);
        }
        else
        {
            Assert.Equal(((string?)"items[0]", "items[0].verify"), (entry.Item, entry.By));
            Assert.Equal(["Parser.*"], entry.Unsourced);
            Assert.Equal(["B.1"], entry.Filters);
        }
    }

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began, whose gate's filter reads run.affectedTests - the way that release ran what its work items
    /// kept - resumes and runs every leg of the gate whole, each entry of no known giver saying why in the record's order:
    /// never skipped as naming no test, for none of those units reaches run.affectedTests, and given less it would run fewer
    /// than that release did. A step whose filter reads something else runs what it read, and one whose filterWhen reads
    /// false runs every test with no such reason, for it read no filter.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseGateReadsTheAffectedTests_RunsEveryLegWholeSayingWhy_NeverSkippedAsNamingNone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: hold
                type: reason
                prompt: work.md
                outputs: work.json
              - name: think
                type: orient
                dependsOn: [hold]
              - name: gate
                type: test
                dependsOn: [think]
                filter: 'run.affectedTests'
                noTests: 'no work item kept a test'
              - name: unfiltered
                type: test
                dependsOn: [gate]
                filter: 'run.affectedTests'
                filterWhen: 'false'
              - name: named
                type: test
                dependsOn: [unfiltered]
                filter: 'think.tests'
            """);
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                },
                {
                  "key": "b",
                  "units": [
                    "Cart.Adds"
                  ],
                  "by": "items[1].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner()
                .On("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"tests": ["Alpha"]}""")))
                .On("gate", Ran)
                .On("unfiltered", Ran)
                .On("named", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["gate"].State, coordinator.Instances["gate"].SkippedBecause));
        }

        // Every leg of the gate whole, each entry of a release from 0.6.21 to 0.7.2 said once in the record's order, and nothing given by name
        // or as a filter.
        var gate = runs["gate"];

        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known; "
                + "a release from 0.6.21 to 0.7.2 kept 'b''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            gate.Together!.Of("native").WholeBecause);
        Assert.Empty(gate.Names);
        Assert.Null(gate.Step.Filter);
        Assert.Equal(WorkflowStep.FilterFromNamed, gate.Step.FilterFrom);

        // Its filterWhen read false: no filter was read, so every test runs as it always does there, with no reason of the record's.
        Assert.Null(runs["unfiltered"].Together);
        Assert.Empty(runs["unfiltered"].Names);

        // A filter that reads something else runs what it read.
        Assert.Null(runs["named"].Together);
        Assert.Equal(["Alpha"], runs["named"].Names);
    }

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began is known as one for its whole life: its record of affected tests marked so (beganSchema1) where
    /// this release first read it, the mark stays for good, though no entry holds a unit of no known
    /// giver any longer - so a value that release made from such units is still read as one whose tests are not known
    /// (FlowAffected072.Holds, FlowAffectedTestsFile.Read) - and a run this release began writes none.
    /// </summary>
    /// <param name="beganSchema1">Whether the record the resume reads is marked as of a run a release from 0.6.21 to 0.7.2 began.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunRelease072Began_IsKnownAsOneForItsWholeLife_ItsRecordsMarkWrittenWithEveryRecordAfter(bool beganSchema1)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: hold
                type: reason
                prompt: work.md
                outputs: work.json
              - name: keep
                type: test
                dependsOn: [hold]
                filter: [A.1]
                affected: 'k'
            """);
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // Every entry that held a unit of no known giver is gone: the mark alone tells.
        harness.OrchestrationStore.WriteAffectedTests(
            layout,
            new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", DateTimeOffset.UtcNow, []) { BeganSchema1 = beganSchema1 },
            FlowInstanceTree.Of(null));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("keep", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // The step's units were kept after the resume, and the record written then says what the one it read said.
        var written = harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!;

        Assert.Equal(("k", beganSchema1), (Assert.Single(written.Entries).Key, written.BeganSchema1));
    }

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began, whose record holds no unit of no known giver any longer - only its mark says that release
    /// began it - reaches a test step whose filter yields the object that says what an entry since removed held is not
    /// known: the coordinator reads the filter at the step's start with the record's mark (FlowCoordinator, by
    /// FlowAffectedTestsFile.Read), so the object is read as what that release may have kept, every leg run whole saying
    /// so (FlowAffectedTogether.Unknown), never refused as an object the record does not say. Red where the step's read is
    /// handed no mark.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseFilterYieldsARemovedEntrysUnknown_RunsEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: hold
                type: reason
                prompt: work.md
                outputs: work.json
              - name: think
                type: orient
                dependsOn: [hold]
              - name: whole
                type: test
                dependsOn: [think]
                filter: 'think.tests'
            """);
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The entry that held units of no known giver is gone: the mark alone tells the run is one a release from 0.6.21 to 0.7.2 began.
        harness.OrchestrationStore.WriteAffectedTests(
            layout,
            new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", DateTimeOffset.UtcNow, []) { BeganSchema1 = true },
            FlowInstanceTree.Of(null));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            // What the removed entry 'a' was said as, under the one member that says what is not known.
            var resumed = new Runner()
                .On("think", _ => FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: JsonNode.Parse("""
                        {"tests": [{"unknown": "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so which tests they select is not known"}]}
                        """)))
                .On("whole", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var whole = runs["whole"];

        Assert.Equal(
            "its filter read that a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; "
                + "a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known",
            whole.Together!.Of("native").WholeBecause);
        Assert.Empty(whole.Names);
    }

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began, every entry that held units of no known giver since removed, resumes into a use it had
    /// opened, the use's input filled from run.affectedTests as that release filled it: a test step inside that keeps its
    /// units under a key reads the input as what that release may have kept and runs every leg whole - and keeps that with
    /// its entry (FlowAffectedTests.Unknown, by FlowCoordinator.KeepUnits), so the gate that runs the run's work items
    /// together runs every leg whole for it too, saying why, never skipped as keeping no test, and run.affectedTests says it
    /// again where the entry stands. Red where the entry keeps nothing of what its filter read so: the gate is skipped,
    /// running fewer tests than the step it reads ran.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseUseInputIsReadByAStepThatKeepsItsUnits_RunsTheItemsGateEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                inputs:
                  - name: tests
                    kind: value
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: keep
                    type: test
                    dependsOn: [hold]
                    filter: 'input.tests'
                    affected: 'k'
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                    with:
                      tests: run.affectedTests
                  - name: gate
                    type: test
                    dependsOn: [part]
                    filterFrom: items
                  - name: told
                    type: test
                    dependsOn: [gate]
                    filter: 'run.affectedTests'
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("part.hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The use opened under a release from 0.6.21 to 0.7.2, its input holding the units that release's record kept; the entry that kept
        // them was removed since (its step skipped by its when), so the record holds none.
        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": []
            }
            """);
        Assert.Equal(2, EarlierRelease.InputOf072(layout, "part", "tests", new JsonArray("Cart.*", "Shop.Rate")));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner().On("keep", Ran).On("gate", Ran).On("told", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["gate"].State, coordinator.Instances["gate"].SkippedBecause));
        }

        const string Gone = "a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; "
            + "a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known";

        // The step that read the input ran every leg whole, and its entry keeps why, as it was written.
        Assert.Equal("its filter read that " + Gone, runs["part.keep"].Together!.Of("native").WholeBecause);
        Assert.Empty(runs["part.keep"].Names);

        var kept = Assert.Single(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries);

        Assert.Equal("k", kept.Key);
        Assert.Empty(kept.Units);
        Assert.Empty(kept.Filters);
        Assert.Equal([Gone], kept.Unknown);

        // The gate runs every leg whole for it, saying why; and a filter that reads run.affectedTests reads it again.
        Assert.Equal("'k' ran every test of its legs: its filter read that " + Gone, runs["gate"].Together!.Of("native").WholeBecause);
        Assert.Equal("its filter read that " + Gone, runs["told"].Together!.Of("native").WholeBecause);
        Assert.Empty(runs["told"].Names);
    }

    /// <summary>
    /// A step whose filter reads run.affectedTests while an entry a release from 0.6.21 to 0.7.2 kept holds units of no known giver runs every
    /// leg whole for it and keeps that with its own entry, so once that entry is removed - the step that kept it, of no work
    /// item as the entry is, skipped by its when - the gate that runs the run's work items together still runs every leg whole for the step that
    /// read it, saying why, never skipped as keeping no test. Red where the step's entry keeps nothing of what its filter
    /// read so.
    /// </summary>
    [Fact]
    public async Task AStepThatReadAnEntrysUnknownAndKeptItsUnits_LeavesTheItemsGateEveryLegWhole_ThoughThatEntryIsRemovedLater()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: hold
                type: reason
                prompt: work.md
                outputs: work.json
              - name: read
                type: test
                dependsOn: [hold]
                filter: 'run.affectedTests'
                affected: 'k'
              - name: left
                type: test
                dependsOn: [read]
                filter: [Left.1]
                affected: 'a'
                when: 'false'
              - name: gate
                type: test
                dependsOn: [left]
                filterFrom: items
            """);
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "left",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner().On("read", Ran).On("gate", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal("its when read false", coordinator.Instances["left"].SkippedBecause);
            Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["gate"].State, coordinator.Instances["gate"].SkippedBecause));
        }

        const string A = "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded";

        // The step that read 'a''s unknown ran every leg whole for 'a'; 'a' is gone, and the step's own entry says why.
        Assert.Equal(A + ", so none is given its runner, and what it needs there is not known", runs["read"].Together!.Of("native").WholeBecause);

        var kept = Assert.Single(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries);

        Assert.Equal("k", kept.Key);
        Assert.Equal([A + ", so which tests they select is not known"], kept.Unknown);
        Assert.Equal(
            "'k' ran every test of its legs: its filter read that " + A + ", so which tests they select is not known",
            runs["gate"].Together!.Of("native").WholeBecause);

        // That release's record was turned by the first write, its units as ones of no known giver, the run marked so and its
        // document gone; the entry taken out since is a line that says so, and nothing else.
        var lines = File.ReadAllLines(layout.AffectedTestsFile).Select(line => JsonNode.Parse(line)!.AsObject()).ToList();

        Assert.False(File.Exists(OrchestratorLayout.EarlierFileOf(layout.AffectedTestsFile)));
        Assert.Equal(
            ["schema run log", "at put unknownsSaid beganSchema1", "at drop"],
            lines.Select(line => string.Join(" ", line.Select(member => member.Key))));
        Assert.Equal(["a", "k"], lines[1]["put"]!.AsArray().Select(entry => entry!["key"]!.GetValue<string>()));
        Assert.Equal(("[]", """["Parser.*"]"""), (lines[1]["put"]![0]!["units"]!.ToJsonString(), lines[1]["put"]![0]!["unsourced"]!.ToJsonString()));
        Assert.Equal("""["a"]""", lines[2]["drop"]!.ToJsonString());
    }

    /// <summary>
    /// A gate of a used workflow reads run.affectedTests through what its use gives it: the use fills an input with it, and
    /// a use inside that one fills its own input with that input, which the gate's filter reads. Resumed over a record a release
    /// from 0.6.21 to 0.7.2 wrote, that gate runs every leg whole, saying why, never skipped as naming no test: the value its filter reads,
    /// handed on through both inputs, says which tests those units select is not known (FlowAffectedTestsFile.Read), though
    /// it holds none of them. A step of the same use whose filter reads another input, given a step's output, runs what it
    /// read.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseUsedGateIsGivenTheAffectedTestsByItsUse_RunsEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/gate/gate.yml"] = """
                name: gate
                inputs:
                  - name: tests
                    kind: value
                  - name: named
                    kind: value
                steps:
                  - name: check
                    type: test
                    filter: 'input.named'
                  - name: inner
                    use: ../inner/inner.yml
                    dependsOn: [check]
                    with:
                      tests: input.tests
                """,
            ["flow/inner/inner.yml"] = """
                name: inner
                inputs:
                  - name: tests
                    kind: value
                steps:
                  - name: whole
                    type: test
                    filter: 'input.tests'
                    noTests: 'no work item kept a test'
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: think
                    type: orient
                    dependsOn: [hold]
                  - name: gate
                    use: ./gate/gate.yml
                    dependsOn: [think]
                    with:
                      tests: run.affectedTests
                      named: think.tests
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner()
                .On("think", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"tests": ["Alpha"]}""")))
                .On("check", Ran)
                .On("whole", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["gate.inner.whole"].State, coordinator.Instances["gate.inner.whole"].SkippedBecause));
        }

        // The gate two uses down runs every leg whole, the entry of a release from 0.6.21 to 0.7.2 saying why, nothing given by name.
        var whole = runs["gate.inner.whole"];

        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            whole.Together!.Of("native").WholeBecause);
        Assert.Empty(whole.Names);

        // The input the use fills with a step's output is no read of the record: what it read runs.
        Assert.Null(runs["gate.check"].Together);
        Assert.Equal(["Alpha"], runs["gate.check"].Names);
        Assert.Equal(["gate.check", "gate.inner.whole"], runs.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A step that would choose by changes beside its filter, whose filter reads run.affectedTests - which a definition's own
    /// check refuses, and a definition the run holds may still say - resumed over a record a release from 0.6.21 to 0.7.2 wrote, runs every
    /// leg whole, saying why, as one that runs what it is named does: what the record's units select is not known, so it is
    /// never handed its runner as a step that asks its item's changes, which would run fewer than that release did.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseStepChoosingByChangesReadsTheAffectedTests_RunsEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: hold
                type: reason
                prompt: work.md
                outputs: work.json
              - name: gate
                type: test
                dependsOn: [hold]
                filterFrom: both
                filter: 'run.affectedTests'
            """);
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("gate", run =>
            {
                lock (runs)
                {
                    runs.Add(run.Spelling, run);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // Every leg whole, the entry of a release from 0.6.21 to 0.7.2 saying why; nothing asked of changes, given by name or as a filter.
        var gate = Assert.Single(runs).Value;

        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            gate.Together!.Of("native").WholeBecause);
        Assert.Equal(WorkflowStep.FilterFromNamed, gate.Step.FilterFrom);
        Assert.Null(gate.Step.Filter);
        Assert.Empty(gate.Names);
        Assert.Empty(gate.Named);
    }

    /// <summary>
    /// The same step of a work item, which names a key of its own (affected), runs every leg whole and answers nothing for
    /// the run's record of affected tests: the engine kept nothing under that key, so the step's runner is handed none to
    /// answer under (FlowStepRun.KeptUnder), its attempt never says an entry nobody made was taken out while it ran, and the
    /// choice it owes its item stays owed, so the gate runs every leg whole for the item.
    /// </summary>
    [Fact]
    public async Task AWorkItemsStepARunRelease072BeganRunsWholeForWhatItsFilterReads_KeepsNothingUnderTheKeyItNames_AndSaysNoneWasTakenOut()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: verify
                    type: test
                    dependsOn: [hold]
                    filterFrom: both
                    filter: 'run.affectedTests'
                    affected: 'k'
            """);
        var runner = new Runner()
            .Hold("items[0].hold")
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"list": ["one"]}""")));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("items[0].hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        var runs = new List<FlowStepRun>();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // Its runner answers how its legs came out under the key it is handed, as the leg runner does, and nothing where
            // it is handed none.
            var resumed = new Runner().On("verify", run =>
            {
                lock (runs)
                {
                    runs.Add(run);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success) with
                {
                    Affected = run.KeptUnder is { } key ? new FlowAffectedTests(key, [], run.Instance, default) : null,
                };
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal<string?>([null], coordinator.Instances["items[0].verify"].Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        }

        // Every leg whole for what its filter read, and no key to answer under, though the step names one.
        var verify = Assert.Single(runs);

        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            verify.Together!.Of("native").WholeBecause);
        Assert.Equal("k", verify.Step.Affected);
        Assert.Null(verify.KeptUnder);

        // The item's own choice is owed on every leg still, and nothing is kept under the key the step names.
        Assert.Equal(
            [("a", (int?)null), ("items[0]", 0)],
            harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries.Select(entry => (entry.Key, entry.Legs?.Count)));
    }

    /// <summary>
    /// A use a run a release from 0.6.21 to 0.7.2 began had opened, its input filled from run.affectedTests, keeps that input as that release
    /// filled it - a flat list of the units its record kept - and takes it back where the run resumes: read as this release
    /// reads that record, those units are of no known giver, so the gate whose filter reads the input runs every leg whole,
    /// saying why, never given them as an agent's names.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseUseOpenedFilledFromTheAffectedTests_ResumesItsGateRunningEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/gate/gate.yml"] = """
                name: gate
                inputs:
                  - name: tests
                    kind: value
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: whole
                    type: test
                    dependsOn: [hold]
                    filter: 'input.tests'
                    noTests: 'no work item kept a test'
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: gate
                    use: ./gate/gate.yml
                    with:
                      tests: run.affectedTests
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate.hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The use opened under a release from 0.6.21 to 0.7.2: its input holds the units that release's record kept, as it filled it.
        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);
        Assert.Equal(2, EarlierRelease.InputOf072(layout, "gate", "tests", new JsonArray("Parser.*")));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("whole", run =>
            {
                lock (runs)
                {
                    runs.Add(run.Spelling, run);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // Every leg whole, the entry of a release from 0.6.21 to 0.7.2 saying why; nothing given by name or as a filter.
        var whole = Assert.Single(runs).Value;

        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            whole.Together!.Of("native").WholeBecause);
        Assert.Empty(whole.Names);
        Assert.Null(whole.Step.Filter);
    }

    /// <summary>
    /// A use a run a release from 0.6.21 to 0.7.2 began had opened keeps its input as that release filled it - a flat list -
    /// in its own record until that record is written again, and a session may end before it is: resumed again over the
    /// record of affected tests this release wrote since - of schema 2, marked as of a run such a release began, no entry
    /// holding a unit of no known giver any longer - the resume reads the list as that release's by the mark alone
    /// (FlowAffected072, handed it where the resume reads what each record kept), so the gate whose filter reads the input
    /// runs every leg whole, saying why, never given those texts as an agent's names. Red where the resume's reading is
    /// handed no mark.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseUseOpenedKeepsItsListAtALaterResume_IsReadByTheMarkAlone_ItsGateRunningEveryLegWhole()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/gate/gate.yml"] = """
                name: gate
                inputs:
                  - name: tests
                    kind: value
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: whole
                    type: test
                    dependsOn: [hold]
                    filter: 'input.tests'
                    noTests: 'no work item kept a test'
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: gate
                    use: ./gate/gate.yml
                    with:
                      tests: run.affectedTests
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate.hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The use's own record holds the list the earlier release filled it with; the record of affected tests is the one
        // this release wrote at a resume since, the entry that held those units removed, the mark kept.
        harness.OrchestrationStore.WriteAffectedTests(
            layout,
            new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", DateTimeOffset.UtcNow, []) { BeganSchema1 = true },
            FlowInstanceTree.Of(null));
        Assert.Equal(2, EarlierRelease.InputOf072(layout, "gate", "tests", new JsonArray("Parser.*", "Cart.Adds")));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("whole", run =>
            {
                lock (runs)
                {
                    runs.Add(run.Spelling, run);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // Every leg whole, saying the list may hold units that release kept; nothing given by name or as a filter.
        var whole = Assert.Single(runs).Value;

        Assert.Equal(
            "its filter read that a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; "
                + "a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known",
            whole.Together!.Of("native").WholeBecause);
        Assert.Empty(whole.Names);
        Assert.Null(whole.Step.Filter);
    }

    /// <summary>
    /// A use a run a release from 0.6.21 to 0.7.2 began ended before the pause, its declared output read from run.affectedTests - and a block
    /// that ended gathering such an output - keeps that value as that release made it, a flat list of the units its record
    /// kept, and the resume takes it back read as this release reads that record: those units are of no known giver, so a
    /// gate whose filter reads the output, one whose filter reads the list the block gathered, and one inside a use the resume
    /// opens whose with reads the output each run every leg whole, saying why - never given them as an agent's names, which
    /// would run fewer than that release ran.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseUseEndedWithAnOutputFromTheAffectedTests_ResumesEachGateReadingItRunningEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
            ["flow/next/next.yml"] = """
                name: next
                inputs:
                  - name: tests
                    kind: value
                steps:
                  - name: inner
                    type: test
                    filter: 'input.tests'
                    noTests: 'no work item kept a test'
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                  - name: wrap
                    gather: [told]
                    steps:
                      - name: inside
                        use: ./part/part.yml
                  - name: hold
                    type: reason
                    dependsOn: [part, wrap]
                    prompt: work.md
                    outputs: work.json
                  - name: last
                    type: test
                    dependsOn: [hold]
                    filter: 'part.told'
                    noTests: 'no work item kept a test'
                  - name: gathered
                    type: test
                    dependsOn: [hold]
                    filter: 'wrap.told'
                    noTests: 'no work item kept a test'
                  - name: next
                    use: ./next/next.yml
                    dependsOn: [hold]
                    with:
                      tests: part.told
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The uses and the block ended under a release from 0.6.21 to 0.7.2: each output holds the units that release's record kept, as it
        // made it.
        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "part", "told", new JsonArray("Parser.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "wrap.inside", "told", new JsonArray("Parser.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "wrap", "told", new JsonArray("Parser.*")));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner().On("last", Ran).On("gathered", Ran).On("inner", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // Each gate runs every leg whole, the entry of a release from 0.6.21 to 0.7.2 saying why; nothing given by name or as a filter.
        Assert.Equal(["gathered", "last", "next.inner"], runs.Keys.Order(StringComparer.Ordinal));

        foreach (var (_, gate) in runs)
        {
            Assert.Equal(
                "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
                gate.Together!.Of("native").WholeBecause);
            Assert.Empty(gate.Names);
            Assert.Null(gate.Step.Filter);
        }
    }

    /// <summary>
    /// The run's record of affected tests keeps every why it said which tests an entry selects is not known across a resume:
    /// a use's output read from run.affectedTests that says the step that kept an entry ran every test of its legs, the
    /// entry taken out since by a step its when skipped, is read so by a gate whose filter reads it after the resume - every
    /// leg whole, saying why - never refused as a why the record never said. Red where the resume takes up only what the
    /// record's entries say now, or the record keeps no why it said: the gate fails 12.
    /// </summary>
    [Fact]
    public async Task AKeptValueSayingAnEntryRanEveryTest_IsReadSoAfterAResume_ThoughTheEntryIsTakenOutSince()
    {
        const string WhySaid = "the step that kept 'k' ran every test of its legs - its filterWhen read false - so which of them it needs is not known";
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: verify
                    type: test
                    filter: [A.1]
                    filterWhen: 'false'
                    affected: 'k'
                  - name: part
                    dependsOn: [verify]
                    use: ./part/part.yml
                  - name: drop
                    type: test
                    dependsOn: [part]
                    filter: [B.1]
                    affected: 'k'
                    when: 'false'
                  - name: hold
                    type: reason
                    dependsOn: [drop]
                    prompt: work.md
                    outputs: work.json
                  - name: final
                    type: test
                    dependsOn: [hold]
                    filter: 'part.told'
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The entry is gone from the record, and what the record said of it stands.
        var left = harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!;

        Assert.Empty(left.Entries);
        Assert.Equal([WhySaid], left.UnknownsSaid);

        FlowStepRun? final = null;
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner().On("final", run =>
            {
                final = run;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal($"its filter read that {WhySaid}", final!.Together!.Of("native").WholeBecause);
        Assert.Empty(final.Names);
    }

    /// <summary>
    /// A value a run a release from 0.6.21 to 0.7.2 began made from run.affectedTests holds texts no entry of the record
    /// holds as units of no known giver - that release replaced the entry whole on a later visit of its key, and both
    /// releases remove one where its step is skipped - so the resume reads each as what may be a unit that release kept,
    /// saying so in words true whether it is one or a name this release made, never as an
    /// agent's name looked up in a listing, which would run fewer than that release ran: a gate whose filter reads a list of
    /// such units alone, and one whose list holds them beside a unit an entry holds, each run every leg whole, saying why.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseValueHoldsUnitsNoEntryHoldsAnyLonger_ResumesEachGateReadingItRunningEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                  - name: wrap
                    gather: [told]
                    steps:
                      - name: inside
                        use: ./part/part.yml
                  - name: hold
                    type: reason
                    dependsOn: [part, wrap]
                    prompt: work.md
                    outputs: work.json
                  - name: last
                    type: test
                    dependsOn: [hold]
                    filter: 'part.told'
                    noTests: 'no work item kept a test'
                  - name: gathered
                    type: test
                    dependsOn: [hold]
                    filter: 'wrap.told'
                    noTests: 'no work item kept a test'
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The uses and the block ended under a release from 0.6.21 to 0.7.2, whose record then held 'a''s Parser.* and Cart.*; a later visit
        // of 'a' kept Lexer.* in their place, which is all its record holds now.
        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Lexer.*"
                  ],
                  "by": "items[0].verify#2",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "part", "told", new JsonArray("Parser.*", "Cart.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "wrap.inside", "told", new JsonArray("Parser.*", "Lexer.*", "Cart.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "wrap", "told", new JsonArray("Parser.*", "Lexer.*", "Cart.*")));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner().On("last", Ran).On("gathered", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // Each gate runs every leg whole, the entry of a release from 0.6.21 to 0.7.2 saying why, and after it that the value
        // may hold units of that release no entry holds as such; nothing given by name or as a filter.
        Assert.Equal(["gathered", "last"], runs.Keys.Order(StringComparer.Ordinal));

        foreach (var (_, gate) in runs)
        {
            Assert.Equal(
                "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known; "
                    + "its filter read that a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known",
                gate.Together!.Of("native").WholeBecause);
            Assert.Empty(gate.Names);
            Assert.Null(gate.Step.Filter);
        }
    }

    /// <summary>
    /// A value a run a release from 0.6.21 to 0.7.2 began kept that holds a list it made from run.affectedTests a member down - an input a use
    /// it opened was filled with a use's output read whole, or a block's, and an output a use it ended declares from a use
    /// inside it read whole - is read back at the depth the list sits, as this release reads the record: each gate whose
    /// filter reads the list inside it (input.tests.told, input.wrapped.told, outer.got.told) runs every leg whole, saying
    /// why - never given those units as an agent's names, which would run fewer than that release ran.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganWhoseValuesHoldAListFromTheAffectedTestsAMemberDown_ResumesEachGateReadingItRunningEveryLegWholeSayingWhy()
    {
        using var temp = new TempDirectory();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
            ["flow/outer/outer.yml"] = """
                name: outer
                outputs:
                  - name: got
                    from: inner
                steps:
                  - name: inner
                    use: ../part/part.yml
                """,
            ["flow/next/next.yml"] = """
                name: next
                inputs:
                  - name: tests
                    kind: value
                  - name: wrapped
                    kind: value
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: held
                    type: test
                    dependsOn: [hold]
                    filter: 'input.tests.told'
                    noTests: 'no work item kept a test'
                  - name: boxed
                    type: test
                    dependsOn: [hold]
                    filter: 'input.wrapped.told'
                    noTests: 'no work item kept a test'
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                  - name: wrap
                    gather: [told]
                    steps:
                      - name: inside
                        use: ./part/part.yml
                  - name: outer
                    use: ./outer/outer.yml
                  - name: next
                    use: ./next/next.yml
                    dependsOn: [part, wrap, outer]
                    with:
                      tests: part
                      wrapped: wrap
                  - name: last
                    type: test
                    dependsOn: [next]
                    filter: 'outer.got.told'
                    noTests: 'no work item kept a test'
                """),
            path => files.GetValueOrDefault(path));
        var runner = new Runner().Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("next.hold");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The uses and the block ended, and next opened, under a release from 0.6.21 to 0.7.2: each list it made from the record is the units
        // that release's record kept, the value itself or a member of what holds it, as it made it.
        EarlierRelease.AffectedTestsOf072(layout, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "Parser.*"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "part", "told", new JsonArray("Parser.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "wrap.inside", "told", new JsonArray("Parser.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "wrap", "told", new JsonArray("Parser.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "outer.inner", "told", new JsonArray("Parser.*")));
        Assert.Equal(2, EarlierRelease.OutputOf072(layout, "outer", "got", new JsonObject { ["told"] = new JsonArray("Parser.*") }));
        Assert.Equal(2, EarlierRelease.InputOf072(layout, "next", "tests", new JsonObject { ["told"] = new JsonArray("Parser.*") }));
        Assert.Equal(2, EarlierRelease.InputOf072(layout, "next", "wrapped", new JsonObject { ["told"] = new JsonArray("Parser.*") }));

        var runs = new Dictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var (_, _, again) = Records("r1", temp.Path, definition);

        FlowStepResult Ran(FlowStepRun run)
        {
            lock (runs)
            {
                runs.Add(run.Spelling, run);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        using (again)
        {
            var resumed = new Runner().On("held", Ran).On("boxed", Ran).On("last", Ran);
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // Each gate runs every leg whole, the entry of a release from 0.6.21 to 0.7.2 saying why; nothing given by name or as a filter.
        Assert.Equal(["last", "next.boxed", "next.held"], runs.Keys.Order(StringComparer.Ordinal));

        foreach (var (_, gate) in runs)
        {
            Assert.Equal(
                "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
                gate.Together!.Of("native").WholeBecause);
            Assert.Empty(gate.Names);
            Assert.Null(gate.Step.Filter);
        }
    }

    /// <summary>
    /// What a use's with fills an input with is read at the place each expression yields what run.affectedTests holds: a
    /// union of lists made from it a list of its units, whichever list each came from, and a read indexing into such a list
    /// one of its units alone. So the inputs a use a release from 0.6.21 to 0.7.2 opened was filled with are read back at those places as
    /// this release reads the record: each unit of that list, and the unit alone, its entry's object, or, where no entry
    /// holds it as a unit of no known giver, the one saying it may be one - each entry once in a list, and those no entry
    /// holds once - never an
    /// agent's names; what holds none of it is kept as it is.
    /// </summary>
    [Fact]
    public void AnInputFilledFromAUnionOrAnIndexOfTheAffectedTests_IsReadBackAtThePlaceEachYields_AsThisReleaseReadsTheRecord()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
            ["flow/next/next.yml"] = """
                name: next
                inputs:
                  - name: tests
                    kind: value
                  - name: first
                    kind: value
                  - name: plain
                    kind: value
                steps:
                  - name: hold
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
        };
        var definition = Resolved(
            Parse("""
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                  - name: wrap
                    gather: [told]
                    steps:
                      - name: inside
                        use: ./part/part.yml
                  - name: next
                    use: ./next/next.yml
                    dependsOn: [part, wrap]
                    with:
                      tests: union(part.told, wrap.told)
                      first: part.told[0]
                      plain: empty(part.told)
                """),
            path => files.GetValueOrDefault(path));

        // The union a list each item of which may be a unit; the index a unit itself; a condition over it none.
        var kept = WorkflowValidator.AffectedKept(definition, definition.PlaceOf("next"));
        var inputs = kept.Inputs!;

        Assert.Null(kept.Outputs);
        Assert.Null(inputs.Member("plain"));
        Assert.Equal((true, false), (inputs.Member("first")!.Unit, inputs.Member("first")!.Items is not null));
        Assert.Equal((false, true, false), (inputs.Member("tests")!.Unit, inputs.Member("tests")!.Items!.Unit, inputs.Member("tests")!.Items!.Items is not null));

        // Read back over a record whose entry 'a' holds Parser.* alone: a later visit of 'a' replaced Cart.* and Lexer.*.
        var entry = new FlowAffectedTests("a", [], "items[0].verify#2", default) { Unsourced = ["Parser.*"] };
        var record = new FlowAffected072([entry], beganSchema1: true);
        JsonObject Held() => new() { [FlowAffectedTestsFile.UnknownMember] = FlowAffectedTestsFile.UnknownOf(entry) };
        JsonObject Gone() => new() { [FlowAffectedTestsFile.UnknownMember] = FlowAffectedTestsFile.UnknownOfGone };

        Assert.Equal(
            new JsonObject { ["tests"] = new JsonArray(Gone(), Held()), ["first"] = Held(), ["plain"] = "Parser.*" }.ToJsonString(),
            record.Read(new JsonObject { ["tests"] = new JsonArray("Cart.*", "Parser.*", "Lexer.*"), ["first"] = "Parser.*", ["plain"] = "Parser.*" }, inputs)!.ToJsonString());
        Assert.Equal(
            new JsonObject { ["first"] = Gone() }.ToJsonString(),
            record.Read(new JsonObject { ["first"] = "Cart.*" }, inputs)!.ToJsonString());

        // Only an object of the not-known shape - one member, a text - says this release made a list: one that holds the
        // member beside another is read as any other item, and the units beside it are read as that release kept them.
        Assert.Equal(
            new JsonObject { ["tests"] = new JsonArray(Held(), new JsonObject { [FlowAffectedTestsFile.UnknownMember] = "made up", ["more"] = 1 }) }.ToJsonString(),
            record.Read(new JsonObject { ["tests"] = new JsonArray("Parser.*", new JsonObject { [FlowAffectedTestsFile.UnknownMember] = "made up", ["more"] = 1 }) }, inputs)!.ToJsonString());
        Assert.Equal(
            new JsonObject { ["tests"] = new JsonArray(Held(), "Parser.*") }.ToJsonString(),
            record.Read(new JsonObject { ["tests"] = new JsonArray(Held(), "Parser.*") }, inputs)!.ToJsonString());

        // A run a release from 0.6.21 to 0.7.2 began is read so for its whole life, though no entry holds a unit of no known giver any longer;
        // a run this release began, its values untouched.
        Assert.Equal(
            new JsonObject { ["first"] = Gone() }.ToJsonString(),
            new FlowAffected072([], beganSchema1: true).Read(new JsonObject { ["first"] = "Cart.*" }, inputs)!.ToJsonString());
        Assert.Equal(
            new JsonObject { ["first"] = "Cart.*" }.ToJsonString(),
            new FlowAffected072([], beganSchema1: false).Read(new JsonObject { ["first"] = "Cart.*" }, inputs)!.ToJsonString());
    }

    /// <summary>
    /// Where a run a release from 0.6.21 to 0.7.2 began resumes, its record of affected tests is read once for the resume - never again for
    /// each record the resume places, nor for each value that release made from run.affectedTests: so a run of many uses,
    /// each ended with an output read from it, over a record of as many entries of no known giver is taken up in work that
    /// grows as the run does, never as its uses times the record's entries. Counted by the steps the resume takes, at three
    /// sizes of the run, never by a clock.
    /// </summary>
    [Fact]
    public async Task ARunRelease072BeganOfManyUsesOverManyEntries_IsTakenUpReadingItsRecordOfAffectedTestsOnce_LinearInTheRun()
    {
        const int Size = 3;
        var counted = new Dictionary<int, long>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """,
        };

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();

            // As many uses as entries, each named by one digit, so each size differs from the one before by its count alone.
            var ats = Enumerable.Range(1, size).Select(at => at.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            var definition = Resolved(
                Parse("name: flow\nsteps:\n"
                    + string.Concat(ats.Select(at => $"  - name: p{at}\n    use: ./part/part.yml\n"))
                    + $"  - name: hold\n    type: reason\n    dependsOn: [{string.Join(", ", ats.Select(at => "p" + at))}]\n    prompt: work.md\n    outputs: work.json\n"),
                path => files.GetValueOrDefault(path));
            var runner = new Runner().Hold("hold");
            var (harness, layout, records) = Records("r1", temp.Path, definition);

            using (records)
            {
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
                var session = coordinator.RunAsync(Token);
                await runner.StartedAsync("hold");
                coordinator.RequestPause("command");

                Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            }

            // The uses ended under a release from 0.6.21 to 0.7.2, over a record of an entry of no known giver for each: each output holds
            // its entry's unit, as that release made it.
            EarlierRelease.AffectedTestsOf072(layout, new JsonObject
            {
                ["schema"] = 1,
                ["run"] = "r1",
                ["updatedAt"] = "2026-12-01 10:00:00",
                ["entries"] = new JsonArray(ats.Select(at => (JsonNode?)new JsonObject
                {
                    ["key"] = "k" + at,
                    ["units"] = new JsonArray("U" + at + ".*"),
                    ["by"] = "items[0].verify",
                    ["at"] = "2026-12-01 10:00:00",
                }).ToArray()),
            }.ToJsonString());

            foreach (var at in ats)
            {
                Assert.Equal(2, EarlierRelease.OutputOf072(layout, "p" + at, "told", new JsonArray("U" + at + ".*")));
            }

            var resume = TakeUp(harness, layout, definition);
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                // The engine that takes the run up places every record, reading what each use kept from run.affectedTests.
                counted[size] = DssHarness.Core.Work.Counted(() => _ = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: resume, records: again));
            }
        }

        _ = LinearWork.Grows(size => counted[size], Size, "the resume's reading of what a run a release from 0.6.21 to 0.7.2 began kept from run.affectedTests");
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
            await runner.StartedAsync("think");
            coordinator.RequestPause("command");
            _ = await coordinator.Ends(session);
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
            await runner.StartedAsync("think");

            // The crash, between the handoff's file and the record that would name it.
        }

        File.WriteAllText(layout.HandoffFile("a1", "think"), text + "\n");

        var taken = TakeUp(harness, layout, definition);
        var step = Assert.Single(taken.Said().File.Steps);

        Assert.Equal(new FlowHandoffRecord(by, why), step.Handoff);
        Assert.Equal(text, taken.Said().Handoffs["think"]);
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
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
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
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
            await first.StartedAsync("think");
            await first.StartedAsync("side");
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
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

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        var next = new Runner().On("two", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["agent"] = "a2" }));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "go", out var problem), problem);

            var end = await coordinator.EndsAsync(Token);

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
            await runner.StartedAsync("work");

            // The crash, with the agent named and no model resolved for it.
        }

        var cut = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "work");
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

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(new FlowMadeAgent("a1", "model-one"), asked);
    }

    /// <summary>The advisor as a fake: every asking kept, each held on a hand no test opens until its token ends it.</summary>
    /// <param name="starts">The starts of the run's runner, which count each asking held (<see cref="StepStarts.Gate"/>).</param>
    private sealed class HeldAdvisor(StepStarts starts) : IFlowAdvisorRunner
    {
        private readonly StepStarts.Gate _never = new(starts);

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
            _ = await _never.Hand(cancellationToken);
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
        var asking = new Runner().On("asker", _ => FlowStepResult.AtLimit("turns", "12 turns"));
        var first = new HeldAdvisor(asking.Starts);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, asking, new RunnerFacts(), records: records, advisor: first);
            _ = coordinator.RunAsync(Token);
            await first.Begun.Task.WaitAsync(Bound, Token);

            // The crash, while the advisor runs: the question is written marked sought.
        }

        if (state is not null)
        {
            // The question as a pause or a stop, or an earlier build, left it.
            var left = harness.OrchestrationStore.ReadFlowQuestions(layout)!;
            harness.OrchestrationStore.WriteFlowQuestions(layout, left with { Questions = [left.Questions[0] with { Recommendation = new FlowRecommendation(state, Why: why) }] });
        }

        var read = harness.OrchestrationStore.ReadSpeltQuestions(layout)!;

        Assert.Null(read.Problem());
        Assert.Equal(state ?? "sought", read.Open.Single().Recommendation!.State);
        Assert.Equal(why ?? read.Open.Single().Recommendation!.Why, read.Open.Single().Recommendation!.Why);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var answering = new AnsweringAdvisor("more");

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, advisor: answering);

            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        Assert.Equal("turnLimit", answering.Asked.Single().Kind);
        Assert.Equal(
            ("given", "more", "the work is nearly done"),
            (harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation!.State,
                harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation!.Answer,
                harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation!.Why));

        var (_, _, last) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        var resumed = new HeldAdvisor(runner.Starts);

        using (last)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: last, advisor: resumed);

            var raised = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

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
    /// <param name="held">The starts of the run's runner, which count each asking held, where it answers only once its asking is ended; null where it answers at once.</param>
    /// <param name="then">What it does once ended, before it answers; nothing where null.</param>
    /// <param name="at">The number of its advice among the step's, which the real one keeps each asking of its own under.</param>
    private sealed class SpendingAdvisor(string? answer, StepStarts? held, Func<Task>? then = null, int at = 1) : IFlowAdvisorRunner
    {
        private readonly StepStarts.Gate? _never = held is null ? null : new(held);

        /// <summary>What the step's first asking spends, as the asking step's measure holds it: with the mark that it is charged.</summary>
        public static FlowStepAdvice Spent { get; } = new("model-a", 1500, 0.02, Charged: [new FlowAdvicesCharged(1, 1, "a1")]);

        /// <summary>The recommendation every asking that has one gives, as its question holds it.</summary>
        public static FlowRecommendation Given(string answer, int at = 1) => new("given", answer, null, "the work is nearly done", "advisor", "advisor", "model-a", $"steps/think/advice/{at}");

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

            if (_never is not null)
            {
                try
                {
                    _ = await _never.Hand(cancellationToken);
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
                Directory: $"steps/think/advice/{at}",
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
        var runner = AtItsTurnsFirst();
        var first = new SpendingAdvisor(recommended, runner.Starts);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records, advisor: first);
            var session = coordinator.RunAsync(ending.Token);

            await first.Begun.Task.WaitAsync(Bound, Token);
            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var (events, torn) = SpeltRun.ReadEvents(layout);

        Assert.Equal((nameof(FlowRunStatus.Paused), 0.02, 1500L), (flow.Status, flow.Spent.Usd, flow.Spent.Tokens));
        Assert.Equal(SpendingAdvisor.Spent, flow.Steps.Single().Measure!.Advice);
        Assert.Equal(
            recommended is null
                ? new FlowRecommendation("deferred", Why: "the session was ended while the advisor ran: the recommendation is sought when the run is resumed with this question still open")
                : SpendingAdvisor.Given(recommended),
            harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation);
        Assert.Null(torn);
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Paused), "cancelled; waiting on q1"), (events[^1].Kind, events[^1].To, events[^1].Detail));

        // The step's own record holds the spend, for the resume takes it over flow.json's wherever there is one.
        Assert.Equal(SpendingAdvisor.Spent, TakeUp(harness, layout, definition).File.Steps.Single().Measure!.Advice);

        var resumed = new SpendingAdvisor("more", held: null, at: 2);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, advisor: resumed);

            if (recommended is null)
            {
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            }
            else
            {
                var refused = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

                Assert.Equal(
                    (HarnessExit.Refused, "nothing of this run can run until the question of step 'think' is answered; answer-orchestrator answers it"),
                    (refused.ExitCode, refused.Message));
            }
        }

        // A refused resume starts nothing, so nothing is asked of its advisor; one where none was obtained asks once, and
        // what the run spent is the two advices' together, each counted once and marked so with its spend.
        Assert.Equal(recommended is null ? 1 : 0, resumed.Asked.Count);
        Assert.Equal(
            recommended is null ? (0.04, 3000L) : (0.02, 1500L),
            (Math.Round(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Usd, 6), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Tokens));
        Assert.Equal([new FlowAdvicesCharged(1, recommended is null ? 2 : 1, "a1")], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!.Advice!.Charged);
        Assert.Equal(SpendingAdvisor.Given(recommended ?? "more", recommended is null ? 2 : 1), harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation);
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
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), records: records, advisor: new SpendingAdvisor("fail", held: null));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var taken = TakeUp(harness, layout, definition);

        Assert.Equal(SpendingAdvisor.Spent, taken.Said().File.Steps.Single().Measure!.Advice);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), resume: taken, records: again);

            Assert.True(coordinator.TryAnswer("q1", "fail", null, out var refused), refused);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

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
        var runner = new Runner();
        _ = runner.OnAsync("think", async (run, token) =>
        {
            if (run.Attempt > 1)
            {
                return FlowStepResult.Ended(passed: true, 0);
            }

            run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
            working.TrySetResult();

            // The handoff turn, which spends as any turn does and ends the attempt.
            _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, token);
            run.Events.Used(new FlowTurnSpend(new AgentUsage(50, 0, 0, 0, 0, 0), 0.0625));
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true };
        }).HandsOff("think", "the work so far");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);

            await working.Task.WaitAsync(Bound, Token);
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var cut = Assert.Single(TakeUp(harness, layout, definition).File.Steps.Single().Measure!.Attempts!);

        Assert.Equal((new AgentUsage(150, 0, 0, 0, 0, 0), 0.1875, 2), (cut.Tokens, cut.Usd, cut.Reports));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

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
        var runner = AtItsTurnsFirst();
        var writing = new StepStarts.Gate<FlowStepRun>(runner.Starts);
        var written = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("write", async (run, _) =>
        {
            writing.TrySetResult(run);
            await written.Hand();
            return FlowStepResult.Ended(passed: true, 0);
        });
        FlowCoordinator? coordinator = null;

        // Once ended, the advice has the other step spend a turn and answer, and waits for its answer to reach the engine
        // before it answers too: both come while the ending session waits for the advice.
        var advisor = new SpendingAdvisor("more", runner.Starts, then: async () =>
        {
            (await writing.Hand()).Events.Used(new FlowTurnSpend(new AgentUsage(400, 0, 0, 0, 0, 0), 0.5));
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
            await runner.StartedAsync("write");
            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));

            var cancelled = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
            var (events, _) = SpeltRun.ReadEvents(layout);

            Assert.Equal(
                (nameof(FlowRunStatus.Running), nameof(FlowInstanceState.Running), 0.52, 1900L),
                (cancelled.Status, cancelled.Steps.Single(step => step.Instance == "write").State, Math.Round(cancelled.Spent.Usd, 6), cancelled.Spent.Tokens));
            Assert.Null(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);
            Assert.Equal(
                ("sessionEnded", nameof(FlowRunStatus.Running), "cancelled; 1 step still running: write, and waiting on q1"),
                (events[^1].Kind, events[^1].To, events[^1].Detail));

            var end = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Paused, FlowInstanceState.Done), (end.Status, coordinator.Instances["write"].State));
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

        Assert.Single(advisor.Asked);
        Assert.Equal((nameof(FlowInstanceState.Done), 0.52, 1900L), (flow.Steps.Single(step => step.Instance == "write").State, Math.Round(flow.Spent.Usd, 6), flow.Spent.Tokens));
    }

    /// <summary>
    /// An advisor that answers only once its asking is ended - at that moment, on the thread that ends it, with no
    /// recommendation and what every asking spends - so whatever reads the asking next finds it answered. Every asking
    /// kept, and told once one has begun.
    /// </summary>
    /// <param name="starts">The starts of the run's runner, which read each asking held.</param>
    private sealed class AnswersOnceEnded(StepStarts starts) : IFlowAdvisorRunner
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

            var answered = new StepStarts.Gate<FlowAdvice>(starts, inline: true);
            _ = cancellationToken.Register(
                () => answered.TrySetResult(new FlowAdvice(null, null, null, Model: SpendingAdvisor.Spent.Model, NotObtained: "the asking was ended before the advisor answered", Usd: SpendingAdvisor.Spent.Usd, Tokens: SpendingAdvisor.Spent.Tokens)),
                useSynchronizationContext: false);
            Begun.TrySetResult();
            return answered.Hand();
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
        var runner = AtItsTurnsFirst();
        var handedOff = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("write", async (run, _) =>
        {
            if (run.Attempt > 1)
            {
                return FlowStepResult.Ended(passed: true, 0);
            }

            writing.TrySetResult();

            // Its handoff turn, answered only once the test lets it: the session waits on it as the token ends it.
            await runner.Starts.AskedAsync(run.Telling!.Handoff, Token);
            handingOff.TrySetResult();
            await handedOff.Hand(Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true };
        }).HandsOff("write", "the work so far");
        var advisor = new AnswersOnceEnded(runner.Starts);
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

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var write = flow.Steps.Single(step => step.Instance == "write");
        var (events, torn) = SpeltRun.ReadEvents(layout);

        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the session was ended while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation);
        Assert.Equal((0.02, 1500L), (flow.Spent.Usd, flow.Spent.Tokens));
        Assert.Equal((nameof(FlowInstanceState.Stopped), "agent"), (write.State, write.Handoff?.By));
        Assert.Null(torn);

        // The pause began and handed write off; the token came before it completed, and the session's end took the advice.
        // What the attempt it handed off had made is kept in write's own record as its runner answers, which changes nothing
        // of the step: such a write is no event of its own here, and one that started a step or ended it would be.
        Assert.Equal(
            [("handoff", "write"), ("advised", "think"), ("sessionEnded", null)],
            events.SkipWhile(each => each.Kind != "pauseBegan").Skip(1).Where(each => each.Kind != "step" || each.From != each.To).Select(each => (each.Kind, each.Instance)));
        Assert.Equal((nameof(FlowRunStatus.Paused), "cancelled; waiting on q1"), (events[^1].To, events[^1].Detail));

        var resumed = new SpendingAdvisor("more", held: null);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, advisor: resumed);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Single(resumed.Asked);
        Assert.Equal(SpendingAdvisor.Given("more"), harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation);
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

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await coordinator.EndsAsync(ending.Token)).WaitAsync(Bound, Token);

            var (events, _) = SpeltRun.ReadEvents(layout);

            Assert.Equal(["first"], runner.Started);
            Assert.DoesNotContain("after", coordinator.Instances.Keys);
            Assert.Equal(
                ("sessionEnded", nameof(FlowRunStatus.Running), "cancelled; 1 step still running: first"),
                (events[^1].Kind, events[^1].To, events[^1].Detail));
            Assert.Null(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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
        var runner = AtItsTurnsFirst();
        var gate = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("gate", async (_, _) =>
            {
                await gate.Hand(Token);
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
        var advisor = new AnswersOnceEnded(runner.Starts);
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

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

        Assert.Equal(
            new FlowRecommendation("deferred", Why: $"{(byItsToken ? "the session was ended" : "the run was stopped")} while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Open.Single().Recommendation);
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
        var runner = AtItsTurnsFirst();
        var advisor = new SpendingAdvisor("more", runner.Starts);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records, advisor: advisor);
            var session = coordinator.RunAsync(ending.Token);

            await advisor.Begun.Task.WaitAsync(Bound, Token);
            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var status = harness.OrchestrationStore.ReadWorkflowStatus(layout)!;
        var (events, torn) = SpeltRun.ReadEvents(layout);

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

        // Deaf to every stop, and held until the test is over: the first attempt's runner, which the stop's drain gives up
        // on, and the resume's, which the second session waits for.
        var runner = new Runner();
        var released = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("build", async (_, _) =>
        {
            await released.Hand();
            return FlowStepResult.Ended(passed: true, 0);
        });
        var clock = new TimerClock();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(runner.Starts, records);

        try
        {
            using (records)
            {
                using var first = CancellationTokenSource.CreateLinkedTokenSource(Token);
                using var second = CancellationTokenSource.CreateLinkedTokenSource(Token);
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
                var stopping = coordinator.RunAsync(first.Token);

                await runner.StartedAsync("build", 1);
                coordinator.RequestStop();

                // The stop applied and its drain's bound armed, then passed: the first session ends in order, stopped, with
                // the wait for an arrival it waited on still armed.
                await watched.SeenAsync(snapshot => snapshot.Status is FlowRunStatus.Stopped);
                await clock.WaitingAsync().WaitAsync(Bound, Token);
                clock.Advance(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
                Assert.Equal(FlowRunStatus.Stopped, (await stopping.WaitAsync(Bound, Token)).Status);

                var resumed = coordinator.RunAsync(second.Token);
                await runner.StartedAsync("build", 2);

                if (firstCancelled)
                {
                    await first.CancelAsync();
                }

                await second.CancelAsync();
                var ended = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resumed.WaitAsync(Bound, Token));

                // The second session's own token ended it, as its catch takes one: never the first's, which ends a defect.
                Assert.Equal(second.Token, ended.CancellationToken);
            }

            var (events, torn) = SpeltRun.ReadEvents(layout);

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

        // Deaf to its stop: a runner a stop's drain waits on, as a pause leaves one to finish.
        var runner = new Runner();
        var released = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("build", async (_, _) =>
        {
            await released.Hand();
            return FlowStepResult.Ended(passed: true, 0);
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(runner.Starts, records);
        var standing = stopped ? FlowRunStatus.Stopped : FlowRunStatus.Paused;

        using (records)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

            // A clock that passes no bound of its own: the stop's drain never gives up on the runner while the test runs.
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: watched);
            var session = coordinator.RunAsync(ending.Token);

            await runner.StartedAsync("build");

            if (stopped)
            {
                coordinator.RequestStop();
                await watched.SeenAsync(snapshot => snapshot.Status is FlowRunStatus.Stopped);
            }
            else
            {
                coordinator.RequestPause("command");
                await watched.SeenAsync(snapshot => snapshot.Pause?.CompletedAt is not null);
            }

            await ending.CancelAsync();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        released.SetResult();
        var status = harness.OrchestrationStore.ReadWorkflowStatus(layout)!;
        var (events, _) = SpeltRun.ReadEvents(layout);

        Assert.Equal((standing.ToString(), (DateTimeOffset?)null), (status.Status, status.FinishedAt));
        Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().State);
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
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
            var session = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, session.Status);
        }

        var taken2 = TakeUp(harness2, layout2, besideOnly);
        var flowBefore = File.ReadAllText(layout2.FlowFile);
        var statusBefore = File.ReadAllText(layout2.WorkflowStatusFile);
        var planBefore = File.ReadAllText(layout2.WorkflowPlanFile);
        var eventsBefore = File.ReadAllLines(layout2.EventsFile);
        var (_, _, again2) = Records("r2", other.Path, besideOnly);

        using (again2)
        {
            var coordinator = TestAdvice.Coordinator(besideOnly, new Runner(), new RunnerFacts(), resume: taken2, records: again2);

            var raised = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(TestContext.Current.CancellationToken));

            Assert.Equal(HarnessExit.Refused, raised.ExitCode);
            Assert.Equal("nothing of this run can run until the question of step 'asker' is answered; answer-orchestrator answers it", raised.Message);
        }

        // The refusal came before anything of the session was written: no event of it, the run's state, status and plan as
        // the last session left them.
        Assert.Equal(eventsBefore, File.ReadAllLines(layout2.EventsFile));
        Assert.Equal(flowBefore, File.ReadAllText(layout2.FlowFile));
        Assert.Equal((statusBefore, planBefore), (File.ReadAllText(layout2.WorkflowStatusFile), File.ReadAllText(layout2.WorkflowPlanFile)));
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
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate");
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1);
            coordinator.RequestPause("command");
            runner.Fail("gate", "a leg failed");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var gateBefore = File.ReadAllText(layout.StepRecordFile("gate"));
        var eventsBefore = File.ReadAllLines(layout.EventsFile);
        var (_, _, again) = Records("r1", temp.Path, definition);

        Assert.Equal("owed", harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("gate"))!.Failure);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            var raised = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var offered = coordinator.OfferAnswerAsync("q1", "go");
            var end = await coordinator.EndsAsync(Token);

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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var (_, _, refusedResume) = Records("r1", temp.Path, definition);

        using (refusedResume)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: refusedResume);
            var offered = coordinator.OfferAnswerAsync("q9", "go", inbox: "e-refused");

            var raised = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

            Assert.Equal(HarnessExit.Refused, raised.ExitCode);
            Assert.Equal(TaskStatus.Canceled, offered.Status);
        }

        Assert.Null(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Refused);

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

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(FlowHandedOver.Refused, (await refusedOffer.WaitAsync(Bound, Token)).How);
            Assert.Equal(FlowHandedOver.Taken, (await taken.WaitAsync(Bound, Token)).How);
        }

        var written = harness.OrchestrationStore.ReadSpeltQuestions(layout)!;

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

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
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

            var failed = await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token));

            Assert.Equal("the disk is full", failed.Message);
            Assert.Equal((TaskStatus.Canceled, TaskStatus.Canceled), (refused.Status, taken.Status));
        }

        // The session never went on: what its start held and had not made is dropped, and no record of its end is written
        // over that, as a crash there leaves it.
        _ = Assert.Single(SpeltRun.ReadEvents(layout).Events, change => change.Kind == FlowEvent.KindOf(FlowChangeKind.SessionEnded));
    }

    /// <summary>
    /// An answer left unread as a session ends - here one that ends by a write that failed - is handed back cancelled,
    /// never refused and never left waiting: it stays where it was handed over, for whoever takes it next. The write that
    /// failed is the one that says a step runs, made before its runner is asked: the step stands as before its start, and
    /// the session's last record says no step running, an end time, and the run waiting on its question - never that a step
    /// runs no runner was asked for. Red where such a step is left running (FlowCoordinator.Start).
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
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        FlowCoordinator coordinator = null!;
        Task<FlowWeighed>? offered = null;
        var runner = new Runner();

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
            coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: failing);

            var failed = await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token));

            Assert.Equal("the disk is full", failed.Message);
        }

        Assert.NotNull(offered);
        Assert.True(offered.IsCanceled);
        Assert.Empty(runner.Started);
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Paused), "ended by a failure (the disk is full); waiting on q1"), (last.Kind, last.To, last.Detail));
        Assert.NotNull(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);
        var gate = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "gate");
        Assert.Equal((nameof(FlowInstanceState.NotStarted), 0), (gate.State, gate.Measure?.Attempts?.Count ?? 0));
    }

    /// <summary>
    /// An answer the session's loop weighs whose write meets a full disk is handed back cancelled, never settled as taken
    /// while its write is only owed: the session ends on the disk's failure in its own code (16), its answer written again
    /// before its last record, and the run taken up holds it once and goes on with it - the step it frees run once. Red
    /// where an offer whose writes are not whole is settled all the same (FlowCoordinator.WeighOffer).
    /// </summary>
    [Fact]
    public async Task AnAnswerTheLoopWeighs_WhoseWriteMetAFullDisk_IsHandedBackCancelled_AndTakenOnceByTheRunTakenUp()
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
              - name: after
                type: orient
                dependsOn: [holding]
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new Runner().Hold("gate");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full))
        {
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Question == "q1"));
            var offered = coordinator.OfferAnswerAsync("q1", "go", inbox: "e1");

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => offered.WaitAsync(Bound, Token));
            runner.Complete("gate");
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.Ends(session));

            Assert.True(offered.IsCanceled);
            Assert.Contains(full, KnownCauses.EachKept(raised));
            Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
            Assert.DoesNotContain("after", runner.Started);
        }

        Assert.Equal(("go", "e1"), Answered());

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumed = new Runner();

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        _ = Assert.Single(resumed.Started, started => started == "after");
        Assert.Equal(("go", "e1"), Answered());

        (string, string?) Answered()
        {
            var answer = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Of("q1")!.Answers);
            return (answer.Answer, answer.By?.Inbox);
        }
    }

    /// <summary>
    /// A run whose last step a pause's configured answer ended, while the run's questions refuse every write of it, is never
    /// said done: its state, its status and its plan say it paused, the step paused on its question as the log and its own
    /// record say it, waiting on the question the disk holds open, and so do the session's last event and
    /// the engine's own status once the session has ended - and the resume carries the answer out and finishes the run, said
    /// done with its end and waiting on nothing. Red where the status leaves out the question the engine holds answered
    /// (FlowRunRecords.AsTheDiskSays).
    /// </summary>
    [Fact]
    public async Task ARunWhoseLastAnswerTheDiskRefuses_IsSaidPaused_NeverDone_UntilTheResumeFinishesIt()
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
                dependsOn: [first]
                answers:
                  pause: approve
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, int.MaxValue))
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records);
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Contains(full, KnownCauses.EachKept(raised));
            Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        }

        Assert.Equal("Paused, Paused, ended | first Done, approval Paused | 2: 1 paused, 1 done | first Done, approval Paused | 1 open question", OnTheDisk(harness, layout));
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Paused)), (last.Kind, last.To));
        Assert.Equal("open", Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).State);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(FlowRunStatus.Done, coordinator.Status);
        }

        Assert.Equal("Done, Done, ended | first Done, approval Done | 2: 2 done | first Done, approval Done | nothing", OnTheDisk(harness, layout));
        Assert.Equal("approve", Assert.Single(Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).Answers).Answer);
    }

    /// <summary>
    /// What the run's status and its plan count is what its log of steps says after every write that leaves a step behind for
    /// an answer the disk refused, whichever steps end after it as the session leaves: each that ended counted done, the step
    /// whose record waits counted paused, and one that runs still counted running, the run said running then. Red where the
    /// counts are taken whole of the write before, and where only a run about to be said done has them put right.
    /// </summary>
    /// <param name="both">Whether both steps beside the pause end as the session leaves, or one alone.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepThatEndsAfterAnAnswerTheDiskRefused_IsCountedAsItEnded_TheStepAnsweredAsTheLogSaysIt(bool both)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: orient
              - name: work
                type: orient
              - name: beside
                type: orient
              - name: approval
                type: pause
                question: may it go ahead?
                options: [approve, revise]
                dependsOn: [first]
                answers:
                  pause: approve
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new Runner();
        var work = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner.OnAsync("work", (_, _) => work.Hand()).OnAsync("beside", (_, _) => beside.Hand());

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, int.MaxValue))
        {
            // Each answer is on its way to the loop as the questions' write fails, so the session takes it as it leaves.
            var refused = new AsTheQuestionsFail(records, () =>
            {
                _ = work.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

                if (both)
                {
                    _ = beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }
            });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: refused);
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Contains(full, KnownCauses.EachKept(raised));
            Assert.Equal(both ? FlowRunStatus.Paused : FlowRunStatus.Running, coordinator.Status);
        }

        _ = beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        Assert.Equal(
            both
                ? "Paused, Paused, ended | first Done, work Done, beside Done, approval Paused | 4: 1 paused, 3 done | first Done, work Done, beside Done, approval Paused | 1 open question"
                : "Running, Running | first Done, work Done, beside Running, approval Paused | 4: 1 running, 1 paused, 2 done | first Done, work Done, beside Running, approval Paused | 1 open question",
            OnTheDisk(harness, layout));
    }

    /// <summary>
    /// A run that stands paused, never about to be said done, counts a step whose answer the disk refused as its log says it
    /// all the same: the step after it never starts, and the run's status and its plan say the one paused and the other not
    /// started. Red where the counts are put right only of a run whose every step has ended.
    /// </summary>
    [Fact]
    public async Task AnAnswerTheDiskRefused_BeforeAStepThatNeverStarts_LeavesTheStepCountedPaused()
    {
        using var temp = new TempDirectory();

        Assert.Equal(
            "Paused, Paused, ended | first Done, approval Paused | 2: 1 paused, 1 done | first Done, approval Paused, after NotStarted | 1 open question",
            await RefusedAsync(temp, Parse("""
                name: flow
                steps:
                  - name: first
                    type: orient
                  - name: approval
                    type: pause
                    question: may it go ahead?
                    options: [approve, revise]
                    dependsOn: [first]
                    answers:
                      pause: approve
                  - name: after
                    type: orient
                    dependsOn: [approval]
                """)));
    }

    /// <summary>
    /// A loop whose bound the configuration answers while the disk refuses the answer is counted paused, as the log says it,
    /// and nothing follows of it in the same round: the block the loop stands in stays open, and the step after it, which its
    /// <c>when</c> would skip, is not drawn. Red where an answer the disk does not hold is carried out
    /// (FlowCoordinator.ApplyAnswer) and the rounds go on over it (FlowCoordinator.DecideWhatFollows).
    /// </summary>
    [Fact]
    public async Task ABoundAnsweredOverADiskThatRefusesIt_IsCountedPaused_AndNothingFollowsOfItInTheSameRound()
    {
        using var temp = new TempDirectory();

        Assert.Equal(
            "Paused, Paused, ended | block Running, block.fix Paused, block.fix#1 Done, block.fix#1.work Done | 4: 1 running, 1 paused, 2 done | block Running, fix Paused, work Done, after NotStarted | 1 open question",
            await RefusedAsync(temp, Parse("""
                name: flow
                answers:
                  loopBound: accept
                steps:
                  - name: block
                    steps:
                      - name: fix
                        repeat:
                          until: 'false'
                          maxIterations: 1
                        steps:
                          - name: work
                            type: orient
                  - name: after
                    type: orient
                    dependsOn: [block]
                    when: 'false'
                """)));
    }

    /// <summary>
    /// The run's own question - its budget's, which no step raised - is held to the same rule: answered beforehand by the
    /// configuration once its every step has ended, the answer refused by the disk, the run is said paused, never done, with
    /// no end time; its steps counted done, for none waits on it; and waiting on no question, for the disk holds none. The
    /// resume asks it again, once, and finishes the run. One the disk holds open stays counted open where a person's answer
    /// to it is refused, which is raised to whoever gave it. Red where only a step's answer keeps a run from done
    /// (FlowRunRecords.AnAnswerIsOwed).
    /// </summary>
    [Fact]
    public async Task ARunWhoseBudgetsAnswerTheDiskRefuses_IsSaidPaused_NeverDone_UntilTheResumeFinishesIt()
    {
        static WorkflowDefinition Budgeted(string answers) => Parse($"""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            {answers}
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);

        static Runner Spending() => new Runner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using var temp = new TempDirectory();
        var definition = Budgeted("answers:\n  runBudget:\n    answer: yes\n    times: 1");
        Assert.Equal("Paused, Paused | think Done | 1: 1 done | think Done | nothing", await RefusedAsync(temp, definition, Spending()));

        var (harness, layout, again) = Records("r1", temp.Path, definition);
        Assert.Empty(harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []);

        using (again)
        {
            var resumed = new Runner();
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Empty(resumed.Started);
        }

        Assert.Equal("Done, Done, ended | think Done | 1: 1 done | think Done | nothing", OnTheDisk(harness, layout));
        Assert.Equal("yes", Assert.Single(Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).Answers).Answer);
        Assert.Equal(1, harness.OrchestrationStore.ReadSpeltFlow(layout)!.BudgetGranted);

        // Asked and open on the disk, then answered by a person between two sessions over a disk that refuses the answer.
        using var other = new TempDirectory();
        var asks = Budgeted(string.Empty);
        var full = new IOException("There is not enough space on the disk.");
        var (its, run, unused) = Records("r1", other.Path, asks);
        unused.Dispose();

        using (var records = WriteFailsOnce.Records(its, run, asks, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, int.MaxValue))
        {
            var coordinator = TestAdvice.Coordinator(asks, Spending(), new RunnerFacts(), records: records);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Same(full, Assert.Throws<IOException>(() => coordinator.TryAnswer("q1", "yes", out _)));
            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        }

        Assert.Equal("Paused, Paused, ended | think Done | 1: 1 done | think Done | safe pause (budget), 1 open question", OnTheDisk(its, run));
    }

    /// <summary>
    /// A <c>fail</c> the disk refuses ends nothing: the step stays paused on its question, a group it stands in open and the
    /// run paused, never failed, in its state, its status, its plan, the session's last event and the engine's own status alike
    /// - and the resume carries the configured answer out, and the run ends failed then, as one never cut off does. Red where an
    /// answer the disk does not hold is carried out (FlowCoordinator.ApplyAnswer).
    /// </summary>
    /// <param name="grouped">Whether the step stands in a group, which takes its failure.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailAnswerTheDiskRefuses_EndsNothing_UntilTheResumeCarriesItOut(bool grouped)
    {
        using var temp = new TempDirectory();
        var definition = Parse(grouped
            ? """
                name: flow
                answers:
                  turnLimit: fail
                steps:
                  - name: block
                    steps:
                      - name: think
                        type: reason
                        prompt: work.md
                        outputs: work.json
                """
            : """
                name: flow
                answers:
                  turnLimit: fail
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                """);

        Assert.Equal(
            grouped
                ? "Paused, Paused, ended | block Running, block.think Paused | 2: 1 running, 1 paused | block Running, think Paused | 1 open question"
                : "Paused, Paused, ended | think Paused | 1: 1 paused | think Paused | 1 open question",
            await RefusedAsync(temp, definition, new Runner().On("think", _ => FlowStepResult.AtLimit("turns", "12 turns"))));

        var (harness, layout, again) = Records("r1", temp.Path, definition);
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Paused)), (last.Kind, last.To));
        Assert.Equal("open", Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).State);

        using (again)
        {
            var resumed = new Runner();
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
            Assert.Empty(resumed.Started);
        }

        Assert.Equal(
            grouped
                ? "Failed, Failed, ended | block Failed, block.think Failed | 2: 2 failed | block Failed, think Failed | nothing"
                : "Failed, Failed, ended | think Failed | 1: 1 failed | think Failed | nothing",
            OnTheDisk(harness, layout));
        Assert.Equal("fail", Assert.Single(Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).Answers).Answer);
    }

    /// <summary>
    /// A person's <c>fail</c> the disk refused leaves nothing of the step's group made never run: the question asked again at
    /// the resume and answered <c>retry</c> then, the step runs again and the one after it in the group once, never passed over
    /// with the group ended done. Red where an answer the disk does not hold is carried out, its group's other steps written
    /// never run (FlowCoordinator.ApplyAnswer).
    /// </summary>
    [Fact]
    public async Task AFailAnswerTheDiskRefused_AnsweredOtherwiseAtTheResume_LeavesNoStepOfItsGroupPassedOver()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: block
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                  - name: next
                    type: orient
                    dependsOn: [think]
              - name: gate
                type: build
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new Runner().On("think", _ => FlowStepResult.AtLimit("turns", "12 turns")).Hold("gate");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, int.MaxValue))
        {
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Question == "q1"));
            var offered = coordinator.OfferAnswerAsync("q1", "fail");

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => offered.WaitAsync(Bound, Token));
            runner.Complete("gate");
            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.Ends(session))));
        }

        Assert.Equal(
            [("block", nameof(FlowInstanceState.Running)), ("block.think", nameof(FlowInstanceState.Paused))],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Instance != "gate").Select(step => (step.Instance, step.State)));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumed = new Runner();

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var offered = coordinator.OfferAnswerAsync("q1", "retry");

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await offered.WaitAsync(Bound, Token));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["block.next"].State);
        }

        Assert.Equal(["block.think", "block.next"], resumed.Started.Where(started => started != "gate"));
    }

    /// <summary>
    /// A question asked and answered by the configuration within a round of the schedule's decisions, its answer refused by the
    /// disk, decides nothing after it - no group around it ends, no step that waits on what it asks of is drawn or skipped - so
    /// the run taken up ends as one never cut off does, step for step: a handler at its bound whose <c>fail</c> hands the
    /// failure to the group around, which a handler of that group takes, or nothing does; one at its bound after a success,
    /// whose <c>fail</c> keeps what depends on it from running; the recovery at its bound over a block, whose <c>skip</c> passes
    /// the block over; a loop at its bound whose <c>accept</c> ends the block it is in; and a loop's own deciding step, whose
    /// <c>fail</c> leaves the loop nothing to decide on, so the rest of its iteration runs. Red where an answer the disk does not hold is carried out (FlowCoordinator.ApplyAnswer) and the rounds go on over it
    /// (FlowCoordinator.DecideWhatFollows).
    /// </summary>
    /// <param name="shape">What asks, and what takes what its answer decides.</param>
    /// <param name="status">How the run ends.</param>
    [Theory]
    [InlineData("a failure, the group's handled", FlowRunStatus.Done)]
    [InlineData("a failure, the group's unhandled", FlowRunStatus.Failed)]
    [InlineData("a success", FlowRunStatus.Failed)]
    [InlineData("a recovery", FlowRunStatus.Done)]
    [InlineData("a loop", FlowRunStatus.Done)]
    [InlineData("a deciding step", FlowRunStatus.Done)]
    public async Task AnAnswerRefusedWithinARoundOfDecisions_DecidesNothingAfterIt_SoTheRunTakenUpEndsAsOneNeverCutOff(string shape, FlowRunStatus status)
    {
        const string Outer = """
            name: flow
            steps:
              - name: outer
                steps:
                  - name: inner
                    steps:
                      - name: work
                        type: orient
                  - name: fix
                    type: orient
                    on: {step: inner, outcome: failure}
                    then: inner
                    maxVisits: 1
                    answers:
                      visitBound: fail
            """;
        var definition = Parse(shape switch
        {
            "a failure, the group's handled" => $$"""
                {{Outer.ReplaceLineEndings("\n")}}
                  - name: rescue
                    type: orient
                    on: {step: outer, outcome: failure}
                """,
            "a failure, the group's unhandled" => Outer,
            "a success" => """
                name: flow
                steps:
                  - name: block
                    steps:
                      - name: work
                        type: orient
                  - name: fix
                    type: orient
                    on: {step: block, outcome: success}
                    then: block
                    maxVisits: 1
                    answers:
                      visitBound: fail
                  - name: after
                    type: orient
                    dependsOn: [block]
                    when: 'false'
                """,
            "a recovery" => """
                name: flow
                answers:
                  recoveryBound: skip
                recover:
                  maxVisits: 1
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: mend
                      type: orient
                steps:
                  - name: block
                    onFailure: recover
                    skippable: true
                    steps:
                      - name: work
                        type: orient
                        skippable: true
                  - name: after
                    type: orient
                    dependsOn: [block]
                """,
            "a deciding step" => """
                name: flow
                steps:
                  - name: rounds
                    repeat:
                      until: 'review.clean ?? false'
                      maxIterations: 2
                      decideAfter: review
                    steps:
                      - name: review
                        type: orient
                        onFailure: continue
                      - name: revise
                        type: orient
                        dependsOn: [review]
                      - name: again
                        type: orient
                        on: {step: review, outcome: success}
                        then: review
                        maxVisits: 1
                        answers:
                          visitBound: fail
                """,
            _ => """
                name: flow
                answers:
                  loopBound: accept
                steps:
                  - name: block
                    steps:
                      - name: rounds
                        repeat:
                          until: 'false'
                          maxIterations: 1
                        steps:
                          - name: work
                            type: orient
                  - name: after
                    type: orient
                    dependsOn: [block]
                """,
        });
        Runner Working() => shape.StartsWith("a failure", StringComparison.Ordinal) || shape == "a recovery"
            ? new Runner().On("work", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            : new Runner().On("review", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["clean"] = run.Spelling != "rounds#1.review" }));

        using var whole = new TempDirectory();
        var (harness, layout, records) = Records("r1", whole.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, Working(), new RunnerFacts(), records: records);
            Assert.Equal(status, (await coordinator.EndsAsync(Token)).Status);
        }

        using var temp = new TempDirectory();
        Assert.StartsWith("Paused, Paused", await RefusedAsync(temp, definition, Working()), StringComparison.Ordinal);
        var (cutHarness, cutLayout, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, Working(), new RunnerFacts(), resume: TakeUp(cutHarness, cutLayout, definition), records: again);
            Assert.Equal(status, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(OnTheDisk(harness, layout), OnTheDisk(cutHarness, cutLayout));
    }

    /// <summary>
    /// A run whose last question's answer the disk refused, and took as the session wrote again what it owed, is said paused,
    /// never done, though its every step has ended and the disk holds the answer: nothing has carried it out yet - the step
    /// failed still, which the answer skips - and the resume does, and ends the run done, asking nothing. Red where the engine's
    /// status leaves out an answer still to be carried out (FlowCoordinator.StatusNow).
    /// </summary>
    [Fact]
    public async Task ARunWhoseLastAnswerIsWrittenOnlyAsTheSessionEnds_IsSaidPaused_UntilTheResumeCarriesItOut()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            answers:
              recoveryBound: skip
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: work
                type: orient
                onFailure: recover
                skippable: true
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full))
        {
            var failing = new Runner().On("work", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
            var coordinator = TestAdvice.Coordinator(definition, failing, new RunnerFacts(), records: records);

            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token))));
            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        }

        Assert.StartsWith("Paused, Paused", OnTheDisk(harness, layout), StringComparison.Ordinal);
        Assert.Equal("answered", Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).State);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = new Runner();
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Empty(resumed.Started);
        }

        Assert.Equal("skip", Assert.Single(Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).Answers).Answer);
    }

    /// <summary>
    /// A loop is decided only once its deciding step's ending is settled, so whatever settles it late ends the run as one that
    /// settled it at once: a pause that left the raise of the step's handler to the resume, or a person asked at that handler's
    /// bound, whose <c>fail</c> fails the step - the rest of the iteration runs, never left NotRun by a decision read before;
    /// and where the deciding step is the iteration's last, every other step of it drawn, the loop stands open under the pause
    /// too, never ended by its until. Red where the loop decides over an ending that still owes a raise
    /// (FlowCoordinator.DecideAt), and where a pause ends a group over one (FlowCoordinator.EndGroup).
    /// </summary>
    /// <param name="paused">Whether a pause leaves the raise to the resume; false where a person is asked.</param>
    /// <param name="last">Whether the deciding step is the iteration's last.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ALoopsDecision_WaitsForItsDecidingStepsEnding_SoTheRunEndsAsOneNeverCutOff(bool paused, bool last)
    {
        const string Revise = "      - name: revise\n        type: orient\n        dependsOn: [review]\n";
        var flow = ("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'review.clean ?? false'
                  maxIterations: 2
                  decideAfter: review
                steps:
                  - name: review
                    type: orient
                    onFailure: continue
                  - name: revise
                    type: orient
                    dependsOn: [review]
                  - name: again
                    type: orient
                    on: {step: review, outcome: success}
                    then: review
                    maxVisits: 1
            """).ReplaceLineEndings("\n");
        Assert.Contains(Revise, flow, StringComparison.Ordinal);
        flow = last ? flow.Replace(Revise, string.Empty, StringComparison.Ordinal) : flow;
        const string Second = "rounds#1.review+2";

        // The step after the deciding one ran on its first visit, beside the handler that sent the run back; its second is what the loop's decision would leave never run.
        const string Revised = "rounds#1.revise+2";
        var configured = Parse($"{flow}\n        answers:\n          visitBound: fail\n");
        var definition = paused ? configured : Parse(flow);
        static FlowStepResult Reviewed(FlowStepRun run) => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["clean"] = run.Spelling != "rounds#1.review" });

        using var whole = new TempDirectory();
        var (harness, layout, records) = Records("r1", whole.Path, configured);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(configured, new Runner().On("review", Reviewed), new RunnerFacts(), records: records);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(last ? null : FlowInstanceState.Done, coordinator.Instances.GetValueOrDefault(Revised)?.State);
        }

        using var temp = new TempDirectory();
        var (cutHarness, cutLayout, first) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        var release = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("review", async (run, _) =>
        {
            if (paused && run.Spelling == Second)
            {
                await release.Hand();
            }

            return Reviewed(run);
        });

        using (first)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: first);
            var session = coordinator.RunAsync(Token);

            if (paused)
            {
                await runner.StartedAsync(Second);
                coordinator.RequestPause("command");
                release.SetResult();
            }

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances[Second].State);
        }

        var left = cutHarness.OrchestrationStore.ReadSpeltFlow(cutLayout)!.Steps;
        Assert.DoesNotContain(left, step => step.Instance == Revised && step.State != nameof(FlowInstanceState.NotStarted));
        Assert.Equal(nameof(FlowInstanceState.Running), left.Single(step => step.Instance == "rounds").State);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("review", Reviewed), new RunnerFacts(), resume: TakeUp(cutHarness, cutLayout, definition), records: again);

            if (!paused)
            {
                Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "fail", out var refused), refused);
            }

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(OnTheDisk(harness, layout), OnTheDisk(cutHarness, cutLayout));
    }

    /// <summary>
    /// A loop's deciding step that no handler answers, whose own done record the disk refuses, decides nothing in the session
    /// that ends: no step of the iteration is made never run over an end the disk may not hold, and the run taken up decides,
    /// ending as one never cut off does. Red where the loop decides over a change the disk refused (FlowCoordinator.DecideAt).
    /// </summary>
    [Fact]
    public async Task ADecidingStepWhoseEndTheDiskRefuses_DecidesNothing_SoTheRunTakenUpEndsAsOneNeverCutOff()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'review.clean ?? false'
                  maxIterations: 2
                  decideAfter: review
                steps:
                  - name: review
                    type: orient
                  - name: revise
                    type: orient
                    dependsOn: [review]
            """);
        static Runner Reviewing() => new Runner().On("review", _ => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["clean"] = true }));

        using var whole = new TempDirectory();
        var (harness, layout, records) = Records("r1", whole.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, Reviewing(), new RunnerFacts(), records: records);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["rounds#1.revise"].State);
        }

        using var temp = new TempDirectory();
        var (cutHarness, cutLayout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");

        using (var refusing = WriteFailsOnce.Records(cutHarness, cutLayout, definition, OrchestratorLayout.StepRecordFileName, "\"state\": \"Done\"", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, Reviewing(), new RunnerFacts(), records: refusing);
            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token))));
        }

        Assert.DoesNotContain(cutHarness.OrchestrationStore.ReadSpeltFlow(cutLayout)!.Steps, step => step.State == nameof(FlowInstanceState.NotRun));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, Reviewing(), new RunnerFacts(), resume: TakeUp(cutHarness, cutLayout, definition), records: again);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(OnTheDisk(harness, layout), OnTheDisk(cutHarness, cutLayout));
    }

    /// <summary>
    /// An <c>abort</c> the disk refuses is carried out all the same, alone of the answers: it decides nothing of its step, whose
    /// question is open again whatever the disk holds, and asks for the stop, which the run's events say. The run taken up asks
    /// the question still, and goes on with another answer. An <c>abort</c> waits for no recommendation: one given while the advisor
    /// still works is taken alike, in that session and by the run taken up, where every other answer waits for what the next session seeks.
    /// Red where an <c>abort</c> is held to the rule of every other answer (FlowCoordinator.ApplyAnswer).
    /// </summary>
    /// <param name="recommended">Whether the question had its recommendation as it was answered; false where the advisor worked still.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAbortTheDiskRefuses_AsksForTheStopAllTheSame_AndLeavesItsQuestionOpen(bool recommended)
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
              - name: after
                type: orient
                dependsOn: [holding]
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new Runner().Hold("gate");

        // The first of the run's questions a person answered: the abort alone says one.
        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"person\"", full, int.MaxValue))
        {
            var watched = new Watched(runner.Starts, records);
            var held = new HeldAdvisor(runner.Starts);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched, advisor: recommended ? null : held, startAsking: asking => asking());
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Question == "q1"));

            // The pass that asked the question asked the advisor too: what that one answers at once is read after this, and before the abort.
            await coordinator.SettledAsync(Token);
            var offered = coordinator.OfferAnswerAsync("q1", "abort");

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => offered.WaitAsync(Bound, Token));
            runner.Complete("gate");
            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.Ends(session))));
        }

        Assert.Contains(SpeltRun.ReadEvents(layout).Events, said => said.Detail == "'q1' answered 'abort'");
        var left = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions);
        Assert.Equal(("open", 0), (left.State, left.Answers.Count));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumed = new Runner();

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(["q1"], coordinator.OpenQuestions.Select(question => question.Id));

            if (!recommended)
            {
                Assert.False(coordinator.TryAnswer("q1", "go", out var owing));
                Assert.Contains("still owes the recommendation", owing, StringComparison.Ordinal);
                Assert.True(coordinator.TryAnswer("q1", "abort", out var none), none);
                Assert.Equal(FlowRunStatus.Stopped, (await coordinator.EndsAsync(Token)).Status);
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            }

            Assert.True(coordinator.TryAnswer("q1", "go", out var refused), refused);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Contains("after", resumed.Started);
    }

    /// <summary>
    /// What the person gave the run answers its <c>pause</c> step's question at the resume too, where the question stands open
    /// with no answer - the disk refused the answer, or the process ended as the question was asked: no person is asked what the
    /// run's input answered, and the run ends done, as one never cut off does. Red where a session's start gives the
    /// configuration's answers alone (FlowCoordinator.AnswerWhatTheConfigurationAnswers).
    /// </summary>
    /// <param name="refused">Whether the disk refused the answer; false where the process ended before it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APreAnswerNeverWritten_IsGivenAgainAtTheResume_AndNobodyIsAsked(bool refused)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: preapproved
            steps:
              - name: approval
                type: pause
                preAnswer:
                  - when: "input.preapproved == 'yes'"
                    answer: approve
                question: 'Approve the plan?'
                options: [approve, revise]
              - name: after
                type: orient
                dependsOn: [approval]
            """);
        var inputs = new Dictionary<string, string> { ["preapproved"] = "yes" };
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");

        if (refused)
        {
            using var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, int.MaxValue);
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), inputs: inputs, records: records);
            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token))));
        }
        else
        {
            var (_, _, records) = Records("r1", temp.Path, definition);

            using (records)
            {
                var cut = new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Count > 0);
                _ = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), inputs: inputs, records: cut).EndsAsync(Token);
                Assert.True(cut.Ended);
            }
        }

        var left = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions);
        Assert.Equal(("open", 0), (left.State, left.Answers.Count));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumed = new Runner();

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), inputs: inputs, resume: TakeUp(harness, layout, definition), records: again);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var given = Assert.Single(Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).Answers);
        Assert.Equal(("approve", "input"), (given.Answer, given.By!.Who));
        Assert.Equal(["after"], resumed.Started);
    }

    /// <summary>
    /// Runs <paramref name="definition"/> once over a disk that refuses every answer to a question, the engine's own status
    /// paused after it, and says what is on the disk then (<see cref="OnTheDisk"/>).
    /// </summary>
    private static async Task<string> RefusedAsync(TempDirectory temp, WorkflowDefinition definition, Runner? runner = null)
    {
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, int.MaxValue))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner ?? new Runner(), new RunnerFacts(), records: records);
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Contains(full, KnownCauses.EachKept(raised));
            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        }

        return OnTheDisk(harness, layout);
    }

    /// <summary>What a run's files say of it together: how it stands by its state and by its status, and whether it ended; each step as the log says it; the status's counts that are not none; each step as the plan says it; and what the status says it waits on.</summary>
    private static string OnTheDisk(HarnessFactory harness, OrchestratorLayout layout)
    {
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var status = harness.OrchestrationStore.ReadWorkflowStatus(layout)!;
        var progress = status.Progress;
        (int Count, string Said)[] counts =
        [
            (progress.NotStarted, "not started"),
            (progress.Running, "running"),
            (progress.Recovering, "recovering"),
            (progress.Paused, "paused"),
            (progress.Done, "done"),
            (progress.Failed, "failed"),
            (progress.Skipped, "skipped"),
            (progress.Stopped, "stopped"),
            (progress.NotRun, "not run"),
        ];

        return string.Join(
            " | ",
            $"{flow.Status}, {status.Status}{(status.FinishedAt is null ? string.Empty : ", ended")}",
            string.Join(", ", flow.Steps.Select(step => $"{step.Instance} {step.State}")),
            $"{Numbered(progress.Steps)}: {string.Join(", ", counts.Where(count => count.Count > 0).Select(count => $"{Numbered(count.Count)} {count.Said}"))}",
            string.Join(", ", harness.OrchestrationStore.ReadWorkflowPlan(layout)!.Steps.Select(step => $"{step.Name} {step.Status}")),
            status.WaitingOn is { } on ? string.Join(", ", on) : "nothing");

        static string Numbered(int count) => count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>A run's records, <paramref name="failed"/> done each time a write of its questions fails, before the failure goes on.</summary>
    private sealed class AsTheQuestionsFail(IFlowRecords inner, Action failed) : RecordsOver(inner)
    {
        public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            try
            {
                base.Question(questions, refused);
            }
            catch (IOException)
            {
                failed();
                throw;
            }
        }
    }

    /// <summary>
    /// A step whose failed record meets a full disk has its failure's policy decided by no session that disk ends: its
    /// failure stays owed on its record, the session ending in its own code (16), and the run taken up decides it once -
    /// passed over, as its onFailure says - asking no runner of it again. Red where a failure's policy is decided past a
    /// write that failed earlier in the change (FlowCoordinator.AfterFailure's StartsNothing).
    /// </summary>
    [Fact]
    public async Task AFailureWhoseRecordMetAFullDisk_IsLeftOwed_AndDecidedOnceByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
                onFailure: continue
            """);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new Runner().On("gate", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "it broke", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Contains(full, KnownCauses.EachKept(raised));
            Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
        }

        Assert.Equal((nameof(FlowInstanceState.Failed), "owed"), Gate());

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumed = new Runner();

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            _ = await coordinator.EndsAsync(Token);
        }

        Assert.Empty(resumed.Started);
        Assert.Equal((nameof(FlowInstanceState.Failed), "passedOver"), Gate());

        (string, string?) Gate()
        {
            var gate = Assert.Single(OwnRecords(harness, layout), own => own.Record.Is("gate")).Record;
            return (gate.State, gate.Failure);
        }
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
                    refusedAtEachEvent.Add(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Refused);
                }
            });
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: told);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AnswerHandedOver("q1", "go", null, out var none, inbox: "e-taken"));
            Assert.Null(none);
            Assert.Equal(FlowHandedOver.Refused, coordinator.AnswerHandedOver("q1", "stay", null, out var refusal, inbox: "e-refused"));
            Assert.Equal("'q1' is not a question this run leaves open", refusal);
        }

        var written = harness.OrchestrationStore.ReadSpeltQuestions(layout)!;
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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(FlowHandedOver.RecordedAlready, (await offered.WaitAsync(Bound, Token)).How);
        }

        var after = harness.OrchestrationStore.ReadSpeltQuestions(layout)!;
        var (events, _) = SpeltRun.ReadEvents(layout);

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
            var paused = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
        }

        var taken = TakeUp(harness, layout, definition);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);

            Assert.True(coordinator.TryAnswer("q1", "left", out var problem), problem);

            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate");
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "think" && step.State == FlowInstanceState.Done));

            // What the reasoning spent is counted once it has ended, so the reserve is reached with nothing left that
            // can run but the build the pause leaves to finish.
            spending!.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            await watched.SeenAsync(snapshot => snapshot.Pause is not null);
            runner.Complete("gate");
            var first = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, first.Status);
            Assert.Equal(["pause", "runBudget"], coordinator.OpenQuestions.Select(question => question.Kind));
        }

        var taken = TakeUp(harness, layout, definition);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: taken, records: again);
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("gate");
            await watched.SeenAsync(snapshot => snapshot.Spent.Tokens == 1_500 && snapshot.Steps.Any(step => step.Instance == "think" && step.State == FlowInstanceState.Done));
            coordinator.RequestPause("command");
            runner.Complete("gate");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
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
            var end = await TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: taken, records: again).EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        Assert.Equal((new FlowDollars(1.5, Why), 1_600L), (harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Dollars, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Tokens));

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
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, whole, new RunnerFacts(), records: wholeRecords).EndsAsync(Token)).Status);
        }

        Assert.Equal(["usd", "tokens", "minutes"], JsonNode.Parse(File.ReadAllText(wholeLayout.FlowFile))!["spent"]!.AsObject().Select(member => member.Key));
        Assert.Equal(new FlowDollars(1.25), wholeHarness.OrchestrationStore.ReadSpeltFlow(wholeLayout)!.Spent.Dollars);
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
            var end = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(Token);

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
            await held.StartedAsync("work");
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal("q2", Assert.Single(end.OpenQuestions).Id);
        }

        var questions = harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions;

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
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("fold", (run, cancellationToken) => run.Attempt == 1
            ? Task.FromResult(lacking)
            : never.Hand(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = coordinator.RunAsync(Token);
            await runner.StartedAsync("fold", attempt: 2);

            // The crash, while the attempt the configured retry made runs.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner().On("fold", _ => lacking), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);
            var fold = coordinator.Instances["fold"];

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(3, fold.Attempt);
            Assert.Equal(FlowInstanceState.Failed, fold.State);
            Assert.Equal("foldNewRows", fold.EndedByQuestion);
        }

        var questions = harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions;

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
            await runner.StartedAsync("slow");
            runner.Complete("slow");

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        var stood = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

        Assert.Equal(("Failed", "endedRun"), (stood["broke"].State, stood["broke"].Failure));
        Assert.Equal(("NotRun", "DependencyFailed"), (stood["after"].State, stood["after"].NotRunCause));
        Assert.Equal(("NotRun", "RunEnded"), (stood["later"].State, stood["later"].NotRunCause));

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done", end.Summary);
            Assert.Equal(["broke", "later", "after"], next.Started);
            Assert.Equal(2, coordinator.Instances["broke"].Attempt);
        }

        var file = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

        Assert.Equal("Done", file.Status);
        Assert.Equal(["broke", "slow", "later", "after"], file.Steps.Select(step => step.Instance));
        Assert.All(file.Steps, step => Assert.Equal(("Done", null, null), (step.State, step.Failure, step.NotRunCause)));
    }

    /// <summary>
    /// A step whose new attempt a failure's stop caught before it started is drawn again at the resume as that attempt, never
    /// as a first: the redraw that takes it back keeps its attempt's number, its first start and what its earlier attempt
    /// measured, so the records every later resume counts from never move its first start inward nor lose an attempt it
    /// ran - and with it what that attempt spent.
    /// </summary>
    [Fact]
    public async Task ANewAttemptAStopCaughtBeforeItStarted_IsDrawnAgainAsThatAttempt_ItsFirstStartAndMeasureKept()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
                onFailure: stop
              - name: slow
                type: build
                retries: 2
            """);
        var runner = new Runner();
        var cut = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("broke", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .OnAsync("slow", (run, cancellationToken) => run.Attempt == 1
                ? cut.Hand(cancellationToken)
                : Task.FromResult(FlowStepResult.Ended(passed: true, 0)));
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var began = clock.GetUtcNow();

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(Token);

            // The failure's ending is read before the build's: the build's retry is made while the run stops, and its new
            // attempt waits to start until the stop carries it.
            await runner.StartedAsync("slow");
            cut.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "cut off"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        var stood = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "slow");

        Assert.Equal(("NotRun", "RunEnded", 2, (DateTimeOffset?)began), (stood.State, stood.NotRunCause, stood.Attempt, stood.StartedAt));

        // The resume comes an hour later: a step drawn as a first attempt would start then, and say so.
        clock.Advance(TimeSpan.FromHours(1));
        var next = new Runner().OnAsync("slow", (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, 0)));

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["broke", "slow"], next.Started);
        }

        var slow = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "slow");

        // The attempt it runs is the one the run had made next, its first start the first attempt's, and the first
        // attempt's measure beside the second's: nothing of what ran before the stop went with the record written over.
        Assert.Equal(("Done", 2, (DateTimeOffset?)began), (slow.State, slow.Attempt, slow.StartedAt));
        Assert.Equal([1, 2], slow.Measure!.Attempts!.Select(attempt => attempt.N));
        Assert.Equal((DateTimeOffset?)began, slow.Measure.Attempts![0].StartedAt);
    }

    /// <summary>
    /// A step a resume takes back to draw again as the attempt its earlier one goes on in stays in the run's records, as the
    /// stop left it, until the step drawn in its place is written: the change that writes that step takes the record out and
    /// puts the step in one write. So a crash after any write of the session that takes the run up - the session's own record
    /// of its start among them, written before the schedule draws the step again - leaves the step with its attempt's number
    /// and its first start, which the next resume goes on from, never a run that lost what that attempt began.
    /// </summary>
    [Fact]
    public async Task AStepTakenBackToBeDrawnAgain_StaysInTheRecordsAtEachWrite_UntilTheStepDrawnInItsPlaceIsWritten()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
                onFailure: stop
              - name: slow
                type: build
                retries: 2
            """);
        var runner = new Runner();
        var cut = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("broke", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .OnAsync("slow", (run, cancellationToken) => run.Attempt == 1
                ? cut.Hand(cancellationToken)
                : Task.FromResult(FlowStepResult.Ended(passed: true, 0)));
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var began = clock.GetUtcNow();

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(Token);

            await runner.StartedAsync("slow");
            cut.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "cut off"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        clock.Advance(TimeSpan.FromHours(1));
        var next = new Runner().OnAsync("slow", (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, 0)));

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock))
        {
            // What a crash right after each write would leave of the step: the run's records, read from the disk.
            var read = new ReadAtEachWrite(again, () => harness.OrchestrationStore.ReadSpeltFlow(layout)?.Steps.SingleOrDefault(step => step.Instance == "slow"));
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: read);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

            var seen = read.Seen;

            Assert.All(seen, slow => Assert.Equal((true, (int?)2, (DateTimeOffset?)began), (slow is not null, slow?.Attempt, slow?.StartedAt)));

            // The write that ends the session's start, made before the schedule drew the step again, holds it as the stop
            // left it; the last holds it done.
            Assert.Equal(("NotRun", "RunEnded"), (seen[0]!.State, seen[0]!.NotRunCause));
            Assert.Equal("Done", seen[^1]!.State);
        }
    }

    /// <summary>
    /// The handoff a reason step's attempt left for the next is kept where a failure's stop catches that next attempt
    /// before it starts: the step stands NotRun with it, its record naming it and its directory keeping the file, and the
    /// resume that draws the step again as that attempt gives it the account - never a retry that lost why the attempt
    /// before it ended. The step taken back is no earlier visit of the one drawn in its place, which works from none
    /// (FlowVisitThreads.Forget): never from its own work under its own id.
    /// </summary>
    [Fact]
    public async Task AHandoffOfANewAttemptAStopCaughtBeforeItStarted_IsGivenToThatAttemptAtTheResume()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await AStopCaughtTheRetryOfALimitAsync(temp, FlowStepResult.AtLimit("turns"));
        const string Account = "Written by the engine: 'think' reached its turns.";

        var taken = TakeUp(harness, layout, definition);
        var stood = Assert.Single(taken.Said().File.Steps, step => step.Instance == "think");

        // The stop left the new attempt NotRun holding the engine's account of the one before it: its record names it, and
        // the resume reads it from the step's own directory.
        Assert.Equal(("NotRun", "RunEnded", 2, new FlowHandoffRecord("engine", "'think' reached its turns")), (stood.State, stood.NotRunCause, stood.Attempt, stood.Handoff));
        Assert.Equal(Account, taken.Said().Handoffs["think"]);

        var given = new List<(int Attempt, string? Handoff, int WorkedFrom)>();
        var next = new Runner().On("think", run =>
        {
            given.Add((run.Attempt, run.Handoff, run.WorkedFrom!.Count));
            return FlowStepResult.Ended(passed: true, 0);
        });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: taken, records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["broke", "think"], next.Started);
        }

        // The step runs once, as the second attempt, given what the first left, and working from no earlier visit.
        Assert.Equal([(2, (string?)Account, 0)], given);
    }

    /// <summary>
    /// What a step's attempts carry goes with the attempt a failure's stop caught before it started into the step drawn
    /// again in its place at the resume: what its agent assumed and the skills it was given at the attempt before it stand
    /// on the step's record after that attempt ends, never a record that lost them with the visit taken back
    /// (FlowInstance.Carried). The configured <c>retry</c> that made that attempt went into no attempt - the step's answers
    /// are those handed back into an attempt of it - so the record holds none, and the run's questions keep it.
    /// </summary>
    [Fact]
    public async Task WhatTheAttemptsOfAStepAStopCaughtCarry_StandsOnTheStepDrawnAgainInItsPlace()
    {
        using var temp = new TempDirectory();
        var assumed = new DssHarness.Core.Agents.AgentAssumption("the base branch", "main", "no one named another");
        var skill = new DssHarness.Core.Agents.AgentSkill("review", ".harness-config/skills", "/repo/.harness-config/skills/review/SKILL.md", "digest one", "folder one", "/work/a1/skills/review");
        var (harness, layout, definition) = await AStopCaughtTheRetryOfALimitAsync(temp, FlowStepResult.AtLimit("turns") with { Assumptions = [assumed], Skills = [skill] });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var think = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "think");

        // The second attempt assumed nothing and was given no skill of its own: all the record holds is the first's.
        Assert.Equal(("Done", 2), (think.State, think.Attempt));
        Assert.Empty(think.Answers);
        var asked = Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions);
        var answered = Assert.Single(asked.Answers);
        Assert.Equal(("q1", "turnLimit", "retry", "configuration"), (asked.Id, asked.Kind, answered.Answer, answered.By?.Who));
        Assert.Equal([assumed], think.Assumptions);
        Assert.Equal([skill], think.Skills);
    }

    /// <summary>
    /// What a question says the run tried before it asked counts the answers its step's questions were already given -
    /// those of this session and those a session before gave, read back from the run's records - never one still open: a
    /// configured retry answers the first, a person the second in the session that takes the run up, and the third says
    /// both. Red where the count is not kept as a question is read back, or as its state turns.
    /// </summary>
    [Fact]
    public async Task WhatAQuestionSaysWasTried_CountsTheAnswersItsStepWasGiven_InEverySession()
    {
        using var temp = new TempDirectory();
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
            """);
        var runner = new Runner().On("think", _ => FlowStepResult.AtLimit("turns", "12 turns"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records, runName: "r1");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("q2", "attempt 2 of the step, and 1 answer given already"), (asked.Id, asked.Tried));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, runName: "r1");

            Assert.True(resumed.TryAnswer("q2", "retry", out var none), none);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            var asked = Assert.Single(resumed.OpenQuestions);
            Assert.Equal(("q3", "attempt 3 of the step, and 2 answers given already"), (asked.Id, asked.Tried));
        }
    }

    /// <summary>
    /// The issues a step's attempt reported while a failure's stop ran stay owed through the retry a person's answer made,
    /// which the stop caught before it started: the step drawn again in its place at the resume reports an issue of its own
    /// as it ends, and the triage of each is raised once - the carried issue first, as it was reported first - never the
    /// carried one written over by the new report and lost.
    /// </summary>
    [Fact]
    public async Task TheIssuesARetryAStopCaughtOwes_AreRaisedBesideThoseItsRedrawnStepReports_EachOnce()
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
                onFailure: pause
              - name: hold
                type: orient
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        static FlowPreExistingReport Issue(string title) => new(title, "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false);
        var first = new Runner();
        var cut = new StepStarts.Gate<FlowStepResult>(first.Starts);
        _ = first
            .On("broke", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .OnAsync("think", (run, cancellationToken) => cut.Hand(cancellationToken))
            .Hold("hold");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(first.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);

            // The failure's stop is under way as the reason step fails reporting an issue: its triage is owed, and its
            // failure asks a person, while the held step keeps the session going.
            await first.StartedAsync("think");
            await first.StartedAsync("hold");
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "broke" && step.State == FlowInstanceState.Failed));
            cut.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed", preExisting: [Issue("the first hole")]));
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1);

            var failure = coordinator.OpenQuestions.Single(question => question.Kind == "failure");
            var offered = coordinator.OfferAnswerAsync(failure.Id, "retry");

            Assert.Equal(FlowHandedOver.Taken, (await offered.WaitAsync(Bound, Token)).How);

            first.Complete("hold");

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        // The retry the answer made stands NotRun as the stop left it, owing the first attempt's issue.
        var stood = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "think");

        Assert.Equal(("NotRun", "RunEnded", 2), (stood.State, stood.NotRunCause, stood.Attempt));
        Assert.Equal([Issue("the first hole")], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.AgentStepRecordFile("a1", "think"))!.IssuesOwed);

        var next = new Runner()
            .On("think", run => FlowStepResult.Ended(passed: true, 0, preExisting: [Issue("the second hole")]))
            .On("triage", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject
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
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // The step ran once more, as the retry, and the triage of each issue was raised once: none is owed after.
        Assert.Equal(["think@2"], next.Answers.Keys.Where(key => key.StartsWith("think@", StringComparison.Ordinal)));
        Assert.Equal(["the first hole", "the second hole"], next.Issues.Where(issue => issue.Issue is not null).Select(issue => issue.Issue));
        Assert.Null(harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.OwnStepRecordFile("think"))!.IssuesOwed);
    }

    /// <summary>
    /// A reason step whose retry a failure's stop catches before it starts, in two sessions one after the other, is drawn
    /// again at each resume as the attempt it stood at, keeping what its attempts carry: the second resume runs it once, as
    /// its third attempt, given the handoff its second left, in the agent its first attempt was given - named once, never
    /// anew - and its record keeps that agent, the first start of its first attempt and the measure of each attempt. Never a
    /// step that loses its agent or its account, nor one whose first start moves inward, because a stop caught it twice.
    /// </summary>
    [Fact]
    public async Task AReasonStepsRetryAStopCatchesBeforeItStarts_InTwoSessions_KeepsWhatItsAttemptsCarry_AtEachResume()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
                onFailure: stop
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                answers:
                  turnLimit: {answer: retry, times: 2}
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var began = clock.GetUtcNow();
        const string Account = "Written by the engine: 'think' reached its turns.";

        // A session in which 'think' reaches its turns once the failure of 'broke' ends the run: the configured retry is made
        // while the run stops, and its new attempt waits to start until the stop carries it, NotRun.
        async Task StoppedAsync(FlowResumeState? resume)
        {
            var runner = new Runner();
            var cut = new StepStarts.Gate<FlowStepResult>(runner.Starts);
            _ = runner
                .OnAsync("broke", async (_, cancellationToken) =>
                {
                    // It fails once the reason step runs, so the stop is under way as that step reaches its turns.
                    await runner.StartedAsync("think").WaitAsync(cancellationToken);
                    return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
                })
                .OnAsync("think", (_, cancellationToken) => cut.Hand(cancellationToken));

            using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock);
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, resume: resume, records: watched);
            var session = coordinator.RunAsync(Token);

            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "broke" && step.State == FlowInstanceState.Failed));
            cut.SetResult(FlowStepResult.AtLimit("turns"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        FlowStepRecord Think() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "think");

        await StoppedAsync(resume: null);

        Assert.Equal(("NotRun", "RunEnded", 2, (DateTimeOffset?)began, "a1", "a1"), (Think().State, Think().NotRunCause, Think().Attempt, Think().StartedAt, Think().Made, Think().Agent));

        // The first resume comes an hour later, and a stop catches the step's next retry again.
        clock.Advance(TimeSpan.FromHours(1));
        await StoppedAsync(TakeUp(harness, layout, definition));

        Assert.Equal(("NotRun", "RunEnded", 3, (DateTimeOffset?)began, "a1", "a1"), (Think().State, Think().NotRunCause, Think().Attempt, Think().StartedAt, Think().Made, Think().Agent));
        Assert.Equal(new FlowHandoffRecord("engine", "'think' reached its turns"), Think().Handoff);

        // The second resume comes an hour later still: a step drawn as a first attempt would start then, in an agent named anew.
        clock.Advance(TimeSpan.FromHours(1));
        var given = new List<(int Attempt, string? Handoff, string? Made, string? WorksIn)>();
        var next = new Runner().On("think", run =>
        {
            given.Add((run.Attempt, run.Handoff, run.Made?.Name, run.WorksIn));
            return FlowStepResult.Ended(passed: true, 0);
        });

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["broke", "think"], next.Started);
        }

        // It ran once, as its third attempt, given the second's account, in the agent its first attempt was given.
        Assert.Equal([(3, (string?)Account, (string?)"a1", (string?)"a1")], given);
        Assert.Equal(("Done", 3, (DateTimeOffset?)began, "a1", "a1"), (Think().State, Think().Attempt, Think().StartedAt, Think().Made, Think().Agent));
        Assert.Equal([1, 2, 3], Think().Measure!.Attempts!.Select(attempt => attempt.N));
    }

    /// <summary>
    /// A run whose reason step <c>think</c> answered <paramref name="limit"/> at its first attempt while a failure's stop
    /// ended the run: the configured <c>retry</c> made its second attempt, which the stop left NotRun before it started.
    /// </summary>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, WorkflowDefinition Definition)> AStopCaughtTheRetryOfALimitAsync(TempDirectory temp, FlowStepResult limit)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
                onFailure: stop
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                answers:
                  turnLimit: retry
            """);
        var runner = new Runner();
        var cut = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("broke", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .OnAsync("think", (run, cancellationToken) => cut.Hand(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var session = coordinator.RunAsync(Token);

            // The failure's ending is read before the reason step's limit: the retry the configured answer makes is
            // made while the run stops, and its new attempt waits to start until the stop carries it.
            await runner.StartedAsync("think");
            cut.SetResult(limit);

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        return (harness, layout, definition);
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
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["work"].State);
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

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
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            _ = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "flaky", Failure: FlowFailure.PassedOver }));

            // The crash, with the build still running.
        }

        Assert.Equal("passedOver", harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("flaky"))!.Failure);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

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
            var end = await TestAdvice.Coordinator(definition, new Runner().On("fold", _ => lacking), new RunnerFacts(), records: records).EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var held = new Runner().Hold("fold");
        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, held, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "allow", null, out _, FlowService.AnswerCommand));
            _ = coordinator.RunAsync(Token);
            await held.StartedAsync("fold");

            // The crash, while the attempt the answer let go on runs.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // The answer carries its question's kind and the attempt it was given to, so the attempt a resume runs again
        // knows what it answers and each attempt serves only its own.
        Assert.Equal([new FlowAnswerGiven("q1", "allow", Kind: "foldNewRows", Attempt: 1)], next.Answers["fold@2"]);
        Assert.Equal([new FlowAnswerGiven("q1", "allow", Kind: "foldNewRows", Attempt: 1)], harness.OrchestrationStore.ReadSpeltStepRecord(layout, Path.Combine(layout.InstanceDirectory("fold", "a1"), OrchestratorLayout.StepRecordFileName))!.Answers);
    }

    /// <summary>
    /// Two steps that wait on one question both take its answer after a crash: one that came while the question was open, and
    /// one between the answer's write and the records of the steps that waited - each step's record names the question still,
    /// and the next session carries the answer out for both, asking nothing again.
    /// </summary>
    /// <param name="answered">Whether the answer was written before the crash.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoStepsWaitingOnOneQuestion_BothTakeItsAnswerAfterACrash(bool answered)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: build
              - name: second
                type: test
            """);

        FlowCoordinator? first = null;

        FlowStepResult Asks(FlowStepRun run)
            => new()
            {
                Asked = new FlowQuestion("x", FlowQuestions.BuildOutputs, run.Instance, "which file?", ["choose", "retry", "abort"]),
                AskedBy = run.Step.Name == "second" ? [first!.Instances["first"].Id] : [],
                Passed = false,
                Exit = LegExit.Unwitnessed,
            };

        var asking = new Runner().On("first", Asks).OnAsync("second", async (run, token) =>
        {
            // Asked once the first has, so there is a question to wait on.
            while (first!.OpenQuestions.Count == 0)
            {
                await Task.Delay(5, token);
            }

            return Asks(run);
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            first = TestAdvice.Coordinator(definition, asking, new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await first.EndsAsync(Token)).Status);
            Assert.Equal(["q1"], first.OpenQuestions.Select(question => question.Id));
        }

        if (answered)
        {
            // The crash's cut: the run's questions as the answer wrote them, everything else as it stood before it.
            var stood = Directory.EnumerateFiles(layout.Directory, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.ReadAllBytes);
            var (_, _, answering) = Records("r1", temp.Path, definition);

            using (answering)
            {
                Assert.True(TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering)
                    .TryAnswer("q1", "choose", "1", out _, FlowService.AnswerCommand));
            }

            foreach (var file in Directory.EnumerateFiles(layout.Directory, "*", SearchOption.AllDirectories).Where(file => file != layout.QuestionsFile).ToList())
            {
                if (stood.TryGetValue(file, out var before))
                {
                    File.WriteAllBytes(file, before);
                }
                else
                {
                    File.Delete(file);
                }
            }
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            if (!answered)
            {
                Assert.Equal(["q1", "q1"], new[] { "first", "second" }.Select(step => coordinator.Instances[step].WaitingQuestion));
                Assert.True(coordinator.TryAnswer("q1", "choose", "1", out _, FlowService.AnswerCommand));
            }

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["q1"], coordinator.Questions.Select(question => question.Id));
        }

        var given = new FlowAnswerGiven("q1", "choose", "1", FlowQuestions.BuildOutputs, 1);
        Assert.Equal([given], next.Answers.Single(answers => answers.Key.StartsWith("first@", StringComparison.Ordinal)).Value);
        Assert.Equal([given], next.Answers.Single(answers => answers.Key.StartsWith("second@", StringComparison.Ordinal)).Value);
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
                records: records).EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        var next = new Runner().On("think", run => FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer("q1", "retry", null, out _, FlowService.AnswerCommand));

            var end = await coordinator.EndsAsync(Token);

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
            await runner.StartedAsync("round[0].work");
            await runner.StartedAsync("round[1].work");
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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
            await runner.StartedAsync("gate");
            coordinator.RequestPause("command");
            runner.Fail("gate", "a leg failed");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal("owed", harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("gate"))!.Failure);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 step failed and was passed over: gate", end.Summary);
            Assert.Equal(["after"], next.Started);
        }

        Assert.Equal("passedOver", harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("gate"))!.Failure);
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
        var watched = new Watched(failing.Starts, records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, failing, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.WaitingOn.Contains("q1"));
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal("q1", harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build+2"))!.Question);

        // The resume goes on beside the question - the build the stop stopped runs again - and raises nothing of the
        // ending that waits on it.
        var (_, _, beside) = Records("r1", temp.Path, definition);

        using (beside)
        {
            var next = new Runner();
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: beside).EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(["q1"], end.OpenQuestions.Select(question => question.Id));
            Assert.Equal(["side"], next.Started);
        }

        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "accept", null, out _, FlowService.AnswerCommand));

            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("q1", coordinator.Instances["build+2"].HandledBy);
        }

        Assert.Equal(["q1"], harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Select(question => question.Id));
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
            await runner.StartedAsync("fix");

            // The crash, while the handler runs.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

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
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, failing, new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        var (_, _, answering) = Records("r1", temp.Path, definition);

        using (answering)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: answering);

            Assert.True(coordinator.TryAnswer("q1", "fail", null, out _, FlowService.AnswerCommand));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal([new FlowHandlerState("fix", "passed")], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build+2"))!.Handlers);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Empty(next.Started);
        }

        Assert.Equal(["q1"], harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Select(question => question.Id));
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
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "work.gate", Failure: FlowFailure.TakenByGroup }));

            // The crash, with the group's other member still running.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(["work"], end.Failed);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["work.slow"].State);
            Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["after"].State);
        }
    }

    /// <summary>
    /// A group that fails after a failure elsewhere had ended the run starts nothing more, in that session or the next: what the run's end
    /// left of it for the next session, and what a failure of its own blocked, never runs, and it ends failed, as where its own failure came
    /// first - in the engine that goes on and in one that takes the run up alike. Red where the cause the run's end gave a step stays as its
    /// group fails (FlowCoordinator.FailGroup): the next session starts it in a group that is over, or waits for it for ever.
    /// </summary>
    /// <param name="blocked">Whether what is left of the group depends on a step whose failure ended the run, rather than on one at work as another's did.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AGroupThatFailsOnceTheRunIsEnding_NeverRunsWhatTheEndHadLeftOfIt(bool blocked, bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                onFailure: continue
                steps:
                  - name: verify
                    type: orient
                    onFailure: stop
                  - name: close
                    type: orient
                    dependsOn: [verify]
                  - name: beside
                    type: orient
              - name: broke
                type: orient
                onFailure: stop
            """);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        var runner = new Runner();
        _ = runner
            .On("broke", run => run.Attempt == 1 && !blocked ? broken : passed)
            .OnAsync("verify", async (run, over) =>
            {
                if (run.Attempt == 1 && !blocked)
                {
                    await Left().WaitAsync(over);
                }

                return run.Attempt == 1 && blocked ? broken : passed;
            })
            .OnAsync("beside", async (_, over) =>
            {
                await Left().WaitAsync(over);
                return broken;
            });
        watched = new Watched(runner.Starts, records);
        FlowCoordinator engine;

        using (records)
        {
            engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            Assert.Equal(FlowRunStatus.Failed, (await engine.EndsAsync(Token)).Status);

            if (!resumed)
            {
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        if (resumed)
        {
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        Assert.Equal((FlowInstanceState.Failed, FlowInstanceState.NotRun), (engine.Instances["work"].State, engine.Instances["work.close"].State));
        Assert.DoesNotContain("work.close", runner.Started);

        // The step left is NotRun, by the run's end or by the failure it depends on, while the others of its group are at work.
        RunWait<bool> Left() => watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "work.close", State: FlowInstanceState.NotRun }));
    }

    /// <summary>
    /// A handler raised by an ending that came once its group had failed runs in it, whether the session that raised it, the next of the same
    /// engine, or one that takes the run up from its records starts it. Red where a session that reads the group back fails it anew over
    /// all it holds (FlowCoordinator.FailGroup), or where a member declared earlier that fails after the handler was raised takes all
    /// the group holds by then: the handler never runs.
    /// </summary>
    /// <param name="paused">Whether a pause kept the handler from starting, rather than a failure that ended the run.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    /// <param name="again">Whether a member declared before the one that failed the group fails once the handler was raised.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task AHandlerRaisedOnceItsGroupHadFailed_RunsInTheNextSession(bool paused, bool resumed, bool again)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                onFailure: continue
                steps:
                  - name: early
                    type: orient
                  - name: beside
                    type: orient
                  - name: verify
                    type: orient
                  - name: heal
                    type: orient
                    on: {step: verify, outcome: failure}
              - name: broke
                type: orient
                onFailure: stop
            """);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        FlowCoordinator engine = null!;
        var runner = new Runner();
        _ = runner
            .OnAsync("early", async (_, over) =>
            {
                if (again)
                {
                    await Failed("work.verify").WaitAsync(over);
                }

                return again ? broken : passed;
            })
            .On("beside", _ => broken)
            .OnAsync("broke", async (run, over) =>
            {
                await Failed("work.beside").WaitAsync(over);
                return run.Attempt == 1 && !paused ? broken : passed;
            })
            .OnAsync("verify", async (_, over) =>
            {
                await Failed(paused ? "work.beside" : "broke").WaitAsync(over);

                if (paused)
                {
                    engine.RequestPause("interrupt");
                }

                return broken;
            });
        watched = new Watched(runner.Starts, records);

        using (records)
        {
            engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            Assert.Equal(paused ? FlowRunStatus.Paused : FlowRunStatus.Failed, (await engine.EndsAsync(Token)).Status);
            Assert.DoesNotContain("work.heal", runner.Started);

            if (!resumed)
            {
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        if (resumed)
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: taken);
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        Assert.Equal((FlowInstanceState.Failed, FlowInstanceState.Done), (engine.Instances["work"].State, engine.Instances["work.heal"].State));

        RunWait<bool> Failed(string step) => watched.SeenAsync(snapshot => snapshot.Steps.Any(one => one.Instance == step && one.State == FlowInstanceState.Failed));
    }

    /// <summary>
    /// A handler the recovery put right once its group had failed is raised again and runs in the next session, whichever engine drives that,
    /// though the ending it answers came before the group failed. Red where a session that reads the group back tells what was raised since by
    /// when that ending came: the handler never runs.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlerRaisedAgainOnceItsGroupHadFailed_RunsInTheNextSession(bool resumed)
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
              - name: work
                onFailure: continue
                steps:
                  - name: beside
                    type: orient
                  - name: verify
                    type: orient
                  - name: heal
                    type: orient
                    on: {step: verify, outcome: failure}
                    onFailure: recover
              - name: broke
                type: orient
                onFailure: stop
            """);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        FlowCoordinator engine = null!;
        var runner = new Runner();
        _ = runner
            .On("verify", _ => broken)
            .On("heal", run => run.Visit == 1 ? broken : passed)
            .OnAsync("mend", async (_, over) =>
            {
                await Seen("broke", FlowInstanceState.Failed).WaitAsync(over);
                return passed;
            })
            .OnAsync("beside", async (_, over) =>
            {
                await Seen("work.recover.mend", FlowInstanceState.Running).WaitAsync(over);
                return broken;
            })
            .OnAsync("broke", async (run, over) =>
            {
                if (run.Attempt > 1)
                {
                    return passed;
                }

                await Seen("work.beside", FlowInstanceState.Failed).WaitAsync(over);
                return broken;
            });
        watched = new Watched(runner.Starts, records);

        using (records)
        {
            engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            Assert.Equal(FlowRunStatus.Failed, (await engine.EndsAsync(Token)).Status);
            Assert.DoesNotContain("work.heal+2", runner.Started);

            if (!resumed)
            {
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        if (resumed)
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: taken);
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        Assert.Equal((FlowInstanceState.Failed, FlowInstanceState.Done), (engine.Instances["work"].State, engine.Instances["work.heal+2"].State));

        RunWait<bool> Seen(string step, FlowInstanceState state) => watched.SeenAsync(snapshot => snapshot.Steps.Any(one => one.Instance == step && one.State == state));
    }

    /// <summary>
    /// A step that depends on a check and on its handler runs once the handler has put the check right, though the run ended, over a failure
    /// elsewhere, while the handler - raised again once the recovery had put it right - still waited for room: the session that goes on puts the
    /// handler back and has the step wait for it again. Red where what the stop left is weighed before the handler is put back: the step stands
    /// written off for a failure that is handled since, and its group ends done without it, which nothing says.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    /// <param name="stopsAgain">Whether the next session ends over the same failure too, once the handler ended.</param>
    /// <param name="cut">
    /// Whether the process that takes the run up first ends as its records say the handler put back and the step written off still, as those of a
    /// release that weighed the step before the handler was put back say it while the group is open: the session after draws the step.
    /// </param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task AStepThatWaitsForAHandlerTheRunsEndLeft_RunsOnceThatHasPutTheCheckRight(bool resumed, bool stopsAgain, bool cut)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: work
                steps:
                  - name: verify
                    type: orient
                  - name: heal
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    on: {step: verify, outcome: failure}
                    onFailure: recover
                  - name: close
                    type: orient
                    dependsOn: [verify, heal]
                  - name: closed
                    type: orient
                    dependsOn: [close]
              - name: healed
                type: orient
              - name: long
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [healed]
              - name: fails
                onFailure: stop
                steps:
                  - name: broke
                    type: orient
            """);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        FlowCoordinator engine = null!;
        var runner = new Runner();
        _ = runner
            .On("verify", _ => broken)
            .On("heal", run => run.Visit == 1 ? broken : passed)
            .OnAsync("healed", async (_, over) =>
            {
                await Seen("work.heal", FlowInstanceState.Failed).WaitAsync(over);
                return passed;
            })
            .OnAsync("mend", async (_, over) =>
            {
                await Seen("long", FlowInstanceState.Running).WaitAsync(over);
                return passed;
            })
            .OnAsync("long", async (_, over) =>
            {
                await Seen("fails.broke", FlowInstanceState.Failed).WaitAsync(over);
                return passed;
            })
            .OnAsync("broke", async (run, over) =>
            {
                if (run.Attempt == 1)
                {
                    await Seen("work.heal+2", FlowInstanceState.NotStarted).WaitAsync(over);
                    return broken;
                }

                if (run.Attempt == 2 && stopsAgain)
                {
                    await Seen("work.heal+2", FlowInstanceState.Running).WaitAsync(over);
                    return broken;
                }

                return passed;
            });
        watched = new Watched(runner.Starts, records);

        using (records)
        {
            engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            Assert.Equal(FlowRunStatus.Failed, (await engine.EndsAsync(Token)).Status);
            Assert.DoesNotContain("work.heal+2", runner.Started);

            // The group that ended the run did as the pass went on, so the stop made the handler NotRun before it drew the step that depends on it.
            Assert.Equal(
                (FlowNotRunCause.RunEnded, FlowNotRunCause.DependencyFailed),
                (engine.Instances["work.heal+2"].NotRunCause, engine.Instances["work.close"].NotRunCause));

            if (!resumed)
            {
                await GoneOnAsync();
            }
        }

        if (cut)
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                var ends = new CrashingRecords(taken, _ => false, picksStep: (instance, to) => instance == "work.heal+2" && to == nameof(FlowInstanceState.NotStarted));
                watched = new Watched(runner.Starts, ends);
                _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched).EndsAsync(Token);
                Assert.True(ends.Ended, "the process ended where the test put its end");
            }

            var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.NotStarted), nameof(FlowNotRunCause.DependencyFailed)), (left["work.heal+2"].State, left["work.close"].NotRunCause));
        }

        if (resumed)
        {
            for (var sessions = stopsAgain ? 2 : 1; sessions > 0; sessions--)
            {
                var (_, _, taken) = Records("r1", temp.Path, definition);

                using (taken)
                {
                    watched = new Watched(runner.Starts, taken);
                    engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched);
                    Assert.Equal(sessions == 2 ? FlowRunStatus.Failed : FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
                }
            }
        }

        Assert.Equal(
            (FlowInstanceState.Done, FlowInstanceState.Done, FlowInstanceState.Done, FlowInstanceState.Done),
            (engine.Instances["work"].State, engine.Instances["work.heal+2"].State, engine.Instances["work.close"].State, engine.Instances["work.closed"].State));

        async Task GoneOnAsync()
        {
            if (stopsAgain)
            {
                Assert.Equal(FlowRunStatus.Failed, (await engine.EndsAsync(Token)).Status);
            }

            Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
        }

        RunWait<bool> Seen(string step, FlowInstanceState state) => watched.SeenAsync(snapshot => snapshot.Steps.Any(one => one.Instance == step && one.State == state));
    }

    /// <summary>
    /// A handler the run's end left before it started, put back by the session that goes on, decides its own handlers as any ending does: done, it
    /// passes them by; failed, the next one mends it; and a step that depends on the last of them runs. Red where what the stop left those
    /// handlers stands as the handler is put back: nothing draws them again, so their group never ends, or ends done without that step.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    /// <param name="mends">Which of the chain of handlers puts it right, from 1: each before it fails.</param>
    /// <param name="cut">Whether the process that takes the run up first ends as its records say the handler put back, and those of it as the stop left them still.</param>
    [Theory]
    [InlineData(false, 1, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, 1, true)]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(true, 2, true)]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    public async Task AHandlerTheRunsEndLeft_DecidesItsOwnHandlersOnceItIsPutBack(bool resumed, int mends, bool cut)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            steps:
              - name: work
                steps:
                  - name: verify
                    type: orient
                  - name: heal
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    on: {step: verify, outcome: failure}
                  - name: heal2
                    type: orient
                    on: {step: heal, outcome: failure}
                  - name: heal3
                    type: orient
                    on: {step: heal2, outcome: failure}
                  - name: close
                    type: orient
                    dependsOn: [heal3]
              - name: long
                type: reason
                prompt: work.md
                outputs: work.json
              - name: fails
                onFailure: stop
                steps:
                  - name: broke
                    type: orient
            """);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        FlowCoordinator engine = null!;
        var runner = new Runner();
        _ = runner
            .OnAsync("verify", async (_, over) =>
            {
                await Seen("long", FlowInstanceState.Running).WaitAsync(over);
                return broken;
            })
            .On("heal", _ => mends == 1 ? passed : broken)
            .On("heal2", _ => mends == 2 ? passed : broken)
            .On("heal3", _ => passed)
            .OnAsync("long", async (_, over) =>
            {
                await Seen("fails.broke", FlowInstanceState.Failed).WaitAsync(over);
                return passed;
            })
            .OnAsync("broke", async (run, over) =>
            {
                if (run.Attempt == 1)
                {
                    await Seen("work.heal", FlowInstanceState.NotStarted).WaitAsync(over);
                    return broken;
                }

                return passed;
            });
        watched = new Watched(runner.Starts, records);

        using (records)
        {
            engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            Assert.Equal(FlowRunStatus.Failed, (await engine.EndsAsync(Token)).Status);
            Assert.DoesNotContain("work.heal", runner.Started);
            Assert.Equal(
                (FlowNotRunCause.RunEnded, FlowNotRunCause.RunEnded, FlowNotRunCause.RunEnded, FlowNotRunCause.DependencyFailed),
                (engine.Instances["work.heal"].NotRunCause, engine.Instances["work.heal2"].NotRunCause, engine.Instances["work.heal3"].NotRunCause, engine.Instances["work.close"].NotRunCause));

            if (!resumed)
            {
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        if (cut)
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                var ends = new CrashingRecords(taken, _ => false, picksStep: (instance, to) => instance == "work.heal" && to == nameof(FlowInstanceState.NotStarted));
                watched = new Watched(runner.Starts, ends);
                _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched).EndsAsync(Token);
                Assert.True(ends.Ended, "the process ended where the test put its end");
            }

            var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.NotStarted), nameof(FlowNotRunCause.RunEnded)), (left["work.heal"].State, left["work.heal2"].NotRunCause));
        }

        if (resumed)
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                watched = new Watched(runner.Starts, taken);
                engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: watched);
                Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            }
        }

        Assert.Equal(
            (FlowInstanceState.Done, FlowInstanceState.Done, Ends(1), Ends(2), Ends(3)),
            (engine.Instances["work"].State, engine.Instances["work.close"].State, engine.Instances["work.heal"].State, engine.Instances["work.heal2"].State, engine.Instances["work.heal3"].State));

        FlowInstanceState Ends(int handler) => handler == mends ? FlowInstanceState.Done : handler < mends ? FlowInstanceState.Failed : FlowInstanceState.Skipped;

        RunWait<bool> Seen(string step, FlowInstanceState state) => watched.SeenAsync(snapshot => snapshot.Steps.Any(one => one.Instance == step && one.State == state));
    }

    /// <summary>
    /// Records that say a handler passed by, and hold its place as the run's end left it - as a release up to 0.7.2 leaves them once it has put
    /// back and run the handler before it - hold their group open for no session after: the one that takes them up draws the handler passed by, and
    /// what depends on it runs. Red where that place is left standing: nothing draws the handler, and the run never ends done.
    /// </summary>
    [Fact]
    public async Task AHandlerPassedByInAPlaceTheRunsEndLeft_IsDrawnPassedByAtTheTakeUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: verify
                    type: orient
                  - name: heal
                    type: orient
                    on: {step: verify, outcome: failure}
                  - name: heal2
                    type: orient
                    on: {step: heal, outcome: failure}
                  - name: heal3
                    type: orient
                    on: {step: heal2, outcome: failure}
                  - name: close
                    type: orient
                    dependsOn: [heal3]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        _ = runner.On("verify", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));

        using (records)
        {
            var ends = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "work.close" && to == nameof(FlowInstanceState.Running));
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: ends).EndsAsync(Token);
            Assert.True(ends.Ended, "the process ended where the test put its end");
        }

        var store = harness.OrchestrationStore;
        var flow = store.ReadFlow(layout)!;
        var ids = store.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance).Zip(flow.Steps).ToDictionary(step => step.First, step => step.Second, StringComparer.Ordinal);
        Assert.Equal((nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Skipped)), (ids["work.heal"].State, ids["work.heal2"].State));
        Assert.Equal(["passed"], ids["work.heal"].Handlers!.Select(handler => handler.State));
        var left = new[] { ids["work.heal2"].Instance, ids["work.heal3"].Instance };
        FlowStepRecord LeftByTheStop(FlowStepRecord step) => !left.Contains(step.Instance) ? step
            : step with { State = nameof(FlowInstanceState.NotRun), SkippedBecause = null, NotRunCause = nameof(FlowNotRunCause.RunEnded), NotRunBecause = "the run ended before it" };

        foreach (var (file, own) in OwnRecords(harness, layout).ToList())
        {
            store.WriteStepRecord(file, LeftByTheStop(own));
        }

        store.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(LeftByTheStop)] });
        var (_, _, taken) = Records("r1", temp.Path, definition);

        using (taken)
        {
            var engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: taken);
            Assert.Equal((FlowNotRunCause.RunEnded, FlowNotRunCause.RunEnded), (engine.Instances["work.heal2"].NotRunCause, engine.Instances["work.heal3"].NotRunCause));
            Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
            Assert.Equal(
                (FlowInstanceState.Skipped, FlowInstanceState.Skipped, FlowInstanceState.Done),
                (engine.Instances["work.heal2"].State, engine.Instances["work.heal3"].State, engine.Instances["work.close"].State));
        }
    }

    /// <summary>
    /// No group ends done, nor does the run, over a step written off for a dependency that blocks it no more, whatever left it so: it is drawn
    /// again as its group would end - or as the run would, before the always steps - with each written off behind it. The step is written off here
    /// by hand, for what put its dependency right takes it back itself wherever the engine is known to; red where the end asks nothing.
    /// </summary>
    /// <param name="around">What the steps are in: how its declaration goes on, a line each; empty for the run itself.</param>
    [Theory]
    [InlineData("")]
    [InlineData("name: work")]
    [InlineData("name: work\nrepeat: {until: 'first.ok ?? false', maxIterations: 1}")]
    [InlineData("name: work\nforEach: 'list.items'\ndependsOn: [list]")]
    public async Task AStepWrittenOffForWhatBlocksItNoMore_IsDrawnAgainBeforeWhatItIsInEnds(string around)
    {
        const string Steps = """
            - name: first
              type: orient
            - name: close
              type: reason
              prompt: work.md
              outputs: work.json
              dependsOn: [first]
            - name: closed
              type: orient
              dependsOn: [close]
            """;
        const string Beside = """
            - name: list
              type: orient
            - name: long
              type: reason
              prompt: work.md
              outputs: work.json
            - name: beside
              type: orient
            - name: last
              type: orient
              always: true
            """;
        static string Under(string text, int by) => string.Join('\n', text.Split('\n').Select(line => new string(' ', by) + line));
        var inside = around.Length == 0 ? Under(Steps, 2) : $"  - {Under(around, 4).TrimStart()}\n    steps:\n{Under(Steps, 6)}";
        var definition = Parse($"name: flow\nmaxReasoningAgents: 1\nsteps:\n{inside}\n{Under(Beside, 2)}\n");
        using var temp = new TempDirectory();
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (_, _, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        FlowCoordinator engine = null!;
        FlowInstance? writtenOff = null;
        var runner = new Runner();
        _ = runner
            .On("list", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(new JsonObject { ["name"] = "one" }) }))
            .On("close", _ => passed)
            .On("closed", _ => passed)
            .On("last", _ => passed)
            .OnAsync("first", async (_, over) =>
            {
                await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "long" && step.State == FlowInstanceState.Running)).WaitAsync(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true });
            })
            .OnAsync("beside", async (_, over) =>
            {
                // Its end begins the pass the step is written off at.
                await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance.EndsWith("close", StringComparison.Ordinal) && step.State == FlowInstanceState.NotStarted)).WaitAsync(over);
                return passed;
            })
            .OnAsync("long", async (_, over) =>
            {
                // It holds the one place of an agent until both stand written off, the second by the schedule, over the first.
                await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance.EndsWith("closed", StringComparison.Ordinal) && step.State == FlowInstanceState.NotRun)).WaitAsync(over);
                return passed;
            });
        watched = new Watched(runner.Starts, records);

        using (records)
        {
            engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched, scheduled: (turn, _) =>
            {
                if (turn.Kind is FlowTurnKind.Pass && writtenOff is null && engine.Instances.Values.FirstOrDefault(step => step is { Step.Name: "close", State: FlowInstanceState.NotStarted }) is { } waits)
                {
                    writtenOff = waits;
                    (waits.State, waits.NotRunCause, waits.NotRunBecause) = (FlowInstanceState.NotRun, FlowNotRunCause.DependencyFailed, "a step it depends on failed");
                }
            });
            Assert.Equal(FlowRunStatus.Done, (await engine.EndsAsync(Token)).Status);
        }

        Assert.NotNull(writtenOff);
        Assert.All(engine.Instances.Values, step => Assert.Equal((step.Spelling, FlowInstanceState.Done), (step.Spelling, step.State)));
        Assert.Equal(["close", "closed", "last"], runner.Started.Select(step => step.Split('.')[^1]).SkipWhile(step => step != "close"));
    }

    /// <summary>
    /// The same where what the run's end left is a second attempt of the handler: a process that ended while the handler ran, and as a failure
    /// elsewhere was still to be decided, leaves the next session to end the run over that before the handler runs again. The one after
    /// has the step wait for it, and runs it. Red as where the handler was raised again.
    /// </summary>
    [Fact]
    public async Task AStepThatWaitsForAHandlersSecondAttemptTheRunsEndLeft_RunsOnceThatHasPutTheCheckRight()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: verify
                    type: orient
                  - name: heal
                    type: orient
                    on: {step: verify, outcome: failure}
                  - name: close
                    type: orient
                    dependsOn: [verify, heal]
              - name: fails
                onFailure: stop
                steps:
                  - name: broke
                    type: orient
            """);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        Watched watched = null!;
        var runner = new Runner();
        _ = runner
            .On("verify", _ => broken)
            .OnAsync("heal", async (run, over) =>
            {
                if (run.Attempt == 1)
                {
                    await Seen("fails.broke", FlowInstanceState.Failed).WaitAsync(over);
                }

                return passed;
            })
            .OnAsync("broke", async (run, over) =>
            {
                if (run.Attempt == 1)
                {
                    await Seen("work.heal", FlowInstanceState.Running).WaitAsync(over);
                    return broken;
                }

                return passed;
            });
        var cut = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "fails.broke" && to == nameof(FlowInstanceState.Failed));
        watched = new Watched(runner.Starts, cut);

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).EndsAsync(Token);
            Assert.True(cut.Ended, "the process ended where the test put its end");
        }

        FlowCoordinator engine = null!;

        foreach (var ends in new[] { FlowRunStatus.Failed, FlowRunStatus.Done })
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                engine = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: taken);
                Assert.Equal(ends, (await engine.EndsAsync(Token)).Status);
                Assert.Equal(ends == FlowRunStatus.Failed ? 1 : 2, runner.Started.Count(started => started == "work.heal"));

                if (ends == FlowRunStatus.Failed)
                {
                    Assert.Equal(
                        (FlowNotRunCause.RunEnded, FlowNotRunCause.DependencyFailed),
                        (engine.Instances["work.heal"].NotRunCause, engine.Instances["work.close"].NotRunCause));
                }
            }
        }

        Assert.Equal(
            (FlowInstanceState.Done, FlowInstanceState.Done, FlowInstanceState.Done),
            (engine.Instances["work"].State, engine.Instances["work.heal"].State, engine.Instances["work.close"].State));

        RunWait<bool> Seen(string step, FlowInstanceState state) => watched.SeenAsync(snapshot => snapshot.Steps.Any(one => one.Instance == step && one.State == state));
    }

    /// <summary>
    /// A person's <c>fail</c> at one member's handler bound and another member's failure, both taken by their group, the
    /// other member declared first so its failure decides the group's code: the group ends with the question that ended the
    /// one still - whether the answer came before the other's failure or after it, and where a crash came before the group
    /// ended, so the resume fails it again from its members' records in the order the run made them - so the run ended for
    /// good, and the session that takes it up runs nothing. Red where the question goes with the code: the group ends
    /// without it, the resume runs the group again as a new visit, and the person's <c>fail</c> is undone.
    /// </summary>
    /// <param name="order">Which came first, and whether a crash cut the session off before the group ended.</param>
    [Theory]
    [InlineData("the answer first")]
    [InlineData("the other failure first")]
    [InlineData("a crash before the group ends")]
    public async Task AFailAnsweredAtOneMembersBound_BesideAnEarlierDeclaredMembersFailure_EndsTheGroupForGood(string order)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                onFailure: stop
                steps:
                  - name: first
                    type: build
                  - name: beside
                    type: orient
                  - name: again
                    type: orient
                    on: {step: beside, outcome: failure}
                    maxVisits: 1
                    then: beside
                  - name: slow
                    type: orient
              - name: later
                type: orient
                dependsOn: [work]
            """);

        // The slow member reads the tree, so it runs beside the first's build, which holds the tree to run in: in flight as
        // the others end, never waiting for the build's claim and drawn never run when the group fails.
        var runner = new Runner()
            .On("beside", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .Hold("first")
            .Hold("slow");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Question == "q1"));
            RunWait<bool> Taken() => watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "work.first", Failure: FlowFailure.TakenByGroup }));

            if (order == "the other failure first")
            {
                runner.Fail("first", "it broke first");
                await Taken();
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync("q1", "fail")));
            }
            else
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync("q1", "fail")));
                runner.Fail("first", "it broke first");
                await Taken();
            }

            if (order != "a crash before the group ends")
            {
                runner.Complete("slow");
                var ended = await coordinator.Ends(session);
                var work = coordinator.Instances["work"];

                Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: work"), (ended.Status, ended.Summary));

                // The code is the earlier-declared member's, the question the other's: each kept apart from the other.
                Assert.Equal(
                    (FlowInstanceState.Failed, (FlowFailure?)FlowFailure.EndedRun, (int?)HarnessExit.CommandFailed, "it broke first", "visitBound"),
                    (work.State, work.Failure, work.Exit, work.Error, work.EndedByQuestion));
            }

            // Else the crash, with the group's last member still running.
        }

        if (order == "a crash before the group ends")
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                var resumed = new Runner();
                var coordinator = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: taken);
                var ended = await coordinator.EndsAsync(Token);
                var work = coordinator.Instances["work"];

                Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: work"), (ended.Status, ended.Summary));
                Assert.Equal(["work.slow"], resumed.Started);
                Assert.Equal(
                    (FlowInstanceState.Failed, (FlowFailure?)FlowFailure.EndedRun, (int?)HarnessExit.CommandFailed, "it broke first", "visitBound"),
                    (work.State, work.Failure, work.Exit, work.Error, work.EndedByQuestion));
            }
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new Runner();
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: work"), (end.Status, end.Summary));
            Assert.Empty(next.Started);
        }
    }

    /// <summary>
    /// A block that took its member's failure and was skipped by a person's answer to it had taken that failure, so the group
    /// around it, still open, took none: a session that takes the run up leaves it open, and the run ends done as the rest of it
    /// does. Red where the resume reads such a block as one that took nothing (<c>FlowCoordinator.TakingUntil</c>): the failure
    /// is handed to the group around it, which fails over what the person skipped.
    /// </summary>
    [Fact]
    public async Task ABlockSkippedOverTheFailureItTook_FailsNoGroupAroundIt_AtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: outer
                steps:
                  - name: work
                    onFailure: pause
                    skippable: true
                    steps:
                      - name: gate
                        type: orient
                  - name: slow
                    type: orient
                    dependsOn: [work]
            """);
        var runner = new Runner()
            .On("gate", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .Hold("slow");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "skip", out var refused), refused);
            _ = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "outer.slow", State: FlowInstanceState.Running }));

            // The crash, with the group around the block open over its other member.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                (FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup, FlowInstanceState.Skipped, FlowInstanceState.Done),
                (coordinator.Instances["outer.work.gate"].State, coordinator.Instances["outer.work.gate"].Failure, coordinator.Instances["outer.work"].State, coordinator.Instances["outer"].State));
        }
    }

    /// <summary>
    /// An always member of a block that is not always runs after its block's ending, in the always phase, which begins once
    /// nothing else runs - here while the group around that block stands open over its other member's question - so its
    /// failure is handed past that block to the one around it, still open: a crash before that group ends - an always step
    /// of the run's still running - leaves the member's record saying a group took it, and the resume fails the group that
    /// took it - the outer one, once, with the member's code and words, as the question is answered - never the block that
    /// had ended done before the member ran. Red where the resume reads the member's own group: that block is ended, so
    /// nothing fails, and the run ends done over the failure.
    /// </summary>
    [Fact]
    public async Task AnAlwaysMembersFailureHandedPastItsEndedBlock_FailsTheGroupThatTookIt_AfterACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: outer
                steps:
                  - name: work
                    steps:
                      - name: gate
                        type: orient
                      - name: tidy
                        type: orient
                        always: true
                  - name: slow
                    type: pause
                    question: go on?
                    options: [stay, go]
              - name: after
                type: orient
                dependsOn: [outer]
              - name: keep
                type: build
                always: true
            """);
        var runner = new Runner()
            .On("tidy", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .Hold("keep");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "outer.work.tidy", Failure: FlowFailure.TakenByGroup }));

            // The crash, with the outer group open over its other member's question and the run's always step still running.
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.True(coordinator.TryAnswer("q1", "go", out var none), none);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(["outer"], end.Failed);
            Assert.Equal(
                (FlowInstanceState.Failed, (int?)HarnessExit.CommandFailed, "it broke"),
                (coordinator.Instances["outer"].State, coordinator.Instances["outer"].Exit, coordinator.Instances["outer"].Error));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["outer.work"].State);
            Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup), (coordinator.Instances["outer.work.tidy"].State, coordinator.Instances["outer.work.tidy"].Failure));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["outer.slow"].State);
            Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["after"].State);

            // Once: the group that took the failure is failed by the resume alone, never visited again.
            Assert.DoesNotContain("outer+2", coordinator.Instances.Keys);
        }

        Assert.Contains(
            "a resume reads the member's record so: it fails the block still open that took the failure (`FlowCoordinator.TakerOf`), never the one that had ended",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An always member of a block runs after its block's ending, and here after the group around that block had ended
    /// failed too - a member of that group failed, and its handler took that failure - so its own failure is handed past
    /// both to the group around them, still open over its other member's question: a crash before that group ends leaves
    /// the member's record saying a group took it, and the resume fails the one that took it - the outer one, once, with
    /// the member's code and words, as the question is answered - never the group that had ended failed before the
    /// member's failure came, which stays as its handler left it. Red
    /// where any group around that ended failed is read as the one that took it: that group is ended, so nothing fails,
    /// and the run ends done over the failure.
    /// </summary>
    [Fact]
    public async Task AnAlwaysMembersFailureHandedPastAGroupThatHadFailedBefore_FailsTheGroupThatTookIt_AfterACrash()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashAfterAnAlwaysMembersFailureHandedPastAGroupThatHadFailedAsync(temp.Path);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            Assert.True(coordinator.TryAnswer("q1", "go", out var none), none);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Equal(["outer"], end.Failed);
            Assert.Equal(
                (FlowInstanceState.Failed, (int?)HarnessExit.CommandFailed, "it broke"),
                (coordinator.Instances["outer"].State, coordinator.Instances["outer"].Exit, coordinator.Instances["outer"].Error));
            Assert.Equal((FlowInstanceState.Failed, "mend"), (coordinator.Instances["outer.mid"].State, coordinator.Instances["outer.mid"].HandledBy));
            Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup), (coordinator.Instances["outer.mid.work.tidy"].State, coordinator.Instances["outer.mid.work.tidy"].Failure));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["outer.slow"].State);
            Assert.Equal(FlowInstanceState.NotRun, coordinator.Instances["after"].State);

            // Once: the group that took the failure is failed by the resume alone, never visited again.
            Assert.DoesNotContain("outer+2", coordinator.Instances.Keys);
        }

        Assert.Contains(
            "a block around it that ended failed before the failure came took none of it, and the one that took it is the first still open, or that ended after it came (`FlowCoordinator.TakingUntil`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A group that ended failed whose record keeps no place of its ending in the run's order is one only a release older than
    /// 0.7.0 wrote: the take-up refuses the run (13), naming it and the group, before anything is written - never guessing
    /// which failures that group took. Red where the take-up reads such a record by a path of its own
    /// (FlowStepRecord.OnlyOlderReleasesWrote).
    /// </summary>
    [Fact]
    public async Task AGroupWhoseRecordKeepsNoPlaceInTheOrderOfEndings_IsRefusedByTheTakeUp()
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition) = await CrashAfterAnAlwaysMembersFailureHandedPastAGroupThatHadFailedAsync(temp.Path);
        Assert.Equal(2, EarlierRelease.Unwritten(layout, "outer.mid", "endedIn"));

        var refused = Assert.Throws<HarnessException>(() => TakeUp(harness, layout, definition));

        Assert.Equal(
            (HarnessExit.Refused, "run 'r1' cannot be read: 'outer.mid', a group that ended whose record keeps no place of its ending in the run's order, was written by a release older than 0.7.2, and this build reads no record in a shape only such a release wrote; "
                + "run-orchestrator flow starts a new run of it. Nothing of run 'r1' was changed."),
            (refused.ExitCode, refused.Message));
        Assert.Contains(
            "A block that ended failed or stopped whose record keeps no place of its ending in that order is one only a release older than 0.7.0 wrote, and the take-up refuses the run, 13, naming it.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs a flow whose group <c>outer.mid</c> ends failed - its member <c>bad</c> failed, and its handler <c>mend</c> took
    /// that failure - before the always member <c>tidy</c> of its block <c>work</c> fails in the always phase, which begins
    /// once nothing else runs, so that failure is handed past both to <c>outer</c>, still open over the question of
    /// <c>slow</c>, which is asked as <c>q1</c>; and crashes there, before <c>outer</c> ends, with the run's always step
    /// <c>keep</c> still running.
    /// </summary>
    /// <param name="directory">Where the run is kept.</param>
    /// <returns>What the run's records are read by, and its definition.</returns>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, WorkflowDefinition Definition)> CrashAfterAnAlwaysMembersFailureHandedPastAGroupThatHadFailedAsync(string directory)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: outer
                steps:
                  - name: mid
                    steps:
                      - name: work
                        steps:
                          - name: gate
                            type: orient
                          - name: tidy
                            type: orient
                            always: true
                      - name: bad
                        type: orient
                  - name: mend
                    type: orient
                    on:
                      step: mid
                      outcome: failure
                  - name: slow
                    type: pause
                    question: go on?
                    options: [stay, go]
              - name: after
                type: orient
                dependsOn: [outer]
              - name: keep
                type: build
                always: true
            """);
        var runner = new Runner()
            .On("bad", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed first"))
            .On("tidy", run => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"))
            .Hold("keep");
        var (harness, layout, records) = Records("r1", directory, definition);
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token);

            // The group around the block has ended failed, its handler's work done, before the always phase begins: only
            // then does the always member run, and fail.
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "outer.mid.work.tidy", Failure: FlowFailure.TakenByGroup }));

            // The crash, with the outer group open over its other member's question and the run's always step still running.
        }

        return (harness, layout, definition);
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
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var session = coordinator.RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Redirects is { Count: 2 });
            coordinator.RequestPause("command");
            runner.Complete("round.member");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(["mendone", "mendtwo"], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects!.Select(redirect => redirect.Handler));

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["round+2.member", "tail+2"], next.Started);
        }

        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects);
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
        var watched = new Watched(runner.Starts, records);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).RunAsync(Token);
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "making", DrawnIn: not null }));
            runner.Complete("second");
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "late", DrawnIn: not null }));

            // The crash, the making and the reader drawn after it both waiting on the claim the first reader holds.
        }

        var making = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("making"))!.DrawnIn;
        var late = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("late"))!.DrawnIn;

        Assert.True(making < late, $"the making was drawn in {making}, the reader in {late}");

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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

            Assert.Equal(FlowRunStatus.Failed, (await TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        Assert.Equal([issue], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.AgentStepRecordFile("a1", "think"))!.IssuesOwed);

        var held = new Runner().Hold("triage");
        var (_, _, raising) = Records("r1", temp.Path, definition);

        using (raising)
        {
            _ = TestAdvice.Coordinator(definition, held, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: raising).RunAsync(Token);
            await held.StartedAsync("triage");

            // The crash, while the owed triage runs.
        }

        Assert.Null(harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.OwnStepRecordFile("think"))!.IssuesOwed);
        Assert.Equal(issue, harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.OwnStepRecordFile("triage"))!.Issue);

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
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token)).Status);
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
            end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records).EndsAsync(Token);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(nameof(OutcomeCause.LockHeld), harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("holding"))!.Cause);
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

            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched).EndsAsync(Token)).Status);
        }

        Assert.Equal(["a broken test"], atTheEnd!.Select(issue => issue.Title));

        // The crash, between the triage's record and the run's file of issues, written after it in the same change.
        File.WriteAllText(layout.PreExistingIssuesFile, none);

        for (var resume = 0; resume < 2; resume++)
        {
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token)).Status);
            }

            var listed = harness.OrchestrationStore.ReadSpeltPreExistingIssues(layout)!.Issues;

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
        using var crashed = new TempDirectory();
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
        var (crashedHarness, crashedLayout, crashedRecords) = Records("r1", crashed.Path, definition);

        // The process ends right after the write of the triage's end: the recovery it asks for is never raised.
        using (crashedRecords)
        {
            var crashing = new CrashingRecords(crashedRecords, _ => false, picksStep: (instance, to) => instance == "triage" && to == nameof(FlowInstanceState.Done));
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: crashing).EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        Assert.Equal(nameof(FlowInstanceState.Done), crashedHarness.OrchestrationStore.ReadSpeltStepRecord(crashedLayout, crashedLayout.AgentStepRecordFile("a2", "triage"))!.State);
        Assert.Null(crashedHarness.OrchestrationStore.ReadSpeltFlow(crashedLayout)!.Steps.FirstOrDefault(step => step.Instance == "recover"));

        var next = new Runner();
        var (_, _, again) = Records("r1", crashed.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(crashedHarness, crashedLayout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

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
            await runner.StartedAsync("recover+2.mend");

            // The crash, while the recovery's first visit for the second failure runs.
        }

        Assert.Equal(1, harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("recover+2"))!.Visit);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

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
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("build", (run, cancellationToken) => run.Visit switch
        {
            <= 10 => Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red")),
            _ => never.Hand(cancellationToken),
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("build+11");

            // The crash, while the eleventh visit runs.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("attempt", (run, cancellationToken) => run.Iteration switch
        {
            <= 10 => Task.FromResult(FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"ok": false}"""))),
            _ => never.Hand(cancellationToken),
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("rounds#11.attempt");

            // The crash, while the eleventh iteration runs.
        }

        var next = new Runner().On("attempt", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"ok": true}""")));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("verify", run => run.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red") : FlowStepResult.Ended(passed: true, 0))
            .OnAsync("attempt", (run, cancellationToken) => run.Spelling == "rounds#1.attempt"
                ? Task.FromResult(FlowStepResult.Ended(passed: true, 0, output: ok))
                : never.Hand(cancellationToken));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).RunAsync(Token);
            await runner.StartedAsync("rounds+2#1.attempt");

            // The crash, while the loop's second visit runs its first iteration.
        }

        var next = new Runner()
            .On("attempt", run => FlowStepResult.Ended(passed: true, 0, output: ok))
            .On("verify", run => FlowStepResult.Ended(passed: true, 0));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["rounds+2#1.attempt", "verify+2"], next.Started);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["rounds+2"].State);
        }
    }

    /// <summary>
    /// A block that failed holds the records of its members, and they are taken up in its scope: the failure its member
    /// handed it ended the run, and the resume goes on in that visit where it stood - the member that failed runs again as
    /// a new attempt, and the one that finished stands, never run again.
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

            Assert.Equal(FlowRunStatus.Failed, (await TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records).EndsAsync(Token)).Status);
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["work.gate"], next.Started);
            Assert.Equal((FlowInstanceState.Done, (FlowFailure?)null, 2), (coordinator.Instances["work.gate"].State, coordinator.Instances["work.gate"].Failure, coordinator.Instances["work.gate"].Attempt));
            Assert.DoesNotContain("work+2", coordinator.Instances.Keys);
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
            var first = await coordinator.EndsAsync(Token);
            var asked = Assert.Single(coordinator.OpenQuestions);

            Assert.Equal((FlowRunStatus.Paused, "runBudget"), (first.Status, asked.Kind));

            // An answer offered between sessions, then a turn a runner that outlived its attempt reports with no cost.
            var offered = coordinator.OfferAnswerAsync(asked.Id, "yes");
            kept!.Used(new FlowTurnSpend(new AgentUsage(10, 0, 0, 0, 0, 0), null, Uncounted: "a late turn came with no cost"));
            written.Clear();

            var second = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowHandedOver.Taken, (await offered.WaitAsync(Bound, Token)).How);
            Assert.Equal(FlowRunStatus.Paused, second.Status);
            Assert.Equal(["q1 runBudget answered yes", "q2 runBudget open "], coordinator.Questions.Select(question => $"{question.Id} {question.Kind} {question.State} {string.Join("/", question.Given.Select(given => given.Answer))}"));
        }

        // The session's first write, held at its start, keeps the run as it stood then: no reserve met past the grant it holds.
        Assert.Equal((500L, "no price for the first turn", (int?)0, 0), (written[0].Spent.Tokens, written[0].Spent.Uncounted, written[0].Spent.ReserveMetAt, written[0].BudgetGranted));

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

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
            end = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: state, records: records).EndsAsync(Token);
        }

        var (events, _) = SpeltRun.ReadEvents(layout);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal("failed; the session ended with steps that never ended: after", end.Summary);
        Assert.Equal(nameof(FlowRunStatus.Failed), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Status);
        Assert.Equal(("sessionEnded", nameof(FlowRunStatus.Failed), end.Summary), (events[^1].Kind, events[^1].To, events[^1].Detail));
    }

    /// <summary>
    /// A crash at every cut point of the coordinator's writes - after each record it hands its records, whole - leaves
    /// records a resume goes on from as the run would have gone on: a failure a handler takes and sends back, one passed
    /// over, a limit the configuration answers more once, and what depends on them. Whichever write was the last, the
    /// resume ends the run done, every step where the run uncut left it, the configured answer given once. The limit's handoff
    /// is one of those orders: the write that says it (<see cref="FlowChangeKind.Handoff"/>) puts its file on the disk before
    /// what the attempt made is written to the step's own record (<see cref="IFlowRecords.StepAnswered"/>), which names that
    /// file, and before its question - so no cut leaves a record naming a handoff that is not there. Red where the record is
    /// written first: the resume after that write refuses the run.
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
                _ = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: cut).EndsAsync(Token);
            }

            if (writes == int.MaxValue)
            {
                return (null!,harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, cut.Made);
            }

            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                var end = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token);
                return (end, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, cut.Made);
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
                end = await TestAdvice.Coordinator(definition, Scripted(first: true), new RunnerFacts(), records: cut).EndsAsync(Token);
            }

            // The run uncut says what its one session started as none, for only a resume's starts are looked at.
            IReadOnlyList<string> started = [];

            if (writes != int.MaxValue)
            {
                var (_, _, again) = Records("r1", temp.Path, definition);
                var resumed = Scripted();

                using (again)
                {
                    end = await TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token);
                }

                started = resumed.Started;
            }

            return (Standing(end, started, harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions), cut.Made, cut.Marked ?? 0);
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

        // The reserve met on disk and nothing after it, the resume asking; then a yes answered and recorded: the run goes on
        // to its end and asks nothing more.
        using var crashed = new TempDirectory();

        Assert.Equal(Asked, (await RunCutAsync(crashed, uncut.Met)).Standing);

        var (harness, layout, records) = Records("r1", crashed.Path, definition);
        var granted = Scripted();
        FlowSessionEnd end;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, granted, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: records);

            Assert.True(coordinator.TryAnswer("q1", "yes", null, out var problem, FlowService.AnswerCommand), problem);
            end = await coordinator.EndsAsync(Token);
        }

        Assert.Equal("Done | started think, after | q1 runBudget answered yes", Standing(end, granted.Started, harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions));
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
            await first.StartedAsync("fix#1.commit");

            // The crash, with the commit running and revise's done standing.
        }

        var next = new Runner().On("revise", run => FlowStepResult.Ended(passed: true, 0, output: new JsonObject { ["done"] = true }));
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);
            var end = await coordinator.EndsAsync(Token);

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
            var end = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records).EndsAsync(Token);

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

            var end = await coordinator.EndsAsync(Token);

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
                var end = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: records).EndsAsync(Token);
                uncut = Standing(end, store.OrchestrationStore.ReadSpeltFlow(place)!.Steps, store.OrchestrationStore.ReadSpeltQuestions(place)?.Questions ?? []);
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
                _ = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: counting).EndsAsync(Token);
            }

            written = counting.Marked ?? throw new InvalidOperationException($"no write held the decision '{decided}'");
        }

        using var crashed = new TempDirectory();
        var (harness, layout, cutRecords) = Records("r1", crashed.Path, definition);

        using (cutRecords)
        {
            // The run again, its records cut right after the decision's write: what followed it never reached the disk.
            _ = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), records: new Cut(cutRecords, written)).EndsAsync(Token);
        }

        Assert.Equal(decided, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "fix#1").Decided?.To);

        var next = Scripted();
        var (_, _, again) = Records("r1", crashed.Path, definition);

        using (again)
        {
            var end = await TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again).EndsAsync(Token);

            // The resume made what followed from the decision, and nothing the decision held started.
            Assert.Equal(uncut, Standing(end, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []));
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
        var definition = Resolved(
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
            path => path == "flow/pipeline/pipeline.yml" ? pipeline : null);
        var first = new Runner().Hold("first");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), records: records, workflowFile: (_, _) => "the first session's");
            _ = coordinator.RunAsync(Token);
            await first.StartedAsync("items.first");

            // The crash, with the use's first step running on the inputs its with filled.
        }

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The text the with reads changed since: the use's steps still read what the first session filled.
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again, workflowFile: (_, _) => "changed since");
            var end = await coordinator.EndsAsync(Token);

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
            var watched = new Watched(runner.Starts, records);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: watched);
            var running = coordinator.RunAsync(Token);

            // The take-in is raised as the recovery sends the check back, and waits: the long step holds the agent's tree.
            await watched.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.take-in")).WaitAsync(Token);
            coordinator.RequestPause("command");
            runner.Complete("long");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(running)).Status);
        }

        Assert.DoesNotContain("recover.take-in", runner.Started);
        Assert.DoesNotContain("check+2", runner.Started);

        var next = new Runner();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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

                Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, Failing(), new RunnerFacts(), records: cut).EndsAsync(Token)).Status);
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
                _ = await TestAdvice.Coordinator(definition, Failing(), new RunnerFacts(), records: new Cut(records, cutAt)).EndsAsync(Token);
            }

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;

            Assert.Equal(cutAt == raisedAt, steps.Any(step => step.Instance == "recover.take-in"));

            var next = new Runner();
            var (_, _, again) = Records("r1", crashed.Path, definition);

            using (again)
            {
                var coordinator = TestAdvice.Coordinator(definition, next, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

                Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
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
    private sealed class Cut(IFlowRecords inner, int writes, Func<FlowChangeKind, FlowSnapshot, bool>? marks = null) : RecordsOver(inner)
    {
        private int _made;

        /// <summary>How many writes the run handed its records, cut or not.</summary>
        public int Made => _made;

        /// <summary>The number of the first write whose change and snapshot hold what <c>marks</c> looks for; null where none did.</summary>
        public int? Marked { get; private set; }

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            var made = Interlocked.Increment(ref _made);

            if (Marked is null && marks?.Invoke(kind, snapshot.Said()) == true)
            {
                Marked = made;
            }

            if (made <= writes)
            {
                base.Write(kind, snapshot, instance, from, to, attempt, detail);
            }
        }

        public override void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                base.StepAnswered(snapshot, instance, asking);
            }
        }

        public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                base.Question(questions, refused);
            }
        }

        public override void Updates(FlowUpdatesFile updates)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                base.Updates(updates);
            }
        }

        public override void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, bool beganSchema1, IReadOnlyList<string> unknownsSaid)
        {
            if (Interlocked.Increment(ref _made) <= writes)
            {
                base.AffectedTests(ids, entries, beganSchema1, unknownsSaid);
            }
        }

        public override void Flush()
        {
            if (Volatile.Read(ref _made) <= writes)
            {
                base.Flush();
            }
        }

        public override void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
        {
            if (Volatile.Read(ref _made) < writes)
            {
                base.Stand(standing, leftSought);
            }
        }

        public override void Unstand()
        {
            if (Volatile.Read(ref _made) < writes)
            {
                base.Unstand();
            }
        }

        public override (FlowTake? Taken, Exception? Unremoved) Hand(RunOwner engine)
            => Volatile.Read(ref _made) < writes ? base.Hand(engine) : (null, null);
    }

    /// <summary>
    /// The run's records, each change written through and kept with whether its snapshot says the engine is starting, and the
    /// first end of a pass told: the start ends no pass, so the first is the loop's first wait.
    /// </summary>
    private sealed class PassWatched(IFlowRecords inner) : RecordsOver(inner)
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

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            lock (_written)
            {
                _written.Add((kind, snapshot.Starting));
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }

        public override void Flush()
        {
            base.Flush();
            _ = Flushed.TrySetResult();
        }
    }

    /// <summary>
    /// The run's records, each change written through and kept with what its snapshot says of the engine - then told to the
    /// test (<see cref="AfterAWrite"/>) - and each standing a start takes written through and kept with the run's state as it
    /// left it.
    /// </summary>
    /// <param name="inner">The records written through.</param>
    /// <param name="read">Reads the run's state; null where the test keeps none.</param>
    private sealed class Standings(IFlowRecords inner, Func<FlowFile?>? read = null) : RecordsOver(inner)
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

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            lock (_written)
            {
                _written.Add((kind, snapshot.Starting, snapshot.StoppingSince, snapshot.Pause));
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            AfterAWrite?.Invoke(kind, snapshot.Starting);
        }

        /// <summary>What is done once a standing is written through; nothing where null.</summary>
        public Action? AfterAStanding { get; set; }

        public override void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
        {
            base.Stand(standing, leftSought);

            if (read?.Invoke() is { } flow)
            {
                lock (_written)
                {
                    _stood.Add((_written.Count, flow));
                }
            }

            AfterAStanding?.Invoke();
        }

        /// <summary>What is done once a poll's take is made through, from inside the take; nothing where null.</summary>
        public Action? WithinATake { get; init; }

        public override (FlowTake? Taken, Exception? Unremoved) Hand(RunOwner engine)
        {
            var took = base.Hand(engine);
            WithinATake?.Invoke();
            return took;
        }

        /// <summary>What is done once a standing is put back through, from inside the putting back.</summary>
        public Action? AfterPuttingBack { get; set; }

        public override void Unstand()
        {
            base.Unstand();
            AfterPuttingBack?.Invoke();
        }
    }

    /// <summary>
    /// A session's start whose first standing meets a place part way - the run's state told of it, the run's questions not -
    /// takes it back as any later standing of a start that never goes on is: the state says of the engine what the session
    /// before left it saying, never a pause begun that never was, and the place is what ends the session.
    /// </summary>
    [Fact]
    public async Task AStartsFirstStandingThatMeetsAPlacePartWay_IsTakenBackFromTheRunsState()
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
            var store = harness.OrchestrationStore;
            var kept = new Standings(records);
            var engine = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: kept, runName: "r1");

            Assert.Equal(FlowRunStatus.Paused, (await engine.EndsAsync(Token)).Status);

            var before = store.ReadFlowState(layout)!;
            var untold = new UntoldPathException(layout.QuestionsFile, layout.Directory, UntoldPast.Why);
            FlowState? stood = null;

            // Asked between two sessions, the pause stands on nothing until the next one's start takes it: its first standing.
            engine.RequestPause("command");
            kept.AfterAStanding = () =>
            {
                stood = store.ReadFlowState(layout);
                throw untold;
            };

            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await engine.EndsAsync(Token));
            var after = store.ReadFlowState(layout)!;

            Assert.Same(untold, KnownCauses.Meaning(raised).Untold);
            Assert.Equal(("command", (FlowPauseRecord?)null), (stood?.Pause?.Cause, before.Pause));
            Assert.Equal((before.Status, before.StoppingSince, before.Pause, before.Starting), (after.Status, after.StoppingSince, after.Pause, after.Starting));
        }
    }

    /// <summary>
    /// A start refused, whose standing cannot be put back past a place - or for a defect - is raised as its refusal, that
    /// beside it: the refusal's code and words first, a defect staying one with both said. And the session's way out is run
    /// whole: an answer left unread as the standing is put back is handed back cancelled, never left waiting.
    /// </summary>
    /// <param name="defect">Whether the putting back raises a defect; else a refusal carrying a place.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedStart_WhoseStandingCannotBePutBack_IsRaisedAsTheRefusal_WhatWasMetBesideIt_ItsWayOutWhole(bool defect)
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
            Assert.Equal(FlowRunStatus.Paused, (await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), records: records, runName: "r1").EndsAsync(Token)).Status);
        }

        var untold = new UntoldPathException(layout.FlowFile, layout.Directory, UntoldPast.Why);
        Exception met = defect ? new InvalidOperationException("a defect of the records") : KnownCauses.Refusal(untold);
        var refusal = "nothing of this run can run until the question of step 'holding' is answered; answer-orchestrator answers it";
        Task<FlowWeighed>? offered = null;
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            FlowCoordinator resumed = null!;
            var kept = new Standings(again)
            {
                // An answer comes in as the standing is put back: the loop never reads it.
                AfterPuttingBack = () =>
                {
                    offered = resumed.OfferAnswerAsync("q1", "go");
                    throw met;
                },
            };
            resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: kept, runName: "r1");
            resumed.RequestPause("command");

            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await resumed.EndsAsync(Token));
            var beside = KnownCauses.KeptBeside(raised);

            Assert.Equal((HarnessExit.Refused, refusal), (Assert.IsType<HarnessException>(beside?.End).ExitCode, beside!.End.Message));
            Assert.Same(met, beside.Met);
            Assert.Equal((defect, defect ? null : untold), (KnownCauses.Meaning(raised).Defect, KnownCauses.Meaning(raised).Untold));

            if (!defect)
            {
                Assert.Equal((HarnessExit.Refused, true), (Assert.IsType<HarnessException>(raised).ExitCode, raised.Message.StartsWith(refusal, StringComparison.Ordinal)));
            }
        }

        Assert.NotNull(offered);
        Assert.True(offered.IsCanceled);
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

    /// <summary>The run's records, written through, save that writing what a start stands on meets <paramref name="met"/>, as a place on the way to the run's state would.</summary>
    /// <param name="inner">The records written through.</param>
    /// <param name="met">What the write of a standing raises.</param>
    /// <param name="meets">Which standing's write raises it; every one where none is given, and the others are written through.</param>
    private sealed class StandingMeets(IFlowRecords inner, Exception met, Func<FlowStartsStanding, bool>? meets = null) : RecordsOver(inner)
    {
        public override void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
        {
            if (meets is not null && !meets(standing))
            {
                base.Stand(standing, leftSought);
                return;
            }

            throw met;
        }
    }

    /// <summary>The run's records, each change shown to the test before it is written through - which may fail it there.</summary>
    private sealed class Intercepted(IFlowRecords inner, Action<FlowChangeKind, string?, string?, FlowSnapshot> before) : RecordsOver(inner)
    {
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            before(kind, snapshot.Said(instance), to, snapshot.Said());
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>The run's records, each change written through, and then one record of the run read as a crash right after that write would leave it.</summary>
    /// <param name="inner">The records written through.</param>
    /// <param name="read">Reads the record looked at from the disk; null where the run's records hold none.</param>
    private sealed class ReadAtEachWrite(IFlowRecords inner, Func<FlowStepRecord?> read) : RecordsOver(inner)
    {
        private readonly List<FlowStepRecord?> _seen = [];

        /// <summary>The record as each write left it, in the order of the writes.</summary>
        public List<FlowStepRecord?> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            lock (_seen)
            {
                _seen.Add(read());
            }
        }
    }

    /// <summary>The run's records, watched: each change is written through, and a test waits on the change it times.</summary>
    /// <param name="starts">The starts of the run's runner, which hold each wait (<see cref="Runner.Starts"/>).</param>
    /// <param name="inner">The records written through.</param>
    private sealed class Watched(StepStarts starts, IFlowRecords inner) : RecordsOver(inner)
    {
        private readonly List<(Func<FlowSnapshot, bool> Holds, TaskCompletionSource<bool> Seen)> _waits = [];
        private readonly List<FlowSnapshot> _written = [];

        /// <summary>The last snapshot written.</summary>
        public FlowSnapshot Last
        {
            get
            {
                lock (_waits)
                {
                    return _written[^1];
                }
            }
        }

        /// <summary>
        /// Completes once a change is written - or has been - whose snapshot <paramref name="holds"/> says, held by the starts
        /// of the run's runner (<see cref="StepStarts"/>).
        /// </summary>
        /// <param name="holds">What the snapshot holds.</param>
        /// <param name="said">What the snapshot holds, as the call spelt it.</param>
        public RunWait<bool> SeenAsync(Func<FlowSnapshot, bool> holds, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(holds))] string said = "")
        {
            var seen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_waits)
            {
                if (_written.Any(holds))
                {
                    seen.TrySetResult(true);
                }
                else
                {
                    _waits.Add((holds, seen));
                }
            }

            return starts.Written(seen.Task, said);
        }

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            snapshot = snapshot.Said();

            lock (_waits)
            {
                _written.Add(snapshot);

                foreach (var (holds, seen) in _waits.Where(wait => wait.Holds(snapshot)))
                {
                    seen.TrySetResult(true);
                }
            }
        }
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
        identity.CurrentSystem.Returns(harness.Identity.CurrentSystem);
        identity.IsAlive(Arg.Any<int>(), Arg.Any<string?>()).Returns(true);

        var refused = Assert.Throws<HarnessException>(() => new FlowRunOwner(harness.OrchestrationStore, identity).Claim(layout));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("owned by a live engine", refused.Message, StringComparison.Ordinal);

        // A dead one: reclaimed and said.
        identity.IsAlive(Arg.Any<int>(), Arg.Any<string?>()).Returns(false);
        identity.CurrentId.Returns(99);
        identity.Current.Returns((string?)"stamp");
        var reclaimed = new FlowRunOwner(harness.OrchestrationStore, identity).Claim(layout);

        Assert.Equal($"the owner recorded for run 'r1' (process {held.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)}) has gone; it was reclaimed", reclaimed.Said);
        Assert.Equal(99, harness.OrchestrationStore.ReadOwner(layout)!.ProcessId);

        new FlowRunOwner(harness.OrchestrationStore, identity).Release(layout);

        Assert.Null(harness.OrchestrationStore.ReadOwner(layout));
    }

    /// <summary>A runner that answers each step as its test scripted it, holding open the steps the test wants to time.</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>>> _asyncScripts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _asking = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in order.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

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

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once in <paramref name="session"/>, driven on another thread, failing as soon as it ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance, Task session)
            => _starts.WaitAsync(instance, session);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        /// <summary>Completes once the runner has been asked for <paramref name="attempt"/> of <paramref name="instance"/>, failing as <see cref="StartedAsync(string)"/> does.</summary>
        public RunWait<string> StartedAsync(string instance, int attempt)
            => _starts.WaitAsync(AttemptOf(instance, attempt));

        /// <summary>The name a start of <paramref name="attempt"/> of <paramref name="instance"/> is waited on by.</summary>
        private static string AttemptOf(string instance, int attempt)
            => $"{instance}@{attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run and may hold it on a task of its own.</summary>
        public Runner OnAsync(string step, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> script)
        {
            _asyncScripts[step] = script;
            return this;
        }

        private StepStarts.Gate<FlowStepResult> Gate(string instance)
        {
            lock (_gates)
            {
                if (!_gates.TryGetValue(instance, out var gate))
                {
                    gate = new StepStarts.Gate<FlowStepResult>(_starts);
                    _gates.Add(instance, gate);
                }

                return gate;
            }
        }

        /// <summary>The gate a run is held on, of its instance or else of its step, as it stands; null where neither is held.</summary>
        private StepStarts.Gate<FlowStepResult>? HeldOn(FlowStepRun run)
        {
            lock (_gates)
            {
                return _gates.GetValueOrDefault(run.Spelling) ?? _gates.GetValueOrDefault(run.Step.Name);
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
            var held = _asyncScripts.GetValueOrDefault(run.Step.Name);
            var asking = _asking.Contains(run.Step.Name);
            var script = _scripts.GetValueOrDefault(run.Step.Name);
            var gate = HeldOn(run);

            lock (_starts)
            {
                Started.Add(run.Spelling);
                Items.Add((run.Spelling, run.Item));
                Issues.Add((run.Spelling, run.Issue?.Title));
                Answers[$"{run.Spelling}@{run.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)}"] = run.Answers;
                Given[run.Attempt] = run.Handoff;

                if (run.Step.Name == "work")
                {
                    ItemsWorked.Add(run.Item.AsTemplateText());
                }

                _starts.Made(run.Spelling, AttemptOf(run.Spelling, run.Attempt));
            }

            if (held is not null)
            {
                return held(run, cancellationToken);
            }

            if (asking)
            {
                return Task.FromResult(FlowStepResult.AtLimit("turns"));
            }

            if (script is not null)
            {
                return Task.FromResult(script(run));
            }

            if (gate is not null)
            {
                return HeldAsync(gate, run, cancellationToken);
            }

            return Task.FromResult(FlowStepResult.Ended(passed: true, 0));
        }

        /// <summary>A held step's answer: its gate's, or - for a reason step the engine asks for its handoff - the attempt ended by the turn its client answers.</summary>
        private static Task<FlowStepResult> HeldAsync(StepStarts.Gate<FlowStepResult> gate, FlowStepRun run, CancellationToken cancellationToken)
            => gate.HandAsync(run.Telling?.Handoff, _ => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true }, cancellationToken);

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (_handoffs)
            {
                return Task.FromResult(_handoffs.TryGetValue(run.Step.Name, out var account) ? account : null);
            }
        }
    }

    /// <summary>The facts every run of these tests asks of its runners.</summary>
    /// <param name="writing">The runners that write the tree they work in.</param>
    private sealed class RunnerFacts(params string[] writing) : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => writing.Contains(runner, StringComparer.Ordinal);
    }
}
