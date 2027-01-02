using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// Where one orchestrator keeps everything it and its agents hold, under <c>.orchestrators/&lt;name&gt;</c> in the main
/// checkout. Every path is spelt here and nowhere else.
/// </summary>
/// <remarks>
/// <code>
/// agent.json                  the orchestrator's own record
/// logs/&lt;name&gt;.jsonl          one line for each run that reached the orchestrator or one agent, refusals included
/// logs/&lt;agent&gt;/              the agent's Claude transcripts, kept when it is deleted
/// work/&lt;agent&gt;/              the agent's scratch and task files, outside its worktree
/// plans/&lt;name&gt;/              plans, the orchestrator's own and one directory for each agent
/// agents/&lt;agent&gt;/agent.json   the agent's record
/// agents/&lt;agent&gt;/seed.json    what it shares with the main tree: each path handed to it or folded, with its digest
/// agents/&lt;agent&gt;/shared/&lt;sha256&gt;   the bytes of each file it shares, kept to merge from
/// agents/&lt;agent&gt;/rows/        the anchor rows it files, one directory for each
/// agents/&lt;agent&gt;/applied-rows.json   the rows its folds applied, each as declared then
/// agents/&lt;agent&gt;/issues.jsonl        what an agent of a run said of the issues it filed, changed or closed, a line a call
/// agents/&lt;agent&gt;/evidence/    what its worktree's evidence roots held when it was deleted
/// agents/&lt;agent&gt;/sessions/&lt;id&gt;/   API clients only: one conversation with the provider, in the provider's own form
/// agents/&lt;agent&gt;/steps/&lt;step-key&gt;/   one step the agent runs, or that runs in or for its worktree, everything of the step in it
/// steps/&lt;step-key&gt;/          one step of the run that no agent owns, the create-agent that makes an agent included
///                             (&lt;step-key&gt;: the key the run names the step's instance by, one length at any depth -
///                             StepDirectoryName - its step.json linking it, the key it stands in and its own mark, its whole
///                             dotted name spelt from those where it is said; a run an earlier release began names its
///                             steps by their dotted instance ids: each that release made is where it kept it, under that id, and
///                             each made since under the key its id makes, both found by InstanceDirectory)
/// temp/&lt;launch&gt;/             every temporary directory a run's launch and its children keep: one directory a launch, held for the run's life
/// artifacts/                  the run's artifacts, kept for the run's life and copied wherever asked; both go with the run's directory
/// agents/&lt;agent&gt;/calls.jsonl  the calls the agent's work may cite, by the number each answer gave: what each asked and found, a line each
/// &lt;step&gt;/step.json            in either kind of step's directory: the step's own record
/// &lt;step&gt;/output.json          the step's output, validated, on one line
/// &lt;step&gt;/told.jsonl           what plan updates told the step and the notes its agent was given, a line for each telling and each taking out of one
/// &lt;step&gt;/stream.jsonl         a step an agent works: every event of every attempt of it, one JSON object to a line, masked
/// &lt;step&gt;/stream.id            beside it, which stream it is: an id made with it, a new one each time the stream is made again
/// &lt;step&gt;/result.json          a step an agent works: how its last attempt ended
/// &lt;step&gt;/notes.md             a reason step: what its agent left for whoever goes on, masked
/// &lt;step&gt;/user.md              a reason step: its first user message as it was sent, masked
/// &lt;step&gt;/handoff.md           the handoff a stop cut the step off with, until its next attempt is given it
/// &lt;step&gt;/policy.json          a reason step: the policy it started under, the agents' configuration as each start read it
/// &lt;step&gt;/untracked-at-start.jsonl   a reason step whose writes narrow its worktree: the paths the worktree held untracked as the step first started, which tell its own making apart
/// &lt;step&gt;/ledger.json          a leg step: its legs' ledger, as --json gives it
/// &lt;step&gt;/affected-ask.json    a work item's test step: what it asked of its item's changes before any of its legs ran
/// &lt;step&gt;/proof.json           a test step with a red leg: its proof of who broke each red test
/// &lt;step&gt;/proof/&lt;n&gt;/            the ledger of each run that proof made, numbered from 1
/// &lt;step&gt;/logs/                a leg step in an agent's worktree: each red leg's phase log that did not pass; a ci-wait: each red job's log, and by each red check's id its digest whole (.digest.json) and what its entry hands a step its policy keeps from the log (.logless.json)
/// &lt;step&gt;/fold.json            a fold family step: what its dry run named and stood, its question, each consent given, how its apply ended
/// &lt;step&gt;/commit-message.txt   a commit step: the message it commits with
/// &lt;step&gt;/pull-request-body.md  a pull-request step: the body it opens the pull request with, its file filled
/// &lt;step&gt;/graph.jsonl          a reason step that has a codebase graph: the line of its prompt, one line for each call of the graph tool and one for each escape of its narrowing
/// &lt;step&gt;/graph-pages/         a reason step given the graph tool or read_result: the whole result of each graph ask of more than one page, and where each page of a call's whole result begins, which their later pages read
/// &lt;step&gt;/working-set.json     a reason step that has a codebase graph: the nodes it edited, served, read and found, which seed the packs of the steps after it
/// &lt;step&gt;/targets/&lt;agent&gt;/     a refresh or a rebase of others or of source: one target's fold.json
/// &lt;step&gt;/web.jsonl            a step whose agent asks the web: each address and each search source asked, decided before it was asked and what it answered; written by every client whose step has the web
/// &lt;step&gt;/denials.jsonl        a step whose agent's calls the engine decides, on every client: each call the policy refused, with its rule
/// &lt;step&gt;/tool-results/call-&lt;digest&gt;.txt   a step whose agent's calls the engine decides, on every client: an answer longer than a page, a message of the agent's a compaction gave by reference, or the continuation record the conversation began with, whole, named by the digest of the id read_result reads it by - the call's id, the message's (message-&lt;digest&gt;), continuation-record - which read_result gives a page at a time
/// &lt;step&gt;/tool-results/call-&lt;digest&gt;.handed   a file the engine handed the step's conversation by an id, or a red entry handed it with a digest: the file's path, under the digest of the id - the entry's log, or, handed with none, the digest's own file; beside it, .digest.json after its name, that digest whole, which read_result gives an item of
/// &lt;step&gt;/children/&lt;id&gt;.json   in either kind of step's directory, on Linux and macOS: a session a contained child of the step leads while it runs, or the process group a phase of its legs - a set-up's up command apart - its keepAwake command or what carries a leg to a host leads while anything is in it
/// flow.json                   a run's few facts - how it stands, what it spent, what is asked of its engine - and how far its step log goes: the truth a resume goes on from
/// steps.jsonl                 a run's inputs and steps, and a line for each change of them, which flow.json names the end of; in a run an earlier release wrote last, whole in flow.json, until a session takes it up
/// workflow.json               a run's status - how it stands, its progress and what it waits on - for a person and a client to read, written as each pass ends where it changed
/// workflow-plan.jsonl         a run's plan - every declared step, by its number, with its instances counted - for a person and a client to read: every step as the run is made, then a line for each pass that turned one, each it turned whole
/// definition.json             the workflow's definition, frozen as the run began with it
/// questions.jsonl             every question the run raised and every answer it was given, written as the folds' ledger is
/// build-outputs.json          what the run found out of the projects that declare no buildOutputs, until config.json holds it
/// config-write.json           what the run is writing into config.json, there from before the write until it is committed or put back
/// updates.jsonl               every plan update the run has taken, and what became of it, written so too
/// notes.jsonl                 every note sent to a work item's agent, by another item's or a person, written so too
/// folds.jsonl                 the run's write-ahead ledger of its folds, and of each commit a commit step staged of them: a line for each change, whole in folds.json in a run an earlier release began, until a change of it is written
/// changes/&lt;id&gt;.json           what one entry of that ledger - a fold, or a refresh or a rebase - took of its agent's own change: each declaration, file and doubt, both sides of each file by their digests, and what reached anything it took out
/// changes/contents/&lt;sha256&gt;   the bytes of each side those name, and of each side of unfolded work asked for, kept once whatever names them
/// pre-existing-issues.jsonl   each pre-existing issue the run listed, written as the folds' ledger is: a line for each change
/// next-round.jsonl            each issue the run owes its next round, with its size and the item that settled it, written so too
/// refused-keys.jsonl          each key a provider refused, by its name and never its value, with the session of the run it was refused in
/// affected-tests.jsonl        the test units each test step that keeps them ran, under the key it names, written before its legs run, so too
/// events.jsonl                the run's events, one JSON object to a line
/// report.md, report.json      the report of the run's last session
/// inbox.json, stop.json       an answer, and a pause or a stop, handed to the engine running the run, until it takes them
/// asks/                       one call of ask-orchestrator or ask-orchestrator-status: the facts it answered from, as a person reads them, the files of its reporter's attempt, ask.json; the engine never reads it
/// web/searches.jsonl          what each source of the web search found once for the run, and each query it answered: the same query again is answered from here; written by every client whose step searches
/// graph/graph.json            the run's codebase graph: the base's manifest, every file it keeps with its blob, state and extract
/// graph/lookups/&lt;digest&gt;.json  the record of the base's link as an ask looks its answer up in it, by the manifest's digest: what it was made of, and the files beside it, &lt;name&gt;.bin, that hold it, read by place, each over the ones before
/// graph/map.md, map.json      the run's repository map of the steps no read rule narrows, made once from the base as it stood when the first of them was pushed it or asked for it, and what it was made from; read as it is by every one after
/// graph/map.pages.jsonl       the map's pages after its first, where each begins and then a page a line, written with it and never again, each a whole page of the same size
/// graph/map-&lt;reads&gt;.md, .json, .pages.jsonl  the same, of the steps whose read rules are the same, named by their digest: no map holds a declaration of a file the steps given it may not read
/// graph/extracts/&lt;ab&gt;/&lt;name&gt;   one file's extract, written once, named by its blob, its path, its implementation and version
/// graph/extracts-unread/&lt;ab&gt;/&lt;name&gt;   the mark of an extract a read found not to read and could not take out, which the graph's next sync makes again
/// graph/sync.jsonl            a line for each sync of the graph, and for each check that looked at a file the view keeps; of a checkout's own graph, the last that changed it alone
/// graph/views/&lt;agent&gt;.json    an agent's view of the graph: what its worktree holds that the base does not
/// graph/views.json, views.journal.jsonl  the index of the views: each view's writing taken on, the extract it names at each path and what a record about to be written names beside, and its journal
/// graph/resolved/&lt;view&gt;/&lt;language&gt;/   what a language's resolver keeps of a view's tree, made again from the tree: of C#, projects/, projects-unread/, generated/, intermediate/, toolsets/, machine/, and the tree's index, index.json with index.journal.jsonl
/// graph/syncing/&lt;id&gt;         one file for each process with a sync or an answer of the graph under way
/// ../&lt;run&gt;.owner.json        beside the run's directory: the process whose engine holds the run
/// ../.web-index/&lt;source&gt;/    beside every orchestrator: the harness's index of a sitemap source's site, its state, pages and fill's record
/// </code>
/// The orchestrator's name and each agent's are the directories they are kept in, and an agent is never named as its
/// orchestrator, since the two would share a log and a plans directory.
/// </remarks>
/// <param name="Name">The orchestrator's name.</param>
/// <param name="Directory">Its directory.</param>
public sealed record OrchestratorLayout(string Name, string Directory)
{
    /// <summary>The name of the file every record is kept in: the orchestrator's, and each agent's.</summary>
    public const string RecordFileName = "agent.json";

