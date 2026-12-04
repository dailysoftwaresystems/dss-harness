using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// What the engine answers a call Claude Code asks it about: each tool's call read as the action it is and decided by the
/// agent's policy - the very answer the policy gives, never one of the decider's own - a tool the launch was not given or
/// whose calls the engine cannot read refused by name, and a call that does not name what its action needs refused; the
/// one table that reads what a call of Claude Code's own tools is of; and which tools a launch is given.
/// </summary>
public sealed class ClaudeToolDeciderTests : IDisposable
{
    /// <summary>
    /// Every tool of Claude Code's own the table reads, given here as no launch is given them, so the decider's reading of
    /// each - a stored stream's call, a skill's allowed tool - is pinned whatever a launch takes.
    /// </summary>
    private static readonly IReadOnlyList<string> All = [.. ClaudeCodeTools.Table.SelectMany(row => row.Tools).Select(tool => tool.Name)];

    private readonly TempDirectory _temp = new();

    private readonly string _worktree;

    private readonly string _outside;

    private readonly string _slot;

    private readonly AgentPolicy _policy;

    public ClaudeToolDeciderTests()
    {
        _worktree = Directory.CreateDirectory(_temp.Combine("tree")).FullName;
        _outside = Directory.CreateDirectory(_temp.Combine("outside")).FullName;
        _slot = Directory.CreateDirectory(_temp.Combine("slot")).FullName;
        _policy = new AgentPolicy(
            new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())),
            new HostPlatform(),
            PolicyGrounds.Of(_worktree, [_worktree], [_worktree], [_slot], [], []));
    }

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each tool's call is the action its input names, and its answer is the policy's own for that action: a read's
    /// file, a search's path (the working directory where it names none), a write's and an edit's file, a notebook's,
    /// and a command whole.
    /// </summary>
    [Fact]
    public void EachToolsCall_IsTheActionItsInputNames_AndItsAnswerIsThePolicys()
    {
        var inside = Path.Combine(_worktree, "a.txt");
        var away = Path.Combine(_outside, "b.txt");

        foreach (var (tool, member, path, decide) in new (string, string, string, Func<string, AgentPolicyAnswer>)[]
        {
            ("Read", "file_path", inside, _policy.Read),
            ("Read", "file_path", away, _policy.Read),
            ("Read", "file_path", Path.Combine(_slot, "API_KEY"), _policy.Read),
            ("Grep", "path", _slot, _policy.Search),
            ("Glob", "path", inside, _policy.Search),
            ("Write", "file_path", away, _policy.Write),
            ("Edit", "file_path", inside, _policy.Write),
            ("NotebookEdit", "notebook_path", away, _policy.Write),
            ("Bash", "command", "sudo make install", _policy.Run),
            ("Bash", "command", "make test", _policy.Run),
        })
        {
            Assert.Equal(decide(path), Decide(tool, new JsonObject { [member] = path }));
        }

        Assert.IsType<AgentPolicyAnswer.Denied>(Decide("Write", new JsonObject { ["file_path"] = away, ["content"] = "x" }));
        Assert.Equal(AgentPolicyAnswer.Allow, Decide("Read", new JsonObject { ["file_path"] = inside }));
    }

    /// <summary>A search that names no path searches the working directory, and is decided as a search of it.</summary>
    [Fact]
    public void ASearchThatNamesNoPath_IsASearchOfTheWorkingDirectory()
    {
        Assert.Equal(AgentPolicyAnswer.Allow, Decide("Grep", new JsonObject { ["pattern"] = "x" }));
        Assert.Equal(_policy.Search(_slot), ClaudeToolDecider.Decide(_policy, All, "Glob", new JsonObject { ["pattern"] = "*" }, _slot));
        Assert.IsType<AgentPolicyAnswer.Denied>(ClaudeToolDecider.Decide(_policy, All, "Glob", new JsonObject { ["pattern"] = "*" }, _slot));
    }

    /// <summary>
    /// A search over a directory a credential slot lies beneath reads the slot, so it is refused, where a read of the
    /// directory itself names nothing in it.
    /// </summary>
    [Fact]
    public void ASearchOverADirectoryHoldingASlot_IsRefused_AReadOfItIsNot()
    {
        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(Decide("Grep", new JsonObject { ["path"] = _temp.Path, ["pattern"] = "KEY" }));

        Assert.Equal("the credential slots", denied.Rule);
        Assert.IsType<AgentPolicyAnswer.Denied>(Decide("Glob", new JsonObject { ["path"] = _temp.Path, ["pattern"] = "**" }));
        Assert.Equal(AgentPolicyAnswer.Allow, _policy.Read(_temp.Path));
    }

    /// <summary>A tool the launch was not given is refused by name, naming what it was given, whatever its input.</summary>
    [Fact]
    public void AToolTheLaunchWasNotGiven_IsRefusedByName()
    {
        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(
            ClaudeToolDecider.Decide(_policy, ["Read", "Grep"], "Write", new JsonObject { ["file_path"] = Path.Combine(_worktree, "a.txt") }, _worktree));

        Assert.Equal(ClaudeToolDecider.ToolsRule, denied.Rule);
        Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        Assert.Equal("'Write' is no tool this agent was given; it was given: Read, Grep", denied.Reason);

        var none = Assert.IsType<AgentPolicyAnswer.Denied>(ClaudeToolDecider.Decide(_policy, [], "Read", null, _worktree));
        Assert.EndsWith("it was given: none", none.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tool the launch was given but whose calls the engine cannot read is refused all the same. Claude Code's own
    /// web tools are readable - their row names what a call is of, decided as a web action - for a side-task's launch
    /// alone; a step's launch is given them never.
    /// </summary>
    [Fact]
    public void AToolWhoseCallsTheEngineCannotRead_IsRefused()
    {
        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(
            ClaudeToolDecider.Decide(_policy, ["Agent", "WebFetch"], "Agent", new JsonObject { ["prompt"] = "x" }, _worktree));

        Assert.Equal(ClaudeToolDecider.ToolsRule, denied.Rule);
        Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        Assert.Equal("'Agent' is a tool whose calls this tool cannot read, so none of them runs", denied.Reason);

        Assert.Equal(AgentPolicyAnswer.Allow, ClaudeToolDecider.Decide(_policy, ["WebFetch"], "WebFetch", new JsonObject { ["url"] = "https://example.com" }, _worktree));
        Assert.Equal(AgentPolicyAnswer.Allow, ClaudeToolDecider.Decide(_policy, ["WebSearch"], "WebSearch", new JsonObject { ["query"] = "polymorphism" }, _worktree));
    }

    /// <summary>
    /// A call that does not name what its action needs - no member, an empty one, one that is not text, or no input
    /// object at all - is refused naming the member, for nothing runs that the engine could not see whole.
    /// </summary>
    [Fact]
    public void ACallThatDoesNotNameWhatItsActionNeeds_IsRefused()
    {
        foreach (var input in new JsonNode?[]
        {
            null,
            new JsonObject(),
            new JsonObject { ["command"] = "" },
            new JsonObject { ["command"] = 3 },
            new JsonObject { ["command"] = new JsonArray("make") },
            new JsonArray("make"),
        })
        {
            var denied = Assert.IsType<AgentPolicyAnswer.Denied>(Decide("Bash", input));

            Assert.Equal("a call of 'Bash' that names no command cannot be decided, so it does not run", denied.Reason);
            Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        }

        Assert.Equal(
            "a call of 'NotebookEdit' that names no notebook_path cannot be decided, so it does not run",
            Assert.IsType<AgentPolicyAnswer.Denied>(Decide("NotebookEdit", new JsonObject { ["file_path"] = "a" })).Reason);
    }

    /// <summary>
    /// What a call is of is one answer for the decision and for the denial that names it: the member its tool's row names,
    /// the working directory for a search that names no path, nothing for a call that names none or a tool no table names.
    /// Claude Code's own web tools - a side-task's alone - name theirs as any tool's row does.
    /// </summary>
    [Fact]
    public void WhatACallIsOf_IsTheMemberItsToolsRowNames()
    {
        Assert.Equal("make test", ClaudeToolDecider.SubjectOf("Bash", new JsonObject { ["command"] = "make test", ["description"] = "x" }, _worktree));
        Assert.Equal("n.ipynb", ClaudeToolDecider.SubjectOf("NotebookEdit", new JsonObject { ["notebook_path"] = "n.ipynb" }, _worktree));
        Assert.Equal(_worktree, ClaudeToolDecider.SubjectOf("Grep", new JsonObject { ["pattern"] = "x" }, _worktree));
        Assert.Equal("src", ClaudeToolDecider.SubjectOf("Glob", new JsonObject { ["pattern"] = "*", ["path"] = "src" }, _worktree));
        Assert.Null(ClaudeToolDecider.SubjectOf("Read", new JsonObject { ["path"] = "a" }, _worktree));
        Assert.Null(ClaudeToolDecider.SubjectOf("Agent", new JsonObject { ["prompt"] = "x" }, _worktree));
        Assert.Equal("https://example.com", ClaudeToolDecider.SubjectOf("WebFetch", new JsonObject { ["url"] = "https://example.com" }, _worktree));
        Assert.Equal("polymorphism", ClaudeToolDecider.SubjectOf("WebSearch", new JsonObject { ["query"] = "polymorphism" }, _worktree));

        foreach (var (_, tools) in ClaudeCodeTools.Table)
        {
            Assert.All(tools, tool => Assert.Equal(tool, ClaudeCodeTools.Find(tool.Name)?.Tool));
        }

        Assert.All(ClaudeCodeTools.OwnWeb, tool => Assert.Equal((AgentCapability.Web, tool), ClaudeCodeTools.Find(tool.Name)));
    }

    /// <summary>
    /// The one table: each capability names its own tools, each once; no tool that starts agents, loads skills, asks a
    /// person or plans is in it, nor the tool an answer arrives by; and the web names none of Claude Code's. No launch is
    /// given a tool of the table: <c>--tools</c> names a side-task's own web tools alone, or none; and the reporter is given
    /// the engine's tool server's tools that read.
    /// </summary>
    [Fact]
    public void TheTable_GivesEachCapabilityItsOwnTools_AndNoLaunchIsGivenOne()
    {
        var named = ClaudeCodeTools.Table.SelectMany(row => row.Tools).Select(tool => tool.Name).ToList();

        Assert.Equal(named.Count, named.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Enum.GetValues<AgentCapability>(), ClaudeCodeTools.Table.Select(row => row.Capability));
        Assert.Empty(named.Intersect(ClaudeCodeTools.NeverOffered, StringComparer.Ordinal));
        Assert.DoesNotContain(ClaudeCodeTools.StructuredOutput, named);
        Assert.Empty(ClaudeCodeTools.Table.Single(row => row.Capability == AgentCapability.Web).Tools);

        Assert.Equal(["Read", "Grep", "Glob", "Write", "Edit", "NotebookEdit", "Bash"], All);
        Assert.Empty(ClaudeCodeTools.Of(AgentPolicyGround.EveryCapability));
        Assert.Empty(ClaudeCodeTools.Of([AgentCapability.Read, AgentCapability.Write, AgentCapability.Run], ownWeb: true));
        Assert.Empty(ClaudeCodeTools.Of([AgentCapability.Web]));
        Assert.Equal(["WebFetch", "WebSearch"], ClaudeCodeTools.Of([AgentCapability.Web], ownWeb: true));
        Assert.Equal(["WebFetch", "WebSearch"], ClaudeCodeTools.Of(AgentPolicyGround.EveryCapability, ownWeb: true));
        Assert.Equal(["mcp__dssharness__view_file", "mcp__dssharness__find_files", "mcp__dssharness__search_files", "mcp__dssharness__read_result", "mcp__dssharness__git_history", "mcp__dssharness__harness_read"], ClaudeCodeTools.Reporter);
    }

    /// <summary>
    /// The engine's tool server's tools, as Claude Code names them: every tool of the tool runtime - its file tools, its
    /// reads and the web's - and the run's graph and leg tools, each the runtime's name behind the server's prefix; a
    /// step's are every one the runtime offers it - its search where it has a source, the file tools of its read and write,
    /// and no tool by run alone, which gives the leg tools where the repository declares legs. A retired tool's served
    /// name is still read as the runtime's name of it, for an earlier release's streams hold it.
    /// </summary>
    [Fact]
    public void TheServersTools_AreEveryToolOfTheRuntime_ByTheServersNames()
    {
        Assert.Equal(
            [
                AgentTools.ViewFile, AgentTools.FindFiles, AgentTools.SearchFiles, AgentTools.ReadResult, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.CreateFile, AgentTools.ReplaceInFile,
                AgentTools.InsertInFile, AgentTools.CreateDirectory, AgentTools.DeleteFile, AgentTools.DeleteDirectory, AgentTools.MovePath,
                AgentTools.WebFetch, AgentTools.WebSearch, AgentGraphSupport.ToolName, AgentMeasureSupport.ToolName,
                AgentLegCalls.BuildToolName, AgentLegCalls.RunRunnerToolName,
            ],
            ClaudeCodeTools.ServerTools);
        Assert.DoesNotContain("run_command", ClaudeCodeTools.ServerTools);
        Assert.Contains(AgentTools.ViewFile, ClaudeCodeTools.ServerTools);
        Assert.Contains(AgentTools.WebFetch, ClaudeCodeTools.ServerTools);
        Assert.Equal("mcp__dssharness__web_search", ClaudeCodeTools.ServedName(AgentTools.WebSearch));
        Assert.Equal("mcp__dssharness__graph", ClaudeCodeTools.ServedName(AgentGraphSupport.ToolName));
        Assert.Equal("mcp__dssharness__measure", ClaudeCodeTools.ServedName(AgentMeasureSupport.ToolName));
        Assert.Equal(AgentTools.WebFetch, ClaudeCodeTools.ServedAs("mcp__dssharness__web_fetch"));
        Assert.Equal(AgentGraphSupport.ToolName, ClaudeCodeTools.ServedAs("mcp__dssharness__graph"));
        Assert.Equal(AgentMeasureSupport.ToolName, ClaudeCodeTools.ServedAs("mcp__dssharness__measure"));
        Assert.Equal(AgentTools.ViewFile, ClaudeCodeTools.ServedAs("mcp__dssharness__view_file"));
        Assert.Equal("run_command", ClaudeCodeTools.ServedAs("mcp__dssharness__run_command"));
        Assert.Null(ClaudeCodeTools.ServedAs("mcp__dssharness__no_such_tool"));
        Assert.Null(ClaudeCodeTools.ServedAs("mcp__other__web_fetch"));
        Assert.Null(ClaudeCodeTools.ServedAs("web_fetch"));
        Assert.Null(ClaudeCodeTools.ServedAs("WebFetch"));

        Assert.Equal(["mcp__dssharness__view_file", "mcp__dssharness__find_files", "mcp__dssharness__search_files", "mcp__dssharness__read_result", "mcp__dssharness__git_history", "mcp__dssharness__harness_read"], ClaudeCodeTools.ServedOf(AgentCapability.Read));
        Assert.Empty(ClaudeCodeTools.ServedOf(AgentCapability.Run));
        Assert.Equal(
            [AgentTools.ViewFile, AgentTools.FindFiles, AgentTools.SearchFiles, AgentTools.ReadResult, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.CreateFile, AgentTools.ReplaceInFile, AgentTools.InsertInFile, AgentTools.CreateDirectory, AgentTools.DeleteFile, AgentTools.DeleteDirectory, AgentTools.MovePath],
            ClaudeCodeTools.FileTools);

        var ground = PolicyGrounds.Of(_worktree, [_worktree], [_worktree], [], [], []);
        var search = new AgentWebSearch([WebSearchFixtures.Source("alpha", """{ "kind": "json-api", "url": "https://alpha.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }""")], 60, new Dictionary<string, DssHarness.Core.Web.Search.WebSearchKey>());
        Assert.Equal(
            [AgentTools.CreateDirectory, AgentTools.CreateFile, AgentTools.DeleteDirectory, AgentTools.DeleteFile, AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.InsertInFile, AgentTools.MovePath, AgentTools.ReadResult, AgentTools.ReplaceInFile, AgentTools.SearchFiles, AgentTools.ViewFile, AgentTools.WebFetch],
            ClaudeCodeTools.Served(AgentTools.Offered(ground, new AgentToolOffer())));
        Assert.Equal(
            [AgentTools.CreateDirectory, AgentTools.CreateFile, AgentTools.DeleteDirectory, AgentTools.DeleteFile, AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.InsertInFile, AgentTools.MovePath, AgentTools.ReadResult, AgentTools.ReplaceInFile, AgentTools.SearchFiles, AgentTools.ViewFile, AgentTools.WebFetch, AgentTools.WebSearch],
            ClaudeCodeTools.Served(AgentTools.Offered(ground, new AgentToolOffer { WebSearch = search })));
        Assert.Equal(
            [AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile],
            ClaudeCodeTools.Served(AgentTools.Offered(ground with { Capabilities = [AgentCapability.Read] }, new AgentToolOffer { WebSearch = search })));
        Assert.Equal(
            [AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile],
            ClaudeCodeTools.Served(AgentTools.Offered(ground with { Capabilities = [AgentCapability.Read, AgentCapability.Run] }, new AgentToolOffer())));
    }

    /// <summary>
    /// A call of the engine's tool server the launch was given is allowed as asked - its tool decides each thing it does as
    /// it runs - and one it was not given is refused by name, as every tool is.
    /// </summary>
    [Fact]
    public void ACallOfTheServer_IsAllowedAsAsked_WhereTheLaunchWasGivenIt()
    {
        var given = All.Append("mcp__dssharness__web_fetch").ToList();

        Assert.IsType<AgentPolicyAnswer.Allowed>(ClaudeToolDecider.Decide(_policy, given, "mcp__dssharness__web_fetch", new JsonObject { ["url"] = "https://example.test/" }, _worktree));
        Assert.IsType<AgentPolicyAnswer.Allowed>(ClaudeToolDecider.Decide(_policy, given, "mcp__dssharness__web_fetch", null, _worktree));
        Assert.Equal(
            ClaudeToolDecider.ToolsRule,
            Assert.IsType<AgentPolicyAnswer.Denied>(ClaudeToolDecider.Decide(_policy, given, "mcp__dssharness__web_search", new JsonObject { ["query"] = "x" }, _worktree)).Rule);
        Assert.Contains(
            "is a tool whose calls this tool cannot read",
            Assert.IsType<AgentPolicyAnswer.Denied>(ClaudeToolDecider.Decide(_policy, [.. given, "mcp__other__web_fetch"], "mcp__other__web_fetch", null, _worktree)).Reason,
            StringComparison.Ordinal);
    }

    private AgentPolicyAnswer Decide(string tool, JsonNode? input)
        => ClaudeToolDecider.Decide(_policy, All, tool, input, _worktree);
}
