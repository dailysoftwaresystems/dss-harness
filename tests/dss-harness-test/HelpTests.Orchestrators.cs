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
    /// <summary>What a person must know of the submodules in an agent's worktree stands whole in one place of the help, and in one of the README.</summary>
    [Fact]
    public void SubmodulesInAnAgentsWorktree_AreToldWhole_InTheHelpAndTheReadme()
    {
        const string Brings = "git submodule update --init --recursive";
        var help = Prose.Words(HelpTopics.Render(HelpTopicNames.Orchestrators));

        Assert.Contains(
            "Submodules. An agent's worktree holds each submodule its commit records, one inside another too, at the commit recorded, so its legs "
            + "build with that code. Each is a repository of its own there that borrows the objects of the main checkout's. This tool fetches none: run "
            + $"'{Brings}' in the main checkout before a run. One the main checkout lacks, or lacks that commit of, is an empty directory in the "
            + $"worktree; {AgentService.CreateCommand} says so with the git command that brings it, and the agent is told the same. Worktrees "
            + $"made after it hold it; a live agent's is given it when {AgentService.RebaseCommand} next moves its base to a new commit; until then, make the agent again.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            $"commit a submodule's new commit in the main tree, and {AgentService.RebaseCommand} brings it to a live agent. {AgentService.RefreshCommand} and "
            + $"{AgentService.SeedCommand} hand over nothing of one. An agent reads a submodule and builds with it, and changes one only where its work names a path in it: in any other its file tools refuse a "
            + $"write, no fold takes one, and what a program changed there {AgentService.FoldCommand} names, file by file, and leaves; "
            + $"{AgentService.RebaseCommand} names what it discards where a submodule moves or goes.",
            help,
            StringComparison.Ordinal);

        var readme = Prose.Words(Prose.Document("README.md"));
        Assert.Contains(
            "## Submodules in an agent's worktree An agent's worktree holds each submodule its commit records, one inside another too, at the commit "
            + "recorded. So its legs build a project that needs that code.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains($"DssHarness fetches no submodule. Run this in the main checkout before a run: ```bash {Brings} ```", readme, StringComparison.Ordinal);
        Assert.Contains(
            $"What a program changed there `{AgentService.FoldCommand}` names, file by file, and leaves; `{AgentService.RebaseCommand}` names what it discards where a "
            + "submodule moves or goes.",
            readme,
            StringComparison.Ordinal);

        // What a run does that changes one, and what a person does after: the command that follows a squash among it.
        Assert.Contains("A run may change any submodule its approved plan names - a work item owns a path that spells the submodule's own; **/*.c names none", help, StringComparison.Ordinal);
        Assert.Contains("by the address its remote is pushed to, and your answer approves those alone. Where that is over ssh, git's own ssh is asked what your configuration makes of it (ssh -G, which connects to nothing)", help, StringComparison.Ordinal);
        Assert.Contains("that nothing can tell the server where a ProxyCommand leads there or ssh does not say. Where work made later - a further round's, the recovery's, a plan update's - names another,", help, StringComparison.Ordinal);
        Assert.Contains("an unattended run stops and asks at the first step that names one.", help, StringComparison.Ordinal);
        Assert.Contains("**an unattended run stops and asks at the first step that names one**", readme, StringComparison.Ordinal);
        Assert.Contains("No step commits, pushes or opens a pull request in a submodule nobody approved, or whose remote, or the server ssh takes its push to, is another since; what a ProxyCommand reaches is not followed.", help, StringComparison.Ordinal);
        Assert.Contains("No step commits, pushes or opens a pull request in a submodule nobody approved, or whose remote, or the server ssh takes its push to, has changed since.", readme, StringComparison.Ordinal);
        Assert.Contains("the question also says what your ssh configuration makes of it: the server and port the push really goes to where that is another", readme, StringComparison.Ordinal);
        Assert.Contains("The run merges neither. A squash or a rebase of a submodule's pull request makes its commit another one: run 'dssharness follow-submodules' then", help, StringComparison.Ordinal);
        Assert.Contains("Merge the submodule's pull request before the main one. A merge commit keeps the commit the main branch records.", readme, StringComparison.Ordinal);
        Assert.Contains("```json \"submodules\": { \"mayChange\": [\"libs/parser\"] } ```", readme, StringComparison.Ordinal);
    }

    /// <summary>
    /// The topic and the README say that a file of the run another program holds ends no wait of a pause or a stop, as the
    /// waits behave (<c>FlowService.PauseLooked</c>, <c>FlowRunOwner.HolderOrHold</c>): never that every read that fails ends one.
    /// </summary>
    [Fact]
    public void AHeldFileOfTheRun_IsSaidToEndNoWaitOfAPauseOrAStop()
    {
        const string Held = "A file of the run another program holds that moment - a virus scanner, an indexer, a backup - ends no wait";
        const string Again = "the wait says it, naming the file, and looks again until the file reads, as the command does before it asks anything";

        Assert.Contains($"{Held}: {Again}.", Prose.Words(HelpText.Of("orchestrators").StandardOutput), StringComparison.Ordinal);
        Assert.Contains($"{Held} of either command: {Again}", Prose.Document("README.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The ask commands say the one lock they take as the code takes it - the run's own section, held for the write of the
    /// command's record alone (<c>OrchestrationStore.IntoStanding</c>) - in the topic, the README and the architecture alike:
    /// never that they take none, which would tell a person they cannot wait on an engine that holds that section.
    /// </summary>
    [Fact]
    public void TheAskCommands_SayTheirOneLock_TheRunsOwnSectionHeldForTheirRecordsWriteAlone()
    {
        const string Lock = "the only lock taken is the run's own section, held only for the writes of the command's own record - its facts, its reporter's place and its ask.json";

        Assert.Contains(Lock, Prose.Words(HelpText.Of("orchestrators").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(Lock, Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains(Lock, Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
        Assert.DoesNotContain("they take no lock at all", Prose.Words(HelpText.Of("orchestrators").StandardOutput), StringComparison.Ordinal);
        Assert.DoesNotContain("no lock an engine needs", Prose.Words(HelpText.Of("orchestrators").StandardOutput), StringComparison.Ordinal);
        Assert.DoesNotContain("no lock an engine needs", Prose.Document("README.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic, the README's fold-agent row and the architecture say what the fold does with a copy a host
    /// keeps in an agent's worktree as the code does it: no work of the agent's, ignored by git or not, left out of every read
    /// of what the worktree changes by the one walk of that family - so a person reading any of them never expects such a
    /// copy folded into the main tree.
    /// </summary>
    [Fact]
    public void TheFoldsDocuments_SayAHostCopyInAnAgentsWorktree_IsNoWorkOfTheAgents()
    {
        Assert.Contains(
            "Every path its status lists - none under a copy a host keeps in its worktree, where a host's repositoryPath names a "
                + "directory of it, which is no work of the agent's, ignored by git or not, and is never folded - and every path it shares "
                + "with the main tree",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "a copy a host keeps in its worktree, where a host's repositoryPath names a directory of it, is none of its work, ignored by "
                + "git or not, and nothing of it is folded; its worktree is kept |",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A copy a host keeps in its worktree - where a host's `repositoryPath` names a directory of it - is no work of the agent's, "
                + "ignored by git or not: every read of what the worktree changes - the fold's, a deletion's, a discard's, a closing's, a "
                + "seed's, a rebase's and the paths a continuation record lists - asks git's status with what lies under each left out "
                + $"(`{nameof(AgentFold)}.{nameof(AgentFold.AgentChangedAsync)}`, `{nameof(IGitClient)}.{nameof(IGitClient.ReadStatusAsync)}`, "
                + $"the one spelling of that exclusion `{nameof(IGitClient)}.{nameof(IGitClient.GetStatusAsync)}` takes too), each found by "
                + $"the one walk of that family (`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.HostCopiesIn)}`), which a "
                + "deletion's removal of them takes as well, so nothing of one is ever folded; a directory of the worktree that walk cannot "
                + "look into, or a volume mounted in it, refuses the read, 16, which the command says as its own - naming the directory, and "
                + "that nothing was written or removed (`AgentService.TreeUnread`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic, the README's create-agent row and the architecture say what a hand-over does with a copy a
    /// host keeps in the main checkout as the code does it: no work of the main tree's, ignored by git or not, left out of
    /// every read of the main tree's uncommitted state by the one walk of that family, off the floor - so a person reading
    /// any of them never expects such a copy handed to an agent.
    /// </summary>
    [Fact]
    public void TheSeedsDocuments_SayAHostCopyInTheMainCheckout_IsNoWorkOfTheMainTrees()
    {
        Assert.Contains(
            "An untracked directory git will not look into, a repository of its own, is named and not handed, nor is a file changed where git was told not "
                + "to look, assume-unchanged or skip-worktree: that change is taken for a person's own, by every hand-over; a copy a host keeps in "
                + "the main tree, where a host's repositoryPath names a directory of it, is no work of the main tree's, ignored by git or "
                + "not, and is neither handed nor named; nor is anything on a volume mounted in the main tree, which is passed over as a link is, "
                + "named where refresh-agent was asked for a path on it; --empty hands it nothing.",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "and its seed, the main tree's uncommitted state handed to it, less what lies under a copy a host keeps in the main "
                + "checkout, which is no work of the main tree's, ignored by git or not, and what lies on a volume mounted in it;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A copy a host keeps in the main checkout - where a host's `repositoryPath` names a directory of it - is no work of the "
                + "main tree's, ignored by git or not: every hand-over's read of the main tree's uncommitted state - create-agent's, "
                + "seed-agent's and refresh-agent's - asks git's status with what lies under each left out (`AgentFold.MainChangedAsync`), "
                + $"each found by the one walk of that family (`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.HostCopiesIn)}`), "
                + "kept off the floor - the worktrees root above all, each tree there read as its own - so nothing of one is handed or "
                + "named; a volume mounted in it is passed over as a link is, never gone into, claimed or refused, one this user may not "
                + $"open told for a mount without opening it (`{nameof(HeldDirectory)}.{nameof(HeldDirectory.IsMountedUnopened)}`), and nothing on it is handed, "
                + "whatever names it - the status, git's changes since the agent's base, or its seed "
                + $"(`{nameof(LocalSyncTransport)}.{nameof(LocalSyncTransport.HostCopiesInOff)}`, `{nameof(MountsPassed)}`) - the mount said where a path "
                + "refresh-agent was asked for by name lies on it, while every walk of a worktree - its deletion's, a fold's, a rebase's reads - refuses one; "
                + "a directory off the floor that walk cannot look into refuses the hand-over, 16, naming it. Whatever ends one of the three "
                + "before it writes anything - such a directory, a path no hand-over takes, git that cannot answer, a run lock that cannot be written, a "
                + "place that cannot be seen past, a link at the agent's own place, a run's ledger that does not read - is answered as the verb's own "
                + "refusal, in the code of what it met, and recorded in the log - create-agent's in the orchestrator's, as is any met before the "
                + "agent's record is read - but for a dry run's, which records nothing, and an orchestrator gone or made again meanwhile, whose refusal is "
                + "raised as it is and recorded nowhere, its log being another's (`AgentService.NotHandedOver`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic names a row's cells as one list - each a row requires, then its priority where it declares one
    /// as the last item, behind "and" - never a run of commas that reads the priority as required.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_NamesARowsCells_AsOneList_ThePriorityLast()
        => Assert.Contains(
            "A row's cells are status.txt, trigger.txt, closing.txt, cross-refs.txt and priority.txt where it declares one, each "
                + "read as write-anchor reads a cell file.",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The orchestrators topic names the five run verbs as they are typed, the one-unfinished-run rule, the codes a session
    /// ends with, and what each of the two interrupts does - the first a safe pause that starts no clock - from the code's
    /// own names and bounds.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_NamesTheRunVerbs_AndWhatEachInterruptDoes()
    {
        var result = HelpText.Of("orchestrators");
        var prose = Prose.Words(result.StandardOutput);

        foreach (var command in new[] { FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand, FlowService.PauseCommand, FlowService.StopCommand })
        {
            Assert.Contains($"  {ToolPackage.Command} {command} ", result.StandardOutput, StringComparison.Ordinal);
        }

        Assert.Contains($"  {ToolPackage.Command} list-orchestrator [<o>] [--steps] [--questions] [--json]", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            "Only one run of a repository is unfinished with work in the tree at once: a start, or a session of another run, is refused (13) "
                + "while one is, and so it is where an agent's record of another run cannot be read. "
                + "A start that cannot write the run's record, its first status or its owner is refused by that failure's code, naming "
                + "the file, with everything it had made of the run taken back, so the name is free again - or what is left said, which is "
                + "to be removed first, save a folder left empty, which the next start by that name takes over.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "done (0), failed (20, or 21 where every failure that ended it was incomplete after its retries), paused on a question (1), or "
                + "paused or stopped on request (130)",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "In the terminal a session runs in, the first Ctrl+C - and off Windows SIGTERM or a hang-up - asks the safe pause, which starts no "
                + "clock of its own: each agent still at work is asked for its handoff in its own conversation and answers within the workflow's "
                + "handoffSeconds (one that has answered already is left to that answer), and a build may take as long as it takes. The second "
                + "stops the run where it stands - a step whose runner has answered recorded stopped whatever it answered, that answer "
                + "read, what it chose and named kept or said kept nowhere, and run again at the resume; a step whose "
                + "runner does not end within 90 s is recorded stopped all the same - and the command ends within 120 s whatever is left - given "
                + "--output-logs, once it has written the zip after that, with no bound of its own, for as long as packing the run's records takes, "
                + "the run in it as the engine left it then;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("which it reads every 2 s", prose, StringComparison.Ordinal);
        Assert.Contains(
            "what it waits for - each open question with since when and its next step - its answer; its answer taken now, ending the asking, where a live "
                + "engine's advisor seeks its recommendation or a live engine is starting, which seeks every one the run owes; or, where it still owes its "
                + "recommendation, the pause's advice where a live engine's pause defers it, "
                + "the resume, which seeks it first, where no engine runs the run, and the resume once the engine has gone where it is stopping - a plan update "
                + "under way or queued",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            $"waits while the engine runs, for as long as that is, saying so every {DssHarness.Core.Waiting.Waits.SaidEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes - its own Ctrl+C ends the wait, answered with what holds of the stop as it looks - "
                + "and --now ends its process: only on this machine, and only the process its owner names by its start - a pause or a stop "
                + "asked of it before, in stop.json or handed to a session whose engine never acted on it, taken back with it at once - recorded taken back in the run's state before stop.json loses it, so one who waits on it is told --now took it back, and where the state cannot record it - it does not read, its write fails, or the run holds none yet - nothing is taken back, said so, and it stays for the run's next session - or, where the run holds no state, which no session takes up, for each asker's wait on it to take its own part back, the answer saying no session goes on with the run, as it says a resume is refused while the state, stop.json or the run's owner, which its claim reads, cannot be read or taken, or the state, which its claim writes, cannot be written, until it is mended - or is said closed where the run ended done, which whoever takes it next closes - save "
                + "where a session claimed the run between the kill and that taking back, whose it then is. A pause or a stop the engine "
                + "left before taking it, which could not be taken back, stays asked where stop.json reads (over a run that holds no state it stays in the file and asks nothing of any session) - a take-back the run's state failed said once as the state's failure, never as stop.json's, and one stop.json holds no more while the state does not read said not to be told, never taken by the engine - and the run's next session's "
                + "claim takes it: written into the run's state as handed to that session, naming it, until its engine acts on it - never said acted on before, so one whose session's start never goes on stays asked, whatever file fails, save where the run's state itself is gone and stop.json cannot take it again, which is said lost - and "
                + "applied as the session begins; one a session left handed on - its process died, it never began, or it ended before its engine acted on what its poll took - is taken up by "
                + "the next claim, which says so, and a later request joined to one standing keeps the stronger, a stop over a pause, its asker told what became of the other; "
                + "one the engine acted on is never taken a second time, the copy a failed removal left in stop.json named in the run's "
                + "state, and a request asked over that copy is a request of its own, never joined with it - each request is told by the "
                + "identity it is given as it is asked, which stop.json names with what each asker asked (parts), never by its kind or its time; and a run that ends done closes every one still asked of it, handed on or in stop.json - taken out of both and "
                + "written closed into the run's state, the asker told it was asked after the run's last step, with nothing left to pause "
                + "or stop, and told it again by every pause, stop or answer refused over the done run after it - so a done run is never paused or stopped by a request, and the claim, poll or take-back that finds one asked of it after its end closes it so; the run's state is the one record of what became of a request - decided by its identity in one place, which every reader asks - for no event of the run's log records one. "
                + "One that does not read, or cannot be removed, refuses every claim of the run until it is mended or removed; a claim that cannot write the run's state or its owner is refused by that failure's code, naming the file, what lets the run be claimed again, and the request it had handed on in the state by then, which the next claim takes up; and a pause or a stop asked where it does not read, where the run's state does not read, or where the run's owner cannot be read, ends with nothing asked, saying why once.",
            prose,
            StringComparison.Ordinal);

        // What refuses a claim, and what lets the run be claimed again, the README says in the same words.
        Assert.Contains(
            "One that does not read, or cannot be removed, refuses every claim of the run until it is mended or removed; "
                + "a claim that cannot write the run's state or its owner is refused by that failure's code, naming the file, what lets the run be claimed again, and the request it had handed on in the state by then, which the next claim takes up; "
                + "and a pause or a stop asked where it does not read, where the run's state does not read, or where the run's owner cannot be read, ends with nothing asked, saying why once.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic and the README say what a session leaves as the code has it: every session names its records,
    /// an end in order writes the run's report - one that cannot be written said after the end's words, never in its place -
    /// while a refusal inside it leaves the last session's, and a defect or a
    /// cancellation that ends it where it stands is raised unanswered - never "whichever way it ends", which only an end in
    /// order or a refusal is answered by.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_AndTheReadme_SayWhatEachWayASessionEndsLeaves()
    {
        var prose = Prose.Words(HelpText.Of("orchestrators").StandardOutput);
        var readme = Prose.Document("README.md");

        Assert.Contains(
            $"or paused or stopped on request ({HarnessExit.Cancelled}), and otherwise as what ended it - {HarnessExit.FileFailed} where a file the "
                + $"harness met failed, a full disk as it wrote the run's state, or its own memory ran out, {HarnessExit.Refused} where a refusal or a place it could not see past "
                + $"ended it, {HarnessExit.InternalError} where a defect did; a start whose declared workflow does not hold ends {HarnessExit.ConfigInvalid}, "
                + $"and one whose check of it could not run in that check's own code ({HarnessExit.ToolMissing} where git is missing for a remote use's "
                + $"fetch, {HarnessExit.CommandFailed} where the forge was not reached with nothing standing in or git failed otherwise or answered "
                + $"what does not read, {HarnessExit.FileFailed} where the scratch directory the fetch's clone is made in could not be made, "
                + $"{HarnessExit.FileFailed} where the disk would not give or write a file of the workflow cache, "
                + $"{WorkflowCache.FailedExit} where the cache's own work could not be done). A session names "
                + "each record it wrote, in text and in --json, and an end in order writes "
                + "the run's report (report.md and report.json) - one that cannot be written is said after the end's words, an end done then failed "
                + $"in that failure's own code ({HarnessExit.FileFailed} where a file failed) or, where the write met a place, refused ({HarnessExit.Refused}) - "
                + "as is an end a place brought about - and any other end keeping its own code; a refusal inside the session leaves the last session's - save a session a defect ends, "
                + "raised unanswered (logged where the session's work met it), and one a cancellation ends where it stands, raised unanswered and unlogged.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Every session names each record it wrote, in text and in `--json`, and one that ends in order writes the run's report (`report.md`, "
                + "`report.json`) - one that cannot be written is said after the end's words, an end done then failed in that failure's own code (`16` "
                + "where a file failed) or, where the write met a place, refused (`13`) - as is an end a place brought about - and any other end keeping its "
                + "own code; a refusal inside it leaves the last session's - save a session a defect ends, raised unanswered (logged where the "
                + "session's work met it), and one a cancellation ends where it stands, raised unanswered and unlogged.",
            readme,
            StringComparison.Ordinal);
        Assert.DoesNotContain("whichever way it ends", prose, StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic and the README say what list-orchestrator does with a run made again by its name as it is
    /// listed as the code has it (OrchestratorService.ListAsync): passed over by a listing of every run, a listing of it by
    /// name refused (13) as another made since - never only a run whose record is not there.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_AndTheReadme_SayARunMadeAgainAsItIsListed()
    {
        var prose = Prose.Words(HelpText.Of("orchestrators").StandardOutput);
        var readme = Prose.Document("README.md");
        const string said = "a run made again by its name as it is listed is passed over by a listing of every run, and the listing of it by name is refused (13) as another made since";

        Assert.Contains($"refused ({HarnessExit.Refused}) as one not there, never in that run's words; {said}.", prose, StringComparison.Ordinal);
        Assert.Contains($"refused (13) as one not there, never in that run's words; {said}", readme, StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic, the README and the architecture - its ask passage and its exit codes - draw the status's
    /// refusal where the code draws it (FlowService.BeforeTheModel): a run deleted, or made again by its name, before the
    /// call's facts were written refuses the status (13) as the question is, no facts said; deleted after that and before
    /// its model began, the status still exits 0 with the facts, the removal said as why no model worded them.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_TheReadme_AndTheArchitecture_SayAStatusOverARunGoneBeforeItsFacts_IsRefused()
    {
        var prose = Prose.Words(HelpText.Of("orchestrators").StandardOutput);
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "save where the run was deleted, or made again by its name, before the call's facts were written, and with them the place its reporter works in, "
                + $"which refuses the status ({HarnessExit.Refused}) as it refuses the question, no facts said; deleted after that and before its model began, the removal "
                + "is said as why no model worded them, and the status still exits 0 with the facts;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "save where the run was deleted, or made again by its name, before the call's facts were written, which refuses it (13), no facts said; deleted after that "
                + "and before its model began, the removal is said as why no model worded them, and it still exits 0 with the facts.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "save where the run was deleted, or made again by its name, before the call's facts were written - and with them the place its reporter works in - which "
                + "refuses the status (13) as it refuses the question, no facts said (deleted after that and before its model began, the removal is said as why no model "
                + "worded them, and the status still exits 0 with the facts); the person's question is refused, naming why (12 where the workflow names no reporter",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "`ask-orchestrator-status` exits `0` wherever the call's facts were written, worded by a model or not - where none worded them it says why, a run deleted "
                + "since among the whys, and the facts are still the answer - `130` where an interrupt stopped its reporter, the facts still written - and `13` where "
                + "the run was deleted, or made again by its name, before they were, no facts said",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains($"(`{nameof(FlowService)}.BeforeTheModel`, every ask's answer of the door it writes through before any model;", architecture, StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic, the README and the architecture say the output logs as the code has them: the three commands
    /// that take the option, where the zip is named, what it holds and leaves out, the refusals and their code, and the
    /// types and members the architecture names.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_TheReadme_AndTheArchitecture_SayTheOutputLogs()
    {
        const string Given = "an input's value or a person's words in it as they were given";
        var result = HelpText.Of("orchestrators");
        var prose = Prose.Words(result.StandardOutput);
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Equal([FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand], FlowOutputLogs.Commands);
        Assert.Contains($"  {ToolPackage.Command} {FlowService.RunCommand} <workflow> [--run <name>] [--input <k=v>]... [--json]{Environment.NewLine}      [--output-logs <file>]", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"  {ToolPackage.Command} {FlowService.ResumeCommand} <run> [--json] [--output-logs <file>]", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("      [--again] [--json] [--output-logs <file>]", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            "Output logs. run-orchestrator, resume-orchestrator and answer-orchestrator given --output-logs <file> write one zip at <file> - read "
                + "from the directory the shell stands in - holding everything needed to understand the run and to put right what it met; given "
                + "none, they write none, and no configuration key asks for it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("the last line naming them (outputLogs: <file>) and records.outputLogs in --json.", prose, StringComparison.Ordinal);
        Assert.Contains(
            "A path that is a directory, inside .orchestrators/, inside the repository's main checkout or one of its agents' trees where that tree does not "
                + "ignore it - git's ignore rules read as a status reads them, a path the tree tracks never ignored: the zip would be one of the tree's "
                + "uncommitted files, handed to every agent a run of it makes - or below a file is refused (13) before anything runs, nothing started; one "
                + "no file can be at - text the platform cannot express, a name the system takes no file by, a link on its way that leads round, found "
                + "by the harness's own walk of the links on every system - is a usage error (10), as for every option naming a file; one "
                + "whose way could not be looked at or whose directory could not be made ends in the code of a file failure the harness met (16), and one "
                + "git could not say a tree holds unignored in the code of what git met, nothing started either; any other work tree, another project's, "
                + "a worktree of a bare repository or a repository at the home, is none a run hands "
                + "or folds from, and takes the zip.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("The zip holds run/ - the run's whole directory, its folders kept - config.json, the configuration the run was read with, and manifest.json,", prose, StringComparison.Ordinal);
        Assert.Contains(
            "Left out, each named: every link and junction, never followed, for one could lead outside the run; every key store and dotenv file at any depth, "
                + "each copy the run keeps of one by its digest alone - one an agent was handed, or a side of one an agent changed itself - and each "
                + "copy kept so that no readable record names, a copy an agent was handed no seed of it that reads names or a side of a change, for it "
                + "may be one; the run's temp/;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "the run's temp/; a reporter's and an analyst's Claude Code temp in its call's directory (asks/*/claude-tmp/, analysis/*/claude-tmp/); "
                + "the caches of its codebase graph made again from the tree (graph/graph.json, graph/graph.journal.jsonl, graph/symbols.jsonl, "
                + "graph/symbols.journal.jsonl, graph/lookups, graph/extracts, graph/extracts-unread, graph/views, graph/views.json, graph/views.journal.jsonl, "
                + "graph/resolved); and each agent's worktree, which is outside the run.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Every byte of it is held to the mask this command built as it read the configuration and those its sessions kept the run's records through, never built again at the end - every secret "
                + "the configuration appoints that the key slot answers, as the command and each session began; every form each web-search key a step was given is sent in; "
                + "and every gh login token a step came to hold - each masked as itself and as its bytes in UTF-8 and in UTF-16 of either byte order, the "
                + "configuration, the command line and the output among it. A resumed run's zip is masked by this command's masks alone: an earlier "
                + "session's records were masked as they were written, but a file it kept as it came may hold a secret since rotated out of the slot or "
                + "taken out of the configuration, for nothing derived from a secret is kept from one session to the next. Where no mask could be built - "
                + "the key slot does not read, the configuration's providers do not resolve - every place the run's layout marks as holding what no mask was "
                + "applied to is left out whole, each named with why, and so are the command's output and what the run's questions ask in the manifest, whose "
                + "command line is masked of every --input value and --text: logs/ (each agent's Claude transcripts, copied as they are, and what each command "
                + $"answered, {Given}), work/ (each agent's scratch and task files), plans/ (the plans, "
                + "the orchestrator's and each agent's), inputs/ (the files the run's file inputs were given, copied), artifacts/ (the run's artifacts), "
                + "committed/ (each commit's .harness-config the run's leg tools read, as git held it), remote-workflows/ (the remote workflows' files, as they were fetched), changes/contents/ (both sides of each file an agent changed "
                + "itself, as its trees held them), agents/*/shared/ (the bytes of each file an agent was handed from "
                + "the main tree), agents/*/rows/ (the anchor rows an agent files), agents/*/evidence/ (what an agent's worktree's evidence roots held, "
                + "copied), agents/*/sessions/ (an agent's conversations with an API client, the provider's messages as they came), "
                + string.Join(", ", new[]
                {
                    ("children/", "what each step ran"), ("flow.json", "the run's state"), ("steps.jsonl", "every step"), ("steps.json", "every step"),
                    ("events.jsonl", "what happened"), ("events.json", "what happened"), ("workflow.json", "how the workflow stands"), ("workflow-plan.jsonl", "the plan"),
                    ("questions.jsonl", "the questions"), ("questions.json", "the questions"), ("updates.jsonl", "the updates"), ("updates.json", "the updates"), ("notes.jsonl", "the notes"),
                    ("inbox.json", "what was handed to the engine"), ("pre-existing-issues.jsonl", "the older issues"), ("pre-existing-issues.json", "the older issues"),
                    ("report.md", "the report"), ("report.json", "the report"),
                }.Select(place => $"{place.Item1} ({place.Item2}, {Given})"))
                + "; and in each attempt's "
                + "directory (steps/*/, agents/*/steps/*/, steps/*/advice/*/, agents/*/steps/*/advice/*/, asks/*/, analysis/*/): logs/ (each red leg's "
                + "phase log and each red CI job's log, copied, and, of each red check, the digest whole and what its entry hands a step its policy keeps from the log), measures/*/logs/ (each red leg's phase log a measure call kept), listings/*/logs/ (each red leg's phase log a list_tests call kept), builds/*/logs/ "
                + "(each red leg's phase log a build_leg call kept), runner-runs/*/logs/ (each red leg's phase log a run_runner call kept), handed/ (what the "
                + "attempt's agent was handed to read: its skills, and the copies its continuation record names), work/ (a side agent's work directory), "
                + "sessions/ (a side agent's conversations with an API client, the provider's messages as they came), "
                + $"{Path.GetRelativePath(".", DssHarness.Core.Agents.AgentCallRecords.ResultFile(".", DssHarness.Core.Agents.Runtime.KeptResults.ContinuationId)).Replace('\\', '/')} "
                + "(the continuation record, which quotes red legs' lines as they came), "
                + string.Join(", ", new[]
                {
                    ("step.json", "the step's own record"), ("output.json", "the step's output"), ("ledger.json", "what the step ran"), ("told.jsonl", "what the step was told"),
                    ("commit-message.txt", "the commit's message"), ("pull-request-body.md", "the pull request's text"), ("ask.json", "what was asked of the run"),
                }.Select(place => $"{place.Item1} ({place.Item2}, {Given})"))
                + ".",
            prose,
            StringComparison.Ordinal);

        // Every place the layout marks is named where the README lists them: the help and the README say the one set.
        foreach (var place in OrchestratorLayout.RunPlacesKeptAsTheyCame.Concat(OrchestratorLayout.AttemptPlacesKeptAsTheyCame))
        {
            var names = place.Path.Split('/');
            var said = place.IsFile ? names.Length == 1 ? $"`{names[0]}`" : $"`{names[0]}/`" : names[^1] == "*" ? $"`{place.Path}/`" : $"`{names[^1]}/`";

            Assert.Contains(said, readme, StringComparison.Ordinal);
        }
        Assert.Contains(
            "A zip that could not be written is said in its place and named nowhere, and the command's code stands - save a defect of this "
                + "tool's, which ends it as one does (70). A command line the parser refuses writes none, for no command began.",
            prose,
            StringComparison.Ordinal);

        foreach (var row in new[]
        {
            "| `run-orchestrator <workflow> [--run <name>] [--input k=v]... [--json] [--output-logs <file>]` |",
            "| `resume-orchestrator <run> [--json] [--output-logs <file>]` |",
            "| `answer-orchestrator <run> [<answer>] [--question <id>] [--text <text> \\| --text-file <file>] [--again] [--json] [--output-logs <file>]` |",
        })
        {
            Assert.Contains(row, readme, StringComparison.Ordinal);
        }

        Assert.Contains(
            $"Given `{FlowOutputLogs.Option} <file>` - and only then: no configuration key asks for it - each of the three writes one zip at `<file>`, read "
                + "from the directory the shell stands in,",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            $"`{FlowOutputLogs.RunFolder}/`, the run's whole directory with its folders kept; `{FlowOutputLogs.ConfigName}`, the configuration the run "
                + $"was read with; and `{FlowOutputLogs.ManifestName}`, the place to start reading",
            readme,
            StringComparison.Ordinal);
        Assert.Contains($"it is named in the text (`{FlowOutputLogs.Record}: <file>`) and in `--json` (`{FlowReports.RecordsMember}.{FlowOutputLogs.Record}`).", readme, StringComparison.Ordinal);
        Assert.Contains(
            $"A path that is a directory, inside `{HarnessLayout.OrchestratorsDirectoryName}/`, inside the repository's main checkout or one of its agents' "
                + $"trees where that tree does not ignore it - it would be handed to the run's agents as uncommitted state - or below a file is refused "
                + $"({HarnessExit.Refused}) before anything runs; one no file can be at - text the platform cannot express, a name the system takes no file "
                + $"by, a link on its way that leads round, found by the harness's own walk of the links on every system - is a usage error "
                + $"({HarnessExit.UsageError}), as for every option naming a file; one whose way "
                + $"could not be looked at or whose directory could not be made ends in the code of a file failure the harness met ({HarnessExit.FileFailed}),",
            readme,
            StringComparison.Ordinal);

        Assert.Contains($"A session's output logs are one Core service, `{nameof(FlowOutputLogs)}`,", architecture, StringComparison.Ordinal);

        foreach (var named in new[]
        {
            $"`{nameof(DssHarness.Core.Application.SessionOptions)}.{nameof(DssHarness.Core.Application.SessionOptions.OutputLogs)}`, an `{nameof(DssHarness.Core.Application.OutputLogsRequest)}`",
            $"(`{nameof(DssHarness.Core.Application.CommandSession)}`)",
            $"`{nameof(IFileSystem)}.{nameof(IFileSystem.WriteAtomic)}`",
            $"(`{nameof(FlowRunReached)}`)",
            $"`{nameof(CapturedHarnessOutput)}`",
            $"`{nameof(OutputCapture)}`",
            $"(`{nameof(IFileSystem)}.{nameof(IFileSystem.Hold)}`, `{nameof(HeldDirectory)}`)",
            $"(`{nameof(FlowOutputLogs)}.{nameof(FlowOutputLogs.GraphCaches)}`)",
            $"(`{nameof(ReasonLaunch)}.{nameof(ReasonLaunch.Mask)}`)",
            $"(`{nameof(SessionMasks)}`, an owner of the engine's session)",
            $"`{nameof(FlowRunReached)}`, whose `{nameof(FlowRunReached.Masks)}` the zip reads",
            $"(`{nameof(GrowingMask)}`)",
            $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.IsKeptAsItCame)}`)",
            $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.RunPlacesKeptAsTheyCame)}`",
            $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.AttemptDirectories)}`:",
            $"`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.AttemptPlacesKeptAsTheyCame)}`",
            "this command's masks alone: a resumed run's zip holds the records of earlier sessions too",
            $"(`{nameof(IGitClient)}.{nameof(IGitClient.IsIgnoredAsync)}`)",
            $"`{nameof(ActionValues)}.{nameof(ActionValues.ReadByteForByte)}`",
            $"(`{nameof(ILineMask)}.{nameof(ILineMask.Cut)}`)",
            $"(`{nameof(DssHarness.Core.Application.IDocumentFacts)}`)",
            $"(`{FlowOutputLogs.Record}: <file>`) and `{FlowReports.RecordsMember}.{FlowOutputLogs.Record}`",
        })
        {
            Assert.Contains(named, architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>Each of the three commands that take the option says it in its own help.</summary>
    [Theory]
    [InlineData(FlowService.RunCommand)]
    [InlineData(FlowService.ResumeCommand)]
    [InlineData(FlowService.AnswerCommand)]
    public async Task EachCommandThatTakesTheOutputLogs_SaysItInItsOwnHelp(string command)
    {
        var result = await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(
            "--output-logs <file> Write one zip at <file> holding everything needed to understand the run and to put right what it met: the "
                + "run's whole directory, the configuration it was read with and manifest.json - what was run, how it ended and why, its open "
                + "questions and this command's own output - rewritten whole at every end, refused or not, and named in the text and in --json. "
                + "Read relative to the directory the shell stands in.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Each command's own description says what it does to the copies a tree keeps, and list-orchestrator's --json the
    /// listing it prints - never the outcome of an --apply it does not have.
    /// </summary>
    [Theory]
    [InlineData("list-orchestrator", "--json Print the listing as one JSON document.")]
    [InlineData("fold-agent", "--json Print the outcome as one JSON document, the whole of standard output:")]
    [InlineData("delete-worktree", "and the copies kept in each - the mutation workers in .m, and on this machine the leg copies in .legs and the copies hosts keep that lie in it;")]
    [InlineData("clean", "and the copies of its tree it works in on this machine (.legs), wherever the leg runs,")]
    [InlineData("clean", "remove nothing, and exit as the clean would: 13 where a run holds the leg, a sweep its workers or a run its copy.")]
    public async Task EachCommandsOwnHelp_SaysWhatItDoesToCopies_AndWhatItsJsonPrints(string command, string expected)
    {
        var result = await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(expected, Prose.Words(result.StandardOutput), StringComparison.Ordinal);
    }

    /// <summary>
    /// delete-orchestrator's --delete-evidence names everything it lets go with the orchestrator - its agents' evidence,
    /// transcripts, steps and sessions, the run's own steps and report, and each record of a step's child its sweep would
    /// leave as it is - since the deletion refuses over each of them otherwise. Red where the option leaves the run's own
    /// records or the child records out (DeleteOrchestratorCommand's --delete-evidence).
    /// </summary>
    [Fact]
    public async Task DeleteOrchestratorsDeleteEvidence_NamesTheChildRecordsItLetsGo()
    {
        var result = await CliRunner.RunAsync([OrchestratorService.DeleteCommand, "--help"], TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(
            "--delete-evidence Delete the evidence, transcripts, steps and sessions its agents kept with it, the run's own steps and "
                + "report, and each record of a step's child its sweep would leave as it is, which it refuses to delete otherwise.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// stop-orchestrator's --now says it ends what the engine's steps left running with the engine, by kind, and takes back
    /// a pause or a stop asked of it before.
    /// </summary>
    [Fact]
    public async Task StopOrchestratorsNow_SaysWhatItsStepsLeftRunningIsEndedWithIt()
    {
        var result = await CliRunner.RunAsync([FlowService.StopCommand, "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            "End the engine's process and all it started, without asking it - only an engine of this machine, and only the process "
                + "its owner names by its start: for an engine that no longer answers. What its steps left running - a contained "
                + "child's session, the process group of what its legs started - is ended with it, and a pause or a stop asked of it before "
                + "is taken back.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic names every orchestrator and agent command, what an orchestrator keeps where - the copy a
    /// sweep step runs on among it - and that deleting an agent is never forced.
    /// </summary>
    [Fact]
    public async Task OrchestratorsTopic_NamesEveryCommand_WhatIsKeptWhere_AndThatDeletingIsNeverForced()
    {
        var result = HelpText.Of("agents");
        var text = Prose.Words(result.StandardOutput);


        foreach (var command in new[] { "create-orchestrator", "delete-orchestrator", "list-orchestrator", "create-agent", "seed-agent", "refresh-agent", "rebase-agent", "fold-agent", "delete-agent" })
        {
            Assert.Contains($"  {ToolPackage.Command} {command} ", result.StandardOutput, StringComparison.Ordinal);
        }

        Assert.Contains("agents/<agent>/seed.json", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("agents/<agent>/shared/<sha256>", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("the bytes of each file it shares, kept to merge from", text, StringComparison.Ordinal);
        Assert.Contains(
            "temp/<launch>-claude-tmp/ the temporary directory of a claude-code launch's own process where a mechanism holds it - a "
                + "reporter's or an analyst's apart, kept in its call's own directory - one "
                + "directory a launch, named by a hash of the launch's own directory - made by its client, its TMPDIR and its "
                + "CLAUDE_CODE_TMPDIR, its /tmp under bubblewrap - held for the run's life and never in the user's own places; taken away whole with the run's directory",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.StartsWith(DssHarness.Core.Orchestration.Flow.SweepStepRunner.CopyPrefix, Path.GetFileName(new OrchestratorLayout("r1", Path.GetTempPath()).SweepCopy("sweep")), StringComparison.Ordinal);
        Assert.Contains(
            $"temp/{DssHarness.Core.Orchestration.Flow.SweepStepRunner.CopyPrefix}<step-key>/ "
                + "the copy a check-mutations step sweeps its arms on: a repository of its own at the commit its base names, borrowing this checkout's objects as an agent's tree does, the item's own newest where it "
                + "names the item, made as the step starts and taken away as its legs end, however they end, both under the main tree's write "
                + "lock; one an earlier attempt of the step left - a stop, a pause or a crash - taken away as it runs again, and made again "
                + "where it was: under the step's dotted instance id where an earlier release left it there",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "artifacts/ the run's artifacts, made with the run and kept for its life: read and copied wherever they are asked for while it "
                + "runs, and taken away with the run's directory",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "committed/<digest>/ each commit's .harness-config the run's leg tool calls read and run_runner offers from, one copy for each "
                + "address of it - a digest of what it holds and of the build of the tool that writes it: written once, by the first call whose "
                + "commit holds it, into a part beside it moved "
                + "into place whole, and read by every call after it - so a build is handed one path while that directory is unchanged - never "
                + "rewritten, its files read-only, so no one edits it, and handed to no step - read by the tool, and by a build it hands a CMake "
                + "toolchain's file or a value of its host's env there; a step whose program, start, word or env value lies in "
                + "it started at, in and handed a copy of the call's own in the call's records, made from what the commit wrote; kept for the "
                + "run's life and taken away with the run's directory",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "Every command that writes an agent's records names where they are on each way out once it has: its record, its seed, the directory "
            + "of the bytes it shares where it keeps any, and the rows its folds applied - each that is there.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "--settled <path> names a path you reconciled in the main tree by hand: once the rest is written, the main tree's copy - a file, or its "
            + "absence - is handed to the agent, over only what was weighed there, and recorded as shared, so its next fold starts from the "
            + "reconciliation.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "one only the agent changed is refused, since nothing was reconciled there and handing the main tree's copy would undo its change. It "
            + "is not a --force.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("put back as the main tree's HEAD holds it included", text, StringComparison.Ordinal);
        Assert.Contains($"  {ToolPackage.Command} refresh-agent <o> <a> [<path>... | --all] [--except <path>]...", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("      [--stale <path>]... [--merge <path>]... [--apply]", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            "--stale <path>, once for each, says its copy is not the agent's work and hands it the main tree's - taken only where the agent's copy, "
            + "as git would store it, is a blob the main tree's history held at that path, in any commit of its whole history that "
            + "changed it, and refused otherwise, nothing copied, as is one naming a path the agent holds no file at. The refusal over the agent's "
            + "changes names each such copy with the commit whose bytes it holds, and the arguments that hand them. It reaches a path the main tree did not move as well - a copy put back by hand to an older "
            + "version - and one naming a path the agent holds as the main tree does is let stand.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A path the agent changed that the main tree moved too, each holding a file there, is weighed in full as a fold weighs one: the refusal "
            + "says beside it what a three-way merge of the two gives - from what the agent last shared, or its base - shows the conflicts, and names "
            + "the arguments that take the clean ones. Two such paths that differ in case alone, one file in the agent's worktree, are weighed once: "
            + "under the name the main tree's git gives the file, from the base's file found in any case, whatever core.ignorecase says. "
            + "A fold weighs the two once too, and its --merge and --settled, and a refresh's --merge, take either name. "
            + "--merge <path>, once for each, takes a clean merge: written into the agent's worktree as its "
            + "change, for its fold to write, and the path recorded as handed the main tree's copy, which the merge descends from. It is never taken "
            + "unasked, and a clean textual merge proves nothing about the program; one naming no path under the paths refreshed is refused as a "
            + "misspelling, and one naming a path with nothing left to merge is let stand. The arm registry both changed is merged by arm, unasked, "
            + "and taken where the result reads as a registry of the worktree as the refresh leaves it; one that does not, or that conflicts, is "
            + "among the agent's changes, and a --merge naming it or an anchor registry is refused. A path named by two of --except, --stale and "
            + $"--merge is a usage error, exit {HarnessExit.UsageError}.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("the anchor registries' directory where none are, and anywhere in the tree with --all, which takes no path beside it", text, StringComparison.Ordinal);
        Assert.Contains(
            "A refresh refused over the agent's changes names every path it changed, and the arguments that leave them: --except <path>, once for "
            + "each, hands it every other path and leaves that one as the agent changed it, its own work for its fold to weigh against what the main "
            + "tree holds - said in the report, never silently; it is not a --force, nothing is left out that nobody named, and one naming a path "
            + "the refresh would not have refused is refused, nothing copied.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("refuses the move, nothing changed, unless --settled <path> names it", text, StringComparison.Ordinal);
        Assert.Contains(
            $"a move that stopped part way, exit {HarnessExit.Incomplete}, is finished where it was going by running it again - the command its "
            + "last words name, with every option the move was given - what it wrote held as the new base holds it, and every other command "
            + "refuses the agent until then, naming that same command. One a place the harness cannot look into stopped ends "
            + $"{HarnessExit.Refused} instead, naming the place, beside the same words.",
            text,
            StringComparison.Ordinal);
        Assert.Contains($"  {ToolPackage.Command} rebase-agent <o> <a> [--apply] [--json] [--merge <path>]... [--settled <path>]...", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            "Where a three-way merge of the two is clean - git's, from what the old base held, of the new base's version and the agent's - "
            + "--merge <path>, once for each, writes it into the agent's worktree as its own change on the new base, whether it can be run merged "
            + "with its content: it is never taken unasked, and a clean textual merge proves nothing about the program. Nothing is recorded for it: "
            + "its fold weighs it against the new base. The refusal says what a merge of each such path gives, and names the command that takes the "
            + "clean ones.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("a file turned into a directory, or a directory into a file or a submodule's entry - and its own changes", text, StringComparison.Ordinal);
        Assert.Contains("never forced, and its evidence check kept, so a file written late stops it", text, StringComparison.Ordinal);
        Assert.Contains("a file changed or new since is work, left for you", text, StringComparison.Ordinal);
        Assert.Contains("one not found is said, and one found and not kept stops it before anything is closed", text, StringComparison.Ordinal);
        Assert.Contains("A path this process cannot look at is never read as absent: the fold fails, nothing written.", text, StringComparison.Ordinal);
        Assert.Contains(
            "It removes the record, then the mark of its deletion beside it, last, so one that stops part way finishes when run again; a link at its "
            + "agents' directory, or at an agent's in it, is no agent, wherever it leads - another orchestrator's agent among it - and nothing it leads to is "
            + "listed, read, counted or swept: it goes as itself, named among what went - while every command "
            + "on one agent by its name and resume-orchestrator refuse it (13), naming it and where it leads, nothing read, written or run through it, as a "
            + "run naming its next agent does one at the agents' directory or at the name it would give (one at another agent's name keeps that name) - and "
            + "a link at its own directory refuses it (13), saying where it leads, before anything is read, marked or swept, nothing changed; once it has "
            + "passed every refusal it marks the run as "
            + $"being deleted before anything goes - its reading agents' trees included - in a file beside the record, {OrchestratorLayout.DeletionMarkFileName}, which it removes "
            + "after the record and no released build reads, the record keeping its shape - so from then on the run reads as gone to every command - a "
            + "listing passes it over, and a read or a "
            + "write of it is refused (13) as being deleted - and a deletion stopped part way leaves it so until run again, which finishes it with "
            + "nothing asked again - a copy a host still keeps of a reading agent's tree gone by then is removed, or named and the deletion unfinished, each reading agent's tree asked whatever stopped another's and what each said printed - the evidence going as that deletion decided - a mark there that does not read is a deletion begun all the same, "
            + "said naming it, whose finish asks every refusal a first deletion asks, each naming the mark and that, where no deletion of the run began, removing it reopens the run, the evidence going as its own --delete-evidence decides, and one that could not be read at all fails every command on the run, a listing of it by its name among them (16), nothing changed, while a listing of every run names it beside the others and a first graph sync seeds nothing from it; "
            + "a record there that does not read, or could not be read at all, beside a mark is never read as being deleted: every command fails "
            + "in the record's own code (13, or 16), nothing changed, naming the mark - and why, where it does not read either - and the way on, "
            + "the mark's own failure (16) said beside the record's where the mark could not be read at all, whose way on lets this process read the mark first - mend the record, or, where the "
            + "folder holds nothing but the two, remove it, and delete-orchestrator then finishes; a folder it emptied and could not remove stands empty, or holds nothing but that mark, which is no orchestrator, no run and no agent: run again it "
            + "removes it, and a start of a run by that name, or create-orchestrator, takes it over, removing the mark first; a mark that reads marks only the "
            + "record it was put down for.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "a file no released build reads, so the record keeps the shape a released build reads; the file it removes last, after the record, so a run being deleted reads as gone",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "once it passes every refusal it marks the run as being deleted before anything goes - its reading agents' trees included - in a file "
            + $"beside the record, `{OrchestratorLayout.DeletionMarkFileName}`, which it removes after the record and no released build reads, the record keeping its shape - so the "
            + "run reads as gone to every command from "
            + "then on - passed over by a listing, a read or a write of it refused (13) as being deleted - and a deletion stopped part way - each reading "
            + "agent's tree asked whatever stopped another's, what each said printed - leaves it so "
            + "until run again, which finishes it, the evidence going as that deletion decided - a mark there that does not read is a deletion begun "
            + "all the same, said naming it, whose finish asks every refusal a first deletion asks, each naming the mark and that, where no deletion of the run began, removing it reopens the run, the evidence going as its own `--delete-evidence` "
            + "decides, and one that could not be read at all fails every command on the run, a listing of it by its name among them (16), nothing changed, while a listing of every run names it beside the others and a first graph sync seeds nothing from it; a record there that does not read, or could not be read "
            + "at all, beside a mark is never read as being deleted: every command fails in the record's own code (13, or 16), nothing changed, "
            + "naming the mark - and why, where it does not read either - and the way on, the mark's own failure (16) said beside the record's where the "
            + "mark could not be read at all, whose way on lets this process read the mark first - mend the record, or, where the folder holds nothing but the two, remove it, and "
            + "`delete-orchestrator` then finishes;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains("It is refused (13), nothing changed, while another command reads the run's codebase graph ('query-codebase-graph').", text, StringComparison.Ordinal);
        Assert.Contains(
            "the status its facts and 0 (130 for an interrupt; 13 where the raise carries a place the harness cannot look into, named after them), the question "
            + "refused in the raise's own code, such a place named after it",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "the status its facts and 0 (130 for an interrupt; 13 where the raise carries a place the harness cannot look into, named after them), the question "
            + "refused in the raise's own code, such a place named after it",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains("Seeding again hands besides every path the main tree holds otherwise than the agent shares it, committed or not.", text, StringComparison.Ordinal);
        Assert.Contains(
            "a symbolic link the main tree committed is named and never handed, and so is a submodule's entry. A file the main tree turned into a "
            + "directory, or a directory it turned into a file, is handed as git holds it: what goes is removed first, then what comes is copied.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "and records them as handed to it, so its fold leaves them out; one the agent already holds as the main tree does is recorded as shared - "
            + "listed, and written only with --apply - so its record says what it holds;",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "refuses the hand-over, forced or not, naming each: copied, it would write over them, or through the link out of its worktree. A file of "
            + "the agent's written after it was weighed is never written over or removed by either, forced or not: the hand-over stops there, exit "
            + $"{HarnessExit.Incomplete}, naming it, and run again weighs it anew - seed-agent without --force, which would write over the file that stopped it. A place the harness cannot look into stops a hand-over or a "
            + $"merge there too, what it handed and merged recorded in the seed, exit {HarnessExit.Refused}, naming the place. Neither "
            + "hands anything while a move of the agent's base stands stopped part way, or its HEAD is off its base. Both say when the agent's base "
            + "is not the main tree's HEAD. A path named otherwise than in UTF-8, committed or not, refuses any hand-over, naming it as git quotes it: "
            + "no file opens here by such a name.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "or anything of its own where the main tree committed a file, ignored or staged included - refuses the move",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A file it made that is the very file the main tree committed there - the same content as git compares it, and the same mode where git "
            + "trusts one - is no such change: it is listed as held as the new base holds it already, and nothing is written.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "a file or a link where the new base holds a directory, and what it keeps - its own, settled or shared - in a directory where the new "
            + "base holds a file, or a submodule's entry that would hide it from git",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "Only such a move is ever finished, and only from its base or where it goes: a HEAD moved by hand - back, forward or beside its base - "
            + "or naming no commit is never taken for one, and each command refuses it, saying how to put it back; a commit made inside the agent "
            + "is said to be one, and where git cannot say which a HEAD is, each says so and fails, never guessing.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "deleted, removed first, with the directories that leaves empty, so a file it turned into a directory, or a directory into a file, "
            + "makes room for what replaced it",
            text,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says that delete-orchestrator refuses while a directory below the orchestrator's holds a
    /// .git of its own that git records no worktree at, as it does while a worktree is left there, and that an agent that
    /// only reads never stands in its way, its tree removed as delete-agent removes it; that what --delete-evidence guards
    /// takes in the run's own steps and report; and that nothing is written of one gone.
    /// </summary>
    [Fact]
    public async Task OrchestratorsTopic_SaysDeleteOrchestratorRefuses_WhileADirectoryGitRecordsNoWorktreeAtIsBelowIt()
    {
        var result = HelpText.Of("agents");

        Assert.Contains(
            "delete-orchestrator deletes the orchestrator once every agent of it whose work is folded is deleted and no worktree "
                + "but a live read-only agent's is left below its directory, nor any directory holding a .git of its own that git "
                + $"records no worktree at - until then it refuses ({HarnessExit.Refused}), naming each - and the evidence, "
                + "transcripts, steps and sessions its agents kept, whatever their kind or state, and the run's own steps and report, "
                + "only with --delete-evidence; an agent's folder that holds no agent.json - a crash or a full disk left it before the "
                + "record - names no agent, stands in the way of nothing and goes with it, said, and delete-agent takes such a folder "
                + $"away alone, refused ({HarnessExit.Refused}), nothing changed, while a live engine owns the run, where a tree stands at the agent's "
                + "place, or where it keeps any of what --delete-evidence guards; an "
                + "agent that only reads holds nothing but records and its tree, which is removed as delete-agent removes it, nothing "
                + "folded, and goes with it, deleted or not; what the run's agents downloaded, in .downloads/<run>-<start>/ of the main checkout, stays, and "
                + "the deletion names it; and a run's codebase graph - made from the tree, and made again whenever asked - "
                + "goes with it and is never counted among what --delete-evidence guards, as does a copy of a commit a run's sweep made "
                + "in its directory and was cut off before taking away, git's record of it with it, and each step's "
                + $"{OrchestratorLayout.ChildrenDirectoryName}/, the records of what its children lead, which the sweep reads - save one "
                + "its sweep would leave as it is, nothing it names ended from here (one that does not read, one whose owner is another "
                + "system's or machine's, one this system ends nothing of), which it reads, acting on nothing, before any session is "
                + $"ended, and which goes only with --delete-evidence, refused ({HarnessExit.Refused}) naming each until then.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"{FlowQuestions.Keep} leaves the item as it is, which is what is recommended; {FlowQuestions.Mine} has your way carried out all the same, the reason against it kept in the report; "
                + "and an idea in your own words is judged as your first was. The question is the run's own and no configuration answers it: no step waits for it but the one amend.before names, "
                + "which begins the run's end, so nothing is committed at the end, pushed or put in a pull request before you decide. What you answer is taken as an "
                + "amendment given at that moment, against the item as it then stands, built and folded work included, and a round it needs is opened for it even where amend.maxAddedIterations is spent.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"the run asks (`{FlowQuestions.Disagreement}`), saying why, by which place in the code, and what each way takes in days: `{FlowQuestions.Keep}` leaves the item as it is, `{FlowQuestions.Mine}` has the person's way carried out all the same,",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        // Who weighs an idea typed to one, and when: the step that plans an update, once a session goes on.
        Assert.Contains(
            $"The advisor weighs it - of a person's disagreement with a work item, {FlowAnswerDoes.WhoWeighs(FlowQuestions.Disagreement)} - over the code and the run's record:",
            Prose.Words(HelpText.Of("workflows").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"one typed while the run pauses, once the pause is complete - but one typed to a person's disagreement with a work item waits for {FlowService.ResumeCommand}, for a paused run plans nothing;",
            Prose.Words(HelpText.Of("workflows").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"an idea {FlowAnswerDoes.WhoWeighs("pause")} - of a disagreement with a work item, {FlowAnswerDoes.WhoWeighs(FlowQuestions.Disagreement)} - weighs before the run goes on by it:",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"once the pause is complete - but one typed to a disagreement with a work item waits for `{FlowService.ResumeCommand}`, for a paused run plans nothing.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"save one typed to a person's disagreement with a work item, which is a plan update, judged by the step that plans one (`{nameof(FlowAnswerDoes)}.{nameof(FlowAnswerDoes.WhoWeighs)}`, `FlowCoordinator.WeighTheIdeas`), recorded as it is typed and so planned in the order given, and never while the run pauses: typed then, it waits for the session that goes on.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"The person is asked by a question of the run's own (`{FlowQuestions.Disagreement}`: `{FlowQuestions.Keep}`, `{FlowQuestions.Mine}`, an idea, `abort`), which hangs on no step and no configuration answers; the step `amend.before` names waits for its answer (`{nameof(FlowWaits)}.{nameof(FlowWaits.Answer)}`), and so everything after it.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Nothing is written of an orchestrator that is gone, and no command brings its directory back: a pause, a stop, an "
                + $"answer or an amendment that comes too late is refused ({HarnessExit.Refused}), nothing asked or handed over, one waited on says the "
                + "run was deleted and the request went with it, and a command that ends over it keeps its answer and its code - but a "
                + "refusal in the words of the run's own records (its definition, state, updates or questions, what is asked of its "
                + "engine in 'stop.json' or handed to it in its inbox; not a write's failure or an owner's), which is said as the run gone - and reads and names nothing of the run - no record, no advice, no log line, never the status, questions or spend of "
                + "another made by its name - save where the run goes as the end writes its line, which is then said not taken.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "and reads and names nothing of the run - no record, no advice, no log line, never the status, questions or spend of "
                + "another made by its name - save where the run goes as the end writes its line, which is then said not taken;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "never the status, questions or spend of another run made by its name - save where the run goes as the end writes its "
                + "line, which is then said not taken - and its",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says what an agent that only reads is to the verbs a person types: its tree made as every
    /// agent's is, brought to the main checkout's HEAD as each of its steps starts by a forced checkout and a clean of what
    /// git does not track, never folded; a record naming no tree given one; never open, so the limit leaves it out;
    /// nothing recorded of it when create-agent runs again; no session, --session beside --reads-only refused; a deletion
    /// that removes its tree, saying what has nothing to act on.
    /// </summary>
    [Fact]
    public async Task OrchestratorsTopic_SaysWhatTheVerbsDoWithAnAgentThatOnlyReads()
    {
        var text = Prose.Words(HelpText.Of("agents").StandardOutput);

        foreach (var said in new[]
        {
            "An agent can also be made to only read (create-agent --reads-only): the engine makes one for a read-only reason "
                + "step, and a person has no use for one by hand. Its tree is made as every agent's is, at the main checkout's "
                + "HEAD, and as each of its steps starts the engine brings it to the main checkout's HEAD then, or to the commit the "
                + "step names (commit, 'help workflows') - a forced detached "
                + "checkout of that commit and a clean of every file git does not track, ignored ones included - so whatever it "
                + "wrote there before is gone; it may write its tree and its work directory, and nothing it writes is ever folded, "
                + "committed or pushed. A record an older tool wrote, naming no tree, is given one as its next step starts.",
            "It records no session - --session beside --reads-only is a usage error - and delete-agent removes its tree, folding "
                + "nothing and looking for no transcript, and marks it deleted; --discard-uncommitted and the allowances have "
                + "nothing to act on there, and it says so.",
            "create-agent <o> <a> --model <id> [--empty | --reads-only] [--session <id>]",
            $"--parallel, {OrchestratorRecord.DefaultParallel} unless given, is the most open agents at once - every agent with a "
                + "worktree not yet deleted, and every worktree git lists below the orchestrator's directory: create-agent refuses "
                + "the next, naming them, and list-orchestrator counts them. An agent that only reads is never open, its tree "
                + "listed or not. Run again, create-orchestrator changes only the limit and the session, and create-agent records "
                + "only the session, and nothing of an agent that only reads;",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }

    /// <summary>The orchestrators topic says where a run starts from, and which steps are served so far.</summary>
    [Fact]
    public void OrchestratorsTopic_SaysWhereARunStartsFrom_AndWhichStepsAreServed()
    {
        var orchestrators = Prose.Words(HelpText.Of("orchestrators").StandardOutput);

        Assert.Contains(
            "A run starts from the main checkout's HEAD on a branch of its own, and records that commit and branch: it is refused (13), having made nothing, where HEAD is detached, where the checkout is on the branch the run's pull request is opened against - the pull-request step's base, filled from the run's inputs and its name, else the remote's default branch - where a merge is under way, and where changes are staged. Where the repository has a remote and neither base can be told, the start says so, its branch held to none.",
            orchestrators,
            StringComparison.Ordinal);
        Assert.Contains(
            "The steps served so far are orient, graphify-codebase, validate-plan, create-agent, reason, build, test, run, check-mutations, shard-form, anchor-balance, anchor-citations, class-closure, route-findings, review-delta, ci-read, ci-wait, fold, delete-agent, refresh, rebase, commit, push, pull-request ('dssharness help workflows'): a step of any other type fails, saying no runner serves its type.",
            orchestrators,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says what a run's report says of the run itself - its sessions and each of the times the
    /// report computes, the wall, the active and the paused, beside its wait for a person and its budget - so a reader
    /// knows which times the report holds and what each one counts.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysTheRunsTimesTheReportHolds()
    {
        Assert.Contains(
            $"The report of a run. {FlowService.ReadReportCommand} answers it from the run's records alone - the same bytes for "
                + "the same records and the same state of its engine, which names each open question's next step, whatever a model "
                + "might say - and never asks one: what the run was and how it stands, with its "
                + "sessions, its wall time, its active time (the union of every attempt's runs), its pause (the time between its "
                + "sessions, from one's end - its last record, or a crash's last event - to the next one's own first event, whatever its "
                + "kind, by the session each event names, what is written between two ending none), its wait for a person and its "
                + "budget; the totals of its tokens by kind",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says a step's wait on the machine's dispatch queue keeps the class of it and each tenant
    /// waited behind - in the step's measure and in the report's row of it - so a reader knows a wait behind another
    /// repository's units can be told from one behind its own run's.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysAQueueWaitKeepsItsClassAndTheTenantsWaitedBehind()
    {
        var orchestrators = Prose.Words(HelpText.Of("orchestrators").StandardOutput);

        foreach (var said in new[]
        {
            "its waits by cause whole across sessions - the machine holding every leg of it still to run among them, a wait on its dispatch queue keeping the class of it "
                + "and each tenant waited behind - its run time",
            "one row per step instance, in the order the run made them, with its state, its attempts, its waits by cause - a wait on the machine's dispatch queue naming the "
                + "class of it and each tenant waited behind, so a reader can tell its own run's units from another repository's - its run time,",
        })
        {
            Assert.Contains(said, orchestrators, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The orchestrators topic says the error rows of a run's report read each failed attempt's own first error and the
    /// question its ending raised, from its measure entry - never the last attempt's error nor the step's newest
    /// question - so a reader knows an attempt before the last keeps what it broke on and asked.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysEachFailedAttemptKeepsItsOwnFirstErrorAndItsOwnQuestion()
    {
        Assert.Contains(
            "every attempt that failed, with why it ended, what it threw, the first error its digests read and the question "
                + "its ending raised - each the attempt's own, kept by its measure entry, never the last attempt's",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says a run's report lists every attempt that answered what is kept nowhere in the run's
    /// record of affected tests, or whose runner did not end within the drain's bound, what its answer would keep, with why,
    /// each the attempt's own, and names each such row by its instance and attempt - so a reader finds what a step answered,
    /// or would have, that no entry holds.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysTheReportListsEachAttemptsAnswerKeptNowhere()
    {
        var orchestrators = Prose.Words(HelpText.Of("orchestrators").StandardOutput);

        Assert.Contains(
            "the last attempt's; every attempt that answered what is kept nowhere in the run's record of affected tests, or "
                + "whose runner did not end within the 90 s a stop or its time limit waits, what its answer would keep, with "
                + "why, each the attempt's own; every question a person was asked",
            orchestrators,
            StringComparison.Ordinal);
        Assert.Contains("a step's attempt, its conversations and an answer kept nowhere '<instance>@<attempt>'", orchestrators, StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says where the resume completes a cut-off attempt from, by the kind of step: a reason
    /// step's stored stream, charging only what its record had not, and a machine step's ledger in its directory, its
    /// legs and where its work stopped - so a reader knows what is read for each.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysWhereTheResumeCompletesACutAttemptFrom_ByTheKindOfStep()
    {
        Assert.Contains(
            "an attempt a crash cut off is completed at the resume from the step's own records: a reason step's stored "
                + "stream, charging only what its record had not, and a machine step's ledger in its directory, its legs and "
                + "where its work stopped",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says no member of an analysis but its recommendation states a number of its own: its
    /// impact a template, every figure a placeholder of one of its citations the tool writes with the cited value's unit -
    /// a count with what it counts, a number that is no amount after its label - a placeholder standing apart from what
    /// would make it another measure, another placeholder among them, a digit anywhere else in the impact, the summary, a
    /// title, a cause or a thing noted refused but inside an id - a word that starts with a letter, holds a digit and the
    /// report holds, a name of it or a word of its texts whole or in a piece, or a path a citation writes, the analysis's
    /// own word read whole first - and the recommendation not read, stating proposed values, never a measurement; and
    /// analysis.json keeping the written impact with its template beside it - as the evidence check and the analysis's
    /// document hold them.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysAnImpactIsATemplate_WhoseFiguresTheToolWrites()
    {
        var help = Prose.Words(HelpText.Of("orchestrators").StandardOutput);

        Assert.Contains(
            "each step it names is a row of the report's steps; and no member of the analysis but its recommendation states "
                + "a number of its own. Its impact - the time and dollars it cost - is a template whose every figure is a "
                + "placeholder naming one of its citations by its place in the evidence, {1} the first, which the tool writes "
                + "as the cited value with the unit the report holds that member in, as the report writes it (a time in "
                + "seconds, 412.3 s; the budget's reasoning in minutes, 90.0 minutes; a cost in dollars, 0.0200 USD; a cache "
                + "share in percent, 28.0%; tokens, 180000 tokens; any other count with what it counts, 2 tries; a number "
                + "that is no amount after its label, exit 20). A placeholder stands apart: one a letter, a number, a "
                + "currency's sign, % or another placeholder touches, or a sign before it (${1}, {1}h, {1}%, {1}{2}, -{1}), "
                + "is refused, and so are one past its evidence and one whose citation holds no number the report measures. "
                + "A digit anywhere else - in the impact, the summary, a pain point's title or cause, or what was "
                + "noted and why - is refused but inside an id: a word that starts with a letter, holds a digit and "
                + "the report holds - a name of its rows, sections and members (c@1, a step named build2), or a word "
                + "of its texts, whole between white space (Sizes/ParserTest.ReadsItsForm/1, "
                + "src/3rdparty/zlib/inflate.c, C++20) or a piece of one between the characters no id is written with, "
                + "a quote, a parenthesis, a colon, a slash, a plus or a comma among them (CS0246 and Parser2.cs of "
                + "src/Parser2.cs(12,5): error CS0246), each read from its first letter or digit to its last - or a "
                + "path a citation writes (c@1.exit), any citation's in the summary and what was noted, its own pain "
                + "point's in a title, a cause and an impact. A word of the analysis is read whole first, its ends "
                + "read off the same way, and where no id is it whole, each id standing whole inside it is read as "
                + "one; a word that starts with a digit - a time, a date, a version - is never one. The recommendation "
                + "is not read: it states the values it proposes - a key's exact text - and is never a measurement. So "
                + "the summary, the titles, the causes, the impacts and what was noted cannot invent a measurement: "
                + "their only figures are the citations, the report's own, and the impacts', written by the tool.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "the best for the long term and never a workaround, with the days of a person's work it takes (days, 0 where nothing "
                + "is to be changed) and, where a sensible one exists, one quick win said to be a workaround, with its days and "
                + "what it leaves unsolved (workaround: does, days, leaves; else null)",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "analysis.json, the analysis - each impact as the tool wrote it, the template beside it as impactTemplate - or "
                + "why it was refused, with what the analyst wrote before its run ended, and what it cost;",
            help,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says what an interrupt does to the agents a person calls on a run's records: the status and
    /// the question end 130, and what a reporter or an analyst that was begun spent is still said and kept, at the model
    /// that served it, as on every other exit.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysAnInterruptedRecordsAgent_Ends130_ItsSpendSaidAndKept()
    {
        var help = Prose.Words(HelpText.Of("orchestrators").StandardOutput);

        Assert.Contains(
            "and exits 0 (130 where an interrupt stopped its reporter): the facts are the answer, and the words were a service - "
                + "save where the run was deleted, or made again by its name, before the call's facts were written, and with them the place its "
                + "reporter works in, which refuses the status (13) as it refuses the question, no facts said; deleted after that and before its model "
                + "began, the removal is said as why no model worded them, and the status still exits 0 with the facts; the person's question is refused - 12 where the workflow names no reporter or the reporter's own files do not "
                + "read, 13 where the key is not there or the run was deleted, or made again by its name, before its model began, 14 where npm or Claude Code is "
                + "missing or too old, 20 where the model failed, 16 where a file of the reporter's own set-up could not be written - a full "
                + "disk - 21 where it could not be reached or its account is at its limit, 130 where an interrupt stopped the reporter - "
                + "what a reporter that was begun spent said and kept in ask.json however it ended, at the model that served it,",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "and the analyst's stream - the directory and these four named on every exit, and what it cost said, at the model that served it, "
                + "refused, failed or interrupted (130) - an interrupt before a launch of it began spent nothing, and ends 130 all the same, no cost "
                + "or model said, whatever record of the call stands named - and, kept beside them and named by none, the conversations its client stores (sessions/) "
                + "and its claude-code launch's own temporary directory (claude-tmp/) where a mechanism holds it.",
            help,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says what a run's report says its reviews converged to: the counts by which a repository
    /// sees whether its rounds converge, of each item and of the run; what it says of the tests each work item affected;
    /// and who broke each red test the run's test steps proved.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysWhatTheReportSaysTheReviewsConvergedTo()
    {
        Assert.Contains(
            "what its reviews converged to - the classes closed, each item's counts (its rounds of review and home audits, and of "
                + "each class the sites consolidated and deleted, the cells pinned, the neighbours measured and not, and how often a "
                + "review sent it back), the classes reopened, the hotspots, the issues carried to a later round, fixed there or "
                + "left, and what its loops left; the tests each work item affected, each entry of the run's record of affected "
                + "tests as it reads, each leg's choice counted by what chose each unit, the units named and run nowhere, what the "
                + "graph missed - each unit a check named that no change chose and that failed in a run of the item's, or in a gate that ran it for its name alone - and what "
                + "ran besides its choice, each such unit that did not, both said where every leg chose now and none ran whole, each with who named it - a review, the self-audit, or the audit of the plan, whose names, given before anything was built, are no fault of the change that was - and their totals, with what the choice saved: the units run of those listed - by the newest visit of a step visited again -, how long they worked, and an estimate for all listed, each unit left out taken as long as its leg's that ran, a choice whose tests no step timed counted by itself; who broke each red test the run's test steps "
                + "proved - its verdict, what the run's red results say of it, its owner or not known, and how it came out in each "
                + "run of its proof - with each proof's count of each verdict, its runs, the views of a copy it made and whether it "
                + "ended, and their totals; and the signals a reader starts from",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators and layout topics say where a step's contained child's session, and the group of its legs' work, is recorded, and that every command
    /// over an orchestrator first ends what a killed process left of them - and on which systems - from the layout's own names.
    /// </summary>
    [Fact]
    public void OrchestratorsTopic_SaysWhatAKilledProcessLeftRunning_IsEndedByTheNextCommand()
    {
        var orchestrators = Prose.Words(HelpText.Of("orchestrators").StandardOutput);
        var layout = Prose.Words(HelpText.Of("layout").StandardOutput);
        var record = $"<step>/{OrchestratorLayout.ChildrenDirectoryName}/<session>{OrchestratorLayout.ChildExtension}";

        Assert.Contains($"{record} in either kind of step, on Linux and macOS: a session a contained child of the step leads while it runs, or the process group a phase of its legs - a set-up's up command apart - its keepAwake command or what carries a leg to a host leads while anything is in it", orchestrators, StringComparison.Ordinal);
        Assert.Contains(
            "What a killed process left running. On Linux and macOS a contained child of a step leads a session of its own, and "
            + "what a machine step's legs, and an agent's leg tool call's, start a process group of its own, apart from the engine's terminal; nothing ends either "
            + "when the process that started it is killed, so each session, and the group of each phase - a set-up's up command apart - "
            + $"keepAwake command and ssh that carries a leg to a host, is recorded in its step's {OrchestratorLayout.ChildrenDirectoryName}/ "
            + "while it runs, and the record taken back once nothing is left in it: a group still holding what its child left at its "
            + "own end keeps it. Every command over an orchestrator - the three "
            + "orchestrator commands, each agent command, and each run verb that hands, asks or goes on with a run already made - "
            + "once every refusal it gives has passed - the reads its first write makes of what it writes over among them - right "
            + "before that write (list-orchestrator once every run it lists is "
            + "read, over only those runs; a dry run writes nothing and sweeps nothing), so a refused one, or one that fails at a "
            + "read made before it, ends nothing - a write that fails after it is said as it is - ends each recorded "
            + "session or group whose starter has gone, its leader standing or not (SIGTERM, then SIGKILL at once, each process killed waited for until it has gone), "
            + "removes its record, and says so in a line, and in the document's "
            + "ended where it answers with --json; stop-orchestrator --now does it once it has ended the engine and its "
            + "tree, and says what it ended. A session or group whose starter still runs is left; one that holds the command "
            + "itself - it runs in it, or descends from its leader - is said and left with its record, nothing in it signalled, for "
            + "a command run from outside it to end, and delete-orchestrator, which would take that record with the orchestrator, "
            + "and run-orchestrator, resume-orchestrator and answer-orchestrator, which would make the command a run's engine "
            + "inside it, are refused (13), naming the record, nothing changed - each over a sweep taken at the act itself: "
            + "delete-orchestrator its orchestrator's right before the removal, the others every run of the repository's once "
            + "their last look at the run's owner has found none live - a start once every refusal of it has passed, a claim once "
            + "what stop.json asks and the run's state have read - before it is taken, "
            + "so an owner gone since the command began - one an answer was handed to among them - is swept with the rest, and "
            + "a refusal leaves the owner as it was; one whose id a later process "
            + "carries ends nothing, and its record goes; a record that does not read as one is said and left; a starter on another "
            + "machine is never taken to have gone. A side-task's leg tool calls are recorded in its own "
            + $"{OrchestratorLayout.ChildrenDirectoryName}/ and swept the same way, by the next run-side-task of it and by "
            + "list-side-tasks ('help side-tasks'). Windows records nothing: a job ends a contained or bound child with the process "
            + "that started it.",
            orchestrators,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{HarnessLayout.OrchestratorsDirectoryName}/<o>/.../<step-key>/{OrchestratorLayout.ChildrenDirectoryName}/<session>{OrchestratorLayout.ChildExtension} "
            + "ignored; in either kind of step, on Linux and macOS: a session a contained child of the step leads while it "
            + "runs, or the process group a phase of its legs - a set-up's up command apart - its keepAwake command or what carries a "
            + "leg to a host leads while anything is in it, ended by the next command over the orchestrator - and by "
            + "stop-orchestrator --now - once its starter has gone, by one that runs outside it",
            layout,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says what a fold does with a path both trees changed: what a three-way merge of it gives
    /// is said, a clean one is taken only where --merge names it, what is never merged, and that whether a file can be
    /// run is merged with its content. The bound it names is the code's.
    /// </summary>
    [Fact]
    public async Task OrchestratorsTopic_SaysWhatAFoldMerges_WhatItNeverMerges_AndHowTheBitIsMerged()
    {
        var result = HelpText.Of("agents");
        var text = Prose.Words(result.StandardOutput);


        foreach (var command in new[] { "fold-agent", "delete-agent" })
        {
            Assert.Contains($"  {ToolPackage.Command} {command} <o> <a> [--apply] [--json] [--merge <path>]... [--settled <path>]...", result.StandardOutput, StringComparison.Ordinal);
        }

        Assert.Contains(
            "already in the main tree; merged, where both trees changed it and --merge names it, or it is the arm registry, merged by arm unasked; "
            + "or settled",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "its refusal says what a three-way merge of the two gives - git's merge, of the forms git stores, from what both held, which for a shared "
            + "path are the bytes kept beside the agent's seed, or found by their digest in the main tree's history where none were kept, and for any "
            + "other its base's - clean, with the hunks each side brought; conflicting, with the conflicts shown; or none offered, with why - and names "
            + "the command that takes the clean ones.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "--merge <path>, once for each, takes a clean merge: written into both trees, the main tree's first, and recorded as shared once both "
            + "hold it, so a fold that stopped between the two merges again to the same bytes. It is never taken unasked, a conflict never, and a "
            + "clean textual merge proves nothing about the program",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A --merge naming no path the fold weighs is refused as the misspelling it most likely is, and one naming a path with nothing left to "
            + "merge is let stand, so the command line of a fold that stopped part way runs again; a path named with both --merge and --settled is "
            + $"a usage error, exit {HarnessExit.UsageError}, and a --merge naming an anchor registry or the arm registry is refused.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "Never merged, whatever is named: a deletion against a change, a path both trees made, a version that is a link or is reached through "
            + "one, a file git reads as binary or will not merge, one "
            + "whose merge attribute asks for another merge, and an anchor registry; nor is the "
            + "arm registry ever merged by line.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "The arm registry (mutations.registry) both trees changed is merged by arm, unasked - each arm, and each section's heading (the comments a "
            + "blank line parts from the row below them), from the side that alone added, removed or "
            + "changed it, each version as its tree holds it, from nothing where neither held a registry before - and taken only where the merged text "
            + "reads as a registry of the tree as the command leaves it, as check-mutations reads one ('help mutations'); an arm or a heading the two "
            + "changed differently, a heading no row of the merge would stand under, a version that cannot be read as a registry, or a merged text that "
            + "does not read as one refuses the path, each shown, and so "
            + "do shared bytes that cannot be found, since an arm one side removed would come back.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "The arm registry is merged by arm, unasked, as a fold merges it (below), from the old base's version, of the new base's as the worktree "
            + "checks it out and the agent's, and judged by the worktree as the move leaves it.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "Whether a file can be run is merged with its content: the merged file takes the bit of the side that changed it, and the bit alone never "
            + "conflicts - but a registry both trees made, one so that it can be run and one not, is offered no merge, since nothing either held "
            + "before says which is meant; Windows keeps no such bit, and none is read or set there.",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("mode is never merged", text, StringComparison.Ordinal);
        Assert.Contains(
            "A --merge naming a path the two commits hold alike is refused as the misspelling it most likely is, and one naming any other path "
            + "they changed is let stand, so the command that finishes a stopped move runs again; a path named with both --merge and --settled is "
            + $"a usage error, exit {HarnessExit.UsageError}; and a path one of whose versions is a link, or that the agent reaches through one, is "
            + "offered no merge.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("a change, a new file, a deletion, a file renamed in case alone, a link, a submodule's entry,", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic, the architecture and the README say alike that a file the new base renamed in case alone
    /// comes in only with its old name, never over the agent's copy or its deletion of it, that a file the agent's session
    /// wrote after it was weighed stops a move before git writes anything, that a fold refuses a rename of case alone the
    /// agent made, naming git mv -f for the main tree, and weighs it against the base's file under its old name, and that a
    /// refresh weighs two names of one file once.
    /// </summary>
    [Fact]
    public async Task OrchestratorsTopic_SaysWhatRenamesOfCaseAlone_AndASessionsWrites_DoToAMoveAFoldAndARefresh()
    {
        var result = HelpText.Of("agents");
        var text = Prose.Words(result.StandardOutput);
        var architecture = Prose.Document("docs", "architecture.md");
        var readme = Prose.Document("README.md");

        Assert.Contains(
            "So does a file the new base renamed in case alone, where the agent's file system finds a name in any case, unless its old name comes in "
            + "with it: where the agent keeps that - its own change, settled or shared - writing the new name would write over it, and both are named, "
            + "a shared one it changed to be folded first, since no refresh hands it, and one it did not to be refreshed under the new name; where the "
            + "agent's worktree no longer holds it, the two are named as a rename and a deletion of one file - its old name to be put back and the move "
            + "run again, the new name deleted after only where the agent's session deleted the old - unless a move that stopped part way removed it, "
            + "as its record says, which running it again finishes. "
            + $"A file of the agent's written after it was weighed is never written over or removed: the move stops there, exit {HarnessExit.Incomplete}, "
            + "before git writes anything, naming it; a file the agent's session saves after its path was asked and before git reaches it is written over with no word, "
            + "so move no base under an agent at work.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A rename of case alone the agent made, where both trees find a name in any case and the main tree's git index names the file as before, is "
            + "refused by name: a fold writes files, and the main tree's git would go on naming the file as before - git mv -f there makes the rename, of "
            + "a file in a directory renamed in case too, and the fold run again weighs the one file, under its new name. The renamed file is weighed "
            + "against the base's under its old name, found in any case whatever core.ignorecase says: an edit made with the rename merges with the main "
            + "tree's, and the main tree's "
            + "removal of the file refuses it, never undone.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "It comes in only with its old name: where the agent keeps what it holds there - declared settled, shared with the main tree, or its own "
            + "change - the new name refuses the move, naming both, since writing it would write over that; a shared file the agent changed is to be "
            + "folded first, since no refresh hands a path the agent changed, and one it did not to be refreshed under the new name, which records the "
            + "file it holds as shared there. Where it holds nothing at the old name, the new name refuses the move as a rename and a deletion of one "
            + "file - its old name to be put back with `git checkout HEAD` and the move run again, the new name deleted after only where the agent's "
            + "session deleted the old, or, shared, never taken by a move and so the agent's deletion, folded and committed in the main tree - unless "
            + "the move being finished removed it, the new name written last, as its record says (`MovingRemoved`: the old names the agent's index no "
            + "longer holds once the git checking out what the move writes first ends, having written it all or stopped part way). git leaves the "
            + "index and the disk alike after that checkout and after a `git rm` of the agent's session; a removal of the move's its record missed - a "
            + "move killed between git and its record - is refused so, costing a refusal, never a file. The main checkout keeps the commit the "
            + "move goes to alive (`refs/harness/worktree-moving/<orchestrator>/<agent>`, exit 16 and nothing changed where it cannot) and the record "
            + "names where the move goes (`Moving`) before anything is written; then each path the move takes is asked to hold what was measured there "
            + "(`RebasePlan.Held`, `AgentFold.RequireTakenAsync`), so a file the agent's session wrote since stops the move, exit 21, before git "
            + "writes anything, never written over;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The base's entry and HEAD's are found alike, as git spells the path and, where the main tree's file system finds a name in any case, in "
            + "any case, whatever `core.ignorecase` says, so a rename of case alone is the commit's that made it, and none other's.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "where its git index spells that file otherwise than its base does, found in any case, the agent renamed it in case alone, and each "
            + "path is read only where a tree spells the file so (`AgentFold.Spellings`) - as its git index does, where it holds the file under one "
            + "spelling, since a rename git makes in the index alone leaves a directory's name on disk as it was, and otherwise as its file system "
            + "does (`PathCase.Spelled`) - never as the other. Where the main tree's git index spells that file otherwise, each tree "
            + "holding it, and the main tree finds a name in any case too, a fold cannot write the rename - the main tree's git would go on naming the "
            + "file as before - so it is refused by name, saying to run `git mv -f` there, forced since git finds the new name taken where the "
            + "repository does not say it ignores case; once that is run, the file is weighed once, under its new name, and recorded under both. Every path the agent shares "
            + "nothing for is weighed against the base's entry found as git spells it, as `Came` finds it, so a file renamed in case alone is weighed "
            + "against the base's under its old name: an edit made with the rename merges with the main tree's, and a removal of the file in the main "
            + "tree refuses it, never undone.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "(`TwoChanges`, from what the seed records or the agent's base holds, found as git spells the path; the main tree's file the side merged "
            + "into) - two such paths that differ in case alone, one file in the agent's worktree where it finds a name in any case, once, under the "
            + "name the main tree's git index spells the file by, from the base's entry found in any case, the others - one left as the agent changed "
            + "it among them - no file of the main tree's, whatever its file system finds under them:",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains("a path the agent already holds as the main tree does - the same file, or no file in either, a directory of the agent's own files there included -", architecture, StringComparison.Ordinal);
        Assert.Contains(
            "refused over anything of its own what comes in would go over, a file renamed in case alone over the agent's copy at its old name, or its "
            + "deletion of it, among it; a file the agent's session wrote after it was weighed stops it, exit 21, before git writes anything - a file it saves after its path was asked and before git reaches it is written over with no word, so move no base under an agent at work;",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "a rename of case alone the agent made is refused, saying to `git mv -f` it in the main tree, and once made there is weighed against the "
            + "base's file under its old name;",
            readme,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic says the one rule of what a dry run exits with, where its summary then stands, that a row
    /// an earlier fold applied is weighed cell by cell with --accept-over, and that a closed agent's husk is answered by
    /// its dry run as every --apply of it answers.
    /// </summary>
    [Fact]
    public async Task OrchestratorsTopic_SaysWhatADryRunExitsWith_AndWeighsRowsCellByCell()
    {
        var result = HelpText.Of("agents");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains(
            "Dry runs. A dry run of refresh-agent, rebase-agent, fold-agent or delete-agent exits with what its --apply, typed "
            + "with the same arguments, would exit with at that moment: 0 only where that --apply would go through. Where a path, "
            + $"a row, or a consent nobody gave would refuse it, the dry run exits {HarnessExit.Refused} - {HarnessExit.UsageError} "
            + "where its arguments are a usage error, a path never handed to an agent among them - and where it would fail "
            + "before writing anything, with that failure's code - and either way it still prints all it weighed on standard "
            + "output, its summary last, on standard error. A run holding what the --apply takes refuses the dry run too: every "
            + "holder is named on a 'held now:' line, said with where its run's leg stands where it asked for a heavy-leg slot, "
            + $"and it exits {HarnessExit.Refused} - a dry run that failed on what its --apply reads under its hold among them, "
            + "as a lock file that cannot be read ends that one in the lock's own code - save where the dry run met what its "
            + "--apply refuses before it takes anything - a usage "
            + "error, an agent that is not whole or cannot be folded, what a refresh or a rebase weighs before its hold, which git "
            + "worktree a closed agent's is - which keeps its code over a lock file that cannot be read too, and names it and "
            + "the holder still; "
            + $"delete-agent, whose --apply would go as far as the removal and leave it unfinished, exits {HarnessExit.Incomplete} "
            + "instead where only a copy of the worktree is held, by a run or a sweep, or the worktree by a sweep of it that has made no worker yet, or files of it by another program; and where nothing refuses its --apply "
            + "before the removal - a tree held, a lock file that cannot be read, a path, a row or a consent - it exits "
            + $"{HarnessExit.Incomplete} too where the copies kept in the worktree cannot be removed as they stand, one that "
            + "cannot be told or removed or none that can be looked for, its request then refused - or null where the disk would not give them - "
            + $"save where the look at them cannot see past a place, which ends it {HarnessExit.Refused}, naming the place, whatever it had written - and where anything else known "
            + "now would stop that removal - a lock on git's record of a worktree gone already, a commit nothing else reaches, a copy a "
            + "host keeps that cannot be told - which its lines say, a copy a run or a sweep holds beside it still named; a directory there that no "
            + "sync made goes with the worktree, and is only said. Deleting an agent that only reads, or a live one whose worktree is gone "
            + "and of which no transcript is found to keep, writes nothing before its tree "
            + "is removed, so what refuses or fails that removal ends the deletion in its own code, dry run and --apply alike - "
            + "over nothing but a copy of the tree a run or a sweep holds, its holder in heldNow, or files of it another program "
            + "holds open, the request is still 'sound'. "
            + "Once nothing of that refuses its --apply before the removal, a record of the copies hosts keep that does not read as one refuses "
            + $"delete-agent ({HarnessExit.Refused}), and one the disk would not give - or a copy it records whose way, or the "
            + "worktree's own, the system fails to walk - ends it in the code of a file failure the "
            + $"harness met ({HarnessExit.FileFailed}), its dry run and its --apply alike, before anything is written; a copy's "
            + "recorded tree whose way leads nowhere, or past a place that cannot be seen past, is kept as spelt, and the deletion "
            + "goes on, while the worktree's own way leading nowhere or past such a place refuses the deletion "
            + $"({HarnessExit.Refused}), naming it, as the run lock keys every tree it takes by where it leads; a worktree "
            + "with no copy recorded is walked for none of its copies. What an "
            + "--apply can only find by "
            + "writing - a file changed after it was weighed, a write "
            + "that fails - is not in a dry run, so 0 never promises that the --apply will finish. --json answers with one "
            + "document, the whole of standard output, whose request member says what is wanted of you - 'sound' (nothing; wait, "
            + "where heldNow names a holder or its lines a file held open), 'needs-consent' (give what the dry run names: cells, rows or paths) or 'refused' (put right what the "
            + "last line names), null where what it weighs, or what stops its removal, could not be read - a sound request over a lock file, "
            + "or a record of the copies hosts keep, that cannot be read standing as that failure has it, dry run and --apply alike, "
            + "and so does one whose weighing could not be read under its --apply's hold over a lock file that cannot be read: "
            + $"'refused' for {HarnessExit.Refused}, null for {HarnessExit.FileFailed} - and beside a run holding a tree that --apply takes a request "
            + "is 'sound', a wait, only where that run is the one thing in the way: one whose weighing could not be read, or whose removal "
            + "would also stop for what no waiting changes, is 'refused', and one that needs a consent or is refused keeps its own, while "
            + "their --apply, which weighs nothing at a hold it cannot take, answers 'sound', the wait; a request refused for itself "
            + "before the hold, as a closed agent's whose directory is no git worktree any more is, stays 'refused', its --apply "
            + "alike - and whose heldNow holds each holder: each a 'held now:' line names, with "
            + "where its leg stands - null for a leg of this machine where this machine's record of heavy legs cannot be read - "
            + "and each holding a copy kept in the "
            + "worktree, or a host's copy of it or one in that, where that host answered an --apply that a sweep or a run holds it, "
            + "said as its own line says it, a leg copy's holder with where its leg stands, a host copy's on this machine as its own "
            + "lock, or the sync writing into it, records it, a mutation worker's with "
            + "the process, the run and since when its sweep's claim records - empty where all of it was asked and nobody holds, null "
            + "where nobody is named and a part of it could not be told - the lock file, a tree an entry of it names whose way cannot "
            + "be told, the record of the copies hosts keep, a copy kept in the worktree - which heldUnread says, beside the holders where some are named, or was asked of nobody, as by a "
            + "deletion's --apply refused before its removal. Beside them, needs names each consent the "
            + "request lacks - 'fold-new-rows' (--new), 'fold-lost-rows' (--accept-lost), 'fold-over-cells' (--accept-over) "
            + "or 'fold-two-changes' (--merge) - and refusals each reason it is refused for, 'conflict' where a path both "
            + "trees changed has a merge that conflicts, 'closure' where a row whose status moves to closed holds no closing "
            + "record that closes its classes - under anchors.closure: required, of a lane folded by hand, its searches and "
            + "measurements read as given - and 'other' for anything else, so a request refused for conflicting "
            + "merges alone says 'conflict' and nothing else; folded says what the --apply of a fold and of a deletion did, gone "
            + "through or stopped part way after writing some of it - what it wrote, deleted, merged and handed, the arm registry "
            + "merged by arm, the registries and rows it applied, and the cells --accept-over took - and is null for every other "
            + "answer and where it did nothing at all; planned says what the plan of the verb names, its dry run's and its "
            + "--apply's alike - what a rebase takes and keeps, what a refresh or a fold hands, what each merges, what a fold, a "
            + "deletion's among them, writes and deletes, the registry files its rows change, as git names them, and the rows it "
            + "applies - and what each consent it lacks and each conflict it meets is about: mergeable, the paths both trees "
            + "changed whose clean merge nobody asked for; conflicting, those whose merge conflicts; newRows, lostCells and "
            + "overCells; null where no plan was measured, a deletion that folds nothing among them. A refresh or a rebase over a "
            + "path both trees changed whose merge is clean lacks --merge as a fold does - needs-consent, its code 13 still - and "
            + "one over conflicting paths alone is refused for a conflict. An --apply refused at its hold answers the same "
            + "document, applied true: request 'sound', a wait, and the run it met in heldNow - save one refused for itself before the "
            + "hold, request 'refused' in its own words beside that run, nothing to wait for. One whose lock file does not read answers "
            + "it as a sound request's dry run does, since nothing it weighs under its hold - a consent it lacks among them - was "
            + "weighed: the lock's own code, heldNow null, heldUnread the lock - a deletion's the record of the copies "
            + "hosts keep too, where that does not read either, but a closed agent's whose directory is no git worktree any more, "
            + "which never reaches its removal - request as that failure has it, but 'refused' where the request was refused "
            + "for itself before the hold, as that closed agent's is; a lock file that reads but cannot "
            + "be written, or a claim on it that cannot be made or is left - alone or beside a lock that does not read - ends the "
            + "--apply in its own code and words, and a tree an entry of it names whose way cannot be told ends its dry run and "
            + "its --apply alike in its own where that --apply meets it, at its hold - one past a place this tool cannot see past "
            + "refused in that place's words and remedy, named once - a dry run whose --apply refuses before its "
            + "hold keeping that refusal's code, a line naming it, an --apply whose take could not read the lock answering it as "
            + "that dry run does once the lock reads again, and a deletion whose removal stopped saying it after what "
            + "stopped it; one in a lock its --apply takes only as it removes a copy kept in the worktree - that copy's own, "
            + "or the record of the places of hosts' copies - or in this machine's record of the holds on hosts' copies, damaged or "
            + "not to be read alike, which its hold never opens, or in the repository's where the --apply takes no tree "
            + "there, as a reading agent's whose tree is gone, is said as met at that removal - the last two as who holds "
            + "the copies hosts keep of it - and stops it as anything else known now would, a held copy, "
            + "or files another program holds, being no wait beside it; of the locks that met one, the one met "
            + "at the hold decides, said in the summary - or, where the --apply refuses before its hold, on a line, that refusal's "
            + "code and summary kept - each other on "
            + "a line of its own, else the first met at the removal, each on a line of its own. Stopped before "
            + "anything is weighed - a command line the parser refuses, a --directory that is not there, a repository not "
            + "initialised, another usage error, or a refusal met before then, an agent that is not there among them - it "
            + "answers with the same document, empty: applied false, request and heldNow null, no lines, no needs, no "
            + "refusals, and folded and planned null.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A dry run of the four asks with the very hold its --apply takes, so a run holding what it needs is named and the dry "
            + $"run refused itself, exit {HarnessExit.Refused}, saying that nothing in the request needs correcting; the refusal an "
            + "--apply gives names the holder in the words of the dry run's 'held now:' line, where its run's leg stands included. "
            + "A holder is a fact about one moment, so 0 from a dry run never promises the "
            + "tree will still be free when the --apply is typed.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "delete-agent alone names a copy a run holds, since it removes every copy with the worktree: a host's, a leg copy kept "
            + "in it, and a mutation worker, each in its own words.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "and --apply refuses the fold, writing nothing, until each is named - and so the dry run that shows it "
            + $"exits {HarnessExit.Refused} itself.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "One declared anew over it is weighed cell by cell - priority, status, trigger, closing, cross-refs - from what that "
            + "fold recorded as declared, against the registries as the write finds them: a cell only the agent changed is "
            + "written; one only the registries changed is kept, and said, and stays kept at each fold until the agent changes "
            + "it; one both changed alike is left; and one both changed otherwise is written over the registries' only where "
            + "--accept-over <ID>:<cell> names it, the dry run showing the three texts - what --accept-over consents to includes "
            + "what the registries' text loses. The fold never writes the agent's own row files: before it changes a kept cell, "
            + "the agent writes the registries' text into it, or its change is two changes of one cell.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "The verdict is one decision: where anchors.triggerCarriesVerdict holds, a row's status and its trigger state it "
            + "together, so where the registries changed one of the two and the agent the other, and the row taken one from each "
            + "would state two verdicts though the agent's states one - a row the main tree reopened that the agent closes again "
            + "with its trigger, its status file closed as it was, or a row the main tree closed that the agent keeps open - both "
            + "are weighed as both changed, each line of the dry run saying why, and written, the agent's together, only where "
            + "--accept-over <ID>:status and --accept-over <ID>:trigger name them; until both are named nothing of the row is "
            + "written, and the registries' verdict stands. A row the agent declares with two verdicts itself is refused for "
            + "them before any cell of it is weighed, whatever the row taken one from each would state, no consent asked. Where "
            + "the setting does not hold, the status alone carries the verdict and is weighed as "
            + "any cell is: one the agent's file holds as it declared it then is kept, whatever its trigger says.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "since every --apply of it ends so, its dry run exits " + HarnessExit.Incomplete + " too, naming the same command and keeping nothing.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("delete-agent refuses to run from inside the worktree it removes, and so does its dry run,", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The topics, the README and the architecture say what the harness's own memory running out comes to where it is no
    /// leg's nor command's own end: an ask raised in it, its record named, and an arm of a sweep file-failed.
    /// </summary>
    [Fact]
    public void TheTexts_SayWhatTheHarnesssOwnMemoryRunningOutComesTo_OfAnAskAndOfAnArm()
    {
        const string Ask = "only a defect, or the harness's own memory running out (16), is raised as it came, its record named beside it";

        Assert.Contains(Ask, Prose.Words(HelpText.Of("orchestrators").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(Ask, Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains(
            "file-failed for a full disk, a denied path or another failure of a file the harness met, in its own words, and for the harness's own memory running out;",
            Prose.Words(HelpText.Of("mutations").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "`file-failed` for a failure of a file - a full disk, a denied path, the system's abort of a call - in its own words, and for the harness's own memory running out, and `poisoned` where nobody named it",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Architecture says the codes ask-orchestrator is refused with where no model worded the answer, a file failure the
    /// harness met (16) among them.
    /// </summary>
    [Fact]
    public void Architecture_SaysTheCodesAskOrchestratorIsRefusedWith()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "`ask-orchestrator`, whose answer is the model's words, is refused with the code of why none worded them "
                + "(12, 13, 14, 16, 20 or 21, 130 where an interrupt stopped its reporter, and 70 where the tool itself failed).",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The orchestrators topic and the architecture document say that whether an agent's own changes are kept is said beside
    /// its record of the record and its seed as written, so a release before this one acting on the agent - a fold, a refresh
    /// or a seed of which rewrites the seed alone - leaves them unsaid.
    /// </summary>
    [Fact]
    public void TheOrchestratorsTopic_SaysAnAgentsOwnChangesKeptAreSaidOfItsRecordAndItsSeed()
    {
        Assert.Contains(
            "whether its own changes are kept, in a file beside it, agent.json.changes-kept, naming the record and its seed as written, "
                + "so a release before this one acting on the agent leaves them unsaid",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "named by the record's digest and its seed's as written, so one an earlier build rewrote says nothing: 0.7.2's fold, refresh "
                + "and seed by hand leave the record as it was and always rewrite the seed",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture document says what an orchestrator's log does with what a killed append left: cut by the next
    /// append's opening, found by reading back no further than its last whole line, and what a release before this one's
    /// append glued onto it refused by its number.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysWhatAnOrchestratorsLogDoesWithATornTail()
    {
        Assert.Contains(
            $"The cut is found by reading back from the log's end no further than the start of its last whole line (`{nameof(LogLines)}.{nameof(LogLines.EndOfWhole)}`), "
                + "so it costs the torn tail and one line however long the log, and this build's own next line always follows a whole one. "
                + "A release before this one copies the log whole and adds its line after whatever ends it",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }
}
