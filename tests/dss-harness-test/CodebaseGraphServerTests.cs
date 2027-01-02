using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Help;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// <c>query-codebase-graph --serve</c>: the checkout's own graph served to a person's agent over standard input and output -
/// one tool, its read operations alone, each call answered as the verb answers it.
/// </summary>
public sealed class CodebaseGraphServerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The server gives one tool, <c>graph</c>, its read operations alone, and answers a call as the verb does, of the files as
    /// they stand at each call; no graph is made before a call that needs one; an operation that writes and a misuse are errors
    /// the model reads. Nothing but the replies is on its output, and it ends as its input does.
    /// </summary>
    [Fact]
    public async Task TheServer_AnswersEachCallAsTheVerbDoes_OfTheFilesAsTheyStand()
    {
        using var tree = await CheckoutGraphTests.CheckoutAsync();
        CommandOutcome? ended = null;
        await using var client = new StdioClient(async (input, output, token) => ended = await Server(tree).ServeAsync(tree.Tree, new CodebaseGraphQuery(null, null), json: false, input, output, token));

        await client.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""", """{"jsonrpc":"2.0","method":"notifications/initialized"}""", """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var greeted = JsonNode.Parse(await client.ReplyAsync())!["result"]!;
        var tool = Assert.Single(JsonNode.Parse(await client.ReplyAsync())!["result"]!["tools"]!.AsArray())!;

        Assert.Equal(("2025-06-18", "4.5.6"), (greeted["protocolVersion"]!.GetValue<string>(), greeted["serverInfo"]!["version"]!.GetValue<string>()));
        Assert.Equal("graph", tool["name"]!.GetValue<string>());
        // The verb's read operations, as the tool's own list has them; which they are, CodebaseGraphToolTests holds.
        string[] read = [.. CodebaseGraphTool.Read.Select(CodebaseGraphTool.NameOf)];
        Assert.Equal(read, tool["inputSchema"]!["properties"]!["op"]!["enum"]!.AsArray().Select(op => op!.GetValue<string>()));

        var misused = await CalledAsync(client, 3, """{"op":"find"}""");
        Assert.True(misused.Error);
        Assert.StartsWith("op 'find' needs query: ", misused.Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(CheckoutGraph.LayoutOf(tree.Tree).GraphDirectory));

        var alpha = await CalledAsync(client, 4, """{"op":"find","query":"Alpha"}""");
        Assert.Equal((false, Assert.Single((await CheckoutGraphTests.FindAsync(tree, "Alpha", json: false)).Data)), alpha);

        tree.Write("src/beta.toy", "class Beta\n");
        var beta = await CalledAsync(client, 5, """{"op":"find","query":"Beta"}""");
        Assert.Equal((false, Assert.Single((await CheckoutGraphTests.FindAsync(tree, "Beta", json: false)).Data)), beta);
        Assert.Contains("src/beta.toy", beta.Text, StringComparison.Ordinal);

        Assert.Equal(
            (true, $"op 'edit' is not one this step may use: {string.Join(", ", read)}"),
            await CalledAsync(client, 6, """{"op":"edit","symbol":"Beta","hash":"0","text":"gone"}"""));

        Assert.Equal([], await client.EndAsync());
        Assert.Equal((HarnessExit.Success, true), (ended!.ExitCode, ended.Quiet));
        Assert.Equal("class Beta\n", File.ReadAllText(Path.Combine(tree.Tree, "src", "beta.toy")));
    }

    /// <summary>
    /// The first call of a client that asked for its progress says how many files of the checkout are read, of how many, while
    /// they are; its answer is the verb's own, with nothing of the progress in it, and is the last line written. Red where the
    /// graph's reading tells nothing.
    /// </summary>
    [Fact]
    public async Task TheFirstCall_SaysHowManyFilesAreRead_WhereTheClientAskedForItsProgress()
    {
        using var tree = await CheckoutGraphTests.CheckoutAsync();
        using var seen = new ManualResetEventSlim();
        tree.WithFiles(new HeldRead(tree.Harness.FileSystem, "alpha.toy", seen, Token));
        await using var client = new StdioClient((input, output, token) => Server(tree).ServeAsync(tree.Tree, new CodebaseGraphQuery(null, null), json: false, input, output, token));

        await client.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"graph","arguments":{"op":"find","query":"Alpha"},"_meta":{"progressToken":"t"}}}""");
        var told = new List<JsonNode> { JsonNode.Parse(await client.ReplyAsync())! };
        seen.Set();

        while (told[^1]["id"] is null)
        {
            told.Add(JsonNode.Parse(await client.ReplyAsync())!);
        }

        var notified = told.SkipLast(1).ToList();
        Assert.Matches("^reading the codebase: [0-9]+ of [0-9]+ files$", (string?)notified[0]["params"]!["message"]);
        Assert.All(notified, one => Assert.Equal(("notifications/progress", "t"), ((string?)one["method"], (string?)one["params"]!["progressToken"])));
        var progress = notified.Select(one => one["params"]!["progress"]!.GetValue<long>()).ToList();
        Assert.Equal(progress.Distinct().Order(), progress);
        Assert.Equal(Assert.Single((await CheckoutGraphTests.FindAsync(tree, "Alpha", json: false)).Data), (string?)told[^1]["result"]!["content"]![0]!["text"]);
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>A file system whose read of one file waits until it is let go.</summary>
    private sealed class HeldRead(IFileSystem inner, string name, ManualResetEventSlim seen, CancellationToken token) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
        {
            if (path.EndsWith(name, StringComparison.Ordinal))
            {
                seen.Wait(token);
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>What a call met is its answer, an error the model reads, and the server stands for the next call.</summary>
    [Fact]
    public async Task ACallThatFails_IsAnsweredWithWhy_AndTheNextIsAnswered()
    {
        using var tree = await CheckoutGraphTests.CheckoutAsync();
        var graph = Substitute.For<ICodebaseGraphService>();
        graph.SyncAsync(Arg.Any<CodebaseGraphSync>(), Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromException<CodebaseGraphSynced>(DssHarness.Core.Git.GitFailure.Of("git could not list the tree.")),
            call => tree.Service.SyncAsync(call.Arg<CodebaseGraphSync>(), call.Arg<CancellationToken>()));
        graph.CheckAsync(Arg.Any<CodebaseGraphSync>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => tree.Service.CheckAsync(call.Arg<CodebaseGraphSync>(), call.Arg<IReadOnlyList<string>>(), call.Arg<CancellationToken>()));
        await using var client = new StdioClient((input, output, token) => Server(tree, graph).ServeAsync(tree.Tree, new CodebaseGraphQuery(null, null), json: false, input, output, token));

        Assert.Equal((true, "graph failed: git could not list the tree."), await CalledAsync(client, 1, """{"op":"find","query":"Alpha"}"""));
        Assert.Contains("src/alpha.toy", (await CalledAsync(client, 2, """{"op":"find","query":"Alpha"}""")).Text, StringComparison.Ordinal);
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>
    /// A server keeps the graph as large as its checkout: after each call of an edited file no extract is left that the
    /// manifest does not name and no process stands as one that holds the graph; after them all the graph is at most twice
    /// one made fresh of the same files. Red where the server holds the graph between its calls, which keeps every sweep off.
    /// </summary>
    [Fact]
    public async Task AServer_LeavesNothingOfAnEarlierEdit()
    {
        using var tree = await CheckoutGraphTests.CheckoutAsync();
        var graph = CheckoutGraph.LayoutOf(tree.Tree);
        await using var client = new StdioClient((input, output, token) => Server(tree).ServeAsync(tree.Tree, new CodebaseGraphQuery(null, null), json: false, input, output, token));

        for (var edit = 1; edit <= 12; edit++)
        {
            tree.Write("src/alpha.toy", $"class Alpha{edit}\n");
            Assert.Contains("src/alpha.toy", (await CalledAsync(client, edit, $$"""{"op":"find","query":"Alpha{{edit}}"}""")).Text, StringComparison.Ordinal);

            Assert.Equal(
                tree.Store.ReadGraphManifest(graph)!.Files.Values.Select(entry => entry.Extract).OfType<string>().Select(graph.GraphExtractFile).Order(StringComparer.Ordinal),
                Directory.EnumerateFiles(graph.GraphExtractsDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            Assert.False(tree.Store.GraphInUse(graph));
        }

        Assert.Equal([], await client.EndAsync());
        var kept = Size();
        Directory.Delete(graph.GraphDirectory, recursive: true);
        await CheckoutGraphTests.FindAsync(tree.Restarted(), "Alpha12", json: false);

        Assert.InRange(kept, 1, 2 * Size());

        long Size() => new DirectoryInfo(graph.GraphDirectory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
    }

    /// <summary><c>--serve</c> is given alone: beside a run, an operation, a page or --json it is a usage error, and nothing is served.</summary>
    [Fact]
    public async Task TheServer_IsAskedForAlone()
    {
        const string Alone = "--serve is given alone: it serves the checkout's own graph, and each call names its operation";
        using var tree = await CheckoutGraphTests.CheckoutAsync();
        using var replies = new MemoryStream();

        foreach (var (query, json) in new[]
        {
            (new CodebaseGraphQuery("run", null), false),
            (new CodebaseGraphQuery(null, null) { Outline = true }, false),
            (new CodebaseGraphQuery(null, null) { Page = "2" }, false),
            (new CodebaseGraphQuery(null, null), true),
        })
        {
            var outcome = await Server(tree).ServeAsync(tree.Tree, query, json, Stream.Null, replies, Token);
            Assert.Equal((HarnessExit.UsageError, Alone), (outcome.ExitCode, outcome.Message));
        }

        Assert.Empty(replies.ToArray());
    }

    /// <summary>
    /// The command line serves over its own streams: with its input closed it ends 0 with nothing on standard output, what it
    /// says - under --verbose too - said on standard error, where the graph is kept among it. Red where the session writes a
    /// line of its own to a channel.
    /// </summary>
    [Fact]
    public async Task TheCommandLine_ServesOverItsOwnStreams_NothingElseOnStandardOutput()
    {
        using var tree = await CheckoutGraphTests.CheckoutAsync();

        var ended = await CliRunner.RunAsync(["query-codebase-graph", "--serve", "--verbose", "-C", tree.Tree], Token);

        CliRunner.ExitedWith(HarnessExit.Success, ended);
        Assert.Equal(string.Empty, ended.StandardOutput);
        Assert.Contains($"query-codebase-graph: graph: {Path.Combine(tree.Tree, ".harness-config", "graph")}", ended.StandardError, StringComparison.Ordinal);
    }

    /// <summary>Help and the README give the one line that registers the server, as the code spells it, and say where the graph is kept.</summary>
    [Fact]
    public void HelpAndTheReadme_SayHowTheServerIsRegistered()
    {
        Assert.Equal("claude mcp add --transport stdio dssharness -- dssharness query-codebase-graph --serve", CodebaseGraphServer.Registration);

        var topic = Prose.Words(HelpTopics.Render("codebase-graph"));
        var readme = Prose.Words(Prose.Document("README.md"));

        Assert.Contains(CodebaseGraphServer.Registration, topic, StringComparison.Ordinal);
        Assert.Contains("query-codebase-graph with no run asks the same of the checkout it is typed in, by a graph of its own: kept in .harness-config/graph/ of that checkout", topic, StringComparison.Ordinal);
        Assert.Contains(CodebaseGraphServer.Registration, readme, StringComparison.Ordinal);
        Assert.Contains("Its graph is kept in its own `.harness-config/graph/`, which ignores itself; a linked worktree keeps one of its own.", readme, StringComparison.Ordinal);
    }

    private static CodebaseGraphServer Server(CodebaseGraphTree tree, ICodebaseGraphService? graph = null)
        => new(tree.Harness.ContextLoader, graph ?? tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.Platform, new RunningToolDouble("4.5.6"), tree.Harness.Output);

    /// <summary>One call of the graph tool answered: whether it is an error, and its text.</summary>
    private static async Task<(bool Error, string Text)> CalledAsync(StdioClient client, int id, string arguments)
    {
        await client.SendAsync("""{"jsonrpc":"2.0","id":""" + $"{id}" + ""","method":"tools/call","params":{"name":"graph","arguments":""" + arguments + "}}");
        var reply = JsonNode.Parse(await client.ReplyAsync())!;
        Assert.Equal(id, reply["id"]!.GetValue<int>());
        return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }
}
