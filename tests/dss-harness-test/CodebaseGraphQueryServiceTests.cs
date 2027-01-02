using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// A run's graph read by hand: the service's read-only open - the base and an agent's view as they stand on disk, no
/// sync waited on, nothing written - and <c>query-codebase-graph</c> over it, in its text and its document, on every exit.
/// </summary>
public sealed class CodebaseGraphQueryServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The read-only open answers the base as its records stand, by a process that holds nothing of it, while a sync of it
    /// is under way - it waits on no gate - and lookups that do not match are those of a graph linked again in memory, and never written.
    /// </summary>
    [Fact]
    public async Task TheReadOnlyOpen_AnswersTheBaseFromDisk_WaitingOnNoSync()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Write("a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Restarted();
        var stale = File.ReadAllBytes(tree.LookupsFile);

        tree.Write("b.toy", "class B\nhold\n");
        await tree.CommitAsync();
        tree.Toy.Gate = new ManualResetEventSlim(false);

        // The sync is begun off the test's own thread: where all it awaits is there at once, it runs on to the file it holds on
        // inside this call, and would hold there the thread that lets it go.
        var syncing = Task.Run(() => tree.SyncAsync(), Token);

        try
        {
            Assert.True(tree.Toy.Holding.Wait(TestBound.Hang.Span, Token), "the sync never reached the file it holds on");

            var read = await tree.ReadOnlyAsync().WaitAsync(TestBound.Hang, Token);
            var queries = new CodebaseGraphQueries(read!);

            Assert.Equal((CodebaseGraphService.BaseView, tree.Tree), (read!.View, read.Tree));
            Assert.IsType<GraphResolve.Found>(queries.Resolve("A"));
            Assert.IsType<GraphResolve.NotFound>(queries.Resolve("B"));
        }
        finally
        {
            tree.Toy.Gate.Set();
            await syncing;
        }

        // A graph whose lookups are another manifest's is linked again in memory, those never read as its own, and none written.
        var current = File.ReadAllBytes(tree.LookupsFile);
        File.WriteAllBytes(tree.LookupsFile, stale);
        var restored = new CodebaseGraphQueries((await tree.Restarted().ReadOnlyAsync())!);

        Assert.IsType<GraphResolve.Found>(restored.Resolve("B"));
        Assert.Equal(stale, File.ReadAllBytes(tree.LookupsFile));
        Assert.NotEqual(stale, current);

        File.Delete(tree.LookupsFile);

        var linked = new CodebaseGraphQueries((await tree.Restarted().ReadOnlyAsync())!);

        Assert.IsType<GraphResolve.Found>(linked.Resolve("B"));
        Assert.False(File.Exists(tree.LookupsFile));
    }

    /// <summary>
    /// The read-only open answers an agent's view - the overlay of its worktree over the base, linked in memory, since its
    /// lookups are on no disk - and null where the view was not made, or the run has no graph; a view that stands on a
    /// base the graph no longer keeps is refused, marked as a record that does not read, so a taker that serves such a
    /// graph as none tells it from a lock another user holds. Red where that refusal is raised unmarked.
    /// </summary>
    [Fact]
    public async Task TheReadOnlyOpen_AnswersAnAgentsView_LinkedInMemory_AndNullWhereNoneIsMade()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        Assert.Null(await tree.ReadOnlyAsync());

        tree.Write("a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var worktree = await tree.WorktreeAsync("ann");
        CodebaseGraphTree.WriteIn(worktree, "x.toy", "class X\ncall A\n");
        await tree.SyncViewAsync("ann", worktree);
        tree.Restarted();

        var view = await tree.ReadOnlyAsync("ann");
        var queries = new CodebaseGraphQueries(view!);
        var x = ((GraphResolve.Found)queries.Resolve("X")).Card;

        Assert.Equal(("ann", worktree), (view!.View, view.Tree));
        Assert.Equal(["A"], queries.Edges(x.Id).References.Select(edge => edge.Card.Name));
        Assert.IsType<GraphResolve.NotFound>(new CodebaseGraphQueries((await tree.ReadOnlyAsync())!).Resolve("X"));
        Assert.Null(await tree.ReadOnlyAsync("bob"));

        // A view held against a base no longer kept reads as none until its next whole sync, as a sync reads it.
        var record = File.ReadAllText(tree.Run.GraphViewFile("ann"));
        File.WriteAllText(tree.Run.GraphViewFile("ann"), record.Replace(tree.Manifest().Digest, new string('a', 64), StringComparison.Ordinal));

        var stale = await Assert.ThrowsAsync<HarnessException>(() => tree.Restarted().ReadOnlyAsync("ann"));

        Assert.Equal(HarnessExit.Refused, stale.ExitCode);
        Assert.True(stale.Unreadable);
        Assert.Equal("the codebase graph's view 'ann' of run 'run' stands on a base the graph no longer keeps; its next whole sync makes it again against the base as it stands", stale.Message);
    }

    /// <summary>
    /// <c>query-codebase-graph</c> answers a read operation with the answer an agent is given - and nothing more - and its
    /// document with the run, the view, the commit, the operation and that answer; it writes nothing of the graph.
    /// </summary>
    [Fact]
    public async Task TheVerb_AnswersWhatAnAgentIsGiven_InItsTextAndItsDocument_WritingNothing()
    {
        using var tree = await InitialisedTreeAsync();
        var service = Service(tree);
        var before = Snapshot(tree);

        var text = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Twice" }, json: false, Token);
        var json = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Node = "Total" }, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();

        Assert.Equal((HarnessExit.Success, true), (text.ExitCode, text.Quiet));
        Assert.Equal("07ba9a member public static double Twice(IShape shape) | src/Geometry.cs:16-19 #aac0401c | 0 caller(s), 1 callee(s)", Assert.Single(text.Data));
        Assert.Equal(["exitCode", "summary", "run", "view", "head", "graph", "graphDirectory", "op", "answer", "notBound", "page", "pages", "total", "entries"], document.Select(member => member.Key));

        // The row's own read holds the graph as any read does, and is let go before the graph is compared.
        string graph;

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            graph = new CodebaseGraphQueries(read).Graph;
        }

        Assert.Equal((0, "run", "base", await tree.HeadAsync(), graph, "node"), (document["exitCode"]!.GetValue<int>(), document["run"]!.GetValue<string>(), document["view"]!.GetValue<string>(), document["head"]!.GetValue<string>(), document["graph"]!.GetValue<string>(), document["op"]!.GetValue<string>()));
        Assert.Equal(tree.Run.GraphDirectory, document["graphDirectory"]!.GetValue<string>());
        Assert.StartsWith("c9e2b2 member public static double Total(IShape[] shapes)", document["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain(HarnessLayout.OrchestratorsDirectoryName, document["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(tree));
    }

    /// <summary>
    /// <c>--outline</c> outlines a file where the view holds one at what it is given, a directory where it holds files under
    /// it and no node is named so, a symbol otherwise, and the repository with nothing.
    /// </summary>
    [Theory]
    [InlineData("src/Shapes.cs", "outline of src/Shapes.cs (6 declaration(s)):")]
    [InlineData("tests", "outline of tests/ (1 file(s)):\ntests/ (1 file(s)):\ntests/GeometryTests.cs:1-10 | csharp | test\n")]
    [InlineData("Circle", "Demo.Circle src/Shapes.cs:10-21\n Area 12-15\n")]
    [InlineData(null, "base at ")]
    public async Task TheVerbsOutline_TakesAFileADirectoryASymbolOrNothing(string? of, string first)
    {
        using var tree = await InitialisedTreeAsync();

        var outcome = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Outline = true, OutlineOf = of }, json: false, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith(first, Assert.Single(outcome.Data), StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>--around</c> and <c>--impact</c> run the operations by hand, in the service and on the command line: the answer an
    /// agent is given, and the document naming the operation.
    /// </summary>
    [Fact]
    public async Task TheVerbsAroundAndImpact_AnswerWhatAnAgentIsGiven()
    {
        using var tree = await InitialisedTreeAsync();
        var service = Service(tree);

        var around = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Around = "Twice" }, json: true, Token);
        var impact = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Impact = "Total" }, json: false, Token);
        var aroundDocument = JsonNode.Parse(Assert.Single(around.Data))!.AsObject();
        var cli = await CliRunner.RunAsync(["query-codebase-graph", "run", "--impact", "Total", "-C", tree.Tree], Token);
        var both = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Around = "Twice", Impact = "Total" }, json: false, Token);

        Assert.Equal((HarnessExit.Success, "around"), (around.ExitCode, aroundDocument["op"]!.GetValue<string>()));
        Assert.StartsWith(
            "07ba9a member public static double Twice(IShape shape) | src/Geometry.cs:16-19 #aac0401c | 0 caller(s), 1 callee(s)\ndeclared in:\n",
            aroundDocument["answer"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.StartsWith(
            "c9e2b2 member public static double Total(IShape[] shapes) | src/Geometry.cs:5-14 #7294fa2d | 2 caller(s), 1 callee(s)\n"
            + "callers (1):\n  1: 07ba9a member public static double Twice(IShape shape) | src/Geometry.cs:16-19 #aac0401c | 0 caller(s), 1 callee(s) | calls Total (c9e2b2)\n"
            + "tests (1):\n  1: 3ab07d member public void TotalAddsAreas() | tests/GeometryTests.cs:5-9 #482b035f | 0 caller(s), 1 callee(s) | tests Total (c9e2b2)",
            Assert.Single(impact.Data),
            StringComparison.Ordinal);
        Assert.Equal(0, cli.ExitCode);
        Assert.Equal(Assert.Single(impact.Data), cli.StandardOutput.TrimEnd('\n', '\r').ReplaceLineEndings("\n"));
        Assert.Equal((HarnessExit.UsageError, "give exactly one of --uses, --find, --node, --related, --outline, --around, --impact, --body or --sites"), (both.ExitCode, both.Message));
    }

    /// <summary>
    /// <c>--sites</c> runs the operation by hand: the answer an agent is given, and its document naming the operation; a quoted
    /// data whose value is white space alone is refused before anything is read, as the tool refuses it, never thrown at the
    /// lookups.
    /// </summary>
    [Fact]
    public async Task TheVerbsSites_AnswerWhatAnAgentIsGiven()
    {
        using var tree = await InitialisedTreeAsync();
        var outcome = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Sites = "Area" }, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        var cli = await CliRunner.RunAsync(["query-codebase-graph", "run", "--sites", "Area", "-C", tree.Tree], Token);
        var quotedBlank = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Sites = "\" \"" }, json: false, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("sites", document["op"]!.GetValue<string>());
        Assert.StartsWith("every place that decides 'Area':\nsrc/Geometry.cs\n  Geometry.Total calls ", document["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal((HarnessExit.UsageError, $"data is empty: {CodebaseGraphToolTests.DataDescription}"), (quotedBlank.ExitCode, quotedBlank.Message));
        Assert.Equal(HarnessExit.Success, cli.ExitCode);
        Assert.Contains("every place that decides 'Area':", cli.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"\n{CodebaseGraphTool.Limits}csharp ", cli.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>--page</c> asks any page of the answer, the text carrying the page's header - an answer of one page has none; a
    /// page past the last, and a page before the first, are usage errors in text and in the document; <c>--page</c> and
    /// <c>--depth</c> are whole numbers as JSON writes them - <c>2.0</c> is page 2 - held to the graph tool's bounds in the
    /// words an agent's call meets, the number named as written, a usage error (10) past an int's most, never the
    /// command-line parser's own refusal; and the document
    /// answers the page, the pages, the whole answer's total, the digest of the graph each page was counted on, and the
    /// page's entries, each with what it counts, so the entries of every page summed are the total.
    /// </summary>
    [Fact]
    public async Task TheVerbsPage_AsksAnyPage_AndItsDocumentAnswersThePages()
    {
        using var tree = await InitialisedTreeAsync(("src/Hub.cs", CodebaseGraphToolTests.HubFile(65)));
        var service = Service(tree);
        var graph = new CodebaseGraphQueries((await tree.ReadOnlyAsync())!).Graph;

        var outline = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Outline = true, OutlineOf = "src/Shapes.cs" }, json: false, Token);
        var text = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "M" }, json: false, Token);
        var first = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "M", Page = "1" }, json: true, Token);
        var second = await CliRunner.RunAsync(["query-codebase-graph", "run", "--find", "M", "--page", "2.0", "--json", "-C", tree.Tree], Token);
        var third = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "M", Page = "3" }, json: true, Token);
        var fourth = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "M", Page = "4" }, json: true, Token);
        var fifth = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "M", Page = "5" }, json: true, Token);
        var past = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "M", Page = "6" }, json: true, Token);
        var before = await CliRunner.RunAsync(["query-codebase-graph", "run", "--find", "M", "--page", "0", "-C", tree.Tree], Token);
        var beyond = await CliRunner.RunAsync(["query-codebase-graph", "run", "--find", "M", "--page", "3000000000", "-C", tree.Tree], Token);
        var deeper = await CliRunner.RunAsync(["query-codebase-graph", "run", "--related", "Twice", "--relation", "callers", "--depth", "1e10", "-C", tree.Tree], Token);
        var pages = new[] { JsonNode.Parse(Assert.Single(first.Data))!.AsObject(), JsonNode.Parse(second.StandardOutput)!.AsObject(), JsonNode.Parse(Assert.Single(third.Data))!.AsObject(), JsonNode.Parse(Assert.Single(fourth.Data))!.AsObject(), JsonNode.Parse(Assert.Single(fifth.Data))!.AsObject() };
        var pastDocument = JsonNode.Parse(Assert.Single(past.Data))!.AsObject();

        Assert.Equal(HarnessExit.Success, outline.ExitCode);
        Assert.StartsWith("outline of src/Shapes.cs (6 declaration(s)):\n", Assert.Single(outline.Data), StringComparison.Ordinal);
        Assert.Equal("page 1 of 5 · 81 results · ask again with page: 2 for the next", Assert.Single(text.Data).Split('\n')[0]);
        Assert.Equal(Assert.Single(text.Data), pages[0]["answer"]!.GetValue<string>());
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(["page 2 of 5 · 81 results · ask again with page: 3 for the next", "page 3 of 5 · 81 results · ask again with page: 4 for the next", "page 4 of 5 · 81 results · ask again with page: 5 for the next", "page 5 of 5 · the last"], pages[1..].Select(page => page["answer"]!.GetValue<string>().Split('\n')[0]));
        Assert.Equal([(1, 5, 81, graph), (2, 5, 81, graph), (3, 5, 81, graph), (4, 5, 81, graph), (5, 5, 81, graph)], pages.Select(page => (page["page"]!.GetValue<int>(), page["pages"]!.GetValue<int>(), page["total"]!.GetValue<int>(), page["graph"]!.GetValue<string>())));

        // A page's entries are its answer's lines past the header, each with what it counts; summed over the pages, the total.
        foreach (var page in pages)
        {
            var entries = page["entries"]!.AsArray().Select(entry => entry!.AsObject()).ToList();

            Assert.All(entries, entry => Assert.Equal(["text", "counts", "section", "node"], entry.Select(member => member.Key)));
            Assert.Equal(page["answer"]!.GetValue<string>().Split('\n')[1..], entries.Select(entry => entry["text"]!.GetValue<string>()));
        }

        Assert.Equal(81, pages.Sum(page => page["entries"]!.AsArray().Sum(entry => entry!["counts"]!.GetValue<int>())));

        // A body's head says something and counts nothing; each line it serves counts one, all of them the node's.
        var body = JsonNode.Parse(Assert.Single((await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Body = ["Twice"] }, json: true, Token)).Data))!.AsObject();

        Assert.Equal(
            [(0, "csharp:/Demo/Demo.Geometry.Twice(IShape)"), (1, "csharp:/Demo/Demo.Geometry.Twice(IShape)"), (1, "csharp:/Demo/Demo.Geometry.Twice(IShape)"), (1, "csharp:/Demo/Demo.Geometry.Twice(IShape)"), (1, "csharp:/Demo/Demo.Geometry.Twice(IShape)")],
            body["entries"]!.AsArray().Select(entry => (entry!["counts"]!.GetValue<int>(), entry["node"]!.GetValue<string>())));
        Assert.Equal(4, body["total"]!.GetValue<int>());
        Assert.Equal((HarnessExit.UsageError, "page 6 of 'find M': it has 5 pages (1 to 5)"), (past.ExitCode, past.Message));
        Assert.Equal((6, 5, 81, graph), (pastDocument["page"]!.GetValue<int>(), pastDocument["pages"]!.GetValue<int>(), pastDocument["total"]!.GetValue<int>(), pastDocument["graph"]!.GetValue<string>()));
        Assert.Empty(pastDocument["entries"]!.AsArray());
        Assert.Equal((HarnessExit.UsageError, $"{CodebaseGraphQueryService.CommandName}: FAIL - $.page: 0 is less than 1, the least it may be: which page of the answer to give, from 1; the first where it is left out."), (before.ExitCode, before.StandardError.Trim()));

        // A person's --page and --depth are the JSON numbers they write, held to the tool's bounds in an agent's words, the
        // number named as written - 2.0 is page 2 above - never refused by the command-line parser in its own.
        Assert.Equal((HarnessExit.UsageError, $"{CodebaseGraphQueryService.CommandName}: FAIL - $.page: 3000000000 is more than 2147483647, the most it may be: which page of the answer to give, from 1; the first where it is left out."), (beyond.ExitCode, beyond.StandardError.Trim()));
        Assert.Equal((HarnessExit.UsageError, $"{CodebaseGraphQueryService.CommandName}: FAIL - $.depth: 1e10 is more than 2147483647, the most it may be: how many hops, from 1; 1 where it is left out."), (deeper.ExitCode, deeper.StandardError.Trim()));
    }

    /// <summary>An agent whose view was not made yet is said, and the base answered, in the text and in the document.</summary>
    [Fact]
    public async Task TheVerb_OfAViewNotMadeYet_SaysSo_AndAnswersTheBase()
    {
        using var tree = await InitialisedTreeAsync();

        var outcome = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ghost") { Find = "Twice" }, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("base", document["view"]!.GetValue<string>());
        Assert.StartsWith("the view of 'ghost' is not made yet; the base is answered. 07ba9a member public static double Twice", document["answer"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run with no graph is refused (13), and a query that is no one read operation, a related walk with no relation, a
    /// relation or a depth beside another operation and a misused operation are usage errors (10) - each with its own
    /// document, holding nothing it did not read, the last three told by the graph tool's usage check alone, in the words an
    /// agent's call meets.
    /// </summary>
    [Fact]
    public async Task TheVerb_RefusesARunWithNoGraph_AndAMisuse_EachInItsOwnDocument()
    {
        using var tree = await InitialisedTreeAsync();
        var service = Service(tree);

        var none = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("nope", null) { Find = "Twice" }, json: true, Token);
        var two = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Twice", Node = "Total" }, json: true, Token);
        var noRelation = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Related = "Total" }, json: true, Token);
        var strayDepth = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Node = "Total", Depth = "2" }, json: false, Token);
        var strayRelation = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Node = "Total", Relation = "callers" }, json: false, Token);
        var misused = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Body = ["Twice", " "] }, json: true, Token);
        var noneDocument = JsonNode.Parse(Assert.Single(none.Data))!.AsObject();
        var misusedDocument = JsonNode.Parse(Assert.Single(misused.Data))!.AsObject();

        Assert.Equal(HarnessExit.Refused, none.ExitCode);
        Assert.StartsWith("run 'nope' has no codebase graph in '", none.Message, StringComparison.Ordinal);
        Assert.Equal(["exitCode", "summary", "run", "view", "head", "graph", "graphDirectory", "op", "answer", "notBound", "page", "pages", "total", "entries"], noneDocument.Select(member => member.Key));
        Assert.Equal((13, "nope", "find"), (noneDocument["exitCode"]!.GetValue<int>(), noneDocument["run"]!.GetValue<string>(), noneDocument["op"]!.GetValue<string>()));
        Assert.Null(noneDocument["view"]);
        Assert.Null(noneDocument["answer"]);
        Assert.Equal((HarnessExit.UsageError, "give exactly one of --uses, --find, --node, --related, --outline, --around, --impact, --body or --sites"), (two.ExitCode, two.Message));
        Assert.Equal((HarnessExit.UsageError, "op 'related' needs relation: which edge to follow: callers, what calls or makes it, a member a type declares, or a member it overrides or answers; callees, what it calls; derived, the types built on it; implementations, what implements it or answers it for a type; references, what names or makes it, or a member it overrides or answers; tests, the tests that exercise it, a member a type declares, or a member it overrides or answers; includedBy, what imports it or takes it in; styledBy, the rules that style it; styles, what a rule styles; bases, the types it is built on; overrides, what it overrides; overriddenBy, what overrides it; dispatchers, the interface members it answers; users, what reads or writes it, a member a type declares, or a member it overrides or answers; uses, what it reads or writes; readers, what reads the file; reads, the files it reads; parts, the other parts of its declaration; tested, what a test exercises."), (noRelation.ExitCode, noRelation.Message));

        // The person's call meets the words of an agent's: the tool's usage check is the one owner of what each operation needs.
        Assert.Equal(CodebaseGraphTool.Misused(new JsonObject { ["op"] = "related", ["symbol"] = "Total" }, GraphOp.Related), noRelation.Message);

        foreach (var (outcome, op) in new[] { (two, (string?)null), (noRelation, "related") })
        {
            var usage = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

            Assert.Equal(["exitCode", "summary", "run", "view", "head", "graph", "graphDirectory", "op", "answer", "notBound", "page", "pages", "total", "entries"], usage.Select(member => member.Key));
            Assert.Equal((10, outcome.Message, "run", op), (usage["exitCode"]!.GetValue<int>(), usage["summary"]!.GetValue<string>(), usage["run"]!.GetValue<string>(), usage["op"]?.GetValue<string>()));
            Assert.Null(usage["view"]);
            Assert.Null(usage["answer"]);
        }
        Assert.Equal((HarnessExit.UsageError, "op 'node' does not read depth: it reads symbol, path, page"), (strayDepth.ExitCode, strayDepth.Message));
        Assert.Equal((HarnessExit.UsageError, "op 'node' does not read relation: it reads symbol, path, page"), (strayRelation.ExitCode, strayRelation.Message));
        Assert.Equal((HarnessExit.UsageError, "op 'body' needs symbols: one or more handles, ids or names, none empty"), (misused.ExitCode, misused.Message));
        Assert.Equal(("op 'body' needs symbols: one or more handles, ids or names, none empty", "body"), (misusedDocument["summary"]!.GetValue<string>(), misusedDocument["op"]!.GetValue<string>()));
        Assert.Null(misusedDocument["answer"]);
    }

    /// <summary>The command line wires the verb: its answer, its document, a run with no graph, and its outline with no value.</summary>
    [Fact]
    public async Task TheCommandLine_RunsTheVerb_OnEveryExit()
    {
        using var tree = await InitialisedTreeAsync();

        var node = await CliRunner.RunAsync(["query-codebase-graph", "run", "--node", "Twice", "--json", "-C", tree.Tree], Token);
        var outline = await CliRunner.RunAsync(["query-codebase-graph", "run", "--outline", "-C", tree.Tree], Token);
        var related = await CliRunner.RunAsync(["query-codebase-graph", "run", "--related", "Total", "--relation", "callers", "--depth", "2", "-C", tree.Tree], Token);
        var body = await CliRunner.RunAsync(["query-codebase-graph", "run", "--body", "Twice", "Total", "-C", tree.Tree], Token);
        var none = await CliRunner.RunAsync(["query-codebase-graph", "nope", "--find", "x", "--json", "-C", tree.Tree], Token);

        Assert.Equal(0, node.ExitCode);
        Assert.Equal("node", JsonNode.Parse(node.StandardOutput)!["op"]!.GetValue<string>());
        Assert.StartsWith("07ba9a member public static double Twice", JsonNode.Parse(node.StandardOutput)!["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(0, outline.ExitCode);
        Assert.StartsWith("base at ", outline.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(0, related.ExitCode);
        Assert.StartsWith("callers of 'Demo.Geometry.Total': 2 node(s)\n1 away", related.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(0, body.ExitCode);
        Assert.Contains("07ba9a Demo.Geometry.Twice src/Geometry.cs:16-19 #aac0401c", body.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("c9e2b2 Demo.Geometry.Total src/Geometry.cs:5-14 #7294fa2d", body.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, none.ExitCode);
        Assert.Equal(13, JsonNode.Parse(none.StandardOutput)!["exitCode"]!.GetValue<int>());
    }

    /// <summary>A run or an agent named by no name is a usage error, as every verb names them, and so is an empty --outline.</summary>
    [Theory]
    [InlineData("..", null, null)]
    [InlineData("run", "a/b", null)]
    [InlineData(" ", null, null)]
    [InlineData("run", null, " ")]
    public async Task TheVerb_RefusesANameThatIsNoName_AsAUsageError(string run, string? agent, string? outline)
    {
        using var tree = await InitialisedTreeAsync();

        var outcome = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery(run, agent) { Find = outline is null ? "Twice" : null, Outline = outline is not null, OutlineOf = outline }, json: true, Token);

        Assert.Equal(HarnessExit.UsageError, outcome.ExitCode);
        Assert.Equal(10, JsonNode.Parse(Assert.Single(outcome.Data))!["exitCode"]!.GetValue<int>());
        Assert.True(outline is null || outcome.Message == "--outline's value is empty: give a file, a directory, a symbol, or nothing for the repository", outcome.Message);
    }

    /// <summary>
    /// A graph whose manifest does not read, a view whose record does not read and a view standing on a base no longer kept
    /// are each refused (13) saying why - never taken for no graph, nor answered by the base in the view's place -, the last by a
    /// process that never synced the view, of a run whose frozen workflow is not there to make it again by.
    /// </summary>
    [Fact]
    public async Task TheVerb_RefusesARecordThatDoesNotRead_SayingWhy()
    {
        using var tree = await InitialisedTreeAsync();
        var worktree = await tree.WorktreeAsync("ann");
        await tree.SyncViewAsync("ann", worktree);
        var service = Service(tree.Restarted());
        var view = File.ReadAllText(tree.Run.GraphViewFile("ann"));

        File.WriteAllText(tree.Run.GraphViewFile("ann"), view.Replace(tree.Manifest().Digest, new string('a', 64), StringComparison.Ordinal));
        var stale = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Twice" }, json: false, Token);
        File.WriteAllText(tree.Run.GraphViewFile("ann"), "{");
        var torn = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Twice" }, json: true, Token);
        File.WriteAllText(tree.Run.GraphManifestFile, "{");
        var manifest = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Twice" }, json: false, Token);

        Assert.Equal((HarnessExit.Refused, $"the codebase graph's view 'ann' of run 'run' stands on a base the graph no longer keeps; its next whole sync makes it again against the base as it stands. It is not made again here: '{tree.Run.DefinitionFile}', the workflow the run runs, is not there"), (stale.ExitCode, stale.Message));
        Assert.Equal(HarnessExit.Refused, torn.ExitCode);
        Assert.Contains(Path.GetFileName(tree.Run.GraphViewFile("ann")), torn.Message, StringComparison.Ordinal);
        Assert.Null(JsonNode.Parse(Assert.Single(torn.Data))!["answer"]);
        Assert.Equal(HarnessExit.Refused, manifest.ExitCode);
        Assert.Contains(OrchestratorLayout.GraphManifestFileName, manifest.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("has no codebase graph", manifest.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A view left standing on a base that is gone is made again by the verb, which never synced it, as the run's engine would: by the shape of the
    /// workflow the run froze - what it excludes is in no answer - and in the worktree its agent's record names. Red where the verb refuses it, or
    /// makes it in another shape than the run's.
    /// </summary>
    [Fact]
    public async Task TheVerb_MakesAViewWhoseBaseIsGoneAgain_AsTheRunsEngineWould()
    {
        using var tree = await InitialisedTreeAsync();
        await LeftOffItsBaseAsync(tree);
        var lines = tree.SyncLines().Count;

        var made = await Service(tree.Restarted()).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Extra" }, json: false, Token);

        Assert.Equal((HarnessExit.Success, "graph find of run 'run' (ann)"), (made.ExitCode, made.Message));
        Assert.Contains("type public static class Extra | src/Extra.cs:3-5", Assert.Single(made.Data), StringComparison.Ordinal);
        Assert.Equal(["src/Extra.cs"], tree.View("ann").Whole(tree.Manifest().Files).Keys.Except(tree.Manifest().Files.Keys));
        Assert.Equal(tree.Manifest().Digest, tree.View("ann").Base);
        Assert.Equal("the read of a view whose base is gone", (string)JsonNode.Parse(Assert.Single(tree.SyncLines().Skip(lines)))!["why"]!);
    }

    /// <summary>
    /// Where the run's workflow is gone or does not read, or its agent is not live, such a view is refused, nothing written, naming which it is.
    /// Red where the verb makes the view by a shape no record gives, or says only that the base is gone.
    /// </summary>
    [Fact]
    public async Task TheVerb_RefusesAViewWhoseBaseIsGone_WhereTheRunsRecordsDoNotTellHowToMakeIt_NamingWhich()
    {
        using var tree = await InitialisedTreeAsync();
        await LeftOffItsBaseAsync(tree);
        var service = Service(tree.Restarted());
        var query = new CodebaseGraphQuery("run", "ann") { Find = "Extra" };
        var before = Snapshot(tree);

        var store = tree.Harness.OrchestrationStore;
        var live = store.ReadAgent(tree.Run, "ann")!;
        store.WriteAgent(tree.Run, live with { State = AgentStates.Closed, Abandoned = true, Closing = new AgentClosing { At = DateTimeOffset.UnixEpoch, Evidence = string.Empty, Stamp = "1:1", Held = [] } });
        var closed = await service.QueryAsync(tree.Tree, query, json: false, Token);
        store.WriteAgent(tree.Run, live);
        File.WriteAllText(tree.Run.DefinitionFile, "{");
        var torn = await service.QueryAsync(tree.Tree, query, json: false, Token);
        File.Delete(tree.Run.DefinitionFile);
        var gone = await service.QueryAsync(tree.Tree, query, json: false, Token);

        const string Off = "the codebase graph's view 'ann' of run 'run' stands on a base the graph no longer keeps; its next whole sync makes it again against the base as it stands. It is not made again here: ";
        Assert.Equal((HarnessExit.Refused, $"{Off}run 'run' has no live agent 'ann'"), (closed.ExitCode, closed.Message));
        Assert.Equal(HarnessExit.Refused, torn.ExitCode);
        Assert.StartsWith(Off, torn.Message, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(tree.Run.DefinitionFile), torn.Message, StringComparison.Ordinal);
        Assert.Equal((HarnessExit.Refused, $"{Off}'{tree.Run.DefinitionFile}', the workflow the run runs, is not there"), (gone.ExitCode, gone.Message));
        Assert.Equal(before, Snapshot(tree));
    }

    /// <summary>
    /// Where the live agent's worktree is gone, or stands with no .git of its own, inside the main checkout that would answer for it, the view is
    /// refused (13) naming the worktree, in the verb's own document, and nothing is written. Red where git's failure in a directory that is not
    /// there ends it, or a view with none of the worktree's files is made and answered.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheVerb_RefusesAViewWhoseBaseIsGone_WhereItsWorktreeIsGoneOrNoneOfItsAgents_NamingIt(bool gone)
    {
        using var tree = await InitialisedTreeAsync();
        await LeftOffItsBaseAsync(tree);
        var worktree = tree.Harness.OrchestrationStore.ReadAgent(tree.Run, "ann")!.WorktreePath(tree.Layout)!;

        if (gone)
        {
            Directory.Move(worktree, worktree + "-away");
        }
        else
        {
            Directory.Move(Path.Combine(worktree, ".git"), worktree + "-git");
        }

        var service = Service(tree.Restarted());
        var before = Snapshot(tree);
        var refused = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Extra" }, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(refused.Data))!.AsObject();

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.EndsWith(
            $"It is not made again here: the worktree of agent 'ann' of run 'run', '{worktree}', {(gone ? "is gone" : "cannot be read as that agent's: it holds no .git of its own, and git answers for it with the main checkout")}",
            refused.Message,
            StringComparison.Ordinal);
        Assert.Equal((13, "run", refused.Message), (document["exitCode"]!.GetValue<int>(), document["run"]!.GetValue<string>(), document["summary"]!.GetValue<string>()));
        Assert.NotNull(document["graphDirectory"]);
        Assert.Equal(before, Snapshot(tree));
    }

    /// <summary>
    /// A file of the run the disk would not give, asked for to make the view again, ends the verb as a file failure (16), beside the view's own
    /// words, its document told with it. Red where it is said as a refusal (13).
    /// </summary>
    [Fact]
    public async Task TheVerb_ThatCannotReadTheRunsWorkflow_EndsAsAFileFailure()
    {
        using var tree = await InitialisedTreeAsync();
        await LeftOffItsBaseAsync(tree);
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == tree.Run.DefinitionFile)
            {
                throw new IOException("the disk is unwell");
            }
        };
        tree.Restarted();
        var service = new CodebaseGraphQueryService(tree.Harness.ContextLoader, new OrchestrationStore(files, tree.Harness.Output), tree.Service, tree.Harness.GitClient, files, tree.Harness.Platform, TimeProvider.System, tree.Harness.Output);

        var ended = await Assert.ThrowsAsync<HarnessException>(() => service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Extra" }, json: true, Token));

        Assert.Equal(HarnessExit.FileFailed, ended.ExitCode);
        Assert.Contains("stands on a base the graph no longer keeps", ended.Message, StringComparison.Ordinal);
        Assert.Contains("the disk is unwell", ended.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The verb waits for a writer in the section that writes the graph's records, and reads what it left: the view it was mending is answered as that
    /// writer wrote it, and synced by no one else. Red where the verb writes beside a live writer.
    /// </summary>
    [Fact]
    public async Task TheVerb_WaitsForAWriterInItsSection_AndMakesNothingBesideIt()
    {
        using var tree = await InitialisedTreeAsync();
        var whole = await LeftOffItsBaseAsync(tree);
        var record = tree.Run.GraphViewFile("ann");
        var lines = tree.SyncLines().Count;
        using var begun = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        using var looked = new ManualResetEventSlim();
        using var halved = new ManualResetEventSlim();
        using var read = new ManualResetEventSlim();
        var (writers, writing) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        var (readers, reading) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);

        // The writer is inside the section until the verb has opened the view it left off its base; it writes it then, as the product writes
        // every record, and leaves. The verb reads what it opened while half of the whole view is written: it meets none of that.
        writing.Before = (_, arguments) =>
        {
            if (arguments?.FirstOrDefault() as string == tree.Run.GraphManifestFile && !held.IsSet)
            {
                held.Set();
                Assert.True(looked.Wait(TestBound.Hang.Span));
                tree.Harness.FileSystem.WriteAtomic(record, InTwo, CancellationToken.None);
            }
        };

        void InTwo(Stream stream)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(whole);
            stream.Write(bytes, 0, bytes.Length / 2);
            stream.Flush();
            halved.Set();
            Assert.True(read.Wait(TestBound.Hang.Span));
            stream.Write(bytes, bytes.Length / 2, bytes.Length - (bytes.Length / 2));
        }

        // The verb has begun, and comes to the manifest: it goes on once the writer is in the section.
        reading.Before = (_, arguments) =>
        {
            if (arguments?.FirstOrDefault() as string == tree.Run.GraphManifestFile && !begun.IsSet)
            {
                begun.Set();
                Assert.True(held.Wait(TestBound.Hang.Span));
            }

            // Whatever it asks next, it has read the view it had open.
            if (halved.IsSet)
            {
                read.Set();
            }
        };
        reading.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record)
            {
                looked.Set();
                Assert.True(halved.Wait(TestBound.Hang.Span));
            }
        };

        var service = Service(tree.WithFiles(readers));
        var answer = Task.Run(
            async () =>
            {
                try
                {
                    return await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Extra" }, json: false, Token);
                }
                finally
                {
                    read.Set();
                }
            },
            Token);
        Assert.True(begun.Wait(TestBound.Hang.Span, Token));
        _ = await Task.Run(() => new OrchestrationStore(writers, tree.Harness.Output).ReadGraphViewOnItsBase(tree.Run, "ann", Token), Token);
        var answered = await answer;

        Assert.True(answered.ExitCode == HarnessExit.Success, $"{answered.ExitCode}: {answered.Message}");
        Assert.Contains("type public static class Extra | src/Extra.cs:3-5", Assert.Single(answered.Data), StringComparison.Ordinal);
        Assert.Equal((lines, whole), (tree.SyncLines().Count, File.ReadAllText(record)));
    }

    /// <summary>
    /// The run's graph in the shape its frozen workflow gives, with the view of its live agent 'ann' whose record says a base that is gone: the
    /// record as it was before is answered.
    /// </summary>
    private static async Task<string> LeftOffItsBaseAsync(CodebaseGraphTree tree)
    {
        var graph = new FlowCodebaseGraph(Exclude: ["src/LeftOut.cs"]);
        tree.Harness.OrchestrationStore.WriteDefinition(tree.Run, new WorkflowDefinition("flow", new Dictionary<string, FlowAnswer>(), [], [], [], [new WorkflowStep { Name = "look", Type = "orient" }], "flow.yml") { CodebaseGraph = graph });
        var agent = new AgentRecord
        {
            Kind = AgentRecord.KindName,
            Name = "ann",
            Orchestrator = "run",
            Model = "m",
            CreatedAt = DateTimeOffset.UnixEpoch,
            State = AgentStates.Live,
            Base = await tree.HeadAsync(),
            Worktree = "run/ann",
            Tree = AgentRecord.TreeRepository,
            WorktreesRoot = ".harness-config/worktrees",
        };
        tree.Harness.OrchestrationStore.WriteAgent(tree.Run, agent);
        tree.WorktreesRoot = ".harness-config/worktrees";
        var worktree = agent.WorktreePath(tree.Layout)!;
        Directory.CreateDirectory(Path.GetDirectoryName(worktree)!);
        Assert.Null((await new AgentRepositories(tree.Harness.GitClient, tree.Harness.FileSystem).MakeAsync(tree.Layout.MainCheckoutRoot, WorktreeAddress.Nested("run", "ann"), worktree, Token)).Failure);
        Directory.CreateDirectory(Path.Combine(worktree, ".git", "info"));
        File.Copy(Path.Combine(tree.Tree, ".git", "info", "exclude"), Path.Combine(worktree, ".git", "info", "exclude"), overwrite: true);
        CodebaseGraphTree.WriteIn(worktree, "src/Extra.cs", "namespace Demo;\n\npublic static class Extra\n{\n}\n");
        CodebaseGraphTree.WriteIn(worktree, "src/LeftOut.cs", "namespace Demo;\n\npublic static class LeftOut\n{\n}\n");
        tree.Shaped(graph.Shape);
        await tree.SyncAsync();
        await tree.SyncViewAsync("ann", worktree);
        var whole = File.ReadAllText(tree.Run.GraphViewFile("ann"));
        File.WriteAllText(tree.Run.GraphViewFile("ann"), whole.Replace(tree.Manifest().Digest, new string('a', 64), StringComparison.Ordinal));
        return whole;
    }

    /// <summary>
    /// The verb reads an agent's view where one is made - its text, its document and the command line's <c>--agent</c> -
    /// answering from what the worktree holds that the base does not.
    /// </summary>
    [Fact]
    public async Task TheVerb_ReadsAnAgentsView_WhereOneIsMade()
    {
        using var tree = await InitialisedTreeAsync();
        var worktree = await tree.WorktreeAsync("ann");
        CodebaseGraphTree.WriteIn(worktree, "src/Extra.cs", "namespace Demo;\n\npublic static class Extra\n{\n}\n");
        await tree.SyncViewAsync("ann", worktree);

        var outcome = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Extra" }, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        var line = await CliRunner.RunAsync(["query-codebase-graph", "run", "--agent", "ann", "--node", "Extra", "--json", "-C", tree.Tree], Token);
        var base_ = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Extra" }, json: false, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(("ann", await tree.RunGitAsync("-C", worktree, "rev-parse", "HEAD")), (document["view"]!.GetValue<string>(), document["head"]!.GetValue<string>() + "\n"));
        Assert.Contains("type public static class Extra | src/Extra.cs:3-5", document["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(line.ExitCode == 0, line.StandardError);
        Assert.Equal("ann", JsonNode.Parse(line.StandardOutput)!["view"]!.GetValue<string>());
        Assert.Contains("type public static class Extra", JsonNode.Parse(line.StandardOutput)!["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("no node matched", Assert.Single(base_.Data), StringComparison.Ordinal);
    }

    /// <summary>
    /// What no graph lists - the tool's own state, a credential slot - is never read by the verb's text search, even where
    /// git tracks a file there; and a file named with backslashes is the file the view holds.
    /// </summary>
    [Fact]
    public async Task TheVerb_NeverSearchesWhatNoGraphLists_AndReadsABackslashedPath()
    {
        using var tree = await InitialisedTreeAsync();
        tree.Write(".orchestrators/notes.txt", "A Quagga grazes here.\n");
        tree.Write(".harness-config/sshItems/host/notes.txt", "A Quagga grazes here too.\n");
        tree.Write("docs/open.txt", "And a Quagga in the open.\n");
        await tree.RunGitAsync("add", "--force", ".orchestrators/notes.txt", ".harness-config/sshItems/host/notes.txt");
        await tree.CommitAsync();
        var service = Service(tree);

        var found = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Quagga" }, json: false, Token);
        var outline = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Outline = true, OutlineOf = "src\\Shapes.cs" }, json: false, Token);

        Assert.Matches("^no node matched\ntext: lines that hold 'Quagga' \\(whole word, same case\\)\n  docs/open\\.txt:1 And a Quagga in the open\\.$", Assert.Single(found.Data));
        Assert.StartsWith("outline of src/Shapes.cs (6 declaration(s)):", Assert.Single(outline.Data), StringComparison.Ordinal);
    }

    /// <summary>
    /// A file whose extract the graph no longer holds has its declarations in every answer still: the base answers from its lookups on the
    /// disk, which hold them, and an agent's view from the base's with what it holds otherwise over them, so each answer is whole and says nothing.
    /// </summary>
    [Fact]
    public async Task TheVerb_AnswersWhole_ThoughAFilesExtractIsGone()
    {
        using var tree = await InitialisedTreeAsync();
        var worktree = await tree.WorktreeAsync("ann");
        await tree.SyncViewAsync("ann", worktree);
        File.Delete(tree.Run.GraphExtractFile(tree.Manifest().Files["src/Geometry.cs"].Extract!));

        // The view's worktree reads what the base's tree reads, so it holds the base's extract of the file: gone for both.
        Assert.Empty(tree.View("ann").Files);

        // In a process of its own, as the verb runs: the one whose sync linked the base holds each extract of it.
        var service = Service(tree.Restarted());

        var found = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Twice" }, json: false, Token);
        var outline = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Outline = true }, json: false, Token);
        var view = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Node = "Circle" }, json: false, Token);
        const string Gone = "\n1 file(s) whose extract the graph no longer holds, its declarations in no answer: src/Geometry.cs";

        Assert.Contains(" member public static double Twice(IShape shape) | src/Geometry.cs:", Assert.Single(found.Data), StringComparison.Ordinal);
        Assert.DoesNotContain(Gone, Assert.Single(found.Data), StringComparison.Ordinal);
        Assert.Matches("^base at [0-9a-f]{40}: [0-9]+ file\\(s\\)\n", Assert.Single(outline.Data));
        Assert.DoesNotContain(Gone, Assert.Single(outline.Data), StringComparison.Ordinal);
        Assert.StartsWith("ed480a type public sealed class Circle", Assert.Single(view.Data), StringComparison.Ordinal);
        Assert.DoesNotContain(Gone, Assert.Single(view.Data), StringComparison.Ordinal);
    }

    /// <summary>
    /// A misuse is a usage error (10) told before anything is read - never hidden by a run with no graph (13), said in the
    /// words an agent's call meets - a <c>--relation</c> none of the choices among them; a <c>--page</c> or <c>--depth</c>
    /// that is no JSON number - <c>null</c> among them, never read as no page - is a text, said no integer, and one that is a
    /// number but no whole one is the number as written, said no integer as the number it is (<c>$.page: 2.5</c>).
    /// </summary>
    [Theory]
    [InlineData("relation", "$.relation: \"siblings\" is not one of \"callers\", \"callees\", \"derived\", \"implementations\", \"references\", \"tests\", \"includedBy\", \"styledBy\", \"styles\", \"bases\", \"overrides\", \"overriddenBy\", \"dispatchers\", \"users\", \"uses\", \"readers\", \"reads\", \"parts\", \"tested\": which edge to follow: callers, what calls or makes it, a member a type declares, or a member it overrides or answers; callees, what it calls; derived, the types built on it; implementations, what implements it or answers it for a type; references, what names or makes it, or a member it overrides or answers; tests, the tests that exercise it, a member a type declares, or a member it overrides or answers; includedBy, what imports it or takes it in; styledBy, the rules that style it; styles, what a rule styles; bases, the types it is built on; overrides, what it overrides; overriddenBy, what overrides it; dispatchers, the interface members it answers; users, what reads or writes it, a member a type declares, or a member it overrides or answers; uses, what it reads or writes; readers, what reads the file; reads, the files it reads; parts, the other parts of its declaration; tested, what a test exercises.")]
    [InlineData("depth", "$.depth: 0 is less than 1, the least it may be: how many hops, from 1; 1 where it is left out.")]
    [InlineData("find", "query is empty: the words to match, split at case changes, underscores, digits and dots as a name is.")]
    [InlineData("body", "op 'body' needs symbols: one or more handles, ids or names, none empty")]
    [InlineData("page null", "$.page: \"null\" is not an integer: which page of the answer to give, from 1; the first where it is left out.")]
    [InlineData("page abc", "$.page: \"abc\" is not an integer: which page of the answer to give, from 1; the first where it is left out.")]
    [InlineData("page 2.5", "$.page: 2.5 is not an integer: which page of the answer to give, from 1; the first where it is left out.")]
    [InlineData("depth x", "$.depth: \"x\" is not an integer: how many hops, from 1; 1 where it is left out.")]
    public async Task TheVerb_TellsAMisuse_BeforeItReadsAnyGraph(string misuse, string usage)
    {
        using var tree = await InitialisedTreeAsync();
        var query = misuse switch
        {
            "relation" => new CodebaseGraphQuery("nope", null) { Related = "Total", Relation = "siblings" },
            "depth" => new CodebaseGraphQuery("nope", null) { Related = "Total", Relation = "callers", Depth = "0" },
            "find" => new CodebaseGraphQuery("nope", null) { Find = " " },
            "page null" => new CodebaseGraphQuery("nope", null) { Find = "M", Page = "null" },
            "page abc" => new CodebaseGraphQuery("nope", null) { Find = "M", Page = "abc" },
            "page 2.5" => new CodebaseGraphQuery("nope", null) { Find = "M", Page = "2.5" },
            "depth x" => new CodebaseGraphQuery("nope", null) { Related = "Total", Relation = "callers", Depth = "x" },
            _ => new CodebaseGraphQuery("nope", null) { Body = ["Total", " "] },
        };

        var outcome = await Service(tree).QueryAsync(tree.Tree, query, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

        Assert.Equal((HarnessExit.UsageError, usage), (outcome.ExitCode, outcome.Message));
        Assert.Equal((10, usage), (document["exitCode"]!.GetValue<int>(), document["summary"]!.GetValue<string>()));
        Assert.Null(document["answer"]);
    }

    /// <summary>An <c>--outline</c> of a file the view does not hold says so, and searches for no word of its name.</summary>
    [Fact]
    public async Task TheVerbsOutline_OfAFileTheViewDoesNotHold_SaysSo()
    {
        using var tree = await InitialisedTreeAsync();

        var missing = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Outline = true, OutlineOf = "src/Missing.cs" }, json: false, Token);
        var backslashed = await Service(tree).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Outline = true, OutlineOf = "src\\Missing.cs" }, json: false, Token);

        Assert.Equal("the view holds no file or directory at 'src/Missing.cs'", Assert.Single(missing.Data));
        Assert.Equal("the view holds no file or directory at 'src\\Missing.cs'", Assert.Single(backslashed.Data));
    }

    /// <summary>
    /// Typed in an agent's worktree, the verb reads the main checkout's run with the main checkout's configuration - so what
    /// no graph lists is what the main checkout's configuration says, whatever the worktree's own says.
    /// </summary>
    [Fact]
    public async Task TheVerb_TypedInAnAgentsWorktree_ReadsTheMainCheckoutsRunAndConfiguration()
    {
        using var tree = await InitialisedTreeAsync();
        tree.Write(".worktrees/notes.txt", "A Quagga hides here.\n");
        await tree.CommitAsync(force: ".worktrees/notes.txt");
        var worktree = await tree.WorktreeAsync("ann");
        var config = Path.Combine(worktree, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        File.WriteAllText(config, File.ReadAllText(config).Replace($"\"{Core.Configuration.WorktreeSettings.SeededRoot}\"", "\"elsewhere\"", StringComparison.Ordinal));

        var outcome = await Service(tree).QueryAsync(worktree, new CodebaseGraphQuery("run", null) { Find = "Quagga" }, json: false, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith("no node matched\ntext: no line holds 'Quagga' (whole word, same case)", Assert.Single(outcome.Data), StringComparison.Ordinal);
    }

    /// <summary>
    /// The command's own help says what its --sites option takes - a key path dotted, a name holding a dot or a bracket
    /// quoted in brackets in either quote mark or its names' dots as they are, or a path as .NET's configuration writes
    /// one - as the graph's help does, so a later wording change to the option is held.
    /// </summary>
    [Fact]
    public async Task TheCommandsSitesOption_SaysTheDatumFormsItTakes()
    {
        var help = await CliRunner.RunAsync([CodebaseGraphQueryService.CommandName, "--help"], Token);

        Assert.Equal(HarnessExit.Success, help.ExitCode);
        Assert.Contains(
            Prose.Words(
                "Every place that decides data - a name, a key path (dotted - a name holding a dot or a bracket quoted in "
                + "brackets, A[\"B.C\"] or A['B.C'], or its dots as they are, A.B.C, asking of every key it may mean; or as "
                + ".NET's configuration writes one: A:B, A__B), a diagnostic id, or a quoted literal asked by its value "
                + "alone: what defines, calls, uses, makes, references, inherits, implements or overrides it, every literal "
                + "that holds it and every key it names, with the coverage lines."),
            Prose.Words(help.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every read operation runs on an agent's view - a body read from the agent's worktree, as it holds the file - and none
    /// writes anything of the graph.
    /// </summary>
    [Fact]
    public async Task TheVerb_RunsEveryReadOperationOnAView_FromItsWorktree_WritingNothing()
    {
        using var tree = await InitialisedTreeAsync();
        var worktree = await tree.WorktreeAsync("ann");
        CodebaseGraphTree.WriteIn(worktree, "src/Geometry.cs", File.ReadAllText(Path.Combine(tree.Tree, "src", "Geometry.cs")).Replace("Total([shape, shape])", "Total([shape, shape, shape])", StringComparison.Ordinal));
        await tree.SyncViewAsync("ann", worktree);
        var service = Service(tree);
        var before = Snapshot(tree);

        var body = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Body = ["Twice"] }, json: false, Token);
        var outline = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Outline = true, OutlineOf = "src/Geometry.cs" }, json: false, Token);
        var related = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Related = "Total", Relation = "callers" }, json: false, Token);
        var found = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Find = "Twice" }, json: false, Token);
        var node = await service.QueryAsync(tree.Tree, new CodebaseGraphQuery("run", "ann") { Node = "Twice" }, json: false, Token);

        // Where the view holds none of the file's nodes, the row says what became of the file.
        Assert.True(Assert.Single(body.Data).StartsWith("07ba9a Demo.Geometry.Twice src/Geometry.cs:16-19 #", StringComparison.Ordinal), $"{body.Data[0]}\n{outline.Data[0]}");
        Assert.Contains("\n18\t        return Total([shape, shape, shape]);", Assert.Single(body.Data), StringComparison.Ordinal);
        Assert.StartsWith("outline of src/Geometry.cs (4 declaration(s)):", Assert.Single(outline.Data), StringComparison.Ordinal);
        Assert.StartsWith("callers of 'Demo.Geometry.Total': 2 reference(s) in 2 file(s): ", Assert.Single(related.Data), StringComparison.Ordinal);
        Assert.Contains("\n  Geometry.Twice 18", Assert.Single(related.Data), StringComparison.Ordinal);
        Assert.StartsWith("07ba9a member public static double Twice", Assert.Single(found.Data), StringComparison.Ordinal);
        Assert.StartsWith("07ba9a member public static double Twice", Assert.Single(node.Data), StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(tree));
    }

    /// <summary>The topic says what the tool and the verb do, from the code: the operations' bounds, who is offered the tool, and the verb's exits.</summary>
    [Fact]
    public void TheCodebaseGraphTopic_SaysWhatTheToolAndTheVerbDo()
    {
        var topic = Prose.Words(HelpTopics.Render("codebase-graph"));

        Assert.Contains($"find - the nodes whose name holds the whole of the query, its words in their order: the name itself first, then one that begins with it, then one with it inside, from where a word begins to where one ends - of a query written with its places, the qualified name -; where none does, those whose qualified name, summary and path hold every word of it, best first, and one word of several alone is no answer; generated code after every other, a tie broken by how near the step's own work each is - its context pack or a working set it was given, a file it writes, a file its agent changed, a path or a name its prompt holds - then by id, {CodebaseGraphTool.FindLines} a page;", topic, StringComparison.Ordinal);
        Assert.Contains($"related - the nodes one relation reaches ({string.Join("; ", GraphRelations.Described.Select(relation => $"{relation.Name}, {relation.Meaning}"))}), one hop off by its references, as node gives them, where the relation's nodes name the node in their code - {string.Join(", ", GraphRelations.All.Where(GraphRelations.Names))} -, else by cards; as many hops as asked, from 1, by distance - every node reached gone through and reached once, so a hop that reaches nothing new ends the walk, every other part of a declaration walked as the node itself but by parts;", topic, StringComparison.Ordinal);
        Assert.Contains($"outline - a directory's files, its subdirectories' too, a section for each directory by path - each file one result: its path and its lines with the language that read it, or the state none read it in, and test where it is test code, then each of its top declarations, a type or a member no type or member of the file holds, with what it and the declarations inside it test where the graph's tests edges say so - a file's or a type's declarations, or, with neither, the repository's, the root's own files outlined as a directory's are; {CodebaseGraphTool.OutlineLines} a page;", topic, StringComparison.Ordinal);
        Assert.Contains($"around - a node's place: what it is declared in, outermost first - its file, its namespace, its type - its siblings in the nearest of those, its members, the declarations just before and just after it in its file, and its callers and callees, {CodebaseGraphTool.NodeLinesAKind} of each a page;", topic, StringComparison.Ordinal);
        Assert.Contains($"impact - what a change of a node reaches, by the one walk the change-first pack leads with: what calls or makes it at every distance, what reads or writes it, what names it, what it overrides and what overrides it, its implementations, the interface members that dispatch to it and its derived types, what reads, imports or takes in a file, and every test that reaches any of them - of a type, with what reaches each member it declares, for a type is changed with them - each under the relation whose edge reached it, with how many edges its best path has and that path, nearest first, {CodebaseGraphTool.RelatedLines} of each a page;", topic, StringComparison.Ordinal);
        Assert.Contains($"no answer of a read is cut: each is pages of whole entries (GraphPages), every page's entries within {CodebaseGraphTool.MostCharacters} characters less what the pages reserve - an entry wider than that given in pieces, a page each, each marked with … where it goes on - and a block's head on the page that serves its first line; an answer of more than one page starts with the line 'page k of n', which gives the exact total and how to ask for the next on every page but the last, which says it is the last, and any page is asked with page, from 1, an answer with no header holding all of it; a page past the last is refused with the answer's range, and the totals a header says are counted, never estimated. An edit's answer and a wholeFile's are one page, said once it is done, and neither takes page.", topic, StringComparison.Ordinal);
        Assert.Contains("A step whose graph is tools is offered the tool - the API clients among their own, Claude Code through the engine's tool server - with the read operations, wholeFile only where its reads are narrowed and edit only on the API clients (the probe measured Claude Code takes an Edit after a ranged Read, so an agent that means to change a body reads its lines and Edits them), its schema naming those alone, and query-codebase-graph below runs its read operations by hand.", topic, StringComparison.Ordinal);
        Assert.Contains($"The reads such a step makes already answer from the graph too ('help agent-clients'), so the graph costs it no turn of its own: search_files gives each hit inside a declaration of a file the graph parsed beneath that declaration's name and lines, the innermost that holds it, a range of view_file says first which declarations it is a part of, and where its reads are narrowed a whole view_file of a file the graph parsed over {CodebaseGraphTool.NarrowLines} lines is answered with the file's outline in its place - each declaration checked against the file as it stands, as a body is.", topic, StringComparison.Ordinal);
        Assert.Contains($"The run's repository map is the tree at a glance: a header line - the commit it is of, how many files and declarations the graph holds, and that the graph tool answers for the tree as it is now - the projects and top directories with their counts, then the most central declarations one line each as find gives it, a declaration's centrality the number of files other than its own and a test's whose references bind to it, raised by how its name matches the run's task as find weighs a name's words - the share of the task's words its name holds whole, each weighed by how often the task says it and how rare it is among the view's names, a name that holds them all raised as far as {DssHarness.Core.Codebase.CodebaseGraphQueries.TaskRaise} more such files would raise it - no declaration of a file that declares a test and nothing generated. It is made once for each ground of reads the run's steps share - steps whose read rules are the same share one, and no map lists a declaration of a file its steps may not read - from the base as it stands when the first step of that ground is pushed it or asks the graph tool for a page of it, and never at the start of a step that is pushed none, kept whole in pages, the first in map.md and those after it in map.pages.jsonl, where each begins and then a page a line (map-<a digest of the read rules>.md and map-<the digest>.pages.jsonl for steps whose read rules narrow them) with what it was made from in map.json under the run's graph, made under its own lock so steps that need it together keep one - the second waits for the first's, said every five minutes it lasts - and never made again in the run, a resumed run included - the base moves as folds land and the map does not - paged at whole lines under codebaseGraph.mapTokens ({DssHarness.Core.Codebase.CodebaseGraphShape.DefaultMapTokens} by default; 0 gives no map), no line dropped: page 1 holds the header and the whole lines that fit that size, and ends, where more pages follow, with a line naming which page of how many - what a kept map's count is read from - and its pages are asked of the graph tool's map, from page 1 - the one wording of that line serving every step of the map's ground of reads, with the tool and without it, for the map is one file every step of the ground reads. One that cannot be made or read is said - to a step with the tool as the answer of its ask - and the step goes on without it. A step whose graph is tools is pushed no map: no step with the tool was measured asking it for a page. Every launch of a step whose graph is map that begins a conversation of its own is given it as the <repository-map> part ahead of its context pack, the same bytes for every step that reads alike, so a client that caches a prefix reads it from the cache ('help agent-clients' says where each client sets its marks). A launch that goes on with a stored conversation on the API clients is told, in its one new user message, <codebase-changes> instead: the declarations its view changed since what that conversation was told of them - its pack and every delta after it - moved or changed with their new range and hash, removed - and, where its step pushes its pack, the nodes of its own pack the conversation was not given, every one, told in pages of the step's pack's size, page 1 in the message and each later page by graph's changes with page, a page never too small to hold its first and last lines and a line; never a map or a pack again whole, for a conversation's prefix is never changed, and no earlier message, tool result, map or pack is ever sent changed; a step that pushes no pack, whose conversation holds no declaration of the codebase, is told none. A launch the walk of the step's order moves to another client or provider begins a conversation of its own, and is given what its step pushes, as Claude Code, whose every launch begins one, is. Each launch's first message is a line of the step's graph.jsonl - what of the graph it was pushed and what that cost, or why it was given no pack - and the step's figures are its last launch's, with the pages of the map and the pack its tool was asked for counted apart, the pack's with the nodes its pages listed and how many of them the step then used, counted as the pushed pack's are.", topic, StringComparison.Ordinal);
        Assert.Contains($"{ToolPackage.Command} {CodebaseGraphQueryService.CommandName} <run> runs one of the read operations by hand - --uses <name>... [--also <name>...], --find <query>, --node <symbol>, --related <symbol> --relation <relation> [--depth <n>], --outline [<path, directory or symbol>], --around <symbol>, --impact <symbol>, --body <symbol>... or --sites <data>, any of them with --page <n> - on the run's graph", topic, StringComparison.Ordinal);
        Assert.Contains("--json the same in one document holding the digest of the graph answered from, the page, the pages, the whole answer's total and the page's entries, each with what it counts toward the total, its section's caption and its node. Each call counts its page on the graph as it stands, keeping nothing: a script that reads page after page compares the digest to know they are of one graph.", topic, StringComparison.Ordinal);

        // An agent's call is told every member the schema refuses: the topic names each kind.
        Assert.Contains("An operation given a member it does not read, one the schema does not take - of the wrong type, an array holding other than texts, a relation outside its choices, a whole number below its least or past its most - or missing one it needs, is refused with a usage line.", topic, StringComparison.Ordinal);

        // A person's --relation and --depth are held by the tool's own check, as an agent's are: the topic says so.
        Assert.Contains("held as whole numbers and to the tool's bounds, --relation to its choices, and --relation and --depth to --related, which needs --relation, as an agent's call is, in its words", topic, StringComparison.Ordinal);
        Assert.Contains($"It ends 0, {HarnessExit.Refused} where the run has no graph, and {HarnessExit.UsageError} for a usage error; no host is asked to run it.", topic, StringComparison.Ordinal);
        Assert.Contains($"The page that computes an answer of more than one page keeps its whole result - under the digest of the graph the view answers from, its link result and every file as the view holds it, so the step's own writes move it as a fold does, in {Core.Orchestration.OrchestratorLayout.StepPagesDirectoryName}/ under the step's directory or the side-task's, every result kept for the conversation's life whatever it holds, packed - its one line compressed - and put away when the conversation ends: a step done whose work no later step goes on with, every step of a run that is done - and a later page, a resumed conversation and a step that goes on with the work read pages of that one result, each under the read rules it was computed under; an answer of one page is never kept, and page 1 never reads what was. A later page asked after the graph moved, or with no result of page 1 that reads, is made again on the graph as it stands, and its header says which.", topic, StringComparison.Ordinal);
        Assert.Contains($"searched as search_files searches but in every file whatever it holds and never timed, each path:line with no hash and its line whole, a section of their own, {CodebaseGraphTool.TextHits} of each word a page, all of them paged - nothing left out - and the files it did not read said", topic, StringComparison.Ordinal);

        // The workflow key says the maps as the topic does: one for each ground of reads, each kept in its own file.
        Assert.Contains(
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"mapTokens the size of a page of each of the run's repository maps - made once for each ground of reads the run's steps share - steps whose read rules are the same share one, and no map lists a declaration of a file its steps may not read - from the base as it stands when the first step of that ground is pushed it or asks the graph tool for a page of it, and never at the start of a step that is pushed none, kept whole in pages, the first in map.md and those after it in map.pages.jsonl, where each begins and then a page a line (map-<a digest of the read rules>.md and map-<the digest>.pages.jsonl for steps whose read rules narrow them) under the run's graph, and read as it is by every step of that ground after, no line dropped: the pages after the first kept with it - from 0 to {DssHarness.Core.Codebase.CodebaseGraphShape.MostMapTokens:N0} tokens; 0 asks for no map; absent, {DssHarness.Core.Codebase.CodebaseGraphShape.DefaultMapTokens:N0}"),
            topic,
            StringComparison.Ordinal);
    }

    private static async Task<CodebaseGraphTree> InitialisedTreeAsync(params (string Path, string Text)[] more)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);

        // The verb reads the graph of a run that stands, as every run's graph it answers is one: a run's graph whose run is
        // not there is refused as no orchestrator of that name.
        tree.Harness.RunStands(tree.Run);
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project(CodebaseGraphToolTests.DemoProject, CodebaseGraphTree.RepositoryBuild);

        foreach (var (path, text) in CodebaseGraphToolTests.Demo.Concat(more))
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    /// <summary>
    /// A run is not deleted while a read of its codebase graph is under way: the deletion is refused naming the graph, nothing
    /// changed, and goes through once the read ended - as it does over a name a process that ended left there.
    /// </summary>
    [Fact]
    public async Task ARunWhoseGraphIsRead_IsNotDeleted_UntilTheReadEnded()
    {
        using var tree = await InitialisedTreeAsync();
        var read = await tree.Service.ReadOnlyAsync(tree.Run, null, null, Token);
        var before = Snapshot(tree);

        var refused = await tree.Harness.OrchestratorService.DeleteAsync(tree.Tree, "run", deleteEvidence: true, Token);

        Assert.Equal(
            (HarnessExit.Refused, $"Orchestrator 'run' was not deleted: another command reads its codebase graph in '{tree.Run.GraphDirectory}'. Run this again once that has ended. Nothing was changed."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(before, Snapshot(tree));

        read!.Dispose();
        File.WriteAllText(Path.Combine(tree.Run.GraphSyncsDirectory, "0123456789abcdef0123456789abcdef"), string.Empty);

        var deleted = await tree.Harness.OrchestratorService.DeleteAsync(tree.Tree, "run", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.False(Directory.Exists(tree.Run.Directory));
    }

    /// <summary>
    /// A run that is gone, or made again by its name, between the verb's reading of which run it is and its read of the graph
    /// is refused saying so, and nothing is written of it: the read names itself among the graph's syncs under way only for
    /// the run the verb read.
    /// </summary>
    /// <param name="again">Whether another run was made by the name; else the run is only gone.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunGoneAsItsGraphIsAsked_IsRefused_WithNothingWritten(bool again)
    {
        using var tree = await InitialisedTreeAsync();
        var graph = Substitute.For<ICodebaseGraphService>();
        var before = string.Empty;

        graph.ReadOnlyAsync(Arg.Any<OrchestratorLayout>(), Arg.Any<string?>(), Arg.Any<GraphAgentsWork?>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            File.Delete(tree.Run.RecordFile);

            if (again)
            {
                tree.Harness.RunStands(tree.Run, DateTimeOffset.UnixEpoch.AddTicks(1));
            }

            before = Snapshot(tree);
            return tree.Service.ReadOnlyAsync(call.ArgAt<OrchestratorLayout>(0), call.ArgAt<string?>(1), call.ArgAt<GraphAgentsWork?>(2), call.ArgAt<CancellationToken>(3));
        });

        var outcome = await Service(tree, graph).QueryAsync(tree.Tree, new CodebaseGraphQuery("run", null) { Find = "Twice" }, json: false, Token);

        Assert.Equal(
            (HarnessExit.Refused, again ? OrchestrationReports.AnotherMade("run") : OrchestrationReports.NoOrchestrator("run")),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(before, Snapshot(tree));
    }

    private static CodebaseGraphQueryService Service(CodebaseGraphTree tree, ICodebaseGraphService? graph = null)
        => new(tree.Harness.ContextLoader, tree.Harness.OrchestrationStore, graph ?? tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.Platform, TimeProvider.System, tree.Harness.Output);

    /// <summary>Every file of the run's graph with its bytes and when it was written, so a read that wrote anything is told.</summary>
    private static string Snapshot(CodebaseGraphTree tree)
        => string.Join('\n', Directory.EnumerateFiles(tree.Run.GraphDirectory, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => $"{file} {File.GetLastWriteTimeUtc(file):O} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)))}"));
}
