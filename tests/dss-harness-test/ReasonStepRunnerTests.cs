using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Ci;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Secrets;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The reason step runner: the agent a step that names none is given made read-only and worked as, the step's model
/// resolved and its order built with its credentials, its prompt's skills handed over and their blocks put in the
/// prompt, and its run's answer mapped to the step's own ending.
/// </summary>
public sealed class ReasonStepRunnerTests : AsTheEngineRuns
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>No events of a run, where a test wants none heard.</summary>
    private sealed class NoEvents : IFlowRunEvents
    {
        public void LegPlaced(string leg, bool inACopy) { }

        public void EveryLegPlaced() { }

        public void LegCopyMade(string leg) { }

        public void LegEnded(string leg) { }

        public void Used(FlowTurnSpend turn) { }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead) { }

        public void HandoffTaken() { }

        public void PlanToldTaken() { }
    }

    /// <summary>The agent runner as a fake, keeping every request it was asked and answering as a test says.</summary>
    private sealed class Agents : IAgentRunner
    {
        /// <summary>Every request the runner built, in order.</summary>
        public List<AgentStepRequest> Asked { get; } = [];

        /// <summary>How the run answers; a completed run with no output unless a test changes it.</summary>
        public Func<AgentStepRequest, AgentRunResult> Answer { get; set; } = _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");

        /// <summary>The events the run says before it answers, as a client says them, after its launch began - which the run says itself where none of them does.</summary>
        public List<AgentEvent> Says { get; } = [];

        /// <summary>Whether the run's launch begins, as every client says it of one that does; a run that ended before any launch of it began says not.</summary>
        public bool Begins { get; set; } = true;

        /// <summary>Whether the run's launch begins a conversation of its own whatever conversation the step hands it - a fallback to another client or provider - so its first message sends the continuation.</summary>
        public bool Anew { get; set; }

        /// <summary>What the run's agent does while it works, after its first message and before it answers - a call of its graph tool, recorded as the runtime records one; nothing unless a test says.</summary>
        public Func<AgentStepRequest, Task>? Works { get; set; }

        /// <summary>Whether the run's agent asks its graph tool for page 1 of its context pack while it works, after <see cref="Works"/>: kept in <see cref="Pulled"/>.</summary>
        public bool PullsPack { get; set; }

        /// <summary>What each request's agent was given as page 1 of its pack, where <see cref="PullsPack"/> says it asks.</summary>
        public Dictionary<AgentStepRequest, GraphToolAnswer> Pulled { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The file system the run keeps the step's stream on, as the runner keeps one (<see cref="StoredStream"/>): opened,
        /// and its start kept, after the continuation the run's first launch sends is read - as the runner reads it before
        /// the run begins (<c>AgentRunner.EndAsync</c>), so the continuation's copy of the stream holds no line of this run -
        /// then each event the run says, and its end, numbered within the run and stamped, in the step's own directory; none
        /// kept where null, for a test that writes the stream itself.
        /// </summary>
        public DssHarness.Core.FileSystem.IFileSystem? Stores { get; set; }

        public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            Asked.Add(step);

            // The continuation the run's first launch sends is read - and so made - before the run begins, as the runner reads
            // it (AgentRunner.EndAsync): only where the conversation is a new one and begins with no compaction.
            if ((step.Conversation is null || Anew) && step.Compaction is null && step.Continuation is { } continuation)
            {
                _ = await continuation.ReadAsync(cancellationToken);
            }

            using var stored = Stores is { } files && step.RecordDirectory is { } directory ? StoredStream.Open(files, directory, step.Mask ?? new Masking()) : null;
            var kept = stored is null ? null : new Kept(events, stored);
            events = kept ?? events;

            if (kept is not null)
            {
                await kept.KeepAsync(new RunStarted(step.Attempt));
            }

            // One launch, as the runner makes it: the step told what of the graph it holds - a conversation that goes on where
            // the step hands one, a new one otherwise.
            step.CodebaseGiven?.Invoke(step.Compaction is { BeforeItsTask: false }
                ? AgentCodebaseGiven.None
                : AgentPromptParts.CodebaseOf(step.Map, step.Codebase, step.CodebaseChanges, newConversation: step.Conversation is null));

            if (Works is { } works)
            {
                await works(step);
            }

            if (PullsPack && step.Graph is { Tool: { } tool, Operations: { } operations } && operations.Contains(GraphOp.Pack))
            {
                Pulled[step] = await tool.RunAsync(new JsonObject { ["op"] = "pack", ["page"] = 1 }, operations, cancellationToken);
            }

            if (Begins && events is not null && !Says.OfType<SessionStarted>().Any())
            {
                await events.EmitAsync(new SessionStarted("claude-api", step.Model ?? "claude-opus-5-5", "sha", [], [], HandedConversation: step.Conversation is not null));
            }

            foreach (var said in Says)
            {
                await events!.EmitAsync(said);
            }

            var answer = Answer(step);

            // Its end, as the runner says every run's last: one that never started made nothing, whatever session it opened.
            if (answer.Status == AgentRunStatus.NotStarted && events is not null)
            {
                await events.EmitAsync(new RunFinished(answer.Status, answer.Error));
            }
            else if (kept is not null)
            {
                await kept.KeepAsync(new RunFinished(answer.Status, answer.Error));
            }

            return answer;
        }

        /// <summary>
        /// The run's events told on as they are said, and each kept in the step's stream, numbered within the run as the
        /// runner's pump numbers them, and stamped by a clock that stands still, so a line says the same whatever the run.
        /// </summary>
        private sealed class Kept(IAgentEventSink? events, StoredStream stored) : IAgentEventSink
        {
            private long _seq;

            public async ValueTask EmitAsync(AgentEvent @event)
            {
                if (events is not null)
                {
                    await events.EmitAsync(@event);
                }

                await KeepAsync(@event);
            }

            /// <summary>Keeps <paramref name="said"/> in the stream alone: the run's own start and end, which no client says.</summary>
            public ValueTask KeepAsync(AgentEvent said)
                => stored.EmitAsync(said with { Seq = ++_seq, At = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero) });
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

    /// <summary>The kit with a configuration whose providers resolve and whose slot holds the model's key.</summary>
    private static async Task<(OrchestrationKit Kit, Agents Runner)> ReadyAsync(TempDirectory temp, Func<DssHarness.Core.Processes.IProcessRunner, DssHarness.Core.Processes.IProcessRunner>? processes = null)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: processes);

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
                  "models": [
                    { "code": "claude-opus-5-5", "name": "Opus", "tiers": ["best"], "efforts": ["high"], "contextTokens": 200000, "maxOutputTokens": 32000 }
                  ]
                }
              ],
              "tierConfig": { "best": ["claude-opus-5-5"] },
              "defaults": { "agentTier": "best" }
            }
            """);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "a.env"), "ANTHROPIC_KEY=sk-test-one\n");
        kit.Harness.FilePermissions.ProtectSecret(Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "a.env"));
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "schemas", "plan.schema.json"), "{\"type\":\"object\"}\n");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "prompts", "plan.md"), "Plan the work.\n");

        var runner = new Agents();
        return (kit, runner);
    }

    /// <summary>
    /// The runner over the kit, its agents <paramref name="agents"/> - and, where it is given the graph service, the engine's
    /// own syncs of the kit's graph unless a test gives its own, as the engine's registrations give them, so a step whose
    /// agent only reads is synced the view of its own tree once that tree is readied, as the engine syncs it. Its store is
    /// the kit's unless a test gives its own (<paramref name="store"/>): what the step reads of the run's records through
    /// it - its graph's among them - and nothing the engine's own syncs read.
    /// </summary>
    private static ReasonStepRunner Runner(OrchestrationKit kit, IAgentRunner agents, ClaudeCodeUpdateService? updates = null, DssHarness.Core.Agents.Isolation.IAgentIsolation? isolation = null, DssHarness.Core.Codebase.ICodebaseGraphService? graphService = null, MeasuredTests? tests = null, FlowGraphSyncs? graphSyncs = null, DssHarness.Core.Git.IGitClient? git = null, OrchestrationStore? store = null, DssHarness.Core.FileSystem.IFileSystem? fileSystem = null, FlowIssues? issues = null, DssHarness.Core.Repository.IHarnessContextLoader? loader = null, TimeProvider? clock = null)
        => new(
            loader ?? kit.Harness.ContextLoader,
            kit.Harness.Platform,
            store ?? kit.Harness.OrchestrationStore,
            new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService),
            agents,
            fileSystem ?? kit.Harness.FileSystem,
            Keys(kit),
            new GhProcess(kit.Harness.ProcessRunner, kit.Harness.LocalVariables),
            kit.Harness.Output,
            clock ?? TimeProvider.System,
            isolation ?? new TestIsolation(),
            new FlowLegTools(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.ChildSessions, isolation ?? new TestIsolation(), tests ?? new MeasuredTests(), NoLegs.One, NoLegs.One, new ActionFileParser(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.Platform), new ActionValuesReader(kit.Harness.FileSystem, kit.Harness.Output), kit.Harness.GitClient, kit.Harness.FilePermissions),
            git ?? kit.Harness.GitClient,
            kit.Harness.Local(fileSystem ?? kit.Harness.FileSystem),
            FlowSlicesTests.Look(kit.Harness, TimeProvider.System),
            FlowNoteSenderTests.SenderOf(kit.Harness),
            new DssHarness.Core.Git.SshHostNames(kit.Harness.ProcessRunner, kit.Harness.Platform),
            updates,
            graphService,
            graphSyncs: graphSyncs ?? (graphService is null ? null : kit.Harness.GraphSyncs),
            itemChanges: kit.Harness.ItemChanges,
            issues: issues);

    /// <summary>
    /// The kit's configuration with one leg declared, of the configuration <c>debug</c>: what a step's measure tool is
    /// offered and answered over. The path limit is one a temporary directory's long name leaves room under for the copies
    /// and workers a leg keeps inside an agent's tree, which every agent's tree is held to as it is made - the tree of an
    /// agent that only reads as well.
    /// </summary>
    private static void WithLegs(OrchestrationKit kit)
    {
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");

        File.WriteAllText(
            config,
            File.ReadAllText(config)
                .Replace(
                    "\"worktrees\":",
                    "\"legs\": {\"windows\": {\"os\": \"windows\", \"processor\": \"x86_64\", \"config\": \"debug\"}},\n  \"buildConfigs\": {\"debug\": {}},\n  \"worktrees\":",
                    StringComparison.Ordinal)
                .Replace("\"root\": \".worktrees\" }", "\"root\": \".worktrees\", \"pathLimit\": 480 }", StringComparison.Ordinal));
    }

    /// <summary>
    /// The test service a step's measure tool is answered by, keeping every request it was asked and the process scope
    /// each ran under, and answering the leg's line a test sets - or a run cut off, a run with no line, or a refusal. The
    /// line of a run that passed tells each test named passed, as this build's run does.
    /// </summary>
    private sealed class MeasuredTests : DssHarness.Core.Application.Legs.ITestLegs
    {
        public List<DssHarness.Core.Application.Legs.TestLegsRequest> Asked { get; } = [];

        /// <summary>The process scope each request ran under, in order; null for one that ran under none.</summary>
        public List<DssHarness.Core.Processes.ProcessScope?> Scopes { get; } = [];

        /// <summary>The verdict the leg's line comes to.</summary>
        public DssHarness.Core.Execution.LegVerdict Verdict { get; set; } = DssHarness.Core.Execution.LegVerdict.Passed;

        /// <summary>What the leg's line says.</summary>
        public string Detail { get; set; } = "the tests passed";

        /// <summary>Whether the run was cut off before it finished.</summary>
        public bool Cancelled { get; set; }

        /// <summary>Whether the run reached no leg's line.</summary>
        public bool NoLine { get; set; }

        /// <summary>How a run again of the red tests a request names comes out, by the run's number, from 1.</summary>
        public Func<int, DssHarness.Core.Testing.Affected.LegAgainTest[]>? Again { get; set; }

        /// <summary>The tests the leg's line names red.</summary>
        public string[] Red { get; set; } = [];

        /// <summary>The refusal the run throws, where a test sets one.</summary>
        public HarnessException? Refusal { get; set; }

        /// <summary>What a test does while the run works, given the request and the run, before its line is answered.</summary>
        public Action<DssHarness.Core.Application.Legs.TestLegsRequest, DssHarness.Core.Execution.RunId>? WhileItRuns { get; set; }

        public Task<DssHarness.Core.Runs.LegRunResult> RunAsync(DssHarness.Core.Application.Legs.TestLegsRequest request, DssHarness.Core.Execution.RunId run, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            Scopes.Add(DssHarness.Core.Processes.ProcessScope.Current);

            if (Refusal is { } refusal)
            {
                throw refusal;
            }

            WhileItRuns?.Invoke(request, run);

            var passed = Verdict == DssHarness.Core.Execution.LegVerdict.Passed;

            return Task.FromResult(new DssHarness.Core.Runs.LegRunResult(
                "test",
                run,
                $"/runs/{run.Value}",
                DssHarness.Core.Execution.LedgerReport.From(
                    NoLine
                        ? []
                        : [
                            new()
                            {
                                Leg = request.LegNames is [var leg] ? leg : "windows",
                                Verdict = Verdict,
                                Duration = TimeSpan.Zero,
                                Detail = Detail,
                                LogTail = ["last line of the run"],
                                Again = request.Again is null ? null : Again?.Invoke(Asked.Count),
                                Red = Red.Length == 0 ? null : new([.. Red.Select(test => new DssHarness.Core.Testing.LegRedTest(test))]),
                                Asked = passed && request.Tests is DssHarness.Core.Testing.Affected.NamedTestsAsk named
                                    ? [.. named.Tests.Select(test => new DssHarness.Core.Testing.Affected.LegAgainTest(test, null, DssHarness.Core.Testing.Affected.AgainOutcomes.Passed))]
                                    : null,
                            },
                        ],
                    0),
                passed ? 0 : 20,
                Cancelled ? "the run was cut off" : passed ? "the run passed" : "the run did not pass",
                Cancelled,
                [],
                []));
        }
    }

    /// <summary>The kit's slot, as the runner reads it.</summary>
    /// <summary>
    /// The kit's configuration on the client that starts a program of its own (<c>claude-code</c>), the program its slot
    /// names one found on this machine that answers a version - dotnet: the update service a step makes it ready by, and
    /// the program.
    /// </summary>
    /// <param name="kit">The kit.</param>
    private static async Task<(ClaudeCodeUpdateService Updates, string Program)> ClaudeCodeReadyAsync(OrchestrationKit kit)
    {
        var where = kit.Harness.Platform.Current == DssHarness.Core.Platform.PlatformId.Windows ? "where.exe" : "which";
        var found = await kit.Harness.ProcessRunner.RunAsync(new DssHarness.Core.Processes.ProcessRequest { FileName = where, Arguments = ["dotnet"] }, Token);
        var named = found.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();

        File.WriteAllText(
            Path.Combine(kit.Main, ".harness-config", "config.json"),
            File.ReadAllText(Path.Combine(kit.Main, ".harness-config", "config.json")).Replace("\"client\": \"claude-api\"", "\"client\": \"claude-code\""));
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "a.env"), $"ANTHROPIC_KEY=sk-test-one\nCLAUDE_EXECUTABLE={named}\n");
        kit.Harness.FilePermissions.ProtectSecret(Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "a.env"));

        return (new ClaudeCodeUpdateService(
            kit.Harness.ProcessTable,
            kit.Harness.ProcessRunner,
            kit.Harness.FileSystem,
            kit.Harness.FilePermissions,
            kit.Harness.Platform,
            kit.Harness.Identity,
            Keys(kit)), named);
    }

    private static AgentKeyStore Keys(OrchestrationKit kit)
        => new(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform);

    /// <summary>The workflow the run of a reason step runs where a test names no other.</summary>
    private static readonly WorkflowDefinition Orienting = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: orient\n    type: orient\n");

    /// <summary>The run a reason step is asked with, with what a test changes of it.</summary>
    private static FlowStepRun Run(
        OrchestrationKit kit,
        string? prompt = "Plan the work.",
        string? agent = null,
        FlowMadeAgent? made = null,
        IReadOnlyList<FlowWorkedFrom>? workedFrom = null,
        string? handoff = null,
        int attempt = 1,
        IReadOnlyList<FlowAnswerGiven>? answers = null,
        bool ask = false,
        int? askRounds = null,
        IReadOnlyList<FlowWorkedFrom>? goesOnWith = null)
        => new FlowStepRun(
            new WorkflowStep { Name = "think", Type = "reason", Prompt = "prompts/plan.md", Outputs = "schemas/plan.schema.json", Ask = ask, AskRounds = askRounds },
            "think",
            attempt,
            FlowValue.Missing,
            null,
            null,
            answers ?? [],
            new NoEvents(),
            handoff,
            Issue: null,
            Visit: 1,
            new FlowRunPlace(kit.Main, "o1", StartCommit: null, Orienting),
            Read: null,
            made,
            agent,
            Target: null,
            workedFrom,
            Prompts: new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal) { ["prompt"] = Filled(prompt ?? string.Empty) },
            PromptValues: new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["prompt"] = prompt is { Length: > 0 } ? [prompt] : [] })
        {
            Held = SpeltRun.HeldOf(new FlowRunPlace(kit.Main, "o1", StartCommit: null, Orienting)),
            GoesOnWith = goesOnWith ?? [],
        };

    /// <summary>
    /// A prompt as the engine hands it to the runner, filled around its skills: each name <paramref name="values"/>
    /// holds read by its root as a run's expressions read it, every other name reading nothing.
    /// </summary>
    /// <param name="prompt">The prompt file's text.</param>
    /// <param name="values">What each root reads; none where the prompt reads nothing but skills.</param>
    private static IReadOnlyList<FlowTemplate.Piece> Filled(string prompt, IReadOnlyDictionary<string, JsonNode?>? values = null)
        => FlowTemplate.FillAroundSkills(
                prompt,
                path => values is not null && values.TryGetValue(path.Root, out var value) ? new(FlowValue.Of(value), 0) : new(FlowValue.Missing, 0),
                out var problem)
            ?? throw new InvalidOperationException(problem);

    /// <summary>
    /// The agents' configuration is read when each step starts, as its prompts are, and kept in that step's policy.json:
    /// the ground as resolved - its restrictions from every source at once, the worktree rules and the protected paths -
    /// the web search it asks, and what it runs on, each entry of its order with the key's name alone and never a value.
    /// </summary>
    [Fact]
    public async Task AStepsPolicy_KeptInItsRecords_AsTheConfigurationStoodWhenItStarted()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);

        // A restriction from the configuration and one from the step, to read each with where it stands.
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"worktrees\":", "\"agentPolicy\": { \"restrictions\": [\"Read(secrets/**)\"] },\n  \"worktrees\":", StringComparison.Ordinal));
        var run = Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { WorksIn = "a9" };
        run = run with { Step = run.Step with { Restrictions = ["Write(gen/**)"] } };

        var result = await Runner(kit, agents).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);

        var policyFile = Assert.Single(Directory.EnumerateFiles(kit.Layout.Directory, "policy.json", SearchOption.AllDirectories));
        var kept = File.ReadAllText(policyFile);

        // The slot's key is named, never its value: nothing of the slot's secret is in the run's kept records.
        Assert.DoesNotContain("sk-test-one", kept, StringComparison.Ordinal);

        var policy = JsonNode.Parse(kept)!;

        // The configuration holds the worktree rules and the protected paths on where nothing is said: the record says
        // the policy as resolved, the configuration's own defaults among it.
        Assert.True(policy["agentPolicy"]!["worktreeRules"]!.GetValue<bool>());
        Assert.True(policy["agentPolicy"]!["protectedPaths"]!.GetValue<bool>());
        Assert.Equal(["Read(secrets/**) (config)", "Write(gen/**) (agent)"], policy["agentPolicy"]!["restrictions"]!.AsArray().Select(one => one!.GetValue<string>()).Order(StringComparer.Ordinal));

        // The search the step asks, as its search names it: with none named, every source the configuration holds on.
        Assert.Equal(
            DssHarness.Core.Web.Search.WebSearchSources.Of(kit.Harness.ConfigStore.Load(config), DssHarness.Core.Web.Search.WebSearchKinds.OfThisBuild).Chosen(null).Select(source => source.Name),
            policy["agentWebSearch"]!["sources"]!.AsArray().Select(source => source!.GetValue<string>()));

        Assert.Equal(
            """[{"provider":"anthropic","model":"claude-opus-5-5","client":"claude-api","key":"ANTHROPIC_KEY","effort":null}]""",
            policy["runsOn"]!.ToJsonString());
    }

    /// <summary>
    /// A step's search names the sources its web_search asks: an edit of the configuration that takes a source it names
    /// away refuses the step's start with V55's words, as a configuration that no longer reads does - and the step runs
    /// again once the configuration names the source.
    /// </summary>
    [Fact]
    public async Task ASearchThatNoLongerReads_RefusesTheStepsStart_WithTheValidatorsWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);

        OrchestrationKit.Write(
            kit.Main,
            Path.Combine(".harness-config", "config.json"),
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
                  "models": [
                    { "code": "claude-opus-5-5", "name": "Opus", "tiers": ["best"], "efforts": ["high"], "contextTokens": 200000, "maxOutputTokens": 32000 }
                  ]
                }
              ],
              "tierConfig": { "best": ["claude-opus-5-5"] },
              "defaults": { "agentTier": "best" },
              "agentWebSearch": {
                "sources": {
                  "alpha": { "kind": "json-api", "description": "Alpha's answers", "url": "https://alpha.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }
                }
              }
            }
            """);

        var step = Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with
        {
            WorksIn = "a9",
            Step = new WorkflowStep { Name = "think", Type = "reason", Prompt = "prompts/plan.md", Search = ["alpha"] },
        };

        Assert.True((await Runner(kit, agents).RunAsync(step, Token)).Passed);

        // The side-task's edit: the source taken away, the rest of the configuration whole.
        OrchestrationKit.Write(
            kit.Main,
            Path.Combine(".harness-config", "config.json"),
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
                  "models": [
                    { "code": "claude-opus-5-5", "name": "Opus", "tiers": ["best"], "efforts": ["high"], "contextTokens": 200000, "maxOutputTokens": 32000 }
                  ]
                }
              ],
              "tierConfig": { "best": ["claude-opus-5-5"] },
              "defaults": { "agentTier": "best" },
              "agentWebSearch": {
                "sources": {
                  "beta": { "kind": "json-api", "description": "Beta's answers", "url": "https://beta.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }
                }
              }
            }
            """);

        var refused = await Runner(kit, agents).RunAsync(step with { Attempt = 2 }, Token);

        Assert.False(refused.Passed);
        Assert.Equal(HarnessExit.ConfigInvalid, refused.Exit);
        Assert.StartsWith("'think' searches 'alpha', which is no source or tag of agentWebSearch", refused.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step the engine named a read-only agent for is given one - made, with a tree of its own at the main checkout's
    /// HEAD - and worked as: its workspace is that tree, it writes the tree and its work directory, reads the main
    /// checkout besides, and the request carries the agent's name. The engine stores the agent it named as the one the
    /// step works in, so the run hands both: the making answers an agent already live as already made, and the step works
    /// as it.
    /// </summary>
    [Fact]
    public async Task AStepTheEngineNamedAnAgentFor_IsGivenItMadeReadOnly_AndWorkedAs()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var tree = kit.Worktree("a9");

        // The engine stores the agent it named as the one the step works in, so the run hands both.
        var result = await Runner(kit, agents).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { WorksIn = "a9" }, Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Equal("a9", asked.Agent);
        Assert.NotNull(kit.Record("a9"));
        Assert.True(kit.Record("a9").Reads);
        Assert.Equal(tree, asked.Workspace.Worktree);
        Assert.Equal(tree, asked.Workspace.WorkingDirectory);
        Assert.Equal(kit.Main, asked.Workspace.MainCheckout);
        Assert.Equal(kit.Layout.WorkDirectory("a9"), asked.Workspace.WorkDirectory);

        // What it downloads is kept by when the run's own record says it began, and is a root it reads.
        var downloads = DssHarness.Core.Repository.RunDownloads.OfRun(kit.Main, kit.Layout.Name, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!.CreatedAt);
        Assert.Equal(downloads, asked.Workspace.Downloads);
        Assert.Contains(downloads.Directory, asked.Ground!.ReadRoots);

        // Another's folder by that name is no root of its agents.
        Directory.CreateDirectory(downloads.Directory);
        File.WriteAllText(Path.Combine(downloads.Directory, ".run"), "side-task 'x', begun then\n");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { WorksIn = "a9" }, Token)).Passed);
        Assert.DoesNotContain(downloads.Directory, agents.Asked[^1].Ground!.ReadRoots);
        Assert.Null(asked.Ground!.ReporterRoot);
        Assert.Contains(kit.Main, asked.Ground!.ReadRoots);
        Assert.Equal([tree, kit.Layout.WorkDirectory("a9")], asked.Ground!.WritableRoots);

        var again = await Runner(kit, agents).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { WorksIn = "a9", Attempt = 2 }, Token);

        Assert.True(again.Passed, again.Error);
        Assert.Equal("a9", agents.Asked[1].Agent);
    }

    /// <summary>
    /// A step the engine makes its read-only agent for works in the tree as its making left it: the making records the
    /// attempt it was made for, so the step never brings the tree to the main checkout's HEAD again. In an engine's session
    /// that located its main checkout, the step starts the git of the making alone, each untranslated, and gh no more than
    /// once - for its login, where this machine has a gh.
    /// </summary>
    [Fact]
    public async Task AStepsOwnReadOnlyAgent_IsWorkedInAsItsMakingLeftIt_TheStepStartingTheGitOfTheMakingAlone()
    {
        using var temp = new TempDirectory();
        CountingProcesses? counted = null;
        var (kit, agents) = await ReadyAsync(temp, inner => counted = new CountingProcesses(inner));

        using var session = DssHarness.Core.Execution.EngineSession.Begin();

        // The engine's session locates its main checkout as it begins.
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var from = counted!.Started.Count;

        var result = await Runner(kit, agents).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { WorksIn = "a9" }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(new AgentReadiedFor("think", 1), kit.Record("a9").ReadiedFor);

        var started = counted.Started.Skip(from).ToList();

        var gits = started.Where(request => request.FileName == "git").ToList();
        var others = started.Except(gits).Select(CountingProcesses.Named).ToList();

        Assert.Equal(SessionTreesTests.Made(listed: kit.Harness.PathBudget.Bounds()), gits.Select(CountingProcesses.Named));
        // Untranslated, but the checkout the agent's tree is made with, which git runs hooks for: it keeps the person's locale.
        Assert.All(gits, git => Assert.Equal(CountingProcesses.Named(git) == "git checkout" ? null : DssHarness.Core.Git.GitOwnSettings.Locale, git.Environment.GetValueOrDefault(DssHarness.Core.Git.GitOwnSettings.LocaleVariable)));
        Assert.True(others is [] or ["gh auth"], string.Join(", ", others));
    }

    /// <summary>
    /// A launch starts a process of the agent's where an entry its order may serve from is on the client that starts one -
    /// claude-code - never where that client's entries are all passed over, nor on API clients alone.
    /// </summary>
    [Fact]
    public void ALaunchStartsAProcessOfTheAgents_WhereAnEntryItMayServeFromIsOnClaudeCode()
    {
        var api = new AgentRunEntry("claude-opus-5-5", "anthropic", "claude-api", "ANTHROPIC_KEY", null, Usable: true);
        var code = new AgentRunEntry("claude-opus-5-5", "anthropic", ClaudeCodeClient.ClientName, null, null, Usable: true);
        var passedOver = code with { Usable = false, WhyNot = "claude is not here" };

        Assert.Equal(
            (true, true, false, false, false),
            (ReasonLaunch.StartsAProcess([code]), ReasonLaunch.StartsAProcess([api, code]), ReasonLaunch.StartsAProcess([passedOver, api]), ReasonLaunch.StartsAProcess([api]), ReasonLaunch.StartsAProcess([])));
    }

    /// <summary>
    /// A step whose order starts no process of the agent's - an API client's - is never asked of the isolation: it starts
    /// on any machine, its record saying it needs none. One whose order starts Claude Code's process asks it of the step's
    /// own ground and its own directory, and where the machine has none starts under either mode all the same, its request
    /// carrying why it runs with no isolation of the operating system's - under required, that nothing it writes is built,
    /// tested or run here.
    /// </summary>
    [Fact]
    public async Task AStepWithNoIsolation_StartsUnderEitherMode_SayingWhy_AndOneOnAnApiClientAsksNone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var isolation = TestIsolation.Unavailable("bubblewrap is not here", "install it");

        var api = await Runner(kit, agents, isolation: isolation).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { WorksIn = "a9" }, Token);

        Assert.True(api.Passed, api.Error);
        Assert.Empty(isolation.Asked);
        Assert.Equal(
            (DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess, (string?)null),
            (agents.Asked.Single().Isolation!.Record.None, agents.Asked.Single().Isolation!.Notice));

        var (updates, _) = await ClaudeCodeReadyAsync(kit);
        var required =await Runner(kit, agents, updates, isolation).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5"), attempt: 2) with { WorksIn = "a9" }, Token);

        Assert.True(required.Passed, required.Error);
        Assert.Equal(
            "agentPolicy.isolation is \"required\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; install it",
            agents.Asked[1].Isolation!.Notice);

        var (ground, launchDirectory) = Assert.Single(isolation.Asked);

        Assert.Equal([kit.Worktree("a9"), kit.Layout.WorkDirectory("a9")], ground.WritableRoots);
        Assert.Equal(kit.Layout.InstanceDirectory("think", "a9"), launchDirectory);

        var preferred = new TestIsolation((_, _) => new DssHarness.Core.Agents.Isolation.LaunchIsolation("preferred", null, "bubblewrap is not here", "install it"));
        var ran = await Runner(kit, agents, updates, preferred).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5"), attempt: 3) with { WorksIn = "a9" }, Token);

        Assert.True(ran.Passed, ran.Error);
        Assert.Equal(
            "agentPolicy.isolation is \"preferred\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's; install it",
            agents.Asked[2].Isolation!.Notice);
    }

    /// <summary>
    /// The step's model is resolved with its definition below its own and its order built: the serving entry first,
    /// its credential read from the slot, and the request's model the step's own.
    /// </summary>
    [Fact]
    public async Task TheStepsModelIsResolved_AndItsOrderBuilt_WithItsCredentialReadFromTheSlot()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "planner.md"), "---\nname: planner\ndescription: plans\n---\nYou plan.\n");

        var step = new WorkflowStep { Name = "think", Type = "reason", Agent = "planner", Prompt = "prompts/plan.md", Outputs = "schemas/plan.schema.json" };
        var run = Run(kit, agent: "reader") with { Step = step };
        var result = await Runner(kit, agents).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Equal("You plan.\n", asked.SystemPrompt);
        Assert.Equal("claude-opus-5-5", asked.Model);
        Assert.Equal("claude-api", asked.Client);
        Assert.Equal("claude-opus-5-5", asked.Order!.Single().Model);
        Assert.Equal("ANTHROPIC_KEY", asked.Order!.Single().Key);
        Assert.True(asked.Order!.Single().Usable);
        Assert.Equal("sk-test-one", asked.Order!.Single().Credential!.Keys[0].Value);
        Assert.Null(asked.OwnFrom);

        // Beside another agent given the same prompt, its task is shared with it, and its request says so.
        var beside = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: both
                steps:
                  - { name: think, type: reason, agent: planner, prompt: prompts/plan.md, outputs: schemas/plan.schema.json }
                  - { name: other, type: reason, agent: other, prompt: prompts/plan.md, outputs: schemas/plan.schema.json }
            """);
        var shared = await Runner(kit, agents).RunAsync(
            run with { Place = new FlowRunPlace(kit.Main, "o1", StartCommit: null, beside), Declared = FlowScope.Of(beside).OfType("reason").First() },
            Token);

        Assert.True(shared.Passed, shared.Error);
        Assert.Equal(agents.Asked[1].Prompt.Length, agents.Asked[1].OwnFrom);
    }

    /// <summary>
    /// A prompt is an agent's own from where its template says so, never from where a value it was filled with holds the same
    /// line: a step whose template says nothing is sent as every other, whatever a request or a finding quotes, and one whose
    /// template says it is parted there, though what follows quotes the line again.
    /// </summary>
    [Theory]
    [InlineData("Do this: {task}", null)]
    [InlineData("Check it.\n\n## Your own part\n\nThe issue: {task}", "Check it.\n\n")]
    [InlineData("Do {task}\n\n## Your own part\n\nAnd this.", "Do one\n\n## Your own part\n\ntwo\n\n")]
    public async Task APromptIsParted_WhereItsTemplateSays_NeverWhereAValueHoldsTheLine(string template, string? shared)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "planner.md"), "---\nname: planner\ndescription: plans\n---\nYou plan.\n");
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { ["task"] = JsonValue.Create($"one\n\n{AgentPromptParts.OwnPart}\n\ntwo") };
        var run = Run(kit, agent: "reader") with
        {
            Step = new WorkflowStep { Name = "think", Type = "reason", Agent = "planner", Prompt = "prompts/plan.md", Outputs = "schemas/plan.schema.json" },
            Prompts = new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal) { ["prompt"] = Filled(template, values) },
        };

        var result = await Runner(kit, agents).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Contains("two", asked.Prompt, StringComparison.Ordinal);
        Assert.Equal(shared, asked.OwnFrom is { } from ? asked.Prompt[..from] : null);
    }

    /// <summary>
    /// The step is given its run context, by the one owner of its words: that it may ask, and how often it still may - less
    /// what its answers of this attempt already spent - and the repository's legs. A step that may not ask is told so. Red
    /// where the request carries none, as every step's did while the shipped prompts sent it to look there.
    /// </summary>
    [Fact]
    public async Task TheStepIsGivenItsRunContext_WhetherItMayAsk_AndHowOftenItStillMay()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var silent = Run(kit, agent: "reader");
        var asking = silent with { Step = silent.Step with { Ask = true } };
        var config = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Config;

        async Task<string?> GivenAsync(FlowStepRun run)
        {
            var result = await Runner(kit, agents).RunAsync(run, Token);

            Assert.True(result.Passed, result.Error);
            Assert.Equal(StepRunContext.Of(config, agents.Asked[^1].Output, run.Place!.Definition), agents.Asked[^1].RunContext);
            return agents.Asked[^1].RunContext!.Split("\n\n")[0];
        }

        Assert.Equal("You may not ask the person: decide what is open yourself, and record each under assumptions.", await GivenAsync(silent));
        Assert.Equal("You may ask the person, under questions in your answer: 2 round(s) left.", await GivenAsync(asking));
        Assert.Equal(
            "You may ask the person, under questions in your answer: 1 round(s) left.",
            await GivenAsync(asking with { Answers = [new FlowAnswerGiven("q1", "answer", "left", "ask", Attempt: 1)] }));
    }

    /// <summary>
    /// A key a provider refused one step is passed over by the next step of the same session of the run, kept in the run's
    /// directory by its name alone; a run resumed - another owner's session - asks it again, and a run with no owner keeps
    /// none. Red where each step of a run asks the refused key first again.
    /// </summary>
    [Fact]
    public async Task AKeyRefusedToOneStep_IsPassedOverByTheRunsNext_AndAskedAgainOnceResumed()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var store = kit.Harness.OrchestrationStore;
        var owner = new RunOwner("this-machine", 4242, new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero));

        async Task<(bool, string?)> EntryAsync(bool refuses)
        {
            agents.Answer = step =>
            {
                if (refuses)
                {
                    step.RefusedKeys!.Refused("ANTHROPIC_KEY");
                }

                return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
            };

            await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);
            var entry = Assert.Single(agents.Asked[^1].Order!);
            return (entry.Usable, entry.WhyNot);
        }

        await EntryAsync(refuses: true);
        Assert.False(File.Exists(kit.Layout.RefusedKeysFile));

        store.WriteOwner(kit.Layout, owner);
        Assert.Equal((true, null), await EntryAsync(refuses: true));
        Assert.Equal((false, "its key ANTHROPIC_KEY was refused earlier in this run"), await EntryAsync(refuses: false));

        var kept = await File.ReadAllTextAsync(kit.Layout.RefusedKeysFile, Token);
        Assert.Contains("\"key\":\"ANTHROPIC_KEY\"", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-test-one", kept, StringComparison.Ordinal);

        // An owner whose process has gone runs no session, so whoever asks from outside the run passes no key over.
        var here = kit.Harness.Identity;
        var gone = new RunOwner(here.CurrentMachine, here.CurrentId, owner.StartedAt, "a stamp of a process that ended", here.CurrentSystem);
        var keys = new FlowRefusedKeys(kit.Harness.FileSystem, store, TimeProvider.System);
        store.WriteOwner(kit.Layout, gone);
        keys.RecordingIn(kit.Layout, gone)!.Refused("ANTHROPIC_KEY");
        Assert.Equal(["ANTHROPIC_KEY"], keys.Of(kit.Layout, store.ReadOwner(kit.Layout)));
        Assert.Empty(keys.Of(kit.Layout, new FlowRunOwner(store, here).Live(kit.Layout)));

        store.WriteOwner(kit.Layout, owner with { StartedAt = owner.StartedAt.AddMinutes(1) });
        Assert.Equal((true, null), await EntryAsync(refuses: false));
    }

    /// <summary>
    /// Each skill the prompt names is looked up again where the step starts, its folder copied whole into what the step's
    /// agent is handed, in the step's own directory, and its block put where the placeholder stood - its
    /// <c>${CLAUDE_SESSION_ID}</c> the id the run's first session begins as, which the request hands the client - and the
    /// skill recorded on the request, for the step's stream to say what it was given.
    /// </summary>
    [Fact]
    public async Task EachSkillThePromptNames_IsHandedOver_AndItsBlockPutInThePrompt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        const string text = "---\ndescription: how to plan\n---\nPlan in steps, session ${CLAUDE_SESSION_ID}.\n";
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "skills", "planning", "SKILL.md"), text);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "skills", "planning", "ways.md"), "Three ways.\n");

        var handed = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill.planning}.", made: new FlowMadeAgent("a9", "claude-opus-5-5")), Token);

        Assert.True(handed.Passed, handed.Error);
        var asked = agents.Asked.Single();
        var copied = Path.Combine(OrchestratorLayout.HandedDirectory(kit.Layout.InstanceDirectory("think", "a9")), "skills", "planning");
        Assert.True(Guid.TryParseExact(asked.SessionId, "D", out _), asked.SessionId);
        Assert.Equal(
            $"Plan with <skill name=\"planning\" from=\".harness-config/skills\" directory=\"{copied}\">\nFiles this skill refers to are in that directory. Read them from there.\n\nPlan in steps, session {asked.SessionId}.\n\n</skill>.",
            asked.Prompt);
        Assert.Equal(text, OrchestrationKit.Read(copied, "SKILL.md"));
        Assert.Equal("Three ways.\n", OrchestrationKit.Read(copied, "ways.md"));

        var skill = Assert.Single(asked.Skills);
        var found = new AgentSkills(kit.Harness.FileSystem, kit.Harness.Platform, kit.Main).Find("planning")!;
        Assert.Equal(
            new AgentSkill("planning", ".harness-config/skills", Path.Combine(kit.Main, ".harness-config", "skills", "planning", "SKILL.md"), found.Digest!, found.FolderDigest!, copied),
            skill);

        // The step's result carries what its agent was given, for the step's own record to name it - and an agent that
        // never started was given nothing.
        Assert.Equal([skill], handed.Skills);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing, Error: "no key");

        var notStarted = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill.planning}.", made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { Attempt = 2 }, Token);

        Assert.Equal((false, HarnessExit.Refused), (notStarted.Passed, notStarted.Exit));
        Assert.Empty(notStarted.Skills);
    }

    /// <summary>
    /// What the step's agent is handed is never written where it writes: a link planted in its work
    /// directory, where a skill's copy would go, leads no write of the tool's out of the places it writes - the copy is in
    /// the step's own directory, which the agent reads, and what the link leads to is untouched.
    /// </summary>
    [Fact]
    public async Task ALinkPlantedInTheWorkDirectory_LeadsNoCopyOfASkillOutOfIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "skills", "planning", "SKILL.md"), "---\ndescription: how to plan\n---\nPlan in steps.\n");
        var work = kit.Layout.WorkDirectory("a9");
        Directory.CreateDirectory(work);
        TestLinks.DirectoryLink(Path.Combine(work, "skills"), outside.Path);

        var handed = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill.planning}.", made: new FlowMadeAgent("a9", "claude-opus-5-5")), Token);

        Assert.True(handed.Passed, handed.Error);
        var directory = OrchestratorLayout.HandedDirectory(kit.Layout.InstanceDirectory("think", "a9"));
        Assert.Equal(Path.Combine(directory, "skills", "planning"), Assert.Single(agents.Asked.Single().Skills).Folder);
        Assert.Contains(directory, agents.Asked.Single().Ground!.ReadRoots);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside.Path));
    }

    /// <summary>
    /// What a skill the prompt names cannot be handed for refuses the step with the configuration's code, as the
    /// definition's check refuses it - one that is not there, one whose name reaches past the places it is looked for
    /// in, one named by no name, and one that asks a tool of a capability the agent has not - each said whole.
    /// </summary>
    [Fact]
    public async Task ASkillThatCannotBeHanded_RefusesTheStep_AsTheConfigurations()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var skills = new AgentSkills(kit.Harness.FileSystem, kit.Harness.Platform, kit.Main);

        var missing = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill.nosuch}.", agent: "reader"), Token);

        Assert.Equal((false, HarnessExit.ConfigInvalid), (missing.Passed, missing.Exit));
        Assert.Equal($"'think' prompt names {{skill.nosuch}}, and {skills.Missing("nosuch")}", missing.Error);

        var beyond = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill.a/../../x}.", agent: "reader"), Token);

        Assert.Equal((false, HarnessExit.ConfigInvalid), (beyond.Passed, beyond.Exit));
        Assert.Equal(
            "'think' prompt names {skill.a/../../x}, which is no skill's name: a skill is named by its folder's name alone, in letters, digits, '-' and '_', a '.' between two words",
            beyond.Error);

        var unnamed = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill}.", agent: "reader"), Token);

        Assert.Equal((false, HarnessExit.ConfigInvalid), (unnamed.Passed, unnamed.Exit));
        Assert.Equal("'think' prompt names {skill} alone: name one - {skill.<name>} names it by its folder's name", unnamed.Error);

        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "skills", "searching", "SKILL.md"), "---\ndescription: how to search\nallowed-tools: Edit\n---\nSearch.\n");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "narrow.md"), "---\nname: narrow\ndescription: narrow\ncapabilities: [read]\n---\nYou work without the web.\n");
        var narrow = new WorkflowStep { Name = "think", Type = "reason", Agent = "narrow", Prompt = "prompts/plan.md", Outputs = "schemas/plan.schema.json" };

        var withoutWrite = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Plan with {skill.searching}.", agent: "reader") with { Step = narrow }, Token);

        Assert.Equal((false, HarnessExit.ConfigInvalid), (withoutWrite.Passed, withoutWrite.Exit));
        Assert.Equal(
            $"skill 'searching' ('{Path.Combine(kit.Main, ".harness-config", "skills", "searching", "SKILL.md")}') cannot be used by step 'think': it asks for the tool 'Edit', and agent 'narrow' has no 'write' capability",
            withoutWrite.Error);
        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// The prompt the engine filled is never read as a template again: a value's braces - a red leg's JSON - and a skill
    /// a value names stand as the value holds them, and only the skills the prompt file itself names are handed over.
    /// </summary>
    [Fact]
    public async Task ThePromptTheEngineFilled_IsNeverReadAgain_AValuesBracesStand()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var red = JsonValue.Create("the {item} test failed, {{left}} as {skill.x} said");

        var run = Run(kit, agent: "reader") with
        {
            Prompts = new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal)
            {
                ["prompt"] = Filled("Fix what {red}.", new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { ["red"] = red }),
            },
        };
        var result = await Runner(kit, agents).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal("Fix what the {item} test failed, {{left}} as {skill.x} said.", agents.Asked.Single().Prompt);
        Assert.Empty(agents.Asked.Single().Skills);
    }

    /// <summary>
    /// A step that goes on with another's work is the same agent going on: it works by the definition, the client, the
    /// writes and the web search of the step its chain of work began with - none of which it names - the definition's
    /// system prompt sent, its limits held, its capabilities on the ground and its <c>web_search</c> asking the sources
    /// that step's <c>search</c> picks, with its own effort beside them.
    /// </summary>
    [Fact]
    public async Task AStepThatGoesOnWithAnothersWork_WorksByTheDefinitionItsChainBeganWith()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "planner.md"), "---\nname: planner\ndescription: plans\ncapabilities: [read, run, web]\nmaxTurns: 7\nstallSeconds: 90\n---\nYou plan.\n");
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            "name: flow\nsteps:\n"
                + "  - name: plan\n    type: reason\n    agent: planner\n    client: claude-code\n    writes: [src/**]\n    search: [npm]\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n"
                + "  - name: go-on\n    type: reason\n    resume: plan\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n"
                + "  - name: think\n    type: reason\n    resume: go-on\n    effort: high\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var run = Run(kit, agent: "reader");

        var result = await Runner(kit, agents).RunAsync(run with { Step = definition.Steps.Single(step => step.Name == "think"), Place = run.Place! with { Definition = definition } }, Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Equal(("planner", "You plan.\n", "claude-code", "high"), (asked.AgentDefinition, asked.SystemPrompt, asked.Client, asked.Effort));
        Assert.Equal((7, 90), (asked.Limits.MaxTurns, asked.Limits.StallSeconds));
        Assert.Equal([AgentCapability.Read, AgentCapability.Run, AgentCapability.Web], asked.Ground!.Capabilities);
        Assert.Equal(["src/**"], asked.Ground.Writes);
        Assert.Equal(["npm"], asked.WebSearch!.Sources.Select(source => source.Name));
    }

    /// <summary>
    /// A step's launch is built as every launch's is: the tool's own Claude Code directory and the places the user keeps
    /// credentials in among those no action of its agent reaches, whatever client it is on; every secret the slot answers in its mask; and the retries its workflow
    /// allows a step.
    /// </summary>
    [Fact]
    public async Task AStepsLaunch_KeepsTheToolsClaudeDirectory_AndMasksTheSlotsSecrets()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Equal([new ClaudeTranscripts(kit.Harness.FileSystem, kit.Harness.Platform).ConfigDirectory], asked.Ground!.Hidden.ClaudeCodeDirectories);
        Assert.Contains(Path.Combine(kit.Harness.Platform.HomeDirectory, ".ssh"), asked.Ground.Hidden.CredentialPlaces.Select(place => place.Path));
        Assert.Equal($"the key {DssHarness.Core.Runners.ActionValues.Mask}", asked.Mask!.Redact("the key sk-test-one"));
        Assert.Equal(WorkflowDefinition.DefaultMaxRetries, asked.Retries);
    }

    /// <summary>
    /// The issues a step's answer reports were there before the run are the step's own, each as its output spells it -
    /// a list of places joined - for the triage its <c>onPreExisting</c> names.
    /// </summary>
    [Fact]
    public async Task TheIssuesAnAnswerReportsWereThereBefore_AreTheStepsOwn()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(
            AgentRunStatus.Completed,
            StructuredOutput: """{"preExisting":[{"title":"flaky test","description":"fails one run in ten","where":["tests/a.cs","tests/b.cs"],"evidence":"3 of 30 runs","blocks":true}]}""");

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal([new FlowPreExistingReport("flaky test", "fails one run in ten", "tests/a.cs, tests/b.cs", "3 of 30 runs", Blocks: true)], result.PreExisting);
    }

    /// <summary>
    /// The run's look at the issues it holds is handed to the step's agent as its search_issues - the very look the engine
    /// gave the step, of a reason step that reports issues and of a triage alike - and a step given none hands its agent
    /// none. Red where the runner leaves the look out of what it asks of the agent (ReasonStepRunner).
    /// </summary>
    [Fact]
    public async Task TheRunsLookAtItsIssues_IsHandedToTheAgent_OfAReportingStepAndOfATriage()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        Func<string?, CancellationToken, Task<IReadOnlyList<string>>> reporting = (_, _) => Task.FromResult<IReadOnlyList<string>>(["pe-1: listed - a hole (src/a.cs)"]);
        Func<string?, CancellationToken, Task<IReadOnlyList<string>>> triaging = (_, _) => Task.FromResult<IReadOnlyList<string>>([]);
        var run = Run(kit, agent: "reader");

        _ = await Runner(kit, agents).RunAsync(run with { Step = run.Step with { OnPreExisting = "triage" }, Issues = reporting }, Token);
        _ = await Runner(kit, agents).RunAsync(
            run with
            {
                Step = run.Step with { Name = "triage", Raised = WorkflowStep.RaisedByPreExisting },
                Instance = "triage",
                Issue = new FlowPreExistingReport("a hole", "it leaks", "src/a.cs", "a test", Blocks: false),
                Issues = triaging,
            },
            Token);
        _ = await Runner(kit, agents).RunAsync(run with { Step = run.Step with { Name = "plain" }, Instance = "plain" }, Token);

        Assert.Equal(3, agents.Asked.Count);
        Assert.Same(reporting, agents.Asked[0].Issues);
        Assert.Same(triaging, agents.Asked[1].Issues);
        Assert.Null(agents.Asked[2].Issues);
    }

    /// <summary>
    /// A step that files issues is handed the issues the repository keeps for later, its look at issues giving those after the
    /// run's own; a step that does not is handed none, and neither is one of a repository that keeps none. Red where the
    /// runner hands them whatever the step says (ReasonStepRunner).
    /// </summary>
    [Fact]
    public async Task AStepThatFilesIssues_IsHandedThoseTheRepositoryKeeps_AndNoOtherIs()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var issues = new FlowIssues(kit.Harness.OrchestrationStore, kit.Harness.AnchorRegistryService, kit.Harness.FileSystem);
        var run = Run(kit, agent: "ag") with { Issues = (_, _) => Task.FromResult<IReadOnlyList<string>>(["pe-1: listed - a hole (src/a.cs)"]) };
        var files = run with { Step = run.Step with { Access = "write", In = "ag", FilesIssues = true } };

        _ = await Runner(kit, agents, issues: issues).RunAsync(files, Token);

        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"worktrees\":", "\"anchors\": { \"citationRoots\": [\"src\"] },\n  \"worktrees\":", StringComparison.Ordinal));
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new DssHarness.Core.Anchors.AnchorWriteRequest("D-OLD-THING-ONE", "P3", "An old thing"), dryRun: false, Token);

        _ = await Runner(kit, agents, issues: issues).RunAsync(files with { Instance = "files" }, Token);
        _ = await Runner(kit, agents, issues: issues).RunAsync(files with { Instance = "none", Step = files.Step with { FilesIssues = null } }, Token);

        Assert.Equal([false, true, false], agents.Asked.Select(asked => asked.KeptIssues is not null));
        Assert.Equal(["pe-1: listed - a hole (src/a.cs)", "D-OLD-THING-ONE: kept for later, open - An old thing"], await agents.Asked[1].Issues!(null, Token));
        Assert.Same(run.Issues, agents.Asked[2].Issues);
    }

    /// <summary>
    /// A step that stands in a work item is given the look at the other slices, and one that stands in none is not. Red where
    /// the runner gives it whatever the step stands in (ReasonStepRunner).
    /// </summary>
    [Fact]
    public async Task AStepOfAWorkItem_IsGivenTheLookAtTheOtherSlices_AndNoOtherIs()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var run = Run(kit, agent: "reader");

        _ = await Runner(kit, agents).RunAsync(run with { Instance = $"{ItemSteps.One}.implement" }, Token);
        _ = await Runner(kit, agents).RunAsync(run with { Instance = "plan" }, Token);

        Assert.Equal([true, false], agents.Asked.Select(asked => asked.Slices is not null));
    }

    /// <summary>
    /// A step that writes its work item's code is given the tool that sends notes, and the notes its work was given before
    /// where its attempt begins anew; one that only reads is given no such tool.
    /// </summary>
    [Fact]
    public async Task AStepThatWritesItsItem_IsGivenTheNoteTool_AndWhatItsWorkWasToldBefore()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var run = Run(kit, agent: "reader") with { Instance = $"{ItemSteps.One}.implement" };
        var runner = Runner(kit, agents);

        _ = await runner.RunAsync(run with { WritesItsItem = true, NotesBefore = "told before" }, Token);
        _ = await runner.RunAsync(run, Token);

        Assert.Equal([(true, "told before"), (false, null)], agents.Asked.Select(asked => (asked.Notes is not null, asked.NotesBefore)));
    }

    /// <summary>What the engine posted to a cut-off attempt's agent counts as read where its stream says it was taken, and not where an answer begun before it ended after it was written.</summary>
    [Fact]
    public async Task ACutOffAttempt_SaysWhichMessagesItsAgentRead()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        Priced(kit);
        await kit.CreateReadingAgentAsync("reader");
        var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.AgentStepDirectory("reader", "think"), new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new MessageSent("the first", AgentMessageKind.Note) { Id = "n1" });
        await stream.EmitAsync(new MessageTaken("n1"));
        await stream.EmitAsync(new MessageSent("the second", AgentMessageKind.Note) { Id = "n2" });
        await stream.EmitAsync(new AssistantMessage("Begun before the second was written.", []));
        stream.Dispose();

        Assert.Equal(["n1"], (await ((IFlowHandoffRunner)Runner(kit, agents)).AttemptOf(Run(kit, agent: "reader"), Token))!.MessagesRead);
    }

    /// <summary>
    /// A triage's answer that asks a person is judged by the registries' door as it is given, so its agent puts right what could
    /// not be filed before anybody is asked: told what is wrong, in the words of its own answer; an answer that may be filed, and
    /// one that asks nobody, is told nothing. So is it told what the run refuses of its answer, once that reads whole. Red where the refusal first comes at the run's end.
    /// </summary>
    [Fact]
    public async Task ATriagesAnswer_IsJudgedByTheRegistriesDoor_BeforeAPersonIsAsked()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"worktrees\":", "\"anchors\": { \"citationRoots\": [\"src\"] },\n  \"worktrees\":", StringComparison.Ordinal));
        var issues = new FlowIssues(kit.Harness.OrchestrationStore, kit.Harness.AnchorRegistryService, kit.Harness.FileSystem);
        var run = Run(kit, agent: "reader") with
        {
            MayFile = answer => answer["asks"]?.GetValue<string>() is { } solution ? [(answer["of"]?.GetValue<string>(), new FlowIssueToFile("triage", "Parser drops last line", "It is lost", solution, "P2", ["src/a.cs"]))] : [],
            AnswerRefused = (answer, _) => Task.FromResult<IReadOnlyList<string>>(answer["refused"] is null ? [] : ["its answer says no course"]),
        };

        Func<JsonNode, string, bool> judgedAfter = (_, _) => true;
        _ = await Runner(kit, agents, issues: issues).RunAsync(run with { AnswerJudgedAfter = judgedAfter }, Token);
        var judge = Assert.Single(agents.Asked).Output!.Corrections!;

        // Which of its members a check judges is told to whoever judges the answer before it.
        Assert.Same(judgedAfter, agents.Asked[0].Output!.JudgedAfter);

        Assert.Empty(await judge(new(new JsonObject())));
        Assert.Empty(await judge(new(new JsonObject { ["asks"] = "Read the rest of the buffer" })));
        Assert.Empty(await judge(new(new JsonObject { ["asks"] = "Close D-NOT-THERE first" }) { Unread = new HashSet<string> { "of" } }));
        var told = Assert.Single(await judge(new(new JsonObject { ["asks"] = "Close D-NOT-THERE first" })));
        Assert.StartsWith("the issue could not be filed as you word it, were the person to answer file - its problem is your description, and what remains your solution: ", told, StringComparison.Ordinal);
        Assert.Contains("D-NOT-THERE", told, StringComparison.Ordinal);
        Assert.Equal(["its answer says no course"], await judge(new(new JsonObject { ["refused"] = true })));
        Assert.Empty(await judge(new(new JsonObject { ["refused"] = true }) { Unread = new HashSet<string> { "of" } }));
        Assert.StartsWith("$.output.issue-2: the issue could not be filed", Assert.Single(await judge(new(new JsonObject { ["asks"] = "Close D-NOT-THERE first", ["of"] = "issue-2" }))), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step taken up between an answer sent back and the next is handed the output sent back last, so the members its next
    /// answer leaves out keep their values: where an answer goes on with its conversation, and where a crash cut the attempt and
    /// another begins. An attempt that ended completed, and a first one, hold none. Red where a resumed step's short answer is
    /// refused for what it left out.
    /// </summary>
    [Fact]
    public async Task AStepTakenUpBetweenTwoAnswers_KeepsWhatWasSentBack()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var step = Run(kit, agent: "reader");

        Assert.NotNull(step.Step.Outputs);
        _ = await Runner(kit, agents).RunAsync(step, Token);
        Assert.Null(agents.Asked[^1].Output!.Given.Output);

        await Say(new RunStarted(1), new OutputRepair(1, ["$.output.a: 1 is not a string"]) { Output = new JsonObject { ["a"] = "first" } }, new OutputCorrection(1, ["wrong"]) { Output = new JsonObject { ["a"] = "last" } });
        _ = await Runner(kit, agents).RunAsync(step with { Attempt = 2 }, Token);
        Assert.Equal("""{"a":"last"}""", agents.Asked[^1].Output!.Given.Output!.ToJsonString());

        _ = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)]), Token);
        Assert.Equal("""{"a":"last"}""", agents.Asked[^1].Output!.Given.Output!.ToJsonString());

        await Say(new RunFinished(AgentRunStatus.Completed));
        _ = await Runner(kit, agents).RunAsync(step with { Attempt = 2 }, Token);
        Assert.Null(agents.Asked[^1].Output!.Given.Output);

        async Task Say(params AgentEvent[] events)
        {
            using var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());

            foreach (var said in events)
            {
                await stream.EmitAsync(said);
            }
        }
    }

    /// <summary>
    /// The step's own stream is read by the store's one reader of it: a whole line that does not read refuses the
    /// attempt that goes on with it, in the reader's own words - never a stream read past the line - and leaves the
    /// engine's account of it nothing to say.
    /// </summary>
    [Fact]
    public async Task AStreamWithALineThatDoesNotRead_RefusesTheAttemptThatGoesOnWithIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.AgentStepDirectory("reader", "think");
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new AssistantMessage("I planned.", []));
        stream.Dispose();

        var lines = File.ReadAllLines(Path.Combine(directory, StoredStream.FileName));
        File.WriteAllText(Path.Combine(directory, StoredStream.FileName), $"{lines[0]}\nnot an event\n{lines[1]}\n");
        var unread = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadStepStream(directory));

        var refused = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)]), Token);

        Assert.Equal((false, HarnessExit.Refused, unread.Message), (refused.Passed, refused.Exit, refused.Error));
        Assert.False(refused.KeepsItsAnswer);
        Assert.Empty(agents.Asked);
        Assert.Null(((IFlowHandoffRunner)Runner(kit, agents)).Account(Run(kit, agent: "reader", handoff: "cut off")));
    }

    /// <summary>
    /// A step's stored stream this process cannot read at all - the disk would not give it - is said where the engine's
    /// account of it would stand, in the refusal's own words, never taken for a stream that holds nothing to say; and a
    /// cut-off attempt read back from it says what it spent past its record is not known because the stream could not be
    /// read, never that it does not read. Red where either takes the refusal for a stream that does not read.
    /// </summary>
    [Fact]
    public async Task AStreamThisProcessCannotRead_IsSaidAsSuch_ByTheHandoffsAccountAndTheCutAttempt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.AgentStepDirectory("reader", "think");
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new AssistantMessage("I planned.", []));
        stream.Dispose();

        var file = Path.Combine(directory, StoredStream.FileName);
        var runner = (IFlowHandoffRunner)Runner(kit, agents, store: Refusing(kit, file));
        var refused = $"'{file}', {OrchestrationStore.StepStreamKind}, could not be read: the disk is unreadable.";

        Assert.Equal($"Its stored stream could not be read, so the engine gives no account of it: {refused}", runner.Account(Run(kit, agent: "reader", handoff: "cut off")));

        var cut = await runner.AttemptOf(Run(kit, agent: "reader", attempt: 1), Token);

        Assert.NotNull(cut);
        Assert.Equal($"its stream could not be read whole, so what it spent past its record is not known: {refused.TrimEnd('.')}", cut.Unread);
        Assert.Empty(cut.Turns);
    }

    /// <summary>
    /// The engine's account of a step's stream reads the steps before it and writes nothing: over a step that goes on with
    /// its kept visits it names the visit that left notes and makes no file of the earlier visits - the continuation record's
    /// render alone writes that - and where the record of a visit does not read, a line saying so in the refusal's own words
    /// stands in the account's place, never raised out of it. Red where the account writes the visits' file, or raises the
    /// record's refusal.
    /// </summary>
    [Fact]
    public async Task TheHandoffsAccountOverAStepsVisits_ReadsThemAlone_AndSaysARecordOfOneThatDoesNotRead()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.AgentStepDirectory("reader", "think"), new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new AssistantMessage("I planned.", []));
        stream.Dispose();

        var visit = new FlowWorkedFrom("fix#1.rework", "reader");
        var visited = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visit.Instance, visit.Agent);
        Directory.CreateDirectory(visited);
        File.WriteAllText(Path.Combine(visited, OrchestratorLayout.StepNotesFileName), "what the visit left");
        var runner = (IFlowHandoffRunner)Runner(kit, agents);
        FlowStepRun Over(FlowEarlierVisits thread)
            => Run(kit, agent: "reader", workedFrom: thread.After([], newestLast: false), handoff: "cut off", goesOnWith: thread.After([], newestLast: true)) with { Earlier = thread };

        Assert.Contains("The steps before it that left notes: 'fix#1.rework'.", runner.Account(Over(new FlowEarlierVisits(new FlowVisitsRead(), [visit]))), StringComparison.Ordinal);
        Assert.False(Directory.Exists(AgentContinuedVisits.FolderOf(visited)));

        var record = Path.Combine(visited, OrchestratorLayout.StepRecordFileName);
        File.WriteAllText(record, "not a record");
        var unread = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadStepRecord(record));

        Assert.Equal(
            $"A record of a step before it does not read, so the engine gives no account of it: {DssHarness.Core.Output.ReportText.Sentence(HarnessException.CauseOf(unread))}",
            runner.Account(Over(new FlowEarlierVisits(new FlowVisitsRead(), [visit]))));
        Assert.False(Directory.Exists(AgentContinuedVisits.FolderOf(visited)));
    }

    /// <summary>A step that goes on with earlier work is given the continuation record of the instances it goes on with.</summary>
    [Fact]
    public async Task AStepThatGoesOnWithEarlierWork_IsGivenItsContinuationRecord()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var gone = await Runner(kit, agents).RunAsync(
            Run(kit,
                agent: "reader",
                workedFrom: [new FlowWorkedFrom("plan", "reader")],
                handoff: "what was left",
                goesOnWith: [new FlowWorkedFrom("plan", "reader")]),
            Token);

        Assert.True(gone.Passed, gone.Error);
        var asked = agents.Asked.Single();
        Assert.NotNull(asked.Continuation?.Text);
        Assert.Contains("You are going on with work begun by step 'plan'.", asked.Continuation.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step that goes on with earlier work, answered again and again in the stored conversation its client is handed,
    /// makes no continuation for an answer: no answer's launch sends it, so none writes the record or copies what it reads -
    /// the step's first launch, which begins a conversation of its own, alone makes it - and each answer is handed it unmade.
    /// Red where the runner makes the continuation of each answer before its run, sent or not (ReasonStepRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task AnswersGoingOnInAStoredConversation_MakeNoContinuation()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var record = Path.GetFileName(AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId));
        var handed = OrchestratorLayout.HandedDirectory(directory);
        var sessions = Path.Combine(kit.Layout.AgentDirectory("reader"), "sessions", "s1");
        Directory.CreateDirectory(sessions);
        await File.WriteAllTextAsync(Path.Combine(sessions, "conversation.jsonl"), "[]\n", Token);

        // The step's own stream: a session the engine stored the conversation of, which each answer goes on in.
        Directory.CreateDirectory(directory);
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", SessionId: "s1"));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));
        stream.Dispose();
        IReadOnlyList<FlowWorkedFrom> plan = [new FlowWorkedFrom("plan", "reader")];
        var answers = new List<FlowAnswerGiven>();
        List<(string, long)> Handed() => [.. Directory.GetFiles(handed, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => (file, new FileInfo(file).Length))];

        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", workedFrom: plan, goesOnWith: plan), Token)).Passed);
        Assert.Contains("You are going on with work begun by step 'plan'.", agents.Asked[0].Continuation!.Text, StringComparison.Ordinal);
        Assert.NotEqual(0, counted.WrittenTo(record));
        var before = Handed();
        counted.Forget();

        for (var answer = 1; answer <= 3; answer++)
        {
            answers.Add(new FlowAnswerGiven($"q{answer.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "answer", "go on", "ask", Attempt: 1));
            var gone = await runner.RunAsync(Run(kit, agent: "reader", workedFrom: plan, answers: [.. answers], goesOnWith: plan), Token);

            Assert.True(gone.Passed, gone.Error);
            Assert.Equal(new AgentSessionRef("claude-api", "anthropic", "s1"), agents.Asked[^1].Conversation);
            Assert.Throws<InvalidOperationException>(() => agents.Asked[^1].Continuation!.Text);
        }

        Assert.Equal(0, counted.WrittenTo(record));
        Assert.Equal(before, Handed());
    }

    /// <summary>
    /// An answer of a step whose stream names a stored conversation, carried by a launch that begins a conversation of its
    /// own - a fallback to another client or provider, which the stored conversation cannot be handed to - is sent the record
    /// of the step's own work: the step's iterations and its task, never the answer alone. The runner hands every answer
    /// that goes on with the step's own work that record, made only where a first message sends it, so a launch that goes
    /// on in the stored conversation still writes none. Red where the record is handed only where no conversation is stored.
    /// </summary>
    [Fact]
    public async Task AnAnswerANewConversationCarries_ThoughItsStepStoredOne_IsSentTheRecordOfTheStepsOwnWork()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var sessions = Path.Combine(kit.Layout.AgentDirectory("reader"), "sessions", "s1");
        Directory.CreateDirectory(sessions);
        await File.WriteAllTextAsync(Path.Combine(sessions, "conversation.jsonl"), "[]\n", Token);

        // The step's own stream: its word, in a session the engine stored the conversation of.
        Directory.CreateDirectory(directory);
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", SessionId: "s1"));
        await stream.EmitAsync(new TurnStarted(1));
        await stream.EmitAsync(new AssistantMessage("word 0", []));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));
        stream.Dispose();
        agents.Anew = true;

        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]), Token);

        Assert.True(gone.Passed, gone.Error);
        var asked = agents.Asked.Single();
        Assert.Equal(new AgentSessionRef("claude-api", "anthropic", "s1"), asked.Conversation);
        Assert.NotNull(asked.Continuation);
        Assert.StartsWith("You are going on with work begun by step 'think'.", asked.Continuation.Text, StringComparison.Ordinal);
        Assert.Contains("word 0", asked.Continuation.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId)));
    }

    /// <summary>
    /// A step whose conversation goes on with no earlier work - it resumes nothing - is given no continuation record, its
    /// handoff and the steps it depends on whatever they are: a step it only depends on seeds its pack, and its
    /// conversation never held that step's.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyDependsOnEarlierWork_IsGivenNoContinuationRecord()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var gone = await Runner(kit, agents).RunAsync(
            Run(kit, agent: "reader", workedFrom: [new FlowWorkedFrom("plan", "reader")], handoff: "what was left", attempt: 2),
            Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Null(agents.Asked.Single().Continuation);
    }

    /// <summary>
    /// How each of a step's own earlier visits ended is read of its own record once for the thread of them, and its part
    /// of the record appended once to the file the run keeps the visits in, in the first visit's own handed/: a round
    /// after says what the first round read of it, though its record says otherwise since, and appends the visit before
    /// it alone; the record names the file and how many of its entries are its own, says the newest visit alone, and the
    /// step's agent reads the folder as a root of its own. Red where each round reads every earlier visit's record again,
    /// writes the file anew, or says the visits itself.
    /// </summary>
    [Fact]
    public async Task HowEachEarlierVisitEnded_IsReadOnceForTheThreadOfThem_AndAppendedOnce()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var store = kit.Harness.OrchestrationStore;
        var visits = Enumerable.Range(1, 3).Select(at => new FlowWorkedFrom($"fix#{at}.rework", "reader")).ToList();
        void Ended(string instance, string state) => store.WriteStepRecord(Path.Combine(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, instance, "reader"), OrchestratorLayout.StepRecordFileName), new FlowStepRecord(instance, "fix.rework", false, state, 1, 1, [], []));
        Ended(visits[0].Instance, "Failed");
        Ended(visits[1].Instance, "Done");
        var read = new FlowVisitsRead();
        var folder = AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visits[0].Instance, "reader"));
        var file = Path.Combine(folder, AgentContinuedVisits.FileName);
        var nl = Environment.NewLine;

        async Task<string> GoneOnAsync(int earlier)
        {
            var handed = new FlowEarlierVisits(read, [.. visits.Take(earlier)]);
            var gone = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", workedFrom: handed.After([], newestLast: false), goesOnWith: handed.After([], newestLast: true)) with { Earlier = handed }, Token);
            Assert.True(gone.Passed, gone.Error);
            Assert.Contains(folder, agents.Asked[^1].Ground!.ReadRoots);
            return agents.Asked[^1].Continuation!.Text!;
        }

        var second = await GoneOnAsync(2);

        Assert.Equal($"- step 'fix#1.rework' ended failed.{nl}{nl}- step 'fix#2.rework' ended done.{nl}{nl}", File.ReadAllText(file));
        Assert.Contains($"- steps 'fix#1.rework' to 'fix#2.rework', this work's 2 earlier steps, each as it ended with its notes and its output whole, the oldest first: the first 2 entries of '{file}', which view_file gives page by page, a later step's added after them; their notes and their outputs are copied beside it.", second, StringComparison.Ordinal);
        Assert.DoesNotContain("ended failed.", second, StringComparison.Ordinal);

        Ended(visits[0].Instance, "Done");
        Ended(visits[2].Instance, "Paused");
        var third = await GoneOnAsync(3);

        Assert.Equal($"- step 'fix#1.rework' ended failed.{nl}{nl}- step 'fix#2.rework' ended done.{nl}{nl}- step 'fix#3.rework' ended stopped on a question.{nl}{nl}", File.ReadAllText(file));
        Assert.Contains($"- steps 'fix#1.rework' to 'fix#3.rework', this work's 3 earlier steps,", third, StringComparison.Ordinal);

        // The newest is said whole, once: the file holds the rest.
        Assert.Equal(1, third.Split("- step 'fix#").Length - 1);
        Assert.Contains("- step 'fix#3.rework' ended stopped on a question.", third, StringComparison.Ordinal);
    }

    /// <summary>
    /// A session that goes on with a thread of visits an earlier session kept reads the file once, keeps what agrees with
    /// the visits as it read them - from the file's start, part by part - and writes the rest again from where they first
    /// differ; where all agree it appends nothing. Red where a resume appends every visit again, or keeps a part that no
    /// longer says its visit.
    /// </summary>
    [Fact]
    public async Task AResumedThreadOfVisits_KeepsTheFileAsFarAsItAgrees_AndWritesTheRestAgain()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var store = kit.Harness.OrchestrationStore;
        var visits = Enumerable.Range(1, 3).Select(at => new FlowWorkedFrom($"fix#{at}.rework", "reader")).ToList();
        void Ended(string instance, string state) => store.WriteStepRecord(Path.Combine(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, instance, "reader"), OrchestratorLayout.StepRecordFileName), new FlowStepRecord(instance, "fix.rework", false, state, 1, 1, [], []));
        var file = Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visits[0].Instance, "reader")), AgentContinuedVisits.FileName);
        var nl = Environment.NewLine;
        Ended(visits[0].Instance, "Done");
        Ended(visits[1].Instance, "Failed");
        Ended(visits[2].Instance, "Done");

        // Each session keeps its own reading of the thread, as a resume begins with none.
        async Task SessionAsync()
        {
            var handed = new FlowEarlierVisits(new FlowVisitsRead(), [.. visits]);
            var gone = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", workedFrom: handed.After([], newestLast: false), goesOnWith: handed.After([], newestLast: true)) with { Earlier = handed }, Token);
            Assert.True(gone.Passed, gone.Error);
        }

        await SessionAsync();
        var first = File.GetLastWriteTimeUtc(file);
        File.SetLastWriteTimeUtc(file, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await SessionAsync();

        // Every part agreed: nothing was written.
        Assert.Equal(new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(file));
        Assert.NotEqual(first, File.GetLastWriteTimeUtc(file));

        Ended(visits[1].Instance, "Done");
        await SessionAsync();

        Assert.Equal($"- step 'fix#1.rework' ended done.{nl}{nl}- step 'fix#2.rework' ended done.{nl}{nl}- step 'fix#3.rework' ended done.{nl}{nl}", File.ReadAllText(file));
    }

    /// <summary>
    /// A step that goes on with its own work over many rounds reads and writes, of its earlier visits, the one each round
    /// adds alone - its notes and its output read once, its part appended once to the file the run keeps the visits in, its
    /// notes and its output copied beside it once - and its continuation record names the file, never says the visits
    /// again: the bytes the rounds read of the visits' notes and outputs, the bytes they write of the record and of the
    /// visits' file, and the files they write at all, grow alike from 10 rounds to 20 as from 20 to 30. The file holds every
    /// visit, the oldest first, each with its notes and its output whole. Red where a round reads every earlier visit again,
    /// or writes the record whole, the file, or the copies of every visit again.
    /// </summary>
    [Fact]
    public async Task AContinuationRecordOverRounds_WritesOfItsEarlierVisitsWhatEachRoundAddsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var read = new FlowVisitsRead();
        var visits = new List<FlowWorkedFrom>();
        var (reads, bytes, files) = (new long[31], new long[31], new long[31]);
        var stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var record = Path.GetFileName(AgentCallRecords.ResultFile(kit.Layout.Directory, KeptResults.ContinuationId));
        var nl = Environment.NewLine;
        static string Said(int round) => round.ToString(System.Globalization.CultureInfo.InvariantCulture);

        for (var round = 1; round <= 30; round++)
        {
            // Every file stands as written long ago: one this round writes is one whose time moved.
            foreach (var each in Directory.EnumerateFiles(kit.Layout.Directory, "*", SearchOption.AllDirectories))
            {
                File.SetLastWriteTimeUtc(each, stamp);
            }

            var earlier = new FlowEarlierVisits(read, [.. visits]);
            var gone = await runner.RunAsync(Run(kit, agent: "reader", workedFrom: earlier.After([], newestLast: false), goesOnWith: earlier.After([], newestLast: true)) with { Earlier = earlier }, Token);

            Assert.True(gone.Passed, gone.Error);
            reads[round] = counted.ReadFrom(OrchestratorLayout.StepNotesFileName) + counted.ReadFrom(OrchestratorLayout.StepOutputFileName);
            bytes[round] = counted.WrittenTo(record) + counted.WrittenTo(AgentContinuedVisits.FileName);
            files[round] = files[round - 1] + Directory.EnumerateFiles(kit.Layout.Directory, "*", SearchOption.AllDirectories).Count(each => File.GetLastWriteTimeUtc(each) != stamp);

            // Each visit leaves its notes and its output, as a reason step does at its end.
            var instance = $"fix#{Said(round)}.rework";
            var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, instance, "reader");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepNotesFileName), $"notes of round {Said(round)}");
            File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepOutputFileName), $$"""{"round":{{Said(round)}}}""");
            visits.Add(new FlowWorkedFrom(instance, "reader"));
        }

        LinearWork.Grows(rounds => reads[rounds], 10, "the bytes the rounds read of the visits' notes and outputs");
        LinearWork.Grows(rounds => bytes[rounds], 10, "the bytes the rounds write of the record and of the visits' file");
        LinearWork.Grows(rounds => files[rounds], 10, "the files the rounds write");

        var folder = AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visits[0].Instance, "reader"));
        Assert.Equal(
            string.Concat(Enumerable.Range(1, 29).Select(round => $"- step 'fix#{Said(round)}.rework' ended done.{nl}  Notes: notes of round {Said(round)}{nl}  Output: {{\"round\":{Said(round)}}}{nl}{nl}")),
            File.ReadAllText(Path.Combine(folder, AgentContinuedVisits.FileName)));
        Assert.Equal("notes of round 29", File.ReadAllText(Path.Combine(folder, $"{OrchestratorLayout.StepDirectoryName("fix#29.rework")}-{OrchestratorLayout.StepNotesFileName}")));

        // The newest visit's notes and answer are said, once; no earlier one's.
        var last = agents.Asked[^1].Continuation!.Text!;
        Assert.Contains($"  Notes: notes of round 29{nl}  Output: {{\"round\":29}}", last, StringComparison.Ordinal);
        Assert.Equal(1, last.Split("notes of round").Length - 1);
    }

    /// <summary>
    /// A step that goes on with its own work over many rounds, its agent changing more paths at each, writes of the paths
    /// changed what each round adds alone: a line appended once for each path to the log the run keeps beside the visits'
    /// file, never written again nor read back within the session, and its continuation record names the log and says the
    /// lines it added, never every path again - the bytes the rounds write of the record and of the log grow alike from 10
    /// rounds to 20 as from 20 to 30, and the log holds every path changed, the oldest first. Red where a round lists every
    /// path in the record, writes the log anew, or reads it back.
    /// </summary>
    [Fact]
    public async Task AContinuationRecordOverRounds_WritesOfTheChangedPathsWhatEachRoundAddsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var read = new FlowVisitsRead();
        var visits = new List<FlowWorkedFrom>();
        var bytes = new long[31];
        var record = Path.GetFileName(AgentCallRecords.ResultFile(kit.Layout.Directory, KeptResults.ContinuationId));
        var nl = Environment.NewLine;
        static string Said(int round) => round.ToString(System.Globalization.CultureInfo.InvariantCulture);
        static IEnumerable<string> PathsOf(int round) => Enumerable.Range(1, 3).Select(each => $"src/r{round.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)}-{Said(each)}.cs");

        for (var round = 1; round <= 30; round++)
        {
            // The round's fold of the agent: three paths it changed, none of them changed before.
            var fold = new FlowFoldEntry($"f{Said(round)}", "plan", 1, "fold", "reader", "applied", DateTimeOffset.UtcNow, [.. PathsOf(round).Select(path => new FlowFoldPath(path, "written", null, new string('a', 64), Changed: true))], [], SettledAt: DateTimeOffset.UtcNow);
            _ = kit.Harness.OrchestrationStore.UpdateFolds(kit.Layout, _ => new FlowFoldChange(Folds: [fold]));

            var earlier = new FlowEarlierVisits(read, [.. visits]);
            var gone = await runner.RunAsync(Run(kit, agent: "reader", workedFrom: earlier.After([], newestLast: false), goesOnWith: earlier.After([], newestLast: true)) with { Earlier = earlier }, Token);

            Assert.True(gone.Passed, gone.Error);
            bytes[round] = counted.WrittenTo(record) + counted.WrittenTo(AgentChangedPaths.FileName);

            var instance = $"fix#{Said(round)}.rework";
            Directory.CreateDirectory(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, instance, "reader"));
            visits.Add(new FlowWorkedFrom(instance, "reader"));
        }

        LinearWork.Grows(rounds => bytes[rounds], 10, "the bytes the rounds write of the record and of the log of the paths changed");
        // Of the log, one byte read at each round's opening of the log after the one that made it: the byte that ends its last line, checked as it is opened
        // to append (AppendLog.Open) - never the log read back.
        Assert.Equal(28, counted.ReadFrom(AgentChangedPaths.FileName));

        var log = Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visits[0].Instance, "reader")), AgentChangedPaths.FileName);
        Assert.Equal(string.Concat(Enumerable.Range(1, 30).SelectMany(PathsOf).Select(path => $"{{\"path\":\"{path}\",\"changed\":true}}\n")), File.ReadAllText(log));
        Assert.EndsWith($"; this record added the last 3 of them:{nl}src/r30-1.cs{nl}src/r30-2.cs{nl}src/r30-3.cs", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
        Assert.DoesNotContain("src/r29-", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
    }

    /// <summary>
    /// The log of the paths an agent changed says each change once, the oldest first: a path the agent changed, and one it
    /// changed back since, each a line appended once, and the record says the lines it added. A session that goes on with
    /// the thread after a resume reads the log once and goes on from the paths it says changed - a torn last line an append
    /// left cut - appending nothing where nothing changed since; a whole line in its middle that is no change is refused by
    /// its number, the log left as it is. Red where a path changed back is never said, a resume appends every change again, a
    /// torn line is kept, or a damaged line is cut with the changes after it.
    /// </summary>
    [Fact]
    public async Task TheLogOfThePathsChanged_SaysEachChangeOnce_AndAResumedSessionGoesOnFromWhatItHolds()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");
        var visits = Enumerable.Range(1, 2).Select(at => new FlowWorkedFrom($"fix#{at}.rework", "ag")).ToList();
        var log = Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visits[0].Instance, "ag")), AgentChangedPaths.FileName);
        var nl = Environment.NewLine;
        var read = new FlowVisitsRead();
        var named = $"The files changed so far: the first 2 lines of '{log}', which view_file gives page by page - each a JSON line naming a path this agent changed (\"changed\": true) or one it changed back since (\"changed\": false), the oldest first, a later change added after them; ";
        const string four = "{\"path\":\"a.cs\",\"changed\":true}\n{\"path\":\"b.cs\",\"changed\":true}\n{\"path\":\"c.cs\",\"changed\":true}\n{\"path\":\"b.cs\",\"changed\":false}\n";

        async Task<string> GoneOnAsync(FlowVisitsRead session, int earlier)
        {
            var handed = new FlowEarlierVisits(session, [.. visits.Take(earlier)]);
            var gone = await Runner(kit, agents).RunAsync(Run(kit, agent: "ag", workedFrom: handed.After([], newestLast: false), goesOnWith: handed.After([], newestLast: true)) with { Earlier = handed }, Token);
            Assert.True(gone.Passed, gone.Error);
            return agents.Asked[^1].Continuation!.Text!;
        }

        OrchestrationKit.Write(worktree, "a.cs", "a");
        OrchestrationKit.Write(worktree, "b.cs", "b");
        var first = await GoneOnAsync(read, 1);

        Assert.Equal("{\"path\":\"a.cs\",\"changed\":true}\n{\"path\":\"b.cs\",\"changed\":true}\n", File.ReadAllText(log));
        Assert.EndsWith($"{named}this record added the last 2 of them:{nl}a.cs{nl}b.cs", first, StringComparison.Ordinal);

        // The agent changes b.cs back and c.cs: the log gains those two changes alone.
        File.Delete(Path.Combine(worktree, "b.cs"));
        OrchestrationKit.Write(worktree, "c.cs", "c");
        var second = await GoneOnAsync(read, 2);

        Assert.Equal(four, File.ReadAllText(log));
        Assert.EndsWith($"{named.Replace("the first 2 lines", "the first 4 lines", StringComparison.Ordinal)}this record added the last 2 of them:{nl}c.cs{nl}b.cs (changed back)", second, StringComparison.Ordinal);

        // A resume begins with nothing kept: the log is read once, its torn last line cut, and nothing changed since.
        File.AppendAllText(log, "{\"path\":\"d.");
        var resumed = await GoneOnAsync(new FlowVisitsRead(), 2);

        Assert.Equal(four, File.ReadAllText(log));
        Assert.EndsWith($"{named.Replace("the first 2 lines", "the first 4 lines", StringComparison.Ordinal)}this record added none of them.", resumed, StringComparison.Ordinal);

        // A whole line in the middle that is no change is refused by its number, the log left as it is - never cut there with
        // the changes after it.
        var damaged = four.Replace("{\"path\":\"b.cs\",\"changed\":true}", "{\"path\":\"\",\"changed\":true}", StringComparison.Ordinal);
        File.WriteAllText(log, damaged);
        var handedAgain = new FlowEarlierVisits(new FlowVisitsRead(), [.. visits.Take(2)]);
        var refused = await Runner(kit, agents).RunAsync(Run(kit, agent: "ag", workedFrom: handedAgain.After([], newestLast: false), goesOnWith: handedAgain.After([], newestLast: true)) with { Earlier = handedAgain }, Token);

        Assert.Equal(
            (false, $"'{log}' is {AgentChangedPaths.Kind}, and does not read as one: line 2: it names no path. Nothing was changed: a record is never guessed at."),
            (refused.Passed, refused.Error));
        Assert.Equal(damaged, File.ReadAllText(log));
    }

    /// <summary>
    /// A step an answer goes on with over many answers, on a client no conversation can be handed to, its agent changing
    /// more paths before each, writes of the paths changed what each answer adds alone: the record of its own work names the
    /// log of their changes made in the step's own handed/earlier-visits/ at its first answer, a line appended there once for
    /// each path and never written again nor read back within the session, and says the lines it added, never every path
    /// again - the bytes the answers write of the record and of the log grow alike from 10 answers to 20 as from 20 to 30,
    /// and the log holds every path changed, the oldest first. Red where an answer's record lists every path, the log is
    /// written anew, or it is read back at each answer.
    /// </summary>
    [Fact]
    public async Task TheRecordOfAStepsOwnWorkOverAnswers_WritesOfTheChangedPathsWhatEachAnswerAddsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var answers = new List<FlowAnswerGiven>();
        var bytes = new long[31];
        var record = Path.GetFileName(AgentCallRecords.ResultFile(kit.Layout.Directory, KeptResults.ContinuationId));
        var nl = Environment.NewLine;
        static string Said(int answer) => answer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        static IEnumerable<string> PathsOf(int answer) => Enumerable.Range(1, 3).Select(each => $"src/a{answer.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)}-{Said(each)}.cs");

        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);

        for (var answer = 1; answer <= 30; answer++)
        {
            // The agent's fold before the answer: three paths it changed, none of them changed before.
            var fold = new FlowFoldEntry($"f{Said(answer)}", "think", 1, "fold", "reader", "applied", DateTimeOffset.UtcNow, [.. PathsOf(answer).Select(path => new FlowFoldPath(path, "written", null, new string('a', 64), Changed: true))], [], SettledAt: DateTimeOffset.UtcNow);
            _ = kit.Harness.OrchestrationStore.UpdateFolds(kit.Layout, _ => new FlowFoldChange(Folds: [fold]));
            answers.Add(new FlowAnswerGiven($"q{Said(answer)}", "answer", "go on", "ask", Attempt: 1));

            var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [.. answers]) with { Earlier = thread }, Token);

            Assert.True(gone.Passed, gone.Error);
            Assert.Null(agents.Asked[^1].Conversation);
            bytes[answer] = counted.WrittenTo(record) + counted.WrittenTo(AgentChangedPaths.FileName);
        }

        LinearWork.Grows(answered => bytes[answered], 10, "the bytes the answers write of the record of the step's own work and of the log of the paths changed");
        // Of the log, one byte read at each answer's opening of the log after the one that made it: the byte that ends its last line, checked as it is opened
        // to append (AppendLog.Open) - never the log read back.
        Assert.Equal(29, counted.ReadFrom(AgentChangedPaths.FileName));

        var log = Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader")), AgentChangedPaths.FileName);
        var last = agents.Asked[^1].Continuation!.Text!;
        Assert.Equal(string.Concat(Enumerable.Range(1, 30).SelectMany(PathsOf).Select(path => $"{{\"path\":\"{path}\",\"changed\":true}}\n")), File.ReadAllText(log));
        Assert.StartsWith("You are going on with work begun by step 'think'.", last, StringComparison.Ordinal);
        Assert.EndsWith(
            $"The files changed so far: the first 90 lines of '{log}', which view_file gives page by page - each a JSON line naming a path this agent changed (\"changed\": true) or one it changed back since (\"changed\": false), the oldest first, a later change added after them; "
                + $"this record added the last 3 of them:{nl}src/a30-1.cs{nl}src/a30-2.cs{nl}src/a30-3.cs",
            last,
            StringComparison.Ordinal);
        Assert.DoesNotContain("src/a29-", last, StringComparison.Ordinal);
    }

    /// <summary>
    /// A visit that goes on with the work's kept visits, and an answer that goes on with that visit's own work where no
    /// conversation can be handed on, write the paths changed to one log, beside the visits' file, kept as one part for the
    /// thread: the answer's record appends what changed since the visit's own record alone, reads the log back no more, and
    /// says the lines it added. Red where the record of the step's own work keeps a log of its own beside the visits', lists
    /// every path again, or reads the log back.
    /// </summary>
    [Fact]
    public async Task AnAnswerToAVisitThatGoesOnWithKeptVisits_AppendsToTheirLogWhatChangedSinceTheVisitAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var first = new FlowWorkedFrom("fix#1.rework", "ag");
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), [first]);
        var log = Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, first.Instance, "ag")), AgentChangedPaths.FileName);
        var nl = Environment.NewLine;
        FlowStepRun Visit(IReadOnlyList<FlowAnswerGiven>? answers = null)
            => Run(kit, agent: "ag", workedFrom: thread.After([], newestLast: false), goesOnWith: thread.After([], newestLast: true), answers: answers) with { Earlier = thread };

        OrchestrationKit.Write(worktree, "a.cs", "a");
        Assert.True((await runner.RunAsync(Visit(), Token)).Passed);

        OrchestrationKit.Write(worktree, "b.cs", "b");
        Assert.True((await runner.RunAsync(Visit([new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]), Token)).Passed);

        // The visit's own record, left in the step's results, is another work's: the answer writes the step's own whole in
        // its place, and its first message holds it whole.
        var answered = agents.Asked[^1].Continuation!.Text!;
        var record = File.ReadAllText(AgentCallRecords.ResultFile(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "ag"), KeptResults.ContinuationId));
        Assert.StartsWith("You are going on with work begun by step 'think'. This is a new conversation. What follows is the engine's record of that work", answered, StringComparison.Ordinal);
        Assert.StartsWith("You are going on with work begun by step 'think'. This is a new conversation. What follows is the engine's record of that work", record, StringComparison.Ordinal);
        Assert.DoesNotContain($"work begun by step '{first.Instance}'", record, StringComparison.Ordinal);
        Assert.Equal("{\"path\":\"a.cs\",\"changed\":true}\n{\"path\":\"b.cs\",\"changed\":true}\n", File.ReadAllText(log));
        Assert.EndsWith($"The files changed so far: the first 2 lines of '{log}', which view_file gives page by page - each a JSON line naming a path this agent changed (\"changed\": true) or one it changed back since (\"changed\": false), the oldest first, a later change added after them; this record added the last 1 of them:{nl}b.cs", answered, StringComparison.Ordinal);
        // Of the log, one byte read at the answer's opening of the log the visit made: the byte that ends its last line, checked as it is opened
        // to append (AppendLog.Open) - never the log read back.
        Assert.Equal(1, counted.ReadFrom(AgentChangedPaths.FileName));
        Assert.False(File.Exists(Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "ag")), AgentChangedPaths.FileName)));
    }

    /// <summary>
    /// The log of the paths a step's own work changed, and the folder it is kept in, are made by the first change written:
    /// an answer that goes on with work that changed nothing leaves no folder and no empty log in the step's own handed/,
    /// and its record says the agent changed none; the answer after the agent's first change makes the log with that change
    /// alone. Red where an answer that changed nothing makes the folder or the log.
    /// </summary>
    [Fact]
    public async Task AnAnswerToWorkThatChangedNothing_MakesNoLogOfThePathsChanged_TillTheFirstChange()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var folder = AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "ag"));
        var nl = Environment.NewLine;

        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "ag") with { Earlier = thread }, Token)).Passed);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "ag", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]) with { Earlier = thread }, Token)).Passed);

        Assert.EndsWith("The files: this agent has changed none.", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
        Assert.False(Directory.Exists(folder));

        OrchestrationKit.Write(worktree, "a.cs", "a");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "ag", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1), new FlowAnswerGiven("q2", "answer", "go on", "ask", Attempt: 1)]) with { Earlier = thread }, Token)).Passed);

        Assert.Equal("{\"path\":\"a.cs\",\"changed\":true}\n", File.ReadAllText(Path.Combine(folder, AgentChangedPaths.FileName)));
        Assert.EndsWith($"this record added the last 1 of them:{nl}a.cs", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
    }

    /// <summary>The events a run of the step says, as a client says them: the first message it was sent where one is given, the agent's word for the run and one call of view_file, its whole result in the step's own results.</summary>
    /// <param name="agents">The agent runner, told what the run says.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="run">Which run of the step it is.</param>
    /// <param name="sent">The first message the run was sent; none where null.</param>
    /// <param name="wide">What the agent's word goes on with on its line; nothing where empty.</param>
    private static void SaysWordAndCall(Agents agents, string directory, int run, string? sent = null, string wide = "")
    {
        var said = run.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var result = AgentCallRecords.ResultFile(directory, $"c{said}");

        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, $"result {said}");
        agents.Stores ??= new DssHarness.Core.FileSystem.PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());
        agents.Says.Clear();

        if (sent is not null)
        {
            agents.Says.Add(new MessageSent(sent, AgentMessageKind.FirstPrompt));
        }

        agents.Says.AddRange(
        [
            new TurnStarted(1),
            new AssistantMessage($"word {said}{wide}", [new AgentToolCall($"c{said}", AgentTools.ViewFile)]),
            new ToolCallStarted($"c{said}", AgentTools.ViewFile, AgentToolRunner.Harness),
            new ToolCallFinished($"c{said}", Ok: true, TimeSpan.FromSeconds(1), "{}", $"result {said}", ResultFile: result),
        ]);
    }

    /// <summary>
    /// A step an answer goes on with over many answers, on a client no conversation can be handed to, its agent saying more
    /// at each run, writes of the record of its own work what each answer adds alone: the record whole at the first answer,
    /// then each answer's part appended to it - the iterations since the part before - its stream copied from where the
    /// copy before ended, and each result it names copied once by its name; the step's first message holds the part alone.
    /// The handoff and the step so far, which no answer changed, are said by the first alone. The bytes the answers write of
    /// the record and of the streams, and the files they write at all, grow alike from 10 answers to 20 as from 20 to 30. Red
    /// where an answer writes the record whole, copies the stream whole, copies every result again, or says again what did
    /// not change.
    /// </summary>
    [Fact]
    public async Task TheRecordOfAStepsOwnWorkOverAnswers_WritesWhatEachAnswerAddsAlone_AndCopiesTheStreamFromWhereItEnded()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var copies = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder);
        var answers = new List<FlowAnswerGiven>();
        var (bytes, files) = (new long[31], new long[31]);
        var stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        static string Said(int answer) => answer.ToString(System.Globalization.CultureInfo.InvariantCulture);

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.HandoffFileName), "where the work stood");

        for (var answer = 1; answer <= 30; answer++)
        {
            // Every file stands as written long ago: one this answer writes is one whose time moved.
            foreach (var each in Directory.EnumerateFiles(kit.Layout.Directory, "*", SearchOption.AllDirectories))
            {
                File.SetLastWriteTimeUtc(each, stamp);
            }

            SaysWordAndCall(agents, directory, answer);
            answers.Add(new FlowAnswerGiven($"q{Said(answer)}", "answer", "go on", "ask", Attempt: 1));
            var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [.. answers]) with { Earlier = thread }, Token);

            Assert.True(gone.Passed, gone.Error);
            Assert.Null(agents.Asked[^1].Conversation);
            bytes[answer] = counted.WrittenTo(Path.GetFileName(record)) + counted.WrittenTo(StoredStream.FileName);
            files[answer] = files[answer - 1] + Directory.EnumerateFiles(kit.Layout.Directory, "*", SearchOption.AllDirectories).Count(each => File.GetLastWriteTimeUtc(each) != stamp);
        }

        LinearWork.Grows(answered => bytes[answered], 10, "the bytes the answers write of the record of the step's own work and of the streams");
        LinearWork.Grows(answered => files[answered], 10, "the files the answers write");

        // The copy is the stream as the last answer found it, before its own run; each result it names copied once.
        var copy = File.ReadAllText(Path.Combine(copies, StoredStream.FileName));
        Assert.StartsWith(copy, File.ReadAllText(Path.Combine(directory, StoredStream.FileName)), StringComparison.Ordinal);
        Assert.Contains("word 29", copy, StringComparison.Ordinal);
        Assert.DoesNotContain("word 30", copy, StringComparison.Ordinal);
        Assert.Equal(
            Enumerable.Range(0, 30).Select(run => Path.GetFileName(AgentCallRecords.ResultFile(directory, $"c{Said(run)}"))).Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(Path.Combine(copies, AgentCallRecords.ToolResultsDirectoryName)).Select(each => Path.GetFileName(each)).Order(StringComparer.Ordinal));
        Assert.Equal("result 29", File.ReadAllText(Path.Combine(copies, AgentCallRecords.ToolResultsDirectoryName, Path.GetFileName(AgentCallRecords.ResultFile(directory, "c29")))));

        // The record holds the first answer's whole and each later answer's part once; the last message holds its part alone.
        var whole = File.ReadAllText(record);
        Assert.StartsWith("You are going on with work begun by step 'think'. This is a new conversation. What follows is the engine's record of that work", whole, StringComparison.Ordinal);
        Assert.Equal(29, whole.Split("What this answer's going on added to the record, after the part before").Length - 1);
        Assert.Equal(1, whole.Split("word 28").Length - 1);
        Assert.Equal(1, whole.Split("where the work stood").Length - 1);
        Assert.Equal(1, whole.Split("The steps so far").Length - 1);

        var last = agents.Asked[^1].Continuation!.Text!;
        Assert.StartsWith("You are going on with work begun by step 'think'. This is a new conversation. The engine's record of that work is kept whole, each answer's part after the part before", last, StringComparison.Ordinal);
        Assert.Contains("word 29", last, StringComparison.Ordinal);
        Assert.DoesNotContain("word 28", last, StringComparison.Ordinal);
        Assert.DoesNotContain("The steps so far", last, StringComparison.Ordinal);
    }

    /// <summary>
    /// The copy of a long step's stream, read once against the stream where nothing kept stands for it, is read with the
    /// stream a piece at a time, never either held whole: what is asked of the stream at once is a piece at the most, however
    /// long the two, and the copy still ends as the stream does. Red where the copy and the stream are each read into an
    /// array as long as they are (AgentContinuation.Found).
    /// </summary>
    [Fact]
    public async Task ACopyOfALongStreamReadAgainstTheStream_IsReadByPieces_NeverHeldWhole()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };
        var wide = new string('w', 3 * DssHarness.Core.FileSystem.LogLines.Piece);

        SaysWordAndCall(agents, directory, 0, wide: wide);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, wide: wide);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // A torn tail the copy gained: it is not as long as the answer before left it, so it is read once against the stream.
        File.AppendAllText(copy, "{\"torn");
        var before = File.ReadAllText(stream);
        Assert.True(before.Length > 4 * DssHarness.Core.FileSystem.LogLines.Piece, "the stream is not long enough to tell");
        counted.Forget();

        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(before, File.ReadAllText(copy));
        Assert.InRange(counted.MostAskedOf(StoredStream.FileName), 1, DssHarness.Core.FileSystem.LogLines.Piece);
    }

    /// <summary>
    /// The record of a step's own work says each iteration in one form wherever it says one - its whole at the first answer,
    /// each answer's part after it, and what a compaction keeps word for word of the same attempt - for one writer says each
    /// form (<c>AgentContinuation.Parts</c>, <c>IterationSaid</c>): a file holding the whole and the parts after it never
    /// holds two forms. Red where the whole, a part or what a compaction keeps spells an iteration's form its own way.
    /// </summary>
    [Fact]
    public async Task TheRecordOfAStepsOwnWork_SaysEachIterationInOneForm_InItsWholeItsPartsAndWhatACompactionKeeps()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var NL = Environment.NewLine;

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, "go on 1");
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // The record is written whole at the first answer, before its run says more; the second answer writes its part.
        SaysWordAndCall(agents, directory, 2, "go on 2");
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);

        var record = File.ReadAllText(AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId));
        var whole = record.IndexOf("What this answer's going on added to the record", StringComparison.Ordinal);
        var kept = AgentContinuation.WordForWord(AgentAttempt.Items(AgentAttempt.Newest(kit.Harness.OrchestrationStore.ReadStepStream(directory))), 2, KeptPlaces.OfCalls(PolicyGrounds.Of(directory, [directory], [directory], [], [], [])));

        Assert.True(whole > 0, record);
        Assert.Contains($"The last iterations, the newest first:{NL}{NL}iteration 1 of 1:{NL}word 0", record[..whole], StringComparison.Ordinal);
        Assert.Contains($"The iterations since the part before, the newest first:{NL}{NL}iteration 2 of 2:{NL}word 1", record[whole..], StringComparison.Ordinal);
        Assert.StartsWith($"iteration 2 of 3:{NL}word 1", kept, StringComparison.Ordinal);
        Assert.Contains($"{NL}{NL}iteration 3 of 3:{NL}word 2", kept, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step an answer goes on with over many answers, on a client no conversation can be handed to, reads of its stream
    /// at each answer what the stream gained since the answer before alone: the runner's look for the session and the
    /// codebase its stream names, and the record of its own work, each from where it read last, the iterations since
    /// computed once from there. The bytes the answers read of the stream grow alike from 10 answers to 20 as from 20 to 30,
    /// and the part the last answer added says its iteration alone and what the one before it gained since. Red where an
    /// answer reads the stream whole - the runner's look or the record's - or reads the newest attempt from its start.
    /// </summary>
    [Fact]
    public async Task AStepsOwnWorkGoneOnWithOverAnswers_ReadsOfItsStreamWhatEachAnswerAddedAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var answers = new List<FlowAnswerGiven>();
        var reads = new long[31];
        static string Said(int answer) => answer.ToString(System.Globalization.CultureInfo.InvariantCulture);

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);

        for (var answer = 1; answer <= 30; answer++)
        {
            SaysWordAndCall(agents, directory, answer, $"go on {Said(answer)}");
            answers.Add(new FlowAnswerGiven($"q{Said(answer)}", "answer", "go on", "ask", Attempt: 1));
            var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [.. answers]) with { Earlier = thread }, Token);

            Assert.True(gone.Passed, gone.Error);
            reads[answer] = counted.ReadFrom(StoredStream.FileName);
        }

        LinearWork.Grows(answered => reads[answered], 10, "the bytes the answers read of the step's stream");

        // The last part says the iteration the answer before wrote alone, and what the one before it gained since.
        var part = agents.Asked[^1].Continuation!.Text!;
        Assert.Contains($"iteration 30 of 30:{Environment.NewLine}word 29", part, StringComparison.Ordinal);
        Assert.DoesNotContain("word 28", part, StringComparison.Ordinal);
        Assert.Contains($"After iteration 29, since the part before said it:{Environment.NewLine}{AgentContinuation.EngineSaid}{Environment.NewLine}go on 29", part, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's stream made again within a session - as long as the place the answer before read it to, no line of it
    /// ending there - is read again from its start by the next answer, the runner's look and the record of the step's own
    /// work alike, and the step goes on: the store's one reading lets the log's cut out as it came
    /// (<c>LogCutException</c>), never as a stream that could not be read, and the copy is kept as far as it agrees with the
    /// stream made again - none of it here - and copied again from there: the copy is the stream made again as the answer's
    /// continuation read it, before the answer's own run began and kept its first line. Red where the reading fails the cut
    /// as a file it could not read, or the record's writer refuses it.
    /// </summary>
    [Fact]
    public async Task AStreamMadeAgainWhoseLinesEndNowhereItWasRead_IsReadFromItsStart_AndTheStepGoesOn()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var NL = Environment.NewLine;

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]) with { Earlier = thread }, Token)).Passed);

        // The stream made again a byte longer at its start: every line of it ends a byte after where one ended.
        var made = " " + File.ReadAllText(stream);
        File.WriteAllText(stream, made);
        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1), new FlowAnswerGiven("q2", "answer", "go on", "ask", Attempt: 1)]) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(3, agents.Asked.Count);
        Assert.Equal(made, File.ReadAllText(copy));
        Assert.Contains($"iteration 2 of 2:{NL}word 1", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's stream made again within a session, as long as the place the answer before read it to and a line of it
    /// ending there - its last line another of the same length - is told from the one read by that line
    /// (<c>LogLineMark</c>, kept beside the place): the next answer reads it again from its start, the copy kept as far as
    /// it agrees with the stream made again and copied again from there - the stream made again as the answer's continuation
    /// read it, before the answer's own run began - and the step goes on. Red where a line ending at
    /// the place kept alone says the stream is the one read, the copy keeping a line the stream no longer holds.
    /// </summary>
    [Fact]
    public async Task AStreamMadeAgainWithALineEndingWhereItWasRead_IsToldByTheLineReadThere_AndReadFromItsStart()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // The stream made again: its last line another of its lines, padded to the same length, so every line still ends
        // where one ended - the place the answer before read to among them.
        var read = File.ReadAllText(stream);
        var lines = read[..^1].Split('\n');
        var shortest = lines.MinBy(line => line.Length)!;
        Assert.True(shortest.Length < lines[^1].Length, "the stream's last line is longer than its shortest");
        var made = read[..(read.Length - lines[^1].Length - 1)] + shortest.PadRight(lines[^1].Length) + "\n";
        Assert.Equal(read.Length, made.Length);
        File.WriteAllText(stream, made);

        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(3, agents.Asked.Count);
        Assert.Equal(made, File.ReadAllText(copy));
    }

    /// <summary>
    /// A step's stream the harness made again within a session - an earlier line of it another, its last line the same bytes
    /// ending at the same place, so the line read there is the one marked - is told by its id, which every stream the
    /// harness makes is given anew beside it (<c>StoredStream.LogIdFileName</c>): the next answer reads it again from its
    /// start, the copy kept as far as it agrees with the stream made again and copied again from there - the stream made
    /// again as the answer's continuation read it, before the answer's own run began - and the step goes
    /// on. Red where the line read at the place alone says the stream is the one read, the copy keeping a line the stream
    /// no longer holds.
    /// </summary>
    [Fact]
    public async Task AStreamTheHarnessMadeAgainWithTheLineReadLastTheSame_IsToldByItsId_AndReadFromItsStart()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var named = Path.Combine(directory, StoredStream.LogIdFileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // The stream made again through the harness's own opening, a new id beside it, its first line said to have happened
        // at another time - one digit of its year another - so every line ends where one ended and its last is the same.
        var read = File.ReadAllText(stream);
        var first = read[..read.IndexOf('\n', StringComparison.Ordinal)];
        var at = first.IndexOf("\"at\":\"", StringComparison.Ordinal) + "\"at\":\"".Length;
        Assert.True(at > "\"at\":\"".Length && char.IsAsciiDigit(first[at]), "the stream's first line says when it happened");
        var made = string.Concat(first.AsSpan(0, at), first[at] == '9' ? "8" : "9", read.AsSpan(at + 1));
        var id = File.ReadAllText(named);

        File.Delete(stream);
        StoredStream.Open(kit.Harness.FileSystem, directory, new Masking()).Dispose();
        File.WriteAllText(stream, made);

        Assert.Equal((read.Length, 32), (made.Length, File.ReadAllText(named).Length));
        Assert.NotEqual(id, File.ReadAllText(named));

        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(3, agents.Asked.Count);
        Assert.Equal(made, File.ReadAllText(copy));
    }

    /// <summary>
    /// A step's stream the harness makes again while an answer reads the copy of it once against it - nothing kept standing
    /// for the copy, which gained a torn tail - an earlier line of it another and its last line the same bytes ending at the
    /// same place, is told by the id the stream said before that reading, which the mark of the copy's last line names: made
    /// again as the reading of the stream ends, or as its id is asked again by the reading from the copy's end on, the
    /// stream is read once more from its start, the copy kept as far as it agrees with the stream made again and copied
    /// again from there, and the step goes on. Red where the mark names the id asked after the copy was read against the
    /// stream (<c>AgentContinuation.Found</c>), or where the reading from the copy's end holds the line there alone to the
    /// mark, never its stream's id (<c>LogLineMark.Same</c>): the copy keeping a line the stream no longer holds.
    /// </summary>
    /// <param name="when">When the stream is made again: as the copy's reading against it ends, or as its id is asked again.</param>
    [Theory]
    [InlineData(StreamRemade.AsTheReadEnds)]
    [InlineData(StreamRemade.AsItsIdIsAskedAgain)]
    public async Task AStreamMadeAgainAsTheCopyIsReadAgainstIt_IsToldByTheIdAskedBeforeThatReading_AndReadFromItsStart(string when)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };
        string? made = null;
        var files = new StreamRemade(kit.Harness.FileSystem, directory, record, when, () =>
        {
            // Made again through the harness's own opening, a new id beside it, its first line said to have happened at
            // another time - one digit of its year another - so every line ends where one ended and its last is the same.
            var read = File.ReadAllText(stream);
            var first = read[..read.IndexOf('\n', StringComparison.Ordinal)];
            var at = first.IndexOf("\"at\":\"", StringComparison.Ordinal) + "\"at\":\"".Length;
            Assert.True(at > "\"at\":\"".Length && char.IsAsciiDigit(first[at]), "the stream's first line says when it happened");
            made = string.Concat(first.AsSpan(0, at), first[at] == '9' ? "8" : "9", read.AsSpan(at + 1));

            File.Delete(stream);
            StoredStream.Open(kit.Harness.FileSystem, directory, new Masking()).Dispose();
            File.WriteAllText(stream, made);
        });
        var runner = Runner(kit, agents, store: new OrchestrationStore(files, kit.Harness.Output), fileSystem: files);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // A torn tail the copy gained: it is not as long as the answer before left it, so it is read once against the stream.
        File.AppendAllText(copy, "{\"torn");
        var id = File.ReadAllText(Path.Combine(directory, StoredStream.LogIdFileName));
        files.Arm();

        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.True(files.Remade, "the stream was never made again");
        Assert.NotEqual(id, File.ReadAllText(Path.Combine(directory, StoredStream.LogIdFileName)));
        Assert.Equal(3, agents.Asked.Count);
        Assert.Equal(made, File.ReadAllText(copy));
    }

    /// <summary>
    /// The tail an answer appends to the copy of a step's stream is the bytes the reading from the copy's end read the
    /// stream's lines from, kept as it read them - never the stream opened again: a stream made again after that reading,
    /// before the tail is written - one digit of the last line read another, in its place - so that its next opening is of
    /// the stream made again, leaves the copy the stream as the answer read it. Red where the copy's tail is read again
    /// from the stream (<c>AgentContinuation.Own</c>, <c>LogBytesKept</c>).
    /// </summary>
    [Fact]
    public async Task TheCopysTail_IsTheBytesTheReadingReadItsLinesFrom_ThoughTheStreamIsMadeAgainBeforeItsNextOpening()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };
        var (at, digit) = (0L, (byte)0);
        var files = new StreamRemade(kit.Harness.FileSystem, directory, record, StreamRemade.AsThePartsEndIsWritten, () =>
        {
            // One digit of the last line the answer read another, in its place.
            using var opened = new FileStream(stream, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            opened.Position = at;
            opened.WriteByte(digit);
        });
        var runner = Runner(kit, agents, store: new OrchestrationStore(files, kit.Harness.Output), fileSystem: files);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // The stream as the next answer reads it from the copy's end on, and the year digit of its last line.
        var before = File.ReadAllText(stream);
        var last = before[..^1].LastIndexOf('\n') + 1;
        var said = before.IndexOf("\"at\":\"", last, StringComparison.Ordinal) + "\"at\":\"".Length;
        Assert.True(said > "\"at\":\"".Length + last && char.IsAsciiDigit(before[said]), "the stream's last line says when it happened");
        (at, digit) = (System.Text.Encoding.UTF8.GetByteCount(before.AsSpan(0, said)), (byte)(before[said] == '9' ? '8' : '9'));
        Assert.True(File.ReadAllText(copy).Length < before.Length, "the copy ends before the stream's last line");
        files.Arm();

        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.True(files.Remade, "the stream was never made again");
        Assert.Equal(3, agents.Asked.Count);
        Assert.Equal(before, File.ReadAllText(copy));
    }

    /// <summary>
    /// A whole line of the bytes the copy of a step's stream agrees with the stream in, which does not read as an event, is
    /// the stream's own damage - those bytes are the stream's lines - so the answer that reads the copy once against the
    /// stream refuses it naming the stream, never the copy, which the tool alone writes. Red where the refusal names the
    /// copy.
    /// </summary>
    [Fact]
    public async Task AWholeLineTheCopyAgreesWithTheStreamIn_ThatDoesNotRead_IsRefusedAsTheStreams()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = thread }, Token)).Passed);

        // The stream's second line, and the copy's with it, written over with what no event is, its line feed kept; the copy
        // then gains a torn tail, so it is not as long as the answer before left it and is read once against the stream.
        var bytes = File.ReadAllBytes(stream);
        var first = Array.IndexOf(bytes, (byte)'\n');
        var second = Array.IndexOf(bytes, (byte)'\n', first + 1);
        Assert.True(first > 0 && second > first + 1 && second < bytes.Length - 1, "the stream holds three lines at least");
        Array.Fill(bytes, (byte)'x', first + 1, second - first - 1);
        File.WriteAllBytes(stream, bytes);
        File.WriteAllBytes(copy, [.. bytes, .. "{\"torn"u8.ToArray()]);

        SaysWordAndCall(agents, directory, 2);
        var refused = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = thread }, Token);

        Assert.False(refused.Passed);
        Assert.StartsWith($"'{stream}' is {OrchestrationStore.StepStreamKind}, and does not read as one: line 2: ", refused.Error, StringComparison.Ordinal);
        Assert.EndsWith(". Nothing was changed: a record is never guessed at.", refused.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The copy of a step's stream, whose last batch an end of the process left an early page of as NULs - the lines after
    /// it whole - is read by a session's first answer as far as it agrees with the stream alone: those bytes are the
    /// stream's own lines, so the damage after them is cut and copied again from the stream, and the step goes on. Red
    /// where the copy is read to its end, its damaged line refusing the step at every session after.
    /// </summary>
    [Fact]
    public async Task ACopyOfAStepsStreamDamagedAfterTheLinesItAgreesWith_IsCutThere_AndTheStepGoesOn()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var answers = new FlowAnswerGiven[] { new("q1", "answer", "go on", "ask", Attempt: 1), new("q2", "answer", "go on", "ask", Attempt: 1) };

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = new FlowEarlierVisits(new FlowVisitsRead(), []) }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: answers[..1]) with { Earlier = new FlowEarlierVisits(new FlowVisitsRead(), []) }, Token)).Passed);

        // The copy's second line NULs to its line feed, its first and every line after it whole.
        var bytes = File.ReadAllBytes(copy);
        var first = Array.IndexOf(bytes, (byte)'\n');
        var second = Array.IndexOf(bytes, (byte)'\n', first + 1);
        Assert.True(first > 0 && second > first + 1 && second < bytes.Length - 1, "the copy holds three lines at least");
        Array.Fill(bytes, (byte)0, first + 1, second - first - 1);
        File.WriteAllBytes(copy, bytes);

        var found = File.ReadAllText(stream);
        SaysWordAndCall(agents, directory, 2);
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: answers) with { Earlier = new FlowEarlierVisits(new FlowVisitsRead(), []) }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(found, File.ReadAllText(copy));
    }

    /// <summary>
    /// An answer of a step's second attempt, in the session whose answers kept the record of the first attempt's work, reads
    /// the newest attempt from its own first run: the part numbers the second attempt's iterations from its start and says
    /// nothing gained of the first attempt's last iteration. Red where the reading kept at the copy's end goes on across a
    /// run of another attempt (AgentAttempt.GoOn).
    /// </summary>
    [Fact]
    public async Task AnAnswerOfALaterAttemptInTheSameSession_ReadsThatAttemptFromItsOwnStart()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var NL = Environment.NewLine;

        SaysWordAndCall(agents, directory, 0);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, "go on 1");
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]) with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 2, "the second attempt");
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", attempt: 2) with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 3, "go on 3");
        var gone = await runner.RunAsync(Run(kit, agent: "reader", attempt: 2, answers: [new FlowAnswerGiven("q2", "answer", "go on", "ask", Attempt: 2)]) with { Earlier = thread }, Token);

        Assert.True(gone.Passed, gone.Error);
        var part = agents.Asked[^1].Continuation!.Text!;
        Assert.Contains($"iteration 1 of 1:{NL}word 2", part, StringComparison.Ordinal);
        Assert.DoesNotContain("word 1", part, StringComparison.Ordinal);
        Assert.DoesNotContain("After iteration", part, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step an answer goes on with over many answers, on a client no conversation can be handed to, whose record of its
    /// own work is many pages, reads of that record at each answer what its pages need of what the answer appended alone:
    /// the record's pages are laid on from its last page as the answer before left it, over the part, kept with what is
    /// kept for the step's visits and in the log beside the record - a line of the marks of the pages laid on appended to it
    /// alone - and the page the part begins on read alone. Each part holds a line as wide as a page, so every answer's pages
    /// fall as the one before's did. The bytes the answers read of the record, and those they write of the log of its pages,
    /// grow alike over each six answers of eighteen. Red where an answer lays the record's pages from its start, or
    /// writes every page's mark again.
    /// </summary>
    [Fact]
    public async Task ARecordOfAStepsOwnWorkOfManyPagesOverAnswers_ReadsOfItselfAndWritesOfItsPagesWhatEachAnswerNeedsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var counted = new CountedFiles(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var record = Path.GetFileName(AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId));
        var log = Path.GetFileName(DssHarness.Core.Pages.TextPagesFreshness.FileOf(AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId)));
        var answers = new List<FlowAnswerGiven>();
        var reads = new long[31];
        var marks = new long[31];
        var wide = " " + new string('w', KeptResults.Room - 12);
        static string Said(int answer) => answer.ToString(System.Globalization.CultureInfo.InvariantCulture);

        SaysWordAndCall(agents, directory, 0, wide: wide);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);

        for (var answer = 1; answer <= 30; answer++)
        {
            SaysWordAndCall(agents, directory, answer, wide: wide);
            answers.Add(new FlowAnswerGiven($"q{Said(answer)}", "answer", "go on", "ask", Attempt: 1));
            var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [.. answers]) with { Earlier = thread }, Token);

            Assert.True(gone.Passed, gone.Error);
            reads[answer] = counted.ReadFrom(record);
            marks[answer] = counted.WrittenTo(log);
        }

        // Counted from the twelfth answer on, as many of them as before: from there every number a page's lines hold - the
        // answer's, the iteration's before it - is written in two digits, so each answer's page holds as many bytes.
        LinearWork.Grows(answered => reads[12 + answered] - reads[12], 6, "the bytes the answers read of the record of the step's own work");
        LinearWork.Grows(answered => marks[12 + answered] - marks[12], 6, "the bytes the answers write of the log of the record's pages");

        // The record is many pages, and the last message gives the page its part begins on and says that its iterations go on
        // after it; their word, a line as wide as a page, begins the page after the one that holds the part's first lines.
        const string Begins = "the part this answer added begins on page ";
        var given = agents.Asked[^1].Continuation!.Text!;
        Assert.Contains(Begins, given, StringComparison.Ordinal);

        var first = int.Parse(given[(given.IndexOf(Begins, StringComparison.Ordinal) + Begins.Length)..].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture);

        Assert.Contains($": pages {Said(first)} to ", given, StringComparison.Ordinal);
        Assert.Contains("the iterations since the part before, the newest first:", given[given.IndexOf(Begins, StringComparison.Ordinal)..].ToLowerInvariant(), StringComparison.Ordinal);
        Assert.Contains("word 29 www", (await KeptResults.Of(kit.Harness.FileSystem, directory).ReadAsync(KeptResults.ContinuationId, first + 1, Token))!.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A conversation that reads the record of a step's own work - read_result by the continuation record's id - finds the
    /// pages the record's writer laid after its last write and kept beside it standing by the record's length and its last
    /// page read alone, and reads the page asked: never the record whole, and never saying its pages were laid again. Red
    /// where read_result lays the record anew in each conversation.
    /// </summary>
    [Fact]
    public async Task AConversationReadingTheRecordOfAStepsOwnWork_TakesThePagesItsWriterKeptBesideIt_ReadingThePageAskedAndTheLastAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var thread = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var file = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var wide = " " + new string('w', KeptResults.Room - 12);

        SaysWordAndCall(agents, directory, 0, wide: wide);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Earlier = thread }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, wide: wide);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]) with { Earlier = thread }, Token)).Passed);

        var length = new FileInfo(file).Length;
        var kept = (await DssHarness.Core.Pages.TextPagesFreshness.KeptBesideAsync(kit.Harness.FileSystem, file, DssHarness.Core.Pages.PageKey.OfCall(KeptResults.ContinuationId), length, Token))!.Pages;
        var counted = new CountedFiles(kit.Harness.FileSystem);

        var page = await KeptResults.Of(counted, directory).ReadAsync(KeptResults.ContinuationId, 2, Token);

        // Its last page, to find the pages standing; then the page asked, after the bytes that say the record's encoding.
        Assert.Equal(length, kept.Appended);
        Assert.Equal((length - kept.Marks[^1].Offset) + 4 + (kept.Marks[2].Offset - kept.Marks[1].Offset), counted.ReadFrom(Path.GetFileName(file)));
        Assert.Equal((2, kept.Marks.Count, (string?)null), (page!.Page, page.Pages, page.Note));
    }

    /// <summary>
    /// A session that goes on with a step's own work after a resume finds what is kept of its record in no memory: it reads
    /// the record for whether it is this work's and the copy of the stream once against the stream, keeps the copy as far as
    /// it agrees in whole lines - a torn line an append left cut - appends from there, and appends its part to the record:
    /// the iterations since, what the iteration the part before said last gained since - the engine's message after it -
    /// alone, and again what no part of this session said: the step so far, and that no handoff and no red build or test
    /// stands now - the parts before may have said one. Red where the resume writes the record whole, copies the stream
    /// from its start, keeps the torn line, says what an iteration gained never or whole again, or takes what it says for
    /// what a part of this session said.
    /// </summary>
    [Fact]
    public async Task AResumeGoingOnWithAStepsOwnWork_KeepsTheRecordAndTheCopyAsFarAsTheyAgree_AndAppendsFromThere()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var copy = Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName);
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var session = new FlowEarlierVisits(new FlowVisitsRead(), []);
        static FlowAnswerGiven Answer(int at) => new($"q{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "answer", "go on", "ask", Attempt: 1);

        SaysWordAndCall(agents, directory, 0, "the task");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Earlier = session }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, "go on 1");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1)]) with { Earlier = session }, Token)).Passed);
        SaysWordAndCall(agents, directory, 2, "go on 2");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1), Answer(2)]) with { Earlier = session }, Token)).Passed);

        // A torn line an append left at the copy's end, then a resume: a new session, nothing kept.
        File.AppendAllText(copy, "{\"type\":\"assis");
        SaysWordAndCall(agents, directory, 3, "go on 3");
        var resumed = new FlowEarlierVisits(new FlowVisitsRead(), []);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1), Answer(2), Answer(3)]) with { Earlier = resumed }, Token)).Passed);

        var stream = File.ReadAllText(Path.Combine(directory, StoredStream.FileName));
        var copied = File.ReadAllText(copy);
        Assert.StartsWith(copied, stream, StringComparison.Ordinal);
        Assert.Contains("word 2", copied, StringComparison.Ordinal);
        Assert.EndsWith("\n", copied, StringComparison.Ordinal);
        Assert.DoesNotContain("word 3", copied, StringComparison.Ordinal);

        var whole = File.ReadAllText(record);
        Assert.Equal(2, whole.Split("What this answer's going on added to the record, after the part before").Length - 1);
        Assert.Equal(1, whole.Split("word 0").Length - 1);
        Assert.Equal(1, whole.Split("word 2").Length - 1);
        Assert.Equal(1, whole.Split("go on 1").Length - 1);

        var part = agents.Asked[^1].Continuation!.Text!;
        Assert.Contains("word 2", part, StringComparison.Ordinal);
        Assert.DoesNotContain("word 1", part, StringComparison.Ordinal);
        Assert.Contains($"After iteration 2, since the part before said it:{Environment.NewLine}{AgentContinuation.EngineSaid}{Environment.NewLine}go on 2", part, StringComparison.Ordinal);
        Assert.Contains($"The steps so far, the oldest first:{Environment.NewLine}{Environment.NewLine}- step 'think' ended done.", part, StringComparison.Ordinal);
        Assert.Contains($"{Environment.NewLine}{Environment.NewLine}{AgentContinuation.HandoffGone}{Environment.NewLine}{Environment.NewLine}{AgentContinuation.RedLegsGone}{Environment.NewLine}{Environment.NewLine}", part, StringComparison.Ordinal);
    }

    /// <summary>
    /// A part of the record of a step's own work that an end of the process tore - half an append, its last character cut
    /// part way - is cut at the next session's first answer, where the file beside the record says its last whole part
    /// ends: the record holds the parts before it as they were and the new part right after them, nothing of the torn one,
    /// and reads as UTF-8 again. Red where the torn part is kept and the new part appended after it.
    /// </summary>
    [Fact]
    public async Task APartOfTheRecordOfAStepsOwnWorkAnEndTore_IsCutAtTheNextSessionsFirstAnswer_TheNewPartAfterTheLastWholeOne()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var session = new FlowEarlierVisits(new FlowVisitsRead(), []);
        var nl = Environment.NewLine;
        static FlowAnswerGiven Answer(int at) => new($"q{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "answer", "go on", "ask", Attempt: 1);

        SaysWordAndCall(agents, directory, 0, "the task");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Earlier = session }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, "go on 1");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1)]) with { Earlier = session }, Token)).Passed);

        // Half a part, its last character cut after its first byte, as an end of the process leaves an append.
        var before = File.ReadAllBytes(record);
        using (var torn = new FileStream(record, FileMode.Append))
        {
            torn.Write(System.Text.Encoding.UTF8.GetBytes($"{nl}{nl}What this answer's going on added to the record, é")[..^1]);
        }

        SaysWordAndCall(agents, directory, 2, "go on 2");
        var resumed = new FlowEarlierVisits(new FlowVisitsRead(), []);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1), Answer(2)]) with { Earlier = resumed }, Token)).Passed);

        var given = agents.Asked[^1].Continuation!.Text!;
        var added = given[given.IndexOf("What this answer's going on added to the record, after the part before", StringComparison.Ordinal)..];
        var now = File.ReadAllBytes(record);

        Assert.Equal(before.Concat(System.Text.Encoding.UTF8.GetBytes(nl + nl + added)).ToArray(), now);
        Assert.Contains("word 1", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(now), StringComparison.Ordinal);
    }

    /// <summary>
    /// The record of a step's own work longer than a page, whose new part begins a page - the blank line that parts it from
    /// the part before the last line of the page before - is given by the page the part begins on: the step's first message
    /// says that page and holds it, the part's first line among it, and its index says the page each named part of the part
    /// is on. Red where the page given is the one before, which holds the parts before alone.
    /// </summary>
    [Fact]
    public async Task ARecordOfAStepsOwnWorkLongerThanAPage_WhosePartBeginsAPage_IsGivenByThePageThePartBeginsOn()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var session = new FlowEarlierVisits(new FlowVisitsRead(), []);
        static FlowAnswerGiven Answer(int at) => new($"q{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "answer", "go on", "ask", Attempt: 1);

        SaysWordAndCall(agents, directory, 0, "the task");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Earlier = session }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, "go on 1");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1)]) with { Earlier = session }, Token)).Passed);

        // The record so far, as a session's first answer finds it: its opening line, then a line that leaves its first page
        // room for the blank line before the next part alone - each line costs its characters and its end.
        var opening = "You are going on with work begun by step 'think'.";
        var filler = new string('x', KeptResults.Room - opening.Length - 3);
        File.WriteAllText(record, $"{opening}\n{filler}");
        File.WriteAllText(AgentContinuation.EndFileOf(record), (opening.Length + 1 + filler.Length).ToString(System.Globalization.CultureInfo.InvariantCulture));

        SaysWordAndCall(agents, directory, 2, "go on 2");
        var resumed = new FlowEarlierVisits(new FlowVisitsRead(), []);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [Answer(1), Answer(2)]) with { Earlier = resumed }, Token)).Passed);

        var given = agents.Asked[^1].Continuation!.Text!;
        var nl = Environment.NewLine;
        var index = string.Join(
            nl,
            "the part this answer added begins on page 2, which follows, and read_result with id 'continuation-record' and page gives each of the rest. What each page of that part holds:",
            "- the iterations since the part before, the newest first (iterations 2 to 2): page 2",
            "- what iteration 1 gained since the part before: page 2",
            "- the handoff: page 2",
            "- the last red build or test: page 2",
            "- the steps so far, the oldest first (1 of them): page 2",
            "- the files changed (0 of them): page 2");

        Assert.Contains(index + nl + nl, given, StringComparison.Ordinal);
        Assert.Contains("What this answer's going on added to the record, after the part before", given[given.IndexOf(index, StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 64), given, StringComparison.Ordinal);
    }

    /// <summary>
    /// The record of a step's own work, the copy of its stream, or the log of the paths its agent changed, that another
    /// program holds as an answer appends to it - a virus scanner, a reader that shares no writing of it - is waited for by
    /// the work's stop, as every file opened anew for each change is, and appended to once it lets go: the answer goes on,
    /// nothing of it lost. Red where any is opened at once, and the answer fails on the holder.
    /// </summary>
    /// <param name="holding">The file held: "record", "copy" or "changes".</param>
    [Theory]
    [InlineData("record")]
    [InlineData("copy")]
    [InlineData("changes")]
    public async Task ARecordOfAStepsOwnWorkAnotherProgramHolds_IsWaitedFor_AndTheAnswersPartAppendedOnceItLetsGo(string holding)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var directory = kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader");
        var record = AgentCallRecords.ResultFile(directory, KeptResults.ContinuationId);
        var file = holding switch
        {
            "copy" => Path.Combine(OrchestratorLayout.HandedDirectory(directory), AgentContinuation.CopiesFolder, StoredStream.FileName),
            "changes" => Path.Combine(AgentContinuedVisits.FolderOf(directory), AgentChangedPaths.FileName),
            _ => record,
        };
        var held = new EntryLogTests.HeldLog(kit.Harness.FileSystem, () => new DssHarness.Core.FileSystem.AppendFileHeldException("another writer holds its claim.", new IOException("held")), file);
        var runner = Runner(kit, agents, fileSystem: held);
        var session = new FlowEarlierVisits(new FlowVisitsRead(), []);
        static FlowAnswerGiven Answer(int at) => new($"q{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "answer", "go on", "ask", Attempt: 1);

        SaysWordAndCall(agents, directory, 0, "the task");
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Earlier = session }, Token)).Passed);
        SaysWordAndCall(agents, directory, 1, "go on 1");
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: [Answer(1)]) with { Earlier = session }, Token)).Passed);

        // The next answer's part meets the file held twice, then free - the agent's fold before it changed a path, which
        // the log of the paths changed is appended. The run's first fold, so f1: a ledger's folds are numbered in order.
        var fold = new FlowFoldEntry("f1", "think", 1, "fold", "reader", "applied", DateTimeOffset.UtcNow, [new FlowFoldPath("src/a.cs", "written", null, new string('a', 64), Changed: true)], [], SettledAt: DateTimeOffset.UtcNow);
        _ = kit.Harness.OrchestrationStore.UpdateFolds(kit.Layout, _ => new FlowFoldChange(Folds: [fold]));
        var opened = held.Openings;
        held.Refusals = 2;
        SaysWordAndCall(agents, directory, 2, "go on 2");
        var gone = await runner.RunAsync(Run(kit, agent: "reader", answers: [Answer(1), Answer(2)]) with { Earlier = session }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(3, held.Openings - opened);
        Assert.Equal(1, File.ReadAllText(record).Split("What this answer's going on added to the record, after the part before").Length - 1);
        Assert.Contains("word 1", File.ReadAllText(record), StringComparison.Ordinal);
        Assert.Equal("{\"path\":\"src/a.cs\",\"changed\":true}\n", File.ReadAllText(Path.Combine(AgentContinuedVisits.FolderOf(directory), AgentChangedPaths.FileName)));
    }

    /// <summary>
    /// The file a thread of visits is kept in that another program holds as a session appends the visits' parts - a virus
    /// scanner, a reader that shares no writing of it - is waited for by the work's stop, and written once it lets go: the
    /// step goes on, every visit's part in it. Red where the file is opened at once, and the step fails on the holder.
    /// </summary>
    [Fact]
    public async Task AThreadsFileOfVisitsAnotherProgramHolds_IsWaitedFor_AndWrittenOnceItLetsGo()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var visits = Enumerable.Range(1, 2).Select(at => new FlowWorkedFrom($"fix#{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}.rework", "reader")).ToList();
        foreach (var visit in visits)
        {
            kit.Harness.OrchestrationStore.WriteStepRecord(Path.Combine(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visit.Instance, "reader"), OrchestratorLayout.StepRecordFileName), new FlowStepRecord(visit.Instance, "fix.rework", false, "Done", 1, 1, [], []));
        }

        var file = Path.Combine(AgentContinuedVisits.FolderOf(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, visits[0].Instance, "reader")), AgentContinuedVisits.FileName);
        var held = new EntryLogTests.HeldLog(kit.Harness.FileSystem, () => new DssHarness.Core.FileSystem.AppendFileHeldException("another writer holds its claim.", new IOException("held")), file) { Refusals = 2 };
        var handed = new FlowEarlierVisits(new FlowVisitsRead(), [.. visits]);
        var nl = Environment.NewLine;

        var gone = await Runner(kit, agents, fileSystem: held).RunAsync(Run(kit, agent: "reader", workedFrom: handed.After([], newestLast: false), goesOnWith: handed.After([], newestLast: true)) with { Earlier = handed }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal(3, held.Openings);
        Assert.Equal($"- step 'fix#1.rework' ended done.{nl}{nl}- step 'fix#2.rework' ended done.{nl}{nl}", File.ReadAllText(file));
    }

    /// <summary>
    /// The continuation record is of the work the step's conversation goes on with: the steps so far oldest first - the
    /// work its resume names, then the visits it went through - and the conversation kept for it to ask for is that of the
    /// newest of them, never an older visit's.
    /// </summary>
    [Fact]
    public async Task AContinuationRecord_GoesOnFromTheNewestOfTheWork_AndListsItOldestFirst()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        foreach (var (instance, said) in new[] { ("implement", "the implementer's last word"), ("fix#1.rework", "the first round's last word"), ("fix#2.rework", "the second round's last word") })
        {
            var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.AgentStepDirectory("reader", instance), new Masking());
            await stream.EmitAsync(new RunStarted(1));
            await stream.EmitAsync(new TurnStarted(1));
            await stream.EmitAsync(new AssistantMessage(said, []));
            await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));
            stream.Dispose();
        }

        var gone = await Runner(kit, agents).RunAsync(
            Run(
                kit,
                agent: "reader",
                workedFrom: [new FlowWorkedFrom("implement", "reader"), new FlowWorkedFrom("fix#3.review", "reader"), new FlowWorkedFrom("fix#2.rework", "reader"), new FlowWorkedFrom("fix#1.rework", "reader")],
                goesOnWith: [new FlowWorkedFrom("implement", "reader"), new FlowWorkedFrom("fix#1.rework", "reader"), new FlowWorkedFrom("fix#2.rework", "reader")]),
            Token);

        Assert.True(gone.Passed, gone.Error);

        var continuation = agents.Asked.Single().Continuation!.Text!;

        Assert.Contains("You are going on with work begun by step 'implement'.", continuation, StringComparison.Ordinal);
        Assert.Contains($"- step 'implement' ended done.{Environment.NewLine}{Environment.NewLine}- step 'fix#1.rework' ended done.{Environment.NewLine}{Environment.NewLine}- step 'fix#2.rework' ended done.{Environment.NewLine}", continuation, StringComparison.Ordinal);

        // The conversation is none of what it is given: it is kept to be asked for, the newest step's alone.
        Assert.DoesNotContain("last word", continuation, StringComparison.Ordinal);
        var conversation = File.ReadAllText(AgentCallRecords.ResultFile(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "think", "reader"), KeptResults.ContinuationId));
        Assert.Contains("the second round's last word", conversation, StringComparison.Ordinal);
        Assert.DoesNotContain("the first round's last word", conversation, StringComparison.Ordinal);
        Assert.DoesNotContain("fix#3.review", continuation, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step that works in an agent's worktree is given it: the worktree's path on the disk - the one its record
    /// resolves under the worktrees root, never the record's address - as its workspace's worktree and its working
    /// directory, and among the roots it writes.
    /// </summary>
    [Fact]
    public async Task AStepWorkingInAnAgentsWorktree_IsGivenTheWorktreeAsItsWorkingDirectory()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");

        Assert.True(Directory.Exists(worktree));
        Assert.NotEqual(worktree, kit.Record("ag").Worktree);

        await Runner(kit, agents).RunAsync(Run(kit, agent: "ag"), Token);

        var asked = agents.Asked.Single();
        Assert.Equal(worktree, asked.Workspace.Worktree);
        Assert.Equal(worktree, asked.Workspace.WorkingDirectory);
        Assert.Equal(kit.Layout.WorkDirectory("ag"), asked.Workspace.WorkDirectory);
        Assert.Equal([worktree, kit.Layout.WorkDirectory("ag")], asked.Ground!.WritableRoots);
    }

    /// <summary>
    /// A file a run's own file input named, never committed, is in no agent's tree - a worktree is cut from the commit the
    /// run started on, and the tree of an agent that only reads is brought to the main checkout's HEAD, untracked files
    /// cleaned - and reaches both alike as the copy the run made of it as it started, which is what a step reads for the
    /// input: each step's ground reads the run's inputs, where the copy is, and writes none of it.
    /// </summary>
    [Fact]
    public async Task AnUncommittedFileARunsFileInputNamed_IsReadAsItsCopy_ByAFoldedAgentAndByOneThatOnlyReads()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        await kit.CreateReadingAgentAsync("reader");

        // The person's plan, written after the agents' trees were made and never committed; the run copies it at its start.
        OrchestrationKit.Write(kit.Main, Path.Combine("notes", "plan.md"), "the plan, never committed\n");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\ninputs:\n  - name: plan\n    kind: file\nsteps:\n  - name: orient\n    type: orient\n");
        var given = new Dictionary<string, string>(StringComparer.Ordinal) { ["plan"] = "notes/plan.md" };

        using (var files = FlowInputs.OpenFiles(kit.Harness.FileSystem, kit.Harness.Platform, definition, FlowInputs.Resolve(definition, given), FlowSessionsTests.InputGround(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main))))
        {
            files.Keep(kit.Harness.FileSystem, kit.Layout, TestContext.Current.CancellationToken);
        }

        var copy = FlowInputs.AsRead(definition, given, kit.Layout)["plan"];

        Assert.Equal(kit.Layout.InputCopy("plan", "notes/plan.md"), copy);

        foreach (var agent in new[] { "ag", "reader" })
        {
            Assert.True((await Runner(kit, agents).RunAsync(Run(kit, prompt: $"Read the plan at {copy}.", agent: agent), Token)).Passed);
        }

        Assert.Equal(2, agents.Asked.Count);

        foreach (var asked in agents.Asked)
        {
            // The person's file is not in the tree the agent works in: the copy is all it has of it.
            Assert.False(File.Exists(Path.Combine(asked.Workspace.Worktree!, "notes", "plan.md")), $"{asked.Agent}'s tree holds no uncommitted file of the main checkout's");
            Assert.Contains(kit.Layout.InputsDirectory, asked.Ground!.ReadRoots);

            var paths = new ConfinedPaths(kit.Harness.FileSystem, kit.Harness.Platform, asked.Ground);
            var policy = new DssHarness.Core.Agents.Policy.AgentPolicy(kit.Harness.FileSystem, kit.Harness.Platform, asked.Ground);

            Assert.Null(paths.Read(copy).Denied);
            Assert.Equal(DssHarness.Core.Agents.Policy.AgentPolicyAnswer.Allow, policy.Read(copy));
            Assert.Equal(ConfinedPaths.RootsRule, paths.Write(copy).Denied?.Rule);
            Assert.Equal("the writable roots", Assert.IsType<DssHarness.Core.Agents.Policy.AgentPolicyAnswer.Denied>(policy.Write(copy)).Rule);
        }

        Assert.Equal("the plan, never committed\n", File.ReadAllText(copy));
    }

    /// <summary>
    /// A step that works as an agent that only reads starts in a tree of its own, as one with a worktree starts in its
    /// worktree, the tree at the main checkout's HEAD: a path relative to where it starts - its tools', its commands',
    /// those its prompt writes from the repository's root - names what the repository committed. It may write that tree and
    /// its work directory, and reads the main checkout besides. What it wrote in its tree - a tracked file changed, a file
    /// made, an ignored one built - is gone as its next step starts, the tree brought to the commit the main checkout has
    /// made since, and none of the main checkout's uncommitted state in it; the record names the new commit.
    /// </summary>
    [Fact]
    public async Task AStepWorkingAsAnAgentThatOnlyReads_StartsInItsOwnTreeAtTheMainCheckoutsHead_AndWhatItWroteIsGoneAsTheNextStarts()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");
        var work = kit.Layout.WorkDirectory("reader");
        agents.Answer = step =>
        {
            OrchestrationKit.Write(step.Workspace.WorkingDirectory, "a.txt", "the agent's scratch edit\n");
            OrchestrationKit.Write(step.Workspace.WorkingDirectory, "made.txt", "the agent made this\n");
            OrchestrationKit.Write(step.Workspace.WorkingDirectory, Path.Combine("evidence", "built.log"), "ignored, built by the agent\n");
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };

        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token)).Passed);

        var asked = agents.Asked.Single();
        Assert.Equal(tree, asked.Workspace.Worktree);
        Assert.Equal(kit.Main, asked.Workspace.MainCheckout);
        Assert.Equal(tree, asked.Workspace.WorkingDirectory);
        Assert.Equal(tree, asked.Ground!.WorkingDirectory);
        Assert.Equal([tree, work], asked.Ground.WritableRoots);
        Assert.Contains(kit.Main, asked.Ground.ReadRoots);
        Assert.Equal("the agent's scratch edit\n", OrchestrationKit.Read(tree, "a.txt"));

        // The main checkout moves on: a commit, and a change it holds uncommitted.
        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        OrchestrationKit.Write(kit.Main, "b.txt", "uncommitted in the main tree\n");
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var seen = new List<(string? A, string? B, string? C, bool Made, bool Built)>();
        agents.Answer = step =>
        {
            var at = step.Workspace.WorkingDirectory;
            seen.Add((
                OrchestrationKit.Read(at, "a.txt"),
                OrchestrationKit.Read(at, "b.txt"),
                File.Exists(Path.Combine(at, "c.txt")) ? OrchestrationKit.Read(at, "c.txt") : null,
                File.Exists(Path.Combine(at, "made.txt")),
                File.Exists(Path.Combine(at, "evidence", "built.log"))));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };

        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Instance = "next" }, Token)).Passed);

        Assert.Equal(tree, agents.Asked[1].Workspace.WorkingDirectory);
        Assert.Equal([("one\n", "two\n", "committed since\n", false, false)], seen);
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal(head, kit.Record("reader").Base);
        Assert.Equal("uncommitted in the main tree\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A step working as an agent that only reads that names the commit its tree starts at - the run's start, which the
    /// main checkout has moved on from - starts in its tree at that commit, not at the main checkout's HEAD: every file as
    /// that commit holds it, a file committed since not there, what an earlier step wrote gone, the tree's HEAD that commit
    /// and the record naming it. The next step of the agent that names none starts at the main checkout's HEAD again.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyReadsAndNamesACommit_StartsInItsTreeAtThatCommit_AndOneThatNamesNoneAtTheHead()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        OrchestrationKit.Write(tree, "made.txt", "an earlier step of the agent made this\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "changed since\n");
        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var seen = new List<(string? A, bool C, bool Made, string? Head)>();
        agents.Answer = step =>
        {
            var at = step.Workspace.WorkingDirectory;
            seen.Add((
                OrchestrationKit.Read(at, "a.txt"),
                File.Exists(Path.Combine(at, "c.txt")),
                File.Exists(Path.Combine(at, "made.txt")),
                kit.Harness.GitClient.ResolveCommitAsync(at, "HEAD", Token).GetAwaiter().GetResult()));
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };
        var run = Run(kit, agent: "reader");
        var runner = Runner(kit, agents);

        var atStart = await runner.RunAsync(run with { Step = run.Step with { Commit = start } }, Token);

        Assert.True(atStart.Passed, atStart.Error);
        Assert.Equal([("one\n", false, false, start)], seen);
        Assert.Equal(tree, agents.Asked.Single().Workspace.WorkingDirectory);
        Assert.Equal(start, kit.Record("reader").Base);

        Assert.True((await runner.RunAsync(run with { Instance = "next" }, Token)).Passed);

        Assert.Equal(("changed since\n", true, false, head), seen[1]);
        Assert.Equal(head, kit.Record("reader").Base);
    }

    /// <summary>
    /// A step working as an agent that only reads whose commit names none the repository holds fails as it starts, its
    /// agent never asked, saying the tree was not brought to the commit the step names and what that named: the tree
    /// stands as it stood - what an earlier step wrote there kept - and the record names the commit it stood on.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyReadsAndNamesACommitTheRepositoryDoesNotHold_Fails_NothingChanged()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        OrchestrationKit.Write(tree, "made.txt", "an earlier step of the agent made this\n");
        var run = Run(kit, agent: "reader");
        const string Unknown = "0123456789abcdef0123456789abcdef01234567";

        var result = await Runner(kit, agents).RunAsync(run with { Step = run.Step with { Commit = Unknown } }, Token);

        Assert.False(result.Passed);
        Assert.Equal(HarnessExit.Refused, result.Exit);
        Assert.Equal(
            $"the tree of agent 'reader' of 'o1', which only reads, was not brought to the commit its step names: '{Unknown}', the commit asked for the tree of "
                + "agent 'reader' of 'o1', names no commit of the repository; name one the main checkout's repository holds. Nothing was changed.",
            result.Error);
        Assert.Empty(agents.Asked);
        Assert.Equal("an earlier step of the agent made this\n", OrchestrationKit.Read(tree, "made.txt"));
        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal(start, kit.Record("reader").Base);
    }

    /// <summary>
    /// An answer that goes on with an attempt goes on with the attempt's own tree: what the agent wrote there before it
    /// asked is there still as the answer goes on, never discarded part way through the attempt - and gone as the next
    /// attempt starts, which begins afresh.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatGoesOnWithAnAttempt_GoesOnInItsTreeAsTheAttemptLeftIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");
        var seen = new List<bool>();
        agents.Answer = step =>
        {
            seen.Add(File.Exists(Path.Combine(step.Workspace.WorkingDirectory, "made.txt")));
            OrchestrationKit.Write(step.Workspace.WorkingDirectory, "made.txt", "the agent made this\n");
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };
        var runner = Runner(kit, agents);

        await runner.RunAsync(Run(kit, agent: "reader"), Token);
        await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]), Token);
        await runner.RunAsync(Run(kit, agent: "reader", attempt: 2, answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]), Token);

        Assert.Equal([false, true, false], seen);
        Assert.Equal("The person answered:\ngo on", agents.Asked[1].Prompt);
        Assert.All(agents.Asked, asked => Assert.Equal(tree, asked.Workspace.WorkingDirectory));
        Assert.Equal(new AgentReadiedFor("think", 2), kit.Record("reader").ReadiedFor);
    }

    /// <summary>
    /// An answer that goes on with an attempt in a tree the agent's record says was last brought for another attempt -
    /// another step working as the agent started while this one waited on its answer, for a waiting step holds no tree -
    /// or for none, as a record an older tool wrote says, brings the tree to the main checkout's HEAD again, as a start
    /// does: what either step wrote there is gone, the record names this attempt again, and the agent is told so at the
    /// head of the message it goes on with.
    /// </summary>
    [Theory]
    [InlineData("another step's start")]
    [InlineData("a record that names none")]
    public async Task AnAnswerThatGoesOnInATreeBroughtForAnotherSinceItWaited_BringsItThereAgain_AndTellsItsAgent(string since)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");
        var seen = new List<(bool Mine, bool Theirs)>();
        var writes = "mine.txt";
        agents.Answer = step =>
        {
            seen.Add((File.Exists(Path.Combine(step.Workspace.WorkingDirectory, "mine.txt")), File.Exists(Path.Combine(step.Workspace.WorkingDirectory, "theirs.txt"))));
            OrchestrationKit.Write(step.Workspace.WorkingDirectory, writes, "scratch\n");
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };
        var runner = Runner(kit, agents);

        Assert.True((await runner.RunAsync(Run(kit, agent: "reader"), Token)).Passed);

        // The main checkout moves on while the attempt waits, and its tree is brought elsewhere - or nothing tells who for.
        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        if (since == "another step's start")
        {
            writes = "theirs.txt";
            Assert.True((await runner.RunAsync(Run(kit, agent: "reader") with { Instance = "other" }, Token)).Passed);
            Assert.Equal(new AgentReadiedFor("other", 1), kit.Record("reader").ReadiedFor);
        }
        else
        {
            kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "reader", current => current with { ReadiedFor = null });
        }

        Assert.True((await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]), Token)).Passed);

        Assert.Equal((false, false), seen[^1]);
        Assert.Equal(
            $"While this step waited for its answer, your tree was brought to the main checkout's HEAD ({head}) again, for another step may have worked in it meanwhile: "
                + "whatever you wrote there is gone, and the tree holds exactly what that commit holds.\n\nThe person answered:\ngo on",
            agents.Asked[^1].Prompt);
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal((head, new AgentReadiedFor("think", 1)), (kit.Record("reader").Base, kit.Record("reader").ReadiedFor));
        Assert.Equal("committed since\n", OrchestrationKit.Read(tree, "c.txt"));
    }

    /// <summary>
    /// A record an older tool wrote of an agent that only reads - "access": "read" and no tree - is given its tree as the
    /// agent's next step starts: made at the main checkout's HEAD by the making every agent's tree is made by, the step
    /// started in it, and the record naming it.
    /// </summary>
    [Fact]
    public async Task AStepWorkingAsAnAgentThatOnlyReads_WhoseRecordAnOlderToolWrote_IsGivenItsTreeAsItStarts()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/reader", force: true, deleteEvidence: true, cancellationToken: Token);
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "reader", current => current with { Worktree = null, Tree = null, WorktreesRoot = null, Base = null });
        var tree = kit.Worktree("reader");
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        Assert.False(Directory.Exists(tree));

        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token)).Passed);

        var asked = agents.Asked.Single();
        Assert.Equal(tree, asked.Workspace.Worktree);
        Assert.Equal(tree, asked.Workspace.WorkingDirectory);
        Assert.Equal([tree, kit.Layout.WorkDirectory("reader")], asked.Ground!.WritableRoots);
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal(("o1/reader", AgentRecord.TreeRepository, head), (kit.Record("reader").Worktree, kit.Record("reader").Tree, kit.Record("reader").Base));
    }

    /// <summary>
    /// A step working as an agent that only reads whose writes narrow its tree records what the tree holds untracked as it
    /// first starts after the tree is brought to the main checkout's HEAD: what an earlier step of the agent made there is
    /// gone by then, so the record holds none of it, and a path the step's own commands make is one it may take back.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyReadsWhoseWritesNarrowItsTree_RecordsItsTreeAsTheResetLeftIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");
        File.WriteAllText(Path.Combine(tree, "before.o"), "made by an earlier step of the agent");
        var run = Run(kit, agent: "reader");
        run = run with { Step = run.Step with { Writes = new FlowList(["Makefile"], Expression: null) } };

        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);

        var record = Path.Combine(kit.Layout.InstanceDirectory("think", "reader"), OrchestratorLayout.StepUntrackedFileName);
        var asked = agents.Asked.Single();

        Assert.False(File.Exists(Path.Combine(tree, "before.o")));
        Assert.Equal(tree, asked.Ground!.StepStart!.Worktree);
        Assert.Empty(asked.Ground.StepStart.Untracked);
        Assert.Equal(["{\"paths\":0}"], File.ReadAllLines(record));
    }

    /// <summary>
    /// A step whose writes narrow its worktree records, as it first starts and before its agent is started, what the
    /// worktree holds untracked, and hands that record to its agent's ground; every later start of the step - another
    /// attempt, an answer, a resume - reads the record its first start took, so a path its commands made since is one it may
    /// take back. A step whose writes narrow nothing records nothing.
    /// </summary>
    [Fact]
    public async Task AStepWhoseWritesNarrowItsWorktree_RecordsWhatItHeldUntrackedAsItFirstStarted()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");
        File.WriteAllText(Path.Combine(worktree, "before.o"), "there before the step");

        var untracked = (await kit.Harness.GitClient.ListWorkingFilesAsync(worktree, Token)).Where(file => file.Untracked).Select(file => file.Name.Text).Order(StringComparer.Ordinal).ToList();
        var run = Run(kit, agent: "ag");
        run = run with { Step = run.Step with { Writes = new FlowList(["Makefile"], Expression: null) } };

        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);

        // What the step's first attempt made is no part of what the worktree held as the step began.
        File.WriteAllText(Path.Combine(worktree, "calc.o"), "made by the step's command");

        Assert.True((await Runner(kit, agents).RunAsync(run with { Attempt = 2 }, Token)).Passed);

        var record = Path.Combine(kit.Layout.InstanceDirectory("think", "ag"), OrchestratorLayout.StepUntrackedFileName);

        Assert.Contains("before.o", untracked);
        Assert.Equal([$"{{\"paths\":{untracked.Count}}}", .. untracked.Select(path => $"\"{path}\"")], File.ReadAllLines(record));
        Assert.Equal(2, agents.Asked.Count);
        Assert.All(agents.Asked, asked =>
        {
            Assert.Equal(worktree, asked.Ground!.StepStart!.Worktree);
            Assert.Equal(untracked, asked.Ground.StepStart.Untracked);
        });

        // A step whose writes narrow nothing has no delete narrowed, and records nothing.
        var open = Run(kit, agent: "ag") with { Instance = "open" };

        Assert.True((await Runner(kit, agents).RunAsync(open, Token)).Passed);
        Assert.Null(agents.Asked[^1].Ground!.StepStart);
        Assert.False(File.Exists(Path.Combine(kit.Layout.InstanceDirectory("open", "ag"), OrchestratorLayout.StepUntrackedFileName)));
    }

    /// <summary>
    /// What a program of a step whose writes narrow its worktree changed outside them as the engine was killed is put back as the
    /// step starts again, before its agent is asked, and the look it was told by goes as the attempt ends. Red where the start
    /// reads no look (WritesOutside.AgainAsync).
    /// </summary>
    [Fact]
    public async Task AStepThatStartsAgain_PutsBackWhatACutOffProgramChangedOutsideItsWrites()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var run = Run(kit, agent: "ag");
        run = run with { Step = run.Step with { Writes = new FlowList(["Makefile"], Expression: null) } };

        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);

        var worktree = kit.Worktree("ag");
        var name = (await kit.Harness.GitClient.ListIndexAsync(worktree, Token)).Select(entry => entry.Path).First(path => !path.Contains('/', StringComparison.Ordinal) && path != "Makefile");
        var tracked = Path.Combine(worktree, name);
        var held = File.ReadAllText(tracked);
        var directory = kit.Layout.InstanceDirectory("think", "ag");
        var ground = agents.Asked.Single().Ground!;
        await new DssHarness.Core.Agents.Runtime.WritesOutside(
            kit.Harness.FileSystem, kit.Harness.GitClient, TimeProvider.System, directory, ground.StepStart!, new DssHarness.Core.Agents.Policy.AgentPolicy(kit.Harness.FileSystem, kit.Harness.Platform, ground)).LookAsync(Token);
        File.WriteAllText(tracked, "cut off\n");

        Assert.True((await Runner(kit, agents).RunAsync(run with { Attempt = 2 }, Token)).Passed);
        Assert.Equal(held, File.ReadAllText(tracked));
        Assert.False(Directory.Exists(Path.Combine(directory, OrchestratorLayout.StepOutsideDirectoryName)));
    }

    /// <summary>
    /// A step whose writes narrow its worktree, whose start cannot tell what the worktree holds untracked - git refusing to
    /// list it, for a cause its words cannot say - does not start: it ends unmeasured, nothing of it begun, so it is run again, in the step's own words, the
    /// cause the refusal carries kept in the attempt's record, as every refusal a step hands on keeps its own
    /// (<c>FlowStepResult.Refused</c>); its agent is never asked, and no record of the worktree is written.
    /// </summary>
    [Fact]
    public async Task AStepWhoseStartCannotTellWhatItsWorktreeHeld_DoesNotStart_TheCauseKeptInItsRecord()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var git = Substitute.For<DssHarness.Core.Git.IGitClient>();
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<DssHarness.Core.Git.GitWorkingFile>>(DssHarness.Core.Git.GitFailure.Of("git could not list the worktree's files", new IOException("the index is torn"))));
        var run = Run(kit, agent: "ag");
        run = run with { Step = run.Step with { Writes = new FlowList(["Makefile"], Expression: null) } };

        var refused = await Runner(kit, agents, git: git).RunAsync(run, Token);

        Assert.Equal(
            (false, DssHarness.Core.Execution.LegExit.InputsMoved, true, "'think' does not start: what its worktree held untracked as the step began cannot be told, so nothing the step makes could be told apart: git could not list the worktree's files."),
            (refused.Passed, refused.Exit, refused.NothingBegan, refused.Error));
        Assert.Equal(
            ["git could not list the worktree's files", "the index is torn"],
            refused.Thrown!.Causes.Select(cause => cause.Message));
        Assert.Empty(agents.Asked);
        Assert.False(File.Exists(Path.Combine(kit.Layout.InstanceDirectory("think", "ag"), OrchestratorLayout.StepUntrackedFileName)));
    }

    /// <summary>
    /// A step that goes on with a person's answer, whose repository git does not answer for, waits nowhere itself: it says
    /// that the same attempt goes on, never that nothing began, which would begin its conversation again. One that never
    /// launched says that nothing began.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepWhoseRepositoryGitDoesNotAnswerFor_GoesOnInItsAttempt_OnlyWithAnAnswer(bool answered)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var loader = Substitute.For<DssHarness.Core.Repository.IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Repository.HarnessContext>(DssHarness.Core.Git.GitFailure.Of("Could not inspect the repository: index.lock is there.")));
        var clock = new JumpingClock();
        FlowAnswerGiven[] answers = answered ? [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)] : [];

        var result = await Runner(kit, agents, loader: loader, clock: clock).RunAsync(Run(kit, agent: "reader", answers: answers), Token);

        Assert.Equal((false, DssHarness.Core.Execution.LegExit.InputsMoved, answered, !answered), (result.Passed, result.Exit, result.GoesOn, result.NothingBegan));
        Assert.Equal("Could not inspect the repository: index.lock is there. It says nothing of the work.", result.Error);
        Assert.Empty(clock.Waits);
        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// A step refused before its launch, by its configuration or for its agent, keeps the answer it goes on with for the
    /// attempt that runs it again; one that goes on with none keeps nothing. Red where only what the machine did not answer does.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AStepRefusedBeforeItsLaunch_KeepsTheAnswerItGoesOnWith(bool answered, bool raised)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var loader = Substitute.For<DssHarness.Core.Repository.IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Repository.HarnessContext>(new HarnessException(HarnessExit.ConfigInvalid, "config.json does not read")));
        FlowAnswerGiven[] answers = answered ? [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)] : [];
        var run = Run(kit, agent: raised ? "reader" : "nobody", answers: answers);

        if (raised && !answered)
        {
            Assert.Equal(HarnessExit.ConfigInvalid, (await Assert.ThrowsAsync<HarnessException>(() => Runner(kit, agents, loader: loader).RunAsync(run, Token))).ExitCode);
        }
        else
        {
            var refused = await (raised ? Runner(kit, agents, loader: loader) : Runner(kit, agents)).RunAsync(run, Token);

            Assert.Equal((false, raised ? HarnessExit.ConfigInvalid : HarnessExit.Refused, answered), (refused.Passed, refused.Exit, refused.KeepsItsAnswer));
        }

        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// Whatever is raised before a launch of an attempt that goes on with an answer, the answer is kept, each said as it is without one:
    /// a path that cannot be told, a file's failure, a defect of this tool's with its record, a wait of the runtime's own that ran out. A stop
    /// someone gave is no failure, and passes as it came. Red
    /// where only this tool's own refusals keep it, and the conversation is paid for again after a disk's failure.
    /// </summary>
    /// <param name="how">What is raised.</param>
    /// <param name="exit">What the step ends with; null where it is raised on.</param>
    [Theory]
    [InlineData("untold", HarnessExit.Refused)]
    [InlineData("file", HarnessExit.FileFailed)]
    [InlineData("defect", HarnessExit.InternalError)]
    [InlineData("timeout", HarnessExit.FileFailed)]
    [InlineData("stop", null)]
    public async Task WhateverIsRaisedBeforeALaunch_KeepsTheAnswerTheAttemptGoesOnWith(string how, int? exit)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        Exception raised = how switch
        {
            "untold" => new DssHarness.Core.FileSystem.UntoldPathException("a/b", "a", "could not be read"),
            "file" => new IOException("the disk did not answer"),
            "defect" => new InvalidOperationException("a fault of the tool's"),
            "timeout" => new OperationCanceledException("a wait ran out"),
            _ => new OperationCanceledException(new CancellationToken(canceled: true)),
        };
        var loader = Substitute.For<DssHarness.Core.Repository.IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<DssHarness.Core.Repository.HarnessContext>(raised));
        var run = Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)]);

        if (exit is null)
        {
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner(kit, agents, loader: loader).RunAsync(run, Token));
        }
        else
        {
            var ended = await Runner(kit, agents, loader: loader).RunAsync(run, Token);

            Assert.Equal((false, exit, true), (ended.Passed, ended.Exit, ended.KeepsItsAnswer));
        }

        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// The paid answer of a launch stands where the agent's record cannot be read once it was given, and what comes of it is
    /// said: the next answer in the attempt brings the tree again. Red where the record's refusal takes the answer's place.
    /// </summary>
    [Fact]
    public async Task ARecordThatDoesNotReadOnceTheAgentWasTold_LosesNoAnswer()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Instance = "other" }, Token)).Passed);
        var record = kit.Layout.AgentRecordFile("reader");
        var stood = File.ReadAllText(record);
        agents.Answer = _ =>
        {
            File.WriteAllText(record, "{");
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]), Token);

        Assert.True(result.Passed, result.Error);
        Assert.NotNull(result.Attempt);
        File.WriteAllText(record, stood);
        Assert.Contains("that the tree of its agent 'reader' stands for this attempt could not be written", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A tree git did not bring back whole for a step that goes on with its answer is brought again by its next try, and the
    /// agent is told that what it wrote there is gone - also where the bringing was done and something after it was not
    /// answered - and told once: another answer in the attempt tells it nothing more. Red where the record names the attempt
    /// before the tree stands, or where what is to be told is one try's own.
    /// </summary>
    [Theory]
    [InlineData("the bringing")]
    [InlineData("what came after")]
    public async Task ATreeNotBroughtBackWhole_IsBroughtByTheNextTry_AndItsAgentIsToldOnce(string silent)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var tree = kit.Worktree("reader");

        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token)).Passed);
        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Instance = "other" }, Token)).Passed);
        OrchestrationKit.Write(tree, "theirs.txt", "scratch\n");

        var asked = agents.Asked.Count;
        var going = Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]);
        var locked = Path.Combine(tree, ".git", "index.lock");
        FlowStepResult first;

        if (silent == "the bringing")
        {
            File.WriteAllText(locked, string.Empty);
            first = await Runner(kit, agents).RunAsync(going, Token);
            Assert.Null(kit.Record("reader").ReadiedFor);
            File.Delete(locked);
        }
        else
        {
            var git = Substitute.For<DssHarness.Core.Git.IGitClient>();
            git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException<IReadOnlyList<DssHarness.Core.Git.GitWorkingFile>>(DssHarness.Core.Git.GitFailure.Of("git could not list the worktree's files")));
            agents.Begins = false;
            agents.Answer = _ => throw DssHarness.Core.Git.GitFailure.Of("git could not list the worktree's files");
            first = await Runner(kit, agents, git: git).RunAsync(going, Token);
            asked = agents.Asked.Count;
            agents.Begins = true;
            agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        }

        Assert.Equal((false, true), (first.Passed, first.GoesOn));

        Assert.True((await Runner(kit, agents).RunAsync(going, Token)).Passed);
        Assert.False(File.Exists(Path.Combine(tree, "theirs.txt")));
        Assert.Contains("whatever you wrote there is gone", agents.Asked[asked].Prompt, StringComparison.Ordinal);
        Assert.Equal(new AgentReadiedFor("think", 1), kit.Record("reader").ReadiedFor);

        Assert.True((await Runner(kit, agents).RunAsync(going, Token)).Passed);
        Assert.DoesNotContain("whatever you wrote there is gone", agents.Asked[^1].Prompt, StringComparison.Ordinal);
    }

    /// <summary>
    /// A paid answer whose check asks git something it does not answer ends the step unmeasured and never says that nothing
    /// began: its launch did, and only the runner, which counts launches, says so. Red where the check's failure is read as
    /// the step's, and its work begun and paid again.
    /// </summary>
    [Fact]
    public async Task APaidAnswerWhoseCheckGitDoesNotAnswer_NeverSaysNothingBegan()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => throw Unanswered.Ending(DssHarness.Core.Git.GitFailure.Of("Could not inspect the repository: index.lock is there."))!;
        var clock = new JumpingClock();
        FlowStepResult result;

        try
        {
            result = await Runner(kit, agents, clock: clock).RunAsync(Run(kit, agent: "reader"), Token);
        }
        catch (HarnessException raised)
        {
            result = FlowStepResult.Raised(raised);
        }

        Assert.Equal((false, DssHarness.Core.Execution.LegExit.InputsMoved, false), (result.Passed, result.Exit, result.NothingBegan));
        Assert.Single(agents.Asked);
        Assert.Empty(clock.Waits);
    }

    /// <summary>
    /// Where the configuration balances a provider's keys, the step's order runs each model's keys by least spent in
    /// the last seven days - the repository's key-spend record read where the step starts - a tie in the list's order.
    /// </summary>
    [Fact]
    public async Task WhereTheConfigurationBalancesTheKeys_TheOrderRunsThemByLeastSpent()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "b.env"), "ANTHROPIC_SPARE=sk-test-two\n");
        kit.Harness.FilePermissions.ProtectSecret(Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "b.env"));
        File.WriteAllText(
            Path.Combine(kit.Main, ".harness-config", "config.json"),
            File.ReadAllText(Path.Combine(kit.Main, ".harness-config", "config.json"))
                .Replace("\"apiKeyNames\": [\"ANTHROPIC_KEY\"]", "\"apiKeyNames\": [\"ANTHROPIC_KEY\", \"ANTHROPIC_SPARE\"]")
                .Replace("\"contextTokens\": 200000, \"maxOutputTokens\": 32000", "\"contextTokens\": 200000, \"maxOutputTokens\": 32000, \"priceInputMiss\": 5, \"priceInputHit\": 1, \"priceOutput\": 25")
                .Replace("\"client\": \"claude-api\",", "\"client\": \"claude-api\", \"currency\": \"USD\", \"readOn\": \"2026-10-12\",")
                .Replace("\"defaults\": { \"agentTier\": \"best\" }", "\"balanceKeyUsage\": true, \"defaults\": { \"agentTier\": \"best\" }"));
        var spentAt = DateTimeOffset.UtcNow;
        var spentFile = DssHarness.Core.Agents.AgentKeySpend.FileOf(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main), spentAt);
        Directory.CreateDirectory(Path.GetDirectoryName(spentFile)!);
        File.WriteAllText(
            spentFile,
            $$"""{"time":"{{spentAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}}","provider":"anthropic","key":"ANTHROPIC_KEY","model":"claude-opus-5-5","cost":3.5}""" + "\n");

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        Assert.True(result.Passed, result.Error);

        // The list's order is ANTHROPIC_KEY first; the week's spend turns it around, so the order proves the record
        // was read, not merely the list.
        Assert.Equal(
            ["ANTHROPIC_SPARE", "ANTHROPIC_KEY"],
            agents.Asked.Single().Order!.Select(entry => entry.Key));
    }

    /// <summary>
    /// Where the step's order holds the client that starts a program, the program is found ready where the step starts
    /// - a program the slot names read for what it is - and the request carries it and the version it answered, for the
    /// client to start what was found; one not ready refuses the step with the finder's own words.
    /// </summary>
    [Fact]
    public async Task TheProgramAClientThatStartsOneStarts_IsFoundReadyWhereTheStepStarts()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var (updates, named) = await ClaudeCodeReadyAsync(kit);

        var result = await Runner(kit, agents, updates).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")), Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Equal(named, asked.Program);
        Assert.NotNull(asked.ProgramVersion);

        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "a.env"), $"ANTHROPIC_KEY=sk-test-one\nCLAUDE_EXECUTABLE={kit.Main}\\not-there.exe\n");
        kit.Harness.FilePermissions.ProtectSecret(Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "a.env"));

        var refused = await Runner(kit, agents, updates).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { Attempt = 2 }, Token);

        Assert.False(refused.Passed);
        Assert.Equal(HarnessExit.ToolMissing, refused.Exit);
        Assert.Contains("not-there", refused.Error, StringComparison.Ordinal);
    }

    /// <summary>A stopped step's handoff turn is answered of its own record: the agent's answer where it gave one, and null where it did not.</summary>
    [Fact]
    public async Task AStoppedStepsHandoffTurn_IsAnsweredOfItsOwnRecord()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var directory = kit.Layout.AgentStepDirectory("reader", "think");

        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, AgentRunner.ResultFileName),
            """{"status":"HandedOff","handoff":{"answer":"what was left"}}""");

        var answered = await runner.HandoffAsync(Run(kit, agent: "reader", handoff: "cut off"), Token);

        Assert.Equal("what was left", answered);

        File.Delete(Path.Combine(directory, AgentRunner.ResultFileName));

        Assert.Null(await runner.HandoffAsync(Run(kit, agent: "reader", handoff: "cut off"), Token));
    }

    /// <summary>The dispatcher hands a stopped reason step's handoff turn to its runner; every other type's answers none, for the engine to write the handoff itself.</summary>
    [Fact]
    public async Task TheDispatcherHandsAStoppedReasonStepsHandoffTurnToItsRunner()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var directory = kit.Layout.AgentStepDirectory("reader", "think");

        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, AgentRunner.ResultFileName),
            """{"status":"HandedOff","handoff":{"answer":"what was left"}}""");

        var dispatched = await new FlowStepRunners([runner], kit.Harness.GraphSyncs).HandoffAsync(Run(kit, agent: "reader", handoff: "cut off"), Token);

        Assert.Equal("what was left", dispatched);

        // What it ran and does not name, the engine adds, said as its own, and keeps to be read.
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new ToolCallStarted("c1", AgentMeasureSupport.ToolName, AgentToolRunner.Harness));
        await stream.EmitAsync(new ToolCallFinished("c1", Ok: true, TimeSpan.FromSeconds(1), "{\"cell\": \"one\"}", "{\"result\":\"passed\"}"));
        stream.Dispose();

        Assert.Equal(
            $"what was left\n\nAdded by the engine:\nWhat it ran, and what each call came to - read_result gives an answer whole by the call's number, or its id:{Environment.NewLine}- c1: measure {{\"cell\":\"one\"}} - passed",
            await new FlowStepRunners([runner], kit.Harness.GraphSyncs).HandoffAsync(Run(kit, agent: "reader", handoff: "cut off"), Token));
        Assert.Equal("{\"result\":\"passed\"}", (await KeptResults.Of(kit.Harness.FileSystem, directory).ReadAsync("c1", 1, Token))!.Text);
    }

    /// <summary>
    /// An attempt after one that failed and left no handoff is given the engine's account of it, and what a person answered it,
    /// though that answer went on with the attempt that failed. Red where either is told to nobody: the next attempt then does
    /// again what was done, and asks again what was decided.
    /// </summary>
    [Fact]
    public async Task AnAttemptAfterAFailedOne_IsToldWhatItDid_AndWhatAPersonAnsweredIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        using (var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.AgentStepDirectory("reader", "think"), new Masking()))
        {
            await stream.EmitAsync(new RunStarted(1));
            await stream.EmitAsync(new ToolCallStarted("m1", AgentMeasureSupport.ToolName, AgentToolRunner.Harness));
            await stream.EmitAsync(new ToolCallFinished("m1", Ok: true, TimeSpan.Zero, """{"cell":"one"}""", """{"result":"passed"}""", Ran: true));
            await stream.EmitAsync(new RunFinished(AgentRunStatus.Failed));
        }

        var held = SpeltRun.HeldAmong(OrchestrationKit.Spelt);
        var asked = new FlowQuestion("q1", "ask", "think", "Keep the old format?", ["answer"]);
        asked.Give(new FlowAnswerEntry("answer", "keep it", "person", Where: null));
        asked.State = "answered";
        held.Decides([asked]);

        await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", attempt: 2) with { Held = held }, Token);

        var prompt = agents.Asked[^1].Prompt;
        Assert.StartsWith("<handoff>\nWritten by the engine: the attempt before this one failed.\n", prompt, StringComparison.Ordinal);
        Assert.Contains("""- m1: measure {"cell":"one"} - passed""", prompt, StringComparison.Ordinal);
        Assert.Contains($"{FlowDecided.Heading}\n- 'think' asked: Keep the old format? - answered answer: keep it\n</handoff>", prompt, StringComparison.Ordinal);
    }

    /// <summary>
    /// The engine's account of a stored stream holds what the stream shows and no more: the files the attempts
    /// since the work was last told whole wrote - an attempt that failed before the newest among them - every call they ran and
    /// how each ended, and the last messages word for word - beside the steps before it that left notes, named by step and not by path. Where the step
    /// streamed nothing there is no account, and the handoff stands on its first line alone.
    /// </summary>
    [Fact]
    public async Task TheEnginesAccountOfAStoredStream_HoldsWhatItShows()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = (IFlowHandoffRunner)Runner(kit, agents);

        // Each instance named by its key, as a run this build begins names it: the account says each step by its spelling.
        var ids = new FlowInstanceTree(keyed: true);
        var plan = ids.Named("rounds#2.items[1].plan");
        var directory = kit.Layout.AgentStepDirectory("reader", ids.Named("think"));
        OrchestrationKit.Write(kit.Main, Path.Combine(kit.Layout.AgentStepDirectory("reader", plan), "notes.md"), "Planned three items.");

        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new ToolCallStarted("c1", AgentTools.CreateFile, AgentToolRunner.Harness));
        await stream.EmitAsync(new ToolCallFinished("c1", Ok: true, TimeSpan.FromSeconds(1), "{\"path\": \"src/one.cs\", \"content\": \"one\"}", "written"));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Failed));
        await stream.EmitAsync(new RunStarted(2));
        await stream.EmitAsync(new ToolCallStarted("c2", AgentTools.CreateFile, AgentToolRunner.Harness));
        await stream.EmitAsync(new ToolCallFinished("c2", Ok: true, TimeSpan.FromSeconds(1), "{\"path\": \"src/two.cs\", \"content\": \"two\"}", "written"));
        await stream.EmitAsync(new ToolCallStarted("c3", AgentMeasureSupport.ToolName, AgentToolRunner.Harness));
        await stream.EmitAsync(new ToolCallFinished("c3", Ok: false, TimeSpan.FromSeconds(2), "{\"leg\": \"windows\", \"filter\": \"Shape\"}", "2 tests failed", Ran: true));
        await stream.EmitAsync(new AssistantMessage("I wrote the file.", [new AgentToolCall("c2", AgentTools.CreateFile), new AgentToolCall("c3", AgentMeasureSupport.ToolName)]));
        await stream.EmitAsync(new AssistantMessage("The tests failed.", []));
        stream.Dispose();

        var account = runner.Account(Run(kit, agent: "reader", workedFrom: [new FlowWorkedFrom(plan, "reader")], handoff: "cut off", attempt: 2, goesOnWith: [new FlowWorkedFrom(plan, "reader")]).ByKey(ids));

        Assert.NotNull(account);
        Assert.Contains("The files the last 2 attempts wrote:", account, StringComparison.Ordinal);
        Assert.Contains("- src/one.cs (create_file)", account, StringComparison.Ordinal);
        Assert.Contains("- src/two.cs (create_file)", account, StringComparison.Ordinal);
        Assert.Contains($"What it ran since the last write, and what each call came to - read_result gives an answer whole by the call's number, or its id:{Environment.NewLine}- c3: measure {{\"leg\":\"windows\",\"filter\":\"Shape\"}} - failed{Environment.NewLine}", account, StringComparison.Ordinal);
        Assert.Contains("The agent's last messages, word for word:", account, StringComparison.Ordinal);
        Assert.Contains("I wrote the file.", account, StringComparison.Ordinal);
        Assert.Contains("The tests failed.", account, StringComparison.Ordinal);
        Assert.EndsWith("The steps before it that left notes: 'rounds#2.items[1].plan'.", account, StringComparison.Ordinal);

        // What it names is there to read, by the next attempt's own read_result: the answer whole, which the stream alone held, and the conversation.
        var results = KeptResults.Of(kit.Harness.FileSystem, directory);
        Assert.Equal("2 tests failed", (await results.ReadAsync("c3", 1, Token))!.Text);
        var conversations = KeptResults.IdsIn(account).ToList();
        Assert.Equal(2, conversations.Count);
        Assert.Contains("The conversation of attempt 1", (await results.ReadAsync(conversations[0], 1, Token))!.Text, StringComparison.Ordinal);
        Assert.Contains("The tests failed.", (await results.ReadAsync(conversations[1], 1, Token))!.Text, StringComparison.Ordinal);

        File.Delete(Path.Combine(directory, "stream.jsonl"));

        Assert.Null(runner.Account(Run(kit, agent: "reader", attempt: 2).ByKey(ids)));
    }

    /// <summary>
    /// What a crash cut off is read back from the attempt's stored stream: the events of the attempt the step's record says
    /// it was on - every run of it, to the end the crash left, a last line torn in two passed over - replayed through the
    /// engine's own count, each turn priced as it was reported and handed back with its spend, with what served it and when
    /// its last event was written. Another attempt's events are never its; a stream with no run of the attempt has nothing
    /// to add; one a whole line of which does not read says so, for what it spent past its record is then not known.
    /// </summary>
    [Fact]
    public async Task ACutOffAttempt_IsReadBackFromItsStream_ItsTurnsPricedAsReported()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        Priced(kit);
        await kit.CreateReadingAgentAsync("reader");
        var runner = (IFlowHandoffRunner)Runner(kit, agents);
        var directory = kit.Layout.AgentStepDirectory("reader", "think");
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", Effort: "high"));
        await stream.EmitAsync(new UsageReported(new AgentUsage(9000, 900, 0, 0, 0, 0), new AgentUsage(9000, 900, 0, 0, 0, 0)));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Failed));
        await stream.EmitAsync(new RunStarted(2));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", Effort: "high"));
        await stream.EmitAsync(new TurnFinished(1, "claude-opus-5-5", new AgentUsage(1000, 100, 0, 0, 0, 0), "tool_use"));
        await stream.EmitAsync(new UsageReported(new AgentUsage(1000, 100, 0, 0, 0, 0), new AgentUsage(1000, 100, 0, 0, 0, 0)));
        await stream.EmitAsync(new TurnFinished(2, "claude-opus-5-5", new AgentUsage(2000, 200, 0, 0, 0, 0), "end_turn"));
        await stream.EmitAsync(new UsageReported(new AgentUsage(2000, 200, 0, 0, 0, 0), new AgentUsage(3000, 300, 0, 0, 0, 0)));
        stream.Dispose();

        var file = Path.Combine(directory, StoredStream.FileName);
        var whole = File.ReadAllText(file);
        var endedAt = kit.Harness.OrchestrationStore.ReadStepStream(directory)[^1].At;
        var launchedAt = kit.Harness.OrchestrationStore.ReadStepStream(directory).OfType<SessionStarted>().Last().At;
        File.AppendAllText(file, "{\"kind\":\"usageRep");

        var cut = await runner.AttemptOf(Run(kit, agent: "reader", attempt: 2), Token);

        Assert.NotNull(cut);
        Assert.Null(cut.Unread);
        Assert.Equal(
            [(1100L, (double?)0.015, "claude-opus-5-5", null), (2200L, 0.03, "claude-opus-5-5", null), (0L, 0.0, "claude-opus-5-5", "the engine's process ended before all that its agent used was said")],
            cut.Turns.Select(turn => (turn.Usage.AllTokens, turn.Usd is { } usd ? Math.Round(usd, 9) : (double?)null, turn.Serving, turn.Uncounted)));
        Assert.Equal(("anthropic", "claude-opus-5-5", "high", 2), (cut.Account.Provider, cut.Account.Model, cut.Account.Effort, cut.Account.Turns));
        Assert.Equal(endedAt, cut.EndedAt);

        // Its own launch began when its session opened, never when the attempt's before it did.
        Assert.Equal(launchedAt, cut.LaunchBeganAt);

        // An attempt a newer one followed has nothing past its record to add (AgentAttempt.Of): its record was written
        // whole before the newer began. And attempt 3 never started: the stream has nothing of it either, never the
        // newest attempt's events read as its.
        Assert.Null(await runner.AttemptOf(Run(kit, agent: "reader", attempt: 1), Token));
        Assert.Null(await runner.AttemptOf(Run(kit, agent: "reader", attempt: 3), Token));

        // A line in the middle that does not read: what the attempt spent past its record is not known, and the account says so.
        var first = whole.IndexOf('\n', StringComparison.Ordinal) + 1;
        File.WriteAllText(file, whole[..first] + "{not json\n" + whole[first..]);

        var unread = await runner.AttemptOf(Run(kit, agent: "reader", attempt: 2), Token);

        Assert.NotNull(unread);
        Assert.StartsWith("its stream does not read whole, so what it spent past its record is not known: ", unread.Unread, StringComparison.Ordinal);
        Assert.Empty(unread.Turns);
        Assert.Null(unread.LaunchBeganAt);
    }

    /// <summary>
    /// A cut-off attempt whose session opened on a model its provider served no answer of, its run's end saying it never
    /// started, launched nothing: its stream names no moment a launch of it began, so the handoff it was given stands. Red
    /// where a session opened is read as a launch that began (ReasonStepRunner's AttemptOf).
    /// </summary>
    [Fact]
    public async Task ACutOffAttemptWhoseRunNeverStarted_NamesNoLaunchThatBegan()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        Priced(kit);
        await kit.CreateReadingAgentAsync("reader");
        var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.AgentStepDirectory("reader", "think"), new Masking());

        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic"));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.NotStarted));
        stream.Dispose();

        var cut = await ((IFlowHandoffRunner)Runner(kit, agents)).AttemptOf(Run(kit, agent: "reader"), Token);

        Assert.NotNull(cut);
        Assert.Equal((null, (DateTimeOffset?)null), (cut.Unread, cut.LaunchBeganAt));
    }

    /// <summary>
    /// A continuation record says how each step before ended, as its own record states it, lists the paths this
    /// agent's folds wrote into the main tree, and holds the red legs of its newest red build or test: each by its
    /// ledger line, its digest, the raw lines its entry carries beside it - the phase's last lines where nothing was
    /// digested - and a copy of the log its entry names, whose lines the digest's ranges number, and why no item of a digest is
    /// given where the step's ledger is gone. Red where the ledger's going is unsaid (LegStepRunner.DigestsOf).
    /// </summary>
    [Fact]
    public async Task AContinuationRecord_SaysHowEachStepEnded_AndHoldsTheChangedPathsAndTheRedLegs()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var store = kit.Harness.OrchestrationStore;
        var log = temp.Combine("unit.test.log");
        File.WriteAllText(log, "header\nerror CS0103: no x\n");
        var secret = temp.Combine("secret.txt");
        File.WriteAllText(secret, "not the agent's to read");

        var plan = kit.Layout.AgentStepDirectory("reader", "plan");
        OrchestrationKit.Write(kit.Main, Path.Combine(plan, "notes.md"), "Planned three items.");
        store.WriteStepRecord(
            Path.Combine(plan, DssHarness.Core.Orchestration.OrchestratorLayout.StepRecordFileName),
            new FlowStepRecord("plan", "plan", false, "Stopped", 1, 1, [], [], Type: "reason", Agent: "reader"));

        _ = store.UpdateFolds(kit.Layout, _ => new FlowFoldChange(
            Folds:
            [
                new FlowFoldEntry("f1", "plan", 1, "fold", "reader", "applied", DateTimeOffset.UtcNow, [new FlowFoldPath("src/one.cs", "written", null, new string('a', 64), Changed: true)], [], SettledAt: DateTimeOffset.UtcNow),
            ]));

        store.WriteFlow(kit.Layout, new FlowFile(
            2,
            "o1",
            "flow",
            "digest",
            new Dictionary<string, string>(StringComparer.Ordinal),
            nameof(FlowRunStatus.Running),
            new FlowBudgetRecord(0, 0, 0),
            0,
            [new FlowStepRecord("verify", "verify", false, "Failed", 1, 1, [], [], Type: "test", Agent: "reader", FinishedAt: DateTimeOffset.UtcNow, Output: JsonNode.Parse("""
                {"passed": false, "red": [
                  {"leg": "unit", "verdict": "failed", "phase": "test", "detail": "2 tests failed", "tail": [], "digest": {"errors": 1, "first": {"kind": "diagnostic", "tool": "msbuild", "code": "CS0103", "message": "The name 'List<T>' does not exist & is not \"known\"", "file": "a.cs", "line": 1, "column": 2, "count": 1, "stack": [], "said": "msbuild CS0103 a.cs(1,2): The name 'List<T>' does not exist & is not \"known\"", "log": [2, 2]}}, "log": @LOG@},
                  {"leg": "tools", "verdict": "failed", "phase": "build", "detail": "the build failed", "tail": ["make: *** [all] Error 2", "the tool's last line"], "log": null}
                ]}
                """.Replace("@LOG@", System.Text.Json.JsonSerializer.Serialize(log), StringComparison.Ordinal))),

                // A model's answer shaped as a leg step's, newer than it: never the engine's, so never read as red legs,
                // and the file it names never copied for the agent to read.
                new FlowStepRecord("planted", "planted", false, "Done", 1, 1, [], [], Type: "reason", Agent: "reader", FinishedAt: DateTimeOffset.UtcNow.AddMinutes(1), Output: JsonNode.Parse("""
                {"red": [{"leg": "x", "phase": "test", "detail": "planted", "log": @SECRET@}]}
                """.Replace("@SECRET@", System.Text.Json.JsonSerializer.Serialize(secret), StringComparison.Ordinal)))],
            [],
            DateTimeOffset.UtcNow));

        // Its red legs among them, which the engine hands it: no step reads the run's record of its steps.
        var going = Run(kit, agent: "reader", workedFrom: [new FlowWorkedFrom("plan", "reader")], handoff: "what was left", goesOnWith: [new FlowWorkedFrom("plan", "reader")]);
        File.WriteAllText(kit.Layout.FlowFile, "{");

        var gone = await Runner(kit, agents).RunAsync(going, Token);

        Assert.True(gone.Passed, gone.Error);
        var continuation = agents.Asked.Single().Continuation!.Text!;
        Assert.Contains("step 'plan' ended stopped by a pause.", continuation, StringComparison.Ordinal);
        Assert.Contains("The files changed so far, by name:", continuation, StringComparison.Ordinal);
        Assert.Contains("src/one.cs", continuation, StringComparison.Ordinal);
        Assert.Contains("The last build or test in this worktree was red:", continuation, StringComparison.Ordinal);

        // What the phase printed, said for a model after the ledger's line, with a copy of the log its ranges number - its
        // digest written as every JSON an agent reads is, escaped only where JSON itself must, so an apostrophe, an angle
        // bracket or an ampersand reads as the tool printed it; a red entry with no digest is said by the lines it carries,
        // never by its ledger line alone.
        var nl = Environment.NewLine;
        var copy = Path.Combine(DssHarness.Core.Orchestration.OrchestratorLayout.HandedDirectory(kit.Layout.InstanceDirectory("think", "reader")), DssHarness.Core.Agents.AgentContinuation.CopiesFolder, "logs", "unit.test.log");
        Assert.Contains(
            $"- leg 'unit', phase 'test': 2 tests failed{nl}  {{\"errors\":1,\"first\":{{\"kind\":\"diagnostic\",\"tool\":\"msbuild\",\"code\":\"CS0103\",\"message\":\"The name 'List<T>' does not exist & is not \\\"known\\\"\",\"file\":\"a.cs\",\"line\":1,\"column\":2,\"count\":1,\"stack\":[],\"said\":\"msbuild CS0103 a.cs(1,2): The name 'List<T>' does not exist & is not \\\"known\\\"\",\"log\":[2,2]}}}}{nl}  No item of its digest can be given: its step's ledger is there no more{nl}  Its log, whose lines the digest's ranges number: '{copy}'{nl}",
            continuation,
            StringComparison.Ordinal);
        Assert.Equal("header\nerror CS0103: no x\n", File.ReadAllText(copy));
        Assert.Contains($"- leg 'tools', phase 'build': the build failed{nl}  Its lines:{nl}    make: *** [all] Error 2{nl}    the tool's last line{nl}", continuation, StringComparison.Ordinal);
        Assert.DoesNotContain("the ledger and its logs:", continuation, StringComparison.Ordinal);
        Assert.DoesNotContain("planted", continuation, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(copy)!, "x.test.log")));
    }

    /// <summary>
    /// A continuation record that says a red leg's digest root keeps the digest whole as the leg step's ledger holds it,
    /// where the conversation's read_result reads each item by an id the record says - beside the copy of the log, whose
    /// lines the item's range numbers - so the item the root names is one read away, every frame of it; by the entry's own id,
    /// as a prompt names it; and a record said again once the digest is not read gives none by it. Red where the
    /// record hands the root alone (ReasonStepRunner's RedLegsOf, LegStepRunner.DigestsOf, AgentContinuation's RedLegOf), names
    /// the entry by an id of the record's own, or leaves what the record before it kept (HandedPlaces.Entry).
    /// </summary>
    [Fact]
    public async Task AContinuationRecordsRedLeg_KeepsItsDigestWhole_ReadByAnItemsId()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var store = kit.Harness.OrchestrationStore;
        var log = Path.Combine(kit.Layout.InstanceDirectory("verify", "reader"), DssHarness.Core.Orchestration.OrchestratorLayout.StepLogsDirectoryName, "unit.test.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "header\nerror CS0103: no x\n");
        var digest = ResultDigest.Of(
            [
                new Diagnostic("msbuild", "error", "CS0103", "no x", "a.cs", 1, 2, Log: (2, 2)),
                new Diagnostic("msbuild", "error", "CS0246", "no y", "b.cs", 3, 4, Log: (2, 2)),
            ],
            [],
            []);
        var plan = kit.Layout.AgentStepDirectory("reader", "plan");
        OrchestrationKit.Write(kit.Main, Path.Combine(plan, "notes.md"), "Planned three items.");
        store.WriteStepRecord(
            Path.Combine(plan, DssHarness.Core.Orchestration.OrchestratorLayout.StepRecordFileName),
            new FlowStepRecord("plan", "plan", false, "Stopped", 1, 1, [], [], Type: "reason", Agent: "reader"));

        // The leg step's ledger, as its legs' run wrote it: the digest whole, of which its output's entry hands the root.
        var verify = kit.Layout.InstanceDirectory("verify", "reader");
        Directory.CreateDirectory(verify);
        File.WriteAllText(
            Path.Combine(verify, DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName),
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        store.WriteFlow(kit.Layout, new FlowFile(
            2,
            "o1",
            "flow",
            "digest",
            new Dictionary<string, string>(StringComparer.Ordinal),
            nameof(FlowRunStatus.Running),
            new FlowBudgetRecord(0, 0, 0),
            0,
            [new FlowStepRecord("verify", "verify", false, "Failed", 1, 1, [], [], Type: "test", Agent: "reader", FinishedAt: DateTimeOffset.UtcNow, Output: JsonNode.Parse("""
                {"passed": false, "red": [{"leg": "unit", "verdict": "failed", "phase": "test", "detail": "2 errors", "tail": [], "digest": {"errors": 2}, "log": @LOG@}]}
                """.Replace("@LOG@", System.Text.Json.JsonSerializer.Serialize(log), StringComparison.Ordinal)))],
            [],
            DateTimeOffset.UtcNow));

        var going = Run(kit, agent: "reader", workedFrom: [new FlowWorkedFrom("plan", "reader")], handoff: "what was left", goesOnWith: [new FlowWorkedFrom("plan", "reader")]);
        var gone = await Runner(kit, agents).RunAsync(going, Token);

        Assert.True(gone.Passed, gone.Error);
        var continuation = agents.Asked.Single().Continuation!.Text!;
        var conversation = kit.Layout.InstanceDirectory("think", "reader");
        var copy = Path.Combine(DssHarness.Core.Orchestration.OrchestratorLayout.HandedDirectory(conversation), AgentContinuation.CopiesFolder, "logs", "unit.test.log");
        var id = KeptResults.EntryId("verify", "unit");
        var nl = Environment.NewLine;

        Assert.Contains(
            $"- leg 'unit', phase 'test': 2 errors{nl}  {{\"errors\":2}}{nl}  Its log, whose lines the digest's ranges number: '{copy}'{nl}  Each item of its digest, whole, by the item's id: {AgentTools.ReadResult} with id '{id}' and the item",
            continuation,
            StringComparison.Ordinal);

        var (kept, whole) = KeptResults.Of(kit.Harness.FileSystem, conversation).DigestOf(id)!.Value;

        Assert.Equal(copy, kept);
        Assert.Equal(digest.Item("d2")!.ToJsonString(), whole.Item("d2")!.ToJsonString());

        // A step whose policy keeps it from the log is handed no copy of it: the digest is read by the same id, with no log.
        var denied = await Runner(kit, agents).RunAsync(going with { Step = going.Step with { Restrictions = ["Read(**/unit.test.log)"] } }, Token);

        Assert.True(denied.Passed, denied.Error);

        var record = agents.Asked[^1].Continuation!.Text!;

        Assert.DoesNotContain("Its log, whose lines the digest's ranges number", record, StringComparison.Ordinal);

        var own = KeptResults.IdsIn(record[record.IndexOf("- leg 'unit'", StringComparison.Ordinal)..]).First();

        Assert.Equal(id, own);
        Assert.Null(KeptResults.Of(kit.Harness.FileSystem, conversation).DigestOf(own)!.Value.Log);

        Assert.DoesNotContain("can be given", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        // Said again once the leg step's ledger is gone: the record says no item is given, the person is warned of it, and the
        // id gives none - not the one the record before it kept.
        File.Delete(Path.Combine(verify, DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName));
        var again = await Runner(kit, agents).RunAsync(going, Token);

        Assert.True(again.Passed, again.Error);
        Assert.Contains(
            $"- leg 'unit', phase 'test': 2 errors{nl}  {{\"errors\":2}}{nl}  No item of its digest can be given: its step's ledger is there no more{nl}  Its log, whose lines the digest's ranges number: '{copy}'{nl}",
            agents.Asked[^1].Continuation!.Text!,
            StringComparison.Ordinal);
        Assert.Contains(
            "reason: WARN - 'think', of the red leg 'unit' it goes on with: No item of its digest can be given: its step's ledger is there no more.",
            kit.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.Null(KeptResults.Of(kit.Harness.FileSystem, conversation).DigestOf(id));
        Assert.Equal("header\nerror CS0103: no x", (await KeptResults.Of(kit.Harness.FileSystem, conversation).ReadAsync(id, 1, Token))!.Text);

        // A prompt that hands the leg's entry names it by the one id the record does.
        Assert.Equal(id, Assert.Single(LegRedEntry.ReadsIn(JsonNode.Parse("""{"red": [{"leg": "unit", "detail": "2 errors", "digest": null, "log": "unit.test.log"}]}"""), "verify", "reader")).Id);
    }

    /// <summary>
    /// The digest of a red entry a step's prompt was filled with is kept whole, as the leg step's ledger holds it, under the
    /// id the prompt gives its items by - with the log the entry names, read a page at a time by the same id - before the
    /// step's agent is launched; a leg asked of again keeps what its ledger holds by then. Red where the runner keeps none of
    /// them (ReasonStepRunner's KeepRedReads), or keeps what was handed before (KeptResults.HandEntry).
    /// </summary>
    [Fact]
    public async Task ThePromptsRedEntries_AreKeptWhole_UnderTheirIds_BeforeTheAgentIsLaunched()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var log = temp.Combine("unit.test.log");
        File.WriteAllText(log, "header\nerror CS0103: no x\n");
        var conversation = kit.Layout.InstanceDirectory("think", "reader");
        var red = new RedRead(KeptResults.EntryId("verify", "unit"), "verify", "reader", "unit", log);
        var kept = new List<(string? Log, string Item, string Page)>();
        agents.Works = async _ =>
        {
            var results = KeptResults.Of(kit.Harness.FileSystem, conversation);
            var (from, digest) = results.DigestOf(red.Id)!.Value;
            kept.Add((from, digest.Item("d1")!.ToJsonString(), (await results.ReadAsync(red.Id, 1, Token))!.Text));
        };

        static ResultDigest Said(string code) => ResultDigest.Of([new Diagnostic("msbuild", "error", code, "no x", "a.cs", 1, 2, Log: (2, 2))], [], []);

        foreach (var code in new[] { "CS0103", "CS0246" })
        {
            OrchestrationKit.Write(
                kit.Main,
                Path.Combine(kit.Layout.InstanceDirectory("verify", "reader"), DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName),
                DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = Said(code) }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");

            var ended = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { RedReads = [red] }, Token);

            Assert.True(ended.Passed, ended.Error);
        }

        Assert.Equal(
            [
                (log, Said("CS0103").Item("d1")!.ToJsonString(), "header\nerror CS0103: no x"),
                (log, Said("CS0246").Item("d1")!.ToJsonString(), "header\nerror CS0103: no x"),
            ],
            kept);
    }

    /// <summary>
    /// A red entry of a step's prompt whose digest is not read where its step kept it - a ledger torn, or a digest kept
    /// beside the entry's id torn, or gone - is said so once, after the prompt's words and as the step's warning: its id, why, and
    /// that its log is still read by it; and the digest an earlier hand kept under the id is given no more. So is one of a
    /// ledger that reads and holds another leg alone; and a check of CI's that is of a leg is never told of a ledger its step
    /// never keeps. Red where the reason is dropped (LegStepRunner.DigestsOf, LedgerDigests.Of, RedHands.Keep), where the earlier
    /// digest stays (KeptResults.HandEntry), or where a check's leg is looked for in a ledger (LegRedEntry.ReadsIn).
    /// </summary>
    [Theory]
    [InlineData("ledger", true)]
    [InlineData("beside", true)]
    [InlineData("gone", false)]
    [InlineData("check", false)]
    [InlineData("another", true)]
    public async Task ThePromptsRedEntries_WhoseDigestDoesNotRead_AreSaidSo_OnceAfterThePrompt(string torn, bool logged)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var log = temp.Combine("unit.test.log");
        File.WriteAllText(log, "header\nerror CS0103: no x\n");
        var conversation = kit.Layout.InstanceDirectory("think", "reader");
        var red = torn == "check"
            ? Assert.Single(LegRedEntry.ReadsIn(
                new JsonObject { ["red"] = new JsonArray(new JsonObject { ["name"] = "unit", ["url"] = "https://checks/unit", ["leg"] = "unit", ["digest"] = new JsonObject(), ["log"] = null, ["read"] = KeptResults.EntryId("verify", "unit\nhttps://checks/unit") }) },
                "verify",
                "reader"))
            : new RedRead(KeptResults.EntryId("verify", "unit"), "verify", "reader", torn is "ledger" or "another" ? "unit" : null, logged ? log : null);
        var digest = ResultDigest.Of([new Diagnostic("msbuild", "error", "CS0103", "no x", "a.cs", 1, 2, Log: (2, 2))], [], []);
        KeptResults.HandEntry(kit.Harness.FileSystem, conversation, red.Id, logged ? log : null, digest);
        var verify = kit.Layout.InstanceDirectory("verify", "reader");

        if (torn == "ledger")
        {
            OrchestrationKit.Write(kit.Main, Path.Combine(verify, DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName), "{\"legs\": 7}");
        }
        else if (torn == "another")
        {
            OrchestrationKit.Write(
                kit.Main,
                Path.Combine(verify, DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName),
                DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "other", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        }
        else if (torn == "beside")
        {
            OrchestrationKit.Write(kit.Main, DigestKept.FileOf(LegRedEntry.KeptBeside(verify, red.Id)), "{\"diagnostics\": 7}");
        }

        var ended = await Runner(kit, agents).RunAsync(Run(kit, prompt: "Mend it.", agent: "reader") with { RedReads = [red] }, Token);

        Assert.True(ended.Passed, ended.Error);

        var prompt = agents.Asked.Single().Prompt;
        var why = torn switch
        {
            "ledger" => "its step's ledger does not read: ",
            "beside" => "what its step kept of it does not read: 'diagnostics' is no list",
            "another" => "its step's ledger holds no digest of it",
            _ => "what its step kept of it is there no more",
        };
        var said = prompt[(prompt.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];

        Assert.StartsWith($"Mend it.\n\nNo item of the digest '{red.Id}' names can be given: {why}", prompt, StringComparison.Ordinal);
        Assert.EndsWith(logged ? "; its log is read by that id." : "is there no more.", prompt, StringComparison.Ordinal);
        Assert.Contains($"reason: WARN - 'think': {said}", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        var results = KeptResults.Of(kit.Harness.FileSystem, conversation);

        Assert.Null(results.DigestOf(red.Id));
        Assert.Equal(logged ? "header\nerror CS0103: no x" : null, (await results.ReadAsync(red.Id, 1, Token))?.Text);
    }

    /// <summary>
    /// An attempt an answer goes on with in its own conversation is handed nothing again: the digest its prompt handed it is
    /// read by the entry's id as before, though the ledger it was read from is gone since, its message is the answer alone,
    /// and no warning is said - nor by the record of its own work, sent where a launch of it begins a conversation of its own,
    /// which says the items are read by that id still. Red where every attempt is handed the entries of a prompt it is not
    /// sent (ReasonStepRunner's WorkAsync), or its own record takes away what nothing read now replaces (RedHands.Legs).
    /// </summary>
    [Fact]
    public async Task AnAnsweredAttempt_KeepsTheDigestItsPromptHandedIt_ThoughTheLedgerIsGoneSince()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var digest = ResultDigest.Of([new Diagnostic("msbuild", "error", "CS0103", "no x", "a.cs", 1, 2)], [], []);
        var ledger = Path.Combine(kit.Layout.InstanceDirectory("verify", "reader"), DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName);
        OrchestrationKit.Write(
            kit.Main,
            ledger,
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        var red = new RedRead(KeptResults.EntryId("verify", "unit"), "verify", "reader", "unit", Log: null);

        Assert.True((await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { RedReads = [red] }, Token)).Passed);
        File.Delete(ledger);
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, new FlowFile(
            2,
            "o1",
            "flow",
            "digest",
            new Dictionary<string, string>(StringComparer.Ordinal),
            nameof(FlowRunStatus.Running),
            new FlowBudgetRecord(0, 0, 0),
            0,
            [new FlowStepRecord("verify", "verify", false, "Failed", 1, 1, [], [], Type: "test", Agent: "reader", FinishedAt: DateTimeOffset.UtcNow, Output: JsonNode.Parse("""{"passed": false, "red": [{"leg": "unit", "phase": "test", "detail": "1 error", "tail": [], "digest": {"errors": 1}, "log": null}]}"""))],
            [],
            DateTimeOffset.UtcNow));

        var gone = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]) with { RedReads = [red] }, Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Equal("The person answered:\ngo on", agents.Asked[^1].Prompt);

        var nl = Environment.NewLine;

        Assert.Contains(
            $"- leg 'unit', phase 'test': 1 error{nl}  {{\"errors\":1}}{nl}  Each item of its digest, whole, by the item's id: {AgentTools.ReadResult} with id '{red.Id}' and the item",
            agents.Asked[^1].Continuation!.Text!,
            StringComparison.Ordinal);
        Assert.Equal(
            digest.Item("d1")!.ToJsonString(),
            KeptResults.Of(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "reader")).DigestOf(red.Id)!.Value.Digest.Item("d1")!.ToJsonString());
        Assert.DoesNotContain("can be given", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The record of an attempt's own work, made again once the leg step's ledger is gone, keeps what the conversation was
    /// handed: a digest held, not read, replaces nothing kept under the entry's id where no log is at hand, so the log an earlier
    /// record copied is read by that id still; and to a step its policy keeps from the log, the root it was handed stands - of an
    /// entry that handed the log's lines alone too - and the last lines the ledger gives no more are said not given, with the
    /// ledger's reason, in the record and as the step's warning, but of an entry that holds them itself. Red where a held digest takes the log away from the id
    /// (AgentContinuation's RedLegOf, AgentRedLeg.Held), the root of an entry that handed none is dropped (RedHands.Legs), or the
    /// lost lines are said by nothing (AgentRedLeg.Unlined).
    /// </summary>
    [Theory]
    [InlineData("copied")]
    [InlineData("root")]
    [InlineData("lines")]
    [InlineData("lined")]
    public async Task AnAttemptsOwnRecord_MadeAgainOnceTheLedgerIsGone_KeepsWhatItWasHanded_AndSaysTheLinesItLost(string entry)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var verify = kit.Layout.InstanceDirectory("verify", "reader");
        var ledger = Path.Combine(verify, OrchestratorLayout.StepLedgerFileName);
        var log = Path.Combine(verify, OrchestratorLayout.StepLogsDirectoryName, "unit.test.log");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        OrchestrationKit.Write(kit.Main, log, "unit begins\na.c:3: error: no x\nunit ends\n");
        OrchestrationKit.Write(
            kit.Main,
            ledger,
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest, LogTail = ["unit ends"] }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        var (id, nl) = (KeptResults.EntryId("verify", "unit"), Environment.NewLine);
        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!.ToJsonString(AgentEnvelope.Written);
        var made = entry == "lines"
            ? new JsonObject { ["leg"] = "unit", ["phase"] = "test", ["detail"] = "1 error", ["tail"] = new JsonArray("unit begins", "a.c:3: error: no x", "unit ends"), ["digest"] = null, ["log"] = log }
            : new JsonObject { ["leg"] = "unit", ["phase"] = "test", ["detail"] = "1 error", ["tail"] = entry == "lined" ? new JsonArray("unit ends") : new JsonArray(), ["digest"] = JsonNode.Parse(root), ["log"] = log, ["read"] = id };
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, new FlowFile(
            2,
            "o1",
            "flow",
            "digest",
            new Dictionary<string, string>(StringComparer.Ordinal),
            nameof(FlowRunStatus.Running),
            new FlowBudgetRecord(0, 0, 0),
            0,
            [new FlowStepRecord("verify", "verify", false, "Failed", 1, 1, [], [], Type: "test", Agent: "reader", FinishedAt: DateTimeOffset.UtcNow, Output: new JsonObject { ["passed"] = false, ["red"] = new JsonArray(made) })],
            [],
            DateTimeOffset.UtcNow));
        var red = Assert.Single(LegRedEntry.ReadsIn(new JsonObject { ["red"] = new JsonArray(made.DeepClone()) }, "verify", "reader"));
        IReadOnlyList<string> denied = entry == "copied" ? [] : ["Read(**/unit.test.log)"];
        FlowStepRun Denied(FlowStepRun run) => run with { RedReads = [red], Step = run.Step with { Restrictions = denied } };
        var answered = Denied(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)]));
        var results = KeptResults.Of(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "reader"));

        Assert.True((await Runner(kit, agents).RunAsync(Denied(Run(kit, agent: "reader")), Token)).Passed);

        if (entry == "copied")
        {
            // The record of its own work copies the log, and the id gives the copy.
            Assert.True((await Runner(kit, agents).RunAsync(answered, Token)).Passed);
            File.Delete(log);
        }

        File.Delete(ledger);

        var again = await Runner(kit, agents).RunAsync(answered, Token);

        Assert.True(again.Passed, again.Error);
        Assert.Equal(digest.Item("d1")!.ToJsonString(), results.DigestOf(id)!.Value.Digest.Item("d1")!.ToJsonString());

        const string Lost = "The last lines its phase printed cannot be given: its step's ledger is there no more";
        var each = $"Each item of its digest, whole, by the item's id: {AgentTools.ReadResult} with id '{id}' and the item";

        if (entry == "copied")
        {
            Assert.Equal("unit begins\na.c:3: error: no x\nunit ends", (await results.ReadAsync(id, 1, Token))!.Text);
            Assert.Contains($"- leg 'unit', phase 'test': 1 error{nl}  {root}{nl}  {each}", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain("cannot be given", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        }
        else if (entry == "lined")
        {
            // An entry that holds its last lines itself loses none of them with the ledger.
            Assert.Contains($"- leg 'unit', phase 'test': 1 error{nl}  {root}{nl}  Its lines:{nl}    unit ends{nl}  {each}", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain("cannot be given", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains($"- leg 'unit', phase 'test': 1 error{nl}  {root}{nl}  {Lost}{nl}  {each}", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
            Assert.Contains($"reason: WARN - 'think', of the red leg 'unit' it goes on with: {Lost}.", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
            Assert.Null(results.DigestOf(id)!.Value.Log);
            Assert.DoesNotContain("unit begins", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain("unit.test.log", agents.Asked[^1].Continuation!.Text!, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An attempt a compaction's record begins a new conversation of is handed nothing again: the digest its prompt handed it is
    /// read by the entry's id the record holds, though the ledger is gone since, and no warning is said; and where there is
    /// nothing to compact the prompt is sent, its entries handed again as they are now - the digest gone, why said after its words.
    /// The prompt, a log its policy keeps it from in it, names that log and says its text neither way. Red where entries are
    /// handed again whether the prompt is sent or not (ReasonStepRunner's WorkAsync).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACompactedAttempt_KeepsTheDigestItsPromptHandedIt_AndOneSentItsPromptIsHandedItAgain(bool compacts)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var verify = kit.Layout.InstanceDirectory("verify", "reader");
        var ledger = Path.Combine(verify, OrchestratorLayout.StepLedgerFileName);
        var log = Path.Combine(verify, OrchestratorLayout.StepLogsDirectoryName, "unit.test.log");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        OrchestrationKit.Write(kit.Main, log, "unit begins\na.c:3: error: no x\nunit ends\n");
        OrchestrationKit.Write(
            kit.Main,
            ledger,
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest, LogTail = ["unit ends"] }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = "unit", ["tail"] = new JsonArray("unit begins", "a.c:3: error: no x", "unit ends"), ["digest"] = null, ["log"] = log }) };
        var (id, results) = (KeptResults.EntryId("verify", "unit"), KeptResults.Of(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "reader")));

        Assert.True((await Runner(kit, agents).RunAsync(Filled(Run(kit, agent: "reader"), "{verify.red}", output, "verify", "Read(**/unit.test.log)"), Token)).Passed);

        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!.ToJsonString(AgentEnvelope.Written);
        var handed = $$"""[{"leg":"unit","tail":["unit ends"],"digest":{{root}},"log":null,"read":"{{id}}"}]""";

        Assert.Equal(handed, agents.Asked[^1].Prompt);

        if (compacts)
        {
            using var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.AgentStepDirectory("reader", "think"), new Masking());
            await stream.EmitAsync(new RunStarted(1));
            await stream.EmitAsync(new MessageSent(handed, AgentMessageKind.FirstPrompt));
            await stream.EmitAsync(new TurnStarted(1));
            await stream.EmitAsync(new AssistantMessage("Reading it now.", []));
            await stream.EmitAsync(new RunFinished(AgentRunStatus.ContextExhausted));
        }

        File.Delete(ledger);

        var gone = await Runner(kit, agents).RunAsync(
            Filled(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "compact", null, "contextLimit", Attempt: 1)]), "{verify.red}", output, "verify", "Read(**/unit.test.log)"),
            Token);

        Assert.True(gone.Passed, gone.Error);

        var asked = agents.Asked[^1];
        const string Why = "What leg 'unit' printed cannot be given: its step's ledger is there no more.";

        Assert.Equal(compacts ? digest.Item("d1")!.ToJsonString() : null, results.DigestOf(id)?.Digest.Item("d1")!.ToJsonString());
        Assert.Equal(compacts, asked.Compaction?.Record.Contains(id, StringComparison.Ordinal) ?? false);
        Assert.Equal(compacts, !kit.Harness.StandardError.ToString().Contains(Why, StringComparison.Ordinal));
        Assert.Equal("""[{"leg":"unit","tail":[],"digest":null,"log":null}]""" + (compacts ? string.Empty : $"\n\n{Why}"), asked.Prompt);
    }

    /// <summary>
    /// The shipped repair's prompt says of an entry what the entry it is filled with holds, whether its step reads the log by an
    /// id, outside what it may open, or is kept from it: each member the prompt names stands in the
    /// entry or is said to be absent as it is, and the prompt names no directory of the run, which such a step opens nothing
    /// of. Red where the prompt says the log is a file alone, null only where it could not be brought back, or that the items are
    /// read by `read` alone.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheShippedRepairsPrompt_SaysOfAnEntry_WhatTheEntryItHandsHolds(bool denied)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var verify = kit.Layout.InstanceDirectory("verify", "ag");
        var log = denied ? Path.Combine(kit.Worktree("ag"), "unit.build.log") : temp.Combine("unit.build.log");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2)), new Diagnostic("gcc", "error", null, "no y", "a.c", 5, Log: (3, 3))], [], []);
        File.WriteAllText(log, "unit begins\na.c:3: error: no x\na.c:5: error: no y\nunit ends\n");
        OrchestrationKit.Write(
            kit.Main,
            Path.Combine(verify, OrchestratorLayout.StepLedgerFileName),
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest, LogTail = ["unit ends"] }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        var id = KeptResults.EntryId("verify", "unit");
        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!;
        var output = new JsonObject
        {
            ["runDirectory"] = verify,
            ["red"] = new JsonArray(new JsonObject { ["leg"] = "unit", ["phase"] = "build", ["tail"] = new JsonArray(), ["digest"] = root.DeepClone(), ["log"] = log, ["read"] = id }),
        };
        var shipped = WorkflowTemplates.TextOf("item-pipeline/prompts/mend.md")!;

        Assert.True((await Runner(kit, agents).RunAsync(Filled(Run(kit, agent: "ag"), shipped, output, "verify", denied ? "Read(**/unit.build.log)" : "Read(**/other.log)"), Token)).Passed);

        var prompt = agents.Asked.Single().Prompt;
        var said = string.Join(' ', prompt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var entry = denied
            ? $$"""[{"leg":"unit","phase":"build","tail":["unit ends"],"digest":{{root.ToJsonString(AgentEnvelope.Written)}},"log":null,"read":"{{id}}"}]"""
            : $$"""[{"leg":"unit","phase":"build","tail":[],"digest":{{root.ToJsonString(AgentEnvelope.Written)}},"log":"{{id}}"}]""";

        Assert.Contains(entry, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(log), prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(verify, prompt, StringComparison.Ordinal);
        Assert.Contains(
            "The entry's `log` names the log that phase wrote, on this machine - a leg another machine ran has its log brought back here: its path, where you can open it; else an id, which `read_result` gives the log by, a page at a time; and null where it could not be brought back, or your policy keeps you from it, the `tail` holding the phase's last lines beside the `digest` then, as it does where the log it names does not open or read.",
            said,
            StringComparison.Ordinal);
        Assert.Contains(
            "`read_result` gives each item of a `digest` too, by the id in `read` - or by the one in `log` where that is an id, the entry holding no `read` then: asked with it and an item's id - the first's `item`, or a row's `id` -",
            said,
            StringComparison.Ordinal);

        // The members it names of a digest are the digest's own.
        Assert.All(new[] { "log", "item", "message" }, member => Assert.NotNull(root["first"]![member]));
        Assert.All(new[] { "id", "kind", "said", "log" }, member => Assert.NotNull(root["items"]![0]![member]));
    }

    /// <summary>
    /// What a wait for CI's checks keeps of a red one beside its entry's id is read a file at a time, each saying its own reason,
    /// a line each: the page where the job failed torn or gone leaves the digest, its root told with no line of the log - of an
    /// entry that holds a root and no line of its own as of one that holds the log's lines alone - and the digest torn or gone
    /// leaves the root and the page, no item of it given. That the check digested nothing is never said of a digest gone: where
    /// the page does not read either, of an entry that holds no root, the page's reason is the one said, and both torn are each
    /// said. An entry that holds the page itself loses nothing of it; and to a step that reads the log, the page is asked for
    /// nowhere. Red where one file that does not read takes the other with it, a rooted entry's lost page is said by nothing,
    /// a reason is false or said twice, or the page is read for a step that may read the log (RedHands.Beside, RedHands.Keep,
    /// LegRedEntry.ReadsIn's Lined).
    /// </summary>
    [Theory]
    [InlineData("lines", "read", "torn")]
    [InlineData("lines", "torn", "read")]
    [InlineData("lines", "gone", "read")]
    [InlineData("lines", "gone", "torn")]
    [InlineData("lines", "torn", "torn")]
    [InlineData("root", "read", "torn")]
    [InlineData("root", "read", "gone")]
    [InlineData("root", "torn", "torn")]
    [InlineData("lined", "read", "torn")]
    public async Task WhatACheckKept_OfWhichOneFileIsTorn_GivesWhatTheOtherHolds(string entry, string digested, string page)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        var id = KeptResults.EntryId("wait", "unit\nhttps://checks/unit");
        var log = temp.Combine("unit.ci.log");
        File.WriteAllText(log, "unit begins\na.c:3: error: no x\nunit ends\n");
        var place = LegRedEntry.KeptBeside(kit.Layout.InstanceDirectory("wait", "reader"), id);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        DigestKept.Keep(kit.Harness.FileSystem, place, digest);
        LegRedEntry.KeepLogless(kit.Harness.FileSystem, place, ResultDigest.Handed(digest, ["unit ends"], PhaseParsers.AsRead, log: null));
        Tear(DigestKept.FileOf(place), digested, "{");
        Tear(place + LegRedEntry.LoglessExtension, page, "{}");

        static void Tear(string file, string how, string torn)
        {
            if (how == "torn")
            {
                File.WriteAllText(file, torn);
            }
            else if (how == "gone")
            {
                File.Delete(file);
            }
        }

        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!.ToJsonString(AgentEnvelope.Written);
        var made = entry switch
        {
            "lines" => new JsonObject { ["name"] = "unit", ["url"] = "https://checks/unit", ["failing"] = new JsonArray("unit begins", "a.c:3: error: no x", "unit ends"), ["digest"] = null, ["log"] = log },
            _ => new JsonObject { ["name"] = "unit", ["url"] = "https://checks/unit", ["failing"] = entry == "lined" ? new JsonArray("unit ends") : new JsonArray(), ["digest"] = JsonNode.Parse(root), ["log"] = log, ["read"] = id },
        };
        var output = new JsonObject { ["red"] = new JsonArray(made) };

        Assert.True((await Runner(kit, agents).RunAsync(Filled(Run(kit, agent: "reader"), "{wait.red}", output, "wait", "Read(**/unit.ci.log)"), Token)).Passed);

        var torn = "what its step kept of it does not read: 'lines' is no list";
        var unread = digested == "torn" ? $"what its step kept of it does not read: {DigestKept.WhyUnread(Assert.ThrowsAny<Exception>(() => DigestKept.Read(kit.Harness.FileSystem, place)))}" : null;
        const string Gone = "what its step kept of it is there no more";
        string Page(string why) => $"The page where a red check's job failed cannot be given: {why}.";
        string NoItem(string why) => $"No item of the digest '{id}' names can be given: {why}.";
        IReadOnlyList<string> told = (entry, digested, page) switch
        {
            ("lines", "read", "torn") or ("root", "read", "torn") => [Page(torn)],
            ("lines", "torn", "read") => [NoItem(unread!)],
            ("lines", "gone", "read") => [NoItem(Gone)],
            ("lines", "gone", "torn") => [$"What a red check printed cannot be given: {torn}."],
            ("lines", "torn", "torn") => [$"What a red check printed cannot be given: {unread}.", Page(torn)],
            ("root", "read", "gone") => [Page(Gone)],
            ("root", "torn", "torn") => [NoItem(unread!), Page(torn)],
            _ => [],
        };
        var lines = page == "read" ? "\"unit ends\"" : entry == "lined" ? "\"unit ends\"" : string.Empty;
        var given = page == "read" || entry != "lines" || digested == "read" ? $"{root},\"log\":null,\"read\":\"{id}\"" : "null,\"log\":null";

        Assert.Equal(
            $$"""[{"name":"unit","url":"https://checks/unit","failing":[{{lines}}],"digest":{{given}}}]""" + string.Concat(told.Select((line, at) => (at == 0 ? "\n\n" : "\n") + line)),
            agents.Asked.Single().Prompt);
        Assert.All(told, line => Assert.Contains($"reason: WARN - 'think': {line}", kit.Harness.StandardError.ToString(), StringComparison.Ordinal));
        Assert.Equal(digested == "read", KeptResults.Of(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "reader")).DigestOf(id) is not null);

        // One whose policy lets it open the log is told the entry as it was made, and nothing of the page, which it was not asked
        // for: only a rooted entry's digest that does not read is said, its log read by its id still.
        Assert.True((await Runner(kit, agents).RunAsync(Filled(Run(kit, agent: "reader"), "{wait.red}", output, "wait", "Read(**/other.log)"), Token)).Passed);
        Assert.Equal(
            output["red"]!.ToJsonString(AgentEnvelope.Written) + (entry != "lines" && digested == "torn" ? $"\n\nNo item of the digest '{id}' names can be given: {unread}; its log is read by that id." : string.Empty),
            agents.Asked[^1].Prompt);
    }

    /// <summary>
    /// The digest of a red entry of a step that keeps no ledger - a wait for CI's checks - is kept whole for the conversation
    /// as that step kept it beside the entry's id, so an item gives what the root's row leaves to it: a check that has no log
    /// and belongs to no leg, whose annotation's details are said nowhere else. Red where a ledger alone is read
    /// (ReasonStepRunner's KeepRedReads).
    /// </summary>
    [Fact]
    public async Task ThePromptsRedEntries_OfAStepThatKeepsNoLedger_AreKeptWhole_WithWhatTheRootLeaves()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var red = new RedRead(KeptResults.EntryId("wait", "coverage\nhttps://checks/coverage"), "wait", null, Leg: null, Log: null);
        var digest = DssHarness.Core.Ci.CiDigest.Of(
            null,
            [new DssHarness.Core.Ci.CiAnnotation("src/Rates.cs", 30, 41, null, null, "failure", null, "These lines are not covered", "expected 41\nactual 30")],
            "app",
            said => said,
            [])!;
        var place = LegRedEntry.KeptBeside(kit.Layout.InstanceDirectory("wait", null), red.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        DigestKept.Keep(kit.Harness.FileSystem, place, digest);
        (string? Log, ResultDigest Digest)? kept = null;
        agents.Works = _ =>
        {
            kept = KeptResults.Of(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "reader")).DigestOf(red.Id);
            return Task.CompletedTask;
        };

        var ended = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { RedReads = [red] }, Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Null(kept!.Value.Log);

        var item = kept.Value.Digest.Item("d1")!.ToJsonString();

        Assert.Equal(digest.Item("d1")!.ToJsonString(), item);
        Assert.Contains("actual 30", item, StringComparison.Ordinal);
    }

    /// <summary>
    /// A log the step's policy keeps it from is handed to it by no red entry: an item of the entry's digest is read by the
    /// entry's id, and the id names the digest itself, its log no page of it. Red where the runner hands the log whatever the
    /// step may read (ReasonStepRunner's Handable), which a leg tool's answer names by nothing.
    /// </summary>
    [Fact]
    public async Task ThePromptsRedEntries_HandNoLogTheStepsPolicyKeepsItFrom()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var log = Path.Combine(kit.Layout.InstanceDirectory("verify", "reader"), DssHarness.Core.Orchestration.OrchestratorLayout.StepLogsDirectoryName, "unit.test.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "header\nerror CS0103: no x\n");
        var digest = ResultDigest.Of([new Diagnostic("msbuild", "error", "CS0103", "no x", "a.cs", 1, 2, Log: (2, 2))], [], []);
        OrchestrationKit.Write(
            kit.Main,
            Path.Combine(kit.Layout.InstanceDirectory("verify", "reader"), DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName),
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        var red = new RedRead(KeptResults.EntryId("verify", "unit"), "verify", "reader", "unit", log);
        (string? Log, ResultDigest Digest)? kept = null;
        string? page = null;
        agents.Works = async _ =>
        {
            var results = KeptResults.Of(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "reader"));
            kept = results.DigestOf(red.Id);
            page = (await results.ReadAsync(red.Id, 1, Token))!.Text;
        };
        var run = Run(kit, agent: "reader") with { RedReads = [red] };

        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);
        Assert.Equal(log, kept!.Value.Log);

        Assert.True((await Runner(kit, agents).RunAsync(run with { Step = run.Step with { Restrictions = ["Read(**/unit.test.log)"] } }, Token)).Passed);
        Assert.Null(kept.Value.Log);
        Assert.Equal(digest.Item("d1")!.ToJsonString(), kept.Value.Digest.Item("d1")!.ToJsonString());
        Assert.DoesNotContain("header", page, StringComparison.Ordinal);
    }

    /// <summary>
    /// A continuation record's copies of a step are named by the step's key, the one name its own directory has in a run
    /// this build begins, while the record says the step by its spelling.
    /// </summary>
    [Fact]
    public async Task AContinuationRecordsCopies_AreNamedByTheKeyOfTheStepEachIsOf_ThatTheRecordSaysByItsSpelling()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var ids = new FlowInstanceTree(keyed: true);
        var plan = ids.Named("rounds#2.items[1].plan");
        var kept = Directory.CreateDirectory(kit.Layout.AgentStepDirectory("reader", plan)).FullName;
        File.WriteAllText(Path.Combine(kept, DssHarness.Core.Orchestration.OrchestratorLayout.StepNotesFileName), "what was done and why");

        var gone = await Runner(kit, agents).RunAsync(
            Run(kit, agent: "reader", workedFrom: [new FlowWorkedFrom(plan, "reader")], goesOnWith: [new FlowWorkedFrom(plan, "reader")]).ByKey(ids),
            Token);

        Assert.True(gone.Passed, gone.Error);

        var continuation = agents.Asked.Single().Continuation!.Text!;
        var copies = Path.Combine(DssHarness.Core.Orchestration.OrchestratorLayout.HandedDirectory(kit.Layout.InstanceDirectory(ids.Named("think"), "reader")), DssHarness.Core.Agents.AgentContinuation.CopiesFolder);

        Assert.Equal(plan, Path.GetFileName(kept));
        Assert.Contains("You are going on with work begun by step 'rounds#2.items[1].plan'.", continuation, StringComparison.Ordinal);
        Assert.Contains($"- step 'rounds#2.items[1].plan' ended done.{Environment.NewLine}  Notes: what was done and why", continuation, StringComparison.Ordinal);
        Assert.Equal([$"{plan}-notes.md"], Directory.EnumerateFiles(copies).Select(Path.GetFileName));
    }

    /// <summary>
    /// A step an answer goes on with where no conversation can be handed on is given the record of its own work, which says
    /// the step by its spelling, at the head of the record and in the list of its steps, in a run that names it by its key.
    /// </summary>
    [Fact]
    public async Task TheRecordOfAStepsOwnWork_SaysItByItsSpelling()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var ids = new FlowInstanceTree(keyed: true);

        FlowStepRun Nested(IReadOnlyList<FlowAnswerGiven>? answers = null)
            => (Run(kit, agent: "reader", answers: answers) with { Instance = "rounds#2.items[1].think" }).ByKey(ids);

        await runner.RunAsync(Nested(), Token);
        await runner.RunAsync(Nested([new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)]), Token);

        var continuation = agents.Asked[1].Continuation!.Text!;

        Assert.StartsWith("You are going on with work begun by step 'rounds#2.items[1].think'.", continuation, StringComparison.Ordinal);
        Assert.Contains("- step 'rounds#2.items[1].think' ended done.", continuation, StringComparison.Ordinal);
    }

    /// <summary>
    /// The paths an agent's worktree holds that no fold has taken are listed beside the ones its folds wrote, by the
    /// fold's own rule of what an agent's change is: every path the worktree's status lists, less the floor.
    /// </summary>
    [Fact]
    public async Task AContinuationRecord_ListsThePathsTheWorktreeHolds_ThatNoFoldHasTaken()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");
        OrchestrationKit.Write(worktree, "two.cs", "two");

        var gone = await Runner(kit, agents).RunAsync(
            Run(kit, agent: "ag", workedFrom: [new FlowWorkedFrom("plan", "ag")], handoff: "what was left", goesOnWith: [new FlowWorkedFrom("plan", "ag")]),
            Token);

        Assert.True(gone.Passed, gone.Error);
        Assert.Contains("two.cs", agents.Asked.Single().Continuation!.Text, StringComparison.Ordinal);
        Assert.Contains("The files changed so far, by name:", agents.Asked.Single().Continuation!.Text, StringComparison.Ordinal);
    }

    /// <summary>The run's answer is mapped to the step's own ending: a completed one passes with its output, a failed one fails with its words, a stop is incomplete.</summary>
    [Fact]
    public async Task TheRunsAnswerIsMappedToTheStepsOwnEnding()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"two"}""");

        var done = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.True(done.Passed);
        Assert.Equal(0, done.Exit);
        Assert.Equal("two", (string?)done.Output!["answer"]);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Failed, Error: "the provider is down");

        var failed = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.False(failed.Passed);
        Assert.Equal(HarnessExit.CommandFailed, failed.Exit);
        Assert.Equal("the provider is down", failed.Error);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Cancelled, Error: null);

        var stopped = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.False(stopped.Passed);
        Assert.Equal(HarnessExit.Incomplete, stopped.Exit);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.MaxTurns, Error: "20 turns");

        var limited = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Null(limited.Asked);
        Assert.False(limited.Passed);
        Assert.Equal("turns", limited.Limit);

        // No stored conversation of the attempt is there - the engine holds none - so more of the same conversation
        // could not help, and the question does not offer it.
        Assert.False(limited.StoredConversation);

        // The assumptions of an answer that read are the step's, whatever else it ended by.
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")
        {
            Assumptions = [new AgentAssumption("the framework", "the newest", "the plan names none")],
        };

        var assumed = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Single(assumed.Assumptions);
        Assert.Equal("the framework", assumed.Assumptions[0].About);
    }

    /// <summary>
    /// A run the stop ended, or a pause's handoff, is the step's answer to the stop - its runner says so, whatever its code -
    /// what the stop left carried apart: so the end a stop's drain or a time limit puts in its place says the stop once, then
    /// what it left, never the run's own words again as something met beside it. Red where the step's answer to the stop is
    /// read by its code alone (FlowStepResult.AnswersTheStop) or what the stop left is dropped with the run's words.
    /// </summary>
    [Theory]
    [InlineData(AgentRunStatus.Cancelled, true, "the step was stopped. Then, met beside it: 'c.part-1', the temporary copy made for 'c', could not be removed: it is held.")]
    [InlineData(AgentRunStatus.Cancelled, false, "the step was stopped")]
    [InlineData(AgentRunStatus.HandedOff, false, "the step was stopped")]
    public async Task ARunTheStopEnded_IsTheStepsAnswerToTheStop_SaidOnceByTheEndThatReplacesIt(AgentRunStatus status, bool leaving, string said)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);

        agents.Answer = _ => status == AgentRunStatus.HandedOff
            ? new AgentRunResult(AgentRunStatus.HandedOff, Handoff: new AgentHandoff("Done: the parser. Left: its tests."))
            : new AgentRunResult(AgentRunStatus.Cancelled, Error: StoppedLeavingException.Told("The run was stopped before it ended", leaving ? Left : null)) { StopLeft = leaving ? Left : null };

        var stopped = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Equal(
            (false, HarnessExit.Incomplete, true, leaving ? Left : null, (string?)null),
            (stopped.Passed, stopped.Exit, stopped.AnswersTheStop, stopped.StopLeft, stopped.BesideTheStop));
        Assert.Equal(said, stopped.EndedByTheStop("the step was stopped"));
    }

    /// <summary>
    /// The person asked is the step's question: the agent's questions ride with it, the engine's problem is written
    /// from what its records hold - each question with the answer its agent recommends - and the answers it takes are
    /// the ask kind's own.
    /// </summary>
    [Fact]
    public async Task ThePersonAsked_IsTheStepsQuestion_WithTheAgentsQuestionsAndItsRecommendation()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Asked, FinalText: "which way?")
        {
            Questions = [new AgentQuestion("which way?", "two ways stand", "the map", "the route", ["left", "right"], "left", "it is shorter")],
        };

        var asking = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        Assert.NotNull(asking.Asked);
        Assert.Equal("ask", asking.Asked.Kind);
        Assert.Equal(["decide", "abort"], asking.Asked.Options);
        Assert.Equal("which way?", asking.Asked.AgentQuestions.Single().Question);
        Assert.Equal("agent", asking.Asked.Recommendation.By);
        Assert.Contains("which way?", asking.Asked.Problem, StringComparison.Ordinal);
        Assert.Contains("it recommends 'left'", asking.Asked.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// An answer that goes on with the attempt is its next message: the person's words where they answered, what a
    /// granted bound says where they allowed more - and the step's own filled prompt where none did.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatGoesOnWithTheAttempt_IsItsNextMessage()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);

        // The attempt's own start, which brings the agent's tree for it: what goes on with it goes on in that tree.
        await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Equal("Plan the work.", agents.Asked[0].Prompt);

        await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "answer", "split the parser item in two", "ask", Attempt: 1)]), Token);

        Assert.Equal("The person answered:\nsplit the parser item in two", agents.Asked[1].Prompt);

        await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "decide", null, "ask", Attempt: 1)]), Token);

        Assert.Equal("The person leaves the questions to you: go on with what you recommended for each, record each under your assumptions, and finish the task.", agents.Asked[2].Prompt);

        await runner.RunAsync(Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)]), Token);

        Assert.Equal("The run's person allowed the step's turn bound once again. Go on with the task.", agents.Asked[3].Prompt);

        // An earlier attempt's answers are never served: each attempt is its own, and the second begins a fresh start
        // even where the first was answered.
        await runner.RunAsync(Run(kit, agent: "reader", attempt: 2, answers: [new FlowAnswerGiven("q1", "answer", "split the parser item in two", "ask", Attempt: 1)]), Token);

        Assert.Equal("Plan the work.", agents.Asked[4].Prompt);
    }

    /// <summary>
    /// A step whose git another process's launch keeps from running began nothing, so it waits for that launch, and where it goes on with an answer
    /// the attempt after that wait has it: the conversation is paid for. Red where the wait begins it anew.
    /// </summary>
    /// <param name="answered">Whether the attempt goes on with an answer.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepThatWaitsForAnothersLaunch_KeepsTheAnswerItGoesOnWith(bool answered)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var hold = new DssHarness.Core.Git.LaunchHold("run r2 (pid 7)", () => true, _ => null);
        var loader = Substitute.For<DssHarness.Core.Repository.IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Repository.HarnessContext>(new HarnessException(HarnessExit.Refused, "git was not run") { GitHeldBy = hold }));
        FlowAnswerGiven[] answers = answered ? [new FlowAnswerGiven("q1", "more", null, "turnLimit", Attempt: 1)] : [];

        var held = await Runner(kit, agents, loader: loader).RunAsync(Run(kit, agent: "reader", answers: answers), Token);

        Assert.Same(hold, held.HeldBy);
        Assert.Equal((false, true, answered), (held.Passed, held.NothingBegan, held.KeepsItsAnswer));
        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// An attempt that took over the answer of the one before it asks for exactly what that one would have: the same stored
    /// conversation by its id, the same message, no prompt of the step again, and - answered <c>compact</c> - the same record
    /// of the whole conversation: nothing the model was paid for is asked again. Red where it begins as a new attempt does.
    /// </summary>
    [Theory]
    [InlineData("more", "turnLimit")]
    [InlineData("compact", "contextLimit")]
    public async Task AnAttemptThatTookOverAnAnswer_AsksForWhatTheOneBeforeItWouldHave(string answer, string kind)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        Assert.True((await runner.RunAsync(Run(kit, agent: "reader"), Token)).Passed);

        var sessions = Path.Combine(kit.Layout.AgentDirectory("reader"), "sessions", "s1");
        Directory.CreateDirectory(sessions);
        await File.WriteAllTextAsync(Path.Combine(sessions, "conversation.jsonl"), "[]\n", Token);
        var directory = kit.Layout.AgentStepDirectory("reader", "think");
        var launch = AgentRuns.Of(directory, directory) with { UserPrompt = "the task" };

        using (var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking()))
        {
            await stream.EmitAsync(new RunStarted(1));
            await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic", SessionId: "s1"));
            await stream.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(launch, newConversation: true), AgentMessageKind.FirstPrompt));
            await stream.EmitAsync(new TurnStarted(1));
            await stream.EmitAsync(new AssistantMessage("Reading it now.", []));
            await stream.EmitAsync(new RunFinished(AgentRunStatus.ContextExhausted));
        }

        FlowAnswerGiven[] answers = [new FlowAnswerGiven("q1", answer, null, kind, Attempt: 1)];
        _ = await runner.RunAsync(Run(kit, agent: "reader", answers: answers), Token);
        _ = await runner.RunAsync(Run(kit, agent: "reader", attempt: 3, answers: answers) with { GoesOnFrom = 1 }, Token);

        var (before, after) = (agents.Asked[^2], agents.Asked[^1]);
        Assert.Equal(answer == "more" ? new AgentSessionRef("claude-api", "anthropic", "s1") : null, after.Conversation);
        Assert.Equal((before.Conversation, before.Prompt), (after.Conversation, after.Prompt));
        Assert.Equal(answer == "compact", after.Compaction is not null);
        Assert.Equal((before.Compaction?.Record, before.Compaction?.Left), (after.Compaction?.Record, after.Compaction?.Left));
    }

    /// <summary>
    /// A full context answered <c>compact</c> begins a NEW conversation from the engine's reduction of the attempt's
    /// own - the exhausted conversation is handed to no client, however plainly it is there, and stays whole on the
    /// disk. The reduction is of the attempt's every run: an attempt that asked, was answered and then filled its
    /// context is compacted from its task, the person's answer in its place as the engine's message - never from the
    /// answer as though it were the task.
    /// </summary>
    [Fact]
    public async Task AFullContextAnsweredCompact_BeginsANewConversation()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        // A stored conversation of the attempt, plain on the disk: a session the stream names and the engine holds.
        var session = Guid.NewGuid().ToString("D");
        var directory = kit.Layout.AgentStepDirectory("reader", "think");
        Directory.CreateDirectory(directory);
        var sessions = Path.Combine(kit.Layout.AgentDirectory("reader"), "sessions", session);
        Directory.CreateDirectory(sessions);
        await File.WriteAllTextAsync(Path.Combine(sessions, "conversation.jsonl"), "[]\n", Token);

        // The attempt's two launches as Claude Code sends them: the run context and the task and a question, then a launch
        // whose first message carries the run context, the continuation record and the person's answer as its task, and
        // the work until the context filled.
        var launch = AgentRuns.Of(directory, directory) with { RunContext = "the run context", UserPrompt = "the task" };
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(launch, newConversation: true), AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new TurnStarted(1));
        await stream.EmitAsync(new AssistantMessage("Which file?", []));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Asked));
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic", SessionId: session));
        await stream.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(launch with { Continuation = AgentContinuationText.Of("the record of the launch before"), UserPrompt = "the person's answer" }, newConversation: true), AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new TurnStarted(1));
        await stream.EmitAsync(new AssistantMessage("Reading it now.", []));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.ContextExhausted));
        stream.Dispose();

        await Runner(kit, agents).RunAsync(
            Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "compact", null, "contextLimit", Attempt: 1)]),
            Token);

        var asked = agents.Asked.Single();
        var first = $"<run-context>{NL}the run context{NL}</run-context>{NL}{NL}<task>{NL}the task{NL}</task>";

        // The record of the attempt's every launch: compacted from its task, the person's answer in its place as the
        // engine's message, and never the record the later launch carried.
        Assert.Null(asked.Conversation);
        Assert.Equal(
            $"{AgentCompaction.SaysWhatItIs}2. Everything up to iteration 0 is reduced to what you wrote and what you called; the last 2 iterations are word for word.{NL}{NL}"
                + $"The run context and the task, as they were sent:{NL}{NL}{first}{NL}{NL}"
                + $"The last iterations, word for word:{NL}{NL}"
                + $"iteration 1 of 2:{NL}Which file?{NL}{NL}{AgentContinuation.EngineSaid}{NL}the person's answer{NL}{NL}"
                + $"iteration 2 of 2:{NL}Reading it now.{NL}{NL}"
                + $"The task again:{NL}{NL}{first}",
            asked.Compaction!.Record);
        Assert.Equal(session, asked.Compaction.Left);
    }

    /// <summary>
    /// A step's agent may keep where its work stands, and its full context answered <c>compact</c> goes on from that and from
    /// the files its own tree says the work changed, right after the task. Red where the request does not give the tool, or
    /// the compaction is not given the changed files.
    /// </summary>
    [Fact]
    public async Task AFullContextAnsweredCompact_GoesOnFromWhereTheAgentKeptItsWorkStands_AndTheFilesItChanged()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Worktree("ag"), "two.cs", "two");
        var directory = kit.Layout.AgentStepDirectory("ag", "think");
        Directory.CreateDirectory(directory);

        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new MessageSent("the task", AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new TurnStarted(1));
        await stream.EmitAsync(new AssistantMessage(string.Empty, [new AgentToolCall("k-1", "keep_standing")]));
        await stream.EmitAsync(new ToolCallFinished("k-1", Ok: true, TimeSpan.Zero, """{"done":"the parser","left":"the printer","next":"print one line"}""", "kept"));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.ContextExhausted));
        stream.Dispose();

        await Runner(kit, agents).RunAsync(
            Run(kit, agent: "ag", answers: [new FlowAnswerGiven("q1", "compact", null, "contextLimit", Attempt: 1)]),
            Token);

        var asked = agents.Asked.Single();

        Assert.True(asked.KeepsStanding);
        Assert.Contains(
            $"the task{NL}{NL}Where your work stood, as you kept it at iteration 1:{NL}- Done: the parser{NL}- Left: the printer{NL}- Next: print one line{NL}{NL}"
                + $"The files your work has changed so far, as its tree says; view one again here before you edit it:{NL}two.cs{NL}{NL}",
            asked.Compaction!.Record,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's agent is asked for a handoff before its conversation is full, and keeps where it stands; the step that ends on
    /// one is at its context's limit, a question and no failure, with what the agent left for whoever goes on. Red where the
    /// request says neither, or the handoff is not handed on.
    /// </summary>
    [Fact]
    public async Task AStepHandedOffAsItsContextFills_IsAtItsLimit_WithWhatItsAgentLeft()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => AgentEndings.ContextHandedOff("Done: a. Left: b.", null, "nearly full", new Masking());

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Equal((true, true), (agents.Asked.Single().HandsOffFull, agents.Asked.Single().KeepsStanding));
        Assert.Equal(("context", "nearly full", "Done: a. Left: b."), (result.Limit, result.LimitDetail, result.LimitHandoff));
    }

    /// <summary>
    /// A conversation its context ended is kept in its attempt's account with what it held, how it ended and what it came to,
    /// measured of the step's own stream; one that ends with its step says neither of the last two. Red where the runner measures
    /// nothing.
    /// </summary>
    [Fact]
    public async Task AConversationItsContextEnded_IsMeasured_IntoItsAttemptsAccount()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Stores = kit.Harness.FileSystem;
        agents.Says.AddRange(
        [
            new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false),
            new ToolCallStarted("c1", AgentTools.ViewFile, AgentToolRunner.Harness),
            new ToolCallFinished("c1", true, TimeSpan.Zero, """{"path":"a.txt"}""", "alpha"),
            new ContextFill(900, 1000),
            new RunFinished(AgentRunStatus.ContextHandedOff),
        ]);
        agents.Answer = _ => AgentEndings.ContextHandedOff("Done: a.", null, "nearly full", new Masking());

        var full = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        var held = Assert.Single(full.Attempt!.Conversations!);
        Assert.Equal((900, 1000, FlowStepConversation.HandedOff), (held.Tokens, held.Context, held.Ended));
        Assert.Equal(["it read 1 place(s) of the code no conversation before it had"], held.Progress);
    }

    /// <summary>
    /// A run that ended at its context stands with what its agent left where its records cannot be read then: the conversation is
    /// one not measured, so its limit's question is a person's, and nothing is lost. Red where the read's failure is the run's.
    /// </summary>
    [Fact]
    public async Task ARunHandedOffAtItsContext_KeepsWhatItsAgentLeft_WhereItsRecordsCannotBeRead()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Works = step =>
        {
            Directory.CreateDirectory(step.RecordDirectory!);
            File.WriteAllText(Path.Combine(step.RecordDirectory!, "stream.jsonl"), "no event\n");
            return Task.CompletedTask;
        };
        agents.Says.AddRange([new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false), new ContextFill(900, 1000), new RunFinished(AgentRunStatus.ContextHandedOff)]);
        agents.Answer = _ => AgentEndings.ContextHandedOff("Done: a. Left: b.", null, "nearly full", new Masking());

        var full = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Equal(("context", "Done: a. Left: b."), (full.Limit, full.LimitHandoff));
        Assert.Equal((900, FlowStepConversation.HandedOff, null), (full.Attempt!.Conversations!.Single().Tokens, full.Attempt.Conversations!.Single().Ended, full.Attempt.Conversations!.Single().Progress));
    }

    /// <summary>
    /// A step's compaction that gives its oldest message by reference keeps it among the results of the step's own
    /// directory, where its read_result reads it: read back by its id with the stored stream gone, never opened again.
    /// Red where the runner hands the compaction another directory to keep its references in (ReasonStepRunner's
    /// KeptResults.Of).
    /// </summary>
    [Fact]
    public async Task AStepsCompactionReferences_AreKeptInItsOwnDirectory_ReadBackWithNoStreamOpen()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var directory = kit.Layout.AgentStepDirectory("reader", "think");
        Directory.CreateDirectory(directory);

        // An attempt whose oldest message is longer than the reduced part may be: the compaction gives it by reference.
        var analysis = string.Concat(Enumerable.Range(0, 250_000 / 10).Select(at => at.ToString("D9", System.Globalization.CultureInfo.InvariantCulture) + " "));
        var launch = AgentRuns.Of(directory, directory) with { RunContext = "the run context", UserPrompt = "the task" };
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(launch, newConversation: true), AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new TurnStarted(1));
        await stream.EmitAsync(new AssistantMessage(analysis, []));
        await stream.EmitAsync(new TurnStarted(2));
        await stream.EmitAsync(new AssistantMessage("the second", []));
        await stream.EmitAsync(new TurnStarted(3));
        await stream.EmitAsync(new AssistantMessage("the third", []));
        await stream.EmitAsync(new TurnStarted(4));
        await stream.EmitAsync(new AssistantMessage("the fourth", []));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.ContextExhausted));
        stream.Dispose();

        await Runner(kit, agents).RunAsync(
            Run(kit, agent: "reader", answers: [new FlowAnswerGiven("q1", "compact", null, "contextLimit", Attempt: 1)]),
            Token);

        var id = StoredStream.MessageId(analysis);

        Assert.Contains($"iteration 1: [a message of 250,000 characters, given whole by read_result with id '{id}']", agents.Asked.Single().Compaction!.Record, StringComparison.Ordinal);

        File.Delete(Path.Combine(directory, StoredStream.FileName));

        Assert.Contains(analysis[..100], (await KeptResults.Of(kit.Harness.FileSystem, directory).ReadAsync(id, 1, Token))!.Text, StringComparison.Ordinal);
    }

    private static string NL => Environment.NewLine;

    /// <summary>
    /// The handoff the attempt is given stands at the head of its prompt, and is spent once the prompt holds it - the
    /// engine's own one-line handoff a limit's question wrote, or a stop's the agent's words of.
    /// </summary>
    [Fact]
    public async Task TheHandoffTheAttemptIsGiven_StandsAtTheHeadOfItsPrompt_AndIsSpent()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var spent = new CountingEvents();

        await Runner(kit, agents).RunAsync(Run(kit, agent: "reader", handoff: "what was left", answers: [new FlowAnswerGiven("q1", "retry", null, "turnLimit")]) with { Events = spent }, Token);

        Assert.Equal("<handoff>\nwhat was left\n</handoff>\n\nPlan the work.", agents.Asked.Single().Prompt);
        Assert.Equal(1, spent.Taken);
    }

    /// <summary>
    /// The rounds a step that may ask is given are spent by the answers its questions were given: the output it is
    /// held to offers what is left, and none after the last.
    /// </summary>
    [Fact]
    public async Task TheRoundsAStepThatMayAskIsGiven_AreSpentByItsAnswers()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);

        await runner.RunAsync(Run(kit, agent: "reader", ask: true, askRounds: 3), Token);

        Assert.Equal(3, agents.Asked[0].Output!.AskRounds);

        await runner.RunAsync(Run(kit, agent: "reader", ask: true, askRounds: 3, answers: [new FlowAnswerGiven("q1", "answer", "first", "ask", Attempt: 1)]), Token);

        Assert.Equal(2, agents.Asked[1].Output!.AskRounds);

        await runner.RunAsync(Run(kit, agent: "reader", ask: true, askRounds: 2, answers: [new FlowAnswerGiven("q1", "answer", "first", "ask", Attempt: 1), new FlowAnswerGiven("q2", "decide", null, "ask", Attempt: 1)]), Token);

        Assert.Equal(0, agents.Asked[2].Output!.AskRounds);

        await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Null(agents.Asked[3].Output!.AskRounds);
    }

    /// <summary>
    /// Every account at its limit, and the provider's service failing past the client's own tries, pause the run safely
    /// and resume this very step: no failure, no question, and the step runs again.
    /// </summary>
    [Fact]
    public async Task EveryAccountAtItsLimit_AndAServiceFailure_PauseTheRunSafely()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.RateLimited, Error: "still limited after 4 tries")
        {
            Limit = new AgentAccountLimit(BalanceSpent: false),
        };

        var limited = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.Null(limited.Asked);
        Assert.Null(limited.Limit);
        Assert.NotNull(limited.Pauses);
        Assert.Contains("still limited", limited.Pauses, StringComparison.Ordinal);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Failed, Error: "the provider's service failed past its 4 tries: unreachable") { ServiceFailed = true };

        var service = await runner.RunAsync(Run(kit, agent: "reader"), Token);

        Assert.NotNull(service.Pauses);
        Assert.Null(service.Error);
    }

    /// <summary>The kit's configuration with its model priced, as a run budgeted in dollars needs it.</summary>
    private static void Priced(OrchestrationKit kit)
        => File.WriteAllText(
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

    /// <summary>
    /// What an attempt spends is handed on to the run turn by turn as its agent works - each turn's every token of every
    /// kind, and its cost at the configuration's prices for the model serving it - so the run's budget is charged while
    /// the attempt runs, not once it has ended.
    /// </summary>
    [Fact]
    public async Task WhatAnAttemptSpends_IsHandedOnTurnByTurn_EveryKindOfToken_AtTheConfigurationsPrices()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        Priced(kit);
        await kit.CreateReadingAgentAsync("reader");
        var events = new SpendingEvents();
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 3000, 500, 0, 0), new AgentUsage(1000, 200, 3000, 500, 0, 0)));
        agents.Says.Add(new UsageReported(new AgentUsage(100, 20, 0, 0, 0, 0), new AgentUsage(1100, 220, 3000, 500, 0, 0)));

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Events = events }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(
            [(4700L, (double?)0.02925, (string?)null), (120L, 0.002, null)],
            events.Spent.Select(spent => (spent.Tokens, spent.Usd is { } usd ? Math.Round(usd, 9) : (double?)null, spent.Uncounted)));
    }

    /// <summary>
    /// The attempt's own account rides its answer back to the engine: what served it - the provider, the model, the
    /// effort, where a fallback moved it from and why - the turns, the tools by name with their failures and denials, and
    /// the compactions. Its spend is not in it: each turn is handed on as it is reported, served by the model serving the
    /// run then and costed at that model's price, copied as it was counted - a fallback's turns at its own model's. A
    /// call the policy denied is counted a call and a denial, never a failure.
    /// </summary>
    [Fact]
    public async Task TheAttemptsOwnAccount_RidesItsAnswer_AndEachTurnItsModelsPrice()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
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
                      "priceInputMiss": 10, "priceInputHit": 1, "priceOutput": 50, "priceCacheWrite": 12.5, "priceCacheWrite1h": 20 },
                    { "code": "claude-sonnet-5-5", "name": "Sonnet", "tiers": ["fallback"], "efforts": ["low"], "contextTokens": 200000, "maxOutputTokens": 32000,
                      "priceInputMiss": 2, "priceInputHit": 0.2, "priceOutput": 10, "priceCacheWrite": 2.5, "priceCacheWrite1h": 4 }
                  ]
                }
              ],
              "tierConfig": { "best": ["claude-opus-5-5"], "fallback": ["claude-sonnet-5-5"] },
              "defaults": { "agentTier": "best" }
            }
            """);
        await kit.CreateReadingAgentAsync("reader");
        agents.Says.Add(new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", Effort: "high"));
        agents.Says.Add(new TurnFinished(1, "claude-opus-5-5", new AgentUsage(1000, 100, 0, 0, 0, 0), "tool_use"));
        agents.Says.Add(new ToolCallStarted("t1", "read", default));
        agents.Says.Add(new ToolCallFinished("t1", Ok: true, TimeSpan.FromSeconds(1), "{}", "{}"));
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 100, 0, 0, 0, 0), new AgentUsage(1000, 100, 0, 0, 0, 0)));
        agents.Says.Add(new Compacted("the context was full", "what it left", "where it began", KeptWordForWord: 2, Reduced: 3, SizeBefore: 10, SizeAfter: 4));
        agents.Says.Add(new FallbackStarted(
            FromModel: "claude-opus-5-5", FromProvider: "anthropic", FromClient: "claude-api",
            ToModel: "claude-sonnet-5-5", ToProvider: "anthropic", ToClient: "claude-api",
            Why: "the account is out of credit", How: "the request is sent again", Turn: 1, ThrewAway: false, CreditAsked: false,
            ToEffort: "low"));
        agents.Says.Add(new TurnFinished(2, "claude-sonnet-5-5", new AgentUsage(500, 50, 0, 0, 0, 0), "end_turn"));
        agents.Says.Add(new ToolCallStarted("t2", "read", default));
        agents.Says.Add(new ToolCallFinished("t2", Ok: false, TimeSpan.FromSeconds(1), "{}", "the read failed"));
        agents.Says.Add(new ToolCallStarted("t3", "bash", default));
        agents.Says.Add(new PermissionDenied("bash", "rm -rf /", "never remove outside the tree", AgentPermissionSource.Builtin, "it removes outside the tree"));
        agents.Says.Add(new ToolCallFinished("t3", Ok: false, TimeSpan.FromSeconds(0), "{}", "denied"));
        agents.Says.Add(new UsageReported(new AgentUsage(500, 50, 0, 0, 0, 0), new AgentUsage(1500, 150, 0, 0, 0, 0)));
        var events = new SpendingEvents();

        var result = await Runner(kit, agents).RunAsync(Run(kit, agent: "reader") with { Events = events }, Token);

        Assert.True(result.Passed, result.Error);
        var account = result.Attempt!;
        Assert.Equal(("anthropic", "claude-sonnet-5-5", "low"), (account.Provider, account.Model, account.Effort));
        Assert.Equal(("claude-opus-5-5", "the account is out of credit"), (account.FallbackFrom, account.FallbackReason));

        Assert.Equal(2, account.Turns);
        Assert.Equal([new FlowStepToolUse("bash", 1, 0, Denied: 1), new FlowStepToolUse("read", 2, 1)], account.Tools);
        Assert.Equal(1, account.Compactions);

        // Each turn at the price of the model that served it, copied as the configuration gave it then.
        Assert.Equal(
            [
                ("claude-opus-5-5", (double?)0.015, "2026-10-01", (double?)10.0, (double?)50.0),
                ("claude-sonnet-5-5", (double?)0.0015, "2026-10-01", (double?)2.0, (double?)10.0),
            ],
            events.Turns.Select(turn => (turn.Serving, turn.Usd is { } usd ? Math.Round(usd, 9) : (double?)null, turn.Price!.ReadOn, turn.Price.InputMiss, turn.Price.Output)));
    }

    /// <summary>
    /// A client of the engine's own agent runner whose launch does what a test says: the tests of a run that raises run the
    /// runner itself, which writes how the run ended and then raises what its client did.
    /// </summary>
    private sealed class Launching(Func<IAgentEventSink, CancellationToken, Task<AgentRunResult>> launch) : IAgentClient
    {
        /// <inheritdoc/>
        public string Name => DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.ClientName;

        /// <inheritdoc/>
        public AgentClientCapabilities Capabilities => DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.Descriptor;

        /// <summary>The run launched last, as the engine's own agent runner made it of the step's request; null before one is.</summary>
        public AgentRun? Launched { get; private set; }

        /// <inheritdoc/>
        public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            Launched = run;

            return launch(events, cancellationToken);
        }

        /// <summary>The engine's own agent runner over this client alone.</summary>
        /// <param name="kit">The kit the steps' records are written in.</param>
        /// <param name="clock">What a retry's wait passes by; the system's where a test asks for none.</param>
        public AgentRunner AsRunner(OrchestrationKit kit, TimeProvider? clock = null) => new([this], kit.Harness.FileSystem, kit.Harness.Platform, clock ?? TimeProvider.System);

        /// <summary>What a launch that works a turn says: its session began, and one turn that read a file and asked the graph for a page past the first.</summary>
        /// <param name="events">The launch's sink.</param>
        public static async Task TurnAsync(IAgentEventSink events)
        {
            await events.EmitAsync(new SessionStarted(DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.ClientName, "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", Effort: "high"));
            await events.EmitAsync(new TurnStarted(1));
            await events.EmitAsync(new ToolCallStarted("t1", AgentTools.ViewFile, AgentToolRunner.Harness));
            await events.EmitAsync(new ToolCallFinished("t1", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "the file"));
            await events.EmitAsync(new ToolCallStarted("g1", AgentGraphSupport.ToolName, AgentToolRunner.Harness));
            await events.EmitAsync(new ToolCallFinished("g1", Ok: true, TimeSpan.Zero, """{"op":"find","query":"Plan","page":2}""", "a page", GraphPage: new GraphPageAsk("find", "find Plan", 2)));
            await events.EmitAsync(new TurnFinished(1, "claude-opus-5-5", AgentUsage.None, "tool_use"));
        }
    }

    /// <summary>
    /// An output schema the engine's own agent runner takes, written in the kit's tree in place of the open one
    /// <see cref="ReadyAsync"/> writes: it starts no agent on one no answer could be held to.
    /// </summary>
    private static void HeldToAClosedSchema(OrchestrationKit kit)
        => OrchestrationKit.Write(
            kit.Main,
            Path.Combine(".harness-config", "workflows", "flow", "schemas", "plan.schema.json"),
            """{"type":"object","properties":{"done":{"type":"boolean"}},"required":["done"],"additionalProperties":false}""" + "\n");

    /// <summary>
    /// A prompt that names one skill, and the skill it names written in the kit's tree - beside an output schema the engine's
    /// own agent runner takes (<see cref="HeldToAClosedSchema"/>).
    /// </summary>
    private static string NamingASkill(OrchestrationKit kit)
    {
        HeldToAClosedSchema(kit);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "skills", "planning", "SKILL.md"), "---\ndescription: how to plan\n---\nPlan in steps.\n");

        return "Plan with {skill.planning}.";
    }

    /// <summary>
    /// An attempt whose agent's run raised once it had worked - a stop that left something, its step's time limit and a handoff
    /// past its bound as the stop, a refusal, a defect - answers with what the engine makes of what was raised and, beside it,
    /// what the attempt made as every other ending answers it: the skills its agent was given, its graph's figures, and its own
    /// account - what served it, its turns, its tools, the graph pages it asked for. Red where what an attempt made is put on
    /// the answer only where its run returned one.
    /// </summary>
    /// <param name="raised">What the run raised.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("refusal")]
    [InlineData("defect")]
    public async Task AnAttemptWhoseRunRaised_AnswersWithWhatItMadeBeforeIt(string raised)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        await GraphedTreeAsync(kit);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var client = new Launching(async (events, token) =>
        {
            await Launching.TurnAsync(events);

            if (raised == "stop")
            {
                await stop.CancelAsync();
                throw new StoppedLeavingException(Left, token);
            }

            throw raised == "refusal"
                ? new HarnessException(HarnessExit.CommandFailed, "the kept results could not be read")
                : new InvalidOperationException("the conversation's index was torn");
        });

        var result = await Runner(kit, client.AsRunner(kit), graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(), prompt: prompt), stop.Token);

        Assert.Equal(
            raised switch
            {
                "stop" => (false, HarnessExit.Cancelled, Left, null),
                "refusal" => (false, HarnessExit.CommandFailed, null, "the kept results could not be read"),
                _ => (false, HarnessExit.InternalError, (string?)null, (string?)"the conversation's index was torn"),
            },
            (result.Passed, result.Exit, result.StopLeft, raised == "stop" ? result.BesideTheStop : result.Error));
        Assert.Equal(["planning"], result.Skills.Select(skill => skill.Name));
        Assert.Equal("tools", result.Graph?["mode"]?.GetValue<string>());

        var account = result.Attempt!;
        Assert.Equal(("claude-opus-5-5", "high", (int?)1), (account.Model, account.Effort, account.Turns));
        Assert.Equal([new FlowStepToolUse(AgentGraphSupport.ToolName, 1, 0), new FlowStepToolUse(AgentTools.ViewFile, 1, 0)], account.Tools!.OrderBy(tool => tool.Tool, StringComparer.Ordinal));
        Assert.Equal(new FlowStepGraphPages(1, new FlowStepGraphAsk("find", 1, 2)), account.GraphPages);
    }

    /// <summary>
    /// An attempt given a handoff whose run raised once a launch of it had begun - its time limit or a stop, a refusal, a
    /// defect - spends that handoff, once: the launch's prompt held it, and the attempt after it is told what this one did. And
    /// it says, once, that what plan updates told its work was given to its agent, for the same prompt held it. Red where
    /// either is said only where the run answered (ReasonStepRunner.RunAsync).
    /// </summary>
    /// <param name="raised">What the run raised.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("refusal")]
    [InlineData("defect")]
    public async Task ARunThatRaisedOnceALaunchBegan_SpendsTheHandoffItWasGiven(string raised)
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var client = new Launching(async (events, token) =>
        {
            await Launching.TurnAsync(events);

            if (raised == "stop")
            {
                await stop.CancelAsync();
                throw new OperationCanceledException(token);
            }

            throw raised == "refusal"
                ? new HarnessException(HarnessExit.CommandFailed, "the kept results could not be read")
                : new InvalidOperationException("the conversation's index was torn");
        });
        var spent = new CountingEvents();

        var result = await Runner(kit, client.AsRunner(kit)).RunAsync(
            Run(kit, prompt: prompt, made: new FlowMadeAgent("a9", "claude-opus-5-5"), handoff: "what was left") with { Events = spent, PlanTold = "The plan this work follows was updated." },
            stop.Token);

        Assert.Equal((false, 1, 1), (result.Passed, spent.Taken, spent.PlanTold));
        Assert.Equal(raised switch { "refusal" => HarnessExit.CommandFailed, "stop" => HarnessExit.Cancelled, _ => HarnessExit.InternalError }, result.Exit);
    }

    /// <summary>
    /// An attempt whose run raised before any launch of it began - a stop while it stood at its client's gate - made nothing
    /// and was given nothing, as one whose agent was not started: its answer names no skill, no graph's figures and no
    /// account, and the handoff its attempt was given stands.
    /// </summary>
    [Fact]
    public async Task AnAttemptWhoseRunRaisedBeforeItsAgentBegan_AnswersWithNothingMade()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        await GraphedTreeAsync(kit);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var client = new Launching(async (_, token) =>
        {
            await stop.CancelAsync();
            throw new OperationCanceledException(token);
        });
        var spent = new CountingEvents();

        var result = await Runner(kit, client.AsRunner(kit), graphService: kit.Harness.CodebaseGraph).RunAsync(
            Graphing(kit, Graphed(), prompt: prompt) with { Handoff = "what was left", Events = spent },
            stop.Token);

        // The stop the client raised is what is answered - a stop's own code, in its words, never a defect of the engine's
        // (FlowStepResult.Raised) - and no refusal to start it.
        Assert.Equal((false, HarnessExit.Cancelled, nameof(HarnessException)), (result.Passed, result.Exit, result.Thrown?.Type.Split('.')[^1]));
        Assert.Equal(0, spent.Taken);
        Assert.Empty(result.Skills);
        Assert.Null(result.Graph);
        Assert.Null(result.Attempt);
    }

    /// <summary>
    /// An attempt whose agent worked and failed, its retry unable to start, no move before it, ends as that launch ended and
    /// answers with what it made - the skills its agent was given, its graph's figures, its account - and the handoff it was
    /// given is spent, for the launch that worked held it: never read as an agent that never started. Red where a retry that
    /// cannot start is the step's ending (AgentRunner.OrderedAsync).
    /// </summary>
    [Fact]
    public async Task AnAttemptWhoseRetryCannotStart_AnswersWithWhatItMade_ItsHandoffSpent()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        await GraphedTreeAsync(kit);
        var launches = 0;
        var client = new Launching(async (events, _) =>
        {
            if (++launches > 1)
            {
                return new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing, Model: "claude-opus-5-5", Error: "its program is gone");
            }

            await Launching.TurnAsync(events);

            return new AgentRunResult(AgentRunStatus.Failed, Model: "claude-opus-5-5", Error: "the API failed") { Turns = 1 };
        });
        var spent = new CountingEvents();

        var result = await Runner(kit, client.AsRunner(kit, new JumpingClock()), graphService: kit.Harness.CodebaseGraph).RunAsync(
            Graphing(kit, Graphed(think: "    retries: 1\n    backoffSeconds: 1\n"), prompt: prompt) with { Handoff = "what was left", Events = spent },
            Token);

        Assert.Equal((2, 1, false), (launches, spent.Taken, result.Passed));
        Assert.Contains("the API failed", result.Error, StringComparison.Ordinal);
        Assert.Equal(["planning"], result.Skills.Select(skill => skill.Name));
        Assert.Equal("tools", result.Graph?["mode"]?.GetValue<string>());
        Assert.Equal(("claude-opus-5-5", (int?)1), (result.Attempt!.Model, result.Attempt.Turns));
    }

    /// <summary>
    /// An attempt whose client moved, inside its launch, to an entry its provider does not serve made what its launch made:
    /// the handoff and the plan updates it was given are spent, and its answer carries its skills, its graph's figures and
    /// its account, on the model that worked. Red where an entry not served takes the launch's beginning back
    /// (AgentRunSpend.EmitAsync).
    /// </summary>
    [Fact]
    public async Task AnAttemptWhoseClientMovedToAnEntryNotServed_AnswersWithWhatItMade_ItsHandoffSpent()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        await GraphedTreeAsync(kit);
        var client = new Launching(async (events, _) =>
        {
            const string Client = DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.ClientName;
            await Launching.TurnAsync(events);
            await events.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", Client, "claude-fable-5-1", "anthropic", Client, "limit", AgentFallback.SentAgain, 1, ThrewAway: false, CreditAsked: false));
            await events.EmitAsync(new FallbackPassedOver("claude-fable-5-1", "the model is not given this organization", Unserved: true));

            return new AgentRunResult(AgentRunStatus.Failed, Model: "claude-opus-5-5", Error: "the API failed") { Turns = 1 };
        });
        var spent = new CountingEvents();

        var result = await Runner(kit, client.AsRunner(kit), graphService: kit.Harness.CodebaseGraph).RunAsync(
            Graphing(kit, Graphed(think: "    retries: 0\n"), prompt: prompt) with { Handoff = "what was left", PlanTold = "The plan this work follows was updated.", Events = spent },
            Token);

        Assert.Equal((false, 1, 1), (result.Passed, spent.Taken, spent.PlanTold));
        Assert.Equal(["planning"], result.Skills.Select(skill => skill.Name));
        Assert.Equal("tools", result.Graph?["mode"]?.GetValue<string>());
        Assert.Equal(("claude-opus-5-5", (int?)1, (string?)null), (result.Attempt!.Model, result.Attempt.Turns, result.Attempt.FallbackFrom));
    }

    /// <summary>
    /// A run that ended before any launch of it began - paused while it stood at its client's gate - made nothing and was
    /// given nothing, whatever its result's status: its answer names no skill and no account, and the handoff its attempt was
    /// given stands for the attempt after it, which no launch was told. Red where the result's status says whether the agent
    /// began (ReasonStepRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task ARunEndedBeforeAnyLaunchBegan_MadeNothing_AndLeavesItsHandoffStanding()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.Begins = false;
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.HandedOff, Handoff: new AgentHandoff(WhyNone: "the run paused before its launch began"));
        var spent = new CountingEvents();

        var result = await Runner(kit, agents).RunAsync(
            Run(kit, prompt: NamingASkill(kit), made: new FlowMadeAgent("a9", "claude-opus-5-5"), handoff: "what was left") with { Events = spent },
            Token);

        Assert.Equal((1, 0), (agents.Asked.Count, spent.Taken));
        Assert.Empty(result.Skills);
        Assert.Null(result.Attempt);
    }

    /// <summary>
    /// A run says the prompt that holds what plan updates told its work was given to its agent once a launch of it began,
    /// and only then: one that ended before any launch began - paused at its client's gate - never says it, for no prompt
    /// was sent, and the engine records no telling in a prompt of it. Red where the run says it whether or not a launch
    /// began, or never says it (ReasonStepRunner.RunAsync).
    /// </summary>
    /// <param name="begins">Whether the run's launch begins.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunSaysItsPromptsPlanUpdatesWereGiven_OnlyOnceALaunchOfItBegan(bool begins)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.Begins = begins;
        var told = new CountingEvents();

        _ = await Runner(kit, agents).RunAsync(Run(kit, made: new FlowMadeAgent("a9", "claude-opus-5-5")) with { Events = told, PlanTold = "The plan this work follows was updated." }, Token);

        Assert.Equal((1, begins ? 1 : 0, 0), (agents.Asked.Count, told.PlanTold, told.Taken));
    }

    /// <summary>
    /// A launch whose session opened on a model its provider served no answer of never started, and its run's end says so:
    /// the attempt made nothing, and the handoff it was given stands, for nothing read it. Red where a session opened is
    /// taken for a launch that began whatever the run's end says (AgentRunSpend.Began).
    /// </summary>
    [Fact]
    public async Task ARunWhoseProviderServedItsModelNoAnswer_MadeNothing_AndLeavesItsHandoffStanding()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        var client = new Launching(async (events, _) =>
        {
            await events.EmitAsync(new SessionStarted(DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.ClientName, "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic"));

            return new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, Model: "claude-opus-5-5", Error: "the account is not served the model");
        });
        var spent = new CountingEvents();

        var result = await Runner(kit, client.AsRunner(kit)).RunAsync(
            Run(kit, prompt: prompt, made: new FlowMadeAgent("a9", "claude-opus-5-5"), handoff: "what was left") with { Events = spent },
            Token);

        Assert.Equal((false, HarnessExit.Refused, 0), (result.Passed, result.Exit, spent.Taken));
        Assert.Empty(result.Skills);
        Assert.Null(result.Attempt);
    }

    /// <summary>
    /// The file system, but for the stream of the step at <paramref name="directory"/>, which <paramref name="remake"/> makes
    /// again once, at the moment <paramref name="when"/> names after the test arms it: as the next opening of the stream to
    /// read is disposed, or as the stream's id is asked the second time, once the file beside <paramref name="record"/> that
    /// says where its whole parts end is read - the reading of the copy against the stream and the reading from the copy's
    /// end, of an answer nothing kept stands for (<c>AgentContinuation.Found</c>, <c>SinceCopied</c>); or as that file is
    /// written - after an answer's part, before the copy's tail, so the stream's next opening is of the stream made again.
    /// </summary>
    private sealed class StreamRemade(DssHarness.Core.FileSystem.IFileSystem inner, string directory, string record, string when, Action remake) : PassThroughFileSystem(inner)
    {
        /// <summary>The stream made again as the next opening of it to read, once the record's end is read, is disposed.</summary>
        public const string AsTheReadEnds = "asTheReadEnds";

        /// <summary>The stream made again as its id is asked the second time once the record's end is read, before that ask reads it.</summary>
        public const string AsItsIdIsAskedAgain = "asItsIdIsAskedAgain";

        /// <summary>The stream made again as the record's end is written: any opening of it after that is of the stream made again.</summary>
        public const string AsThePartsEndIsWritten = "asThePartsEndIsWritten";

        private readonly Lock _lock = new();
        private readonly string _stream = Path.GetFullPath(Path.Combine(directory, StoredStream.FileName));
        private readonly string _id = Path.GetFullPath(Path.Combine(directory, StoredStream.LogIdFileName));
        private readonly string _end = Path.GetFullPath(AgentContinuation.EndFileOf(record));
        private bool _armed;
        private bool _ready;
        private int _asked;

        /// <summary>Whether the stream was made again.</summary>
        public bool Remade { get; private set; }

        /// <summary>Lets the next answer make the stream again, at the moment this file system names.</summary>
        public void Arm()
        {
            lock (_lock)
            {
                _armed = true;
            }
        }

        public override Stream OpenRead(string path)
        {
            lock (_lock)
            {
                if (_armed && !Remade && when != AsThePartsEndIsWritten && Is(path, _end))
                {
                    _ready = true;
                }
                else if (_ready && when == AsItsIdIsAskedAgain && Is(path, _id) && ++_asked == 2)
                {
                    Made();
                }
                else if (_ready && when == AsTheReadEnds && Is(path, _stream))
                {
                    _ready = false;
                    return new Disposed(base.OpenRead(path), () =>
                    {
                        lock (_lock)
                        {
                            Made();
                        }
                    });
                }
            }

            return base.OpenRead(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            base.WriteAtomic(path, write, cancellationToken);

            lock (_lock)
            {
                if (_armed && !Remade && when == AsThePartsEndIsWritten && Is(path, _end))
                {
                    Made();
                }
            }
        }

        /// <summary>Whether <paramref name="path"/> is the file at <paramref name="place"/>, a full path.</summary>
        private static bool Is(string path, string place) => string.Equals(Path.GetFullPath(path), place, StringComparison.Ordinal);

        /// <summary>Makes the stream again, once, under the lock the caller holds.</summary>
        private void Made()
        {
            remake();
            Remade = true;
            _ready = false;
        }

        /// <summary>A file opened to read, which does <paramref name="then"/> once it is disposed.</summary>
        private sealed class Disposed(Stream opened, Action then) : Stream
        {
            public override bool CanRead => opened.CanRead;

            public override bool CanSeek => opened.CanSeek;

            public override bool CanWrite => false;

            public override long Length => opened.Length;

            public override long Position { get => opened.Position; set => opened.Position = value; }

            public override int Read(byte[] buffer, int offset, int count) => opened.Read(buffer, offset, count);

            public override int Read(Span<byte> buffer) => opened.Read(buffer);

            public override long Seek(long offset, SeekOrigin origin) => opened.Seek(offset, origin);

            public override void Flush()
            {
            }

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    opened.Dispose();
                    then();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>The file system, but for one record whose write raises <paramref name="raised"/>: a place no walk can see past, or a defect.</summary>
    private sealed class UntoldRecord(DssHarness.Core.FileSystem.IFileSystem inner, string record, Exception raised) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Path.GetFileName(path) == record)
            {
                throw raised;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A place the walk could not see past, met as the step's graph's records are written once its agent's run has ended, ends
    /// the step 13 naming it - and, where the run had raised a refusal of its own, is said beside that refusal, neither hiding
    /// the other. What the attempt made stays on the answer either way.
    /// </summary>
    /// <param name="refused">Whether the agent's run raised a refusal, and did not end well.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlaceMetAsTheStepsGraphEnds_HidesNothingTheRunRaised_NorWhatTheAttemptMade(bool refused)
    {
        const string Refusal = "the kept results could not be read";
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var prompt = NamingASkill(kit);
        await GraphedTreeAsync(kit);
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(Path.Combine(kit.Main, "locked", "x"), Path.Combine(kit.Main, "locked"), "is a directory this process may not look in");
        var place = KnownCauses.Refusal(untold).Message;
        var client = new Launching(async (events, _) =>
        {
            await Launching.TurnAsync(events);

            return refused ? throw new HarnessException(HarnessExit.CommandFailed, Refusal) : new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: "claude-opus-5-5");
        });

        var result = await Runner(
            kit,
            client.AsRunner(kit),
            graphService: kit.Harness.CodebaseGraph,
            store: new OrchestrationStore(new UntoldRecord(kit.Harness.FileSystem, OrchestratorLayout.StepWorkingSetFileName, untold), kit.Harness.Output))
            .RunAsync(Graphing(kit, Graphed(), prompt: prompt), Token);

        // A place met beside what the run raised ends them refused, both said (KnownCauses.BesideFailure).
        Assert.Equal(
            (false, HarnessExit.Refused, refused ? KnownCauses.Then(Refusal, place) : place),
            (result.Passed, result.Exit, result.Error));
        Assert.Equal(["planning"], result.Skills.Select(skill => skill.Name));
        Assert.Equal(1, result.Attempt?.Turns);
    }

    /// <summary>
    /// A place met as the step's graph's records are written hides nothing of how the agent's run ended where the run answered
    /// and did not end well: the ending keeps its own code, its words and what its stop left said first, and the place after
    /// them - in a stop's answer kept apart too, for the end that replaces its words to say once - and so a limit's question, the
    /// agent's own and a pause of the run's stand, saying it, each said whole by an end that takes its place. Red where a place
    /// met after the run ends the step in the run's place (ReasonStepRunner.MetAfter), or an end that takes the answer's place
    /// drops what it asked or paused for (FlowStepResult.EndedIn).
    /// </summary>
    /// <param name="status">How the agent's run ended.</param>
    [Theory]
    [InlineData(AgentRunStatus.Cancelled)]
    [InlineData(AgentRunStatus.Failed)]
    [InlineData(AgentRunStatus.MaxTurns)]
    [InlineData(AgentRunStatus.RateLimited)]
    [InlineData(AgentRunStatus.Asked)]
    public async Task APlaceMetAsTheStepsGraphEnds_IsSaidBesideHowTheRunEnded_NeverInItsPlace(AgentRunStatus status)
    {
        const string Why = "its account said so";
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        HeldToAClosedSchema(kit);
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(Path.Combine(kit.Main, "locked", "x"), Path.Combine(kit.Main, "locked"), "is a directory this process may not look in");
        var place = KnownCauses.Refusal(untold).Message;
        var left = status == AgentRunStatus.Cancelled ? Left : null;
        var own = StoppedLeavingException.Told(Why, left);
        var client = new Launching(async (events, _) =>
        {
            await Launching.TurnAsync(events);

            return new AgentRunResult(status, Model: "claude-opus-5-5", Error: status == AgentRunStatus.Asked ? null : own)
            {
                StopLeft = left,
                Questions = status == AgentRunStatus.Asked ? [new AgentQuestion("which way?", "two ways stand", "the map", "the route", ["left", "right"], "left", "it is shorter")] : [],
                Limit = status == AgentRunStatus.RateLimited ? new AgentAccountLimit(BalanceSpent: true) : null,
            };
        });

        var result = await Runner(
            kit,
            client.AsRunner(kit),
            graphService: kit.Harness.CodebaseGraph,
            store: new OrchestrationStore(new UntoldRecord(kit.Harness.FileSystem, OrchestratorLayout.StepWorkingSetFileName, untold), kit.Harness.Output))
            .RunAsync(Graphing(kit, Graphed(think: "    retries: 0\n")), Token);

        var both = KnownCauses.Then(own, place);
        Assert.Equal(
            status switch
            {
                AgentRunStatus.Cancelled => (HarnessExit.Incomplete, both, null, null, null, true),
                AgentRunStatus.Failed => (HarnessExit.CommandFailed, both, null, null, null, false),
                AgentRunStatus.MaxTurns => (HarnessExit.CommandFailed, null, "turns", both, null, false),
                AgentRunStatus.Asked => (HarnessExit.Incomplete, null, null, null, null, false),
                _ => (HarnessExit.Incomplete, (string?)null, (string?)null, (string?)null, (string?)both, false),
            },
            (result.Exit, result.Error, result.Limit, result.LimitDetail, result.Pauses, result.AnswersTheStop));
        Assert.Equal((false, left), (result.Passed, result.StopLeft));
        Assert.Equal(status == AgentRunStatus.Asked, result.Asked is { AgentQuestions: [{ Question: "which way?" }] } asked && asked.Problem.EndsWith(KnownCauses.ThenMet(place), StringComparison.Ordinal));
        Assert.Equal(
            status switch
            {
                AgentRunStatus.Cancelled => KnownCauses.Then(StoppedLeavingException.Told("the step was stopped", Left), place),
                AgentRunStatus.MaxTurns => KnownCauses.Then("the step was stopped", KnownCauses.Then($"reached its turns ({Why})", place)),
                AgentRunStatus.Asked => KnownCauses.Then("the step was stopped", result.Asked!.Problem),
                _ => KnownCauses.Then("the step was stopped", both),
            },
            result.EndedByTheStop("the step was stopped"));
        Assert.Equal(1, result.Attempt?.Turns);
    }

    /// <summary>
    /// What keeps a reason step's agent from beginning is told the run while it lasts: its codebase graph taken up to the tree, then
    /// what its launch waits for at its client's gate, each over as it is said to be. Red where a step stands with nothing said.
    /// </summary>
    [Fact]
    public async Task WhatKeepsAnAgentFromBeginning_IsToldTheRun_WhileItLasts()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var agents = new Agents();
        agents.Answer = asked =>
        {
            asked.WaitsFor!("a place");
            asked.WaitsFor(null);
            return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done");
        };
        var events = new CountingEvents();

        _ = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed()) with { Events = events }, Token);

        Assert.Equal([[FlowWaits.CodebaseGraph], [], [FlowWaits.Launch("a place")], []], events.Holds);
    }

    /// <summary>
    /// A defect met as the step's graph's records are written ends the step as the defect does, its record kept, whatever its
    /// agent's run came to - what the run said first, and what its stop left carried on. Red where a defect is said beside an
    /// ending as a place is, or hides it (ReasonStepRunner.MetAfter).
    /// </summary>
    [Fact]
    public async Task ADefectMetAsTheStepsGraphEnds_EndsTheStep_WithTheRunsWordsFirst()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        HeldToAClosedSchema(kit);
        var own = StoppedLeavingException.Told("the turn was cut", Left);
        var client = new Launching(async (events, _) =>
        {
            await Launching.TurnAsync(events);

            return new AgentRunResult(AgentRunStatus.Cancelled, Model: "claude-opus-5-5", Error: own) { StopLeft = Left };
        });

        var result = await Runner(
            kit,
            client.AsRunner(kit),
            graphService: kit.Harness.CodebaseGraph,
            store: new OrchestrationStore(new UntoldRecord(kit.Harness.FileSystem, OrchestratorLayout.StepWorkingSetFileName, new FormatException("the record's own writer broke")), kit.Harness.Output))
            .RunAsync(Graphing(kit, Graphed()), Token);

        Assert.Equal(
            (false, HarnessExit.InternalError, KnownCauses.Then(own, "the record's own writer broke"), Left),
            (result.Passed, result.Exit, result.Error, result.StopLeft));
        Assert.NotNull(result.Thrown);
        Assert.Equal(
            KnownCauses.Then(StoppedLeavingException.Told("the step was stopped", Left), "the record's own writer broke"),
            result.EndedByTheStop("the step was stopped"));
    }

    /// <summary>
    /// A red build's digests handed the way a run hands them - the build's output taken by the engine's own coordinator, the
    /// prompt filled with its <c>red</c>, the step run by the engine's runners, reason step runner and agent runner - and read
    /// as the conversation reads them: read_result, of the runtime a client opens over the run it is launched with, given the
    /// id an entry of the prompt carries and the item a row of its root names. A leg whose log is here gives the item whole
    /// and the lines it was read from; one whose log is gone, the item and that the log is there no more, by the path this step is told places by; and where the ledger is
    /// torn, neither keeps a digest, the prompt says why of each, and the log that is here is still read by its id. Two legs
    /// of one ledger read it once. Red where any of the hands between the build and the conversation loses the id, the digest
    /// or the log, or the ledger is read once an entry (ReasonStepRunner's LedgersOf).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARedBuildsDigests_AreReadByItem_FromTheConversationTheRunHandsThemTo(bool torn)
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        HeldToAClosedSchema(kit);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "prompts", "plan.md"), "{build.red}");
        var digest = ResultDigest.Of(
            [
                new Diagnostic("gcc", "error", null, "first", "a.c", 1, Log: (1, 1)),
                new Diagnostic("gcc", "error", null, "second", "b.c", 2, Log: (401, 402)),
            ],
            [],
            []);
        var build = new RedBuild(kit, digest, torn);
        var counted = new LedgerReads(kit.Harness.FileSystem);
        using var fetch = new DssHarness.Core.Web.HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var answers = new Dictionary<string, (string Id, string Item, string Page)>(StringComparer.Ordinal);
        Launching client = null!;
        client = new Launching(async (events, token) =>
        {
            await Launching.TurnAsync(events);

            var host = new AgentToolHost(kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, new DssHarness.Core.Execution.PhaseRunner(kit.Harness.ProcessRunner, kit.Harness.FileSystem, kit.Harness.Output), kit.Harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System);

            // Read by its records alone: the run's web search is no part of the row, and its host is given none.
            using var runtime = host.Open(client.Launched! with { WebSearch = null }, new RecordedEvents());

            foreach (var entry in JsonNode.Parse(client.Launched!.UserPrompt.Split("\n\n")[0])!.AsArray())
            {
                var leg = entry!["leg"]!.GetValue<string>();
                var id = (entry["read"] ?? entry["log"])!.GetValue<string>();
                var item = entry["digest"]!["items"]![0]!["id"]!.GetValue<string>();

                async Task<string> ReadAsync(string call, JsonObject input)
                    => (await runtime.RunAsync(new AgentToolCallRequest($"{leg}-{call}", AgentTools.ReadResult, input.ToJsonString()), token)).Text;

                answers[leg] = (id, await ReadAsync("item", new JsonObject { ["id"] = id, ["item"] = item }), await ReadAsync("page", new JsonObject { ["id"] = id }));
            }

            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: "{\"done\":true}", Model: "claude-opus-5-5");
        });
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            "name: flow\nsteps:\n  - name: build\n    type: build\n  - name: think\n    type: reason\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n    dependsOn: [build]\n");
        var coordinator = TestAdvice.Coordinator(
            definition,
            new FlowStepRunners([build, Runner(kit, client.AsRunner(kit), fileSystem: counted)], kit.Harness.GraphSyncs),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["think"] = "claude-opus-5-5" },
            workflowFile: (owner, named) => File.ReadAllText(Path.Combine(kit.Main, ".harness-config", "workflows", "flow", named)));

        var end = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.True(end.Status == FlowRunStatus.Done, coordinator.Instances["think"].Error ?? coordinator.Instances["build"].Error ?? end.Status.ToString());
        Assert.Equal(["here", "gone"], answers.Keys);
        Assert.All(answers, leg => Assert.Equal(KeptResults.EntryId(build.Instance!, leg.Key), leg.Value.Id));
        Assert.Equal(1, counted.Reads);

        var second = digest.Item("d2")!.ToJsonString(DssHarness.Core.Agents.AgentEnvelope.Written);
        static string NoDigest(string id) => $"'{id}' keeps no digest in this conversation: an item is read by the id a red entry gives, its read, or its log where that is an id";

        Assert.Equal(
            torn ? NoDigest(answers["here"].Id)
                : $"{second}\n{DssHarness.Core.Pages.TextPages.Numbered(401, "line 401")}\n{DssHarness.Core.Pages.TextPages.Numbered(402, "line 402")}",
            answers["here"].Item);
        Assert.Equal(
            torn ? NoDigest(answers["gone"].Id) : $"{second}\nnot every line it was read from is given: '{build.LogOf("gone")}' is there no more",
            answers["gone"].Item);
        Assert.Contains("line 1\nline 2\n", answers["here"].Page, StringComparison.Ordinal);

        if (torn)
        {
            Assert.Equal($"the result of '{answers["gone"].Id}' does not read: '{build.LogOf("gone")}' is there no more", answers["gone"].Page);
            Assert.Contains($"\n\nNo item of the digest '{answers["here"].Id}' names can be given: its step's ledger does not read: ", client.Launched!.UserPrompt, StringComparison.Ordinal);
            Assert.Contains($"\nNo item of the digest '{answers["gone"].Id}' names can be given: its step's ledger does not read: ", client.Launched.UserPrompt, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A log a step's policy keeps it from is in none of its prompt, by the run's own hands - the build's output taken by the
    /// engine's coordinator, the prompt filled with it, the step run by the reason step runner: a long log's entry, which its
    /// maker gave the root with the log's path, and a short one's, which it gave the whole log alone, each say no log, hold
    /// the last lines the ledger keeps with the root, and give the id its items are read by - whether the prompt reads the
    /// entries whole, members of one alone, or what a use's input was filled with, one use inside another: the entries in a
    /// text, the lines and the path alone, as a value and in a text, and the output a use hands out of them - and no line of
    /// either log but its last ones. A step of the same prompts whose policy allows the logs is told each, the short one
    /// whole: by its path one that reads files, whose roots hold it, and by the entry's id one that reads none. A step that runs again, whose prompt reads the entries
    /// as a value and whose resume prompt reads them in a text, is told them alike in the one it is sent. Red where a prompt goes
    /// to an agent as the engine filled it (RedHands.Told), where a short log's lines stand with no log (LegRedEntry.Say), where
    /// a log is named by another id than its entry's (RedHands.NamedOf), or where a value carried on says nothing of where it
    /// came from (FlowCoordinator's OriginOf, FlowOriginsTold).
    /// </summary>
    [Fact]
    public async Task ALogTheStepsPolicyKeepsItFrom_IsInNoPromptTheRunFills_NeitherItsPathNorItsText()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "blind.md"), "---\nname: blind\ndescription: reads no file\ncapabilities: [web]\n---\nYou read no file.\n");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "deep", "schemas", "plan.schema.json"), "{\"type\":\"object\"}\n");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        var build = new LoggedBuild(kit, digest);
        var step = """
              - name: @NAME@
                type: reason
                prompt: prompts/@PROMPT@.md
                outputs: schemas/plan.schema.json
                dependsOn: [@AFTER@]

            """;
        static string Denied(string named) => named + "    restrictions: [\"Read(**/*.build.log)\"]\n";
        string Step(string name, string prompt, string after) => step.Replace("@NAME@", name, StringComparison.Ordinal).Replace("@PROMPT@", prompt, StringComparison.Ordinal).Replace("@AFTER@", after, StringComparison.Ordinal);
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse(
                "workflows/flow/flow.yml",
                "name: flow\nsteps:\n  - name: build\n    type: build\n"
                    + Step("allowed", "whole", "build")
                    + Denied(Step("whole", "whole", "allowed"))
                    + Denied(Step("parts", "parts", "whole"))
                    + """
                      - name: piped
                        use: ./pipe/pipe.yml
                        dependsOn: [parts]
                        with:
                          said: "What is red: {build.red}"
                          lines: build.red[1].tail
                          path: build.red[1].log
                          saidLines: "It printed: {build.red[1].tail}"
                          saidPath: "Its log: {build.red[1].log}"
                          either: build.red[1].log ?? {build.red[1].detail}
                          reds: build.red

                    """
                    + Denied(Step("declared", "declared", "piped"))
                    + Step("blind", "whole", "declared") + "    agent: blind\n"),
            "flow",
            path => path switch
            {
                "flow/pipe/pipe.yml" => Inputs("pipe", "deep.lines") + """
                    steps:
                      - name: deep
                        use: ../deep/deep.yml
                        with:
                          said: "{input.said}"
                          lines: input.lines
                          path: input.path
                          saidLines: "{input.saidLines}"
                          saidPath: "{input.saidPath}"
                          either: input.either
                          reds: input.reds

                    """,
                "flow/deep/deep.yml" => Inputs("deep", "input.lines") + "steps:\n" + Denied(Step("text", "text", string.Empty)) + Denied(Step("again", "first", "text")) + "    resumePrompt: prompts/again.md\n",
                _ => null,
            });

        static string Inputs(string name, string lines)
            => $"name: {name}\ninputs:\n{string.Concat(new[] { ("said", "text"), ("lines", "value"), ("path", "value"), ("saidLines", "text"), ("saidPath", "text"), ("either", "value"), ("reds", "value") }.Select(input => $"  - name: {input.Item1}\n    kind: {input.Item2}\n"))}outputs:\n  - name: lines\n    from: {lines}\n";
        Assert.Empty(problems);
        var coordinator = TestAdvice.Coordinator(
            definition,
            new FlowStepRunners([build, new RunsAgain(Runner(kit, agents))], kit.Harness.GraphSyncs),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new[] { "allowed", "whole", "parts", "piped.deep.text", "piped.deep.again", "declared", "blind" }.ToDictionary(named => named, _ => "claude-opus-5-5", StringComparer.Ordinal),
            workflowFile: (_, named) => named switch
            {
                "prompts/whole.md" => "{build.red}",
                "prompts/parts.md" => "{build.red[0].log} | {build.red[0].digest} | {build.red[1].tail} | {build.red[1]}",
                "prompts/text.md" => "{input.said} | {input.lines} | {input.path} | {input.saidLines} | {input.saidPath} | {input.either}",
                "prompts/declared.md" => "{piped.lines}",
                "prompts/first.md" => "{input.reds}",
                "prompts/again.md" => "Again: {input.said}",
                _ => throw new ArgumentException(named),
            });

        var end = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.True(end.Status == FlowRunStatus.Done, string.Join("; ", coordinator.Instances.Values.Select(instance => instance.Error).OfType<string>()));
        Assert.Equal(7, agents.Asked.Count);

        var prompts = agents.Asked.Select(asked => asked.Prompt).ToArray();
        var (longId, shortId) = (KeptResults.EntryId(build.Instance!, "long"), KeptResults.EntryId(build.Instance!, "short"));
        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!.ToJsonString(AgentEnvelope.Written);

        // The long one's id stands where its maker wrote it, beside the root it handed; the short one's, handed no root, after all it was made of.
        string Told(string leg, string rest)
            => $$"""{"leg":"{{leg}}","verdict":"failed","phase":"build","detail":"the build failed","tail":["{{leg}} ends"],"digest":{{root}},"log":null,{{rest}}}""";
        var toldShort = Told("short", $"\"failedUnits\":null,\"read\":\"{shortId}\"");
        var whole = $"[{Told("long", $"\"read\":\"{longId}\",\"failedUnits\":null")},{toldShort}]";

        // Those the logs are kept from nothing of: the long one's root and the short one's log whole, each log by its path to the
        // step that reads files, the id its items are read by beside the root, and by the entry's id to the one that reads none.
        static string Spelt(string log) => JsonValue.Create(log).ToJsonString(AgentEnvelope.Written);
        string Allowed(string longLog, string shortLog, string read)
            => $$"""[{"leg":"long","verdict":"failed","phase":"build","detail":"the build failed","tail":[],"digest":{{root}},"log":{{longLog}}{{read}},"failedUnits":null},{"leg":"short","verdict":"failed","phase":"build","detail":"the build failed","tail":["short begins","a.c:3: error: no x","short ends"],"digest":null,"log":{{shortLog}},"failedUnits":null}]""";

        Assert.Equal(Allowed(Spelt(build.LogOf("long")), Spelt(build.LogOf("short")), $",\"read\":\"{longId}\""), prompts[0]);
        Assert.Equal(Allowed($"\"{longId}\"", $"\"{shortId}\"", string.Empty), prompts[6]);

        Assert.Equal(whole, prompts[1].Split("\n\n")[0]);
        Assert.Equal($"null | {root} | [\"short ends\"] | {toldShort}", prompts[2].Split("\n\n")[0]);
        Assert.Equal($"What is red: {whole} | [\"short ends\"] | null | It printed: [\"short ends\"] | Its log: null | the build failed", prompts[3].Split("\n\n")[0]);
        Assert.Equal("[\"short ends\"]", prompts[5].Split("\n\n")[0]);
        Assert.Equal($"Again: What is red: {whole}", prompts[4].Split("\n\n")[0]);
        Assert.All(prompts[1..6], prompt =>
        {
            Assert.DoesNotContain("build.log", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("begins", prompt, StringComparison.Ordinal);
        });

        // Each id gives its digest's items, and no page of the log.
        var results = KeptResults.Of(kit.Harness.FileSystem, agents.Asked[1].RecordDirectory!);

        foreach (var id in new[] { longId, shortId })
        {
            Assert.Null(results.DigestOf(id)!.Value.Log);
            Assert.Equal(digest.Item("d1")!.ToJsonString(), results.DigestOf(id)!.Value.Digest.Item("d1")!.ToJsonString());
        }
    }

    /// <summary>
    /// A prompt that reads one fact of a red step is told of none of its entries: nothing follows its words and nobody is warned,
    /// though the step's ledger is gone. One that reads the lines of an entry that handed its whole log, kept from it, and whose
    /// records give it no more, holds no line and is told why once. Red where what a name read is taken for what the prompt hands
    /// (RedHands.Told), or an entry's lines stand where nothing gives its last ones (LegRedEntry.Withheld).
    /// </summary>
    [Fact]
    public async Task APromptThatReadsAFactOfARedStep_IsToldOfNoEntry_AndOneThatReadsItsLinesIsToldWhyNoneIsGiven()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var build = new LoggedBuild(kit, ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []), ledger: false);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: build
              - name: fact
                type: reason
                prompt: prompts/fact.md
                outputs: schemas/plan.schema.json
                dependsOn: [build]
                restrictions: ["Read(**/*.build.log)"]
              - name: lines
                type: reason
                prompt: prompts/lines.md
                outputs: schemas/plan.schema.json
                dependsOn: [fact]
                restrictions: ["Read(**/*.build.log)"]
            """);
        var coordinator = TestAdvice.Coordinator(
            definition,
            new FlowStepRunners([build, Runner(kit, agents)], kit.Harness.GraphSyncs),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["fact"] = "claude-opus-5-5", ["lines"] = "claude-opus-5-5" },
            workflowFile: (_, named) => named == "prompts/fact.md" ? "Passed: {build.passed}; {build.red[1].detail}." : "{build.red[1].tail}");

        var end = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.True(end.Status == FlowRunStatus.Done, string.Join("; ", coordinator.Instances.Values.Select(instance => instance.Error).OfType<string>()));
        Assert.Equal(
            ["Passed: false; the build failed.", "[]\n\nWhat leg 'short' printed cannot be given: its step's ledger is there no more."],
            agents.Asked.Select(asked => asked.Prompt));

        var said = kit.Harness.StandardError.ToString();

        Assert.DoesNotContain("'fact'", said, StringComparison.Ordinal);
        Assert.Contains("reason: WARN - 'lines': What leg 'short' printed cannot be given: its step's ledger is there no more.", said, StringComparison.Ordinal);
        Assert.All(new[] { "long", "short" }, leg => Assert.Null(KeptResults.Of(kit.Harness.FileSystem, agents.Asked[0].RecordDirectory!).DigestOf(KeptResults.EntryId(build.Instance!, leg))));
    }

    /// <summary>
    /// A prompt file changed after the check that reads, on the side of a ?? its fill passes over, a text of a name the workflow
    /// declares none of - the work item before it there, though one the step's policy keeps from its red entry's log - is
    /// refused where it is filled (12), from what it reads, and no agent is asked: never left for the runner's second fill to
    /// tell as null. Red where the fill refuses only the shapes of the run's own and of a text (FlowRefusedReads.Checked), and
    /// the undeclared text is read where the run comes to it.
    /// </summary>
    [Fact]
    public async Task APromptReadingAnUndeclaredTextPastAKeptOutItem_IsRefusedWhereItIsFilled()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var build = new LoggedBuild(kit, ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2)), new Diagnostic("gcc", "error", null, "no y", "a.c", 3, Log: (2, 2))], [], []));
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: build
                    type: build
                  - name: each
                    forEach: build.red[0].digest.items
                    dependsOn: [build]
                    steps:
                      - name: asks
                        type: reason
                        prompt: prompts/asks.md
                        outputs: schemas/plan.schema.json
                        restrictions: ["Read(**/*.build.log)"]
                """),
            "flow",
            _ => null);
        Assert.Empty(problems);
        var coordinator = TestAdvice.Coordinator(
            definition,
            new FlowStepRunners([build, Runner(kit, agents)], kit.Harness.GraphSyncs),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["each.asks"] = "claude-opus-5-5" },
            workflowFile: (_, _) => "One: {item ?? text.nope}.");

        _ = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        var asks = coordinator.Instances["each[0].asks"];

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'prompt' of 'each[0].asks': '{item ?? text.nope}': the workflow 'flow' declares no text 'nope'"),
            (asks.State, asks.Exit, asks.Error));
        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// A work item cut from a red entry whose log the step's policy keeps it from is told as null, and so is what an operator
    /// makes of it, in the step's own prompt and in an input a use was filled with, a value and a text alike: the step runs, and
    /// each is said why once after the prompt's words and as the step's warning - never a defect of the engine's. Red where an
    /// operator's refusal of a told value is raised (FlowOriginsTold.Of), or no reason is said (RedHands.Told, the runner's
    /// Untold).
    /// </summary>
    [Fact]
    public async Task AWorkItemOfADeniedLog_IsToldAsNull_AndSoIsWhatAnOperatorMakesOfIt_WithWhyOnce()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "pipe", "schemas", "plan.schema.json"), "{\"type\":\"object\"}\n");
        var build = new LoggedBuild(kit, ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2)), new Diagnostic("gcc", "error", null, "no y", "a.c", 3, Log: (2, 2))], [], []));
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: build
                    type: build
                  - name: each
                    forEach: build.red[0].digest.items
                    dependsOn: [build]
                    steps:
                      - name: asks
                        type: reason
                        prompt: prompts/asks.md
                        outputs: schemas/plan.schema.json
                        restrictions: ["Read(**/*.build.log)"]
                      - name: piped
                        use: ./pipe/pipe.yml
                        dependsOn: [asks]
                        with:
                          of: item
                          said: "so {item.id == 'd1'}"
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: of
                    kind: value
                  - name: said
                    kind: text
                steps:
                  - name: inner
                    type: reason
                    prompt: prompts/inner.md
                    outputs: schemas/plan.schema.json
                    restrictions: ["Read(**/*.build.log)"]
                """);
        Assert.Empty(problems);
        var coordinator = TestAdvice.Coordinator(
            definition,
            new FlowStepRunners([build, Runner(kit, agents)], kit.Harness.GraphSyncs),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new[] { "each.asks", "each.piped.inner" }.ToDictionary(named => named, _ => "claude-opus-5-5", StringComparer.Ordinal),
            workflowFile: (_, named) => named == "prompts/asks.md" ? "One: {item.id == 'd1'}." : "{input.of.id == 'd1'}, {input.said}");

        var end = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.True(end.Status == FlowRunStatus.Done, string.Join("; ", coordinator.Instances.Values.Select(instance => instance.Error).OfType<string>()));

        const string Item = "The work item is told as null, for this step's policy keeps it from a log the item was read of.";
        static string Refused(string read) => $"'{{{read} == 'd1'}}' is told as null, for this step is not told all it reads: '{read}' is nothing, and a comparison compares two scalars, or null.";

        Assert.Equal(
            [$"One: null.\n\n{Item}\n{Refused("item.id")}", $"null, so null\n\n{Item}\n{Refused("input.of.id")}\n{Refused("item.id")}"],
            agents.Asked.Select(asked => asked.Prompt));

        var said = kit.Harness.StandardError.ToString();

        Assert.Contains($"reason: WARN - 'each[0].asks': {Item}", said, StringComparison.Ordinal);
        Assert.Contains($"reason: WARN - 'each[0].asks': {Refused("item.id")}", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A prompt that says the id an entry's items are read by through the entry's own <c>read</c> hands the entry, for a step
    /// that is told its log by that id and whose entry so holds no <c>read</c> any more: its digest is kept under the id. Red
    /// where an id so said is taken for a sentence and no value of the run's (FlowOriginsTold.Of).
    /// </summary>
    [Fact]
    public async Task AnIdAPromptSaysThroughTheEntrysRead_HandsTheDigestItNames()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        var build = new LoggedBuild(kit, digest);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: build
              - name: reads
                type: reason
                prompt: prompts/reads.md
                outputs: schemas/plan.schema.json
                dependsOn: [build]
            """);
        var coordinator = TestAdvice.Coordinator(
            definition,
            new FlowStepRunners([build, Runner(kit, agents)], kit.Harness.GraphSyncs),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["reads"] = "claude-opus-5-5" },
            workflowFile: (_, _) => "{build.red[0].detail}: read an item by {build.red[0].read}.");

        var end = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.True(end.Status == FlowRunStatus.Done, string.Join("; ", coordinator.Instances.Values.Select(instance => instance.Error).OfType<string>()));

        var id = KeptResults.EntryId(build.Instance!, "long");

        Assert.Equal($"the build failed: read an item by {id}.", agents.Asked.Single().Prompt);
        Assert.Equal(digest.Item("d1")!.ToJsonString(), KeptResults.Of(kit.Harness.FileSystem, agents.Asked.Single().RecordDirectory!).DigestOf(id)!.Value.Digest.Item("d1")!.ToJsonString());
    }

    /// <summary>
    /// A red check of CI's that handed its whole log is told a step its policy keeps that log from as a leg's is: by the last
    /// lines and the root the wait kept beside the entry's id, the log named by nothing - and, what it kept there gone, with no
    /// line of the log, why said once after the prompt's words. Red where a check's lines are said where a leg's stand
    /// (LegRedEntry.Say), or what is kept beside the id is not read (RedHands.Beside).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARedChecksLog_TheStepsPolicyKeepsItFrom_IsInNoPrompt_NeitherItsPathNorItsText(bool kept)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        var id = KeptResults.EntryId("wait", "unit\nhttps://checks/unit");
        var log = temp.Combine("unit.ci.log");
        File.WriteAllText(log, "unit begins\na.c:3: error: no x\nunit ends\n");

        if (kept)
        {
            var place = LegRedEntry.KeptBeside(kit.Layout.InstanceDirectory("wait", "reader"), id);
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            DigestKept.Keep(kit.Harness.FileSystem, place, digest);
            LegRedEntry.KeepLogless(kit.Harness.FileSystem, place, ResultDigest.Handed(digest, ["unit ends"], PhaseParsers.AsRead, log: null));
        }

        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["name"] = "unit", ["url"] = "https://checks/unit", ["leg"] = "unit", ["failing"] = new JsonArray("unit begins", "a.c:3: error: no x", "unit ends"), ["digest"] = null, ["log"] = log }) };
        var ended = await Runner(kit, agents).RunAsync(Filled(Run(kit, agent: "reader"), "{wait.red}", output, "wait", "Read(**/unit.ci.log)"), Token);

        Assert.True(ended.Passed, ended.Error);

        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!.ToJsonString(AgentEnvelope.Written);

        Assert.Equal(
            kept
                ? $$"""[{"name":"unit","url":"https://checks/unit","leg":"unit","failing":["unit ends"],"digest":{{root}},"log":null,"read":"{{id}}"}]"""
                : """[{"name":"unit","url":"https://checks/unit","leg":"unit","failing":[],"digest":null,"log":null}]""" + "\n\nWhat a red check printed cannot be given: what its step kept of it is there no more.",
            agents.Asked.Single().Prompt);
    }

    /// <summary><paramref name="run"/> asked as the engine asks a step whose prompt is <paramref name="template"/>, each name of <paramref name="step"/> or of <c>source</c> read of <paramref name="output"/>, step <paramref name="step"/>'s, any other told as its own words, and whose policy denies <paramref name="denied"/>.</summary>
    private static FlowStepRun Filled(FlowStepRun run, string template, JsonObject output, string step, string denied)
    {
        var fill = new FlowPromptFill(template, path => path.Root == step || path.Root == "source" ? new(FlowValue.Of(output), 0) : new(FlowValue.Of(path.Whole), path.Steps.Count), _ => null);
        var values = new List<string>();
        var pieces = fill.Fill(values, out _)!;

        return run with
        {
            Step = run.Step with { Restrictions = [denied] },
            Prompts = new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal) { ["prompt"] = pieces },
            PromptValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["prompt"] = values },
            PromptFills = new Dictionary<string, FlowPromptFilled>(StringComparer.Ordinal) { ["prompt"] = fill.Close([.. LegRedEntry.ReadsIn(output, step, run.WorksIn)]) },
        };
    }

    /// <summary>
    /// A step its policy keeps from the log of a red leg whose entry handed that log whole is told of the leg alike by its
    /// prompt and by its continuation record: the root and the last lines as the leg step's ledger gives them, and, that ledger
    /// gone, no line of the log and why. Red where a record says the entry as its maker handed it, or another thing than a
    /// prompt does (RedHands.Legs, LegRedEntry.Withheld).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AContinuationRecord_WithholdsAShortDeniedLog_AsThePromptDoes(bool ledger)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var store = kit.Harness.OrchestrationStore;
        var verify = kit.Layout.InstanceDirectory("verify", "reader");
        var log = Path.Combine(verify, OrchestratorLayout.StepLogsDirectoryName, "unit.test.log");
        OrchestrationKit.Write(kit.Main, log, "unit begins\na.c:3: error: no x\nunit ends\n");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        var plan = kit.Layout.AgentStepDirectory("reader", "plan");
        OrchestrationKit.Write(kit.Main, Path.Combine(plan, "notes.md"), "Planned three items.");
        store.WriteStepRecord(Path.Combine(plan, OrchestratorLayout.StepRecordFileName), new FlowStepRecord("plan", "plan", false, "Stopped", 1, 1, [], [], Type: "reason", Agent: "reader"));

        if (ledger)
        {
            OrchestrationKit.Write(
                kit.Main,
                Path.Combine(verify, OrchestratorLayout.StepLedgerFileName),
                DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Digest = digest, LogTail = ["unit ends"] }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        }

        var output = new JsonObject { ["passed"] = false, ["red"] = new JsonArray(new JsonObject { ["leg"] = "unit", ["phase"] = "test", ["detail"] = "1 error", ["tail"] = new JsonArray("unit begins", "a.c:3: error: no x", "unit ends"), ["digest"] = null, ["log"] = log }) };
        store.WriteFlow(kit.Layout, new FlowFile(
            2,
            "o1",
            "flow",
            "digest",
            new Dictionary<string, string>(StringComparer.Ordinal),
            nameof(FlowRunStatus.Running),
            new FlowBudgetRecord(0, 0, 0),
            0,
            [new FlowStepRecord("verify", "verify", false, "Failed", 1, 1, [], [], Type: "test", Agent: "reader", FinishedAt: DateTimeOffset.UtcNow, Output: output.DeepClone())],
            [],
            DateTimeOffset.UtcNow));

        var going = Run(kit, agent: "reader", workedFrom: [new FlowWorkedFrom("plan", "reader")], handoff: "what was left", goesOnWith: [new FlowWorkedFrom("plan", "reader")]);
        var ended = await Runner(kit, agents).RunAsync(Filled(going, "{verify.red}", output, "verify", "Read(**/unit.test.log)"), Token);

        Assert.True(ended.Passed, ended.Error);

        var (id, nl) = (KeptResults.EntryId("verify", "unit"), Environment.NewLine);
        var root = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null).Digest!.ToJsonString(AgentEnvelope.Written);
        var record = agents.Asked.Single().Continuation!.Text!;

        Assert.Contains(
            ledger
                ? $"- leg 'unit', phase 'test': 1 error{nl}  {root}{nl}  Its lines:{nl}    unit ends{nl}  Each item of its digest, whole, by the item's id: {AgentTools.ReadResult} with id '{id}' and the item"
                : $"- leg 'unit', phase 'test': 1 error{nl}  What its phase printed cannot be given: its step's ledger is there no more{nl}",
            record,
            StringComparison.Ordinal);
        Assert.Contains(
            ledger
                ? $$"""[{"leg":"unit","phase":"test","detail":"1 error","tail":["unit ends"],"digest":{{root}},"log":null,"read":"{{id}}"}]"""
                : """[{"leg":"unit","phase":"test","detail":"1 error","tail":[],"digest":null,"log":null}]""" + "\n\nWhat leg 'unit' printed cannot be given: its step's ledger is there no more.",
            agents.Asked.Single().Prompt,
            StringComparison.Ordinal);
        Assert.All([record, agents.Asked.Single().Prompt], said =>
        {
            Assert.DoesNotContain("unit begins", said, StringComparison.Ordinal);
            Assert.DoesNotContain("unit.test.log", said, StringComparison.Ordinal);
        });
    }

    /// <summary>The reason steps' runner, a step that names a resume prompt asked as it is on its second attempt.</summary>
    private sealed class RunsAgain(ReasonStepRunner runner) : IFlowStepTypeRunner
    {
        /// <inheritdoc/>
        public string Type => runner.Type;

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => runner.RunAsync(run.Step.ResumePrompt is null ? run : run with { Attempt = 2 }, cancellationToken);
    }

    /// <summary>
    /// A build step whose two legs are red, each with its log in the step's directory, as the step runner of one leaves it: a
    /// long log, whose entry gives the root and the log's path, and a short one, whose entry gives the whole log alone - a
    /// model pays less for it than for the root - and the ledger, which keeps the last line of each.
    /// </summary>
    private sealed class LoggedBuild(OrchestrationKit kit, ResultDigest digest, bool ledger = true) : IFlowStepTypeRunner
    {
        /// <inheritdoc/>
        public string Type => "build";

        private string _directory = string.Empty;

        /// <summary>The instance it ran as; null before it ran.</summary>
        public string? Instance { get; private set; }

        /// <summary>The log it keeps of <paramref name="leg"/>, once it ran.</summary>
        public string LogOf(string leg) => Path.Combine(_directory, OrchestratorLayout.StepLogsDirectoryName, $"{leg}.build.log");

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Instance = run.Instance;
            _directory = kit.Layout.InstanceDirectory(run.Instance, run.WorksIn);
            var report = DssHarness.Core.Execution.LedgerReport.From(
                [.. new[] { "long", "short" }.Select(leg => new DssHarness.Core.Execution.LegEntry { Leg = leg, Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Detail = "the build failed", TailPhase = "build", Digest = digest, LogTail = [$"{leg} ends"] })],
                durationWarningFactor: 0);

            OrchestrationKit.Write(kit.Main, LogOf("long"), $"long begins\na.c:3: error: no x\n{string.Concat(Enumerable.Repeat("make\n", 500))}long ends\n");
            OrchestrationKit.Write(kit.Main, LogOf("short"), "short begins\na.c:3: error: no x\nshort ends\n");

            if (ledger)
            {
                OrchestrationKit.Write(kit.Main, Path.Combine(_directory, OrchestratorLayout.StepLedgerFileName), report.ToJson(cancelled: false, unfinished: []) + "\n");
            }

            var entries = report.Lines
                .SelectMany(line => LegRedEntry.Digested(
                    line,
                    arms: false,
                    (red, _) => RedLog.Of(LogOf(red.Leg), WholeLog.Of(kit.Harness.FileSystem, LogOf(red.Leg)))! with { Read = _ => KeptResults.EntryId(run.Instance, red.Leg) }))
                .ToList();

            return Task.FromResult(FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: new JsonObject { ["passed"] = false, ["red"] = new JsonArray([.. entries.Select(red => (JsonNode)red.Entry)]) }) with
            {
                RedDigests = [.. entries.Select(red => red.Digest)],
            });
        }
    }

    /// <summary>
    /// A build step whose two legs are red, as the step runner of one leaves it: the ledger in its directory, whole or torn, a
    /// log of five hundred lines there for the one leg and gone for the other, and the output made by the one builder of it.
    /// </summary>
    private sealed class RedBuild(OrchestrationKit kit, ResultDigest digest, bool torn) : IFlowStepTypeRunner
    {
        /// <inheritdoc/>
        public string Type => "build";

        private string _directory = string.Empty;

        /// <summary>The instance it ran as; null before it ran.</summary>
        public string? Instance { get; private set; }

        /// <summary>The log it keeps of <paramref name="leg"/>, once it ran.</summary>
        public string LogOf(string leg) => Path.Combine(_directory, OrchestratorLayout.StepLogsDirectoryName, $"{leg}.build.log");

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Instance = run.Instance;
            _directory = kit.Layout.InstanceDirectory(run.Instance, run.WorksIn);
            var report = DssHarness.Core.Execution.LedgerReport.From(
                [.. new[] { "here", "gone" }.Select(leg => new DssHarness.Core.Execution.LegEntry { Leg = leg, Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Detail = "the build failed", TailPhase = "build", Digest = digest })],
                durationWarningFactor: 0);

            OrchestrationKit.Write(kit.Main, LogOf("here"), string.Concat(Enumerable.Range(1, 500).Select(line => $"line {line}\n")));
            OrchestrationKit.Write(kit.Main, Path.Combine(_directory, OrchestratorLayout.StepLedgerFileName), torn ? "{\"legs\": [" : report.ToJson(cancelled: false, unfinished: []) + "\n");

            var entries = report.Lines
                .SelectMany(line => LegRedEntry.Digested(
                    line,
                    arms: false,
                    (red, _) => RedLog.Of(LogOf(red.Leg), ResultDigestRecordTests.LongLog)! with { Read = _ => KeptResults.EntryId(run.Instance, red.Leg) }))
                .ToList();

            return Task.FromResult(FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: new JsonObject { ["passed"] = false, ["red"] = new JsonArray([.. entries.Select(red => (JsonNode)red.Entry)]) }) with
            {
                RedDigests = [.. entries.Select(red => red.Digest)],
            });
        }
    }

    /// <summary>A file system that counts the times a step's ledger is opened to read.</summary>
    private sealed class LedgerReads(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times a ledger was opened to read.</summary>
        public int Reads { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (Path.GetFileName(path) == OrchestratorLayout.StepLedgerFileName)
            {
                Reads++;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A reason step a stop of the run drains, through the engine's own coordinator, reason step runner and agent runner: its
    /// client raises the stop, and the step's record keeps the skills its agent was given and its attempt's entry the turns and
    /// the tools it made, as a step that ended in order does.
    /// </summary>
    [Fact]
    public async Task AReasonStepAStopDrains_KeepsItsSkillsAndItsAccount()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "prompts", "plan.md"), NamingASkill(kit));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new Launching(async (events, token) =>
        {
            await Launching.TurnAsync(events);
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);

            return new AgentRunResult(AgentRunStatus.Completed);
        });
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            "name: flow\nsteps:\n  - name: think\n    type: reason\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var coordinator = TestAdvice.Coordinator(
            definition,
            new Reasoned(Runner(kit, client.AsRunner(kit))),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["think"] = "claude-opus-5-5" },
            workflowFile: (owner, named) => File.ReadAllText(Path.Combine(kit.Main, ".harness-config", "workflows", "flow", named)));

        var session = coordinator.RunAsync(Token);
        await started.Task.WaitAsync(TestBound.Hang, Token);
        coordinator.RequestStop();
        var end = await session.WaitAsync(TestBound.Hang, Token);
        var think = coordinator.Instances["think"];
        var entry = Assert.Single(think.Measure!.Attempts!);

        Assert.Equal((FlowRunStatus.Stopped, FlowInstanceState.Stopped), (end.Status, think.State));
        Assert.Equal(["planning"], think.Skills.Select(skill => skill.Name));
        Assert.Equal((nameof(FlowInstanceState.Stopped), "claude-opus-5-5", (int?)1), (entry.Outcome, entry.Model, entry.Turns));
        Assert.Equal(2, entry.Tools!.Count);
    }

    /// <summary>
    /// An attempt's launch is bounded in dollars by its agent's own definition alone, whatever its run may still spend: in a
    /// run that budgets dollars it is told so, and starts on no model without its prices. Red where the run's budget bounds it.
    /// </summary>
    [Theory]
    [InlineData("budget:\n  usd: 1\n", true)]
    [InlineData("", false)]
    public async Task ALaunch_IsBoundedByItsAgentsOwnBudgetAlone_WhateverItsRunBudgets(string budget, bool dollars)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        Priced(kit);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "planner.md"), "---\nname: planner\ndescription: plans\nmaxBudgetUsd: 2\n---\nYou plan.\n");
        var step = new WorkflowStep { Name = "think", Type = "reason", Agent = "planner", Prompt = "prompts/plan.md", Outputs = "schemas/plan.schema.json" };
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.BudgetSpent, Error: "spent 2 USD");
        var run = Run(kit, agent: "reader");
        var place = run.Place! with { Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", $"name: flow\n{budget}steps:\n  - name: think\n    type: reason\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n") };

        var ended = await Runner(kit, agents).RunAsync(run with { Step = step, Place = place }, Token);

        Assert.Equal([(2m, dollars)], agents.Asked.Select(asked => (asked.Limits.MaxBudgetUsd!.Value, asked.Limits.RunsDollars)));
        Assert.Equal((null, "budget"), (ended.Pauses, ended.Limit));
    }

    /// <summary>
    /// A step of a work item keeps its records where the run keeps the step - the one owner of a step instance's
    /// directory, named by the step's key as the run's store names it - and its handoff turn's answer is read there.
    /// </summary>
    [Fact]
    public async Task AStepOfAWorkItem_KeepsItsRecordsWhereTheRunKeepsTheStep_AndItsHandoffIsReadThere()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var runner = Runner(kit, agents);
        var run = Run(kit, agent: "reader") with { Instance = "items[0].think" };
        var directory = kit.Layout.InstanceDirectory("items[0].think", "reader");

        _ = await runner.RunAsync(run, Token);

        Assert.Equal(Path.Combine(kit.Layout.AgentStepsDirectory("reader"), "_55da416fa6cb01999f18ebbc171d2681"), directory);
        Assert.Equal(directory, agents.Asked.Single().RecordDirectory);

        DssHarness.Core.FileSystem.JsonStateFile.Write(
            kit.Harness.FileSystem,
            Path.Combine(directory, AgentRunner.ResultFileName),
            new AgentRunResult(AgentRunStatus.HandedOff, Handoff: new AgentHandoff("Done: the parser. Left: its tests.")),
            TestContext.Current.CancellationToken);

        Assert.Equal("Done: the parser. Left: its tests.", await runner.HandoffAsync(run, Token));
    }

    /// <summary>
    /// A safe pause asks the agent of a reason step in flight for its handoff in the conversation it is in - composed
    /// here with the real reason step runner and an agent runner that answers the turn as a client does - waits for its
    /// runner to end, and keeps the agent's own answer, read of the step's own record, as the step's handoff.
    /// </summary>
    [Fact]
    public async Task ASafePause_AsksTheAgentForItsHandoff_AndKeepsItsAnswer()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp);
        var agents = new HandingOff(kit.Harness.FileSystem, "Done: the parser. Left: its tests.");
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            "name: flow\nhandoffSeconds: 60\nsteps:\n  - name: think\n    type: reason\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var coordinator = TestAdvice.Coordinator(
            definition,
            new Reasoned(Runner(kit, agents.AsRunner())),
            new ConfiguredRunnerFacts(new DssHarness.Core.Configuration.HarnessConfig()),
            TimeProvider.System,
            runName: "o1",
            place: new FlowRunPlace(kit.Main, "o1", StartCommit: null, definition),
            agentModels: new Dictionary<string, string>(StringComparer.Ordinal) { ["think"] = "claude-opus-5-5" },
            workflowFile: (owner, named) => File.ReadAllText(Path.Combine(kit.Main, ".harness-config", "workflows", "flow", named)));

        var session = coordinator.RunAsync(Token);
        await agents.Started.Task.WaitAsync(TestBound.Hang, Token);
        coordinator.RequestPause("interrupt");
        var end = await session.WaitAsync(TestBound.Hang, Token);
        var think = coordinator.Instances["think"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(["think"], end.Pause!.Handoffs.Select(coordinator.Said));
        Assert.Equal(new AgentHandoffAsked("the run is pausing", null), agents.AskedWith);
        Assert.Equal((FlowInstanceState.Stopped, new FlowHandoff("Done: the parser. Left: its tests.", "agent")), (think.State, think.Handoff));
    }

    /// <summary>The step runner a composed run is driven by: every step the real reason step runner's, as the service routes a reason step.</summary>
    private sealed class Reasoned(ReasonStepRunner reason) : IFlowStepRunner
    {
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => reason.RunAsync(run, cancellationToken);

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => reason.HandoffAsync(run, cancellationToken);
    }

    /// <summary>
    /// An agent runner that works until the engine asks for the handoff, and answers it as a client does: the turn is
    /// answered, the run ends handed off, and the result - its answer in it - is written to the step's own directory.
    /// </summary>
    private sealed class HandingOff(DssHarness.Core.FileSystem.IFileSystem fileSystem, string answer)
    {
        /// <summary>Completes once the run has begun.</summary>
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>What the engine asked the handoff with, once it did.</summary>
        public AgentHandoffAsked? AskedWith { get; private set; }

        public IAgentRunner AsRunner() => new Running(this);

        private sealed class Running(HandingOff owner) : IAgentRunner
        {
            public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
            {
                if (events is not null)
                {
                    await events.EmitAsync(new SessionStarted("claude-api", step.Model ?? "claude-opus-5-5", "sha", [], [], HandedConversation: false));
                }

                owner.Started.TrySetResult();
                owner.AskedWith = await step.Handoff!.WhenAsked.WaitAsync(cancellationToken);

                var result = new AgentRunResult(AgentRunStatus.HandedOff, Handoff: new AgentHandoff(owner.Answer));
                DssHarness.Core.FileSystem.JsonStateFile.Write(owner.FileSystem, Path.Combine(step.RecordDirectory!, AgentRunner.ResultFileName), result, cancellationToken);
                return result;
            }

            public async IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                _ = await RunAsync(step, null, cancellationToken);
                yield break;
            }
        }

        /// <summary>Where the result is written.</summary>
        private DssHarness.Core.FileSystem.IFileSystem FileSystem { get; } = fileSystem;

        /// <summary>The handoff the agent answers.</summary>
        private string Answer { get; } = answer;
    }

    /// <summary>The events of a run, keeping what each turn spent as it was handed on.</summary>
    private sealed class SpendingEvents : IFlowRunEvents
    {
        /// <summary>Every turn's spend, in the order handed on.</summary>
        public List<(long Tokens, double? Usd, string? Uncounted)> Spent { get; } = [];

        /// <summary>Every turn handed on, whole, in order.</summary>
        public List<FlowTurnSpend> Turns { get; } = [];

        public void LegPlaced(string leg, bool inACopy) { }

        public void EveryLegPlaced() { }

        public void LegCopyMade(string leg) { }

        public void LegEnded(string leg) { }

        public void Used(FlowTurnSpend turn)
        {
            Spent.Add((turn.Usage.AllTokens, turn.Usd, turn.Uncounted));
            Turns.Add(turn);
        }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead) { }

        public void HandoffTaken() { }

        public void PlanToldTaken() { }
    }

    /// <summary>The events of a run, counting the handoff it says was taken.</summary>
    private sealed class CountingEvents : IFlowRunEvents
    {
        /// <summary>How many handoffs were taken.</summary>
        public int Taken { get; private set; }

        /// <summary>How many times the run said its prompt's plan updates were given to its agent.</summary>
        public int PlanTold { get; private set; }

        public void LegPlaced(string leg, bool inACopy) { }

        public void EveryLegPlaced() { }

        public void LegCopyMade(string leg) { }

        public void LegEnded(string leg) { }

        public void Used(FlowTurnSpend turn) { }

        /// <summary>What the step waited for, each time it said so; empty where it waited for nothing any more.</summary>
        public List<IReadOnlyList<string>> Holds { get; } = [];

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead) => Holds.Add(on);

        public void HandoffTaken() => Taken++;

        public void PlanToldTaken() => PlanTold++;
    }


    /// <summary>The source the graph tests' tree holds: one class and its method.</summary>
    private const string PlannerSource = "namespace Demo;\n\npublic sealed class Planner\n{\n    public int Plan()\n    {\n        return 1;\n    }\n}\n";

    /// <summary>
    /// A workflow whose graphify step is upstream of <c>think</c>, with what a test puts at its head and among
    /// <c>think</c>'s keys, and the steps it adds after it.
    /// </summary>
    private static WorkflowDefinition Graphed(string head = "", string think = "", string after = "")
        => WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            $"name: flow\n{head}steps:\n"
                + "  - name: codebase\n    type: graphify-codebase\n"
                + $"  - name: think\n    type: reason\n    dependsOn: [codebase]\n{think}    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n"
                + after);

    /// <summary>The sync of the base of run o1's graph, as the engine asks one.</summary>
    private static DssHarness.Core.Codebase.CodebaseGraphSync BaseSync(OrchestrationKit kit)
        => new(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main), kit.Layout, DssHarness.Core.Codebase.CodebaseGraphShape.Default, Path.Combine(kit.Main, OrchestrationKit.Settings.Root), Rebuild: false, "test");

    /// <summary>
    /// A graph service of its own over <paramref name="files"/>, and a store of its own on them, for the kit's runs: what a
    /// test makes the disk refuse reaches the step's graph alone, never the engine's own syncs.
    /// </summary>
    private static DssHarness.Core.Codebase.CodebaseGraphService GraphOver(OrchestrationKit kit, DssHarness.Core.FileSystem.IFileSystem files)
    {
        var store = new OrchestrationStore(files, kit.Harness.Output);
        return new(kit.Harness.GitClient, files, store, DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild, kit.Harness.Platform, kit.Harness.RunningTool, kit.Harness.Output, TimeProvider.System, DssHarness.Core.Codebase.CodeGraphResolvers.OfThisBuild(kit.Harness.ProcessRunner, files, store, TestHost.System), kit.Harness.GraphToolchains(files));
    }

    /// <summary>The kit's tree holding <c>src/Planner.cs</c> and what a test adds, committed, and run o1's graph synced on it.</summary>
    private static async Task GraphedTreeAsync(OrchestrationKit kit, params (string Path, string Text)[] more)
    {
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Planner.cs"), PlannerSource);

        foreach (var (path, text) in more)
        {
            OrchestrationKit.Write(kit.Main, path, text);
        }

        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
    }

    /// <summary>
    /// The run of <paramref name="definition"/>'s step declared at <paramref name="path"/>, as instance
    /// <paramref name="instance"/>, worked as <paramref name="agent"/> - the engine's own read-only agent made for it, or
    /// one the test made where <paramref name="made"/> is false.
    /// </summary>
    private static FlowStepRun Graphing(OrchestrationKit kit, WorkflowDefinition definition, string path = "think", string? instance = null, string agent = "a9", bool made = true, string prompt = "Plan the work.")
    {
        var run = Run(kit, prompt, made: made ? new FlowMadeAgent(agent, "claude-opus-5-5") : null) with { WorksIn = agent };

        var declared = definition.PlaceOf(path);

        return run with
        {
            Step = declared.Step,
            Instance = instance ?? path,
            Declared = declared,
            Place = run.Place! with { Definition = definition },
            Held = SpeltRun.HeldOf(run.Place! with { Definition = definition }),
        };
    }

    /// <summary>The graph lines step instance <paramref name="instance"/> of agent <paramref name="agent"/> left.</summary>
    private static IReadOnlyList<GraphStepLine> LinesOf(OrchestrationKit kit, string instance, string agent = "a9")
        => kit.Harness.OrchestrationStore.ReadGraphStepLines(kit.Layout.InstanceDirectory(instance, agent));

    /// <summary>Another class of the graph tests' tree and its method, which another work item changes.</summary>
    private const string PricerSource = "namespace Demo;\n\npublic sealed class Pricer\n{\n    public int Price()\n    {\n        return 1;\n    }\n}\n";

    /// <summary>
    /// The lines under <c>changed:</c> in the pack of a change-first step of the work item <paramref name="item"/> that
    /// works in its agent <paramref name="agent"/>, whose view is synced as the engine syncs it where the step starts.
    /// </summary>
    private static async Task<IReadOnlyList<string>> ItemChangedAsync(OrchestrationKit kit, Agents agents, string item, string agent)
        => ChangedIn(await ItemPackAsync(kit, agents, item, agent));

    /// <summary>The pack of that step, its page 1.</summary>
    private static async Task<string> ItemPackAsync(OrchestrationKit kit, Agents agents, string item, string agent)
    {
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit) with { Worktree = new DssHarness.Core.Codebase.CodebaseGraphWorktree(agent, kit.Worktree(agent)) }, Token);

        agents.PullsPack = true;

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph)
            .RunAsync(Graphing(kit, Graphed(think: "    graphFrom: changes\n"), instance: $"{item}.think", agent: agent, made: false, prompt: "Go on."), Token);

        Assert.True(result.Passed, result.Error);
        return PulledPack(agents, agents.Asked[^1]);
    }

    /// <summary>The lines under <c>changed:</c> in <paramref name="pack"/>; none where it lists no change.</summary>
    private static IReadOnlyList<string> ChangedIn(string pack)
    {
        var lines = pack.Split('\n');
        var section = Array.IndexOf(lines, "changed:");

        return section < 0 ? [] : [.. lines.Skip(section + 1).TakeWhile(line => line.Contains(" | ", StringComparison.Ordinal))];
    }

    /// <summary>
    /// Page 1 of the context pack the step's graph tool gave its agent as it worked (<see cref="Agents.PullsPack"/>) - what a
    /// step with the tool, pushed none, asks for.
    /// </summary>
    private static string PulledPack(Agents agents, AgentStepRequest asked)
    {
        var answer = agents.Pulled[asked];

        Assert.Equal(GraphToolOutcome.Answered, answer.Outcome);
        return answer.Text;
    }

    /// <summary>
    /// A graphed reason step holds the run's graph by the read its view was made from while its agent works - the run's graph
    /// named among the reads under way, so no sweep takes out what that view reads - and lets go of every read it took, its
    /// view's, its map's base's and its working set's, and the view its tool answers from after a write's sync, as it ends:
    /// none is named after it. Red where the step's view holds nothing, or the step keeps its read, or its tool's view, past
    /// its end.
    /// </summary>
    [Fact]
    public async Task AGraphedReasonStep_HoldsTheGraphWhileItsAgentWorks_AndLetsGoAsItEnds()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var held = -1;
        string? unsynced = "not asked";

        agents.Works = async step =>
        {
            held = Directory.EnumerateFiles(kit.Layout.GraphSyncsDirectory).Count();
            var written = Path.Combine(kit.Main, "src", "Added.cs");
            File.WriteAllText(written, "public class Added\n{\n}\n");
            var behind = step.Graph!.Behind!;
            behind.Wrote(AgentGraphWrite.Of("create_file", written));
            await behind.UpToDateAsync(Token);
            unsynced = behind.TakeSaid().SingleOrDefault();
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(), prompt: "Plan the work on the Planner."), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal((1, (string?)null), (held, unsynced));
        Assert.Empty(Directory.EnumerateFiles(kit.Layout.GraphSyncsDirectory));
    }

    /// <summary>
    /// Pull, not push: a reason step whose graph is tools - a graphify-codebase step upstream of it, the run's graph made,
    /// its graphPromptTokens unsaid - is pushed no repository map and no context pack, its first message its task alone,
    /// and is given the one tool <c>graph</c> under <c>read</c>, with the operations its agent's capabilities give, the
    /// narrowing of its reads, and <c>map</c> and <c>pack</c> from page 1 - a map and a pack of one page each here, which a
    /// first message no longer holds. Its agent asks both: the map's page 1 is the run's map, made and kept as it is asked, the pack's
    /// the pack made so; the launch's line says why it was given no pack, and its figures count nothing pushed and the two
    /// pages pulled, apart. Red with the map or the pack pushed, or either operation offered only past page 1.
    /// </summary>
    [Fact]
    public async Task AReasonStepThatHasTheTool_IsPushedNoMapAndNoPack_AndItsToolServesBothFromPageOne()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        GraphToolAnswer? map = null;
        GraphToolAnswer? pack = null;

        agents.Works = async step =>
        {
            var support = step.Graph!;
            Assert.False(File.Exists(kit.Layout.GraphMapFile), "the map was made before a page of it was asked for");
            map = await support.Tool!.RunAsync(new JsonObject { ["op"] = "map", ["page"] = 1 }, support.Operations!, Token);
            pack = await support.Tool.RunAsync(new JsonObject { ["op"] = "pack", ["page"] = 1 }, support.Operations!, Token);
            support.Recorded!(GraphCallLine.Of("map", map));
            support.Recorded!(GraphCallLine.Of("pack", pack));
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(), prompt: "Plan the work on the Planner."), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        // Nothing of the graph is pushed: the first message is the task alone.
        Assert.Null(asked.Map);
        Assert.Equal(string.Empty, asked.Codebase);
        Assert.Null(asked.CodebaseChanges);
        Assert.Equal(asked.Prompt, AgentPromptParts.FirstMessage(AgentRuns.Of(temp.Combine("step"), temp.Combine("work")) with { Codebase = asked.Codebase, Map = asked.Map, UserPrompt = asked.Prompt }, newConversation: true));

        var support = asked.Graph;
        Assert.NotNull(support);
        Assert.NotNull(support.Tool);
        Assert.True(support.Narrow);
        Assert.Equal([GraphOp.Uses, GraphOp.Find, GraphOp.Node, GraphOp.Related, GraphOp.Outline, GraphOp.Around, GraphOp.Impact, GraphOp.Body, GraphOp.Sites, GraphOp.Edit, GraphOp.WholeFile, GraphOp.Pack, GraphOp.Map], support.Operations!.Order());

        // The map and the pack are one page each, so each is offered from page 1, never for pages past a pushed one.
        var kept = File.ReadAllText(kit.Layout.GraphMapFile);
        Assert.Equal(1, DssHarness.Core.Codebase.CodebaseRepositoryMap.PagesOf(kept));
        Assert.Equal((GraphToolOutcome.Answered, kept), (map!.Outcome, map.Text));
        Assert.Equal(GraphToolOutcome.Answered, pack!.Outcome);
        Assert.Contains("member public int Plan() | src/Planner.cs", pack.Text, StringComparison.Ordinal);
        Assert.Equal(GraphToolOutcome.Usage, (await support.Tool.RunAsync(new JsonObject { ["op"] = "pack", ["page"] = 2 }, support.Operations!, Token)).Outcome);

        Assert.Equal(new GraphPromptLine(0, 0, 0, 0, 0, FlowStepGraph.NoPackPushed), LinesOf(kit, "think").OfType<GraphPromptLine>().Single());
        Assert.True(File.Exists(Path.Combine(kit.Layout.InstanceDirectory("think", "a9"), "working-set.json")), "the working set was not written");

        // Its figures: nothing pushed, the two pages pulled counted apart and among the served tokens.
        var graph = result.Graph!;
        var mapTokens = DssHarness.Core.Codebase.EstimatedTokens.Of(map.Text);
        var packTokens = DssHarness.Core.Codebase.EstimatedTokens.Of(pack.Text);

        Assert.Equal(("tools", "a9", WorkflowStep.GraphFromTask), (graph["mode"]!.GetValue<string>(), graph["view"]!.GetValue<string>(), graph["from"]!.GetValue<string>()));
        Assert.Equal(0, graph["mapTokens"]!.GetValue<int>());
        Assert.Equal("""{"seeds":0,"nodes":0,"tokens":0,"used":0}""", graph["pack"]!.ToJsonString());
        Assert.Equal($$$"""{"map":{"pages":1,"tokens":{{{mapTokens}}}},"pack":{"pages":1,"tokens":{{{packTokens}}},"nodes":{{{pack.Facts.Listed.Count}}},"used":0}}""", graph["pulled"]!.ToJsonString());
        Assert.Equal((2, mapTokens + packTokens), (graph["calls"]!.GetValue<int>(), graph["servedTokens"]!.GetValue<int>()));
    }

    /// <summary>
    /// A step with the tool that pulls its pack is told by its figures whether the pages were any use: the pack's line in
    /// its graph.jsonl keeps the nodes page 1 listed, and its figures count them under <c>pulled.pack.nodes</c> and how many
    /// of them it then used under <c>pulled.pack.used</c>, by the rule the pushed pack's <c>used</c> is counted by - here
    /// the one of them it asked about, never the others the page only listed, which its working set holds none of; the
    /// pushed pack's <c>used</c> stays 0, for nothing was pushed. Red with the page's nodes left off its line, or the
    /// pulled pages' use left uncounted.
    /// </summary>
    [Fact]
    public async Task AStepThatPullsItsPack_CountsTheNodesItsPagesListed_AndHowManyOfThemItThenUsed()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        GraphToolAnswer? pack = null;
        string? asked = null;

        agents.Works = async step =>
        {
            var support = step.Graph!;
            pack = await support.Tool!.RunAsync(new JsonObject { ["op"] = "pack", ["page"] = 1 }, support.Operations!, Token);
            support.Recorded!(GraphCallLine.Of("pack", pack));

            // The one node of the page the agent goes on to ask about by name: the Planner's method.
            asked = pack.Facts.Listed.Single(id => string.Equals(support.Tool.Queries.Card(id).Name, "Plan", StringComparison.Ordinal));
            var node = await support.Tool.RunAsync(new JsonObject { ["op"] = "node", ["symbol"] = support.Tool.Queries.Card(asked).Handle }, support.Operations!, Token);
            support.Recorded!(GraphCallLine.Of("node", node));
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(), prompt: "Plan the work on the Planner."), Token);

        Assert.True(result.Passed, result.Error);

        // The page lists more than the one node asked, so a count of them all is not the count used.
        var listed = pack!.Facts.Listed;
        Assert.True(listed.Count > 1, pack.Text);
        Assert.Equal(listed, LinesOf(kit, "think").OfType<GraphCallLine>().First().Listed);

        var set = kit.Harness.OrchestrationStore.ReadWorkingSet(kit.Layout.InstanceDirectory("think", "a9"))!;
        Assert.Equal([(asked!, DssHarness.Core.Codebase.WorkingSetUses.Found)], set.Nodes.Select(node => (node.Id, Assert.Single(node.Uses))));

        var graph = result.Graph!;
        Assert.Equal("""{"seeds":0,"nodes":0,"tokens":0,"used":0}""", graph["pack"]!.ToJsonString());
        Assert.Equal($$$"""{"pages":1,"tokens":{{{DssHarness.Core.Codebase.EstimatedTokens.Of(pack.Text)}}},"nodes":{{{listed.Count}}},"used":1}""", graph["pulled"]!["pack"]!.ToJsonString());
    }

    /// <summary>
    /// A step whose graph is tools that says graphPromptTokens above 0 is pushed page 1 of its pack at that size, as the
    /// codebase section the one writer of a first message's parts wraps once in its <c>&lt;codebase&gt;</c> tags - and never
    /// the map, which its tool's <c>map</c> serves from page 1; <c>pack</c> is offered for the pages after the one pushed,
    /// here a hub of 65 methods past it, and the launch's line and figures count the pack pushed. Red with the push
    /// dropped for a step with the tool, or the map pushed with it.
    /// </summary>
    [Fact]
    public async Task AStepWithTheToolThatSaysGraphPromptTokens_IsPushedItsPack_AndNeverTheMap()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit, (Path.Combine("src", "Hub.cs"), CodebaseGraphToolTests.HubFile(65)));

        // The task names the hub, so its pack - seeded from what the run handed the prompt - holds the hub's methods.
        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(think: "    graphPromptTokens: 3000\n"), prompt: "Plan the work on the Hub."), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        // The section is the pack's text, and the first message wraps it once; no map is pushed beside it.
        Assert.Null(asked.Map);
        Assert.False(string.IsNullOrEmpty(asked.Codebase));
        Assert.False(asked.Codebase.Contains("<codebase>", StringComparison.Ordinal), $"the section holds its own tags:\n{asked.Codebase}");
        var first = AgentPromptParts.FirstMessage(AgentRuns.Of(temp.Combine("step"), temp.Combine("work")) with { Codebase = asked.Codebase, Map = asked.Map, UserPrompt = asked.Prompt }, newConversation: true);
        Assert.Equal(1, first.Split("<codebase>").Length - 1);
        Assert.Equal(asked.Codebase, AgentPromptParts.PartOf(first, AgentPromptParts.CodebaseTag));
        Assert.Null(AgentPromptParts.PartOf(first, AgentPromptParts.MapTag));
        Assert.Equal(asked.Codebase, PulledPack(agents, asked));

        var support = asked.Graph!;
        Assert.Equal([GraphOp.Uses, GraphOp.Find, GraphOp.Node, GraphOp.Related, GraphOp.Outline, GraphOp.Around, GraphOp.Impact, GraphOp.Body, GraphOp.Sites, GraphOp.Edit, GraphOp.WholeFile, GraphOp.Pack, GraphOp.Map], support.Operations!.Order());

        var promptLine = Assert.IsType<GraphPromptLine>(Assert.Single(LinesOf(kit, "think")));
        Assert.Null(promptLine.Why);
        Assert.Equal(0, promptLine.MapTokens);
        Assert.True(promptLine.Nodes > 0, $"the pack held nothing: {asked.Codebase}");
        Assert.Equal(DssHarness.Core.Codebase.EstimatedTokens.Of(asked.Codebase), promptLine.Tokens);
        Assert.Equal(0, promptLine.ChangesTokens);
        Assert.Equal((promptLine.Nodes, promptLine.Tokens, 0), (result.Graph!["pack"]!["nodes"]!.GetValue<int>(), result.Graph["pack"]!["tokens"]!.GetValue<int>(), result.Graph["mapTokens"]!.GetValue<int>()));
    }

    /// <summary>
    /// A step whose graph is map - given no tool, its agent cannot read through it - is pushed both, as push is its one way
    /// to see the graph: the run's kept map as the <c>&lt;repository-map&gt;</c> part ahead of its pack's page 1 at the
    /// default size, the <c>&lt;codebase&gt;</c> part; its line and figures count both. Red with the map or the pack
    /// left unpushed for a step at map.
    /// </summary>
    [Fact]
    public async Task AStepWhoseGraphIsMap_IsPushedTheMapAndItsPack()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n"), prompt: "Plan the work on the Planner."), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        Assert.Null(asked.Graph);
        Assert.Equal(File.ReadAllText(kit.Layout.GraphMapFile), asked.Map);
        Assert.Contains("member public int Plan() | src/Planner.cs", asked.Codebase, StringComparison.Ordinal);
        Assert.True(DssHarness.Core.Codebase.EstimatedTokens.Of(asked.Codebase!) <= WorkflowStep.DefaultGraphPromptTokens);

        // The map first of all, then the pack.
        var first = AgentPromptParts.FirstMessage(AgentRuns.Of(temp.Combine("step"), temp.Combine("work")) with { Codebase = asked.Codebase, Map = asked.Map, UserPrompt = asked.Prompt }, newConversation: true);
        Assert.StartsWith(AgentPromptParts.MapPart(asked.Map!) + AgentPromptParts.Part(AgentPromptParts.CodebaseTag, asked.Codebase!), first, StringComparison.Ordinal);

        var promptLine = Assert.IsType<GraphPromptLine>(Assert.Single(LinesOf(kit, "think")));
        Assert.Equal((DssHarness.Core.Codebase.EstimatedTokens.Of(asked.Map!), DssHarness.Core.Codebase.EstimatedTokens.Of(asked.Codebase!), (string?)null), (promptLine.MapTokens, promptLine.Tokens, promptLine.Why));
        Assert.Equal(("map", promptLine.MapTokens, promptLine.Tokens), (result.Graph!["mode"]!.GetValue<string>(), result.Graph["mapTokens"]!.GetValue<int>(), result.Graph["pack"]!["tokens"]!.GetValue<int>()));
    }

    /// <summary>
    /// A step whose agent only reads at the commit it names reads the submodule in its own tree, at the commit that one records
    /// and never as the main checkout has it, edited or at another; one the main checkout can lend nothing of is empty there, and
    /// the run context of the step says so with what mends it, once, and nothing where every submodule is there.
    /// </summary>
    [Fact]
    public async Task AStepThatNamesACommit_ReadsASubmoduleInItsOwnTree_AndIsToldOfOneThatIsEmptyThere()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var library = Path.Combine(kit.Main, "lib");
        await AgentFoldTests.MakeSubmoduleAsync(kit, library, "int one;\n", committed: true);
        OrchestrationKit.Write(kit.Main, ".gitmodules", "[submodule \"lib\"]\n\tpath = lib\n\turl = ../lib.git\n");
        await kit.Harness.CommitAllAsync(kit.Main, "names it", Token);

        await kit.CreateReadingAgentAsync("reader");
        var run = Run(kit, agent: "reader");
        run = run with { Step = run.Step with { Commit = "HEAD" } };
        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);

        var asked = agents.Asked[^1];
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(asked.Workspace.Worktree!, "lib")));
        Assert.Contains(
            "\n\nThese submodules are empty in your tree; the command is a person's to run, so say so where your answer rests on what one holds:"
                + "\n- lib: the main checkout keeps its repository inside its work tree, where no agent's tree can borrow from it: 'git submodule "
                + "absorbgitdirs' there moves it to git's own place for it\n\n",
            asked.RunContext,
            StringComparison.Ordinal);

        // Mended, and moved on with an edit no commit holds: the tree has the commit's, whatever stands in the main checkout.
        File.WriteAllText(Path.Combine(asked.Workspace.Worktree!, "lib", "written.txt"), "an agent's\n");
        await kit.GitAsync(kit.Main, "submodule", "absorbgitdirs");
        await kit.Harness.CommitAllAsync(library, "moved on", Token);
        File.WriteAllText(Path.Combine(library, "lib.c"), "int two;\n");
        Assert.True((await Runner(kit, agents).RunAsync(run with { Instance = "again" }, Token)).Passed);

        asked = agents.Asked[^1];
        Assert.Equal("int one;", File.ReadAllText(Path.Combine(asked.Workspace.Worktree!, "lib", "lib.c")).Trim());
        Assert.False(File.Exists(Path.Combine(asked.Workspace.Worktree!, "lib", "written.txt")), "what an agent wrote in the empty directory outlived the bringing of its tree");
        Assert.DoesNotContain("submodules are empty", asked.RunContext, StringComparison.Ordinal);
        Assert.DoesNotContain(library, asked.Ground!.ReadRoots);
        Assert.DoesNotContain(kit.Main, asked.Ground.ReadRoots);
    }

    /// <summary>
    /// A step whose writes name a path in a submodule has that one written by its agent, and its record says so before the agent starts, so a fold takes what it changes there: kept by a later step
    /// that names no path of it. One no path names stays refused.
    /// </summary>
    [Fact]
    public async Task AStepWhoseWritesNameASubmodule_HasItsAgentChangeThatOneAlone_AndTheRecordSaysSo()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);

        foreach (var name in new[] { "lib", "other" })
        {
            await AgentFoldTests.MakeSubmoduleAsync(kit, Path.Combine(kit.Main, name), "int one;\n", committed: true);
        }

        OrchestrationKit.Write(kit.Main, ".gitmodules", "[submodule \"lib\"]\n\tpath = lib\n\turl = ../lib.git\n[submodule \"other\"]\n\tpath = other\n\turl = ../other.git\n");
        await kit.Harness.CommitAllAsync(kit.Main, "names them", Token);
        await kit.GitAsync(kit.Main, "submodule", "absorbgitdirs");
        var tree = await kit.CreateAgentAsync("builder");
        var run = Run(kit, agent: "builder");
        run = run with { Step = run.Step with { Access = "write", Writes = new FlowList(["lib/src/**", "own.c"], Expression: null) } };

        IReadOnlyList<string>? asItStarted = null;
        agents.Works = _ =>
        {
            asItStarted = kit.Record("builder").Mends;
            return Task.CompletedTask;
        };

        // No person approved it: asked of before anything of the step begins, and nothing is said to be its agent's to change.
        var unasked = await Runner(kit, agents).RunAsync(run, Token);
        Assert.Equal((FlowQuestions.Submodule, "yes, no, abort"), (unasked.Asked!.Kind, string.Join(", ", unasked.Asked.Options)));
        Assert.EndsWith(
            " is to change a submodule no person approved that this run changes: 'lib', which is of no remote. With yes, each gets a branch and a pull request of its own there. "
                + "The title and the commit messages go there as they are written; nothing else there names this repository.",
            unasked.Asked.Problem,
            StringComparison.Ordinal);
        Assert.Equal(["yes"], unasked.Asked.Approves!.Answers);
        Assert.Equal([new FlowSubmodule("lib", null)], unasked.Asked.Approves.Submodules);
        Assert.Equal((null, null), (asItStarted, kit.Record("builder").Mends));

        run = run with { Approved = unasked.Asked.Approves.Submodules };
        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);

        Assert.Equal(["lib"], asItStarted);
        var ground = agents.Asked[^1].Ground!;
        Assert.Equal([Path.Combine(tree, "lib")], ground.MendedSubmodules);
        Assert.Equal([Path.Combine(tree, "other")], ground.Submodules);

        run = run with { Instance = "again", Step = run.Step with { Writes = new FlowList(["own.c"], Expression: null) } };
        Assert.True((await Runner(kit, agents).RunAsync(run, Token)).Passed);
        Assert.Equal(["lib"], kit.Record("builder").Mends);
    }

    /// <summary>
    /// A reason step whose agent only reads and that names the commit its tree starts at is served the graph's view of that
    /// tree - its agent's own, synced once the tree stands at the commit - never the base's, which holds what the main
    /// checkout has committed since: its pack, seeded from a task that names the class the commit declares and the main
    /// checkout no longer does and pulled through its tool, holds that class, and its view is named for its agent.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyReadsAndNamesACommit_IsServedTheViewOfItsOwnTreeAtThatCommit()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit);
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        // The main checkout moves on: the Planner gone, a Scheduler in its place, and the base synced on it.
        File.Delete(Path.Combine(kit.Main, "src", "Planner.cs"));
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Scheduler.cs"), PlannerSource.Replace("Planner", "Scheduler", StringComparison.Ordinal));
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph, graphSyncs: kit.Harness.GraphSyncs)
            .RunAsync(Graphing(kit, Graphed(think: $"    commit: {start}\n"), prompt: "Plan the work on the Planner."), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal("a9", result.Graph!["view"]!.GetValue<string>());
        Assert.True(File.Exists(kit.Layout.GraphViewFile("a9")), "the agent's own view was not synced");

        // Its pack - pulled through its tool, for a step with the tool is pushed none - is of its own tree's view.
        var asked = agents.Asked.Single();
        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(asked.Workspace.WorkingDirectory, "HEAD", Token));
        var pack = PulledPack(agents, asked);
        Assert.Contains("src/Planner.cs", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("Scheduler", pack, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reason step whose agent only reads - its step naming no commit - is served the graph's view of its own tree, never
    /// the base's: the main checkout holds thirty lines more at the head of the file the step reads, uncommitted and in the
    /// base, and the step's tool is of the reader's tree, maps that tree's file to its view and the main checkout's to none,
    /// and gives the file's declarations at the lines the reader's file holds them; and its working set places the step's
    /// read of those lines by the tree it read. Red with a reader served the base unless its step names a commit.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyReads_IsServedTheViewOfItsOwnTree_NeverTheMainCheckouts()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);

        // The person's edit of the main checkout, uncommitted: every line of the Planner thirty lines down, the base synced on it.
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Planner.cs"), string.Concat(Enumerable.Repeat("// the person's note\n", 30)) + PlannerSource);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);

        DssHarness.Core.Agents.Runtime.GraphFileDeclarations? declared = null;
        (string? Own, string? Main) mapped = default;

        agents.Works = async step =>
        {
            var tool = step.Graph!.Tool!;
            mapped = (tool.PathOf(Path.Combine(step.Workspace.WorkingDirectory, "src", "Planner.cs")), tool.PathOf(Path.Combine(kit.Main, "src", "Planner.cs")));
            declared = await tool.DeclarationsAsync("src/Planner.cs", Token);

            // The step views lines 5-8 of its own Planner - the Plan method there - as its stored stream keeps the call.
            var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.InstanceDirectory("think", "a9"), new Masking());
            await stream.EmitAsync(new ToolCallStarted("v1", DssHarness.Core.Agents.Runtime.AgentTools.ViewFile, AgentToolRunner.Harness));
            await stream.EmitAsync(new ToolCallFinished("v1", true, TimeSpan.Zero, """{"path":"src/Planner.cs","start_line":5,"end_line":8}""", "5\t    public int Plan()\n6\t    {\n7\t        return 1;\n8\t    }"));
            stream.Dispose();
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(), prompt: "Plan the work on the Planner."), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal("a9", result.Graph!["view"]!.GetValue<string>());

        var asked = agents.Asked.Single();
        PathAssert.Same(asked.Workspace.WorkingDirectory, asked.Graph!.Tool!.Queries.Tree);
        Assert.Equal(("src/Planner.cs", (string?)null), mapped);
        var plan = Assert.Single(declared!.Cards, card => card.Name == "Plan");
        Assert.Equal((5, 8), (plan.Start, plan.End));

        var set = kit.Harness.OrchestrationStore.ReadWorkingSet(kit.Layout.InstanceDirectory("think", "a9"))!;
        var read = Assert.Single(set.Nodes, node => node.Uses.Contains(DssHarness.Core.Codebase.WorkingSetUses.Read));
        Assert.Equal(("src/Planner.cs", (int?)5, (int?)8), (read.Path, read.Start, read.End));
    }

    /// <summary>
    /// A reason step's pack is seeded from what the run handed its prompt - the values its template was filled with -
    /// never from the template's own words, which every run of the workflow is given alike: the template here names the
    /// Planner, which the tree declares, and the value it was filled with names the ledger alone, so the pack holds the
    /// ledger and none of the Planner. Seeded from the whole filled prompt, the template's word was a seed.
    /// </summary>
    [Fact]
    public async Task AStepsPack_IsSeededFromTheValuesItsPromptWasFilledWith_NeverTheTemplatesOwnWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit, (Path.Combine("docs", "ledger.md"), "# Ledger\n\nWhat was spent.\n"));
        const string Template = "Before anything, read how the Planner plans; then do this: {task}";
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { ["task"] = JsonValue.Create("add a line to `docs/ledger.md`") };
        var run = Graphing(kit, Graphed()) with
        {
            Prompts = new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal) { ["prompt"] = Filled(Template, values) },
            PromptValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["prompt"] = ["add a line to `docs/ledger.md`"] },
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        var pack = PulledPack(agents, asked);
        Assert.Contains("Before anything, read how the Planner plans", asked.Prompt, StringComparison.Ordinal);
        Assert.Contains("docs/ledger.md", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("Planner", pack, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reason step the engine reads the classes of the work item it is an instance of for - under <c>classes</c>,
    /// where its prompt reads <c>{input.item.classes}</c> - is served a pack seeded from every site and home of those
    /// classes, so a fresh agent holds every site's declaration, not only those near the defect: the home's and each
    /// site's declaration is in the pack, said by why it is a seed.
    /// </summary>
    [Fact]
    public async Task AStepTheEngineReadsTheItemsClassesFor_IsServedAPackSeededFromEverySiteAndHome()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit, (Path.Combine("src", "Keys.cs"), "namespace Demo;\n\npublic static class Keys\n{\n    public static string TokenOf(string key) => key;\n}\n"));

        var classes = JsonNode.Parse(
            """
            [{"id": "C1", "invariant": "a plan's token is read one way", "home": {"path": "src/Planner.cs", "symbol": "Plan", "exists": true},
              "sites": [{"path": "src/Planner.cs", "symbol": "Plan", "decides": "the plan", "then": "home"},
                        {"path": "src/Keys.cs", "symbol": "TokenOf", "decides": "the token", "then": "reads-home"}]}]
            """);

        var run = Graphing(kit, Graphed()) with
        {
            Read = new Dictionary<string, FlowValue>(StringComparer.Ordinal) { ["classes"] = FlowValue.Of(classes) },
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);

        var pack = PulledPack(agents, agents.Asked.Single());

        Assert.Contains("member public int Plan() | src/Planner.cs", pack, StringComparison.Ordinal);
        Assert.Contains("member public static string TokenOf(string key) | src/Keys.cs", pack, StringComparison.Ordinal);
        Assert.Contains("| the home of a class the item closes", pack, StringComparison.Ordinal);
        Assert.Contains("| a site of a class the item closes", pack, StringComparison.Ordinal);
        Assert.Contains("2 declaration(s) at the sites and homes of the classes it is to close", pack, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reason step of a repository that declares legs is given the measure tool: each call answered through the test
    /// service, as any leg is run - the leg it names, built as its configuration declares, given the tests it names -
    /// in the tree of its own the step's agent that only reads is given, at the main checkout's HEAD, so no fold in flight
    /// changes what it measures and no copy is made; its verdict spelt as the ledger spells it, and its ledger kept in the call's own records of the
    /// step's directory, by the call's id, with where the run's records are - the commit's .harness-config read from the
    /// run's own copy of it, in committed/ of the run's directory, never from the call's records, and a step that starts in
    /// the directory started in the call's own copy of it, in committed/ of the call's records. A call naming a test by
    /// nothing, or a leg that is not declared, is answered unmeasured with the reason, nothing run - the first judged at the
    /// call's door, nothing of it written in its records. Red where a step's leg tools keep the copy elsewhere
    /// (ReasonStepRunner, OrchestratorLayout.CommittedDirectory), give the call no copy of its own
    /// (FlowLegTools.CheckedAsync), or write it out before the call's names are judged (FlowLegTools.MeasuredAsync).
    /// </summary>
    [Fact]
    public async Task AStepOfARepositoryThatDeclaresLegs_IsGivenTheMeasureTool_AnsweredAsAnyLegIsRun()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        var tests = new MeasuredTests();

        var result = await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed(head: "priority: 5\n")), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        // The leg tools beside it: build_leg, and no run_runner where the repository declares no runner.
        Assert.NotNull(asked.Legs?.Measure);
        Assert.NotNull(asked.Legs.Build);
        Assert.Null(asked.Legs.RunRunner);

        var step = kit.Layout.InstanceDirectory("think", "a9");
        var records = AgentMeasureSupport.RecordsOf(step, "toolu_1");
        var answer = await asked.Legs!.Measure!(new AgentMeasureCall("toolu_1", "windows", ["TheShape"], "windows / the plain form", records), Token);

        Assert.True(answer.Measured && answer.Passed, answer.Reason ?? answer.Detail);

        // The verdict spelt as the ledger and the help spell it, never the enum's own name.
        Assert.Equal("passed", answer.Verdict);
        Assert.Equal("the tests passed", answer.Detail);
        Assert.Null(answer.Red);

        var request = Assert.Single(tests.Asked);

        Assert.Equal(kit.Worktree("a9"), request.Directory);
        Assert.Equal(
            (Path.Combine(kit.Layout.Directory, DssHarness.Core.Repository.CommittedHarness.DirectoryName), Path.Combine(records, DssHarness.Core.Repository.CommittedHarness.DirectoryName, ".harness-config")),
            (Path.GetDirectoryName(request.Committed!.Root), request.Committed.StartsIn(Path.Combine(request.Committed.Tree, ".harness-config"), "Step 'look' of runner 'probe'")));
        Assert.Equal(["windows"], request.LegNames);
        Assert.Equal(["TheShape"], Assert.IsType<DssHarness.Core.Testing.Affected.NamedTestsAsk>(request.Tests).Tests);
        Assert.Empty(request.Filters);
        Assert.False(request.LocalCopy);

        // Asked of the machine's dispatch queue at the run's priority, as its step's own legs would be.
        Assert.Equal(5, request.Priority);

        // Where its run's records are, and its ledger kept in the call's own records under the step's directory, by the
        // call's id - none of a red leg's logs, for its one leg passed.
        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(records, OrchestratorLayout.StepLedgerFileName)))!;

        Assert.StartsWith("/runs/", answer.RunDirectory, StringComparison.Ordinal);
        Assert.Equal(answer.RunDirectory, ledger["runDirectory"]!.GetValue<string>());
        Assert.Equal(["windows"], ledger["legs"]!.AsArray().Select(leg => leg!["leg"]!.GetValue<string>()));
        Assert.False(Directory.Exists(Path.Combine(records, OrchestratorLayout.StepLogsDirectoryName)));

        // A test named by nothing, and a leg that is not declared: unmeasured, with the reason, and nothing run.
        var blank = await asked.Legs.Measure!(new AgentMeasureCall("toolu_2", "windows", ["TheShape", " "], "windows / nothing", AgentMeasureSupport.RecordsOf(step, "toolu_2")), Token);

        Assert.False(blank.Measured);
        Assert.Equal("the tests the call names cannot be run: it names a test by nothing", blank.Reason);

        var noLeg = await asked.Legs.Measure!(new AgentMeasureCall("toolu_3", "linux", ["TheShape"], "linux", AgentMeasureSupport.RecordsOf(step, "toolu_3")), Token);

        Assert.False(noLeg.Measured);
        Assert.Equal("no leg 'linux' is declared: the run's legs are windows", noLeg.Reason);
        Assert.Single(tests.Asked);
        Assert.False(Directory.Exists(AgentMeasureSupport.RecordsOf(step, "toolu_2")));
    }

    /// <summary>
    /// An older issue an agent reports is asked of no model before the engine has run the red tests its evidence cites on the run's base
    /// commit, twice, the second time on the build that is there: none red there, and the triage ends unproven by an answer its own schema takes,
    /// no agent asked; else its agent is asked, told how each came out; a further attempt runs nothing again. One that cites no red test is asked at once. Red where the agent is asked first.
    /// </summary>
    [Theory]
    [InlineData("passed", "passed", true)]
    [InlineData("absent", "absent", true)]
    [InlineData("red", "red", false)]
    [InlineData("passed", "red", false)]
    [InlineData("unreported", "unreported", false)]
    public async Task AnIssueThatCitesARedTest_IsAskedOfNoModel_WhereTheBaseCommitDoesNotShowItRed(string first, string again, bool fallsAway)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        await kit.CreateReadingAgentAsync("reader");
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var issue = new FlowPreExistingReport("The shape is lost", "It is not kept.", "src/Shape.cs", "call 3: measure", Blocks: false, "more") { Cited = [new FlowCitedRed("windows", new DssHarness.Core.Testing.LegRedTest("TheShape"))] };
        var run = Run(kit, agent: "reader");
        run = run with { Step = run.Step with { Commit = start }, Place = run.Place! with { StartCommit = start }, Issue = issue };
        var tests = new MeasuredTests
        {
            Verdict = first == "red" || again == "red" ? DssHarness.Core.Execution.LegVerdict.Failed : DssHarness.Core.Execution.LegVerdict.Passed,
            Again = which => [new("TheShape", null, which % 2 == 1 ? first : again)],
        };

        var result = await Runner(kit, agents, tests: tests).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal([false, true], tests.Asked.Select(asked => asked.SkipBuild));
        Assert.All(tests.Asked, asked => Assert.Equal((kit.Worktree("reader"), "TheShape"), (asked.Directory, Assert.Single(asked.Again!("windows")!.Tests).Name)));

        if (fallsAway)
        {
            Assert.Empty(agents.Asked);
            Assert.Equal("unproven", result.Output!["course"]!.GetValue<string>());
            Assert.Empty(DssHarness.Core.Schemas.JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowTemplates.TextOf("schemas/pre-existing.schema.json")!)!, result.Output));
        }
        else
        {
            Assert.Contains("'TheShape' on leg 'windows': " + (first == again ? $"{first} both times." : $"{first}, then {again}."), Assert.Single(agents.Asked).Prompt, StringComparison.Ordinal);
        }

        _ = await Runner(kit, agents, tests: tests).RunAsync(run with { Attempt = 2 }, Token);
        Assert.Equal(2, tests.Asked.Count);

        var before = agents.Asked.Count;
        _ = await Runner(kit, agents, tests: tests).RunAsync(run with { Instance = "other", Issue = issue with { Cited = null } }, Token);
        Assert.Equal((2, before + 1), (tests.Asked.Count, agents.Asked.Count));
    }

    /// <summary>
    /// The red tests of an issue are read of the ledger of each measurement its evidence cites, each once, never of its words: a call of
    /// another tool, a measurement that left no ledger and a citation of no call name none. Red where a report must name its tests itself.
    /// </summary>
    [Fact]
    public async Task TheRedTestsOfAnIssue_AreReadOfTheMeasurementsItCites()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        var tests = new MeasuredTests { Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Red = ["TheShape", "TheEdge"] };
        Assert.True((await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed()), Token)).Passed);
        var step = kit.Layout.InstanceDirectory("think", "a9");
        _ = await agents.Asked.Single().Legs!.Measure!(new AgentMeasureCall("toolu_1", "windows", ["TheShape"], "windows", AgentMeasureSupport.RecordsOf(step, "toolu_1")), Token);

        AgentCitedCall? Call(int number) => number switch
        {
            1 or 2 => new(number, "toolu_1", Path.GetFileName(step), AgentMeasureSupport.ToolName, "{}", "failed"),
            3 => new(3, "toolu_3", Path.GetFileName(step), AgentMeasureSupport.ToolName, "{}", "failed"),
            4 => new(4, "toolu_1", Path.GetFileName(step), "view_file", "{}", "3 lines"),
            _ => null,
        };

        IReadOnlyList<(string, string)> Cited(string evidence)
            => [.. ReportedReds.CitedIn(kit.Harness.FileSystem, JsonNode.Parse(evidence), Call, Path.GetDirectoryName(step)!).Select(red => (red.Leg, red.Test.Name))];

        Assert.Equal([("windows", "TheShape"), ("windows", "TheEdge")], Cited("""[{"call":1},{"call":2},"TheOther is red"]"""));
        Assert.Empty(Cited("""[{"call":3},{"call":4},{"call":9},"TheShape is red"]"""));

        var told = Assert.Single(FlowPreExistingReport.In(JsonNode.Parse("""{"preExisting":[{"title":"The shape","evidence":[{"call":1}],"reaches":"rare"}]}"""), evidence => ReportedReds.CitedIn(kit.Harness.FileSystem, evidence, Call, Path.GetDirectoryName(step)!)));
        Assert.Equal((2, false), (told.Cited!.Count, told.IsSmall));
    }

    /// <summary>
    /// A measure call's legs run as a leg step's do, under a process scope of the step's own - what they start bound is
    /// apart from the engine's terminal and recorded while it runs - whose records are kept in the reason step's own
    /// directory, where the next command over the run reads them, so a killed engine leaves none of the measurement's
    /// build or tests running unrecorded.
    /// </summary>
    [Fact]
    public async Task AMeasureCallsLegs_RunUnderAProcessScope_RecordingInTheStepsOwnDirectory()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        var tests = new MeasuredTests();

        var result = await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed()), Token);

        Assert.True(result.Passed, result.Error);

        var step = kit.Layout.InstanceDirectory("think", "a9");
        _ = await agents.Asked.Single().Legs!.Measure!(new AgentMeasureCall("toolu_1", "windows", [], "windows", AgentMeasureSupport.RecordsOf(step, "toolu_1")), Token);

        var record = Assert.IsType<DssHarness.Core.Processes.ProcessScope>(Assert.Single(tests.Scopes)).Record();
        var file = OrchestratorLayout.ChildFile(step, Environment.ProcessId);

        record.Placed(Environment.ProcessId, started: null, TestHost.AssemblyProgram, group: true);

        Assert.True(File.Exists(file), $"the scope's record is not at '{file}'");

        record.Ended();

        Assert.False(File.Exists(file));
    }

    /// <summary>
    /// A measure call's ledger is kept as its leg runs, as a leg step's is: written in the call's records as the leg's run
    /// begins, naming that run and its records, so an engine killed while the leg works leaves the measurement's run named
    /// where the next command over the run reads it; the run's end writes it whole.
    /// </summary>
    [Fact]
    public async Task AMeasureCallsLedger_IsKeptAsItsLegRuns()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        var step = kit.Layout.InstanceDirectory("think", "a9");
        var records = AgentMeasureSupport.RecordsOf(step, "toolu_1");
        var ledger = Path.Combine(records, OrchestratorLayout.StepLedgerFileName);
        DssHarness.Core.Execution.RunId? began = null;
        DssHarness.Core.Execution.LedgerDocument? asItBegan = null;
        var tests = new MeasuredTests
        {
            WhileItRuns = (request, run) =>
            {
                began = run;
                request.Watch!.Began(run, $"/runs/{run.Value}");
                asItBegan = DssHarness.Core.Execution.LedgerDocument.Read(File.ReadAllText(ledger));
            },
        };

        var result = await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed()), Token);

        Assert.True(result.Passed, result.Error);

        _ = await agents.Asked.Single().Legs!.Measure!(new AgentMeasureCall("toolu_1", "windows", [], "windows", records), Token);

        Assert.Equal((began!.Value, $"/runs/{began.Value}"), (asItBegan!.RunId, asItBegan.RunDirectory));
        Assert.Empty(asItBegan.Legs ?? []);
        Assert.Equal(["windows"], DssHarness.Core.Execution.LedgerDocument.Read(File.ReadAllText(ledger))!.Legs!.Select(leg => leg.Leg));
    }

    /// <summary>
    /// A measure call's answer is its leg's verdict as the one owner of what a verdict means reads it
    /// (<see cref="FlowLegVerdicts.ClassOf"/>): a red leg - its build or its tests failed - is measured and failed, with its
    /// entry as a leg step hands it - the lines it printed among it; every
    /// other verdict that is no pass measured nothing of the cell - a leg another run's lock refused, one skipped as
    /// unavailable or for a missing tool, one not admitted, stopped, whose inputs moved, or one whose filter matched no test
    /// - and is answered unmeasured, the leg's own words as why and the verdict spelt as the ledger spells it, with what
    /// it showed as unpassed: the same entry a red leg's is, by its one owner - the leg's last lines among it - kept in the
    /// call's answer as the agent is given it.
    /// </summary>
    [Theory]
    [InlineData(DssHarness.Core.Execution.LegVerdict.Failed, "test failed: 2 of 9 failed", true)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.RefusedLocked, "another run holds the lock of leg 'windows'", false)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.SkippedUnavailable, "agentPolicy.isolation is required and this machine has none", false)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.SkippedToolMissing, "ctest is not installed", false)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.NotAdmitted, "no heavy-leg slot was free in 60 minutes", false)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.Stopped, "the build was stopped from outside", false)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.InputsMoved, "src/a.cs changed while the tests ran", false)]
    [InlineData(DssHarness.Core.Execution.LegVerdict.Unwitnessed, "the filter matched no test", false)]
    public async Task AMeasureCall_IsAnsweredByWhatItsLegsVerdictMeans(DssHarness.Core.Execution.LegVerdict verdict, string detail, bool measured)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        var tests = new MeasuredTests { Verdict = verdict, Detail = detail };

        _ = await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed()), Token);

        var step = kit.Layout.InstanceDirectory("think", "a9");
        var answer = await agents.Asked.Single().Legs!.Measure!(new AgentMeasureCall("toolu_1", "windows", ["Shape"], "windows", AgentMeasureSupport.RecordsOf(step, "toolu_1")), Token);
        var display = DssHarness.Core.Execution.Verdicts.Display(verdict);

        Assert.Equal((measured, false, display, detail), (answer.Measured, answer.Passed, answer.Verdict, answer.Detail));
        Assert.Equal((measured, !measured), (answer.Red is not null, answer.Unpassed is not null));

        var entry = (answer.Red ?? answer.Unpassed)!;

        Assert.Equal(["last line of the run"], entry["tail"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Equal(("windows", display, detail), (entry["leg"]!.GetValue<string>(), entry["verdict"]!.GetValue<string>(), entry["detail"]!.GetValue<string>()));
        Assert.Equal(
            answer.Unpassed?.ToJsonString(),
            AgentMeasureSupport.Said(new AgentMeasureCall("toolu_1", "windows", ["Shape"], "windows", AgentMeasureSupport.RecordsOf(step, "toolu_1")), answer)["unpassed"]?.ToJsonString());
        Assert.Equal(measured ? "failed" : "unmeasured", answer.Result);
        Assert.Equal(measured ? null : $"the leg 'windows' came to {display}, which measures nothing of the cell: {detail}", answer.Reason);
        Assert.StartsWith("/runs/", answer.RunDirectory, StringComparison.Ordinal);
    }

    /// <summary>
    /// A measure call whose run something other than its leg ended - cut off, or reaching no leg's line - or that its use
    /// case refused is answered unmeasured with the run's own words, never failed; and one the agents' isolation refuses,
    /// where <c>agentPolicy.isolation</c> is required and this machine has none, is answered unmeasured saying so, with
    /// nothing run.
    /// </summary>
    [Fact]
    public async Task AMeasureCallItsLegDidNotEnd_OrThatWasRefused_IsAnsweredUnmeasuredWithWhy()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        var tests = new MeasuredTests { Cancelled = true };

        _ = await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed()), Token);

        var measure = agents.Asked.Single().Legs!.Measure!;
        var step = kit.Layout.InstanceDirectory("think", "a9");

        Task<AgentMeasureAnswer> MeasureAsync(string id) => measure(new AgentMeasureCall(id, "windows", [], "windows", AgentMeasureSupport.RecordsOf(step, id)), Token);

        var cut = await MeasureAsync("toolu_1");

        Assert.Equal((false, "unmeasured", "the run was cut off", string.Empty), (cut.Measured, cut.Result, cut.Reason, cut.Verdict));

        tests.Cancelled = false;
        tests.NoLine = true;
        var noLine = await MeasureAsync("toolu_2");

        Assert.Equal((false, "unmeasured", "the run passed"), (noLine.Measured, noLine.Result, noLine.Reason));

        tests.NoLine = false;
        tests.Refusal = new HarnessException(HarnessExit.Refused, "the tree 'main' is locked by another run");
        var refused = await MeasureAsync("toolu_3");

        Assert.Equal((false, "unmeasured", "the tree 'main' is locked by another run", (string?)null), (refused.Measured, refused.Result, refused.Reason, refused.RunDirectory));
        Assert.Equal(3, tests.Asked.Count);

        // The agents' isolation required and none here for what their work builds: nothing run, the call unmeasured saying why.
        var unisolated = new MeasuredTests();
        var isolatedAgents = new Agents();

        _ = await Runner(kit, isolatedAgents, isolation: TestIsolation.UnavailableToExecutions("this machine has no sandbox", "install one"), tests: unisolated).RunAsync(Graphing(kit, Graphed()), Token);

        var isolated = await isolatedAgents.Asked.Single().Legs!.Measure!(new AgentMeasureCall("toolu_4", "windows", [], "windows", AgentMeasureSupport.RecordsOf(step, "toolu_4")), Token);

        Assert.Equal(
            (false, "the measure call 'toolu_4' of 'think' is refused: agentPolicy.isolation is \"required\" and this machine has no sandbox, so nothing the agents wrote is built, tested or run here; install one. Nothing was run."),
            (isolated.Measured, isolated.Reason));
        Assert.Empty(unisolated.Asked);
    }

    /// <summary>
    /// A reason step whose agent has a worktree of its own - a builder in the item pipeline - measures in it: the leg
    /// the call names works on the worktree as a test step's does, and no copy is made. The repository's .harness-config is
    /// committed before the agent's worktree is made, as a call reads it as the worktree's HEAD holds it.
    /// </summary>
    [Fact]
    public async Task AStepWorkingInAnAgentsWorktree_MeasuresInIt_NoCopyMade()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        await kit.Harness.CommitAllAsync(kit.Main, "the harness", Token);
        var worktree = await kit.CreateAgentAsync("a1");
        var tests = new MeasuredTests();

        var result = await Runner(kit, agents, tests: tests).RunAsync(Graphing(kit, Graphed(), agent: "a1", made: false, prompt: "Go on."), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        Assert.Equal(worktree, asked.Workspace.Worktree);

        var answer = await asked.Legs!.Measure!(new AgentMeasureCall("toolu_1", "windows", [], "windows / the plain form", AgentMeasureSupport.RecordsOf(kit.Layout.InstanceDirectory("think", "a1"), "toolu_1")), Token);

        Assert.True(answer.Measured, answer.Reason);

        var request = Assert.Single(tests.Asked);

        Assert.Equal(worktree, request.Directory);
        Assert.False(request.LocalCopy);
        Assert.Empty(request.Filters);
    }

    /// <summary>A repository that declares no leg gives its reason steps no measure tool, for there is nothing to measure on.</summary>
    [Fact]
    public async Task ARepositoryThatDeclaresNoLeg_GivesItsReasonStepsNoMeasureTool()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);

        var result = await Runner(kit, agents).RunAsync(Graphing(kit, Graphed()), Token);

        Assert.True(result.Passed, result.Error);

        var legs = agents.Asked.Single().Legs!;
        Assert.Equal((null, null, null, null), (legs.Measure, legs.ListTests, legs.Build, legs.RunRunner));
        Assert.NotNull(legs.Programs);
    }

    /// <summary>
    /// A step whose agent is not given run - a read-only reviewer's definition says <c>capabilities: [read, web]</c> -
    /// is given no measure tool where the repository declares legs, by the one rule every client serves it by: a
    /// measurement builds and runs what it measures. Its launch is then asked to take no tool its server does not list.
    /// </summary>
    [Fact]
    public async Task AStepWhoseAgentRunsNoCommand_IsGivenNoMeasureTool_WhereTheRepositoryDeclaresLegs()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        WithLegs(kit);
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "reviewer.md"), "---\nname: reviewer\ndescription: reviews\ncapabilities: [read, web]\n---\nYou review.\n");
        var reviewer = new WorkflowStep { Name = "think", Type = "reason", Agent = "reviewer", Prompt = "prompts/plan.md", Outputs = "schemas/plan.schema.json" };

        var result = await Runner(kit, agents).RunAsync(Graphing(kit, Graphed()) with { Step = reviewer }, Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        Assert.Equal([AgentCapability.Read, AgentCapability.Web], asked.Ground!.Capabilities);
        Assert.Null(asked.Legs);
    }

    /// <summary>
    /// A step that works in an agent's worktree is served its graph through a request of that worktree's view: the changes
    /// its change-first pack leads with are the worktree's own work against its base - not the main checkout's - and the
    /// view it is served is the agent's.
    /// </summary>
    [Fact]
    public async Task AStepWorkingInAnAgentsWorktree_IsServedItsOwnWorktreesChanges()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit);
        var worktree = await kit.CreateAgentAsync("a1");

        // The agent's own work: Plan answers otherwise in its worktree, the main checkout as it was.
        OrchestrationKit.Write(worktree, Path.Combine("src", "Planner.cs"), PlannerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit) with { Worktree = new DssHarness.Core.Codebase.CodebaseGraphWorktree("a1", worktree) }, Token);

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph)
            .RunAsync(Graphing(kit, Graphed(think: "    graphFrom: changes\n"), agent: "a1", made: false, prompt: "Go on."), Token);

        Assert.True(result.Passed, result.Error);

        var pack = PulledPack(agents, agents.Asked.Single());

        Assert.Equal("a1", result.Graph!["view"]!.GetValue<string>());
        Assert.True(pack.Contains("1 file(s) differing from its base", StringComparison.Ordinal), $"the pack does not lead with the worktree's change:\n{pack}");
        Assert.Contains("\nchanged:\n", pack, StringComparison.Ordinal);
        Assert.Contains("member public int Plan() | src/Planner.cs:5-8", pack, StringComparison.Ordinal);
    }

    /// <summary>
    /// Change-first in a work item, after a refresh: the item's agent is handed what another item folded and committed,
    /// and its step is still served the item's own change alone - the other item's is in its worktree, and is the other
    /// item's. Red where the worktree is compared with the agent's base, which no refresh moves.
    /// </summary>
    [Fact]
    public async Task AnItemsStepAfterARefresh_IsServedTheItemsOwnChanges_NeverTheFoldItsAgentWasHanded()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Pricer.cs"), PricerSource));
        var items = new ItemSteps(kit);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var others = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(mine, Path.Combine("src", "Planner.cs"), PlannerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        OrchestrationKit.Write(others, Path.Combine("src", "Pricer.cs"), PricerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "the other item's work", Token);

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(OrchestrationKit.Read(kit.Main, Path.Combine("src", "Pricer.cs")), OrchestrationKit.Read(mine, Path.Combine("src", "Pricer.cs")));
        Assert.Contains("member public int Plan() | src/Planner.cs:5-8", Assert.Single(await ItemChangedAsync(kit, agents, ItemSteps.One, "a1")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Change-first in a work item, after a seed of uncommitted work: the item's agent is made with what another item
    /// folded and nobody committed, and its step is served the item's own change alone. Red where the worktree is compared
    /// with the agent's base, which does not hold that work.
    /// </summary>
    [Fact]
    public async Task AnItemsStepWhoseAgentWasSeededWithUncommittedWork_IsServedTheItemsOwnChangesAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Pricer.cs"), PricerSource));
        var items = new ItemSteps(kit);
        var others = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(others, Path.Combine("src", "Pricer.cs"), PricerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Path.Combine("src", "Planner.cs"), PlannerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));

        Assert.Equal(OrchestrationKit.Read(kit.Main, Path.Combine("src", "Pricer.cs")), OrchestrationKit.Read(mine, Path.Combine("src", "Pricer.cs")));
        Assert.Contains("member public int Plan() | src/Planner.cs:5-8", Assert.Single(await ItemChangedAsync(kit, agents, ItemSteps.One, "a1")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Change-first in a work item, after a rebase past the item's own fold: the item's work is folded and committed, and
    /// its agent's base moved onto that commit - its worktree holds nothing its base does not - and its step is still
    /// served what the item changed, with no line of it, for what a fold recorded is told by its declaration. Red where
    /// the worktree is compared with the base it was moved to.
    /// </summary>
    [Fact]
    public async Task AnItemsStepAfterARebasePastItsOwnFold_IsStillServedWhatTheItemFolded()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Pricer.cs"), PricerSource));
        var items = new ItemSteps(kit);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Path.Combine("src", "Planner.cs"), PlannerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await kit.Harness.CommitAllAsync(kit.Main, "the item's own work", Token);
        var was = kit.Record("a1").Base;

        await items.RebaseAsync($"{ItemSteps.One}.rebase", "a1");

        var changed = Assert.Single(await ItemChangedAsync(kit, agents, ItemSteps.One, "a1"));

        Assert.NotEqual(was, kit.Record("a1").Base);
        Assert.Contains("member public int Plan() | src/Planner.cs:5-8", changed, StringComparison.Ordinal);
        Assert.EndsWith(" | changed", changed, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step of a work item whose agent only reads - a review of the item in a tree of its own - is served the item's own
    /// changes alone, where a step of no item is served every item's since the run began: what such a step works over.
    /// </summary>
    [Fact]
    public async Task AReadingStep_IsServedItsItemsChanges_AndOneOfNoItem_EveryItems()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit, (Path.Combine("src", "Pricer.cs"), PricerSource));
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var items = new ItemSteps(kit);
        OrchestrationKit.Write(await items.AgentAsync(ItemSteps.One, "a1"), Path.Combine("src", "Planner.cs"), PlannerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        OrchestrationKit.Write(await items.AgentAsync(ItemSteps.Two, "a2"), Path.Combine("src", "Pricer.cs"), PricerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "both items' work", Token);

        async Task<IReadOnlyList<string>> ReadingAsync(string instance, string reader)
        {
            var run = Graphing(kit, Graphed(think: "    graphFrom: changes\n"), instance: instance, agent: reader, prompt: "Go on.");
            var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run with { Place = run.Place! with { StartCommit = start, StartTree = DssHarness.Core.Repository.TreeDirectories.Of(start, []) } }, Token);

            Assert.True(result.Passed, result.Error);
            return ChangedIn(PulledPack(agents, agents.Asked[^1]));
        }

        Assert.Contains("member public int Plan() | src/Planner.cs:5-8", Assert.Single(await ReadingAsync($"{ItemSteps.One}.review", "r1")), StringComparison.Ordinal);
        Assert.Contains("member public int Price() | src/Pricer.cs:5-8", Assert.Single(await ReadingAsync($"{ItemSteps.Two}.review", "r2")), StringComparison.Ordinal);
        Assert.Equal(2, (await ReadingAsync("final-review", "r3")).Count);
    }

    /// <summary>
    /// A declaration an item changed more than once is told once, as its step's view holds it: added where the item added
    /// it, whatever it made of it since, and with no lines where any of its changes was folded, or is another worktree's
    /// than the view's. One the view does not hold, which the item only changed, is not told as taken out: another took it
    /// out.
    /// </summary>
    [Fact]
    public async Task AnItemsStep_IsToldEachDeclarationOnce_AsItsViewHoldsIt_AndNothingAnotherTookOut()
    {
        const string Ready = "    public int Ready() => 1;\n";
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        var shop = PricerSource.Replace("Pricer", "Shop", StringComparison.Ordinal).Replace("Price", "Open", StringComparison.Ordinal);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Pricer.cs"), PricerSource), (Path.Combine("src", "Shop.cs"), shop));
        var items = new ItemSteps(kit);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        // Each line without the id and the digest of what the view holds of it, and without the mark of a file whose names its
        // compiler did not bind, which every C# file of no project bears.
        static IEnumerable<string> Told(IEnumerable<string> lines)
            => lines.Select(line => line.Split(" | ") is [var declared, var at, "dynamic", var said] ? $"{declared[(declared.IndexOf(' ', StringComparison.Ordinal) + 1)..]} | {at.Split(' ')[0]} | {said}" : line);

        static string Planner(string answer, string more) => PlannerSource.Replace("return 1;", $"return {answer};", StringComparison.Ordinal)[..^2] + more + "}\n";

        OrchestrationKit.Write(mine, Path.Combine("src", "Planner.cs"), Planner("2", Ready));
        OrchestrationKit.Write(mine, Path.Combine("src", "Pricer.cs"), PricerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        var others = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(others, Path.Combine("src", "Pricer.cs"), "namespace Demo;\n\npublic sealed class Pricer\n{\n}\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "both items' work", Token);
        OrchestrationKit.Write(mine, Path.Combine("src", "Planner.cs"), Planner("3", Ready.Replace("1", "2", StringComparison.Ordinal)));
        OrchestrationKit.Write(mine, Path.Combine("src", "Shop.cs"), shop.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);

        var here = await ItemChangedAsync(kit, agents, ItemSteps.One, "a1");
        var reading = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph)
            .RunAsync(Graphing(kit, Graphed(think: "    graphFrom: changes\n"), instance: $"{ItemSteps.One}.review", agent: "r1", prompt: "Go on."), Token);

        Assert.True(reading.Passed, reading.Error);
        Assert.Equal(
            [
                "member public int Plan() | src/Planner.cs:5-8 | changed",
                "member public int Ready() | src/Planner.cs:9-9 | added",
                "member public int Price() | src/Pricer.cs:5-8 | changed",
                "member public int Open() | src/Shop.cs:5-8 | changed at 7",
            ],
            Told(here));
        Assert.Equal(
            [
                "member public int Plan() | src/Planner.cs:5-8 | changed",
                "member public int Ready() | src/Planner.cs:9-9 | added",
                "member public int Open() | src/Shop.cs:5-8 | changed",
            ],
            Told(ChangedIn(PulledPack(agents, agents.Asked[^1]))));
    }

    /// <summary>
    /// A step of a work item is told what the item took out by its file, with no lines of a commit it is told from, and
    /// what cannot be told of the item as what could not be compared - a file's, and one of no one file - so its pack
    /// never says nothing else changed.
    /// </summary>
    [Fact]
    public async Task AnItemsStep_IsToldWhatItTookOut_AndEachDoubt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Pricer.cs"), PricerSource));
        var items = new ItemSteps(kit);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        File.Delete(Path.Combine(mine, "src", "Pricer.cs"));
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        var told = await ItemPackAsync(kit, agents, ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Path.Combine("src", "Planner.cs"), PlannerSource.Replace("return 1;", "return 2;", StringComparison.Ordinal));
        var byHand = await kit.FoldAsync("a1", apply: true);
        File.Delete(kit.Layout.OwnChangesFile("f1"));

        var doubted = (await ItemPackAsync(kit, agents, ItemSteps.One, "a1")).Split('\n');

        Assert.True(byHand.Succeeded, OrchestrationKit.Describe(byHand));
        Assert.Equal(["removed type Demo.Pricer | was in src/Pricer.cs"], ChangedIn(told));
        Assert.Contains(", 1 file(s) its work item changed itself; packed from those changes first - 1 declaration(s) added, changed or taken out, ", told, StringComparison.Ordinal);
        Assert.Contains(
            $", 1 file(s) its work item changed itself; 1 changed file(s) could not be compared and 1 doubt(s) of what it changed, each listed under '{DssHarness.Core.Codebase.CodebaseContextPack.NotCompared}', so packed from the task: ",
            doubted[0],
            StringComparison.Ordinal);
        Assert.Equal(
            [
                DssHarness.Core.Codebase.CodebaseContextPack.NotCompared,
                "src/Planner.cs (a command run by hand took what agent 'a1' changed there ('m1'), and kept nothing of it)",
                "any file (what 'f1' took of agent 'a1' is not known: its record is gone)",
            ],
            doubted[1..4]);
    }

    /// <summary>
    /// A reason step whose graph is map is given the run's repository map - made once, from the base as it stands when the
    /// first step of its ground is pushed it, kept in <c>graph/map.md</c> with what it was made from in
    /// <c>graph/map.json</c> - as the <c>&lt;repository-map&gt;</c> part ahead of its pack. The base moves - a fold lands
    /// - and the map does not: a step after it, the run resumed, is given the same bytes, so a client that caches a
    /// prefix reads the map from the cache.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseGraphIsMap_IsGivenTheRunMap_MadeOnceAndReadAsItIs()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var run = Graphing(kit, Graphed(think: "    graph: map\n"));

        var first = await runner.RunAsync(run, Token);

        Assert.True(first.Passed, first.Error);

        var asked = agents.Asked.Single();

        Assert.NotNull(asked.Map);
        Assert.Contains("the graph tool answers for the tree as it is now", asked.Map, StringComparison.Ordinal);
        Assert.True(File.Exists(kit.Layout.GraphMapFile), "the map was not kept");
        Assert.True(File.Exists(kit.Layout.GraphMapMetaFileOf(reads: null)), "what the map was made from was not kept");
        Assert.True(first.Graph!["mapTokens"]!.GetValue<int>() > 0, "the map's tokens are not in the step's figures");

        var promptLine = Assert.IsType<GraphPromptLine>(Assert.Single(LinesOf(kit, "think")));
        Assert.Equal(DssHarness.Core.Codebase.EstimatedTokens.Of(asked.Map!), promptLine.MapTokens);

        // The base moves - as a fold lands its work in the tree and the graph is synced again - and the map does not:
        // the step after reads the same bytes, made once.
        var kept = File.ReadAllText(kit.Layout.GraphMapFile);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Other.cs"), "namespace Demo;\n\npublic sealed class Other\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "more code", Token);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);

        var second = await runner.RunAsync(run with { Visit = 2 }, Token);

        Assert.True(second.Passed, second.Error);

        Assert.Equal(asked.Map, agents.Asked[^1].Map);
        Assert.Equal(kept, File.ReadAllText(kit.Layout.GraphMapFile));
    }

    /// <summary>
    /// A run's map of several pages is made once and kept whole: every step of its ground whose graph is map is given its
    /// first page as it was kept - the bytes a client caches, the same after the base moved - the pages after it are kept
    /// beside it, and a step whose graph is tools, pushed none of it, is offered the graph's <c>map</c>, whose page 1 is
    /// the kept page 1 and page 2 the kept page 2, the step reading the count from the kept first page. Red where a step
    /// is given a map made again, the pages after the first are not kept, or <c>map</c> is not offered.
    /// </summary>
    [Fact]
    public async Task AMapOfSeveralPages_IsGivenEveryStepAsKept_ItsPagesAskedOfTheGraphsMap()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Alpha.cs"), "namespace Demo;\n\npublic sealed class Alpha\n{\n}\n"), (Path.Combine("src", "Beta.cs"), "namespace Demo;\n\npublic sealed class Beta\n{\n}\n"));
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var definition = Graphed(head: "codebaseGraph:\n  mapTokens: 30\n", think: "    graph: map\n", after: "  - name: look\n    type: reason\n    dependsOn: [codebase]\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var run = Graphing(kit, definition);

        var first = await runner.RunAsync(run, Token);

        // The base moves - a fold lands - and the map does not: a map made again would count the file the fold added.
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Other.cs"), "namespace Demo;\n\npublic sealed class Other\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "more code", Token);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);

        var second = await runner.RunAsync(run with { Visit = 2 }, Token);
        var looked = await runner.RunAsync(Graphing(kit, definition, "look"), Token);

        Assert.True(first.Passed, first.Error);
        Assert.True(second.Passed, second.Error);
        Assert.True(looked.Passed, looked.Error);

        // Every page of the map is kept, page 1 in map.md naming how many there are.
        var kept = File.ReadAllText(kit.Layout.GraphMapFile);
        var pages = DssHarness.Core.Codebase.CodebaseRepositoryMap.PagesOf(kept);
        var next = kit.Harness.OrchestrationStore.MapPage(kit.Layout, reads: null, pages, 2).Text;

        Assert.True(pages > 1, kept);
        Assert.EndsWith($"\nmap page 1 of {pages} · the rest is on the pages after it, which a step whose graph is tools asks the graph for", kept, StringComparison.Ordinal);
        Assert.Equal([kept, kept, null], agents.Asked.Select(asked => asked.Map));
        Assert.Equal([false, false, true], agents.Asked.Select(asked => asked.Graph?.Operations?.Contains(GraphOp.Map) ?? false));

        var later = agents.Asked[^1].Graph!;
        var one = await later.Tool!.RunAsync(new JsonObject { ["op"] = "map", ["page"] = 1 }, later.Operations!, Token);
        var answer = await later.Tool.RunAsync(new JsonObject { ["op"] = "map", ["page"] = 2 }, later.Operations!, Token);

        Assert.Equal((GraphToolOutcome.Answered, kept), (one.Outcome, one.Text));
        Assert.Equal((GraphToolOutcome.Answered, next), (answer.Outcome, answer.Text));
        Assert.StartsWith("repository map page 2\n", answer.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The map is made once for each ground of reads the run's steps share: a step whose read rules deny a file is given a
    /// map - pushed, its graph map -
    /// map of its own, kept beside the run's and named by a digest of those rules, which holds no declaration of that
    /// file - while the steps no read rule narrows share the run's, which lists it.
    /// </summary>
    [Fact]
    public async Task AStepWhoseReadsDenyAFile_IsGivenAMapThatHoldsNoneOfItsDeclarations()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Keys.cs"), "namespace Demo;\n\npublic static class Keys\n{\n    public const string Token = \"t\";\n}\n"));
        var definition = Graphed(think: "    graph: map\n", after: "  - name: look\n    type: reason\n    dependsOn: [codebase]\n    graph: map\n    restrictions: [\"Read(src/Keys.cs)\"]\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);

        var open = await runner.RunAsync(Graphing(kit, definition), Token);
        var narrowed = await runner.RunAsync(Graphing(kit, definition, "look"), Token);

        Assert.True(open.Passed, open.Error);
        Assert.True(narrowed.Passed, narrowed.Error);

        Assert.Contains("class Keys | src/Keys.cs", agents.Asked[0].Map, StringComparison.Ordinal);
        Assert.DoesNotContain("src/Keys.cs", agents.Asked[1].Map, StringComparison.Ordinal);
        Assert.Contains("class Planner | src/Planner.cs", agents.Asked[1].Map, StringComparison.Ordinal);

        // Each kept on its own, every page of it: the run's for the steps no rule narrows, the narrowed steps' named by
        // their rules - the pages after the first in one file beside it - and no page of the
        // narrowed one lists the file its steps may not read.
        var firsts = Directory.EnumerateFiles(kit.Layout.GraphDirectory, "map*.md").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, firsts.Count);
        Assert.Equal("map.md", firsts[^1]);

        var count = DssHarness.Core.Codebase.CodebaseRepositoryMap.PagesOf(agents.Asked[1].Map!);
        var narrowedPages = Enumerable.Range(1, count).Select(page => kit.Harness.OrchestrationStore.MapPage(kit.Layout, Path.GetFileNameWithoutExtension(firsts[0])["map-".Length..], count, page).Text).ToList();
        Assert.Equal(agents.Asked[1].Map, narrowedPages[0]);
        Assert.All(narrowedPages, page => Assert.DoesNotContain("src/Keys.cs", page!, StringComparison.Ordinal));
    }

    /// <summary>
    /// A run's map lists first what the run's inputs are about, as the place each step is handed says them - never read from
    /// the run's record of its steps, which is none here: of two alike declarations, the one the request names.
    /// </summary>
    [Fact]
    public async Task ARunsMap_IsRankedByTheInputsItWasStartedWith_AsItsPlaceSaysThem()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Aardvark.cs"), "namespace Demo;\n\npublic sealed class Aardvark\n{\n}\n"), (Path.Combine("src", "Zebra.cs"), "namespace Demo;\n\npublic sealed class Zebra\n{\n}\n"));
        var run = Graphing(kit, Graphed(think: "    graph: map\n"));

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph)
            .RunAsync(run with { Place = run.Place! with { Inputs = new Dictionary<string, string>(StringComparer.Ordinal) { ["request"] = "Feed the zebra." } } }, Token);

        Assert.True(result.Passed, result.Error);

        var map = agents.Asked.Single().Map!;
        Assert.InRange(map.IndexOf("class Zebra", StringComparison.Ordinal), 0, map.IndexOf("class Aardvark", StringComparison.Ordinal));
    }

    /// <summary>
    /// A map that cannot be kept - its file in the way - never fails the step: it is said, and a step whose graph is map
    /// is pushed its pack without a map, and a step with the tool is told why as it asks for a page; the next to need it tries again.
    /// </summary>
    [Fact]
    public async Task AMapThatCannotBeKept_IsSaid_AndTheStepGoesOnWithoutIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        Directory.CreateDirectory(kit.Layout.GraphMapFile);
        var definition = Graphed(think: "    graph: map\n", after: "  - name: look\n    type: reason\n    dependsOn: [codebase]\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);

        var result = await runner.RunAsync(Graphing(kit, definition).ByKey(), Token);
        var looked = await runner.RunAsync(Graphing(kit, definition, "look"), Token);

        Assert.True(result.Passed, result.Error);
        Assert.True(looked.Passed, looked.Error);

        var asked = agents.Asked[0];

        Assert.Null(asked.Map);
        Assert.False(string.IsNullOrEmpty(asked.Codebase));

        var refused = await agents.Asked[1].Graph!.Tool!.RunAsync(new JsonObject { ["op"] = "map", ["page"] = 1 }, agents.Asked[1].Graph!.Operations!, Token);
        Assert.NotEqual(GraphToolOutcome.Answered, refused.Outcome);
        Assert.Contains(kit.Layout.GraphMapFile, refused.Text, StringComparison.Ordinal);
        Assert.Contains($"the repository map of run 'o1' was not made or read for 'think': ", kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, result.Graph!["mapTokens"]!.GetValue<int>());
    }

    /// <summary>
    /// A step whose graph cannot be read for it at all - here its process cannot be named among the graph's syncs under
    /// way, their directory refusing the write - goes on without a graph and says why in the refusal's own words, naming
    /// that directory: never the sentence for a graphify step that left no output, which the graph's records, there and
    /// reading, would make untrue. Red where the refusal is taken for a graph that is not there.
    /// </summary>
    [Fact]
    public async Task AStepWhoseGraphCannotBeHeld_GoesOnWithoutIt_SayingWhyInTheRefusalsWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenToWrite) && arguments?[0] is string path && path.StartsWith(kit.Layout.GraphSyncsDirectory, StringComparison.Ordinal))
            {
                throw new IOException("the disk is full");
            }
        };

        var result = await Runner(kit, agents, graphService: GraphOver(kit, files)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        // No graph at all: no part of it pushed, no tool, no figures - never the sentence a missing graph is served.
        var asked = agents.Asked.Single();
        Assert.Null(asked.Codebase);
        Assert.Null(asked.Map);
        Assert.Null(asked.Graph);
        Assert.Null(result.Graph);
        Assert.Contains(
            $"the codebase graph of run 'o1' was not served to 'think': the codebase graph of run 'o1' could not name this process among its syncs under way in '{kit.Layout.GraphSyncsDirectory}': the disk is full. The step goes on without it.",
            kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A base that cannot be read at all for a step's map - the file of its manifest the disk would not give - is said in
    /// its refusal's words, never taken for a base whose records do not read, and the step goes on without a map; a view
    /// that cannot be read at the step's end is said the same way, its working set made of no view. Red where either is
    /// taken in silence.
    /// </summary>
    [Fact]
    public async Task AMapsBaseAndAStepsEndingView_ThatCannotBeRead_AreSaidInTheirRefusalsWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var opened = 0;
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            // The step's view is read; each read of the base's manifest after it - the map's base, the view at the step's
            // end - is refused by the disk.
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] as string == kit.Layout.GraphManifestFile && Interlocked.Increment(ref opened) > 1)
            {
                throw new IOException("the disk is unreadable");
            }
        };

        var result = await Runner(kit, agents, graphService: GraphOver(kit, files)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var told = kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString();
        var unread = $"'{kit.Layout.GraphManifestFile}', {OrchestrationStore.GraphManifestKind}, could not be read: the disk is unreadable.";
        Assert.Null(agents.Asked.Single().Map);
        Assert.False(string.IsNullOrEmpty(agents.Asked.Single().Codebase));
        Assert.Contains($"the repository map of run 'o1' was not made or read for 'think': {unread} The step goes on without it; it is made where it is next pushed or asked for.", told, StringComparison.Ordinal);
        Assert.Contains($"the view of the codebase graph of 'think' was not read at its end: {unread} Its working set is made of no view: every node it holds is gone.", told, StringComparison.Ordinal);
    }

    /// <summary>
    /// A store of the kit's runs over its file system, whose disk would not give any of <paramref name="paths"/> to be read:
    /// the store a test gives a reader, so what it reads of those records through it fails, and nothing else.
    /// </summary>
    internal static OrchestrationStore Refusing(OrchestrationKit kit, params string[] paths) => Refusing(kit, 0, paths);

    /// <summary>
    /// A store of the kit's runs over its file system, whose disk gives each of <paramref name="paths"/> to be read
    /// <paramref name="given"/> times and refuses it after: the store a test gives a reader, so its later reads of those
    /// records through it fail, and nothing else.
    /// </summary>
    internal static OrchestrationStore Refusing(OrchestrationKit kit, int given, params string[] paths)
    {
        var reads = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead)
                && arguments?[0] is string path
                && paths.Contains(path, StringComparer.Ordinal)
                && reads.AddOrUpdate(path, 1, (_, read) => read + 1) > given)
            {
                throw new IOException("the disk is unreadable");
            }
        };

        return new OrchestrationStore(files, kit.Harness.Output);
    }

    /// <summary>
    /// A step whose run's state the disk would not give - its <c>flow.json</c> unreadable - is served its graph by what the
    /// engine handed it of the run alone, never reading the run's state back (<see cref="FlowStepRun.Held"/>): where the run
    /// holds no record of its graphify step, the step is told so, as any step of such a run is, and nothing is said of a
    /// state it never read. Red where the step reads the run's state for its graph.
    /// </summary>
    [Fact]
    public async Task AStepWhoseRunsStateCannotBeRead_IsServedByWhatTheEngineHandedIt_NeverReadingItBack()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph, store: Refusing(kit, kit.Layout.FlowFile)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();
        Assert.Equal("(step 'codebase' left no output: it has not run)", asked.Codebase);
        Assert.DoesNotContain(kit.Layout.FlowFile, kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's map, whose terms are taken from the run's inputs, is made of what the engine handed the step of the run
    /// (<see cref="FlowStepRun.Held"/>) - never of the run's state read back - so a <c>flow.json</c> the disk would not give
    /// loses neither the map nor the graph, and nothing is said of it. Red where the map's making reads the run's state.
    /// </summary>
    [Fact]
    public async Task AMapWhoseRunsStateCannotBeRead_IsMadeOfWhatTheEngineHandedTheStep_NothingLost()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph, store: Refusing(kit, kit.Layout.FlowFile)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();
        Assert.False(string.IsNullOrEmpty(asked.Map));
        Assert.False(string.IsNullOrEmpty(asked.Codebase));
        Assert.DoesNotContain(kit.Layout.FlowFile, kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's map already made is read as it was made, whatever the run's state: what only its making needs - the run's
    /// task terms, read from <c>flow.json</c> - is read only where it is made, so a <c>flow.json</c> the disk would not give
    /// never loses a map there is. Red where the run's state is read before the map is looked for.
    /// </summary>
    [Fact]
    public async Task AMapAlreadyMade_IsReadAsItWasMade_ThoughTheRunsStateCannotBeRead()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);

        _ = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);
        var made = agents.Asked.Single().Map;
        Assert.False(string.IsNullOrEmpty(made));

        var again = new Agents();
        var result = await Runner(kit, again, graphService: kit.Harness.CodebaseGraph, store: Refusing(kit, kit.Layout.FlowFile)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(made, again.Asked.Single().Map);
        Assert.DoesNotContain("the repository map of run 'o1' was not made or read", kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The records a step's graph figures are gathered from at its end - its stored stream and its <c>graph.jsonl</c> - that
    /// cannot be read at all, the disk refusing each, are each said in the refusal's own words, never taken in silence for
    /// records that do not read, and the step's figures are gathered from what was and say they are partial, naming each.
    /// Red where either refusal is taken in silence.
    /// </summary>
    [Fact]
    public async Task AStepsGraphRecords_ThatCannotBeReadAtItsEnd_AreEachSaidInTheirRefusalsWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var directory = kit.Layout.InstanceDirectory("think", "a9");
        var stream = Path.Combine(directory, StoredStream.FileName);
        var lines = Path.Combine(directory, OrchestratorLayout.StepGraphFileName);

        // The step's stream is there by its end, as a client's events leave it.
        agents.Works = _ =>
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(stream, string.Empty);
            return Task.CompletedTask;
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph, store: Refusing(kit, stream, lines)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);
        Assert.NotNull(result.Graph);

        var told = kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString();
        var streamSaid = $"its stored stream could not be read: '{stream}', {OrchestrationStore.StepStreamKind}, could not be read: the disk is unreadable.";
        var linesSaid = $"its {OrchestratorLayout.StepGraphFileName} could not be read: '{lines}', {OrchestrationStore.GraphStepLinesKind}, could not be read: the disk is unreadable.";
        Assert.Contains($"the graph records of 'think' were not all read: {streamSaid} Its figures are partial, gathered from what was.", told, StringComparison.Ordinal);
        Assert.Contains($"the graph records of 'think' were not all read: {linesSaid} Its figures are partial, gathered from what was.", told, StringComparison.Ordinal);
        Assert.Equal(new System.Text.Json.Nodes.JsonArray(streamSaid, linesSaid).ToJsonString(), result.Graph!["partial"]!.ToJsonString());
    }

    /// <summary>
    /// A step's <c>graph.jsonl</c> that does not read as one at its end - a whole line no call is - is said, as a record that
    /// does not read, both in the step's output and on its figures, which say they are partial: never taken in silence for
    /// a step whose graph served nothing. A step whose records read says nothing of it. Red where the record is gathered as
    /// none in silence.
    /// </summary>
    [Fact]
    public async Task AStepsGraphLines_ThatDoNotReadAtItsEnd_AreSaid_AndItsFiguresSayTheyArePartial()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var directory = kit.Layout.InstanceDirectory("think", "a9");
        var lines = Path.Combine(directory, OrchestratorLayout.StepGraphFileName);

        // The step's graph.jsonl holds a whole line no call is by its end: one that wrote edited no node.
        agents.Works = _ =>
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(lines, "{\"kind\":\"call\",\"op\":\"find\",\"outcome\":\"Answered\",\"asked\":[],\"served\":[],\"edited\":[]}\n{\"kind\":\"call\",\"op\":\"edit\",\"outcome\":\"Wrote\",\"asked\":[],\"served\":[],\"edited\":[]}\n");
            return Task.CompletedTask;
        };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var said = $"its {OrchestratorLayout.StepGraphFileName} does not read: '{lines}' is {OrchestrationStore.GraphStepLinesKind}, and does not read as one: line 2: a call that wrote edited one node and names the lines it wrote, and one that wrote nothing neither.";
        Assert.Contains(
            $"the graph records of 'think' were not all read: {said} Its figures are partial, gathered from what was.",
            kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
        Assert.Equal(new System.Text.Json.Nodes.JsonArray(said).ToJsonString(), result.Graph!["partial"]!.ToJsonString());
        Assert.Equal(0, result.Graph["calls"]!.GetValue<int>());
    }

    /// <summary>
    /// The refusal of a lock another user on this machine holds, as the machine-wide lock gives it
    /// (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>), with the exit code a record that does
    /// not read refuses with too: what a test raises where the lock of the graph's journal would be refused, which no test
    /// can make another user hold.
    /// </summary>
    internal static HarnessException LockOfAnotherUser()
        => Assert.Throws<HarnessException>(() => DssHarness.Core.Platform.MachineWideMutex.Open(
            @"Global\dss-harness-test-another-users-lock",
            "a test's subject",
            new DssHarness.Core.Platform.MutexOpener(_ => throw new UnauthorizedAccessException(),
            TimeProvider.System)));

    /// <summary>
    /// A step whose graph cannot be read for it because a lock of the graph's journal belongs to another user on this
    /// machine - refused with the exit code a record that does not read refuses with - goes on without a graph and says
    /// why in the lock's own words: the refusal is no graph whose records do not read, so the step is never served a
    /// sentence for a graph that is not there. Red where the refusal is told by its exit code.
    /// </summary>
    [Fact]
    public async Task AStepWhoseGraphsLockAnotherUserHolds_GoesOnWithoutIt_SayingWhyInTheLocksWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var locked = LockOfAnotherUser();
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            // Where the step's read names its process among the graph's syncs, inside the journal's section.
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenToWrite) && arguments?[0] is string path && path.StartsWith(kit.Layout.GraphSyncsDirectory, StringComparison.Ordinal))
            {
                throw locked;
            }
        };

        var result = await Runner(kit, agents, graphService: GraphOver(kit, files)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();
        Assert.Equal(HarnessExit.Refused, locked.ExitCode);
        Assert.Null(asked.Codebase);
        Assert.Null(asked.Map);
        Assert.Null(asked.Graph);
        Assert.Null(result.Graph);
        Assert.Contains(
            $"the codebase graph of run 'o1' was not served to 'think': {locked.Message} The step goes on without it.",
            kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A map's base and a step's ending view whose read meets a lock another user on this machine holds - refused with the
    /// exit code a record that does not read refuses with - are each said in the lock's own words, never taken in silence
    /// for records that do not read: the step goes on without a map, and its working set is made of no view. Red where
    /// either refusal is told by its exit code.
    /// </summary>
    [Fact]
    public async Task AMapsBaseAndAStepsEndingView_WhoseLockAnotherUserHolds_AreSaidInTheLocksWords()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var locked = LockOfAnotherUser();
        var opened = 0;
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            // The step's view is read; each read of the base's manifest after it - the map's base, the view at the step's
            // end - meets the lock.
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] as string == kit.Layout.GraphManifestFile && Interlocked.Increment(ref opened) > 1)
            {
                throw locked;
            }
        };

        var result = await Runner(kit, agents, graphService: GraphOver(kit, files)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var told = kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString();
        Assert.Null(agents.Asked.Single().Map);
        Assert.False(string.IsNullOrEmpty(agents.Asked.Single().Codebase));
        Assert.Contains($"the repository map of run 'o1' was not made or read for 'think': {locked.Message} The step goes on without it; it is made where it is next pushed or asked for.", told, StringComparison.Ordinal);
        Assert.Contains($"the view of the codebase graph of 'think' was not read at its end: {locked.Message} Its working set is made of no view: every node it holds is gone.", told, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step whose run's graph is there and whose records do not read - the base's manifest, written over between the
    /// engine's sync at the step's start and the step's read - is served as a graph never built, in silence, but told what
    /// holds: the run's codebase graph does not read, in its refusal's words, where its pack would be and on its launch's
    /// line - never that its graphify step ended done and wrote none. Red where the refusal is served the sentence for a
    /// step that left no output, or is said as a graph that could not be served.
    /// </summary>
    [Fact]
    public async Task AStepWhoseGraphsRecordsDoNotRead_IsServedNoGraph_ToldItsRecordsDoNotRead()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        HarnessException? refused = null;
        var opened = 0;
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            // The step's read of the base's manifest finds it written over with what does not read as one.
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] as string == kit.Layout.GraphManifestFile && Interlocked.Increment(ref opened) == 1)
            {
                File.WriteAllText(kit.Layout.GraphManifestFile, "{");
                refused = Record.Exception(() => kit.Harness.OrchestrationStore.ReadGraphManifest(kit.Layout)) as HarnessException;
            }
        };

        var result = await Runner(kit, agents, graphService: GraphOver(kit, files)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);
        Assert.NotNull(refused);
        Assert.True(refused.Unreadable);

        var sentence = $"(the run's codebase graph does not read: {refused.Cause})";
        var asked = agents.Asked.Single();
        var told = kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString();
        Assert.Equal(sentence, asked.Codebase);
        Assert.Null(asked.Map);
        Assert.Equal(sentence, Assert.IsType<GraphPromptLine>(Assert.Single(LinesOf(kit, "think"))).Why);
        Assert.DoesNotContain("left no output", asked.Codebase, StringComparison.Ordinal);
        Assert.DoesNotContain("was not served to 'think'", told, StringComparison.Ordinal);
    }

    /// <summary>
    /// A map's base and a step's ending view whose records do not read - the base's manifest written over after the
    /// step's view was read - are taken for a graph never built, in silence: the step goes on without a map, and its
    /// working set is made of no view, neither said as a graph that could not be read. Red where either is said.
    /// </summary>
    [Fact]
    public async Task AMapsBaseAndAStepsEndingView_WhoseRecordsDoNotRead_GiveNoMapAndNoView_InSilence()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var opened = 0;
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(kit.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            // The step's view is read; the base's manifest is then written over with what does not read as one, which the
            // map's base and the view at the step's end each read.
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] as string == kit.Layout.GraphManifestFile && Interlocked.Increment(ref opened) == 2)
            {
                File.WriteAllText(kit.Layout.GraphManifestFile, "{");
            }
        };

        var result = await Runner(kit, agents, graphService: GraphOver(kit, files)).RunAsync(Graphing(kit, Graphed(think: "    graph: map\n")), Token);

        Assert.True(result.Passed, result.Error);

        var told = kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString();
        Assert.Null(agents.Asked.Single().Map);
        Assert.False(string.IsNullOrEmpty(agents.Asked.Single().Codebase));
        Assert.DoesNotContain("the repository map of run 'o1' was not made or read for 'think'", told, StringComparison.Ordinal);
        Assert.DoesNotContain("the view of the codebase graph of 'think' was not read at its end", told, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step whose graph is map that asks for no pack, in a workflow that asks for no map - both valid - is given nothing
    /// of the graph, its launch's line saying it asked for no pack; a step with the tool whose graphPromptTokens is 0, as
    /// one that says none, is pushed nothing and still offered its pack's pages from page 1, its line saying it asks the
    /// tool for them. Neither fails over it.
    /// </summary>
    [Fact]
    public async Task AStepThatAsksForNoPackAndNoMap_IsPushedNothing_AndItsLineSaysWhy()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit);
        var definition = Graphed(head: "codebaseGraph:\n  mapTokens: 0\n", think: "    graph: map\n    graphPromptTokens: 0\n", after: "  - name: look\n    type: reason\n    dependsOn: [codebase]\n    graphPromptTokens: 0\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);

        var mapped = await runner.RunAsync(Graphing(kit, definition), Token);
        var tooled = await runner.RunAsync(Graphing(kit, definition, "look", prompt: "Plan the work on the Planner."), Token);

        Assert.True(mapped.Passed, mapped.Error);
        Assert.True(tooled.Passed, tooled.Error);

        Assert.All(agents.Asked, asked => Assert.Equal(((string?)null, (string?)string.Empty), (asked.Map, asked.Codebase)));
        Assert.Null(agents.Asked[0].Graph);
        Assert.Equal(new GraphPromptLine(0, 0, 0, 0, 0, FlowStepGraph.NoPackAsked), Assert.Single(LinesOf(kit, "think")));

        Assert.Contains(GraphOp.Pack, agents.Asked[1].Graph!.Operations!);
        Assert.DoesNotContain(GraphOp.Map, agents.Asked[1].Graph!.Operations!);
        Assert.Contains("member public int Plan() | src/Planner.cs", PulledPack(agents, agents.Asked[1]), StringComparison.Ordinal);
        Assert.Equal(new GraphPromptLine(0, 0, 0, 0, 0, FlowStepGraph.NoPackPushed), Assert.Single(LinesOf(kit, "look")));
    }

    /// <summary>
    /// A step that goes on with earlier work reads the pages that work's graph answers kept: a later page of an ask the
    /// earlier conversation asked page 1 of - which the continuation record carries word for word - is a page of that one
    /// result, and is kept again with the step's own records, for a step that goes on from it in turn.
    /// </summary>
    [Fact]
    public async Task AStepThatGoesOnWithEarlierWork_ReadsThePagesItsGraphAnswersKept()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Hub.cs"), CodebaseGraphToolTests.HubFile(65)));
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: false, narrow: false);

        var earlier = await runner.RunAsync(Graphing(kit, Graphed()), Token);
        var first = await agents.Asked[0].Graph!.Tool!.RunAsync(JsonNode.Parse("""{"op":"find","query":"M"}""")!.AsObject(), operations, Token);
        var later = await runner.RunAsync(Graphing(kit, Graphed(), instance: "again") with { WorkedFrom = [new FlowWorkedFrom("think", "a9")], GoesOnWith = [new FlowWorkedFrom("think", "a9")], Handoff = "what was left" }, Token);
        var second = await agents.Asked[1].Graph!.Tool!.RunAsync(JsonNode.Parse("""{"op":"find","query":"M","page":2}""")!.AsObject(), operations, Token);

        Assert.True(earlier.Passed, earlier.Error);
        Assert.True(later.Passed, later.Error);
        Assert.Equal("page 1 of 4 · 67 results · ask again with page: 2 for the next", first.Text.Split('\n')[0]);
        Assert.Equal("page 2 of 4 · 67 results · ask again with page: 3 for the next", second.Text.Split('\n')[0]);

        // The 67 results are the hub's 65 methods named M and the 2 symbols holding an M in the rest of the tree - the
        // tool's own workflows never among them, for the graph lists none - in one order, the hub's first, by name, 20 to
        // a page: the later page is that one result's next 20, the hub's next 20 methods, and no line is on both.
        string[] hub = [.. Enumerable.Range(0, 65).Select(at => $"M{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal)];
        string[] LinesOf(string page) => [.. page.Split('\n').Skip(1).Where(line => line.Length > 0)];
        string[] MethodsOf(string page) => [.. LinesOf(page).Where(line => line.Contains(" void ", StringComparison.Ordinal)).Select(line => line[(line.IndexOf(" void ", StringComparison.Ordinal) + 6)..line.IndexOf("()", StringComparison.Ordinal)])];

        Assert.Equal((20, 20), (LinesOf(first.Text).Length, LinesOf(second.Text).Length));
        Assert.Equal(hub[..20], MethodsOf(first.Text));
        Assert.Equal(hub[20..40], MethodsOf(second.Text));
        Assert.Empty(LinesOf(first.Text).Intersect(LinesOf(second.Text), StringComparer.Ordinal));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(kit.Layout.InstanceDirectory("again", "a9"), OrchestratorLayout.StepPagesDirectoryName)));
    }

    /// <summary>
    /// A step that goes on with its own work over many rounds, handed its earlier visits as the engine hands them
    /// (<see cref="FlowStepRun.Earlier"/>), reads of them what each round adds alone - the pages their graph answers kept,
    /// the working sets its pack is seeded from, how each ended - so every round from the third, the thread's folder of
    /// earlier visits made, reads as much of them as the third, however many came before, each asking the graph what no
    /// visit kept. Red where the graph's pages, its
    /// pack's seeds or the continuation record read every earlier visit again, a round.
    /// </summary>
    [Fact]
    public async Task AStepGoingOnOverRounds_ReadsOfItsEarlierVisitsWhatEachRoundAddsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Hub.cs"), CodebaseGraphToolTests.HubFile(65)));
        var counted = new UnderCounted(kit.Harness.FileSystem);
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph, store: new OrchestrationStore(counted, kit.Harness.Output), fileSystem: counted);
        var operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: false, narrow: false);
        var read = new FlowVisitsRead();
        var visits = new List<FlowWorkedFrom>();
        var reads = new List<int>();
        var card = Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout)).Resolve("Center")).Card;

        for (var round = 1; round <= 6; round++)
        {
            var instance = round == 1 ? "think" : $"think+{round.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            counted.Under = [.. visits.Select(visit => kit.Layout.InstanceDirectory(visit.Instance, visit.Agent))];
            var before = counted.Reads;
            var earlier = new FlowEarlierVisits(read, [.. visits]);
            var gone = await runner.RunAsync(Graphing(kit, Graphed(), instance: instance) with { WorkedFrom = earlier.After([], newestLast: false), GoesOnWith = earlier.After([], newestLast: true), Earlier = earlier }, Token);
            _ = await agents.Asked[^1].Graph!.Tool!.RunAsync(JsonNode.Parse($$"""{"op":"find","query":"M{{round.ToString(System.Globalization.CultureInfo.InvariantCulture)}}"}""")!.AsObject(), operations, Token);
            reads.Add(counted.Reads - before);

            Assert.True(gone.Passed, gone.Error);

            // Each visit keeps a working set of its own, as a step whose pack was seeded keeps one at its end.
            kit.Harness.OrchestrationStore.WriteWorkingSet(kit.Layout.InstanceDirectory(instance, "a9"), new DssHarness.Core.Codebase.CodebaseWorkingSet([new DssHarness.Core.Codebase.WorkingSetNode(card.Id, [DssHarness.Core.Codebase.WorkingSetUses.Read], round, card.Handle, card.Path, card.Start, card.End, card.Hash, Gone: false)]));
            visits.Add(new FlowWorkedFrom(instance, "a9"));
        }

        // The second round makes the thread's folder of earlier visits, which the step's ground names from the third on, its
        // places looked up as the agent's policy is made (PathCase): every round from the third reads alike.
        Assert.Equal(0, reads[0]);
        Assert.NotEqual(0, reads[1]);
        Assert.All(reads.Skip(3), each => Assert.Equal(reads[2], each));
    }

    /// <summary>A file system that counts the files it lists and opens to read below the directories <see cref="Under"/> names.</summary>
    private sealed class UnderCounted(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private readonly Lock _lock = new();

        /// <summary>The directories whose reads are counted.</summary>
        public IReadOnlyList<string> Under { get; set; } = [];

        /// <summary>How many lists and opens to read were made below them.</summary>
        public int Reads { get; private set; }

        public override Stream OpenRead(string path)
        {
            Count(path);
            return base.OpenRead(path);
        }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            Count(path);
            return base.EnumerateFiles(path, recursive);
        }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden)
        {
            Count(path);
            return base.EnumerateFiles(path, recursive, hidden);
        }

        private void Count(string path)
        {
            if (Under.Any(directory => path.StartsWith(directory, StringComparison.Ordinal)))
            {
                lock (_lock)
                {
                    Reads++;
                }
            }
        }
    }

    /// <summary>
    /// A step reads the pages of the work its conversation goes on with alone, the newest of it first: a step it only
    /// depends on, whose conversation it never held, is never read - its later page is counted on the graph as it stands
    /// and says so - and of two that kept the ask under the graph's digest, the newer answers.
    /// </summary>
    [Fact]
    public async Task AStepReadsThePagesOfTheWorkItGoesOnWith_TheNewestFirst_AndNeverAStepItOnlyDependsOn()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit, (Path.Combine("src", "Hub.cs"), CodebaseGraphToolTests.HubFile(65)));
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: false, narrow: false);
        var findM = JsonNode.Parse("""{"op":"find","query":"M"}""")!.AsObject();
        var pageTwo = JsonNode.Parse("""{"op":"find","query":"M","page":2}""")!.AsObject();

        Assert.True((await runner.RunAsync(Graphing(kit, Graphed()), Token)).Passed);
        await agents.Asked[0].Graph!.Tool!.RunAsync(findM, operations, Token);

        // The step after it kept the same ask, under the same digest, said apart by a line of its own.
        var kept = Directory.EnumerateFiles(Path.Combine(kit.Layout.InstanceDirectory("think", "a9"), OrchestratorLayout.StepPagesDirectoryName)).Single();
        var newer = Path.Combine(kit.Layout.InstanceDirectory("think+2", "a9"), OrchestratorLayout.StepPagesDirectoryName);
        Directory.CreateDirectory(newer);
        string line;

        using (var reader = new StreamReader(new System.IO.Compression.GZipStream(File.OpenRead(kept), System.IO.Compression.CompressionMode.Decompress)))
        {
            line = reader.ReadToEnd();
        }

        using (var packed = new System.IO.Compression.GZipStream(File.Create(Path.Combine(newer, Path.GetFileName(kept))), System.IO.Compression.CompressionLevel.Optimal))
        {
            packed.Write(System.Text.Encoding.UTF8.GetBytes(line.Replace("\"leading\":[]", "\"leading\":[\"the newer visit's\"]", StringComparison.Ordinal)));
        }

        var depends = await runner.RunAsync(Graphing(kit, Graphed(), instance: "review") with { WorkedFrom = [new FlowWorkedFrom("think", "a9")], Handoff = "what was left" }, Token);
        var unread = await agents.Asked[1].Graph!.Tool!.RunAsync(pageTwo, operations, Token);
        var goesOn = await runner.RunAsync(Graphing(kit, Graphed(), instance: "think+3") with { WorkedFrom = [new FlowWorkedFrom("think", "a9"), new FlowWorkedFrom("think+2", "a9")], GoesOnWith = [new FlowWorkedFrom("think", "a9"), new FlowWorkedFrom("think+2", "a9")] }, Token);
        var read = await agents.Asked[2].Graph!.Tool!.RunAsync(pageTwo, operations, Token);

        Assert.True(depends.Passed, depends.Error);
        Assert.True(goesOn.Passed, goesOn.Error);
        Assert.Equal("page 2 of 4 · 67 results · ask again with page: 3 for the next · page 1 of this ask is not kept: pages counted on the graph as it stands", unread.Text.Split('\n')[0]);
        Assert.Equal(["page 2 of 4 · 67 results · ask again with page: 3 for the next", "the newer visit's"], read.Text.Split('\n')[..2]);
    }

    /// <summary>
    /// A step that is done puts away the pages its graph answers kept where no later step's conversation can go on with
    /// its work; where one can - a step names it in its resume - they stay for that step to read; and a run that is done
    /// puts away every step's.
    /// </summary>
    [Fact]
    public async Task AStepThatIsDone_PutsAwayItsPages_WhereNoLaterStepGoesOnWithIt_AndADoneRunPutsAwayEverySteps()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var pages = Path.Combine(kit.Layout.InstanceDirectory("think", "a9"), OrchestratorLayout.StepPagesDirectoryName);
        const string Again = "  - name: again\n    type: reason\n    resume: think\n    dependsOn: [think]\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n";

        Directory.CreateDirectory(pages);
        File.WriteAllText(Path.Combine(pages, "kept.json"), "{}\n");
        Assert.True((await runner.RunAsync(Graphing(kit, Graphed(after: Again)), Token)).Passed);
        Assert.True(File.Exists(Path.Combine(pages, "kept.json")), "the pages a later step goes on from were put away");

        Assert.True((await runner.RunAsync(Graphing(kit, Graphed()), Token)).Passed);
        Assert.False(Directory.Exists(pages), "the pages of a step no later step goes on with were kept");

        Directory.CreateDirectory(pages);
        File.WriteAllText(Path.Combine(pages, "kept.json"), "{}\n");
        var steps = new List<FlowStepRecord> { new("think", "think", false, "Done", 1, 1, [], [], Type: "reason", Agent: "a9") };

        FlowStepGraph.PutAwayRunPages(kit.Harness.FileSystem, kit.Harness.Output, kit.Layout, new FlowFile(2, "o1", "flow", "digest", new Dictionary<string, string>(), nameof(FlowRunStatus.Paused), new FlowBudgetRecord(0, 0, 0), 0, steps, [], DateTimeOffset.UtcNow));
        Assert.True(Directory.Exists(pages), "a run that is not done put its pages away");

        FlowStepGraph.PutAwayRunPages(kit.Harness.FileSystem, kit.Harness.Output, kit.Layout, new FlowFile(2, "o1", "flow", "digest", new Dictionary<string, string>(), nameof(FlowRunStatus.Done), new FlowBudgetRecord(0, 0, 0), 0, steps, [], DateTimeOffset.UtcNow));
        Assert.False(Directory.Exists(pages), "a run that is done kept a step's pages");
    }

    /// <summary>
    /// An answer that goes on with a stored conversation of the attempt - one whose first message held the run's map ahead
    /// of the pack - of a step that pushes its pack is told what changed of the codebase against that pack: the
    /// declarations that moved since, with their new range and hash, and the nodes of its own pack it was not given - moved in
    /// the reader's own tree as the attempt left it, whose view is synced as the answer goes on, so they are of the tree the
    /// answer reads (red with a going-on reader's view never synced). The
    /// step carries the pack beside the changes, for a launch that begins its own conversation is given it; this one goes
    /// on, so its line says it was told the changes and no map and no pack, as its figures do.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatGoesOnWithAStoredConversation_IsToldWhatChangedOfTheCodebase()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var layout = kit.Layout;

        // The attempt's own stream: a conversation the engine holds, begun with a first message that carried the run's
        // map and then the pack - the graph's own line for Plan, where it stood then.
        await kit.CreateReadingAgentAsync("a9");
        var directory = layout.InstanceDirectory("think", "a9");
        Directory.CreateDirectory(directory);
        var session = Guid.NewGuid().ToString("D");
        var sessions = Path.Combine(layout.AgentDirectory("a9"), "sessions", session);
        Directory.CreateDirectory(sessions);
        await File.WriteAllTextAsync(Path.Combine(sessions, "conversation.jsonl"), "[]\n", Token);
        var held = DssHarness.Core.Codebase.GraphLines.Of(Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, layout)).Resolve("Plan")).Card);
        var launch = AgentRuns.Of(directory, directory) with { UserPrompt = "the task" };
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        await stream.EmitAsync(new RunStarted(1));
        await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic", SessionId: session));
        await stream.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(launch with { Map = "the run's map", Codebase = held }, newConversation: true), AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new TurnStarted(1));
        await stream.EmitAsync(new AssistantMessage("done", []));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));
        stream.Dispose();

        // The tree moves under it: the attempt the answer goes on with shifted Plan two lines down in the reader's own tree,
        // which the reader's view is synced by as the answer goes on.
        MovePlanInReadersTree(kit);

        var run = Graphing(kit, Graphed(think: "    graphPromptTokens: 3000\n"), made: false) with { Answers = [new FlowAnswerGiven("q1", "answer", "go on", "ask", Attempt: 1)] };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        Assert.NotNull(asked.Conversation);
        Assert.NotNull(asked.CodebaseChanges);
        Assert.Contains("1 declaration the conversation held: 1 moved or changed, 0 removed;", asked.CodebaseChanges, StringComparison.Ordinal);
        Assert.True(asked.CodebaseChanges.Contains("src/Planner.cs:7-10", StringComparison.Ordinal), $"the delta:\n{asked.CodebaseChanges}");
        Assert.DoesNotContain("src/Planner.cs:5-8", asked.CodebaseChanges, StringComparison.Ordinal);

        // A launch that begins its own conversation is given the pack its step pushes - a step with the tool is pushed
        // no map: the step carries it.
        Assert.Null(asked.Map);
        Assert.False(string.IsNullOrEmpty(asked.Codebase));

        // This launch went on: its line and its figures say the changes it was told, no map and no pack.
        var told = DssHarness.Core.Codebase.EstimatedTokens.Of(asked.CodebaseChanges);
        Assert.Equal(new GraphPromptLine(0, 0, 0, 0, 0, ChangesTokens: told), Assert.Single(LinesOf(kit, "think")));
        Assert.Equal((0, 0, told), (result.Graph!["mapTokens"]!.GetValue<int>(), result.Graph["pack"]!["nodes"]!.GetValue<int>(), result.Graph["changesTokens"]!.GetValue<int>()));
    }

    /// <summary>
    /// Plan shifted two lines down in the own tree of the reader <c>a9</c>, as attempt 1 of <paramref name="instance"/>
    /// writes its scratch - the tree brought for that very attempt, as its start brings it - so what an answer that goes on
    /// with that attempt finds, and the reader's view is synced by, is that tree as it left it, never the main checkout's.
    /// </summary>
    /// <param name="kit">The run's kit.</param>
    /// <param name="instance">The step instance whose attempt 1 the answer goes on with.</param>
    private static void MovePlanInReadersTree(OrchestrationKit kit, string instance = "think")
    {
        OrchestrationKit.Write(
            kit.Record("a9").WorktreePath(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main))!,
            Path.Combine("src", "Planner.cs"),
            "namespace Demo;\n\npublic sealed class Planner\n{\n    // a line that moves what follows it\n    // and one more\n    public int Plan()\n    {\n        return 1;\n    }\n}\n");
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "a9", current => current with { ReadiedFor = new AgentReadiedFor(instance, 1) });
    }

    /// <summary>
    /// The run's graph as <paramref name="view"/> holds it - the base where it names none - read at rest, nothing syncing it
    /// while the row asks it: its read is let go once the view is made of it.
    /// </summary>
    private static async Task<DssHarness.Core.Codebase.CodebaseGraphQueries> CodebaseGraphQueriesOf(DssHarness.Core.Codebase.ICodebaseGraphService graph, OrchestratorLayout layout, string? view = null)
    {
        using var read = await graph.ReadOnlyAsync(layout, view, null, Token) ?? throw new Xunit.Sdk.XunitException("the run's graph did not read");
        return new(read);
    }

    /// <summary>
    /// Step <c>think</c>'s own stream as the engine stored it, for agent <c>a9</c>: one run of each launch - its session,
    /// handed the stored conversation or begun afresh, then its first message - the last launch's conversation held under
    /// the agent's sessions, for an answer to go on with.
    /// </summary>
    private static Task StoredLaunchesAsync(OrchestrationKit kit, params (bool Handed, string FirstMessage)[] launches)
        => StoredLaunchesAsync(kit, "think", launches);

    /// <summary>Step instance <paramref name="instance"/>'s own stream, for agent <c>a9</c>, stored as <c>think</c>'s is.</summary>
    private static async Task StoredLaunchesAsync(OrchestrationKit kit, string instance, params (bool Handed, string FirstMessage)[] launches)
    {
        var directory = kit.Layout.InstanceDirectory(instance, "a9");
        Directory.CreateDirectory(directory);
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        string? session = null;

        foreach (var (handed, first) in launches)
        {
            session = handed && session is not null ? session : Guid.NewGuid().ToString("D");
            await stream.EmitAsync(new RunStarted(1));
            await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: handed, Provider: "anthropic", SessionId: session));
            await stream.EmitAsync(new MessageSent(first, AgentMessageKind.FirstPrompt));
            await stream.EmitAsync(new TurnStarted(1));
            await stream.EmitAsync(new AssistantMessage("done", []));
            await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));
        }

        stream.Dispose();

        var sessions = Path.Combine(kit.Layout.AgentDirectory("a9"), "sessions", session!);
        Directory.CreateDirectory(sessions);
        await File.WriteAllTextAsync(Path.Combine(sessions, "conversation.jsonl"), "[]\n", Token);
    }

    /// <summary>
    /// An answer that goes on with a stored conversation is told what moved of what that conversation was told even where
    /// its own pack holds nothing - its cap below the pack's first line: the changes are made against the pack as it was
    /// made, never left out because the part a conversation of its own would be given is empty.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhosePackHoldsNothing_IsStillToldWhatMovedOfWhatItsConversationHeld()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        await kit.CreateReadingAgentAsync("a9");
        var held = DssHarness.Core.Codebase.GraphLines.Of(Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout)).Resolve("Plan")).Card);
        var launch = AgentRuns.Of(kit.Layout.InstanceDirectory("think", "a9"), kit.Main) with { UserPrompt = "the task" };
        await StoredLaunchesAsync(kit, (false, AgentPromptParts.FirstMessage(launch with { Map = "the run's map", Codebase = held }, newConversation: true)));

        // The tree moves under it: the attempt the answer goes on with shifted Plan two lines down in the reader's own tree,
        // which the reader's view is synced by as the answer goes on.
        MovePlanInReadersTree(kit);

        var run = Graphing(kit, Graphed(think: "    graphPromptTokens: 60\n"), made: false) with { Answers = [new FlowAnswerGiven("q1", "answer", "yes", "ask", Attempt: 1)] };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        Assert.NotNull(asked.Conversation);
        Assert.Equal(string.Empty, asked.Codebase);
        Assert.NotNull(asked.CodebaseChanges);
        Assert.StartsWith("1 declaration the conversation held: 1 moved or changed, 0 removed;", asked.CodebaseChanges, StringComparison.Ordinal);
        Assert.True(asked.CodebaseChanges.Contains("src/Planner.cs:7-10", StringComparison.Ordinal), $"the delta:\n{asked.CodebaseChanges}");
    }

    /// <summary>
    /// What a conversation was told of the codebase begins afresh with every conversation the step begins, whether or not
    /// its first message holds a pack: an answer that goes on with a conversation begun with no pack - its pack held
    /// nothing, the walk moved it to another provider - is told its own pack's nodes as new, never a delta of what an
    /// earlier conversation was told.
    /// </summary>
    [Fact]
    public async Task AConversationBegunWithNoPack_IsToldItsOwnPackAsNew_NeverADeltaOfAnEarlierOne()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        await kit.CreateReadingAgentAsync("a9");
        var held = DssHarness.Core.Codebase.GraphLines.Of(Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout)).Resolve("Plan")).Card);
        var launch = AgentRuns.Of(kit.Layout.InstanceDirectory("think", "a9"), kit.Main) with { UserPrompt = "the task" };

        // The first conversation was given the pack; a second began afresh with the map alone; the answer goes on with
        // the second.
        await StoredLaunchesAsync(
            kit,
            (false, AgentPromptParts.FirstMessage(launch with { Map = "the run's map", Codebase = held }, newConversation: true)),
            (false, AgentPromptParts.FirstMessage(launch with { Map = "the run's map" }, newConversation: true)));

        var run = Graphing(kit, Graphed(think: "    graphPromptTokens: 3000\n"), made: false) with { Answers = [new FlowAnswerGiven("q1", "answer", "go on with Plan", "ask", Attempt: 1)] };

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);

        var asked = agents.Asked.Single();

        Assert.NotNull(asked.CodebaseChanges);
        Assert.Matches("^0 declarations the conversation held: 0 moved or changed, 0 removed; [1-9][0-9]* nodes? of this step's pack added\n", asked.CodebaseChanges);
    }

    /// <summary>
    /// A step that pushes no pack - its graph tools, its graphPromptTokens unsaid - is never pushed its pack by the back
    /// door of the changes a conversation it goes on with is told: where that conversation holds a pack an earlier launch
    /// was pushed, it is told what moved of it and nothing of its own pack added; where it holds no codebase part, or only
    /// one that names no declaration, it is told nothing at all, and its line says it asks the tool for its pack. Red with
    /// the step's own pack's nodes told as added to a conversation of a step that pushes none, and with a part that names
    /// no declaration told as changes.
    /// </summary>
    [Fact]
    public async Task AnAnswerOfAStepThatPushesNoPack_IsToldWhatMovedOfWhatItsConversationHeld_AndNothingOfItsOwnPack()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        await kit.CreateReadingAgentAsync("a9");
        var plan = Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout)).Resolve("Plan")).Card;
        var launch = AgentRuns.Of(kit.Layout.InstanceDirectory("think", "a9"), kit.Main) with { UserPrompt = "the task" };
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var answered = new FlowAnswerGiven("q1", "answer", "go on with Plan", "ask", Attempt: 1);

        // A conversation begun with no codebase part: nothing it was told can have moved, and nothing is pushed of the pack.
        await StoredLaunchesAsync(kit, (false, AgentPromptParts.FirstMessage(launch, newConversation: true)));

        var untold = await runner.RunAsync(Graphing(kit, Graphed(), made: false, prompt: "Plan the work on the Planner.") with { Answers = [answered] }, Token);

        Assert.True(untold.Passed, untold.Error);
        Assert.NotNull(agents.Asked[0].Conversation);
        Assert.Null(agents.Asked[0].CodebaseChanges);
        Assert.Equal(new GraphPromptLine(0, 0, 0, 0, 0, FlowStepGraph.NoPackPushed), Assert.Single(LinesOf(kit, "think")));

        // Another step's conversation, which an earlier launch pushed a pack to - Plan's line where it stood - and Plan
        // moves two lines down in the reader's own tree, as that launch left it.
        await StoredLaunchesAsync(kit, "again", (false, AgentPromptParts.FirstMessage(launch with { Codebase = DssHarness.Core.Codebase.GraphLines.Of(plan) }, newConversation: true)));
        MovePlanInReadersTree(kit, "again");

        var told = await runner.RunAsync(Graphing(kit, Graphed(), instance: "again", made: false, prompt: "Plan the work on the Planner.") with { Answers = [answered] }, Token);

        Assert.True(told.Passed, told.Error);

        var moved = Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout, "a9")).Resolve("Plan")).Card;
        Assert.Equal($"1 declaration the conversation held: 1 moved or changed, 0 removed\n{DssHarness.Core.Codebase.GraphLines.Of(moved)}", agents.Asked[1].CodebaseChanges);
        Assert.Equal(string.Empty, agents.Asked[1].Codebase);

        // A conversation whose one codebase part names no declaration - what a launch is given where the run's graph was
        // never built - holds nothing that can have moved: it is told nothing either.
        await StoredLaunchesAsync(kit, "plain", (false, AgentPromptParts.FirstMessage(launch with { Codebase = "the run's graph was never built" }, newConversation: true)));

        var plain = await runner.RunAsync(Graphing(kit, Graphed(), instance: "plain", made: false, prompt: "Plan the work on the Planner.") with { Answers = [answered] }, Token);

        Assert.True(plain.Passed, plain.Error);
        Assert.NotNull(agents.Asked[2].Conversation);
        Assert.Null(agents.Asked[2].CodebaseChanges);
    }

    /// <summary>
    /// A working set that cannot be written - the disk refuses it - never fails a step that ended well: it is said, the
    /// step's ending stands, and its figures are its own.
    /// </summary>
    [Fact]
    public async Task AWorkingSetTheDiskRefuses_IsSaid_AndTheStepsEndingStands()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);

        // A directory where the working set's file would be: the disk refuses the file at once.
        Directory.CreateDirectory(Path.Combine(kit.Layout.InstanceDirectory("think", "a9"), OrchestratorLayout.StepWorkingSetFileName));

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed()), Token);

        Assert.True(result.Passed, result.Error);
        Assert.NotNull(result.Graph);
        Assert.Contains("the working set of 'think' was not written: ", kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A workflow that asks for no map - <c>codebaseGraph.mapTokens: 0</c> - gives no step one, and none is made: a step
    /// whose graph is map is pushed its pack alone, and a step with the tool is offered no <c>map</c>.
    /// </summary>
    [Fact]
    public async Task AWorkflowThatAsksForNoMap_GivesItsStepsNone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var definition = Graphed(head: "codebaseGraph:\n  mapTokens: 0\n", think: "    graph: map\n", after: "  - name: look\n    type: reason\n    dependsOn: [codebase]\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);

        var result = await runner.RunAsync(Graphing(kit, definition), Token);
        var looked = await runner.RunAsync(Graphing(kit, definition, "look"), Token);

        Assert.True(result.Passed, result.Error);
        Assert.True(looked.Passed, looked.Error);
        Assert.Null(agents.Asked[0].Map);
        Assert.False(string.IsNullOrEmpty(agents.Asked[0].Codebase));
        Assert.DoesNotContain(GraphOp.Map, agents.Asked[1].Graph!.Operations!);
        Assert.False(File.Exists(kit.Layout.GraphMapFile), "a map was made where the workflow asks for none");
        Assert.Equal(0, result.Graph!["mapTokens"]!.GetValue<int>());
    }

    /// <summary>
    /// A reason step whose run's graph was never built - its graphify step left no output - is told the sentence for a
    /// step that left no output where it would be told its pack: by its <c>graph</c> tool, still offered, which answers
    /// it, where its graph is tools and it pushes no pack, and in its first message where its graph is map. The run goes
    /// on from a missing graph as from any missing output.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseGraphifyStepLeftNoOutput_IsGivenTheSentenceForAStepThatLeftNoOutput()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var definition = Graphed(after: "  - name: look\n    type: reason\n    dependsOn: [codebase]\n    graph: map\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);

        var result = await runner.RunAsync(Graphing(kit, definition), Token);
        var looked = await runner.RunAsync(Graphing(kit, definition, "look"), Token);

        Assert.True(result.Passed, result.Error);
        Assert.True(looked.Passed, looked.Error);

        var asked = agents.Asked[0];

        Assert.Equal(string.Empty, asked.Codebase);
        Assert.NotNull(asked.Graph);
        Assert.Null(asked.Graph.Tool);
        Assert.Equal("(step 'codebase' left no output: it has not run)", asked.Graph.Gone);
        Assert.Equal("(step 'codebase' left no output: it has not run)", agents.Asked[1].Codebase);
        Assert.Null(agents.Asked[1].Graph);

        var promptLine = Assert.IsType<GraphPromptLine>(Assert.Single(LinesOf(kit, "think")));
        Assert.Equal("(step 'codebase' left no output: it has not run)", promptLine.Why);
        Assert.Equal(0, promptLine.Nodes);
        Assert.True(File.Exists(Path.Combine(kit.Layout.InstanceDirectory("think", "a9"), "working-set.json")));
        Assert.Equal("tools", result.Graph!["mode"]!.GetValue<string>());
        Assert.Equal(0, result.Graph["calls"]!.GetValue<int>());
    }

    /// <summary>
    /// A step of the recovery has a graph by default only where a graphify step of the run has ended done before it - the
    /// recovery runs wherever a failure is taken, a build that failed before the graph among them - so it is served none
    /// until one has, and then the run's.
    /// </summary>
    [Fact]
    public async Task AStepOfTheRecovery_HasAGraphOnlyWhereAGraphifyStepOfTheRunHasEndedDone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var definition = Graphed(after: "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: diagnose\n      type: reason\n      prompt: prompts/plan.md\n      outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var diagnose = Graphing(kit, definition, "recover.diagnose");

        var before = await runner.RunAsync(diagnose, Token);

        Assert.True(before.Passed, before.Error);
        Assert.Null(agents.Asked[0].Graph);
        Assert.Null(agents.Asked[0].Codebase);
        Assert.Null(before.Graph);

        // The run's graphify step ends done: the recovery's step is served the graph it made.
        var now = DateTimeOffset.UtcNow;
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, new FlowFile(
            2, "o1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0,
            [new FlowStepRecord("codebase", "codebase", false, "Done", 1, 1, [], [], Type: "graphify-codebase", StartedAt: now, FinishedAt: now)],
            [],
            now));

        // Which the engine hands it: the run's record of its steps is read by no step of it.
        var again = diagnose.HeldNow() with { Visit = 2 };
        File.WriteAllText(kit.Layout.FlowFile, "{");
        var after = await runner.RunAsync(again, Token);

        Assert.True(after.Passed, after.Error);
        Assert.NotNull(agents.Asked[1].Graph?.Tool);
        Assert.Equal("tools", after.Graph!["mode"]!.GetValue<string>());
    }

    /// <summary>
    /// A raised step - the pre-existing triage, raised once for each issue a step reports and never scheduled - runs
    /// wherever the run takes it, as the recovery does, upstream of no step it waits on: it is served the run's graph
    /// once a graphify step of the run has ended done, and none before. With the graph read off its waits alone, it was
    /// never served one.
    /// </summary>
    [Fact]
    public async Task ARaisedStep_HasAGraphWhereAGraphifyStepOfTheRunHasEndedDone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var definition = Graphed(after: "  - name: triage\n    type: reason\n    raised: preExisting\n    prompt: prompts/plan.md\n    outputs: schemas/plan.schema.json\n");
        var runner = Runner(kit, agents, graphService: kit.Harness.CodebaseGraph);
        var triage = Graphing(kit, definition, "triage");

        var before = await runner.RunAsync(triage, Token);

        Assert.True(before.Passed, before.Error);
        Assert.Null(agents.Asked[0].Graph);
        Assert.Null(before.Graph);

        var now = DateTimeOffset.UtcNow;
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, new FlowFile(
            2, "o1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0,
            [new FlowStepRecord("codebase", "codebase", false, "Done", 1, 1, [], [], Type: "graphify-codebase", StartedAt: now, FinishedAt: now)],
            [],
            now));

        var again = triage.HeldNow() with { Visit = 2 };
        File.WriteAllText(kit.Layout.FlowFile, "{");
        var after = await runner.RunAsync(again, Token);

        Assert.True(after.Passed, after.Error);
        Assert.NotNull(agents.Asked[1].Graph?.Tool);
        Assert.Equal("tools", after.Graph!["mode"]!.GetValue<string>());
    }

    /// <summary>
    /// A step of the recovery taken for a failure inside a group runs with an id nested in the failing scope, but is
    /// declared at the recovery's own path, which the engine hands its runner: the work it goes on with resolves from
    /// there, so it works by the definition its chain began with.
    /// </summary>
    [Fact]
    public async Task ARecoveryStepTakenInsideAGroup_WorksByTheDefinitionItsChainBeganWith()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "diagnostician.md"), "---\nname: diagnostician\ndescription: diagnoses\ncapabilities: [read]\n---\nYou diagnose.\n");
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            "name: flow\nsteps:\n"
                + "  - name: planning\n    steps:\n      - name: check\n        type: reason\n        onFailure: recover\n        prompt: prompts/plan.md\n        outputs: schemas/plan.schema.json\n"
                + "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n"
                + "    - name: diagnose\n      type: reason\n      agent: diagnostician\n      prompt: prompts/plan.md\n      outputs: schemas/plan.schema.json\n"
                + "    - name: redirect\n      type: reason\n      resume: diagnose\n      dependsOn: [diagnose]\n      prompt: prompts/plan.md\n      outputs: schemas/plan.schema.json\n");
        var run = Graphing(kit, definition, "recover.redirect", instance: "planning.recover.redirect", agent: "reader", made: false);

        var result = await Runner(kit, agents).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        var asked = agents.Asked.Single();
        Assert.Equal(("diagnostician", "You diagnose.\n"), (asked.AgentDefinition, asked.SystemPrompt));
    }

    /// <summary>
    /// A step that names another as its pack's seed is seeded from that step's instance in its own work item - never from
    /// another item's beside it, however late that one ended - and the name is found as the definition's check finds it.
    /// </summary>
    [Fact]
    public async Task AStepSeededFromAnother_IsSeededFromItsInstanceInTheStepsOwnWorkItem()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;
        await GraphedTreeAsync(kit, (Path.Combine("src", "Alpha.cs"), "namespace Demo;\n\npublic sealed class Alpha\n{\n}\n"), (Path.Combine("src", "Beta.cs"), "namespace Demo;\n\npublic sealed class Beta\n{\n}\n"));
        var definition = Graphed(after:
            "  - name: items\n    dependsOn: [think]\n    forEach: think.items\n    steps:\n"
                + "      - name: implement\n        type: reason\n        prompt: prompts/plan.md\n        outputs: schemas/plan.schema.json\n"
                + "      - name: review\n        type: reason\n        graphFrom: implement\n        dependsOn: [implement]\n        prompt: prompts/plan.md\n        outputs: schemas/plan.schema.json\n");
        var view = await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout);

        // Each item's implement worked on its own class; the second item's ended last.
        var now = DateTimeOffset.UtcNow;
        var records = new List<FlowStepRecord>();

        foreach (var (item, named, ended) in new[] { (0, "Alpha", now), (1, "Beta", now.AddMinutes(1)) })
        {
            var instance = $"items[{item}].implement";
            var card = Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>(view.Resolve(named)).Card;
            kit.Harness.OrchestrationStore.WriteWorkingSet(kit.Layout.InstanceDirectory(instance, "a9"), new DssHarness.Core.Codebase.CodebaseWorkingSet([new DssHarness.Core.Codebase.WorkingSetNode(card.Id, [DssHarness.Core.Codebase.WorkingSetUses.Edited], 1, card.Handle, card.Path, card.Start, card.End, card.Hash, Gone: false)]));
            records.Add(new FlowStepRecord(instance, "items.implement", false, "Done", 1, 1, [], [], Type: "reason", StartedAt: ended, FinishedAt: ended, Agent: "a9", Index: item));
        }

        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, new FlowFile(2, "o1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, records, [], now));

        // What the engine holds of the run's steps is what it is handed: no step reads the run's record of them.
        var review = Graphing(kit, definition, "items.review", instance: "items[0].review", prompt: "Review it.");
        File.WriteAllText(kit.Layout.FlowFile, "{");

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(review, Token);

        Assert.True(result.Passed, result.Error);

        var pack = PulledPack(agents, agents.Asked.Single());
        Assert.True(pack.Contains("class Alpha | src/Alpha.cs:3-5", StringComparison.Ordinal), $"the pack is not seeded from its own item's work:\n{pack}");
        Assert.DoesNotContain("src/Beta.cs", pack, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step of a used workflow's recovery that names a step of that workflow as its pack's seed is seeded from it wherever
    /// the failure stood - in a group of the workflow, an item or an iteration: its visit stands under the failing scope,
    /// deeper than the recovery is declared, and the step it names in the use around both.
    /// </summary>
    /// <param name="around">The group of the used workflow the failure stood in, by its declared name.</param>
    /// <param name="scope">The scope the failure stood in, and the recovery's visit with it.</param>
    [Theory]
    [InlineData("group", "work.group")]
    [InlineData("items", "work.items[0]")]
    [InlineData("rounds", "work.rounds#1")]
    public async Task AUsedRecoverysStep_IsSeededFromTheStepItNames_WhereverTheFailureStood(string around, string scope)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        agents.PullsPack = true;

        // The used workflow's own files, beside the definition that names them.
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "pipeline", "schemas", "plan.schema.json"), "{\"type\":\"object\"}\n");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "pipeline", "prompts", "plan.md"), "Plan the work.\n");
        await GraphedTreeAsync(kit, (Path.Combine("src", "Alpha.cs"), "namespace Demo;\n\npublic sealed class Alpha\n{\n}\n"));
        var (definition, problems) = WorkflowResolver.Resolve(
            Graphed(after: "  - name: work\n    dependsOn: [think]\n    use: ./pipeline/pipeline.yml\n"),
            "flow",
            path => path == "flow/pipeline/pipeline.yml"
                ? """
                    name: pipeline
                    steps:
                      - name: plan
                        type: reason
                        prompt: prompts/plan.md
                        outputs: schemas/plan.schema.json
                      - name: group
                        dependsOn: [plan]
                        steps:
                          - name: build
                            type: orient
                            onFailure: recover
                      - name: items
                        dependsOn: [plan]
                        forEach: plan.items
                        steps:
                          - name: build
                            type: orient
                            onFailure: recover
                      - name: rounds
                        dependsOn: [plan]
                        repeat:
                          until: gate.ok
                          maxIterations: 2
                        steps:
                          - name: gate
                            type: orient
                            onFailure: recover
                    recover:
                      onSuccess: failed-step
                      onFailure: pause
                      steps:
                        - name: mend
                          type: reason
                          graphFrom: plan
                          prompt: prompts/plan.md
                          outputs: schemas/plan.schema.json
                    """
                : null);

        Assert.Empty(problems);

        var card = Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>((await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout)).Resolve("Alpha")).Card;
        kit.Harness.OrchestrationStore.WriteWorkingSet(kit.Layout.InstanceDirectory("work.plan", "a9"), new DssHarness.Core.Codebase.CodebaseWorkingSet([new DssHarness.Core.Codebase.WorkingSetNode(card.Id, [DssHarness.Core.Codebase.WorkingSetUses.Edited], 1, card.Handle, card.Path, card.Start, card.End, card.Hash, Gone: false)]));

        var now = DateTimeOffset.UtcNow;
        IReadOnlyList<FlowStepRecord> records =
        [
            Of("codebase", "codebase"),
            Of("work", "work"),
            Of("work.plan", "work.plan") with { Agent = "a9" },
            .. scope == $"work.{around}" ? Array.Empty<FlowStepRecord>() : [Of($"work.{around}", $"work.{around}")],
            Of(scope, $"work.{around}"),
            Of($"{scope}.recover", "work.recover"),
        ];
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, new FlowFile(2, "o1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, records, [], now));

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph)
            .RunAsync(Graphing(kit, definition, "work.recover.mend", instance: $"{scope}.recover.mend", prompt: "Mend it."), Token);

        Assert.True(result.Passed, result.Error);

        var pack = PulledPack(agents, agents.Asked.Single());
        Assert.True(pack.Contains("class Alpha | src/Alpha.cs:3-5", StringComparison.Ordinal), $"the pack is not seeded from the step its recovery names:\n{pack}");

        FlowStepRecord Of(string instance, string path)
        {
            var placed = definition.PlaceOf(path)!;
            return new(instance, placed.Name, placed.Step.IsGroup, "Done", 1, 1, [], [], Type: placed.Step.Type, StartedAt: now, FinishedAt: now) { Place = placed.Index };
        }
    }

    /// <summary>
    /// A step that goes on with another's work shapes its own pack: its own graphFrom and graphPromptTokens, where it says
    /// them, are what its pack is made by - the shipped flow's menders start theirs from their changes - while its mode is
    /// the step's its chain began with.
    /// </summary>
    [Fact]
    public async Task TheShippedFlowsMender_StartsItsPackFromItsChanges()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var workflows = Path.Combine(kit.Main, ".harness-config", "workflows");
        WorkflowTemplates.EnsureShipped(workflows, kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        var definition = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/implementation/implementation.yml", File.ReadAllText(Path.Combine(workflows, "implementation", "implementation.yml"))),
            "implementation",
            relative => File.ReadAllText(Path.Combine([workflows, .. relative.Split('/')]))).Definition;
        var mend = FlowScope.Declared(definition).First(one => one.Step.Name == "mend" && one.Path.StartsWith("rounds.", StringComparison.Ordinal));
        var implement = ResumeChain.Root(definition, mend, mend.Step);

        Assert.Equal(("implement", WorkflowStep.GraphFromChanges, (string?)null), (implement.Name, mend.Step.GraphFrom, implement.GraphFrom));

        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config)
            .Replace("\"tiers\": [\"best\"]", "\"tiers\": [\"best\", \"balanced\"]", StringComparison.Ordinal)
            .Replace("\"efforts\": [\"high\"]", "\"efforts\": [\"high\", \"xhigh\"]", StringComparison.Ordinal)
            .Replace("\"tierConfig\": { \"best\": [\"claude-opus-5-5\"] }", "\"tierConfig\": { \"best\": [\"claude-opus-5-5\"], \"balanced\": [\"claude-opus-5-5\"] }", StringComparison.Ordinal));
        var run = Graphing(kit, definition, mend.Path, instance: "rounds#1.items[0].mend", made: false);
        await kit.CreateReadingAgentAsync("a9");

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(run, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(WorkflowStep.GraphFromChanges, result.Graph!["from"]!.GetValue<string>());
    }

    /// <summary>
    /// The step's <c>find</c> breaks a tie by how near each node is to the step's own work - its pack, the files its prompt
    /// names - so of two declarations that match alike, the one its task names comes first, whatever their ids say.
    /// </summary>
    [Fact]
    public async Task AStepsFind_BreaksATieByNearnessToItsWork()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(
            kit,
            (Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n"),
            (Path.Combine("src", "Two", "Widget.cs"), "namespace Two;\n\npublic sealed class Widget\n{\n}\n"));
        var widgets = (await CodebaseGraphQueriesOf(kit.Harness.CodebaseGraph, kit.Layout)).Find("Widget", "type", null, 10, 0).Cards.OrderBy(card => card.Id, StringComparer.Ordinal).ToList();

        Assert.Equal(2, widgets.Count);

        // The task names the namespace of the one the ids put last: its pack holds that one, and not the other.
        var named = widgets[^1].Path;
        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed(), prompt: $"Look under {widgets[^1].Qualified.Split('.')[0]}."), Token);

        Assert.True(result.Passed, result.Error);

        var support = agents.Asked.Single().Graph!;
        var found = await support.Tool!.RunAsync(new JsonObject { ["op"] = "find", ["query"] = "Widget", ["kind"] = "type" }, support.Operations!, Token);
        var near = found.Text.IndexOf($"| {named}:", StringComparison.Ordinal);
        var far = found.Text.IndexOf($"| {widgets[0].Path}:", StringComparison.Ordinal);

        Assert.True(near >= 0 && far > near, $"the nearer declaration is not first:\n{found.Text}");
    }

    /// <summary>
    /// What the agent still read whole is counted on every client's form of a read, as the working set reads its calls:
    /// Claude Code's Read with neither an offset nor a limit as much as view_file with neither a page nor a start nor an end,
    /// whose answer gave the file's numbered lines - a ranged read of either, a page of a file and a whole read the
    /// narrowing answered with the file's outline are no whole reads.
    /// </summary>
    [Fact]
    public async Task EveryClientsWholeFileRead_IsCountedInTheStepsFigures()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var directory = kit.Layout.InstanceDirectory("think", "a9");
        Directory.CreateDirectory(directory);
        var stream = StoredStream.Open(kit.Harness.FileSystem, directory, new Masking());
        const string Outlined = "'src/Planner.cs' is 300 lines and in the codebase graph, so its outline is given in place of the whole file: read the lines you need with start_line and end_line\noutline of src/Planner.cs (1 declaration(s)):\n0a1b2c type public sealed class Planner | src/Planner.cs:3-300 #0a1b2c3d";
        var calls = new (string Id, string Tool, string Input, string Result)[]
        {
            ("1", ClaudeCodeTools.Read, "{\"file_path\":\"src/Planner.cs\"}", "1\tnamespace Demo;"),
            ("2", ClaudeCodeTools.Read, "{\"file_path\":\"src/Planner.cs\",\"offset\":2,\"limit\":3}", "1\tnamespace Demo;"),
            ("3", AgentTools.ViewFile, "{\"path\":\"src/Planner.cs\"}", "1\tnamespace Demo;"),
            ("4", AgentTools.ViewFile, "{\"path\":\"src/Planner.cs\",\"start_line\":2}", "1\tnamespace Demo;"),
            ("5", AgentTools.ViewFile, "{\"path\":\"src/Planner.cs\",\"page\":2}", "1\tnamespace Demo;"),
            ("6", AgentTools.ViewFile, "{\"path\":\"src/Planner.cs\"}", Outlined),
        };

        foreach (var (id, tool, input, answer) in calls)
        {
            await stream.EmitAsync(new ToolCallStarted(id, tool, AgentToolRunner.ClaudeCode));
            await stream.EmitAsync(new ToolCallFinished(id, true, TimeSpan.Zero, input, answer));
        }

        stream.Dispose();

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed()), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(2, result.Graph!["wholeFileReads"]!["count"]!.GetValue<int>());
        Assert.Equal(2 * DssHarness.Core.Codebase.EstimatedTokens.Of("1\tnamespace Demo;"), result.Graph["wholeFileReads"]!["tokens"]!.GetValue<int>());
    }

    /// <summary>
    /// The whole reads the narrowing answered with an outline are counted apart in the step's figures, from its
    /// graph.jsonl: how many, what reading them whole would have cost and what the outlines given in their place cost - and
    /// a read an earlier build denied, which still reads, is counted in no figure.
    /// </summary>
    [Fact]
    public async Task TheWholeReadsAnsweredWithAnOutline_AreCountedApartInTheStepsFigures()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await GraphedTreeAsync(kit);
        var directory = kit.Layout.InstanceDirectory("think", "a9");
        Directory.CreateDirectory(directory);
        kit.Harness.OrchestrationStore.AppendGraphStepLine(directory, new GraphOutlinedLine("src/Planner.cs", 300, 2500, 120));
        kit.Harness.OrchestrationStore.AppendGraphStepLine(directory, new GraphOutlinedLine("src/Other.cs", 240, 1800, 90));
        kit.Harness.OrchestrationStore.AppendGraphStepLine(directory, new GraphDeniedLine("src/Older.cs", 260, 2100));

        var result = await Runner(kit, agents, graphService: kit.Harness.CodebaseGraph).RunAsync(Graphing(kit, Graphed()), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal("""{"count":2,"tokens":4300,"outlineTokens":210}""", result.Graph!["outlinedReads"]!.ToJsonString());
        Assert.Null(result.Graph["partial"]);
        Assert.Null(result.Graph["deniedReads"]);
    }
}
