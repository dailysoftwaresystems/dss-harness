using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// delete-agent: an agent's fold and rows put in, its evidence and transcripts kept and read back, its closing recorded,
/// and only then its worktree removed and the removal proved; run again, a closed agent is finished, never folded.
/// </summary>
public sealed class AgentDeletionTests
{
    private static readonly Dictionary<string, string> Row = new()
    {
        ["status"] = "open",
        ["priority"] = "P2",
        ["trigger"] = "something the agent found",
        ["closing"] = "the fix",
        ["cross-refs"] = "b.txt",
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a sound dry run of a deletion ends with where what is kept in the worktree cannot be removed as it stands.</summary>
    private const string Unremovable = "; --apply would go as far as its removal now and could not finish it, because the copies kept in its worktree cannot be "
        + "removed as they stand, said above: put that right, then run it - or run it now and run delete-agent again once that is done";

    /// <summary>
    /// Deleting an agent folds it and applies its rows, keeps its evidence and its Claude transcripts in its directory,
    /// then removes its worktree; its record says it was deleted, and its directory stays.
    /// </summary>
    [Fact]
    public async Task DeletingAnAgent_FoldsItAndAppliesItsRows_KeepsItsEvidenceAndTranscripts_ThenRemovesItsWorktree()
    {
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.ClaudeConfigDirectory = claude.Path;
        claude.WriteFile(Path.Combine("projects", "some-project", "sess1.jsonl"), "{\"type\":\"user\"}\n");
        claude.WriteFile(Path.Combine("projects", "some-project", "parent", "subagents", "agent-sess1.jsonl"), "{\"type\":\"assistant\"}\n");
        var worktree = await kit.CreateAgentAsync("ag", session: "sess1");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        kit.FileRow("ag", "D-TEST-AGENT-ROW", Row);

        var dry = await kit.DeleteAsync("ag", apply: false, OrchestrationKit.Making("D-TEST-AGENT-ROW"));

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.StartsWith("dry run: deleting agent 'ag' of 'o1' folds 1 path(s), removes 0 and applies 1 row(s), keeps its transcripts and 1 evidence file(s)", dry.Message);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.DoesNotContain("D-TEST-AGENT-ROW", OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md")));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.False(Directory.Exists(kit.Layout.EvidenceDirectory("ag")));

        var deleted = await kit.DeleteAsync("ag", apply: true, OrchestrationKit.Making("D-TEST-AGENT-ROW"));
        var record = kit.Record("ag");

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, record.State);
        Assert.False(record.Abandoned);
        Assert.False(Directory.Exists(worktree));
        Assert.DoesNotContain(await kit.Harness.WorktreeService.ListAsync(kit.Main, Token), listed => listed.Name == "o1/ag");
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Contains("D-TEST-AGENT-ROW", OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md")));

        var kept = Assert.Single(Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")));
        Assert.Equal("measured\n", OrchestrationKit.Read(kept, Path.Combine("evidence", "run.log")));
        Assert.Equal("{\"type\":\"user\"}\n", OrchestrationKit.Read(kit.Layout.TranscriptsDirectory("ag"), Path.Combine("some-project", "sess1.jsonl")));
        Assert.True(File.Exists(Path.Combine(kit.Layout.TranscriptsDirectory("ag"), "some-project", "parent", "subagents", "agent-sess1.jsonl")));
        Assert.Contains(deleted.Details!, line => line.StartsWith("kept 2 transcript file(s) of session sess1", StringComparison.Ordinal));
        Assert.Contains(kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("ag")), entry => entry.Command == AgentService.DeleteCommand && entry.Outcome == nameof(HarnessExit.Success));
    }

    /// <summary>--discard-uncommitted abandons an agent: nothing of it is folded, and its evidence is still kept.</summary>
    [Fact]
    public async Task AbandoningAnAgent_FoldsNothing_AndStillKeepsItsEvidence()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        kit.FileRow("ag", "D-TEST-AGENT-ROW", Row);

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.True(kit.Record("ag").Abandoned);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.DoesNotContain("D-TEST-AGENT-ROW", OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md")));
        Assert.Single(Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")));
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A file written into an evidence root after the evidence was kept stops the removal, which never waives its evidence
    /// check: the agent is left closed - its fold in, so the deletion is incomplete (21), never the removal's own refusal,
    /// whose words come first and the worktree still there after them (AgentService.RemovalEnd) - and deleting it again keeps
    /// the late file too and finishes, folding nothing.
    /// </summary>
    [Fact]
    public async Task ALateEvidenceFile_StopsTheRemoval_AndDeletingAgainFinishesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var late = new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log"));
        var agents = kit.Harness.Agents(late, kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' is closed and not deleted yet: delete-worktree did not finish: Worktree 'o1/ag' was not deleted, because ", stopped.Message, StringComparison.Ordinal);
        Assert.Contains($"; '{worktree}' is still there. Its fold and rows are in the main tree, and it is closed, so nothing folds it again.", stopped.Message, StringComparison.Ordinal);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        OrchestrationKit.Write(kit.Main, "b.txt", "two\na sibling's fold since\n");
        var allowed = await kit.DeleteAsync("ag", apply: true, new FoldAllowances { Settled = ["b.txt"], AcceptLost = ["D-TEST-AGENT-ROW:closing"] });

        Assert.Equal(HarnessExit.UsageError, allowed.ExitCode);
        Assert.StartsWith("--settled, --accept-lost let a fold through what it otherwise refuses, and agent 'ag' of 'o1', closed at ", allowed.Message);
        Assert.EndsWith(", is never folded again. Nothing was read, written or removed.", allowed.Message);

        var finished = await kit.DeleteAsync("ag", apply: true);

        Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.Equal("two\na sibling's fold since\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Contains(Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")), directory => File.Exists(Path.Combine(directory, "evidence", "late.log")));
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A closed agent holding work done since it was closed is left for a person: nothing folds it again, and nothing
    /// discards it unseen.
    /// </summary>
    [Fact]
    public async Task AClosedAgent_HoldingWorkDoneSince_IsLeftForAPerson()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        OrchestrationKit.Write(worktree, "b.txt", "two\nwork after the closing\n");

        var left = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Incomplete, left.ExitCode);
        Assert.Contains("its worktree holds 1 file(s) its closing did not record", left.Message);
        Assert.Equal(["  b.txt", $"record {kit.Layout.AgentRecordFile("ag")}", $"seed {kit.Layout.SeedFile("ag")}", $"log {kit.Layout.LogFile("ag")}"], left.Details);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// An agent whose changed path's walk in the main tree meets a place it cannot see past is never refused as one whose
    /// work could not be read: the deletion raises it as the walk raised it, naming the place, before anything is written or
    /// removed, and the agent stays live.
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseWalkMeetsAnUntoldPlace_IsRaisedAsItsDeletionMeasures_NeverAFailureToReadIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "docs/x.md", "x\nagent edit\n");
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        var untold = new UntoldPast(kit.Harness.FileSystem, Path.Combine(main, "docs"));
        var agents = kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(Path.Combine(main, "docs/x.md")), raised.Message);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.Equal("x\n", OrchestrationKit.Read(kit.Main, "docs/x.md"));
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// A removal that stopped part way can take the worktree's own ignore rules with it; a file the main tree ignores is
    /// still never taken for work done since the closing, so deleting again finishes.
    /// </summary>
    [Fact]
    public async Task AClosedAgentWhoseIgnoreRulesAreGone_TakesNoFileTheMainTreeIgnoresForWork()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        File.Delete(Path.Combine(worktree, ".gitignore"));

        var finished = await kit.DeleteAsync("ag", apply: true);

        Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A closed agent whose worktree is no longer one - no .git of its own, as a removal that stopped part way leaves it -
    /// has its evidence kept again and is never forced: the removal that would force it is named for a person. Its dry run
    /// answers as every --apply of it does - exit 21, naming the same removal - and keeps no evidence.
    /// </summary>
    [Fact]
    public async Task AClosedAgentsHusk_IsNeverForced()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Directory.Delete(Path.Combine(worktree, ".git"), recursive: true);
        var kept = Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")).Length;

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.Contains("is no longer a git worktree - it holds no .git of its own", dry.Message);
        Assert.Contains("--apply keeps its evidence again and cannot finish the removal", dry.Message);

