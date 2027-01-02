using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Space;

namespace DssHarness.Tests;

/// <summary><c>free-disk</c> to a person's own agent: it may list, and only the person, asked by their client, deletes.</summary>
public sealed partial class FreeDiskTests
{
    private const string AsksItsPerson = """{"elicitation":{}}""";

    /// <summary>
    /// The person is asked of each item the agent named, none ticked for them, and what they tick goes, with nothing else: not what
    /// the agent named and they left, nor what it did not name.
    /// </summary>
    [Fact]
    public async Task ADeletionByAnAgent_TakesWhatThePersonTicks_AndNothingElse()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var (ticked, unticked, unnamed) = (scene.OldBuild(), scene.OldBuild(), scene.OldBuild());
        await using var client = await ClientAsync(scene, AsksItsPerson);
        var listing = JsonNode.Parse(await CallAsync(client, 2, FreeDiskTools.ListTool, "{}"))!;
        string Id(string path) => listing["mayGo"]!.AsArray().Single(item => (string?)item!["path"] == path)!["id"]!.GetValue<string>();

        await SendCallAsync(client, 3, FreeDiskTools.DeleteTool, Deleting(listing, Id(ticked), Id(unticked)));
        var asked = JsonNode.Parse(await client.ReplyAsync())!;

        Assert.Equal("elicitation/create", (string?)asked["method"]);
        Assert.Contains("2 item(s)", (string?)asked["params"]!["message"], StringComparison.Ordinal);
        Assert.Contains("This cannot be undone.", (string?)asked["params"]!["message"], StringComparison.Ordinal);
        var form = asked["params"]!["requestedSchema"]!["properties"]!.AsObject();
        Assert.Equal([Id(ticked), Id(unticked)], form.Select(member => member.Key));
        Assert.All(form, member => Assert.Equal(("boolean", false), ((string?)member.Value!["type"], (bool)member.Value["default"]!)));
        Assert.True(Directory.Exists(ticked));

        await client.SendAsync($$"""{"jsonrpc":"2.0","id":"{{(string?)asked["id"]}}","result":{"action":"accept","content":{"{{Id(ticked)}}":true,"{{Id(unticked)}}":false,"{{Id(unnamed)}}":true} } }""");
        _ = await client.ReplyAsync();

        Assert.Equal([false, true, true], new[] { ticked, unticked, unnamed }.Select(Directory.Exists));
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>An agent reads the smaller items of a kind a page a call, of the listing that stands, each with the id a deletion takes; what names no page is said.</summary>
    [Fact]
    public async Task TheItemsOfAKind_AreReadAPageACall()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var builds = Enumerable.Range(0, SpaceDigest.Largest + 5).Select(_ => scene.OldBuild()).ToList();
        await using var client = await ClientAsync(scene, AsksItsPerson);
        var listing = JsonNode.Parse(await CallAsync(client, 2, FreeDiskTools.ListTool, "{}"))!;
        string Asked(string more) => $$"""{"listing":"{{(string?)listing["listing"]}}"{{more}}}""";

        var first = JsonNode.Parse(await CallAsync(client, 3, FreeDiskTools.ListTool, Asked(""","kind":"Build" """)))!;
        var second = JsonNode.Parse(await CallAsync(client, 4, FreeDiskTools.ListTool, Asked($$""","kind":"Build","from":{{(int)first["next"]!}}""")))!;

