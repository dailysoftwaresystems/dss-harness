using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

/// <summary>
/// The advisor runner: one reason step that only reads, worked wherever the run works with its records and its own
/// conversations under the asking step's <c>advice/&lt;n&gt;/</c>, numbered after those already there; its prompt the
/// question and the bar and the run's inputs; its output the engine's own schema, in the subset every answer is held to;
/// its spend counted from its turns, an asking ended part way among them.
/// </summary>
public sealed class AdvisorRunnerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The agent runner as a fake, keeping every request it was asked and answering as a test says - shared with the
    /// tests of a run's coordinator that drive the advisor runner itself, where what an advice is given to spend is the
    /// question (<see cref="FlowAdviceTests"/>).
    /// </summary>
    internal sealed class Agents : IAgentRunner
    {
        private readonly List<AgentStepRequest> _asked = [];

        /// <summary>Every request the runner built, in order: a run's coordinator asks two side by side.</summary>
        public IReadOnlyList<AgentStepRequest> Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        /// <summary>How the run answers; a completed run with no output unless a test changes it.</summary>
        public Func<AgentStepRequest, AgentRunResult> Answer { get; set; } = _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");

        /// <summary>The events the run says before it answers, as a client says them.</summary>
        public List<AgentEvent> Says { get; } = [];

        /// <summary>Where set, the run holds after saying its events until its token ends it, as a client cancelled part way does.</summary>
        public TaskCompletionSource? HoldsAfterSaying { get; set; }

        public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            lock (_asked)
            {
                _asked.Add(step);
            }

            foreach (var said in Says)
            {
                await events!.EmitAsync(said);
            }

            if (HoldsAfterSaying is { } held)
            {
                held.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return Answer(step);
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

    /// <summary>The kit with a configuration whose providers resolve, whose model is priced, and whose slot holds the model's key.</summary>
    internal static async Task<(OrchestrationKit Kit, Agents Runner)> ReadyAsync(TempDirectory temp)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);

        File.WriteAllText(
            Path.Combine(kit.Main, ".harness-config", "config.json"),
            """
            {
              "worktrees": { "root": ".worktrees" },
              "providers": [
                {
                  "name": "anthropic",
                  "type": "anthropic",
                  "api": "https://api.anthropic.com",
                  "apiKeyNames": ["ANTHROPIC_KEY"],
                  "client": "claude-api",
                  "currency": "USD",
                  "readOn": "2026-10-01",
                  "models": [
                    { "code": "claude-opus-5-5", "name": "Opus", "tiers": ["best"], "efforts": ["high"], "contextTokens": 200000, "maxOutputTokens": 32000,
                      "priceInputMiss": 10, "priceInputHit": 1, "priceOutput": 50, "priceCacheWrite": 12.5, "priceCacheWrite1h": 20 }
                  ]
                }
              ],
              "tierConfig": { "best": ["claude-opus-5-5"] },
              "defaults": { "agentTier": "best" }
            }
            """);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "a.env"), "ANTHROPIC_KEY=sk-test-one\n");
        kit.Harness.FilePermissions.ProtectSecret(Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "a.env"));
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "advisor.md"), "---\nname: advisor\ndescription: recommends\n---\nYou recommend.\n");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "prompts", "recommend.md"), "Question of\n{question.step}\nkind\n{question.kind}\nproblem\n{question.problem}\nThe answers:\n{question.answers}\nThe bar:\n{recommendations}\nThe input:\n{input.request}\n");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "recommendations.md"), "Prefer the cheaper answer.\n");

        var runner = new Agents();
        return (kit, runner);
    }

    /// <summary>The kit's configuration on the client that starts a program of its own (<c>claude-code</c>), which a runner given no update service finds nothing of.</summary>
    /// <param name="kit">The kit.</param>
    private static void OnClaudeCode(OrchestrationKit kit)
    {
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");

        File.WriteAllText(config, File.ReadAllText(config).Replace("\"client\": \"claude-api\"", "\"client\": \"claude-code\"", StringComparison.Ordinal));
    }

    /// <summary>The advisor runner over the kit's repository and the fake agent runner, isolated as the tests' agents are unless a test says otherwise.</summary>
    internal static AdvisorRunner Runner(OrchestrationKit kit, Agents agents, DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null, DssHarness.Core.Agents.Isolation.IAgentIsolation? isolation = null)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            agents,
            kit.Harness.FileSystem,
            new AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform),
            kit.Harness.Output,
            isolation ?? new TestIsolation(),
            new FlowRunOwner(kit.Harness.OrchestrationStore, kit.Harness.Identity),
            updates);

    /// <summary>The two answers a turn limit's question takes, neither with a text.</summary>
    private static readonly IReadOnlyList<FlowQuestionOption> LimitAnswers =
        [new FlowQuestionOption("more", "one more of what was bounded"), new FlowQuestionOption("retry", "the step runs again as a new attempt")];

    private static FlowAdvisorCall Call(OrchestrationKit kit, string? agent = "reader", string instance = "think", IReadOnlyList<FlowQuestionOption>? answers = null)
        => new(
            new FlowAdvisor("advisor", "prompts/recommend.md", Tier: "best", Model: null, Effort: "high", Client: null),
            "o1",
            "flow",
            "q1",
            "turnLimit",
            "'think' reached its turns (12 turns)",
            Tried: "attempt 1 of the step",
            Means: null,
            answers ?? LimitAnswers,
            agent,
            instance,
            new JsonObject { ["request"] = "build the login" },
            Record: null,
            Bar: "Prefer the cheaper answer.\n",
            Texts: null,
            new FlowRunPlace(kit.Main, "o1", StartCommit: null, WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: orient\n    type: orient\n")));

    /// <summary>
    /// The advice is one reason step that only reads: its prompt the question - the step, the kind, the problem with
    /// what was tried, each answer with what it does - the bar and the run's inputs, filled by the one grammar; its
    /// output the engine's own schema, in the subset - the answer one of the question's, the object closed; its records
    /// and its conversations under <c>advice/1/</c> of the asking step's own directory, named on the request; its model
    /// the advisor's tier.
    /// </summary>
    [Fact]
    public async Task TheAdviceIsOneReasonStepThatOnlyReads()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var startsIn = (Directory: (string?)null, There: false);

        agents.Answer = step =>
        {
            startsIn = (step.Workspace.WorkingDirectory, Directory.Exists(step.Workspace.WorkingDirectory));
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"it was nearly done"}""") { Model = "claude-opus-5-5" };
        };

        var advice = await runner.AdviseAsync(Call(kit), Token);
        var directory = Path.Combine(kit.Layout.InstanceDirectory("think", "reader"), "advice", "1");

        Assert.Equal(("more", "it was nearly done", "claude-opus-5-5", directory), (advice.Answer, advice.Why, advice.Model, advice.Directory));

        var asked = agents.Asked.Single();

        Assert.Equal(("claude-opus-5-5", "reader", "think/advice/1"), (asked.Model, asked.Agent, asked.StepInstance));
        Assert.Equal((directory, Path.Combine(directory, "sessions")), (asked.RecordDirectory, asked.SessionsDirectory));
        Assert.Equal(kit.Worktree("reader"), asked.Workspace.Worktree);
        Assert.Equal(Path.Combine(directory, "work"), asked.Workspace.WorkDirectory);

        // An agent that only reads starts the advice in its own tree, as its step starts there; the advice's own work
        // directory is there before its client is handed it, all the advice writes - never the asking agent's tree.
        Assert.Equal((kit.Worktree("reader"), true), startsIn);
        Assert.True(Directory.Exists(asked.Workspace.WorkDirectory));
        Assert.Equal([asked.Workspace.WorkDirectory], asked.Ground!.WritableRoots);
        Assert.Contains(kit.Main, asked.Ground.ReadRoots);
        Assert.Equal(
            "Question of\nthink\nkind\nturnLimit\nproblem\n'think' reached its turns (12 turns)\nTried: attempt 1 of the step\nThe answers:\n- more: one more of what was bounded\n- retry: the step runs again as a new attempt\nThe bar:\nPrefer the cheaper answer.\n\nThe input:\nbuild the login\n",
            asked.Prompt);
        Assert.Equal(
            """{"type":"object","properties":{"answer":{"type":"string","enum":["more","retry"]},"why":{"type":"string"}},"required":["answer","why"],"additionalProperties":false}""",
            asked.Output!.Schema);
        Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonNode.Parse(asked.Output.Schema)!));
        Assert.Equal("q1", asked.Output.Name);
        Assert.Null(asked.Output.AskRounds);
    }

    /// <summary>
    /// The advisor's prompt reads each text by its name as the call names it - the workflow that declares it and its file
    /// there, the used workflow's own and the run's alike, each read in its own workflow's directory - and a name the call
    /// names no text for is refused saying which workflow declares none, never read as nothing.
    /// </summary>
    [Fact]
    public async Task TheAdvisorsPromptReadsEachTextInTheDirectoryOfTheWorkflowThatDeclaresIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "prompts", "texts.md"), "{text.closure}|{text.shared}");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "pipeline", "texts", "closure.md"), "the pipeline's closure");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "texts", "shared.md"), "the run's shared");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""");
        var call = Call(kit) with
        {
            Advisor = Call(kit).Advisor with { Prompt = "prompts/texts.md" },
            Texts = new Dictionary<string, FlowAdvisorText>(StringComparer.Ordinal)
            {
                ["closure"] = new("flow/pipeline", "texts/closure.md"),
                ["shared"] = new("flow", "texts/shared.md"),
            },
        };

        _ = await Runner(kit, agents).AdviseAsync(call, Token);

        Assert.Equal("the pipeline's closure|the run's shared", agents.Asked.Single().Prompt);

        var undeclared = await Assert.ThrowsAsync<HarnessException>(() => Runner(kit, agents).AdviseAsync(call with { Texts = null }, Token));

        Assert.Equal("'{text.closure}': the workflow 'flow' declares no text 'closure', and the run declares none either", undeclared.Message);
    }

    /// <summary>
    /// The advice asked of a step whose agent writes in a worktree works where that agent works - the worktree's path on
    /// the disk, never its record's address - and only reads it: its own work directory is all it writes. The tool's
    /// own Claude Code directory and the places the user keeps credentials in are kept from it, and every secret the slot
    /// answers is in its mask.
    /// </summary>
    [Fact]
    public async Task AnAdviceInAWritingAgentsWorktree_ReadsItAndWritesNothingThere()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"retry","why":"start again"}""");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit, agent: "ag"), Token);

        Assert.Equal("retry", advice.Answer);
        var asked = agents.Asked.Single();
        var work = Path.Combine(advice.Directory!, "work");
        Assert.Equal((kit.Worktree("ag"), kit.Worktree("ag"), work), (asked.Workspace.Worktree, asked.Workspace.WorkingDirectory, asked.Workspace.WorkDirectory));
        Assert.Equal([work], asked.Ground!.WritableRoots);
        Assert.Contains(new ClaudeTranscripts(kit.Harness.FileSystem, kit.Harness.Platform).ConfigDirectory, asked.Ground.ClaudeCodeDirectories);
        Assert.Contains(Path.Combine(kit.Harness.Platform.HomeDirectory, ".ssh"), asked.Ground.CredentialPlaces.Select(place => place.Path));
        Assert.Equal($"the key {DssHarness.Core.Runners.ActionValues.Mask}", asked.Mask!.Redact("the key sk-test-one"));
    }

    /// <summary>
    /// Where the advisor's order holds the client that starts a program, the program is found as a run's step finds it -
    /// one the slot names read for what it is, nothing installed or brought up to date - and the request carries it and
    /// the version it answered, for the client to start what was found; one not there is why no advice was obtained,
    /// and the advisor's run is never asked.
    /// </summary>
    [Fact]
    public async Task TheAdvisorsClaudeCode_IsFoundAndCarriedOnItsRequest()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var named = await DotnetAsync(kit.Harness);
        var slot = Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "a.env");

        File.WriteAllText(
            Path.Combine(kit.Main, ".harness-config", "config.json"),
            File.ReadAllText(Path.Combine(kit.Main, ".harness-config", "config.json")).Replace("\"client\": \"claude-api\"", "\"client\": \"claude-code\"", StringComparison.Ordinal));
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "a.env"), $"ANTHROPIC_KEY=sk-test-one\nCLAUDE_EXECUTABLE={named}\n");
        kit.Harness.FilePermissions.ProtectSecret(slot);
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""");

        var updates = new DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService(
            kit.Harness.ProcessTable,
            kit.Harness.ProcessRunner,
            kit.Harness.FileSystem,
            kit.Harness.FilePermissions,
            kit.Harness.Platform,
            kit.Harness.Identity,
            new AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform));

        var advice = await Runner(kit, agents, updates).AdviseAsync(Call(kit), Token);

        Assert.Equal("more", advice.Answer);
        var asked = agents.Asked.Single();
        Assert.Equal(named, asked.Program);
        Assert.NotNull(asked.ProgramVersion);

        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "a.env"), $"ANTHROPIC_KEY=sk-test-one\nCLAUDE_EXECUTABLE={Path.Combine(kit.Main, "not-there.exe")}\n");
        kit.Harness.FilePermissions.ProtectSecret(slot);

        var missing = await Runner(kit, agents, updates).AdviseAsync(Call(kit), Token);

        Assert.Null(missing.Answer);
        // The finder's own words, whole but for why the machine could not start the program, which is the machine's.
        Assert.Matches(
            $"(?s)^{System.Text.RegularExpressions.Regex.Escape($"'{Path.Combine(kit.Main, "not-there.exe")}', the program the slot names, would not answer its --version: ")}.+"
                + $"{System.Text.RegularExpressions.Regex.Escape(". Update it by hand, or take CLAUDE_EXECUTABLE out of the slot")}$",
            missing.NotObtained!);
        Assert.Single(agents.Asked);
    }

    /// <summary>Where this machine's dotnet is, as the system finds it: a program that answers <c>--version</c>, standing in for Claude Code.</summary>
    /// <param name="harness">The harness whose process runner asks.</param>
    private static async Task<string> DotnetAsync(HarnessFactory harness)
    {
        var where = harness.Platform.Current == DssHarness.Core.Platform.PlatformId.Windows ? "where.exe" : "which";
        var found = await harness.ProcessRunner.RunAsync(new DssHarness.Core.Processes.ProcessRequest { FileName = where, Arguments = ["dotnet"] }, Token);

        return found.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();
    }

    /// <summary>
    /// Where some of the question's answers take a text and some do not, the schema says both in the subset - one closed
    /// shape requiring the text for the answers that take one, one with no text for those that take none - and the gate
    /// holds an answer to it: a text answer without its text is refused, a text on an answer that takes none is refused.
    /// </summary>
    [Fact]
    public async Task AnswersThatTakeATextAndAnswersThatDoNot_AreHeldInTheSubset()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        _ = await Runner(kit, agents).AdviseAsync(Call(kit, answers: [new FlowQuestionOption("retry", "runs again"), new FlowQuestionOption("answer", "the text goes back", Text: true)]), Token);

        var schema = JsonNode.Parse(agents.Asked.Single().Output!.Schema)!;

        Assert.Equal(
            """{"anyOf":[{"type":"object","properties":{"answer":{"type":"string","enum":["answer"]},"why":{"type":"string"},"text":{"type":"string"}},"required":["answer","why","text"],"additionalProperties":false},{"type":"object","properties":{"answer":{"type":"string","enum":["retry"]},"why":{"type":"string"}},"required":["answer","why"],"additionalProperties":false}]}""",
            schema.ToJsonString());
        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"answer":"answer","why":"w","text":"t"}""")));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"answer":"retry","why":"w"}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"answer":"answer","why":"w"}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"answer":"retry","why":"w","text":"t"}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"answer":"skip","why":"w"}""")));
    }

    /// <summary>
    /// A step that names no agent keeps its advice under its own directory in the run's steps, and no agent's directory is
    /// spelt for it: the request names the records and the conversations there, and no directory of an agent called
    /// after the advisor is made.
    /// </summary>
    [Fact]
    public async Task ForAStepThatNamesNoAgent_TheAdviceIsKeptUnderTheStepsOwnDirectory()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null, instance: "build"), Token);
        var directory = Path.Combine(kit.Layout.StepDirectory("build"), "advice", "1");
        var asked = agents.Asked.Single();

        Assert.Equal(directory, advice.Directory);
        Assert.Equal((directory, Path.Combine(directory, "sessions"), "build/advice/1"), (asked.RecordDirectory, asked.SessionsDirectory, asked.StepInstance));
        Assert.True(Directory.Exists(directory));
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("advisor")));
    }

    /// <summary>
    /// The asking step's directory is spelt by the one owner of where a step instance is kept - a work item's brackets as
    /// the run's store writes them - and the advice's instance keeps the step's own id, with no separator of this machine.
    /// </summary>
    [Fact]
    public async Task AnAskingStepOfAWorkItem_KeepsItsAdviceWhereTheRunKeepsTheStep()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit, instance: "rounds#1.items[2].mend"), Token);
        var asked = agents.Asked.Single();

        Assert.Equal(Path.Combine(kit.Layout.AgentStepsDirectory("reader"), "rounds#1.items@2.mend", "advice", "1"), advice.Directory);
        Assert.Equal((advice.Directory, "rounds#1.items[2].mend/advice/1"), (asked.RecordDirectory, asked.StepInstance));
    }

    /// <summary>
    /// Each advice takes the number after the highest its asking step's directory holds already - one a session before
    /// this one left among them - so no advice is written over another's records.
    /// </summary>
    [Fact]
    public async Task AnAdviceIsNumberedAfterTheAdvicesAlreadyThere()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var advices = Path.Combine(kit.Layout.InstanceDirectory("think", "reader"), "advice");
        Directory.CreateDirectory(Path.Combine(advices, "1"));
        Directory.CreateDirectory(Path.Combine(advices, "3"));
        Directory.CreateDirectory(Path.Combine(advices, "notes"));
        var runner = Runner(kit, agents);

        var first = await runner.AdviseAsync(Call(kit), Token);
        var second = await runner.AdviseAsync(Call(kit), Token);

        Assert.Equal((Path.Combine(advices, "4"), Path.Combine(advices, "5")), (first.Directory, second.Directory));
    }

    /// <summary>
    /// The advisor's launch is held to its own definition's bounds - its turns, its dollars and its minutes - and to
    /// nothing else: an advice is never given a share of the run's budget, so a question raised once the run is past its
    /// reserve is recommended as any other is; and a definition that names no bound leaves the launch unbounded by it.
    /// </summary>
    [Fact]
    public async Task TheAdvisorsLaunch_IsHeldToItsOwnDefinitionsBoundsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        _ = await Runner(kit, agents).AdviseAsync(Call(kit), Token);
        WriteBoundedAdvisor(kit);
        _ = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Equal<(int?, decimal?, TimeSpan?)>(
            [(null, null, null), BoundedAdvisorLimits],
            agents.Asked.Select(asked => (asked.Limits.MaxTurns, asked.Limits.MaxBudgetUsd, asked.Limits.MaxDuration)));
    }

    /// <summary>
    /// Writes the kit's advisor definition with bounds of its own - seven turns, two dollars, three minutes - the bounds
    /// <see cref="BoundedAdvisorLimits"/> says, which every launch of it is held to.
    /// </summary>
    internal static void WriteBoundedAdvisor(OrchestrationKit kit)
        => OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "advisor.md"), "---\nname: advisor\ndescription: recommends\nmaxTurns: 7\nmaxBudgetUsd: 2\nmaxMinutes: 3\n---\nYou recommend.\n");

    /// <summary>The bounds <see cref="WriteBoundedAdvisor"/> writes: its turns, its dollars and its minutes.</summary>
    internal static (int? Turns, decimal? Usd, TimeSpan? Minutes) BoundedAdvisorLimits => (7, 2m, TimeSpan.FromMinutes(3));

    /// <summary>
    /// What the advice spent is counted from its turns as they are reported: every token of every kind, and the cost at
    /// the configuration's prices for the model serving it.
    /// </summary>
    [Fact]
    public async Task TheAdvicesSpend_CountsEveryKindOfToken_AtTheConfigurationsPrices()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 3000, 500, 0, 0), new AgentUsage(1000, 200, 3000, 500, 0, 0)));
        agents.Says.Add(new UsageReported(new AgentUsage(100, 20, 0, 0, 0, 0), new AgentUsage(1100, 220, 3000, 500, 0, 0)));
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"retry","why":"it went wrong"}""");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Equal(4820, advice.Tokens);
        Assert.Equal((1100 * 10 + 220 * 50 + 3000 * 1 + 500 * 12.5) / 1_000_000.0, advice.Usd!.Value, 9);
    }

    /// <summary>
    /// On a model the configuration gives no price, what the advice spent is its tokens and a cost not known past what
    /// was counted - nothing here - with why, never a cost of nothing: as the reporter's answer says it, by the one count
    /// of what a run spent, and as the run's budget is charged with it.
    /// </summary>
    [Fact]
    public async Task AnAdviceOnAModelWithNoPrice_SaysItsTokens_AndItsCostNotKnown()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(config), @",\s*""priceInputMiss""[^}]*", " "));
        var turn = new AgentUsage(1000, 200, 0, 0, 0, 0);
        agents.Says.Add(new UsageReported(turn, turn));
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"retry","why":"it went wrong"}""");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit), Token);
        var served = agents.Asked.Single().Model!;
        var priced = AgentProviders.Resolve(kit.Harness.ConfigStore.Load(config))!.Providers!.Of(served)
            ?? throw new InvalidOperationException($"'{served}' is no model the configuration lists");

        Assert.Equal<(string?, long?, FlowDollars)>(
            ("retry", 1200L, new FlowDollars(0, AgentPrices.UnknownOf(priced.Provider, priced.Model, turn))),
            (advice.Answer, advice.Tokens, advice.Dollars));
    }

    /// <summary>
    /// An advisor on the client that starts Claude Code's process is isolated as a step's is, whatever it is given - one
    /// that only reads, the shipped one among them, too: asked over its own ground and directory, and where
    /// agentPolicy.isolation is required and this machine has no isolation, it advises all the same, its request carrying
    /// why it runs with none.
    /// </summary>
    [Fact]
    public async Task AnAdvisorOnClaudeCode_WithNoIsolationWhereItIsRequired_AdvisesSayingWhy()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OnClaudeCode(kit);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "advisor.md"), "---\nname: advisor\ndescription: recommends\ncapabilities: [read]\nwrites: false\n---\nYou recommend.\n");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"retry","why":"it went wrong"}""");
        var isolation = TestIsolation.Unavailable("bubblewrap is not here", "install it");

        var advice = await Runner(kit, agents, isolation: isolation).AdviseAsync(Call(kit), Token);

        var directory = Path.Combine(kit.Layout.InstanceDirectory("think", "reader"), "advice", "1");

        Assert.Equal(("retry", (string?)null), (advice.Answer, advice.NotObtained));
        Assert.Equal(
            "agentPolicy.isolation is \"required\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; install it",
            Assert.Single(agents.Asked).Isolation!.Notice);
        Assert.Equal(directory, Assert.Single(isolation.Asked).LaunchDirectory);
        Assert.Equal([AgentCapability.Read], Assert.Single(isolation.Asked).Ground.Given);
    }

    /// <summary>
    /// An advisor on an API client starts no process of the agent's, so it needs no isolation, whatever it is given - one a
    /// repository's own definition gives run, here by naming no capabilities, too: where agentPolicy.isolation is required
    /// and this machine has none, it advises all the same, nothing is probed, and its record names no mechanism.
    /// </summary>
    [Fact]
    public async Task AnAdvisorOnAnApiClient_AdvisesWithNoIsolationWhereItIsRequired_NothingProbed()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"retry","why":"it went wrong"}""");
        var platform = new FixedIsolationPlatform(DssHarness.Core.Platform.IsolationAvailability.None("bubblewrap is not here", "install it"));
        var isolation = new DssHarness.Core.Agents.Isolation.AgentIsolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var advice = await Runner(kit, agents, isolation: isolation).AdviseAsync(Call(kit), Token);

        Assert.Equal(("retry", (string?)null), (advice.Answer, advice.NotObtained));
        Assert.Contains(AgentCapability.Run, Assert.Single(agents.Asked).Ground!.Given);
        Assert.Equal(
            new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess },
            agents.Asked.Single().Isolation!.Record);
        Assert.Empty(platform.Probed);
    }

    /// <summary>
    /// An asking its token ends part way - a person answered, or the run stopped - answers with what it had spent by
    /// then, for that was spent, and says the asking was ended.
    /// </summary>
    [Fact]
    public async Task AnAskingEndedPartWay_AnswersWithWhatItHadSpent()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0)));
        agents.HoldsAfterSaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var asking = Runner(kit, agents).AdviseAsync(Call(kit), ending.Token);
        await agents.HoldsAfterSaying.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        await ending.CancelAsync();
        var advice = await asking.WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.Equal(
            (null, "the asking was ended before the advisor answered", 1200L, (1000 * 10 + 200 * 50) / 1_000_000.0, Path.Combine(kit.Layout.InstanceDirectory("think", "reader"), "advice", "1")),
            (advice.Answer, advice.NotObtained, advice.Tokens, advice.Usd, advice.Directory));
    }

    /// <summary>
    /// Where the advisor's run ends without an answer - it failed, reached a bound, was declined - the advice says why,
    /// in the run's own words, and the question it was asked for says one was sought and not obtained.
    /// </summary>
    [Fact]
    public async Task WhereTheRunEndsWithoutAnAnswer_TheAdviceSaysSo()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.MaxTurns, Error: "10 turns");

        var bounded = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Equal((null, "10 turns"), (bounded.Answer, bounded.NotObtained));
    }
}
