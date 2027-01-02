using System.Text.Json.Nodes;
using DssHarness.Core.Anchors;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Repository;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The fold family as steps of a run - fold, delete-agent, refresh, rebase - over the verbs' typed facts: the dry run made
/// first and read by its standing, never its code; a consent it lacks, paths its within leaves out and conflicting merges
/// alone asked with what they are about, kept in the step's directory; answered, the dry run made again and the consent
/// given by name only where it names what the question showed; the apply held to what the dry run named, a fold's written
/// ahead to the run's ledger of its folds; and what each wrote answered as its output.
/// </summary>
public sealed class FoldStepTests : AsTheEngineRuns
{
    private const string Agent = "ag";

    private const string RowId = "D-TEST-AGENT-ROW";

    /// <summary>The file both trees change.</summary>
    private const string Both = "src/m.txt";

    private static readonly Dictionary<string, string> Row = new()
    {
        ["status"] = "open",
        ["priority"] = "P2",
        ["trigger"] = "something the agent found",
        ["closing"] = "the fix",
        ["cross-refs"] = "b.txt",
    };

    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: made
            type: create-agent
            agent: worker.md
          - name: fold
            type: fold
            of: made
        """);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A main tree that holds no directory, for a within whose entries are patterns alone.</summary>
    private static readonly TreeDirectories NoDirectories = TreeDirectories.Of("start", []);

    /// <summary>
    /// A fold applies what its dry run named, writing its intent to the run's ledger of its folds before the verb is
    /// called and what it left after, and answers what it wrote, removed, the registry files its rows changed and the rows
    /// it applied - its record saying how the apply ended and under which entry of the ledger.
    /// </summary>
    [Fact]
    public async Task AFold_AppliesWhatItsDryRunNamed_ThroughTheLedger_AndAnswersWhatItWrote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        File.Delete(Path.Combine(worktree, "docs", "x.md"));
        kit.FileRow(Agent, RowId, Row);
        var step = Fold() with { Allow = new FlowAllow([], new FlowList([RowId], null), [], null, []) };

        var folded = await Runner(kit).RunAsync(Run(kit, step), Token);

        Assert.True(folded.Passed, folded.Error);
        Assert.Equal(
            $$$"""{"written":["b.txt"],"deleted":["docs/x.md"],"registries":["{{{AnchorSettings.DefaultPendingAnchorsPath}}}"],"rows":["{{{RowId}}}"],"lines":{"added":1,"removed":1}}""",
            folded.Output!.ToJsonString());

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;
        var entry = Assert.Single(ledger.Folds);

        Assert.Equal(("f1", "applied", "fold", Agent), (entry.Id, entry.State, entry.Instance, entry.Agent));
        Assert.Equal(["b.txt", "docs/x.md", AnchorSettings.DefaultPendingAnchorsPath], entry.Paths.Select(path => path.Path));
        Assert.All(entry.Paths, path => Assert.True(path.Changed));
        Assert.Null(entry.Paths[1].Left);
        Assert.Equal([RowId], entry.Rows);

        var record = kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!;

        Assert.Equal((0, "f1"), (record.Applied!.ExitCode, record.Applied.Ledger));
        Assert.Null(record.Asked);

        // The run has no graph: none is made.
        Assert.False(File.Exists(kit.Layout.GraphManifestFile));
    }

    /// <summary>
    /// A fold whose dry run would write a path its within leaves out asks foldOutside with that path, kept in its record
    /// with where the answer will stand; answered allow, the dry run is made again and the consent given by name, and it
    /// applies - the registry files its rows change never held to within.
    /// </summary>
    [Fact]
    public async Task AFoldOutsideItsWithin_AsksFoldOutside_AndAnAllowGivesItByName_TheRegistriesNeverHeldToIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "c.txt", "new\n");
        kit.FileRow(Agent, RowId, Row);
        var step = Fold() with { Within = new FlowList(["b.txt"], null), Allow = new FlowAllow([], new FlowList([RowId], null), [], null, []) };

        var asked = await Runner(kit).RunAsync(Run(kit, step), Token);

        Assert.Null(asked.Asked);
        Assert.Equal(["c.txt"], asked.DryRun!.Outside);
        Assert.Equal(new FlowFoldQuestion("foldOutside", ["c.txt"]) with { Named = asked.DryRun.Outside }, FlowQuestions.FoldQuestionOf(asked.DryRun));
        Assert.Equal(
            "'fold': the fold of 'ag' would write 'c.txt', which is outside the paths its within names",
            FlowQuestions.FoldProblemOf("fold", asked.DryRun, FlowQuestions.FoldQuestionOf(asked.DryRun)!));

        var record = kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!;

        Assert.Equal(("foldOutside", 0), (record.Asked!.Kind, record.Asked.AnswerAt));
        Assert.Equal(["c.txt"], record.Asked.Named);

        var applied = await Runner(kit).RunAsync(Run(kit, step, [new FlowAnswerGiven("q1", "allow")]), Token);

        Assert.True(applied.Passed, applied.Error);
        Assert.Equal(["b.txt", "c.txt"], Texts(applied.Output!["written"]));
        Assert.Equal([AnchorSettings.DefaultPendingAnchorsPath], Texts(applied.Output!["registries"]));

        var granted = Assert.Single(kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!.Granted);

        Assert.Equal(new FlowFoldGrant("foldOutside", ["c.txt"], "q1", "allow") with { Named = granted.Named }, granted);
    }

    /// <summary>
    /// A consent the question asked is given by name only where the dry run made again names exactly what it showed: an
    /// agent that filed another row since is asked again, with what its dry run names now, its answer standing after the
    /// first's; and a consent given before the trees moved is never passed.
    /// </summary>
    [Fact]
    public async Task AnAnswerGivenBeforeTheTreesMoved_IsNeverPassed_AndTheQuestionIsAskedAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Agent);
        kit.FileRow(Agent, RowId, Row);

        var asked = await Runner(kit).RunAsync(Run(kit, Fold()), Token);

        Assert.Equal("foldNewRows", FlowQuestions.FoldQuestionOf(asked.DryRun!)!.Kind);
        Assert.Equal([RowId], asked.DryRun!.NamedOf(ConsentKind.FoldNewRows));

        kit.FileRow(Agent, "D-TEST-AGENT-TWO", Row);

        var again = await Runner(kit).RunAsync(Run(kit, Fold(), [new FlowAnswerGiven("q1", "allow")]), Token);
        var record = kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!;

        Assert.False(again.Passed);
        Assert.Equal([RowId, "D-TEST-AGENT-TWO"], again.DryRun!.NamedOf(ConsentKind.FoldNewRows));
        Assert.Empty(record.Granted);
        Assert.Equal(1, record.Asked!.AnswerAt);
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));

        var applied = await Runner(kit).RunAsync(Run(kit, Fold(), [new FlowAnswerGiven("q1", "allow"), new FlowAnswerGiven("q2", "allow")]), Token);

        Assert.True(applied.Passed, applied.Error);
        Assert.Equal([RowId, "D-TEST-AGENT-TWO"], Texts(applied.Output!["rows"]));
    }

    /// <summary>
    /// What a step reads where it starts reaches the verb as its option: allow.new from an earlier step's output makes
    /// the row; a name that is no anchor's fails the step 12, naming the key.
    /// </summary>
    [Fact]
    public async Task AllowNewReadWhereTheStepStarts_ReachesTheFold_AndANameFilledWrongFails12()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Agent);
        kit.FileRow(Agent, RowId, Row);
        var step = Fold() with { Allow = new FlowAllow([], new FlowList([], "steps.find.output.ids"), [], null, []) };

        var wrong = await Runner(kit).RunAsync(Run(kit, step, read: Names("allow.new", "not an id")), Token);
        var made = await Runner(kit).RunAsync(Run(kit, step, read: Names("allow.new", RowId)), Token);

        Assert.Equal(HarnessExit.ConfigInvalid, wrong.Exit);
        Assert.StartsWith("'fold' takes allow: new 'not an id' ", wrong.Error, StringComparison.Ordinal);
        Assert.True(made.Passed, made.Error);
        Assert.Equal([RowId], Texts(made.Output!["rows"]));
    }

    /// <summary>
    /// A deletion folds what is left of its agent through the run's ledger of its folds as a fold does; discarding, it
    /// folds nothing, writes no intent, and answers that it wrote nothing.
    /// </summary>
    [Fact]
    public async Task ADeletion_FoldsThroughTheLedger_AndDiscardingFoldsNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var discarding = await kit.CreateAgentAsync("gone");
        OrchestrationKit.Write(discarding, "a.txt", "one\nnot kept\n");

        var deleted = await Deleting(kit).RunAsync(Run(kit, Delete()), Token);
        var discarded = await Deleting(kit).RunAsync(Run(kit, Delete() with { DiscardUncommitted = true }, worksIn: "gone"), Token);

        Assert.True(deleted.Passed, deleted.Error);
        Assert.Equal(["b.txt"], Texts(deleted.Output!["written"]));
        Assert.Equal(AgentStates.Deleted, kit.Record(Agent).State);
        Assert.True(discarded.Passed, discarded.Error);
        Assert.Equal("""{"written":[],"deleted":[],"registries":[],"rows":[],"lines":null}""", discarded.Output!.ToJsonString());

        var entry = Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds);

        Assert.Equal(("delete-agent", Agent, "applied"), (entry.Type, entry.Agent, entry.State));
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// Where the run has a graph, a fold syncs the base by the paths it wrote and deleted alone - a change of the main tree
    /// it did not touch left to the next listing - and holds each view against it; a refresh syncs the view of the worktree
    /// it wrote; a deletion drops its agent's view; each sync a line of the run's sync log naming its step.
    /// </summary>
    [Fact]
    public async Task TheFoldFamily_SyncsTheRunsGraph_ByWhatEachWrote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        File.Delete(Path.Combine(worktree, "docs", "x.md"));
        var request = new DssHarness.Core.Codebase.CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, DssHarness.Core.Codebase.CodebaseGraphShape.Default, OrchestrationKit.Settings.Root, Rebuild: false, "test");
        await kit.Harness.CodebaseGraph.SyncAsync(request with { Worktree = new DssHarness.Core.Codebase.CodebaseGraphWorktree(Agent, worktree) }, Token);
        var store = kit.Harness.OrchestrationStore;
        var untouched = store.ReadGraphManifest(kit.Layout)!.Files["a.txt"];
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby hand\n");

        var folded = await Runner(kit).RunAsync(Run(kit, Fold()), Token);

        Assert.True(folded.Passed, folded.Error);
        var manifest = store.ReadGraphManifest(kit.Layout)!;
        var line = JsonNode.Parse(File.ReadLines(kit.Layout.GraphSyncFile).Last())!;

        Assert.Equal((await kit.Harness.RunGitAsync(kit.Main, ["hash-object", "b.txt"], Token)).StandardOutput.Trim(), manifest.Files["b.txt"].Blob);
        Assert.DoesNotContain("docs/x.md", manifest.Files.Keys);
        Assert.Equal(untouched, manifest.Files["a.txt"]);
        Assert.Equal(("base", "fold:fold", 2), ((string?)line["view"], (string?)line["why"], (int)line["listed"]!));
        Assert.Equal(manifest.Digest, store.ReadGraphView(kit.Layout, Agent)!.Base);
        Assert.Empty(store.ReadGraphView(kit.Layout, Agent)!.Files);
        Assert.True(store.ReadFolds(kit.Layout)!.Folds.Single().Graphed);

        var refresh = new WorkflowStep { Name = "refresh", Type = "refresh", Of = "made", Paths = new FlowList(["a.txt"], null) };
        var refreshed = await Refreshing(kit).RunAsync(Run(kit, refresh), Token);

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal("one\nby hand\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(["a.txt"], store.ReadGraphView(kit.Layout, Agent)!.Files.Keys);
        Assert.Equal((Agent, "refresh:refresh"), ((string?)JsonNode.Parse(File.ReadLines(kit.Layout.GraphSyncFile).Last())!["view"], (string?)JsonNode.Parse(File.ReadLines(kit.Layout.GraphSyncFile).Last())!["why"]));

        var deleted = await Deleting(kit).RunAsync(Run(kit, Delete()), Token);

        Assert.True(deleted.Passed, deleted.Error);
        Assert.Empty(store.GraphViews(kit.Layout));
        Assert.NotNull(store.ReadGraphManifest(kit.Layout));
    }

    /// <summary>
    /// What a fold changed that the graph did not take - its sync failed - stays owed in the run's ledger and is said; the
    /// next sync of the folds takes it, this step's next attempt's among them, and the ledger says the graph took it - and
    /// the base owes it no more, the sync by paths that took it naming it in its line.
    /// </summary>
    [Fact]
    public async Task WhatAFoldChanged_ThatTheGraphDidNotTake_IsOwed_UntilASyncTakesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        var graph = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        graph.SyncPathsAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced?>(new HarnessException(HarnessExit.ToolMissing, "git did not answer.")));
        var output = Substitute.For<DssHarness.Core.Output.IHarnessOutput>();
        var failing = new FlowGraphSyncs(graph, store, Ledger(kit), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);

        var folded = await new FoldStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, store, kit.Harness.AgentService, Ledger(kit), failing, kit.Harness.ItemChanges).RunAsync(Run(kit, Fold()), Token);

        var blob = (await kit.Harness.RunGitAsync(kit.Main, ["hash-object", "b.txt"], Token)).StandardOutput.Trim();
        Assert.True(folded.Passed, folded.Error);
        Assert.Null(store.ReadFolds(kit.Layout)!.Folds.Single().Graphed);
        Assert.NotEqual(blob, store.ReadGraphManifest(kit.Layout)!.Files["b.txt"].Blob);
        output.Received(1).Warn("fold", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (fold:fold): git did not answer. The step goes on; the paths it owes are synced again by the next fold or deletion, and by this step's next attempt.{EachPlaceInDoubt}");

        // The base owes them meanwhile, held in doubt by every answer of the tests changes affect over it.
        Assert.Contains("b.txt", DssHarness.Core.Codebase.CodeGraphSyncLine.OwedOf(store.ReadGraphSyncs(kit.Layout), "base").Select(owed => owed.Path));

        // A sync by paths that takes nothing - the graph's manifest does not read - leaves what it was given owed, the
        // first fold's and the next's alike, and says why; an attempt that ends before it applies anything - its allow
        // filled wrong - takes every fold owed where it starts.
        var nothing = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        nothing.SyncPathsAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced?>(new HarnessException(HarnessExit.Refused, "'graph.json' does not read as one: its schema is 99.") { Unreadable = true }));
        var taking = new FlowGraphSyncs(nothing, store, Ledger(kit), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);
        OrchestrationKit.Write(worktree, "c.txt", "three\n");
        var lines = File.ReadAllLines(kit.Layout.GraphSyncFile).Length;

        var next = await new FoldStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, store, kit.Harness.AgentService, Ledger(kit), taking, kit.Harness.ItemChanges).RunAsync(Run(kit, Fold(), attempt: 2), Token);

        Assert.True(next.Passed, next.Error);
        Assert.Equal([null, null], store.ReadFolds(kit.Layout)!.Folds.Select(fold => fold.Graphed));
        output.Received().Warn("fold", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (fold:fold): 'graph.json' does not read as one: its schema is 99. The step goes on; the paths the run's folds changed stay owed until a whole sync builds the graph again.{EachPlaceInDoubt}");
        var untaken = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllLines(kit.Layout.GraphSyncFile)[lines])!;
        Assert.Equal("'graph.json' does not read as one: its schema is 99.", (string?)untaken["failed"]);
        Assert.Contains("b.txt", untaken["owed"]!.AsArray().Select(path => (string?)path));
        Assert.DoesNotContain("c.txt", store.ReadGraphManifest(kit.Layout)!.Files.Keys);

        var typo = Fold() with { Allow = new FlowAllow([], new FlowList([], "steps.find.output.ids"), [], null, []) };
        var taken = await Runner(kit).RunAsync(Run(kit, typo, attempt: 3, read: Names("allow.new", "not an id")), Token);

        Assert.Equal(HarnessExit.ConfigInvalid, taken.Exit);
        Assert.Equal([true, true], store.ReadFolds(kit.Layout)!.Folds.Select(fold => fold.Graphed));
        Assert.Equal(blob, store.ReadGraphManifest(kit.Layout)!.Files["b.txt"].Blob);
        Assert.Contains("c.txt", store.ReadGraphManifest(kit.Layout)!.Files.Keys);
        Assert.Empty(DssHarness.Core.Codebase.CodeGraphSyncLine.OwedOf(store.ReadGraphSyncs(kit.Layout), "base"));
    }

    /// <summary>
    /// A sync of what the folds changed that a lock of the graph's journal refuses - one another user on this machine
    /// holds, refused with the exit code a manifest that does not read refuses with - is no manifest that does not read:
    /// it is said as a sync that failed, in the lock's own words, which the next fold or this step's next attempt takes up,
    /// never as one that waits for a whole sync to build the graph again. Red where the refusal is told by its exit code.
    /// </summary>
    [Fact]
    public async Task WhatAFoldChanged_WhoseSyncALockRefuses_IsSaidAsASyncThatFailed_NeverAsAManifestThatDoesNotRead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        var locked = ReasonStepRunnerTests.LockOfAnotherUser();
        var graph = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        graph.SyncPathsAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced?>(locked));
        var output = Substitute.For<DssHarness.Core.Output.IHarnessOutput>();
        var refused = new FlowGraphSyncs(graph, store, Ledger(kit), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);

        var folded = await new FoldStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, store, kit.Harness.AgentService, Ledger(kit), refused, kit.Harness.ItemChanges).RunAsync(Run(kit, Fold()), Token);

        Assert.True(folded.Passed, folded.Error);
        Assert.Equal(HarnessExit.Refused, locked.ExitCode);
        Assert.Null(store.ReadFolds(kit.Layout)!.Folds.Single().Graphed);
        output.Received().Warn("fold", $"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (fold:fold): {locked.Message} The step goes on; the paths it owes are synced again by the next fold or deletion, and by this step's next attempt.{EachPlaceInDoubt}");
        output.DidNotReceive().Warn("fold", Arg.Is<string>(said => said.Contains("stay owed until a whole sync builds the graph again", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A ledger of the run's folds that does not read leaves untold what the folds owe the base: the base owes its whole
    /// tree, held in doubt by every answer of the tests changes affect over it until a whole sync of it goes through.
    /// </summary>
    [Fact]
    public async Task AFoldLedgerThatDoesNotRead_LeavesTheBaseOwingItsWholeTree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        File.WriteAllText(kit.Layout.FoldsFile, "{ not a ledger");
        var output = Substitute.For<DssHarness.Core.Output.IHarnessOutput>();
        var syncs = new FlowGraphSyncs(kit.Harness.CodebaseGraph, kit.Harness.OrchestrationStore, Ledger(kit), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);

        await syncs.AfterFoldAsync(Run(kit, Fold()), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Definition), await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), Token);

        Assert.Null(Assert.Single(DssHarness.Core.Codebase.CodeGraphSyncLine.OwedOf(kit.Harness.OrchestrationStore.ReadGraphSyncs(kit.Layout), "base")).Path);
        output.Received(1).Warn("fold", Arg.Is<string>(text => text.StartsWith($"the codebase graph's view 'base' of run '{OrchestrationKit.Orchestrator}' was not synced (fold:fold): ", StringComparison.Ordinal)
            && text.EndsWith("The step goes on; the paths it owes are synced again by the next fold or deletion, and by this step's next attempt. Until a whole sync of it goes through, every answer of the tests changes affect over it runs every test.", StringComparison.Ordinal)));
    }

    /// <summary>What the warning of a failed sync of a view by paths says is held in doubt meanwhile.</summary>
    private const string EachPlaceInDoubt = " Every answer of the tests changes affect over it takes each place it was to take as changed until a sync of it takes that place - by its path, or whole - or a check of it looks at the file there.";

    /// <summary>
    /// The view a drop that failed left of a deleted agent is dropped by the engine's next sync of the run's graph, which
    /// drops the view of every agent no longer live.
    /// </summary>
    [Fact]
    public async Task AViewADropLeft_IsDroppedByTheEnginesNextSync()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var worktree = await kit.CreateAgentAsync(Agent);
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit) with { Worktree = new DssHarness.Core.Codebase.CodebaseGraphWorktree(Agent, worktree) }, Token);
        var graph = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        graph.DropViewAsync(Arg.Any<OrchestratorLayout>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("the view is held open.")));
        var output = Substitute.For<DssHarness.Core.Output.IHarnessOutput>();
        var failing = new FlowGraphSyncs(graph, store, Ledger(kit), kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.FileSystem, output, TimeProvider.System);

        var deleted = await new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, store, kit.Harness.AgentService, Ledger(kit), failing, kit.Harness.ItemChanges, kit.Harness.RerunTree).RunAsync(Run(kit, Delete()), Token);

        Assert.True(deleted.Passed, deleted.Error);
        Assert.Equal([Agent], store.GraphViews(kit.Layout));
        output.Received().Warn("delete-agent", $"the codebase graph's view '{Agent}' of run '{OrchestrationKit.Orchestrator}' was not dropped (delete:delete-agent): the view is held open. The step goes on; the engine's next sync of the run's graph drops it again.");

        await kit.Harness.GraphSyncs.AtStartAsync(Run(kit, new WorkflowStep { Name = "think", Type = "reason" }, worksIn: null), Token);

        Assert.Empty(store.GraphViews(kit.Layout));
    }

    /// <summary>
    /// A rebase that moved an agent's worktree syncs that agent's view, and a refresh of an agent the graph has no view of
    /// makes none: the graph keeps the views the run made.
    /// </summary>
    [Fact]
    public async Task ARebaseSyncsItsTargetsView_AndARefreshMakesNoneTheRunDidNot()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var worktree = await kit.CreateAgentAsync(Agent);
        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit), Token);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby hand\n");

        var refreshed = await Refreshing(kit).RunAsync(Run(kit, new WorkflowStep { Name = "refresh", Type = "refresh", Of = "made", Paths = new FlowList(["a.txt"], null) }), Token);

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Empty(store.GraphViews(kit.Layout));

        await kit.Harness.CodebaseGraph.SyncAsync(GraphRequest(kit) with { Worktree = new DssHarness.Core.Codebase.CodebaseGraphWorktree(Agent, worktree) }, Token);
        OrchestrationKit.Write(kit.Main, "c.txt", "three\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a file the agent's base lacks", Token);

        var rebased = await new RebaseStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, store, kit.Harness.AgentService, kit.Harness.GraphSyncs, kit.Harness.ItemChanges)
            .RunAsync(Run(kit, new WorkflowStep { Name = "rebase", Type = "rebase", Of = "made" }), Token);
        var line = JsonNode.Parse(File.ReadLines(kit.Layout.GraphSyncFile).Last())!;

        Assert.True(rebased.Passed, rebased.Error);
        Assert.Equal((Agent, "rebase:rebase"), ((string?)line["view"], (string?)line["why"]));
        Assert.True(File.Exists(Path.Combine(worktree, "c.txt")));
    }

    /// <summary>A whole sync of the base of the kit's run.</summary>
    private static DssHarness.Core.Codebase.CodebaseGraphSync GraphRequest(OrchestrationKit kit)
        => new(new HarnessLayout(kit.Main, kit.Main), kit.Layout, DssHarness.Core.Codebase.CodebaseGraphShape.Default, OrchestrationKit.Settings.Root, Rebuild: false, "test");

    /// <summary>
    /// A refresh refused for conflicting merges alone hands every path that does not conflict, then asks foldConflicts of
    /// those it left, naming them - kept in its record; one over a clean merge nobody asked for asks foldTwoChanges, and
    /// answered merge takes it.
    /// </summary>
    [Fact]
    public async Task ARefresh_HandsWhatDoesNotConflict_ThenAsksOfTheRest_AndAMergeAnswerTakesACleanOne()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file both trees will change", Token);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, Both, AgentFoldMergeTests.Text((2, "AGENT 2")));
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((2, "MAIN 2")));
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var step = new WorkflowStep { Name = "refresh", Type = "refresh", Of = "made", Paths = new FlowList(["a.txt", Both], null) };

        var refreshed = await Refreshing(kit).RunAsync(Run(kit, step), Token);

        Assert.Equal("foldConflicts", FlowQuestions.FoldQuestionOf(refreshed.DryRun!)!.Kind);
        Assert.Equal([Both], refreshed.DryRun!.Conflicting);
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal([Both], kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("refresh", Agent))!.LeftConflicting);

        // The person reconciles it by hand to what merges clean, and the next attempt asks the merge of it.
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((9, "MAIN 9")));

        var merging = await Refreshing(kit).RunAsync(Run(kit, step, attempt: 2), Token);

        Assert.Equal("foldTwoChanges", FlowQuestions.FoldQuestionOf(merging.DryRun!)!.Kind);
        Assert.Equal([Both], merging.DryRun!.NamedOf(ConsentKind.FoldTwoChanges));

        var merged = await Refreshing(kit).RunAsync(Run(kit, step, [new FlowAnswerGiven("q2", "merge")], attempt: 2), Token);

        Assert.True(merged.Passed, merged.Error);
        Assert.Contains("MAIN 9", OrchestrationKit.Read(worktree, Both), StringComparison.Ordinal);
        Assert.Contains("AGENT 2", OrchestrationKit.Read(worktree, Both), StringComparison.Ordinal);
    }

    /// <summary>
    /// A fold step over a file a person changed where git was told not to look asks no question a workflow's own answer could
    /// give, and takes no merge its allow names: it fails naming the path, with nothing written in either tree.
    /// </summary>
    /// <param name="named">Whether the step's allow names the path to be merged.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFoldOverAPersonsMarkedChange_AsksNoMerge_AndTakesNone(bool named)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file both trees will change", Token);
        var worktree = await kit.CreateAgentAsync(Agent);
        await kit.GitAsync(kit.Main, "update-index", "--assume-unchanged", "--", "b.txt");
        OrchestrationKit.Write(kit.Main, "b.txt", AgentFoldMergeTests.Text((9, "MY SECRET")));
        OrchestrationKit.Write(worktree, "b.txt", AgentFoldMergeTests.Text((2, "AGENT 2")));
        var step = named ? Fold() with { Allow = new FlowAllow([], null, [], new FlowList(["b.txt"], null), []) } : Fold();

        var folded = await Runner(kit).RunAsync(Run(kit, step), Token);

        Assert.False(folded.Passed);
        var stood = Assert.IsType<FlowDryRun>(folded.DryRun);

        // A refusal that raises no question fails its step, with these words.
        Assert.Equal(RequestStanding.Refused, stood.Standing);
        Assert.Null(FlowQuestions.FoldQuestionOf(stood));
        Assert.Contains("'b.txt'", stood.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("MY SECRET", string.Join('\n', stood.Lines.Prepend(stood.Summary)), StringComparison.Ordinal);
        Assert.Equal(AgentFoldMergeTests.Text((9, "MY SECRET")), OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentFoldMergeTests.Text((2, "AGENT 2")), OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>A rebase over a conflict moves nothing and asks foldConflicts, its base where it was.</summary>
    [Fact]
    public async Task ARebaseOverAConflict_MovesNothing_AndAsksFoldConflicts()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        var based = kit.Record(Agent).Base;
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var step = new WorkflowStep { Name = "rebase", Type = "rebase", Of = "made" };

        var asked = await new RebaseStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, kit.Harness.GraphSyncs, kit.Harness.ItemChanges).RunAsync(Run(kit, step), Token);

        Assert.Equal("foldConflicts", FlowQuestions.FoldQuestionOf(asked.DryRun!)!.Kind);
        Assert.Equal(["b.txt"], asked.DryRun!.Conflicting);
        Assert.Equal(based, kit.Record(Agent).Base);
    }

    /// <summary>
    /// A step of others keeps what it did to each target in its own directory under targets/&lt;agent&gt;/, and a refresh
    /// whose paths expression yielded none is done, having weighed nothing.
    /// </summary>
    [Fact]
    public async Task AStepOfOthers_KeepsEachTargetsRecordUnderTargets_AndARefreshOfNothingIsDone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var others = new WorkflowStep { Name = "refresh", Type = "refresh", Others = "made", Paths = new FlowList(["a.txt"], null) };

        var refreshed = await Refreshing(kit).RunAsync(Run(kit, others, worksIn: null, target: Agent), Token);
        var none = Substitute.For<IAgentService>();
        var nothing = await new RefreshStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, none, kit.Harness.GraphSyncs, kit.Harness.ItemChanges).RunAsync(
            Run(kit, others with { Paths = new FlowList([], "steps.find.output.paths") }, worksIn: null, target: Agent, read: Names("paths")),
            Token);

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.NotNull(kit.Harness.OrchestrationStore.ReadFoldRecord(OrchestratorLayout.TargetDirectory(kit.Layout.InstanceDirectory("refresh", null), Agent)));
        Assert.Null(kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("refresh", Agent)));
        Assert.True(nothing.Passed);
        _ = await none.DidNotReceive().RefreshAsync(Arg.Any<RefreshAgentRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The step reads its dry run's standing, typed, never its code: a dry run that could not be weighed ends it with its
    /// own code; refused or lacking a consent, it asks - whatever the code; sound with a run holding its tree, it ends 13
    /// with the cause of a held lock where that run is the one thing in the way; holding only a copy, or another program its
    /// files, 21 where the deletion writes before its removal and 13 with the cause that ends by itself where it does not, each
    /// tried again by the retry table; sound and free, it applies - its dry run and its apply each asked as a run's.
    /// </summary>
    [Theory]
    [InlineData("unweighed", HarnessExit.CommandFailed, "ends", HarnessExit.CommandFailed, OutcomeCause.None)]
    [InlineData("conflict", HarnessExit.Refused, "asks", HarnessExit.Refused, OutcomeCause.None)]
    [InlineData("other", HarnessExit.Refused, "asks", HarnessExit.Refused, OutcomeCause.None)]
    [InlineData("consent", HarnessExit.Refused, "asks", HarnessExit.Refused, OutcomeCause.None)]
    [InlineData("heldTree", HarnessExit.Refused, "ends", HarnessExit.Refused, OutcomeCause.LockHeld)]
    [InlineData("heldCopy", HarnessExit.Incomplete, "ends", HarnessExit.Incomplete, OutcomeCause.None)]
    [InlineData("heldCopyFirst", HarnessExit.Refused, "ends", HarnessExit.Refused, OutcomeCause.LockHeld)]
    [InlineData("heldFilesFirst", HarnessExit.Refused, "ends", HarnessExit.Refused, OutcomeCause.FilesHeld)]
    [InlineData("unreadLock", HarnessExit.Refused, "ends", HarnessExit.Refused, OutcomeCause.None)]
    [InlineData("sound", HarnessExit.Success, "applies", HarnessExit.Success, OutcomeCause.None)]
    public async Task TheDryRunsStanding_DecidesTheStep_NeverItsCode(string row, int dryCode, string does, int stepCode, OutcomeCause cause)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var (standing, refusals, needs, dryCause) = row switch
        {
            "unweighed" => ((RequestStanding?)null, Array.Empty<RefusalKind>(), Array.Empty<ConsentKind>(), OutcomeCause.None),
            "conflict" => (RequestStanding.Refused, [RefusalKind.Conflict], [], OutcomeCause.None),
            "other" => (RequestStanding.Refused, [RefusalKind.Other], [], OutcomeCause.None),
            "consent" => (RequestStanding.NeedsConsent, [], [ConsentKind.FoldNewRows], OutcomeCause.None),
            "heldTree" or "heldCopyFirst" => (RequestStanding.Sound, [], [], OutcomeCause.LockHeld),
            "heldFilesFirst" => (RequestStanding.Sound, [], [], OutcomeCause.FilesHeld),
            _ => (RequestStanding.Sound, Array.Empty<RefusalKind>(), Array.Empty<ConsentKind>(), OutcomeCause.None),
        };
        var dry = Answer(dryCode, "the dry run", standing, needs, refusals, dryCause);
        var agents = Scripted(dry, Answer(HarnessExit.Success, "folded", RequestStanding.Sound, [], []));

        var result = await new FoldStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges).RunAsync(Run(kit, Fold()), Token);

        switch (does)
        {
            case "asks":
                Assert.NotNull(result.DryRun);
                Assert.Equal(stepCode, result.Exit);
                Assert.Equal(row switch { "conflict" => "foldConflicts", "consent" => "foldNewRows", _ => null }, FlowQuestions.FoldQuestionOf(result.DryRun)?.Kind);
                break;
            case "ends":
                Assert.Null(result.DryRun);
                Assert.False(result.Passed);
                Assert.Equal((stepCode, cause), (result.Exit, result.Cause));
                Assert.Equal(row.StartsWith("held", StringComparison.Ordinal), FlowRetry.RunsAgain(stepCode, result.Cause));
                break;
            default:
                Assert.True(result.Passed, result.Error);
                break;
        }

        _ = await agents.Received(does == "applies" ? 1 : 0).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());

        // Its dry run and its apply alike are asked as a run's, which no closure.json is asked of.
        _ = await agents.DidNotReceive().FoldAsync(Arg.Is<FoldAgentRequest>(request => !request.ByRun), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A deletion whose copies kept in the worktree the disk would not give ends its step in that failure's code, asking
    /// nobody, as its apply would end; one over a copy that cannot be told asks, for a person can put that right. Each
    /// dry run is the answer of the one rule (<see cref="DryRuns.Answer"/>). Red where what keeps a removal leaves the request
    /// refused whatever it is, so a disk that fails is asked about as a refusal.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.FileFailed, true)]
    [InlineData(HarnessExit.Refused, false)]
    public async Task ADeletionWhoseKeptCopiesCannotBeTaken_EndsItsStepOverAFileFailure_AndAsksOverOneNobodyCanTell(int code, bool ends)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var dry = DryRuns.Answer(CommandOutcome.Ok("would delete"), RequestStanding.Sound, new TreeHeld([], null, null, KeptCopiesAsked.Of([KeptCopyLine.Stopping("a copy kept in it", code)], [], KeptCopiesEnd.Coded(code))), begins: false);
        var agents = Substitute.For<IAgentService>();
        agents.DeleteAsync(Arg.Any<DeleteAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Answer(dry.Outcome.ExitCode, dry.Outcome.Message, dry.Standing, [], dry.Standing is RequestStanding.Refused ? [RefusalKind.Other] : [])));

        var result = await new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree)
            .RunAsync(Run(kit, Delete()), Token);

        Assert.Equal((code, ends), (result.Exit, result.DryRun is null));
        Assert.False(result.Passed);
        _ = await agents.DidNotReceive().DeleteAsync(Arg.Is<DeleteAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A fold refused names each path it was refused for in what its step says: from its dry run, and - where its dry run
    /// stood and its apply was refused - from the apply, each beneath the summary. Red where the step keeps the summary alone.
    /// </summary>
    [Fact]
    public async Task ARefusedFold_SaysTheLinesTheFoldSaid_FromItsDryRunAndFromItsApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");

        var refused = await Runner(kit).RunAsync(Run(kit, Fold()), Token);

        Assert.StartsWith($"{refused.DryRun!.Summary}\n", refused.DryRun.Said, StringComparison.Ordinal);
        Assert.Contains("\n  'b.txt': ", refused.DryRun.Said, StringComparison.Ordinal);

        var held = UseCaseResult<AgentVerbFacts>.From(CommandOutcome.Failed(HarnessExit.Refused, "held") with { Cause = OutcomeCause.LockHeld, Details = ["  run 'r' holds it"] });
        var applied = await Folding(kit, Scripted(Sound("b.txt"), held)).RunAsync(Run(kit, Fold()), Token);

        Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld, "held\n  run 'r' holds it"), (applied.Exit, applied.Cause, applied.Error));
    }

    /// <summary>
    /// An apply refused under its hold for what its dry run never named - its trees moved between the two - is weighed
    /// again, and the apply is held to exactly what the dry run named; one a run holds the tree of, or whose files another
    /// program holds, is waited out by the retry table, never weighed again here.
    /// </summary>
    /// <param name="cause">What ends by itself.</param>
    [Theory]
    [InlineData(OutcomeCause.LockHeld)]
    [InlineData(OutcomeCause.FilesHeld)]
    public async Task AnApplyItsTreesMovedUnder_IsWeighedAgain_AndOneARunHolds_IsLeftToTheRetries(OutcomeCause cause)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var named = new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] };
        var sound = Answer(HarnessExit.Success, "would fold", RequestStanding.Sound, [], [], planned: named);
        var moved = Answer(HarnessExit.Refused, "the trees moved", RequestStanding.Refused, [], [RefusalKind.Other]);
        var held = Answer(HarnessExit.Refused, "held", RequestStanding.Sound, [], [], cause);

        var once = Scripted(sound, moved, Answer(HarnessExit.Success, "folded", RequestStanding.Sound, [], []));
        var waiting = Scripted(sound, held);

        var passed = await Folding(kit, once).RunAsync(Run(kit, Fold()), Token);
        var lockHeld = await Folding(kit, waiting).RunAsync(Run(kit, Fold()), Token);

        Assert.True(passed.Passed, passed.Error);
        _ = await once.Received(2).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply && ReferenceEquals(request.Expected, named)), Arg.Any<CancellationToken>());
        Assert.Equal((HarnessExit.Refused, cause), (lockHeld.Exit, lockHeld.Cause));
        _ = await waiting.Received(1).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// An apply its trees moved under is weighed again for as long as they keep moving, never to a count of passes: a fold
    /// whose dry run names something new on each of five passes, its apply refused under its hold each time, applies on
    /// the sixth, held to what that pass's dry run named - as one of many agents folding into one tree at once does.
    /// </summary>
    [Fact]
    public async Task AFoldWhoseTreesMoveFiveTimes_AppliesOnTheSixth()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var dries = Enumerable.Range(1, 6).Select(pass => Sound("b.txt", $"moved-{pass}.txt")).ToArray();
        var moved = Answer(HarnessExit.Refused, "the trees moved", RequestStanding.Refused, [], [RefusalKind.Other]);
        var agents = Moving(dries, moved, moved, moved, moved, moved, Answer(HarnessExit.Success, "folded", RequestStanding.Sound, [], []));

        var folded = await Folding(kit, agents).RunAsync(Run(kit, Fold()), Token);

        Assert.True(folded.Passed, folded.Error);
        _ = await agents.Received(6).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());
        _ = await agents.Received(1).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply && ReferenceEquals(request.Expected, dries[5].Facts!.Planned)), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A fold whose trees come back to a state a pass weighed before is a cycle: weighed again it would go round for ever,
    /// so it fails on the pass that came back, with what its apply said and how its trees came round. One whose trees stand
    /// as the pass before found them fails on its second pass the same way, for its apply would be refused the same.
    /// </summary>
    [Fact]
    public async Task TreesThatReturnToAnEarlierState_AreACycle()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var one = Sound("b.txt");
        var other = Sound("b.txt", "c.txt");
        var moved = Answer(HarnessExit.Refused, "the trees moved", RequestStanding.Refused, [], [RefusalKind.Other]);
        var cycling = Moving([one, other, one], moved);
        var standing = Moving([one], moved);

        var cycled = await Folding(kit, cycling).RunAsync(Run(kit, Fold()), Token);
        var stood = await Folding(kit, standing).RunAsync(Run(kit, Fold()), Token);

        Assert.Equal(
            (HarnessExit.Refused, "the trees moved. Weighed 3 times, its trees came back to what an earlier pass weighed: weighed again, they would go round for ever."),
            (cycled.Exit, cycled.Error));
        _ = await cycling.Received(3).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());
        Assert.Equal(
            (HarnessExit.Refused, "the trees moved. Weighed twice, its trees held what the pass before weighed: weighed again, the apply would be refused the same."),
            (stood.Exit, stood.Error));
        _ = await standing.Received(2).FoldAsync(Arg.Is<FoldAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());
    }

    /// <summary>A dry run that stands sound and would write <paramref name="written"/> into the main tree.</summary>
    private static UseCaseResult<AgentVerbFacts> Sound(params string[] written)
        => Answer(HarnessExit.Success, "would fold", RequestStanding.Sound, [], [], planned: new AgentPlanned([], [], [], [], null) { Written = written });

    /// <summary>The fold step over <paramref name="agents"/> and the run's ledger of its folds.</summary>
    private static FoldStepRunner Folding(OrchestrationKit kit, IAgentService agents)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges);

    /// <summary>
    /// A machine with no room for any one git a step of the fold family starts before its verb applies - each question of the
    /// repository, of its dry run and of what it takes - costs the step a retry: it ends unmeasured, neither tree touched, and
    /// run again it does what it was asked, a fold's ledger holding each intent it settled and the one it applied.
    /// </summary>
    [Theory]
    [InlineData("fold")]
    [InlineData("delete-agent")]
    [InlineData("refresh")]
    [InlineData("rebase")]
    public async Task AStepTheMachineDidNotAnswer_IsRunAgain_UntilItsVerbApplies(string type)
    {
        using var temp = new TempDirectory();
        NoRoomAt machine = null!;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => machine = new NoRoomAt(inner));
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");

        if (type is "refresh" or "rebase")
        {
            OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        }

        if (type == "rebase")
        {
            await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        }

        var (step, runner) = type switch
        {
            "fold" => (Fold(), (IFlowStepTypeRunner)Runner(kit)),
            "delete-agent" => (Delete(), Deleting(kit)),
            "refresh" => (Refresh("a.txt"), Refreshing(kit)),
            _ => (Rebase(), Rebasing(kit)),
        };
        var watched = new Watched(runner);
        var steps = new FlowStepRunners([watched], kit.Harness.GraphSyncs);
        var (mains, agents) = (OrchestrationKit.Read(kit.Main, "b.txt"), OrchestrationKit.Read(worktree, "a.txt"));
        FlowStepResult? ended = null;
        var at = 0;

        while (ended is null)
        {
            machine.Fails(++at);

            try
            {
                ended = await steps.RunAsync(Run(kit, step, attempt: at), Token);
            }
            catch (DssHarness.Core.Processes.ProgramStartException) when (watched.Write!.Begun)
            {
                // Its verb was asked to apply: what the machine did not answer then ends the step, as it was raised.
                break;
            }
            catch (HarnessException unmeasured)
            {
                Assert.Equal((LegExit.InputsMoved, true, false), (unmeasured.ExitCode, unmeasured.NotAnswered, watched.Write!.Begun));
                Assert.Equal((mains, agents), (OrchestrationKit.Read(kit.Main, "b.txt"), OrchestrationKit.Read(worktree, "a.txt")));
            }
        }

        // Every start before the verb applied was met, the first questions of the repository and the dry run's among them.
        Assert.True(at > 5, $"the verb applied at the start {at}");
        machine.Fails(0);
        ended ??= await steps.RunAsync(Run(kit, step, attempt: at + 1), Token);

        Assert.True(ended.Passed, ended.Error);

        if (type is "fold" or "delete-agent")
        {
            Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
            Assert.Equal("applied", kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds[^1].State);
        }
        else
        {
            Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        }
    }

    /// <summary>
    /// A dry run that answers that git did not answer it - it raises nothing - ends its step unmeasured, to be run again, its
    /// words kept; one after an apply its trees moved under ends the step as it answered, for that apply was asked.
    /// </summary>
    [Fact]
    public async Task ADryRunGitDidNotAnswer_IsUnmeasured_UntilAnApplyWasAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var unanswered = UseCaseResult<AgentVerbFacts>.From(Answer(DssHarness.Core.Git.GitFailure.Exit, "git gave no answer", null, [], []).Outcome with { GitFailed = true });
        var moved = Answer(HarnessExit.Refused, "the trees moved", RequestStanding.Refused, [], [RefusalKind.Other]);

        var before = await Folding(kit, Scripted(unanswered)).RunAsync(Run(kit, Fold()), Token);
        var after = await Folding(kit, Moving([Sound("b.txt"), unanswered], moved)).RunAsync(Run(kit, Fold(), attempt: 2), Token);

        Assert.Equal((LegExit.InputsMoved, true, "git gave no answer. It says nothing of the work."), (before.Exit, before.NotAnswered, before.Error));
        Assert.Equal((DssHarness.Core.Git.GitFailure.Exit, false, "git gave no answer"), (after.Exit, after.NotAnswered, after.Error));
    }

    /// <summary>Runs a step by <paramref name="inner"/>, keeping whether each attempt began to write.</summary>
    private sealed class Watched(IFlowStepTypeRunner inner) : IFlowStepTypeRunner
    {
        public string Type => inner.Type;

        public bool TellsItsWrite => inner.TellsItsWrite;

        public FlowStepWrite? Write { get; private set; }

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Write = run.Write;
            return inner.RunAsync(run, cancellationToken);
        }
    }

    /// <summary>
    /// The ledger settles each fold as it ended: an apply that stopped (21) stopped, with what it recorded it left - each
    /// path as it found it where it never began to write; one that threw after its intent was written interrupted, before
    /// the exception goes on; and an intent a crash left - nothing written after it - interrupted where the next attempt
    /// starts, before it folds anything; an apply that went through, by what it recorded under its hold.
    /// </summary>
    [Fact]
    public async Task TheLedger_SettlesAStoppedApply_AThrownOne_AndAnIntentACrashLeft()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var named = new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] };
        var sound = Answer(HarnessExit.Success, "would fold", RequestStanding.Sound, [], [], planned: named);
        var throwing = Substitute.For<IAgentService>();
        throwing.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<FoldAgentRequest>().Apply ? Task.FromException<UseCaseResult<AgentVerbFacts>>(new IOException("the disk went away")) : Task.FromResult(sound));
        FoldStepRunner Folding(IAgentService agents) => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges);

        var stopped = await Folding(Scripted(sound, Answer(HarnessExit.Incomplete, "stopped part way", null, [], []))).RunAsync(Run(kit, Fold()), Token);
        var thrown = await Assert.ThrowsAsync<IOException>(() => Folding(throwing).RunAsync(Run(kit, Fold(), attempt: 2), Token));

        // Settled before the exception went on, not left for the next attempt.
        Assert.Equal(FlowFoldEntry.Interrupted, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of("f2")!.State);

        var crashed = await Ledger(kit).IntendAsync(kit.Layout, kit.Main, "fold", 3, "fold", Agent, named, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var after = await Folding(Scripted(sound, Answer(HarnessExit.Success, "folded", RequestStanding.Sound, [], []))).RunAsync(Run(kit, Fold(), attempt: 4), Token);
        var folds = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds;

        Assert.Equal((HarnessExit.Incomplete, "stopped part way"), (stopped.Exit, stopped.Error));
        Assert.Equal("the disk went away", thrown.Message);
        Assert.Equal("f3", crashed);
        Assert.True(after.Passed, after.Error);
        Assert.Equal(
            [("f1", 1, "stopped"), ("f2", 2, "interrupted"), ("f3", 3, "interrupted"), ("f4", 4, "applied")],
            folds.Select(fold => (fold.Id, fold.Attempt, fold.State)));
        Assert.All(folds, fold => Assert.False(Assert.Single(fold.Paths).Changed));
        Assert.Empty(FoldLedger.Uncommitted(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout), differing: null));
    }

    /// <summary>
    /// An answer that came back to a dry run that could not be weighed waits on, where it stands: the step ends with the
    /// dry run's own code, its question kept, and the attempt that can weigh it gives the consent by name.
    /// </summary>
    [Fact]
    public async Task AnAnswerToADryRunNotWeighed_WaitsOn_ForTheAttemptThatCanWeighIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var lacking = Answer(HarnessExit.Refused, "lacks --new", RequestStanding.NeedsConsent, [ConsentKind.FoldNewRows], [], planned: new AgentPlanned([], [], [], [], null) { NewRows = [RowId] });
        var unweighed = Answer(HarnessExit.CommandFailed, "could not be read", null, [], []);
        var drys = new Queue<UseCaseResult<AgentVerbFacts>>([lacking, unweighed, lacking, lacking]);
        var agents = Substitute.For<IAgentService>();
        agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<FoldAgentRequest>().Apply ? Answer(HarnessExit.Success, "folded", RequestStanding.Sound, [], [])
                : call.Arg<FoldAgentRequest>().Allowances.New.Count > 0 ? Answer(HarnessExit.Success, "would fold", RequestStanding.Sound, [], []) : drys.Dequeue()));
        var runner = new FoldStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges);
        var answered = new[] { new FlowAnswerGiven("q1", "allow") };

        var asked = await runner.RunAsync(Run(kit, Fold()), Token);
        var unread = await runner.RunAsync(Run(kit, Fold(), answered), Token);
        var record = kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!;
        var applied = await runner.RunAsync(Run(kit, Fold(), answered), Token);

        Assert.NotNull(asked.DryRun);
        Assert.Equal((HarnessExit.CommandFailed, "could not be read"), (unread.Exit, unread.Error));
        Assert.Equal(new FlowFoldAsked("foldNewRows", [RowId], 0) with { Named = record.Asked!.Named }, record.Asked);
        Assert.True(applied.Passed, applied.Error);
        Assert.Equal([RowId], Assert.Single(kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!.Granted).Named);
    }

    /// <summary>
    /// A deletion of an agent whose deletion began - closed, its fold made - folds nothing: it writes no intent, holds no
    /// path to within, and takes no allowance, whatever its allow names, and is asked as a run's; a fold a crash left after
    /// the closing - what it left recorded under its hold, and nothing after - is settled all the same, by that record, and
    /// the run's graph's base is synced by what it changed.
    /// </summary>
    [Fact]
    public async Task ADeletionOfAClosedAgent_FoldsNothing_AndTakesNoAllowance()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Agent);
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, Agent, record => record with
        {
            State = AgentStates.Closed,
            Abandoned = false,
            Closing = new AgentClosing { At = DateTimeOffset.UnixEpoch, Evidence = string.Empty, Stamp = "stamp", Held = [] },
        });
        var sound = Answer(HarnessExit.Success, "would delete", RequestStanding.Sound, [], [], planned: new AgentPlanned([], [], [], [], null) { Written = ["c.txt"] });
        var agents = Substitute.For<IAgentService>();
        agents.DeleteAsync(Arg.Any<DeleteAgentRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(sound));
        var step = Delete() with { Within = new FlowList(["b.txt"], null), Allow = new FlowAllow([], new FlowList(["not an id"], null), [], null, []) };
        var crashed = await Ledger(kit).IntendAsync(kit.Layout, kit.Main, "delete", 1, "delete-agent", Agent, new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        // The run has a graph, and what the crashed fold wrote reaches its base where the ledger settles it.
        await kit.Harness.CodebaseGraph.SyncAsync(new DssHarness.Core.Codebase.CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, DssHarness.Core.Codebase.CodebaseGraphShape.Default, OrchestrationKit.Settings.Root, Rebuild: false, "test"), Token);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nwritten by the fold that crashed\n");
        await OrchestrationKit.WrittenAsync(Ledger(kit), kit.Layout, kit.Main, crashed);

        var deleted = await new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree).RunAsync(Run(kit, step, attempt: 2), Token);

        Assert.True(deleted.Passed, deleted.Error);
        Assert.Equal(
            (await kit.Harness.RunGitAsync(kit.Main, ["hash-object", "b.txt"], Token)).StandardOutput.Trim(),
            kit.Harness.OrchestrationStore.ReadGraphManifest(kit.Layout)!.Files["b.txt"].Blob);
        Assert.Contains("\"why\":\"delete:delete-agent\"", File.ReadLines(kit.Layout.GraphSyncFile).Last(), StringComparison.Ordinal);
        Assert.Equal((crashed, FlowFoldEntry.Interrupted), Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds) is var entry ? (entry.Id, entry.State) : default);
        _ = await agents.Received(1).DeleteAsync(
            Arg.Is<DeleteAgentRequest>(request => request.Apply && request.Expected == null && request.Allowances.New.Count == 0 && request.ByRun),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A refresh whose merge names a path whose merge conflicts hands every other path all the same - the conflicting one
    /// left, never merged - and asks foldConflicts of it.
    /// </summary>
    [Fact]
    public async Task ARefreshWhoseMergeNamesAConflictingPath_HandsTheRest_AndAsksOfIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file both trees will change", Token);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, Both, AgentFoldMergeTests.Text((2, "AGENT 2")));
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((2, "MAIN 2")));
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var step = new WorkflowStep { Name = "refresh", Type = "refresh", Of = "made", Paths = new FlowList(["a.txt", Both], null), Merge = new FlowList([Both], null) };

        var refreshed = await Refreshing(kit).RunAsync(Run(kit, step), Token);

        Assert.Equal("foldConflicts", FlowQuestions.FoldQuestionOf(refreshed.DryRun!)!.Kind);
        Assert.Equal([Both], refreshed.DryRun!.Conflicting);
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Contains("AGENT 2", OrchestrationKit.Read(worktree, Both), StringComparison.Ordinal);
    }

    /// <summary>
    /// A ledger that cannot settle a fold loses nothing the apply said: an apply that threw part way through its write, and
    /// could not record what it left, goes on with its own exception - the ledger's read of the tree failing as well, the
    /// fold left for the next attempt, which settles it - and one that answered is kept in the step's directory, with the
    /// ledger's entry it was intended under, before a settle that fails: here, of an apply that went through and recorded
    /// no write, which the engine never answers.
    /// </summary>
    [Fact]
    public async Task ALedgerThatCannotSettle_KeepsTheApplysOwnException_AndWhatItAnswered()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\n");
        var named = new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] };
        var sound = Answer(HarnessExit.Success, "would fold", RequestStanding.Sound, [], [], planned: named);
        var folded = Answer(HarnessExit.Success, "folded", RequestStanding.Sound, [], []);
        var tree = new UnreadableWhenAsked(kit.Harness.FileSystem, Path.Combine(kit.Main, "b.txt"));
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, tree, TimeProvider.System);
        var agents = Substitute.For<IAgentService>();
        var applies = 0;
        agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var request = call.Arg<FoldAgentRequest>();

                if (!request.Apply)
                {
                    return sound;
                }

                // The tree cannot be read from the moment the apply is called: the read after it fails. The first apply
                // begins its write, as the verb records it under its hold, and throws before it can record what it left.
                tree.Unreadable = true;

                if (++applies > 1)
                {
                    return folded;
                }

                await OrchestrationKit.WritingAsync(request.Intent!.Ledger, request.Intent.Layout, request.StartDirectory, request.Intent.Id);
                throw new IOException("the disk went away");
            });
        FoldStepRunner Folding() => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, ledger, kit.Harness.GraphSyncs, kit.Harness.ItemChanges);

        var thrown = await Assert.ThrowsAsync<IOException>(() => Folding().RunAsync(Run(kit, Fold()), Token));

        Assert.Equal("the disk went away", thrown.Message);
        Assert.Equal(FlowFoldEntry.Writing, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of("f1")!.State);

        tree.Unreadable = false;
        var unsettled = await Assert.ThrowsAsync<HarnessException>(() => Folding().RunAsync(Run(kit, Fold(), attempt: 2), Token));
        var applied = kit.Harness.OrchestrationStore.ReadFoldRecord(kit.Layout.InstanceDirectory("fold", Agent))!.Applied;

        Assert.Equal(HarnessExit.InternalError, unsettled.ExitCode);
        Assert.Equal((HarnessExit.Success, "folded", "f2"), (applied!.ExitCode, applied.Summary, applied.Ledger));
        Assert.Equal(
            [("f1", FlowFoldEntry.Interrupted), ("f2", FlowFoldEntry.Intended)],
            kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds.Select(fold => (fold.Id, fold.State)));
    }

    /// <summary>
    /// A deletion run again once its agent was deleted - its ending cut off before it was recorded, by a stop that drained
    /// it, a time limit or a crash - is done, with the output its directory kept of the apply: it calls nothing, folds
    /// nothing again, and its agent counts open no more.
    /// </summary>
    [Fact]
    public async Task ADeletionRunAgainOnceItsAgentWasDeleted_IsDone_WithWhatItsApplyKept()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");

        var deleted = await Deleting(kit).RunAsync(Run(kit, Delete()), Token);
        var agents = Substitute.For<IAgentService>();
        var again = await new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree)
            .RunAsync(Run(kit, Delete(), attempt: 2), Token);

        Assert.True(deleted.Passed, deleted.Error);
        Assert.True(again.Passed, again.Error);
        Assert.Equal(deleted.Output!.ToJsonString(), again.Output!.ToJsonString());
        Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds);
        Assert.Empty(agents.ReceivedCalls());

        // With no apply kept - its record never written - it is done all the same, saying nothing of what it folded.
        File.Delete(Path.Combine(kit.Layout.InstanceDirectory("delete", Agent), OrchestratorLayout.StepFoldFileName));
        var bare = await Deleting(kit).RunAsync(Run(kit, Delete(), attempt: 3), Token);

        Assert.True(bare.Passed, bare.Error);
        Assert.Null(bare.Output);
    }

    /// <summary>
    /// A deletion that deleted its agent takes away the copy its red tests were run again in, as its worktree went - the
    /// directory and git's record of it - and so does one run again once its agent was deleted; one that did not delete it
    /// keeps the copy, for the agent lives.
    /// </summary>
    [Fact]
    public async Task ADeletion_TakesAwayTheCopyItsAgentsRedTestsRanAgainIn()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        var commit = (await kit.Harness.GitClient.ResolveCommitAsync(worktree, "HEAD", Token))!;
        var nothing = new ItemOwnChanges("item", [], [], [], [], []);
        var view = await kit.Harness.RerunTree.ViewAsync(kit.Layout, kit.Main, worktree, Agent, commit, nothing, AnchorIdRules.From(new AnchorSettings()), Token);

        Assert.Equal(kit.Layout.RerunCopy(Agent), view.Copy);
        Assert.True(Directory.Exists(view.Copy));

        // An apply that answered its agent is not deleted yet keeps the copy: its dry run sound, its apply incomplete.
        var sound = Answer(HarnessExit.Success, "would delete", RequestStanding.Sound, [], []);
        var notYet = Answer(HarnessExit.Incomplete, "not deleted yet", RequestStanding.Sound, [], []);
        var agents = Substitute.For<IAgentService>();
        agents.DeleteAsync(Arg.Any<DeleteAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<DeleteAgentRequest>().Apply ? notYet : sound));
        var incomplete = await new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree)
            .RunAsync(Run(kit, Delete() with { DiscardUncommitted = true }), Token);

        Assert.False(incomplete.Passed);
        _ = await agents.Received(1).DeleteAsync(Arg.Is<DeleteAgentRequest>(request => request.Apply), Arg.Any<CancellationToken>());
        Assert.True(Directory.Exists(view.Copy));

        // A step of its own, so nothing of the one above is read as its record.
        var deleted = await Deleting(kit).RunAsync(Run(kit, Delete() with { Name = "delete-again" }), Token);

        Assert.True(deleted.Passed, deleted.Error);
        Assert.False(Directory.Exists(view.Copy));
        Assert.Null(await kit.Harness.WorktreeService.FindCopyAsync(kit.Main, view.Copy, Token));

        // Made again behind a deletion's back, it goes with the attempt that finds its agent deleted.
        await kit.Harness.RerunTree.ViewAsync(kit.Layout, kit.Main, kit.Main, Agent, (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!, nothing, AnchorIdRules.From(new AnchorSettings()), Token);
        var again = await Deleting(kit).RunAsync(Run(kit, Delete(), attempt: 2), Token);

        Assert.True(again.Passed, again.Error);
        Assert.False(Directory.Exists(view.Copy));
    }

    /// <summary>
    /// A deletion that deleted its agent waits for the main tree's lock to take away the copy its red tests were run again
    /// in, and that wait ends with the step's stop: stopped while a side-task holds the lock, the step ends stopped and the
    /// copy is left, nothing taken away, for the run's deletion. Red where the taking away is given no stop: it is then seen
    /// to wait, the lock is let go, and the copy is taken away.
    /// </summary>
    [Fact]
    public async Task ADeletionsTakingAwayOfTheCopy_WaitingForTheTreesLock_EndsWithTheStepsStop()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        var commit = (await kit.Harness.GitClient.ResolveCommitAsync(worktree, "HEAD", Token))!;
        var view = await kit.Harness.RerunTree.ViewAsync(kit.Layout, kit.Main, worktree, Agent, commit, new ItemOwnChanges("item", [], [], [], [], []), AnchorIdRules.From(new AnchorSettings()), Token);
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        MachineWideHold? sideTask = null;
        var sound = Answer(HarnessExit.Success, "would delete", RequestStanding.Sound, [], []);
        var gone = Answer(HarnessExit.Success, "deleted", RequestStanding.Sound, [], []);
        var agents = Substitute.For<IAgentService>();
        agents.DeleteAsync(Arg.Any<DeleteAgentRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (!call.Arg<DeleteAgentRequest>().Apply)
            {
                return Task.FromResult(sound);
            }

            // The apply deleted its agent; then a side-task takes the main tree's lock, and the step is stopped.
            sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
            stop.Cancel();
            return Task.FromResult(gone);
        });
        var runner = new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree);

        // A take whose stop ends its wait never begins to wait; one that does is let go of, so nothing waits for ever.
        var waits = MachineWideHold.WaitBegins(tree);
        var deleting = Task.Run(() => runner.RunAsync(Run(kit, Delete() with { DiscardUncommitted = true }), stop.Token), Token);

        await Task.WhenAny(deleting, waits);
        Assert.NotNull(sideTask);
        sideTask.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deleting);
        Assert.True(Directory.Exists(view.Copy));
    }

    /// <summary>
    /// A fold's within is matched by the case rule it is given, the one paths are compared by where the tree is: a path
    /// written in another case is within it where names ignore case, and outside it where they do not; with no within,
    /// nothing is outside.
    /// </summary>
    [Fact]
    public void AFoldsWithin_MatchesByTheCaseRuleOfTheTree()
    {
        Assert.Empty(FoldWithin.Outside(["Src/A.cs", "src/b.cs"], ["src/**"], NoDirectories, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["Src/A.cs"], FoldWithin.Outside(["Src/A.cs", "src/b.cs"], ["src/**"], NoDirectories, StringComparison.Ordinal));
        Assert.Empty(FoldWithin.Outside(["anything.txt"], null, NoDirectories, StringComparison.Ordinal));
    }

    /// <summary>
    /// A path no pattern reads - a name of white space alone in it - is outside a fold's within, which cannot vouch for it,
    /// and the fold asks of it as of any path outside, saying why; never a failure of the step.
    /// </summary>
    [Fact]
    public void APathNoPatternReads_IsOutsideAFoldsWithin_SayingWhy()
    {
        var outside = FoldWithin.Outside(["src/\u00A0/a.cs", "src/b.cs"], ["src/**"], NoDirectories, StringComparison.Ordinal);

        Assert.Equal(["src/\u00A0/a.cs"], outside);
        Assert.Equal(
            "'src/\u00A0/a.cs' is no path a pattern reads (it holds a name of white space alone), so no entry can take it in",
            FoldWithin.Said(outside, ["src/**"], NoDirectories, StringComparison.Ordinal));
    }

    /// <summary>
    /// A fold's within is read from the main tree's root, as the plan's check read the work item's owned paths that flow
    /// into it: the root's calc.c carries no calc.c beneath another directory, a path the main tree holds as a directory
    /// carries what is in it, and one it does not hold carries itself alone - so a fold carries only what the check found
    /// the item alone to own. Whether a path names a directory is asked of the tree of the commit the run started from.
    /// </summary>
    [Fact]
    public async Task AFoldsWithin_IsReadFromTheMainTreesRoot()
    {
        using var main = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(main.Path, Token);
        main.WriteFile("calc.c", "int calc;\n");
        main.WriteFile("src/click/types.py", "types\n");
        await harness.CommitAllAsync(main.Path, "the tree", Token);
        var directories = await harness.StartTreeAsync(main.Path, Token);

        Assert.Equal(
            ["lib/calc.c", "src/new/a.py"],
            FoldWithin.Outside(["calc.c", "lib/calc.c", "src/click/types.py", "src/click/testing.py", "src/new", "src/new/a.py"], ["calc.c", "src/click", "src/new"], directories, StringComparison.Ordinal));
    }

    /// <summary>
    /// A fold's within read against a start tree that could not be read takes no path for a directory, so a path beneath
    /// an entry that names one is outside it; what the fold's question says of that path says why the tree could not be
    /// read, once, after how to write the entry - and nothing of the tree where the entry's reading at the root alone
    /// left a path out.
    /// </summary>
    [Fact]
    public void AFoldsWithinReadAgainstAnUnreadStartTree_SaysWhyItCouldNotBeRead()
    {
        var unread = TreeDirectories.NoCommit;
        IReadOnlyList<string> within = ["docs/api", "src", "*.md"];

        var outside = FoldWithin.Outside(["docs/api/index.md", "src/a.c", "notes/a.md", "README.md"], within, unread, StringComparison.Ordinal);

        Assert.Equal(["docs/api/index.md", "src/a.c", "notes/a.md"], outside);
        Assert.Equal(
            "'docs/api' names a file: a directory to be made is written 'docs/api/'; '*.md' names the root's own: '**/*.md' names any depth; "
                + "'src' names a file: a directory to be made is written 'src/'; no path is taken for a directory of the run's start tree, which could not be read: the run names no commit it started from",
            FoldWithin.Said(outside, within, unread, StringComparison.Ordinal));
        Assert.Equal(
            "'*.md' names the root's own: '**/*.md' names any depth",
            FoldWithin.Said(["notes/a.md"], within, unread, StringComparison.Ordinal));
    }

    /// <summary>
    /// A fold's within is read against the tree of the commit the run started from, never the main tree as the run's own
    /// folds left it: an entry that named no directory there - a file to be made - names that path alone though another
    /// item's fold, before this one, has since made it a directory in the main tree; so the order folds come in never
    /// widens what a fold carries, and the question it asks says how to write the directory it may have meant.
    /// </summary>
    [Fact]
    public async Task AFoldsWithin_IsReadAgainstTheRunsStartTree_NeverTheMainTreeAnEarlierFoldChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var start = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "docs/api/index.md", "the agent's page\n");

        // Another item's fold, before this one, made docs/api a directory in the main tree.
        OrchestrationKit.Write(kit.Main, "docs/api/other.md", "another item's page\n");

        var place = new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, start, Definition)
        {
            StartTree = await TreeDirectories.AtAsync(kit.Harness.GitClient, kit.Main, start, kit.Harness.Platform.PathComparison, Token),
        };
        var step = Fold() with { Within = new FlowList(["docs/api"], null) };

        var asked = await Runner(kit).RunAsync(Run(kit, step) with { Place = place }, Token);

        // A fold that found nothing outside its within would have applied, holding no dry run.
        Assert.NotNull(asked.DryRun);
        Assert.Equal(["docs/api/index.md"], asked.DryRun.Outside);
        Assert.Equal(
            "'fold': the fold of 'ag' would write 'docs/api/index.md', which is outside the paths its within names; 'docs/api' names a file: a directory to be made is written 'docs/api/'",
            FlowQuestions.FoldProblemOf("fold", asked.DryRun, FlowQuestions.FoldQuestionOf(asked.DryRun)!));
        Assert.False(File.Exists(Path.Combine(kit.Main, "docs", "api", "index.md")));
    }

    /// <summary>
    /// A fold takes the main tree's lock, as every engine write to the main tree does, waiting out a side-task's write or
    /// command that holds it: nothing reaches the tree while the other side's hold stands, and once it lets go the fold
    /// goes on and its step's output says how long it waited and for what, beside what it folded.
    /// </summary>
    [Fact]
    public async Task AFold_WaitsOutASideTasksHoldOfTheMainTree_AndItsOutputSaysWhatItWaitedFor()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var tree = MainTreeWriteLock.NameFor(kit.Main);

        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var telling = DssHarness.Core.Waiting.Waits.TellingTo(wait => told.Enqueue(wait.Line()));
        var folding = Task.Run(() => Runner(kit).RunAsync(Run(kit, Fold()), Token));

        // Let go only once the fold waits for the lock: it waited then, and nothing of it reached the tree meanwhile.
        await waits.WaitAsync(Token);
        Assert.False(folding.IsCompleted, "the fold completed while a side-task held the main tree's lock");
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        // Said as the wait begins, with what holds the tree: a fold held back is never silent.
        Assert.Equal([$"waits for the main tree '{kit.Main}', held by {MainTreeWriteLock.WaitedOutOn}"], told);

        sideTask.Dispose();

        var folded = await folding;

        Assert.True(folded.Passed, folded.Error);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(MainTreeWriteLock.WaitedOutOn, WaitedOf(folded)["for"]!.GetValue<string>());

        // Beside the wait, the fold's own output, as a fold that waited for nothing answers it.
        var output = folded.Output!.AsObject();
        output.Remove(MainTreeWriteLock.WaitedMember);
        Assert.Equal("""{"written":["b.txt"],"deleted":[],"registries":[],"rows":[],"lines":{"added":1,"removed":0}}""", output.ToJsonString());
    }

    /// <summary>
    /// A fold weighs the main tree under the lock it writes it under: a side-task's write made while the fold waited for
    /// the lock is weighed - here a change of the very file the fold would write, which the agent changed too - and never
    /// met part way through the fold's writes, so the fold asks of it rather than stopping with half of itself written, and
    /// the side-task's write stands.
    /// </summary>
    [Fact]
    public async Task AFold_WeighsUnderTheTreesLock_WhatASideTaskWroteWhileItWaited()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var folding = Task.Run(() => Runner(kit).RunAsync(Run(kit, Fold()), Token));

        await waits.WaitAsync(Token);

        // The side-task's write, made under its hold while the fold's apply waits for the lock.
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nthe side-task's edit\n");
        sideTask.Dispose();

        var folded = await folding;

        Assert.False(folded.Passed);
        Assert.Equal("foldConflicts", FlowQuestions.FoldQuestionOf(folded.DryRun!)!.Kind);
        Assert.Equal(["b.txt"], folded.DryRun!.Conflicting);
        Assert.Equal("two\nthe side-task's edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A refresh's apply takes the main tree's lock and weighs the main tree again under it: nothing is handed while a
    /// side-task's hold stands, and what the side-task wrote meanwhile is weighed with the rest and handed - never left out
    /// for having moved after the dry run weighed the tree - its output saying what it waited out.
    /// </summary>
    [Fact]
    public async Task ARefresh_WaitsOutASideTasksHold_AndHandsWhatTheMainTreeHoldsOnceItLetsGo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby hand\n");
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var refreshing = Task.Run(() => Refreshing(kit).RunAsync(Run(kit, Refresh("a.txt", "b.txt")), Token));

        await waits.WaitAsync(Token);
        Assert.False(refreshing.IsCompleted, "the refresh completed while a side-task held the main tree's lock");
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));

        // The side-task's write, made under its hold while the refresh's apply waits for the lock.
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nby the side-task\n");
        sideTask.Dispose();

        var refreshed = await refreshing;

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(("one\nby hand\n", "two\nby the side-task\n"), (OrchestrationKit.Read(worktree, "a.txt"), OrchestrationKit.Read(worktree, "b.txt")));
        Assert.Equal([MainTreeWriteLock.WaitedMember], refreshed.Output!.AsObject().Select(member => member.Key));
        Assert.Equal(MainTreeWriteLock.WaitedOutOn, WaitedOf(refreshed)["for"]!.GetValue<string>());
    }

    /// <summary>
    /// A rebase's apply takes the main tree's lock - what it keeps alive in the main checkout and settles there are the main
    /// tree's git's own: nothing of the move is made while a side-task's hold stands, and once it lets go the base moves,
    /// the step's output saying what it waited out.
    /// </summary>
    [Fact]
    public async Task ARebase_WaitsOutASideTasksHold_AndMovesTheBaseOnceItLetsGo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        var based = kit.Record(Agent).Base;
        OrchestrationKit.Write(kit.Main, "c.txt", "three\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a file the agent's base lacks", Token);
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        var tree = MainTreeWriteLock.NameFor(kit.Main);

        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var rebasing = Task.Run(() => Rebasing(kit).RunAsync(Run(kit, Rebase()), Token));

        await waits.WaitAsync(Token);
        Assert.False(rebasing.IsCompleted, "the rebase completed while a side-task held the main tree's lock");
        Assert.Equal((based, null), (kit.Record(Agent).Base, kit.Record(Agent).Moving));
        Assert.False(File.Exists(Path.Combine(worktree, "c.txt")));

        sideTask.Dispose();

        var rebased = await rebasing;

        Assert.True(rebased.Passed, rebased.Error);
        Assert.Equal(head, kit.Record(Agent).Base);
        Assert.Equal("three\n", OrchestrationKit.Read(worktree, "c.txt"));
        Assert.Equal(MainTreeWriteLock.WaitedOutOn, WaitedOf(rebased)["for"]!.GetValue<string>());
    }

    /// <summary>
    /// A fold family step waiting for the main tree's lock - a fold, a deletion that folds, a refresh, a rebase - is ended
    /// by its own stop, as a run's pause or stop ends it: the wait is let go, nothing of the apply is weighed or written,
    /// and the agent stands as it stood.
    /// </summary>
    [Theory]
    [InlineData("fold")]
    [InlineData("delete-agent")]
    [InlineData("refresh")]
    [InlineData("rebase")]
    public async Task AFoldFamilyStepWaitingForTheTreesLock_IsEndedByItsStop_NothingWritten(string type)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        var based = kit.Record(Agent).Base;
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby hand\n");

        if (type == "rebase")
        {
            OrchestrationKit.Write(kit.Main, "c.txt", "three\n");
            await kit.Harness.CommitAllAsync(kit.Main, "a file the agent's base lacks", Token);
        }

        var (runner, step) = type switch
        {
            "fold" => ((IFlowStepTypeRunner)Runner(kit), Fold()),
            "delete-agent" => (Deleting(kit), Delete()),
            "refresh" => (Refreshing(kit), Refresh("a.txt")),
            _ => (Rebasing(kit), Rebase()),
        };
        var tree = MainTreeWriteLock.NameFor(kit.Main);

        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var running = Task.Run(() => runner.RunAsync(Run(kit, step), stop.Token));

        await waits.WaitAsync(Token);
        await stop.CancelAsync();

        // Bounded, so a wait the stop does not end fails here rather than holding the suite.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TestBound.Hang, Token));

        Assert.Equal(("one\nby hand\n", "two\n"), (OrchestrationKit.Read(kit.Main, "a.txt"), OrchestrationKit.Read(kit.Main, "b.txt")));
        Assert.Equal(("one\n", "two\nagent edit\n"), (OrchestrationKit.Read(worktree, "a.txt"), OrchestrationKit.Read(worktree, "b.txt")));
        Assert.Equal((AgentStates.Live, based, null), (kit.Record(Agent).State, kit.Record(Agent).Base, kit.Record(Agent).Moving));
        Assert.False(File.Exists(Path.Combine(worktree, "c.txt")));
    }

    /// <summary>
    /// A fold, and a deletion that folds, stopped while it waits for the main tree's lock - a side-task's command holding
    /// it, rewriting the very path the fold plans to write - wrote nothing: its ledger entry is settled stopped with each
    /// path as it found it, the side-task's bytes never read as the fold's, and the commit after it owes nothing, so it
    /// commits nothing.
    /// </summary>
    [Theory]
    [InlineData("fold")]
    [InlineData("delete-agent")]
    public async Task AFoldStoppedWhileASideTaskWritesWhatItPlans_RecordsNothingChanged_AndItsCommitTakesNothing(string type)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var (runner, step) = type == "fold" ? ((IFlowStepTypeRunner)Runner(kit), Fold()) : (Deleting(kit), Delete());
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);

        using (var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task"))
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

            Assert.NotNull(sideTask);

            var waits = MachineWideHold.WaitBegins(tree);
            var running = Task.Run(() => runner.RunAsync(Run(kit, step), stop.Token));

            await waits.WaitAsync(Token);

            // The side-task's command rewrites what the fold plans to write, and the run is paused while it does.
            OrchestrationKit.Write(kit.Main, "b.txt", "two\nformatted\n");
            await stop.CancelAsync();

            // Bounded, so a wait the stop does not end fails here rather than holding the suite.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TestBound.Hang, Token));
        }

        var entry = Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds);
        var path = Assert.Single(entry.Paths);

        Assert.Equal((DssHarness.Core.FileSystem.FileContentHash.Of("two\n"u8), DssHarness.Core.FileSystem.FileContentHash.Of("two\n"u8), (bool?)false), (path.Before, path.Left, path.Changed));
        Assert.Equal(("stopped", "b.txt"), (entry.State, path.Path));

        var committed = await Committing(kit).RunAsync(Run(kit, Commit(), worksIn: null, read: Names("folds", step.Name)), Token);

        Assert.True(committed.Passed, committed.Error);
        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":[]}""", committed.Output!.ToJsonString());
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token));
        Assert.Equal("two\nformatted\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A side-task's write that waited on a fold's hold of the main tree - of a fold, and of a deletion that folds, which
    /// lets the tree go before its transcripts, evidence and worktree's removal - lands the moment the fold lets it go,
    /// before the step settles its ledger entry: the entry holds what the fold left, as the fold read it under its hold,
    /// never the side-task's bytes, and the commit after it finds the path changed since, stops for a person and commits
    /// nothing under the fold's message.
    /// </summary>
    [Theory]
    [InlineData("fold")]
    [InlineData("delete-agent")]
    public async Task ASideTasksWriteOnceAFoldLetsTheTreeGo_IsNeverRecordedAsTheFolds_AndItsCommitStopsForAPerson(string type)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var sideTask = new SideTaskWrite(kit.Main, "b.txt", "two\na side-task's edit\n");
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, new SideTaskFirst(kit.Harness.FileSystem, Path.Combine(kit.Main, "b.txt"), "two\nagent edit\n", sideTask), TimeProvider.System);
        var (runner, step) = type == "fold"
            ? ((IFlowStepTypeRunner)new FoldStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, ledger, kit.Harness.GraphSyncs, kit.Harness.ItemChanges), Fold())
            : (new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, ledger, kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree), Delete());
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);

        var ended = await runner.RunAsync(Run(kit, step), Token);

        // Made where the step's ledger never read the path again, once the step is done: after the fold let the tree go
        // either way.
        sideTask.Write();

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("two\na side-task's edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        var path = Assert.Single(Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds).Paths);

        Assert.Equal((DssHarness.Core.FileSystem.FileContentHash.Of("two\nagent edit\n"u8), (bool?)true), (path.Left, path.Changed));

        var committed = await Committing(kit).RunAsync(Run(kit, Commit(), worksIn: null, read: Names("folds", step.Name)), Token);

        Assert.Equal(
            (HarnessExit.Refused, $"'b.txt' (folded by '{step.Name}') has changed since; commit or restore it, then resume. Nothing was staged."),
            (committed.Exit, committed.Error));
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token));
        Assert.Empty(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);
    }

    /// <summary>
    /// A fold - and a deletion that folds - whose step crashed once the fold let the main tree go, its verb having recorded
    /// what it left under its hold and nothing recorded after, is settled by the step's next attempt by that record: a
    /// side-task's write let in the moment the fold let go, made before the next attempt, is never taken for the fold's,
    /// nor read from the tree, and the commit after it finds the path changed since and stops for a person.
    /// </summary>
    [Theory]
    [InlineData("fold")]
    [InlineData("delete-agent")]
    public async Task AFoldWhoseStepCrashedOnceItLetTheTreeGo_IsSettledByWhatItRecorded_NeverByASideTasksWrite(string type)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var ledger = Ledger(kit);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] };
        var (runner, step) = type == "fold" ? ((IFlowStepTypeRunner)Runner(kit), Fold()) : (Deleting(kit), Delete());
        var id = await ledger.IntendAsync(kit.Layout, kit.Main, step.Name, 1, type, Agent, planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var intent = new FoldIntent(ledger, kit.Layout, id);
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);

        // The apply the crashed attempt called, as it called it - what it left recorded under its hold - and nothing
        // recorded after: the step's process ended there.
        var applied = type == "fold"
            ? await kit.Harness.AgentService.FoldAsync(new FoldAgentRequest(kit.Main, OrchestrationKit.Orchestrator, Agent, new FoldAllowances(), Apply: true) { Expected = planned, Intent = intent }, Token)
            : await kit.Harness.AgentService.DeleteAsync(new DeleteAgentRequest(kit.Main, OrchestrationKit.Orchestrator, Agent, new FoldAllowances(), Apply: true, DiscardUncommitted: false) { Expected = planned, Intent = intent }, Token);

        Assert.True(applied.Outcome.Succeeded, applied.Outcome.Message);
        Assert.Equal(FlowFoldEntry.Written, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(id)!.State);

        // A side-task's write that waited on the fold's hold, in before the step's next attempt.
        new SideTaskWrite(kit.Main, "b.txt", "two\na side-task's edit\n").Write();

        var next = await runner.RunAsync(Run(kit, step, attempt: 2), Token);
        var entry = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(id)!;

        Assert.True(next.Passed, next.Error);
        Assert.Equal(
            (FlowFoldEntry.Interrupted, DssHarness.Core.FileSystem.FileContentHash.Of("two\nagent edit\n"u8), (bool?)true, (bool?)null),
            (entry.State, entry.Paths[0].Left, entry.Paths[0].Changed, entry.ReadFromTree));

        var committed = await Committing(kit).RunAsync(Run(kit, Commit(), worksIn: null, read: Names("folds", step.Name)), Token);

        Assert.Equal(
            (HarnessExit.Refused, $"'b.txt' (folded by '{step.Name}') has changed since; commit or restore it, then resume. Nothing was staged."),
            (committed.Exit, committed.Error));
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token));
    }

    /// <summary>
    /// A deletion whose removal throws once its fold let the main tree go - a side-task's write that waited on the fold's
    /// hold in by then - keeps what its fold recorded it left under that hold: the step settles the fold by it as the
    /// throw goes on, never reading the side-task's bytes from the tree, and the commit after it stops for a person.
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseRemovalThrowsOnceItLetTheTreeGo_KeepsWhatItsFoldRecorded_NeverASideTasksWrite()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var sideTask = new SideTaskWrite(kit.Main, "b.txt", "two\na side-task's edit\n");
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["update-ref", "-d", ..])
                {
                    // The removal forgets the commit the worktree stood on, long after the deletion let the tree go: the
                    // side-task's write that waited on it is in.
                    sideTask.Write();
                    throw new InvalidOperationException("the removal could not be asked of git");
                }
            },
        };
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git);
        var runner = new DeleteAgentStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, agents, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree);
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Run(kit, Delete()), Token));
        var entry = Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Folds);

        Assert.Equal("the removal could not be asked of git", thrown.Message);
        Assert.Equal("two\na side-task's edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(
            (FlowFoldEntry.Interrupted, DssHarness.Core.FileSystem.FileContentHash.Of("two\nagent edit\n"u8), (bool?)true, (bool?)null),
            (entry.State, entry.Paths[0].Left, entry.Paths[0].Changed, entry.ReadFromTree));

        var committed = await Committing(kit).RunAsync(Run(kit, Commit(), worksIn: null, read: Names("folds", "delete")), Token);

        Assert.Equal(
            (HarnessExit.Refused, "'b.txt' (folded by 'delete') has changed since; commit or restore it, then resume. Nothing was staged."),
            (committed.Exit, committed.Error));
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token));
    }

    /// <summary>
    /// The step that deletes an agent keeps what the builds in its tree came to, those of the copies its legs worked in among them, as
    /// each build recorded it - so the end of the run says what its slices freed, and no file was counted for it.
    /// </summary>
    [Fact]
    public async Task ADeletedAgent_LeavesWhatItsBuildsCameTo_ForTheRunsEndToSay()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync(Agent);

        foreach (var (place, bytes) in new[] { ("build/x86_64-gcc-debug", 4000L), (".legs/0a1b2c3/build/x86_64-gcc-debug", 500L) })
        {
            var build = Path.Combine(worktree, place.Replace('/', Path.DirectorySeparatorChar));

            Directory.CreateDirectory(build);
            await File.WriteAllTextAsync(
                Path.Combine(build, DssHarness.Core.Build.BuildRecord.FileName),
                (DssHarness.Core.Build.BuildRecord.Parse("clean\nx86_64-gcc-debug\n") with { Bytes = bytes }).Write(),
                Token);
        }

        var runner = new DeleteAgentStepRunner(
            kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree, kit.Harness.FileSystem);

        var ended = await runner.RunAsync(Run(kit, Delete() with { DiscardUncommitted = true }), Token);

        Assert.True(ended.Exit is HarnessExit.Success, ended.Error);
        Assert.False(Directory.Exists(worktree));
        Assert.Equal(new DssHarness.Core.Space.AgentsFreed(1, 4500), DssHarness.Core.Space.AgentsFreed.Of(kit.Harness.FileSystem, kit.Layout));
    }

    /// <summary>The <c>waited</c> member of a step's output: what it waited out for the main tree's lock, and how long.</summary>
    private static JsonObject WaitedOf(FlowStepResult ended) => ended.Output![MainTreeWriteLock.WaitedMember]!.AsObject();

    private static WorkflowStep Refresh(params string[] paths) => new() { Name = "refresh", Type = "refresh", Of = "made", Paths = new FlowList([.. paths], null) };

    private static WorkflowStep Rebase() => new() { Name = "rebase", Type = "rebase", Of = "made" };

    private static RebaseStepRunner Rebasing(OrchestrationKit kit)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, kit.Harness.GraphSyncs, kit.Harness.ItemChanges);

    private static WorkflowStep Fold() => new() { Name = "fold", Type = "fold", Of = "made" };

    private static WorkflowStep Delete() => new() { Name = "delete", Type = "delete-agent", Of = "made" };

    private static FoldLedger Ledger(OrchestrationKit kit) => new(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);

    private static WorkflowStep Commit() => new() { Name = "commit", Type = "commit", Message = "checkpoint" };

    /// <summary>The commit step over the run's ledger of its folds, under no isolation.</summary>
    private static CommitStepRunner Committing(OrchestrationKit kit)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            Ledger(kit),
            kit.Harness.GitClient,
            kit.Harness.GitPublisher,
            kit.Harness.FileSystem,
            new TestIsolation(),
            new DssHarness.Core.Git.SshHostNames(kit.Harness.ProcessRunner, kit.Harness.Platform));

    private static FoldStepRunner Runner(OrchestrationKit kit)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges);

    private static DeleteAgentStepRunner Deleting(OrchestrationKit kit)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, Ledger(kit), kit.Harness.GraphSyncs, kit.Harness.ItemChanges, kit.Harness.RerunTree);

    private static RefreshStepRunner Refreshing(OrchestrationKit kit)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.AgentService, kit.Harness.GraphSyncs, kit.Harness.ItemChanges);

    /// <summary>One run of <paramref name="step"/> on <paramref name="kit"/>'s orchestrator, working in <paramref name="worksIn"/> - or on <paramref name="target"/>.</summary>
    private static FlowStepRun Run(
        OrchestrationKit kit,
        WorkflowStep step,
        IReadOnlyList<FlowAnswerGiven>? answers = null,
        int attempt = 1,
        string? worksIn = Agent,
        string? target = null,
        IReadOnlyDictionary<string, FlowValue>? read = null)
        => new(
            step,
            step.Name,
            attempt,
            FlowValue.Missing,
            null,
            null,
            answers ?? [],
            new NoEvents(),
            Place: new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Definition),
            Read: read ?? new Dictionary<string, FlowValue>(),
            WorksIn: worksIn,
            Target: target)
        {
            Held = SpeltRun.HeldOf(new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Definition)),
        };

    /// <summary>What the engine read where the step started: the names <paramref name="names"/> under <paramref name="key"/>.</summary>
    private static Dictionary<string, FlowValue> Names(string key, params string[] names)
        => new() { [key] = FlowValue.Of(new JsonArray([.. names.Select(name => (JsonNode?)name)])) };

    /// <summary>An answer of a verb, its facts carried.</summary>
    private static UseCaseResult<AgentVerbFacts> Answer(
        int code,
        string summary,
        RequestStanding? standing,
        ConsentKind[] needs,
        RefusalKind[] refusals,
        OutcomeCause cause = OutcomeCause.None,
        AgentPlanned? planned = null)
    {
        var outcome = CommandOutcome.Failed(code, summary);

        return UseCaseResult<AgentVerbFacts>.From(outcome with
        {
            Cause = cause,
            Facts = new AgentVerbFacts(code, summary, false, standing, null, [], needs, refusals, Planned: planned ?? new AgentPlanned([], [], [], [], null)),
        });
    }

    /// <summary>
    /// An agent service whose fold answers <paramref name="dry"/> to every dry run and each of <paramref name="applies"/> in
    /// turn to an apply, the last again once they run out - an apply that goes through recording its write through the
    /// run's ledger under the main tree's lock, as the verb does, having written nothing.
    /// </summary>
    private static IAgentService Scripted(UseCaseResult<AgentVerbFacts> dry, params UseCaseResult<AgentVerbFacts>[] applies)
        => Moving([dry], applies);

    /// <summary>
    /// An agent service whose fold answers each of <paramref name="dries"/> in turn to a dry run, and each of
    /// <paramref name="applies"/> in turn to an apply, the last of each again once they run out - an apply that goes
    /// through recording its write through the run's ledger under the main tree's lock, as the verb does, having written
    /// nothing.
    /// </summary>
    private static IAgentService Moving(UseCaseResult<AgentVerbFacts>[] dries, params UseCaseResult<AgentVerbFacts>[] applies)
    {
        var agents = Substitute.For<IAgentService>();
        var at = 0;
        var dryAt = 0;

        agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var request = call.Arg<FoldAgentRequest>();

                if (!request.Apply)
                {
                    return dries[Math.Min(dryAt++, dries.Length - 1)];
                }

                var answer = applies[Math.Min(at++, applies.Length - 1)];

                if (request.Intent is { } intent && answer.Outcome.ExitCode == HarnessExit.Success)
                {
                    await OrchestrationKit.WrittenAsync(intent.Ledger, intent.Layout, request.StartDirectory, intent.Id);
                }

                return answer;
            });

        return agents;
    }

    private static List<string> Texts(JsonNode? array) => [.. array!.AsArray().Select(item => item!.GetValue<string>())];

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

    /// <summary>
    /// A side-task's write of one path of the main tree, made once, under the tree's lock as every side-task's write is:
    /// what a test lets in the moment a fold has let the tree go.
    /// </summary>
    private sealed class SideTaskWrite(string main, string path, string text)
    {
        private int _written;

        /// <summary>Makes the write, waiting for the tree's lock.</summary>
        public void Write()
        {
            if (Interlocked.Exchange(ref _written, 1) != 0)
            {
                return;
            }

            using var hold = MainTreeWriteLock.HoldAsync(main, TestContext.Current.CancellationToken).GetAwaiter().GetResult()
                ?? throw new OperationCanceledException("the test was stopped while its side-task waited for the main tree");

            OrchestrationKit.Write(main, path, text);
        }

        /// <summary>Makes the write where nobody holds the tree's lock - a fold holding it lets it in only once it lets go.</summary>
        public void WriteIfLetIn()
        {
            if (Volatile.Read(ref _written) != 0)
            {
                return;
            }

            using var hold = MachineWideMutex.TryHold(MainTreeWriteLock.NameFor(main), "a test as a side-task");

            if (hold is not null && Interlocked.Exchange(ref _written, 1) == 0)
            {
                OrchestrationKit.Write(main, path, text);
            }
        }
    }

    /// <summary>
    /// The real file system, except that looking at <paramref name="path"/> once it holds <paramref name="folded"/> - what
    /// the fold wrote there - first lets <paramref name="sideTask"/>'s write in where the fold has let the tree go, as a
    /// side-task's write that waited on the fold's hold is let in the moment it does: whatever reads the path after the
    /// fold let go reads the side-task's.
    /// </summary>
    private sealed class SideTaskFirst(DssHarness.Core.FileSystem.IFileSystem inner, string path, string folded, SideTaskWrite sideTask) : PassThroughFileSystem(inner)
    {
        public override DssHarness.Core.FileSystem.PathKind KindOf(string asked)
        {
            if (string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) && File.Exists(path) && File.ReadAllText(path) == folded)
            {
                sideTask.WriteIfLetIn();
            }

            return base.KindOf(asked);
        }
    }

    /// <summary>The real file system, except that one file cannot be read while <see cref="Unreadable"/> says so, as while another program holds it.</summary>
    private sealed class UnreadableWhenAsked(DssHarness.Core.FileSystem.IFileSystem inner, string held) : OpeningFileSystem(inner)
    {
        public const string Message = "the file is held by another program";

        public bool Unreadable { get; set; }

        protected override void Opening(string path)
        {
            if (Unreadable && string.Equals(Path.GetFullPath(path), Path.GetFullPath(held), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(Message);
            }
        }
    }
}
