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

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The verdicts topic says what becomes of a build stopped from outside, which is stopped rather than failed - but for
    /// one the harness stopped for hanging, or that crashed - and of a run killed before it finished, which
    /// reaches no verdict and says nothing itself: the next run in its tree on that machine says it was abandoned, and
    /// releases it. Each verdict a leg reaches without one of its own shows the code its run exits
    /// with, and its remedy.
    /// </summary>
    [Fact]
    public async Task VerdictsTopic_SaysAKilledRunIsReportedAbandoned_ByTheNextRun()
    {
        var result = HelpText.Of("verdicts");

        Assert.Contains(
            "A leg that never ran proves nothing about the code, and nor does a build something stopped from outside before it "
            + "finished, so counting either among the legs that passed reports evidence nobody gathered. A CMake build under "
            + "ninja that fails with ninja saying nothing of why - which it says whenever it ends a build itself - or saying it "
            + "was interrupted is stopped, not failed: run again, it finishes, where a failed one fails again. Read under the "
            + "name it says it under, which for samurai, run by CMake for ninja where it is installed, is its file's. A build "
            + "the harness stopped for hanging stays failed, saying it hung, and so does one its compiler or its build tool failed by "
            + "crashing. Under any other build tool, one whose exit code says it was killed is stopped, and so is one of dotnet's "
            + "that ended, once MSBuild had begun, saying neither an error nor that it had.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains($" {HarnessExit.Incomplete}  stopped                    Find out what stopped its work, then run again", result.StandardOutput, StringComparison.Ordinal);

        // Each verdict a leg reaches without one of its own shows the code its run exits with, and a remedy.
        Assert.All(
            ["stopped", "skipped-unavailable", "skipped-tool-missing"],
            verdict => Assert.Contains($"  {verdict,-22} not a failure      exit {HarnessExit.Incomplete}", result.StandardOutput, StringComparison.Ordinal));
        Assert.Contains($" {HarnessExit.Incomplete}  skipped-unavailable        Make what its line names available, then run again", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($" {HarnessExit.Incomplete}  skipped-tool-missing       Install or update the tool its line names,", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            "A run killed, or stopped with its machine, before it finished says nothing more: the next build, test, run or "
            + "check-mutations in its tree on that machine to own its run directory says it was abandoned - its run id, process "
            + "and start, and where its records are - and releases its claim on them.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verdicts topic says how a run is stopped from another terminal from the code's own names and bounds: how often
    /// its dispatcher looks for the stop, how long stop-run waits, the codes it ends with, and what a run's legs are bound to
    /// on Windows.
    /// </summary>
    [Fact]
    public void VerdictsTopic_SaysHowStopRunStopsARun_FromItsOwnBounds()
    {
        var prose = Prose.Words(HelpText.Of("verdicts").StandardOutput);

        Assert.Contains(
            $"A run is stopped with Ctrl+C where it was typed, and from another terminal with '{RunStopService.CommandName} <run id>' typed in the "
                + $"tree that ran it: its dispatcher looks for the stop every {StopCadence.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s "
                + $"and stops as an interrupt stops it - each leg stopped where it stands, its ledger written with what was reached, exit {HarnessExit.Cancelled} "
                + $"- and {RunStopService.CommandName} waits for it while it lives, said every five minutes, saying "
                + $"the run stopped only where its dispatcher took the stop: one that ended on its own first is nothing it stopped ({HarnessExit.Refused}), and one whose record of that cannot be read is said not known ({HarnessExit.FileFailed}). "
                + "Each leg it left with no line is then said with how far it had come - how long its tests ran, how many had ended, which were red by then, and its log - "
                + $"by the run itself, by {RunStopService.CommandName} and as legsLeft in --json: what its runner does not say is untold, never 0, and none of it is a verdict, so no leg is passed by it. "
                + "A host that ran such a leg is asked once its run there has ended, and the log of what it was in is brought back into this run's records before it gives them up: "
                + $"one try, never of a host that was lost, and a second Ctrl+C ends it. What a kill or --now left on a host, or a workflow's step that was stopped, which waits for no host, '{RunStateService.CommandName} <run id> --hosts' reads there. "
                + "--now ends the dispatcher's process where it stands, with all it started, and its ledger is never written. A second Ctrl+C is the "
                + "hard stop: the dispatcher ends where it stands, as a kill ends it, and its ledger is never written. On Windows every phase a "
                + "leg runs on its own machine, its keepAwake command, and the ssh or wsl.exe that carries a leg to a host, is bound to its dispatcher - "
                + "a set-up's up command apart - and ends with it however "
                + "it ends, a kill among them; after a kill Windows ends the leg's programs in an order of its own, and one that was just starting may show a window with "
                + "0xC0000142, which says nothing of the program. "
                + $"On Linux and macOS a kill of the dispatcher alone does not reach its legs, and {RunStopService.CommandName} "
                + "--now does.",
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verdicts topic says what makes each runner print a test as it ends, which its counts are read from while it runs;
    /// and the help of the commands that stop a run and list orchestrators names the one that reads its state.
    /// </summary>
    [Fact]
    public async Task HowARunIsRead_IsSaidWhereItIsLookedFor()
    {
        var verdicts = Prose.Words(HelpText.Of("verdicts").StandardOutput);

        Assert.Contains("dotnet test does with --logger \"console;verbosity=normal\" under VSTest, and with --output detailed under Microsoft's testing platform; go test does with -v", verdicts, StringComparison.Ordinal);

        foreach (var (command, reads) in new[] { ("stop-run", "read-run-state"), ("list-orchestrator", "read-orchestrator-state") })
        {
            var help = await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken);

            Assert.Contains($"is read with '{reads}'.", Prose.Words(help.StandardOutput), StringComparison.Ordinal);
        }
    }

    /// <summary>The verdicts topic says how a run's state is read, from the command's own name and its codes.</summary>
    [Fact]
    public void VerdictsTopic_SaysHowARunsStateIsRead()
        => Assert.Contains(
            $"What a run is doing, or what it came to, is read with '{RunStateService.CommandName} <run id>' typed in the tree that ran it, while it runs and "
                + "after, however it ended: each leg's state and verdict, its tests passed, failed, skipped and in all, those running now and for how long",
            Prose.Words(HelpText.Of("verdicts").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The verdicts topic names the three verdicts only a mutation arm reaches, each with the code its run exits with and
    /// its remedy, and says an arm that was due and never driven is stopped, saying why, rather than any of them.
    /// </summary>
    [Fact]
    public async Task VerdictsTopic_NamesWhatAMutationArmReaches_WithItsCodeAndRemedy()
    {
        var result = HelpText.Of("verdicts");

        Assert.Contains($"{LegExit.Violated,3}  violated                   Fix the arm's declaration, or the code it guards", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"{LegExit.Survived,3}  survived                   Strengthen the test that should have failed", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"{LegExit.Unattributed,3}  unattributed               Contain the crash or hang in the case, or make", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(new string(' ', 32) + "the runner write its report", result.StandardOutput, StringComparison.Ordinal);
        Assert.All(
            ["violated", "survived", "unattributed"],
            verdict => Assert.Contains($"  {verdict,-22} counts as failure ", result.StandardOutput, StringComparison.Ordinal));
        Assert.Contains(
            "An arm not driven to a verdict - its sweep stopped, or ended by a refusal of the run, while it was driven or before; its "
            + "own build, or its paired control's, stopped from outside; no worker left to run it; or the unmutated run of its test "
            + "binary not passing - is stopped, saying why ('help mutations').",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verdicts topic holds file-failed with the code a run it decides exits with - the failure of a file the harness
    /// met, never the wrapped command's - in its table and its remedies, and says what it is and that it is never failed
    /// nor poisoned; and, in help and the README alike, that a refusal of the run beside another leg's poisoned line ends
    /// the run 70, the refusal said beside it. Red where file-failed is dropped from either list, its code is the wrapped
    /// command's, or a sentence is unsaid.
    /// </summary>
    [Fact]
    public void VerdictsTopic_HoldsFileFailed_WithItsCodeAndRemedy_AndSaysWhatItIs()
    {
        var result = HelpText.Of("verdicts");

        Assert.Contains($"  {"file-failed",-22} {"counts as failure",-18} exit {HarnessExit.FileFailed}", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"{HarnessExit.FileFailed,3}  {"file-failed",-27}Free or allow what its line names, then run again", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            $"worked ends it {HarnessExit.Refused}: the same fact for every leg, so no leg is poisoned for it, nor said once per leg; legs that end the run for different causes have each cause said, "
                + "and a host's one cause for several of its legs is said once, its legs named together; each other "
                + $"leg's line is kept, and the run exits {HarnessExit.InternalError} where another leg's line is poisoned and nothing stopped "
                + "the run, the refusal said beside it.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "never a leg `poisoned`, each other leg's line kept, and `70` where another leg's line is poisoned and nothing stopped the run, "
                + "the refusal said beside it - and a full disk,",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A full disk, a denied path or a closed pipe the harness met as a leg's work ran is the failure of a file a command it "
                + $"ended exits {HarnessExit.FileFailed} for: the leg is file-failed, in the failure's own words, and a run it decides "
                + $"exits {HarnessExit.FileFailed} - never failed, which is the wrapped command's, nor poisoned. So is the harness's own memory running out, "
                + "said with how much the process held: a program it ran that ran out of memory failed.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>The README says that 16 is the harness unable to do its work on this machine, for a file or for its own memory.</summary>
    [Fact]
    public void TheReadme_SaysTheHarnesssOwnMemoryRunningOutEndsSixteen()
        => Assert.Contains(
            "The harness's own memory running out ends either so too: `16` says the harness could not do its work on this machine, and a program it ran that ran out of memory failed (`20`).",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

    /// <summary>
    /// The verdicts topic says a heavy leg's build stopped for room is stopped, and that a shared tool working in a build
    /// directory of another tree of the repository is named as that tree's leg's, only what no tree accounts for being
    /// nobody's known.
    /// </summary>
    [Fact]
    public async Task TheVerdictsTopic_SaysABuildStoppedForRoomIsStopped_AndWhoseAToolInAnotherTreeIs()
    {
        var said = Prose.Words((HelpText.Of("verdicts")).StandardOutput);

        Assert.Contains(
            "A heavy leg's build stopped for leaving less room than its machine's minFreeGiB is stopped too ('help admission').",
            said,
            StringComparison.Ordinal);
        Assert.Contains(
            "and one working in a build directory of another tree of the repository on that machine, a worktree's, an agent's or the main "
            + "checkout's, or a copy one of them keeps in its .legs, as that tree's leg's: 'worktree o1/xa's leg 'linux-debug'', or "
            + "'worktree o1/xa's leg copy's leg 'linux-debug''. Only what no tree there accounts for is nobody's known, and where not "
            + "every other tree could be listed the line says so.",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verdicts topic says a leg whose copy could not be made because a file could not be read, or the copy could not be
    /// written wherever the sync writes or removes in it, is unmeasured, none of it run, and to run again - where a copy not made for any
    /// other cause, a link, a file on the way to the copy's root, a .git file keeping its history outside or something the
    /// sync does not manage of the other kind among them, is refused (13) naming what was in the way, a refusal of the run and
    /// never a leg's failure, which is a wrapped command's alone - what the copy's own files hold of the other kind removed
    /// before the write - and a tree spelling one place two ways in case alone for a copy that finds names in any case is
    /// refused so too, by the gate before the writes or the guard after them.
    /// </summary>
    [Fact]
    public void TheVerdictsTopic_SaysALegIsUnmeasured_WhereAFileOfItsCopyCouldNotBeRead()
        => Assert.Contains(
            "Where a file of the tree, or of the copy, is there and could not be read as the copy was to be made - another program holds "
            + "it, this account may not read it, the system ended the call - a leg on that copy is unmeasured with nothing of it run, its "
            + "line naming the file, why, and what to wait for: nothing says the tree moved, so run again once it can be read. So too "
            + "where the copy could not be written, here or at a host - its root, its marker, a piece of its history, a file, a piece of "
            + "one, one put in place from its pieces, or the removal of a file, an emptied directory, a file's pieces or an earlier "
            + "pack - for another program's hold on what is there, a full disk or the system's refusal: its line names the file, the copy and why, so run again once it can be written. A copy that could not be made "
            + "for any other cause - git could not answer in the tree or failed on the copy (making it a repository, taking its history, its index), a link the copy holds "
            + "on the way to a file or at its .git, or one "
            + "at or on the way to the tree's configuration, a file on the way to the copy's root, anything put at a directory's "
            + "name in the copy since a rename of it held it, a .git file keeping the copy's "
            + "history outside it, a .git directory whose commondir leads elsewhere, that holds a link or whose configuration names another work tree, "
            + "something the sync does not manage in the copy, of the other kind where the tree has a file or a directory, the copy does "
            + $"not hold what was read - is refused ({HarnessExit.Refused}), naming what was in the way: a refusal of the run, nothing of "
            + "its legs run, as running again meets it again - never a leg's failure, which is a wrapped command's alone. What the copy's "
            + "own files hold of the other kind there, the sync removes before it writes, as it does a directory there that holds "
            + "nothing at all. A tree that spells one place - a directory, a file, a link - two ways the copy's file system finds as one - "
            + "in case alone where it finds names in any case, or in more than case where it takes the two names for one, as macOS does the "
            + "two Unicode forms of a name - is refused so too, naming both spellings: before anything is written there, by the one gate "
            + "every copy's writes pass, or after them, by the guard that reads the copy back, where its file system came to find "
            + "the two as one only by then.",
            Prose.Words(HelpText.Of("verdicts").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The verdicts topic says a leg whose phase's program writes what can be read no more is unmeasured, the program
    /// stopped and what it wrote no result, and to run again: a failure of the machine, never a finding about the code.
    /// </summary>
    [Fact]
    public void TheVerdictsTopic_SaysALegIsUnmeasured_WhereWhatItsProgramWroteCouldBeReadNoMore()
        => Assert.Contains(
            "A leg whose phase's program writes what can be read no more as it runs - the system failed, denied or ended a read of "
            + "its output - is unmeasured: the program is stopped there, never waited for on a pipe nobody reads, and what it wrote is "
            + "no result; its line names the program and why, so run again.",
            Prose.Words(HelpText.Of("verdicts").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The architecture says a child whose output could be read no more ends what it ends in one code however it is met -
    /// alone, said in other words or beside another end - never a file failure's 16, though it is raised as one: its code
    /// from the one owner of the code of a failure no place made.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysAChildWhoseOutputCouldBeReadNoMore_EndsInOneCodeHoweverItIsMet()
        => Assert.Contains(
            "It is raised as a failure of a file, which every catch of one takes, but its code is never a file failure's `16`: the one "
            + "owner of the code of a failure no place made (`KnownCauses.UnplacedCode`) gives it `3` however it is met - alone, said in "
            + "other words, or raised beside another end (`KnownCauses.MeaningAmong`) - so a flow step it ends is run again as `3` is "
            + "(`FlowRetry`), and a work's end said in other words over it is still `unmeasured`.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

    /// <summary>
    /// The architecture, the repository map and the remarks of the reader's own sources name the one reader of a command's
    /// end - KnownCauses.MeaningAmong, through CommandSession.FailAsync, which reads a lone end as one beside another - and
    /// Meaning as the table of what one part means, which that reader reads each part by, a file failure in its own code and
    /// never a defect - never as the one place an end becomes an exit code nor as a reader of one alone. Red where any of
    /// them names Meaning so again.
    /// </summary>
    [Fact]
    public void TheDocs_NameTheOneReaderOfACommandsEnd_MeaningAmong_AndMeaningAsThePerPartTable()
    {
        var causes = Prose.Document("src", "DssHarness.Core", "Results", "KnownCauses.cs");
        var stopped = Prose.Document("src", "DssHarness.Core", "Results", "StoppedLeavingException.cs");

        Assert.Contains(
            "one reader of an end says after `Interrupted before completion.`, in the one sentence of an end and what was met beside it "
            + "(`KnownCauses.MeaningAmong`, through `CommandSession.FailAsync`; `StoppedLeavingException.Said`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "`KnownCauses.MeaningAmong` (the one reader of an end, alone or beside another, which a command's end is read by through "
            + "`CommandSession.FailAsync`; `KnownCauses.Meaning` is the table of what one part means, a file failure in its own code and never "
            + "a defect)",
            Prose.Document(".claude", "skills", "dss-harness", "references", "repo-map.md"),
            StringComparison.Ordinal);
        Assert.DoesNotContain("one place a failure becomes an exit code", causes, StringComparison.Ordinal);
        Assert.DoesNotContain("<see cref=\"Meaning\"/> of one alone", causes, StringComparison.Ordinal);
        Assert.DoesNotContain("one place an end becomes an exit code", stopped, StringComparison.Ordinal);
        Assert.Contains("The table of what one part means, which the one reader of an end reads each part by", causes, StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture and the exit-codes topic say a failure of a file no catch answered ends a command 16 in its own words,
    /// a code of its own, alone as beside another end - the session reading what ended it by the one reader - never 20, the
    /// wrapped command's failure, nor 70 as a defect.
    /// </summary>
    [Fact]
    public void TheArchitectureAndHelp_SayALoneFileFailureEndsACommandSixteen_AsBesideAnother()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "A command ended by one thing is answered by the same reader (`CommandSession.FailAsync`), so the same failure ends it in "
            + "the same code alone or beside another: a failure of a file no catch answered - a full disk, a denied path, a pipe that "
            + "closed, the system's abort of a call - ends it `16` in its own words (`HarnessExit.FileFailed`, a code of its own: the harness "
            + "could not do its work here), and so does the harness's own memory running out, whatever carried it (`KnownCauses.OutOfMemory`), in words "
            + "that say so, never `20`, which says the wrapped command ran and failed, nor `70` as a defect of this tool's.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "| 16 | The harness could not do its work on this machine: a file it met itself failed and no catch answered it (a full disk, a denied path, "
            + "a pipe that closed, the system's abort of a call), said in its own words, git did not answer what the harness asked it for itself, or its own memory ran out; nothing "
            + "asked about failed; free, allow or repair what it names, then run again (`HarnessExit.FileFailed`, the code "
            + "`KnownCauses.UnplacedCode` gives such a failure of a file, `GitFailure.Exit` git's and `KnownCauses.Meaning` memory that ran out, `KnownCauses.OutOfMemory`) |",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "| 20 | The wrapped command ran and failed - git or gh only where a commit, a push, a pull request or a workflow's fetch was the work asked for |",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The harness could not do its work on this machine: a file it met itself failed (a full disk, a denied path, a pipe that closed, the system's "
            + "abort of a call), said in its own words, git did not answer what the harness asked it for itself, or its own memory ran out; "
            + "nothing asked about failed: free, allow or repair what it names, then run again.",
            Prose.Words(HelpTopics.Render(HelpTopicNames.ExitCodes)),
            StringComparison.Ordinal);
        Assert.Contains(
            "What an end of the command met once its work was done - its own end, an end handed to it, its output logs' zip - is said "
            + "by the same reader (`CommandSession.Say`), each of what it raised together on a line of its own (`KnownCauses.EachKept`): "
            + "a failure of a file, or any other cause this tool names, a warning in its own words that changes no code; a defect a "
            + "failure, `70`.",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>The verdicts topic says a leg stopped as git did not answer the harness, or a program found no room to start, is unmeasured, and how a run takes it: again, no agent asked.</summary>
    [Fact]
    public void VerdictsTopic_SaysALegGitDidNotAnswerFor_IsUnmeasured_AndItsStepRunAgain()
        => Assert.Contains(
            "A leg stopped because git did not answer what the harness asked it for itself, or because the system had no room to start a program - no "
            + "process, memory or open file left - is unmeasured too, never failed: neither says anything of the work. A step of a run stopped so "
            + "before its legs, one that only reads, or one that writes before it begins to, is run again after 10, 30 and 60 s, saying why, and no agent is asked to mend it; once a leg told what it reached, "
            + "that stands. A shard with no room to start is unmeasured itself, and a red shard beside it is the leg's still. A git this tool would not run in a "
            + "place an agent may write is no such silence: it is refused each time, so the leg is file-failed and the step ends at its first attempt, exit 16, in the refusal's words - "
            + "save where only the work of another dssharness that still runs is in the way: the refusal names its run or command, its process and since when, and "
            + "a step of a run waits for it (the question launchElsewhere) and goes on by itself once it has ended; answer fail to have the step fail instead.",
            Prose.Words(HelpTopics.Render(HelpTopicNames.Verdicts)),
            StringComparison.Ordinal);

    /// <summary>
    /// The architecture says the floor's stop of a build is read as every stop is, however it was raised, and said as every
    /// stop's end is - why, what was met beside it, then what the stop left - a place among it refusing the run once the
    /// leg's stopped line is kept, a defect raised as it came, as the build's floor catch does.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysTheFloorsStopIsReadAsEveryStopIs_WhatWasMetBesideItSaid()
        => Assert.Contains(
            "The floor's stop of a phase is read as every stop is, however it was raised (`KnownCauses.Stopped`): one its phase raised "
            + "beside what its way out met - a line it could not tell, a slot it could not give back - is said as every stop's end is: why, "
            + "then what was met beside it (`KnownCauses.StopWords`), then what the stop left (`StoppedLeavingException.Told`), never "
            + "dropped with it; a place the walk could not see past among it is taken beside the stop, as an arm's bound's stop takes one: "
            + "the leg's line is kept `stopped`, with the floor's why and the place said after it, and the place then refuses the run, "
            + "`13` (`BuildResult.EndsTheRun`, `LegEntry.EndsTheRun`); a defect among it is no stop of the floor's "
            + "(`KnownCauses.StoppedWithoutDefect`), and is raised as it came, the defect said, `70`.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

    /// <summary>
    /// The architecture says what the handlers of both of a child's streams that failed differently end in, as the runner
    /// raises them: together, by the one maker of several raised together - two failures of a file 16, both said, a defect
    /// among them 70 - and a defect beside a silence bound's stop raised with the stop, never as the bound's stopped phase.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysHandlersOfBothStreamsThatFailed_AreRaisedTogetherByTheOneMaker()
        => Assert.Contains(
            "Where the handlers of both streams failed, and differently, the two are raised together by the one maker of several "
            + "raised together (`KnownCauses.Together`): a failure of a file on each - a full disk, a pipe that closed - ends `16`, both "
            + "said, and a defect among them is raised with the other as the defect it is, `70`. A run its caller stopped is the stop "
            + "first, whatever a handler met: it ends as a stop does, `130`, what the handlers raised said after it, raised together "
            + "with it by the same maker, never in its place; a phase whose silence bound stopped it raises what its handlers raised "
            + "alone, as one the bound never stopped does - but a defect among it, raised with the bound's stop as it came, the stop said "
            + "beside the defect, for a stop beside a defect is no stop (`KnownCauses.StoppedWithoutDefect`) (`ProcessRunner`, `PhaseRunner`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

    /// <summary>
    /// The verdicts topic says a leg whose inputs cannot be watched is unmeasured with none of its work run, in the words
    /// its line opens with, read from the code; and that a watch lost while the work ran, or an
    /// input touched in its silence, ends it unmeasured as it ends.
    /// </summary>
    [Fact]
    public async Task VerdictsTopic_SaysALegWhoseInputsCannotBeWatched_IsUnmeasuredWithNoneOfItsWorkRun()
    {
        var said = Prose.Words((HelpText.Of("verdicts")).StandardOutput);

        Assert.Contains(
            "A leg whose inputs cannot be watched - the machine refusing the watch as its work was to begin - is unmeasured with no "
                + $"phase of it run: '{InputsUnwatchedException.Opening.TrimEnd()}' and the machine's reason. Run first and called unmeasured "
                + "after, the whole of the work was spent to learn what was known before it began. A watch that started and was lost "
                + "while the work ran still leaves it unmeasured, as the work ends, and so does an input, or a directory above one, "
                + "touched while the watch dropped events or - on macOS - told nothing of it, and standing as it did since: what the "
                + "work read meanwhile cannot be told, so run again.",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The remedy for a leg whose inputs could not be watched is the machine's, never the tree's settling: the verdicts
    /// topic says so where it says why such a leg ran nothing, and again among the verdicts' remedies, and the exit codes
    /// topic beside the code it exits with.
    /// </summary>
    [Fact]
    public async Task TheRemedyForInputsThatCouldNotBeWatched_IsTheMachines_WhereverExitThreesRemedyIsSaid()
    {
        var verdicts = (HelpText.Of("verdicts")).StandardOutput;
        var codes = (HelpText.Of("exit-codes")).StandardOutput;

        Assert.Contains(
            "Its remedy is the machine's, not the tree's: free or raise what the reason names - end a program holding this user's "
                + "inotify instances or watches, or raise the limit - or put back the tree the watch was to be put on, then run again.",
            Prose.Words(verdicts),
            StringComparison.Ordinal);
        Assert.Contains(
            "  3  inputs-moved, unmeasured   Let the tree settle, then run again; where its" + Environment.NewLine
                + "                                inputs could not be watched, free or raise what" + Environment.NewLine
                + "                                the machine's reason names, or restore the tree" + Environment.NewLine,
            verdicts,
            StringComparison.Ordinal);
        Assert.Contains(
            "(a leg's inputs-moved or unmeasured); it says nothing of the work: let the tree settle, or free or raise what the reason "
                + "names - or restore the tree a watch was to be put on - then run again ('help verdicts')." + Environment.NewLine,
            codes,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verdicts topic names the two inotify limits a watch on Linux can meet, and says that the leg is said with the
    /// processes holding them and waits for neither.
    /// </summary>
    [Fact]
    public async Task VerdictsTopic_NamesTheTwoInotifyLimits_AndThatALegWaitsForNeither()
    {
        var said = Prose.Words((HelpText.Of("verdicts")).StandardOutput);

        Assert.Contains(
            "On Linux the machine's reason can be this user's inotify instances all taken (fs.inotify.max_user_instances) - "
                + "a process of this tool holds one, however many legs it runs - or its inotify watches run out "
                + "(fs.inotify.max_user_watches), one for each directory the work watches - those its inputs lie in and those "
                + "above them; each is said with the limit and the "
                + "processes /proc shows holding it, the most first. The leg does not wait for either: what holds them is "
                + "another program, whose end nothing here can read.",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verdicts topic says when a leg on a copy is inputs-moved with nothing run - the tree moving while it was read,
    /// a file to carry changing after, another command's sync of the copy in between or the copy gone or part made by
    /// then, and under --use-staged a copy part made, absent or unmarked - what its line and its --json say of the tree it
    /// tested, and the remedy a leg that worked in its tree itself is named, and where it is not.
    /// </summary>
    [Fact]
    public async Task VerdictsTopic_SaysWhenALegOnACopyIsInputsMoved_AndWhichTreeItTested()
    {
        var result = HelpText.Of("verdicts");

        Assert.Contains(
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
                + "here, or one typed in a copy a sync made, is named none: it works in a copy already, and never in one of its own.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }
}
