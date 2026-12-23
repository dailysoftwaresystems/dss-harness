using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// A checkout's own codebase graph, with no run: kept in its harness state, out of git, started from the newest graph of the
/// repository and synced before each answer, by <c>query-codebase-graph</c> without a run (its server's rows are
/// <see cref="CodebaseGraphServerTests"/>).
/// </summary>
public sealed class CheckoutGraphTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// With no run the verb answers from the checkout's own graph, made at the first ask and synced before each: a file
    /// written since is found with no commit. Its document names no run and the directory the graph is kept in, told in a line
    /// of its own before anything is read; and nothing of the graph shows in git, though the checkout's .gitignore has no rule
    /// for it. Red where the graph is answered as it stood, or its directory does not ignore itself.
    /// </summary>
    [Fact]
    public async Task WithNoRun_TheVerbAnswersTheCheckoutsOwnGraph_AsItsFilesStand()
    {
        using var tree = await CheckoutAsync();
        var directory = Path.Combine(tree.Tree, ".harness-config", "graph");
        var told = tree.Harness.StandardOutput.ToString()!.Length;

        var first = await FindAsync(tree, "Alpha", json: true);
        var document = JsonNode.Parse(Assert.Single(first.Data))!.AsObject();

        Assert.Equal((HarnessExit.Success, "graph find of the checkout (base)"), (first.ExitCode, first.Message));
        Assert.Null(document["run"]);
        Assert.Equal(("base", "find", directory), (document["view"]!.GetValue<string>(), document["op"]!.GetValue<string>(), document["graphDirectory"]!.GetValue<string>()));
        Assert.Contains("src/alpha.toy", document["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal($"query-codebase-graph: graph: {directory}", tree.Harness.StandardOutput.ToString()![told..].Trim());

        tree.Write("src/beta.toy", "class Beta\n");
        var second = await FindAsync(tree, "Beta", json: false);

        Assert.Contains("src/beta.toy", Assert.Single(second.Data), StringComparison.Ordinal);
        Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(Path.Combine(directory, ".gitignore")));
        Assert.DoesNotContain(HarnessLayout.CodebaseGraphDirectoryRelative, File.ReadAllText(Path.Combine(tree.Tree, ".gitignore")), StringComparison.Ordinal);
        Assert.Equal("?? src/beta.toy", (await tree.RunGitAsync("status", "--porcelain", "--untracked-files=all")).Trim());
    }

    /// <summary>
    /// The checkout's first graph starts from the newest graph of the repository, a run's, no file it holds read again; and a
    /// run's first graph starts from the checkout's where that is the newest.
    /// </summary>
    [Fact]
    public async Task TheFirstGraph_StartsFromTheRepositorysNewest_AndSeedsARunsInTurn()
    {
        using var tree = await CheckoutAsync();
        await tree.ForRun("one").SyncAsync();
        tree.Clock.Advance(TimeSpan.FromMinutes(1));

        await FindAsync(tree, "Alpha", json: false);
        var line = Assert.Single(tree.Store.ReadGraphSyncs(CheckoutGraph.LayoutOf(tree.Tree)));
        tree.Clock.Advance(TimeSpan.FromMinutes(1));
        var next = await tree.ForRun("two").SyncAsync();

        Assert.Equal(("one", 0), (line.SeededFrom, line.Extracted));
        Assert.Equal((CheckoutGraph.Name, 0), (next.SeededFrom, next.Extracted));
    }

    /// <summary>
    /// A linked worktree's graph is its own: kept in the worktree, of the worktree's files, started from the main checkout's -
    /// whose graph stands as it was.
    /// </summary>
    [Fact]
    public async Task ALinkedWorktree_KeepsAGraphOfItsOwn()
    {
        using var tree = await CheckoutAsync();
        await FindAsync(tree, "Alpha", json: false);
        var main = tree.Store.ReadGraphManifest(CheckoutGraph.LayoutOf(tree.Tree))!;
        tree.Clock.Advance(TimeSpan.FromMinutes(1));
        var worktree = await tree.WorktreeAsync("ann");
        CodebaseGraphTree.WriteIn(worktree, "src/gamma.toy", "class Gamma\n");

        var found = await Service(tree, tree.Service).QueryAsync(worktree, new CodebaseGraphQuery(null, null) { Find = "Gamma" }, json: false, Token);
        var own = CheckoutGraph.LayoutOf(worktree);

        Assert.Contains("src/gamma.toy", Assert.Single(found.Data), StringComparison.Ordinal);
        Assert.Equal(CheckoutGraph.Name, Assert.Single(tree.Store.ReadGraphSyncs(own)).SeededFrom);
        Assert.Equal(main.Digest, tree.Store.ReadGraphManifest(CheckoutGraph.LayoutOf(tree.Tree))!.Digest);
    }

    /// <summary>
    /// Two askers at once, two processes as far as the graph can tell, are both answered, and the graph they leave reads: what
    /// one wrote is followed by the other, and nothing either reads is taken out.
    /// </summary>
    [Fact]
    public async Task TwoAskersAtOnce_AreBothAnswered()
    {
        using var tree = await CheckoutAsync();
        var one = Service(tree, tree.Service);
        var two = Service(tree, tree.Restarted().Service);
        tree.Write("src/beta.toy", "class Beta\n");

        var answers = await Task.WhenAll(
            Task.Run(() => one.QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Find = "Beta" }, json: false, Token), Token),
            Task.Run(() => two.QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Find = "Beta" }, json: false, Token), Token));
        var after = await Service(tree, tree.Restarted().Service).QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Find = "Beta" }, json: false, Token);

        Assert.Contains("src/beta.toy", Assert.Single(after.Data), StringComparison.Ordinal);
        Assert.All(answers, answer => Assert.Equal((HarnessExit.Success, Assert.Single(after.Data)), (answer.ExitCode, Assert.Single(answer.Data))));
    }

    /// <summary>
    /// The view is loaded once and read again only where a sync moved it, as a server's calls need it: two asks of an unchanged
    /// checkout answer from the very same view, and one after a file changed from another. Red where each ask loads it, or where
    /// none does after a change.
    /// </summary>
    [Fact]
    public async Task TheView_IsReadAgainOnlyWhereASyncMovedIt()
    {
        using var tree = await CheckoutAsync();
        using var checkout = new CheckoutGraph(tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.Platform, await tree.Harness.ContextLoader.LoadAsync(tree.Tree, Token), "an ask");

        var first = (await checkout.SyncedAsync(Token)).Queries;
        checkout.LetGo();
        var unchanged = (await checkout.SyncedAsync(Token)).Queries;
        checkout.LetGo();
        tree.Write("src/beta.toy", "class Beta\n");
        var changed = (await checkout.SyncedAsync(Token)).Queries;

        Assert.Same(first, unchanged);
        Assert.NotSame(first, changed);
        Assert.IsType<GraphResolve.Found>(changed.Resolve("Beta"));
        Assert.All(tree.Store.ReadGraphSyncs(CheckoutGraph.LayoutOf(tree.Tree)), sync => Assert.Equal("'an ask'", sync.Why));
    }

    /// <summary>
    /// The graph's sync log is one line however many asks are made: an ask that finds nothing changed writes nothing of it, and
    /// one after a change writes its line in place of the last. Red where each ask, or each change, adds a line.
    /// </summary>
    [Fact]
    public async Task TheSyncLog_IsOneLine_HoweverManyAsks()
    {
        using var tree = await CheckoutAsync();
        await FindAsync(tree, "Alpha", json: false);
        var log = CheckoutGraph.LayoutOf(tree.Tree).GraphSyncFile;
        var first = File.ReadAllBytes(log);

        for (var ask = 0; ask < 5; ask++)
        {
            tree.Clock.Advance(TimeSpan.FromMinutes(1));
            await FindAsync(tree, "Alpha", json: false);
        }

        Assert.Equal(first, File.ReadAllBytes(log));

        for (var change = 0; change < 5; change++)
        {
            tree.Write("src/alpha.toy", $"class Alpha{change}\n");
            tree.Clock.Advance(TimeSpan.FromMinutes(1));
            await FindAsync(tree, $"Alpha{change}", json: false);
            Assert.Equal(1, Assert.Single(tree.Store.ReadGraphSyncs(CheckoutGraph.LayoutOf(tree.Tree))).Extracted);
        }
    }

    /// <summary>
    /// The first ask leaves the graph's lookups on the disk, and an ask of a process that holds nothing answers an unchanged checkout
    /// from them: it reads no file, and links nothing, for a link writes files of its own. Red where each process links the tree.
    /// </summary>
    [Fact]
    public async Task AnUnchangedAsk_IsAnsweredFromTheLookups_AndLinksNothing()
    {
        using var tree = await CheckoutAsync();
        var first = Assert.Single((await FindAsync(tree, "Alpha", json: false)).Data);
        var (lookups, reads) = (LookupsOf(tree), tree.Toy.Reads);

        Assert.Equal(2, lookups.Length);
        Assert.Equal(first, Assert.Single((await FindAsync(tree.Restarted(), "Alpha", json: false)).Data));
        Assert.Equal(lookups, LookupsOf(tree));
        Assert.Equal(reads, tree.Toy.Reads);
    }

    /// <summary>
    /// Lookups cut short, of another graph's digest, or with a block that is not whole are never answered from: the ask is
    /// answered as before from the tree linked again, and the ones written then hold what the first did. Red where
    /// half a file answers, or is left there.
    /// </summary>
    [Theory]
    [InlineData("cut")]
    [InlineData("another")]
    [InlineData("block")]
    public async Task LookupsThatAreNotWhole_AreMadeAgain_NeverAnsweredFrom(string how)
    {
        using var tree = await CheckoutAsync();
        var run = CheckoutGraph.LayoutOf(tree.Tree);
        var first = Assert.Single((await FindAsync(tree, "Alpha", json: false)).Data);
        var file = Assert.Single(LookupsOf(tree), name => name.EndsWith(".bin", StringComparison.Ordinal));
        var whole = File.ReadAllBytes(file);
        byte[] broken = how switch
        {
            "cut" => whole[..(whole.Length / 2)],
            "block" => [.. whole[..(whole.Length / 2)].Select(one => (byte)(one ^ 0xFF)), .. whole[(whole.Length / 2)..]],
            _ => await AnotherAsync(),
        };
        File.WriteAllBytes(file, broken);

        var again = Assert.Single((await FindAsync(tree.Restarted(), "Alpha", json: false)).Data);
        _ = await FindAsync(tree.Restarted(), "Alpha", json: false);

        Assert.Equal(first, again);
        Assert.False(File.Exists(file));
        Assert.Equal(whole, File.ReadAllBytes(Assert.Single(LookupsOf(tree), name => name.EndsWith(".bin", StringComparison.Ordinal))));

        async Task<byte[]> AnotherAsync()
        {
            using var other = await CheckoutAsync();
            other.Write("src/beta.toy", "class Beta\n");
            await FindAsync(other, "Beta", json: false);

            return File.ReadAllBytes(Assert.Single(LookupsOf(other), name => name.EndsWith(".bin", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// The lookups of the graph as it stood before a change go once the ask after it has written its own: the files there are the ones the
    /// record of the graph as it stands names, and it, however many changes are asked after - by one process, which writes what each
    /// changed over the ones before, or by another, which writes them whole.
    /// </summary>
    [Fact]
    public async Task TheLookupsOfAnEarlierGraph_AreRemoved()
    {
        using var tree = await CheckoutAsync();
        var run = CheckoutGraph.LayoutOf(tree.Tree);
        var over = 0;

        for (var change = 0; change < 8; change++)
        {
            tree.Write($"src/more{change}.toy", $"class More{change}\n");
            tree.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Contains($"src/more{change}.toy", Assert.Single((await FindAsync(change == 5 ? tree.Restarted() : tree, $"More{change}", json: false)).Data), StringComparison.Ordinal);

            var record = run.GraphLookupsFile(tree.Store.ReadGraphManifest(run)!.Digest);
            var files = JsonNode.Parse(File.ReadAllText(record))!["files"]!.AsArray().Select(file => Path.Combine(run.GraphLookupsDirectory, file!["name"]!.GetValue<string>())).ToList();
            Assert.Equal(files.Append(record).Order(StringComparer.Ordinal), LookupsOf(tree));
            over += files.Count > 1 ? 1 : 0;
        }

        Assert.InRange(over, 1, 8);
    }

    private static string[] LookupsOf(CodebaseGraphTree tree) => [.. Directory.GetFiles(CheckoutGraph.LayoutOf(tree.Tree).GraphLookupsDirectory).Order(StringComparer.Ordinal)];

    /// <summary>What another command asks the graph service by is this graph of this tree, its directory out of git before anything is synced.</summary>
    [Fact]
    public async Task WhatASyncIsAskedBy_IsTheCheckoutsOwnGraph_ItsDirectoryIgnored()
    {
        using var tree = await CheckoutAsync();
        var worktree = await tree.WorktreeAsync("ann");
        using var checkout = new CheckoutGraph(tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.Platform, await tree.Harness.ContextLoader.LoadAsync(worktree, Token), "an ask");

        var asked = checkout.Asked();

        Assert.Equal((worktree, checkout.Directory, "'an ask'"), (asked.Tree, asked.Run.GraphDirectory, asked.Why));
        Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(Path.Combine(checkout.Directory, ".gitignore")));
    }

    /// <summary>
    /// <c>--path</c> goes to the tool with whichever operation was asked: it narrows a find to the file it names, and is refused
    /// in the tool's own words by an operation that reads none.
    /// </summary>
    [Fact]
    public async Task APath_NarrowsAnOperationThatReadsOne()
    {
        using var tree = await CheckoutAsync();
        tree.Write("src/twin.toy", "class Alpha\n");
        var service = Service(tree, tree.Service);

        var narrowed = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Find = "Alpha", Path = "src/twin.toy" }, json: false, Token);
        var refused = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Around = "Alpha", Path = "src/twin.toy" }, json: false, Token);

        Assert.Contains("src/twin.toy", Assert.Single(narrowed.Data), StringComparison.Ordinal);
        Assert.DoesNotContain("src/alpha.toy", Assert.Single(narrowed.Data), StringComparison.Ordinal);
        Assert.Equal((HarnessExit.UsageError, "op 'around' does not read path: it reads symbol, page"), (refused.ExitCode, refused.Message));
    }

    /// <summary>An agent's view is a run's: <c>--agent</c> with no run is a usage error, told before any graph is made.</summary>
    [Fact]
    public async Task AnAgentWithNoRun_IsAUsageError_AndMakesNoGraph()
    {
        using var tree = await CheckoutAsync();

        var outcome = await Service(tree, tree.Service).QueryAsync(tree.Tree, new CodebaseGraphQuery(null, "ann") { Find = "Alpha" }, json: true, Token);

        Assert.Equal((HarnessExit.UsageError, "--agent names a view of a run's graph: give the run"), (outcome.ExitCode, outcome.Message));
        Assert.Null(JsonNode.Parse(Assert.Single(outcome.Data))!["graphDirectory"]);
        Assert.False(Directory.Exists(CheckoutGraph.LayoutOf(tree.Tree).GraphDirectory));
    }

    /// <summary>A sync that fails ends the command as it failed, its document naming where the graph is kept and the operation asked.</summary>
    [Fact]
    public async Task ASyncThatFails_EndsTheCommand_ItsDocumentNamingWhereTheGraphIsKept()
    {
        using var tree = await CheckoutAsync();
        var graph = Substitute.For<ICodebaseGraphService>();
        graph.SyncAsync(Arg.Any<CodebaseGraphSync>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<CodebaseGraphSynced>(new HarnessException(HarnessExit.CommandFailed, "git could not list the tree.")));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Service(tree, graph).QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Find = "Alpha" }, json: true, Token));
        var document = JsonNode.Parse(RaisedDocuments.Of(raised, CodebaseGraphQueryService.CommandName, raised.ExitCode, raised.Message)!)!;

        Assert.Equal(
            (HarnessExit.CommandFailed, CheckoutGraph.LayoutOf(tree.Tree).GraphDirectory, "find"),
            (document["exitCode"]!.GetValue<int>(), document["graphDirectory"]!.GetValue<string>(), document["op"]!.GetValue<string>()));
    }

    /// <summary>The graph's place is the tool's own state: where the layout says it is, carried by no sync and listed by no graph; its name is no run's.</summary>
    [Fact]
    public void TheGraphsPlace_IsTheToolsOwnState()
    {
        const string Held = HarnessLayout.CodebaseGraphDirectoryRelative + "/graph.json";
        var root = Path.GetFullPath("checkout");

        Assert.Equal(".harness-config/graph", HarnessLayout.CodebaseGraphDirectoryRelative);
        Assert.Equal(Path.Combine(root, ".harness-config", "graph"), CheckoutGraph.LayoutOf(root).GraphDirectory);
        Assert.Equal(Path.Combine(root, ".harness-config", "graph", ".gitignore"), new HarnessLayout(root, root).CodebaseGraphIgnoreFile);
        Assert.True(HarnessDirectorySync.IsRunState(Held));
        Assert.True(HarnessDirectorySync.Withholds(Held));
        Assert.Contains(HarnessLayout.CodebaseGraphDirectoryRelative, CodebaseGraphService.NeverListed("wt"));
        Assert.NotNull(OrchestrationRules.NameProblem(CheckoutGraph.Name));
    }

    /// <summary>A checkout <c>init</c> set up, with one class in it, committed; it holds no graph.</summary>
    internal static async Task<CodebaseGraphTree> CheckoutAsync()
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);

        // The runs a row syncs pass over the worktrees root the checkout's configuration says, as the checkout's own graph does.
        tree.WorktreesRoot = (await tree.Harness.ContextLoader.LoadAsync(tree.Tree, Token)).Config.Worktrees.Root;
        tree.Write("src/alpha.toy", "class Alpha\n");
        await tree.CommitAsync();
        return tree;
    }

    /// <summary>What the verb answers of a <c>--find</c> of <paramref name="words"/>, given no run.</summary>
    internal static Task<CommandOutcome> FindAsync(CodebaseGraphTree tree, string words, bool json)
        => Service(tree, tree.Service).QueryAsync(tree.Tree, new CodebaseGraphQuery(null, null) { Find = words }, json, Token);

    private static CodebaseGraphQueryService Service(CodebaseGraphTree tree, ICodebaseGraphService graph)
        => new(tree.Harness.ContextLoader, tree.Harness.OrchestrationStore, graph, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.Platform, TimeProvider.System, tree.Harness.Output);
}
