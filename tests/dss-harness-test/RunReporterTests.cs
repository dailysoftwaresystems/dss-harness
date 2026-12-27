using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The run's reporter: one reason step that only reads, run by the reason step's own runner over the engine's facts,
/// its reads narrowed to the run's directory and nowhere else. Neither ask command writes anything under the run but
/// its own <c>asks/</c> record or takes a lock; its cost is the person's, never the run's; where no model words the
/// facts the status still answers with them, and the person's question is refused with the code of why.
/// </summary>
public sealed class RunReporterTests
{
    private const string Workflow = "flow";

    /// <summary>
    /// What one asking was answered with holds an answer or a reason, never both: worded, it holds no reason and no code;
    /// unworded, no answer and a code that never says it passed - each made by its one factory from the reporter's spend,
    /// what the run cost and the model that served it read from that spend by their one owner (FlowAskedCost), and said
    /// only where a launch of it began: a spend whose turns were counted with no launch begun says no model and no cost.
    /// Red where a worded answer keeps a reason or a code (FlowReported.Worded), an unworded one an answer or a passing
    /// code (FlowReported.Unworded), or a model or a cost is said without a launch begun (FlowAskedCost).
    /// </summary>
    [Fact]
    public async Task WhatAnAskingWasAnsweredWith_HoldsAnAnswerOrAReason_NeverBoth()
    {
        var providers = AnalyzeReportTests.PricedProviders();
        var turn = new AgentUsage(InputTokens: 100_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var spend = await AnalyzeReportTests.BegunAsync(providers, "m");
        var unbegun = new AgentRunSpend(providers, "m");

        await spend.EmitAsync(new UsageReported(turn, turn));
        await unbegun.EmitAsync(new UsageReported(turn, turn));

        var worded = FlowReported.Worded("the words", spend);
        var unworded = FlowReported.Unworded("no key", HarnessExit.Refused, spend);
        var neverBegun = FlowReported.Unworded("stopped before its launch", HarnessExit.Cancelled, unbegun);

        Assert.Equal<(string?, string?, int?, string?, double?, long?)>(("the words", null, null, "m", 0.5, 100_000), (worded.Answer, worded.WhyNot, worded.ExitCode, worded.Model, worded.Cost.Usd, worded.Cost.Tokens));
        Assert.Equal<(string?, string?, int?, string?, double?, long?, string?)>(
            (null, "no key", HarnessExit.Refused, "m", 0.5, 100_000, null),
            (unworded.Answer, unworded.WhyNot, unworded.ExitCode, unworded.Model, unworded.Cost.Usd, unworded.Cost.Tokens, unworded.Cost.Uncounted));
        Assert.Equal<(bool, string?, double?, long?)>((false, null, null, null), (neverBegun.Cost.Ran, neverBegun.Model, neverBegun.Cost.Usd, neverBegun.Cost.Tokens));
        Assert.Null(neverBegun.Cost.Spent);
        Assert.Throws<ArgumentOutOfRangeException>(() => FlowReported.Unworded("it passed", HarnessExit.Success, spend));
    }

    /// <summary>
    /// Every bound a test of these waits for: the same start path FlowServiceTests waits on (git spawns, the run's
    /// records) under the whole suite's load, and the same role as a deadlocked engine's end - 120 s, the suite's own
    /// "long running" threshold, for a spawn under the suite's storm has been measured taking over 30 s.
    /// </summary>
    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The agent runner as a fake, keeping every request it was asked and answering as a test says.</summary>
    private sealed class Agents : IAgentRunner
    {
        /// <summary>Every request the runner built, in order, but the run's advisor's.</summary>
        public List<AgentStepRequest> Asked { get; } = [];

        /// <summary>Every request of the run's advisor, asked of the questions the run raised, in order: kept apart, and recommending nothing.</summary>
        public List<AgentStepRequest> Advised { get; } = [];

        /// <summary>How the run answers; a completed run with no answer unless a test changes it.</summary>
        public Func<AgentStepRequest, AgentRunResult> Answer { get; set; } = _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.");

        /// <summary>The events the run says before it answers, as a client says them.</summary>
        public List<AgentEvent> Says { get; } = [];

        /// <summary>Whether the run throws once its events are said, as a client that fails after paid turns.</summary>
        public bool Throws { get; set; }

        /// <summary>Whether the run is stopped once its events are said, as a person's interrupt stops a client after paid turns.</summary>
        public bool Interrupted { get; set; }

        /// <summary>
        /// What the run does as it opens its records, before it begins - as the agent runner opens the step's stored stream
        /// before its first event: what it raises is raised there, no model asked; nothing unless a test gives it.
        /// </summary>
        public Action<AgentStepRequest>? Opens { get; set; }

        /// <summary>
        /// What the run does once begun, before its launch's session starts - as the agent runner writes the step's first
        /// message and a client makes its launch's place: what it raises is raised there, no launch begun; nothing unless a
        /// test gives it.
        /// </summary>
        public Action<AgentStepRequest>? SetsUp { get; set; }

        public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            if (step.AgentDefinition == TestAdvice.Advisor.Agent)
            {
                Advised.Add(step);
                return new AgentRunResult(AgentRunStatus.Completed);
            }

            Opens?.Invoke(step);
            Asked.Add(step);

            // Begun as the agent runner begins every run, once its records are open; its launch's session started on the
            // model the run was resolved to, as a client starts one once the run's setup is written.
            if (events is not null)
            {
                await events.EmitAsync(new RunStarted(step.Attempt));
            }

            SetsUp?.Invoke(step);

            if (events is not null)
            {
                await events.EmitAsync(new SessionStarted(step.Client ?? "fake", step.Model!, "unhashed", [], [], HandedConversation: false));
            }

            foreach (var said in Says)
            {
                await events!.EmitAsync(said);
            }

            if (Throws)
            {
                throw new InvalidOperationException("the client failed after paid turns");
            }

            if (Interrupted)
            {
                throw new OperationCanceledException("the person interrupted the run", new CancellationToken(canceled: true));
            }

            return await EndedAsync(Answer(step), events);
        }

        /// <summary>The run's answer, its end said last as the agent runner says every run's (<see cref="RunFinished"/>).</summary>
        private static async Task<AgentRunResult> EndedAsync(AgentRunResult result, IAgentEventSink? events)
        {
            if (events is not null)
            {
                await events.EmitAsync(new RunFinished(result.Status, result.Error));
            }

            return result;
        }

        public async IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var @event in One(RunAsync(step, null, cancellationToken)))
            {
                yield return @event;
            }