    /// <summary>The directory an orchestrator's logs are kept in.</summary>
    public const string LogsDirectoryName = "logs";

    /// <summary>The directory an orchestrator's agents' scratch and task files are kept in.</summary>
    public const string WorkDirectoryName = "work";

    /// <summary>The directory an orchestrator's plans, and its agents', are kept in.</summary>
    public const string PlansDirectoryName = "plans";

    /// <summary>The directory an orchestrator's agents are kept in.</summary>
    public const string AgentsDirectoryName = "agents";

    /// <summary>The name of the file an agent's seed is kept in.</summary>
    public const string SeedFileName = "seed.json";

    /// <summary>The directory the bytes of the files an agent shares with the main tree are kept in.</summary>
    public const string SharedDirectoryName = "shared";

    /// <summary>The directory an agent files its anchor rows in.</summary>
    public const string RowsDirectoryName = "rows";

    /// <summary>The name of the file the rows an agent's folds applied are kept in.</summary>
    public const string AppliedRowsFileName = "applied-rows.json";

    /// <summary>The name of the file the issues an agent filed, changed or closed through its issue tools are kept in.</summary>
    public const string IssuesFileName = "issues.jsonl";

    /// <summary>The directory an agent's conversations with an API client are kept in.</summary>
    public const string SessionsDirectoryName = "sessions";

    /// <summary>The directory steps are kept in, under the run and inside each agent's directory.</summary>
    public const string StepsDirectoryName = "steps";

    /// <summary>The name of the file a step's handoff is kept in.</summary>
    public const string HandoffFileName = "handoff.md";

    /// <summary>The directory an agent's evidence is kept in when it is deleted.</summary>
    public const string EvidenceDirectoryName = "evidence";

    /// <summary>The extension of a log: one JSON object to a line.</summary>
    public const string LogExtension = ".jsonl";

    /// <summary>The directory, in a step's own, where each session a contained child of the step leads, and each group its legs' work leads, is recorded while it runs.</summary>
    public const string ChildrenDirectoryName = "children";

    /// <summary>The extension of the record of a step's child's session or process group.</summary>
    public const string ChildExtension = ".json";

    /// <summary>The name of the file a run's facts are kept in, with how far its step log goes; in a run an earlier release wrote last, its state whole.</summary>
    public const string FlowFileName = "flow.json";

    /// <summary>The name of the log a run's inputs and steps are kept in, a line for each change of them.</summary>
    public const string StepsFileName = "steps.jsonl";

    /// <summary>The name of the file what a run's end freed is kept in (<see cref="FreedFile"/>).</summary>
    public const string FreedFileName = "freed.json";

    /// <summary>The name of the directory what the deletion of each of a run's agents freed is kept in (<see cref="FreedDirectory"/>).</summary>
    public const string FreedDirectoryName = "freed";

    /// <summary>The name of the file a run's status is kept in, for a person and a client to read.</summary>
    public const string WorkflowStatusFileName = "workflow.json";

    /// <summary>The name of the log a run's plan is kept in, for a person and a client to read: a line for each pass that turned it.</summary>
    public const string WorkflowPlanFileName = "workflow-plan.jsonl";

    /// <summary>The name of the log a run's pre-existing issues are kept in, a line for each change of them.</summary>
    public const string PreExistingIssuesFileName = "pre-existing-issues.jsonl";

    /// <summary>The name of the log a run's refused keys are kept in, a line for each, by its name and never its value.</summary>
    public const string RefusedKeysFileName = "refused-keys.jsonl";

    /// <summary>The name of the log a run's issues owed its next round are kept in, a line for each change of them.</summary>
    public const string NextRoundFileName = "next-round.jsonl";

    /// <summary>
    /// Where a release up to 0.7.2 kept the record the log <paramref name="log"/> keeps a line for each change of
    /// (<see cref="EntryLog{TFile, TLine}"/>): beside it, by the same name, one document of JSON written whole, whose read is
    /// refused; null for the run's plan (<see cref="WorkflowPlanFileName"/>), its notes (<see cref="NotesFileName"/>) and an
    /// agent's issues (<see cref="IssuesFileName"/>), which no release kept but as their logs - so a file of that name beside
    /// one is none of such a release's.
    /// </summary>
    /// <param name="log">The log.</param>
    public static string? OlderFileOf(string log)
        => Path.GetFileName(log) is WorkflowPlanFileName or NotesFileName or IssuesFileName ? null : Path.ChangeExtension(log, ".json");

    /// <summary>The name of the file an agent's item keeps its closure ledger in, under the agent's directory.</summary>
    public const string ClosureLedgerFileName = "closure-ledger.json";

    /// <summary>The name of the log a run's record of affected tests is kept in, a line for each change of it.</summary>
    public const string AffectedTestsFileName = "affected-tests.jsonl";

    /// <summary>The name of the file the orchestrator entry is frozen in, as it ran.</summary>
    public const string DefinitionFileName = "definition.json";

    /// <summary>The name of the file a run's events are appended to, one JSON object to a line.</summary>
    public const string EventsFileName = "events.jsonl";

    /// <summary>The name of the log of what the turns of a run's attempts under way spend, a line for each (<see cref="Flow.FlowSpendLog"/>).</summary>
    public const string SpendFileName = "spend.jsonl";

    /// <summary>The name of the log every question a run raised and every answer it was given is kept in, a line for each change of them.</summary>
    public const string QuestionsFileName = "questions.jsonl";

    /// <summary>The name of the log every plan update a run has taken is kept in, a line for each change of them.</summary>
    public const string UpdatesFileName = "updates.jsonl";

    /// <summary>The name of the log every note sent to a work item's agent is kept in, a line for each.</summary>
    public const string NotesFileName = "notes.jsonl";

    /// <summary>The name of the file what another process asked of the running engine is kept in, until it is taken.</summary>
    public const string StopFileName = "stop.json";

    /// <summary>The name of the file what a person gave from another terminal is kept in, until the engine has written it where it belongs.</summary>
    public const string InboxFileName = "inbox.json";

    /// <summary>The name of the file a run's report is written in, at the end of every session.</summary>
    public const string ReportFileName = "report.md";

    /// <summary>The name of the file a run's report is written in as one JSON document, beside its markdown.</summary>
    public const string ReportJsonFileName = "report.json";

    /// <summary>
    /// The directory one call of <c>ask-orchestrator</c> and <c>ask-orchestrator-status</c> is kept in - the facts it was
    /// given, the files of its reporter's attempt, and <c>ask.json</c>. The engine never reads it.
    /// </summary>
    public const string AsksDirectoryName = "asks";

    /// <summary>
    /// The directory one call of <c>analyze-orchestrator-report</c> is kept in - the files of its analyst's attempt, and
    /// the analysis it answered with, beside the report it read. The engine never reads it.
    /// </summary>
    public const string AnalysisDirectoryName = "analysis";

    /// <summary>The name of the file an analysis is kept in, with the report it read named by its hash.</summary>
    public const string AnalysisFileName = "analysis.json";

    /// <summary>The name of the file an analysis is said in as Markdown.</summary>
    public const string AnalysisMarkdownFileName = "analysis.md";

    /// <summary>The name of the file an analysis keeps the report it read in: the very bytes whose hash it names.</summary>
    public const string AnalysisReportFileName = "report.json";

    /// <summary>
    /// The name of the file the mark of an orchestrator's deletion begun is kept in, in its directory beside its record
    /// (<see cref="OrchestratorDeletion"/>): named by the one owner of the names of files kept beside a record
    /// (<see cref="Execution.BesideRecord"/>), after the record and <see cref="DeletionKind"/>.
    /// </summary>
    public static string DeletionMarkFileName { get; } = Execution.BesideRecord.FileOf(RecordFileName, DeletionKind);

    /// <summary>What the file beside an orchestrator's record that marks its deletion begun holds, as its name says it.</summary>
    public const string DeletionKind = "deleting";

    /// <summary>The name of the file a run's live owner is kept in, beside the run's directory.</summary>
    public const string OwnerFileName = ".owner.json";

    /// <summary>The name of the file a step's own record is kept in, in its directory.</summary>
    public const string StepRecordFileName = "step.json";

    /// <summary>
    /// The name of the file a step's tellings by plan updates are kept in, in its directory beside its record: a line for
    /// each telling and each taking out of one, appended once (<see cref="Flow.FlowStepToldLine"/>), up to where the record
    /// names (<see cref="Flow.FlowStepRecord.ToldKept"/>).
    /// </summary>
    public const string StepToldFileName = "told.jsonl";

    /// <summary>The step's policy as it started under it: the agents' configuration as resolved - agentPolicy, the web search it asks, what it runs on - read when the step starts, as its prompts are.</summary>
    public const string PolicyFileName = "policy.json";

    /// <summary>
    /// The name of the file a reason step whose <c>writes</c> narrow what it writes in its worktree keeps, in its directory,
    /// the worktree's untracked paths in as the step first started: what tells the step's own making apart, which it may
    /// delete whatever its writes say (<see cref="Agents.Policy.AgentStepStart"/>); written once, and read by every later
    /// attempt, answer and resume of the step.
    /// </summary>
    public const string StepUntrackedFileName = "untracked-at-start.jsonl";

    /// <summary>
    /// The name of the directory a reason step whose <c>writes</c> narrow what it writes in its worktree keeps, in its own,
    /// what that worktree held outside those paths before a program of its agent's ran with no isolation, until all of it is put
    /// back (<see cref="Agents.Runtime.WritesOutside"/>); gone once the step ends.
    /// </summary>
    public const string StepOutsideDirectoryName = "outside";

    /// <summary>The directory of a reason step that keeps what stood where a start again of it put a file back outside its paths (<see cref="Agents.Runtime.WritesOutside"/>), one numbered directory a start.</summary>
    public const string StepReplacedDirectoryName = "replaced";

    /// <summary>The name of the file a step's output is kept in, validated, in its directory.</summary>
    public const string StepOutputFileName = "output.json";

    /// <summary>
    /// The name of the file a reason step's notes are kept in, masked, in its directory: what its agent left for whoever
    /// goes on, as its answer's envelope said it.
    /// </summary>
    public const string StepNotesFileName = "notes.md";