        Assert.Equal((builds.Count, SpaceDigest.Largest, 5), ((int)first["count"]!, first["items"]!.AsArray().Count, second["items"]!.AsArray().Count));
        Assert.Null(second["next"]);
        Assert.Equal(builds.Order(StringComparer.Ordinal), first["items"]!.AsArray().Concat(second["items"]!.AsArray()).Select(item => (string)item!["path"]!).Order(StringComparer.Ordinal));
        Assert.Contains("a page is asked by", await CallAsync(client, 5, FreeDiskTools.ListTool, Asked(""","kind":"build" """)), StringComparison.Ordinal);
    }

    /// <summary>A person who declines or closes the form, and a client that answers with an error, deletes nothing.</summary>
    /// <param name="response">What the client answers.</param>
    [Theory]
    [InlineData("""
        "result":{"action":"decline"}
        """)]
    [InlineData("""
        "result":{"action":"cancel"}
        """)]
    [InlineData("""
        "result":{"action":"accept","content":{}}
        """)]
    [InlineData("""
        "error":{"code":-32601,"message":"none"}
        """)]
    public async Task WhereThePersonTicksNothing_NothingGoes(string response)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        await using var client = await ClientAsync(scene, AsksItsPerson);
        var listing = JsonNode.Parse(await CallAsync(client, 2, FreeDiskTools.ListTool, "{}"))!;

        await SendCallAsync(client, 3, FreeDiskTools.DeleteTool, Deleting(listing, (string)listing["mayGo"]!.AsArray().Single(item => (string?)item!["path"] == run)!["id"]!));
        var asked = JsonNode.Parse(await client.ReplyAsync())!;
        await client.SendAsync($$"""{"jsonrpc":"2.0","id":"{{(string?)asked["id"]}}",{{response.Trim()}}}""");

        Assert.Equal("Nothing was deleted: the person chose nothing.", Said(await client.ReplyAsync()));
        Assert.True(Directory.Exists(run));
    }

    /// <summary>A client that cannot ask its person deletes nothing, and its agent is given the command the person can type.</summary>
    [Fact]
    public async Task AClientThatCannotAsk_DeletesNothing_AndGivesTheCommandToType()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        await using var client = await ClientAsync(scene, """{}""");
        var listing = JsonNode.Parse(await CallAsync(client, 2, FreeDiskTools.ListTool, "{}"))!;
        var id = (string)listing["mayGo"]!.AsArray().Single(item => (string?)item!["path"] == run)!["id"]!;

        Assert.EndsWith(
            $"dssharness free-disk --listing {(string?)listing["listing"]} --delete {id}",
            await CallAsync(client, 3, FreeDiskTools.DeleteTool, Deleting(listing, id)),
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(run));
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>A path, a word for all, and a member the tool has not are ids of nothing: nobody is asked, and nothing goes.</summary>
    /// <param name="ids">What is given as the ids.</param>
    /// <param name="more">What more is given.</param>
    [Theory]
    [InlineData("""["all"]""", "")]
    [InlineData("""["*"]""", "")]
    [InlineData("[]", "")]
    [InlineData("""["x"]""", """
        ,"path":"/"
        """)]
    public async Task WhatIsNoIdOfTheListing_AsksNobody_AndDeletesNothing(string ids, string more)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        await using var client = await ClientAsync(scene, AsksItsPerson);
        var listing = JsonNode.Parse(await CallAsync(client, 2, FreeDiskTools.ListTool, "{}"))!;

        await SendCallAsync(client, 3, FreeDiskTools.DeleteTool, $$"""{"listing":"{{(string?)listing["listing"]}}","ids":{{ids}}{{more.Trim()}}}""");

        Assert.True((bool)JsonNode.Parse(await client.ReplyAsync())!["result"]!["isError"]!);
        Assert.True(Directory.Exists(run));
    }

    /// <summary>A server under an agent of a run has neither tool.</summary>
    [Fact]
    public async Task UnderAnAgentOfARun_NeitherToolIsServed()
    {
        using var scene = await Scene.MadeAsync(kept: false);

        Assert.Null(await scene.ToolsWith(name => name == AgentChildEnvironment.AgentMarker ? "1" : null).ForAsync(new McpPerson(), "1.0.0", Token));
        Assert.Equal([FreeDiskTools.ListTool, FreeDiskTools.DeleteTool], (await scene.ToolsWith(_ => null).ForAsync(new McpPerson(), "1.0.0", Token))!.Tools.Select(tool => tool.Name));
    }

    private static string Deleting(JsonNode listing, params string[] ids)
        => $$"""{"listing":"{{(string?)listing["listing"]}}","ids":[{{string.Join(',', ids.Select(id => $"\"{id}\""))}}]}""";

    private static async Task<StdioClient> ClientAsync(Scene scene, string capabilities)
    {
        var person = new McpPerson();
        var tools = (await scene.ToolsWith(_ => null).ForAsync(person, "1.0.0", Token))!;
        var client = new StdioClient((input, output, token) => new AgentToolStdio(new AgentToolServer(tools), person).RunAsync(input, output, token));

        await client.SendAsync($$"""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{{capabilities}} } }""");
        _ = await client.ReplyAsync();
        return client;
    }

    private static Task SendCallAsync(StdioClient client, int id, string tool, string arguments)
        => client.SendAsync($$"""{"jsonrpc":"2.0","id":{{id}},"method":"tools/call","params":{"name":"{{tool}}","arguments":{{arguments}} } }""");

    private static async Task<string> CallAsync(StdioClient client, int id, string tool, string arguments)
    {
        await SendCallAsync(client, id, tool, arguments);
        return Said(await client.ReplyAsync());
    }

    private static string Said(string reply) => (string)JsonNode.Parse(reply)!["result"]!["content"]![0]!["text"]!;
}
