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
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    /// <summary>What the orchestrators topic says of a session's output logs (<see cref="FlowOutputLogs"/>), held to the code by its tests.</summary>
    internal static string OutputLogsSaid
        => $"Output logs. {FlowService.RunCommand}, {FlowService.ResumeCommand} and {FlowService.AnswerCommand} given "
            + $"{FlowOutputLogs.Option} <file> write one zip at <file> - read from the directory the shell stands in - holding "
            + "everything needed to understand the run and to put right what it met; given none, they write none, and no "
            + "configuration key asks for it. It is written at every end of the command - done, failed, paused on a question, "
            + "stopped, refused before a run was reached or after, a failure the command caught - whole each time, through a file "
            + "beside it that then replaces it, so a resumed run's zip holds the whole run and a crash never leaves half a zip; "
            + $"and it is named as every record of a run is, the last line naming them ({FlowOutputLogs.Record}: <file>) and "
            + $"{FlowReports.RecordsMember}.{FlowOutputLogs.Record} in --json. A path that is a directory, inside "
            + $"{HarnessLayout.OrchestratorsDirectoryName}/, inside the repository's main checkout or one of its agents' trees "
            + "where that tree does not ignore it - git's ignore rules read as a status reads them, a path the tree tracks never "
            + "ignored: the zip would be one of the tree's uncommitted files, handed to every agent a run of it makes - or below a "
            + $"file is refused ({HarnessExit.Refused}) before anything runs, nothing started; one no file can be at - text the "
            + "platform cannot express, a name the system takes no file by, a link on its way that leads round, found by the "
            + "harness's own walk of the links on every system - is a usage "
            + $"error ({HarnessExit.UsageError}), as for every option naming a file; one whose way could not be looked at "
            + "or whose directory could not be made ends in the code of a file failure the "
            + $"harness met ({HarnessExit.FileFailed}), and one git could not say a tree holds unignored in the code of what git "
            + "met, nothing started either; any other "
            + "work tree, another project's, a worktree of a bare repository or a repository at the home, is none a run hands or "
            + "folds from, and takes the zip. "
            + $"The zip holds {FlowOutputLogs.RunFolder}/ - the run's "
            + $"whole directory, its folders kept - {FlowOutputLogs.ConfigName}, the configuration the run was read with, and "
            + $"{FlowOutputLogs.ManifestName}, the place to start reading: what was run and the command line, the build and the "
            + "system, how the command ended and why, the run's name, workflow, state and open questions, the command's own "
            + "output - its --json document, and every line it wrote - every entry with its size, and what was left out and "
            + "why. Left out, each named: every link and junction, never followed, for one could lead outside the run; every key "
            + "store and dotenv file at any depth, each copy the run keeps of one by its digest alone - one an agent was handed, "
            + "or a side of one an agent changed itself - and each copy kept so that no readable record names, a copy an agent "
            + "was handed no seed of it that reads names or a side of a change, for it may be one; the run's "
            + $"{HarnessLayout.OrchestratorTempDirectoryName}/; a reporter's and an analyst's Claude Code temp in its call's directory "
            + $"({OrchestratorLayout.AsksDirectoryName}/*/{Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}/, "
            + $"{OrchestratorLayout.AnalysisDirectoryName}/*/{Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}/); the caches of its codebase graph made again from the tree "
            + $"({string.Join(", ", FlowOutputLogs.GraphCaches.Select(cache => $"{OrchestratorLayout.GraphDirectoryName}/{cache}"))}); "
            + "and each agent's worktree, which is outside the run. Every byte of it is held to the mask this command "
            + "built as it read the configuration and those its sessions kept the run's records through, never built again at the end - every secret the configuration appoints "
            + "that the key slot answers, as the command and each session began; every form each web-search key a step was given is sent in; "
            + "and every gh login token a step came to hold - each masked as itself and as its bytes in UTF-8 and in UTF-16 of "
            + "either byte order, the configuration, the command line and the output among it. A resumed run's zip is masked "
            + "by this command's masks alone: an earlier session's records were masked as they were written, but a file it "
            + "kept as it came may hold a secret since rotated out of the slot or taken out of the configuration, for nothing "
            + "derived from a secret is kept from one session to the next. Where no mask could be built - the key slot does "
            + "not read, the configuration's providers do not resolve - every place the run's layout marks as holding what no mask was "
            + "applied to is left out whole, each named with why, and so are the command's output and what the run's questions ask in the "
            + "manifest, whose command line is masked of every --input value and --text: "
            + $"{string.Join(", ", OrchestratorLayout.RunPlacesKeptAsTheyCame.Select(PlaceSaid))}; and in each attempt's "
            + $"directory ({string.Join(", ", OrchestratorLayout.AttemptDirectories.Select(attempt => attempt + "/"))}): "
            + $"{string.Join(", ", OrchestratorLayout.AttemptPlacesKeptAsTheyCame.Select(PlaceSaid))}. "
            + "Nothing is capped or dropped: a file that could not be read whole is said "
            + "so. A zip that could not be written is said in its place and named nowhere, and the command's code stands - save "
            + $"a defect of this tool's, which ends it as one does ({HarnessExit.InternalError}). A command line the parser "
            + "refuses writes none, for no command began.";

    /// <summary>A place of a run's directory as the help names it: a directory with its trailing separator, a file as it is, and what it holds.</summary>
    internal static string PlaceSaid(RunPlace place)
        => $"{place.Path}{(place.IsFile ? string.Empty : "/")} ({place.Holds})";

    private static string RenderOrchestrators()
    {
        var builder = new StringBuilder();
        var command = ToolPackage.Command;

        builder.AppendLine("Orchestrators and their agents");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An orchestrator is a session that runs agents side by side, each in a worktree of its own. Everything it and its "
            + $"agents keep is in the main checkout, under {HarnessLayout.OrchestratorsDirectoryName}/<orchestrator>/, never in a "
            + "worktree, so another session - on another account, or after this one ends - takes the work over by reading it:");
        builder.AppendLine();
        AppendColumns(
            builder,
            [
                ($"  {OrchestratorLayout.RecordFileName}", "its record: name, model, createdAt, parallel, session"),
                ($"  {OrchestratorLayout.LogsDirectoryName}/<name>{OrchestratorLayout.LogExtension}", "a JSON line for each run that reached it or one of its agents, refusals included; a dry run writes none"),
                ($"  {OrchestratorLayout.LogsDirectoryName}/<agent>/", "the agent's Claude transcripts, kept when it is deleted"),
                ($"  {OrchestratorLayout.WorkDirectoryName}/<agent>/", "the agent's scratch and task files"),
                ($"  {OrchestratorLayout.PlansDirectoryName}/<name>/", $"plans: its own - of a run, {OrchestratorLayout.FixPlanNameOf("<question>")} for each question answered plan - and a directory for each agent"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.RecordFileName}", "the agent's record: name, model, createdAt, base, state, closing; whether its own changes are kept, in a file beside it, agent.json.changes-kept, naming the record and its seed as written, so a release before this one acting on the agent leaves them unsaid"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.SeedFileName}", "what it shares with the main tree: each path handed or folded"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.SharedDirectoryName}/<sha256>", "the bytes of each file it shares, kept to merge from"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.RowsDirectoryName}/<ID>/", "an anchor row it files, a file for each cell"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.AppliedRowsFileName}", "the rows its folds applied, each as declared then"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.IssuesFileName}", "what an agent of a run said of the issues it filed, changed or closed, a line a call, which its fold makes their rows of"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.EvidenceDirectoryName}/", "its evidence roots' files, kept when it is deleted"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.SessionsDirectoryName}/<id>/", "API clients only: one conversation with the provider, in the provider's own form"),
                ($"  {OrchestratorLayout.AgentsDirectoryName}/<agent>/{OrchestratorLayout.StepsDirectoryName}/<step-key>/", "one step the agent runs, or that runs in or for its worktree: everything of the step, its handoff.md where one stopped it"),
                ($"  {OrchestratorLayout.StepsDirectoryName}/<step-key>/", "one step of the run that no agent owns, the create-agent that makes an agent included, under its step key ('dssharness help layout'); every step the run drew holds what its work measured (`measure` in step.json and steps.jsonl: when it was ready, its waits by cause whole across sessions - the machine holding every leg of it still to run among them, a wait on its dispatch queue keeping the class of it and each tenant waited behind - its run time, its pause, a crash's among it, how many times its machine held it back or let it start again (`holds`), and one entry per attempt - each run of it, what served it, its spend in a part for each model that served it and each price its turns were counted at, copied as they were (a conversation past a model's largePrompt.overTokens has one at each set of its prices), the tokens by kind, the dollars, the turns, the tools with their failures and denials, the compactions, the pages past the first its graph calls asked for, a machine step's legs - with the advisor's spend beside them; the run's `spent` is the sum of its steps' and of what the advisor spent on the run's own question, its budget's - kept as `spent.advice`, its records under steps/<step-key>/advice/<n>/ of the instance run; a hold or let-go of the step's machine that is all that changed of it is said by a `holds` entry of a steps.jsonl line alone and rewrites no file of the step's own, so a running step's step.json is folded with the holds the log said since by every reader and by the resume), and an attempt a crash cut off is completed at the resume from the step's own records: a reason step's stored stream, charging only what its record had not, and a machine step's ledger in its directory, its legs and where its work stopped"),
                ($"  {HarnessLayout.OrchestratorTempDirectoryName}/<launch>-{Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}/", "the temporary directory of a claude-code launch's own process where a mechanism holds it - a reporter's or an analyst's apart, kept in its call's own directory - one directory a launch, named by a hash of the launch's own directory - made by its client, its TMPDIR and its CLAUDE_CODE_TMPDIR, its /tmp under bubblewrap - held for the run's life and never in the user's own places; taken away whole with the run's directory"),
                ($"  {HarnessLayout.OrchestratorTempDirectoryName}/{OrchestratorLayout.AdvisorCopyName}[-<n>]/", "the copy of the main tree's HEAD the run's advisor reads for a step that works in no agent's tree: a repository of its own at that commit, borrowing this checkout's objects as an agent's tree does, moved to each new one in place, a numbered one for an asking that reads another commit beside it, taken away after unless it was stopped; all taken away with the run"),
                ($"  {HarnessLayout.OrchestratorTempDirectoryName}/{OrchestratorLayout.AdvisorTestsName}[-<n>]/", "the copy an advisor that asked for one runs tests in: gone once it ends, or with the run"),
                ($"  {HarnessLayout.OrchestratorTempDirectoryName}/{OrchestratorLayout.RerunCopyName}[-<agent>]/", "the copy of the main tree, or of an agent's tree, that red tests are run again in without one work item's changes: a repository of its own at the commit the tree stands on, borrowing this checkout's objects as an agent's tree does, moved to it in place where that moves - made again only where it cannot be, saying why - kept between runs and moves so its builds stay incremental, and taken away with its agent and with the run"),
                ($"  {HarnessLayout.OrchestratorTempDirectoryName}/{Orchestration.Flow.SweepStepRunner.CopyPrefix}<step-key>/", $"the copy a {Mutations.MutationService.CommandName} step sweeps its arms on: a repository of its own at the commit its base names, borrowing this checkout's objects as an agent's tree does, the item's own newest where it names the item, made as the step starts and taken away as its legs end, however they end, both under the main tree's write lock; one an earlier attempt of the step left - a stop, a pause or a crash - taken away as it runs again, and made again where it was: under the step's dotted instance id where an earlier release left it there"),
                ($"  {OrchestratorLayout.ListedDirectoryName}/<digest>.json", "a leg's tests as a list_tests call of the run listed them, one file for each leg and each state of a tree - its commit and what differs from it -, which answers the next such call with nothing built; taken away with the run"),
                ($"  {CommittedHarness.DirectoryName}/<digest>/", "each commit's .harness-config the run's leg tool calls read and run_runner offers from, one copy for each address of it - a digest of what it holds and of the build of the tool that writes it: written once, by the first call whose commit holds it, into a part beside it moved into place whole, and read by every call after it - so a build is handed one path while that directory is unchanged - never rewritten, its files read-only, so no one edits it, and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a value of its host's env there; a step whose program, start, word or env value lies in it started at, in and handed a copy of the call's own in the call's records, made from what the commit wrote; kept for the run's life and taken away with the run's directory"),
                ($"  {HarnessLayout.OrchestratorArtifactsDirectoryName}/", "the run's artifacts, made with the run and kept for its life: read and copied wherever they are asked for while it runs, and taken away with the run's directory"),
                ($"  {HarnessLayout.OrchestratorInputsDirectoryName}/<input>/", "the file one of the run's own file inputs named, copied as the run starts - committed or not - and kept for its life: what every step of every session reads for that input, whatever became of the file since, and every agent of the run reads; taken away with the run's directory"),
                ($"  <step>/{OrchestratorLayout.ChildrenDirectoryName}/<session>{OrchestratorLayout.ChildExtension}", "in either kind of step, on Linux and macOS: a session a contained child of the step leads while it runs, or the process group a phase of its legs - a set-up's up command apart - its keepAwake command or what carries a leg to a host leads while anything is in it"),
                ($"  {OrchestratorLayout.FlowFileName}", $"a run's facts - its status, what it spent, what is asked of its engine - written whole at each change, with how many bytes of {OrchestratorLayout.StepsFileName} are the run's: the two are the truth a resume goes on from; the state of a run a release up to 0.7.2 began, its inputs and its steps in it, is refused, naming it"),
                ($"  {OrchestratorLayout.StepsFileName}", $"a run's inputs, its steps and the redirects it owes - where a handler is still to send the run back -, and a line for each change of them: the steps it takes back, by name, and each it makes or changes, whole - save one whose machine's hold or let-go is all that changed of it, which the line says by that hold alone (`holds`) - and each redirect decided, made or given up, or asking another question (`redirects`); a line is on the disk before {OrchestratorLayout.FlowFileName} names it, and what the log holds past that is no part of the run"),
                ($"  {OrchestratorLayout.WorkflowStatusFileName}", "a run's status for a person: how it stands, its progress and what it waits on, of one size whatever the run; written whole as each pass of the engine ends, where it changed"),
                ($"  {OrchestratorLayout.WorkflowPlanFileName}", "a run's plan for a person: every step of its definition, numbered as its records name the steps (place), with its status, its first start and last finish, its seconds so far and how many of its instances stand in each state, never one of them (list-orchestrator <run> --steps lists those); a log - a line that says whose it is, one that puts every step as the run is made, then, as each pass of the engine ends, a line that puts again, whole, each step whose counts that pass turned and no other, so a reader takes each step's last entry; one that does not read as a plan is made again whole the next time it is written - by a pass that turned a step, or a session's first write - a warning saying why"),
                ($"  {OrchestratorLayout.FreedFileName}", "what the end of a run took away, by itself, of what nothing used any more, on each machine, what it left and why, and which older runs stood unfinished ('help space')"),
                ($"  {OrchestratorLayout.FreedDirectoryName}/<agent>", "how many bytes the builds in the tree of an agent came to here as a step of the run deleted it, which that file sums"),
                ($"  {OrchestratorLayout.DefinitionFileName}", "the workflow's definition as the run began with it, every step an entry of its own beside where its parent stands, so it grows with the steps alone however deep they nest, and its digest is taken over that text with the path the definition was read from left out and without the file's last line end; one a release up to 0.7.2 froze, each step inside its parent, is refused, naming it"),
                ($"  {OrchestratorLayout.QuestionsFileName}", "every question the run raised, its answers, and who gave each; a line for each change, as the folds are"),
                ($"  {OrchestratorLayout.BuildOutputsFileName}", "what the run found out of the projects that declare no buildOutputs: each file found, what shows it and who named it, until config.json holds them ('dssharness help workflows')"),
                ($"  {OrchestratorLayout.ConfigWriteFileName}", "what the run is writing into config.json, there from before the write until it is committed or put back: a step that finds it left by a stop commits what it says, or asks a person where the file was changed since"),
                ($"  {OrchestratorLayout.RefusedKeysFileName}", "each key a provider refused in the run, by its name and never its value, with the session it was refused in: every step that starts later in that session passes it over, and a run resumed asks it again"),
                ($"  {OrchestratorLayout.UpdatesFileName}", "every plan update the run took - who asked it, its plan, each piece of work it brings to rest or adds, and what became of it; a line for each change, as the folds are"),
                ($"  {OrchestratorLayout.NotesFileName}", "every note sent to the agent at work on a work item, by another item's agent or by a person: who sent it, for whom, about what place, and what it says; that it was given stands in the step's told.jsonl"),
                ($"  {OrchestratorLayout.FoldsFileName}", "the ledger of the run's folds: each path a fold means to write, what the main tree held there before it and what it left, and each commit a commit step staged of them and what became of it; and each time an agent's own change left it otherwise: by a refresh or a rebase that takes in what both trees changed, or by a command run by hand - a fold, a deletion, a refresh, a rebase or a seed; a line for each change, which holds each entry it makes or changes whole, the newest of an entry standing; the .json of its name that a release up to 0.7.2 kept it whole in, and every record of a run kept so, is refused, naming it"),
                ($"  {OrchestratorLayout.OwnChangesDirectoryName}/<id>.json", "what one entry of that ledger - a fold, or a refresh or a rebase - took of its agent's own change, never of what the agent was handed: each declaration it added, changed or took out, each file no declaration tells with what of it changed, both sides of each file by their digests, what led from what it changed before it, as the graph told it or why it could not, and each thing that could not be told, with why; written before the entry that names it, and kept for the run's life"),
                ($"  {OrchestratorLayout.OwnChangesDirectoryName}/<id>.jsonl", "what one fold's write wrote into the main tree, written down as it goes: a line for each path with what it left there, one before each merge and each registry with what it is to leave, and one more before it records what both trees hold as shared; so, where it is cut off, what it wrote is told from what another did"),
                ($"  {OrchestratorLayout.OwnChangesDirectoryName}/{OrchestratorLayout.OwnContentsDirectoryName}/<sha256>", "the bytes of one side of a file an agent changed itself - what both trees held, or the agent's own, never what a fold merged them to, so its change can be taken out and everyone else's left - and, of an anchor registry its rows change, the file before and after them; one file for each content, whatever names it, written before any record that names it, and kept for the run's life"),
                ($"  <step>/{OrchestratorLayout.StepRecordFileName}", "in either kind of step: the step's own record"),
                ($"  <step>/{OrchestratorLayout.StepOutputFileName}", "the step's output, as its schema took it, on one line"),
                ($"  <step>/{OrchestratorLayout.HandoffFileName}", "the handoff a stop cut the step off with, until its next attempt is given it"),
                ($"  <step>/{OrchestratorLayout.StepToldFileName}", "what plan updates told the step and the notes its agent was given, a line for each telling and each taking out of one"),
                ($"  <step>/{Agents.StoredStream.FileName}", "a step an agent works: its stored stream, every event of every attempt but the pieces its text arrived in, one JSON object to a line, masked"),
                ($"  <step>/{Agents.StoredStream.LogIdFileName}", "beside it, which stream it is: an id made with it, a new one each time the stream is made again"),
                ($"  <step>/{Agents.AgentRunner.ResultFileName}", "a step an agent works: how its last attempt ended"),
                ($"  <step>/{OrchestratorLayout.StepNotesFileName}", "a reason step: what its agent left for whoever goes on, masked"),
                ($"  <step>/{OrchestratorLayout.StepUserFileName}", "a reason step: its first user message as it was sent, masked"),
                ($"  <step>/{OrchestratorLayout.PolicyFileName}", "a reason step: the policy it started under, the agents' configuration as each start read it"),
                ($"  <step>/{OrchestratorLayout.StepUntrackedFileName}", "a reason step whose writes narrow its worktree: the paths the worktree held untracked as the step first started, which tell its own making apart"),
                ($"  <step>/{OrchestratorLayout.StepOutsideDirectoryName}/", "a reason step whose writes narrow its worktree, on a machine with no isolation: what that worktree held outside them before a program of its agent's ran, until all it changed there is put back"),
                ($"  <step>/{OrchestratorLayout.StepReplacedDirectoryName}/<n>/", "a reason step started again after the engine was killed while such a program ran: what stood where a file was put back, a person's edit among it"),
                ($"  <step>/{OrchestratorLayout.StepLedgerFileName}", "a leg step: its legs' ledger, as --json gives it"),
                ($"  <step>/{OrchestratorLayout.StepTreeFileName}", "a test step in an agent's worktree: what the tree held as its legs ran, which tells a green run of an edited tree apart"),
                ($"  <step>/{OrchestratorLayout.AffectedAskFileName}", "a work item's test step: what it asked of its item's changes before any of its legs ran, even where it was then skipped"),
                ($"  <step>/{OrchestratorLayout.StepLogsDirectoryName}/", "a leg step in an agent's worktree: each red leg's phase log that did not pass; a ci-wait step: each red job's log"),
                ($"  <step>/{OrchestratorLayout.StepPagesDirectoryName}/", "a reason step given the graph tool or read_result: the whole result of each graph ask of more than one page, and where each page of a call's whole result begins"),
                ($"  <step>/{OrchestratorLayout.StepCommitMessageFileName}", "a commit step: the message it commits with"),
                ($"  <step>/{OrchestratorLayout.StepPullRequestBodyFileName}", "a pull-request step that opened one: the body it opened it with"),
                ($"  <step>/{OrchestratorLayout.StepFoldFileName}", "a fold, delete-agent, refresh or rebase step: what its dry run named and stood, the question it asked, each consent given by name, how its apply ended"),
                ($"  <step>/{OrchestratorLayout.StepTargetsDirectoryName}/<agent>/", "a refresh or a rebase of others or of source: what it did to each target, as above"),
                ($"  <step>/{OrchestratorLayout.ProofFileName}", "a test step with a red leg: its proof of who broke each red test - each run it made, each view of a copy, each test's runs, verdict and owner - written as each run ends, whole once it ended ('help workflows')"),
                ($"  <step>/{OrchestratorLayout.ProofDirectoryName}/<n>/", "the ledger of each run that proof made, numbered from 1"),
                ($"  <step>/{ReportedReds.FileName}", "a triage of an older issue whose evidence cites red tests: how each came out on the run's base commit, twice, before any model was asked"),
                ($"  <step>/{ReportedReds.DirectoryName}/<n>/", "the ledger of each of those two runs"),
                ($"  <step>/{OrchestratorLayout.StepGraphFileName}", "a reason step that has a codebase graph: the line of its prompt - what its pack cost, or why none was given - one line for each call of the graph tool, and one for each escape of its narrowing of reads and each whole read that narrowing answered with the file's outline"),
                ($"  <step>/{OrchestratorLayout.StepWorkingSetFileName}", "a reason step that has a codebase graph: the nodes it edited, served, read and found, which seed the packs of the steps after it ('help codebase-graph')"),
                ($"  <step>/{Agents.AgentCallRecords.WebFileName}", "a step whose agent asks the web: each address its web_fetch, web_download and web_search decided before it was asked, what each answered, and each search source's part ('help web-search'); written by every client whose step has the web"),
                ($"  <step>/{Agents.AgentCallRecords.DenialsFileName}", "a step whose agent's calls the engine decides, on every client: each call the policy refused, with its rule"),
                ($"  <step>/{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Pages.PageKey.CallPrefix}<digest>.txt", $"a step whose agent's calls the engine decides, on every client: an answer longer than a page, a message of the agent's a compaction gave by reference, or the continuation record the conversation began with, whole, named by the digest of the id read_result reads it by - the call's id, the message's ({Agents.StoredStream.MessagePrefix}<digest>), {Agents.Runtime.KeptResults.ContinuationId} - which read_result gives a page at a time"),
                ($"  <step>/{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Pages.PageKey.CallPrefix}<digest>.txt{Pages.TextBlocks.Extension}", "beside an answer whose lines head blocks - a search's hits beneath their file's path, and their declaration's name: where the file holds each block, and the digest of its bytes, so a page that begins inside one gives its head again"),
                ($"  <step>/{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Pages.PageKey.CallPrefix}<digest>{Agents.AgentCallRecords.PhaseLogExtension}", "a step whose agent ran one of this tool's verbs with harness_read: the verb's command line, what it wrote on both its streams and how it ended, beside the call's answer - what it wrote on its standard output, its document"),
                ($"  <step>/{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Pages.PageKey.CallPrefix}<digest>{Agents.Runtime.KeptResults.HandedExtension}", $"a step handed a file it reads by an id - a continuation's copy, the visits' file, the log of the paths changed, a red leg's log a leg tool's answer names by id - to a step that reads no file, or one its roots do not hold - and a file a {Agents.Runtime.AgentTools.ReadResult} refusal names - and every red entry it is handed with a digest, a leg tool's, its prompt's or its continuation record's: the file's path from the step's directory - the log the digest was read from, or, handed with none, the digest's own file - under the digest of the id ({Agents.Runtime.KeptResults.HandedPrefix}<digest>) {Agents.Runtime.AgentTools.ReadResult} reads it by"),
                ($"  <step>/{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Pages.PageKey.CallPrefix}<digest>{Agents.Runtime.KeptResults.HandedExtension}{Results.DigestKept.Extension}", $"beside it, the digest of a red entry handed the step, whole, which {Agents.Runtime.AgentTools.ReadResult} gives an item of by the same id"),
                ($"  <step>/{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Agents.Runtime.KeptResults.StreamKeptFileName}", $"a step whose stored stream was read, at the first ask of a well-formed message id not kept ({Agents.StoredStream.MessagePrefix}<digest>), for the messages an earlier release's compaction named and kept none of: written once the read kept every message of the agent's it reached beside the answers, under the id {Agents.Runtime.AgentTools.ReadResult} reads it by - empty where it read the stream whole, else the line it stopped at, a whole line that is no event, and why, or, where the stream's reader refused it in words of its own, no line and that its reader refused it - so the stream is read for them once"),
                ($"  {OrchestratorLayout.WebDirectoryName}/{OrchestratorLayout.WebSearchesFileName}", "the run's web search: what each source's lookups found, once for the run, and each query a source answered, which the same query again is answered from; written by every client whose step searches"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphManifestFileName}", "the run's codebase graph: the main checkout's manifest, every file it keeps with its blob, state and extract, as its last whole writing left it ('help codebase-graph')"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphJournalFileName}", "the manifest's journal: a line for each sync by paths and each check that changed the manifest since, naming each entry it put in and each path it took out"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphLookupsDirectoryName}/<digest>.json", "the graph's link - every node and edge, by each name, word and file an ask looks its answer up by - of the manifest of that digest: the record of the files that hold it, beside it as <name>.bin, read by place; each sync that links the tree writes them, a run's first among them and whether or not anything asks the graph yet, for each later sync, each agent's view and each comparison is linked from them; one that changed little writes a file of what changed over them, and the tree is linked again where one is not there or does not read"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphExtractsDirectoryName}/<ab>/<name>", "one file's extract, JSON deflated by gzip, written once, named by its blob, its path, its implementation and version"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphExtractsUnreadDirectoryName}/<ab>/<name>", "the mark of an extract a read of the graph found not to read and could not take out: the graph's next sync takes it for none there and makes it again, taking the mark out"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphSyncFileName}", "a line for each sync of the graph, and for each check that looked at a file the view keeps - what a sync of a view that failed - after an agent's write, or one the engine made of its own - owes the view among them, said by every ask of what a work item's changes affect over it until " + Codebase.CodeGraphSyncLine.TakesAPlace),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphViewsDirectoryName}/<agent>{OrchestratorLayout.GraphViewExtension}", "an agent's view of the graph: what its worktree holds that the base does not"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphViewsIndexFileName}", "the index of the agents' views, made again from their records: of each view, the writing of its record taken on, the extract it names at each path, and what a record about to be written names beside"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphViewsIndexJournalFileName}", "the index's journal: a line for each view written - before its record is, of what it names anew, and once it is, of what it names no longer - and for each taken out"),
                ($"  {OrchestratorLayout.GraphDirectoryName}/{OrchestratorLayout.GraphResolvedDirectoryName}/<view>/<language>/", "what a language's resolver keeps of a view's tree, made again from the tree: of C#, each project's record (projects/), the mark of each a read found not to read, which the next sync asks again (projects-unread/), what its generators and design-time builds wrote (generated/, intermediate/), each toolset's names (toolsets/), the plain project each toolset's calls of the machine are asked through (machine/), and the tree's index with its journal (index.json, index.journal.jsonl)"),
                ($"  {OrchestratorLayout.PreExistingIssuesFileName}", "each pre-existing issue the run listed, proven, one a person ignored, had planned or had a workaround built of saying so, by whom, the plan and what is still open; a line for each change, as the folds are"),
                ($"  {OrchestratorLayout.NextRoundFileName}", "each issue the run owes its next round, with its size and, once one did, the work item that settled it; a line for each change, as the folds are"),
                ($"  {OrchestratorLayout.AffectedTestsFileName}", "the run's record of affected tests: the units each test step that keeps them (affected) ran, under the key it filled, written before the step runs - which run.affectedTests reads - and what each leg of a work item's test step chose (filterFrom changes or both), under the item, never smaller, which filterFrom items reads leg by leg - and how each unit each of those steps ran came out, each red test with its verdict - one no unit it ran holds kept once for the run, red in every result of it - the newest kept - of a leg one ran under a filter as written, every test its run reported - which the gate reads as the item's own result; a line for each change, as the folds are"),
                ($"  {OrchestratorLayout.EventsFileName}", "the run's history, one event to a line, written after the state it tells of; an event of a step names the instance, and the declared step by its own name (`step`) and its number among the definition's steps (`place`), as the step's own step.json does - by its dotted path alone in a line an earlier release wrote"),
                ($"  {OrchestratorLayout.SpendFileName}", $"what each turn of an agent at work spent, one to a line as it ends, so list-orchestrator says the run's spend up to its last turn; {OrchestratorLayout.FlowFileName} and the step's own record say it with their next change"),
                ($"  {OrchestratorLayout.ReportFileName}, {OrchestratorLayout.ReportJsonFileName}", "the report of the run's last session"),
                ($"  {OrchestratorLayout.InboxFileName}, {OrchestratorLayout.StopFileName}", "an answer, and a pause or a stop, handed to the engine running the run"),
                ($"  ../<run>{OrchestratorLayout.OwnerFileName}", "beside the run's directory: the process whose engine holds the run"),
                ($"  ../{OrchestratorLayout.WebIndexesDirectoryName}/<source>/", "beside every run: the repository's index of a sitemap search source's site - its state, pages and fill's record"),
            ]);
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A row's cells are {ReportText.Listed([.. AgentRows.RequiredCells.Select(cell => cell + AgentRows.CellExtension), $"{AnchorCellNames.Priority}{AgentRows.CellExtension} where it declares one"], "and")}, "
            + "each read as write-anchor reads a cell file. "
            + "An agent's worktree is <worktrees.root>/<orchestrator>/<agent>, a git repository of its own that borrows the main "
            + "checkout's objects ('help worktrees'), which list-worktree and delete-worktree name "
            + "orchestrator/agent; the copies hosts keep of it are named orchestrator--agent. It holds the repository's submodules, as "
            + "told below. An agent can also be made to only "
            + $"read ({AgentService.CreateCommand} {AgentService.ReadsOnlyOption}): the engine makes one for a read-only reason step, and a "
            + "person has no use for one by hand. Its tree is made as every agent's is, at the main checkout's HEAD, and as each of "
            + "its steps starts the engine brings it to the main checkout's HEAD then, or to the commit the step names (commit, "
            + "'help workflows') - a forced detached checkout of that commit "
            + "and a clean of every file git does not track, ignored ones included - so whatever it wrote there before is gone; it "
            + "may write its tree and its work directory, and nothing it writes is ever folded, committed or pushed. A record an "
            + "older tool wrote, naming no tree, is given one as its next step starts. It records no session - --session beside "
            + $"{AgentService.ReadsOnlyOption} is a usage error - and delete-agent removes its tree, folding nothing and looking for no "
            + "transcript, and marks it deleted; --discard-uncommitted and the allowances have nothing to act on there, and it says "
            + "so. Agents write their handoffs, pause "
            + "and stop points as .md files in their own directory. Every command that writes an agent's records names where they are "
            + "on each way out once it has: its record, its seed, the directory of the bytes it shares where it keeps any, and the rows "
            + "its folds applied - each that is there.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Submodules. An agent's worktree holds each submodule its commit records, one inside another too, at the commit recorded, "
            + "so its legs build with that code. Each is a repository of its own there that borrows the objects of the main "
            + "checkout's. This tool fetches none: run 'git submodule update --init --recursive' in the main checkout before a run. One "
            + "the main checkout lacks, or lacks that commit of, is an empty directory in the worktree; "
            + $"{AgentService.CreateCommand} says so with the git command that brings it, and the agent is told the same. Worktrees made "
            + $"after it hold it; a live agent's is given it when {AgentService.RebaseCommand} next moves its base to a new commit; until then, make the "
            + "agent again. Which commit counts is what the worktree's commit records, "
            + "never where a submodule stands in the main checkout: commit a submodule's new commit in the main tree, and "
            + $"{AgentService.RebaseCommand} brings it to a live agent. {AgentService.RefreshCommand} and {AgentService.SeedCommand} hand over nothing of one. An agent "
            + "reads a submodule and builds with it, and changes one only where its work names a path in it: in any other its file tools refuse a write, no fold takes one, and "
            + $"what a program changed there {AgentService.FoldCommand} names, file by file, and leaves; {AgentService.RebaseCommand} names what it discards "
            + "where a submodule moves or goes. A find or a search over the worktree does not look into a submodule, and its "
            + "answer names each it left out: an agent searches one by giving its directory. The codebase graph holds none of a submodule's code. A worktree create-worktree makes holds each "
            + "as an empty directory, as git leaves it, until you run that git command in it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A run that changes a submodule. A run may change any submodule its approved plan names - a work item owns a path that spells the submodule's own; "
            + "**/*.c names none - or, where config.json says submodules.mayChange, those it lists alone. The question that approves the plan shows each "
            + "repository it changes, by the address its remote is pushed to, and your answer approves those alone. Where that is over ssh, git's own ssh is asked what your configuration makes of it (ssh -G, which "
            + "connects to nothing), and the question says the server and the port the push goes to where the address names another, the host it goes by way of (ProxyJump), and that nothing can tell the server where a "
            + "ProxyCommand leads there or ssh does not say. Where work made later - a further round's, the recovery's, a plan update's - names another, "
            + "the run asks you before anything is written there (submodule): yes, no, which fails that step, or abort. An approval given beforehand, by the run's input or its configuration, approves no submodule, "
            + "for nobody saw which repository it is: an unattended run stops and asks at the first step that names one. No step commits, pushes or opens a pull request in a submodule "
            + "nobody approved, or whose remote, or the server ssh takes its push to, is another since; what a ProxyCommand reaches is not followed. The plan's check asks first that the submodule stands in the main checkout at the commit recorded "
            + "and that its remote would take a push, by one that sends nothing; what is in the way of that you are asked at once (submoduleKept), and no planner is paid for it. A fold brings the agent's change to the main checkout's own checkout of the submodule. "
            + "The commit step commits there first, on a branch named dssharness-<run>, numbered where the submodule has such a branch, and the "
            + "main tree's commit records it. The push step pushes the submodule's branch first, and nothing of the main repository where that is refused; no push is "
            + "forced, and no branch somebody else made is moved, there or on the remote, nor the one the remote says is its default: where it says none, nothing is pushed. "
            + "What the harness writes there names nothing of the main repository - no name, branch, path or address - for others may read it; the pull request's title and the commit messages go there as they are written. The pull-request step opens the submodule's first, and the main one lists "
            + "them in the order to merge them. The run merges neither. A squash or a rebase of a submodule's pull request makes its commit another one: run "
            + $"'{command} {FollowSubmodulesService.CommandName}' then, in a checkout of the main pull request's branch, before you merge that. It records the commit each was merged as, in "
            + "one commit, and pushes the branch; it says so where there is nothing to do or one is not merged yet, and writes no default branch. The submodule's "
            + "own tests run only where a leg runs them.");
        builder.AppendLine();
        builder.AppendLine("Commands");
        builder.AppendLine($"  {command} {OrchestratorService.CreateCommand} <o> --model <id> [--parallel <n>] [--session <id>]");
        builder.AppendLine($"  {command} {AgentService.CreateCommand} <o> <a> --model <id> [--empty | {AgentService.ReadsOnlyOption}] [--session <id>]");
        builder.AppendLine($"  {command} {AgentService.SeedCommand} <o> <a> [--empty] [--force]");
        builder.AppendLine($"  {command} {AgentService.RefreshCommand} <o> <a> [<path>... | {RefreshRequest.AllOption}] [{RefreshRequest.ExceptOption} <path>]...");
        builder.AppendLine($"      [{RefreshRequest.StaleOption} <path>]... [{FoldAllowances.MergeOption} <path>]... [--apply] [--json]");
        var paths = $"[{FoldAllowances.MergeOption} <path>]... [{FoldAllowances.SettledOption} <path>]...";
        builder.AppendLine($"  {command} {AgentService.RebaseCommand} <o> <a> [--apply] [--json] {paths}");
        var rows = $"[{AnchorBatchRequest.NewOption} <ID>]... [{AnchorBatchRequest.AcceptLostOption} {AnchorRowCell.Form}]...";
        var over = $"[{AnchorBatchRequest.AcceptOverOption} {AnchorRowCell.Form}]...";
        builder.AppendLine($"  {command} {AgentService.FoldCommand} <o> <a> [--apply] [--json] {paths}");
        builder.AppendLine($"      {rows} {over}");
        builder.AppendLine($"  {command} {AgentService.DeleteCommand} <o> <a> [--apply] [--json] {paths}");
        builder.AppendLine($"      {rows} {over}");
        builder.AppendLine("      [--discard-uncommitted]");
        builder.AppendLine($"  {command} {OrchestratorService.ListCommand} [<o>] [--steps] [--questions] [--json]");
        builder.AppendLine($"  {command} {OrchestratorService.DeleteCommand} <o> [--delete-evidence]");
        builder.AppendLine($"  {command} {FlowService.RunCommand} <workflow> [--run <name>] [--input <k=v>]... [--json]");
        builder.AppendLine($"      [{FlowOutputLogs.Option} <file>]");
        builder.AppendLine($"  {command} {FlowService.ResumeCommand} <run> [--json] [{FlowOutputLogs.Option} <file>]");
        builder.AppendLine($"  {command} {FlowService.AnswerCommand} <run> <answer> [--question <id>] [--text <text> | --text-file <file>]");
        builder.AppendLine($"      [--again] [--json] [{FlowOutputLogs.Option} <file>]");
        builder.AppendLine($"  {command} {FlowService.PauseCommand} <run> [--all] [--json]");
        builder.AppendLine($"  {command} {FlowService.StopCommand} <run> [--now] [--json]");
        builder.AppendLine($"  {command} {OrchestratorStateService.CommandName} <run> [--steps <instance>... | --all] [--json]");
        builder.AppendLine($"  {command} {OrchestratorStateService.CommandName} <run> --raw {string.Join('|', OrchestratorStateService.RawNames)} [--steps <instance>...] [--from <cursor>] [--lines <n>] [--json]");
        builder.AppendLine($"  {command} {OrchestratorStateService.CommandName} <run> --item <name> [--transcript [--follow] | --diff [<file>]] [--from <cursor>] [--lines <n>] [--json]");
        builder.AppendLine($"  {command} {FlowService.ReadReportCommand} <run> [--steps <instance>...] [--by step|agent|model|provider|type]");
        builder.AppendLine("      [--top <n>] [--markdown] [--json]");
        builder.AppendLine($"  {command} {FlowService.AnalyzeReportCommand} <run> [--markdown] [--json]");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{OrchestratorService.ListCommand} lists the orchestrators, or the one named, their agents and where each stands, "
            + "and the worktrees below an orchestrator's directory that no agent records; for a run, its own lines from flow.json "
            + "and steps.jsonl and what its engine is doing - none, starting, a session's claim taking the run up, running, pausing while its "
            + "handoffs are written, recording the machine steps a "
            + "complete pause left running, stopping, a stop it applied ending its session, or gone, an owner recorded whose "
            + "process has ended - with each step instance (--steps: "
            + "its state, visit, attempt, agent and directory; a step behind a link at its agent's place or at the agents' directory named as "
            + "behind it, in the link's refusal, nothing looked at through it, and each such link named among the run's agents) and each question and what became of it (--questions). A run gone as it "
            + "is listed - a record of it not there or not read over it - is passed over, and the listing of it by name is refused "
            + $"({HarnessExit.Refused}) as one not there, never in that run's words; a run made again by its name as it is listed is "
            + $"passed over by a listing of every run, and the listing of it by name is refused ({HarnessExit.Refused}) as another "
            + "made since. A run that does not read - a step log of an older shape, a record that is none - is named by a listing "
            + "of every run with why and the way on, beside every run that reads (unreadable in --json, its name, directory, why, "
            + $"next and exitCode), and the listing then ends in the highest of their codes ({HarnessExit.Refused} for one that does not read). A run whose records do not read is put right or deleted, and is offered its deletion only where no engine may hold it; one that could not be read just now - another program held a file of it - is looked at again, never deleted. The listing of it by "
            + "name is refused with that why. --json prints "
            + $"the listing as one JSON document. {StoppedDocument}");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A run is an orchestrator a workflow's engine drives. {FlowService.RunCommand} validates the workflow and makes the run - "
            + "r<N>, one more than the highest there, or the name --run gives, held to worktrees.maxNameLength and refused where it is "
            + "taken (as being deleted where that run's deletion has begun) - with its record, its state (flow.json and steps.jsonl), its status (workflow.json, which says how many questions are open), its plan (workflow-plan.jsonl: every step of the definition with its instances counted, then a line for each pass that turned one), its questions (questions.jsonl, by their ids), its "
            + "plan updates (updates.jsonl), its pre-existing issues and its events, and claims it for its process (<run>.owner.json beside the run's directory). "
            + "A run starts from the main checkout's HEAD on a branch of its own, and records that commit and branch: it is refused "
            + $"({HarnessExit.Refused}), having made nothing, where HEAD is detached, where the checkout is on the branch the run's pull "
            + "request is opened against - the pull-request step's base, filled from the run's inputs and its name, else the "
            + "remote's default branch - where a merge is under way, and where changes are staged. Where the repository has a "
            + "remote and neither base can be told, the start says so, its branch held to none. "
            + "Only one run of a repository is unfinished with work in the tree at once: a start, or a session of another run, is "
            + $"refused ({HarnessExit.Refused}) while one is, and so it is where an agent's record of another run cannot be read. "
            + "A start that cannot write the run's record, its first status or its owner is refused by that failure's code, naming "
            + "the file, with everything it had made of the run taken back, so the name is free again - or what is left said, which is "
            + "to be removed first, save a folder left empty, which the next start by that name takes over. Each "
            + $"session drives the run until nothing more can run: done ({HarnessExit.Success}), failed ({HarnessExit.CommandFailed}, or "
            + $"{HarnessExit.Incomplete} where every failure that ended it was incomplete after its retries), paused on a question "
            + $"({FlowExit.Paused}), or paused or stopped on request ({HarnessExit.Cancelled}), and otherwise as what ended it - "
            + $"{HarnessExit.FileFailed} where a file the harness met failed, a full disk as it wrote the run's state, or its own memory ran out, {HarnessExit.Refused} "
            + $"where a refusal or a place it could not see past ended it, {HarnessExit.InternalError} where a defect did; a start whose "
            + $"declared workflow does not hold ends {HarnessExit.ConfigInvalid}, and one whose check of it could not run in that check's "
            + $"own code ({HarnessExit.ToolMissing} where git is missing for a remote use's fetch, {HarnessExit.CommandFailed} where the forge "
            + "was not reached with nothing standing in or git failed otherwise or answered what does not read, "
            + $"{HarnessExit.FileFailed} where the scratch directory the fetch's clone is made in could not be made, "
            + $"{HarnessExit.FileFailed} where the disk would not give or write a file of the workflow cache, "
            + $"{WorkflowCache.FailedExit} where the cache's own work could not be done). A session names each record it wrote, in text "
            + "and in --json, and an end in order writes the run's report (report.md and report.json) - one that cannot be written "
            + $"is said after the end's words, an end done then failed in that failure's own code ({HarnessExit.FileFailed} where a file "
            + $"failed) or, where the write met a place, refused ({HarnessExit.Refused}) - as is an end a place brought about - and any "
            + "other end keeping its own code; "
            + "a refusal inside the session "
            + "leaves the last session's - save a session a defect ends, raised unanswered (logged where the session's work met "
            + "it), and one a cancellation ends where it stands, raised unanswered and unlogged. "
            + $"{FlowService.ResumeCommand} goes on with a run from its records alone, where it stood, under the definition it began "
            + "with - refused where what the repository's entry for it says changed since, which is read in the main checkout "
            + "whichever tree the command was typed in, as a start reads it: the entry and the run's frozen "
            + $"{OrchestratorLayout.DefinitionFileName} are compared each as this build reads it - reclaiming the owner of an "
            + "engine that has gone, an owner record that does not read refusing it while it stays so, saying what lets the run be claimed again, "
            + "and saying so: what a stop or a crash cut off, and a failure that ended the run, run again as new attempts - a "
            + "group's that a member handed it going on in the visit that failed, where it stood, every step of it that finished "
            + "kept and only what did not run again, and one that failed by itself opened again as a new visit - save a "
            + "failure an answer fail ended - a group's that took such a failure and ended the run with it among them - which keeps the run stopped, "
            + "and a step a plan update ended in order, which stays ended; what that failure kept "
            + "from running is drawn again; a forEach whose items a crash kept out of the records opens them, never ending done with none; what the run owed - a failure or "
            + "an ending a pause recorded, the triage of an issue, a redirect - is made first; and every question and answer the run "
            + "has is kept. It goes on beside a question still open, and is refused only where nothing can run until one is "
            + "answered, having written nothing but what it takes up from the records first, refused or not - the run's state "
            + "reconciled with its steps' own records, and a question a step's own record held that the run's questions did "
            + "not; a question still owing its recommendation, deferred by a pause or a stop or left "
            + "sought by a crash, has it sought, a session an answer began, or one whose budget question is open, pauses on "
            + $"it instead, and a stop asked between sessions ends the session stopped. A record the run is made with that is missing is refused by name, and so is a question its questions.jsonl says was raised by no step of the run, which no answer could be applied to, and so is a run a release up to 0.7.2 began, whatever release has gone on with it since: its state of schema 1, its frozen definition with each step inside its parent, and a record it kept whole in one document are each refused, naming the file, by every command that reads it, and nothing of the run is changed - finish such a run with that release, or delete it with {OrchestratorService.DeleteCommand}. "
            + $"{FlowService.AnswerCommand} answers a question: handed to the engine running the "
            + $"run through inbox.json, which it reads every {FlowTimings.Default.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s, "
            + "or else a session of its own; with --again it changes the last answer a person gave - the one set the command shows - "
            + "within the minutes the workflow's amend.changedAnswerMinutes names and once, a change handed to a running engine "
            + "taken at the poll that first reads it, and one in the person's own words (--again --text \"...\" with no answer) weighed "
            + "first, as an idea is, the answer standing meanwhile and for good where the idea does not hold: both answers are kept, each with when it "
            + $"was given, in questions.jsonl, and a pause step whose answer changed is visited again done at once with the new one; "
            + "at a bound, the recovery's next visit is made on the answer as it stands when that visit is made, while a loop's, "
            + "a handler's and the budget's keep what the answer carried out gave them, and nothing that already ran is taken back. "
            + $"{FlowService.AmendCommand} amends the request a run was started with: handed to the engine running it through "
            + "inbox.json and taken at the poll that first reads it - weighed against the run as it stands then, never only when "
            + "the drive ends - or else recorded in updates.jsonl as a plan update queued, taken first when the run is next gone on with - "
            + "the command starts nothing; the request as it was given is never rewritten, and from the taking on the input "
            + "amend.input names reads as the value as given then each amendment under a line that says when it was made, in "
            + "{input.<name>} and every "
            + "expression alike, while a preAnswer's quote is looked for in the value as given and never in an amendment. Where the "
            + "run has begun the scope its plan updates are planned in, the change is taken by raising the step its amend.step "
            + "names - a new visit of it in the newest instance of that scope, ahead of everything else - and the run is held "
            + "while it plans: nothing starts outside what the hold covers - that scope and every other iteration of the loop it is one of - "
            + "and what is in flight is untouched, the step's prompts read what "
            + "raised the change ({update.cause}, {update.since} and {update.work}), and its amend.then runs the check it names "
            + "again by the redirect's machinery, until that scope has come to rest and the plan stands (where the planning is a "
            + "loop of its own, with none of the work in it, the plan stands only once that loop ends, so one its until does not "
            + "pass - a person sent it back, an audit refused it - is planned again first, and a question the loop's bound asked "
            + "of the plan as it was is withdrawn) - a repeat around the "
            + "step counting its own bound from the iteration the update is planned in, and the iterations granted past it "
            + "since, so the update's planning is never refused by iterations the plan spent before it - or the step fails and "
            + "its onFailure gives the update up, no plan holding the change, as does a plan the check amend.then names refuses "
            + "where nothing around the planning plans it again, such as its loop accepted at its bound, one the planning's own "
            + "loop failed over, and one a step amend.then set "
            + "going is never run on, or failed on, with its group running again in no visit - while a check whose failure ended the run, or that the run "
            + "ended before, is run by the session that goes on before the plan stands, and an update whose planning step's group took another step's failure, or is "
            + "reset by a redirect, waits for what becomes of that group - the next session, a retry, a handler or the recovery - "
            + "and is planned in the visit it runs again in, given up where none comes or that visit is never run, and where a "
            + "person's fail ended the run, which no session goes on past. "
            + "Once the plan stands, the pieces its amend.scope "
            + "expression reads are placed: an added piece makes one more work item of the work-item group, though one whose "
            + "work is over is named alike - named as one that waits or is at work, it is placed as a changed piece is - and a "
            + "changed or a "
            + "removed piece finds the instance that carries its work item - given the piece's item in the place of its own "
            + "where it waits, or withdrawn before it began; brought to rest, nothing more started in it, and visited again in "
            + "its place with its agent where it has begun - the instance it ends stays ended, its record saying so, no step "
            + "of it, at any depth of a group nested in it, is given a new attempt - one that fails, asks, passes its time "
            + "limit, or a pause or a stop stopped, ends stopped for the update, saying after the update's words what it ended by "
            + "- its failure, what its stop left, a runner that did not end - as each nested group ends once the instance "
            + "comes to rest; what an ending of a step of it still owes - a failure a safe pause left owed, a handler it would "
            + "raise - is given up with it, never decided or raised into it at rest - and no session after runs it again, a "
            + "placement a crash cut off made whole by the next session's start before a stop pending is applied; one more "
            + "work item of the group, with new agents, where it has "
            + "ended - and where the round it joins has not opened, the piece is owed to it and joins at the check that opens "
            + "the round, over that round's own items and the owed ones as one list; an update done that changes the work owed "
            + "to a round whose check has joined it, before the round's work-item group expands, has that check run again, with "
            + "what depends on it, so the round opens with what is owed it now; a removed piece naming work no instance "
            + "carries withdraws what an earlier update owes a round under that name, so no round builds it, and that piece "
            + "says it was withdrawn before it was built; one naming an item of the list the check that opens a round was "
            + "opening it with takes it out of that list, and the round opens without it. Each item's instance is of one kind - "
            + "added, changed or removed - and the step its kind names runs in the place of the one amend.whenAddScope names, "
            + "under its name, every other alternative but the add step skipped saying why; a place the run never runs - its "
            + "group took a failure, the run stopped, its when read false, or an update withdrew its instance or ended it - is "
            + "those same steps under the same names, each saying why it never ran, and no record of the add step's own; and "
            + "that place is drawn once, a resume running nothing of it again; an instance is of the kind of the last piece "
            + "it was given, and where an item that waits is given a piece of another kind, a place of it drawn and not "
            + "started is drawn again for that kind, each step of the old drawing not yet ended skipped saying so and one ended - "
            + "never run, or failed at its draw - standing as it ended; the item's step is the one held under the add step's "
            + "name, so a place an older build drew for the item's old kind and ran stands, its step there that failed run "
            + "again as the item's; "
            + "where its when cannot be read the step that "
            + "carries the item alone fails, every other alternative skipped as not the item's, so a retry or a resume never "
            + "runs a step that is not the item's; the step that carries the item answers to the add "
            + "step's name throughout - it raises the add step's handlers, and a retry of it, a rerun the recovery or a fixed "
            + "issue sends it, and a changed answer to it visit the place again under that name, and a retry of it reads the add "
            + "step's when again, never one of its own; the steps of the group read {piece.kind}, {piece.changed}, "
            + "{piece.keep}, {piece.undo}, {piece.instead} and {piece.before}, the engine's account of the work a piece that "
            + "runs again or takes back starts from. Which work item an instance carries is what its record says, never its "
            + "name: what a piece adds is an item of its own though one whose work is over is named alike, and a piece "
            + "that does work again or takes it back carries on the item whose work it starts from. Where a forEach is opened again, "
            + "whole - retried, sent back over, raised again for its ending, or run again by a session that takes the run up - "
            + "each item it opens carries on the item of the visit it replaces that is the very same value, where that is the "
            + "only one and its visit is known to have taken that visit's place, and an item a visit opens that took no other's "
            + "place is its own, save one that joins its round for a piece of a plan update it was owed, which the piece settles; "
            + "where it cannot be told, its record "
            + "names each it may carry on (mayCarryOn), it is read as one item with each, and nobody is said to have made its "
            + "changes. A session that takes up a run an earlier release recorded, which says none of this, settles each item "
            + "once as it reads the records, and writes each into the item's own record as it starts, so no later session settles "
            + "it again. A validate-plan step checks the pieces with the items where its scope "
            + "names them, so a piece that cannot be placed comes back to the planner as a problem of the plan. A told piece "
            + "tells: a reason step in flight that one names - its own instance, or one around it, a loop's own visit naming the "
            + "work of each of its iterations or items - is sent one message "
            + "into the conversation it is in, which lands when its calls have finished and never cuts its turn; one that "
            + "waits on a question of its own is told with the answer; one that starts or goes on later in work a piece "
            + "names reads the same in a part of its own prompt; a reason step in flight that no piece names is sent nothing "
            + "and listed as not concerned, and a piece that reached no step is not delivered and recorded with why - what it names had "
            + "ended, meanwhile or for a plan update, no reason step is at work in it now, or it is no id of the run - "
            + "as who was told what is, in updates.jsonl and the report alike. A reason step ended in order is told its piece "
            + "first, as the lead of its handoff question. Where the round a piece joins has ended, the work is owed to the "
            + "loop's next iteration, which runs whatever its until says, with the check that opens its round whatever that one's when says - a loop that ended done, or whose "
            + "failure was settled with its visit kept - passed over, handled, handed on to the group around it, or "
            + "skipped by a person's answer - runs again for it; only where "
            + "that loop is at its own bound is one iteration added for the update, and none while the iteration under way has "
            + "its round still to open, which the work joins. None of that work runs in a visit of a group around the loop "
            + "whose failure is still to be decided, or that a redirect is to take out: it waits until that visit stands "
            + "again - the loop takes no next iteration of its own there either, ending as it stands - and where a visit "
            + "takes its place, the round that opens there is handed it. "
            + "With no loop around the work-item group, "
            + "a round of the group is added for the work - none added or drawn in a visit of a group around it that stands no "
            + "more as the loop's work waits, until that visit stands again, then added though that group has ended failed, its failure "
            + "settled, or skipped by a person's answer to its failure, and put in progress again around the round - going on with each "
            + "step its failure had left never run, a round that never opened among them, which opens with its own items and the "
            + "owed work, none added beside it: else the group runs once more, through the check that opens a round and "
            + "every step between it and the group - the check handed the owed work with its own items as one list - and the "
            + "round carries the owed work alone; a change given while a round added waits to open, before the check that "
            + "opens it has started, joins that round, and one given after it is refused until the round has opened, which "
            + "it then joins. What an update done owes is carried at the next session's start where a crash came first; work "
            + "owed to a loop at its bound where the run has none left to add is left to the question its bound asks, which "
            + "the loop reaches whatever its until says, the update's entry saying so once that question is asked, and no "
            + "later session runs again a loop its answer ended. An iteration "
            + "or a round is added once per update and at most amend.maxAddedIterations over the run - but for one your own answer to a disagreement "
            + $"opens, {FlowQuestions.Mine} or an idea of yours, which counts against nothing - and one whose owed work is "
            + "all withdrawn before it opens is taken back and counts against no bound - a loop's iteration given no more, its "
            + "bound asking again where work is owed past it, and a round added with no loop around the group closed again, "
            + "what was drawn for it skipped saying why - each published and said in "
            + "the report and list-orchestrator - as is a loop's bound asked for the work - with every piece, where it was "
            + "carried out and how that ended - done, failed, "
            + "skipped or never run, withdrawn before it was built, or that no instance carried it; where the run has none left to add, or a group around the "
            + "work-item group ended otherwise than done and draws nothing more - never run, skipped otherwise than by a person's "
            + "answer to its failure, or failed with its failure neither taken by a handler nor passed over or handed on by its "
            + "policy, as the run's records say, a skip an earlier release recorded read as no such answer - an update whose work only an added round would "
            + "carry is given up with why, its pieces never carried out, and what an update done owes such a round is given up "
            + "so too, each owed piece never carried out, with why. Updates are "
            + "taken one at a time: one that arrives "
            + "while another is under way is queued behind it, in the order given, and one the run can no longer take at its "
            + "turn is recorded refused with why. Both are "
            + "refused, nothing changed, where the run is done, stopped for good on a failure a person answered fail, past the step its amend.before names, or past its work items - "
            + "the last round it can run ended, of a loop at its bound with every iteration amend.maxAddedIterations allows, or "
            + "of a group with no loop around it that runs no round more, none waiting to open, or a round added waiting to "
            + "open whose check has run - and "
            + "where the definition the run began with takes no such change. "
            + $"{FlowService.AmendCommand} --item <name> says it of one work item - you disagree with how it is being done, and the text is your way - by its whole "
            + $"name, or its instance as the status spells it where two have one name; a name that is none, or several, is refused ({HarnessExit.UsageError}) with the names. Where the workflow "
            + "names amend.judged, the step that plans the update first judges your way against the code and the item's work so far, the run held only while it does. "
            + "Where your way holds, the plan is updated and the item done again your way. Where it does not hold, or is not clear, nothing of the plan changes, the "
            + $"hold ends and the item goes on its present way, and you are asked ({FlowQuestions.Disagreement}), told why and by which place in the code, with what each way takes in days: "
            + $"{FlowQuestions.Keep} leaves the item as it is, which is what is recommended; {FlowQuestions.Mine} has your way carried out all the same, the reason against it kept in the report; "
            + "and an idea in your own words is judged as your first was. The question is the run's own and no configuration answers it: no step waits for it but the one amend.before names, "
            + "which begins the run's end, so nothing is committed at the end, pushed or put in a pull request before you decide. What you answer is taken as an "
            + "amendment given at that moment, against the item as it then stands, built and folded work included, and a round it needs is opened for it even where amend.maxAddedIterations is spent. "
            + "A workflow without amend.judged plans it at once, as any amendment. What is planned is read with the request, under a line that names the item. "
            + $"{FlowService.NoteCommand} <run> --item <name> \"<text>\" sends the agent at work on that item a hint, which changes nothing of the plan: "
            + "it is given to the agent between its turns, never by stopping it, or as the next step that writes the item's code begins, and never to a reviewer. "
            + $"The same note is not sent twice; an item no agent works on yet, or that is over, takes none ({HarnessExit.Refused}). Agents send each other notes the same way ({Agents.Runtime.AgentTools.NoteSlice}). "
            + "The status and the report say which were given - written to the agent -, to which step and when, which wait, and which were not delivered. Given is not the same as acted on: an agent may be given a note as it is already answering. "
            + $"{FlowService.PauseCommand} asks that engine for the safe pause through stop.json - its agents still at work hand off, the machine "
            + "steps finish unless --all, then the run is paused - and waits until it is complete; "
            + $"{FlowService.StopCommand} asks it to stop where it stands and waits while the engine runs, for as long as that is, "
            + $"saying so every {Waits.SaidEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes - its own Ctrl+C ends the wait, answered with what holds of the stop as it looks - "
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
            + "One that does not read, or cannot be removed, refuses every claim of the run until it is mended or removed; a claim that cannot write the run's state or its owner is refused by that failure's code, naming the file, what lets the run be claimed again, and the request it had handed on in the state by then, which the next claim takes up; and a pause or a stop asked where it does not read, where the run's state does not read, or where the run's owner cannot be read, ends with nothing asked, saying why once. A wait "
            + "that cannot read how the run stands - its state, its stop.json, its engine's owner - or is cancelled answers at once "
            + "with what holds of the request, looked at and decided by its identity: taken by the engine, closed by the done run, taken back by --now, a copy of one it acted on, the done run closed or --now took back "
            + "still in stop.json - which the next poll, claim or take-back removes, never taking it twice - staying asked, handed to a session - held by it, or "
            + "left by one that ended for the next - or there and unread; what kept a wait "
            + $"from reading said: a failure in its own words and code, a place the walk could not see past {HarnessExit.Refused}. "
            + "A file of the run another program holds that moment - a virus scanner, an indexer, a backup - ends no wait: the wait "
            + "says it, naming the file, and looks again until the file reads, as the command does before it asks anything. "
            + $"{OrchestratorService.DeleteCommand} refuses a run a live engine owns, and removes a gone engine's owner with the run. In the terminal "
            + "a session runs in, the first Ctrl+C - and off Windows SIGTERM or a hang-up - asks the safe pause, which starts no "
            + "clock of its own: each agent still at work is asked for its handoff in its own conversation and answers within the workflow's "
            + "handoffSeconds (one that has answered already is left to that answer), and a build may take as long as it takes. The second "
            + "stops the run where it stands - a step whose runner has answered recorded stopped whatever it answered, that answer "
            + "read, what it chose and named kept or said kept nowhere, and run again at the resume; a "
            + $"step whose runner does not end within {PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s is recorded stopped all the same - and "
            + $"the command ends within {PointOfNoReturn.HardStopBound.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s whatever is left - "
            + $"given {FlowOutputLogs.Option}, once it has written the zip after that, with no bound of its own, for as long as packing the "
            + "run's records takes, the run in it as the engine left it then; "
            + $"what is left then is what a crash leaves, and {FlowService.ResumeCommand} goes on from the records. The steps served so "
            + $"far are {string.Join(", ", FlowStepRunners.Served)} ('{ToolPackage.Command} help workflows'): a step of any other type "
            + "fails, saying no runner serves its type.");
        builder.AppendLine();
        AppendWrapped(builder, OutputLogsSaid);
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"Asking a run about itself. {FlowService.AskStatusCommand} asks the tool's own question of a run - what is happening now, "
            + "what is done, what is left, what it waits for, and when it may finish - and "
            + $"{FlowService.AskCommand} a person's, both answered with the engine's facts, computed from the run's records and never "
            + "guessed: how the run stands and for how long, its engine and its pause; before the rest, each older issue that blocks "
            + "the work, with the step it holds and why (blocking in --json), and each critical one being fixed (critical); each fix plan made, by its path (plans in --json, "
            + "as in list-orchestrator's); each step instance in progress with its type, "
            + "its agent, a reason step's model, its attempt and how long it has run, and under it what "
            + $"{OrchestratorStateService.CommandName} says it is doing; what it waits for - each open question with "
            + "since when and its next step - its answer; its answer taken now, ending the asking, where a live engine's advisor "
            + "seeks its recommendation or a live engine is starting, which seeks every one the run owes; or, where it still owes "
            + "its recommendation, the pause's advice where a live engine's pause "
            + "defers it, the resume, which seeks it first, where no engine runs the run, and the resume once the engine has gone "
            + "where it is stopping - a plan update under way or queued, an instance waiting on another, on "
            + "the resume, on room - a claim, the run to be quiet, a counter of its limits, not yet weighed by the admission walk - or on the fix of an issue that holds a "
            + "file its work item owns or that the item needs, a ci-wait reading the checks of the "
            + "commit the run last pushed; what is done, what was skipped, failed, never ran or was ended for a plan update told apart, the failures a handler took and what was spent of the budget; what is left "
            + "at least and, where a number holds it, at most - at least what keeps the run from done, by the engine's own rule: a stopped instance among "
            + "it, for it runs again at the resume, and what an ending owes the session that goes on, a failure owed and a raise "
            + "an ending still owes, each named - a raise by the visit the resume raises, fix+2 where the scope holds fix, and "
            + "never beside the visit it made, which is counted once, as itself - with the bound that gave the "
            + "most, by the engine's own bounds, so the most is a bound: each member of a scope still open not drawn yet, and once more one owed "
            + "another visit - what a redirect or a stop left to run again, and an always step, which the session that goes on runs "
            + "once more; a loop's iterations to its bound past the ones it made; a handler's visits to its maxVisits in each scope "
            + "its source can still end in with the steps its then sends the run back over at each visit - where that then sends the "
            + "run back over a group around it, once each time that group is made, and what each turn sends the run back over in the "
            + "scope it goes back to, as the engine counts them - and the record of a handler passed by that a later ending can "
            + "still raise; the recovery's visits to its maxVisits for each step whose failure it can take, with that step itself "
            + "again, a handler past its own bound, and what depends on it where that holds a record already; and what settles each "
            + "pre-existing issue still open - its triage, the recovery that fixes it, and the step it stopped again with what "
            + "depends on it - each bound widened by every more it was answered, and every fix at a bound, every more the workflow's own answers will still give it with no person asked - named, "
            + "with what writes them - and every iteration a plan update added, each piece of a plan update not carried "
            + "out, a check a plan update draws again with what depends on it and what its new ending raises, and the round one adds to "
            + "a work-item group with no repeat around it, as the check that opens it or the group drawn again - with what depends on "
            + "it, what its new endings raise and, where a group around it had ended, all that group's new ending raises; what no numeric bound holds - a forEach not yet expanded, a repeat with no numeric bound, a step whose "
            + "pre-existing issues each raise a triage, a step whose own making sends the run back over it, every bound in it "
            + "begun again each time, a plan update still to be planned - named in place of a most, each reason once - and a question open at a bound, "
            + "whose more can grant past it, named - the most held to the caps on the run's instances, each maxInstances by the room it "
            + "leaves the steps it governs, and each that gave the number named with it - "
            + "and when it may finish, as a range that rests on this run alone: of each step of the definition that works, the "
            + "shortest and the longest time an instance of it took to end Done - a group's own span is its members' time, never "
            + "counted beside it - the lower end laying what is left along what depends on what, as the engine orders it, so work "
            + "that runs side by side is counted once, the upper end summing every instance that is left - a handler owed its "
            + "raise among them, timed by its step - and everything the run may still make, one after another; a step no "
            + "instance of which has ended Done in this run is counted and named and in neither end, as a failure owed is, "
            + "which its handlers, its policy or the recovery decide; the time a person takes to answer and a wait for room are "
            + "left out and said to be, and where nothing has ended, nothing is left - nothing keeps the run from done - or the "
            + "run has ended - done or failed; a stopped run goes on at its resume - there is no estimate, nor where the run's engine has gone "
            + "without recording how it ended, which the resume goes on with, and the facts say which. Where "
            + "the workflow's reporter names an agent, its words follow the facts - given it with a keys row after them, the directory "
            + "each step's records are kept in - whatever release began the run, an earlier release's own step in the dotted directory "
            + "that release made - with its name after it; the facts a person is shown - the lines, the call's "
            + "kept facts.md and --json's facts - hold no key; "
            + "it is the run's own reporter, offered the tools "
            + "that read and no other, reading the run's directory and nowhere else, its answer masked and what it costs the "
            + "person's, never the run's; each call keeps its own record under the run's asks/, the facts as a person reads them, the files of its "
            + "reporter's attempt, the conversations its client stores (sessions/), its claude-code launch's own temporary directory (claude-tmp/) where a mechanism holds it, and ask.json, a directory the engine never reads. Both commands only read: no state file, no "
            + "step, no agent, no budget - the only lock taken is the run's own section, held only for the writes of the command's own record - its facts, its reporter's place and its ask.json - and they work while a run goes on, is "
            + "paused, waits, or has ended. Where no model words them the status still prints the facts, says no model worded this "
            + "and why, and exits 0 (130 where an interrupt stopped its reporter): the facts are the answer, and the words were a "
            + "service - save where the run was deleted, or made again by its name, before the call's facts were written, and with "
            + "them the place its reporter works in, which refuses the status (13) as it refuses the question, no facts said; "
            + "deleted after that and before its model began, the removal is said as why no model worded them, and the status "
            + "still exits 0 with the facts; the person's question is refused - 12 where the workflow names no reporter or the reporter's own files do "
            + "not read, 13 where the key is not there or the run was deleted, or made again by its name, before its model began, "
            + $"14 where npm or Claude Code is missing or too old, {HarnessExit.CommandFailed} where the model failed, {HarnessExit.FileFailed} where a file of the reporter's own set-up could not be "
            + "written - a full disk - 21 where it could not be reached or its account is at its limit, 130 where an interrupt stopped the "
            + "reporter - what a reporter that was begun spent said and kept in ask.json however it ended, at the model that "
            + "served it, and a call whose reporter's call raised once its facts were written still keeping its ask.json where it can "
            + "be written, saying why, and answered as one no model worded - the status its facts and 0 (130 for an interrupt; "
            + $"{HarnessExit.Refused} where the raise carries a place the harness cannot look into, named after them), the question "
            + "refused in the raise's own code, such a place named after it - its record named, and one that could not be kept said beside it; only a defect, "
            + $"or the harness's own memory running out ({HarnessExit.FileFailed}), is raised as it came, its record named beside it; neither "
            + "command installs Claude Code or brings one up to date: that is a run's to do, and these only read. An orchestrator "
            + "made by hand, which no flow runs, has no reporter and fewer facts: its status prints what list-orchestrator has of it "
            + "and says so, and the person's question is refused (12), kept in the call's ask.json with the command that asked it as "
            + "every ask's is - one deleted, or made again by its name, since the command found it standing refused (13) as gone, "
            + "nothing of the call kept.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"The state of a run. {OrchestratorStateService.CommandName} says what a run is doing now, from its records: its plan by "
            + "status, and each step that runs or waits - those --steps names instead, ended ones among them, or every one with --all - with how "
            + "long, by the clock, the last thing it said, whole, its agent's tool calls in flight, how far each is (its tests done, of how many, its build's steps, the files read), how long legs its calls ran were held back by their machine, the legs it or a call runs, with their tests "
            + "passed, failed and skipped and the ones running now, and which of its output, its handoff and its notes it keeps. What a step's own "
            + "record does not tell is said untold, with why, and hides no other step; where the run's engine has gone without recording how it ended, how long the run and its running steps have run is untold, and no call is in flight. --raw gives one record as it is written, a control character in it shown as its escape but in --json: the run's "
            + $"{OrchestratorLayout.WorkflowStatusFileName} (status), {OrchestratorLayout.WorkflowPlanFileName} (plan), {OrchestratorLayout.StepsFileName} (steps, "
            + $"what it holds past the end {OrchestratorLayout.FlowFileName} names being no part of the run) or {OrchestratorLayout.EventsFileName} (events, those of the "
            + "steps --steps names alone), or, of the one step --steps names, its stored stream, the tests it chose for its work item's changes, each with the change that brought it (affected), its output, handoff or notes. --lines is the most lines of a log to read. A log read raw is "
            + "gone on with by --from and the cursor the reading before answered (next in --json); a log made again since is refused (13), to "
            + "be read from its start. It reads only: nothing of the run is written, claimed or swept.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"One work item of a run. {OrchestratorStateService.CommandName} <run> --item <name> shows it to a person: what it was planned to do, its steps "
            + "in the order they began - who builds it, reworks it, reviews it and folds it -, and each file it changed itself, with whether the change is in the "
            + "main tree or in its agent's worktree alone. It is named whole, as the plan spells it: a part of a name, or a name several items have, is refused (10) with "
            + "the names to choose from, and the spelling of its instance tells two alike apart. --transcript tells what its agents said, what they "
            + "thought as far as their client gives it, marked as thinking, each tool call as one line - what it asked, how it ended and how long it took - and each edit with its file, "
            + "whichever client an agent works by, its machine steps standing between them. A call that has no answer yet is told by how far it is. --follow goes on telling it as it is written, a message once it is whole, a call under way again as it moves on, until the item ends (0), the run is paused, "
            + "stopped or ended before it did or its engine has gone (21), or you interrupt it (130); it is for a person, so --json refuses it (10) and reads on with "
            + "--from. --diff gives its code so far, committed or not, new files among it, a file git ignores not, or of one file: what the item changed itself, never what the tree it works in was handed; what "
            + "is folded is told from what its fold took. A file moved and unchanged is a rename, one moved and edited is one taken away and one added. The configuration's secrets are masked in it. A transcript and a diff go on "
            + "with --from from where the reading before ended; code changed since refuses the place (13), and a place in another run's, item's or file's is none (10). What cannot be told - a worktree that is gone, a copy that does not hold - is said, "
            + "with why, and so is an agent deleted with work it had not folded, which went with it. A control character in what an agent said or a file holds is shown as its escape, never handed to the terminal; --json holds it as it is. It writes nothing: no record, no worktree, no index, and takes no lock. "
            + $"Each view names how to have the item done another way: {FlowService.AmendCommand}, with the item's name.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"The report of a run. {FlowService.ReadReportCommand} answers it from the run's records alone - the same bytes for "
            + "the same records and the same state of its engine, which names each open question's next step, whatever a model "
            + "might say - and never asks one: what the run was and how it stands, with its "
            + "sessions, its wall time, its active time (the union of every attempt's runs), its pause (the time between its "
            + "sessions, from one's end - its last record, or a crash's last event - to the next one's own first event, whatever its "
            + "kind, by the session each event names, what is written between two ending none), its wait for a person and its "
            + "budget; the totals of its tokens by kind and its dollars - the run's spent, by the one sum of it the resume "
            + "makes, what a build that kept no measures recorded among them, and each step's its measure's spend, each written to "
            + "four places - grouped "
            + "(totals.dollarsBy: each part of an attempt by the model that served it, each advice by the advisor's - the "
            + "run's own question's under run, where the dollars are grouped by step); one row "
            + "per step instance, in the order the run made them, with its state, its attempts, its waits by cause - a wait "
            + "on the machine's dispatch queue naming the class of it and each tenant waited behind, so a reader can tell "
            + "its own run's units from another repository's - its run "
            + "time, its model, its tokens, its dollars, its exit, its error, its handler and why it was skipped; "
            + "every attempt that held a conversation, with what each held of its model's context at its last answer, how that ended "
            + "it, what it came to and how often it was compacted; the critical "
            + "path, the chain of steps a faster run must shorten, each weighed by its runs and its waits for room, through "
            + "repeats, items and visits alike; each attempt of a step that ran more than one, with how it ended and why - one an "
            + "engine's death or a stop cut off failed nothing - how long it ran and what it spent; each leg a step ran in shards, with "
            + "each shard's time, verdict and units, the slowest and the fastest; every attempt that failed, with why it ended, what it threw, the first error "
            + "its digests read and the question its ending raised - each the attempt's own, kept by its measure entry, never "
            + "the last attempt's; every attempt that answered what is kept nowhere in the run's record of affected tests, "
            + $"or whose runner did not end within the {PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s a stop or its time limit waits, what its answer would keep, "
            + "with why, each the attempt's own; every question a person was asked, how long each waited for its first answer and what was "
            + "recommended; what its reviews converged to - the classes closed, each item's counts (its rounds of review and "
            + "home audits, and of each class the sites consolidated and deleted, the cells pinned, the neighbours measured and "
            + "not, and how often a review sent it back), the classes reopened, the hotspots, the issues carried to a later "
            + "round, fixed there or left, and what its loops left; the tests each work item affected, each entry of the run's "
            + "record of affected tests as it reads, each leg's choice counted by what chose each unit, the units named and run "
            + "nowhere, what the graph missed - each unit a check named that no change chose and that failed in a run of the "
            + "item's, or in a gate that ran it for its name alone - and what ran besides its choice, each such unit that did not, both said where every leg chose now "
            + "and none ran whole, each with who named it - a review, the self-audit, or the audit of the plan, whose names, given before anything was built, are no fault of the change that was - and their totals, with what the choice saved: the units run of those listed - by the newest visit of a step visited again -, how long they worked, and an estimate for all listed, "
            + "each unit left out taken as long as its leg's that ran, a choice whose tests no step timed counted by itself; who broke each red test the "
            + "run's test steps proved - its verdict, what the run's red results say of it, its owner or not known, and how it "
            + "came out in each run of its proof - with each proof's count of each verdict, its runs, the views of a copy it "
            + "made and whether it ended, and their totals; and the signals a reader starts from: the slowest and most "
            + "expensive steps, the most retried, each step that took more than one conversation, for its work did not fit its agent's context, every fallback, the longest wait for a person, queue waits over a share of a "
            + "step's own time from when it was ready (a wait that rounds to 0.0 s is none), a cache share of input - what was written to the cache is input too - under the bound on an attempt of more than one turn whose input reaches past it, a step that "
            + "read past the depth of one graph answer (its query was too wide), a leg's "
            + "output no parser read, a review at its bound, a class reopened twice, a hotspot, spend that could not be "
            + "counted. Every row of a list holds an id of its own - a "
            + "step's attempt, its conversations and an answer kept nowhere '<instance>@<attempt>', a signal '<kind>#<n>' - and notes say what the report could not read "
            + $"(events.jsonl not read whole - a torn last line, or the lines from the first that holds a NUL on, what a "
            + $"power loss left of a pass - a definition, a record of affected tests or a step's {OrchestratorLayout.ProofFileName} that does not read, or that this process could not read at all, a step's record that names no step of the definition; where a link stands on the way to an agent's place, that agent's closure ledger, not read, and whether its test steps kept a proof, not looked at; steps whose codebase graph figures are partial, which make the run's graph totals so, as totals.graph.partial names them). Its thresholds are the keys of "
            + $"defaults.report in config.json: {string.Join("; ", FlowReportThresholds.Keys.Select(key => $"{key.Key} ({key.Takes}, {key.Default} where none is given)"))}. "
            + $"The rows can be kept to named instances (--steps; one the run does not hold is refused), the dollars grouped "
            + $"(--by {string.Join(", ", FlowRunReport.Groupings)}) and the signal lists bounded (--top). A run still going is "
            + "answered too, said so at the time of its last record and marked partial; the command only reads, and the report "
            + "the session's end writes is this same report - report.json holds it with the session's own members (its line, "
            + "its code, when it ended, its handoffs), report.md says it with the session's questions, updates, handoffs and "
            + "what is left for a person in full. --markdown answers the same as Markdown for a pull request, a ticket or the "
            + "clipboard, and --json as one JSON document - its code, its line and the report, null where none was read.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"Analysing that report. {FlowService.AnalyzeReportCommand} has one agent read it and bring the pain points - "
            + "where the run's time and money went, and each change to make, ordered by what it cost. It runs only where a "
            + "person calls it: never by a run, a session's end or a view. The analyst is the tool's own (report-analyst, "
            + "run by the one runner of the agents that read a run's records, the reporter's), given the report and, beside it, "
            + "the path of the directory each step's records are kept in and a copy of the repository's config.json - whatever release began the run, an earlier release's own step in "
            + "the dotted directory that release made - with its name: it only reads, narrowed to "
            + "the run's records, it is tried again where it fails as the run's reasoning steps are (the workflow's "
            + "maxRetries and backoffSeconds), and its answer is held twice, by the structured-output gate in its own "
            + "conversation while one of those retries is left, then refused - to the schema the tool ships, and "
            + "to the report it read: each citation names a section, the row by its id (a step's instance, an "
            + "attempt's <instance>@<attempt>, a signal's <kind>#<n>), the member by its path and the value the report "
            + "holds there, a number read for its value; each step it names is a row of the report's steps; and no member of "
            + "the analysis but its recommendation states a number of its own. Its impact - the time and dollars it cost - is "
            + "a template whose every figure is a placeholder naming one of its citations by its place in the evidence, {1} "
            + "the first, which the tool writes as the cited value with the unit the report holds that member in, as the "
            + "report writes it (a time in seconds, 412.3 s; the budget's reasoning in minutes, 90.0 minutes; a cost in "
            + "dollars, 0.0200 USD; a cache share in percent, 28.0%; tokens, 180000 tokens; any other count with what it "
            + "counts, 2 tries; a number that is no amount after its label, exit 20). A placeholder stands apart: one a "
            + "letter, a number, a currency's sign, % or another placeholder touches, or a sign before it (${1}, {1}h, {1}%, "
            + "{1}{2}, -{1}), is refused, and so are one past its evidence and one whose citation holds no number the report "
            + "measures. A digit anywhere else - in the impact, the summary, a pain point's title or cause, or what "
            + "was noted and why - is refused but inside an id: a word that starts with a letter, holds a digit and "
            + "the report holds - a name of its rows, sections and members (c@1, a step named build2), or a word of "
            + "its texts, whole between white space (Sizes/ParserTest.ReadsItsForm/1, src/3rdparty/zlib/inflate.c, "
            + "C++20) or a piece of one between the characters no id is written with, a quote, a parenthesis, a colon, "
            + "a slash, a plus or a comma among them (CS0246 and Parser2.cs of src/Parser2.cs(12,5): error CS0246), "
            + "each read from its first letter or digit to its last - or a path a citation writes (c@1.exit), any "
            + "citation's in the summary and what was noted, its own pain point's in a title, a cause and an impact. A "
            + "word of the analysis is read whole first, its ends read off the same way, and where no id is it whole, "
            + "each id standing whole inside it is read as one; a word that starts with a digit - a time, a date, a "
            + "version - is never one. The recommendation is not read: it states the values it proposes - "
            + "a key's exact text - and is never a measurement. So the summary, the titles, the causes, the impacts and what "
            + "was noted cannot invent a measurement: their only figures are the citations, the report's own, and the "
            + "impacts', written by the tool. Each pain point "
            + "names its steps, its evidence, its impact in time and dollars, its cause and the exact change it recommends "
            + "- a configuration key, a workflow key, a prompt's line or a repository fix, the best for the long term and never a "
            + "workaround, with the days of a person's work it takes (days, 0 where nothing is to be changed) and, where a sensible "
            + "one exists, one quick win said to be a workaround, with its days and what it leaves unsolved (workaround: does, days, "
            + "leaves; else null) - and an analysis of a run with "
            + "nothing to change names none. What a run of the analyst leaves is kept under the run's analysis/<stamp>/ "
            + "whatever it answered: report.json, the very bytes it read, whose hash it names; analysis.json, the "
            + "analysis - each impact as the tool wrote it, the template beside it as impactTemplate - or why it was "
            + "refused, with what the analyst wrote before its run ended, and what it cost; analysis.md where an analysis was given; and the analyst's stream - the directory "
            + "and these four named on every exit, and what it cost said, at the model that served it, refused, failed or "
            + "interrupted (130) - an interrupt before a launch of it began spent nothing, and ends 130 all the same, no cost "
            + "or model said, whatever record of the call stands named - and, kept beside them and named by none, the "
            + "conversations its client stores (sessions/) "
            + "and its claude-code launch's own temporary directory (claude-tmp/) where a mechanism holds it. What it costs is "
            + "the person's, never the run's. It runs on the tier 'reporting' names in tierConfig - which init seeds, as "
            + $"it seeds every other tier ({Agents.AgentProviderTemplates.TierSaid("reporting")}), the person's to change - and is refused (12) "
            + "where the configuration defines none, saying which key to set. --markdown answers as Markdown and --json as one "
            + "JSON document, the analysis apart from its cost and its record, the analysis null where none was given.");
        builder.AppendLine();
        AppendWrapped(
            builder,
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
            + "that started it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"--parallel, {OrchestratorRecord.DefaultParallel} unless given, is the most open agents at once - every agent with a "
            + "worktree not yet deleted, and every worktree git lists below the orchestrator's directory: create-agent refuses the "
            + "next, naming them, and list-orchestrator counts them. An agent that only reads is never open, its tree listed or "
            + "not. Run again, create-orchestrator changes only the limit and the session, and create-agent records only the "
            + "session, and nothing of an agent that only reads; for an agent whose making stopped part way, it says so and names "
            + "what finishes it. "
            + "An agent's name is never used twice: a deleted agent's directory stays as its history.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Seeding. create-agent hands the agent the main tree's uncommitted state - every path git status lists, off the "
            + $"worktrees root, .git, .orchestrators, {HarnessLayout.MutationsDirectoryName}, .legs, .side-tasks, .downloads and .packages: "
            + "each changed file copied into its worktree, each deletion made there - and "
            + "records what it was handed, each file with its digest. An untracked directory git will not look into, a repository "
            + "of its own, is named and not handed, nor is a file changed where git was told not to look, assume-unchanged or skip-worktree: that change is "
            + "taken for a person's own, by every hand-over; a copy a host keeps in the main tree, where a host's repositoryPath names a "
            + "directory of it, is no work of the main tree's, ignored by git or not, and is neither handed nor named; nor is anything on a volume mounted "
            + "in the main tree, which is passed over as a link is, named where refresh-agent was asked for a path on it; --empty hands it nothing. A symbolic link among it is refused before the "
            + "worktree is made, so nothing is left behind. seed-agent does it again, refused over changes of the agent's own - a "
            + "copy it was handed and left alone is not one, and a file git ignores that it changed or made where one is to be "
            + "handed is, though never a path to be handed that both trees already hold alike - unless --force, each named with whether it changed or made it, and with the fold or the refresh that keeps it, "
            + "or, for an agent whose making stopped part way, which neither takes, the seed that finishes it with them kept, nothing of the rest of the main tree's uncommitted state handed, or written over; --empty hands it nothing more, keeping what it was "
            + "handed before. Seeding again hands besides every path the main tree holds otherwise than the agent shares it, "
            + "committed or not. refresh-agent hands a live agent every such path under the paths given - the anchor registries' "
            + $"directory where none are, and anywhere in the tree with {RefreshRequest.AllOption}, which takes no path beside it: one "
            + "whose main-tree copy is not what the agent was last handed or folded, where it was, "
            + "put back as the main tree's HEAD holds it included, and otherwise one the main tree holds otherwise than the agent's "
            + "base, committed since or not. It is a dry run until --apply, refused, copying nothing, where the agent changed or "
            + "deleted one, and records them as handed to it, so its fold leaves them out; one the agent already holds as the main "
            + "tree does is recorded as shared - listed, and written only with --apply - so its record says what it holds; a "
            + "symbolic link the main tree committed "
            + "is named and never handed, and so is a submodule's entry. A file the main tree turned into a directory, or a "
            + "directory it turned into a file, is handed as git holds it: what goes is removed first, then what comes is copied. "
            + "A path in a submodule the agent's worktree records - where the main tree turned one into files of its own - refuses "
            + "create-agent before its worktree is made, and seed-agent and refresh-agent, writing nothing: a hand-over never "
            + "writes into another repository, save the files of a submodule the agent's work names, and rebase-agent brings in what the main tree committed there. "
            + "A refresh refused over the agent's changes names every path it changed, and the arguments that leave them: "
            + $"{RefreshRequest.ExceptOption} <path>, once for each, hands it every other path and leaves that one as the agent "
            + "changed it, its own work for its fold to weigh against what the main tree holds - said in the report, never "
            + "silently; it is not a --force, nothing is left out that nobody named, and one naming a path the refresh would not "
            + $"have refused is refused, nothing copied. {RefreshRequest.StaleOption} <path>, once for each, says its copy is not the agent's "
            + "work and hands it the main tree's - taken only where the agent's copy, as git would store it, is a blob the main "
            + "tree's history held at that path, in any commit of its whole history that changed it, and refused "
            + "otherwise, nothing copied, as is one naming a path the agent holds no file at. The refusal over the agent's changes "
            + "names each such copy with the commit whose bytes it holds, and the arguments that hand them. It reaches a path the main tree did not move as well - a copy put "
            + "back by hand to an older version - and one naming a path the agent holds as the main tree does is let stand. A path "
            + "the agent changed that the main tree moved too, each holding a file there, is weighed in full as a fold weighs one: "
            + "the refusal says beside it what a three-way merge of the two gives - from what the agent last shared, or its base - "
            + "shows the conflicts, and names the arguments that take the clean ones. Two such paths that differ in case alone, one "
            + "file in the agent's worktree, are weighed once: under the name the main tree's git gives the file, from the base's "
            + "file found in any case, whatever core.ignorecase says. A fold weighs the two once too, and its --merge and --settled, and a refresh's --merge, take either name. "
            + $"{FoldAllowances.MergeOption} <path>, once for each, takes a clean merge: written into the agent's worktree as its "
            + "change, for its fold to write, and the path recorded as handed the main tree's copy, which the merge descends from. "
            + "It is never taken unasked, and a clean textual merge proves nothing about the program; one naming no path under the "
            + "paths refreshed is refused as a misspelling, and one naming a path with nothing left to merge is let stand. The arm "
            + "registry both changed is merged by arm, unasked, and taken where the result reads as a registry of the worktree as "
            + "the refresh leaves it; one that does not, or that conflicts, is among the agent's changes, and a --merge naming it "
            + "or an anchor registry is refused. A path named by two of "
            + $"{RefreshRequest.ExceptOption}, {RefreshRequest.StaleOption} and {FoldAllowances.MergeOption} is a usage error, exit "
            + $"{HarnessExit.UsageError}. "
            + "What the agent holds of its own where what it is handed needs room - a file or a link where a directory goes, or "
            + "files of its own in a directory a file replaces - refuses the hand-over, forced or not, naming each: copied, it "
            + "would write over them, or through the link out of its worktree. A file of the agent's written after it was weighed "
            + $"is never written over or removed by either, forced or not: the hand-over stops there, exit {HarnessExit.Incomplete}, "
            + "naming it, and run again weighs it anew - seed-agent without --force, which would write over the file that stopped it. A place the harness cannot look into stops a hand-over or a merge "
            + $"there too, what it handed and merged recorded in the seed, exit {HarnessExit.Refused}, naming the place. "
            + "Neither hands anything while a move of the agent's "
            + "base stands stopped part way, or its HEAD is off its base. Both say when the agent's base is not the main tree's "
            + "HEAD. A path named otherwise than in UTF-8, committed or not, refuses any hand-over, naming it as git quotes it: no "
            + "file opens here by such a name.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Rebasing. rebase-agent moves a live agent's base to the main tree's HEAD, a dry run until --apply. Each path the "
            + "two commits hold differently that the agent holds as its base does comes into its worktree as git holds it - a "
            + "change, a new file, a deletion, a file renamed in case alone, a link, a submodule's entry, a file turned into a "
            + "directory, or a directory into a file or a submodule's entry - and its own changes, and what it was handed, stay: its seed still says what it shares, "
            + "and refresh-agent hands it any of those the main tree moved since. A path it changed that the main tree committed a "
            + "change to since - an edit, a deletion, or anything of its own where the main tree committed a file, ignored or "
            + "staged included - refuses the move, nothing changed, unless --settled <path> names it: you reconciled its copy by "
            + "hand, and it stays as its own change on the new base. Where a three-way merge of the two is clean - git's, from what "
            + $"the old base held, of the new base's version and the agent's - {FoldAllowances.MergeOption} <path>, once for each, "
            + "writes it into the agent's worktree as its own change on the new base, whether it can be run merged with its "
            + "content: it is never taken unasked, and a clean textual merge proves nothing about the program. Nothing is recorded "
            + "for it: its fold weighs it against the new base. The refusal says what a merge of each such path gives, and names "
            + $"the command that takes the clean ones. A {FoldAllowances.MergeOption} naming a path the two commits hold alike is "
            + "refused as the misspelling it most likely is, and one naming any other path they changed is let stand, so the "
            + $"command that finishes a stopped move runs again; a path named with both {FoldAllowances.MergeOption} and "
            + $"{FoldAllowances.SettledOption} is a usage error, exit {HarnessExit.UsageError}; and a path one of whose versions is "
            + "a link, or that the agent reaches through one, is offered no merge. The arm registry is merged by arm, unasked, as a fold merges it (below), "
            + "from the old base's version, of the new base's as the worktree checks it out and the agent's, and judged by the "
            + "worktree as the move leaves it. A file it made that is the very file the main tree "
            + "committed there - the same content as git compares it, and the same mode where git trusts one - is no such "
            + "change: it is listed as held as the new base holds it already, and nothing is written. Whatever of the agent's "
            + "what comes in would go over refuses the move too: a file or a link where the new base holds a directory, and what it keeps - its own, settled "
            + "or shared - in a directory where the new base holds a file, or a submodule's entry that would hide it from git; each "
            + "is named, with what to do. So does a file the new base renamed in case alone, where the agent's file system finds a "
            + "name in any case, unless its old name comes in with it: where the agent keeps that - its own change, settled or "
            + "shared - writing the new name would write over it, and both are named, a shared one it changed to be folded first, "
            + "since no refresh hands it, and one it did not to be refreshed under the new name; where the agent's worktree no "
            + "longer holds it, the two are named as a rename and a deletion of one file - its old name to be put back and the "
            + "move run again, the new name deleted after only where the agent's session deleted the old - unless a move that "
            + "stopped part way removed it, as its record says, which running it again finishes. A file of the agent's written "
            + "after it was "
            + $"weighed is never written over or removed: the move stops there, exit {HarnessExit.Incomplete}, before git writes "
            + "anything, naming it; a file the agent's session saves after its path was asked and before git reaches it is written "
            + "over with no word, so move no base under an agent at work. Its record names where the move goes before anything is written, then the new base's "
            + "paths are written, HEAD and the index move, and its record names the new base: a move that stopped part way, exit "
            + $"{HarnessExit.Incomplete}, is finished where it was going by running it again - the command its last words name, "
            + "with every option the move was given - what it wrote held as the new base holds it, and every other command refuses "
            + "the agent until then, naming that same command. One a place the harness cannot look into stopped ends "
            + $"{HarnessExit.Refused} instead, naming the place, beside the same words. Only such a move is ever finished, and "
            + "only from its base or where it goes: a HEAD moved by hand - back, forward or beside its base - or naming no commit "
            + "is never taken for one, and each command refuses it, saying how to put it back; a commit made inside the agent is "
            + "said to be one, and where git cannot say which a HEAD is, each says so and fails, never guessing.");
        builder.AppendLine();
        AppendWrapped(
            builder,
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
            + $"request lacks - '{OrchestrationReports.Named(ConsentKind.FoldNewRows)}' ({AnchorBatchRequest.NewOption}), "
            + $"'{OrchestrationReports.Named(ConsentKind.FoldLostRows)}' ({AnchorBatchRequest.AcceptLostOption}), "
            + $"'{OrchestrationReports.Named(ConsentKind.FoldOverCells)}' ({AnchorBatchRequest.AcceptOverOption}) "
            + $"or '{OrchestrationReports.Named(ConsentKind.FoldTwoChanges)}' ({FoldAllowances.MergeOption}) - and refusals each "
            + $"reason it is refused for, '{OrchestrationReports.Named(RefusalKind.Conflict)}' where a path both trees changed has "
            + $"a merge that conflicts, '{OrchestrationReports.Named(RefusalKind.Closure)}' where a row whose status moves to "
            + "closed holds no closing record that closes its classes - under anchors.closure: required, of a lane folded by "
            + $"hand, its searches and measurements read as given - and '{OrchestrationReports.Named(RefusalKind.Other)}' for anything else, so a request "
            + $"refused for conflicting merges alone says '{OrchestrationReports.Named(RefusalKind.Conflict)}' and nothing else; "
            + "folded says what the --apply of a fold and of a deletion did, gone through or stopped part way after writing some "
            + "of it - what it wrote, deleted, merged and handed, the arm registry merged by arm, the registries and rows it "
            + "applied, and the cells --accept-over took - and is null for every other answer and where it did nothing at all; "
            + "planned says what the plan of the verb names, its dry run's and its --apply's alike - what a rebase takes and keeps, "
            + "what a refresh or a fold hands, what each merges, what a fold, a deletion's among them, writes and deletes, the "
            + "registry files its rows change, as git names them, and the rows it applies - and what each consent it lacks and each "
            + "conflict it meets is about: mergeable, the paths both trees changed whose clean merge nobody asked for; conflicting, "
            + "those whose merge conflicts; newRows, lostCells and overCells; null where no plan was measured, a deletion that "
            + "folds nothing among them. A refresh or a rebase over a path both trees changed whose merge is clean lacks "
            + $"{FoldAllowances.MergeOption} as a fold does - needs-consent, its code {HarnessExit.Refused} still - and one over "
            + "conflicting paths alone is refused for a conflict. An --apply refused at its hold answers the same "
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
            + "refusals, and folded and planned null.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Folding. fold-agent writes an agent's own work into the main tree, a dry run until --apply, and never removes its "
            + "worktree. Every path its status lists - none under a copy a host keeps in its worktree, where a host's repositoryPath "
            + "names a directory of it, which is no work of the agent's, ignored by git or not, and is never folded - and every path "
            + "it shares with the main tree - handed to it, or written or "
            + "removed by an earlier fold - goes in one list: its own, written; deleted, removed first, with the directories that "
            + "leaves empty, so a file it turned into a directory, or a directory into a file, makes room for what replaced it; "
            + $"inherited, shared and unchanged; already in the main tree; merged, where both trees changed it and {FoldAllowances.MergeOption} "
            + "names it, or it is the arm registry, merged by arm unasked; or settled. A shared path is compared with what "
            + "both trees held, any other with the blob at the agent's own base as git status compares, so a line-ending "
            + "conversion is no change, a changed mode is one, and a sibling's committed fold is never written over. What a fold "
            + "writes is recorded as shared: when a review sends the agent back, its later change of such a path - putting it back "
            + "as it was included - is its work to fold like any other. The whole fold is refused, and nothing written, where the "
            + "main tree changed a path the agent shares after the agent was last handed it or folded, or any other of its paths "
            + "since the agent's base - made, changed, made a directory of or removed by a commit, by an uncommitted edit or by "
            + "both, which the message says - where the "
            + "agent's HEAD is off its base, a commit made inside it among the ways, or a move of its base stands stopped part way, "
            + "for a link, a repository of its own or a path in one, a path in a submodule of the main tree's - which the message says it made by a "
            + "commit or staged, and which --settled leaves out - or a path leading out of the main tree, "
            + "where what the main tree holds is in "
            + "the way of what it writes - a file where a directory goes, or files the fold does not remove in a directory a file "
            + "replaces, each said made or changed since the agent's base where the main tree did either, as any other path is, "
            + "or ignored by git - "
            + "and for an anchor registry the agent changed as a file: its rows go in through its rows directory only. "
            + "A rename of case alone the agent made, where both trees find a name in any case and the main tree's git index names "
            + "the file as before, is refused by name: a fold writes files, and the main tree's git would go on naming the file as "
            + "before - git mv -f there makes the rename, of a file in a directory renamed in case too, and the fold run again weighs the one file, under its new name. The renamed file is weighed against the base's under its old name, found in "
            + "any case whatever core.ignorecase says: an edit made with the rename merges with the main tree's, and the main "
            + "tree's removal of the file refuses it, never undone. A file a tree spells on disk otherwise than its git index, "
            + "where the tree finds a name in any case, is one file whatever core.ignorecase says, weighed under the index's name - "
            + "save where the part spelled otherwise holds a character outside ASCII and core.ignorecase is false: such a name "
            + "may be composed otherwise in Unicode on disk, so it is listed under both spellings, and a fold of it stops at the "
            + "second. "
            + "A path both trees changed, each holding a file there that is not what both held, is still weighed in full: its "
            + "refusal says what a three-way merge of the two gives - git's merge, of the forms git stores, from what both held, "
            + "which for a shared path are the bytes kept beside the agent's seed, or found by their digest in the main tree's "
            + "history where none were kept, and for any other its base's - clean, with the hunks each side brought; conflicting, "
            + "with the conflicts shown; or none offered, with why - and names the command that takes the clean ones. "
            + $"{FoldAllowances.MergeOption} <path>, once for each, takes a clean merge: written into both trees, the main tree's "
            + "first, and recorded as shared once both hold it, so a fold that stopped between the two merges again to the same "
            + "bytes. It is never taken unasked, a conflict never, and a clean textual merge proves nothing about the program: "
            + "build and test the tree before you commit it, and have the agent's session read the file again before it writes "
            + $"it. A {FoldAllowances.MergeOption} naming no path the fold weighs is refused as the misspelling it most likely is, and one "
            + "naming a path with nothing left to merge is let stand, so the command line of a fold that stopped part way runs again; "
            + $"a path named with both {FoldAllowances.MergeOption} and {FoldAllowances.SettledOption} is a usage error, exit "
            + $"{HarnessExit.UsageError}, and a {FoldAllowances.MergeOption} naming an anchor registry or the arm registry is refused. "
            + "Never merged, whatever is named: a deletion against a change, a path both trees made, a version that is a link "
            + "or is reached through one, a file git reads as "
            + "binary or will not merge, one whose merge attribute asks for another merge, and an anchor "
            + "registry; nor is the arm registry ever merged by line. The arm registry (mutations.registry) both trees changed is "
            + "merged by arm, unasked - each arm, and each section's heading (the comments a blank line parts from the row below "
            + "them), from the side that alone added, removed or changed it, each version as its tree "
            + "holds it, from nothing where neither held a registry before - and taken only where the merged text reads as a "
            + "registry of the tree as the command leaves it, as check-mutations reads one ('help mutations'); an arm or a heading "
            + "the two changed differently, a heading no row of the merge would stand under, a version that cannot be read as a "
            + "registry, or a merged text that does not read as one "
            + "refuses the path, each shown, and so do shared bytes that cannot be found, since an arm one side removed would come "
            + "back. Whether a file can be run is merged with its content: the "
            + "merged file takes the bit of the side that "
            + "changed it, and the bit alone never conflicts - but a registry both trees made, one so that it can be run and one "
            + "not, is offered no merge, since nothing either held before says which is meant; Windows keeps no such bit, and "
            + "none is read or set there. "
            + "Either, naming a file git was told not to look at, hands the agent the uncommitted change there with it, which the answer says; no step of a run does, whatever its allow names. "
            + "--settled <path> names a path you reconciled in the main tree by hand: once the rest is written, the main tree's copy - "
            + "a file, or its absence - is handed to the agent, over only what was weighed there, and recorded as shared, so its next "
            + "fold starts from the reconciliation. A path both trees already hold alike is recorded, one both trees and the seed "
            + "agree on is let stand, so the line that ran once runs again, and one reached through a link, or a directory git will "
            + "not look into, is left out and said to be; one only the agent changed is refused, since nothing was reconciled there "
            + "and handing the main tree's copy would undo its change. It is not a --force. A path this process "
            + "cannot look at is never read as absent: the fold fails, nothing written. A file of either tree that changed after "
            + $"it was weighed is never written over: the fold stops there, exit {HarnessExit.Incomplete}, and run again weighs it "
            + "anew. Then the rows it declares anew are applied, all or nothing, each held to what write-anchor and set-anchor "
            + "refuse - a cell they would store cut, a citation of a row neither registry nor the fold's own rows hold - and to two "
            + "rules of its own. A row no registry holds is made only where --new <ID> names it, since a typo in an existing row's "
            + "id would make it a second row; and a cell of an existing row whose stored text the agent's does not keep word for "
            + "word - neither respaced, nor kept whole in an addendum, nor filling an empty cell - is written only where "
            + "--accept-lost <ID>:<cell> names it: the dry run shows what each such cell loses, word by word, and the command that "
            + "writes it, on its line 'to write them:', and --apply refuses the fold, writing nothing, until each is named - and so "
            + $"the dry run that shows it exits {HarnessExit.Refused} itself. Every "
            + "refusal of every row is named in one run. A --new or an --accept-lost naming a row the agent did not file is "
            + "refused, and so is an --accept-lost naming a cell that keeps its stored text, and a --new naming a row a registry "
            + "holds other than as declared; one naming a row an earlier fold of the agent applied is let stand, so the command "
            + "line of that fold runs again. An existing row is changed in the cells that differ, and one already as declared left "
            + "alone; a write that fails puts both registries back byte for byte. A row an earlier fold applied, declared as it was "
            + "then, is never applied again, so a change the registries took since stands. One declared anew over it is weighed "
            + "cell by cell - priority, status, trigger, closing, cross-refs - from what that fold recorded as declared, against "
            + "the registries as the write finds them: a cell only the agent changed is written; one only the registries changed "
            + "is kept, and said, and stays kept at each fold until the agent changes it; one both changed alike is left; and one "
            + "both changed otherwise is written over the registries' only where --accept-over <ID>:<cell> names it, the dry run "
            + "showing the three texts - what --accept-over consents to includes what the registries' text loses. The fold never "
            + "writes the agent's own row files: before it changes a kept cell, the agent writes the registries' text into it, or "
            + "its change is two changes of one cell. The verdict is one decision: where anchors.triggerCarriesVerdict holds, a "
            + "row's status and its trigger state it together, so where the registries changed one of the two and the agent the "
            + "other, and the row taken one from each would state two verdicts though the agent's states one - a row the main tree "
            + "reopened that the agent closes again with its trigger, its status file closed as it was, or a row the main tree "
            + "closed that the agent keeps open - both are weighed as both changed, each line of the dry run saying why, and "
            + "written, the agent's together, only where --accept-over <ID>:status and --accept-over <ID>:trigger name them; "
            + "until both are named nothing of the row is written, and the registries' verdict stands. A row the agent declares "
            + "with two verdicts itself is refused for them before any cell of it is weighed, whatever the row taken one from each "
            + "would state, no consent asked. Where the setting does not hold, the status alone "
            + "carries the verdict and is weighed as any cell is: one the agent's file holds as it declared it then is kept, "
            + "whatever its trigger says. An --accept-over naming a cell not both changed is refused, as is one naming "
            + "a row the agent did not file, and one naming a row declared as its earlier fold recorded it is let stand; a row an "
            + "earlier fold applied that the registries no longer hold is refused, to be set by hand.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Deleting. delete-agent folds what is left and applies the rows, proves nothing is left to fold, copies the agent's "
            + $"Claude transcripts, found by session id under {ClaudeTranscripts.ConfigDirectoryVariable} or ~/.claude, into "
            + $"{OrchestratorLayout.LogsDirectoryName}/<agent>/ - one not found is said, and one found and not kept stops it before "
            + "anything is closed - and keeps what the evidence roots named before the fold and after it hold, each copy proved, in "
            + "a directory named for the run; a root that is or passes through a link, and a link under one, is neither kept nor "
            + "counted. It then records the agent closed, "
            + "deletes the evidence files still holding what was kept - one that cannot be deleted is named and left, and stops "
            + "the removal - and removes the worktree and its copies on hosts through delete-worktree - never forced, and its "
            + "evidence check kept, so a file written late stops it. It says "
            + "deleted only once the directory, git's record of it and every recorded copy are gone. --discard-uncommitted "
            + "abandons an agent: nothing folded and no rows applied, its evidence and transcripts still kept. Its dry run lists "
            + "every changed path that is lost, a file git ignores that it was handed and changed among them; the ignored files it "
            + "was never handed, a build's outputs among them, are deleted with the worktree too, and are not listed.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A closed agent is never folded again. Run again, delete-agent compares its worktree with what closing it recorded, "
            + $"never with the main tree: a file changed or new since is work, left for you, and it exits {HarnessExit.Incomplete}; "
            + "a file gone since is the debris of a removal that stopped part way. A directory at its path with no .git of its "
            + "own is never forced: its evidence is kept again, and the delete-worktree --force that removes it is named for you; "
            + $"since every --apply of it ends so, its dry run exits {HarnessExit.Incomplete} too, naming the same command and "
            + "keeping nothing. A worktree made at its path since is not its to remove.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Every command that writes the main tree or an agent's worktree holds it, as a sync holds a copy - fold-agent, "
            + "seed-agent, refresh-agent and delete-agent hold the agent's worktree as well as the main tree, and rebase-agent "
            + "holds its worktree - so no leg builds in either meanwhile, save that refresh-agent, which only reads the main "
            + "tree, shares it with the legs that build there; and once one has written, an interruption waits for it "
            + "to finish. A dry run of the four asks with the very hold its --apply takes, so a run holding what it needs is "
            + $"named and the dry run refused itself, exit {HarnessExit.Refused}, saying that nothing in the request needs "
            + "correcting; the refusal an --apply gives names the holder in the words of the dry run's 'held now:' line, where "
            + "its run's leg stands included. A holder is a fact about one moment, so 0 "
            + "from a dry run never promises the tree will still be free when the --apply is typed. A leg that works in a copy "
            + "of the tree holds only the copy ('help legs'): a fold and such a leg never "
            + "refuse each other, and a fold that lands while the run is still reading the tree ends its legs inputs-moved with "
            + "nothing run - seconds, at the run's start - while the same run started again reads the folded tree. "
            + "delete-agent alone names a copy a run holds, since it removes every copy with the worktree: a host's, a leg copy "
            + "kept in it, and a mutation worker, each in its own words. delete-agent refuses to run from "
            + "inside the worktree it removes, and so does its dry run, "
            + "and an agent made under a worktrees root the configuration no longer names is refused with nothing touched. "
            + "delete-orchestrator deletes the orchestrator once every agent of it whose work is folded is deleted and no worktree "
            + "but a live read-only agent's is left below its directory, nor any directory holding a .git of its own that git "
            + $"records no worktree at - until then it refuses ({HarnessExit.Refused}), naming each - and the evidence, "
            + "transcripts, steps and sessions its agents kept, whatever their kind or state, and the run's own steps and report, "
            + "only with --delete-evidence; an agent's folder that holds no agent.json - a crash or a full disk left it before the "
            + "record - names no agent, stands in the way of nothing and goes with it, said, and delete-agent takes such a folder "
            + $"away alone, refused ({HarnessExit.Refused}), nothing changed, while a live engine owns the run, where a tree stands at the agent's "
            + "place, or where it keeps any of what --delete-evidence guards; an "
            + "agent that only reads holds nothing but records and its tree, which is removed as delete-agent removes it, nothing "
            + "folded, and goes with it, deleted or not; what the run's agents downloaded, in .downloads/<run>-<start>/ of the main checkout, stays, and "
            + "the deletion names it; and a run's codebase graph - made from the tree, and made again whenever "
            + "asked - goes with it and is never counted among what --delete-evidence guards, as does a copy of a commit a run's "
            + "sweep made in its directory and was cut off before taking away, git's record of it with it, and each step's "
            + $"{OrchestratorLayout.ChildrenDirectoryName}/, the records of what its children lead, which the sweep reads - save one "
            + "its sweep would leave as it is, nothing it names ended from here (one that does not read, one whose owner is another "
            + "system's or machine's, one this system ends nothing of), which it reads, acting on nothing, before any session is "
            + $"ended, and which goes only with --delete-evidence, refused ({HarnessExit.Refused}) naming each until then. It "
            + "removes the record, then the mark of its deletion beside it, last, so one that stops part way finishes when run again; a link at its agents' directory, "
            + "or at an agent's in it, is no agent, wherever it leads - another orchestrator's agent among it - and nothing it leads to is listed, read, counted or "
            + "swept: it goes as itself, named among what went - while every command on one agent by its name and resume-orchestrator "
            + $"refuse it ({HarnessExit.Refused}), naming it and where it leads, nothing read, written or run through it, as a run naming its next agent does one "
            + "at the agents' directory or at the name it would give (one at another agent's name keeps that name) - and a link at its own directory refuses it "
            + $"({HarnessExit.Refused}), saying where it leads, before anything is read, marked or swept, nothing changed; once it has passed every refusal it "
            + "marks the run as being deleted before anything goes - its reading agents' trees included - in a file beside the record, "
            + $"{OrchestratorLayout.DeletionMarkFileName}, which it removes after the record and no released build reads, the record keeping its shape - so from then on the run "
            + "reads as gone to every command - "
            + $"a listing passes it over, and a read or a write of it is refused ({HarnessExit.Refused}) as being deleted - and a "
            + "deletion stopped part way leaves it so until run again, which finishes it with nothing asked again - a copy a host "
            + "still keeps of a reading agent's tree gone by then is removed, or named and the deletion unfinished, each reading agent's "
            + "tree asked whatever stopped another's and what each said printed - the evidence going as that "
            + "deletion decided - a mark there that does not read is a deletion begun all the same, said naming it, whose finish asks every "
            + "refusal a first deletion asks, each naming the mark and that, where no deletion of the run began, removing it reopens the run, "
            + "the evidence going as its own --delete-evidence decides, and one that could not be read at all fails every command on the run, a listing of it by its name among them "
            + $"({HarnessExit.FileFailed}), nothing changed, while a listing of every run names it beside the others and a first graph sync seeds nothing from it; "
            + "a record there that does not read, or could not be read at all, beside a mark is never read as being deleted: every command fails "
            + $"in the record's own code ({HarnessExit.Refused}, or {HarnessExit.FileFailed}), nothing changed, naming the mark - and why, where it does not read either - and the way on, "
            + $"the mark's own failure ({HarnessExit.FileFailed}) said beside the record's where the mark could not be read at all, whose way on lets this process read the mark first - mend the record, or, where the "
            + "folder holds nothing but the two, remove it, and delete-orchestrator then finishes; a folder it emptied and could not "
            + "remove stands empty, or holds nothing but that mark, which is no orchestrator, no run and no agent: run again it removes it, and a start of a run by "
            + "that name, or create-orchestrator, takes it over, removing the mark first; a mark that reads marks only the record it was put down for. "
            + $"It is refused ({HarnessExit.Refused}), nothing changed, while another command reads the run's codebase graph ('{Codebase.CodebaseGraphQueryService.CommandName}'). Nothing is written of an orchestrator "
            + $"that is gone, and no command brings its directory back: a pause, a stop, an answer or an amendment that comes too late is refused ({HarnessExit.Refused}), "
            + "nothing asked or handed over, one waited on says the run was deleted and the request went with it, and a command "
            + "that ends over it keeps its answer and its code - but a refusal in the words of the run's own records (its definition, "
            + "state, updates or questions, what is asked of its engine in 'stop.json' or handed to it in its inbox; not a write's failure or an owner's), which is said as the run gone - and reads and names nothing of the run - no record, no advice, no log line, "
            + "never the status, questions or spend of another made by its name - save where the run goes as the end writes its line, "
            + "which is then said not taken.");

        return builder.ToString();
    }
}
