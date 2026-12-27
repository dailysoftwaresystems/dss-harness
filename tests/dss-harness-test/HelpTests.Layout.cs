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
    /// <summary>The layout topic says each run is named however it ended, and one refused before it had a directory by its id alone.</summary>
    [Fact]
    public async Task LayoutTopic_SaysEachRunIsNamed_ARefusedOneByItsIdAlone()
    {
        var result = HelpText.Of("layout");

        Assert.Contains(
            "Each names its run too, in its first line, 'run <id>', and as runId in --json, however it ended: a run refused "
            + "before it had a directory keeps no records, and is cited by that id alone.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The layout topic names the agent clients' key slot, in the workflows directory beside the workflows' own: init
    /// creates its placeholder and ignores what it holds, the keys are read from it and from nowhere else, and no
    /// workflow may take its name. The agent-clients topic holds a sample file for it, one line per appointed name
    /// saying what its value is, none filled in.
    /// </summary>
    [Fact]
    public async Task LayoutTopic_NamesTheAgentClientsKeySlot()
    {
        var result = HelpText.Of("layout");
        var prose = Prose.Words(result.StandardOutput);

        Assert.Contains(
            ".harness-config/workflows/.env/ contents ignored, .gitkeep tracked; the agent clients' keys, NAME=value files, every file merged, "
                + "no key read from anywhere else; no workflow may be named .env",
            prose,
            StringComparison.Ordinal);

        var clients = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains("A sample for the providers init declares, none filled in:", clients, StringComparison.Ordinal);
        Assert.Contains("# .harness-config/workflows/.env/keys.env", clients, StringComparison.Ordinal);
        Assert.Contains("ANTHROPIC_API_KEY= # the Anthropic API key", clients, StringComparison.Ordinal);
        Assert.Contains("ZAI_API_KEY= # the Z.AI API key", clients, StringComparison.Ordinal);
    }

    /// <summary>
    /// The layout topic and the README's Layout block are one list: the topic says every place of it with what it holds,
    /// and the block is that list a line to a place, in the same order and the same words - the side-tasks' records, the
    /// skills, the key-spend record, a run's asks and the copy a sweep step runs on among them - so neither names a place the
    /// other leaves out.
    /// </summary>
    [Fact]
    public void TheLayoutTopic_AndTheReadmesLayoutBlock_AreOneList()
    {
        var layout = Prose.Words(HelpText.Of("layout").StandardOutput);

        foreach (var (path, text) in HelpTopics.LayoutEntries)
        {
            Assert.Contains($"{path} {text}", layout, StringComparison.Ordinal);
        }

        const string Opening = "## Layout\n\n```\n";
        var readme = File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), "README.md")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var body = readme[(readme.IndexOf(Opening, StringComparison.Ordinal) + Opening.Length)..];
        var block = body[..body.IndexOf("\n```", StringComparison.Ordinal)].Split('\n');

        Assert.Equal(HelpTopics.LayoutEntries.Select(entry => $"{entry.Path,-44} {entry.Text}"), block);
        Assert.Contains(
            (HarnessLayout.SideTasksDirectoryName + "/", "contents ignored, .gitkeep tracked; the side-tasks' records, in the main checkout, and never sent to a host by sync ('dssharness help side-tasks')"),
            HelpTopics.LayoutEntries);
        Assert.Contains(
            ($".orchestrators/<o>/temp/{DssHarness.Core.Orchestration.Flow.SweepStepRunner.CopyPrefix}<step-key>/",
                "ignored; "
                + "the copy a check-mutations step sweeps its arms on: a worktree of the commit its base names, the item's own newest where it "
                + "names the item, made as the step starts and taken away as its legs end, however they end, both under the main tree's write "
                + "lock; one an earlier attempt of the step left - a stop, a pause or a crash - taken away as it runs again, and made again "
                + "where it was: under the step's dotted instance id where an earlier release left it there"),
            HelpTopics.LayoutEntries);
    }

    /// <summary>
    /// The layout topic says how a leg's records are named - the logs of line, and records and logs in --json - how
    /// the run a host ran a leg under is said: once, by the dispatcher, and as hostRunId - and where the log of the phase
    /// such a leg did not pass is kept once brought back.
    /// </summary>
    [Fact]
    public async Task LayoutTopic_SaysHowALegsRecordsAndAHostsRunAreNamed()
    {
        var result = HelpText.Of("layout");

        Assert.Contains(
            "Each leg that kept records has a line of its own naming its directory and the logs in it - 'logs of <leg>[ on <host>]' - as its verdict is said and in the run's closing lines, and as records and the phase logs as logs in --json, a host's paths with its home written as ~",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "whatever it reached, the line the host answered is kept there as a ledger of the one leg (`<leg>/host-ledger.json`), naming "
                + "where its records and logs are on the host, named in the closing lines and on its line as `hostLedger`.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"as a ledger of the one leg written as the ledger is (`<leg>/{LegRecords.HostLedgerFile}`, `{nameof(LegRunService)}.KeepHostLine`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A host runs a leg under a run of its own: the dispatcher names it once, '<leg>: run <id> on <host>', never relaying the host's own line, and the leg's --json holds it as hostRunId. "
                + "The log of the phase such a leg did not pass is brought back as it ends, into this run's records beside a local leg's ('<leg>/<phase>.log'), and the leg's --json names it as logBroughtBack; "
                + "one that cannot be brought back is said on the leg's progress, and named on no line. Whatever such a leg reached, the line its "
                + $"host answered is kept there too, as a ledger of the one leg ('<leg>/{LegRecords.HostLedgerFile}'), naming where its records and "
                + "each log are on the host as the host spells them; the closing lines name it ('ledger of <leg> from <host>: <file>'), and --json "
                + "as hostLedger.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>The layout topic, and the architecture, say a run keeps a record of its own as it goes, and what a kill leaves of it.</summary>
    [Fact]
    public void LayoutTopic_SaysARunKeepsItsOwnRecordAsItGoes()
    {
        Assert.Contains(
            $"A run's directory holds its own record too, {RunLog.FileName}: one line of JSON appended for each thing the run tells as it goes",
            Prose.Words(HelpText.Of("layout").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"Each run keeps its own record of its legs in its directory, `{RunLog.FileName}` (`{nameof(RunLog)}`), from the moment it claims it",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains($"its own record as it goes ({RunLog.FileName}), and a directory a leg with each phase's log", Prose.Document("README.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The layout topic says the worktrees root, the orchestrators directory and the slots a tree keeps its copies in
    /// are kept in git by their placeholders with everything made in them ignored, what that costs, and that sync
    /// withholds each.
    /// </summary>
    [Fact]
    public async Task LayoutTopic_SaysTheWorktreesRootTheOrchestratorsDirectoryAndEachSlotAreKeptInGit()
    {
        var result = HelpText.Of("layout");
        var text = Prose.Words(result.StandardOutput);

        foreach (var said in new[]
        {
            ".worktrees/ contents ignored, .gitkeep tracked; the worktrees, at worktrees.root, which init writes as this",
            ".orchestrators/ contents ignored, .gitkeep tracked; what each orchestrator and its agents keep, in the main checkout, "
                + "and never sent to a host by sync",
            ".m/ contents ignored, .gitkeep tracked; the tree's mutation workers, in every tree, never sent to a host by "
                + "sync ('dssharness help mutations')",
            ".m/<key><mark>-<n>/ ignored; a worker, a repository of its own, building in build/<key>, and its claim beside it",
            ".mutations/ ignored whole, with no placeholder, an empty one left there removed by init; where an earlier version "
                + "kept the tree's mutation workers, never made again: never sent to a host by sync nor deleted by one, and what is "
                + "left there removed by clean --former-workers, or with the tree",
            ".mutations, where an earlier version kept the tree's mutation workers before they moved to .m, keeps its rule in the "
                + "block for ever - the directory ignored whole, with no placeholder, since nothing is made there again - so what "
                + "that version left there, each worker a repository of its own, never reads as work to commit; sync withholds it "
                + "by name too, and no agent writes there. The placeholder that version's init wrote there, still empty, init "
                + "removes, the directory with it where nothing else is left, for the repository to commit its removal; one "
                + "holding anything is left, and said. clean --former-workers removes what is left there, as does whatever "
                + "removes the tree.",
            ".legs/ contents ignored, .gitkeep tracked; the copies of the tree its legs work in, in every tree, never sent to a "
                + "host by sync",
            ".side-tasks/ contents ignored, .gitkeep tracked; the side-tasks' records, in the main checkout, and never sent to a host "
                + "by sync ('dssharness help side-tasks')",
            ".downloads/ contents ignored, .gitkeep tracked; the files agents download with web_download, a directory for each run and "
                + "each side-task, in the main checkout, never sent to a host by sync and left there when its run is deleted",
            "The worktrees root, the orchestrators directory, .m, .legs, .side-tasks and .downloads are kept in git by their placeholders, so each "
                + "reads as not ignored itself while everything made in it is, and none can be a link: init names one it finds, and "
                + "writes nothing through it. Sync withholds each by name. Each copy in them is a whole copy of the tree, so a "
                + "program of the repository's own that walks the tree from its root - a census, a guard over every file - must "
                + "leave out what the block ignores, as git does, or it reads every file once more for each copy kept there.",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The layout topic names where a run keeps a step no agent owns - a reason step among them only where it ended before its
    /// agent was named, so none of a reason step's own files, each written once it started - and where an agent keeps its steps - a step's handoff among them - and its
    /// conversations with an API client, each from the layout's own names.
    /// </summary>
    [Fact]
    public async Task LayoutTopic_NamesWhereARunsStepsAndAnAgentsStepsAndSessionsAre()
    {
        var result = HelpText.Of("layout");
        var agent = $"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.AgentsDirectoryName}/<agent>";

        foreach (var said in new[]
        {
            $"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.StepsDirectoryName}/<step-key>/ ignored; one step of a "
                + "run that no agent owns, the create-agent that makes an agent included: everything of the step; under its step key - '_' and the first 32 "
                + "hexadecimal digits of the SHA-256 of the key of the step instance it stands in and its own name, visit, iteration or "
                + "item there, one length however deep the step nests, its step.json linking it - the key it stands in (`parent`) and its own mark (`mark`), one length at any depth, its whole dotted name spelt from those links where it is said, as an agent's "
                + "steps are named, beside the declared step's own name (`step`) and its number among the steps of the run's "
                + "definition (`place`, from 0: a group before its members, a used workflow's recovery after the members of the step "
                + "that uses it, the workflow's own recovery last), as each event of events.jsonl names one too; a run an earlier release began names its steps by their dotted instance ids to its end: the steps "
                + "that release made are read where it kept them, under those ids, and each made from now on is kept under '_' and as "
                + "many digits of the SHA-256 of its dotted id",
            $"{agent}/{OrchestratorLayout.StepsDirectoryName}/<step-key>/ ignored; one step the agent runs, or that runs in or for "
                + $"its worktree: everything of the step, its {OrchestratorLayout.HandoffFileName} where one stopped it",
            $"{agent}/{OrchestratorLayout.SessionsDirectoryName}/<id>/ ignored; API clients only: one conversation with the "
                + "provider, in the provider's own form",
        })
        {
            Assert.Contains(said, Prose.Words(result.StandardOutput), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The layout topic, the README's layout and the architecture document say that each hold on a host's copy is written in
    /// the tree's own run lock as well, where a release before this one looks for it, and one such a release keeps there is
    /// honoured - that release honouring it on the same system only: on the other it judges a hold by the machine's name, and
    /// in a separate clone it reads only its own lock file.
    /// </summary>
    [Fact]
    public void TheLayoutTopic_SaysAHoldOnAHostsCopyIsWrittenWhereTheReleaseBeforeLooks()
    {
        Assert.Contains(
            "Each hold on a host's copy is written in the tree's own run lock as well, where a release before this one looks for it, so a run "
                + "of that release on the same system never takes a copy this one holds, and a hold that release keeps there is honoured too; a "
                + "run of that release on the other system judges a hold by the machine's name, as it judges its own, and one in a separate "
                + "clone reads only its own lock file.",
            Prose.Words(HelpText.Of("layout").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "each hold on a host's copy is written in this lock file as well, where a release before this one looks for it, so its runs on "
                + "the same system never take a copy this one holds - one on the other system judges a hold by the machine's name, as it "
                + "judges its own, and one in a separate clone reads only its own lock file - and a hold such a release keeps here is "
                + "honoured too",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"inside the same change of the record (`{nameof(RunLock)}.KeptFor`, the one rule of which files a hold is taken, read and given back in), "
                + "so a run of that release on the same system never takes a copy a run of this one holds - one on the other system judges a "
                + "hold by the machine's name",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The layout topic and the README say of a host's copy's marker what each release's block does: the file of its origin is
    /// kept out of git by the sync pieces directory's own ignore file, whatever block a release wrote, and the marker itself is
    /// listed under a block from before 0.6.22, which never names it.
    /// </summary>
    [Fact]
    public void TheLayoutTopic_SaysAMarkersOriginIgnoresItself_AndTheMarkerIsListedUnderAnOlderBlock()
    {
        const string Said = "which a release before this one never reads, kept out of the copy's git by the sync pieces directory's own ignore file "
            + "whatever .gitignore block a release wrote; the marker is ignored by init's block from 0.6.22 on, and listed by the copy's "
            + "own git under a block from before 0.6.22";

        Assert.Contains(Said, Prose.Words(HelpText.Of("layout").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(Said, Prose.Document("README.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The layout topic, the README's layout and the orchestrators topic say that a hold or let-go of a step's machine that is
    /// all that changed of it is said by a steps.jsonl line's holds entry alone and rewrites no file of the step's own, so a
    /// running step's step.json lags it and every reader and the resume fold the two; and the layout says each dollar of a
    /// step's records is rounded once in each session that adds to it, the run's spent the exact sum of the steps' spends.
    /// </summary>
    [Fact]
    public void TheLayoutTopic_SaysAHoldAloneRewritesNoFileOfTheSteps_AndHowItsDollarsAreSummed()
    {
        const string Holds = "a hold or let-go of the step's machine that is all that changed of it is said by a `holds` entry of a `steps.jsonl` line "
            + "alone and rewrites no file of the step's own, so a running step's `step.json` is folded with the holds the log said since by "
            + "every reader and by the resume";
        const string Dollars = "the exact sum of what it adds, rounded once in each session that adds to it, `spent` the exact sum of the steps' spends, not "
            + "of their `totals.usd`";

        foreach (var said in new[] { Holds, Dollars })
        {
            Assert.Contains(said, Prose.Words(HelpText.Of("layout").StandardOutput), StringComparison.Ordinal);
            Assert.Contains(said, Prose.Document("README.md"), StringComparison.Ordinal);
        }

        Assert.Contains(
            "a hold or let-go of the step's machine that is all that changed of it is said by a `holds` entry of a steps.jsonl line alone and "
                + "rewrites no file of the step's own, so a running step's step.json is folded with the holds the log said since by every reader "
                + "and by the resume",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The layout topic, the README's layout and the architecture document say that the run lock's holds on a host's copy
    /// are kept in this machine's own record of them, so every tree naming one copy - a separate clone among them - meets
    /// one lock there.
    /// </summary>
    [Fact]
    public void TheLayoutTopic_SaysAHostsCopyIsOneLockWhicheverTreeAsks()
    {
        Assert.Contains(
            "but for its holds on a host's copy, kept in this machine's own record of them for the user, so every tree that names one copy - a "
                + "separate clone, its own main checkout, among them - meets one lock there.",
            Prose.Words(HelpText.Of("layout").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "ignored; records in-progress runs, but for their holds on a host's copy, kept in this machine's own record of them, so every tree "
                + "naming one copy - a separate clone among them - meets one lock",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"One target, one lock, whatever tree asks: each entry finds its file by the one rule (`{nameof(RunLock)}.File`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "lock there. Windows and its WSL keep one such record, the Windows user's, which WSL - told by WSL's own marks of one: its "
                + "interop, its state directory, a mount of a drive by whatever type, never the kernel's name alone, which a container on "
                + "WSL's kernel carries too - reaches through its mount of the drive, "
                + "asking Windows where it is through its interop, so a run or a sync of either holds a copy off from the other, each change "
                + "of it made under a claim file beside it, '<record>.lock', which both systems honour and its holder removes as the change "
                + "ends - named by Windows' MachineGuid alone, so a Windows that cannot read it is refused it, saying why; a holder is told "
                + "by the system it runs on, never by the machine's name, and one of the other system stands until --force-lock takes it (a "
                + "command without that option - sync, a worktree's deletion, clean, an agent - names instead every lock file the hold is kept "
                + "in - for a host's copy, this machine's record of the holds and the tree's own lock.json - each to be removed once that "
                + "holder has ended, as removing fewer leaves it held, and what removing it does; the option takes what stood as its command began, and what "
                + "another run took since is met as without it) - as a log directory's or a mutation worker's owner does, every other record of a process (a flow's owner, the claim on a record both systems change, which no command takes: its wait names its file, removed once its holder has ended or, where it can be read, is known to hold nothing) told by its system "
                + "alike and never taken back from the other - each recording its system "
                + "in a file beside it, '<record>.systems', which a release before this one never reads, so each record still reads as that "
                + "release wrote it; a record with none beside it is told by its machine's name, as before.",
            Prose.Words(HelpText.Of("layout").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"The record's read, decision and write are kept whole by one claim both systems honour (`{nameof(SystemsClaim)}`): a file "
                + $"beside the record, named as an append log's claim is (`<record>.lock`), in a directory made before it is "
                + $"(`{nameof(MachineWideList<LockEntry>)}.{nameof(MachineWideList<LockEntry>.Update)}`) - a user's state the tool never ran in "
                + "has none yet - whose failure is the record's own write failure, made by one create that fails where anything "
                + $"stands there (`{nameof(IFileSystem)}.{nameof(IFileSystem.CreateNew)}`), born naming its holder: written whole into a "
                + "temporary of its own beside it first, then put in place by one step that never replaces",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "meets one lock; Windows and its WSL keep one such record, the Windows user's, and a holder of the other system stands until "
                + "'--force-lock' takes it (a command without that option names instead every lock file the hold is kept in - for a host's "
                + "copy, this machine's record of the holds and the tree's own lock.json - each to be removed once that holder has ended, as "
                + "removing fewer leaves it held), as a log directory's or a mutation worker's owner does, every other record of a process (a flow's "
                + "owner, the claim on a record both systems change, which no command takes: its wait names its file, removed once its holder has ended or, where it can be read, is known to hold nothing) told by its system alike and never taken back from the other, each recording its system in a file beside it, '<record>.systems', which a release before this one never reads, so "
                + "each record still reads as that release wrote it",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "never by the kernel's name alone, which a container run on WSL's kernel carries too and is no distribution of that Windows "
                + $"machine, so keeps its own record (`{nameof(WslKernel)}`, `{nameof(WindowsMountTable)}.{nameof(WindowsMountTable.MountsADrive)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"Every other record of a process that another may judge records its system alike and is judged whole (`{nameof(IRecordedProcess)}`, "
                + $"through `{nameof(ProcessHolders)}`' overloads that take it)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"Windows and its WSL keep one such record, so a run or a sync of either holds a host's copy off from the other: "
                + $"`{nameof(TreeMachines)}.{nameof(TreeMachines.HostCopyHolds)}` names it, reading what is mounted once. This system's own "
                + "record is named once for the process too, by every hold or ask that keeps a hold there "
                + $"(`{nameof(TreeMachines)}.{nameof(TreeMachines.HostCopyHolds)}`, `{nameof(TreeMachines)}.{nameof(TreeMachines.PlaceOf)}`), so a "
                + "machine told by its name says so once.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }
}