    /// <summary>The name of the file a step's first user message is kept in, masked, in its directory: as sent, holding the parts it was given.</summary>
    public const string StepUserFileName = "user.md";

    /// <summary>The name of the file a leg step keeps its legs' ledger in, as <c>--json</c> gives it, in its directory.</summary>
    public const string StepLedgerFileName = "ledger.json";

    /// <summary>The name of the file legs that tested an agent's worktree keep what it held in, beside their ledger (<see cref="Flow.LegTreeStand"/>).</summary>
    public const string StepTreeFileName = "tree.json";

    /// <summary>
    /// The name of the file a work item's test step keeps, in its directory, what it asked of its item's changes before any
    /// of its legs ran (<see cref="Testing.Affected.AffectedAsk"/>), whole - even where the step was then skipped.
    /// </summary>
    public const string AffectedAskFileName = "affected-ask.json";

    /// <summary>
    /// The name of the file a test step keeps, in its directory, what its red legs were proved of - who broke each red
    /// test (<see cref="Flow.FlowProof"/>) - written as each run of the proof ends, and whole once it ended.
    /// </summary>
    public const string ProofFileName = "proof.json";

    /// <summary>
    /// The name of the directory a test step keeps, in its directory, the ledger of each run its proof made, each under its
    /// number from 1 (<see cref="Flow.FlowProofRun.Number"/>).
    /// </summary>
    public const string ProofDirectoryName = "proof";

    /// <summary>
    /// The name of the directory a leg step in an agent's worktree keeps, whole, the log of each red leg's phase that did
    /// not pass, as <c>&lt;leg&gt;.&lt;phase&gt;.log</c>, in its directory.
    /// </summary>
    public const string StepLogsDirectoryName = "logs";

    /// <summary>The name of the run's write-ahead ledger of its folds, and of each commit a commit step staged of them.</summary>
    public const string FoldsFileName = "folds.jsonl";

    /// <summary>The name of the file that keeps what the run found out of the projects that declare no <c>buildOutputs</c>.</summary>
    public const string BuildOutputsFileName = "build-outputs.json";

    /// <summary>The name of the file that says what the run is writing into config.json, from before the write until it is committed or put back.</summary>
    public const string ConfigWriteFileName = "config-write.json";

    /// <summary>
    /// The directory, in the run's own, each entry of its ledger of folds keeps what its agent changed itself in, as
    /// <c>&lt;id&gt;.json</c>, and each fold what its write wrote, as <c>&lt;id&gt;.jsonl</c>.
    /// </summary>
    public const string OwnChangesDirectoryName = "changes";

    /// <summary>
    /// The directory, in <see cref="OwnChangesDirectoryName"/>, the bytes of each side of an agent's own change are kept in,
    /// each as a file named by its SHA-256. No entry's id is its name, so none is ever kept over it.
    /// </summary>
    public const string OwnContentsDirectoryName = "contents";

    /// <summary>The name of the file a <c>commit</c> step writes the message it commits with to, in its directory, as <c>git commit -F</c> reads it.</summary>
    public const string StepCommitMessageFileName = "commit-message.txt";

    /// <summary>The name of the file a <c>pull-request</c> step writes its body to, filled, in its directory, as the forge's tool reads it.</summary>
    public const string StepPullRequestBodyFileName = "pull-request-body.md";

    /// <summary>
    /// The name of the file a fold family step keeps in its directory - or in its target's, for a step of targets:
    /// what its dry run named and stood, the question it asked, each consent it was given and how its apply ended.
    /// </summary>
    public const string StepFoldFileName = "fold.json";

    /// <summary>The name of the file a reason step that has a codebase graph keeps the line of its prompt, a line for each call of the <c>graph</c> tool and one for each escape of its narrowing in, in its directory.</summary>
    public const string StepGraphFileName = "graph.jsonl";

    /// <summary>
    /// The name of the directory a conversation keeps its kept answers in (<see cref="Pages.KeptAnswers{TKept}"/>) - a
    /// reason step's, in its own directory, and a side-task's, in its records: one file an ask - the whole result of a graph
    /// ask of more than one page, under the digest of the graph it was computed on, and where each page of a call's whole
    /// result begins, under the digest of its file - so a later page, a resumed conversation and one that goes on with the
    /// step's work read pages of that one result. The one spelling of the name.
    /// </summary>
    public const string StepPagesDirectoryName = "graph-pages";

    /// <summary>
    /// The name of the file a reason step that has a codebase graph keeps its working set in, in its directory: the nodes it
    /// edited, served, read and found, which seed the packs of the steps after it.
    /// </summary>
    public const string StepWorkingSetFileName = "working-set.json";

    /// <summary>The name of the directory a step of targets keeps one directory for each target in, in its own.</summary>
    public const string StepTargetsDirectoryName = "targets";

    /// <summary>The directory a run's codebase graph is kept in: made from the tree, and made again whenever asked.</summary>
    public const string GraphDirectoryName = "graph";

    /// <summary>
    /// The name of the directory a run keeps the remote workflows it began with in, in the workflow cache's own shape: what
    /// its steps read as they run, so no pruning of the user's cache takes a file from a run that started.
    /// </summary>
    public const string RemoteWorkflowsDirectoryName = "remote-workflows";

    /// <summary>The name of the file the base's manifest's record is kept in, in the graph's directory.</summary>
    public const string GraphManifestFileName = "graph.json";

    /// <summary>
    /// The name of the file the base's manifest's journal is kept in, in the graph's directory: a line for each sync by paths
    /// and each check that wrote the manifest after its record (<see cref="Codebase.CodeGraphManifestChange"/>).
    /// </summary>
    public const string GraphJournalFileName = "graph.journal.jsonl";

    /// <summary>The name of the file an earlier release kept the base's link result in, in the graph's directory: read by none since, and taken out as the manifest is written.</summary>
    public const string GraphSymbolsFileName = "symbols.jsonl";

    /// <summary>The name of the file an earlier release kept that link result's journal in, taken out with it.</summary>
    public const string GraphSymbolsJournalFileName = "symbols.journal.jsonl";

    /// <summary>The name of the file the run's repository map's first page is kept in, in the graph's directory, made once and read as it is.</summary>
    public const string GraphMapFileName = "map.md";

    /// <summary>The name of the file what the run's repository map was made from is kept in, in the graph's directory.</summary>
    public const string GraphMapMetaFileName = "map.json";

    /// <summary>The name of the directory a graph's lookups are kept in, in the graph's directory.</summary>
    public const string GraphLookupsDirectoryName = "lookups";

    /// <summary>The name of the directory every file's extract is kept in, once, in the graph's directory.</summary>
    public const string GraphExtractsDirectoryName = "extracts";

    /// <summary>The name of the directory each extract a read found not to read, and could not take out, is marked in, in the graph's directory.</summary>
    public const string GraphExtractsUnreadDirectoryName = "extracts-unread";

    /// <summary>The name of the directory each process with a sync or a read of the graph under way is named in, in the graph's directory.</summary>
    public const string GraphSyncsDirectoryName = "syncing";

    /// <summary>The name of the file one line is appended to for each sync of the graph, in its directory.</summary>
    public const string GraphSyncFileName = "sync.jsonl";

    /// <summary>The name of the directory what the resolvers ask of each tree's projects is kept in, in the graph's directory.</summary>
    public const string GraphResolvedDirectoryName = "resolved";

    /// <summary>The name of the directory each agent's view of the graph is kept in, in the graph's directory.</summary>
    public const string GraphViewsDirectoryName = "views";

    /// <summary>
    /// The name of the file the index of the views is kept in, in the graph's directory: which writing of each agent's view's
    /// record it took on, which extract the view names at each path, and what a record of it about to be written names beside
    /// (<see cref="Codebase.CodeGraphViewsIndex"/>).
    /// </summary>
    public const string GraphViewsIndexFileName = "views.json";

    /// <summary>
    /// The name of the file the journal of the index of the views is kept in, in the graph's directory: a line for each view
    /// written - before its record is, of what it names anew, and once it is, of what it names no longer - and for each taken
    /// out (<see cref="Codebase.CodeGraphViewsIndexChange"/>).
    /// </summary>
    public const string GraphViewsIndexJournalFileName = "views.journal.jsonl";

    /// <summary>What the name of each extract ends with: JSON, deflated (<see cref="FileSystem.JsonStateFile.WriteDeflated"/>).</summary>
    public const string GraphExtractExtension = ".json.gz";

    /// <summary>What the name of each view's record ends with.</summary>
    public const string GraphViewExtension = ".json";

    /// <summary>The directory, beside every orchestrator, of the harness's indexes of sites: a name no orchestrator has, for none begins with a dot.</summary>
    public const string WebIndexesDirectoryName = ".web-index";

    /// <summary>The directory a run keeps what its web search found in.</summary>
    public const string WebDirectoryName = "web";

    /// <summary>The name of the file, in the run's web directory, of what each source found once and each query it answered.</summary>
    public const string WebSearchesFileName = "searches.jsonl";

    /// <summary>
    /// What the web search of the run whose directory is <paramref name="runDirectory"/> keeps: what each source found once
    /// for the run, and each query it answered, so the same query again is answered from here with no request.
    /// </summary>
    /// <param name="runDirectory">The run's directory.</param>
    public static string WebSearchesFile(string runDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        return Path.Combine(runDirectory, WebDirectoryName, WebSearchesFileName);
    }

    /// <summary>
    /// Where the harness's index of the site of the web-search source named <paramref name="source"/> is kept: under the
    /// repository's orchestrators, so every run of the repository searches it and a later run starts from it.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="source">The source's name.</param>
    /// <exception cref="ArgumentException"><paramref name="source"/> is no source's name, which a directory is named by.</exception>
    public static string WebIndexDirectory(HarnessLayout layout, string source)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (!Web.Search.WebSearchSource.IsName(source))
        {
            throw new ArgumentException($"'{source}' is no web-search source's name: {Web.Search.WebSearchSource.NameRule}.", nameof(source));
        }