        // Its --apply never reaches the removal, so neither asks who holds the copies, and neither says nobody does.
        Assert.True(Assert.IsType<AgentVerbFacts>(dry.Facts).Holders!.CopiesUnasked);
        Assert.Contains($"'{Core.Hosts.ToolPackage.Command} delete-worktree o1/ag --force' removes it - nothing here forces it -", dry.Message);
        Assert.Equal(kept, Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")).Length);

        var left = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Incomplete, left.ExitCode);
        Assert.Contains("is no longer a git worktree - it holds no .git of its own", left.Message);
        Assert.Contains($"'{Core.Hosts.ToolPackage.Command} delete-worktree o1/ag --force' removes it - nothing here forces it -", left.Message);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>
    /// A closed agent's dry run refused before its removal is weighed - work done in its worktree since the closing, or a
    /// worktree made at its path since - is answered as every deletion's dry run is: in the refusal's own code, with who holds
    /// what its --apply takes, and past it a record of the copies hosts keep that cannot be read, which its --apply meets once
    /// that refusal is put right - a line, and the record named among what could not be told (heldUnread). Red where those
    /// refusals answer the dry run bare, saying nothing of the record and nothing of who holds (AgentService.FinishAsync).
    /// </summary>
    /// <param name="refusal">What refuses it.</param>
    [Theory]
    [InlineData("work since")]
    [InlineData("another worktree")]
    public async Task AClosedAgentsRefusedDryRun_SaysTheRecordOfHostCopiesItsApplyMeetsPastIt(string refusal)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);

        if (refusal == "work since")
        {
            OrchestrationKit.Write(worktree, "b.txt", "two\nwork after the closing\n");
        }
        else
        {
            Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
            Assert.True((await kit.Harness.WorktreeService.CreateAtAsync(kit.Main, WorktreeAddress.Nested("o1", "ag"), Token)).Succeeded);
        }

        UnreadableHostCopies(kit);

        var reading = WithHostCopies(kit, kit.Harness.FileSystem);
        var dry = await reading.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await reading.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);
        var code = refusal == "work since" ? HarnessExit.Incomplete : HarnessExit.Refused;
        var facts = Assert.IsType<AgentVerbFacts>(dry.Facts);

        Assert.Equal((code, code), (dry.ExitCode, applied.ExitCode));
        Assert.False(facts.Holders!.Whole);
        Assert.Contains(facts.Holders.Untold, untold => untold.Said.StartsWith("which copies hosts keep of it cannot be told: ", StringComparison.Ordinal));
        Assert.Single(dry.Details!, line => line.StartsWith("past that, --apply would stop before it writes anything: Agent 'ag' of 'o1' was not deleted: ", StringComparison.Ordinal));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// A closed agent's deletion ended before its hold - a worktree made at its path since, or work done in it since its
    /// closing - is answered by its dry run in that end's own code over a lock file the disk would not give, as its --apply
    /// ends (13, 21; never the lock's 16), naming the lock all the same (heldUnread) and nobody held (heldNow null). Red where
    /// the dry run puts the lock above an end its --apply meets first (AgentService.FinishAsync, ApplyMeets.BeforeItsHold).
    /// </summary>
    /// <param name="refusal">What ends it.</param>
    [Theory]
    [InlineData("work since")]
    [InlineData("another worktree")]
    public async Task AClosedAgentsEndMetBeforeItsHold_KeepsItsCodeInTheDryRun_OverALockTheDiskWouldNotGive(string refusal)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);

        if (refusal == "work since")
        {
            OrchestrationKit.Write(worktree, "b.txt", "two\nwork after the closing\n");
        }
        else
        {
            Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
            Assert.True((await kit.Harness.WorktreeService.CreateAtAsync(kit.Main, WorktreeAddress.Nested("o1", "ag"), Token)).Succeeded);
        }

        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "[]\n");
        var disk = new Held(kit.Harness.FileSystem, layout.LockFile, denied: true);
        var held = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        var locked = Assert.Throws<HarnessException>(() => new RunLock(disk, kit.Harness.Output, kit.Harness.Identity, kit.Harness.HostCopyRecord).Read(layout));

        var dry = JsonNode.Parse(Assert.Single((await held.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
        var applied = await held.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);
        var code = refusal == "work since" ? HarnessExit.Incomplete : HarnessExit.Refused;

        Assert.Equal(HarnessExit.FileFailed, locked.ExitCode);
        Assert.Equal((code, code), (dry["exitCode"]!.GetValue<int>(), applied.ExitCode));
        Assert.Null(dry["heldNow"]);
        Assert.Equal(locked.Message.TrimEnd('.'), dry["heldUnread"]!.GetValue<string>());
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// What a stopped deletion says of what kept who holds its copies from being told is weighed in work linear in what it is
    /// given: each copy kept in the worktree one look among the removal's lines, never a search of the words said, and only a
    /// reason that is no one copy's - the lock here - reads those words, the hosts' among them. Red where every copy is looked
    /// for in the words said, a product of the copies and the hosts (AgentService.Unsaid).
    /// </summary>
    [Fact]
    public void WhatAStoppedDeletionSaysOfWhatCouldNotBeTold_IsWeighedLinearly_EachCopyByItsLineAlone()
    {
        const int Copies = 200;
        const string Lock = "The run lock does not read";
        string[] said = ["the removal stopped", string.Join("; ", Enumerable.Range(0, Copies).Select(at => $"which copies host {at} keeps cannot be told"))];
        var lines = new HashSet<string>(Enumerable.Range(0, Copies / 2).Select(at => $"left copy {at}"), StringComparer.Ordinal);
        HoldersUntold[] untold = [new(Lock, Lock, OfOneCopy: false), .. Enumerable.Range(0, Copies).Select(at => new HoldersUntold($"left copy {at}", $"left copy {at}", OfOneCopy: true))];
        IReadOnlyList<string> unsaid = [];

        var steps = Core.Work.Counted(() => unsaid = AgentService.Unsaid(untold, lines, said));

        Assert.Equal([Lock, .. Enumerable.Range(Copies / 2, Copies / 2).Select(at => $"left copy {at}")], unsaid);
        Assert.Equal(untold.Length + said.Sum(words => words.Length), steps);
        Assert.Contains(
            $"looked for among the removal's lines alone, and only the lock, the record, a family or a place by why in the words said - told apart by type (`{nameof(HoldersUntold)}.{nameof(HoldersUntold.OfOneCopy)}`), so the work is linear in the copies and the hosts.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The copies a removal left are told apart from every other reason by the lines their own family says of them, never by
    /// the words said: each copy a deletion's removal could not take, worded by KeptCopyLine.Left and read through
    /// TreeHeld.Untold as a stopped deletion reads it, is one look among the removal's lines in AgentService.Unsaid, and only
    /// the lock reads the words said. Red where the line of a copy left is not marked as one copy's (KeptCopyLine.Left), so
    /// every copy is looked for in the words said - a product of the copies and the hosts.
    /// </summary>
    [Fact]
    public void WhatAStoppedDeletionSaysOfTheCopiesItsRemovalLeft_IsWeighedLinearly_FromTheLinesTheirFamilySays()
    {
        const int Copies = 200;
        var locked = new HarnessException(HarnessExit.FileFailed, "The run lock does not read.");
        var left = Enumerable.Range(0, Copies)
            .Select(at => KeptCopyLine.Left(new WorkerLeft($"/w/{at}", $"the system would not let go of file {at}", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed), "delete-agent").Told)
            .ToList();
        var held = new TreeHeld([], locked, StandingUnread: null, KeptCopiesAsked.Of(left, [], KeptCopiesEnd.Coded(HarnessExit.FileFailed)));
        string[] said = ["the removal stopped", string.Join("; ", Enumerable.Range(0, Copies).Select(at => $"which copies host {at} keeps cannot be told"))];
        var lines = new HashSet<string>(left.Take(Copies / 2).Select(line => line.Line), StringComparer.Ordinal);
        var untold = held.Untold;
        IReadOnlyList<string> unsaid = [];

        var steps = Core.Work.Counted(() => unsaid = AgentService.Unsaid(untold, lines, said));

        Assert.Equal(Copies + 1, untold.Count);
        Assert.Equal(Copies, untold.Count(each => each.OfOneCopy));
        Assert.Equal(["The run lock does not read", .. left.Skip(Copies / 2).Select(line => line.Line)], unsaid);
        Assert.Equal(untold.Count + said.Sum(words => words.Length), steps);
    }

    /// <summary>A worktree made at a closed agent's path since is another worktree, and is not the agent's to remove.</summary>
    [Fact]
    public async Task ANewWorktreeAtAClosedAgentsPath_IsNotItsToRemove()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
        Assert.True((await kit.Harness.WorktreeService.CreateAtAsync(kit.Main, WorktreeAddress.Nested("o1", "ag"), Token)).Succeeded);

        var refused = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("is not the worktree closed then: git knows it as another, made there since", refused.Message);
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// A closed agent whose worktree's stamp the disk would not give - another program holds the file git keeps it by - ends
    /// its deletion again in the code of a file failure the harness met (16), saying which git worktree it is cannot be read
    /// now and what to run once it can, and nothing of it is read or removed: never refused (13), nor a failure (20) of what
    /// was asked. Red where the reading of the stamp answers in a code of its own.
    /// </summary>
    [Fact]
    public async Task AClosedAgentWhoseWorktreesStampTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);

        var held = await kit.Harness.Agents(new StampHeld(kit.Harness.FileSystem), kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.FileFailed, held.ExitCode);
        Assert.Contains(
            $". Which git worktree '{worktree}' is cannot be read now - {StampHeld.Why.TrimEnd('.')} - so whether it is the one closed then cannot be "
                + $"told. Nothing of it was read or removed; run {OrchestrationReports.DeleteAgentLine("o1", "ag")} again once it can be read.",
            held.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>
    /// The proof that nothing is left to fold counts a path the fold would still hand: a path settled by hand, which its
    /// apply hands, that the main tree moves again between the fold's writing and the proof stops the deletion, exit 21,
    /// before anything is removed - never "nothing left" while a hand-over is still to come.
    /// </summary>
    [Fact]
    public async Task APathTheDeletionWouldStillHand_StopsIt_BeforeAnythingIsRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "settled/x.md", "one\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a file to reconcile by hand", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "settled/x.md", "one\nagent edit\n");
        OrchestrationKit.Write(kit.Main, "settled/x.md", "one\nreconciled by hand\n");

        // The main tree moves the settled path between the fold's write and the proof that asks what is left.
        var agents = kit.Harness.Agents(
            new ChangedOnSeedWriteFileSystem(kit.Harness.FileSystem, kit.Layout.SeedFile("ag"), Path.Combine(kit.Main, "settled", "x.md")),
            kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances { Settled = ["settled/x.md"] }, apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: after its fold was written, it still differs from the main tree - settled/x.md.", stopped.Message);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal("moved meanwhile\n", OrchestrationKit.Read(kit.Main, "settled/x.md"));
        Assert.Equal("one\nreconciled by hand\n", OrchestrationKit.Read(worktree, "settled/x.md"));
    }

    /// <summary>
    /// A live agent whose worktree's identity cannot be read - its repository's alternates file cannot be read - fails its
    /// deletion before anything is written, and its dry run fails the same, in the apply's words: which git worktree it is
    /// is what an --apply reads first, and a worktree whose identity cannot be read is never closed.
    /// </summary>
    [Fact]
    public async Task ALiveAgentWhoseWorktreeCannotBeIdentified_FailsItsDryRunAsItsDeletion()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var stamp = Path.Combine(worktree, ".git", WorktreeStamp.RepositoryFileName);
        var agents = kit.Harness.Agents(new UnknowableFileSystem(kit.Harness.FileSystem, stamp), kit.Harness.AnchorRegistryService);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var failed = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.FileFailed, dry.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: which git worktree", dry.Message);
        Assert.Equal(dry.Message, failed.Message);
        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A live agent whose worktree's identity cannot be read, and that a run also holds the worktree of, is refused by its dry
    /// run as its deletion is, 13 - its --apply reads that identity under its hold, which the run refuses first - its words
    /// kept, the one sentence that a run also holds what --apply needs after them, and names the holder on a line of its own; its
    /// request refused, as that refusal has it, since what could not be read is there once the run has ended - while the
    /// --apply, which weighed nothing under its hold, is the wait: sound, its cause the held lock. Red where what its --apply
    /// reads under its hold stands above a holder, or its request stands unweighed beside the 13 (DryRuns.Answer).
    /// </summary>
    [Fact]
    public async Task ALiveAgentWhoseWorktreeCannotBeIdentified_AndIsHeld_FailsItsDryRunNamingTheHolder()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var stamp = Path.Combine(worktree, ".git", WorktreeStamp.RepositoryFileName);
        var agents = kit.Harness.Agents(new UnknowableFileSystem(kit.Harness.FileSystem, stamp), kit.Harness.AnchorRegistryService);

        await using var held = await HoldTheWorktreeAsync(kit, worktree);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (dry.ExitCode, applied.ExitCode));
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: which git worktree", dry.Message);
        Assert.EndsWith(TreeHolders.AlsoHeld, dry.Message, StringComparison.Ordinal);
        Assert.Equal((RequestStanding?)RequestStanding.Refused, Assert.IsType<AgentVerbFacts>(dry.Facts).Standing);
        Assert.Equal(OutcomeCause.None, dry.Cause);
        Assert.Equal((RequestStanding?)RequestStanding.Sound, Assert.IsType<AgentVerbFacts>(applied.Facts).Standing);
        Assert.Equal(OutcomeCause.LockHeld, applied.Cause);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A live agent whose worktree's identity the disk would not give, over a lock file that does not read: its --apply reads
    /// that identity under its hold, which the lock refuses first, so the dry run is refused as the --apply is, 13, the request
    /// refused as the lock's failure has it, the lock named in both - never the identity's 16 and a request nothing could correct,
    /// which only an --apply that took its hold would meet. Red where what its --apply reads under its hold keeps its code over
    /// the lock (DryRuns.Answer), or stands as it was (DryRuns.StandingOver).
    /// </summary>
    [Fact]
    public async Task ALiveAgentWhoseWorktreeCannotBeIdentified_OverALockThatDoesNotRead_IsRefusedAsItsHoldRefusesIt_DryRunAndApplyAlike()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var stamp = Path.Combine(worktree, ".git", WorktreeStamp.RepositoryFileName);
        var agents = kit.Harness.Agents(new UnknowableFileSystem(kit.Harness.FileSystem, stamp), kit.Harness.AnchorRegistryService);
        File.WriteAllText(layout.LockFile, "not the lock");
        var locked = Assert.Throws<HarnessException>(() => kit.Harness.RunLock.Read(layout)).Message;

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var (dried, done) = (JsonNode.Parse(Assert.Single(dry.Data))!, JsonNode.Parse(Assert.Single(applied.Data))!);

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (dry.ExitCode, applied.ExitCode));
        Assert.Equal(("refused", "refused"), (dried["request"]!.GetValue<string>(), done["request"]!.GetValue<string>()));
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: which git worktree", dried["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith(
            $"; whether a run holds what --apply needs cannot be told: {locked.TrimEnd('.')}; --apply is refused until the lock file can be read",
            dried["summary"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Equal($"{locked} Nothing was changed; run it again once the lock file can be read.", done["summary"]!.GetValue<string>());
        Assert.Equal((locked.TrimEnd('.'), locked.TrimEnd('.')), (dried["heldUnread"]!.GetValue<string>(), done["heldUnread"]!.GetValue<string>()));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A dry run of a deletion exits 0 exactly where the --apply typed after it, nothing having moved, exits 0; and where
    /// the agent's worktree is gone and nothing is folded, both refuse it until --discard-uncommitted is given, whose dry
    /// run then exits 0 as its apply goes through.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletion_ExitsExactlyAsItsApplyWould()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");

        var dry = await kit.DeleteAsync("ag", apply: false);
        var deleted = await kit.DeleteAsync("ag", apply: true);
        await kit.CreateAgentAsync("ag2");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag2", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
        var gone = await kit.DeleteAsync("ag2", apply: false);
        var abandoning = await kit.DeleteAsync("ag2", apply: false, discard: true);
        var abandoned = await kit.DeleteAsync("ag2", apply: true, discard: true);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(worktree));
        Assert.Equal(HarnessExit.Refused, gone.ExitCode);
        Assert.StartsWith("Agent 'ag2' of 'o1' has no worktree at", gone.Message);
        Assert.True(abandoning.Succeeded, OrchestrationKit.Describe(abandoning));
        Assert.True(abandoned.Succeeded, OrchestrationKit.Describe(abandoned));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag2").State);
    }

    /// <summary>
    /// A closed agent's dry run asks the copy questions its --apply's removal asks, whatever the agent's state: a run
    /// holding a copy a host keeps of the worktree is named on a <c>held now:</c> line, and the dry run is unfinished -
    /// exit 21 - as its --apply is, which keeps its evidence again and could not finish the removal. With
    /// <c>--json</c>, the copy is in <c>heldNow</c> with <c>holds</c> <c>"copy"</c>.
    /// </summary>
    [Fact]
    public async Task AClosedAgentsDryRun_NamesAHostCopyARunHolds_AndIsUnfinished()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var copy = "/home/pi/repo--wt--o1--ag";
        var agents = kit.Harness.Agents(
            new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")),
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);

        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(WorktreeAddress.Nested("o1", "ag").CopyName, "ssh pi", copy, worktree));

        var attempt = await kit.Harness.RunLock.TryAcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "ssh pi", Tree = copy, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);

        await using var held = HeldLock.Of(attempt);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.EndsWith(TreeHolders.RemovalHeld, dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{copy}' on ssh pi is held by ", StringComparison.Ordinal));

        var answered = await CliRunner.RunAsync(["delete-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Incomplete, answered.ExitCode);
        var holder = JsonNode.Parse(answered.StandardOutput.TrimEnd())!["heldNow"]!.AsArray().Single()!;
        Assert.Equal("copy", holder["holds"]!.GetValue<string>());
        Assert.Equal(copy, holder["path"]!.GetValue<string>());
        Assert.Equal("ssh pi", holder["host"]!.GetValue<string>());
    }

    /// <summary>
    /// A copy a host keeps on this machine that lies in the agent's worktree, held by a run in the copy's own lock, is named by
    /// a dry run of the deletion, which is unfinished - exit 21 - and with <c>--json</c> its holder is in <c>heldNow</c> as that
    /// lock records it: <c>holds</c> <c>copy</c>, the copy's path, its process, its run and its command - the lock its family
    /// asked is the one asked for its holder. Red where the line carries no lock asked, or the repository's lock is asked for
    /// it (KeptCopyLine.Asked, TreeHolders.Read), which names no run.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionNamesTheRunHoldingAHostCopyInItsWorktree_AsTheCopysOwnLockRecordsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var copy = Path.Combine(worktree, "hosts", "repo");
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        var run = RunId.New();

        await using var held = await kit.Harness.RunLock.AcquireAsync(new HarnessLayout(copy, copy), LegCopies.Whole(copy, "build") with { RunId = run }, Token);

        var answered = await CliRunner.RunAsync(["delete-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Incomplete, answered.ExitCode);
        var holder = JsonNode.Parse(answered.StandardOutput.TrimEnd())!["heldNow"]!.AsArray().Single()!;
        Assert.Equal(
            ("copy", copy, "local", kit.Harness.Identity.CurrentId, run.Value, "build"),
            (holder["holds"]!.GetValue<string>(), holder["path"]!.GetValue<string>(), holder["host"]!.GetValue<string>(), holder["processId"]!.GetValue<int>(), holder["run"]!.GetValue<string>(), holder["command"]!.GetValue<string>()));
        Assert.StartsWith($"left the host copy '{copy}' kept in it: a run still running holds it: ", holder["said"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy a host keeps in a reading agent's worktree, a run holding it in the copy's own lock whose next entry names a tree
    /// whose walk the disk would not give, ends the deletion's dry run and its --apply alike: the --apply's removal keys that lock
    /// whole, as the dry run's reading of who holds the copy does, so both end in what kept who holds it from being told (16),
    /// with the same request and nobody named - never the run that removal found before that entry, a wait (13), where its dry
    /// run says the removal stops. Red where the removal's question of who holds the copy keys only as far as its first holder
    /// (RunLock.HeldIn, through LegCopies.HeldInIt).
    /// </summary>
    [Fact]
    public async Task AHostCopyARunHolds_BeforeAnEntryWhoseTreeCannotBeKeyed_EndsTheDeletionAlike_DryRunAndApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        var copy = Path.Combine(kit.Worktree("ag"), "hosts", "repo");
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var own = new HarnessLayout(copy, copy);

        await using var holder = await kit.Harness.RunLock.AcquireAsync(own, LegCopies.Whole(copy, "build"), Token);
        await using var after = await kit.Harness.RunLock.AcquireAsync(
            own,
            new LockRequest { Host = "local", Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);

        var agents = kit.Harness.Agents(new RunLockTests.WalkFails(kit.Harness.FileSystem, elsewhere), kit.Harness.AnchorRegistryService);
        var dry = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
        var applied = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true)).Data))!;

        Assert.Equal(
            (HarnessExit.FileFailed, dry["request"]?.ToJsonString(), (string?)null),
            (applied["exitCode"]!.GetValue<int>(), applied["request"]?.ToJsonString(), applied["heldNow"]?.ToJsonString()));
        Assert.Equal((HarnessExit.FileFailed, (string?)null), (dry["exitCode"]!.GetValue<int>(), dry["heldNow"]?.ToJsonString()));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")));
    }

    /// <summary>
    /// A dry run of a deletion over a lock one of whose entries names a tree on this machine whose way the disk would not give
    /// ends at what its --apply meets first - its hold, whose take keys every entry - in that failure's own code (16), said once:
    /// nothing of the removal asked past it, so no line of the copies kept in the worktree, the worktree's own lock among them,
    /// says it again. Red where the dry run goes on past a failure met at its hold to ask the copies (AgentService.DryRemovalAsync).
    /// </summary>
    [Fact]
    public async Task ADeletionsDryRun_OverAnEntryWhoseTreeCannotBeKeyed_EndsAtItsHold_SaidOnce_NoCopiesAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;

        await using var after = await kit.Harness.RunLock.AcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "local", Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);

        var agents = kit.Harness.Agents(new RunLockTests.WalkFails(kit.Harness.FileSystem, elsewhere), kit.Harness.AnchorRegistryService);
        var failed = $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding "
            + "it by another spelling cannot be told from none";
        var dry = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
        var lines = dry["lines"]!.AsArray().Select(line => line!.GetValue<string>()).ToList();
        var said = string.Join("\n", lines.Prepend(dry["summary"]!.GetValue<string>()));

        Assert.Equal(HarnessExit.FileFailed, dry["exitCode"]!.GetValue<int>());
        Assert.Equal(1, (said.Length - said.Replace(failed, string.Empty, StringComparison.Ordinal).Length) / failed.Length);
        Assert.DoesNotContain(lines, line => line.StartsWith("whether a run is at work in the worktree cannot be told", StringComparison.Ordinal));
        Assert.Equal(failed, dry["heldUnread"]!.GetValue<string>());
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A copy a host keeps in an agent's worktree that git does not ignore is no work of the agent's: every read the fold makes
    /// of what the worktree changes leaves out what lies under each copy the walk of that family finds, so the dry run of the
    /// deletion folds the agent's own edit alone, as its --apply does - nothing of the copy lands in the main tree - and the copy
    /// goes with the worktree, removed by its family. Red where the fold reads the worktree's status whole
    /// (AgentFold.AgentChangedAsync), which folds the copy's files as the agent's.
    /// </summary>
    [Fact]
    public async Task AHostCopyInAnAgentsWorktreeGitDoesNotIgnore_IsNoWorkOfTheAgents_ForItsFold()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var copy = Path.Combine(worktree, "hosts", "repo");
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.StartsWith("dry run: deleting agent 'ag' of 'o1' folds 1 path(s), removes 0 and applies 0 row(s), ", dry.Message, StringComparison.Ordinal);

        var deleted = await kit.DeleteAsync("ag", apply: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.False(Directory.Exists(Path.Combine(kit.Main, "hosts")), "nothing of the copy is folded into the main tree");
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A copy a host keeps in an agent's worktree that the harness took over - git does not ignore it - is somebody's and goes
    /// with the worktree, and is no work of the agent's for the second look its repository's removal takes before any file
    /// goes either: that look leaves out what the walk found, as the checks did, so the --apply deletes the agent, nothing of
    /// the copy folded. Red where the agent repository's removal is handed no copies the walk found
    /// (WorktreeService.RemoveRepositoryAsync), whose second look then finds the copy as a change since the checks and keeps
    /// the worktree, or where that look leaves nothing out (WorktreeInspector.LookAgainAsync).
    /// </summary>
    [Fact]
    public async Task ATakenOverHostCopyInAnAgentsWorktreeGitDoesNotIgnore_GoesWithIt_NeverAChangeSinceTheChecks()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var copy = Path.Combine(worktree, "hosts", "repo");
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.AdoptionStopped, Token);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");

        var deleted = await kit.DeleteAsync("ag", apply: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.False(Directory.Exists(Path.Combine(kit.Main, "hosts")), "nothing of the copy is folded into the main tree");
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A copy a host keeps in an agent's worktree whose place a sync's write holds - in the record of the places of hosts'
    /// copies, never in the copy - is named by a dry run of the deletion made meanwhile, which is unfinished (21), and with
    /// <c>--json</c> its holder is in <c>heldNow</c> as that record holds it: <c>holds</c> <c>copy</c>, the copy's path, this
    /// process and the sync's command. Red where the copy's line carries nothing asked of that record
    /// (LocalSyncTransport.PlaceHeldBy), so its holder is asked of no lock that names it.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionNamesTheSyncWritingIntoAHostCopyInItsWorktree_AsTheRecordOfPlacesHoldsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var copy = Path.Combine(worktree, "hosts", "repo");
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        Directory.CreateDirectory(Path.Combine(copy, "empty"));
        JsonNode? dry = null;

        await kit.Harness.LocalTransport.RemoveEmptyDirectoriesAsync(
            copy,
            [new PrunedDirectory("empty", Hollow: true)],
            _ => dry ??= JsonNode.Parse(Assert.Single(kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true).GetAwaiter().GetResult().Data))!,
            Token);

        Assert.NotNull(dry);
        Assert.Equal(HarnessExit.Incomplete, dry["exitCode"]!.GetValue<int>());
        var holder = dry["heldNow"]!.AsArray().Single()!;
        Assert.Equal(
            ("copy", copy, "local", kit.Harness.Identity.CurrentId, SyncService.CommandName),
            (holder["holds"]!.GetValue<string>(), holder["path"]!.GetValue<string>(), holder["host"]!.GetValue<string>(), holder["processId"]!.GetValue<int>(), holder["command"]!.GetValue<string>()));
        Assert.StartsWith($"left the host copy '{copy}' kept in it: ", holder["said"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// What a removal stopped part way left aside of a copy a host keeps in an agent's worktree - git does not ignore it - is no
    /// work of the agent's either: the walk of that family claims the aside as it claims a copy, so the fold's dry run and its
    /// --apply fold the agent's own edit alone, nothing of the aside lands in the main tree, and the aside goes with the
    /// worktree, removed by its family. Red where the walk claims the copy alone (LocalSyncTransport.HostCopiesIn), which
    /// folds the aside's files as the agent's.
    /// </summary>
    [Fact]
    public async Task WhatAStoppedRemovalLeftAsideOfAHostCopyInAnAgentsWorktree_IsNoWorkOfTheAgents_ForItsFold()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var copy = Path.Combine(worktree, "hosts", "repo");
        await kit.Harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        Directory.Move(copy, RemovalAside.Of(copy));

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.StartsWith("dry run: deleting agent 'ag' of 'o1' folds 1 path(s), removes 0 and applies 0 row(s), ", dry.Message, StringComparison.Ordinal);

        var deleted = await kit.DeleteAsync("ag", apply: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.False(Directory.Exists(Path.Combine(kit.Main, "hosts")), "nothing of the aside is folded into the main tree");
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A directory of an agent's worktree that cannot be looked in may hold a copy a host keeps, none of the agent's work, so
    /// no read of what the worktree changes goes on past it: the fold's dry run and --apply, and the deletion's, are each
    /// refused in the code of a file failure the harness met (16), naming the directory and saying that nothing was written
    /// or removed - the agent live, its worktree and the main tree as they were. Red where the walk for the copies hosts keep
    /// in it is not asked (AgentFold.AgentChangedAsync), and the agent's work is folded with whatever the directory holds, or
    /// where its refusal is not said as the command's own (AgentService.TreeUnread), and ends it unsaid as the walk raised it.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfAnAgentsWorktreeThatCannotBeLookedIn_RefusesItsFoldAndDeletion_SayingNothingWasWritten()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "locked/c.txt", "kept\n");
        var locked = Path.Combine(worktree, "locked");
        var agents = kit.Harness.Agents(new WalkCannotLookIn(kit.Harness.FileSystem, locked), kit.Harness.AnchorRegistryService);

        var unread = $"what it changed cannot be read - '{locked}' could not be looked in: the disk would not let it be looked in.";

        foreach (var (apply, delete) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            var outcome = delete
                ? await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply, discardUncommitted: false, Token)
                : await agents.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply, Token);

            Assert.Equal(
                (HarnessExit.FileFailed, delete
                    ? $"Agent 'ag' of 'o1' was not deleted: {unread} Nothing was written or removed."
                    : $"Agent 'ag' of 'o1' was not folded: {unread} Nothing was written."),
                (outcome.ExitCode, outcome.Message));
        }

        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.Equal(("two\n", "kept\n"), (OrchestrationKit.Read(kit.Main, "b.txt"), OrchestrationKit.Read(worktree, "locked/c.txt")));
        Assert.False(Directory.Exists(Path.Combine(kit.Main, "locked")), "nothing of the worktree is folded");
    }

    /// <summary>
    /// A directory of an agent's worktree that cannot be looked in may hold a copy a host keeps, so seed-agent and
    /// rebase-agent - its dry run and its --apply - read nothing of the worktree past it either: each is refused in the code
    /// of a file failure the harness met (16), in its own words, naming the directory, and nothing is written or changed.
    /// Red where either's read of the worktree is not said as its own (AgentService.TreeUnread at seed-agent's weighing of
    /// the agent's own work, and at rebase-agent's measure of the move), and ends the command unsaid as the walk raised it.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfAnAgentsWorktreeThatCannotBeLookedIn_RefusesItsSeedAndRebase_EachInItsOwnWords()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "locked/c.txt", "kept\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var locked = Path.Combine(worktree, "locked");
        var agents = kit.Harness.Agents(new WalkCannotLookIn(kit.Harness.FileSystem, locked), kit.Harness.AnchorRegistryService);
        var unread = $"'{locked}' could not be looked in: the disk would not let it be looked in.";
        var first = kit.Record("ag").Base;

        var seeded = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"Agent 'ag' of 'o1' was not seeded: what it or the main tree holds cannot be read - {unread} Nothing was written."),
            (seeded.ExitCode, seeded.Message));

        foreach (var apply in new[] { false, true })
        {
            var moved = await agents.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply, Token);

            Assert.Equal(
                (HarnessExit.FileFailed, $"The base of agent 'ag' of 'o1' was not moved: what it holds cannot be read - {unread} Nothing was changed."),
                (moved.ExitCode, moved.Message));
        }

        Assert.Equal((AgentStates.Live, first), (kit.Record("ag").State, kit.Record("ag").Base));
        Assert.Equal(("two\nagent edit\n", "kept\n", "one\n"), (OrchestrationKit.Read(worktree, "b.txt"), OrchestrationKit.Read(worktree, "locked/c.txt"), OrchestrationKit.Read(worktree, "a.txt")));
    }

    /// <summary>
    /// A directory of another agent's worktree that cannot be looked in - under the worktrees root, on the floor of every
    /// agent's moves - keeps nothing from a seed of this agent: the walk of the main checkout for the copies hosts keep in it
    /// never goes into what the floor covers, each tree there read as its own, so the main tree's change is handed. Red where
    /// that walk enters the floor (LocalSyncTransport.HostCopiesInOff), which refuses the seed naming the other's directory.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfAnotherAgentsWorktreeThatCannotBeLookedIn_KeepsNothingFromASeed_TheMainCheckoutsWalkStaysOffItsFloor()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var other = await kit.CreateAgentAsync("other");
        OrchestrationKit.Write(other, "locked/c.txt", "kept\n");
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var agents = kit.Harness.Agents(new WalkCannotLookIn(kit.Harness.FileSystem, Path.Combine(other, "locked")), kit.Harness.AnchorRegistryService);

        var seeded = await agents.SeedAsync(kit.Main, "o1", "ag", empty: false, force: false, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal("one\nmain edit\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>
    /// A directory of the main checkout off the floor that cannot be looked in may hold a copy a host keeps, so create-agent
    /// hands nothing past it: it is refused in the code of a file failure the harness met (16), in its own words, naming the
    /// directory - nothing created, the place taken for the agent given back - and its line is recorded in the
    /// orchestrator's log as every other answer of it is. Red where create's read of the main tree is not said as its own
    /// (AgentService.CreateAsync, through TreeUnread), and ends the command unsaid and unrecorded as the walk raised it.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfTheMainCheckoutThatCannotBeLookedIn_RefusesCreateAgent_InItsOwnWords_Recorded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "locked/c.txt", "kept\n");
        var locked = Path.Combine(kit.Main, "locked");
        var agents = kit.Harness.Agents(new WalkCannotLookIn(kit.Harness.FileSystem, locked), kit.Harness.AnchorRegistryService);
        var said = $"Agent 'ag' of 'o1' was not created: what the main tree holds cannot be read - '{locked}' could not be looked in: the disk would not let it be "
            + "looked in. Nothing was created.";

        var created = await agents.CreateAsync(kit.Main, "o1", "ag", "model-b", false, null, Token);

        Assert.Equal((HarnessExit.FileFailed, said), (created.ExitCode, created.Message));
        Assert.Equal(
            (AgentService.CreateCommand, HarnessExit.Describe(HarnessExit.FileFailed)!.Name, HarnessExit.FileFailed, said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("o1")) is [.., var last] ? (last.Command, last.Outcome, last.ExitCode, last.Message) : default);
        Assert.Null(kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));
        Assert.False(Directory.Exists(kit.Layout.AgentDirectory("ag")));
        Assert.False(Directory.Exists(kit.Worktree("ag")));
    }

    /// <summary>
    /// A directory of the main checkout off the floor that cannot be looked in refuses refresh-agent, its dry run and its
    /// --apply alike, in the code of a file failure the harness met (16), in refresh's own words, naming the directory and
    /// saying nothing was copied - the dry run's --json answer in its own shape, that code and words its exit code and
    /// summary. Red where refresh's weighing catches a file failure alone (AgentService.RefreshAsync's WeighedAsync, through
    /// TreeUnread), and the walk's refusal ends it unsaid, the dry run's --json shape lost.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfTheMainCheckoutThatCannotBeLookedIn_RefusesRefreshAgent_InItsOwnWords_DryRunOrApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmain edit\n");
        OrchestrationKit.Write(kit.Main, "locked/c.txt", "kept\n");
        var locked = Path.Combine(kit.Main, "locked");
        var agents = kit.Harness.Agents(new WalkCannotLookIn(kit.Harness.FileSystem, locked), kit.Harness.AnchorRegistryService);
        var said = $"Agent 'ag' of 'o1' was not refreshed: what it or the main tree holds cannot be read - '{locked}' could not be looked in: the disk would not "
            + "let it be looked in. Nothing was copied.";

        var dry = await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: false, Token, json: true);
        var answer = JsonNode.Parse(Assert.Single(dry.Data))!;
        var applied = await agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply: true, Token);

        Assert.Equal((HarnessExit.FileFailed, HarnessExit.FileFailed), (dry.ExitCode, answer["exitCode"]!.GetValue<int>()));
        Assert.Equal(said, answer["summary"]!.GetValue<string>());
        Assert.Equal((HarnessExit.FileFailed, said), (applied.ExitCode, applied.Message));
        Assert.Equal("x\n", OrchestrationKit.Read(worktree, "docs/x.md"));
    }

    /// <summary>
    /// A closed agent whose worktree's removal did not finish, a directory of which cannot be looked in, is not finished by
    /// delete-agent run again: whether work was done in it since cannot be told past that directory, which may hold a copy a
    /// host keeps, so it is refused in the code of a file failure the harness met (16), in the finish's own words, naming
    /// the directory - nothing of the worktree removed, the agent still closed. Red where the finish's read of the worktree
    /// since its closing is not said as its own (AgentService.TreeUnread there), and ends it unsaid as the walk raised it.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfAClosedAgentsWorktreeThatCannotBeLookedIn_RefusesTheFinishOfItsDeletion_InItsOwnWords()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var closing = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);

        Assert.Equal(HarnessExit.Incomplete, (await closing.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);

        var closed = kit.Record("ag");

        Assert.Equal(AgentStates.Closed, closed.State);

        OrchestrationKit.Write(worktree, "locked/c.txt", "kept\n");
        var locked = Path.Combine(worktree, "locked");
        var agents = kit.Harness.Agents(new WalkCannotLookIn(kit.Harness.FileSystem, locked), kit.Harness.AnchorRegistryService);
        var was = $"Agent 'ag' of 'o1' was closed at {OrchestrationReports.Moment(closed.Closing!.At)} - its fold and rows are in the main tree, its evidence kept in "
            + $"'{kit.Layout.KeptEvidence("ag", closed.Closing.Evidence)}' - and its worktree's removal did not finish";

        var finished = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"{was}. What its worktree holds cannot be read now - '{locked}' could not be looked in: the disk would not let it be looked in - so whether "
                + $"work was done in it since cannot be told. Nothing of it was removed; run {OrchestrationReports.DeleteAgentLine("o1", "ag")} again once it can be read."),
            (finished.ExitCode, finished.Message));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.Equal("kept\n", OrchestrationKit.Read(worktree, "locked/c.txt"));
    }

    /// <summary>
    /// A closed agent's --apply takes its worktree - there, or gone since the closing - before it keeps anything again, so
    /// its dry run asks the lock for it: a run holding it refuses the dry run, exit 13, saying nothing in the request needs
    /// correcting, and is named on a <c>held now:</c> line.
    /// </summary>
    [Fact]
    public async Task AClosedAgentsDryRun_IsRefusedWhileARunHoldsItsWorktree_ThereOrGone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);

        await using (await HoldTheWorktreeAsync(kit, worktree))
        {
            var there = await kit.DeleteAsync("ag", apply: false);

            Assert.Equal(HarnessExit.Refused, there.ExitCode);
            Assert.EndsWith(TreeHolders.Blocked, there.Message, StringComparison.Ordinal);
            Assert.Contains(there.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        }

        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);

        await using (await HoldTheWorktreeAsync(kit, worktree))
        {
            var gone = await kit.DeleteAsync("ag", apply: false);

            Assert.Equal(HarnessExit.Refused, gone.ExitCode);
            Assert.EndsWith(TreeHolders.Blocked, gone.Message, StringComparison.Ordinal);
            Assert.Contains(gone.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A mutation worker a sweep still running holds is named by a dry run of the deletion, in its family's own words,
    /// and the dry run is unfinished - exit 21 - as its --apply is, which folds and closes and cannot finish the
    /// removal. With <c>--json</c> the sweep is in <c>heldNow</c>, as every holder that decides the code is:
    /// <c>holds</c> <c>copy</c>, the worker's path on this machine, its process, its run and since when as its claim
    /// records them, and <c>said</c> the line its family says of it - its claim names it, not the run lock, so only what
    /// a claim does not record, the command, the variant and where a leg stands, is null.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionNamesAMutationWorkerASweepHolds_AndIsUnfinished()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var worker = MutationWorkers.PathOf(worktree, new VariantKey("x86_64", "gcc", "debug", null), 1);
        await kit.Harness.LocalTransport.CreateRootAsync(worker, CopyMark.Complete, Token);
        var sweep = RunId.New();
        var claims = new DirectoryClaims(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.Identity, MutationWorkers.Claims("check-mutations"));
        claims.Claim(worker, sweep, LockForce.Unoffered);
        var claim = claims.Owner(worker)!;

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.EndsWith(TreeHolders.RemovalHeld, dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"left the mutation worker '{worker}' kept in it: a sweep still running holds it: ", StringComparison.Ordinal));

        var answered = await CliRunner.RunAsync(["delete-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Incomplete, answered.ExitCode);
        var document = JsonNode.Parse(answered.StandardOutput.TrimEnd())!;
        Assert.Equal("sound", document["request"]!.GetValue<string>());
        var holder = document["heldNow"]!.AsArray().Single()!;
        Assert.Equal("copy", holder["holds"]!.GetValue<string>());
        Assert.Equal(worker, holder["path"]!.GetValue<string>());
        Assert.Equal("local", holder["host"]!.GetValue<string>());
        Assert.Equal(kit.Harness.Identity.CurrentId, holder["processId"]!.GetValue<int>());
        Assert.Equal(sweep.Value, holder["run"]!.GetValue<string>());
        Assert.Equal(claim.TakenUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), holder["since"]!.GetValue<string>());
        Assert.Null(holder["variant"]);
        Assert.Null(holder["command"]);
        Assert.Null(holder["standing"]);
        Assert.Null(holder["ahead"]);
        var said = holder["said"]!.GetValue<string>();
        Assert.StartsWith($"left the mutation worker '{worker}' kept in it: a sweep still running holds it: ", said, StringComparison.Ordinal);
        Assert.Contains($"run {sweep.Value}", said, StringComparison.Ordinal);
        Assert.Contains(said, document["lines"]!.AsArray().Select(line => line!.GetValue<string>()));

        var applied = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Incomplete, applied.ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// A directory in the worktree's slot for leg copies, or for mutation workers, that no sync made is nobody's the
    /// harness may remove and keeps nothing: the --apply deletes it with the worktree. So the dry run says it in its
    /// family's words and holds nothing over it - exit 0, as its --apply's is, which then deletes the agent and the
    /// worktree with both directories in it, each said to have gone with it as what its family calls one.
    /// </summary>
    [Fact]
    public async Task DirectoriesNoSyncMadeInTheWorktreesSlots_AreOnlySaid_AndItsDryRunExitsAsItsApplyDoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var legCopy = LegCopies.PathOf(worktree, variant);
        var worker = MutationWorkers.PathOf(worktree, variant, 1);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(legCopy).FullName, "main.c"), "int main;");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(worker).FullName, "main.c"), "int main;");

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.Contains(dry.Details!, line => line.StartsWith($"left '{legCopy}', named as a leg copy kept in it: ", StringComparison.Ordinal));
        Assert.Contains(dry.Details!, line => line.StartsWith($"left '{worker}', named as a mutation worker kept in it: ", StringComparison.Ordinal));

        var answered = await CliRunner.RunAsync(["delete-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(0, answered.ExitCode);
        Assert.Empty(JsonNode.Parse(answered.StandardOutput.TrimEnd())!["heldNow"]!.AsArray());

        var deleted = await kit.DeleteAsync("ag", apply: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.False(Directory.Exists(worktree));
        Assert.Contains($"  '{legCopy}', named as a leg copy though nothing says the harness made it, went with it", deleted.Details!);
        Assert.Contains($"  '{worker}', named as a mutation worker though nothing says the harness made it, went with it", deleted.Details!);
    }

    /// <summary>
    /// Copies kept in the worktree that cannot be looked for - its leg copies, or its mutation workers - keep every
    /// --apply's removal from finishing until that is put right: the --apply folds and closes the agent and leaves the
    /// removal, exit 21. Its dry run answers as that --apply does - exit 21, its request standing as that one's does, null, for
    /// the disk that would not give them is nothing a request corrects, its last line saying the removal could not be finished
    /// over what is said above - and names no holder, for nobody could tell one: never the words that a run or a sweep holds a
    /// copy, and in its document, as in the --apply's, heldNow null and the slot in heldUnread, never an empty heldNow that says
    /// nobody holds any. Red where such a request is said to be refused (DryRuns.Answer), or the slot is left out of what could
    /// not be told (TreeHeld.Untold).
    /// </summary>
    /// <param name="slotName">The slot that cannot be listed.</param>
    /// <param name="said">How the dry run's line about it starts.</param>
    [Theory]
    [InlineData(HarnessLayout.LegsDirectoryName, "the leg copies kept in it could not be removed: ")]
    [InlineData(HarnessLayout.MutationsDirectoryName, "the mutation workers kept in it could not be removed: ")]
    public async Task CopiesKeptInTheWorktreeThatCannotBeLookedFor_LeaveTheRemovalUnfinished_InTheDryRunAsInTheApply(string slotName, string said)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var slot = Directory.CreateDirectory(Path.Combine(worktree, slotName)).FullName;
        var agents = kit.Harness.Agents(new CannotList(kit.Harness.FileSystem, slot, denied: false), kit.Harness.AnchorRegistryService);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.StartsWith("dry run: deleting agent 'ag' of 'o1' folds 1 path(s)", dry.Message, StringComparison.Ordinal);
        Assert.EndsWith(Unremovable, dry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("holds a copy", dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith(said, StringComparison.Ordinal));
        Assert.DoesNotContain(dry.Details!, line => line.StartsWith("held now:", StringComparison.Ordinal));

        var document = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        Assert.Equal(HarnessExit.Incomplete, document["exitCode"]!.GetValue<int>());
        Assert.Null(document["request"]);
        Assert.Null(document["heldNow"]);
        Assert.StartsWith(said, document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty(Assert.IsType<AgentVerbFacts>(dry.Facts).Refusals);
        Assert.Empty(document["refusals"]!.AsArray());

        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var answered = JsonNode.Parse(Assert.Single(applied.Data))!;

        Assert.Null(answered["heldNow"]);
        Assert.StartsWith(said, answered["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);

        // What stopped the removal, said once though the look at who holds them meets it again.
        Assert.Equal(2, applied.Message.Split("the disk would not say").Length);

        Assert.Equal((HarnessExit.Incomplete, (RequestStanding?)null), (applied.ExitCode, Assert.IsType<AgentVerbFacts>(applied.Facts).Standing));
        Assert.StartsWith("Agent 'ag' of 'o1' is closed and not deleted yet: ", applied.Message, StringComparison.Ordinal);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// A mutation worker a sweep holds, ranked first, beside one whose marker does not hold what the harness writes is no wait,
    /// by the one rule of whether the copies kept in a worktree wait or stop (WorkersGone.Waits, WorkersGone.Stop): delete-worktree
    /// refuses it 13 telling the caller to wait and to put the other right, no cause a caller waits on; delete-agent's dry run
    /// and its --apply leave the removal unfinished (21) over what cannot be removed as it stands, the dry run's request
    /// refused, neither a wait either. Red where delete-worktree reads the held one alone and tells the caller to wait
    /// (WorktreeService.Kept).
    /// </summary>
    [Fact]
    public async Task AHeldWorkerRankedFirst_BesideOneWhoseMarkerDoesNotRead_IsNoWait_ForDeleteWorktreeAsForDeleteAgent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var held = MutationWorkers.PathOf(worktree, variant, 1);
        var damaged = MutationWorkers.PathOf(worktree, variant, 2);
        await kit.Harness.LocalTransport.CreateRootAsync(held, CopyMark.Complete, Token);
        await kit.Harness.LocalTransport.CreateRootAsync(damaged, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(damaged, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");
        new DirectoryClaims(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.Identity, MutationWorkers.Claims("check-mutations"))
            .Claim(held, RunId.New(), LockForce.Unoffered);

        // Asked as its agent's deletion asks it, for a live agent's worktree is refused to anyone else before any copy is asked of.
        var worktreeRefused = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token);
        var dry = await kit.DeleteAsync("ag", apply: false);
        var applied = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (worktreeRefused.Outcome.ExitCode, worktreeRefused.Outcome.Cause));
        Assert.StartsWith($"Worktree 'o1/ag' was not deleted: a mutation worker kept in it is in use - '{held}': ", worktreeRefused.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(". Wait for it to end, and put right what else keeps it, said above, ", worktreeRefused.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.Incomplete, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused),
            (dry.ExitCode, dry.Cause, Assert.IsType<AgentVerbFacts>(dry.Facts).Standing));
        Assert.EndsWith(Unremovable, dry.Message, StringComparison.Ordinal);
        Assert.Equal((HarnessExit.Incomplete, OutcomeCause.None), (applied.ExitCode, applied.Cause));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(Directory.Exists(held));
        Assert.True(Directory.Exists(damaged));
    }

    /// <summary>
    /// A mutation worker whose marker cannot be read is not told from one a sync made, so no removal takes it until it
    /// can be told: the --apply folds and closes the agent and leaves the removal, exit 21. Its dry run answers as that
    /// --apply does - exit 21, its request refused, its last line saying the removal could not be finished over what is
    /// said above - and names no holder: whether a sweep holds the worker cannot be told, which heldUnread says, heldNow null.
    /// </summary>
    [Fact]
    public async Task AMutationWorkerWhoseMarkerCannotBeRead_LeavesTheRemovalUnfinished_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var worker = MutationWorkers.PathOf(worktree, new VariantKey("x86_64", "gcc", "debug", null), 1);
        await kit.Harness.LocalTransport.CreateRootAsync(worker, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.EndsWith(Unremovable, dry.Message, StringComparison.Ordinal);
        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"left the mutation worker '{worker}' kept in it: ", StringComparison.Ordinal)
                && line.EndsWith("removes it once nothing stops it", StringComparison.Ordinal));
        Assert.DoesNotContain(dry.Details!, line => line.StartsWith("held now:", StringComparison.Ordinal));

        var answered = await CliRunner.RunAsync(["delete-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Incomplete, answered.ExitCode);
        var document = JsonNode.Parse(answered.StandardOutput.TrimEnd())!;
        Assert.Equal("refused", document["request"]!.GetValue<string>());
        Assert.Null(document["heldNow"]);
        Assert.StartsWith($"left the mutation worker '{worker}' kept in it: ", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);

        // Refused for what no measure typed - a copy its removal cannot take - which is something else than a conflict.
        Assert.Equal([RefusalKind.Other], Assert.IsType<AgentVerbFacts>(dry.Facts).Refusals);
        Assert.Equal(["other"], document["refusals"]!.AsArray().Select(reason => reason!.GetValue<string>()));

        var applied = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Incomplete, applied.ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// A leg copy a run holds is named where the mutation workers beside it could not be looked for - a slot the disk would not
    /// list, a place the look could not see past - by the dry run as by the --apply: in heldNow, what could not be told in
    /// heldUnread beside it, each said once. The dry run ends as the --apply does, incomplete (21) over the disk and refused over
    /// the place (13), naming it. Red where the leg copies are asked of only once the workers were told, or past where the removal
    /// ends not at all (WorktreeService.RemoveCopiesAsync), where a place escapes the dry run, or where a reason drops the holder named
    /// (OrchestrationReports.Document).
    /// </summary>
    /// <param name="place">Whether a place could not be seen past; else the disk would not list the slot.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegCopyARunHolds_BesideWorkersThatCannotBeLookedFor_IsNamedBesideWhyTheyCannot(bool place)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var slot = Directory.CreateDirectory(Path.Combine(worktree, HarnessLayout.MutationsDirectoryName)).FullName;
        var leg = LegCopies.PathOf(worktree, new VariantKey("x86_64", "gcc", "debug", null));
        await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
        var run = RunId.New();
        await using var held = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "local", Tree = leg, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
            Token));
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(IFileSystem.EnumerateDirectories), slot);
        var agents = kit.Harness.Agents(place ? untold : new CannotList(kit.Harness.FileSystem, slot, denied: false), kit.Harness.AnchorRegistryService);

        foreach (var apply in new[] { false, true })
        {
            var answered = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply, discardUncommitted: false, Token, json: true);
            var document = JsonNode.Parse(Assert.Single(answered.Data))!;
            var why = document["heldUnread"]!.GetValue<string>();

            Assert.Equal((place ? HarnessExit.Refused : HarnessExit.Incomplete, place), (answered.ExitCode, answered.Untold is not null));
            Assert.Equal((leg, run.Value), (document["heldNow"]![0]!["path"]!.GetValue<string>(), document["heldNow"]![0]!["run"]!.GetValue<string>()));
            Assert.Single(document["heldNow"]!.AsArray());
            Assert.StartsWith(
                place ? "which copies kept in it a run or a sweep holds cannot be told: " : "the mutation workers kept in it could not be removed: ",
                why,
                StringComparison.Ordinal);

            if (apply)
            {
                Assert.Equal(2, answered.Message.Split(place ? KnownCauses.Refusal(untold.Raised[0]).Message.TrimEnd('.') : "the disk would not say").Length);
            }
            else
            {
                Assert.Contains(why, answered.Details!);
            }

            Assert.Equal(apply ? AgentStates.Closed : AgentStates.Live, kit.Record("ag").State);
        }
    }

    /// <summary>
    /// A dry run of a deletion whose rows need a consent nobody gave is refused for that consent, exit 13, request
    /// needs-consent, whatever is kept in the worktree that the removal could not take: its --apply is refused before it
    /// goes anywhere near the removal, so the dry run never says it would go as far as that.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionThatNeedsAConsent_AndKeepsCopiesItCannotRemove_IsRefusedForTheConsent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main,
            new Core.Anchors.AnchorWriteRequest("D-TEST-AGENT-ROW", "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" },
            dryRun: false,
            Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", "D-TEST-AGENT-ROW", new Dictionary<string, string>(Row) { ["closing"] = "another plan" });
        var slot = Directory.CreateDirectory(Path.Combine(worktree, HarnessLayout.LegsDirectoryName)).FullName;
        var agents = kit.Harness.Agents(new CannotList(kit.Harness.FileSystem, slot, denied: false), kit.Harness.AnchorRegistryService);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.EndsWith("the line 'to do it:' above is the command that does it", dry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("could not finish it", dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith("the leg copies kept in it could not be removed: ", StringComparison.Ordinal));

        var document = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        Assert.Equal(HarnessExit.Refused, document["exitCode"]!.GetValue<int>());
        Assert.Equal("needs-consent", document["request"]!.GetValue<string>());
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A dry run of a deletion whose rows need a consent nobody gave, and that a run also holds the worktree, is refused
    /// with both said: the consent's own words and lines, and the one sentence that a run also holds what --apply needs -
    /// never the words that nothing in the request needs correcting.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionThatNeedsAConsentAndIsHeld_SaysBoth()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main,
            new Core.Anchors.AnchorWriteRequest("D-TEST-AGENT-ROW", "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" },
            dryRun: false,
            Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", "D-TEST-AGENT-ROW", new Dictionary<string, string>(Row) { ["closing"] = "another plan" });

        await using var held = await HoldTheWorktreeAsync(kit, worktree);

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.EndsWith(TreeHolders.AlsoHeld, dry.Message, StringComparison.Ordinal);
        Assert.EndsWith("the line 'to do it:' above is the command that does it. " + TreeHolders.AlsoHeld, dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith("to do it: ", StringComparison.Ordinal));
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        Assert.DoesNotContain("nothing in this request needs correcting", dry.Message, StringComparison.Ordinal);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// Where the worktrees root is a link - as it is where the worktrees are kept on another disk - a run in the agent's
    /// worktree holds its leg copy as git spells that worktree, every link followed, while the deletion reaches the copy
    /// through the link: the lock keys both spellings alike, so the dry run names the run and is unfinished, exit 21, as
    /// its --apply is, which closes the agent and leaves the copy where the run works in it.
    /// </summary>
    [Fact]
    public async Task ALegCopyARunHoldsThroughALinkedWorktreesRoot_LeavesTheDeletionUnfinished_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var (kit, worktree) = await ThroughALinkedRootAsync(temp, elsewhere);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var copy = await LegCopyAsync(kit, Path.Combine(worktree, HarnessLayout.LegsDirectoryName, "357e24c"));
        var run = RunId.New();

        await using var held = await HoldTheCopyAsync(kit, kit.Harness.FileSystem.ResolveLinks(copy), run);

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.EndsWith(TreeHolders.RemovalHeld, dry.Message, StringComparison.Ordinal);
        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"left the leg copy '{copy}' kept in it: a run still running holds it: ", StringComparison.Ordinal)
                && line.Contains($"run {run.Value}", StringComparison.Ordinal));

        var applied = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Incomplete, applied.ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "the copy a run works in was removed");
    }

    /// <summary>
    /// delete-worktree refuses a live agent's worktree, exit 13, naming the delete-agent that deletes it with the agent,
    /// and removes nothing: deleting it alone would leave a live agent whose worktree is gone. delete-agent, which deletes
    /// it through the same removal, is never refused by that, and the agent closes with its worktree gone.
    /// </summary>
    [Fact]
    public async Task DeleteWorktree_RefusesALiveAgentsWorktree_NamingDeleteAgent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var worktree = kit.Worktree("ag");

        var refused = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: true, discardUncommitted: true, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'o1/ag' is the worktree of agent 'ag' of orchestrator 'o1', which is live, and is deleted with the agent: "
            + $"'{Core.Hosts.ToolPackage.Command} delete-agent o1 ag' says what deleting it keeps and removes, and with --apply deletes it, its evidence and "
            + "transcripts kept. Nothing was deleted; --force deletes the worktree anyway, leaving the agent's record naming a worktree that is gone.",
            refused.Outcome.Message);
        Assert.True(Directory.Exists(Path.Combine(worktree, ".git")));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);

        var deleted = await kit.DeleteAsync("ag", apply: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(worktree));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
    }

    /// <summary>
    /// --force deletes a live agent's worktree all the same, as the remedies that name it ask; a closed agent's worktree is
    /// no live agent's and is deleted unforced; and an agent's record that cannot be read refuses the deletion, since
    /// whether the agent is live cannot be told.
    /// </summary>
    [Fact]
    public async Task DeleteWorktree_OfAnAgentsWorktree_IsForcedThrough_DeletedOnceClosed_AndRefusedOverAnUnreadableRecord()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("forced");
        await kit.CreateAgentAsync("closed");
        await kit.CreateAgentAsync("unread");

        var forced = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/forced", force: true, deleteEvidence: false, cancellationToken: Token);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(kit.Worktree("forced")));

        kit.Harness.OrchestrationStore.WriteAgent(kit.Layout, kit.Record("closed") with
        {
            State = AgentStates.Closed,
            Abandoned = false,
            Closing = new AgentClosing { At = DateTimeOffset.UtcNow, Evidence = string.Empty, Stamp = "1:1", Held = [] },
        });
        var closed = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/closed", force: false, deleteEvidence: true, discardUncommitted: true, cancellationToken: Token);

        Assert.True(closed.Succeeded, closed.Outcome.Message);
        Assert.False(Directory.Exists(kit.Worktree("closed")));

        File.WriteAllText(kit.Layout.AgentRecordFile("unread"), "{ not a record");
        var unread = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/unread", force: false, deleteEvidence: true, discardUncommitted: true, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, unread.Outcome.ExitCode);
        Assert.StartsWith("Whether worktree 'o1/unread' is the worktree of a live agent of orchestrator 'o1' cannot be told: ", unread.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            $"Nothing was deleted: a live agent's worktree is deleted with the agent, by '{Core.Hosts.ToolPackage.Command} delete-agent o1 unread'; put its record right, "
            + "or pass --force to delete the worktree anyway.",
            unread.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.Combine(kit.Worktree("unread"), ".git")));
    }

    /// <summary>
    /// delete-worktree asks the lock for a leg copy kept in the worktree as the lock keys it, links followed: where the
    /// worktrees root is a link and a run holds the copy as git spells the worktree, the deletion is refused, exit 13,
    /// naming the run, and removes nothing.
    /// </summary>
    [Fact]
    public async Task DeleteWorktree_IsRefusedForALegCopyARunHoldsThroughALinkedWorktreesRoot()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var (kit, worktree) = await ThroughALinkedRootAsync(temp, elsewhere);
        var copy = await LegCopyAsync(kit, Path.Combine(worktree, HarnessLayout.LegsDirectoryName, "357e24c"));
        var run = RunId.New();

        await using var held = await HoldTheCopyAsync(kit, kit.Harness.FileSystem.ResolveLinks(copy), run);

        var refused = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: true, asItsAgent: true, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'o1/ag' was not deleted: a leg copy kept in it is in use - '{copy}': a run still running holds it: ",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"run {run.Value}", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "the copy a run works in was removed");
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// A sweep of the agent's worktree that has made no worker yet holds its key inside it, and no copy there says so: the dry
    /// run of the deletion names the sweep and is unfinished, and the --apply, which holds the worktree for its own run, closes
    /// the agent and leaves the removal to it, naming the sweep alone - never the deletion's own hold - and once the sweep has
    /// ended, run again it goes through. Red where the removal asks nothing of the worktree's own run lock, where the dry run
    /// leaves the sweep unsaid, or where the deletion meets the hold of the run that asked for it (LockRequest.Within).
    /// </summary>
    [Fact]
    public async Task ASweepOfTheWorktreeThatHasMadeNoWorkerYet_LeavesTheDeletionUnfinished_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var sweep = MutationWorkers.SweepLock(Core.Hosts.HostId.Local, worktree, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        const string Said = "a run or a sweep is at work in the worktree: ";

        await using (HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token)))
        {
            var dry = await kit.DeleteAsync("ag", apply: false);

            Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
            Assert.EndsWith(TreeHolders.RemovalHeld, dry.Message, StringComparison.Ordinal);
            Assert.Contains($"run {sweep.RunId.Value}", Assert.Single(dry.Details!, line => line.StartsWith(Said, StringComparison.Ordinal)), StringComparison.Ordinal);

            var applied = await kit.DeleteAsync("ag", apply: true);

            Assert.Equal(HarnessExit.Incomplete, applied.ExitCode);
            Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
            Assert.Contains($"run {sweep.RunId.Value}", applied.Message, StringComparison.Ordinal);
            Assert.Equal(sweep.Tree, Assert.Single(Assert.IsType<AgentVerbFacts>(applied.Facts).Holders!.Holders).Path);
            Assert.True(Directory.Exists(worktree));
        }

        var finished = await kit.DeleteAsync("ag", apply: true);

        Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A sweep this machine runs on a host holds its key in the host's copy of the worktree - one more copy in that copy's
    /// .m - and removing the copy takes everything in it: the dry run names the sweep on a <c>held now:</c> line
    /// and is unfinished, exit 21, as its --apply is, which closes the agent and leaves the copy recorded without asking
    /// the host to remove a copy the sweep works in. With <c>--json</c> the sweep is in <c>heldNow</c>, holding a copy, for both:
    /// red where an --apply that had written of its own names nobody (AgentService.HeldNowAsync).
    /// </summary>
    [Fact]
    public async Task ASweepInAHostsCopyOfTheWorktree_LeavesTheDeletionUnfinished_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new Core.Configuration.HostsConfig { Ssh = { ["pi"] = new Core.Configuration.SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + WorktreeAddress.Nested("o1", "ag").CopyName;
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        record.Claim(layout, new HostCopyEntry(WorktreeAddress.Nested("o1", "ag").CopyName, "ssh pi", copy, worktree));
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));
        var sweep = MutationWorkers.SweepLock(Core.Hosts.HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        var attempt = await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token);

        await using var swept = HeldLock.Of(attempt);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.EndsWith(TreeHolders.RemovalHeld, dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{sweep.Tree}' on ssh pi is held by ", StringComparison.Ordinal));

        var document = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;
        var holder = document["heldNow"]!.AsArray().Single()!;

        Assert.Equal("sound", document["request"]!.GetValue<string>());
        Assert.Equal("copy", holder["holds"]!.GetValue<string>());
        Assert.Equal(sweep.Tree, holder["path"]!.GetValue<string>());
        Assert.Equal("ssh pi", holder["host"]!.GetValue<string>());
        Assert.Equal("check-mutations", holder["command"]!.GetValue<string>());

        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, applied.ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.Equal(sweep.Tree, Assert.Single(Assert.IsType<AgentVerbFacts>(applied.Facts).Holders!.Holders).Path);
        Assert.Contains(applied.Details!, line => line.Contains($"ssh pi: its copy at '{copy}' stays, and is still recorded: '{copy}' on ssh pi is held by ", StringComparison.Ordinal));
        Assert.Single(record.Of(layout, WorktreeAddress.Nested("o1", "ag").CopyName));
    }

    /// <summary>
    /// A deletion whose lock file and record of the copies hosts keep both do not read: its --apply, refused at its hold, says
    /// in heldUnread what its dry run says - of a live agent, one that only reads, a closed one and a live one whose worktree is
    /// gone, the lock, then which copies hosts keep of the worktree; of a closed agent's directory that is no git worktree any more, whose dry run and hold ask
    /// the trees alone, the lock alone, no record named - in the lock's own code (13), heldNow null and its request refused,
    /// the agent left as it was. Red where any one of those --applies reads at its hold other than its dry run reads
    /// (AgentService.HoldAsync, AgentService.AtHold, each verb's site).
    /// </summary>
    /// <param name="state">What the agent is: live, reading, closed, husk or gone.</param>
    [Theory]
    [InlineData("live")]
    [InlineData("reading")]
    [InlineData("closed")]
    [InlineData("husk")]
    [InlineData("gone")]
    public async Task ADeletionWhoseLockAndRecordOfHostCopiesDoNotRead_IsAnsweredAtItsHold_AsItsDryRunIs(string state)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (state == "reading")
        {
            await kit.CreateReadingAgentAsync("ag");
        }
        else
        {
            var worktree = await kit.CreateAgentAsync("ag");

            if (state is "closed" or "husk")
            {
                OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
                var closing = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
                Assert.Equal(HarnessExit.Incomplete, (await closing.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
            }

            if (state == "husk")
            {
                Directory.Delete(Path.Combine(worktree, ".git"), recursive: true);
            }

            if (state == "gone")
            {
                Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
            }
        }

        var was = kit.Record("ag").State;
        var agents = WithHostCopies(kit, kit.Harness.FileSystem);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        UnreadableHostCopies(kit);
        File.WriteAllText(layout.LockFile, "not the lock");
        var locked = Assert.Throws<HarnessException>(() => kit.Harness.RunLock.Read(layout)).Message.TrimEnd('.');

        var discard = state == "gone";
        var dry = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discard, Token, json: true)).Data))!;
        var applied = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discard, Token, json: true)).Data))!;

        foreach (var document in new[] { dry, applied })
        {
            Assert.Equal((HarnessExit.Refused, "refused"), (document["exitCode"]!.GetValue<int>(), document["request"]!.GetValue<string>()));
            Assert.Null(document["heldNow"]);

            if (state == "husk")
            {
                // Its dry run and its hold ask the trees alone, so the record is no part of what could not be told.
                Assert.Equal(locked, document["heldUnread"]!.GetValue<string>());
            }
            else
            {
                Assert.StartsWith($"{locked}; which copies hosts keep of it cannot be told: ", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
            }
        }

        Assert.Equal(dry["heldUnread"]!.GetValue<string>(), applied["heldUnread"]!.GetValue<string>());
        Assert.Equal(was, kit.Record("ag").State);
    }

    /// <summary>
    /// A closed agent's directory that is no git worktree any more is refused for itself before its hold - every --apply of it
    /// leaves the removal unfinished - so over a lock file the disk would not give, its --apply answers as its dry run does: the
    /// lock's own code (16), heldUnread the lock, heldNow null, and its request refused, never the null a sound request's would
    /// be; its --apply says it is refused for itself in its own words, never to run it again once the lock file can be read, which
    /// would meet that refusal still; with the lock read again, its --apply's request stays refused beside the 21 every --apply of
    /// it ends in, as its dry run's does. Red where the hold weighs a husk's request as a sound one's (HoldersMet.Standing), or
    /// says a husk's --apply waits only for the lock file (AgentService.HoldAsync).
    /// </summary>
    [Fact]
    public async Task AHuskOverALockTheDiskWouldNotGive_IsRefusedForItself_DryRunAndApplyAlike()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var closing = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await closing.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Directory.Delete(Path.Combine(worktree, ".git"), recursive: true);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "[]\n");
        var disk = new Held(kit.Harness.FileSystem, layout.LockFile, denied: true);
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        var locked = Assert.Throws<HarnessException>(() => new RunLock(disk, kit.Harness.Output, kit.Harness.Identity, kit.Harness.HostCopyRecord).Read(layout));

        var dry = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
        var applied = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true)).Data))!;

        Assert.Equal(HarnessExit.FileFailed, locked.ExitCode);

        foreach (var document in new[] { dry, applied })
        {
            Assert.Equal((HarnessExit.FileFailed, "refused"), (document["exitCode"]!.GetValue<int>(), (string?)document["request"]));
            Assert.Null(document["heldNow"]);
            Assert.Equal(locked.Message.TrimEnd('.'), document["heldUnread"]!.GetValue<string>());
        }

        var summary = applied["summary"]!.GetValue<string>();

        Assert.StartsWith($"{ReportText.Sentence(locked.Message)} Nothing was changed; the request is refused for itself all the same: ", summary, StringComparison.Ordinal);
        Assert.Contains("is no longer a git worktree - it holds no .git of its own", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("run it again once the lock file can be read", summary, StringComparison.Ordinal);

        var left = JsonNode.Parse(Assert.Single((await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true)).Data))!;

        Assert.Equal((HarnessExit.Incomplete, "refused"), (left["exitCode"]!.GetValue<int>(), (string?)left["request"]));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>
    /// A closed agent's directory that is no git worktree any more, held by a run: its request is refused for itself before the
    /// hold, so the run is not all that is in the way and waiting for it is no answer - its dry run and its --apply are both
    /// refused (13), request refused, the run in heldNow, and neither carries the held lock's cause; the --apply says the
    /// directory's own words and the one sentence that a run also holds what it needs, the run on the same 'held now:' line its dry
    /// run names it on, writing nothing. Red where the hold carries the held lock's cause whatever the request stood as before it
    /// (AgentService.HoldAsync, AgentService.HoldersMet.RefusedForItself) - a refused request under a wait's cause.
    /// </summary>
    [Fact]
    public async Task AHuskARunHolds_IsRefusedForItself_DryRunAndApplyAlike_WithNothingToWaitFor()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var closing = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await closing.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Directory.Delete(Path.Combine(worktree, ".git"), recursive: true);
        var agents = kit.Harness.AgentService;
        var run = RunId.New();
        CommandOutcome dry, applied;
        JsonNode dryDocument, appliedDocument;

        await using (HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "local", Tree = worktree, Scope = LockScope.TreeExclusive, RunId = run, Command = "test" },
            Token)))
        {
            dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
            applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);
            dryDocument = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
            appliedDocument = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true)).Data))!;
        }

        var left = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);
        var heldNow = Assert.Single(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));

        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (dry.ExitCode, dry.Cause));
        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (applied.ExitCode, applied.Cause));
        Assert.EndsWith(TreeHolders.AlsoHeld, dry.Message, StringComparison.Ordinal);

        // The --apply's own words are those of the --apply the run no longer holds off, which ends 21 as every --apply of it does.
        Assert.Equal(HarnessExit.Incomplete, left.ExitCode);
        Assert.Equal($"{left.Message.TrimEnd('.')}. {TreeHolders.AlsoHeld}", applied.Message);
        Assert.Equal([heldNow, applied.Details![^1]], applied.Details);
        Assert.StartsWith("log ", applied.Details[^1], StringComparison.Ordinal);

        foreach (var document in new[] { dryDocument, appliedDocument })
        {
            Assert.Equal((HarnessExit.Refused, "refused"), (document["exitCode"]!.GetValue<int>(), (string?)document["request"]));
            Assert.Equal(run.Value, Assert.Single(document["heldNow"]!.AsArray())!["run"]!.GetValue<string>());
        }

        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>
    /// A deletion whose removal stopped after it wrote - the mutation workers kept in its worktree could not be looked for -
    /// while an entry of the lock, which reads, names a tree on this machine whose way the disk would not give by then, keeps
    /// its own end: incomplete (21), applied, that failure said once in its summary after what stopped it and named in
    /// heldUnread - never ended in the failure's own code with what it wrote unsaid. Red where the reading of who holds after
    /// the stop raises the failure (TreeHolders.Read, TreeHeld.Failed).
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseRemovalStopped_BesideAnEntryWhoseTreeCannotBeKeyed_KeepsItsOwnEnd()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var slot = Directory.CreateDirectory(Path.Combine(worktree, HarnessLayout.MutationsDirectoryName)).FullName;
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        await using var held = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "local", Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token));
        var agents = kit.Harness.Agents(new KeyedUntilListed(kit.Harness.FileSystem, slot, elsewhere), kit.Harness.AnchorRegistryService);
        var failed = $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding "
            + "it by another spelling cannot be told from none";

        var answered = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;
        var summary = document["summary"]!.GetValue<string>();

        Assert.Equal((HarnessExit.Incomplete, true), (answered.ExitCode, document["applied"]!.GetValue<bool>()));
        Assert.Equal(1, (summary.Length - summary.Replace(failed, string.Empty, StringComparison.Ordinal).Length) / failed.Length);
        Assert.Contains(failed, document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A reading agent whose tree is gone takes no hold, so once its removal stops - git would not remove the ref that keeps the
    /// commit it stood on alive, 20 - nothing asks the lock of its tree, as its dry run asks the lock nothing of a tree gone: a
    /// lock file that does not read is no part of its answer - its request null as the removal's failure has it, heldUnread
    /// null, its summary naming no lock. Red where the stopped deletion asks the lock for a tree it never took
    /// (AgentService.HeldNowAsync), or asks the worktree's own lock of a tree gone (WorktreeService.OwnLockAsked).
    /// </summary>
    [Fact]
    public async Task AReadingAgentWhoseTreeIsGone_WhoseRemovalStopped_AsksTheLockNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);

        // git takes a ref by its lock file, so one that stands keeps it from removing that ref.
        var kept = WorktreeKeepalive.BaseRef("o1/ag");
        await kit.GitAsync(kit.Main, "update-ref", kept, "HEAD");
        File.WriteAllText(Path.Combine(kit.Main, ".git", kept.Replace('/', Path.DirectorySeparatorChar) + ".lock"), string.Empty);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "not the lock");

        var answered = await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(answered.Data))!;

        Assert.Equal(HarnessExit.FileFailed, answered.ExitCode);
        Assert.Null(document["request"]);
        Assert.Null(document["heldUnread"]);
        Assert.DoesNotContain(layout.LockFile, document["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A reading agent whose tree is gone takes no tree at its hold, so what the reading of who holds the copies hosts keep of it
    /// meets in the repository's lock - this machine's record of the holds on hosts' copies has nowhere to be kept - is met at its
    /// removal, its first write: its dry run goes on to that removal and ends as its --apply does, in the removal's own code (13),
    /// its request refused, that failure in heldUnread, the dry run saying it on a line and its --apply in its summary, the agent
    /// left live - never the 21 of a deletion that writes first. Red where the dry run stops on whatever that reading met
    /// (AgentService.DryRemovalAsync), answered as a deletion that writes before its removal.
    /// </summary>
    [Fact]
    public async Task AReadingAgentWhoseTreeIsGone_WhoseCopiesMeetAFailureInTheLock_EndsAlike_DryRunAndApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new Core.Configuration.HostsConfig { Ssh = { ["pi"] = new Core.Configuration.SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        await kit.CreateReadingAgentAsync("ag");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "ag").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, kit.Worktree("ag")));
        var nowhere = new RunLock(kit.Harness.FileSystem, kit.Harness.Output, kit.Harness.Identity, () => throw new DirectoryNotFoundException("The process was given no home."));
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), nowhere, kit.Harness.FileSystem, kit.Harness.Platform),
            runLock: nowhere);
        var met = HeldFailure.Of(
            Assert.Throws<HarnessException>(() => nowhere.HeldBy(layout, LegCopies.Whole(copy, RunLock.RemovalCommand, HostId.Ssh("pi")))),
            HeldFailureMet.RepositoryAtRemoval);

        var dry = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;
        var applied = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true)).Data))!;

        Assert.Equal(HarnessExit.Refused, met.Failure.ExitCode);

        foreach (var document in new[] { dry, applied })
        {
            Assert.Equal((HarnessExit.Refused, "refused"), (document["exitCode"]!.GetValue<int>(), (string?)document["request"]));
            Assert.Equal(met.Words, document["heldUnread"]!.GetValue<string>());
        }

        var lines = dry["lines"]!.AsArray().Select(line => line!.GetValue<string>()).ToList();

        Assert.EndsWith(DryRuns.RemovalStopsFirst, dry["summary"]!.GetValue<string>(), StringComparison.Ordinal);

        // The dry run goes on to that removal, as its --apply does, and says what the removal would meet there.
        Assert.Contains(met.Said, lines);
        Assert.StartsWith("Agent 'ag' of 'o1' is not deleted yet: ", applied["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(met.Words, applied["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// The deletion of a live agent that works, with a copy of its worktree on an ssh host, over this machine's record of the
    /// holds on hosts' copies failing - damaged, or with nowhere to be kept - while the repository's own lock reads: its hold
    /// takes its trees in the repository's lock alone, so its --apply folds, closes the agent and meets that record only at its
    /// removal, unfinished (21), and its dry run says so and ends alike, that failure in heldUnread, its request standing as the
    /// failure has it, of both. Red where that record's failure is read as the hold's (TreeHolders.Read): the dry run then says
    /// that --apply is refused, 13, while it writes.
    /// </summary>
    /// <param name="damaged">Whether the record is there and does not read; else it has nowhere to be kept.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordOfTheHoldsOnHostsCopiesThatFails_IsMetAtALiveAgentsRemoval_NeverAtItsHold_DryRunAndApplyAlike(bool damaged)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new Core.Configuration.HostsConfig { Ssh = { ["pi"] = new Core.Configuration.SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "ag").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, worktree));

        var record = temp.Combine("state", "host-copy-locks.json");
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "not the record");
        var failing = new RunLock(
            kit.Harness.FileSystem,
            kit.Harness.Output,
            kit.Harness.Identity,
            () => damaged ? record : throw new DirectoryNotFoundException("The process was given no home."));
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), failing, kit.Harness.FileSystem, kit.Harness.Platform),
            runLock: failing);
        var raised = Assert.Throws<HarnessException>(() => failing.HeldBy(layout, LegCopies.Whole(copy, RunLock.RemovalCommand, HostId.Ssh("pi"))));
        var met = HeldFailure.Of(raised, HeldFailureMet.RepositoryAtRemoval);

        Assert.Equal((HarnessExit.Refused, damaged), (met.Failure.ExitCode, RunLock.Unread(raised)));

        var dry = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data))!;

        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        var applied = JsonNode.Parse(Assert.Single((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true)).Data))!;

        foreach (var document in new[] { dry, applied })
        {
            Assert.Equal((HarnessExit.Incomplete, "refused"), (document["exitCode"]!.GetValue<int>(), (string?)document["request"]));
            Assert.Equal(met.Words, document["heldUnread"]!.GetValue<string>());
        }

        Assert.EndsWith(DryRuns.RemovalStops, dry["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(met.Said, dry["lines"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Contains(met.Words, applied["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>
    /// A record of host copies that cannot be read leaves a deletion unable to tell which copies are its worktree's, so a
    /// live agent's --apply is refused before it writes anything - exit 13, nothing folded, the agent live, its worktree
    /// there - in the words its dry run says, which keeps the lines it weighed.
    /// </summary>
    [Fact]
    public async Task ARecordOfHostCopiesThatCannotBeRead_RefusesALiveAgentsDeletion_BeforeAnythingIsWritten_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var agents = WithHostCopies(kit, kit.Harness.FileSystem);
        UnreadableHostCopies(kit);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: ", dry.Message, StringComparison.Ordinal);
        Assert.EndsWith(". Nothing was removed.", dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.Contains("b.txt", StringComparison.Ordinal));
        Assert.Equal(HarnessExit.Refused, applied.ExitCode);
        Assert.Equal(dry.Message, applied.Message);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A record of host copies that cannot be read refuses a closed agent's --apply before it keeps its evidence again, exit
    /// 13, as its dry run is refused: no removal it would go on to could tell which copies are its worktree's.
    /// </summary>
    [Fact]
    public async Task ARecordOfHostCopiesThatCannotBeRead_RefusesAClosedAgentsDeletion_BeforeItsEvidenceIsKeptAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var closing = WithHostCopies(kit, new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")));
        Assert.Equal(HarnessExit.Incomplete, (await closing.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        var agents = WithHostCopies(kit, kit.Harness.FileSystem);
        var kept = Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag"));
        UnreadableHostCopies(kit);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: ", dry.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, applied.ExitCode);
        Assert.Equal(dry.Message, applied.Message);
        Assert.Equal(kept, Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")));
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>
    /// A record of host copies that cannot be read refuses the --apply that would delete an agent whose worktree is gone,
    /// exit 13, before anything is written, as its dry run is refused: the agent stays live.
    /// </summary>
    [Fact]
    public async Task ARecordOfHostCopiesThatCannotBeRead_RefusesAGoneAgentsDeletion_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
        var agents = WithHostCopies(kit, kit.Harness.FileSystem);
        UnreadableHostCopies(kit);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: true, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: ", dry.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, applied.ExitCode);
        Assert.Equal(dry.Message, applied.Message);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// What would stop the removal of the worktree of an agent that works, known before it is asked, is in its dry run as its
    /// --apply meets it: a copy a host keeps under its name whose own tree cannot be looked at, its worktree there, and a lock
    /// on git's record of a worktree gone already, a commit nothing else reaches in one that is there - alone, and beside a leg
    /// copy a run holds in it, that run then named - and a record of git's that could be its worktree's and does not read. The
    /// dry run ends incomplete (21) as the --apply does, which has folded and
    /// closed, or kept the transcripts, by then - its request refused, or null where a record does not read, its summary saying how far the --apply would go, its line what
    /// stops it there, in that --apply's words for the lock. Red where the dry run of an agent that works asks nothing of its
    /// removal's checks, of a worktree there or gone, or of what it cannot tell (AgentService.RemovalStopAsync), or nothing past
    /// a copy held (WorktreeService.DeletionAsync).
    /// </summary>
    /// <param name="stops">What stops its removal.</param>
    [Theory]
    [InlineData("an untold host copy")]
    [InlineData("a locked record")]
    [InlineData("a commit")]
    [InlineData("a commit beside a held copy")]
    [InlineData("a record unread")]
    public async Task ADeletionWhoseRemovalCannotFinish_SaysSoInItsDryRun_InTheCodeOfItsApply(string stops)
    {
        var gone = stops == "a locked record";
        var copyHeld = stops == "a commit beside a held copy";

        // An agent whose worktree holds a commit is folded by nobody: only a deletion that folds nothing reaches its removal.
        var discards = gone || copyHeld || stops == "a commit";
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.ClaudeConfigDirectory = claude.Path;
        claude.WriteFile(Path.Combine("projects", "some-project", "sess1.jsonl"), "{}\n");
        var worktree = await kit.CreateAgentAsync("ag", session: "sess1");
        string why;
        IFileSystem disk = kit.Harness.FileSystem;
        var leg = LegCopies.PathOf(worktree, new VariantKey("x86_64", "gcc", "debug", null));
        var run = RunId.New();

        if (copyHeld)
        {
            await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
        }

        await using var held = !copyHeld
            ? null
            : HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
                new HarnessLayout(kit.Main, kit.Main),
                new LockRequest { Host = "local", Tree = leg, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
                Token));

        if (gone)
        {
            kit.Harness.FileSystem.DeleteDirectory(worktree);
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", worktree);
            await kit.GitAsync(kit.Main, "worktree", "lock", "--reason", "on a USB disk", worktree);
            kit.Harness.FileSystem.DeleteDirectory(worktree);

            var own = (await kit.Harness.WorktreeService.MeasureDeletionAsync(kit.Main, "o1/ag", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;

            Assert.Contains("it is locked: on a USB disk", own.Message, StringComparison.Ordinal);
            why = $"delete-worktree did not finish: {own.Message.TrimEnd('.')}";
        }
        else if (copyHeld || stops == "a commit")
        {
            await kit.GitAsync(worktree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");

            var own = (await kit.Harness.WorktreeService.MeasureDeletionAsync(kit.Main, "o1/ag", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;

            Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (own.ExitCode, own.Cause));
            Assert.Contains("1 commit", own.Message, StringComparison.Ordinal);
            why = $"delete-worktree did not finish: {own.Message.TrimEnd('.')}";
        }
        else if (stops == "a record unread")
        {
            var other = temp.Combine("elsewhere", "ag");
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", other);
            disk = new Held(disk, Path.Combine((await kit.Harness.GitClient.GetLocationAsync(other, Token))!.GitDirectory, "gitdir"), denied: true);
            why = $"whether git still records '{worktree}' as a worktree cannot be told: ";
        }
        else
        {
            OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
            var (said, _) = UntellableCopy(kit, temp, "ag");
            why = said;
        }

        var agents = WithHostCopies(kit, disk);
        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: discards, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(dry.Data))!;

        Assert.Equal((HarnessExit.Incomplete, stops == "a record unread" ? null : "refused"), (dry.ExitCode, document["request"]?.GetValue<string>()));
        Assert.EndsWith(DryRuns.RemovalStops, document["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Single(
            document["lines"]!.AsArray().Select(line => line!.GetValue<string>()),
            line => line.StartsWith($"its removal could not finish now: {why}", StringComparison.Ordinal));
        Assert.Equal(copyHeld ? [run.Value] : Array.Empty<string>(), document["heldNow"]!.AsArray().Select(holder => holder!["run"]!.GetValue<string>()));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);

        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: discards, Token);

        Assert.Equal((HarnessExit.Incomplete, gone ? AgentStates.Live : AgentStates.Closed), (applied.ExitCode, kit.Record("ag").State));
        Assert.Contains(stops == "an untold host copy" ? "1 of its copies on hosts are not yet dealt with" : why, applied.Message, StringComparison.Ordinal);
        Assert.Equal(copyHeld ? [run.Value] : Array.Empty<string>(), Assert.IsType<AgentVerbFacts>(applied.Facts).Holders!.Holders.Select(holder => holder.Entry!.Holder.RunId));
    }

    /// <summary>
    /// Deleting a live agent whose worktree is gone writes of its own before the removal only where it keeps a transcript, and
    /// its end follows that fact, the dry run and the --apply alike: with one kept, incomplete (21), since run again it goes
    /// on; with none - its session recorded and no transcript of it found - the removal's own refusal (13), nothing written,
    /// the cause a held lock where a sweep holding a host's copy is all that refused it, the holder named by both. Red where
    /// the deletion is taken to have begun whatever it kept (AgentService.AbandonGoneAsync), or its dry run is
    /// (AgentService.Begins).
    /// </summary>
    /// <param name="transcript">Whether a transcript of its session is there to keep.</param>
    /// <param name="held">Whether a sweep holds the host's copy; else the copy cannot be told.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AGoneAgentsDeletion_EndsInTheRemovalsCode_ButWhereItKeptATranscript(bool transcript, bool held)
    {
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new Core.Configuration.HostsConfig { Ssh = { ["pi"] = new Core.Configuration.SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        kit.Harness.ClaudeConfigDirectory = claude.Path;

        if (transcript)
        {
            claude.WriteFile(Path.Combine("projects", "some-project", "sess1.jsonl"), "{}\n");
        }

        var worktree = await kit.CreateAgentAsync("ag", session: "sess1");
        var layout = new HarnessLayout(kit.Main, kit.Main);
        kit.Harness.FileSystem.DeleteDirectory(worktree);
        var why = string.Empty;
        LockRequest? sweep = null;

        if (held)
        {
            var name = WorktreeAddress.Nested("o1", "ag").CopyName;
            var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
            new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, worktree));
            sweep = MutationWorkers.SweepLock(Core.Hosts.HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        }
        else
        {
            why = UntellableCopy(kit, temp, "ag").Said;
        }

        await using var swept = sweep is null ? null : HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token));

        var agents = WithHostCopies(kit, kit.Harness.FileSystem);
        var code = transcript ? HarnessExit.Incomplete : HarnessExit.Refused;
        var cause = held && !transcript ? OutcomeCause.LockHeld : OutcomeCause.None;

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: true, Token);

        Assert.Equal((code, cause), (dry.ExitCode, dry.Cause));
        Assert.EndsWith(
            held ? transcript ? TreeHolders.RemovalHeld : TreeHolders.RemovalFirstHeld
                : transcript ? DryRuns.RemovalStops : DryRuns.RemovalStopsFirst,
            dry.Message,
            StringComparison.Ordinal);


        if (!held)
        {
            Assert.Contains($"its removal could not finish now: {why}", dry.Details!);
        }

        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.Equal((code, cause, AgentStates.Live), (applied.ExitCode, applied.Cause, kit.Record("ag").State));
        Assert.StartsWith(
            "Agent 'ag' of 'o1' is not deleted yet: delete-worktree did not finish: Worktree 'o1/ag' is gone already, and 1 of its copies on hosts are not yet dealt with: ",
            applied.Message,
            StringComparison.Ordinal);

        // Who holds the copy is named by both, whatever the deletion had written before.
        Assert.All(new[] { dry, applied }, answered => Assert.Equal(held ? [sweep!.Tree] : Array.Empty<string>(), Assert.IsType<AgentVerbFacts>(answered.Facts).Holders!.Holders.Select(holder => holder.Path)));

        if (held && !transcript)
        {
            Assert.Equal(RequestStanding.Sound, Assert.IsType<AgentVerbFacts>(applied.Facts).Standing);
        }
    }

    /// <summary>
    /// A closed agent's deletion has written of its own - its closing - whatever is left of its worktree: gone, its session's
    /// transcript not found and a sweep holding a host's copy of it, the dry run and the --apply end incomplete (21) alike, no
    /// cause to wait on, and the agent stays closed. Red where the dry run of a closed agent is taken to write nothing before its
    /// removal (AgentService.Begins), or its --apply is (AgentService.FinishAsync).
    /// </summary>
    [Fact]
    public async Task AClosedAgentsDeletion_ItsWorktreeGone_IsIncompleteOverACopyASweepHolds_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            hosts: new Core.Configuration.HostsConfig { Ssh = { ["pi"] = new Core.Configuration.SshHostConfig { RepositoryPath = "/home/pi/repo" } } });
        kit.Harness.ClaudeConfigDirectory = claude.Path;
        var worktree = await kit.CreateAgentAsync("ag", session: "sess1");
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "ag", current => current with
        {
            State = AgentStates.Closed,
            Abandoned = true,
            Closing = new AgentClosing { At = DateTimeOffset.UtcNow, Evidence = string.Empty, Stamp = "1:1", Held = [] },
        });
        kit.Harness.FileSystem.DeleteDirectory(worktree);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "ag").CopyName;
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, worktree));
        var sweep = MutationWorkers.SweepLock(Core.Hosts.HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        await using var swept = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token));
        var agents = WithHostCopies(kit, kit.Harness.FileSystem);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Incomplete, OutcomeCause.None), (dry.ExitCode, dry.Cause));
        Assert.EndsWith(TreeHolders.RemovalHeld, dry.Message, StringComparison.Ordinal);
        Assert.Equal((HarnessExit.Incomplete, OutcomeCause.None, AgentStates.Closed), (applied.ExitCode, applied.Cause, kit.Record("ag").State));
        Assert.All(new[] { dry, applied }, answered => Assert.Equal(sweep.Tree, Assert.Single(Assert.IsType<AgentVerbFacts>(answered.Facts).Holders!.Holders).Path));
        Assert.StartsWith("Agent 'ag' of 'o1' is closed and not deleted yet: delete-worktree did not finish: ", applied.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What stops the deletion of a live agent whose worktree is gone once its removal went through - a full disk as its record
    /// is written - ends it by what the deletion had written of its own by then: in the failure's own code (16) where it kept no
    /// transcript, incomplete (21) where it did, the agent live, and run again with room it finishes. Red where the end is taken
    /// for one of a deletion begun, or not begun, whatever was kept (AgentService.AbandonGoneAsync).
    /// </summary>
    /// <param name="transcript">Whether a transcript of its session is there to keep.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGoneAgentsDeletion_WhoseRecordTheDiskWouldNotTake_EndsInThatCode_ButWhereItKeptATranscript(bool transcript)
    {
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.ClaudeConfigDirectory = claude.Path;

        if (transcript)
        {
            claude.WriteFile(Path.Combine("projects", "some-project", "sess1.jsonl"), "{}\n");
        }

        kit.Harness.FileSystem.DeleteDirectory(await kit.CreateAgentAsync("ag", session: "sess1"));
        var disk = new UnwritableRecord(kit.Harness.FileSystem, kit.Layout.AgentRecordFile("ag"));
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.True(disk.Asked);
        Assert.Equal((transcript ? HarnessExit.Incomplete : HarnessExit.FileFailed, AgentStates.Live), (stopped.ExitCode, kit.Record("ag").State));
        Assert.StartsWith($"Agent 'ag' of 'o1' was not deleted: {FullDiskFileSystem.Why} Run ", stopped.Message, StringComparison.Ordinal);
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
    }

    /// <summary>
    /// What the removal of a gone worktree took is said whatever ends the deletion once it went: a full disk as the agent's record
    /// is written ends it (16), the agent live, and its lines say the removal delete-worktree made - git's record of the worktree
    /// cleared here - beside where its records are. Red where the deletion answers with the lines it had before its removal
    /// (AgentService.AbandonGoneAsync).
    /// </summary>
    [Fact]
    public async Task AGoneAgentsDeletion_EndedOnceItsRemovalWentThrough_SaysWhatThatRemovalTook()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.FileSystem.DeleteDirectory(await kit.CreateLegacyAgentAsync("ag"));
        var agents = kit.Harness.Agents(new UnwritableRecord(kit.Harness.FileSystem, kit.Layout.AgentRecordFile("ag")), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.Equal((HarnessExit.FileFailed, AgentStates.Live), (stopped.ExitCode, kit.Record("ag").State));
        Assert.Single(stopped.Details!, line => line.StartsWith("delete-worktree o1/ag: ", StringComparison.Ordinal));
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
    }

    /// <summary>
    /// A ref git would not remove - the one that keeps the commit of the worktree alive - ends the deletion of an agent by the
    /// one rule of it, whether delete-worktree was asked or not: of a live agent whose worktree is gone, nothing of it left or
    /// git's record of it, in the code of git not answering (16) where nothing of the deletion was written before, incomplete (21) where a
    /// transcript was kept; of one whose worktree is there, incomplete, closed by then - the ref named, and the deletion run
    /// again once it can go finishing it. Red where it ends incomplete whatever was written, or the refs delete-worktree could
    /// not have git remove are warned of and no more (AgentService.StoppedBy's unforgotten, WorktreeOutcome.Unforgotten).
    /// </summary>
    /// <param name="worktree">What is left of the worktree.</param>
    /// <param name="transcript">Whether a transcript of its session is there to keep.</param>
    [Theory]
    [InlineData("nothing", false)]
    [InlineData("nothing", true)]
    [InlineData("git's record", false)]
    [InlineData("git's record", true)]
    [InlineData("all of it", false)]
    public async Task AnAgentsDeletion_OverARefGitWouldNotRemove_EndsInGitsCode_ButWhereItHadWrittenOfItsOwn(string worktree, bool transcript)
    {
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.ClaudeConfigDirectory = claude.Path;

        if (transcript)
        {
            claude.WriteFile(Path.Combine("projects", "some-project", "sess1.jsonl"), "{}\n");
        }

        var tree = await kit.CreateAgentAsync("ag", session: "sess1");
        var there = worktree == "all of it";

        if (!there)
        {
            Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
        }

        if (worktree == "git's record")
        {
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", tree);
            kit.Harness.FileSystem.DeleteDirectory(tree);
        }

        // git takes a ref by its lock file, so one that stands keeps it from removing that ref.
        var kept = WorktreeKeepalive.BaseRef("o1/ag");
        await kit.GitAsync(kit.Main, "update-ref", kept, "HEAD");
        var held = Path.Combine(kit.Main, ".git", kept.Replace('/', Path.DirectorySeparatorChar) + ".lock");
        File.WriteAllText(held, string.Empty);

        var stopped = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.Equal(
            (transcript || there ? HarnessExit.Incomplete : HarnessExit.FileFailed, there ? AgentStates.Closed : AgentStates.Live, false),
            (stopped.ExitCode, kit.Record("ag").State, Directory.Exists(tree)));
        Assert.StartsWith(
            $"Agent 'ag' of 'o1' is {(there ? "closed and " : string.Empty)}not deleted yet: the main checkout still keeps the commit it stood on alive at '{kept}', which could not be removed: ",
            stopped.Message,
            StringComparison.Ordinal);

        File.Delete(held);

        var finished = await kit.DeleteAsync("ag", apply: true, discard: !there);

        Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
    }

    /// <summary>
    /// git's record of another worktree that cannot be read, whose name could be the one git gave the agent's, keeps nothing of
    /// an agent whose own record reads: its worktree, one of git's linked worktrees as an earlier version made them, is named by
    /// that record before its removal, so the other's is another's after it too - the dry run goes through (0) and so does the
    /// --apply. Red where the record is looked for after the removal as if none had named the worktree (AgentService.LeftAsync's
    /// named): the --apply ended incomplete over a record the dry run had told for another's.
    /// </summary>
    [Fact]
    public async Task DeletingAnAgentWhoseRecordGitNamed_BesideAnothersUnreadOneOfItsName_GoesThrough_InTheDryRunAsInTheApply()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateLegacyAgentAsync("ag");
        var other = temp.Combine("elsewhere", "ag");
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", other);
        var record = (await kit.Harness.GitClient.GetLocationAsync(other, Token))!.GitDirectory;

        Assert.Equal("ag1", Path.GetFileName(record));

        var agents = kit.Harness.Agents(new Held(kit.Harness.FileSystem, Path.Combine(record, "gitdir"), denied: true), kit.Harness.AnchorRegistryService);
        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal((AgentStates.Deleted, false, true), (kit.Record("ag").State, Directory.Exists(tree), Directory.Exists(other)));
    }

    /// <summary>
    /// A record of the copies hosts keep the disk would not give is met once nothing refuses the --apply before it: a run that
    /// holds the worktree refuses it first (13, a held lock to wait on, its request sound), and so does a lock file that does not
    /// read, and a consent nobody gave, its fold's own refusal of a new row among them - the dry run and the --apply alike, the
    /// record's own failure (16) deciding neither, and a line of the dry run whichever comes first, for the --apply meets it
    /// next - an agent never seeded, one whose HEAD moved off its base, and one whose git worktree cannot be told (its own
    /// failure, 16) among them. Nor is who holds the copies said to be nobody by any of them: the reading says that record could
    /// not be told. Red where the dry run answers that record above any of them, or leaves it unsaid behind one
    /// (AgentService.DryRemovalAsync, Past).
    /// </summary>
    /// <param name="first">What refuses it first.</param>
    [Theory]
    [InlineData("a run")]
    [InlineData("the lock")]
    [InlineData("a consent")]
    [InlineData("a new row")]
    [InlineData("never seeded")]
    [InlineData("a HEAD moved")]
    [InlineData("a stamp")]
    public async Task ARecordOfHostCopiesTheDiskWouldNotGive_IsMetOnceNothingRefusesTheApplyBefore(string first)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main,
            new Core.Anchors.AnchorWriteRequest("D-TEST-AGENT-ROW", "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" },
            dryRun: false,
            Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var layout = new HarnessLayout(kit.Main, kit.Main);

        if (first == "a consent")
        {
            kit.FileRow("ag", "D-TEST-AGENT-ROW", new Dictionary<string, string>(Row) { ["closing"] = "another plan" });
        }
        else if (first == "a new row")
        {
            kit.FileRow("ag", "D-TEST-AGENT-NEW", Row);
        }
        else if (first == "never seeded")
        {
            File.Delete(kit.Layout.SeedFile("ag"));
        }
        else if (first == "a HEAD moved")
        {
            await kit.GitAsync(worktree, "commit", "--quiet", "--allow-empty", "-m", "off its base");
        }

        UnreadableHostCopies(kit);
        await using var held = first != "a run"
            ? null
            : HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
                layout,
                new LockRequest { Host = "local", Tree = worktree, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
                Token));

        if (first == "the lock")
        {
            File.WriteAllText(layout.LockFile, "not the lock");
        }

        var agents = kit.Harness.Agents(
            first == "a stamp" ? new UnknowableFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, ".git", WorktreeStamp.RepositoryFileName)) : kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, new Held(kit.Harness.FileSystem, HostCopyRecord.PathOf(layout)), kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await AppliedAsync();
        var facts = Assert.IsType<AgentVerbFacts>(dry.Facts);
        var code = first == "a stamp" ? HarnessExit.FileFailed : HarnessExit.Refused;

        Assert.Equal((code, code), (dry.ExitCode, applied.ExitCode));
        Assert.Equal(first == "a run" ? OutcomeCause.LockHeld : OutcomeCause.None, dry.Cause);
        Assert.Equal(
            first switch
            {
                "a consent" or "a new row" => RequestStanding.NeedsConsent,
                "never seeded" or "a HEAD moved" or "the lock" => RequestStanding.Refused,
                "a stamp" => null,
                _ => (RequestStanding?)RequestStanding.Sound,
            },
            facts.Standing);
        Assert.Equal((first == "a run" ? 1 : 0, false), (facts.Holders!.Holders.Count, facts.Holders.Whole));
        Assert.Contains(facts.Holders.Untold, untold => untold.Said.StartsWith("which copies hosts keep of it cannot be told: ", StringComparison.Ordinal) && untold.Said.Contains(Held.Why, StringComparison.Ordinal));
        Assert.DoesNotContain(Held.Why, dry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Held.Why, applied.Message, StringComparison.Ordinal);
        Assert.Single(
            dry.Details!,
            line => line.StartsWith("past that, --apply would stop before it writes anything: Agent 'ag' of 'o1' was not deleted: ", StringComparison.Ordinal) && line.Contains(Held.Why, StringComparison.Ordinal));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);

        // A lock file that does not read is answered as its hold is taken, as every other refusal is.
        async Task<(int ExitCode, string Message)> AppliedAsync()
        {
            var answered = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

            return (answered.ExitCode, answered.Message);
        }
    }

    /// <summary>
    /// A dry run refused before its removal - the agent's HEAD moved off its base, the record of the copies hosts keep readable -
    /// is that refusal alone (13, its request refused), and says nothing of what would stop the removal its --apply never
    /// reaches: no line that its removal could not finish now, though the commit nothing else reaches would stop that removal.
    /// Red where a refused dry run asks the removal's own checks (AgentService.DryRemovalAsync).
    /// </summary>
    [Fact]
    public async Task ARefusedDryRun_SaysNothingOfWhatWouldStopTheRemovalItsApplyNeverReaches()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        await kit.GitAsync(worktree, "commit", "--quiet", "--allow-empty", "-m", "off its base");

        var dry = await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.Refused, (RequestStanding?)RequestStanding.Refused), (dry.ExitCode, Assert.IsType<AgentVerbFacts>(dry.Facts).Standing));
        Assert.DoesNotContain(dry.Details ?? [], line => line.StartsWith("its removal could not finish now: ", StringComparison.Ordinal));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A deletion's --apply refused before its removal - a consent nobody gave - has asked nobody who holds the copies of its
    /// worktree, and its document says so, heldNow null and heldUnread too, never an empty heldNow that reads as nobody holding
    /// any: a sweep holds its host's copy here, and a run a leg copy kept in it, and its dry run, refused as it is, names both.
    /// Red where the holders it did not ask of are answered as
    /// none (OrchestrationReports.Document), its hold's answer, which asks of the trees alone, is taken for the copies' too
    /// (AgentService.HoldAsync), or a refused dry run asks of the trees alone (AgentService.CloseAsync).
    /// </summary>
    [Fact]
    public async Task AnApplyRefusedBeforeItsRemoval_SaysNobodyWasAsked_NeverThatNobodyHolds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(await kit.CreateAgentAsync("ag"), "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", "D-TEST-AGENT-NEW", Row);
        var (layout, name) = (new HarnessLayout(kit.Main, kit.Main), WorktreeAddress.Nested("o1", "ag").CopyName);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + name;
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(layout, new HostCopyEntry(name, "ssh pi", copy, kit.Worktree("ag")));
        var sweep = MutationWorkers.SweepLock(HostId.Ssh("pi"), copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "check-mutations");
        await using var swept = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(layout, sweep, Token));
        var leg = LegCopies.PathOf(kit.Worktree("ag"), new VariantKey("x86_64", "gcc", "debug", null));
        await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
        await using var built = HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "local", Tree = leg, Variant = "debug", Scope = LockScope.TreeShared, RunId = RunId.New(), Command = "test" },
            Token));

        var agents = WithHostCopies(kit, kit.Harness.FileSystem);
        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true);
        var planned = JsonNode.Parse(Assert.Single(dry.Data))!;

        Assert.Equal((HarnessExit.Refused, "needs-consent"), (dry.ExitCode, planned["request"]!.GetValue<string>()));
        Assert.Equal([sweep.Tree, leg], planned["heldNow"]!.AsArray().Select(holder => holder!["path"]!.GetValue<string>()));
        Assert.Null(planned["heldUnread"]);

        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(applied.Data))!;

        Assert.Equal((HarnessExit.Refused, true, AgentStates.Live), (applied.ExitCode, document["applied"]!.GetValue<bool>(), kit.Record("ag").State));
        Assert.True(document.AsObject().ContainsKey("heldNow"));
        Assert.Null(document["heldNow"]);
        Assert.Null(document["heldUnread"]);
    }

    /// <summary>
    /// Where the record of the copies hosts keep does not read, who holds those cannot be told, and the dry run of a sound
    /// deletion, which ends in that record's own refusal, says so in its document: heldNow null, the record in heldUnread, never
    /// an empty heldNow - and a run that holds a leg copy kept in the worktree is named in it all the same. Red where the record
    /// that could not be read leaves the copies said to be held by nobody (AgentService.DryRemovalAsync, TreeHeld.Whole).
    /// </summary>
    /// <param name="built">Whether a run holds a leg copy kept in the worktree.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADryRunOverARecordOfHostCopiesThatDoesNotRead_NeverSaysNobodyHoldsThem(bool built)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var leg = LegCopies.PathOf(worktree, new VariantKey("x86_64", "gcc", "debug", null));
        await kit.Harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, Token);
        UnreadableHostCopies(kit);
        await using var held = !built
            ? null
            : HeldLock.Of(await kit.Harness.RunLock.TryAcquireAsync(
                new HarnessLayout(kit.Main, kit.Main),
                new LockRequest { Host = "local", Tree = leg, Variant = "debug", Scope = LockScope.TreeShared, RunId = RunId.New(), Command = "test" },
                Token));

        var dry = await WithHostCopies(kit, kit.Harness.FileSystem).DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(dry.Data))!;

        Assert.Equal((HarnessExit.Refused, "refused"), (dry.ExitCode, document["request"]!.GetValue<string>()));
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: ", dry.Message, StringComparison.Ordinal);
        Assert.Equal(built ? leg : null, document["heldNow"] is { } named ? Assert.Single(named.AsArray())!["path"]!.GetValue<string>() : null);
        Assert.StartsWith("which copies hosts keep of it cannot be told: ", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The --apply of a working agent's deletion that went through asked of every copy of its worktree and took each, so its
    /// document says nobody holds any: heldNow empty, never null, which says nobody was asked. Red where the removal that went
    /// through says nothing of who holds (AgentService.RemoveAsync).
    /// </summary>
    [Fact]
    public async Task ADeletionThatWentThrough_SaysNobodyHoldsACopyOfItsWorktree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(await kit.CreateAgentAsync("ag"), "b.txt", "two\nagent edit\n");

        var applied = await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);
        var document = JsonNode.Parse(Assert.Single(applied.Data))!;

        Assert.Equal((HarnessExit.Success, AgentStates.Deleted), (applied.ExitCode, kit.Record("ag").State));
        Assert.Empty(Assert.IsType<JsonArray>(document["heldNow"]));
        Assert.Null(document["heldUnread"]);
    }

    /// <summary>
    /// Records a copy a host keeps under the agent's name of an agent's tree on a volume not mounted - neither its
    /// orchestrator's directory nor the one above it there - which nothing can tell there or gone; with what a dry run says
    /// of it, and the copy's entry.
    /// </summary>
    private static (string Said, HostCopyEntry Entry) UntellableCopy(OrchestrationKit kit, TempDirectory temp, string agent)
    {
        var name = WorktreeAddress.Nested("o1", agent).CopyName;

        // The worktrees root that tree was under, in its orchestrator's directory, as every agent's is: with that directory
        // alone gone, and the root there to look in, the tree would be seen to be gone (HostCopyRecord.Look).
        var unmounted = temp.Combine("unmounted");
        var entry = new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, Path.Combine(unmounted, "o1", agent));
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Claim(new HarnessLayout(kit.Main, kit.Main), entry);

        return ($"whether the worktree at '{entry.Tree}', whose copy ssh pi: {entry.Path} is kept under its name, is gone cannot be told: "
            + $"'{unmounted}', which it was in, is not there either: a volume or a share it was on may not be mounted", entry);
    }

    /// <summary>
    /// A record of host copies the disk would not give - another program holds it, or this user may not look at it - ends a
    /// deletion in the code of a file failure the harness met (16), its dry run and its --apply alike, before anything is
    /// written: never refused as a record that does not read (13), which would send the person to mend a record that holds. Red
    /// where one that cannot be looked at is read as none there (HostCopyRecord.NoneStands): the agent was deleted, and nothing
    /// was said of the copies left on its hosts.
    /// </summary>
    /// <param name="looked">Whether it can be looked at, and only not read.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordOfHostCopiesTheDiskWouldNotGive_EndsTheDeletionInTheCodeOfAFileFailure_BeforeAnythingIsWritten(bool looked)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        UnreadableHostCopies(kit);
        var record = HostCopyRecord.PathOf(new HarnessLayout(kit.Main, kit.Main));
        IFileSystem refusing = looked ? new Held(kit.Harness.FileSystem, record) : new UnlookedAt(kit.Harness.FileSystem, record);
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, refusing, kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.FileFailed, HarnessExit.FileFailed), (dry.ExitCode, applied.ExitCode));
        Assert.Null(Assert.IsType<AgentVerbFacts>(dry.Facts).Standing);
        Assert.Null(Assert.IsType<AgentVerbFacts>(applied.Facts).Standing);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: ", dry.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"'{record}' records which hosts hold a copy of which worktree, and it cannot be read: {(looked ? Held.Why : UnlookedAt.Why)}",
            dry.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(". Nothing was removed.", dry.Message, StringComparison.Ordinal);
        Assert.Equal(dry.Message, applied.Message);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A copy a host keeps under the agent's name, recorded for a tree whose way the system fails to walk, leaves a deletion
    /// unable to tell whether it is the worktree's to remove: its dry run and its --apply end alike, in the code of a file
    /// failure the harness met (16), in the walk's own words, before anything is written - nothing folded, the agent live,
    /// its worktree there - and the dry run answers --json in its own document, its request null, as the --apply's is: what it
    /// weighs could not be read. Red where the dry run says the request refused (AgentService.DryRemovalAsync). Raised past the deletion as the
    /// walk's bare failure, it ended outside its answer and its document.
    /// </summary>
    [Fact]
    public async Task ACopyRecordedForATreeWhoseWalkFails_EndsTheDeletionInTheCodeOfAFileFailure_BeforeAnythingIsWritten()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var name = WorktreeAddress.Nested("o1", "ag").CopyName;
        var elsewhere = temp.Combine("elsewhere");
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(new HarnessLayout(kit.Main, kit.Main), new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, elsewhere));
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, new RunLockTests.WalkFails(kit.Harness.FileSystem, elsewhere), kit.Harness.Platform));
        var said = $"Agent 'ag' of 'o1' was not deleted: {RunLockTests.WalkFails.Why} Nothing was removed.";

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var document = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal((HarnessExit.FileFailed, said), (dry.ExitCode, dry.Message));
        Assert.Equal((HarnessExit.FileFailed, said), (applied.ExitCode, applied.Message));
        Assert.Equal(HarnessExit.FileFailed, document["exitCode"]!.GetValue<int>());
        Assert.Null(document["request"]);
        Assert.Equal(said, document["summary"]!.GetValue<string>());
        Assert.False(document["applied"]!.GetValue<bool>());
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// An agent's folder that holds no record - left by a crash or a full disk before the record, or by an earlier release under
    /// the orchestrator's own name - is taken away by delete-agent, its dry run changing nothing and saying so; and every guard
    /// stands: a live engine, a tree at the agent's place, what it keeps, each refused with the way on, nothing changed. A record
    /// that is there and does not read is refused as before, and so is an orchestrator's deletion over it, which goes with the
    /// folder alone, said. Red where the folder is refused as no agent, or taken through a guard (AgentService.DeleteUnrecorded).
    /// </summary>
    /// <param name="agent">The folder's name: one of any agent, and the orchestrator's own.</param>
    [Theory]
    [InlineData("ag")]
    [InlineData("o1")]
    public async Task AFolderWithNoRecord_IsTakenAway_UnderTheGuardsOfADeletion(string agent)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var folder = kit.Layout.AgentDirectory(agent);
        var store = kit.Harness.OrchestrationStore;
        var identity = kit.Harness.Identity;
        var refused = $"'{folder}', which holds no record of an agent, was not taken away: ";
        OrchestrationKit.Write(folder, "work/notes.txt", "left\n");

        store.WriteOwner(kit.Layout, new DssHarness.Core.Orchestration.Flow.RunOwner(identity.CurrentMachine, identity.CurrentId, DateTimeOffset.UtcNow, identity.Current));
        await RefusedAsync("a live engine owns the run");
        store.RemoveOwner(kit.Layout);

        Directory.CreateDirectory(kit.Worktree(agent));
        await RefusedAsync($"'{kit.Worktree(agent)}' is there, where that agent's worktree would be. ");
        Directory.Delete(kit.Worktree(agent));

        OrchestrationKit.Write(folder, "steps/one/step.json", "{}\n");
        await RefusedAsync("it keeps 0 evidence file(s), 0 transcript file(s) and 1 step file(s). It stands in the way of nothing, and ");
        Directory.Delete(Path.Combine(folder, "steps"), recursive: true);

        var dry = await kit.DeleteAsync(agent, apply: false);
        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.StartsWith($"dry run: takes away '{folder}', ", dry.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(folder));

        var gone = await kit.DeleteAsync(agent, apply: true);
        Assert.True(gone.Succeeded, OrchestrationKit.Describe(gone));
        Assert.StartsWith($"took away '{folder}', which holds no record, so names no agent", gone.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(folder));

        // With nothing there, the name is refused as it was: no agent, or no agent's name.
        var none = await kit.DeleteAsync(agent, apply: true);
        Assert.Equal((agent == "o1" ? HarnessExit.UsageError : HarnessExit.Refused, true), (none.ExitCode, none.Message.Contains(agent == "o1" ? "names the orchestrator itself" : "has no agent named 'ag'", StringComparison.Ordinal)));

        // A record that is there and does not read stays refused; the folder of one that is not goes with its orchestrator.
        OrchestrationKit.Write(folder, "agent.json", "{");
        Assert.Equal(HarnessExit.Refused, (await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync(agent, apply: true))).ExitCode);
        var untold = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);
        Assert.Equal((HarnessExit.Refused, true), (untold.ExitCode, untold.Message.StartsWith($"Orchestrator 'o1' was not deleted: what its agent '{agent}' is cannot be told - ", StringComparison.Ordinal)));
        File.Delete(kit.Layout.AgentRecordFile(agent));
        OrchestrationKit.Write(folder, "work/notes.txt", "left\n");
        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);
        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains($"and 1 agent folder(s) with no record of an agent: '{agent}'", deleted.Details!);
        Assert.False(Directory.Exists(kit.Layout.Directory));

        async Task RefusedAsync(string why)
        {
            foreach (var apply in new[] { false, true })
            {
                var answered = await kit.DeleteAsync(agent, apply);
                Assert.Equal(HarnessExit.Refused, answered.ExitCode);
                Assert.StartsWith(refused + why, answered.Message, StringComparison.Ordinal);
                Assert.EndsWith(" Nothing was changed.", answered.Message, StringComparison.Ordinal);
                Assert.True(Directory.Exists(folder));
            }
        }
    }

    /// <summary>
    /// A deletion whose worktree has no copy recorded on any host walks no way to tell a copy its own - not the locks its
    /// dry run asks, nor the removal its --apply makes: where the system would fail to walk every way, both go as they go
    /// where it walks, the agent deleted, and no way is walked at all. Told before the record was asked whether it holds a
    /// copy, the worktree's own tree ended a deletion with nothing to compare it with in the code of a file failure (16);
    /// told by the removal whatever was recorded, it was walked for nothing. Red too where a record that is not there is asked
    /// under its mutex (HostCopyRecord.All), whose name is made of where the record's directory leads.
    /// </summary>
    [Fact]
    public async Task ADeletionWithNoCopyRecorded_WalksNothing_AndGoesAsItGoesWhereTheWayWalks()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var noWay = new NoWayWalks(kit.Harness.FileSystem);
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, noWay, kit.Harness.Platform));

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);
        var applied = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.True(dry.ExitCode == HarnessExit.Success, dry.Message);
        Assert.True(applied.ExitCode == HarnessExit.Success, applied.Message);
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.Equal(0, noWay.Walks);
    }

    /// <summary>
    /// The real file system, but that the system fails to walk every way to a place (<see cref="IFileSystem.ResolveLinks(string)"/>);
    /// each walk asked counted.
    /// </summary>
    private sealed class NoWayWalks(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Walks { get; private set; }

        public override string ResolveLinks(string path)
        {
            Walks++;
            throw new IOException(RunLockTests.WalkFails.Why);
        }
    }

    /// <summary>The kit's agents over <paramref name="fileSystem"/>, removing the copies hosts keep as a deletion does, asking no host anything.</summary>
    private static AgentService WithHostCopies(OrchestrationKit kit, IFileSystem fileSystem)
        => kit.Harness.Agents(
            fileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));

    /// <summary>Leaves the kit's record of host copies a file that does not read as one.</summary>
    private static void UnreadableHostCopies(OrchestrationKit kit)
    {
        var record = HostCopyRecord.PathOf(new HarnessLayout(kit.Main, kit.Main));
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "not json");
    }

    /// <summary>
    /// A kit whose worktrees root is a link - a junction on Windows - to a directory in <paramref name="elsewhere"/>, as
    /// worktrees moved to another disk are, with agent <c>ag</c> made before the root was moved there and linked to - a
    /// making through a link on its way is refused; and its worktree, spelled through the link.
    /// </summary>
    private static async Task<(OrchestrationKit Kit, string Worktree)> ThroughALinkedRootAsync(TempDirectory temp, TempDirectory elsewhere)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp, settings: OrchestrationKit.SettingsWith(root: "wt-link"));
        var reached = elsewhere.Combine("wt-real");
        await kit.CreateAgentAsync("ag");
        Directory.Move(Path.Combine(kit.Main, "wt-link"), reached);
        TestLinks.DirectoryLink(Path.Combine(kit.Main, "wt-link"), reached);

        return (kit, WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag").PathUnder(Path.Combine(kit.Main, "wt-link")));
    }

    /// <summary>A leg's copy of a worktree at <paramref name="path"/>, as a sync makes one.</summary>
    private static async Task<string> LegCopyAsync(OrchestrationKit kit, string path)
    {
        await kit.Harness.LocalTransport.CreateRootAsync(path, CopyMark.Complete, Token);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "main.c"), "int main;");

        return path;
    }

    /// <summary>Holds the leg copy at <paramref name="copy"/> for one variant of run <paramref name="run"/>, as a leg working in it does.</summary>
    private static async Task<HeldLock> HoldTheCopyAsync(OrchestrationKit kit, string copy, RunId run)
    {
        var attempt = await kit.Harness.RunLock.TryAcquireAsync(
            new HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = "local", Tree = copy, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
            Token);

        return HeldLock.Of(attempt);
    }

    /// <summary>Takes the worktree at <paramref name="path"/> whole for a run of the test, for as long as the caller holds the attempt.</summary>
    private static async Task<HeldLock> HoldTheWorktreeAsync(OrchestrationKit kit, string path)
    {
        var attempt = await kit.Harness.RunLock
            .TryAcquireAsync(new HarnessLayout(kit.Main, kit.Main), new LockRequest { Host = "local", Tree = path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" }, Token);

        return HeldLock.Of(attempt);
    }

    /// <summary>
    /// Evidence is found as a removal reaches it: a link under an evidence root is never followed, so what it leads to is
    /// neither kept nor deleted.
    /// </summary>
    [Fact]
    public async Task Evidence_IsFoundWithoutFollowingALinkUnderAnEvidenceRoot()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        outside.WriteFile("elsewhere.log", "not the agent's\n");
        TestLinks.DirectoryLink(Path.Combine(worktree, "evidence", "linked"), outside.Path);

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        var kept = Assert.Single(Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")));
        Assert.Equal([Path.Combine(kept, "evidence", "run.log")], Directory.GetFiles(kept, "*", SearchOption.AllDirectories));
        Assert.Equal("not the agent's\n", File.ReadAllText(outside.Combine("elsewhere.log")));
    }

    /// <summary>A deletion started from inside the agent's worktree is refused - its dry run too, in the same words - reading nothing: the removal cannot take a directory this process stands in.</summary>
    [Fact]
    public async Task DeletingFromInsideTheAgentsWorktree_IsRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        kit.Harness.ProcessContext.Fixed = Path.Combine(worktree, "docs");

        var dry = await kit.DeleteAsync("ag", apply: false, discard: true);
        var refused = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.StartsWith("This process's working directory", dry.Message);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("This process's working directory", refused.Message);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// A command whose current directory cannot be read - a directory since removed - stands in no worktree that is there:
    /// the deletion goes on, never ended by that read. Red where the read ends it.
    /// </summary>
    [Fact]
    public async Task DeletingWhereTheCurrentDirectoryCannotBeRead_StandsInNoWorktree_AndGoesOn()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        kit.Harness.ProcessContext.Unreadable = true;

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// Where the agent's worktree leads cannot be told past a place the walk could not see past, whether this process
    /// stands in it cannot be told either: never read as spelt, the deletion is raised naming that place - for the command
    /// to refuse - before anything is read, written or removed.
    /// </summary>
    [Fact]
    public async Task DeletingAnAgentWhoseWorktreeIsUntold_IsRaisedNamingThePlace_BeforeAnythingIsRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var untold = new UntoldPast(kit.Harness.FileSystem, worktree);
        kit.Harness.ProcessContext.Fixed = kit.Main;

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "ag", new FoldAllowances(), apply: true, discardUncommitted: true, TestContext.Current.CancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.True(Directory.Exists(worktree));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// An agent whose worktree is gone has nothing to fold, so deleting it needs --discard-uncommitted, which closes its
    /// record once git's record of the worktree is gone too; a deleted agent is not deleted again.
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseWorktreeIsGone_IsDeletedOnlyWithNothingFolded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);

        var refused = await kit.DeleteAsync("ag", apply: true);
        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);
        var again = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' has no worktree at", refused.Message);
        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.True(kit.Record("ag").Abandoned);
        Assert.Equal(HarnessExit.Refused, again.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was deleted at", again.Message);
    }

    /// <summary>
    /// An agent whose worktree is gone, while the record of host copies holds a copy kept under its name of another tree, at
    /// another place, that is still there, is deleted - that copy left for the tree it is of, still recorded - as its
    /// removal reads whose a copy is (TreeKeys.Spared): never incomplete on every run for a copy that is none of its tree's.
    /// Red where what is left of its worktree counts every copy recorded under the name (AgentService.LeftAsync).
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseWorktreeIsGone_WhileItsNameKeepsAnotherTreesCopy_IsDeleted_TheCopyLeftForThatTree()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var name = WorktreeAddress.Nested("o1", "ag").CopyName;
        var record = new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison);
        record.Claim(layout, new HostCopyEntry(name, "ssh pi", "/home/pi/repo" + HostCopies.WorktreeSuffix + name, elsewhere.Path));
        var agents = WithHostCopies(kit, kit.Harness.FileSystem);

        var deleted = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.Equal([elsewhere.Path], record.Of(layout, name).Select(entry => entry.Tree));
    }

    /// <summary>
    /// On Windows, an agent's worktree holding a directory junction is deleted whole, the junction removed as the link it
    /// is and what it leads to untouched.
    /// </summary>
    [Fact]
    public async Task AnAgentsWorktreeHoldingAJunction_IsDeleted_AndWhatItLeadsToStays()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions are Windows'.");

        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        outside.WriteFile("kept.txt", "stays\n");
        TestLinks.Junction(Path.Combine(worktree, "linked"), outside.Path);

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(worktree));
        Assert.Equal("stays\n", File.ReadAllText(outside.Combine("kept.txt")));
    }

    /// <summary>An evidence file marked read only is kept, deleted as any other, and the agent with it.</summary>
    [Fact]
    public async Task AReadOnlyEvidenceFile_IsKeptAndDeleted_AndTheAgentWithIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/pack.idx", "packed\n");
        File.SetAttributes(Path.Combine(worktree, "evidence", "pack.idx"), FileAttributes.ReadOnly);

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(worktree));
        Assert.Contains(Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")), directory => File.Exists(Path.Combine(directory, "evidence", "pack.idx")));
    }

    /// <summary>
    /// A kept evidence file that cannot be deleted is left and named, and the removal - its evidence check kept - stops
    /// on it: the agent is closed, and nothing is lost.
    /// </summary>
    [Fact]
    public async Task AnEvidenceFileThatCannotBeDeleted_IsLeftAndNamed_AndTheRemovalStopsOnIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var held = Path.Combine(worktree, "evidence", "run.log");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new UndeletableFileSystem(kit.Harness.FileSystem, held), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Contains(stopped.Details!, line => line.StartsWith("1 evidence file(s) were left: evidence/run.log (", StringComparison.Ordinal));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
        Assert.True(File.Exists(held));
    }

    /// <summary>
    /// An evidence root that is a link, or is reached through one, holds nothing a removal would take: it is neither kept
    /// nor counted, what it leads to is left alone, and the removal goes ahead.
    /// </summary>
    [Fact]
    public async Task AnEvidenceRootThatIsOrPassesThroughALink_IsNeitherKeptNorCounted()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, settings: OrchestrationKit.SettingsWith(evidenceRoots: ["evidence", "deep/logs"]));
        var worktree = await kit.CreateAgentAsync("ag");
        outside.WriteFile("kept.log", "not the agent's\n");
        outside.WriteFile(Path.Combine("logs", "deeper.log"), "not the agent's either\n");
        TestLinks.DirectoryLink(Path.Combine(worktree, "evidence"), outside.Path);
        TestLinks.DirectoryLink(Path.Combine(worktree, "deep"), outside.Path);

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains(deleted.Details!, line => line.StartsWith("its evidence roots held nothing to keep; deep/logs, evidence are links", StringComparison.Ordinal));
        Assert.False(Directory.Exists(worktree));
        Assert.True(File.Exists(outside.Combine("kept.log")));
        Assert.True(File.Exists(outside.Combine("logs", "deeper.log")));
    }

    /// <summary>
    /// Evidence the disk would not keep stops a deletion that folds nothing before the agent is closed, in the code of a file
    /// failure the harness met (16), never as a program's failing: its worktree and its evidence stay, and running
    /// delete-agent again tries again.
    /// </summary>
    [Fact]
    public async Task EvidenceTheDiskWouldNotKeep_StopsADeletionThatFoldsNothing_InTheCodeOfAFileFailure()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        const string Full = "There is not enough space on the disk.";
        var agents = kit.Harness.Agents(new KeepingRefusedFileSystem(kit.Harness.FileSystem, kit.Layout.EvidenceDirectory("ag"), Full), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.Equal(HarnessExit.FileFailed, stopped.ExitCode);
        Assert.Equal(
            "Agent 'ag' of 'o1' was not deleted, because its evidence could not be kept: the evidence could not be read, copied or proved: "
            + "There is not enough space on the disk. Nothing of it was folded; its worktree and its evidence are kept, and nothing was removed.",
            stopped.Message);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.True(File.Exists(Path.Combine(worktree, "evidence", "run.log")));
    }

    /// <summary>
    /// A transcript found and not kept stops the deletion before the agent is closed: its worktree stays, and running
    /// delete-agent again tries again.
    /// </summary>
    [Fact]
    public async Task ATranscriptThatCannotBeKept_StopsTheDeletionBeforeTheClosing()
    {
        using var temp = new TempDirectory();
        using var claude = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.ClaudeConfigDirectory = claude.Path;
        var transcript = claude.WriteFile(Path.Combine("projects", "some-project", "sess1.jsonl"), "{}\n");
        var worktree = await kit.CreateAgentAsync("ag", session: "sess1");
        var agents = kit.Harness.Agents(new UnreadableFileSystem(kit.Harness.FileSystem, transcript), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: true, Token);

        Assert.Equal(HarnessExit.FileFailed, stopped.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted, because its transcripts could not be kept:", stopped.Message);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>A log that cannot take a line never replaces what the command did: the deletion is still said to be done, and the log's trouble said with it.</summary>
    [Fact]
    public async Task ALogThatCannotTakeALine_NeverReplacesWhatTheCommandDid()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        File.Delete(kit.Layout.LogFile("ag"));
        Directory.CreateDirectory(kit.Layout.LogFile("ag"));

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains(deleted.Details!, line => line.StartsWith($"its log '{kit.Layout.LogFile("ag")}' could not take this line:", StringComparison.Ordinal));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
    }

    /// <summary>delete-worktree does not refuse over an evidence root that is a link: removing the worktree leaves what it leads to.</summary>
    [Fact]
    public async Task DeleteWorktree_DoesNotRefuseOverAnEvidenceRootThatIsALink()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var created = await kit.Harness.WorktreeService.CreateAsync(kit.Main, "plain", useRandomName: false, Token);
        outside.WriteFile("kept.log", "not the worktree's\n");
        TestLinks.DirectoryLink(Path.Combine(created.Path, "evidence"), outside.Path);

        var deleted = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "plain", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: Token);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.True(File.Exists(outside.Combine("kept.log")));
    }

    /// <summary>
    /// delete-agent holds a row that does not keep its stored text to the fold's checks: its dry run names the command that
    /// deletes it accepting the loss, on the line its summary points at, and exits 13, as the --apply that refuses with
    /// nothing written and the agent still live does; the command it named deletes it.
    /// </summary>
    [Fact]
    public async Task DeletingAnAgent_WhoseRowLosesStoredText_IsRefusedUntilItIsAccepted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main,
            new Core.Anchors.AnchorWriteRequest("D-TEST-AGENT-ROW", "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" },
            dryRun: false,
            Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", "D-TEST-AGENT-ROW", new Dictionary<string, string>(Row) { ["closing"] = "another plan" });

        var dry = await kit.DeleteAsync("ag", apply: false);
        var refused = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Equal($"to do it: '{Core.Hosts.ToolPackage.Command} delete-agent o1 ag --apply --accept-lost D-TEST-AGENT-ROW:closing'", dry.Details![^1]);
        Assert.EndsWith("the line 'to do it:' above is the command that does it", dry.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);

        var deleted = await kit.DeleteAsync("ag", apply: true, new FoldAllowances { AcceptLost = ["D-TEST-AGENT-ROW:closing"] });

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
    }

    /// <summary>
    /// The machine's file system, save that a directory <c>slot</c> is never listed - the disk would not say - and that once it
    /// was asked, the way to <c>elsewhere</c> cannot be walked either: what a lock entry names fails to key only after the hold
    /// of an --apply took its trees, as a tree another run named meanwhile can.
    /// </summary>
    private sealed class KeyedUntilListed(IFileSystem inner, string slot, string elsewhere) : PassThroughFileSystem(inner)
    {
        private bool _listed;

        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(slot), StringComparison.Ordinal))
            {
                return base.EnumerateDirectories(path);
            }

            _listed = true;
            throw new IOException("the disk would not say.");
        }

        public override string ResolveLinks(string path)
            => _listed && string.Equals(path, elsewhere, StringComparison.Ordinal) ? throw new IOException(RunLockTests.WalkFails.Why) : base.ResolveLinks(path);
    }

    /// <summary>
    /// The real file system, except that the times of the file a worktree's stamp is taken from - of a linked worktree or of an
    /// agent's repository of its own - are held by another program.
    /// </summary>
    private sealed class StampHeld(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>What the system says of the file another program holds.</summary>
        public const string Why = "The process cannot access the file because it is being used by another process.";

        public override DateTime CreationTimeUtc(string path)
            => Stamps(path) ? throw new IOException(Why) : base.CreationTimeUtc(path);

        public override DateTime LastWriteTimeUtc(string path)
            => Stamps(path) ? throw new IOException(Why) : base.LastWriteTimeUtc(path);

        private static bool Stamps(string path)
            => path.EndsWith(Path.DirectorySeparatorChar + WorktreeStamp.FileOf(ownRepository: false), StringComparison.Ordinal)
                || path.EndsWith(Path.DirectorySeparatorChar + WorktreeStamp.FileOf(ownRepository: true), StringComparison.Ordinal);
    }

    /// <summary>
    /// The real file system, except that deleting a kept evidence file writes another into its root, as a run still
    /// writing there would between the evidence being read back and the worktree being removed.
    /// </summary>
    internal sealed class LateEvidenceFileSystem(IFileSystem inner, string lateFile) : PassThroughFileSystem(inner)
    {
        private bool _written;

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            var held = base.Hold(anchor, directory, make, asked);

            if (!_written && asked is not null && string.Equals(Path.GetDirectoryName(asked), Path.GetDirectoryName(lateFile), StringComparison.OrdinalIgnoreCase))
            {
                // The evidence was kept and its first kept file is being reached for deletion: a file of the same root
                // appears now, after the keeping measured it.
                _written = true;
                File.WriteAllText(lateFile, "written late\n");
            }

            return held;
        }
    }

    /// <summary>
    /// Work the worktree holds once its fold is written - a file an agent still running wrote meanwhile - stops the
    /// deletion before anything is kept or removed: the removal would discard it on a measurement that missed it.
    /// </summary>
    [Fact]
    public async Task WorkFoundAfterTheFoldIsWritten_StopsTheDeletion_BeforeAnythingIsRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var agents = kit.Harness.Agents(new WritingMeanwhileFileSystem(kit.Harness.FileSystem, Path.Combine(kit.Main, "b.txt"), Path.Combine(worktree, "late.txt")), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Contains("after its fold was written, it still differs from the main tree", stopped.Message);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.True(File.Exists(Path.Combine(worktree, "late.txt")));
    }

    /// <summary>A file the closing recorded and the worktree changed since is work done in an agent already closed: left for a person.</summary>
    [Fact]
    public async Task AClosedAgent_WithARecordedFileChangedSince_IsLeftForAPerson()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Assert.Contains("b.txt", kit.Record("ag").Closing!.Held.Keys);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\nand more after the closing\n");

        var left = await kit.DeleteAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Incomplete, left.ExitCode);
        Assert.Contains("its worktree holds 1 file(s) its closing did not record", left.Message);
        Assert.Contains("  b.txt", left.Details!);
        Assert.True(Directory.Exists(worktree));
    }

    /// <summary>A closed agent whose worktree is gone - removed after the closing, its record not yet updated - is finished: nothing is left to remove.</summary>
    [Fact]
    public async Task AClosedAgentWhoseWorktreeIsGone_IsFinished()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new LateEvidenceFileSystem(kit.Harness.FileSystem, Path.Combine(worktree, "evidence", "late.log")), kit.Harness.AnchorRegistryService);
        Assert.Equal(HarnessExit.Incomplete, (await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)).ExitCode);
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);

        var finished = await kit.DeleteAsync("ag", apply: true);

        Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
        Assert.Equal(AgentStates.Deleted, kit.Record("ag").State);
        Assert.NotNull(kit.Record("ag").Closing);
    }

    /// <summary>
    /// An evidence file changed after it was kept is not the file kept: it is left and named, and the removal stops on it,
    /// losing nothing.
    /// </summary>
    [Fact]
    public async Task AnEvidenceFileChangedAfterItWasKept_IsLeftAndNamed()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var log = Path.Combine(worktree, "evidence", "run.log");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        var agents = kit.Harness.Agents(new ChangedOnClosingFileSystem(kit.Harness.FileSystem, kit.Layout.AgentRecordFile("ag"), log), kit.Harness.AnchorRegistryService);

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Contains(stopped.Details!, line => line.StartsWith("1 evidence file(s) were left: evidence/run.log (changed since it was kept)", StringComparison.Ordinal));
        Assert.Equal("measured\nwritten after the keeping\n", File.ReadAllText(log));
        Assert.Equal(AgentStates.Closed, kit.Record("ag").State);
    }

    /// <summary>A link to a file under an evidence root is neither kept nor counted: removing the worktree takes the link, never what it leads to.</summary>
    [Fact]
    public async Task ALinkToAFileUnderAnEvidenceRoot_IsNeitherKeptNorCounted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(worktree, "evidence", "latest.log"), Path.Combine(worktree, "evidence", "run.log")));

        var deleted = await kit.DeleteAsync("ag", apply: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains(deleted.Details!, line => line.StartsWith("kept 1 evidence file(s)", StringComparison.Ordinal) && line.Contains("evidence/latest.log is a link", StringComparison.Ordinal));
        var kept = Assert.Single(Directory.GetDirectories(kit.Layout.EvidenceDirectory("ag")));
        Assert.False(File.Exists(Path.Combine(kept, "evidence", "latest.log")));
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// What a removal leaves of an agent's worktree - no .git of its own - holding a repository of its own is deleted with
    /// --force: an agent's worktree holds no worktrees below it, so nothing in it is taken for one.
    /// </summary>
    [Fact]
    public async Task AnAgentsHuskHoldingARepository_IsDeletedWithForce()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        await kit.Harness.InitializeGitRepositoryAsync(Directory.CreateDirectory(Path.Combine(worktree, "nested")).FullName, Token);
        Directory.Delete(Path.Combine(worktree, ".git"), recursive: true);

        var removed = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token);

        Assert.True(removed.Succeeded, removed.Outcome.Message);
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>The real file system, except that writing one main-tree file writes a file into the agent's worktree too, as an agent still at work would.</summary>
    private sealed class WritingMeanwhileFileSystem(IFileSystem inner, string trigger, string meanwhile) : PassThroughFileSystem(inner)
    {
        public override Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Wrote(destination);
            return base.ReplaceFileAsync(source, destination, cancellationToken);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (make)
            {
                Wrote(asked ?? directory);
            }

            return base.Hold(anchor, directory, make, asked);
        }

        private void Wrote(string destination)
        {
            if (string.Equals(Path.GetFullPath(destination), Path.GetFullPath(trigger), StringComparison.OrdinalIgnoreCase) && !File.Exists(meanwhile))
            {
                File.WriteAllText(meanwhile, "written meanwhile\n");
            }
        }
    }

    /// <summary>The real file system, except that recording the agent closed changes one file, as a program still writing it would.</summary>
    private sealed class ChangedOnClosingFileSystem(IFileSystem inner, string record, string changed) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            var (contents, again) = WrittenText(write);
            base.WriteAtomic(path, again, cancellationToken);

            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(record), StringComparison.OrdinalIgnoreCase)
                && contents.Contains($"\"state\": \"{AgentStates.Closed}\"", StringComparison.Ordinal))
            {
                File.AppendAllText(changed, "written after the keeping\n");
            }
        }
    }

    /// <summary>
    /// The real file system, except that one file cannot be deleted, as while another program holds it open: the second
    /// time it is reached relative to a directory held - the first is the reading of it that keeps its evidence, the
    /// second the removal of what was kept.
    /// </summary>
    private sealed class UndeletableFileSystem(IFileSystem inner, string held) : PassThroughFileSystem(inner)
    {
        private int _reached;

        public override void DeleteFile(string path)
        {
            Refuse(path);
            base.DeleteFile(path);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            var path = asked ?? directory;

            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(held), StringComparison.OrdinalIgnoreCase) && Interlocked.Increment(ref _reached) >= 2)
            {
                Refuse(path);
            }

            return base.Hold(anchor, directory, make, asked);
        }

        private void Refuse(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(held), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
            }
        }
    }

    /// <summary>The real file system, except that no keeping of evidence can be made under <paramref name="kept"/>, as on a full disk.</summary>
    private sealed class KeepingRefusedFileSystem(IFileSystem inner, string kept, string why) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(why);
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>The real file system, except that one file's kind cannot be told, as while another program holds it without sharing.</summary>
    private sealed class UnknowableFileSystem(IFileSystem inner, string held) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(held), StringComparison.OrdinalIgnoreCase)
                ? throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.")
                : base.KindOf(path);
    }

    /// <summary>
    /// The real file system, except that once the agent's seed is written, one main-tree file is changed, as a person or
    /// another run would change it between a fold's write and the proof that asks what is left.
    /// </summary>
    private sealed class ChangedOnSeedWriteFileSystem(IFileSystem inner, string seed, string changed) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            base.WriteAtomic(path, write, cancellationToken);

            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(seed), StringComparison.OrdinalIgnoreCase))
            {
                File.WriteAllText(changed, "moved meanwhile\n");
            }
        }
    }

    /// <summary>
    /// Where an orchestrator's agents' directory, or an agent's in it, is a link - to another orchestrator's agent among what
    /// it leads to - nothing of the agent is read, written or deleted through it: delete-agent, in its dry run and its --apply
    /// alike, and delete-worktree of the agent's tree, which asks whether it is a live agent's, are refused (13), naming the
    /// link and where it leads - every file the link leads to and the agent's worktree as they were. Red where a reader of one
    /// agent by its name reads through the link (OrchestrationStore.AgentOf past OrchestratorLayout.AgentPlaceAt).
    /// </summary>
    /// <param name="whole">Whether the link stands at the agents' directory, rather than at the agent's in it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkAtAnAgentsPlace_RefusesItsDeletionAndItsWorktrees_WhatItLeadsToAsItWas(bool whole)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateAgentAsync("ag");
        var link = whole ? kit.Layout.AgentsDirectory : kit.Layout.AgentDirectory("ag");
        var kept = elsewhere.Combine("kept");
        Directory.Move(link, kept);
        TestLinks.DirectoryLink(link, kept);
        var before = Files(kept);
        var said = $"No agent of 'o1' is reached through a link: '{link}' is a link to '{kit.Harness.FileSystem.ResolveLinks(link)}'. Nothing was read, written or run through it; remove the link, or put the agent's directory back in its place.";

        var dry = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("ag", apply: false, discard: true));
        var applied = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("ag", apply: true, discard: true));
        var worktree = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, said), (dry.ExitCode, dry.Message));
        Assert.Equal((HarnessExit.Refused, said), (applied.ExitCode, applied.Message));
        Assert.Equal(HarnessExit.Refused, worktree.Outcome.ExitCode);
        Assert.Contains($"'{link}' is a link to '{kit.Harness.FileSystem.ResolveLinks(link)}'", worktree.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(before, Files(kept));
        Assert.True(Directory.Exists(tree), $"{tree} was removed");
        TestLinks.RemoveDirectoryLink(link);
        Assert.Contains(
            Prose.Words(
                "A command on one agent by its name - create-agent, delete-agent, delete-worktree asking whether a tree is a live agent's, a run naming or "
                + "making its next agent - and a resume, which would take up again as never run a step whose record is behind it "
                + "(`OrchestratorLayout.RefuseAnAgentLink`), is refused, exit 13, naming the link and where it leads, with nothing read, written or run through it."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        foreach (var words in new[] { Prose.Document("README.md"), Prose.Words(DssHarness.Core.Help.HelpTopics.Render(HelpTopicNames.Orchestrators)) })
        {
            Assert.Contains(
                Prose.Words(
                    "while every command on one agent by its name and resume-orchestrator refuse it (13), naming it and where it leads, nothing read, written or run "
                    + "through it, as a run naming its next agent does one at the agents' directory or at the name it would give (one at another agent's name keeps "
                    + "that name)"),
                words.Replace("`", string.Empty, StringComparison.Ordinal),
                StringComparison.Ordinal);
        }

        static string[] Files(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => $"{file}: {File.ReadAllText(file)}")];
    }

    /// <summary>
    /// An orchestrator whose deletion has begun reads as gone to every agent command: delete-agent --apply over an agent of
    /// one marked as being deleted (OrchestrationStore.MarkDeleting, as delete-orchestrator puts it down) is refused (13) in
    /// the words of the one owner of a run gone, its dry run alike, and nothing of the orchestrator is written - the agent's
    /// record not marked deleted; and a change of the agent's record made straight through the store is refused the same,
    /// nothing written. Red where the one entry of the agent commands (AgentService.OrchestratorAsync) does not ask
    /// OrchestrationStore.Gone, or where a write that enters the run's section through Exclusively alone
    /// (OrchestrationStore.UpdateAgent, not through OrchestrationStore.IntoTheRun) writes into a run being deleted. A mark
    /// there that does not read is a deletion begun all the same, refused alike, its words naming the mark and why: red where
    /// the one owner of a run gone reads it under the record's rule, a mark that does not read taken for none
    /// (OrchestrationStore.Gone through OrchestrationStore.DeletionMark).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAgentOfAnOrchestratorBeingDeleted_IsRefusedAsGone_AndNothingOfItIsWritten(bool markReads)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");

        if (markReads)
        {
            kit.Harness.OrchestrationStore.MarkDeleting(kit.Layout, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        }
        else
        {
            File.WriteAllText(kit.Layout.DeletionMarkFile, "{\"kind\": \"other\", \"name\": \"o1\", \"recordCreatedAt\": \"2026-01-01T00:00:00+00:00\"}\n");
        }

        var before = Files(kit.Layout.Directory);
        var gone = markReads
            ? OrchestrationReports.BeingDeleted("o1")
            : $"Orchestrator 'o1' is being deleted: the mark of its deletion begun, '{kit.Layout.DeletionMarkFile}', is there and does not read: its kind is 'other', "
                + "not 'orchestrator-deletion'. It is taken as down, so 'dssharness delete-orchestrator o1' run again finishes the deletion once it passes every "
                + "refusal a first deletion asks, the evidence going as that run's --delete-evidence decides.";

        var dry = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("ag", apply: false));
        var applied = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("ag", apply: true));
        var updated = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "ag", current => current with { State = AgentStates.Deleted }));

        Assert.Equal((HarnessExit.Refused, gone), (dry.ExitCode, dry.Message));
        Assert.Equal((HarnessExit.Refused, gone), (applied.ExitCode, applied.Message));
        Assert.Equal((HarnessExit.Refused, gone), (updated.ExitCode, updated.Message));
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
        Assert.Equal(before, Files(kit.Layout.Directory));

        static string[] Files(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => $"{file}: {File.ReadAllText(file)}")];
    }
}
