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
    /// <summary>The column the layout topic writes what each place holds at.</summary>
    private const int LayoutColumn = 37;

    /// <summary>
    /// Every place init creates or the tool keeps in a tree, each with what it holds, in the order the layout topic lists
    /// them: the one list of them, which the README's Layout block is held to word for word.
    /// </summary>
    internal static IReadOnlyList<(string Path, string Text)> LayoutEntries { get; } =
    [
        (HarnessLayout.ConfigFileRelative, "tracked; the whole contract"),
        ($"{HarnessLayout.WorkflowsDirectoryRelative}/<name>/<name>{HarnessLayout.WorkflowFileExtension}",
            "tracked; one directory per workflow, holding its definition and every file that definition names - its agents, "
            + $"prompts and schemas ('{ToolPackage.Command} help workflows'); each missing file of one this tool ships "
            + $"({string.Join(", ", WorkflowTemplates.ShippedWorkflows)}) written by init where config.json declares it"),
        ($"{HarnessLayout.WorkflowsEnvSlotRelative}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; the agent clients' keys, NAME=value files, every "
            + $"file merged, no key read from anywhere else; no workflow may be named {HarnessLayout.WorkflowsEnvSlotName}"),
        ($"{AgentSkills.HarnessPlace}/<name>/",
            "tracked; the tool's own place a step's prompt names a skill from; init creates nothing there "
            + $"('{ToolPackage.Command} help skills')"),
        ($"{HarnessLayout.RunnerActionsDirectoryRelative}/<name>/<name>.yml",
            "tracked; one directory per action, holding its steps and whatever those steps run"),
        ($"{HarnessLayout.RunnerDirectoryRelative}/{HarnessLayout.RunnerEnvDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; values actions read"),
        ($"{HarnessLayout.RunnerDirectoryRelative}/{HarnessLayout.RunnerSecretsDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; secret values actions read"),
        ($"{HarnessLayout.DirectoryName}/{HarnessLayout.SshItemsDirectoryName}/<name>/",
            $"ignored, and written by you, not init: {HarnessLayout.ItemEnvFileName} (address, user, port, copies' path), "
            + $"{HarnessLayout.ItemKeyFileName}, {HarnessLayout.ItemKnownHostsFileName}"),
        ($"{HarnessLayout.DirectoryName}/{HarnessLayout.WslDistrosDirectoryName}/<name>/",
            $"ignored; {HarnessLayout.ItemEnvFileName} (distribution, credential, copies' path)"),
        ($"{WorktreeSettings.SeededRoot}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; the worktrees, at worktrees.root, which init writes as this"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; what each orchestrator and its agents keep, in the "
            + $"main checkout, and never sent to a host by sync ('{ToolPackage.Command} help orchestrators')"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.RecordFileName}", "ignored; the orchestrator's record"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.DeletionMarkFileName}", "ignored; the mark of its deletion begun, beside its record, which keeps its shape: from it on, the orchestrator reads as being deleted; removed after the record"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.LogsDirectoryName}/<name>{OrchestratorLayout.LogExtension}",
            "ignored; a line for each run that reached it or one of its agents, refusals included; a dry run writes none"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.PlansDirectoryName}/<name>/",
            "ignored; its plans, and each agent's"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.WorkDirectoryName}/<agent>/",
            "ignored; an agent's scratch and task files"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.AgentsDirectoryName}/<agent>/",
            "ignored; an agent's record, seed, the bytes it shares, rows, the rows applied, kept evidence"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.StepsDirectoryName}/<step-key>/",
            "ignored; one step the agent runs, or that runs in or for its worktree: everything of the step, its "
            + $"{OrchestratorLayout.HandoffFileName} where one stopped it, its {OrchestratorLayout.StepToldFileName} where a plan update told it, or its agent was given a note (a line for each "
            + $"telling and each taking out of one, written once, its {OrchestratorLayout.StepRecordFileName} naming how far it reads), and for a reason step the {OrchestratorLayout.PolicyFileName} it started under - the agents' "
            + "configuration read when each step starts, as its prompts are, so an edit of config.json reaches the steps "
            + "that start after it and never one under way - and, where its writes narrow its worktree, the "
            + $"{OrchestratorLayout.StepUntrackedFileName} its first start took (the paths the worktree held untracked then, which "
            + $"tell what the step's own commands made, and may take back, from what was there) and, while a program of its agent's may have changed that worktree outside them, {OrchestratorLayout.StepOutsideDirectoryName}/, what was there before, and {OrchestratorLayout.StepReplacedDirectoryName}/, what stood where a start after a kill put a file back - and, where the step has a "
            + "codebase graph, its graph.jsonl (a "
            + $"line for each launch's first message, each call of the graph tool, each escape of its narrowed reads and each whole read they answered with the file's outline), its {OrchestratorLayout.StepPagesDirectoryName}/ (the whole result of each ask of more than one page its graph tool answered, and where each page of a call's whole result read_result reads begins, one file an ask, each kept packed for the conversation's life and put away when it ends, so a later page, a resumed conversation and a step that goes on with its work read pages of that one result) and its working-set.json, the "
            + "seeds of the packs of the steps after it"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.SessionsDirectoryName}/<id>/",
            "ignored; API clients only: one conversation with the provider, in the provider's own form"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.StepsDirectoryName}/<step-key>/",
            "ignored; one step of a run that no agent owns, the create-agent that makes an agent included: everything of the step; under its step key - "
            + $"'{OrchestratorLayout.StepDirectoryMark}' and the first {OrchestratorLayout.StepDirectoryDigits} hexadecimal digits of the SHA-256 of the key of the step "
            + "instance it stands in and its own name, visit, iteration or item there, one length however deep the step nests, "
            + "its step.json linking it - the key it stands in (`parent`) and its own mark (`mark`), one length at any depth, its whole dotted name spelt from those links where it is said, as an agent's steps are named, beside the declared step's own name "
            + "(`step`) and its number among the steps of the run's definition (`place`, from 0: a group before its members, a used "
            + "workflow's recovery after the members of the step that uses it, the workflow's own recovery last), as each event of "
            + "events.jsonl names one too; a run an earlier release began names its "
            + "steps by their dotted instance ids to its end: the steps that release made are read where it kept them, under "
            + $"those ids, and each made from now on is kept under '{OrchestratorLayout.StepDirectoryMark}' and as many digits of the SHA-256 of its dotted id; every "
            + "step's own record holds what its work measured (`measure` in `step.json` and `steps.jsonl`: when it was "
            + "ready, its waits by cause whole across sessions, its run time, its pause, how many times its machine held it back or let it start again (`holds`), and one entry per attempt - "
            + "what served it, each price its turns were counted at, copied as they were, the tokens by kind, the dollars, the turns, "
            + "the tools, the compactions, the pages past the first its graph calls asked for - with the advisor's spend beside them; the run's `spent` is the sum of its "
            + "steps' and of what the advisor spent on the run's own question, its budget's - kept as `spent.advice`, "
            + "its records under `steps/<step-key>/advice/<n>/` of the instance `run`; every dollar there - an attempt's, each part's of it, an advice's, a step's totals - "
            + "the exact sum of what it adds, rounded once in each session that adds to it, `spent` the exact sum of the steps' "
            + "spends, not of their `totals.usd`, and a record whose attempts' dollars "
            + "sum past the largest number a record holds refused as it is read; a hold or let-go of the step's machine that is all "
            + "that changed of it is said by a `holds` entry of a `steps.jsonl` line alone and rewrites no file of the step's own, so "
            + "a running step's `step.json` is folded with the holds the log said since by every reader and by the resume), a step that has not started says what it waits on of its own there (`waitsOn`, its measure's open wait, as "
            + "the last walk that admits steps said it: what a change frees is said at the first change after the walk that "
            + "follows it) - or, ready and not looked at by the walk that admits steps, or held by its whole class's word or "
            + "a plan update's hold alone, the number of the queue it waits in (`queue`), and in a queue of steps in agents' "
            + "trees with a limit the tree of its own it claims there (`ownTree`: its `claim` and its `tree` - the agent's name, or, "
            + "for an agent every visit of a step shares, `the agent of <place>`, and in the recovery `for <digest>` after it, of "
            + "the failure or the issue the visit puts right), save one put there since "
            + "the last walk, which says `not yet weighed` and no queue -, while the word that holds its "
            + "whole class - the resume, the always phase, an issue's work, the stop - or a plan update's hold over every "
            + "step outside what it covers, and each queue's word and the quiet such steps wait for, are said once for all "
            + "of them in a `steps.jsonl` line's `waits` - with the place of each such tree past which its steps wait on a "
            + "claim in the place of their queue's word (a step "
            + "of a queue of steps in agents' trees closed on its limit whose own tree the walk holds against its claim at "
            + "its turn waits on a claim, said once for every step past that place as it turns, by the tree and the claim; a "
            + "log of the earlier form, which said that word by each step's id, is refused naming its schema), with the walk that "
            + "weighed what such a word or hold had let out, each step of which is `not yet weighed` from the lift to that walk (`weighed`), and with each step "
            + "the run takes back, once, where it stood, so a queue's word said up to it before reads as it stood -, which "
            + "`list-orchestrator` and every reader of the run's state put back in each step it holds (where the run's "
            + "frozen definition, which tells each step's class, does not read, each step says its own words alone, or the "
            + "quiet, a claim past its tree's place, or its queue's word, and the reader says so once, naming the file and why)"
            + ", and an attempt a crash cut off has its measure completed at the resume from the step's stored "
            + "stream"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorTempDirectoryName}/<launch>-{Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}/",
            "ignored; the temporary directory of a claude-code launch's own process where a mechanism holds it - a "
            + "reporter's or an analyst's apart, kept in its call's own directory - one "
            + "directory a launch, named by a hash of the launch's own directory - made by its client, its TMPDIR and its "
            + "CLAUDE_CODE_TMPDIR, its /tmp under bubblewrap - held for the run's life and never in the user's own places; "
            + "taken away whole with the run's directory"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorTempDirectoryName}/{OrchestratorLayout.AdvisorCopyName}[-<n>]/",
            "ignored; the copy of the main tree's HEAD the run's advisor reads for a step that works in no agent's tree: a repository of its own at that commit, borrowing this checkout's objects as an agent's tree does, moved to each new one in place, a numbered one for an asking that reads another "
            + "commit beside it, taken away after unless it was stopped; all taken away with the run"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorTempDirectoryName}/{OrchestratorLayout.AdvisorTestsName}[-<n>]/",
            "ignored; the copy an advisor that asked for one runs tests in: gone once it ends, or with the run"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorTempDirectoryName}/{OrchestratorLayout.RerunCopyName}[-<agent>]/",
            "ignored; the copy of the main tree, or of an agent's tree, that red tests are run again in without one work "
            + "item's changes: a repository of its own at the commit the tree stands on, borrowing this checkout's objects as an agent's tree does, moved to it in place where that moves - made again "
            + "only where it cannot be, saying why - holding what git ignores only as its own runs leave it; kept between runs "
            + "and moves so its builds stay incremental, and taken away with its agent and with the run"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorTempDirectoryName}/{Orchestration.Flow.SweepStepRunner.CopyPrefix}<step-key>/",
            $"ignored; the copy a {MutationService.CommandName} step sweeps its arms on: a repository of its own at the commit its base names, borrowing this checkout's objects as an agent's tree does, the item's own newest where it names the item, made as the step starts and taken away as its legs end, "
            + "however they end, both under the main tree's write lock; one an earlier attempt of the step left - a stop, a "
            + "pause or a crash - taken away as it runs again, and made again where it was: under the step's dotted instance id where an "
            + "earlier release left it there"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.ListedDirectoryName}/<digest>.json",
            "ignored; a leg's tests as a list_tests call of the run listed them, one file for each leg and each state of a tree - its commit and what differs from it -, which answers the next such call with nothing built; taken away with the run"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{CommittedHarness.DirectoryName}/<digest>/",
            "ignored; each commit's .harness-config the run's leg tool calls read and run_runner offers from, one copy for "
            + "each address of it - a digest of what it holds and of the build of the tool that writes it: written once, by the "
            + "first call whose commit holds it, into a part beside it moved into place whole, and read by every call after it "
            + "- so a build is handed one path while that directory is unchanged - never rewritten, its files read-only, so no "
            + "one edits it, and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a "
            + "value of its host's env there; a step whose program, start, word or env value lies in it started at, in and "
            + "handed a copy of the call's own in the call's records, made from what the commit wrote; kept for the run's life "
            + "and taken away with the run's directory"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorArtifactsDirectoryName}/",
            "ignored; the run's artifacts, made with the run and kept for its life: read and copied wherever they "
            + "are asked for while it runs, and taken away with the run's directory"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{HarnessLayout.OrchestratorInputsDirectoryName}/<input>/",
            "ignored; the file one of the run's own file inputs named, copied as the run starts and kept for its life: "
            + "what every step of every session reads for that input, whatever became of the file since, and every agent "
            + "of the run reads; taken away with the run's directory"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.OwnChangesDirectoryName}/<id>.json",
            "ignored; what one fold, refresh or rebase of a run took of its agent's own change - each declaration and "
            + "file, both sides of each file by their digests, what led from what it changed before it, as the graph told it "
            + "or why it could not, and each doubt - written "
            + $"before the entry of {OrchestratorLayout.FoldsFileName} that names it and kept for the run's life"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.OwnChangesDirectoryName}/<id>.jsonl",
            "ignored; what the write of one fold of a run wrote into the main tree, written down as it goes: a line for "
            + "each path with what it left there, one before each merge and each registry with what it is to leave, and one "
            + "more before it records what both trees hold as shared - so, where it is cut off, what it wrote is told from what another did; kept for the run's life"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.OwnChangesDirectoryName}/{OrchestratorLayout.OwnContentsDirectoryName}/<sha256>",
            "ignored; the bytes of one side of a file an agent of a run changed itself, or of an anchor registry its rows "
            + "change, each content once: what both trees held or the agent's own, never what a fold merged them to; "
            + "written before the record that names it and kept for the run's life"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/.../<step-key>/{OrchestratorLayout.ChildrenDirectoryName}/<session>{OrchestratorLayout.ChildExtension}",
            "ignored; in either kind of step, on Linux and macOS: a session a contained child of the step leads while it "
            + "runs, or the process group a phase of its legs - a set-up's up command apart - its keepAwake command or what "
            + "carries a leg to a host leads while anything is in it, ended by the next command over the orchestrator - and "
            + "by stop-orchestrator --now - once its starter has gone, by one that runs outside it"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.AsksDirectoryName}/",
            "ignored; one directory for each call of ask-orchestrator and ask-orchestrator-status: the facts it answered from, as a person reads them, "
            + $"the files of its reporter's attempt, the conversations its client stores ({OrchestratorLayout.SessionsDirectoryName}/), "
            + $"its claude-code launch's own temporary directory ({Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}/) where a mechanism holds it, and ask.json; "
            + "the engine never reads it"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.AnalysisDirectoryName}/",
            "ignored; one directory for each call of analyze-orchestrator-report whose analyst ran: the report it read "
            + $"({OrchestratorLayout.AnalysisReportFileName}, the bytes its hash names), the repository's configuration it was given beside it ({HarnessLayout.ConfigFileName}), the files of its analyst's attempt (its stream), "
            + $"the conversations its client stores ({OrchestratorLayout.SessionsDirectoryName}/), its claude-code launch's own temporary directory "
            + $"({Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}/) where a mechanism holds it, {OrchestratorLayout.AnalysisFileName} - the analysis, each impact as the tool "
            + $"wrote it with its template beside it, or why it was refused, with the report's hash and what it cost - and {OrchestratorLayout.AnalysisMarkdownFileName} where an analysis was given; the engine never reads it"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.WebDirectoryName}/{OrchestratorLayout.WebSearchesFileName}",
            "ignored; a run's web search: what each source found once for the run, and each query it answered, which the "
            + "same query again is answered from; written by every client whose step searches"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.RefusedKeysFileName}",
            "ignored; each key a provider refused in the run, by its name and never its value, with the session of the run it was "
            + "refused in: every step that starts later in that session passes it over, and a run resumed asks it again"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/<o>/{OrchestratorLayout.SpendFileName}",
            $"ignored; what each turn of an agent at work in a run spent, one to a line as it ends, so {OrchestratorService.ListCommand} says the spend up to its last turn"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/{OrchestratorLayout.WebIndexesDirectoryName}/<source>/",
            "ignored; the harness's own index of a sitemap search source's site: its state, its pages and the pages it "
            + "could not read, and its fill's record of each address it asked"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/{DssHarness.Core.Agents.AgentKeySpend.DirectoryName}/<week>{DssHarness.Core.Agents.AgentKeySpend.FileExtension}",
            "ignored; what each key spent, by its name and never its value: a file for each week, named by its first day, a line appended "
            + "for each key and model of each entry of a step's order or of a side-task's turn that ran, however it ended, a week's file "
            + "dropped whole once its week ended seven days before an entry is recorded, read where "
            + $"balanceKeyUsage chooses a key ('{ToolPackage.Command} help agent-clients')"),
        ($"{HarnessLayout.OrchestratorsDirectoryName}/{FlowStepWorks.FileName}",
            $"ignored; how long each step of the workflows worked in the newest {FlowStepWorks.Kept} runs that ended, by its model and effort: written as a run "
            + "ends, read as the next begins, which starts the longest of the steps it may start together first; removed, the workflow's order holds"),
        ($"{HarnessLayout.SideTasksDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; the side-tasks' records, in the main checkout, "
            + $"and never sent to a host by sync ('{ToolPackage.Command} help side-tasks')"),
        ($"{HarnessLayout.SideTasksDirectoryName}/<task>/",
            "ignored; one side-task: its task.json and turns, stored stream, transcript, denials and web, its conversation where "
            + "its client stores one, and its own codebase graph (graph/, its map and each call of the graph tool) where it "
            + $"was given one, and {OrchestratorLayout.StepPagesDirectoryName}/ (the whole result of each ask of more than one page its graph tool answered, and where each page of a call's whole result read_result reads begins, which their later pages read); <task>.owner.json beside it while a side-task holds it open"),
        ($"{HarnessLayout.SideTasksDirectoryName}/<task>/{OrchestratorLayout.ListedDirectoryName}/<digest>.json",
            "ignored; a leg's tests as a list_tests call of the side-task listed them, one file for each leg and each state of a tree - its commit and what differs from it -, which answers the next such call with nothing built; taken away with the side-task"),
        ($"{HarnessLayout.SideTasksDirectoryName}/<task>/{CommittedHarness.DirectoryName}/<digest>/",
            "ignored; each commit's .harness-config the side-task's leg tool calls read, one copy for each address of it - a "
            + "digest of what it holds and of the build of the tool that writes it - written once and read by every call whose "
            + "commit holds it, never rewritten, its files read-only and handed to no step - read by the tool, and by a build "
            + "it hands a CMake toolchain's file or a value of its host's env there; a step whose program, start, word or env "
            + "value lies in it is started at, in and handed a copy of the call's own, in the call's records"),
        ($"{HarnessLayout.SideTasksDirectoryName}/<task>/{OrchestratorLayout.ChildrenDirectoryName}/<session>{OrchestratorLayout.ChildExtension}",
            "ignored; on Linux and macOS: a session or process group what one of the side-task's leg tool calls starts "
            + "leads while anything is in it, ended by the next run-side-task of the side-task - before anything of it runs - "
            + "and by list-side-tasks, once its starter has gone, by one that runs outside it"),
        ($"{HarnessLayout.DownloadsDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; the files agents download with {DssHarness.Core.Agents.Runtime.AgentTools.WebDownload}, a directory for "
            + "each run and each side-task, in the main checkout, never sent to a host by sync and left there when its run is deleted"),
        ($"{HarnessLayout.DownloadsDirectoryName}/<run>-<start>/",
            "ignored; the files the agents of one run downloaded, or one side-task (side-task-<task>-<start>), its own for ever: "
            + "<start> is when its record says it began, in UTC, and .run says whose it is; each file named by half its content's sha256 and the "
            + "name its server gave it, or its address's last part, an archive's unpacked files in a folder named by it and -files: read by every agent of the run, written by the tool alone"),
        ($"{HarnessLayout.PackagesDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; kept for the packages a project needs before it is built, one place "
            + "for every worktree of the main checkout, which each machine has of its own: never sent to a host by sync, and written by no agent"),
        ($"{HarnessLayout.MutationsDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; the tree's mutation workers, in every tree, never "
            + $"sent to a host by sync ('{ToolPackage.Command} help mutations')"),
        ($"{HarnessLayout.MutationsDirectoryName}/<key><mark>-<n>/",
            $"ignored; a worker, a repository of its own, building in {VariantKey.BuildRootName}/<key>, and its claim beside it"),
        ($"{VariantKey.BuildRootName}/<variant>/",
            "ignored, by the processor its name begins with; where a leg of that variant builds in the tree itself, with what the tool "
            + "keeps beside it under its name after a dot - any other file under build/ is the repository's own, and no rule of init's rules on it"),
        ($"{HarnessLayout.LegsDirectoryName}/",
            $"contents ignored, {HarnessLayout.GitKeepFileName} tracked; the copies of the tree its legs work in, in every "
            + "tree, never sent to a host by sync"),
        ($"{HarnessLayout.RunsDirectoryRelative}/", $"ignored; one directory of records per run, in the tree that ran it: its own record as it goes ({Execution.RunLog.FileName}), and a directory a leg with each phase's log"),
        ($"{HarnessLayout.DirectoryName}/{HarnessLayout.LockFileName}",
            "ignored; records in-progress runs, but for their holds on a host's copy, kept in this machine's own record of them, so every "
            + "tree naming one copy - a separate clone among them - meets one lock; Windows and its WSL keep one such record, the Windows "
            + "user's, and a holder of the other system stands until '--force-lock' takes it (a command without that option names "
            + "instead every lock file the hold is kept in - for a host's copy, this machine's record of the holds and the tree's own "
            + "lock.json - each to be removed once that holder has ended, as removing fewer leaves it held), as a log directory's or a mutation "
            + "worker's owner does, every other record of a process (a flow's owner, the claim on a record both systems change, which "
            + "no command takes: its wait names its file, removed once its holder has ended or, where it can be read, is known to hold nothing) told by "
            + "its system "
            + "alike and never taken back from "
            + "the other, each recording its system in a file beside it, "
            + $"'{RecordedSystems.FileOf("<record>")}', which a release before this one never reads, so each record still reads as that "
            + "release wrote it; each hold on a host's copy is written in this lock file as well, where a release before this one looks "
            + "for it, so its runs on the same system never take a copy this one holds - one on the other system judges a hold by the "
            + "machine's name, as it judges its own, and one in a separate clone reads only its own lock file - and a hold such a "
            + "release keeps here is honoured too; each change of "
            + "it is made under a claim both systems honour, since both reach a checkout on a drive of the machine; the file of "
            + $"its holders' systems, '{PathContainment.Forward(RecordedSystems.FileOf(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.LockFileName)))}', "
            + $"and that claim, '{PathContainment.Forward(SystemsClaim.Of(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.LockFileName)))}', "
            + "lie in the sync pieces directory, which ignores itself as a run makes it - whatever .gitignore block a release wrote, one "
            + "before 0.6.22's naming it nowhere - and nothing links elsewhere, so a run leaves no file git lists"),
        ($"{HarnessLayout.SyncPiecesDirectoryRelative}/",
            "ignored; the pieces of a file a sync is bringing in, kept until the whole of it has arrived and removed once it is "
            + "placed, and the files kept beside the run lock and a copy's marker and the run lock's claim, never sent by a sync nor "
            + "deleted by one"),
        ($"{HarnessLayout.DependencySourcesDirectoryRelative}/<name>/",
            "a mutation worker's alone, never sent by a sync nor deleted by one: its own copy of each dependency source its "
            + $"leg's build fetched ('{ToolPackage.Command} help mutations')"),
        (HarnessLayout.SyncedCopyMarkerRelative,
            "a host's copy's alone: the mark the sync that made it leaves, which tells a synced copy from a tree of its own; "
            + "the machine of the tree it was made from and its place on Windows in a file kept for it in the sync pieces directory, "
            + $"'{PathContainment.Forward(BesideRecord.FileOf(HarnessLayout.SyncedCopyMarkerRelative, LocalSyncTransport.OriginKind))}', "
            + "which a release before this one never reads, kept out of the copy's git by the sync pieces directory's own ignore file "
            + "whatever .gitignore block a release wrote; the marker is ignored by init's block from 0.6.22 on, and listed by the copy's "
            + "own git under a block from before 0.6.22"),
        ($"{HarnessLayout.HostCopiesDirectoryRelative}/",
            "ignores itself; which hosts hold a copy of which worktree, in the main checkout"),
        ($"{HarnessLayout.AgentsWorkDirectoryRelative}/",
            "ignores itself; what the agents of a side-task, or of a run deleted since, left in the main checkout and no commit took, "
            + "a file each, and which runs' ledgers owe nothing"),
        ($"{HarnessLayout.MutationRecordDirectoryRelative}/",
            "ignores itself; each leg's verdicts of its mutation arms, with what each was judged on, in the main checkout "
            + "('help mutations')"),
        ($"{HarnessLayout.BuildsSaidDirectoryRelative}/",
            "ignores itself; what each .NET build of a leg in the tree said of what it made as it ended, by its build "
            + "directory and project, which its tests are held to and its own work cannot write - replaced as the next build "
            + "of that directory begins - and which project each thing the builds of a directory made was made of, added to as "
            + "each ends; gone with the directory, a build of it from clean, or the tree"),
        ($"{HarnessLayout.CodebaseGraphDirectoryRelative}/",
            $"ignores itself; the checkout's own codebase graph, which '{ToolPackage.Command} {Codebase.CodebaseGraphQueryService.CommandName}' with no run and its "
            + $"{Codebase.CodebaseGraphServer.Option} make and sync, in the tree they are typed in, never sent to a host by sync ('{ToolPackage.Command} help codebase-graph'); "
            + "gone with the tree, or when you delete it"),
        ("**/<file>.tmp-<8 hexadecimal digits>",
            "ignored by init's block, wherever in the tree; what a file is written to whole before it takes the file's name, there "
            + "for a moment, or left by a process that was killed: remove such a one"),
        (AnchorSettings.DefaultPendingAnchorsPath, "tracked; live anchors (anchors.pendingAnchorsPath)"),
        (AnchorSettings.DefaultDoneAnchorsPath, "tracked; closed anchors (anchors.doneAnchorsPath)"),
    ];

    private static string RenderLayout()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Layout created by init");
        builder.AppendLine();
        foreach (var (path, text) in LayoutEntries)
        {
            if (path.Length < LayoutColumn - 2)
            {
                AppendWrapped(builder, text, $"  {path}".PadRight(LayoutColumn));
            }
            else
            {
                builder.AppendLine($"  {path}");
                AppendWrapped(builder, text, new string(' ', LayoutColumn));
            }
        }
        builder.AppendLine();
        builder.AppendLine("init creates each anchor registry that is missing, from a skeleton holding an");
        builder.AppendLine("introduction and an empty table, and never touches one that exists. A registry");
        builder.AppendLine("git tracks belongs to the branch, so it is created in the tree init runs in.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The configuration init writes has legs only for a project it finds at the tree's root, by one of "
            + $"{Projects.ProjectDetector.Looked}; where it finds none it writes no legs, and says so, naming what it looked for. A leg declared of a "
            + "processor no leg was of has its build directory ignored by the next init.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Where the repository's own path leaves a run of a workflow it declares, or else a worktree, too little room under this "
            + "machine's path limit, init says so in a note, as the start or create-worktree would refuse it, and with the longest "
            + $"worktrees.pathBudgetReserve it would fit with where one would ('{ToolPackage.Command} help worktrees').");
        builder.AppendLine();
        builder.AppendLine("init adds these rules to .gitignore inside a marked block, replacing that");
        builder.AppendLine("block on later runs and leaving every other rule untouched. It then asks git which");
        builder.AppendLine("rule decides each path the block rules on, and names in a note any rule that turns");
        builder.AppendLine("one the other way: one git follows undoes the block there, and one the block");
        builder.AppendLine("overrules does nothing there - named only where taking it out would take from git");
        builder.AppendLine("nothing the harness keeps: no path the block rules on, none of its own files - its");
        builder.AppendLine("configuration, a placeholder, an action's files, an anchor registry - and no");
        builder.AppendLine("directory those are in, as git reads every ignore file the tree has, its");
        builder.AppendLine("info/exclude and configured excludes file among them. An allowlist's re-include of");
        builder.AppendLine("the slot a placeholder is kept in is overruled for the slot's contents and needed");
        builder.AppendLine("for the placeholder, since git never looks inside an excluded directory, so it is");
        builder.AppendLine("not named. A rule agreeing with the block is not named, however it is spelled.");
        builder.AppendLine("'.env', which many repositories ignore, is named: it takes the whole runner/.env");
        builder.AppendLine("and workflows/.env directories, and git re-includes no placeholder from an");
        builder.AppendLine("excluded one. A rule re-including a directory the block ignores, such as each");
        builder.AppendLine("host's under sshItems, is named too, though git itself names none for the files");
        builder.AppendLine("below it. A path git will not answer about - one beyond a symbolic link - is named");
        builder.AppendLine("with git's reason, and the rest are still asked. runs is ignored by name, with no");
        builder.AppendLine("trailing slash, so one kept on another disk through a link is ignored as the link");
        builder.AppendLine($"it is. The worktrees root, the orchestrators directory, {HarnessLayout.MutationsDirectoryName}, {HarnessLayout.LegsDirectoryName},");
        builder.AppendLine($"{HarnessLayout.SideTasksDirectoryName}, {HarnessLayout.DownloadsDirectoryName} and {HarnessLayout.PackagesDirectoryName} are kept in git by their placeholders, so each reads as not ignored itself while");
        builder.AppendLine("everything made in it is, and none can be a link: init names one it finds, and");
        builder.AppendLine("writes nothing through it. Sync withholds each by name, so init names one that held");
        builder.AppendLine("files of the repository's own before, and changes none of them. Each copy in them is a");
        builder.AppendLine("whole copy of the tree, so a program of the repository's own that walks the tree");
        builder.AppendLine("from its root - a census, a guard over every file - must leave out what the block");
        builder.AppendLine("ignores, as git does, or it reads every file once more for each copy kept there.");
        builder.AppendLine();
        builder.AppendLine("A block an earlier build wrote under the markers of the tool's former name");
        builder.AppendLine($"('{GitIgnoreManager.RetiredBeginMarker}') is the managed block too: init");
        builder.AppendLine("rewrites it in place under the current markers and says so, and none of its lines");
        builder.AppendLine("is read as a rule of the repository's own.");
        builder.AppendLine();
        builder.AppendLine("init writes the tree it runs in, a worktree's own included: its configuration - a");
        builder.AppendLine("copy of the main checkout's, where the worktree was running on that one - its");
        builder.AppendLine(".gitignore and its placeholders. The main checkout is left as it is, but for an");
        builder.AppendLine("anchor registry git ignores, created there where it is missing.");
        builder.AppendLine();
        builder.AppendLine("Ignored state lives in the main checkout. A worktree receives the tracked part of");
        builder.AppendLine(".harness-config through git but never the ignored part, so connection data and the");
        builder.AppendLine("run lock resolve back to the originating checkout - but for its holds on a host's");
        builder.AppendLine("copy, kept in this machine's own record of them for the user, so every tree that");
        builder.AppendLine("names one copy - a separate clone, its own main checkout, among them - meets one");
        builder.AppendLine("lock there. Windows and its WSL keep one such record, the Windows user's, which");
        builder.AppendLine("WSL - told by WSL's own marks of one: its interop, its state directory, a mount of");
        builder.AppendLine("a drive by whatever type, never the kernel's name alone, which a container on WSL's");
        builder.AppendLine("kernel carries too - reaches through its mount of the drive, asking Windows where it");
        builder.AppendLine("is through its");
        builder.AppendLine("interop, so a run or a sync of either holds a copy off from the other, each change");
        builder.AppendLine("of it made under a claim file beside it, '<record>.lock', which both systems honour");
        builder.AppendLine("and its holder removes as the change ends - named by Windows' MachineGuid alone, so");
        builder.AppendLine("a Windows that cannot read it is refused it, saying why; a holder is");
        builder.AppendLine("told by the system it runs on, never by the machine's name, and one of the other");
        builder.AppendLine("system stands until --force-lock takes it (a command without that option - sync,");
        builder.AppendLine("a worktree's deletion, clean, an agent - names instead every lock file the hold is");
        builder.AppendLine("kept in - for a host's copy, this machine's record of the holds and the tree's own");
        builder.AppendLine("lock.json - each to be removed once that holder has ended, as removing fewer leaves it");
        builder.AppendLine("held, and what removing it does; the option takes what stood as its command began, and");
        builder.AppendLine("what another run took since is met as without it) - as a log directory's or a mutation");
        builder.AppendLine("worker's owner does, every other record of a process (a flow's owner, the claim on");
        builder.AppendLine("a record both systems change, which no command takes: its wait names its file,");
        builder.AppendLine("removed once its holder has ended or, where it can be read, is known to hold nothing)");
        builder.AppendLine("told by its system alike and never taken back from the other - each recording its system");
        builder.AppendLine("in a file beside it, '<record>.systems', which a release before this one never reads,");
        builder.AppendLine("so each record still reads as that release wrote it; a record with none beside it is");
        builder.AppendLine("told by its machine's name, as before. A record of holds a power cut left empty or");
        builder.AppendLine("as zeros names nobody, so no --force-lock is asked for it: it holds nothing where");
        builder.AppendLine("this machine started after it was written, which ended every run here, said once and");
        builder.AppendLine("written anew by its next change, and is refused where that start does not tell it, as on");
        builder.AppendLine("a share this machine reaches. In a WSL distribution Windows is asked when it started,");
        builder.AppendLine("whose start ends the runs of both, and the record is refused where it does not");
        builder.AppendLine("answer. On Windows a shut-down with fast start-up on, a sleep and a hibernation are no");
        builder.AppendLine("start: Restart is. A tree");
        builder.AppendLine("this machine itself shares is judged by its start too, though a run on another machine");
        builder.AppendLine("may have written the record: after a power cut of the machine that keeps the tree, let");
        builder.AppendLine("no run on another go on in it. Each hold on a host's copy is written in the");
        builder.AppendLine("tree's own run lock as well, where a release before this one looks for it, so a");
        builder.AppendLine("run of that release on the same system never takes a copy this one holds, and a");
        builder.AppendLine("hold that release keeps there is honoured too; a run of that release on the other");
        builder.AppendLine("system judges a hold by the machine's name, as it judges its own, and one in a");
        builder.AppendLine("separate clone reads only its own lock file.");
        builder.AppendLine("A run's records are an");
        builder.AppendLine($"exception, and so are a tree's {HarnessLayout.MutationsDirectoryName} and {HarnessLayout.LegsDirectoryName}: each belongs to the tree that");
        builder.AppendLine("ran or made it, so a run started inside a worktree writes its records there, and");
        builder.AppendLine("build, test, run and check-mutations name the directory in");
        builder.AppendLine("their output - from the tree's top where typed there, else whole - and as runDirectory in --json. A run of one leg");
        builder.AppendLine("ends on one line that names the log of the phase that did not pass, or else the run's");
        builder.AppendLine("directory. Of several, each leg that kept records has a line of");
        builder.AppendLine("its own naming its directory and the logs in it - 'logs of <leg>[ on <host>]' - in the");
        builder.AppendLine("run's closing lines, from the run's directory where it is below it, and, at a");
        builder.AppendLine("terminal, whole as its verdict is said; and as records and the phase logs as");
        builder.AppendLine("logs in --json, a host's paths with its home written as ~ (see");
        builder.AppendLine($"'{ToolPackage.Command} help legs'). Each names its run");
        builder.AppendLine("too, and as runId in --json, however it ended - in its first line, 'run <id>', at a");
        builder.AppendLine("terminal, with --verbose and beside --json, and elsewhere in the path of its records, or in");
        builder.AppendLine("that line where it ends naming none, or once it has gone on for a minute: a run");
        builder.AppendLine("refused before it had a directory keeps no records, and is cited by that id alone.");
        builder.AppendLine("check-mutations --list begins no run, and names neither.");
        AppendWrapped(
            builder,
            $"A run's directory holds its own record too, {Execution.RunLog.FileName}: one line of JSON appended for each thing the run "
            + "tells as it goes - that it began, the legs it placed and where each works, each copy made, each stage of an admission, "
            + "the run a host runs a leg under, each phase as it begins and ends, each leg's line as the ledger writes it - and last the code, the verdict and the line it "
            + "ended on, whatever ended it. A run killed where it stood keeps every line told until then; a line the disk refuses is "
            + "said once and never ends the run.");
        builder.AppendLine("Beside each phase's log, '<phase>.log', is '<phase>.clock': when each write to the log");
        builder.AppendLine("was made, by the monotonic clock of the machine that ran it. It is no evidence of the");
        builder.AppendLine("phase: one that cannot be written is said, and the phase goes on.");
        builder.AppendLine("A host runs a leg under a run of its own: the dispatcher names it once, '<leg>: run");
        builder.AppendLine("<id> on <host>', never relaying the host's own line, and the leg's --json holds it as");
        builder.AppendLine("hostRunId. The log of the phase such a leg did not pass is brought back as it ends,");
        builder.AppendLine("into this run's records beside a local leg's ('<leg>/<phase>.log'), and the leg's --json");
        builder.AppendLine("names it as logBroughtBack; one that cannot be brought back is said on the leg's");
        builder.AppendLine("progress, and named on no line. Whatever such a leg reached, the line its host");
        builder.AppendLine($"answered is kept there too, as a ledger of the one leg ('<leg>/{Execution.LegRecords.HostLedgerFile}'),");
        builder.AppendLine("naming where its records and each log are on the host as the host spells them; the");
        builder.AppendLine("closing lines of a run of several name it ('ledger of <leg> from <host>: <file>'), and --json as hostLedger.");
        builder.AppendLine("Action files are tracked, so a worktree has its own and a runner acts on the tree it");
        builder.AppendLine("was asked about.");

        return builder.ToString();
    }
}
