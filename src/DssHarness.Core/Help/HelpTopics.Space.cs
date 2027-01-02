using System.Globalization;
using System.Text;
using DssHarness.Core.Ci;
using DssHarness.Core.Anchors;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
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
using DssHarness.Core.Secrets;
using DssHarness.Core.SetUps;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    private static string RenderSpace()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Disk space");
        builder.AppendLine();
        builder.AppendLine("clean removes each selected leg's build directory where the leg runs: in this");
        builder.AppendLine("machine's tree, or in a WSL distribution's or an ssh host's copy of the tree it is");
        builder.AppendLine("typed in. The mutation workers a sweep of the leg keeps in that tree go with");
        builder.AppendLine("it - its self-test's too, and those of a variant no leg there builds any more -");
        builder.AppendLine("under the lock a sweep takes: one a live sweep claims is kept, one whose claim does");
        builder.AppendLine($"not read is left saying why, failed in that refusal's code ({HarnessExit.Refused}) - file-failed,");
        builder.AppendLine($"{HarnessExit.FileFailed}, where the disk would not give it - never a wait, the rest still going, one that cannot be");
        builder.AppendLine("removed ends the leg file-failed, which still says what went, and a directory under");
        builder.AppendLine("a worker's name that no sync made is said and left ('help mutations'). The copies of");
        builder.AppendLine("the tree");
        builder.AppendLine($"its legs work in, in the tree's {HarnessLayout.LegsDirectoryName} slot, go the same way - the leg's own variant's and");
        builder.AppendLine("those of a variant no leg builds any more, whatever the configuration says now -");
        builder.AppendLine("each under the lock a run takes on it: one a run is building in, or replacing, is");
        builder.AppendLine("kept and said - on a host, the copy a sweep works in there among them, with its");
        builder.AppendLine("workers - and one whose lock does not read is left saying why, failed in that");
        builder.AppendLine($"refusal's code ({HarnessExit.Refused}) - file-failed, {HarnessExit.FileFailed}, where the disk would not give it - the");
        builder.AppendLine("rest still going. A worker or a copy whose files cannot be counted is left so too, alone.");
        builder.AppendLine("A host holding no copy of the tree holds nothing of it to remove. A build");
        builder.AppendLine("directory, workers or copies that cannot be listed, measured or removed - a full disk,");
        builder.AppendLine("a denied path - end the leg file-failed and clean exits 16, never failed (20), which");
        builder.AppendLine($"is a wrapped command's. A place that could not be told ends the whole clean, refused ({HarnessExit.Refused}),");
        builder.AppendLine("naming it - as a lock file that does not read does - and where something of the leg had");
        builder.AppendLine("gone by then, its line, stopped, says what went; but where another leg's line is");
        builder.AppendLine($"poisoned the clean exits {HarnessExit.InternalError}, the refusal said beside it. A clean interrupted then");
        builder.AppendLine($"says it so too, and exits {HarnessExit.Cancelled} - of a leg on a host, where the host had answered by then; one it had not");
        builder.AppendLine("has no line, and is named as left without a verdict. A refusal met beside the");
        builder.AppendLine($"interruption is said after it, the exit still {HarnessExit.Cancelled}.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A run keeps, in its temp, a copy of each tree whose red tests it runs again without one work item's changes - "
            + $"{OrchestratorLayout.RerunCopyName} for the main tree, {OrchestratorLayout.RerunCopyName}-<agent> for an agent's ('help layout') - each a repository of its own at the commit the tree stands on, with the build directories of the legs run in it: the room "
            + "a build of that tree takes, kept while its agent lives so each build there stays incremental. clean leaves "
            + "them; the agent's deletion takes its copy away, and the run's deletion takes away every one left. A copy of the main "
            + $"tree's HEAD, {OrchestratorLayout.AdvisorCopyName}, is there from the first question its advisor reads one for, with nothing built in it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What nothing uses any more goes by itself, with nobody asked and no setting for it. A slice's agent is deleted as it is "
            + "folded in or given up, with its worktree, all built in it and the copies hosts keep of it. As a run ends, done or "
            + "failed, it takes away, here and on every host this repository's records name: the copies a run that is done kept, the "
            + "agents that only read it left, the copies hosts keep of worktrees that are gone, and the legs' copies and "
            + "mutation workers of a variant no leg names any more, with its builds in the copies syncs made on hosts - which a build or a test takes too, of the trees and hosts it "
            + "worked in. The builds of such variants in trees of yours are left, for a file of yours may lie in one: one line says how many they are and their size, and free-disk shows them, for you to choose of. All this goes by those records alone and searches no disk, so nothing of another repository and nothing you made is "
            + "met. What is held, changed, used within a day where no leg names it, or cannot be looked at stays, each said once with "
            + "why; a host that does not answer is asked again as the next run ends. A run that is not done keeps all it holds, for it can "
            + "be gone on with: the end of another names it, since when it stands, what its builds hold and the command that gives it up. What the "
            + "next run builds in stays. It changes nothing of how the run ended, and is in --json as freed, and in "
            + "read-orchestrator-state. free-disk lists all the rest, for you to choose of.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An agent an older issue pauses keeps its worktree and what was built in it, and maxOpenAgents does not count it, so "
            + "a run can hold more of both than that limit ('help workflows'). No room is weighed before a worktree is made: on a "
            + "full disk its making fails in git's words, or the system's, and what was made of it is taken back. A leg's "
            + "build is weighed against what is free then, whatever fills the disk ('help admission').");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"clean {CleanService.GoneCopiesOption} removes only the copies hosts keep of worktrees gone from this machine, "
            + "told by the tree this machine's record of host copies names - never by the name a copy is kept under, so a "
            + "worktree here that bears a gone one's name, a live agent's among them, keeps its own copies. It is driven by "
            + "that record, not by the legs: every host the record names such a copy on is asked, one no declared leg runs "
            + "on any more among them, each on a line of its own named as the record spells the host, in place of the legs' "
            + "lines; --legs narrows it to the hosts the selected legs can run on. A tree is gone only where that is seen: "
            + "its path is whole on this machine, nothing is at it, and the directory it was in - for an orchestrator's "
            + "agent, the one its orchestrator's was in, once that is gone too - is there to look in. One that cannot be "
            + "looked at - a path spelt for another system, a drive or a share that is not mounted, a directory this user "
            + "may not look in - is never taken for gone: its copies stay recorded, each kept, failed "
            + $"({HarnessExit.Refused}) - no run holds it, so waiting never ends it - its line saying why. Each copy goes as deleting its worktree would remove it, at the "
            + "path the record names, under the same lock: a copy the harness took over, or one nothing marks as its own that "
            + "holds something, is forgotten and left where it is, one nothing marks that holds nothing at all goes, and one "
            + $"nothing marks that cannot be looked in is kept file-failed ({HarnessExit.FileFailed}), since whether it holds "
            + "anything cannot be told; one the host no longer keeps is forgotten - never one it could not look at, "
            + $"kept file-failed ({HarnessExit.FileFailed}) - and one a run or a sweep holds is "
            + $"kept, refused-locked ({HarnessExit.Refused}); one whose marker cannot be read is kept failed "
            + $"({HarnessExit.Refused}) where it does not hold what the harness writes - waiting never ends it - or file-failed "
            + $"({HarnessExit.FileFailed}) where the disk would not give it, said and weighed alike by the clean and its dry run, "
            + "a host answering why. A host that cannot be "
            + "reached is said on its line, unavailable, its copies kept recorded for a later clean, and the next host is "
            + $"asked all the same ({HarnessExit.Incomplete}); one no configuration here declares any more can never be "
            + "asked, so its copies are forgotten and left on it for you to remove, as deleting a worktree forgets them. "
            + "With --dry-run it says what each holds and what removing it would do, measured at that same path - beside "
            + "the repositoryPath it was kept beside, whatever the host's item or config.json name now - and removes and "
            + "forgets nothing. Every "
            + "line names the record, and so does the line the clean ends on - one saying it records none where it does. "
            + "The clean ends in the code of the copy its verdict ranks first among every host's, the highest code among them - "
            + $"{HarnessExit.Refused} for a copy kept failed for a refusal, or refused-locked; {HarnessExit.CommandFailed} only where a "
            + $"program failed there; where nothing failed, an unreachable host ends it {HarnessExit.Incomplete}.");
        builder.AppendLine();
        builder.AppendLine($"  {ToolPackage.Command} clean --legs linux-arm64-debug,linux-arm64-release");
        builder.AppendLine($"  {ToolPackage.Command} clean --legs linux-arm64-debug --dry-run");
        builder.AppendLine();
        builder.AppendLine("It writes nothing where it removes before it has removed - no sync, no lock entry,");
        builder.AppendLine("no run records - so it frees a disk a build filled. A leg a run is building is");
        builder.AppendLine("refused-locked, naming the run: the lock file is read, never written. The directory");
        builder.AppendLine("is renamed aside, then removed, so a build started meanwhile starts in a new one; what");
        builder.AppendLine("an interrupted removal left aside, the next clean of that leg removes. A build");
        builder.AppendLine("directory that is a link is left alone: what it holds is wherever it points. Each");
        builder.AppendLine("leg's line says what was removed and the room left on its filesystem; --dry-run says");
        builder.AppendLine("what each holds and removes nothing, and ends as the clean would: a leg a run is");
        builder.AppendLine("building, or whose workers a sweep holds, or whose copy a run holds, is");
        builder.AppendLine($"refused-locked in the dry run too ({HarnessExit.Refused}), with what each holds still said. --json carries");
        builder.AppendLine("all of it as each leg's 'space', with its mutation workers' as 'workerBytes' and its");
        builder.AppendLine("copies' as 'copyBytes': what was removed of them - 0 where every one there was kept -");
        builder.AppendLine("or, in a dry run, what is there. Where a dry run could not count them all, what an");
        builder.AppendLine("earlier removal left aside among them, it gives no such number: 'workersUncounted' or");
        builder.AppendLine("'copiesUncounted' says how many it could not, each named on the leg's line with why, or");
        builder.AppendLine("neither is given where they could not be listed, which the line says. Its 'removed'");
        builder.AppendLine("is true only where the build directory itself went, whole; its 'buildBytes' counts what");
        builder.AppendLine("earlier removals of it had left aside too. A leg whose build directory was left or not measured - a link, locked or");
        builder.AppendLine("not removable - carries a space saying, with 'removed' false, what went of what was");
        builder.AppendLine("left aside, its workers and its copies alone, where any is there.");
        builder.AppendLine();
        builder.AppendLine("A host whose DssHarness is older than this machine's is updated first, as for any");
        builder.AppendLine("command, and the update needs room: a host that is both full and behind has to be");
        builder.AppendLine("freed by hand once.");
        builder.AppendLine();
        builder.AppendLine("A leg is placed only where its host has the room its build still needs, as it is");
        builder.AppendLine("only where the programs it starts are: a build that fills a disk dies half way, and");
        builder.AppendLine("takes any other leg building there with it. What a build needs is what its");
        builder.AppendLine("directory comes to once built - the leg's buildSpaceGiB, or, left out, what a build");
        builder.AppendLine("of its variant recorded as it finished: in this tree's copy, or else the most any");
        builder.AppendLine("other copy of the repository on that host recorded - the main checkout's, a");
        builder.AppendLine("worktree's, an agent's or a plain one, or a leg copy of any of them, named in the");
        builder.AppendLine("line - less what the directory already holds. Legs building on one filesystem of a");
        builder.AppendLine("host are counted together, in the order they were selected, since every build");
        builder.AppendLine("directory stays once built; one that does not fit beside those before it is");
        builder.AppendLine("skipped-unavailable:");
        builder.AppendLine();
        builder.AppendLine("  ssh vps: this leg needs ~11.4 GiB, what worktree o1/xa's copy of the same");
        builder.AppendLine("  variant came to there; 3.2 GiB free on '/'");
        builder.AppendLine();
        builder.AppendLine("A leg nothing has measured that declares no buildSpaceGiB is placed as it always");
        builder.AppendLine("was, and so is one whose directory no build of this version recorded. Nothing is");
        builder.AppendLine("walked to decide: the room is the filesystem's own count, and what a directory holds");
        builder.AppendLine("is what its build recorded. Commands that build nothing - sync, clean - need no room.");
        builder.AppendLine("A sweep of a leg's mutation arms builds in its first worker, never in the leg's own");
        builder.AppendLine("directory, and is placed by the room that worker's build still needs; a self-test");
        builder.AppendLine("builds no tree of the leg's, and is placed by none.");
        builder.AppendLine();
        builder.AppendLine("One command counts only its own legs. Where a machine declares admission ('help");
        builder.AppendLine("admission'), each heavy leg whose need is known also claims the room its build");
        builder.AppendLine("needs as it is let start, and any later heavy leg - of this command or another -");
        builder.AppendLine("waits until its own need fits beside every claim on that filesystem.");
        builder.AppendLine();
        builder.AppendLine("A WSL distribution's disk is a file that grows on a drive of this machine, whatever");
        builder.AppendLine("room the distribution measures for itself - a terabyte, by default. A WSL leg needs");
        builder.AppendLine("its room on that drive too, which this machine's own legs on the drive fill as well.");
        builder.AppendLine();
        builder.AppendLine($"'{ToolPackage.Command} legs -v' says the room on each host it measured - where its copies are");
        builder.AppendLine("kept, and the main checkout for this machine, with the drive a WSL distribution's");
        builder.AppendLine("disk grows on - so a host that is nearly full shows before a run fills it; --json");
        builder.AppendLine("always carries it, as each host's 'space' and a WSL distribution's");
        builder.AppendLine("'diskImageSpace' - or why it could not be measured, as 'spaceUnmeasured' and");
        builder.AppendLine("'diskImageUnmeasured' in their place.");
        builder.AppendLine();
        builder.AppendLine($"{FreeDiskService.CommandName} lists what this machine's repositories hold that can go, each with its");
        builder.AppendLine("size, when it was last written, and whether it is recommended - the records and logs of");
        builder.AppendLine("runs that are over, legs' builds and copies, mutation workers, worktrees, orchestrators");
        builder.AppendLine("whose run is done, codebase graphs, what a build of the repository's own tools left");
        builder.AppendLine("that git ignores, and remote workflows no run used - and at a terminal deletes what you");
        builder.AppendLine($"choose of it: numbers and ranges, or '{ItemPick.Recommended}', then one 'yes' to the total.");
        builder.AppendLine("The largest are told as they are met; the list has the largest first, a line each, and one");
        builder.AppendLine("line for the smaller ones of a kind together, which chooses all of them. --json has each.");
        builder.AppendLine($"  {ToolPackage.Command} {FreeDiskService.CommandName}");
        builder.AppendLine($"  {ToolPackage.Command} {FreeDiskService.CommandName} <folder>... --older-than 30");
        builder.AppendLine($"  {ToolPackage.Command} {FreeDiskService.CommandName} --machines {SpaceMachines.All}");
        builder.AppendLine($"  {ToolPackage.Command} {FreeDiskService.CommandName} --machines 'ssh vps,wsl Ubuntu'");
        builder.AppendLine($"  {ToolPackage.Command} {FreeDiskService.CommandName} --keep <repository>");
        builder.AppendLine($"  {ToolPackage.Command} {FreeDiskService.CommandName} --listing <listing> --delete <id>,<id>");
        builder.AppendLine("The repositories are those a command of this tool ran in on this machine, and those");
        builder.AppendLine("below the folders you name; nothing else of the disk is looked at. Recommended is what");
        builder.AppendLine($"nothing holds, can be made again or is of no more use, and was not written for {FreeDiskService.DefaultUnusedDays}");
        builder.AppendLine("days, or those --older-than names - and only in a repository you said you do not keep:");
        builder.AppendLine("one you were never asked about is asked about first, and until then nothing of it is");
        builder.AppendLine("recommended. --keep and --unkeep, each with a repository's main checkout, say it at any");
        builder.AppendLine("time; what a kept one holds is listed all the same. The mark is yours and this machine's,");
        builder.AppendLine("never the repository's configuration.");
        builder.AppendLine("A whole repository is an item too, never recommended. It cannot be chosen while it alone");
        builder.AppendLine("holds anything: files not committed, those git was told not to look at among them, commits no");
        builder.AppendLine("remote has, a stash, a worktree of it, files git ignores that nothing makes again, or objects");
        builder.AppendLine("another repository of the list borrows. The same is asked of each submodule, checked out or not,");
        builder.AppendLine("and of each repository a build put into it; what cannot be asked keeps it. A build, or a leg's");
        builder.AppendLine("copy, that holds such a repository stays too, when a run's end cleans up as well; clean removes");
        builder.AppendLine("the build you name, and says first what it holds. A worktree git");
        builder.AppendLine("records that this tool did not make goes where a branch keeps all its work. A copy a sync made");
        builder.AppendLine("here that no settings name any more is found by the marker in it, below the folders you name");
        builder.AppendLine("and beside the repositories known. A tree's runs long over are one item, and those of late");
        builder.AppendLine("another.");
        builder.AppendLine("What a run, a sweep or an engine holds is in use and cannot be chosen, nor can a worktree");
        builder.AppendLine("whose own deletion would refuse it - for work not committed or that no branch keeps - or");
        builder.AppendLine("an orchestrator a resume goes on with: a paused, stopped or failed run. An orchestrator's");
        builder.AppendLine("evidence is kept. Of the folders git ignores only those a build made are listed, told by");
        builder.AppendLine("the project file beside them that git holds - bin and obj, target, node_modules -, and");
        builder.AppendLine("packages are recommended only where a lock file beside them says which to fetch again.");
        builder.AppendLine("Each is looked at again right before it goes, and one a run took meanwhile, or a link");
        builder.AppendLine($"stands in the way of, is left and said: the command then exits {HarnessExit.Refused}. What was freed is");
        builder.AppendLine("the room the disks have more than before.");
        builder.AppendLine("With nobody at a terminal it lists and asks nothing. --json gives the listing's name and");
        builder.AppendLine("each item's id, and --listing with --delete deletes those ids and nothing else. A listing");
        builder.AppendLine("ends when another is made on this machine, after a day, and as a repository is marked:");
        builder.AppendLine("list again then. An id is its item's in every listing. A command taken for an agent's");
        builder.AppendLine("lists alone, and neither deletes nor marks.");
        builder.AppendLine($"--machines looks at other machines beside this one: '{SpaceMachines.All}' for every ssh host and WSL");
        builder.AppendLine("distribution the repositories found here declare, or their names. Each is asked once and");
        builder.AppendLine("side by side, by the DssHarness there, which looks and deletes by these same rules; the");
        builder.AppendLine("list says whose settings reached it, and one that does not answer is said while the");
        builder.AppendLine("others go on. Each line, and each id, is of its own machine, and a choice may span them.");
        builder.AppendLine("What is kept here is kept in the copies of it on hosts. A copy whose tree is gone from");
        builder.AppendLine("here is one item, whole, removed as 'clean --gone-copies' removes one.");
        builder.AppendLine($"Your own agent, given the server of '{CodebaseGraphQueryService.CommandName} {CodebaseGraphServer.Option}', has two");
        builder.AppendLine($"tools for it: {FreeDiskTools.ListTool}, which only reads, and {FreeDiskTools.DeleteTool}, which takes a");
        builder.AppendLine("listing and ids of it, and deletes only what you tick in the form your client shows you.");
        builder.AppendLine("A client that cannot ask you deletes nothing and gives the command to type. An agent of");
        builder.AppendLine("a run has neither.");
        builder.AppendLine($"The repositories are kept in <user data>/dssharness/{MachineRepositories.Prefix}-<machine id>.json, and");
        builder.AppendLine($"each listing for a day in the directory {FreeDiskService.CommandName}-<machine id> beside it.");

        return builder.ToString();
    }
}