        return Path.Combine(layout.OrchestratorsDirectory, WebIndexesDirectoryName, source);
    }

    /// <summary>Where the orchestrator named <paramref name="name"/> of the repository at <paramref name="layout"/> is kept.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="name">The orchestrator's name, already checked.</param>
    public static OrchestratorLayout Of(HarnessLayout layout, string name)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new OrchestratorLayout(name, Path.Combine(layout.OrchestratorsDirectory, name));
    }

    /// <summary>
    /// When the orchestrator this layout stands for was made, as its record said where a command read it
    /// (<see cref="OrchestratorRecord.CreatedAt"/>, which nothing but its making writes); null where the layout was made of
    /// its name alone. What tells the orchestrator a command began with from another made since under the same name
    /// (<see cref="OrchestrationStore.Gone"/>).
    /// </summary>
    public DateTimeOffset? Made { get; private init; }

    /// <summary>
    /// Whether this layout is a codebase graph's kept beside no orchestrator's record - a side-task's, a mutation check's, a
    /// graph test tree's own - and no orchestrator's (<see cref="RecordLessGraph"/>): there is no record whose standing a
    /// write of its graph could be held to, so it goes through no orchestrator's door. Every other layout is an
    /// orchestrator's, read by its name alone or as its record said (<see cref="Made"/>), and every write of its graph goes
    /// through the door of what is written of one that stands (<see cref="OrchestrationStore.BeginGraphSyncs"/>).
    /// </summary>
    public bool RecordLess { get; private init; }

    /// <summary>
    /// The layout of a codebase graph kept in <paramref name="directory"/> beside no orchestrator's record, named
    /// <paramref name="name"/> (<see cref="RecordLess"/>): the one shape the graph reads, with no orchestrator to stand.
    /// </summary>
    /// <param name="name">The graph's name, as its syncs and reads say it.</param>
    /// <param name="directory">The directory its graph is kept under.</param>
    public static OrchestratorLayout RecordLessGraph(string name, string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return new OrchestratorLayout(name, directory) { RecordLess = true };
    }

    /// <summary>
    /// This layout, as the one of the orchestrator whose record <paramref name="record"/> is (<see cref="Made"/>): made where the
    /// record is read for a command that goes on with it (<see cref="OrchestrationStore.ReadStanding"/>) and where a run's
    /// start writes it.
    /// </summary>
    /// <param name="record">The record there, as it was read or written.</param>
    public OrchestratorLayout ReadAs(OrchestratorRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return this with { Made = record.CreatedAt };
    }

    /// <summary>The orchestrator's own record.</summary>
    public string RecordFile => Path.Combine(Directory, RecordFileName);

    /// <summary>The mark of the orchestrator's deletion begun, beside its record (<see cref="OrchestratorDeletion"/>).</summary>
    public string DeletionMarkFile => Path.Combine(Directory, DeletionMarkFileName);

    /// <summary>The orchestrator's own record, relative to the repository and spelt with forward slashes, as git is asked about it.</summary>
    public string RelativeRecordFile => $"{HarnessLayout.OrchestratorsDirectoryName}/{Name}/{RecordFileName}";

    /// <summary>The directory its agents' scratch and task files are kept in, one directory for each.</summary>
    public string WorkRoot => Path.Combine(Directory, WorkDirectoryName);

    /// <summary>The directory its logs are kept in.</summary>
    public string LogsDirectory => Path.Combine(Directory, LogsDirectoryName);

    /// <summary>The log of what the tool did to <paramref name="subject"/>: the orchestrator, or one of its agents.</summary>
    /// <param name="subject">The orchestrator's name, or an agent's.</param>
    public string LogFile(string subject) => Path.Combine(LogsDirectory, subject + LogExtension);

    /// <summary>Where the Claude transcripts of <paramref name="agent"/> are kept.</summary>
    /// <param name="agent">The agent's name.</param>
    public string TranscriptsDirectory(string agent) => Path.Combine(LogsDirectory, agent);

    /// <summary>Where the orchestrator's own plans are kept; each agent's are beside them (<see cref="AgentPlace.PlansDirectory"/>).</summary>
    public string OwnPlansDirectory => Path.Combine(Directory, PlansDirectoryName, Name);

    /// <summary>The fix plan a question of the run was answered with, by the name its record holds (<see cref="FixPlanNameOf"/>): in the run's own plans.</summary>
    /// <param name="name">The name.</param>
    public string FixPlanFile(string name) => Path.Combine(OwnPlansDirectory, name);

    /// <summary>The name of the file that holds the fix plan the question <paramref name="question"/> was answered with.</summary>
    /// <param name="question">The question's id.</param>
    public static string FixPlanNameOf(string question) => $"fix-{question}.md";

    /// <summary>The directory its agents are kept in.</summary>
    public string AgentsDirectory => Path.Combine(Directory, AgentsDirectoryName);

    /// <summary>
    /// Where the steps of the run are kept that no agent owns - the <c>create-agent</c> that makes one included, which
    /// stays under the run because the agent it makes is not there yet.
    /// </summary>
    public string StepsDirectory => Path.Combine(Directory, StepsDirectoryName);

    /// <summary>What the name of every directory this build keeps a step in begins with: a character no step's name begins with (<see cref="StepDirectoryName"/>).</summary>
    public const string StepDirectoryMark = "_";

    /// <summary>How many lower-case hexadecimal digits of its instance's digest the name of a step's directory holds after its mark (<see cref="StepDirectoryName"/>).</summary>
    public const int StepDirectoryDigits = 32;

    /// <summary>
    /// The name of the directory this build keeps one step instance in, the one owner of the naming: the key itself of an
    /// instance a run this build began names by one (<see cref="Flow.FlowInstanceTree"/>) - <see cref="StepDirectoryMark"/>
    /// and <see cref="StepDirectoryDigits"/> lower-case hexadecimal digits already, made from the key it stands in and its
    /// own mark - and, of one spelt, as in a run an earlier release began, that mark and the first so many digits of the
    /// SHA-256 of its instance id: so a step nested at any depth, in any iteration, item or visit, names a directory of one
    /// length every file system takes. A digest of the id rather than the step's place in the definition: the id is what the run says of an instance - a
    /// resume and a rerun make it again from the definition and the visits alone, so the same instance names the same
    /// directory with nothing stored to look it up by - and a place in the definition names a declaration, which every
    /// iteration, item and visit of it shares. 128 bits tell apart any two steps a run can make; a whole digest would add 32
    /// characters to every path below the step, where a program held to Windows' path length writes. The instance itself is
    /// written inside, in the step's record (<see cref="StepRecordFileName"/>). The mark is no letter, and every name an
    /// earlier release gave a step's directory - its dotted instance id (<see cref="Flow.FlowInstanceId.DirectoryOf"/>) -
    /// begins with a step's name, a lower-case letter: so neither is ever read as the other.
    /// </summary>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    public static string StepDirectoryName(string instance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);

        return Flow.FlowInstanceId.IsKey(instance) ? instance : Flow.FlowInstanceId.KeyOf(instance);
    }

    /// <summary>
    /// Where the directory of <paramref name="instance"/> is among the directories of <paramref name="root"/> that begin with
    /// <paramref name="prefix"/>: the one this build names (<see cref="StepDirectoryName"/>) where it is there; else the one
    /// an earlier release named by the dotted instance id (<see cref="Flow.FlowInstanceId.DirectoryOf"/>) where that is
    /// there, so a run an earlier release began is read, and goes on, where its steps were kept; else the one this build
    /// names, where it makes it. The one reading of a step's place by its instance, which every reader and writer of a
    /// step's records asks.
    /// </summary>
    /// <param name="fileSystem">Tells which directory is there.</param>
    /// <param name="root">The directory the step's is kept in.</param>
    /// <param name="prefix">What the step's directory's name begins with in <paramref name="root"/>; empty for none.</param>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    public static string InstancePlace(IFileSystem fileSystem, string root, string prefix, string instance)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(prefix);

        var named = Path.Combine(root, prefix + StepDirectoryName(instance));

        if (fileSystem.IsDirectoryOrUnlooked(named))
        {
            return named;
        }

        var earlier = Path.Combine(root, prefix + Flow.FlowInstanceId.DirectoryOf(instance));
        return fileSystem.IsDirectoryOrUnlooked(earlier) ? earlier : named;
    }

    /// <summary>
    /// Where one conversation is kept among an agent's: its own directory in <paramref name="sessions"/>, named by
    /// <see cref="SessionDirectoryName"/> - the one owner of how a conversation's id names its directory, so the run that
    /// keeps a conversation and the one that goes on with it find the same directory.
    /// </summary>
    /// <param name="sessions">The agent's sessions directory (<see cref="AgentPlace.SessionsDirectory"/>).</param>
    /// <param name="id">The conversation's id: <see cref="IsSessionId"/>.</param>
    /// <exception cref="ArgumentException">The id is no conversation's id, and would name another directory.</exception>
    public static string SessionDirectoryIn(string sessions, string id)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        return IsSessionId(id)
            ? Path.Combine(sessions, SessionDirectoryName(id))
            : throw new ArgumentException($"'{id}' is no conversation's id: {SessionIdShape}.", nameof(id));
    }

    /// <summary>
    /// The name of the directory a conversation is kept in: its id, where the id is no longer than a SHA-256 digest is
    /// written - every directory an earlier release made is so found where it made it - and otherwise the id's SHA-256
    /// digest, in lower-case hexadecimal. A provider's ids are its own and of any length, and a directory's name is held
    /// to what the file system takes; named by its digest, an id of any length names a directory every file system takes,
    /// one id always the same one.
    /// </summary>
    /// <param name="id">The conversation's id: <see cref="IsSessionId"/>.</param>
    public static string SessionDirectoryName(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return id.Length <= FileContentHash.Length
            ? id
            : FileContentHash.OfText(id);
    }

    /// <summary>What a conversation's id is, as a refusal says it.</summary>
    public const string SessionIdShape = "letters, digits, '-' and '_'";

    /// <summary>
    /// Whether <paramref name="id"/> is a conversation's id - the engine's own, and a handed one alike: at least one
    /// character, each a letter, a digit, <c>-</c> or <c>_</c>, as many as it has. Its directory is named by
    /// <see cref="SessionDirectoryName"/>, so no length of the id is refused for the directory it names.
    /// </summary>
    /// <param name="id">The id.</param>
    public static bool IsSessionId(string? id)
        => id is { Length: > 0 } && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    /// <summary>
    /// Where the sessions the contained children of the step kept at <paramref name="stepDirectory"/> lead, and the groups
    /// its legs' work leads, are recorded while they run: a step of the run's or of an agent's alike.
    /// </summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    public static string ChildrenDirectory(string stepDirectory) => Path.Combine(stepDirectory, ChildrenDirectoryName);

    /// <summary>The record of the session or the group <paramref name="session"/>, which a child of the step at <paramref name="stepDirectory"/> leads.</summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    /// <param name="session">The id of the session or the group: its leader's process id.</param>
    public static string ChildFile(string stepDirectory, int session)
        => Path.Combine(ChildrenDirectory(stepDirectory), session.ToString(System.Globalization.CultureInfo.InvariantCulture) + ChildExtension);

    /// <summary>A keeping of evidence named <paramref name="name"/>, relative to its agent's directory, as records and listings name it.</summary>
    /// <param name="name">The keeping's own name: the moment it was made.</param>
    public static string KeptEvidence(string name) => $"{EvidenceDirectoryName}/{name}";

    /// <summary>
    /// Where every temporary directory of the run's launches is kept (<see cref="HarnessLayout.OrchestratorTempDirectoryName"/>):
    /// one directory for each launch - its children's temporary directory, and Claude Code's own process's beside it -
    /// made with the launch and held for the run's life, so everything the run's children leave as temp is put away with
    /// the run and taken away only with its directory. The one owner of the shape: a launch names its own directory
    /// under it, and never spells the run's temp for itself.
    /// </summary>
    public string TempDirectory => Path.Combine(Directory, Repository.HarnessLayout.OrchestratorTempDirectoryName);

    /// <summary>
    /// The name of the copy the main tree's red tests are run again in without one work item's changes, in the run's temp
    /// (<see cref="RerunCopy"/>); an agent's is this name, a dash and the agent's, so no agent's name makes one the other's.
    /// </summary>
    public const string RerunCopyName = "rerun";

    /// <summary>
    /// Where the copy of the tree of <paramref name="agent"/> - or of the main tree, for none - is kept that its red tests are
    /// run again in without one work item's changes (<see cref="Flow.RerunTree"/>): in the run's temp, beside the copies a
    /// sweep makes, kept warm while the agent lives and taken away by its deletion, and with the run's.
    /// </summary>
    /// <param name="agent">The agent whose tree it is a copy of; null for the main tree.</param>
    public string RerunCopy(string? agent) => Path.Combine(TempDirectory, agent is null ? RerunCopyName : $"{RerunCopyName}-{agent}");

    /// <summary>The name of the copy the run's advisor reads (<see cref="AdvisorCopy"/>), in the run's temp.</summary>
    public const string AdvisorCopyName = "advisor";

    /// <summary>
    /// Where a copy of the main tree's HEAD stands that the run's advisor reads for a step that works in no agent's tree
    /// (<see cref="Flow.AdvisorCopies"/>): the first kept for the run, another there only while an asking reads it.
    /// </summary>
    /// <param name="number">Which one, from 1.</param>
    public string AdvisorCopy(int number) => Path.Combine(TempDirectory, number == 1 ? AdvisorCopyName : $"{AdvisorCopyName}-{number}");

    /// <summary>The name of the worktree an advisor tests in (<see cref="AdvisorTests"/>), in the run's temp.</summary>
    public const string AdvisorTestsName = "advisor-tests";

    /// <summary>Where an advisor's worktree to run tests in stands (<see cref="Flow.AdvisorTests"/>), there while it asks: one for each that asks at once.</summary>
    /// <param name="number">Which one, from 1.</param>
    public string AdvisorTests(int number) => Path.Combine(TempDirectory, number == 1 ? AdvisorTestsName : $"{AdvisorTestsName}-{number}");

    /// <summary>How many advisors ask at once at the most, as far as the length of their copies' names goes; one past it is held to the same limit as its copy is made.</summary>
    internal const int AskingAtOnce = 9;

    /// <summary>
    /// The longest path of each kind of copy the run's advisors are made, each a repository of its own that borrows the main checkout's objects as an agent's tree does:
    /// what a run's start asks how deep it will work (<see cref="Flow.FlowRunPaths"/>), beside <see cref="RerunCopy"/> and <see cref="SweepCopy"/>.
    /// </summary>
    public IReadOnlyList<string> LongestAdvisorCopies => [AdvisorCopy(AskingAtOnce), AdvisorTests(AskingAtOnce)];

    /// <summary>The copy of a commit the sweep of <paramref name="instance"/> works in, by the name this build gives it: one length whichever instance it is.</summary>
    /// <param name="instance">The step instance's id, or any text where only the length is asked.</param>
    public string SweepCopy(string instance) => Path.Combine(TempDirectory, Flow.SweepStepRunner.CopyPrefix + StepDirectoryName(instance));

    /// <summary>Where a launch of the run at <paramref name="runDirectory"/> keeps its temporary directory: the name the
    /// launch is known by, in the run's temp.</summary>
    /// <param name="runDirectory">The run's own directory.</param>
    /// <param name="name">The name the launch's directory is known by in the run's temp.</param>
    public static string LaunchTemp(string runDirectory, string name)
        => Path.Combine(Path.Combine(runDirectory, Repository.HarnessLayout.OrchestratorTempDirectoryName), name);

    /// <summary>
    /// Where the run's artifacts are kept (<see cref="HarnessLayout.OrchestratorArtifactsDirectoryName"/>), for the run's
    /// life: made with the run, read and copied wherever they are asked for while it runs, and taken away with the run's
    /// directory - which is the whole of the mechanism, for what a run keeps as artifacts is in its directory until it goes.
    /// </summary>
    public string ArtifactsDirectory => Path.Combine(Directory, Repository.HarnessLayout.OrchestratorArtifactsDirectoryName);

    /// <summary>
    /// Where the run keeps each commit's .harness-config its agents' leg tools read (<see cref="Repository.CommittedHarness.DirectoryName"/>):
    /// one copy for each address of it - a digest of what it holds and of the build of the tool that writes it
    /// (<see cref="Repository.CommittedHarness.AddressOf"/>) - written once by the first call whose commit holds it and read
    /// by every call after it, never rewritten
    /// (<see cref="Repository.CommittedHarness.MaterializeAsync"/>) - kept for the run's life, and
    /// taken away with the run's directory.
    /// </summary>
    public string CommittedDirectory => Path.Combine(Directory, Repository.CommittedHarness.DirectoryName);

    /// <summary>The name of the directory a run's listings of its legs' tests are kept in.</summary>
    public const string ListedDirectoryName = "listed";

    /// <summary>
    /// Where the run keeps each listing of a leg's tests an agent's <c>list_tests</c> made, one file for each leg and each
    /// state of a tree it was made of (<see cref="Flow.ListedOnce"/>), by which the next such call is answered with
    /// nothing built - kept for the run's life, and taken away with the run's directory.
    /// </summary>
    public string ListedDirectory => Path.Combine(Directory, ListedDirectoryName);

    /// <summary>
    /// Where the run keeps the files its own inputs of the kind <c>file</c> were given (<see cref="HarnessLayout.OrchestratorInputsDirectoryName"/>):
    /// made with the run, each file copied there as the run starts and kept for its life, and taken away with the run's
    /// directory. The one owner of the shape: what a step reads for such an input is the copy's path here
    /// (<see cref="InputCopy"/>), and every agent of the run reads this directory (<see cref="InputsDirectoryOf"/>).
    /// </summary>
    public string InputsDirectory => InputsDirectoryOf(Directory);

    /// <summary>Where the run at <paramref name="runDirectory"/> keeps the files its own inputs of the kind <c>file</c> were given (<see cref="InputsDirectory"/>).</summary>
    /// <param name="runDirectory">The run's own directory.</param>
    public static string InputsDirectoryOf(string runDirectory)
        => Path.Combine(runDirectory, Repository.HarnessLayout.OrchestratorInputsDirectoryName);

    /// <summary>
    /// The copy the run keeps of the file its input <paramref name="input"/> was given as <paramref name="given"/>:
    /// <c>inputs/&lt;input&gt;/&lt;the file's own name&gt;</c>, a directory an input, so a step reads it by the name the person
    /// gave it.
    /// </summary>
    /// <param name="input">
    /// The input's name: a word of letters, digits and dashes, as every declared name is, and apart from every other input's
    /// in more than case, as the definition's check holds it - so two inputs never share one directory on a file system
    /// that folds case.
    /// </param>
    /// <param name="given">The path the input was given, relative to the repository's root.</param>
    public string InputCopy(string input, string given)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(given);

        return Path.Combine(InputsDirectory, input, Path.GetFileName(Path.TrimEndingDirectorySeparator(given)));
    }

    /// <summary>
    /// The run's facts - how it stands, what it spent, what is asked of its engine - and how far its step log goes
    /// (<see cref="StepsFile"/>): written after the log's line and before every other record of a change - the run's status,
    /// its issues and the event - so what it names is the run's, and what it does not is not.
    /// </summary>
    public string FlowFile => Path.Combine(Directory, FlowFileName);

    /// <summary>The run's inputs and its steps, a line for each change of them, written after the changed step's own files and before the facts that name the line (<see cref="FlowFile"/>).</summary>
    public string StepsFile => Path.Combine(Directory, StepsFileName);

    /// <summary>The run's status, for a person and a client to read: the run's own status, times and progress, and what it waits on.</summary>
    public string WorkflowStatusFile => Path.Combine(Directory, WorkflowStatusFileName);

    /// <summary>The run's plan, for a person and a client to read: every step of the definition with its status, times and instances counted, a line for each pass that turned it.</summary>
    public string WorkflowPlanFile => Path.Combine(Directory, WorkflowPlanFileName);

    /// <summary>The issues the run found and left: each proven, with a title and a description.</summary>
    public string PreExistingIssuesFile => Path.Combine(Directory, PreExistingIssuesFileName);

    /// <summary>The keys the providers refused in the run, by name: what a step that starts passes over (<see cref="Flow.FlowRefusedKeys"/>).</summary>
    public string RefusedKeysFile => Path.Combine(Directory, RefusedKeysFileName);

    /// <summary>The issues the run owes its next round, with their size: what <c>run.nextRound</c> reads.</summary>
    public string NextRoundFile => Path.Combine(Directory, NextRoundFileName);

    /// <summary>The test units each test step that keeps them ran, under the key it names: what <c>run.affectedTests</c> reads.</summary>
    public string AffectedTestsFile => Path.Combine(Directory, AffectedTestsFileName);

    /// <summary>The orchestrator entry as it ran, frozen: what a resume runs, never the file the command read.</summary>
    public string DefinitionFile => Path.Combine(Directory, DefinitionFileName);

    /// <summary>What the run's end freed of what nothing uses any more, and what it left (<see cref="Space.LeftoversTaken"/>); there once an end of it looked.</summary>
    public string FreedFile => Path.Combine(Directory, FreedFileName);

    /// <summary>What the deletion of each agent of the run freed, a file for each (<see cref="Space.AgentsFreed"/>).</summary>
    public string FreedDirectory => Path.Combine(Directory, FreedDirectoryName);

    /// <summary>The run's events, append-only, one JSON object to a line.</summary>
    public string EventsFile => Path.Combine(Directory, EventsFileName);

    /// <summary>What each turn of the run's attempts under way spent, append-only, one to a line (<see cref="Flow.FlowSpendLog"/>).</summary>
    public string SpendFile => Path.Combine(Directory, SpendFileName);

    /// <summary>Every question the run raised and every answer it was given, the open ones among them: the one owner of what a question said.</summary>
    public string QuestionsFile => Path.Combine(Directory, QuestionsFileName);

    /// <summary>Every plan update the run has taken, with what raised it and where it stands: the one owner of what an update is.</summary>
    public string UpdatesFile => Path.Combine(Directory, UpdatesFileName);

    /// <summary>Every note sent to the agent at work on a work item, by another item's agent or a person (<see cref="Flow.FlowNote"/>).</summary>
    public string NotesFile => Path.Combine(Directory, NotesFileName);

    /// <summary>
    /// The run's write-ahead ledger of its folds: each path a fold means to write, the digest it held before and the one
    /// the fold left; and of each commit a commit step staged of them, and what became of it.
    /// </summary>
    public string FoldsFile => Path.Combine(Directory, FoldsFileName);

    /// <summary>What the run found out of the projects that declare no <c>buildOutputs</c> (<see cref="Flow.BuildOutputsRecord"/>); not there where every one it built declares them.</summary>
    public string BuildOutputsFile => Path.Combine(Directory, BuildOutputsFileName);

    /// <summary>What the run is writing into config.json (<see cref="Flow.ConfigWrite"/>); not there where nothing it wrote is unsettled.</summary>
    public string ConfigWriteFile => Path.Combine(Directory, ConfigWriteFileName);

    /// <summary>
    /// What the entry <paramref name="id"/> of the run's ledger of its folds took of its agent's own change, written before
    /// the ledger names it and kept for the run's life: no later tree can tell it.
    /// </summary>
    /// <param name="id">The entry's id: a fold's, or a move's.</param>
    public string OwnChangesFile(string id) => Path.Combine(Directory, OwnChangesDirectoryName, id + ".json");

    /// <summary>
    /// What the write of the fold <paramref name="id"/> wrote down of itself as it went, beside what it took: a line for
    /// each path it wrote, one before each merge it makes and each registry its rows change, and one more before it records what both trees hold as shared.
    /// </summary>
    /// <param name="id">The fold's id.</param>
    public string FoldWritesFile(string id) => Path.Combine(Directory, OwnChangesDirectoryName, id + ".jsonl");

    /// <summary>
    /// The bytes of the side of an agent's own change <paramref name="digest"/> names, kept for the run's life: written
    /// before any record names it, once whatever names it, and never again while it holds them.
    /// </summary>
    /// <param name="digest">Their SHA-256.</param>
    public string OwnContentFile(string digest) => Path.Combine(Directory, OwnChangesDirectoryName, OwnContentsDirectoryName, digest);

    /// <summary>The run's codebase graph: derived from the tree, so removed with the run and kept by nothing else.</summary>
    public string GraphDirectory => Path.Combine(Directory, GraphDirectoryName);

    /// <summary>
    /// The remote workflows the run began with, every file of each as the check that let it start read and hashed it, kept
    /// in the workflow cache's own shape beside its frozen definition: what its steps read a remote workflow's files from
    /// as they run, and what no pruning of the user's cache reaches. Removed with the run.
    /// </summary>
    public string RemoteWorkflowsDirectory => Path.Combine(Directory, RemoteWorkflowsDirectoryName);

    /// <summary>The base's manifest's record: every file the graph keeps, with its blob, its state and its extract's name, as its last whole writing left it.</summary>
    public string GraphManifestFile => Path.Combine(GraphDirectory, GraphManifestFileName);

    /// <summary>The base's manifest's journal: what each sync by paths and each check changed of the manifest after its record.</summary>
    public string GraphJournalFile => Path.Combine(GraphDirectory, GraphJournalFileName);

    /// <summary>What an earlier release kept the base's link result in (<see cref="GraphSymbolsFileName"/>).</summary>
    public string GraphSymbolsFile => Path.Combine(GraphDirectory, GraphSymbolsFileName);

    /// <summary>What an earlier release kept that link result's journal in (<see cref="GraphSymbolsJournalFileName"/>).</summary>
    public string GraphSymbolsJournalFile => Path.Combine(GraphDirectory, GraphSymbolsJournalFileName);

    /// <summary>The run's repository map of the steps no read rule narrows, made once and read as it is by every one after.</summary>
    public string GraphMapFile => GraphMapFileOf(reads: null);

    /// <summary>
    /// The run's repository map of the steps whose read rules <paramref name="reads"/> names - their digest - made once
    /// and read as it is by every step of those rules: <see cref="GraphMapFileName"/> where it names none.
    /// </summary>
    /// <param name="reads">The digest of the steps' read rules; null for steps no read rule narrows.</param>
    public string GraphMapFileOf(string? reads) => Path.Combine(GraphDirectory, reads is null ? GraphMapFileName : $"map-{reads}.md");

    /// <summary>The name of the file the pages after the first of the run's repository map are kept in, of the steps no read rule narrows.</summary>
    public const string GraphMapPagesFileName = "map.pages.jsonl";

    /// <summary>
    /// The one file the pages after the first of the run's repository map of the steps whose read rules
    /// <paramref name="reads"/> names are kept in, beside the first (<see cref="GraphMapFileOf"/>) and written before it:
    /// where each page's line begins, then a page a line, each a JSON string, page 2 the first (<see cref="OrchestrationStore.MapPage"/>).
    /// </summary>
    /// <param name="reads">The digest of the steps' read rules; null for steps no read rule narrows.</param>
    public string GraphMapPagesFileOf(string? reads) => Path.Combine(GraphDirectory, reads is null ? GraphMapPagesFileName : $"map-{reads}.pages.jsonl");

    /// <summary>What the map of the steps whose read rules <paramref name="reads"/> names was made from, kept beside it.</summary>
    /// <param name="reads">The digest of the steps' read rules; null for steps no read rule narrows.</param>
    public string GraphMapMetaFileOf(string? reads) => Path.Combine(GraphDirectory, reads is null ? GraphMapMetaFileName : $"map-{reads}.json");

    /// <summary>Where what an ask of the graph looks its answer up in is kept, with its record (<see cref="GraphLookupsFile"/>).</summary>
    public string GraphLookupsDirectory => Path.Combine(GraphDirectory, GraphLookupsDirectoryName);

    /// <summary>The record of the lookups of the graph of the manifest of <paramref name="digest"/> (<see cref="Codebase.GraphLookupsRecord"/>), which names the files beside it that hold them.</summary>
    /// <param name="digest">The manifest's digest.</param>
    public string GraphLookupsFile(string digest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);
        return Path.Combine(GraphLookupsDirectory, digest + ".json");
    }

    /// <summary>Where every file's extract is kept, once, each named by <see cref="DssHarness.Core.Codebase.CodeGraphIds.ExtractName"/>.</summary>
    public string GraphExtractsDirectory => Path.Combine(GraphDirectory, GraphExtractsDirectoryName);

    /// <summary>
    /// Where each extract a read of the graph found not to read, and could not take out, is marked by its name
    /// (<see cref="GraphExtractUnreadFile"/>): what the graph's next sync that weighs its file makes again, never taking the
    /// file there for one present.
    /// </summary>
    public string GraphExtractsUnreadDirectory => Path.Combine(GraphDirectory, GraphExtractsUnreadDirectoryName);

    /// <summary>The mark of the extract named <paramref name="name"/>, found not to read and not taken out (<see cref="GraphExtractsUnreadDirectory"/>).</summary>
    /// <param name="name">The extract's name (<see cref="DssHarness.Core.Codebase.CodeGraphIds.ExtractName"/>).</param>
    public string GraphExtractUnreadFile(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Path.Combine(GraphExtractsUnreadDirectory, name.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Where each process with a sync or a read of the run's graph under way is named, by a file of its own whose lock it holds
    /// while they run: what a sweep of the extracts no record names spares the ones a sync wrote before its record names them,
    /// and the ones a read's records name, by (<see cref="OrchestrationStore.BeginGraphSyncs"/>).
    /// </summary>
    public string GraphSyncsDirectory => Path.Combine(GraphDirectory, GraphSyncsDirectoryName);

    /// <summary>One line for each sync of the graph: when, which view, why, and what it listed, read and reused.</summary>
    public string GraphSyncFile => Path.Combine(GraphDirectory, GraphSyncFileName);

    /// <summary>
    /// Where what the resolvers ask of the projects of the tree of <paramref name="view"/> is kept - each project's record, what
    /// its build's generators wrote - apart from every other tree's, whose paths are their own.
    /// </summary>
    /// <param name="view">The base's view name, or the agent's whose worktree it is.</param>
    public string GraphResolvedDirectory(string view)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        return Path.Combine(GraphDirectory, GraphResolvedDirectoryName, view);
    }

    /// <summary>Where each agent's view of the graph is kept: what its worktree holds that the base does not.</summary>
    public string GraphViewsDirectory => Path.Combine(GraphDirectory, GraphViewsDirectoryName);

    /// <summary>The index of the views' record: which writing of each agent's view it took on, which extract the view names at each path and what a record about to be written names beside, as its last whole writing left it.</summary>
    public string GraphViewsIndexFile => Path.Combine(GraphDirectory, GraphViewsIndexFileName);

    /// <summary>The index of the views' journal: what each view written or taken out changed of it after its record.</summary>
    public string GraphViewsIndexJournalFile => Path.Combine(GraphDirectory, GraphViewsIndexJournalFileName);

    /// <summary>The view of the graph of the agent <paramref name="agent"/>'s worktree.</summary>
    /// <param name="agent">The agent's name.</param>
    public string GraphViewFile(string agent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        return Path.Combine(GraphViewsDirectory, agent + GraphViewExtension);
    }

    /// <summary>The extract named <paramref name="name"/> (<see cref="DssHarness.Core.Codebase.CodeGraphIds.ExtractName"/>).</summary>
    /// <param name="name">Its name, under the extracts directory.</param>
    public string GraphExtractFile(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Path.Combine(GraphExtractsDirectory, name.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>What another process asked of the running engine: a safe pause, or a stop. Read by the engine at its poll, and taken.</summary>
    public string StopFile => Path.Combine(Directory, StopFileName);

    /// <summary>What a person gave from another terminal while the engine runs, read as <see cref="StopFile"/> is, and emptied of each thing once the engine has written it where it belongs.</summary>
    public string InboxFile => Path.Combine(Directory, InboxFileName);

    /// <summary>The run's report, written at the end of every session, however it ended.</summary>
    public string ReportFile => Path.Combine(Directory, ReportFileName);

    /// <summary>The run's report as one JSON document, beside its markdown.</summary>
    public string ReportJsonFile => Path.Combine(Directory, ReportJsonFileName);

    /// <summary>
    /// Where the calls of <c>ask-orchestrator</c> and <c>ask-orchestrator-status</c> are kept, one directory each - the
    /// facts it answered from, as a person reads them, the files of its reporter's attempt, and <c>ask.json</c>. The engine
    /// never reads them.
    /// </summary>
    public string AsksDirectory => Path.Combine(Directory, AsksDirectoryName);

    /// <summary>Where the run's analyses are kept, one directory a call, beside the reports they read. The engine never reads it.</summary>
    public string AnalysisDirectory => Path.Combine(Directory, AnalysisDirectoryName);

    /// <summary>
    /// The run's live owner: its process stamp, beside the run's directory. A live owner refuses a session; a dead one
    /// is reclaimed and said.
    /// </summary>
    public string OwnerFile => Path.Combine(Path.GetDirectoryName(Directory) ?? Directory, Name + OwnerFileName);

    /// <summary>
    /// Where one step instance's own directory is - the one owner of where a step is kept: inside the agent it names
    /// with <c>in</c> or <c>of</c>, a reason step's too, and under the run for every step that names none - under the name
    /// this build gives it (<see cref="StepDirectoryName"/>), or the dotted one an earlier release gave it where that
    /// release made it (<see cref="InstancePlace"/>). Every reader and writer of a step's records asks it here.
    /// </summary>
    /// <param name="fileSystem">Tells which directory is there.</param>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    /// <param name="agent">The agent the step names; null where it names none.</param>
    /// <exception cref="HarnessException">
    /// A link stands on the way to the agent's place, or what stands there could not be told (<see cref="AgentPlaceAt"/>).
    /// </exception>
    public string InstanceDirectory(IFileSystem fileSystem, string instance, string? agent)
    {
        if (agent is null)
        {
            return InstancePlace(fileSystem, StepsDirectory, string.Empty, instance);
        }

        return InstancePlace(fileSystem, AgentPlaceAt(fileSystem, agent).StepsDirectory, string.Empty, instance);
    }

    /// <summary>
    /// Where one step instance is kept, as a reader that only names or lists it says it - a listing of a run's steps, its
    /// report's proofs and handoffs, the keys of its status - and as the end of a session over a done run, which puts away the
    /// pages its steps kept, asks it: its own directory (<see cref="InstanceDirectory"/>) where no link stands on the way to
    /// its agent's place; where one does, no directory and that link's refusal as why (<see cref="AgentPlace.ThroughALink"/>),
    /// its end told or not, nothing looked at through it - so the step is named as behind the link and the answer stands.
    /// Every reader that opens a step's records, and every other worker, keeps the refusal (<see cref="InstanceDirectory"/>).
    /// </summary>
    /// <param name="fileSystem">Tells which directory is there.</param>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    /// <param name="agent">The agent the step names; null where it names none.</param>
    /// <exception cref="HarnessException">What stands at the agent's place could not be told (<see cref="AgentPlaceAt"/>).</exception>
    public StepNamed InstanceNamed(IFileSystem fileSystem, string instance, string? agent)
    {
        if (agent is null)
        {
            return new(InstancePlace(fileSystem, StepsDirectory, string.Empty, instance), null);
        }

        var (place, behind) = AgentPlace.AtOrBehind(this, fileSystem, agent);

        return place is not null
            ? new(InstancePlace(fileSystem, place.StepsDirectory, string.Empty, instance), null)
            : new(null, behind!.Message);
    }

    /// <summary>
    /// Each place the run keeps steps in - under the run (<see cref="StepsDirectory"/>), then inside each agent of it in name
    /// order (<see cref="AgentPlace.StepsDirectory"/>), as the one listing of its agents gives them (<see cref="AgentPlacesIn"/>), so
    /// nothing a link there leads to is read or swept - with the agent it is inside, null for the run's own: the one listing
    /// every reader of all the steps a run keeps goes through, with the directories each holds (<see cref="StepDirectoriesIn"/>).
    /// A place is named whether or not it is there.
    /// </summary>
    /// <param name="fileSystem">Lists the run's agents, once the run's own place is gone through.</param>
    public IEnumerable<(string? Agent, string Root)> StepRoots(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return Listed();

        IEnumerable<(string? Agent, string Root)> Listed()
        {
            yield return (null, StepsDirectory);

            foreach (var agent in AgentPlacesIn(fileSystem).Agents)
            {
                yield return (agent.Name, agent.StepsDirectory);
            }
        }
    }

    /// <summary>
    /// The run's agents' places, each entry of the agents' directory asked at its name as one agent's place is
    /// (<see cref="AgentPlace"/>, the one owner of the ask): the place of each agent, in name order, and the link that stands at
    /// the agents' directory, or each that stands at an agent's in it, wherever it leads, to nothing too, on every system. A link there is no agent - another
    /// orchestrator's agent among what it leads to - so nothing it leads to is listed, read, counted or swept, and a deletion
    /// of the run takes it as itself. The one listing of a run's agents every reader of them all goes through
    /// (<see cref="OrchestrationStore.Agents"/>, <see cref="StepRoots"/>, the removal of <c>delete-orchestrator</c>, the
    /// naming of a new agent of a run); a reader of one agent by its name asks <see cref="AgentPlaceAt"/>. None where the
    /// agents' directory is not there; one that could not be looked at is listed, and raises what kept it
    /// (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>), as a look at a name that fails raises it.
    /// </summary>
    /// <param name="fileSystem">Looks at each name and lists the agents' directory.</param>
    /// <exception cref="IOException">A name could not be looked at, or the directory listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look, or list.</exception>
    public AgentPlaces AgentPlacesIn(IFileSystem fileSystem) => AgentPlace.AllIn(this, fileSystem);

    /// <summary>
    /// The place of <paramref name="agent"/> of this run, asked at its names (<see cref="LookedFiles.KindAtName"/>): the agents'
    /// directory first, then the agent's own in it. A link at either is no agent's place, wherever it leads, to nothing too -
    /// another orchestrator's agent among what it leads to - so nothing of the agent is read, written, made or run through it:
    /// refused, naming the link and where it leads, nothing touched. Every path of one agent's own is a member of the place
    /// this gives (<see cref="AgentPlace"/>), and of nothing else, so every reader and writer of one agent by its name asks
    /// it - its record, seed, shared bytes, rows, applied rows and closure ledger (<see cref="OrchestrationStore"/>), its steps'
    /// directories (<see cref="InstanceDirectory"/>), its conversations, evidence, work and plans, the naming of a new one -
    /// as the listing of them all asks it of each entry (<see cref="AgentPlacesIn"/>), so a link there has one answer everywhere.
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <param name="agent">The agent's name.</param>
    /// <returns>The agent's place, and what stands at it, no link: nothing, a directory or a file (<see cref="AgentPlace.Kind"/>).</returns>
    /// <exception cref="HarnessException">
    /// A link stands at the agents' directory or at the agent's (<see cref="HarnessExit.Refused"/>), the place carried where the
    /// link's end cannot be told past one (<see cref="HarnessException.Untold"/>); or what stands at one could not be told, in
    /// that failure's code (<see cref="KnownCauses.UnplacedInOtherWords"/>).
    /// </exception>
    public AgentPlace AgentPlaceAt(IFileSystem fileSystem, string agent) => AgentPlace.At(this, fileSystem, agent);

    /// <summary>
    /// Refuses the work of the whole run where a link stands at the agents' directory or at an agent's in it
    /// (<see cref="AgentPlacesIn"/>), as one agent's place refuses it (<see cref="AgentPlaceAt"/>): for a reader of every
    /// agent's records by the run's own listing that would otherwise pass over the link's - a resume, which would take up
    /// again a step whose record is behind it, as never run.
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <exception cref="HarnessException">A link stands there (<see cref="HarnessExit.Refused"/>), its end told or not (<see cref="AgentPlace.ThroughALink"/>).</exception>
    /// <exception cref="IOException">A name could not be looked at, or the directory listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look, or list.</exception>
    public void RefuseAnAgentLink(IFileSystem fileSystem)
    {
        if (AgentPlacesIn(fileSystem).AllLinks is [var link, ..])
        {
            throw AgentPlace.ThroughALink(this, fileSystem, link);
        }
    }

    /// <summary>
    /// The directory of each step kept at <paramref name="root"/>, in name order; none where it is not there. Which instance
    /// one is of is its record's to say (<see cref="StepRecordFileName"/>), never its name's: the name this build gives it, or
    /// the dotted one an earlier release did (<see cref="InstancePlace"/>).
    /// </summary>
    /// <param name="fileSystem">Lists them.</param>
    /// <param name="root">A place the run keeps steps in (<see cref="StepRoots"/>).</param>
    public static IReadOnlyList<string> StepDirectoriesIn(IFileSystem fileSystem, string root)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return fileSystem.IsDirectoryOrUnlooked(root) ? [.. fileSystem.EnumerateDirectories(root).Order(StringComparer.Ordinal)] : [];
    }

    /// <summary>
    /// The folder, in a step's own directory, of what the engine hands the step's agent to read: the skills its prompt
    /// names and the copies its continuation record names. The tool alone writes it, in the launch's own directory, which
    /// no command of the agent's writes, so nothing a command planted there leads a write of the tool's elsewhere; the
    /// agent reads it as a root of its own.
    /// </summary>
    public const string HandedDirectoryName = "handed";

    /// <summary>Where a step's agent is handed what it reads (<see cref="HandedDirectoryName"/>), in the step's own directory.</summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    public static string HandedDirectory(string stepDirectory) => Path.Combine(stepDirectory, HandedDirectoryName);

    /// <summary>Where a step of targets kept at <paramref name="stepDirectory"/> keeps what it did to <paramref name="agent"/>.</summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    /// <param name="agent">The target's name.</param>
    public static string TargetDirectory(string stepDirectory, string agent) => Path.Combine(stepDirectory, StepTargetsDirectoryName, agent);

    /// <summary>The message a <c>commit</c> step commits with, in its own directory (<see cref="InstanceDirectory(IFileSystem, string, string?)"/>): a commit step names no agent.</summary>
    /// <param name="fileSystem">Tells which directory is the step's.</param>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    public string InstanceCommitMessageFile(IFileSystem fileSystem, string instance) => Path.Combine(InstanceDirectory(fileSystem, instance, null), StepCommitMessageFileName);

    /// <summary>The body a <c>pull-request</c> step opens its pull request with, in its own directory (<see cref="InstanceDirectory(IFileSystem, string, string?)"/>): the step names no agent.</summary>
    /// <param name="fileSystem">Tells which directory is the step's.</param>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    public string InstancePullRequestBodyFile(IFileSystem fileSystem, string instance) => Path.Combine(InstanceDirectory(fileSystem, instance, null), StepPullRequestBodyFileName);

    /// <summary>The handoff of one step instance, in its own directory (<see cref="InstanceDirectory(IFileSystem, string, string?)"/>).</summary>
    /// <param name="fileSystem">Tells which directory is the step's.</param>
    /// <param name="instance">The step instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="Flow.FlowInstanceTree"/>).</param>
    /// <param name="agent">The agent the step names; null where it names none.</param>
    public string InstanceHandoffFile(IFileSystem fileSystem, string instance, string? agent) => Path.Combine(InstanceDirectory(fileSystem, instance, agent), HandoffFileName);

    /// <summary>
    /// The places of a run's own directory, and of each agent's in it, whose writers keep bytes as they came - copied in,
    /// or written by an agent, its tools or a provider - never through the mask a session keeps the run's records
    /// through: each agent's Claude transcripts, its scratch and task files, the plans, the files the run's file inputs
    /// were given, the run's artifacts, the remote workflows' files as they were fetched, and both sides of each file an
    /// agent changed itself; and of each agent the bytes of each file it was handed from the main tree, the anchor rows it
    /// files, what its worktree's evidence roots held, and its conversations with an API client, whose messages are the
    /// provider's own bytes; and every record a run input's value or a person's words may stand in as they were given
    /// (<see cref="RecordsOfWords"/>): an input's in every release, for the run needs it, and the words in what an earlier one
    /// wrote. The one owner of the set, beside the places it is of
    /// (<see cref="AttemptPlacesKeptAsTheyCame"/> for the places of an attempt's directory).
    /// </summary>
    public static IReadOnlyList<RunPlace> RunPlacesKeptAsTheyCame { get; } =
    [
        new(LogsDirectoryName, $"each agent's Claude transcripts, copied as they are, and what each command answered, {WordsWithin}"),
        new(WorkDirectoryName, "each agent's scratch and task files"),
        new(PlansDirectoryName, "the plans, the orchestrator's and each agent's"),
        new(HarnessLayout.OrchestratorInputsDirectoryName, "the files the run's file inputs were given, copied"),
        new(HarnessLayout.OrchestratorArtifactsDirectoryName, "the run's artifacts"),
        new(Repository.CommittedHarness.DirectoryName, "each commit's .harness-config the run's leg tools read, as git held it"),
        new(RemoteWorkflowsDirectoryName, "the remote workflows' files, as they were fetched"),
        new($"{OwnChangesDirectoryName}/{OwnContentsDirectoryName}", "both sides of each file an agent changed itself, as its trees held them"),
        new($"{AgentsDirectoryName}/*/{SharedDirectoryName}", "the bytes of each file an agent was handed from the main tree"),
        new($"{AgentsDirectoryName}/*/{RowsDirectoryName}", "the anchor rows an agent files"),
        new($"{AgentsDirectoryName}/*/{EvidenceDirectoryName}", "what an agent's worktree's evidence roots held, copied"),
        new($"{AgentsDirectoryName}/*/{SessionsDirectoryName}", "an agent's conversations with an API client, the provider's messages as they came"),
        new(ChildrenDirectoryName, $"what each step ran, {WordsWithin}"),
        .. RecordsOfWords.Select(record => new RunPlace(record.Name, $"{record.Holds}, {WordsWithin}", IsFile: true)),
    ];

    /// <summary>What a place may hold as it was given, as a sentence says it.</summary>
    private const string WordsWithin = "an input's value or a person's words in it as they were given";

    /// <summary>The records of a run, by name, that an input's value or a person's words may stand in as they were given, each a log and the document a release up to 0.7.2 kept it in alike: such a run is refused, and what its directory holds is still kept from a zip no mask was made for.</summary>
    private static IEnumerable<(string Name, string Holds)> RecordsOfWords
        => new (string Name, string Holds)[]
        {
            (FlowFileName, "the run's state"),
            (StepsFileName, "every step"),
            (EventsFileName, "what happened"),
            (WorkflowStatusFileName, "how the workflow stands"),
            (WorkflowPlanFileName, "the plan"),
            (QuestionsFileName, "the questions"),
            (UpdatesFileName, "the updates"),
            (NotesFileName, "the notes"),
            (InboxFileName, "what was handed to the engine"),
            (PreExistingIssuesFileName, "the older issues"),
            (ReportFileName, "the report"),
            (ReportJsonFileName, "the report"),
        }.SelectMany(record => record.Name.EndsWith(".jsonl", StringComparison.Ordinal) && OlderFileOf(record.Name) is { } older
            ? new[] { record, (older, record.Holds) }
            : [record]);

    /// <summary>
    /// The directories of a run that each hold one attempt of an agent's or of the engine's work: every step's own
    /// directory - the run's, and each agent's - each advice of an asking step, and each call of <c>ask-orchestrator</c>
    /// and of <c>analyze-orchestrator-report</c>, each named below the run's directory, a <c>*</c> standing for any one
    /// name. What each holds as it came is <see cref="AttemptPlacesKeptAsTheyCame"/>.
    /// </summary>
    public static IReadOnlyList<string> AttemptDirectories { get; } =
    [
        $"{StepsDirectoryName}/*",
        $"{AgentsDirectoryName}/*/{StepsDirectoryName}/*",
        $"{StepsDirectoryName}/*/{Flow.AdvisorRunner.AdviceDirectoryName}/*",
        $"{AgentsDirectoryName}/*/{StepsDirectoryName}/*/{Flow.AdvisorRunner.AdviceDirectoryName}/*",
        $"{AsksDirectoryName}/*",
        $"{AnalysisDirectoryName}/*",
    ];

    /// <summary>
    /// The places of an attempt's directory (<see cref="AttemptDirectories"/>) whose writers keep bytes as they came: each
    /// red leg's phase log and each red CI job's log, copied - masked, where at all, by the runner's values alone, never by
    /// the session's - with, of each red check, its digest and what its entry hands a step its policy keeps from the log; each red
    /// leg's log a leg tool's call kept; what the attempt's agent was handed to read, its skills
    /// and the copies its continuation record names, red legs' logs among them; a side agent's work directory and its
    /// conversations with an API client; the continuation record itself, which quotes red legs' lines as they came; and each
    /// record an input's value or a person's words may stand in as they were given.
    /// </summary>
    public static IReadOnlyList<RunPlace> AttemptPlacesKeptAsTheyCame { get; } =
    [
        new(StepLogsDirectoryName, "each red leg's phase log and each red CI job's log, copied, and, of each red check, the digest whole and what its entry hands a step its policy keeps from the log"),
        .. Agents.AgentLegCalls.Directories.Select(tool => new RunPlace($"{tool.Directory}/*/{StepLogsDirectoryName}", $"each red leg's phase log a {tool.Tool} call kept")),
        new(HandedDirectoryName, "what the attempt's agent was handed to read: its skills, and the copies its continuation record names"),
        new(WorkDirectoryName, "a side agent's work directory"),
        new(SessionsDirectoryName, "a side agent's conversations with an API client, the provider's messages as they came"),
        new(
            $"{Agents.AgentCallRecords.ToolResultsDirectoryName}/{Path.GetFileName(Agents.AgentCallRecords.ResultFile(string.Empty, Agents.Runtime.KeptResults.ContinuationId))}",
            "the continuation record, which quotes red legs' lines as they came",
            IsFile: true),
        new(StepRecordFileName, $"the step's own record, {WordsWithin}", IsFile: true),
        new(StepOutputFileName, $"the step's output, {WordsWithin}", IsFile: true),
        new(StepLedgerFileName, $"what the step ran, {WordsWithin}", IsFile: true),
        new(StepToldFileName, $"what the step was told, {WordsWithin}", IsFile: true),
        new(StepCommitMessageFileName, $"the commit's message, {WordsWithin}", IsFile: true),
        new(StepPullRequestBodyFileName, $"the pull request's text, {WordsWithin}", IsFile: true),
        new(Flow.FlowService.AskFileName, $"what was asked of the run, {WordsWithin}", IsFile: true),
    ];

    /// <summary>
    /// Whether <paramref name="relative"/>, a path below a run's directory spelled with forward separators, is a Claude Code
    /// launch's own temporary directory kept in one of <see cref="AttemptDirectories"/> - a reporter's or an analyst's, whose
    /// ground names no run's temp (<see cref="Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory"/>): what the launch and
    /// its children left as temp, written by them and never through a mask, which every reader of the run's records leaves
    /// out whole, as it leaves out the run's own temp.
    /// </summary>
    /// <param name="relative">The path below the run's directory.</param>
    public static bool IsLaunchTemp(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);

        return AttemptDirectories.Any(attempt => RunPlace.Names($"{attempt}/{Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}", relative));
    }

    /// <summary>
    /// Whether <paramref name="relative"/>, a path below a run's directory spelled with forward separators, is a place whose
    /// writer keeps bytes as they came - one of <see cref="RunPlacesKeptAsTheyCame"/>, or one of
    /// <see cref="AttemptPlacesKeptAsTheyCame"/> in one of <see cref="AttemptDirectories"/> - a directory whole, or the one
    /// file a place names: the one question every reader of the run's directory that holds no session's mask asks.
    /// </summary>
    /// <param name="relative">The path below the run's directory.</param>
    /// <param name="isDirectory">Whether the path is a directory.</param>
    public static bool IsKeptAsItCame(string relative, bool isDirectory)
    {
        ArgumentNullException.ThrowIfNull(relative);

        return RunPlacesKeptAsTheyCame.Any(place => place.IsFile != isDirectory && RunPlace.Names(place.Path, relative))
            || AttemptDirectories.Any(attempt => AttemptPlacesKeptAsTheyCame.Any(place => place.IsFile != isDirectory && RunPlace.Names($"{attempt}/{place.Path}", relative)));
    }
}

