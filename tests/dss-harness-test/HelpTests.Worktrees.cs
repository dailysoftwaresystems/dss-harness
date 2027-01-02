using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    [Fact]
    public async Task WorktreesTopic_QuotesTheLimitsFromTheCode()
    {
        var result = HelpText.Of("worktrees");

        Assert.Contains(
            $"Use --random to have one of {WorktreeName.RandomLength.ToString(CultureInfo.InvariantCulture)} characters generated",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "Their length is the path budget's to decide, measured against the real path of each tree, unless "
            + "worktrees.maxNameLength sets a longest name of the repository's own.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            HostPlatform.WindowsMaxPath.ToString(CultureInfo.InvariantCulture),
            result.StandardOutput,
            StringComparison.Ordinal);

        foreach (var setting in new[] { "worktrees.maxNameLength", "worktrees.pathBudgetReserve", "worktrees.pathLimit" })
        {
            Assert.Contains(setting, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The topic says a link at a worktree's path is refused and only the link removed with --force (WorktreeService.RefuseALink,
    /// RemoveLinkAtItsName), and a file there refused, forced or not (RefuseNoDirectory); and a step of a run never works in or
    /// reads an agent's worktree reached through a link (AgentWorktrees.WorkedIn): one whose own work is there is refused, and
    /// the graph's syncs and readings say it and go on.
    /// </summary>
    [Fact]
    public void WorktreesTopic_SaysALinkAtItsPathGoesAlone_AndAFileIsRefused_ForcedOrNot()
        => Assert.Contains(
            $"A link at its path is no worktree, wherever it leads, to another worktree too: it is refused ({HarnessExit.Refused}), saying where it leads, and --force "
                + "removes the link alone, never anything it leads to. A link at the directory of an orchestrator, which its agents' worktrees are in, refuses each of "
                + $"theirs ({HarnessExit.Refused}), --force or not, and delete-orchestrator. No step of a run works in or reads an agent's worktree through "
                + $"such a link, or one at the tree's own name: a step whose own work is in it is refused ({HarnessExit.Refused}), naming the link, and a sync of "
                + "the run's graph of its view, what an item changed, the graph served to a reason step and the class-closure check's sync again each say why "
                + "it was not read and go on. Only the worktrees root itself may be a link. "
                + "A file there is said for what it is and refused "
                + $"({HarnessExit.Refused}), --force or not, with nothing written or removed.",
            Prose.Words(HelpText.Of("worktrees").StandardOutput),
            StringComparison.Ordinal);

    [Fact]
    public async Task WorktreesTopic_SaysWhenDeleteWorktreeRefuses_AndHowToForceIt()
    {
        var result = HelpText.Of("worktrees");

        foreach (var text in new[] { "delete-worktree", "uncommitted changes", "skip-worktree", "locked", "--force", "--delete-evidence", "--discard-uncommitted", $"exits {HarnessExit.Refused}", $"exits {HarnessExit.FileFailed}" })
        {
            Assert.Contains(text, result.StandardOutput, StringComparison.Ordinal);
        }

        Assert.Contains(
            "is named a change never looked into, and so is each below it. So is one whose repository is of another work tree, as that of a "
            + "copy of a submodule's directory is: git tells the other's changes there, and none of the copy's. Where git cannot say "
            + "which work tree it tells of there, the look is refused in git's own words. No git is run in one "
            + "never looked into, nor handed a file of it: whatever writes the tree can put a pipe in the place of any, which git would "
            + "wait on for ever.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The worktrees topic says a run at work in the worktree keeps it, named, the deletion holding its run lock as it goes;
    /// that a lock file a full disk has no room for does not, unless a run holds the worktree; which code any other failure of
    /// it ends in; what --force does; and that what letting the lock file go met beside a run holding the worktree is said
    /// after either answer; that a full disk with no room for the hold of the worktree in the record of the places of hosts'
    /// copies, or for a sync's hold of a copy's place, does not keep either where nothing holds it - and README's line of the
    /// command says the same of a run, the architecture naming the one owner of the rule.
    /// </summary>
    [Fact]
    public void WorktreesTopic_SaysARunAtWorkInTheWorktreeKeepsIt_AndWhatAFullDiskDoes()
    {
        Assert.Contains(
            "A run at work in the worktree itself - a build, a test, a sync, or a sweep of it that has made no worker yet - keeps it too "
            + $"({HarnessExit.Refused}), the run and the tree named, with nothing removed: once its checks have passed a deletion takes the "
            + "worktree's run lock, with everything kept in it, and holds it until the worktree has gone, so no run of this machine's starts "
            + "in it meanwhile, a leg working in a copy kept in it among them: each takes the repository's run lock. "
            + "A run whose own step deletes the worktree it runs in is refused naming itself. A lock file the disk has no room to write "
            + "does not keep it, since deleting a worktree is how a full disk is freed: who holds the worktree is read then - held, it is "
            + $"refused ({HarnessExit.Refused}); by nobody, it is deleted unheld, with a warning saying so and why. "
            + "The same holds where the disk has no room to record its hold of the worktree in the record of the places of "
            + "hosts' copies, or a sync's hold of a copy's place for a write into it: held by nothing, the copies go, or the write is "
            + "made, unheld, with a warning saying so and why. One that cannot be "
            + $"written for anything else, as one this user may not write, keeps it ({HarnessExit.FileFailed}), with nothing removed, "
            + "the take that failed said as its run lock that could not be taken; one that cannot be read keeps it alike "
            + $"({HarnessExit.FileFailed}; {HarnessExit.Refused} for one that does not read as the harness's), and so does an entry of "
            + "it naming a tree whose way cannot be told, in that failure's own code, each said as why whether a run is at work in it "
            + "cannot be told - or, where a leg copy kept in it asks the lock first, as why the copies kept in it could not be removed. "
            + "--force deletes it all the same, saying which run "
            + "held it, why that could not be told, or why its run lock could not be taken. What letting the lock file "
            + "go met beside a run that holds the worktree - a claim left at its place - is said after either answer, and a deletion "
            + $"done over that run then ends in that failure's code ({HarnessExit.FileFailed}); one that ends otherwise, interrupted "
            + "or at a place that could not be told, says it beside that end.",
            Prose.Words(HelpText.Of("worktrees").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "one a run is at work in, named - its run lock is held while it goes, or, where a full disk has no room to write it, only asked, with a warning, as is its hold of the worktree in the record of the places of hosts' copies and a sync's hold of a copy's place there -",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"One owner holds that rule (`{nameof(RunLock)}.{nameof(RunLock.TakenOrAskedAsync)}`), and the deletion's hold of the worktree in the "
                + "record of the places of hosts' copies and each write a sync makes into a copy read it alike: held by nothing, the copies "
                + "go, or the write is made, unheld, warned, so a full disk never turns a deletion's host copies into 16 nor refuses a sync's deletes.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The worktrees topic says what becomes of the mutation workers kept in a worktree that is deleted: asked about
    /// before anything of it is removed, so a worktree kept for one removes nothing; which code each one kept leaves it
    /// with; what an interruption says; that --force deletes every copy with the worktree; and that a host's copy is
    /// treated as the worktree is - the leg copies of the worktree among the families that go with it, never sent to a
    /// host.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysWhatBecomesOfTheCopiesKeptInAWorktree()
    {
        var result = HelpText.Of("worktrees");

        Assert.Contains(
            "The copies kept in a worktree go before it, of its three families: the mutation workers its sweeps made "
            + "('help mutations'), in .m - and the copies of it its legs "
            + "work in ('help legs'), in .legs - never "
            + "sent to any host, so only this machine holds them - and the copies hosts keep that lie in it, where a host's repositoryPath "
            + "names a directory of the worktree, found by one walk of it that looks into no copy, nothing its slots' families claim - each "
            + "slot's other entries walked as the rest of it, so one kept in a slot is found too - no link and no mount - a "
            + $"volume mounted in it refuses the walk ({HarnessExit.FileFailed}), named as the mounted volume it is, before any copy goes - each, and what a "
            + "removal of one left aside, no work of the worktree's, so what lies under it, ignored by git or not, is never uncommitted work its checks would refuse to lose, nor, in an "
            + "agent's worktree, the agent's work its fold would take ('help orchestrators') - each removed "
            + "as a host removes one, under its own run lock and that of each leg copy kept in it, which a run another machine sent "
            + "holds it by, the worktree itself held by the deletion from before any of them is looked for until it has gone, in the record "
            + "of the places of hosts' copies and never in a copy: a run that took one since the checks, or a sync writing into one as "
            + $"the deletion comes to hold the worktree, keeps the worktree ({HarnessExit.Refused}) - a sync's write, or another removal, "
            + "holding a place in it, --force or not, with no copy in it removed, each left whole, whatever of them could not be looked for - "
            + "and where that record does not read, a copy found keeps the worktree, and --force goes past it with a sync writing there not ruled out - and once the deletion holds it, each write a sync "
            + "makes anywhere in it - a copy the walk did not find among them - and each run's take of a copy's own lock there are "
            + $"refused ({HarnessExit.Refused}), naming the deletion, as asking who holds such a copy names it - what a sync wrote before "
            + "goes with the worktree. They are "
            + "asked about before anything of it is removed or "
            + $"looked through: one a sweep still running holds - or a run holds a leg copy - keeps the worktree ({HarnessExit.Refused}), and one that cannot "
            + "be removed, or told for the harness's, keeps it in the code of what left it so "
            + $"({HarnessExit.FileFailed} for a file the system would not let go or give, or files it would not count, {HarnessExit.Refused} for a marker that does not "
            + "hold what the harness writes), and one whose lock, or a worker's claim, does not read, so whether a run or a sweep "
            + $"holds it cannot be told, in that refusal's code ({HarnessExit.Refused}) - {HarnessExit.FileFailed} where the disk would "
            + "not give it - never a wait, the copies gone before it still said; workers that cannot be looked "
            + $"for keep it in the code of what kept them from it ({HarnessExit.FileFailed} for a file failure), with nothing removed, every "
            + "line of what became of the copies said with it. "
            + "Where copies of more than one family keep it, the one said, and the code, are those of the kind of copy ranked first ('help verdicts'), "
            + "among them the highest code, whichever family holds it - never the workers' because they are asked first: one that "
            + $"cannot be removed for a file the system would not let go or give ({HarnessExit.FileFailed}, file-failed) ranks before one "
            + "held, and one held before one whose marker does not hold what the harness writes. A family of them that cannot be "
            + "looked for is weighed in that one ranking too, as what kept it comes to: a full disk "
            + $"({HarnessExit.FileFailed}) before one held, and one held before a program's failure ({HarnessExit.CommandFailed}), and a "
            + $"family the listing could not look in ({HarnessExit.FileFailed}) before a copy left for a refusal "
            + $"({HarnessExit.Refused}, failed) - the message and the code say the one ranked first, and a caller may wait only where "
            + "a held one ranks first and nothing beside it keeps the worktree that waiting does not change, as delete-agent weighs it too. "
            + "A run holds a leg copy however either spells it: the run lock tells a tree on this "
            + "machine by where it leads, every link followed, whichever way the run holding it spelled it - a build before this one's "
            + "included - so a run in a worktree kept on another disk through a linked worktrees root, or in a copy kept through a "
            + ".legs that is a link, keeps it from a deletion that reaches it the other way. A tree is told with no separator after "
            + "it, on this machine and on a host alike: '/home/pi/repo/' and '/home/pi/repo' are one tree, and a run holding one holds "
            + "off a run asking for the other. A sweep that takes one meanwhile keeps the worktree as "
            + "well, and so does one whose removal "
            + "then fails, the others gone by then, which is said. An interruption as they go says which went, and that nothing else of "
            + $"the worktree was removed ({HarnessExit.Cancelled}), and so does a path whose end cannot be told, met once one had gone, "
            + $"naming the place ({HarnessExit.Refused}). --force deletes the worktree with every copy in it, one held or one "
            + "that could not be removed among them - save where a sync's write or another removal holds a place in it, which keeps it "
            + "forced too - saying which went with it. A worktree whose own removal then fails, or is stopped, "
            + "says which copies went before it. In a host's copy the workers are asked about first as well, and a copy kept once some had "
            + "gone says which went.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "the copies hosts keep that lie in it, where a host's repositoryPath names a directory of the worktree, ignored by git or not none "
            + "of it counted as the worktree's uncommitted work, each removed under its "
            + "own run lock as a host removes one, with what a removal of one left aside, the worktree itself held outside every copy from "
            + "before they are looked for until it has gone - a run that took one since the checks, or a sync writing into one, keeps the "
            + "worktree (13) - a sync's write `--force` or not, with no copy in it removed, whatever of them could not be looked for, while `--force` past a record "
            + "of those places that does not read cannot rule out a sync writing there - and once the deletion holds it, each write a sync "
            + "makes anywhere in it, and each run's take of a copy there, is refused (13);",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The worktrees topic says the code each host copy a deletion left in place ends it in, by the one rule of a removal
    /// that leaves copies (<see cref="Verdicts.OfARemoval"/>) - of the kind the verdicts rank first, the highest code: a copy
    /// the host could not remove whole, a worker kept in it that could not be removed or told for a file the system would not
    /// give, or workers that could not be looked for, a file failure the harness met (16), never the failure (20) - as
    /// HostCopyRemover keeps the code the host answered with and the code a worker left carries
    /// (<see cref="WorkersRemoval.ExitCode"/>).
    /// </summary>
    [Fact]
    public void WorktreesTopic_SaysTheCodeEachHostCopyLeftInPlaceEndsADeletionIn()
    {
        var result = HelpText.Of("worktrees");

        Assert.Contains(
            "A run the host still keeps going there once the command that sent it has ended holds the copy in the copy's own lock: the host "
                + "asks that lock, and that of each leg copy kept in the copy, before any of it goes, and a run holding one keeps the copy "
                + $"({HarnessExit.Refused}), named; it asks them again as the copy itself goes, which it moves aside under them first, so "
                + "none starts in a copy that is going, and what a removal that stopped left aside goes with the next. A directory of "
                + $"yours where the copy would be moved refuses the removal ({HarnessExit.Refused}) before anything goes, its mutation "
                + "workers included, named with what to do with it.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "A copy that cannot be removed now stays recorded, and the worktree is deleted all the same, but the command fails, naming "
                + "each, in the code of the copy that keeps it, by the one rule of every removal that leaves copies, as among the copies "
                + "kept in a worktree: of the kind its verdict ranks first ('help verdicts'), the highest code among them - a copy left "
                + $"{HarnessExit.FileFailed} beside one left {HarnessExit.CommandFailed} ends it {HarnessExit.FileFailed}, one held beside an unreachable host "
                + $"{HarnessExit.Refused} - {HarnessExit.Refused} where a run or a sweep holds one or it was refused, one whose marker "
                + "cannot be read said and weighed by the removal as its dry run finds it, a host answering why, before any worker kept "
                + $"in it goes, so its workers stay with it, {HarnessExit.HostUnavailable} where its host cannot be reached, {HarnessExit.FileFailed} where the copy, or a worker kept in "
                + "it, could not be removed whole there or told for a file the system would not give, or it could not be looked at - never taken "
                + "for a copy that is gone, and forgotten - or its workers could not be looked for; "
                + $"a worker that could not be told otherwise in the code of what left it so ({HarnessExit.Refused} for a marker that does not "
                + $"hold what the harness writes); {HarnessExit.Incomplete} where a stop on its host left a copy, or the removal of the "
                + "workers kept in one, part way - a deletion stopped part way, never its own code - or "
                + $"{HarnessExit.Cancelled} when the command itself is interrupted.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Architecture says the code a copy kept in a worktree, or in a host's copy, that could not be removed or told leaves a
    /// deletion in - the code of what left it so, which the worker carries (<see cref="WorkerLeft.Code"/>,
    /// <see cref="WorkersRemoval.ExitCode"/>) - and that the making of an agent's repository a link on its way stops ends
    /// in the code of a file failure the harness met in its own place (16).
    /// </summary>
    [Fact]
    public void Architecture_SaysTheCodeACopyKeptInAWorktreeLeavesADeletionIn()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "a host looks in those of each copy in its copy's `.legs` too, told by its name alone: a worker is told by its own "
                + "marker and its own claim, so a leg copy whose marker cannot be read, or that no sync made, hides none a live "
                + $"sweep holds (`{nameof(LocalSyncTransport)}.LegCopiesOf`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "keeps it in the code of what left it so, which the worker carries (`WorkerLeft.Code`, "
                + "`WorkersRemoval.ExitCode`): 16 for a file the system would not let go, files it would not count or a marker it would not give, a "
                + "file failure the harness met, 13 for a marker that does not hold what the harness writes;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "16 for a file failure the harness met, a refusal's own - and nothing is removed, every line of what became of the "
                + "copies said with the refusal whichever of them ends it.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "or replacing keeps the worktree, exit 13, one that cannot be removed keeps it in the code of what left "
                + "it so, 16 for a file the system would not let go, one whose lock does not read - whether a run holds it cannot "
                + "be told - in that refusal's, 13, the copies gone before it still said "
                + $"(`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.RemoveInSlotAsync)}`), and `--force` deletes them with it.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Last come the copies hosts keep that lie in it, where a host's `repositoryPath` names a directory of the "
                + $"worktree, as nothing refuses (`{nameof(RepositoryPaths)}`) - one of its slots among them, under a name no family there "
                + "claims: a run another machine sent works in such a copy holding it in the copy's own lock alone, so the worktree's would "
                + "never name it. They are found by one walk of the worktree, each directory looked in once, that stops at each directory "
                + "carrying a copy's marker - or what an unfinished removal of one left aside - and walks no `.git`, nothing a slot's family "
                + "claims - a mutation worker, a leg copy, or what a removal of one left aside, by the one rule their listings take them by "
                + "(`LocalSyncTransport.CopyPlace.Claims`), each slot's other entries walked as the rest of the worktree - no link - a "
                + "Windows junction or a directory link is met as the link it is, held as itself, never followed - and no mount: a volume mounted in the worktree refuses the walk, 16, naming it as the "
                + "mounted volume it is, before any copy goes, in the checks, the dry run and the removal alike; a worktree gone already, whose deletion still asks what is kept in it, holds none; a stop ends it between "
                + "any two directories; linear in the directories outside the copies "
                + $"(`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.RemoveHostCopiesInTreeAsync)}`); each entry it stops at - a copy, "
                + "or what a removal of one left aside - is no work of the worktree's, ignored by git or not: the checks and the second look the removal takes before any file of the worktree goes "
                + "ask git's status with what lies under each left out (`WorkersGone.HostCopies`, "
                + $"`{nameof(WorktreeInspector)}.{nameof(WorktreeInspector.FindAsync)}`, `{nameof(IGitClient)}.{nameof(IGitClient.GetStatusAsync)}`), "
                + $"the found list of the same walk (`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.HostCopiesIn)}`, "
                + $"`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.Found)}`) - as every read an agent's fold makes of what its worktree "
                + $"changes leaves each out (`{nameof(AgentFold)}.{nameof(AgentFold.AgentChangedAsync)}`) - so only what else lies beside a copy is uncommitted work the "
                + "deletion refuses to lose; "
                + "each is asked and removed as a "
                + $"host removes one (`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.RemoveCopyAsync)}`): a run in it or in a leg "
                + "copy kept in it keeps the worktree, exit 13, then a marker that does not read, then files that cannot be counted keep it in "
                + "the code of why - asked in that order, its files weighed last, by the checks, the dry run and the removal alike, so a copy "
                + "a run holds is held, 13, however its files count - one the harness took over is said and goes with the worktree, and `--force` deletes them with it. The worktree "
                + "itself is held by the deletion's own run, as the removal of everything in it, in the record of the places of hosts' "
                + "copies kept by the system whose files it lies on (`TreeMachines.PlaceOf`) - never in a copy, so the hold writes nothing in one and follows no link in one (`RunLock.TryHoldPlaceAsync`, "
                + "`LocalSyncTransport.TreeHeldAsync`) - from before any family of the copies kept in it is looked for until the worktree has gone: from then on a write a sync makes "
                + "anywhere in it, into a copy the walk did not find among them, is refused, 13, naming the deletion, and so is a run's take of "
                + "the own lock of any copy in it, as every take of the lock of a host's copy reads that record for a removal of its place or of "
                + "a tree it lies in (`RunLock.RemovalsRead`) - for those alone, so a sync's write standing there, whose tree cannot be walked, "
                + "never ends that take - and every question of who holds such a copy, of one or of many, reads that record by the take's own "
                + "rule (`RunLock.AskingOf`, `RunLock.Weighing`), so it names a removal standing there as the take meets it, with that record as "
                + "its way out, and nobody where a removal asks within its own hold. Where a sync's write, or another removal, holds a place in it, "
                + $"the worktree is not held, and no copy in it is removed, a mutation worker or a leg copy no more than a host's "
                + $"(`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.HeldOff)}`), whatever the look for the host copies then meets, which is said beside what holds it: each copy "
                + "whose place is held - asked of the record once for all of them, as the dry run asks it (`RunLock.PlacesHeldBy`) - is left "
                + "held by it, every other left whole, unreached, held by what holds the removal off, each line carrying the "
                + "question that was answered, nothing asked again (`TreeTaken`, `PlaceHeld`) - nothing would hold its place as it "
                + "went - and the worktree is kept, 13, `--force` or not: a force never takes another's hold. A run that took one since the checks, asked in the copy's own lock, keeps it, 13. Where that record does not "
                + "read, or the worktree's hold in it cannot be taken, each copy found keeps the worktree in the code of why, said in the words "
                + $"the dry run says a place that cannot be asked in (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Untold)}`), the one maker of that "
                + "line, and a force past it is offered as one that cannot rule out a sync writing there; where it finds none, or forced, the worktree goes on unheld, warned so, as where a full "
                + "disk has no room for the hold (`RunLock.SayUnheld`). Every write a sync makes into a "
                + "copy - each request of it from another machine, each call of it here - holds the same place there for as long as it writes "
                + "(`LocalSyncTransport.WrittenAsync`), so a write and a deletion's hold exclude each other: a deletion meeting a write keeps the "
                + "worktree, 13, and a write meeting a deletion's hold is refused, 13, naming the removal, told from another write by the take's "
                + "own holder (`RunLock.Removes`); what letting the record go met is said beside either, never in its place. Per write, never per sync: between two writes a deletion may take the place, the sync's next write is "
                + "refused so, and what it had made goes with the worktree. The three "
                + "families are asked in that one order by one owner, for the deletion, its checks and its dry run alike "
                + $"(`{nameof(WorktreeService)}.RemoveCopiesAsync`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Where copies of more than one family keep it, which one does, and its code, are decided across them as within one family's "
                + $"removal (`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.And)}`, `{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.Kept)}`): "
                + "the kind of copy its verdict ranks first, among them the highest code, whichever family holds it - never the workers' "
                + "because they are asked first. A copy not removed is weighed by the one map of the code a copy or a family was left "
                + $"not removed with (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Verdict)}`, `{nameof(Verdicts)}.{nameof(Verdicts.OfACopyLeft)}`): "
                + "file-failed for a file the harness met (16), which ranks before one held, so such a copy keeps the worktree in 16 beside "
                + "one a run or a sweep holds; failed for a program it ran (20); stopped where a stop left it part way (130, or the stopped "
                + "verdict's 21); failed for a refusal - a marker that does not hold what the harness writes, a lock or a record that does "
                + "not read (13) - which ranks after one held, and which waiting never ends: a hold is never read from a code, only where it "
                + "is met. A family that cannot be looked for is weighed in that one ranking too "
                + $"(`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.EndBeside)}`), by the same map, in the code of what kept it: leg "
                + "copies a full disk kept from being looked for (16) end the deletion before a worker a sweep holds, said as that failure "
                + "and never as a wait, one held ends it before a failure of a program (20), and a family the "
                + "listing could not look in (`WorktreeInspector.CouldNotBeLookedIn`, 16) ends it before a worker left for a refusal (13) - "
                + "the message and the code say the one ranked first; poisoned only for a defect's code. A caller is told it can wait only "
                + "where a held one ranks first and nothing beside it keeps the worktree that waiting does not change (`WorkersGone.Waits`, "
                + "over `WorkersGone.Stop`): one held beside a worker whose marker does not read is waited for and put right alike, never a "
                + "wait alone - the one rule who holds the copies reads too (`CopiesHeldAsync`), so a deletion's dry run and its stopped "
                + "`--apply` answer as delete-worktree does.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "removed or told, and a copy kept once some had gone says which went (see *Mutation testing*); and the copy's own marker "
                + $"is read next, before any worker goes, and that of what an earlier removal of it left aside (`{nameof(CopyMarkerRead)}.{nameof(CopyMarkerRead.Aside)}`) "
                + "- that one copy's alone, no other copy listed "
                + $"(`{nameof(ISyncTransport)}.{nameof(ISyncTransport.ReadMarkerAsync)}`, `{SyncServe.ReadMarker}`) - and the dry run reads "
                + $"the same, asking what each holds as well (`{SyncServe.ReadMarker} <root> {SyncServe.Weigh}`), so both say it in the "
                + "same words, where the host may look the copy up and not list the directory it is kept in too: a copy whose marker "
                + "cannot be read keeps its workers, as the dry run says, and one no marker is in that holds nothing at all goes, "
                + $"as the dry run says too (`{nameof(CopyHolding)}.{nameof(CopyHolding.Nothing)}`), while one no marker is in "
                + "that cannot be looked in, itself or a directory in it - the copy, or what a removal left aside of it - stays recorded with its workers, in the "
                + "code of what kept it from being looked in, said by both alike "
                + $"(`{nameof(CopyHolding)}.{nameof(CopyHolding.Unlooked)}`), never as a size that could not be counted, which keeps nothing "
                + $"(`{nameof(CopyHolding)}.{nameof(CopyHolding.Unmeasured)}`); and a directory that stands where the copy would be moved "
                + "aside, and that nothing says is the harness's, refuses the removal (13) with the copy and its workers whole, naming that "
                + $"directory and that it is to be moved or removed (`{nameof(CopyMarkerRead)}.{nameof(CopyMarkerRead.InTheWay)}`). Why a copy "
                + $"stays recorded for what was read of it is one answer, for the removal, its dry run and `list-worktree --hosts` "
                + $"(`{nameof(WorktreeReports)}.{nameof(WorktreeReports.LeftFor)}`), as is what a removal does with it "
                + $"(`{nameof(CopyMarkerRead)}.{nameof(CopyMarkerRead.Removal)}`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Before any of a copy goes, and for a dry run alike, its host asks the copy's own run lock and that of each leg copy kept in it "
                + $"(`{nameof(LegCopies)}.{nameof(LegCopies.InIt)}`, all in one question - `{nameof(RunLock)}.{nameof(RunLock.AskEach)}`, "
                + "which reads their files once each in the lock's one order - this machine's record of holds, any other system's record of "
                + "the places of copies, then each lock's own file, those of one kind by the place their mutex is named by "
                + $"(`RunLock.InOrder`, `{nameof(RecordMutex)}.{nameof(RecordMutex.PlaceOf)}`), so a worktree spelt through a link and as it leads "
                + "to is one place in it - told by the files alone, so a question and a take reading two of them never wait on each other - "
                + "never one inside another's window - asked by "
                + $"`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.RemoveWorkersAsync)}` before it looks for a worker): a held run's "
                + "keeper outlives the connection and the command here that sent it, whose own hold on the copy here ended with it, and "
                + $"holds the copy there and nowhere else - so it keeps the copy whole, named as what holds it, refused-locked ({HarnessExit.Refused}), "
                + $"and a lock there that does not read keeps it in the code of why (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Untold)}`), each "
                + $"weighed with the workers by one rule (`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.Kept)}`, "
                + $"`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Copy)}`). Each lock is asked again as the copy itself goes, and the copy is "
                + $"renamed to its aside (`{nameof(RemovalAside)}`) while all of them are held off every run, in one order "
                + $"(`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.RemoveCopyAsync)}`): a run that took one since keeps the copy "
                + $"whole, weighed and named as before (`{nameof(HarnessException)}.{nameof(HarnessException.KeptBy)}`, "
                + $"`{nameof(SyncRemoveAnswer)}.{nameof(SyncRemoveAnswer.Kept)}`), and none starts in a copy that is going; what a removal "
                + "that stopped left aside, its marker last there too - after the file of its tree's origin beside it, so a kill between "
                + "the two leaves nothing unmarked - the next removal of the copy takes first, said where the copy itself then stays, and "
                + "its dry run weighs with it, or apart where the copy would stay.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"Each is read as its removal reads it (`{nameof(HostCopyFound)}.{nameof(HostCopyFound.Read)}`), so what the clean does with it "
                + "is said by what the clean goes by: one a removal stopped part way in is listed, never missing, with the size of what that "
                + $"removal left aside and, where the clean does not leave it for what it read of it (`{nameof(WorktreeReports)}.{nameof(WorktreeReports.LeftFor)}`), "
                + "that the clean removes it (`leftAside` in `--json`: its `path`, its `bytes` or why they are "
                + "`unmeasured`, and whether the copy itself is gone, `copyGone`) - in the copy's own size only where the clean takes both, or "
                + $"the copy is gone, and apart where the copy stays (`{nameof(CopyMarkerRead)}.{nameof(CopyMarkerRead.WeighedAside)}`, the one rule the "
                + "size and its words alike read) - and one nothing "
                + "marks that holds nothing at all as one the clean removes.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "in the code of the copy that keeps it, by the one rule of every removal that leaves copies (`Verdicts.OfARemoval`, "
                + "`HostCopyRemoval.ExitCode`, as `WorkersRemoval.Kept` among the copies kept in a worktree): of the kind its verdict "
                + "ranks first - each copy left carrying the verdict and the code set where what left it is known (`CopyLeft`), never guessed "
                + "back from a code - the highest code among them - 13 where a run or a sweep holds one (refused-locked) or it was "
                + $"refused (failed: a lock, a record or a marker that does not read, `{nameof(Verdicts)}.{nameof(Verdicts.OfACopyLeft)}`; a place "
                + "the walk could not see past there, met once a worker kept in it had gone, which the host answers beside what went, "
                + $"`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.Untold)}`, the line saying both; a copy "
                + "whose marker does not read said and weighed by the removal as its dry run finds it, a host answering why since "
                + $"protocol 29 - `{nameof(HarnessException)}.{nameof(HarnessException.MarkerUnread)}`, "
                + $"`{nameof(SyncRemoveAnswer)}.{nameof(SyncRemoveAnswer.ProblemCode)}` - never by the code other refusals share), 15 "
                + "where its host is unreachable, 16 where the copy, or a mutation worker kept in it, could not be removed "
                + "whole there or told for a file the system would not give, or its workers could not be looked for, a "
                + "worker that could not be told otherwise in the code of what left it so (13 for a marker that does not "
                + "hold what the harness writes; `WorkerLeft.Code` and `HostCopyFound.ProblemCode`, carried from a host "
                + "since protocol 28, each given where its copy is left so and on no other",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "so a copy whose directory is gone is answered as not there, and forgotten - only where the host looked and found none: a "
                + "copy it could not look at, below a directory its user may not enter, is never taken for gone "
                + $"(`{nameof(LocalSyncTransport)}.IsThere`, `{nameof(LookedFiles)}.{nameof(LookedFiles.MayBeThere)}`), nor one whose "
                + "marker's place it could not look at for a copy holding none, so each stays recorded, file-failed, "
                + $"{HarnessExit.FileFailed}, its workers with it, in the removal as in its dry run, and a tree whose copy there cannot "
                + "be looked at is never said to have none.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a copy's code and words of why its marker could not be read, as a removal's answer's, checked as one pair "
                + $"(`{nameof(UnreadMarker)}.{nameof(UnreadMarker.Of)}`: both or neither, the code never success, the words never empty)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "21 where a stop on its host left a copy, or the removal of the workers kept in one, part way "
                + $"(`{nameof(CopyLeft)}.{nameof(CopyLeft.KeptBy)}`, `{nameof(Verdicts)}.{nameof(Verdicts.OfACopyLeft)}`), stopped - a "
                + "deletion stopped part way, never its own code, and never poisoned - beside which a copy left for a file the harness met "
                + "still ends it 16; 130 only where the command itself is interrupted",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"its copies stay recorded, refused, exit 13 - weighed failed (`{nameof(CopyLeft)}.{nameof(CopyLeft.Untold)}`), which waiting "
                + "never ends, never refused-locked -",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "so a link made on the way since the look is never followed either - the making fails naming it, in the "
                + "code of a file failure the harness met in its own place (16), and the take-back leaves what is there as "
                + "it stands.",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Architecture says a marker the disk would not give ends in the code of a file failure the harness met, with the
    /// remedy of running again once it can be read - never the remedy of a marker that does not read, to delete it.
    /// </summary>
    [Fact]
    public void Architecture_SaysAMarkerTheDiskWouldNotGive_IsNeverToBeDeleted()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "A marker the disk would not give - another program holds it, or this user may not read it - is no marker this "
                + "build cannot read: it ends what asked in the code of a file failure the harness met, 16, saying which and "
                + "that nothing was changed, and its remedy is to run again once it is let go or can be read, never to delete it. "
                + "Either is said naming the copy as the configuration spells it, `~` kept, the marker read where this machine keeps "
                + "it - so the listing a dry run reads and the removal name one copy in one spelling.",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The worktrees topic says a Ninja build leaves its dead outputs out of the path budget's warning - which a
    /// build of this tool leaves only where they were dead as it began, as a configure run outside this tool
    /// leaves them - and names the ninja command that removes them, removing nothing itself.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysDeadOutputsAreLeftOutOfTheWarning_AndWhatRemovesThem()
    {
        var result = HelpText.Of("worktrees");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains("A Ninja build leaves out of that warning the outputs ninja says no target of it produces any more", text, StringComparison.Ordinal);
        Assert.Contains("What a phase of a build of this tool leaves no rule making starts the build from clean", text, StringComparison.Ordinal);
        Assert.Contains("these are ones dead as the build began, which a configure run outside this tool leaves", text, StringComparison.Ordinal);
        Assert.Contains("naming 'ninja -t cleandead', which removes them; of them the harness removes nothing.", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The worktrees topic says list-worktree shows the copies hosts keep and those a gone worktree left, what --hosts
    /// asks the hosts, and what a host that cannot be asked does to the command.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysListWorktreeFindsTheCopiesAGoneWorktreeLeft()
    {
        var result = HelpText.Of("worktrees");
        var text = Prose.Words(result.StandardOutput);

        foreach (var said in new[]
        {
            "list-worktree lists each worktree with the copies this machine records hosts keeping of it, and the copies "
                + "left by worktrees that are gone - removed by hand, or by another tool - with the clean --gone-copies that "
                + "removes them by their tree, never a delete-worktree of their name, which a worktree here may bear now: "
                + "where one does, a live agent's among them, the line says so, and that deleting it would take them too.",
            "one the record does not hold - made from another checkout or machine, or forgotten here, which nothing here "
                + "reaches, said with the tree its marker says it was made from and whether that tree is on this machine, "
                + "looked for as a recorded copy's is, by its place on Windows where its marker records one beside WSL's "
                + "spelling - and one recorded that is not there: a gone tree's, which the clean forgets, or a tree's here, whose next "
                + "sync makes it again. One a removal stopped part way in is listed with the size of what that left aside, and one nothing "
                + "marks as the harness's that holds nothing at all is listed too: the clean removes either, as the list says.",
            "The copies a gone worktree left are removed alone, told by their tree, never by the name, by clean "
                + "--gone-copies ('help space').",
            "For a name whose worktree is gone, it removes what any worktree of that name left, and never the copies of one "
                + "that still exists, or of one that cannot be looked at here, which stay recorded and are said, refused "
                + $"({HarnessExit.Refused}).",
            "Each recorded copy is looked for where it was kept, as its removal acts on it: one kept beside an earlier "
                + "repositoryPath, before the host's item or config.json named another, is asked about there, and listed beside "
                + "it. A tree that cannot be looked at here - a path spelt for another system, a drive or a share that is not "
                + "mounted, a directory this user may not look in - is never listed as gone: it is said with why, and nothing "
                + "here removes or forgets its copies.",
            "With --hosts it also asks each declared host which worktree copies it keeps beside its repositoryPath, and "
                + "how large each is - or why that could not be measured, its 'bytes' null and why as 'unmeasured' in --json, the "
                + "others still weighed - and sets them against that record",
            $"{HarnessExit.HostUnavailable} where a host cannot be reached. --json prints the listing as one JSON document.",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The worktrees topic says where an orchestrator's agents' worktrees sit, that they are named by their address, that
    /// a directory holding worktrees is never deleted as one, and how their copies are named apart.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysAgentsWorktreesAreNamedByTheirAddress()
    {
        var result = HelpText.Of("worktrees");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains(
            "An orchestrator's agents' worktrees sit below the directory named for it, <worktrees.root>/<orchestrator>/<agent>, made by "
            + "create-agent with its records, never by create-worktree. list-worktree lists each as orchestrator/agent, and delete-worktree "
            + "takes that address; one a deletion takes away while it is listed - the engine deletes an agent that only read once its work "
            + "is over, beside the run's next steps - is not listed, never a failure of the listing. "
            + "A directory there that cannot be looked in, or whose links or record lead where nothing can tell, is said with its name and "
            + "why, nothing below it listed, and the rest is listed, by create-agent and list-orchestrator too. "
            + "An agent's worktree is a repository of its own, not one of git's linked worktrees: it borrows this "
            + "checkout's objects through its alternates and writes only its own, holds no ref but its detached HEAD, and includes this "
            + "checkout's configuration before its own keys, so git worktree list here does not show it and nothing done in it reaches "
            + "this checkout's refs or objects. Its own .git/config carries the mark naming this main checkout and its address: a command "
            + $"run inside it finds this main checkout, one whose mark names a checkout that does not lend it its objects is refused ({HarnessExit.Refused}), "
            + "and list-worktree --json says \"kind\": \"repository\" of it and \"kind\": \"worktree\" of a linked one. The commit it "
            + "stands on is kept alive here under refs/harness/worktree-base/<address>, written before it is made, and the commit a move of "
            + "its base goes to under refs/harness/worktree-moving/<address> until the move ends; one removed by hand refuses every verb on "
            + "the agent, naming the git update-ref that writes it again. Inside this checkout it is made, and taken back where its "
            + "making fails, through the directories held from this checkout's root, never by their names: a link on the way to it, "
            + "which would lead it into this checkout's git directory or out of it, refuses the making "
            + $"({HarnessExit.Refused}), naming the link, nothing made; one made there after that look fails the making "
            + $"({HarnessExit.FileFailed}), naming it, followed neither by the making nor by its take-back. An agent a release before v0.6.19 made, its worktree one of git's linked worktrees, is refused by name: take "
            + "its work out of it with git, remove it by 'git worktree remove', then delete the agent's directory. "
            + "The directory named for an orchestrator is never deleted as one while worktrees are below it, or a "
            + "directory holding a .git of its own that git records no worktree at - what a removal left, or one somebody made there, a person's to look in and "
            + "delete - --force "
            + $"or not ({HarnessExit.Refused}), nor any directory with no .git of its own while git cannot list its worktrees "
            + $"({HarnessExit.FileFailed}); a worktree's own submodules are never taken for worktrees. A worktree git records at another "
            + "place that holds none now - as after the checkout, or the worktrees in it, were moved by hand, its .git file and git's record "
            + "still naming where they were - is a worktree with its work in it, never a directory to delete: list-worktree, delete-worktree, "
            + "delete-orchestrator and every agent verb name 'git -C <main checkout> worktree repair <path>', which points the record and the "
            + ".git file back at each other, and list-orchestrator says of a live agent whose worktree git cannot open, or holds as another "
            + "kind than its record names, that it cannot be worked on and why, never that the agent stands live at it (\"worktreeProblem\" in "
            + "--json). A plain worktree cannot take an "
            + "orchestrator's name. An agent's copies on hosts are kept under orchestrator--agent, so two orchestrators' agents of one name "
            + "keep theirs apart.",
            text,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The worktrees topic says that on Windows each junction is removed as a link before git runs, what stops that,
    /// and that git worktree repair is named only while git still records the worktree.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysJunctionsAreRemovedAsLinks_AndWhenRepairIsNamed()
    {
        var result = HelpText.Of("worktrees");
        var text = Prose.Words(result.StandardOutput);

        foreach (var said in new[]
        {
            "On Windows, each directory junction in the worktree is removed first, as a link, never what it leads to: git leaves "
                + "every junction, and the directories above it, while reporting the worktree removed.",
            $"One that cannot be removed stops the deletion before any file of it goes ({HarnessExit.FileFailed}), and a volume "
                + "mounted on a directory is never unmounted. On Linux and macOS a volume mounted on a directory in it - on Linux "
                + "a bind mount of a directory among them - is never gone into: the deletion stops there "
                + $"({HarnessExit.FileFailed}), what went before it gone, still a worktree. Every git command the harness runs "
                + "on Windows reaches a path past 260 characters as any other (core.longpaths).",
            "A directory under the root with no .git and no record of git's - what a removal that stopped part way leaves - is "
                + $"refused ({HarnessExit.Refused}), naming --force; git worktree repair is named only while git still records a worktree there - "
                + "at that path, or, after the checkout was moved by hand, at another place that holds none now.",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The worktrees topic says a checked removal is the harness's own and reversible until the worktree's files are
    /// gone, what a removal that stops part way leaves and names, and that a live agent's worktree is refused, naming
    /// delete-agent, unless --force.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysACheckedRemovalIsReversible_AndALiveAgentsWorktreeIsRefused()
    {
        var result = HelpText.Of("worktrees");
        var text = Prose.Words(result.StandardOutput);

        foreach (var said in new[]
        {
            "Once every check has passed, the removal of one of git's linked worktrees is the harness's own, every step of it "
                + "reversible until the worktree's files are gone: git is asked once more what changed in it and whether it is "
                + "locked, and a file changed or added since the checks, beyond the changes being discarded - told by its path, "
                + $"as git's status gives it - or a lock, refuses it ({HarnessExit.Refused}) with "
                + "nothing removed; then everything in it but its .git file is deleted, by a deletion that reaches any path, "
                + "however long, and only then is git asked to clear its record of it, the .git file going with the directory.",
            $"A removal that stops before git clears that record - a file another program holds ({HarnessExit.FileFailed}), "
                + $"or an interruption ({HarnessExit.Cancelled}) - leaves a worktree git still knows, its .git file and git's "
                + "record of it there, and says so, naming 'git -C <path> checkout -- .', which puts back the files its index "
                + "holds, and, where it holds submodules, 'git -C <path> submodule update --init --recursive', which puts back "
                + "theirs, the directory junctions it had removed, which nothing puts back, and the delete-worktree --force that "
                + "finishes it. --force has git remove the worktree, and deletes whatever git left.",
            "It has no lock and no record of git's. Once its checks pass, git is asked once more what changed in it and what "
                + "was committed in it, and a file changed or added since, beyond the changes being discarded, or a commit made "
                + $"since, refuses it ({HarnessExit.Refused}) with nothing removed; then everything in it but its own .git directory "
                + "is deleted, and that last, its read-only object files with it. That it began is noted first, on the disk, in the "
                + "account's isolation directory, so one cut off, by a loss of power too, is finished by the same delete-worktree or delete-agent again, never forced",
            $"list-worktree passes such a tree over, saying so, and a command started in it is refused ({HarnessExit.Refused}). Before that it waits for a git of the tool's in another command that is at work "
                + "over the tree - one that wrote it, as a commit does, has it looked at once more - and, as it deletes, for another program that has a file in it open, and says what it waits for;",
            "The worktree of an orchestrator's live agent - one whose record says it is live and names that worktree - is "
                + $"refused ({HarnessExit.Refused}), naming the delete-agent that deletes it with the agent, its evidence and "
                + "transcripts kept; one whose record cannot be read is refused too, since whether the agent is live cannot be "
                + "told. --force deletes the worktree anyway, leaving the agent's record naming a worktree that is gone. A closed "
                + "or deleted agent's worktree is deleted as any other.",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The worktrees topic says that on Windows a worktree something holds part of is refused whole, with nothing
    /// removed, what holds one and what does not, what to do where it is the command's own current directory, and
    /// that --force does not look.
    /// </summary>
    [Fact]
    public async Task WorktreesTopic_SaysAWorktreeSomethingHoldsIsRefusedWholeOnWindows()
    {
        var result = HelpText.Of("worktrees");
        var text = Prose.Words(result.StandardOutput);

        foreach (var said in new[]
        {
            $"On Windows, without --force, a worktree something holds part of is refused ({HarnessExit.Refused}) whole once "
                + "every check has passed, with nothing removed, naming what is held: a directory that is a process's current "
                + "directory, this command's own among them, a file open without sharing its deletion, or one a program is "
                + "running from.",
            "The removal would stop there part way, with some of the worktree's files already gone.",
            "Close what holds it and run delete-worktree again, from outside the worktree where it is this command's own.",
            "A watcher on a directory, as an editor keeps, holds nothing; --force looks for nothing, and goes as far as it can.",
            "or, on Windows, a directory in it cannot be looked through for what holds it, nothing is deleted and it exits "
                + $"{HarnessExit.FileFailed}.",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }
}
