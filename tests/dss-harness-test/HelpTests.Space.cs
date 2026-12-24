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
    /// <summary>
    /// The space topic says a leg's need, where its own tree's copy recorded none, is the most any other copy of the
    /// repository on that host recorded, named in the line - its example the line as a leg says it.
    /// </summary>
    [Fact]
    public async Task TheSpaceTopic_SaysANeedIsTheMostAnyOtherCopyRecorded_NamingWhose()
    {
        var said = Prose.Words((HelpText.Of("space")).StandardOutput);

        Assert.Contains(
            "in this tree's copy, or else the most any other copy of the repository on that host recorded - the main checkout's, a "
            + "worktree's, an agent's or a plain one, or a leg copy of any of them, named in the line - less what the directory already "
            + "holds.",
            said,
            StringComparison.Ordinal);
        Assert.Contains(
            "ssh vps: this leg needs ~11.4 GiB, what worktree o1/xa's copy of the same variant came to there; 3.2 GiB free on '/'",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The space topic says what a run's paused agents take of the disk beside its limit, that no room is weighed before a worktree
    /// is made, and what a full disk does to its making.
    /// </summary>
    [Fact]
    public void TheSpaceTopic_SaysPausedAgentsKeepTheirRoom_AndThatNoneIsWeighedForAWorktree()
        => Assert.Contains(
            "An agent an older issue pauses keeps its worktree and what was built in it, and maxOpenAgents does not count it, so a run can "
            + "hold more of both than that limit ('help workflows'). No room is weighed before a worktree is made: on a full disk its "
            + "making fails in git's words, or the system's, and what was made of it is taken back. A leg's build is weighed against what "
            + "is free then, whatever fills the disk ('help admission').",
            Prose.Words(HelpText.Of("space").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The space topic names every key --json carries a host's room under, and the key that says why each could not be
    /// measured, which stands in its place: a script reading only the room's key would take an unmeasured host for one
    /// with no room.
    /// </summary>
    [Fact]
    public void TheSpaceTopic_NamesTheRoomsKeys_AndTheKeysOfWhyItCouldNotBeMeasured()
    {
        var said = Prose.Words(HelpText.Of("space").StandardOutput);

        Assert.Contains(
            "--json always carries it, as each host's 'space' and a WSL distribution's 'diskImageSpace' - or why it could not be "
            + "measured, as 'spaceUnmeasured' and 'diskImageUnmeasured' in their place.",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The space topic says clean --gone-copies removes only the copies of trees gone from this machine, told by the tree and
    /// never by name, driven by the record and not the legs - a line for each host it names, narrowed by --legs - how each
    /// copy goes and what keeps one, what a host that cannot be reached or that nothing declares any more does, what its
    /// dry run does, that every line names the record, and that it is not given with --former-workers.
    /// </summary>
    [Fact]
    public async Task SpaceTopic_SaysGoneCopiesRemovesOnlyTheCopiesOfGoneTrees_ByTheirTree()
    {
        var result = HelpText.Of("space");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains(
            "clean --gone-copies removes only the copies hosts keep of worktrees gone from this machine, told by the tree this "
            + "machine's record of host copies names - never by the name a copy is kept under, so a worktree here that bears a "
            + "gone one's name, a live agent's among them, keeps its own copies. It is driven by that record, not by the legs: "
            + "every host the record names such a copy on is asked, one no declared leg runs on any more among them, each on a "
            + "line of its own named as the record spells the host, in place of the legs' lines; --legs narrows it to the hosts "
            + "the selected legs can run on. A tree is gone only where that is seen: its path is whole on this machine, nothing "
            + "is at it, and the directory it was in - for an orchestrator's agent, the one its orchestrator's was in, once that "
            + "is gone too - is there to look in. One that cannot be looked at - a path spelt for another system, a drive or a "
            + "share that is not mounted, a directory this user may not look in - is never taken for gone: its copies stay "
            + $"recorded, each kept, failed ({HarnessExit.Refused}) - no run holds it, so waiting never ends it - its line saying "
            + "why. Each copy goes as deleting its "
            + "worktree would remove it, at the path the record names, under the same lock: a "
            + "copy the harness took over, or one nothing marks as its own that holds something, is forgotten and left where it is, one "
            + $"nothing marks that holds nothing at all goes, and one nothing marks that cannot be looked in is kept file-failed ({HarnessExit.FileFailed}), "
            + "since whether it holds anything cannot be told; one the host no "
            + $"longer keeps is forgotten - never one it could not look at, kept file-failed ({HarnessExit.FileFailed}) - and one a "
            + $"run or a sweep holds is kept, refused-locked ({HarnessExit.Refused}); one "
            + $"whose marker cannot be read is kept failed ({HarnessExit.Refused}) where it does not hold what the harness writes - "
            + $"waiting never ends it - or file-failed ({HarnessExit.FileFailed}) where the disk would not give it, said and weighed "
            + "alike by the clean and its dry run, a host answering why. A host that "
            + "cannot be reached is said on its line, unavailable, its copies kept "
            + $"recorded for a later clean, and the next host is asked all the same ({HarnessExit.Incomplete}); one no "
            + "configuration here declares any more can never be asked, so its copies are forgotten and left on it for you to "
            + "remove, as deleting a worktree forgets them. With --dry-run it says what each holds and what removing it would "
            + "do, measured at that same path - beside the repositoryPath it was kept beside, whatever the host's item or "
            + "config.json name now - and removes and forgets nothing. Every line names the record, and so does the line the clean ends on - one "
            + "saying it records none where it does. The clean ends in the code of the copy its verdict ranks first among every "
            + $"host's, the highest code among them - {HarnessExit.Refused} for a copy kept failed for a refusal, or refused-locked; "
            + $"{HarnessExit.CommandFailed} only where a program failed there; where nothing failed, an unreachable host ends it "
            + $"{HarnessExit.Incomplete}. It cannot be given with --former-workers ({HarnessExit.UsageError}).",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            $"The clean ends in the code each host's removal carries (`{nameof(LegEntry)}.{nameof(LegEntry.ExitCode)}`, "
                + $"`{nameof(HostCopyRemoval)}.{nameof(HostCopyRemoval.ExitCode)}`, or the code of what refused a host's removal whole), the "
                + "hosts ranked by the one rule of a removal that leaves copies "
                + $"(`{nameof(LedgerReport)}.{nameof(LedgerReport.ExitCodeGiven)}`, `{nameof(Verdicts)}.{nameof(Verdicts.OfARemoval)}`) - never "
                + "the failed verdict's 20 read back from a line: a copy whose tree cannot be told, or that a marker which does not hold "
                + "what the harness writes keeps, ends it 13, a host whose copy a program failed for (20) beside it ends it 20, and a "
                + "host that could not be reached, beside hosts whose copies all went, ends it 21. Each line's `--json` carries the code as "
                + $"`exitCode` where the one rule of a line's code gives it (`{nameof(Verdicts)}.{nameof(Verdicts.CodeCarried)}`, "
                + $"`{nameof(LedgerLine)}.{nameof(LedgerLine.ExitCode)}`) - never beside a pass, for the code of success or for its verdict's "
                + "own - and a line read back carrying one that rule gives none for is refused as one no build writes "
                + $"(`{nameof(LedgerDocumentLeg)}.{nameof(LedgerDocumentLeg.CodeProblem)}`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture says what a clean does with a worker whose claim, or a leg copy whose lock, cannot be read - left and
    /// said, failed or file-failed, never a wait, the rest still going, by the one way every removal of copies leaves one -
    /// and that a former workers' line carries its verdict and code together from the removal, a former worker whose marker
    /// does not read ending the clean 13, never 20: each sentence held to the code it names.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysACopyWhoseClaimOrLockDoesNotReadIsLeftNeverAWait_AndAFormerWorkersLinesCode()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "with what each holds still said, and still measured, for the dry run asks every question the clean asks, and none it "
                + "does not - a worker's claim only where no sweep holds its variant's lock - and moves nothing.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A refusal of the run - a place the walk could not see past, named, {HarnessExit.Refused}, or a lock file no run can read - "
                + "ends the clean where it is met; where something of the leg had gone by then, its workers, its copies or its build "
                + $"directory, the leg's line is recorded first, `{Verdicts.Display(LegVerdict.Stopped)}`, saying what went and that the "
                + $"rest was not done, and then the refusal ends the command in its own code (`{nameof(LegEntry)}.{nameof(LegEntry.EndsTheRun)}`). "
                + "So it does on the machine that dispatched the leg, where a host's clean ended so: in the host's code and words, "
                + $"{HarnessExit.FileFailed} for a lock file the disk there would not give, said after the leg's line "
                + $"(`{nameof(KnownCauses)}.{nameof(KnownCauses.EndOfAHostsRun)}`). Where more than one leg of a command met an end of it, "
                + "each is said once, in the order the legs were selected, in the code they come to together "
                + $"(`{nameof(LegExecutor)}`, `{nameof(KnownCauses)}.{nameof(KnownCauses.EndsOfTheRun)}`), and the end several legs of one host met "
                + $"alike - the same command, code and words there (`{nameof(HostsEnd)}`), however often each leg was started there "
                + $"(`{nameof(HostsEnd)}.{nameof(HostsEnd.Retried)}`, said beside it) - is one, its legs named together. "
                + $"Where another leg's line is `poisoned` and nothing stopped the clean it ends {HarnessExit.InternalError}, as any run of legs "
                + $"does, the refusal said beside the ledger's summary (`{nameof(LegRunResult)}.{nameof(LegRunResult.OfAnEnd)}`). "
                + "The command's own stop, met once something of the leg had "
                + $"gone, leaves the same line, and the command ends interrupted, {HarnessExit.Cancelled} - looked for between its workers, "
                + "its copies and its build directory, whichever of them there are, so nothing of the leg goes after it. A leg on a host is stopped "
                + "there as it is here, and the line the host had answered with by then is the leg's here too "
                + "(`RemoteLegRunner.StartedOnceMoreAsync`, for every command that runs a leg there), the run still ending "
                + $"{HarnessExit.Cancelled}; where the stop ended the connection before that answer was in, the leg has no line here and "
                + "is named as left without a verdict. A refusal met beside the stop - a lock file that could not be read as the command "
                + $"was stopped, here or on a host - takes nothing from it: the command ends {HarnessExit.Cancelled} all the same, the stop "
                + $"said once and each refusal after it (`{nameof(KnownCauses)}.{nameof(KnownCauses.EndsOfTheRun)}`), and the legs left "
                + $"without a verdict are named (`{nameof(LegLedger)}.{nameof(LegLedger.Unfinished)}`, `unfinished` in `--json`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"of a run stopped there ({HarnessExit.Cancelled}) that end is the refusal it met beside its stop, where it met one, which its "
                + $"document says apart - `metBesideTheStop`, with the refusal's own `exitCode` and what it `said` (`{nameof(LedgerDocumentMet)}`) - "
                + "so it is raised here in that code and those words, the leg's line there or not, and never read out of the stop's;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A place that could not be told ends the whole clean, refused ({HarnessExit.Refused}), naming it - as a lock file that does "
                + "not read does - and where something of the leg had gone by then, its line, stopped, says what went; but where another "
                + $"leg's line is poisoned the clean exits {HarnessExit.InternalError}, the refusal said beside it. A clean interrupted "
                + $"then says it so too, and exits {HarnessExit.Cancelled} - of a leg on a host, where the host had answered by then; "
                + "one it had not has no line, and is named as left without a verdict. A refusal met beside the interruption is said "
                + $"after it, the exit still {HarnessExit.Cancelled}.",
            Prose.Words(HelpText.Of("space").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "A leg whose clean a refusal of the run, or an interruption, ended once something of it had gone is stopped, its line saying "
                + "what went ('help space').",
            Prose.Words(HelpText.Of("verdicts").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "or a refusal of the run, or an interruption, ended the leg's clean once something of it had gone, the line saying what went;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A worker a live sweep still claims is kept, the leg `refused-locked`; one whose claim cannot be read - not as a claim, "
                + "or not at all - is left and said with why, the leg `failed` or `file-failed`, never a wait, since nothing waiting ends "
                + $"is known to hold it, and the rest still go (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Untold)}`, the one way every "
                + "removal of copies kept in a tree leaves one so)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "one whose lock, or the record beside it, does not read is left alone, said with why, the leg `failed` in that refusal's "
                + "code (`file-failed` where the disk would not give it), the copies before it said and the rest still cleaned - in a "
                + $"dry run as in the clean - as every removal of copies kept in a tree leaves one (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Untold)}`), "
                + $"and as one whose files cannot be counted is left, its own problem alone (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Uncounted)}`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The leg's line carries its verdict and its code together from the removal "
                + $"(`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.EndBeside)}`) - save where a place the walk could not see past ended "
                + $"it once a worker had gone (`{nameof(WorkersRemoval)}.{nameof(WorkersRemoval.Untold)}`): the line is then "
                + $"`{Verdicts.Display(LegVerdict.Stopped)}`, says which went, and the place refuses the run "
                + $"(`{nameof(LegEntry)}.{nameof(LegEntry.EndsTheRun)}`) - the trees that could not be listed weighed beside the "
                + "workers left, here and on a host alike: a former worker whose marker does not hold what the harness writes ends the "
                + "clean 13, never the failed verdict's 20.",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture says a clean ends in the code a worker whose claim cannot be read was left in wherever its leg was
    /// cleaned: a host's line answers this machine in that code, so the host's 13 stays 13 here.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysALegAHostCleanedEndsTheCleanInTheHostsCode()
        => Assert.Contains(
            "the clean ending in that worker's code, 13 or 16, wherever the leg was cleaned: a host's line answers this machine "
                + $"in the code its verdict was reached in (`exitCode`, `{nameof(LedgerDocumentLeg)}.{nameof(LedgerDocumentLeg.ExitCode)}`, "
                + "protocol 29), so the host's 13 stays 13 here, never the failed verdict's 20;",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

    /// <summary>
    /// The space topic says what clean leaves alone and why it frees a full disk: nothing is written first,
    /// a build of the leg holds it off, and a host behind this machine's build needs room to be updated.
    /// </summary>
    [Fact]
    public async Task SpaceTopic_SaysCleanWritesNothingFirst_AndWhatItLeavesAlone()
    {
        var result = HelpText.Of("space");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains("It writes nothing where it removes before it has removed", text, StringComparison.Ordinal);
        Assert.Contains("refused-locked", text, StringComparison.Ordinal);
        Assert.Contains("--dry-run", text, StringComparison.Ordinal);
        Assert.Contains("A build directory that is a link is left alone", text, StringComparison.Ordinal);
        Assert.Contains("both full and behind has to be freed by hand once", text, StringComparison.Ordinal);
        Assert.Contains("A leg is placed only where its host has the room its build still needs", text, StringComparison.Ordinal);
        Assert.Contains("the leg's buildSpaceGiB", text, StringComparison.Ordinal);
        Assert.Contains("Commands that build nothing - sync, clean - need no room.", text, StringComparison.Ordinal);
        Assert.Contains(
            "all of it as each leg's 'space', with its mutation workers' as 'workerBytes' and its copies' as 'copyBytes': what "
                + "was removed of them - 0 where every one there was kept - or, in a dry run, what is there. Where a dry run could not "
                + "count them all, what an earlier removal left aside among them, it gives no such number: 'workersUncounted' or 'copiesUncounted' says how many it could not, each "
                + "named on the leg's line with why, or neither is given where they could not be listed, which the line says; "
                + $"{CleanService.FormerWorkersOption} says its workers, here and on a host, by the same rule. Its 'removed' is true "
                + "only where the build directory itself went, whole; its 'buildBytes' counts what earlier removals of it had left "
                + "aside too. A leg whose build directory was left or not measured - a link, locked or not removable - carries a "
                + "space saying, with 'removed' false, what went of what was left aside, its workers and its copies alone, where any "
                + "is there.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            $"with its workers - and one whose lock does not read is left saying why, failed in that refusal's code ({HarnessExit.Refused}) - "
                + $"file-failed, {HarnessExit.FileFailed}, where the disk would not give it - the rest still going.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "one no sync made is said and left; one whose marker does not hold what the harness writes is left failed, and ends "
                + $"the clean in that refusal's code ({HarnessExit.Refused}), never the failed verdict's own ({HarnessExit.CommandFailed}).",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            $"one a live sweep claims is kept, one whose claim does not read is left saying why, failed in that refusal's code ({HarnessExit.Refused}) - "
                + $"file-failed, {HarnessExit.FileFailed}, where the disk would not give it - never a wait, the rest still going, one that cannot be removed ends the leg "
                + "file-failed, which still says what went, and "
                + "a directory under a worker's name that no sync made is said and left",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A build directory, workers or copies that cannot be listed, measured or removed - a full disk, a denied path - end the "
                + "leg file-failed and clean exits 16, never failed (20), which is a wrapped command's.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("The mutation workers a sweep of the leg keeps in that tree go with it", text, StringComparison.Ordinal);
        Assert.Contains(
            "The copies of the tree its legs work in, in the tree's .legs slot, go the same way - the leg's own variant's and "
                + "those of a variant no leg builds any more, whatever the configuration says now",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "a leg a run is building, or whose workers a sweep holds, or whose copy a run holds, is refused-locked in the dry run "
                + "too",
            text,
            StringComparison.Ordinal);
        Assert.Contains("A host holding no copy of the tree holds nothing of it to remove.", text, StringComparison.Ordinal);

        Assert.Contains("legs -v' says the room on each host it measured", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The space topic says the copies a run keeps of its trees to run red tests again in, the room they take and what takes
    /// them away; the layout topic, and so the README's block, names where they are and what each is.
    /// </summary>
    [Fact]
    public void TheSpaceTopic_SaysTheCopiesARunRunsRedTestsAgainIn_AndWhatTakesThemAway()
    {
        var said = Prose.Words(HelpText.Of("space").StandardOutput);

        Assert.Contains(
            "A run keeps, in its temp, a copy of each tree whose red tests it runs again without one work item's changes - rerun for "
                + "the main tree, rerun-<agent> for an agent's ('help layout') - each a worktree of the commit the tree stands on, with "
                + "the build directories of the legs run in it: the room a build of that tree takes, kept while its agent lives so each "
                + "build there stays incremental. clean leaves them; the agent's deletion takes its copy away, and the run's deletion "
                + "takes away every one left.",
            said,
            StringComparison.Ordinal);
        Assert.Contains(
            (".orchestrators/<o>/temp/rerun[-<agent>]/",
                "ignored; the copy of the main tree, or of an agent's tree, that red tests are run again in without one work item's "
                + "changes: a worktree of the commit the tree stands on, moved to it in place where that moves - made again only where "
                + "it cannot be, saying why - holding what git ignores only as its own runs leave it; kept between runs and moves so its "
                + "builds stay incremental, and taken away with its agent and with the run"),
            HelpTopics.LayoutEntries);
        Assert.Contains(
            "temp/rerun[-<agent>]/ the copy of the main tree, or of an agent's tree, that red tests are run again in without one work "
                + "item's changes",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
    }
}