            static async IAsyncEnumerable<AgentEvent> One(Task<AgentRunResult> run)
            {
                _ = await run;
                yield break;
            }
        }
    }

    /// <summary>A runner whose pause step asks, and whose every other step passes.</summary>
    private sealed class AskingRunner : IFlowStepRunner
    {
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(run.Step.Type == "pause"
                ? FlowStepResult.Asking(new FlowQuestion("asked", "pause", run.Instance, "what now?", ["stay", "go"]))
                : FlowStepResult.Ended(passed: true, 0));

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>
    /// A repository with one workflow declared that names a reporter, and a run of it paused on its pause step - where
    /// <paramref name="claudeCode"/> is given, the slot naming it as the Claude Code to start and the service finding it;
    /// its launches isolated by <paramref name="isolation"/>, none needed where left out; its store's sections
    /// <paramref name="sections"/>, the machine's where left out.
    /// </summary>
    private static async Task<(HarnessFactory Harness, TempDirectory Tree, Agents Reporter, HeldFlowService Service, string Run)> PausedAsync(bool reporter = true, string? claudeCode = null, DssHarness.Core.Agents.Isolation.IAgentIsolation? isolation = null, Func<IFileSystem, IFileSystem>? files = null, IRecordSections? sections = null)
    {
        var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = sections is null ? harness.OrchestrationStore : new OrchestrationStore(harness.FileSystem, harness.Output, sections);
        var agents = DssHarness.Core.Agents.AgentProviderTemplates.Read();

        temp.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig
        {
            Workflows = [Workflow],
            Defaults = new() { AgentTier = agents.AgentTier },
            Providers = [.. agents.Providers],
            TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase),
        });
        await harness.CommitAllAsync(temp.Path, "initial", Token);
        TestAdvice.WriteWorkflow(
            temp,
            Workflow,
            "name: flow\n"
            + "steps:\n"
            + "  - name: gate\n"
            + "    type: pause\n"
            + "    question: what now?\n"
            + "    options: [stay, go]\n"
            + "  - name: build\n"
            + "    type: orient\n"
            + "    dependsOn: [gate]\n"
            + (reporter
                ? "reporter:\n  agent: reporter\n  statusPrompt: prompts/status.md\n  askPrompt: prompts/ask.md\n"
                : string.Empty));
        temp.WriteFile($".harness-config/workflows/{Workflow}/agents/reporter.md", "---\nname: reporter\ndescription: words the run's facts\nmaxTurns: 12\nmaxMinutes: 3\ncapabilities: [read]\n---\nYou word the run's facts.\n");
        temp.WriteFile($".harness-config/workflows/{Workflow}/prompts/status.md", "The facts:\n{status.facts}\nThe records:\n{status.records}\n");
        temp.WriteFile($".harness-config/workflows/{Workflow}/prompts/ask.md", "The question:\n{status.question}\nThe facts:\n{status.facts}\nThe records:\n{status.records}\n");
        OrchestrationKit.Write(temp.Path, Path.Combine(".harness-config", "workflows", ".env", "a.env"), "ZAI_API_KEY=sk-test-one\n" + (claudeCode is null ? string.Empty : $"CLAUDE_EXECUTABLE={claudeCode}\n"));
        harness.FilePermissions.ProtectSecret(Path.Combine(temp.Path, ".harness-config", "workflows", ".env", "a.env"));

        var reporterRunner = new Agents();
        var service = SaidKeys.Held(new FlowService(
            harness.ContextLoader,
            harness.Platform,
            files?.Invoke(harness.FileSystem) ?? harness.FileSystem,
            store,
            harness.Identity,
            new FlowSessions(store, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform),
            new WorkflowValidationService(harness.ContextLoader, harness.FileSystem, harness.Platform, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
            new AskingRunner(),
            harness.OrchestrationLog,
            harness.ChildSessions,
            harness.PathBudget,
            harness.Output,
            harness.GitClient,
            harness.WorktreeService,
            harness.AgentService,
            reporterRunner,
            new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform),
            isolation ?? new TestIsolation(),
            updates: claudeCode is null
                ? null
                : new DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService(
                    harness.ProcessTable,
                    harness.ProcessRunner,
                    harness.FileSystem,
                    harness.FilePermissions,
                    harness.Platform,
                    harness.Identity,
                    new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform)))
        {
            Looks = TestAdvice.Looks,
        });

        var started = await service.RunAsync(temp.Path, Workflow, run: null, inputs: null, json: false, cancellationToken: Token).WaitAsync(Bound, Token);
        Assert.Equal(FlowExit.Paused, started.ExitCode);

        return (harness, temp, reporterRunner, service, "r1");
    }

    /// <summary>Every file under the run's directory, by its path and bytes - the run's state as it stands.</summary>
    private static Dictionary<string, byte[]> Snapshot(string runDirectory)
        => Directory.EnumerateFiles(runDirectory, "*", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}asks{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(file => file, File.ReadAllBytes, StringComparer.Ordinal);

    /// <summary>
    /// The reporter words the facts, reading the run alone: its reads narrowed to the run's directory, no command, no
    /// write and no web, its answer masked, its prompt the facts and where the records are - and neither command
    /// writes anything under the run but its own <c>asks/</c> record, its cost the person's and never the run's.
    /// </summary>
    [Fact]
    public async Task TheReporterWordsTheFacts_ReadingTheRunAlone_NothingOfTheRunWritten()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var runDirectory = Path.Combine(temp.Path, ".orchestrators", run);
        var before = Snapshot(runDirectory);
        var startsIn = (Directory: (string?)null, There: false);
        reporter.Answer = step =>
        {
            startsIn = (step.Workspace.WorkingDirectory, Directory.Exists(step.Workspace.WorkingDirectory));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.");
        };

        var outcome = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", outcome.Message, StringComparison.Ordinal);
        Assert.Equal("All good.", outcome.Details!.Single(line => line == "All good."));

        // Nothing of the run was written: the run's files stand as they stood, but for the call's own asks/.
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), Snapshot(runDirectory).Keys.Order(StringComparer.Ordinal));
        Assert.All(before, file => Assert.Equal(file.Value, File.ReadAllBytes(file.Key)));

        var asked = reporter.Asked.Single();
        var asks = asked.RecordDirectory!;

        Assert.StartsWith(runDirectory, asks, StringComparison.Ordinal);
        Assert.Contains($"{Path.DirectorySeparatorChar}asks{Path.DirectorySeparatorChar}", asks, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(asks, "facts.md")), "the facts as given are kept in the call's own record");
        Assert.True(File.Exists(Path.Combine(asks, "ask.json")), "the call's own record holds ask.json");
        Assert.Contains($"record: {asks}", outcome.Details!, StringComparer.Ordinal);

        // The reporter reads the run's directory and nowhere else: no command, no write and no web, whatever its file says.
        Assert.Equal(runDirectory, asked.Ground!.ReporterRoot);
        Assert.Equal(asks, asked.RecordDirectory);
        Assert.Equal(Path.Combine(asks, OrchestratorLayout.SessionsDirectoryName), asked.SessionsDirectory);
        Assert.Equal(runDirectory, asked.Workspace.RunDirectory);

        // The reporter starts in its own work directory under the call's asks/, which is there before its client is
        // handed it: a program is never started in a directory that is not there.
        Assert.Equal((Path.Combine(asks, "work"), true), startsIn);
        Assert.Null(asked.Output);
        Assert.Equal("reporter", asked.Agent);

        // Its block says no retries, so it is tried again as the workflow's reasoning steps are: the workflow says none
        // either, and the shipped count holds.
        Assert.Equal((WorkflowDefinition.DefaultMaxRetries, (int?)null), (asked.Retries, asked.BackoffSeconds));

        var policy = new AgentPolicy(harness.FileSystem, harness.Platform, asked.Ground!);

        Assert.Null(policy.Read(Path.Combine(runDirectory, "flow.json")).Refusal());
        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(temp.Path, "file.txt"))).Rule);
        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(runDirectory, "x.md"))).Rule);
        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://example.com/x")).Rule);
    }

    /// <summary>The reporter's prompt is the facts and where the records are - and, for the person's question, the question.</summary>
    [Fact]
    public async Task TheReportersPromptIsTheFactsTheQuestionAndTheRecords()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;

        _ = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        _ = await service.AskAsync(temp.Path, run, "what did the gate ask?", json: false, Token).WaitAsync(Bound, Token);

        var status = reporter.Asked[0];
        var asked = reporter.Asked[1];

        Assert.StartsWith($"The facts:\nrun '{run}' (workflow '{Workflow}'), as of ", status.Prompt, StringComparison.Ordinal);
        Assert.Contains($"\nThe records:\n{Path.Combine(temp.Path, ".orchestrators", run)}\n", status.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("The question:", status.Prompt, StringComparison.Ordinal);
        Assert.StartsWith("The question:\nwhat did the gate ask?\nThe facts:\n", asked.Prompt, StringComparison.Ordinal);
        Assert.Contains($"\nThe records:\n{Path.Combine(temp.Path, ".orchestrators", run)}\n", asked.Prompt, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's own record in the run's directory keeps its link alone, never its name, so the reporter is given each step's
    /// key - its records' directory's name - with its name after it, as a <c>keys</c> row after the facts, in the status's
    /// prompt and the question's alike. Keys are the tool's own: what a person is shown holds none - the lines, the facts
    /// each call keeps (<c>facts.md</c>) and the facts a <c>--json</c> answer gives. Red where the facts are kept or answered
    /// with the keys row (FlowService.AskAsync's text), and where the reporter is given the facts alone (FlowReporterCall.Given).
    /// </summary>
    [Fact]
    public async Task TheReporterIsGivenEachStepsKeyWithItsName_AfterTheFacts_AndThePersonIsNot()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var gate = new FlowInstanceTree(keyed: true).Member(null, "gate", 1);
        var row = $"keys      steps/{gate} gate";

        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        var answered = await service.AskAsync(temp.Path, run, "what did the gate ask?", json: true, Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;

        Assert.Equal(2, reporter.Asked.Count);
        Assert.Contains($"\n{row}\n", reporter.Asked[0].Prompt, StringComparison.Ordinal);
        Assert.Contains($"\n{row}\n", reporter.Asked[1].Prompt, StringComparison.Ordinal);
        Assert.All(reporter.Asked, asked => Assert.DoesNotContain(gate, File.ReadAllText(Path.Combine(asked.RecordDirectory!, "facts.md")), StringComparison.Ordinal));
        Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", (string)document["facts"]!, StringComparison.Ordinal);
        Assert.DoesNotContain(gate, (string)document["facts"]!, StringComparison.Ordinal);
        Assert.DoesNotContain(status.Details!, line => line.StartsWith(FlowStatus.KeysLabel, StringComparison.Ordinal));
        Assert.DoesNotContain(gate, status.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the workflow names no reporter the status still answers with the facts, says no model worded them and why,
    /// and exits 0 - and the person's question is refused with 12, both keeping the call's own record.
    /// </summary>
    [Fact]
    public async Task WhereNoModelIsGiven_TheStatusStillAnswersWithTheFacts_AndTheQuestionIsRefused()
    {
        var (_, temp, reporter, service, run) = await PausedAsync(reporter: false);
        using var disposed = temp;

        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Equal("no model worded this: the workflow names no reporter, so no model words the run's facts", status.Details!.Single(line => line.StartsWith("no model worded this", StringComparison.Ordinal)));
        Assert.Contains("This answer cost nothing: no model worded it.", status.Details!, StringComparer.Ordinal);
        Assert.Empty(reporter.Asked);

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.ConfigInvalid, asked.ExitCode);
        Assert.StartsWith("ask-orchestrator was refused: the workflow names no reporter", asked.Message, StringComparison.Ordinal);
        Assert.True(Directory.EnumerateDirectories(Path.Combine(temp.Path, ".orchestrators", run, "asks")).Any(), "the refused call keeps its own record");
    }

    /// <summary>
    /// Why no model worded the answer of a run whose workflow names no reporter is one value: --json's whyNot says what the
    /// call's record keeps, for the status (0) and the question refused (12) alike. Red where the answer is handed no reason
    /// beside its outcome (FlowService's ask through FlowService.Answered), its whyNot null while ask.json keeps one.
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhereNoModelIsGiven_TheJsonSaysWhyNoModelWordedIt_AsTheRecordKeepsIt(bool question)
    {
        var (_, temp, reporter, service, run) = await PausedAsync(reporter: false);
        using var disposed = temp;
        const string whyNot = "the workflow names no reporter, so no model words the run's facts";

        var asked = await service.AskAsync(temp.Path, run, question ? "what is it doing?" : null, json: true, Token).WaitAsync(Bound, Token);

        var call = Assert.Single(Directory.EnumerateDirectories(Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.AsksDirectoryName)));
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(call, "ask.json")))!.AsObject();
        var document = JsonNode.Parse(Assert.Single(asked.Data))!.AsObject();

        Assert.Empty(reporter.Asked);
        Assert.Equal(
            (question ? HarnessExit.ConfigInvalid : HarnessExit.Success, whyNot, whyNot, call),
            (asked.ExitCode, (string?)record["whyNot"], (string?)document["whyNot"], (string)document["record"]!));
    }

    /// <summary>
    /// A status whose workflow names no reporter, over a run deleted once the call's record is written, names no record in
    /// its text or its <c>--json</c> document: the one look at the call's directory decides both, as for every paid call.
    /// Red where a call no model answered names its directory unlooked (FlowService.Answered through KeptCall), a record
    /// line and a document naming a directory that is gone.
    /// </summary>
    /// <param name="json">Whether the status answers in its JSON document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStatusNoModelWords_OverARunDeletedOnceItsRecordIsWritten_NamesNoRecord(bool json)
    {
        string? directory = null;
        var (_, temp, _, service, run) = await PausedAsync(reporter: false, files: inner => new AfterTheWriteOf(inner, "ask.json", () => Directory.Delete(directory!, recursive: true)));
        using var disposed = temp;
        directory = Path.Combine(temp.Path, ".orchestrators", run);

        var status = await service.AskStatusAsync(temp.Path, run, json, Token).WaitAsync(Bound, Token);

        Assert.False(Directory.Exists(directory));
        Assert.DoesNotContain(status.Details ?? [], line => line.StartsWith("record:", StringComparison.Ordinal));

        if (json)
        {
            Assert.Equal(string.Empty, (string?)JsonNode.Parse(Assert.Single(status.Data))!["record"]);
        }
    }

    /// <summary>
    /// Where the model cannot answer - the key is not there, Claude Code is missing or too old, the model failed, the
    /// account is at its limit - the person's question is refused with the code of why, and the status still answers
    /// with the facts, saying why no model worded them, and exits 0.
    /// </summary>
    [Fact]
    public async Task WhereTheModelCannotAnswer_TheAskIsRefusedWithItsCode()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;

        foreach (var (result, code) in new (AgentRunResult, int)[]
        {
            (new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing, Error: "no key"), HarnessExit.Refused),
            (new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing, Error: "no claude"), HarnessExit.ToolMissing),
            (new AgentRunResult(AgentRunStatus.Failed, Error: "it failed"), HarnessExit.CommandFailed),
            (new AgentRunResult(AgentRunStatus.RateLimited, Error: "the limit") { Limit = new AgentAccountLimit(false) }, HarnessExit.Incomplete),
        })
        {
            reporter.Answer = _ => result;

            var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);

            Assert.Equal(code, asked.ExitCode);
            Assert.StartsWith("ask-orchestrator was refused: no model worded an answer:", asked.Message, StringComparison.Ordinal);

            var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

            Assert.Equal(HarnessExit.Success, status.ExitCode);
            Assert.Contains(status.Details!, line => line.StartsWith("no model worded this:", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// An ask whose reporter's run never started - its key not there - though it was resolved to a model, says no model in
    /// its text (the cost said as nothing), in <c>ask.json</c> and in <c>--json</c> (no cost): no model was asked. Red where
    /// a run that never started names the model it was resolved to, an unknown cost on it - its end that never started
    /// leaving its beginning standing (FlowAskedCost's reading of AgentRunSpend.Began, the one gate RecordsAgentRunner's
    /// every ending reads).
    /// </summary>
    [Fact]
    public async Task AnAskWhoseReporterNeverStarted_NamesNoModel_InItsTextItsRecordAndItsDocument()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        reporter.Answer = step => new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing, Model: step.Model, Error: "no key");

        var said = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(reporter.Asked[0].RecordDirectory!, "ask.json")))!;
        var document = await service.AskAsync(temp.Path, run, "what is it doing?", json: true, Token).WaitAsync(Bound, Token);

        Assert.NotNull(reporter.Asked[0].Model);
        Assert.Equal((HarnessExit.Refused, "ask-orchestrator was refused: no model worded an answer: no key"), (said.ExitCode, said.Message));
        Assert.Contains("This answer cost nothing: no model worded it.", said.Details!);
        Assert.DoesNotContain(said.Details!, line => line.StartsWith("This answer cost an unknown amount", StringComparison.Ordinal));
        Assert.Null(record["model"]);
        Assert.Null(JsonNode.Parse(Assert.Single(document.Data))!["cost"]);
    }

    /// <summary>
    /// An ask whose reporter's run was begun but whose setup met a full disk before any launch of it began - the step's
    /// first message not written - ends in the failure's own code and words (16), naming no model in its text (the cost said
    /// as nothing), in <c>ask.json</c> or in <c>--json</c> (no cost): no model was asked. Red where the run counts as made at
    /// its runner's first event rather than once a launch of it began (FlowAskedCost's reading of AgentRunSpend.Began): an unknown
    /// cost on the model it was resolved to; or where the failure is read as a defect (RecordsAgentRunner, KnownCauses.MeaningAmong).
    /// </summary>
    [Fact]
    public async Task AnAskWhoseReportersSetupMeetsAFullDisk_NamesNoModel_InItsTextItsRecordAndItsDocument()
    {
        const string Full = "There is not enough space on the disk.";
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        reporter.SetsUp = _ => throw new IOException(Full);

        var said = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(reporter.Asked[0].RecordDirectory!, "ask.json")))!;
        var document = await service.AskAsync(temp.Path, run, "what is it doing?", json: true, Token).WaitAsync(Bound, Token);

        Assert.NotNull(reporter.Asked[0].Model);
        Assert.Equal((HarnessExit.FileFailed, $"ask-orchestrator was refused: no model worded an answer: {Full}"), (said.ExitCode, said.Message));
        Assert.Contains("This answer cost nothing: no model worded it.", said.Details!);
        Assert.DoesNotContain(said.Details!, line => line.StartsWith("This answer cost an unknown amount", StringComparison.Ordinal));
        Assert.Null(record["model"]);
        Assert.Null(JsonNode.Parse(Assert.Single(document.Data))!["cost"]);
    }

    /// <summary>
    /// An ask whose reporter is stopped before a launch of it began - before its runner is asked, as its launch's isolation
    /// is; as its runner opens its records; or once its run is begun and before its session starts, at the client's gate -
    /// ends interrupted (130) as a stopped call does, naming no model and no cost, its record named and its facts said and
    /// kept: the question refused, the status saying its facts and why no model worded them, and the <c>--json</c> answer
    /// with its record and no cost. Red where a stop before a launch began is raised past the command
    /// (RecordsAgentRunner.RunAsync), no record named and no facts said - wherever it came, its runner asked or not; or
    /// where the run counts as made before a launch of it began (FlowAskedCost's reading of AgentRunSpend.Began), a model and an
    /// unknown cost said.
    /// </summary>
    /// <param name="stop">Where the stop comes: <c>unasked</c> as the launch's isolation is asked, before its runner is; <c>opens</c> as its runner opens its records; <c>begun</c> once its run is begun (its first event said).</param>
    [Theory]
    [InlineData("unasked")]
    [InlineData("opens")]
    [InlineData("begun")]
    public async Task AnAskWhoseReporterIsStoppedBeforeItsLaunchBegan_EndsInterrupted_ItsRecordNamed_NoModelNamed(string stop)
    {
        const string Interrupted = "Interrupted before completion.";
        var records = new List<string>();
        var stopping = false;
        TestIsolation? isolation = null;

        // The isolation of a Claude Code launch is asked before the runner is, over the call's own directory: armed once the
        // run has paused, for the run's own launches asked theirs before.
        isolation = new TestIsolation((config, _) =>
        {
            if (stopping)
            {
                Stopped(isolation!.Asked[^1].LaunchDirectory);
            }

            return LaunchIsolation.Unneeded(AgentIsolationMode.Of(config));
        });
        var (_, temp, reporter, service, run) = stop == "unasked"
            ? await PausedAsync(claudeCode: await DotnetAsync(new HarnessFactory()), isolation: isolation)
            : await PausedAsync();
        using var disposed = temp;

        void Stopped(string directory)
        {
            records.Add(directory);
            throw new OperationCanceledException("the person interrupted the run", new CancellationToken(canceled: true));
        }

        switch (stop)
        {
            case "unasked":
                stopping = true;
                break;
            case "opens":
                reporter.Opens = step => Stopped(step.RecordDirectory!);
                break;
            default:
                reporter.SetsUp = step => Stopped(step.RecordDirectory!);
                break;
        }

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        var answered = await service.AskAsync(temp.Path, run, "what is it doing?", json: true, Token).WaitAsync(Bound, Token);

        Assert.Equal((HarnessExit.Cancelled, $"ask-orchestrator was refused: no model worded an answer: {Interrupted}"), (asked.ExitCode, asked.Message));
        Assert.Equal(["This answer cost nothing: no model worded it.", $"record: {records[0]}"], asked.Details!.TakeLast(2));

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(records[0], "ask.json")))!;

        Assert.Equal(((string?)null, Interrupted), ((string?)record["model"], (string?)record["whyNot"]));

        Assert.Equal(HarnessExit.Cancelled, status.ExitCode);
        Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", status.Message, StringComparison.Ordinal);
        Assert.Equal(
            [$"no model worded this: {Interrupted}", string.Empty, "This answer cost nothing: no model worded it.", $"record: {records[1]}"],
            status.Details!.SkipWhile(line => !line.StartsWith("no model worded this", StringComparison.Ordinal)));
        Assert.StartsWith($"{status.Message}\n", File.ReadAllText(Path.Combine(records[1], "facts.md")), StringComparison.Ordinal);

        var document = JsonNode.Parse(Assert.Single(answered.Data))!.AsObject();

        Assert.Equal((HarnessExit.Cancelled, records[2]), ((int)document["exitCode"]!, (string)document["record"]!));
        Assert.Null(document["cost"]);
    }

    /// <summary>
    /// The reporter's answer is masked as the run's records are: a secret the slot holds that its words repeat reaches
    /// neither the person's terminal nor the call's own record - and its ground keeps the tool's own Claude Code
    /// directory and the places the user keeps credentials in from it, whatever client it is on.
    /// </summary>
    [Fact]
    public async Task TheReportersAnswer_IsMaskedAsTheRunsRecordsAre()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        reporter.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "The key is sk-test-one.");

        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Equal($"The key is {DssHarness.Core.Runners.ActionValues.Mask}.", status.Details!.Single(line => line.StartsWith("The key is", StringComparison.Ordinal)));
        Assert.All(
            Directory.EnumerateFiles(Path.Combine(temp.Path, ".orchestrators", run, "asks"), "*", SearchOption.AllDirectories),
            file => Assert.DoesNotContain("sk-test-one", File.ReadAllText(file), StringComparison.Ordinal));
        Assert.Equal([new ClaudeTranscripts(harness.FileSystem, harness.Platform).ConfigDirectory], reporter.Asked.Single().Ground!.Hidden.ClaudeCodeDirectories);
        Assert.Contains(Path.Combine(harness.Platform.HomeDirectory, ".ssh"), reporter.Asked.Single().Ground!.Hidden.CredentialPlaces.Select(place => place.Path));
    }

    /// <summary>
    /// Where the reporter's order holds the client that starts a program, the program is found as a run's step finds it
    /// - one the slot names read for what it is, nothing installed or brought up to date - and the request carries it and
    /// the version it answered, for the client to start what was found.
    /// </summary>
    [Fact]
    public async Task TheReportersClaudeCode_IsFoundAndCarriedOnItsRequest()
    {
        var named = await DotnetAsync(new HarnessFactory());
        var (_, temp, reporter, service, run) = await PausedAsync(claudeCode: named);
        using var disposed = temp;

        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        var asked = reporter.Asked.Single();
        Assert.Equal(named, asked.Program);
        Assert.NotNull(asked.ProgramVersion);
    }

    /// <summary>
    /// The reporter's launch is isolated as a step's is, by the process it starts and never by what it is given - it only
    /// reads: on the client that starts Claude Code's process it is asked over the reporter's own ground, and where
    /// agentPolicy.isolation is required and this machine has none, the reporter words the facts all the same, its request
    /// carrying why it runs with none.
    /// </summary>
    [Fact]
    public async Task TheReportersClaudeCodeLaunch_WithNoIsolationWhereItIsRequired_WordsTheFactsSayingWhy()
    {
        var named = await DotnetAsync(new HarnessFactory());
        var isolation = TestIsolation.Unavailable("bubblewrap is not here", "install it");
        var (_, temp, reporter, service, run) = await PausedAsync(claudeCode: named, isolation: isolation);
        using var disposed = temp;

        // The run's own launches - its gate's advisor among them - asked theirs before it paused: the reporter's is the one
        // asked after.
        var before = isolation.Asked.Count;
        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Equal(
            "agentPolicy.isolation is \"required\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; install it",
            reporter.Asked.Single().Isolation!.Notice);
        Assert.Equal([AgentCapability.Read], Assert.Single(isolation.Asked.Skip(before)).Ground.Given);
    }

    /// <summary>Where this machine's dotnet is, as the system finds it: a program that answers <c>--version</c>, standing in for Claude Code.</summary>
    /// <param name="harness">The harness whose process runner asks.</param>
    internal static async Task<string> DotnetAsync(HarnessFactory harness)
    {
        var where = harness.Platform.Current == DssHarness.Core.Platform.PlatformId.Windows ? "where.exe" : "which";
        var found = await harness.ProcessRunner.RunAsync(new DssHarness.Core.Processes.ProcessRequest { FileName = where, Arguments = ["dotnet"] }, Token);

        return found.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();
    }

    /// <summary>
    /// Whatever keeps the reporter from wording the facts - its own definition not reading among them - is why no model
    /// worded them, with the code it means: the status still answers with the facts and exits 0, keeping its record,
    /// and the person's question is refused with that code.
    /// </summary>
    [Fact]
    public async Task AReporterWhoseDefinitionDoesNotRead_LeavesTheStatusAnsweringWithTheFacts()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        temp.WriteFile($".harness-config/workflows/{Workflow}/agents/reporter.md", string.Empty);
        var why = $"agents/reporter.md does not read: {string.Join("; ", AgentDefinitionParser.Parse(string.Empty, "reporter").Problems)}";

        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", status.Message, StringComparison.Ordinal);
        Assert.Equal($"no model worded this: {why}", status.Details!.Single(line => line.StartsWith("no model worded this", StringComparison.Ordinal)));
        Assert.Empty(reporter.Asked);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(temp.Path, ".orchestrators", run, "asks"), "ask.json", SearchOption.AllDirectories));

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal((HarnessExit.ConfigInvalid, $"ask-orchestrator was refused: no model worded an answer: {why}"), (asked.ExitCode, asked.Message));
    }

    /// <summary>
    /// A reporter's client that throws after paid turns keeps what it spent said and kept: the person's question is
    /// refused with why, and the cost and the model that served the turns are named in the text and in the
    /// <c>--json</c> answer - in the command's own shape, with its record named - and the call's own record holds them,
    /// where the throw lost the spend with the result it kept the engine from reading.
    /// </summary>
    [Fact]
    public async Task AReporterClientThatThrowsAfterPaidTurns_KeepsItsSpendSaidAndKept()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var turn = new AgentUsage(1, 2, 3, 4, 5, 6);
        reporter.Says.Add(new UsageReported(turn, turn));
        reporter.Throws = true;

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var answered = await service.AskAsync(temp.Path, run, "what is it doing?", json: true, Token).WaitAsync(Bound, Token);

        var served = reporter.Asked[0].Model!;
        var priced = AgentProviders.Resolve(harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");

        Assert.Equal(HarnessExit.InternalError, asked.ExitCode);
        Assert.StartsWith("ask-orchestrator was refused: no model worded an answer: Unexpected InvalidOperationException: ", asked.Message, StringComparison.Ordinal);

        var said = string.Join("\n", asked.Details!);

        Assert.Contains("This answer cost ", said, StringComparison.Ordinal);
        Assert.Contains($" ({served}, 15 tokens). It is not counted in the run's budget.", said, StringComparison.Ordinal);
        Assert.Contains($"record: {reporter.Asked[0].RecordDirectory!}", said, StringComparison.Ordinal);

        var document = JsonNode.Parse(Assert.Single(answered.Data))!.AsObject();

        Assert.Equal(HarnessExit.InternalError, (int)document["exitCode"]!);
        Assert.Equal(
            (served, AgentPrices.CostOf(priced.Provider, priced.Model, turn), turn.AllTokens),
            ((string)document["cost"]!["model"]!, (double?)document["cost"]!["usd"], (long)document["cost"]!["tokens"]!));
        Assert.Equal(reporter.Asked[1].RecordDirectory!, (string)document["record"]!);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(reporter.Asked[0].RecordDirectory!, "ask.json")))!;

        Assert.Equal((AgentPrices.CostOf(priced.Provider, priced.Model, turn), turn.AllTokens), ((double?)record["usd"]!, (long)record["tokens"]!));
    }

    /// <summary>
    /// A reporter a person interrupts after paid turns keeps what it spent said and kept, as every other run that worded
    /// nothing does: the person's question and the status both end interrupted - the status still saying its facts and
    /// why no model worded them - each naming what the reporter cost and the model that served it, the call's own
    /// record holding the spend, and the --json answer in the command's own shape with its cost and its record.
    /// </summary>
    [Fact]
    public async Task AReporterInterruptedAfterPaidTurns_EndsInterrupted_ItsSpendSaidAndKept()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var turn = new AgentUsage(1, 2, 3, 4, 5, 6);
        reporter.Says.Add(new UsageReported(turn, turn));
        reporter.Interrupted = true;

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        var answered = await service.AskAsync(temp.Path, run, "what is it doing?", json: true, Token).WaitAsync(Bound, Token);

        var served = reporter.Asked[0].Model!;
        var priced = AgentProviders.Resolve(harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");
        var usd = AgentPrices.CostOf(priced.Provider, priced.Model, turn);
        var spent = $" ({served}, 15 tokens). It is not counted in the run's budget.";

        Assert.Equal((HarnessExit.Cancelled, "ask-orchestrator was refused: no model worded an answer: Interrupted before completion."), (asked.ExitCode, asked.Message));
        Assert.Equal($"record: {reporter.Asked[0].RecordDirectory!}", asked.Details![^1]);
        Assert.StartsWith("This answer cost ", asked.Details[^2], StringComparison.Ordinal);
        Assert.EndsWith(spent, asked.Details[^2], StringComparison.Ordinal);

        var told = status.Details!;

        Assert.Equal(HarnessExit.Cancelled, status.ExitCode);
        Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", status.Message, StringComparison.Ordinal);
        Assert.Equal(
            ["no model worded this: Interrupted before completion.", string.Empty],
            told.SkipWhile(line => !line.StartsWith("no model worded this", StringComparison.Ordinal)).Take(2));
        Assert.EndsWith(spent, told[^2], StringComparison.Ordinal);
        Assert.Equal($"record: {reporter.Asked[1].RecordDirectory!}", told[^1]);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(reporter.Asked[0].RecordDirectory!, "ask.json")))!;

        Assert.Equal(
            (served, usd, turn.AllTokens, "Interrupted before completion."),
            ((string)record["model"]!, (double?)record["usd"], (long)record["tokens"]!, (string)record["whyNot"]!));

        var document = JsonNode.Parse(Assert.Single(answered.Data))!.AsObject();

        Assert.Equal(HarnessExit.Cancelled, (int)document["exitCode"]!);
        Assert.Equal((served, usd, turn.AllTokens), ((string)document["cost"]!["model"]!, (double?)document["cost"]!["usd"], (long)document["cost"]!["tokens"]!));
        Assert.Equal(reporter.Asked[2].RecordDirectory!, (string)document["record"]!);
    }

    /// <summary>
    /// A status whose command is interrupted once its reporter answered, while the engine holds the run's section, keeps the
    /// call's record whole: the wait to enter the section to write <c>ask.json</c> stands whatever stop came, as the put does
    /// - the record written once the holder lets go - for what was paid for is never lost with its record, and the answer
    /// stands. Red where that wait ends at the work's stop, the record lost and the stop raised in place of the answer.
    /// </summary>
    [Fact]
    public async Task AStatusInterruptedWhileTheEngineHoldsTheRunsSection_KeepsItsRecord_AndItsAnswerStands()
    {
        var sections = new HeldTillItsStop(new HarnessFactory().Output);
        var (_, temp, reporter, service, run) = await PausedAsync(sections: sections);
        using var disposed = temp;
        using var interrupt = new CancellationTokenSource();

        // The person's interrupt comes as the reporter answers, and the engine holds the run's section as it comes.
        reporter.Answer = _ =>
        {
            sections.Held = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.RecordFileName);
            interrupt.Cancel();
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.");
        };

        CommandOutcome status;

        using (FileHolds.StoppedBy(interrupt.Token))
        {
            status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        }

        var asks = reporter.Asked.Single().RecordDirectory!;
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(asks, "ask.json")))!;

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Contains("All good.", status.Details!);
        Assert.Contains($"record: {asks}", status.Details!);
        Assert.Equal((reporter.Asked[0].Model, (string?)null), ((string?)record["model"], (string?)record["whyNot"]));
        Assert.Contains(sections.Given, given => !given.CanBeCanceled);
    }

    /// <summary>
    /// The <c>--json</c> answer holds the facts and the answer apart, with the cost and the record - the cost counted as
    /// every agent run of the engine's is (<see cref="AgentRunSpend"/>): every token of every kind its turns used, at the
    /// configuration's prices.
    /// </summary>
    [Fact]
    public async Task TheJsonAnswerHoldsTheFactsAndTheAnswerApart()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var turn = new AgentUsage(1, 2, 3, 4, 5, 6);
        reporter.Says.Add(new UsageReported(turn, turn));
        reporter.Answer = step => new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model, Usage = new AgentUsageReport(turn, []), };

        var outcome = await service.AskStatusAsync(temp.Path, run, json: true, Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        var served = reporter.Asked.Single().Model!;
        var priced = AgentProviders.Resolve(harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");

        Assert.Equal(HarnessExit.Success, (int)document["exitCode"]!);
        Assert.True((bool)document["worded"]!);
        Assert.Equal("All good.", (string)document["answer"]!);
        Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", (string)document["facts"]!, StringComparison.Ordinal);
        Assert.Equal(
            (served, AgentPrices.CostOf(priced.Provider, priced.Model, turn), turn.AllTokens),
            ((string)document["cost"]!["model"]!, (double?)document["cost"]!["usd"], (long)document["cost"]!["tokens"]!));
        Assert.Equal(15, turn.AllTokens);
        Assert.NotNull((string)document["record"]!);
    }

    /// <summary>
    /// A reporter's turn whose cost cannot be counted - its model has no price of a kind it used - is said in the answer,
    /// its <c>--json</c> and its record as what was counted and why the rest is not known, never a cost of nothing: the
    /// same fold the run's own spend goes through.
    /// </summary>
    [Fact]
    public async Task AReportersTurnWithoutAPrice_IsSaidAsAtLeastWhatWasCounted_AndWhy()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var config = HarnessFactory.ConfigPath(temp.Path);
        var written = JsonNode.Parse(File.ReadAllText(config))!;

        foreach (var model in written["providers"]!.AsArray().SelectMany(provider => provider!["models"]!.AsArray()))
        {
            _ = model!.AsObject().Remove("priceCacheWrite");
        }

        File.WriteAllText(config, written.ToJsonString());

        var turn = new AgentUsage(1, 2, 3, 4, 5, 6);
        reporter.Says.Add(new UsageReported(turn, turn));
        reporter.Answer = step => new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model, Usage = new AgentUsageReport(turn, []), };

        var outcome = await service.AskStatusAsync(temp.Path, run, json: true, Token).WaitAsync(Bound, Token);
        var said = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        var served = reporter.Asked[0].Model!;
        var priced = AgentProviders.Resolve(harness.ConfigStore.Load(config))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");
        var why = AgentPrices.UnknownOf(priced.Provider, priced.Model, turn);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine((string)document["record"]!, "ask.json")))!;

        Assert.StartsWith("no price for ", why, StringComparison.Ordinal);
        Assert.Equal(
            (served, 0.0, 15L, why),
            ((string)document["cost"]!["model"]!, (double)document["cost"]!["usd"]!, (long)document["cost"]!["tokens"]!, (string)document["cost"]!["uncounted"]!));
        Assert.Equal((0.0, 15L, why), ((double)record["usd"]!, (long)record["tokens"]!, (string)record["uncounted"]!));
        Assert.Equal(
            $"This answer cost at least 0 USD (the rest is not known: {why}) ({served}, 15 tokens). It is not counted in the run's budget.",
            said.Details!.Single(line => line.StartsWith("This answer cost", StringComparison.Ordinal)));
    }

    /// <summary>
    /// An answer paid for stands whatever became of the run as the model worded it: over a run deleted meanwhile its record is
    /// said not kept, in a line of the answer and in the <c>--json</c> document's summary, which names no record - and no
    /// folder of the run comes back for it.
    /// </summary>
    /// <param name="json">Whether the command answers with its document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerWhoseRunIsDeletedAsTheModelWorks_Stands_ItsRecordSaidUnkept(bool json)
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var directory = Path.Combine(temp.Path, ".orchestrators", run);
        reporter.Answer = step =>
        {
            Directory.Delete(directory, recursive: true);
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model };
        };

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json, Token).WaitAsync(Bound, Token);
        var served = Assert.Single(reporter.Asked);
        var unkept = $"the answer's record '{served.RecordDirectory}' could not be kept: {OrchestrationReports.NoOrchestrator(run).TrimEnd('.')}";
        var answered = $"run '{run}' answered the question, worded by {served.Model}";

        Assert.Equal((HarnessExit.Success, json ? $"{answered}; {unkept}" : answered), (asked.ExitCode, asked.Message));
        Assert.Equal(unkept, asked.Details![^1]);
        Assert.Contains("All good.", asked.Details!);
        Assert.False(Directory.Exists(directory));

        if (json)
        {
            var document = JsonNode.Parse(Assert.Single(asked.Data))!.AsObject();
            Assert.Equal(($"{answered}; {unkept}", string.Empty, "All good."), ((string)document["summary"]!, (string)document["record"]!, (string)document["answer"]!));
        }
    }

    /// <summary>
    /// The reporter works in its call's place, made once through the run's door and held made as it works: the place stands
    /// as the model begins, and once the run is deleted no writer of the model's run makes it, or the run's folder, again -
    /// refused naming the place - while the answer it was paid for stands and is told.
    /// </summary>
    [Fact]
    public async Task AnAnswersPlace_IsMadeOnce_AndNoWriterBringsItsRunBackOnceDeleted()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var directory = Path.Combine(temp.Path, ".orchestrators", run);
        var stood = false;
        Exception? writer = null;
        reporter.Answer = step =>
        {
            stood = Directory.Exists(step.RecordDirectory);
            Directory.Delete(directory, recursive: true);
            writer = Record.Exception(() => harness.FileSystem.CreateDirectory(Path.Combine(step.RecordDirectory!, "sessions", "s1")));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model };
        };

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var served = Assert.Single(reporter.Asked);

        Assert.True(stood);
        Assert.Equal(
            $"'{served.RecordDirectory}' was removed, and is not made again, so '{Path.Combine(served.RecordDirectory!, "sessions", "s1")}' at or beneath it was not made",
            Assert.IsType<PlaceRemovedException>(writer).Message);
        Assert.Equal((HarnessExit.Success, $"run '{run}' answered the question, worded by {served.Model}"), (asked.ExitCode, asked.Message));
        Assert.Contains("All good.", asked.Details!);
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// A call whose reporter's call raises once its facts stand - here the hold of its place, made inside the door - still
    /// keeps its record: ask.json says the call ended before it answered and why, no model and no cost; the facts are never
    /// left without their record. And the call is answered as one no model worded, its record named in the text and in
    /// --json: the question refused in the raise's own code (a file failure's, 16), the status its facts and 0 - as its
    /// documents say it exits wherever its facts were written. Red where a raise past the facts' door leaves the call's record
    /// unwritten, or goes on as it came, naming no record and the status not ending 0 (FlowService's ask, its catch of what
    /// the reporter's call raised, answered through FlowService.Answered).
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    /// <param name="json">Whether the answer is one JSON document.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AnAskWhoseReporterCallRaisesOnceItsFactsStand_StillKeepsItsRecord_SayingWhy(bool question, bool json)
    {
        var (_, temp, reporter, service, run) = await PausedAsync(files: inner => new PlaceUnheld(inner));
        using var disposed = temp;
        var asks = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.AsksDirectoryName);
        var whyNot = $"the reporter's call ended before it answered: {PlaceUnheld.Why.TrimEnd('.')}";

        var asked = await service.AskAsync(temp.Path, run, question ? "what is it doing?" : null, json, Token).WaitAsync(Bound, Token);

        Assert.Empty(reporter.Asked);
        var call = Assert.Single(Directory.EnumerateDirectories(asks));
        string[] files = [.. Directory.EnumerateFiles(call).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];
        Assert.Equal(["ask.json", "facts.md"], files);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(call, "ask.json")))!.AsObject();
        Assert.Equal((question ? "what is it doing?" : null, whyNot), ((string?)record["question"], (string?)record["whyNot"]));
        Assert.Null(record["model"]);

        if (question)
        {
            Assert.Equal((HarnessExit.FileFailed, $"ask-orchestrator was refused: no model worded an answer: {whyNot}"), (asked.ExitCode, asked.Message));
        }
        else
        {
            Assert.Equal(HarnessExit.Success, asked.ExitCode);
            Assert.StartsWith($"run '{run}' (workflow '{Workflow}'), as of ", asked.Message, StringComparison.Ordinal);
        }

        if (json)
        {
            var document = JsonNode.Parse(Assert.Single(asked.Data))!.AsObject();
            Assert.Equal((asked.ExitCode, call, whyNot), ((int)document["exitCode"]!, (string)document["record"]!, (string?)document["whyNot"]));
            return;
        }

        string[] tail = question
            ? [string.Empty, "This answer cost nothing: no model worded it.", $"record: {call}"]
            : [$"no model worded this: {whyNot}", string.Empty, "This answer cost nothing: no model worded it.", $"record: {call}"];
        Assert.Equal(tail, asked.Details!.TakeLast(tail.Length));
    }

    /// <summary>
    /// A call whose reporter's call raises a defect once its facts stand is raised as it came, its record kept and named beside
    /// it all the same - a warning naming the call's directory, as every answer names its record on every exit. Red where the
    /// defect is raised naming no record (FlowService's ask, its catch of what the reporter's call raised).
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAskWhoseReporterCallRaisesADefect_IsRaisedAsItCame_ItsRecordNamedBesideIt(bool question)
    {
        const string Defect = "A defect of the reporter's call.";
        var (harness, temp, _, service, run) = await PausedAsync(files: inner => new PlaceUnheld(inner, () => new InvalidOperationException(Defect)));
        using var disposed = temp;
        var asks = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.AsksDirectoryName);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AskAsync(temp.Path, run, question ? "what is it doing?" : null, json: false, Token).WaitAsync(Bound, Token));

        Assert.Equal(Defect, raised.Message);
        var call = Assert.Single(Directory.EnumerateDirectories(asks));
        Assert.True(File.Exists(Path.Combine(call, "ask.json")));
        Assert.Equal(
            [$"{(question ? "ask-orchestrator" : "ask-orchestrator-status")}: WARN - record: {call}"],
            harness.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Contains(call, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A call memory ran out under is raised in it, 16, its record kept and named beside it: never the status's facts and 0, nor
    /// a question refused as if a model had failed it - whether it ran out before the reporter was asked, or as the reporter
    /// ran. Red where the ask's catch answers it as a call no model worded (FlowService.AskAsync), or where the reporter's
    /// runner's answer of it is taken for one (RecordsAgentRunner.RunAsync, FlowReported.OutOfMemory).
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    /// <param name="asked">Whether the reporter was asked before it.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task AnAskMemoryRanOutUnder_IsRaisedInIt_ItsRecordKeptAndNamed(bool question, bool asked)
    {
        var (harness, temp, reporter, service, run) = asked
            ? await PausedAsync()
            : await PausedAsync(files: inner => new PlaceUnheld(inner, () => new OutOfMemoryException()));
        using var disposed = temp;
        var asks = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.AsksDirectoryName);
        reporter.SetsUp = asked ? _ => throw new OutOfMemoryException() : null;

        var raised = await Assert.ThrowsAsync<OutOfMemoryException>(() => (question
            ? service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token)
            : service.AskStatusAsync(temp.Path, run, json: false, Token)).WaitAsync(Bound, Token));

        Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
        var call = Assert.Single(Directory.EnumerateDirectories(asks));
        Assert.Contains(KnownCauses.MemoryRanOut.TrimEnd('.'), (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(call, "ask.json")))!["whyNot"], StringComparison.Ordinal);
        Assert.Equal(
            [$"{(question ? "ask-orchestrator" : "ask-orchestrator-status")}: WARN - record: {call}"],
            harness.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Contains(call, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A call whose reporter's call raises once its facts stand an end that carries a place - here one stopped part way (21)
    /// at a place the harness cannot look into - is answered in the code that end and its place mean together, never 13 put
    /// over it: the question refused in the raise's own code (21), its whole message the refusal and the place's own words
    /// after it, carried on, its record named; the status, whose facts stand whole, ends as every whole answer that met such a
    /// place does (13), the place's words after its facts and its line saying why no model worded them. Red where the
    /// question's end is taken as one the place brought about (FlowService's ask, its catch of what the reporter's call
    /// raised, through KnownCauses.AfterTheEnd), or where the place is said after the status alone.
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAskWhoseReporterCallRaisesAnEndCarryingAPlace_IsAnsweredInThatEndsCode(bool question)
    {
        var (_, temp, _, service, run) = await PausedAsync(files: inner => new PlaceUnheld(inner, () => new HarnessException(HarnessExit.Incomplete, "The place's making stopped part way.")
        {
            Untold = new UntoldPathException(Path.Combine("locked", "x"), "locked", "is a directory this process may not look in"),
        }));
        using var disposed = temp;
        var asks = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.AsksDirectoryName);

        var asked = await service.AskAsync(temp.Path, run, question ? "what is it doing?" : null, json: false, Token).WaitAsync(Bound, Token);

        const string whyNot = "the reporter's call ended before it answered: The place's making stopped part way";
        var place = $" Then, met beside it: Where '{Path.Combine("locked", "x")}' leads cannot be told past 'locked', which is a directory this process may not look in: "
            + "a name past it may be a link that leads anywhere, so nothing was done through that path; let this user look there, or use a path that does not pass it.";
        var call = Assert.Single(Directory.EnumerateDirectories(asks));
        Assert.Equal(question ? HarnessExit.Incomplete : HarnessExit.Refused, asked.ExitCode);
        Assert.Equal($"record: {call}", asked.Details![^1]);

        if (question)
        {
            Assert.Equal($"ask-orchestrator was refused: no model worded an answer: {whyNot}.{place}", asked.Message);
        }
        else
        {
            // The status's facts are its answer, the place said after them: its summary, then the place.
            Assert.EndsWith(place, asked.Message, StringComparison.Ordinal);
            Assert.Contains($"no model worded this: {whyNot}", asked.Details!);
        }
    }

    /// <summary>
    /// A call whose reporter's call raises once its facts stand, and whose own record then cannot be written - a full disk -
    /// says so beside its answer, as every call whose record cannot be kept does, its directory still named where its facts
    /// stand: what keeping the record met is never dropped for the raise. Red where the catch of what the reporter's call
    /// raised drops what its record's keeping answered (FlowService's ask, through FlowService.KeptCall).
    /// </summary>
    [Fact]
    public async Task AnAskWhoseReporterCallRaises_AndWhoseRecordCannotBeWritten_SaysItBesideItsAnswer()
    {
        var (_, temp, _, service, run) = await PausedAsync(files: inner => new PlaceUnheldAskUnwritten(inner));
        using var disposed = temp;
        var asks = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.AsksDirectoryName);

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);

        var call = Assert.Single(Directory.EnumerateDirectories(asks));
        Assert.Equal(HarnessExit.FileFailed, asked.ExitCode);
        Assert.False(File.Exists(Path.Combine(call, "ask.json")));
        Assert.Equal(
            ["This answer cost nothing: no model worded it.", $"the answer's record '{call}' could not be kept: {PlaceUnheldAskUnwritten.Full.TrimEnd('.')}", $"record: {call}"],
            asked.Details!.TakeLast(3));
    }

    /// <summary>
    /// A run deleted after an answer's place is made and before its reporter's run begins - as the reporter's work folder is
    /// made - refuses the call (13) in the removal's words, no model asked and no folder of the run made again; the status,
    /// whose facts are its answer, ends 0 saying no model worded them in those words. Red where the removal is read as a
    /// defect (RecordsAgentRunner, KnownCauses.Meaning).
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAskWhoseRunIsDeletedBeforeItsReporterBegins_IsRefusedInTheRemovalsWords_NoModelAsked(bool question)
    {
        string? work = null;
        string? directory = null;
        // The run's own advisor makes a work folder as the run is made, before the ask: passed over.
        var (_, temp, reporter, service, run) = await PausedAsync(files: inner => new AtTheMakeOf(inner, OrchestratorLayout.WorkDirectoryName, made =>
        {
            if (directory is null)
            {
                return;
            }

            work = Path.GetFullPath(made);
            Directory.Delete(directory, recursive: true);
        }));
        using var disposed = temp;
        directory = Path.Combine(temp.Path, ".orchestrators", run);

        var asked = await service.AskAsync(temp.Path, run, question ? "what is it doing?" : null, json: false, Token).WaitAsync(Bound, Token);

        Assert.NotNull(work);
        var removal = $"'{Path.GetDirectoryName(work)}' was removed, and is not made again, so '{work}' at or beneath it was not made";
        Assert.Empty(reporter.Asked);
        Assert.False(Directory.Exists(directory));

        if (question)
        {
            Assert.Equal((HarnessExit.Refused, $"ask-orchestrator was refused: no model worded an answer: {removal}"), (asked.ExitCode, asked.Message));
            return;
        }

        Assert.Equal(HarnessExit.Success, asked.ExitCode);
        Assert.Contains($"no model worded this: {removal}", asked.Details!);
    }

    /// <summary>
    /// A run deleted as an answer's reporter opens its records - its stored stream, the call's place gone before the runner
    /// began the run - refuses the call (13) in the removal's words as a run never begun: no model asked or named, nothing
    /// spent, the cost said as nothing; the status ends 0 saying no model worded it. Red where the run counts as made before
    /// the runner began it, or names the model it was resolved to (RecordsAgentRunner): an unknown cost on that model.
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAskWhoseRunIsDeletedAsItsReporterOpensItsStream_IsRefusedAsNeverBegun_NoModelNamed(bool question)
    {
        string? place = null;
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var directory = Path.Combine(temp.Path, ".orchestrators", run);
        reporter.Opens = step =>
        {
            place = Path.TrimEndingDirectorySeparator(Path.GetFullPath(step.RecordDirectory!));
            Directory.Delete(directory, recursive: true);
            StoredStream.Open(harness.FileSystem, step.RecordDirectory!, new Masking()).Dispose();
        };

        var asked = await service.AskAsync(temp.Path, run, question ? "what is it doing?" : null, json: false, Token).WaitAsync(Bound, Token);

        Assert.NotNull(place);
        var removal = $"'{place}' was removed, and is not made again, so '{place}' at or beneath it was not made";
        Assert.Empty(reporter.Asked);
        Assert.False(Directory.Exists(directory));
        Assert.Contains("This answer cost nothing: no model worded it.", asked.Details!);
        Assert.DoesNotContain(asked.Details!, line => line.StartsWith("This answer cost an unknown amount", StringComparison.Ordinal));

        if (question)
        {
            Assert.Equal((HarnessExit.Refused, $"ask-orchestrator was refused: no model worded an answer: {removal}"), (asked.ExitCode, asked.Message));
            return;
        }

        Assert.Equal(HarnessExit.Success, asked.ExitCode);
        Assert.Contains($"no model worded this: {removal}", asked.Details!);
    }

    /// <summary>
    /// A question, or a status, whose run is deleted - or made again by its name - once its facts are read and before the
    /// one door its facts and its reporter's place are written through is refused (13) as gone by that door: no facts said,
    /// no model asked, its --json answer the command's stopped document, no folder of the run back and nothing written to
    /// the one made since. Red where the facts door's refusal is raised past the command (FlowService.AskAsync's answer of
    /// FlowService.BeforeTheModel).
    /// </summary>
    /// <param name="command">The command: <c>ask</c> or <c>status</c>.</param>
    /// <param name="remade">Whether another run is made by its name.</param>
    /// <param name="json">Whether the answer is asked for as one JSON document.</param>
    [Theory]
    [InlineData("ask", false, false)]
    [InlineData("ask", true, false)]
    [InlineData("ask", false, true)]
    [InlineData("status", false, false)]
    [InlineData("status", true, false)]
    [InlineData("status", true, true)]
    public async Task AnAskWhoseRunGoesBeforeItsPlaceIsMade_IsRefusedAsGone_NoFactsSaid_NoModelAsked_NoFolderBack(string command, bool remade, bool json)
    {
        var sections = new BeforeTheSection(new HarnessFactory().Output);
        var (harness, temp, reporter, service, run) = await PausedAsync(sections: sections);
        using var disposed = temp;
        var gone = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), run);
        var directory = gone.Directory;

        // The run goes once every fact of it is read, as the ask enters the run's section to write them.
        sections.Of = gone.RecordFile;
        sections.Before = () =>
        {
            Directory.Delete(directory, recursive: true);

            if (remade)
            {
                harness.RunStands(gone);
            }
        };

        var refused = command == "ask"
            ? await service.AskAsync(temp.Path, run, "what is it doing?", json, Token).WaitAsync(Bound, Token)
            : await service.AskStatusAsync(temp.Path, run, json, Token).WaitAsync(Bound, Token);

        Assert.Equal(
            (HarnessExit.Refused, remade ? OrchestrationReports.AnotherMade(run) : OrchestrationReports.NoOrchestrator(run), 0, 0, false),
            (refused.ExitCode, refused.Message, (refused.Details ?? []).Count, refused.Data.Count, refused.Quiet));
        Assert.Null(sections.Before);
        Assert.Empty(reporter.Asked);

        if (remade)
        {
            Assert.Equal([gone.RecordFile], Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories));
            return;
        }

        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// An ask's reporter works in the place the ask's one door before any model made and held - the door its facts are
    /// written through - so no door of the run is entered between its facts and its model, and none answers a run gone
    /// there in other words: the run's section entered once before the model is asked, and the place standing as it
    /// begins; and the call's record is kept through the one door that keeps it, entered once more. Red where the
    /// reporter's place is made through a door of its own as the reporter's runner takes it (FlowService.CallPlace): a
    /// second entry before the model; and where the record's write enters the door again inside that door
    /// (FlowService.KeptCall): a third.
    /// </summary>
    /// <param name="question">Whether a question is asked; else the status is.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAsksReporter_WorksInThePlaceItsFactsDoorHeld_NoDoorEnteredBeforeItsModel(bool question)
    {
        var sections = new BeforeTheSection(new HarnessFactory().Output);
        var (_, temp, reporter, service, run) = await PausedAsync(sections: sections);
        using var disposed = temp;
        sections.Of = Path.Combine(temp.Path, ".orchestrators", run, OrchestratorLayout.RecordFileName);
        (int Entered, bool Stood)? atTheModel = null;
        reporter.Answer = step =>
        {
            atTheModel = (sections.Entered, Directory.Exists(step.RecordDirectory));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.");
        };

        var asked = question
            ? await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token)
            : await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, asked.ExitCode);
        Assert.Equal((1, true), atTheModel);
        Assert.Equal(2, sections.Entered);
        Assert.Single(reporter.Asked);
    }

    /// <summary>
    /// The reporter's Claude Code launch keeps its own temporary directory in its call's own directory - the place held made
    /// while it works - never in the run's temp, which a write of the launch would make again over a run deleted: its ground
    /// names no run's directory, and its launch's directory is the call's under the run's <c>asks/</c>. Red where the
    /// reporter's ground names the run's directory (RecordsAgentRunner).
    /// </summary>
    [Fact]
    public async Task TheReportersClaudeCodeLaunch_KeepsItsTempInItsOwnHeldPlace()
    {
        var named = await DotnetAsync(new HarnessFactory());
        var isolation = new TestIsolation();
        var (_, temp, _, service, run) = await PausedAsync(claudeCode: named, isolation: isolation);
        using var disposed = temp;

        // The run's own launches asked theirs before it paused: the reporter's is the one asked after.
        var before = isolation.Asked.Count;
        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);
        var asked = Assert.Single(isolation.Asked.Skip(before));

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Equal(((string?)null, OrchestratorLayout.AsksDirectoryName), (asked.Ground.RunDirectory, Path.GetFileName(Path.GetDirectoryName(asked.LaunchDirectory))));
    }

    /// <summary>
    /// An answer whose run is deleted after its record was kept and before the look at what of the call stands walks the
    /// call's directory - the walk's root gone - stands, paid for, and names no record: no file of it stands. Red where the
    /// walk's failure escapes the answer (FlowService.CallRecordStands).
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseRunGoesAsItsRecordIsLookedFor_Stands_NamingNoRecord()
    {
        RemovedAtTheWalk? walk = null;
        var (_, temp, reporter, service, run) = await PausedAsync(files: inner => walk = new RemovedAtTheWalk(inner));
        using var disposed = temp;
        var directory = Path.Combine(temp.Path, ".orchestrators", run);
        walk!.Above = Path.Combine(directory, "asks");
        walk.Removed = directory;
        reporter.Answer = step => new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model };

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var served = Assert.Single(reporter.Asked);

        Assert.Equal((HarnessExit.Success, $"run '{run}' answered the question, worded by {served.Model}"), (asked.ExitCode, asked.Message));
        Assert.Contains("All good.", asked.Details!);
        Assert.DoesNotContain(asked.Details!, line => line.StartsWith("record: ", StringComparison.Ordinal));
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// An ask whose reporter's work folder cannot be made - a full disk - ends in the failure's own code and words (16), no
    /// model asked: a failure of a file of the agent's own setup, never a defect of the tool's. Red where it is read by the
    /// mapping that takes a failure no command answered for a defect (RecordsAgentRunner).
    /// </summary>
    [Fact]
    public async Task AnAskWhoseReportersWorkFolderMeetsAFullDisk_EndsInTheFailuresOwnCodeAndWords()
    {
        const string Full = "There is not enough space on the disk.";
        var (_, temp, reporter, service, run) = await PausedAsync(files: inner => new AtTheMakeOf(inner, OrchestratorLayout.WorkDirectoryName, _ => throw new IOException(Full)));
        using var disposed = temp;

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal((HarnessExit.FileFailed, $"ask-orchestrator was refused: no model worded an answer: {Full}"), (asked.ExitCode, asked.Message));
        Assert.Empty(reporter.Asked);
    }

    /// <summary>
    /// An answer whose own record alone could not be written - <c>ask.json</c>, its facts and the reporter's files standing -
    /// says so, in its <c>--json</c> summary too, and names its directory, for files of the call stand there.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseAskRecordAloneCannotBeWritten_SaysSo_AndNamesItsDirectory()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        reporter.Answer = step =>
        {
            // A directory where ask.json goes: no file can be written there.
            Directory.CreateDirectory(Path.Combine(step.RecordDirectory!, "ask.json"));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model };
        };

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: true, Token).WaitAsync(Bound, Token);
        var served = Assert.Single(reporter.Asked);
        var unkept = $"the answer's record '{served.RecordDirectory}' could not be kept";
        var document = JsonNode.Parse(Assert.Single(asked.Data))!.AsObject();

        Assert.Equal(HarnessExit.Success, asked.ExitCode);
        Assert.StartsWith($"run '{run}' answered the question, worded by {served.Model}; {unkept}", (string)document["summary"]!, StringComparison.Ordinal);
        Assert.Equal(served.RecordDirectory, (string)document["record"]!);
        Assert.True(File.Exists(Path.Combine(served.RecordDirectory!, "facts.md")));
    }

    /// <summary>
    /// An answer whose own record a place keeps from being written - <c>ask.json</c> past a place the walk cannot see past -
    /// stands, paid for, and ends 13 naming the place after it, in text and in its <c>--json</c> summary, its record said
    /// not kept: never an answer that ends 0 with the place unsaid.
    /// </summary>
    /// <param name="json">Whether the command answers with its document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerWhoseRecordAPlaceKeepsUnwritten_Ends13_NamingThePlaceAfterIt(bool json)
    {
        UntoldAtWrite? disk = null;
        var (_, temp, reporter, service, run) = await PausedAsync(files: inner => disk = new UntoldAtWrite(inner, "ask.json"));
        using var disposed = temp;
        reporter.Answer = step => new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model };

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json, Token).WaitAsync(Bound, Token);
        var served = Assert.Single(reporter.Asked);
        var raised = disk?.Raised;
        Assert.NotNull(raised);
        var unkept = $"the answer's record '{served.RecordDirectory}' could not be kept";
        var answered = $"run '{run}' answered the question, worded by {served.Model}";

        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.AfterTheEnd(CommandOutcome.Ok(json ? $"{answered}; {unkept}" : answered), raised, byThePlace: false).Message),
            (asked.ExitCode, asked.Message));
        Assert.Contains(unkept, asked.Details!);
        Assert.Contains("All good.", asked.Details!);

        if (json)
        {
            Assert.Equal(asked.Message, (string)JsonNode.Parse(Assert.Single(asked.Data))!["summary"]!);
        }
    }

    /// <summary>
    /// An answer paid for over a run deleted and made again by its name as the model worded it is the run's it was asked of:
    /// its record is kept in neither - said not kept, for the one by that name now is another - and the new run holds nothing
    /// of it.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseRunIsMadeAgainAsTheModelWorks_Stands_ItsRecordKeptInNeither()
    {
        var (harness, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), run);
        var made = harness.OrchestrationStore.ReadOrchestrator(layout)!.CreatedAt;
        reporter.Answer = step =>
        {
            Directory.Delete(layout.Directory, recursive: true);
            harness.RunStands(layout, made.AddTicks(1));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "All good.") { Model = step.Model };
        };

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var served = Assert.Single(reporter.Asked);

        Assert.Equal((HarnessExit.Success, $"run '{run}' answered the question, worded by {served.Model}"), (asked.ExitCode, asked.Message));
        Assert.Equal($"the answer's record '{served.RecordDirectory}' could not be kept: {OrchestrationReports.AnotherMade(run).TrimEnd('.')}", asked.Details![^1]);
        Assert.False(Directory.Exists(served.RecordDirectory));
    }

    /// <summary>
    /// A reporter's run that completed without a word worded nothing: the person's question is refused as a failed
    /// command - never with a code that says it passed - and the status still answers with the facts, saying why.
    /// </summary>
    [Fact]
    public async Task AReporterThatCompletedWithoutAWord_RefusesTheAskAsAFailedCommand()
    {
        var (_, temp, reporter, service, run) = await PausedAsync();
        using var disposed = temp;
        reporter.Answer = _ => new AgentRunResult(AgentRunStatus.Completed);

        var asked = await service.AskAsync(temp.Path, run, "what is it doing?", json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(
            (HarnessExit.CommandFailed, "ask-orchestrator was refused: no model worded an answer: the reporter's run completed without a word"),
            (asked.ExitCode, asked.Message));

        var status = await service.AskStatusAsync(temp.Path, run, json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Equal(
            "no model worded this: the reporter's run completed without a word",
            status.Details!.Single(line => line.StartsWith("no model worded this", StringComparison.Ordinal)));
    }

    /// <summary>
    /// An orchestrator made by hand, which no flow runs, has no reporter and fewer facts: its status prints what
    /// list-orchestrator has of it and says so, and the person's question is refused (12), its record named as every
    /// ask's is, after what it cost - a record holding the question and the command that asked it, as every ask's does.
    /// Red where the hand-made ask's record drops the question (FlowService.HandMade), kept as a status call's.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorMadeByHand_HasNoReporterAndFewerFacts()
    {
        var (temp, service) = await HandMadeAsync();
        using var disposed = temp;

        var status = await service.AskStatusAsync(temp.Path, "o1", json: false, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.Success, status.ExitCode);
        Assert.Equal("orchestrator 'o1' holds no run: it was made by hand, and these are list-orchestrator's facts of it", status.Message);
        Assert.Contains("model glm-5.3, at most 4 agents open", status.Details!, StringComparer.Ordinal);
        Assert.Equal("no agents", status.Details!.Single(line => line == "no agents"));

        var asked = await service.AskAsync(temp.Path, "o1", "what is it doing?", json: false, Token).WaitAsync(Bound, Token);
        var askFile = Directory.EnumerateFiles(Path.Combine(temp.Path, ".orchestrators", "o1", "asks"), "ask.json", SearchOption.AllDirectories)
            .Single(file => JsonNode.Parse(File.ReadAllText(file))!["question"] is not null);
        var written = JsonNode.Parse(File.ReadAllText(askFile))!;
        var record = Path.GetDirectoryName(askFile)!;

        Assert.Equal("what is it doing?", (string?)written["question"]);
        Assert.Equal("ask-orchestrator", (string?)written["command"]);
        Assert.Equal("the orchestrator holds no run", (string?)written["whyNot"]);
        Assert.Equal(HarnessExit.ConfigInvalid, asked.ExitCode);
        Assert.Equal(["This answer cost nothing: no model worded it.", $"record: {record}"], asked.Details!.TakeLast(2));
    }

    /// <summary>
    /// A person's question of an orchestrator made by hand, over one deleted once the call's record is written, names no
    /// record in its text or its <c>--json</c> document: the one look at the call's directory decides both, as for every
    /// paid call. Red where its refused exit names its directory unlooked (FlowService.HandMade through Answered), a record
    /// line and a document naming a directory that is gone.
    /// </summary>
    /// <param name="json">Whether the question is answered in its JSON document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQuestionOfAnOrchestratorMadeByHand_DeletedOnceItsRecordIsWritten_NamesNoRecord(bool json)
    {
        string? directory = null;
        var (temp, service) = await HandMadeAsync(inner => new AfterTheWriteOf(inner, "ask.json", () => Directory.Delete(directory!, recursive: true)));
        using var disposed = temp;
        directory = Path.Combine(temp.Path, ".orchestrators", "o1");

        var asked = await service.AskAsync(temp.Path, "o1", "what is it doing?", json, Token).WaitAsync(Bound, Token);

        Assert.Equal(HarnessExit.ConfigInvalid, asked.ExitCode);
        Assert.False(Directory.Exists(directory));
        Assert.DoesNotContain(asked.Details ?? [], line => line.StartsWith("record:", StringComparison.Ordinal));

        if (json)
        {
            Assert.Equal(string.Empty, (string?)JsonNode.Parse(Assert.Single(asked.Data))!["record"]);
        }
    }

    /// <summary>
    /// A repository with one workflow declared and an orchestrator <c>o1</c> made by hand, which no flow runs, and the
    /// service over it - its file system <paramref name="files"/>' wrapping of the harness's where given.
    /// </summary>
    /// <param name="files">Wraps the service's file system; none where left out.</param>
    private static async Task<(TempDirectory Tree, HeldFlowService Service)> HandMadeAsync(Func<IFileSystem, IFileSystem>? files = null)
    {
        var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, TestAdvice.Config(Workflow));
        await harness.CommitAllAsync(temp.Path, "initial", Token);
        TestAdvice.WriteWorkflow(temp, Workflow, "name: flow\nsteps:\n  - name: one\n    type: orient\n");
        harness.OrchestrationStore.WriteOrchestrator(
            OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "o1"),
            new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "o1", Model = "glm-5.3", Parallel = 4, CreatedAt = DateTimeOffset.UtcNow });

        var service = SaidKeys.Held(new FlowService(
            harness.ContextLoader,
            harness.Platform,
            files is null ? harness.FileSystem : files(harness.FileSystem),
            harness.OrchestrationStore,
            harness.Identity,
            new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform),
            new WorkflowValidationService(harness.ContextLoader, harness.FileSystem, harness.Platform, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
            new AskingRunner(),
            harness.OrchestrationLog,
            harness.ChildSessions,
            harness.PathBudget,
            harness.Output,
            harness.GitClient,
            harness.WorktreeService,
            harness.AgentService,
            new Agents(),
            new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform),
            new TestIsolation())
        {
            Looks = TestAdvice.Looks,
        });

        return (temp, service);
    }

    /// <summary>A file system whose hold of an ask's place raises, as <see cref="PlaceUnheld"/>'s does, and on which no ask.json can be written: a full disk.</summary>
    private sealed class PlaceUnheldAskUnwritten(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>What a write of ask.json raises.</summary>
        public const string Full = "There is not enough space on the disk.";

        public override IDisposable MadeOnce(string place)
            => Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(place))) == OrchestratorLayout.AsksDirectoryName ? throw new IOException(PlaceUnheld.Why) : base.MadeOnce(place);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(Path.GetFileName(path), "ask.json", StringComparison.Ordinal))
            {
                throw new IOException(Full);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// The real file system, whose hold of an ask's place made once raises: as a file failure would, or what
    /// <paramref name="raised"/> makes - a defect, an end that carries a place.
    /// </summary>
    private sealed class PlaceUnheld(IFileSystem inner, Func<Exception>? raised = null) : PassThroughFileSystem(inner)
    {
        /// <summary>What the hold raises where nothing else is given.</summary>
        public const string Why = "The place could not be held.";

        public override IDisposable MadeOnce(string place)
            => Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(place))) == OrchestratorLayout.AsksDirectoryName ? throw (raised?.Invoke() ?? new IOException(Why)) : base.MadeOnce(place);
    }
}
