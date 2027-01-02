using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>create-agent, seed-agent and refresh-agent: an agent's record, worktree and seed, and what it is handed later.</summary>
public sealed class AgentServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// An agent is made with its record, its worktree below its orchestrator's directory, its work, plans and rows directories,
    /// and a seed holding the main tree's uncommitted state, each path with its digest; the base is the commit it was made from.
    /// </summary>
    [Fact]
    public async Task AnAgent_IsMadeWithItsWorktreeRecordAndSeed()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "untracked.txt", "u\n");

        var worktree = await kit.CreateAgentAsync("ag", session: "abc123");
        var record = kit.Record("ag");
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.Equal(AgentStates.Live, record.State);
        Assert.Equal("o1/ag", record.Worktree);
        Assert.Equal("model-b", record.Model);
        Assert.Equal("abc123", record.Session);
        Assert.Equal(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token), record.Base);
        Assert.Equal(["a.txt", "untracked.txt"], seed.Paths.Keys.Order(StringComparer.Ordinal));
        Assert.False(seed.Empty);
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.True(Directory.Exists(kit.Layout.WorkDirectory("ag")));
        Assert.True(Directory.Exists(kit.Layout.PlansDirectory("ag")));
        Assert.True(Directory.Exists(kit.Layout.RowsDirectory("ag")));
        Assert.Contains(kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("ag")), entry => entry.Command == AgentService.CreateCommand && entry.Outcome == nameof(HarnessExit.Success));
    }

    /// <summary>--empty hands the agent nothing and records that it was handed nothing.</summary>
    [Fact]
    public async Task AnEmptySeed_HandsNothing_AndSaysSo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");

        var worktree = await kit.CreateAgentAsync("ag", empty: true);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(seed.Empty);
        Assert.Empty(seed.Paths);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// The orchestrator's limit is the most agents with a worktree at once: the next is refused, naming those that have
    /// one, and a deleted agent frees its place.
    /// </summary>
    [Fact]
    public async Task TheOrchestratorsLimit_RefusesTheNextAgent_UntilOneIsDeleted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 1);
        await kit.CreateAgentAsync("first");

        var refused = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "second", "model-b", false, null, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("Orchestrator 'o1' already has 1 open agent(s), its limit: first.", refused.Message);
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("second")));

        Assert.True((await kit.DeleteAsync("first", apply: true, discard: true)).Succeeded);
        await kit.CreateAgentAsync("second");
    }

    /// <summary>
    /// Whoever makes an agent by hand is held to the limit as the run is: an agent its older issue paused, and one of a use that
    /// counts its own, count in none of it, and the refusal and the listing name each beside those that do. Red where either is
    /// counted, by the one or by the other.
    /// </summary>
    [Fact]
    public async Task TheOrchestratorsLimit_CountsNoAgentThatIsPaused_NorOneAUseCountsItself()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 3);

        foreach (var agent in new[] { "paused", "part", "first" })
        {
            await kit.CreateAgentAsync(agent);
        }

        static FlowStepRecord Maker(string agent) => new(agent, agent, false, nameof(FlowInstanceState.Done), 1, 1, [], [], "create-agent") { Made = agent };
        kit.Harness.OrchestrationStore.WriteFlow(
            kit.Layout,
            new FlowFile(2, "o1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [Maker("paused") with { WaitsOn = ["'think' to go on"] }, Maker("part") with { OwnPool = true }, Maker("first")], [], DateTimeOffset.UnixEpoch));

        await kit.CreateAgentAsync("second");
        await kit.CreateAgentAsync("third");
        var refused = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "fourth", "model-b", false, null, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("Orchestrator 'o1' already has 3 open agent(s), its limit: first, second, third; paused beside them, and not counted: paused. Delete one with ", refused.Message);
    }

    /// <summary>
    /// Run again, create-agent records the session and nothing else; another model is refused, and a deleted agent's name
    /// is never used again.
    /// </summary>
    [Fact]
    public async Task RunAgain_CreateAgentRecordsOnlyTheSession()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");

        var session = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", false, "sess-1", Token);
        var model = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-c", false, null, Token);

        Assert.True(session.Succeeded, OrchestrationKit.Describe(session));
        Assert.Equal("sess-1", kit.Record("ag").Session);
        Assert.Equal(HarnessExit.Refused, model.ExitCode);

        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);

        var reused = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", false, null, Token);

        Assert.Equal(HarnessExit.Refused, reused.ExitCode);
        Assert.Contains("an agent's name is never used twice", reused.Message);

        // Refused, each is a line of the orchestrator's log, as every refusal of create-agent is.
        Assert.Equal(
            new[] { model.Message, reused.Message },
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("o1")).Where(line => line.ExitCode == HarnessExit.Refused).Select(line => line.Message));
    }

    /// <summary>An agent is never named as its orchestrator, nor made for an orchestrator that does not exist.</summary>
    [Fact]
    public async Task AnAgentNamedAsItsOrchestrator_OrOfNoOrchestrator_IsRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var named = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "o1", "model-b", false, null, Token);
        var none = await Assert.ThrowsAsync<HarnessException>(() => kit.Harness.AgentService.CreateAsync(kit.Main, "o2", "ag", "model-b", false, null, Token));

        Assert.Equal(HarnessExit.UsageError, named.ExitCode);
        Assert.Equal(HarnessExit.Refused, none.ExitCode);
        Assert.StartsWith("No orchestrator named 'o2'.", none.Message);
    }

    /// <summary>A worktree that cannot be made makes no agent: its place is given back, and its directory is gone.</summary>
    [Fact]
    public async Task AnAgentWhoseWorktreeCannotBeMade_LeavesNothingBehind()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Worktree("ag"), "squatter.txt", "here first\n");

        var refused = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", false, null, Token);

        Assert.False(refused.Succeeded);
        Assert.EndsWith("No agent was created.", refused.Message);
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("ag")));
    }

    /// <summary>
    /// An agent whose worktree cannot be made gives its place back by asking it again right before it goes: where a link
    /// stands there by then, nothing is removed, and the answer says so in the link's refusal. Red where the place taken is
    /// deleted by the answer it was taken with (AgentService.GiveBack).
    /// </summary>
    [Fact]
    public async Task APlaceALinkWasPutAt_IsNotGivenBackThroughIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Worktree("ag"), "squatter.txt", "here first\n");
        var link = kit.Layout.AgentDirectory("ag");

        // The link is put there once the making of the worktree asks git, which every refusal of it comes after.
        var making = false;
        var agents = kit.Harness.Agents(
            new LinkOnceArmed(kit.Harness.FileSystem, link, () => making),
            kit.Harness.AnchorRegistryService,
            new InterceptingGitClient(kit.Harness.GitClient) { BeforeEveryCall = () => making = File.Exists(kit.Layout.AgentRecordFile("ag")) });

        var refused = await agents.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", false, null, Token);

        Assert.False(refused.Succeeded);
        Assert.EndsWith("No agent was created.", refused.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"the place taken for agent 'ag', '{link}', was not given back: No agent of 'o1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. Nothing was read, "
                + "written or run through it; remove the link, or put the agent's directory back in its place.",
            refused.Details ?? []);
        Assert.True(File.Exists(kit.Layout.AgentRecordFile("ag")));
    }

    /// <summary>
    /// create-agent asks the agent's place under the orchestrator's lock: a link put there after the command first looked is
    /// refused (13), naming it, with nothing listed or made through it - no directory of the agent's, no record. Red where the
    /// place is asked before the lock is taken (AgentService.CreateAsync), whose directories are then made before the store
    /// refuses its record.
    /// </summary>
    [Fact]
    public async Task ALinkPutAtTheNameBeforeTheLock_RefusesCreateAgent_NothingMade()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var link = kit.Layout.AgentDirectory("ag");
        var files = new LinkUnderTheLock(kit.Harness.FileSystem, link, kit.Layout.RecordFile);
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var refused = (await agents.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", Empty: false, Session: null, ReadsOnly: true), Token)).Outcome;

        var said = $"Agent 'ag' of 'o1' was not created: No agent of 'o1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. "
            + "Nothing was read, written or run through it; remove the link, or put the agent's directory back in its place. Nothing was created.";

        Assert.Equal((HarnessExit.Refused, said), (refused.ExitCode, refused.Message));
        Assert.Equal(
            (AgentService.CreateCommand, HarnessExit.Refused, said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile(OrchestrationKit.Orchestrator)) is [.., var last] ? (last.Command, last.ExitCode, last.Message) : default);
        Assert.False(Directory.Exists(kit.Layout.WorkDirectory("ag")));
        Assert.False(Directory.Exists(kit.Layout.PlansDirectory("ag")));
        Assert.False(Directory.Exists(link));
    }

    /// <summary>
    /// The real file system, save that what stands at <paramref name="link"/> is told a link once it was looked at and
    /// <paramref name="record"/>, the orchestrator's own, was read after that: a link put there before the lock's own read.
    /// </summary>
    private sealed class LinkUnderTheLock(IFileSystem inner, string link, string record) : PassThroughFileSystem(inner)
    {
        private bool _looked;
        private bool _stands;

        public override Stream OpenRead(string path)
        {
            _stands |= _looked && Is(path, record);
            return base.OpenRead(path);
        }

        public override PathKind KindOf(string path)
        {
            if (!Is(path, link))
            {
                return base.KindOf(path);
            }

            _looked = true;
            return _stands ? PathKind.Link : base.KindOf(path);
        }

        public override string ResolveLinks(string path) => _stands && Is(path, link) ? path + LinkOnceArmed.EndSuffix : base.ResolveLinks(path);

        private static bool Is(string path, string named)
            => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(named)), StringComparison.Ordinal);
    }

    /// <summary>
    /// seed-agent refuses an agent holding changes of its own, whose files the copies would overwrite, unless forced; an
    /// empty seed copies nothing and needs no force.
    /// </summary>
    [Fact]
    public async Task SeedingAgain_RefusesAnAgentWithChangesOfItsOwn_UnlessForced()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
        var empty = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: true, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("already holds 1 changed path(s) of its own - b.txt -", refused.Message);
        Assert.True(empty.Succeeded, OrchestrationKit.Describe(empty));
        Assert.True(kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Empty);

        var forced = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        Assert.True(forced.Succeeded, OrchestrationKit.Describe(forced));
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>
    /// refresh-agent copies the main tree's changed files under a path into a live agent - a dry run until --apply - and
    /// records them as handed to it, so its fold leaves them out; one the agent edited is refused.
    /// </summary>
    [Fact]
    public async Task Refreshing_CopiesTheMainTreesChanges_AndTheFoldLeavesThemOut()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nregistry row\n");
        OrchestrationKit.Write(kit.Main, "docs/new.md", "new\n");

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal(["  docs/new.md", "  docs/x.md"], dry.Details);
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("x\nregistry row\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var fold = await kit.FoldAsync("ag", apply: false);

        Assert.True(fold.Succeeded, OrchestrationKit.Describe(fold));
        Assert.Contains("2 inherited path(s) left out; 0 path(s) are its own:", fold.Details!);

        OrchestrationKit.Write(worktree, "docs/x.md", "x\nagent's own\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nanother row\n");

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("changed 1 of the path(s) to refresh - docs/x.md -", refused.Message);
        Assert.Equal("x\nagent's own\n", OrchestrationKit.Read(worktree, "docs/x.md"));
    }

    /// <summary>With no path named, refresh-agent refreshes the directory the anchor registries are kept in.</summary>
    [Fact]
    public async Task Refreshing_WithNoPath_RefreshesTheRegistriesDirectory()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var written = await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main,
            new Core.Anchors.AnchorWriteRequest("D-TEST-REFRESH-ROW", "P2", "a row applied while the agent works"),
            dryRun: false,
            Token);
        Assert.True(written.Written);

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under(), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Contains("D-TEST-REFRESH-ROW", OrchestrationKit.Read(worktree, written.To.RelativePath));
    }

    /// <summary>refresh-agent never puts back a file the agent deleted: copying the main tree's over it would undo the deletion unseen.</summary>
    [Fact]
    public async Task Refreshing_NeverUndoesAnAgentsDeletion()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        File.Delete(Path.Combine(worktree, "docs", "x.md"));
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nregistry row\n");

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("changed 1 of the path(s) to refresh - docs/x.md -", refused.Message);
        Assert.False(File.Exists(Path.Combine(worktree, "docs", "x.md")));
    }

    /// <summary>
    /// A symbolic link among what an agent would be handed is refused before its worktree is made, in create's own words, and
    /// recorded in the orchestrator's log as every other answer of it: nothing is left behind. Red where create lets the
    /// hand-over's refusal out raw (AgentService.CreateAsync), unrecorded.
    /// </summary>
    [Fact]
    public async Task ALinkAmongWhatAnAgentWouldBeHanded_IsRefusedBeforeAnythingIsMade()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(kit.Main, "linked.txt"), Path.Combine(kit.Main, "a.txt")));
        const string Said = "Agent 'ag' of 'o1' was not created: 'linked.txt' is a symbolic link, which is never handed to an agent as the file it leads to: commit it, "
            + "or remove it, first. Nothing was handed over. Nothing was created.";

        var refused = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);

        Assert.Equal((HarnessExit.Refused, Said), (refused.ExitCode, refused.Message));
        Assert.Equal(
            (AgentService.CreateCommand, HarnessExit.Refused, Said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("o1")) is [.., var last] ? (last.Command, last.ExitCode, last.Message) : default);
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("ag")));
        Assert.False(Directory.Exists(kit.Worktree("ag")));
    }

    /// <summary>
    /// Whatever ends create-agent before it makes anything is its own refusal, in the code of what it met, and recorded in the
    /// orchestrator's log as every other answer of it, the agent's place given back: the run lock's file that cannot be written
    /// (16), a place the walk cannot see past (13, carried on), git that cannot say what the main tree's HEAD records as a
    /// submodule, or cannot list its worktrees (20), and a link at the agent's own place, there as it begins or put there as
    /// its place is taken (13), which is left as it is. Red where any is let out raw, unrecorded (AgentService.CreateAsync).
    /// </summary>
    /// <param name="met">What it meets.</param>
    [Theory]
    [InlineData("lock")]
    [InlineData("place")]
    [InlineData("submodules")]
    [InlineData("worktrees")]
    [InlineData("link")]
    [InlineData("link meanwhile")]
    public async Task WhateverEndsCreateAgentBeforeItMakesAnything_IsItsOwnRefusal_Recorded(string met)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var asked = DssHarness.Core.Git.GitFailure.Of("git could not answer.");
        var ended = await EndedBeforeItWritesAsync(kit, met);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var at = kit.Layout.AgentDirectory("ag");
        var linked = false;

        void Link()
        {
            if (!linked)
            {
                linked = true;
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                TestLinks.DirectoryLink(at, elsewhere);
            }
        }

        if (met == "link")
        {
            Link();
        }

        var git = met switch
        {
            // Asked as git's worktrees are listed, never raised: the link is put there then, before the place is taken.
            "link meanwhile" => new InterceptingGitClient(kit.Harness.GitClient)
            {
                ListWorktreesFailure = asked,
                ListWorktreesFailsWhen = () =>
                {
                    Link();
                    return false;
                },
            },
            "submodules" => new InterceptingGitClient(kit.Harness.GitClient) { ListEntriesFailure = asked },
            "worktrees" => new InterceptingGitClient(kit.Harness.GitClient) { ListWorktreesFailure = asked },
            _ => null,
        };
        var agents = kit.Harness.Agents(ended.Disk, kit.Harness.AnchorRegistryService, git);

        var refused = await agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);
        var (code, why) = linked ? (HarnessExit.Refused, Assert.Throws<HarnessException>(() => kit.Layout.AgentPlaceAt(kit.Harness.FileSystem, "ag")).Message)
            : git is null ? (ended.Code, ended.Why())
            : (asked.ExitCode, asked.Message);
        var said = $"Agent 'ag' of 'o1' was not created: {why} Nothing was created.";

        Assert.Equal((code, said, met == "place"), (refused.ExitCode, refused.Message, refused.StoppedPartWay is { Untold: not null }));
        Assert.Equal(
            (AgentService.CreateCommand, code, said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("o1")) is [.., var last] ? (last.Command, last.ExitCode, last.Message) : default);
        Assert.Equal((linked, false), (Directory.Exists(at), Directory.Exists(kit.Worktree("ag"))));
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    /// <summary>
    /// Whatever ends seed-agent or refresh-agent before it writes anything is the verb's own refusal, as create-agent's is, by
    /// the one rule of the three, in the code of what it met, and recorded in the agent's log: the run lock's file that cannot
    /// be written (16), a place the walk cannot see past (13, carried on), and git that cannot say whether the agent's worktree
    /// is one of the repository's (20) - or in the orchestrator's, where the agent's record is not read: a link at its place
    /// (13). Red where either verb lets it out raw or unrecorded, or answers git's failure as a refusal (AgentService.SeedAsync,
    /// AgentService.RefreshAsync, AgentService.HandedToAsync, AgentWorktrees.StandingAsync).
    /// </summary>
    /// <param name="verb">The verb.</param>
    /// <param name="met">What it meets.</param>
    [Theory]
    [InlineData("seed", "lock")]
    [InlineData("seed", "place")]
    [InlineData("refresh", "lock")]
    [InlineData("refresh", "place")]
    [InlineData("seed", "link")]
    [InlineData("refresh", "link")]
    [InlineData("seed", "git")]
    [InlineData("refresh", "git")]
    public async Task WhateverEndsASeedOrARefreshBeforeItWrites_IsTheVerbsOwnRefusal_Recorded(string verb, string met)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var ended = await EndedBeforeItWritesAsync(kit, met);

        // The agent is found first: the place is met from its weighing on.
        if (ended.Disk is TreeUntold untold)
        {
            untold.Armed = false;
        }

        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            BeforeReadStatus = _ =>
            {
                if (ended.Disk is TreeUntold place)
                {
                    place.Armed = true;
                }
            },
            LocationFailure = directory => met == "git" && directory == kit.Worktree("ag") ? DssHarness.Core.Git.GitFailure.Of("git could not answer.") : null,
        };

        if (met == "link")
        {
            Directory.Move(kit.Layout.AgentDirectory("ag"), temp.Combine("elsewhere"));
            TestLinks.DirectoryLink(kit.Layout.AgentDirectory("ag"), temp.Combine("elsewhere"));
        }

        var agents = kit.Harness.Agents(ended.Disk, kit.Harness.AnchorRegistryService, git);

        var refused = verb == "seed"
            ? await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token)
            : await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);
        var (code, why) = met switch
        {
            "link" => (HarnessExit.Refused, Assert.Throws<HarnessException>(() => kit.Layout.AgentPlaceAt(kit.Harness.FileSystem, "ag")).Message),
            "git" => (HarnessExit.FileFailed, string.Empty),
            _ => (ended.Code, ended.Why()),
        };
        var said = met == "git" ? $"Whether '{kit.Worktree("ag")}', the worktree of agent 'ag' of 'o1', is a worktree of this repository cannot be told: git could not answer. Nothing was read, written or removed."
            : verb == "seed" ? $"Agent 'ag' of 'o1' was not seeded: {why} Nothing was written."
            : $"Agent 'ag' of 'o1' was not refreshed: {why} Nothing was copied.";

        Assert.Equal((code, said, met == "place"), (refused.ExitCode, refused.Message, refused.StoppedPartWay is { Untold: not null }));
        Assert.Equal(
            (verb == "seed" ? AgentService.SeedCommand : AgentService.RefreshCommand, code, said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile(met == "link" ? "o1" : "ag")) is [.., var last] ? (last.Command, last.ExitCode, last.Message) : default);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A disk that ends a hand-over before it writes, the code that ends it, and the words of it once it has: the run lock's file
    /// that cannot be written, as the lock itself says it, or where the main tree leads, which the lock keys it by, past a place
    /// the walk cannot see past.
    /// </summary>
    private static async Task<(IFileSystem Disk, int Code, Func<string> Why)> EndedBeforeItWritesAsync(OrchestrationKit kit, string met)
    {
        switch (met)
        {
            case "lock":
                var layout = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout;
                var disk = new UnwritableRecord(kit.Harness.FileSystem, layout.LockFile);
                var locked = new RunLock(disk, kit.Harness.Output, kit.Harness.Identity, kit.Harness.HostCopyRecord);
                var raised = await Assert.ThrowsAsync<HarnessException>(() => locked.TryAcquireAsync(layout, locked.LocalTreesWhole("test", RunId.New(), kit.Main)[0], Token));

                return (disk, raised.ExitCode, () => ReportText.Sentence(raised.Message));
            case "place":
                var untold = new TreeUntold(kit.Harness.FileSystem, (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot);

                return (untold, HarnessExit.Refused, () => ReportText.Sentence(KnownCauses.Refusal(untold.Raised[0]).Message));
            default:
                return (kit.Harness.FileSystem, HarnessExit.Success, () => string.Empty);
        }
    }

    /// <summary>
    /// The real file system, but that where <paramref name="tree"/> leads, asked of itself, cannot be told past a place, once
    /// <see cref="Armed"/>: what lies in it is walked as it is.
    /// </summary>
    private sealed class TreeUntold(IFileSystem inner, string tree) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether it cannot be told by now.</summary>
        public bool Armed { get; set; } = true;

        /// <summary>Each refusal raised, in order.</summary>
        public List<UntoldPathException> Raised { get; } = [];

        public override string ResolveLinks(string path) => Told(path) ?? base.ResolveLinks(path);

        public override string ResolveLinks(string path, Action<string, string> followed) => Told(path) ?? base.ResolveLinks(path, followed);

        private string? Told(string path)
        {
            if (!Armed || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree)), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var untold = new UntoldPathException(path, tree, UntoldPast.Why);
            Raised.Add(untold);
            throw untold;
        }
    }

    /// <summary>
    /// An orchestrator made again by its name while create-agent lists git's worktrees is another: the command is refused (13)
    /// as one over an orchestrator made since, and the new one is given no agent - no record, no directory, no worktree.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorMadeAgainWhileAnAgentIsCreated_IsRefused_AndTheNewOneHasNoAgent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var made = kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!.CreatedAt;
        var remade = false;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            // Asked as git's worktrees are listed, never raised: the orchestrator is made again then, once.
            ListWorktreesFailure = new HarnessException(HarnessExit.CommandFailed, "never raised"),
            ListWorktreesFailsWhen = () =>
            {
                if (!remade)
                {
                    remade = true;
                    Directory.Delete(kit.Layout.Directory, recursive: true);
                    kit.Harness.RunStands(kit.Layout, made.AddTicks(1));
                }

                return false;
            },
        };
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token));

        Assert.True(remade);
        Assert.Equal((HarnessExit.Refused, OrchestrationReports.AnotherMade("o1")), (refused.ExitCode, refused.Message));
        Assert.Null(kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("ag")));
        Assert.False(Directory.Exists(kit.Worktree("ag")));
    }

    /// <summary>Run again for an agent whose making did not finish, create-agent says so and names how to finish, never "already as asked".</summary>
    [Fact]
    public async Task AnAgentWhoseMakingDidNotFinish_IsSaidToBeOne()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        File.Delete(kit.Layout.SeedFile("ag"));

        var again = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);

        Assert.Equal(HarnessExit.Refused, again.ExitCode);
        Assert.Contains("making it did not finish: it was never seeded", again.Message);
    }

    /// <summary>
    /// An agent whose worktree was made under another worktrees root than the one the configuration names now is refused,
    /// and nothing of it is touched: delete-worktree would look for it where it is not.
    /// </summary>
    [Fact]
    public async Task AnAgentMadeUnderAnotherWorktreesRoot_IsRefused_AndNothingIsTouched()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        kit.Harness.WriteConfig(kit.Main, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.SettingsWith(root: ".elsewhere") });

        var refused = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("was made under worktrees root '.worktrees', and the configuration names '.elsewhere' now", refused.Message);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A hand-over that stops part way records exactly what was handed and names its records, so a fold never takes a
    /// copied file for the agent's own work.
    /// </summary>
    [Fact]
    public async Task AHandOverThatStopsPartWay_RecordsOnlyWhatWasHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        var agents = kit.Harness.Agents(new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(kit.Worktree("ag"), "b.txt")), kit.Harness.AnchorRegistryService);

        var stopped = await agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Contains("stopped after 1 of 2 path(s)", stopped.Message);
        Assert.Contains(
            "Its seed records the 1 it was handed. 'dssharness seed-agent o1 ag' finishes it once that is dealt with, and 'dssharness delete-agent o1 ag --apply --discard-uncommitted' drops it.",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Contains($"seed {kit.Layout.SeedFile("ag")}", stopped.Details!);
        Assert.Equal(["a.txt"], seed.Paths.Keys);
    }

    /// <summary>
    /// A making's hand-over that a place the walk cannot see past stops part way ends refused (13) naming the place, through
    /// the one owner of a stop part way, beside what it handed: its seed records exactly that, and that the hand-over
    /// stopped - never a making that did not finish blamed on its record, with no seed written.
    /// </summary>
    [Fact]
    public async Task AMakingsHandOverAnUntoldPlaceStopsPartWay_EndsRefusedNamingIt_ItsSeedRecordingWhatWasHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        var files = new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(kit.Worktree("ag"), "b.txt"), at => new Core.FileSystem.UntoldPathException(at, kit.Worktree("ag"), UntoldPast.Why));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var stopped = await agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);
        var raised = Assert.IsType<Core.FileSystem.UntoldPathException>(files.Raised);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Contains(
            $"and handing it the main tree's uncommitted state stopped after 1 of 2 path(s): {KnownCauses.Refusal(raised).Message} Its seed records the 1 it was handed.",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal(["a.txt"], seed.Paths.Keys);
        Assert.True(seed.HandOverStopped);
    }

    /// <summary>
    /// seed-agent's hand-over stopped part way by a place the walk cannot see past ends refused (13) naming the place
    /// beside how far it went, its seed recording what it was handed - never "copied what it could and could not record it".
    /// </summary>
    [Fact]
    public async Task ASeedsHandOverAnUntoldPlaceStopsPartWay_EndsRefusedNamingIt_ItsSeedRecordingWhatWasHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        var files = new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "b.txt"), at => new Core.FileSystem.UntoldPathException(at, worktree, UntoldPast.Why));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var stopped = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
        var raised = Assert.IsType<Core.FileSystem.UntoldPathException>(files.Raised);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.StartsWith(
            $"Seeding agent 'ag' of 'o1' stopped after 1 of 2 path(s): {KnownCauses.Refusal(raised).Message} Its seed records what it was handed; ",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>
    /// refresh-agent's hand-over stopped part way by a place the walk cannot see past ends refused (13) naming the place
    /// beside how far it went, its seed recording the paths handed - never "handed over what it could and could not record
    /// it", with no seed written.
    /// </summary>
    [Fact]
    public async Task ARefreshsHandOverAnUntoldPlaceStopsPartWay_EndsRefusedNamingIt_ItsSeedRecordingWhatWasHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var files = new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "b.txt"), at => new Core.FileSystem.UntoldPathException(at, worktree, UntoldPast.Why));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["a.txt", "b.txt"] }, apply: true, Token);
        var raised = Assert.IsType<Core.FileSystem.UntoldPathException>(files.Raised);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.StartsWith(
            $"Refreshing agent 'ag' of 'o1' stopped after 1 of 2 path(s): {KnownCauses.Refusal(raised).Message} Its seed records the 1 handed; ",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.False(seed.Paths.ContainsKey("b.txt"));
    }

    /// <summary>
    /// A place the harness cannot look into, met once an agent's worktree is made, ends the making refused (13) naming the
    /// place in the words every untold place ends a command in - never taken for a step that stopped (21), never let out
    /// with nothing else said - beside what a making that stopped part way says: what was made, its records, and how to
    /// finish or drop it.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceMetOnceTheWorktreeIsMade_EndsRefusedNamingIt_BesideWhatWasMadeAndHowToFinishIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(Core.FileSystem.IFileSystem.CreateDirectory), kit.Layout.WorkDirectory("ag"));
        var agents = kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService);

        var stopped = await agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);

        var raised = Assert.Single(untold.Raised);
        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Equal(
            $"Agent 'ag' of 'o1' was created at '{kit.Worktree("ag")}', and making it did not finish: {KnownCauses.Refusal(raised).Message} "
                + "'dssharness seed-agent o1 ag --force' finishes it once that is dealt with, and 'dssharness delete-agent o1 ag --apply --discard-uncommitted' "
                + "drops it.",
            stopped.Message);
        // Its records named as every exit of the making names them: the agent's record, and the log the outcome is written to.
        Assert.Equal([$"record {kit.Layout.AgentRecordFile("ag")}", $"log {kit.Layout.LogFile("ag")}"], stopped.Details);
        // What was written before the place was met stands, as the lines say: the worktree and the base its record names.
        Assert.NotNull(kit.Record("ag").Base);
        Assert.True(Directory.Exists(kit.Worktree("ag")));
        Assert.False(File.Exists(kit.Layout.SeedFile("ag")));
    }

    /// <summary>
    /// Deleting an agent that only reads, whose tree's removal a place the walk cannot see past stops part way, ends refused
    /// (13) naming the place - never incomplete (21), which a run's retry table would run again - with the removal's lines
    /// kept, and its answer carries the place on for whoever composes the deletion into work of its own.
    /// </summary>
    [Fact]
    public async Task AReadingAgentsDeletion_WhoseTreesRemovalAnUntoldPlaceStops_EndsRefusedNamingIt_CarryingThePlace()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(Core.FileSystem.IFileSystem.EmptyDirectory), kit.Worktree("rd"));
        var agents = kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "rd", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        var raised = Assert.Single(untold.Raised);
        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Same(raised, stopped.Untold);
        Assert.Equal(
            $"Agent 'rd' of 'o1' is not deleted yet: {KnownCauses.Refusal(raised).Message.TrimEnd('.')}; its tree '{kit.Worktree("rd")}' is still there. "
                + "Deal with what is named, then run 'dssharness delete-agent o1 rd --apply' again.",
            stopped.Message);
        Assert.Contains(stopped.Details!, line => line.StartsWith("delete-worktree o1/rd: ", StringComparison.Ordinal));
        Assert.True(Directory.Exists(kit.Worktree("rd")));
        Assert.NotEqual(AgentStates.Deleted, kit.Record("rd").State);
    }

    /// <summary>
    /// The tree of an agent that only reads, taken by its removal and not to be looked at since, is never said to be still
    /// there: the deletion ends in the removal's own code (16) and words, that whether it still exists could not be told, the
    /// agent not deleted. Red where a look that failed is read as a tree seen.
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTree_ThatCannotBeLookedAtOnceRemoved_IsNeverSaidToBeStillThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var tree = kit.Worktree("rd");
        var agents = kit.Harness.Agents(new UnlookedAt(kit.Harness.FileSystem, tree, () => !Directory.Exists(tree)), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "rd", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.FileFailed, stopped.ExitCode);
        Assert.StartsWith("Agent 'rd' of 'o1' is not deleted yet: delete-worktree did not finish: ", stopped.Message, StringComparison.Ordinal);
        Assert.Contains($"could not be told: {UnlookedAt.Why}", stopped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("is still there", stopped.Message, StringComparison.Ordinal);
        Assert.NotEqual(AgentStates.Deleted, kit.Record("rd").State);
    }

    /// <summary>
    /// Deleting a live agent whose worktree's removal a place the walk cannot see past stops part way ends refused (13) naming
    /// the place beside what is left - never incomplete (21) with the place only inside delete-worktree's line - and its answer
    /// carries the place on.
    /// </summary>
    [Fact]
    public async Task ALiveAgentsDeletion_WhoseWorktreesRemovalAnUntoldPlaceStops_EndsRefusedNamingIt_CarryingThePlace()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(Core.FileSystem.IFileSystem.EmptyDirectory), kit.Worktree("ag"));
        var agents = kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        var raised = Assert.Single(untold.Raised);
        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Same(raised, stopped.Untold);
        Assert.Contains($"not deleted yet: {KnownCauses.Refusal(raised).Message.TrimEnd('.')}; '{kit.Worktree("ag")}' is still there", stopped.Message, StringComparison.Ordinal);
        Assert.Contains(stopped.Details!, line => line.StartsWith("delete-worktree o1/ag: ", StringComparison.Ordinal));
        Assert.True(Directory.Exists(kit.Worktree("ag")));
        Assert.NotEqual(AgentStates.Deleted, kit.Record("ag").State);
    }

    /// <summary>
    /// Deleting a closed agent whose worktree is gone, where a place the walk cannot see past is met looking at what is left
    /// of it - thrown, and taken by the deletion's catch - ends refused (13) naming the place, the agent still closed, and its
    /// answer carries the place on: the engine's deleter raises it for the session's end, in the answer's own words, never a
    /// failure only the run's log says while the run ends 0.
    /// </summary>
    [Fact]
    public async Task AClosedAgentsDeletion_WhoseLookAtWhatIsLeftMeetsAnUntoldPlace_EndsRefusedCarryingIt_WhichTheEnginesDeleterRaises()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.Harness.OrchestrationStore.WriteAgent(kit.Layout, kit.Record("ag") with
        {
            State = AgentStates.Closed,
            Abandoned = false,
            Closing = new AgentClosing { At = DateTimeOffset.UtcNow, Evidence = string.Empty, Stamp = "1:1", Held = [] },
        });
        var gone = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: true, discardUncommitted: true, cancellationToken: Token);
        Assert.True(gone.Succeeded, gone.Outcome.Message);

        // Where the worktree stands is asked first - whether a link is at its name, then what is there - and finds it gone; the
        // next look, at what its removal left, meets the place.
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(Core.FileSystem.IFileSystem.KindOf), kit.Worktree("ag")) { Passed = 2 };
        var stopped = await kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        // The first look that meets it ends the deletion, whose place its answer carries; the looks at who holds what is left
        // then meet the same place, which the answer says once: its words end there, and what to do follows.
        var raised = untold.Raised[0];
        Assert.All(untold.Raised, met => Assert.Equal(raised.Message, met.Message));
        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Same(raised, stopped.Untold);
        Assert.StartsWith($"Agent 'ag' of 'o1' is closed and not deleted yet: {KnownCauses.Refusal(raised).Message.TrimEnd('.')}. ", stopped.Message, StringComparison.Ordinal);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);

        var again = new UntoldOn(kit.Harness.FileSystem, nameof(Core.FileSystem.IFileSystem.KindOf), kit.Worktree("ag")) { Passed = 2 };

        var engine = await Assert.ThrowsAsync<HarnessException>(() => Core.Orchestration.Flow.FlowService.DeleteReadingAgentAsync(
            kit.Harness.OrchestrationStore, kit.Harness.Agents(again, kit.Harness.AnchorRegistryService), kit.Harness.OrchestrationLog, line => Assert.Fail($"warned: {line}"), kit.Main, kit.Layout, "ag", Token));

        // The engine's deleter raises the deletion's answer in its own code and words - what it did not do, the place, how
        // to finish it - the place carried on, never the bare place, and said once.
        var place = again.Raised[0];
        Assert.Same(place, KnownCauses.Meaning(engine).Untold);
        Assert.Equal(HarnessExit.Refused, engine.ExitCode);
        Assert.StartsWith($"Agent 'ag' of 'o1' is closed and not deleted yet: {KnownCauses.Refusal(place).Message.TrimEnd('.')}. ", engine.Message, StringComparison.Ordinal);
    }

    /// <summary>Seeding again is never refused over a copy the agent was handed and left alone: that is not a change of its own.</summary>
    [Fact]
    public async Task SeedingAgain_NeverTakesACopyItWasHandedForItsOwnChange()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        await kit.CreateAgentAsync("ag");

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
    }

    /// <summary>Seeding again with nothing keeps what the agent was handed before: a copy still in its worktree is never taken for its own work.</summary>
    [Fact]
    public async Task SeedingAgainWithNothing_KeepsWhatItWasHandedBefore()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        await kit.CreateAgentAsync("ag");

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: true, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Contains("what it was handed before stays recorded", seeded.Message);
        Assert.Contains("a.txt", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>Refreshing is refused over a file the agent changed that it was never handed: the main tree's copy would undo its work.</summary>
    [Fact]
    public async Task Refreshing_IsRefusedOverAFileTheAgentChanged_ThatItWasNeverHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("b.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("changed 1 of the path(s) to refresh - b.txt -", refused.Message);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>Refreshing is refused over a new file both trees made: the agent's own would be replaced by the main tree's.</summary>
    [Fact]
    public async Task Refreshing_IsRefusedOverANewFileBothTreesMade()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "n.txt", "the agent's\n");
        OrchestrationKit.Write(kit.Main, "n.txt", "the main tree's\n");

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("n.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("changed 1 of the path(s) to refresh - n.txt -", refused.Message);
        Assert.Equal("the agent's\n", OrchestrationKit.Read(worktree, "n.txt"));
    }

    /// <summary>Two agents made at once never both take an orchestrator's last place: its limit is counted and taken in one step.</summary>
    [Fact]
    public async Task TwoAgentsMadeAtOnce_NeverBothTakeTheLastPlace()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 1);

        var made = await Task.WhenAll(
            Task.Run(() => kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "a1", "model-b", false, null, Token), Token),
            Task.Run(() => kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "a2", "model-b", false, null, Token), Token));

        Assert.Single(made, outcome => outcome.Succeeded);
        Assert.Single(made, outcome => outcome.ExitCode == HarnessExit.Refused && outcome.Message.Contains("open agent(s), its limit", StringComparison.Ordinal));
    }

    /// <summary>A session, a model or a name that is not one is a usage error before anything is read or written: a line break at its end among them.</summary>
    [Theory]
    [InlineData("ag", "../../x")]
    [InlineData("ag", "abc\n")]
    [InlineData("ag\n", null)]
    public async Task ASessionOrANameThatIsNotOne_IsAUsageError(string agent, string? session)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var refused = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", agent, "model-b", false, session, Token);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("ag")));
    }

    /// <summary>A path given on the command line that is not relative to the tree - rooted, or climbing out of it - is a usage error.</summary>
    [Fact]
    public async Task APathGivenThatIsNotRelativeToTheTree_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");

        var settled = await kit.FoldAsync("ag", apply: true, "/etc/passwd");
        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("../outside"), apply: true, Token);

        Assert.Equal(HarnessExit.UsageError, settled.ExitCode);
        Assert.Equal(HarnessExit.UsageError, refreshed.ExitCode);
    }

    /// <summary>
    /// A path an agent was handed that the main tree has since put back as its HEAD holds it is handed again: git status no
    /// longer lists it, and the agent's copy is stale all the same. A consumer's five steps: one agent's fold hands a sibling
    /// a file, a second fold of it puts the file back, and the sibling refreshed then held the first fold's copy, told OK.
    /// </summary>
    [Fact]
    public async Task Refreshing_HandsAgainAPathTheMainTreePutBackAsItsHeadHoldsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var first = await kit.CreateAgentAsync("first");
        var second = await kit.CreateAgentAsync("second");

        OrchestrationKit.Write(first, "b.txt", "two\nfirst's edit\n");
        Assert.True((await kit.FoldAsync("first", apply: true)).Succeeded);
        Assert.True((await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "second", RefreshRequest.Under("b.txt"), apply: true, Token)).Succeeded);
        Assert.Equal("two\nfirst's edit\n", OrchestrationKit.Read(second, "b.txt"));

        OrchestrationKit.Write(first, "b.txt", "two\n");
        var undone = await kit.FoldAsync("first", apply: true);
        Assert.True(undone.Succeeded, OrchestrationKit.Describe(undone));
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "second", RefreshRequest.Under("b.txt"), apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Contains("  b.txt", dry.Details!);
        Assert.Equal("two\nfirst's edit\n", OrchestrationKit.Read(second, "b.txt"));

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "second", RefreshRequest.Under("b.txt"), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("two\n", OrchestrationKit.Read(second, "b.txt"));
        Assert.Equal(await DigestAsync(kit.Main, "b.txt"), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "second")!.Paths["b.txt"]);
        Assert.Contains("1 inherited path(s) left out; 0 path(s) are its own:", (await kit.FoldAsync("second", apply: false)).Details!);
    }

    /// <summary>
    /// What the main tree committed since an agent's base is handed to it like what it holds uncommitted: a commit does not
    /// make the agent's copy any less stale - a path handed before the commit and changed again since, and one never handed.
    /// Its fold then leaves both out, and the refresh says its base is behind and what moves it.
    /// </summary>
    [Fact]
    public async Task Refreshing_HandsWhatTheMainTreeCommittedSinceTheAgentsBase()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nhanded row\n");
        Assert.True((await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token)).Succeeded);

        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nhanded row\nanother row\n");
        OrchestrationKit.Write(kit.Main, "docs/new.md", "new\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal(["  docs/new.md", "  docs/x.md"], dry.Details!.Take(2));
        Assert.Equal(
            $"its base {Core.Output.ReportText.Commit(kit.Record("ag").Base!)} is not the main tree's HEAD "
            + $"{Core.Output.ReportText.Commit((await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!)}: what the main tree committed "
            + "since reaches it as copies it is handed; 'dssharness rebase-agent o1 ag --apply' moves its base there",
            Assert.Single(dry.Details!.Skip(2)));

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("x\nhanded row\nanother row\n", OrchestrationKit.Read(worktree, "docs/x.md"));
        Assert.Equal("new\n", OrchestrationKit.Read(worktree, "docs/new.md"));
        Assert.Contains("2 inherited path(s) left out; 0 path(s) are its own:", (await kit.FoldAsync("ag", apply: false)).Details!);
    }

    /// <summary>
    /// An agent folds paths - an edit of a file its base holds, an edit of a copy it was handed, a file it made - the main
    /// tree changes and commits them, its base is moved, and a refresh hands them: its fold recorded each as shared with
    /// what both trees then held, moving its base keeps what it shares as recorded, and its copy is still that, so the
    /// agent changed none. A consumer's steps, where every such path was refused as the agent's change: asked by the
    /// paths at the top of the tree, or for every path, with its base moved onto its own fold first - git then finds each
    /// copy no other than the main tree's file at its previous base, as was measured there - or left where the agent was
    /// made.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAgentFoldsPaths_TheMainTreeChangesAndCommitsThem_ItsBaseIsMoved_AndARefreshHandsThem_TheAgentChangedNone(bool ontoItsOwnFoldFirst)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nhanded\n");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        OrchestrationKit.Write(worktree, "docs/x.md", "x\nhanded\nagent edit\n");
        OrchestrationKit.Write(worktree, "docs/made.md", "made\n");
        string[] folded = ["a.txt", "docs/made.md", "docs/x.md"];

        var fold = await kit.FoldAsync("ag", apply: true);

        Assert.True(fold.Succeeded, OrchestrationKit.Describe(fold));
        await kit.Harness.CommitAllAsync(kit.Main, "the agent's fold", Token);

        if (ontoItsOwnFoldFirst)
        {
            var onto = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

            Assert.True(onto.Succeeded, OrchestrationKit.Describe(onto));
        }

        // Two commits, as the folds of two siblings leave them, each changing what the agent's fold wrote.
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nagent edit\nsibling edit\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nhanded\nagent edit\nsibling edit\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a sibling's fold", Token);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nagent edit\nsibling edit\nanother\n");
        OrchestrationKit.Write(kit.Main, "docs/made.md", "made\nanother\n");
        await kit.Harness.CommitAllAsync(kit.Main, "another sibling's fold", Token);
        var previous = kit.Record("ag").Base!;

        var moved = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

        Assert.True(moved.Succeeded, OrchestrationKit.Describe(moved));
        Assert.Equal(
            [
                "0 path(s) the main tree committed since came into its worktree as git holds them:",
                "and 3 path(s) it shares with the main tree, handed to it or folded, stayed as its seed records them; refresh-agent hands it any the main tree moved since:",
                "  a.txt",
                "  docs/made.md",
                "  docs/x.md",
            ],
            moved.Details!.Take(5));
        Assert.Equal("one\nagent edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("made\n", OrchestrationKit.Read(worktree, "docs/made.md"));
        Assert.Equal("x\nhanded\nagent edit\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        if (ontoItsOwnFoldFirst)
        {
            // What was measured of each path refused: git finds its copy no other than the main tree's file at its previous base.
            await kit.GitAsync(worktree, ["diff", "--quiet", previous, "--", .. folded]);
        }

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt", "b.txt", "docs"), apply: false, Token);
        var every = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token);

        foreach (var outcome in new[] { dry, every })
        {
            Assert.True(outcome.Succeeded, OrchestrationKit.Describe(outcome));
            Assert.Equal("dry run: 3 path(s) would be refreshed into agent 'ag' of 'o1'; pass --apply to hand them over", outcome.Message);
            Assert.Equal(["  a.txt", "  docs/made.md", "  docs/x.md"], outcome.Details);
        }

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt", "b.txt", "docs"), apply: true, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("refreshed 3 path(s) into agent 'ag' of 'o1', recorded as handed to it, so its fold leaves them out", applied.Message);
        Assert.Equal("one\nagent edit\nsibling edit\nanother\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("made\nanother\n", OrchestrationKit.Read(worktree, "docs/made.md"));
        Assert.Equal("x\nhanded\nagent edit\nsibling edit\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        foreach (var path in folded)
        {
            Assert.Equal(await DigestAsync(kit.Main, path), seed.Paths[path]);
        }

        Assert.Contains("3 inherited path(s) left out; 0 path(s) are its own:", (await kit.FoldAsync("ag", apply: false)).Details!);
    }

    /// <summary>
    /// A path both an agent's later fold and a sibling's change met at, reconciled in the main tree by hand and named with
    /// --settled: the fold hands the agent the reconciliation and records it, so the agent's copy is the main tree's, its
    /// seed says so, and once the main tree is committed, its base moved onto it and the main tree moves the path again, a
    /// refresh hands it. (At 0.6.13 the fold recorded nothing, the copy by hand that followed left the seed naming what
    /// neither tree held, and the refresh refused the path as the agent's change.)
    /// </summary>
    [Fact]
    public async Task APathSettledByHand_WhichTheMainTreeThenMoves_IsHandedByARefresh()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nfirst pass\n");
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        await kit.Harness.CommitAllAsync(kit.Main, "the agent's fold", Token);

        // A sibling's change and the agent's own meet at the path, and the two are reconciled in the main tree by hand.
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nfirst pass\nsibling edit\n");
        OrchestrationKit.Write(worktree, "b.txt", "two\nfirst pass\nsecond pass\n");
        var met = await kit.FoldAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Refused, met.ExitCode);
        Assert.Contains(
            "  'b.txt': the main tree changed it after the agent was last handed it or folded, so writing the agent's copy would lose that change; a three-way merge "
            + "of the two conflicts in 1 place(s), shown below: reconcile it by hand, then --settled b.txt",
            met.Details!);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nfirst pass\nsibling edit\nsecond pass\n");

        var settled = await kit.FoldAsync("ag", apply: true, "b.txt");

        Assert.True(settled.Succeeded, OrchestrationKit.Describe(settled));
        Assert.Contains("1 path(s) declared settled by hand: the main tree's copy handed to the agent and recorded as shared:", settled.Details!);
        Assert.Equal("two\nfirst pass\nsibling edit\nsecond pass\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal(await DigestAsync(kit.Main, "b.txt"), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["b.txt"]);

        // The commit of what was folded, and the agent's base moved onto it; then a sibling's change of the path, committed.
        await kit.Harness.CommitAllAsync(kit.Main, "the agent's second fold, reconciled", Token);
        var onto = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

        Assert.True(onto.Succeeded, OrchestrationKit.Describe(onto));

        OrchestrationKit.Write(kit.Main, "b.txt", "two\nfirst pass\nsibling edit\nsecond pass\nanother sibling\n");
        await kit.Harness.CommitAllAsync(kit.Main, "another sibling's fold", Token);
        var moved = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

        Assert.True(moved.Succeeded, OrchestrationKit.Describe(moved));
        Assert.Contains("and 1 path(s) it shares with the main tree, handed to it or folded, stayed as its seed records them; refresh-agent hands it any the main tree moved since:", moved.Details!);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("b.txt"), apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Equal("two\nfirst pass\nsibling edit\nsecond pass\nanother sibling\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal(await DigestAsync(kit.Main, "b.txt"), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["b.txt"]);
    }

    /// <summary>
    /// A path the main tree moved that the agent already holds as the main tree does - here one its seed records as its own
    /// fold wrote it, and one it shares nothing for, each brought to the main tree's bytes by hand - is recorded as shared,
    /// listed, and written only with --apply: a dry run says so and records nothing. Its record then says what it holds, so
    /// once the main tree moves both again a refresh hands them. (At 0.6.13 such a path was dropped unrecorded, and that
    /// next refresh refused both as the agent's changes.)
    /// </summary>
    [Fact]
    public async Task APathTheAgentAlreadyHoldsAsTheMainTreeDoes_IsRecordedAsShared_WithApplyOnly_AndOnceTheMainTreeMovesItIsHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        var recorded = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["b.txt"];

        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsibling edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nagent edit\nsibling edit\n");
        File.Copy(Path.Combine(kit.Main, "a.txt"), Path.Combine(worktree, "a.txt"), overwrite: true);
        File.Copy(Path.Combine(kit.Main, "b.txt"), Path.Combine(worktree, "b.txt"), overwrite: true);
        string[] listed = ["  a.txt", "  b.txt"];

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every changed path; 2 of them are not recorded as shared yet: pass --apply to record them", dry.Message);
        Assert.Equal(["2 path(s) it already holds as the main tree does, to record as shared:", .. listed], dry.Details);
        Assert.Equal(recorded, kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["b.txt"]);
        Assert.DoesNotContain("a.txt", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);

        var alike = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(alike.Succeeded, OrchestrationKit.Describe(alike));
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every changed path, and recorded 2 of them as shared", alike.Message);
        Assert.Equal(["2 path(s) it already holds as the main tree does, recorded as shared:", .. listed], alike.Details!.Take(3));
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.Equal(await DigestAsync(kit.Main, "b.txt"), seed.Paths["b.txt"]);
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every changed path", (await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token)).Message);

        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsibling edit\nanother\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nagent edit\nsibling edit\nanother\n");

        var handed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(handed.Succeeded, OrchestrationKit.Describe(handed));
        Assert.Equal("refreshed 2 path(s) into agent 'ag' of 'o1', recorded as handed to it, so its fold leaves them out", handed.Message);
        Assert.Equal("one\nsibling edit\nanother\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("two\nagent edit\nsibling edit\nanother\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A refresh that hands some paths and finds the agent already holding others as the main tree does says both, in its
    /// dry run and once applied, and records both.
    /// </summary>
    [Fact]
    public async Task ARefreshHandingSomePaths_AndFindingOthersAlike_SaysAndRecordsBoth()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        File.Copy(Path.Combine(kit.Main, "b.txt"), Path.Combine(worktree, "b.txt"), overwrite: true);

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt", "b.txt"), apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal("dry run: 1 path(s) would be refreshed into agent 'ag' of 'o1', and 1 recorded as shared; pass --apply to hand them over", dry.Message);
        Assert.Equal(["  a.txt", "1 path(s) it already holds as the main tree does, to record as shared:", "  b.txt"], dry.Details);

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt", "b.txt"), apply: true, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal(
            "refreshed 1 path(s) into agent 'ag' of 'o1', recorded as handed to it, so its fold leaves them out, and recorded 1 it already held as the main tree does",
            applied.Message);
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.Equal(await DigestAsync(kit.Main, "b.txt"), seed.Paths["b.txt"]);
    }

    /// <summary>
    /// A file the agent's session writes between the weighing and the copy is never written over: the refresh stops there,
    /// exit 21, naming it, and the agent's file holds what its session wrote. (At 0.6.13 it was written over.)
    /// </summary>
    [Fact]
    public async Task AFileTheAgentChangedAfterItWasWeighed_StopsTheRefresh_AndIsNotWrittenOver()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var copy = Path.Combine(worktree, "a.txt");

        // A refresh reads it twice as it weighs it - once, and again under its holds and the tree's lock - so its fifth
        // reading is the one that asks, before the copy, whether it is what was weighed: the session writes first.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 5, () => File.WriteAllText(copy, "one\nthe session's edit\n")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Equal(
            "Refreshing agent 'ag' of 'o1' stopped after 0 of 1 path(s): 'a.txt' holds other content in the agent's worktree now than when it was measured, so it "
            + "was not written over. Its seed records the 0 handed; run 'dssharness refresh-agent o1 ag a.txt --apply' again once that is dealt with.",
            stopped.Message);
        Assert.Equal("one\nthe session's edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.DoesNotContain("a.txt", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>seed-agent's hand-over is guarded alike: a file written after it was weighed stops it there, exit 21, never written over.</summary>
    [Fact]
    public async Task AFileTheAgentChangedAfterItWasWeighed_StopsSeeding_AndIsNotWrittenOver()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var copy = Path.Combine(worktree, "a.txt");

        // It is read as it is weighed, and as it is asked whose it is, and both again under its holds and the tree's lock; its
        // fifth reading is the one that asks, before the copy, whether it is what was weighed: the session writes first.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 5, () => File.WriteAllText(copy, "one\nthe session's edit\n")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Equal(
            "Seeding agent 'ag' of 'o1' stopped after 0 of 1 path(s): 'a.txt' holds other content in the agent's worktree now than when it was measured, so it was not written over. "
                + "Its seed records what it was handed; run 'dssharness seed-agent o1 ag' again once that is dealt with.",
            stopped.Message);
        Assert.Equal("one\nthe session's edit\n", OrchestrationKit.Read(worktree, "a.txt"));

        // The line it names, run, is refused over that very file: forced, it would write over what it stopped for.
        var again = await RunPrintedAsync(kit, stopped.Message);

        Assert.Equal(HarnessExit.Refused, again.ExitCode);
        Assert.Contains("a.txt: changed by it, never handed to it", again.StandardOutput + again.StandardError, StringComparison.Ordinal);
        Assert.Equal("one\nthe session's edit\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A file the agent's session writes once a seed has weighed it, while it is asked whose it is, is the agent's own work:
    /// the seed is refused, naming it, and it is never written over. Red where what may be written over is weighed after that
    /// question, the session's edit then taken for what was weighed.
    /// </summary>
    [Fact]
    public async Task AFileTheAgentChangedBetweenItsWeighingAndTheQuestionWhoseItIs_IsNeverWrittenOver()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var copy = Path.Combine(worktree, "a.txt");
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 2, () => File.WriteAllText(copy, "one\nthe session's edit\n")),
            kit.Harness.AnchorRegistryService);

        var refused = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal("one\nthe session's edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("  a.txt: changed by it, never handed to it", refused.Details!);
    }

    /// <summary>
    /// A refresh and a move of an agent's base hold the same: a file the agent's session writes under their hold, once they
    /// have weighed it or as they do, is its own change, refused and never written over. Red where what may be written over is
    /// weighed after they asked what the agent changed.
    /// </summary>
    /// <param name="rebase">Whether its base is moved, rather than the path refreshed.</param>
    /// <param name="read">Which reading of the file the session writes before: under the hold, the last one the old order weighed it by.</param>
    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    public async Task AFileTheAgentChangedAsARefreshOrARebaseAskedWhoseItIs_IsNeverWrittenOver(bool rebase, int read)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        await kit.GitAsync(kit.Main, "add", "a.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "main edit");
        var copy = Path.Combine(worktree, "a.txt");
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, read, () => File.WriteAllText(copy, "one\nthe session's edit\n")),
            kit.Harness.AnchorRegistryService);

        var refused = rebase
            ? await agents.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token)
            : await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal("one\nthe session's edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.True(refused.ExitCode == HarnessExit.Refused, OrchestrationKit.Describe(refused));
    }

    /// <summary>
    /// seed-agent's removals are guarded as its copies are: a file the main tree deleted that the agent's session rewrote
    /// after it was weighed stops it there, exit 21, never removed.
    /// </summary>
    [Fact]
    public async Task ADeletionTheAgentChangedAfterItWasWeighed_StopsSeeding_AndIsNotRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        var copy = Path.Combine(worktree, "b.txt");

        // Weighed twice, two readings each, its fifth reading is the one that asks, before the removal, whether it is what was weighed: the session writes first.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 5, () => File.WriteAllText(copy, "two\nthe session's edit\n")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith(
            "Seeding agent 'ag' of 'o1' stopped after 0 of 1 path(s): 'b.txt' holds other content in the agent's worktree now than when it was measured, so it was not removed.",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal("two\nthe session's edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A file the agent's session makes runnable between the weighing and the copy - its content unchanged - is never
    /// written over either: the guard asks for the file whole, its digest and its bit, and the refresh stops there
    /// naming what changed.
    /// </summary>
    [Fact]
    public async Task AFileTheAgentsSessionMadeRunnableAfterItWasWeighed_StopsTheRefresh_AndIsNotWrittenOver()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var copy = Path.Combine(worktree, "a.txt");

        // A refresh reads it twice as it weighs it - once, and again under its holds and the tree's lock - so its fifth
        // reading is the one that asks, before the copy, whether it is what was weighed: the session flips the bit first.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 5, () => kit.Harness.FilePermissions.SetExecutable(copy, executable: true)),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Equal(
            "Refreshing agent 'ag' of 'o1' stopped after 0 of 1 path(s): 'a.txt' can now be run in the agent's worktree, which it could not when it was measured, so it "
                + "was not written over. Its seed records the 0 handed; run 'dssharness refresh-agent o1 ag a.txt --apply' again once that is dealt with.",
            stopped.Message);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.True(kit.Harness.FilePermissions.IsExecutable(copy), "The session's change of the file was written over.");
    }

    /// <summary>
    /// A deletion is guarded as a copy is: a file the main tree deleted that the agent's session rewrote after it was
    /// weighed is not removed, and the refresh stops there naming it.
    /// </summary>
    [Fact]
    public async Task ADeletionTheAgentChangedAfterItWasWeighed_StopsTheRefresh_AndIsNotRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        var copy = Path.Combine(worktree, "b.txt");

        // A refresh reads it twice as it weighs it - once, and again under its holds and the tree's lock - so its fifth
        // reading is the one that asks, before the removal, whether it is what was weighed: the session writes first.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 5, () => File.WriteAllText(copy, "two\nthe session's edit\n")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("b.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith(
            "Refreshing agent 'ag' of 'o1' stopped after 0 of 1 path(s): 'b.txt' holds other content in the agent's worktree now than when it was measured, so it was not removed.",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal("two\nthe session's edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A file the main tree deleted that the agent turned into a directory of files of its own is a path holding no file in
    /// either tree: the refresh records it as absent from both, its dry run and its --apply alike, and the agent's
    /// directory stays as it is.
    /// </summary>
    [Fact]
    public async Task AFileTheMainTreeDeleted_ThatTheAgentTurnedIntoADirectory_IsRecordedAbsentFromBoth()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        File.Delete(Path.Combine(kit.Main, "a.txt"));
        File.Delete(Path.Combine(worktree, "a.txt"));
        OrchestrationKit.Write(worktree, "a.txt/inner.md", "the agent's\n");

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token);
        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Contains("  a.txt", dry.Details!);
        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Contains("a.txt", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Absent ?? []);
        Assert.Equal("the agent's\n", OrchestrationKit.Read(worktree, "a.txt/inner.md"));
    }

    /// <summary>
    /// A path the agent already holds as the main tree does is recorded as shared with the bit it was measured with, not
    /// the bit its session gives it meanwhile: the record then says what both trees held, and the next refresh leaves the
    /// session's change of the bit as the agent's own instead of weighing the path moved and silently undoing it.
    /// </summary>
    [Fact]
    public async Task APathAlreadyAlike_IsRecordedWithTheBitItWasMeasuredWith_AndTheSessionChangeStaysTheAgents()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nalike\n");
        OrchestrationKit.Write(kit.Main, "z.txt", "zed\nalike\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        File.Copy(Path.Combine(kit.Main, "a.txt"), Path.Combine(worktree, "a.txt"), overwrite: true);
        File.Copy(Path.Combine(kit.Main, "z.txt"), Path.Combine(worktree, "z.txt"), overwrite: true);
        var alike = Path.Combine(worktree, "a.txt");

        // A refresh weighs once, and again under its holds and the tree's lock, reading z.txt once each time: its second
        // reading is the one that follows a.txt's measuring read under the lock - the session makes a.txt runnable in
        // between, after it was weighed and before the refresh records it.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "z.txt"), 2, () => kit.Harness.FilePermissions.SetExecutable(alike, executable: true)),
            kit.Harness.AnchorRegistryService);

        var applied = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.DoesNotContain("a.txt", seed.Executable ?? []);

        var again = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.True(kit.Harness.FilePermissions.IsExecutable(alike), "The agent's change of the bit was undone.");
    }

    /// <summary>
    /// A path the main tree already holds as the agent does is recorded by the fold with the bit it was measured with, not
    /// the bit its session gives it meanwhile: nothing is written over an already-in path and no guard runs there, and the
    /// record then says what both trees held as it was measured - so the agent's later change of the bit stays its own, to
    /// fold like any other change, instead of being silently absorbed.
    /// </summary>
    [Fact]
    public async Task APathAlreadyInTheMainTree_IsRecordedByTheFoldWithTheBitItWasMeasuredWith()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nalike\n");
        OrchestrationKit.Write(kit.Main, "z.txt", "zed\nalike\n");
        File.Copy(Path.Combine(kit.Main, "a.txt"), Path.Combine(worktree, "a.txt"), overwrite: true);
        File.Copy(Path.Combine(kit.Main, "z.txt"), Path.Combine(worktree, "z.txt"), overwrite: true);
        var alike = Path.Combine(worktree, "a.txt");

        // A fold reads the agent's z.txt once, as it weighs it, after a.txt - paths are weighed in order - and records both
        // only after it weighed them all: the session makes a.txt runnable then, after it was weighed and before the fold
        // records it.
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "z.txt"), 1, () => kit.Harness.FilePermissions.SetExecutable(alike, executable: true)),
            kit.Harness.AnchorRegistryService);

        var folded = await agents.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.True(kit.Harness.FilePermissions.IsExecutable(alike), "The session did not make a.txt runnable while the fold ran.");
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.DoesNotContain("a.txt", seed.Executable ?? []);

        var again = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, Token);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.True(kit.Harness.FilePermissions.IsExecutable(Path.Combine(kit.Main, "a.txt")), "The agent's change of the bit was not folded.");
    }

    /// <summary>
    /// A dry run that could not read what it weighs keeps its failure's code where a run also holds what its --apply
    /// takes: what cannot be read stands above a holder in the plan's order, and the dry run's lines name the holder
    /// either way, never turning the failure into a refusal.
    /// </summary>
    [Fact]
    public async Task ADryRunThatCouldNotReadWhatItWeighs_KeepsItsOwnCode_AndStillNamesTheRunHoldingWhatItsApplyTakes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        await using var held = await HoldTheWorktreeAsync(kit, worktree);

        var agents = kit.Harness.Agents(new UnreadableFileSystem(kit.Harness.FileSystem, Path.Combine(kit.Main, "a.txt")), kit.Harness.AnchorRegistryService);
        var dry = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token);

        Assert.Equal(HarnessExit.FileFailed, dry.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not refreshed: what it or the main tree holds cannot be read", dry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("a run also holds", dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A path a refresh never hands an agent - the orchestrators' own directory - is a usage error its --apply answers
    /// before it takes anything, exit 10, whoever holds the worktree; so its dry run, while a run holds the worktree,
    /// exits 10 too, in the same words, the holder named on its lines as ever.
    /// </summary>
    [Fact]
    public async Task APathNeverHanded_IsAUsageError_InTheDryRunAsInTheApply_ThoughARunHoldsTheWorktree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await using var held = await HoldTheWorktreeAsync(kit, worktree);

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under(".orchestrators"), apply: false, Token);
        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under(".orchestrators"), apply: true, Token);

        Assert.Equal(HarnessExit.UsageError, applied.ExitCode);
        Assert.StartsWith("'.orchestrators' is never handed to an agent: ", applied.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.UsageError, dry.ExitCode);
        Assert.Equal(applied.Message, dry.Message);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A credential slot is never handed to an agent either - the agent clients' key slot among the five - whatever
    /// git or the ignore block says: a planted .env folded back could redirect a key, so the floor names the slots
    /// for every move of work, and not only for what sync withholds.
    /// </summary>
    /// <param name="slot">The file asked for, by one of its slot's spellings.</param>
    [Theory]
    [InlineData(".harness-config/workflows/.env")]
    [InlineData(".harness-config/Workflows/.ENV")]
    [InlineData(".Harness-Config/sshItems/h/.env")]
    [InlineData(".harness-config/\u017f\u017fhItems/h/.env")]
    public async Task AKeySlot_IsNeverHandedToAnAgent(string slot)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");

        var refresh = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under(slot), apply: true, Token);

        Assert.Equal(HarnessExit.UsageError, refresh.ExitCode);
        Assert.StartsWith($"'{slot}' is never handed to an agent: ", refresh.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file git tracks in a credential slot spelt otherwise, as a file system may take it for the slot, is moved neither way, on
    /// any system: an agent is made without it, and a fold leaves the agent's own where it is.
    /// </summary>
    /// <param name="slot">The slot's name, spelt otherwise.</param>
    [Theory]
    [InlineData("SSHITEMS")]
    [InlineData("\u017f\u017fhItems")]
    public async Task AFileInASlotSpeltOtherwise_IsNeitherSeededNorFolded(string slot)
    {
        var mine = $".harness-config/{slot}/mine/.env";
        var planted = $".harness-config/{slot}/planted/.env";

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, mine, "HOST=example.invalid\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        await kit.GitAsync(kit.Main, "add", "--force", "--", mine);

        var worktree = await kit.CreateAgentAsync("ag");

        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
        Assert.False(File.Exists(Path.Combine(worktree, mine)));

        OrchestrationKit.Write(worktree, planted, "HOST=elsewhere.invalid\n");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        await kit.GitAsync(worktree, "add", "--force", "--", planted);

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.False(File.Exists(Path.Combine(kit.Main, planted)));

        // git spells the path as it lists it: on Windows and macOS by the directory that stands there.
        var said = Assert.Single(folded.Details!, line => line.StartsWith("1 path(s) changed in places no fold takes, by any spelling of them, left in the agent's worktree: ", StringComparison.Ordinal));
        Assert.EndsWith("/planted/.env", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A refresh never hands a path into a submodule the agent's worktree records: where the main tree turned a submodule
    /// into files of its own, committed or not, the refresh is refused, exit 13, naming each path with the submodule it is
    /// or lies in, and nothing is written.
    /// </summary>
    /// <param name="committed">Whether the main tree committed its files in the submodule's place.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefresh_NeverHandsAPathIntoASubmoduleOfTheAgentsWorktree(bool committed)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var nested = Path.Combine(kit.Main, "vendor", "lib");
        await AgentFoldTests.MakeSubmoduleAsync(kit, nested, file: null, committed: true);
        var worktree = await kit.CreateAgentAsync("ag");
        await TurnTheSubmoduleIntoFilesAsync(kit, nested, committed);

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("Refreshing agent 'ag' of 'o1' would write into or remove from ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("'vendor/lib/x.c' in 'vendor/lib'", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(worktree, "vendor", "lib", "x.c")));
    }

    /// <summary>
    /// Seeding an agent again never hands a path into a submodule its worktree records: where the main tree turned a
    /// committed submodule into files of its own, uncommitted, the seeding is refused, exit 13, naming each path, and
    /// nothing is written.
    /// </summary>
    [Fact]
    public async Task Seeding_NeverHandsAPathIntoASubmoduleOfTheAgentsWorktree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var nested = Path.Combine(kit.Main, "vendor", "lib");
        await AgentFoldTests.MakeSubmoduleAsync(kit, nested, file: null, committed: true);
        var worktree = await kit.CreateAgentAsync("ag");
        await TurnTheSubmoduleIntoFilesAsync(kit, nested, committed: false);

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("Seeding agent 'ag' of 'o1' would write into or remove from ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("'vendor/lib/x.c' in 'vendor/lib'", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(worktree, "vendor", "lib", "x.c")));
    }

    /// <summary>
    /// Creating an agent never hands a path into a submodule its worktree would record: where the main tree's HEAD records a
    /// submodule that the main tree turned into files of its own, uncommitted, the creation is refused before its worktree
    /// is made, exit 13, naming each path - no worktree, no branch and no record of the agent are left behind.
    /// </summary>
    [Fact]
    public async Task Creating_NeverHandsAPathIntoASubmoduleItsWorktreeWouldRecord_AndMakesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var nested = Path.Combine(kit.Main, "vendor", "lib");
        await AgentFoldTests.MakeSubmoduleAsync(kit, nested, file: null, committed: true);
        await TurnTheSubmoduleIntoFilesAsync(kit, nested, committed: false);
        var branches = (await kit.Harness.GitClient.RunAsync(kit.Main, ["for-each-ref", "--format=%(refname)", "refs/heads"], cancellationToken: Token)).StandardOutput;

        var refused = await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "ag", "model-b", empty: false, session: null, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("Creating agent 'ag' of 'o1' would write into or remove from ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("'vendor/lib/x.c' in 'vendor/lib'", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was created.", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(kit.Worktree("ag")));
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("ag")));
        Assert.Null(kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));
        Assert.Equal(branches, (await kit.Harness.GitClient.RunAsync(kit.Main, ["for-each-ref", "--format=%(refname)", "refs/heads"], cancellationToken: Token)).StandardOutput);
    }

    /// <summary>The main tree's submodule at <paramref name="nested"/> made files of the main tree's own, x.c among them: committed where asked.</summary>
    private static async Task TurnTheSubmoduleIntoFilesAsync(OrchestrationKit kit, string nested, bool committed)
    {
        await kit.GitAsync(kit.Main, "rm", "--cached", "--quiet", "vendor/lib");
        AgentFoldTests.RemoveTree(Path.Combine(nested, ".git"));
        OrchestrationKit.Write(kit.Main, "vendor/lib/x.c", "the main tree's\n");

        if (committed)
        {
            await kit.Harness.CommitAllAsync(kit.Main, "the submodule's files, in the tree", Token);
        }
    }

    /// <summary>Takes the worktree at <paramref name="path"/> whole for a run of the test, for as long as the caller holds the attempt.</summary>
    private static async Task<HeldLock> HoldTheWorktreeAsync(OrchestrationKit kit, string path)
    {
        var attempt = await kit.Harness.RunLock
            .TryAcquireAsync(new Core.Repository.HarnessLayout(kit.Main, kit.Main), new Core.Execution.LockRequest { Host = "local", Tree = path, Scope = Core.Execution.LockScope.TreeExclusive, RunId = Core.Execution.RunId.New(), Command = "test" }, Token);

        return HeldLock.Of(attempt);
    }

    /// <summary>
    /// A refresh only reads the main tree: it goes on beside a run that builds there, its dry run naming nobody, two of them
    /// at once with it - and is refused, held off by a run that takes that tree whole, as its dry run says.
    /// </summary>
    [Fact]
    public async Task ARefresh_GoesOnBesideARunThatBuildsInTheMainTree_AndIsHeldOffByOneThatTakesItWhole()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var layout = new Core.Repository.HarnessLayout(kit.Main, kit.Main);
        var request = new RefreshRequest { Paths = ["a.txt"] };
        Task<CommandOutcome> RefreshAsync(bool apply) => kit.Harness.AgentService.RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", request, apply, Token);
        Core.Execution.LockRequest Building(string variant) => kit.Harness.RunLock.LocalTreesWhole("build", Core.Execution.RunId.New(), kit.Main)[0] with { Scope = Core.Execution.LockScope.TreeShared, Variant = variant };

        await using (HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, kit.Harness.RunLock.LocalTreesWhole("sync", Core.Execution.RunId.New(), kit.Main)[0], Token)))
        {
            var held = await RefreshAsync(apply: true);
            Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld), (held.ExitCode, held.Cause));
            Assert.Contains((await RefreshAsync(apply: false)).Details!, line => line.StartsWith("held now:", StringComparison.Ordinal));
            Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
        }

        await using (HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, Building("x64"), Token)))
        await using (HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, Building("arm64"), Token)))
        {
            var dry = await RefreshAsync(apply: false);
            Assert.Equal(HarnessExit.Success, dry.ExitCode);
            Assert.DoesNotContain(dry.Details ?? [], line => line.StartsWith("held now:", StringComparison.Ordinal));

            var refreshed = await RefreshAsync(apply: true);
            Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
            Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        }
    }

    /// <summary>
    /// A refresh that stops in its hand-over merges nothing, though every merge is clean and named: each merge is
    /// written only once everything else is handed, so nothing of the agent's is written over while paths it was to be
    /// handed still stand - and what stopped it is said with both counts.
    /// </summary>
    [Fact]
    public async Task ARefreshThatStopsInItsHandOver_MergesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "m1.txt", "one\ntwo\n");
        OrchestrationKit.Write(kit.Main, "m2.txt", "a\nb\n");
        await kit.Harness.CommitAllAsync(kit.Main, "two files both trees will change", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(worktree, "m1.txt", "ONE\ntwo\n");
        OrchestrationKit.Write(kit.Main, "m1.txt", "one\ntwo\nTHREE\n");
        OrchestrationKit.Write(worktree, "m2.txt", "A\nb\n");
        OrchestrationKit.Write(kit.Main, "m2.txt", "a\nb\nC\n");
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "a.txt")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Merge = ["m1.txt", "m2.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Refreshing agent 'ag' of 'o1' stopped after 0 of 1 path(s) and merging 0 of 2: ", stopped.Message);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("ONE\ntwo\n", OrchestrationKit.Read(worktree, "m1.txt"));
        Assert.Equal("A\nb\n", OrchestrationKit.Read(worktree, "m2.txt"));
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;
        Assert.False(seed.Paths.ContainsKey("m1.txt"));
        Assert.False(seed.Paths.ContainsKey("m2.txt"));
    }

    /// <summary>
    /// A refresh that stops among its merges has handed and recorded everything else: the paths it handed are in its
    /// seed, each merge that finished is the agent's change recorded as any merge is, and only what stopped stands in
    /// the way of the command run again.
    /// </summary>
    [Fact]
    public async Task ARefreshThatStopsAmongItsMerges_HandsAndRecordsEverythingElse()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "m1.txt", "one\ntwo\n");
        OrchestrationKit.Write(kit.Main, "m2.txt", "a\nb\n");
        await kit.Harness.CommitAllAsync(kit.Main, "two files both trees will change", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(worktree, "m1.txt", "ONE\ntwo\n");
        OrchestrationKit.Write(kit.Main, "m1.txt", "one\ntwo\nTHREE\n");
        OrchestrationKit.Write(worktree, "m2.txt", "A\nb\n");
        OrchestrationKit.Write(kit.Main, "m2.txt", "a\nb\nC\n");
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "m2.txt")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Merge = ["m1.txt", "m2.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Refreshing agent 'ag' of 'o1' stopped after 1 of 1 path(s) and merging 1 of 2: ", stopped.Message);
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("ONE\ntwo\nTHREE\n", OrchestrationKit.Read(worktree, "m1.txt"));
        Assert.Equal("A\nb\n", OrchestrationKit.Read(worktree, "m2.txt"));
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.Equal(await DigestAsync(kit.Main, "m1.txt"), seed.Paths["m1.txt"]);
        Assert.False(seed.Paths.ContainsKey("m2.txt"));
    }

    /// <summary>
    /// A refresh a place the walk cannot see past stops among its merges ends refused (13) naming the place beside how far
    /// it went: the paths it handed and each merge that finished recorded in its seed, as for any stop part way.
    /// </summary>
    [Fact]
    public async Task ARefreshAnUntoldPlaceStopsAmongItsMerges_EndsRefusedNamingIt_RecordingEverythingElse()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "m1.txt", "one\ntwo\n");
        OrchestrationKit.Write(kit.Main, "m2.txt", "a\nb\n");
        await kit.Harness.CommitAllAsync(kit.Main, "two files both trees will change", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(worktree, "m1.txt", "ONE\ntwo\n");
        OrchestrationKit.Write(kit.Main, "m1.txt", "one\ntwo\nTHREE\n");
        OrchestrationKit.Write(worktree, "m2.txt", "A\nb\n");
        OrchestrationKit.Write(kit.Main, "m2.txt", "a\nb\nC\n");
        var files = new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "m2.txt"), at => new Core.FileSystem.UntoldPathException(at, worktree, UntoldPast.Why));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Merge = ["m1.txt", "m2.txt"] }, apply: true, Token);
        var raised = Assert.IsType<Core.FileSystem.UntoldPathException>(files.Raised);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.StartsWith(
            $"Refreshing agent 'ag' of 'o1' stopped after 1 of 1 path(s) and merging 1 of 2: {KnownCauses.Refusal(raised).Message} Its seed records the 1 handed, the 1 merged; ",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), seed.Paths["a.txt"]);
        Assert.Equal(await DigestAsync(kit.Main, "m1.txt"), seed.Paths["m1.txt"]);
        Assert.False(seed.Paths.ContainsKey("m2.txt"));
    }

    /// <summary>A path an agent was handed as a deletion that the main tree has since restored is handed again: its file goes back.</summary>
    [Fact]
    public async Task Refreshing_HandsAgainAPathHandedAsADeletionThatTheMainTreeRestored()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        var worktree = await kit.CreateAgentAsync("ag");
        Assert.False(File.Exists(Path.Combine(worktree, "b.txt")));

        await kit.GitAsync(kit.Main, "checkout", "--", "b.txt");

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("b.txt"), apply: true, Token);
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("two\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Contains("b.txt", seed.Paths.Keys);
        Assert.DoesNotContain("b.txt", seed.Absent ?? []);
    }

    /// <summary>
    /// A dry run given several paths names every one it would hand: a stale copy the main tree's status no longer lists
    /// among them, which a consumer's dry run left out of its count without a word.
    /// </summary>
    [Fact]
    public async Task ARefreshDryRun_NamesEveryPathGivenItWouldHand()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        var worktree = await kit.CreateAgentAsync("ag");
        await kit.GitAsync(kit.Main, "checkout", "--", "b.txt");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt", "b.txt"), apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.StartsWith("dry run: 2 path(s) would be refreshed", dry.Message, StringComparison.Ordinal);
        Assert.Equal(["  a.txt", "  b.txt"], dry.Details);
        Assert.Equal("two\nmain edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// seed-agent weighs as refresh-agent does: what the main tree committed since the agent's base is handed to it too, so
    /// its base not being the main tree's HEAD leaves it nothing stale.
    /// </summary>
    [Fact]
    public async Task SeedingAgain_HandsWhatTheMainTreeCommittedSinceTheAgentsBase()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal("seeded agent 'ag' of 'o1' with 1 path(s)", seeded.Message);
        Assert.Equal("two\ncommitted\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Contains("b.txt", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>
    /// An agent made after the main tree committed is made from that commit, and handed only what is uncommitted on top of
    /// it: nothing it starts from is stale.
    /// </summary>
    [Fact]
    public async Task AnAgentMadeAfterTheMainTreeCommitted_IsMadeFromThatCommit_AndHandedWhatIsUncommitted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "before the agent", Token);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nuncommitted\n");

        var worktree = await kit.CreateAgentAsync("ag");

        Assert.Equal(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token), kit.Record("ag").Base);
        Assert.Equal("two\ncommitted\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal("one\nuncommitted\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
    }

    /// <summary>
    /// Forced, seeding again hands the main tree's whole uncommitted state over the agent's own changes, as making it did:
    /// a file the main tree holds uncommitted and has not moved since it was handed among them, though weighing alone would
    /// leave it as the agent changed it.
    /// </summary>
    [Fact]
    public async Task SeedingAgainForced_HandsTheMainTreesUncommittedFile_OverTheAgentsChange_ThoughTheMainTreeLeftItAsHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
        var forced = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.True(forced.Succeeded, OrchestrationKit.Describe(forced));
        Assert.Equal("two\nmain edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A refresh given paths weighs what the main tree committed under them alone: a change it committed elsewhere is
    /// neither handed nor listed.
    /// </summary>
    [Fact]
    public async Task RefreshingUnderAPath_HandsOnlyWhatTheMainTreeCommittedUnderIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "docs/new.md", "new\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted elsewhere\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("refreshed 1 path(s) into agent 'ag' of 'o1', recorded as handed to it, so its fold leaves them out", applied.Message);
        Assert.Equal("  docs/new.md", applied.Details![0]);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// What a person changed in a file of the main tree git was told not to look at is never handed to an agent, however it is
    /// asked for: a setting or a secret of their machine, which a model would read. The agent keeps its copy, and the answer
    /// names the path and says nothing of what it holds. It is so where the main tree committed a change of the file first,
    /// where the change was staged before the mark, where the agent was handed the file before it was marked, and where the
    /// path is named as a stale copy.
    /// </summary>
    /// <param name="verb">What hands: the making of an agent, a seed forced, a refresh of everything, or one naming a stale copy.</param>
    /// <param name="before">What came before the person's change: a commit of the file, a staging of it, a hand-over of it, or nothing.</param>
    /// <param name="mark">The mark.</param>
    [Theory]
    [InlineData("refresh", "committed", "--skip-worktree")]
    [InlineData("refresh", "committed", "--assume-unchanged")]
    [InlineData("refresh", "handed", "--assume-unchanged")]
    [InlineData("stale", "nothing", "--skip-worktree")]
    [InlineData("seed", "committed", "--skip-worktree")]
    [InlineData("create", "staged", "--skip-worktree")]
    public async Task APersonsChangeInAMarkedFile_IsNeverHandedToAnAgent(string verb, string before, string mark)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var kept = "two\n";

        if (before == "handed")
        {
            OrchestrationKit.Write(kit.Main, "b.txt", kept = "two\nhanded\n");
        }

        var worktree = verb == "create" ? kit.Worktree("ag") : await kit.CreateAgentAsync("ag");

        if (before is "committed" or "staged")
        {
            OrchestrationKit.Write(kit.Main, "b.txt", $"two\n{before}\n");
            await kit.GitAsync(kit.Main, "add", "--", "b.txt");
        }

        if (before == "committed")
        {
            await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        }

        await kit.GitAsync(kit.Main, "update-index", mark, "--", "b.txt");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmy secret\n");

        // Something of the main tree's that is handed as ever, beside it.
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nshown\n");

        var answered = verb switch
        {
            "create" => await kit.Harness.AgentService.CreateAsync(kit.Main, "o1", "ag", "model-b", empty: false, session: null, Token),
            "seed" => await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token),
            "stale" => await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Stale = ["b.txt"] }, apply: true, Token),
            _ => await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token),
        };

        Assert.Equal(kept, OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal("one\nshown\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.True(answered.Succeeded, OrchestrationKit.Describe(answered));
        Assert.Contains(answered.Details!, line => line.StartsWith("not handed: b.txt - changed in the main tree where git was told not to look", StringComparison.Ordinal));
        Assert.DoesNotContain("my secret", OrchestrationKit.Describe(answered), StringComparison.Ordinal);
    }

    /// <summary>
    /// A refresh given paths hands again only what the agent was handed under them: a path it was handed elsewhere, which
    /// the main tree has moved since, stays as it was handed, for a refresh that names it.
    /// </summary>
    [Fact]
    public async Task RefreshingUnderAPath_HandsAgainOnlyWhatTheAgentWasHandedUnderIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nhanded\n");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmoved since\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmoved since\n");

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Contains("  docs/x.md", applied.Details!);
        Assert.DoesNotContain("  a.txt", applied.Details!);
        Assert.Equal("x\nmoved since\n", OrchestrationKit.Read(worktree, "docs/x.md"));
        Assert.Equal("one\nhanded\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A refresh asked for every path hands whatever the main tree moved anywhere in the tree, committed or not, off the
    /// paths never handed to an agent - the orchestrators' directory here, forced past its ignore rule - and takes no path
    /// beside it; the whole tree named as a path says to ask for every path instead.
    /// </summary>
    [Fact]
    public async Task RefreshingEveryPath_HandsWhateverTheMainTreeMoved_OffTheFloor_AndTakesNoPath()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "docs/new.md", "new\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        OrchestrationKit.Write(kit.Main, ".orchestrators/o1/note.md", "the orchestrator's own\n");
        await kit.GitAsync(kit.Main, "add", "--force", ".orchestrators/o1/note.md");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nnot committed\n");

        var both = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Paths = ["docs"] }, apply: true, Token);
        var whole = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("."), apply: true, Token);

        Assert.Equal(HarnessExit.UsageError, both.ExitCode);
        Assert.Equal("--all weighs every path the main tree moved, so it takes no path beside it: give the paths, or --all", both.Message);
        Assert.Equal(HarnessExit.UsageError, whole.ExitCode);
        Assert.Equal("'.' names the whole tree, not a path in it: pass --all to weigh every path the main tree moved", whole.Message);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal("dry run: 3 path(s) would be refreshed into agent 'ag' of 'o1'; pass --apply to hand them over", dry.Message);
        Assert.Equal(["  a.txt", "  b.txt", "  docs/new.md"], dry.Details!.Take(3));

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("one\ncommitted\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("two\nnot committed\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal("new\n", OrchestrationKit.Read(worktree, "docs/new.md"));
        Assert.False(File.Exists(Path.Combine(worktree, ".orchestrators", "o1", "note.md")));

        var again = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every changed path", again.Message);
    }

    /// <summary>
    /// A refresh refused over paths the agent changed names every one of them, and the arguments that leave them as they
    /// are; given those, it hands every other path, says which it left, and leaves each as the agent changed it, its own
    /// work for its fold to weigh. Nothing is left out that nobody named: one of two named still refuses, naming both.
    /// </summary>
    [Fact]
    public async Task ARefreshRefusedOverTheAgentsChanges_NamesEachAndHowToLeaveThem_AndHandsTheRestOnceTheyAreNamed()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        File.Delete(Path.Combine(worktree, "b.txt"));
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "docs/with space.md", "new\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        OrchestrationKit.Write(worktree, "docs/with space.md", "the agent's\n");

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "Agent 'ag' of 'o1' changed 3 of the path(s) to refresh - a.txt, b.txt, docs/with space.md - and refreshing would undo those changes. Nothing was copied.",
            refused.Message);
        // Each path both trees changed says what a merge of the two gives, and the conflicts are shown under the paths.
        Assert.Equal(
            [
                "  a.txt   (a three-way merge of the two conflicts in 1 place(s), shown below)",
                "  b.txt",
                "  docs/with space.md   (no three-way merge is offered: both trees made it, and neither held a file there before)",
            ],
            refused.Details!.Take(3));
        Assert.StartsWith("conflicts of 'a.txt', 1 place(s) - as the main tree holds it, as both trees held it, as the agent holds it:", refused.Details![3], StringComparison.Ordinal);
        Assert.Equal(
            [
                "To hand it every other path and leave these as it changed them, run again with --except <path> for each:",
                "  --except a.txt --except b.txt --except \"docs/with space.md\"",
                "--except says the path stays the agent's change, for its fold to weigh against what the main tree holds; it is not a --force.",
                $"log {kit.Layout.LogFile("ag")}",
            ],
            refused.Details.TakeLast(4));
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var one = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["a.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, one.ExitCode);
        Assert.Contains("changed 2 of the path(s) to refresh - b.txt, docs/with space.md -", one.Message, StringComparison.Ordinal);
        Assert.Contains("  --except a.txt --except b.txt --except \"docs/with space.md\"", one.Details!);
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var request = new RefreshRequest { All = true, Except = ["a.txt", "b.txt", "docs/with space.md"] };
        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", request, apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal(
            ["  docs/x.md", "3 path(s) it changed, named with --except, to leave as it changed them:", "  a.txt", "  b.txt", "  docs/with space.md"],
            dry.Details!.Take(5));
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", request, apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("refreshed 1 path(s) into agent 'ag' of 'o1', recorded as handed to it, so its fold leaves them out", applied.Message);
        Assert.Equal(
            ["  docs/x.md", "3 path(s) it changed, named with --except, left as it changed them:", "  a.txt", "  b.txt", "  docs/with space.md"],
            applied.Details!.Take(5));
        Assert.Equal("x\ncommitted\n", OrchestrationKit.Read(worktree, "docs/x.md"));
        Assert.Equal("one\nagent edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.False(File.Exists(Path.Combine(worktree, "b.txt")));
        Assert.Equal("the agent's\n", OrchestrationKit.Read(worktree, "docs/with space.md"));
        Assert.DoesNotContain("a.txt", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Weighed);

        var again = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", request, apply: true, Token);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every other changed path", again.Message);
        Assert.Equal("3 path(s) it changed, named with --except, left as it changed them:", again.Details![0]);
    }

    /// <summary>
    /// A refresh that stops part way says the line that asks for it again with everything it was asked - its paths, or
    /// --all, and each path left as the agent changed it. Said bare, that line asked for another refresh: of the
    /// registries' directory alone, and refused over the very changes this one was told to leave.
    /// </summary>
    [Theory]
    [InlineData(true, "--all --except a.txt")]
    [InlineData(false, "a.txt b.txt docs --except a.txt")]
    public async Task ARefreshThatStopsPartWay_SaysTheLineThatAsksForItAgain_WithEverythingItWasAsked(bool all, string asked)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var agents = kit.Harness.Agents(new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "docs", "x.md")), kit.Harness.AnchorRegistryService);
        var request = all ? new RefreshRequest { All = true, Except = ["a.txt"] } : new RefreshRequest { Paths = ["a.txt", "b.txt", "docs"], Except = ["a.txt"] };

        var stopped = await agents.RefreshAsync(kit.Main, "o1", "ag", request, apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Refreshing agent 'ag' of 'o1' stopped after 1 of 2 path(s): ", stopped.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            $"Its seed records the 1 handed; run 'dssharness refresh-agent o1 ag {asked} --apply' again once that is dealt with.",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.Equal("one\nagent edit\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>The arguments that ask for a refresh again are its own, each as a command line takes it: none for the registries' directory.</summary>
    [Fact]
    public void TheArgumentsThatAskForARefreshAgain_AreItsOwn()
    {
        Assert.Equal(string.Empty, new RefreshRequest().Arguments());
        Assert.Equal("--all", new RefreshRequest { All = true }.Arguments());
        Assert.Equal("docs \"with space\"", RefreshRequest.Under("docs", "with space").Arguments());
        Assert.Equal("docs --except a.txt --except \"b c.txt\"", new RefreshRequest { Paths = ["docs"], Except = ["a.txt", "b c.txt"] }.Arguments());
        Assert.Equal("--all --except a.txt --stale b.txt --stale \"c d.txt\"", new RefreshRequest { All = true, Except = ["a.txt"], Stale = ["b.txt", "c d.txt"] }.Arguments());
        Assert.Equal("src --stale b.txt --merge \"c d.txt\"", new RefreshRequest { Paths = ["src"], Stale = ["b.txt"], Merge = ["c d.txt"] }.Arguments());
    }

    /// <summary>
    /// A copy the agent holds that is the main tree's own file at an earlier commit is said to be one in the refusal over
    /// its changes, with that commit and the arguments that hand it the main tree's copy instead; named with --stale, it is
    /// handed like any other path, listed apart with its commit, and recorded as handed.
    /// </summary>
    [Fact]
    public async Task ACopyThatIsTheMainTreesFileAtAnEarlierCommit_IsSaidToBeOne_AndNamedWithStale_IsHandedAndRecorded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var first = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version", Token);
        var at = $"its bytes are the main tree's at {Core.Output.ReportText.Commit(first)}";

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "Agent 'ag' of 'o1' changed 1 of the path(s) to refresh - a.txt - and refreshing would undo those changes. Nothing was copied.",
            refused.Message);
        Assert.StartsWith($"  a.txt   ({at}; a three-way merge of the two conflicts in 1 place(s), shown below)", refused.Details![0], StringComparison.Ordinal);
        Assert.Equal(
            [
                "To hand it every other path and leave these as it changed them, run again with --except <path> for each:",
                "  --except a.txt",
                "1 of them holds bytes the main tree itself held at that path: copies gone stale, where nobody changed them on purpose. To hand it the "
                    + "main tree's copy of each instead, name them:",
                "  --stale a.txt",
                "--except says the path stays the agent's change, for its fold to weigh against what the main tree holds; --stale says its copy is "
                    + "not the agent's work, and is taken only where the main tree's history holds those very bytes at that path. None is a --force.",
                $"log {kit.Layout.LogFile("ag")}",
            ],
            refused.Details.SkipWhile(line => !line.StartsWith("To hand it", StringComparison.Ordinal)));

        var request = new RefreshRequest { Paths = ["a.txt"], Stale = ["a.txt"] };
        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", request, apply: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Equal("dry run: 1 path(s) would be refreshed into agent 'ag' of 'o1'; pass --apply to hand them over", dry.Message);
        Assert.Equal(
            ["1 path(s) named with --stale, whose copy is the main tree's own at an earlier commit, to hand the main tree's copy:", $"  a.txt   ({at})"],
            dry.Details!.Take(2));
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", request, apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal(
            ["1 path(s) named with --stale, whose copy is the main tree's own at an earlier commit, handed the main tree's copy:", $"  a.txt   ({at})"],
            applied.Details!.Take(2));
        Assert.Equal("one\nthird\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["a.txt"]);
    }

    /// <summary>
    /// A copy committed with carriage returns, in a repository that converts line endings, is read as git would store it
    /// - its carriage returns kept, as git keeps them for a file its index holds so - and so proved the main tree's own at
    /// the earlier commit that holds those bytes, and handed with --stale. (Refused at 0.6.13 as bytes the main tree's
    /// history never held.)
    /// </summary>
    [Theory]
    [InlineData("core.autocrlf")]
    [InlineData("text=auto")]
    public async Task ACopyCommittedWithCarriageReturns_IsProvedTheMainTreesOwn_AndHandedWithStale(string converting)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "first\r\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the first version", Token);
        var first = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        await AgentFoldMergeTests.ConvertLineEndingsAsync(kit, converting);
        OrchestrationKit.Write(kit.Main, "a.txt", "first\r\nsecond\r\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "first\r\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "first\r\nthird\r\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version", Token);

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"  a.txt   (its bytes are the main tree's at {Core.Output.ReportText.Commit(first)}", refused.Details![0], StringComparison.Ordinal);

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["a.txt"], Stale = ["a.txt"] }, apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("first\r\nthird\r\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// In a repository that leaves files unexamined - <c>core.ignoreStat</c>, under which the agent's worktree is made with
    /// every entry marked unchanged - the agent's edit of a file it was handed is read as it stands: no commit holds it, so
    /// --stale is refused and the edit kept. (Read as its base's blob where it was staged into a copy of the worktree's
    /// index, proved stale, and the main tree's copy written over it.)
    /// </summary>
    [Fact]
    public async Task WhereGitIgnoresStat_AnAgentsEditIsNeverProvedStale_AndIsKept()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        await kit.GitAsync(kit.Main, "config", "core.ignoreStat", "true");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "the agent's own edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version", Token);

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["a.txt"], Stale = ["a.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal("the agent's own edit\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// Where the main tree's history holds the agent's very bytes at a path across several commits in a row - another
    /// path's commits among them - the commit named is the newest of the run: what a person finds first in the log is
    /// what the line says the main tree holds.
    /// </summary>
    [Fact]
    public async Task ACopyTheMainTreeHeldAtSeveralEqualCommits_IsNamedByTheNewest()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version of the first", Token);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "another path, the first unchanged", Token);
        var equal = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version of the first", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nfourth\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the fourth version of the first", Token);

        // The agent puts both copies back to versions below its base: its own changes, and stale.
        OrchestrationKit.Write(worktree, "a.txt", "one\nsecond\n");
        OrchestrationKit.Write(worktree, "b.txt", "two\n");

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt", "b.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"  a.txt   (its bytes are the main tree's at {Core.Output.ReportText.Commit(equal!)}", refused.Details![0], StringComparison.Ordinal);
        Assert.StartsWith("  b.txt   (its bytes are the main tree's at ", refused.Details![1], StringComparison.Ordinal);
        Assert.Equal("one\nsecond\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A --stale naming a path the main tree holds a link or a directory git will not look into at names neither a stale
    /// copy nor a hand-over: the path is named as itself among what is not handed, and nothing fails - where reading the
    /// main tree's copy as a file would have failed the whole command, and weighing it as a stale copy would have said
    /// both that it is handed and that it is not.
    /// </summary>
    [Fact]
    public async Task AStaleNameForAPathTheMainTreeHoldsALinkOrADirectoryAt_IsNamedAsItself_NeverStale()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version", Token);
        File.Delete(Path.Combine(kit.Main, "a.txt"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(kit.Main, "a.txt"), Path.Combine(kit.Main, "docs", "x.md")));
        await kit.Harness.CommitAllAsync(kit.Main, "a link where the file was", Token);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(
            kit.Main, "o1", "ag", new RefreshRequest { All = true, Stale = ["a.txt"] }, apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Contains(refreshed.Details!, line => line.StartsWith("not handed: a.txt - a symbolic link the main tree committed", StringComparison.Ordinal));
        Assert.DoesNotContain(refreshed.Details!, line => line.StartsWith("1 path(s) named with --stale", StringComparison.Ordinal));

        using var other = new TempDirectory();
        kit = await OrchestrationKit.PrepareAsync(other);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version", Token);
        File.Delete(Path.Combine(kit.Main, "a.txt"));
        await kit.Harness.InitializeGitRepositoryAsync(Directory.CreateDirectory(Path.Combine(kit.Main, "a.txt")).FullName, Token);

        var unlooked = await kit.Harness.AgentService.RefreshAsync(
            kit.Main, "o1", "ag", new RefreshRequest { All = true, Stale = ["a.txt"] }, apply: true, Token);

        Assert.True(unlooked.Succeeded, OrchestrationKit.Describe(unlooked));
        Assert.Contains(unlooked.Details!, line => line.StartsWith("not handed: a.txt - a directory git will not look into", StringComparison.Ordinal));
        Assert.DoesNotContain(unlooked.Details!, line => line.StartsWith("1 path(s) named with --stale", StringComparison.Ordinal));
    }

    /// <summary>
    /// A --stale naming a path whose copy in the agent is a link is refused naming it - the agent holds no file there -
    /// never read as the file the link leads to and never failing the whole command.
    /// </summary>
    [Fact]
    public async Task AStaleNameForAPathWhoseAgentCopyIsALink_IsRefusedNamingIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        File.Delete(Path.Combine(worktree, "a.txt"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(worktree, "a.txt"), Path.Combine(worktree, "b.txt")));

        var refused = await kit.Harness.AgentService.RefreshAsync(
            kit.Main, "o1", "ag", new RefreshRequest { All = true, Stale = ["a.txt"] }, apply: true, Token);

        Assert.True(refused.ExitCode == HarnessExit.Refused, OrchestrationKit.Describe(refused));
        Assert.Equal("--stale 'a.txt': the agent holds no file there, and a deletion is its change. --except leaves it. Nothing was copied.", refused.Message);
    }

    /// <summary>
    /// A path below a link the agent made of its directory is none its worktree holds, whatever the link leads to - the
    /// main tree's file, the one its history held there, another, or none: the agent's deletion of it, which a refresh
    /// refuses to undo, offering no merge and no proof that it is stale, and leaves where it is named. Nothing looks it up
    /// through the link, git is not asked to read it, and nothing the link leads to is written.
    /// </summary>
    /// <param name="there">What the link leads to holds at the path; null for nothing.</param>
    [Theory]
    [InlineData("x\nmoved\n")]
    [InlineData("x\n")]
    [InlineData("x\nanother's\n")]
    [InlineData(null)]
    public async Task APathBelowALinkTheAgentMade_IsItsDeletion_AndNothingLooksThroughTheLink(string? there)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "docs/y.md", "y\n");
        var worktree = await kit.CreateAgentAsync("ag");
        Directory.Delete(Path.Combine(worktree, "docs"), recursive: true);

        if (there is not null)
        {
            OrchestrationKit.Write(elsewhere.Path, "x.md", there);
            OrchestrationKit.Write(elsewhere.Path, "y.md", "y\n");
        }

        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(worktree, "docs"), elsewhere.Path));
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmoved\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmoved\n");
        File.Delete(Path.Combine(kit.Main, "docs", "y.md"));
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(worktree, "docs"));
        var read = new List<string>();
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService, new InterceptingGitClient(kit.Harness.GitClient) { BeforeListStagedIds = read.AddRange });

        var refused = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);
        var stale = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Stale = ["docs/x.md"] }, apply: true, Token);

        Assert.True(refused.ExitCode == HarnessExit.Refused, OrchestrationKit.Describe(refused));
        Assert.Contains("changed 1 of the path(s) to refresh - docs/x.md - and refreshing would undo those changes", refused.Message);
        Assert.DoesNotContain(refused.Details!, line => line.Contains(RefreshRequest.StaleOption, StringComparison.Ordinal) || line.Contains(FoldAllowances.MergeOption, StringComparison.Ordinal));
        Assert.Equal("--stale 'docs/x.md': the agent holds no file there, and a deletion is its change. --except leaves it. Nothing was copied.", stale.Message);

        var left = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["docs/x.md"] }, apply: true, Token);

        Assert.True(left.Succeeded, OrchestrationKit.Describe(left));
        Assert.Equal("one\nmoved\n", OrchestrationKit.Read(worktree, "a.txt"));

        // What the main tree deleted is gone from both, whatever the link leads to.
        Assert.Contains("docs/y.md", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Absent!);
        Assert.Empty(read);
        Assert.Empty(files.Looked);
        Assert.Equal(there is null ? [] : new[] { there, "y\n" }, Directory.GetFiles(elsewhere.Path).Order(StringComparer.Ordinal).Select(File.ReadAllText));
    }

    /// <summary>
    /// Seeding an agent again reads a path below a link it made of its directory as none its worktree holds: a path handed
    /// to it there is its change, refused though the link leads to the very copy it was handed, and one the main tree
    /// deleted since is no more to delete, though the link leads to one. Nothing looks it up through the link, and
    /// nothing the link leads to is written.
    /// </summary>
    [Fact]
    public async Task SeedingAgain_LooksAtNothingBelowALinkTheAgentMade()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nhanded\n");
        OrchestrationKit.Write(elsewhere.Path, "x.md", "x\nhanded\n");
        var worktree = await kit.CreateAgentAsync("ag");
        Directory.Delete(Path.Combine(worktree, "docs"), recursive: true);
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(worktree, "docs"), elsewhere.Path));
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(worktree, "docs"));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var refused = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(refused.ExitCode == HarnessExit.Refused, OrchestrationKit.Describe(refused));
        Assert.Contains("docs/x.md", refused.Message, StringComparison.Ordinal);
        Assert.Contains("of its own", refused.Message, StringComparison.Ordinal);

        File.Delete(Path.Combine(kit.Main, "docs", "x.md"));

        var forced = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        Assert.True(forced.Succeeded, OrchestrationKit.Describe(forced));
        Assert.Contains("docs/x.md", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Absent!);
        Assert.Empty(files.Looked);
        Assert.Equal("x\nhanded\n", OrchestrationKit.Read(elsewhere.Path, "x.md"));
    }

    /// <summary>
    /// Seeding an agent again is refused over every change of its own, whatever its git status says of it, by the one rule its
    /// fold weighs them by: a file it was handed that git ignores, changed since; one it was handed and put back as its base
    /// holds it, which leaves its status; and one of its own making that git ignores, where the main tree now holds a file.
    /// Each is named, its copy stays, and only --force hands the main tree's over it. Red where the seed asks git's status
    /// alone (AgentService.SeedLiveAsync).
    /// </summary>
    /// <param name="change">What the agent did.</param>
    [Theory]
    [InlineData("changed an ignored one")]
    [InlineData("put one back")]
    [InlineData("made an ignored one")]
    public async Task SeedingAgain_IsRefusedOverAChangeItsStatusNeverLists_NamingIt(string change)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, ".gitignore", "*.local\n");
        await kit.GitAsync(kit.Main, "add", ".gitignore");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "ignores");
        var worktree = await kit.CreateAgentAsync("ag");
        var agents = kit.Harness.AgentService;
        var path = change == "put one back" ? "a.txt" : "gen.local";
        var own = change == "put one back" ? OrchestrationKit.Read(worktree, "a.txt") : "the agent's\n";

        if (change != "made an ignored one")
        {
            await MainHoldsAsync("handed\n");
            var seeded = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
            Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
            Assert.Equal("handed\n", OrchestrationKit.Read(worktree, path));
        }

        OrchestrationKit.Write(worktree, path, own);
        await MainHoldsAsync("the main tree's\n");

        var refused = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(own, OrchestrationKit.Read(worktree, path));
        Assert.Equal(
            (HarnessExit.Refused, $"Agent 'ag' of 'o1' already holds 1 changed path(s) of its own - {path} - and seeding it now would overwrite them. "
                + "Seed an agent before it starts; --empty hands it nothing more, and --force seeds it anyway."),
            (refused.ExitCode, refused.Message));

        // Each said as what it is, with what keeps it: a fold where one takes it, and a refresh of everything else.
        IReadOnlyList<string> keeps = change == "made an ignored one"
            ? [$"  {path}: made by it; git ignores it, so no fold takes it - copy it elsewhere to keep it"]
            : [$"  {path}: handed to it, and changed by it since", "to keep what a fold takes, fold it into the main tree first, then seed it again: 'dssharness fold-agent o1 ag'"];
        Assert.Equal([.. keeps, $"to hand it every other path and leave these as they are: 'dssharness refresh-agent o1 ag --all --except {path}'"], refused.Details!.SkipLast(1));
        Assert.StartsWith("log ", refused.Details![^1], StringComparison.Ordinal);

        var refreshed = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = [path] }, apply: false, Token);
        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));

        var forced = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        Assert.True(forced.Succeeded, OrchestrationKit.Describe(forced));
        Assert.Equal("the main tree's\n", OrchestrationKit.Read(worktree, path));

        async Task MainHoldsAsync(string text)
        {
            OrchestrationKit.Write(kit.Main, path, text);
            await kit.GitAsync(kit.Main, "add", "--force", path);
        }
    }

    /// <summary>
    /// A file git ignores that an agent was handed and left alone is not its change: seeding it again goes on, and hands it
    /// the main tree's file as it stands now. Red where every file it was handed is taken for its own.
    /// </summary>
    [Fact]
    public async Task SeedingAgain_GoesOnOverAnIgnoredFileItWasHandedAndLeftAlone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, ".gitignore", "*.local\n");
        await kit.GitAsync(kit.Main, "add", ".gitignore");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "ignores");
        var worktree = await kit.CreateAgentAsync("ag");

        foreach (var text in new[] { "handed\n", "handed again\n" })
        {
            OrchestrationKit.Write(kit.Main, "gen.local", text);
            await kit.GitAsync(kit.Main, "add", "--force", "gen.local");

            var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

            Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
            Assert.Equal(text, OrchestrationKit.Read(worktree, "gen.local"));
        }
    }

    /// <summary>
    /// Deleting an agent with its work discarded names every change of its own that is lost, one its git status never lists
    /// among them: a file it was handed that git ignores, changed since. Red where the status alone is read
    /// (AgentFold.DiscardedAsync).
    /// </summary>
    [Fact]
    public async Task DeletingAnAgent_ItsWorkDiscarded_NamesAnIgnoredFileItChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, ".gitignore", "*.local\n");
        await kit.GitAsync(kit.Main, "add", ".gitignore");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "ignores");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "gen.local", "handed\n");
        await kit.GitAsync(kit.Main, "add", "--force", "gen.local");
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        OrchestrationKit.Write(worktree, "gen.local", "the agent's\n");

        var dry = await kit.DeleteAsync("ag", apply: false, discard: true);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Contains("2 changed path(s) discarded:", dry.Details!);
        Assert.Contains("  .harness-config/lock.json", dry.Details!);
        Assert.Contains("  gen.local", dry.Details!);
        Assert.Contains("files git ignores that it was never handed are deleted with its worktree too, and are not listed", dry.Details!);
    }

    /// <summary>
    /// The refresh a refused seed names is one the refresh takes: it leaves out by name only what the refresh would be refused
    /// over - a path the main tree moved since - and neither a change of the agent's to a path the main tree left as it was
    /// handed, nor one both trees made alike. Red where every path the seed would hand is named.
    /// </summary>
    /// <param name="moved">What the main tree did at a.txt, which the agent changed.</param>
    /// <param name="excepts">What the line leaves out by name.</param>
    [Theory]
    [InlineData("nothing since it was handed", "")]
    [InlineData("the same change", "")]
    [InlineData("another change", " --except a.txt")]
    public async Task TheRefreshARefusedSeedNames_IsOneTheRefreshTakes(string moved, string excepts)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nthe agent's\n");
        OrchestrationKit.Write(worktree, "b.txt", "two\nthe agent's\n");

        if (moved != "nothing since it was handed")
        {
            OrchestrationKit.Write(kit.Main, "a.txt", moved == "the same change" ? "one\nthe agent's\n" : "one\nthe main tree's\n");
        }

        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmoved\n");

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        var line = Assert.Single(refused.Details!, detail => detail.StartsWith("to hand it every other path", StringComparison.Ordinal));
        Assert.Equal($"to hand it every other path and leave these as they are: 'dssharness refresh-agent o1 ag --all{excepts}'", line);

        foreach (var apply in new[] { false, true })
        {
            var ran = await RunPrintedAsync(kit, line, apply ? ["--apply"] : []);
            Assert.True(ran.Succeeded, ran.StandardOutput + ran.StandardError);
        }

        Assert.Equal("one\nthe agent's\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("two\nthe agent's\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal("x\nmoved\n", OrchestrationKit.Read(worktree, "docs/x.md"));
    }

    /// <summary>
    /// A path to be handed that both trees hold alike is nothing a seed would lose: both having put back what was handed, or
    /// made the same change, it goes on, and records the path as shared. Red where any change of the agent's refuses it.
    /// </summary>
    /// <param name="putBack">Whether both put the handed file back, rather than made one change each.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SeedingAgain_GoesOnOverAPathBothTreesHoldAlike(bool putBack)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var based = OrchestrationKit.Read(kit.Main, "a.txt");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        var worktree = await kit.CreateAgentAsync("ag");

        foreach (var tree in new[] { kit.Main, worktree })
        {
            OrchestrationKit.Write(tree, "a.txt", putBack ? based : "one\nboth\n");
        }

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["a.txt"]);
        Assert.Equal(OrchestrationKit.Read(kit.Main, "a.txt"), OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A file the main tree alone renamed in case and changed is no change of the agent's where its worktree finds a name in
    /// any case: a seed and a refresh hand it, both names one file. Red where the new name, which the agent's base holds
    /// nothing at, is taken for a file of the agent's making, and where the second name is held to what the first replaced.
    /// </summary>
    /// <param name="command">What hands it.</param>
    /// <param name="ignoresCase">Whether the repository says it ignores case.</param>
    [Theory]
    [InlineData("seed", true)]
    [InlineData("seed", false)]
    [InlineData("refresh everything", true)]
    [InlineData("refresh the new name", true)]
    public async Task AFileTheMainTreeAloneRenamedInCaseAndChanged_IsHanded_AndIsNoChangeOfTheAgents(string command, bool ignoresCase)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase);
        await kit.GitAsync(kit.Main, "mv", "-f", "a.txt", "A.txt");
        OrchestrationKit.Write(kit.Main, "A.txt", "one\nrenamed and changed\n");
        var agents = kit.Harness.AgentService;

        var handed = command == "seed"
            ? await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token)
            : await agents.RefreshAsync(kit.Main, "o1", "ag", command == "refresh everything" ? new RefreshRequest { All = true } : RefreshRequest.Under("A.txt"), apply: true, Token);

        Assert.True(handed.Succeeded, OrchestrationKit.Describe(handed));
        Assert.Equal("one\nrenamed and changed\n", OrchestrationKit.Read(worktree, "a.txt"));

        // Handed new bytes again, it is still no change of the agent's.
        OrchestrationKit.Write(kit.Main, "A.txt", "one\nchanged again\n");
        var again = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Equal("one\nchanged again\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// The agent's own change of a file the main tree renamed in case refuses the seed still, said once under the name the
    /// agent has it by - never as a second file it made that git ignores - and the refresh named takes both names.
    /// </summary>
    [Fact]
    public async Task AFileTheMainTreeRenamedInCase_ThatTheAgentChanged_RefusesTheSeed_SaidOnce()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: true);
        OrchestrationKit.Write(worktree, "a.txt", "one\nthe agent's\n");
        await kit.GitAsync(kit.Main, "mv", "-f", "a.txt", "A.txt");
        OrchestrationKit.Write(kit.Main, "A.txt", "one\nrenamed and changed\n");

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            [
                "  a.txt: changed by it, never handed to it",
                "to keep what a fold takes, fold it into the main tree first, then seed it again: 'dssharness fold-agent o1 ag'",
                "to hand it every other path and leave these as they are: 'dssharness refresh-agent o1 ag --all --except A.txt --except a.txt'",
            ],
            refused.Details!.SkipLast(1));

        var ran = await RunPrintedAsync(kit, refused.Details![2], "--apply");

        Assert.True(ran.Succeeded, ran.StandardOutput + ran.StandardError);
        Assert.Equal("one\nthe agent's\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A file handed under both its names, the main tree having renamed it in case, is one file for the fold: the agent's edit,
    /// deletion and merge of it each go in once, recorded under both, and nothing is left to fold. Red where each name is
    /// weighed: the second is then written over what the first left, and the fold stops part way.
    /// </summary>
    /// <param name="change">What the agent did, and the main tree with a merge.</param>
    [Theory]
    [InlineData("edit")]
    [InlineData("deletion")]
    [InlineData("merge")]
    [InlineData("merge under its old name")]
    [InlineData("settled under its old name")]
    public async Task AFileHandedUnderBothItsNames_IsFoldedOnce(string change)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: true);
        await kit.GitAsync(kit.Main, "mv", "-f", "a.txt", "A.txt");
        OrchestrationKit.Write(kit.Main, "A.txt", AgentFoldMergeTests.Text());
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        var allowances = new FoldAllowances();
        var expected = AgentFoldMergeTests.Text((2, "AGENT 2"));

        if (change == "deletion")
        {
            File.Delete(Path.Combine(worktree, "a.txt"));
        }
        else
        {
            OrchestrationKit.Write(worktree, "a.txt", expected);
        }

        if (change.StartsWith("merge", StringComparison.Ordinal) || change == "settled under its old name")
        {
            OrchestrationKit.Write(kit.Main, "A.txt", AgentFoldMergeTests.Text((9, "MAIN 9")));
            allowances = change == "settled under its old name" ? new FoldAllowances { Settled = ["a.txt"] } : new FoldAllowances { Merge = [change == "merge" ? "A.txt" : "a.txt"] };
            expected = allowances.Settled.Count == 0 ? AgentFoldMergeTests.Text((2, "AGENT 2"), (9, "MAIN 9")) : AgentFoldMergeTests.Text((9, "MAIN 9"));
        }

        var folded = await kit.FoldAsync("ag", apply: true, allowances);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        if (change == "deletion")
        {
            Assert.False(File.Exists(Path.Combine(kit.Main, "A.txt")));
            Assert.Equal(["A.txt", "a.txt"], seed.Absent);
        }
        else
        {
            Assert.Equal(expected, OrchestrationKit.Read(kit.Main, "A.txt"));
            Assert.Equal(expected, OrchestrationKit.Read(worktree, "a.txt"));
            Assert.Equal([await DigestAsync(kit.Main, "A.txt"), await DigestAsync(kit.Main, "A.txt")], new[] { seed.Paths["A.txt"], seed.Paths["a.txt"] });
        }

        // Nothing of it is the agent's own any more, under either name.
        var again = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);
        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
    }

    /// <summary>
    /// A file the agent and the main tree both renamed in case is one file under both names once folded: the main tree's next
    /// edit of it is handed by a seed and by a refresh, never taken for the agent's change. A seed that records the old name
    /// absent beside it, as 0.7.2's fold wrote it, is read so too. Red where the old name's absence is held against the file.
    /// </summary>
    /// <param name="refresh">Whether a refresh hands it, rather than a seed.</param>
    /// <param name="recordedAbsent">Whether the old name is recorded as 0.7.2's fold recorded it.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AFileBothTreesRenamedInCase_OnceFolded_IsNoChangeOfTheAgents(bool refresh, bool recordedAbsent)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: true);
        await kit.GitAsync(worktree, "mv", "-f", "a.txt", "A.txt");
        await kit.GitAsync(kit.Main, "mv", "-f", "a.txt", "A.txt");
        var folded = await kit.FoldAsync("ag", apply: true);
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));

        if (recordedAbsent)
        {
            var file = kit.Layout.SeedFile("ag");
            var record = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(file, Token))!.AsObject();
            record["paths"]!.AsObject().Remove("a.txt");
            record["absent"] = new System.Text.Json.Nodes.JsonArray("a.txt");
            await File.WriteAllTextAsync(file, record.ToJsonString(), Token);
        }

        OrchestrationKit.Write(kit.Main, "A.txt", "one\nthe main tree's next edit\n");

        var handed = refresh
            ? await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token)
            : await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(handed.Succeeded, OrchestrationKit.Describe(handed));
        Assert.Equal("one\nthe main tree's next edit\n", OrchestrationKit.Read(worktree, "A.txt"));
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;
        Assert.Equal((await DigestAsync(kit.Main, "A.txt"), 0), (seed.Paths["a.txt"], seed.Absent?.Count ?? 0));
    }

    /// <summary>
    /// A refresh merges a file under two names once, asked by either of them, and records it under both, so the agent's fold
    /// then writes the merge. Red where the name the main tree's git does not spell the file by merges nothing, and where the
    /// other name of a file merged still refuses the refresh.
    /// </summary>
    /// <param name="named">The name the merge is asked by.</param>
    [Theory]
    [InlineData("A.txt")]
    [InlineData("a.txt")]
    public async Task ARefreshMergesAFileUnderTwoNamesOnce_AskedByEither(string named)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file two will change", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: true);
        OrchestrationKit.Write(worktree, "a.txt", AgentFoldMergeTests.Text((2, "AGENT 2")));
        await kit.GitAsync(kit.Main, "mv", "-f", "a.txt", "A.txt");
        OrchestrationKit.Write(kit.Main, "A.txt", AgentFoldMergeTests.Text((9, "MAIN 9")));
        var both = AgentFoldMergeTests.Text((2, "AGENT 2"), (9, "MAIN 9"));

        var merged = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = [named], Merge = [named] }, apply: true, Token);

        Assert.True(merged.Succeeded, OrchestrationKit.Describe(merged));
        Assert.Equal(both, OrchestrationKit.Read(worktree, "a.txt"));
        var paths = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths;
        var main = await DigestAsync(kit.Main, "A.txt");
        Assert.Equal((main, main), (paths["A.txt"], paths["a.txt"]));

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Equal(both, OrchestrationKit.Read(kit.Main, "A.txt"));
    }

    /// <summary>
    /// The refresh a refused seed names leaves a file the agent deleted deleted, where the main tree renamed it in case and
    /// changed it: the new name is that file too. Red where only the old name is told as the agent's change, and the file comes
    /// back under the new one.
    /// </summary>
    /// <param name="handedFirst">Whether the agent was handed the file before it deleted it, rather than having it from its base.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRefreshARefusedSeedNames_NeverHandsBackAFileTheAgentDeleted_UnderItsNewCase(bool handedFirst)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (handedFirst)
        {
            OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        }

        var worktree = await kit.CreateAgentAsync("ag");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: true);
        File.Delete(Path.Combine(worktree, "a.txt"));
        await kit.GitAsync(kit.Main, "mv", "-f", "a.txt", "A.txt");
        OrchestrationKit.Write(kit.Main, "A.txt", "one\nrenamed and changed\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmoved\n");

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(handedFirst ? "  a.txt: handed to it, and deleted by it since" : "  a.txt: deleted by it, never handed to it", refused.Details![0]);

        var ran = await RunPrintedAsync(kit, refused.Details![2], "--apply");

        Assert.True(ran.Succeeded, ran.StandardOutput + ran.StandardError);
        Assert.False(File.Exists(Path.Combine(worktree, "A.txt")), "The refresh handed the deleted file back.");
        Assert.Equal("two\nmoved\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A plain seed refused over an agent whose making stopped part way names what works on one: neither the fold nor the
    /// refresh, which both refuse it, but the seed that finishes it with its files kept and the one that writes over them. With
    /// no seed recorded, each path is said to be a copy or its work, which nothing tells. Red where the fold and the refresh
    /// are named.
    /// </summary>
    /// <param name="recorded">Whether the making recorded what it handed.</param>
    /// <param name="option">Which of the two lines it names is run.</param>
    [Theory]
    [InlineData(false, "--empty")]
    [InlineData(false, "--force")]
    [InlineData(true, "--empty")]
    [InlineData(true, "--force")]
    public async Task ASeedRefusedOverAnAgentWhoseMakingStopped_NamesWhatFinishesIt(bool recorded, string option)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nhanded\n");
        var worktree = kit.Worktree("ag");
        var agents = kit.Harness.Agents(new AgentFoldMergeTests.UnwritableFile(kit.Harness.FileSystem, Path.Combine(worktree, "b.txt")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token)).ExitCode);

        if (!recorded)
        {
            File.Delete(kit.Layout.SeedFile("ag"));
        }

        OrchestrationKit.Write(worktree, "a.txt", "one\nthe agent's\n");

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"Agent 'ag' of 'o1' already holds 1 changed path(s) {(recorded ? "of its own" : "that may be its own")} - a.txt - ", refused.Message, StringComparison.Ordinal);
        Assert.Equal(
            [
                recorded ? "  a.txt: handed to it, and changed by it since" : "  a.txt: a copy its making handed it, or its own work: no seed records which",
                "making it stopped part way, so neither a fold nor a refresh takes it until a seed finishes it: 'dssharness seed-agent o1 ag --empty' finishes it, leaves "
                    + "each of these as its own and hands it nothing of the rest of the main tree's uncommitted state, and 'dssharness seed-agent o1 ag --force' finishes it and writes the main tree's over them",
            ],
            refused.Details!.SkipLast(1));

        var lines = refused.Details![1];
        var ran = await RunPrintedAsync(kit, option == "--empty" ? lines[..lines.IndexOf(" finishes it, leaves", StringComparison.Ordinal)] : lines);

        Assert.True(ran.Succeeded, ran.StandardOutput + ran.StandardError);
        Assert.Equal(option == "--empty" ? "one\nthe agent's\n" : "one\nhanded\n", OrchestrationKit.Read(worktree, "a.txt"));

        // Whole now: what it holds of its own is the fold's to weigh, and the refresh takes it.
        var refreshed = await kit.Harness.AgentService.RefreshAsync(
            kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = option == "--empty" && !recorded ? ["a.txt"] : [] }, apply: false, Token);
        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
    }

    /// <summary>
    /// A path in a submodule the agent has checked out is told as that, whoever changed what is there: the seed and the refresh
    /// say it lies in the submodule and that moving the agent's base brings it in, never that the agent made it or that git
    /// ignores it. Red where whose the files are is asked first.
    /// </summary>
    /// <param name="refresh">Whether it is refreshed, rather than seeded.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APathInASubmoduleTheAgentHasCheckedOut_IsToldAsThat_NeverAsItsOwnFile(bool refresh)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var nested = Path.Combine(kit.Main, "vendor", "lib");
        await AgentFoldTests.MakeSubmoduleAsync(kit, nested, file: "the library's\n", committed: true);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "vendor/lib/x.c", "the submodule's\n");
        await TurnTheSubmoduleIntoFilesAsync(kit, nested, committed: false);

        var refused = refresh
            ? await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token)
            : await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"{(refresh ? "Refreshing" : "Seeding")} agent 'ag' of 'o1' would write into or remove from ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("'vendor/lib/x.c' in 'vendor/lib'", refused.Message, StringComparison.Ordinal);
        Assert.Equal("the submodule's\n", OrchestrationKit.Read(worktree, "vendor/lib/x.c"));
    }

    /// <summary>
    /// A file the agent's session saves as the main tree holds it, between a refresh's weighing of it and the question whether
    /// both are alike, is never recorded as shared at the bytes it held before. Red where that question reads it again.
    /// </summary>
    [Fact]
    public async Task AFileTheAgentMadeAlikeAsItWasWeighed_IsNeverRecordedAtWhatItHeldBefore()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var copy = Path.Combine(worktree, "a.txt");
        var agents = kit.Harness.Agents(
            new AgentFoldMergeTests.MeanwhileFileSystem(kit.Harness.FileSystem, copy, 5, () => File.WriteAllText(copy, "one\nmain edit\n")),
            kit.Harness.AnchorRegistryService);

        await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.DoesNotContain(kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths, shared => shared.Key == "a.txt" && shared.Value != DigestAsync(kit.Main, "a.txt").GetAwaiter().GetResult());
    }

    /// <summary>Runs the last command line <paramref name="text"/> prints, quoted as it prints it, and <paramref name="more"/> after it.</summary>
    private static Task<ProcessResult> RunPrintedAsync(OrchestrationKit kit, string text, params string[] more)
    {
        const string Tool = "'dssharness ";
        var line = text[(text.LastIndexOf(Tool, StringComparison.Ordinal) + Tool.Length)..];

        return CliRunner.RunAsync([.. line[..line.IndexOf('\'', StringComparison.Ordinal)].Split(' '), .. more], Token, workingDirectory: kit.Main);
    }

    /// <summary>
    /// A link the agent holds where its seed records both trees without a file is the agent's own change, never the
    /// absence it was handed: seeding it again refuses, naming the path, and the link stays. Read as an absence, the seed
    /// would find nothing of the agent's to protect, hand the deletion it already shares over it and take the link away.
    /// </summary>
    [Fact]
    public async Task ALinkTheAgentHoldsWhereItsSeedRecordsAnAbsence_IsItsOwnChange_AndSeedingAgainRefuses()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");

        // A deletion of the main tree's, handed over, is recorded as an absence both trees share.
        File.Delete(Path.Combine(kit.Main, "a.txt"));
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Absent);

        var link = Path.Combine(worktree, "a.txt");
        var led = Path.Combine(kit.Main, "docs", "x.md");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, led));

        var refused = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(refused.ExitCode == HarnessExit.Refused, OrchestrationKit.Describe(refused));
        Assert.Equal(
            "Agent 'ag' of 'o1' already holds 1 changed path(s) of its own - a.txt - and seeding it now would overwrite them. Seed an agent before it starts; "
            + "--empty hands it nothing more, and --force seeds it anyway.",
            refused.Message);
        Assert.Equal(led, new FileInfo(link).LinkTarget);
        Assert.Equal("x\n", OrchestrationKit.Read(kit.Main, "docs/x.md"));
        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Absent);
    }

    /// <summary>
    /// What the main tree holds below a link of its own is never handed to an agent as the tree's. A junction, which git
    /// looks through, refuses a refresh, a seeding and the making of an agent before anything is written, named itself
    /// once however many of its files git sees changed, and its files are no deletion; once it is committed past, or out
    /// of the paths refreshed, it stops nothing.
    /// </summary>
    [Fact]
    public async Task WhatTheMainTreeHoldsBelowAJunction_IsNeitherHandedNorDeleted_AndTheJunctionIsNamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has junctions.");

        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmoved\n");
        OrchestrationKit.Write(elsewhere.Path, "x.md", "x\nthrough the junction\n");
        OrchestrationKit.Write(elsewhere.Path, "z.md", "z, new through the junction\n");
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        TestLinks.Junction(Path.Combine(kit.Main, "docs"), elsewhere.Path);
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);
        const string Linked = "'docs' is a symbolic link, which is never handed to an agent as the file it leads to: commit it, or remove it, first. Nothing was handed over.";

        var refreshed = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);
        var seeded = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        Assert.Equal((HarnessExit.Refused, $"Agent 'ag' of 'o1' was not refreshed: {Linked} Nothing was copied."), (refreshed.ExitCode, refreshed.Message));
        Assert.Equal((HarnessExit.Refused, $"Agent 'ag' of 'o1' was not seeded: {Linked} Nothing was written."), (seeded.ExitCode, seeded.Message));

        var only = await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.True(only.Succeeded, OrchestrationKit.Describe(only));
        Assert.Equal("one\nmoved\n", OrchestrationKit.Read(worktree, "a.txt"));

        await kit.Harness.CommitAllAsync(kit.Main, "what git sees through the junction", Token);

        var committed = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(committed.Succeeded, OrchestrationKit.Describe(committed));
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));
        Assert.False(File.Exists(Path.Combine(worktree, "docs", "z.md")), "A file git sees through the junction was handed to the agent.");
        Assert.Empty(files.Looked);
    }

    /// <summary>
    /// Below a symbolic link of the main tree's it holds nothing, as git has it, which looks beyond none: once the link is
    /// committed, the file the agent holds below it is a deletion handed to it, and the link itself is named and not
    /// handed. Nothing looks below the link, and nothing it leads to is written.
    /// </summary>
    [Fact]
    public async Task WhatTheMainTreeHoldsBelowASymbolicLink_IsNothing_SoTheAgentsFileThereIsADeletionHanded()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(elsewhere.Path, "x.md", "x\n");
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(kit.Main, "docs"), elsewhere.Path));
        await kit.Harness.CommitAllAsync(kit.Main, "the directory is a symbolic link now", Token);
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var refreshed = await agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.False(File.Exists(Path.Combine(worktree, "docs", "x.md")), "The agent's file below what is a symbolic link in the main tree was kept.");
        Assert.Contains("docs/x.md", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Absent!);
        Assert.Empty(files.Looked);
        Assert.Equal("x\n", OrchestrationKit.Read(elsewhere.Path, "x.md"));
    }

    /// <summary>
    /// The proof is git's: the agent's copy is weighed as git would store it, so one that differs from an earlier commit's
    /// file only by a line-ending conversion is that commit's file, and is handed as a stale copy.
    /// </summary>
    [Fact]
    public async Task ACopyDifferingFromAnEarlierCommitsFileOnlyInItsLineEndings_IsThatCommitsFile()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, ".gitattributes", "*.txt text eol=lf\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version, and how text is stored", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\r\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nthird\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the third version", Token);

        var applied = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["a.txt"], Stale = ["a.txt"] }, apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("one\nthird\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A --stale nothing proves is refused, nothing copied: a copy the main tree's history does not hold at that path, and
    /// a path the agent holds no file at, whose deletion is its change; several said together. One naming no path under
    /// those refreshed names nothing, and one naming a path also named with --except is a usage error.
    /// </summary>
    [Fact]
    public async Task AStaleNothingProves_IsRefused_AndNothingIsCopied()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "never committed\n");
        File.Delete(Path.Combine(worktree, "b.txt"));
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        const string Unproved = "--stale 'a.txt': its copy is no file the main tree's history held at that path, so "
            + "nothing proves it stale. --except leaves it as the agent's change, for its fold to weigh.";
        const string Deleted = "--stale 'b.txt': the agent holds no file there, and a deletion is its change. --except leaves it.";

        async Task<CommandOutcome> RefreshAsync(RefreshRequest request)
        {
            var outcome = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", request, apply: true, Token);

            Assert.Equal("never committed\n", OrchestrationKit.Read(worktree, "a.txt"));
            Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));
            return outcome;
        }

        var unproved = await RefreshAsync(new RefreshRequest { All = true, Except = ["b.txt"], Stale = ["a.txt"] });
        var deleted = await RefreshAsync(new RefreshRequest { All = true, Except = ["a.txt"], Stale = ["b.txt"] });
        var both = await RefreshAsync(new RefreshRequest { All = true, Stale = ["a.txt", "b.txt"] });
        var stray = await RefreshAsync(new RefreshRequest { Paths = ["docs"], Stale = ["a.txt"] });
        var twice = await RefreshAsync(new RefreshRequest { All = true, Except = ["a.txt"], Stale = ["a.txt"] });

        Assert.Equal((HarnessExit.Refused, $"{Unproved} Nothing was copied."), (unproved.ExitCode, unproved.Message));
        Assert.Equal((HarnessExit.Refused, $"{Deleted} Nothing was copied."), (deleted.ExitCode, deleted.Message));
        Assert.Equal((HarnessExit.Refused, "2 path(s) named with --stale are not proved stale, each said above. Nothing was copied."), (both.ExitCode, both.Message));
        Assert.Equal([$"  {Unproved}", $"  {Deleted}"], both.Details!.Take(2));
        Assert.Equal(
            (HarnessExit.Refused, "--stale 'a.txt' names no path under docs whose copy in the agent is not the main tree's, so it hands nothing: check its spelling. Nothing was copied."),
            (stray.ExitCode, stray.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "'a.txt' is named with both --except and --stale: a path is left as the agent changed it, or handed the main tree's copy, never both."),
            (twice.ExitCode, twice.Message));
    }

    /// <summary>
    /// --stale reaches a path the main tree did not move: a copy put back by hand to an older version, which the agent's
    /// fold would otherwise write into the main tree as its change, is handed the main tree's copy - and run again, the
    /// same line, finding the copy now the main tree's, is let stand.
    /// </summary>
    [Fact]
    public async Task AStaleNamingAPathTheMainTreeDidNotMove_HandsItTheMainTreesCopy_AndRunAgainIsLetStand()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\n");

        var unnamed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.True(unnamed.Succeeded, OrchestrationKit.Describe(unnamed));
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));

        var applied = await CliRunner.RunAsync(["refresh-agent", "o1", "ag", "a.txt", "--stale", "a.txt", "--apply"], Token, workingDirectory: kit.Main);

        Assert.Equal(0, applied.ExitCode);
        Assert.Equal("one\nsecond\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal(await DigestAsync(kit.Main, "a.txt"), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths["a.txt"]);

        var again = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["a.txt"], Stale = ["a.txt"] }, apply: true, Token);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every changed path under a.txt", again.Message);
    }

    /// <summary>
    /// The search of the main tree's history for a stale copy reads the whole of it, by git's own walk: a copy six hundred
    /// commits back is found the main tree's own there, and said so. A search cut at a number of commits found none, and
    /// sent a person to merge by hand what a refresh hands whole.
    /// </summary>
    [Fact]
    public async Task ACopySixHundredCommitsBack_IsFoundStale()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        // The kit's first commit holds a.txt as 'one'.
        var first = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the second version", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\n");
        await GitImport.CommitManyAsync(kit.Main, "a.txt", 600, at => $"version {at}\n", Token);

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"  a.txt   (its bytes are the main tree's at {Core.Output.ReportText.Commit(first)}", refused.Details![0], StringComparison.Ordinal);
        Assert.DoesNotContain(refused.Details, line => line.Contains("further back", StringComparison.Ordinal));
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A path left as the agent changed it is handed nothing, and is in the way of what is handed like anything else of
    /// the agent's: where the main tree now holds a directory at it, the refresh is refused, naming it, and nothing is
    /// written - leaving it out by name never lets a file of the main tree's be written through it.
    /// </summary>
    [Fact]
    public async Task APathLeftAsTheAgentChangedIt_IsStillInTheWayOfWhatIsHanded_WhereTheMainTreeHoldsADirectoryThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        OrchestrationKit.Write(kit.Main, "b.txt/inner.txt", "inner\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a directory where a file was", Token);

        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["b.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "Refreshing agent 'ag' of 'o1' would write over or through 1 path(s) of its own - b.txt - where the main tree holds a directory, or a "
            + "file in place of the directory they are in: move them aside, and run again. Nothing was written.",
            refused.Message);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// An --except naming a path the refresh would not have refused - one the agent did not change, one the main tree did
    /// not move, or one outside the paths refreshed - leaves nothing out, and is refused as the typo it usually is, with
    /// nothing copied; one that could name nothing in the tree is a usage error.
    /// </summary>
    [Fact]
    public async Task AnExceptNamingNoPathTheRefreshWouldRefuse_IsRefused_AndNothingIsCopied()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmain edit\n");

        var unchanged = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["a.txt", "docs/x.md", "b.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, unchanged.ExitCode);
        Assert.Equal(
            "--except 'b.txt', 'docs/x.md' names no path to refresh that agent 'ag' of 'o1' changed, so it leaves nothing out: check its spelling. Nothing was copied.",
            unchanged.Message);
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var outside = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["docs"], Except = ["a.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, outside.ExitCode);
        Assert.StartsWith("--except 'a.txt' names no path to refresh under docs that agent 'ag' of 'o1' changed", outside.Message, StringComparison.Ordinal);
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));

        var usage = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["../x"] }, apply: true, Token);

        Assert.Equal(HarnessExit.UsageError, usage.ExitCode);
        Assert.Equal("--except, '../x', is not a path relative to the tree, spelt with forward slashes", usage.Message);
    }

    /// <summary>
    /// The command line carries both: --all for every path, and --except once for each path left as the agent changed it.
    /// </summary>
    [Fact]
    public async Task TheRefreshCommand_TakesAll_AndAnExceptForEachPath()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmain edit\n");

        var refused = await CliRunner.RunAsync(["refresh-agent", "o1", "ag", "--all", "--apply"], Token, workingDirectory: kit.Main);
        var applied = await CliRunner.RunAsync(["refresh-agent", "o1", "ag", "--all", "--except", "a.txt", "--except", "b.txt", "--apply"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("  --except a.txt --except b.txt", refused.StandardOutput + refused.StandardError, StringComparison.Ordinal);
        Assert.Equal(0, applied.ExitCode);
        Assert.Equal("x\nmain edit\n", OrchestrationKit.Read(worktree, "docs/x.md"));
        Assert.Equal("one\nagent edit\n", OrchestrationKit.Read(worktree, "a.txt"));
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A dry run of a refresh exits exactly as its --apply, typed with the same arguments, does: 13 where the agent's own
    /// changes refuse it, 0 once they are left with --except and the hand-over goes through.
    /// </summary>
    [Fact]
    public async Task ADryRunOfARefresh_ExitsExactlyAsItsApplyWould()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nmain edit\n");

        var refusedDry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: false, Token);
        var refused = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true }, apply: true, Token);
        var handedDry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["a.txt"] }, apply: false, Token);
        var handed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { All = true, Except = ["a.txt"] }, apply: true, Token);

        Assert.Equal(HarnessExit.Refused, refusedDry.ExitCode);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.True(handedDry.Succeeded, OrchestrationKit.Describe(handedDry));
        Assert.True(handed.Succeeded, OrchestrationKit.Describe(handed));
        Assert.Equal("two\nmain edit\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal("one\nagent edit\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// What the main tree committed under the paths never moved between trees - the orchestrators' directory here, forced
    /// past its ignore rule - is never handed, committed or not, by seeding as by making.
    /// </summary>
    [Fact]
    public async Task WhatTheMainTreeCommittedOnTheFloor_IsNeverHanded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, ".orchestrators/note.md", "the orchestrator's\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        await kit.GitAsync(kit.Main, "add", "--force", ".orchestrators/note.md");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal("seeded agent 'ag' of 'o1' with 1 path(s)", seeded.Message);
        Assert.Equal(["a.txt"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!.Paths.Keys);
        Assert.False(File.Exists(Path.Combine(worktree, ".orchestrators", "note.md")));
    }

    /// <summary>
    /// A path the main tree committed whose name is not UTF-8 refuses a refresh and a seeding, naming it, as an uncommitted
    /// one does: passed over, the agent would hold a stale copy while being told it held the main tree's. The refresh's dry run
    /// answers its request refused, as its --apply is - what a run's refresh step reads to tell it from one that could not be
    /// weighed. Red where what was raised is answered with no standing (AgentService.RefreshAsync).
    /// </summary>
    [Fact]
    public async Task APathTheMainTreeCommittedNamedOtherwiseThanInUtf8_RefusesTheHandOver_NamingIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        await kit.Harness.StageAsync(kit.Main, "\"docs/caf\\351.md\"", "bytes\n", Token);
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a name no file here can hold");
        await kit.Harness.SkipWorktreeAsync(kit.Main, "\"docs/caf\\351.md\"", Token);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: false, Token);
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        foreach (var refusal in new[] { refreshed, seeded })
        {
            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains(@"'docs/caf\351.md' is not named in UTF-8", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("it cannot be handed to an agent", refusal.Message, StringComparison.Ordinal);
        }

        var facts = Assert.IsType<AgentVerbFacts>(refreshed.Facts);

        Assert.Equal((false, RequestStanding.Refused), (facts.Applied, facts.Standing));
        Assert.Equal([RefusalKind.Other], facts.Refusals);
    }

    /// <summary>
    /// A path the main tree committed that no record of an agent can keep - one another platform reads as rooted - refuses a
    /// seeding, as an uncommitted one does: handed, it would be recorded as somewhere else on that platform.
    /// </summary>
    [Fact]
    public async Task APathTheMainTreeCommittedThatNoRecordCanKeep_RefusesSeeding()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows cannot hold a colon in a file name, and git there commits none.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "C:weird.md", "rooted on Windows\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a name another platform reads as rooted", Token);

        var refusal = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("no record of an agent can keep a path another platform would read as somewhere else", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// seed-agent says, as refresh-agent does, when the agent's base is not the main tree's HEAD; where git cannot say what
    /// the main tree's HEAD is, the refresh says that, and hands what it weighed all the same.
    /// </summary>
    [Fact]
    public async Task ABaseBehindTheMainTreesHead_IsSaidBySeeding_AndAHeadGitCannotReadIsSaidToBeOne()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var from = Core.Output.ReportText.Commit(kit.Record("ag").Base!);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var head = Core.Output.ReportText.Commit((await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!);

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Contains(
            $"its base {from} is not the main tree's HEAD {head}: what the main tree committed since reaches it as copies it is handed; "
            + "'dssharness rebase-agent o1 ag --apply' moves its base there",
            seeded.Details!);

        OrchestrationKit.Write(kit.Main, "a.txt", "one\nuncommitted\n");
        var main = kit.Main;
        var git = new InterceptingGitClient(kit.Harness.GitClient) { ResolveCommitFails = (directory, reference) => directory == main && reference == "HEAD" };

        var refreshed = await kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git).RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Contains("whether the main tree's HEAD is still its base cannot be told: git could not resolve 'HEAD': fatal: unable to read index", refreshed.Details!);
        Assert.Equal("one\nuncommitted\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A file the main tree turned into a directory, and a directory it turned into a file, are handed as git holds them:
    /// the agent's file goes and what the directory holds comes, the agent's directory goes and the file comes - recorded as
    /// handed, so its fold leaves all of it out - on every seeding, never a hand-over that stops at the first.
    /// </summary>
    [Fact]
    public async Task SeedingAgain_HandsAFileTheMainTreeTurnedIntoADirectory_AndADirectoryItTurnedIntoAFile()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        File.Delete(Path.Combine(kit.Main, "a.txt"));
        OrchestrationKit.Write(kit.Main, "a.txt/inner.txt", "inner\n");
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        OrchestrationKit.Write(kit.Main, "docs", "a file now\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal("seeded agent 'ag' of 'o1' with 4 path(s)", seeded.Message);
        Assert.DoesNotContain(seeded.Details!, line => line.StartsWith("not handed:", StringComparison.Ordinal));
        Assert.Equal("inner\n", OrchestrationKit.Read(worktree, "a.txt/inner.txt"));
        Assert.Equal("a file now\n", OrchestrationKit.Read(worktree, "docs"));

        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!;

        Assert.Equal(["a.txt/inner.txt", "docs"], seed.Paths.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["a.txt", "docs/x.md"], seed.Absent);
        Assert.Contains("4 inherited path(s) left out; 0 path(s) are its own:", (await kit.FoldAsync("ag", apply: false)).Details!);
    }

    /// <summary>
    /// A file the main tree has not committed that it turned into a directory is handed by a refresh as one it committed
    /// is, and a submodule's entry the main tree moved is named and never handed, as a repository of its own is.
    /// </summary>
    [Fact]
    public async Task Refreshing_HandsAFileTurnedIntoADirectoryUncommitted_AndNamesAMovedSubmodule()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var first = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        Directory.CreateDirectory(Path.Combine(kit.Main, "lib", "sub"));
        await kit.GitAsync(kit.Main, "update-index", "--add", "--cacheinfo", $"160000,{first},lib/sub");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a submodule");
        var worktree = await kit.CreateAgentAsync("ag");
        await kit.GitAsync(kit.Main, "update-index", "--cacheinfo", $"160000,{kit.Record("ag").Base},lib/sub");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "the submodule moved");
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        OrchestrationKit.Write(kit.Main, "b.txt/inner.txt", "inner\n");

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("b.txt", "lib"), apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Equal(["  b.txt", "  b.txt/inner.txt"], refreshed.Details!.Take(2));
        Assert.Contains(refreshed.Details!, line => line.StartsWith("not handed: lib/sub - ", StringComparison.Ordinal));
        Assert.Equal("inner\n", OrchestrationKit.Read(worktree, "b.txt/inner.txt"));
        Assert.True(Directory.Exists(Path.Combine(worktree, "lib", "sub")));
    }

    /// <summary>
    /// A directory the main tree turned into a file it has not committed - which git's comparison with the agent's base
    /// never lists, untracked - is handed by a refresh, its files removed and the file copied, and the agent's copy of the
    /// directory, which holds no file at its path, is never taken for a change of its own that the file would write over.
    /// </summary>
    [Fact]
    public async Task Refreshing_HandsADirectoryTurnedIntoAFileUncommitted_OverTheAgentsCopyOfTheDirectory()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        OrchestrationKit.Write(kit.Main, "docs", "a file now\n");

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Equal(["  docs", "  docs/x.md"], refreshed.Details!.Take(2));
        Assert.Equal("a file now\n", OrchestrationKit.Read(worktree, "docs"));
        Assert.Contains("2 inherited path(s) left out; 0 path(s) are its own:", (await kit.FoldAsync("ag", apply: false)).Details!);
    }

    /// <summary>
    /// What the agent holds of its own where a hand-over needs room - a file where the main tree holds a directory, a link
    /// to a directory elsewhere, a file of its own and a link in a directory the main tree turned into a file - refuses a
    /// refresh and a seeding, forced or not, naming each, before anything is written: a copy would write through the link,
    /// out of the agent's worktree, or stop at the file.
    /// </summary>
    [Fact]
    public async Task WhatTheAgentHoldsOfItsOwnWhereAHandOverNeedsRoom_RefusesIt_NamingEach()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "notes", "the agent's own notes\n");
        OrchestrationKit.Write(worktree, "docs/mine.md", "the agent's own\n");
        OrchestrationKit.Write(kit.Main, "notes/a.md", "the main tree's\n");
        OrchestrationKit.Write(kit.Main, "linked/b.md", "the main tree's\n");
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        OrchestrationKit.Write(kit.Main, "docs", "a file now\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        TestLinks.DirectoryLink(Path.Combine(worktree, "linked"), elsewhere.Path);
        TestLinks.DirectoryLink(Path.Combine(worktree, "docs", "elsewhere"), elsewhere.Path);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs", "linked", "notes"), apply: true, Token);
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        foreach (var refusal in new[] { refreshed, seeded })
        {
            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("4 path(s) of its own - docs/elsewhere, docs/mine.md, linked, notes -", refusal.Message);
            Assert.EndsWith("Nothing was written.", refusal.Message, StringComparison.Ordinal);
        }

        Assert.Equal("the agent's own notes\n", OrchestrationKit.Read(worktree, "notes"));
        Assert.Equal("the agent's own\n", OrchestrationKit.Read(worktree, "docs/mine.md"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere.Path));
    }

    /// <summary>Seeding with nothing says, as any seeding does, that the agent's base is not the main tree's HEAD, and what moves it there.</summary>
    [Fact]
    public async Task SeedingWithNothing_SaysABaseBehindTheMainTreesHead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: true, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Contains(seeded.Details!, line => line.StartsWith($"its base {Core.Output.ReportText.Commit(kit.Record("ag").Base!)} is not the main tree's HEAD", StringComparison.Ordinal));
    }

    /// <summary>
    /// A path handed to the agent that the main tree then committed as it was handed is no change of the main tree's to the
    /// agent: the agent holds the main tree's copy, and a refresh hands nothing, though the commit moved it from the base.
    /// </summary>
    [Fact]
    public async Task APathTheMainTreeCommittedAsItWasHanded_IsNeverHandedAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nhanded\n");
        await kit.CreateAgentAsync("ag");
        await kit.Harness.CommitAllAsync(kit.Main, "what was handed, committed", Token);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Equal("agent 'ag' of 'o1' holds the main tree's copy of every changed path under a.txt", refreshed.Message);
    }

    /// <summary>
    /// A symbolic link the main tree has not committed refuses a refresh and a seeding, as it refuses making an agent, before
    /// anything is written: handed, it would be the file it leads to.
    /// </summary>
    [Fact]
    public async Task ALinkTheMainTreeHasNotCommitted_RefusesARefreshAndASeeding()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(kit.Main, "docs", "linked.md"), "x.md"));

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        foreach (var refusal in new[] { refreshed, seeded })
        {
            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("'docs/linked.md' is a symbolic link", refusal.Message);
        }

        Assert.False(File.Exists(Path.Combine(worktree, "docs", "linked.md")));
    }

    /// <summary>
    /// A name not in UTF-8 that the main tree committed outside the paths a refresh is given refuses nothing: only what the
    /// refresh weighs must be one a record can keep.
    /// </summary>
    [Fact]
    public async Task ANameNotInUtf8OutsideWhatARefreshWeighs_RefusesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await kit.Harness.StageAsync(kit.Main, "\"src/caf\\351.md\"", "bytes\n", Token);
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\ncommitted\n");
        await kit.GitAsync(kit.Main, "add", "docs/x.md");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a name no file here can hold, and a change");
        await kit.Harness.SkipWorktreeAsync(kit.Main, "\"src/caf\\351.md\"", Token);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Equal("x\ncommitted\n", OrchestrationKit.Read(worktree, "docs/x.md"));
    }

    /// <summary>The digest a seed records for the file at <paramref name="relative"/> under <paramref name="root"/>.</summary>
    internal static async Task<string> DigestAsync(string root, string relative)
        => (await Core.FileSystem.FileContentHash.OfAsync(new HarnessFactory().FileSystem, Path.Combine(root, relative), Token)).Content;

    /// <summary>
    /// Where <c>anchors.closure</c> says <c>required</c>, fold-agent refuses a row whose status moves to closed unless its
    /// directory holds <c>closure.json</c> - read against the schema the run's own implement answer is held to, and judged
    /// by the same rules the <c>class-closure</c> step reads, a manual lane's searches and measurements read as given, and
    /// an empty record closing nothing. No consent lifts it; the record is written or the row does not close. A run's own
    /// fold is no lane folded by hand: its builder's record is its answer, which the run's class-closure check judged, so
    /// it is held to no closure.json. Where the configuration says nothing, a row closes as it always did.
    /// </summary>
    [Fact]
    public async Task FoldAgentUnderAnchorsClosureRequired_RefusesARowThatClosesWithNoClosureJson()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");

        kit.Harness.WriteConfig(
            kit.Main,
            new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings, Anchors = new Core.Configuration.AnchorSettings { Closure = "required" } });

        OrchestrationKit.Write(worktree, "a.txt", "one\nthe agent's own\n");
        OrchestrationKit.WriteRow(
            kit.Layout.RowsDirectory("ag"),
            "D-ONE-TWO-THREE",
            ("status", Core.Anchors.AnchorStatus.ClosedMark + " CLOSED"),
            ("trigger", "always"),
            ("closing", "the rate holds"),
            ("cross-refs", ""),
            ("priority", "P2"));
        var rows = new Core.Orchestration.FoldAllowances { New = ["D-ONE-TWO-THREE"] };

        var refused = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.True(
            refused.Details!.Any(line => line.Contains("closes, and this repository's lanes close their classes by record: its directory holds no closure.json", StringComparison.Ordinal)),
            string.Join(" || ", refused.Details!));
        Assert.Contains(Core.Orchestration.RefusalKind.Closure, (refused.Facts as Core.Orchestration.AgentVerbFacts)!.Refusals);

        // The same fold, asked by a step of a run, is weighed with no closure.json asked of it.
        var byRun = await kit.Harness.AgentService.FoldAsync(new Core.Orchestration.FoldAgentRequest(kit.Main, "o1", "ag", rows, Apply: false) { ByRun = true }, Token);

        Assert.True(byRun.Outcome.Succeeded, OrchestrationKit.Describe(byRun.Outcome));
        Assert.Empty(byRun.Facts!.Refusals);

        var applied = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: true, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, applied.ExitCode);
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));

        // The record the schema refuses: a claim that names no axis of the universe it declares.
        OrchestrationKit.Write(
            kit.Layout.RowsDirectory("ag"),
            "D-ONE-TWO-THREE/closure.json",
            """
            [{"class":"c-rate","invariant":"one place","home":{"path":"a.txt","symbol":"Rate"},
            "sites":[],"searches":[],"universe":{"axes":[{"name":"format","values":["a"]}],"cellsPinned":0,"cellsArmed":0},
            "pin":{"tests":[],"tableDriven":true,"over":"the universe"},"arm":{"why":"no arms"},
            "neighbours":[],"claim":"the rate holds"}]
            """);

        var judged = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, judged.ExitCode);
        Assert.True(
            judged.Details!.Any(line => line.Contains("class 'c-rate': the claim does not name the axis 'format'", StringComparison.Ordinal)),
            string.Join(" || ", judged.Details!));

        // An empty record closes no class, and so no row.
        OrchestrationKit.Write(kit.Layout.RowsDirectory("ag"), "D-ONE-TWO-THREE/closure.json", "[]");

        var empty = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, empty.ExitCode);
        Assert.True(
            empty.Details!.Any(line => line.Contains("'D-ONE-TWO-THREE': the record names no class: a row closes by the record of each class it closes, and an empty one closes none", StringComparison.Ordinal)),
            string.Join(" || ", empty.Details!));
        Assert.Contains(Core.Orchestration.RefusalKind.Closure, (empty.Facts as Core.Orchestration.AgentVerbFacts)!.Refusals);

        // The record that closes: the fold goes through, saying what a manual lane's record cannot prove.
        OrchestrationKit.Write(
            kit.Layout.RowsDirectory("ag"),
            "D-ONE-TWO-THREE/closure.json",
            """
            [{"class":"c-rate","invariant":"one place","home":{"path":"a.txt","symbol":"Rate"},
            "sites":[],"searches":[],"universe":{"axes":[{"name":"format","values":["a"]}],"cellsPinned":0,"cellsArmed":0},
            "pin":{"tests":[],"tableDriven":true,"over":"the universe"},"arm":{"why":"no arms"},
            "neighbours":[],"claim":"the rate holds over every format"}]
            """);

        var done = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

        Assert.True(done.Succeeded, OrchestrationKit.Describe(done));
        Assert.True(
            done.Details!.Any(line => line.Contains("judged as the run's class-closure check judges", StringComparison.Ordinal)
                && line.Contains("their searches and measurements are read as given, their command lines, for no stored stream holds them", StringComparison.Ordinal)),
            string.Join(" ||| ", done.Details!));

        // Where the configuration says nothing, a row closes as it always did.
        kit.Harness.WriteConfig(kit.Main, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        File.Delete(Path.Combine(kit.Layout.RowsDirectory("ag"), "D-ONE-TWO-THREE", "closure.json"));

        var asAlways = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: true, cancellationToken: Token);

        Assert.True(asAlways.Succeeded, OrchestrationKit.Describe(asAlways));
    }

    /// <summary>
    /// The fold says every problem a manual lane's <c>closure.json</c> holds in one list and refuses with the whole list: a
    /// class whose count does not read is one problem of it, never a refusal thrown in the list's place - said once, by the
    /// schema, which holds a count by the rule its reader reads it by (one below none, one past what a count holds, null) -
    /// beside every other problem, the judgement of each class that reads among them, one whose count is a whole number
    /// written with a point (2.0) among those. A class whose count does not read is never judged as if it counted none, and
    /// a record whose every class is so is never said to name none. Red where the count's refusal ends the fold, where the
    /// schema's count is said twice, where a whole number written with a point is refused, where a count holding null is
    /// judged as none, and where the record of unread classes is said empty.
    /// </summary>
    [Fact]
    public async Task FoldAgentUnderAnchorsClosureRequired_SaysEveryProblemOfARecord_ACountThatDoesNotReadAmongThem()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");

        kit.Harness.WriteConfig(
            kit.Main,
            new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings, Anchors = new Core.Configuration.AnchorSettings { Closure = "required" } });

        OrchestrationKit.Write(worktree, "a.txt", "one\nthe agent's own\n");
        OrchestrationKit.WriteRow(
            kit.Layout.RowsDirectory("ag"),
            "D-ONE-TWO-THREE",
            ("status", Core.Anchors.AnchorStatus.ClosedMark + " CLOSED"),
            ("trigger", "always"),
            ("closing", "the rate holds"),
            ("cross-refs", ""),
            ("priority", "P2"));
        var rows = new Core.Orchestration.FoldAllowances { New = ["D-ONE-TWO-THREE"] };

        static string Entry(string @class, string pinned, string claim)
            => $$"""{"class":"{{@class}}","invariant":"one place","home":{"path":"a.txt","symbol":"Rate"},"sites":[],"searches":[],"universe":{"axes":[{"name":"format","values":["a"]}],"cellsPinned":{{pinned}},"cellsArmed":0},"pin":{"tests":[],"tableDriven":true,"over":"the universe"},"arm":{"why":"no arms"},"neighbours":[],"claim":"{{claim}}"}""";
        async Task<IReadOnlyList<string>> RefusedAsync(params string[] entries)
        {
            OrchestrationKit.Write(kit.Layout.RowsDirectory("ag"), "D-ONE-TWO-THREE/closure.json", $"[{string.Join(",", entries)}]");

            var folded = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

            Assert.Equal(HarnessExit.Refused, folded.ExitCode);
            Assert.Contains(Core.Orchestration.RefusalKind.Closure, (folded.Facts as Core.Orchestration.AgentVerbFacts)!.Refusals);

            return [.. folded.Details!.Where(line => line.StartsWith("  refused: ", StringComparison.Ordinal))];
        }

        Assert.Equal(
            [
                "  refused: 'D-ONE-TWO-THREE': $[0].universe.cellsPinned: -1 is less than 0, the least it may be",
                "  refused: 'D-ONE-TWO-THREE': $[1].universe.cellsPinned: 3000000000 is more than 2147483647, the most it may be",
                "  refused: 'D-ONE-TWO-THREE': $[4].universe.cellsPinned: null is not an integer",
                "  refused: 'D-ONE-TWO-THREE': class 'c-tax': the claim does not name the axis 'format'",
                "  refused: 'D-ONE-TWO-THREE': class 'c-tip': the claim does not name the axis 'format'",
            ],
            await RefusedAsync(
                Entry("c-rate", "-1", "the rate holds over every format"),
                Entry("c-fee", "3000000000", "the fee holds over every format"),
                Entry("c-tax", "0", "the tax holds"),
                Entry("c-tip", "2.0", "the tip holds"),
                Entry("c-nil", "null", "the nil holds")));

        // A record whose one class does not read names a class all the same: its count is its one problem.
        Assert.Equal(
            [
                "  refused: 'D-ONE-TWO-THREE': $[0].universe.cellsPinned: 3000000000 is more than 2147483647, the most it may be",
            ],
            await RefusedAsync(Entry("c-fee", "3000000000", "the fee holds over every format")));
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// A lane folded by hand under <c>anchors.closure: required</c> names its class's arm against the registry its worktree
    /// holds, where the arm its work adds stands before the fold merges it into the main tree's: the lane's own new arm,
    /// mutating the home, closes the row; an arm neither registry holds is refused.
    /// </summary>
    [Fact]
    public async Task AHandMadeAgentsArm_IsJudgedAgainstTheRegistryItsWorktreeHolds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.WriteConfig(
            kit.Main,
            new Core.Configuration.HarnessConfig
            {
                Worktrees = OrchestrationKit.Settings,
                Mutations = AgentArmRegistryTests.Config.Mutations,
                Anchors = new Core.Configuration.AnchorSettings { Closure = "required" },
            });
        OrchestrationKit.Write(kit.Main, AgentArmRegistryTests.Registry, AgentArmRegistryTests.Text(AgentArmRegistryTests.Arm("alpha")));
        AgentArmRegistryTests.WriteTexts(kit.Main, "alpha");
        await kit.Harness.CommitAllAsync(kit.Main, "an arm registry", Token);
        var worktree = await kit.CreateAgentAsync("ag");

        OrchestrationKit.Write(worktree, AgentArmRegistryTests.Registry, AgentArmRegistryTests.Text(AgentArmRegistryTests.Arm("alpha"), AgentArmRegistryTests.Arm("rate")));
        AgentArmRegistryTests.WriteTexts(worktree, "rate");
        OrchestrationKit.WriteRow(
            kit.Layout.RowsDirectory("ag"),
            "D-ONE-TWO-THREE",
            ("status", Core.Anchors.AnchorStatus.ClosedMark + " CLOSED"),
            ("trigger", "always"),
            ("closing", "the rate holds"),
            ("cross-refs", ""),
            ("priority", "P2"));
        var rows = new Core.Orchestration.FoldAllowances { New = ["D-ONE-TWO-THREE"] };

        string Record(string arm)
            => "[{\"class\":\"c-rate\",\"invariant\":\"one place\",\"home\":{\"path\":\"src/rate.cpp\",\"symbol\":\"Rate\"},"
                + "\"sites\":[],\"searches\":[],\"universe\":{\"axes\":[{\"name\":\"format\",\"values\":[\"a\"]}],\"cellsPinned\":0,\"cellsArmed\":1},"
                + "\"pin\":{\"tests\":[],\"tableDriven\":true,\"over\":\"the universe\"},\"arm\":{\"id\":\"" + arm + "\",\"site\":\"src/rate.cpp\"},"
                + "\"neighbours\":[],\"claim\":\"the rate holds over every format\"}]";

        OrchestrationKit.Write(kit.Layout.RowsDirectory("ag"), "D-ONE-TWO-THREE/closure.json", Record("rate"));

        var armed = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

        Assert.True(armed.Succeeded, OrchestrationKit.Describe(armed));

        OrchestrationKit.Write(kit.Layout.RowsDirectory("ag"), "D-ONE-TWO-THREE/closure.json", Record("ghost"));

        var unknown = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", rows, apply: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, unknown.ExitCode);
        Assert.True(
            unknown.Details!.Any(line => line.Contains("'D-ONE-TWO-THREE': class 'c-rate': the arm 'ghost' is not an arm of the registry its worktree holds", StringComparison.Ordinal)),
            string.Join(" || ", unknown.Details!));
    }
}
