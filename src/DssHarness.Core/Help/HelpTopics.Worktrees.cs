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
using DssHarness.Core.Sync;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    private static string RenderWorktrees()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Worktrees");
        builder.AppendLine();
        builder.AppendLine("Names are lowercase letters and digits joined by single hyphens. Their length is");
        builder.AppendLine("the path budget's to decide, measured against the real path of each tree, unless");
        builder.AppendLine("worktrees.maxNameLength sets a longest name of the repository's own.");
        builder.AppendLine($"Use --random to have one of {WorktreeName.RandomLength} characters generated - fewer where");
        builder.AppendLine("worktrees.maxNameLength is shorter - drawn from outside the names worktrees and");
        builder.AppendLine("orchestrators already have, so it is never one of them.");
        builder.AppendLine();
        builder.AppendLine("The path budget is not cosmetic. A worktree's build tree sits below");
        builder.AppendLine("  <worktrees.root>/<name>");
        builder.AppendLine($"which is '{WorktreeSettings.SeededRoot}' in a configuration init writes, and");
        builder.AppendLine($"'{WorktreeSettings.DefaultRoot}' in one that names none. That root is configurable");
        builder.AppendLine("precisely because it is spent before a worktree's own name: a shorter one buys");
        builder.AppendLine("those characters back. Ask list-worktree where a worktree actually is rather than");
        builder.AppendLine("assuming either.");
        builder.AppendLine("On Windows that path, plus build/<variant> for the longest variant this machine");
        builder.AppendLine("builds, plus the longest path the build system generates below that, must stay");
        builder.AppendLine($"under {HostPlatform.WindowsMaxPath} characters - and so must that path plus the longest file the");
        builder.AppendLine("repository tracks, which is all that counts where this machine builds no leg.");
        builder.AppendLine("A build past the limit does not fail as a path error: it appears as compile");
        builder.AppendLine("errors in files the worktree never touched.");
        builder.AppendLine();
        builder.AppendLine("create-worktree refuses up front when the budget cannot be met, and says how");
        builder.AppendLine("long a name would still fit. Both sides of the budget are in config.json:");
        builder.AppendLine("  worktrees.pathBudgetReserve   the longest path your build generates below its");
        builder.AppendLine("                                own build directory, relative to it; the check adds");
        builder.AppendLine("                                build/<variant> and every separator itself. Leave it");
        builder.AppendLine("                                out and each variant's own builds say it; set, every");
        builder.AppendLine("                                build warns when it went deeper");
        builder.AppendLine("  worktrees.pathLimit           replaces the platform limit; set it only when");
        builder.AppendLine("                                every tool in the build handles long paths");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What counts for a variant is the longer of that key and the longest path the last build of the variant left, in whichever tree of the "
            + "repository on this machine went the deepest: each build that runs through records it. Before the first build, where the key is not set, it is "
            + $"a guess: for .NET from the names of the repository's projects and packages, for CMake {CMakeAdapter.MeasuredOfOneProject} characters. A leg that builds nothing needs none. A CMake build is counted as no less than "
            + $"{BuildAdapters.For("cmake").LongestRemoved} characters, whatever is set or was left: its first configure makes a path as long to check the compiler, and removes it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A refusal says what the path needs, what of it is the build's and where that number is from - declared, measured and in which tree, or a "
            + "guess - and, where a shorter reserve would let it fit, the longest one "
            + "that fits: set that one only where no build of yours makes a longer path below its build directory. Every refusal the budget "
            + "makes for a build says it so - a worktree's, a run's start, a copy a leg works in, a mutation worker - and init says it of "
            + "a repository whose own path leaves too little room. A run's start is asked only for the trees its workflow can make: its agents' worktrees, "
            + "and the copies and mutation workers its leg steps keep in the main checkout. A run under way whose builds went deeper since, so a later agent's worktree "
            + "or a leg's own copy no longer fits, does not fail there: it asks you (pathTooLong), naming the path, by how much it is too long and what puts it right, and goes on once you answer retry. "
            + "An agent's worktree borrows the main checkout's objects, and git on "
            + $"Windows follows such a store only up to {HostPlatform.WindowsMaxPath - 1} characters, and takes a git directory it is given only up to {HostPlatform.WindowsMaxPath - 40}, whatever pathLimit says: one that would be longer "
            + "refuses the run as it starts, or create-agent, naming it and how much shorter the repository's path must be.");
        builder.AppendLine();
        builder.AppendLine("A Ninja build leaves out of that warning the outputs ninja says no target of it");
        builder.AppendLine("produces any more, where any are there as the build ends. What a phase of a");
        builder.AppendLine("build of this tool leaves no rule making starts the build from clean, or has");
        builder.AppendLine("the object removed alone, so these are ones dead as the build began, which a");
        builder.AppendLine("configure run outside this tool leaves. A new worktree's build, starting from");
        builder.AppendLine("clean, never holds them. They are noted instead, where one is deeper than the");
        builder.AppendLine("reserve, naming 'ninja -t cleandead', which removes them; of them the harness");
        builder.AppendLine("removes nothing. Another generator, or a ninja before 1.10, is measured as");
        builder.AppendLine("before.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An orchestrator's agents' worktrees sit below the directory named for it, <worktrees.root>/<orchestrator>/<agent>, "
            + "made by create-agent with its records, never by create-worktree. list-worktree lists each as orchestrator/agent, "
            + "and delete-worktree takes that address; one a deletion takes away while it is listed - the engine deletes an agent "
            + "that only read once its work is over, beside the run's next steps - is not listed, never a failure of the listing. "
            + "A directory there that cannot be looked in, or whose links or record lead where nothing can tell, is said with its "
            + "name and why, nothing below it listed, and the rest is listed, by create-agent and list-orchestrator too. "
            + "An agent's worktree is a repository of its own, not one of git's linked "
            + "worktrees: it borrows this checkout's objects through its alternates and writes only its own, holds no ref but its "
            + "detached HEAD, and includes this checkout's configuration before its own keys, so git worktree list here does not "
            + "show it and nothing done in it reaches this checkout's refs or objects. Its own .git/config carries the mark naming "
            + "this main checkout and its address: a command run inside it finds this main checkout, one whose mark names a "
            + $"checkout that does not lend it its objects is refused ({HarnessExit.Refused}), and list-worktree --json says "
            + "\"kind\": \"repository\" of it and \"kind\": \"worktree\" of a linked one. The commit it stands on is kept alive here "
            + "under refs/harness/worktree-base/<address>, written before it is made, and the commit a move of its base goes to under "
            + "refs/harness/worktree-moving/<address> until the move ends; one removed by hand refuses every verb on the agent, "
            + "naming the git update-ref that writes it again. Inside this checkout it is made, and taken back where its making "
            + "fails, through the directories held from this checkout's root, never by their names: a link on the way to it, "
            + "which would lead it into this checkout's git directory or out of it, refuses the making "
            + $"({HarnessExit.Refused}), naming the link, nothing made; one made there after that look fails the making "
            + $"({HarnessExit.FileFailed}), naming it, followed neither by the making nor by its take-back. An agent a release before v0.6.19 made, "
            + "its worktree one of git's linked worktrees, is refused by name: take its work out of it with git, remove it by "
            + "'git worktree remove', then delete the agent's directory. The directory named for an orchestrator is never deleted as one while "
            + "worktrees are below it, or a directory holding a .git of its own that git records no worktree at - what a "
            + "removal left, or one somebody made there, a person's to look in and delete - "
            + $"--force or not ({HarnessExit.Refused}), nor any directory with no .git of its own while git "
            + $"cannot list its worktrees ({GitFailure.Exit}); a worktree's own submodules are never taken for worktrees. "
            + "A worktree git records at another place that holds none now - as after the checkout, or the worktrees in it, were "
            + "moved by hand, its .git file and git's record still naming where they were - is a worktree with its work in it, "
            + "never a directory to delete: list-worktree, delete-worktree, delete-orchestrator and every agent verb name "
            + "'git -C <main checkout> worktree repair <path>', which points the record and the .git file back at each other, and "
            + "list-orchestrator says of a live agent whose worktree git cannot open, or holds as another kind than its record "
            + "names, that it cannot be worked on and why, never that the agent stands live at it (\"worktreeProblem\" in --json). "
            + "A plain worktree cannot take an orchestrator's name. An agent's copies on hosts are kept under "
            + "orchestrator--agent, so two orchestrators' agents of one name keep theirs apart.");
        builder.AppendLine();
        builder.AppendLine("Worktrees always belong to the main checkout, so running create-worktree from");
        builder.AppendLine("inside a worktree adds a sibling rather than nesting one.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A build, a test, a step or an agent the harness starts in a worktree finds that worktree's repository or none: GIT_CEILING_DIRECTORIES tells git "
            + "to look no further than the worktrees root, and a GIT_DIR, GIT_INDEX_FILE or another variable of your shell that names a repository is not handed on, while the settings you "
            + "give git by GIT_CONFIG_COUNT are. A tool that has Node keep its compiled code, as TypeScript's and npm do, keeps none there: Node keeps it in "
            + "the machine's temporary folder by each file's path, and a worktree's paths never come back - set NODE_COMPILE_CACHE for the leg or the runner to have it kept in a folder of yours. "
            + $"A command typed in a worktree that lost its .git is refused ({HarnessExit.Refused}), wherever git lists the worktree, never run on the main checkout.");
        builder.AppendLine();
        builder.AppendLine("delete-worktree removes a worktree, everything under it, and git's record of it.");
        builder.AppendLine($"Without --force it checks first, and deletes nothing and exits {HarnessExit.Refused} when the");
        builder.AppendLine("worktree has uncommitted changes: a modified, staged or untracked file git does");
        builder.AppendLine("not ignore, a changed submodule, or an edit hidden by assume-unchanged or");
        builder.AppendLine("skip-worktree. It refuses too when commits on its HEAD are on no branch, tag,");
        builder.AppendLine("remote-tracking ref, newest stash or other worktree's HEAD; when a submodule");
        builder.AppendLine("repository deleted with it, checked out or not, holds a commit no");
        builder.AppendLine("remote-tracking ref or tag contains, or a stash; when it is locked; when git's");
        builder.AppendLine("record of it names another directory or none, as after moving it by hand; and");
        builder.AppendLine("when git does not see it as a worktree of this repository. The refusal names");
        builder.AppendLine("everything it found, on one line. A tag made inside a submodule counts as kept,");
        builder.AppendLine("and is lost with the submodule's repository. A checked-out submodule's own");
        builder.AppendLine("changes are asked of it only where its repository is among its superproject's");
        builder.AppendLine("modules, and so is that of each it is in: its own git runs its own");
        builder.AppendLine("configuration, which no other place is kept from an agent, so one whose");
        builder.AppendLine("repository is anywhere else - a .git of its own in the work tree - is named a");
        builder.AppendLine("change never looked into, and so is each below it. So is one whose repository");
        builder.AppendLine("is of another work tree, as that of a copy of a submodule's directory is: git");
        builder.AppendLine("tells the other's changes there, and none of the copy's. Where git cannot say");
        builder.AppendLine("which work tree it tells of there, the look is refused in git's own words. No git");
        builder.AppendLine("is run in one never looked into, nor handed a file of it: whatever writes the");
        builder.AppendLine("tree can put a pipe in the place of any, which git would wait on for ever.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An agent's repository of its own is weighed the same way, but for its commits: those made in it that no ref of "
            + "the main checkout's reaches refuse its deletion, since its own store, deleted with it, is the only place they "
            + "are - whatever its HEAD is: a commit HEAD went away from, by a checkout or a branch begun with no commit, is found "
            + "by the log of HEAD and counted too, unless a ref of the main checkout's reaches it, or the same change was committed there since they parted or stands in its work tree, and "
            + "told apart with how to see and keep it; one an amend, a reset or a rebase replaced is not - and the refusal "
            + "names fold-agent for its changes and a fetch into the main checkout for its commits - a "
            + "branch or a stash made in it would go with it. It has no lock and no record of git's. Once its checks pass, git "
            + "is asked once more what changed in it and what was committed in it, and a file changed or added since, beyond "
            + $"the changes being discarded, or a commit made since, refuses it ({HarnessExit.Refused}) with nothing removed; "
            + "then everything in it but its own .git directory is deleted, and that last, its read-only object files with "
            + "it. That it began is noted first, on the disk, in the account's isolation directory, so one cut off, by a loss of power too, is finished by the same delete-worktree or delete-agent "
            + "again, never forced and with nothing asked of git, which reads nothing of what is left; list-worktree passes such a tree over, saying so, and a command started in it is refused "
            + $"({HarnessExit.Refused}). Before that it waits for a git of the tool's in another command that is at work over the tree - one that wrote it, as a commit does, has it looked at once more - and, as it "
            + "deletes, for another program that has a file in it open, and says what it waits for; and then the records of "
            + "the commit it stood on, "
            + "refs/harness/worktree-base/<address> and refs/harness/worktree-moving/<address>, which are forgotten too "
            + "whenever its directory is already gone.");
        builder.AppendLine();
        builder.AppendLine("A link at its path is no worktree, wherever it leads, to another worktree too: it is");
        builder.AppendLine($"refused ({HarnessExit.Refused}), saying where it leads, and --force removes the link alone, never");
        builder.AppendLine("anything it leads to. A link at the directory of an orchestrator, which its agents'");
        builder.AppendLine($"worktrees are in, refuses each of theirs ({HarnessExit.Refused}), --force or not, and");
        builder.AppendLine("delete-orchestrator. No step of a run works in or reads an agent's worktree through");
        builder.AppendLine("such a link, or one at the tree's own name: a step whose own work is in it is refused");
        builder.AppendLine($"({HarnessExit.Refused}), naming the link, and a sync of the run's graph of its view, what an");
        builder.AppendLine("item changed, the graph served to a reason step and the class-closure check's sync");
        builder.AppendLine("again each say why it was not read and go on. Only the worktrees root itself may be a");
        builder.AppendLine("link. A file there is");
        builder.AppendLine("said for what it is and refused");
        builder.AppendLine($"({HarnessExit.Refused}), --force or not, with nothing written or removed.");
        builder.AppendLine();
        builder.AppendLine("Without --force, when the check cannot be finished, because git cannot answer, a");
        builder.AppendLine("record cannot be read or its directory found, or, on Windows, a directory in it");
        builder.AppendLine($"cannot be looked through for what holds it, nothing is deleted and it exits {GitFailure.Exit}.");
        builder.AppendLine("Ignored files outside a declared evidenceRoots directory are deleted unchecked,");
        builder.AppendLine("even ones no build makes again, such as .env, and so are ignored directories");
        builder.AppendLine("with everything in them, the history of a repository nested inside one and the");
        builder.AppendLine("records of every run started in the worktree included.");
        builder.AppendLine("A worktree whose evidenceRoots directory holds anything is refused;");
        builder.AppendLine("--delete-evidence waives that one check and nothing else, and so does");
        builder.AppendLine("--discard-uncommitted for uncommitted changes, which it deletes with the");
        builder.AppendLine("worktree, saying how many and naming a few. --force skips every check and");
        builder.AppendLine("overrides a lock; whatever the worktree held is lost.");
        builder.AppendLine();
        builder.AppendLine($"On Windows, without --force, a worktree something holds part of is refused ({HarnessExit.Refused})");
        builder.AppendLine("whole once every check has passed, with nothing removed, naming what is held: a");
        builder.AppendLine("directory that is a process's current directory, this command's own among them,");
        builder.AppendLine("a file open without sharing its deletion, or one a program is running from. The");
        builder.AppendLine("removal would stop there part way, with some of the worktree's files already gone.");
        builder.AppendLine("Close what holds it and run delete-worktree again, from outside the worktree where");
        builder.AppendLine("it is this command's own. A watcher on a directory, as an editor keeps, holds");
        builder.AppendLine("nothing; --force looks for nothing, and goes as far as it can.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A run at work in the worktree itself - a build, a test, a sync, or a sweep of it that has made no worker yet - keeps "
            + $"it too ({HarnessExit.Refused}), the run and the tree named, with nothing removed: once its checks have passed a "
            + "deletion takes the worktree's run lock, with everything kept in it, and holds it until the worktree has gone, so no "
            + "run of this machine's starts in it meanwhile, a leg working in a copy kept in it among them: each takes the "
            + "repository's run lock. A run whose own step deletes the worktree it runs in is refused naming itself. A lock "
            + "file the disk has no room to write does not keep it, since deleting a worktree is how a full disk is freed: who "
            + $"holds the worktree is read then - held, it is refused ({HarnessExit.Refused}); by nobody, it is deleted unheld, with "
            + "a warning saying so and why. The same holds where the disk has no room to record its hold of the worktree in the "
            + "record of the places of hosts' copies, or a sync's hold of a copy's place for a write into it: held by "
            + "nothing, the copies go, or the write is made, unheld, with a warning saying so and why. One that cannot be written for anything else, as one this user may not write, keeps it "
            + $"({HarnessExit.FileFailed}), with nothing removed, the take that failed said as its run lock that could not be taken; "
            + $"one that cannot be read keeps it alike ({HarnessExit.FileFailed}; {HarnessExit.Refused} for one that does not read as "
            + "the harness's), and so does an entry of it naming a tree whose way cannot be told, in that failure's own code, each "
            + "said as why whether a run is at work in it cannot be told - or, where a leg copy kept in it asks the lock first, "
            + "as why the copies kept in it could not be removed. --force deletes "
            + "it all the same, saying which run held it, why that could not be told, or why its run lock could not be taken. What letting the lock file go met beside a run that holds the worktree - a claim left at its place - is "
            + $"said after either answer, and a deletion done over that run then ends in that failure's code ({HarnessExit.FileFailed}); "
            + "one that ends otherwise, interrupted or at a place that could not be told, says it beside that end.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The copies kept in a worktree go before it, of its three families: the mutation workers its sweeps made "
            + $"('help mutations'), in {HarnessLayout.MutationsDirectoryName} - "
            + "and the copies of it its legs work in "
            + $"('help legs'), in {HarnessLayout.LegsDirectoryName} - never sent to any host, so only this machine holds "
            + "them - and the copies hosts keep that lie in it, where a host's repositoryPath names a directory of the worktree, "
            + "found by one walk of it that looks into no copy, nothing its slots' families claim - each slot's other entries "
            + "walked as the rest of it, so one kept in a slot is found too - no link and no mount - a volume mounted in it "
            + $"refuses the walk ({HarnessExit.FileFailed}), named as the mounted volume it is, before any copy goes - each, and what a removal of one "
            + "left aside, no work of the worktree's, so what lies under it, ignored by git or not, is never uncommitted work its checks would refuse to lose, nor, in an agent's "
            + "worktree, the agent's work its fold would take ('help orchestrators') - each removed as a host removes one, under "
            + "its own run lock and that of each leg copy kept in it, which a run another machine sent holds it by, the worktree itself "
            + "held by the deletion from before any of them is looked for until it has gone, in the record of the places of hosts' copies "
            + "and never in a copy: a run that took one since the checks, or a sync writing into one as the deletion comes to hold the "
            + $"worktree, keeps the worktree ({HarnessExit.Refused}) - a sync's write, or another removal, holding a place in it, --force "
            + "or not, with no copy in it removed, each left whole, whatever of them could not be looked for - "
            + "and where that record does not read, a copy found keeps the worktree, and --force goes past it with a sync writing there not ruled out - and once the deletion holds it, each write a sync makes anywhere in it - a copy the "
            + $"walk did not find among them - and each run's take of a copy's own lock there are refused ({HarnessExit.Refused}), naming "
            + "the deletion, as asking who holds such a copy names it - what a sync wrote before goes with the worktree. They are asked about before anything "
            + $"of it is removed or looked through: one a sweep still running holds - or a run holds a leg copy - keeps the "
            + $"worktree ({HarnessExit.Refused}), "
            + "and one that cannot be removed, or told for the harness's, keeps it in the code of what left it so "
            + $"({HarnessExit.FileFailed} for a file the system would not let go or give, or files it would not count, {HarnessExit.Refused} for a marker that does not "
            + "hold what the harness writes), and one whose lock, or a worker's claim, does not read, so whether a run or a sweep "
            + $"holds it cannot be told, in that refusal's code ({HarnessExit.Refused}) - {HarnessExit.FileFailed} where the disk would "
            + "not give it - never a wait, the copies gone before it still said; "
            + $"workers that cannot be looked for keep it in the code of what kept them from it ({HarnessExit.FileFailed} for a file "
            + "failure), with nothing removed, every line of what became of the copies said with it. "
            + "Where copies of more than one family keep it, the one said, and the code, are those of the kind of copy ranked first "
            + "('help verdicts'), among them the highest code, whichever family holds it - never the workers' because they are "
            + "asked first: one that cannot be removed for a file the system would not let go or give "
            + $"({HarnessExit.FileFailed}, file-failed) ranks before one held, and one held before one whose marker does not hold what "
            + "the harness writes. A family of them that cannot be looked for is weighed in that one ranking too, as what kept "
            + $"it comes to: a full disk ({HarnessExit.FileFailed}) before one held, and one held before a program's failure "
            + $"({HarnessExit.CommandFailed}), and a family the listing could not look in ({HarnessExit.FileFailed}) before a copy left "
            + $"for a refusal ({HarnessExit.Refused}, failed) - the message and the code say the one ranked first, and a caller "
            + "may wait only where a held one ranks first and nothing beside it keeps the worktree that waiting does not change, "
            + "as delete-agent weighs it too. "
            + "A run holds a leg copy however either spells it: "
            + "the run lock tells a tree on this machine by where it leads, every link followed, whichever way the run holding "
            + "it spelled it - a build before this one's included - so a run in a worktree kept on another disk through a "
            + $"linked worktrees root, or in a copy kept through a {HarnessLayout.LegsDirectoryName} that is a link, keeps it "
            + "from a deletion that reaches it the other way. A tree is told with no separator after it, on this machine and on a "
            + "host alike: '/home/pi/repo/' and '/home/pi/repo' are one tree, and a run holding one holds off a run asking for the "
            + "other. A sweep "
            + "that takes one meanwhile keeps the worktree as "
            + "well, and so does one whose removal then fails, the others gone by then, which is said. An interruption as they go "
            + $"says which went, and that nothing else of the worktree was removed ({HarnessExit.Cancelled}), and so does a path "
            + $"whose end cannot be told, met once one had gone, naming the place ({HarnessExit.Refused}). --force deletes the "
            + "worktree with every copy in it, one held or one that could not be removed among them - save where a sync's write or "
            + "another removal holds a place in it, which keeps it forced too - saying which went with "
            + "it. A worktree whose own removal then fails, or is stopped, says which copies went before it. In a host's copy "
            + "the workers are asked about first as well, and a copy kept once some had gone says which went.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Once every check has passed, the removal of one of git's linked worktrees is the harness's own, every step of "
            + "it reversible until the worktree's files are gone: git is asked once more what changed in it and whether it "
            + "is locked, and a file changed or added since the checks, beyond the changes being discarded - told by its "
            + "path, as git's status gives it - or a lock, refuses it "
            + $"({HarnessExit.Refused}) with nothing removed; then everything in it but its .git file is deleted, by a deletion "
            + "that reaches any path, however long, and only then is git asked to clear its record of it, the .git file "
            + "going with the directory. A removal that stops before git clears that record - a file another program "
            + $"holds ({HarnessExit.FileFailed}), or an interruption ({HarnessExit.Cancelled}) - leaves a worktree git still "
            + "knows, its .git file and git's record of it there, and says so, naming 'git -C <path> checkout -- .', which "
            + "puts back the files its index holds, and, where it holds submodules, 'git -C <path> submodule update --init "
            + "--recursive', which puts back theirs, the directory junctions it had removed, which nothing puts back, and "
            + "the delete-worktree --force that finishes it. --force has git remove the worktree, and deletes whatever git left. "
            + "On Windows, each directory junction in the worktree is removed first, as a link, never what it leads to: "
            + "git leaves every junction, and the directories above it, while reporting the worktree removed. One that "
            + $"cannot be removed stops the deletion before any file of it goes ({HarnessExit.FileFailed}), and a volume mounted "
            + "on a directory is never unmounted. On Linux and macOS a volume mounted on a directory in it - on Linux a bind "
            + "mount of a directory among them - is never gone into: the deletion stops there "
            + $"({HarnessExit.FileFailed}), what went before it gone, still a worktree. Every git command the harness runs on "
            + "Windows reaches a path past 260 characters as any other (core.longpaths). A directory under the root with no "
            + ".git and no record of git's - "
            + $"what a removal that stopped part way leaves - is refused ({HarnessExit.Refused}), naming --force; git "
            + "worktree repair is named only while git still records a worktree there - at that path, or, after the checkout was "
            + "moved by hand, at another place that holds none now.");
        builder.AppendLine();
        builder.AppendLine("Once every check has passed, the deletion is past its point of no return: an");
        builder.AppendLine("interruption from then on is said, and the deletion goes on to its end, told every");
        builder.AppendLine($"{ReportText.Limit(Waiting.Waits.SaidEvery)} while it lasts, git never stopped part way. A second interruption, the hard");
        builder.AppendLine("stop, ends it at once and can leave it partly done, on any platform; running");
        builder.AppendLine("delete-worktree again with --force finishes it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The worktree of an orchestrator's live agent - one whose record says it is live and names that worktree - is "
            + $"refused ({HarnessExit.Refused}), naming the delete-agent that deletes it with the agent, its evidence and "
            + "transcripts kept; one whose record cannot be read is refused too, since whether the agent is live cannot be "
            + "told. --force deletes the worktree anyway, leaving the agent's record naming a worktree that is gone. A closed "
            + "or deleted agent's worktree is deleted as any other.");
        builder.AppendLine();
        builder.AppendLine("A worktree synced to a host has a copy there of its own, beside the main checkout's,");
        builder.AppendLine("and deleting the worktree asks each host that holds one to remove it, where the");
        builder.AppendLine("harness made it: a copy it took over with --adopt, or a directory with no mark of");
        builder.AppendLine("the harness's that holds something, is left where it is, and said to be; one with no");
        builder.AppendLine("mark that holds nothing at all goes, and one with none that cannot be looked in stays");
        builder.AppendLine($"recorded ({HarnessExit.FileFailed}), as whether it holds anything cannot be told. A copy is removed under the lock");
        builder.AppendLine("a leg this machine runs there takes, taken with everything kept inside the copy, so");
        builder.AppendLine("a sweep this machine runs there keeps it as a run does, none starts there while it");
        builder.AppendLine("goes, and its marker goes last, so a removal that stops part way leaves the rest");
        builder.AppendLine("still the harness's to remove. A run the host still keeps going there once the command");
        builder.AppendLine("that sent it has ended holds the copy in the copy's own lock: the host asks that lock,");
        builder.AppendLine("and that of each leg copy kept in the copy, before any of it goes, and a run holding");
        builder.AppendLine($"one keeps the copy ({HarnessExit.Refused}), named; it asks them again as the copy itself goes, which it moves");
        builder.AppendLine("aside under them first, so none starts in a copy that is going, and what a removal that");
        builder.AppendLine("stopped left aside goes with the next. A directory of yours where the copy would be moved");
        builder.AppendLine($"refuses the removal ({HarnessExit.Refused}) before anything goes, its mutation workers included, named with");
        builder.AppendLine("what to do with it. A volume mounted on a directory in a copy, the ones");
        builder.AppendLine("on the way to its marker among them, or on the slot a tree keeps its mutation workers");
        builder.AppendLine($"in, is never gone into: the removal stops there ({HarnessExit.FileFailed}), naming it as the mounted");
        builder.AppendLine("volume it is, nothing on the volume removed, its workers included. A host is reached");
        builder.AppendLine("through the worktree's own configuration, read before it goes, or else through the one");
        builder.AppendLine("the command runs in; one neither declares is not asked, and its copy is forgotten, and");
        builder.AppendLine("named.");
        builder.AppendLine("A copy that cannot be removed now stays recorded, and the worktree is deleted all the");
        builder.AppendLine("same, but the command fails, naming each, in the code of the copy that keeps it, by the");
        builder.AppendLine("one rule of every removal that leaves copies, as among the copies kept in a worktree:");
        builder.AppendLine("of the kind its verdict ranks first ('help verdicts'), the highest code among them - a");
        builder.AppendLine($"copy left {HarnessExit.FileFailed} beside one left {HarnessExit.CommandFailed} ends it {HarnessExit.FileFailed}, one held beside an unreachable host {HarnessExit.Refused} -");
        builder.AppendLine($"{HarnessExit.Refused} where a run or a sweep holds one or it was refused, one whose marker cannot be");
        builder.AppendLine("read said and weighed by the removal as its dry run finds it, a host answering why,");
        builder.AppendLine("before any worker kept in it goes, so its workers stay with it,");
        builder.AppendLine($"{HarnessExit.HostUnavailable} where its host cannot");
        builder.AppendLine($"be reached, {HarnessExit.FileFailed} where the copy, or a worker kept in it, could not be removed whole");
        builder.AppendLine("there or told for a file the system would not give, or it could not be looked at - never");
        builder.AppendLine("taken for a copy that is gone, and forgotten - or its workers could not be looked");
        builder.AppendLine($"for; a worker that could not be told otherwise in the code of what left it so ({HarnessExit.Refused}");
        builder.AppendLine($"for a marker that does not hold what the harness writes); {HarnessExit.Incomplete} where a stop on its host left");
        builder.AppendLine("a copy, or the removal of the workers kept in one, part way - a deletion stopped part");
        builder.AppendLine($"way, never its own code - or {HarnessExit.Cancelled} when the command itself is interrupted. Running");
        builder.AppendLine("delete-worktree again removes what it left. For a name whose worktree is gone, it");
        builder.AppendLine("removes what any worktree of that name left, and never the copies of one that still");
        builder.AppendLine("exists, or of one that cannot be looked at here, which stay recorded and are said,");
        builder.AppendLine($"refused ({HarnessExit.Refused}). The copies a gone worktree left are removed alone, told by their");
        builder.AppendLine($"tree, never by the name, by clean {CleanService.GoneCopiesOption} ('help space').");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{WorktreeService.ListCommand} lists each worktree with the copies this machine records hosts keeping of it, and the "
            + "copies left by worktrees that are gone - removed by hand, or by another tool - with the "
            + $"clean {CleanService.GoneCopiesOption} that removes them by their tree, never a {WorktreeService.DeleteCommand} of "
            + "their name, which a worktree here may bear now: where one does, a live agent's among them, the line says so, "
            + "and that deleting it would take them too. With --hosts it also asks each declared host which worktree "
            + "copies it keeps beside its repositoryPath, and how large each is - or why that could not be measured, its "
            + "'bytes' null and why as 'unmeasured' in --json, the others still weighed - and sets them against that record: "
            + "a copy of a worktree here, one left by a worktree that is gone, one the record does not hold - made "
            + "from another checkout or machine, or forgotten here, which nothing here reaches, said with the tree its "
            + "marker says it was made from and whether that tree is on this machine, looked for as a recorded copy's is, "
            + "by its place on Windows where its marker records one beside WSL's spelling - and one recorded that is not "
            + "there: a gone tree's, which the clean forgets, or a tree's here, whose next sync makes it again. One a removal "
            + "stopped part way in is listed with the size of what that left aside, and one nothing marks as the harness's that "
            + "holds nothing at all is listed too: the clean removes either, as the list says. Each "
            + "recorded copy is looked for where it was kept, as its removal acts on it: one kept beside an earlier "
            + "repositoryPath, before the host's item or config.json named another, is asked about there, and listed "
            + "beside it. A tree that cannot be looked at here - a path spelt for another system, a drive or a share that "
            + "is not mounted, a directory this user may not look in - is never listed as gone: it is said with why, and "
            + "nothing here removes or forgets its copies. A host that cannot be asked is named, and the command fails with the "
            + $"highest code among them, {HarnessExit.HostUnavailable} where a host cannot be reached. --json prints the "
            + $"listing as one JSON document. {StoppedDocument}");

        return builder.ToString();
    }
}