/// <summary>Where one step instance is kept, as a reader that only names or lists it says it (<see cref="OrchestratorLayout.InstanceNamed"/>).</summary>
/// <param name="Directory">The step's own directory; null where a link stands on the way to its agent's place.</param>
/// <param name="Behind">The refusal of the link that stands on the way to its agent's place, naming it and where it leads; null where none does.</param>
public sealed record StepNamed(string? Directory, string? Behind);

/// <summary>A place of a run's directory, as <see cref="OrchestratorLayout"/> marks it.</summary>
/// <param name="Path">The place, name by name, joined by <c>/</c>, a <c>*</c> standing for any one name.</param>
/// <param name="Holds">What it holds, as a sentence says it.</param>
/// <param name="IsFile">Whether the place is one file; a directory, with all it holds, where it is not.</param>
public sealed record RunPlace(string Path, string Holds, bool IsFile = false)
{
    /// <summary>Whether <paramref name="relative"/> is the place <paramref name="place"/> names, name by name, a <c>*</c> standing for any one.</summary>
    /// <param name="place">The place's pattern.</param>
    /// <param name="relative">A path, spelled with forward separators.</param>
    public static bool Names(string place, string relative)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(relative);

        var names = place.Split('/');
        var path = relative.Split('/');

        return names.Length == path.Length && names.Zip(path).All(pair => pair.First == "*" || string.Equals(pair.First, pair.Second, StringComparison.Ordinal));
    }
}

/// <summary>
/// An orchestrator's record and its layout read as it, which a command goes on with (<see cref="OrchestrationStore.ReadStanding"/>):
/// the layout is made here, of the record, so no read pairs a record with a layout read as another.
/// </summary>
public sealed record OrchestratorRead
{
    /// <summary>The record read and the layout it was read at, which this reads as the record.</summary>
    /// <param name="record">The record, as it was read.</param>
    /// <param name="layout">Where it was read.</param>
    internal OrchestratorRead(OrchestratorRecord record, OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(layout);

        Record = record;
        Layout = layout.ReadAs(record);
    }

    /// <summary>The record, as it was read.</summary>
    public OrchestratorRecord Record { get; }

    /// <summary>The orchestrator's layout, read as <see cref="Record"/> (<see cref="OrchestratorLayout.Made"/>).</summary>
    public OrchestratorLayout Layout { get; }
}
