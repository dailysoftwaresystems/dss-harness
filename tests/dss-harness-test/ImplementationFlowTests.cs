using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Worktrees;
using Microsoft.Extensions.DependencyInjection;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// The implementation workflow this build ships, run as a run runs it: through its inputs, its triage and the questions
/// it may ask, the stops it shows as questions, the approval of its plan by a person, by the run's input or by the
/// request's own words, the advisor, the reuse lists its plan check holds, the tiers and efforts its steps say with the
/// fallback its tier gives them, and the answers its own configuration gives its questions - over scripted agents
/// through the engine's own runners, under the definition check a run begins with.
/// </summary>
public sealed partial class ImplementationFlowTests
{
    /// <summary>
    /// Every bound a test of a session waits for. A session of the shipped flow is a whole run's worth of git work -
    /// agents' worktrees made and folded, every step's records written - and under the whole suite's load, sharded two
    /// processes to the machine's cores, a session has been measured taking ten minutes where it takes seconds alone:
    /// the bound ends a session that is truly hung, never one the machine is merely slow at, for a session cut off by
    /// it would keep running and hold its files.
    /// </summary>
    private static readonly TestBound Bound = TestBound.Of(TimeSpan.FromMinutes(20));

    /// <summary>How often a wait of this class looks again at what it waits for, within <see cref="Bound"/>.</summary>
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    /// <summary>How long one answer is given to be taken before it is given again, within <see cref="Bound"/>.</summary>
    private static readonly TimeSpan AnswerSlice = TimeSpan.FromSeconds(10);

    /// <summary>The engine's own looks, made quick.</summary>
    private static readonly FlowTimings Quick = new(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a repository holds beside the workflow, as the flow's steps ask it: a remote the run pushes to and pulls a
    /// request against, legs its tests run on, CI configured on the base branch, a citation root the anchor checks
    /// read, a registry of mutation arms the sweep sweeps.
    /// </summary>
    private sealed record Ground(bool Remote = false, bool Legs = false, bool Ci = false, bool Anchors = false, bool Mutations = false);

    /// <summary>The kit: a repository holding the shipped workflow as init writes it, and the service over scripted agents.</summary>
    private sealed record Kit(HarnessFactory Harness, TempDirectory Tree, Scripted Agents, MachineSteps Steps, HeldFlowService Service)
    {
        /// <summary>The run's records, r1 as a run starts unnamed.</summary>
        public OrchestratorLayout RunOf(string run = "r1")
            => new(run, Path.Combine(Tree.Path, ".orchestrators", run));
    }

    /// <summary>
    /// A repository whose init wrote the shipped implementation workflow and declared it, whose configuration holds the
    /// providers and tiers init seeds and whatever of <paramref name="ground"/> it asks, and whose slot holds the keys
    /// of both providers - over the engine's own step runners with every machine step the flow's mechanics do not
    /// reach answered by <see cref="MachineSteps"/> - the class-closure check among them, save where
    /// <paramref name="closures"/> asks the engine's own - and on <paramref name="clock"/>, where a test gives one: a
    /// clock that holds the bound the test passes (<see cref="TimerClock"/>), so the test moves the run past it, never
    /// waits it out. Where it gives <paramref name="legs"/>, the engine's own runners fold, delete, refresh and rebase
    /// agents and keep shard forms, each form tried on those legs; and where it gives <paramref name="builds"/> as well,
    /// every test step is the engine's own too, run on those legs and its red legs proved, a leg whose one red test is its
    /// build built alone on <paramref name="builds"/>.
    /// </summary>
    private static async Task<Kit> PrepareAsync(TempDirectory temp, Action<Scripted>? script = null, string? keys = null, Ground? ground = null, Action<MachineSteps>? machine = null, Action<HarnessConfig>? adjust = null, IFileSystem? files = null, Func<HarnessFactory, IAgentRunner>? walking = null, bool commits = false, DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null, bool closures = false, TimeProvider? clock = null, ITestLegs? legs = null, IBuildLegs? builds = null, Func<IProcessRunner, IProcessRunner>? processes = null)
    {
        var harness = new HarnessFactory(processes: processes);
        var template = AgentProviderTemplates.Read();
        var platform = new DssHarness.Core.Platform.HostPlatform();
        var groundHeld = ground ?? new Ground();

        var config = new HarnessConfig
        {
            Workflows = [WorkflowTemplates.ShippedWorkflowName],
            Worktrees = new WorktreeSettings { Root = ".worktrees", PathLimit = groundHeld.Legs ? 480 : 260 },
            Defaults = new HarnessDefaults { AgentTier = template.AgentTier },
            Providers = [.. template.Providers],
            TierConfig = new Dictionary<string, List<string>>(template.TierConfig, StringComparer.OrdinalIgnoreCase),
            Legs = groundHeld.Legs
                ? new Dictionary<string, LegConfig>(StringComparer.Ordinal)
                {
                    ["local"] = new() { Os = platform.PlatformKey, Processor = platform.Processor, Toolchain = "dotnet", Config = "debug" },
                }
                : [],
            BuildConfigs = groundHeld.Legs ? new Dictionary<string, BuildConfiguration>(StringComparer.Ordinal) { ["debug"] = new() { DotnetConfiguration = "Debug" } } : [],
            Toolchains = groundHeld.Legs ? new Dictionary<string, ToolchainConfig>(StringComparer.Ordinal) { ["dotnet"] = new() } : [],
            Ci = groundHeld.Ci ? new CiSettings { LegJobPattern = "build-(?<leg>.+)", BuildStep = "Build", TestStep = "Test" } : new(),
            Anchors = groundHeld.Anchors ? new AnchorSettings { CitationRoots = ["src"] } : new(),
            Mutations = groundHeld.Mutations ? new MutationSettings { Registry = "arms.md" } : new(),
        };

        adjust?.Invoke(config);

        await harness.InitializeHarnessAsync(temp.Path, Token, config);

        OrchestrationKit.Write(temp.Path, Path.Combine(".harness-config", "workflows", ".env", "a.env"), keys ?? "ANTHROPIC_API_KEY=sk-test-one\nZAI_API_KEY=sk-test-two\n");
        harness.FilePermissions.ProtectSecret(Path.Combine(temp.Path, ".harness-config", "workflows", ".env", "a.env"));
        OrchestrationKit.Write(temp.Path, Path.Combine("src", "tool.cs"), "namespace Tool;\n");

        if (groundHeld.Mutations)
        {
            OrchestrationKit.Write(temp.Path, "arms.md", "# arms\n");
        }

        await harness.CommitAllAsync(temp.Path, "the workflow as init wrote it", Token);

        if (groundHeld.Remote)
        {
            using var bare = new TempDirectory();
            await harness.RunGitAsync(bare.Path, ["init", "--quiet", "--bare", "."], Token);

            // The remote names a repository on a forge, as the shipped flow's pull request and CI ask (orient.onForge), and
            // takes its pushes in a repository on this machine: nothing the run does reaches a forge.
            await harness.RunGitAsync(temp.Path, ["remote", "add", "origin", "https://github.com/acme/widgets.git"], Token);
            await harness.RunGitAsync(temp.Path, ["remote", "set-url", "--push", "origin", bare.Path], Token);
            await harness.RunGitAsync(temp.Path, ["push", "--quiet", "origin", "HEAD:trunk"], Token);
            await harness.RunGitAsync(temp.Path, ["remote", "set-head", "origin", "trunk"], Token);
        }

        var agents = new Scripted();
        var steps = new MachineSteps { Store = harness.OrchestrationStore, Worktrees = harness.WorktreeService };

        script?.Invoke(agents);
        machine?.Invoke(steps);

        return new Kit(harness, temp, agents, steps, Service(harness, agents, steps, files, walking?.Invoke(harness), commits, updates, closures, clock, legs, builds));
    }

    /// <summary>The service over the engine's own runners: every type the flow's head works through for real, the rest answered by the machine script - over <paramref name="files"/> where one is given, so a test stands between the engine and its records, and reasoning worked by <paramref name="walking"/> where one is given, so the engine's own fallback walk runs over a client a test scripts, and its commits worked by the engine's own commit runner where <paramref name="commits"/> says so, and its Claude Code made ready by <paramref name="updates"/> where one is given, on <paramref name="clock"/> where one is given and the system's where none is, and its folds, its agents' deletions, refreshes and rebases and its shard forms worked by the engine's own runners where <paramref name="legs"/> is given, on which each form is tried - and its test steps by the engine's own test runner on those legs, each red leg proved, where <paramref name="builds"/> is given as well, on which a leg whose one red test is its build is built.</summary>
    private static HeldFlowService Service(HarnessFactory harness, Scripted agents, MachineSteps machine, IFileSystem? files = null, IAgentRunner? walking = null, bool commits = false, DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null, bool closures = false, TimeProvider? clock = null, ITestLegs? legs = null, IBuildLegs? builds = null)
    {
        if (builds is not null && legs is null)
        {
            throw new ArgumentException("a kit whose test steps are the engine's own runs them on its legs: give legs with builds", nameof(builds));
        }

        var fileSystem = files ?? harness.FileSystem;
        var store = files is null ? harness.OrchestrationStore : new OrchestrationStore(fileSystem, harness.Output);
        var keys = new DssHarness.Core.Secrets.AgentKeyStore(fileSystem, harness.FilePermissions, harness.Platform);
        var create = new CreateAgentRunner(harness.ContextLoader, harness.Platform, store, harness.AgentService);
        var reason = new ReasonStepRunner(
            harness.ContextLoader,
            harness.Platform,
            store,
            create,
            walking ?? agents,
            fileSystem,
            keys,
            new GhProcess(harness.ProcessRunner),
            harness.Output,
            TimeProvider.System,
            new TestIsolation(),
            new FlowLegTools(fileSystem, harness.Output, harness.ChildSessions, new TestIsolation(), NoLegs.One, NoLegs.One, NoLegs.One, new ActionFileParser(fileSystem, harness.Output, harness.Platform), new ActionValuesReader(fileSystem, harness.Output), harness.GitClient, harness.FilePermissions),
            harness.GitClient,
            harness.Local(fileSystem),
            FlowSlicesTests.Look(harness, TimeProvider.System),
            FlowNoteSenderTests.SenderOf(harness),
            new DssHarness.Core.Git.SshHostNames(harness.ProcessRunner, harness.Platform),
            updates);

        var machineTypes = "build test run check-mutations anchor-balance anchor-citations ci-read ci-wait"
            .Split(' ')
            .ToList();

        if (!closures)
        {
            machineTypes.Add("class-closure");
        }

        if (!commits)
        {
            machineTypes.Add("commit");
        }

        machineTypes.Add("push");
        machineTypes.Add("pull-request");

        var own = new List<IFlowStepTypeRunner>();

        if (legs is null)
        {
            machineTypes.AddRange(["fold", "delete-agent", "refresh", "rebase", WorkflowStepTypes.ShardForm]);
        }
        else
        {
            var ledger = new FoldLedger(store, fileSystem, TimeProvider.System);

            // The whole fold family is the engine's own: a fold that writes the main tree for real beside a refresh that
            // hands an agent nothing would leave every agent on the tree it was made from.
            own.Add(new FoldStepRunner(harness.ContextLoader, harness.Platform, store, harness.AgentService, ledger, harness.GraphSyncs, harness.ItemChanges));
            own.Add(new DeleteAgentStepRunner(harness.ContextLoader, harness.Platform, store, harness.AgentService, ledger, harness.GraphSyncs, harness.ItemChanges, harness.RerunTree));
            own.Add(new RefreshStepRunner(harness.ContextLoader, harness.Platform, store, harness.AgentService, harness.GraphSyncs, harness.ItemChanges));
            own.Add(new RebaseStepRunner(harness.ContextLoader, harness.Platform, store, harness.AgentService, harness.GraphSyncs, harness.ItemChanges));
            own.Add(new ShardFormStepRunner(
                harness.ContextLoader,
                harness.Platform,
                store,
                fileSystem,
                harness.Output,
                harness.ChildSessions,
                legs,
                new TestIsolation(),
                harness.GraphSyncs,
                harness.ConfigStore));
        }

        if (builds is not null)
        {
            // The engine's own test steps: each asks what its work item's changes affect, runs its legs, and proves each red
            // leg - again in its tree, then in a copy without each item's changes - before it answers.
            machineTypes.Remove("test");
            own.Add(new TestStepRunner(
                harness.ContextLoader,
                harness.Platform,
                store,
                fileSystem,
                harness.Output,
                harness.ChildSessions,
                legs!,
                new TestIsolation(),
                harness.GraphSyncs,
                harness.ItemAffected,
                builds,
                harness.RedProof));
        }

        if (closures)
        {
            own.Add(new ClassClosureStepRunner(
                harness.ContextLoader,
                harness.Platform,
                store,
                fileSystem,
                harness.AgentService,
                harness.CodebaseGraph,
                harness.GitClient,
                new DssHarness.Core.Mutations.ArmListingReader(SyncKit.Service(harness), fileSystem, harness.Platform), new TestIsolation()));
        }

        if (commits)
        {
            own.Add(new CommitStepRunner(
                harness.ContextLoader,
                harness.Platform,
                store,
                new FoldLedger(store, fileSystem, TimeProvider.System),
                harness.GitClient,
                new DssHarness.Core.Git.GitPublisher(harness.GitClient, new GhProcess(harness.ProcessRunner)),
                fileSystem,
                new TestIsolation(),
                new DssHarness.Core.Git.SshHostNames(harness.ProcessRunner, harness.Platform)));
        }

        IFlowStepRunner runner = new FlowStepRunners(
            [
                new OrientRunner(harness.ContextLoader, harness.Platform, harness.GitClient, fileSystem, store, harness.WorktreeService, harness.RunLock, new TreeHolders(harness.RunLock, harness.Slots, harness.Identity)),
                new GraphifyCodebaseRunner(harness.ContextLoader, harness.Platform, harness.CodebaseGraph, store, harness.Output),
                new FailingAsQueued(machine, new PlanCheckRunner(harness.ContextLoader, harness.Platform, new PlanValidator(fileSystem, harness.PathBudget, harness.Platform, harness.GitClient, harness.Output))),
                new RouteFindingsStepRunner(harness.ContextLoader, harness.Platform, store),
                new ReviewDeltaStepRunner(harness.ContextLoader, harness.Platform, store, harness.GitClient, harness.CodebaseGraph),
                create,
                reason,
                .. own,
                .. machineTypes.Select(type => machine.Serving(type)),
            ],
            harness.GraphSyncs);

        machine.Store = store;

        return SaidKeys.Held(new FlowService(
            harness.ContextLoader,
            harness.Platform,
            fileSystem,
            store,
            harness.Identity,
            new FlowSessions(store, fileSystem, harness.Identity, harness.GitClient, harness.Platform),
            new WorkflowValidationService(harness.ContextLoader, fileSystem, harness.Platform, keys, DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
            SaidKeys.Held(runner),
            harness.OrchestrationLog,
            harness.ChildSessions,
            harness.PathBudget,
            harness.Output,
            harness.GitClient,
            harness.WorktreeService,
            harness.AgentService,
            agents,
            keys,
            new TestIsolation(),
            clock,
            timings: Quick)
        {
            Looks = TestAdvice.Looks,
        });
    }

    /// <summary>The run's own driving: a start over the shipped workflow with its inputs, within the bound.</summary>
    private static Task<CommandOutcome> StartAsync(Kit kit, params string[] inputs)
        => kit.Service.RunAsync(kit.Tree.Path, WorkflowTemplates.ShippedWorkflowName, run: null, inputs, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>A safe pause of the run's engine, within the bound.</summary>
    private static Task<CommandOutcome> PauseAsync(Kit kit, bool all = false)
        => kit.Service.PauseAsync(kit.Tree.Path, "r1", all, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>A stop of the run's engine, within the bound.</summary>
    private static Task<CommandOutcome> StopAsync(Kit kit)
        => kit.Service.StopAsync(kit.Tree.Path, "r1", now: false, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>A resume of the run, within the bound.</summary>
    private static Task<CommandOutcome> ResumeAsync(Kit kit)
        => kit.Service.ResumeAsync(kit.Tree.Path, "r1", json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>An answer to the run's open question, within the bound.</summary>
    private static Task<CommandOutcome> AnswerAsync(Kit kit, string answer, string? text = null)
        => kit.Service.AnswerAsync(kit.Tree.Path, "r1", answer, question: null, text: text, textFile: null, again: false, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>What a run goes on to once a person answered the one question it holds, of an older issue whose mend is not small, with its fix.</summary>
    private static async Task<CommandOutcome> FixAnsweredAsync(Kit kit, CommandOutcome paused)
    {
        Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {string.Join(" | ", paused.Details ?? [])} | {Shown(kit)}");
        var asked = Questions(kit).Open.Single();
        Assert.True(FlowQuestions.OlderIssue == asked.Kind, $"{asked.Kind}: {paused.Message} | {string.Join(" | ", paused.Details ?? [])}");

        return await AnswerAsync(kit, "fix");
    }

    /// <summary>The kind a triage's answer says its issue is one place of, the place itself the only one its search found.</summary>
    private static JsonObject OnePlace(string where) => new()
    {
        ["says"] = "Something is decided wrong at one place.",
        ["sites"] = new JsonArray(new JsonObject { ["path"] = where, ["symbol"] = "", ["decides"] = "the issue, as it was met" }),
        ["searches"] = new JsonArray(1),
        ["others"] = new JsonArray(),
    };

    /// <summary>The answer of the agent that goes on from its triage to make the small mends it judged: each it is given, mended. Null for every other request.</summary>
    private static AgentRunResult? MendsTheSmall(AgentStepRequest step)
    {
        if (!step.Prompt.Contains("You found the cause of each problem below, and judged its mend small.", StringComparison.Ordinal))
        {
            return null;
        }

        var mended = Implement();
        mended["mends"] = new JsonArray([.. System.Text.RegularExpressions.Regex.Matches(step.Prompt, "Its id: `([^`]+)`").Select(id => (JsonNode)new JsonObject { ["id"] = id.Groups[1].Value, ["outcome"] = "mended" })]);

        return Completed(mended);
    }

    /// <summary>The end of a run whose first round's gate is red and whose audit names nothing that would mend it: the run asks, and the red is accepted.</summary>
    private static async Task<CommandOutcome> AcceptedRedAsync(Kit kit, CommandOutcome paused)
    {
        Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
        Assert.Equal("rounds#1.unsettled", Questions(kit).Open.Single().RaisedBy?.Step);

        return await AnswerAsync(kit, "accept");
    }

    /// <summary>An answer to one question the run holds open, by its id, within the bound.</summary>
    private static Task<CommandOutcome> AnswerOneAsync(Kit kit, string question, string answer, string? text = null)
        => kit.Service.AnswerAsync(kit.Tree.Path, "r1", answer, question: question, text: text, textFile: null, again: false, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>An amendment to the run's request, within the bound: handed to the engine where one runs it.</summary>
    private static Task<CommandOutcome> AmendAsync(Kit kit, string text)
        => kit.Service.AmendAsync(kit.Tree.Path, "r1", text, textFile: null, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>A changed answer to the last set a person answered, within the bound.</summary>
    private static Task<CommandOutcome> ChangeAsync(Kit kit, string answer, string? text = null)
        => kit.Service.AnswerAsync(kit.Tree.Path, "r1", answer, question: null, text: text, textFile: null, again: true, json: false, cancellationToken: Token).WaitAsync(Bound, Token);

    /// <summary>
    /// An answer to one question the run holds open, by its id, kept up until the run takes it: an answer handed to
    /// an engine whose session is ending lands in the inbox for that session's next - the design's own rule - and
    /// where none comes the answer is given again, the question standing open until one is taken.
    /// </summary>
    private static async Task AnswerTakenAsync(Kit kit, string question, string answer, string? text = null)
    {
        // Each answer is given its slice of the class's bound to be taken, and the bound is spent in slices.
        for (var tries = 0; tries < Bound.Span / AnswerSlice; tries++)
        {
            _ = await AnswerOneAsync(kit, question, answer, text);

            var taken = false;

            for (var waited = 0; waited < AnswerSlice / Poll && !(taken = (kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())?.Open ?? []).All(one => one.Id != question)); waited++)
            {
                await Task.Delay(Poll, Token);
            }

            if (taken)
            {
                return;
            }
        }

        Assert.Fail($"the answer of '{question}' was never taken within {Bound.Span}: {Shown(kit)}");
    }

    /// <summary>The run's questions, as the store holds them now.</summary>
    private static FlowQuestionsFile Questions(Kit kit)
        => kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf()) ?? throw new InvalidOperationException("the run holds no questions file");

    /// <summary>The last set a person answered, as the run's questions file reads it - the one a changed answer names, by the rule the command reads it by.</summary>
    private static string? NewestPersonAnswer(Kit kit)
        => FlowAnswerRules.LastSetAnswered(Questions(kit).Questions)?.Id;

    /// <summary>The run's events, whole, read as a diagnostic that shares the file with the engine writing it.</summary>
    private static string Events(Kit kit)
    {
        using var shared = new FileStream(Path.Combine(kit.RunOf().Directory, "events.jsonl"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var read = new StreamReader(shared);

        return read.ReadToEnd() ?? string.Empty;
    }

    /// <summary>Waits within the bound until the run holds an open question the predicate names, and returns it.</summary>
    private static async Task<FlowQuestionEntry> WhenOpenAsync(Kit kit, Func<FlowQuestionEntry, bool> which, Func<string>? said = null)
    {
        await WhenAsync(
            () => (kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())?.Open ?? []).Any(which),
            said ?? (() => Shown(kit)));

        return Questions(kit).Open.Single(which);
    }

    /// <summary>
    /// How a session a row drives in the background ended, where it ended before the row awaits it: a wait that is never met
    /// once the session that would meet it has ended says how it ended - what it threw, or its exit and message - never only
    /// that the run stood still. Nothing while it runs.
    /// </summary>
    /// <param name="drive">The session, driven.</param>
    private static string Ended(Task<CommandOutcome> drive)
        => !drive.IsCompleted ? string.Empty
            : drive.IsFaulted ? $" || the session the row drives ended throwing: {drive.Exception!.InnerException}"
            : drive.IsCanceled ? " || the session the row drives was cancelled"
            : $" || the session the row drives ended: {drive.Result.ExitCode}: {drive.Result.Message}";

    /// <summary>The run's open questions and its last steps, as a diagnostic an assertion carries when it fails.</summary>
    private static string Shown(Kit kit)
    {
        var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf());
        var open = string.Join(
            " | ",
            (questions?.Open ?? []).Select(question => $"{question.Id} kind {question.Kind} by {question.RaisedBy?.Step}: {question.ProblemShown?.Happened}"));
        var steps = string.Join(
            " | ",
            (kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps ?? [])
                .OrderByDescending(step => step.StartedAt ?? DateTimeOffset.MinValue)
                .Take(14)
                .Select(step => $"{step.Instance} {step.State}{(step.WaitsOn.Count > 0 ? $" waits[{string.Join(",", step.WaitsOn)}]" : string.Empty)} {(step.Exit is { } exit ? exit.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)} {step.Error ?? string.Empty}"));
        var eventsPath = Path.Combine(kit.RunOf().Directory, "events.jsonl");
        var events = "no events";

        if (System.IO.File.Exists(eventsPath))
        {
            try
            {
                using var shared = new FileStream(eventsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var read = new StreamReader(shared);
                events = string.Join(" | ", (read.ReadToEnd() ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(6));
            }
            catch (IOException)
            {
                events = "the events file was being written";
            }
        }

        return $"open: {open} || steps: {steps} || events: {events}";
    }

    /// <summary>
    /// Every file of the run as it stands, but the calls' own records under its <c>asks/</c> and the lock files the
    /// engine holds open while it works: what a call that reads only must leave as it found it. The files are read
    /// sharing them with the engine, which holds its events open while it works.
    /// </summary>
    private static Dictionary<string, byte[]> FilesOf(Kit kit)
        => Directory.EnumerateFiles(kit.RunOf().Directory, "*", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}asks{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.EndsWith(".lock", StringComparison.Ordinal))
            .ToDictionary(file => file, SharedRead, StringComparer.Ordinal);

    /// <summary>A file's bytes, read sharing it with whoever holds it open.</summary>
    private static byte[] SharedRead(string file)
    {
        using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var read = new MemoryStream();
        held.CopyTo(read);

        return read.ToArray();
    }

    /// <summary>A call of one of the two ask commands, checked to change no file of the run but its own record under <c>asks/</c>.</summary>
    private static async Task<CommandOutcome> AskingOnlyAsync(Kit kit, Func<Task<CommandOutcome>> call)
    {
        var before = FilesOf(kit);
        var outcome = await call();

        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), FilesOf(kit).Keys.Order(StringComparer.Ordinal));
        Assert.All(before, file => Assert.True(file.Value.SequenceEqual(SharedRead(file.Key)), $"{file.Key} changed"));

        return outcome;
    }

    /// <summary>Rewrites the workflow the kit's repository holds, and commits it as the run reads it.</summary>
    private static async Task EditWorkflowAsync(Kit kit, Func<string[], string[]> edit)
        => await EditWorkflowAsync(kit, "implementation.yml", edit);

    private static async Task EditWorkflowAsync(Kit kit, string file, Func<string[], string[]> edit)
    {
        var workflow = Path.Combine(kit.Tree.Path, ".harness-config", "workflows", "implementation", file);
        File.WriteAllLines(workflow, edit([.. File.ReadAllLines(workflow)]));
        await kit.Harness.CommitAllAsync(kit.Tree.Path, "the workflow as this run reads it", Token);
    }

    /// <summary>The edit applied to the shipped flow's every file - its own and the item pipeline its uses place.</summary>
    private static async Task EditShippedAsync(Kit kit, Func<string[], string[]> edit)
    {
        await EditWorkflowAsync(kit, "implementation.yml", edit);
        await EditWorkflowAsync(kit, Path.Combine("item-pipeline", "item-pipeline.yml"), edit);
    }

    /// <summary>
    /// The workflow's lines with every configured answer a loop's bound takes out: a loop at its bound is asked of a
    /// person, the whole <c>answers</c> block gone with the entry - an empty one is no mapping at all.
    /// </summary>
    private static string[] WithoutConfiguredLoopBounds(string[] lines)
    {
        var kept = new List<string>();

        for (var at = 0; at < lines.Length; at++)
        {
            var bound = lines[at].Trim().Equals("loopBound: accept", StringComparison.Ordinal);
            var answers = !bound && lines[at].Trim().Equals("answers:", StringComparison.Ordinal)
                && at + 1 < lines.Length && lines[at + 1].Trim().Equals("loopBound: accept", StringComparison.Ordinal);

            if (!bound && !answers)
            {
                kept.Add(lines[at]);
            }
        }

        return [.. kept];
    }

    /// <summary>
    /// The workflow's lines with the minutes the last answer can be changed for widened from the shipped one to ten: a
    /// test changes an answer within its window once the steps that answer set going have started, which a loaded machine
    /// can take past a minute, and a window spent there would refuse the very change the test is of. A change past the
    /// window is made by ageing the answers' records, never by waiting.
    /// </summary>
    private static string[] WithTenMinutesToChangeAnAnswer(string[] lines)
        => WithLineInstead(lines, "changedAnswerMinutes: 1", "changedAnswerMinutes: 10");

    /// <summary>
    /// The workflow's lines with its one line that reads <paramref name="shipped"/>, its indent aside, reading
    /// <paramref name="instead"/> in its place: a line the shipped workflow does not hold, or holds twice, fails the test -
    /// an edit of a line that moved would change nothing, or the wrong one.
    /// </summary>
    private static string[] WithLineInstead(string[] lines, string shipped, string instead)
    {
        var at = Array.FindIndex(lines, line => line.Trim() == shipped);

        Assert.True(at >= 0 && Array.FindLastIndex(lines, line => line.Trim() == shipped) == at, $"the shipped workflow holds no one line '{shipped}' to change");

        return [.. lines[..at], lines[at].Replace(shipped, instead, StringComparison.Ordinal), .. lines[(at + 1)..]];
    }

    /// <summary>
    /// The workflow's lines without its one entry that begins with the line <paramref name="head"/>, its indent aside: a step, or a
    /// key with what it holds. The entry ends by its shape - before the first line indented no deeper than its head - never at a
    /// neighbour named here, for the order the shipped workflow declares its entries in is its own to change.
    /// </summary>
    private static string[] WithoutEntry(string[] lines, string head)
    {
        var from = Array.FindIndex(lines, line => line.Trim() == head);

        Assert.True(from >= 0 && Array.FindLastIndex(lines, line => line.Trim() == head) == from, $"the shipped workflow holds no one entry '{head}' to take out");

        var to = Array.FindIndex(lines, from + 1, line => line.Trim().Length > 0 && Indent(line) <= Indent(lines[from]));

        return [.. lines[..from], .. to < 0 ? [] : lines[to..]];

        static int Indent(string line) => line.Length - line.TrimStart().Length;
    }

    /// <summary>
    /// Takes the model of the reporter's tier that signs in with the machine's login out of it, tier and model both:
    /// the tier holds the keyed model alone, so a slot that holds no key holds none for the reporter.
    /// </summary>
    private static void WithoutTheLoginModelOfTheReportersTier(HarnessConfig config)
    {
        config.TierConfig[ReportersTier].Remove("claude-haiku-5-5");
        config.Providers.Single(entry => entry.Name == "anthropic").Models
            .Single(model => model.Code == "claude-haiku-5-5")
            .Tiers.Remove(ReportersTier);
    }

    /// <summary>The tier the shipped workflow's reporter works on, as its reporter block names it.</summary>
    private const string ReportersTier = "fast";

    /// <summary>The tier the item pipeline's implement step works on, as the step names it.</summary>
    private const string ImplementersTier = "balanced";

    /// <summary>
    /// Takes the fallback models' prices out of the configuration - every Z.AI model's, the later model of each tier:
    /// models whose cost cannot be counted.
    /// </summary>
    private static void WithoutGlmPrices(HarnessConfig config)
    {
        var provider = config.Providers.Single(entry => entry.Name == "zai");
        var priced = provider.Models.ToList();

        provider.Models.Clear();
        provider.Models.AddRange(priced.Select(glm => new AgentModelConfig
        {
            Code = glm.Code,
            Name = glm.Name,
            Tiers = glm.Tiers,
            Efforts = glm.Efforts,
            ContextTokens = glm.ContextTokens,
            MaxOutputTokens = glm.MaxOutputTokens,
            LargePrompt = glm.LargePrompt,
        }));
    }

    /// <summary>
    /// The model of <paramref name="provider"/>'s that the template init writes names for <paramref name="tier"/>, read
    /// from the template, so a test of a tier's models holds whichever models init writes.
    /// </summary>
    private static string TemplateModelOf(string tier, string provider)
    {
        var template = AgentProviderTemplates.Read();
        var listed = template.Providers.Single(entry => entry.Name == provider);

        return template.TierConfig[tier].Single(code => listed.Models.Exists(model => model.Code == code));
    }

    /// <summary>
    /// The Z.AI model the template names for <paramref name="tier"/> (<see cref="TemplateModelOf"/>): the later model of
    /// the tier, which a step falls back to where its Anthropic model cannot serve it.
    /// </summary>
    private static string ZaiModelOf(string tier) => TemplateModelOf(tier, "zai");

    /// <summary>The Z.AI model the template names for <paramref name="step"/>'s own tier (<see cref="ZaiModelOf(string)"/>).</summary>
    private static string ZaiModelOfItsTier(AgentStepRequest step)
        => ZaiModelOf(step.Tier ?? throw new InvalidOperationException($"the step '{step.StepSpelt()}' names no tier of its own"));

    /// <summary>
    /// What a turn uses to cost <paramref name="usd"/> at the output price the template gives <paramref name="model"/>:
    /// output tokens alone, so the cost is that price times their count, whatever the model's other prices.
    /// </summary>
    private static AgentUsage Costing(double usd, string model)
    {
        var price = AgentProviderTemplates.Read().Providers.SelectMany(provider => provider.Models).Single(entry => entry.Code == model).PriceOutput!.Value;

        return new AgentUsage(InputTokens: 0, OutputTokens: (long)Math.Round(usd / price * 1_000_000), CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
    }

    /// <summary>Waits, a little at a time, for <paramref name="done"/>, and fails the test when it does not come within <see cref="Bound"/>.</summary>
    private static Task WhenAsync(Func<bool> done, Func<string>? said = null, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(done))] string what = "")
        => TestWaits.UntilAsync(done, Token, seen: said, bound: Bound, what: what);

    /// <summary>The scripted agents: every request kept, answering by the definition each step works as.</summary>
    private sealed class Scripted : IAgentRunner
    {
        /// <summary>Every request the engine built, in order, kept under a lock: the run's steps, its advisor and its reporter ask from more than one thread.</summary>
        private readonly Lock _asked = new();

        /// <summary>Every request the engine built, in order.</summary>
        private readonly List<AgentStepRequest> _askedFor = [];

        /// <summary>Every request the engine built, in order.</summary>
        public IReadOnlyList<AgentStepRequest> Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _askedFor];
                }
            }
        }

        /// <summary>The answers a test queues for a definition, taken before the standard answer.</summary>
        private readonly Dictionary<string, Queue<AgentRunResult>> _queued = new(StringComparer.Ordinal);

        /// <summary>The agents a test holds mid-run, each standing in for work slow enough to span a question.</summary>
        private readonly List<(string Definition, Func<AgentStepRequest, bool> When, Held Hold)> _held = [];

        /// <summary>What every completed agent of the script reports it used, where a test sets it; null where none does.</summary>
        public AgentUsage? DefaultUsage { get; set; }

        /// <summary>
        /// What one agent of the script reports it used, where a test sets it: asked of each request before
        /// <see cref="DefaultUsage"/>, and where it answers null that stands instead - so a test spends one turn of a
        /// run and no other, whatever the run asks in what order.
        /// </summary>
        public Func<AgentStepRequest, AgentUsage?>? Usage { get; set; }

        /// <summary>
        /// What one agent of the script says as it works, where a test sets it: asked of each request with the sink the
        /// engine records the attempt's conversation through - a test writes the stored stream a compacted or handed
        /// conversation goes on from, iteration by iteration.
        /// </summary>
        public Func<AgentStepRequest, IAgentEventSink?, Task>? Events { get; set; }

        /// <summary>
        /// The model each of the script's agents serves on, where a test names it, asked of each request: the walk the
        /// script stands in for moves a step to the first entry whose key the slot holds, and the script cannot see the
        /// slot. Null where the first usable entry is the model that serves.
        /// </summary>
        public Func<AgentStepRequest, string>? ServingModel { get; set; }

        /// <summary>Queues <paramref name="answers"/> for the definition <paramref name="definition"/>, in order.</summary>
        public void Queue(string definition, params AgentRunResult[] answers)
        {
            lock (_asked)
            {
                _queued[definition] = new Queue<AgentRunResult>(answers);
            }
        }

        /// <summary>
        /// The next answer queued for <paramref name="step"/>'s definition, taken under the lock every request is kept
        /// under: agents of two items side by side ask at once, and a queue taken from two threads hands one answer twice
        /// and the other nothing. Null where none is queued.
        /// </summary>
        private AgentRunResult? Dequeued(AgentStepRequest step)
        {
            lock (_asked)
            {
                return _queued.TryGetValue(step.AgentDefinition ?? string.Empty, out var queued) && queued.Count > 0 ? queued.Dequeue() : null;
            }
        }

        /// <summary>
        /// What one agent answers, where a test sets it: asked of each request before the queue and the standard answer,
        /// its null falling through to them - so a test answers the builders of two items that run side by side each by
        /// what its own prompt holds, whatever order they are asked in.
        /// </summary>
        public Func<AgentStepRequest, AgentRunResult?>? Answer { get; set; }

        /// <summary>
        /// The answers one agent gives within its own conversation, where a test sets it: asked of each request before
        /// everything else, its null falling through. The first is its answer, and each after it its answer to what the
        /// step's gate handed back - the real gate every client reads its answers by (<see cref="StructuredOutputGate"/>),
        /// the step's own output, its rules and its corrections in it - until the gate ends the run; each message the gate
        /// sent back is kept (<see cref="SentBack"/>).
        /// </summary>
        public Func<AgentStepRequest, IReadOnlyList<AgentRunResult>?>? Converse { get; set; }

        private readonly List<(string? Definition, string Message)> _sentBack = [];

        /// <summary>Every message a gate sent back into a conversation <see cref="Converse"/> answered, with the definition asked, in order.</summary>
        public IReadOnlyList<(string? Definition, string Message)> SentBack
        {
            get
            {
                lock (_asked)
                {
                    return [.. _sentBack];
                }
            }
        }

        /// <summary>
        /// The run's end as the step's gate reads <paramref name="answers"/> one after another, in one conversation: each
        /// message it sends back kept, the next answer given to it, until it ends the run.
        /// </summary>
        private async Task<AgentRunResult> ConversedAsync(AgentStepRequest step, IReadOnlyList<AgentRunResult> answers, IAgentEventSink? events)
        {
            var gate = new StructuredOutputGate(step.Output!, step.Mask ?? new Masking());

            foreach (var answer in answers)
            {
                var text = answer.StructuredOutput!;
                var ended = await gate.CheckedAsync(Envelopes.Of(JsonNode.Parse(text)), text, events ?? new RecordedEvents(), message =>
                {
                    lock (_asked)
                    {
                        _sentBack.Add((step.AgentDefinition, message));
                    }

                    return Task.CompletedTask;
                });

                if (ended is not null)
                {
                    return ended;
                }
            }

            throw new InvalidOperationException($"the conversation of '{step.AgentDefinition}' ran out of answers before its gate ended it");
        }

        /// <summary>
        /// Holds every agent of <paramref name="definition"/> - or those <paramref name="when"/> names - until the hold is
        /// opened: an agent whose work a test spans a question with, answered by its standard answer once opened.
        /// </summary>
        public Held Hold(string definition, Func<AgentStepRequest, bool>? when = null)
        {
            ArgumentNullException.ThrowIfNull(definition);

            var held = new Held();

            lock (_asked)
            {
                _held.Add((definition, when ?? (static _ => true), held));
            }

            return held;
        }

        /// <summary>The requests the definition <paramref name="definition"/> was asked with, in order.</summary>
        public IReadOnlyList<AgentStepRequest> Of(string definition)
            => [.. Asked.Where(step => string.Equals(step.AgentDefinition, definition, StringComparison.Ordinal))];

        /// <inheritdoc/>
        public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            Held? held;

            lock (_asked)
            {
                _askedFor.Add(step);
                held = _held.FirstOrDefault(entry => string.Equals(entry.Definition, step.AgentDefinition, StringComparison.Ordinal) && entry.When(step)).Hold;
            }

            var result = Converse?.Invoke(step) is { Count: > 0 } conversation
                ? await ConversedAsync(step, conversation, events)
                : AsTheGateEnds(step, held is { } waiting
                    ? await HeldAnswerAsync(waiting, step, cancellationToken)
                    : Answer?.Invoke(step) ?? Dequeued(step) ?? Standard(step));

            // A launch of it began, as every client says of one that did: what its step made is kept by that, never by how it ended.
            if (events is not null && result.Status != AgentRunStatus.NotStarted && step.Model is { } asked)
            {
                await events.EmitAsync(new SessionStarted(step.Client ?? "scripted", asked, string.Empty, [], [], false));
            }

            if (Events is { } says)
            {
                await says(step, events);
            }

            var spent = Usage?.Invoke(step) ?? DefaultUsage;

            if (spent is { } usage && events is not null && result.Status == AgentRunStatus.Completed)
            {
                // What the run's budget is charged with, as each turn reports it: the model the step serves on - the one
                // the test names, the walk's own choice where the script bypasses it - then one turn per answer.
                var serving = (step.Order ?? []).FirstOrDefault(entry => entry.Usable);
                var model = ServingModel?.Invoke(step) ?? serving?.Model ?? step.Model ?? (step.Order is [{ } first, ..] ? first.Model : null) ?? "scripted";

                await events.EmitAsync(new SessionStarted(serving?.Client ?? step.Client ?? "scripted", model, string.Empty, [], [], false));
                await events.EmitAsync(new UsageReported(usage, usage));
            }

            return result;
        }

        /// <summary>
        /// <paramref name="answer"/> as every client's gate ends it (<see cref="StructuredOutputGate"/>): an output the step's
        /// own rules refuse (<see cref="AgentOutput.Holds"/>) - a reviewer's reopened finding naming no class of the item -
        /// is sent back in the agent's conversation, and a script, which answers as it was written however often it is
        /// asked, ends invalid after its repairs, as an agent that never mends its answer does: so a scripted answer
        /// reaches no step the gate would have kept it from, and its step fails as the reviewer's own, never the route's.
        /// </summary>
        private static AgentRunResult AsTheGateEnds(AgentStepRequest step, AgentRunResult answer)
            => answer is { Status: AgentRunStatus.Completed, StructuredOutput: { } said }
                && step.Output is { Holds: { } holds } output
                && holds(JsonNode.Parse(said)!) is { Count: > 0 } refused
                    ? AgentEndings.InvalidOutput(output.MaxRepairs, [.. refused.Select(problem => $"$.{AgentEnvelope.Output}.{problem}")], step.Mask ?? new Masking())
                    : answer;

        /// <summary>The held agent's answer: its standard one once the hold is opened, and nothing where what ended it was cancelled.</summary>
        private static async Task<AgentRunResult> HeldAnswerAsync(Held held, AgentStepRequest step, CancellationToken cancellationToken)
        {
            var ended = await Task.WhenAny(held.Answer, Task.Delay(Timeout.Infinite, cancellationToken));

            if (ended != held.Answer)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await held.Answer ?? Standard(step);
        }

        /// <inheritdoc/>
        public async IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _ = await RunAsync(step, null, cancellationToken);
            yield break;
        }

        /// <summary>The standard answer of each definition the shipped flow runs.</summary>
        private static AgentRunResult Standard(AgentStepRequest step)
            => step.AgentDefinition switch
            {
                "triage" => Completed(Triage()),
                "place-finder" => Completed(PastOwner()),
                "planner" => Completed(Plan(One())),
                "plan-auditor" => Completed(Audit()),
                "implementer" => Completed(Implement()),
                "review-scope" => Completed(Scope()),
                "reviewer-correctness" or "reviewer-errors" or "reviewer-tests" or "reviewer-types" or "reviewer-comments" or "reviewer-simplicity" => Completed(Review()),
                "auditor" => Completed(SelfAudit(clean: true)),
                "diagnostician" => Completed(Diagnosis(course: "retry")),
                "scribe" => Completed(Scribe()),
                "advisor" => Advice(step),
                "reporter" => new AgentRunResult(AgentRunStatus.Completed, FinalText: "The run's report, in the person's words."),
                _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"),
            };

        /// <summary>
        /// The advisor's answer: the first of the question's own choices that takes no text, as the schema it was given
        /// spells them - a question of both kinds offers its shapes as <c>anyOf</c> - with a text where every choice
        /// takes one. Asked to weigh a person's own idea, it holds: the agent that asked is handed the person's words.
        /// </summary>
        private static AgentRunResult Advice(AgentStepRequest step)
        {
            var schema = JsonNode.Parse(step.Output!.Schema)!;
            var shapes = (schema["anyOf"]?.AsArray() ?? new JsonArray(schema)).OfType<JsonObject>().ToList();

            if (shapes.Any(candidate => candidate["properties"]!["outcome"] is not null))
            {
                const string Before = "Their idea:\n\n";
                var from = step.Prompt.IndexOf(Before, StringComparison.Ordinal) + Before.Length;

                return Completed(new JsonObject
                {
                    ["outcome"] = "holds",
                    ["answer"] = FlowQuestions.Answer,
                    ["why"] = "it answers what the agent asked",
                    ["text"] = step.Prompt[from..step.Prompt.IndexOf("\n\nAs the question stands:", from, StringComparison.Ordinal)],
                });
            }

            var shape = shapes.FirstOrDefault(candidate => candidate["required"]!.AsArray().All(member => member!.GetValue<string>() != "text")) ?? shapes[0];
            var answer = shape["properties"]!["answer"]!["enum"]!.AsArray().First()!.GetValue<string>();
            var output = new JsonObject { ["answer"] = answer, ["why"] = "the repository's bar decides it" };

            if (shape["required"]!.AsArray().Any(member => member!.GetValue<string>() == "text"))
            {
                output["text"] = "what the person decides";
            }

            return Completed(output);
        }
    }

    /// <summary>A completed run whose structured output is <paramref name="output"/>.</summary>
    private static AgentRunResult Completed(JsonObject output)
        => new(AgentRunStatus.Completed, StructuredOutput: output.ToJsonString());

    /// <summary>
    /// A machine step a test holds mid-run, its answer waiting until the test opens it: work long enough to span a
    /// pause, ended by what ends the run's asking of it where that comes first.
    /// </summary>
    private sealed class MachineHold
    {
        private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Ends the hold, the step answered by its standing answer.</summary>
        public void Open() => _opened.TrySetResult();

        /// <summary>Completed once the hold is opened.</summary>
        public Task Opened => _opened.Task;
    }

    /// <summary>
    /// An agent a test holds mid-run, its answer waiting until the test opens it: work slow enough to span a question,
    /// ended by what ends the run's asking of it where that comes first.
    /// </summary>
    private sealed class Held
    {
        private readonly TaskCompletionSource<AgentRunResult?> _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Ends the hold, the agent answered by its standard answer - or by <paramref name="with"/>, where one is given.</summary>
        public void Open(AgentRunResult? with = null) => _opened.TrySetResult(with);

        /// <summary>The held agent's answer, once it is opened; null stands for its standard answer.</summary>
        public Task<AgentRunResult?> Answer => _opened.Task;
    }

    /// <summary>
    /// One client of the engine's own fallback walk, answering as a test scripts it per launch: every launch kept, with
    /// the model it served, the keys it was signed with and what the engine handed it, for a test to read the walk's
    /// moves. The walk itself is the engine's - a declined request, an account at its limit and a failed run move the
    /// step from entry to entry by the walk's own rules, over this client, never around it.
    /// </summary>
    private sealed class WalkingClient(string name, Func<AgentRun, AgentRunResult> answer) : IAgentClient
    {
        private readonly Lock _kept = new();

        /// <summary>Every launch this client was given, in order.</summary>
        private readonly List<AgentRun> _launches = [];

        /// <inheritdoc/>
        public string Name => name;

        /// <inheritdoc/>
        public AgentClientCapabilities Capabilities
            => name == "glm"
                ? DssHarness.Core.Agents.ZaiApi.ZaiApiClient.Descriptor
                : DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.Descriptor;

        /// <summary>Every launch this client was given, in order.</summary>
        public IReadOnlyList<AgentRun> Launches
        {
            get
            {
                lock (_kept)
                {
                    return [.. _launches];
                }
            }
        }

        /// <inheritdoc/>
        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(run);

            AgentRunResult answered;

            lock (_kept)
            {
                _launches.Add(run);
                answered = answer(run);
            }

            // The launch's conversation, as the client's own events say it: one turn of work, recorded by the runner
            // into the stored stream a move to another company's model goes on from through the engine's record of it.
            if (events is not null && run.Output?.Name == "implement")
            {
                await events.EmitAsync(new TurnStarted(1));
                await events.EmitAsync(new AssistantMessage($"Working on {run.Output?.Name} on {run.Model}.", []));
            }

            // What the client served, as the real ones say it: the model of this launch, from its first turn.
            if (answered.Served.Count == 0 && run.Model is { } model)
            {
                answered = answered with { Served = [new AgentServedModel(model, 1)], Turns = Math.Max(answered.Turns, 1) };
            }

            return answered;
        }
    }

    /// <summary>
    /// The engine's own runner with every request it is handed kept: what each step asked - its own tier among it - for a
    /// test to pair with the launches the walk made of it, by the step's directory (<see cref="AgentStepRequest.RecordDirectory"/>,
    /// each launch's <see cref="AgentRun.StepDirectory"/>). The walk itself is the runner's, never this one's.
    /// </summary>
    private sealed class Asking(IAgentRunner runner) : IAgentRunner
    {
        private readonly Lock _kept = new();

        private readonly List<AgentStepRequest> _asked = [];

        /// <summary>Every request the runner was handed, in order.</summary>
        public IReadOnlyList<AgentStepRequest> Asked
        {
            get
            {
                lock (_kept)
                {
                    return [.. _asked];
                }
            }
        }

        /// <inheritdoc/>
        public Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            Keep(step);

            return runner.RunAsync(step, events, cancellationToken);
        }

        /// <inheritdoc/>
        public IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, CancellationToken cancellationToken)
        {
            Keep(step);

            return runner.Stream(step, cancellationToken);
        }

        private void Keep(AgentStepRequest step)
        {
            lock (_kept)
            {
                _asked.Add(step);
            }
        }
    }

    /// <summary>One kind of write the engine makes of a run, for a test to cut at: a file of a name written, or a line of a log of that name.</summary>
    /// <param name="Name">The file's name.</param>
    /// <param name="Line">Whether it is a line appended to a log; false for a file written or made whole.</param>
    private readonly record struct RunWrite(string Name, bool Line)
    {
        /// <inheritdoc/>
        public override string ToString() => Line ? $"a line of {Name}" : Name;
    }

    /// <summary>
    /// A file system that stands where the engine's own does and kills its process at a write a test names
    /// (<see cref="Cut"/>): that write never lands, and nothing a session of that process writes, makes or removes after it
    /// does - of the run or of anything else, its events, its questions and its owner among them - so the session dies as a
    /// killed process does, its records standing as they were, and the next (<see cref="LivesAsync"/>) starts from what
    /// stands. Every write before the cut lands, and each of the run's own records is counted and named, for a test to cut at
    /// each kind the run makes: a file written whole, and a line of every log the run keeps a line for each change in.
    /// </summary>
    private sealed class CutFiles(IFileSystem inner, string runDirectory) : PassThroughFileSystem(inner)
    {
        /// <summary>The engine's process dying: an exception nothing catches, for no process is left to catch it.</summary>
        private sealed class Killed(string what) : Exception(what);

        /// <summary>One process of the run, which every thing its session starts is a part of.</summary>
        private sealed class Life
        {
            public volatile bool Ended;
        }

        private readonly Lock _kept = new();

        private readonly List<RunWrite> _writes = [];

        private readonly AsyncLocal<Life?> _life = new();

        /// <summary>The write the process dies beside: the one of its kind that comes after so many of it; null to let every write land.</summary>
        public (RunWrite Kind, int After)? Cut { get; set; }

        /// <summary>Every write made of the run's own records, in order.</summary>
        public IReadOnlyList<RunWrite> Writes
        {
            get
            {
                lock (_kept)
                {
                    return [.. _writes];
                }
            }
        }

        /// <summary>A command of the run as a process of its own runs it: what it answered; null where it was killed on the way.</summary>
        /// <param name="command">The command.</param>
        public async Task<CommandOutcome?> LivesAsync(Func<Task<CommandOutcome>> command)
        {
            var life = new Life();
            _life.Value = life;

            try
            {
                var outcome = await command();
                return life.Ended ? null : outcome;
            }
            catch (Exception) when (life.Ended)
            {
                // Whatever the session's end made of it on its way out: no process is left to say it.
                return null;
            }
        }

        /// <summary>Whether <paramref name="path"/> is a record of the run's own: under its directory, and neither its events, which follow each change, nor what another command writes too - its questions, its owner, its inbox.</summary>
        private bool WritesTheRun(string path)
            => path.StartsWith(
                runDirectory.EndsWith(Path.DirectorySeparatorChar) ? runDirectory : runDirectory + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                && Path.GetFileName(path) is not (OrchestratorLayout.EventsFileName or OrchestratorLayout.OwnerFileName or OrchestratorLayout.QuestionsFileName or OrchestratorLayout.InboxFileName);

        /// <summary>A write, of the run or of anything else: refused where its process is dead, and counted and named where it is one of the run's records - the one the cut names kills the process, and never lands.</summary>
        private void Take(string path, bool line = false)
        {
            Alive(path);

            if (!WritesTheRun(path))
            {
                return;
            }

            lock (_kept)
            {
                var write = new RunWrite(Path.GetFileName(path), line);
                _writes.Add(write);

                if (Cut is not { } cut || write != cut.Kind || _writes.Count(made => made == write) != cut.After + 1)
                {
                    return;
                }
            }

            if (_life.Value is { } life)
            {
                life.Ended = true;
            }

            Alive(path);
        }

        /// <summary>Kills what a dead process would still write, make or remove at <paramref name="path"/>.</summary>
        private void Alive(string path)
        {
            if (_life.Value is { Ended: true })
            {
                throw new Killed($"'{path}' was not written: the engine's process had been killed");
            }
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Take(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Take(path);
            base.WriteAtomicIntoExisting(path, write, cancellationToken);
        }

        public override async Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
        {
            Take(path);
            await base.WriteAllBytesAtomicAsync(path, contents, cancellationToken);
        }

        public override async Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Take(destination);
            await base.ReplaceFileAsync(source, destination, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            Alive(path);
            return new AppendsSeen(base.OpenForAppend(path), () => Take(path, line: true), cutting: () => Alive(path));
        }

        public override IAppendFile OpenExistingForAppend(string path)
        {
            Alive(path);
            return base.OpenExistingForAppend(path);
        }

        public override Stream OpenToWrite(string path)
        {
            Alive(path);
            return base.OpenToWrite(path);
        }

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
        {
            Alive(path);
            return base.CreateNew(path, contents, making, held);
        }

        public override void CreateDirectory(string path)
        {
            Alive(path);
            base.CreateDirectory(path);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (make)
            {
                Alive(directory);
            }

            return base.Hold(anchor, directory, make, asked);
        }

        public override void CopyFile(string source, string destination, bool overwrite = false)
        {
            Alive(destination);
            base.CopyFile(source, destination, overwrite);
        }

        public override void CopyFile(Stream opened, string destination, bool overwrite = false)
        {
            Alive(destination);
            base.CopyFile(opened, destination, overwrite);
        }

        public override async Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Alive(destination);
            await base.MoveDirectoryAsync(source, destination, cancellationToken);
        }

        public override void DeleteFile(string path)
        {
            Alive(path);
            base.DeleteFile(path);
        }

        public override void DeleteDirectory(string path)
        {
            Alive(path);
            base.DeleteDirectory(path);
        }

        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            Alive(path);
            base.EmptyDirectory(path, keeping, cancellationToken);
        }

        public override IReadOnlyList<string> RemoveJunctions(string path)
        {
            Alive(path);
            return base.RemoveJunctions(path);
        }
    }


    /// <summary>A run that asks the person one question, with two choices and one recommended.</summary>
    private static AgentRunResult Asked(string question)
        => new(AgentRunStatus.Asked)
        {
            Questions =
            [
                new AgentQuestion(
                    question,
                    "the request does not say",
                    "the request, read twice",
                    "the plan cannot be written without it",
                    ["the weekly one", "the monthly one"],
                    "the weekly one",
                    "the bar prefers the smaller thing"),
            ],
        };

    /// <summary>The triage of a request that ships the orders report, with the stops, the pre-approval and the rebuilds a test gives.</summary>
    private static JsonObject Triage(IReadOnlyList<JsonObject>? stops = null, string? sentence = null, IReadOnlyList<JsonObject>? rebuilds = null)
        => new()
        {
            ["title"] = "Ship the orders report",
            ["kind"] = "feature",
            ["summary"] = "The orders report, shipped.",
            ["touches"] = new JsonArray("src/**"),
            ["reading"] = new JsonArray(new JsonObject { ["where"] = "src/orders.cs:1-9, Orders", ["says"] = "where a report is made" }),
            ["plan"] = new JsonObject { ["found"] = false, ["where"] = "none", ["file"] = "", ["text"] = "" },
            ["rebuilds"] = new JsonArray([.. rebuilds ?? []]),
            ["preapproval"] = new JsonObject { ["given"] = sentence is not null, ["sentence"] = sentence ?? "" },
            ["ambiguities"] = new JsonArray(),
            ["blockers"] = new JsonArray(),
            ["stops"] = new JsonArray([.. stops ?? []]),
            ["size"] = new JsonObject { ["judged"] = "planned", ["why"] = "it is new behaviour", ["owner"] = "", ["hours"] = 4 },
            ["items"] = new JsonArray(),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>One thing triage says the request itself asks to have built again.</summary>
    private static JsonObject Rebuild(string what, string path)
        => new()
        {
            ["what"] = what,
            ["path"] = path,
        };

    /// <summary>The one stop triage puts to the person: a question with its choices and the one recommended.</summary>
    private static JsonObject Stop()
        => new()
        {
            ["question"] = "Is the orders report shipped weekly or monthly?",
            ["problem"] = "the request does not say",
            ["tried"] = "the request, read twice",
            ["means"] = "the plan cannot be written without it",
            ["options"] = new JsonArray("the weekly one", "the monthly one"),
            ["recommended"] = "the weekly one",
            ["why"] = "the bar prefers the smaller thing",
            ["type"] = "how",
            ["days"] = 1,
            ["workaround"] = null,
        };

    /// <summary>A plan of <paramref name="items"/>, made here, with its definition of done.</summary>
    private static JsonObject Plan(params JsonObject[] items)
        => new()
        {
            ["summary"] = "One item ships the report.",
            ["done"] = "the report ships; its test holds",
            ["source"] = "made",
            ["departures"] = new JsonArray(),
            ["disagreement"] = null,
            ["items"] = new JsonArray([.. items]),
            ["scope"] = new JsonArray(),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>
    /// One work item, on the paths it owns, reusing the tool the tree holds - replacing what a test names, where it does -
    /// and tested on its own unit, or on the units a test gives, or on none where a test gives the reason.
    /// </summary>
    private static JsonObject One(string name = "one", string owned = "src/one/**", string reuses = "src/tool.cs", string? replaces = null, string[]? tests = null, string? noTests = null)
        => new()
        {
            ["name"] = name,
            ["title"] = "The report",
            ["instructions"] = "Write the report's code.",
            ["done"] = "the report ships",
            ["ownedPaths"] = new JsonArray(owned),
            ["forbiddenPaths"] = new JsonArray(),
            ["reuses"] = new JsonArray(new JsonObject { ["path"] = reuses, ["what"] = "the tool" }),
            ["creates"] = new JsonArray(),
            ["replaces"] = replaces is null ? new JsonArray() : new JsonArray(new JsonObject { ["path"] = replaces, ["what"] = "the report, built again" }),
            ["tests"] = new JsonArray([.. (tests ?? (noTests is null ? ["ReportTests"] : [])).Select(unit => (JsonNode?)unit)]),
            ["noTests"] = noTests ?? "",
            ["classes"] = new JsonArray(),
            ["noClass"] = "the item decides nothing: the report is a document",
        };

    /// <summary>An audit that passes, or refuses with its findings, what it could not check and what its closure part found.</summary>
    private static JsonObject Audit(params string[] findings)
        => new()
        {
            ["findings"] = new JsonArray([.. findings]),
            ["smallGaps"] = new JsonArray(),
            ["unchecked"] = new JsonArray(),
            ["tests"] = new JsonArray(),
            ["closure"] = new JsonArray(),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>An implementer's report: everything done, nothing blocked, nothing new to the registry - with what it declines, what it cannot do and the test units it adds where a test gives them.</summary>
    private static JsonObject Implement(IReadOnlyList<JsonObject>? blocked = null, IReadOnlyList<JsonObject>? declined = null, IReadOnlyList<string>? tests = null)
        => new()
        {
            ["summary"] = "Built the item.",
            ["done"] = new JsonArray(),
            ["closure"] = new JsonArray(),
            ["tests"] = new JsonArray([.. (tests ?? []).Select(unit => (JsonNode?)unit)]),
            ["reuse"] = "",
            ["blocked"] = new JsonArray([.. blocked ?? []]),
            ["declined"] = new JsonArray([.. declined ?? []]),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>What the item's builder says it cannot do, with what stands in the way and what would let it be done.</summary>
    private static JsonObject Blocked()
        => new()
        {
            ["what"] = "The report frame",
            ["why"] = "The frame file is a decision nobody made",
            ["needs"] = "a decision on the frame, from the person",
        };

    /// <summary>A review finding the builder holds wrong, with why.</summary>
    private static JsonObject Declined(string finding)
        => new()
        {
            ["finding"] = finding,
            ["why"] = "the finding is wrong: the frame is decided elsewhere",
        };

    /// <summary>A review scope that keeps every aspect but correctness out.</summary>
    private static JsonObject Scope()
        => new()
        {
            ["errors"] = false,
            ["tests"] = false,
            ["types"] = false,
            ["comments"] = false,
            ["simplicity"] = false,
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>A review scope with each aspect as a test gives it.</summary>
    private static JsonObject Scope(bool errors, bool tests, bool types, bool comments, bool simplicity)
        => new()
        {
            ["errors"] = errors,
            ["tests"] = tests,
            ["types"] = types,
            ["comments"] = comments,
            ["simplicity"] = simplicity,
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>A review that finds nothing, or the finding a test gives.</summary>
    private static JsonObject Review(JsonObject? finding = null)
    {
        var findings = new JsonArray();

        if (finding is not null)
        {
            findings.Add(finding);
        }

        return new JsonObject
        {
            ["findings"] = findings,
            ["preExisting"] = new JsonArray(),
        };
    }

    /// <summary>One finding of a review: what goes wrong, where, how much it matters, whether the product ships it, the class another instance of which it is, where it is one, and the tests it names for the item.</summary>
    private static JsonObject Finding(string aspect = "correctness", string severity = "medium", string text = "The report ships without its frame, so a week of orders reads as one run", bool production = true, string? reopens = null, string[]? tests = null)
    {
        var finding = new JsonObject
        {
            ["aspect"] = aspect,
            ["path"] = "src/one/one.cs:1",
            ["text"] = text,
            ["severity"] = severity,
            ["production"] = production,
            ["tests"] = new JsonArray([.. (tests ?? []).Select(unit => (JsonNode?)unit)]),
        };

        if (reopens is not null)
        {
            finding["reopens"] = reopens;
        }

        return finding;
    }

    /// <summary>The run's own audit: clean or not, with the next round's items where it is not.</summary>
    private static JsonObject SelfAudit(bool clean, JsonObject[]? items = null)
        => new()
        {
            ["findings"] = clean ? new JsonArray() : new JsonArray("the report does not ship"),
            ["unverified"] = new JsonArray(),
            ["tests"] = new JsonArray(),
            ["items"] = new JsonArray([.. items ?? []]),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>A diagnosis: what course it takes, with the choices it offers a person and the remedy items it names where it fixes.</summary>
    private static JsonObject Diagnosis(string course, JsonObject[]? items = null, JsonObject[]? choices = null, string summary = "The check reads a job the workflow no longer runs")
        => new()
        {
            ["course"] = course,
            ["summary"] = summary,
            ["cause"] = "the workflow's file names a job that is gone",
            ["evidence"] = new JsonArray("the check's output: build-reports was not found"),
            ["items"] = new JsonArray([.. items ?? []]),
            ["choices"] = new JsonArray([.. choices ?? []]),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>A remedy item, owning its own paths and reusing the tool the tree holds, tested on the unit a test gives or the workflow's job tests.</summary>
    private static JsonObject Remedy(string name, string owned, string tests = "WorkflowJobTests")
        => new()
        {
            ["name"] = name,
            ["title"] = "Name the job the workflow runs",
            ["instructions"] = "Write the workflow's job name so the check finds it.",
            ["done"] = "the check reads the workflow's job",
            ["ownedPaths"] = new JsonArray(owned),
            ["forbiddenPaths"] = new JsonArray(),
            ["reuses"] = new JsonArray(new JsonObject { ["path"] = "src/tool.cs", ["what"] = "the tool" }),
            ["creates"] = new JsonArray(),
            ["replaces"] = new JsonArray(),
            ["tests"] = new JsonArray(tests),
            ["noTests"] = "",
            ["classes"] = new JsonArray(),
            ["noClass"] = "the remedy decides nothing: it names a job",
        };

    /// <summary>One choice a diagnosis offers a person, with what it leads to.</summary>
    private static JsonObject Choice(string what, string leadsTo)
        => new()
        {
            ["choice"] = what,
            ["leadsTo"] = leadsTo,
        };

    /// <summary>The prioritizer's choice of the work: the request it writes, why it comes first, its blockers and the stops it puts to a person.</summary>
    private static JsonObject Priority(IReadOnlyList<string>? blockers = null, IReadOnlyList<JsonObject>? stops = null)
        => new()
        {
            ["title"] = "Ship the orders report",
            ["request"] = "Ship the orders report.",
            ["rationale"] = "The handoff names it first, and nothing stands in its way the run cannot do.",
            ["blockers"] = new JsonArray([.. blockers ?? []]),
            ["stops"] = new JsonArray([.. stops ?? []]),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>The scribe's summary.</summary>
    private static JsonObject Scribe()
        => new()
        {
            ["summary"] = "The handoff, written.",
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>One machine step a scripted run was asked to run, as it was handed it.</summary>
    private sealed record MachineRun(string Instance, WorkflowStep Step, FlowStepResult Result)
    {
        /// <summary>A test step's units named for its work item, as the engine handed them (<see cref="FlowStepRun.Named"/>).</summary>
        public IReadOnlyList<AffectedNamed> Named { get; init; } = [];

        /// <summary>A test step's that runs the run's work items together: what they kept, as the engine handed it (<see cref="FlowStepRun.Together"/>).</summary>
        public FlowAffectedTogether? Together { get; init; }

        /// <summary>A test step's names its filter's expression read under filterFrom named, as the engine handed them (<see cref="FlowStepRun.Names"/>).</summary>
        public IReadOnlyList<string> Names { get; init; } = [];
    }

    /// <summary>The plan's check as the engine runs it, save where a test queued what a run of it ends by: a check that could not look, which no plan makes.</summary>
    private sealed class FailingAsQueued(MachineSteps script, PlanCheckRunner check) : IFlowStepTypeRunner, IFlowAnswerCheckRunner
    {
        /// <inheritdoc/>
        public string Type => check.Type;

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => script.Queued(Type) is { } queued ? Task.FromResult(queued) : check.RunAsync(run, cancellationToken);

        /// <inheritdoc/>
        public Task<IReadOnlyList<string>> AnswerProblemsAsync(FlowStepRun run, CancellationToken cancellationToken)
            => check.AnswerProblemsAsync(run, cancellationToken);
    }

    /// <summary>
    /// The machine steps of the shipped flow, answered by the script: every run of every type kept as it was handed
    /// in, each answered by the results a test queued for its type in turn - past them, by the type's own standing
    /// answer, which carries what the flow's later steps read of it.
    /// </summary>
    private sealed class MachineSteps
    {
        private readonly Lock _kept = new();

        /// <summary>Every run the engine asked, in order, under a lock: the run's steps ask from more than one thread.</summary>
        private readonly List<MachineRun> _runs = [];

        /// <summary>The results a test queued for a type, taken before the type's standing answer.</summary>
        private readonly Dictionary<string, Queue<FlowStepResult>> _queued = new(StringComparer.Ordinal);

        /// <summary>The machine steps a test holds mid-run, each standing in for a build long enough to span a pause.</summary>
        private readonly List<(string Type, Func<FlowStepRun, bool> When, MachineHold Hold)> _held = [];

        /// <summary>
        /// Holds every step of <paramref name="type"/> - or those <paramref name="when"/> names - until the hold is
        /// opened: a machine step whose work a test spans a pause with, ended by what ends the run's asking of it
        /// where that comes first.
        /// </summary>
        public MachineHold Hold(string type, Func<FlowStepRun, bool>? when = null)
        {
            ArgumentNullException.ThrowIfNull(type);

            var held = new MachineHold();

            lock (_kept)
            {
                _held.Add((type, when ?? (static _ => true), held));
            }

            return held;
        }

        /// <summary>
        /// What one machine step answers, where a test sets it: asked of each run before the queue and the standing
        /// answer, its null falling through to them. Asked of the run's visit, so a step a crash or a resume asks
        /// again is answered as it was the first time.
        /// </summary>
        public Func<FlowStepRun, FlowStepResult?>? Answer { get; set; }

        /// <summary>Every run the engine asked, in order.</summary>
        public IReadOnlyList<MachineRun> Runs
        {
            get
            {
                lock (_kept)
                {
                    return [.. _runs];
                }
            }
        }

        /// <summary>The runs of one type, in order.</summary>
        public IReadOnlyList<MachineRun> Of(string type)
            => [.. Runs.Where(run => string.Equals(run.Step.Type, type, StringComparison.Ordinal))];

        /// <summary>Queues <paramref name="results"/> for the type <paramref name="type"/>, answered in turn before its standing answer.</summary>
        public void Queue(string type, params FlowStepResult[] results)
            => _queued[type] = new Queue<FlowStepResult>(results);

        /// <summary>
        /// The run's store and worktrees, where the script is given them: a <c>delete-agent</c> step's standing answer
        /// removes the agent's worktree and marks the agent deleted in the store, as the real one would, so the run's
        /// open agents are counted as the flow budgets them.
        /// </summary>
        internal OrchestrationStore? Store { get; set; }

        /// <summary>The worktrees the script removes an agent's worktree through, where it is given them.</summary>
        internal IWorktreeService? Worktrees { get; set; }

        /// <summary>The runner this script serves a type as.</summary>
        public IFlowStepTypeRunner Serving(string type)
            => new Served(this, type);

        /// <summary>The standing answer of a type: what its later steps read of it - a push's commit, a pull request's url, a fold's paths and rows, a check's verdict.</summary>
        private static FlowStepResult Standing(string type, FlowStepRun run)
            => type switch
            {
                "push" => Ended(new JsonObject { ["pushed"] = true, ["remote"] = "origin", ["branch"] = "work", ["sha"] = $"sha-{run.Spelling}" }),
                "pull-request" => Ended(new JsonObject { ["url"] = $"https://forge/{run.Spelling}/pull/1", ["number"] = 1 }),
                "commit" => Ended(new JsonObject { ["committed"] = true, ["sha"] = $"sha-{run.Spelling}", ["paths"] = new JsonArray(), ["ignored"] = new JsonArray() }),
                "fold" or "delete-agent" or "refresh" => Ended(new JsonObject { ["written"] = new JsonArray(), ["deleted"] = new JsonArray(), ["merged"] = new JsonArray(), ["registries"] = new JsonArray(), ["rows"] = new JsonArray() }),
                "ci-read" => Ended(new JsonObject { ["passed"] = true, ["branch"] = run.Step.Branch, ["matrixRan"] = true, ["legs"] = new JsonArray(), ["red"] = new JsonArray() }),
                "ci-wait" => Ended(new JsonObject { ["passed"] = true, ["commit"] = "sha-pushed", ["checks"] = new JsonArray(), ["red"] = new JsonArray(), ["pending"] = new JsonArray(), ["unsettled"] = new JsonArray() }),
                "build" or "test" or "run" or "check-mutations" => Green(),
                _ => Ended(new JsonObject { ["passed"] = true }),
            };

        /// <summary>A leg step's green answer, as its type answers it: every leg green, nothing red, its records in the run's own directory.</summary>
        internal static FlowStepResult Green()
            => Ended(
                new JsonObject
                {
                    ["passed"] = true,
                    ["exitCode"] = HarnessExit.Success,
                    ["verdicts"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "green" }),
                    ["red"] = new JsonArray(),
                    ["runDirectory"] = string.Empty,
                    ["isolation"] = new JsonObject { ["mode"] = "none" },
                });

        /// <summary>A leg step's red answer: one red leg, its phase, what it said and its last lines.</summary>
        internal static FlowStepResult Red(int code, string what)
            => FlowStepResult.Ended(
                passed: false,
                code,
                what,
                new JsonObject
                {
                    ["passed"] = false,
                    ["exitCode"] = code,
                    ["verdicts"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "red" }),
                    ["red"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "red", ["phase"] = "test", ["detail"] = what, ["tail"] = new JsonArray("1 failed") }),
                    ["runDirectory"] = string.Empty,
                    ["isolation"] = new JsonObject { ["mode"] = "none" },
                });

        /// <summary>A leg step's answer that found red and holds it, as failOn never holds a check's: its work done, no failure, the red kept for the prompts after it.</summary>
        internal static FlowStepResult RedHeld(string detail)
            => Ended(
                new JsonObject
                {
                    ["passed"] = false,
                    ["exitCode"] = HarnessExit.CommandFailed,
                    ["verdicts"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "red" }),
                    ["red"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "red", ["phase"] = "test", ["detail"] = detail, ["tail"] = new JsonArray("1 failed") }),
                    ["runDirectory"] = string.Empty,
                    ["isolation"] = new JsonObject { ["mode"] = "none" },
                });

        /// <summary>A leg step's answer whose inputs moved: no verdict of its own, saying nothing about the code, held for the retry table to run again.</summary>
        internal static FlowStepResult Moved(string what)
            => FlowStepResult.Ended(
                passed: false,
                LegExit.InputsMoved,
                what,
                new JsonObject
                {
                    ["passed"] = false,
                    ["exitCode"] = LegExit.InputsMoved,
                    ["verdicts"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "inputsMoved" }),
                    ["red"] = new JsonArray(),
                    ["runDirectory"] = string.Empty,
                    ["isolation"] = new JsonObject { ["mode"] = "none" },
                });

        private static FlowStepResult Ended(JsonObject output)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);

        /// <summary>The next result a test queued for <paramref name="type"/>, a type a runner of its own serves; null where none is.</summary>
        public FlowStepResult? Queued(string type)
        {
            lock (_kept)
            {
                return _queued.TryGetValue(type, out var queued) && queued.Count > 0 ? queued.Dequeue() : null;
            }
        }

        /// <summary>One type this script serves: every run kept, each answered by the queue, else by the type's standing answer.</summary>
        private sealed class Served(MachineSteps script, string type) : IFlowStepTypeRunner
        {
            /// <inheritdoc/>
            public string Type => type;

            /// <inheritdoc/>
            public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            {
                ArgumentNullException.ThrowIfNull(run);

                FlowStepResult result;
                MachineHold? held;

                lock (script._kept)
                {
                    result = script.Answer?.Invoke(run) ?? (script._queued.TryGetValue(type, out var queued) && queued.Count > 0 ? queued.Dequeue() : Standing(type, run));
                    script._runs.Add(new MachineRun(run.Spelling, run.Step, result) { Named = run.Named, Together = run.Together, Names = run.Names });
                    held = script._held.FirstOrDefault(entry => string.Equals(entry.Type, type, StringComparison.Ordinal) && entry.When(run)).Hold;
                }

                // The held step's answer waits until the test opens it, and ends where the run's asking of it is
                // cancelled first - a safe pause that stops the machine steps, a stop - as the agents' holds do.
                if (held is { } waiting)
                {
                    var ended = await Task.WhenAny(waiting.Opened, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);

                    if (ended != waiting.Opened)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }

                if (type == "delete-agent" && script.Store is { } store && run.Place is { } place && (run.Target ?? run.WorksIn) is { } deleted)
                {
                    var layout = new OrchestratorLayout(place.Run, Path.Combine(place.Repository, ".orchestrators", place.Run));

                    if (script.Worktrees is { } worktrees)
                    {
                        await worktrees.DeleteAsync(place.Repository, WorktreeAddress.Nested(place.Run, deleted).Name, force: true, deleteEvidence: true, discardUncommitted: true, cancellationToken: cancellationToken);
                    }

                    if (store.ReadAgent(layout, deleted) is { } record)
                    {
                        store.WriteAgent(layout, record with { State = AgentStates.Deleted, DeletedAt = DateTimeOffset.Now, Abandoned = false });
                    }
                }

                return result;
            }
        }
    }

    /// <summary>
    /// A run of the shipped flow whose engine's process is killed at a write - its session dying as a process does and its
    /// records standing as they were - then driven as a person drives it, by what stands: a resume reclaims the owner the
    /// killed process left and runs what it was in flight in again, an open question is answered - the request amended once
    /// before the first, so the run holds a plan update. The arc holds a raise - the plan's approval -, a plan update and a
    /// redirect owed - the mender a red first verify raises - among the writes it is killed beside.
    /// </summary>
    /// <param name="cut">The write its process is killed at: the one of its kind that comes after so many of it; null for the run nothing kills.</param>
    private static async Task<CrashedRun> CrashedAsync((RunWrite Kind, int After)? cut)
    {
        using var temp = new TempDirectory();
        var files = new CutFiles(new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create()), Path.Combine(temp.Path, ".orchestrators", "r1")) { Cut = cut };
        var kit = await PrepareAsync(
            temp,
            ground: new Ground(Legs: true),
            machine: steps => steps.Answer = run => run.Step.Name == "verify"
                ? run.Visit == 1 ? MachineSteps.Red(HarnessExit.CommandFailed, "the report test fails on its frame") : MachineSteps.Green()
                : null,
            files: files);
        var store = kit.Harness.OrchestrationStore;
        var run = kit.RunOf();
        var killed = false;
        var said = new List<string>();

        var outcome = await files.LivesAsync(() => StartAsync(kit, "request=Ship the orders report."));
        var atFirst = files.Writes;

        for (var lap = 1; ; lap++)
        {
            said.Add(outcome is null ? "killed" : outcome.Message);

            if (outcome is null)
            {
                // The process the owner names has gone, as the one that died here has: the resume reclaims it.
                killed = true;
                store.WriteOwner(run, new RunOwner(kit.Harness.Identity.CurrentMachine, int.MaxValue, DateTimeOffset.Now, "gone"));
            }
            else
            {
                // A resume of a run a person has to answer first says so, and the answer is the next lap's.
                Assert.True(
                    outcome.ExitCode is HarnessExit.Success or FlowExit.Paused
                        || (outcome.ExitCode == HarnessExit.Refused && outcome.Message.Contains("answer-orchestrator answers it", StringComparison.Ordinal)),
                    $"cut at {cut}: {outcome.ExitCode} {string.Join(" | ", said)} | {string.Join(" | ", outcome.Details ?? [])} | {Shown(kit)}");
            }

            if (store.ReadSpeltFlow(run)!.Status == nameof(FlowRunStatus.Done))
            {
                break;
            }

            Assert.True(lap < 20, $"cut at {cut}: the run never ends: {string.Join(" | ", said)} | {Shown(kit)}");

            var waits = outcome is not null && store.ReadSpeltQuestions(run)!.Open.Count > 0;

            outcome = await files.LivesAsync(() => !waits ? ResumeAsync(kit)
                : store.ReadSpeltUpdates(run)!.Updates.Count == 0 ? AmendAsync(kit, "Also total each region.")
                : AnswerAsync(kit, "approve"));
        }

        var flow = store.ReadSpeltFlow(run)!;

        return new(string.Join(
                " | ",
                flow.Status,
                string.Join(", ", flow.Steps.OrderBy(step => step.Instance, StringComparer.Ordinal).Select(step => $"{step.Instance} {step.State} {step.Failure} {step.HandledBy}")),
                string.Join(", ", store.ReadSpeltQuestions(run)!.Questions.Select(question => $"{question.Id} {question.State} {string.Join("/", question.Answers.Select(answer => answer.Answer))}")),
                string.Join(", ", store.ReadSpeltUpdates(run)!.Updates.Select(update => $"{update.Id} {update.Cause} {update.State} {update.Pieces?.Count}")),
                string.Join(", ", store.ReadSpeltAffectedTests(run)!.Entries.Select(entry => $"{entry.Key} [{string.Join(" ", entry.Units)}] by {entry.By}"))),
            killed,
            atFirst,
            files.Writes,
            string.Join("; ", said),
            string.Join("; ", flow.Steps.Where(step => step.State == nameof(FlowInstanceState.Failed)).OrderBy(step => step.Instance, StringComparer.Ordinal).Select(step => $"{step.Instance} ended {step.Exit}{(step.Cause is null ? string.Empty : $" ({step.Cause})")}: {step.Error}")));
    }

    /// <summary>What a run of the arc came to (<see cref="CrashedAsync"/>).</summary>
    /// <param name="Standing">Its status, each step's end, each question's answers, its updates and its affected tests, as text two runs are compared by.</param>
    /// <param name="Killed">Whether its process was killed on the way.</param>
    /// <param name="Begun">Each write of its first session, in order.</param>
    /// <param name="Writes">Each write of the whole run, in order.</param>
    /// <param name="Said">What each of its commands answered.</param>
    /// <param name="Failed">Each step that failed, with its code and its error: what a run gone on from otherwise is told apart by.</param>
    private sealed record CrashedRun(string Standing, bool Killed, IReadOnlyList<RunWrite> Begun, IReadOnlyList<RunWrite> Writes, string Said, string Failed);

    /// <summary>The run of the arc nothing kills, which each crash is held to: run once a test process, for whichever row asks first.</summary>
    private static readonly Lazy<Task<CrashedRun>> Uncut = new(() => CrashedAsync(null));

    /// <summary>The last write of a kind the arc is cut at: its first session's, or the whole run's.</summary>
    public enum LastOf
    {
        /// <summary>The last the run's first session writes.</summary>
        FirstSession,

        /// <summary>The last of the whole run, where later sessions write more of it.</summary>
        WholeRun,
    }

    /// <summary>
    /// Every point the arc is cut at, drawn from the writes the uncut run made: each kind of write of the first session, cut at
    /// its last - past the state's first, for a crash before it stood holds nothing to go on from, and the run's own session
    /// says so - and each log of the run, cut at the last line of the whole run.
    /// </summary>
    private static async Task<IReadOnlyList<(RunWrite Kind, LastOf Last, int After)>> CutsAsync()
    {
        var uncut = await Uncut.Value;
        var firstState = uncut.Begun.ToList().IndexOf(new RunWrite(OrchestratorLayout.FlowFileName, Line: false));

        return [.. uncut.Begun.Select((kind, index) => (kind, index))
            .GroupBy(write => write.kind)
            .Where(group => group.Last().index > firstState)
            .Select(group => (Kind: group.Key, Last: LastOf.FirstSession, After: group.Count() - 1))
            .Concat(uncut.Writes.Where(write => write.Line).GroupBy(write => write).Select(group => (Kind: group.Key, Last: LastOf.WholeRun, After: group.Count() - 1)))
            .DistinctBy(cut => (cut.Kind, cut.After))];
    }

    /// <summary>
    /// A crash beside the last write of <paramref name="kind"/> is gone on from to the very standing the uncut run reached:
    /// the questions it answered stay answered, what it drew stands, its update is taken once, and the mender a red verify owed
    /// is raised and its verify green again.
    /// </summary>
    private static async Task GoneOnFromAsync(RunWrite kind, LastOf last)
    {
        var uncut = await Uncut.Value;
        var cut = Assert.Single(await CutsAsync(), point => (point.Kind, point.Last) == (kind, last));
        var crashed = await CrashedAsync((cut.Kind, cut.After));

        Assert.True(string.Equals(uncut.Standing, crashed.Standing, StringComparison.Ordinal),
            $"a crash beside {cut.Kind}, after {cut.After} of them, was gone on from otherwise than the run would have gone on ({crashed.Said}; uncut {uncut.Said}):\nfailed there {crashed.Failed}\nfailed uncut {uncut.Failed}\nexpected {uncut.Standing}\nactual   {crashed.Standing}");

        // What one step and one command alone write comes as often in every run of the arc.
        Assert.True(crashed.Killed || !WrittenAlike.Contains(cut.Kind), $"no process died beside {cut.Kind} after {cut.After} of them: {crashed.Said}");
    }

    /// <summary>The kinds one step and one command alone write, which every run of the arc writes as often.</summary>
    private static readonly RunWrite[] WrittenAlike = [new(OrchestratorLayout.AffectedTestsFileName, Line: true), new(OrchestratorLayout.UpdatesFileName, Line: true)];

    /// <summary>
    /// The rows of a class of crashes are every point of its own the arc is cut at - beside a line of a log, or a file written
    /// whole - and no other: a write the engine makes anew is a row to add, as this says it.
    /// </summary>
    private static async Task RowsAreWholeAsync(IEnumerable<(string Name, LastOf Last)> rows, bool line)
    {
        var cuts = (await CutsAsync()).Where(cut => cut.Kind.Line == line).Select(cut => (cut.Kind.Name, cut.Last)).ToList();
        var held = rows.ToList();
        var (rowless, cutless) = (cuts.Except(held).ToList(), held.Except(cuts).ToList());

        Assert.True(
            cuts.Count > 0 && rowless.Count == 0 && cutless.Count == 0,
            $"cut at with no row: {string.Join(", ", rowless)}; a row the arc is never cut at: {string.Join(", ", cutless)}");
    }

    /// <summary>Planning: triage, the plan and its approval by a person, the run's input or the request's own words, the reuse lists and the audit, and the answers the configuration gives. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class Planning
    {
        /// <summary>
        /// The shipped flow runs from its request to its end: triage asks the person and is answered in its own conversation, what
        /// only a person can lift is put to them as the stops triage wrote - with the advisor's recommendation - and the
        /// person's decision reaches the planner and the auditor; the plan passes the machine's check of its reuse lists and
        /// the independent audit, a person approves it with the advisor's recommendation beside, and the run builds its one
        /// item, reviews it, audits itself and writes its records to the end. Every step works on its tier's first model with
        /// its own effort, the advisor and the reporter on theirs.
        /// </summary>
        [Fact]
        public async Task TheShippedFlow_RunsFromItsRequestToItsEnd_WithTriageAsked_TheStopsPutToThePerson_AndThePlanApprovedByOne()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Asked("Which report is it?"), Completed(Triage(stops: [Stop()])));
                    agents.Queue("planner", Completed(Plan(One())));
                });

            var triage = await StartAsync(kit, "request=Ship the orders report.");

            // Triage asked the person: the step waits on its question alone, with the choices answer and decide.
            Assert.Equal(FlowExit.Paused, triage.ExitCode);
            var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.Equal(("ask", "intake.triage"), (asked.Kind, asked.RaisedBy?.Step));
            Assert.Equal(["decide", "plan", "abort", "idea"], asked.Options.Select(option => option.Answer));
            Assert.Equal("Which report is it?", Assert.Single(asked.Questions).Question);

            // The answer is the agent's next message, in the same attempt: the scripted triage goes on with it and reports one stop.
            var stopped = await AnswerAsync(kit, FlowQuestions.Idea, "The orders report, weekly.");

            Assert.Equal(FlowExit.Paused, stopped.ExitCode);
            var triageAgain = kit.Agents.Of("triage");

            Assert.Equal(2, triageAgain.Count);
            Assert.Equal("The person answered:\nThe orders report, weekly.", triageAgain[1].Prompt);
            _ = await AnswerAsync(kit, "continue", "Ship the weekly one; the monthly waits.");
            _ = await AnswerAsync(kit, "approve");

            var done = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(nameof(FlowRunStatus.Done), done.Status);

            // The stop reached the planner and the auditor as the flow's prompts read it, with what the person decided.
            var plan = kit.Agents.Of("planner").Single();
            var audit = kit.Agents.Of("plan-auditor").Single();

            Assert.Contains("Is the orders report shipped weekly or monthly?", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("Ship the weekly one; the monthly waits.", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("Is the orders report shipped weekly or monthly?", audit.Prompt, StringComparison.Ordinal);
            Assert.Contains("Ship the weekly one; the monthly waits.", audit.Prompt, StringComparison.Ordinal);

            // Every question the run raised, and every answer, with its recommendation.
            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Equal(["q1", "q2", "q3"], questions.Questions.Select(question => question.Id));
            Assert.All(questions.Questions, question => Assert.Equal("answered", question.State));
            Assert.Equal("continue", questions.Questions[1].Answers.Single().Answer);
            Assert.Equal("Ship the weekly one; the monthly waits.", questions.Questions[1].Answers.Single().Text);
            Assert.Equal("approve", questions.Questions[2].Answers.Single().Answer);
            // The blocked question carries the stop's own recommendation, the agent's; the approval's, an engine question,
            // is the advisor's.
            Assert.Equal(("given", "agent"), (questions.Questions[1].Recommendation!.State, questions.Questions[1].Recommendation!.By));
            Assert.Equal("the weekly one", questions.Questions[1].Questions.Single().Recommended);
            var recommended = questions.Questions[2].Recommendation!;
            Assert.True(("given", "advisor", "approve") == (recommended.State, recommended.By, recommended.Answer), $"{recommended.State}: {recommended.Why}");

            // Each step on its tier's first model with its own effort, the advisor and the reporter on theirs.
            Assert.Equal(
                [
                    ("auditor", "claude-opus-5-6", "high"),
                    ("implementer", "claude-sonnet-5-6", "high"),
                    ("plan-auditor", "claude-opus-5-6", "high"),
                    ("planner", "claude-fable-5-2", "high"),
                    ("review-scope", "claude-haiku-5-5", "medium"),
                    ("reviewer-correctness", "claude-opus-5-6", "high"),
                    ("scribe", "claude-sonnet-5-6", "high"),
                    ("triage", "claude-opus-5-6", "high"),
                ],
                kit.Agents.Asked
                    .Where(step => step.Order is { Count: > 0 } && step.AgentDefinition is not "advisor" and not "reporter")
                    .Select(ServedOf)
                    .GroupBy(served => served.Definition, StringComparer.Ordinal)
                    .Select(group => group.First())
                    .OrderBy(served => served.Definition, StringComparer.Ordinal)
                    .ToArray());

            // The advisor too, on its own tier, asked as many times as the run had an open question a person was left with.
            Assert.All(kit.Agents.Of("advisor"), step => Assert.Equal(("claude-opus-5-6", "high"), (step.Order![0].Model, step.Order![0].Effort)));
            Assert.NotEmpty(kit.Agents.Of("advisor"));

            static (string Definition, string Model, string Effort) ServedOf(AgentStepRequest step)
                => (step.AgentDefinition!, step.Order![0].Model, step.Order![0].Effort!);
        }

        /// <summary>
        /// The plan is approved beforehand only by the person's own word: the input takes yes and no and refuses any other
        /// before the run is made, and a run given yes never asks - the record of its approval says the input gave it, quoted.
        /// </summary>
        [Fact]
        public async Task APlanApprovedBeforehand_ByTheRunsInput_IsNeverAsked_AndTheRecordQuotesTheInput()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(temp);

            var refused = await StartAsync(kit, "request=Ship it.", "preapproved=maybe");

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Equal("input 'preapproved' takes one of yes, no, and the run was given 'maybe'", refused.Message);

            var done = await StartAsync(kit, "request=Ship it.", "preapproved=yes");

            Assert.Equal(HarnessExit.Success, done.ExitCode);
            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            var approval = questions.Questions.Single(question => question.RaisedBy?.Step == "planning#1.approval");

            Assert.Equal(("answered", "approve", "input", "preapproved = 'yes'"),
                (approval.State, approval.Answers.Single().Answer, approval.Answers.Single().By!.Who, approval.Answers.Single().By!.Input));
        }

        /// <summary>
        /// The request's own words approve a plan only where they stand in the request: a sentence triage reports that is
        /// there approves it, quoted word for word in the record; one that is not there approves nothing and the person is
        /// asked, the record saying why; and the input no overrules whatever the request says.
        /// </summary>
        [Fact]
        public async Task APlanApprovedByTheRequestsOwnWords_OnlyWhereTheSentenceStandsThere()
        {
            using var approved = new TempDirectory();
            var kit = await PrepareAsync(
                approved,
                agents => agents.Queue("triage", Completed(Triage(sentence: "This plan is approved beforehand; build it without showing it for approval."))));

            var done = await StartAsync(kit, "request=Ship the orders report. This plan is approved beforehand; build it without showing it for approval.");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])}");
            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            var preApproved = Assert.Single(questions.Questions, question => question.RaisedBy?.Step?.EndsWith(".approval", StringComparison.Ordinal) == true);
            var by = preApproved.Answers.Single().By!;

            Assert.Equal(("input", "approve"), (by.Who, preApproved.Answers.Single().Answer));
            Assert.Equal("the words \"This plan is approved beforehand; build it without showing it for approval.\" in input 'request'", by.Input);

            // A sentence the request does not hold approves nothing: the person is asked, and the record says the words were looked for.
            using var missing = new TempDirectory();
            var other = await PrepareAsync(
                missing,
                agents => agents.Queue("triage", Completed(Triage(sentence: "This plan is approved beforehand; build it without showing it for approval."))));

            var asked = await StartAsync(other, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, asked.ExitCode);
            var approval = other.Harness.OrchestrationStore.ReadSpeltQuestions(other.RunOf())!.Open.Single();

            Assert.Equal("planning#1.approval", approval.RaisedBy?.Step);

            // The input no asks the person whatever the request says.
            using var overruled = new TempDirectory();
            var third = await PrepareAsync(
                overruled,
                agents => agents.Queue("triage", Completed(Triage(sentence: "This plan is approved beforehand; build it without showing it for approval."))));

            var held = await StartAsync(third, "request=Ship the orders report. This plan is approved beforehand; build it without showing it for approval.", "preapproved=no");

            Assert.Equal(FlowExit.Paused, held.ExitCode);
            Assert.Equal("planning#1.approval", third.Harness.OrchestrationStore.ReadSpeltQuestions(third.RunOf())!.Open.Single().RaisedBy?.Step);
        }

        /// <summary>
        /// The reuse lists run through the flow's own check: a plan whose item reuses a path the tree does not hold does not
        /// pass, the planning loop runs again and the planner is told what did not pass, and the plan that passes - every
        /// reused path in the tree, the item naming something under one of its three lists - is the one a person approves.
        /// </summary>
        [Fact]
        public async Task TheReuseLists_RunThroughThePlansOwnCheck_AndThePlannerIsToldWhatDidNotPass()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(Triage()));
                    agents.Queue("planner", Completed(Plan(One(reuses: "src/not-there.cs"))), Completed(Plan(One())));
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var end = await AnswerAsync(kit, "approve");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            var plans = kit.Agents.Of("planner");

            Assert.Equal(2, plans.Count);

            // The planner's second round goes on with the check's problems, on the resume prompt.
            Assert.Contains("src/not-there.cs", plans[1].Prompt, StringComparison.Ordinal);
            Assert.StartsWith("Your plan did not pass.", plans[1].Prompt, StringComparison.Ordinal);

            // The check ran twice: the first not ok with the missing path among its problems, the second ok.
            var checks = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps
                .Where(step => step.Step == "planning.check")
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .ToList();

            Assert.Equal(2, checks.Count);
            Assert.False(checks[0].Output!["ok"]!.GetValue<bool>());
            Assert.Contains(checks[0].Output!["problems"]!.AsArray(), problem => problem!.GetValue<string>().Contains("src/not-there.cs", StringComparison.Ordinal));
            Assert.True(checks[1].Output!["ok"]!.GetValue<bool>());
        }

        /// <summary>
        /// A small gap of the plan costs no new plan: the audit gives it apart from its findings, the person who approves is
        /// shown it, the item's builder is handed it, and its review is asked whether it was closed. A finding costs a
        /// plan as before, and the audit after it is given what the one before found and what changed since, never the items whole again.
        /// </summary>
        [Fact]
        public async Task ASmallGapOfThePlan_GoesToTheBuilderWithTheApproval_AndAFindingToThePlanner()
        {
            const string Finding = "one: its instructions leave out where the report is written.";
            const string Gap = "one: its instructions call the tool by an old name; use the one of src/tool.cs.";
            using var temp = new TempDirectory();
            var second = One();
            var first = second["instructions"]!.GetValue<string>();
            second["instructions"] = first + "\nWrite the report beside the tool.";
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(Triage()));
                    agents.Queue("planner", Completed(Plan(One())), Completed(Plan(second)));
                    var gaps = Audit();
                    gaps["smallGaps"] = new JsonArray(Gap);
                    agents.Queue("plan-auditor", Completed(Audit(Finding)), Completed(gaps));
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            Assert.Equal(2, kit.Agents.Of("planner").Count);

            var audits = kit.Agents.Of("plan-auditor");
            Assert.Contains("No audit read them before. The items, whole:", audits[0].Prompt, StringComparison.Ordinal);
            Assert.Contains($"'planning#1.plan-audit' read them before, and found:\n\n- {Finding}\n", audits[1].Prompt.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Contains("Item 'one':\n  instructions:\n  + Write the report beside the tool.\n\nThe items whole", audits[1].Prompt.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.DoesNotContain(first, audits[1].Prompt, StringComparison.Ordinal);
            Assert.Contains(Gap, kit.Harness.OrchestrationStore.ReadFlowQuestions(kit.RunOf())!.Questions.Single().ProblemShown!.Happened, StringComparison.Ordinal);

            var end = await AnswerAsync(kit, "approve");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(2, kit.Agents.Of("planner").Count);
            Assert.Contains(Gap, kit.Agents.Of("implementer")[0].Prompt, StringComparison.Ordinal);
            Assert.Contains(Gap, kit.Agents.Of("reviewer-correctness")[0].Prompt, StringComparison.Ordinal);
        }

        /// <summary>What the plan's check says of an item that reuses a path the tree does not hold.</summary>
        private const string NotThere = "work item 'one' reuses 'src/not-there.cs', which is not in the main tree: a plan builds on what is there";

        /// <summary>
        /// A problem of the plan the machine sees - an item that reuses a path the tree does not hold - is put right within
        /// the plan step: the plan's check, made at the planner's answer as the check after it would make it, hands the
        /// problem back in the planner's own conversation, the planner answers again, and the check after it passes - the
        /// planner asked once, the planning loop through one iteration, one audit, one check.
        /// </summary>
        [Fact]
        public async Task APlansProblemTheMachineSees_IsPutRightWithinThePlanStep_AndThePlanningLoopRunsOnce()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(Triage()));
                    agents.Converse = step => step.AgentDefinition == "planner" ? [Completed(Plan(One(reuses: "src/not-there.cs"))), Completed(Plan(One()))] : null;
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            var check = Assert.Single(flow.Steps, step => step.Step == "planning.check");

            Assert.True(check.Output!["ok"]!.GetValue<bool>(), string.Join(" | ", check.Output["problems"]!.AsArray()));
            Assert.Single(kit.Agents.Of("planner"));
            Assert.Single(kit.Agents.Of("plan-auditor"));
            Assert.Equal([("planner", StructuredOutputGate.Correction([NotThere]))], kit.Agents.SentBack);

            // The check built the round from the corrected plan.
            Assert.Equal("src/tool.cs", check.Output["items"]![0]!["reuses"]![0]!["path"]!.GetValue<string>());
        }

        /// <summary>
        /// A planner that cannot put a problem right says so by answering its plan again: the plan step ends with the plan
        /// as given, never failed, and the check after it records the problem and gates as it always did - the planning loop
        /// runs again, the planner told what did not pass, and its second plan passes.
        /// </summary>
        [Fact]
        public async Task APlanThePlannerCannotPutRight_EndsItsStepAsGiven_AndTheCheckRecordsTheProblem()
        {
            using var temp = new TempDirectory();
            var asked = 0;
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(Triage()));
                    agents.Converse = step => step.AgentDefinition != "planner"
                        ? null
                        : ++asked == 1
                            ? [Completed(Plan(One(reuses: "src/not-there.cs"))), Completed(Plan(One(reuses: "src/not-there.cs")))]
                            : [Completed(Plan(One()))];
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            var checks = flow.Steps.Where(step => step.Step == "planning.check").OrderBy(step => step.Instance, StringComparer.Ordinal).ToList();

            // The first plan ended its step as given, and the check recorded what is still wrong with it; the second passed.
            Assert.Equal([false, true], checks.Select(step => step.Output!["ok"]!.GetValue<bool>()));
            Assert.Equal([NotThere], checks[0].Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()));
            Assert.All(flow.Steps.Where(step => step.Step == "planning.plan"), step => Assert.Equal(nameof(FlowInstanceState.Done), step.State));

            // Handed back once, in the first conversation; the planner then told the problem on its resume prompt.
            Assert.Equal([("planner", StructuredOutputGate.Correction([NotThere]))], kit.Agents.SentBack);
            var plans = kit.Agents.Of("planner");
            Assert.Equal(2, plans.Count);
            Assert.StartsWith("Your plan did not pass.", plans[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("src/not-there.cs", plans[1].Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// Where the first provider's key is not in the slot, every step of the shipped flow is still ready on its tier's
        /// whole order: its tier's Claude model first - reached through claude-code by the machine's login, which reads no
        /// key - and after it the Z.AI model of its tier, signed with the key the slot holds, both usable.
        /// </summary>
        [Fact]
        public async Task WhereNoAnthropicKeyIsHeld_EveryStepsOrder_IsItsTiersClaudeModelThenItsZaiModel_BothUsable()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(temp, keys: "ZAI_API_KEY=sk-test-two\n");

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])}");
            Assert.Equal(
                ["auditor", "implementer", "plan-auditor", "planner", "review-scope", "reviewer-correctness", "scribe", "triage"],
                kit.Agents.Asked.Where(step => step.Order is { Count: > 0 }).Select(step => step.AgentDefinition).Order(StringComparer.Ordinal).ToArray());

            // The order the engine resolved for each step, as the walk would go through it: a request of the flow carries
            // its order and no entries of its own.
            Assert.All(
                kit.Agents.Asked.Where(step => step.Order is { Count: > 0 }),
                step => Assert.Equal<(string, string, string, string?, bool)>(
                    [
                        (TemplateModelOf(step.Tier!, "anthropic"), "anthropic", "claude-code", null, true),
                        (ZaiModelOfItsTier(step), "zai", "glm", "ZAI_API_KEY", true),
                    ],
                    step.Order!.Select(entry => (entry.Model, entry.Provider, entry.Client, entry.Key, entry.Usable))));
        }

        /// <summary>
        /// The answers the flow gives its own questions: work items of a round that do not pass its plan check are built as
        /// they are - the pause that asks a person is answered by the flow's own configuration, never asked, and the record
        /// says the configuration gave it. The plan update the round's check raises holds the planner to the round's list
        /// within its own step, though it answers no piece: a planner that cannot put the round's items right is held at
        /// its planning loop's bound, which a person accepts, and only then is the round built as it is.
        /// </summary>
        [Fact]
        public async Task TheAnswersTheFlowGivesItsOwnQuestions_AreGivenByItsConfiguration_NeverAsked()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(Triage()));
                    agents.Queue("planner", Completed(Plan(One())));

                    // The round's audit is not clean and names the next round's work: two items that own one path.
                    agents.Queue(
                        "auditor",
                        Completed(SelfAudit(clean: false, items: [One(name: "first"), One(name: "first-again", owned: "src/one/**")])));
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            // The update the second round's check raised was held to that round's list though its planner answered no
            // piece: told the round's problem in its own step, the planner could not put it right, and its loop asks.
            var bound = Questions(kit).Open.Single();
            Assert.Equal(("loopBound", "planning"), (bound.Kind, bound.RaisedBy?.Step));
            Assert.Contains(kit.Agents.Of("planner"), step => step.Prompt.Contains("'first-again'", StringComparison.Ordinal));

            var end = await AnswerAsync(kit, "accept");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{paused.Message} | {end.Message} | {string.Join(" | ", end.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            var problems = questions.Questions.Single(question => question.RaisedBy?.Step == "rounds#2.item-problems");

            Assert.Equal(("answered", "continue", "configuration"), (problems.State, problems.Answers.Single().Answer, problems.Answers.Single().By!.Who));

            // The items were built as they are: the plan's one in the first round, and the audit's two in the second.
            Assert.Equal(3, kit.Agents.Of("implementer").Count);
        }

        /// <summary>
        /// A later round's items are audited before any is built, and the round is judged by the self-audit that read the
        /// audit: no builder of the round is asked while the item audit works; its findings reach that round's
        /// self-audit; and a self-audit that holds the round clean ends the rounds by their until - an item audit that
        /// said no-go before the build, which the build settled, never ends them at their bound with nothing said of it.
        /// </summary>
        [Fact]
        public async Task ALaterRoundsItems_AreAuditedBeforeTheyAreBuilt_AndJudgedByTheSelfAuditThatReadTheAudit()
        {
            using var temp = new TempDirectory();
            Held? audit = null;
            const string Missed = "class C1 is decided at src/two/frame.cs as well, which its site list lacks";
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("auditor", Completed(SelfAudit(clean: false, items: [One(name: "two", owned: "src/two/**")])), Completed(SelfAudit(clean: true)));
                    audit = agents.Hold("plan-auditor", step => step.Prompt.StartsWith("Audit the classes of this round's work items before they are built.", StringComparison.Ordinal));
                });

            var running = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            // The second round's item audit is asked, and works on.
            await WhenAsync(() => kit.Agents.Of("plan-auditor").Count == 2, () => Shown(kit));

            // While it works, nothing of the round's build starts - drawn beside the audit, its group would be under way at
            // once - and no builder of the round is asked: the first round's builder is the only one there is.
            IReadOnlyList<string> Building() => [.. (kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps ?? [])
                .Where(step => step.Instance.StartsWith("rounds#2.items", StringComparison.Ordinal) && step.State != nameof(FlowInstanceState.NotStarted))
                .Select(step => $"{step.Instance} {step.State}")];

            for (var waited = 0; waited < 100 && kit.Agents.Of("implementer").Count < 2 && Building().Count == 0; waited++)
            {
                await Task.Delay(Poll, Token);
            }

            Assert.Empty(Building());
            Assert.Single(kit.Agents.Of("implementer"));

            audit!.Open(with: Completed(Audit(Missed)));

            var end = await running;

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The round was built after its audit, and its self-audit read what the audit found.
            var asked = kit.Agents.Asked.ToList();

            Assert.True(
                asked.FindIndex(step => step.AgentDefinition == "plan-auditor" && step.Prompt.StartsWith("Audit the classes", StringComparison.Ordinal))
                    < asked.FindLastIndex(step => step.AgentDefinition == "implementer"),
                string.Join(", ", asked.Select(step => step.AgentDefinition)));
            Assert.Equal(2, kit.Agents.Of("implementer").Count);
            Assert.Contains(Missed, kit.Agents.Of("auditor")[1].Prompt, StringComparison.Ordinal);

            // The clean self-audit ended the rounds by their until: no bound was met, and nothing was left.
            Assert.DoesNotContain(Questions(kit).Questions, question => question.Kind == "loopBound");
            Assert.Null(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Step == "rounds" && step.Group).Leftover);
        }

        /// <summary>
        /// A round whose gate is red and whose audit names nothing that would mend it asks a person, whatever the round: the
        /// question shows what is red, its log and what was tried, and no agent is asked anything but the recommendation while it
        /// waits. The person's words become the work items of a further round; asked for a round without them, the audit looks
        /// again; and both rounds are made past the two the loop has of its own, its bound asked of nobody.
        /// </summary>
        [Fact]
        public async Task ARedRoundNoAgentCanMend_AsksThePerson_WhoseWordsMakeTheNextRound_PastTheLoopsBound()
        {
            using var temp = new TempDirectory();
            const string Red = "ReportTests.Totals: expected 3, was 2";
            const string Log = "runs/gate/local.log";
            const string Words = "The totals are read before the frame is closed: close it first.";
            var gates = 0;
            var kit = await PrepareAsync(
                temp,
                agents => agents.Queue(
                    "auditor",
                    Completed(SelfAudit(clean: true)),
                    Completed(SelfAudit(clean: false, items: [One(name: "close-frame", owned: "src/two/**")])),
                    Completed(SelfAudit(clean: true)),
                    Completed(SelfAudit(clean: false, items: [One(name: "read-totals", owned: "src/three/**")])),
                    Completed(SelfAudit(clean: true))),
                ground: new Ground(Legs: true),
                machine: steps => steps.Answer = run =>
                {
                    if (run.Step.Name != "gate" || Interlocked.Increment(ref gates) > 2)
                    {
                        return null;
                    }

                    var red = MachineSteps.RedHeld(Red);
                    red.Output!["red"]![0]!["log"] = Log;
                    return red;
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");

            var asked = Questions(kit).Open.Single();
            var shown = asked.ProblemShown!.Happened;

            Assert.Equal(("pause", "rounds#1.unsettled", "rounds"), (asked.Kind, asked.RaisedBy?.Step, asked.Loop));
            Assert.Equal(["continue", "again", "accept", "plan", "abort", "idea"], asked.Options.Select(option => option.Answer));
            Assert.Equal("given", asked.Recommendation?.State);
            Assert.Contains("rounds#1.gate (test) in the main tree: local red at test", shown, StringComparison.Ordinal);
            Assert.Contains($"rounds#1.gate (test) in the main tree: local: {Log}", shown, StringComparison.Ordinal);
            Assert.Contains("- round 1, one: ", shown, StringComparison.Ordinal);

            // Nothing more was asked of an agent: the one builder, the one audit.
            Assert.Equal((1, 1), (kit.Agents.Of("implementer").Count, kit.Agents.Of("auditor").Count));

            paused = await AnswerAsync(kit, "continue", Words);

            // The person's words reached the audit, whose items the second round built; red still, and past its bound, it asks again.
            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
            Assert.Contains(Words, kit.Agents.Of("auditor")[1].Prompt, StringComparison.Ordinal);
            Assert.Equal((2, 3), (kit.Agents.Of("implementer").Count, kit.Agents.Of("auditor").Count));

            asked = Questions(kit).Open.Single();
            Assert.Equal("rounds#2.unsettled", asked.RaisedBy?.Step);
            Assert.Contains("- round 2, close-frame: ", asked.ProblemShown!.Happened, StringComparison.Ordinal);

            var end = await AnswerAsync(kit, "again");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal((3, 5), (kit.Agents.Of("implementer").Count, kit.Agents.Of("auditor").Count));
            Assert.DoesNotContain(Questions(kit).Questions, question => question.Kind == "loopBound");
            Assert.Null(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Step == "rounds" && step.Group).Leftover);
        }

        /// <summary>
        /// A red round a person accepts ends the rounds as they stand, at the first of them already: no further round is made, and
        /// what the audit found reaches the scribe that files what is put off, and the run's report.
        /// </summary>
        [Fact]
        public async Task ARedRoundAPersonAccepts_EndsTheRounds_WhatTheAuditFoundLeftToTheDeferrals()
        {
            using var temp = new TempDirectory();
            const string Finding = "the totals are red, and nothing read says why";
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    var audit = SelfAudit(clean: true);
                    audit["findings"] = new JsonArray(Finding);
                    agents.Queue("auditor", Completed(audit));
                },
                ground: new Ground(Legs: true, Anchors: true),
                machine: steps => steps.Answer = run => run.Step.Name == "gate" ? MachineSteps.RedHeld("ReportTests.Totals: expected 3, was 2") : null);

            var end = await AcceptedRedAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes"));

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal((1, 1), (kit.Agents.Of("implementer").Count, kit.Agents.Of("auditor").Count));
            Assert.Contains(Finding, kit.Agents.Of("scribe").Single(step => step.Prompt.StartsWith("Record what this run put off", StringComparison.Ordinal)).Prompt, StringComparison.Ordinal);
            Assert.Contains(Finding, File.ReadAllText(kit.RunOf().ReportFile), StringComparison.Ordinal);
        }

        /// <summary>
        /// A run given a plan: the items come from the file the person wrote, kept as the run's copy as it started and
        /// that copy named to the prioritizer, the planner and the plan's auditor - and a red CI leg is not the run's work: the prioritizer puts it to a person as a stop, and the
        /// person's decision reaches the planner with it.
        /// </summary>
        [Fact]
        public async Task ARunGivenAPlan_ReadsItsItemsFromIt_AuditsIt_AndPutsARedCiLegToThePersonNotThePriority()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(temp, ground: new Ground(Remote: true, Ci: true));

            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "plan.md"), "# Ship the orders report\n\nOne item: the report's code and its test.\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "a plan a person wrote", Token);

            kit.Steps.Queue(
                "ci-read",
                FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: new JsonObject
                    {
                        ["passed"] = false,
                        ["branch"] = "trunk",
                        ["matrixRan"] = true,
                        ["legs"] = new JsonArray(),
                        ["red"] = new JsonArray(new JsonObject { ["name"] = "build-reports", ["state"] = "red", ["conclusion"] = "failure", ["url"] = "https://forge/checks/1" }),
                    }));
            kit.Agents.Queue(
                "prioritizer",
                Completed(Priority(stops:
                [
                    new JsonObject
                    {
                        ["question"] = "Does the plan go ahead while build-reports is red on trunk?",
                        ["problem"] = "build-reports is red on trunk",
                        ["tried"] = "the CI read of trunk, and the plan's items against it",
                        ["means"] = "the plan's work would build beside a red leg",
                        ["options"] = new JsonArray("go ahead, and the plan's first item mends the leg", "wait for the leg to be green"),
                        ["recommended"] = "go ahead, and the plan's first item mends the leg",
                        ["why"] = "the bar prefers the work that mends the red",
                        ["type"] = "how",
                        ["days"] = 0.5,
                        ["workaround"] = null,
                    },
                ])));

            var paused = await StartAsync(kit, "plan=docs/plan.md", "preapproved=yes");

            // The run kept a copy of the plan as it started, and every step reads that copy for it.
            var plan = kit.RunOf().InputCopy("plan", "docs/plan.md");

            Assert.Equal(File.ReadAllText(Path.Combine(kit.Tree.Path, "docs", "plan.md")), File.ReadAllText(plan));

            // The prioritizer read the plan and the red leg, and chose the plan's work - the red is a stop, not the work.
            var priorityPrompt = kit.Agents.Of("prioritizer").Single().Prompt;

            Assert.Contains(plan, priorityPrompt, StringComparison.Ordinal);
            Assert.True(priorityPrompt.Contains("build-reports", StringComparison.Ordinal), priorityPrompt);

            var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.Equal("Does the plan go ahead while build-reports is red on trunk?", Assert.Single(asked.Questions).Question);

            var done = await AnswerAsync(kit, "continue", "Go ahead; the plan's first item mends the leg.");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // The plan the person wrote was given to the planner and to its auditor, with the person's decision.
            Assert.Contains(plan, kit.Agents.Of("planner").Single().Prompt, StringComparison.Ordinal);
            Assert.Contains(plan, kit.Agents.Of("plan-auditor").Single().Prompt, StringComparison.Ordinal);
            Assert.Contains("Go ahead; the plan's first item mends the leg.", kit.Agents.Of("planner").Single().Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// The independent audit of a plan: one that refuses - the item builds what the repository already has - loops the
        /// planning with the finding given to the planner, and the plan that passes is the one approved; and what the
        /// request itself asks to have built again is no duplicate: triage's list of it reaches the auditor, and the item
        /// that replaces exactly that passes the audit first time.
        /// </summary>
        [Fact]
        public async Task TheAuditThatRefuses_LoopsThePlanningWithTheFinding_AndWhatTheRequestAsksToHaveBuiltAgain_IsNoDuplicate()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One())), Completed(Plan(One())));
                    agents.Queue(
                        "plan-auditor",
                        Completed(Audit("the item builds what the repository already has: the orders report is already src/report.cs")),
                        Completed(Audit()));
                });

            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "report.cs"), "namespace Report;\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "the report the repository already has", Token);

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var plans = kit.Agents.Of("planner");

            Assert.Equal(2, plans.Count);
            Assert.Contains("the item builds what the repository already has", plans[1].Prompt, StringComparison.Ordinal);

            // What the request asks to have built again is the auditor's own list: the item replacing exactly that is no
            // duplicate, and the audit passes first time.
            using var rebuilt = new TempDirectory();
            var other = await PrepareAsync(
                rebuilt,
                script: agents =>
                {
                    agents.Queue(
                        "triage",
                        Completed(Triage(
                            rebuilds: [Rebuild("the orders report", "src/report.cs")],
                            sentence: "This plan is approved beforehand; build it without showing it for approval.")));
                    agents.Queue("planner", Completed(Plan(One(replaces: "src/report.cs"))));
                });

            OrchestrationKit.Write(other.Tree.Path, Path.Combine("src", "report.cs"), "namespace Report;\n");
            await other.Harness.CommitAllAsync(other.Tree.Path, "the report the request asks to have built again", Token);

            var through = await StartAsync(other, "request=Ship the orders report again, as its own code. This plan is approved beforehand; build it without showing it for approval.");

            Assert.True(HarnessExit.Success == through.ExitCode, $"{through.Message} | {string.Join(" | ", through.Details ?? [])} | {Shown(other)}");

            var audit = other.Agents.Of("plan-auditor").Single();

            Assert.Contains("src/report.cs", audit.Prompt, StringComparison.Ordinal);
            Assert.Contains("the orders report", audit.Prompt, StringComparison.Ordinal);
        }
    }

    /// <summary>The reviews: the six aspects behind the scope, their rounds and bounds, their findings reworked, and a blocked item put to the person. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class Reviews
    {
        /// <summary>
        /// The review runs its six aspects behind the scope that names them, its gathering block holding their findings:
        /// a scope that takes every aspect in asks each of the six reviewers once, and the round after - which asks no scope
        /// agent - asks the correctness reviewer alone, for it alone reported, giving it what it reported to check. A
        /// finding the review confirms is worked: the builder's agent reworks it on the prompt that names every aspect's
        /// findings as one list, and the fix is folded and committed again. What the builder declined of a review before
        /// is the one thing of the author's a reviewer sees, carried whole into the reviewer's prompt with its reason.
        /// </summary>
        [Fact]
        public async Task TheReviewOfItsSixAspects_RunsBehindTheScope_ThenAsksWhatReportedAlone_AndItsFindingsWorkedAndDeclined()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue(
                        "implementer",
                        Completed(Implement(declined: [Declined("correctness src/one/one.cs:1: The report ships without its frame, so a week of orders reads as one run")])),
                        Completed(Implement()));
                    agents.Queue("review-scope", Completed(Scope(true, true, true, true, true)));
                    agents.Queue("reviewer-correctness", Completed(Review(Finding())), Completed(Review()));
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // Round one asked every aspect the scope took in; the round after, no scope agent and correctness alone, which
            // had reported: it is told what it had, and from which commit it reads.
            Assert.Single(kit.Agents.Of("review-scope"));
            Assert.Equal(2, kit.Agents.Of("reviewer-correctness").Count);
            Assert.Contains("Read the whole of it.", kit.Agents.Of("reviewer-correctness")[0].Prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("What your aspect reported in the round before", kit.Agents.Of("reviewer-correctness")[0].Prompt, StringComparison.Ordinal);
            Assert.Contains("What your aspect reported in the round before", kit.Agents.Of("reviewer-correctness")[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("Read what changed since: the `diff` from the commit whose `id` is `", kit.Agents.Of("reviewer-correctness")[1].Prompt, StringComparison.Ordinal);
            Assert.Single(kit.Agents.Of("reviewer-errors"));
            Assert.Single(kit.Agents.Of("reviewer-tests"));
            Assert.Single(kit.Agents.Of("reviewer-types"));
            Assert.Single(kit.Agents.Of("reviewer-comments"));
            Assert.Single(kit.Agents.Of("reviewer-simplicity"));

            // The reviewer saw what the builder declined, with the reason a reviewer can check.
            Assert.Contains("the finding is wrong: the frame is decided elsewhere", kit.Agents.Of("reviewer-correctness")[0].Prompt, StringComparison.Ordinal);

            // The builder's agent reworked the finding, on the prompt that names it where it is.
            var rework = kit.Agents.Of("implementer")[1];

            Assert.StartsWith("Your work was folded and reviewed, and the review found something.", rework.Prompt, StringComparison.Ordinal);
            Assert.Contains("src/one/one.cs:1", rework.Prompt, StringComparison.Ordinal);
            Assert.Contains("The report ships without its frame, so a week of orders reads as one run", rework.Prompt, StringComparison.Ordinal);

            // The fix was folded and committed again before the next review round.
            Assert.Contains(
                kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps,
                step => step.Step.EndsWith(".recheckpoint", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
        }

        /// <summary>
        /// A review that still finds a low finding after three rounds ends the loop, deciding where its review ended
        /// (decideAfter): nobody is asked - nothing blocking stands, so the bound is not reached - the rework of the third
        /// round never runs, for the loop ended before it started, and what the review found is kept in its record, named
        /// in the run's report and given to the scribe that writes the handoff.
        /// </summary>
        [Fact]
        public async Task ALowFindingTheThirdRoundStillFinds_EndsTheLoop_Unasked_LeftInTheRecordAndGivenToTheScribe()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents => agents.Queue(
                    "reviewer-correctness",
                    Completed(Review(Finding(severity: "low"))),
                    Completed(Review(Finding(severity: "low"))),
                    Completed(Review(Finding(severity: "low")))));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // Three rounds of review, the first two reworking their finding; the third ended the loop where its review
            // stood, so its rework never ran - the low finding it found is what the loop left, none of it acted on.
            Assert.Equal(3, kit.Agents.Of("reviewer-correctness").Count);
            Assert.Equal(3, kit.Agents.Of("implementer").Count);

            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            Assert.DoesNotContain(questions.Questions, question => question.Kind == "loopBound");

            // What the loop left is kept in its record and given to the scribe.
            var fix = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Leftover is not null);

            Assert.True(fix.Instance.Contains("fix", StringComparison.Ordinal), fix.Instance);
            Assert.Contains("The report ships without its frame", fix.Leftover!.ToJsonString(), StringComparison.Ordinal);
            Assert.Contains("low", fix.Leftover!.ToJsonString(), StringComparison.Ordinal);
            var handoff = kit.Agents.Of("scribe").Single();

            Assert.Contains("The report ships without its frame", handoff.Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// A finding classed reopened - another instance of a class the item closes, named as the item's plan names it -
        /// never goes back as one finding alone: the routing step sends the class back once as one send-back carrying all
        /// its findings, and where a later round reopens the same class again it sends back a home audit instead, the
        /// count kept in the item's ledger across the loop's rounds. The loop ends only where no send-back and no audit
        /// stands.
        /// </summary>
        [Fact]
        public async Task AClassReopenedByTheReview_IsSentBackWhole_AndASecondReopeningAsksForItsHomeAudit()
        {
            using var temp = new TempDirectory();

            // The item closes the frame's class, creating the one place the frame is decided: the class the reviews reopen
            // is one of the item's, for a reopened finding names a class the item closes.
            var framed = One();
            framed["classes"] = new JsonArray(new JsonObject
            {
                ["id"] = "c-frame",
                ["invariant"] = "the report's frame is decided in one place for every period",
                ["home"] = new JsonObject { ["path"] = "src/one/frame.cs", ["symbol"] = "Frame", ["exists"] = false },
                ["sites"] = new JsonArray(),
                ["searches"] = new JsonArray(new JsonObject { ["data"] = "the frame", ["via"] = "graph", ["query"] = "frame:", ["hits"] = 0 }),
                ["universe"] = Universes.Of(("period", ["week", "month"])),
                ["action"] = "create-home",
                ["notCovered"] = "",
            });
            framed["noClass"] = "";
            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(framed)));
                    agents.Queue("implementer", Completed(Implement()), Completed(Implement()), Completed(Implement()));
                    agents.Queue(
                        "reviewer-correctness",
                        Completed(Review(Finding(text: "the frame is decided again in the report", reopens: "c-frame"))),
                        Completed(Review(Finding(text: "the frame is decided again in the summary", reopens: "c-frame"))),
                        Completed(Review()));
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // Three rounds: the first reopened the class, the second reopened it again, the third was clean - and each
            // of the first two was worked, for the loop ends only where the routing holds nothing; every routing took its
            // findings, so nothing went to the recovery.
            Assert.Equal(3, kit.Agents.Of("reviewer-correctness").Count);
            Assert.Empty(kit.Agents.Of("diagnostician"));
            Assert.Equal(3, kit.Agents.Of("implementer").Count);

            // The builder's rework prompts read the routing: the first round's the class send-back with both its
            // findings, the second's the home audit the second reopening asked for.
            Assert.Contains("c-frame", kit.Agents.Of("implementer")[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("the frame is decided again in the report", kit.Agents.Of("implementer")[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("reopened twice or more", kit.Agents.Of("implementer")[2].Prompt, StringComparison.Ordinal);
            Assert.Contains("\"rounds\":2", kit.Agents.Of("implementer")[2].Prompt, StringComparison.Ordinal);

            // The item's ledger kept both reopenings, in its agent's directory.
            var ledger = kit.Harness.OrchestrationStore.ReadClosureLedger(kit.RunOf(), AgentWorkingTheItem(kit));

            Assert.NotNull(ledger);
            var reopened = Assert.Single(ledger.Classes);
            Assert.Equal(("c-frame", 2), (reopened.Class, reopened.Reopens));
        }

        /// <summary>The name of the agent the item pipeline's item-agent step made for the run's one item.</summary>
        private static string AgentWorkingTheItem(Kit kit)
        {
            var made = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Step.EndsWith(".item-agent", StringComparison.Ordinal));

            return made.Made!;
        }

        /// <summary>
        /// An older issue the shipped triage asks about holds nothing but the run's end: the item it was met beside is folded and
        /// reviewed and the rounds end, no scribe having begun, and the run pauses on the one question, its words the triage's.
        /// Answered <c>ignore</c>, it is in the run's list with who ignored it, and the run
        /// ends; answered beforehand (<c>answers</c>), nobody is asked. Red where the scribe begins before the answer, where the
        /// item waits for it, and where who decided is lost.
        /// </summary>
        [Fact]
        public async Task APreExistingIssueAskedOfAPerson_HoldsOnlyTheRunsEnd()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    var reporting = Review();
                    reporting["preExisting"] = new JsonArray(new JsonObject
                    {
                        ["title"] = "the frame is decided twice in the parser",
                        ["description"] = "what it is",
                        ["where"] = new JsonArray("src/tool.cs"),
                        ["evidence"] = "read the file and saw it",
                        ["blocks"] = false,
                    });
                    agents.Queue("reviewer-correctness", Completed(reporting));
                    agents.Queue("pre-existing-triage", Completed(new JsonObject
                    {
                        ["course"] = "ask",
                        ["title"] = "The frame is decided twice in the parser",
                        ["description"] = "Two methods decide where a frame ends, and one is wrong at the last line.",
                        ["where"] = new JsonArray("src/tool.cs"),
                        ["proof"] = new JsonObject
                        {
                            ["call"] = new JsonObject { ["call"] = 1, ["tool"] = "read_file", ["asked"] = "src/tool.cs", ["found"] = "the file" },
                            ["shows"] = "the frame, twice",
                        },
                        ["solution"] = "Decide it in one method that both call.",
                        ["kind"] = OnePlace("src/tool.cs"),
                        ["size"] = new JsonObject { ["files"] = new JsonArray("src/tool.cs"), ["build"] = "", ["measureFirst"] = new JsonArray(), ["judged"] = "medium", ["why"] = "two methods change, and each caller of either" },
                        ["priority"] = "P3",
                        ["days"] = 1.5,
                        ["workaround"] = new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
                        ["blocks"] = false,
                        ["critical"] = false,
                        ["why"] = "none held",
                        ["duplicates"] = "",
                        ["joins"] = "",
                    }));
                });

            _ = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(nameof(FlowRunStatus.Paused), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);
            var asked = Assert.Single(Questions(kit).Questions, question => question.State == "open");
            Assert.Equal(FlowQuestions.OlderIssue, asked.Kind);
            Assert.Equal(["fix", "plan", "ignore", "abort", "idea"], asked.Options.Select(option => option.Answer));
            Assert.Contains("Best long-term solution: Decide it in one method that both call. Estimate: 1.5 days of a person's work.", asked.ProblemShown!.Happened, StringComparison.Ordinal);
            Assert.Empty(kit.Agents.Of("scribe"));
            Assert.Single(kit.Agents.Of("auditor"));
            Assert.Contains(
                kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps,
                step => step.Step == "notes" && step.State == nameof(FlowInstanceState.NotStarted) && step.WaitsOn.Contains(FlowWaits.IssuesDecided));

            var ended = await AnswerAsync(kit, "ignore");

            Assert.True(HarnessExit.Success == ended.ExitCode, $"{ended.Message} | {string.Join(" | ", ended.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);
            Assert.Equal("ignored by a person", Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltPreExistingIssues(kit.RunOf())!.Issues).Decided!.Said);
            Assert.NotEmpty(kit.Agents.Of("scribe"));
            Assert.Single(kit.Agents.Of("implementer"));
        }

        /// <summary>
        /// The proof run of the whole class closure, end to end, over the engine's own checks: a
        /// fixture repository with one defect decided at three sites over two formats - the plan that patches one site
        /// is refused by the plan's check and the planner, asked again with the check's problems, names all three - the
        /// builder that closes two of the three is refused by the real class-closure check, its close-class handler
        /// extends the record to the third - a reviewer that finds a fourth site sends the class back whole as one
        /// send-back, the builder sweeps it, and a second reopening asks for the home audit, which the builder's record
        /// carries - and the run converges with the counts in its report.
        /// </summary>
        [Fact]
        public async Task TheProofRun_ConvergesFromThreeSitesOverTwoFormats_WithTheCountsInItsReport()
        {
            using var temp = new TempDirectory();
            static JsonObject Planned() => RatePlanned();
            static JsonObject Entry(params string[] sites) => RateEntry(sites);
            var complete = Implement();
            complete["closure"] = new JsonArray(Entry("src/Home.cs", "src/Old.cs", "docs/old.md"));
            var partial = Implement();
            partial["closure"] = new JsonArray(Entry("src/Home.cs", "src/Old.cs"));
            var withFourth = Implement();
            withFourth["closure"] = new JsonArray(Entry("src/Home.cs", "src/Old.cs", "docs/old.md"));
            var withAudit = Implement();
            withAudit["closure"] = new JsonArray(Entry("src/Home.cs", "src/Old.cs", "docs/old.md"));
            ((JsonObject)withAudit["closure"]![0]!)["homeAudit"] = new JsonObject
            {
                ["consolidated"] = new JsonArray("the rate, decided at each format's reader"),
                ["invariants"] = new JsonArray("one place decides the rate"),
                ["structural"] = new JsonArray("Home holds it; every reader reads Home"),
            };

            // The one-site plan: it patches the old reader, where the defect was seen, and fixes the rate at its home - one
            // site that is not its home, which the plan's own check refuses, for the home decides and every other site
            // reads it; the planner asked again answers with all three sites, consolidated.
            var oneSite = Planned();
            var patched = (JsonObject)oneSite["classes"]![0]!;
            patched["sites"] = new JsonArray(new JsonObject { ["path"] = "src/Old.cs", ["symbol"] = "Old", ["decides"] = "the rate", ["then"] = "reads-home" });
            patched["action"] = "fix-at-home";

            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    // The builder's work in its worktree, as its record says it: the home decides the rate, the two other
                    // sites are deleted, and the pin's test is written beside the home.
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition == "implementer" && step.Workspace.Worktree is { } tree)
                        {
                            OrchestrationKit.Write(tree, Path.Combine("src", "Home.cs"), "namespace Tool;\npublic static class Home { public static decimal Rate(string format) => 1m; }\n");
                            OrchestrationKit.Write(tree, Path.Combine("src", "ReportTests.cs"), "namespace Tool;\npublic static class ReportTests { }\n");
                            File.Delete(Path.Combine(tree, "src", "Old.cs"));
                            File.Delete(Path.Combine(tree, "docs", "old.md"));
                        }

                        return null;
                    };
                    agents.Queue(
                        "planner",
                        Completed(Plan(oneSite)),
                        Completed(Plan(Planned())));
                    agents.Queue(
                        "implementer",
                        Completed(partial),
                        Completed(complete),
                        Completed(withFourth),
                        Completed(withAudit));
                    agents.Queue(
                        "reviewer-correctness",
                        Completed(Review(Finding(text: "the rate is decided again in docs/other.md", reopens: "c-rate"))),
                        Completed(Review(Finding(text: "the rate is decided again in docs/third.md", reopens: "c-rate"))),
                        Completed(Review()));
                },
                closures: true);

            // The defect as the main tree holds it: the rate decided at its home, again in an old reader, and again in a
            // document.
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "Home.cs"), "namespace Tool;\npublic static class Home { }\n");
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "Old.cs"), "namespace Tool;\npublic static class Old { public static decimal Rate => 1m; }\n");
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "old.md"), "The rate is one.\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "the rate, decided at three sites", Token);

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");

            // The plan's check refused the plan that patched one site, and the planner was asked again with its
            // problem: the second plan, all three sites, passed.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            var planChecks = flow.Steps.Where(step => step.Step == "planning.check").ToList();

            Assert.Equal(2, kit.Agents.Of("planner").Count);
            Assert.Equal([false, true], planChecks.Select(step => step.Output!["ok"]!.GetValue<bool>()));
            Assert.Contains(PlanProblem, kit.Agents.Of("planner")[1].Prompt, StringComparison.Ordinal);

            // The engine's own class-closure check refused the record that closed two of the three sites, naming the
            // third, and passed every record after it: the complete one, the swept one, and the one that carries the
            // home audit its second reopening asked.
            var checks = flow.Steps.Where(step => step.Type == FlowClosureRecords.CheckType).ToList();

            Assert.Equal(
                [(ClassClosureExit.Findings, ClosureProblem), (HarnessExit.Success, ""), (HarnessExit.Success, ""), (HarnessExit.Success, "")],
                [.. checks.Select(step => (step.Exit ?? HarnessExit.Success, string.Join(" | ", (step.Output?["problems"] as JsonArray ?? []).Select(problem => problem!.GetValue<string>()))))]);

            // The builder was asked four times: the partial (two of three), the complete (close-class extended), the
            // rework after the first reopening, and the rework after the second (the home audit).
            Assert.Equal(4, kit.Agents.Of("implementer").Count);

            // The ledger holds the class reopened twice.
            var agent = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Step.EndsWith(".item-agent", StringComparison.Ordinal)).Made!;
            var ledger = kit.Harness.OrchestrationStore.ReadClosureLedger(kit.RunOf(), agent);

            Assert.NotNull(ledger);
            var reopened = Assert.Single(ledger.Classes);
            Assert.Equal(("c-rate", 2), (reopened.Class, reopened.Reopens));

            // The report carries the counts: its convergence, the class's claim as its last check judged the record, the
            // item's counts - three rounds of review, the two sites that were not the home deleted, the two cells pinned, the
            // class sent back twice and home audited - and the class reopened twice, whole - no home touched often enough by
            // the run's commits to be named a hotspot - and the signal of the reopening.
            var report = File.ReadAllText(kit.RunOf().ReportFile).Replace("\r\n", "\n");

            Assert.Contains(
                "\n## Convergence\n\n"
                    + "- 'c-rate': the rate holds over all formats\n"
                    + "- item 'rounds#1.items[0]': 3 review round(s), 1 home audit(s), classes 'c-rate' (0 site(s) consolidated, 2 deleted, 2 cell(s) pinned, 0 neighbour(s) measured, 0 unmeasured, sent back twice, home audited)\n"
                    + "- 'c-rate', reopened twice\n\n## Signals\n",
                report,
                StringComparison.Ordinal);
            Assert.Contains($"\n- classReopenedTwice#1: 'c-rate' of agent '{agent}' was reopened twice\n", report, StringComparison.Ordinal);
        }

        /// <summary>What the plan's check says of the proof run's plan that patches one site of the class, not its home.</summary>
        private const string PlanProblem = "work item 'one''s c-rate holds one site, which is not its home, and its action is 'fix-at-home': consolidate - the home decides, every other site reads it";

        /// <summary>What the class-closure check says of the proof run's record that names two of the class's three sites and claims less than its universe.</summary>
        private const string ClosureProblem = "class 'c-rate': the claim does not name the axis 'formats'";

        /// <summary>The proof run's work item: the rate class, decided at its home, an old reader and a document, over two formats.</summary>
        private static JsonObject RatePlanned() => new()
        {
            ["name"] = "one",
            ["title"] = "t",
            ["instructions"] = "Close the rate class.",
            ["done"] = "the rate holds",
            ["ownedPaths"] = new JsonArray("src/**", "docs/**"),
            ["forbiddenPaths"] = new JsonArray(),
            ["reuses"] = new JsonArray(new JsonObject { ["path"] = "src/tool.cs", ["what"] = "it" }),
            ["creates"] = new JsonArray(),
            ["replaces"] = new JsonArray(),
            ["tests"] = new JsonArray("ReportTests"),
            ["noTests"] = "",
            ["classes"] = new JsonArray(new JsonObject
            {
                ["id"] = "c-rate",
                ["invariant"] = "the rate is decided in one place",
                ["home"] = new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home", ["exists"] = true },
                ["sites"] = new JsonArray(
                    new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home", ["decides"] = "the rate", ["then"] = "home" },
                    new JsonObject { ["path"] = "src/Old.cs", ["symbol"] = "Old", ["decides"] = "the rate", ["then"] = "deleted" },
                    new JsonObject { ["path"] = "docs/old.md", ["symbol"] = "", ["decides"] = "the rate", ["then"] = "deleted" }),
                ["searches"] = new JsonArray(new JsonObject { ["data"] = "the rate", ["via"] = "graph", ["query"] = "rate:", ["hits"] = 3 }),
                ["universe"] = Universes.Of(("formats", ["cs", "md"])),
                ["action"] = "consolidate",
                ["notCovered"] = "none",
            }),
            ["noClass"] = "",
        };

        /// <summary>The builder's record of the rate class, accounting for <paramref name="sites"/>: the home kept, every other site deleted.</summary>
        private static JsonObject RateEntry(params string[] sites) => new()
        {
            ["class"] = "c-rate",
            ["invariant"] = "the rate is decided in one place",
            ["home"] = new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home" },
            ["sites"] = new JsonArray([.. sites.Select(site => (JsonNode)new JsonObject
            {
                ["path"] = site,
                ["symbol"] = site.Contains("docs/", StringComparison.Ordinal) ? "" : site.Contains("Old", StringComparison.Ordinal) ? "Old" : "Home",
                ["before"] = "each file",
                ["after"] = site.Contains("Home", StringComparison.Ordinal) ? "home" : "deleted",
            })]),
            ["searches"] = new JsonArray(),
            ["universe"] = new JsonObject { ["axes"] = new JsonArray(new JsonObject { ["name"] = "formats", ["values"] = new JsonArray("cs", "md") }), ["cellsPinned"] = 2, ["cellsArmed"] = 0 },
            ["pin"] = new JsonObject { ["tests"] = new JsonArray("ReportTests"), ["tableDriven"] = true, ["over"] = "the universe" },
            ["arm"] = new JsonObject { ["why"] = "the repository keeps no arms" },
            ["neighbours"] = new JsonArray(),
            ["claim"] = sites.Length < 3 ? "the rate holds" : "the rate holds over all formats",
        };

        /// <summary>The builder's answer, its record accounting for <paramref name="sites"/> and arming nothing.</summary>
        private static JsonObject RateWork(params string[] sites)
        {
            var work = Implement();
            work["closure"] = new JsonArray(RateEntry(sites));
            return work;
        }

        /// <summary>The proof run's defect as the main tree holds it: the rate decided at its home, again in an old reader, and again in a document.</summary>
        private static async Task SeedTheRateAsync(Kit kit)
        {
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "Home.cs"), "namespace Tool;\npublic static class Home { }\n");
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "Old.cs"), "namespace Tool;\npublic static class Old { public static decimal Rate => 1m; }\n");
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "old.md"), "The rate is one.\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "the rate, decided at three sites", Token);
        }

        /// <summary>The builder's work in its worktree, as its record says it: the home decides the rate, the two other sites are deleted, the pin's test written beside the home.</summary>
        private static void BuildTheRate(string tree)
        {
            OrchestrationKit.Write(tree, Path.Combine("src", "Home.cs"), "namespace Tool;\npublic static class Home { public static decimal Rate(string format) => 1m; }\n");
            OrchestrationKit.Write(tree, Path.Combine("src", "ReportTests.cs"), "namespace Tool;\npublic static class ReportTests { }\n");
            File.Delete(Path.Combine(tree, "src", "Old.cs"));
            File.Delete(Path.Combine(tree, "docs", "old.md"));
        }

        /// <summary>
        /// A problem of the builder's closing record the machine sees - a claim that leaves out an axis of the class's
        /// universe - is put right within the builder's own step: the class closure, judged at its answer over its tree as it
        /// stands, hands the problem back in its conversation, the builder answers again, and the check after it passes - no
        /// close-class drawn, the builder asked once.
        /// </summary>
        [Fact]
        public async Task AClosingRecordsProblemTheMachineSees_IsPutRightWithinTheBuildersStep_AndNoCloseClassIsDrawn()
        {
            using var temp = new TempDirectory();
            var built = 0;
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("planner", Completed(Plan(RatePlanned())));
                    agents.Converse = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree || ++built > 1)
                        {
                            return null;
                        }

                        BuildTheRate(tree);
                        return [Completed(RateWork("src/Home.cs", "src/Old.cs")), Completed(RateWork("src/Home.cs", "src/Old.cs", "docs/old.md"))];
                    };
                },
                closures: true);

            await SeedTheRateAsync(kit);

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            var check = Assert.Single(flow.Steps, step => step.Type == FlowClosureRecords.CheckType);

            Assert.Equal((HarnessExit.Success, 0), (check.Exit ?? HarnessExit.Success, check.Output!["problems"]!.AsArray().Count));
            Assert.Equal(
                [("rounds#1.items[0].close-class", nameof(FlowInstanceState.Skipped))],
                flow.Steps.Where(step => step.Step.EndsWith(".close-class", StringComparison.Ordinal)).Select(step => (step.Instance, step.State)));
            Assert.Single(kit.Agents.Of("implementer"));
            Assert.Equal([("implementer", StructuredOutputGate.Correction([ClosureProblem]))], kit.Agents.SentBack);
        }

        /// <summary>
        /// A builder's record cites its search by the number the answer gave it: a number of no call is handed back in its own
        /// conversation with the searches it made, the right one is kept with what the call asked and found - which the
        /// closure's check passes and the review reads - and a run paused after the builder's answer and resumed reads the
        /// answer as it was kept, no schema refusing what the engine filled in: nobody is asked again, and the run ends done.
        /// Red where the citation is not filled in, or where what is kept is held to the schema of the answer again.
        /// </summary>
        [Fact]
        public async Task ACitation_IsFilledInAtTheAnswer_AndReadAgainByTheRunsResume()
        {
            using var temp = new TempDirectory();
            var built = 0;
            Held reviewer = null!;
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("planner", Completed(Plan(RatePlanned())));
                    reviewer = agents.Hold("reviewer-correctness");
                    agents.Converse = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree || ++built > 1)
                        {
                            return null;
                        }

                        BuildTheRate(tree);
                        Assert.Equal(1, step.Calls!.Take("toolu_1", "search_files", """{"pattern":"Home"}""", "src/Home.cs:2: Home", ok: true, Token));
                        File.WriteAllLines(
                            Path.Combine(step.RecordDirectory!, StoredStream.FileName),
                            new AgentEvent[]
                            {
                                new ToolCallStarted("toolu_1", "search_files", AgentToolRunner.Harness),
                                new ToolCallFinished("toolu_1", Ok: true, TimeSpan.Zero, """{"pattern":"Home"}""", "call 1\nsrc/Home.cs:2: Home", Ran: true),
                            }.Select(@event => System.Text.Json.JsonSerializer.Serialize(@event, DssHarness.Core.FileSystem.JsonStateFile.LineOptions)));

                        return [Completed(Citing(4)), Completed(Citing(1))];
                    };
                },
                closures: true);

            await SeedTheRateAsync(kit);

            var drive = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            await WhenAsync(() => kit.Agents.Of("reviewer-correctness").Count == 1, () => Shown(kit));

            var pausing = PauseAsync(kit);

            await WhenAsync(() => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Pause is { CompletedAt: null }, () => $"the pause never began | {Shown(kit)}");

            // Once its agent is asked for the handoff: one that answers before is left to its answer.
            _ = await kit.Agents.Of("reviewer-correctness")[0].Handoff!.WhenAsked.WaitAsync(Bound, Token);
            reviewer.Open();
            Assert.Equal(HarnessExit.Success, (await pausing).ExitCode);
            _ = await drive;

            var end = await ResumeAsync(kit);

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(
                [
                    ("implementer", StructuredOutputGate.Correction([
                        "$.output.closure[0].searches[0]: 4 is the number of no call of this work",
                        "the searches of this work, each cited by its number alone:\n  call 1: search_files {\"pattern\":\"Home\"} - src/Home.cs:2: Home",
                    ])),
                ],
                kit.Agents.SentBack);
            Assert.Single(kit.Agents.Of("implementer"));

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            var check = Assert.Single(flow.Steps, step => step.Type == FlowClosureRecords.CheckType);

            Assert.Empty(check.Output!["problems"]!.AsArray());
            Assert.Empty(check.Output["untold"]!.AsArray());

            var searches = check.Output["record"]![0]!["searches"]!;

            Assert.Equal("""[{"call":1,"tool":"search_files","asked":"{\"pattern\":\"Home\"}","found":"src/Home.cs:2: Home"}]""", searches.ToJsonString(AgentEnvelope.Written));
            Assert.All(kit.Agents.Of("reviewer-correctness"), review => Assert.Contains("\"found\":\"src/Home.cs:2: Home\"", review.Prompt, StringComparison.Ordinal));

            static JsonObject Citing(int call)
            {
                var work = RateWork("src/Home.cs", "src/Old.cs", "docs/old.md");
                work["closure"]![0]!["searches"] = new JsonArray(call);
                return work;
            }
        }

        /// <summary>
        /// A builder that cannot put its record right says so by answering it again: its step ends with the record as given,
        /// and the class closure records the problem and fails as it always did, its close-class extending the record.
        /// </summary>
        [Fact]
        public async Task AClosingRecordTheBuilderCannotPutRight_EndsItsStepAsGiven_AndTheClassClosureRecordsTheProblem()
        {
            using var temp = new TempDirectory();
            var built = 0;
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("planner", Completed(Plan(RatePlanned())));
                    agents.Converse = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        if (++built == 1)
                        {
                            BuildTheRate(tree);
                            return [Completed(RateWork("src/Home.cs", "src/Old.cs")), Completed(RateWork("src/Home.cs", "src/Old.cs"))];
                        }

                        return built == 2 ? [Completed(RateWork("src/Home.cs", "src/Old.cs", "docs/old.md"))] : null;
                    };
                },
                closures: true);

            await SeedTheRateAsync(kit);

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            var checks = flow.Steps.Where(step => step.Type == FlowClosureRecords.CheckType).ToList();

            Assert.Equal(
                [(ClassClosureExit.Findings, ClosureProblem), (HarnessExit.Success, "")],
                [.. checks.Select(step => (step.Exit ?? HarnessExit.Success, string.Join(" | ", (step.Output?["problems"] as JsonArray ?? []).Select(problem => problem!.GetValue<string>()))))]);
            Assert.Single(flow.Steps, step => step.Step.EndsWith(".close-class", StringComparison.Ordinal));
            Assert.Equal(2, kit.Agents.Of("implementer").Count);
            Assert.Equal([("implementer", StructuredOutputGate.Correction([ClosureProblem]))], kit.Agents.SentBack);
        }

        /// <summary>
        /// A finding the loop counts - critical, high or medium, in production code or out of it - keeps the loop going
        /// past its three rounds to the further three its blocking holds for; at the sixth, deciding where its review
        /// ended (decideAfter), the configuration accepts the bound - the sixth round's rework never runs - and what the
        /// sixth review found is said in the record and to the scribe, which is told to file it in the run's backlog.
        /// </summary>
        [Fact]
        public async Task ABlockingFindingStandsPastThreeRoundsToSix_ThenTheBoundIsAcceptedByTheConfiguration()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents => agents.Queue(
                    "reviewer-correctness",
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false)))));

            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "backlog.md"), "# Backlog\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "the backlog the run files what it leaves in", Token);

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "backlog=docs/backlog.md");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // Six rounds, the first five reworking their finding; the sixth ended the loop where its review stood - the
            // bound read there, not at the iteration's end - so the sixth rework never ran.
            Assert.Equal(6, kit.Agents.Of("reviewer-correctness").Count);
            Assert.Equal(6, kit.Agents.Of("implementer").Count);

            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            var bound = questions.Questions.Single(question => question.Kind == "loopBound");

            Assert.Contains("6 iterations", bound.ProblemShown!.Happened, StringComparison.Ordinal);
            Assert.Equal(("answered", "accept", "configuration"), (bound.State, bound.Answers.Single().Answer, bound.Answers.Single().By!.Who));

            var fix = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Leftover is not null);

            Assert.Contains("The report ships without its frame", fix.Leftover!.ToJsonString(), StringComparison.Ordinal);
            Assert.Contains("high", fix.Leftover!.ToJsonString(), StringComparison.Ordinal);
            var handoff = kit.Agents.Of("scribe").Single();

            Assert.Contains("The report ships without its frame", handoff.Prompt, StringComparison.Ordinal);
            Assert.Contains("docs/backlog.md", handoff.Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// The scope a review's round runs behind omits the aspects the change has nothing of: their reviewers are skipped
        /// and start no agent, while the aspects it takes in are asked; a reviewer that answers that its aspect does not
        /// apply decides nothing - no finding is gathered, no rework is run.
        /// </summary>
        [Fact]
        public async Task TheScopeTheChangeNames_SkipsTheReviewersItOmits_AndAnAspectThatDoesNotApplyDecidesNothing()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue("review-scope", Completed(Scope(true, true, false, false, true)));
                    agents.Queue("reviewer-tests", Completed(Review()));
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // The omitted aspects started no agent; the taken-in ones ran, tests answering that it found nothing.
            Assert.Empty(kit.Agents.Of("reviewer-types"));
            Assert.Empty(kit.Agents.Of("reviewer-comments"));
            Assert.Single(kit.Agents.Of("reviewer-errors"));
            Assert.Single(kit.Agents.Of("reviewer-tests"));
            Assert.Single(kit.Agents.Of("reviewer-simplicity"));

            // Nothing was found: the item's builder was asked once, for the implement alone.
            Assert.Single(kit.Agents.Of("implementer"));
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);
        }

        /// <summary>
        /// Findings of two aspects reach one rework as one list: the builder's agent is resumed once, on a prompt that
        /// names each finding with the aspect that reported it.
        /// </summary>
        [Fact]
        public async Task FindingsOfTwoAspects_ReachOneReworkAsOneList_EachWithItsAspect()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue("review-scope", Completed(Scope(true, false, true, false, false)));
                    agents.Queue("reviewer-errors", Completed(Review(Finding(aspect: "errors", text: "An error path ships each week of orders twice where the frame is late"))));
                    agents.Queue("reviewer-types", Completed(Review(Finding(aspect: "types", text: "Each week of orders is read as a date and written as a string"))));
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var rework = kit.Agents.Of("implementer")[1];

            Assert.StartsWith("Your work was folded and reviewed, and the review found something.", rework.Prompt, StringComparison.Ordinal);
            Assert.True(rework.Prompt.Contains("An error path ships each week of orders twice where the frame is late", StringComparison.Ordinal), rework.Prompt);
            Assert.Contains("Each week of orders is read as a date and written as a string", rework.Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// A repository's own copy of the pipeline from before a later round told what it reads - no review-delta step, each
        /// aspect behind the scope alone, no step at a commit it told, the prompt without its text - still validates and runs as it did: the scope and
        /// correctness every round, and the aspects the scope names, each over the whole.
        /// </summary>
        [Fact]
        public async Task AnOlderCopyOfThePipeline_WithNoReviewDelta_KeepsItsOwnStepsAndGoesOnWorking()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(temp);
            var pipeline = Path.Combine(kit.Tree.Path, ".harness-config", "workflows", "implementation", "item-pipeline");
            var workflow = Path.Combine(pipeline, "item-pipeline.yml");

            // Its comments aside, which speak of the step and are read by no one.
            var lines = WithoutEntry(File.ReadAllText(workflow).Split('\n'), "- name: review-delta").Where(line => !line.TrimStart().StartsWith('#') && line.Trim() != "commit: '{review-delta.commit}'");
            var text = string.Join('\n', lines)
                .Replace("        dependsOn: [review-delta]\n        when: \"review-delta.first && !(input.oneReview ?? false)\"\n", string.Empty, StringComparison.Ordinal)
                .Replace("[review-delta, review-scope]", "[review-scope]", StringComparison.Ordinal)
                .Replace("            when: \"any(review-delta.aspects, it == 'correctness')\"\n", string.Empty, StringComparison.Ordinal)
                .Replace(" && any(review-delta.aspects, it == 'closure')", string.Empty, StringComparison.Ordinal);

            foreach (var aspect in new[] { "errors", "tests", "types", "comments", "simplicity" })
            {
                text = text.Replace($"any(review-delta.aspects, it == '{aspect}') && (review-scope.{aspect} ?? true)", $"review-scope.{aspect}", StringComparison.Ordinal);
            }

            Assert.DoesNotContain("review-delta", text, StringComparison.Ordinal);
            File.WriteAllText(workflow, text);
            var prompt = Path.Combine(pipeline, "prompts", "review.md");
            File.WriteAllText(prompt, File.ReadAllText(prompt).Replace("{run.toReview}", "Review what is there now.", StringComparison.Ordinal));
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "an older copy of the pipeline", Token);

            kit.Agents.Queue("review-scope", Completed(Scope(true, false, false, false, false)), Completed(Scope(true, false, false, false, false)));
            kit.Agents.Queue("reviewer-correctness", Completed(Review(Finding())), Completed(Review()));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(2, kit.Agents.Of("review-scope").Count);
            Assert.Equal(2, kit.Agents.Of("reviewer-correctness").Count);
            Assert.Equal(2, kit.Agents.Of("reviewer-errors").Count);
        }

        /// <summary>
        /// An aspect's step taken out of the entry changes nothing else: the entry still validates - the run starts - and
        /// its review runs with the aspects the entry holds, the taken-out aspect starting no agent however the scope
        /// reads the change.
        /// </summary>
        [Fact]
        public async Task AnAspectStepTakenOutOfTheEntry_TheEntryStillValidates_AndTheRunGoesWithoutIt()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(temp);

            // The errors reviewer is a step of the item pipeline the entry uses, taken out of the pipeline's own file.
            await EditWorkflowAsync(kit, Path.Combine("item-pipeline", "item-pipeline.yml"), lines => WithoutEntry(lines, "- name: errors"));

            kit.Agents.Queue("review-scope", Completed(Scope(true, false, false, false, false)));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Empty(kit.Agents.Of("reviewer-errors"));
            Assert.Single(kit.Agents.Of("reviewer-correctness"));
            Assert.Single(kit.Agents.Of("implementer"));
        }

        /// <summary>
        /// What the item's builder says only a person can give is put to the person before anything of the item is tested
        /// or folded, with the advisor's recommendation: answered continue, the person's words go back to the builder as
        /// its unblock prompt's answer; answered skip, the item is left out of the run, its agent dropped with its
        /// uncommitted work and its folder folded by no one.
        /// </summary>
        [Fact]
        public async Task ABlockedItem_IsPutToThePerson_ItsUnblockCarryingThePersonsText_OrItsWorkDropped()
        {
            using var held = new TempDirectory();
            var kit = await PrepareAsync(
                held,
                agents => agents.Queue("implementer", Completed(Implement(blocked: [Blocked()])), Completed(Implement())));

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.Contains("item-blocked", asked.RaisedBy?.Step, StringComparison.Ordinal);
            Assert.Equal(["continue", "skip", "plan", "abort", "idea"], asked.Options.Select(option => option.Answer));
            Assert.Contains("The report frame", asked.ProblemShown!.Happened, StringComparison.Ordinal);
            Assert.Equal(("given", "advisor"), (asked.Recommendation!.State, asked.Recommendation!.By));

            var end = await AnswerAsync(kit, "continue", "Write the report without its frame; the frame waits.");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The person's words went back to the builder, as the answer its unblock prompt reads.
            var unblock = kit.Agents.Of("implementer")[1];

            Assert.StartsWith("A person has answered what your last report said you could not do.", unblock.Prompt, StringComparison.Ordinal);
            Assert.Contains("Write the report without its frame; the frame waits.", unblock.Prompt, StringComparison.Ordinal);

            // Answered skip, the item is left out: its agent is dropped with its uncommitted work, nothing of it is folded or committed.
            using var dropped = new TempDirectory();
            var other = await PrepareAsync(dropped, agents => agents.Queue("implementer", Completed(Implement(blocked: [Blocked()]))));

            var waiting = await StartAsync(other, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, waiting.ExitCode);

            var skipped = await AnswerAsync(other, "skip");

            Assert.True(HarnessExit.Success == skipped.ExitCode, $"{skipped.Message} | {string.Join(" | ", skipped.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), other.Harness.OrchestrationStore.ReadSpeltFlow(other.RunOf())!.Status);

            var fold = other.Harness.OrchestrationStore.ReadSpeltFlow(other.RunOf())!.Steps;

            // The item's use ended done on its one visit, the skip no failure of it: what its review loop left is empty,
            // for no loop ran, and nothing was taken to the recovery.
            var item = fold.Single(step => step.Instance == "rounds#1.items[0]");

            Assert.Equal((nameof(FlowInstanceState.Done), "[]"), (item.State, item.Output?["leftover"]?.ToJsonString()));
            Assert.Empty(other.Agents.Of("diagnostician"));

            // Nothing of the item was folded, and its agent was released by no one: only the drop took it.
            Assert.DoesNotContain(fold, step => step.Step.EndsWith(".fold", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
            Assert.DoesNotContain(fold, step => step.Step.EndsWith(".release", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
            var drop = other.Steps.Of("delete-agent").Single(run => run.Instance.EndsWith(".drop", StringComparison.Ordinal));

            Assert.Contains(".drop", drop.Instance, StringComparison.Ordinal);
        }

        /// <summary>
        /// The steps whose prompts read the history with git_history - the review's scope, a reviewer and the round's
        /// self-audit - read the main tree's history as their own tree holds it, the main tree's HEAD as the step started,
        /// as their prompts say: each in a tree of its own, its git_history call - on the step's own ground and workspace,
        /// as its client opens the tool runtime - shows the item's work folded and committed in the main tree, its diff from
        /// the run's start commit to HEAD and its log from that commit headed by the main tree's HEAD as the step started,
        /// with the item's checkpoint among it - and none of a commit the main tree moved on to after the step started.
        /// </summary>
        [Fact]
        public async Task TheReviewAndTheSelfAudit_ReadTheHistoryFromTheMainTreesRepository_WhereverTheStepStands()
        {
            using var temp = new TempDirectory();
            using var calls = new TempDirectory();
            MachineHold itemFold = null!;
            var kit = await PrepareAsync(
                temp,
                commits: true,
                machine: steps => itemFold = steps.Hold("fold", run => run.Spelling == "rounds#1.items[0].fold"));
            var read = new System.Collections.Concurrent.ConcurrentQueue<(string Definition, string Working, string Head, string Moved, DssHarness.Core.Agents.Runtime.AgentToolCallResult Diff, DssHarness.Core.Agents.Runtime.AgentToolCallResult Log)>();
            var opened = 0;

            // Each step that reads the history, as it works: the main tree moved on by a commit of its own once the step has
            // started - under the main tree's lock, so no write of the engine's comes between, and moved back after - and the
            // step's call answered meanwhile by the runtime its client opens over its own ground and workspace.
            kit.Agents.Events = async (step, _) =>
            {
                if (step.AgentDefinition is not ("review-scope" or "reviewer-correctness" or "auditor") || step.Ground is not { } ground)
                {
                    return;
                }

                var start = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(instance => instance.Instance == "orient").Output!["startCommit"]!.GetValue<string>();
                var records = Directory.CreateDirectory(Path.Combine(calls.Path, $"{step.AgentDefinition}-{Interlocked.Increment(ref opened)}")).FullName;

                using (await MainTreeWriteLock.HoldAsync(kit.Tree.Path, Token))
                {
                    var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Tree.Path, "HEAD", Token))!;

                    await kit.Harness.RunGitAsync(kit.Tree.Path, ["commit", "--quiet", "--allow-empty", "-m", "The main tree moved on"], Token);

                    var moved = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Tree.Path, "HEAD", Token))!;

                    try
                    {
                        var (diff, log) = await HistoryAsync(kit, step, ground, records, start);

                        read.Enqueue((step.AgentDefinition!, ground.WorkingDirectory, head, moved, diff, log));
                    }
                    finally
                    {
                        await kit.Harness.RunGitAsync(kit.Tree.Path, ["reset", "--quiet", "--soft", head], Token);
                    }
                }
            };

            var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
            var running = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            // The item's fold, held: what it writes is the item's work in the main tree, which the checkpoint after it commits.
            await WhenAsync(() => kit.Steps.Of("fold").Any(fold => fold.Instance == "rounds#1.items[0].fold"), () => $"the run never reached its item's fold | {Shown(kit)}");

            var entry = await ledger.IntendAsync(
                kit.RunOf(),
                kit.Tree.Path,
                SpeltRun.IdOf(kit.RunOf(), "rounds#1.items[0].fold"),
                attempt: 1,
                "fold",
                "a1",
                new AgentPlanned([], [], [], [], null) { Written = ["src/one/one.cs"] },
                FlowOwnChanges.None,
                SpeltRun.IdsOf(kit.RunOf()),
                Token);
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "one", "one.cs"), "the item's folded work\n");
            await OrchestrationKit.WrittenAsync(ledger, kit.RunOf(), kit.Tree.Path, entry);
            ledger.Settle(kit.RunOf(), entry, 0);
            itemFold.Open();

            var end = await running;

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");

            foreach (var definition in new[] { "review-scope", "reviewer-correctness", "auditor" })
            {
                var reads = read.Where(one => one.Definition == definition).ToList();

                Assert.NotEmpty(reads);

                foreach (var (_, working, head, moved, diff, log) in reads)
                {
                    // The step stands in a tree of its own, never the main checkout - and its history is the main tree's, as
                    // its tree holds it: the main tree's HEAD as the step started, never the commit it moved on to.
                    Assert.NotEqual(Path.GetFullPath(kit.Tree.Path), Path.GetFullPath(working));
                    Assert.NotEqual(head, moved);
                    Assert.True(diff.Ok, $"{definition}: {diff.Text}");
                    Assert.Contains("+the item's folded work", diff.Text, StringComparison.Ordinal);
                    Assert.True(log.Ok, $"{definition}: {log.Text}");

                    var commits = log.Text.Split('\n');

                    Assert.StartsWith(head[..12], commits[0], StringComparison.Ordinal);
                    Assert.DoesNotContain(commits, commit => commit.StartsWith(moved[..12], StringComparison.Ordinal));
                    Assert.Contains(commits, commit => commit.EndsWith("\tThe report", StringComparison.Ordinal));
                }
            }
        }

        /// <summary>
        /// What <paramref name="step"/>'s git_history answers, opened as its client opens the tool runtime - over the step's
        /// own <paramref name="ground"/> and workspace, its calls kept in <paramref name="records"/>: the diff of the item's
        /// file from <paramref name="start"/> to HEAD, and the log from <paramref name="start"/>.
        /// </summary>
        private static async Task<(DssHarness.Core.Agents.Runtime.AgentToolCallResult Diff, DssHarness.Core.Agents.Runtime.AgentToolCallResult Log)> HistoryAsync(
            Kit kit,
            AgentStepRequest step,
            DssHarness.Core.Agents.Policy.AgentPolicyGround ground,
            string records,
            string start)
        {
            using var fetch = new DssHarness.Core.Web.HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic);
            var host = new DssHarness.Core.Agents.Runtime.AgentToolHost(
                kit.Harness.FileSystem,
                kit.Harness.Platform,
                kit.Harness.GitClient,
                new DssHarness.Core.Execution.PhaseRunner(kit.Harness.ProcessRunner, kit.Harness.FileSystem, kit.Harness.Output),
                kit.Harness.ChildSessions,
                fetch,
                new RunningToolDouble("1.2.3"),
                TimeProvider.System);
            using var runtime = host.Open(AgentRuns.Of(records, ground.WorkingDirectory, ground: ground) with { Workspace = step.Workspace }, new RecordedEvents());
            const string Tool = DssHarness.Core.Agents.Runtime.AgentTools.GitHistory;

            var diff = await runtime.RunAsync(
                new DssHarness.Core.Agents.Runtime.AgentToolCallRequest("diff", Tool, new JsonObject { ["op"] = "diff", ["from"] = new JsonObject { ["id"] = start }, ["to"] = new JsonObject { ["ref"] = "HEAD" }, ["paths"] = new JsonArray("src/one/one.cs") }.ToJsonString()),
                Token);
            var log = await runtime.RunAsync(
                new DssHarness.Core.Agents.Runtime.AgentToolCallRequest("log", Tool, new JsonObject { ["op"] = "log", ["from"] = new JsonObject { ["id"] = start } }.ToJsonString()),
                Token);

            return (diff, log);
        }
    }

    /// <summary>The recovery and the verify loop: handlers, menders, remedies built as items are, and a red baseline told to each who judges a red test. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class RecoveryAndVerify
    {
        /// <summary>
        /// Under affectedFrom named, each work item is tested on the units its plan names with those its builder's answer
        /// adds, alone, kept under its name in the run's record of affected tests; an item that names none runs no test -
        /// its verify skipped, saying the reason - and its review is asked to judge the reason. The round's gate runs what
        /// every item built in the run kept, leg by leg, each unit once, where the run's input finalTests is affected, its
        /// default, and every test where it is all.
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData("all")]
        public async Task EachItem_IsTestedOnItsOwnUnits_ANoTestsItemOnNone_AndTheGateOnTheirUnion_OrOnEveryTest(string? finalTests)
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One(tests: ["ReportTests"]), One("notes", "docs/notes/**", noTests: "it carries the report's notes, which no test reads"))));
                    agents.Answer = step => step.AgentDefinition == "implementer" && step.Prompt.Contains("src/one/**", StringComparison.Ordinal)
                        ? Completed(Implement(tests: ["FrameTests", "ReportTests"]))
                        : null;
                });

            var end = finalTests is null
                ? await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=named")
                : await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=named", $"finalTests={finalTests}");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {Shown(kit)}");

            // The first item ran its own units and its builder's, each once; the notes item ran none.
            var tests = kit.Steps.Of("test");
            var verify = Assert.Single(tests, run => run.Step.Name == "verify");
            // The plan's names and the builder's are an agent's: handed as names to find in each leg's listing, never as a filter.
            Assert.Equal(["ReportTests", "FrameTests"], verify.Names);
            Assert.Null(verify.Step.Filter);
            Assert.Equal("one", verify.Step.Affected);

            var notes = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Step.EndsWith(".verify", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Skipped));
            Assert.Equal("its filter names no test: it carries the report's notes, which no test reads", notes.SkippedBecause);

            // Its review is asked to judge the reason, and its scope to keep the review of tests.
            Assert.Contains(kit.Agents.Of("reviewer-correctness"), step => step.Prompt.Contains("the reason the item gives: it carries the report's notes, which no test reads", StringComparison.Ordinal));
            Assert.Contains(kit.Agents.Of("review-scope"), step => step.Prompt.Contains("the reason it gives, which the review of tests judges: it carries the report's notes, which no test reads", StringComparison.Ordinal));

            // The run's record holds each item's units under its name.
            Assert.Equal(
                ["notes: ", "one: ReportTests, FrameTests"],
                kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries.Select(entry => $"{entry.Key}: {string.Join(", ", entry.Units)}").Order(StringComparer.Ordinal));

            // The gate ran what every built item kept, given no filter of its own - or every test, where the run asked for all.
            var gate = Assert.Single(tests, run => run.Step.Name == "gate");

            Assert.Null(gate.Step.Filter);

            if (finalTests is null)
            {
                Assert.Equal(["ReportTests", "FrameTests"], gate.Together!.Of("local").Named);
                Assert.Empty(gate.Together.Of("local").Units);
            }
            else
            {
                Assert.Null(gate.Together);
            }
        }

        /// <summary>
        /// Under affectedFrom named, a unit the builder's rework adds is tested where the rework is: the reverify after it runs the item's units with
        /// every unit its builder's newest answer names - the rework's, which goes on with the implement step's work from
        /// inside the review loop, read as that step's latest - and the run's record and the gate keep it as well, where a
        /// read of the implement step's own first answer would have left it out of all three.
        /// </summary>
        [Fact]
        public async Task AUnitTheReworkAdds_IsRunByTheReverifyAfterIt_AndKeptForTheGate()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One(tests: ["ReportTests"]))));
                    agents.Queue("implementer", Completed(Implement(tests: ["ReportTests"])), Completed(Implement(tests: ["ReportTests", "FrameTests"])));
                    agents.Queue("reviewer-correctness", Completed(Review(Finding())), Completed(Review()));
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=named");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {Shown(kit)}");

            var tests = kit.Steps.Of("test");

            Assert.Equal(["ReportTests"], Assert.Single(tests, run => run.Step.Name == "verify").Names);
            Assert.Equal(["ReportTests", "FrameTests"], Assert.Single(tests, run => run.Step.Name == "reverify").Names);
            Assert.Equal(
                ["one: ReportTests, FrameTests"],
                kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries.Select(entry => $"{entry.Key}: {string.Join(", ", entry.Units)}"));
            Assert.Equal(["ReportTests", "FrameTests"], Assert.Single(tests, run => run.Step.Name == "gate").Together!.Of("local").Named);
        }

        /// <summary>
        /// Under affectedFrom named, a round whose work items all name no test runs none, before its work is built or at its gate: the baseline and
        /// the gate end skipped, each saying its shipped reason, their runner never asked - and the round goes on as one
        /// whose gate held: the mutation sweep runs, its when
        /// reading a skipped gate's missing passed as no failure (gate.passed ?? true), the self-audit runs, and the run
        /// ends done.
        /// </summary>
        [Fact]
        public async Task ARoundWhoseItemsAllNameNoTest_SkipsItsGate_AndGoesOnThroughTheSweepToItsEnd()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true, Mutations: true),
                script: agents => agents.Queue(
                    "planner",
                    Completed(Plan(One(noTests: "it writes the report's prose, which no test reads"), One("notes", "docs/notes/**", noTests: "it carries the report's notes, which no test reads")))));

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=named");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // No test ran - neither the baseline, which has no unit to run, nor an item's verify nor the gate - and each
            // item kept no unit under its name.
            Assert.Empty(kit.Steps.Of("test"));
            Assert.Equal(
                ["notes: ", "one: "],
                kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries.Select(entry => $"{entry.Key}: {string.Join(", ", entry.Units)}").Order(StringComparer.Ordinal));

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;

            Assert.Equal(
                [
                    ("baseline", nameof(FlowInstanceState.Skipped), "its filter names no test: the plan names no test that is there before its work is built"),
                    ("rounds.gate", nameof(FlowInstanceState.Skipped), "the run's work items kept no test: no work item built in this run kept a test its change affects"),
                ],
                flow.Where(step => step.Step is "baseline" or "rounds.gate").Select(step => (step.Step, step.State, step.SkippedBecause ?? string.Empty)).Order());

            // The round went on past it, as past a gate that held: the round's sweep and the self-audit ran - beside the
            // items' own sweeps, each on the commit its fold landed as.
            Assert.Equal(
                ["rounds#1.items[0].item-arms", "rounds#1.items[1].item-arms", "rounds#1.mutations"],
                kit.Steps.Of("check-mutations").Select(run => run.Instance).Order(StringComparer.Ordinal));
            Assert.Equal(
                [("rounds.mutations", nameof(FlowInstanceState.Done)), ("rounds.self-audit", nameof(FlowInstanceState.Done))],
                [.. flow.Where(step => step.Step is "rounds.mutations" or "rounds.self-audit").Select(step => (step.Step, step.State)).OrderBy(step => step.Step, StringComparer.Ordinal)]);
        }

        /// <summary>
        /// A remedy runs both - what its changes affect, and the units its diagnosis names for it, handed its test step as
        /// named for it - and keeps what it chooses under itself, as it began: so two remedies of one diagnosis keep theirs
        /// side by side, and the round's item, the run's affectedFrom named, keeps its own under its name beside them; none
        /// replaces another. The gate gives every leg every unit named, and runs whole a leg a remedy owes a choice on - its
        /// test runner here answers none.
        /// </summary>
        [Fact]
        public async Task EachRemedy_KeepsItsUnitsUnderAKeyOfItsOwn_BesideTheRoundsItem()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents => agents.Queue(
                    "diagnostician",
                    Completed(Diagnosis(
                        course: "fix",
                        items: [Remedy("frame", "src/frame/**", tests: "FrameTests"), Remedy("name", "src/name/**", tests: "NameTests")],
                        summary: "The build is red: the tool names a type that is gone"))),
                machine: steps => steps.Queue("build", MachineSteps.Red(HarnessExit.CommandFailed, "the build is red: Tool.Frame is not defined")));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=named");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var entries = kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries;

            // Each remedy's verify was handed its units named for it beside its changes; its test runner here answers no
            // choice, so what each keeps is what its step kept as it began - under the remedy, owed on every leg.
            Assert.Equal(
                ["one: ReportTests", "recover.remedies[0]: , owed", "recover.remedies[1]: , owed"],
                entries.Select(entry => $"{entry.Name ?? entry.Key}: {string.Join(", ", entry.Units.Concat(entry.Named.Select(named => $"{named.Unit} by {named.By}")))}{(entry.Legs is [] ? ", owed" : string.Empty)}").Order(StringComparer.Ordinal));
            Assert.Equal(
                [("FrameTests", AffectedNamers.Plan), ("NameTests", AffectedNamers.Plan)],
                kit.Steps.Of("test").Where(run => run.Instance.StartsWith("recover.remedies[", StringComparison.Ordinal)).SelectMany(run => run.Named).Select(named => (named.Unit, named.By)).Distinct().Order());

            var gate = Assert.Single(kit.Steps.Of("test"), run => run.Step.Name == "gate").Together!.Of("local");

            Assert.Empty(gate.Units);
            Assert.Equal(
                string.Join("; ", entries.Where(entry => entry.Legs is []).Select(entry => $"{entry.Said} kept no choice of units on the leg, so what it needs there is not known")),
                gate.WholeBecause);
        }

        /// <summary>
        /// By default each work item is tested on what its own changes affect: its verify asks, handed no filter and no unit
        /// named for it, and what each leg chose is kept under the item; an item whose changes reach no test and leave none
        /// in doubt ends its verify skipped with the engine's sentence and its noTests, and its review is told which change
        /// reached no test and what it reached; a test a review's finding names is kept for the item, run by its reverify
        /// beside what its changes affect, and given every leg at the gate, which runs what every item kept, leg by leg.
        /// </summary>
        [Fact]
        public async Task ByDefault_EachItemRunsWhatItsChangesAffect_ATestAReviewNamesRunsInItsReverifyAndAtTheGate()
        {
            using var temp = new TempDirectory();
            var notesChange = new AffectedUntested(new ChangeAsked("docs/notes/a.md"), [new AffectedStep("markdown:docs/notes/a.md", "a.md", "was changed")]);
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One(tests: ["ReportTests"]), One("notes", "docs/notes/**", noTests: "it carries the report's notes, which no test reads"))));
                    agents.Answer = step => step.AgentDefinition == "reviewer-correctness" && step.Prompt.Contains("src/one/**", StringComparison.Ordinal)
                        ? Completed(step.Prompt.Contains("This is round 1 of the review", StringComparison.Ordinal) ? Review(Finding(tests: ["FrameTests"])) : Review())
                        : null;
                },
                machine: steps => steps.Answer = run =>
                {
                    if (run.Step is not { Type: "test", FiltersByChanges: true })
                    {
                        return null;
                    }

                    // The ask as a test step's runner answers it: the notes reach no test; the report's changes reach
                    // ReportTests on the one leg, and each unit named for the item runs beside them.
                    var item = run.Ids.ItemOrNone(run.Instance)!;
                    var entry = new FlowAffectedTests(item, [], run.Instance, default) { Item = item, Name = run.Step.Affected, Named = run.Named };

                    return run.Step.Affected == "notes"
                        ? FlowStepResult.SkippedFor(FlowStepResult.NoTestsReason(AffectedAsk.SelectsNone, run.Step.NoTests), entry with { Untested = [notesChange] })
                        : MachineSteps.Green() with
                        {
                            Affected = entry with
                            {
                                Legs = [new AffectedLeg("local", 4, [new AffectedUnit("ReportTests", AffectedSources.Changes, [], [], []), .. run.Named.Select(named => new AffectedUnit(named.Unit, AffectedSources.Named, [], [], []))], [], Whole: false)],
                            },
                        };
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {Shown(kit)}");

            // Each item's verify asked, given no filter and nothing named: under changes a plan's tests run in the baseline.
            var tests = kit.Steps.Of("test");
            var verifies = tests.Where(run => run.Step.Name == "verify").ToList();

            Assert.Equal(2, verifies.Count);
            Assert.All(verifies, verify => Assert.Equal((WorkflowStep.FilterFromChanges, (FlowList?)null, 0), (verify.Step.FilterFrom, verify.Step.Filter, verify.Named.Count)));

            var notes = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Step.EndsWith(".verify", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Skipped));
            Assert.Equal("the changes reach no test, and no unit is named for them: it carries the report's notes, which no test reads", notes.SkippedBecause);

            // The notes' review is told the change that reached no test, and what it reached.
            Assert.Contains(
                kit.Agents.Of("review-scope"),
                step => step.Prompt.Contains("work item 'notes' (rounds#1.items[1]): no leg owes it a choice: its changes reach no test; docs/notes/a.md reaches no test: it reached a.md", StringComparison.Ordinal));

            // The review's test ran in the reverify beside what the changes affect, named by a check.
            var reverify = Assert.Single(tests, run => run.Step.Name == "reverify");

            Assert.Equal([new AffectedNamed("FrameTests", AffectedNamers.Review)], reverify.Named);

            var entries = kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries;

            Assert.Equal(
                [
                    "notes: legs none, untested docs/notes/a.md",
                    "one: legs local ReportTests FrameTests, named FrameTests by review",
                ],
                entries.Select(entry => $"{entry.Name}: legs {(entry.Legs is { } legs ? string.Join("; ", legs.Select(leg => $"{leg.Leg} {string.Join(" ", leg.Names)}")) : "none")}"
                    + string.Concat(entry.Named.Select(named => $", named {named.Unit} by {named.By}"))
                    + string.Concat(entry.Untested.Select(untested => $", untested {untested.Change.Path}"))).Order(StringComparer.Ordinal));

            // The gate ran what the items kept, leg by leg: what the changes chose, and apart from it the check's unit, given
            // every leg as a name.
            var gate = Assert.Single(tests, run => run.Step.Name == "gate");

            Assert.Equal((WorkflowStep.FilterFromItems, (FlowList?)null), (gate.Step.FilterFrom, gate.Step.Filter));
            Assert.Equal(["ReportTests"], gate.Together!.Of("local").Units);
            Assert.Equal(["FrameTests"], gate.Together.Of("local").Named);
        }

        /// <summary>
        /// The item's handlers: a test that ends red goes to the item's builder on its mend prompt, and the test runs
        /// again; a fold refused for a path its within leaves out is answered fail by its own configuration and goes to
        /// the builder's reconciler - the agent caught up with the tree, then settled on its reconcile prompt - before
        /// the fold runs again; a registry finding after the fold goes to the builder on its anchors prompt, and the
        /// checks run again. All in one item, to its end.
        /// </summary>
        [Fact]
        public async Task TheHandlers_TakeARedTestToTheMender_AFoldRefusedOutsideToTheReconciler_ARegistryFindingToTheCiter()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true, Anchors: true),
                script: agents => agents.Queue("implementer", Completed(Implement()), Completed(Implement()), Completed(Implement()), Completed(Implement())),
                machine: steps =>
                {
                    steps.Queue("test", MachineSteps.Green(), MachineSteps.Red(HarnessExit.CommandFailed, "the item's tests are red"));
                    steps.Queue(
                        "fold",
                        FlowStepResult.Standing(new FlowDryRun(RequestStanding.Sound, [], [], [], "the fold's plan") { Outside = ["docs/late.md"], Agent = "a1" }));
                    steps.Queue(
                        "anchor-citations",
                        new FlowStepResult { Asked = null, Passed = true, Red = true, Exit = DssHarness.Core.Anchors.AnchorExit.Findings, Output = new JsonObject { ["passed"] = false, ["findings"] = new JsonArray("src/one/one.cs:1: `DS-1` resolves to no row") } });
                });

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var builder = kit.Agents.Of("implementer");

            // The red test went to the mender, and the test ran again - and again after each handler sent the run back to
            // the item's block, green every time.
            var verify = flow.Where(step => step.Step.EndsWith(".verify", StringComparison.Ordinal)).ToList();

            Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.CommandFailed, "mend"), (verify[0].State, verify[0].Exit, verify[0].HandledBy));
            Assert.All(verify.Skip(1), run => Assert.Equal(nameof(FlowInstanceState.Done), run.State));
            Assert.StartsWith("The engine built your work and ran its tests, and the result is red.", builder[1].Prompt, StringComparison.Ordinal);

            // The refused fold went to the reconciler - caught up with the tree, then settled - and the fold ran again,
            // folding at last.
            var folds = flow.Where(step => step.Step.EndsWith(".fold", StringComparison.Ordinal)).ToList();

            Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.Refused, "foldOutside", "reconcile"), (folds[0].State, folds[0].Exit, folds[0].EndedByQuestion, folds[0].HandledBy));
            Assert.Equal(nameof(FlowInstanceState.Done), folds[^1].State);
            Assert.Contains(flow, step => step.Step.EndsWith(".catch-up", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
            Assert.StartsWith("The engine tried to fold your work into the main tree, and the fold was refused.", builder[2].Prompt, StringComparison.Ordinal);

            // The registry finding after the fold went to the citer, and the checks ran again, clean at last.
            var checks = flow.Where(step => step.Step.EndsWith(".fold-checks", StringComparison.Ordinal) && step.Group).ToList();

            Assert.Equal((nameof(FlowInstanceState.Failed), DssHarness.Core.Anchors.AnchorExit.Findings, "cite"), (checks[0].State, checks[0].Exit, checks[0].HandledBy));
            Assert.Equal(nameof(FlowInstanceState.Done), checks[^1].State);
            Assert.StartsWith("Your work was folded, and the checks of the issues the repository keeps for later found something wrong with it.", builder[3].Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// The recovery of a red check of the pull request: the diagnostician reads the failure, a course only a person
        /// can lift is put to the person with the choices and the advisor's recommendation, and the person's words are
        /// turned into the diagnosis the run acts on - its remedies built, tested, folded, committed and reviewed as work
        /// items are, what their builders cannot do put to the person as an item's is; the fix is published, and the
        /// step that failed runs again.
        /// </summary>
        [Fact]
        public async Task TheRecovery_OfARedCheckOfThePullRequest_PutsDirectionToThePerson_Redirects_BuildsItsRemediesAsItemsAre_Publishes_AndRunsTheStepAgain()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Remote: true, Ci: true),
                script: agents =>
                {
                    agents.Queue(
                        "implementer",
                        Completed(Implement()),
                        Completed(Implement(blocked: [Blocked()])),
                        Completed(Implement(blocked: [Blocked()])),
                        Completed(Implement()));
                    agents.Queue(
                        "diagnostician",
                        Completed(Diagnosis(course: "person", choices: [Choice("Fix the workflow's file", "the run builds the fix and the check runs again")])),
                        Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**"), Remedy("name", "src/name/**")])));
                },
                machine: steps => steps.Queue(
                    "ci-wait",
                    FlowStepResult.Ended(
                        passed: false,
                        DssHarness.Core.Ci.CiExit.LegRed,
                        "build-reports red on sha-pushed",
                        new JsonObject { ["passed"] = false, ["commit"] = "sha-pushed", ["checks"] = new JsonArray(), ["red"] = new JsonArray(new JsonObject { ["name"] = "build-reports", ["state"] = "red", ["conclusion"] = "failure", ["url"] = "https://forge/checks/1" }), ["pending"] = new JsonArray(), ["unsettled"] = new JsonArray() })));

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            var direction = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.True(direction.RaisedBy?.Step?.Contains("direction", StringComparison.Ordinal) == true, Shown(kit));
            Assert.Equal(["retry", "continue", "plan", "abort", "idea"], direction.Options.Select(option => option.Answer));
            Assert.Contains("The check reads a job the workflow no longer runs", direction.ProblemShown!.Happened, StringComparison.Ordinal);
            Assert.Contains("The choices:\n1. choice: Fix the workflow's file\n   leadsTo: the run builds the fix and the check runs again\nAnswer retry", direction.ProblemShown!.Happened, StringComparison.Ordinal);
            Assert.Equal(("given", "advisor"), (direction.Recommendation!.State, direction.Recommendation!.By));

            // The diagnostician read the failure of the step that failed.
            Assert.StartsWith("A step of this run failed, and nothing in the flow took the failure.", kit.Agents.Of("diagnostician")[0].Prompt, StringComparison.Ordinal);
            Assert.Contains("checks", kit.Agents.Of("diagnostician")[0].Prompt, StringComparison.Ordinal);

            // The person's words are turned into the diagnosis the run acts on, and its remedies are built - what their
            // builders cannot do put to the person as an item's is, each as its builder reports it: the first left out,
            // the second gone on with.
            var answering = await AnswerAsync(kit, "continue", "Fix the workflow file; the job name changed.");

            Assert.StartsWith("The person you asked has answered, with what the run is to do", kit.Agents.Of("diagnostician")[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("Fix the workflow file; the job name changed.", kit.Agents.Of("diagnostician")[1].Prompt, StringComparison.Ordinal);
            Assert.StartsWith("Build this work item. It puts right a failure of this run", kit.Agents.Of("implementer")[1].Prompt, StringComparison.Ordinal);

            CommandOutcome end = answering;

            while (kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open.Any(question => question.RaisedBy?.Step?.Contains("item-blocked", StringComparison.Ordinal) == true))
            {
                foreach (var waiting in kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open.Where(question => question.RaisedBy?.Step?.Contains("item-blocked", StringComparison.Ordinal) == true).ToList())
                {
                    end = waiting.RaisedBy?.Step?.Contains("items#1", StringComparison.Ordinal) == true
                        ? await AnswerOneAsync(kit, waiting.Id, "skip")
                        : await AnswerOneAsync(kit, waiting.Id, "continue", "Take the name from the workflow own file.");
                }
            }

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The remedy that went on was unblocked with the person's words, and reviewed as work items are.
            Assert.StartsWith("A person has answered what your last report said you could not do.", kit.Agents.Of("implementer")[^1].Prompt, StringComparison.Ordinal);
            Assert.Contains("Take the name from the workflow own file.", kit.Agents.Of("implementer")[^1].Prompt, StringComparison.Ordinal);
            Assert.Contains(kit.Agents.Of("reviewer-correctness"), step => step.Prompt.Contains("Name the job the workflow runs", StringComparison.Ordinal));

            // The fix was published, and the step that failed ran again, green.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var checks = flow.Where(step => step.Step == "checks" || step.Step.EndsWith(".checks", StringComparison.Ordinal)).ToList();

            Assert.Equal(2, checks.Count);
            Assert.Equal(nameof(FlowInstanceState.Failed), checks[0].State);
            Assert.Equal(nameof(FlowInstanceState.Done), checks[1].State);
            Assert.Contains(flow, step => step.Step == "publish" || step.Step.EndsWith(".publish", StringComparison.Ordinal));
            Assert.Equal(nameof(FlowInstanceState.Done), flow.Single(step => step.Step == "publish" || step.Step.EndsWith(".publish", StringComparison.Ordinal)).State);
        }

        /// <summary>
        /// A failure that comes before anything is planned is put right as one after it is: the build fails red at the head
        /// of the run - before the intake, before the planning - the diagnosis says fix, and its remedy is built through the
        /// item pipeline as a work item is, on the remedy prompt, folded, committed and reviewed, though the run has no plan
        /// yet: the recovery's use hands the pipeline nothing of a plan, for its remedy reads the diagnosis and never the
        /// plan, which may not exist. The build then runs again, green, and the run goes on to its end.
        /// </summary>
        [Fact]
        public async Task ABuildRedBeforeAnythingIsPlanned_IsPutRightByARemedyBuiltAsAnItemIs_AndTheBuildRunsAgain()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents => agents.Queue(
                    "diagnostician",
                    Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**")], summary: "The build is red: the tool names a type that is gone"))),
                machine: steps => steps.Queue("build", MachineSteps.Red(HarnessExit.CommandFailed, "the build is red: Tool.Frame is not defined")));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            // The diagnosis was asked before the planner was: the recovery ran with no plan in the run.
            var asked = kit.Agents.Asked.Select(step => step.AgentDefinition).ToList();

            Assert.True(asked.IndexOf("diagnostician") < asked.IndexOf("planner"), string.Join(", ", asked));

            // The remedy was built on the remedy prompt, before the round's item was built on the implement prompt.
            var builders = kit.Agents.Of("implementer");

            Assert.Equal(2, builders.Count);
            Assert.StartsWith("Build this work item. It puts right a failure of this run", builders[0].Prompt, StringComparison.Ordinal);
            Assert.Contains("The build is red: the tool names a type that is gone", builders[0].Prompt, StringComparison.Ordinal);
            Assert.StartsWith("Build this work item.\n\n## The item", builders[1].Prompt, StringComparison.Ordinal);

            // The remedy was folded, committed and reviewed as a work item is, and the build ran again, green.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;

            Assert.Equal(
                [("recover.remedies.checkpoint", nameof(FlowInstanceState.Done)), ("recover.remedies.fix.review.correctness", nameof(FlowInstanceState.Done)), ("recover.remedies.fold", nameof(FlowInstanceState.Done))],
                [.. flow.Where(step => step.Step is "recover.remedies.fold" or "recover.remedies.checkpoint" or "recover.remedies.fix.review.correctness").Select(step => (step.Step, step.State)).OrderBy(step => step.Step, StringComparer.Ordinal)]);
            Assert.Equal(
                [("build", nameof(FlowInstanceState.Failed)), ("build+2", nameof(FlowInstanceState.Done))],
                [.. flow.Where(step => step.Step == "build").Select(step => (step.Instance, step.State)).OrderBy(step => step.Instance, StringComparer.Ordinal)]);
        }

        /// <summary>
        /// The small fix of an older issue no step waits for, made by the agent that triaged it, always finds a seat in the shipped flow, at its
        /// shipped limit of open agents and at one: each agent the run holds as the issue is met - the item's, met by its builder or a reviewer, or
        /// the scribe's at the run's end - is deleted by steps that wait for no issue, so the fix takes the seat after it. Red where such a deletion
        /// comes to stand behind a step that takes the run's issues or sends the work on.
        /// </summary>
        /// <param name="reporter">Who meets the issue.</param>
        /// <param name="seats">The run's maxOpenAgents.</param>
        [Theory]
        [InlineData("implementer", 4)]
        [InlineData("implementer", 1)]
        [InlineData("reviewer-correctness", 4)]
        [InlineData("reviewer-correctness", 1)]
        [InlineData("scribe", 4)]
        [InlineData("scribe", 1)]
        public async Task TheFixOfAnOlderIssueNoStepWaitsFor_FindsASeat_BesideEachAgentTheRunHolds(string reporter, int seats)
        {
            const string Hole = "The frame is decided twice in the parser";

            using var temp = new TempDirectory();
            var met = reporter switch { "implementer" => Implement(), "scribe" => Scribe(), _ => Review() };
            met["preExisting"] = new JsonArray(new JsonObject
            {
                ["title"] = Hole,
                ["description"] = "what it is",
                ["where"] = new JsonArray("src/parser/parser.cs"),
                ["evidence"] = "read the file and saw it",
                ["blocks"] = false,
            });
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Answer = MendsTheSmall;
                    agents.Queue(reporter, Completed(met));
                    agents.Queue("pre-existing-triage", Completed(new JsonObject
                    {
                        ["course"] = "fix",
                        ["title"] = Hole,
                        ["description"] = "Two methods decide where a frame ends, and one is wrong at the last line.",
                        ["where"] = new JsonArray("src/parser/parser.cs"),
                        ["proof"] = new JsonObject
                        {
                            ["call"] = new JsonObject { ["call"] = 1, ["tool"] = "read_file", ["asked"] = "src/parser/parser.cs", ["found"] = "the file" },
                            ["shows"] = "the frame, twice",
                        },
                        ["solution"] = "Decide it in one method that both call.",
                        ["kind"] = OnePlace("src/parser/parser.cs"),
                        ["size"] = new JsonObject { ["files"] = new JsonArray("src/parser/parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray(), ["judged"] = "small", ["why"] = "one line of one file, and its cause is known" },
                        ["priority"] = "",
                        ["days"] = 0.25,
                        ["workaround"] = new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
                        ["blocks"] = false,
                        ["critical"] = true,
                        ["why"] = "the last line of each file is lost",
                        ["duplicates"] = "",
                        ["joins"] = "",
                    }));
                });

            if (seats != 4)
            {
                await EditWorkflowAsync(kit, lines => WithLineInstead(lines, "maxOpenAgents: 4", $"maxOpenAgents: {seats}"));
            }

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
            Assert.Equal(nameof(FlowRunStatus.Done), flow.Status);
            Assert.Contains(flow.Steps, step => step.Step == "recover.small-mends.checkpoint" && step.State == nameof(FlowInstanceState.Done));
            Assert.Empty(kit.Agents.Of("diagnostician"));
            Assert.DoesNotContain(flow.Steps, step => step.Error?.Contains("it waits on open agents", StringComparison.Ordinal) == true);
        }

        /// <summary>
        /// A remedy whose builder an older issue stops is folded once, whole: that issue's own remedy is built, folded and committed
        /// beside it, and then the first builder goes on in its agent, told what became of the issue - before anything of its half-made
        /// work is tested, folded or committed. Red where the pipeline goes on past the stopped builder: the half is folded, and never finished.
        /// </summary>
        [Fact]
        public async Task ARemedyWhoseBuilderAnOlderIssueStops_IsFoldedOnlyOnceItWentOn_AfterThatIssuesOwnRemedy()
        {
            const string Hole = "The frame is decided twice in the parser";

            using var temp = new TempDirectory();
            var stopped = Implement();
            stopped["preExisting"] = new JsonArray(new JsonObject
            {
                ["title"] = Hole,
                ["description"] = "what it is",
                ["where"] = new JsonArray("src/parser/parser.cs"),
                ["evidence"] = "read the file and saw it",
                ["blocks"] = true,
            });
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue(
                        "diagnostician",
                        Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**")])),
                        Completed(Diagnosis(course: "fix", items: [Remedy("parser", "src/parser/**")])));
                    agents.Queue("implementer", Completed(stopped), Completed(Implement()), Completed(Implement()));
                    agents.Queue("pre-existing-triage", Completed(new JsonObject
                    {
                        ["course"] = "fix",
                        ["title"] = Hole,
                        ["description"] = "Two methods decide where a frame ends, and one is wrong at the last line.",
                        ["where"] = new JsonArray("src/parser/parser.cs"),
                        ["proof"] = new JsonObject
                        {
                            ["call"] = new JsonObject { ["call"] = 1, ["tool"] = "read_file", ["asked"] = "src/parser/parser.cs", ["found"] = "the file" },
                            ["shows"] = "the frame, twice",
                        },
                        ["solution"] = "Decide it in one method that both call.",
                        ["kind"] = OnePlace("src/parser/parser.cs"),
                        ["size"] = new JsonObject { ["files"] = new JsonArray("src/parser/parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray(), ["judged"] = "medium", ["why"] = "two methods change, and each caller of either" },
                        ["priority"] = "P2",
                        ["days"] = 1.5,
                        ["workaround"] = new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
                        ["blocks"] = true,
                        ["critical"] = false,
                        ["why"] = "the frame cannot be named while two methods decide it",
                        ["duplicates"] = "",
                        ["joins"] = "",
                    }));
                },
                machine: steps => steps.Queue("build", MachineSteps.Red(HarnessExit.CommandFailed, "the build is red: Tool.Frame is not defined")));

            var done = await FixAnsweredAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes"));

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(
                [
                    "recover+2.remedies[0].verify", "recover+2.remedies[0].fold", "recover+2.remedies[0].checkpoint",
                    "recover.remedies[0].verify", "recover.remedies[0].fold", "recover.remedies[0].checkpoint",
                ],
                kit.Steps.Runs.Select(run => run.Instance).Where(ran => ran.StartsWith("recover", StringComparison.Ordinal) && ran.Split('.')[^1] is "verify" or "fold" or "checkpoint"));

            // The builder that was stopped goes on, in its own agent, before the build runs again.
            var builders = kit.Agents.Of("implementer");
            Assert.Contains($"The issue that stopped it, '{Hole}' (src/parser/parser.cs), is fixed now: Decide it in one method that both call.", builders[2].Prompt, StringComparison.Ordinal);
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            Assert.Equal(
                [nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done)],
                flow.Where(step => step.Step == "recover.remedies.implement" && step.Instance.StartsWith("recover.", StringComparison.Ordinal)).Select(step => step.State));
            Assert.Single(flow.Where(step => step.Step == "recover.remedies.implement" && step.Instance.StartsWith("recover.", StringComparison.Ordinal)).Select(step => step.Agent).Distinct());
        }

        /// <summary>
        /// The remedy items a person's answer leads to are checked before any is built, and what the check refuses goes
        /// back to the diagnostician within its own step: the diagnosis puts the failure to a person, the person answers
        /// continue, the diagnosis said again on their answer sets out an item the plan check refuses - it declares no
        /// class and says no reason - and the check, made at that answer as the check after it would make it, hands the
        /// diagnostician its problems in its own conversation; it sets out the item again, the check after it passes it,
        /// and that item, the one the check read, is the one built, with no step after the check to say its problems again;
        /// the step that failed then runs again.
        /// </summary>
        [Fact]
        public async Task TheRemediesAPersonsAnswerLeadsTo_AreChecked_TheirProblemsGoBackWithinTheVisit_AndWhatPassedIsBuilt()
        {
            using var temp = new TempDirectory();
            var unclassed = Remedy("frame", "src/frame/**");
            unclassed["noClass"] = "";
            unclassed["title"] = "The frame, unclassed";
            const string Refused = "work item 'frame' declares no class and says no reason: an item that changes a decision gives it a class, and one that decides nothing - a document, a rename the tools make, a dependency bump - says why in noClass";
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue(
                        "diagnostician",
                        Completed(Diagnosis(course: "person", choices: [Choice("Rename the type the tool names", "the run builds the rename and the build runs again"), Choice("Restore the type", "a person restores it, and the build runs again")])));
                    agents.Converse = step => step.AgentDefinition == "diagnostician" && step.Prompt.StartsWith("The person you asked has answered", StringComparison.Ordinal)
                        ? [Completed(Diagnosis(course: "fix", items: [unclassed])), Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**")]))]
                        : null;
                },
                machine: steps => steps.Queue("build", MachineSteps.Red(HarnessExit.CommandFailed, "the build is red: Tool.Frame is not defined")));

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            Assert.True(Questions(kit).Open.Single().RaisedBy?.Step?.Contains("direction", StringComparison.Ordinal) == true, Shown(kit));

            var end = await AnswerAsync(kit, "continue", "Rename the type the tool names.");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The diagnostician was asked twice: the diagnosis, and its word on the person's answer - within which the
            // check's problems were handed back, whole, and it answered again in the same conversation.
            var diagnoses = kit.Agents.Of("diagnostician");

            Assert.Equal(2, diagnoses.Count);
            Assert.StartsWith("The person you asked has answered, with what the run is to do", diagnoses[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("Rename the type the tool names.", diagnoses[1].Prompt, StringComparison.Ordinal);
            Assert.Equal([("diagnostician", StructuredOutputGate.Correction([Refused]))], kit.Agents.SentBack);

            // The check read the remedy said again within the step, and passed it; no step after it said its problems again.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var check = flow.Single(step => step.Step == "recover.remedy-check");

            Assert.True(check.Output!["ok"]!.GetValue<bool>(), string.Join(" | ", check.Output["problems"]!.AsArray()));
            Assert.Empty(check.Output!["problems"]!.AsArray());
            Assert.Equal("frame", check.Output!["items"]!.AsArray().Single()!["name"]!.GetValue<string>());
            Assert.DoesNotContain(flow, step => step.Step.StartsWith("recover.", StringComparison.Ordinal) && step.Step.Contains("remedy-", StringComparison.Ordinal) && step.Step != "recover.remedy-check");

            // The one remedy built is the one the check passed, on the remedy prompt, before the round's own item; the
            // build ran again, green.
            var builders = kit.Agents.Of("implementer");

            Assert.Equal(2, builders.Count);
            Assert.StartsWith("Build this work item. It puts right a failure of this run", builders[0].Prompt, StringComparison.Ordinal);
            Assert.Contains("Name the job the workflow runs", builders[0].Prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("The frame, unclassed", builders[0].Prompt, StringComparison.Ordinal);
            Assert.Equal(
                [("build", nameof(FlowInstanceState.Failed)), ("build+2", nameof(FlowInstanceState.Done))],
                [.. flow.Where(step => step.Step == "build").Select(step => (step.Instance, step.State)).OrderBy(step => step.Instance, StringComparer.Ordinal)]);
        }

        /// <summary>
        /// A step the recovery took five times, and failed again, is asked of the person at the next - with the
        /// advisor's recommendation of a fix - the diagnoses after the first on the resume prompt that says the last one
        /// did not put it right.
        /// </summary>
        [Fact]
        public async Task AStepTheRecoveryTookFiveTimes_IsAskedAtTheNext_WithTheAdvisorsRecommendation()
        {
            using var temp = new TempDirectory();
            var red = FlowStepResult.Ended(
                passed: false,
                DssHarness.Core.Ci.CiExit.LegRed,
                "build-reports red on sha-pushed",
                new JsonObject { ["passed"] = false, ["commit"] = "sha-pushed", ["checks"] = new JsonArray(), ["red"] = new JsonArray(new JsonObject { ["name"] = "build-reports", ["state"] = "red", ["conclusion"] = "failure", ["url"] = "https://forge/checks/1" }), ["pending"] = new JsonArray(), ["unsettled"] = new JsonArray() });
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Remote: true, Ci: true),
                machine: steps => steps.Queue("ci-wait", red, red, red, red, red, red, red, red));

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var diagnoses = kit.Agents.Of("diagnostician");

            Assert.True(diagnoses.Count == 5, Shown(kit));
            Assert.StartsWith("A step of this run failed, and nothing in the flow took the failure.", diagnoses[0].Prompt, StringComparison.Ordinal);
            Assert.All(diagnoses.Skip(1), diagnosis => Assert.StartsWith("What you decided last time did not put the failure", diagnosis.Prompt, StringComparison.Ordinal));

            var bound = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.Equal("recoveryBound", bound.Kind);
            Assert.Contains("checks", bound.RaisedBy?.Step, StringComparison.Ordinal);
            Assert.Equal(["fix", "more", "plan", "abort", "idea"], bound.Options.Select(option => option.Answer));
            Assert.Equal(("given", "advisor"), (bound.Recommendation!.State, bound.Recommendation!.By));
        }

        /// <summary>
        /// A red verify raises the item's mender and nothing else: the builder's agent is resumed on the mend prompt, and
        /// the verify runs again in the same item - green the second time, the run going on to its fold and its end.
        /// </summary>
        [Fact]
        public async Task ARedVerify_RaisesItsMender_BackToVerify_GreenAgain()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                machine: steps => steps.Queue(
                    "test",
                    MachineSteps.Green(),
                    MachineSteps.Red(HarnessExit.CommandFailed, "the report test fails on its frame"),
                    MachineSteps.Green()));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The builder's agent was resumed once, on the mend prompt; the verify ran twice - red, then green.
            var implementer = kit.Agents.Of("implementer");

            Assert.Equal(2, implementer.Count);
            Assert.StartsWith("The engine built your work and ran its tests, and the result is red.", implementer[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("the report test fails on its frame", implementer[1].Prompt, StringComparison.Ordinal);

            var verify = kit.Steps.Of("test").Where(run => run.Step.Name == "verify").ToList();

            Assert.Equal(2, verify.Count);
            Assert.False(verify[0].Result.Passed);
            Assert.True(verify[1].Result.Passed);
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);
        }

        /// <summary>
        /// The class-closure check's repairs change code - close-class consolidates a site into its home, home-audit
        /// refactors the home and its callers - so each goes back through the item's tests before anything is folded: the
        /// record's problems go to the builder on the closure-record prompt and a missing home audit on the home-audit
        /// prompt, and after each the verify runs again before the check does; the fold comes only after a verify of the
        /// code it folds.
        /// </summary>
        [Fact]
        public async Task TheClassClosureChecksRepairs_GoBackThroughTheItemsTests_BeforeTheFold()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                machine: steps => steps.Queue(
                    "class-closure",
                    Closure(ClassClosureExit.Findings, "class 'c-rate': the site 'src/Old.cs' is deleted, but it still declares 'Old'"),
                    Closure(ClassClosureExit.HomeAudit, "class 'c-rate': home touched once in this run by other work")));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // The builder was resumed on the closure-record prompt, then on the home-audit prompt.
            var implementer = kit.Agents.Of("implementer");

            Assert.Equal(3, implementer.Count);
            Assert.StartsWith("Your work was checked against the classes your item closes, and the check found the record does not close them.", implementer[1].Prompt, StringComparison.Ordinal);
            Assert.StartsWith("Your work was checked against the classes your item closes, and one of their homes has been touched by other work", implementer[2].Prompt, StringComparison.Ordinal);

            // Each check of the record came after a verify of the code it judged, and the fold after the last of them.
            var order = kit.Steps.Runs
                .Where(run => run.Step.Name is "verify" or "class-closure" or "fold")
                .Select(run => run.Step.Name)
                .ToList();

            Assert.Equal(["verify", "class-closure", "verify", "class-closure", "verify", "class-closure", "fold"], order);
        }

        /// <summary>A class-closure check that found red, with the code its repair is raised by and the problem it found.</summary>
        private static FlowStepResult Closure(int code, string problem)
            => new()
            {
                Asked = null,
                Passed = true,
                Red = true,
                Exit = code,
                Error = problem,
                Output = new JsonObject { ["passed"] = false, ["problems"] = new JsonArray(problem), ["hotspots"] = new JsonArray(), ["touches"] = new JsonArray() },
            };

        /// <summary>
        /// A verify that stays red past its mender's three visits is left to the recovery: no fourth mend is raised, the
        /// diagnostician reads the failure, and what stands in its way is put to the person - answered retry, the verify
        /// runs again as it is and comes back green, the run reaching its end. The diagnosis is told the baseline's red
        /// legs whole, and what they can say.
        /// </summary>
        [Fact]
        public async Task AVerifyRedPastItsMendersThreeVisits_ReachesThePersonByTheRecovery_AndIsRetriedGreen()
        {
            const string Old = "the baseline test of the report is red";

            using var temp = new TempDirectory();
            var red = MachineSteps.Red(HarnessExit.CommandFailed, "the report test still fails on its frame");
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents => agents.Queue(
                    "diagnostician",
                    Completed(Diagnosis(
                        course: "person",
                        summary: "The verify is still red after the mender ran three times",
                        choices: [Choice("Retry the verify", "the step runs again as it is")]))),
                machine: steps => steps.Queue("test", MachineSteps.RedHeld(Old), red, red, red, red, MachineSteps.Green()));

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            // Three mends, no fourth: the builder's agent was resumed exactly three times on the mend prompt.
            var implementer = kit.Agents.Of("implementer");

            Assert.Equal(4, implementer.Count);
            Assert.All(implementer.Skip(1), mend => Assert.StartsWith("The engine built your work and ran its tests, and the result is red.", mend.Prompt, StringComparison.Ordinal));

            // The recovery's diagnostician read the red verify, and the person was asked.
            var diagnoses = kit.Agents.Of("diagnostician");

            Assert.True(diagnoses.Count == 1, Shown(kit));
            Assert.Contains("verify", diagnoses[0].Prompt, StringComparison.Ordinal);
            Assert.Contains("Passed:\nfalse. Red legs:", diagnoses[0].Prompt, StringComparison.Ordinal);
            Assert.Contains($"\"detail\":\"{Old}\"", diagnoses[0].Prompt.Replace("\": ", "\":", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Contains("The baseline ran the tests the approved plan named", diagnoses[0].Prompt, StringComparison.Ordinal);

            var direction = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.True(direction.RaisedBy?.Step?.Contains("direction", StringComparison.Ordinal) == true, Shown(kit));
            Assert.Contains("retry", direction.Options.Select(option => option.Answer));
            Assert.Contains("The verify is still red after the mender ran three times", direction.ProblemShown!.Happened, StringComparison.Ordinal);

            var done = await AnswerAsync(kit, "retry");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(4, kit.Agents.Of("implementer").Count);
            Assert.Equal(5, kit.Steps.Of("test").Count(run => run.Step.Name == "verify"));
        }

        /// <summary>
        /// A verify whose inputs moved raises nothing and asks no builder: the retry table runs it again as the tree
        /// settles, and past its retries the step fails as what it is - no verdict of its own - which no handler takes and
        /// no change of the code mends: the person is asked at once, and no agent is paid to find out why.
        /// </summary>
        [Fact]
        public async Task AVerifyWhoseInputsMoved_RaisesNothing_AndIsAskedOfThePerson()
        {
            using var temp = new TempDirectory();
            var moved = MachineSteps.Moved("the leg's inputs moved while it ran");

            // A clock that holds the retry table's waits for a leg whose inputs moved, and runs every other wait on the
            // system's timer: the run polls and looks as it would, and each retry's wait passes when the test says, never
            // after the real seconds it names.
            TimeSpan[] retries = [.. Enumerable.Range(0, 3).Select(retry => FlowRetry.Wait(LegExit.InputsMoved, OutcomeCause.None, retry)!.Value)];
            var clock = new TimerClock(holds: retries);
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                clock: clock,
                machine: steps => steps.Queue("test", MachineSteps.Green(), moved, moved, moved, moved));

            var starting = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            await PassAsync(clock, retries[^1], starting);

            var paused = await starting;

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.ExitCode} {paused.Message} | {Shown(kit)}");

            // No mend was raised: the builder's agent was asked once, for the item's implement alone.
            Assert.True(kit.Agents.Of("implementer").Count == 1, $"the builder was asked {kit.Agents.Of("implementer").Count} times | {Shown(kit)}");
            Assert.Equal(4, kit.Steps.Of("test").Count(run => run.Step.Name == "verify"));

            Assert.Empty(kit.Agents.Of("diagnostician"));

            var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            Assert.Equal(("failure", "rounds#1.items[0].verify"), (asked.Kind, asked.RaisedBy?.Step));
            Assert.Contains("the leg's inputs moved while it ran", asked.ProblemShown!.Happened, StringComparison.Ordinal);
        }

        /// <summary>
        /// Passes each wait <paramref name="clock"/> holds once it is armed, whichever step's it is, until
        /// <paramref name="running"/> ends: each by <paramref name="longest"/>, the longest it holds.
        /// </summary>
        private static async Task PassAsync(TimerClock clock, TimeSpan longest, Task running)
        {
            while (await Task.WhenAny(clock.WaitingAsync(), running).WaitAsync(Bound, Token) != running)
            {
                await clock.AdvanceAsync(longest);
            }
        }

        /// <summary>
        /// A machine with no room for one git - as the run is oriented, or as the first reading agent's repository is made -
        /// costs the run that step's retry and nothing else: the step runs again and the run reaches its end, no agent asked
        /// what went wrong and no person anything.
        /// </summary>
        [Theory]
        [InlineData("MERGE_HEAD", 2, "orient")]
        [InlineData("init", 1, "intake.triage")]
        public async Task AMachineWithNoRoomForOneGit_CostsItsStepOneRetry_AndTheRunGoesOnToItsEnd(string git, int at, string step)
        {
            using var temp = new TempDirectory();
            var (started, asked) = (false, 0);
            NoRoomOnce full = null!;
            TimeSpan[] retries = [.. Enumerable.Range(0, 3).Select(retry => FlowRetry.Wait(LegExit.InputsMoved, OutcomeCause.None, retry)!.Value)];
            var clock = new TimerClock(holds: retries);
            var kit = await PrepareAsync(
                temp,
                clock: clock,

                // The step's own question alone: where the main checkout stands the command that begins the run asks first.
                processes: inner => full = new NoRoomOnce(inner, request => started && request.Arguments.Contains(git) && Interlocked.Increment(ref asked) == at));
            started = true;

            var starting = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");
            await PassAsync(clock, retries[^1], starting);
            var done = await starting;

            Assert.True(full.Met);
            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(2, kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(one => one.Instance == step).Attempt);
            Assert.Empty(kit.Agents.Of("diagnostician"));
        }

        /// <summary>
        /// A verify of two legs, one red and one whose inputs moved: the step ends with the red leg's code alone - the
        /// worst of what its legs said - its red holding the red leg alone, and its mender builds the fix before it runs
        /// again; and a leg whose witness is missing fails the step as what it is, holding no red at all, taken by no
        /// mender - its remedy is not a fix - but by the recovery, whose diagnosis runs the step again.
        /// </summary>
        [Fact]
        public async Task AVerifyOfARedLegAndAMovedOne_FailsWithTheRedsCodeItsRedHoldingThatLegAlone_AndItsMenderBuildsTheFix_ALegWhoseWitnessIsMissing_FailsTheStepHoldingNoRed_AndTheRecoveryRunsItAgain()
        {
            var redAndMoved = FlowStepResult.Ended(
                passed: false,
                HarnessExit.CommandFailed,
                "one leg is red and another's inputs moved while it ran",
                new JsonObject
                {
                    ["passed"] = false,
                    ["exitCode"] = HarnessExit.CommandFailed,
                    ["verdicts"] = new JsonArray(
                        new JsonObject { ["leg"] = "local", ["verdict"] = "red" },
                        new JsonObject { ["leg"] = "windows", ["verdict"] = "inputsMoved" }),
                    ["red"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "red", ["phase"] = "test", ["detail"] = "one leg is red", ["tail"] = new JsonArray("1 failed") }),
                    ["runDirectory"] = string.Empty,
                    ["isolation"] = new JsonObject { ["mode"] = "none" },
                });

            using (var mixed = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    mixed,
                    ground: new Ground(Legs: true),
                    script: agents => agents.Queue("implementer", Completed(Implement()), Completed(Implement())),
                    machine: steps => steps.Queue("test", MachineSteps.Green(), redAndMoved, MachineSteps.Green()));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var verify = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Where(step => step.Instance.StartsWith("rounds#1.items[0].verify", StringComparison.Ordinal)).ToList();

                // The step ended with the red leg's code, its red holding the red leg alone - the moved leg is no red of
                // the run's - and its mender built the fix before it ran again, green at last.
                Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.CommandFailed, "mend"), (verify[0].State, verify[0].Exit, verify[0].HandledBy));
                Assert.Equal("local", verify[0].Output!["red"]!.AsArray().Single()!["leg"]!.GetValue<string>());
                Assert.StartsWith("The engine built your work and ran its tests, and the result is red.", kit.Agents.Of("implementer")[1].Prompt, StringComparison.Ordinal);
                Assert.Equal((nameof(FlowInstanceState.Done), "rounds#1.items[0].verify+2"), (verify[^1].State, verify[^1].Instance));
            }

            var unwitnessed = FlowStepResult.Ended(
                passed: false,
                LegExit.Unwitnessed,
                "the leg exited zero, but the pattern that proves it ran never matched its output",
                new JsonObject
                {
                    ["passed"] = false,
                    ["exitCode"] = LegExit.Unwitnessed,
                    ["verdicts"] = new JsonArray(new JsonObject { ["leg"] = "local", ["verdict"] = "unwitnessed" }),
                    ["red"] = new JsonArray(),
                    ["runDirectory"] = string.Empty,
                    ["isolation"] = new JsonObject { ["mode"] = "none" },
                });

            using (var noWitness = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    noWitness,
                    ground: new Ground(Legs: true),
                    script: agents => agents.Queue("diagnostician", Completed(Diagnosis(course: "retry", summary: "The verify ran, but nothing witnessed what it ran"))),
                    machine: steps => steps.Queue("test", MachineSteps.Green(), unwitnessed, MachineSteps.Green()));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var verify = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Where(step => step.Instance.StartsWith("rounds#1.items[0].verify", StringComparison.Ordinal)).ToList();

                // The step failed as what it is, holding no red at all, and no mender was raised - the builder was asked
                // once, for the item's implement alone - for its remedy is not a fix: the recovery read the failure, and
                // its diagnosis ran the step again.
                Assert.Equal((nameof(FlowInstanceState.Failed), LegExit.Unwitnessed, null), (verify[0].State, verify[0].Exit, verify[0].HandledBy));
                Assert.Empty(verify[0].Output!["red"]!.AsArray());
                Assert.Single(kit.Agents.Of("implementer"));
                Assert.Equal((nameof(FlowInstanceState.Done), "rounds#1.items[0].verify+2"), (verify[^1].State, verify[^1].Instance));
                Assert.Contains("verify", kit.Agents.Of("diagnostician")[0].Prompt, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// The baseline runs once the plan is made and before any item is built, on the tests the plan names that are
        /// there already - each once, none an item has still to write. Red, it stops nothing, for it holds its red under
        /// failOn never: the planning is told nothing of it, for it has not run, and it is told to each who judges a red
        /// test after it - the builder's repair of its item's red tests, and the self-audit - and to nobody's recovery.
        /// </summary>
        [Fact]
        public async Task ARedBaseline_OfThePlansTestsThatAreThere_IsToldToEachWhoJudgesARedTest_AndStopsNothing()
        {
            const string Old = "the baseline test of the report is red";

            using var temp = new TempDirectory();
            var one = One(tests: ["ReportTests", "NewTests", "FrameTests"]);
            one["newTests"] = new JsonArray("NewTests");

            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(one, One(name: "two", owned: "src/two/**", tests: ["NewTests", "FrameTests"]))));
                    agents.Queue("implementer", Completed(Implement()), Completed(Implement()), Completed(Implement()));
                },
                machine: steps => steps.Queue("test", MachineSteps.RedHeld(Old), MachineSteps.Red(HarnessExit.CommandFailed, "the item's tests are red")));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The first test of the run, after the plan and before the items.
            var tests = kit.Steps.Of("test");
            var baseline = tests[0];

            Assert.Equal("baseline", baseline.Step.Name);
            // The plan's existing tests are an agent's names: found in each leg's listing, never given its runner as a filter.
            Assert.Equal(["ReportTests", "FrameTests"], baseline.Names);
            Assert.Null(baseline.Step.Filter);
            Assert.True(baseline.Result.Passed);

            var steps = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var held = Assert.Single(steps, step => step.Step == "baseline");

            Assert.Equal(nameof(FlowInstanceState.Done), held.State);
            Assert.Null(held.HandledBy);
            Assert.DoesNotContain(steps, step => step.Step.StartsWith("recover", StringComparison.Ordinal));
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            // Its units are no item's: the run's record of affected tests, which the gate reads, keeps the items' alone -
            // each under the item, as its verify began, for the test runner here answers no choice.
            Assert.Equal(
                [("rounds#1.items[0]", true), ("rounds#1.items[1]", true)],
                kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries.Select(entry => (entry.Name ?? entry.Key, entry.Item is not null)).Order());

            // Nothing before it is told of it, and each who judges a red test after it is.
            Assert.All(kit.Agents.Of("planner"), planned => Assert.DoesNotContain(Old, planned.Prompt, StringComparison.Ordinal));

            var mended = Assert.Single(
                kit.Agents.Of("implementer"),
                run => run.Prompt.StartsWith("The engine built your work and ran its tests, and the result is red.", StringComparison.Ordinal));

            // Told whole beside the red results the run knows of, which name each red leg alone.
            Assert.Contains("Passed:\nfalse. Red legs:", mended.Prompt, StringComparison.Ordinal);
            Assert.Contains($"\"detail\":\"{Old}\"", mended.Prompt.Replace("\": ", "\":", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Contains($"\"detail\":\"{Old}\"", kit.Agents.Of("auditor")[0].Prompt.Replace("\": ", "\":", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        /// <summary>
        /// The approval changed to 'revise' while the baseline it set going still runs: the planning is reopened, and no
        /// round opens on the plan being changed once the baseline ends - only once the plan is approved again, when the
        /// item is built.
        /// </summary>
        [Fact]
        public async Task AnApprovalChangedWhileTheBaselineRuns_OpensNoRound_UntilThePlanIsApprovedAgain()
        {
            const string Again = "The same item ships the report; the words change nothing to build.";

            using var temp = new TempDirectory();
            MachineHold baseline = null!;

            var replanned = Plan(One());
            replanned["summary"] = Again;

            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents => agents.Queue("planner", Completed(Plan(One())), Completed(replanned)),
                machine: steps => baseline = steps.Hold("test", run => run.Spelling == "baseline"));

            await EditWorkflowAsync(kit, "implementation.yml", WithTenMinutesToChangeAnAnswer);

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            string? StateOf(string step) => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.LastOrDefault(entry => entry.Step == step)?.State;

            await WhenAsync(() => StateOf("baseline") == nameof(FlowInstanceState.Running), () => $"{Shown(kit)}");

            var changed = await ChangeAsync(kit, "revise", "Only the words of the summary change; nothing to build.");

            Assert.True(HarnessExit.Success == changed.ExitCode, $"{changed.ExitCode}: {changed.Message} | {Shown(kit)}");

            // Nothing starts beside the baseline, the planner included: its end is what the reopened planning waits for.
            await WhenAsync(() => StateOf("planning") == nameof(FlowInstanceState.Running), () => $"{Shown(kit)}");

            baseline.Open();

            var again = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains(Again, StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}");

            // With the baseline done, the session has nothing left but that question, and pauses on it.
            var held = await drive;

            Assert.True(FlowExit.Paused == held.ExitCode, $"{held.Message} | {Shown(kit)}");
            Assert.Equal(nameof(FlowInstanceState.Done), StateOf("baseline"));
            Assert.DoesNotContain(
                kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps,
                step => step.Step == "rounds" || step.Step.StartsWith("rounds.", StringComparison.Ordinal));
            Assert.Empty(kit.Agents.Of("implementer"));

            var end = await AnswerOneAsync(kit, again.Id, "approve");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);
            Assert.Single(kit.Agents.Of("implementer"));
            Assert.DoesNotContain(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Step.StartsWith("recover", StringComparison.Ordinal));
        }

        /// <summary>
        /// A red test a builder's repair claims was there before the run, which the triage cannot reproduce on the base
        /// commit, is the builder's: the claim is triaged once and counted unproven, never listed as a fact, and its next
        /// repair is sent to look it up with <c>search_issues</c> and told not to make it again - the claim itself is pushed
        /// into no repair's prompt, for an issue the run holds is looked up, never written at the end of a prompt.
        /// </summary>
        [Fact]
        public async Task ARepairWhoseClaimTheTriageMarkedUnproven_IsToldSo_Once_AndThatTheTestIsItsOwn()
        {
            const string Claim = "ReportTests was red before the run";

            using var temp = new TempDirectory();
            MachineHold second = null!;
            var claiming = Implement();
            claiming["preExisting"] = new JsonArray(new JsonObject
            {
                ["title"] = Claim,
                ["description"] = "the baseline shows it red",
                ["where"] = new JsonArray("tests/ReportTests.cs"),
                ["evidence"] = new JsonArray("the baseline's red leg"),
                ["blocks"] = true,
            });

            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue("implementer", Completed(Implement()), Completed(claiming), Completed(Implement()));
                    agents.Queue("pre-existing-triage", Completed(new JsonObject
                    {
                        ["course"] = "unproven",
                        ["title"] = Claim,
                        ["description"] = "not reproduced on the base commit",
                        ["where"] = new JsonArray("tests/ReportTests.cs"),
                        ["size"] = new JsonObject { ["files"] = new JsonArray(), ["build"] = "", ["measureFirst"] = new JsonArray() },
                        ["blocks"] = true,
                        ["critical"] = false,
                        ["why"] = "the test is green on the base commit",
                        ["duplicates"] = "",
                        ["joins"] = "",
                        ["proof"] = new JsonObject { ["shows"] = "the test ran green" },
                    }));
                },
                machine: steps =>
                {
                    var red = MachineSteps.Red(HarnessExit.CommandFailed, "the item's tests are red");

                    // Held until the claim is triaged, then red, so the next repair starts with the triage's answer.
                    second = steps.Hold("test", run => run.Step.Name == "verify" && run.Spelling.EndsWith("verify+2", StringComparison.Ordinal));
                    steps.Answer = run => run.Step.Name == "verify" && !run.Spelling.EndsWith("verify+3", StringComparison.Ordinal) ? red : null;
                });

            var drive = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps
                    .Any(step => step.Step == "triage-pre-existing-issue" && step.State == nameof(FlowInstanceState.Done)) == true,
                () => Shown(kit));

            second.Open();

            var done = await drive;

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var mends = kit.Agents.Of("implementer")
                .Where(run => run.Prompt.StartsWith("The engine built your work and ran its tests, and the result is red.", StringComparison.Ordinal))
                .ToList();

            Assert.Equal(2, mends.Count);
            Assert.All(mends, mend => Assert.DoesNotContain(Claim, mend.Prompt, StringComparison.Ordinal));
            Assert.Contains(
                "So is one marked `unproven` among the issues `search_issues` finds: do not report that one again, even where it stops your work.",
                Prose.Words(mends[1].Prompt),
                StringComparison.Ordinal);
            Assert.Single(kit.Agents.Of("pre-existing-triage"));
            Assert.Equal(new WorkflowPreExisting(0, 0, 0, 1), kit.Harness.OrchestrationStore.ReadWorkflowStatus(kit.RunOf())!.Progress.PreExisting);
        }

        /// <summary>
        /// A remedy the recovery builds before anything is planned, so before any baseline, is repaired as an item is: its
        /// builder is told that the baseline has not run, and the run goes on to its end.
        /// </summary>
        [Fact]
        public async Task ARemedyRedBeforeAnyBaseline_IsRepaired_ToldNoneHasRun()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents =>
                {
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**")])));
                    agents.Queue("implementer", Completed(Implement()), Completed(Implement()));
                },
                machine: steps =>
                {
                    steps.Queue("build", MachineSteps.Red(HarnessExit.CommandFailed, "the build is red: Tool.Frame is not defined"));
                    steps.Queue("test", MachineSteps.Red(HarnessExit.CommandFailed, "the remedy's tests are red"));
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // The remedy's tests ran first, red and then repaired, before the baseline.
            Assert.Equal(["verify", "verify", "baseline"], kit.Steps.Of("test").Take(3).Select(run => run.Step.Name));

            var mended = Assert.Single(
                kit.Agents.Of("implementer"),
                run => run.Prompt.StartsWith("The engine built your work and ran its tests, and the result is red.", StringComparison.Ordinal));

            Assert.Contains("Passed:\nnull. Red legs:\n\nnull\n\nThe baseline ran the tests the approved plan named", mended.Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// A baseline that could not run - its legs had no verdict - is passed over, never recovered or asked: the run
        /// goes on to its end, and what the baseline would have said reads as not known to each who judges a red test - the
        /// builder's repair, handed it through the item's pipeline, among them.
        /// </summary>
        [Fact]
        public async Task ABaselineThatCouldNotRun_IsPassedOver_AndTheRunGoesOn()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                script: agents => agents.Queue("implementer", Completed(Implement()), Completed(Implement())),
                machine: steps => steps.Queue(
                    "test",
                    FlowStepResult.Ended(passed: false, LegExit.Unwitnessed, "no leg gave a verdict"),
                    MachineSteps.Red(HarnessExit.CommandFailed, "the item's tests are red")));

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var steps = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;

            Assert.Equal((nameof(FlowInstanceState.Failed), LegExit.Unwitnessed), Assert.Single(steps.Where(step => step.Step == "baseline").Select(step => (step.State, step.Exit ?? 0))));
            Assert.DoesNotContain(steps, step => step.Step.StartsWith("recover", StringComparison.Ordinal));
            Assert.Contains("The baseline: the tests the plan names", kit.Agents.Of("auditor")[0].Prompt, StringComparison.Ordinal);
            Assert.Contains(
                "Passed:\n  (step 'baseline' left no output: it failed and was passed over: no leg gave a verdict). Red legs:",
                kit.Agents.Of("auditor")[0].Prompt,
                StringComparison.Ordinal);
            Assert.Contains(
                "Passed:\nnull. Red legs:\n\nnull\n\nThe baseline ran the tests the approved plan named",
                kit.Agents.Of("implementer")[1].Prompt,
                StringComparison.Ordinal);
            Assert.Contains("or its\nresult is null, it did not run or did not finish:", kit.Agents.Of("implementer")[1].Prompt, StringComparison.Ordinal);
        }

        /// <summary>
        /// An arm's repair whose fold conflicts with what the main tree moved is settled by the item's own builder, as a
        /// rework's is, never sent to the run's recovery: the item's sweep finds an arm survived, the builder repairs it on
        /// the rearm prompt, and the repair is tested, checked and folded - the fold, refused for a conflicting merge, is
        /// answered fail by the pipeline's own line and raises rearm-reconcile: the agent caught up with the main tree, then
        /// the builder settling the conflict on the reconcile prompt. The settled work is tested and checked again before the
        /// fold runs again and folds, the checkpoint commits it, and the sweep runs again on what landed.
        /// </summary>
        [Fact]
        public async Task ARearmFoldThatConflicts_IsSettledByItsBuilder_ThenTestedAndFoldedAgain()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true, Mutations: true),
                machine: steps => steps.Answer = run =>
                    run.Spelling.EndsWith(".item-arms", StringComparison.Ordinal)
                        ? MachineSteps.Red(LegExit.Survived, "the arm DS-1 survived on local: the tests pass with its mutant")
                        : run.Spelling.EndsWith(".rearm-fold", StringComparison.Ordinal)
                            ? FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "paths both trees changed conflict in their three-way merge") { Conflicting = ["src/one/one.cs"], Agent = "a1" })
                            : null);

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // The conflicting fold went to the arm's own reconciler, answered fail by the pipeline's line, never to the
            // recovery; the agent was caught up, and the fold that ran after folded.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var folds = flow.Where(step => step.Step.EndsWith(".rearm-fold", StringComparison.Ordinal)).ToList();

            Assert.Equal(2, folds.Count);
            Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.Refused, "foldConflicts", "rearm-reconcile"), (folds[0].State, folds[0].Exit, folds[0].EndedByQuestion, folds[0].HandledBy));
            Assert.Equal(nameof(FlowInstanceState.Done), folds[1].State);
            Assert.Contains(flow, step => step.Step.EndsWith(".rearm-catch-up", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
            Assert.DoesNotContain(flow, step => step.Step.StartsWith("recover", StringComparison.Ordinal));
            Assert.Empty(kit.Agents.Of("diagnostician"));

            var failedBy = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions, question => question.Kind == "foldConflicts");

            Assert.Equal(("fail", "configuration"), (failedBy.Answers[0].Answer, failedBy.Answers[0].By?.Who));

            // The builder repaired the arm, then settled the conflict, in its own conversation.
            var builder = kit.Agents.Of("implementer");

            Assert.Equal(3, builder.Count);
            Assert.StartsWith("Your work was folded, and the sweep of the item's own arms drove each on the bytes your fold landed as", builder[1].Prompt, StringComparison.Ordinal);
            Assert.Contains("the arm DS-1 survived on local", builder[1].Prompt, StringComparison.Ordinal);
            Assert.StartsWith("The engine tried to fold your work into the main tree, and the fold was refused.", builder[2].Prompt, StringComparison.Ordinal);

            // The settled work was tested and checked again before the fold ran again; the checkpoint committed what folded,
            // and the sweep ran again on the bytes it landed as.
            Assert.Equal(
                ["rearm-verify", "rearm-closure", "rearm-fold", "rearm-catch-up", "rearm-verify", "rearm-closure", "rearm-fold", "rearm-checkpoint"],
                [.. kit.Steps.Runs.Where(run => run.Step.Name.StartsWith("rearm-", StringComparison.Ordinal)).Select(run => run.Step.Name)]);
            Assert.Equal(2, kit.Steps.Runs.Count(run => run.Step.Name == "item-arms"));
        }

        /// <summary>
        /// A red test of an arm's repair goes to the item's own builder, as a red reverify does, never to the run's recovery:
        /// the repair's rearm-verify ends red, rearm-mend resumes the builder on the mend prompt with the red result, and the
        /// test runs again, green, before the record is checked and anything is folded; the sweep then runs again on what
        /// landed.
        /// </summary>
        [Fact]
        public async Task ARearmVerifyThatIsRed_GoesToItsMend_NotTheRecovery()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true, Mutations: true),
                machine: steps => steps.Answer = run =>
                    run.Spelling.EndsWith(".item-arms", StringComparison.Ordinal)
                        ? MachineSteps.Red(LegExit.Survived, "the arm DS-1 survived on local: the tests pass with its mutant")
                        : run.Spelling.EndsWith(".rearm-verify", StringComparison.Ordinal)
                            ? MachineSteps.Red(HarnessExit.CommandFailed, "the pin test of the arm fails on its frame")
                            : null);

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // The red test went to the arm's own mender, never to the recovery, and ran again green.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var verify = flow.Where(step => step.Step.EndsWith(".rearm-verify", StringComparison.Ordinal)).ToList();

            Assert.Equal(2, verify.Count);
            Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.CommandFailed, "rearm-mend"), (verify[0].State, verify[0].Exit, verify[0].HandledBy));
            Assert.Equal(nameof(FlowInstanceState.Done), verify[1].State);
            Assert.DoesNotContain(flow, step => step.Step.StartsWith("recover", StringComparison.Ordinal));
            Assert.Empty(kit.Agents.Of("diagnostician"));

            // The builder repaired the arm, then mended its red test, in its own conversation.
            var builder = kit.Agents.Of("implementer");

            Assert.Equal(3, builder.Count);
            Assert.StartsWith("The engine built your work and ran its tests, and the result is red.", builder[2].Prompt, StringComparison.Ordinal);
            Assert.Contains("the pin test of the arm fails on its frame", builder[2].Prompt, StringComparison.Ordinal);

            // Nothing was checked or folded before the mended work was tested again.
            Assert.Equal(
                ["rearm-verify", "rearm-verify", "rearm-closure", "rearm-fold", "rearm-checkpoint"],
                [.. kit.Steps.Runs.Where(run => run.Step.Name.StartsWith("rearm-", StringComparison.Ordinal)).Select(run => run.Step.Name)]);
            Assert.Equal(2, kit.Steps.Runs.Count(run => run.Step.Name == "item-arms"));
        }

        /// <summary>
        /// A step the recovery runs again in an item's agent runs on what the recovery put right in the main tree: the item's
        /// verify stays red past its mender's three visits for a file its tree lacks, the diagnosis builds a remedy whose
        /// fold writes that file into the main tree, and the recovery's last step takes it into the item's own worktree -
        /// that agent's alone - before the verify runs there again, green, and the run goes on to its end. Without it the
        /// verify would run again on the tree that failed, red after the fix as before it, until the recovery's bound asked
        /// a person.
        /// </summary>
        [Fact]
        public async Task AStepTheRecoveryRunsAgainInAnItemsAgent_RunsOnTheFixItsRemediesFolded()
        {
            const string Frame = "namespace Tool;\npublic static class Frame { }\n";

            using var temp = new TempDirectory();
            string? itemTree = null;
            string? itemAgent = null;
            var seen = new List<bool>();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: NoLegs.One,
                script: agents =>
                {
                    agents.Queue(
                        "diagnostician",
                        Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**")], summary: "The report test needs the frame, which the tree lacks")));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        // The remedy writes the frame in its own worktree, for its fold to carry; every other turn of the
                        // builder is the item's, in the one worktree its verify runs in.
                        if (step.Prompt.StartsWith("Build this work item. It puts right a failure of this run", StringComparison.Ordinal))
                        {
                            OrchestrationKit.Write(tree, Path.Combine("src", "frame", "frame.cs"), Frame);
                        }
                        else
                        {
                            itemTree ??= tree;
                        }

                        return null;
                    };
                },
                machine: steps => steps.Answer = run =>
                {
                    if (run.Step.Name != "verify" || run.Spelling.Contains(".remedies", StringComparison.Ordinal))
                    {
                        return null;
                    }

                    // The item's verify is green exactly where its own tree holds the frame.
                    itemAgent ??= run.WorksIn;
                    var holds = itemTree is { } tree && System.IO.File.Exists(Path.Combine(tree, "src", "frame", "frame.cs"));
                    seen.Add(holds);

                    return holds ? MachineSteps.Green() : MachineSteps.Red(HarnessExit.CommandFailed, "the report test fails: Tool.Frame is not defined");
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // Red on the tree that failed, three mends and the recovery's first look; then green on the tree the recovery
            // brought the remedy's fold into - no second diagnosis.
            Assert.Equal([false, false, false, false, true], seen);
            Assert.Single(kit.Agents.Of("diagnostician"));
            Assert.Equal(Frame, System.IO.File.ReadAllText(Path.Combine(temp.Path, "src", "frame", "frame.cs")));

            // The recovery's last step took it into the item's own agent, and that one alone.
            var takeIn = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Step == "recover.take-in");

            Assert.Equal(nameof(FlowInstanceState.Done), takeIn.State);
            Assert.Equal([new FlowTargetRecord(itemAgent!, FlowTargetRecord.Done, 1, HarnessExit.Success)], takeIn.Targets);
        }
    }

    /// <summary>
    /// Who broke a red test, told by the engine's own test steps over legs that read the tree each run is given: a test two
    /// other items' folds broke together, one the item broke itself, and one red only with two items' changes together - each work
    /// item tested on the units its plan names beside what its changes affect (affectedFrom both), every fold, commit and
    /// deletion of an agent the engine's own. A class of its own, so the shards spread the flow's batteries: each test runs
    /// a whole run for minutes on the slow runners.
    /// </summary>
    public sealed class RedTestOwners
    {
        /// <summary>The one leg of the kit's ground.</summary>
        private const string Leg = "local";

        /// <summary>The unit the work items break, and its one test as the legs name it.</summary>
        private const string Rates = "RateTests";

        private const string RatesTest = "RateTests.Holds";

        /// <summary>A unit no work item breaks.</summary>
        private const string Prices = "PriceTests";

        /// <summary>How the mend prompt begins: what the item's builder is resumed on when its own test is red.</summary>
        private const string Mend = "The engine built your work and ran its tests, and the result is red.";

        /// <summary>The first work item of each run's plan, as the run's records keep it, and as it is said.</summary>
        private const string A = "rounds#1.items[0]";

        private const string ASaid = "work item 'a' (rounds#1.items[0])";

        /// <summary>The file each work item writes, as a view of a tree names a path it took out.</summary>
        private const string AWrites = "src/a/a.txt";

        private const string BWrites = "src/b/b.txt";

        private const string CWrites = "src/c/c.txt";

        /// <summary>
        /// A test two other items' folds broke together is held red-before by the item that meets it - never mended there -
        /// and both are named together, never one alone, by the item and by the gate. The items are built one at a time - the
        /// run's agents narrowed to one open at once - so each is made from a main tree that holds every fold before it: a,
        /// then c, then b. Item a's file turns RateTests red only beside item c's, and c runs PriceTests alone, so a's verify
        /// and c's are green; b, made from a tree that holds both, finds RateTests red, which its own changes chose and its step does not name. Its proof runs it again in b's tree,
        /// red; twice without b's own changes, red - so it was red before them - and twice without the folded changes of a,
        /// the one other item that selected it, green: a is needed. With a's changes alone - b's own and c's taken out - it
        /// passes too, so it needs another's as well: c, whose record selected nothing of it, is tried, twice without its
        /// folded changes, green. It is red only with a's and c's changes together, and neither is named alone. B's verify
        /// holds its red, as failOn never holds one: no mend, and the item goes on to its fold. The gate meets it red again
        /// in the main tree, selected by a, which passed it in its own run, and by b, red there before: taking out a's
        /// changes alone makes it pass and b's does not; with a's alone it passes, and taking out c's makes it pass, so the
        /// gate names a and c together too. The audit names nothing that would mend it, so a person is asked, and accepts it.
        /// </summary>
        [Fact]
        public async Task WhoBrokeATestTwoFoldsBrokeTogether_TheItemThatMeetsItHoldsItRedBefore_UnMended_AndBothAreNamedNeverOneAlone()
        {
            const string B = "rounds#1.items[2]";
            const string BSaid = "work item 'b' (rounds#1.items[2])";
            const string C = "rounds#1.items[1]";
            const string CSaid = "work item 'c' (rounds#1.items[1])";
            const string Together = $"it is red only with {ASaid}'s and {CSaid}'s changes together: taking out either made it pass, so neither is blamed alone";

            using var temp = new TempDirectory();
            var legs = new TreeLegs([Prices, Rates], (tree, unit) => unit == Rates && Holds(tree, AWrites) && Holds(tree, CWrites)) { Chosen = (tree, unit) => unit == Rates && Holds(tree, BWrites) };
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("c", "src/c/**", tests: [Prices]), One("b", "src/b/**", tests: [Prices]))));
                    agents.Answer = step => Writes(step, ("src/a/**", AWrites, "a\n"), ("src/c/**", CWrites, "c\n"), ("src/b/**", BWrites, "b\n"));
                });

            await EditWorkflowAsync(kit, lines => WithLineInstead(lines, "maxOpenAgents: 4", "maxOpenAgents: 1"));

            var done = await AcceptedRedAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both"));

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The items were built one at a time, in the plan's order, and no builder was resumed to mend.
            Assert.Equal(["src/a/**", "src/c/**", "src/b/**"], kit.Agents.Of("implementer").Select(OwnedBy));

            // a's verify and c's were green, and proved nothing; b's ran once, held red.
            Assert.Null(ProofOf(kit, Done(kit, $"{A}.verify")));
            Assert.Null(ProofOf(kit, Done(kit, "rounds#1.items[1].verify")));

            var verify = Done(kit, $"{B}.verify");

            Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Instance.StartsWith($"{B}.verify", StringComparison.Ordinal));
            // Red before b and none of its own, so among nothing b is to mend: counted, and told whole by the proof.
            Assert.Empty(Told(verify));
            Assert.Equal(1, verify.Output!["red"]![0]!["olderTests"]!.GetValue<int>());

            var proof = ProofOf(kit, verify)!;
            var test = Assert.Single(Assert.Single(proof.Legs, leg => leg.Leg == Leg).Tests);

            Assert.Equal((B, BSaid, true), (proof.Item, proof.ItemSaid, proof.Ended));
            Assert.Equal($"red without {BSaid}'s own changes too: it was red without them, twice; {Together}; also selected by {ASaid} (named; passed in its own run)", test.Said(BSaid));
            Assert.Equal((RatesTest, (string?)Rates, FlowProofVerdicts.Before, (string?)null, $"it was red without them, twice; {Together}", false), (test.Test, test.Unit, test.Verdict, test.Owner, test.Why, test.CombinedOnly));
            Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red) { InCopy = AgainOutcomes.Red }, test.Runs);
            Assert.Equal([(A, ASaid, AffectedSources.Named, 0, (string?)AgainOutcomes.Passed, (string?)null, (string?)"rounds#1.items[0].verify")], test.Evidence.Select(Reached));
            Assert.Equal(
                [
                    new FlowProofCandidate(A, ASaid, FlowProofCandidateVerdicts.Needed, $"it passed without {ASaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed),
                    new FlowProofCandidate(C, CSaid, FlowProofCandidateVerdicts.Needed, $"it passed without {CSaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed),
                ],
                test.Candidates);
            Assert.Equal([A], test.Alone!.Items);
            Assert.Equal((AgainOutcomes.Passed, AgainOutcomes.Passed, (string?)null), (test.Alone.Without, test.Alone.WithoutAgain, test.Alone.Untold));

            // Again in b's own tree, on its build; then twice in its copy without b's own changes, twice without a's, twice
            // with a's alone - b's own and c's taken out at once - and twice without c's.
            Assert.Equal(
                [
                    (null, string.Empty, string.Empty, 0, (string?)null),
                    (B, string.Empty, BWrites, 0, (string?)null),
                    (A, string.Empty, AWrites, 0, (string?)null),
                    (B, C, $"{BWrites}, {CWrites}", 0, (string?)null),
                    (C, string.Empty, CWrites, 0, (string?)null),
                ],
                proof.Views.Select(Viewed));
            Assert.Equal(
                [
                    ("run again in the step's own tree, on the build its run made", true),
                    ("in the copy with every change still in it, to tell whether the copy can be trusted, built there", false),
                    ($"without {BSaid}'s own changes, built there", false),
                    ($"without {BSaid}'s own changes, once more on that build", true),
                    ($"without {ASaid}'s folded changes, built there", false),
                    ($"without {ASaid}'s folded changes, once more on that build", true),
                    ($"with {ASaid}'s changes alone, every other work item's taken out, built there", false),
                    ($"with {ASaid}'s changes alone, every other work item's taken out, once more on that build", true),
                    ($"without {CSaid}'s folded changes, built there", false),
                    ($"without {CSaid}'s folded changes, once more on that build", true),
                ],
                proof.Runs.Select(run => (run.Why, run.SkipBuild)));
            Assert.Equal([proof.Views[0].Copy], proof.Runs.Skip(1).Select(run => run.Tree).Distinct());
            Assert.NotEqual(proof.Views[0].Copy, proof.Runs[0].Tree);

            // The gate met it red again, and named a and c together: taking out a's folded changes made it pass, and so,
            // with a's alone passing too, did taking out c's.
            var gate = Done(kit, "rounds#1.gate");
            var atGate = ProofOf(kit, gate)!;
            var red = Assert.Single(Assert.Single(atGate.Legs, leg => leg.Leg == Leg).Tests);
            const string GateWhy = $"it was red when run again in the same tree; {Together}";

            Assert.Equal(
                [(RatesTest, (string?)Rates, FlowProofVerdicts.Red, (string?)null, false, $"red: {GateWhy}; selected by {ASaid} (named; passed in its own run), {BSaid} (changes; red in its own run (before))")],
                Told(gate));
            Assert.Equal(((string?)null, (string?)null, true), (atGate.Item, atGate.ItemSaid, atGate.Ended));
            Assert.Equal((FlowProofVerdicts.Red, (string?)null, GateWhy, false), (red.Verdict, red.Owner, red.Why, red.CombinedOnly));
            Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, null, null) { InCopy = AgainOutcomes.Red }, red.Runs);
            Assert.Equal(
                [
                    (A, ASaid, AffectedSources.Named, 0, (string?)AgainOutcomes.Passed, (string?)null, (string?)"rounds#1.items[0].verify"),
                    (B, BSaid, AffectedSources.Changes, 0, (string?)AgainOutcomes.Red, (string?)FlowProofVerdicts.Before, (string?)$"{B}.verify"),
                ],
                red.Evidence.Select(Reached));
            Assert.Equal(
                [
                    new FlowProofCandidate(A, ASaid, FlowProofCandidateVerdicts.Needed, $"it passed without {ASaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed),
                    new FlowProofCandidate(B, BSaid, FlowProofCandidateVerdicts.NotNeeded, $"it was red without {BSaid}'s changes too, twice", Known: true, AgainOutcomes.Red, AgainOutcomes.Red),
                    new FlowProofCandidate(C, CSaid, FlowProofCandidateVerdicts.Needed, $"it passed without {CSaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed),
                ],
                red.Candidates);
            Assert.Equal([A], red.Alone!.Items);
            Assert.Equal((AgainOutcomes.Passed, AgainOutcomes.Passed, (string?)null), (red.Alone.Without, red.Alone.WithoutAgain, red.Alone.Untold));
            Assert.Equal(
                [
                    (null, string.Empty, string.Empty, 0, (string?)null),
                    (A, string.Empty, AWrites, 0, (string?)null),
                    (B, string.Empty, BWrites, 0, (string?)null),
                    (B, C, $"{BWrites}, {CWrites}", 0, (string?)null),
                    (C, string.Empty, CWrites, 0, (string?)null),
                ],
                atGate.Views.Select(Viewed));
        }

        /// <summary>What the build of a tree that does not build says first (<see cref="TreeLegs.Unbuilt"/>).</summary>
        private const string BuildError = "the name 'Frame' does not exist";

        /// <summary>The answer of a triage that has <paramref name="title"/> fixed.</summary>
        private static JsonObject Fixes(string title, string where, string solution) => new()
        {
            ["course"] = "fix",
            ["title"] = title,
            ["description"] = "What the item met, there before it.",
            ["where"] = new JsonArray(where),
            ["proof"] = new JsonObject
            {
                ["call"] = new JsonObject { ["call"] = 1, ["tool"] = "build_leg", ["asked"] = Leg, ["found"] = title },
                ["shows"] = title,
            },
            ["solution"] = solution,
            ["kind"] = OnePlace(where),
            ["size"] = new JsonObject { ["files"] = new JsonArray(where), ["build"] = "", ["measureFirst"] = new JsonArray(), ["judged"] = "medium", ["why"] = "it is more than one agent's small mend" },
            ["priority"] = "P2",
            ["days"] = 0.5,
            ["workaround"] = new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
            ["blocks"] = true,
            ["critical"] = true,
            ["why"] = "the item cannot be proved past it",
            ["duplicates"] = "",
            ["joins"] = "",
        };

        /// <summary>
        /// A build other items' folds broke together, each of which builds without the other: b, made from a tree that holds a's and c's folds, does not build, nor does it without
        /// b's own changes. Its builder is not asked; the engine reports it, naming whose changes broke it, to the triage and through it
        /// to the recovery, whose remedy puts a's file right in the main tree; then b's verify runs again on that tree, builds, and b folds.
        /// Red where b goes on unbuilt, where its builder is asked for a build it cannot mend, or where nobody is told who broke it.
        /// </summary>
        [Fact]
        public async Task ABuildOtherItemsFoldsBroke_IsReportedByTheEngine_NamingThem_AndFixedAtItsRoot_BeforeTheItemThatMeetsItFolds()
        {
            const string B = "rounds#1.items[2]";
            const string Breakers = $"The changes this run folded of {ASaid} and work item 'c' (rounds#1.items[1]) broke it";
            using var temp = new TempDirectory();
            var legs = new TreeLegs([Prices, Rates], (_, _) => false) { Unbuilt = tree => Holds(tree, AWrites, "a\n") && Holds(tree, CWrites) };
            string? main = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("c", "src/c/**", tests: [Prices]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Queue("pre-existing-triage", Completed(Fixes("The build is broken", "src/a/a.txt", "Put a's file right.")));
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "fix", items: [Remedy("mended", "src/a/**", Rates)])));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition?.StartsWith("review", StringComparison.Ordinal) == true)
                        {
                            // Neither of the first two is let go before both are folded: b's tree is made with both.
                            TestWaits.Until(() => Holds(main!, AWrites) && Holds(main!, CWrites));
                        }

                        return Writes(step, ("src/a/**", AWrites, step.Prompt.StartsWith(RemedyBuilt, StringComparison.Ordinal) ? "mended\n" : "a\n"), ("src/c/**", CWrites, "c\n"), ("src/b/**", BWrites, "b\n"));
                    };
                });

            main = kit.Tree.Path;
            await EditWorkflowAsync(kit, lines => WithLineInstead(lines, "maxOpenAgents: 4", "maxOpenAgents: 2"));

            var done = await FixAnsweredAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both"));

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.DoesNotContain(kit.Agents.Of("implementer"), step => step.Prompt.StartsWith(Mend, StringComparison.Ordinal));

            var asked = Assert.Single(kit.Agents.Of("pre-existing-triage")).Prompt;
            Assert.Contains(Breakers, asked, StringComparison.Ordinal);
            Assert.Contains(BuildError, asked, StringComparison.Ordinal);
            _ = Assert.Single(kit.Agents.Of("diagnostician"));
            FoldedOnceBuilt(kit, B, BWrites);
        }

        /// <summary>
        /// A build broken before the run is an older issue that blocks, and one fix serves the two items that meet it side by side: the
        /// engine reports it with no builder asked, one triage and one diagnostician are asked, and once it is fixed at its root each item is
        /// tested again, and folded. Red where an item goes on unbuilt, for its build was red without its changes too, and where each has it fixed.
        /// </summary>
        [Fact]
        public async Task ABuildBrokenBeforeTheRun_IsFixedOnce_ForBothItemsThatMeetIt_ThenEachIsVerifiedAndFolded()
        {
            const string Frame = "src/frame/frame.cs";
            using var temp = new TempDirectory();
            var legs = new TreeLegs([Rates], (_, _) => false) { Unbuilt = tree => !Holds(tree, Frame) };
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**", Rates)])));
                    agents.Queue("pre-existing-triage", Completed(Fixes("The tree does not build", Frame, "Declare the frame.")));
                    agents.Answer = step => step.AgentDefinition == "implementer" && step.Workspace.Worktree is { } tree && step.Prompt.StartsWith(RemedyBuilt, StringComparison.Ordinal)
                        ? Framed(tree)
                        : Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, "b\n"));
                });

            var done = await FixAnsweredAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both"));

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.DoesNotContain(kit.Agents.Of("implementer"), step => step.Prompt.StartsWith(Mend, StringComparison.Ordinal));
            _ = Assert.Single(kit.Agents.Of("pre-existing-triage"));
            _ = Assert.Single(kit.Agents.Of("diagnostician"));
            FoldedOnceBuilt(kit, A, AWrites);
            FoldedOnceBuilt(kit, "rounds#1.items[1]", BWrites);

            static AgentRunResult? Framed(string tree)
            {
                OrchestrationKit.Write(tree, Frame, "frame\n");
                return null;
            }
        }

        /// <summary>
        /// A test an item of the plan names that was red before it is that item's work: its own builder is asked, once, and mends it - no
        /// triage, no diagnostician. Where that builder says its cause is not the item's, in words of its own, it is an older failure that
        /// blocks: fixed at its root first, by a remedy whose own builder mends what its first try leaves red; then the item is tested
        /// again, and folded. Red where the item folds on a test that proves nothing of it, and where the remedy does.
        /// Another issue it tells beside its mending, which only speaks of the test or stands at a test whose name begins as that one's, is
        /// that other issue still.
        /// </summary>
        /// <param name="its">Whether the cause is the item's to mend.</param>
        /// <param name="beside">Where another issue its builder tells stands; null for none.</param>
        [Theory]
        [InlineData(true, null)]
        [InlineData(false, null)]
        [InlineData(true, "docs/notes.md")]
        [InlineData(true, "LongerName")]
        public async Task ATestTheItemNames_RedBeforeIt_IsItsBuildersToMend_AndAnOlderFailureOnceItSaysItIsNot(bool its, string? beside)
        {
            const string Rate = "src/rate/rate.txt";
            using var temp = new TempDirectory();
            var legs = new TreeLegs([Rates], (tree, _) => !Holds(tree, Rate, "right\n") && !Holds(tree, AWrites, "right\n"));
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]))));
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "fix", items: [Remedy("rate", "src/rate/**", Rates)])));
                    agents.Queue("pre-existing-triage", Completed(beside is null ? Fixes("The rate is wrong", Rate, "Put the rate right.") : Unproven(Fixes("The notes are out of date", "docs/notes.md", ""))));
                    agents.Answer = step => step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree ? null
                        : Mends(step) && Holds(tree, AWrites) && !Holds(tree, Rate) ? its ? beside is null ? Wrote(tree, AWrites, "right\n") : MendedAndTold(tree, beside) : NotIts(Rates)
                        : Mends(step) ? Wrote(tree, Rate, "right\n")
                        : step.Prompt.StartsWith(RemedyBuilt, StringComparison.Ordinal) ? Wrote(tree, Rate, "wrong\n")
                        : Writes(step, ("src/a/**", AWrites, "a\n"));
                });

            var ended = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both");
            var done = its ? ended : await FixAnsweredAsync(kit, ended);

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(
                its ? (1, beside is null ? 0 : 1, 0) : (2, 1, 1),
                (kit.Agents.Of("implementer").Count(Mends), kit.Agents.Of("pre-existing-triage").Count, kit.Agents.Of("diagnostician").Count));

            if (!its)
            {
                // Its own words, told by the engine as the one failure every item that meets it means.
                var asked = Assert.Single(kit.Agents.Of("pre-existing-triage")).Prompt;
                Assert.Contains($"The test '{Rates}.Holds' is red", asked, StringComparison.Ordinal);

                // And what it found of the cause is told with it.
                Assert.Contains("The rate the test reads is not written by this item.", asked, StringComparison.Ordinal);
            }
            else if (beside is not null)
            {
                var asked = Assert.Single(kit.Agents.Of("pre-existing-triage")).Prompt;
                Assert.Contains("The notes are out of date", asked, StringComparison.Ordinal);
                Assert.DoesNotContain($"The test '{Rates}.Holds' is red", asked, StringComparison.Ordinal);
            }

            FoldedOnceBuilt(kit, A, AWrites);

            static JsonObject Unproven(JsonObject answer)
            {
                (answer["course"], answer["blocks"], answer["critical"]) = ("unproven", false, false);
                return answer;
            }

            static AgentRunResult MendedAndTold(string tree, string where)
            {
                _ = Wrote(tree, AWrites, "right\n");
                var answer = Implement();
                answer["preExisting"] = new JsonArray(new JsonObject
                {
                    ["title"] = "The notes are out of date",
                    ["description"] = $"Seen while running {Rates}.Holds.",
                    ["where"] = new JsonArray(where == "LongerName" ? $"{Rates}.HoldsTwice" : where),
                    ["evidence"] = new JsonArray($"{Rates}.Holds names them"),
                    ["blocks"] = false,
                    ["reaches"] = "nothing",
                });
                return Completed(answer);
            }
        }

        /// <summary>
        /// Two items of the plan name one test that was red before both: the first to meet it has its builder mend it, and the other waits
        /// for that one's work, its own builder never asked; once it is folded the other's tree takes it in, its tests run again, and it is
        /// folded. No triage, and no second fix. Red where both mend it.
        /// </summary>
        [Fact]
        public async Task ATestTwoItemsName_RedBeforeBoth_IsMendedByTheOne_AndTheOtherWaitsForItsWork()
        {
            using var temp = new TempDirectory();
            const string Right = "right\n";
            var both = 0;
            var met = new TaskCompletionSource();
            var legs = new TreeLegs([Rates], (tree, _) => !Holds(tree, AWrites, Right) && !Holds(tree, BWrites, Right));
            var waited = new System.Collections.Concurrent.ConcurrentBag<string>();
            Kit? run = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        if (!Mends(step))
                        {
                            return Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, "b\n"));
                        }

                        // Mended only once the other's tests are red too, and it waits: its record says for whom.
                        _ = Interlocked.Increment(ref both);
                        TestWaits.Until(() => WaitsOfMends(run!).Any());
                        waited.Add(string.Join("; ", WaitsOfMends(run!)));
                        return Wrote(tree, Holds(tree, AWrites) ? AWrites : BWrites, Right);
                    };
                });

            run = kit;
            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal((1, 0, 0), (both, kit.Agents.Of("pre-existing-triage").Count, kit.Agents.Of("diagnostician").Count));
            Assert.Contains($"to fold its work, which mends '{Rates}.Holds'", Assert.Single(waited), StringComparison.Ordinal);
            FoldedOnceBuilt(kit, A, AWrites);
            FoldedOnceBuilt(kit, "rounds#1.items[1]", BWrites);
        }

        /// <summary>
        /// The item that met the test first is still the one that mends it after a pause: its builder's first repair leaves the test red, its
        /// second breaks off and a person is asked, and the session that takes the run up asks that item's builder again, never the other's,
        /// whose repair was raised before that second one. Red where a session reads only the repairs still to start.
        /// </summary>
        [Fact]
        public async Task ATestTwoItemsName_IsStillMendedByTheOneThatMetItFirst_AfterAPause()
        {
            using var temp = new TempDirectory();
            const string Right = "right\n";
            var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var legs = new TreeLegs([Rates], (tree, _) => !Holds(tree, AWrites, Right) && !Holds(tree, BWrites, Right));
            Kit? run = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        if (!Mends(step))
                        {
                            return Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, "b\n"));
                        }

                        var own = Holds(tree, AWrites) ? AWrites : BWrites;
                        asked.Enqueue(own);

                        if (asked.Count == 1)
                        {
                            // The other's repair is raised, and waits, before this one's second is.
                            TestWaits.Until(() => WaitsOfMends(run!).Any());
                            return null;
                        }

                        return asked.Count == 2 ? new AgentRunResult(AgentRunStatus.Failed, Error: "the session broke off") : Wrote(tree, own, Right);
                    };
                });

            run = kit;
            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both");

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
            Assert.EndsWith(".mend+2", Questions(kit).Open.Single().RaisedBy?.Step, StringComparison.Ordinal);

            var done = await AnswerAsync(kit, "retry");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.True(asked.TryPeek(out var first));
            Assert.Equal([first, first, first], asked);
            Assert.Empty(kit.Agents.Of("pre-existing-triage"));
            FoldedOnceBuilt(kit, A, AWrites);
            FoldedOnceBuilt(kit, "rounds#1.items[1]", BWrites);
        }

        /// <summary>
        /// Where the item that met the test first leaves the run without mending it - its builder says it cannot, and a person skips the
        /// item - the one that waited for its work has its own builder mend the test, and is folded. Red where it waits for ever.
        /// </summary>
        [Fact]
        public async Task ATestTwoItemsName_IsMendedByTheOther_WhereTheOneThatMetItFirstIsSkipped()
        {
            using var temp = new TempDirectory();
            const string Right = "right\n";
            var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var legs = new TreeLegs([Rates], (tree, _) => !Holds(tree, AWrites, Right) && !Holds(tree, BWrites, Right));
            Kit? run = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        if (!Mends(step))
                        {
                            return Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, "b\n"));
                        }

                        var own = Holds(tree, AWrites) ? AWrites : BWrites;
                        asked.Enqueue(own);

                        if (asked.Count > 1)
                        {
                            return Wrote(tree, own, Right);
                        }

                        TestWaits.Until(() => WaitsOfMends(run!).Any());
                        return Completed(Implement(blocked: [Blocked()]));
                    };
                });

            run = kit;
            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both");

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
            Assert.Contains(".item-blocked", Questions(kit).Open.Single().RaisedBy?.Step, StringComparison.Ordinal);

            var done = await AnswerAsync(kit, "skip");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.True(asked.TryPeek(out var first));
            var (item, other) = first == AWrites ? ("rounds#1.items[1]", BWrites) : (A, AWrites);
            Assert.Equal([first, other], asked);
            FoldedOnceBuilt(kit, item, other);
            Assert.False(Holds(kit.Tree.Path, first), "the skipped item's work is in the main tree");
        }

        /// <summary>What the repairs of the run's items wait for, where that is another item's work.</summary>
        private static IEnumerable<string> WaitsOfMends(Kit kit)
            => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps
                .Where(step => step.Instance.EndsWith(".mend", StringComparison.Ordinal))
                .SelectMany(step => step.WaitsOn)
                .Where(wait => wait.Contains("to fold its work", StringComparison.Ordinal));

        /// <summary>Whether <paramref name="step"/> asks a builder to mend what its tests show.</summary>
        private static bool Mends(AgentStepRequest step) => step.Prompt.StartsWith(Mend, StringComparison.Ordinal);

        /// <summary>A builder's answer as it is, with a file written.</summary>
        private static AgentRunResult? Wrote(string tree, string file, string text)
        {
            OrchestrationKit.Write(tree, file, text);
            return null;
        }

        /// <summary>A builder's answer that <paramref name="unit"/>'s red test is none of its item's, in its own words.</summary>
        private static AgentRunResult NotIts(string unit)
        {
            var answer = Implement();
            answer["preExisting"] = new JsonArray(new JsonObject
            {
                ["title"] = "The rate is wrong",
                ["description"] = "The rate the test reads is not written by this item.",
                ["where"] = new JsonArray($"{unit}.Holds"),
                ["evidence"] = new JsonArray("it was red without the item's changes, twice"),
                ["blocks"] = true,
                ["reaches"] = "nothing",
            });
            return Completed(answer);
        }

        /// <summary>
        /// A remedy that cannot mend the failure it is there to fix has the person asked, once, at the bound of its repairs - never each of the
        /// two items that wait for it, and none of them is stuck: once the person has lifted what kept it red, both are tested and folded.
        /// </summary>
        [Fact]
        public async Task ARemedyThatCannotMendItsOwnFailure_AsksThePersonOnce_AndBothItemsThatWaitGoOnAfter()
        {
            const string Rate = "src/rate/rate.txt";
            using var temp = new TempDirectory();
            var lifted = false;
            var legs = new TreeLegs([Rates], (_, _) => !lifted);
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "fix", items: [Remedy("rate", "src/rate/**", Rates)])));
                    agents.Queue("pre-existing-triage", Completed(Fixes("The rate is wrong", Rate, "Put the rate right.")));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        if (Mends(step) && !Holds(tree, Rate))
                        {
                            return NotIts(Rates);
                        }

                        if (step.Prompt.StartsWith(RemedyBuilt, StringComparison.Ordinal) || Mends(step))
                        {
                            OrchestrationKit.Write(tree, Rate, "wrong\n");
                            return null;
                        }

                        return Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, "b\n"));
                    };
                });

            var paused = await FixAnsweredAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both"));

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
            var question = Questions(kit).Open.Single();
            Assert.Contains("recover", question.RaisedBy?.Step ?? string.Empty, StringComparison.Ordinal);
            
            // Three by the remedy's builder, its bound; and one by the item's that met it first, which said it is not its own.
            Assert.Equal(4, kit.Agents.Of("implementer").Count(Mends));

            lifted = true;
            var done = await AnswerAsync(kit, "retry");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            _ = Assert.Single(kit.Agents.Of("pre-existing-triage"));
            _ = Assert.Single(kit.Agents.Of("diagnostician"));
            FoldedOnceBuilt(kit, A, AWrites);
            FoldedOnceBuilt(kit, "rounds#1.items[1]", BWrites);
        }

        /// <summary>
        /// A build whose cause lies outside the repository is put to a person, with the build's own error: the diagnosis says no item can
        /// put it right, the run asks, and once the person has lifted it the item is verified, and folded. Red where the item goes on unbuilt.
        /// </summary>
        [Fact]
        public async Task ABuildBrokenByWhatNoFileHolds_IsPutToAPerson_WithTheBuildsOwnError_AndTheItemWaits()
        {
            using var temp = new TempDirectory();
            var lifted = false;
            var legs = new TreeLegs([Rates], (_, _) => false) { Unbuilt = _ => !lifted };
            var outside = Diagnosis(course: "person", choices: [Choice("Sign in", "the build finds the frame")]);
            outside["summary"] = $"The build needs a sign-in: {BuildError}";
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]))));
                    agents.Queue("pre-existing-triage", Completed(Fixes("The build needs a sign-in", "the build", "A person signs in.")));
                    agents.Queue("diagnostician", Completed(outside));
                    agents.Answer = step => Writes(step, ("src/a/**", AWrites, "a\n"));
                });

            var paused = await FixAnsweredAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both"));

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
            var question = Questions(kit).Open.Single();
            Assert.StartsWith("recover", question.RaisedBy?.Step, StringComparison.Ordinal);
            Assert.Contains(BuildError, string.Join(" ", paused.Details ?? []), StringComparison.Ordinal);
            Assert.DoesNotContain(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Instance == $"{A}.fold" && step.State == nameof(FlowInstanceState.Done));

            lifted = true;
            var done = await AnswerAsync(kit, "retry", null);

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            FoldedOnceBuilt(kit, A, AWrites);
        }

        /// <summary>How the prompt of a remedy's builder begins.</summary>
        private const string RemedyBuilt = "Build this work item. It puts right a failure of this run";

        /// <summary>That <paramref name="item"/> was folded, its verify having failed first and then passed, before its fold.</summary>
        private static void FoldedOnceBuilt(Kit kit, string item, string file)
        {
            var steps = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var fold = Assert.Single(steps, step => step.Instance == $"{item}.fold");
            var last = steps.Last(step => step.Instance.StartsWith($"{item}.verify", StringComparison.Ordinal));

            Assert.Equal((nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done)), (fold.State, last.State));
            Assert.True(last.Output!["passed"]!.GetValue<bool>(), "the item was folded on a build that failed");
            Assert.True(last.Attempt > 1 || last.Visit > 1, "the item's build never failed");
            Assert.True(Holds(kit.Tree.Path, file), "the item's file is not in the main tree");
        }

        /// <summary>
        /// A test the item's own changes broke is proved its own, and its mender mends it: item b's file, as its builder
        /// first writes it, turns RateTests red - item a's test, which b names too. B's verify finds it red; its proof runs
        /// it again in b's tree, red, and twice in a copy without b's own changes, green: b's own, b the owner. The verify
        /// fails, its mend resumes b's builder on the mend prompt, and the builder's repair turns it green: the verify runs
        /// again green, proving nothing, and so does the gate.
        /// </summary>
        [Fact]
        public async Task WhoBrokeATestTheItemsOwnChangesBroke_ItsVerifyProvesItItsOwn_AndItsMenderMendsIt()
        {
            const string B = "rounds#1.items[1]";
            const string BSaid = "work item 'b' (rounds#1.items[1])";
            const string Broken = "broken\n";

            using var temp = new TempDirectory();
            var legs = new TreeLegs([Rates], (tree, unit) => unit == Rates && Holds(tree, BWrites, Broken));
            string? bTree = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        // b's builder breaks its file, and mends it on the mend prompt, in the one worktree its verify runs in.
                        if (step.Prompt.StartsWith(Mend, StringComparison.Ordinal))
                        {
                            if (tree == bTree)
                            {
                                OrchestrationKit.Write(tree, BWrites, "mended\n");
                            }

                            return null;
                        }

                        if (OwnedBy(step) == "src/b/**")
                        {
                            bTree = tree;
                        }

                        return Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, Broken));
                    };
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // b's builder was resumed once, on the mend prompt, in b's own worktree; a's was asked once.
            var builders = kit.Agents.Of("implementer");
            var mended = Assert.Single(builders, step => step.Prompt.StartsWith(Mend, StringComparison.Ordinal));

            Assert.Equal(3, builders.Count);
            Assert.Equal(bTree, mended.Workspace.Worktree);

            // b's verify was red, its own, and went to its mender; it ran again green, proving nothing.
            var verify = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Where(step => step.Instance.StartsWith($"{B}.verify", StringComparison.Ordinal)).ToList();

            Assert.True(verify.Count == 2, $"b's verify was visited {verify.Count} times, not 2: {string.Join(" | ", kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps
                .Where(step => step.Instance.StartsWith($"{B}.", StringComparison.Ordinal) || step.Exit is not (null or HarnessExit.Success) || step.Attempt > 1)
                .Select(step => $"{step.Instance} {step.State} attempt {step.Attempt} exit {step.Exit} taken by {step.HandledBy ?? "none"}: {step.Error}"))}");
            Assert.Equal((nameof(FlowInstanceState.Failed), (int?)HarnessExit.CommandFailed, "mend"), (verify[0].State, verify[0].Exit, verify[0].HandledBy));
            Assert.Equal(nameof(FlowInstanceState.Done), verify[1].State);
            Assert.Null(ProofOf(kit, verify[1]));
            Assert.Equal([(RatesTest, (string?)Rates, FlowProofVerdicts.Own, (string?)B, false, $"{BSaid}'s own: it passed without its changes, twice")], Told(verify[0]));

            var proof = ProofOf(kit, verify[0])!;
            var test = Assert.Single(Assert.Single(proof.Legs, leg => leg.Leg == Leg).Tests);

            Assert.Equal((B, BSaid, true), (proof.Item, proof.ItemSaid, proof.Ended));
            Assert.Equal((RatesTest, (string?)Rates, FlowProofVerdicts.Own, (string?)B, "it passed without its changes, twice"), (test.Test, test.Unit, test.Verdict, test.Owner, test.Why));
            Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed) { InCopy = AgainOutcomes.Red }, test.Runs);
            Assert.Empty(test.Evidence);
            Assert.Empty(test.Candidates);
            Assert.Equal([(null, string.Empty, string.Empty, 0, null), (B, string.Empty, BWrites, 0, (string?)null)], proof.Views.Select(Viewed));
            Assert.Equal(
                [
                    ("run again in the step's own tree, on the build its run made", true),
                    ("in the copy with every change still in it, to tell whether the copy can be trusted, built there", false),
                    ($"without {BSaid}'s own changes, built there", false),
                    ($"without {BSaid}'s own changes, once more on that build", true),
                ],
                proof.Runs.Select(run => (run.Why, run.SkipBuild)));

            // a's verify and the gate were green, and proved nothing.
            Assert.Null(ProofOf(kit, Done(kit, "rounds#1.items[0].verify")));

            var gate = Done(kit, "rounds#1.gate");

            Assert.True(gate.Output!["passed"]!.GetValue<bool>());
            Assert.Null(ProofOf(kit, gate));
        }

        /// <summary>
        /// The same on legs that build and test for real, by the services a command resolves: item b's change makes a price
        /// one cent more, its verify builds its tree and runs the tests the change affects, and they are red. The proof runs
        /// them again there, then builds the copy without b's changes and runs them twice, green: each is b's own, b the
        /// owner of each. The mend puts the price right, and b's verify, and the gate over both items, build and pass.
        /// </summary>
        [Fact]
        public async Task WhoBrokeATest_OnALegThatBuildsAndTestsForReal_IsProvedTheItemsOwn_AndMended()
        {
            const string B = "rounds#1.items[1]";
            const string BSaid = "work item 'b' (rounds#1.items[1])";
            const string Price = "src/Price.cs";
            const string Its = "=> cents;";

            using var temp = new TempDirectory();

            // Real builds, ordered by the times of the files they write: on a clock that steps, they prove nothing.
            using var clock = new ClockWatch();
            var real = new HarnessFactory();
            BuildTools.Need(real.ProcessRunner, "a real build of a test program", "dotnet");
            await using var services = TestRegistrations.Of(new SessionOptions { Command = "test", Prompting = false }, OperationId.New(), output: _ => real.Output).BuildServiceProvider();
            string? bTree = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: services.GetRequiredService<ITestLegs>(),
                builds: services.GetRequiredService<IBuildLegs>(),
                adjust: config =>
                {
                    var shop = AffectedProofTests.Config(real);

                    config.Projects.AddRange(shop.Projects);
                    config.Legs[Leg] = shop.Legs["debug"];
                    config.Toolchains.Clear();

                    foreach (var (path, text) in AffectedProofTests.Files.Where(file => !file.Key.StartsWith("mutations/", StringComparison.Ordinal)))
                    {
                        temp.WriteFile(path, text + "\n");
                    }

                    // Ignored, as a repository ignores its builds; what the harness keeps for itself is added by its own set-up.
                    System.IO.File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
                },
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: ["Shop.CartTests"]), One("b", Price, tests: ["Shop.PriceTests"]))));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        void Priced(string from, string to)
                            => OrchestrationKit.Write(tree, Price, System.IO.File.ReadAllText(Path.Combine(tree, Price)).Replace(from, to, StringComparison.Ordinal));

                        if (step.Prompt.StartsWith(Mend, StringComparison.Ordinal))
                        {
                            if (tree == bTree)
                            {
                                Priced("=> cents + 1;", "=> cents + 0;");
                            }
                        }
                        else if (step.Prompt.Contains("src/a/**", StringComparison.Ordinal))
                        {
                            OrchestrationKit.Write(tree, "src/a/A.cs", "namespace Shop;\n\npublic static class A;\n");
                        }
                        else
                        {
                            bTree = tree;
                            Priced(Its, "=> cents + 1;");
                        }

                        return null;
                    };
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "affectedFrom=both");
            var said = $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)} | {real.StandardError}";

            Assert.True(HarnessExit.Success == done.ExitCode, said);
            Assert.Single(kit.Agents.Of("implementer"), step => step.Prompt.StartsWith(Mend, StringComparison.Ordinal));

            var verify = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Where(step => step.Instance.StartsWith($"{B}.verify", StringComparison.Ordinal)).ToList();

            Assert.True(verify.Count == 2, said);
            Assert.Equal((nameof(FlowInstanceState.Failed), (int?)HarnessExit.CommandFailed, "mend"), (verify[0].State, verify[0].Exit, verify[0].HandledBy));
            Assert.Equal(nameof(FlowInstanceState.Done), verify[1].State);

            // Every test a price reaches, each named b's own; none the change reaches is left out, none beside them said.
            const string Own = $"{BSaid}'s own: it passed without its changes, twice";
            Assert.Equal(
                [
                    ("Shop.CartTests.ATotal_IsTheSum", "Shop.CartTests", FlowProofVerdicts.Own, B, false, Own),
                    ("Shop.PriceTests.APrice_IsItsCents", "Shop.PriceTests", FlowProofVerdicts.Own, B, false, Own),
                    ("Shop.ReportTests.ALine_SaysTheTotal", "Shop.ReportTests", FlowProofVerdicts.Own, B, false, Own),
                ],
                Told(verify[0]).OrderBy(test => test.Test, StringComparer.Ordinal));

            var proof = ProofOf(kit, verify[0])!;

            Assert.True(proof.Ended);
            Assert.Equal([(null, string.Empty, string.Empty, 0, null), (B, string.Empty, Price, 0, (string?)null)], proof.Views.Select(Viewed));
            Assert.All(Assert.Single(proof.Legs).Tests, test => Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed) { InCopy = AgainOutcomes.Red }, test.Runs));

            // The copy is the run's own, and it is where the second build was made.
            Assert.Equal(kit.RunOf().Directory, Path.GetDirectoryName(Path.GetDirectoryName(proof.Views[0].Copy)));
            Assert.Null(ProofOf(kit, Done(kit, "rounds#1.gate")));
        }

        /// <summary>
        /// A test red only with two items' changes together leaves each item green, and the gate says so, naming nobody.
        /// RateTests is red where a tree holds both item a's file and item b's; both items name it. They are built side by
        /// side, each from the main tree as it was before either folded: a's check of its classes - the step before its
        /// fold - waits until b's builder is asked, so b's worktree is made first, and b's builder ends only once a's verify
        /// runs, so the run's record keeps a's choice first. Each verify is green. The gate meets RateTests red in the main
        /// tree, which holds both folds: selected by both items, each green in its own run, it is red only in the combined
        /// code; taking out either item's folded changes makes it pass, so both are needed, and neither is named. Alike where
        /// each item's verify chooses by its changes and the units its plan names, keeping its choice under the item, and
        /// where it is given those units alone, keeping them and how they came out under the item's name: the gate finds
        /// each item, names it, and reads its own result, from either.
        /// </summary>
        /// <param name="affectedFrom">Where each item's verify takes its units from.</param>
        [Theory]
        [InlineData("both")]
        [InlineData("named")]
        public async Task WhoBrokeATestRedOnlyWithTwoItemsChangesTogether_EachItemIsGreen_TheGateSaysCombinedOnly_AndNamesNobody(string affectedFrom)
        {
            const string B = "rounds#1.items[1]";
            const string BSaid = "work item 'b' (rounds#1.items[1])";
            const string GateWhy = $"it was red when run again in the same tree; it is red only with {ASaid}'s and {BSaid}'s changes together: taking out either made it pass, so neither is blamed alone";

            using var temp = new TempDirectory();
            var aVerifies = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            MachineHold? aChecks = null;
            var legs = new TreeLegs([Rates], (tree, unit) => unit == Rates && Holds(tree, AWrites) && Holds(tree, BWrites))
            {
                Running = request =>
                {
                    // a's verify runs in a's worktree, which holds a's file and not b's.
                    if (Holds(request.Directory, AWrites) && !Holds(request.Directory, BWrites))
                    {
                        aVerifies.TrySetResult();
                    }
                },
            };
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: legs,
                builds: legs,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**", tests: [Rates]), One("b", "src/b/**", tests: [Rates]))));
                    agents.Answer = step =>
                    {
                        // b's builder is asked in b's worktree, made already: a may fold now.
                        if (step.AgentDefinition == "implementer" && OwnedBy(step) == "src/b/**")
                        {
                            aChecks!.Open();
                        }

                        return Writes(step, ("src/a/**", AWrites, "a\n"), ("src/b/**", BWrites, "b\n"));
                    };

                    // b's builder ends - and its verify starts - only once a's verify runs.
                    agents.Events = async (step, _) =>
                    {
                        if (step.AgentDefinition == "implementer" && OwnedBy(step) == "src/b/**")
                        {
                            await aVerifies.Task.WaitAsync(Token);
                        }
                    };
                },
                machine: steps => aChecks = steps.Hold("class-closure", run => run.Spelling.StartsWith($"{A}.", StringComparison.Ordinal)));

            var done = await AcceptedRedAsync(kit, await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", $"affectedFrom={affectedFrom}"));

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // Each item's units are kept under the item where it chose by its changes, and under its name where it was given them.
            Assert.Equal(
                affectedFrom == "named" ? [("a", (string?)A), ("b", B)] : [(A, (string?)A), (B, B)],
                kit.Harness.OrchestrationStore.ReadSpeltAffectedTests(kit.RunOf())!.Entries.Select(entry => (entry.Key, entry.Item)));

            // Each item was built once and its verify was green: nothing proved, nothing mended.
            Assert.Equal(["src/a/**", "src/b/**"], kit.Agents.Of("implementer").Select(OwnedBy).Order(StringComparer.Ordinal));
            Assert.Null(ProofOf(kit, Done(kit, $"{A}.verify")));
            Assert.Null(ProofOf(kit, Done(kit, $"{B}.verify")));

            // The gate met it red in the combined code, and named nobody: both items' changes are needed to make it red.
            var gate = Done(kit, "rounds#1.gate");
            var atGate = ProofOf(kit, gate)!;
            var red = Assert.Single(Assert.Single(atGate.Legs, leg => leg.Leg == Leg).Tests);

            // Its why first, whole, so a gate that says otherwise is said in its own words.
            var said = Assert.Single(Told(gate)).Said;

            Assert.True(
                said == $"red only in the combined code: {ASaid} (named), {BSaid} (named), each green in its own run; {GateWhy}",
                $"{said} | evidence: {string.Join("; ", red.Evidence.Select(Reached))} | selection unknown: {red.SelectedUnknown}");
            Assert.Equal(
                [(RatesTest, (string?)Rates, FlowProofVerdicts.Red, (string?)null, true, $"red only in the combined code: {ASaid} (named), {BSaid} (named), each green in its own run; {GateWhy}")],
                Told(gate));
            Assert.Equal(((string?)null, (string?)null, true), (atGate.Item, atGate.ItemSaid, atGate.Ended));
            Assert.Equal((FlowProofVerdicts.Red, (string?)null, GateWhy, true), (red.Verdict, red.Owner, red.Why, red.CombinedOnly));
            Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, null, null) { InCopy = AgainOutcomes.Red }, red.Runs);
            Assert.Equal(
                [
                    (A, ASaid, AffectedSources.Named, 0, (string?)AgainOutcomes.Passed, (string?)null, (string?)$"{A}.verify"),
                    (B, BSaid, AffectedSources.Named, 0, (string?)AgainOutcomes.Passed, (string?)null, (string?)$"{B}.verify"),
                ],
                red.Evidence.Select(Reached));
            Assert.Equal(
                [
                    new FlowProofCandidate(A, ASaid, FlowProofCandidateVerdicts.Needed, $"it passed without {ASaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed),
                    new FlowProofCandidate(B, BSaid, FlowProofCandidateVerdicts.Needed, $"it passed without {BSaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed),
                ],
                red.Candidates);
            Assert.Equal([(null, string.Empty, string.Empty, 0, null), (A, string.Empty, AWrites, 0, (string?)null), (B, string.Empty, BWrites, 0, (string?)null)], atGate.Views.Select(Viewed));
        }

        /// <summary>
        /// While one work item is reviewed another is folded and committed: every step of a review's round works at the commit
        /// the round was told, so it holds nothing of the main tree. A reviewer that starts after the other item's commit is
        /// brought to its own round's commit all the same, and so is each of the round, told apart from the main checkout's
        /// newer one. Red where a reviewer names no commit: the other item's fold waits for the whole review.
        /// </summary>
        [Fact]
        public async Task WhileOneItemIsReviewed_AnotherIsFoldedAndCommitted_AndEveryReviewerStandsAtTheCommitItsRoundWasTold()
        {
            const string B = "rounds#1.items[1]";
            using var temp = new TempDirectory();
            Held? reviewer = null;
            MachineHold? verify = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**"), One("b", "src/b/**"))));
                    agents.Answer = step => Writes(step, ("src/a/**", "src/a/a.cs", "a\n"), ("src/b/**", "src/b/b.cs", "b\n"));
                    reviewer = agents.Hold("reviewer-correctness", step => OwnedBy(step) == "src/a/**");
                },
                machine: steps => verify = steps.Hold("test", run => run.Spelling.StartsWith($"{B}.", StringComparison.Ordinal)));
            var started = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            FlowStepRecord? Of(string step) => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.FirstOrDefault(one => one.Instance == step);

            // a's review is under way, one of its reviewers held; b, built and at its tests till then, is folded and committed on a main tree that has moved on.
            await WhenAsync(() => kit.Agents.Of("reviewer-correctness").Count == 1, () => Shown(kit));
            await kit.Harness.RunGitAsync(kit.Tree.Path, ["commit", "--quiet", "--allow-empty", "-m", "The main tree moved on"], Token);
            verify!.Open();
            await WhenAsync(() => Of($"{B}.checkpoint")?.State == nameof(FlowInstanceState.Done), () => Shown(kit));

            Assert.False(started.IsCompleted);
            reviewer!.Open();

            var done = await started;

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var steps = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var told = steps.Where(step => step.Instance.EndsWith(".review-delta", StringComparison.Ordinal)).ToDictionary(step => step.Instance[..step.Instance.LastIndexOf('.')], step => step.Output!["commit"]!.GetValue<string>());
            var read = steps.Where(step => step.Type == "reason" && step.Agent is not null && told.Keys.Any(round => step.Instance.StartsWith($"{round}.review", StringComparison.Ordinal))).ToList();

            Assert.Equal(2, told.Values.Distinct(StringComparer.Ordinal).Count());
            Assert.Contains(read, step => step.Instance.EndsWith(".review-scope", StringComparison.Ordinal));
            Assert.Contains(read, step => step.Instance.EndsWith(".correctness", StringComparison.Ordinal));
            Assert.All(read, step => Assert.Equal(
                told.Single(round => step.Instance.StartsWith($"{round.Key}.", StringComparison.Ordinal)).Value,
                kit.Harness.OrchestrationStore.ReadAgent(kit.RunOf(), step.Agent!)!.Base));
        }

        /// <summary>
        /// While one work item is built another is folded and committed: a builder works in its own tree, and holds nothing of
        /// the main tree. Red where a step that writes claims a read of the main tree: the other item's fold waits for the
        /// whole build.
        /// </summary>
        [Fact]
        public async Task WhileOneItemIsBuilt_AnotherIsFoldedAndCommitted()
        {
            using var temp = new TempDirectory();
            Held? builder = null;
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan(One("a", "src/a/**"), One("b", "src/b/**"))));
                    agents.Answer = step => Writes(step, ("src/a/**", "src/a/a.cs", "a\n"), ("src/b/**", "src/b/b.cs", "b\n"));
                    builder = agents.Hold("implementer", step => OwnedBy(step) == "src/a/**");
                });
            var started = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            FlowStepRecord? Of(string step) => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.FirstOrDefault(one => one.Instance == step);

            await WhenAsync(() => Of("rounds#1.items[1].checkpoint")?.State == nameof(FlowInstanceState.Done), () => Shown(kit));

            Assert.False(started.IsCompleted);
            Assert.Null(Of("rounds#1.items[0].fold"));
            builder!.Open();

            var done = await started;

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
        }

        /// <summary>The paths each work item of these runs owns.</summary>
        private static readonly string[] OwnedPaths = ["src/a/**", "src/b/**", "src/c/**"];

        /// <summary>The owned paths of the work item whose builder <paramref name="step"/> asks, as its prompt gives them; null where it gives none of these runs' items'.</summary>
        private static string? OwnedBy(AgentStepRequest step)
            => OwnedPaths.SingleOrDefault(owned => step.Prompt.Contains(owned, StringComparison.Ordinal));

        /// <summary>
        /// The builder of the work item <paramref name="step"/> asks writing that item's one file in its own worktree, by the
        /// owned paths its prompt gives; null for every step, which answers as it stands.
        /// </summary>
        private static AgentRunResult? Writes(AgentStepRequest step, params (string Owned, string File, string Text)[] items)
        {
            if (step.AgentDefinition == "implementer" && step.Workspace.Worktree is { } tree && OwnedBy(step) is { } owned)
            {
                var (_, file, text) = items.Single(item => item.Owned == owned);

                OrchestrationKit.Write(tree, file, text);
            }

            return null;
        }

        /// <summary>Whether <paramref name="tree"/> holds <paramref name="file"/> - reading <paramref name="text"/>, its line ends aside, where one is given.</summary>
        private static bool Holds(string tree, string file, string? text = null)
        {
            var path = Path.Combine(tree, file);

            return System.IO.File.Exists(path) && (text is null || System.IO.File.ReadAllText(path).ReplaceLineEndings("\n") == text);
        }

        /// <summary>The run's record of <paramref name="instance"/>, which ended done.</summary>
        private static FlowStepRecord Done(Kit kit, string instance)
        {
            var step = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps, step => step.Instance == instance);

            Assert.Equal(nameof(FlowInstanceState.Done), step.State);
            return step;
        }

        /// <summary>
        /// The proof <paramref name="step"/>, a test step, keeps in its directory, read as the run's report reads it, each instance by its spelling; null
        /// where it keeps none - and the step's output names a record exactly where it keeps one.
        /// </summary>
        private static FlowProof? ProofOf(Kit kit, FlowStepRecord step)
        {
            var (proof, why) = kit.Harness.OrchestrationStore.ReadProofOrWhy(Path.Combine(kit.RunOf().InstanceDirectory(step.Instance, step.Agent), OrchestratorLayout.ProofFileName));

            Assert.Null(why);
            Assert.Equal(proof is not null, step.Output?["proof"]?["record"] is not null);

            return proof is null ? null : SpeltRun.Spelt(proof, SpeltRun.IdsOf(kit.RunOf()));
        }

        /// <summary>What <paramref name="step"/>'s output tells of each red test of its one red leg: the test, its unit, its verdict, its owner, whether it is red only in the combined code, and what the run's red results say of it.</summary>
        private static IReadOnlyList<(string Test, string? Unit, string Verdict, string? Owner, bool CombinedOnly, string Said)> Told(FlowStepRecord step)
        {
            var leg = Assert.Single(step.Output!["red"]!.AsArray())!;

            Assert.Equal(Leg, leg["leg"]!.GetValue<string>());

            return [.. leg["tests"]!.AsArray().Select(test => (
                test!["test"]!.GetValue<string>(),
                test["unit"]?.GetValue<string>(),
                test["verdict"]!.GetValue<string>(),
                test["owner"]?.GetValue<string>(),
                test["combinedOnly"]!.GetValue<bool>(),
                test["said"]!.GetValue<string>()))];
        }

        /// <summary>A reach as a test compares it: its list of steps by how many it holds.</summary>
        private static (string Item, string Name, string Source, int Path, string? Came, string? Verdict, string? By) Reached(FlowProofReach reach)
            => (reach.Item, reach.Name, reach.Source, reach.Path.Count, reach.Came, reach.Verdict, reach.By);

        /// <summary>A view as a test compares it: whose changes it took out, and whose with them, the paths it took them out of, how many it could not, and what it could not tell.</summary>
        private static (string? Without, string Also, string TakenOut, int Untaken, string? Untold) Viewed(FlowProofView view)
            => (view.Without, string.Join(", ", view.Also), string.Join(", ", view.TakenOut), view.Untaken.Count, view.Untold);

        /// <summary>
        /// Legs that run no tool and read the tree each run is given: every unit they list holds one test,
        /// <c>{unit}.Holds</c>, red where <paramref name="red"/> says so of the tree's root and the unit, and passed
        /// elsewhere. A run takes what the engine hands it as the leg service does: the red tests it is asked to run again,
        /// by name; else what the run's work items kept, at the gate - the units they chose on it and the units given every
        /// leg, here one language, or every unit it lists where an item left it whole; else the units named for the work
        /// item whose ask it is given, which its line keeps as its choice, as it keeps the units a step's own names chose
        /// where they are what it is given (<see cref="AffectedTogether.Given"/>); else
        /// the units its filter names; else every unit it lists. Its one departure from the service: an item's changes
        /// choose no unit here, nor leave the leg whole for a doubt - these units hold no test the codebase graph knows -
        /// so only the units named for the item run, as they do for a runner whose tests the graph knows and the changes
        /// reach none of. A run asked to keep each test's outcome - a work item's own, whatever it chose - and one under a
        /// filter keep every test they ran as their reports would name them, as the service keeps them
        /// (<see cref="LegEntry.Reported"/>). A leg built alone builds.
        /// </summary>
        /// <param name="listed">The units the legs list.</param>
        /// <param name="red">Whether a unit's test is red in a tree, by the tree's root and the unit.</param>
        private sealed class TreeLegs(IReadOnlyList<string> listed, Func<string, string, bool> red) : ITestLegs, IBuildLegs
        {
            /// <summary>Told of each run of tests as it starts, where a test orders the run's work by it.</summary>
            public Action<TestLegsRequest>? Running { get; init; }

            /// <summary>Whether a tree does not build, by its root: no test of it runs then. None fails to where a test gives none.</summary>
            public Func<string, bool>? Unbuilt { get; init; }

            /// <summary>Whether an item's own changes choose a unit its step names not, by its tree's root and the unit. None are where a test gives none.</summary>
            public Func<string, string, bool>? Chosen { get; init; }

            /// <inheritdoc/>
            public Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default)
            {
                Running?.Invoke(request);

                var leg = request.LegNames is [{ } named, ..] ? named : Leg;
                var again = request.Again?.Invoke(leg);
                var keeps = request.EachTest || (again is not null ? again.Filters.Count > 0 : request.Filters.Count > 0);
                var given = again is null && request.Together?.Invoke(leg) is { Step: true };
                IReadOnlyList<string> units;
                IReadOnlyList<string> chosen = [];

                if (again is not null)
                {
                    units = [];
                }
                else if (request.Together?.Invoke(leg) is { } together)
                {
                    units = together.Whole ? listed : [.. together.Units.Concat(together.Named).Distinct(StringComparer.Ordinal)];
                }
                else if (request.Affected is { } ask)
                {
                    units = [.. ask.Named.Select(one => one.Unit).Distinct(StringComparer.Ordinal)];
                    chosen = [.. listed.Where(unit => !units.Contains(unit) && Chosen?.Invoke(request.Directory, unit) == true)];
                }
                else
                {
                    units = request.Filters.Count > 0 ? request.Filters : listed;
                }

                IReadOnlyList<DssHarness.Core.Testing.LegRedTest> tests = again?.Tests ?? [.. units.Concat(chosen).Select(unit => new DssHarness.Core.Testing.LegRedTest($"{unit}.Holds", unit))];
                var reds = tests.Where(test => red(request.Directory, test.Unit!)).ToList();

                if (Unbuilt?.Invoke(request.Directory) == true)
                {
                    return Task.FromResult(Ran("test", run, request, NotBuilt(leg)));
                }

                return Task.FromResult(Ran(
                    "test",
                    run,
                    request,
                    new LegEntry
                    {
                        Leg = leg,
                        Verdict = reds.Count == 0 ? LegVerdict.Passed : LegVerdict.Failed,
                        Detail = reds.Count == 0 ? "every test passed" : $"{reds.Count} of {tests.Count} tests red",
                        TailPhase = reds.Count == 0 ? null : "test",
                        Affected = again is null && (request.Affected is not null || given)
                            ? new AffectedLeg(leg, listed.Count, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Named, [], [], [])), .. chosen.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false) { NamedUnits = [.. units.Select(unit => new AffectedNamedUnits(unit, [unit]))] }
                            : null,
                        Red = reds.Count == 0 ? null : new DssHarness.Core.Testing.LegRed(reds),
                        Again = again is null ? null : [.. tests.Select(test => new LegAgainTest(test.Name, test.Unit, reds.Contains(test) ? AgainOutcomes.Red : AgainOutcomes.Passed))],
                        Reported = keeps ? new DssHarness.Core.Testing.LegReported([.. tests.Select(test => test.Name).Distinct(StringComparer.Ordinal)]) : null,
                    }));
            }

            /// <inheritdoc/>
            public Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default)
            {
                var leg = request.LegNames is [{ } named, ..] ? named : Leg;

                return Task.FromResult(Ran("build", run, request, Unbuilt?.Invoke(request.Directory) == true ? NotBuilt(leg) : new LegEntry { Leg = leg, Verdict = LegVerdict.Passed, Detail = "built" }));
            }

            /// <summary>The line of a leg whose build failed, with its first error.</summary>
            private static LegEntry NotBuilt(string leg) => new()
            {
                Leg = leg,
                Verdict = LegVerdict.Failed,
                Detail = "build exited 1",
                TailPhase = "build",
                Digest = DssHarness.Core.Results.ResultDigest.Of([new DssHarness.Core.Results.Diagnostic("csc", "error", "CS0103", BuildError, "src/frame/frame.cs")], [], []),
            };

            /// <summary>The run of <paramref name="command"/> that kept <paramref name="line"/>, its code the line's.</summary>
            private static LegRunResult Ran(string command, RunId run, LegCommandRequest request, LegEntry line)
                => new(command, run, request.Directory, LedgerReport.From([line], 0), line.Verdict == LegVerdict.Passed ? HarnessExit.Success : HarnessExit.CommandFailed, line.Detail, Cancelled: false, Unfinished: [], Details: []);
        }
    }

    /// <summary>The machine steps and the definition check: commits, groups, runs typed at once, sessions ended on a failure, run steps, other companies' models, the pull request's checks and a fold's consent. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class StepsAndDefinition
    {
        /// <summary>
        /// The steps of a run of any number of items - triaged, planned, built, reviewed and audited by the engine's own
        /// runners - read nothing of the run's record of its steps: none opens the run's state, its step log or its record
        /// of affected tests to read, for what a step asks of the run's steps it is handed (<see cref="FlowStepRun.Held"/>),
        /// which the kit holds at each asking to what those records say (<see cref="StepsLogHeld.Asked"/>). Red where a
        /// step reads them, and where no step's runner was looked at - the reads are counted within a step's work alone, so
        /// the steps the run asked are counted too (<see cref="StepsLogHeld.CountingRunsAsked"/>), more than none for each
        /// number of items.
        /// </summary>
        [Fact]
        public async Task TheStepsOfARunOfAnyNumberOfItems_ReadNothingOfTheRunsRecordOfItsSteps()
        {
            foreach (var count in new[] { 1, 3 })
            {
                using var temp = new TempDirectory();
                var files = new StateReadsCounted(new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create()));
                var items = Enumerable.Range(1, count).Select(item => $"i{item.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();
                var kit = await PrepareAsync(temp, agents => agents.Queue("planner", Completed(Plan([.. items.Select(item => One(item, $"src/{item}/**"))]))), files: files);
                var asked = StepsLogHeld.CountingRunsAsked();

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])}");
                Assert.True(kit.Agents.Of("implementer").Count >= count, Shown(kit));
                Assert.True(asked() > 0, $"no step of the run of {count.ToString(System.Globalization.CultureInfo.InvariantCulture)} items was asked of a runner the kit looks at: its reads were counted in no step");
                Assert.Empty(files.Read);
            }
        }

        /// <summary>A file system that names each open to read of a run's record of its steps a step's work makes (<see cref="StepsLogHeld.InAStep"/>).</summary>
        private sealed class StateReadsCounted(IFileSystem inner) : PassThroughFileSystem(inner)
        {
            private readonly Lock _gate = new();
            private readonly List<string> _read = [];

            /// <summary>Each such open, by the file's name.</summary>
            public IReadOnlyList<string> Read
            {
                get
                {
                    lock (_gate)
                    {
                        return [.. _read];
                    }
                }
            }

            public override Stream OpenRead(string path)
            {
                Count(path);
                return base.OpenRead(path);
            }

            public override OpenedPath Opened(string spelt, string directory)
            {
                Count(spelt);
                return base.Opened(spelt, directory);
            }

            public override string CopyToTemporaryFile(string path)
            {
                Count(path);
                return base.CopyToTemporaryFile(path);
            }

            public override void CopyFile(string source, string destination, bool overwrite = false)
            {
                Count(source);
                base.CopyFile(source, destination, overwrite);
            }

            private void Count(string path)
            {
                if (StepsLogHeld.InAStep && Path.GetFileName(path) is OrchestratorLayout.FlowFileName or OrchestratorLayout.StepsFileName or OrchestratorLayout.AffectedTestsFileName)
                {
                    lock (_gate)
                    {
                        _read.Add(Path.GetFileName(path));
                    }
                }
            }
        }

        /// <summary>
        /// The flow's commits, worked by the engine's own commit runner: a commit step with no fold upstream of it
        /// uncommitted ends done, committed false, and runs no git at all; and of two commit steps in one flow the first
        /// takes the fold before it and the second only what was folded after it, each with its own message of the checks
        /// its part of the run carried.
        /// </summary>
        [Fact]
        public async Task ACommitStepWithNoFoldUpstreamOfItUncommitted_EndsDoneCommittedFalseRunningNoGit_AndOfTwoCommitSteps_TheSecondStagesOnlyTheFoldsAfterTheFirst()
        {
            // Nothing owed, no intent untold: both of the flow's commits are done, committed false, and the tree stands
            // where the run found it - no git of the run's own ran.
            using (var nothing = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    nothing,
                    commits: true,
                    script: agents => agents.Queue("implementer", Completed(Implement())));

                var before = await kit.Harness.GitClient.ResolveCommitAsync(kit.Tree.Path, "HEAD", Token);
                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var commits = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Where(step => step.Instance == "final-commit" || step.Instance.EndsWith(".checkpoint", StringComparison.Ordinal)).ToList();

                Assert.All(commits, commit => Assert.Equal(nameof(FlowInstanceState.Done), commit.State));
                Assert.All(commits, commit => Assert.False(commit.Output!["committed"]!.GetValue<bool>()));
                Assert.Equal(before, await kit.Harness.GitClient.ResolveCommitAsync(kit.Tree.Path, "HEAD", Token));
            }

            // The item's fold before the first commit, and the notes' folded after it: the checkpoint takes the one, the
            // final commit the other, each committed on its own message.
            using (var folded = new TempDirectory())
            {
                MachineHold itemFold = null!;
                MachineHold notesFold = null!;
                var kit = await PrepareAsync(
                    folded,
                    commits: true,
                    script: agents => agents.Queue("implementer", Completed(Implement())),
                    machine: steps =>
                    {
                        itemFold = steps.Hold("fold", run => run.Spelling == "rounds#1.items[0].fold");
                        notesFold = steps.Hold("fold", run => run.Spelling == "notes-fold");
                    });

                var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
                var runDirectory = Path.Combine(kit.Tree.Path, ".orchestrators", "r1");

                var run = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                // The run stands held at its item's fold: the ledger's entry for it is written while it stands - the
                // tree holding what the fold wrote - and the fold is let go, the checkpoint after it owing what it left.
                await WhenAsync(() => kit.Steps.Of("fold").Any(fold => fold.Instance == "rounds#1.items[0].fold"), () => $"the run never reached its item's fold | {Shown(kit)}");

                var itemEntry = await ledger.IntendAsync(
                    kit.RunOf(),
                    kit.Tree.Path,
                    SpeltRun.IdOf(kit.RunOf(), "rounds#1.items[0].fold"),
                    attempt: 1,
                    "fold",
                    "a1",
                    new AgentPlanned([], [], [], [], null) { Written = ["src/one/one.cs"] },
                    FlowOwnChanges.None,
                    SpeltRun.IdsOf(kit.RunOf()),
                    Token);
                OrchestrationKit.Write(kit.Tree.Path, Path.Combine("src", "one", "one.cs"), "the item's folded work\n");
                await OrchestrationKit.WrittenAsync(ledger, kit.RunOf(), kit.Tree.Path, itemEntry);
                ledger.Settle(kit.RunOf(), itemEntry, 0);
                itemFold.Open();

                // The notes' fold is held next, past the checkpoint: what it owes the final commit is folded after the
                // first commit took the item's work.
                await WhenAsync(
                    () => (kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps ?? []).Any(step => step.Instance == "notes-fold"),
                    () => $"the run never reached its notes' fold | {Shown(kit)}");

                var notesEntry = await ledger.IntendAsync(
                    kit.RunOf(),
                    kit.Tree.Path,
                    SpeltRun.IdOf(kit.RunOf(), "notes-fold"),
                    attempt: 1,
                    "fold",
                    "notes",
                    new AgentPlanned([], [], [], [], null) { Written = ["docs/handoff.md"] },
                    FlowOwnChanges.None,
                    SpeltRun.IdsOf(kit.RunOf()),
                    Token);
                OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "handoff.md"), "# Handoff\n");
                await OrchestrationKit.WrittenAsync(ledger, kit.RunOf(), kit.Tree.Path, notesEntry);
                ledger.Settle(kit.RunOf(), notesEntry, 0);
                notesFold.Open();

                var done = await run;

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var flowed = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf());

                Assert.True(flowed is not null, Shown(kit));

                var checkpoint = flowed!.Steps.Single(step => step.Instance == "rounds#1.items[0].checkpoint");
                var final = flowed.Steps.Single(step => step.Instance == "final-commit");

                Assert.Equal((nameof(FlowInstanceState.Done), true, "src/one/one.cs"), (checkpoint.State, checkpoint.Output!["committed"]!.GetValue<bool>(), checkpoint.Output!["paths"]!.AsArray().Single()!.GetValue<string>()));
                Assert.Equal((nameof(FlowInstanceState.Done), true, "docs/handoff.md"), (final.State, final.Output!["committed"]!.GetValue<bool>(), final.Output!["paths"]!.AsArray().Single()!.GetValue<string>()));

                var log = await kit.Harness.RunGitAsync(kit.Tree.Path, ["log", "--format=%B---", "-3"], Token);
                var messages = string.Join("\n", log.StandardOutput).Split("---", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                Assert.Contains("Committed when the item was folded", messages[1], StringComparison.Ordinal);
                Assert.Contains("planning#1.check (validate-plan) in the main tree: passed", messages[1], StringComparison.Ordinal);
                Assert.Contains(": handoff and deferrals", messages[0], StringComparison.Ordinal);
                Assert.Contains("Checked since the last commit:", messages[0], StringComparison.Ordinal);
                Assert.Contains("rounds#1.self-audit (independent) in the main tree: done", messages[0], StringComparison.Ordinal);
                Assert.DoesNotContain("planning#1.check (", messages[0], StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// A member of a group that fails with nothing in the group to handle it: the group ends failed with that member's
        /// code, its own failure policy - recover - taking what no handler took, and the recovery's retry runs the work
        /// again to its end. A pull request step that names a base makes the orientation's base branch it, and the checks
        /// are read there. And the definition's check refuses a step named with a word a definition reads for its own, and
        /// a read of <c>carried</c> outside a commit step.
        /// </summary>
        [Fact]
        public async Task AGroupWhoseMemberFailsWithNothingToHandleIt_EndsFailedWithItsMembersCode_AndItsOwnFailurePolicyTakesIt_APullRequestStepNamingABase_IsTheRunsBaseBranch_AndTheDefinitionCheckRefusesAStepNamedForAReadAndCarriedOutsideACommit()
        {
            // A fold refused for a path, raising no question: no handler in the item's group takes it - the reconciler
            // waits on a question it never asked - so the group ends failed with the fold's code and its own onFailure,
            // and the recovery reads the failure and runs the work again.
            using (var unhandled = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    unhandled,
                    script: agents =>
                    {
                        agents.Queue("implementer", Completed(Implement()));
                        agents.Queue("diagnostician", Completed(Diagnosis(course: "retry", summary: "The fold was refused for a path, and nothing in the item's group took it")));
                    },
                    machine: steps => steps.Queue(
                        "fold",
                        FlowStepResult.Standing(new FlowDryRun(
                            RequestStanding.Refused,
                            [],
                            [],
                            [RefusalKind.Other],
                            "a path the fold was refused for")
                        {
                            Agent = "a1",
                            OfItsChange = true,
                        })));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
                var folds = flow.Where(step => step.Instance.EndsWith(".fold", StringComparison.Ordinal)).ToList();

                Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.Refused, null, null), (folds[0].State, folds[0].Exit, folds[0].EndedByQuestion, folds[0].HandledBy));
                Assert.Equal((nameof(FlowInstanceState.Done), "rounds#1.items[0].fold+2"), (flow.Single(step => step.Instance == "rounds#1.items[0].fold+2").State, flow.Single(step => step.Instance == "rounds#1.items[0].fold+2").Instance));
                // Nothing in the item's group handled it - its reconciler waits on a question the fold never asked - so the
                // item ended failed with the fold's code, and its own onFailure took it: the recovery read the failure and
                // answered retry, which ran the fold again.
                Assert.Contains(flow, step => step.Instance == "rounds#1.items[0].recover" && step.State == nameof(FlowInstanceState.Done));
                Assert.Contains(flow, step => step.Instance == "rounds#1.items[0].reconcile" && step.State == nameof(FlowInstanceState.Skipped));
                Assert.Contains("fold", kit.Agents.Of("diagnostician")[0].Prompt, StringComparison.Ordinal);
            }

            // A pull request step that names a base: the orientation's base branch is it, and the checks are read there -
            // one that names none keeps the remote's default, as the run over the trunk remote already showed.
            using (var based = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    based,
                    ground: new Ground(Remote: true, Ci: true),
                    script: agents => agents.Queue("implementer", Completed(Implement())));

                await EditWorkflowAsync(kit, lines =>
                {
                    var at = Array.IndexOf(lines, "    type: pull-request");

                    return [.. lines[..at], "    base: release-branch", .. lines[at..]];
                });

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var orient = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "orient");

                Assert.Equal("release-branch", orient.Output!["baseBranch"]!.GetValue<string>());
                Assert.Equal("release-branch", kit.Steps.Of("ci-read").Single().Step.Branch);
            }

            // The definition's check refuses a step named with a word a definition reads for its own, and a read of
            // carried outside a commit step.
            using (var reserved = new TempDirectory())
            {
                var kit = await PrepareAsync(reserved);
                var check = () => new WorkflowValidationService(
                    kit.Harness.ContextLoader,
                    kit.Harness.FileSystem,
                    kit.Harness.Platform,
                    new DssHarness.Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform),
                    DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild).CheckAsync(reserved.Path, WorkflowTemplates.ShippedWorkflowName, Token);

                await EditWorkflowAsync(
                    kit,
                    lines =>
                    {
                        var at = Array.IndexOf(lines, "  - name: pr");

                        return [.. lines[..at], "  - name: outcome", "    type: pause", "    question: x", .. lines[at..]];
                    });

                var named = await check();

                Assert.False(named.Passed);
                Assert.Contains("a word a definition reads for its own", string.Join("; ", named.Workflows.SelectMany(workflow => workflow.Lines)), StringComparison.Ordinal);

                await EditWorkflowAsync(
                    kit,
                    lines => [.. lines.Select(line => line.Trim() == "title: '{intake.triage.title}'" ? "    title: '{carried.ran}'" : line)]);

                var carried = await check();

                Assert.False(carried.Passed);
                Assert.Contains("is no commit step", string.Join("; ", carried.Workflows.SelectMany(workflow => workflow.Lines)), StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Two runs typed at once in one repository: one runs and the other is refused 13, nothing made for it. A run that
        /// waits on a question holds nothing of the tree: another run starts and runs to its end while it waits, and the
        /// name it took is refused another start. While that other run is unfinished, a resume and an answer of the waiting
        /// run are each refused 13, the question left as it stood - and once the tree is free again the answer goes on with
        /// the run. An answer naming a question already answered, and one a later session asked again, are each refused 13
        /// and change nothing.
        /// </summary>
        [Fact]
        public async Task TwoRunsTypedAtOnceInOneRepository_OneRunsAndTheOtherIsRefused13_ANameTakenIsRefused_AndARunWaitingAtAQuestionHoldsNothingOfTheTree_UntilAnotherRunIsUnfinished_AResumeAndAnAnswerOfItAreRefusedToo_AndAnAnswerNamingAnAnsweredOrAReAskedQuestionIsRefused13()
        {
            // Two starts at once: the one that takes the repository's section runs; the other is refused, and nothing is
            // made for it.
            using (var together = new TempDirectory())
            {
                MachineHold held = null!;
                var kit = await PrepareAsync(together, machine: steps => held = steps.Hold("fold"));

                var one = StartAsync(kit, "request=Ship it.", "preapproved=yes");
                var two = StartAsync(kit, "request=Ship it.", "preapproved=yes");
                var refused = await Task.WhenAny(one, two).WaitAsync(Bound, Token);
                var running = refused == one ? two : one;

                Assert.Equal(HarnessExit.Refused, (await refused).ExitCode);
                Assert.Contains("of this repository is unfinished", (await refused).Message, StringComparison.Ordinal);
                Assert.Equal(["r1"], [.. Directory.GetDirectories(Path.Combine(together.Path, ".orchestrators")).Select(Path.GetFileName)]);

                held.Open();

                var done = await running.WaitAsync(Bound, Token);

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");
            }

            // A run that waits on its question holds nothing of the tree: another run starts under it - the name the first
            // took refused a new start - runs to its end while the first waits, and while it runs, a resume and an answer of
            // the waiting run are each refused, the question left open as it stood. Once the tree is free, the answer goes
            // on with the waiting run.
            using (var temp = new TempDirectory())
            {
                MachineHold held = null!;
                var kit = await PrepareAsync(temp, machine: steps => held = steps.Hold("fold"));

                var waiting = await StartAsync(kit, "request=Ship the orders report.");

                Assert.Equal(FlowExit.Paused, waiting.ExitCode);
                var approval = Questions(kit).Open.Single();

                var taken = await kit.Service.RunAsync(kit.Tree.Path, WorkflowTemplates.ShippedWorkflowName, run: "r1", ["request=Ship it.", "preapproved=yes"], json: false, cancellationToken: Token).WaitAsync(Bound, Token);

                Assert.Equal(HarnessExit.Refused, taken.ExitCode);
                Assert.Contains("run 'r1' exists", taken.Message, StringComparison.Ordinal);
                Assert.Contains("Nothing was changed", taken.Message, StringComparison.Ordinal);

                var second = StartAsync(kit, "request=Ship it.", "preapproved=yes");
                CommandOutcome? secondOutcome = null;
                await WhenAsync(
                    () => kit.Steps.Of("fold").Count == 1 || (second.IsCompleted && (secondOutcome = second.Result).ExitCode != HarnessExit.Success),
                    () => $"{Shown(kit)} || second: {(second.IsCompleted ? $"{second.Result.ExitCode}: {second.Result.Message}" : "still running")}");
                Assert.Null(secondOutcome);

                var refusedResume = await ResumeAsync(kit);

                Assert.Equal(HarnessExit.Refused, refusedResume.ExitCode);
                Assert.Contains("run 'r2' of this repository is unfinished (running; owned by a live engine)", refusedResume.Message, StringComparison.Ordinal);

                var refusedAnswer = await AnswerAsync(kit, "approve");

                Assert.Equal(HarnessExit.Refused, refusedAnswer.ExitCode);
                Assert.Contains("run 'r2' of this repository is unfinished", refusedAnswer.Message, StringComparison.Ordinal);
                Assert.Equal("open", Questions(kit).Of(approval.Id)!.State);

                held.Open();

                Assert.True(HarnessExit.Success == (await second).ExitCode, $"{(await second).Message} | {Shown(kit)}");

                // The question the run answered once is answered: an answer naming it is refused, and nothing changes.
                var answered = await AnswerAsync(kit, "approve");

                Assert.True(HarnessExit.Success == answered.ExitCode, $"{answered.Message} | {Shown(kit)}");

                var namedAgain = await AnswerOneAsync(kit, approval.Id, "approve");

                Assert.Equal(HarnessExit.Refused, namedAgain.ExitCode);
                Assert.Equal($"question '{approval.Id}' of run 'r1' is answered", namedAgain.Message);
            }
        }

        /// <summary>
        /// A resume after a session that ended on a failure nothing handled runs that very step again, as a new attempt of
        /// its visit; one a fail answer ended, one a handler took, and one passed over by onFailure: continue, a resume
        /// runs none of them again - each stands as its settlement left it, and only what a stop stopped runs again.
        /// </summary>
        [Fact]
        public async Task ARunWhoseSessionEndedOnAFailureNothingHandled_RunsThatStepAgainAtTheResume_AndOneAFailAnswerEnded_OneAHandlerTook_AndOnePassedOverByContinue_AResumeRunsNoneOfThemAgain()
        {
            // Nothing handled it - its policy says stop - so the session ended on it: the resume runs that very step
            // again, a new attempt of its visit, and the run goes on to its end.
            using (var unhandled = new TempDirectory())
            {
                var kit = await PrepareAsync(unhandled, machine: steps => steps.Queue("fold", MachineSteps.Red(30, "the fold is refused")));

                await EditWorkflowAsync(
                    kit,
                    Path.Combine("item-pipeline", "item-pipeline.yml"),
                    lines => [.. lines.Select((line, at) => line.Trim() == "onFailure: '{input.failTo}'" && at > 0 && lines[at - 1].Trim() == "when: \"(item-blocked.answer ?? 'continue') != 'skip'\"" ? "    onFailure: stop" : line)]);

                var failed = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(HarnessExit.CommandFailed, failed.ExitCode);
                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                var fold = flow.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal(nameof(FlowInstanceState.Failed), fold.State);
                Assert.Equal(30, fold.Exit);

                var done = await ResumeAsync(kit);

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");
                flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                fold = flow.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal(nameof(FlowInstanceState.Done), fold.State);
                Assert.Equal(2, kit.Steps.Of("fold").Count(run => run.Instance == "rounds#1.items[0].fold"));
            }

            // A fail answer ended it: the step stands failed as the answer left it, and a resume runs nothing of it again.
            using (var answered = new TempDirectory())
            {
                var kit = await PrepareAsync(answered, machine: steps => steps.Queue("fold", MachineSteps.Red(30, "the fold is refused")));

                await EditWorkflowAsync(
                    kit,
                    Path.Combine("item-pipeline", "item-pipeline.yml"),
                    lines => [.. lines.Select((line, at) => line.Trim() == "onFailure: '{input.failTo}'" && at > 0 && lines[at - 1].Trim() == "when: \"(item-blocked.answer ?? 'continue') != 'skip'\"" ? "    onFailure: pause" : line)]);

                var asked = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(FlowExit.Paused, asked.ExitCode);
                var failure = await WhenOpenAsync(kit, question => question.Kind == "failure");

                var ended = await AnswerOneAsync(kit, failure.Id, "abort");

                Assert.Equal(HarnessExit.Cancelled, ended.ExitCode);
                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                var fold = flow.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal((nameof(FlowInstanceState.Paused), nameof(FlowRunStatus.Stopped)), (fold.State, flow.Status));

                var resumed = await ResumeAsync(kit);

                Assert.Equal(HarnessExit.Refused, resumed.ExitCode);
                flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                fold = flow.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal(nameof(FlowInstanceState.Paused), fold.State);
                Assert.Single(kit.Steps.Of("fold"), run => run.Instance == "rounds#1.items[0].fold");
            }

            // A handler took it - the reconcile of a fold conflict - and the fold ran again as its redirect drew it; a
            // stop later ended the session, and the resume runs what the stop stopped alone: none of the settled failure
            // runs again.
            using (var handled = new TempDirectory())
            {
                MachineHold held = null!;
                var kit = await PrepareAsync(
                    handled,
                    ground: new Ground(Remote: true),
                    machine: steps =>
                    {
                        steps.Queue(
                            "fold",
                            FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "the fold found a conflict") { Agent = "a1" }));
                        held = steps.Hold("pull-request");
                    });

                var stopping = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");
                CommandOutcome? stoppedOutcome = null;
                await WhenAsync(
                    () => kit.Steps.Of("pull-request").Count == 1 || (stopping.IsCompleted && (stoppedOutcome = stopping.Result).ExitCode != HarnessExit.Success),
                    () => $"{Shown(kit)} || run: {(stopping.IsCompleted ? $"{stopping.Result.ExitCode}: {stopping.Result.Message}" : "still running")}");
                Assert.Null(stoppedOutcome);

                var before = kit.Steps.Of("fold").Count;
                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                var settled = flow.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal(nameof(FlowInstanceState.Failed), settled.State);
                Assert.Equal("reconcile", settled.HandledBy);

                var stopped = await StopAsync(kit);
                var outcome = await stopping;

                Assert.True(HarnessExit.Cancelled == outcome.ExitCode, $"{outcome.Message} | {Shown(kit)}");

                held.Open();

                var done = await ResumeAsync(kit);

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");
                Assert.Equal(before, kit.Steps.Of("fold").Count);
                flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                Assert.DoesNotContain(flow.Steps, step => step.Instance.StartsWith("rounds#1.items[0].fold+", StringComparison.Ordinal) && step.State != nameof(FlowInstanceState.Done));
                Assert.Equal(2, kit.Steps.Of("pull-request").Count);
            }

            // Passed over by onFailure: continue: the catch-up of the same reconcile fails and its failure is passed over
            // - the reconcile settles, the run goes on, and a stop later ended the session; the resume runs none of it
            // again.
            using (var passed = new TempDirectory())
            {
                MachineHold held = null!;
                var kit = await PrepareAsync(
                    passed,
                    ground: new Ground(Remote: true),
                    machine: steps =>
                    {
                        steps.Queue(
                            "fold",
                            FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "the fold found a conflict") { Agent = "a1" }));
                        steps.Queue("refresh", MachineSteps.Red(30, "the catch-up is red"));
                        held = steps.Hold("pull-request");
                    });

                var stopping = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");
                CommandOutcome? stoppedOutcome = null;
                await WhenAsync(
                    () => kit.Steps.Of("pull-request").Count == 1 || (stopping.IsCompleted && (stoppedOutcome = stopping.Result).ExitCode != HarnessExit.Success),
                    () => $"{Shown(kit)} || run: {(stopping.IsCompleted ? $"{stopping.Result.ExitCode}: {stopping.Result.Message}" : "still running")}");
                Assert.Null(stoppedOutcome);

                var before = kit.Steps.Of("refresh").Count;
                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                var catchUp = flow.Steps.Single(step => step.Instance.EndsWith(".reconcile.catch-up", StringComparison.Ordinal));

                Assert.Equal(nameof(FlowInstanceState.Failed), catchUp.State);
                Assert.Equal(nameof(FlowInstanceState.Done), flow.Steps.Single(step => step.Instance == "rounds#1.items[0].fold+2").State);

                var stopped = await StopAsync(kit);
                var outcome = await stopping;

                Assert.True(HarnessExit.Cancelled == outcome.ExitCode, $"{outcome.Message} | {Shown(kit)}");

                held.Open();

                var done = await ResumeAsync(kit);

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");
                Assert.Equal(before, kit.Steps.Of("refresh").Count);
                Assert.Equal(2, kit.Steps.Of("pull-request").Count);
            }
        }

        /// <summary>
        /// A run step whose runner says writesTree is refused by the definition check where it stands on the main tree, and
        /// placed in an agent's worktree it runs as any step does; and a definition whose longest .legs copy path is past
        /// the machine's budget is refused at the start, nothing made for it.
        /// </summary>
        [Fact]
        public async Task ARunStepWhoseRunnerWritesTheTree_IsRefusedOnTheMainTreeByTheDefinitionCheck_AndRunsInAnAgentsWorktree_AndADefinitionWhoseLongestLegsPathIsPastTheBudget_IsRefusedAtTheStart()
        {
            // On the main tree, the definition's check refuses it; in an agent's worktree, the same step runs.
            using (var tree = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    tree,
                    ground: new Ground(Legs: true),
                    adjust: config => config.PredefinedRunners["corpus"] = new RunnerConfig
                    {
                        Legs = ["local"],
                        WritesTree = true,
                        Phases = [new RunnerPhase { Name = "one", Command = ["dotnet", "--version"] }],
                    });

                await EditWorkflowAsync(
                    kit,
                    lines =>
                    {
                        var at = Array.IndexOf(lines, "  - name: pr");

                        return [.. lines[..at], "  - name: corpus", "    type: run", "    runner: corpus", .. lines[at..]];
                    });

                var refused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
                Assert.Contains("runs 'corpus', which writes the tree (writesTree), on the main tree", string.Join("; ", refused.Details ?? []), StringComparison.Ordinal);

                // The corpus step comes out of the flow's own file, where the first edit put it, and goes into the item
                // pipeline beside the alternatives.
                await EditWorkflowAsync(
                    kit,
                    lines =>
                    {
                        var top = Array.IndexOf(lines, "  - name: corpus");

                        return [.. lines[..top], .. lines[(top + 3)..]];
                    });
                await EditWorkflowAsync(
                    kit,
                    Path.Combine("item-pipeline", "item-pipeline.yml"),
                    lines =>
                    {
                        var at = Array.FindIndex(lines, line => line.Trim() == "- name: redo");

                        return [.. lines[..at], "  - name: corpus", "    type: run", "    runner: corpus", "    in: item-agent", "    dependsOn: [item-agent]", .. lines[at..]];
                    });

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
                var corpus = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].corpus");

                Assert.Equal(nameof(FlowInstanceState.Done), corpus.State);
            }

            // The longest .legs copy a leg step of the definition may keep is past the machine's budget: the start itself
            // is refused, and nothing of a run is made.
            using (var deep = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    deep,
                    ground: new Ground(Legs: true),
                    adjust: config =>
                    {
                        var local = config.Legs["local"];
                        var configName = new string('c', 400);

                        config.Legs["deep"] = new LegConfig
                        {
                            Os = local.Os,
                            Processor = local.Processor,
                            Toolchain = local.Toolchain,
                            Config = configName,
                            LocalCopy = true,
                        };
                        config.BuildConfigs[configName] = new BuildConfiguration { DotnetConfiguration = "Debug" };
                    });

                var refused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(HarnessExit.Refused, refused.ExitCode);
                Assert.Contains("would work in paths too long for this machine", refused.Message, StringComparison.Ordinal);
                Assert.EndsWith(" Nothing was made.", refused.Message, StringComparison.Ordinal);
                Assert.False(Directory.GetDirectories(Path.Combine(deep.Path, ".orchestrators")).Any(directory => Path.GetFileName(directory) == "r1"), "a run was made for a start the budget refuses");
            }
        }

        /// <summary>
        /// Claude Code as npm has it, through a run of the shipped flow: a definition on another company's models looks
        /// for neither npm nor Claude Code - npm sits ready and nothing asks it; one whose steps reach Claude through the
        /// client that starts a program, with npm off the PATH, is refused with its sentence naming the step; and one where
        /// only a fallback needs the client is not refused - the run says so and passes that fallback over.
        /// </summary>
        [Fact]
        public async Task ADefinitionOnAnotherCompanysModels_LooksForNeitherNpmNorClaudeCode_OneWhoseStepsNeedTheClientIsRefusedItsSentenceNamingTheStep_AndOneWhereOnlyAFallbackNeedsIt_IsNotRefusedButPassesItOver()
        {
            // Another company's models alone: npm sits ready with the package, and no step of the run looks at it.
            using (var other = new TempDirectory())
            using (var ready = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.360", program: "2.1.360"))
            {
                var kit = await PrepareAsync(
                    other,
                    adjust: config =>
                    {
                        foreach (var model in config.Providers.Single(entry => entry.Name == "anthropic").Models)
                        {
                            model.Tiers.Clear();
                        }

                        foreach (var tier in config.TierConfig.Values)
                        {
                            tier.RemoveAll(listed => listed.StartsWith("claude-", StringComparison.Ordinal));
                        }
                    },
                    updates: ready.Service());

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
                Assert.Empty(ready.Runner.Ran);
            }

            // The steps reach Claude through the client that starts a program, and no npm is on the PATH: the first reason
            // step is refused with its own sentence naming the step, and its policy asks a person.
            using (var refusing = new TempDirectory())
            using (var none = new ClaudeCodeUpdateServiceTests.Kit(npm: false))
            {
                var kit = await PrepareAsync(refusing, updates: none.Service());

                var paused = await StartAsync(kit, "request=Ship the orders report.");

                Assert.Equal(FlowExit.Paused, paused.ExitCode);
                var failure = Questions(kit).Open.Single(question => question.Kind == "failure");

                Assert.Contains("needs a Claude model through the client 'claude-code' (step 'intake.triage')", failure.ProblemShown!.Happened, StringComparison.Ordinal);
                Assert.Contains("no npm is on the PATH", failure.ProblemShown.Happened, StringComparison.Ordinal);

                var triage = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "intake.triage");

                Assert.Equal((nameof(FlowInstanceState.Paused), 14), (triage.State, triage.Exit));
            }

            // Only a fallback needs the client: the run is not refused - it says so and passes that fallback over, and
            // every step is served by the first model of its tier.
            using (var fallback = new TempDirectory())
            using (var none = new ClaudeCodeUpdateServiceTests.Kit(npm: false))
            {
                var kit = await PrepareAsync(
                    fallback,
                    adjust: config =>
                    {
                        // Each tier the flow's steps work on names its Z.AI model first and its Claude model after it.
                        foreach (var tier in new[] { "best", "balanced", "high", "fast" })
                        {
                            var zai = ZaiModelOf(tier);

                            config.TierConfig[tier] = [zai, .. config.TierConfig[tier].Where(code => code != zai)];
                        }
                    },
                    updates: none.Service());

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            }
        }

        /// <summary>
        /// The closing sweep of the class: the flow run once with every step served by the fake claude and once with every
        /// step served by the fake provider, each run to its end - every launch on the model its tier names by id, the
        /// fallback never asked where the first serves, each reason step's kept policy naming its whole running order with
        /// the key's name alone, and each step's stream holding the turns of its own conversation in order.
        /// </summary>
        [Fact]
        public async Task TheFlowRunOnceWithEveryStepOnTheFakeClaude_AndOnceWithEveryStepOnTheFakeProvider_EachRunToItsEnd_ItsLaunchesOnTheModelItsTierNames_ItsPolicyNamingItsOrder_AndEachStepsStreamHoldingItsOwnConversation()
        {
            AgentRunner Walking(HarnessFactory harness, WalkingClient claude, WalkingClient glm)
                => new([claude, glm], harness.FileSystem, harness.Platform, TimeProvider.System);

            AgentRunResult Answer(AgentRun run)
                => run.Output?.Name switch
                {
                    "triage" => Completed(Triage()),
                    "plan" => Completed(Plan(One())),
                    "plan-audit" => Completed(Audit()),
                    "implement" => Completed(Implement()),
                    "review-scope" => Completed(Scope()),
                    "review" => Completed(Review()),
                    "self-audit" => Completed(SelfAudit(clean: true)),
                    "summary" => Completed(Scribe()),
                    _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"),
                };

            // Every step on the fake claude: the tiers name Claude first, npm holds the package, and no launch falls back.
            using (var claude = new TempDirectory())
            using (var ready = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.360", program: "2.1.360"))
            {
                WalkingClient client = null!;
                var kit = await PrepareAsync(
                    claude,
                    walking: harness => Walking(harness, client = new WalkingClient("claude-code", Answer), new WalkingClient("glm", Answer)),
                    updates: ready.Service());

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

                var launches = client.Launches;

                Assert.NotEmpty(launches);
                Assert.All(launches, launch => Assert.StartsWith("claude-", launch.Model, StringComparison.Ordinal));
                Assert.All(launches, launch => Assert.NotNull(launch.Effort));

                // The step's kept policy names its whole running order - the entry that served and the fallback after it -
                // each with the key's name alone, never a value: kept in the implement step's own directory, where the layout
                // says a step is kept.
                var implement = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps
                    .Single(step => step.Instance.EndsWith(".implement", StringComparison.Ordinal));
                var policyFile = Path.Combine(kit.RunOf().InstanceDirectory(implement.Instance, implement.Agent), OrchestratorLayout.PolicyFileName);
                var runsOn = (JsonArray)JsonNode.Parse(File.ReadAllText(policyFile))!["runsOn"]!;

                Assert.Contains(runsOn, entry => entry!["model"]!.GetValue<string>() == "claude-sonnet-5-6" && entry["client"]!.GetValue<string>() == "claude-code");
                Assert.Contains(runsOn, entry => entry!["model"]!.GetValue<string>() == ZaiModelOf(ImplementersTier) && entry["client"]!.GetValue<string>() != "claude-code");
                Assert.All(runsOn, entry => Assert.True(entry!["key"] is null || entry["key"]!.GetValue<string>() is "ANTHROPIC_API_KEY" or "ZAI_API_KEY", "a key was kept by its value"));

                // Each reason step's stream holds its own conversation: the launch's turns, in order.
                var streamFile = policyFile.Replace(OrchestratorLayout.PolicyFileName, "stream.jsonl");
                string[] kinds = [.. File.ReadAllLines(streamFile).Select(line => JsonNode.Parse(line)!["kind"]!.GetValue<string>())];

                Assert.NotEmpty(kinds);
            }

            // Every step on the fake provider: the same flow with the tiers naming glm alone, and no launch on Claude - each
            // launch on the Z.AI model its step's tier names.
            using (var provider = new TempDirectory())
            {
                WalkingClient client = null!;
                Asking asking = null!;
                var kit = await PrepareAsync(
                    provider,
                    adjust: config =>
                    {
                        foreach (var model in config.Providers.Single(entry => entry.Name == "anthropic").Models)
                        {
                            model.Tiers.Clear();
                        }

                        foreach (var tier in config.TierConfig.Values)
                        {
                            tier.RemoveAll(listed => listed.StartsWith("claude-", StringComparison.Ordinal));
                        }
                    },
                    walking: harness => asking = new Asking(Walking(harness, new WalkingClient("claude-code", Answer), client = new WalkingClient("glm", Answer))));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

                var asked = asking.Asked;

                Assert.NotEmpty(client.Launches);
                Assert.All(client.Launches, launch => Assert.Equal(ZaiModelOfItsTier(asked.First(step => step.RecordDirectory == launch.StepDirectory)), launch.Model));
            }
        }

        /// <summary>
        /// The wait for the pull request's checks: the run reads the CI of the branch its pull request goes to - the base
        /// branch the orientation found, filled into the read's branch - and after the pull request it waits for the
        /// checks of the commit it pushed, its pending answered more twice by its own configuration and never asked; and
        /// the mutation sweep it runs between them sweeps only what no longer holds, as its pending says.
        /// </summary>
        [Fact]
        public async Task TheChecksOfThePullRequest_AreWaitedForOnThePushedCommit_PendingTwiceByTheConfiguration_TheSweepPending()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Remote: true, Legs: true, Ci: true, Mutations: true),
                machine: steps => steps.Queue(
                    "ci-wait",
                    FlowStepResult.Found("pending", "2 checks still running on sha-pushed"),
                    FlowStepResult.Found("pending", "2 checks still running on sha-pushed")));

            var end = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The CI read ran on the base branch the orientation found.
            Assert.Equal("trunk", kit.Steps.Of("ci-read").Single().Step.Branch);

            // The checks were waited for three times - twice pending, once green - the pending asked once each time and
            // answered by the configuration alone, never of a person.
            var waits = kit.Steps.Of("ci-wait");

            Assert.Equal(3, waits.Count);
            var pending = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions.Where(question => question.Kind == "checksPending").ToList();

            Assert.Equal(2, pending.Count);
            Assert.All(pending, question => Assert.Equal("answered", question.State));
            Assert.Equal(["more", "more"], pending.SelectMany(question => question.Answers.Select(answer => answer.Answer)));
            Assert.All(pending.SelectMany(question => question.Answers), answer => Assert.Equal("configuration", answer.By!.Who));
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            // The sweep swept, pending only, as its step says - the round's own, beside the item's, which is pending too.
            Assert.All(kit.Steps.Of("check-mutations"), run => Assert.True(run.Step.Pending));
            Assert.Contains(kit.Steps.Of("check-mutations"), run => run.Instance.EndsWith(".mutations", StringComparison.Ordinal));
        }

        /// <summary>
        /// The fold family's questions through the shipped flow: a dry run that needs a consent is answered by the
        /// configuration's own lines, one at a time, and its apply names the rows it applied; a conflicting merge is the
        /// question <c>foldConflicts</c>, which the configuration's <c>fail</c> ends for its shipped reconciler - the agent
        /// caught up with the tree, then settled on its reconcile prompt, before the fold runs again - while with no line
        /// to answer it a person's <c>retry</c> runs the fold again with no reconciler at all; and a cell both the agent
        /// and the registries changed is asked of a person whatever the configuration says - asked again where its answer
        /// finds the tree moved, and no line of a configuration accepts it.
        /// </summary>
        [Fact]
        public async Task AFoldThatNeedsConsent_IsAnsweredByItsConfigurationAndNamesTheRowsItApplied_AFoldThatConflicts_IsFailedByItsConfiguredFailAndReconciledByTheShippedHandler_OrRetriedByAPerson_AndACellBothChangedIsAskedOfAPersonWhateverTheConfigurationSays()
        {
            FlowStepResult Consented(params ConsentKind[] consents)
                => FlowStepResult.Standing(new FlowDryRun(
                    RequestStanding.NeedsConsent,
                    consents,
                    [.. consents.Select(kind => new FlowNamed(kind, kind == ConsentKind.FoldNewRows ? ["DS-2"] : kind == ConsentKind.FoldTwoChanges ? ["src/orders/report.cs"] : ["src/orders/report.csv row 3"]))],
                    [],
                    "the dry run's plan")
                {
                    Agent = "a1",
                });

            FlowStepResult Conflicting()
                => FlowStepResult.Standing(new FlowDryRun(
                    RequestStanding.Refused,
                    [],
                    [],
                    [RefusalKind.Conflict],
                    "paths both trees changed conflict in their three-way merge")
                {
                    Conflicting = ["src/orders/report.cs"],
                    Agent = "a1",
                });

            FlowStepResult Folded(params string[] rows)
                => FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: new JsonObject
                    {
                        ["written"] = new JsonArray("src/orders/report.cs"),
                        ["rows"] = new JsonArray([.. rows]),
                    });

            JsonObject RowsOf(FlowStepRecord fold)
                => (fold.Output as JsonObject)!;

            // A dry run that needs two consents: the configuration answers each at once, one at a time, and the fold's
            // own output names the rows it applied.
            using (var consented = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    consented,
                    script: agents => agents.Queue("implementer", Completed(Implement())),
                    machine: steps => steps.Queue(
                        "fold",
                        Consented(ConsentKind.FoldNewRows, ConsentKind.FoldTwoChanges),
                        Consented(ConsentKind.FoldTwoChanges),
                        Folded("DS-2")));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var asked = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions.Where(question => question.Kind.StartsWith("fold", StringComparison.Ordinal)).ToList();

                Assert.Equal(["foldNewRows", "foldTwoChanges"], [.. asked.Select(question => question.Kind)]);
                Assert.All(asked, question => Assert.Equal("configuration", question.Answers[0].By?.Who));
                Assert.Equal(["allow", "merge"], [.. asked.Select(question => question.Answers[0].Answer)]);

                var fold = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal(nameof(FlowInstanceState.Done), fold.State);
                Assert.Equal(["DS-2"], [.. RowsOf(fold)["rows"]!.AsArray().Select(row => row!.GetValue<string>())]);
            }

            // A conflicting merge, failed by the configuration's own fail: the shipped reconciler catches the agent up
            // with the tree and settles it, and the fold runs again and folds.
            using (var reconciled = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    reconciled,
                    script: agents => agents.Queue("implementer", Completed(Implement()), Completed(Implement())),
                    machine: steps => steps.Queue("fold", Conflicting(), Folded("DS-2")));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
                var folds = flow.Where(step => step.Step.EndsWith(".fold", StringComparison.Ordinal)).ToList();

                Assert.Equal((nameof(FlowInstanceState.Failed), HarnessExit.Refused, "foldConflicts", "reconcile"), (folds[0].State, folds[0].Exit, folds[0].EndedByQuestion, folds[0].HandledBy));
                Assert.Equal(nameof(FlowInstanceState.Done), folds[^1].State);
                Assert.Contains(flow, step => step.Step.EndsWith(".catch-up", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
                Assert.StartsWith("The engine tried to fold your work into the main tree, and the fold was refused.", kit.Agents.Of("implementer")[1].Prompt, StringComparison.Ordinal);

                var failedBy = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions.Single(question => question.Kind == "foldConflicts");

                Assert.Equal(("fail", "configuration"), (failedBy.Answers[0].Answer, failedBy.Answers[0].By?.Who));
            }

            // The same conflict with no line to answer it: the question is put to the person, whose retry runs the fold
            // again - no reconciler, no catch-up - and the run goes on to its end.
            using (var retried = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    retried,
                    script: agents => agents.Queue("implementer", Completed(Implement())),
                    machine: steps => steps.Queue("fold", Conflicting(), Folded("DS-2")));

                // The item's fold alone loses its line: the catch-ups' and the refold's keep theirs.
                await EditWorkflowAsync(
                    kit,
                    Path.Combine("item-pipeline", "item-pipeline.yml"),
                    lines =>
                    {
                        var fold = Array.FindIndex(lines, line => line.Trim() == "- name: fold");
                        var at = Array.FindIndex(lines, fold, line => line.Trim() == "foldConflicts: fail");

                        return [.. lines[..at], .. lines[(at + 1)..]];
                    });

                var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(FlowExit.Paused, paused.ExitCode);

                var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

                Assert.Equal("foldConflicts", asked.Kind);
                Assert.Equal(["fix", "retry", "plan", "fail", "abort", "idea"], [.. asked.Options.Select(option => option.Answer)]);

                var on = await AnswerAsync(kit, "retry");

                Assert.True(HarnessExit.Success == on.ExitCode, $"{on.Message} | {Shown(kit)}");

                var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;

                Assert.DoesNotContain(flow, step => step.Step.EndsWith(".catch-up", StringComparison.Ordinal));
                Assert.Equal(nameof(FlowInstanceState.Done), flow.Single(step => step.Instance == "rounds#1.items[0].fold").State);

                var answered = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions.Single(question => question.Id == asked.Id);

                Assert.Equal(("retry", "person"), (answered.Answers[0].Answer, answered.Answers[0].By?.Who));
            }

            // A cell both the agent and the registries changed: asked of a person whatever the configuration says, asked
            // again where the answer finds the tree moved, and no line of a configuration accepts it.
            using (var cells = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    cells,
                    script: agents => agents.Queue("implementer", Completed(Implement())),
                    machine: steps => steps.Queue("fold", Consented(ConsentKind.FoldOverCells), Consented(ConsentKind.FoldOverCells), Folded("DS-9")));

                var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(FlowExit.Paused, paused.ExitCode);

                var first = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

                Assert.Equal("foldOverCells", first.Kind);
                Assert.Equal(["fix", "allow", "retry", "plan", "abort", "idea"], [.. first.Options.Select(option => option.Answer)]);

                // The person allows it, and the dry run made again asks again: the answer found the tree moved.
                var askedAgain = await AnswerAsync(kit, "allow");

                Assert.Equal(FlowExit.Paused, askedAgain.ExitCode);

                var second = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

                Assert.Equal("foldOverCells", second.Kind);
                Assert.NotEqual(first.Id, second.Id);

                var done = await AnswerAsync(kit, "allow");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {Shown(kit)}");

                var fold = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].fold");

                Assert.Equal(nameof(FlowInstanceState.Done), fold.State);
                Assert.Equal(["DS-9"], [.. RowsOf(fold)["rows"]!.AsArray().Select(row => row!.GetValue<string>())]);

                // However the configuration is written, no line of it accepts a cell for a person: the check refuses it.
                await EditWorkflowAsync(
                    kit,
                    Path.Combine("item-pipeline", "item-pipeline.yml"),
                    lines =>
                    {
                        var edited = new List<string>();
                        var first = true;

                        foreach (var line in lines)
                        {
                            edited.Add(line);

                            if (first && line.Trim() == "foldNewRows: allow")
                            {
                                edited.Add($"{line[..^line.TrimStart().Length]}foldOverCells: allow");
                                first = false;
                            }
                        }

                        return [.. edited];
                    });

                var validation = await new WorkflowValidationService(
                    kit.Harness.ContextLoader,
                    kit.Harness.FileSystem,
                    kit.Harness.Platform,
                    new DssHarness.Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform),
                    DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild).CheckAsync(cells.Path, WorkflowTemplates.ShippedWorkflowName, Token);

                Assert.False(validation.Passed);
                Assert.Contains("a person's to accept", string.Join("; ", validation.Workflows.SelectMany(workflow => workflow.Lines)), StringComparison.Ordinal);
            }
        }
    }

    /// <summary>Amendments of the request: made while a round builds, told to work under way, preapproved, queued behind another, and an approval changed within its minute. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class Amendments
    {
        /// <summary>
        /// A request amended while its round builds: nothing new starts and the items go on; the planner is given the
        /// request as it stood and the amendment in its own conversation, asks one question and is answered; the updated
        /// plan is checked, audited and approved by a person, and the item the update adds is built as one more work item
        /// of the round, to the run's end.
        /// </summary>
        [Fact]
        public async Task ARequestAmendedWhileItsRoundBuilds_NothingNewStarts_ThePlannerAskedAndAnswered_AndTheAddedItemBuiltInTheRound()
        {
            using var temp = new TempDirectory();
            Held building = null!;
            var taken = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        Asked("Which view does the amendment mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report and the invoices view.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "three", owned: "src/three/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "three", owned: "src/three/**", reuses: "src/tool.cs"),
                                        ["changed"] = "the amendment adds the invoices view, as the item 'three'",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    building = agents.Hold("implementer", step => Interlocked.Increment(ref taken) <= 2);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            // The round builds its two items, both builders held at their work.
            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2,
                () => $"{Shown(kit)} | implementers asked: {kit.Agents.Of("implementer").Count}");

            // The amendment lands while both builders are at work.
            var amended = await AmendAsync(kit, "Also ship the invoices view.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            // Nothing new started: the round's two builders are those the run asked, both still at their work.
            Assert.Equal(2, kit.Agents.Of("implementer").Count);

            // The planner was given the request as it stood and the amendment, in its own conversation.
            var resumed = kit.Agents.Of("planner")[^1];

            Assert.Contains("Ship the orders report", resumed.Prompt, StringComparison.Ordinal);
            Assert.Contains("Also ship the invoices view.", resumed.Prompt, StringComparison.Ordinal);

            // The builders answer, the planner's question is answered - its command's outcome says where the run then
            // stands, paused on the approval of the updated plan - and the updated plan is asked of the person.
            building.Open();

            _ = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The monthly one.");

            var approval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"drive: {(drive.IsCompleted ? $"{drive.Status}" : "running")} | raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            // The person approves the updated plan. The drive ends paused on the approval; the answer then drives the
            // run itself - the added item is built as one more work item of the round, and the run ends done.
            _ = await drive;
            var approved = await AnswerOneAsync(kit, approval.Id, "approve");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"approve said: {approved.ExitCode} {approved.Message} | updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The item the update adds was built as one more work item of the round.
            Assert.Equal(3, kit.Agents.Of("implementer").Count);

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(3, flow.Steps.Count(step => step.Step.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));

            // The update's entry: done, its added piece placed, nobody told.
            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;
            var entry = Assert.Single(updates.Updates);

            Assert.Equal(("amendment", "done"), (entry.Cause, entry.State));
            Assert.Single(entry.Pieces!, piece => piece.Kind == "added" && piece.ItemName() == "three");
            Assert.Empty(entry.Told ?? []);

            // list-orchestrator says what runs next: nothing, the run ended done.
            var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Tree.Path, "r1", steps: false, questions: false, json: false, Token);

            Assert.Contains("done", string.Join("\n", listed.Details ?? []), StringComparison.Ordinal);
        }

        /// <summary>
        /// A request amended to tell work under way: the step the update names is told its piece and goes on, an agent no
        /// piece names is sent nothing, nothing is built again, and the run ends done with its two items as they stood.
        /// </summary>
        [Fact]
        public async Task ARequestAmendedToTellWorkUnderWay_TheStepItNamesIsToldAndGoesOn_AndAnAgentNoPieceNamesIsSentNothing()
        {
            using var temp = new TempDirectory();
            Held building = null!;
            var taken = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        Asked("What does the telling mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report.",
                                ["done"] = "the report ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "told",
                                        ["item"] = null,
                                        ["for"] = "rounds#1.items[0]",
                                        ["changed"] = "the report is the monthly one from now on",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    building = agents.Hold("implementer", step => Interlocked.Increment(ref taken) <= 2);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            // The round builds its two items, both builders held at their work.
            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2,
                () => $"{Shown(kit)} | implementers asked: {kit.Agents.Of("implementer").Count}");

            var amended = await AmendAsync(kit, "The report is the monthly one from now on.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            // Nothing new started: the round's two builders are those the run asked, both still at their work.
            Assert.Equal(2, kit.Agents.Of("implementer").Count);

            _ = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The weekly one.");

            var approval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"drive: {(drive.IsCompleted ? $"{drive.Status}" : "running")} | raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            // The person approves the told plan while both builders are still at work: the piece names one of them - it
            // is told, and it goes on - and the other is sent nothing. Nothing is built again.
            var approving = AnswerOneAsync(kit, approval.Id, "approve");

            var approved = await approving;

            await WhenAsync(
                () => (kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())?.Updates ?? []).FirstOrDefault() is { State: "done" } told && told.Told is { Count: 1 },
                () => $"approve said: {approved.ExitCode} {approved.Message} | updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            var told = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;

            Assert.Empty(told.Updates[0].NotDelivered ?? []);
            Assert.Equal("rounds#1.items[0].implement", told.Updates[0].Told![0].Who);
            Assert.Equal("by a message into its conversation", told.Updates[0].Told![0].How);
            Assert.Equal(["rounds#1.items[1].implement"], told.Updates[0].NotConcerned);

            // The builders answer - the told one went on with its work, ended done as any item's builder does - and the
            // run ends done with its two items as they stood: no item built again, nothing taken back.
            building.Open();

            _ = await drive;

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"{Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(2, kit.Agents.Of("implementer").Count);
            Assert.Equal(2, flow.Steps.Count(step => step.Step.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));
            Assert.DoesNotContain(flow.Steps, step => (step.Step.EndsWith(".redo", StringComparison.Ordinal) || step.Step.EndsWith(".undo", StringComparison.Ordinal)) && step.State != nameof(FlowInstanceState.Skipped));

            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;
            var entry = Assert.Single(updates.Updates);

            Assert.Equal(("amendment", "done"), (entry.Cause, entry.State));
            Assert.Null(entry.Pieces!.Single(piece => piece.Kind == "told").Item);
            Assert.Equal("rounds#1.items[0]", entry.Pieces!.Single().For);
        }

        /// <summary>
        /// A request amended while the run asks for a direction, for the check of its plan failed itself: the question goes with that
        /// check, the updated plan passes its own, and a person is asked for nothing but its approval. Red where the old
        /// question stands, and the rounds wait on it.
        /// </summary>
        [Fact]
        public async Task ARequestAmendedWhileThePlansFailedCheckAsksForADirection_IsAskedForItsPlansApprovalAlone()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One())),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report and the invoices view.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "three", owned: "src/three/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(),
                                ["preExisting"] = new JsonArray(),
                            }));
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "person", choices: [Choice("Look again", "the check runs again"), Choice("Leave it", "the run waits")])));
                },
                machine: steps => steps.Queue("validate-plan", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the check could not look")));

            var paused = await StartAsync(kit, "request=Ship the orders report.");
            Assert.True(paused.ExitCode == FlowExit.Paused, $"{paused.Message} | {Shown(kit)}");
            Assert.Contains("direction", Assert.Single(Questions(kit).Open).RaisedBy!.Step!, StringComparison.Ordinal);

            var amended = await AmendAsync(kit, "Also ship the invoices view.");
            Assert.True(amended.ExitCode is HarnessExit.Success or FlowExit.Paused, $"{amended.Message} | {Shown(kit)}");
            _ = await ResumeAsync(kit);

            var asked = Assert.Single(Questions(kit).Open);
            Assert.True(asked.RaisedBy?.Step == "planning#1.approval", $"{asked.RaisedBy?.Step} | {Shown(kit)}");
            Assert.Contains("Two items ship the report", asked.ProblemShown!.Happened, StringComparison.Ordinal);
        }

        /// <summary>
        /// The same amendment in a run the person approved beforehand by its input: nobody is asked to approve - not the
        /// plan the run began from, not the plan the update stands - and the item the update adds is built as one more
        /// work item of the round, to the run's end.
        /// </summary>
        [Fact]
        public async Task TheSameAmendedRunStartedWithTheInputPreapproved_NobodyIsAskedToApprove_AndTheAddedItemIsBuilt()
        {
            using var temp = new TempDirectory();
            Held building = null!;
            var taken = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        Asked("Which view does the amendment mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report and the invoices view.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "three", owned: "src/three/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "three", owned: "src/three/**", reuses: "src/tool.cs"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment adds the invoices view, as the item 'three'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    building = agents.Hold("implementer", step => Interlocked.Increment(ref taken) <= 2);
                });

            // The run, approved beforehand by its input, drives itself: it pauses only on the planner's question.
            var run = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2,
                () => $"{Shown(kit)} | implementers asked: {kit.Agents.Of("implementer").Count}");

            var amended = await AmendAsync(kit, "Also ship the invoices view.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            Assert.Equal(2, kit.Agents.Of("implementer").Count);

            // The builders answer, the planner's question is answered - and nobody is asked to approve the updated plan:
            // the input that approved the run's plan approves it, and the answer's command carries the run to its end.
            building.Open();

            var answered = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The monthly one.");

            Assert.True(answered.ExitCode == HarnessExit.Success, $"{answered.ExitCode} {answered.Message} | {Shown(kit)}");

            _ = await run;

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"{Shown(kit)}");

            // Nobody was asked to approve: both the run's plan and the update's were approved by the input alone.
            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            Assert.All(questions.Questions.Where(question => question.RaisedBy?.Step?.EndsWith(".approval", StringComparison.Ordinal) == true), question => Assert.Equal(("answered", "input"), (question.State, question.Answers.Single().By!.Who)));

            // The item the update adds was built as one more work item of the round.
            Assert.Equal(3, kit.Agents.Of("implementer").Count);

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(3, flow.Steps.Count(step => step.Step.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));

            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;
            var entry = Assert.Single(updates.Updates);

            Assert.Equal(("amendment", "done"), (entry.Cause, entry.State));
            Assert.Single(entry.Pieces!, piece => piece.Kind == "added" && piece.ItemName() == "three");
        }

        /// <summary>
        /// A second amendment made while the first is under way waits its turn - queued, nothing raised - and when the
        /// first stands, the planner is given the request as it now stands with both amendments and asks in its own
        /// conversation; both are approved, and both items are built, to the run's end.
        /// </summary>
        [Fact]
        public async Task ASecondAmendmentMadeWhileTheFirstIsUnderWay_WaitsItsTurn_AndBothArePlannedApprovedAndBuilt()
        {
            using var temp = new TempDirectory();
            Held building = null!;
            var taken = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        Asked("Which view does the amendment mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report and the invoices view.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "three", owned: "src/three/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "three", owned: "src/three/**", reuses: "src/tool.cs"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment adds the invoices view, as the item 'three'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }),
                        Asked("What does taking the second item back mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report and the invoices view.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "three", owned: "src/three/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "removed",
                                        ["item"] = One(name: "two", owned: "src/two/**"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment withdraws the report's second view",
                                        ["keep"] = "",
                                        ["undo"] = "the report's second view, folded and committed",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    building = agents.Hold("implementer", step => Interlocked.Increment(ref taken) <= 2);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2,
                () => $"{Shown(kit)} | implementers asked: {kit.Agents.Of("implementer").Count}");

            // The first amendment lands, its update under way - and the second, made meanwhile, waits its turn.
            var first = await AmendAsync(kit, "Also ship the invoices view.");

            Assert.True(first.ExitCode == HarnessExit.Success, $"{first.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            var second = await AmendAsync(kit, "In fact, drop the second view.");

            Assert.True(second.ExitCode == HarnessExit.Success, $"{second.Message} | {Shown(kit)}");

            building.Open();

            _ = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The monthly one.");

            // The engine takes the second amendment while the first is still short of the person's approval, and it waits
            // its turn: queued, nothing raised, no planner asked.
            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())?.Updates is [{ } one, { } two],
                () => $"updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            var waiting = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;

            Assert.Equal(("amendment", "underWay"), (waiting.Updates[0].Cause, waiting.Updates[0].State));
            Assert.Equal(("amendment", "queued"), (waiting.Updates[1].Cause, waiting.Updates[1].State));
            Assert.Equal("In fact, drop the second view.", waiting.Updates[1].Amendment);

            var approval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"drive: {(drive.IsCompleted ? $"{drive.Status}" : "running")} | raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            _ = await drive;

            var approving = await AnswerOneAsync(kit, approval.Id, "approve");

            Assert.True(approving.ExitCode is HarnessExit.Success or 1, $"{approving.ExitCode} {approving.Message} | {Shown(kit)}");

            // The first stands, and the second takes its turn: the planner is asked in its own conversation, given the
            // request as it now stands - the original, the first amendment, and the second.
            var secondUpdate = await WhenOpenAsync(
                kit,
                question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true,
                () => $"updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            var resumed = kit.Agents.Of("planner")[^1];

            Assert.Contains("Ship the orders report", resumed.Prompt, StringComparison.Ordinal);
            Assert.Contains("Also ship the invoices view.", resumed.Prompt, StringComparison.Ordinal);
            Assert.Contains("In fact, drop the second view.", resumed.Prompt, StringComparison.Ordinal);

            await AnswerTakenAsync(kit, secondUpdate.Id, FlowQuestions.Idea, "Taken back whole.");

            var secondApproval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            var secondApproving = await AnswerOneAsync(kit, secondApproval.Id, "approve");

            Assert.True(secondApproving.ExitCode is HarnessExit.Success or 1, $"{secondApproving.ExitCode} {secondApproving.Message} | {Shown(kit)}");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            // Both amendments stand: the first's item was built as one more work item of the round, the second's
            // withdrawal was taken back by undo in a new agent, and the run ended done with the plan it stood.
            Assert.Equal(4, kit.Agents.Of("implementer").Count);

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(3, flow.Steps.Count(step => step.Step.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));
            Assert.Contains(flow.Steps, step => step.Step.EndsWith(".undo", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));

            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;

            Assert.Equal(2, updates.Updates.Count);
            Assert.All(updates.Updates, entry => Assert.Equal(("amendment", "done"), (entry.Cause, entry.State)));
            Assert.Single(updates.Updates[0].Pieces!, piece => piece.Kind == "added" && piece.ItemName() == "three");
            Assert.Single(updates.Updates[1].Pieces!, piece => piece.Kind == "removed" && piece.ItemName() == "two");
        }

        /// <summary>
        /// The approval answered 'approve' and changed to 'revise' within the minute: the planner is given both answers and
        /// what the first set going, the plan is approved again, and what the change adds is carried out as an amendment's
        /// is; a changed answer that changes no scope, after which nothing is raised and nobody is told; the same past the
        /// minute, refused with the time it could be changed until; a second change of a set already changed; and a change
        /// of an answer the configuration gave, which is no set to change.
        /// </summary>
        [Fact]
        public async Task AnApprovalAnsweredApproveThenChangedToReviseWithinTheMinute_IsGivenToThePlannerWithBothAnswers_ApprovedAgain_AndCarriedOutAsAnAmendmentIs_AnEmptyChangeRaisesNothing_PastItsMinuteAndASecondChangeAreRefused_AndSoIsOneOfAnAnswerTheConfigurationGave()
        {
            using var temp = new TempDirectory();
            Held firstAudit = null!;
            Held secondAudit = null!;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One())),
                        // What it returns for the change: the whole plan again, the ledger one more item - checked,
                        // approved again, and owed to the round that runs next.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report; the change adds the ledger as a second.",
                                ["done"] = "the report ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "two", owned: "src/two/**"),
                                        ["for"] = "",
                                        ["changed"] = "the change adds the ledger, as the item 'two'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }),
                        // What it returns for the second change: the words change nothing to build - the same items, the
                        // scope empty, so nothing is raised and nobody is told.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report; the words change nothing to build.",
                                ["done"] = "the report ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**")),
                                ["scope"] = new JsonArray(),
                                ["preExisting"] = new JsonArray(),
                            }));

                    // This run's own audits are held, each by the round it audits - a held visit is answered once, by the
                    // answer its hold is opened with, and the second run's audits of the same names stand for work slow
                    // enough to be answered the same way.
                    firstAudit = agents.Hold("auditor", step => step.StepSpelt().StartsWith("rounds#1.self-audit", StringComparison.Ordinal));
                    secondAudit = agents.Hold("auditor", step => step.StepSpelt().StartsWith("rounds#2.self-audit", StringComparison.Ordinal));
                });

            // The rounds loop asks at its bound where the configuration would answer for it: the window a change past its
            // minute stands in.
            var workflow = Path.Combine(kit.Tree.Path, ".harness-config", "workflows", "implementation", "implementation.yml");
            var pipeline = Path.Combine(kit.Tree.Path, ".harness-config", "workflows", "implementation", "item-pipeline", "item-pipeline.yml");
            var asShipped = File.ReadAllLines(workflow);
            var pipelineAsShipped = File.ReadAllLines(pipeline);

            await EditShippedAsync(kit, WithoutConfiguredLoopBounds);
            await EditWorkflowAsync(kit, "implementation.yml", WithTenMinutesToChangeAnAnswer);

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 1 && kit.Agents.Of("auditor").Count >= 1,
                () => $"{Shown(kit)}{Ended(drive)}");

            // The change, within the window of the answer it changes: handed to the engine running the run.
            var changed = await ChangeAsync(kit, "revise", "Also ship the ledger.");

            Assert.True(HarnessExit.Success == changed.ExitCode, $"{changed.ExitCode}: {changed.Message} | {Shown(kit)}");

            // The planner is given both answers and what the first set going: the question with the answer before and the
            // answer now, and each step of the round the first answer set going, with how it stands.
            await WhenAsync(() => kit.Agents.Of("planner").Count >= 2, () => $"{Shown(kit)}{Ended(drive)}");

            var planned = kit.Agents.Of("planner")[1].Prompt;

            Assert.Contains("was answered 'approve' and is answered 'revise' now, with: Also ship the ledger.", planned, StringComparison.Ordinal);
            Assert.Contains("(item-agent)", planned, StringComparison.Ordinal);
            Assert.Contains("(implement)", planned, StringComparison.Ordinal);

            // The plan is approved again: the change's settle, in the planning it made - recorded after the change, and the
            // last set a person answered however close in time the two are, for the run numbers its answers.
            var settle = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains("adds the ledger as a second", StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}{Ended(drive)}");

            _ = await AnswerOneAsync(kit, settle.Id, "approve");

            // The settle's answer is the last a person gave, as the run's records read, before the next change is given:
            // what a change names the last set by is the record.
            await WhenAsync(
                () => NewestPersonAnswer(kit) == settle.Id,
                () => $"{Shown(kit)} || answers: {string.Join(" | ", Questions(kit).Questions.SelectMany(question => question.Answers.Select(answer => $"{question.Id}/{answer.Answer}/by {answer.By?.Who}/at {answer.At:O}/update {answer.Update}")))}{Ended(drive)}");

            // The update is done: the ledger is owed to the round that runs next, as an amendment's added item is.
            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())?.Updates.FirstOrDefault(update => update.Id == "u1") is { State: "done" },
                () => $"{Shown(kit)}{Ended(drive)}");

            // The first round's audit concludes not clean, naming the ledger for the round that runs next - which the
            // update owes it too, so the second round builds it once.
            firstAudit.Open(with: Completed(SelfAudit(clean: false, items: [One(name: "two", owned: "src/two/**")])));

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2 && kit.Agents.Of("auditor").Count >= 2,
                () => $"{Shown(kit)}{Ended(drive)}");

            // A changed answer that changes no scope: the words of the second answer name nothing to build.
            var emptied = await ChangeAsync(kit, "revise", "Only the words of the summary change; nothing to build.");

            Assert.True(HarnessExit.Success == emptied.ExitCode, $"{emptied.ExitCode}: {emptied.Message} | {Shown(kit)}");

            await WhenAsync(() => kit.Agents.Of("planner").Count >= 3, () => $"{Shown(kit)}{Ended(drive)}");

            var replanned = kit.Agents.Of("planner")[2].Prompt;

            Assert.Contains("was answered 'approve' and is answered 'revise' now, with: Only the words of the summary change; nothing to build.", replanned, StringComparison.Ordinal);

            var reApproved = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains("the words change nothing to build", StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}{Ended(drive)}");

            // A second change of the set the first change changed: refused, for a set is changed one time.
            await WhenAsync(() => NewestPersonAnswer(kit) == settle.Id, () => $"{Shown(kit)}{Ended(drive)}");

            var second = await ChangeAsync(kit, "approve");

            Assert.Equal(HarnessExit.Refused, second.ExitCode);
            Assert.StartsWith($"question '{settle.Id}' of run 'r1' had its answer changed already, at ", second.Message, StringComparison.Ordinal);
            Assert.EndsWith("; a set is changed one time", second.Message, StringComparison.Ordinal);

            _ = await AnswerOneAsync(kit, reApproved.Id, "approve");

            // The empty change is done, and nothing is raised and nobody is told. Its event is waited for: the engine writes
            // it after the update's own entry, so whoever reads that entry done may read the events before it is there.
            await WhenAsync(
                () => Events(kit).Contains("update u2 is done: its plan stands, and nothing of its scope changes", StringComparison.Ordinal),
                () => $"{Shown(kit)}{Ended(drive)}");

            Assert.Equal("done", kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!.Updates.Single(update => update.Id == "u2").State);

            // The second round's audit names work a further round would settle: the loop asks at its bound, which
            // the run parks on - the last set a person answered behind it, its minute spent.
            secondAudit.Open(with: Completed(SelfAudit(clean: false, items: [One(name: "left", owned: "src/left/**")])));

            var bound = await WhenOpenAsync(kit, question => question.Kind == "loopBound", () => $"{Shown(kit)}{Ended(drive)}");

            _ = await drive;

            // Every answer a person gave, aged past the minute its set could be changed in - the last of them least, so it
            // is still the last set a person answered, and its minute is spent. Aged in the file as the engine wrote it, each
            // question raised by its instance's key: the spelt read names the step that raised it by its spelling, which
            // no instance of the run is held under, and written back it would leave each question raised by no step.
            var older = 0;
            var written = kit.Harness.OrchestrationStore.ReadFlowQuestions(kit.RunOf())!;
            var aged = written with
            {
                Questions =
                [
                    .. written.Questions.Select(question => question with
                    {
                        Answers = [.. question.Answers.Select(answer => answer.By?.Who == "person" ? answer with { At = DateTimeOffset.UtcNow.AddMinutes(-(20 - older++)) } : answer)],
                    }),
                ],
            };

            kit.Harness.OrchestrationStore.WriteFlowQuestions(kit.RunOf(), aged);

            // The same change, past the minute: refused, with the time the answer could be changed until - and the answer
            // stands.
            var late = await ChangeAsync(kit, "revise", "And the summary page too.");

            Assert.Equal(HarnessExit.Refused, late.ExitCode);
            Assert.StartsWith($"question {reApproved.Id} of run 'r1' was answered 'approve' at ", late.Message, StringComparison.Ordinal);
            Assert.Contains("and could be answered again until ", late.Message, StringComparison.Ordinal);
            Assert.EndsWith(". The answer stands. To change what the run builds, amend its request: amend-orchestrator-request r1 \"<what to change>\"", late.Message, StringComparison.Ordinal);

            Assert.Single(Questions(kit).Questions.Single(question => question.Id == reApproved.Id).Answers);

            // The bound is accepted and the run ends on its leftover.
            var tail = AnswerOneAsync(kit, bound.Id, "accept");

            await tail;

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"{Shown(kit)}");

            // Both changes were carried out as an amendment's is: every round built its items - the second the owed item
            // alone - both answers kept with their times, the set each changed names its update, and nothing of the
            // refused ones was recorded.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(2, kit.Agents.Of("implementer").Count);
            Assert.Equal(2, flow.Steps.Count(step => step.Instance.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));
            Assert.Contains(flow.Steps, step => step.Instance == "rounds#2" && step.State == nameof(FlowInstanceState.Done));

            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;

            Assert.Equal(
                [("changedAnswer", "done", "approve", "revise"), ("changedAnswer", "done", "approve", "revise")],
                [.. updates.Updates.Select(update => (update.Cause, update.State, update.FromAnswer, update.ToAnswer))]);

            var added = Assert.Single(updates.Updates[0].Pieces!, piece => piece.Kind == "added");

            Assert.Equal("two", added.ItemName());
            Assert.Equal("the next iteration of 'rounds'", added.OwedTo);
            Assert.Null(updates.Updates[0].AddedIteration);

            Assert.Empty(updates.Updates[1].Pieces!);
            Assert.True((updates.Updates[1].Told?.Count ?? 0) == 0, $"{Shown(kit)}");
            Assert.Null(updates.Updates[1].AddedIteration);

            var questions = Questions(kit).Questions;

            Assert.Equal([questions[0].Id, settle.Id], [.. updates.Updates.Select(update => update.Question)]);

            Assert.Equal(2, questions[0].Answers.Count);
            Assert.Equal(("approve", false), (questions[0].Answers[0].Answer, questions[0].Answers[0].ReplacedAt is null));
            Assert.Equal(("revise", "u1", "person"), (questions[0].Answers[1].Answer, questions[0].Answers[1].Update, questions[0].Answers[1].By?.Who));

            Assert.Equal(2, questions[1].Answers.Count);
            Assert.Equal(("revise", "u2"), (questions[1].Answers[1].Answer, questions[1].Answers[1].Update));
            Assert.Single(questions[2].Answers);

            // A second run, its plan approved beforehand by its input and its bound answered by its configuration: no
            // person answered anything, so a change of the answer the configuration gave is refused - it is no set to
            // change.
            await EditWorkflowAsync(kit, _ => asShipped);
            await EditWorkflowAsync(kit, Path.Combine("item-pipeline", "item-pipeline.yml"), _ => pipelineAsShipped);

            var secondRun = await kit.Service.RunAsync(
                kit.Tree.Path,
                WorkflowTemplates.ShippedWorkflowName,
                run: null,
                ["request=Ship the ledger too.", "preapproved=yes"],
                json: false,
                cancellationToken: Token).WaitAsync(Bound, Token);

            Assert.True(HarnessExit.Success == secondRun.ExitCode, $"{secondRun.ExitCode}: {secondRun.Message} | {Shown(kit)}");

            var secondQuestions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf("r2"))!;

            Assert.Equal("input", secondQuestions.Questions.Single(question => question.Kind == "pause").Answers[0].By?.Who);
            Assert.Equal("configuration", secondQuestions.Questions.Single(question => question.Kind == "loopBound").Answers[0].By?.Who);

            Assert.Equal("input", secondQuestions.Questions.Single(question => question.Kind == "pause").Answers[0].By?.Who);
            Assert.Equal("configuration", secondQuestions.Questions.Single(question => question.Kind == "loopBound").Answers[0].By?.Who);

            var configured = await kit.Service.AnswerAsync(
                kit.Tree.Path,
                "r2",
                "revise",
                question: null,
                text: "make it two ledgers",
                textFile: null,
                again: true,
                json: false,
                cancellationToken: Token).WaitAsync(Bound, Token);

            Assert.Equal((HarnessExit.Refused, "no answer of run 'r2' was given by a person, so there is no set to change"), (configured.ExitCode, configured.Message));
        }
    }

    /// <summary>Plan updates: an item changed or withdrawn while its work is under way, and items an amendment adds that share paths or a round's gate. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class PlanUpdates
    {
        /// <summary>
        /// The item an update changes, its implementer at work: that step is ended in order, with a handoff, and the item
        /// is done again by redo in the same worktree, then tested, folded, committed and reviewed, to the run's end.
        /// </summary>
        [Fact]
        public async Task TheItemAnUpdateChanges_ItsImplementerAtWorkIsEndedInOrderWithAHandoff_AndRedoDoesItAgainInTheSameWorktree()
        {
            using var temp = new TempDirectory();
            Held building = null!;
            var taken = 0;

            // A clock that holds the handoff turn's bound alone - the 180 s a step that declares no handoffSeconds is given
            // - and runs every other wait on the system's timer: the run polls and looks as it would, and the held builder,
            // which answers no turn, is passed its bound when the test says, never after the real seconds it names.
            var handoffBound = TimeSpan.FromSeconds(180);
            var clock = new TimerClock(holds: [handoffBound]);

            var kit = await PrepareAsync(
                temp,
                clock: clock,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        Asked("Which totals does the change mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report and its totals.",
                                ["done"] = "the report ships; its totals ship; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "changed",
                                        ["item"] = One(name: "two", owned: "src/two/**"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment makes the report total each region",
                                        ["keep"] = "the files the item already wrote",
                                        ["undo"] = "the view that holds no totals",
                                        ["instead"] = "the view with its totals of each region",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    building = agents.Hold("implementer", step => Interlocked.Increment(ref taken) <= 2);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            // The round builds its two items, both builders held at their work.
            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2,
                () => $"{Shown(kit)} | implementers asked: {kit.Agents.Of("implementer").Count}");

            // The change lands while both builders are at work.
            var amended = await AmendAsync(kit, "Also make the report total each region.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            // Nothing new started: the round's two builders are those the run asked, both still at their work.
            Assert.Equal(2, kit.Agents.Of("implementer").Count);

            _ = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The weekly one.");

            var approval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"drive: {(drive.IsCompleted ? $"{drive.Status}" : "running")} | raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            // The person approves the updated plan while both builders are still at work - the drive session itself goes
            // on waiting on them. The change names the item whose builder is at work: that step is ended in order -
            // stopped, ended for the update, its handoff written - and the item is done again by redo in the same
            // worktree, the agent its round made taken and not made again. No turn's bound is armed until then: looked at before
            // the answer is given, for the session at work may take it, and arm one, before this row goes on.
            Assert.Equal(0, clock.Waiting);
            var approving = AnswerOneAsync(kit, approval.Id, "approve");

            // The held builder answers no turn: once its turn's bound is armed - the one wait the clock holds - the clock is
            // moved past it, and the attempt is ended, handed off.
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            clock.Advance(handoffBound);

            FlowStepRecord? ended = null;
            AgentStepRequest? again = null;

            await WhenAsync(
                () =>
                {
                    ended = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.FirstOrDefault(step => step.Step.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Stopped));
                    again = kit.Agents.Of("implementer").FirstOrDefault(step => step.Prompt.Contains("the view that holds no totals", StringComparison.Ordinal));
                    return ended is not null && again is not null;
                },
                () => $"updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            Assert.Contains("ended for update", ended!.Error, StringComparison.Ordinal);
            Assert.Contains("done again", ended.Error, StringComparison.Ordinal);
            Assert.NotNull(ended.Handoff);

            // The visit that does the item again runs in the add step's name, whatever declaration carries it: it is told
            // the piece - what is taken back, and what is done in its place - and it works the worktree the ended step
            // worked, for the agent the round made is taken and not made again.
            var was = kit.Agents.Of("implementer").First(step => step.StepSpelt() == ended.Instance);

            Assert.Contains("the view with its totals of each region", again!.Prompt, StringComparison.Ordinal);
            Assert.Equal(was.Workspace.Worktree, again.Workspace.Worktree);
            Assert.NotNull(again.Workspace.Worktree);

            // The builders answer - the ended one's hold is over, and the other goes on with its item - and the answer,
            // once given, carries the run to its end: the item done again is tested, folded, committed and reviewed as
            // any item of the round is.
            building.Open();

            var approved = await approving;

            _ = await drive;

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"approve said: {approved.ExitCode} {approved.Message} | updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            // One implement done, one stopped ended for the update, and the visit that does the item again - in the add
            // step's name - done; and the item done again went through the same round any item does: its tests, its fold,
            // its checkpoint and its review.
            var implements = flow.Steps.Where(step => step.Step.EndsWith(".implement", StringComparison.Ordinal)).ToList();

            Assert.Equal(2, implements.Count);
            Assert.Equal(1, implements.Count(step => step.State == nameof(FlowInstanceState.Done)));

            // The visit that does the item again is the redo declaration's, run in the add step's name: its record says
            // what ran, and its instance is the place it holds in the round.
            var carried = again!.StepSpelt().Split('/')[0];
            var scope = string.Join('.', carried.Split('.')[..^1]);
            var carrier = Assert.Single(flow.Steps, step => step.Instance == carried);

            Assert.Equal(("rounds.items.redo", nameof(FlowInstanceState.Done)), (carrier.Step, carrier.State));

            // The item done again went through the same round any item does - its tests drawn as the workflow directs
            // them (skipped where the tree holds no legs, as every item's are), its fold, its checkpoint and its review.
            Assert.Contains(flow.Steps, step => step.Instance == $"{scope}.verify");

            foreach (var name in new[] { ".fold", ".checkpoint", ".fix" })
            {
                Assert.Contains(flow.Steps, step => step.Instance == $"{scope}{name}" && step.State == nameof(FlowInstanceState.Done));
            }

            // The update's entry: done, its changed piece placed, nobody told.
            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;
            var entry = Assert.Single(updates.Updates);

            Assert.Equal(("amendment", "done"), (entry.Cause, entry.State));
            Assert.Single(entry.Pieces!, piece => piece.Kind == "changed" && piece.ItemName() == "two");
            Assert.Empty(entry.Told ?? []);
        }

        /// <summary>
        /// The item an update withdraws, its work folded and committed: it is taken back by undo in a new agent, from
        /// what its fold wrote, and the removal is folded, committed and reviewed, to the run's end.
        /// </summary>
        [Fact]
        public async Task TheItemAnUpdateWithdraws_FoldedAndCommitted_IsTakenBackByUndoInANewAgent_AndTheRemovalFoldedCommittedAndReviewed()
        {
            using var temp = new TempDirectory();
            Held review = null!;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(name: "two", owned: "src/two/**"), One())),
                        Asked("What does taking the item back mean?"),
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "One item ships the report.",
                                ["done"] = "the report ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One()),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "removed",
                                        ["item"] = One(name: "two", owned: "src/two/**"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment withdraws the second item",
                                        ["keep"] = "",
                                        ["undo"] = "the report's second view, folded and committed",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    // The round's self-audit is held mid-flight, both items' work - the withdrawn one's among it -
                    // folded, committed and released whole before it: the round works on while the withdrawn item stands
                    // as the update finds it, its work in the main tree and its agent gone.
                    review = agents.Hold("auditor");
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            // The withdrawn item's work is folded, committed and released, and the round sits in its self-audit.
            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps is { } steps
                    && steps.Any(step => step.Instance == "rounds#1.items[0].release" && step.State == nameof(FlowInstanceState.Done))
                    && kit.Agents.Of("auditor").Count >= 1,
                () => $"{Shown(kit)}");

            var amended = await AmendAsync(kit, "In fact, ship the report alone.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            // Nothing new started: the round's two builders are those the run asked, both their items built.
            Assert.Equal(2, kit.Agents.Of("implementer").Count);

            _ = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The weekly one.");

            var approval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"drive: {(drive.IsCompleted ? $"{drive.Status}" : "running")} | raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            // The person approves the updated plan. The withdrawal names the item whose work was folded and committed:
            // it is taken back by undo, in a new agent, from what its fold wrote - the visit runs in the add step's name,
            // whatever declaration carries it.
            // The audit answers - the new agent the taking-back works in is made over the main tree, which no reader may
            // hold while it is - and the answer, once given, carries the run to its end: the removal is folded, committed
            // and reviewed as any item's work is.
            review.Open();

            var approving = AnswerOneAsync(kit, approval.Id, "approve");

            var approved = await approving;

            FlowStepRecord? undone = null;
            AgentStepRequest? takingBack = null;

            await WhenAsync(
                () =>
                {
                    var steps = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps;
                    undone = steps?.FirstOrDefault(step => step.Step.EndsWith(".undo", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done));
                    takingBack = kit.Agents.Of("implementer").FirstOrDefault(step => step.Prompt.Contains("the report's second view", StringComparison.Ordinal));
                    return undone is not null && takingBack is not null;
                },
                () => $"approve said: {approved.ExitCode} {approved.Message} | updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            // The new agent: the visit that takes the item back works a worktree of its own, not the one the withdrawn
            // item's builder worked.
            var was = kit.Agents.Of("implementer").First(step => step.StepSpelt() == "rounds#1.items[0].implement");

            Assert.NotEqual(was.Workspace.Worktree, takingBack!.Workspace.Worktree);

            _ = await drive;

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"approve said: {approved.ExitCode} {approved.Message} | updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            // The visit that takes the item back is the undo declaration's, run in the add step's name, and the removal
            // went through the same round any item's work does: its fold, its checkpoint and its review.
            Assert.Equal(("rounds.items.undo", nameof(FlowInstanceState.Done)), (undone!.Step, undone.State));

            var scope = string.Join('.', undone.Instance.Split('.')[..^1]);

            Assert.Contains(flow.Steps, step => step.Instance == $"{scope}.verify");

            foreach (var name in new[] { ".fold", ".checkpoint", ".fix" })
            {
                Assert.Contains(flow.Steps, step => step.Instance == $"{scope}{name}" && step.State == nameof(FlowInstanceState.Done));
            }

            // The update's entry: done, its removed piece placed, nobody told.
            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;
            var entry = Assert.Single(updates.Updates);

            Assert.Equal(("amendment", "done"), (entry.Cause, entry.State));
            Assert.Single(entry.Pieces!, piece => piece.Kind == "removed" && piece.ItemName() == "two");
            Assert.Empty(entry.Told ?? []);
        }

        /// <summary>
        /// An amendment that adds an item whose paths an item of the running round owns: the check of the updated plan
        /// returns it as a problem, nobody is asked to approve it, the planner settles it - resumed in its own
        /// conversation with the problem - and the person is asked only over the settled plan, whose item builds in the
        /// round under paths of its own, to the run's end.
        /// </summary>
        [Fact]
        public async Task AnAmendmentAddsAnItemWhosePathsARunningItemOwns_TheCheckReturnsTheProblem_ThePlannerSettlesIt_AndOnlyTheSettledPlanIsApproved()
        {
            using var temp = new TempDirectory();
            Held building = null!;
            var taken = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        Asked("Which view does the amendment mean?"),
                        // What the planner first returns: the invoices view as an item that owns the paths the running
                        // item 'one' owns - the check of the updated plan returns that as a problem.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Three items ship the report, the invoices view beside it.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "three", owned: "src/one/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "three", owned: "src/one/**", reuses: "src/tool.cs"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment adds the invoices view, as the item 'three'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }),
                        // What it returns once the check's problem is put to it: the same item, under paths of its own.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Three items ship the report, the invoices view under paths of its own.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "three", owned: "src/three/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "three", owned: "src/three/**", reuses: "src/tool.cs"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment adds the invoices view, as the item 'three', under paths of its own",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    building = agents.Hold("implementer", step => Interlocked.Increment(ref taken) <= 2);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2,
                () => $"{Shown(kit)} | implementers asked: {kit.Agents.Of("implementer").Count}");

            // The amendment lands while both builders are at work: it adds an item whose paths item 'one' owns.
            var amended = await AmendAsync(kit, "Also ship the invoices view.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            var update = await WhenOpenAsync(kit, question => question.Kind == "ask" && question.RaisedBy?.Step?.Contains(".plan-update", StringComparison.Ordinal) == true);

            // The builders answer and the planner's question is answered: the check of the updated plan returns the
            // ownership problem, and with it standing nobody is asked to approve - the planner is resumed with the
            // problem instead, in its own conversation, to settle it.
            building.Open();

            _ = await AnswerOneAsync(kit, update.Id, FlowQuestions.Idea, "The monthly one.");

            await WhenAsync(
                () => kit.Agents.Of("planner").Any(visit => visit.Prompt.Contains("no file is written by two items", StringComparison.Ordinal)),
                () => $"{Shown(kit)} | planner visits: {kit.Agents.Of("planner").Count}");

            // The planner settles: its resumed conversation was given the problem the check returned and the amendment.
            var settled = Assert.Single(kit.Agents.Of("planner"), visit => visit.Prompt.Contains("no file is written by two items", StringComparison.Ordinal));

            Assert.Contains("Also ship the invoices view.", settled.Prompt, StringComparison.Ordinal);

            // Only the settled plan is put to the person: the approval is raised in the planning the settling made, and
            // its question holds the settled plan, not the one the check refused.
            var approval = await WhenOpenAsync(
                kit,
                question => question.Options.Take(2).Select(option => option.Answer).SequenceEqual(["approve", "revise"]),
                () => $"drive: {(drive.IsCompleted ? $"{drive.Status}" : "running")} | raw: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "questions.jsonl"))} | {Shown(kit)}");

            Assert.EndsWith("#2.approval", approval.RaisedBy?.Step, StringComparison.Ordinal);
            Assert.Contains("under paths of its own", approval.ProblemShown!.Happened, StringComparison.Ordinal);

            _ = await drive;

            var approved = await AnswerOneAsync(kit, approval.Id, "approve");

            // The answer, once given, carries the run to its end: the settled item is built as one more work item of the
            // round, and nothing of the offending plan is placed anywhere.
            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"approve said: {approved.ExitCode} {approved.Message} | updates: {File.ReadAllText(Path.Combine(kit.RunOf().Directory, "updates.jsonl"))} | {Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            // The check's problem, as the run's own record holds it: the added item owned the running item's paths.
            var refused = Assert.Single(
                flow.Steps,
                step => step.Step.EndsWith(".check", StringComparison.Ordinal) && step.Output?["ok"]?.GetValue<bool>() == false);

            Assert.Contains("work items 'one' and 'three' both own", string.Join("\n", (refused.Output!["problems"] as JsonArray)!.Select(problem => (string)problem!)), StringComparison.Ordinal);

            // The settled item was built: three builders asked, three implements done.
            Assert.Equal(3, kit.Agents.Of("implementer").Count);

            Assert.Equal(3, flow.Steps.Count(step => step.Step.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));

            // The update's entry: done, and the piece it placed is the settled item, under paths of its own - never the
            // one the check refused.
            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;
            var entry = Assert.Single(updates.Updates);

            Assert.Equal(("amendment", "done"), (entry.Cause, entry.State));

            var added = Assert.Single(entry.Pieces!, piece => piece.Kind == "added");

            Assert.Equal("three", added.ItemName());
            Assert.Equal(["src/three/**"], [.. ((JsonArray)added.Item!["ownedPaths"]!).Select(paths => (string)paths!)]);
        }

        [Fact]
        public async Task AnAmendmentAddsAnItemTheNextRoundsOwnItemSharesAFileWith_TheCheckThatOpensTheRoundRaisesAPlanUpdate_Waits_AndOnlyTheSettledRoundBuilds()
        {
            using var temp = new TempDirectory();
            Held auditing = null!;
            var audits = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One(), One(name: "two", owned: "src/two/**"))),
                        // What it returns for the amendment: the whole plan again, with the invoices view as an item of
                        // its own - checked with the round's items, approved, and owed to the round that opens next.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Three items ship the report, the invoices view beside it.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "four", owned: "src/shared/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "four", owned: "src/shared/**", reuses: "src/tool.cs"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment adds the invoices view, as the item 'four'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }),
                        // What it returns for the plan check that raised the update: the same item, under paths the
                        // round's own item does not share.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Three items ship the report, the invoices view under paths of its own.",
                                ["done"] = "the report ships; its view ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "four", owned: "src/four/**", reuses: "src/tool.cs")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "changed",
                                        ["item"] = One(name: "four", owned: "src/four/**", reuses: "src/tool.cs"),
                                        ["for"] = "",
                                        ["changed"] = "the round's own item 'three' and 'four' shared a file: 'four' moves to paths of its own",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    auditing = agents.Hold("auditor", _ => Interlocked.Increment(ref audits) == 1);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            // The amendment lands where the plan's own words put it: while the first round is at its audit, past its
            // items, so the work it adds is owed to the round that opens next.
            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2 && kit.Agents.Of("auditor").Count >= 1,
                () => $"{Shown(kit)}");

            var amended = await AmendAsync(kit, "Also ship the invoices view.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            // The amendment's plan is approved: its settle's approval, in the planning it made.
            var first = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains("the invoices view beside it", StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}");

            // The first round's audit concludes: not clean, and the second round is its items - one of them owning the
            // file the amendment's item owes. With it ended, nothing of the run can go on but the amendment's approval,
            // and the drive ends paused on it.
            auditing.Open(with: Completed(SelfAudit(clean: false, items: [One(name: "three", owned: "src/shared/**", reuses: "src/tool.cs")])));

            _ = await drive;

            _ = await AnswerOneAsync(kit, first.Id, "approve");

            // The second round opens at its check: the round's own item and the owed one share a file, and the check
            // raises a plan update and waits - no work item of the round begins, and nobody is asked to build them as
            // they are. The planner is given the check's problems, in its own conversation.
            var settled = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains("the invoices view under paths of its own", StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}");

            var given = Assert.Single(kit.Agents.Of("planner"), visit => visit.Prompt.Contains("found what does not pass as the round opens", StringComparison.Ordinal));

            Assert.Contains("a plan check, 'rounds#2.item-check', found what does not pass as the round opens:", given.Prompt, StringComparison.Ordinal);
            Assert.Contains("work items 'three' and 'four' both own", given.Prompt, StringComparison.Ordinal);

            // The settled plan is approved; the check runs again on the list as it now is, and passes; the round builds
            // the settled items - and no fold of them is refused, wherever either came from.
            _ = await AnswerOneAsync(kit, settled.Id, "approve");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"{Shown(kit)}");

            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.DoesNotContain(flow.Steps, step => step.Step.EndsWith(".fold", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Failed));

            // The check that opened the round: its first visit waits no more - stopped for the update it raised - and
            // its second ends on what it found, the settled list.
            var opening = flow.Steps.Where(step => step.Instance.Equals("rounds#2.item-check", StringComparison.Ordinal) || step.Instance.StartsWith("rounds#2.item-check+", StringComparison.Ordinal)).ToList();

            Assert.Contains(opening, step => step.State == nameof(FlowInstanceState.Stopped) && step.EndedFor == "u2");
            Assert.Contains(opening, step => step.State == nameof(FlowInstanceState.Done) && step.Output?["ok"]?.GetValue<bool>() == true);

            // The round built the settled items: the audit's own and the amendment's, under paths they do not share - the
            // settled one done again, in the place it holds in the round.
            Assert.Equal(4, kit.Agents.Of("implementer").Count);

            Assert.Equal(4, flow.Steps.Count(step => step.Instance.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));

            // The updates the run took: the amendment, owed to the round that opened next, and the plan check's, raised
            // as the round opened - its cause the check that found what does not pass, with its problems.
            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;

            Assert.Equal([("amendment", "done"), ("planCheck", "done")], [.. updates.Updates.Select(update => (update.Cause, update.State))]);

            var raised = updates.Updates[^1];

            Assert.Equal("rounds#2.item-check", raised.Check);
            Assert.Contains(raised.Problems!, problem => problem.Contains("work items 'three' and 'four' both own", StringComparison.Ordinal));

            var moved = Assert.Single(raised.Pieces!, piece => piece.Kind == "changed");

            Assert.Equal("four", moved.ItemName());
            Assert.Equal(["src/four/**"], [.. ((JsonArray)moved.Item!["ownedPaths"]!).Select(paths => (string)paths!)]);
            Assert.NotNull(moved.OwedTo);
        }

        /// <summary>
        /// An amendment made while the second round is at its gate - its audit, past its items, its loop's own bound spent -
        /// is given a third round, named in the report; one made past the items of that third round, one once the run's
        /// write-down has begun and one to the run that has ended are each refused with its sentence, and nothing of the
        /// refused ones is recorded.
        /// </summary>
        [Fact]
        public async Task AnAmendmentAtTheSecondRoundsGate_IsGivenAThirdRoundNamedInTheReport_AndOnesPastItsItems_InTheWriteDownAndToTheEndedRun_AreEachRefused()
        {
            using var temp = new TempDirectory();
            Held auditing = null!;
            Held writing = null!;
            var audits = 0;
            var scribes = 0;

            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One())),
                        // What it returns for the amendment: the whole plan again, with the ledger as an item of its own -
                        // checked, approved, and owed to the round that runs next.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report, and the amendment adds the ledger as a third.",
                                ["done"] = "the report ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**"), One(name: "three", owned: "src/three/**")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "three", owned: "src/three/**"),
                                        ["for"] = "",
                                        ["changed"] = "the amendment adds the ledger, as the item 'three'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    agents.Queue(
                        "auditor",
                        // The first round's audit: not clean, and the second round is its items. The third round's: work
                        // left still, so the loop asks at its bound once that round has ended.
                        Completed(SelfAudit(clean: false, items: [One(name: "two", owned: "src/two/**")])),
                        Completed(SelfAudit(clean: false, items: [One(name: "left", owned: "src/left/**")])));

                    // The second round's audit is the gate the amendment is made at; the run's write-down is held at its
                    // handoff.
                    auditing = agents.Hold("auditor", _ => Interlocked.Increment(ref audits) == 2);
                    writing = agents.Hold("scribe", _ => Interlocked.Increment(ref scribes) == 1);
                });

            // The rounds loop asks at its bound where the configuration would answer for it: the window an amendment past
            // the items of the last round stands in.
            await EditShippedAsync(kit, WithoutConfiguredLoopBounds);

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var drive = AnswerAsync(kit, "approve");

            // The amendment lands where the plan's own words put it: while the second round is at its audit, past its
            // items, its loop's own bound spent - so the work it adds is owed to a third round, added for the update.
            await WhenAsync(
                () => kit.Agents.Of("implementer").Count >= 2 && kit.Agents.Of("auditor").Count >= 2,
                () => $"{Shown(kit)}");

            var amended = await AmendAsync(kit, "Also ship the ledger.");

            Assert.True(amended.ExitCode == HarnessExit.Success, $"{amended.Message} | {Shown(kit)}");

            // The amendment's plan is approved: its settle's approval, in the planning it made.
            var settle = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains("adds the ledger as a third", StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}");

            _ = await AnswerOneAsync(kit, settle.Id, "approve");

            // The update is done while the second round still stands at its audit, and the run is given its third round.
            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())?.Updates.FirstOrDefault(update => update.Id == "u1") is { State: "done", AddedIteration: "rounds#3" },
                () => $"{Shown(kit)}");

            // The second round's audit concludes clean: the loop would end, and runs its third round instead - the one the
            // update was given, the owed item alone.
            auditing.Open(with: Completed(SelfAudit(clean: true)));

            await WhenAsync(() => kit.Agents.Of("implementer").Count >= 3, () => $"{Shown(kit)}");

            // The third round's audit finds what is left and names nothing more to build: the loop asks at its bound, past
            // every item of every round it may run, and the run pauses on the question.
            var bound = await WhenOpenAsync(kit, question => question.Kind == "loopBound", () => $"{Shown(kit)}");

            _ = await drive;

            // An amendment past the items of that third round: refused, for no round it may run would carry the work out.
            var past = await AmendAsync(kit, "And the summary page too.");

            Assert.Equal(HarnessExit.Refused, past.ExitCode);
            Assert.Equal(
                "run 'r1' is past the work items of round 3 of 'rounds', the last it can run (2 by its own bound, and the 1 that amend.maxAddedIterations lets updates add): nothing would carry the change out. Start a run for the request once this one has ended",
                past.Message);

            // The loop's bound is accepted and the run writes down what it built; held there, past the step its amend
            // block names, a third amendment is refused.
            var tail = AnswerOneAsync(kit, bound.Id, "accept");

            await WhenAsync(() => kit.Agents.Of("scribe").Count >= 1, () => $"{Shown(kit)}");

            var written = await AmendAsync(kit, "And the handoff rewritten.");

            Assert.Equal(HarnessExit.Refused, written.ExitCode);
            Assert.Equal(
                "run 'r1' has started 'notes': what it built is being written down, and its plan is no longer changed. Start a run for the request once this one has ended",
                written.Message);

            writing.Open();
            _ = await tail;

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"{Shown(kit)}");

            // To a run that has ended: nothing left to go back to.
            var ended = await AmendAsync(kit, "One more thing.");

            Assert.Equal(HarnessExit.Refused, ended.ExitCode);
            Assert.Equal("run 'r1' is done; there is nothing left to go back to", ended.Message);

            // The run took one amendment, and it was given the third round: every round built its items - the third the
            // owed item alone - and nothing of the refused ones was recorded, and the report names the round the update
            // was given.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

            Assert.Equal(3, kit.Agents.Of("implementer").Count);
            Assert.Equal(3, flow.Steps.Count(step => step.Instance.EndsWith(".implement", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));
            Assert.Contains(flow.Steps, step => step.Instance == "rounds#3" && step.State == nameof(FlowInstanceState.Done));
            Assert.Contains(flow.Steps, step => step.Instance == "rounds#3.items" && step.State == nameof(FlowInstanceState.Done));

            var updates = kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())!;

            Assert.Equal([("amendment", "done", "rounds#3")], [.. updates.Updates.Select(update => (update.Cause, update.State, update.AddedIteration))]);

            var added = Assert.Single(updates.Updates[0].Pieces!, piece => piece.Kind == "added");

            Assert.Equal("three", added.ItemName());
            Assert.Equal("the next iteration of 'rounds'", added.OwedTo);

            Assert.Contains("  - round 3 of 'rounds' was added for update u1", File.ReadAllText(kit.RunOf().ReportFile), StringComparison.Ordinal);
        }
    }

    /// <summary>The advisor and the run's status: a recommendation arriving into the open question, the repository's bar, and what a run says of itself. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class AdvisorAndStatus
    {
        /// <summary>
        /// A question the engine raises is answered mid-run, while the run's own asking of an advisor still runs on beside
        /// it: a review loop at its bound in a copy of the entry that does not answer it is open at once with its
        /// recommendation sought - the advisor's run a branch the question does not stop - and answered before the advisor
        /// ends, which ends the advisor's asking; the loop takes the answer and the run goes on to its end, the
        /// recommendation said as cancelled by the answer that ended it.
        /// </summary>
        [Fact]
        public async Task AQuestionRaisedWhileTheAdvisorStillRunsOn_IsAnsweredMidRun_AndEndsTheAdvisor()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents => agents.Queue(
                    "reviewer-correctness",
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false)))));

            await EditShippedAsync(kit, WithoutConfiguredLoopBounds);

            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "backlog.md"), "# Backlog\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "the backlog the run files what it leaves in", Token);

            // The advisor, held mid-asking: a branch of the run still working while the question is open.
            var advising = kit.Agents.Hold("advisor");

            var run = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes", "backlog=docs/backlog.md");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())?.Open.Any(question => question.Kind == "loopBound") == true
                    && kit.Agents.Of("advisor").Count > 0,
                () =>
                {
                    var asked = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf());
                    return $"{(run.IsCompletedSuccessfully ? $"{run.Result.ExitCode} {run.Result.Message}" : run.Status.ToString())}"
                        + $" | bound open: {asked?.Open.Any(question => question.Kind == "loopBound")} | advisor asked: {kit.Agents.Of("advisor").Count} | {Shown(kit)}";
                });

            var open = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open.Single(question => question.Kind == "loopBound");

            // The advisor was sought and is still running - held, its asking not ended: what the answer will end.
            Assert.Single(kit.Agents.Of("advisor"));

            _ = await AnswerOneAsync(kit, open.Id, "accept");

            var done = await run;

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The question carries the person's answer, and the advisor's asking was ended by it - a recommendation that
            // never arrived, said as cancelled with the answer that ended it.
            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;
            var bound = questions.Questions.Single(question => question.Kind == "loopBound");

            Assert.Equal(("answered", "accept", "person"), (bound.State, bound.Answers.Single().Answer, bound.Answers.Single().By!.Who));
            Assert.Equal("cancelled", bound.Recommendation!.State);
            Assert.Contains("answered by a person while the advisor ran", bound.Recommendation.Why, StringComparison.Ordinal);

            // What the loop left was filed in the backlog, as the bound's answer says.
            var handoff = kit.Agents.Of("scribe").Single();

            Assert.Contains("The report ships without its frame", handoff.Prompt, StringComparison.Ordinal);
            Assert.Contains("docs/backlog.md", handoff.Prompt, StringComparison.Ordinal);
            Assert.Empty(questions.Open);
        }

        /// <summary>
        /// The advisor's recommendation arrives while the question is still open: it is in the record with who gave it, and
        /// in list-orchestrator's saying of the open question; an advisor that ends without an answer leaves the question
        /// saying one was sought and not obtained, and the bound is still asked of the person, who answers it; and an entry
        /// that names no advisor at all is never started, the refusal naming the block init writes.
        /// </summary>
        [Fact]
        public async Task TheAdvisorsRecommendationArrivesIntoTheOpenQuestion_AnAdvisorWithoutAnAnswerIsSoughtAndNotObtained_AndAnEntryThatNamesNone_SaysSo()
        {
            using var withAdvice = new TempDirectory();
            var kit = await PrepareAsync(
                withAdvice,
                script: agents => agents.Queue(
                    "reviewer-correctness",
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false))),
                    Completed(Review(Finding(severity: "high", production: false)))));

            await EditShippedAsync(kit, WithoutConfiguredLoopBounds);

            OrchestrationKit.Write(kit.Tree.Path, Path.Combine("docs", "backlog.md"), "# Backlog\n");
            await kit.Harness.CommitAllAsync(kit.Tree.Path, "the backlog the run files what it leaves in", Token);

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            var open = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open.Single(question => question.Kind == "loopBound");
            var given = open.Recommendation!;

            Assert.True(("given", "advisor", "more") == (given.State, given.By, given.Answer), $"{given.State}: {given.Why}");

            // The listing says the open question, with the recommendation in it.
            var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Tree.Path, "r1", steps: false, questions: true, json: false, Token);
            var lines = string.Join("\n", listed.Details ?? []);

            Assert.Contains($"open question {open.Id} (loopBound)", lines, StringComparison.Ordinal);
            Assert.Contains("recommended: 'more'", lines, StringComparison.Ordinal);

            var answered = await AnswerOneAsync(kit, open.Id, "accept");

            Assert.True(HarnessExit.Success == answered.ExitCode, $"{answered.Message} | {string.Join(" | ", answered.Details ?? [])} | {Shown(kit)}");

            // The report of the ended run holds the recommendation, with who gave it.
            var report = File.ReadAllText(kit.RunOf().ReportFile);

            Assert.Contains("recommended: 'more', the repository's bar decides it", report, StringComparison.Ordinal);

            // An advisor whose every attempt fails leaves the question saying one was sought and not obtained, and the
            // person is still asked.
            using var withoutAnAnswer = new TempDirectory();
            var other = await PrepareAsync(
                withoutAnAnswer,
                script: agents =>
                {
                    agents.Queue(
                        "advisor",
                        [.. Enumerable.Repeat(new AgentRunResult(AgentRunStatus.Failed, Error: "the step ran past its 00:10:00"), 48)]);
                    agents.Queue(
                        "reviewer-correctness",
                        Completed(Review(Finding(severity: "high", production: false))),
                        Completed(Review(Finding(severity: "high", production: false))),
                        Completed(Review(Finding(severity: "high", production: false))),
                        Completed(Review(Finding(severity: "high", production: false))),
                        Completed(Review(Finding(severity: "high", production: false))),
                        Completed(Review(Finding(severity: "high", production: false))));
                });

            await EditShippedAsync(other, WithoutConfiguredLoopBounds);
            OrchestrationKit.Write(other.Tree.Path, Path.Combine("docs", "backlog.md"), "# Backlog\n");
            await other.Harness.CommitAllAsync(other.Tree.Path, "the backlog the run files what it leaves in", Token);

            var held = await StartAsync(other, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, held.ExitCode);
            var notObtained = other.Harness.OrchestrationStore.ReadSpeltQuestions(other.RunOf())!.Open.Single(question => question.Kind == "loopBound");

            Assert.Equal(("notObtained", null), (notObtained.Recommendation!.State, notObtained.Recommendation.Answer));
            Assert.Contains("one was sought and not obtained", notObtained.Recommendation.Why, StringComparison.Ordinal);
            Assert.Contains("the step ran past its 00:10:00", notObtained.Recommendation.Why, StringComparison.Ordinal);

            _ = await AnswerOneAsync(other, notObtained.Id, "accept");

            Assert.Equal(nameof(FlowRunStatus.Done), other.Harness.OrchestrationStore.ReadSpeltFlow(other.RunOf())!.Status);

            // An entry that names no advisor is never started: every question is recommended before a person is asked
            // it, so the run's start refuses the workflow, naming the block init writes, and nothing of a run is made.
            using var withoutAdvisor = new TempDirectory();
            var third = await PrepareAsync(withoutAdvisor);

            await EditWorkflowAsync(third, lines => WithoutEntry(lines, "advisor:"));

            var refused = await StartAsync(third, "request=Ship the orders report.");

            Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
            Assert.Contains(
                $"the workflow names no advisor; every question the engine raises is recommended by the advisor before a person is asked it, so a workflow a run is started of names one. Write the block init writes at the file's top level - {WorkflowTemplates.ShippedAdvisor} - ",
                string.Join("\n", refused.Details ?? []),
                StringComparison.Ordinal);
            Assert.Null(third.Harness.OrchestrationStore.ReadSpeltFlow(third.RunOf()));
            Assert.Empty(third.Agents.Of("advisor"));
        }

        /// <summary>
        /// The repository's bar for a recommendation is read as each question is raised, never kept by the run: the advisor
        /// of the first question is given the file as it stands, and one edited between two questions of one run - the plan
        /// sent back and approved again - reaches only the second, whose advisor follows the new text.
        /// </summary>
        [Fact]
        public async Task TheRepositorysBar_IsReadAsEachQuestionIsRaised_AnEditHoldingFromTheNext()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents => agents.Queue("planner", Completed(Plan(One())), Completed(Plan(One(), One(name: "two", owned: "src/two/**")))));

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            var first = kit.Agents.Of("advisor").Single();

            Assert.Contains("Recommend the solution that is best for the long term", first.Prompt, StringComparison.Ordinal);

            // With the first question still open, the repository's bar is edited: the run keeps no copy of it, and the
            // question the plan's return raises reads the file as it stands then.
            var bar = Path.Combine(kit.Tree.Path, ".harness-config", "workflows", "implementation", "recommendations.md");
            File.WriteAllLines(
                bar,
                [
                    "# How recommendations are made in this repository",
                    string.Empty,
                    "## The bar",
                    string.Empty,
                    "1. Recommend nothing that ships without a frame; the frame is the repository's own.",
                ]);

            var revised = await AnswerAsync(kit, "revise", "Make it two items.");

            Assert.Equal(FlowExit.Paused, revised.ExitCode);

            var second = kit.Agents.Of("advisor")[1];

            Assert.Contains("Recommend nothing that ships without a frame", second.Prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("Recommend the solution that is best for the long term", second.Prompt, StringComparison.Ordinal);

            _ = await AnswerAsync(kit, "approve");

            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);
        }

        /// <summary>
        /// The status of a run at each of its moments - waiting on its approval, at work in its first round, done - is the
        /// engine's facts and the reporter's words, and the call changes no file of the run but its own record under
        /// <c>asks/</c>, its cost the person's and never the run's; where the slot holds no key for the reporter's model the
        /// facts are still the answer, with why no model worded them; a person's question is answered from a step's notes
        /// the run's records hold; and the listing of its questions holds both answers of the changed set and what became
        /// of each.
        /// </summary>
        [Fact]
        public async Task ARunsStatusAtItsQuestionItsWorkAndItsEnd_IsTheFactsAndTheReportersWords_ChangingNoFileOfTheRun_AndWithNoKeyForTheReportersModelItSaysSo_AnAskIsAnsweredFromAStepsNotes_AndTheQuestionsListingHoldsEveryAnswer()
        {
            using var temp = new TempDirectory();
            Held firstImplement = null!;
            Held firstAudit = null!;
            Held secondAudit = null!;

            // The reporter serves the keyed model alone: its tier's first entry - the client that signs in with the
            // machine's login - is taken out, so a slot that holds no key holds none for it.
            var serving = ZaiModelOf(ReportersTier);

            AgentRunResult Worded(string text) => new(AgentRunStatus.Completed, FinalText: text) { Model = serving };

            var kit = await PrepareAsync(
                temp,
                adjust: WithoutTheLoginModelOfTheReportersTier,
                script: agents =>
                {
                    agents.Queue(
                        "planner",
                        Completed(Plan(One())),
                        // What it returns for the change: the whole plan again, the ledger one more item - checked and
                        // approved again, owed to the round that runs next.
                        Completed(
                            new JsonObject
                            {
                                ["summary"] = "Two items ship the report; the change adds the ledger as a second.",
                                ["done"] = "the report ships; its test holds",
                                ["source"] = "made",
                                ["departures"] = new JsonArray(),
                                ["disagreement"] = null,
                                ["items"] = new JsonArray(One(), One(name: "two", owned: "src/two/**")),
                                ["scope"] = new JsonArray(
                                    new JsonObject
                                    {
                                        ["kind"] = "added",
                                        ["item"] = One(name: "two", owned: "src/two/**"),
                                        ["for"] = "",
                                        ["changed"] = "the change adds the ledger, as the item 'two'",
                                        ["keep"] = "",
                                        ["undo"] = "",
                                        ["instead"] = "",
                                    }),
                                ["preExisting"] = new JsonArray(),
                            }));

                    // The first round's implement is held to leave its notes: what the person's question asks is in the
                    // run's records, as every agent's run keeps them.
                    firstImplement = agents.Hold("implementer", step => step.StepSpelt().StartsWith("rounds#1", StringComparison.Ordinal));

                    firstAudit = agents.Hold("auditor", step => step.StepSpelt().StartsWith("rounds#1.self-audit", StringComparison.Ordinal));
                    secondAudit = agents.Hold("auditor", step => step.StepSpelt().StartsWith("rounds#2.self-audit", StringComparison.Ordinal));

                    // The reporter's own answers: three statuses, a person's question, and - where the slot holds no key
                    // for its model - the answer a run with no credential gives.
                    agents.Queue(
                        "reporter",
                        Worded("The run waits on its approval."),
                        Worded("The second round is at its self-audit."),
                        Worded("The run is done; both items shipped."),
                        Worded("In src/one.cs, as the notes of the implement of 'one' say."),
                        new AgentRunResult(AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing, Error: "the run was given no credential, and every request is signed with a key"));
                });

            await EditWorkflowAsync(kit, "implementation.yml", WithTenMinutesToChangeAnAnswer);

            // It waits on a question: the approval open, the run paused on it. The call answers with the facts - the
            // question among them, and the command that answers it - worded by the reporter, and changes no file of the
            // run but its own record.
            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            var approval = Questions(kit).Questions.Single(question => question.Kind == "pause");
            var atQuestion = await AskingOnlyAsync(kit, () => kit.Service.AskStatusAsync(kit.Tree.Path, "r1", json: false, Token).WaitAsync(Bound, Token));

            Assert.Equal(HarnessExit.Success, atQuestion.ExitCode);
            Assert.StartsWith($"run 'r1' (workflow '{WorkflowTemplates.ShippedWorkflowName}'), as of ", atQuestion.Message, StringComparison.Ordinal);

            var atQuestionText = string.Join("\n", atQuestion.Details!);

            Assert.Contains($"question {approval.Id} (pause) since ", atQuestionText, StringComparison.Ordinal);
            Assert.Contains($"answer-orchestrator r1 <answer> --question {approval.Id}", atQuestionText, StringComparison.Ordinal);
            Assert.Contains(
                " is of a step that has ended no instance Done in this run",
                atQuestionText,
                StringComparison.Ordinal);
            Assert.Equal("The run waits on its approval.", atQuestion.Details!.Single(line => line == "The run waits on its approval."));
            Assert.Equal(
                $"This answer cost an unknown amount ({serving}). It is not counted in the run's budget.",
                atQuestion.Details!.Single(line => line.StartsWith("This answer cost", StringComparison.Ordinal)));

            // The reporter was given the facts and where the records are, its reads narrowed to the run's directory.
            var statusAsked = kit.Agents.Of("reporter")[0];

            Assert.StartsWith("Say how this run stands, for a person who asked.", statusAsked.Prompt, StringComparison.Ordinal);
            Assert.Contains("## The facts", statusAsked.Prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("## The question", statusAsked.Prompt, StringComparison.Ordinal);
            Assert.Contains(kit.RunOf().Directory, statusAsked.Prompt, StringComparison.Ordinal);
            Assert.Equal(kit.RunOf().Directory, statusAsked.Ground!.ReporterRoot);
            Assert.Equal(serving, statusAsked.Model);
            Assert.True(statusAsked.Order![0].Usable, $"{statusAsked.Order[0].Model} is not usable");

            var asks = statusAsked.RecordDirectory!;

            Assert.StartsWith(kit.RunOf().Directory, asks, StringComparison.Ordinal);
            Assert.Contains($"{Path.DirectorySeparatorChar}asks{Path.DirectorySeparatorChar}", asks, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(asks, "facts.md")), "the facts as given are kept in the call's own record");
            Assert.Contains($"record: {asks}", atQuestion.Details!, StringComparer.Ordinal);

            // It works: the first round built its item and, the change approved again, the second round is building the
            // ledger. The facts say what is running and when the run may finish - a range now, for a step of what is left
            // has ended Done once in this run - and the call leaves the run's files as it found it, the engine parked at
            // the implement.
            var drive = AnswerAsync(kit, "approve");

            await WhenAsync(() => kit.Agents.Of("implementer").Count >= 1, () => $"{Shown(kit)}");

            // The first round's implement leaves its notes, as every agent's run does: the answer to the person's later
            // question is in the run's records from here on.
            File.WriteAllText(
                Path.Combine(kit.Agents.Of("implementer")[0].RecordDirectory!, OrchestratorLayout.StepNotesFileName),
                "the item 'one' lives in src/one.cs, made as one file");

            firstImplement.Open();

            await WhenAsync(() => kit.Agents.Of("auditor").Count >= 1, () => $"{Shown(kit)}");

            // The approval answered 'approve' and changed to 'revise' within its window: the plan is approved again and
            // the ledger is owed to the round that runs next.
            var changed = await ChangeAsync(kit, "revise", "Also ship the ledger.");

            Assert.True(HarnessExit.Success == changed.ExitCode, $"{changed.ExitCode}: {changed.Message} | {Shown(kit)}");

            await WhenAsync(() => kit.Agents.Of("planner").Count >= 2, () => $"{Shown(kit)}");

            var settle = await WhenOpenAsync(
                kit,
                question => question.ProblemShown?.Happened?.Contains("adds the ledger as a second", StringComparison.Ordinal) == true,
                () => $"{Shown(kit)}");

            _ = await AnswerOneAsync(kit, settle.Id, "approve");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltUpdates(kit.RunOf())?.Updates.FirstOrDefault(update => update.Id == "u1") is { State: "done" },
                () => $"{Shown(kit)}");

            firstAudit.Open(with: Completed(SelfAudit(clean: false, items: [One(name: "two", owned: "src/two/**")])));

            await WhenAsync(() => kit.Agents.Of("implementer").Count >= 2 && kit.Agents.Of("auditor").Count >= 2, () => $"{Shown(kit)}");

            // It works: the second round built the ledger and its audit is at work. The facts say what is running and
            // when the run may finish - a range now, for a step of what is left, this run's audits, has ended Done once
            // in it - and the call leaves the run's files as it found it, the engine parked at the audit.
            var atWork = await AskingOnlyAsync(kit, () => kit.Service.AskStatusAsync(kit.Tree.Path, "r1", json: false, Token).WaitAsync(Bound, Token));

            Assert.Equal(HarnessExit.Success, atWork.ExitCode);

            var atWorkText = string.Join("\n", atWork.Details!);

            Assert.Contains("rounds#2.self-audit (reason, agent '", atWorkText, StringComparison.Ordinal);
            Assert.Contains(", attempt 1) for ", atWorkText, StringComparison.Ordinal);
            Assert.Contains("between ", atWorkText, StringComparison.Ordinal);
            Assert.Contains(" more, from the ", atWorkText, StringComparison.Ordinal);
            Assert.Equal("The second round is at its self-audit.", atWork.Details!.Single(line => line == "The second round is at its self-audit."));

            secondAudit.Open();

            var done = await drive;

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.ExitCode}: {done.Message} | {Shown(kit)}");

            await WhenAsync(
                () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                () => $"{Shown(kit)}");

            // It has ended: no estimate and nothing more can come, the facts saying both, and the reporter's words beside
            // them.
            var atEnd = await AskingOnlyAsync(kit, () => kit.Service.AskStatusAsync(kit.Tree.Path, "r1", json: false, Token).WaitAsync(Bound, Token));

            Assert.Equal(HarnessExit.Success, atEnd.ExitCode);
            Assert.Contains(": done, ran for ", atEnd.Message, StringComparison.Ordinal);

            var atEndText = string.Join("\n", atEnd.Details!);

            Assert.Contains("none: the run has ended", atEndText, StringComparison.Ordinal);
            Assert.Contains("nothing more can come", atEndText, StringComparison.Ordinal);
            Assert.Contains(" tokens spent", atEndText, StringComparison.Ordinal);
            Assert.Equal("The run is done; both items shipped.", atEnd.Details!.Single(line => line == "The run is done; both items shipped."));

            // A person's question whose answer is in a step's notes: the reporter is given the question and the facts,
            // and its answer names what the records hold.
            var asked = await AskingOnlyAsync(kit, () => kit.Service.AskAsync(kit.Tree.Path, "r1", "where does the one item live?", json: false, Token).WaitAsync(Bound, Token));

            Assert.Equal(HarnessExit.Success, asked.ExitCode);
            Assert.Equal($"run 'r1' answered the question, worded by {serving}", asked.Message);
            Assert.Equal("In src/one.cs, as the notes of the implement of 'one' say.", asked.Details!.Single(line => line == "In src/one.cs, as the notes of the implement of 'one' say."));

            var askVisit = kit.Agents.Of("reporter").Single(visit => visit.Prompt.Contains("## The question", StringComparison.Ordinal));

            Assert.StartsWith("Answer a person's question about this run, from its records.", askVisit.Prompt, StringComparison.Ordinal);
            Assert.Contains($"## The question\n\nwhere does the one item live?\n\n## The facts", askVisit.Prompt, StringComparison.Ordinal);
            Assert.Contains(kit.RunOf().Directory, askVisit.Prompt, StringComparison.Ordinal);

            var implement = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps
                .Single(step => step.Instance.StartsWith("rounds#1", StringComparison.Ordinal) && step.Instance.EndsWith(".implement", StringComparison.Ordinal));

            Assert.Contains(
                "the item 'one' lives in src/one.cs",
                File.ReadAllText(Path.Combine(kit.RunOf().InstanceDirectory(implement.Instance, implement.Agent!), OrchestratorLayout.StepNotesFileName)),
                StringComparison.Ordinal);

            // The slot holds no key for the reporter's model: the facts are still the answer, said why no model worded
            // them, and the order the reporter was given holds no usable entry and no credential.
            OrchestrationKit.Write(kit.Tree.Path, Path.Combine(".harness-config", "workflows", ".env", "a.env"), string.Empty);

            var keyless = await AskingOnlyAsync(kit, () => kit.Service.AskStatusAsync(kit.Tree.Path, "r1", json: false, Token).WaitAsync(Bound, Token));

            Assert.Equal(HarnessExit.Success, keyless.ExitCode);
            Assert.StartsWith($"run 'r1' (workflow '{WorkflowTemplates.ShippedWorkflowName}'), as of ", keyless.Message, StringComparison.Ordinal);
            Assert.Contains("no model worded this: the run was given no credential, and every request is signed with a key", string.Join("\n", keyless.Details!), StringComparison.Ordinal);
            Assert.Equal("This answer cost nothing: no model worded it.", keyless.Details!.Single(line => line.StartsWith("This answer cost", StringComparison.Ordinal)));

            var keylessVisit = kit.Agents.Of("reporter")[^1];

            Assert.All(keylessVisit.Order!, entry => Assert.False(entry.Usable, $"{entry.Model} stayed usable"));
            Assert.Null(keylessVisit.Credential);

            // The listing holds every question of the run - the approval the change changed and the settle of its plan,
            // both answers of the one and the person's answer of the other - and what became of each.
            var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Tree.Path, "r1", steps: false, questions: true, json: false, Token).WaitAsync(Bound, Token);

            Assert.Equal(HarnessExit.Success, listed.ExitCode);
            Assert.True(
                (listed.Details ?? []).Count(line => line.StartsWith("  question ", StringComparison.Ordinal)) == 2,
                $"{listed.Message} | questions: {string.Join(", ", Questions(kit).Questions.Select(question => $"{question.Id}/{question.Kind}/{question.State}/{question.Answers.Count} answer(s)"))}");

            var questions = Questions(kit).Questions;
            var changedSet = questions.Single(question => question.Kind == "pause" && question.Answers.Count == 2);
            var settled = questions.Single(question => question.Kind == "pause" && question.Answers.Count == 1);
            var listedText = string.Join("\n", listed.Details!);

            Assert.Contains($"question {changedSet.Id} (pause, answered): ", listedText, StringComparison.Ordinal);
            Assert.Contains("  answered 'approve' by a person, through answer-orchestrator", listedText, StringComparison.Ordinal);
            Assert.Contains("  answered 'revise' by a person, through answer-orchestrator: \"Also ship the ledger.\"", listedText, StringComparison.Ordinal);
            Assert.Contains($"question {settled.Id} (pause, answered): ", listedText, StringComparison.Ordinal);
        }
    }

    /// <summary>Sessions and budgets: the USD budget, turn limits, safe pauses and hard stops, a full context, models declining and accounts at their limit. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class SessionsAndBudgets
    {
        /// <summary>
        /// A run with a budget in dollars counts each step's cost at the configuration's prices - its steps on the fallback
        /// model among them, every turn reported - and its report says the whole of it, of the budget; the same run with no
        /// budget counts what it can and says the rest is not known, naming the model and the keys to fill; and where the
        /// budget needs a price the configuration does not hold, the run is refused before it starts, naming them too.
        /// </summary>
        [Fact]
        public async Task TheUsdBudget_CountsEachStepsCostAtTheConfigurationsPrices_AndSaysWhatItCannotCount()
        {
            using var budgeted = new TempDirectory();
            var kit = await PrepareAsync(budgeted, keys: "ZAI_API_KEY=sk-test-two\n");

            kit.Agents.DefaultUsage = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 500_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
            kit.Agents.ServingModel = ZaiModelOfItsTier;

            await EditWorkflowAsync(
                kit,
                lines =>
                {
                    var at = Array.IndexOf(lines, "answers:");
                    return [.. lines[..at], "budget:", "  usd: 500", .. lines[at..]];
                });

            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            var spent = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Spent!;

            Assert.True(spent.Usd > 0, $"{spent.Usd}");
            Assert.Null(spent.Uncounted);

            var report = File.ReadAllLines(kit.RunOf().ReportFile).Single(line => line.StartsWith("- budget:", StringComparison.Ordinal));

            Assert.Contains(" USD", report, StringComparison.Ordinal);
            Assert.DoesNotContain("not known", report, StringComparison.Ordinal);

            // With the fallback's prices taken out, the run under the budget is refused before it starts, naming the model
            // and the keys to fill.
            using var priceless = new TempDirectory();
            var other = await PrepareAsync(priceless, keys: "ZAI_API_KEY=sk-test-two\n", adjust: WithoutGlmPrices);

            await EditWorkflowAsync(
                other,
                lines =>
                {
                    var at = Array.IndexOf(lines, "answers:");
                    return [.. lines[..at], "budget:", "  usd: 500", .. lines[at..]];
                });

            var refused = await StartAsync(other, "request=Ship the orders report.", "preapproved=yes");

            var said = $"{refused.Message} | {string.Join(" | ", refused.Details ?? [])}";

            // The model the intake's steps fall back to: the first the run works, so the first whose cost is not counted.
            var intakes = ZaiModelOf("high");

            Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
            Assert.Contains("runs under a budget in dollars through client 'glm'", said, StringComparison.Ordinal);
            Assert.Contains($"no price for '{intakes}' (providers 'zai', model '{intakes}'", said, StringComparison.Ordinal);
            Assert.Contains("and a budget is charged with the cost counted from them", said, StringComparison.Ordinal);

            // With no budget at all, the same unpriced models are worked and their cost is said as not known, the run going on.
            using var unbudgeted = new TempDirectory();
            var third = await PrepareAsync(unbudgeted, keys: "ZAI_API_KEY=sk-test-two\n", adjust: WithoutGlmPrices);

            third.Agents.DefaultUsage = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 500_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
            third.Agents.ServingModel = ZaiModelOfItsTier;

            var gone = await StartAsync(third, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == gone.ExitCode, $"{gone.Message} | {string.Join(" | ", gone.Details ?? [])} | {Shown(third)}");

            var unknown = third.Harness.OrchestrationStore.ReadSpeltFlow(third.RunOf())!.Spent!;

            Assert.Equal(0, unknown.Usd);
            Assert.Contains($"no price for '{intakes}' (providers 'zai', model '{intakes}': priceInputMiss, priceOutput)", unknown.Uncounted, StringComparison.Ordinal);
        }

        /// <summary>
        /// An agent at its turn limit: the configuration answers retry twice and fail the third - each answer recorded with
        /// where it was configured - and the failed step is put to the person as a failure question that says what happened
        /// (the step reached its turns); answered retry, the step runs again and passes. A reasoning step is never
        /// recovered: no diagnostician is asked for it.
        /// </summary>
        [Fact]
        public async Task AnAgentAtItsTurnLimit_IsAnsweredByItsConfiguration_RetryTwiceThenFail_AndThePersonRetriesIt()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                script: agents =>
                {
                    agents.Queue(
                        "implementer",
                        Completed(Implement()),
                        new AgentRunResult(AgentRunStatus.MaxTurns),
                        new AgentRunResult(AgentRunStatus.MaxTurns),
                        new AgentRunResult(AgentRunStatus.MaxTurns),
                        Completed(Implement()));
                    agents.Queue("reviewer-correctness", Completed(Review(Finding())), Completed(Review()));
                });

            await EditWorkflowAsync(
                kit,
                lines =>
                {
                    var list = lines.ToList();
                    var at = list.FindIndex(line => line.Trim().Equals("turnLimit:", StringComparison.Ordinal));
                    var times = list.FindIndex(at + 1, line => line.Trim().Equals("times: 2", StringComparison.Ordinal));

                    return times >= 0 ? [.. list[..(times + 1)], "    then: fail", .. list[(times + 1)..]] : [.. list];
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);

            // The failed step is put to the person, its question saying what happened.
            var failure = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open.Single(question => question.Kind == "failure");

            Assert.Contains("reached its turns", failure.ProblemShown!.Happened, StringComparison.Ordinal);

            var retried = await AnswerOneAsync(kit, failure.Id, "retry");

            Assert.True(HarnessExit.Success == retried.ExitCode, $"{retried.Message} | {string.Join(" | ", retried.Details ?? [])} | {Shown(kit)}");
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

            // The implementer ran the item, hit its limit three times, and passed on the person's retry.
            Assert.Equal(5, kit.Agents.Of("implementer").Count);

            var questions = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!;

            Assert.Empty(questions.Open);
            var limits = questions.Questions.Where(question => question.Kind == "turnLimit").ToList();

            Assert.Equal(["retry", "retry", "fail"], [.. limits.SelectMany(question => question.Answers).Select(answer => answer.Answer)]);
            Assert.All(
                limits.SelectMany(question => question.Answers),
                answer => Assert.Equal(("configuration", "the orchestrator's answers"), (answer.By!.Who, answer.By!.Where)));

            var answered = questions.Questions.Single(question => question.Id == failure.Id);

            Assert.Equal(("answered", "retry", "person"), (answered.State, answered.Answers.Single().Answer, answered.Answers.Single().By!.Who));

            // A reasoning step is never recovered: no diagnostician was asked for it.
            Assert.Empty(kit.Agents.Of("diagnostician"));

            // The report lists each answer with where it was configured.
            var report = File.ReadAllText(kit.RunOf().ReportFile);

            Assert.Contains("answered 'retry' by the configuration, the orchestrator's answers", report, StringComparison.Ordinal);
        }

        /// <summary>
        /// The safe pause over the shipped flow: one in the middle of an implementation asks its agent for its handoff and
        /// the step's next attempt is given it, its file spent; one in the middle of a review, whose agent gave no account,
        /// leaves the handoff the engine writes in the step's own directory and gives it the same way; one in the middle of
        /// a build pauses the run while the build runs, says the engine stays to record it, refuses a resume while it lives
        /// and ends once the build is recorded; <c>--all</c> stops the machine steps the pause leaves running, and a second
        /// interrupt during the handoffs stops the run and keeps no handoff, while one after the pause is what <c>--all</c> is.
        /// </summary>
        [Fact]
        public async Task ASafePauseInTheMiddleOfAnImplementation_GivesTheAgentsHandoffToItsNextAttempt_OneOfAReview_LeavesTheEnginesOwnInTheStepsDirectory_AndOneOfABuild_PausesTheRunWhileItRuns_RefusingAResumeUntilTheEngineHasRecordedIt_WithAllAndASecondInterruptStoppingWhatRuns()
        {
            // The implementation and the review: one run, paused at its working step twice - the agent's account asked of
            // the implementer (the record its runner writes when the client answers the handoff turn), and none of the
            // reviewer, so the engine writes that one itself - each given to the step's next attempt at the resume.
            {
                using var temp = new TempDirectory();
                Held firstImplement = null!, reviewer = null!;

                var kit = await PrepareAsync(
                    temp,
                    agents =>
                    {
                        agents.Queue("planner", Completed(Plan(One())));
                        firstImplement = agents.Hold("implementer", step => step.Attempt == 1 && step.StepSpelt().StartsWith("rounds#1", StringComparison.Ordinal));
                        reviewer = agents.Hold("reviewer-correctness", step => step.Attempt == 1);
                    });

                var parked = await StartAsync(kit, "request=Ship the orders report.");

                Assert.Equal(FlowExit.Paused, parked.ExitCode);

                var drive = AnswerAsync(kit, "approve");

                await WhenAsync(() => kit.Agents.Of("implementer").Count == 1, () => Shown(kit));

                var implement = kit.Agents.Of("implementer")[0];

                // The agent's own account of where its work stands, as its runner records it when the client answers the
                // handoff turn: what the pause's turn reads back of the step's record.
                var handedOff = new AgentRunResult(AgentRunStatus.HandedOff, Handoff: new AgentHandoff("Done: the report's shape stands; the seeding is half applied."));

                File.WriteAllText(
                    Path.Combine(implement.RecordDirectory!, AgentRunner.ResultFileName),
                    System.Text.Json.JsonSerializer.Serialize(handedOff, DssHarness.Core.FileSystem.JsonStateFile.Options));

                var pausing = PauseAsync(kit);

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Pause is { CompletedAt: null },
                    () => $"the pause never began | {Shown(kit)}");

                // The run says its pause before the agent is asked: one that answers in between is left to its answer, with no handoff.
                _ = await implement.Handoff!.WhenAsked.WaitAsync(Bound, Token);
                firstImplement.Open(handedOff);

                var paused = await pausing;

                Assert.Equal(HarnessExit.Success, paused.ExitCode);
                Assert.Equal("run 'r1' is paused; 1 handoff(s) written", paused.Message);

                // The pause answers once its last handoff is written; the session then writes its end, so the run's
                // standing settles to paused as the driving session ends.
                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Paused) },
                    () => Shown(kit));

                var pausedText = string.Join("\n", paused.Details!);

                Assert.Contains($"handoff of {implement.StepSpelt()}, written by the agent: ", pausedText, StringComparison.Ordinal);
                Assert.Contains(OrchestratorLayout.HandoffFileName, pausedText, StringComparison.Ordinal);

                var atTheImplement = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;
                var stoppedImplement = atTheImplement.Steps.Single(step => step.Instance == implement.StepSpelt());

                Assert.Equal((nameof(FlowRunStatus.Paused), "command"), (atTheImplement.Status, atTheImplement.Pause?.Cause));
                Assert.Equal([implement.StepSpelt()], atTheImplement.Pause?.Handoffs);
                Assert.Equal((nameof(FlowInstanceState.Stopped), "agent", 1), (stoppedImplement.State, stoppedImplement.Handoff?.By, stoppedImplement.Attempt));

                var implementHandoff = kit.RunOf().InstanceHandoffFile(implement.StepSpelt(), implement.Agent);

                Assert.Equal("Done: the report's shape stands; the seeding is half applied.\n", File.ReadAllText(implementHandoff));

                // The session that drove the round is over, ended by the pause.
                var ended = await drive;

                Assert.Equal(HarnessExit.Cancelled, ended.ExitCode);

                // The resume gives the handoff to the step's next attempt, in its continuation record, and the file is
                // spent: the handoff is always in the file or in the prompt, never neither.
                var resumed = ResumeAsync(kit);

                await WhenAsync(() => kit.Agents.Of("implementer").Count == 2, () => Shown(kit));

                var again = kit.Agents.Of("implementer")[1];

                Assert.Equal(2, again.Attempt);
                Assert.StartsWith(
                    "<handoff>\nDone: the report's shape stands; the seeding is half applied.\n</handoff>",
                    again.Prompt,
                    StringComparison.Ordinal);

                await WhenAsync(() => !File.Exists(implementHandoff), () => "the handoff was never spent");

                // The item's reviews: the correctness reviewer is held mid-read, and a pause there - its agent gives no
                // account - leaves the handoff the engine writes in the step's own directory.
                await WhenAsync(() => kit.Agents.Of("reviewer-correctness").Count == 1, () => Shown(kit));

                var reading = kit.Agents.Of("reviewer-correctness")[0];

                var pausingAgain = PauseAsync(kit);

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Pause is { CompletedAt: null, Handoffs: [] },
                    () => $"the second pause never began | {Shown(kit)}");

                _ = await reading.Handoff!.WhenAsked.WaitAsync(Bound, Token);
                reviewer.Open(new AgentRunResult(AgentRunStatus.HandedOff, Handoff: new AgentHandoff(WhyNone: "it gave no account")));

                var pausedAgain = await pausingAgain;

                Assert.Equal(HarnessExit.Success, pausedAgain.ExitCode);
                Assert.Contains(
                    $"handoff of {reading.StepSpelt()}, written by the engine: ",
                    string.Join("\n", pausedAgain.Details!),
                    StringComparison.Ordinal);

                var reviewHandoff = kit.RunOf().InstanceHandoffFile(reading.StepSpelt(), reading.Agent);

                Assert.Equal("Written by the engine: the agent's answer to its handoff turn held no account.\n", File.ReadAllText(reviewHandoff));
                Assert.Equal("engine", kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == reading.StepSpelt()).Handoff?.By);

                var endedAgain = await resumed;

                Assert.Equal(HarnessExit.Cancelled, endedAgain.ExitCode);

                // The engine's handoff is given the same way, and the run goes on to its end.
                var finished = await ResumeAsync(kit);

                Assert.True(HarnessExit.Success == finished.ExitCode, $"{finished.ExitCode}: {finished.Message} | {Shown(kit)}");

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Done) },
                    () => Shown(kit));

                var readAgain = kit.Agents.Of("reviewer-correctness")[1];

                // A reader's tree is brought to its commit for each attempt, and what the one before wrote there is gone: it is told so.
                Assert.Matches(
                    "^<handoff>\nWritten by the engine: the agent's answer to its handoff turn held no account\\.\n\n"
                        + "Your tree was brought to [0-9a-f]{40} since: what is said here of the files is as they stood before\\.\n</handoff>",
                    readAgain.Prompt);
            }

            // The build: the run pauses while it runs, the engine stays to record it, a resume typed before that is
            // refused, and the engine's process ends once the build is recorded.
            {
                using var temp = new TempDirectory();
                var kit = await PrepareAsync(temp, ground: new Ground(Legs: true));
                var build = kit.Steps.Hold("build");

                var starting = StartAsync(kit, "request=Ship the orders report.");

                await WhenAsync(() => kit.Steps.Of("build").Count == 1, () => Shown(kit));

                var paused = await PauseAsync(kit);

                Assert.Equal(HarnessExit.Success, paused.ExitCode);
                Assert.Equal("run 'r1' is paused", paused.Message);
                Assert.Contains(
                    "1 machine step(s) still in progress: build; the engine's process ends when it has",
                    string.Join("\n", paused.Details!),
                    StringComparison.Ordinal);

                // The run is paused under a completed pause while the build still runs - the engine stays to record it -
                // and a resume typed before it lives is refused.
                var whileItBuilds = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.False(whileItBuilds.Pause?.All);
                Assert.Equal(["build"], whileItBuilds.MachineStepsRunning());
                Assert.False(starting.IsCompleted, "the engine left before the build was recorded");

                var refused = await ResumeAsync(kit);

                Assert.Equal(HarnessExit.Refused, refused.ExitCode);
                Assert.Contains("is owned by a live engine", refused.Message, StringComparison.Ordinal);

                build.Open();

                var engineLeft = await starting;

                Assert.Equal(HarnessExit.Cancelled, engineLeft.ExitCode);

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.Single(step => step.Instance == "build") is { State: nameof(FlowInstanceState.Done) },
                    () => Shown(kit));

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf()) is { Status: nameof(FlowRunStatus.Paused) },
                    () => Shown(kit));

                var on = await ResumeAsync(kit);

                Assert.Equal(FlowExit.Paused, on.ExitCode);
                await WhenOpenAsync(kit, question => question.Kind == "pause", () => Shown(kit));
            }

            // The same with --all: the pause itself stops the machine steps - a leg it stops may still be draining as its
            // runner ends, said so at the pause, and the legs end stopped, to run again at the resume.
            {
                using var temp = new TempDirectory();
                var kit = await PrepareAsync(temp, ground: new Ground(Legs: true));
                var build = kit.Steps.Hold("build");

                var starting = StartAsync(kit, "request=Ship the orders report.");

                await WhenAsync(() => kit.Steps.Of("build").Count == 1, () => Shown(kit));

                var paused = await PauseAsync(kit, all: true);

                Assert.Equal(HarnessExit.Success, paused.ExitCode);

                var engineLeft = await starting;

                Assert.Equal(HarnessExit.Cancelled, engineLeft.ExitCode);

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.Single(step => step.Instance == "build") is { State: nameof(FlowInstanceState.Stopped) },
                    () => Shown(kit));

                Assert.True(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Pause?.All is true, "the pause's record does not say the machine steps were stopped");

                build.Open();

                var on = await ResumeAsync(kit);

                Assert.Equal(FlowExit.Paused, on.ExitCode);

                await WhenAsync(() => kit.Steps.Of("build").Count == 2, () => Shown(kit));
            }

            // A second interrupt during the handoffs: the turn is cancelled, no handoff is kept, and the run is stopped.
            {
                using var temp = new TempDirectory();
                Held implement = null!;

                var kit = await PrepareAsync(
                    temp,
                    agents =>
                    {
                        agents.Queue("planner", Completed(Plan(One())));
                        implement = agents.Hold("implementer", step => step.StepSpelt().StartsWith("rounds#1", StringComparison.Ordinal));
                    });

                var parked = await StartAsync(kit, "request=Ship the orders report.");

                Assert.Equal(FlowExit.Paused, parked.ExitCode);

                var drive = AnswerAsync(kit, "approve");

                await WhenAsync(() => kit.Agents.Of("implementer").Count == 1, () => Shown(kit));

                var working = kit.Agents.Of("implementer")[0];
                var pausing = PauseAsync(kit);

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Pause is { CompletedAt: null },
                    () => $"the pause never began | {Shown(kit)}");

                var stopping = StopAsync(kit);

                var stopped = await drive;

                Assert.Equal(HarnessExit.Cancelled, stopped.ExitCode);

                var end = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.Equal(nameof(FlowRunStatus.Stopped), end.Status);
                Assert.Equal(nameof(FlowInstanceState.Stopped), end.Steps.Single(step => step.Instance == working.StepSpelt()).State);
                Assert.False(File.Exists(kit.RunOf().InstanceHandoffFile(working.StepSpelt(), working.Agent)), "a stop kept a handoff");

                var neverPaused = await pausing;

                Assert.Equal(HarnessExit.Refused, neverPaused.ExitCode);
                Assert.Contains("so nothing was paused", neverPaused.Message, StringComparison.Ordinal);

                var ended = await stopping;

                Assert.Equal(HarnessExit.Success, ended.ExitCode);
                Assert.Contains("is stopped", ended.Message, StringComparison.Ordinal);
            }

            // A second interrupt after the handoffs - the pause complete, a build left running: it is what --all is, the
            // machine steps stopped and the run left paused, to go on with at a resume.
            {
                using var temp = new TempDirectory();
                var kit = await PrepareAsync(temp, ground: new Ground(Legs: true));
                var build = kit.Steps.Hold("build");

                var starting = StartAsync(kit, "request=Ship the orders report.");

                await WhenAsync(() => kit.Steps.Of("build").Count == 1, () => Shown(kit));

                _ = await PauseAsync(kit);

                var stopping = StopAsync(kit);

                var engineLeft = await starting;

                Assert.Equal(HarnessExit.Cancelled, engineLeft.ExitCode);

                await WhenAsync(
                    () => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Steps.Single(step => step.Instance == "build") is { State: nameof(FlowInstanceState.Stopped) },
                    () => Shown(kit));

                var end = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.Equal((nameof(FlowRunStatus.Paused), true), (end.Status, end.Pause?.All));

                var stopped = await stopping;

                Assert.Equal(HarnessExit.Success, stopped.ExitCode);
                Assert.Contains("is paused", stopped.Message, StringComparison.Ordinal);

                build.Open();

                var on = await ResumeAsync(kit);

                Assert.Equal(FlowExit.Paused, on.ExitCode);

                await WhenAsync(() => kit.Steps.Of("build").Count == 2, () => Shown(kit));
            }
        }

        /// <summary>
        /// A hard stop is gone on from: what it stopped runs again, its next attempt given the handoff the engine wrote of
        /// the attempt the stop cut off. A budget that reaches its reserve while a build runs - the run's second item
        /// reviewed as the first's verify builds - spends none of it there and stops nothing: the build runs to its end and
        /// is recorded, the run pauses and asks, and a grant of more carries it to its end.
        /// </summary>
        [Fact]
        public async Task AHardStopIsGoneOnFromWithTheHandoffTheEngineWrote_ABudgetReachingItsReserveWhileABuildRuns_SpendsNoneOfIt_StopsNothingAndAsks()
        {
            // A hard stop, resumed: the implementer the stop cut off runs again, its attempt told what the engine's account
            // of the cut-off attempt held.
            using (var first = new TempDirectory())
            {
                var kit = await PrepareAsync(first);
                var implementer = kit.Agents.Hold("implementer");
                var started = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                await WhenAsync(() => kit.Agents.Of("implementer").Count == 1, () => Shown(kit));

                var stopping = StopAsync(kit);
                var stoppedAt = await stopping;

                Assert.True(HarnessExit.Success == stoppedAt.ExitCode, $"{stoppedAt.Message} | {Shown(kit)}");
                Assert.Contains("is stopped", stoppedAt.Message, StringComparison.Ordinal);
                Assert.Equal(HarnessExit.Cancelled, (await started).ExitCode);

                var stopped = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.Equal(nameof(FlowRunStatus.Stopped), stopped.Status);
                Assert.Equal(nameof(FlowInstanceState.Stopped), stopped.Steps.Single(step => step.Instance == "rounds#1.items[0].implement").State);

                implementer.Open();

                var resumed = await ResumeAsync(kit);

                Assert.True(HarnessExit.Success == resumed.ExitCode, $"{resumed.Message} | {string.Join(" | ", resumed.Details ?? [])} | {Shown(kit)}");
                Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);

                var attempts = kit.Agents.Of("implementer");

                Assert.Equal(2, attempts.Count);
                Assert.StartsWith("<handoff>\n", attempts[1].Prompt, StringComparison.Ordinal);
            }

            // A budget reaching its reserve while a build runs: the first item's verify is held mid-build as the second
            // item's review spends the run past its reserve - the pause the spend asks for leaves the build running, it
            // spends none of the budget and runs to its end and is recorded, and the run waits on its question alone.
            using (var second = new TempDirectory())
            {
                var kit = await PrepareAsync(
                    second,
                    keys: "ZAI_API_KEY=sk-test-two\n",
                    ground: new Ground(Legs: true),
                    script: agents =>
                    {
                        agents.Queue("planner", Completed(Plan(One("one", "src/one/**"), One("two", "src/two/**"))));
                        agents.ServingModel = ZaiModelOfItsTier;

                        // The second item's review scope spends 39.60 USD at its model's price: past the reserve, within the budget.
                        agents.Usage = request => request.Attempt == 1 && request.AgentDefinition == "review-scope" && request.StepSpelt().StartsWith("rounds#1.items[1]")
                            ? Costing(39.6, ZaiModelOfItsTier(request))
                            : new AgentUsage(1_000, 0, 0, 0, 0, 0);
                    },
                    machine: steps => steps.Queue("test", MachineSteps.Green(), MachineSteps.Green()));

                await EditWorkflowAsync(
                    kit,
                    lines =>
                    {
                        var at = Array.IndexOf(lines, "answers:");
                        return [.. lines[..at], "budget:", "  usd: 40", .. lines[at..]];
                    });

                var secondItem = kit.Agents.Hold("implementer", request => request.StepSpelt().StartsWith("rounds#1.items[1]"));
                var firstsVerify = kit.Steps.Hold("test", run => run.Spelling.StartsWith("rounds#1.items[0]"));
                var started = StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                await WhenAsync(() => kit.Steps.Of("test").Count == 2, () => Shown(kit));

                secondItem.Open();

                await WhenAsync(() => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())?.Pause is { CompletedAt: not null }, () => Shown(kit));

                var atPause = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.Equal(nameof(FlowRunStatus.Paused), atPause.Status);
                Assert.Equal("budget", atPause.Pause!.Cause);
                Assert.False(atPause.Pause.All);

                // The build the pause left running: neither stopped nor spending, and the run not stopped either.
                var verify = atPause.Steps.Single(step => step.Instance == "rounds#1.items[0].verify");

                Assert.Equal(nameof(FlowInstanceState.Running), verify.State);

                firstsVerify.Open();

                Assert.Equal(FlowExit.Paused, (await started).ExitCode);

                var parked = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.Equal(nameof(FlowRunStatus.Paused), parked.Status);
                Assert.Equal(nameof(FlowInstanceState.Done), parked.Steps.Single(step => step.Instance == "rounds#1.items[0].verify").State);

                // Nothing was spent once the pause was complete: the build it left running spends none, and no advisor is
                // asked about the budget's own question.
                Assert.Null(parked.Spent!.Advice);
                Assert.Equal(atPause.Spent!.Usd, parked.Spent.Usd, 6);

                var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

                Assert.Equal(FlowRecommendation.SpendsNone, asked.Recommendation);
                Assert.False(Directory.Exists(Path.Combine(kit.RunOf().InstanceDirectory(FlowQuestions.RunsOwn, agent: null), "advice")), Shown(kit));
                Assert.Equal("runBudget", asked.Kind);
                Assert.Equal(["yes", "no", "idea"], asked.Options.Select(option => option.Answer).ToArray());
                Assert.Contains("of 40.00 USD", asked.ProblemShown!.Happened, StringComparison.Ordinal);
                Assert.Contains("its reserve of 10% was reached", asked.ProblemShown!.Happened, StringComparison.Ordinal);

                var granted = await AnswerAsync(kit, "yes");

                Assert.True(HarnessExit.Success == granted.ExitCode, $"{granted.Message} | {string.Join(" | ", granted.Details ?? [])} | {Shown(kit)}");

                var gone = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!;

                Assert.Equal(nameof(FlowRunStatus.Done), gone.Status);
                Assert.Contains(
                    "yes",
                    kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions
                        .Single(question => question.Kind == "runBudget").Answers.Select(answer => answer.Answer));
                Assert.True(gone.Spent!.Usd < 40, $"{gone.Spent.Usd}");
                Assert.True(File.Exists(kit.RunOf().ReportFile), Shown(kit));
            }
        }

        /// <summary>
        /// A conversation that fills its context: the step's own question asks what to do, <c>compact</c> among its
        /// answers, and the run waits on it alone; answered compact, the step's next attempt is given the handoff the
        /// engine wrote of the attempt that filled it, and its conversation is a new one that goes on from the last
        /// iterations of the old word for word. Where the workflow's own configuration answers compact, nobody is asked:
        /// the question is raised and answered by the configuration in the same breath, the run never waiting on a person.
        /// </summary>
        [Fact]
        public async Task AConversationThatFillsItsContext_AsksWithCompactAmongItsAnswers_AndAnsweredCompact_GoesOnFromItsLastIterationsWordForWord_WhileTheConfigurationsOwnAnswerAsksNobody()
        {
            Action<Scripted> filled = agents => agents.Queue(
                "implementer",
                new AgentRunResult(AgentRunStatus.ContextExhausted, Error: "the context is full") { Turns = 1 },
                Completed(Implement()));

            // The attempt's stored conversation, as a client keeps it: a session the stream names, and one iteration of
            // work it did - what a compacted conversation goes on from, word for word.
            void StoredConversation(Kit kit)
            {
                kit.Agents.Events = (step, _) =>
                {
                    if (step.AgentDefinition != "implementer" || step.Attempt != 1)
                    {
                        return Task.CompletedTask;
                    }

                    kit.Harness.FileSystem.CreateDirectory(step.RecordDirectory!);
                    var stream = StoredStream.Open(kit.Harness.FileSystem, step.RecordDirectory!, new Masking());
                    stream.EmitAsync(new RunStarted(1));
                    stream.EmitAsync(new SessionStarted("scripted", ZaiModelOfItsTier(step), "hash", [], [], HandedConversation: false, Provider: "zai", SessionId: "session-one"));
                    stream.EmitAsync(new TurnStarted(1));
                    stream.EmitAsync(new AssistantMessage("Built the report's frame.", []));

                    // It read a file none before it had, so the shipped answer, compact while: progress, goes on.
                    stream.EmitAsync(new ToolCallStarted("view-1", AgentTools.ViewFile, AgentToolRunner.Harness));
                    stream.EmitAsync(new ToolCallFinished("view-1", true, TimeSpan.Zero, """{"path":"src/orders.cs"}""", "1: orders"));
                    stream.EmitAsync(new RunFinished(AgentRunStatus.ContextExhausted));
                    stream.Dispose();
                    return Task.CompletedTask;
                };
            }

            // The question: the workflow's own answer taken out, the person is asked - compact among the answers - and the
            // run waits on that alone.
            using (var asks = new TempDirectory())
            {
                var kit = await PrepareAsync(asks, script: filled);
                StoredConversation(kit);

                await EditWorkflowAsync(
                    kit,
                    lines => [.. lines.Where((line, at) => at < Array.IndexOf(lines, "  contextLimit:") || at > Array.IndexOf(lines, "  contextLimit:") + 2)]);

                var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(FlowExit.Paused, paused.ExitCode);

                var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

                Assert.Equal("contextLimit", asked.Kind);
                Assert.Equal(["retry", "compact", "fail", "abort", "idea"], asked.Options.Select(option => option.Answer).ToArray());
                Assert.Equal("rounds#1.items[0].implement", asked.RaisedBy?.Step?.ToString());
                Assert.Contains("reached its context", asked.ProblemShown!.Happened, StringComparison.Ordinal);

                var done = await AnswerAsync(kit, "compact");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

                var attempts = kit.Agents.Of("implementer");

                Assert.Equal(2, attempts.Count);
                Assert.StartsWith("<handoff>\n", attempts[1].Prompt, StringComparison.Ordinal);
                Assert.Contains("reached its context", attempts[1].Prompt, StringComparison.Ordinal);
            }

            // The configuration's own answer: the same full context, asked of nobody - the question raised and answered by
            // the workflow's own answers in the same breath, the run reaching its end without waiting on a person.
            using (var configured = new TempDirectory())
            {
                var kit = await PrepareAsync(configured, script: filled);
                StoredConversation(kit);

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

                var answered = kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions
                    .Single(question => question.Kind == "contextLimit");

                Assert.Equal("answered", answered.State);
                Assert.Contains("compact", answered.Answers.Select(answer => answer.Answer));

                var attempts = kit.Agents.Of("implementer");

                Assert.Equal(2, attempts.Count);
                Assert.Contains("Built the report's frame.", attempts[1].Compaction!.Record, StringComparison.Ordinal);
                Assert.Contains("iterations are word for word", attempts[1].Compaction!.Record, StringComparison.Ordinal);
                Assert.Equal("session-one", attempts[1].Compaction!.Left);
            }
        }

        /// <summary>
        /// The engine's own fallback walk over the shipped flow's steps: a request the step's model declines moves the step
        /// to its fallback, its record naming both models; every model declining fails the step naming each; an account at
        /// its limit moves past the provider's one key to another company's model, in a new conversation given the record,
        /// and is remembered, so the next step on that account starts on its fallback and says so; a message written by a
        /// model nobody asked for fails the step naming both; a step that names a model outright is served by it, its
        /// provider, key and client found from it; and a first model none of whose keys is in the slot refuses the run
        /// before it starts, naming the provider and the variable, while validate-workflow reports the same key and passes.
        /// </summary>
        [Fact]
        public async Task ARequestTheStepsModelDeclines_MovesTheStepToItsFallbackItsRecordNamingBothModels_EveryModelDecliningFailsTheStepNamingEach_AnAccountAtItsLimitMovesToAnotherCompanysModelInANewConversationGivenTheRecord_AMessageByAModelNobodyAskedForFailsTheStepNamingBoth_AStepNamingAModelOutrightIsServedByIt_AndAFirstModelWithNoKeyRefusesTheRunWhileValidateWorkflowPasses()
        {
            // The engine's own walk over clients a test scripts: every step's agent answered by its standard output, and
            // the implementer's launches by what the session under test scripts.
            async Task<(Kit Kit, WalkingClient Claude, WalkingClient Glm)> WalkingAsync(TempDirectory temp, Func<AgentRun, AgentRunResult> implement, string? keys = null, Func<string[], string[]>? edit = null)
            {
                WalkingClient? claude = null;
                WalkingClient? glm = null;

                var kit = await PrepareAsync(
                    temp,
                    keys: keys,
                    walking: harness =>
                    {
                        AgentRunResult Answer(AgentRun run)
                            => run.Output?.Name switch
                            {
                                "triage" => Completed(Triage()),
                                "plan" => Completed(Plan(One())),
                                "plan-audit" => Completed(Audit()),
                                "implement" => implement(run),
                                "review-scope" => Completed(Scope()),
                                "review" => Completed(Review()),
                                "diagnosis" => Completed(Diagnosis(course: "retry")),
                                "self-audit" => Completed(SelfAudit(clean: true)),
                                "summary" => Completed(Scribe()),
                                _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"),
                            };

                        claude = new WalkingClient("claude-code", Answer);
                        glm = new WalkingClient("glm", Answer);

                        return new AgentRunner([claude, glm], harness.FileSystem, harness.Platform, TimeProvider.System);
                    });

                if (edit is not null)
                {
                    await EditShippedAsync(kit, edit);
                }

                return (kit, claude!, glm!);
            }

            static bool Serving(AgentRun run, string model)
                => string.Equals(run.Model, model, StringComparison.Ordinal) && run.Output?.Name == "implement";

            // The implement step's fallback: the Z.AI model of its tier.
            var fallback = ZaiModelOf(ImplementersTier);

            // The implement step alone names its model outright - its tier's Z.AI model - in place of its own tier, the
            // first after its name, in the item pipeline that declares it; the flow's own file declares no implement step
            // and is left as it is.
            static string[] ImplementNamingGlm(string[] lines)
            {
                var step = Array.FindIndex(lines, line => line.Trim() == "- name: implement");

                if (step < 0)
                {
                    return lines;
                }

                var at = Array.FindIndex(lines, step, line => line.Trim() == $"tier: {ImplementersTier}");

                return [.. lines[..at], $"{lines[at][..^lines[at].TrimStart().Length]}model: {ZaiModelOf(ImplementersTier)}", .. lines[(at + 1)..]];
            }

            // A request the step's model declines: the step goes on with its fallback, and its record names both models.
            using (var declined = new TempDirectory())
            {
                var (kit, claude, glm) = await WalkingAsync(
                    declined,
                    run => run.Model == "claude-sonnet-5-6"
                        ? AgentEndings.Declined("output tokens", "the request asks for more than the model serves", new Masking())
                        : Completed(Implement()));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                var plan = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "planning#1.plan");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | plan output: {plan.Output?.ToJsonString() ?? "none"} | launched: {string.Join("; ", claude.Launches.Select(run => $"{run.Model}:{run.Output?.Name}"))} + {string.Join("; ", glm.Launches.Select(run => $"{run.Model}:{run.Output?.Name}"))} | {Shown(kit)}");

                Assert.Contains(claude.Launches, run => Serving(run, "claude-sonnet-5-6"));
                var moved = Assert.Single(glm.Launches, run => Serving(run, fallback));

                var record = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].implement");

                // The step's own record names both models and the turn each took the serving over from: the decline's
                // model served the first turn, the fallback the rest.
                var served = DssHarness.Core.FileSystem.JsonStateFile.Read<AgentRunResult>(
                    kit.Harness.FileSystem,
                    Path.Combine(moved.StepDirectory, AgentRunner.ResultFileName))!.Served;

                Assert.Equal([("claude-sonnet-5-6", 1), (fallback, 2)], [.. served.Select(entry => (entry.Model, entry.FromTurn))]);
                Assert.Equal("Done", record.State);
            }

            // Every model declining: the step fails, naming each, and the run asks the person.
            using (var refusing = new TempDirectory())
            {
                var (kit, claude, glm) = await WalkingAsync(
                    refusing,
                    run => AgentEndings.Declined("output tokens", "the request asks for more than the model serves", new Masking()),
                    edit: lines => [.. lines.Select(line => line.Trim() == "backoffSeconds: 30" ? line.Replace("backoffSeconds: 30", "backoffSeconds: 1") : line)]);

                var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {string.Join(" | ", paused.Details ?? [])} | {Shown(kit)}");

                var failed = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].implement");

                Assert.True(nameof(FlowInstanceState.Paused) == failed.State, $"the implement record: {failed.State} {failed.Error} | {Shown(kit)}");
                Assert.Contains("declined", failed.Error, StringComparison.Ordinal);

                // Both models served it, each named with the turn it began at, before the step gave them both up.
                var implementAsked = claude.Launches.Concat(glm.Launches).Where(run => run.Output?.Name == "implement").ToList();
                var recordFile = Path.Combine(implementAsked[^1].StepDirectory, AgentRunner.ResultFileName);
                var ended = DssHarness.Core.FileSystem.JsonStateFile.Read<AgentRunResult>(kit.Harness.FileSystem, recordFile);

                Assert.True(ended is { Served.Count: > 0 },
                    $"{recordFile} exists={File.Exists(recordFile)}; implement launches: {string.Join(", ", implementAsked.Select(run => $"{run.Model}@{run.StepDirectory}"))}; files there: {string.Join(", ", Directory.Exists(implementAsked[^1].StepDirectory) ? Directory.GetFiles(implementAsked[^1].StepDirectory) : [])}");

                var both = ended.Served;

                Assert.Equal([("claude-sonnet-5-6", 1), (fallback, 2)], [.. both.Select(entry => (entry.Model, entry.FromTurn))]);

                var asked = Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

                Assert.Equal("failure", asked.Kind);
            }

            // An account at its limit: past the provider's one key to another company's model, in a new conversation given
            // the record - and remembered, so the next step on that account starts on its fallback.
            using (var limited = new TempDirectory())
            {
                var (kit, claude, glm) = await WalkingAsync(
                    limited,
                    run => run.Model == "claude-sonnet-5-6"
                        ? AgentEndings.AtLimit("the provider", new AgentAccountLimit(BalanceSpent: true, Key: "ANTHROPIC_API_KEY"), "the balance is spent", new Masking())
                        : Completed(Implement()));

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

                var carried = Assert.Single(glm.Launches, run => Serving(run, fallback));

                // Another company's, in a new conversation: the limited provider's session is never handed across.
                Assert.Null(carried.Conversation);
            }

            // A message written by a model nobody asked for: the step fails, naming both.
            using (var ghost = new TempDirectory())
            {
                var (kit, claude, glm) = await WalkingAsync(
                    ghost,
                    run => AgentEndings.WrongModel(run.Model!, "claude-fable-5-2", "its turn 1", new Masking()),
                    edit: lines => [.. lines.Select(line => line.Trim() == "backoffSeconds: 30" ? line.Replace("backoffSeconds: 30", "backoffSeconds: 1") : line)]);

                var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(FlowExit.Paused, paused.ExitCode);

                var failed = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].implement");

                Assert.True(nameof(FlowInstanceState.Paused) == failed.State, $"the implement record: {failed.State} {failed.Error} | {Shown(kit)}");
                Assert.Contains(fallback, failed.Error, StringComparison.Ordinal);
                Assert.Contains("claude-fable-5-2", failed.Error, StringComparison.Ordinal);
            }

            // A step that names a model outright: its provider, key and client are found from it, and it serves the step.
            using (var named = new TempDirectory())
            {
                var (kit, claude, glm) = await WalkingAsync(
                    named,
                    run => Completed(Implement()),
                    keys: "ZAI_API_KEY=sk-test-two\n",
                    edit: ImplementNamingGlm);

                var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

                var served = Assert.Single(glm.Launches, run => Serving(run, fallback));

                Assert.DoesNotContain(claude.Launches, run => run.Output?.Name == "implement");
                Assert.DoesNotContain(served.Fallback, entry => entry.Usable && entry.Model != fallback);
            }

            // A first model none of whose keys is in the slot: the step's agent run is refused before it starts, naming the
            // provider and the variable; validate-workflow reports the same key and passes.
            using (var keyless = new TempDirectory())
            {
                var (kit, claude, glm) = await WalkingAsync(
                    keyless,
                    run => Completed(Implement()),
                    keys: "ANTHROPIC_API_KEY=sk-test-one\n",
                    edit: ImplementNamingGlm);

                var refused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

                Assert.Equal(FlowExit.Paused, refused.ExitCode);

                var failed = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].implement");

                Assert.Contains("ZAI_API_KEY", failed.Error, StringComparison.Ordinal);
                Assert.DoesNotContain(glm.Launches, run => run.Output?.Name == "implement");

                var validation = await new WorkflowValidationService(
                    kit.Harness.ContextLoader,
                    kit.Harness.FileSystem,
                    kit.Harness.Platform,
                    new DssHarness.Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform),
                    DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild).CheckAsync(keyless.Path, WorkflowTemplates.ShippedWorkflowName, Token);

                Assert.True(validation.Passed, string.Join("; ", validation.Workflows.Select(workflow => string.Join("; ", workflow.Lines))));
                Assert.Contains("ZAI_API_KEY", string.Join("; ", validation.Workflows.SelectMany(workflow => workflow.Lines)), StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// An account at its limit for every model the step could use: the run pauses safely - never a failure, never a
        /// question, for every model it could move to would meet the same - and the resume runs that very step again, its
        /// attempt told what the last one met, and it is served this time and the run goes on to its end.
        /// </summary>
        [Fact]
        public async Task AnAccountAtItsLimit_ForEveryModelTheStepCouldUse_PausesTheRunSafely_AndTheResumeRunsThatVeryStepAgain()
        {
            using var temp = new TempDirectory();

            // Both models of the step's tier answer at their limit on the first walk; the resume's walk is served.
            var fallback = ZaiModelOf(ImplementersTier);
            var models = new List<string>();
            var kit = await PrepareAsync(
                temp,
                walking: harness =>
                {
                    AgentRunResult Walked(AgentRun run)
                    {
                        models.Add(run.Model!);

                        return models.Count <= 2
                            ? AgentEndings.AtLimit(
                                "the provider",
                                new AgentAccountLimit(BalanceSpent: true, Key: run.Model == fallback ? "ZAI_API_KEY" : "ANTHROPIC_API_KEY"),
                                "the balance is spent",
                                new Masking())
                            : Completed(Implement());
                    }

                    AgentRunResult Answer(AgentRun run)
                        => run.Output?.Name switch
                        {
                            "triage" => Completed(Triage()),
                            "plan" => Completed(Plan(One())),
                            "plan-audit" => Completed(Audit()),
                            "implement" => Walked(run),
                            "review-scope" => Completed(Scope()),
                            "review" => Completed(Review()),
                            "self-audit" => Completed(SelfAudit(clean: true)),
                            "summary" => Completed(Scribe()),
                            _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"),
                        };

                    return new AgentRunner([new WalkingClient("claude-code", Answer), new WalkingClient("glm", Answer)], harness.FileSystem, harness.Platform, TimeProvider.System);
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            // A safe pause: the run ends 130, no question raised, and the step stands stopped with why it ended.
            Assert.True(HarnessExit.Cancelled == paused.ExitCode, $"{paused.Message} | {string.Join(" | ", paused.Details ?? [])} | {Shown(kit)}");

            var implement = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].implement");

            Assert.True(nameof(FlowInstanceState.Stopped) == implement.State, $"the implement record: {implement.State} {implement.Error} | {Shown(kit)}");
            Assert.Contains("the balance is spent", implement.Error, StringComparison.Ordinal);
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open);

            // Both models were asked before the walk ran out: the tier's first, then its fallback.
            Assert.Equal(["claude-sonnet-5-6", fallback], [.. models]);

            var on = await ResumeAsync(kit);

            Assert.True(HarnessExit.Success == on.ExitCode, $"{on.Message} | {string.Join(" | ", on.Details ?? [])} | {Shown(kit)}");

            // The very step ran again and ended done, and the run with it - the walk served the third asking.
            var again = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps.Single(step => step.Instance == "rounds#1.items[0].implement");

            Assert.Equal(nameof(FlowInstanceState.Done), again.State);
            Assert.Equal(nameof(FlowRunStatus.Done), kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Status);
            Assert.True(models.Count == 3, $"the implementer was asked {models.Count} times: {string.Join(", ", models)}");
        }
    }

    /// <summary>
    /// A crash - the engine's process ended, stood in for by every write it would make stopping at one - beside each file the
    /// run writes whole, a row each. A class of its own, and its logs' another, so the shards spread the flow's longest rows.
    /// </summary>
    public sealed class CrashesBesideAFile
    {
        /// <summary>Each file of the run itself the arc is cut at, by its name.</summary>
        public static TheoryData<string> RunFiles =>
        [
            OrchestratorLayout.FlowFileName,
            OrchestratorLayout.WorkflowStatusFileName,
            OrchestratorLayout.ReportFileName,
            OrchestratorLayout.ReportJsonFileName,
        ];

        /// <summary>Each file of a step of it, of an advice, and of the conversation a step holds, by its name.</summary>
        public static TheoryData<string> StepFiles =>
        [
            OrchestratorLayout.StepRecordFileName,
            OrchestratorLayout.StepOutputFileName,
            OrchestratorLayout.PolicyFileName,
            AdvisorRunner.AskedFileName,
            ContinuedFrom,
            ContinuedFrom + TextPagesFreshness.Extension,
        ];

        /// <summary>What a conversation begun anew is told of the one before it, kept as a result of a call is.</summary>
        private static string ContinuedFrom => Path.GetFileName(AgentCallRecords.ResultFile(string.Empty, KeptResults.ContinuationId));

        /// <summary>
        /// A crash beside a file of the run it writes whole is gone on from as the run would have gone on. Each row is a whole run of the flow,
        /// some hundreds of processes of git, so the files are asked by two tests, which a runner's shards can share.
        /// </summary>
        [Theory]
        [MemberData(nameof(RunFiles))]
        public Task ACrashBesideAFileOfTheRun_IsGoneOnFromAsTheRunWouldHaveGoneOn(string file) => GoneOnFromAsync(new RunWrite(file, Line: false), LastOf.FirstSession);

        /// <summary>A crash beside a file of a step, or of an advice, it writes whole is gone on from as the run would have gone on.</summary>
        [Theory]
        [MemberData(nameof(StepFiles))]
        public Task ACrashBesideAFileOfAStep_IsGoneOnFromAsTheRunWouldHaveGoneOn(string file) => GoneOnFromAsync(new RunWrite(file, Line: false), LastOf.FirstSession);

        /// <summary>
        /// Every file the arc is cut at has its row. The uncut run raised the mender for the red first verify - the redirect
        /// owed among the writes -, asked the person to approve its plan and took the amendment to its end.
        /// </summary>
        [Fact]
        public async Task EveryFileTheArcIsCutAt_HasItsRow()
        {
            var uncut = await Uncut.Value;

            Assert.Contains(".mend ", uncut.Standing, StringComparison.Ordinal);
            Assert.Contains(" answered approve", uncut.Standing, StringComparison.Ordinal);
            Assert.Contains("u1 amendment done", uncut.Standing, StringComparison.Ordinal);

            await RowsAreWholeAsync(RunFiles.Concat(StepFiles).Select(row => (row.Data, LastOf.FirstSession)), line: false);
        }
    }

    /// <summary>A crash beside the last line of each log the run keeps, a row each (<see cref="CrashesBesideAFile"/>).</summary>
    public sealed class CrashesBesideALog
    {
        /// <summary>Each log the arc is cut at, by its name, and which of its last lines.</summary>
        public static TheoryData<string, LastOf> Logs => new()
        {
            { OrchestratorLayout.StepsFileName, LastOf.FirstSession },
            { OrchestratorLayout.StepsFileName, LastOf.WholeRun },
            { OrchestratorLayout.WorkflowPlanFileName, LastOf.FirstSession },
            { OrchestratorLayout.WorkflowPlanFileName, LastOf.WholeRun },
            { OrchestratorLayout.UpdatesFileName, LastOf.WholeRun },
            { OrchestratorLayout.AffectedTestsFileName, LastOf.WholeRun },
        };

        /// <summary>A crash beside the last line of a log of the run - of its first session, and of the whole run - is gone on from as the run would have gone on.</summary>
        [Theory]
        [MemberData(nameof(Logs))]
        public Task ACrashBesideTheLastLineOfALog_IsGoneOnFromAsTheRunWouldHaveGoneOn(string log, LastOf last) => GoneOnFromAsync(new RunWrite(log, Line: true), last);

        /// <summary>Every log the arc is cut at has its row, those among them that one step and one command alone write.</summary>
        [Fact]
        public async Task EveryLogTheArcIsCutAt_HasItsRow()
        {
            Assert.All(WrittenAlike, kind => Assert.Contains(kind.Name, Logs.Select(row => row.Data.Item1)));
            await RowsAreWholeAsync(Logs.Select(row => row.Data), line: true);
        }
    }

    /// <summary>A way to split tests that nothing says how to split: found, built and kept once it is shown to hold, before a run tests anything in shards, and by the workflow that does nothing else. A class of its own, so the shards spread the flow's batteries: each test runs a whole run for minutes on the slow runners.</summary>
    public sealed class ShardWays
    {
        /// <summary>The CI job that runs the tests, and the tests' entry point: what the items of a way change.</summary>
        private const string Job = ".github/workflows/test.yml";

        private const string Entry = "src/tool.cs";

        /// <summary>What those items make of them, and what each is asked to do.</summary>
        private const string Matrix = "on: push\njobs:\n  test:\n    strategy: {matrix: {shard: [1, 2]}}\n    steps:\n      - run: ownrunner --part ${{ matrix.shard }}\n";

        private const string Reading = "namespace Tool;\n\n// Runs what the file --only names holds.\n";

        private const string MakeMatrix = "Run the job as a matrix of two.";

        private const string ReadUnits = "Have the entry point run what a file names.";

        /// <summary>A test the first form's shards missed.</summary>
        private const string Missed = "Tool.Never_listed";

        /// <summary>
        /// Where a step of the flow runs tests in shards, and the runner is one nothing knows how to split, the run has a
        /// way built before it plans or tests anything. Its items - the tests' entry point, and the CI job as a matrix -
        /// are built in agents of their own, folded and committed, and only then is its form tried, over the tree they
        /// left. One whose shards missed a test is taken back, and the agent that gave it is told which; the one that held
        /// is folded and committed by itself. The next run finds it there, and builds none.
        /// </summary>
        [Fact]
        public async Task TestsNothingSaysHowToSplit_AreGivenAWayThatHolds_BeforeTheRunTestsAny_AndTheNextRunBuildsNone()
        {
            using var temp = new TempDirectory();
            var legs = new Tried(
                Line(LegVerdict.Failed, new LegWhole(3, 1, "failed", Missed: [Missed])),
                Line(LegVerdict.Passed, new LegWhole(3, 1, "passed")));
            var kit = await PreparedAsync(
                temp,
                legs,
                agents =>
                {
                    agents.Queue(
                        "shard-builder",
                        Completed(Way("--some", Item("entry", Entry, ReadUnits), Item("job", Job, MakeMatrix, "only CI runs its job"))),
                        Completed(Way("--all")));
                    agents.Answer = Built;
                });

            await EditWorkflowAsync(kit, lines => [.. lines.SelectMany(line => line.Trim() == "type: test" ? (string[])[line, line.Replace("type: test", "shards: 2", StringComparison.Ordinal)] : [line])]);

            var first = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");

            Assert.True(HarnessExit.Success == first.ExitCode, $"{first.Message} | {Shown(kit)}");
            Assert.Equal("""[{"leg":"local","legs":["local"],"program":"ownrunner","shards":2}]""", Unsharded(kit, "r1"));

            // Both forms were tried over what the items made, each on every shard and the whole command.
            Assert.Equal(
                [("local", new ShardSplit(2, Proves: true), "--some", Reading, Matrix), ("local", new ShardSplit(2, Proves: true), "--all", Reading, Matrix)],
                legs.Asked);

            // All of it came before the run read its request, and none of it after.
            var asked = kit.Agents.Asked.Select(step => step.AgentDefinition).ToList();
            var before = asked.TakeWhile(agent => agent != "triage").ToList();

            Assert.Equal((2, 2), (before.Count(agent => agent == "shard-builder"), before.Count(agent => agent == "implementer")));
            Assert.Equal(2, asked.Count(agent => agent == "shard-builder"));
            Assert.Contains(Missed, kit.Agents.Of("shard-builder")[1].Prompt, StringComparison.Ordinal);

            // The run's branch holds it: each item's change, and the form alone in a commit that says so.
            Assert.Equal(("--all", Reading, Matrix), (ListIn(temp.Path), TextIn(temp.Path, Entry), TextIn(temp.Path, Job)));
            Assert.Equal(
                [$"{ReadUnits}: {Entry}", $"{MakeMatrix}: {Job}", "Say how the tests of local are split: .harness-config/config.json"],
                await CommittedAsync(kit, ReadUnits, MakeMatrix, "Say how the tests of local are split"));

            var second = await kit.Service.RunAsync(
                temp.Path,
                WorkflowTemplates.ShippedWorkflowName,
                run: null,
                ["request=Ship the ledger too.", "preapproved=yes"],
                json: false,
                cancellationToken: Token).WaitAsync(Bound, Token);

            Assert.True(HarnessExit.Success == second.ExitCode, $"{second.Message} | {Shown(kit)}");
            Assert.Equal("[]", Unsharded(kit, "r2"));
            Assert.All(
                kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf("r2"))!.Steps.Where(step => step.Step.StartsWith("shard-ways", StringComparison.Ordinal)),
                step => Assert.Equal(nameof(FlowInstanceState.Skipped), step.State));
            Assert.Equal((2, 2), (kit.Agents.Of("shard-builder").Count, legs.Asked.Count));
        }

        /// <summary>
        /// The workflow that builds one way and does nothing else asks a person what it cannot settle. Where its agent
        /// finds no way, that agent is given what they answer; and where a step failed - a form that nothing shows to hold
        /// among them, though no leg failed - it runs again once they answer, and keeps the form where it holds.
        /// </summary>
        [Fact]
        public async Task TheWorkflowThatOnlyBuildsAWay_AsksAPersonWhatItCannotSettle_AndKeepsTheFormThatHolds()
        {
            using var temp = new TempDirectory();
            var legs = new Tried(Line(LegVerdict.Passed, whole: null), Line(LegVerdict.Passed, new LegWhole(3, 1, "passed")));
            var kit = await PreparedAsync(temp, legs, agents => agents.Queue("shard-builder", Completed(Way(null)), Completed(Way("--all"))));

            var none = await kit.Service.RunAsync(
                temp.Path,
                UnshardedLegs.Workflow,
                run: null,
                [$"{UnshardedLegs.LegInput}=local", $"{UnshardedLegs.ShardsInput}=2"],
                json: false,
                cancellationToken: Token).WaitAsync(Bound, Token);

            Assert.True(FlowExit.Paused == none.ExitCode, $"{none.Message} | {Shown(kit)}");

            var lacking = Assert.Single(Questions(kit).Open);

            Assert.Equal(("pause", "split.ways#1.no-way"), (lacking.Kind, lacking.RaisedBy?.Step));
            Assert.Contains("No way was found to run the tests of 'local' in 2 shards.", lacking.ProblemShown!.Happened, StringComparison.Ordinal);

            var unproved = await AnswerAsync(kit, "continue", "Its --only option takes a file.");

            Assert.True(FlowExit.Paused == unproved.ExitCode, $"{unproved.Message} | {Shown(kit)}");
            Assert.Contains("Its --only option takes a file.", kit.Agents.Of("shard-builder")[1].Prompt, StringComparison.Ordinal);
            Assert.Null(ListIn(temp.Path));

            var failed = Assert.Single(Questions(kit).Open);

            Assert.Equal("pause", failed.Kind);
            Assert.EndsWith(".put-right", failed.RaisedBy?.Step, StringComparison.Ordinal);
            Assert.Contains("none of 'local' failed, and not each was shown to run in its shards what its whole command does.", failed.ProblemShown!.Happened, StringComparison.Ordinal);

            var kept = await AnswerAsync(kit, "retry");

            Assert.True(HarnessExit.Success == kept.ExitCode, $"{kept.Message} | {Shown(kit)}");
            Assert.Equal(["--all", "--all"], legs.Asked.Select(tried => tried.List));
            Assert.Equal("--all", ListIn(temp.Path));
            Assert.Equal(
                ["Say how the tests of local are split: .harness-config/config.json"],
                await CommittedAsync(kit, "Say how the tests of local are split"));
            Assert.Equal((2, 0), (kit.Agents.Of("shard-builder").Count, kit.Steps.Of("build").Count));
        }

        /// <summary>
        /// A repository of one project, whose tests a runner nothing knows how to split runs, with the CI job that runs
        /// them. Both workflows that build a way are declared, every commit and fold is the engine's own, and each form is
        /// tried on <paramref name="legs"/>.
        /// </summary>
        private static async Task<Kit> PreparedAsync(TempDirectory temp, Tried legs, Action<Scripted> script)
        {
            var kit = await PrepareAsync(
                temp,
                script,
                ground: new Ground(Legs: true),
                adjust: config =>
                {
                    config.Workflows!.Add(UnshardedLegs.Workflow);
                    config.Projects.Add(new ProjectConfig
                    {
                        Name = "tool",
                        Type = "dotnet",
                        Path = "Tool.csproj",
                        Test = new TestConfig { All = new TestInvocation { Runner = "ownrunner", SuccessPattern = "ok" } },
                    });
                },
                commits: true,
                legs: legs);

            // init wrote the workflows of the configuration it seeds; the one this configuration adds is written as init
            // writes it where the configuration declares it.
            WorkflowTemplates.EnsureShipped(
                Path.Combine(temp.Path, HarnessLayout.DirectoryName, HarnessLayout.WorkflowsDirectoryName),
                kit.Harness.FileSystem,
                kit.Harness.Platform.PathComparison,
                UnshardedLegs.Workflow);
            OrchestrationKit.Write(temp.Path, Job, "on: push\njobs:\n  test:\n    steps:\n      - run: ownrunner\n");
            await kit.Harness.CommitAllAsync(temp.Path, "a job that runs the tests", Token);

            return kit;
        }

        /// <summary>The answer an agent gives of a way: a form whose list is <paramref name="list"/>, none where it found none, and the items it needs.</summary>
        private static JsonObject Way(string? list, params JsonObject[] items)
            => new()
            {
                ["summary"] = "Its runner names its tests, and runs those a file holds.",
                ["form"] = list is null
                    ? null
                    : new JsonObject
                    {
                        ["list"] = new JsonArray(list),
                        ["run"] = new JsonArray("--only={units}"),
                        ["env"] = new JsonArray(),
                        ["report"] = new JsonArray("--report={resultsDir}"),
                    },
                ["items"] = new JsonArray([.. items]),
                ["preExisting"] = new JsonArray(),
            };

        /// <summary>An item of a way, which changes the one file it owns.</summary>
        private static JsonObject Item(string name, string file, string asked, string? noTests = null)
        {
            var item = One(name, file, reuses: file, noTests: noTests);

            item["title"] = asked;
            item["instructions"] = asked;

            return item;
        }

        /// <summary>Builds, in its agent's worktree, the item of a way its prompt holds; null for every other step.</summary>
        private static AgentRunResult? Built(AgentStepRequest step)
        {
            (string File, string Text)? made = step.AgentDefinition != "implementer" ? null
                : step.Prompt.Contains(ReadUnits, StringComparison.Ordinal) ? (Entry, Reading)
                : step.Prompt.Contains(MakeMatrix, StringComparison.Ordinal) ? (Job, Matrix)
                : null;

            if (made is not { } item)
            {
                return null;
            }

            OrchestrationKit.Write(step.Workspace.Worktree!, item.File, item.Text);

            return Completed(Implement());
        }

        /// <summary>The line of the leg, its two shards passed and its whole command, where it was run, as <paramref name="whole"/>.</summary>
        private static LegEntry Line(LegVerdict verdict, LegWhole? whole)
            => new()
            {
                Leg = "local",
                Verdict = verdict,
                Shards = new LegShards(2, null, 2, [new LegShard(1, 2, 1, 1, 1, "passed"), new LegShard(2, 2, 1, 1, 1, "passed")], "94631fb7167375ad", Whole: whole),
            };

        /// <summary>The ways to split tests that the run was missing as it began.</summary>
        private static string Unsharded(Kit kit, string run)
            => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf(run))!.Steps.Single(step => step.Instance == "orient").Output!["unsharded"]!.ToJsonString();

        /// <summary>The list of the form <paramref name="tree"/>'s configuration holds for the project's tests on this system; null where it holds none.</summary>
        private static string? ListIn(string tree)
            => JsonNode.Parse(TextIn(tree, HarnessLayout.ConfigFileRelative))!["projects"]![0]!["test"]![new DssHarness.Core.Platform.HostPlatform().PlatformKey]?["shard"]!["list"]![0]!.GetValue<string>();

        /// <summary>A file of <paramref name="tree"/>, its lines ended as they were written, however git checked them out.</summary>
        private static string TextIn(string tree, string file) => OrchestrationKit.Read(tree, file).ReplaceLineEndings("\n");

        /// <summary>Each of <paramref name="titles"/> with the files of the one commit it begins the message of.</summary>
        private static async Task<IReadOnlyList<string>> CommittedAsync(Kit kit, params string[] titles)
        {
            var committed = new List<string>();

            foreach (var title in titles)
            {
                var shown = await kit.Harness.RunGitAsync(kit.Tree.Path, ["log", "--format=%s", "--name-only", $"--grep=^{title}$"], Token);

                committed.Add(string.Join(": ", shown.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
            }

            return committed;
        }

        /// <summary>
        /// The legs forms are tried on, none of which runs anything: what each would have run by is kept - the form's list,
        /// the tests' entry point and the CI job of its tree - and each is answered by the next of <paramref name="lines"/>.
        /// </summary>
        private sealed class Tried(params LegEntry[] lines) : ITestLegs
        {
            /// <summary>Each run asked for, in order.</summary>
            public List<(string Legs, ShardSplit? Split, string? List, string Entry, string Job)> Asked { get; } = [];

            public Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default)
            {
                var line = lines[Asked.Count];
                var exit = line.Verdict == LegVerdict.Passed ? HarnessExit.Success : HarnessExit.CommandFailed;

                Asked.Add((string.Join(", ", request.LegNames ?? []), request.Split, ListIn(request.Directory), TextIn(request.Directory, Entry), TextIn(request.Directory, Job)));

                return Task.FromResult(new LegRunResult("test", run, request.Directory, LedgerReport.From([line], 0), exit, "its tests ran", Cancelled: false, Unfinished: [], Details: []));
            }
        }
    }
}
