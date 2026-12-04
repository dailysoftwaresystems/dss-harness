using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Schemas;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DssHarness.Tests;

/// <summary>
/// The leg steps of slice 20b - build, test, run and check-mutations - each a thin adapter over its command's use case:
/// where each leg works told to the engine as the leg service says it, each leg's verdict read on its own, the red legs
/// answered alone with the phase that did not pass, a leg run something else ended ending the step with its own code,
/// and the ledger - with each red leg's failing log, in an agent's worktree - kept in the step's directory.
/// </summary>
public sealed partial class LegStepRunnerTests : IDisposable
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

    private static readonly WorkflowDefinition Flow = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: orient
            type: orient
        """);

    /// <summary>A repository with the harness initialised by <paramref name="config"/>, committed, on branch 'work'.</summary>
    private async Task<(HarnessFactory Harness, TempDirectory Repository)> RepositoryAsync(HarnessConfig config)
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

    /// <summary>
    /// One leg this machine runs - in a copy of its own where <paramref name="localCopy"/>, under no limit on its paths -
    /// a runner whose one phase passes, and the <paramref name="workflow"/> declared, where one is named.
    /// </summary>
    private static HarnessConfig Config(bool localCopy, string? workflow = null, string? isolation = null)
    {
        var platform = new HostPlatform();

        return new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", LocalCopy = localCopy } },
            PredefinedRunners =
            {
                ["probe"] = new RunnerConfig { Phases = [new RunnerPhase { Name = "look", Command = ["dotnet", "--version"] }] },
            },
            Workflows = workflow is null ? null : [workflow],
            Worktrees = new WorktreeSettings { PathLimit = 100_000 },
            AgentPolicy = isolation is null ? null : new AgentPolicyConfig { Isolation = isolation },

            // The models the advisor a workflow names runs on, as init writes them, where a run of one is started.
            Defaults = new HarnessDefaults { AgentTier = workflow is null ? null : TestAdvice.AgentTier },
            Providers = workflow is null ? [] : TestAdvice.Providers,
            TierConfig = workflow is null ? new(StringComparer.OrdinalIgnoreCase) : TestAdvice.TierConfig,
        };
    }

    private static FlowStepRun Run(WorkflowStep step, string repository, IFlowRunEvents? events = null, string? worksIn = null, IReadOnlyDictionary<string, FlowValue>? read = null, string? instance = null)
        => new(step, instance ?? step.Name, 1, FlowValue.Missing, null, null, [], events ?? new Said(), Place: new FlowRunPlace(repository, "r1", null, Flow), Read: read, WorksIn: worksIn);

    /// <summary>Every event a step's runner said, in the words a test reads them in.</summary>
    private sealed class Said : IFlowRunEvents
    {
        private readonly List<string> _said = [];

        /// <summary>What was said, in order.</summary>
        public IReadOnlyList<string> Events
        {
            get
            {
                lock (_said)
                {
                    return [.. _said];
                }
            }
        }

        public void LegPlaced(string leg, bool inACopy) => Add($"placed {leg} in {(inACopy ? "a copy" : "the tree")}");

        public void EveryLegPlaced() => Add("every leg placed");

        public void LegCopyMade(string leg) => Add($"copy of {leg} made");

        public void LegEnded(string leg) => Add($"{leg} ended");

        public void Used(FlowTurnSpend turn) => Add("used");

        public void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead)
            => Add(on.Count == 0 ? "a leg runs" : $"held on {string.Join(", ", on)}{(ahead.Count == 0 ? string.Empty : $", behind {string.Join(", ", ahead.Select(standing => $"{QueueReports.NameOf(standing.Class)}: {string.Join(", ", standing.Tenants)}"))}")}");

        public void HandoffTaken() => Add("handoff taken");

        private void Add(string said)
        {
            lock (_said)
            {
                _said.Add(said);
            }
        }
    }

    private static async Task<OrchestratorLayout> LayoutAsync(HarnessFactory harness, TempDirectory repository)
        => OrchestratorLayout.Of((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout, "r1");

    /// <summary>
    /// A leg step tells the engine where each leg works as its use case's leg service says it - each leg placed, in a copy
    /// or in the tree, then that every leg is placed; each copy made; each leg ended - in that order, and answers each
    /// leg's verdict, no red leg and where the run's records are. The ledger, as --json gives it, is kept in the step's
    /// directory; a step on the main tree keeps no log.
    /// </summary>
    [Fact]
    public async Task ALegStep_TellsTheEngineWhereEachLegWorks_AndKeepsTheLedger()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry
                    {
                        Leg = "native",
                        Verdict = LegVerdict.Passed,
                        Duration = TimeSpan.FromSeconds(90),
                        Phases = [new PhaseRecord("configure", TimeSpan.FromSeconds(20), false), new PhaseRecord("build", TimeSpan.FromSeconds(65), false)],
                        Admission = new AdmissionFact(true, 42.5),
                        Digest = ResultDigest.Of(
                            [
                                new Diagnostic("msbuild", "warning", "CS0168", "unused", "src/a.cs", 1),
                                new Diagnostic("msbuild", "warning", "CS0168", "unused", "src/b.cs", 2),
                                new Diagnostic("msbuild", "warning", "CS0219", "assigned", "src/c.cs", 3),
                            ],
                            [],
                            ["a line no parser read"]),
                    },
                    new LegEntry { Leg = "here", Verdict = LegVerdict.Passed },
                ],
                HarnessExit.Success,
                "passed"),
            WhileItRuns = watch =>
            {
                watch.Placed([new LegPlace("native", InACopy: true), new LegPlace("here", InACopy: false)]);
                watch.CopyMade("native");
                watch.Ended(new LegEntry { Leg = "here", Verdict = LegVerdict.Passed });
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])));
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Memory));
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Taken));
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Ended));
                watch.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed });
            },
        };
        var said = new Said();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path, said), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(HarnessExit.Success, result.Exit);
        Assert.Equal([new FlowLeg("native", LegVerdict.Passed), new FlowLeg("here", LegVerdict.Passed)], result.Legs);

        // The machine held the step once every leg still to run waited at it - each cause as it began, the queue's with
        // who stands ahead - and let it go on as its leg started.
        Assert.Equal(
            [
                "placed native in a copy", "placed here in the tree", "every leg placed", "copy of native made", "here ended",
                $"held on {FlowWaits.MachineQueue}, behind heavy: local/src/other", $"held on {FlowWaits.MachineMemory}", "a leg runs", "native ended",
            ],
            said.Events);

        // What each leg did is the attempt's: its time, how long its machine held it, each phase and its digest's counts.
        Assert.Equal(
            JsonSerializer.Serialize<IReadOnlyList<FlowStepLeg>>(
            [
                new FlowStepLeg("native", "passed", 90, 42.5, [new FlowStepPhase("configure", 20), new FlowStepPhase("build", 65)], 0, 3, 0, 1),
                new FlowStepLeg("here", "passed"),
            ]),
            JsonSerializer.Serialize(result.Attempt!.Legs));
        Assert.Equal(
            """{"passed":true,"exitCode":0,"verdicts":[{"leg":"native","verdict":"passed"},{"leg":"here","verdict":"passed"}],"red":[],"runDirectory":"/runs/r","isolation":{"mode":"required","none":"the test asked none"}}""",
            result.Output!.ToJsonString());

        var step = (await LayoutAsync(harness, repository)).InstanceDirectory("checks", agent: null);
        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepLedgerFileName)))!;
        Assert.Equal(["native", "here"], ledger["legs"]!.AsArray().Select(leg => leg!["leg"]!.GetValue<string>()));
        Assert.False(Directory.Exists(Path.Combine(step, OrchestratorLayout.StepLogsDirectoryName)));
    }

    /// <summary>
    /// A leg step runs its legs under a process scope of its own - what they start bound is apart from the engine's
    /// terminal, and recorded while it runs - whose records are kept in the step's own directory, a run's step's and an
    /// agent's alike, so the next command over the run ends what a killed engine left.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegStep_RunsItsLegsUnderAProcessScope_RecordingInItsOwnDirectory(bool inAnAgent)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = inAnAgent ? (await AgentAsync(harness, repository)).Layout : await LayoutAsync(harness, repository);
        var legs = new FakeLegs();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = inAnAgent ? "make" : null };

        var result = await runner.RunAsync(Run(step, repository.Path, worksIn: inAnAgent ? "a1" : null), Token);

        Assert.True(result.Passed, result.Error);

        var record = Assert.IsType<ProcessScope>(legs.Scope).Record();
        var file = OrchestratorLayout.ChildFile(layout.InstanceDirectory("checks", inAnAgent ? "a1" : null), Environment.ProcessId);

        record.Placed(Environment.ProcessId, started: null, TestHost.AssemblyProgram, group: true);

        Assert.True(File.Exists(file), $"the scope's record is not at '{file}'");
        Assert.True(JsonNode.DeepEquals(JsonValue.Create(true), JsonNode.Parse(File.ReadAllText(file))!["group"]), File.ReadAllText(file));

        record.Ended();

        Assert.False(File.Exists(file));
    }

    /// <summary>
    /// A step in an agent's worktree runs its legs there and keeps, whole, the log of each red leg's phase that did not
    /// pass as it is on this machine - a leg's this machine ran, and a host's its run brought back - inside the agent's
    /// directory: not a green leg's, not a phase that passed, not a host's whose log could not be brought back. On the
    /// main tree the same legs leave the ledger alone.
    /// </summary>
    [Fact]
    public async Task InAnAgentsWorktree_EachRedLegsFailingLog_IsKept()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, worktree) = await AgentAsync(harness, repository);

        var logs = repository.Combine("logs");
        Directory.CreateDirectory(logs);
        string Log(string name, string text)
        {
            var file = Path.Combine(logs, name);
            File.WriteAllText(file, text);
            return file;
        }

        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry
                    {
                        Leg = "native",
                        Verdict = LegVerdict.Failed,
                        TailPhase = "test",
                        LogTail = ["boom"],
                        Logs = [new PhaseLogFile("build", Log("native.build", "built\n")), new PhaseLogFile("test", Log("native.test", "a test failed\nboom\n"))],
                    },
                    new LegEntry { Leg = "green", Verdict = LegVerdict.Passed, Logs = [new PhaseLogFile("test", Log("green.test", "ok\n"))] },
                    new LegEntry { Leg = "far", Verdict = LegVerdict.Failed, TailPhase = "test", HostRunId = RunId.New(), Logs = [new PhaseLogFile("test", Log("far.test", "on the host\n"))] },
                    new LegEntry
                    {
                        Leg = "brought",
                        Verdict = LegVerdict.Failed,
                        TailPhase = "test",
                        HostRunId = RunId.New(),
                        Logs = [new PhaseLogFile("test", "~/copies/app/.harness-config/runs/r/brought/test.log")],
                        LogBroughtBack = Log("brought.test", "a test failed there\n"),
                    },
                ],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = "make" };

        var result = await runner.RunAsync(Run(step, repository.Path, worksIn: "a1"), Token);

        Assert.Equal(worktree, legs.Asked.Single().Directory);
        Assert.Equal(["native", "far", "brought"], result.Output!["red"]!.AsArray().Select(red => red!["leg"]!.GetValue<string>()));
        var kept = Path.Combine(layout.InstanceDirectory("checks", "a1"), OrchestratorLayout.StepLogsDirectoryName);
        Assert.Equal(["brought.test.log", "native.test.log"], Directory.EnumerateFiles(kept).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("a test failed\nboom\n", File.ReadAllText(Path.Combine(kept, "native.test.log")));
        Assert.Equal("a test failed there\n", File.ReadAllText(Path.Combine(kept, "brought.test.log")));
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory("checks", "a1"), OrchestratorLayout.StepLedgerFileName)));

        // Each red entry names the log its digest's ranges number, one read away: the copy the step kept - a host's
        // brought back among them - and none for a host's whose log could not be brought back.
        Assert.Equal(
            [Path.Combine(kept, "native.test.log"), null, Path.Combine(kept, "brought.test.log")],
            result.Output!["red"]!.AsArray().Select(red => red!["log"]?.GetValue<string>()));

        var onMain = await runner.RunAsync(Run(step with { Name = "main-checks", In = null }, repository.Path), Token);

        Assert.Equal(repository.Path, legs.Asked[^1].Directory);
        Assert.Equal(HarnessExit.CommandFailed, onMain.Exit);
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory("main-checks", null), OrchestratorLayout.StepLedgerFileName)));
        Assert.False(Directory.Exists(Path.Combine(layout.InstanceDirectory("main-checks", null), OrchestratorLayout.StepLogsDirectoryName)));

        // On the main tree, where no copy is kept, the log its run's records hold.
        Assert.Equal(Path.Combine(logs, "native.test"), onMain.Output!["red"]![0]!["log"]!.GetValue<string>());
    }

    /// <summary>
    /// Where the run keeps a graph of the tree a leg step's legs ran in, each red leg's digest is joined to the declarations
    /// the graph holds at its places in the tree, checked first by the files they name: the first error's symbol is the
    /// member enclosing its line - its kind, its qualified name and its handle in the view - a frame of a failure's stack in
    /// the tree is rendered with it, a frame outside the tree as printed, and the ledger the step keeps holds the same. A
    /// run that keeps no graph says none, and the step makes none for it.
    /// </summary>
    [Fact]
    public async Task ARedLegsDigest_IsJoinedToTheDeclarationsOfTheRunsGraph_WhereTheRunKeepsOne()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        repository.WriteFile(
            "src/Store.cs",
            "namespace App;\n\npublic sealed class Store\n{\n    public int Load(string name)\n    {\n        var found = 0;\n        return found + x;\n    }\n}\n");
        await harness.CommitAllAsync(repository.Path, "the store", Token);

        var digest = ResultDigest.Of(
            [new Diagnostic("csc", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Store.cs", 8, 24)],
            [
                new TestFailure(
                    "xunit",
                    "App.Tests.StoreTests.Loads",
                    Exception: new ExceptionRecord(
                        "System.InvalidOperationException",
                        "no record",
                        [
                            new StackFrame("at App.Store.Load(String name) in src/Store.cs:line 7", "src/Store.cs", 7, Symbol: "App.Store.Load", InTree: true),
                            new StackFrame("at System.Linq.Enumerable.First()", Symbol: "System.Linq.Enumerable.First"),
                        ],
                        [])),
            ],
            []);
        // A leg in the tree itself, which built the file as the tree holds it.
        var built = new WorkedTree(repository.Path) { Built = new Dictionary<string, FileContent> { ["src/Store.cs"] = FileContent.Of(File.ReadAllBytes(repository.Combine("src/Store.cs"))) } };
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Digest = digest, Tree = built }], HarnessExit.CommandFailed, "a leg failed"),
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var layout = await LayoutAsync(harness, repository);

        var ungraphed = await runner.RunAsync(Run(new WorkflowStep { Name = "plain", Type = "build" }, repository.Path), Token);

        Assert.Null(ungraphed.Output!["red"]![0]!["digest"]!["first"]!["symbol"]);
        Assert.False(File.Exists(layout.GraphManifestFile));

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        await harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(context, new FlowRunPlace(repository.Path, "r1", null, Flow), "test"), Token);
        var view = new DssHarness.Core.Codebase.CodebaseGraphQueries((await harness.CodebaseGraph.ReadOnlyAsync(layout, null, Token))!);
        var load = view.AtLine("src/Store.cs", 8)!;
        var said = $"member App.Store.Load {load.Handle}";

        var graphed = await runner.RunAsync(Run(new WorkflowStep { Name = "graphed", Type = "build" }, repository.Path), Token);

        // The graph's own answer at the place, named as the join names it: a member, its qualified name, its handle.
        Assert.Equal(("member", "App.Store.Load"), (load.Kind, load.Qualified));
        var entry = graphed.Output!["red"]![0]!;
        Assert.Equal(said, entry["digest"]!["first"]!["symbol"]!.GetValue<string>());
        Assert.Equal(
            [$"at App.Store.Load(String name) in src/Store.cs:line 7 [{said}]", "at System.Linq.Enumerable.First()"],
            entry["digest"]!["failures"]![0]!["stack"]!.AsArray().Select(line => line!.GetValue<string>()));

        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(layout.InstanceDirectory("graphed", null), OrchestratorLayout.StepLedgerFileName)))!;
        var kept = ledger["legs"]![0]!["digest"]!;
        Assert.Equal(said, kept["diagnostics"]![0]!["symbol"]!.GetValue<string>());
        Assert.Equal($"App.Store.Load [{said}]", kept["failures"]![0]!["exception"]!["stack"]![0]!["symbol"]!.GetValue<string>());
    }

    /// <summary>
    /// A red leg's place is joined to a declaration only where its file holds what the leg built: the step lets its tree go
    /// once its legs' copies are made, so a fold may write a file while they work, and the graph reads the tree as it is
    /// when it is asked. A file written after the copy was made - a method put at the top of its class, so the line the
    /// build named is another declaration's now - says no declaration at its places, never the new code's, in the entry a
    /// model reads and the ledger the step keeps alike; a file the tree holds as the copy was made of it is joined.
    /// </summary>
    [Fact]
    public async Task APlaceWhoseFileWasWrittenAfterItsLegsCopyWasMade_IsJoinedToNoDeclaration()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: true));
        const string Store = "namespace App;\n\npublic sealed class Store\n{\n    public int Load(string name)\n    {\n        var found = 0;\n        return found + x;\n    }\n}\n";
        const string Other = "namespace App;\n\npublic sealed class Other\n{\n    public int Run()\n    {\n        return y;\n    }\n}\n";
        repository.WriteFile("src/Store.cs", Store);
        repository.WriteFile("src/Other.cs", Other);
        await harness.CommitAllAsync(repository.Path, "the store", Token);

        var layout = await LayoutAsync(harness, repository);
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        await harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(context, new FlowRunPlace(repository.Path, "r1", null, Flow), "test"), Token);
        var run = new DssHarness.Core.Codebase.CodebaseGraphQueries((await harness.CodebaseGraph.ReadOnlyAsync(layout, null, Token))!).AtLine("src/Other.cs", 7)!;

        // The copy was made of the tree as it was read: both files as committed.
        var line = new LegEntry
        {
            Leg = "native",
            Verdict = LegVerdict.Failed,
            TailPhase = "build",
            Tree = new WorkedTree(repository.Combine(".legs", "native"))
            {
                CopyOf = repository.Path,
                Built = new Dictionary<string, FileContent>
                {
                    ["src/Store.cs"] = FileContent.Of(System.Text.Encoding.UTF8.GetBytes(Store)),
                    ["src/Other.cs"] = FileContent.Of(System.Text.Encoding.UTF8.GetBytes(Other)),
                },
            },
            Digest = ResultDigest.Of(
                [
                    new Diagnostic("csc", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Store.cs", 8, 24),
                    new Diagnostic("csc", "error", "CS0103", "The name 'y' does not exist in the current context", "src/Other.cs", 7, 16),
                ],
                [],
                []),
        };
        var legs = new FakeLegs
        {
            Answer = Result([line], HarnessExit.CommandFailed, "a leg failed"),
            WhileItRuns = watch =>
            {
                watch.Placed([new LegPlace("native", InACopy: true)]);
                watch.CopyMade("native");

                // A fold lands while the leg works in its copy: its line 8 is the new method's now.
                repository.WriteFile("src/Store.cs", Store.Replace("{\n    public int Load", "{\n    public void Validate()\n    {\n        Check();\n    }\n\n    public int Load", StringComparison.Ordinal));
                watch.Ended(line);
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "graphed", Type = "build" }, repository.Path), Token);

        // The written file's place names nothing; the other is joined to the declaration the graph holds at it.
        var entry = result.Output!["red"]![0]!["digest"]!;
        Assert.Null(entry["first"]!["symbol"]);
        Assert.Equal(
            [null, $"member App.Other.Run {run.Handle}"],
            JsonNode.Parse(File.ReadAllText(Path.Combine(layout.InstanceDirectory("graphed", null), OrchestratorLayout.StepLedgerFileName)))!["legs"]![0]!["digest"]!["diagnostics"]!
                .AsArray()
                .Select(diagnostic => diagnostic!["symbol"]?.GetValue<string>()));
    }

    /// <summary>
    /// A file written while the graph is asked may have been read as written: a place is joined only where its file holds
    /// what the leg built both as the graph is asked and once it has answered, so a file written in between says no
    /// declaration at its places, whatever the graph answered of it, and a file that held still is joined.
    /// </summary>
    [Fact]
    public async Task AFileWrittenWhileTheGraphIsAsked_IsJoinedToNoDeclaration()
    {
        using var tree = new TempDirectory();
        var harness = new HarnessFactory();
        var store = tree.WriteFile("src/Store.cs", "class Store {}\n");
        var other = tree.WriteFile("src/Other.cs", "class Other {}\n");
        var line = new LegEntry
        {
            Leg = "native",
            Verdict = LegVerdict.Failed,
            TailPhase = "build",
            Tree = new WorkedTree(tree.Path)
            {
                Built = new Dictionary<string, FileContent>
                {
                    ["src/Store.cs"] = FileContent.Of(File.ReadAllBytes(store)),
                    ["src/Other.cs"] = FileContent.Of(File.ReadAllBytes(other)),
                },
            },
            Digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1), new Diagnostic("csc", "error", "CS0103", "y", "src/Other.cs", 1, 1)], [], []),
        };
        IReadOnlyList<string>? asked = null;
        var request = new FlowStepLegsRequest(new HarnessConfig(), tree.Path, tree.Path, tree.Combine("step"), tree.Combine("step"), RedLogs: false, "'checks'", "build")
        {
            Declarations = (files, _) =>
            {
                asked = files;

                // A fold writes the file while the graph reads it.
                File.WriteAllText(store, "class Validate {}\nclass Store {}\n");
                return Task.FromResult<Func<string, int, EnclosingDeclaration?>?>((file, _) => new EnclosingDeclaration("type", file, "h1"));
            },
        };

        var ran = await new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation())
            .RunAsync(request, watch: null, (_, _) => Task.FromResult(Result([line], HarnessExit.CommandFailed, "a leg failed")), Token);

        // Both were asked, each holding what the leg built as the graph was asked; only the one that held still is joined.
        Assert.Equal(["src/Store.cs", "src/Other.cs"], asked);
        Assert.Equal([null, "type src/Other.cs h1"], ran.Result!.Report.Lines.Single().Digest!.Diagnostics.Select(diagnostic => diagnostic.Symbol));
    }

    /// <summary>
    /// Of a red leg whose tests ran in shards, a step keeps the log of each that did not pass - one process of a shard's -
    /// and the entry names each such shard beside the leg's own phase, tail and log, with its verdict, why, every unit it
    /// did not report, every test it reported and was not dealt, and its own log. A shard whose process never started has
    /// none; no other leg's entry has the key.
    /// </summary>
    [Fact]
    public async Task EachShardThatDidNotPass_IsInTheRedEntry_WithItsOwnLogKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        PhaseLogFile Log(string phase) => new(phase, temp.WriteFile($"run/linux/{phase}.log", $"{phase} said\n"));
        var shards = new LegShards(
            4,
            null,
            8,
            [
                new LegShard(1, 4, 2, 2, 1, "passed"),
                new LegShard(2, 4, 2, 2, 1, "failed", "test.s2of4.2 exited 1", Phase: "test.s2of4.2"),
                new LegShard(
                    3,
                    4,
                    2,
                    2,
                    1,
                    "failed",
                    "test.s3of4 exited 139; it did not report 1",
                    ["Parsing"],
                    "test.s3of4",
                    Undealt: [new UndealtTest("Numbers.Late"), new UndealtTest("Numbers.Round", "s1of4")]),
                new LegShard(4, 4, 2, 2, 0, "not-admitted", "no slot"),
            ],
            "94631fb7167375ad");
        var red = new LegEntry
        {
            Leg = "linux",
            Verdict = LegVerdict.Failed,
            TailPhase = "test.s2of4.2",
            LogTail = ["boom"],
            Logs = [Log("test.s1of4"), Log("test.s2of4"), Log("test.s2of4.2"), Log("test.s3of4")],
            Shards = shards,
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: true, "'checks'", "test");
        var kept = temp.Combine("step", OrchestratorLayout.StepLogsDirectoryName);

        var ran = await legs.RunAsync(
            request,
            watch: null,
            (_, _) => Task.FromResult(Result([red, red with { Leg = "whole", Shards = null, TailPhase = null }], HarnessExit.CommandFailed, "a leg failed")),
            Token);
        var entries = LegStepRunner.Output(ran.Result!, arms: false, (line, phase) => legs.LogOf(line, phase, request))["red"]!.AsArray();

        Assert.Equal(
            ["linux.test.s2of4.2.log", "linux.test.s3of4.log"],
            Directory.EnumerateFiles(kept).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("test.s3of4 said\n", File.ReadAllText(Path.Combine(kept, "linux.test.s3of4.log")));
        Assert.Equal(Path.Combine(kept, "linux.test.s2of4.2.log"), entries[0]!["log"]!.GetValue<string>());
        Assert.Equal(
            [
                ("s2of4", "failed", "test.s2of4.2 exited 1", "", "", Path.Combine(kept, "linux.test.s2of4.2.log")),
                (
                    "s3of4",
                    "failed",
                    "test.s3of4 exited 139; it did not report 1",
                    "Parsing",
                    "Numbers.Late (never listed),Numbers.Round (dealt to s1of4)",
                    Path.Combine(kept, "linux.test.s3of4.log")),
                ("s4of4", "not-admitted", "no slot", "", "", null),
            ],
            entries[0]!["shards"]!.AsArray().Select(shard => (
                shard!["shard"]!.GetValue<string>(),
                shard["verdict"]!.GetValue<string>(),
                shard["detail"]!.GetValue<string>(),
                string.Join(',', shard["unreported"]!.AsArray().Select(unit => unit!.GetValue<string>())),
                string.Join(',', shard["undealt"]!.AsArray().Select(test => test!.GetValue<string>())),
                shard["log"]?.GetValue<string>())));
        Assert.False(entries[1]!.AsObject().ContainsKey("shards"));
        Assert.False(entries[0]!.AsObject().ContainsKey("whole"));
    }

    /// <summary>
    /// Of a red leg whose shards each passed and were not shown to run what its whole command does, the entry says so: what
    /// the command came to, every test either side ran that the other did not, and its log, kept as each red phase's is. One
    /// whose shards were shown to has nothing of it, whatever else the leg is red for. Both hold to the step's output schema.
    /// </summary>
    [Fact]
    public async Task AWholeCommandItsShardsWereNotShownToRun_IsInTheRedEntry_WithItsLogKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var log = new PhaseLogFile("test.whole", temp.WriteFile("run/linux/test.whole.log", "whole said\n"));
        var held = new LegShards(2, null, 2, [new LegShard(1, 2, 1, 1, 1, "passed"), new LegShard(2, 2, 1, 1, 1, "passed")], "94631fb7167375ad", Whole: new LegWhole(2, 1, "passed"));
        var red = new LegEntry
        {
            Leg = "linux",
            Verdict = LegVerdict.Failed,
            Detail = "they differ",
            TailPhase = "test.whole",
            LogTail = ["boom"],
            Logs = [log],
            Shards = held with { Whole = new LegWhole(3, 1, "failed", "they differ", ["Late"], ["Early", "Other"], "test.whole") },
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: true, "'checks'", "test");

        var ran = await legs.RunAsync(
            request,
            watch: null,
            (_, _) => Task.FromResult(Result([red, red with { Leg = "held", Shards = held, TailPhase = null }], HarnessExit.CommandFailed, "a leg failed")),
            Token);
        var output = LegStepRunner.Output(ran.Result!, arms: false, (line, phase) => legs.LogOf(line, phase, request));
        var kept = Path.Combine(temp.Combine("step", OrchestratorLayout.StepLogsDirectoryName), "linux.test.whole.log");
        var whole = output["red"]![0]!["whole"]!;

        Assert.Equal("whole said\n", File.ReadAllText(kept));
        Assert.Equal(("failed", "they differ", kept), (whole["verdict"]!.GetValue<string>(), whole["detail"]!.GetValue<string>(), whole["log"]!.GetValue<string>()));
        Assert.Equal(["Late"], whole["missed"]!.AsArray().Select(test => test!.GetValue<string>()));
        Assert.Equal(["Early", "Other"], whole["added"]!.AsArray().Select(test => test!.GetValue<string>()));
        Assert.Empty(output["red"]![0]!["shards"]!.AsArray());
        Assert.False(output["red"]![1]!.AsObject().ContainsKey("whole"));

        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!, output));
    }

    /// <summary>
    /// A red leg a host ran is as reachable as one this machine ran: its digest holds a ctest failure read from the
    /// console, which says no more than the test's status, and the assertion the test printed - typed by no parser - is in
    /// the log its run brought back to this machine, which the entry names as its log; at the line range its first failure
    /// gives, one read away, so no raw line goes beside the digest.
    /// </summary>
    [Fact]
    public void ARedLegAHostRan_NamesTheLogItsRunBroughtBack_TheAssertionOneReadAway()
    {
        using var records = new TempDirectory();
        var harness = new HarnessFactory();
        const string Assertion = "check.c:9: expected 2 records, found 3";
        var log = records.WriteFile(
            "folds/test.log",
            $"Test project /home/u/copies/app/build\n    Start 3: folds_duplicates\n3/3 Test #3: folds_duplicates .................***Failed    0.01 sec\n{Assertion}\n\n67% tests passed, 1 tests failed out of 3\n");
        var line = new LegEntry
        {
            Leg = "folds",
            Verdict = LegVerdict.Failed,
            Detail = "1 test failed",
            TailPhase = "test",
            LogTail = ["3/3 Test #3: folds_duplicates .................***Failed    0.01 sec", Assertion, string.Empty, "67% tests passed, 1 tests failed out of 3"],
            HostRunId = RunId.New(),
            Records = "~/copies/app/.harness-config/runs/r/folds",
            Logs = [new PhaseLogFile("test", "~/copies/app/.harness-config/runs/r/folds/test.log")],
            LogBroughtBack = log,
            Digest = ResultDigest.Of([], [new TestFailure("ctest", "folds_duplicates", Log: (3, 4))], []),
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), records.Path, records.Path, records.Path, records.Path, RedLogs: false, "'checks'", "build");

        var red = LegStepRunner.Output(Result([line], HarnessExit.CommandFailed, "a leg failed"), arms: false, (ran, phase) => legs.LogOf(ran, phase, request))["red"]!.AsArray().Single()!;

        Assert.Equal(log, red["log"]!.GetValue<string>());
        Assert.Empty(red["tail"]!.AsArray());

        var range = red["digest"]!["first"]!["log"]!.AsArray().Select(number => number!.GetValue<int>()).ToList();

        Assert.Equal(
            ["3/3 Test #3: folds_duplicates .................***Failed    0.01 sec", Assertion],
            File.ReadAllLines(red["log"]!.GetValue<string>())[(range[0] - 1)..range[1]]);
    }

    /// <summary>
    /// A red leg a host ran whose log could not be brought back has no log on this machine to read: the entry names none,
    /// and its digest - a ctest failure that says no more than the test's status - goes with the phase's last lines whole
    /// beside it, so the assertion the test printed, which no parser typed, is in what a model is handed, once.
    /// </summary>
    [Fact]
    public void ARedLegAHostRanWhoseLogWasNotBroughtBack_HandsItsLastLinesBesideTheDigest()
    {
        using var records = new TempDirectory();
        var harness = new HarnessFactory();
        const string Assertion = "check.c:9: expected 2 records, found 3";
        IReadOnlyList<string> tail = ["3/3 Test #3: folds_duplicates .................***Failed    0.01 sec", Assertion, string.Empty, "67% tests passed, 1 tests failed out of 3"];
        var line = new LegEntry
        {
            Leg = "folds",
            Verdict = LegVerdict.Failed,
            Detail = "1 test failed",
            TailPhase = "test",
            LogTail = tail,
            HostRunId = RunId.New(),
            Records = "~/copies/app/.harness-config/runs/r/folds",
            Logs = [new PhaseLogFile("test", "~/copies/app/.harness-config/runs/r/folds/test.log")],
            Digest = ResultDigest.Of([], [new TestFailure("ctest", "folds_duplicates", Log: (3, 4))], []),
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), records.Path, records.Path, records.Path, records.Path, RedLogs: false, "'checks'", "build");

        var red = LegStepRunner.Output(Result([line], HarnessExit.CommandFailed, "a leg failed"), arms: false, (ran, phase) => legs.LogOf(ran, phase, request))["red"]!.AsArray().Single()!;

        Assert.Null(red["log"]);
        Assert.Equal(tail, red["tail"]!.AsArray().Select(said => said!.GetValue<string>()));
        Assert.Equal("ctest folds_duplicates", red["digest"]!["first"]!["said"]!.GetValue<string>());
    }

    /// <summary>
    /// A leg step keeps its ledger as its legs' run goes - naming the run and its records as the run begins, and every
    /// line so far as each leg ends - so a crash while the legs work leaves the step where their run stands: the account a
    /// resume reads holds each leg that had ended, its phases among it, and closes where the run's own records last moved;
    /// before any leg ended, where the ledger was written. The run's end writes the ledger whole over it.
    /// </summary>
    [Fact]
    public async Task ALegStepsLedger_IsKeptAsItsLegsRun_SoACrashIsReadWhereTheirWorkStopped()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var records = repository.Combine("legs-run");
        var moved = new DateTime(2030, 1, 2, 9, 30, 0, DateTimeKind.Utc);
        var linux = new LegEntry
        {
            Leg = "linux",
            Verdict = LegVerdict.Failed,
            Duration = TimeSpan.FromSeconds(90),
            Phases = [new PhaseRecord("configure", TimeSpan.FromSeconds(12), false), new PhaseRecord("build", TimeSpan.FromSeconds(78), false)],
            TailPhase = "build",
            Digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared", "src/a.c", 3)], [], []),
        };
        var step = new WorkflowStep { Name = "checks", Type = "build" };
        var run = Run(step, repository.Path);
        var ledger = Path.Combine(layout.InstanceDirectory("checks", agent: null), OrchestratorLayout.StepLedgerFileName);
        FlowCutAttempt? begun = null;
        DateTime? begunWritten = null;
        FlowCutAttempt? midway = null;
        var legs = new FakeLegs
        {
            Answer = Result([linux, new LegEntry { Leg = "windows", Verdict = LegVerdict.Passed }], HarnessExit.CommandFailed, "a leg failed"),
            WhileItRuns = watch =>
            {
                watch.Began(RunId.New(), records);
                begun = LegStepRunner.CutAccountOf(harness.FileSystem, layout, run);
                begunWritten = File.GetLastWriteTimeUtc(ledger);

                watch.Placed([new LegPlace("linux", InACopy: false), new LegPlace("windows", InACopy: false)]);
                watch.Ended(linux);

                // The other leg works on: its log is written after the first leg's line was kept.
                var working = Path.Combine(records, "windows", "build.log");
                Directory.CreateDirectory(Path.GetDirectoryName(working)!);
                File.WriteAllText(working, "compiling\n");
                File.SetLastWriteTimeUtc(working, moved);
                midway = LegStepRunner.CutAccountOf(harness.FileSystem, layout, run);
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(run, Token);

        Assert.Equal(HarnessExit.CommandFailed, result.Exit);

        // As the legs' run began: no leg had ended, and nothing of the run had moved since the ledger named it.
        Assert.Null(begun!.Account.Legs);
        Assert.Empty(begun.Turns);
        Assert.Equal(new DateTimeOffset(begunWritten!.Value, TimeSpan.Zero), begun.EndedAt);

        // While the second leg worked: the first leg's line whole, its phases and its digest's counts, and the attempt
        // closed where the second leg's log last moved.
        Assert.Equal(1, midway!.Account.N);
        Assert.Equal([new FlowStepLeg("linux", "failed", 90.0, null, [new FlowStepPhase("configure", 12.0), new FlowStepPhase("build", 78.0)], 1, 0, 0, 0)], midway.Account.Legs);
        Assert.Equal(new DateTimeOffset(moved), midway.EndedAt);

        // The run's end writes it whole: every leg's line, and the run's own verdict.
        var whole = LedgerDocument.Read(File.ReadAllText(ledger))!;

        Assert.Equal(["linux", "windows"], whole.Legs!.Select(leg => leg.Leg));
        Assert.Equal("failed", whole.Verdict);
    }

    /// <summary>
    /// A ledger whose line holds no digest's shape is no account of a cut attempt: a digest that says it left out what its
    /// counts and what it holds do not make is refused by the digest's own reader, so nothing of the attempt is read from
    /// it - its counts are never taken as they stand - and the engine closes the attempt as it closes one that kept no
    /// record of its own.
    /// </summary>
    [Fact]
    public async Task ALedgerWhoseDigestDoesNotRead_IsNoAccountOfTheCutAttempt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var directory = layout.InstanceDirectory("checks", agent: null);
        var report = LedgerReport.From(
            [new LegEntry { Leg = "linux", Verdict = LegVerdict.Failed, Digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared")], [], []) }],
            durationWarningFactor: 0);
        var document = JsonNode.Parse(report.ToJson(cancelled: false, unfinished: []))!;

        // Said to have left out five diagnostics it neither holds nor counts: what no digest is.
        document["legs"]![0]!["digest"]!["leftOut"]!["diagnostics"] = 5;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepLedgerFileName), document.ToJsonString() + "\n");

        Assert.Null(LegStepRunner.CutAccountOf(harness.FileSystem, layout, Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path)));
    }

    /// <summary>
    /// A ledger whose line says a choice of its tests that cannot be is an account of the cut attempt all the same, that
    /// leg read as one the harness failed: never dropped, so the attempt is never closed as one that kept no record.
    /// </summary>
    [Fact]
    public async Task ALedgerWhoseLineSaysAChoiceThatCannotBe_IsAnAccount_ThatLegPoisoned()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var directory = layout.InstanceDirectory("checks", agent: null);
        var unit = new DssHarness.Core.Testing.Affected.AffectedUnit("Shop.CartTests", DssHarness.Core.Testing.Affected.AffectedSources.Named, [], [], []);
        var report = LedgerReport.From(
            [new LegEntry { Leg = "linux", Verdict = LegVerdict.Passed, Affected = new("linux", 1, [unit, unit], [], false, []) }],
            durationWarningFactor: 0);

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepLedgerFileName), report.ToJson(cancelled: false, unfinished: []) + "\n");

        var cut = LegStepRunner.CutAccountOf(harness.FileSystem, layout, Run(new WorkflowStep { Name = "checks", Type = "test" }, repository.Path));

        Assert.Equal(["linux poisoned"], cut!.Account.Legs!.Select(leg => $"{leg.Leg} {leg.Verdict}"));
    }

    /// <summary>
    /// The logs a step keeps are its last attempt's alone, each found and kept as its phase's log is named - a runner's
    /// step whose name holds a character a path cannot carry among them - and an attempt whose legs all passed keeps none,
    /// whatever the attempt before it kept.
    /// </summary>
    [Fact]
    public async Task TheKeptLogs_AreTheLastAttemptsAlone_NamedAsTheirPhasesLogsAre()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, _) = await AgentAsync(harness, repository);
        var file = repository.Combine("native.step (2-2).log");
        File.WriteAllText(file, "the second line failed\n");
        var red = new FakeLegs
        {
            Answer = Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "step (2/2)", LogTail = ["the second line failed"], Logs = [new PhaseLogFile("step (2-2)", file)] }],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var step = new WorkflowStep { Name = "shape", Type = "build", In = "make" };
        var kept = Path.Combine(layout.InstanceDirectory("shape", "a1"), OrchestratorLayout.StepLogsDirectoryName);

        var failed = await new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, red, new TestIsolation(), harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, worksIn: "a1"), Token);

        Assert.Equal("step (2/2)", failed.Output!["red"]![0]!["phase"]!.GetValue<string>());
        Assert.Equal(["native.step (2-2).log"], Directory.EnumerateFiles(kept).Select(Path.GetFileName));
        Assert.Equal("the second line failed\n", File.ReadAllText(Path.Combine(kept, "native.step (2-2).log")));

        var passed = await new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, new FakeLegs(), new TestIsolation(), harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, worksIn: "a1"), Token);

        Assert.True(passed.Passed, passed.Error);
        Assert.False(Directory.Exists(kept));
    }

    /// <summary>
    /// A workflow's run step, run by the tool's own registrations as run-orchestrator runs it: its leg works in a copy of
    /// its own and the step's record says the tree was let go once the copy was made; its output answers the leg's verdict
    /// and the isolation its leg's work was held to, and its ledger is kept beside it. Isolation is not its subject, so
    /// its legs are asked none (<see cref="TestIsolation"/>) - which no configuration can ask of a leg step, and so no CLI
    /// a test starts - and nothing of the account's is written: no record of what a launch's work writes, no lock of a
    /// place.
    /// </summary>
    [Fact]
    public async Task ARunOfAWorkflow_RunsItsLegStep_AndRecordsTheTreeLetGo()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: true, workflow: "flow"));
        TestAdvice.WriteWorkflow(repository, "flow", """
            name: flow
            steps:
              - name: probe
                type: run
                runner: probe
            """);
        var said = new StringWriter();
        var told = new StringWriter();
        var host = new DssHarnessHost((asked, operation) => TestRegistrations.Of(asked, operation, output: _ => new Core.Output.ConsoleHarnessOutput(said, told, verbose: false))
            .Replace(ServiceDescriptor.Singleton<IAgentIsolation>(new TestIsolation()))
            .BuildServiceProvider());
        var session = host.Begin(new SessionOptions { Command = FlowService.RunCommand, Directory = repository.Path, Prompting = false, BeginsRun = true });
        CommandCompletion run;

        await using (session)
        {
            run = await session.RunAsync((scope, token) => scope.Use<IFlowService>().RunAsync(scope.Directory, "flow", run: "r1", inputs: null, json: false, cancellationToken: token), Token);
        }

        Assert.True(run.ExitCode == HarnessExit.Success, $"{run.ExitCode}: {said}{told}");

        var step = (await LayoutAsync(harness, repository)).InstanceDirectory("probe", agent: null);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepRecordFileName)))!;
        var output = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepOutputFileName)))!;
        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepLedgerFileName)))!;

        Assert.Equal("Done", record["state"]!.GetValue<string>());
        Assert.True(record["copied"]!.GetValue<bool>());
        Assert.Equal("""[{"leg":"native","verdict":"passed"}]""", output["verdicts"]!.ToJsonString());
        Assert.Equal($$"""{"mode":"required","none":"{{TestIsolation.NotAsked}}"}""", output["isolation"]!.ToJsonString());
        Assert.Equal("passed", ledger["legs"]![0]!["verdict"]!.GetValue<string>());
    }

    /// <summary>
    /// Where this machine has no isolation, a leg step under required runs no leg - refused 14, why, then the remedy - and
    /// under preferred runs them, answering the isolation it ran under. Each leg's own is asked of the tree it works in, its
    /// records written, and a sweep's of the workers it makes beside them.
    /// </summary>
    [Fact]
    public async Task WithNoIsolation_ALegStepIsRefusedUnderRequired_AndRunsSayingItUnderPreferred()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var none = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        var step = new WorkflowStep { Name = "checks", Type = "build" };

        var refused = await new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, none, harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path), Token);

        Assert.Equal(
            (false, HarnessExit.ToolMissing, "'checks' is refused: agentPolicy.isolation is \"required\" and bubblewrap is not here, so nothing the agents wrote is built, tested or run here; install it. Nothing was run."),
            (refused.Passed, refused.Exit, refused.Error));
        Assert.Empty(legs.Asked);
        Assert.Equal(IsolatedExecution.Legs, Assert.Single(none.Executions).Kind);
        Assert.Equal([repository.Path], none.Executions[0].WritableRoots);

        var (preferring, preferred) = await RepositoryAsync(Config(localCopy: false, isolation: "preferred"));
        var ran = await new BuildStepRunner(preferring.ContextLoader, preferring.Platform, preferring.OrchestrationStore, preferring.FileSystem, preferring.Output, preferring.ChildSessions, legs, none, preferring.GraphSyncs)
            .RunAsync(Run(step, preferred.Path), Token);

        Assert.True(ran.Passed, ran.Error);
        Assert.Equal("""{"mode":"preferred","none":"bubblewrap is not here"}""", ran.Output!["isolation"]!.ToJsonString());

        var sweeping = new TestIsolation();
        _ = await new SweepStepRunner(preferring.ContextLoader, preferring.Platform, preferring.OrchestrationStore, preferring.FileSystem, preferring.Output, preferring.ChildSessions, legs, sweeping, preferring.WorktreeService, preferring.GraphSyncs)
            .RunAsync(Run(new WorkflowStep { Name = "arms", Type = "check-mutations" }, preferred.Path), Token);
        var copy = Path.Combine(preferred.Path, HarnessLayout.LegsDirectoryName, "a-copy");
        var actionBuild = Path.Combine(copy, HarnessLayout.ActionBuildRelative("probe", "r9", "native"));
        _ = await legs.Asked[^1].Isolation!.ForLegAsync(copy, [], Token);
        _ = await legs.Asked[^2].Isolation!.ForLegAsync(copy, [], Token);

        Assert.Equal([copy, Path.Combine(copy, HarnessLayout.MutationsDirectoryName)], sweeping.Executions[^1].WritableRoots);
        Assert.Equal([preferred.Path, copy], sweeping.Executions[^1].Trees.Skip(sweeping.Executions[^1].Trees.Count - 2));
        Assert.Equal([copy], none.Executions[^1].WritableRoots);

        // What the leg's work says it writes in the tree's configuration directory - an action's build directory for the
        // run - is written beside the tree, and beside a sweep's workers.
        _ = await legs.Asked[^1].Isolation!.ForLegAsync(copy, [actionBuild], Token);
        _ = await legs.Asked[^2].Isolation!.ForLegAsync(copy, [actionBuild], Token);

        Assert.Equal([copy, Path.Combine(copy, HarnessLayout.MutationsDirectoryName), actionBuild], sweeping.Executions[^1].WritableRoots);
        Assert.Equal([copy, actionBuild], none.Executions[^1].WritableRoots);
    }

    /// <summary>
    /// A step whose in names an agent the run made none for is the engine's fault (70), and one whose agent has no live
    /// record naming a worktree - none, or deleted - is refused (13): neither runs a leg.
    /// </summary>
    [Fact]
    public async Task AStepWorkingInNoWorktree_RunsNothing()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = "make" };

        var unmade = await runner.RunAsync(Run(step, repository.Path), Token);

        Assert.Equal(HarnessExit.InternalError, unmade.Exit);
        Assert.Equal("'checks' works in the agent 'make' makes, and the run has made none for it", unmade.Error);

        var none = await runner.RunAsync(Run(step, repository.Path, worksIn: "a7"), Token);

        Assert.Equal(HarnessExit.Refused, none.Exit);
        Assert.Equal("'checks' works in agent 'a7' of 'r1', which has no worktree for its legs to run in. Nothing was run.", none.Error);
        Assert.Empty(legs.Asked);
    }

    /// <summary>
    /// Each leg step asks its command's use case what its keys say, in the tree it works in: the legs it names, or none
    /// for every leg; whether a build, a test or a run that builds keeps going past the units its builds fail; a test's
    /// filter, exclusions, labels and skipBuild; a run's runner, inputs and - for a run that writes the tree, by its runner
    /// or a run check's - in place; a sweep's arms, or none for every arm, and pending.
    /// </summary>
    [Fact]
    public async Task EachLegStep_AsksItsUseCase_WhatItsKeysSay()
    {
        var config = Config(localCopy: false);
        config.PredefinedRunners["tidy"] = new RunnerConfig { WritesTree = true, Phases = [new RunnerPhase { Name = "fix", Command = ["dotnet", "--version"] }] };
        var (harness, repository) = await RepositoryAsync(config);
        var legs = new FakeLegs();
        IFlowStepTypeRunner[] runners =
        [
            new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof),
            new RunStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs),
        ];
        WorkflowStep[] steps =
        [
            new() { Name = "build", Type = "build" },
            new() { Name = "test", Type = "test", Legs = ["native"], Filter = new FlowList(["fast", "smoke"], Expression: null), Exclude = ["slow"], Labels = ["unit"], SkipBuild = true },
            new() { Name = "run", Type = "run", Runner = "probe", Inputs = new Dictionary<string, string> { ["target"] = "all" }, KeepGoing = true },
            new() { Name = "tidy", Type = "run", Runner = "TIDY" },
            new() { Name = "build past", Type = "build", KeepGoing = true },
            new() { Name = "test past", Type = "test", KeepGoing = true },
            new() { Name = "split", Type = "test", Shards = 4 },
            new() { Name = "one", Type = "test", Shards = 1 },
            new() { Name = "sweep", Type = "check-mutations" },
            new() { Name = "pending", Type = "check-mutations", Arms = new FlowList(["A-ONE"], Expression: null), Pending = true },
        ];

        foreach (var step in steps)
        {
            var result = await runners.Single(runner => runner.Type == step.Type).RunAsync(Run(step, repository.Path) with { Processes = 3 }, Token);
            Assert.True(result.Passed, result.Error);
        }

        // The processes a step took are its shards' alone: a step that is not split says no count of them.
        Assert.Collection(
            legs.Asked,
            asked => Assert.Equal(new BuildLegsRequest { Directory = repository.Path, Watch = asked.Watch, Isolation = asked.Isolation }, asked),
            asked => Assert.Equivalent(
                new TestLegsRequest { Directory = repository.Path, LegNames = ["native"], Filters = ["fast", "smoke"], Excludes = ["slow"], Labels = ["unit"], SkipBuild = true, Watch = asked.Watch, Isolation = asked.Isolation },
                asked,
                strict: true),
            asked => Assert.Equivalent(
                new RunnerLegsRequest { Directory = repository.Path, Runner = "probe", Inputs = new Dictionary<string, string> { ["target"] = "all" }, KeepGoing = true, Watch = asked.Watch, Isolation = asked.Isolation },
                (RunnerLegsRequest)asked with { WritesTheTree = null },
                strict: true),
            asked => Assert.Equivalent(new RunnerLegsRequest { Directory = repository.Path, Runner = "TIDY", Watch = asked.Watch, Isolation = asked.Isolation }, (RunnerLegsRequest)asked with { WritesTheTree = null }, strict: true),
            asked => Assert.Equal(new BuildLegsRequest { Directory = repository.Path, KeepGoing = true, Watch = asked.Watch, Isolation = asked.Isolation }, asked),
            asked => Assert.Equivalent(new TestLegsRequest { Directory = repository.Path, KeepGoing = true, Watch = asked.Watch, Isolation = asked.Isolation }, asked, strict: true),
            asked => Assert.Equivalent(new TestLegsRequest { Directory = repository.Path, Split = new ShardSplit(4), ShardsAtOnce = 3, Watch = asked.Watch, Isolation = asked.Isolation }, asked, strict: true),
            asked => Assert.Equivalent(new TestLegsRequest { Directory = repository.Path, Watch = asked.Watch, Isolation = asked.Isolation }, asked, strict: true),
            asked => Assert.Equal(new MutationLegsRequest { Directory = repository.Path, Watch = asked.Watch, Isolation = asked.Isolation }, asked),
            asked => Assert.Equivalent(new MutationLegsRequest { Directory = repository.Path, ArmNames = ["A-ONE"], Pending = true, Watch = asked.Watch, Isolation = asked.Isolation }, asked, strict: true));
        Assert.All(legs.Asked, asked => Assert.NotNull(asked.Watch));
        Assert.All(legs.Asked, asked => Assert.NotNull(asked.Isolation));

        // Whether a run step's runner writes the tree is the runner service's to say, by the declaration its legs run with;
        // the step's rule is what it asks: a writer the run read as one - whose claim holds write on the tree - is let, in the
        // tree itself; one the run read as writing nothing, whose claim holds none, is refused.
        var (probe, tidy) = (legs.Asked.OfType<RunnerLegsRequest>().First(), legs.Asked.OfType<RunnerLegsRequest>().Last());

        Assert.Null(tidy.WritesTheTree!("the runner 'TIDY'"));
        Assert.Equal(
            "the runner 'probe' writes the tree (writesTree) as the tree its legs run in declares it, and the run read it as one that "
                + "does not, so 'run' holds no write on the tree. Nothing was run.",
            probe.WritesTheTree!("the runner 'probe'"));
    }

    /// <summary>
    /// Every leg step asks its legs at its run's priority, as the run's workflow declares it - a build's, a test's, a
    /// run's and a sweep's alike - so every unit of the run is charged against its tenant's share by the one priority;
    /// a workflow that declares none asks at 1, and a step inside a use that governs itself asks at the priority the
    /// used workflow declares.
    /// </summary>
    [Fact]
    public async Task EachLegStep_AsksItsLegsAtItsRunsPriority()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        IFlowStepTypeRunner[] runners =
        [
            new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof),
            new RunStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs),
        ];
        var urgent = new FlowRunPlace(repository.Path, "r1", null, Flow with { Priority = 3 });
        var governing = new WorkflowStep
        {
            Name = "items",
            Use = new FlowUse("./pipeline/pipeline.yml", "flow/pipeline", "fingerprint", [], [], [], null, [], new FlowUseOwn(Priority: 7)),
        };
        var governed = new FlowRunPlace(repository.Path, "r1", null, Flow with { Priority = 3, Steps = [governing] });

        foreach (var runner in runners)
        {
            var step = new WorkflowStep { Name = runner.Type, Type = runner.Type, Runner = runner.Type == "run" ? "probe" : null };
            var declared = await runner.RunAsync(Run(step, repository.Path, instance: $"{runner.Type}-urgent") with { Place = urgent }, Token);
            var undeclared = await runner.RunAsync(Run(step, repository.Path, instance: $"{runner.Type}-plain"), Token);
            var used = await runner.RunAsync(Run(step, repository.Path, instance: $"{runner.Type}-used") with { Place = governed, Path = $"items.{runner.Type}" }, Token);

            Assert.True(declared.Passed, declared.Error);
            Assert.True(undeclared.Passed, undeclared.Error);
            Assert.True(used.Passed, used.Error);
        }

        Assert.Equal(
            [("build", 3), ("build", 1), ("build", 7), ("test", 3), ("test", 1), ("test", 7), ("run", 3), ("run", 1), ("run", 7), ("check-mutations", 3), ("check-mutations", 1), ("check-mutations", 7)],
            legs.Asked.Select(asked => (asked switch { BuildLegsRequest => "build", TestLegsRequest => "test", RunnerLegsRequest => "run", _ => "check-mutations" }, asked.Priority)));
    }

    /// <summary>
    /// A sweep that names a commit in <c>base</c> runs on a copy of that commit - made and taken away under the main
    /// tree's lock, so other items' folds never move the bytes under it - and <c>item</c> is the newest commit the
    /// run's ledger attributes to the item the step is one of. Its arms it takes from what the engine read where it
    /// started, pending as it says, and an item whose ledger holds no commit is refused, nothing swept.
    /// </summary>
    [Fact]
    public async Task ASweepThatNamesACommit_RunsItsArmsPendingOnACopyOfIt_TakenAwayAfter()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        OrchestrationKit.Write(repository.Path, "src/rate.cs", "the rate\n");
        await harness.CommitAllAsync(repository.Path, "the item's fold", Token);
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");

        harness.OrchestrationStore.UpdateFolds(
            layout,
            ledger => ledger with
            {
                Folds = [new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "a1", FlowFoldEntry.Intended, DateTimeOffset.UtcNow, [new FlowFoldPath("src/rate.cs", "written", null)], [])],
                Commits = [new FlowCommitEntry("c1", "rounds#1.items[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f1"], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) { Sha = commit }],
            });

        string? copy = null;
        string? swept = null;
        FakeLegs? made = null;
        FakeLegs legs = new()
        {
            WhileItRuns = _ =>
            {
                copy = made!.Asked[^1].Directory;
                swept = File.ReadAllText(Path.Combine(copy!, "src", "rate.cs"));
            },
        };
        made = legs;
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        var byItem = await runner.RunAsync(
            Run(
                new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = SweepStepRunner.ItemBase, Pending = true, Arms = new FlowList([], Expression: "implement.latest.arms") },
                repository.Path,
                read: new Dictionary<string, FlowValue> { ["arms"] = FlowValue.Of(new JsonArray("A-ONE")) },
                instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.True(byItem.Passed, byItem.Error);
        PathAssert.Same(Path.Combine(layout.TempDirectory, "sweep-rounds#1.items@0.item-arms"), copy!);
        Assert.Equal("the rate\n", swept);
        Assert.False(Directory.Exists(copy), $"{copy} was left behind");
        Assert.Empty(await CopiesOfAsync(harness, repository.Path));
        Assert.Equal(new JsonObject { ["path"] = copy, ["left"] = null }.ToJsonString(), byItem.Output!["copy"]!.ToJsonString());
        Assert.Equivalent(
            new MutationLegsRequest { Directory = copy!, ArmNames = ["A-ONE"], Pending = true, Watch = legs.Asked[0].Watch, Isolation = legs.Asked[0].Isolation },
            legs.Asked[0],
            strict: true);

        // A base naming a commit outright sweeps a copy of that commit.
        legs.Asked.Clear();
        _ = await runner.RunAsync(
            Run(new WorkflowStep { Name = "sweep", Type = "check-mutations", Base = commit }, repository.Path, instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.NotEqual(repository.Path, legs.Asked[0].Directory);

        // An item whose ledger holds no commit is refused, nothing swept.
        var none = await runner.RunAsync(
            Run(new WorkflowStep { Name = "sweep", Type = "check-mutations", Base = SweepStepRunner.ItemBase }, repository.Path, instance: "rounds#2.items[0].item-arms"),
            Token);

        Assert.False(none.Passed);
        Assert.Equal(HarnessExit.Refused, none.Exit);
        Assert.Equal("'rounds#2.items[0].item-arms' sweeps the arms of the item's own newest commit, and the run's ledger holds no commit of item 'rounds#2.items[0]' that was made. Nothing was swept.", none.Error);
        Assert.Single(legs.Asked);

        // A base that names nothing as the step starts - a template whose value was blank - is refused, never read as no
        // base and swept on the main tree.
        var blank = await runner.RunAsync(
            Run(new WorkflowStep { Name = "sweep", Type = "check-mutations", Base = " " }, repository.Path, instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.False(blank.Passed);
        Assert.Equal(HarnessExit.Refused, blank.Exit);
        Assert.Equal("'rounds#1.items[0].item-arms' sweeps a copy of the commit its base names, and its base named none as it started: it was blank. Nothing was swept.", blank.Error);
        Assert.Single(legs.Asked);
    }

    /// <summary>
    /// The item's own newest commit is the newest the ledger holds as made: of two commits of the item the later one -
    /// a rearm's refold, never the first checkpoint - whatever another item committed after it, and never a set still
    /// staged or one git refused, which names no commit. So it is of the instance that does the item's work again, its
    /// group opened anew: the commit that instance's fold made is the item's newest, swept by either instance; and one
    /// that may be doing another's again takes the newest of all it may be, which holds its own.
    /// </summary>
    [Fact]
    public async Task ASweepOfTheItemsOwnCommit_TakesItsNewestMadeCommit_NoOtherItemsAndNoneUnmade()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var shas = new List<string>();

        foreach (var text in new[] { "first\n", "refold\n", "another item\n", "again\n" })
        {
            OrchestrationKit.Write(repository.Path, "src/rate.cs", text);
            await harness.CommitAllAsync(repository.Path, text.Trim(), Token);
            shas.Add((await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!);
        }

        var at = DateTimeOffset.UtcNow;
        harness.OrchestrationStore.UpdateFolds(
            layout,
            ledger => ledger with
            {
                Folds =
                [
                    new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f2", "rounds#1.items[0].rearm#1.rearm-fold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f3", "rounds#1.items[1].fold", 1, "fold", "a2", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f4", "rounds#1.items[0].fix#1.revise.refold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f5", "rounds#1.items[0].fix#2.revise.refold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                ],
                Commits =
                [
                    new FlowCommitEntry("c1", "rounds#1.items[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f1"], at, at) { Sha = shas[0] },
                    new FlowCommitEntry("c2", "rounds#1.items[0].rearm#1.rearm-checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f2"], at, at) { Sha = shas[1] },
                    new FlowCommitEntry("c3", "rounds#1.items[1].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f3"], at, at) { Sha = shas[2] },
                    new FlowCommitEntry("c4", "rounds#1.items[0].fix#1.revise.recheckpoint", 1, FlowCommitEntry.Unstaged, null, [new FlowCommitPath("src/rate.cs", null)], ["f4"], at, at),
                    new FlowCommitEntry("c5", "rounds#1.items[0].fix#2.revise.recheckpoint", 1, FlowCommitEntry.Staged, null, [new FlowCommitPath("src/rate.cs", null)], ["f5"], at),
                ],
            });

        // The group is opened again: its first item does the first one's work again, and the other may be doing the second's.
        harness.OrchestrationStore.WriteFlow(
            layout,
            new FlowFile(
                1,
                "r1",
                "flow",
                "digest",
                new Dictionary<string, string>(),
                nameof(FlowRunStatus.Running),
                new FlowBudgetRecord(0, 0, 0),
                0,
                [
                    ItemSteps.Group("rounds#1.items[0]", "one"),
                    ItemSteps.Group("rounds#1.items[1]", "two"),
                    ItemSteps.Working("rounds#1.items[1].implement", "a2") with { StartedAt = at },
                    new FlowStepRecord("rounds#1.items+2", "rounds.items", Group: true, nameof(FlowInstanceState.Running), 1, 2, [], [], InPlaceOf: "rounds#1.items"),
                    ItemSteps.Group("rounds#1.items+2[0]", "one", carriesOn: "rounds#1.items[0]"),
                    ItemSteps.Group("rounds#1.items+2[1]", "three"),
                ],
                [],
                at));

        string? swept = null;
        FakeLegs? made = null;
        var legs = new FakeLegs { WhileItRuns = _ => swept = File.ReadAllText(Path.Combine(made!.Asked[^1].Directory, "src", "rate.cs")) };
        made = legs;
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        async Task<string?> SweptAsync(string item)
        {
            var result = await runner.RunAsync(Run(new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = SweepStepRunner.ItemBase }, repository.Path, instance: $"{item}.rearm#1.item-arms"), Token);

            Assert.True(result.Passed, result.Error);
            return swept;
        }

        Assert.Equal("refold\n", await SweptAsync("rounds#1.items[0]"));
        Assert.Equal("refold\n", await SweptAsync("rounds#1.items+2[0]"));
        Assert.Equal("another item\n", await SweptAsync("rounds#1.items+2[1]"));

        // The instance that carries the item does its work again: its fold, committed, is the item's newest, whichever of
        // the item's instances sweeps.
        harness.OrchestrationStore.UpdateFolds(
            layout,
            ledger => ledger with
            {
                Folds = [.. ledger.Folds, new FlowFoldEntry("f6", "rounds#1.items+2[0].fold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], [])],
                Commits = [.. ledger.Commits, new FlowCommitEntry("c6", "rounds#1.items+2[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f6"], at, at) { Sha = shas[3] }],
            });

        Assert.Equal("again\n", await SweptAsync("rounds#1.items+2[0]"));
        Assert.Equal("again\n", await SweptAsync("rounds#1.items[0]"));
        Assert.Equal("another item\n", await SweptAsync("rounds#1.items+2[1]"));
    }

    /// <summary>
    /// A copy an earlier attempt of the same sweep left at its path - its directory with git's record of it, a stop, a
    /// pause or a crash before it was taken away - is taken away before the copy is made again, and the sweep runs; and
    /// one a stop of the step cut off is taken away all the same, the stop's cancellation never reaching the removal:
    /// nothing is left, of the directory or of git's record.
    /// </summary>
    [Fact]
    public async Task ASweepsCopy_IsTakenAwayAfterAStop_AndOneAnEarlierAttemptLeft_IsTakenAwayFirst()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var path = Path.Combine(layout.TempDirectory, SweepStepRunner.CopyNameOf("rounds#1.items[0].item-arms"));
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };

        // A copy an earlier attempt made and never took away, with what its sweep wrote in it.
        Assert.True((await harness.WorktreeService.CreateCopyAsync(repository.Path, path, commit, Token)).Succeeded);
        File.WriteAllText(Path.Combine(path, "left.txt"), "written by the attempt a crash ended\n");

        var legs = new FakeLegs();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);
        var again = await runner.RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), Token);

        Assert.True(again.Passed, again.Error);
        PathAssert.Same(path, legs.Asked.Single().Directory);
        Assert.False(Directory.Exists(path), $"{path} was left behind");
        Assert.Empty(await CopiesOfAsync(harness, repository.Path));

        // A stop while the legs run: the step is cancelled, and its copy goes all the same.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var stopped = new FakeLegs
        {
            WhileItRuns = _ =>
            {
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, stopped, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), stop.Token));

        Assert.Single(stopped.Asked);
        Assert.False(Directory.Exists(path), $"{path} was left behind by the stop");
        Assert.Empty(await CopiesOfAsync(harness, repository.Path));
    }

    /// <summary>
    /// A stop that meets the main tree's lock held - a side-task's write or command - as a sweep's legs end ends the step's
    /// wait for it: the step ends with the stop, and its copy is left, never taken away part way, for the next attempt's
    /// making, which takes it away first, or for the run's deletion. Red where the wait takes no stop: it is then seen to
    /// wait, the lock is let go, and the copy is taken away.
    /// </summary>
    [Fact]
    public async Task ASweepStoppedWhileTheTreesLockIsHeld_EndsWithTheStop_ItsCopyLeft()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var path = Path.Combine(layout.TempDirectory, SweepStepRunner.CopyNameOf("rounds#1.items[0].item-arms"));
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };
        var tree = MainTreeWriteLock.NameFor(repository.Path);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        MachineWideHold? sideTask = null;
        var stopped = new FakeLegs
        {
            WhileItRuns = _ =>
            {
                sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            },
        };

        // A take whose stop ends its wait never begins to wait; one that does is let go of, so nothing waits for ever.
        var waits = MachineWideHold.WaitBegins(tree);
        var running = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, stopped, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), stop.Token);

        await Task.WhenAny(running, waits);
        Assert.NotNull(sideTask);
        sideTask.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.True(Directory.Exists(path), $"{path} was taken away though the stop ended the wait for the main tree's lock");
        Assert.Single(await CopiesOfAsync(harness, repository.Path));
    }

    /// <summary>
    /// A sweep whose arms expression yielded none - the item's record arms nothing - sweeps nothing and is done, saying
    /// so: no copy is made and no leg is asked, for an empty list is never every arm. A sweep that names no arms at all
    /// still sweeps every arm.
    /// </summary>
    [Fact]
    public async Task ASweepWhoseArmsYieldedNone_SweepsNothing_AndIsDone()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        var none = await runner.RunAsync(
            Run(
                new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = SweepStepRunner.ItemBase, Pending = true, Arms = new FlowList([], Expression: "implement.latest.arms") },
                repository.Path,
                read: new Dictionary<string, FlowValue> { ["arms"] = FlowValue.Of(new JsonArray()) },
                instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.Equal((true, HarnessExit.Success), (none.Passed, none.Exit));
        Assert.Equal(
            """{"passed":true,"exitCode":0,"verdicts":[],"red":[],"runDirectory":null,"swept":"no arm: its arms 'implement.latest.arms' yielded none, so nothing was swept"}""",
            none.Output!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Empty(legs.Asked);
        Assert.Empty(await CopiesOfAsync(harness, repository.Path));

        var every = await runner.RunAsync(Run(new WorkflowStep { Name = "sweep", Type = "check-mutations" }, repository.Path), Token);

        Assert.True(every.Passed, every.Error);
        Assert.Null(Assert.IsType<MutationLegsRequest>(Assert.Single(legs.Asked)).ArmNames);
    }

    /// <summary>The worktrees git records of <paramref name="repository"/> besides its main checkout.</summary>
    private static async Task<IReadOnlyList<string>> CopiesOfAsync(HarnessFactory harness, string repository)
        => [.. (await harness.GitClient.ListWorktreesAsync(repository, Token)).Where(worktree => !worktree.IsMain).Select(worktree => worktree.Path)];

    /// <summary>
    /// A leg run something other than its legs ended - refused part way, or stopped - ends the step with the run's own
    /// code and line, whatever its reached legs say, and the output it reached is kept with it, passed false.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ALegRunSomethingElseEnded_EndsTheStepWithItsOwnCode(bool stopped, bool cancelled)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.ConfigInvalid, "the configuration changed under the run") with
            {
                Stopped = stopped,
                Cancelled = cancelled,
                Cause = OutcomeCause.None,
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);

        Assert.False(result.Passed);
        Assert.Equal(HarnessExit.ConfigInvalid, result.Exit);
        Assert.Equal("the configuration changed under the run", result.Error);
        Assert.Empty(result.Legs);
        Assert.False(result.Output!["passed"]!.GetValue<bool>());
        Assert.Equal(HarnessExit.ConfigInvalid, result.Output!["exitCode"]!.GetValue<int>());
    }

    /// <summary>
    /// A leg run its legs stopped - none could run, another run owns a leg's records - is read by its legs' verdicts, as
    /// any other is: the step says each leg and the worst of them, not the run's own code. One refused part way, or
    /// stopped with a leg it placed left with no line, ends the step with the run's own code and no leg.
    /// </summary>
    [Theory]
    [InlineData("none could run", LegVerdict.SkippedUnavailable, LegsExit.Unavailable, "", true)]
    [InlineData("its records are another run's", LegVerdict.LogHeld, LegExit.LogHeld, "", true)]
    [InlineData("refused part way", LegVerdict.Passed, HarnessExit.Refused, "native", false)]
    [InlineData("a placed leg left with no line", LegVerdict.Passed, HarnessExit.CommandFailed, "native other", false)]
    public async Task ALegRunItsLegsStopped_IsReadByTheirVerdicts(string why, LegVerdict verdict, int exit, string placed, bool readByLegs)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = verdict }], exit, why) with { Stopped = true },
            WhileItRuns = watch =>
            {
                if (placed.Length > 0)
                {
                    watch.Placed([.. placed.Split(' ').Select(leg => new LegPlace(leg, InACopy: false))]);
                }
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);

        Assert.False(result.Passed);

        if (readByLegs)
        {
            Assert.Equal([new FlowLeg("native", verdict)], result.Legs);
            Assert.Equal(FlowLegVerdicts.CodeOf(verdict), result.Exit);
        }
        else
        {
            Assert.Empty(result.Legs);
            Assert.Equal((exit, why), (result.Exit, result.Error));
        }
    }

    /// <summary>
    /// What a leg step answers: each leg's own verdict; red holding the red legs alone - a leg that failed, with the phase
    /// that did not pass, the ledger's line and, in tail, what it printed that its digest does not say, and the units its build failed as the ledger's
    /// --json says them - and not one incomplete or passed; of a sweep,
    /// each arm that is not as its registry says, naming it, and a leg that failed outside every arm with no arm; passed
    /// only where every leg passed; and no run directory where the run made none.
    /// </summary>
    [Fact]
    public void TheOutput_HoldsEachLegsVerdict_AndTheRedLegsAlone()
    {
        LegEntry[] entries =
        [
            new()
            {
                Leg = "broken",
                Verdict = LegVerdict.Failed,
                Detail = "build failed",
                TailPhase = "build",
                LogTail = ["error: x"],
                FailedUnits = new FailedUnits("ninja", [new FailedUnit("src/a.c", "CMakeFiles/app.dir/a.c.o")], null, KeptGoing: true, StopsAtFirst: true, 2, 3),
            },
            new() { Leg = "moved", Verdict = LegVerdict.InputsMoved, Detail = "a file moved" },
            new() { Leg = "fine", Verdict = LegVerdict.Passed },
            new()
            {
                Leg = "swept",
                Verdict = LegVerdict.Survived,
                Detail = "1 survived",
                Arms =
                [
                    new ArmEntry { Arm = "A-ONE", Verdict = LegVerdict.Survived, Detail = "no test failed" },
                    new ArmEntry { Arm = "A-TWO", Verdict = LegVerdict.Passed },
                ],
            },
            new()
            {
                Leg = "both",
                Verdict = LegVerdict.Failed,
                Detail = "the clean build failed",
                TailPhase = "build",
                Arms = [new ArmEntry { Arm = "A-THREE", Verdict = LegVerdict.Survived, Detail = "no test failed" }],
            },
        ];

        var legs = LegStepRunner.Output(Result(entries[..3], HarnessExit.CommandFailed, "a leg failed"), arms: false);

        Assert.Equal(
            """{"passed":false,"exitCode":20,"verdicts":[{"leg":"broken","verdict":"failed"},{"leg":"moved","verdict":"inputs-moved"},{"leg":"fine","verdict":"passed"}],"red":[{"leg":"broken","verdict":"failed","phase":"build","detail":"build failed","tail":["error: x"],"digest":null,"log":null,"failedUnits":{"tool":"ninja","count":1,"units":[{"source":"src/a.c","step":"CMakeFiles/app.dir/a.c.o"}],"keptGoing":true,"stopsAtFirst":true,"stepsRun":2,"stepsPlanned":3,"said":"1 unit(s) failed to build; ninja went on past them and ran 2 of the 3 steps it had to run: the one it did not run needs one that failed"}}],"runDirectory":"/runs/r"}""",
            legs.ToJsonString());

        var sweep = LegStepRunner.Output(Result([entries[0], entries[3], entries[4]], LegExit.Survived, "an arm survived") with { RunDirectory = null }, arms: true);

        // A sweep's leg red by an arm says the arm alone; one that also failed outside every arm says both.
        Assert.Equal(
            """[{"leg":"broken","verdict":"failed","phase":"build","detail":"build failed","tail":["error: x"],"digest":null,"log":null,"arm":null},{"leg":"swept","verdict":"survived","phase":null,"detail":"no test failed","tail":[],"digest":null,"log":null,"arm":"A-ONE"},"""
                + """{"leg":"both","verdict":"survived","phase":null,"detail":"no test failed","tail":[],"digest":null,"log":null,"arm":"A-THREE"},{"leg":"both","verdict":"failed","phase":"build","detail":"the clean build failed","tail":[],"digest":null,"log":null,"arm":null}]""",
            sweep["red"]!.ToJsonString());
        Assert.Null(sweep["runDirectory"]);

        Assert.True(LegStepRunner.Output(Result([entries[2]], HarnessExit.Success, "passed"), arms: false)["passed"]!.GetValue<bool>());
        Assert.False(LegStepRunner.Output(Result([], HarnessExit.Success, "nothing"), arms: false)["passed"]!.GetValue<bool>());
        // Each holds to its type's schema, as the run's records validate it.
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("build")!.Output!)!, legs));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("check-mutations")!.Output!)!, sweep));
    }

    /// <summary>
    /// A red entry whose leg holds a digest renders it for a model: the first error said whole with its stack rendered
    /// to its frames in the tree, the next distinct to four as one line each, the rest counted by code and by file - and
    /// every line reaches a model once: the digest holds an error and the phase's log is one read away, so it says the
    /// lines no parser held and the tail is empty, never repeating them.
    /// </summary>
    [Fact]
    public void ARedEntryHoldingADigest_RendersItForAModel_EachLineOnce()
    {
        const string Log = "logs/broken.build.log";

        var digest = ResultDigest.Of(
            [
                new Diagnostic(
                    "msbuild",
                    "error",
                    "CS0103",
                    "The name 'x' does not exist in the current context",
                    "src/Program.cs",
                    12,
                    35,
                    Project: "src/App.csproj",
                    Stack:
                    [
                        new StackFrame("   at App.Program.Main() in src/Program.cs:line 5", "src/Program.cs", 5, Symbol: "App.Program.Main", InTree: true),
                        new StackFrame("   at System.Lazy.SetValue()", Module: "System.Private.CoreLib"),
                        new StackFrame("   at System.Lazy.CreateValue()", Module: "System.Private.CoreLib"),
                        new StackFrame("   at System.Lazy.Create()", Module: "System.Private.CoreLib"),
                        new StackFrame("   at App.Program.Run() in src/Program.cs:line 20", "src/Program.cs", 20, Symbol: "App.Program.Run", InTree: true),
                    ]),
                new Diagnostic("msbuild", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Program.cs", 12, 35, Project: "src/App.iOS.csproj"),
                new Diagnostic("msbuild", "error", "CS1002", "; expected", "src/Other.cs", 40, 1),
            ],
            [],
            ["a stray line nobody parsed"]);

        var legs = LegStepRunner.Output(
            Result([new LegEntry { Leg = "broken", Verdict = LegVerdict.Failed, Detail = "build failed", TailPhase = "build", LogTail = ["error: x"], Digest = digest }], HarnessExit.CommandFailed, "a leg failed"),
            arms: false,
            (_, _) => Log);

        var red = legs["red"]!.AsArray().Single()!.AsObject();

        Assert.Equal(Log, red["log"]!.GetValue<string>());

        Assert.Empty(red["tail"]!.AsArray());

        var model = red["digest"]!.AsObject();

        Assert.Equal(["a stray line nobody parsed"], model["unparsed"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.False(model.ContainsKey("unparsedLeftOut"));
        Assert.Equal(2, model["errors"]!.GetValue<int>());

        var first = red["digest"]!["first"]!.AsObject();

        Assert.Equal("msbuild CS0103 src/Program.cs(12,35): The name 'x' does not exist in the current context (printed 2 times)", first["said"]!.GetValue<string>());
        Assert.Equal(2, first["count"]!.GetValue<int>());

        // The stack as a model reads it: every frame in the tree, the crossing frame on each side, and the run between left out.
        Assert.Equal(
            [
                "at App.Program.Main() in src/Program.cs:line 5",
                "at System.Lazy.SetValue()",
                "... 1 frames in System.Private.CoreLib",
                "at System.Lazy.Create()",
                "at App.Program.Run() in src/Program.cs:line 20",
            ],
            first["stack"]!.AsArray().Select(line => line!.GetValue<string>()));

        var more = red["digest"]!["diagnostics"]!.AsArray().Single()!.AsObject();

        Assert.Equal("msbuild CS1002 src/Other.cs(40,1): ; expected", more["said"]!.GetValue<string>());

        // The four say every printing, so nothing is left to count by code or by file, and a model is handed no count of it.
        Assert.False(model.ContainsKey("byCode"));
        Assert.False(model.ContainsKey("byFile"));

        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("build")!.Output!)!, legs));
    }

    /// <summary>
    /// A work item's test step with a red leg proves it before it answers, through its own legs: its red test run again in
    /// its tree on the build its run made, asked by name. It holds its tree all the while - it never says every leg is
    /// placed, and the proof's runs say nothing of where they work - keeps the proof in its directory, and says each red
    /// test's verdict under its red entry and the count of each, as its output's schema declares.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_ProvesItsRedLeg_HoldingItsTree_AndSaysEachVerdict()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, worktree) = await AgentAsync(harness, repository);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds", "Shop.RateTests")]) }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs { Answer = red, WhileItRuns = watch => watch.Placed([new LegPlace("native", InACopy: true)]) };
        var said = new Said();
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);
        const string Instance = "rounds#1.items[0].verify";

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, said, worksIn: "a1", instance: Instance), Token);

        Assert.Equal(["placed native in a copy"], said.Events);

        var again = Assert.IsType<TestLegsRequest>(legs.Asked[1]);
        Assert.Equal((worktree, true), (again.Directory, again.SkipBuild));
        Assert.Equal(["native"], again.LegNames!);
        Assert.Equal(["Shop.RateTests.Holds"], again.Again!("native")!.Tests.Select(test => test.Name));
        Assert.Null(Assert.IsType<TestLegsRequest>(legs.Asked[0]).Again);

        var proof = result.Proof!;
        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(("Shop.RateTests.Holds", "Shop.RateTests", FlowProofVerdicts.Untold), (test.Test, test.Unit, test.Verdict));
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory(Instance, "a1"), OrchestratorLayout.ProofFileName)));

        var output = result.Output!.AsObject();
        Assert.Equal(FlowProofVerdicts.Untold, output["red"]![0]!["tests"]![0]!["verdict"]!.GetValue<string>());
        Assert.Equal(1, output["proof"]![FlowProofVerdicts.Untold]!.GetValue<int>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!, output));
    }

    /// <summary>
    /// A work item's test step run under a filter, whose red leg's one red test is the leg itself, runs it again under that
    /// filter, as its run ran it: the proof is given the filter the step's run was given, never the leg whole. Red where the
    /// proof is given none, and the leg's other tests run again beside it.
    /// </summary>
    [Fact]
    public async Task AFilteredTestStepsLegThatIsItsOneRedTest_RunsAgainUnderTheStepsFilter()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        _ = await AgentAsync(harness, repository);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([], "a hook threw") }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs { Answer = red, WhileItRuns = watch => watch.Placed([new LegPlace("native", InACopy: true)]) };
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);
        var step = new WorkflowStep { Name = "verify", Type = "test", In = "make", Filter = new FlowList(["fast", "smoke"], Expression: null) };

        _ = await runner.RunAsync(Run(step, repository.Path, new Said(), worksIn: "a1", instance: "rounds#1.items[0].verify"), Token);

        var again = Assert.IsType<TestLegsRequest>(legs.Asked[1]).Again!("native")!;
        Assert.Empty(again.Tests);
        Assert.Null(again.Ran);
        Assert.Equal(["fast", "smoke"], again.Filters);
    }

    /// <summary>
    /// A test step of no work item - the gate - proves its red leg too, in the tree it ran in: its red test run again there
    /// on the build its run made, asked by name, each red entry saying its verdict and the output counting it; and it holds
    /// its tree all the while, never saying every leg is placed.
    /// </summary>
    [Fact]
    public async Task ATestStepOfNoWorkItem_ProvesItsRedLegInItsOwnTree_AndHoldsIt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds")]) }], HarnessExit.CommandFailed, "red"),
            WhileItRuns = watch => watch.Placed([new LegPlace("native", InACopy: false)]),
        };
        var said = new Said();
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "gate", Type = "test" }, repository.Path, said, instance: "rounds#1.gate"), Token);

        Assert.Equal(["placed native in the tree"], said.Events);

        var again = Assert.IsType<TestLegsRequest>(legs.Asked[1]);
        Assert.Equal((repository.Path, true), (again.Directory, again.SkipBuild));
        Assert.Equal(["Shop.RateTests.Holds"], again.Again!("native")!.Tests.Select(test => test.Name));

        var test = Assert.Single(Assert.Single(result.Proof!.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Untold, "run again in the same tree it was unreported: no report read whole names it"), (test.Verdict, test.Why));
        Assert.Null(result.Proof.Item);

        var output = result.Output!.AsObject();
        Assert.Equal("could not be told: run again in the same tree it was unreported: no report read whole names it", output["red"]![0]!["tests"]![0]!["said"]!.GetValue<string>());
        Assert.Equal(1, output["proof"]![FlowProofVerdicts.Untold]!.GetValue<int>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!, output));
    }

    /// <summary>
    /// A stop while a red leg is proved cuts the step's attempt, as a stop while its legs run does: the step ends cancelled,
    /// saying so, with no proof to hold or fail a leg by.
    /// </summary>
    [Fact]
    public async Task AStopWhileARedLegIsProved_CutsTheAttempt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        _ = await AgentAsync(harness, repository);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds")]) }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs
        {
            Answer = red,
            Answering = asked =>
            {
                if (asked is TestLegsRequest { Again: not null })
                {
                    stop.Cancel();
                }

                return null;
            },
        };
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, worksIn: "a1", instance: "rounds#1.items[0].verify"), stop.Token);

        Assert.Equal((false, HarnessExit.Cancelled, LegStepRunner.StoppedWhileProving), (result.Passed, result.Exit, result.Error));
        Assert.Null(result.Proof);
        Assert.Equal(2, legs.Asked.Count);
    }

    /// <summary>Makes agent a1 of the run as its create-agent step does, and answers the run's layout and the agent's worktree.</summary>
    private static async Task<(OrchestratorLayout Layout, string Worktree)> AgentAsync(HarnessFactory harness, TempDirectory repository)
    {
        var layout = await LayoutAsync(harness, repository);
        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        var made = await new CreateAgentRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.AgentService)
            .RunAsync(Run(new WorkflowStep { Name = "make", Type = "create-agent", Agent = "worker.md" }, repository.Path) with { Made = new FlowMadeAgent("a1", "model-one") }, Token);
        Assert.True(made.Passed, made.Error);

        return (layout, harness.OrchestrationStore.ReadAgent(layout, "a1")!.WorktreePath((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout)!);
    }

    private static LegRunResult Result(IReadOnlyList<LegEntry> entries, int exit, string message)
        => new("build", RunId.New(), "/runs/r", LedgerReport.From(entries, 0), exit, message, Cancelled: false, Unfinished: [], Details: []);

    /// <summary>
    /// A work item's test step whose units are its item's changes' asks, before any of its legs runs, with the units named
    /// for the item and its name as its affected fills it; keeps the ask whole in its directory; gives its legs the ask and
    /// no filter; and answers what each leg chose as its line kept it, under the item - a leg that kept no choice owes one
    /// - with each named unit every leg's runner lists nothing for, where every leg chose.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_AsksBeforeItsLegsRun_KeepsTheAsk_AndAnswersWhatEachLegChose()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        AffectedNamed[] named = [new("Plan.1", AffectedNamers.Plan), new("Gone.1", AffectedNamers.Plan)];
        var ask = AffectedAsk.NoGraph("items[0]", "a", named, "the run graphs no codebase");
        var native = new AffectedLeg("native", 2, [], [], Whole: true, []) { WholeBecause = "the run graphs no codebase", Unlisted = ["Gone.1"] };
        var wsl = new AffectedLeg("wsl", 2, [], [], Whole: true, []) { WholeBecause = "the run graphs no codebase", Unlisted = ["Gone.1"] };
        var oneChose = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Affected = native }, new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed") };
        var bothChose = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Affected = native }, new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed, Affected = wsl }], HarnessExit.Success, "passed") };
        var given = new GivenAsk(ask);
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromBoth, Affected = "a" };

        var result = await TestRunner(harness, oneChose, given).RunAsync(Run(step, repository.Path, instance: "items[0].verify") with { Named = named }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal([("items[0].verify", (string?)null, "a")], given.Asked.Select(asked => (asked.Instance, asked.WorksIn, asked.Name)));
        Assert.Equal(named, given.Asked.Single().Named);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(oneChose.Asked));

        Assert.Empty(request.Filters);
        Assert.Same(ask, request.Affected);
        Assert.Null(request.Together);

        var kept = File.ReadAllText(Path.Combine((await LayoutAsync(harness, repository)).InstanceDirectory("items[0].verify", agent: null), OrchestratorLayout.AffectedAskFileName));

        Assert.Equal(ask.Carried(), JsonSerializer.Deserialize<AffectedAsk>(kept, JsonStateFile.Options)!.Carried());

        var affected = result.Affected!;

        Assert.Equal(("items[0]", "items[0]", "a"), (affected.Key, affected.Item, affected.Name));
        Assert.Empty(affected.Units);
        Assert.Equal(named, affected.Named);
        Assert.Equal([("native", true, "the run graphs no codebase")], affected.Legs!.Select(leg => (leg.Leg, leg.Whole, leg.WholeBecause)));
        Assert.Empty(affected.Nowhere);

        var every = await TestRunner(harness, bothChose, new GivenAsk(ask)).RunAsync(Run(step, repository.Path, instance: "items[0].verify") with { Named = named }, Token);

        Assert.Equal(["native", "wsl"], every.Affected!.Legs!.Select(leg => leg.Leg));
        Assert.Equal(["Gone.1"], every.Affected.Nowhere);
    }

    /// <summary>
    /// A work item's test step keeps, under its item, how each unit each leg ran came out - a red unit with each red test of
    /// it and what the step's proof made of it, a unit beside it passed, a leg run whole as one - and nothing of a leg that
    /// chose nothing: what the gate reads as the item's own result.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_KeepsHowEachUnitItRanCameOut_EachRedTestWithItsVerdict()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        const string Item = "rounds#1.items[0]";
        var ask = AffectedAsk.NoGraph(Item, "a", [], "the run graphs no codebase");
        var native = new AffectedLeg("native", 2, [new AffectedUnit("Shop.RateTests", AffectedSources.Changes, [], [], []), new AffectedUnit("Shop.PriceTests", AffectedSources.Changes, [], [], [])], [], Whole: false, []);
        var wsl = new AffectedLeg("wsl", 2, [], [], Whole: true, []) { WholeBecause = "the run graphs no codebase" };
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Affected = native, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds", "Shop.RateTests")]) },
                    new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed, Affected = wsl },
                ],
                HarnessExit.CommandFailed,
                "red"),
        };
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromChanges, Affected = "a" };

        var result = await TestRunner(harness, legs, new GivenAsk(ask)).RunAsync(Run(step, repository.Path, instance: $"{Item}.verify"), Token);

        Assert.Equal(
            [
                ("native", (string?)"Shop.RateTests", AgainOutcomes.Red, "Shop.RateTests.Holds:untold"),
                ("native", "Shop.PriceTests", AgainOutcomes.Passed, string.Empty),
                ("wsl", null, AgainOutcomes.Passed, string.Empty),
            ],
            result.Affected!.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Came, string.Join(",", ran.Red.Select(red => $"{red.Test}:{red.Verdict}")))));
        Assert.All(result.Affected.Ran, ran => Assert.Equal($"{Item}.verify", ran.By));
    }

    /// <summary>
    /// A work item's test step whose ask selects nothing - its changes reach no test, leave none in doubt, and no unit is
    /// named for it - ends skipped before any leg is asked, saying why with its noTests, keeps the ask, and answers its
    /// item's choice with no leg owing one; a step of no work item has nothing to ask of, runs every test of its legs, and
    /// its output says why.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepWhoseAskSelectsNothing_EndsSkipped_AndOneOfNoItemRunsEveryTest()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromChanges, NoTests = "its change is to the docs alone" };

        var skipped = await TestRunner(harness, legs, new GivenAsk(new AffectedAsk("items[0]", "a", [], AffectedAnswer.None))).RunAsync(Run(step, repository.Path, instance: "items[0].verify"), Token);

        Assert.Equal(
            ("its work item's changes reach no test and leave none in doubt, and no unit is named for it: its change is to the docs alone", true, HarnessExit.Success),
            (skipped.Skipped, skipped.Passed, skipped.Exit));
        Assert.Empty(legs.Asked);
        Assert.Equal("items[0]", skipped.Affected!.Item);
        Assert.Null(skipped.Affected.Legs);
        Assert.True(File.Exists(Path.Combine((await LayoutAsync(harness, repository)).InstanceDirectory("items[0].verify", agent: null), OrchestratorLayout.AffectedAskFileName)));

        var unasked = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path), Token);

        Assert.True(unasked.Passed, unasked.Error);
        Assert.Null(unasked.Affected);
        Assert.Null(unasked.Skipped);
        Assert.Equal(TestStepRunner.NotAsked, unasked.Output![TestStepRunner.NotAskedKey]!.GetValue<string>());

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Empty(request.Filters);
        Assert.Null(request.Affected);
    }

    /// <summary>
    /// A step that runs the run's work items together asks nothing of any item: it gives its legs what the record kept,
    /// leg by leg, and no filter.
    /// </summary>
    [Fact]
    public async Task ATestStepOfTheRunsWorkItemsTogether_GivesEachLegWhatTheRecordKeptOnIt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var given = new GivenAsk(null);
        var step = new WorkflowStep { Name = "gate", Type = "test", FilterFrom = WorkflowStep.FilterFromItems };
        var together = FlowAffectedTestsFile.Together([new FlowAffectedTests("kept", ["Named.1"], "named", default)]);

        var result = await TestRunner(harness, legs, given).RunAsync(Run(step, repository.Path) with { Together = together }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Empty(given.Asked);
        Assert.Null(result.Affected);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Empty(request.Filters);
        Assert.Equal(["Named.1"], request.Together!("native").Named);
        Assert.Empty(request.Together("native").Units);
    }

    /// <summary>The test step's runner over <paramref name="legs"/>, asking an item's changes of <paramref name="asks"/>.</summary>
    private static TestStepRunner TestRunner(HarnessFactory harness, FakeLegs legs, IItemAffected asks)
        => new(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, asks, legs, harness.RedProof);

    /// <summary>An item's ask as a test gives it, the same for every step, keeping what each step asked it with.</summary>
    private sealed class GivenAsk(AffectedAsk? ask) : IItemAffected
    {
        /// <summary>What each step asked with, in order.</summary>
        public List<(string Instance, string? WorksIn, string Name, IReadOnlyList<AffectedNamed> Named)> Asked { get; } = [];

        public Task<AffectedAsk?> AskAsync(FlowRunPlace place, HarnessContext context, string instance, string? worksIn, string name, IReadOnlyList<AffectedNamed> named, CancellationToken cancellationToken)
        {
            Asked.Add((instance, worksIn, name, named));
            return Task.FromResult(ask);
        }
    }

    /// <summary>Every leg use case at once: keeps each request it is asked, and answers each with what the test gives it.</summary>
    private sealed class FakeLegs : IBuildLegs, ITestLegs, IRunnerLegs, IMutationLegs
    {
        /// <summary>Each request asked, in order.</summary>
        public List<LegCommandRequest> Asked { get; } = [];

        /// <summary>What every run answers.</summary>
        public LegRunResult Answer { get; init; } = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed");

        /// <summary>What a run answers by what it was asked, where it says; <see cref="Answer"/> where it says null.</summary>
        public Func<LegCommandRequest, LegRunResult?>? Answering { get; init; }

        /// <summary>What the leg service says to the request's watch while the run goes.</summary>
        public Action<ILegRunWatch>? WhileItRuns { get; init; }

        /// <summary>The process scope the last run ran under; null where it ran under none.</summary>
        public ProcessScope? Scope { get; private set; }

        public Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<LegRunResult> RunAsync(RunnerLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<LegRunResult> RunAsync(MutationLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<UseCaseResult<ArmListing>> ListAsync(MutationLegsRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a step never lists arms");

        public Task<LegRunResult> CheckBeforeAdmissionAsync(RunnerLegsRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a step never checks a run's legs alone: only a WSL distribution is asked to");

        private Task<LegRunResult> Answered(LegCommandRequest request)
        {
            Asked.Add(request);
            Scope = ProcessScope.Current;
            WhileItRuns?.Invoke(request.Watch!);
            return Task.FromResult(Answering?.Invoke(request) ?? Answer);
        }
    }
}
