using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The agent that only reads: a record, its two directories and a tree of its own, made by the making every agent's tree
/// is made by, at the main checkout's HEAD - brought there again, or to the commit its step names, as each of its steps
/// starts, never folded. The engine makes one for a read-only reason step, and no verb that works a worktree's work works
/// on it.
/// </summary>
public sealed class ReadingAgentTests
{
    /// <summary>What deleting one says of its transcripts: that none is recorded, and that it looks for none.</summary>
    private const string NoSession = "no Claude session is recorded for it - an agent that only reads records none - so no transcript is looked for";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Making one makes its record, its two directories and its tree: a repository of its own - the kind every agent's
    /// tree is, listed as one - detached at the main checkout's HEAD, holding what the main checkout committed and none of
    /// its uncommitted state, the commit kept alive in the main checkout. The record says it only reads and names its
    /// tree, the root it was made under and the commit, never a session, and nothing is handed over: no seed is written.
    /// The log takes the one line every making takes.
    /// </summary>
    [Fact]
    public async Task MakingOne_MakesItsTreeAtTheMainCheckoutsHead_HandingItNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "changed in the main tree, not committed\n");
        OrchestrationKit.Write(kit.Main, "loose.txt", "untracked in the main tree\n");
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var tree = kit.Worktree("a7");

        var created = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(HarnessExit.Success, created.Outcome.ExitCode);
        Assert.Equal(
            "Agent 'a7' of 'o1' was created to only read: its tree is the main checkout's HEAD, brought there again - or to the commit its step names - as each of its steps starts, "
                + $"and nothing it writes there or in '{kit.Layout.WorkDirectory("a7")}' is ever folded",
            created.Outcome.Message);
        Assert.Equal(
            [
                $"record {kit.Layout.AgentRecordFile("a7")}",
                tree,
                $"base {OrchestrationReports.Base(head)}",
                kit.Layout.WorkDirectory("a7"),
                kit.Layout.PlansDirectory("a7"),
                $"log {kit.Layout.LogFile("a7")}",
            ],
            created.Outcome.Details);
        Assert.Single(File.ReadAllLines(kit.Layout.LogFile("a7")));

        var record = kit.Record("a7");

        Assert.Equal(AgentRecord.AccessRead, record.Access);
        Assert.True(record.Reads);
        Assert.Equal(("o1/a7", AgentRecord.TreeRepository, OrchestrationKit.Settings.Root, head), (record.Worktree, record.Tree, record.WorktreesRoot, record.Base));
        Assert.Null(record.Session);
        Assert.Equal(AgentStates.Live, record.State);

        var text = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));

        Assert.Contains("\"access\": \"read\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"session\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"reads\"", text, StringComparison.Ordinal);

        // The tree is the one making's: listed as an agent's repository, at the main checkout's HEAD, kept alive there.
        var listed = Assert.Single(await kit.Harness.WorktreeService.ListAsync(kit.Main, Token));
        Assert.Equal(("o1/a7", WorktreeListing.RepositoryKind, head), (listed.Name, listed.Kind, listed.BaseCommit));
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));

        // What the main checkout committed, and none of what it holds uncommitted.
        Assert.Equal("one\n", OrchestrationKit.Read(tree, "a.txt"));
        Assert.False(File.Exists(Path.Combine(tree, "loose.txt")));
        Assert.False(File.Exists(kit.Layout.SeedFile("a7")));
        Assert.True(Directory.Exists(kit.Layout.WorkDirectory("a7")));
        Assert.True(Directory.Exists(kit.Layout.PlansDirectory("a7")));
    }

    /// <summary>
    /// It counts against no limit, its tree listed or not: beside an orchestrator's last open place it is made, where one
    /// more with a worktree is refused - and that refusal names the worktree agent alone, though git's listing of the
    /// worktrees the limit is counted from holds the reader's tree too.
    /// </summary>
    [Fact]
    public async Task MakingOne_CountsAgainstNoLimit_AndTheOpenAgentsLeaveItsTreeOut()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 1);
        await kit.CreateAgentAsync("a1");

        await kit.CreateReadingAgentAsync("a2");
        await kit.CreateReadingAgentAsync("a3");

        Assert.Equal(["o1/a1", "o1/a2", "o1/a3"], (await kit.Harness.WorktreeService.ListAsync(kit.Main, Token)).Select(listed => listed.Name));

        var refused = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a4", "model-b", Empty: false, Session: null), Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            "Orchestrator 'o1' already has 1 open agent(s), its limit: a1. Delete one with 'dssharness delete-agent o1 <agent> --apply', "
                + "or raise the limit with 'dssharness create-orchestrator o1 --model model-a --parallel <n>'. Nothing was created.",
            refused.Outcome.Message);
    }

    /// <summary>
    /// --empty hands a worktree nothing of the main tree's uncommitted state, and an agent that only reads is handed none;
    /// --session records the session whose transcripts deleting it keeps, and an agent that only reads records none. Either
    /// beside --reads-only is a usage error, which changes nothing - neither a new agent's directory nor an existing one's
    /// record.
    /// </summary>
    [Theory]
    [InlineData("empty", "--empty hands an agent's worktree nothing of the main tree's uncommitted state, and an agent made with --reads-only is handed none: its tree is the main checkout's HEAD. Give one or the other. Nothing was changed.")]
    [InlineData("session", "--session records the Claude session whose transcripts delete-agent keeps, and an agent made with --reads-only records none, so deleting it looks for none. Give one or the other. Nothing was changed.")]
    public async Task MakingOneWithEmptyOrASession_IsAUsageError_ThatChangesNothing(string given, string said)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var before = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));

        foreach (var agent in new[] { "a7", "a8" })
        {
            var refused = await kit.Harness.AgentService.CreateAsync(
                new AgentCreateRequest(
                    kit.Main,
                    OrchestrationKit.Orchestrator,
                    agent,
                    "model-b",
                    Empty: given == "empty",
                    Session: given == "session" ? "sess1" : null,
                    ReadsOnly: true),
                Token);

            Assert.Equal(HarnessExit.UsageError, refused.Outcome.ExitCode);
            Assert.Equal(said, refused.Outcome.Message);
            Assert.Null(refused.Outcome.Details);
        }

        Assert.Equal(before, File.ReadAllText(kit.Layout.AgentRecordFile("a7")));
        Assert.Single(File.ReadAllLines(kit.Layout.LogFile("a7")));
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("a8")));
        Assert.False(Directory.Exists(kit.Worktree("a8")));
    }

    /// <summary>
    /// Asked again with the option and the same model, it is already as asked, since there is nothing of it to record
    /// again; with another model it is refused, saying that create-agent changes nothing of such an agent and naming no
    /// seed-agent; and an agent whose work is folded is another agent whichever option names it. None of them writes its
    /// record.
    /// </summary>
    [Fact]
    public async Task AskedAgain_ChangesNothing_OrRefusesTheOtherKind()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateAgentAsync("w1");
        var before = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));

        var again = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(HarnessExit.Success, again.Outcome.ExitCode);
        Assert.Equal("agent 'a7' of 'o1' is already as asked", again.Outcome.Message);
        Assert.Equal([$"record {kit.Layout.AgentRecordFile("a7")}"], again.Outcome.Details);

        var without = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", "model-b", Empty: false, Session: null), Token);

        Assert.Equal(HarnessExit.Refused, without.Outcome.ExitCode);
        Assert.Equal("Agent 'a7' of 'o1' only reads: an agent whose work is folded is another agent. Nothing was changed.", without.Outcome.Message);

        var with = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "w1", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(HarnessExit.Refused, with.Outcome.ExitCode);
        Assert.Equal("Agent 'w1' of 'o1' has a worktree whose work is folded: an agent that only reads is another agent. Nothing was changed.", with.Outcome.Message);

        var model = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", "model-c", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(HarnessExit.Refused, model.Outcome.ExitCode);
        Assert.Equal(
            "Agent 'a7' of 'o1' exists, created for model 'model-b'. Run again, create-agent changes nothing of an agent that only reads. "
                + "Nothing was changed.",
            model.Outcome.Message);

        Assert.Equal(before, File.ReadAllText(kit.Layout.AgentRecordFile("a7")));
    }

    /// <summary>
    /// The tree of a reader is made where its step reads: at the commit the step names, checked out once, cleaned of nothing and
    /// moved nowhere again, its record naming the attempt it is made for. One that names no commit of the repository is made for
    /// no attempt: a name git reads as none leaves it at the main checkout's HEAD, for the step's start to refuse, and a whole id
    /// the repository does not hold makes no tree. Red where it is made at the main checkout's HEAD and brought on.
    /// </summary>
    [Fact]
    public async Task AReadersTree_IsMadeAtTheCommitItsStepNames_CheckedOutOnce()
    {
        using var temp = new TempDirectory();
        CountingProcesses counted = null!;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => counted = new CountingProcesses(inner));
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        OrchestrationKit.Write(kit.Main, "since.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        async Task<(int Exit, IReadOnlyList<string> Gits)> MadeAsync(string agent, string? commit)
        {
            var from = counted.Started.Count;
            var created = await kit.Harness.AgentService.CreateAsync(
                new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, agent, "model-b", Empty: false, Session: null, ReadsOnly: true) { Commit = commit, ReadiedFor = new("review", 1) },
                Token);

            return (created.Outcome.ExitCode, [.. counted.Started.Skip(from).Where(started => started.FileName == "git").Select(CountingProcesses.Named)]);
        }

        foreach (var (agent, commit, at) in new[] { ("a1", start, start), ("a2", "HEAD~1", start), ("a3", head, head), ("a4", (string?)null, head) })
        {
            var (exit, gits) = await MadeAsync(agent, commit);

            Assert.Equal((agent, HarnessExit.Success, 1, 0), (agent, exit, gits.Count(git => git == "git checkout"), gits.Count(git => git == "git clean")));
            Assert.Equal((agent, at, new AgentReadiedFor("review", 1)), (agent, kit.Record(agent).Base, kit.Record(agent).ReadiedFor));
            Assert.Equal(at, await kit.Harness.GitClient.ResolveCommitAsync(kit.Worktree(agent), "HEAD", Token));
            Assert.Equal(at == head, File.Exists(Path.Combine(kit.Worktree(agent), "since.txt")));
        }

        Assert.Equal(HarnessExit.Success, (await MadeAsync("a5", "no-such-name")).Exit);
        Assert.Equal((head, null), (kit.Record("a5").Base, kit.Record("a5").ReadiedFor));
        Assert.Equal(HarnessExit.Refused, (await MadeAsync("a6", new string('1', 40))).Exit);
        Assert.Null(kit.Record("a6").ReadiedFor);
        Assert.False(Directory.Exists(kit.Worktree("a6")));
    }

    /// <summary>
    /// A directory the run itself placed under the agent's name - holding the step records the engine wrote before the
    /// agent was made, and nothing else - is made in: the naming writes the record before the making, and a crash between
    /// the two leaves exactly that. Anything else the directory holds is unknown, and refused as one.
    /// </summary>
    [Fact]
    public async Task ADirectoryTheRunPlaced_UnderAnUnmadeAgent_IsMadeIn()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        Directory.CreateDirectory(Path.Combine(kit.Layout.AgentDirectory("a7"), "steps", "plan"));
        File.WriteAllText(Path.Combine(kit.Layout.AgentDirectory("a7"), "steps", "plan", "step.json"), "{}");

        var made = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(HarnessExit.Success, made.Outcome.ExitCode);
        Assert.Equal("live", kit.Record("a7").State);
        Assert.True(kit.Record("a7").Reads);

        Directory.CreateDirectory(kit.Layout.AgentDirectory("a8"));
        File.WriteAllText(Path.Combine(kit.Layout.AgentDirectory("a8"), "unknown.txt"), "not the engine's");

        var refused = await kit.Harness.AgentService.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a8", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            $"'{kit.Layout.AgentDirectory("a8")}' is there already, and no record in it names an agent. Nothing was created.",
            refused.Outcome.Message);
        Assert.False(Directory.Exists(kit.Worktree("a8")));
    }

    /// <summary>
    /// Every verb that works a worktree's work refuses it with the one sentence that is all four of them, before git is
    /// asked anything about the agent: the service's own git, which every question about an agent goes through, fails any
    /// call, so a guard that let one through first would fail the verb rather than refuse it - and counts the calls
    /// besides, so one caught on the way is still seen. Finding the repository, as every command does first, asks the
    /// harness's own git, which this test leaves as it is.
    /// </summary>
    [Theory]
    [InlineData("seed")]
    [InlineData("refresh")]
    [InlineData("rebase")]
    [InlineData("fold")]
    public async Task EveryVerbThatWorksAWorktree_RefusesIt_BeforeGitIsAskedAboutTheAgent(string verb)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var before = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));
        var asked = 0;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            BeforeEveryCall = () =>
            {
                asked++;
                throw new InvalidOperationException("git was asked before the agent that only reads was refused.");
            },
        };
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git);

        var refused = verb switch
        {
            "seed" => await agents.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", empty: false, force: false, Token),
            "refresh" => await agents.RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new RefreshRequest(), apply: false, Token, json: false),
            "rebase" => await agents.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new RebaseRequest(), apply: false, Token, json: false),
            _ => await agents.FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, Token, json: false),
        };

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "Agent 'a7' of 'o1' only reads: its tree is the main checkout's HEAD, or the commit its step names, as each of its steps starts, and there is nothing of it to seed, "
                + "refresh, rebase or fold.",
            refused.Message);
        Assert.Equal(0, asked);
        Assert.Equal(before, File.ReadAllText(kit.Layout.AgentRecordFile("a7")));
    }

    /// <summary>
    /// Brought to the main checkout's HEAD, its tree is exactly what the main checkout committed then: a tracked file it
    /// changed put back, a file it made, an ignored one it built and a repository it made inside its tree gone, a commit the
    /// main checkout made since there - and the main checkout's uncommitted state not. The record and the keepalive name
    /// the new commit, the log takes a line, and nothing of the main checkout changes.
    /// </summary>
    [Fact]
    public async Task ReadyingIt_BringsItsTreeToTheMainCheckoutsHead_DiscardingWhatItWrote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");

        OrchestrationKit.Write(tree, "a.txt", "the agent's scratch edit\n");
        OrchestrationKit.Write(tree, "made.txt", "the agent made this\n");
        OrchestrationKit.Write(tree, Path.Combine("evidence", "built.log"), "ignored, built by the agent\n");
        await kit.GitAsync(Directory.CreateDirectory(Path.Combine(tree, "nested")).FullName, "init", "--quiet");

        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        OrchestrationKit.Write(kit.Main, "b.txt", "uncommitted in the main tree\n");
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        var ready = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7"), Token);

        Assert.Equal(HarnessExit.Success, ready.Outcome.ExitCode);
        Assert.Equal("brought the tree of agent 'a7' of 'o1' to the main checkout's HEAD, whatever was written in it discarded", ready.Outcome.Message);
        Assert.Equal(
            [tree, $"base {OrchestrationReports.Base(head)}", $"record {kit.Layout.AgentRecordFile("a7")}", $"log {kit.Layout.LogFile("a7")}"],
            ready.Outcome.Details);
        Assert.Equal(new AgentReady("o1", "a7", tree, head, Made: false), ready.Facts);

        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        var committed = (await kit.Harness.RunGitAsync(kit.Main, ["ls-tree", "-r", "--name-only", "-z", "HEAD"], Token)).StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();

        Assert.Contains("c.txt", committed);
        Assert.Equal(committed, TreeFiles(tree));
        Assert.Equal(("one\n", "two\n", "committed since\n"), (OrchestrationKit.Read(tree, "a.txt"), OrchestrationKit.Read(tree, "b.txt"), OrchestrationKit.Read(tree, "c.txt")));
        Assert.Equal(head, kit.Record("a7").Base);
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));
        Assert.Equal(2, File.ReadAllLines(kit.Layout.LogFile("a7")).Length);

        Assert.Equal("uncommitted in the main tree\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A commit its agent made in its tree, and one it went away from there, are discarded by the readying with whatever else
    /// was written in it: neither keeps the tree from its deletion after.
    /// </summary>
    [Fact]
    public async Task ReadyingIt_DiscardsTheCommitsMadeInIt_WhichKeepItFromNoDeletionAfter()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        OrchestrationKit.Write(tree, "left.txt", "went away from\n");
        await kit.Harness.CommitAllAsync(tree, "left", Token);
        await kit.GitAsync(tree, "checkout", "--quiet", "--detach", head);
        OrchestrationKit.Write(tree, "stood.txt", "stood on\n");
        await kit.Harness.CommitAllAsync(tree, "stood", Token);

        var ready = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7"), Token);
        Assert.Equal(HarnessExit.Success, ready.Outcome.ExitCode);

        var deleted = await kit.DeleteAsync("a7", apply: true);

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.False(Directory.Exists(tree));
    }

    /// <summary>
    /// Readied at a commit asked - one the main checkout has moved on from, named as git reads a commit, by a short id -
    /// its tree is brought to that commit rather than the main checkout's HEAD, as it is brought to HEAD: what it wrote there
    /// is gone, every file as that commit holds it, a file committed since not there; the record and the keepalive name the
    /// commit, the answer says the commit asked and the commit it resolved to, and nothing of the main checkout changes.
    /// </summary>
    [Fact]
    public async Task ReadyingItAtACommitAsked_BringsItsTreeToThatCommit_DiscardingWhatItWrote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        OrchestrationKit.Write(tree, "made.txt", "the agent made this\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "changed since\n");
        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var asked = start[..12];

        var ready = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", asked), Token);

        Assert.Equal(HarnessExit.Success, ready.Outcome.ExitCode);
        Assert.Equal(
            $"brought the tree of agent 'a7' of 'o1' to {DssHarness.Core.Output.ReportText.Commit(start)}, the commit asked, whatever was written in it discarded",
            ready.Outcome.Message);
        Assert.Equal(
            [tree, $"base {OrchestrationReports.Base(start)}", $"record {kit.Layout.AgentRecordFile("a7")}", $"log {kit.Layout.LogFile("a7")}"],
            ready.Outcome.Details);
        Assert.Equal(new AgentReady("o1", "a7", tree, start, Made: false, Asked: asked), ready.Facts);

        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal(("one\n", "two\n"), (OrchestrationKit.Read(tree, "a.txt"), OrchestrationKit.Read(tree, "b.txt")));
        Assert.False(File.Exists(Path.Combine(tree, "c.txt")));
        Assert.False(File.Exists(Path.Combine(tree, "made.txt")));
        Assert.Equal(start, kit.Record("a7").Base);
        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));

        // The main checkout is where it was: its HEAD the commit it made since, its files that commit's.
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token));
        Assert.Equal("changed since\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// Its record names the step attempt its tree was last brought for, as the bringing asked - the attempt an answer that
    /// goes on with it reads to tell whether another step's start brought the tree elsewhere since - and a bringing for no
    /// step the engine names leaves the record naming none, so no attempt ever takes that tree for the one it left.
    /// </summary>
    [Fact]
    public async Task ReadyingIt_RecordsTheStepAttemptItsTreeWasBroughtFor_AndNoneWhereItWasBroughtForNone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");

        Assert.Null(kit.Record("a7").ReadiedFor);

        var forAnAttempt = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", For: new AgentReadiedFor("audit", 2)), Token);

        Assert.Equal(HarnessExit.Success, forAnAttempt.Outcome.ExitCode);
        Assert.Equal(new AgentReadiedFor("audit", 2), kit.Record("a7").ReadiedFor);

        var forNone = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7"), Token);

        Assert.Equal(HarnessExit.Success, forNone.Outcome.ExitCode);
        Assert.Null(kit.Record("a7").ReadiedFor);
    }

    /// <summary>
    /// A commit asked that names none the repository holds - an id no object has, a name no ref has, a blank one - is
    /// refused before anything is held, saying what it named: the tree stands as it stood, what the agent wrote there kept,
    /// and the record and the log are as they were. It is never read as the main checkout's HEAD in its place.
    /// </summary>
    [Fact]
    public async Task ReadyingItAtACommitTheRepositoryDoesNotHold_IsRefused_NothingChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        OrchestrationKit.Write(tree, "made.txt", "the agent made this\n");
        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        var record = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));
        var log = File.ReadAllLines(kit.Layout.LogFile("a7"));

        foreach (var (asked, said) in new[]
        {
            ("0123456789abcdef0123456789abcdef01234567", "'0123456789abcdef0123456789abcdef01234567', the commit asked for the tree of agent 'a7' of 'o1', names no commit of the repository; name one the main checkout's repository holds. Nothing was changed."),
            ("no-such-branch", "'no-such-branch', the commit asked for the tree of agent 'a7' of 'o1', names no commit of the repository; name one the main checkout's repository holds. Nothing was changed."),
            ("  ", "The commit asked for the tree of agent 'a7' of 'o1' is blank, and names no commit; name one the repository holds. Nothing was changed."),
        })
        {
            var refused = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", asked), Token);

            Assert.Equal((HarnessExit.Refused, said), (refused.Outcome.ExitCode, refused.Outcome.Message));
            Assert.Null(refused.Facts);
        }

        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.Equal("the agent made this\n", OrchestrationKit.Read(tree, "made.txt"));
        Assert.False(File.Exists(Path.Combine(tree, "c.txt")));
        Assert.Equal(record, File.ReadAllText(kit.Layout.AgentRecordFile("a7")));
        Assert.Equal(log, File.ReadAllLines(kit.Layout.LogFile("a7")));
    }

    /// <summary>
    /// A record an older tool wrote - "access": "read" and no tree - is given its tree as it is readied: made by the one
    /// making at the main checkout's HEAD, and the record given the tree's three facts and the commit.
    /// </summary>
    [Fact]
    public async Task ReadyingOneAnOlderToolWrote_MakesItsTree_AndRecordsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a7", force: true, deleteEvidence: true, cancellationToken: Token);
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "a7", current => current with { Worktree = null, Tree = null, WorktreesRoot = null, Base = null });
        var head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        Assert.False(Directory.Exists(kit.Worktree("a7")));

        var ready = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7"), Token);

        Assert.Equal(HarnessExit.Success, ready.Outcome.ExitCode);
        Assert.Equal("made the tree of agent 'a7' of 'o1' at the main checkout's HEAD", ready.Outcome.Message);
        Assert.Equal(new AgentReady("o1", "a7", kit.Worktree("a7"), head, Made: true), ready.Facts);
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(kit.Worktree("a7"), "HEAD", Token));

        var record = kit.Record("a7");
        Assert.Equal(("o1/a7", AgentRecord.TreeRepository, OrchestrationKit.Settings.Root, head), (record.Worktree, record.Tree, record.WorktreesRoot, record.Base));
    }

    /// <summary>
    /// A link put at the agent's place once its tree is made, before its record names it, stops the bringing part way (21): the
    /// answer says the tree was made, where, and why the record could not say so, and names the record, in the agent's log.
    /// Red where what the record's last write raises leaves the bringing as it came (AgentService.ReadyTreeAsync), whose refusal
    /// says that nothing was written.
    /// </summary>
    [Fact]
    public async Task ReadyingIt_WhoseRecordALinkKeepsFromItsTree_SaysTheTreeMade_AndWhy()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a7", force: true, deleteEvidence: true, cancellationToken: Token);
        var tree = kit.Worktree("a7");
        var link = kit.Layout.AgentDirectory("a7");
        var agents = kit.Harness.Agents(new LinkOnceArmed(kit.Harness.FileSystem, link, () => Directory.Exists(tree)), kit.Harness.AnchorRegistryService);

        var ready = await agents.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7"), Token);

        var said = $"The tree of agent 'a7' of 'o1', '{tree}', was made at the main checkout's HEAD, and its record could not be written to say so: "
            + $"No agent of 'o1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. Nothing was read, written or run through it; "
            + "remove the link, or put the agent's directory back in its place.";

        Assert.Equal((HarnessExit.Incomplete, said), (ready.Outcome.ExitCode, ready.Outcome.Message));
        Assert.Null(ready.Facts);
        Assert.Equal([tree, $"record {kit.Layout.AgentRecordFile("a7")}"], (ready.Outcome.Details ?? []).Take(2));
        Assert.Equal(said, kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("a7")) is [.., var last] ? last.Message : null);
    }

    /// <summary>
    /// create-agent of one that only reads says it created, and why its tree is not ready (21), where a link is put at its place
    /// once its record is written: before its tree is begun, or once it is made, the tree said made. Red where what is raised
    /// after the record's write leaves create-agent as it came (AgentService.CreateAsync), as if nothing was written.
    /// </summary>
    /// <param name="made">Whether the link is put there once the tree is made, rather than once the record is written.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MakingOne_WhosePlaceALinkIsPutAt_SaysItCreated_AndWhyItsTreeIsNotReady(bool made)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = kit.Worktree("a7");
        var link = kit.Layout.AgentDirectory("a7");
        var agents = kit.Harness.Agents(
            new LinkOnceArmed(kit.Harness.FileSystem, link, () => made ? Directory.Exists(tree) : File.Exists(kit.Layout.AgentRecordFile("a7"))),
            kit.Harness.AnchorRegistryService);

        var created = await agents.CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        var said = "Agent 'a7' of 'o1' was created to only read, and its tree is not ready: "
            + (made ? $"The tree of agent 'a7' of 'o1', '{tree}', was made at the main checkout's HEAD, and its record could not be written to say so: " : string.Empty)
            + $"No agent of 'o1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. Nothing was read, written or run through it; "
            + "remove the link, or put the agent's directory back in its place. Its record is kept: the start of its next step makes the tree, and "
            + $"{OrchestrationReports.DeleteAgentLine("o1", "a7")} deletes it.";

        Assert.Equal((HarnessExit.Incomplete, said), (created.Outcome.ExitCode, created.Outcome.Message));
        Assert.Contains($"record {kit.Layout.AgentRecordFile("a7")}", created.Outcome.Details ?? []);
        Assert.Equal((made, AgentStates.Live), (Directory.Exists(tree), kit.Record("a7").State));
        Assert.Equal(said, kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("a7")) is [.., var last] ? last.Message : null);
    }

    /// <summary>
    /// A tree that is not there, readied at a commit asked the main checkout has moved on from, is made by the one making
    /// at the main checkout's HEAD and brought on to that commit: it stands there, the record and the keepalive name it.
    /// </summary>
    [Fact]
    public async Task ReadyingOneWithNoTree_AtACommitAsked_MakesItsTreeAndBringsItThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var start = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a7", force: true, deleteEvidence: true, cancellationToken: Token);
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "a7", current => current with { Worktree = null, Tree = null, WorktreesRoot = null, Base = null });
        OrchestrationKit.Write(kit.Main, "c.txt", "committed since\n");
        await kit.Harness.CommitAllAsync(kit.Main, "since", Token);
        var tree = kit.Worktree("a7");

        var ready = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7", start), Token);

        Assert.Equal(HarnessExit.Success, ready.Outcome.ExitCode);
        Assert.Equal($"made the tree of agent 'a7' of 'o1' at {DssHarness.Core.Output.ReportText.Commit(start)}, the commit asked", ready.Outcome.Message);
        Assert.Equal(new AgentReady("o1", "a7", tree, start, Made: true, Asked: start), ready.Facts);
        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token));
        Assert.False(File.Exists(Path.Combine(tree, "c.txt")));
        Assert.Equal(("o1/a7", start), (kit.Record("a7").Worktree, kit.Record("a7").Base));
        Assert.Equal(start, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));
    }

    /// <summary>
    /// Only the tree of a live agent that only reads is brought to the main checkout's HEAD: an agent whose work is folded
    /// is refused, nothing of its worktree touched, and so is whatever stands at a reader's tree path that is not its
    /// repository - a directory with no .git of its own, which git would answer for with the main checkout.
    /// </summary>
    [Fact]
    public async Task ReadyingIt_IsRefused_ForAnAgentWhoseWorkIsFolded_AndOverWhatIsNotItsTree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("w1");
        OrchestrationKit.Write(worktree, "a.txt", "the builder's work\n");

        var folded = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "w1"), Token);

        Assert.Equal(HarnessExit.Refused, folded.Outcome.ExitCode);
        Assert.Equal(
            "Agent 'w1' of 'o1' has a worktree whose work is folded: only the tree of an agent that only reads is brought to the main checkout's HEAD, "
                + "or to the commit asked, whatever was written in it discarded. Nothing was changed.",
            folded.Outcome.Message);
        Assert.Equal("the builder's work\n", OrchestrationKit.Read(worktree, "a.txt"));

        await kit.CreateReadingAgentAsync("a7");
        await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a7", force: true, deleteEvidence: true, cancellationToken: Token);
        OrchestrationKit.Write(kit.Worktree("a7"), "somebody.txt", "not the agent's\n");

        var husk = await kit.Harness.AgentService.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a7"), Token);

        Assert.Equal(HarnessExit.Refused, husk.Outcome.ExitCode);
        Assert.StartsWith($"Agent 'a7' of 'o1': '{kit.Worktree("a7")}' is no worktree - it holds no .git of its own", husk.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal("not the agent's\n", OrchestrationKit.Read(kit.Worktree("a7"), "somebody.txt"));
    }

    /// <summary>
    /// The dry run says what deleting it is: nothing folded, its tree removed, no session recorded and so no transcript
    /// looked for. --discard-uncommitted and the allowances have nothing to act on, and it says so, line by line - and the
    /// line that does it then leaves them out, so none of them reads as doing something. It writes and removes nothing, its
    /// log included.
    /// </summary>
    [Theory]
    [InlineData("", null)]
    [InlineData("--discard-uncommitted", "--discard-uncommitted keeps an agent's changes out of its fold, and nothing of an agent that only reads is ever folded")]
    [InlineData("--merge", "the allowances let a fold write, and there is nothing of this agent to fold")]
    [InlineData("--new", "the allowances let a fold write, and there is nothing of this agent to fold")]
    public async Task DeletingOne_DryRun_SaysItsTreeGoes_AndThereIsNothingToFold(string given, string? nothing)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var before = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));

        var dry = await kit.DeleteAsync(
            "a7",
            apply: false,
            given switch
            {
                "--merge" => new FoldAllowances { Merge = ["a.txt"] },
                "--new" => new FoldAllowances { New = ["r1"] },
                _ => new FoldAllowances(),
            },
            discard: given == "--discard-uncommitted");

        Assert.Equal(HarnessExit.Success, dry.ExitCode);
        Assert.Equal(
            $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - removes its tree at '{kit.Worktree("a7")}' with whatever it wrote there, "
                + $"and marks it deleted; {(nothing is null ? "pass --apply to do it" : "'dssharness delete-agent o1 a7 --apply' does it")}",
            dry.Message);
        Assert.Equal(
            [$"record {kit.Layout.AgentRecordFile("a7")}", NoSession, .. nothing is null ? Array.Empty<string>() : [nothing]],
            dry.Details);
        Assert.Equal(before, File.ReadAllText(kit.Layout.AgentRecordFile("a7")));
        Assert.Single(File.ReadAllLines(kit.Layout.LogFile("a7")));
        Assert.True(Directory.Exists(kit.Worktree("a7")));
    }

    /// <summary>
    /// Deleting one removes its tree whole - a tracked file it changed, a file it made and an evidence root it filled with
    /// it - and folds nothing: the main checkout is as it was, the change never written there. Then it is marked deleted,
    /// its directory kept, the commit its tree stood on no longer kept alive, and its log takes one line. An option with
    /// nothing to act on is said, and stops nothing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingOne_RemovesItsTree_AndFoldsNothing(bool discard)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        OrchestrationKit.Write(tree, "a.txt", "the agent's scratch edit\n");
        OrchestrationKit.Write(tree, "made.txt", "the agent made this\n");
        OrchestrationKit.Write(tree, Path.Combine("evidence", "built.log"), "built by the agent\n");

        var deleted = await kit.DeleteAsync("a7", apply: true, discard: discard);

        Assert.Equal(HarnessExit.Success, deleted.ExitCode);
        Assert.Equal(
            "deleted agent 'a7' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history",
            deleted.Message);
        Assert.Equal(
            [
                $"record {kit.Layout.AgentRecordFile("a7")}",
                NoSession,
                .. discard ? ["--discard-uncommitted keeps an agent's changes out of its fold, and nothing of an agent that only reads is ever folded"] : Array.Empty<string>(),
                $"delete-worktree o1/a7: removed worktree 'o1/a7'",
                $"  {tree}",
                "  discarded 2 uncommitted change(s): a.txt, made.txt",
                $"log {kit.Layout.LogFile("a7")}",
            ],
            deleted.Details);

        Assert.False(Directory.Exists(tree));
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
        Assert.False(File.Exists(Path.Combine(kit.Main, "made.txt")));
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));
        Assert.Equal(2, File.ReadAllLines(kit.Layout.LogFile("a7")).Length);

        var record = kit.Record("a7");
        Assert.Equal(AgentStates.Deleted, record.State);
        Assert.NotNull(record.DeletedAt);
        Assert.False(record.Abandoned);
        Assert.Null(record.Closing);
        Assert.True(Directory.Exists(kit.Layout.AgentDirectory("a7")));
    }

    /// <summary>
    /// Deleting one while the record of host copies does not read - so whether a host holds a copy of its tree is not known -
    /// removes nothing, its tree there or removed by hand: the record is read before the removal, as every deletion reads it,
    /// and the dry run and the --apply end alike in its refusal's code and words, saying nothing was removed - the agent live,
    /// its tree as it was, the record as it was. Red where the --apply asks for the removal first, which takes the tree and
    /// then cannot tell its copies (AgentService.DeleteReadingAsync).
    /// </summary>
    /// <param name="there">Whether its tree is there; else it was removed by hand.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingOneWhileTheRecordOfHostCopiesDoesNotRead_RemovesNothing_InTheRefusalsCode(bool there)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var layout = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout;
        var copies = HostCopyRecord.PathOf(layout);

        if (!there)
        {
            kit.Harness.FileSystem.DeleteDirectory(tree);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(copies)!);
        File.WriteAllText(copies, "not json");
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        var why = Assert.Throws<HarnessException>(() => record.All(layout)).Message.TrimEnd('.');
        var said = $"Agent 'a7' of 'o1' was not deleted: {why}. Nothing was removed.";
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Refused, said, (RequestStanding?)RequestStanding.Refused), (dry.ExitCode, dry.Message, Assert.IsType<AgentVerbFacts>(dry.Facts).Standing));

        var deleted = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Refused, said), (deleted.ExitCode, deleted.Message));
        Assert.Equal((AgentStates.Live, there), (kit.Record("a7").State, Directory.Exists(tree)));
        Assert.Equal("not json", File.ReadAllText(copies));
    }

    /// <summary>
    /// Deleting one whose tree delete-worktree refuses, or cannot check, writes nothing before that removal - so it ends in the
    /// removal's own code, its words first and the tree still there after them, the agent live - and its dry run, which asks
    /// each check of the removal as the --apply's removal does, ends in that same code and says those same words, taking
    /// nothing: a commit nothing else holds (13), and leg copies kept in it the disk would not list (16), which the dry run
    /// says as every deletion's says what is kept in the tree. Red where a
    /// deletion whose removal is its first write ends incomplete (AgentService.RemovalEnd), or where its dry run asks nothing
    /// of the removal (IWorktreeService.MeasureDeletionAsync).
    /// </summary>
    /// <param name="commit">Whether the tree holds a commit nothing else does; else leg copies that cannot be listed.</param>
    /// <param name="code">The removal's own code.</param>
    [Theory]
    [InlineData(true, HarnessExit.Refused)]
    [InlineData(false, HarnessExit.FileFailed)]
    public async Task DeletingOneWhoseRemovalIsRefused_EndsInTheRemovalsCodeAndWords_InTheDryRunAsInTheApply(bool commit, int code)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var slot = Path.Combine(tree, HarnessLayout.LegsDirectoryName);
        var disk = new CannotList(kit.Harness.FileSystem, slot, denied: false);

        if (commit)
        {
            await kit.GitAsync(tree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
        }
        else
        {
            Directory.CreateDirectory(slot);
        }

        var agents = commit ? kit.Harness.AgentService : kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        IWorktreeService worktrees = commit ? kit.Harness.WorktreeService : kit.Harness.Worktrees(disk);
        var own = (await worktrees
            .MeasureDeletionAsync(kit.Main, "o1/a7", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;
        var stopped = $"delete-worktree did not finish: {own.Message.TrimEnd('.')}; its tree '{tree}' is still there";

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(code, own.ExitCode);
        Assert.Equal(
            (code, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - removes its tree at '{tree}' with whatever it wrote there, and marks it deleted; pass --apply to do it{(commit ? DryRuns.RemovalStopsFirst : DryRuns.UnremovableFirst)}"),
            (dry.ExitCode, dry.Message));
        Assert.Contains(
            commit
                ? $"its removal could not finish now: delete-worktree did not finish: {own.Message.TrimEnd('.')}"
                : Assert.Single((await worktrees.CopiesHeldAsync("o1/a7", new HarnessLayout(kit.Main, kit.Main), tree, cancellationToken: Token)).Lines).Line,
            dry.Details!);
        Assert.Equal((AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(tree)));

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(
            (code, $"Agent 'a7' of 'o1' is not deleted yet: {stopped}. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine("o1", "a7")} again."),
            (applied.ExitCode, applied.Message));
        Assert.Equal((AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(tree)));
    }

    /// <summary>
    /// Deleting one whose tree is gone is refused over what its removal refuses to clear round - git's record of a linked
    /// worktree there, locked or on a commit nothing else reaches - and over what stands where the tree would be and is no
    /// directory - a file, a link - which is said for what it is: the dry run and the --apply alike, in that
    /// removal's own code (13) and words, as its measure gives them typed, the agent live, git's record, the file and the link
    /// as they were. Red where the measure asks nothing of a gone tree (WorktreeService.DeletionAsync), or where what is no
    /// directory is passed over as a tree gone (WorktreeService.RefuseNoDirectory).
    /// </summary>
    /// <param name="held">What stands in the way.</param>
    /// <param name="says">What the refusal says of it.</param>
    [Theory]
    [InlineData("a lock", "it is locked: on a USB disk")]
    [InlineData("a commit", "1 commit")]
    [InlineData("a file", "is a file, where the worktree would be")]
    [InlineData("a dead link", ", and nothing a link leads to is deleted as the worktree of its name")]
    public async Task DeletingOneWhoseTreeIsGone_IsRefusedOverWhatItsRemovalRefuses_InTheDryRunAsInTheApply(string held, string says)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var recorded = held is "a lock" or "a commit";
        kit.Harness.FileSystem.DeleteDirectory(tree);

        if (recorded)
        {
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", tree);

            if (held == "a commit")
            {
                await kit.GitAsync(tree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
            }
            else
            {
                await kit.GitAsync(kit.Main, "worktree", "lock", "--reason", "on a USB disk", tree);
            }

            kit.Harness.FileSystem.DeleteDirectory(tree);
        }
        else if (held == "a file")
        {
            File.WriteAllText(tree, "nobody's\n");
        }
        else
        {
            var target = Directory.CreateDirectory(temp.Combine("led-to")).FullName;
            TestLinks.DirectoryLink(tree, target);
            Directory.Delete(target);
        }

        var there = kit.Harness.FileSystem.KindOf(tree);
        var listed = (await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed;
        var own = (await kit.Harness.WorktreeService.MeasureDeletionAsync(kit.Main, "o1/a7", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;

        Assert.Equal((HarnessExit.Refused, recorded ? 2 : 1), (own.ExitCode, listed.Count));
        Assert.Contains(says, own.Message, StringComparison.Ordinal);

        var dry = await kit.DeleteAsync("a7", apply: false);
        var applied = await kit.DeleteAsync("a7", apply: true);
        var stopped = $"delete-worktree did not finish: {own.Message.TrimEnd('.')}";

        Assert.Equal(
            (HarnessExit.Refused, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - finds its tree at '{tree}' gone and clears what is left of it - {(recorded ? AgentService.StillRecorded(tree) : $"'{tree}' is still there")} - and marks it deleted; pass --apply to do it{DryRuns.RemovalStopsFirst}"),
            (dry.ExitCode, dry.Message));
        Assert.Contains($"its removal could not finish now: {stopped}", dry.Details!);

        // A link there is said to be there still, as what a removal leaves is; a file is somebody's, and never the tree.
        Assert.Equal(
            (HarnessExit.Refused, $"Agent 'a7' of 'o1' is not deleted yet: {stopped}{(held == "a dead link" ? $"; its tree '{tree}' is still there" : string.Empty)}. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine("o1", "a7")} again."),
            (applied.ExitCode, applied.Message));
        Assert.Equal((AgentStates.Live, there), (kit.Record("a7").State, kit.Harness.FileSystem.KindOf(tree)));
        Assert.Equal(listed.Select(worktree => worktree.Path), (await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed.Select(worktree => worktree.Path));

        if (held == "a dead link")
        {
            TestLinks.RemoveDirectoryLink(tree);
        }
    }

    /// <summary>
    /// Deleting one whose tree is gone while git still records a worktree there - nothing holding that record, its commit reached
    /// elsewhere - says the record is what is left and clears it: the dry run goes through (0) naming it, the --apply clears it
    /// and marks the agent deleted. Red where the dry run says nothing is left of the tree (AgentService.LeftAsync), or the
    /// deletion leaves git's record (WorktreeService.ClearRecordAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOneWhoseGoneTreeGitStillRecords_SaysSo_AndClearsThatRecord()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        kit.Harness.FileSystem.DeleteDirectory(tree);
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", tree);
        kit.Harness.FileSystem.DeleteDirectory(tree);
        Assert.Equal(2, (await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed.Count);

        var dry = await kit.DeleteAsync("a7", apply: false);

        Assert.Equal(
            (HarnessExit.Success, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - finds its tree at '{tree}' gone and clears what is left of it - {AgentService.StillRecorded(tree)} - and marks it deleted; pass --apply to do it"),
            (dry.ExitCode, dry.Message));

        var applied = await kit.DeleteAsync("a7", apply: true);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal(AgentStates.Deleted, kit.Record("a7").State);
        Assert.Single((await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed);
    }

    /// <summary>
    /// A worktree git lists that no reader can tell, another's and none of the agent's, keeps no deletion of one, its tree
    /// there or gone already: its removal asks git about its own tree, or looks for git's record of one gone among git's
    /// records themselves, and no list, so the dry run, which asks what that removal asks, goes through (0) as the --apply
    /// does, the agent deleted - the deletion of an agent that works alike. Red where the dry run asks git's whole list of a
    /// tree that is there (AgentService.DeleteReadingAsync), where what is left is looked for in that list
    /// (AgentService.LeftAsync), or where the record of a tree gone is (WorktreeService.RecordToClearAsync).
    /// </summary>
    /// <param name="reads">Whether the agent only reads; else it works.</param>
    /// <param name="gone">Whether its tree was removed by hand.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task DeletingOneBesideAWorktreeNoReaderCanTell_GoesThrough_InTheDryRunAsInTheApply(bool reads, bool gone)
    {
        using var temp = new TempDirectory();
        ListingAlso? listing = null;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => listing = new ListingAlso(inner));

        if (reads)
        {
            await kit.CreateReadingAgentAsync("a7");
        }
        else
        {
            await kit.CreateAgentAsync("a7");
        }

        var tree = kit.Worktree("a7");
        listing!.Also = $"worktree elsewhere\nHEAD {new string('a', 40)}\ndetached\n\n";

        if (gone)
        {
            kit.Harness.FileSystem.DeleteDirectory(tree);
        }

        await Assert.ThrowsAsync<HarnessException>(() => kit.Harness.WorktreeService.ListAsync(kit.Main, Token));

        var dry = await kit.DeleteAsync("a7", apply: false, discard: gone && !reads);
        var applied = await kit.DeleteAsync("a7", apply: true, discard: gone && !reads);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal((AgentStates.Deleted, false), (kit.Record("a7").State, Directory.Exists(tree)));
    }

    /// <summary>
    /// git's record of another worktree that cannot be followed or read - its way past a place the harness cannot look into,
    /// its links leading round, its gitdir this user's not to read - says nothing of the agent's tree, so it keeps no deletion
    /// of one: the dry run goes through (0) and the --apply deletes the agent, an agent that works whose tree is there, which
    /// looks for git's record of that tree once it went, and one whose tree is gone already, which looks for the record to
    /// clear. Red where the look for one worktree's record ends at the first record it cannot read or follow
    /// (GitWorktreeRecords.Of).
    /// </summary>
    /// <param name="fault">What is wrong with the other's record.</param>
    /// <param name="gone">Whether the agent only reads, its tree gone; else it works, its tree there.</param>
    [Theory]
    [InlineData("untold", false)]
    [InlineData("untold", true)]
    [InlineData("round", false)]
    [InlineData("round", true)]
    [InlineData("unread", false)]
    [InlineData("unread", true)]
    public async Task DeletingOneBesideAnothersRecordNoOneCanFollow_GoesThrough_InTheDryRunAsInTheApply(string fault, bool gone)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var other = temp.Combine("other");
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", other);
        var place = (await kit.Harness.GitClient.GetRepositoryRootAsync(other, Token))!;
        var record = (await kit.Harness.GitClient.GetLocationAsync(other, Token))!.GitDirectory;

        if (gone)
        {
            await kit.CreateReadingAgentAsync("a7");
            kit.Harness.FileSystem.DeleteDirectory(kit.Worktree("a7"));
        }
        else
        {
            await kit.CreateAgentAsync("a7");
        }

        IFileSystem disk = fault switch
        {
            "untold" => new WalkRaises(kit.Harness.FileSystem, place, path => new UntoldPathException(path, place, "is a directory this process may not look in")),
            "round" => new WalkRaises(kit.Harness.FileSystem, place, path => new LinkCycleException(path, place)),
            _ => new Held(kit.Harness.FileSystem, Path.Combine(record, "gitdir"), denied: true),
        };
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal((AgentStates.Deleted, false), (kit.Record("a7").State, Directory.Exists(kit.Worktree("a7"))));
        Assert.True(Directory.Exists(other));

        if (disk is WalkRaises walked)
        {
            Assert.NotEmpty(walked.Failed);
        }
    }

    /// <summary>
    /// A sweep holding the copy a host keeps of the tree of one leaves its deletion unfinished with nothing of the deletion
    /// written before the removal, so the dry run ends as the removal does, refused (13), naming the sweep - the --apply
    /// alike, the agent left live and the copy recorded. Red where the dry run reads no copy a host keeps of a reading
    /// agent's tree, or answers it incomplete as a deletion that has written already (DryRuns.Answer's begins).
    /// </summary>
    [Fact]
    public async Task DeletingOneWhoseHostCopyASweepHolds_IsRefused_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        record.Claim(layout, new HostCopyEntry(name, "ssh pi", copy, tree));
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));
        var sweep = MutationWorkers.SweepLock(Core.Hosts.HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        var attempt = await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token);

        await using var swept = HeldLock.Of(attempt);

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(
            (HarnessExit.Refused, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - removes its tree at '{tree}' with whatever it wrote there, and marks it deleted; pass --apply to do it, {TreeHolders.RemovalFirstHeld}"),
            (dry.ExitCode, dry.Message));
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{sweep.Tree}' on ssh pi is held by ", StringComparison.Ordinal));
        Assert.True(Directory.Exists(tree));

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld, OutcomeCause.LockHeld), (applied.ExitCode, applied.Cause, dry.Cause));
        Assert.Equal(
            (RequestStanding.Sound, sweep.Tree),
            (Assert.IsType<AgentVerbFacts>(applied.Facts).Standing, Assert.Single(Assert.IsType<AgentVerbFacts>(applied.Facts).Holders!.Holders).Path));
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
        Assert.Single(record.Of(layout, name));
    }

    /// <summary>
    /// A sweep or a run only the host knows of - started there, or from another machine - that holds a worker or a leg copy kept
    /// in the host's copy of the tree of one is named by what the host answers: the --apply's document holds each in heldNow,
    /// with its host, the place and what its claim records, said on the copy's line as what it is - the request sound and the
    /// cause a held lock where they are all that keep the copy, and named still beside a worker no waiting lets go, whose code
    /// decides. Red where
    /// the holder a host names is left on the lines alone (AgentService.HeldNowAsync, HostCopyRemoval.Held).
    /// </summary>
    /// <param name="beside">Whether another worker of the copy could not be removed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingOneWhoseHostNamesTheSweepHoldingItsCopy_NamesThatSweepInHeldNow(bool beside)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", copy, kit.Worktree("a7")));
        var taken = DateTimeOffset.UnixEpoch.AddDays(20000);
        WorkerLeft[] left =
        [
            new(copy + "/.m/w1", "a sweep still running holds it: run r1", WorkerLeftAs.Held, new LogOwner("pi", 4242, "r1", taken)),
            new(copy + "/.l/w2", "a run still running holds it: run r2", WorkerLeftAs.Held) { Copy = KeptCopy.Leg },
            .. beside ? [new WorkerLeft(copy + "/.m/w3", "a file in it would not go", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed)] : Array.Empty<WorkerLeft>(),
        ];
        var (copies, gone) = Reaching(kit, _ => new WorkersRemoval([], left));
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, hostCopies: copies);

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(applied.Data[0])!;

        Assert.Equal((beside ? HarnessExit.FileFailed : HarnessExit.Refused, beside ? OutcomeCause.None : OutcomeCause.LockHeld), (applied.ExitCode, applied.Cause));
        Assert.Equal(beside ? null : "sound", (string?)document["request"]);
        Assert.Equal(
            [
                ("copy", "ssh pi", copy + "/.m/w1", (int?)4242, "r1"),
                ("copy", "ssh pi", copy + "/.l/w2", null, null),
            ],
            document["heldNow"]!.AsArray().Select(holder => ((string?)holder!["holds"], (string?)holder["host"], (string?)holder["path"], (int?)holder["processId"], (string?)holder["run"])));
        Assert.Equal(
            [
                $"ssh pi: its copy at '{copy}' stays, and is still recorded: a {MutationWorkers.Member} kept in it is in use - '{copy}/.m/w1': a sweep still running holds it: run r1",
                $"ssh pi: its copy at '{copy}' stays, and is still recorded: a {LegCopies.Member} kept in it is in use - '{copy}/.l/w2': a run still running holds it: run r2",
            ],
            document["heldNow"]!.AsArray().Select(holder => (string?)holder!["said"]));
        Assert.Empty(gone);
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
    }

    /// <summary>
    /// A sweep that took a worker of a host's copy of the tree of one, or the copy itself, between the asking and the removal is
    /// named in heldNow by the --apply as one found there before anything went: whether the workers' removal left it held, a place
    /// the walk could not see past ended that removal beside it, or the copy's own removal was kept by it - each in the code of
    /// what kept the copy, its line saying the worker that went before that. Red where one of those ends of a copy sets its line
    /// and not who holds it (HostCopyRemover.KeptBy).
    /// </summary>
    /// <param name="met">How the sweep was met.</param>
    [Theory]
    [InlineData("as its workers went")]
    [InlineData("beside a place not told")]
    [InlineData("as the copy went")]
    public async Task DeletingOneWhoseHostsCopyASweepTookMeanwhile_NamesThatSweepInHeldNow(string met)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", copy, kit.Worktree("a7")));
        var taken = new WorkerLeft(copy + "/.m/w2", "a sweep still running holds it: run r1", WorkerLeftAs.Held, new LogOwner("pi", 4242, "r1", DateTimeOffset.UnixEpoch.AddDays(20000)));
        var went = new WorkersRemoval([new WorkerRemoved(copy + "/.m/w1", 2048)], met == "as the copy went" ? [] : [taken])
        {
            Untold = met == "beside a place not told" ? new UntoldPlace(copy + "/.m/w3", copy + "/.m", UntoldPast.Why) : null,
        };
        var (copies, gone) = Reaching(
            kit,
            measureOnly => measureOnly ? WorkersRemoval.None : went,
            met == "as the copy went" ? new HarnessException(HarnessExit.Refused, "a sweep took a worker in it") { KeptBy = taken } : null);
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, hostCopies: copies);

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);
        var holder = Assert.Single(Assert.IsType<AgentVerbFacts>(applied.Facts).Holders!.Holders);
        var stays = $"ssh pi: its copy at '{copy}' stays, and is still recorded: ";
        var held = $"a {MutationWorkers.Member} kept in it is in use - '{taken.Path}': a sweep still running holds it: run r1";

        Assert.Equal((HarnessExit.Refused, met == "beside a place not told" ? OutcomeCause.None : OutcomeCause.LockHeld), (applied.ExitCode, applied.Cause));
        Assert.Equal(("ssh pi", taken.Path, (int?)4242, stays + held), (holder.Host, holder.Path, holder.Claim?.ProcessId, holder.Said));
        Assert.Contains(
            applied.Details!,
            line => line.StartsWith($"  {stays}{(met == "beside a place not told" ? KnownCauses.Refusal(went.Untold!.Raised()).Message.TrimEnd('.') : held)}", StringComparison.Ordinal)
                && line.EndsWith($"; 1 mutation worker(s) kept in it were removed before that, {DiskSpace.Size(2048)}", StringComparison.Ordinal));
        Assert.Empty(gone);
    }

    /// <summary>
    /// A host's copy of the tree of one that a sweep holds is named in heldNow whatever else stops its removal - a commit nothing
    /// else reaches, or files of the tree another program holds open - by the --apply as by the dry run: of an agent that only
    /// reads, nothing written, and of one that works, closed by then and incomplete (21). Red where who holds a copy is read only
    /// where the copy is what stopped the removal, or where nothing had been written (AgentService.HeldNowAsync).
    /// </summary>
    /// <param name="reads">Whether the agent only reads; else it works.</param>
    /// <param name="commit">Whether a commit stops it; else files held open do.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task DeletingOne_WhateverStopsIt_NamesTheSweepThatHoldsItsHostsCopy_InTheApplyAsInTheDryRun(bool reads, bool commit)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await MadeAsync(kit, reads);
        var (tree, layout, name) = (kit.Worktree("a7"), new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, tree));
        var sweep = MutationWorkers.SweepLock(HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        await using var swept = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token));

        if (commit)
        {
            await kit.GitAsync(tree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
        }

        IFileSystem disk = commit ? kit.Harness.FileSystem : new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(tree, "a.txt"));
        var agents = kit.Harness.Agents(
            disk,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        foreach (var apply in new[] { false, true })
        {
            var answered = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply, discardUncommitted: !reads && commit, Token);
            var holder = Assert.Single(Assert.IsType<AgentVerbFacts>(answered.Facts).Holders!.Holders);

            Assert.Equal(reads ? HarnessExit.Refused : HarnessExit.Incomplete, answered.ExitCode);
            Assert.Equal((true, "ssh pi", sweep.Tree), (holder.Copy, holder.Host, holder.Path));
            Assert.Equal((apply && !reads ? AgentStates.Closed : AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(tree)));
        }
    }

    /// <summary>
    /// A removal that raises rather than answers - a place it cannot see past, met as it asks of the copies kept in the tree -
    /// ends the deletion refused over that place (13), one that works closed by then and one that only reads live still, and its
    /// document names the sweep that holds its host's copy as one whose removal answered a stop does, the place said once - and
    /// beside that holder, in heldUnread, where it keeps who holds the copies kept in the tree from being told. So does the
    /// deletion of a live one whose worktree is gone, whose removal meets its place at the copies hosts keep. Red
    /// where what a removal raised ends the deletion with nobody asked (AgentService.ClosedByAsync, DeleteReadingAsync,
    /// AbandonGoneAsync).
    /// </summary>
    /// <param name="agent">Whether the agent works, only reads, or works and its worktree is gone.</param>
    [Theory]
    [InlineData("works")]
    [InlineData("reads")]
    [InlineData("gone")]
    public async Task DeletingOneWhoseRemovalRaises_NamesTheSweepThatHoldsItsHostsCopyAllTheSame(string agent)
    {
        var (reads, gone) = (agent == "reads", agent == "gone");
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await MadeAsync(kit, reads);
        var (tree, layout, name) = (kit.Worktree("a7"), new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, tree));
        var sweep = MutationWorkers.SweepLock(HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        await using var swept = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token));
        var disk = new UntoldOn(kit.Harness.FileSystem, nameof(IFileSystem.EnumerateDirectories), Path.Combine(tree, HarnessLayout.MutationsDirectoryName));
        var away = new UntoldPathException("/home/pi/repo/x", "/home/pi", UntoldPast.Why);
        var remover = new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform);
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService, hostCopies: gone ? new RaisesAsItRemoves(remover, away) : remover);

        if (gone)
        {
            kit.Harness.FileSystem.DeleteDirectory(tree);
        }

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: true, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(applied.Data))!;
        var place = gone ? away : disk.Raised[0];
        var said = KnownCauses.Refusal(place).Message.TrimEnd('.');

        Assert.Equal((HarnessExit.Refused, reads || gone ? AgentStates.Live : AgentStates.Closed, !gone), (applied.ExitCode, kit.Record("a7").State, Directory.Exists(tree)));
        Assert.StartsWith(
            $"Agent 'a7' of 'o1' {(gone ? "was not deleted" : reads ? "is not deleted yet" : "is closed and not deleted yet")}: ",
            applied.Message,
            StringComparison.Ordinal);
        Assert.Same(place, applied.Untold);
        Assert.Equal(2, applied.Message.Split(said).Length);
        Assert.Equal(sweep.Tree, Assert.Single(document["heldNow"]!.AsArray())!["path"]!.GetValue<string>());
        Assert.Equal(gone ? null : $"which copies kept in it a run or a sweep holds cannot be told: {said}", document["heldUnread"]?.GetValue<string>());
    }

    /// <summary>The real removal of host copies, its locks told, which meets a place it cannot see past as it deals with the copies.</summary>
    private sealed class RaisesAsItRemoves(HostCopyRemover inner, UntoldPathException place) : IHostCopyRemover
    {
        public Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, HarnessConfig? treeConfig, RemovalRecords records, CancellationToken cancellationToken = default)
            => throw place;

        public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records)
            => inner.RemovalLocks(context, worktree, tree, runId, records);

        public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => inner.HostsHoldingGone(context);

        public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
            => inner.RemoveGoneAsync(context, host, measureOnly, cancellationToken);

        public Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default)
            => inner.RemoveGoneCopyAsync(context, copy, cancellationToken);

        public Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
            => inner.RemoveUnderAsync(context, directory, records, cancellationToken);
    }

    /// <summary>
    /// A place the look at who holds the copies kept in the tree meets, once files another program holds had stopped the removal,
    /// never replaces that stop: the deletion ends in its code and words, the place said once after them - and waiting is no
    /// answer any more, so it carries no cause to wait on and its request stands refused, and who holds the copies is said to be
    /// untold, heldNow null and the place in heldUnread. Red where the place met then escapes
    /// the deletion, goes unsaid, or leaves the cause of a wait (AgentService.HeldNowAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOne_WhereWhoHoldsItsCopiesCannotBeToldOnceItStopped_SaysTheStopThenThePlace_AndIsNoWait()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var (tree, open) = (kit.Worktree("a7"), new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(kit.Worktree("a7"), "a.txt")));
        var place = new UntoldPathException(Path.Combine(tree, HarnessLayout.MutationsDirectoryName, "w1"), Path.Combine(tree, HarnessLayout.MutationsDirectoryName), UntoldPast.Why);

        // Met by the look after the stop alone: the files are asked after once the copies kept in the tree were.
        var agents = kit.Harness.Agents(
            new RaisesOnce(open, Path.Combine(tree, HarnessLayout.MutationsDirectoryName), () => open.Asked > 0 ? place : null),
            kit.Harness.AnchorRegistryService);

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);

        Assert.Equal(
            (HarnessExit.Refused, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused, AgentStates.Live, true),
            (applied.ExitCode, applied.Cause, Assert.IsType<AgentVerbFacts>(applied.Facts).Standing, kit.Record("a7").State, Directory.Exists(tree)));
        Assert.StartsWith("Agent 'a7' of 'o1' is not deleted yet: delete-worktree did not finish: ", applied.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            $"; which copies kept in it a run or a sweep holds cannot be told: {KnownCauses.Refusal(place).Message.TrimEnd('.')}. Deal with what is named, then run "
                + $"{OrchestrationReports.DeleteAgentLine("o1", "a7")} again.",
            applied.Message,
            StringComparison.Ordinal);

        var document = JsonNode.Parse(Assert.Single(applied.Data))!;

        Assert.Null(document["heldNow"]);
        Assert.Equal($"which copies kept in it a run or a sweep holds cannot be told: {KnownCauses.Refusal(place).Message.TrimEnd('.')}", document["heldUnread"]!.GetValue<string>());
    }

    /// <summary>
    /// A record of the copies hosts keep that stops reading while an --apply goes on, its removal ended over a host away, is said
    /// after that stop, once, and who holds the copies is untold: heldNow null, the record in heldUnread, and the request refused,
    /// as that record's failure has it, since that and not the request is what must be put right. Red where the copies of a
    /// record that could not be read are said to be held by nobody, or the request stands as the away host's code alone has it
    /// (AgentService.HeldNowAsync, DryRuns.StandingOver).
    /// </summary>
    [Fact]
    public async Task DeletingOne_WhereTheRecordOfHostCopiesStopsReadingMeanwhile_SaysSoAfterTheStop_NeverThatNobodyHolds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var (tree, layout, name) = (kit.Worktree("a7"), new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, tree));
        var (copies, _) = Reaching(
            kit,
            _ => WorkersRemoval.None,
            reason: () =>
            {
                File.WriteAllText(HostCopyRecord.PathOf(layout), "not json");
                return "it is away";
            });
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, hostCopies: copies);

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(applied.Data))!;
        var why = document["heldUnread"]!.GetValue<string>();

        Assert.False(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Null(document["heldNow"]);
        Assert.Equal("refused", document["request"]!.GetValue<string>());
        Assert.StartsWith("which copies hosts keep of it cannot be told: ", why, StringComparison.Ordinal);
        Assert.StartsWith("Agent 'a7' of 'o1' is not deleted yet: ", applied.Message, StringComparison.Ordinal);
        Assert.Equal(2, applied.Message.Split(why[(why.IndexOf(": ", StringComparison.Ordinal) + 2)..]).Length);
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
    }

    /// <summary>
    /// One whose record cannot be written once its tree went - a full disk - is answered as the stop of a deletion it is (16): its
    /// tree said to be gone, what the removal took among its lines, the agent live still, and the deletion run again marks it
    /// deleted. Red where that failure leaves as it was raised, the removal unsaid (AgentService.DeleteReadingAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOne_WhoseRecordTheDiskWouldNotTake_SaysItsTreeIsGoneAndWhatTheRemovalTook()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var disk = new UnwritableRecord(kit.Harness.FileSystem, kit.Layout.AgentRecordFile("a7"));
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);

        Assert.True(disk.Asked);
        Assert.Equal(
            (HarnessExit.FileFailed, $"Agent 'a7' of 'o1' is not deleted yet: its tree is gone, and its record could not be written to say so: {FullDiskFileSystem.Why.TrimEnd('.')}. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine("o1", "a7")} again."),
            (stopped.ExitCode, stopped.Message));
        Assert.Contains("delete-worktree o1/a7: removed worktree 'o1/a7'", stopped.Details!);
        Assert.Empty(Assert.IsType<JsonArray>(JsonNode.Parse(Assert.Single(stopped.Data))!["heldNow"]));
        Assert.Equal((AgentStates.Live, false), (kit.Record("a7").State, Directory.Exists(tree)));
        Assert.True((await kit.DeleteAsync("a7", apply: true)).Succeeded);
        Assert.Equal(AgentStates.Deleted, kit.Record("a7").State);
    }

    /// <summary>A disk whose listing of one directory's directories raises what <paramref name="met"/> gives, once it gives anything.</summary>
    private sealed class RaisesOnce(IFileSystem inner, string directory, Func<Exception?> met) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) && met() is { } raised
                ? throw raised
                : base.EnumerateDirectories(path);
    }

    /// <summary>
    /// Where the lock file stops reading while an --apply goes on, who holds the copies of the tree cannot be told, and its
    /// document says so whatever stopped it - a host away here: its heldNow null and the reason in heldUnread, never an empty
    /// heldNow that says nobody holds any. Red where a stopped --apply answers the holders it could not read as none
    /// (AgentService.HeldNowAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOne_StoppedWhileTheLockDoesNotRead_SaysWhyNobodyIsNamed_NeverThatNobodyHolds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var (tree, layout, name) = (kit.Worktree("a7"), new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, tree));

        // Gone already, so no hold of the tree's is given back through the lock file once it does not read.
        kit.Harness.FileSystem.DeleteDirectory(tree);
        var (copies, gone) = Reaching(
            kit,
            _ => WorkersRemoval.None,
            reason: () =>
            {
                File.WriteAllText(layout.LockFile, "not the lock");
                return "it is away";
            });
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, hostCopies: copies);

        var answered = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;

        Assert.False(answered.Succeeded, OrchestrationKit.Describe(answered));
        Assert.True(document["applied"]!.GetValue<bool>());
        Assert.Null(document["heldNow"]);
        Assert.StartsWith("The run lock '", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty(gone);
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
    }

    /// <summary>
    /// Where the lock file stops reading while an --apply goes on and the host of its copy answered that a sweep there holds
    /// it, that holder is named all the same: heldNow names the sweep's copy, as the host answered it, and heldUnread says the
    /// lock beside it - who holds is told but in part, never dropped for it. Red where a lock that does not read drops the
    /// holders a host answered (TreeHeld.And).
    /// </summary>
    [Fact]
    public async Task DeletingOne_StoppedWhileTheLockDoesNotRead_StillNamesTheSweepItsHostAnswered()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var (tree, layout, name) = (kit.Worktree("a7"), new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, tree));

        // Gone already, so no hold of the tree's is given back through the lock file once it does not read.
        kit.Harness.FileSystem.DeleteDirectory(tree);
        var (copies, gone) = Reaching(
            kit,
            _ =>
            {
                File.WriteAllText(layout.LockFile, "not the lock");
                return new WorkersRemoval([], [new(copy + "/.m/w1", "a sweep still running holds it: run r1", WorkerLeftAs.Held)]);
            });
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, hostCopies: copies);

        var answered = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;
        var holder = Assert.Single(document["heldNow"]!.AsArray())!;

        Assert.False(answered.Succeeded, OrchestrationKit.Describe(answered));
        Assert.Equal(("copy", copy + "/.m/w1", "ssh pi"), (holder["holds"]!.GetValue<string>(), holder["path"]!.GetValue<string>(), holder["host"]!.GetValue<string>()));
        Assert.StartsWith("The run lock '", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty(gone);
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
    }

    /// <summary>
    /// A copy kept in the tree of one that a run or a sweep holds - a leg copy a run builds in, a mutation worker a sweep
    /// works in - refuses its deletion, nothing of it written, and is no fault of the request: the dry run and the --apply end
    /// alike in the removal's own code (13), their cause a held lock a caller waits out, the request sound and the one holder
    /// in heldNow, said as its family's line says it - the dry run ending in the words that say waiting is all there is to do,
    /// the --apply in the removal's own. Red where the dry run answers such a copy as a refusal of the request
    /// (AgentService.DeleteReadingAsync), or where the --apply drops the removal's cause (AgentService.StoppedBy) or names
    /// nobody (AgentService.HeldNowAsync).
    /// </summary>
    /// <param name="sweeps">Whether a sweep holds a mutation worker; else a run holds a leg copy.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingOneWhoseTreeHoldsACopyARunHolds_IsRefusedSound_NamingTheHolder_InTheDryRunAsInTheApply(bool sweeps)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var copy = sweeps ? MutationWorkers.PathOf(tree, variant, 1) : LegCopies.PathOf(tree, variant);
        var run = RunId.New();
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);

        if (sweeps)
        {
            new DirectoryClaims(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.Identity, MutationWorkers.Claims("check-mutations")).Claim(copy, run, LockForce.Unoffered);
        }

        await using var held = sweeps
            ? null
            : HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
                layout,
                new LockRequest { Host = "local", Tree = copy, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
                Token));
        var own = (await kit.Harness.WorktreeService.MeasureDeletionAsync(kit.Main, "o1/a7", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;
        var line = Assert.Single((await kit.Harness.WorktreeService.CopiesHeldAsync("o1/a7", layout, tree, cancellationToken: Token)).Lines).Line;

        Assert.StartsWith($"left the {(sweeps ? MutationWorkers.Member : LegCopies.Member)} '{copy}' kept in it: ", line, StringComparison.Ordinal);
        Assert.Contains($"run {run.Value}", line, StringComparison.Ordinal);

        foreach (var apply in new[] { false, true })
        {
            var answered = await kit.Harness.AgentService.DeleteAsync(
                kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply, discardUncommitted: false, Token, json: true);
            var document = JsonNode.Parse(Assert.Single(answered.Data))!;

            Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld), (answered.ExitCode, answered.Cause));
            Assert.Equal(
                apply
                    ? $"Agent 'a7' of 'o1' is not deleted yet: delete-worktree did not finish: {own.Message.TrimEnd('.')}; its tree '{tree}' is still there. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine("o1", "a7")} again."
                    : $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - removes its tree at '{tree}' with whatever it wrote there, and marks it deleted; pass --apply to do it, {TreeHolders.RemovalFirstHeld}",
                document["summary"]!.GetValue<string>());
            Assert.Equal("sound", document["request"]!.GetValue<string>());
            Assert.Empty(document["refusals"]!.AsArray());

            var holder = Assert.Single(document["heldNow"]!.AsArray())!;

            Assert.Equal(
                ("copy", copy, run.Value, line),
                (holder["holds"]!.GetValue<string>(), holder["path"]!.GetValue<string>(), holder["run"]!.GetValue<string>(), holder["said"]!.GetValue<string>()));
            Assert.Equal((AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(copy)));
        }
    }

    /// <summary>
    /// A tree a run holds refuses a deletion at its hold, an agent that only reads and one that works alike, so nothing of
    /// its removal is asked: the dry run as the --apply is refused (13), the request sound, the cause a held lock and the run
    /// in heldNow, though another program - that run's - holds files of the tree open. Red where the dry run asks the removal's
    /// checks of a tree a run holds (AgentService.DryRemovalAsync).
    /// </summary>
    /// <param name="reads">Whether the agent only reads; else it works.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingOneWhoseTreeARunHolds_WaitsForThatRun_NothingOfItsRemovalAsked(bool reads)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await MadeAsync(kit, reads);
        var tree = kit.Worktree("a7");
        var disk = new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(tree, "a.txt"));
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        var run = RunId.New();

        await using var held = await HeldAsync(kit, tree, run);

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.EndsWith($", {TreeHolders.Blocked}", dry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(dry.Details!, line => line.StartsWith("its removal could not finish now: ", StringComparison.Ordinal));
        Assert.Equal((0, AgentStates.Live, true), (disk.Asked, kit.Record("a7").State, Directory.Exists(tree)));

        foreach (var answered in new[] { dry, applied })
        {
            var facts = Assert.IsType<AgentVerbFacts>(answered.Facts);
            var holder = Assert.Single(facts.Holders!.Holders);

            Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld, (RequestStanding?)RequestStanding.Sound), (answered.ExitCode, answered.Cause, facts.Standing));
            Assert.Equal((false, run.Value), (holder.Copy, holder.Entry!.Holder.RunId));
        }
    }

    /// <summary>
    /// Files of a tree another program holds open stop its removal, a wait - but where the lock file stops reading meanwhile,
    /// waiting is no answer: the --apply drops the cause, and its request stands as the lock's failure has it, refused (13), as
    /// the dry run at that moment answers it, by the one rule of both (DryRuns.StandingOver); heldUnread says the lock, and
    /// heldNow names nobody - of an agent that only reads, whose stop is the removal's own refusal, as of one that works, whose
    /// stop leaves the deletion incomplete (21). The lock is said once, in heldUnread and in the summary alike - in the --apply's
    /// after what stopped its removal - never again beside its own words. Red where the dry run keeps a sound request over a
    /// lock that does not read (DryRuns.Answer), the --apply stands as its own code has it rather than as the lock's failure
    /// does (AgentService.Answered, HoldersMet.Unread), the --apply's reading of who holds at its end asks the lock for
    /// nothing, so a lock that does not read is never read as one (AgentService.HeldNowAsync), or the worktree's own lock is
    /// said in words of its own beside the lock's (KeptCopyLine.Stopping's why, WorktreeService.CopiesHeldAsync).
    /// </summary>
    /// <param name="reads">Whether the agent only reads; else it works.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingOneWhoseFilesAnotherProgramHolds_WhileTheLockStopsReading_StandsAsTheLocksFailureHasIt_InTheDryRunAsInTheApply(bool reads)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await MadeAsync(kit, reads);
        var tree = kit.Worktree("a7");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var disk = new LockBreaksOnceFilesAreAsked(kit.Harness.FileSystem, Path.Combine(tree, "a.txt"), layout.LockFile);
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true);

        Assert.True(disk.Broken);

        var locked = Assert.Throws<HarnessException>(() => kit.Harness.RunLock.Read(layout)).Message.TrimEnd('.');

        foreach (var answered in new[] { applied, dry })
        {
            var document = JsonNode.Parse(Assert.Single(answered.Data))!;
            var summary = document["summary"]!.GetValue<string>();

            Assert.Equal((OutcomeCause.None, "refused"), (answered.Cause, document["request"]!.GetValue<string>()));
            Assert.Null(document["heldNow"]);
            Assert.StartsWith("The run lock '", locked, StringComparison.Ordinal);
            Assert.Equal(locked, document["heldUnread"]!.GetValue<string>());
            Assert.Equal(1, summary.Split(locked).Length - 1);
        }

        // What stopped the --apply's removal comes first, the lock after it.
        var stoppedBy = JsonNode.Parse(Assert.Single(applied.Data))!["summary"]!.GetValue<string>();

        Assert.InRange(stoppedBy.IndexOf("a.txt", StringComparison.Ordinal), 0, stoppedBy.IndexOf(locked, StringComparison.Ordinal));

        Assert.Equal(reads ? AgentStates.Live : AgentStates.Closed, kit.Record("a7").State);
    }

    /// <summary>
    /// Files of a tree another program holds open, no run in it, stop the removal and end by themselves: the request stays
    /// sound, nobody in heldNow, and the dry run says what holds them and ends as the --apply - of an agent that only reads
    /// in the removal's own refusal (13), its cause files held, nothing written; of one that works incomplete (21), its fold
    /// in and the agent closed - and, the files let go, the same deletion goes through. Red where what another program holds
    /// is a refusal of the request (WorktreeService.DeletionAsync's cause, OutcomeCauses.IsWaited).
    /// </summary>
    /// <param name="reads">Whether the agent only reads; else it works.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingOneWhoseFilesAnotherProgramHolds_StaysSound_AndGoesThroughOnceTheyAreLetGo(bool reads)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await MadeAsync(kit, reads);
        var tree = kit.Worktree("a7");
        OrchestrationKit.Write(tree, "b.txt", "two\nagent edit\n");
        var disk = new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(tree, "a.txt"));
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        var own = (await kit.Harness.Worktrees(disk).MeasureDeletionAsync(kit.Main, "o1/a7", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;

        Assert.Equal((HarnessExit.Refused, OutcomeCause.FilesHeld), (own.ExitCode, own.Cause));

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var dried = Assert.IsType<AgentVerbFacts>(dry.Facts);

        Assert.Equal(
            reads ? (HarnessExit.Refused, OutcomeCause.FilesHeld) : (HarnessExit.Incomplete, OutcomeCause.None),
            (dry.ExitCode, dry.Cause));
        Assert.EndsWith(reads ? DryRuns.RemovalWaitsFirst : DryRuns.RemovalWaits, dry.Message, StringComparison.Ordinal);
        Assert.Contains($"its removal could not finish now: delete-worktree did not finish: {own.Message.TrimEnd('.')}", dry.Details!);
        Assert.Equal(((RequestStanding?)RequestStanding.Sound, 0, 0), (dried.Standing, dried.Holders!.Holders.Count, dried.Refusals.Count));

        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((dry.ExitCode, dry.Cause), (applied.ExitCode, applied.Cause));
        Assert.Contains(own.Message.TrimEnd('.'), applied.Message, StringComparison.Ordinal);
        Assert.Equal((reads ? AgentStates.Live : AgentStates.Closed, true), (kit.Record("a7").State, Directory.Exists(tree)));
        Assert.Equal(reads ? "two\n" : "two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        if (reads)
        {
            Assert.Equal(RequestStanding.Sound, Assert.IsType<AgentVerbFacts>(applied.Facts).Standing);
        }

        disk.Holds = false;

        var after = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.True(after.Succeeded, OrchestrationKit.Describe(after));
        Assert.Equal((AgentStates.Deleted, false), (kit.Record("a7").State, Directory.Exists(tree)));
    }

    /// <summary>
    /// A leg copy a run holds in the tree of one, or files of the tree another program holds open, beside what no waiting
    /// changes - a commit nothing else reaches, a copy a host keeps that cannot be told, a mutation worker whose marker does
    /// not read - is no wait: refused (13) over that, with no cause, the request refused, the dry run as the --apply, and the
    /// run that holds a copy named in heldNow by both. Red where the checks end at the copy held
    /// (WorktreeService.DeletionAsync), where the dry run asks nothing past it (AgentService.DryRemovalAsync), or where the
    /// --apply keeps the cause of a wait, or leaves the host's copy that ended it unsaid (AgentService.HeldNowAsync).
    /// </summary>
    /// <param name="copy">Whether a run holds a leg copy; else another program holds a file.</param>
    /// <param name="beside">What else is in the removal's way.</param>
    [Theory]
    [InlineData(true, "a commit")]
    [InlineData(true, "an untold host copy")]
    [InlineData(true, "an unread worker")]
    [InlineData(false, "a commit")]
    [InlineData(false, "an untold host copy")]
    public async Task DeletingOneOverAWait_BesideWhatNoWaitingChanges_IsRefused_InTheDryRunAsInTheApply(bool copy, string beside)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var leg = LegCopies.PathOf(tree, variant);
        var run = RunId.New();

        switch (beside)
        {
            case "a commit":
                await kit.GitAsync(tree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
                break;

            case "an untold host copy":
                var name = WorktreeAddress.Nested("o1", "a7").CopyName;
                new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
                    .Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, temp.Combine("unmounted", "o1", "a7")));
                break;

            default:
                var worker = MutationWorkers.PathOf(tree, variant, 1);
                Directory.CreateDirectory(Path.Combine(worker, HarnessLayout.DirectoryName));
                File.WriteAllText(Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");
                break;
        }

        if (copy)
        {
            await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
        }

        await using var held = copy ? await HeldAsync(kit, leg, run) : null;
        IFileSystem disk = copy ? kit.Harness.FileSystem : new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(tree, "a.txt"));
        var agents = kit.Harness.Agents(
            disk,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        foreach (var apply in new[] { false, true })
        {
            var answered = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply, discardUncommitted: false, Token);
            var facts = Assert.IsType<AgentVerbFacts>(answered.Facts);

            Assert.Equal((HarnessExit.Refused, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused), (answered.ExitCode, answered.Cause, facts.Standing));
            Assert.Equal(copy ? [run.Value] : Array.Empty<string>(), (facts.Holders?.Holders ?? []).Select(holder => holder.Entry!.Holder.RunId));
            Assert.Equal((AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(tree)));

            // The copy that turns the wait into a refusal is named by it, once.
            if (beside == "an untold host copy")
            {
                var told = string.Join("\n", [answered.Message, .. answered.Details ?? []]);

                Assert.Equal(2, told.Split("whose copy ssh pi: ").Length);
                Assert.Equal(apply, answered.Message.Contains("whose copy ssh pi: ", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>
    /// The deletion of one with a copy on an ssh host, over this machine's record of the holds on hosts' copies failing - it does
    /// not read (13), or the disk will not give it (16) - beside what else stops its removal: files another program holds, a mutation
    /// worker a sweep holds or a leg copy a run holds, which are no wait then, or a commit nothing else reaches. Its removal ends over that either way, refused (13), and its request is
    /// refused as that code has it, no cause given, the dry run as the --apply, the record's failure said in heldUnread. Red where
    /// the dry run tells a caller to wait (RemovalStop.Beside), or ends as the record's failure has it over a copy held, which the
    /// --apply's removal meets first (DryRuns.Answer), or the --apply's request stands as a failure has it
    /// that did not end it (AgentService.HeldNowAsync).
    /// </summary>
    /// <param name="beside">What else stops it.</param>
    /// <param name="denied">Whether the disk will not give the record; else it does not read.</param>
    [Theory]
    [InlineData("files", false)]
    [InlineData("files", true)]
    [InlineData("a commit", false)]
    [InlineData("a commit", true)]
    [InlineData("a held worker", false)]
    [InlineData("a held worker", true)]
    [InlineData("a held leg copy", false)]
    [InlineData("a held leg copy", true)]
    public async Task DeletingOneOverAFailingRecordOfHolds_BesideWhatElseStopsIt_StandsAsItsExitCodeHasIt(string beside, bool denied)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, tree));

        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var leg = LegCopies.PathOf(tree, variant);
        var run = RunId.New();

        switch (beside)
        {
            case "a commit":
                await kit.GitAsync(tree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
                break;

            case "a held worker":
                var worker = MutationWorkers.PathOf(tree, variant, 1);
                await kit.Harness.LocalTransport.CreateRootAsync(worker, CopyMark.Complete, Token);
                new DirectoryClaims(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.Identity, MutationWorkers.Claims("check-mutations")).Claim(worker, run, LockForce.Unoffered);
                break;

            case "a held leg copy":
                await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
                break;
        }

        await using var held = beside == "a held leg copy" ? await HeldAsync(kit, leg, run) : null;

        var record = Path.GetFullPath(temp.Combine("state", "host-copy-locks.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "not the record");
        IFileSystem disk = beside == "files" ? new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(tree, "a.txt")) : kit.Harness.FileSystem;
        disk = denied ? new DeniesTheRecord(disk, record) : disk;
        var failing = new RunLock(disk, kit.Harness.Output, kit.Harness.Identity, () => record);
        var agents = kit.Harness.Agents(
            disk,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), failing, kit.Harness.FileSystem, kit.Harness.Platform),
            runLock: failing);

        foreach (var apply in new[] { false, true })
        {
            var answered = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply, discardUncommitted: false, Token);
            var facts = Assert.IsType<AgentVerbFacts>(answered.Facts);

            Assert.Equal((HarnessExit.Refused, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused), (answered.ExitCode, answered.Cause, facts.Standing));
            Assert.Equal(denied ? HarnessExit.FileFailed : HarnessExit.Refused, facts.Holders!.FirstFailed!.Failure.ExitCode);
            Assert.False(facts.Holders.FirstFailed.AtHold);
            Assert.Equal(beside.StartsWith("a held", StringComparison.Ordinal) ? 1 : 0, facts.Holders.Holders.Count);
            Assert.Equal((AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(tree)));
        }
    }

    /// <summary>
    /// The deletion of one whose name a host keeps another tree's copy under, the way to that tree one the disk will not walk (16),
    /// beside files another program holds or a copy held in its own tree: the removal ends over what is held, refused (13), and no
    /// wait beside the copy that cannot be told, the dry run as the --apply. Red where the dry run ends in the code of what cannot
    /// be told, which the --apply's removal never reaches (AgentService.RemovalStopAsync, RemovalStop.Beside).
    /// </summary>
    /// <param name="copy">Whether a run holds a leg copy; else another program holds a file.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingOneOverWhatIsHeld_BesideAHostsCopyTheDiskWillNotTell_EndsAsTheRemovalDoes(bool copy)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var leg = LegCopies.PathOf(tree, new VariantKey("x86_64", "gcc", "debug", null));
        var other = temp.Combine("unmounted", "o1", "a7");
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, other));

        if (copy)
        {
            await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
        }

        await using var held = copy ? await HeldAsync(kit, leg, RunId.New()) : null;
        IFileSystem disk = copy ? kit.Harness.FileSystem : new OpenElsewhere(kit.Harness.FileSystem, Path.Combine(tree, "a.txt"));
        var agents = kit.Harness.Agents(
            new WayFails(disk, other),
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        foreach (var apply in new[] { false, true })
        {
            var answered = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply, discardUncommitted: false, Token);

            Assert.Equal(
                (HarnessExit.Refused, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused),
                (answered.ExitCode, answered.Cause, Assert.IsType<AgentVerbFacts>(answered.Facts).Standing));
            Assert.Contains("the disk would not walk it", string.Join("\n", [answered.Message, .. answered.Details ?? []]), StringComparison.Ordinal);
            Assert.Equal((AgentStates.Live, true), (kit.Record("a7").State, Directory.Exists(tree)));
        }
    }

    /// <summary>A disk that will not walk the way to <paramref name="failing"/>, saying nothing of where it leads.</summary>
    private sealed class WayFails(IFileSystem inner, string failing) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => Walked(path) ?? base.ResolveLinks(path);

        public override string ResolveLinks(string path, Action<string, string> followed) => Walked(path) ?? base.ResolveLinks(path, followed);

        private string? Walked(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(failing), StringComparison.OrdinalIgnoreCase) ? throw new IOException("the disk would not walk it") : null;
    }

    /// <summary>A disk that will not give the record of holds at <paramref name="record"/> to read.</summary>
    private sealed class DeniesTheRecord(IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path)
            => string.Equals(Path.GetFullPath(path), record, StringComparison.OrdinalIgnoreCase)
                ? throw new IOException("the disk would not say")
                : base.KindOf(path);
    }

    /// <summary>
    /// A disk on which another program holds one file of a tree open, and on which the repository's lock file stops reading
    /// once what holds files there is first asked - as a removal asks it, past its checks of who holds the tree.
    /// </summary>
    private sealed class LockBreaksOnceFilesAreAsked(IFileSystem inner, string held, string lockFile) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the lock file was broken.</summary>
        public bool Broken { get; private set; }

        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        {
            if (!Broken)
            {
                Broken = true;
                File.WriteAllText(lockFile, "not the lock");
            }

            return [new HeldEntry(held, "The process cannot access the file because it is being used by another process.")];
        }
    }

    /// <summary>Agent <c>a7</c>, made to read or to work.</summary>
    private static async Task MadeAsync(OrchestrationKit kit, bool reads)
    {
        if (reads)
        {
            await kit.CreateReadingAgentAsync("a7");
        }
        else
        {
            await kit.CreateAgentAsync("a7");
        }
    }

    /// <summary>A run holding <paramref name="tree"/> on this machine, until it is let go.</summary>
    private static async Task<HeldLock> HeldAsync(OrchestrationKit kit, string tree, RunId run)
        => HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "local", Tree = tree, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
            Token));

    /// <summary>
    /// Deleting one whose tree was removed by hand while the record of host copies holds a copy kept under its name of
    /// another tree, at another place, that is still there - a repository copied whole, its record naming the old tree -
    /// marks it deleted, that copy left for the tree it is of: the dry run, as its removal reads whose a copy is
    /// (TreeKeys.Spared), says nothing is left of the tree and no copy on a host, never that it clears a copy its removal
    /// leaves; and the --apply says nothing was left, the copy still recorded. Red where the dry run counts every copy
    /// recorded under the name, whoever's tree it is of (AgentService.LeftAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOneWhoseGoneTreesNameKeepsAnotherTreesCopy_SaysNothingIsLeftOfIt_TheCopyLeftForThatTree()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var layout = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout;
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        kit.Harness.FileSystem.DeleteDirectory(tree);
        record.Claim(layout, new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, elsewhere.Path));
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(
            (HarnessExit.Success, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - finds its tree at '{tree}' gone with nothing left of it - no record of git's, no copy on a host - and marks it deleted; pass --apply to do it"),
            (dry.ExitCode, dry.Message));

        var deleted = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted agent 'a7' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history"),
            (deleted.ExitCode, deleted.Message));
        Assert.Contains("delete-worktree o1/a7: nothing of it was left - no directory, no record of git's, no copy on a host", deleted.Details ?? []);
        Assert.Equal(AgentStates.Deleted, kit.Record("a7").State);
        Assert.Equal([elsewhere.Path], record.Of(layout, name).Select(entry => entry.Tree));
    }

    /// <summary>
    /// Of two copies hosts keep under the name of one whose tree is gone, neither of which can be told - the first's own tree
    /// on a volume not mounted (13), the second's behind a way the system fails to walk (16) - each is said, the second past
    /// the first, and the deletion ends in the code its removal ends in over both, the file failure's (16), the dry run as the
    /// --apply, the agent live and both copies recorded. Red where the dry run's code is the first untold copy's
    /// (AgentService.RemovalStopAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOneWhoseHostCopiesCannotBeTold_EndsInTheCodeTheRemovalRanksFirst_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        var unmounted = temp.Combine("unmounted");
        var first = Path.Combine(unmounted, "o1", "a7");
        var second = temp.Combine("elsewhere");
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        kit.Harness.FileSystem.DeleteDirectory(tree);
        record.Claim(layout, new HostCopyEntry(name, "ssh alpha", copy, first));
        record.Claim(layout, new HostCopyEntry(name, "ssh beta", copy, second));
        var disk = new RunLockTests.WalkFails(kit.Harness.FileSystem, second);
        var agents = kit.Harness.Agents(
            disk,
            kit.Harness.AnchorRegistryService,
            hostCopies: new NoLockAsked(new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, disk, kit.Harness.Platform)));

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - finds its tree at '{tree}' gone and clears what is left of it and marks it deleted; pass --apply to do it{DryRuns.RemovalStopsFirst}"),
            (dry.ExitCode, dry.Message));
        Assert.Contains(
            $"its removal could not finish now: whether the worktree at '{first}', whose copy ssh alpha: {copy} is kept under its name, is gone cannot be told: '{unmounted}', which it was in, is not there either: a volume or a share it was on may not be mounted; "
                + $"whether the worktree at '{second}', whose copy ssh beta: {copy} is kept under its name, is gone cannot be told: {RunLockTests.WalkFails.Why.TrimEnd('.')}",
            dry.Details!);
        Assert.Equal(
            (HarnessExit.FileFailed, "Agent 'a7' of 'o1' is not deleted yet: delete-worktree did not finish: Worktree 'o1/a7' is gone already, and 2 of its copies on hosts are not yet dealt with: "
                + $"run 'dssharness delete-worktree o1/a7' once what keeps each is gone. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine("o1", "a7")} again."),
            (applied.ExitCode, applied.Message));
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
        Assert.Equal([first, second], record.Of(layout, name).Select(entry => entry.Tree));
    }

    /// <summary>
    /// A record of the copies hosts keep that the disk would not give as what is left of the tree is asked - read once already
    /// for the removal's locks - is said in the one sentence of such a record, the one heldUnread says
    /// (TreeHeld.HostCopiesUntold), never in words of its own. Red where what is left of the copies says it its own way
    /// (AgentService.HostCopiesLeft).
    /// </summary>
    [Fact]
    public async Task ARecordOfHostCopiesUnreadAsWhatIsLeftIsAsked_IsSaidInItsOneSentence()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;

        // Another tree's copy under its name, that tree there: nothing the removal takes, and the record read whole for its locks.
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, kit.Main));
        var agents = kit.Harness.Agents(
            new Held(kit.Harness.FileSystem, HostCopyRecord.PathOf(layout)),
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Single(
            dry.Details!,
            line => line.StartsWith("its removal could not finish now: which copies hosts keep of it cannot be told: ", StringComparison.Ordinal) && line.Contains(Held.Why, StringComparison.Ordinal));
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
    }

    /// <summary>
    /// A copy a host keeps under the agent's name whose own tree cannot be looked at - the volume its worktrees root was on not
    /// mounted - is never taken for the agent's to remove nor for another's to leave: the deletion is refused over it (13), its
    /// tree there or gone, the dry run as the --apply, the agent live and the copy still recorded. Red where a copy that cannot
    /// be told is passed over in silence (AgentService.HostCopiesLeft).
    /// </summary>
    /// <param name="there">Whether the agent's own tree is there.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingOneWhileACopysTreeCannotBeLookedAt_IsRefused_InTheDryRunAsInTheApply(bool there)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "a7").CopyName;
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        var unmounted = temp.Combine("unmounted");
        var entry = new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, Path.Combine(unmounted, "o1", "a7"));

        if (!there)
        {
            kit.Harness.FileSystem.DeleteDirectory(kit.Worktree("a7"));
        }

        record.Claim(layout, entry);
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (dry.ExitCode, applied.ExitCode));
        Assert.Contains(
            $"whether the worktree at '{entry.Tree}', whose copy ssh pi: {entry.Path} is kept under its name, is gone cannot be told: '{unmounted}', which it was in, is not there either: a volume or a share it was on may not be mounted",
            string.Join('\n', dry.Details!),
            StringComparison.Ordinal);
        Assert.StartsWith("Agent 'a7' of 'o1' is not deleted yet: delete-worktree did not finish: ", applied.Message, StringComparison.Ordinal);
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);
        Assert.Equal([entry.Tree], record.Of(layout, name).Select(copy => copy.Tree));
    }

    /// <summary>
    /// The real removal of host copies, its locks never asked: as where the way to a copy's tree walked as they were read, and
    /// fails as the copies are then dealt with.
    /// </summary>
    private sealed class NoLockAsked(HostCopyRemover inner) : IHostCopyRemover
    {
        public Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, HarnessConfig? treeConfig, RemovalRecords records, CancellationToken cancellationToken = default)
            => inner.RemoveAsync(context, worktree, tree, treeConfig, records, cancellationToken);

        public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records) => [];

        public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => inner.HostsHoldingGone(context);

        public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
            => inner.RemoveGoneAsync(context, host, measureOnly, cancellationToken);

        public Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default)
            => inner.RemoveGoneCopyAsync(context, copy, cancellationToken);

        public Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
            => inner.RemoveUnderAsync(context, directory, records, cancellationToken);
    }

    /// <summary>
    /// Deleting one of which nothing is left anywhere - a record an older tool wrote, naming no tree; one whose deletion was
    /// cut off after its tree, git's record of it and the commit it stood on went; or one whose tree, a repository of its
    /// own of which git keeps no record, was removed by hand, the commit it stood on then forgotten through delete-worktree
    /// - marks it deleted: delete-worktree
    /// finding nothing of the tree is no failure of the deletion, and its line says nothing was left, never a refusal of a
    /// worktree by that name; the dry run says nothing is left, never a clearing of git's record git does not hold. Red
    /// where every refusal of delete-worktree stops the deletion (AgentService.StoppedBy), or the line or the dry run says
    /// delete-worktree's own refusal, or delete-agent forgets nothing of a tree removed by hand through delete-worktree, the
    /// commit it stood on kept (AgentService.DeleteReadingAsync).
    /// </summary>
    [Theory]
    [InlineData("an older tool's record")]
    [InlineData("a deletion cut off")]
    [InlineData("a repository removed by hand")]
    public async Task DeletingOneOfWhichNothingIsLeft_MarksItDeleted_SayingNothingWasLeft(string left)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var tree = kit.Worktree("a7");

        if (left == "a repository removed by hand")
        {
            kit.Harness.FileSystem.DeleteDirectory(tree);
        }
        else
        {
            var removed = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a7", force: true, deleteEvidence: true, cancellationToken: Token);

            Assert.True(removed.Succeeded, removed.Outcome.Message);
        }

        if (left == "an older tool's record")
        {
            kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "a7", current => current with { Worktree = null, Tree = null, WorktreesRoot = null, Base = null });
        }

        var dry = await kit.DeleteAsync("a7", apply: false);

        Assert.Equal(
            (HarnessExit.Success, $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - finds its tree at '{tree}' gone with nothing left of it - no record of git's, no copy on a host - and marks it deleted; pass --apply to do it"),
            (dry.ExitCode, dry.Message));

        var deleted = await kit.DeleteAsync("a7", apply: true);

        Assert.Equal(
            (HarnessExit.Success, "deleted agent 'a7' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history"),
            (deleted.ExitCode, deleted.Message));
        Assert.Equal(
            [
                $"record {kit.Layout.AgentRecordFile("a7")}",
                NoSession,
                "delete-worktree o1/a7: nothing of it was left - no directory, no record of git's, no copy on a host",
                $"log {kit.Layout.LogFile("a7")}",
            ],
            deleted.Details);
        Assert.Equal(AgentStates.Deleted, kit.Record("a7").State);
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));
    }

    /// <summary>
    /// Asked for one document, deleting one answers delete-agent's own, whole: its request sound on the dry run as on the
    /// --apply - a request is null only where the command stopped before it weighed anything - nobody holding anything,
    /// and the same lines the text gives. The facts the answer carries say what the document says.
    /// </summary>
    [Fact]
    public async Task DeletingOne_AnswersItsOwnDocument_SoundOnTheDryRunAsOnTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var record = $"record {kit.Layout.AgentRecordFile("a7")}";
        var tree = kit.Worktree("a7");

        foreach (var apply in new[] { false, true })
        {
            var answered = await kit.Harness.AgentService.DeleteAsync(
                kit.Main, OrchestrationKit.Orchestrator, "a7", new FoldAllowances(), apply, discardUncommitted: false, Token, json: true);

            var lines = apply
                ? new JsonArray(record, NoSession, "delete-worktree o1/a7: removed worktree 'o1/a7'", $"  {tree}", $"log {kit.Layout.LogFile("a7")}")
                : new JsonArray(record, NoSession);
            var expected = new JsonObject
            {
                ["exitCode"] = HarnessExit.Success,
                ["summary"] = apply
                    ? "deleted agent 'a7' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history"
                    : $"dry run: deleting agent 'a7' of 'o1' folds nothing - it only reads - removes its tree at '{tree}' with whatever it wrote there, and marks it deleted; pass --apply to do it",
                ["applied"] = apply,
                ["request"] = "sound",
                ["heldNow"] = new JsonArray(),
                ["heldUnread"] = null,
                ["lines"] = lines,
                ["needs"] = new JsonArray(),
                ["refusals"] = new JsonArray(),
                ["folded"] = null,
                ["planned"] = null,
            };

            Assert.Equal(HarnessExit.Success, answered.ExitCode);
            Assert.True(
                JsonNode.DeepEquals(expected, JsonNode.Parse(Assert.Single(answered.Data))),
                $"{expected.ToJsonString()}{Environment.NewLine}{Assert.Single(answered.Data)}");
            Assert.Equal(RequestStanding.Sound, Assert.IsType<AgentVerbFacts>(answered.Facts).Standing);
        }
    }

    /// <summary>
    /// Its tree is a live agent's, as any agent's is: delete-worktree refuses it, naming delete-agent, which removes it with
    /// the agent, and changes nothing - the tree and the record as they were.
    /// </summary>
    [Fact]
    public async Task DeleteWorktree_RefusesItsTree_AsItRefusesAnyLiveAgentsWorktree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var before = File.ReadAllText(kit.Layout.AgentRecordFile("a7"));

        var refused = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a7", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'o1/a7' is the worktree of agent 'a7' of orchestrator 'o1', which is live, and is deleted with the agent: "
                + $"{OrchestrationReports.DeleteAgentLine("o1", "a7", string.Empty)} says what deleting it keeps and removes, and with --apply "
                + "deletes it, its evidence and transcripts kept. Nothing was deleted; --force deletes the worktree anyway, leaving the agent's record naming a "
                + "worktree that is gone.",
            refused.Outcome.Message);
        Assert.True(Directory.Exists(kit.Worktree("a7")));
        Assert.Equal(before, File.ReadAllText(kit.Layout.AgentRecordFile("a7")));
    }

    /// <summary>
    /// Its line names where its tree is and the commit it stands on, and the document gives <c>access</c> with its tree,
    /// a repository of its own - and it is not among the open agents, though its tree is there, while the node of an agent
    /// whose work is folded is what it always was, with no <c>access</c> of its own.
    /// </summary>
    [Fact]
    public async Task TheListing_NamesItsTree_AndLeavesItOutOfTheOpen()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 2);
        await kit.CreateAgentAsync("w1");
        await kit.CreateReadingAgentAsync("a7");
        var head = kit.Record("a7").Base!;

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: false, Token);

        Assert.Contains($"  a7  live, only reads, in its tree at '{kit.Worktree("a7")}', base {OrchestrationReports.Base(head)}", listed.Details!);
        Assert.Contains("o1  model model-a, 1 of at most 2 agent(s) open", listed.Details!);

        var json = await kit.Harness.OrchestratorService.ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: true, Token);
        var orchestrator = JsonNode.Parse(Assert.Single(json.Data!))!["orchestrators"]!.AsArray()[0]!;
        var agents = orchestrator["agents"]!.AsArray();

        Assert.Equal(["w1"], orchestrator["open"]!.AsArray().Select(node => (string?)node));
        Assert.Empty(orchestrator["worktreesWithoutAgent"]!.AsArray());

        var reader = agents.Single(node => (string?)node?["name"] == "a7")!;

        Assert.Equal("read", (string?)reader["access"]);
        Assert.Equal("o1/a7", (string?)reader["worktree"]);
        Assert.Equal(WorktreeListing.RepositoryKind, (string?)reader["kind"]);
        Assert.Equal(kit.Worktree("a7"), (string?)reader["path"]);
        Assert.True((bool?)reader["worktreeExists"]);
        Assert.Equal(head, (string?)reader["baseCommit"]);
        Assert.Null((string?)reader["session"]);

        var writer = agents.Single(node => (string?)node?["name"] == "w1")!;

        Assert.Null((string?)writer["access"]);
        Assert.Equal("o1/w1", (string?)writer["worktree"]);
    }

    /// <summary>
    /// A live one does not stand in the way of deleting its orchestrator: it holds nothing but records and its tree, which
    /// is removed as deleting the agent removes it - its scratch with it, nothing folded - keeps no evidence and no
    /// transcript - so nothing --delete-evidence guards - and goes with it, counted as what it is, beside the agents that
    /// were deleted, never as one of them.
    /// </summary>
    [Fact]
    public async Task ALiveOne_DoesNotStandInTheWayOfDeletingItsOrchestrator_ItsTreeRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateReadingAgentAsync("a8");
        Assert.True((await kit.DeleteAsync("a8", apply: true)).Succeeded);
        OrchestrationKit.Write(kit.Worktree("a7"), "made.txt", "the agent made this\n");

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Success, deleted.ExitCode);
        Assert.Equal("deleted orchestrator 'o1'", deleted.Message);
        Assert.Equal(
            [
                "delete-worktree o1/a7: removed worktree 'o1/a7'",
                $"  {kit.Worktree("a7")}",
                "  discarded 1 uncommitted change(s): made.txt",
                $"removed {kit.Layout.Directory}",
                "with the history of 1 deleted agent(s) and 1 agent(s) that only read, not deleted",
            ],
            deleted.Details);
        Assert.False(Directory.Exists(kit.Layout.Directory));
        Assert.False(Directory.Exists(kit.Worktree("a7")));
        Assert.False(File.Exists(Path.Combine(kit.Main, "made.txt")));
        Assert.Empty(await kit.Harness.WorktreeService.ListAsync(kit.Main, Token));
    }

    /// <summary>
    /// A copy a host keeps of the tree of one, left held by a sweep there as its orchestrator is deleted, is never left with no
    /// word of it: the tree goes and the deletion stops part way (21), naming the copy; run again, the tree gone and its record
    /// of it with it, the copy is asked about again and named again while it is held, and once it is let go it is removed and
    /// the deletion finishes. Red where the deletion run again takes its readers from the trees git still lists
    /// (OrchestrationRules.TreesBelow).
    /// </summary>
    [Fact]
    public async Task DeletingItsOrchestrator_OverACopyASweepOnItsHostHolds_NamesThatCopyEachTime_AndRemovesItOnceItIsFree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        var (tree, layout, name) = (kit.Worktree("a7"), new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        record.Claim(layout, new HostCopyEntry(name, "ssh pi", copy, tree));
        WorkerLeft[] held = [new(copy + "/.m/w1", "a sweep still running holds it: run r1", WorkerLeftAs.Held)];
        var (copies, gone) = Reaching(kit, _ => new WorkersRemoval([], held));
        var service = OrchestratorsOver(kit, copies);

        foreach (var time in new[] { "first", "again" })
        {
            var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

            Assert.True(stopped.ExitCode == HarnessExit.Incomplete, $"{time}: {OrchestrationKit.Describe(stopped)}");
            Assert.StartsWith($"Orchestrator 'o1' is not deleted yet: the tree of its agent 'a7', which only reads, is gone from '{tree}', and what else is kept of it did not all go - ", stopped.Message, StringComparison.Ordinal);
            Assert.Contains(stopped.Details!, line => line.StartsWith($"  ssh pi: its copy at '{copy}' stays, and is still recorded: ", StringComparison.Ordinal));
            Assert.False(Directory.Exists(tree));
            Assert.Single(record.Of(layout, name));
        }

        Assert.Empty(gone);
        held = [];

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal("delete-worktree o1/a7: Worktree 'o1/a7' is gone already; each copy of it left on a host is dealt with.", deleted.Details![0]);
        Assert.Equal([copy], gone);
        Assert.Empty(record.Of(layout, name));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// What stops the deletion of the tree of one of them - a copy a sweep holds on its host, or a host that is away - keeps no
    /// other's: the deletion of their orchestrator goes over each, the second removed and said beside the first's lines, and ends
    /// once, part way (21), the orchestrator kept; run again it names the first alone, nothing left of the second, and once the
    /// first goes it finishes. Red where the first that stops ends the deletion before the others are asked
    /// (OrchestratorService.Removed).
    /// </summary>
    /// <param name="away">Whether the host of the first's copy is away; else a sweep there holds it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingTheirOrchestrator_GoesOverEachOfThem_WhateverStoppedAnother(bool away)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateReadingAgentAsync("a8");
        var (layout, name) = (new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, kit.Worktree("a7")));
        WorkerLeft[] held = away ? [] : [new(copy + "/.m/w1", "a sweep still running holds it: run r1", WorkerLeftAs.Held)];
        var reason = away ? "it does not answer" : null;
        var (copies, gone) = Reaching(kit, _ => new WorkersRemoval([], held), reason: () => reason);
        var service = OrchestratorsOver(kit, copies);

        foreach (var first in new[] { true, false })
        {
            var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

            Assert.True(stopped.ExitCode == HarnessExit.Incomplete, OrchestrationKit.Describe(stopped));
            Assert.StartsWith($"Orchestrator 'o1' is not deleted yet: the tree of its agent 'a7', which only reads, is gone from '{kit.Worktree("a7")}', and what else is kept of it did not all go - ", stopped.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("'a8'", stopped.Message, StringComparison.Ordinal);
            Assert.Contains(stopped.Details!, line => line.StartsWith($"  ssh pi: its copy at '{copy}' stays, and is still recorded: {reason ?? "a "}", StringComparison.Ordinal));
            Assert.Equal(first ? ["delete-worktree o1/a8: removed worktree 'o1/a8'"] : Array.Empty<string>(), stopped.Details!.Where(line => line.StartsWith("delete-worktree o1/a8: ", StringComparison.Ordinal)));
            Assert.Equal((false, false, true), (Directory.Exists(kit.Worktree("a7")), Directory.Exists(kit.Worktree("a8")), File.Exists(kit.Layout.RecordFile)));
        }

        (held, reason) = ([], null);

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal([copy], gone);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A place the walk cannot see past that the removal of the tree of one of them raises, the mark of their orchestrator's
    /// deletion down and the tree before it gone, ends that deletion part way and never as it was raised: refused naming the
    /// place (13), carried on, what went said beside it, the trees after it removed all the same, and how to finish it - which
    /// run again it does. Beside a tree left for a host that is away it is the place that ends it, the other named; the tree whose
    /// removal raised is looked at, and said to be still there as it is. Red where what a tree's removal raises escapes the
    /// deletion (OrchestratorService.Removed), the first stop met decides, or a tree whose removal raised is not looked at.
    /// </summary>
    [Fact]
    public async Task DeletingTheirOrchestrator_WhereOnesSlotCannotBeTold_SaysWhatWent_AndEndsPartWayOnThatPlace()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });

        foreach (var agent in new[] { "a7", "a8", "a9" })
        {
            await kit.CreateReadingAgentAsync(agent);
        }

        var (layout, name) = (new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "a7").CopyName);
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, kit.Worktree("a7")));
        string? reason = "it does not answer";
        var (copies, _) = Reaching(kit, _ => WorkersRemoval.None, reason: () => reason);
        var disk = new UntoldOn(kit.Harness.FileSystem, nameof(IFileSystem.EnumerateDirectories), Path.Combine(kit.Worktree("a8"), HarnessLayout.MutationsDirectoryName));

        var stopped = await OrchestratorsOver(kit, copies, disk).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);
        var refusal = KnownCauses.Refusal(Assert.Single(disk.Raised)).Message;

        Assert.Equal((HarnessExit.Refused, disk.Raised[0]), (stopped.ExitCode, stopped.Untold));
        Assert.Equal(
            $"Orchestrator 'o1' is not deleted yet: the tree of its agent 'a8', which only reads, is still at '{kit.Worktree("a8")}' - {refusal} "
                + $"The removal of the tree of 'a7' did not finish either, as the lines beneath say. Its record is kept, the mark beside it ({OrchestratorLayout.DeletionMarkFileName}) saying it is being deleted, so "
                + "'dssharness delete-orchestrator o1' run again once that is dealt with finishes it.",
            stopped.Message);
        Assert.Contains($"delete-worktree o1/a8: {refusal}", stopped.Details!);
        Assert.Contains("delete-worktree o1/a9: removed worktree 'o1/a9'", stopped.Details!);
        Assert.Equal([false, true, false], new[] { "a7", "a8", "a9" }.Select(agent => Directory.Exists(kit.Worktree(agent))));

        reason = null;
        var finished = await OrchestratorsOver(kit, copies).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
        Assert.Equal((false, false), (Directory.Exists(kit.Worktree("a8")), Directory.Exists(kit.Layout.Directory)));
    }

    /// <summary>
    /// Where the record of the copies hosts keep does not read, which of them are of the tree of one cannot be told, so deleting
    /// its orchestrator stops before anything goes, as deleting the agent does - refused (13) over one that does not read as one, a
    /// file failure (16) over one the disk would not give: the first deletion before its mark, the run
    /// left standing, and the one run again over the mark saying so, the tree there each time. Red where the deletion removes
    /// the tree before that record is read, or ends in one code whatever was met (OrchestratorService.DeleteAsync's CopiesUnread).
    /// </summary>
    /// <param name="begun">Whether a deletion had put its mark down and stopped.</param>
    /// <param name="given">Whether the disk gives the record, which then does not read.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task DeletingItsOrchestrator_WhileTheRecordOfHostCopiesDoesNotRead_RemovesNothing(bool begun, bool given)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var damaged = HostCopyRecord.PathOf(new HarnessLayout(kit.Main, kit.Main));
        var (copies, _) = Reaching(kit, _ => WorkersRemoval.None, disk: given ? null : new Held(kit.Harness.FileSystem, damaged));

        if (begun)
        {
            kit.Harness.OrchestrationStore.MarkDeleting(kit.Layout, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(damaged)!);
        await File.WriteAllTextAsync(damaged, "{ not a record", Token);

        var stopped = await OrchestratorsOver(kit, copies).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(given ? HarnessExit.Refused : HarnessExit.FileFailed, stopped.ExitCode);
        Assert.StartsWith(
            $"Orchestrator 'o1' {(begun ? "is not deleted yet" : "was not deleted")}: which copies hosts keep of the tree of its agent 'a7', which only reads, cannot be told - ",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(begun ? " Its record is kept, so 'dssharness delete-orchestrator o1' run again finishes it." : " Nothing was changed.", stopped.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(kit.Worktree("a7")));
        Assert.Equal(begun ? 1 : 0, Directory.GetFiles(kit.Layout.Directory, OrchestratorLayout.DeletionMarkFileName, SearchOption.AllDirectories).Length);
    }

    /// <summary>
    /// Deleting its orchestrator says the removal of the tree of one that was there, and nothing of one of which nothing was
    /// left anywhere: nothing of that one was removed. Red where each reader's removal is said whatever it found
    /// (OrchestratorService.Removed).
    /// </summary>
    [Fact]
    public async Task DeletingTheirOrchestrator_SaysWhatWasRemovedOfEach_AndNothingOfOneOfWhichNothingWasLeft()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateReadingAgentAsync("a8");
        kit.Harness.FileSystem.DeleteDirectory(kit.Worktree("a7"));

        var deleted = await OrchestratorsOver(kit, kit.Harness.HostCopies).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(
            [
                "delete-worktree o1/a8: removed worktree 'o1/a8'",
                $"  {kit.Worktree("a8")}",
                $"removed {kit.Layout.Directory}",
                "with the history of 2 agent(s) that only read, not deleted",
            ],
            deleted.Details);
    }

    /// <summary>
    /// A ref git would not remove - the one that keeps the commit of the tree of one alive - leaves its deletion unfinished, in
    /// the code of git not answering (16), nothing of the deletion written before it, the ref named and the agent live, as the deletion of one
    /// that works ends; run again once it can go, it finishes. Red where the refs delete-worktree could not have git remove are
    /// warned of and no more (AgentService.DeleteReadingAsync).
    /// </summary>
    [Fact]
    public async Task DeletingOneOverARefGitWouldNotRemove_IsUnfinished_NamingIt_AndFinishesOnceItCanGo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        var (kept, held) = (WorktreeKeepalive.BaseRef("o1/a7"), LockOfItsRef(kit, "a7"));
        File.WriteAllText(held, string.Empty);

        var stopped = await kit.DeleteAsync("a7", apply: true);

        Assert.Equal((HarnessExit.FileFailed, AgentStates.Live, false), (stopped.ExitCode, kit.Record("a7").State, Directory.Exists(kit.Worktree("a7"))));
        Assert.StartsWith($"Agent 'a7' of 'o1' is not deleted yet: the main checkout still keeps the commit it stood on alive at '{kept}', which could not be removed: ", stopped.Message, StringComparison.Ordinal);

        File.Delete(held);

        Assert.True((await kit.DeleteAsync("a7", apply: true)).Succeeded);
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, kept, Token));
    }

    /// <summary>
    /// The record of the copies hosts keep is read again once it was written since: a copy another command records of the tree
    /// of one, while the host of the copy of the one before is asked, is removed with that tree and forgotten, never left
    /// recorded with the orchestrator's records gone. Red where a deletion answers it as it was read first whatever was written
    /// (RemovalRecords.CopiesOf).
    /// </summary>
    [Fact]
    public async Task DeletingTheirOrchestrator_TakesACopyRecordedOfOneWhileAnothersHostWasAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateReadingAgentAsync("a8");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        record.Claim(layout, Of("a7"));
        var asked = 0;
        var (copies, gone) = Reaching(
            kit,
            _ => WorkersRemoval.None,
            reason: () =>
            {
                if (asked++ == 0)
                {
                    record.Claim(layout, Of("a8"));
                }

                return null;
            });

        var deleted = await OrchestratorsOver(kit, copies).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal([Of("a7").Path, Of("a8").Path], gone);
        Assert.Empty(record.All(layout));

        HostCopyEntry Of(string agent)
        {
            var name = WorktreeAddress.Nested("o1", agent).CopyName;

            return new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, kit.Worktree(agent));
        }
    }

    /// <summary>
    /// Each ref git would not remove - the one that keeps the commit of the tree of one of them alive - leaves the deletion of
    /// their orchestrator unfinished (21), its record and mark kept, the tree said to be gone and never to stand, and each ref
    /// named on a line of its own tree's, whichever of them the summary says; run again while they are held each is named again,
    /// though nothing else of either tree is left; and once they can go the deletion finishes. Red where the refs a removal
    /// answers never reach how the deletion ends, or where what is left of a tree the summary does not say is on no line
    /// (OrchestratorService.Removed).
    /// </summary>
    [Fact]
    public async Task DeletingTheirOrchestrator_OverRefsGitWouldNotRemove_NamesEachEachTime_AndFinishesOnceTheyCanGo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        string[] agents = ["a7", "a8"];

        foreach (var agent in agents)
        {
            await kit.CreateReadingAgentAsync(agent);
            File.WriteAllText(LockOfItsRef(kit, agent), string.Empty);
        }

        foreach (var time in new[] { "first", "again" })
        {
            var stopped = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

            Assert.True(stopped.ExitCode == HarnessExit.Incomplete, $"{time}: {OrchestrationKit.Describe(stopped)}");
            Assert.StartsWith(
                $"Orchestrator 'o1' is not deleted yet: the tree of its agent 'a7', which only reads, is gone from '{kit.Worktree("a7")}', and what else is kept of it did not all go - {Kept("a7")}",
                stopped.Message,
                StringComparison.Ordinal);
            Assert.Contains(" The removal of the tree of 'a8' did not finish either, as the lines beneath say. Its record is kept, the mark beside it ", stopped.Message, StringComparison.Ordinal);
            Assert.All(agents, agent => Assert.Single(stopped.Details!, line => line.StartsWith($"delete-worktree o1/{agent}: {Kept(agent)}", StringComparison.Ordinal)));
            Assert.Equal(time == "first" ? agents : [], agents.Where(agent => stopped.Details!.Contains($"delete-worktree o1/{agent}: removed worktree 'o1/{agent}'")));
            Assert.Equal(OrchestrationReports.BeingDeleted("o1"), kit.Harness.OrchestrationStore.Gone(kit.Layout));
            Assert.True(File.Exists(kit.Layout.RecordFile));
            Assert.All(agents, agent => Assert.False(Directory.Exists(kit.Worktree(agent))));
        }

        Assert.All(agents, agent => File.Delete(LockOfItsRef(kit, agent)));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a7"), Token));
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, WorktreeKeepalive.BaseRef("o1/a8"), Token));
        Assert.False(Directory.Exists(kit.Layout.Directory));

        static string Kept(string agent) => $"the main checkout still keeps the commit it stood on alive at '{WorktreeKeepalive.BaseRef($"o1/{agent}")}', which could not be removed: ";
    }

    /// <summary>
    /// A ref git would not remove is named whatever else of a tree stopped the deletion of its orchestrator: the one of a tree
    /// whose copy on a host that is away is kept too, and the one of another tree beside it. Red where the summary's words of the
    /// removal that did not finish are all that is said of that tree (OrchestratorService.Removed).
    /// </summary>
    /// <param name="others">Whether the ref held is another tree's than the one the host is away for.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingTheirOrchestrator_OverARefBesideACopyOnAHostThatIsAway_NamesBoth(bool others)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateReadingAgentAsync("a8");
        var (name, held) = (WorktreeAddress.Nested("o1", "a7").CopyName, others ? "a8" : "a7");
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", copy, kit.Worktree("a7")));
        File.WriteAllText(LockOfItsRef(kit, held), string.Empty);
        string? reason = "it does not answer";
        var (copies, gone) = Reaching(kit, _ => WorkersRemoval.None, reason: () => reason);
        var service = OrchestratorsOver(kit, copies);

        foreach (var time in new[] { "first", "again" })
        {
            var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

            Assert.True(stopped.ExitCode == HarnessExit.Incomplete, $"{time}: {OrchestrationKit.Describe(stopped)}");
            Assert.Contains($"  ssh pi: its copy at '{copy}' stays, and is still recorded: it does not answer", stopped.Details!);
            Assert.Single(
                stopped.Details!,
                line => line.StartsWith($"delete-worktree o1/{held}: the main checkout still keeps the commit it stood on alive at '{WorktreeKeepalive.BaseRef($"o1/{held}")}', which could not be removed: ", StringComparison.Ordinal));
            Assert.Equal(others, stopped.Message.Contains("The removal of the tree of 'a8' did not finish either", StringComparison.Ordinal));
        }

        reason = null;
        File.Delete(LockOfItsRef(kit, held));

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal([copy], gone);
    }

    /// <summary>The lock beside the ref that keeps the commit of the tree of <paramref name="agent"/> alive, over which git removes no such ref.</summary>
    private static string LockOfItsRef(OrchestrationKit kit, string agent)
        => Path.Combine(kit.Main, ".git", WorktreeKeepalive.BaseRef($"o1/{agent}").Replace('/', Path.DirectorySeparatorChar) + ".lock");

    /// <summary>
    /// The deletion of an orchestrator over trees of which no copy is recorded, the record standing for another's, reads that
    /// record of the copies hosts keep once, and each of git's records of its worktrees
    /// once, for all its readers whose trees are gone, however many: before anything goes, and for each one's removal, the same
    /// reading asked by its name and by its path - so twice the readers read nothing more. Red where each reader's removal, or the
    /// look before any goes, reads either for itself (RemovalRecords).
    /// </summary>
    /// <param name="readers">How many agents that only read it has.</param>
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public async Task DeletingTheirOrchestrator_ReadsTheCopiesAndGitsRecordsOnce_HoweverManyTheyAre(int readers)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, hosts: new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        var other = temp.Combine("other");
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", other);
        var recorded = Path.Combine((await kit.Harness.GitClient.GetLocationAsync(other, Token))!.GitDirectory, "gitdir");
        var layout = new HarnessLayout(kit.Main, kit.Main);

        // Another worktree's copy, so the record stands and none of the readers' removals writes it.
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry("other", "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + "other", other));

        foreach (var agent in Enumerable.Range(1, readers).Select(number => $"a{number}"))
        {
            await kit.CreateReadingAgentAsync(agent);
            kit.Harness.FileSystem.DeleteDirectory(kit.Worktree(agent));
        }

        var disk = new OpeningsCounted(kit.Harness.FileSystem);
        var (copies, gone) = Reaching(kit, _ => WorkersRemoval.None, disk: disk);

        var deleted = await OrchestratorsOver(kit, copies, disk).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Empty(gone);
        Assert.Equal((1, 1), (disk.Of(HostCopyRecord.PathOf(layout)), disk.Of(recorded)));
    }

    /// <summary>The real file system, which counts how often each file is opened to be read.</summary>
    private sealed class OpeningsCounted(IFileSystem inner) : OpeningFileSystem(inner)
    {
        private readonly List<string> _opened = [];

        /// <summary>How often the file at <paramref name="path"/> was opened.</summary>
        public int Of(string path) => _opened.Count(opened => PathContainment.AreSame(opened, path, StringComparison.OrdinalIgnoreCase));

        protected override void Opening(string path) => _opened.Add(path);
    }

    /// <summary>
    /// The removal of copies on hosts that answer: each copy's workers as <paramref name="workers"/> says at that moment, given
    /// whether they are only measured, its marker read, and the copy gone once asked to go - or <paramref name="kept"/> raised in
    /// its place; each host away while <paramref name="reason"/> gives one; their record read over <paramref name="disk"/> where
    /// one is given.
    /// </summary>
    private static (HostCopyRemover Copies, List<string> Gone) Reaching(OrchestrationKit kit, Func<bool, WorkersRemoval> workers, HarnessException? kept = null, Func<string?>? reason = null, IFileSystem? disk = null)
    {
        var gone = new List<string>();
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        transport.RemoveWorkersAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(workers(call.ArgAt<bool>(1))));
        transport.ReadMarkerAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new CopyMarkerRead(CopyOrigin.Made)));
        transport.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (kept is not null)
            {
                throw kept;
            }

            gone.Add(call.Arg<string>());
            return Task.FromResult(new CopyRemoved(CopyRemoval.Removed));
        });
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        var answering = new RecordingInspector(host => new HostReport { Host = host, Reason = reason?.Invoke(), Os = "linux", Processor = "x86_64", Session = new HostSession(new HostConnection { Host = host }, "dssharness") });

        return (new HostCopyRemover(answering, transports, kit.Harness.RunLock, disk ?? kit.Harness.FileSystem, kit.Harness.Platform), gone);
    }

    /// <summary>The orchestrators' service of <paramref name="kit"/>, whose worktrees, over <paramref name="disk"/> where one is given, and their copies on hosts go through <paramref name="copies"/>.</summary>
    private static OrchestratorService OrchestratorsOver(OrchestrationKit kit, IHostCopyRemover copies, IFileSystem? disk = null)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.GitClient,
            kit.Harness.FileSystem,
            kit.Harness.Platform,
            kit.Harness.Output,
            kit.Harness.Worktrees(disk ?? kit.Harness.FileSystem, hostCopies: copies),
            copies,
            kit.Harness.OrchestrationStore,
            kit.Harness.OrchestrationLog,
            kit.Harness.ChildSessions,
            kit.Harness.Identity,
            TimeProvider.System);

    /// <summary>
    /// What the steps that ran as an agent and its sessions left in its directory is kept as its evidence and transcripts
    /// are - a step's stored stream is its transcript - whatever its kind and state: deleting its orchestrator without
    /// --delete-evidence is refused, naming each agent that keeps any and changing nothing - the reader's tree still there
    /// - and with it they go, counted.
    /// </summary>
    [Fact]
    public async Task ItsStepsAndSessions_AreKeptUntilDeleteEvidence_LiveOrDeleted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a7");
        await kit.CreateReadingAgentAsync("a8");
        Assert.True((await kit.DeleteAsync("a8", apply: true)).Succeeded);
        var step = Path.Combine(kit.Layout.AgentStepDirectory("a7", "s1"), "stream.jsonl");
        var session = Path.Combine(kit.Layout.AgentSessionDirectory("a8", "c1"), "conversation.json");
        OrchestrationKit.Write(kit.Layout.AgentStepDirectory("a7", "s1"), "stream.jsonl", "{}\n");
        OrchestrationKit.Write(kit.Layout.AgentSessionDirectory("a8", "c1"), "conversation.json", "{}\n");

        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "Orchestrator 'o1' was not deleted, because it keeps 0 evidence file(s), 0 transcript file(s), 1 step file(s) and 1 session "
                + "file(s) of its agents 'a7', 'a8'. Copy out what you need, or pass --delete-evidence to delete them with it. Nothing was changed.",
            refused.Message);
        Assert.True(File.Exists(step));
        Assert.True(File.Exists(session));
        Assert.True(Directory.Exists(kit.Worktree("a7")));
        Assert.Equal(AgentStates.Live, kit.Record("a7").State);

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Success, deleted.ExitCode);
        Assert.Equal(
            [
                "delete-worktree o1/a7: removed worktree 'o1/a7'",
                $"  {kit.Worktree("a7")}",
                $"removed {kit.Layout.Directory}",
                "with the history of 1 deleted agent(s) and 1 agent(s) that only read, not deleted",
                "and 0 evidence file(s), 0 transcript file(s), 1 step file(s) and 1 session file(s) of its agents 'a7', 'a8'",
            ],
            deleted.Details);
        Assert.False(Directory.Exists(kit.Layout.Directory));
        Assert.False(Directory.Exists(kit.Worktree("a7")));
    }

    /// <summary>
    /// Where the steps of a run and of an agent are, and a step's handoff: named here and nowhere else, for the
    /// readers that come with the contracts and the definition read.
    /// </summary>
    [Fact]
    public void TheLayoutNamesWhereStepsAndSessionsAndHandoffsAre()
    {
        using var temp = new TempDirectory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");

        Assert.Equal(Path.Combine(layout.Directory, "steps"), layout.StepsDirectory);
        Assert.Equal(Path.Combine(layout.StepsDirectory, "_e8bc163c82eee18733288c7d4ac636db"), layout.StepDirectory("s1"));
        Assert.Equal(Path.Combine(layout.AgentDirectory("a7"), "steps"), layout.AgentStepsDirectory("a7"));
        Assert.Equal(Path.Combine(layout.AgentStepsDirectory("a7"), "_e8bc163c82eee18733288c7d4ac636db"), layout.AgentStepDirectory("a7", "s1"));
        Assert.Equal(Path.Combine(layout.AgentDirectory("a7"), "sessions"), layout.AgentSessionsDirectory("a7"));
        Assert.Equal(Path.Combine(layout.AgentSessionsDirectory("a7"), "conv1"), layout.AgentSessionDirectory("a7", "conv1"));
        Assert.Equal(Path.Combine(layout.AgentStepDirectory("a7", "s1"), "handoff.md"), layout.HandoffFile("a7", "s1"));
    }

    /// <summary>
    /// The option reaches the service through the command line: one run of the tool makes the engine's kind, its tree
    /// with it; the retired one, given alone or beside the new one, is a usage error naming what took its place, nothing
    /// made.
    /// </summary>
    [Fact]
    public async Task TheCommandMakesOne_ThroughTheCommandLine_AndRefusesTheRetiredOption()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var created = await CliRunner.RunAsync(
            ["create-agent", OrchestrationKit.Orchestrator, "a7", "--model", "model-b", "--reads-only"],
            Token,
            workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Success, created.ExitCode);
        Assert.Equal(AgentRecord.AccessRead, kit.Record("a7").Access);
        Assert.True(Directory.Exists(kit.Worktree("a7")));
        Assert.True(Directory.Exists(kit.Layout.WorkDirectory("a7")));
    }

    /// <summary>
    /// The option's help is the line the engine's design gives it: whose it is - the engine's, of no use typed by hand -
    /// what it makes, and what is never done to it. The session's says it is not given beside it.
    /// </summary>
    [Fact]
    public async Task TheCommandsHelp_SaysTheOptionIsTheEngines()
    {
        var help = await CliRunner.RunAsync(["create-agent", "--help"], Token);
        var text = Prose.Words(help.StandardOutput);

        Assert.Equal(HarnessExit.Success, help.ExitCode);
        Assert.Contains(
            "--reads-only Used by the orchestrator engine for a step that only reads; of no use typed by hand. Makes an agent that only reads: "
                + "its tree, made as every agent's is, at the main checkout's HEAD and brought there again - or to the commit its step names - as each of its steps starts, whatever it "
                + "wrote there discarded. Nothing of it is seeded, refreshed, rebased or folded.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("Run again, it records only this. Not with --reads-only: that agent records none.", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent made while the tree of one that only reads is taken away is made. The engine deletes such an agent once its
    /// work is over apart from the run's own thread, so the run's next step - the shipped flow's notes, after the rounds'
    /// last reader - makes its agent while that tree goes, and the making counts the orchestrator's open agents over every
    /// tree below it, asking git in each. The tree taken away as git is asked what it borrows is no tree, whether git could
    /// not be started in it or started and could not read it - its mark is read by the tool itself, and one taken away
    /// before is none: the making goes on, never failed by the deletion.
    /// </summary>
    /// <param name="asked">The command the tree is taken away at.</param>
    /// <param name="started">Whether git had started in it when it went.</param>
    [Theory]
    [InlineData("count-objects", false)]
    [InlineData("count-objects", true)]
    public async Task AnAgentMadeWhileAReadersTreeIsTakenAway_IsMade(string asked, bool started)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a1");
        var taken = kit.Worktree("a1");
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            InterceptingGitClient.TakingAway(kit.Harness.GitClient, kit.Harness.FileSystem, taken, asked, started));

        var created = await agents.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "a2", "model-b", empty: false, session: null, Token);

        Assert.True(created.Succeeded, OrchestrationKit.Describe(created));
        Assert.False(Directory.Exists(taken));
        Assert.True(Directory.Exists(Path.Combine(kit.Worktree("a2"), ".git")));
        Assert.Equal(AgentStates.Live, kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "a2")!.State);
    }

    /// <summary>Every file a tree holds but git's own, relative to it with forward separators, in ordinal order.</summary>
    private static IReadOnlyList<string> TreeFiles(string tree)
        => [.. Directory.EnumerateFiles(tree, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(tree, file).Replace('\\', '/'))
            .Where(file => !file.StartsWith(".git/", StringComparison.Ordinal) && file != ".git")
            .Order(StringComparer.Ordinal)];
}
