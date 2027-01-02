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
    /// <summary>What to do about each verdict that has a remedy worth saying, in the order help lists them, one line apiece.</summary>
    private static readonly (LegVerdict[] Verdicts, string[] Remedy)[] Remedies =
    [
        ([LegVerdict.Violated], ["Fix the arm's declaration, or the code it guards"]),
        ([LegVerdict.Survived], ["Strengthen the test that should have failed"]),
        (
            [LegVerdict.InputsMoved, LegVerdict.Unmeasured],
            [
                "Let the tree settle, then run again; where its",
                "inputs could not be watched, free or raise what",
                "the machine's reason names, or restore the tree",
            ]),
        ([LegVerdict.Contended], ["Wait for the other run"]),
        ([LegVerdict.Unwitnessed], ["Find out what actually ran"]),
        ([LegVerdict.LogHeld], ["Find out which run still owns the logs"]),
        (
            [LegVerdict.NotAdmitted],
            [
                "Wait for the heavy legs it names, free memory",
                "or room on the filesystem it names, or raise the",
                "machine's limits ('help admission')",
            ]),
        (
            [LegVerdict.Unattributed],
            [
                "Contain the crash or hang in the case, or make",
                "the runner write its report",
            ]),
        ([LegVerdict.FileFailed], ["Free or allow what its line names, then run again"]),
        ([LegVerdict.Stopped], ["Find out what stopped its work, then run again"]),
        ([LegVerdict.SkippedUnavailable], ["Make what its line names available, then run again"]),
        ([LegVerdict.SkippedToolMissing], ["Install or update the tool its line names,", "then run again"]),
    ];

    private static string RenderVerdicts()
    {
        var builder = new StringBuilder();

        builder.AppendLine("What each leg verdict means");
        builder.AppendLine();
        builder.AppendLine("Every declared leg reaches exactly one. A leg that reaches none is a defect in");
        builder.AppendLine("the harness and fails the run, rather than vanishing from the report.");
        builder.AppendLine();

        foreach (var info in Verdicts.All)
        {
            builder.AppendLine(
                $"  {info.Display,-22} {(info.IsFailure ? "counts as failure" : "not a failure"),-18} exit {info.ExitCode}");
        }

        builder.AppendLine();
        builder.AppendLine("A run where nothing failed but some leg reached no verdict, or left a set-up it brought up");
        builder.AppendLine($"running ('help setups'), exits {HarnessExit.Incomplete}, not 0, and names the legs that did not report. A leg whose");
        builder.AppendLine("work lost its ssh host, and lost it again on every try made after it -");
        builder.AppendLine($"{HostOutages.Chained(LedgerReport.FormatDuration)} - is");
        builder.AppendLine("skipped-unavailable, every try said ('help legs'). A leg that never ran proves nothing about the");
        builder.AppendLine("code, and nor does a build something stopped from outside before it finished, so");
        builder.AppendLine("counting either among the legs that passed reports evidence nobody gathered. A");
        builder.AppendLine("CMake build under ninja that fails with ninja saying nothing of why - which it says");
        builder.AppendLine("whenever it ends a build itself - or saying it was interrupted is stopped, not");
        builder.AppendLine("failed: run again, it finishes, where a failed one fails again. Read under the name");
        builder.AppendLine("it says it under, which for samurai, run by CMake for ninja where it is installed,");
        builder.AppendLine("is its file's. A build the harness stopped for hanging stays failed, saying it hung,");
        builder.AppendLine("and so does one its compiler or its build tool failed by crashing. Under any other");
        builder.AppendLine("build tool, one whose exit code says it was killed is stopped, and so is one of");
        builder.AppendLine("dotnet's that ended, once MSBuild had begun, saying neither an error nor that it");
        builder.AppendLine("had. A");
        builder.AppendLine("heavy leg's build stopped for leaving less room than its machine's minFreeGiB is");
        builder.AppendLine("stopped too ('help admission'). A leg whose clean a refusal of the run, or an");
        builder.AppendLine("interruption, ended once something of it had gone is stopped, its line saying what");
        builder.AppendLine("went ('help space').");
        builder.AppendLine("A run killed, or stopped with its machine, before it finished says nothing more:");
        builder.AppendLine("the next build, test, run or check-mutations in its tree on that machine to own its");
        builder.AppendLine("run directory says it was abandoned - its run id, process and start, and where its");
        builder.AppendLine("records are - and releases its claim on them.");
        builder.AppendLine("A configuration that does not load, met by a leg's work, ends the run as it ends any");
        builder.AppendLine($"command, {HarnessExit.ConfigInvalid}, in its own words, and a place made for the run that was removed as it");
        builder.AppendLine($"worked ends it {HarnessExit.Refused}: the same fact for every leg, so no leg is poisoned for it, nor said once");
        builder.AppendLine("per leg; legs that end the run for different causes have each cause said, and a");
        builder.AppendLine("host's one cause for several of its legs is said once, its legs named together;");
        builder.AppendLine($"each other leg's line is kept, and the run exits {HarnessExit.InternalError} where another leg's line is");
        builder.AppendLine("poisoned and nothing stopped the run, the refusal said beside it. A full disk, a denied path or a closed pipe the");
        builder.AppendLine($"harness met as a leg's work ran is the failure of a file a command it ended exits {HarnessExit.FileFailed}");
        builder.AppendLine($"for: the leg is file-failed, in the failure's own words, and a run it decides exits {HarnessExit.FileFailed} -");
        builder.AppendLine("never failed, which is the wrapped command's, nor poisoned. So is the harness's own memory running out,");
        builder.AppendLine("said with how much the process held: a program it ran that ran out of memory failed.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A run is stopped with Ctrl+C where it was typed, and from another terminal with '{RunStopService.CommandName} <run id>' typed in "
            + $"the tree that ran it: its dispatcher looks for the stop every {StopCadence.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s "
            + $"and stops as an interrupt stops it - each leg stopped where it stands, its ledger written with what was reached, exit {HarnessExit.Cancelled} "
            + $"- and {RunStopService.CommandName} waits for it while it lives, said every five minutes, saying "
            + $"the run stopped only where its dispatcher took the stop: one that ended on its own first is nothing it stopped ({HarnessExit.Refused}), and one whose record of that cannot be read is said not known ({HarnessExit.FileFailed}). "
            + "Each leg it left with no line is then said with how far it had come - how long its tests ran, how many had ended, which were "
            + "red by then, and its log - by the run itself, by " + RunStopService.CommandName + " and as legsLeft in --json: what its runner does not say is untold, "
            + "never 0, and none of it is a verdict, so no leg is passed by it. A host that ran such a leg is asked once its run there has ended, and the log of "
            + "what it was in is brought back into this run's records before it gives them up: one try, never of a host that was lost, and a second Ctrl+C ends it. "
            + $"What a kill or --now left on a host, or a workflow's step that was stopped, which waits for no host, '{RunStateService.CommandName} <run id> --hosts' reads there. "
            + "--now ends the dispatcher's process where it stands, with all it started, and its ledger is never written. A second Ctrl+C is the "
            + "hard stop: the dispatcher ends where it stands, as a kill ends it, and its ledger is never written. On Windows every phase "
            + "a leg runs on its own machine, its keepAwake command, and the ssh or wsl.exe that carries a leg to a host, is bound to its "
            + "dispatcher - a set-up's up command apart - and ends with it "
            + "however it ends, a kill among them; after a kill Windows ends the leg's programs in an order of its own, and one that was just starting may show a window with 0xC0000142, which says nothing of the program. "
            + $"On Linux and macOS a kill of the dispatcher alone does not reach its legs, and "
            + $"{RunStopService.CommandName} --now does. A leg's run on an ssh host is held there apart from its connection ('help legs'): "
            + $"Ctrl+C and {RunStopService.CommandName} reach it at once - and while its leg waits to try its lost host again, end "
            + "that wait at once, the run left held there - while --now, a second Ctrl+C or a kill leave it running there until "
            + "its hold ends, or this machine's next run there of that leg in that copy, or one into the same room, stops it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"What a run is doing, or what it came to, is read with '{RunStateService.CommandName} <run id>' typed in the tree that ran it, while it "
            + "runs and after, however it ended: each leg's state and verdict, its tests passed, failed, skipped and in all, those running now and for "
            + "how long, and each running or failed phase with the last line it printed and its log. What nothing tells - a runner that prints no line "
            + "as a test starts, a leg a host ran - is said untold, with why, and never 0. '--legs' tells of those legs alone. '--raw run' answers the "
            + "run's own record as written, '--raw log --phase <leg>/<phase>' a phase's log, '--raw affected' the tests each leg chose for the changes it was given ('help affected'), each with where to read on from ('--from'), so a log is "
            + "followed without reading a line twice. A control character a log holds is shown as its escape, never handed to the terminal, wherever the "
            + "output goes; '--json' holds it as it is. '--hosts' asks each host that ran a leg of its own run of it, and tells what it keeps there; "
            + $"one that does not answer leaves the rest told, exit {HarnessExit.HostUnavailable}, and one that answers why it tells nothing leaves it told in its own words and code. It changes nothing and exits 0 whatever the run came to; {HarnessExit.Refused} where there is no such run here.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "How many tests passed is told while they run where the runner prints each as it ends, and the tool adds nothing to a configured "
            + "command to make it: dotnet test does with --logger \"console;verbosity=normal\" under VSTest, and with --output detailed under "
            + "Microsoft's testing platform; go test does with -v, which names the tests running now as well; ctest, cargo test, dart test and "
            + "a GoogleTest program do unless told to be quiet or brief; jest and vitest count theirs once every file has run. Once the phase has "
            + "ended, its counts are its results files' where it writes any, and else its summary's; how many failed, and how many there are, is "
            + "untold where its program died, or was stopped, inside a test its runner does not name as it starts, and no count is told from a log in which "
            + "a test printed a run of the runner's own.");
        builder.AppendLine();
        builder.AppendLine("check-mutations judges each arm of a repository's mutation registry, and a leg's");
        builder.AppendLine("verdict there is the worst of its own and its arms': violated where an arm's");
        builder.AppendLine("declaration did not hold, survived where its mutation built and ran and no case");
        builder.AppendLine("failed, and unattributed where its run failed and nothing ties that to a case. An");
        builder.AppendLine("arm not driven to a verdict - its sweep stopped, or ended by a refusal of the run,");
        builder.AppendLine("while it was driven or before; its own build, or its paired control's, stopped from");
        builder.AppendLine("outside; no worker left to run it; or the unmutated run of its test binary not");
        builder.AppendLine("passing - is stopped, saying why ('help mutations').");
        builder.AppendLine();
        builder.AppendLine("When several apply the more fundamental one is reported, in the order above.");
        builder.AppendLine("A leg whose inputs moved is not reported as failed even when its tests failed,");
        builder.AppendLine("because what failed was a tree that never existed.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg on a copy of its tree - a host's, or one of its own in the tree's .legs - is inputs-moved with nothing of it "
            + "run where the copy cannot be the tree the run read: a file written, appearing or going while the tree was read, "
            + "named; a file to carry changed after it was read; another command synced the copy again between this run's sync "
            + "and the leg taking it, naming that run, or by then the copy is not there, is part made, or holds no copy this "
            + "tool finished; or, under --use-staged, the copy is part made, is not there, or holds no copy this tool made. Each "
            + "leg on a copy says which tree it tested with its verdict - 'tree read at <commit>', with the uncommitted changes "
            + "the reading carried, or under --use-staged 'tree staged at <commit> by run <id>' as the copy records it - and "
            + "--json's 'tree' holds its path, the tree it is a copy of, and the commit, the count and the run. A leg that "
            + "worked in its tree itself and is inputs-moved names the remedy after its detail, where its command could have run "
            + "it on a copy: the leg's localCopy, defaults.localCopy, or --local-copy ('help legs'). A leg another machine sent "
            + "here, or one typed in a copy a sync made, is named none: it works in a copy already, and never in one of its own.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Where a file of the tree, or of the copy, is there and could not be read as the copy was to be made - another "
            + "program holds it, this account may not read it, the system ended the call - a leg on that copy is unmeasured with "
            + "nothing of it run, its line naming the file, why, and what to wait for: nothing says the tree moved, so run again "
            + "once it can be read. So too where the copy could not be written, here or at a host - its root, its marker, a piece "
            + "of its history, a file, a piece of one, one put in place from its pieces, or the removal of a file, an emptied "
            + "directory, a file's pieces or an earlier pack - for another program's hold on what is there, a full disk or the "
            + "system's refusal: its line names the file, the copy and why, so run again once it can be written. A copy that "
            + "could not be made for any other cause - git could not answer in the tree or failed on the copy (making it a repository, taking its history, its index), "
            + "a link the copy holds on the way to a "
            + "file or at its .git, or one at or on the way to the tree's configuration, a file on the way to the copy's root, "
            + "anything put at a directory's name in the copy since a rename of it held it, "
            + "a .git file keeping the copy's history outside it, a .git directory whose commondir leads elsewhere, that holds a link or whose configuration names another work tree, "
            + "something the sync does not manage in the copy, of "
            + "the other kind where the tree has a file "
            + $"or a directory, the copy does not hold what was read - is refused ({HarnessExit.Refused}), naming what was in "
            + "the way: a refusal of the run, nothing of its legs run, as running again meets it again - never a leg's "
            + "failure, which is a wrapped command's alone. What the copy's own files hold of the other kind there, the sync "
            + "removes before it writes, as it does a directory there that holds nothing at all. A tree that spells one place - "
            + "a directory, a file, a link - two ways the copy's file system finds as one - in case alone where it finds names in "
            + "any case, or in more than case where it takes the two names for one, as macOS does the two Unicode forms of a name - is refused so too, "
            + "naming both spellings: before anything is written there, by the one gate every copy's writes pass, or after "
            + "them, by the guard that reads the copy back, where its file system came to find the two as one only by then.");
        builder.AppendLine();

        // The words such a leg's line opens with, read from where the line is made.
        AppendWrapped(
            builder,
            "A leg whose inputs cannot be watched - the machine refusing the watch as its work was to begin - is unmeasured "
            + $"with no phase of it run: '{InputsUnwatchedException.Opening.TrimEnd()}' and the machine's reason. Run first and "
            + "called unmeasured after, the whole of the work was spent to learn what was known before it began. A watch that "
            + "started and was lost while the work ran still leaves it unmeasured, as the work ends, and so does an input, or a "
            + "directory above one, touched while the watch dropped events or - on macOS - told nothing of it, and standing as it "
            + "did since: what the work read meanwhile cannot be told, so run again. On Linux the machine's "
            + "reason can be this user's inotify instances all taken (fs.inotify.max_user_instances) - a process of this tool "
            + "holds one, however many legs it runs - or its inotify watches run out (fs.inotify.max_user_watches), one for each "
            + "directory the work watches - those its inputs lie in and those above them; each is said with the limit and the "
            + "processes /proc shows holding it, the most "
            + "first. The leg does not wait for either: what holds them is another program, whose end nothing here can read. "
            + "Its remedy is the machine's, not the tree's: free or raise what the reason names - end a program holding this "
            + "user's inotify instances or watches, or raise the limit - or put back the tree the watch was to be put on, then "
            + "run again.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg whose phase's program writes what can be read no more as it runs - the system failed, denied or ended a read "
            + "of its output - is unmeasured: the program is stopped there, never waited for on a pipe nobody reads, and what it "
            + "wrote is no result; its line names the program and why, so run again.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg stopped because git did not answer what the harness asked it for itself, or because the system had no room to "
            + "start a program - no process, memory or open file left - is unmeasured too, never failed: neither says anything of "
            + "the work. A step of a run stopped so before its legs, one that only reads, or one that writes before it begins to, is run again after 10, 30 and 60 s, "
            + "saying why, and no agent is asked to mend it; once a leg told what it reached, that stands. A shard with no room to start is unmeasured "
            + "itself, and a red shard beside it is the leg's still. A git this tool would not run in a place an agent may write is no such "
            + "silence: it is refused each time, so the leg is file-failed and the step ends at its first attempt, exit 16, in the refusal's words - "
            + "save where only the work of another dssharness that still runs is in the way: the refusal names its run or command, its process and since when, and "
            + "a step of a run waits for it (the question launchElsewhere) and goes on by itself once it has ended; answer fail to have the step fail instead.");
        builder.AppendLine();
        builder.AppendLine("A run's closing line names its verdict with the count of legs that reached it, and");
        builder.AppendLine("then the rest, worst first - 'poisoned: 2 of 8 leg(s); 3 failed, 3 passed' - never");
        builder.AppendLine("the verdict beside the total, which reads as every leg having it.");
        builder.AppendLine();
        builder.AppendLine("A tool contention.sharedResourceTools lists, found running beside a leg, is a");
        builder.AppendLine("warning: one line per tool and per whose it was, with a count and the range of");
        builder.AppendLine("process ids. A process working in another declared leg's build directory is named");
        builder.AppendLine("as that leg's - two legs on one host share its load, which is maxParallelLegs at");
        builder.AppendLine("work, and yours to decide about - and one working in a build directory of another");
        builder.AppendLine("tree of the repository on that machine, a worktree's, an agent's or the main");
        builder.AppendLine("checkout's, or a copy one of them keeps in its .legs, as that tree's leg's:");
        builder.AppendLine("'worktree o1/xa's leg 'linux-debug'', or 'worktree o1/xa's leg copy's leg");
        builder.AppendLine("'linux-debug''. Only what no tree there accounts for is nobody's known, and where not");
        builder.AppendLine("every other tree could be listed the line says so. contention.sharedState says what");
        builder.AppendLine("each tool shares, in the words the warning uses:");
        builder.AppendLine();
        builder.AppendLine("  \"sharedState\": { \"ccache\": \"the per-user compiler cache\" }");
        builder.AppendLine();
        builder.AppendLine("Remedies");

        // Each verdict's name and exit code read from the verdict table, as the list above them is, so neither can
        // drift from what a run reports.
        foreach (var (verdicts, remedy) in Remedies)
        {
            var code = verdicts.Select(Verdicts.ExitCodeFor).Distinct().Single();
            var names = string.Join(", ", verdicts.Select(Verdicts.Display));

            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{code,3}  {names,-27}{remedy[0]}"));

            foreach (var more in remedy.Skip(1))
            {
                builder.AppendLine(new string(' ', 32) + more);
            }
        }

        return builder.ToString();
    }
}
