using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// What an agent command answers where giving back the locks it worked under leaves a claim
/// (<see cref="RunLockHandle.WhileHeldAsync(IReadOnlyList{RunLockHandle}, Func{Task{CommandOutcome}})"/>): its own answer - its
/// lines, its facts, its records and its own failure's code - and the claim said beside it, which ends it 16 only where it
/// had succeeded.
/// </summary>
public sealed class ClaimLeftAnswerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A fold that wrote the main tree and whose locks then left a claim answers as the fold it is: what it wrote, its
    /// facts, its log line - in 16, the claim said after its own words - in text and as a document alike. Red where the claim
    /// is raised over the answer: the tree was written, and no line, no log and no facts said so.
    /// </summary>
    /// <param name="json">Whether it is asked for as a document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFoldThatWrote_WhoseLocksLeaveAClaim_AnswersWhatItWrote_TheClaimBesideIt(bool json)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var lines = LogLines(kit, "ag");

        // Its first claim is its take's, of both trees at once, and the next its give-back's.
        var folded = await Agents(kit, leavesFrom: 2).FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token, json);

        var said = "folded agent 'ag' of 'o1': wrote 1 path(s) into the main tree, removed 0 and applied 0 row(s); its worktree is kept, and what the fold wrote is "
            + $"recorded as shared, so a fold after a review weighs the agent's change of it. Then, met beside it: {Left(kit)}";

        Assert.Equal("one\nagent edit\n", OrchestrationKit.Read(kit.Main, "a.txt"));
        Assert.Equal((HarnessExit.FileFailed, said), (folded.ExitCode, folded.Message));
        var facts = Assert.IsType<AgentVerbFacts>(folded.Facts);
        Assert.Equal((HarnessExit.FileFailed, said, true), (facts.ExitCode, facts.Summary, facts.Applied));
        Assert.NotNull(facts.Folded);
        Assert.Equal((AgentService.FoldCommand, nameof(HarnessExit.FileFailed)), Assert.Single(LogLines(kit, "ag").Skip(lines.Count)));

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(folded.Data));

            Assert.Equal(
                (HarnessExit.FileFailed, said),
                (document.RootElement.GetProperty("exitCode").GetInt32(), document.RootElement.GetProperty("summary").GetString()));
            Assert.NotEqual(JsonValueKind.Null, document.RootElement.GetProperty("folded").ValueKind);
        }
        else
        {
            Assert.Contains("  a.txt   (not handed to it, nor folded before)", folded.Details!);
            Assert.Contains($"log {kit.Layout.LogFile("ag")}", folded.Details!);
        }

        Assert.Empty(kit.Harness.RunLock.Read(new HarnessLayout(kit.Main, kit.Main)));
    }

    /// <summary>
    /// A fold refused by a run in its agent's worktree gives back the main tree it did take, and a claim that leaves is said
    /// beside the refusal: still refused (13) for the run in its way, which a caller waits out, in text and as a document
    /// alike. Red where what was taken is given back before the refusal is made: the claim ended the command 16, and nobody
    /// was told which run held the worktree.
    /// </summary>
    /// <param name="json">Whether it is asked for as a document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFoldRefusedByARun_WhoseGiveBackLeavesAClaim_IsStillRefusedNamingTheRun_TheClaimBesideIt(bool json)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var attempt = await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "local", Tree = worktree, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);

        var plain = await kit.FoldAsync("ag", apply: true);
        var refused = await Agents(kit, leavesFrom: 2).FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token, json);

        Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld), (plain.ExitCode, plain.Cause));
        Assert.Equal((HarnessExit.Refused, $"{plain.Message} Then, met beside it: {Left(kit)}", OutcomeCause.LockHeld), (refused.ExitCode, refused.Message, refused.Cause));
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(refused.Data));

            Assert.Equal(
                (HarnessExit.Refused, refused.Message),
                (document.RootElement.GetProperty("exitCode").GetInt32(), document.RootElement.GetProperty("summary").GetString()));
        }

        // The main tree was given back, and the run in the way holds its worktree still.
        Assert.Equal("test", Assert.Single(kit.Harness.RunLock.Read(layout)).Holder.Command);
        RunLockHandle.ReleaseTogether([attempt.Handle!]);
    }

    /// <summary>
    /// A fold refused by a run in its agent's worktree, whose take of its trees leaves the claim it was decided under, is
    /// still refused (13) for the run in its way, which a caller waits out, the claim said beside it and the main tree it did
    /// take given back - in text and as a document alike. The claim is said gone, not left: giving the main tree back removed
    /// it. Red where it is said as it stood before that (MachineWideFile.Said), or where what is met once the lock file is let go is raised over a
    /// take a run refused (RunLock.Take): the command ended 16 for the claim alone, and nobody was told which run held the
    /// worktree.
    /// </summary>
    /// <param name="json">Whether it is asked for as a document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFoldRefusedByARun_WhoseTakeLeavesItsClaim_IsStillRefusedNamingTheRun_TheClaimBesideIt(bool json)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var attempt = await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "local", Tree = worktree, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);

        // The take's own claim alone stays; what it took is given back under the next, which goes.
        var claims = 0;
        var files = new SystemsClaimTests.Unremoved(kit.Harness.FileSystem) { Leaves = () => ++claims == 1 };

        var plain = await kit.FoldAsync("ag", apply: true);
        var refused = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService)
            .FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token, json);

        Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld), (plain.ExitCode, plain.Cause));
        Assert.Equal(
            (HarnessExit.Refused, $"{plain.Message} Then, met beside it: {SystemsClaimTests.GoneSinceSaid(layout.LockFile)}", OutcomeCause.LockHeld),
            (refused.ExitCode, refused.Message, refused.Cause));
        Assert.False(File.Exists(SystemsClaim.Of(layout.LockFile)), "the give-back removed the claim its take left");

        // The same run named alike: every member of what each read, its lists by what they hold.
        var (asked, met) = (Assert.IsType<AgentVerbFacts>(plain.Facts).Holders!, Assert.IsType<AgentVerbFacts>(refused.Facts).Holders!);

        Assert.Equal(Assert.Single(asked.Holders).Entry, Assert.Single(met.Holders).Entry);
        Assert.Equivalent(asked, met, strict: true);
        Assert.Equal((2, "one\n"), (claims, OrchestrationKit.Read(kit.Main, "a.txt")));

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(refused.Data));

            Assert.Equal(
                (HarnessExit.Refused, refused.Message),
                (document.RootElement.GetProperty("exitCode").GetInt32(), document.RootElement.GetProperty("summary").GetString()));
        }

        // The main tree was given back, and the run in the way holds its worktree still.
        Assert.Equal("test", Assert.Single(kit.Harness.RunLock.Read(layout)).Holder.Command);
        RunLockHandle.ReleaseTogether([attempt.Handle!]);
    }

    /// <summary>
    /// An agent created whose locks then left a claim is created: its worktree, its seed and its record, its lines and its
    /// own log's line - in 16, the claim said after its own words. Red where the claim is raised over the answer: the agent
    /// stood, live, and its creation was said nowhere.
    /// </summary>
    [Fact]
    public async Task AnAgentCreated_WhoseLocksLeaveAClaim_IsSaidCreated_TheClaimBesideIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var created = await Agents(kit, leavesFrom: 2).CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", empty: true, session: null, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"created agent 'ag' of orchestrator 'o1'. Then, met beside it: {Left(kit)}"),
            (created.ExitCode, created.Message));
        Assert.Equal(kit.Worktree("ag"), created.Details![0]);
        Assert.Contains($"log {kit.Layout.LogFile("ag")}", created.Details);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.Equal([(AgentService.CreateCommand, nameof(HarnessExit.FileFailed))], LogLines(kit, "ag"));
    }

    /// <summary>
    /// A create-agent that ends on a defect of this tool's once its worktree is made raises the defect as it is and keeps the
    /// agent's record, live, which names the worktree that stands. Red where the way out gives the agent's place back whenever
    /// the making raises (AgentService.CreateAsync): the record was deleted, and the worktree stood with nothing naming it.
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseMakingMeetsADefect_OnceItsWorktreeIsMade_KeepsItsRecord()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var defect = new InvalidOperationException("a defect met as the agent's directories are made");
        var files = new DefectAsMade(kit.Harness.FileSystem, kit.Layout.WorkDirectory("ag"), defect);

        var raised = await Record.ExceptionAsync(() => kit.Harness.Agents(files, kit.Harness.AnchorRegistryService)
            .CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", empty: true, session: null, Token));

        Assert.Same(defect, raised);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.True(Directory.Exists(kit.Worktree("ag")), "the agent's worktree was made before the defect was met");
    }

    /// <summary>The machine's file system, where making the directory <c>at</c> meets <c>defect</c>.</summary>
    private sealed class DefectAsMade(IFileSystem inner, string at, Exception defect) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(at), StringComparison.Ordinal))
            {
                throw defect;
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>
    /// An agent created to only read whose tree's hold then left a claim is created to only read: said so in its own words
    /// and lines, the claim after them, in 16 - never as one whose tree is not ready. Red where the command's answer is
    /// made of the making's after its hold is given up: the claim was dropped, and the command ended in success.
    /// </summary>
    [Fact]
    public async Task AnAgentCreatedToOnlyRead_WhoseHoldLeavesAClaim_IsSaidCreated_TheClaimBesideIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var created = await Agents(kit, leavesFrom: 2).CreateAsync(
            new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "ag", "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.Equal(
            (HarnessExit.FileFailed,
                "Agent 'ag' of 'o1' was created to only read: its tree is the main checkout's HEAD, brought there again - or to the commit its step names - as each of its steps starts, "
                    + $"and nothing it writes there or in '{kit.Layout.WorkDirectory("ag")}' is ever folded. Then, met beside it: {Left(kit)}"),
            (created.Outcome.ExitCode, created.Outcome.Message));
        Assert.Equal(kit.Worktree("ag"), created.Outcome.Details![1]);
        Assert.Equal([(AgentService.CreateCommand, nameof(HarnessExit.FileFailed))], LogLines(kit, "ag"));
    }

    /// <summary>
    /// An agent that only read, deleted, whose tree's hold then left a claim is recorded deleted - its tree is gone - and said
    /// so, the claim after its own words, in 16. Red where its record is written after its hold is given up: an agent whose
    /// tree was gone stayed recorded live.
    /// </summary>
    [Fact]
    public async Task AReadingAgentDeleted_WhoseHoldLeavesAClaim_IsRecordedDeleted_TheClaimBesideIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        var lockFile = new HarnessLayout(kit.Main, kit.Main).LockFile;

        // Let go and left once the tree is gone and the lock holds nothing of the deletion: the claim of its own hold's
        // give-back, the last, after those of the removal it asked for.
        var files = new SystemsClaimTests.Unremoved(kit.Harness.FileSystem)
        {
            LeavesAt = SystemsClaim.Of(lockFile),
            Leaves = () => !Directory.Exists(kit.Worktree("ag")) && !File.ReadAllText(lockFile).Contains(AgentService.DeleteCommand, StringComparison.Ordinal),
        };
        var deleted = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, discardUncommitted: false, cancellationToken: Token);

        Assert.Equal(
            (HarnessExit.FileFailed,
                "deleted agent 'ag' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history. "
                    + $"Then, met beside it: {Left(kit)}"),
            (deleted.ExitCode, deleted.Message));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.False(Directory.Exists(kit.Worktree("ag")));
        Assert.Equal((AgentService.DeleteCommand, nameof(HarnessExit.FileFailed)), LogLines(kit, "ag")[^1]);
    }

    /// <summary>
    /// An agent deleted whose worktree's own removal went through and left a claim as it gave its holds back - the one on the
    /// record of the places of hosts' copies here - is deleted all the same: its tree is gone and its record says it is
    /// deleted, of one that only read and of one that worked alike, the claim said after its own words, in 16. Red where a
    /// removal that was done is read as one that did not finish for what its way out met (AgentService.StoppedBy,
    /// WorktreeOutcome.MetOnceDone): an agent whose tree was gone stayed recorded live.
    /// </summary>
    /// <param name="reads">Whether the agent only reads.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAgentDeleted_WhoseWorktreesRemovalLeavesAClaim_IsRecordedDeleted_TheClaimBesideIt(bool reads)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = kit.Worktree("ag");

        if (reads)
        {
            await kit.CreateReadingAgentAsync("ag");
        }
        else
        {
            Assert.Equal(tree, await kit.CreateAgentAsync("ag"));
        }

        var record = kit.Harness.HostCopyRecord();
        var deleted = await kit.Harness.Agents(LeavesTheRecordsClaim(kit, tree), kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, discardUncommitted: !reads, cancellationToken: Token);

        Assert.Equal(
            (HarnessExit.FileFailed,
                (reads
                    ? "deleted agent 'ag' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history. "
                    : "deleted agent 'ag' of 'o1': abandoned, with nothing folded, and its worktree, git's record of it and every copy of it recorded on a host "
                        + "are gone; its directory is kept as its history. ")
                    + $"Then, met beside it: {SystemsClaimTests.LeftSaid(record)}"),
            (deleted.ExitCode, deleted.Message));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.False(Directory.Exists(tree));
        Assert.Equal((AgentService.DeleteCommand, nameof(HarnessExit.FileFailed)), LogLines(kit, "ag")[^1]);
        Assert.Contains(
            Prose.Words("a deletion of an agent or of an orchestrator whose tree went, and whose removal then left a claim giving back its own holds, "
                + "or the locks of the copies hosts kept of it, each dealt with, goes on to its end - the agent recorded deleted, never left live over a tree that is gone - and says the claim beside it (`WorktreeOutcome.MetOnceDone`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent deleted whose copies on hosts were each dealt with, and whose copies' locks then left a claim as they were given
    /// back, is deleted all the same, of one that only read and of one that worked alike: its tree is gone and its record says it
    /// is deleted, the claim said after its own words, in 16 - and where the worktree's own holds left one too, both are said,
    /// the copies' first. Red where delete-worktree answers a deletion whose copies' locks left a claim as one not done
    /// (WorktreeService.AndItsHostCopiesAsync), the agent left live or closed over a tree that is gone, or where what its own
    /// holds met is said in the place of the other.
    /// </summary>
    /// <param name="reads">Whether the agent only reads.</param>
    /// <param name="both">Whether the worktree's own holds leave a claim as well.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task AnAgentDeleted_WhoseHostCopiesLocksLeaveAClaim_IsRecordedDeleted_EachClaimBesideIt(bool reads, bool both)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = kit.Worktree("ag");

        if (reads)
        {
            await kit.CreateReadingAgentAsync("ag");
        }
        else
        {
            Assert.Equal(tree, await kit.CreateAgentAsync("ag"));
        }

        var files = both ? LeavesTheRecordsClaim(kit, tree) : kit.Harness.FileSystem;
        var deleted = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService, hostCopies: new HostCopiesLeavingAClaim())
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, discardUncommitted: !reads, cancellationToken: Token);
        var said = reads
            ? "deleted agent 'ag' of 'o1', which only read: nothing was folded, its tree is gone, and its directory is kept as its history. "
            : "deleted agent 'ag' of 'o1': abandoned, with nothing folded, and its worktree, git's record of it and every copy of it recorded on a host "
                + "are gone; its directory is kept as its history. ";

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"{said}Then, met beside it: {HostCopiesLeavingAClaim.Said}"
                    + (both ? $" Then, met beside it: {SystemsClaimTests.LeftSaid(kit.Harness.HostCopyRecord())}" : string.Empty)),
            (deleted.ExitCode, deleted.Message));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.False(Directory.Exists(tree));
    }

    /// <summary>
    /// A removal of an agent's tree that was done, and whose holds, given back, met a place the walk could not see past, its answer
    /// carrying that place, is no
    /// removal that place stopped part way: the deletion goes on, and only what is left beside it ends it. Red where the place
    /// its answer carries is read as its stop (AgentService.StoppedBy).
    /// </summary>
    [Fact]
    public void ARemovalDone_WhoseWayOutMetAPlace_StoppedNothing()
    {
        var place = new UntoldPathException("/w/record", "/w", "is a directory this process may not look in");
        var removal = new WorktreeOutcome(KnownCauses.MetOnTheWayOut(CommandOutcome.Ok("removed worktree 'o1/ag'"), place) with { StoppedPartWay = KnownCauses.PartWay(place) }, "o1/ag", "/w/o1/ag") { MetOnceDone = place };

        Assert.Same(place, removal.Outcome.Untold);
        Assert.False(AgentService.RemovalUnfinished(removal));
        Assert.Null(AgentService.StoppedBy(removal, [], begun: true, []));
        Assert.Equal((HarnessExit.Incomplete, "its tree '/w/o1/ag' is still there"), AgentService.StoppedBy(removal, ["its tree '/w/o1/ag' is still there"], begun: true, []) is { } ended ? (ended.Stop.ExitCode, ended.Stop.Why) : default);
    }

    /// <summary>
    /// An orchestrator deleted, the tree of an agent of it that only reads gone and the removal of that tree leaving a claim as
    /// it gave its holds back - its own, or those of the copies hosts kept of that tree - is deleted all the same, nothing of it
    /// kept, the claim said after its own words, in 16. Red where that removal is read as one that did not finish
    /// (AgentService.StoppedBy, WorktreeService.AndItsHostCopiesAsync), or what it left is dropped (OrchestratorService.Removed).
    /// </summary>
    /// <param name="onHosts">Whether the locks of the copies on hosts leave it, rather than the removal's own holds.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOrchestratorDeleted_WhoseReadersTreesRemovalLeavesAClaim_IsDeleted_TheClaimBesideIt(bool onHosts)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var harness = kit.Harness;
        IHostCopyRemover copies = onHosts ? new HostCopiesLeavingAClaim() : harness.HostCopies;
        var orchestrators = new OrchestratorService(
            harness.ContextLoader,
            harness.GitClient,
            harness.FileSystem,
            harness.Platform,
            harness.Output,
            harness.Worktrees(onHosts ? harness.FileSystem : LeavesTheRecordsClaim(kit, tree), hostCopies: copies),
            copies,
            harness.OrchestrationStore,
            harness.OrchestrationLog,
            harness.ChildSessions,
            harness.Identity,
            TimeProvider.System);

        var deleted = await orchestrators.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: true, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"deleted orchestrator 'o1'. Then, met beside it: {(onHosts ? HostCopiesLeavingAClaim.Said : SystemsClaimTests.LeftSaid(harness.HostCopyRecord()))}"),
            (deleted.ExitCode, deleted.Message));
        Assert.False(Directory.Exists(tree));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>A remover that dealt with the one copy a host kept, and whose locks then left a claim as they were given back.</summary>
    private sealed class HostCopiesLeavingAClaim : IHostCopyRemover
    {
        /// <summary>The claim left, as its failure says it.</summary>
        public const string Said = "The claim of the copies' locks could not be removed as the change ended.";

        public Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, Core.Configuration.HarnessConfig? treeConfig, RemovalRecords records, CancellationToken cancellationToken = default)
            => Task.FromResult(new HostCopyRemoval(["ssh pi: removed its copy at '/home/pi/repo'"], [], Interrupted: false, [])
            {
                ClaimLeft = new HarnessException(HarnessExit.FileFailed, Said),
            });

        public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records) => [];

        public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => [];

        public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
            => Task.FromResult(HostCopyRemoval.None);

        public Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default)
            => Task.FromResult(HostCopyRemoval.None);

        public Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
            => Task.FromResult(HostCopyRemoval.None);
    }

    /// <summary>
    /// The kit's file system, where the claim on this machine's record of the holds on hosts' copies is left once
    /// <paramref name="tree"/> is gone: the one the removal of that tree gives its place back under.
    /// </summary>
    private static SystemsClaimTests.Unremoved LeavesTheRecordsClaim(OrchestrationKit kit, string tree)
        => new(kit.Harness.FileSystem) { LeavesAt = SystemsClaim.Of(kit.Harness.HostCopyRecord()), Leaves = () => !Directory.Exists(tree) };

    /// <summary>
    /// The locks work was done under are given back by one way out alone (<see cref="RunLockHandle.WhileHeldAsync{T}"/>),
    /// which hands what the work answered and what giving them up met to the answer that says both: no source of the tool
    /// but the lock's own names the giving back itself, and what a run holds is no disposal, so none can raise a claim left
    /// over an answer. Work that waits holding none gives them up by the lock's own too, before the wait has an answer
    /// (<see cref="RunLockHandle.HoldingNoneAsync{T}"/>).
    /// </summary>
    [Fact]
    public void NoSourceButTheLocksOwn_GivesALockBackAnotherWay()
    {
        var src = Path.Combine(Prose.RepositoryRoot(), "src");
        var naming = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: Path.GetRelativePath(src, file).Replace('\\', '/'), Code: CSharpSyntaxTree.ParseText(File.ReadAllText(file), cancellationToken: Token).GetRoot(Token)))
            .Where(source => source.Code.DescendantTokens().Any(token => token.ValueText is nameof(RunLockHandle.ReleaseTogether)))
            .Select(source => source.File)
            .ToList();

        Assert.Equal(["DssHarness.Core/Execution/RunLock.cs"], naming);
        Assert.Empty(typeof(RunLockHandle).GetInterfaces());
        Assert.Contains(
            Prose.Words("(`RunLockHandle.WhileHeldAsync`, the one way out of work done under a lock, held by `ClaimLeftAnswerTests.NoSourceButTheLocksOwn_GivesALockBackAnotherWay`; what a run holds is no disposal; work that waits holding none gives them up by `RunLockHandle.HoldingNoneAsync`, a claim left raised before the wait begins, while nothing has answered)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent command takes the main tree and its agent's worktree in one change of the lock file, and gives both back in
    /// one: what stands in it after each write is both, then none. Red where they are taken one by one
    /// (AgentService.HoldAsync).
    /// </summary>
    [Fact]
    public async Task AFoldsTwoTrees_AreTakenInOneChangeOfTheLockFile_AndGivenBackInOne()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var files = new LockFileHeldTo(kit.Harness.FileSystem, new HarnessLayout(kit.Main, kit.Main).LockFile, atMost: int.MaxValue);

        var folded = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService).FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token);

        Assert.True(folded.Succeeded, folded.Message);
        Assert.Equal([2, 0], files.Held);
    }

    /// <summary>
    /// An agent command whose hold of its trees cannot be written ends in why, a file failure the harness met (16), holding
    /// neither tree and nothing folded. Red where the trees are taken one by one (AgentService.HoldAsync): the main tree,
    /// taken first, stayed held for as long as the process ran, and refused its next command of it.
    /// </summary>
    [Fact]
    public async Task AFoldWhoseHoldCannotBeWritten_EndsInWhy_HoldingNeitherTree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var files = new LockFileHeldTo(kit.Harness.FileSystem, layout.LockFile, atMost: 1);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => kit.Harness.Agents(files, kit.Harness.AnchorRegistryService).FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"The run lock '{layout.LockFile}' could not be written: There is not enough space on the disk. Until it can be, one run cannot be told from another."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(kit.Harness.RunLock.Read(layout));
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// A fold whose lock file does not read, and whose take leaves its claim on it as the take ends, ends saying both - the
    /// lock in its own words, the claim left after them, refused (13) - raised, and never answered that nothing was changed,
    /// which would drop the claim a next change of this system's must remove: only a refusal each part of which is a lock
    /// file that could not be read is answered at the hold. Red where the hold answers whatever its take raised once a read
    /// of who holds finds the lock unread (AgentService.HoldAsync, RunLock.Unread).
    /// </summary>
    [Fact]
    public async Task AFoldWhoseLockDoesNotRead_AndWhoseClaimIsLeft_EndsSayingBoth_NeverThatNothingWasChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "not json");
        var read = Assert.Throws<HarnessException>(() => kit.Harness.RunLock.Read(layout)).Message;
        var claims = 0;
        var files = new SystemsClaimTests.Unremoved(kit.Harness.FileSystem) { Leaves = () => ++claims == 1 };

        var raised = await Assert.ThrowsAsync<HarnessException>(
            () => kit.Harness.Agents(files, kit.Harness.AnchorRegistryService).FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token));

        Assert.Equal(
            (HarnessExit.Refused, $"{read} Then, met beside it: {SystemsClaimTests.LeftSaid(layout.LockFile)}"),
            (raised.ExitCode, raised.Message));
        Assert.True(File.Exists(SystemsClaim.Of(layout.LockFile)), "the claim the take left stays until this system's next change of the lock");
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// A fold whose take could not read the lock file, which reads again by the time who holds is read, is answered at its hold
    /// in the take's own failure - its code and its words - nothing changed and run again once the lock file can be read, as a
    /// document: heldUnread that failure, heldNow null, its request as that failure has it. Red where the take's failure is
    /// raised once the lock reads again rather than answered (AgentService.HoldAsync, its read.Unread ?? ex).
    /// </summary>
    [Fact]
    public async Task AFoldWhoseTakeCouldNotReadTheLock_ThatReadsAgainAfter_IsAnsweredInTheTakesOwnFailure()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "[]");
        var said = Assert.Throws<HarnessException>(() => new RunLock(new Held(kit.Harness.FileSystem, layout.LockFile), kit.Harness.Output, kit.Harness.Identity, kit.Harness.HostCopyRecord).Read(layout)).Message;
        var files = new LockUnreadOnce(kit.Harness.FileSystem, layout.LockFile);

        var answered = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService)
            .FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;

        Assert.True(files.Opens > 1, "who holds is read again after the take");
        Assert.Equal(
            (HarnessExit.FileFailed, $"{ReportText.Sentence(said)} Nothing was changed; run it again once the lock file can be read."),
            (document["exitCode"]!.GetValue<int>(), document["summary"]!.GetValue<string>()));
        Assert.Equal(said.TrimEnd('.'), document["heldUnread"]!.GetValue<string>());
        Assert.Null(document["heldNow"]);
        Assert.Null(document["request"]);
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// A fold whose take could not read the lock file, which reads again by the time who holds is read, and whose reading then
    /// meets an entry naming a tree on this machine whose way the disk would not give - met at the hold, which keys every entry
    /// - is answered as its dry run at that moment answers it: in that failure's own code and words (16), nothing changed, its
    /// request as that failure has it, heldUnread that failure, heldNow null - never the take's failure, gone by then, with a
    /// wait for the lock to read. Red where the take's failure is answered over it (AgentService.HoldAsync).
    /// </summary>
    [Fact]
    public async Task AFoldWhoseTakeCouldNotReadTheLock_WhoseReadingAgainMeetsAnEntryThatCannotBeKeyed_IsAnsweredAsItsDryRunIs()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "a.txt", "one\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        await using var held = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "local", Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token));
        var failed = $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding "
            + "it by another spelling cannot be told from none";
        var dry = JsonNode.Parse(Assert.Single((await kit.Harness.Agents(new RunLockTests.WalkFails(kit.Harness.FileSystem, elsewhere), kit.Harness.AnchorRegistryService)
            .FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: false, Token, json: true)).Data))!;
        var files = new LockUnreadOnce(kit.Harness.FileSystem, layout.LockFile, elsewhere);

        var answered = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService)
            .FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;

        Assert.True(files.Opens > 1, "who holds is read again after the take");
        Assert.Equal(
            (HarnessExit.FileFailed, $"{failed}. Nothing was changed."),
            (document["exitCode"]!.GetValue<int>(), document["summary"]!.GetValue<string>()));
        Assert.Equal(dry["exitCode"]!.GetValue<int>(), document["exitCode"]!.GetValue<int>());
        Assert.Equal((string?)dry["request"], (string?)document["request"]);
        Assert.Null(document["request"]);
        Assert.Equal(failed, document["heldUnread"]!.GetValue<string>());
        Assert.Null(document["heldNow"]);
        Assert.Equal("one\n", OrchestrationKit.Read(kit.Main, "a.txt"));
    }

    /// <summary>
    /// A closed agent's directory that is no git worktree any more is refused for itself before its hold; where its --apply's
    /// take could not read the lock file, which reads again by the time who holds is read and then meets an entry naming a tree
    /// on this machine whose way the disk would not give - met at the hold - it is answered in that failure's own code and words
    /// (16), nothing changed, its request refused, heldUnread that failure, and says after them that the request is refused for
    /// itself all the same, in that refusal's own words, as its dry run keeps that refusal in its summary - never only the
    /// failure, which run again once the walk is put right would meet the refusal it was never told of. Red where that answer
    /// drops the request's own refusal (AgentService.HoldAsync).
    /// </summary>
    [Fact]
    public async Task AHuskWhoseTakeCouldNotReadTheLock_WhoseReadingAgainMeetsAnEntryThatCannotBeKeyed_SaysItIsRefusedForItself()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var closing = kit.Harness.Agents(new AgentDeletionTests.LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await closing.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Directory.Delete(Path.Combine(worktree, ".git"), recursive: true);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        await using var held = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "local", Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token));
        var failed = $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding "
            + "it by another spelling cannot be told from none";
        var dry = JsonNode.Parse(Assert.Single((await kit.Harness.Agents(new RunLockTests.WalkFails(kit.Harness.FileSystem, elsewhere), kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
        var files = new LockUnreadOnce(kit.Harness.FileSystem, layout.LockFile, elsewhere);

        var answered = await kit.Harness.Agents(files, kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;
        var summary = document["summary"]!.GetValue<string>();

        Assert.True(files.Opens > 1, "who holds is read again after the take");
        Assert.Equal((HarnessExit.FileFailed, "refused"), (document["exitCode"]!.GetValue<int>(), (string?)document["request"]));
        Assert.Equal((dry["exitCode"]!.GetValue<int>(), (string?)dry["request"]), (document["exitCode"]!.GetValue<int>(), (string?)document["request"]));
        Assert.StartsWith($"{failed}. Nothing was changed; the request is refused for itself all the same: ", summary, StringComparison.Ordinal);
        Assert.Contains("is no longer a git worktree - it holds no .git of its own", summary, StringComparison.Ordinal);
        Assert.Equal(failed, document["heldUnread"]!.GetValue<string>());
        Assert.Null(document["heldNow"]);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>
    /// The machine's file system, save that the lock file <c>lockFile</c> cannot be opened the first time it is, as one another
    /// process held a moment, and that the walk of the links along <c>unkeyed</c>, where one is given, fails as a disk that would
    /// not give them does (<see cref="RunLockTests.WalkFails"/>).
    /// </summary>
    private sealed class LockUnreadOnce(IFileSystem inner, string lockFile, string? unkeyed = null) : OpeningFileSystem(inner)
    {
        /// <summary>How many times the lock file was opened.</summary>
        public int Opens { get; private set; }

        public override string ResolveLinks(string path)
            => unkeyed is not null && path == unkeyed ? throw new IOException(RunLockTests.WalkFails.Why) : base.ResolveLinks(path);

        protected override void Opening(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(lockFile) && ++Opens == 1)
            {
                throw new IOException(Held.Why);
            }
        }
    }

    /// <summary>
    /// The machine's file system, where a whole write of the lock file <c>lockFile</c> holding more than <c>atMost</c> holds
    /// fails as a full disk's would; how many each of the others holds is kept, in order.
    /// </summary>
    private sealed class LockFileHeldTo(IFileSystem inner, string lockFile, int atMost) : PassThroughFileSystem(inner)
    {
        public List<int> Held { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!string.Equals(path, lockFile, StringComparison.Ordinal))
            {
                base.WriteAtomic(path, write, cancellationToken);
                return;
            }

            using var whole = new MemoryStream();
            write(whole);
            var held = JsonSerializer.Deserialize<List<LockEntry>>(whole.ToArray(), JsonStateFile.Options)!.Count;

            if (held > atMost)
            {
                throw new IOException("There is not enough space on the disk.");
            }

            base.WriteAtomic(path, stream => stream.Write(whole.ToArray()), cancellationToken);
            Held.Add(held);
        }
    }

    /// <summary>The agents' service of <paramref name="kit"/>, whose claims, from the <paramref name="leavesFrom"/>th on, cannot be removed as they are let go.</summary>
    private static AgentService Agents(OrchestrationKit kit, int leavesFrom)
        => kit.Harness.Agents(new SystemsClaimTests.Unremoved(kit.Harness.FileSystem) { LeavesFrom = leavesFrom }, kit.Harness.AnchorRegistryService);

    /// <summary>What is said of the claim left on the repository's own lock file.</summary>
    private static string Left(OrchestrationKit kit) => SystemsClaimTests.LeftSaid(new HarnessLayout(kit.Main, kit.Main).LockFile);

    /// <summary>The command and the end of each line of the log of <paramref name="agent"/>, in order.</summary>
    private static List<(string Command, string Outcome)> LogLines(OrchestrationKit kit, string agent)
        => [.. kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile(agent)).Select(entry => (entry.Command, entry.Outcome))];
}
