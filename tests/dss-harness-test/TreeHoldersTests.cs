using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// A dry run names who holds what its --apply takes, and exits as that --apply would: every holder, whether the dry run
/// is otherwise refused or not, said with where that run's leg stands, and the same words on the refusal an --apply
/// gives. The dry run asks the lock for exactly the trees its apply takes, and writes nothing.
/// </summary>
public sealed class TreeHoldersTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>An agent whose fold has something to write, so its dry run is otherwise sound.</summary>
    private static async Task<(OrchestrationKit Kit, string Worktree)> AFoldToMakeAsync(TempDirectory temp)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");

        return (kit, worktree);
    }

    /// <summary>Takes <paramref name="tree"/> whole for a run of <paramref name="command"/>, for as long as the caller holds the attempt.</summary>
    private static async Task<HeldLock> HoldAsync(OrchestrationKit kit, string tree, RunId? run = null, string command = "test")
    {
        var attempt = await kit.Harness.RunLock
            .TryAcquireAsync(new HarnessLayout(kit.Main, kit.Main), new LockRequest { Host = "local", Tree = tree, Scope = LockScope.TreeExclusive, RunId = run ?? RunId.New(), Command = command }, Token);

        return HeldLock.Of(attempt);
    }

    /// <summary>Takes <paramref name="tree"/> for one variant of a run of <paramref name="command"/>, as a leg working in a copy does.</summary>
    private static async Task<HeldLock> HoldSharedAsync(OrchestrationKit kit, string tree, RunId run, string variant = "debug", string command = "test")
    {
        var attempt = await kit.Harness.RunLock
            .TryAcquireAsync(
                new HarnessLayout(kit.Main, kit.Main),
                new LockRequest { Host = "local", Tree = tree, Variant = variant, Scope = LockScope.TreeShared, RunId = run, Command = command },
                Token)
            ;

        return HeldLock.Of(attempt);
    }

    /// <summary>
    /// Writes <paramref name="entries"/>, each allowing one leg at once, as the record of heavy legs the kit's agents read, and
    /// beside it what the queue keeps of them: the first holds the slot, and the others wait for it.
    /// </summary>
    private static void WriteSlots(OrchestrationKit kit, params SlotEntry[] entries)
    {
        AdmissionKit.Write(kit.Harness.Slots.Location, entries);
        File.WriteAllText(
            MachineDispatchQueue.QueuePathFor(kit.Harness.Slots.Location),
            JsonSerializer.Serialize(
                new DispatchRecord([.. entries.Select((entry, at) => new QueuedUnit(entry, "local/src", 1, 1, 10) { HeldSinceUtc = at == 0 ? entry.AskedUtc : null })], []),
                JsonStateFile.Options));
    }

    /// <summary>An entry of the heavy legs' record for the run holding <paramref name="tree"/> on <paramref name="host"/>, this process standing for it.</summary>
    private static SlotEntry InLine(OrchestrationKit kit, string tree, string run, string leg = "the-holder", int slots = 1, string host = "local")
        => new(kit.Harness.Identity.CurrentMachine, kit.Harness.Identity.CurrentId, run, DateTimeOffset.UtcNow, "test", leg, host, tree, slots, kit.Harness.Identity.Current);

    /// <summary>A leg's copy of the worktree at <paramref name="path"/>, as a sync makes one.</summary>
    private static async Task<string> LegCopyAsync(OrchestrationKit kit, string path)
    {
        await kit.Harness.LocalTransport.CreateRootAsync(path, CopyMark.Complete, Token);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "main.c"), "int main;");

        return path;
    }

    /// <summary>
    /// A dry run of a fold whose request is sound names a run that holds the agent's worktree, exits 13, and its last
    /// line says both things a reader needs: that nothing in the request needs correcting, and that waiting is all there
    /// is to do. The run gone, the same dry run exits 0 and prints no holder.
    /// </summary>
    [Fact]
    public async Task ASoundDryRunOfAFoldNamesTheRunHoldingTheWorktree_AndIsRefusedUntilItHasEnded()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        await using var held = await HoldAsync(kit, worktree);

        var dry = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.StartsWith("dry run: folding agent 'ag' of 'o1' writes 1 path(s) into the main tree", dry.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            "and nothing in this request needs correcting; --apply is refused now only because a run holds what it needs, named on the line(s) 'held now:' above: "
                + "run the same command again once that run has ended or is stopped",
            dry.Message,
            StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        Assert.Contains(dry.Details!, line => line.EndsWith(", running 'test'.", StringComparison.Ordinal));

        await held.DisposeAsync();

        var free = await kit.FoldAsync("ag", apply: false);

        Assert.True(free.Succeeded, OrchestrationKit.Describe(free));
        Assert.DoesNotContain("held now:", free.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(free.Details ?? [], line => line.StartsWith("held now:", StringComparison.Ordinal));    }

    /// <summary>
    /// A dry run refused for its own request names the run that holds the worktree too, and never says that nothing in
    /// the request needs correcting: its last line is the one sentence that a run also holds what its --apply needs.
    /// </summary>
    [Fact]
    public async Task ADryRunRefusedForItsOwnRequestNamesTheRunToo_AndNeverSaysNothingNeedsCorrecting()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        await using var held = await HoldAsync(kit, worktree);

        var dry = await kit.FoldAsync("ag", apply: false, new FoldAllowances { Merge = ["src/typo.txt"] });

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.EndsWith(". A run also holds what --apply needs, named on the line(s) 'held now:' above.", dry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("nothing in this request needs correcting", dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A holder that holds one variant of the tree is named as the one owner of a tree with its host and its variant
    /// spells it - the same words the --apply's own refusal says, in the same order.
    /// </summary>
    [Fact]
    public async Task AVariantHoldingHolder_IsNamedAsTheOneOwnerSpellsATreeWithItsHostAndVariant()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);

        await using var held = await HoldSharedAsync(kit, worktree, RunId.New(), variant: "debug");

        var dry = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{worktree}' variant 'debug' on local is held by ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Every holder is named, in the lock file's order: two runs each holding one variant of the worktree - which a
    /// fold's --apply, taking the tree whole, refuses both - give two lines, not one.
    /// </summary>
    [Fact]
    public async Task TwoRunsEachHoldingAVariantOfTheWorktree_AreBothNamed_ByTheDryRunThatTakesTheTree()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);

        await using var one = await HoldSharedAsync(kit, worktree, RunId.New(), variant: "debug");
        await using var two = await HoldSharedAsync(kit, worktree, RunId.New(), variant: "release");

        var dry = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Equal(2, dry.Details!.Count(line => line.StartsWith("held now: ", StringComparison.Ordinal)));
        Assert.Contains(dry.Details!, line => line.Contains("variant 'debug'", StringComparison.Ordinal));
        Assert.Contains(dry.Details!, line => line.Contains("variant 'release'", StringComparison.Ordinal));
    }

    /// <summary>The dry runs of delete-agent, refresh-agent and rebase-agent name the run that holds what their applies take, in the same sentence.</summary>
    [Fact]
    public async Task TheDryRunsOfTheOtherThreeVerbsEndInTheSameSentence()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");

        await using (await HoldAsync(kit, worktree))
        {
            var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: false, Token);

            Assert.Equal(HarnessExit.Refused, refreshed.ExitCode);
            Assert.EndsWith(TreeHolders.Blocked, refreshed.Message, StringComparison.Ordinal);
        }

        await using (await HoldAsync(kit, worktree))
        {
            var deleted = await kit.DeleteAsync("ag", apply: false);

            Assert.Equal(HarnessExit.Refused, deleted.ExitCode);
            Assert.EndsWith(TreeHolders.Blocked, deleted.Message, StringComparison.Ordinal);
        }

        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted edit\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a committed change", Token);

        await using (await HoldAsync(kit, worktree))
        {
            var moved = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: false, Token);

            Assert.Equal(HarnessExit.Refused, moved.ExitCode);
            Assert.EndsWith(TreeHolders.Blocked, moved.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A fold's --apply takes the main tree beside the worktree, so its dry run asks the lock for both: a run holding the
    /// main tree refuses it, exit 13, saying nothing in the request needs correcting, and is named on a <c>held now:</c>
    /// line.
    /// </summary>
    [Fact]
    public async Task AFoldsDryRun_IsRefusedWhileARunHoldsTheMainTree()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AFoldToMakeAsync(temp);

        await using var held = await HoldAsync(kit, kit.Main);

        var dry = await kit.FoldAsync("ag", apply: false);

        HeldOffTheMainTree(dry, kit.Main);
    }

    /// <summary>A refresh's --apply takes the main tree beside the worktree: a run holding the main tree refuses its dry run, exit 13, named.</summary>
    [Fact]
    public async Task ARefreshsDryRun_IsRefusedWhileARunHoldsTheMainTree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");

        await using var held = await HoldAsync(kit, kit.Main);

        var dry = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: false, Token);

        HeldOffTheMainTree(dry, kit.Main);
    }

    /// <summary>A live agent's deletion folds it, so its --apply takes the main tree beside the worktree: a run holding the main tree refuses its dry run, exit 13, named.</summary>
    [Fact]
    public async Task ALiveAgentsDeletionsDryRun_IsRefusedWhileARunHoldsTheMainTree()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AFoldToMakeAsync(temp);

        await using var held = await HoldAsync(kit, kit.Main);

        var dry = await kit.DeleteAsync("ag", apply: false);

        HeldOffTheMainTree(dry, kit.Main);
    }

    /// <summary>A sound dry run a run holding the main tree refuses: exit 13, its summary ending in the words that waiting is all there is to do, the run on a <c>held now:</c> line.</summary>
    private static void HeldOffTheMainTree(CommandOutcome dry, string main)
    {
        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.EndsWith(TreeHolders.Blocked, dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{main}' on local is held by ", StringComparison.Ordinal));
    }

    /// <summary>
    /// With <c>--json</c>, a dry run of refresh-agent or rebase-agent that a run holds off answers one document, as fold-agent's
    /// and delete-agent's do: request sound - nothing to correct, only to wait - and the run in <c>heldNow</c>.
    /// </summary>
    [Fact]
    public async Task WithJson_HeldDryRunsOfARefreshAndARebase_AnswerSound_NamingTheRun()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted edit\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a committed change", Token);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        string[][] commands = [["refresh-agent", "o1", "ag", "a.txt", "--json"], ["rebase-agent", "o1", "ag", "--json"]];

        foreach (var command in commands)
        {
            var answered = await CliRunner.RunAsync(command, Token, workingDirectory: kit.Main);

            Assert.Equal(HarnessExit.Refused, answered.ExitCode);
            var document = JsonNode.Parse(answered.StandardOutput.TrimEnd())!;
            Assert.Equal("sound", document["request"]!.GetValue<string>());
            Assert.False(document["applied"]!.GetValue<bool>());
            var holder = document["heldNow"]!.AsArray().Single()!;
            Assert.Equal(worktree, holder["path"]!.GetValue<string>());
            Assert.Equal(run.Value, holder["run"]!.GetValue<string>());
        }
    }

    /// <summary>
    /// A dry run asks the run lock for exactly the trees its --apply takes: a rebase takes the worktree alone, so a run
    /// holding the main tree does not refuse it, and a run holding a copy of the worktree - which no fold, refresh or
    /// rebase writes - is named by none of them.
    /// </summary>
    [Fact]
    public async Task ADryRunAsksOnlyWhatItsApplyTakes()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted edit\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a committed change", Token);
        var copy = await LegCopyAsync(kit, Path.Combine(worktree, ".legs", "357e24c"));
        var copyRun = RunId.New();

        await using (await HoldAsync(kit, kit.Main))
        {
            var moved = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: false, Token);

            Assert.True(moved.Succeeded, OrchestrationKit.Describe(moved));
        }

        await using var holdingTheCopy = await HoldSharedAsync(kit, copy, copyRun);

        var folded = await kit.FoldAsync("ag", apply: false);
        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: false, Token);
        var movedToo = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: false, Token);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.True(movedToo.Succeeded, OrchestrationKit.Describe(movedToo));
    }

    /// <summary>
    /// A dry run of a deletion that only a leg copy of the worktree keeps is unfinished as its --apply would be - exit
    /// 21, saying the apply would go as far as the removal and could not finish it - and the copy is named in its
    /// family's own words, on its own line, which the ending points at: no <c>held now:</c> line names it. With the
    /// worktree held as well, the dry run is refused, exit 13.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionThatOnlyACopyHolds_IsUnfinishedAsItsApplyWouldBe()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var copy = await LegCopyAsync(kit, Path.Combine(worktree, ".legs", "357e24c"));
        var copyRun = RunId.New();

        await using var holdingTheCopy = await HoldSharedAsync(kit, copy, copyRun);

        var dry = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Incomplete, dry.ExitCode);
        Assert.EndsWith(
            "and nothing in this request needs correcting; --apply would go as far as its removal now and could not finish it, because a run or a sweep holds a "
                + "copy of its worktree, named above with what holds it: run it once that has ended or is stopped, or run it now and run delete-agent again "
                + "afterwards",
            dry.Message,
            StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"left the leg copy '{copy}' kept in it: a run still running holds it: ", StringComparison.Ordinal));
        Assert.Contains(dry.Details!, line => line.Contains($"run {copyRun.Value}", StringComparison.Ordinal));
        Assert.DoesNotContain(dry.Details!, line => line.StartsWith("held now:", StringComparison.Ordinal));

        await using var held = await HoldAsync(kit, worktree);

        var refused = await kit.DeleteAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.EndsWith(TreeHolders.Blocked, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With <c>--json</c>, the run holding a leg copy kept in the worktree - all that leaves a deletion's dry run
    /// unfinished - is in <c>heldNow</c>, as every holder that decides the code is: <c>holds</c> <c>copy</c>, named
    /// from its entry in the lock, with where its leg stands, and <c>said</c> the line its family says of the copy, which
    /// is among the lines. The lines, <c>heldNow</c> and the exit code agree.
    /// </summary>
    [Fact]
    public async Task WithJson_ARunHoldingALegCopyKeptInTheWorktree_IsInHeldNow_SaidAsItsLineSaysIt()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var copy = await LegCopyAsync(kit, Path.Combine(worktree, ".legs", "357e24c"));
        var copyRun = RunId.New();

        await using var holdingTheCopy = await HoldSharedAsync(kit, copy, copyRun, variant: "debug", command: "test");

        var answered = await CliRunner.RunAsync(["delete-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Incomplete, answered.ExitCode);
        var document = JsonNode.Parse(answered.StandardOutput.TrimEnd())!;
        Assert.Equal(HarnessExit.Incomplete, document["exitCode"]!.GetValue<int>());
        Assert.Equal("sound", document["request"]!.GetValue<string>());
        var holder = document["heldNow"]!.AsArray().Single()!;
        Assert.Equal("copy", holder["holds"]!.GetValue<string>());
        Assert.Equal(copy, holder["path"]!.GetValue<string>());
        Assert.Equal("local", holder["host"]!.GetValue<string>());
        Assert.Equal("debug", holder["variant"]!.GetValue<string>());
        Assert.Equal(copyRun.Value, holder["run"]!.GetValue<string>());
        Assert.Equal("test", holder["command"]!.GetValue<string>());
        Assert.Equal("no-slot", holder["standing"]!.GetValue<string>());
        var said = holder["said"]!.GetValue<string>();
        Assert.StartsWith($"left the leg copy '{copy}' kept in it: a run still running holds it: ", said, StringComparison.Ordinal);
        Assert.Contains(said, document["lines"]!.AsArray().Select(line => line!.GetValue<string>()));
    }

    /// <summary>
    /// Where a holder's leg stands is said from this machine's record of its heavy legs: one that asked for no slot is
    /// said to be running, one in line is said to wait with how many legs are ahead of it, and one holding a slot is
    /// said to hold it.
    /// </summary>
    [Fact]
    public async Task WhereAHoldersLegStandsIsSaidFromTheRecordOfHeavyLegs()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var waiting = RunId.New();

        await using var held = await HoldAsync(kit, worktree, waiting);

        WriteSlots(
            kit,
            InLine(kit, "/src/first", "run-first", "first"),
            InLine(kit, "/src/second", "run-second", "second"),
            InLine(kit, worktree, waiting.Value));

        var dry = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"held now: '{worktree}' on local is held by pid {kit.Harness.Identity.CurrentId}, run {waiting.Value}, since ", StringComparison.Ordinal));
        Assert.Contains(dry.Details!, line => line.EndsWith(", whose leg has not started: it waits for a heavy-leg slot, 2 leg(s) ahead of it.", StringComparison.Ordinal));

        WriteSlots(kit, InLine(kit, worktree, waiting.Value));

        var holding = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, holding.ExitCode);
        Assert.Contains(holding.Details!, line => line.EndsWith(", whose leg holds a heavy-leg slot: it runs, or starts as soon as the memory and the room allow.", StringComparison.Ordinal));
    }

    /// <summary>
    /// Where a holder's leg stands is joined to the lock's entry by the run and the tree both name: one run on two trees,
    /// holding a slot on the first and waiting on the second, stands as the tree asked about says - not as its other tree
    /// does.
    /// </summary>
    [Fact]
    public async Task OneRunOnTwoTrees_StandsWithTheTreeAskedAbout()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        WriteSlots(
            kit,
            InLine(kit, "/src/first", run.Value, "first"),
            InLine(kit, "/src/second", "run-other", "other"),
            InLine(kit, worktree, run.Value));

        var dry = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal)
                && line.EndsWith(", whose leg has not started: it waits for a heavy-leg slot, 2 leg(s) ahead of it.", StringComparison.Ordinal));
    }

    /// <summary>
    /// Where the worktrees root is a link, a leg naming the worktree through it waits in this machine's line under that
    /// spelling, and the lock keeps its entry so spelled: the fold, which takes the worktree as git names it, meets the
    /// run all the same, the place in line is joined to its entry, so the dry run says the leg waits, naming the worktree
    /// as the run spelled it - and the --apply's refusal names it as the fold asked for it, with the same words after.
    /// </summary>
    [Fact]
    public async Task AHoldersPlaceInLine_IsJoinedToItsEntry_ThoughTheFoldSpellsTheWorktreeAnotherWay()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, settings: OrchestrationKit.SettingsWith(root: "wt-link"));

        // Made where the root is a directory - a making through a link on its way is refused - and the root then moved to
        // another place and linked to, as worktrees moved to another disk are.
        await kit.CreateAgentAsync("ag");
        Directory.Move(Path.Combine(kit.Main, "wt-link"), elsewhere.Combine("wt-real"));
        TestLinks.DirectoryLink(Path.Combine(kit.Main, "wt-link"), elsewhere.Combine("wt-real"));
        var worktree = WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag").PathUnder(Path.Combine(kit.Main, "wt-link"));
        var reached = kit.Harness.FileSystem.ResolveLinks(worktree);
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);
        WriteSlots(kit, InLine(kit, "/src/first", "run-first", "first"), InLine(kit, worktree, run.Value));

        var dry = await kit.FoldAsync("ag", apply: false);
        var applied = await kit.FoldAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal)
                && line.EndsWith(", whose leg has not started: it waits for a heavy-leg slot, 1 leg(s) ahead of it.", StringComparison.Ordinal));
        Assert.Equal(HarnessExit.Refused, applied.ExitCode);
        Assert.StartsWith($"'{reached}' on local is held by ", applied.Message, StringComparison.Ordinal);
        Assert.EndsWith(", whose leg has not started: it waits for a heavy-leg slot, 1 leg(s) ahead of it. Nothing was changed; run it again once that is done.", applied.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A dry run of a deletion names the run that holds what its --apply takes whether its own request is refused or not:
    /// refused over a path --merge names that the fold weighs not, which its --apply meets under its hold, it ends in the one
    /// clause; refused because the agent is not whole, which its --apply refuses before it takes anything, it keeps that
    /// refusal's own code and summary, as that --apply answers it (DryRuns.Answer, ApplyMeets.BeforeItsHold) - both with the
    /// holder on a line of their own.
    /// </summary>
    [Fact]
    public async Task ADryRunOfADeletionRefusedForItsOwnRequest_NamesTheRunToo_HoweverItIsRefused()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);

        await using (await HoldAsync(kit, worktree))
        {
            var refused = await kit.DeleteAsync("ag", apply: false, new FoldAllowances { Merge = ["src/typo.txt"] });

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.EndsWith(TreeHolders.AlsoHeld, refused.Message, StringComparison.Ordinal);
            Assert.Contains(refused.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        }

        File.Delete(kit.Layout.SeedFile("ag"));

        await using (await HoldAsync(kit, worktree))
        {
            var notWhole = await kit.DeleteAsync("ag", apply: false);
            var applied = await kit.DeleteAsync("ag", apply: true);

            Assert.Equal((HarnessExit.Refused, applied.Message), (notWhole.ExitCode, notWhole.Message));
            Assert.Equal(HarnessExit.Refused, applied.ExitCode);
            Assert.DoesNotContain(TreeHolders.AlsoHeld, notWhole.Message, StringComparison.Ordinal);
            Assert.Contains(notWhole.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by ", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A lock file that cannot be read refuses the dry run, exit 13, saying why - its --apply could not take its trees
    /// either - and <c>--json</c> answers with <c>heldNow</c> null and the reason in <c>heldUnread</c>. A record of
    /// heavy legs that cannot be read names the holders without the words that say where their legs stand, and one line
    /// says why; the exit code is what the holder makes it.
    /// </summary>
    [Fact]
    public async Task ALockThatCannotBeReadRefusesTheDryRun_ARecordThatCannotBeReadNamesTheHoldersBarely()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        await using var held = await HoldAsync(kit, worktree);
        var slots = kit.Harness.Slots.Location;

        AdmissionKit.Write(slots, InLine(kit, worktree, RunId.New().Value));
        File.WriteAllText(layout.LockFile, "not the lock");

        var dry = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.EndsWith("; --apply is refused until the lock file can be read", dry.Message, StringComparison.Ordinal);
        Assert.StartsWith("dry run: folding agent 'ag' of 'o1' writes 1 path(s) into the main tree", dry.Message, StringComparison.Ordinal);

        var answered = await CliRunner.RunAsync(["fold-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Refused, answered.ExitCode);
        var document = JsonNode.Parse(answered.StandardOutput.TrimEnd())!;
        Assert.Null(document["heldNow"]);
        Assert.StartsWith("The run lock '", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);

        File.Delete(layout.LockFile);
        await using var heldAgain = await HoldAsync(kit, worktree);
        File.WriteAllText(slots, "not the record");

        var barely = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, barely.ExitCode);
        Assert.Contains(barely.Details!, line => line.StartsWith($"held now: '{worktree}' on local is held by pid {kit.Harness.Identity.CurrentId}", StringComparison.Ordinal));
        Assert.Contains(barely.Details!, line => line.EndsWith(", running 'test'.", StringComparison.Ordinal));
        Assert.DoesNotContain("whose leg", barely.Details![^1], StringComparison.Ordinal);
        Assert.StartsWith("where each run's leg stands cannot be told: ", barely.Details![^1], StringComparison.Ordinal);

        // Where the record could not be read, where the holder's leg stands is not known: never said to be a leg that
        // asked for no slot.
        var unknown = JsonNode.Parse((await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, Token, json: true)).Data[0])!;
        var holder = unknown["heldNow"]!.AsArray().Single()!;

        Assert.Equal(worktree, holder["path"]!.GetValue<string>());
        Assert.Null(holder["standing"]);
        Assert.Null(holder["ahead"]);
    }

    /// <summary>
    /// A lock file that cannot be read refuses a deletion's dry run alike whether a leg copy is kept in the worktree or
    /// not - exit 13, request refused as the lock's failure has it, its summary ending in why its --apply could not take its trees, the same lines: the
    /// --apply is refused at its hold before it goes anywhere near the removal, so the dry run asks nothing of it - neither
    /// saying it would go as far as that nor asking that same lock of the copy again. Red where a dry run asks the removal
    /// though the --apply could not take its trees (AgentService.DryRemovalAsync).
    /// </summary>
    [Fact]
    public async Task ALockThatCannotBeRead_RefusesADeletionsDryRunAlike_WithALegCopyKeptInTheWorktreeOrWithout()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        File.WriteAllText(new HarnessLayout(kit.Main, kit.Main).LockFile, "not the lock");

        var without = JsonNode.Parse((await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        var copy = Path.Combine(worktree, HarnessLayout.LegsDirectoryName, "357e24c");
        await LegCopyAsync(kit, copy);

        var with = JsonNode.Parse((await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        foreach (var document in new[] { without, with })
        {
            Assert.Equal(HarnessExit.Refused, document["exitCode"]!.GetValue<int>());
            Assert.Equal("refused", document["request"]!.GetValue<string>());
            Assert.EndsWith("; --apply is refused until the lock file can be read", document["summary"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.DoesNotContain("could not finish it", document["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        }

        Assert.Equal(without["lines"]!.ToJsonString(), with["lines"]!.ToJsonString());
    }

    /// <summary>
    /// An --apply whose lock file does not read is refused at its hold as its dry run is refused: in the lock's own code (13),
    /// heldNow null and heldUnread the lock, its request refused as the lock's failure has it - the verb's own document, never
    /// the empty one of a command stopped before anything is weighed. Red where the hold raises the lock's failure rather than
    /// answering it (AgentService.HoldAsync).
    /// </summary>
    [Fact]
    public async Task AnApplyWhoseLockDoesNotRead_IsAnsweredAsItsDryRunIs()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AFoldToMakeAsync(temp);
        File.WriteAllText(new HarnessLayout(kit.Main, kit.Main).LockFile, "not the lock");

        foreach (var apply in new[] { false, true })
        {
            var answered = await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply, discardUncommitted: false, Token, json: true);
            var document = JsonNode.Parse(Assert.Single(answered.Data))!;

            Assert.Equal(
                (HarnessExit.Refused, apply, "refused"),
                (document["exitCode"]!.GetValue<int>(), document["applied"]!.GetValue<bool>(), document["request"]!.GetValue<string>()));
            Assert.Null(document["heldNow"]);
            Assert.StartsWith("The run lock '", document["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
        }

        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// What a verb's --apply refuses before it takes anything - an agent that is not whole, which fold-agent, refresh-agent,
    /// rebase-agent and delete-agent each refuse before their hold - its dry run answers in that refusal's own code over a lock
    /// file the disk would not give, as its --apply ends (13, never the lock's 16), its request refused, naming the lock all
    /// the same (heldUnread) and nobody held (heldNow null). Red where the dry run puts the lock above a refusal its --apply
    /// meets first (DryRuns.Answer, ApplyMeets.BeforeItsHold).
    /// </summary>
    /// <param name="verb">The verb asked.</param>
    [Theory]
    [InlineData("fold-agent")]
    [InlineData("refresh-agent")]
    [InlineData("rebase-agent")]
    [InlineData("delete-agent")]
    public async Task ARefusalItsApplyMeetsBeforeItsHold_KeepsItsCodeInTheDryRun_OverALockTheDiskWouldNotGive(string verb)
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AFoldToMakeAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "[]\n");
        File.Delete(kit.Layout.SeedFile("ag"));
        var disk = new Held(kit.Harness.FileSystem, layout.LockFile, denied: true);
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        var locked = Assert.Throws<HarnessException>(() => new RunLock(disk, kit.Harness.Output, kit.Harness.Identity, kit.Harness.HostCopyRecord).Read(layout));

        Task<CommandOutcome> Asked(bool apply) => verb switch
        {
            "fold-agent" => agents.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply, Token, json: true),
            "refresh-agent" => agents.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("docs"), apply, Token, json: true),
            "rebase-agent" => agents.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply, Token, json: true),
            _ => agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply, discardUncommitted: false, Token, json: true),
        };

        var dry = JsonNode.Parse(Assert.Single((await Asked(apply: false)).Data))!;
        var applied = await Asked(apply: true);

        Assert.Equal(HarnessExit.FileFailed, locked.ExitCode);
        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (dry["exitCode"]!.GetValue<int>(), applied.ExitCode));
        Assert.StartsWith("Agent 'ag' of 'o1' is not whole - making it stopped part way: ", dry["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("refused", dry["request"]!.GetValue<string>());
        Assert.Null(dry["heldNow"]);
        Assert.Equal(locked.Message.TrimEnd('.'), dry["heldUnread"]!.GetValue<string>());
    }

    /// <summary>
    /// What refresh-agent and rebase-agent weigh of a path both trees changed is met by their --apply before its hold - a clean
    /// merge nobody consented to, a conflict refused - so their dry run answers it in its own code over a lock file the disk
    /// would not give, as that --apply ends (13, never the lock's 16): the same summary, the request as the weighing has it
    /// (needs-consent, refused), the lock named all the same (heldUnread) and nobody held (heldNow null). Red where either verb's
    /// dry run puts the lock above what its weighing refuses (AgentService.RefreshAsync's Weighs, RebaseAsync's stop:
    /// ApplyMeets.BeforeItsHold).
    /// </summary>
    /// <param name="verb">The verb asked.</param>
    /// <param name="conflicts">Whether the main tree changes the agent's line too, so the merge conflicts.</param>
    /// <param name="request">What the request stands as.</param>
    [Theory]
    [InlineData("refresh-agent", false, "needs-consent")]
    [InlineData("rebase-agent", false, "needs-consent")]
    [InlineData("rebase-agent", true, "refused")]
    public async Task WhatARefreshOrARebaseWeighsBeforeItsHold_KeepsItsCodeInTheDryRun_OverALockTheDiskWouldNotGive(string verb, bool conflicts, string request)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Both = "src/m.txt";
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file both trees will change", Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, Both, AgentFoldMergeTests.Text((2, "AGENT 2")));
        OrchestrationKit.Write(kit.Main, Both, conflicts ? AgentFoldMergeTests.Text((2, "MAIN 2")) : AgentFoldMergeTests.Text((9, "MAIN 9")));
        await kit.Harness.CommitAllAsync(kit.Main, "the main tree's change", Token);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        File.WriteAllText(layout.LockFile, "[]\n");
        var disk = new Held(kit.Harness.FileSystem, layout.LockFile, denied: true);
        var agents = kit.Harness.Agents(disk, kit.Harness.AnchorRegistryService);
        var locked = Assert.Throws<HarnessException>(() => new RunLock(disk, kit.Harness.Output, kit.Harness.Identity, kit.Harness.HostCopyRecord).Read(layout));

        Task<CommandOutcome> Asked(bool apply) => verb == "refresh-agent"
            ? agents.RefreshAsync(kit.Main, "o1", "ag", new RefreshRequest { Paths = ["src"] }, apply, Token, json: true)
            : agents.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply, Token, json: true);

        var dry = JsonNode.Parse(Assert.Single((await Asked(apply: false)).Data))!;
        var applied = await Asked(apply: true);

        Assert.Equal(HarnessExit.FileFailed, locked.ExitCode);
        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (dry["exitCode"]!.GetValue<int>(), applied.ExitCode));
        Assert.Equal(applied.Message, dry["summary"]!.GetValue<string>());
        Assert.Equal(request, dry["request"]!.GetValue<string>());
        Assert.Null(dry["heldNow"]);
        Assert.Equal(locked.Message.TrimEnd('.'), dry["heldUnread"]!.GetValue<string>());
        Assert.Equal(AgentFoldMergeTests.Text((2, "AGENT 2")), OrchestrationKit.Read(worktree, Both));
    }

    /// <summary>
    /// A lock file that cannot be read refuses a deletion's dry run alike whether a host keeps a copy of the worktree or
    /// not: the copies hosts keep are asked of the lock with the trees the --apply takes, so the one row for a lock that
    /// cannot be read decides - the same request, nobody named, the same reason why and the same lines - never a refusal
    /// that says the lock was read and nobody holds anything.
    /// </summary>
    [Fact]
    public async Task ALockThatCannotBeRead_RefusesADeletionsDryRunAlike_WithAHostsCopyRecordedOrWithout()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));
        File.WriteAllText(layout.LockFile, "not the lock");

        var without = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(layout, new HostCopyEntry(WorktreeAddress.Nested("o1", "ag").CopyName, "ssh pi", "/home/pi/repo--wt--o1--ag", worktree));

        var with = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        Assert.Equal(HarnessExit.Refused, with["exitCode"]!.GetValue<int>());
        Assert.Equal("refused", with["request"]!.GetValue<string>());
        Assert.Null(with["heldNow"]);
        Assert.StartsWith("The run lock '", with["heldUnread"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith("; --apply is refused until the lock file can be read", with["summary"]!.GetValue<string>(), StringComparison.Ordinal);

        foreach (var member in new[] { "exitCode", "summary", "request", "heldNow", "heldUnread", "lines" })
        {
            Assert.Equal(without[member]?.ToJsonString(), with[member]?.ToJsonString());
        }
    }

    /// <summary>
    /// With <c>--json</c>, a holder's leg waiting in line says how many legs are ahead of it - and one holding a slot says
    /// none, as no line is ahead of it.
    /// </summary>
    [Fact]
    public async Task WithJson_AHoldersLegInLineSaysHowManyAreAhead_AndOneHoldingASlotNone()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        WriteSlots(kit, InLine(kit, "/src/first", "run-first", "first"), InLine(kit, "/src/second", "run-second", "second"), InLine(kit, worktree, run.Value));

        var waiting = JsonNode.Parse((await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, Token, json: true)).Data[0])!["heldNow"]!.AsArray().Single()!;

        Assert.Equal("waiting", waiting["standing"]!.GetValue<string>());
        Assert.Equal(2, waiting["ahead"]!.GetValue<int>());

        WriteSlots(kit, InLine(kit, worktree, run.Value));

        var holding = JsonNode.Parse((await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, Token, json: true)).Data[0])!["heldNow"]!.AsArray().Single()!;

        Assert.Equal("holds-slot", holding["standing"]!.GetValue<string>());
        Assert.Null(holding["ahead"]);
    }

    /// <summary>
    /// A leg on an ssh host asks that host for its slot, as that host's own record says, whatever this machine's record
    /// holds: where this machine's record cannot be read, a run holding a host's copy of the worktree is still said to ask
    /// that host - on its <c>held now:</c> line and as <c>on-host</c> in <c>heldNow</c> - and only a leg of this machine
    /// is said without where it stands. This machine's record is read only for a leg of this machine, so neither that
    /// holder nor nobody at all has a line say it cannot be read.
    /// </summary>
    [Fact]
    public async Task AnSshHoldersLegAsksThatHost_WhereThisMachinesRecordOfHeavyLegsCannotBeRead()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var copy = "/home/pi/repo--wt--o1--ag";
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(layout, new HostCopyEntry(WorktreeAddress.Nested("o1", "ag").CopyName, "ssh pi", copy, worktree));

        Directory.CreateDirectory(Path.GetDirectoryName(kit.Harness.Slots.Location)!);
        File.WriteAllText(kit.Harness.Slots.Location, "not the record");

        var free = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.True(free.Succeeded, OrchestrationKit.Describe(free));
        Assert.DoesNotContain(free.Details ?? [], line => line.StartsWith("where each run's leg stands cannot be told: ", StringComparison.Ordinal));

        var attempt = await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "ssh pi", Tree = copy, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "test" },
            Token);

        await using var held = HeldLock.Of(attempt);

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"held now: '{copy}' on ssh pi is held by ", StringComparison.Ordinal)
                && line.EndsWith(", whose leg asks that host for its slot: whether it runs or waits is recorded there.", StringComparison.Ordinal));
        Assert.DoesNotContain(dry.Details!, line => line.StartsWith("where each run's leg stands cannot be told: ", StringComparison.Ordinal));

        var document = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        Assert.Equal("on-host", document["heldNow"]!.AsArray().Single()!["standing"]!.GetValue<string>());
    }

    /// <summary>
    /// A leg in a WSL distribution asks this machine for its slot - the command that dispatched it asks for it here, where
    /// it runs - so a run holding a WSL distribution's copy of the worktree stands as this machine's line holds it: holding
    /// a slot, on its <c>held now:</c> line and as <c>holds-slot</c> in <c>heldNow</c>, never said to ask that host.
    /// </summary>
    [Fact]
    public async Task AWslHoldersLegStandsAsThisMachinesLineHoldsIt()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var wsl = HostId.Wsl("Ubuntu").ToString();
        var copy = "/home/u/repo--wt--o1--ag";
        var run = RunId.New();
        var agents = kit.Harness.Agents(
            kit.Harness.FileSystem,
            kit.Harness.AnchorRegistryService,
            hostCopies: new HostCopyRemover(new NoHosts(), new NoHosts(), kit.Harness.RunLock, kit.Harness.FileSystem, kit.Harness.Platform));
        new HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison)
            .Claim(layout, new HostCopyEntry(WorktreeAddress.Nested("o1", "ag").CopyName, wsl, copy, worktree));
        var attempt = await kit.Harness.RunLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = wsl, Tree = copy, Scope = LockScope.TreeExclusive, RunId = run, Command = "test" },
            Token);

        await using var held = HeldLock.Of(attempt);

        WriteSlots(kit, InLine(kit, copy, run.Value, host: wsl));

        var dry = await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token);

        Assert.Contains(
            dry.Details!,
            line => line.StartsWith($"held now: '{copy}' on {wsl} is held by ", StringComparison.Ordinal)
                && line.EndsWith(", whose leg holds a heavy-leg slot: it runs, or starts as soon as the memory and the room allow.", StringComparison.Ordinal));

        var document = JsonNode.Parse((await agents.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, discardUncommitted: false, Token, json: true)).Data[0])!;

        Assert.Equal("holds-slot", document["heldNow"]!.AsArray().Single()!["standing"]!.GetValue<string>());
    }

    /// <summary>
    /// Who holds what a deletion asks is told in work linear in the holders and the requests: as many copies hosts keep as
    /// copies kept in the worktree, each held by a run, are joined with the requests that name them through sets and an
    /// index of what is in the way, each list looked at once. The lists are handed in as views each read of which is a step,
    /// and the lock answers what is in the way as one (<see cref="Core.Work.Looked"/>), so a search of any of them is counted
    /// whatever the code names it. Each holder searched for in the list of what is asked, and each held copy in the list of
    /// what is in the way, grew as the square of them.
    /// </summary>
    [Fact]
    public async Task WhoHoldsManyCopies_IsToldInWorkLinearInTheHoldersAndTheRequests()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var holders = new TreeHolders(runLock, harness.Slots, harness.Identity);
        var asked = new Dictionary<int, (HarnessLayout Layout, IReadOnlyList<LockRequest> Removes, IReadOnlyList<KeptCopyLine> Kept)>();
        var held = new List<IReadOnlyList<RunLockHandle>>();

        try
        {
            foreach (var size in new[] { 1, 50, 100, 150 })
            {
                var root = Directory.CreateDirectory(temp.Combine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"s{size:D3}"))).FullName;
                var layout = new HarnessLayout(root, root);
                var names = Enumerable.Range(0, size).Select(at => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{at:D4}")).ToList();
                var copies = names.Select(name => Path.Combine(root, "wt", ".legs", name)).ToList();
                var onHosts = names.Select(name => $"/home/pi/{Path.GetFileName(root)}/repo.worktree-{name}").ToList();
                var (attempts, _) = await runLock.TryAcquireEachAsync(
                    layout,
                    [.. copies.Select(copy => Core.Legs.LegCopies.Whole(copy, "test")), .. onHosts.Select(copy => HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy, RunId.New()))],
                    LockForce.Unoffered,
                    Token);

                Assert.All(attempts, attempt => Assert.True(attempt.Taken, attempt.HeldBy));
                held.Add([.. attempts.Select(attempt => attempt.Handle!)]);
                asked[size] = (
                    layout,
                    [.. onHosts.Select(copy => HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy, RunId.New()))],
                    [.. copies.Select(copy => KeptCopyLine.Held(copy, $"left the leg copy '{copy}' kept in it", new LockAsked(layout, Core.Legs.LegCopies.Whole(copy, WorktreeService.DeleteCommand))))]);
            }

            int Told(int size)
            {
                var read = holders.Read(asked[size].Layout, Core.Work.Looked<LockRequest>([]), Core.Work.Looked(asked[size].Removes), KeptCopiesAsked.Of(Core.Work.Looked(asked[size].Kept), [], ends: null));

                Assert.Null(read.Unread);
                return read.Holders.Count;
            }

            // Asked once before it is counted, so what a first reading of the machine does once is no step of a size.
            Assert.Equal(2, Told(1));

            LinearWork.Holds(size => () => Assert.Equal(2 * size, Told(size)), 50, "who holds many copies");
        }
        finally
        {
            foreach (var handles in held)
            {
                RunLockHandle.ReleaseTogether(handles);
            }
        }
    }

    /// <summary>
    /// Where each holder's leg stands is told in work linear in the holders and this machine's line of heavy legs: as many
    /// runs hold trees of this machine as stand in the line, each joined with its place through an index of the line made
    /// once. The line is answered as a view each read of which is a step (<see cref="Core.Work.Looked"/>), so a search of
    /// it is counted whatever the code names it. The line searched for each holder grew as the square of them.
    /// </summary>
    [Fact]
    public async Task WhereManyHoldersLegsStand_IsToldInWorkLinearInTheHoldersAndTheLine()
    {
        using var temp = new TempDirectory();
        var asked = new Dictionary<int, (TreeHolders Holders, HarnessLayout Layout, IReadOnlyList<LockRequest> Takes)>();
        var held = new List<IReadOnlyList<RunLockHandle>>();

        try
        {
            foreach (var size in new[] { 1, 50, 100, 150 })
            {
                var harness = new HarnessFactory();
                var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
                var root = Directory.CreateDirectory(temp.Combine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"s{size:D3}"))).FullName;
                var layout = new HarnessLayout(root, root);
                var trees = Enumerable.Range(0, size).Select(at => Path.Combine(root, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"t{at:D4}"))).ToList();
                var runs = trees.Select(_ => RunId.New()).ToList();
                var (attempts, _) = await runLock.TryAcquireEachAsync(
                    layout,
                    [.. trees.Select((tree, at) => new LockRequest { Host = "local", Tree = tree, Scope = LockScope.TreeExclusive, RunId = runs[at], Command = "test" })],
                    LockForce.Unoffered,
                    Token);

                Assert.All(attempts, attempt => Assert.True(attempt.Taken, attempt.HeldBy));
                held.Add([.. attempts.Select(attempt => attempt.Handle!)]);
                AdmissionKit.Write(
                    harness.Slots.Location,
                    [.. trees.Select((tree, at) => new SlotEntry(
                        harness.Identity.CurrentMachine,
                        harness.Identity.CurrentId,
                        runs[at].Value,
                        DateTimeOffset.UtcNow,
                        "test",
                        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"leg{at:D4}"),
                        "local",
                        tree,
                        1,
                        harness.Identity.Current))]);
                asked[size] = (
                    new TreeHolders(runLock, harness.Slots, harness.Identity),
                    layout,
                    [.. trees.Select(tree => new LockRequest { Host = "local", Tree = tree, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "fold" })]);
            }

            int Told(int size)
            {
                var read = asked[size].Holders.Read(asked[size].Layout, Core.Work.Looked(asked[size].Takes), [], KeptCopiesAsked.None);

                Assert.Null(read.Unread);
                Assert.Null(read.StandingUnread);
                Assert.All(read.Holders, holder => Assert.True(holder.Standing is HolderStanding.HoldsSlot or HolderStanding.Waiting, holder.Said));
                return read.Holders.Count;
            }

            // Asked once before it is counted, so what a first reading of the machine does once is no step of a size.
            Assert.Equal(1, Told(1));

            LinearWork.Holds(size => () => Assert.Equal(size, Told(size)), 50, "where many holders' legs stand", operations: true);
        }
        finally
        {
            foreach (var handles in held)
            {
                RunLockHandle.ReleaseTogether(handles);
            }
        }
    }

    /// <summary>
    /// The lock is read once for everything a deletion's dry run asks of it - the trees its --apply takes, the copies hosts
    /// keep, and each copy kept in the worktree that a run holds - so every holder is named from that one reading, never a
    /// copy's holder from a later one the lock may have changed by.
    /// </summary>
    [Fact]
    public async Task TheLockIsReadOnce_ForTheTreesTheHostsCopiesAndEachCopyKeptInTheWorktree()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var reads = new LockReadsCounted(harness.FileSystem, layout.LockFile);
        var runLock = new RunLock(reads, harness.Output, harness.Identity, harness.HostCopyRecord);
        var holders = new TreeHolders(runLock, harness.Slots, harness.Identity);
        var worktree = temp.Combine("wt");
        var copies = new[] { Path.Combine(worktree, ".legs", "357e24c"), Path.Combine(worktree, ".legs", "9a0b1c2") };
        var handles = new List<HeldLock>();

        foreach (var copy in copies)
        {
            var attempt = await runLock.TryAcquireAsync(layout, Core.Legs.LegCopies.Whole(copy, "test"), Token);
            handles.Add(HeldLock.Of(attempt));
        }

        try
        {
            var kept = copies.Select(copy => KeptCopyLine.Held(copy, $"left the leg copy '{copy}' kept in it", new LockAsked(layout, Core.Legs.LegCopies.Whole(copy, WorktreeService.DeleteCommand)))).ToList();

            reads.Count = 0;

            var held = holders.Read(
                layout,
                [new LockRequest { Host = HostId.Local.ToString(), Tree = worktree, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = AgentService.DeleteCommand }],
                [HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/repo--wt--wt", RunId.New())],
                KeptCopiesAsked.Of(kept, [], ends: null));

            Assert.Equal(1, reads.Count);
            Assert.Null(held.Unread);
            Assert.Equal(copies, held.Holders.Select(holder => holder.Path));
            Assert.All(held.Holders, holder => Assert.True(holder.HoldsKeptCopy));
        }
        finally
        {
            foreach (var handle in handles)
            {
                await handle.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// A lock file that reads, one of whose entries names a tree on this machine whose way the disk would not give, is never
    /// read as a lock that does not read: the reading of who holds answers that failure in its own field, its own code (16)
    /// and words, naming the tree and its own remedy - never a lock file to wait on until it can be read, and never raised -
    /// naming nobody, and saying it as what kept who holds from being told. Red where the reading takes whatever it met for a
    /// lock that cannot be read (TreeHolders.Read, RunLock.Unread), or raises it (TreeHeld.Failed).
    /// </summary>
    [Fact]
    public async Task ALockThatReads_WhoseEntryNamesATreeThatCannotBeKeyed_IsAnsweredInItsOwnWords_NeverReadAsUnread()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;

        await using var held = await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
            layout,
            new LockRequest { Host = HostId.Local.ToString(), Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" },
            Token);

        var holders = new TreeHolders(new RunLock(new RunLockTests.WalkFails(harness.FileSystem, elsewhere), harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);
        var read = holders.Read(
            layout,
            [new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = AgentService.FoldCommand }],
            [],
            KeptCopiesAsked.None);
        Assert.Equal(HeldFailureMet.Hold, read.FirstFailed?.Met);
        var failed = Assert.IsType<HarnessException>(read.FirstFailed?.Failure);
        const string Said = "The run lock keys '{0}' by where it leads, and that cannot be told: {1} Until it can be, a run holding it by another spelling cannot be told from none";

        Assert.Equal(
            (HarnessExit.FileFailed, string.Format(System.Globalization.CultureInfo.InvariantCulture, Said, elsewhere, RunLockTests.WalkFails.Why) + "."),
            (failed.ExitCode, failed.Message));
        Assert.False(RunLock.Unread(failed));
        Assert.Null(read.Unread);
        Assert.Empty(read.Holders);
        Assert.Equal(
            [string.Format(System.Globalization.CultureInfo.InvariantCulture, Said, elsewhere, RunLockTests.WalkFails.Why)],
            read.Untold.Select(untold => untold.Said));
        Assert.False(read.Whole);
    }

    /// <summary>
    /// An entry naming a tree on this machine whose way the disk would not give, in a lock read apart for a copy kept in the
    /// worktree - the copy's own, or the record of the places of hosts' copies - is met by the --apply only as it
    /// removes that copy, which alone takes that lock: the reading answers it as met there, in its own words, the line a dry run
    /// says naming the removal (HeldFailure.Said), never as met at the hold, and names nobody that lock would - the copy its
    /// family says is held is held all the same, by nobody named. Red where a lock read apart is answered as the repository's
    /// (TreeHolders.Read, HeldFailureMet), or where the copy is told by no holder at all, which would let a dry run read as one
    /// nothing holds off.
    /// </summary>
    /// <param name="place">Which lock read apart names the tree: a copy's own, or the record of the places of hosts' copies.</param>
    [Theory]
    [InlineData("copy")]
    [InlineData("places")]
    public async Task AnEntryWhoseTreeCannotBeKeyed_InALockReadApart_IsAnsweredAsMetAtTheRemoval(string place)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var copy = Directory.CreateDirectory(temp.Combine("copy")).FullName;
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var taken = new LockRequest { Host = HostId.Local.ToString(), Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var asked = place == "copy"
            ? Core.Legs.LegCopies.InIt(copy)
            : runLock.PlaceAsked(new LockRequest { Host = HostId.Local.ToString(), Tree = copy, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = WorktreeService.DeleteCommand });
        await using var held = HeldLock.Of(place == "copy" ? await runLock.TryAcquireAsync(asked.Lock, taken, Token) : await runLock.TryHoldPlaceAsync(taken, static said => said, Token));
        var holders = new TreeHolders(new RunLock(new RunLockTests.WalkFails(harness.FileSystem, elsewhere), harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);

        var read = holders.Read(
            layout,
            [],
            [],
            KeptCopiesAsked.Of(Core.Work.Looked([KeptCopyLine.Held(copy, $"left the leg copy '{copy}' kept in it", asked)]), [], ends: null));

        Assert.Equal(HeldFailureMet.ApartAtRemoval, read.FirstFailed?.Met);
        Assert.Null(read.Unread);
        Assert.Equal([(copy, null, null)], read.Holders.Select(holder => (holder.Path, holder.Entry, holder.Claim)));
        Assert.Equal(
            $"who holds a copy kept in the worktree cannot be told, which --apply meets at its removal: The run lock keys '{elsewhere}' by where it leads, and "
                + $"that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding it by another spelling cannot be told from none",
            read.FirstFailed!.Said);
    }

    /// <summary>
    /// Two copies kept in the worktree whose own locks, read apart, each name a tree on this machine whose way the disk would not
    /// give, are each a failure of their own, in the order read: each said in what could not be told and on a line of the dry
    /// run's, the first deciding where the --apply meets them - at its removal, which they stop, incomplete where the deletion
    /// writes before it. Red where the reading keeps only the first lock's failure, the second left unsaid (TreeHolders.Read,
    /// TreeHeld.Failed).
    /// </summary>
    [Fact]
    public async Task TwoCopyLocksFailingApart_AreEachSaid_TheFirstDeciding()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        (string Copy, string Elsewhere, LockAsked Asked) Copy(string name)
        {
            var copy = Directory.CreateDirectory(temp.Combine($"copy-{name}")).FullName;

            return (copy, Directory.CreateDirectory(temp.Combine($"elsewhere-{name}")).FullName, Core.Legs.LegCopies.InIt(copy));
        }

        (string Copy, string Elsewhere, LockAsked Asked)[] copies = [Copy("one"), Copy("two")];
        LockRequest Naming(string elsewhere)
            => new() { Host = HostId.Local.ToString(), Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        await using var first = HeldLock.Of(await runLock.TryAcquireAsync(copies[0].Asked.Lock, Naming(copies[0].Elsewhere), Token));
        await using var second = HeldLock.Of(await runLock.TryAcquireAsync(copies[1].Asked.Lock, Naming(copies[1].Elsewhere), Token));

        var walks = new RunLockTests.WalkFails(new RunLockTests.WalkFails(harness.FileSystem, copies[0].Elsewhere), copies[1].Elsewhere);
        var holders = new TreeHolders(new RunLock(walks, harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);
        var kept = KeptCopiesAsked.Of(
            Core.Work.Looked([.. copies.Select(each => KeptCopyLine.Held(each.Copy, $"left the leg copy '{each.Copy}' kept in it", each.Asked))]),
            [],
            ends: null);
        string Words(string elsewhere) => $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it "
            + "can be, a run holding it by another spelling cannot be told from none";

        var read = holders.Read(layout, [], [], kept);
        var dry = DryRuns.Answer(CommandOutcome.Ok("dry run: ...", []), RequestStanding.Sound, read, begins: true);

        Assert.Equal(
            [(HeldFailureMet.ApartAtRemoval, Words(copies[0].Elsewhere)), (HeldFailureMet.ApartAtRemoval, Words(copies[1].Elsewhere))],
            read.Failed.Select(each => (each.Met, each.Words)));
        Assert.Same(read.Failed[0], read.FirstFailed);
        Assert.Equal([Words(copies[0].Elsewhere), Words(copies[1].Elsewhere)], read.Untold.Select(untold => untold.Why));
        Assert.Equal((HarnessExit.Incomplete, $"dry run: ...{DryRuns.RemovalStops}"), (dry.Outcome.ExitCode, dry.Outcome.Message));
        Assert.Equal(read.Failed.Select(each => each.Said), dry.Outcome.Details ?? []);
    }

    /// <summary>
    /// The holders a dry run reads of the copies kept in a worktree, each copy a host keeps on this machine and asked of its own
    /// lock, read this machine's record of the places of hosts' copies once, however many copies there are - one reading of
    /// every lock - never once for each copy's lock, which grows the work as the copies times the record's entries. Red where
    /// each lock is read apart (TreeHolders.Read through RunLock.Holders of one lock).
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TheCopiesKeptInAWorktree_AreReadWithTheRecordOfPlacesOnce_HoweverManyThereAre(int count)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        List<KeptCopyLine> lines = [];

        foreach (var name in Enumerable.Range(0, count).Select(at => $"copy-{at}"))
        {
            var copy = temp.Combine(name);
            await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, Token);
            lines.Add(KeptCopyLine.Held(copy, $"left the leg copy '{copy}' kept in it", Core.Legs.LegCopies.InIt(copy)));
        }

        var disk = new RunLockTests.KindsAsked(harness.FileSystem, [Path.GetFullPath(harness.HostCopyRecord())]);
        var holders = new TreeHolders(new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);

        var read = holders.Read(layout, [], [], KeptCopiesAsked.Of(Core.Work.Looked(lines), [], ends: null));

        Assert.Equal((count, 0, 1), (read.Holders.Count, read.Failed.Count, disk.Count(harness.HostCopyRecord())));
    }

    /// <summary>
    /// A copy kept in the worktree whose own lock, read apart, names a tree on this machine whose way the disk would not give,
    /// and a repository's lock that names another such tree, where the --apply takes a tree there, are each a failure of their
    /// own, in the order read - the copy's lock first, met at the removal, the repository's last, met at the hold - each said
    /// in what could not be told; the one met at the hold decides the dry run, its code and its words in the summary, the other
    /// on a line. Red where the repository's lock's failure drops what the locks read apart met (TreeHolders.Read,
    /// TreeHeld.Failed), or the first read decides (TreeHeld.FirstFailed).
    /// </summary>
    [Fact]
    public async Task ACopysOwnLockAndTheRepositorysFailingBoth_AreEachSaid_TheOneAtTheHoldDeciding()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var copy = Directory.CreateDirectory(temp.Combine("copy")).FullName;
        var copyElsewhere = Directory.CreateDirectory(temp.Combine("elsewhere-copy")).FullName;
        var repositoryElsewhere = Directory.CreateDirectory(temp.Combine("elsewhere-repository")).FullName;
        var asked = Core.Legs.LegCopies.InIt(copy);
        LockRequest Naming(string elsewhere, string command)
            => new() { Host = HostId.Local.ToString(), Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = command };

        await using var inTheCopy = HeldLock.Of(await runLock.TryAcquireAsync(asked.Lock, Naming(copyElsewhere, "sync"), Token));
        await using var inTheRepository = await runLock.AcquireAsync(layout, Naming(repositoryElsewhere, "build"), Token);

        var walks = new RunLockTests.WalkFails(new RunLockTests.WalkFails(harness.FileSystem, copyElsewhere), repositoryElsewhere);
        var holders = new TreeHolders(new RunLock(walks, harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);
        var take = new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = AgentService.FoldCommand };
        var kept = KeptCopiesAsked.Of(Core.Work.Looked([KeptCopyLine.Held(copy, $"left the leg copy '{copy}' kept in it", asked)]), [], ends: null);
        string Words(string elsewhere) => $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it "
            + "can be, a run holding it by another spelling cannot be told from none";

        var read = holders.Read(layout, [take], [], kept);
        var dry = DryRuns.Answer(CommandOutcome.Ok("dry run: ...", []), RequestStanding.Sound, read, begins: true);

        Assert.Equal(
            [
                (HeldFailureMet.ApartAtRemoval, Words(copyElsewhere)),
                (HeldFailureMet.Hold, Words(repositoryElsewhere)),
            ],
            read.Failed.Select(each => (each.Met, each.Words)));
        Assert.Same(read.Failed[1], read.FirstFailed);
        Assert.Equal([Words(copyElsewhere), Words(repositoryElsewhere)], read.Untold.Select(untold => untold.Why));
        Assert.Equal([(copy, null, null)], read.Holders.Select(holder => (holder.Path, holder.Entry, holder.Claim)));
        Assert.Equal(
            (HarnessExit.FileFailed, $"dry run: ...; {read.Failed[1].Said}"),
            (dry.Outcome.ExitCode, dry.Outcome.Message));
        Assert.Equal([read.Failed[0].Said], dry.Outcome.Details ?? []);
    }

    /// <summary>
    /// An entry of the repository's lock naming a tree on this machine whose way the disk would not give is met where the
    /// --apply meets it: at its hold where it takes trees there, whose take keys every entry; at its removal where it takes
    /// none - a reading agent's deletion whose tree is gone, which takes no hold and reads that lock only as its removal takes
    /// the copies hosts keep, so its line says who holds those copies cannot be told. Red where every such failure of the
    /// repository's lock is answered as met at the hold (TreeHolders.Read, HeldFailureMet), or one met at the removal is said as
    /// a copy kept in the worktree, which that lock was not read for (HeldFailure.Said, HeldFailureMet).
    /// </summary>
    /// <param name="takesATree">Whether the --apply takes a tree in the repository's lock, or only removes a copy.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEntryWhoseTreeCannotBeKeyed_InTheRepositorysLock_IsMetWhereTheApplyMeetsIt(bool takesATree)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var copy = Directory.CreateDirectory(temp.Combine("copy")).FullName;

        await using var held = await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
            layout,
            new LockRequest { Host = HostId.Local.ToString(), Tree = elsewhere, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" },
            Token);

        var holders = new TreeHolders(new RunLock(new RunLockTests.WalkFails(harness.FileSystem, elsewhere), harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);
        var take = new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = AgentService.FoldCommand };
        var removal = new LockRequest { Host = HostId.Local.ToString(), Tree = copy, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = WorktreeService.DeleteCommand };

        var read = holders.Read(layout, takesATree ? [take] : [], [removal], KeptCopiesAsked.None);

        Assert.Equal(takesATree ? HeldFailureMet.Hold : HeldFailureMet.RepositoryAtRemoval, read.FirstFailed?.Met);
        Assert.Equal(HarnessExit.FileFailed, read.FirstFailed!.Failure.ExitCode);
        Assert.Equal(
            (takesATree ? "who holds what --apply needs cannot be told: " : "who holds the copies hosts keep of it cannot be told, which --apply meets at its removal: ")
                + $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can be, a run holding it "
                + "by another spelling cannot be told from none",
            read.FirstFailed.Said);
        Assert.Empty(read.Holders);
    }

    /// <summary>
    /// A dry run whose --apply refuses before its hold - a fold of an agent that is not whole - over a lock that reads, one of
    /// whose entries names a tree on this machine whose way the disk would not give, keeps that refusal's own code, summary and
    /// request, as its --apply answers them, and says why who holds cannot be told on a line of its own: the reading of who
    /// holds answers the failure, never ends the dry run in it. Red where that reading raises the failure (TreeHolders.Read,
    /// TreeHeld.Failed), or a dry run answers it above a refusal met before the hold (DryRuns.Answer).
    /// </summary>
    [Fact]
    public async Task ARefusalMetBeforeTheHold_OverAnEntryWhoseTreeCannotBeKeyed_KeepsItsOwnCode_DryRunAndApplyAlike()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AFoldToMakeAsync(temp);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        await using var held = await HoldAsync(kit, elsewhere);
        File.Delete(kit.Layout.SeedFile("ag"));
        var agents = kit.Harness.Agents(new RunLockTests.WalkFails(kit.Harness.FileSystem, elsewhere), kit.Harness.AnchorRegistryService);

        var dry = JsonNode.Parse(Assert.Single((await agents.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: false, Token, json: true)).Data))!;
        var applied = JsonNode.Parse(Assert.Single((await agents.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, Token, json: true)).Data))!;

        Assert.Equal(
            (HarnessExit.Refused, applied["summary"]!.GetValue<string>(), "refused"),
            (dry["exitCode"]!.GetValue<int>(), dry["summary"]!.GetValue<string>(), dry["request"]!.GetValue<string>()));
        Assert.Equal((HarnessExit.Refused, "refused"), (applied["exitCode"]!.GetValue<int>(), applied["request"]!.GetValue<string>()));
        Assert.Equal(
            $"who holds what --apply needs cannot be told: The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} "
                + "Until it can be, a run holding it by another spelling cannot be told from none",
            dry["lines"]!.AsArray()[^1]!.GetValue<string>());
    }

    /// <summary>
    /// A lock file that does not read drops only whom its entries would name: a mutation worker a sweep's claim holds is
    /// named all the same, by that claim, and so is a copy its host answered held - while a leg copy, whose holder only an
    /// entry of the lock names, is not; the lock is said in heldUnread beside them, and heldNow names both holders. Red
    /// where an unreadable lock drops the holders a claim names (TreeHolders.Read) or those a host answered (TreeHeld.And).
    /// </summary>
    [Fact]
    public void ALockThatDoesNotRead_DropsOnlyWhomItsEntriesWouldName_TheClaimsAndTheHostsHoldersNamedBesideIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var holders = new TreeHolders(new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord), harness.Slots, harness.Identity);
        var worktree = temp.Combine("wt");
        var (worker, legCopy) = (Path.Combine(worktree, ".m", "357e24cw-1"), Path.Combine(worktree, ".legs", "357e24c"));
        var claim = new LogOwner("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var onHost = new HostHeldCopy("ssh pi", "/home/pi/repo--wt--wt/.m/w1", "ssh pi: its copy at '/home/pi/repo--wt--wt' stays: a sweep holds it", Claim: null);
        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(layout.LockFile, "not the lock");

        var held = holders.Read(
            layout,
            [],
            [HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/repo--wt--wt", RunId.New())],
            KeptCopiesAsked.Of(
                [
                    KeptCopyLine.Held(worker, $"left the mutation worker '{worker}' kept in it: a sweep holds it", claim: claim),
                    KeptCopyLine.Held(legCopy, $"left the leg copy '{legCopy}' kept in it: a run holds it", new LockAsked(layout, Core.Legs.LegCopies.Whole(legCopy, WorktreeService.DeleteCommand))),
                ],
                [],
                ends: null)).And([onHost]);

        Assert.NotNull(held.Unread);
        Assert.Equal([(worker, (LogOwner?)claim), (onHost.Path, null)], held.Holders.Select(holder => (holder.Path, holder.Claim)));

        var planned = CommandOutcome.Failed(HarnessExit.Incomplete, "not deleted yet");
        var document = JsonNode.Parse(OrchestrationReports.Document(planned, new AgentVerbFacts(
            planned.ExitCode,
            planned.Message,
            Applied: true,
            Standing: null,
            held,
            [],
            [],
            [])).Data[0])!;

        Assert.Equal([worker, onHost.Path], document["heldNow"]!.AsArray().Select(holder => holder!["path"]!.GetValue<string>()));
        Assert.Equal(held.Unread!.Message.TrimEnd('.'), document["heldUnread"]!.GetValue<string>());
    }

    /// <summary>The real file system, counting how often one file - the lock - is read.</summary>
    private sealed class LockReadsCounted(Core.FileSystem.IFileSystem inner, string counted) : PassThroughFileSystem(inner)
    {
        /// <summary>How often the file was read since this was last set.</summary>
        public int Count { get; set; }

        public override Stream OpenRead(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(counted), StringComparison.OrdinalIgnoreCase))
            {
                Count++;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A leg copy is asked of the lock as a run takes it, whole on this machine, under the command that asks - clean's, or a
    /// deletion's - never under another command's name.
    /// </summary>
    [Fact]
    public void ALegCopyIsAskedOfTheLockWhole_UnderTheCommandThatAsks()
    {
        var asked = Core.Legs.LegCopies.Whole("/src/repo/.legs/357e24c", WorktreeService.DeleteCommand);

        Assert.Equal((HostId.Local.ToString(), "/src/repo/.legs/357e24c", LockScope.TreeExclusive, WorktreeService.DeleteCommand), (asked.Host, asked.Tree, asked.Scope, asked.Command));
        Assert.Equal(Core.Runs.CleanService.CommandName, Core.Legs.LegCopies.Whole("/src/repo/.legs/357e24c", Core.Runs.CleanService.CommandName).Command);
    }

    /// <summary>
    /// README and the architecture say what a deletion's dry run answers as the code decides it: 21 where its --apply
    /// would go as far as the removal and leave it unfinished, over a copy a run or a sweep holds, files another program
    /// holds open, copies kept in the worktree it cannot remove as they stand, or anything else known now that would stop that
    /// removal, and none of it asked where that --apply is refused at its hold; what each line
    /// the families of copies say is to it, a leg copy's holder asked of the lock as its removal asks it; and the members
    /// of <c>heldNow</c> for each holder, a claim's as that claim records them.
    /// </summary>
    [Fact]
    public void TheDocumentsSayWhatADeletionsDryRunAnswers_AsTheCodeDecidesIt()
    {
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "and `21` where a deletion's `--apply` would go as far as the removal and leave it unfinished, over a copy a run or a "
                + "sweep holds, files another program holds open, copies kept in the worktree it cannot remove as they stand, or anything else known now that would "
                + "stop that removal.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "a sound request over a lock file, or a record of the copies hosts keep, that cannot be read standing as that failure has it, dry run and "
                + "`--apply` alike, and so does one whose weighing could not be read under its `--apply`'s hold over a lock file that cannot be "
                + "read: `refused` for `13`, null for `16` - and beside a run holding a tree that `--apply` takes a request is `sound`, a "
                + "wait, only where that run is the one thing in the way: one whose weighing could not be read, or whose removal would also "
                + "stop for what no waiting changes, is `refused`, and one that needs a consent or is refused keeps its own, while their "
                + "`--apply`, which weighs nothing at a hold it cannot take, answers `sound`, the wait; a request refused for itself "
                + "before the hold, as a closed agent's whose directory is no git worktree any more is, stays `refused`, its `--apply` "
                + "alike",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "and whose `heldNow` holds each holder, those copies' among them - a deletion's `--apply` whose removal stopped too, whatever stopped it - "
                + "empty where all of it was asked and nobody holds, and null where nobody is named and a part of it could not be told - the lock "
                + "file, a tree an entry of it names whose way cannot be told, the record of the copies hosts keep, a copy kept in the worktree - "
                + "which `heldUnread` says, beside the holders where some "
                + "are named, or was asked of nobody, as by a deletion's `--apply` refused before its removal.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            $"`{nameof(DryRuns)}.{nameof(DryRuns.Answer)}` is the one place that decides it",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a sound dry run of a deletion whose copies kept in the worktree the removal cannot take as they stand - a copy that "
                + "cannot be told or removed, or copies that cannot be looked for - 21, its request as what keeps them has it "
                + $"(`{nameof(DryRuns)}.{nameof(DryRuns.StandingOf)}` over the end the measure of that removal gives, `{nameof(TreeHeld)}.{nameof(TreeHeld.CopiesStop)}`: "
                + "refused over a copy that cannot be told, none where the disk would not give them; 13 naming the place where the look at them "
                + "could not see past one), since every `--apply` "
                + "leaves the removal there until that is put right, which no waiting does "
                + $"(`{nameof(KeptCopyLine)}.{nameof(KeptCopyLine.Stops)}`, the summary ending in `{nameof(DryRuns)}.{nameof(DryRuns.Unremovable)}`), "
                + "over a copy a run or a sweep holds as well, while a directory there that no sync made goes with the worktree and "
                + "is only said; one whose removal would stop for anything else known now that no waiting changes - a check of it "
                + "that refuses or fails, git's record of a worktree gone already among them, or what of the worktree cannot be told, "
                + "a copy a host keeps or git's record of it (`AgentService.RemovalStopAsync`, said on its lines, the summary ending in "
                + $"`{nameof(DryRuns)}.{nameof(DryRuns.RemovalStops)}`) - 21 as well, its request refused where a refusal stops it, "
                + "beside a copy a run or a sweep holds too, whose holder is still named; and, where nothing of that is in the way, "
                + "one that only a run or a sweep holding a copy of the worktree, or a sweep of the worktree that has made no worker yet, keeps, "
                + "or another program holding files of it open, "
                + $"21, its request sound (`{nameof(TreeHolders)}.{nameof(TreeHolders.RemovalHeld)}`, `{nameof(DryRuns)}.{nameof(DryRuns.RemovalWaits)}`), "
                + "since its `--apply` would go as far as the removal and leave it unfinished; otherwise 0. The lock is asked before "
                + "any of them is: where a lock file cannot be read or a run holds a tree the `--apply` takes, which refuse that "
                + "`--apply` at its hold, nothing of its removal is asked (`AgentService.DryRemovalAsync`, the one composition of a "
                + "deletion's dry run, whatever the agent), so a dry run never says the `--apply` would go as far as the removal where "
                + "it would not, nor what that run's own work holds open as something to put right.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"Each line the two families say is one of three (`{nameof(KeptCopyLine)}`): a copy a run or a sweep holds, whose "
                + "holder that line names - a leg copy's asked of the lock as its removal asks it "
                + $"(`{nameof(Core.Legs.LegCopies)}.{nameof(Core.Legs.LegCopies.Whole)}`), in that same one reading, so every holder is "
                + "named from it, a host copy kept in the worktree on this machine asked of the lock its family asked, which the line carries "
                + $"(`{nameof(KeptCopyLine)}.{nameof(KeptCopyLine.Asked)}`, `{nameof(WorkerLeft)}.{nameof(WorkerLeft.Asked)}`) - the copy's own "
                + $"(`{nameof(Core.Legs.LegCopies)}.{nameof(Core.Legs.LegCopies.InIt)}`), or the record of the places of hosts' copies "
                + $"where a sync's write holds its place (`{nameof(RunLock)}.{nameof(RunLock.PlaceAsked)}`) - each such lock told apart in that same one "
                + $"reading, each file read once however many locks read it, one that does not read naming no holder of its lines (`{nameof(TreeHolders)}.{nameof(TreeHolders.Read)}`), a worker's named by "
                + "its sweep's claim - and no `held now:` line names again; what the removal cannot take as it stands; or what is only said.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "each holding a copy kept in the worktree, its `said` the line its family says of it - its `processId`, `run` and "
                + "`since` as the lock's entry records them or, where a claim of the copy's family rather than the lock names its "
                + $"holder, as that claim records them (`{nameof(CopyHolder)}`), and what only a lock entry says, `command`, "
                + "`variant` and `standing`, null for such a holder; `standing` is null too for a leg of this machine where this "
                + "machine's record of heavy legs cannot be read - and `heldUnread`, each thing that kept a part of who holds from "
                + $"being told, once (`{nameof(TreeHeld)}.{nameof(TreeHeld.Untold)}`): the lock file, what else the reading of who holds met though "
                + $"the lock file reads (`{nameof(TreeHeld)}.{nameof(TreeHeld.Failed)}`), the record of the copies hosts keep, a copy "
                + "or a family of copies kept in the worktree. Whoever was named is in `heldNow` all the same. `heldNow` is empty where "
                + $"all of it was asked and told and nobody holds (`{nameof(TreeHeld)}.{nameof(TreeHeld.Whole)}`), and null where nobody is named "
                + "and a part of it could not be told, `heldUnread` saying why, or was not asked: by any command that ended before it asked - an "
                + "`--apply` refused before it took anything, a dry run refused before it weighs, a deletion's `--apply` refused or stopped "
                + "before its removal, whose hold asked of the trees alone, at 21 too, where the transcripts or the evidence of an agent "
                + "could not be kept - and by the deletion of a closed agent whose directory is no longer a git worktree, dry run and "
                + $"`--apply` alike, which never reaches its removal (`{nameof(TreeHeld)}.{nameof(TreeHeld.CopiesUnasked)}`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a run that asked for no slot is said by the lock's own words alone, `running '<command>'`, and so is every run of a "
                + "leg of this machine - a WSL distribution's among them, whose slot this machine's record holds - where that "
                + "record cannot be read, which one line then says, while a leg on an ssh host asks that host for its slot "
                + "whatever this machine's record holds, and that record is read only where a holder's leg is one of this "
                + "machine's, so no line says it cannot be read where none is).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "names a copy a run holds - a host's through the lock, asked in the one reading of it that asks for the trees "
                + $"(`{nameof(IHostCopyRemover)}.{nameof(IHostCopyRemover.RemovalLocks)}`, the same `{nameof(HostCopyRemover.RemovalLock)}` "
                + $"the removal takes, asked by `{nameof(TreeHolders)}.{nameof(TreeHolders.Read)}`, so a lock that cannot be read is said "
                + "by the one row for it, a host's copy recorded or not; each holder told to what is asked through sets and an index "
                + "of what is in the way, built once, so the work is linear in the holders and the requests)",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The help, README and the architecture say how the lock keys a tree on this machine - every link followed, one key
    /// however a command spells it, a build before this one included, each entry kept as spelled - what a removal of a
    /// host's copy takes with it, a sweep's key there among it, and that no sweep starts there while it goes, what an
    /// --apply refused at its hold answers with <c>--json</c>, and that a usage error and a record of host copies that
    /// cannot be read answer a dry run as they answer its --apply - and so does each refusal an --apply meets before its hold,
    /// in its own code, over a lock file that cannot be read (ApplyMeets.BeforeItsHold).
    /// </summary>
    [Fact]
    public async Task TheDocumentsSayHowTheLockKeysATree_WhatARemovalTakes_AndWhatAnApplyHeldOffAnswers()
    {
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");
        var worktrees = Prose.Words((await CliRunner.RunAsync(["help", "worktrees"], Token)).StandardOutput);

        Assert.Contains(
            "The run lock knows a tree on this machine by where it leads, every link followed, so worktrees kept on another disk "
                + "through a worktrees root that is a link, and copies kept through a `.legs` or `.m` that is one, are held, and "
                + "asked about, as one tree however a command spells them - a build before this one's too, since the lock keeps each "
                + "tree as its run spelled it. A tree is told with no separator after it, on this machine and on a host alike: "
                + "`/home/pi/repo/` and `/home/pi/repo` are one tree, and a run holding one holds off a run asking for the other.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "`10` where its arguments are a usage error, which that `--apply` answers before it takes anything,",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "An `--apply` refused at its hold answers the same document with the run it met in `heldNow`: `sound`, a wait, save one "
                + "refused for itself before the hold, `refused` in its own words beside that run, nothing to wait for.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "What an `--apply` refuses before it takes anything - a usage error, an agent that is not whole or cannot be folded, what a "
                + "refresh or a rebase weighs before its hold, which git worktree a closed agent's is - its dry run answers in that refusal's "
                + "own code over a lock file that cannot be read, naming it all the same.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "request, and one whose weighing could not be read, standing as that failure has it - refused for 13, null for 16 - "
                + $"as a deletion's does over a record of the copies hosts keep that cannot be read, and as the `--apply` of one whose removal "
                + $"stopped over a wait while either could not be read does, by the one rule of all three (`{nameof(DryRuns)}.{nameof(DryRuns.StandingOver)}`, "
                + "`AgentService.HoldersMet.Unread`) - what the command weighs that could not be read under its `--apply`'s hold "
                + $"(`{nameof(ApplyMeets)}.{nameof(ApplyMeets.UnderItsHold)}`) coming after either, as that hold meets it; beside a run holding a tree its request is sound, "
                + $"a wait, only where that run is the one thing in the way (`{nameof(DryRuns)}.{nameof(DryRuns.OnlyTheRun)}`), and otherwise stands as what else is in "
                + $"the way has it (`{nameof(DryRuns)}.{nameof(DryRuns.StandingOver)}`) - refused where its weighing could not be read or its removal would also stop for "
                + "what no waiting changes, its own where it needs a consent or is refused - while its `--apply`, which weighs nothing at a "
                + "hold it cannot take, answers sound, the wait, save one refused for itself before the hold - "
                + "save where its `--apply` answers the request before it takes anything "
                + $"(`{nameof(ApplyMeets)}.{nameof(ApplyMeets.BeforeItsHold)}`, the caller's to say: a usage error always; an agent that is "
                + "not whole or cannot be folded, fold-agent's and delete-agent's alike; what refresh-agent and rebase-agent weigh before "
                + "their hold; which git worktree a closed agent's is not told, is not the one closed, or was worked in since), which "
                + "keeps its own code from above and still names the holder, and a lock file that cannot be read, on its lines -",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "One whose lock file does not read answers it as a sound request's dry run does, since nothing it weighs under its hold - "
                + "a consent it lacks among them - was weighed: the lock's own code, `heldNow` null, `heldUnread` the lock - "
                + "a deletion's the record of the copies hosts keep too, where that does not read either, but a closed agent's whose "
                + "directory is no git worktree any more, which never reaches its removal - `request` as that failure has it, but `refused` "
                + "where the request was refused for itself before the hold, as that closed agent's is; "
                + "a lock file that reads but cannot be written, or a claim on it that cannot be made or is left - alone or beside a lock that does not read - ends the `--apply` in its own code and words, and a tree an "
                + "entry of it names whose way cannot be told ends its dry run and its `--apply` alike in its own where that `--apply` meets "
                + "it, at its hold - one past a place this tool cannot see past refused in that place's words and remedy, named once - a dry "
                + "run whose `--apply` refuses before its hold keeping that refusal's code, a line naming it, an `--apply` whose take could "
                + "not read the lock answering it as that dry run does once the lock reads again, and a deletion whose removal stopped saying "
                + "it after what stopped it; one in a lock its `--apply` takes only as it removes a copy kept in the worktree - that copy's "
                + "own, or the record of the places of hosts' copies - or in this machine's record of the holds on hosts' copies, damaged or "
                + "not to be read alike, which its hold never opens, or in the repository's where the `--apply` takes no tree "
                + "there, as a reading agent's whose tree is gone, is said as met at that removal - the last two as who holds the copies "
                + "hosts keep of it - and stops it as anything else known now would, a held copy, or files another program holds, being no wait beside it; of the locks that met one, the one met at the hold "
                + "decides, said in the summary - or, where the `--apply` refuses before its hold, on a line, that refusal's code and "
                + "summary kept - each other on a line of its "
                + "own, else the first met at the removal, each on a line of its own.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "one whose lock file does not read answers it as a sound request's dry run does, never raised, since nothing it weighs under "
                + "its hold - a consent it lacks among them - was weighed: the lock's own code, `heldNow` null, "
                + "`heldUnread` the lock - and, for a deletion that weighs its removal (never a closed agent's whose directory is no git "
                + "worktree any more), the record of the copies hosts keep where that does not read either, read as "
                + "its dry run reads it (`AgentService.AtHold`) - its `request` as the lock's failure has it, but `refused` where the "
                + "request was refused for itself before the hold, as a closed agent's whose directory is no git worktree any more is, dry "
                + "run and `--apply` alike (`AgentService.HoldAsync`, `AgentService.HoldersMet.Standing`, "
                + $"`{nameof(DryRuns)}.{nameof(DryRuns.StandingOver)}`) - that `--apply` saying it is refused for itself, in its own words, never "
                + "to run it again once the lock file can be read, which would meet that refusal still. Which it is, the hold tells by type alone "
                + $"(`{nameof(RunLock)}.{nameof(RunLock.Unread)}`): a "
                + "lock file that could not be read, each part of what its take raised marked so by the one reader of a file every run "
                + $"decides by (`{nameof(MachineWideFile)}.{nameof(MachineWideFile.Read)}`, `{nameof(MachineWideFile)}.{nameof(MachineWideFile.Unread)}`), and only then asks the one reader of who holds "
                + $"(`{nameof(TreeHolders)}.{nameof(TreeHolders.Read)}`); a lock file that reads but cannot be written, or a claim on it that cannot be made or is left - "
                + "alone or beside a lock that does not read - is the take's own failure, raised in its own code and words, never read "
                + "as a lock that does not read and so never answered that nothing was changed; and so is a tree an entry of the lock names "
                + $"whose way cannot be told (`{nameof(RunLock)}.{nameof(RunLock.Key)}`), which the take raises in its own words and remedy and the "
                + $"one reader of who holds answers, never raises (`{nameof(TreeHeld)}.{nameof(TreeHeld.Failed)}`): a dry run in that code and those "
                + $"words where its `--apply` meets it at its hold, on a line where that `--apply` refuses before it (`{nameof(DryRuns)}.{nameof(DryRuns.Answer)}`), "
                + "and a deletion whose removal stopped once, after what stopped it (`AgentService.HeldNowAsync`); one met in a lock read apart "
                + "for a copy kept in the worktree - the copy's own, or the record of the places of hosts' copies - which the "
                + $"`--apply` takes only as it removes that copy, is met there (`{nameof(HeldFailureMet)}.{nameof(HeldFailureMet.ApartAtRemoval)}`): its dry run "
                + $"says it on a line naming that removal (`{nameof(HeldFailure)}.{nameof(HeldFailure.Said)}`, the one wording of each place) and it "
                + $"stops that removal as anything else known now would (`{nameof(DryRuns)}.{nameof(DryRuns.Answer)}`); so is what this "
                + "machine's record of the holds on hosts' copies fails with - damaged, not to be read, or with nowhere to be kept - which the "
                + "copies hosts keep are held in and the hold never opens, so an `--apply` goes on to its removal over it, and its dry run "
                + $"with it (`{nameof(TreeHolders)}.{nameof(TreeHolders.Read)}`, which asks the repository's lock of the trees and of those copies "
                + "apart, in its one reading); and so is one met in the "
                + "repository's lock where the `--apply` takes no tree there - a reading agent's whose tree is gone, which takes no hold and "
                + "reads that lock only as its removal takes what it removes, the copies hosts keep of it, so its line says who holds those "
                + $"copies cannot be told (`{nameof(HeldFailureMet)}.{nameof(HeldFailureMet.RepositoryAtRemoval)}`). "
                + "Which decides beside another stop of that removal has one rule, the dry run's and the `--apply`'s "
                + $"(`{nameof(RemovalStop)}.{nameof(RemovalStop.Beside)}`): one no waiting changes keeps its own code and `request`, and one that "
                + "ends by itself, a held copy or files another program holds, is no wait beside it - it ends in its own code with no cause, its `request` "
                + "as that code has it, or as the failure has it where the deletion is unfinished (21). "
                + "Each lock whose reading met one is a failure of its own, in the "
                + $"order listed - the locks asked apart first, the repository's last (`{nameof(TreeHeld)}.{nameof(TreeHeld.Failed)}`) - each said in "
                + "`heldUnread`, the one met at the hold deciding the answer, said in the summary - or, where the `--apply` refuses "
                + "before its hold, on a line, that refusal's code and summary kept - each other on a line of its own, else the "
                + $"first met at the removal, each on a line of its own (`{nameof(TreeHeld)}.{nameof(TreeHeld.FirstFailed)}`). What was met is said in the one wording of it, by the one owner "
                + $"of what an end means (`{nameof(HeldFailure)}.{nameof(HeldFailure.Worded)}`, `{nameof(KnownCauses)}.{nameof(KnownCauses.InOtherWords)}`): "
                + "a place the walk could not see past in its refusal's words and remedy, never its bare message, the place carried on - on the "
                + "dry run's line, in `heldUnread`, in orient's result, which carries the place by the one factory of a stop part way "
                + $"(`{nameof(KnownCauses)}.{nameof(KnownCauses.PartWayOf)}.{nameof(KnownCauses.PartWayOf.Outcome)}`), and by the worktree's own lock "
                + "(`WorktreeService.HolderOf`), so a place two of them met is named once. An `--apply` whose take could not read the lock, "
                + "which reads again by the time who holds is read, and whose reading then met such a failure at the hold, answers it as its "
                + "dry run at that moment does - in that failure's own code and words, nothing changed, its request standing over that end - "
                + "never the take's failure with a wait for the lock to read (`AgentService.HoldAsync`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A tree on this machine is **one key however it is reached** (`{nameof(RunLock)}.{nameof(RunLock.Key)}`): its full path with every "
                + "link and junction along it followed, as git spells a tree, told whenever the lock is read - by a run, a dry run, a clean "
                + "or a deletion alike - for each entry and each request, once a reading. An entry keeps its tree as its run spelled it, so a "
                + "build before this one, which compares trees as spelled, still meets what it spelled alike",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"a host's tree, whose links this machine cannot follow, is the key it is spelled as. Either is compared with no separator "
                + $"after it (`{nameof(RunLock)}.Reading.KeyOf`), by the rule of what is in the way and the index of what stands alike: "
                + "`/home/pi/repo/` and `/home/pi/repo` are one tree, and a run holding one holds off a run asking for the other - "
                + "compared as spelled, as builds before this one compared them, both were taken.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"An agent's trees are taken as git names them (`{nameof(AgentService)}.Holds`), as builds before this one took them.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A **removal** takes the tree with everything kept inside it: a tree taken whole under `{WorktreeService.DeleteCommand}` "
                + $"(`{nameof(RunLock)}.{nameof(RunLock.RemovalCommand)}`), as every removal of a host's copy is recorded, by this build and "
                + "those before it, rather than by a field of its own, which an older build would refuse the lock file over. Asked for, an "
                + "entry on that host for anything inside the tree - a sweep's key in a host's copy - is in its way, as one for the tree is; "
                + "standing, its entry is in the way of whatever is asked inside the tree, so no sweep starts in a copy while it is removed.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"taken with everything kept inside the copy (`{nameof(RunLock)}.{nameof(RunLock.RemovalCommand)}`, on "
                + $"`{nameof(HostCopyRemover)}.{nameof(HostCopyRemover.RemovalLock)}`), so a sweep this machine runs there - its key in the "
                + "copy's `.m` - keeps the copy as a run in it does, and the dry run of a deletion names it as one, while no sweep "
                + "takes a key there once the removal holds the copy;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "An `--apply` refused at its hold answers the same document, `applied` true, the run it met in `heldNow`, said as a dry run at "
                + $"that moment says it (`{nameof(TreeHolders)}.{nameof(TreeHolders.Refused)}`, the one sentence and holder both take, handed up by "
                + "the hold to the verb's answer, with the way out the take met - for a removal standing in the record of the place of a "
                + $"copy, that record, `{nameof(LockAttempt)}.PlacedIn`, its tree as this system spells it, whichever system's spelling the record keeps, `{nameof(RunLock)}.Named`), its `request` `sound`, a wait a script waits on, where that run is the one thing in the way - "
                + "which, as the hold has weighed nothing else that waiting does not change, is where the request was not refused for itself "
                + "before the hold (`AgentService.HoldersMet.RefusedForItself`), the dry run's rule weighing the rest "
                + $"(`{nameof(DryRuns)}.{nameof(DryRuns.OnlyTheRun)}`) - and `refused` with no cause, in the request's own words and the one sentence "
                + $"that says a run also holds what it needs (`{nameof(TreeHolders)}.{nameof(TreeHolders.AlsoHeld)}`), where the request was refused "
                + "for itself before the hold, as a closed agent's whose directory is no git worktree any more is "
                + "(`AgentService.HoldersMet.RefusedForItself`), its dry run alike;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "which git worktree it is (`StampOf`, the one read both make) - fails it, a file failure the harness met and git's failing alike (16), "
                + "its `--apply` alike before it writes anything, where nothing its `--apply`'s hold meets "
                + "comes first (below); a path, a row or an option that is "
                + "refused 13, save a usage error, 10, which its `--apply` answers before it takes anything;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "ending in the one sentence that says a run also holds what the `--apply` needs; for a sound deletion, the record of the copies "
                + "hosts keep where it cannot be read, which its `--apply` reads once it holds its trees and before it writes anything "
                + "(`AgentService.HostCopiesOf`, the lines weighed kept, in the code of what the read met): 13 where it does not read as "
                + "one, and a file failure, 16, where the disk would not give it or the system fails to walk the way to the tree of a copy "
                + "it records or to the worktree's own (`IHostCopyRemover.RemovalLocks`, which walks nothing where no copy is recorded) - "
                + "any other deletion says it on a line; a closed agent whose directory is no longer a git worktree, 21, its request refused, "
                + "as every `--apply` of it is (`Husk`, the one sentence both say);",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "It is asked after the copies kept in it, and only where none of those keeps it - a worker or a leg copy names its own holder - "
                + "and the worktree is there, a tree gone already holding nothing to hold, so nothing of an agent's whose tree is gone asks it, "
                + "by the one rule its dry run's measure asks it by too (`WorktreeService.OwnLockAsked`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Why whether one is at work cannot be told is told as the one reader of who holds tells it (`WorktreeService.HolderOf`): a lock "
                + $"file that does not read by the one reader of that (`{nameof(RunLock)}.{nameof(RunLock.Unread)}`), and anything else its reading "
                + "met - a tree its entries or the request name whose way cannot be walked, the worktree's own among them - in its own code "
                + $"and words, a place carried, never raised (`{nameof(TreeHeld)}.{nameof(TreeHeld.Failed)}`), in the one wording of what the reading "
                + $"of who holds met (`{nameof(HeldFailure)}.{nameof(HeldFailure.Worded)}`): a place in its refusal's words and remedy, so a place both "
                + "readings met is said alike and named once. What cannot be told is the lock's one rule of it, when who holds a tree is "
                + "asked alone (`RunLock.AskHolder`), which a take the disk had no room to record asks by too.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "An `--apply` whose removal stopped - whatever stopped it, an answer of it or what it raised, and whatever the deletion had "
                + "written by then - reads who holds the worktree's copies as its dry run does, once the removal has ended "
                + "(`AgentService.HeldNowAsync`), the lock asked for the tree it took, where it took one, within its own hold, as that dry run "
                + "asks it at its hold (`AgentService.AtHold`), so a lock that stopped reading meanwhile is said as the lock's failure, "
                + "`heldUnread` and the request following it,",
            architecture,
            StringComparison.Ordinal);
        Assert.DoesNotContain("save where what the command weighs could not be read", architecture, StringComparison.Ordinal);
        Assert.Contains(
            "every reader of the lock keys each live entry on the host asked before it weighs any, through that index - a take, the "
                + $"holders a dry run reads (`{nameof(RunLock)}.{nameof(RunLock.Holders)}`) and the one holder asked of a tree "
                + $"(`{nameof(RunLock)}.{nameof(RunLock.HeldBy)}`) alike - so a tree on this machine that cannot be told ends each of them "
                + "alike, never passed over by one for a holder found before it",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A copy is removed under the lock a leg this machine runs there takes, taken with everything kept inside the copy, so a "
                + "sweep this machine runs there keeps it as a run does, none starts there while it goes,",
            worktrees,
            StringComparison.Ordinal);
        Assert.Contains($"{HarnessExit.Refused} where a run or a sweep holds one or it was refused,", worktrees, StringComparison.Ordinal);
    }

    /// <summary>
    /// With <c>--json</c> the outcome is one document: a sound dry run that is held answers exit 13 with
    /// <c>request</c> <c>sound</c> and the run in <c>heldNow</c>, its <c>holds</c> <c>tree</c>; a refused request answers
    /// <c>refused</c>, held or not; an <c>--apply</c> that wrote answers <c>applied</c> true and <c>request</c>
    /// <c>sound</c>; and the lines are the lines printed without it, in order.
    /// </summary>
    [Fact]
    public async Task WithJson_TheOutcomeIsOneDocumentHoldingTheRequestAndTheHolders()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);

        await using (await HoldAsync(kit, worktree))
        {
            var dry = await CliRunner.RunAsync(["fold-agent", "o1", "ag", "--json"], Token, workingDirectory: kit.Main);

            Assert.Equal(HarnessExit.Refused, dry.ExitCode);
            var document = JsonNode.Parse(dry.StandardOutput.TrimEnd())!;
            Assert.Equal(HarnessExit.Refused, document["exitCode"]!.GetValue<int>());
            Assert.Equal("sound", document["request"]!.GetValue<string>());
            Assert.False(document["applied"]!.GetValue<bool>());
            var holder = document["heldNow"]!.AsArray().Single();
            Assert.Equal("tree", holder!["holds"]!.GetValue<string>());
            Assert.Equal(worktree, holder["path"]!.GetValue<string>());
            Assert.Equal("local", holder["host"]!.GetValue<string>());
            Assert.Equal("test", holder["command"]!.GetValue<string>());
            Assert.Equal("no-slot", holder["standing"]!.GetValue<string>());
            Assert.StartsWith($"'{worktree}' on local is held by pid ", holder["said"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Contains(
                document["lines"]!.AsArray().Select(line => line!.GetValue<string>()),
                line => line.StartsWith("held now: ", StringComparison.Ordinal));
        }

        await using (await HoldAsync(kit, worktree))
        {
            var refused = await CliRunner.RunAsync(["fold-agent", "o1", "ag", "--merge", "src/typo.txt", "--json"], Token, workingDirectory: kit.Main);

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Equal("refused", JsonNode.Parse(refused.StandardOutput.TrimEnd())!["request"]!.GetValue<string>());
        }

        var applied = await CliRunner.RunAsync(["fold-agent", "o1", "ag", "--apply", "--json"], Token, workingDirectory: kit.Main);

        Assert.Equal(0, applied.ExitCode);
        var written = JsonNode.Parse(applied.StandardOutput.TrimEnd())!;
        Assert.True(written["applied"]!.GetValue<bool>());
        Assert.Equal("sound", written["request"]!.GetValue<string>());
        Assert.Empty(written["heldNow"]!.AsArray());
    }

    /// <summary>
    /// The refusal an <c>--apply</c> gives where a run holds what it needs ends with the same words the dry run's
    /// <c>held now:</c> line says of where that run's leg stands - and seed-agent's refusal, which takes the trees at
    /// once, does too.
    /// </summary>
    [Fact]
    public async Task TheRefusalAnApplyGains_TheSameWordsTheDryRunsLineSaysOfTheLeg()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);
        WriteSlots(kit, InLine(kit, "/src/first", "run-first", "first"), InLine(kit, worktree, run.Value));

        var folded = await kit.FoldAsync("ag", apply: true);
        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, "o1", "ag", empty: false, force: true, Token);

        foreach (var outcome in new[] { folded, seeded })
        {
            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
            Assert.Contains(
                $"is held by pid {kit.Harness.Identity.CurrentId}, run {run.Value}, since ",
                outcome.Message,
                StringComparison.Ordinal);
            Assert.EndsWith(
                ", running 'test', whose leg has not started: it waits for a heavy-leg slot, 1 leg(s) ahead of it. Nothing was changed; run it again once that is done.",
                outcome.Message,
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// fold-agent's --apply refused at its hold answers <c>--json</c> as its dry run at that moment does: request sound,
    /// since nothing in it needs correcting, and the run it met in <c>heldNow</c> - the holder a script waits for - said in
    /// the words a <c>held now:</c> line says.
    /// </summary>
    [Fact]
    public async Task AFoldsApplyRefusedAtItsHold_AnswersSound_NamingTheHolderItMet()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        var answered = await kit.Harness.AgentService.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, Token, json: true);

        AnsweredAsHeld(answered, worktree, run);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>refresh-agent's --apply refused at its hold answers <c>--json</c> with request sound and the run it met in <c>heldNow</c>.</summary>
    [Fact]
    public async Task ARefreshsApplyRefusedAtItsHold_AnswersSound_NamingTheHolderItMet()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nmain edit\n");
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        var answered = await kit.Harness.AgentService.RefreshAsync(kit.Main, "o1", "ag", RefreshRequest.Under("a.txt"), apply: true, Token, json: true);

        AnsweredAsHeld(answered, worktree, run);
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
    }

    /// <summary>rebase-agent's --apply refused at its hold answers <c>--json</c> with request sound and the run it met in <c>heldNow</c>.</summary>
    [Fact]
    public async Task ARebasesApplyRefusedAtItsHold_AnswersSound_NamingTheHolderItMet()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var from = kit.Record("ag").Base;
        OrchestrationKit.Write(kit.Main, "a.txt", "one\ncommitted edit\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a committed change", Token);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        var answered = await kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token, json: true);

        AnsweredAsHeld(answered, worktree, run);
        Assert.Equal(from, kit.Record("ag").Base);
    }

    /// <summary>delete-agent's --apply refused at its hold answers <c>--json</c> with request sound and the run it met in <c>heldNow</c>.</summary>
    [Fact]
    public async Task ADeletionsApplyRefusedAtItsHold_AnswersSound_NamingTheHolderItMet()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var run = RunId.New();

        await using var held = await HoldAsync(kit, worktree, run);

        var answered = await kit.Harness.AgentService.DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token, json: true);

        AnsweredAsHeld(answered, worktree, run);
        Assert.Equal(AgentStates.Live, kit.Record("ag").State);
    }

    /// <summary>
    /// What an --apply refused at its hold answers with <c>--json</c>: exit 13, its cause the lock that run holds, and one
    /// document - applied, request sound, its summary the refusal's, and the one run it met in <c>heldNow</c>, holding
    /// <paramref name="tree"/>, said as a <c>held now:</c> line says it.
    /// </summary>
    private static void AnsweredAsHeld(CommandOutcome answered, string tree, RunId run)
    {
        Assert.Equal(HarnessExit.Refused, answered.ExitCode);
        Assert.EndsWith("Nothing was changed; run it again once that is done.", answered.Message, StringComparison.Ordinal);

        // The one refusal a caller waits out, said beside the code as the document is: a run in the way, nothing to correct.
        Assert.Equal(OutcomeCause.LockHeld, answered.Cause);
        var document = JsonNode.Parse(answered.Data.Single())!;
        Assert.Equal(HarnessExit.Refused, document["exitCode"]!.GetValue<int>());
        Assert.True(document["applied"]!.GetValue<bool>());
        Assert.Equal("sound", document["request"]!.GetValue<string>());
        Assert.Equal(answered.Message, document["summary"]!.GetValue<string>());
        var holder = document["heldNow"]!.AsArray().Single()!;
        Assert.Equal("tree", holder["holds"]!.GetValue<string>());
        Assert.Equal(tree, holder["path"]!.GetValue<string>());
        Assert.Equal("local", holder["host"]!.GetValue<string>());
        Assert.Equal(run.Value, holder["run"]!.GetValue<string>());
        Assert.Equal("test", holder["command"]!.GetValue<string>());
        Assert.Equal("no-slot", holder["standing"]!.GetValue<string>());
        Assert.StartsWith($"'{tree}' on local is held by pid ", holder["said"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>A dry run writes neither the lock file nor the record of heavy legs, and reclaims nothing: both are as they were.</summary>
    [Fact]
    public async Task ADryRunWritesNeitherTheLockFileNorTheRecordOfHeavyLegs()
    {
        using var temp = new TempDirectory();
        var (kit, worktree) = await AFoldToMakeAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        await using var held = await HoldAsync(kit, worktree);

        var before = File.ReadAllText(layout.LockFile);
        WriteSlots(kit, InLine(kit, "/src/first", "run-first", "first"));

        await kit.FoldAsync("ag", apply: false);

        Assert.Equal(before, File.ReadAllText(layout.LockFile));
        Assert.Single(AdmissionKit.Read(kit.Harness.Slots.Location));
    }

    /// <summary>
    /// A gone agent's dry run asks the lock for the worktree as its --apply spells it, links resolved: where the worktrees
    /// root is a link, a run holding the worktree's reached path is named and the dry run is refused as its --apply is,
    /// never exiting as though the tree were free.
    /// </summary>
    [Fact]
    public async Task AGoneAgentsDryRun_ResolvesTheWorktreesLinks_AsItsApplyDoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, settings: OrchestrationKit.SettingsWith(root: "wt-link"));
        var reached = temp.Combine("wt-real");

        // Made where the root is a directory - a making through a link on its way is refused - and the root then moved and
        // linked to.
        await kit.CreateAgentAsync("ag");
        Directory.Move(Path.Combine(kit.Main, "wt-link"), reached);
        TestLinks.DirectoryLink(Path.Combine(kit.Main, "wt-link"), reached);

        // Spelled through the link, as the agent's record spells it - which is what makes resolving it matter.
        var worktree = WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag").PathUnder(Path.Combine(kit.Main, "wt-link"));
        Directory.Delete(worktree, true);
        var resolved = kit.Harness.FileSystem.ResolveLinks(worktree);

        await using var held = await HoldAsync(kit, resolved);

        var dry = await kit.DeleteAsync("ag", apply: false, discard: true);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.EndsWith(TreeHolders.Blocked, dry.Message, StringComparison.Ordinal);
        Assert.Contains(dry.Details!, line => line.StartsWith($"held now: '{resolved}' on local is held by ", StringComparison.Ordinal));
    }
}
