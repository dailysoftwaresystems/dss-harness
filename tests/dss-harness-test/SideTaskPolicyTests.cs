using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Web.Search;

namespace DssHarness.Tests;

/// <summary>
/// The side-task's policy: everything a person's own session could do over the main tree, every limit of a run's
/// dropped - and each thing that stays, kept. Each limit it drops is pinned by the same call a step's policy refuses
/// being allowed here; each thing it keeps, by its still being refused, by its rule and its whole reason.
/// </summary>
public sealed class SideTaskPolicyTests
{
    /// <summary>The side-task's policy over a tree of its own, with the policy the tool builds for it, and its Claude Code directory.</summary>
    private static (AgentPolicy Policy, string Main, string Claude) Policy(PlatformId platform = PlatformId.Linux, IReadOnlyList<AgentRestriction>? restrictions = null, IReadOnlyList<string>? webDomains = null)
    {
        var main = new TempDirectory();
        var claude = new TempDirectory();
        var harness = Path.Combine(main.Path, ".harness-config");

        foreach (var slot in HarnessLayout.SecretSlots)
        {
            Directory.CreateDirectory(Path.Combine(main.Path, slot));
        }

        var config = new HarnessConfig
        {
            Worktrees = new WorktreeSettings(),
            AgentPolicy = new AgentPolicyConfig
            {
                Restrictions = [.. (restrictions ?? []).Select(one => one.Text)],
                WebDomains = [.. (webDomains ?? [])],
            },
        };
        var layout = new HarnessLayout(main.Path, main.Path);
        var ground = SideTaskPolicy.Ground(layout, config, new DssHarness.Core.Agents.Isolation.HiddenGround([claude.Path], [], []));

        return (new AgentPolicy(new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())), HostDoubles.Platform(platform), ground), main.Path, claude.Path);
    }

    /// <summary>The same call over a step's ground - a reason step's own shape, restricted as a test says.</summary>
    private static AgentPolicy StepPolicy(PlatformId platform = PlatformId.Linux, IReadOnlyList<string>? restrictions = null, IReadOnlyList<string>? webDomains = null, string? worktree = null, string? main = null, string? work = null, string? claude = null)
    {
        var tree = worktree ?? new TempDirectory().Path;
        var step = new WorkflowStep { Name = "s", Type = "reason", Restrictions = restrictions ?? [] };
        var workspace = new AgentWorkspace(
            worktree is null ? null : tree,
            work ?? Path.Combine(tree, "work"),
            main ?? tree,
            [],
            worktree is null ? main ?? tree : tree,
            Path.Combine(main ?? tree, ".orchestrators", "r1"));

        var config = new HarnessConfig { Worktrees = new WorktreeSettings(), AgentPolicy = new AgentPolicyConfig { Restrictions = [], WebDomains = [.. (webDomains ?? [])] } };

        return new AgentPolicy(
            new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())),
            HostDoubles.Platform(platform),
            AgentStepGround.Of(config, null, step, workspace, webSearchGiven: webDomains is null, new DssHarness.Core.Agents.Isolation.HiddenGround([claude ?? new TempDirectory().Path], [], [])));
    }

    /// <summary>
    /// Every restriction list is dropped: the same <c>Read</c> rule that refuses a step's agent - the configuration's,
    /// a definition's, a step's - allows the side-task's, for the main tree is its own to work over as the person's is.
    /// </summary>
    [Fact]
    public void EveryRestrictionListIsDropped_TheSameCallAStepIsRefused_IsAllowedHere()
    {
        using var main = new TempDirectory();
        var rule = new AgentRestriction("Read(notes/**)", AgentPolicySource.Config);
        var (side, _, _) = Policy(restrictions: [rule]);
        var step = StepPolicy(restrictions: ["Read(notes/**)"], main: main.Path, worktree: Path.Combine(main.Path, "w"));

        Assert.Equal(AgentPolicyAnswer.Allow, side.Read("notes/a.md"));

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(step.Read("notes/a.md"));

        Assert.Equal("Read(notes/**)", denied.Rule);
        Assert.Equal(AgentPolicySource.Agent, denied.Source);
    }

    /// <summary>The worktree rules and the protected paths are off: the files they keep a step from, the side-task writes.</summary>
    [Fact]
    public void TheWorktreeRulesAndProtectedPathsAreOff_TheFilesTheyGuardAStepFrom_TheSideTaskWrites()
    {
        var (side, main, _) = Policy();
        using var worktree = new TempDirectory();
        var step = StepPolicy(main: main, worktree: worktree.Path);

        Assert.Equal(AgentPolicyAnswer.Allow, side.Write(".harness-config/config.json"));
        Assert.Equal(AgentPolicyAnswer.Allow, side.Write(".vscode/settings.json"));
        Assert.Equal(AgentPolicyAnswer.Allow, side.Write(".claude/settings.json"));
        Assert.Equal(AgentPolicyAnswer.Allow, side.Write("package.json"));
        Assert.Equal(AgentPolicyAnswer.Allow, side.Write("src/Program.cs"));

        // The step writes its own worktree's files; the worktree rules keep it from these two.
        Assert.Equal(AgentPolicyAnswer.Allow, step.Write("src/Program.cs"));
        Assert.Equal(
            ["Write(.harness-config/config.json)", "Write(.vscode)"],
            new[] { ".harness-config/config.json", ".vscode/settings.json" }.Select(path => Assert.IsType<AgentPolicyAnswer.Denied>(step.Write(path)).Rule));
    }

    /// <summary>
    /// Git's own files stay refused, whatever the protected paths say: they are written by git's verbs and this tool's,
    /// never by an agent's file tool.
    /// </summary>
    [Fact]
    public void GitsOwnFilesStayRefused_ToTheFileTools()
    {
        var (side, _, _) = Policy();

        foreach (var path in new[] { ".git/config", ".git/HEAD", "sub/.git/objects/x" })
        {
            var denied = Assert.IsType<AgentPolicyAnswer.Denied>(side.Write(path));

            Assert.Equal(AgentPolicy.GitsOwnRule, denied.Rule);
            Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        }
    }

    /// <summary>
    /// A folder of the main tree that holds a <c>.git</c> of its own - a repository's directory, a worktree's file - is another
    /// checkout: no write and no delete below it, at any depth, naming it and the option that lets it be edited; while what
    /// lies beside it, a submodule the tree records and a checkout the person named are edited, though not another checkout
    /// inside one of those. A step's agent, whose tree is its own, is not held by it. Red where the decision does not ask
    /// what stands above a path (AgentPolicy.InAnotherCheckout).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherCheckoutInTheMainTree_IsNotEdited_UnlessItIsASubmoduleOrThePersonNamedIt(bool worktree)
    {
        using var main = new TempDirectory();

        foreach (var at in new[] { "open", "lib", "lib/inner", "tools/named" })
        {
            var git = Path.Combine(Directory.CreateDirectory(main.Combine(at.Split('/'))).FullName, ".git");

            if (worktree)
            {
                File.WriteAllText(git, "gitdir: /elsewhere/.git/worktrees/w\n");
            }
            else
            {
                Directory.CreateDirectory(git);
            }
        }

        var files = new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var side = new AgentPolicy(
            files,
            HostDoubles.Platform(PlatformId.Linux),
            SideTaskPolicy.Ground(
                new HarnessLayout(main.Path, main.Path),
                new HarnessConfig { Worktrees = new WorktreeSettings() },
                DssHarness.Core.Agents.Isolation.HiddenGround.None,
                editable: ["lib", "tools/named"]));

        foreach (var (path, checkout) in new[] { ("open/x.txt", "open"), ("open/deep/new/x.txt", "open"), ("lib/inner/x.txt", "lib/inner") })
        {
            foreach (var answer in new[] { side.Write(path), side.Delete(path, untracked: true) })
            {
                var denied = Assert.IsType<AgentPolicyAnswer.Denied>(answer);

                Assert.Equal((AgentPolicy.OtherCheckoutsRule, AgentPolicySource.Builtin), (denied.Rule, denied.Source));
                Assert.Contains($"lies in '{checkout}', which holds a .git of its own in the main tree", denied.Reason, StringComparison.Ordinal);
                Assert.EndsWith($"'dssharness run-side-task --resume <task> --edit-checkout {checkout}'", denied.Reason, StringComparison.Ordinal);
            }

            Assert.Equal(AgentPolicyAnswer.Allow, side.Read(path));
        }

        foreach (var path in new[] { "x.txt", "opened/x.txt", "tools/x.txt", "lib/x.txt", "lib/deep/x.txt", "tools/named/x.txt" })
        {
            Assert.Equal(AgentPolicyAnswer.Allow, side.Write(path));
        }

        Assert.Equal(AgentPolicyAnswer.Allow, StepPolicy(worktree: main.Path).Write("open/x.txt"));
    }

    /// <summary>
    /// The tool's own state is written only by its verbs: the records a run and a side-task keep are no agent's to
    /// write, the side-task's own records among them, by its file tools.
    /// </summary>
    [Fact]
    public void TheToolsOwnStateIsWrittenOnlyByItsVerbs_ByNoFileTool()
    {
        var (side, _, _) = Policy();

        foreach (var path in new[]
        {
            ".orchestrators/r1/flow.json",
            ".side-tasks/2026-10-19-143201-add-a-source/task.json",
            ".side-tasks/2026-10-19-143201-add-a-source/stream.jsonl",
            ".m/m1/file.txt",
            ".legs/l1/file.txt",
        })
        {
            Assert.Equal("the tool's own state", Assert.IsType<AgentPolicyAnswer.Denied>(side.Write(path)).Rule);
        }
    }

    /// <summary>
    /// Every credential slot of the main checkout stays no agent's to read or write - each of the layout's five, not the
    /// agents' key slot alone - and so does every Claude Code directory the side-task's clients use.
    /// </summary>
    [Fact]
    public void EveryCredentialSlotAndTheClaudeDirectoriesStayNoAgentsToRead()
    {
        var (side, main, claude) = Policy();

        foreach (var slot in HarnessLayout.SecretSlots)
        {
            var file = $"{slot}/held";
            var full = Path.Combine(main, slot.Replace('/', Path.DirectorySeparatorChar), "held");

            foreach (var refused in new[] { side.Read(file), side.Write(file) })
            {
                var denied = Assert.IsType<AgentPolicyAnswer.Denied>(refused);

                Assert.Equal("the credential slots", denied.Rule);
                Assert.Equal($"'{full}' is a credential slot of this tool: no file tool of an agent reads or writes one", denied.Reason);
            }
        }

        var inClaude = Path.Combine(claude, "settings.json");
        var claudeDenied = Assert.IsType<AgentPolicyAnswer.Denied>(side.Read(inClaude));

        Assert.Equal("the Claude Code directories", claudeDenied.Rule);
        Assert.Equal($"'{inClaude}' lies in a Claude Code directory this run reads: no file tool of an agent reads or writes one", claudeDenied.Reason);
    }

    /// <summary>
    /// The web is the whole of it: no allow list of pages holds the side-task's agent - a page of any host is read -
    /// and the web search it is given holds every source turned on with no bound of a run's on it; a source the
    /// configuration turned off is never asked.
    /// </summary>
    [Fact]
    public void TheWebIsTheWholeOfIt_AnyAddress_EverySourceTurnedOn_NoBound()
    {
        var (side, _, _) = Policy();
        var step = StepPolicy(webDomains: ["example.com"]);

        Assert.Equal(AgentPolicyAnswer.Allow, side.Web("https://anywhere.example.org/page"));
        Assert.IsType<AgentPolicyAnswer.Denied>(step.Web("https://anywhere.example.org/page"));

        var sources = WebSearchSourceTests.Sources(configured: 3, off: "feed1");
        var search = SideTaskPolicy.WebSearch(sources, new Dictionary<string, WebSearchKey>());

        Assert.Equal([.. sources.All.Where(source => source.Name != "feed1").Select(source => source.Name)], search.Sources.Select(source => source.Name));
        Assert.Contains(sources.All, source => source.Name == "feed1");
        Assert.Equal(int.MaxValue, search.MaxPerStep);
    }

    /// <summary>
    /// The side-task's graph tool is held to the side-task's own policy, as a step's is held to its step's: a node in a file
    /// its reads do not reach - here under a Claude Code directory - is left out of what the tool finds, and an edit of it
    /// is refused as one of a file its reads do not reach, the file as it was; a file the policy lets it write is edited.
    /// </summary>
    [Fact]
    public async Task TheSideTasksGraphTool_IsHeldToTheSideTasksOwnPolicy()
    {
        const string Secret = "namespace Demo;\n\npublic static class Secret\n{\n    public static int Code()\n    {\n        return 7;\n    }\n}\n";
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/hidden/Secret.cs", Secret));
        using var graph = new SideTaskGraph(tree.Service, tree.Harness.FileSystem, tree.Harness.Platform, tree.Harness.GitClient, tree.Store, TimeProvider.System, tree.Layout, SideTaskLayout.Of(tree.Layout, "one"), new() { Worktrees = new() { Root = tree.WorktreesRoot } });
        await graph.OpenAsync(TestContext.Current.CancellationToken);
        var hidden = Path.Combine(tree.Tree, "src", "hidden");
        var ground = SideTaskPolicy.Ground(tree.Layout, new HarnessConfig { Worktrees = new WorktreeSettings() }, new DssHarness.Core.Agents.Isolation.HiddenGround([hidden], [], []));
        var tool = graph.Support(ground)!.Tool!;
        var operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: true, narrow: false);

        var found = await tool.RunAsync(System.Text.Json.Nodes.JsonNode.Parse("""{"op":"find","query":"Code"}""")!.AsObject(), operations, TestContext.Current.CancellationToken);

        Assert.Matches("^no node matched\\n1 node\\(s\\) left out: in files your reads do not reach\\ntext: no line holds 'Code' \\(whole word, same case\\)\\n\\[[0-9]+ file\\(s\\) you may not read were left out\\]$", found.Text);

        var edited = await tool.RunAsync(
            System.Text.Json.Nodes.JsonNode.Parse("""{"op":"edit","symbol":"Demo.Secret.Code","hash":"#00000000","text":"    public static int Code() => 8;"}""")!.AsObject(),
            operations,
            TestContext.Current.CancellationToken);

        Assert.Equal(DssHarness.Core.Agents.Runtime.GraphToolOutcome.Answered, edited.Outcome);
        Assert.StartsWith("'Demo.Secret.Code' is in a file your reads do not reach", edited.Text, StringComparison.Ordinal);
        Assert.Equal(Secret, File.ReadAllText(Path.Combine(hidden, "Secret.cs")));

        // What the tool may write is what the side-task's policy may write: a file it may write is edited.
        var twice = await tool.RunAsync(
            System.Text.Json.Nodes.JsonNode.Parse("""{"op":"edit","symbol":"Twice","hash":"#aac0401c","text":"    public static double Twice(IShape shape) => 0;"}""")!.AsObject(),
            operations,
            TestContext.Current.CancellationToken);

        Assert.Equal(DssHarness.Core.Agents.Runtime.GraphToolOutcome.Wrote, twice.Outcome);
    }

    /// <summary>
    /// The side-task's graph is synced by each write of its agent - its sync's record naming the side-task and the tool that
    /// wrote, never its opening - and its tool answers from the view the sync left.
    /// </summary>
    [Fact]
    public async Task TheSideTasksGraph_IsSyncedByEachWriteOfItsAgent_ItsRecordNamingTheWrite()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var layout = SideTaskLayout.Of(tree.Layout, "one");
        using var graph = new SideTaskGraph(tree.Service, tree.Harness.FileSystem, tree.Harness.Platform, tree.Harness.GitClient, tree.Store, TimeProvider.System, tree.Layout, layout, new() { Worktrees = new() { Root = tree.WorktreesRoot } });
        await graph.OpenAsync(TestContext.Current.CancellationToken);
        var support = graph.Support(SideTaskPolicy.Ground(tree.Layout, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!;
        tree.Write("src/Added.cs", "namespace Demo;\n\npublic static class Added\n{\n    public static int One()\n    {\n        return 1;\n    }\n}\n");

        support.Behind!.Wrote(DssHarness.Core.Agents.Runtime.AgentGraphWrite.Of("create_file", Path.Combine(tree.Tree, "src", "Added.cs")));
        await support.Behind.UpToDateAsync(TestContext.Current.CancellationToken);

        var line = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllLines(layout.AsGraph.GraphSyncFile)[^1])!;
        Assert.Equal("the side-task 'one': create_file", line["why"]!.GetValue<string>());

        var found = await support.Tool!.RunAsync(
            System.Text.Json.Nodes.JsonNode.Parse("""{"op":"find","query":"Added"}""")!.AsObject(),
            DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: true, narrow: false),
            TestContext.Current.CancellationToken);

        Assert.Contains(" public static class Added | src/Added.cs:3-9 #", found.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The side-task's graph answers keep their pages with its records - <c>graph-pages/</c> under the side-task's own
    /// directory, as a step's are under its step's - so its later page is a page of the one result its first page counted.
    /// </summary>
    [Fact]
    public async Task TheSideTasksGraphPages_AreKeptUnderItsOwnDirectory_AndItsLaterPageReadsThem()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Hub.cs", CodebaseGraphToolTests.HubFile(30)));
        var layout = SideTaskLayout.Of(tree.Layout, "one");
        using var graph = new SideTaskGraph(tree.Service, tree.Harness.FileSystem, tree.Harness.Platform, tree.Harness.GitClient, tree.Store, TimeProvider.System, tree.Layout, layout, new() { Worktrees = new() { Root = tree.WorktreesRoot } });
        await graph.OpenAsync(TestContext.Current.CancellationToken);
        var tool = graph.Support(SideTaskPolicy.Ground(tree.Layout, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!.Tool!;
        var operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: true, narrow: false);

        var first = await tool.RunAsync(System.Text.Json.Nodes.JsonNode.Parse("""{"op":"find","query":"M"}""")!.AsObject(), operations, TestContext.Current.CancellationToken);
        var second = await tool.RunAsync(System.Text.Json.Nodes.JsonNode.Parse("""{"op":"find","query":"M","page":2}""")!.AsObject(), operations, TestContext.Current.CancellationToken);

        Assert.Equal("page 1 of 2 · 30 results · ask again with page: 2 for the next", first.Text.Split('\n')[0]);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(layout.Directory, DssHarness.Core.Orchestration.OrchestratorLayout.StepPagesDirectoryName)));
        Assert.Equal("page 2 of 2 · the last", second.Text.Split('\n')[0]);
    }
}

/// <summary>The web-search sources a policy test builds: the configuration's own, as many as a test says.</summary>
file static class WebSearchSourceTests
{
    /// <summary>Sources resolved from a configuration naming <paramref name="configured"/> feeds, over the built-in template's, one turned off where a test names it.</summary>
    public static WebSearchSources Sources(int configured, string? off = null)
    {
        var entries = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal);

        for (var at = 0; at < configured; at++)
        {
            var entry = new System.Text.Json.Nodes.JsonObject
            {
                ["kind"] = "feed",
                ["address"] = $"https://example.org/{at}/feed.xml",
            };

            if ($"feed{at}" == off)
            {
                entry["enabled"] = false;
            }

            entries[$"feed{at}"] = System.Text.Json.JsonSerializer.SerializeToElement(entry);
        }

        return WebSearchSources.Of(
            new HarnessConfig { AgentWebSearch = new AgentWebSearchConfig { Sources = entries } },
            WebSearchKinds.OfThisBuild);
    }
}
