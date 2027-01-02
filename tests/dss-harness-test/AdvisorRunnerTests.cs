using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;
using DssHarness.Core.Secrets;
using DssHarness.Core.Worktrees;
using NSubstitute;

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

        /// <summary>Where set, what the run does in place of <see cref="Answer"/>, given its request and its token: its tools called as a client calls them.</summary>
        public Func<AgentStepRequest, CancellationToken, Task<AgentRunResult>>? Works { get; set; }

        /// <summary>The events the run says before it answers, as a client says them.</summary>
        public List<AgentEvent> Says { get; } = [];

        /// <summary>Where set, the run holds after saying its events until its token ends it, as a client cancelled part way does.</summary>
        public TaskCompletionSource? HoldsAfterSaying { get; set; }

        /// <summary>
        /// Where set, what the held run's stop left of its making, raised as a stop that says it does
        /// (<see cref="StoppedLeavingException"/>); a plain stop otherwise.
        /// </summary>
        public string? LeftOnItsStop { get; set; }

        /// <summary>Where set, what the held run met on its way out as its stop came, raised together with the stop (<see cref="KnownCauses.BesideFailure"/>).</summary>
        public Exception? MetBesideItsStop { get; set; }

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

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException stopped) when (LeftOnItsStop is { } left)
                {
                    throw new StoppedLeavingException(left, cancellationToken, stopped);
                }
                catch (OperationCanceledException stopped) when (MetBesideItsStop is { } met)
                {
                    throw KnownCauses.BesideFailure(stopped, met);
                }
            }

            return Works is { } works ? await works(step, cancellationToken) : Answer(step);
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
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "prompts", "recommend.md"), Recommend);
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
    internal static AdvisorRunner Runner(OrchestrationKit kit, IAgentRunner agents, DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null, DssHarness.Core.Agents.Isolation.IAgentIsolation? isolation = null, IFileSystem? fileSystem = null, IWorktreeService? worktrees = null, AgentTreeRooms? treeRooms = null, FlowLegTools? legTools = null, TimeProvider? clock = null)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            agents,
            fileSystem ?? kit.Harness.FileSystem,
            new AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform),
            kit.Harness.Output,
            isolation ?? new TestIsolation(),
            new FlowRunOwner(kit.Harness.OrchestrationStore, kit.Harness.Identity),
            worktrees ?? kit.Harness.WorktreeService,
            kit.Harness.GitClient,
            updates,
            clock,
            treeRooms,
            legTools);

    /// <summary>The run's records, holding the commit step <paramref name="call"/> is asked of.</summary>
    internal static void WriteACommitStep(OrchestrationKit kit, FlowAdvisorCall call)
    {
        var store = kit.Harness.OrchestrationStore;
        store.WriteDefinition(kit.Layout, call.Place!.Definition);
        store.WriteFlow(
            kit.Layout,
            new FlowFile(2, "o1", "flow", FlowRunContext.DigestOf(call.Place.Definition), new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [new FlowStepRecord("save", "save", false, "Done", 1, 1, [], [], "commit")], [], DateTimeOffset.UnixEpoch));
    }

    /// <summary>What the engine asks of every recommendation of a question whose answers make no work, after the prompt.</summary>
    private const string Asks = "\n\n## What the run asks of every recommendation\n\n- Recommend the best solution for the long term, never a workaround.\n- `why`: " + FlowAdviceWords.ToThePerson;

    /// <summary>The two answers a turn limit's question takes, neither with a text.</summary>
    private static readonly IReadOnlyList<FlowQuestionOption> LimitAnswers =
        [new FlowQuestionOption("more", "one more of what was bounded"), new FlowQuestionOption("retry", "the step runs again as a new attempt")];

    /// <summary>The advisor's prompt the kit declares (<c>prompts/recommend.md</c>), as the asking reads it where the question is raised.</summary>
    internal const string Recommend = "Question of\n{question.step}\nkind\n{question.kind}\nproblem\n{question.problem}\nThe answers:\n{question.answers}\nThe bar:\n{recommendations}\nThe input:\n{input.request}\n";

    /// <summary>
    /// A question the engine raised, as it hands it to the advisor runner: the advisor's prompt read where the question was
    /// raised, with the run's values it reads made there (<see cref="FlowAdvisorCall.Prompt"/>, by <see cref="FlowRunValues.KeptFor"/>) -
    /// the kit's own, or <paramref name="prompt"/> - for the runner reads
    /// none of the workflow's files itself.
    /// </summary>
    internal static FlowAdvisorCall Call(OrchestrationKit kit, string? agent = "reader", string instance = "think", IReadOnlyList<FlowQuestionOption>? answers = null, string prompt = Recommend)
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
            new FlowRunPlace(kit.Main, "o1", StartCommit: null, WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: orient\n    type: orient\n")))
        {
            Ids = OrchestrationKit.Spelt,
            Prompt = new FlowRunValues(_ => null).KeptFor(prompt),
        };

    /// <summary>A run held in memory alone has no repository for its advisor to work in: the asking is refused as the engine's fault, naming the question it was asked.</summary>
    [Fact]
    public async Task AnAskingOfARunHeldInMemoryAlone_IsRefused_NamingItsQuestion()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Runner(kit, new Agents()).AdviseAsync(Call(kit) with { Place = null }, Token));

        Assert.Equal(HarnessExit.InternalError, refused.ExitCode);
        Assert.Equal("the advisor asked question 'q1' is of a run held in memory alone, which has no repository for it to work in", refused.Message);
    }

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

        // The run holds the step that asks by its key: its directory is named by it, and nothing the advisor reads is.
        var call = Call(kit).ByKey();
        var advice = await runner.AdviseAsync(call, Token);
        var directory = Path.Combine(kit.Layout.InstanceDirectory(call.Instance, "reader"), "advice", "1");

        Assert.Equal(("more", "it was nearly done", "claude-opus-5-5", directory), (advice.Answer, advice.Why, advice.Model, advice.Directory));

        var asked = agents.Asked.Single();

        Assert.Equal(("claude-opus-5-5", "reader", $"{call.Instance}/advice/1"), (asked.Model, asked.Agent, asked.StepInstance));
        Assert.Equal((directory, Path.Combine(directory, "sessions")), (asked.RecordDirectory, asked.SessionsDirectory));
        Assert.Equal(kit.Worktree("reader"), asked.Workspace.Worktree);
        Assert.Equal(Path.Combine(directory, "work"), asked.Workspace.WorkDirectory);

        // An agent that only reads starts the advice in its own tree, as its step starts there; the advice's own work
        // directory is there before its client is handed it, all the advice writes - never the asking agent's tree.
        Assert.Equal((kit.Worktree("reader"), true), startsIn);
        Assert.True(Directory.Exists(asked.Workspace.WorkDirectory));
        Assert.Equal([asked.Workspace.WorkDirectory], asked.Ground!.WritableRoots);

        // Of the main checkout it reads the run's records and the legs' logs, and no file a fold may write while it advises.
        Assert.DoesNotContain(kit.Main, asked.Ground.ReadRoots);
        Assert.Contains(kit.Layout.Directory, asked.Ground.ReadRoots);
        Assert.Contains(new HarnessLayout(kit.Main, kit.Main).RunsDirectory, asked.Ground.ReadRoots);
        Assert.Equal(
            "Question of\nthink\nkind\nturnLimit\nproblem\n'think' reached its turns (12 turns)\nTried: attempt 1 of the step\nThe answers:\n- more: one more of what was bounded\n- retry: the step runs again as a new attempt\nThe bar:\nPrefer the cheaper answer.\n\nThe input:\nbuild the login" + Asks,
            asked.Prompt);
        Assert.Equal(
            """{"type":"object","properties":{"answer":{"type":"string","enum":["more","retry"]},"why":{"type":"string"}},"required":["answer","why"],"additionalProperties":false}""",
            asked.Output!.Schema);
        Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonNode.Parse(asked.Output.Schema)!));
        Assert.Equal("q1", asked.Output.Name);
        Assert.Null(asked.Output.AskRounds);
    }

    /// <summary>
    /// The advisor asked for a step that works in no agent's tree reads a copy of the main tree's HEAD, no file a fold may write
    /// while it thinks, and is told the commit and the name of each file the main checkout holds changed in no commit. The copy
    /// is kept and moved to the HEAD of the next asking. Red where the main checkout is its root.
    /// </summary>
    [Fact]
    public async Task AStepWithNoAgentsTree_IsAdvisedOverACopyOfHead_MovedToTheNext_ToldWhatIsInNoCommit()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        OrchestrationKit.Write(kit.Main, "read.txt", "committed\n");
        await kit.Harness.CommitAllAsync(kit.Main, "one", Token);
        var first = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        OrchestrationKit.Write(kit.Main, "read.txt", "not yet\n");
        OrchestrationKit.Write(kit.Main, "new.txt", "new\n");
        var held = new List<string>();
        agents.Answer = step =>
        {
            held.Add(File.ReadAllText(Path.Combine(step.Workspace.WorkingDirectory, "read.txt")).Trim());
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}""");
        };

        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null), Token);
        await kit.Harness.CommitAllAsync(kit.Main, "two", Token);
        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null) with { QuestionId = "q2" }, Token);
        var second = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        var copy = Path.Combine(kit.Layout.TempDirectory, "advisor");
        Assert.Equal(["committed", "not yet"], held);
        Assert.All(agents.Asked, asked => Assert.Equal((copy, copy), (asked.Workspace.Worktree, asked.Workspace.WorkingDirectory)));
        Assert.All(agents.Asked, asked => Assert.Equal([asked.Workspace.WorkDirectory], asked.Ground!.WritableRoots));
        Assert.All(agents.Asked, asked => Assert.DoesNotContain(kit.Main, asked.Ground!.ReadRoots));
        Assert.Contains(
            $"\n\n## What you read of the repository\n\nThe main tree at commit {ReportText.Commit(first)}, in your working directory. The main checkout holds changes in no commit, "
            + $"which you cannot read; where your answer rests on one, say so: {Names.All(["read.txt", "new.txt"])}.\n\n",
            agents.Asked[0].Prompt,
            StringComparison.Ordinal);
        Assert.Contains($"\n\nThe main tree at commit {ReportText.Commit(second)}, in your working directory. Every change in the main checkout is committed.\n\n", agents.Asked[1].Prompt, StringComparison.Ordinal);
        Assert.Equal([copy], Directory.GetDirectories(kit.Layout.TempDirectory, "advisor*"));
    }

    /// <summary>
    /// An agent whose step was stopped before its first launch has a record and no tree: its question is advised over the copy of the main tree's HEAD, never lost for a directory that is not there. Red where the advice starts in
    /// the tree the record names.
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseTreeIsNotMade_IsAdvisedOverTheCopy()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        await kit.CreateReadingAgentAsync("reader");
        Directory.Delete(kit.Worktree("reader"), recursive: true);
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}""");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Equal("more", advice.Answer);
        Assert.Equal(Path.Combine(kit.Layout.TempDirectory, "advisor"), Assert.Single(agents.Asked).Workspace.WorkingDirectory);
    }

    /// <summary>
    /// An asking at another commit, while the kept copy is read, is given a copy of its own, taken away as it ends: the copy a
    /// model reads never moves under it. One at the same commit reads the kept one beside it.
    /// </summary>
    [Fact]
    public async Task AnAskingAtAnotherCommit_WhileTheCopyIsRead_HasOneOfItsOwn_TakenAwayAfter()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        agents.HoldsAfterSaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = Runner(kit, agents).AdviseAsync(Call(kit, agent: null), stop.Token);
        await agents.HoldsAfterSaying.Task.WaitAsync(Token);
        agents.HoldsAfterSaying = null;
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}""");

        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null) with { QuestionId = "q2" }, Token);
        OrchestrationKit.Write(kit.Main, "later.txt", "later\n");
        await kit.Harness.CommitAllAsync(kit.Main, "later", Token);
        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null) with { QuestionId = "q3" }, Token);

        var copy = Path.Combine(kit.Layout.TempDirectory, "advisor");
        Assert.Equal([copy, copy, $"{copy}-2"], agents.Asked.Select(asked => asked.Workspace.WorkingDirectory));
        Assert.False(File.Exists(Path.Combine(copy, "later.txt")), "the copy that is read was moved");
        Assert.Equal([copy], Directory.GetDirectories(kit.Layout.TempDirectory, "advisor*"));

        await stop.CancelAsync();
        _ = await reading;
    }

    /// <summary>
    /// A commit step's question is about the change that is in no commit yet: its advisor reads the live main checkout, no copy
    /// made, and holds read on it. Every other step with no agent's tree, and the run's own question, hold nothing.
    /// </summary>
    [Fact]
    public async Task ACommitStepsQuestion_IsAdvisedOverTheLiveMainCheckout_WhichItHolds()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var call = Call(kit, agent: null, instance: "save");
        WriteACommitStep(kit, call);

        _ = await Runner(kit, agents).AdviseAsync(call, Token);

        var asked = Assert.Single(agents.Asked);
        Assert.Null(asked.Workspace.Worktree);
        Assert.Contains(kit.Main, asked.Ground!.ReadRoots);
        Assert.Contains($"\n\nThe main checkout, '{kit.Main}', as it stands, with its changes in no commit.\n\n", asked.Prompt, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(kit.Layout.TempDirectory, "advisor")));

        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read)], FlowClaims.OfAdvice(null, "commit"));
        Assert.Equal([new FlowClaim("a1", FlowClaimKind.Read)], FlowClaims.OfAdvice("a1", "commit"));
        Assert.Empty(FlowClaims.OfAdvice(null, "pause"));
        Assert.Empty(FlowClaims.OfAdvice(null, null));
    }

    /// <summary>A changed file the advisor may not read is counted in what it is told of the main checkout, never named. Red where every path is.</summary>
    [Fact]
    public async Task AChangedFileItMayNotRead_IsCounted_NeverNamed()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"providers\": [", "\"agentPolicy\": { \"restrictions\": [\"Read(vault/**)\"] },\n  \"providers\": [", StringComparison.Ordinal));
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        OrchestrationKit.Write(kit.Main, "vault/hidden.txt", "one\n");

        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null), Token);
        OrchestrationKit.Write(kit.Main, "seen.txt", "two\n");
        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null) with { QuestionId = "q2" }, Token);

        Assert.Contains(" where your answer rests on one, say so: 1 path(s) you may not read.\n\n", agents.Asked[0].Prompt, StringComparison.Ordinal);
        Assert.Contains($" where your answer rests on one, say so: {Names.All(["seen.txt"])}, and 1 path(s) you may not read.\n\n", agents.Asked[1].Prompt, StringComparison.Ordinal);
        Assert.All(agents.Asked, asked => Assert.DoesNotContain("hidden.txt", asked.Prompt, StringComparison.Ordinal));
    }

    /// <summary>
    /// A copy whose first files are being written stands on no commit, so one whose git was killed then, holding a part of it, is made again before an
    /// advisor reads it; and one whose making a stop ends is taken back whole. Red where the copy is said to stand on the commit before its files are there.
    /// </summary>
    [Fact]
    public async Task ACopyGitWasKilledMaking_IsMadeAgain_BeforeAnAdvisorReadsIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, ".gitattributes", "slow.txt filter=slow\n");
        OrchestrationKit.Write(kit.Main, "slow.txt", "whole\n");
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var copy = kit.Layout.AdvisorCopy(1);
        var writing = temp.Combine("writing");
        await kit.Harness.RunGitAsync(kit.Main, ["config", "filter.slow.smudge", $": > '{writing.Replace('\\', '/')}'; sleep 600"], Token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var making = kit.Harness.WorktreeService.CreateCopyAsync(kit.Main, copy, head, stop.Token);

        await TestWaits.UntilAsync(() => File.Exists(writing), Token, making);

        var part = await kit.Harness.WorktreeService.FindCopyAsync(kit.Main, copy, Token);
        Assert.Equal((true, null, false), (part is not null, part?.Commit, File.Exists(Path.Combine(copy, "slow.txt"))));

        // What a kill then would leave, set aside: the stop takes the copy back.
        var aside = temp.Combine("aside");
        foreach (var directory in Directory.EnumerateDirectories(copy, "*", SearchOption.AllDirectories).Prepend(copy))
        {
            Directory.CreateDirectory(Path.Combine(aside, Path.GetRelativePath(copy, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(copy, "*", SearchOption.AllDirectories).Where(file => !file.EndsWith(".lock", StringComparison.Ordinal)))
        {
            File.Copy(file, Path.Combine(aside, Path.GetRelativePath(copy, file)));
        }

        await stop.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => making);
        Assert.False(Directory.Exists(copy));
        Directory.Move(aside, copy);
        await kit.Harness.RunGitAsync(kit.Main, ["config", "--unset", "filter.slow.smudge"], Token);
        string? read = null;
        agents.Answer = step =>
        {
            read = File.ReadAllText(Path.Combine(step.Workspace.WorkingDirectory, "slow.txt")).Trim();
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}""");
        };

        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null), Token);

        Assert.Equal("whole", read);
        Assert.Equal(head, (await kit.Harness.WorktreeService.FindCopyAsync(kit.Main, copy, Token))!.Commit);
        Assert.Contains("advisor: WARN - the copy the advisor reads is made again: it stands on no commit, as one whose files were not all written", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A git that hangs as it makes one run's copy holds up no advisor of another repository's run: the second is advised while the first still waits, and the first, stopped, says it was. Red, never ending, where one
    /// gate is held for every run of the process.
    /// </summary>
    [Fact]
    public async Task AGitThatHangsMakingARunsCopy_HoldsUpNoAdvisorOfAnotherRepositorys()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var (free, others) = await ReadyAsync(other);
        OrchestrationKit.Write(kit.Main, ".gitattributes", "slow.txt filter=slow\n");
        OrchestrationKit.Write(kit.Main, "slow.txt", "whole\n");
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        await free.Harness.CommitAllAsync(free.Main, "configured", Token);
        var writing = temp.Combine("writing");
        await kit.Harness.RunGitAsync(kit.Main, ["config", "filter.slow.smudge", $": > '{writing.Replace('\\', '/')}'; sleep 600"], Token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var hanging = Runner(kit, agents).AdviseAsync(Call(kit, agent: null), stop.Token);
        await TestWaits.UntilAsync(() => File.Exists(writing), Token, hanging);

        _ = await Runner(free, others).AdviseAsync(Call(free, agent: null), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(free.Layout.AdvisorCopy(1), Assert.Single(others.Asked).Workspace.WorkingDirectory);
        Assert.False(hanging.IsCompleted);
        await stop.CancelAsync();
        var stopped = await hanging.WaitAsync(TestBound.Hang, Token);
        Assert.Equal(((string?)null, FlowAdvice.StoppedNotObtained(new OperationCanceledException(stop.Token))), (stopped.Answer, stopped.NotObtained));
        Assert.Empty(agents.Asked);
    }

    /// <summary>A copy that stands ready is read while another holds the main tree's lock, as a leg on the main tree does for as long as it runs. Red, never ending, where the lock is taken before the copy is looked at.</summary>
    [Fact]
    public async Task ACopyThatStandsReady_IsRead_WhileTheMainTreesLockIsHeld()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null), Token);

        using (await MainTreeWriteLock.TakeAsync(kit.Main, Token))
        {
            _ = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null) with { QuestionId = "q2" }, Token);
        }

        Assert.Equal([kit.Layout.AdvisorCopy(1), kit.Layout.AdvisorCopy(1)], agents.Asked.Select(asked => asked.Workspace.WorkingDirectory));
    }

    /// <summary>
    /// The disk's room for the copy is weighed before it is made, by the owner of the agents' worktrees' room, and never waited for: short of it, the
    /// question is advised over the records alone, the advisor told so and the person warned, nothing made and nothing left claimed. The person is told who holds the room; the model, which may be told no
    /// other repository's tree or run, how many. With the room it is read. Red where the model is told as the person is.
    /// </summary>
    [Fact]
    public async Task WhereTheDiskHasNoRoomForTheCopy_TheAdvisorGoesOnWithoutIt_AndIsToldSo()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var bytes = (await kit.Harness.GitClient.SizeOfCheckOutAsync(kit.Main, head, Token)).Bytes;
        var disk = new ScriptedRoom(kit.Harness.FileSystem, bytes + (bytes / 2));
        var queue = new MachineDispatchQueue(disk, kit.Harness.Output, kit.Harness.Identity, temp.Combine("state", "admission.json"));
        var locator = Substitute.For<IRepositoryLocator>();
        _ = locator.LocateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(new HarnessLayout(kit.Main, kit.Main)));
        var rooms = new AgentTreeRooms(queue, disk, kit.Harness.GitClient, new TreeAdmission(HostDoubles.MachineSettings(kit.Harness.FileSystem), locator, kit.Harness.ContextLoader));
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var anothers = await rooms.ForACopyAsync(context, "anothers-run", "run-orchestrator", temp.Combine("anothers-tree"), head, "a worktree", _ => { }, Token);
        Assert.Null(anothers.Short);

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}""");
        var advice = await Runner(kit, agents, treeRooms: rooms).AdviseAsync(Call(kit, agent: null), Token);

        var without = Assert.Single(agents.Asked);
        Assert.Null(without.Workspace.Worktree);
        Assert.DoesNotContain(kit.Main, without.Ground!.ReadRoots);
        Assert.False(Directory.Exists(kit.Layout.AdvisorCopy(1)));
        Assert.Contains(
            $"\n\nNo file of the repository, as no copy of its HEAD could be made: there is no room for one on the disk, where the copy the advisor reads needs ",
            without.Prompt,
            StringComparison.Ordinal);
        Assert.Contains("advisor: WARN - question 'q1' of 'think' is advised without the repository's files: The copy the advisor reads was not made of commit ", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains(" claimed by 1 other(s) on this machine", without.Prompt, StringComparison.Ordinal);

        foreach (var name in new[] { "anothers-run", "anothers-tree" })
        {
            Assert.DoesNotContain(name, without.Prompt, StringComparison.Ordinal);
            Assert.Contains(name, kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        }

        // What the recommendation says of it is given to the advisor that weighs a person's idea, and is told again as it is read back after a crash.
        var recommended = new FlowRecommendation("given", "more", Why: "w") { Tests = advice.Tests, Reading = advice.Reading };
        _ = await Runner(kit, agents, treeRooms: rooms).AdviseAsync(Weighing(kit, 1) with { Idea = new FlowIdeaAsked(1, "why not less", [], recommended) }, Token);
        Assert.Contains("it read no file of the repository: there is no room for one on the disk, where the copy the advisor reads needs ", agents.Asked[1].Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("anothers-", agents.Asked[1].Prompt, StringComparison.Ordinal);
        JsonStateFile.Write(kit.Harness.FileSystem, Path.Combine(advice.Directory!, AgentRunner.ResultFileName), new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}"""), Token);
        Assert.Equal(advice.Reading, (await Runner(kit, agents, treeRooms: rooms).AdviseAsync(Call(kit, agent: null), Token)).Reading);
        Assert.Equal(2, agents.Asked.Count);

        anothers.Claim.Dispose();
        _ = await Runner(kit, agents, treeRooms: rooms).AdviseAsync(Call(kit, agent: null) with { QuestionId = "q2" }, Token);
        Assert.Equal(kit.Layout.AdvisorCopy(1), agents.Asked[2].Workspace.Worktree);

        // What it claimed is given back once it is made: another of the same size fits.
        var again = await rooms.ForACopyAsync(context, "o1", "advisor", kit.Layout.AdvisorCopy(2), head, "a copy", _ => { }, Token);
        Assert.Null(again.Short);
        again.Claim.Dispose();
    }

    /// <summary>Where no copy of HEAD can be made, the question is advised all the same, over the run's records and the legs' logs alone, the advisor told so and the person warned.</summary>
    [Fact]
    public async Task WhereNoCopyCanBeMade_TheAdvisorHasTheRecordsAlone_AndIsToldSo()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.FindCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<GitWorktree?>(null));
        _ = worktrees.CreateCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(WorktreeOutcome.Failed(CommandOutcome.Failed(HarnessExit.CommandFailed, "the disk is full."))));
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"w"}""");

        var advice = await Runner(kit, agents, worktrees: worktrees).AdviseAsync(Call(kit, agent: null), Token);

        var asked = Assert.Single(agents.Asked);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        Assert.Equal("more", advice.Answer);
        Assert.Null(asked.Workspace.Worktree);
        Assert.DoesNotContain(kit.Main, asked.Ground!.ReadRoots);
        Assert.Contains(kit.Layout.Directory, asked.Ground.ReadRoots);
        Assert.Contains(
            $"\n\nNo file of the repository, as no copy of its HEAD could be made: The copy the advisor reads could not be made of commit {ReportText.Commit(head)}: the disk is full. Say in your answer that you could not look.\n\n",
            asked.Prompt,
            StringComparison.Ordinal);
        Assert.Contains("advisor: WARN - question 'q1' of 'think' is advised without the repository's files: ", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The run's own question is weighed by the run's facts, and none are told of a run whose record names no step of its
    /// definition: no advice is obtained, the refusal of the record said as why, and no model is asked anything - an asking
    /// that met a refusal once its records were begun is answered so, for the run goes on past it (FlowAdvice.OfFailure).
    /// </summary>
    [Fact]
    public async Task TheRunsOwnQuestion_OverARecordThatNamesNoStepOfItsDefinition_IsRefused_AndNothingIsAsked()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        var call = Call(kit, agent: null, instance: FlowQuestions.RunsOwn);
        var store = kit.Harness.OrchestrationStore;

        store.WriteDefinition(kit.Layout, call.Place!.Definition);
        store.WriteFlow(
            kit.Layout,
            new FlowFile(2, "o1", "flow", FlowRunContext.DigestOf(call.Place.Definition), new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [new FlowStepRecord("orient", "nowhere.orient", false, "Done", 1, 1, [], [], "orient")], [], DateTimeOffset.UnixEpoch));

        var advice = await Runner(kit, agents).AdviseAsync(call, Token);

        Assert.Equal(
            ((string?)null, $"'{kit.Layout.StepsFile}', the record of 'orient', names step 'nowhere.orient', and the run's definition holds none there. The run's records and its definition do not agree, and a record is never guessed at; nothing was changed."),
            (advice.Answer, advice.NotObtained));
        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// An advisor's prompt that reads the run's own with no name after them - a prompt file changed after the check, which
    /// refuses it - is refused where it is filled, no advice obtained for the run to go on past (FlowAdvice.OfFailure), saying
    /// what the run's own are as the check says it, and no agent is asked: the run's values are never read whole; so is one that holds such a read, or a text with no name, on the side of a
    /// ?? its fill would pass over - the question it reads is there - refused from what it reads, never told as null; and so is
    /// a text of a name the workflow declares none of, there too. Red where a read that names none of them is read as the
    /// values whole (FlowRunValues.ReadBy), or passed over (FlowRefusedReads.Checked), or an undeclared text is left to be
    /// read where the run comes to it.
    /// </summary>
    [Theory]
    [InlineData("the run: {run}", "{run}")]
    [InlineData("the run: {question.problem ?? run}", "{question.problem ?? run}")]
    [InlineData("the text: {question.problem ?? text}", "{question.problem ?? text}")]
    [InlineData("the text: {question.problem ?? text.nope}", "{question.problem ?? text.nope}")]
    public async Task AnAdvisorsPromptThatNamesNoneOfTheRunsOwn_IsRefusedWhereItIsFilled_SayingWhatTheyAre(string prompt, string placeholder)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit, prompt: prompt), Token);
        var why = placeholder.EndsWith("text.nope}", StringComparison.Ordinal)
            ? "the workflow 'flow' declares no text 'nope', and the run declares none either"
            : placeholder.EndsWith("text}", StringComparison.Ordinal)
            ? "a text is read by its name alone: {text.<name>} with nothing under it"
            : $"the run's own are read by name alone, and this names none: {FlowRunValues.Own}";

        Assert.Equal(((string?)null, $"'{placeholder}': {why}"), (advice.Answer, advice.NotObtained));
        Assert.Empty(agents.Asked);
    }

    /// <summary>
    /// An advisor whose own definition keeps it from a red entry's log is told the question, the inputs and what the loops left
    /// with no line of the log but its last and no name of it, and reads the entry's digest by its id, its log no page of it; one
    /// it keeps from nothing, which reads files where the log stands, is told each as the run holds it, the log by its path. Red where the advisor's prompt goes out as
    /// the run holds what it reads (AdvisorRunner.PromptOf), or the entries it hands are kept nowhere (RedHands.Keep).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAdvisorsPolicy_HoldsWhatItsPromptSaysOfARedEntry(bool denied)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""");

        if (denied)
        {
            OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "agents", "advisor.md"), "---\nname: advisor\ndescription: recommends\nrestrictions: [\"Read(**/*.build.log)\"]\n---\nYou recommend.\n");
        }

        // A build's entry that hands its root beside its log's lines, with the ledger its step keeps of it, the last line alone.
        var directory = kit.Layout.InstanceDirectory("verify", null);
        var log = Path.Combine(directory, DssHarness.Core.Orchestration.OrchestratorLayout.StepLogsDirectoryName, "unit.build.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "begins\na.c:3: error: no x\nends\n");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (2, 2))], [], []);
        OrchestrationKit.Write(
            kit.Main,
            Path.Combine(directory, DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName),
            DssHarness.Core.Execution.LedgerReport.From([new DssHarness.Core.Execution.LegEntry { Leg = "unit", Verdict = DssHarness.Core.Execution.LegVerdict.Failed, Detail = "the build failed", TailPhase = "build", Digest = digest, LogTail = ["ends"] }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []) + "\n");
        var id = DssHarness.Core.Agents.Runtime.KeptResults.EntryId("verify", "unit");
        var red = new RedRead(id, "verify", null, "unit", log);
        JsonObject Entry() => new() { ["leg"] = "unit", ["tail"] = new JsonArray("begins", "ends"), ["digest"] = new JsonObject { ["errors"] = 1 }, ["log"] = log, ["read"] = id };

        var number = 0L;
        FlowOrigin From(FlowOriginKind kind, string written)
        {
            var reads = new FlowReads(_ => new(FlowValue.Of(Entry()), 0));
            return new FlowOrigin(kind, written, ++number) { Reads = reads.Close(kind == FlowOriginKind.Text ? FlowTemplate.Named(written) : [written]) };
        }

        IReadOnlyDictionary<string, FlowOrigin> Named(string name, FlowOrigin origin) => new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { [name] = origin };

        var advice = await Runner(kit, agents).AdviseAsync(
            Call(kit) with
            {
                Problem = "It printed [\"begins\",\"ends\"]. Go on?",
                ProblemFrom = From(FlowOriginKind.Text, "It printed {red.tail}. Go on?"),
                Inputs = new JsonObject { ["lines"] = new JsonArray("begins", "ends") },
                InputsFrom = Named("lines", From(FlowOriginKind.Value, "red.tail")),
                Prompt = new FlowRunValues(name => name == "leftover" ? FlowRunValues.LeftSaid(new JsonObject { ["loop"] = Entry() }) : null, () => (new JsonObject { ["loop"] = Entry() }, null)).KeptFor("{question.problem}\n{input.lines}\n{run.leftover}"),
                Reds = [red],
            },
            Token);

        Assert.Equal("more", advice.Answer);

        var prompt = agents.Asked.Single().Prompt;
        var kept = DssHarness.Core.Agents.Runtime.KeptResults.Of(kit.Harness.FileSystem, advice.Directory!).DigestOf(id);
        var lines = denied ? "[\"ends\"]" : "[\"begins\",\"ends\"]";

        Assert.StartsWith($"It printed {lines}. Go on?\nTried: attempt 1 of the step\n{lines}\n'loop' left {{\"leg\":\"unit\",\"tail\":{lines},\"digest\":", prompt, StringComparison.Ordinal);
        Assert.Contains(denied ? $"\"log\":null,\"read\":\"{id}\"" : $"\"log\":{JsonValue.Create(log).ToJsonString(DssHarness.Core.Agents.AgentEnvelope.Written)},\"read\":\"{id}\"", prompt, StringComparison.Ordinal);
        Assert.Equal(!denied, prompt.Contains("build.log", StringComparison.Ordinal));
        Assert.Equal(digest.Item("d1")!.ToJsonString(), kept!.Value.Digest.Item("d1")!.ToJsonString());
        Assert.Equal(denied ? null : log, kept.Value.Log);
    }

    /// <summary>
    /// A question whose making nothing says any more - its session ended between the asking step's record and the line that says
    /// where the question came from - is told its advisor as null, whatever else its prompt reads or does not, and why is said
    /// after the prompt's words and as the advisor's warning. Red where the advisor's prompt is filled again only where it names a
    /// log (FlowPromptFill.Retold), or where why is not said after its words or not warned (RedHands.Said).
    /// </summary>
    [Fact]
    public async Task AQuestionNothingSaysTheMakingOf_IsToldItsAdvisorAsNull_AndWhy()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""");
        const string Lost = "A value the run carried on is told as null, for the session that made it ended before the run's records said what it was read of.";
        var call = Call(kit, prompt: "{question.problem}") with
        {
            Problem = "It printed [\"begins\",\"ends\"]. Go on?",
            ProblemFrom = new FlowOrigin(FlowOriginKind.Lost, string.Empty, 7),
        };

        Assert.Equal("more", (await Runner(kit, agents).AdviseAsync(call, Token)).Answer);

        Assert.Equal($"null\nTried: attempt 1 of the step{Asks}\n\n{Lost}", agents.Asked.Single().Prompt);
        Assert.Equal(
            [$"advisor: WARN - question 'q1' of '{call.Spelling}': {Lost}"],
            kit.Harness.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.StartsWith("advisor: WARN", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What <c>{question.record}</c> reads is what the run stored of the step that asks, which it says by its spelling, at the
    /// head of the record and in the list of its steps, in a run that names the step by its key.
    /// </summary>
    [Fact]
    public async Task TheQuestionsRecord_SaysTheStepThatAsksByItsSpelling()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""");

        Assert.Equal("more", (await Runner(kit, agents).AdviseAsync(Call(kit, instance: "rounds#2.items[1].think", prompt: "{question.record}").ByKey(), Token)).Answer);

        var prompt = agents.Asked.Single().Prompt;

        Assert.StartsWith("You are going on with work begun by step 'rounds#2.items[1].think'.", prompt, StringComparison.Ordinal);
        Assert.Contains("- step 'rounds#2.items[1].think' ended done.", prompt, StringComparison.Ordinal);
    }

    /// <summary>
    /// The advisor's prompt reads each text by its name as the call names it - the workflow that declares it and its file
    /// there, the used workflow's own and the run's alike, each read in its own workflow's directory - and a name the call
    /// names no text for obtains no advice, saying which workflow declares none, never read as nothing.
    /// </summary>
    [Fact]
    public async Task TheAdvisorsPromptReadsEachTextInTheDirectoryOfTheWorkflowThatDeclaresIt()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "pipeline", "texts", "closure.md"), "the pipeline's closure");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", "flow", "texts", "shared.md"), "the run's shared");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""");
        var call = Call(kit, prompt: "{text.closure}|{text.shared}") with
        {
            Advisor = Call(kit).Advisor with { Prompt = "prompts/texts.md" },
            Texts = new Dictionary<string, FlowAdvisorText>(StringComparer.Ordinal)
            {
                ["closure"] = new("flow/pipeline", "texts/closure.md"),
                ["shared"] = new("flow", "texts/shared.md"),
            },
        };

        _ = await Runner(kit, agents).AdviseAsync(call, Token);

        Assert.Equal($"the pipeline's closure|the run's shared{Asks}", agents.Asked.Single().Prompt);

        var undeclared = await Runner(kit, agents).AdviseAsync(call with { Texts = null }, Token);

        Assert.Equal(((string?)null, "'{text.closure}': the workflow 'flow' declares no text 'closure', and the run declares none either", 1), (undeclared.Answer, undeclared.NotObtained, agents.Asked.Count));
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
        Assert.Contains(new ClaudeTranscripts(kit.Harness.FileSystem, kit.Harness.Platform).ConfigDirectory, asked.Ground.Hidden.ClaudeCodeDirectories);
        Assert.Contains(Path.Combine(kit.Harness.Platform.HomeDirectory, ".ssh"), asked.Ground.Hidden.CredentialPlaces.Select(place => place.Path));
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
    /// The asking step's directory is spelt by the one owner of where a step instance is kept - the step's key, '_' and the
    /// first 32 hexadecimal digits of the SHA-256 of its instance id, as the run's store names it - and the advice's
    /// instance keeps the step's own id, with no separator of this machine.
    /// </summary>
    [Fact]
    public async Task AnAskingStepOfAWorkItem_KeepsItsAdviceWhereTheRunKeepsTheStep()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit, instance: "rounds#1.items[2].mend"), Token);
        var asked = agents.Asked.Single();

        Assert.Equal(Path.Combine(kit.Layout.AgentStepsDirectory("reader"), "_7873266ec515d505bcfb3a849c14c8a7", "advice", "1"), advice.Directory);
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
        var isolation = IsolationOver.Environment(platform, kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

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
    /// then, for that was spent, and says the asking was ended - then what the stop left of the asking's making, where it
    /// left something, never dropped with the stop. Red where the advisor's stop answers its own words alone
    /// (AdvisorRunner.AdviseAsync, FlowAdvice.StoppedNotObtained).
    /// </summary>
    [Theory]
    [InlineData(null, "the asking was ended before the advisor answered")]
    [InlineData("'1.part-1', the temporary copy made for '1', could not be removed: it is held", "the asking was ended before the advisor answered. Then, met beside it: '1.part-1', the temporary copy made for '1', could not be removed: it is held.")]
    public async Task AnAskingEndedPartWay_AnswersWithWhatItHadSpent(string? left, string said)
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0)));
        agents.HoldsAfterSaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agents.LeftOnItsStop = left;
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var asking = Runner(kit, agents).AdviseAsync(Call(kit), ending.Token);
        await agents.HoldsAfterSaying.Task.WaitAsync(TestBound.Hang, Token);
        await ending.CancelAsync();
        var advice = await asking.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (null, said, 1200L, (1000 * 10 + 200 * 50) / 1_000_000.0, Path.Combine(kit.Layout.InstanceDirectory("think", "reader"), "advice", "1")),
            (advice.Answer, advice.NotObtained, advice.Tokens, advice.Usd, advice.Directory));
    }

    /// <summary>
    /// An asking its token ends whose stop was raised together with a failure met on the way out - a record that could not
    /// be written - is ended as a stop ends it, read by what it began as: what it had spent, the asking said ended and the
    /// failure after it - never answered as a failure of its own in the words the two were raised together in. Red where the
    /// advisor reads its stop by its type (AdvisorRunner.AdviseAsync), or says it without what was met beside it
    /// (FlowAdvice.StoppedNotObtained).
    /// </summary>
    [Fact]
    public async Task AnAskingStoppedBesideAFailure_IsEndedAsAStopEndsIt_TheFailureSaidAfter()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0)));
        agents.HoldsAfterSaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agents.MetBesideItsStop = new IOException("There is not enough space on the disk.");
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var asking = Runner(kit, agents).AdviseAsync(Call(kit), ending.Token);
        await agents.HoldsAfterSaying.Task.WaitAsync(TestBound.Hang, Token);
        await ending.CancelAsync();
        var advice = await asking.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (null, "the asking was ended before the advisor answered. Then, met beside it: There is not enough space on the disk.", 1200L, (Exception?)null),
            (advice.Answer, advice.NotObtained, advice.Tokens, (Exception?)advice.Untold));
    }

    /// <summary>
    /// An asking its token ends whose stop was raised together with a defect of this tool's met on the way out raises the
    /// defect as it is - the stop beside it - for the session to end 70: never an asking ended as a stop ends it, nor one
    /// whose advice was not obtained, the defect folded into its words. Red where the advisor's stop catch reads a stop beside
    /// a defect as a stop (KnownCauses.StoppedWithoutDefect), or its last catch takes a defect for an advice not obtained
    /// (AdvisorRunner.AdviseAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingStoppedBesideADefect_RaisesTheDefect()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.HoldsAfterSaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agents.MetBesideItsStop = new InvalidOperationException("the table is broken.");
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var asking = Runner(kit, agents).AdviseAsync(Call(kit), ending.Token);
        await agents.HoldsAfterSaying.Task.WaitAsync(TestBound.Hang, Token);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAsync<AggregateException>(() => asking.WaitAsync(TestBound.Hang, Token));

        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Defect));
    }

    /// <summary>
    /// An asking its token ends whose stop was raised together with a place it could not see past on the way out is ended
    /// as a stop ends it - what it had spent, the asking said ended and the place after it - and carries the place beside
    /// that, as every asking carries one, for the engine to raise once the asking is recorded: never a place lost with the
    /// stop. Red where the advisor's stop catch carries no place (AdvisorRunner.AdviseAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingStoppedBesideAPlace_IsEndedAsAStopEndsIt_AndCarriesThePlace()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var untold = new UntoldPathException(Path.Combine(temp.Path, "locked", "x"), Path.Combine(temp.Path, "locked"), "is a directory this process may not look in");
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0)));
        agents.HoldsAfterSaying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agents.MetBesideItsStop = untold;
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var asking = Runner(kit, agents).AdviseAsync(Call(kit), ending.Token);
        await agents.HoldsAfterSaying.Task.WaitAsync(TestBound.Hang, Token);
        await ending.CancelAsync();
        var advice = await asking.WaitAsync(TestBound.Hang, Token);

        Assert.Same(untold, advice.Untold);
        Assert.Equal(
            (null, $"the asking was ended before the advisor answered. Then, met beside it: {KnownCauses.Refusal(untold).Message}", 1200L),
            (advice.Answer, advice.NotObtained, advice.Tokens));
    }

    /// <summary>
    /// An asking ended before it looked at the run's owner looks at none: it is ended as a stop ends it, whatever the owner
    /// would have met - a session lets its run go as it ends, and what cannot be read of the owner then is the letting go's to
    /// say. Red where the advisor reads the owner of a run whose session ended its asking (AdvisorRunner.AdviseAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingEndedBeforeItReadTheRunsOwner_ReadsNone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var ended = 0;
        var files = new AsRead(kit.Harness.FileSystem, "advisor.md", () =>
        {
            ended++;
            File.WriteAllText(kit.Layout.OwnerFile, "not an owner");
            ending.Cancel();
        });

        var advice = await Runner(kit, agents, fileSystem: files).AdviseAsync(Call(kit), ending.Token);

        Assert.Equal(1, ended);
        Assert.Empty(agents.Asked);
        Assert.Equal(new FlowAdvice(Answer: null, Why: null, Text: null, NotObtained: "the asking was ended before the advisor answered"), advice);
    }

    /// <summary>Does what a test says as a file of one name is read: as another thread acting at that moment.</summary>
    private sealed class AsRead(IFileSystem inner, string name, Action what) : PassThroughFileSystem(inner)
    {
        /// <inheritdoc/>
        public override Stream OpenRead(string path)
        {
            if (Path.GetFileName(path) == name)
            {
                what();
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// An asking stopped by a place it could not see past once it spent answers with what it had spent and the place
    /// beside it, for the engine to charge and record the call before it raises the place - never a failure that loses
    /// the spend.
    /// </summary>
    [Fact]
    public async Task AnAskingStoppedByAnUntoldPlace_AnswersWithWhatItHadSpent_AndThePlace()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var untold = new UntoldPathException(Path.Combine(temp.Path, "locked", "x"), Path.Combine(temp.Path, "locked"), "is a directory this process may not look in");
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0)));
        agents.Answer = _ => throw untold;

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Same(untold, advice.Untold);
        Assert.Equal(
            (null, untold.Message, 1200L, (1000 * 10 + 200 * 50) / 1_000_000.0),
            (advice.Answer, advice.NotObtained, advice.Tokens, advice.Usd));
    }

    /// <summary>
    /// An asking stopped by a refusal that carries a place it could not see past answers as one the place stopped: what it
    /// had spent, what failed as why no advice was obtained, and the place beside it - never only the refusal's words, which
    /// would lose the place the engine raises once the call is charged.
    /// </summary>
    [Fact]
    public async Task AnAskingStoppedByARefusalCarryingAPlace_AnswersWithWhatItHadSpent_AndThePlace()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var untold = new UntoldPathException(Path.Combine(temp.Path, "locked", "x"), Path.Combine(temp.Path, "locked"), "is a directory this process may not look in");
        var refused = KnownCauses.Refusal(untold);
        agents.Says.Add(new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0)));
        agents.Answer = _ => throw refused;

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Same(untold, advice.Untold);
        Assert.Equal(
            (null, HarnessException.CauseOf(refused), 1200L, (1000 * 10 + 200 * 50) / 1_000_000.0),
            (advice.Answer, advice.NotObtained, advice.Tokens, advice.Usd));
    }

    /// <summary>
    /// Whatever the asking meets once its directory is made, before the advisor's run too, is why no advice was obtained,
    /// said with where the asking's records are: here the run's own question, whose record is the run's facts, of a run
    /// whose state does not read. It says what failed alone (<see cref="HarnessException.CauseOf"/>), for the run goes on past
    /// it, never that nothing was changed, which the store's refusal says of the command it ends. Red where what is laid for
    /// the advisor's prompt is made outside what answers for it, and where the refusal's whole message is said.
    /// </summary>
    [Fact]
    public async Task ARunWhoseStateDoesNotRead_IsWhyNoAdviceWasObtained_WithTheAskingsDirectory()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        File.WriteAllText(kit.Layout.FlowFile, "{ not json");
        var unread = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadFlow(kit.Layout));

        // The refusal says more than what failed: what became of the command it ends, which is no word of a run going on.
        Assert.NotEqual(unread.Message, unread.Cause);

        var advice = await Runner(kit, agents).AdviseAsync(Call(kit, agent: null, instance: FlowQuestions.RunsOwn), Token);

        Assert.Equal(
            (null, unread.Cause, Path.Combine(kit.Layout.InstanceDirectory(FlowQuestions.RunsOwn, agent: null), "advice", "1")),
            (advice.Answer, advice.NotObtained, advice.Directory));
        Assert.Empty(agents.Asked);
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

    /// <summary>
    /// What a session a crash cut off left of an asking for the very same thing is taken up: an advisor that had answered is
    /// not asked again, its advice the one it gave with what it spent; one cut off before it answered is asked again, and what
    /// the first spent is found for whoever takes the run up, counted from its stored stream, unless a question says it. One
    /// the question says already is taken up where it answered; one that weighed something else is not.
    /// </summary>
    [Fact]
    public async Task AnAskingACrashCutOff_IsTakenUp_ItsAdviceKept_OrItsSpendCounted()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var used = new UsageReported(new AgentUsage(1000, 200, 0, 0, 0, 0), new AgentUsage(1000, 200, 0, 0, 0, 0));
        var answer = new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"more","why":"nearly done"}""") { Model = "claude-opus-5-5" };
        agents.Answer = _ => answer;
        var first = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        // What the real runner keeps of a run as it goes, and once it ended.
        using (var stream = StoredStream.Open(kit.Harness.FileSystem, first.Directory!, new Masking()))
        {
            await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, "anthropic"));
            await stream.EmitAsync(used);
        }

        var asking = new FlowAsking(first.Directory!, Idea: null, (1000 * 10 + 200 * 50) / 1_000_000.0, 1200, Agent: "reader");
        var cut = await Runner(kit, agents).AdviseAsync(Call(kit), Token);

        Assert.Equal(2, agents.Asked.Count);
        Assert.NotEqual(first.Directory, cut.Directory);
        Assert.Equal([new FlowAskingLeft("think", "q1", asking with { Uncounted = "the engine's process ended before all that its agent used was said" })], await LeftAsync(kit, agents, said: [cut.Directory!]));
        Assert.Empty(await LeftAsync(kit, agents, said: [first.Directory!, cut.Directory!]));

        JsonStateFile.Write(kit.Harness.FileSystem, Path.Combine(first.Directory!, AgentRunner.ResultFileName), answer, Token);
        var charged = Call(kit) with { Charged = [cut.Directory!] };
        var taken = await Runner(kit, agents).AdviseAsync(charged, Token);

        Assert.Equal(2, agents.Asked.Count);
        Assert.Equal(("more", "nearly done", first.Directory, asking.Usd, asking.Tokens), (taken.Answer, taken.Why, taken.Directory, taken.Usd, taken.Tokens));

        // Said on the question already, the one that answered is taken up all the same.
        var again = await Runner(kit, agents).AdviseAsync(Call(kit) with { Charged = [first.Directory!, cut.Directory!] }, Token);
        Assert.Equal((2, "more", first.Directory), (agents.Asked.Count, again.Answer, again.Directory));

        // An idea is another thing to weigh than the recommendation, and one idea than another.
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"outcome":"unclear","why":"it could be either"}""");
        var idea = await Runner(kit, agents).AdviseAsync(Weighing(kit, 1), Token);
        Assert.Equal((3, FlowIdea.Unclear), (agents.Asked.Count, idea.Idea!.State));
        _ = await Runner(kit, agents).AdviseAsync(Weighing(kit, 2), Token);
        Assert.Equal(4, agents.Asked.Count);
    }

    /// <summary>
    /// An advice whose <c>asked.json</c> does not read was paid for all the same: it is found, its cost not known and no
    /// question's; one whose result does not read is its question's, its cost not known either, and the question is asked again.
    /// </summary>
    [Fact]
    public async Task AnAdviceWhoseRecordsDoNotRead_IsFound_ItsCostNotKnown()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        var first = await Runner(kit, agents).AdviseAsync(Call(kit), Token);
        var second = await Runner(kit, agents).AdviseAsync(Call(kit) with { QuestionId = "q2" }, Token);
        File.WriteAllText(Path.Combine(first.Directory!, AdvisorRunner.AskedFileName), "{");
        File.WriteAllText(Path.Combine(second.Directory!, AgentRunner.ResultFileName), "{");

        var left = await LeftAsync(kit, agents);

        Assert.Equal<(string?, string, string?)>([(null, first.Directory!, "reader"), ("q2", second.Directory!, "reader")], left.Select(one => (one.Question, one.Asking.Advice, one.Asking.Agent)));
        Assert.All(left, one => Assert.StartsWith("its records do not read: ", one.Asking.Uncounted, StringComparison.Ordinal));

        _ = await Runner(kit, agents).AdviseAsync(Call(kit) with { QuestionId = "q2" }, Token);
        Assert.Equal(3, agents.Asked.Count);
    }

    /// <summary>What the runner finds left of the asking step's advices that no question says, read anew as an engine that takes the run up does.</summary>
    private static Task<IReadOnlyList<FlowAskingLeft>> LeftAsync(OrchestrationKit kit, Agents agents, params string[] said)
        => ((IFlowAdvisorRunner)Runner(kit, agents)).LeftAsync(Call(kit).Place, [("think", "reader")], said.ToHashSet(StringComparer.Ordinal), new FlowAdvicesLeft(), Token);

    /// <summary>
    /// What a step's advices were asked for is read once an engine, however many questions of the step it advises: one read for
    /// each advice an earlier session left, and none for each made since.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public void WhatAStepsAdvicesWereAskedFor_IsReadOnceAnEngine(int count)
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var reads = new CountedReads(files, AdvisorRunner.AskedFileName);
        List<int?> numbers = [];

        void Ask(FlowAdvicesLeft left, IFileSystem fileSystem, int from)
        {
            foreach (var question in Enumerable.Range(from, count).Select(number => $"q{number}"))
            {
                Assert.Empty(left.Of(fileSystem, temp.Path, question, idea: null));
                numbers.Add(FlowAdvicesLeft.NumberOf(left.Make(fileSystem, temp.Path, new FlowAdviceAsked(1, question), _ => { }, Token)));
            }
        }

        Ask(new FlowAdvicesLeft(), files, 1);
        var engine = new FlowAdvicesLeft();
        Ask(engine, reads, count + 1);

        Assert.Equal(count, reads.Reads);
        Assert.Equal(Enumerable.Range(1, 2 * count).Select(number => (int?)number), numbers);

        // One an earlier session left is there to take up; one of this engine's own once its asking ended.
        Assert.Equal([temp.Combine("1")], engine.Of(reads, temp.Path, "q1", idea: null));
        Assert.Empty(engine.Of(reads, temp.Path, $"q{2 * count}", idea: null));
        engine.Ended(temp.Combine($"{2 * count}"));
        Assert.Equal([temp.Combine($"{2 * count}")], engine.Of(reads, temp.Path, $"q{2 * count}", idea: null));
        Assert.Equal(count, reads.Reads);
    }

    /// <summary>Two questions advised by one engine read an advice left before them once, through the advisor's runner itself.</summary>
    [Fact]
    public async Task TwoQuestionsOfOneEngine_ReadTheAdviceLeftBeforeThemOnce()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        _ = await Runner(kit, agents).AdviseAsync(Call(kit), Token);
        var reads = new CountedReads(kit.Harness.FileSystem, AdvisorRunner.AskedFileName);
        var left = new FlowAdvicesLeft();

        _ = await Runner(kit, agents, fileSystem: reads).AdviseAsync(Call(kit) with { QuestionId = "q2", Left = left }, Token);
        _ = await Runner(kit, agents, fileSystem: reads).AdviseAsync(Call(kit) with { QuestionId = "q3", Left = left }, Token);

        Assert.Equal((1, 3), (reads.Reads, agents.Asked.Count));
    }

    /// <summary>
    /// An advisor asked to weigh a person's idea is told their words, the recommendation the question stands with and the ideas
    /// before it, and answers that it holds with the answer that carries it out, that it does not with where that is shown, or
    /// that it is not clear, its reason said for the person who reads it: the engine's own shapes, in the subset, and nothing of a new recommendation.
    /// </summary>
    [Fact]
    public async Task AnIdea_IsWeighed_ByWhatHoldsOrNotOrIsNotClear()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"outcome":"doesNotHold","why":"there is no cache","shown":["src/a.cs:12"]}""");

        var weighed = await Runner(kit, agents).AdviseAsync(Weighing(kit, 2), Token);

        Assert.Equal((null, "there is no cache", FlowIdea.DoesNotHold), (weighed.Answer, weighed.Why, weighed.Idea!.State));
        Assert.Equal(["src/a.cs:12"], weighed.Idea.Shown);

        var asked = agents.Asked.Single();
        Assert.Contains("\n\nTheir idea:\n\nclear the cache\n\nAs the question stands: recommended: 'more', nearly done\n", asked.Prompt, StringComparison.Ordinal);
        Assert.Contains("\n- your idea \"wait\" is not clear: for what?\n", asked.Prompt, StringComparison.Ordinal);
        Assert.Contains($"\n\n`why`: {FlowAdviceWords.ToThePerson}\n\n", asked.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("- idea:", asked.Prompt, StringComparison.Ordinal);

        var schema = JsonNode.Parse(asked.Output!.Schema)!;
        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"outcome":"holds","answer":"retry","why":"w"}""")));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"outcome":"unclear","why":"w"}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"outcome":"holds","why":"w"}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"outcome":"doesNotHold","why":"w","shown":[]}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"outcome":"holds","answer":"idea","why":"w"}""")));
    }

    /// <summary>
    /// A recommendation whose answer makes work gives its days, and may give one quick win beside it, which is kept only where
    /// it says its days and what it leaves; one that does not is none, and the recommendation stands.
    /// </summary>
    [Fact]
    public async Task ARecommendation_GivesItsDays_AndAQuickWinThatHoldsTogether()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        FlowQuestionOption[] answers = [new("fix", "mends it", TextOptional: true), new("skip", "leaves it"), new("idea", "yours", Text: true)];
        var call = Call(kit, answers: answers) with { Kind = "recoveryBound", Workarounds = ["fix"] };
        var quick = """{"answer":"fix","does":"raise the limit","days":0.5,"leaves":"why it is slow"}""";
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: $$"""{"answer":"fix","why":"it mends the cause","text":null,"days":2,"workaround":{{quick}}}""");

        var advice = await Runner(kit, agents).AdviseAsync(call, Token);

        Assert.Equal((2m, new FlowWorkaround("fix", "raise the limit", 0.5m, "why it is slow")), (advice.Days, advice.Workaround));

        var schema = JsonNode.Parse(agents.Asked.Single().Output!.Schema)!;
        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse($$"""{"answer":"fix","why":"w","text":null,"days":2,"workaround":{{quick}}}""")));
        Assert.NotEmpty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"answer":"idea","why":"w","text":"t","workaround":null}""")));
        Assert.Contains("- `workaround`: one quick win beside it, only where a sensible one exists", agents.Asked.Single().Prompt, StringComparison.Ordinal);

        // An estimate that must be given is sent back where it says none; an answer that makes no work gives none.
        var holds = agents.Asked.Single().Output!.Holds!;
        Assert.Equal(
            ["days: its estimate is 0 days, and work takes more than none; 'fix' makes work, so say how many of a person's working days it takes"],
            holds(JsonNode.Parse("""{"answer":"fix","why":"w","text":null,"days":0,"workaround":null}""")!));
        Assert.Empty(holds(JsonNode.Parse("""{"answer":"fix","why":"w","text":null,"days":0.5,"workaround":null}""")!));
        Assert.Empty(holds(JsonNode.Parse("""{"answer":"skip","why":"w","workaround":null}""")!));

        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"answer":"fix","why":"it mends the cause","text":null,"days":2,"workaround":{"answer":"fix","does":"raise the limit","days":0,"leaves":""}}""");
        var without = await Runner(kit, agents).AdviseAsync(call with { Charged = [advice.Directory!] }, Token);
        Assert.Equal(("fix", 2m, (FlowWorkaround?)null), (without.Answer, without.Days, without.Workaround));
    }

    /// <summary>The kit's question asked to weigh the person's idea at <paramref name="place"/>, one that was not clear before it.</summary>
    private static FlowAdvisorCall Weighing(OrchestrationKit kit, int place)
        => Call(kit, answers: [.. LimitAnswers, new FlowQuestionOption("idea", "yours", Text: true)]) with
        {
            Idea = new FlowIdeaAsked(
                place,
                "clear the cache",
                [new FlowIdea("wait", DateTimeOffset.UnixEpoch, FlowIdea.Unclear, Why: "for what?")],
                new FlowRecommendation("given", "more", Why: "nearly done")),
        };
}
