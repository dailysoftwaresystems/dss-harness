using System.Text.Json.Nodes;
using DssHarness.Core.Anchors;
using DssHarness.Core.Application;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;
using DssHarness.Core.Worktrees;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using DssHarness.Core.Ci;
using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// The machine step runners, each over a real repository: orient's facts, the plan check and the machine's
/// check of a plan's work items, and create-agent's making of the agent the engine named - none, whole, part made with
/// and without its worktree's commit, deleted, and one that only reads - and the dispatcher that serves each type it has a
/// runner for and refuses the rest.
/// </summary>
public sealed class FlowStepRunnerTests : IDisposable
{
    /// <summary>Every directory a test made, removed once it ends.</summary>
    private readonly List<TempDirectory> _made = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var made in _made)
        {
            made.Dispose();
        }
    }

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    private static readonly WorkflowDefinition Flow = Parse("""
        name: flow
        steps:
          - name: orient
            type: orient
          - name: make
            type: create-agent
            agent: worker.md
        """);

    /// <summary>A repository with the harness initialised by <paramref name="config"/>, committed, on branch 'work'.</summary>
    private async Task<(HarnessFactory Harness, TempDirectory Repository)> RepositoryAsync(HarnessConfig? config = null)
    {
        var harness = new HarnessFactory();
        var repository = new TempDirectory();
        _made.Add(repository);

        repository.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(repository.Path, Token, config);
        await harness.CommitAllAsync(repository.Path, "initial", Token);
        await harness.RunGitAsync(repository.Path, ["checkout", "--quiet", "-b", "work"], Token);

        return (harness, repository);
    }

    private static OrientRunner Orient(HarnessFactory harness)
        => new(harness.ContextLoader, harness.Platform, harness.GitClient, harness.FileSystem, harness.OrchestrationStore, harness.WorktreeService, harness.RunLock, new TreeHolders(harness.RunLock, harness.Slots, harness.Identity));

    private static CreateAgentRunner Create(HarnessFactory harness)
        => new(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.AgentService);

    private static FlowStepRun Run(WorkflowStep step, string repository, IReadOnlyDictionary<string, FlowValue>? read = null, FlowMadeAgent? made = null, string run = "r1", WorkflowDefinition? definition = null, string? startCommit = null)
        => new(step, step.Name, 1, FlowValue.Missing, null, null, [], new NoEvents(), Place: new FlowRunPlace(repository, run, startCommit, definition ?? Flow), Read: read ?? new Dictionary<string, FlowValue>(), Made: made) { Held = SpeltRun.HeldOf(new FlowRunPlace(repository, run, startCommit, definition ?? Flow)) };

    private sealed class NoEvents : IFlowRunEvents
    {
        public void LegPlaced(string leg, bool inACopy) { }

        public void EveryLegPlaced() { }

        public void LegCopyMade(string leg) { }

        public void LegEnded(string leg) { }

        public void Used(FlowTurnSpend turn) { }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead) { }

        public void HandoffTaken() { }

        public void PlanToldTaken() { }
    }

    private static readonly WorkflowStep OrientStep = new() { Name = "orient", Type = "orient" };

    /// <summary>
    /// Orient answers what the repository is: its branch, the commit the run started on, no remote and so no base branch
    /// and no CI to read, each leg and how it tests - the exclusions its args apply read as ctest reads them, in any
    /// spelling and form, the last given alone, split where the invocation joins several - what is dirty, nothing open
    /// and nothing in flight.
    /// </summary>
    [Fact]
    public async Task Orient_AnswersWhatTheRepositoryIs()
    {
        var platform = new HostPlatform();
        var (harness, repository) = await RepositoryAsync(new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = new LegConfig
                {
                    Os = platform.PlatformKey,
                    Processor = platform.Processor,
                    Config = "debug",
                    Test = new TestConfig
                    {
                        All = new TestInvocation
                        {
                            Runner = "ctest",
                            Args = ["--output-on-failure", "-E", "slow", "--exclude-regex=gpu|net"],
                            FilterArg = "-R",
                            FilterJoin = "|",
                            ExcludeArg = "-E",
                            ExcludeJoin = "|",
                            SuccessPattern = "passed",
                            RemoteExcludes = ["needs-display"],
                        },
                    },
                },
                ["silent"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug" },
            },
            Ci = new CiSettings { LegJobPattern = "build-(?<leg>.+)", BuildStep = "Build", TestStep = "Test" },
        });
        repository.WriteFile("loose.txt", "loose\n");

        var result = await Orient(harness).RunAsync(Run(OrientStep, repository.Path, startCommit: "0123abcd"), Token);

        Assert.True(result.Passed, result.Error);
        var output = result.Output!.AsObject();
        Assert.Equal("work", (string?)output["branch"]);
        Assert.Null(output["baseBranch"]);
        Assert.Equal("0123abcd", (string?)output["startCommit"]);
        Assert.False((bool)output["hasRemote"]!);
        Assert.False((bool)output["onForge"]!);
        Assert.True((bool)output["hasLegs"]!);
        Assert.Equal(2, (int)output["legCount"]!);
        Assert.False((bool)output["anchors"]!);

        // CI is declared, and there is no branch to read it on.
        Assert.False((bool)output["ciConfigured"]!);
        Assert.False((bool)output["hasMutations"]!);
        Assert.Equal(
            """[{"name":"native","program":"ctest","filterArg":"-R","exclude":["gpu","net"],"remoteExcludes":["needs-display"]}]""",
            output["tests"]!.ToJsonString());
        Assert.Equal(
            string.Join(',', new[] { "native", "silent" }.Select(name => $$"""{"name":"{{name}}","os":"{{platform.PlatformKey}}","processor":"{{platform.Processor}}","config":"debug","sanitizer":null,"project":null,"toolchain":"none"}""")),
            output["legs"]!.ToJsonString()[1..^1]);
        Assert.Equal("""["loose.txt"]""", output["dirtyPaths"]!.ToJsonString());
        Assert.Equal("[]", output["openAgents"]!.ToJsonString());
        Assert.Equal("[]", output["inFlight"]!.ToJsonString());
        Assert.Equal(output.Select(member => member.Key).Order(StringComparer.Ordinal), new[] { "anchors", "baseBranch", "branch", "ciConfigured", "dirtyPaths", "hasLegs", "hasMutations", "hasRemote", "inFlight", "issueTools", "itemSizes", "legCount", "legs", "onForge", "openAgents", "startCommit", "tests", "unsharded" });
        Assert.Equal("[]", output["unsharded"]!.ToJsonString());
        Assert.Equal("[]", output["itemSizes"]!.ToJsonString());
    }

    /// <summary>
    /// Orient names each way to split tests that the run's workflow needs and has not: one for all the legs that would use
    /// it, by the first that asks, with the most shards any step asks of them. A leg whose runner the harness can split,
    /// one with a form, and one nothing runs in shards need none.
    /// </summary>
    [Fact]
    public async Task Orient_NamesEachWayToSplitTestsThatIsMissing()
    {
        var platform = new HostPlatform();

        LegConfig Leg(TestInvocation tests) => new() { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Test = new TestConfig { All = tests } };

        var (harness, repository) = await RepositoryAsync(new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "app.csproj", Test = new TestConfig { All = new TestInvocation { Runner = "ownrunner", SuccessPattern = "ok" } } } },
            Legs =
            {
                ["first"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Project = "app" },
                ["second"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Project = "app" },
                ["alone"] = Leg(new TestInvocation { Runner = "ownrunner", SuccessPattern = "ok" }),
                ["known"] = Leg(new TestInvocation { Runner = "ctest", SuccessPattern = "ok" }),
                ["formed"] = Leg(new TestInvocation { Runner = "ownrunner", SuccessPattern = "ok", Shard = new ShardForm { List = ["--list"], Run = ["--only={units}"], Report = ["--report={resultsDir}"] } }),
            },
            LegSets = { ["both"] = ["second", "known"] },
        });
        var definition = Parse("""
            name: flow
            steps:
              - name: orient
                type: orient
              - name: some
                type: test
                legs: [both, formed]
                shards: 3
              - name: more
                type: test
                legs: [first]
                shards: 5
              - name: one
                type: test
                legs: [alone]
                shards: 1
              - name: whole
                type: test
            """);

        var result = await Orient(harness).RunAsync(Run(OrientStep, repository.Path, definition: definition), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal("""[{"leg":"second","legs":["second","first"],"program":"ownrunner","shards":5}]""", result.Output!["unsharded"]!.ToJsonString());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("orient")!.Output!)!, result.Output));
    }

    /// <summary>
    /// With a remote, the base branch is the pull request's base where the engine filled one, else the remote's default;
    /// CI declared is configured only where that remote names a repository on a forge, which a repository on this machine
    /// does not, and CI is read through the forge; anchors, mutation arms, the open agents of every run and who holds the main tree
    /// are each said; the run's records naming no start commit, HEAD is the one.
    /// </summary>
    [Fact]
    public async Task Orient_SaysTheBaseBranch_TheOpenAgents_AndWhoHoldsTheTree()
    {
        var (harness, repository) = await RepositoryAsync(new HarnessConfig
        {
            Ci = new CiSettings { LegJobPattern = "build-(?<leg>.+)", BuildStep = "Build", TestStep = "Test" },
            Anchors = new AnchorSettings { CitationRoots = ["src"] },
            Mutations = new MutationSettings { Registry = "arms.md" },
        });
        using var remote = new TempDirectory();
        repository.WriteFile("arms.md", "# arms\n");
        await harness.RunGitAsync(remote.Path, ["init", "--quiet", "--bare", "."], Token);
        await harness.RunGitAsync(repository.Path, ["remote", "add", "origin", remote.Path], Token);
        await harness.RunGitAsync(repository.Path, ["push", "--quiet", "origin", "work:trunk"], Token);
        await harness.RunGitAsync(repository.Path, ["remote", "set-head", "origin", "trunk"], Token);

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var other = OrchestratorLayout.Of(context.Layout, "r9");
        harness.FileSystem.CreateDirectory(other.Directory);
        harness.OrchestrationStore.WriteOrchestrator(other, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r9", Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        harness.OrchestrationStore.WriteAgent(other, new AgentRecord { Kind = AgentRecord.KindName, Name = "a4", Orchestrator = "r9", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Worktree = WorktreeAddress.Nested("r9", "a4").Name, Tree = AgentRecord.TreeRepository, WorktreesRoot = context.Config.Worktrees.Root, State = AgentStates.Live });
        harness.OrchestrationStore.WriteAgent(other, new AgentRecord { Kind = AgentRecord.KindName, Name = "a5", Orchestrator = "r9", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Access = AgentRecord.AccessRead, Worktree = WorktreeAddress.Nested("r9", "a5").Name, Tree = AgentRecord.TreeRepository, WorktreesRoot = context.Config.Worktrees.Root, State = AgentStates.Live });

        // Three runs before this one: the newest built nothing, so what the one before it built is told, and never the oldest's.
        foreach (var (name, day, wrote) in new[] { ("r6", 1, "older.cs"), ("r7", 2, "newer.cs"), ("r8", 3, null) })
        {
            var earlier = OrchestratorLayout.Of(context.Layout, name);
            harness.FileSystem.CreateDirectory(earlier.Directory);
            harness.OrchestrationStore.WriteOrchestrator(earlier, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = name, Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
            FlowStepRecord[] steps =
            [
                ItemSteps.Group("items", "items") with { Item = null, Index = null },
                ItemSteps.Group("items[0]", "parser", carriesOn: "items[0]"),
                FlowItemSizesTests.Step("items[0].fold", "fold", FlowItemSizesTests.Folded(wrote is null ? [] : [wrote], [], day, 0)),
            ];
            var flow = FlowItemSizesTests.Flow(steps, name, DateTimeOffset.UnixEpoch.AddDays(day)) with { Schema = FlowFile.CurrentSchema };
            harness.OrchestrationStore.WriteFlow(earlier, SpeltRun.Keyed(flow, flow));
        }

        var held = await harness.RunLock.TryAcquireAsync(
            context.Layout,
            new LockRequest { Host = HostId.Local.ToString(), Tree = harness.RunLock.Key(HostId.Local.ToString(), repository.Path), Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" },
            Token);
        await using var handle = HeldLock.Of(held);

        var head = (await harness.RunGitAsync(repository.Path, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        var fromRemote = await Orient(harness).RunAsync(Run(OrientStep, repository.Path), Token);
        var fromPullRequest = await Orient(harness).RunAsync(Run(OrientStep, repository.Path, new Dictionary<string, FlowValue> { ["base"] = FlowValue.Of("release") }), Token);
        await harness.RunGitAsync(repository.Path, ["remote", "set-url", "origin", "https://github.com/acme/widgets.git"], Token);
        var onForge = await Orient(harness).RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.True(fromRemote.Passed, fromRemote.Error);
        var output = fromRemote.Output!.AsObject();
        Assert.Equal("trunk", (string?)output["baseBranch"]);
        Assert.Equal(head, (string?)output["startCommit"]);
        Assert.True((bool)output["hasRemote"]!);
        Assert.False((bool)output["onForge"]!);
        Assert.False((bool)output["ciConfigured"]!);
        Assert.True((bool)onForge.Output!["onForge"]!);
        Assert.True((bool)onForge.Output!["ciConfigured"]!);
        Assert.Equal("trunk", (string?)onForge.Output!["baseBranch"]);
        Assert.True((bool)output["anchors"]!);
        Assert.Contains("no step of this run is given the tools that change them", (string?)output["issueTools"], StringComparison.Ordinal);
        Assert.True((bool)output["hasMutations"]!);
        Assert.Equal("""[{"run":"r9","agent":"a4"}]""", output["openAgents"]!.ToJsonString());
        Assert.Equal("""["'parser': 1 file(s), 2 line(s) added and 0 taken out, 0 test(s) named"]""", output["itemSizes"]!.ToJsonString().Replace("\\u0027", "'", StringComparison.Ordinal));
        Assert.Contains("running 'build'", (string?)output["inFlight"]![0], StringComparison.Ordinal);
        Assert.Equal("release", (string?)fromPullRequest.Output!["baseBranch"]);
    }

    /// <summary>
    /// Orient reads the listed worktrees once, by the run whose agent each is, and each run takes its own by its name: the
    /// open agents it says of every run cost the runs and the worktrees, never their product - each listed worktree handed
    /// to it once, however many runs there are. Red where each run reads every listed worktree again
    /// (OrientRunner's open agents through OrchestrationRules.OpenAgents over the whole listing).
    /// </summary>
    [Fact]
    public async Task Orient_ReadsTheListedWorktreesOnce_HoweverManyRuns()
    {
        var (harness, repository) = await RepositoryAsync();
        using var disposed = repository;
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var runs = new[] { "r1", "r2", "r3" };

        foreach (var name in runs)
        {
            var layout = OrchestratorLayout.Of(context.Layout, name);
            harness.FileSystem.CreateDirectory(layout.Directory);
            harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = name, Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        }

        var listed = new CountedList<WorktreeListing>([
            new WorktreeListing("plain", null),
            .. runs.SelectMany(name => new[] { new WorktreeListing(WorktreeAddress.Nested(name, "b").Name, null), new WorktreeListing(WorktreeAddress.Nested(name, "a").Name, null) }),
        ]);
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<WorktreeListing>>(listed));
        var orient = new OrientRunner(harness.ContextLoader, harness.Platform, harness.GitClient, harness.FileSystem, harness.OrchestrationStore, worktrees, harness.RunLock, new TreeHolders(harness.RunLock, harness.Slots, harness.Identity));

        var result = await orient.RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(
            """[{"run":"r1","agent":"a"},{"run":"r1","agent":"b"},{"run":"r2","agent":"a"},{"run":"r2","agent":"b"},{"run":"r3","agent":"a"},{"run":"r3","agent":"b"}]""",
            result.Output!["openAgents"]!.ToJsonString());
        Assert.Equal(listed.Count, listed.Handed);
    }

    /// <summary>
    /// Orient over another run that delete-orchestrator removes - in its own order, the run's record and then the mark beside
    /// it last - between the look
    /// at that run's agents' directory and the listing of it passes the run over and passes: the other run reads as gone
    /// from the moment its deletion begins, its agents read held to it, so its open agents are left out and every other
    /// run's are said - never another run's removal failing this run's step. Red where orient reads each run's agents bare
    /// (OrientRunner's open agents through OrchestrationStore.Agents, not held by OrchestrationStore.RecordsOfTheRun), or
    /// where the deletion puts down no mark before it removes the run (OrchestrationStore.MarkDeleting): the file system's
    /// failure is raised past the step.
    /// </summary>
    [Fact]
    public async Task Orient_OverAnotherRunBeingDeleted_PassesItOver_AndPasses()
    {
        var (harness, repository) = await RepositoryAsync();
        using var disposed = repository;
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var runs = new[] { "r1", "r2", "r3" };

        foreach (var name in runs)
        {
            var layout = OrchestratorLayout.Of(context.Layout, name);
            harness.FileSystem.CreateDirectory(layout.AgentsDirectory);
            harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = name, Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        }

        // delete-orchestrator r2, run as orient has looked at r2's agents, stopped at r2's record, removed last but the mark beside it.
        var r2 = OrchestratorLayout.Of(context.Layout, "r2");
        var held = new UndeletableFile(harness.FileSystem, r2.RecordFile);
        var deleting = new OrchestratorService(harness.ContextLoader, harness.GitClient, held, harness.Platform, harness.Output, harness.WorktreeService, harness.HostCopies, new OrchestrationStore(held, harness.Output), harness.OrchestrationLog, harness.ChildSessions, harness.Identity, TimeProvider.System);
        var files = new AfterTheLookAt(harness.FileSystem, r2.AgentsDirectory, () =>
            Assert.Equal(HarnessExit.Incomplete, deleting.DeleteAsync(repository.Path, "r2", deleteEvidence: false, Token).GetAwaiter().GetResult().ExitCode));
        IReadOnlyList<WorktreeListing> listed = [.. runs.Select(name => new WorktreeListing(WorktreeAddress.Nested(name, "a").Name, null))];
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(listed));
        var orient = new OrientRunner(harness.ContextLoader, harness.Platform, harness.GitClient, files, new OrchestrationStore(files, harness.Output), worktrees, harness.RunLock, new TreeHolders(harness.RunLock, harness.Slots, harness.Identity));

        var result = await orient.RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal("""[{"run":"r1","agent":"a"},{"run":"r3","agent":"a"}]""", result.Output!["openAgents"]!.ToJsonString());
        Assert.Equal([r2.RecordFile, r2.DeletionMarkFile], Directory.EnumerateFileSystemEntries(r2.Directory).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Orient over another run that cannot be read - its record does not read beside a mark of its deletion, so whether it
    /// stands cannot be told - names that run with why among the open agents, says every other run's, and passes. Red where
    /// that run's refusal fails this run's step (OrientRunner.OpenAgents).
    /// </summary>
    [Fact]
    public async Task Orient_OverAnotherRunThatDoesNotRead_NamesIt_AndSaysEveryOthersAgents()
    {
        var (harness, repository) = await RepositoryAsync();
        using var disposed = repository;
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var runs = new[] { "r1", "r2", "r3" };

        foreach (var name in runs)
        {
            harness.OrchestrationStore.WriteOrchestrator(OrchestratorLayout.Of(context.Layout, name), new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = name, Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        }

        var r2 = OrchestratorLayout.Of(context.Layout, "r2");
        File.WriteAllText(r2.RecordFile, "not a record");
        File.WriteAllText(r2.DeletionMarkFile, "not a mark");
        IReadOnlyList<WorktreeListing> listed = [.. runs.Select(name => new WorktreeListing(WorktreeAddress.Nested(name, "a").Name, null))];
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(listed));
        var orient = new OrientRunner(harness.ContextLoader, harness.Platform, harness.GitClient, harness.FileSystem, harness.OrchestrationStore, worktrees, harness.RunLock, new TreeHolders(harness.RunLock, harness.Slots, harness.Identity));

        var result = await orient.RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.True(result.Passed, result.Error);
        var open = result.Output!["openAgents"]!.AsArray();
        Assert.Equal(["r1", "r2", "r3"], open.Select(one => (string?)one!["run"]));
        Assert.Equal(["a", null, "a"], open.Select(one => (string?)one!["agent"]));
        Assert.Contains($"'{r2.RecordFile}'", (string?)open[1]!["unreadable"], StringComparison.Ordinal);
    }

    /// <summary>Orient on a detached HEAD fails, refused, saying a run commits on a branch.</summary>
    [Fact]
    public async Task Orient_OnADetachedHead_IsRefused()
    {
        var (harness, repository) = await RepositoryAsync();
        await harness.RunGitAsync(repository.Path, ["checkout", "--quiet", "--detach"], Token);

        var result = await Orient(harness).RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.False(result.Passed);
        Assert.Equal(HarnessExit.Refused, result.Exit);
        Assert.Equal("the main checkout's HEAD is detached, and a run commits its work on a branch: check out the run's branch again", result.Error);
    }

    /// <summary>
    /// Orient says only what is so: CI not declared is not configured, though there is a base branch to read it on; a
    /// citation root that names nothing once read is no root, as the citation check reads it; and an agent is open
    /// where git lists its worktree, with no record of it.
    /// </summary>
    [Fact]
    public async Task Orient_SaysOnlyWhatIsSo()
    {
        var (harness, repository) = await RepositoryAsync(new HarnessConfig { Anchors = new AnchorSettings { CitationRoots = ["."] } });
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var other = OrchestratorLayout.Of(context.Layout, "r9");
        harness.FileSystem.CreateDirectory(other.Directory);
        harness.OrchestrationStore.WriteOrchestrator(other, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r9", Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        var listed = WorktreeAddress.Nested("r9", "a6").PathUnder(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root));
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--quiet", "-b", "listed", listed], Token);

        var result = await Orient(harness).RunAsync(Run(OrientStep, repository.Path, new Dictionary<string, FlowValue> { ["base"] = FlowValue.Of("release") }), Token);

        Assert.True(result.Passed, result.Error);
        var output = result.Output!.AsObject();
        Assert.Equal("release", (string?)output["baseBranch"]);
        Assert.False((bool)output["ciConfigured"]!);
        Assert.False((bool)output["anchors"]!);
        Assert.Equal("""[{"run":"r9","agent":"a6"}]""", output["openAgents"]!.ToJsonString());
    }

    /// <summary>
    /// Orient fails where the branch names no commit yet, refused, and where who holds the main tree cannot be read, in the
    /// code the lock's own refusal carries (13), never as the step's work failing (20).
    /// </summary>
    [Fact]
    public async Task Orient_OnABranchWithNoCommit_OrALockItCannotRead_Fails()
    {
        var (harness, repository) = await RepositoryAsync();
        var lockFile = new HarnessLayout(repository.Path, repository.Path).LockFile;
        Directory.CreateDirectory(Path.GetDirectoryName(lockFile)!);
        File.WriteAllText(lockFile, "not the lock");

        var unread = await Orient(harness).RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.False(unread.Passed);
        Assert.Equal(HarnessExit.Refused, unread.Exit);
        Assert.StartsWith("who holds the main tree could not be read: ", unread.Error, StringComparison.Ordinal);

        File.Delete(lockFile);
        await harness.RunGitAsync(repository.Path, ["checkout", "--quiet", "--orphan", "fresh"], Token);

        var unborn = await Orient(harness).RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.False(unborn.Passed);
        Assert.Equal(HarnessExit.Refused, unborn.Exit);
        Assert.Equal("the main checkout's branch 'fresh' names no commit yet, and a run starts from one: commit first", unborn.Error);
    }

    /// <summary>
    /// Orient over a lock that reads, one of whose entries names a tree on this machine whose way the disk would not give, ends as
    /// a result of the step - in the code that failure carries, its own words in the one wording of what the reading of who
    /// holds met: a file failure 16, a place past which the walk cannot see refused 13 in its refusal's words and remedy, the
    /// place carried on the result - never raised out of the step, nor gone on past as if nobody held the main tree. Red where
    /// the reading of who holds raises it (TreeHolders.Read), orient leaves it unread (OrientRunner, TreeHeld.Failed), or drops
    /// the place, ending in a code read off the stop rather than through the one factory that carries it (KnownCauses.PartWayOf.Outcome).
    /// </summary>
    /// <param name="place">Whether the walk cannot see past a place on the way, rather than the disk would not give it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Orient_OverAnEntryWhoseTreeCannotBeKeyed_EndsInThatFailuresCode_AsItsResult(bool place)
    {
        var (harness, repository) = await RepositoryAsync();
        var other = new TempDirectory();
        _made.Add(other);
        var elsewhere = other.Path;
        await using var held = HeldLock.Of(await harness.RunLock.TryAcquireAsync(
            new HarnessLayout(repository.Path, repository.Path),
            new LockRequest { Host = "local", Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token));
        IFileSystem walk = place ? new RunLockTests.WalkUnplaced(harness.FileSystem, elsewhere) : new RunLockTests.WalkFails(harness.FileSystem, elsewhere);
        var runLock = new RunLock(walk, harness.Output, harness.Identity, harness.HostCopyRecord);
        var orient = new OrientRunner(
            harness.ContextLoader, harness.Platform, harness.GitClient, harness.FileSystem, harness.OrchestrationStore, harness.WorktreeService, runLock, new TreeHolders(runLock, harness.Slots, harness.Identity));
        var words = place
            ? KnownCauses.Refusal(Assert.Throws<UntoldPathException>(() => walk.ResolveLinks(elsewhere))).Message.TrimEnd('.')
            : $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding it by "
                + "another spelling cannot be told from none";

        var ended = await orient.RunAsync(Run(OrientStep, repository.Path), Token);

        Assert.False(ended.Passed);
        Assert.Equal(place ? HarnessExit.Refused : HarnessExit.FileFailed, ended.Exit);
        Assert.Equal($"who holds the main tree could not be told: {words}", ended.Error);
        Assert.Equal(place ? elsewhere : null, ended.Untold?.Path);
    }

    /// <summary>A step of a run held in memory alone has no repository to work in: the runner refuses it as the engine's fault.</summary>
    [Fact]
    public async Task AStepOfARunHeldInMemory_IsRefused()
    {
        var harness = new HarnessFactory();
        var run = new FlowStepRun(OrientStep, "orient", 1, FlowValue.Missing, null, null, [], new NoEvents()) { Held = SpeltRun.HeldAmong(OrchestrationKit.Spelt) };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Orient(harness).RunAsync(run, Token));

        Assert.Equal(HarnessExit.InternalError, refused.ExitCode);
        Assert.Equal("'orient' is a orient step of a run held in memory alone, which has no repository for it to work in", refused.Message);
    }

    /// <summary>
    /// A step of a type that only reads, stopped at any of its questions by a git that did not answer or a program the system
    /// had no room to start, ends unmeasured, to be run again: it changed nothing, and says nothing of the work. One of a type
    /// that writes is ended by what its own runner raised, for that alone knows how far it came - and so is any step by a
    /// program that is not there.
    /// </summary>
    [Fact]
    public async Task AStepThatOnlyReads_StoppedByAMachineThatDidNotAnswer_EndsUnmeasured()
    {
        string[] reading = ["orient", "validate-plan", "anchor-balance", "anchor-citations", "class-closure", ReviewDeltaStepRunner.StepType, "ci-read", "ci-wait"];
        var harness = new HarnessFactory();

        Assert.Equal(reading.Order(StringComparer.Ordinal), WorkflowStepTypes.All.Where(type => type.OnlyReads).Select(type => type.Type).Order(StringComparer.Ordinal));

        foreach (var type in FlowStepRunners.Served.Where(type => !FlowStepRunners.ReadsViewAtStart(new WorkflowStep { Name = "s", Type = type })))
        {
            foreach (var stop in new Exception[] { NoRoom.For("git"), DssHarness.Core.Git.GitFailure.Of("git gave no answer") })
            {
                var raised = await RaisedAsync(type, stop);

                if (reading.Contains(type))
                {
                    var unmeasured = Assert.IsType<HarnessException>(raised);
                    Assert.Equal((DssHarness.Core.Execution.LegExit.InputsMoved, true, stop), (unmeasured.ExitCode, unmeasured.NotAnswered, unmeasured.InnerException));
                }
                else
                {
                    Assert.Same(stop, raised);
                }
            }

            var missing = new DssHarness.Core.Processes.ProgramStartException("git", "git is not there");
            Assert.Same(missing, await RaisedAsync(type, missing));
        }

        Task<Exception> RaisedAsync(string type, Exception stop)
            => Assert.ThrowsAnyAsync<Exception>(() => new FlowStepRunners([new Stopped(type, stop)], harness.GraphSyncs)
                .RunAsync(Run(new WorkflowStep { Name = "s", Type = type }, "/repo") with { Place = null }, Token));
    }

    /// <summary>
    /// A step whose runner says where it begins to write is unmeasured where the machine did not answer it before, and ends
    /// by what was raised after - each attempt from its own beginning, whatever one before it wrote.
    /// </summary>
    [Fact]
    public async Task AStepThatSaysWhereItWrites_IsUnmeasuredUntilItDoes()
    {
        var stop = NoRoom.For("git");
        var writing = new Writing(stop);
        var steps = new FlowStepRunners([writing], new HarnessFactory().GraphSyncs);
        var run = Run(new WorkflowStep { Name = "s", Type = writing.Type }, "/repo") with { Place = null };

        writing.Begins = true;
        Assert.Same(stop, await Assert.ThrowsAnyAsync<Exception>(() => steps.RunAsync(run, Token)));
        writing.Begins = false;
        var unmeasured = await Assert.ThrowsAsync<HarnessException>(() => steps.RunAsync(run, Token));
        Assert.Equal((DssHarness.Core.Execution.LegExit.InputsMoved, true, (Exception)stop), (unmeasured.ExitCode, unmeasured.NotAnswered, unmeasured.InnerException!));
    }

    /// <summary>Runs a step that says where it writes, and is stopped there or before.</summary>
    private sealed class Writing(Exception stop) : IFlowStepTypeRunner
    {
        public string Type => "push";

        public bool TellsItsWrite => true;

        public bool Begins { get; set; }

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            if (Begins)
            {
                run.Write.Begins();
            }

            return Task.FromException<FlowStepResult>(stop);
        }
    }

    /// <summary>Runs a step of a type by raising what stopped it.</summary>
    private sealed class Stopped(string type, Exception stop) : IFlowStepTypeRunner
    {
        public string Type => type;

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromException<FlowStepResult>(stop);
    }

    /// <summary>
    /// A check whose read the answer does not decide is never run at the answer: its runner is not asked, on no part of what
    /// it would read, and it finds nothing wrong there, while one the answer decides beside it is asked and what it finds is
    /// handed back. Red where an undecided check is judged on what the run alone read for it.
    /// </summary>
    [Fact]
    public async Task ACheckTheAnswerDoesNotDecide_IsNeverRunAtTheAnswer()
    {
        var harness = new HarnessFactory();
        var judge = new Judge();
        Func<DssHarness.Core.Agents.AgentOutputJudged, Task<IReadOnlyList<string>>>? corrections = null;
        Func<JsonNode, string, bool>? judgedAfter = null;
        var runners = new FlowStepRunners([new Reasoner(run => (corrections, judgedAfter) = (run.AnswerCorrections, run.AnswerJudgedAfter)), judge], harness.GraphSyncs);

        FlowAnswerCheck Check(string name, Func<JsonNode, FlowValue?> items)
            => new(Run(new WorkflowStep { Name = name, Type = "validate-plan" }, "/repo") with { Place = null }, [new FlowAnswerRead("items", (output, unread) => unread.Contains("items") ? null : items(output))]);

        var asked = Run(new WorkflowStep { Name = "plan", Type = "reason" }, "/repo") with
        {
            Place = null,
            AnswerChecks = [Check("undecided", _ => null), Check("decided", output => FlowValue.Of(output["items"]))],
        };

        Assert.True((await runners.RunAsync(asked, Token)).Passed);
        Assert.NotNull(corrections);
        Assert.Equal(["decided is wrong"], await corrections(new(JsonNode.Parse("""{"items":[]}""")!)));
        Assert.Equal(["decided"], judge.Asked);

        // What a check judges of the answer is the members it reads: what is wrong in any other is nobody's after it.
        var given = JsonNode.Parse("""{"items":[],"evidence":[]}""")!;
        Assert.Equal((true, false), (judgedAfter!(given, "items"), judgedAfter(given, "evidence")));

        // Nor by a member of an answer that does not read.
        Assert.Empty(await corrections(new(JsonNode.Parse("""{}""")!) { Unread = new HashSet<string> { "items" } }));
        Assert.Equal(["decided is wrong"], await corrections(new(JsonNode.Parse("""{"items":[]}""")!) { Unread = new HashSet<string> { "scope" } }));

        // Whether an answer turns the idea down is not told by one that does not read whole, so no plan of it is judged.
        Assert.True((await runners.RunAsync(asked with { AnswerTurnsDown = _ => false }, Token)).Passed);
        Assert.Empty(await corrections(new(JsonNode.Parse("""{"items":[]}""")!) { Unread = new HashSet<string> { "scope" } }));
        Assert.Equal(["decided is wrong"], await corrections(new(JsonNode.Parse("""{"items":[]}""")!)));

        // One that turns the idea down is judged by none, whatever it holds.
        Assert.True((await runners.RunAsync(asked with { AnswerTurnsDown = _ => true }, Token)).Passed);
        Assert.False(judgedAfter(given, "items"));
        Assert.True((await runners.RunAsync(asked with { AnswerChecks = [] }, Token)).Passed);
        Assert.Null(judgedAfter);
    }

    /// <summary>Runs a reason step by handing its run to the test.</summary>
    private sealed class Reasoner(Action<FlowStepRun> asked) : IFlowStepTypeRunner
    {
        public string Type => "reason";

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            asked(run);
            return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }
    }

    /// <summary>A check of an answer that finds one thing wrong with each, keeping which it was asked.</summary>
    private sealed class Judge : IFlowStepTypeRunner, IFlowAnswerCheckRunner
    {
        public string Type => "validate-plan";

        /// <summary>The checks asked at an answer, in order.</summary>
        public List<string> Asked { get; } = [];

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        public Task<IReadOnlyList<string>> AnswerProblemsAsync(FlowStepRun check, CancellationToken cancellationToken)
        {
            Asked.Add(check.Step.Name);
            return Task.FromResult<IReadOnlyList<string>>([$"{check.Step.Name} is wrong"]);
        }
    }

    /// <summary>The dispatcher serves each type by its runner and refuses one no runner serves; the tool registers a runner for each type it serves, and none other.</summary>
    [Fact]
    public async Task TheDispatcher_ServesTheTypesItHasRunnersFor_AndRefusesTheRest()
    {
        var (harness, repository) = await RepositoryAsync();
        var runners = new FlowStepRunners([Orient(harness)], harness.GraphSyncs);

        Assert.True((await runners.RunAsync(Run(OrientStep, repository.Path), Token)).Passed);

        var build = await runners.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);
        Assert.Equal(HarnessExit.ToolMissing, build.Exit);
        Assert.StartsWith("no runner serves a step of type 'build' yet", build.Error, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new FlowStepRunners([Orient(harness), Orient(harness)], harness.GraphSyncs));

        using var provider = TestRegistrations.Of(new SessionOptions { Command = "test" }, OperationId.New())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        Assert.Equal(FlowStepRunners.Served, provider.GetServices<IFlowStepTypeRunner>().Select(runner => runner.Type));
        Assert.Contains(
            $"the steps `FlowStepRunners.Served` lists are served - {string.Join(", ", FlowStepRunners.Served.Select(type => $"`{type}`"))} - and a step of any other type fails until its runner lands",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // The README counts them in words and names each.
        var readme = Prose.Document("README.md");
        var served = readme.IndexOf($"{Spelled(FlowStepRunners.Served.Count)} steps are served so far:", StringComparison.Ordinal);

        Assert.True(served >= 0, "the README counts the steps served");
        var listed = readme[served..readme.IndexOf("A check that finds red", served, StringComparison.Ordinal)];
        Assert.All(FlowStepRunners.Served, type => Assert.Contains($"`{type}`", listed, StringComparison.Ordinal));
        Assert.Contains(
            $"else its own ({ReportText.Limit(GhProcess.Limit)} for `gh` and a push, {ReportText.Limit(PublisherCommands.CommitLimit)} for a commit's)",
            readme,
            StringComparison.Ordinal);
        Assert.Equal(GhProcess.Limit, PublisherCommands.PushLimit);
        Assert.IsType<FlowStepRunners>(provider.GetRequiredService<IFlowStepRunner>());
    }

    /// <summary>A count below a hundred as the README writes it at a sentence's start: "Twenty-one".</summary>
    private static string Spelled(int count)
    {
        string[] ones = ["Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"];
        string[] tens = ["Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];
        Assert.InRange(count, 0, 99);
        return count < 20 ? ones[count] : count % 10 == 0 ? tens[(count / 10) - 2] : $"{tens[(count / 10) - 2]}-{ones[count % 10].ToLowerInvariant()}";
    }

    /// <summary>
    /// A reason step's start syncs its view through the dispatcher before its runner is asked - its agent's worktree's, none
    /// for an agent that only reads, whose own tree's view is synced once its runner readied the tree, and none for an agent
    /// the run has no record of - where the run has a graph, each a line of the sync log naming the step's start; a run with
    /// no graph has none made.
    /// </summary>
    [Fact]
    public async Task AReasonStepsStart_SyncsItsView_WhereTheRunHasAGraph()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await kit.CreateReadingAgentAsync("reader");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var runners = new FlowStepRunners([], kit.Harness.GraphSyncs);

        var none = await runners.RunAsync(Reason(kit, "ag"), Token);

        Assert.Equal(HarnessExit.ToolMissing, none.Exit);
        Assert.False(File.Exists(kit.Layout.GraphManifestFile));

        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby hand\n");

        await runners.RunAsync(Reason(kit, "ag"), Token);
        await runners.RunAsync(Reason(kit, "reader"), Token);

        // An agent the run has no record of has no view to sync.
        await runners.RunAsync(Reason(kit, "nobody"), Token);

        var lines = File.ReadAllLines(kit.Layout.GraphSyncFile).Select(line => JsonNode.Parse(line)!).Select(line => ((string?)line["view"], (string?)line["why"]));

        Assert.Equal([("base", "test"), ("ag", "think:start")], lines);
        Assert.Contains("b.txt", kit.Harness.OrchestrationStore.ReadGraphView(kit.Layout, "ag")!.Files.Keys);

        // The reader's start synced nothing - the base among it, which is not the tree it reads: the person's edit of the
        // main checkout is in no record yet.
        Assert.Equal(
            (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD:a.txt"], Token)).StandardOutput.Trim(),
            kit.Harness.OrchestrationStore.ReadGraphManifest(kit.Layout)!.Files["a.txt"].Blob);
        Assert.False(File.Exists(kit.Layout.GraphViewFile("reader")));
    }

    /// <summary>
    /// A reason step whose agent only reads is synced nothing at its start - its tree stands as the agent's last step left
    /// it until the step's runner brings it to the main checkout's HEAD, or to the commit the step names - and its own
    /// tree's view once the tree is readied there, a line of the sync log naming the agent, whether its step names a commit
    /// or not; never the base, which its tree is not. A step of another type that works as the reader is synced the base
    /// at its start, for no runner of its readies the tree. Red with a reader whose step names no commit served the base.
    /// </summary>
    [Fact]
    public async Task AReadersOwnTreesView_IsSyncedOnlyOnceItsTreeIsReadied_WhetherItsStepNamesACommitOrNot()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("reader");
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var plain = Reason(kit, "reader");
        var atCommit = plain with { Step = plain.Step with { Commit = start } };
        var syncs = kit.Harness.GraphSyncs;

        IReadOnlyList<(string?, string?)> Lines()
            => [.. File.ReadAllLines(kit.Layout.GraphSyncFile).Select(line => JsonNode.Parse(line)!).Select(line => ((string?)line["view"], (string?)line["why"]))];

        await syncs.AtStartAsync(plain, Token);
        await syncs.AtStartAsync(atCommit, Token);

        Assert.Equal([("base", "test")], Lines());
        Assert.False(File.Exists(kit.Layout.GraphViewFile("reader")));

        await syncs.ReadiedAsync(plain, "reader", Token);

        Assert.Equal([("base", "test"), ("reader", "think:start")], Lines());
        Assert.True(File.Exists(kit.Layout.GraphViewFile("reader")));
        PathAssert.Same(kit.Record("reader").WorktreePath(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main))!, kit.Harness.OrchestrationStore.ReadGraphView(kit.Layout, "reader")!.Tree);

        await syncs.ReadiedAsync(atCommit, "reader", Token);

        Assert.Equal([("base", "test"), ("reader", "think:start"), ("reader", "think:start")], Lines());

        // A closure check working as the reader readies no tree: its start syncs the base.
        await syncs.AtStartAsync(plain with { Step = new WorkflowStep { Name = "close", Type = "class-closure" }, Instance = "close" }, Token);

        Assert.Equal([("base", "test"), ("reader", "think:start"), ("reader", "think:start"), ("base", "close:start")], Lines());
    }

    /// <summary>
    /// A sync the engine makes of its own that fails never fails its step: it is a line of the sync log saying why, and a
    /// warning, each saying what failed alone, never that nothing was changed - and where the run has no graph, none is tried.
    /// </summary>
    [Fact]
    public async Task AnEngineSyncThatFails_IsSaid_AndItsStepGoesOn()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var graph = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        var output = Substitute.For<IHarnessOutput>();
        graph.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(new HarnessException(HarnessExit.ToolMissing, "git did not answer. Nothing was changed.") { Cause = "git did not answer." }));
        var syncs = new FlowGraphSyncs(graph, kit.Harness.OrchestrationStore, new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);

        await syncs.AtStartAsync(Reason(kit, null), Token);

        _ = await graph.DidNotReceive().SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>());

        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        await syncs.AtStartAsync(Reason(kit, null).ByKey(), Token);

        var line = JsonNode.Parse(File.ReadLines(kit.Layout.GraphSyncFile).Last())!;

        // The log and the warning name the step the sync was made for by its spelling, though the run holds it by its key.
        Assert.Equal(("base", "think:start", "git did not answer."), ((string?)line["view"], (string?)line["why"], (string?)line["failed"]));
        Assert.Empty(line["owed"]!.AsArray());
        output.Received(1).Warn("reason", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (think:start): git did not answer. The step goes on; the next sync of that view brings it up to date.{EveryTestInDoubt}");
    }

    /// <summary>
    /// A sync of an agent's view whose worktree is reached through a link - one put at the tree's own name during the run -
    /// reads nothing of the tree: it is a line of the sync log saying why, naming the link, and a warning that the view was
    /// not synced, its step going on; no view of the agent is made, and what the link leads to is as it was. Red where the
    /// sync reads the tree past the link, or ends its step.
    /// </summary>
    [Fact]
    public async Task ASyncOfAViewWhoseTreeIsReachedThroughALink_SaysItWasNotRead_AndItsStepGoesOn()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        var output = Substitute.For<IHarnessOutput>();
        var syncs = new FlowGraphSyncs(kit.Harness.CodebaseGraph, kit.Harness.OrchestrationStore, new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);
        var target = elsewhere.Combine("tree");
        Directory.Move(worktree, target);
        var work = Path.Combine(target, "work.txt");
        File.WriteAllText(work, "a week of work\n");
        TestLinks.DirectoryLink(worktree, target);
        var link = $"No step works in or reads the worktree of agent 'ag' of '{OrchestrationKit.Orchestrator}', '{worktree}': it is a link to "
            + $"'{kit.Harness.FileSystem.ResolveLinks(worktree)}', and a worktree is never reached through one.";

        await syncs.AtStartAsync(Reason(kit, "ag"), Token);

        var line = JsonNode.Parse(File.ReadLines(kit.Layout.GraphSyncFile).Last())!;

        Assert.Equal(("ag", "think:start", link), ((string?)line["view"], (string?)line["why"], (string?)line["failed"]));
        Assert.Empty(line["owed"]!.AsArray());
        output.Received(1).Warn("reason", $"the codebase graph's view 'ag' of run '{OrchestrationKit.Orchestrator}' was not synced (think:start): {link} The step goes on; the next sync of that view brings it up to date.{EveryTestInDoubt}");
        Assert.False(File.Exists(kit.Layout.GraphViewFile("ag")));
        Assert.Equal("a week of work\n", File.ReadAllText(work));
        TestLinks.RemoveDirectoryLink(worktree);
    }

    /// <summary>
    /// Whatever fails in a sync the engine makes of its own but a stop - a defect of the graph's as much as git - is said
    /// and never fails its step, a stop stops it, and memory that ran out ends it, for no step goes on after that; a reason step whose repository does not read where it starts, or where
    /// its reader's tree is readied, is said with no line - so no answer holds in doubt what the view owes, as it says - its
    /// step left to find that out as its runner does.
    /// </summary>
    [Fact]
    public async Task AnEngineSyncThatFailsAnyWayButAStop_IsSaid_AndAStopStopsIt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var graph = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        var output = Substitute.For<IHarnessOutput>();
        var syncs = new FlowGraphSyncs(graph, kit.Harness.OrchestrationStore, new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        graph.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(new InvalidOperationException("a defect of the graph's.")));

        await syncs.AtStartAsync(Reason(kit, null), Token);

        output.Received(1).Warn("reason", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (think:start): a defect of the graph's. The step goes on; the next sync of that view brings it up to date.{EveryTestInDoubt}");

        graph.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(new OperationCanceledException(new CancellationToken(canceled: true))));

        await Assert.ThrowsAsync<OperationCanceledException>(() => syncs.AtStartAsync(Reason(kit, null), Token));

        graph.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(new OutOfMemoryException()));

        await Assert.ThrowsAsync<OutOfMemoryException>(() => syncs.AtStartAsync(Reason(kit, null), Token));

        var lines = File.ReadAllLines(kit.Layout.GraphSyncFile).Length;
        var nowhere = Reason(kit, null) with { Place = new FlowRunPlace(Path.Combine(temp.Path, "gone"), OrchestrationKit.Orchestrator, null, Flow) };

        await syncs.AtStartAsync(nowhere, Token);
        await syncs.ReadiedAsync(nowhere, "reader", Token);

        foreach (var view in new[] { "base", "reader" })
        {
            output.Received(1).Warn("reason", Arg.Is<string>(text => text.StartsWith($"the codebase graph's view '{view}' of run '{OrchestrationKit.Orchestrator}' was not synced (think:start): ", StringComparison.Ordinal)
                && text.EndsWith("The step goes on; the next sync of that view brings it up to date. No line of the graph's sync log says what it owes, so no answer of the tests changes affect takes that as changed.", StringComparison.Ordinal)
                && !text.Contains("a defect", StringComparison.Ordinal)));
        }

        Assert.Equal(lines, File.ReadAllLines(kit.Layout.GraphSyncFile).Length);
    }

    /// <summary>
    /// A sync of a view the engine makes of its own that fails leaves the view owing what it was to take, as a sync after an
    /// agent's write that fails does: its whole tree for a whole sync - at a step's start, of a reader's readied tree, of a
    /// worktree a refresh or a rebase moved - and the files a check was given; so every answer of the tests changes affect
    /// over that view holds them in doubt until a sync of it takes them, the whole tree only a whole one. Red with a failed
    /// step-start sync owing nothing.
    /// </summary>
    [Fact]
    public async Task AnEngineSyncOfAViewThatFails_LeavesItOwingWhatItWasToTake_UntilAWholeSyncGoesThrough()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await kit.CreateAgentAsync("ag");
        await kit.CreateReadingAgentAsync("reader");
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        await kit.Harness.GraphSyncs.AtStartAsync(Reason(kit, "ag"), Token);
        var failure = new HarnessException(HarnessExit.ToolMissing, "git did not answer.");
        var graph = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        graph.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(failure));
        graph.CheckAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphChecked>(failure));
        var output = Substitute.For<IHarnessOutput>();
        var syncs = new FlowGraphSyncs(graph, kit.Harness.OrchestrationStore, new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var place = new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow);
        DssHarness.Core.Codebase.CodeGraphOwed[] whole = [new(null, "git did not answer.")];

        IReadOnlyList<DssHarness.Core.Codebase.CodeGraphOwed> Owed(string view)
            => DssHarness.Core.Codebase.CodeGraphSyncLine.OwedOf(kit.Harness.OrchestrationStore.ReadGraphSyncs(kit.Layout), view);

        await syncs.AtStartAsync(Reason(kit, null), Token);

        Assert.Equal(whole, Owed("base"));
        output.Received(1).Warn("reason", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (think:start): git did not answer. The step goes on; the next sync of that view brings it up to date.{EveryTestInDoubt}");

        // A whole sync of the view that goes through takes every place it owed.
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);

        Assert.Empty(Owed("base"));

        _ = await syncs.DeclarationsAsync(Reason(kit, null), place, context, ["a.txt"], Token);
        await syncs.ReadiedAsync(Reason(kit, "reader"), "reader", Token);
        await syncs.AfterMoveAsync(Reason(kit, "ag"), place, context, "ag", Token);

        Assert.Equal([new DssHarness.Core.Codebase.CodeGraphOwed("a.txt", "git did not answer.")], Owed("base"));
        Assert.Equal(whole, Owed("reader"));
        Assert.Equal(whole, Owed("ag"));
        output.Received(1).Warn("reason", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (think:reason): git did not answer. The step goes on; its red legs' places are said with no declaration, and the next check of that view asks again. Every answer of the tests changes affect over it takes each place it was to take as changed until a sync of it takes that place - by its path, or whole - or a check of it looks at the file there.");
    }

    /// <summary>What the warning of a failed whole sync of a view says is held in doubt meanwhile.</summary>
    private const string EveryTestInDoubt = " Until a whole sync of it goes through, every answer of the tests changes affect over it runs every test.";

    /// <summary>A reason step <c>think</c> of the kit's run, working in <paramref name="worksIn"/>.</summary>
    private static FlowStepRun Reason(OrchestrationKit kit, string? worksIn)
        => new(
            new WorkflowStep { Name = "think", Type = "reason" },
            "think",
            1,
            FlowValue.Missing,
            null,
            null,
            [],
            new NoEvents(),
            Place: new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow),
            Read: new Dictionary<string, FlowValue>(),
            WorksIn: worksIn)
        {
            Held = SpeltRun.HeldOf(new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow)),
        };

    /// <summary>A whole sync of the base of the kit's run.</summary>
    private static DssHarness.Core.Codebase.CodebaseGraphSync GraphRequest(OrchestrationKit kit)
        => new(new HarnessLayout(kit.Main, kit.Main), kit.Layout, DssHarness.Core.Codebase.CodebaseGraphShape.Default, OrchestrationKit.Settings.Root, Rebuild: false, "test");

    private static PlanValidator Validator(HarnessFactory harness) => new(harness.FileSystem, harness.PathBudget, harness.Platform, harness.GitClient, harness.Output);

    /// <summary>A work item that owns, reuses and creates as it should.</summary>
    private static JsonObject Item(string name, string owned = "src/one/**", string? reuses = "file.txt")
        => new()
        {
            ["name"] = name,
            ["title"] = "t",
            ["ownedPaths"] = new JsonArray(owned),
            ["forbiddenPaths"] = new JsonArray("src/shared/**"),
            ["reuses"] = reuses is null ? new JsonArray() : new JsonArray(new JsonObject { ["path"] = reuses, ["what"] = "it" }),
            ["creates"] = new JsonArray(),
            ["replaces"] = new JsonArray(),
            ["tests"] = new JsonArray("OneTests"),
            ["noTests"] = "",
            ["classes"] = new JsonArray(),
            ["noClass"] = "the item decides nothing: it carries a document",
        };

    private static async Task<IReadOnlyList<string>> CheckAsync(HarnessFactory harness, TempDirectory repository, params JsonNode?[] items)
    {
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);

        return Validator(harness).Check(items, context, "r1", Flow, await harness.StartTreeAsync(repository.Path, Token), await Validator(harness).ReservesAsync(context, Token));
    }

    /// <summary>A plan whose items each own their own paths, reuse what is there and name what they create passes.</summary>
    [Fact]
    public async Task ASoundPlan_Passes()
    {
        var (harness, repository) = await RepositoryAsync();
        var creates = Item("two", "src/two/**", reuses: null);
        creates["creates"] = new JsonArray(new JsonObject { ["what"] = "a parser", ["why"] = "none parses it", ["searched"] = "src/" });

        Assert.Empty(await CheckAsync(harness, repository, Item("one"), creates));
    }

    /// <summary>
    /// A plan holds as many work items as the work needs: thirty, each owning its own paths, pass the check, for no count of
    /// items is refused - each is sized to one builder's cycle by the plan, and a round runs them in waves of the run's open
    /// agents.
    /// </summary>
    [Fact]
    public async Task AThirtyItemPlan_PassesTheCheck()
    {
        var (harness, repository) = await RepositoryAsync();

        Assert.Empty(await CheckAsync(harness, repository, [.. Enumerable.Range(1, 30).Select(at => (JsonNode?)Item($"item-{at}", $"src/{at}/**"))]));
    }

    /// <summary>Each check of a list, worded once: none, the wrong shape, a name, a name twice, a path owned twice, a forbidden path owned, the lists.</summary>
    [Fact]
    public async Task EachBreachOfAPlan_IsAProblem()
    {
        var (harness, repository) = await RepositoryAsync();

        Assert.Equal([PlanValidator.NoItems], await CheckAsync(harness, repository));

        var shapeless = Item("shapeless");
        shapeless.Remove("reuses");
        shapeless["forbiddenPaths"] = "src";
        Assert.Equal(
            [
                "work item 1 is of the wrong shape: it is no object, and a work item is one, with its name, the paths it owns and must not touch, and what it reuses, creates and replaces",
                "work item 2 is of the wrong shape: it has no name, and a work item is known by its name",
                "work item 'shapeless' is of the wrong shape: forbiddenPaths, reuses are not there as lists, and each is part of what a work item is",
            ],
            await CheckAsync(harness, repository, JsonValue.Create("item"), new JsonObject { ["name"] = " " }, shapeless));

        Assert.Equal(
            [
                "work item 'Bad--Name' is not named in lowercase letters, digits and single hyphens, as a work item is",
                "2 work items are named 'twice', and a work item is known by its name: name each once",
                "work items 'twice' and 'twice' both own what 'src/one/**' and 'src/one/**' match: no file is written by two items, so give it to one",
            ],
            await CheckAsync(harness, repository, Item("Bad--Name", "src/x/**"), Item("twice"), Item("twice")));

        var greedy = Item("greedy", "src/**");
        Assert.Equal(
            [
                "work items 'greedy' and 'one' both own what 'src/**' and 'src/one/**' match: no file is written by two items, so give it to one",
                "work item 'greedy' owns 'src/**' and must not touch 'src/shared/**', which match the same paths: an item's forbidden paths are kept by the paths it owns",
            ],
            await CheckAsync(harness, repository, greedy, Item("one")));

        var lists = Item("lists", reuses: "missing/file.cs");
        lists["replaces"] = new JsonArray(new JsonObject { ["path"] = "../outside", ["what"] = "x" }, "x");
        lists["creates"] = new JsonArray(new JsonObject { ["what"] = "a cache", ["why"] = "" });
        lists["ownedPaths"] = new JsonArray("/", "src/lists/**");
        var empty = Item("empty", "src/empty/**", reuses: null);
        empty["ownedPaths"] = new JsonArray();
        var problems = await CheckAsync(harness, repository, lists, empty);

        Assert.Equal(
            [
                "work item 'lists' owns '/', which is empty",
                "work item 'empty' owns no path, and an item writes only the paths it owns: name them",
                "work item 'lists' reuses 'missing/file.cs', which is not in the main tree: a plan builds on what is there",
                problems[3],
                "work item 'lists''s replaces entry 2 names no path",
                "work item 'lists' creates 'a cache' and does not say why nothing there serves or where it looked: what is made from nothing says why, and where it searched first",
                "work item 'empty' names nothing it reuses, creates or replaces: say what it builds on, or what it adds where nothing there serves",
            ],
            problems);
        Assert.Contains("../outside", problems[3], StringComparison.Ordinal);
    }

    /// <summary>The path budget of the worktree an item would get counts the deepest file it owns: one past the limit is a problem of the plan.</summary>
    [Fact]
    public async Task AnItemWhoseFilesPassThePathBudget_IsAProblem()
    {
        var (harness, repository) = await RepositoryAsync(new HarnessConfig { Worktrees = new WorktreeSettings { PathLimit = 400 } });
        var deep = string.Join('/', Enumerable.Repeat("deeper", 50));

        Assert.Empty(await CheckAsync(harness, repository, Item("shallow", "src/a.cs")));

        var problem = Assert.Single(await CheckAsync(harness, repository, Item("deep", $"src/{deep}/**")));
        Assert.StartsWith("work item 'deep' would work in paths too long for this machine - the deepest of its agents' worktrees with the copies and workers its leg steps keep inside it, and the deepest file it owns: ", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// The path budget of an item's worktree counts the copies its run's leg steps keep inside it, each holding the
    /// item's deepest file as the tree does: a file the tree has room for, and a copy has room for with its build, can
    /// still pass the limit inside the copy.
    /// </summary>
    [Fact]
    public async Task AnItemsPathBudget_CountsItsFileInsideEachCopy()
    {
        var platform = new HostPlatform();
        var (harness, repository) = await RepositoryAsync(new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Toolchain = "gcc", LocalCopy = true } },
            // A limit of its own, so every system measures the path: one with no limit of its own reckons none.
            Worktrees = new WorktreeSettings { PathBudgetReserve = 100, PathLimit = 100_000 },
        });
        var built = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: build
                type: build
                in: make
            """);
        var deep = string.Join('/', Enumerable.Repeat("deeper", 30));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var reserves = TestReserves.Of(context.Config.Worktrees);
        var written = $"src/{deep}".Length;
        var inCopy = FlowRunPaths.AtStart(harness.PathBudget, context, "r1", built, platform.PlatformKey, reserves, written)!.Result.RequiredLength;
        var limited = context with { Config = new HarnessConfig { BuildConfigs = context.Config.BuildConfigs, Legs = context.Config.Legs, Worktrees = new WorktreeSettings { PathLimit = inCopy, PathBudgetReserve = 100 } } };

        Assert.True(FlowRunPaths.AtStart(harness.PathBudget, limited, "r1", built, platform.PlatformKey, reserves)!.Result.IsWithinBudget, "the copy and its build alone fit");
        var tree = await harness.StartTreeAsync(repository.Path, Token);
        Assert.Empty(Validator(harness).Check([Item("deep", $"src/{deep}/**")], limited, "r1", Flow, tree, reserves));
        Assert.Empty(Validator(harness).Check([Item("shallow", "src/a/**")], limited, "r1", built, tree, reserves));

        var problem = Assert.Single(Validator(harness).Check([Item("deep", $"src/{deep}/**")], limited, "r1", built, tree, reserves));
        Assert.StartsWith("work item 'deep' would work in paths too long for this machine - ", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// The plan check answers ok, the problems, the items and the tests they name that are there already, never a failure; given the pieces of an update it checks
    /// them with the items, each breach a problem of the plan in the output - and where it opens a round, its output
    /// items is its own and what updates owe it, as one list.
    /// </summary>
    [Fact]
    public async Task ThePlanCheck_AnswersAnOutput_AndChecksThePiecesOfAnUpdate()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };
        var items = FlowValue.Of(new JsonArray(Item("one"), Item("one")));

        var checkedPlan = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = items, ["scope"] = FlowValue.Of(new JsonArray()) }), Token);

        Assert.True(checkedPlan.Passed);
        Assert.False((bool)checkedPlan.Output!["ok"]!);
        Assert.Equal(2, checkedPlan.Output["problems"]!.AsArray().Count);
        Assert.Equal(items.ToNode()!.ToJsonString(), checkedPlan.Output["items"]!.ToJsonString());

        // Beside the items, the test units they name that are there before any is built.
        Assert.Equal(["OneTests"], checkedPlan.Output["existingTests"]!.AsArray().Select(unit => unit!.GetValue<string>()));

        var updated = new JsonArray(Item("one"), Item("two", "src/two/**"));
        var pieces = FlowValue.Of(new JsonArray(Piece("added", Item("two", "src/two/**"))));

        var noUpdate = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = items, ["scope"] = FlowValue.Missing }), Token);
        Assert.True(noUpdate.Passed, noUpdate.Error);

        var anUpdate = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(updated),
            ["scope"] = pieces,
            ["known"] = FlowValue.Of(new JsonArray("one")),
        }), Token);

        Assert.True(anUpdate.Passed, anUpdate.Error);
        Assert.True((bool)anUpdate.Output!["ok"]!, string.Join("; ", anUpdate.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())));

        var notPieces = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = items, ["scope"] = FlowValue.Of("added") }).ByKey(), Token);
        Assert.Equal(HarnessExit.ConfigInvalid, notPieces.Exit);
        Assert.Equal("'check' is given the pieces of a plan update its scope yields, and it yields no list", notPieces.Error);

        var notAList = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of("one") }).ByKey(), Token);
        Assert.Equal(HarnessExit.ConfigInvalid, notAList.Exit);
        Assert.Equal("'check' checks the work items its items yields, and it yields no list", notAList.Error);
    }

    /// <summary>
    /// What the plan check finds of a reason step's answer at the answer itself is what its own run finds of the same read,
    /// by the one check both make: two items of one name, an item that must not touch what it owns, an issue owed the next
    /// round that no item settles, a piece that is no item of the plan - each problem word for word. An answer that gives no
    /// item, and one whose items are no list, hold nothing at the answer: whether no item is a problem, and what a list that
    /// is none is, are the check's own moment's to say.
    /// </summary>
    [Fact]
    public async Task AnAnswerReadAhead_IsHeldToTheOneCheckThePlanCheckMakes()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };
        var forbidding = Item("two", "src/two/**");
        forbidding["forbiddenPaths"] = new JsonArray("src/two/*.cs");

        foreach (var read in new[]
        {
            new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray(Item("one"), Item("one"))) },
            new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray(Item("one"), forbidding)) },
            new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("one"))),
                ["settleable"] = FlowValue.Of(new JsonArray("nx-1")),
                ["next"] = FlowValue.Of(new JsonArray(new JsonObject { ["id"] = "nx-1", ["title"] = "the parser drops a field" })),
            },
            new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("one"))),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("added", Item("two", "src/two/**")))),
                ["known"] = FlowValue.Of(new JsonArray("one")),
            },
        })
        {
            var ran = await runner.RunAsync(Run(step, repository.Path, read), Token);
            List<string> found = [.. ran.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];

            Assert.NotEmpty(found);
            Assert.Equal(found, await runner.AnswerProblemsAsync(Run(step, repository.Path, read), Token));
        }

        var none = new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray()) };

        Assert.Equal([PlanValidator.NoItems], (await runner.RunAsync(Run(step, repository.Path, none), Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()));
        Assert.Empty(await runner.AnswerProblemsAsync(Run(step, repository.Path, none), Token));
        Assert.Empty(await runner.AnswerProblemsAsync(Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of("one") }), Token));

        // The architecture names the owners of the judgement at the answer: the types that judge one, what the engine
        // builds of each, and the one judgement each check's run makes.
        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var owner in new[]
        {
            "FlowCoordinator.AnswerChecksOf",
            "FlowStepRunners.CorrectionsOf",
            $"{nameof(WorkflowStepTypes)}.{nameof(WorkflowStepTypes.StepType)}.{nameof(WorkflowStepTypes.StepType.JudgesAnswer)}",
            $"{nameof(FlowAnswerCheck)}.{nameof(FlowAnswerCheck.ReadOf)}",
            $"{nameof(PlanCheckRunner)}.{nameof(PlanCheckRunner.AnswerProblemsAsync)}",
            $"{nameof(ClassClosureStepRunner)}.{nameof(ClassClosureStepRunner.AnswerProblemsAsync)}",
            $"{nameof(ShardFormStepRunner)}.{nameof(ShardFormStepRunner.AnswerProblemsAsync)}",
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A later round's plan update, self-audit or diagnosis is written beside a main tree that holds what earlier rounds
    /// folded, and read against the run's start tree: an item owning a directory the first round made, written with no
    /// trailing separator, names that one path there - its builder's every write beneath it would be refused. The check
    /// refuses it at the answer itself, within the step that gives it (<see cref="PlanCheckRunner.AnswerProblemsAsync"/>,
    /// which the engine hands that step), as at its own moment, saying to write it ending in a separator - never left to
    /// the builder; so written, it passes.
    /// </summary>
    [Fact]
    public async Task ALaterRoundsItemOwningADirectoryAnEarlierRoundMade_IsRefusedByTheCheck_WithinTheStepThatGivesIt()
    {
        var (harness, repository) = await RepositoryAsync();
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);

        // The first round's fold made src/feature in the main tree.
        repository.WriteFile("src/feature/made.cs", "made by the first round\n");
        await harness.CommitAllAsync(repository.Path, "the first round", Token);

        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };
        var owning = Item("two", "src/feature");
        var read = new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray(owning.DeepClone())) };
        var check = Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } };
        string[] refused =
        [
            "work item 'two' owns 'src/feature', which names nothing beneath it: 'src/feature' names a file of the run's start tree, which the run's lists of paths are read against, and a directory of the main tree: write it 'src/feature/'",
        ];

        Assert.Equal(refused, await runner.AnswerProblemsAsync(check, Token));
        Assert.Equal(refused, (await runner.RunAsync(check, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()));

        owning["ownedPaths"] = new JsonArray("src/feature/");
        var written = check with { Read = new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray(owning.DeepClone())) } };

        Assert.Empty(await runner.AnswerProblemsAsync(written, Token));
        Assert.True((bool)(await runner.RunAsync(written, Token)).Output!["ok"]!);
    }

    /// <summary>
    /// A plan update's check passes over, where it reads the main tree as it now is, every item an opened round of the run
    /// holds that no added or changed piece places: it was checked as its round opened, and what a fold has made of the
    /// tree since - a directory under an entry another item keeps off, a path it reuses, a class's site, taken away by the
    /// item that replaced it - is no breach of it, in the round the update joins or, carried from an earlier round, in the
    /// plan's own list, so the update passes, as one that answers no piece does; a changed piece's item is held to the tree
    /// as it is, and refused for the path it reuses that is gone, and for nothing else - its forbidden entry naming the new
    /// directory is no problem. A plan's first check, before any round, holds every item to the tree as it is.
    /// </summary>
    [Fact]
    public async Task AnUpdatesCheck_HoldsToTheMainTreeAsItNowIs_OnlyTheItemsItsPiecesAddOrChange()
    {
        var (harness, repository) = await RepositoryAsync();
        repository.WriteFile("src/old.cs", "replaced by the first round\n");
        await harness.CommitAllAsync(repository.Path, "the start", Token);
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items", Scope = "plan.scope" };

        // The round's items: one replaces src/old.cs - the one site of a class whose home it makes under src/feature - and
        // makes src/feature; the other reuses that file and keeps off that directory.
        var replacing = Item("a", "src/feature/");
        replacing["ownedPaths"] = new JsonArray("src/feature/", "src/old.cs");
        replacing["replaces"] = new JsonArray(new JsonObject { ["path"] = "src/old.cs", ["what"] = "the old parser" });
        replacing["noClass"] = "";
        replacing["classes"] = new JsonArray(new JsonObject
        {
            ["id"] = "C1",
            ["invariant"] = "The parser decides each field once",
            ["home"] = new JsonObject { ["path"] = "src/feature/parser.cs", ["symbol"] = "Parse", ["exists"] = false },
            ["sites"] = new JsonArray(new JsonObject { ["path"] = "src/old.cs", ["symbol"] = "Parse", ["decides"] = "it parses", ["then"] = "deleted" }),
            ["searches"] = new JsonArray(new JsonObject { ["data"] = "Parse", ["via"] = "text", ["query"] = "Parse(", ["hits"] = 1 }),
            ["universe"] = Universes.Of(("kinds", ["one", "two"])),
            ["action"] = "consolidate",
            ["notCovered"] = "",
        });
        var keeping = Item("b", "src/two/**", reuses: "src/old.cs");
        keeping["forbiddenPaths"] = new JsonArray("src/feature");
        var round = new JsonArray(replacing.DeepClone(), keeping.DeepClone());

        // The check is handed the round the update joins and the names the work-item group's instances carry - each an
        // item of an opened round, none owed to be built again - where the run has them; a plan's first check is handed
        // neither.
        async Task<IReadOnlyList<string>> ProblemsAsync(JsonArray items, JsonArray pieces, JsonArray? joins, params string[] opened)
        {
            var read = new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(items.DeepClone()),
                ["scope"] = FlowValue.Of(pieces.DeepClone()),
                ["known"] = FlowValue.Of(new JsonArray("a", "b")),
                ["carried"] = FlowValue.Of(new JsonArray([.. opened.Select(name => (JsonNode?)name)])),
                ["opened"] = FlowValue.Of(new JsonArray([.. opened.Select(name => (JsonNode?)name)])),
            };

            if (joins is not null)
            {
                read["round"] = FlowValue.Of(joins.DeepClone());
            }

            var result = await runner.RunAsync(Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } }, Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        // As the round opened, both were sound.
        Assert.Empty(await ProblemsAsync(round, [], joins: null));

        // The first item's fold made src/feature and took src/old.cs away.
        repository.WriteFile("src/feature/made.cs", "made by the first round\n");
        File.Delete(repository.Combine("src/old.cs"));
        await harness.CommitAllAsync(repository.Path, "the first round", Token);

        var added = Item("c", "src/three/**");
        var withAdded = new JsonArray(replacing.DeepClone(), keeping.DeepClone(), added.DeepClone());
        Assert.Empty(await ProblemsAsync(withAdded, [Piece("added", (JsonObject)added.DeepClone())], round, "a", "b"));
        Assert.Empty(await ProblemsAsync(round, [], round, "a", "b"));

        // An earlier round's item the plan's list keeps, carried by an instance of the group and in no round the update
        // joins, is passed over too.
        Assert.Empty(await ProblemsAsync(withAdded, [Piece("added", (JsonObject)added.DeepClone())], [keeping.DeepClone()], "a", "b"));

        // Changed, the item is checked against the tree as it now is: the path it reuses is gone.
        Assert.Equal(
            ["work item 'b' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there"],
            await ProblemsAsync(round, [Piece("changed", (JsonObject)keeping.DeepClone())], round, "a", "b"));

        // A plan's first check, before any round, holds every item to the tree as it is.
        Assert.Equal(
            [
                "work item 'a' replaces 'src/old.cs', which is not in the main tree: a plan builds on what is there",
                "work item 'a''s C1 has its site at 'src/old.cs', which is not in the main tree: the sites are the places that decide today",
                "work item 'b' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there",
            ],
            await ProblemsAsync(round, [], joins: null));
    }

    /// <summary>
    /// A diagnosis whose items leave out what the recovery is there to mend - a red test, or a leg whose build failed - is told so as it answers and as it is checked: each is
    /// named in the mends of one item, by itself, by its unit or by its leg for all that was red there. Red where such a diagnosis is taken, for no remedy's tests would show the failure gone.
    /// </summary>
    /// <param name="mends">What the one item names.</param>
    /// <param name="problems">How many problems are found.</param>
    /// <param name="several">Whether it has a second item: one alone is held to all, and need name nothing.</param>
    [Theory]
    [InlineData("", 2)]
    [InlineData("Cart.Adds", 2)]
    [InlineData("Cart", 1)]
    [InlineData("Cart mac", 0)]
    [InlineData("linux mac", 0)]
    [InlineData("", 0, false)]
    [InlineData("Cart.Adds", 0, false)]
    public async Task ADiagnosisThatLeavesOutWhatItIsToMend_IsToldSo(string mends, int problems, bool several = true)
    {
        var (harness, repository) = await RepositoryAsync();
        await harness.CommitAllAsync(repository.Path, "the start", Token);
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "remedy-check", Type = "validate-plan", Items = "diagnose.items" };
        var item = Item("a", "src/feature/**");
        item["mends"] = new JsonArray([.. mends.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => (JsonNode)name)]);
        var read = new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(several ? new JsonArray(item, Item("b", "src/two/**")) : new JsonArray(item)),
            ["mend"] = FlowValue.Of(new JsonArray(new FlowRedToMend("linux", "Cart.Adds", "Cart").Value(), new FlowRedToMend("linux", "Cart.Rounds", "Cart").Value(), new FlowRedToMend("mac", null, null, Build: true).Value())),
        };

        var told = await runner.AnswerProblemsAsync(Run(step, repository.Path, read), Token);
        var found = (await runner.RunAsync(Run(step, repository.Path, read), Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>());

        Assert.Equal(problems, told.Count(problem => problem.StartsWith("no item's mends names", StringComparison.Ordinal)));
        Assert.Equal(told, found);
    }

    /// <summary>
    /// The round a plan update raised by the check that opens it joins has not opened: its list is the one that check was
    /// opening it with, which no instance carries and which that check has just found wanting against the main tree as it
    /// now is - an item the self-audit wrote, owning a directory the round before made with no trailing separator and
    /// reusing a file it took away, and the work an update owes the round, changed under a name an earlier round
    /// carries. The update's check holds every one of them to the tree, so pieces that leave them alone are refused at
    /// once - never passed, to be found wanting again by the check they were to satisfy - while it passes over the items an
    /// opened round holds, which the engine hands it by name apart from the names the group carries: what a fold has
    /// made of the tree since is no breach of them, in the plan's own list and in the live round a later update joins.
    /// </summary>
    [Fact]
    public async Task AnUpdateRaisedByTheCheckThatOpensARound_HoldsThatRoundsItemsToTheMainTree_AndPassesOverAnOpenedRoundsItems()
    {
        var (harness, repository) = await RepositoryAsync();
        repository.WriteFile("src/old.cs", "replaced by the first round\n");
        await harness.CommitAllAsync(repository.Path, "the start", Token);
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items", Scope = "plan.scope" };

        // The first round's items: one replaces src/old.cs and makes src/feature; the other reuses that file.
        var replacing = Item("a", "src/feature/");
        replacing["ownedPaths"] = new JsonArray("src/feature/", "src/old.cs");
        replacing["replaces"] = new JsonArray(new JsonObject { ["path"] = "src/old.cs", ["what"] = "the old parser" });
        var keeping = Item("b", "src/two/**", reuses: "src/old.cs");

        // The first item's fold made src/feature and took src/old.cs away.
        repository.WriteFile("src/feature/made.cs", "made by the first round\n");
        File.Delete(repository.Combine("src/old.cs"));
        await harness.CommitAllAsync(repository.Path, "the first round", Token);

        // The second round's own item, as the self-audit wrote it, and the first round's 'b' as an update owes it again.
        var audited = Item("x", "src/feature", reuses: "src/old.cs");
        var owedAgain = Item("b", "src/two/**", reuses: "src/old.cs");
        owedAgain["title"] = "b, done again";
        var added = Item("y", "src/y/**");

        async Task<IReadOnlyList<string>> ProblemsAsync(JsonArray items, JsonArray joins, string[] carried, string[] opened)
        {
            var read = new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(items.DeepClone()),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("added", (JsonObject)added.DeepClone()))),
                ["round"] = FlowValue.Of(joins.DeepClone()),
                ["known"] = FlowValue.Of(new JsonArray("a", "b", "x")),
                ["carried"] = FlowValue.Of(new JsonArray([.. carried.Select(name => (JsonNode?)name)])),
                ["opened"] = FlowValue.Of(new JsonArray([.. opened.Select(name => (JsonNode?)name)])),
            };

            var result = await runner.RunAsync(Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } }, Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        // Raised by the second round's opening check: the round it joins is that check's list, the audited item and the owed
        // one, carried by no instance - 'b' is a name the group carries, and no opened round holds it as it is owed now.
        Assert.Equal(
            [
                "work item 'x' owns 'src/feature', which names nothing beneath it: 'src/feature' names a file of the run's start tree, which the run's lists of paths are read against, and a directory of the main tree: write it 'src/feature/'",
                "work item 'x' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there",
                "work item 'b' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there",
            ],
            await ProblemsAsync(
                new JsonArray(replacing.DeepClone(), added.DeepClone()),
                new JsonArray(audited.DeepClone(), owedAgain.DeepClone()),
                carried: ["a", "b"],
                opened: ["a"]));

        // Raised by a later check, while the first round is the one the run reached: its items are an opened round's, and
        // the plan's list keeps them as they were - each passed over, the piece alone held to the tree.
        Assert.Empty(await ProblemsAsync(
            new JsonArray(replacing.DeepClone(), keeping.DeepClone(), added.DeepClone()),
            new JsonArray(replacing.DeepClone(), keeping.DeepClone()),
            carried: ["a", "b"],
            opened: ["a", "b"]));
    }

    /// <summary>
    /// A removed piece's item builds nothing - the step that takes it back undoes what was built, and nothing at all where
    /// nothing was - so the rules that read the main tree as it now is pass it over whatever round holds it, or none: an
    /// item an update owed the next round, known to the check from its visit before and carried by no instance, is
    /// withdrawn though the fold of an item of the round before took away the file it reused. Changed instead, the same
    /// item is held to the tree, and refused for it.
    /// </summary>
    [Fact]
    public async Task RemovingAnOwedItemWhoseReuseAFoldTookAway_IsTaken()
    {
        var (harness, repository) = await RepositoryAsync();
        repository.WriteFile("src/x.cs", "replaced by the first round\n");
        await harness.CommitAllAsync(repository.Path, "the start", Token);
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items", Scope = "plan.scope" };

        // The first round runs 'a', which replaces src/x.cs, and 'b'; an update owed 'c', which reuses that file, to the next.
        var replacing = Item("a", "src/a/**");
        replacing["ownedPaths"] = new JsonArray("src/a/**", "src/x.cs");
        replacing["replaces"] = new JsonArray(new JsonObject { ["path"] = "src/x.cs", ["what"] = "the old parser" });
        var round = new JsonArray(replacing.DeepClone(), Item("b", "src/b/**"));
        var owed = Item("c", "src/c/**", reuses: "src/x.cs");

        // The fold of 'a' took src/x.cs away.
        File.Delete(repository.Combine("src/x.cs"));
        await harness.CommitAllAsync(repository.Path, "the fold of a", Token);

        async Task<IReadOnlyList<string>> ProblemsAsync(JsonArray items, string kind)
        {
            var read = new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(items),
                ["scope"] = FlowValue.Of(new JsonArray(Piece(kind, (JsonObject)owed.DeepClone()))),
                ["round"] = FlowValue.Of(round.DeepClone()),
                ["known"] = FlowValue.Of(new JsonArray("a", "b", "c")),
                ["carried"] = FlowValue.Of(new JsonArray("a", "b")),
                ["opened"] = FlowValue.Of(new JsonArray("a", "b")),
            };

            var result = await runner.RunAsync(Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } }, Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        Assert.Empty(await ProblemsAsync(new JsonArray(replacing.DeepClone(), Item("b", "src/b/**")), FlowUpdatePieceKinds.Removed));
        Assert.Equal(
            ["work item 'c' reuses 'src/x.cs', which is not in the main tree: a plan builds on what is there"],
            await ProblemsAsync(new JsonArray(replacing.DeepClone(), Item("b", "src/b/**"), owed.DeepClone()), FlowUpdatePieceKinds.Changed));

        // The help and the architecture say the rule where they state which items the main tree is asked of.
        Assert.Contains(
            "and every removed piece's item, whatever round holds it or none, for an item taken back builds nothing; an item of a "
                + "round that has not opened - of the list the check that opens it was opening it with, where that check raised the "
                + "update - is held to the tree as it is",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows")),
            StringComparison.Ordinal);
        Assert.Contains(
            $"and every removed piece's item, whatever round holds it or none, for an item taken back builds nothing (`{nameof(PlanValidator)}.{nameof(PlanValidator.CheckedBefore)}`, "
                + $"handed to `{nameof(PlanValidator)}.{nameof(PlanValidator.Check)}` as `checkedBefore`). The engine hands every `validate-plan` step of a run with an `amend` "
                + "block the names of those items (`opened`, read where the check starts, `FlowCoordinator.CheckReads`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An update raised by the check that opens a round joins a round that has not opened, and its check holds that
    /// round's list whether or not the update answers a piece - the engine hands it the names an earlier round carries
    /// that the list may not take (<c>opening</c>): an update of none that leaves an item reusing a file a fold took away,
    /// and one under a name an earlier round carries, is told both, at its own moment and within the planner's own step
    /// alike, as the check that opens the round would find them again - never passed, to spend the one update an
    /// opening raises. A work item the round owes an update under a carried name is no breach: the engine leaves it out
    /// of the names. Where the round has opened - no such names handed - an update of no piece is no update, and nothing
    /// more is checked.
    /// </summary>
    [Fact]
    public async Task AnUpdateOfNoPieceForARoundNotOpened_IsHeldToThatRoundsList()
    {
        var (harness, repository) = await RepositoryAsync();
        repository.WriteFile("src/old.cs", "taken away by a fold\n");
        await harness.CommitAllAsync(repository.Path, "the start", Token);
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        File.Delete(repository.Combine("src/old.cs"));
        await harness.CommitAllAsync(repository.Path, "a fold", Token);

        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items", Scope = "plan.scope" };

        // The round the update joins, as the check that opens it was opening it: the self-audit's 'x' reuses the file the
        // fold took away, its 'one' bears the name of an item the first round built, and 'two' is owed again under its
        // name by an update.
        var round = new JsonArray(Item("x", "src/x/**", reuses: "src/old.cs"), Item("one", "src/again/**"), Item("two", "src/two/**"));

        FlowStepRun CheckOf(string[]? opening)
        {
            var read = new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("a", "src/a/**"))),
                ["scope"] = FlowValue.Of(new JsonArray()),
                ["round"] = FlowValue.Of(round.DeepClone()),
                ["known"] = FlowValue.Of(new JsonArray("a", "one", "two", "x")),
                ["carried"] = FlowValue.Of(new JsonArray("a", "one", "two")),
                ["opened"] = FlowValue.Of(new JsonArray("a", "one", "two")),
            };

            if (opening is not null)
            {
                read["opening"] = FlowValue.Of(new JsonArray([.. opening.Select(name => (JsonNode?)name)]));
            }

            return Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } };
        }

        string[] found =
        [
            "work item 'one' is named as a work item an earlier round of the run carries, and a work item is known by its name across the run - its tests and its updates are kept under it: a further item is named for what it settles, and one that does that item again is a changed piece of it",
            "work item 'x' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there",
        ];

        var held = await runner.RunAsync(CheckOf(["a", "one"]), Token);
        Assert.True(held.Passed, held.Error);
        Assert.Equal(found, held.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()));
        Assert.Equal(found, await runner.AnswerProblemsAsync(CheckOf(["a", "one"]), Token));

        // A round that has opened: an update of no piece is no update.
        Assert.Empty(await runner.AnswerProblemsAsync(CheckOf(null), Token));

        // The architecture says the rule where it says what the check of a round not opened holds.
        Assert.Contains(
            "is checked with that round's list whether or not the update answers a piece",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A removed piece naming an item of the list a round is opening with, which no instance carries, takes it out of that
    /// list: the check that opens the round drops the item the engine hands it as withdrawn from its own items - what was
    /// wrong with it is no problem of the round, for nothing of it is built - and the check of the update that withdraws
    /// it keeps the item out of the list the round opens with, so it meets no other item's paths there.
    /// </summary>
    [Fact]
    public async Task AWithdrawnItem_IsDroppedByTheCheckThatOpensItsRound_AndKeptOutOfTheListAnUpdateJoins()
    {
        var (harness, repository) = await RepositoryAsync();
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));

        async Task<JsonObject> OutputAsync(WorkflowStep step, Dictionary<string, FlowValue> read)
        {
            var result = await runner.RunAsync(Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } }, Token);
            Assert.True(result.Passed, result.Error);
            return result.Output!.AsObject();
        }

        // 'q' reuses a file the tree does not hold, and owns what 'r' owns.
        var withdrawn = Item("q", "src/r/**", reuses: "src/gone.cs");
        var kept = Item("r", "src/r/**");

        var opened = await OutputAsync(
            new WorkflowStep { Name = "item-check", Type = "validate-plan", Items = "plan.items" },
            new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(withdrawn.DeepClone(), kept.DeepClone())),
                ["owed"] = FlowValue.Of(new JsonArray()),
                ["withdrawn"] = FlowValue.Of(new JsonArray("q")),
                ["carried"] = FlowValue.Of(new JsonArray()),
                ["opened"] = FlowValue.Of(new JsonArray()),
            });

        Assert.Equal((true, "[]"), ((bool)opened["ok"]!, opened["problems"]!.ToJsonString()));
        Assert.Equal(["r"], opened["items"]!.AsArray().Select(FlowWorkItems.NameOf));

        var updating = await OutputAsync(
            new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items", Scope = "plan.scope" },
            new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("a", "src/a/**"))),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("removed", (JsonObject)withdrawn.DeepClone()))),
                ["round"] = FlowValue.Of(new JsonArray(withdrawn.DeepClone(), kept.DeepClone())),
                ["known"] = FlowValue.Of(new JsonArray("a", "q", "r")),
                ["carried"] = FlowValue.Of(new JsonArray("a")),
                ["opened"] = FlowValue.Of(new JsonArray("a")),
                ["opening"] = FlowValue.Of(new JsonArray("a")),
            });

        Assert.Equal((true, "[]"), ((bool)updating["ok"]!, updating["problems"]!.ToJsonString()));
    }

    /// <summary>
    /// The check that opens a round holds to the main tree as it now is every item the round builds - its own new items,
    /// and the work updates owe it that adds or changes an item - and passes over the items an opened round holds that it
    /// builds not again: an owed removed piece's, whose step takes back what was built, and, in a round that carries the
    /// owed work alone, its own items, which the round before built under those names. A fold since that took away a file
    /// one of those reused is no breach of it, and the round opens.
    /// </summary>
    [Fact]
    public async Task TheCheckThatOpensARound_PassesOverTheItemsAnOpenedRoundHolds_ThatItBuildsNotAgain()
    {
        var (harness, repository) = await RepositoryAsync();
        repository.WriteFile("src/old.cs", "taken away by a fold\n");
        await harness.CommitAllAsync(repository.Path, "the start", Token);
        var start = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "item-check", Type = "validate-plan", Items = "plan.items" };

        File.Delete(repository.Combine("src/old.cs"));
        await harness.CommitAllAsync(repository.Path, "a fold", Token);

        async Task<IReadOnlyList<string>> ProblemsAsync(Dictionary<string, FlowValue> read)
        {
            var result = await runner.RunAsync(Run(step, repository.Path, read) with { Place = new FlowRunPlace(repository.Path, "r1", start, Flow) { StartTree = startTree } }, Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        // A loop's later round: its own new item, an owed changed one and an owed removed one each reuse the file a fold
        // took away; the engine hands as opened the names the group carries but the one an owed piece does again.
        Assert.Equal(
            [
                "work item 'w' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there",
                "work item 'y' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there",
            ],
            await ProblemsAsync(new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("w", "src/w/**", reuses: "src/old.cs"))),
                ["owed"] = FlowValue.Of(new JsonArray(Item("y", "src/y/**", reuses: "src/old.cs"), Item("z", "src/z/**", reuses: "src/old.cs"))),
                ["carried"] = FlowValue.Of(new JsonArray("y", "z")),
                ["opened"] = FlowValue.Of(new JsonArray("z")),
            }));

        // A round that carries the owed work alone: its own items, which the round before built, are passed over.
        Assert.Empty(await ProblemsAsync(new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("p", "src/p/**", reuses: "src/old.cs"))),
            ["owed"] = FlowValue.Of(new JsonArray(Item("n", "src/n/**"))),
            ["owedAlone"] = FlowValue.Of(true),
            ["carried"] = FlowValue.Of(new JsonArray("p")),
            ["opened"] = FlowValue.Of(new JsonArray("p")),
        }));
    }

    /// <summary>
    /// The plan check that opens a round holds its items to the issues the run owes its next round: each named in an
    /// item's <c>settles</c>, none left unsettled, an item may name only an issue the run owes, and the items that settle
    /// them come first in its output - what the run took from its own rounds is built before the work planned around it.
    /// </summary>
    [Fact]
    public async Task ThePlanCheck_HoldsItsItemsToTheRunsNextRound_AndOrdersTheSettlingOnesFirst()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };

        // The round settles the issue with its own item, planned after the work around it: the check answers ok, and
        // its items carry the settling one first.
        var settling = Item("settle-the-parser", "src/Parser.cs");
        settling["settles"] = "nx-1";
        var items = FlowValue.Of(new JsonArray(Item("around"), settling));

        var ordered = await runner.RunAsync(
            Run(step, repository.Path, new Dictionary<string, FlowValue>
            {
                ["items"] = items,
                ["settleable"] = FlowValue.Of(new JsonArray("nx-1")),
                ["next"] = FlowValue.Of(new JsonArray(NextIssue("nx-1"))),
            }),
            Token);

        Assert.True(ordered.Passed, ordered.Error);
        Assert.True((bool)ordered.Output!["ok"]!, string.Join("; ", ordered.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())));
        Assert.Equal(["settle-the-parser", "around"], [.. ordered.Output["items"]!.AsArray().Select(item => item!["name"]!.GetValue<string>())]);

        // An item that names an issue the run does not owe, and an owed issue no item settles, are each a problem.
        var stranger = Item("settle-what-it-owes-not", "src/Parser.cs");
        stranger["settles"] = "nx-9";

        var unsettled = await runner.RunAsync(
            Run(step, repository.Path, new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("around"), stranger)),
                ["settleable"] = FlowValue.Of(new JsonArray("nx-1")),
                ["next"] = FlowValue.Of(new JsonArray(NextIssue("nx-1"))),
            }),
            Token);

        Assert.True(unsettled.Passed, unsettled.Error);
        Assert.False((bool)unsettled.Output!["ok"]!);
        Assert.Equal(
            [
                "the item 'settle-what-it-owes-not' settles 'nx-9', which is not an issue the run owes its next round",
                "the issue 'nx-1' (a defect in the parser) is owed the next round, and no work item settles it",
            ],
            [.. unsettled.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// The plan check holds an item's <c>needs</c> to the issues the recovery takes whose ids the engine hands it
    /// (<c>fixes</c>): an item that needs one of them passes, its items kept as they were; one that names an issue the
    /// recovery takes no fix of is refused, for the engine would hold it for no fix - where the engine hands no issue as
    /// well; and a check handed none at all - a recovery's - refuses every need with the true reason, that its items are
    /// never held for a fix, never that the issue is not one the run is fixing.
    /// </summary>
    [Fact]
    public async Task ThePlanCheck_HoldsAnItemsNeedsToTheIssuesTheRecoveryFixes()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };
        var needing = Item("build-on-the-fix", "src/Parser.cs");
        needing["needs"] = new JsonArray("triage+2");
        var stranger = Item("build-on-what-is-not-fixed", "src/Lexer.cs");
        stranger["needs"] = new JsonArray("triage+2", "pe-1");

        async Task<IReadOnlyList<string>> ProblemsAsync(JsonArray items, JsonArray? fixes)
        {
            var read = new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(items) };

            if (fixes is not null)
            {
                read["fixes"] = FlowValue.Of(fixes);
            }

            var result = await runner.RunAsync(Run(step, repository.Path, read), Token);

            Assert.True(result.Passed, result.Error);
            Assert.Equal(items.Select(FlowWorkItems.NameOf), result.Output!["items"]!.AsArray().Select(FlowWorkItems.NameOf));
            return [.. result.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        Assert.Empty(await ProblemsAsync(new JsonArray(Item("around"), needing.DeepClone()), new JsonArray("triage", "triage+2")));
        Assert.Equal(
            ["the item 'build-on-what-is-not-fixed' needs the fix of 'pe-1', which is not an issue the run is fixing or has fixed, nor one joined to an issue it is still triaging"],
            await ProblemsAsync(new JsonArray(needing.DeepClone(), stranger.DeepClone()), new JsonArray("triage+2")));
        Assert.Equal(
            ["the item 'build-on-the-fix' needs the fix of 'triage+2', which is not an issue the run is fixing or has fixed, nor one joined to an issue it is still triaging"],
            await ProblemsAsync(new JsonArray(needing.DeepClone()), []));
        Assert.Equal(
            ["the item 'build-on-the-fix' needs the fix of 'triage+2', and the items this check reads need no fix: only an item a round opens with is held for one, and a recovery's remedy never is"],
            await ProblemsAsync(new JsonArray(needing.DeepClone()), null));
    }

    /// <summary>
    /// A check handed the issues the run owes its next round and the round a plan update's pieces join holds the list that
    /// round opens with to them - the round's own items, less the one a changed piece names, with the pieces' items, or
    /// the round's own items alone where the update answers no piece - and not the plan's own list: an issue an item of
    /// the round settles is settled though no item of the plan names it, and one only the plan's list settles is not, for
    /// the round would open without it, whether the update gives a piece or none.
    /// </summary>
    [Fact]
    public async Task ACheckHandedTheRoundAnUpdateJoins_HoldsThatRoundsListToTheOwedIssues()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items", Scope = "plan.scope" };
        var settling = Item("settle-the-parser", "src/Parser.cs");
        settling["settles"] = "nx-1";
        var moved = Item("two", "src/moved/**");

        async Task<IReadOnlyList<string>> ProblemsAsync(JsonArray items, JsonArray round, bool pieces = true)
        {
            var result = await runner.RunAsync(
                Run(step, repository.Path, new Dictionary<string, FlowValue>
                {
                    ["items"] = FlowValue.Of(items),
                    ["scope"] = FlowValue.Of(pieces ? new JsonArray(Piece("changed", (JsonObject)moved.DeepClone())) : new JsonArray()),
                    ["round"] = FlowValue.Of(round),
                    ["known"] = FlowValue.Of(new JsonArray("one", "two", "settle-the-parser")),
                    ["settleable"] = FlowValue.Of(new JsonArray("nx-1")),
                    ["next"] = FlowValue.Of(new JsonArray(NextIssue("nx-1"))),
                }),
                Token);

            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        // The round's own item settles the issue: the list it opens with settles it, though the plan's names none.
        Assert.Empty(await ProblemsAsync(new JsonArray(Item("one"), moved.DeepClone()), new JsonArray(settling.DeepClone(), Item("two", "src/two/**"))));

        // Only the plan's list settles it: the round would open without it.
        Assert.Equal(
            ["the issue 'nx-1' (a defect in the parser) is owed the next round, and no work item settles it"],
            await ProblemsAsync(new JsonArray(settling.DeepClone(), moved.DeepClone()), new JsonArray(Item("two", "src/two/**"))));

        // An update that answers no piece leaves the round's own list as it opens: the round's item settles the issue, and
        // an item of the plan alone does not.
        Assert.Empty(await ProblemsAsync(new JsonArray(Item("one")), new JsonArray(settling.DeepClone(), Item("two", "src/two/**")), pieces: false));
        Assert.Equal(
            ["the issue 'nx-1' (a defect in the parser) is owed the next round, and no work item settles it"],
            await ProblemsAsync(new JsonArray(settling.DeepClone(), Item("one")), new JsonArray(Item("two", "src/two/**")), pieces: false));
    }

    /// <summary>
    /// A plan check handed the ids of the issues the run owes and not the issues to hold its items to - the plan's, once
    /// the round its plan opens is no longer the next - takes an item that settles one, refuses one that names an issue
    /// the run does not owe, and demands nothing: an owed issue no item of it settles is no problem of its, and its items
    /// keep their order, for the round's own check holds the round to them. A check handed an empty list refuses every
    /// settles as naming no owed issue; one handed neither - a recovery's - refuses every settles with the true reason,
    /// that its items settle no issue.
    /// </summary>
    [Fact]
    public async Task APlanCheckHandedTheOwedIds_TakesAnItemThatSettlesOne_AndDemandsNothing()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };
        var settling = Item("settle-the-parser", "src/Parser.cs");
        settling["settles"] = "nx-1";

        var taken = await runner.RunAsync(
            Run(step, repository.Path, new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("around"), settling)),
                ["settleable"] = FlowValue.Of(new JsonArray("nx-1", "nx-2")),
            }),
            Token);

        Assert.True(taken.Passed, taken.Error);
        Assert.True((bool)taken.Output!["ok"]!, string.Join("; ", taken.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())));
        Assert.Equal(["around", "settle-the-parser"], [.. taken.Output["items"]!.AsArray().Select(item => item!["name"]!.GetValue<string>())]);

        var stranger = Item("settle-what-it-owes-not", "src/Parser.cs");
        stranger["settles"] = "nx-9";

        var refused = await runner.RunAsync(
            Run(step, repository.Path, new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("around"), stranger)),
                ["settleable"] = FlowValue.Of(new JsonArray("nx-1")),
            }),
            Token);

        Assert.True(refused.Passed, refused.Error);
        Assert.False((bool)refused.Output!["ok"]!);
        Assert.Equal(
            ["the item 'settle-what-it-owes-not' settles 'nx-9', which is not an issue the run owes its next round"],
            [.. refused.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        var owingNone = await runner.RunAsync(
            Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray(Item("around"), settling.DeepClone())), ["settleable"] = FlowValue.Of(new JsonArray()) }),
            Token);

        Assert.True(owingNone.Passed, owingNone.Error);
        Assert.False((bool)owingNone.Output!["ok"]!);
        Assert.Equal(
            ["the item 'settle-the-parser' settles 'nx-1', which is not an issue the run owes its next round"],
            [.. owingNone.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // A check handed no ids at all - a recovery's - says the true reason: its items settle no issue.
        var unowed = await runner.RunAsync(
            Run(step, repository.Path, new Dictionary<string, FlowValue> { ["items"] = FlowValue.Of(new JsonArray(Item("around"), settling.DeepClone())) }),
            Token);

        Assert.True(unowed.Passed, unowed.Error);
        Assert.False((bool)unowed.Output!["ok"]!);
        Assert.Equal(
            ["the item 'settle-the-parser' settles 'nx-1', and the items this check reads settle no issue: only an item a round opens with settles one the run owes its next round, and a recovery's remedy never does"],
            [.. unowed.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>One issue the run owes its next round, as the engine hands it to the check that opens a round.</summary>
    private static JsonObject NextIssue(string id) => new()
    {
        ["id"] = id,
        ["title"] = "a defect in the parser",
        ["description"] = "what it is",
        ["where"] = new JsonArray("src/Parser.cs"),
        ["files"] = new JsonArray("src/Parser.cs"),
        ["build"] = "the leg the parser tests build",
        ["measureFirst"] = new JsonArray(),
    };

    /// <summary>One piece of a plan update, as the plan's scope concluded it.</summary>
    private static JsonObject Piece(string kind, JsonObject? item = null, string? forId = null, string changed = "what the update changes")
        => new()
        {
            ["kind"] = kind,
            ["item"] = item,
            ["for"] = forId,
            ["changed"] = changed,
            ["keep"] = "what stays",
            ["undo"] = "what is taken back",
            ["instead"] = "what is done instead",
        };

    /// <summary>
    /// Each breach of the pieces, worded once - by the one rule of a piece's shape the engine reads a planning step's
    /// conclusion by, so a piece the check passes is one the engine takes: the wrong shape, the wrong kind, no change
    /// said (the first breach of a piece is its problem), an item the plan does not hold, a piece that names what the
    /// plan never had, a piece named twice, a told piece that names nothing. A removed piece whose work item no instance
    /// carries builds nothing, so its item is held to no other in the list the round opens with.
    /// </summary>
    [Fact]
    public async Task EachBreachOfThePieces_IsAProblem()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };
        var items = new JsonArray(Item("one"));

        async Task<IReadOnlyList<string>> ProblemsAsync(Dictionary<string, FlowValue> read)
        {
            var result = await runner.RunAsync(Run(step, repository.Path, read), Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        Assert.Equal(
            [
                "piece 1 of the plan's scope is of the wrong shape: it is no object with a kind, and a piece is one of 'added', 'changed', 'removed' or 'told'",
                "piece 2 of the plan's scope is of the kind 'redone', and a piece is one of 'added', 'changed', 'removed' or 'told'",
                "piece 3 of the plan's scope says not what the update changes for its work, and a piece always does",
                "piece 4 of the plan's scope is told, and names no work under way: a told piece tells work that is going on",
            ],
            await ProblemsAsync(new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(items),
                ["scope"] = FlowValue.Of(new JsonArray("added", new JsonObject { ["kind"] = "redone" }, new JsonObject { ["kind"] = "added", ["changed"] = " ", ["item"] = Item("two", "src/two/**") }, new JsonObject { ["kind"] = "told", ["changed"] = "it" })),
                ["known"] = FlowValue.Of(new JsonArray()),
            }));

        Assert.Equal(
            [
                "piece 1 of the plan's scope holds a work item with no name, and a work item is known by its name",
                "the piece for 'two' is not an item of the plan's list, by name and member for member: an item the update adds or changes is an item of the updated plan",
            ],
            await ProblemsAsync(new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(items),
                ["scope"] = FlowValue.Of(new JsonArray(new JsonObject { ["kind"] = "changed", ["changed"] = "it", ["item"] = new JsonObject { ["title"] = "no name" } }, Piece("added", Item("two", "src/two/**")))),
                ["known"] = FlowValue.Of(new JsonArray()),
            }));

        Assert.Equal(
            [
                "the pieces of the plan's scope name the work item 'two' twice, and a work item is named by one piece of an update",
                "the piece for 'two' is 'removed', and no work item the plan had is named so: one an instance of the work-item group carries, or an item of the list this check checked on its visit before",
                "the piece for 'one' is 'removed', and no work item the plan had is named so: one an instance of the work-item group carries, or an item of the list this check checked on its visit before",
            ],
            await ProblemsAsync(new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("one"), Item("two", "src/two/**"))),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("added", Item("two", "src/two/**")), Piece("removed", Item("two", "src/two/**")), Piece("removed", Item("one")))),
                ["known"] = FlowValue.Of(new JsonArray("other")),
            }));
    }

    /// <summary>
    /// The pieces of an update are checked in work linear in how many items they place: each item's owned paths weighed
    /// against every other's at once, by the tree of their names (<see cref="GlobMeetings"/>), each piece's item found among
    /// the plan's in one look, and each item of the round it joins found among the names the pieces change in one look - 20,
    /// 40 and 60 items, each owning its own directory, every one placed by a piece, added and then changed in a round of them
    /// all. Red where every two items' paths are matched against each other, a look through every pair; where a piece's item
    /// is looked for through the plan's list, each read of which is counted (PlanValidator.CheckPieces, Work.Looked); and
    /// where a round item's name is looked for through the names the pieces change (FlowNames.All), not asked of them. The
    /// definition's places, read once a definition (FlowScope.Of), are read before the count.
    /// </summary>
    [Fact]
    public async Task ThePiecesOfAnUpdate_AreCheckedInWorkLinearInTheItemsTheyPlace()
    {
        var (harness, repository) = await RepositoryAsync();
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var startTree = await harness.StartTreeAsync(repository.Path, Token);
        var validator = Validator(harness);

        // The definition's places are read once a definition and kept (FlowScope.Of), whatever the items: read before the
        // count, so the first size counted is not alone in paying for them.
        _ = FlowScope.Of(Flow);

        LinearWork.Holds(
            size =>
            {
                JsonNode?[] items = [.. Enumerable.Range(0, size).Select(at => (JsonNode?)Item($"item{at}", $"src/item{at}/**"))];
                JsonNode?[] pieces = [.. items.Select(item => (JsonNode?)Piece("added", (JsonObject)item!.DeepClone()))];

                return () => Assert.Empty(validator.CheckPieces(pieces, items, null, FlowNames.None, context, "r1", Flow, startTree, PathReserves.None, out _));
            },
            20,
            "the items an update places");

        LinearWork.Holds(
            size =>
            {
                JsonNode?[] round = [.. Enumerable.Range(0, size).Select(at => (JsonNode?)Item($"item{at}", $"src/item{at}/**"))];
                JsonNode?[] items = [.. round.Select(item => item!.DeepClone())];
                JsonNode?[] pieces = [.. items.Select(item => (JsonNode?)Piece("changed", (JsonObject)item!.DeepClone()))];
                var known = FlowNames.Of([.. Enumerable.Range(0, size).Select(at => $"item{at}")]);

                return () => Assert.Empty(validator.CheckPieces(pieces, items, round, known, context, "r1", Flow, startTree, PathReserves.None, out _));
            },
            20,
            "the items an update changes in the round it joins");
    }

    /// <summary>
    /// The items an update places are checked with those of the round it joins, as one list: an item that owns a file
    /// an item of the round owns, built or not, is a problem of the updated plan - and where the run has no round yet,
    /// the pieces are checked among themselves.
    /// </summary>
    [Fact]
    public async Task AnItemAnUpdatePlaces_IsCheckedWithTheItemsOfTheRoundItJoins()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };

        async Task<IReadOnlyList<string>> ProblemsAsync(Dictionary<string, FlowValue> read)
        {
            var result = await runner.RunAsync(Run(step, repository.Path, read), Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        var updated = new JsonArray(Item("one"), Item("two", "src/two/**"));

        Assert.Empty(await ProblemsAsync(new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(updated),
            ["scope"] = FlowValue.Of(new JsonArray(Piece("added", Item("two", "src/two/**")))),
            ["round"] = FlowValue.Of(new JsonArray(Item("one"))),
            ["known"] = FlowValue.Of(new JsonArray("one")),
        }));

        // An item that owns a file an item of the round owns, built or not, is a problem of the updated plan.
        Assert.Equal(
            ["work items 'one' and 'two' both own what 'src/one/**' and 'src/one/**' match: no file is written by two items, so give it to one"],
            await ProblemsAsync(new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("two", "src/one/**"))),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("added", Item("two", "src/one/**")))),
                ["round"] = FlowValue.Of(new JsonArray(Item("one"))),
                ["known"] = FlowValue.Of(new JsonArray("one")),
            }));

        // The work item a changed or a removed piece names is taken out of the round's list: its item replaces it.
        Assert.Empty(await ProblemsAsync(new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("one", "src/one/**"))),
            ["scope"] = FlowValue.Of(new JsonArray(Piece("changed", Item("one", "src/one/**")))),
            ["round"] = FlowValue.Of(new JsonArray(Item("one"))),
            ["known"] = FlowValue.Of(new JsonArray("one")),
        }));

        // Where the run has no round yet, the pieces are checked among themselves.
        Assert.Equal(
            [
                "the pieces of the plan's scope name the work item 'one' twice, and a work item is named by one piece of an update",
                "2 work items are named 'one', and a work item is known by its name: name each once",
                "work items 'one' and 'one' both own what 'src/one/**' and 'src/one/**' match: no file is written by two items, so give it to one",
            ],
            await ProblemsAsync(new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("one", "src/one/**"), Item("two", "src/two/**"))),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("added", Item("one", "src/one/**")), Piece("added", Item("one", "src/one/**")))),
                ["known"] = FlowValue.Of(new JsonArray("one")),
            }));
    }

    /// <summary>
    /// The check that opens a round checks one list - its own items and every work item plan updates owe it - and its
    /// output items is that list, so the group expands from what was checked; no count of items is refused, of a round's
    /// own list or of what updates place in it.
    /// </summary>
    [Fact]
    public async Task TheCheckThatOpensARound_ChecksItsOwnItemsAndTheOwedOnesAsOneList()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var step = new WorkflowStep { Name = "item-check", Type = "validate-plan", Items = "plan.items" };
        var own = new JsonArray([.. Enumerable.Range(1, 8).Select(at => (JsonNode?)Item($"item-{at}", $"src/{at}/**"))]);

        var opened = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(own),
            ["owed"] = FlowValue.Of(new JsonArray(Item("owed", "src/owed/**"))),
        }), Token);

        Assert.True(opened.Passed, opened.Error);
        Assert.True((bool)opened.Output!["ok"]!, string.Join("; ", opened.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())));
        Assert.Equal(9, opened.Output["items"]!.AsArray().Count);
        Assert.Equal("owed", opened.Output["items"]!.AsArray()[8]!["name"]!.GetValue<string>());

        var colliding = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("one"))),
            ["owed"] = FlowValue.Of(new JsonArray(Item("owed", "src/one/**"))),
        }), Token);

        Assert.True(colliding.Passed);
        Assert.False((bool)colliding.Output!["ok"]!);
        Assert.Equal(
            ["work items 'one' and 'owed' both own what 'src/one/**' and 'src/one/**' match: no file is written by two items, so give it to one"],
            [.. colliding.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // A round's own list holds as many items as its plan gave: thirty, and none owed, open a round with no problem.
        var thirty = await runner.RunAsync(Run(step, repository.Path, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray([.. Enumerable.Range(1, 30).Select(at => (JsonNode?)Item($"item-{at}", $"src/{at}/**"))])),
            ["owed"] = FlowValue.Of(new JsonArray()),
        }), Token);

        Assert.Equal(
            (true, 30),
            ((bool)thirty.Output!["ok"]!, thirty.Output["items"]!.AsArray().Count));
    }

    /// <summary>
    /// A work item is known by its name across the run - its record of affected tests keeps an item's units under it, and
    /// a plan update finds the item by it - so the check that opens a round refuses a round's own item under a name an
    /// earlier round's item carries, and passes an owed one under it, for a changed or a removed piece names the item it
    /// does again or takes back; a round that carries the owed work alone - one added to a work-item group with no loop
    /// around it - builds none of its own items, which the round before built under those names, so none is refused;
    /// and a plan update's added piece under such a name is refused, its changed one passed.
    /// </summary>
    [Fact]
    public async Task ANameAnEarlierRoundCarries_IsRefusedToARoundsOwnItemAndToAnAddedPiece_AndPassedToAChangedOne()
    {
        var (harness, repository) = await RepositoryAsync();
        var runner = new PlanCheckRunner(harness.ContextLoader, harness.Platform, Validator(harness));
        var opening = new WorkflowStep { Name = "item-check", Type = "validate-plan", Items = "plan.items" };
        const string Reused = "work item 'one' is named as a work item an earlier round of the run carries, and a work item is known by its name across the run - its tests and its updates are kept under it: a further item is named for what it settles, and one that does that item again is a changed piece of it";

        async Task<IReadOnlyList<string>> ProblemsAsync(WorkflowStep step, Dictionary<string, FlowValue> read)
        {
            var result = await runner.RunAsync(Run(step, repository.Path, read), Token);
            Assert.True(result.Passed, result.Error);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        Assert.Equal(
            [Reused],
            await ProblemsAsync(opening, new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("one"), Item("two", "src/two/**"))),
                ["owed"] = FlowValue.Of(new JsonArray()),
                ["carried"] = FlowValue.Of(new JsonArray("one", "three")),
            }));

        // An owed item under a carried name replaces the round's own one of it, and is the item a piece does again.
        Assert.Empty(await ProblemsAsync(opening, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("one"), Item("two", "src/two/**"))),
            ["owed"] = FlowValue.Of(new JsonArray(Item("one"))),
            ["carried"] = FlowValue.Of(new JsonArray("one", "three")),
        }));

        // The round's own items, which a round carrying the owed work alone does not build, are held to no name; the
        // same list opening a round that builds them is refused each.
        Dictionary<string, FlowValue> Added(bool owedAlone) => new()
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("one"), Item("two", "src/two/**"))),
            ["owed"] = FlowValue.Of(new JsonArray(Item("three", "src/three/**"))),
            ["owedAlone"] = FlowValue.Of(owedAlone),
            ["carried"] = FlowValue.Of(new JsonArray("one", "two")),
        };

        Assert.Empty(await ProblemsAsync(opening, Added(owedAlone: true)));
        Assert.Equal([Reused, Reused.Replace("'one'", "'two'", StringComparison.Ordinal)], await ProblemsAsync(opening, Added(owedAlone: false)));

        // A check that opens no round - its items are the plan's, which holds the items rounds built - refuses none.
        var check = new WorkflowStep { Name = "check", Type = "validate-plan", Items = "plan.items" };

        Assert.Empty(await ProblemsAsync(check, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("one"), Item("two", "src/two/**"))),
            ["carried"] = FlowValue.Of(new JsonArray("one")),
        }));

        Assert.Equal(
            ["the piece for 'one' is 'added', and a work item a round of the run carries is named so, and a work item is known by its name across the run: name the new item for what it settles, or make the piece 'changed' to do that item again"],
            await ProblemsAsync(check, new Dictionary<string, FlowValue>
            {
                ["items"] = FlowValue.Of(new JsonArray(Item("one"))),
                ["scope"] = FlowValue.Of(new JsonArray(Piece("added", Item("one")))),
                ["known"] = FlowValue.Of(new JsonArray()),
                ["carried"] = FlowValue.Of(new JsonArray("one")),
            }));
        Assert.Empty(await ProblemsAsync(check, new Dictionary<string, FlowValue>
        {
            ["items"] = FlowValue.Of(new JsonArray(Item("one"))),
            ["scope"] = FlowValue.Of(new JsonArray(Piece("changed", Item("one")))),
            ["known"] = FlowValue.Of(new JsonArray("one")),
            ["carried"] = FlowValue.Of(new JsonArray("one")),
        }));
    }

    private static readonly WorkflowStep CreateStep = new() { Name = "make", Type = "create-agent", Agent = "worker.md" };

    /// <summary>A run's orchestrator, as the run's start makes it.</summary>
    private static async Task<OrchestratorLayout> RunAsync(HarnessFactory harness, TempDirectory repository)
    {
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var layout = OrchestratorLayout.Of(context.Layout, "r1");
        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        return layout;
    }

    /// <summary>The agent the engine named is made, with its worktree, for its model; made again it is done, and handed nothing more.</summary>
    [Fact]
    public async Task CreateAgent_MakesTheNamedAgent_AndMadeAgainIsDone()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = await RunAsync(harness, repository);
        var run = Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-one"));

        var made = await Create(harness).RunAsync(run, Token);
        var again = await Create(harness).RunAsync(run, Token);

        Assert.True(made.Passed, made.Error);
        Assert.Equal("""{"agent":"a1"}""", made.Output!.ToJsonString());
        var record = harness.OrchestrationStore.ReadAgent(layout, "a1")!;
        Assert.Equal("model-one", record.Model);
        Assert.False(record.Reads);
        Assert.NotNull(record.Base);
        Assert.True(again.Passed, again.Error);
        Assert.Equal("""{"agent":"a1"}""", again.Output!.ToJsonString());
    }

    /// <summary>
    /// A making refused because a run holds the main tree ends the step with the cause of a held lock, which the retry
    /// table waits out, rather than as a failure; once the tree is let go the agent is made.
    /// </summary>
    [Fact]
    public async Task CreateAgent_RefusedForAHeldMainTree_CarriesTheHeldLocksCause()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = await RunAsync(harness, repository);
        var run = Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-one"));
        var attempt = await harness.RunLock.TryAcquireAsync(
            new HarnessLayout(repository.Path, repository.Path),
            new LockRequest { Host = "local", Tree = repository.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);
        FlowStepResult refused;

        await using (HeldLock.Of(attempt))
        {
            refused = await Create(harness).RunAsync(run, Token);
        }

        Assert.Equal((false, HarnessExit.Refused, OutcomeCause.LockHeld), (refused.Passed, refused.Exit, refused.Cause));
        Assert.True(FlowRetry.RunsAgain(refused.Exit, refused.Cause));
        Assert.Null(harness.OrchestrationStore.ReadAgent(layout, "a1"));

        var made = await Create(harness).RunAsync(run, Token);

        Assert.True(made.Passed, made.Error);
    }

    /// <summary>An agent made part way, its worktree's commit recorded and never seeded, is finished by seeding it.</summary>
    [Fact]
    public async Task CreateAgent_FinishesAnAgentMadePartWay_ByItsSeeding()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = await RunAsync(harness, repository);
        var run = Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-one"));
        Assert.True((await Create(harness).RunAsync(run, Token)).Passed);
        File.Delete(layout.SeedFile("a1"));
        Assert.NotNull(AgentService.MakingUnfinished(harness.OrchestrationStore.ReadAgent(layout, "a1")!, null));

        var finished = await Create(harness).RunAsync(run, Token);

        Assert.True(finished.Passed, finished.Error);
        Assert.NotNull(harness.OrchestrationStore.ReadSeed(layout, "a1"));
    }

    /// <summary>
    /// An agent's worktree a path in which would be too long for this machine, met while the run is under way, fails no step: its person is asked, told which path, by how much, what the length is
    /// counted by and what puts it right, with nothing made; and once it is put right the step makes the agent. So with an agent that works and with one that only reads.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorktreeTooDeepForTheMachine_IsAskedOf_AndMadeOnceItIsPutRight(bool readsOnly)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = kit.Worktree("late");
        var os = kit.Harness.Platform.PlatformKey;

        HarnessConfig Config(int limit) => new()
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            Projects = [new ProjectConfig { Name = "app", Type = "cmake" }],
            Legs = { ["here"] = new LegConfig { Os = os, Processor = "x86_64", Toolchain = "gcc", Config = "debug" } },
            Worktrees = new WorktreeSettings { Root = OrchestrationKit.Settings.Root, PathLimit = limit, PathBudgetMargin = 2, EvidenceRoots = ["evidence"] },
        };

        // A build made since the run started: 200 characters below its build directory.
        var built = Path.Combine(kit.Main, "build", "x86_64-gcc-debug");
        Directory.CreateDirectory(built);
        await File.WriteAllTextAsync(Path.Combine(built, BuildRecord.FileName), "clean\nx86_64-gcc-debug\ndeepest 200\nbuilt for app\n", Token);
        var needed = tree.Length + "/build/x86_64-gcc-debug/".Length + 200 + 2;
        kit.Harness.WriteConfig(kit.Main, Config(needed - 4));

        var runner = new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService);
        var run = Run(readsOnly ? new WorkflowStep { Name = "look", Type = "reason" } : CreateStep, kit.Main, made: new FlowMadeAgent("late", "model-b"), run: "o1");

        async Task<FlowStepResult> MakeAsync()
        {
            var made = await runner.MakeAsync(run, readsOnly, Token);
            return made.Passed && readsOnly && await runner.ReadyAsync(run, "late", named: true, Token) is { } unready ? unready : made;
        }

        var met = await MakeAsync();
        var asked = met.Asked;

        Assert.True(asked is not null, met.Error ?? "made");
        Assert.Equal((FlowQuestions.PathTooLong, "retry, abort"), (asked.Kind, string.Join(", ", asked.Options)));
        Assert.Contains($"needs {needed} characters but must stay under {needed - 4}, 5 too many. ", asked.Problem, StringComparison.Ordinal);
        Assert.Contains(" 200 of those characters are the longest path the last build of 'x86_64-gcc-debug' made below its build directory, in the main checkout: ", asked.Problem, StringComparison.Ordinal);
        Assert.Contains("Then answer retry, and the run goes on from here.", asked.Problem, StringComparison.Ordinal);
        Assert.False(Directory.Exists(tree));

        kit.Harness.WriteConfig(kit.Main, Config(needed + 1));
        run = run with { Attempt = 2 };
        var after = await MakeAsync();

        Assert.True(after.Passed, after.Error ?? after.Asked?.Problem);
        Assert.True(Directory.Exists(tree));
    }

    /// <summary>
    /// The tree of an agent that only reads, gone as a later step of it starts and too deep by then, is asked of as it is where
    /// it is made with the agent, and that step goes on once it is put right; anything else that keeps the tree from being
    /// brought fails the step, nobody asked.
    /// </summary>
    [Fact]
    public async Task AReadersTreeTooDeepAsALaterStepStarts_IsAskedOf_AndMadeOnceItIsPutRight()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = kit.Worktree("late");
        var runner = new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService);
        var first = Run(new WorkflowStep { Name = "look", Type = "reason" }, kit.Main, made: new FlowMadeAgent("late", "model-b"), run: "o1");

        void Limit(int limit) => kit.Harness.WriteConfig(kit.Main, new HarnessConfig
        {
            Worktrees = new WorktreeSettings { Root = OrchestrationKit.Settings.Root, PathLimit = limit, PathBudgetMargin = 2, EvidenceRoots = ["evidence"] },
        });

        var made = await runner.MakeAsync(first, readsOnly: true, Token);
        Assert.True(made.Passed, made.Error ?? made.Asked?.Problem);

        AgentFoldTests.RemoveTree(tree);
        Limit(tree.Length);
        var later = Run(new WorkflowStep { Name = "again", Type = "reason" }, kit.Main, run: "o1");
        var met = await runner.ReadyAsync(later, "late", named: true, Token);

        Assert.NotNull(met);
        Assert.True(met.Asked is not null, met.Error);
        Assert.Equal((FlowQuestions.PathTooLong, "retry, abort"), (met.Asked.Kind, string.Join(", ", met.Asked.Options)));
        Assert.False(Directory.Exists(tree));

        Limit(tree.Length + 1_000);
        var unnamed = await runner.ReadyAsync(Run(new WorkflowStep { Name = "again", Type = "reason", Commit = new string('0', 40) }, kit.Main, run: "o1"), "late", named: true, Token);
        Assert.True(unnamed is { Passed: false, Asked: null }, "a commit the repository does not hold fails the step");

        Assert.Null(await runner.ReadyAsync(later with { Attempt = 2 }, "late", named: true, Token));
        Assert.True(Directory.Exists(tree));
    }

    /// <summary>
    /// The engine decides how many of its agents are at work, and one that is paused keeps its worktree beside them: a step's
    /// agent is made past the orchestrator's limit, which holds whoever makes one by hand. Red where a paused agent's worktree
    /// has the fix's agent refused.
    /// </summary>
    [Fact]
    public async Task CreateAgent_MakesOneMoreThanTheOrchestratorsLimit_ForTheEngineCountsNoPausedAgent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 1);
        await kit.CreateAgentAsync("paused");
        var runner = new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService);

        var made = await runner.RunAsync(Run(CreateStep, kit.Main, made: new FlowMadeAgent("fixer", "model-b"), run: "o1"), Token);

        Assert.True(made.Passed, made.Error);
        Assert.True(Directory.Exists(kit.Worktree("fixer")));
    }

    /// <summary>
    /// A step handed what the workarounds a run built leave open files each as the made agent's own, its fold putting it in the
    /// registry with the solution as what remains, and says the id each is filed under; run again, it files none twice. One of
    /// a title a registry holds already is that one, with what the run knows added. Red where an issue is lost, filed twice, or
    /// refused for being there; one closed is opened again, under its own id.
    /// </summary>
    [Fact]
    public async Task CreateAgent_FilesTheIssuesItIsHanded_AsTheMadeAgentsOwn()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = OrchestrationKit.Settings, Anchors = new AnchorSettings { CitationRoots = ["src"] } });
        var issues = new FlowIssues(kit.Harness.OrchestrationStore, kit.Harness.AnchorRegistryService, kit.Harness.FileSystem);
        var runner = new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, kit.Harness.FileSystem, issues);
        var issue = new FlowIssueToFile("triage", "Parser drops last line", "A file with no line break at its end loses its last line", "Read the rest of the buffer as a line", "P2", ["src/Parser.cs"]);

        async Task<string> FiledByAsync(string agent, FlowIssueToFile filed)
        {
            var run = Run(CreateStep, kit.Main, made: new FlowMadeAgent(agent, "model-b"), run: "o1") with { ToFile = [filed] };
            var ended = await runner.RunAsync(run, Token);
            Assert.True(ended.Passed, ended.Error);
            var again = await runner.RunAsync(run, Token);
            Assert.True(again.Passed, again.Error);
            Assert.Equal(ended.Output!.ToJsonString(), again.Output!.ToJsonString());
            Assert.True((await kit.FoldAsync(agent, apply: true)).Succeeded);

            return ended.Output!.ToJsonString();
        }

        Assert.Equal("""{"agent":"ag","filed":[{"issue":"triage","id":"D-PARSER-DROPS-LAST-LINE"}]}""", await FiledByAsync("ag", issue));
        Assert.Equal("""{"agent":"ah","filed":[{"issue":"triage","id":"D-PARSER-DROPS-LAST-LINE"}]}""", await FiledByAsync("ah", issue with { Solution = "Keep the count of bytes read" }));

        var row = await RowAsync();
        Assert.Equal("P2", row.Priority);
        Assert.Contains("Read the rest of the buffer as a line.", row.ClosingWork, StringComparison.Ordinal);
        Assert.Contains("Keep the count of bytes read.", row.ClosingWork, StringComparison.Ordinal);

        // One the door refuses - an issue its words name gone since it was judged - ends the step refused.
        var refused = await runner.RunAsync(
            Run(CreateStep, kit.Main, made: new FlowMadeAgent("ag", "model-b"), run: "o1") with { ToFile = [issue with { Title = "Another thing entirely", Solution = "Close D-NOT-THERE first" }] },
            Token);
        Assert.Equal((false, HarnessExit.Refused), (refused.Passed, refused.Exit));
        Assert.Contains("D-NOT-THERE", refused.Error, StringComparison.Ordinal);

        // Closed since, it is opened again rather than filed under another name.
        var worktree = await kit.CreateAgentAsync("ai");
        var closer = issues.Of(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), kit.Layout, "ai", worktree)!;
        var closed = await closer.CloseAsync("D-PARSER-DROPS-LAST-LINE", "The last line is read", "ParserTests.TheLastLine_IsRead, red before", Token);
        Assert.True(closed.Ok, closed.Text);
        Assert.True((await kit.FoldAsync("ai", apply: true)).Succeeded);
        Assert.True(AnchorStatus.IsClosed((await RowAsync()).Status));

        Assert.Equal("""{"agent":"aj","filed":[{"issue":"triage","id":"D-PARSER-DROPS-LAST-LINE"}]}""", await FiledByAsync("aj", issue));
        Assert.False(AnchorStatus.IsClosed((await RowAsync()).Status));

        async Task<AnchorRow> RowAsync()
            => Assert.Single(Assert.Single((await kit.Harness.AnchorRegistryService.ReadAsync(kit.Main, ["D-PARSER-DROPS-LAST-LINE"], AnchorScope.All, Token)).Results).Matches).Row;
    }

    /// <summary>
    /// An agent git did not make the tree of ends its step unmeasured, to be run again, and any other failure of its making
    /// as that ended - a git this tool would not run there among them, which it would not the next time either: the answer
    /// carries whether git did not answer it, never its code.
    /// </summary>
    [Theory]
    [InlineData("silent", LegExit.InputsMoved)]
    [InlineData("refused", HarnessExit.FileFailed)]
    [InlineData("file", HarnessExit.FileFailed)]
    public async Task CreateAgent_WhoseTreeGitDidNotMake_EndsUnmeasured(string how, int exit)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var met = how == "refused" ? new DssHarness.Core.Git.GitCommandResult(128, string.Empty, "refused", TimedOut: false) { NotAsked = true } : null;
        var failed = how != "file" ? DssHarness.Core.Git.GitFailure.Answer("the tree could not be made", met: met) : CommandOutcome.Failed(HarnessExit.FileFailed, "the tree could not be made");
        var agents = NSubstitute.Substitute.For<IAgentService>();
        _ = NSubstitute.SubstituteExtensions.Returns(agents.CreateAsync(NSubstitute.Arg.Any<AgentCreateRequest>(), NSubstitute.Arg.Any<CancellationToken>()), UseCaseResult<AgentCreated>.From(failed));

        var result = await new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents)
            .RunAsync(Run(CreateStep, kit.Main, made: new FlowMadeAgent("ag", "model-b"), run: "o1"), Token);

        Assert.Equal((false, exit, how == "silent"), (result.Passed, result.Exit, result.NotAnswered));
        Assert.StartsWith("the tree could not be made", result.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A making whose hand-over of the main tree's uncommitted state stopped part way is not whole: made again by hand it
    /// says so, never that it is already as asked, and the step run again hands it the rest by seeding it - so the step
    /// never passes with an agent missing part of what it was to be handed.
    /// </summary>
    [Fact]
    public async Task CreateAgent_WhoseHandOverStoppedPartWay_IsFinishedBySeedingTheRest()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        var stopping = kit.Harness.Agents(new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(kit.Worktree("ag"), "b.txt")), kit.Harness.AnchorRegistryService);
        var run = Run(CreateStep, kit.Main, made: new FlowMadeAgent("ag", "model-b"), run: "o1");

        var stopped = await new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, stopping).RunAsync(run, Token);

        Assert.Equal((false, HarnessExit.Incomplete), (stopped.Passed, stopped.Exit));
        var part = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;
        Assert.Equal(["a.txt"], part.Paths.Keys);
        Assert.True(part.HandOverStopped);

        var typed = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "ag", "model-b", empty: false, session: null, Token);

        Assert.Equal(HarnessExit.Refused, typed.ExitCode);
        Assert.Equal(
            "Agent 'ag' of 'o1' exists, and making it did not finish: handing it the main tree's uncommitted state stopped part way, and its seed names only "
                + "what it was handed; 'dssharness seed-agent o1 ag' hands it the rest.",
            typed.Message);

        var finished = await Create(kit.Harness).RunAsync(run, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(finished.Passed, finished.Error);
        Assert.Equal(["a.txt", "b.txt"], seed.Paths.Keys.Order(StringComparer.Ordinal));
        Assert.Null(seed.HandOverStopped);
        Assert.Null(AgentService.MakingUnfinished(kit.Record("ag"), seed));
    }

    /// <summary>An agent made part way with no commit recorded is deleted, its work abandoned, and its name spent; a deleted one's name is spent too.</summary>
    [Fact]
    public async Task CreateAgent_SpendsTheNameOfAnAgentItCannotFinish_OrThatWasDeleted()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = await RunAsync(harness, repository);
        var root = (await harness.ContextLoader.LoadAsync(repository.Path, Token)).Config.Worktrees.Root;
        harness.FileSystem.CreateDirectory(layout.AgentDirectory("a1"));
        harness.OrchestrationStore.WriteAgent(layout, new AgentRecord { Kind = AgentRecord.KindName, Name = "a1", Orchestrator = "r1", Model = "model-one", CreatedAt = DateTimeOffset.UnixEpoch, Worktree = WorktreeAddress.Nested("r1", "a1").Name, Tree = AgentRecord.TreeRepository, WorktreesRoot = root, State = AgentStates.Live });

        var dropped = await Create(harness).RunAsync(Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-one")), Token);

        Assert.False(dropped.Passed);
        Assert.True(dropped.NameSpent, dropped.Error);
        Assert.Equal(HarnessExit.Refused, dropped.Exit);
        Assert.Equal("agent 'a1' of 'r1' was made part way and recorded no commit its worktree was made from, so it was deleted, its work abandoned; its name is spent, and the step's next attempt makes a new agent", dropped.Error);
        Assert.Equal(AgentStates.Deleted, harness.OrchestrationStore.ReadAgent(layout, "a1")!.State);

        var spent = await Create(harness).RunAsync(Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-one")), Token);
        Assert.True(spent.NameSpent);
        Assert.Equal("agent 'a1' of 'r1' was deleted, and an agent's name is never given twice; the step's next attempt makes a new agent", spent.Error);
    }

    /// <summary>
    /// An agent made empty is handed nothing; one there, whole, made for another model is refused, its name kept; and one
    /// made part way whose seeding cannot be finished fails, its name kept for the next attempt.
    /// </summary>
    [Fact]
    public async Task CreateAgent_MakesItEmpty_RefusesAnotherModel_AndSaysASeedingThatFails()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = await RunAsync(harness, repository);
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var empty = new WorkflowStep { Name = "make", Type = "create-agent", Agent = "worker.md", Empty = true };

        var made = await Create(harness).RunAsync(Run(empty, repository.Path, made: new FlowMadeAgent("a1", "model-one")), Token);

        Assert.True(made.Passed, made.Error);
        Assert.True(harness.OrchestrationStore.ReadSeed(layout, "a1")!.Empty);

        // Run again over its whole agent, the empty step is done: a whole agent is never handed anything again.
        var again = await Create(harness).RunAsync(Run(empty, repository.Path, made: new FlowMadeAgent("a1", "model-one")), Token);

        Assert.True(again.Passed, again.Error);
        Assert.Equal("""{"agent":"a1"}""", again.Output!.ToJsonString());
        Assert.True(harness.OrchestrationStore.ReadSeed(layout, "a1")!.Empty);

        var other = await Create(harness).RunAsync(Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-two")), Token);

        Assert.False(other.Passed);
        Assert.False(other.NameSpent);
        Assert.Equal(HarnessExit.Refused, other.Exit);
        Assert.StartsWith("Agent 'a1' of 'r1' exists, created for model 'model-one'.", other.Error, StringComparison.Ordinal);

        File.Delete(layout.SeedFile("a1"));
        Directory.Delete(WorktreeAddress.Nested("r1", "a1").PathUnder(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root)), recursive: true);

        var unseeded = await Create(harness).RunAsync(Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", "model-one")), Token);

        Assert.False(unseeded.Passed);
        Assert.False(unseeded.NameSpent);
        Assert.StartsWith("agent 'a1' of 'r1' was made part way, and finishing its seeding did not succeed: ", unseeded.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent made part way with no commit recorded whose deletion stops is left closed, its name kept and the step
    /// failed with what stopped it; found closed, it is refused by a making typed by hand, and the step finishes its
    /// removal and spends the name.
    /// </summary>
    [Fact]
    public async Task CreateAgent_FindingItsAgentClosed_FinishesItsRemoval_AndSpendsTheName()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "ag", record => record with { Base = null });
        File.Delete(kit.Layout.SeedFile("ag"));
        var late = new AgentDeletionTests.LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log"));
        var run = Run(CreateStep, kit.Main, made: new FlowMadeAgent("ag", "model-b"), run: "o1");

        var stopped = await new CreateAgentRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.Agents(late, kit.Harness.AnchorRegistryService)).RunAsync(run, Token);

        Assert.False(stopped.Passed);
        Assert.False(stopped.NameSpent);
        Assert.Equal(HarnessExit.Incomplete, stopped.Exit);
        Assert.StartsWith("agent 'ag' of 'o1' was made part way and recorded no commit its worktree was made from, and deleting it did not finish: ", stopped.Error, StringComparison.Ordinal);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);

        var typed = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "ag", "model-b", empty: false, session: null, Token);

        Assert.Equal(HarnessExit.Refused, typed.ExitCode);
        Assert.Equal("Agent 'ag' of 'o1' is closed and its worktree's removal began, so it is never made again: 'dssharness delete-agent o1 ag --apply' finishes the removal, and an agent's name is never used twice. Nothing was changed.", typed.Message);

        var spent = await Create(kit.Harness).RunAsync(run, Token);

        Assert.True(spent.NameSpent, spent.Error);
        Assert.Equal(HarnessExit.Refused, spent.Exit);
        Assert.Equal("agent 'ag' of 'o1' was closed, its worktree's removal begun, so it was deleted; its name is spent, and the step's next attempt makes a new agent", spent.Error);
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
    }

    /// <summary>A step no model resolves for is refused, naming where one is said; one the engine named no agent for is the engine's fault.</summary>
    [Fact]
    public async Task CreateAgent_WithNoModelOrNoName_IsRefused()
    {
        var (harness, repository) = await RepositoryAsync();
        _ = await RunAsync(harness, repository);

        var unresolved = await Create(harness).RunAsync(Run(CreateStep, repository.Path, made: new FlowMadeAgent("a1", null)), Token);
        var unnamed = await Create(harness).RunAsync(Run(CreateStep, repository.Path), Token);

        Assert.Equal(HarnessExit.ConfigInvalid, unresolved.Exit);
        Assert.Equal("'make' makes agent 'a1', and no model resolves for it: it is made for the model of the first reason step that works in it, or the default tier's first, or that of the first reason step that names its definition; name a tier under defaults.agentTier, or a model on one of those steps", unresolved.Error);
        Assert.Equal(HarnessExit.InternalError, unnamed.Exit);
    }

    /// <summary>
    /// The agent of a read-only reason step is made by the same making, as one that only reads: its tree a repository of
    /// its own at the main checkout's HEAD, as every agent's is.
    /// </summary>
    [Fact]
    public async Task TheMaking_MakesAnAgentThatOnlyReads_ItsTreeAtTheMainCheckoutsHead()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = await RunAsync(harness, repository);
        var head = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;

        var made = await Create(harness).MakeAsync(Run(new WorkflowStep { Name = "think", Type = "reason" }, repository.Path, made: new FlowMadeAgent("a2", "model-one")), readsOnly: true, Token);

        Assert.True(made.Passed, made.Error);

        var record = harness.OrchestrationStore.ReadAgent(layout, "a2")!;
        var tree = record.WorktreePath(new HarnessLayout(repository.Path, repository.Path))!;

        Assert.True(record.Reads);
        Assert.Equal((AgentRecord.TreeRepository, head), (record.Tree, record.Base));
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
    }

    /// <summary>
    /// The steps whose view of the run's graph is synced where they start: a reason step, a class-closure check, and a test
    /// step whose units are its work item's changes', which asks what they affect of it; no other test step, and no other
    /// type.
    /// </summary>
    [Fact]
    public void TheStepsThatReadTheGraphsViewWhereTheyStart_AreReasonClassClosure_AndATestStepThatChoosesByChanges()
    {
        WorkflowStep Test(string? from) => new() { Name = "verify", Type = "test", FilterFrom = from };

        Assert.Equal(
            [true, true, true, true, false, false, false, false],
            new[]
            {
                new WorkflowStep { Name = "think", Type = "reason" },
                new WorkflowStep { Name = "close", Type = "class-closure" },
                Test(WorkflowStep.FilterFromChanges),
                Test(WorkflowStep.FilterFromBoth),
                Test(WorkflowStep.FilterFromNamed),
                Test(WorkflowStep.FilterFromItems),
                Test(null),
                new WorkflowStep { Name = "build", Type = "build" },
            }.Select(FlowStepRunners.ReadsViewAtStart));
    }
}
