using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The commands of a run, and what they answer from: <c>run-orchestrator</c>, <c>resume-orchestrator</c>,
/// <c>answer-orchestrator</c>, <c>pause-orchestrator</c> and <c>stop-orchestrator</c>. Run, resume and answer are
/// sessions - each claims the run's owner, drives the engine until nothing more can run, writes the report and maps
/// the session's end to its exit code; pause and stop ask of an engine that is running the run, through
/// <c>stop.json</c>, and wait for what they asked. Every one names each record it wrote or took, in its text and in its
/// <c>--json</c> document (<see cref="FlowReports.Document"/>), on every exit.
/// </summary>
public interface IFlowService : IUseCase
{
    /// <summary>
    /// Starts a run of a declared workflow: validates it (12), holds its inputs and its name to what they take (10),
    /// makes the run's name, record and owner inside the repository's one section - refused (13), with nothing made,
    /// where the main checkout is no place a run starts from (<see cref="FlowCheckout.StartRefusal"/>), where its pull
    /// request's base cannot be filled, or where its worktrees would pass this machine's path limit - and runs the session.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on: the repository, and where an input's <c>@file</c> is read from.</param>
    /// <param name="definition">The workflow to run, as the repository's config declares it.</param>
    /// <param name="run">The run's name; null for one more than the highest <c>r&lt;N&gt;</c>.</param>
    /// <param name="inputs">The inputs as the command line gave them, each <c>name=value</c> or <c>name=@file</c>; null where none.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="interrupts">The session's interrupts, as a terminal or a front end counts them.</param>
    /// <param name="cancellationToken">A hard stop of the session: the run ends stopped, in order.</param>
    Task<CommandOutcome> RunAsync(string startDirectory, string definition, string? run, IReadOnlyList<string>? inputs, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default);

    /// <summary>Goes on with a run: everything that can run, beside any question still open, under the definition it began with - refused (13) where the repository's entry has changed since.</summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="interrupts">The session's interrupts, as a terminal or a front end counts them.</param>
    /// <param name="cancellationToken">A hard stop of the session: the run ends stopped, in order.</param>
    Task<CommandOutcome> ResumeAsync(string startDirectory, string run, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Answers a question of a run and goes on: handed to the engine where one is running it (<c>inbox.json</c>), else a
    /// session of the run's own - refused (13) there, nothing touched, where the question still owes its recommendation,
    /// which no advisor seeks between sessions: <c>resume-orchestrator</c> seeks it first, and <c>abort</c> is taken.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on, and where <paramref name="textFile"/> is read from.</param>
    /// <param name="run">The run.</param>
    /// <param name="given">The answer, spelled as the question's options spell it; null for the person's own idea, given as the text alone.</param>
    /// <param name="question">The question's id; null for the one the run has open.</param>
    /// <param name="text">The text the answer is given with, where it takes one.</param>
    /// <param name="textFile">A file holding that text, in the place of <paramref name="text"/>.</param>
    /// <param name="again">Whether it changes the last answer a person gave: a plan update, within its window and once.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="interrupts">The session's interrupts, as a terminal or a front end counts them.</param>
    /// <param name="cancellationToken">A hard stop of the session: the run ends stopped, in order.</param>
    Task<CommandOutcome> AnswerAsync(string startDirectory, string run, string? given, string? question, string? text, string? textFile, bool again, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default);

    /// <summary>Amends the request a run was started with: handed to the engine where one is running it (<c>inbox.json</c>), else recorded as a plan update <c>queued</c>, taken first when the run is next gone on with. Starts nothing.</summary>
    /// <param name="startDirectory">The directory the command acts on, and where <paramref name="textFile"/> is read from.</param>
    /// <param name="run">The run.</param>
    /// <param name="text">The amendment, in the person's words: it adds to the request, corrects it or narrows it.</param>
    /// <param name="textFile">A file holding the amendment, in the place of <paramref name="text"/>.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="item">The work item the person disagrees with, as <see cref="FlowNamedItems"/> reads it; null where the amendment is said of the whole request.</param>
    /// <param name="cancellationToken">A hard stop of the command.</param>
    Task<CommandOutcome> AmendAsync(string startDirectory, string run, string? text, string? textFile, bool json, string? item = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the agent at work on one work item of the run a hint in a person's words: kept in the run's notes, which its
    /// engine gives between the agent's turns, or as the item's next step begins. It changes nothing of the plan, and starts
    /// nothing; the same note is not sent twice, and one for a work item that is over is refused.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="item">The work item, as <see cref="FlowNamedItems"/> reads it.</param>
    /// <param name="text">The note.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="cancellationToken">A hard stop of the command.</param>
    Task<CommandOutcome> NoteAsync(string startDirectory, string run, string item, string text, bool json, CancellationToken cancellationToken = default);

    /// <summary>The safe pause, asked of the engine running the run: waits until the pause is complete, names each handoff and each machine step still in progress.</summary>
    Task<CommandOutcome> PauseAsync(string startDirectory, string run, bool all, bool json, CancellationToken cancellationToken = default);

    /// <summary>The hard stop: asks the engine to stop where it stands and waits for it; <paramref name="now"/> ends its process without asking, on this machine only.</summary>
    Task<CommandOutcome> StopAsync(string startDirectory, string run, bool now, bool json, CancellationToken cancellationToken = default);

    /// <summary>
    /// The tool's own question about a run - what is happening now, what is done, what is left, what it waits for, and
    /// when it may finish - answered with the engine's facts and, where the workflow names a reporter, its words. Reads
    /// only: nothing of the run is written but the command's own record under the run's <c>asks/</c>, the only lock taken is
    /// the run's own section, held only for the writes of the command's own record - its facts, its reporter's place and its
    /// ask.json - and its cost is the person's, never the run's. Where no model words the facts, they are still the answer, and the command
    /// says why no model did.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> AskStatusAsync(string startDirectory, string run, bool json, CancellationToken cancellationToken = default);

    /// <summary>
    /// A person's question about a run, answered from its records by the workflow's reporter over the engine's facts.
    /// Reads only, as <see cref="AskStatusAsync"/> is; where no model can answer - no reporter named, no key, no Claude
    /// Code, a limit, a failure - the command is refused, naming why.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="question">The person's question, in their words; null where the status is asked - the status command's own call (<see cref="AskStatusAsync"/>), answered by the same work.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> AskAsync(string startDirectory, string run, string? question, bool json, CancellationToken cancellationToken = default);

    /// <summary>
    /// The run's report, built from its records alone - the same bytes for the same records and the same state of its
    /// engine, which names each open question's next step (<see cref="FlowAnswerRules.NextStepOf"/>), whether the run has ended
    /// or is still going (said so at the time of its last record, marked partial): the deterministic report the
    /// session's end writes, in text, as one JSON document or as Markdown. Reads only: nothing of the run is written.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="steps">The instances whose rows alone are wanted; null or empty for every one.</param>
    /// <param name="by">How the dollars are regrouped - <c>step</c>, <c>agent</c>, <c>model</c>, <c>provider</c> or <c>type</c>; null for the model, as the report holds it.</param>
    /// <param name="top">How many of the slowest, the most expensive and the most retried steps the signals name; null for the configured bound.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="markdown">Whether to answer as Markdown.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> ReadReportAsync(string startDirectory, string run, IReadOnlyList<string>? steps = null, string? by = null, int? top = null, bool json = false, bool markdown = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// A run's report analysed by one agent, run only where a person calls for it: the deterministic report is given
    /// to the tool's own analyst and its answer is held to the schema it ships and to the report's own numbers - a
    /// citation the report does not hold is asked again for, then refused. The analysis is kept beside the report it
    /// read, with the report's hash; what it costs is the person's, never the run's.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="markdown">Whether to answer as Markdown.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> AnalyzeReportAsync(string startDirectory, string run, bool json = false, bool markdown = false, CancellationToken cancellationToken = default);
}

/// <summary>How often the commands of a run look at what another process asked or recorded.</summary>
/// <param name="PollEvery">How often a running engine reads what another process asked of it: <c>stop.json</c> and <c>inbox.json</c>.</param>
/// <param name="WatchEvery">How often <c>pause-orchestrator</c> and <c>stop-orchestrator</c> look again at what the engine has recorded.</param>
/// <param name="StopWait">
/// How long <c>stop-orchestrator --now</c> waits for the process it ended to be gone. A stop without it waits while the
/// engine lives, for as long as that is, and never by this.
/// </param>
public sealed record FlowTimings(TimeSpan PollEvery, TimeSpan WatchEvery, TimeSpan StopWait)
{
    /// <summary>The tool's own: a poll and a look at every command's cadence (<see cref="StopCadence"/>), the process <c>--now</c> ended waited for 30 s.</summary>
    public static FlowTimings Default { get; } = new(StopCadence.PollEvery, StopCadence.WatchEvery, TimeSpan.FromSeconds(30));
}

/// <summary>Wires the commands of a run over the engine's own services.</summary>
/// <param name="contextLoader">Loads the main checkout's context, whichever tree the command was typed in.</param>
/// <param name="platform">Says which machine this is.</param>
/// <param name="fileSystem">Reads and writes the run's records.</param>
/// <param name="store">Reads and writes the records, strictly.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="sessions">One unfinished run at a time: the test at the start of every session, the run's name, record and owner.</param>
/// <param name="validation">Validates the workflow a run is started of, and reads the entry a resume is held to.</param>
/// <param name="runner">The step runner every step of the run is given to.</param>
/// <param name="log">One line for each command the tool ran for the run.</param>
/// <param name="children">Ends what a killed engine's steps left running, in every command over a run, once every refusal it gives has passed, right before its first write - <c>stop-orchestrator --now</c> once the engine is ended, which writes before it (<see cref="ChildSessions"/>).</param>
/// <param name="pathBudget">Reckons the run's deepest paths against this machine's limit at its start.</param>
/// <param name="output">Says what the engine's poller met and what it did about it.</param>
/// <param name="gitClient">Reads the checkout a run starts from, by the probe its orient step reads.</param>
/// <param name="worktrees">Makes the copy of the main tree's HEAD the run's advisor reads.</param>
/// <param name="agents">Makes and deletes agents: the engine's own read-only agents among them.</param>
/// <param name="agentRunner">Works the run's advisor, whatever the client is.</param>
/// <param name="keyStore">The slot the advisor's model reads its key from.</param>
/// <param name="isolation">Decides the operating system's isolation the advisor's and the reporter's agents run under.</param>
/// <param name="clock">When the run's records are written, and how every wait of these commands is timed.</param>
/// <param name="timings">How often the commands look; <see cref="FlowTimings.Default"/> where not given.</param>
/// <param name="updates">Finds the Claude Code the advisor's and the reporter's orders start, never changing it; null where nothing starts one.</param>
/// <param name="reached">Told the run the command reached, as soon as its record is there for it; null where nothing reads it.</param>
/// <param name="engineLooks">What looks at each engine the service makes, where the registrations give it (<see cref="Looks"/>); null for nothing.</param>
/// <param name="states">What each step running is doing, for the facts of a run's status; null where they say the run's own records alone.</param>
/// <param name="treeRooms">Reads and claims the room on the disk the worktrees of the run's agents need; null where none is asked for.</param>
/// <param name="legTools">Runs the tests the run's advisor asks for; null where it is given none to run.</param>
/// <param name="leftovers">Takes away, as a run ends, what nothing uses any more; null where nothing does.</param>
/// <param name="pins">What this process's isolated launches seal, which says the run and the launch a step waits for; null where none is.</param>
/// <param name="readiness">Says, before a run is made or gone on with, everything known now that would stop it; null where nothing asks it.</param>
public sealed partial class FlowService(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IFileSystem fileSystem,
    OrchestrationStore store,
    IProcessIdentity identity,
    FlowSessions sessions,
    IWorkflowValidationService validation,
    IFlowStepRunner runner,
    OrchestrationLog log,
    ChildSessions children,
    IPathBudget pathBudget,
    IHarnessOutput output,
    Git.IGitClient gitClient,
    Worktrees.IWorktreeService worktrees,
    IAgentService agents,
    Agents.IAgentRunner agentRunner,
    Secrets.AgentKeyStore keyStore,
    Agents.Isolation.IAgentIsolation isolation,
    TimeProvider? clock = null,
    FlowTimings? timings = null,
    Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null,
    FlowRunReached? reached = null,
    FlowServiceLooks? engineLooks = null,
    FlowStepStates? states = null,
    AgentTreeRooms? treeRooms = null,
    FlowLegTools? legTools = null,
    Space.RunLeftovers? leftovers = null,
    Git.GitDirectoryPins? pins = null,
    RunReadiness? readiness = null) : IFlowService
{
    /// <summary>
    /// Makes what looks at each engine this service makes - at its snapshots, at what its schedule does, at each write of
    /// its records and at each asking of its steps' runner (<see cref="FlowLooks"/>) - one for each engine, since one holds one run's steps: nothing, save where a test holds
    /// them, the registrations a test builds in process giving them to the service they make (<see cref="FlowServiceLooks"/>).
    /// Null for nothing; given as the service is made, never changed after.
    /// </summary>
    internal Func<FlowLooks>? Looks { get; init; } = engineLooks?.Make;

    /// <summary>
    /// The engine's own deleting of a read-only agent whose work is over: applied, with nothing to fold and its tree removed,
    /// and its failure - refused, or thrown - said in the agent's log, for the run goes on whatever it did; a failure whose
    /// line the log will not take is warned all the same, naming the log, and a place the log's write met is raised in those
    /// words (<see cref="KnownCauses.InOtherWords"/>), never dropped with the line. A place the walk
    /// could not see past is let through, unlogged - one thrown and a refusal it raised that carries one
    /// (<see cref="HarnessException.Untold"/>), each as it came, and one the deletion stopped part way at, its tree's removal
    /// or any step of it, which its answer carries wherever it ends for it (<see cref="CommandOutcome.Untold"/>,
    /// <see cref="KnownCauses.PartWayOf.Outcome"/>), raised in the answer's own code and words - what the deletion did not
    /// do, the place, and how to finish it - the place carried on (<see cref="CommandOutcome.RaiseUntold"/>) - for the engine to
    /// read by the one reader of a place (<see cref="KnownCauses.Meaning"/>) and say whole once the session's last record is
    /// written, beside its end (<c>FlowCoordinator.DeleteReadOnlyAsync</c>, <see cref="KnownCauses.AfterTheEnd"/>). An agent with no
    /// record is deleted already, by an earlier session of the run's or by its person, and nothing is left to delete or to
    /// say.
    /// </summary>
    /// <param name="store">Reads the agent's record.</param>
    /// <param name="agents">Deletes it.</param>
    /// <param name="log">The run's logs, whose log of the agent a failure is said in.</param>
    /// <param name="warn">Says a failure the agent's log would not take, beside the run, for nothing else reads the deletion's answer.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="cancellationToken">Stops the deletion.</param>
    /// <param name="keepsChanged">Whether a change of its own keeps it, refused (<see cref="DeleteAgentRequest.KeepsChanged"/>), as at the run's done end.</param>
    /// <exception cref="UntoldPathException">Its deletion raised a place the walk could not see past.</exception>
    /// <exception cref="HarnessException">
    /// Its deletion raised a refusal that carries such a place, or answered one it stopped part way at, in its own words
    /// (<see cref="HarnessException.Untold"/>); or it failed and the agent's log met such a place as it took its line, said
    /// in the deletion's words and the log's (<see cref="KnownCauses.InOtherWords"/>).
    /// </exception>
    internal static async Task<CommandOutcome> DeleteReadingAgentAsync(
        OrchestrationStore store,
        IAgentService agents,
        OrchestrationLog log,
        Action<string> warn,
        string mainCheckoutRoot,
        OrchestratorLayout layout,
        string agent,
        CancellationToken cancellationToken,
        bool keepsChanged = false)
    {
        CommandOutcome outcome;

        try
        {
            // One an earlier session of the run deleted among them: its record says so once its tree is gone.
            if (store.ReadAgent(layout, agent) is null or { State: AgentStates.Deleted })
            {
                return CommandOutcome.Ok($"agent '{agent}' of '{layout.Name}' is deleted already");
            }

            outcome = (await agents.DeleteAsync(
                new DeleteAgentRequest(mainCheckoutRoot, layout.Name, agent, new FoldAllowances(), Apply: true, DiscardUncommitted: false) { ByRun = true, KeepsChanged = keepsChanged },
                cancellationToken).ConfigureAwait(false)).Outcome;
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused) && refused.Untold is null)
        {
            // A refusal that carries a place (HarnessException.Untold) goes on as it came, unlogged, for the engine to
            // read its place by the one reader of it (KnownCauses.Meaning).
            outcome = CommandOutcome.Failed(refused.ExitCode, refused.Message);
        }
        catch (Exception failed) when (!KnownCauses.Stop(failed) && !KnownCauses.OutOfMemory(failed) && KnownCauses.Meaning(failed) is { Untold: null })
        {
            outcome = CommandOutcome.Failed(HarnessExit.InternalError, $"deleting agent '{agent}' failed: {ReportText.Sentence(failed.Message)}");
        }

        // A place that stopped the deletion part way is raised in its words - what the deletion did not do, the place, and
        // how to finish it - never the bare place.
        outcome.RaiseUntold();

        if (!outcome.Succeeded)
        {
            try
            {
                _ = log.Append(layout, agent, "delete-agent", outcome);
            }
            catch (Exception unlogged) when (KnownCauses.FileFailureOrUntoldPlace(unlogged) || KnownCauses.Answerable(unlogged))
            {
                // A failed deletion whose line the log would not take is said all the same, never dropped with the line: a
                // place the log's write met goes on in these words, the place carried, for the engine to say beside the
                // session's end; anything else is warned.
                string Unlogged(string why)
                    => $"the engine's deletion of agent '{agent}' of '{layout.Name}' failed - {outcome.Message.TrimEnd('.')} - and the agent's log '{layout.LogFile(agent)}' could not take its line: {why.TrimEnd('.')}";

                if (KnownCauses.Meaning(unlogged).Untold is not null)
                {
                    throw KnownCauses.InOtherWords(unlogged, Unlogged);
                }

                warn(Unlogged(unlogged.Message));
            }
        }

        return outcome;
    }

    /// <summary>
    /// Deletes <paramref name="agents"/>, the read-only agents a run left there, once its records say it is done, and says each
    /// that is left, with why: no session goes on past a done end, so nothing goes on with their work or deletes them after. A
    /// run whose records say anything else - paused among them, an answer still owed to the disk - keeps each. One after
    /// another, so the end of a long run starts no more git than one deletion does.
    /// </summary>
    /// <remarks>
    /// Never the run's end: a tree that stays, whatever kept it, is left for a person, and the run is as done as its records
    /// say. A run killed between its last record and this keeps them too, as its orchestrator's deletion finds them.
    /// </remarks>
    /// <param name="status">How the run stands, as its records on the disk say.</param>
    /// <param name="agents">The agents.</param>
    /// <param name="delete">Deletes one, refused where its tree holds a change of its own.</param>
    /// <param name="line">The command that deletes one.</param>
    /// <param name="cancellationToken">Leaves those not begun: a deletion begun is seen to its end.</param>
    internal static async Task<IReadOnlyList<string>> DeleteReadOnlyAgentsAsync(
        string status,
        IReadOnlyList<string> agents,
        Func<string, Task<CommandOutcome>> delete,
        Func<string, string> line,
        CancellationToken cancellationToken)
    {
        if (status != nameof(FlowRunStatus.Done))
        {
            return [];
        }

        var left = new List<string>();

        foreach (var agent in agents)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                left.Add(Left(agent, $"the command was stopped before its deletion. {line(agent)} deletes it."));
                continue;
            }

            try
            {
                if (await delete(agent).ConfigureAwait(false) is { Succeeded: false } refused)
                {
                    // Its words name what is in the way and the command that deletes it then.
                    left.Add(Left(agent, refused.Message));
                }
            }
            catch (Exception met) when (KnownCauses.Meaning(met) is { Defect: false, Untold: not null })
            {
                left.Add(Left(agent, $"{ReportText.Sentence(met.Message)} Once that place can be looked at, {line(agent)} deletes it."));
            }
        }

        return left;

        static string Left(string agent, string why) => $"agent '{agent}', which only read, was not deleted as the run ended: {why}";
    }

    /// <summary>The command that starts a run.</summary>
    public const string RunCommand = "run-orchestrator";

    /// <summary>The command that goes on with one.</summary>
    public const string ResumeCommand = "resume-orchestrator";

    /// <summary>The command that answers a question of one.</summary>
    public const string AnswerCommand = "answer-orchestrator";

    /// <summary>The command that amends the request one was started with.</summary>
    public const string AmendCommand = "amend-orchestrator-request";

    /// <summary>The command that asks the safe pause of one.</summary>
    public const string PauseCommand = "pause-orchestrator";

    /// <summary>The command that stops one where it stands.</summary>
    public const string StopCommand = "stop-orchestrator";

    /// <summary>The command that asks the tool's own question of a run.</summary>
    public const string AskStatusCommand = "ask-orchestrator-status";

    /// <summary>The command that asks a person's question of a run.</summary>
    public const string AskCommand = "ask-orchestrator";

    /// <summary>The command that reads a run's report, built from its records alone.</summary>
    public const string ReadReportCommand = "read-orchestrator-report";

    /// <summary>The command that has a run's report analysed by one agent, where a person asks for it.</summary>
    public const string AnalyzeReportCommand = "analyze-orchestrator-report";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IHostPlatform _platform = platform;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly OrchestrationStore _store = store;
    private readonly IProcessIdentity _identity = identity;
    private readonly FlowSessions _sessions = sessions;
    private readonly IWorkflowValidationService _validation = validation;
    private readonly IFlowStepRunner _runner = runner;
    private readonly OrchestrationLog _log = log;
    private readonly ChildSessions _children = children;
    private readonly IPathBudget _pathBudget = pathBudget;
    private readonly IHarnessOutput _output = output;
    private readonly Git.IGitClient _gitClient = gitClient;
    private readonly IAgentService _agents = agents;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly FlowTimings _timings = timings ?? FlowTimings.Default;
    private readonly FlowRunOwner _owner = new(store, identity, clock);

    /// <inheritdoc/>
    public async Task<CommandOutcome> RunAsync(
        string startDirectory,
        string definition,
        string? run,
        IReadOnlyList<string>? inputs,
        bool json,
        FlowInterrupts? interrupts = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);

        if (run is not null && OrchestrationRules.NameProblem(run) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        MaskTheLogs(context);

        // A run's name names its agents' worktrees' directory, and is held to their length as create-orchestrator holds
        // an orchestrator's.
        if (run is not null && !WorktreeName.Validate(run, context.Config.Worktrees.MaxNameLength).TryGetName(out _, out var length))
        {
            return CommandOutcome.Usage(length);
        }

        var (given, inputProblem) = FlowInputs.Read(_fileSystem, startDirectory, inputs);

        if (inputProblem is not null)
        {
            return CommandOutcome.Usage(inputProblem);
        }

        // The definition is checked as validate-workflow checks it, and nothing runs of one that does not hold. A
        // workflow not declared of the repository is a refusal naming what is (13); one declared that does not hold
        // is the configuration's own answer (12). It is read from the definition tree - the main checkout, whichever
        // tree the command was typed in - as every later session of the run reads it.
        WorkflowValidationReport report;

        try
        {
            report = await _validation.CheckAsync(context.Layout.RepositoryRoot, definition, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // A configuration or a request the check refuses refuses the start; a check that could not run - a remote
            // use's fetch with git missing (14), the forge not reached with nothing standing in, git failing otherwise or
            // answering what does not read (20), the scratch directory its clone is made in that could not be made (16), a
            // file of the workflow cache the disk would not give or write (16), or the cache's own work that could not be
            // done (WorkflowCache.FailedExit) - keeps its own code, its line
            // naming the workflow cache.
            return HarnessExit.RefusesTheRun(ex.ExitCode) ? CommandOutcome.Refused(ex.Message) : CommandOutcome.Failed(ex.ExitCode, ex.Message);
        }

        var check = report.Workflows.FirstOrDefault();

        if (check is not { Holds: true, Definition: { } workflow })
        {
            return CommandOutcome.Failed(
                HarnessExit.ConfigInvalid,
                $"workflow '{definition}' is not one this run can start"
                    + (check is { ResolvedRemote: true } && report.Cache is { } cache ? $"; {WorkflowValidationService.CacheSaid(cache)}" : string.Empty),
                check?.Lines ?? [WorkflowValidationReports.NoneDeclared]);
        }

        // The inputs are held to the definition before anything of a run is made, by the one owner of what an input
        // takes - the engine holds its run to the same - so nothing is written for a start that is refused. The checkout
        // the run starts from is read by the probe its orient step reads, and held to what a run starts from once the
        // run's name, which its pull request's base may read, is chosen.
        // The files its worktrees will hold - the checkout's, where every worktree is made - are what the path budget
        // counts below each as the worktree's own check does (WorktreeRoom) - listed only where a limit holds a path.
        IReadOnlyDictionary<string, string> resolved;
        FlowCheckout checkout;
        TreePathLengths files;
        PathReserves reserves;

        try
        {
            resolved = FlowInputs.Resolve(workflow, given);
            checkout = await FlowCheckout.ReadAsync(_gitClient, context.Layout.MainCheckoutRoot, workflow, _platform, cancellationToken).ConfigureAwait(false);
            var bounded = _pathBudget.Bounds(context.Config.Worktrees.PathLimit);
            files = bounded && checkout.Head is { } head
                ? await WorktreeRoom.ForFilesAsync(_gitClient, _fileSystem, context.Layout.MainCheckoutRoot, head, cancellationToken).ConfigureAwait(false)
                : TreePathLengths.None;
            reserves = bounded ? await PathReserves.ReadAsync(context, _gitClient, _fileSystem, _platform, UnlessReadinessSays, cancellationToken).ConfigureAwait(false) : PathReserves.None;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return new CommandOutcome(ex.ExitCode, ex.Message);
        }

        // Everything the run would be stopped by that can be known now, all at once, before anything of it is made or paid. The
        // section below asks its own part of it again, as its last word: another start may come between the two.
        if (readiness is not null)
        {
            StartReadiness found;

            try
            {
                var setUp = await readiness.OfSetUpAsync(context, cancellationToken).ConfigureAwait(false);
                found = await readiness.OfStartAsync(context, check, given, run, cancellationToken).ConfigureAwait(false);
                found = found with { Findings = [.. setUp, .. found.Findings] };
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                return new CommandOutcome(ex.ExitCode, ex.Message);
            }

            if (Unready(found.Findings, why => $"run '{found.Run}' of '{workflow.Name}' cannot start: {why}. Nothing was made.") is { } unready)
            {
                return json && found.Named.Count > 0
                    ? unready with { Data = [FlowReports.Document(FlowRunResult.Empty(unready.ExitCode, unready.Message) with { Named = found.Named })], Quiet = true }
                    : unready;
            }

            // A base that cannot be told is said as the session begins, into the run's log too.
            SayReadiness(RunCommand, found.Findings.Where(finding => finding.What != checkout.BaseUnknown(FlowTemplate.PullRequestBase(workflow, FlowInputs.AsRead(workflow, resolved, OrchestratorLayout.Of(context.Layout, found.Run)), found.Run, out _))));
        }

        // Inside the repository's one section: the test for another unfinished run, the name, the path budget its
        // worktrees would need, the record, the first status and the owner. Two starts cannot both pass the test, and
        // two cannot take one name.
        OrchestratorLayout layout;
        FlowRunContext runContext;
        RunOwner owner;
        IReadOnlyDictionary<string, IReadOnlyList<string>>? named = null;

        // Every agent of the run reads a file input's copy, so each is decided as an agent's read of it is: on the ground
        // the one builder of an agent's ground builds for it, under this configuration and this machine's places no agent
        // reaches.
        var launch = new ReasonLaunch(_fileSystem, keyStore, updates, isolation);
        var inputGround = Agents.Policy.AgentStepGround.OfFileInputs(
            context.Config,
            context.Layout.MainCheckoutRoot,
            await launch.HiddenAsync(context.Config, context.Layout, cancellationToken).ConfigureAwait(false));

        try
        {
            (layout, runContext, owner) = await _sessions.CreateAsync(
                context.Layout,
                workflow,
                EveryRun(context, RunCommand),
                RunCommand,
                inputGround,
                run,
                given,
                checkout.Head,
                checkout.Branch,
                refusal: name =>
                {
                    // The run this start makes keeps its file inputs' copies, as every run this build makes does.
                    var (refused, lists) = Start(checkout, workflow, FlowInputs.AsRead(workflow, resolved, OrchestratorLayout.Of(context.Layout, name)), name);
                    named = lists;
                    return refused ?? FlowRunPaths.RefusalAtStart(_pathBudget, context, name, workflow, _platform.PlatformKey, reserves, files.Longest, files.Submodule);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // A refusal whose line names part of a list - the staged paths - answers --json with the run's document, the
            // whole list in its named: what the line could not name is never lost to its length.
            var refused = new CommandOutcome(ex.ExitCode, ex.Message);

            return json && named is { Count: > 0 } lists
                ? refused with { Data = [FlowReports.Document(FlowRunResult.Empty(ex.ExitCode, ex.Message) with { Named = lists })], Quiet = true }
                : refused;
        }

        // The run is made: whatever ends the command from here, it ended over this run.
        reached?.Reach(context.Layout, layout);

        foreach (var line in FlowRunPaths.WarningsAtStart(_pathBudget, context, layout.Name, workflow, _platform.PlatformKey, reserves, files.Longest))
        {
            UnlessReadinessSays(line);
        }

        // A base that cannot be told held the checkout's branch to nothing: the start says so, never silently. The remote
        // workflows the check resolved are kept with the run's frozen definition as the session begins, the run claimed
        // (KeepRemotes) - every file as the check read and hashed it - and read from there as the run goes on, so no
        // pruning of the user's cache takes a file from a run that started; one that cannot be kept refuses the session,
        // the owner let go.
        return await SessionAsync(
            context,
            layout,
            RunCommand,
            new FlowRunClaimed(owner, checkout.BaseUnknown(FlowTemplate.PullRequestBase(workflow, FlowInputs.AsRead(workflow, resolved, layout), layout.Name, out _))),
            () =>
            {
                KeepRemotes(layout, workflow.Name, check.Remotes);

                // How long its steps took in earlier runs is read here alone, and frozen with the definition: every later session, and every reader of the run, orders by what this one read.
                var files = WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout);
                var told = StepWorks(RunCommand).Given(
                    context.Layout,
                    workflow,
                    Agents.AgentProviders.Resolve(context.Config).Providers,
                    (owner, agent) => ReasonStepRunner.DefinitionOf(files, context.Layout, owner, agent));

                return (told, runContext with { Definition = told, DefinitionDigest = FlowRunContext.DigestOf(told) }, null);
            },
            answered: null,
            interrupts,
            json,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> ResumeAsync(string startDirectory, string run, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default)
    {
        var (refused, context, layout) = await LoadAsync(startDirectory, run, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        var (entry, changed) = await EntryAsync(context.Layout.RepositoryRoot, layout, cancellationToken).ConfigureAwait(false);

        if (changed is { } refusedEntry)
        {
            return Ended(layout, ResumeCommand, refusedEntry, json);
        }

        if (await UnreadyAsync(context, layout, entry!, ResumeCommand, cancellationToken).ConfigureAwait(false) is { } unready)
        {
            return Ended(layout, ResumeCommand, unready, json);
        }

        FlowRunClaimed claimed;

        try
        {
            claimed = await _sessions.ClaimAsync(context.Layout, layout, EveryRun(context, ResumeCommand), ResumeCommand, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // A claim refused - a place it met among the refusals, which the refusal says itself - is answered as what it is;
            // one in the words of the run's records over a run gone since is said as gone (RunEnd.Claimed).
            return Refuse(layout, ResumeCommand, ex, json);
        }

        return await SessionAsync(context, layout, ResumeCommand, claimed, () => Resumed(layout, entry!, ResumeCommand), answered: null, interrupts, json, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> AnswerAsync(
        string startDirectory,
        string run,
        string? given,
        string? question,
        string? text,
        string? textFile,
        bool again,
        bool json,
        FlowInterrupts? interrupts = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        if (question is not null && !FlowQuestionIds.IsWellFormed(question))
        {
            return CommandOutcome.Usage($"'{question}' is not a question's id");
        }

        if (text is not null && textFile is not null)
        {
            return CommandOutcome.Usage("--text and --text-file are one answer's text given two ways; give one");
        }

        if (textFile is not null)
        {
            var (read, problem) = FlowInputs.TextOf(_fileSystem, startDirectory, textFile, "--text-file");

            if (problem is not null)
            {
                return CommandOutcome.Usage(problem);
            }

            text = read;
        }

        // A text with no answer beside it is the person's own idea, on every question.
        if (FlowAnswerRules.WordOf(given, text) is not { } answer)
        {
            return CommandOutcome.Usage("nothing was answered: give one of the question's answers, or your own idea with --text or --text-file");
        }

        var (refused, context, layout) = await LoadAsync(startDirectory, run, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        // The text as every record of the run keeps it: masked before it is compared with what the run holds, or handed to an
        // engine through the inbox. Where no mask could be built, an answer handed over says so; a session says it itself.
        var (mask, unmasked, _) = text is null ? default : MaskOf(context!);
        Func<string, string>? masked = mask is null ? null : mask.Redact;
        text = text is null || masked is null ? text : masked(text);

        // The run's questions, and its updates where a changed answer reads them, held to the run read: one that does not
        // read over a run gone since is refused as gone, through the one refusal end (OrchestrationStore.OfTheRun). Each
        // record a command weighs what it is asked against is read once no other program holds it, as the run's record is.
        var (questionsRead, questionsGone) = _store.OfTheRun(layout, () => _store.ReadToChange(() => _store.ReadFlowQuestions(layout)));

        if (questionsGone is not null)
        {
            return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(questionsGone), json);
        }

        var questions = questionsRead ?? new FlowQuestionsFile(1, run, _clock.GetUtcNow(), []);
        var open = questions.Open;

        // The question the answer names - left out, the one the run has open, which the command shows; with several
        // open, leaving it out is a usage error that lists them. A question named that no longer waits says what
        // became of it and what is open now, so no answer lands on a question nobody saw.
        //
        // A changed answer names none of those: it is asked of a set already answered - the last a person answered,
        // which the command shows and the engine holds to its window and to once.
        FlowQuestionEntry asked;

        if (again)
        {
            if (FlowAnswerRules.LastSetAnswered(questions.Questions) is not { } set)
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(FlowAnswerRules.NoSetToChange(run)), json);
            }

            // The answer is checked against the set's answers before anything of the run is touched, by the one rule
            // the engine holds it to: usage errors, never a run's refusals - and one that is the answer and the text
            // the set already has is one of them.
            if (FlowAnswerRules.ProblemOfAChange(FlowQuestion.FromEntry(set), answer, text, masked) is { } notAChange)
            {
                return CommandOutcome.Usage(notAChange);
            }

            var changes = FlowAnswerRules.TextOf(text);
            var (updates, updatesGone) = _store.OfTheRun(layout, () => _store.ReadToChange(() => _store.ReadFlowUpdates(layout)));

            if (updatesGone is not null)
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(updatesGone), json);
            }

            // A set is changed one time - the run's updates the authority, by the one rule the engine holds it to - and
            // the command says so as it says every other refusal of the run's own.
            if (FlowAnswerRules.ChangedAlready(run, set.Id, set.Answers.FirstOrDefault(answer => answer.ReplacedAt is not null)?.ReplacedAt, updates?.Changing(set.Id) ?? []) is { } once)
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(once), json);
            }

            // The definition the run began with says whether it takes a changed answer at all; where it does not, the
            // refusal is the command's, and nothing is started for it.
            var (definitionRead, definitionGone) = DefinitionOf(layout);

            if (definitionGone is not null)
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(definitionGone), json);
            }

            // A definition not there is a refusal in the words of the run's records, said through the one refusal end as
            // every other is - its line in the run's log, the command's own document - never raised past the command.
            if (definitionRead is not { } frozen)
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(NoDefinition(layout)), json);
            }

            if (frozen.Amend is not { ChangedAnswerMinutes: not null })
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords($"orchestrator '{frozen.Name}' takes no changed answer: its amend names no changedAnswerMinutes"), json);
            }

            // Where an engine is running the run, the change is handed to it and the command returns: the engine takes
            // it at its poll, within the set's window as from the moment stamped here.
            if (LiveOf(layout, AnswerCommand, "nothing was answered", json, out var liveForChange) is { } unreadForChange)
            {
                return unreadForChange;
            }

            SayWhatItCosts(questions, set.Kind, answer);

            if (liveForChange is not null)
            {
                return HandChangeOver(layout, run, set, answer, changes, unmasked, json);
            }

            // The session is held to the definition it began with, as a resume is, and begins with the change: the
            // engine holds the set to its window and to once, and the change goes by the gates every update passes.
            var (entryOfChange, changedDefinition) = await EntryAsync(context.Layout.RepositoryRoot, layout, cancellationToken).ConfigureAwait(false);

            if (changedDefinition is { } refusedChange)
            {
                return Ended(layout, AnswerCommand, refusedChange, json);
            }

            if (await UnreadyAsync(context, layout, entryOfChange!, AnswerCommand, cancellationToken).ConfigureAwait(false) is { } unreadyForChange)
            {
                return Ended(layout, AnswerCommand, unreadyForChange, json);
            }

            FlowRunClaimed claimedForChange;

            try
            {
                claimedForChange = await _sessions.ClaimAsync(context.Layout, layout, EveryRun(context, AnswerCommand), AnswerCommand, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // A claim refused - a place it met among the refusals, which the refusal says itself - is answered as what it
                // is; one in the words of the run's records over a run gone since is said as gone (RunEnd.Claimed).
                return Refuse(layout, AnswerCommand, ex, json);
            }

            return await SessionAsync(
                context,
                layout,
                AnswerCommand,
                claimedForChange,
                () => Resumed(layout, entryOfChange!, AnswerCommand),
                (set.Id, answer, changes, null),
                interrupts,
                json,
                cancellationToken,
                again: true).ConfigureAwait(false);
        }

        if (question is { } named)
        {
            if (questions.Of(named) is not { } entry)
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords($"run '{run}' holds no question '{named}'"), json);
            }

            if (entry.State != "open")
            {
                return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords($"{(entry is { State: "withdrawn", Withdrawn: { } why } ? FlowQuestionEntry.WithdrawnSaid(named, why) : $"question '{named}' of run '{run}' is {entry.State}")}{(open.Count > 0 ? $"; what is open now: {string.Join(", ", open.Select(one => one.Id))}" : string.Empty)}"), json);
            }

            asked = entry;
        }
        else if (open.Count == 0)
        {
            return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords($"run '{run}' holds no open question"), json);
        }
        else if (open.Count > 1)
        {
            return CommandOutcome.Usage(
                $"run '{run}' holds {open.Count.ToString(CultureInfo.InvariantCulture)} open questions; --question names the one this answers",
                [.. open.Select(entry => $"{entry.Id} ({entry.Kind}): {entry.ProblemShown?.Happened ?? entry.Kind}")]);
        }
        else
        {
            asked = open[0];
        }

        // The answer is checked against the question's answers before anything of the run is touched, by the one rule
        // the engine holds it to: a usage error, never a run's refusal.
        if (FlowAnswerRules.Problem(asked.Id, asked.Options, answer, text) is { } wrong)
        {
            return CommandOutcome.Usage(wrong);
        }

        var takes = FlowAnswerRules.TextOf(text);

        if (LiveOf(layout, AnswerCommand, "nothing was answered", json, out var engineHeld) is { } unreadOwner)
        {
            return unreadOwner;
        }

        var engineRuns = engineHeld is not null;

        // A question is answered recommended, by the one rule the engine holds a person's answer to: with no engine
        // running the run no advisor seeks a recommendation, so an answer to a question still owing one is refused
        // before anything of the run is touched - abort taken - naming its next step, the resume, which seeks it first.
        // A running engine weighs an answer handed to it by the same rule from its own state, an advice of its own under
        // way or not.
        if (!engineRuns
            && FlowAnswerRules.Unrecommended(run, asked.Id, answer, FlowAnswerRules.NextStepOf(asked, FlowEngineState.NoEngine)) is { } owed)
        {
            return NothingAsked(layout, AnswerCommand, RunEnd.RefusedByItsRecords(owed), json);
        }

        SayWhatItCosts(questions, asked.Kind, answer);

        // Where an engine is running the run, the answer is handed to it and the command returns: it lands in the
        // inbox under an id of its own, the engine takes it at its poll, and no second engine is started. An engine
        // whose session ends before it took it leaves it there, and the next session of the run takes it - this
        // command waits out that taking, and where the owner went with its session, so that no session is left to
        // read the inbox, this command is that next session itself, and its answer is the entry it handed over.
        string? handedUnder = null;

        if (engineRuns)
        {
            handedUnder = FlowInboxAnswer.NewId();

            // Swept inside the inbox's section, once its read has passed and right before it is written (Swept).
            if (HandOver(layout, AnswerCommand, () => _store.AddToInbox(layout, new FlowInboxAnswer(handedUnder, asked.Id, answer, _clock.GetUtcNow(), takes), () => Swept(layout, AnswerCommand)), json) is { } notHanded)
            {
                return notHanded;
            }

            SayUnmasked(AnswerCommand, unmasked);
        }

        // A refusal before the session begins that no session of the run can take up - the definition changed, another
        // run unfinished, a state no session can take up, a place the claim met - leaves an answer handed over where it
        // is: in the inbox, for the next session of the run to take - said after the refusal, and the inbox named where the
        // run stands (Ended) - or gone with a run deleted since, as the end's one look at the run finds it. A place the
        // claim's refusal says itself is the first met, which no read of the answer says again, every other place met said
        // after it (Refuse).
        RunAfter Stays(bool gone)
            => handedUnder is null ? RunAfter.Nothing
                : gone ? new([WentHandedOver(layout, answer, asked.Id)], null)
                : new([StaysHandedOver(layout, answer, asked.Id)], [new FlowRecordPath("inbox", layout.InboxFile)]);

        // The session is held to the definition it began with, as a resume is.
        CheckedEntry? declared;
        FlowRunClaimed claimed;

        // A place the read of what the run made of the entry meets, outside any session of the run: kept (Weigh), and the
        // command answers by it - its answer staying in the inbox (UnreadHanded) - never the bare place.
        PlaceMet? unread = null;

        while (true)
        {
            // An answer handed over is waited on while a live engine holds the run - the one it was handed to, or a
            // session that claimed the run since - and the command goes on to its own session only where the owner
            // went with the entry unweighed.
            if (handedUnder is not null && await WaitOnHandedAsync(layout, run, asked, answer, handedUnder, json, cancellationToken).ConfigureAwait(false) is { } ended)
            {
                return ended;
            }

            try
            {
                (declared, var changed) = await EntryAsync(context.Layout.RepositoryRoot, layout, cancellationToken).ConfigureAwait(false);

                if (changed is { } refusedEntry)
                {
                    return Ended(layout, AnswerCommand, refusedEntry, json, after: Stays);
                }

                // An answer that ends the run needs nothing of what its steps would.
                if (!FlowQuestions.StopsTheRun(asked.Kind, answer)
                    && await UnreadyAsync(context, layout, declared!, AnswerCommand, cancellationToken).ConfigureAwait(false) is { } unready)
                {
                    return Ended(layout, AnswerCommand, unready, json, after: Stays);
                }

                claimed = await _sessions.ClaimAsync(context.Layout, layout, EveryRun(context, AnswerCommand), AnswerCommand, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // A claim refused with the answer handed over is not the answer's refusal where a session claimed the
                // run first: that session takes the inbox as it begins. The owner is looked at before the entry is
                // weighed, for a session writes what it made of the entry before it lets the run go. The run's questions
                // are the one record of what became of the entry, and decide first: a place their read meets keeps it
                // unread (UnreadHanded); weighed, the command answers what the run made of it, a place the claim's
                // refusal carried or the owner's read met said after it. Only where it is unweighed does the owner decide:
                // a place or a failure no place made reading it keeps the entry's fate unread too, answered so - the
                // failure in its own words and code; with another session's live owner holding the run, the command waits
                // on the same entry as one handed to that owner - but over a refusal that carries a place, which is said,
                // never dropped by a wait. An owner that is this process is no other session, and nothing would ever take
                // the entry while the command waited on itself. The claim's refusal is said beside whatever the command
                // answers - the entry's fate unread, or what the run made of it - where no live owner holds the run or it
                // carries a place - its place, the first met, said in its words once and never again after the answer,
                // every other place met said after it, which ends 13 for it; otherwise it is answered as what it is, its answer staying in the inbox (Refuse). A claim
                // refused over a run deleted - or another made by its name - since the command read it is none of that: the
                // answer went with the run, said after the refusal, and nothing of a run made since is read - its questions,
                // its owner - nor its place or failure said (Stays). The look at whether the run went is the answer's, as a read
                // of its owner is: what it meets keeps the entry's fate unread, kept with the owner's reads (ReadKept) and said
                // after the answer, never raised past it - a defect alone raised, beside the claim's refusal
                // (OrchestrationStore.Beside), neither hiding the other.
                PlaceMet? ownerAt = null;
                Exception? ownerUnread = null;
                var gone = handedUnder is not null
                    && (OrchestratorGoneException.Is(ex) || OrchestrationStore.Beside(ex, () => ReadKept(() => _store.Gone(layout) is not null, none: false, ref ownerAt, ref ownerUnread)));

                if (handedUnder is not null && !gone)
                {
                    var live = ownerAt is null && ownerUnread is null
                        && ReadKept(() => _owner.Live(layout) is not null && !_owner.Holds(layout), none: false, ref ownerAt, ref ownerUnread);
                    var weighedNow = Weigh(layout, handedUnder, ref unread);
                    var refusedAt = PlaceMet.Of(ex);
                    IReadOnlyList<string> refusal = live && refusedAt is null ? [] : [$"no session of the run could begin: {ReportText.Sentence(ex.Message)}"];

                    if (unread is not null)
                    {
                        return UnreadHanded(layout, run, answer, asked.Id, refusal, PlaceMet.With(ownerAt, unread.Met)!.Met, json, saidAt: refusedAt);
                    }

                    if (AnswerOfWeighed(weighedNow, layout, run, answer, asked.Id, refusal, json, PlaceMet.With(refusedAt, ownerAt?.Met), saidAt: refusedAt) is { } settled)
                    {
                        return settled;
                    }

                    if (ownerAt is not null || ownerUnread is not null)
                    {
                        return UnreadHanded(layout, run, answer, asked.Id, refusal, ownerAt?.Met ?? ownerUnread!, json, saidAt: refusedAt);
                    }

                    if (live && refusedAt is null)
                    {
                        continue;
                    }
                }

                return Refuse(layout, AnswerCommand, ex, json, after: Stays);
            }
        }

        // The command holds the run now, from its claim to its exit, and leaves it as a session does, whichever way it leaves
        // (FlowRunLeaving.HoldAsync): a failure weighing or settling its entry lets the run go as it leaves, what the letting
        // go met raised beside it, and the session it drives is held the same - the one hold. A pause or a stop the claim
        // handed on in the run's state stays there where no session's engine acts on it, and the answer says so.
        var leaving = new FlowRunLeaving(_owner, layout, claimed.Handed, line => _output.Warn(AnswerCommand, line));

        return await leaving.HoldAsync(async () =>
        {
            // No session but the command's own weighs its entry from here on. One a session weighed between the engine's
            // going and this claim - taking the inbox as it began - is settled by what the records hold under its id,
            // answered as the hand-over answers it, and emptied from the inbox as settled: no session is driven over an
            // answer the run has already taken, or refused. One whose fate a place keeps unread is answered so, the run let
            // go: its answer stays in the inbox, for a session that can read the run takes it (UnreadHanded).
            var weighed = handedUnder is null ? (null, null) : Weigh(layout, handedUnder, ref unread);

            if (handedUnder is not null && (unread is not null || weighed is not (null, null)))
            {
                List<string> said = [.. claimed.Lines];
                var met = unread;

                if (unread is null)
                {
                    var settled = new Offered { [handedUnder] = Task.FromResult(new FlowWeighed(FlowHandedOver.RecordedAlready)) };
                    var (unemptied, unemptiedAt) = Empty(layout, settled);
                    _ = SayUnemptied(layout, settled, unemptied, said);
                    met = PlaceMet.With(null, unemptiedAt);
                }

                // The run let go before the command answers: a place the letting go meets is said after the answer, which
                // stands, after every place met before it - emptying the inbox of the entry, or keeping its fate unread -
                // each in the order met, and an owner it could not let go in a line of its own, either way (Released). A
                // defect the answer meets as it is made leaves with both beside it (FlowRunLeaving.Answer).
                return leaving.Answer(
                    (released, left) =>
                    {
                        var (place, beside) = Released(layout, met, released);
                        said.AddRange(left);

                        return unread is not null
                            ? UnreadHanded(layout, run, answer, asked.Id, said, unread.Met, json, beside)
                            : AnswerOfWeighed(weighed, layout, run, answer, asked.Id, said, json, place, beside)!;
                    },
                    met?.Met);
            }

            // The session begins with the answer: the question it names, answered by a person through this command - under
            // the inbox entry it was handed over under, where it was, so the run weighs that entry once - and everything
            // that can run after it, in the command's one hold of the run.
            return await SessionAsync(context, layout, AnswerCommand, claimed, () => Resumed(layout, declared!, AnswerCommand), (asked.Id, answer, takes, handedUnder), interrupts, json, cancellationToken, held: leaving).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits on an answer handed to the engine running the run, under the inbox entry it was written under - on the
    /// service's clock, for as long as the engine lives, told every five minutes - until the run's questions say what
    /// became of that entry, or the engine's owner is gone: the engine it was handed to, or a session that claimed the run
    /// since, which takes the inbox as it begins - the entry is never handed over twice. An engine writes what it made of an entry before it
    /// lets its owner go, so where the owner is seen gone the entry is weighed once more, and that weighing answers: a
    /// read made before the look at the owner may have missed what the engine wrote as it left. Weighed, the command
    /// answers what the run made of it (<see cref="AnswerOfWeighed"/>); not, with the engine still running, it answers
    /// that the engine takes it at its poll; and where the run was deleted meanwhile, its entry with it, the command is refused
    /// saying so - a cancelled wait ending as cancelled - and names nothing of the run (<c>Ended</c>). A place the walk could not see past that keeps what became of the entry unread
    /// - met by the read of the run's questions, whose latest read decides - ends the wait, the command answering by it
    /// (<see cref="UnreadHanded"/>); a place or a failure no place made that a read of its owner meets ends it too, and
    /// decides only where the entry is unweighed: weighed, the run's answer stands, the owner's place said after it. Every
    /// answer over a run that stands names the inbox, a cancelled wait's among them, for the entry stands.
    /// </summary>
    /// <returns>The command's answer where it ends here; null where the owner is gone and the entry not weighed, which the command's own session takes.</returns>
    private async Task<CommandOutcome?> WaitOnHandedAsync(OrchestratorLayout layout, string run, FlowQuestionEntry asked, string answer, string entry, bool json, CancellationToken cancellationToken)
    {
        var records = new[] { new FlowRecordPath("inbox", layout.InboxFile) };

        // A place the read of what the run made of the entry meets is kept (Weigh), and ends the wait: the command answers
        // by it, its answer staying in the inbox (UnreadHanded). The latest read decides: a place an earlier read met is
        // dropped once a read gets past it.
        // What the wait's look weighed is kept too, and answers: read again after it, the questions may be held by a scanner
        // the write of that very answer drew, and an entry the run refused would be told as handed over. Read again only where
        // it weighed nothing, once no other program holds them.
        PlaceMet? unread = null;
        (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) looked = (null, null);
        (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) Weighed(bool onceFree)
        {
            unread = null;
            return Weigh(layout, entry, ref unread, onceFree);
        }

        // A place the reads of the run's owner meet - as the wait asks whether the engine lives, or as the command looks
        // whether it went - and a failure no place made there - a record that does not read, or a file this process may not
        // read - end the wait: where the entry is unweighed they keep what becomes of it unread as well, and are answered so. A
        // file another program holds that moment ends nothing: the wait looks again (FlowRunOwner.HolderOrHold).
        PlaceMet? owner = null;
        Exception? ownerUnread = null;
        var cancelledWait = false;

        try
        {
            // Waited for while the entry is unweighed and the engine it was handed to lives, for as long as that is: an
            // engine reads its inbox at every poll, and one busy past it is waited for, never answered for.
            var waited = await Waits.WhileHeldAsync(
                // The look at whether the run went raises what it meets here, which ends the wait as the owner's reads do.
                // A file of the run another program holds that moment is looked at again.
                _ => Task.FromResult(FlowRunOwner.HolderOrHold(() => (looked = Weighed(onceFree: false)) is (null, null) && unread is null && _store.Gone(layout) is null ? _owner.Holder(layout) : null)),
                _owner.Liveness(layout),
                new WaitWatch($"the engine running '{run}' to take {Named(answer)} for question '{asked.Id}'", told => _output.Info(AnswerCommand, told.Line()), Bound: null, _clock),
                cancellationToken).ConfigureAwait(false);
            cancelledWait = waited.Kind == WaitEndKind.Cancelled;
        }
        catch (Exception unseen) when (KnownCauses.Meaning(unseen) is { Defect: false, Untold: not null })
        {
            owner = PlaceMet.With(owner, unseen);
        }
        catch (Exception unseen) when (KnownCauses.Unplaced(unseen))
        {
            ownerUnread = unseen;
        }

        var weighed = looked is (null, null) ? Weighed(onceFree: true) : looked;

        // A run deleted as the command waited took the entry with it, and no session of it is left to wait on or to begin. The
        // look is the answer's (Look), handed on to its end, which looks no second time: what it met keeps the entry's fate
        // unread, as a read of the owner does, said after the answer - the cancelled wait's among them.
        var look = weighed is (null, null) && unread is null ? Look(layout) : null;

        if (look is { Gone: not null })
        {
            var went = WentHandedOver(layout, answer, asked.Id);
            return Ended(
                layout,
                AnswerCommand,
                cancelledWait
                    ? CommandOutcome.Failed(HarnessExit.Cancelled, $"waiting for the engine running '{run}' to take {Named(answer)} for question '{asked.Id}' was cancelled; {went}")
                    : CommandOutcome.Refused(went),
                json,
                looked: look);
        }

        if (cancelledWait)
        {
            var cancelled = CommandOutcome.Failed(
                HarnessExit.Cancelled,
                $"waiting for the engine running '{run}' to take {Named(answer)} for question '{asked.Id}' was cancelled; the answer stays handed over, and the engine takes it at its poll");

            return Ended(layout, AnswerCommand, cancelled, json, met: unread, records: records, looked: look);
        }

        // What the look met keeps the entry's fate unread, as a read of the owner does - one thing, the first met.
        if (look?.Unseen is { } unlooked && owner is null && ownerUnread is null)
        {
            return UnreadHanded(layout, run, answer, asked.Id, [], unlooked, json);
        }

        // The owner seen gone, what became of the entry is read after it: the last poll of the engine's session may have
        // weighed it between this command's read and its look at the owner.
        var gone = weighed is (null, null) && unread is null && owner is null && ownerUnread is null && ReadKept(() => _owner.LiveToChange(layout) is null, none: true, ref owner, ref ownerUnread);

        if (gone)
        {
            weighed = Weighed(onceFree: true);
        }

        // The run's questions are the one record of what became of the entry, and decide first: a place their latest read
        // met keeps it unread; weighed, the command answers what the run made of it, a place a read of the owner met said
        // after it; only where it is unweighed do the owner's reads decide - a place there keeps it unread, and a failure no
        // place made too, said in its own words and code.
        if (unread is { } unseenFate)
        {
            return UnreadHanded(layout, run, answer, asked.Id, [], PlaceMet.With(owner, unseenFate.Met)!.Met, json);
        }

        if (AnswerOfWeighed(weighed, layout, run, answer, asked.Id, [], json, owner) is { } settled)
        {
            return settled;
        }

        if (owner is not null || ownerUnread is not null)
        {
            return UnreadHanded(layout, run, answer, asked.Id, [], owner?.Met ?? ownerUnread!, json);
        }

        if (!gone)
        {
            var reads = new CommandOutcome(
                HarnessExit.Success,
                Handed(run, answer, asked.Id),
                [$"the engine reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and takes it while the question is open; where its session ends first, the next session of the run takes it"]);

            return Ended(layout, AnswerCommand, reads, json, records: records);
        }

        return null;
    }

    /// <summary>
    /// What the run's questions hold under the inbox entry <paramref name="entry"/>: taken, refused, or neither - and neither
    /// where they cannot be read, a place that read met kept (<see cref="SafeRead{T}(Func{T}, ref PlaceMet)"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="entry">The inbox entry's id.</param>
    /// <param name="met">What was met so far, and the place the read met after it, where it met one.</param>
    /// <param name="onceFree">Whether questions another program holds are waited for, rather than taken for unread: not in a wait's own look, which looks again.</param>
    private (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) Weigh(OrchestratorLayout layout, string entry, ref PlaceMet? met, bool onceFree = false)
        => SafeRead(() => onceFree ? _store.ReadToChange(() => _store.ReadFlowQuestions(layout)) : _store.ReadFlowQuestions(layout), ref met)?.Weighed(entry) ?? (null, null);

    /// <summary>
    /// A read a command's answer makes of the run - its owner, as a command that handed an answer over reads it, or whether
    /// the run went (<see cref="Look"/>) - that keeps what it meets (<paramref name="read"/>): a place the walk could not see
    /// past is kept (<paramref name="met"/>), and a failure no place made (<paramref name="failed"/>) - what becomes of the
    /// answer cannot be told past either, which the command answers by (<see cref="UnreadHanded"/>) - and the read taken for
    /// <paramref name="none"/>.
    /// </summary>
    /// <param name="read">The read.</param>
    /// <param name="none">What the read answers where it met something: no live owner, no deletion seen.</param>
    /// <param name="met">What was met so far, and the place the owner's read met after it, where it met one.</param>
    /// <param name="failed">The failure no place made that the owner's read met, where it met one and none was met before.</param>
    private static T ReadKept<T>(Func<T> read, T none, ref PlaceMet? met, ref Exception? failed)
    {
        try
        {
            return read();
        }
        catch (Exception unseen) when (KnownCauses.Meaning(unseen) is { Defect: false, Untold: not null })
        {
            met = PlaceMet.With(met, unseen);
            return none;
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            failed ??= unread;
            return none;
        }
    }

    /// <summary>
    /// What a command answers where what the run made of an answer it handed over cannot be read, outside any session of
    /// the run - a place the read of the run's questions met (<see cref="Weigh"/>), or a read of its owner (<see cref="ReadKept{T}"/>): the answer handed over, staying in the
    /// inbox for the next session of the run to take (<see cref="StaysHandedOver"/>), the questions and the inbox named - or,
    /// over a run deleted since, gone with it (<see cref="WentHandedOver"/>), nothing of the run named (<c>Ended</c>) - and
    /// the place said after it, which ends the command 13 (<see cref="KnownCauses.AfterTheEnd"/>) - never the bare place,
    /// which says nothing of the answer. A failure no place made that kept it unread is said in its own words, in a line of
    /// its own, and ends the command in its own code (<see cref="KnownCauses.UnplacedCode"/>); a place the lines said
    /// already - a refused claim's, in its refusal's words (<paramref name="saidAt"/>) - is the first met, said once, the
    /// command ending 13, every other place met said after the answer.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="said">What the command said before: a dead owner it reclaimed, or the refusal of its claim where no session of the run could begin.</param>
    /// <param name="kept">
    /// What kept what the run made of it unread, the one thing that did: the places met, in the order met - each bare, or
    /// carried by a refusal - or the failure no place made.
    /// </param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="beside">What the command's letting go of the run met that the answer says beside its end (<see cref="Released"/>); null where there is none.</param>
    /// <param name="saidAt">The place <paramref name="said"/> says already, the first met; null where it says none.</param>
    private CommandOutcome UnreadHanded(OrchestratorLayout layout, string run, string answer, string question, IReadOnlyList<string> said, Exception kept, bool json, LetGoBeside? beside = null, PlaceMet? saidAt = null)
    {
        ArgumentNullException.ThrowIfNull(kept);

        // What kept it unread is one thing: a place - bare, or carried by a refusal - or a failure no place made, never
        // both and never neither.
        var unread = PlaceMet.Of(kept);
        var unseen = unread is null ? kept : null;
        FlowRecordPath[] records = [new("questions", layout.QuestionsFile), new("inbox", layout.InboxFile)];
        var code = saidAt is not null ? HarnessExit.Refused
            : unseen is null ? HarnessExit.Success
            : KnownCauses.UnplacedCode(unseen);
        var handed = new CommandOutcome(code, Handed(run, answer, question), said);

        // Where the answer is - gone with the run, or staying in its inbox - is said as the end's one look at the run finds it,
        // which says after the answer only what it met beyond what kept the fate unread, said already (RunLook.Beyond).
        return Ended(
            layout,
            AnswerCommand,
            handed,
            json,
            met: unread,
            beside: beside,
            said: saidAt,
            records: records,
            looked: Look(layout).Beyond(kept),
            after: gone => new(
                [
                    $"what the run made of it could not be read: {(gone ? WentHandedOver(layout, answer, question) : StaysHandedOver(layout, answer, question))}",
                    .. unseen is null ? Array.Empty<string>() : [ReportText.Sentence(unseen.Message)],
                ],
                null));
    }

    /// <summary>
    /// Hands what a person gave to the run as <paramref name="handing"/> does - an answer or an amendment, through the run's
    /// inbox or its record of updates, the store's work on the run's records alone: refused where that cannot be done, never
    /// raised past the command's answer, in the code it means and words that say nothing was handed over
    /// (<see cref="KnownCauses.InOtherWords"/>) - a place the walk could not see past in the refusal of it - its line in the run's log.
    /// Only a refusal of the run's records is said as gone over a run deleted since the command read it, nothing of it named;
    /// a write's failure keeps its code and words (<see cref="RunEnd.Met"/>). Whether an engine runs the run is looked at by
    /// the caller, apart from it: an owner's refusal is no refusal of the run's records.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command.</param>
    /// <param name="handing">What hands it over: the store's work on the run's records, and nothing else.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <returns>The command's answer where nothing was handed over; null where it was.</returns>
    private CommandOutcome? HandOver(OrchestratorLayout layout, string command, Action handing, bool json)
    {
        try
        {
            handing();
            return null;
        }
        catch (Exception unhanded) when (KnownCauses.UnplacedOrPlace(unhanded))
        {
            var refused = KnownCauses.InOtherWords(unhanded, why => $"run '{layout.Name}': nothing was handed over: {why}");
            return NothingAsked(layout, command, RunEnd.Met(refused, unhanded), json, said: PlaceMet.Of(refused));
        }
    }

    /// <summary>
    /// The one look of a command's answer at whether the run it read went since - deleted, or another made by its name
    /// (<see cref="OrchestrationStore.Gone"/>) - for a command that says what became of what it asked or handed over: what
    /// the look meets looking for the record and its deletion's mark is kept (<see cref="ReadKept{T}"/>), never raised past the
    /// answer nor read as no deletion seen - a place it could not see past, or a failure no place made, the record's look that
    /// could not be made in a file failure's code; a record there that cannot be read stands, by that look's own rule, unless
    /// its deletion's mark is down.
    /// The answer then reads the run as one that stands - whose records it names - and says what the look met after its own
    /// words (<c>Ended</c>, <see cref="KnownCauses.MetOnTheWayOut"/>): a place 13, a failure no place made its own code.
    /// </summary>
    /// <param name="layout">The run's layout, as the command read it.</param>
    private RunLook Look(OrchestratorLayout layout)
    {
        PlaceMet? place = null;
        Exception? failed = null;
        var gone = ReadKept<string?>(() => _store.Gone(layout), none: null, ref place, ref failed);

        return new(gone, place?.Met ?? failed);
    }

    /// <summary>
    /// What a command's look at whether the run it read went found (<see cref="Look"/>): made once and handed on to every
    /// part of the answer that would look again - what holds of a request (<see cref="StopAskedHolds"/>) and the end
    /// (<c>Ended</c>) - so what it met is said once, after the answer.
    /// </summary>
    /// <param name="Gone">Why the run no longer stands; null where it stands, or the look met something.</param>
    /// <param name="Unseen">What the look met - a place, or a failure no place made - for the answer to say after its own words; null where it met nothing.</param>
    private sealed record RunLook(string? Gone, Exception? Unseen)
    {
        /// <summary>The look, less what an answer said already of what the look met in its own words (<see cref="KnownCauses.Unsaid"/>).</summary>
        /// <param name="said">What the answer said already.</param>
        public RunLook Beyond(Exception said)
            => Unseen is null ? this : this with { Unseen = KnownCauses.Unsaid([said], [Unseen]) };
    }

    /// <summary>
    /// The definition the run the command read began with, held to that run where it would be said
    /// (<see cref="OrchestratorLayout.Made"/>): where it is not there, or does not read, and the run was deleted, or another
    /// made by its name, before or as it was read, why the run no longer stands - never another run's file refused - and
    /// otherwise the definition, null where it is not there, one that does not read refused as the store refuses it
    /// (<see cref="OrchestrationStore.ReadDefinition"/>). A definition read goes on to what holds it to the run: a refusal
    /// in its words, said through the one refusal end (<c>Ended</c>), the claim of a session (<see cref="FlowSessions.ClaimAsync"/>) or a write
    /// through the door (<see cref="OrchestrationStore.IntoStanding"/>). The read of it every command that goes on with the
    /// run makes before its claim, where a refusal in its words is said, made once no other program holds the file
    /// (<see cref="OrchestrationStore.ReadToChange{T}"/>); a read after the claim is held to the run by the
    /// claim itself.
    /// </summary>
    /// <param name="layout">The run's layout, as the command read it.</param>
    private (WorkflowDefinition? Frozen, string? Gone) DefinitionOf(OrchestratorLayout layout)
        => _store.OfTheRun(layout, () => _store.ReadToChange(() => _store.ReadDefinition(layout)));

    /// <summary>
    /// The definition the run the command read began with, or why it cannot be read (<see cref="OrchestrationStore.ReadDefinitionOrWhy"/>),
    /// held to that run as <see cref="DefinitionOf"/> holds it (<see cref="OrchestrationStore.OfTheRun{T}"/>): where it is not there, or does not
    /// read, over a run deleted, or made again by its name, before or as it was read, why the run no longer stands - never
    /// the other run's file said - and otherwise the definition, or why it is not read, as the store tells it. The one read
    /// of the definition a report's reader makes (the read verb, the analysis): the report is built from this same read
    /// (<see cref="SourceOf"/>), so what is refused and what is reported are never two reads that differ.
    /// </summary>
    /// <param name="layout">The run's layout, as the command read it.</param>
    private (WorkflowDefinition? Definition, StoreUnread? Why, string? Gone) DefinitionOrWhyOf(OrchestratorLayout layout)
    {
        StoreUnread? why = null;
        var (definition, gone) = _store.OfTheRun(layout, () =>
        {
            var (read, unread) = _store.ReadDefinitionOrWhy(layout);
            why = unread;
            return read;
        });

        return (definition, gone is null ? why : null, gone);
    }

    /// <summary>Holds a changed answer to the engine running the run, under an id of its own, and returns: the engine takes it at its poll, within the set's window as from the moment stamped here.</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="set">The set the answer changes.</param>
    /// <param name="answer">The new answer, spelled as the set's options spell it.</param>
    /// <param name="text">The text given with it, where the answer takes one.</param>
    /// <param name="unmasked">Why no mask could be built for the text; null where one was, or none was needed.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    private CommandOutcome HandChangeOver(OrchestratorLayout layout, string run, FlowQuestionEntry set, string answer, string? text, string? unmasked, bool json)
    {
        // Swept inside the inbox's section, once its read has passed and right before it is written (Swept).
        if (HandOver(layout, AnswerCommand, () => _store.AddToInbox(layout, new FlowInboxAnswer(FlowInboxAnswer.NewId(), set.Id, answer, _clock.GetUtcNow(), text, Again: true), () => Swept(layout, AnswerCommand)), json) is { } notHanded)
        {
            return notHanded;
        }

        SayUnmasked(AnswerCommand, unmasked);

        var handed = new CommandOutcome(
            HarnessExit.Success,
            $"handed '{answer}' to change the answer of question '{set.Id}' to the engine running '{run}'",
            [$"the engine reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and takes it while the set is still the last a person answered and inside its window; where its session ends first, the next session of the run takes it"]);

        return Ended(layout, AnswerCommand, handed, json, records: [new FlowRecordPath("inbox", layout.InboxFile)]);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> AmendAsync(string startDirectory, string run, string? text, string? textFile, bool json, string? item = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        if (text is not null && textFile is not null)
        {
            return CommandOutcome.Usage("the amendment is given two ways, as the command's own argument and as --file; give one");
        }

        if (textFile is not null)
        {
            var (read, problem) = FlowInputs.TextOf(_fileSystem, startDirectory, textFile, "--file");

            if (problem is not null)
            {
                return CommandOutcome.Usage(problem);
            }

            text = read;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return CommandOutcome.Usage("the amendment is empty; give one, as the command's own argument or in a file named by --file");
        }

        var (refused, context, layout) = await LoadAsync(startDirectory, run, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        var (definitionRead, definitionGone) = DefinitionOf(layout);

        if (definitionGone is not null)
        {
            return Refuse(layout, AmendCommand, definitionGone, json);
        }

        // A definition not there is a refusal in the words of the run's records, said through the one refusal end as every
        // other is - its line in the run's log, the command's own document - never raised past the command.
        if (definitionRead is not { } definition)
        {
            return Refuse(layout, AmendCommand, NoDefinition(layout), json);
        }

        if (definition.Amend is not { Input: not null })
        {
            return Refuse(layout, AmendCommand, $"orchestrator '{definition.Name}' takes no amended request: its amend names no input", json);
        }

        // The run's state and updates, which the gates weigh the amendment against: a refusal in their words - not there, or
        // not read - is of the run the command read, so it is said through the one refusal end, which says it as gone where
        // that run no longer stands (Ended). A state that does not read is the state's own failure, raised by its one maker
        // as every reader of it inside the run's section raises it (FlowStateFailedException.Raised): said once, and read no
        // second time for the answer; the updates' failure is theirs.
        FlowFile? flow;
        FlowUpdatesFile? updates;

        try
        {
            try
            {
                flow = _store.ReadToChange(() => _store.ReadFlow(layout));
            }
            catch (Exception unread) when (KnownCauses.Unplaced(unread))
            {
                throw FlowStateFailedException.Raised(unread);
            }

            updates = flow is null ? null : _store.ReadToChange(() => _store.ReadFlowUpdates(layout));
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return NothingAsked(layout, AmendCommand, RunEnd.OfItsRecords(new CommandOutcome(unread.ExitCode, unread.Message)), json, said: PlaceMet.Of(unread), stateFailed: unread.InnerException is FlowStateFailedException);
        }

        if (flow is null)
        {
            return Refuse(layout, AmendCommand, $"'{layout.FlowFile}' is not there, so run '{layout.Name}' holds no state to weigh an amendment against", json);
        }

        // The gates every change passes, read of the run as it stands; nothing is recorded for one they refuse. The run's
        // state held to its definition is a refusal in the words of the run's records where it is not - a record naming no
        // step of it, or in a shape only a release older than 0.7.0 wrote - said through the one refusal end as every other
        // is, never raised past the command.
        FlowPlaced placed;

        try
        {
            placed = FlowPlaced.Of(flow, definition, layout);
        }
        catch (HarnessException misplaced) when (misplaced.ExitCode == HarnessExit.Refused)
        {
            return Refuse(layout, AmendCommand, misplaced.Message, json);
        }

        FlowDisagreement? disagreement = null;

        if (item is not null)
        {
            // The work item is found before anything is handed over: a name that is none, or several, is refused with the names.
            var (named, unnamed) = FlowNamedItems.Of(flow, FlowItems.Of(flow)).Find(item);

            if (named is null)
            {
                return NothingAsked(layout, AmendCommand, RunEnd.OfItsRecords(CommandOutcome.Usage(unnamed!)), json);
            }

            disagreement = new FlowDisagreement(named.Name, named.Item is null ? null : named.Spelling);
        }

        if (FlowUpdateGates.Refused(placed, updates, FlowUpdateCauses.Amendment) is { } gate)
        {
            return Refuse(layout, AmendCommand, gate, json);
        }

        // Where an engine is running the run, the amendment is handed to it and the command returns: it lands in the
        // inbox under an id of its own, the engine weighs it against the same gates at its poll, and no second engine
        // is started. An engine whose session ends before it took it leaves it there, and the next session takes it.
        // Where none is, the amendment is recorded queued, and taken first when the run is next gone on with. Which of
        // the two is decided in the repository's one section, where every session claims the run: an engine that starts
        // meanwhile claims the run either before - and the amendment is handed to it - or after the entry is written,
        // and reads it then; never between, where it would go on with the run's updates and never read the entry.
        var given = _clock.GetUtcNow();
        AmendmentPut? put = null;

        // The words as every record of the run keeps them, whichever of the two holds them.
        var (mask, unmasked, _) = MaskOf(context!);
        text = mask?.Redact(text) ?? text;

        // Whether an engine runs the run is looked at in the section too, apart from what is handed, as a pause or a stop
        // looks (EngineOf): an owner that does not read refuses the amendment through the one end of it (OwnerRefused), kept
        // over a run gone since, for an owner's refusal is none of the run's records (RunEnd). What the section did is its
        // one typed answer, each of the three ends read from it alone.
        if (HandOver(
            layout,
            AmendCommand,
            () => put = _sessions.AcrossRuns<AmendmentPut>(context!.Layout, () =>
            {
                RunOwner? live;

                try
                {
                    live = _owner.Live(layout);
                }
                catch (Exception unseen) when (KnownCauses.UnplacedOrPlace(unseen))
                {
                    return new AmendmentPut.OwnerUnseen(unseen);
                }

                // Every refusal of the amendment has passed, the look at its owner's last: swept inside the inbox's or the
                // updates' section once its read has passed, right before it is handed or recorded (Swept).
                if (live is not null)
                {
                    _store.AddAmendmentToInbox(layout, new FlowInboxAmendment(FlowInboxAmendment.NewId(), text, given, AmendCommand, disagreement), () => Swept(layout, AmendCommand));
                    return new AmendmentPut.Handed();
                }

                return new AmendmentPut.Recorded(_store.AddUpdate(
                    layout,
                    given,
                    id => new FlowUpdateEntry(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, given, Amendment: text, Through: AmendCommand, Disagreement: disagreement),
                    () => Swept(layout, AmendCommand)));
            }),
            json) is { } notHanded)
        {
            return notHanded;
        }

        if (put is AmendmentPut.OwnerUnseen { Unseen: var ownerUnseen })
        {
            return OwnerRefused(layout, AmendCommand, ownerUnseen, "nothing was handed over", json);
        }

        SayUnmasked(AmendCommand, unmasked);

        if (put is not AmendmentPut.Recorded { Entry: var entry })
        {
            var handed = new CommandOutcome(
                HarnessExit.Success,
                $"handed the amendment to the engine running '{run}'",
                [$"the engine reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and takes it where the run can carry it; where its session ends first, the next session of the run takes it", .. HowJudged()]);

            return Ended(layout, AmendCommand, handed, json, records: [new FlowRecordPath("inbox", layout.InboxFile)]);
        }

        // No engine runs the run: the amendment is recorded, and taken first when the run is next gone on with - by
        // resume-orchestrator or by an answer. The command starts nothing, and says so.
        var recorded = new CommandOutcome(
            HarnessExit.Success,
            $"the amendment is recorded as update {entry.Id} of run '{run}', and is taken first when the run is next gone on with",
            ["this command starts nothing; resume-orchestrator, or an answer, takes it before anything else runs", .. HowJudged()]);

        return Ended(layout, AmendCommand, recorded, json, records: [new FlowRecordPath("updates", layout.UpdatesFile)]);

        // What becomes of a disagreement with a work item, where the workflow judges one.
        IReadOnlyList<string> HowJudged()
            => disagreement is null || definition.Amend.Judged is null ? []
                : [$"your way for work item '{disagreement.Item}' is judged first, against its code: where it holds the item is done your way, and where it does not, or is not clear, the item goes on as it is and the run asks you, saying why"];
    }

    /// <summary>
    /// What an amendment's section did - the one answer of it, each end of the command read from it alone: handed to the
    /// live engine through its inbox, recorded queued as a plan update, or nothing, the look at whether an engine runs the
    /// run having met an owner that does not read.
    /// </summary>
    private abstract record AmendmentPut
    {
        /// <summary>Handed to the live engine through its inbox.</summary>
        public sealed record Handed : AmendmentPut;

        /// <summary>Recorded queued, no engine running the run.</summary>
        /// <param name="Entry">The plan update recorded.</param>
        public sealed record Recorded(FlowUpdateEntry Entry) : AmendmentPut;

        /// <summary>Nothing handed: the run's owner could not be read.</summary>
        /// <param name="Unseen">What the look at the owner met.</param>
        public sealed record OwnerUnseen(Exception Unseen) : AmendmentPut;
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> PauseAsync(string startDirectory, string run, bool all, bool json, CancellationToken cancellationToken = default)
    {
        var (refused, _, layout) = await LoadAsync(startDirectory, run, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        if (EngineOf(layout, PauseCommand, json, out _) is { } noEngine)
        {
            return noEngine;
        }

        // A pause asked of the engine from any terminal on the machine: written under the run's own section - joined to a
        // request asked there before, never written over it, what became of that one said (FlowStopAsked.Joined) - read by
        // the engine at its poll, and waited for here until the pause is complete. A pause recorded before this one was asked
        // - the last session's, still in the state a new session has not written yet - is not this one's.
        var asked = Whole(_clock.GetUtcNow());
        var mine = FlowStopFile.Asked(new FlowStopPause(all, asked), stop: null);

        // Swept inside the ask's section, once stop.json and the state have read, right before it is asked (Ask).
        if (Ask(layout, PauseCommand, mine, json) is { } notAsked)
        {
            return notAsked;
        }

        // Each look read whole, or the wait answered by what kept it from reading (PauseLooked). A file of the run another
        // program holds that moment is one more state to look at again, at this wait's own cadence, said as it is met and while it
        // lasts, naming the file: nothing is known of the pause until it is read.
        var holds = new HoldsSaid(new WaitWatch($"the pause of run '{run}'", told => _output.Info(PauseCommand, told.Line()), Bound: null, _clock));

        while (true)
        {
            var (answer, heldFile) = PauseLooked(layout, mine, asked, json);

            if (answer is not null)
            {
                return answer;
            }

            holds.Looked(heldFile);

            try
            {
                await Task.Delay(_timings.WatchEvery, _clock, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // What became of the pause is looked at once - stop.json, the run's state and whether its engine lives - and
                // decided by its identity by the one owner (FlowStopAsked.Fate): staying asked, kept joined with another's,
                // handed on to a session and to whom, closed by the run's done end, taken back by --now, acted on or taken by
                // the engine - said as that look shows it, never taken for asked still.
                PlaceMet? met = null;
                StateRead? state = null;
                var cancelLook = Look(layout);
                var stands = StopAskedHolds(layout, "the pause", mine, left: false, untaken: null, cancelLook, ref met, ref state).Explained;
                var cancelled = CommandOutcome.Failed(HarnessExit.Cancelled, $"waiting for the pause of '{run}' was cancelled; {stands}");

                return Ended(layout, PauseCommand, cancelled, json, met: met, state: state, records: [new FlowRecordPath("stop", layout.StopFile)], looked: cancelLook);
            }
        }
    }

    /// <summary>
    /// One look of a pause's wait at how the run stands - its facts, whether the pause was taken, whether its engine lives - and
    /// the command's answer where the look ends the wait: the pause complete, the engine gone, the run gone, or what kept the look
    /// from reading, never raised past what became of the pause (<see cref="WaitUnread"/>). The facts alone, at every look: no
    /// step of the run is read for a pause still to come. They are handed on to the answer, which reads them no second time
    /// (<see cref="StateRead"/>) - nor does the answer of an engine that left, which reads them once for itself
    /// (<see cref="EngineLeft"/>). A look kept from reading by another program's hold on a file, and by nothing else
    /// (<see cref="FileHeld.Among"/>), ends nothing: the file is handed back for the wait to say, and to look at again.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="mine">The pause the command asked.</param>
    /// <param name="asked">When it was asked: a pause recorded before - the last session's, still in the state a new session has not written yet - is not this one's.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <returns>The answer, and else the file another program holds; neither where the pause is still to come.</returns>
    private (CommandOutcome? Answer, FileHeld? Held) PauseLooked(OrchestratorLayout layout, FlowStopFile mine, DateTimeOffset asked, bool json)
    {
        // A run deleted as the command waited is no run to read, nor another made since by its name: what became of the pause is
        // said at once (EngineLeft). A look that met something could not tell how the run stands, as a read that meets something
        // cannot, and is answered so (WaitUnread).
        var look = Look(layout);

        if (look.Gone is not null)
        {
            return (EngineLeft(layout, PauseCommand, mine, json), null);
        }

        if (look.Unseen is { } unlooked)
        {
            return Kept(unlooked, null);
        }

        FlowState? flow;

        try
        {
            flow = _store.ReadFlowState(layout);
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            return Kept(unread, StateRead.Said);
        }

        bool paused;
        bool left;

        try
        {
            paused = _fileSystem.KindOf(layout.StopFile) == PathKind.None
                && flow?.Pause is { CompletedAt: not null } pause && (pause.At >= asked || flow.Status == nameof(FlowRunStatus.Running));
            left = !paused && _owner.Live(layout) is null;
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            return Kept(unread, StateRead.Read(flow));
        }

        return (paused ? Paused(layout, flow!, json, said: []) : left ? EngineLeft(layout, PauseCommand, mine, json) : null, null);

        (CommandOutcome? Answer, FileHeld? Held) Kept(Exception unread, StateRead? state)
            => FileHeld.Among(unread) is { } held ? (null, held) : (WaitUnread(layout, PauseCommand, mine, unread, json, state), null);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> StopAsync(string startDirectory, string run, bool now, bool json, CancellationToken cancellationToken = default)
    {
        var (refused, _, layout) = await LoadAsync(startDirectory, run, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        if (EngineOf(layout, StopCommand, json, out var held) is { } noEngine)
        {
            return noEngine;
        }

        if (now)
        {
            return await EndNowAsync(layout, held!, json, cancellationToken).ConfigureAwait(false);
        }

        var mine = FlowStopFile.Asked(pause: null, new FlowStopStop(Whole(_clock.GetUtcNow())));

        // Swept inside the ask's section, once stop.json and the state have read, right before it is asked (Ask); --now
        // sweeps once the engine is ended.
        if (Ask(layout, StopCommand, mine, json) is { } notAsked)
        {
            return notAsked;
        }

        // Waited for while the engine lives, for as long as it takes to stop where it stands - told every five minutes,
        // naming it - and never refused for how long that is: --now is the person's hard stop. The command's own
        // cancellation ends the wait, and what became of the stop is looked at once and decided by its identity by the one
        // owner (FlowStopAsked.Fate) - asked still, kept joined, handed on to a session, closed by the run's done end, taken
        // back by --now, acted on or taken by the engine - and said as that look shows it, never taken back: it is the
        // engine's to take.
        // Each look at the engine's owner read whole, or the wait answered by what kept it from reading (WaitUnread): never
        // raised past what became of the stop.
        WaitEnd<bool> waited;

        try
        {
            waited = await Waits.WhileHeldAsync(
                // The look at whether the run went raises what it meets here, which ends the wait as the owner's reads do.
                // A file of the run another program holds that moment is looked at again, the wait saying so.
                _ => Task.FromResult(FlowRunOwner.HolderOrHold(() => _store.Gone(layout) is not null ? null : _owner.Holder(layout))),
                _owner.Liveness(layout),
                new WaitWatch($"run '{run}' to stop", told => _output.Info(StopCommand, told.Line()), Bound: null, _clock),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            return WaitUnread(layout, StopCommand, mine, unread, json, state: null);
        }

        if (waited.Kind == WaitEndKind.Cancelled)
        {
            // What became of the stop is looked at once and decided by the one owner, as the pause's is, never taken for asked still.
            PlaceMet? met = null;
            StateRead? state = null;
            var look = Look(layout);
            var holds = StopAskedHolds(layout, "the stop", mine, left: false, untaken: null, look, ref met, ref state).Explained;
            var cancelled = CommandOutcome.Failed(HarnessExit.Cancelled, $"waiting for run '{run}' to stop was cancelled; {holds}");

            return Ended(
                layout,
                StopCommand,
                cancelled,
                json,
                met: met,
                state: state,
                records: [new FlowRecordPath("stop", layout.StopFile)],
                advice: [$"{StopCommand} {run} --now ends its process where it stands"],
                looked: look);
        }

        return EngineLeft(layout, StopCommand, mine, json);
    }

    /// <summary>
    /// The run's live engine, as a pause or a stop reads it before it asks anything (<paramref name="held"/>): refused where
    /// none is live - there is nothing to ask - and, where its owner could not be read, refused for it before anything is
    /// asked, never raised past the command's answer, in the code it means and words that say nothing was asked
    /// (<see cref="KnownCauses.InOtherWords"/>): a failure no place made in its own code, a place the walk could not see past
    /// in the refusal of it (<see cref="KnownCauses.Refusal"/>, <see cref="HarnessExit.Refused"/>) - its records named, its
    /// line in the run's log, and a request the run's done end closed said after it (<see cref="NothingAsked"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command asking.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="held">The live engine; null where none is, or it could not be read.</param>
    /// <returns>The command's answer where it asks nothing; null where an engine lives.</returns>
    private CommandOutcome? EngineOf(OrchestratorLayout layout, string command, bool json, out RunOwner? held)
    {
        var what = command == PauseCommand ? "pause" : "stop";

        return LiveOf(layout, command, $"nothing was asked to {what}", json, out held) is { } unread ? unread
            : held is null ? NothingAsked(layout, command, CommandOutcome.Refused($"run '{layout.Name}' is not being run by an engine: there is nothing to {what}"), json)
            : null;
    }

    /// <summary>
    /// The run's live engine, as a command looks before it asks, answers or hands anything (<paramref name="held"/>), once no
    /// other program holds its owner's file (<see cref="FlowRunOwner.LiveToChange"/>): where its owner could not be read, the
    /// command refused for it before anything is done, through the one end of it (<see cref="OwnerRefused"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command looking.</param>
    /// <param name="undone">What was not done, as the refusal says it.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="held">The live engine; null where none is, or it could not be read.</param>
    /// <returns>The command's answer where its owner could not be read; null where the look was made.</returns>
    private CommandOutcome? LiveOf(OrchestratorLayout layout, string command, string undone, bool json, out RunOwner? held)
    {
        try
        {
            held = _owner.LiveToChange(layout);
            return null;
        }
        catch (Exception unseen) when (KnownCauses.UnplacedOrPlace(unseen))
        {
            held = null;
            return OwnerRefused(layout, command, unseen, undone, json);
        }
    }

    /// <summary>
    /// The one end of a command whose look at whether an engine runs the run met <paramref name="unseen"/> - its owner not
    /// read - before anything was done: refused in the one wording of it (<see cref="OwnerUnread"/>), an owner's refusal
    /// kept in its words over a run gone since, never the run's records' (<see cref="RunEnd"/>) - its place said, its
    /// records named, its line in the run's log, and a request the run's done end closed said after it
    /// (<see cref="NothingAsked"/>). Every command that looks ends here: a pause, a stop, an answer, an amendment.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command looking.</param>
    /// <param name="unseen">What the look met.</param>
    /// <param name="undone">What was not done, as the refusal says it.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    private CommandOutcome OwnerRefused(OrchestratorLayout layout, string command, Exception unseen, string undone, bool json)
    {
        var unread = OwnerUnread(layout, unseen, undone);
        return NothingAsked(layout, command, new CommandOutcome(unread.ExitCode, unread.Message), json, said: PlaceMet.Of(unread));
    }

    /// <summary>
    /// The refusal of a command whose look at whether an engine runs the run met <paramref name="unseen"/> - its owner not
    /// read - in the code it means and words that say so and what was not done (<see cref="KnownCauses.InOtherWords"/>): a
    /// failure no place made in its own code, a place the walk could not see past in the refusal of it. An owner's refusal,
    /// no refusal of the run's records (<see cref="RunEnd"/>); the one wording of it, for every command that looks.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="unseen">What the look met.</param>
    /// <param name="undone">What was not done, as the refusal says it.</param>
    private static HarnessException OwnerUnread(OrchestratorLayout layout, Exception unseen, string undone)
        => KnownCauses.InOtherWords(unseen, why => $"run '{layout.Name}': whether an engine runs it could not be read, so {undone}: {why}");

    /// <summary>
    /// A pause, a stop or an answer refused before it asked or answered anything of the run - no engine to ask, its owner not
    /// to be read, what is asked there not to be read or joined, nothing for the answer to answer - in the run's log and its
    /// document, the pause or the stop the run's done
    /// end closed (<see cref="FlowState.Closed"/>) said after the refusal's own words, where its state holds one and the run
    /// stands done (<see cref="FlowRequestsHeld.Done"/>): the next of these commands a person gives over a done run says what
    /// became of a request whose wait ended before that end could tell it (<see cref="FlowStopAsked.Closed"/>) - never over a
    /// run a later session drove on and left paused or stopped, where the closure, history the state carries, is not of the
    /// run as it stands. The state is read once, for both, and handed on to the document
    /// (<see cref="StateRead"/>) - never where the refusal is the state's own failure, which it says once; a place that read
    /// meets is said after the answer, which stands - after the place the refusal says itself, the first met, where it says
    /// one.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command refused.</param>
    /// <param name="refused">The refusal, and whether it is worded from the run's own records, as its maker decided (<see cref="RunEnd"/>).</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="said">The place the refusal says itself; null where it says none.</param>
    /// <param name="stateFailed">Whether the refusal is the run's state's failure, which it says: the state is read no second time, and its failure said once.</param>
    private CommandOutcome NothingAsked(OrchestratorLayout layout, string command, RunEnd refused, bool json, PlaceMet? said = null, bool stateFailed = false)
        => stateFailed
            ? Ended(layout, command, refused, json, said: said, state: StateRead.Said)
            : Ended(layout, command, refused, json, said: said, closing: true);

    /// <summary>
    /// Asks <paramref name="mine"/> of the run's engine through <c>stop.json</c>, under the run's own section - joined to a
    /// request asked there before, never written over it, what became of that one said (<see cref="FlowStopAsked.Joined"/>).
    /// A request there that does not read is never written over, and none is asked where the run's state - read on every
    /// ask, to tell a copy from a request asked anew (<see cref="OrchestrationStore.AskStopFile"/>) - does not read, for no
    /// reader could weigh it: the command is refused for either before anything is asked, never raised past its answer, in
    /// the code it means and words that say nothing was asked (<see cref="KnownCauses.InOtherWords"/>) - a place the walk
    /// could not see past in the refusal of it - its records named, its line in the run's log, the state's failure said once.
    /// What the run's steps left running is swept inside the ask's section once both reads have passed and right before the
    /// request is written (<see cref="Swept"/>), so a refused ask ends nothing.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command asking.</param>
    /// <param name="mine">The request.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <returns>The command's answer where nothing was asked; null where the request is asked.</returns>
    private CommandOutcome? Ask(OrchestratorLayout layout, string command, FlowStopFile mine, bool json)
    {
        FlowStopFile? before;

        try
        {
            before = _store.AskStopFile(layout, mine, () => Swept(layout, command));
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            // The failure's own words say what failed - the read of what is asked there, of the run's state, or the write of
            // the request - and a done run's closed request is said after them, as every refusal over it says it
            // (NothingAsked): a state that could not be read is said once, by the refusal, and read no second time.
            // Over a run deleted since the command read it, a refusal in the words of its records is said as a run that is
            // not there, nothing of it named, and a write's failure keeps its code and words (RunEnd.Met, Ended).
            var refused = KnownCauses.InOtherWords(unread, why => $"run '{layout.Name}': nothing was asked to {(mine.Stop is not null ? "stop" : "pause")}: {why}");

            return NothingAsked(layout, command, RunEnd.Met(refused, unread), json, said: PlaceMet.Of(refused), stateFailed: unread.InnerException is FlowStateFailedException);
        }

        if (before is not null)
        {
            _output.Info(command, FlowStopAsked.Joined(mine, before));
        }

        return null;
    }

    /// <inheritdoc/>
    public Task<CommandOutcome> AskStatusAsync(string startDirectory, string run, bool json, CancellationToken cancellationToken = default)
        => AskAsync(startDirectory, run, question: null, json, cancellationToken);

    /// <inheritdoc/>
    public async Task<CommandOutcome> ReadReportAsync(string startDirectory, string run, IReadOnlyList<string>? steps = null, string? by = null, int? top = null, bool json = false, bool markdown = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        if (OrchestrationRules.NameProblem(run) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        if (by is not null && !FlowRunReport.Groupings.Contains(by, StringComparer.Ordinal))
        {
            return CommandOutcome.Usage($"--by takes {string.Join(", ", FlowRunReport.Groupings.Select(grouping => $"'{grouping}'"))}, not '{by}'");
        }

        if (top < FlowReportThresholds.LeastTop)
        {
            return CommandOutcome.Usage($"--top takes how many of the signal lists to name, from {FlowReportThresholds.LeastTop.ToString(System.Globalization.CultureInfo.InvariantCulture)}, not '{top?.ToString(System.Globalization.CultureInfo.InvariantCulture)}'");
        }

        // The command only reads: the report is built from the records as they stand, and nothing is written - not
        // even the report the session's end writes, which this answers as the same builder would.
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);

        // As the run whose record was read: its records are held to it, one not there or not read over a run gone since
        // refused as gone (OrchestrationStore.OfTheRun) - those its report is built from as one read, looked at once after it
        // (OrchestrationStore.RecordsOfTheRun) - never in that run's words.
        if (_store.ReadStanding(OrchestratorLayout.Of(context.Layout, run)) is not { Layout: var layout })
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        // The run's state is read with what its engine is doing, by the one path every reader of the two takes, held to the
        // run read (OrchestratorService.EngineHeld).
        if (OrchestratorService.EngineHeld(_store, _owner, layout, out var stateGone) is not { } read)
        {
            return CommandOutcome.Refused(stateGone ?? $"run '{run}' holds no '{layout.FlowFile}' to report on");
        }

        var (flow, engine) = read;

        // A row asked of an instance the run does not hold is refused, named: an empty table would say the run ran none.
        // Each is read by the one reading of --steps (FlowStepsNamed).
        var asked = steps is { Count: > 0 } ? FlowStepsNamed.Of(flow, FlowInstanceTree.Of(flow), steps) : null;
        var wanted = asked?.Held;

        // The names are checked against the state as it was read, so the run is looked at once after it, as every read of
        // the report is (OrchestrationStore.Gone, the look RecordsOfTheRun makes): one deleted, or made again by its name
        // and started, as its state was read is refused as gone (13), never named a step the other run does not hold. A look
        // that met something reads the run as it was read, what it met said after the usage error (Look).
        if (asked is { Unknown.Count: > 0 })
        {
            var look = Look(layout);
            var unheld = CommandOutcome.Usage(asked.Refusal(run));

            return look.Gone is { } stepsGone ? CommandOutcome.Refused(stepsGone)
                : look.Unseen is { } unlooked ? KnownCauses.MetOnTheWayOut(unheld, unlooked)
                : unheld;
        }

        var (definition, definitionWhy, definitionGone) = DefinitionOrWhyOf(layout);
        var (source, sourceGone) = definitionGone is null
            ? _store.RecordsOfTheRun(layout, () => SourceOf(layout, flow, engine, (definition, definitionWhy), FlowReportThresholds.Of(context.Config, top), by, wanted))
            : (null, definitionGone);

        if (sourceGone is not null)
        {
            return CommandOutcome.Refused(sourceGone);
        }

        var report = FlowRunReport.Of(source!);

        if (json)
        {
            return CommandOutcome.Ok($"the report of run '{run}'")
                with { Data = [FlowReports.ReportDocument($"the report of run '{run}'", report)], Quiet = true };
        }

        var text = markdown ? FlowRunReport.Markdown(report) : FlowRunReport.Text(report);
        return CommandOutcome.Ok(text);
    }

    /// <summary>
    /// A run's records as they stand, for its report - the one place the read verb, the analysis and the session's end
    /// read them: its state, questions, updates, events (a torn last line said in its notes), its item agents' closure
    /// ledgers, the issues it owed a later round, its frozen definition, its record of affected tests and each test step's
    /// proof of who broke its red tests - the last three each read as itself or why it cannot be read, so the report says
    /// which it was rather than the read refusing the whole report; a ledger, and whether a test step kept a proof, said as
    /// not looked at where a link stands on the way to its agent's place - with what its engine is doing and the thresholds
    /// every report of the run is computed by.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state.</param>
    /// <param name="engine">What the run's engine is doing, as the read and the analysis read it (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>); none for the session's end, which is leaving the run.</param>
    /// <param name="definition">The run's frozen definition, or why it is not read, as the caller read it - once: the read and the analysis held to the run read (<see cref="DefinitionOrWhyOf"/>).</param>
    /// <param name="thresholds">The thresholds its signals are computed by (<see cref="FlowReportThresholds.Of"/>).</param>
    /// <param name="by">What the dollars are grouped by; null for the model.</param>
    /// <param name="steps">The instances whose rows alone the steps table keeps; null for every one.</param>
    private FlowRunReportSource SourceOf(OrchestratorLayout layout, FlowFile flow, FlowEngineState engine, (WorkflowDefinition? Definition, StoreUnread? Why) definition, FlowReportThresholds thresholds, string? by = null, IReadOnlySet<string>? steps = null)
    {
        var (events, torn) = _store.ReadEvents(layout);
        var (affected, affectedUnread) = _store.ReadAffectedTestsOrWhy(layout, FlowItems.Of(flow));
        var proofs = new List<FlowProof>();
        var proofsUnread = new List<(string File, StoreUnread Why)>();
        var proofsBehind = new List<(string Instance, string Why)>();
        var (ledgers, ledgersUnread) = LedgersOf(layout, flow);

        foreach (var step in flow.Steps.Where(step => step.Type == "test"))
        {
            // Whether a step behind a link at its agent's place kept a proof is not looked at, and said so in the link's words.
            var named = layout.InstanceNamed(_fileSystem, step.Instance, step.Agent);

            if (named.Directory is not { } directory)
            {
                proofsBehind.Add((step.Instance, named.Behind!));
                continue;
            }

            var file = Path.Combine(directory, OrchestratorLayout.ProofFileName);
            var (proof, proofWhy) = _store.ReadProofOrWhy(file);

            if (proof is not null)
            {
                proofs.Add(proof);
            }
            else if (proofWhy is not null)
            {
                proofsUnread.Add((file, proofWhy));
            }
        }

        return new FlowRunReportSource(
            layout,
            flow,
            _store.ReadFlowQuestions(layout),
            _store.ReadFlowUpdates(layout),
            events,
            ledgers,
            definition.Definition,
            thresholds,
            EventsSetAside: torn,
            By: by,
            Steps: steps,
            NextRound: _store.ReadNextRound(layout),
            DefinitionWhy: definition.Why,
            Engine: engine,
            Affected: affected,
            AffectedUnread: affectedUnread,
            Proofs: proofs,
            ProofsUnread: proofsUnread,
            LedgersUnread: ledgersUnread,
            ProofsBehind: proofsBehind)
        {
            Notes = _store.NotesOf(layout, flow),
        };
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> AnalyzeReportAsync(string startDirectory, string run, bool json = false, bool markdown = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        if (OrchestrationRules.NameProblem(run) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        // The analysis runs only where a person calls for it: no run, no session's end and no view starts one. It
        // reads the run's records and writes only its own directory under the run's - its cost the person's, never
        // the run's, exactly as an ask's is.
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);

        // As the run whose record was read: the analysis's record is never written to another made since by its name.
        if (_store.ReadStanding(OrchestratorLayout.Of(context.Layout, run)) is not { Layout: var layout })
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        // Every record the analysis reads is held to the run read (OrchestrationStore.OfTheRun): one not there, or not read, over a run gone
        // since is refused as gone, never in that run's words, before any analyst is asked - its state (OrchestratorService.EngineHeld),
        // its definition, read once (DefinitionOrWhyOf), and the rest its report reads, as one read looked at once after it
        // (OrchestrationStore.RecordsOfTheRun).
        if (OrchestratorService.EngineHeld(_store, _owner, layout, out var stateGone) is not { } read)
        {
            return CommandOutcome.Refused(stateGone ?? $"run '{run}' holds no '{layout.FlowFile}' to analyse");
        }

        var (flow, engine) = read;

        var (definition, definitionWhy, definitionGone) = DefinitionOrWhyOf(layout);

        if (definitionGone is not null)
        {
            return CommandOutcome.Refused(definitionGone);
        }

        // A definition not read is said as the store tells it, and answers the exit its read would: a refusal where it does
        // not read, a failure where this process could not read it at all.
        if (definition is null)
        {
            return definitionWhy is { } why
                ? CommandOutcome.Failed(why.Exit, $"'{layout.DefinitionFile}' {why.How}: {why.Why}, so run '{run}' holds no definition to analyse")
                : CommandOutcome.Refused($"'{layout.DefinitionFile}' is not there, so run '{run}' holds no definition to analyse");
        }

        var (source, sourceGone) = _store.RecordsOfTheRun(layout, () => SourceOf(layout, flow, engine, (definition, definitionWhy), FlowReportThresholds.Of(context.Config)));

        if (sourceGone is not null)
        {
            return CommandOutcome.Refused(sourceGone);
        }

        var report = FlowRunReport.Of(source!);
        var said = report.ToText(ReportJson.Options);
        var hash = FileContentHash.OfText(said);

        var at = _clock.GetUtcNow();
        var stamp = StampOf(at);
        var directory = Path.Combine(layout.AnalysisDirectory, stamp);
        var analysed = await new RecordsAgentRunner(_contextLoader, _platform, agentRunner, _fileSystem, _store, _owner, keyStore, isolation, updates)
            .AnalyzeAsync(
                new FlowAnalystCall(layout.Name, report, layout.Directory, stamp, new FlowRunPlace(context.Layout.MainCheckoutRoot, layout.Name, flow.StartCommit, definition, flow.Branch))
                {
                    Keys = string.Join("\n", FlowStatus.Keys(flow, layout, _fileSystem)),
                    Placed = () => CallPlace(layout, directory, cancellationToken),
                },
                cancellationToken)
            .ConfigureAwait(false);

        // What a run of the analyst leaves is kept whatever it answered - the report it read, the very bytes its hash
        // names, and the analysis or why it was refused, with what it cost - and every record is named on every exit.
        // One that cannot be kept - the run deleted as the analyst worked among the reasons - is said beside the answer, which
        // stands: what was paid for is never lost with its record.
        var kept = KeptCall(layout, "the analysis's record", directory, analysed.Cost.Ran ? () => WriteAnalysis(directory, layout.Name, said, hash, analysed, at) : null);

        var cost = analysed.Cost.Ran
            ? FlowReports.CostSaid("analysis", analysed.Cost.Model, analysed.Cost.Spent)
            : null;
        IReadOnlyList<string> records = [.. kept.Unkept is null ? [] : new[] { kept.Unkept }, .. AnalysisRecordsOf(directory, kept, analysed)];

        if (analysed.Analysis is not { } analysis)
        {
            var refused = analysed.Cost.Ran
                ? $"analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: {analysed.WhyNot}"
                : $"analyze-orchestrator-report was refused: no model analysed it: {analysed.WhyNot}";
            var exit = analysed.ExitCode;

            // The directory is named wherever any record of the call exists, by the same rule the text's records lines
            // read, so a script is told where they are as a reader is (CallKept).
            var failed = kept.Told(CommandOutcome.Failed(exit, refused, [.. cost is null ? [] : new[] { cost }, .. records]), json);
            return failed with { Data = json ? [FlowReports.AnalysisRefused(failed.ExitCode, failed.Message, hash, analysed, kept.Recorded)] : [] };
        }

        if (json)
        {
            var ended = kept.Told(CommandOutcome.Ok("the run's report was analysed"), json);
            return ended with
            {
                Data = [FlowReports.AnalysisDocument(ended.ExitCode, ended.Message, analysis, hash, analysed, kept.Recorded)],
                Quiet = true,
            };
        }

        var body = markdown ? analysis.Markdown() : analysis.Text();
        return kept.Told(CommandOutcome.Ok($"{body}\n\n{cost}\n\n{string.Join("\n", records)}"), json);
    }

    /// <summary>
    /// A call's own stamp - the name of its directory under the run's <c>asks/</c> or <c>analysis/</c>: the moment it was
    /// made, in UTC to the second, and five hex digits drawn at random, so two calls in one second are two directories.
    /// </summary>
    /// <param name="at">When the call was made.</param>
    private static string StampOf(DateTimeOffset at)
        => $"{at.ToUniversalTime():yyyyMMddTHHmmssZ}-{Random.Shared.Next(0x10000, 0xFFFFF).ToString("x", CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The records an analysis left, one line each, as every exit names them: the report it read, the analysis or why it
    /// was refused, the analysis in Markdown, and the analyst's stream - each where it was written; and that none was,
    /// where no analyst ran - nothing where one did and no record of it could be kept, which the answer says itself. Whether
    /// any stands is the one look the answer's record member reads too (<see cref="CallKept.Recorded"/>), so the text and the
    /// <c>--json</c> document name the same place whatever becomes of the run between them.
    /// </summary>
    /// <param name="directory">The analysis's own directory.</param>
    /// <param name="kept">What became of the call's own record, as its one look found it (<see cref="KeptCall"/>).</param>
    /// <param name="analysed">What the analyst's run answered.</param>
    private IReadOnlyList<string> AnalysisRecordsOf(string directory, CallKept kept, FlowAnalysed analysed)
    {
        if (kept.Recorded.Length == 0)
        {
            return analysed.Cost.Ran ? [] : ["records: none was written, for no analyst ran"];
        }

        return
        [
            new FlowRecordPath("records", directory).Line,
            .. AnalysisRecordFiles(directory).Where(record => _fileSystem.IsFileOrUnlooked(record.Path)).Select(record => record.Line),
        ];
    }

    /// <summary>
    /// An analysis's own place - its directory under the run's <c>analysis/</c> - made once through the door of the run as
    /// the command read it (<see cref="OrchestrationStore.IntoStanding{T}"/>), and held made while its model works
    /// (<see cref="IFileSystem.MadeOnce"/>): no writer of the model's run - its stream, its work, its conversations, its
    /// result - makes it or the run's directory again, so a run deleted meanwhile stays deleted, and what the model answered
    /// and cost is still told (<see cref="KeptCall"/>). A run gone before it is made refuses the call before any model is
    /// asked, as the analyst's runner says it. An ask's place is held from inside its facts' door instead
    /// (<see cref="BeforeTheModel(OrchestratorLayout, Action, string?, CancellationToken)"/>), for an ask writes before its model.
    /// </summary>
    /// <param name="layout">The run's layout, as the command read it.</param>
    /// <param name="directory">The call's own directory.</param>
    /// <param name="cancellationToken">Ends a wait for the run's own section.</param>
    private IDisposable CallPlace(OrchestratorLayout layout, string directory, CancellationToken cancellationToken)
    {
        _ = _store.IntoStanding(
            layout,
            () =>
            {
                _fileSystem.CreateDirectory(directory);
                return true;
            },
            cancellationToken);

        return _fileSystem.MadeOnce(directory);
    }

    /// <summary>
    /// What the line naming an ask's own directory calls it (<see cref="FlowRecordPath.Line"/>): one name for the record on
    /// every exit of the two ask commands, as their <c>--json</c> document's <c>record</c> member names it.
    /// </summary>
    private const string AskRecord = "record";

    /// <summary>
    /// Whether any file of a paid call stands in its own directory - its record, the facts or the report it was given, the
    /// model's stream or its work: the one rule the text's records lines and the answer's record member read, so the two
    /// name the same place whatever became of the run or of the record's own write (<see cref="CallKept"/>). Asked on every
    /// exit of a paid call's command, whether or not a model ran, so it never raises a failure no place made: a walk that
    /// fails - the run deleted between the look and
    /// the walk, its root gone - answers whether the directory still stands, no file where it is gone, and the directory
    /// named where it stands, or could not be looked at, and its files could not be listed (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>).
    /// </summary>
    /// <param name="directory">The call's own directory.</param>
    private bool CallRecordStands(string directory)
    {
        try
        {
            return _fileSystem.IsDirectoryOrUnlooked(directory) && _fileSystem.EnumerateFiles(directory, recursive: true).Any();
        }
        catch (Exception unwalked) when (KnownCauses.Unplaced(unwalked))
        {
            return _fileSystem.IsDirectoryOrUnlooked(directory);
        }
    }

    /// <summary>
    /// Keeps the record of a paid call (<see cref="Kept"/>) and says the two facts every answer of it gives of its own record
    /// (<see cref="CallKept"/>): the one owner of both, for an ask, a status asked, and an analysis held or refused.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="what">The record, as the line names it.</param>
    /// <param name="directory">The call's own directory.</param>
    /// <param name="write">
    /// What writes it: an ask's once its facts stand and a reporter was to answer - its call returned or raised - its record
    /// kept whether or not a model was asked; an analysis's whose analyst ran; null where nothing is
    /// to be kept here - an ask whose record went in with its facts in its one door, before any model (no reporter named, or
    /// an orchestrator made by hand), or an analysis no analyst ran.
    /// </param>
    private CallKept KeptCall(OrchestratorLayout layout, string what, string directory, Action? write)
    {
        var (unkept, met) = write is null ? (null, null) : Kept(layout, what, directory, write);
        return new CallKept(unkept, met, CallRecordStands(directory) ? directory : string.Empty);
    }

    /// <summary>
    /// What a paid call's answer says of its own record: why it could not be kept, said in the summary where the answer is one
    /// <c>--json</c> document, whose summary is its only line; the directory, named wherever any file of the call stands
    /// (<see cref="CallRecordStands"/>), and empty where none does; and the place that kept it, said after the answer.
    /// </summary>
    /// <param name="Unkept">The line saying the record could not be kept; null where it was.</param>
    /// <param name="Met">The place that kept it from being kept; null where none did.</param>
    /// <param name="Recorded">The call's own directory where any file of it stands; empty where none does.</param>
    private sealed record CallKept(string? Unkept, PlaceMet? Met, string Recorded)
    {
        /// <summary>
        /// The lines the call's answer says of its own record, in order: why it could not be kept, where it was not; then the
        /// record named (<paramref name="what"/>), where any file of it stands. The one maker of the two, for an answer that
        /// spreads them among its lines and a defect that warns each beside its raise.
        /// </summary>
        /// <param name="what">The record, as the line names it.</param>
        public string[] Lines(string what)
            => [.. Unkept is { } unkept ? [unkept] : Array.Empty<string>(), .. Recorded.Length > 0 ? [new FlowRecordPath(what, Recorded).Line] : Array.Empty<string>()];

        /// <summary><paramref name="outcome"/> as the answer says it: the clause in its summary under <c>--json</c>, the place after it.</summary>
        /// <param name="outcome">The answer.</param>
        /// <param name="json">Whether the answer is one JSON document.</param>
        public CommandOutcome Told(CommandOutcome outcome, bool json)
        {
            var said = json && Unkept is { } unkept ? outcome with { Message = $"{ReportText.Clause(outcome.Message)}; {unkept}" } : outcome;
            return Met is { } met ? KnownCauses.AfterTheEnd(said, met.Met, byThePlace: false) : said;
        }
    }

    /// <summary>
    /// Keeps the record of a paid call once its agent's call has returned, or raised - an ask's whether or not a model was asked, an
    /// analysis's where its analyst ran - through the one door of a run that stands
    /// (<see cref="OrchestrationStore.IntoStanding{T}"/>), its wait to enter the run's section standing whatever stop came, as
    /// its puts do (<see cref="GivenNone.Stands"/>) - an interrupt that comes while the engine holds the section never loses
    /// it: what kept it from being kept - the run deleted as the model worked, a failure of its own - is said beside the
    /// answer, which stands, for what was paid for is never lost with its record.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="what">The record, as the line names it.</param>
    /// <param name="directory">The call's own directory.</param>
    /// <param name="write">What writes it.</param>
    /// <returns>The line saying it could not be kept, null where it was; and the place that kept it, where one did.</returns>
    private (string? Unkept, PlaceMet? Met) Kept(OrchestratorLayout layout, string what, string directory, Action write)
    {
        PlaceMet? met = null;
        var kept = SafeRead(
            () => _store.IntoStanding(
                layout,
                () =>
                {
                    write();
                    return directory;
                },
                CancellationToken.None,
                GivenNone.Stands),
            ref met,
            out var why);

        return kept is not null ? (null, null) : ($"{what} '{directory}' could not be kept{(why is null ? string.Empty : $": {why.TrimEnd('.')}")}", met);
    }

    /// <summary>The files a run of the analyst leaves in its own directory, by what each is.</summary>
    /// <param name="directory">The analysis's own directory.</param>
    private static FlowRecordPath[] AnalysisRecordFiles(string directory)
        =>
        [
            new("analysis", Path.Combine(directory, OrchestratorLayout.AnalysisFileName)),
            new("analysisMarkdown", Path.Combine(directory, OrchestratorLayout.AnalysisMarkdownFileName)),
            new("report", Path.Combine(directory, OrchestratorLayout.AnalysisReportFileName)),
            new("stream", Path.Combine(directory, Agents.StoredStream.FileName)),
        ];

    /// <summary>
    /// Writes what one run of the analyst leaves where the run keeps its analyses: the report it read - the very bytes
    /// whose hash the analysis names - and, in JSON, the analysis or why none held, with what it cost; and the analysis
    /// said as Markdown where one was given. The engine never reads any of them. Each is put whatever stop came, in the run's
    /// section, whose wait to enter stands as the puts do (<see cref="Kept"/>): the record of a call a model was paid for,
    /// which stands (<see cref="IFileSystem.WriteAtomic"/>).
    /// </summary>
    /// <param name="directory">The analysis's own directory.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="report">The report the analyst read, as the bytes it was given.</param>
    /// <param name="hash">The hash of those bytes.</param>
    /// <param name="analysed">What the analyst's run answered and spent.</param>
    /// <param name="at">When the analysis was made.</param>
    private void WriteAnalysis(string directory, string run, string report, string hash, FlowAnalysed analysed, DateTimeOffset at)
    {
        _fileSystem.WriteAllTextAtomic(Path.Combine(directory, OrchestratorLayout.AnalysisReportFileName), report, CancellationToken.None);
        JsonStateFile.Write(
            _fileSystem,
            Path.Combine(directory, OrchestratorLayout.AnalysisFileName),
            new JsonObject
            {
                ["schema"] = 1,
                ["run"] = run,
                ["at"] = FlowTimeConverter.Written(at),
                ["reportHash"] = hash,
                ["model"] = analysed.Cost.Model,
                ["usd"] = analysed.Cost.Usd,
                ["tokens"] = analysed.Cost.Tokens,
                ["uncounted"] = analysed.Cost.Uncounted,
                ["analysis"] = analysed.Analysis?.Document(),
                ["refused"] = analysed.Analysis is null ? analysed.WhyNot : null,
            },
            CancellationToken.None);

        if (analysed.Analysis is { } analysis)
        {
            _fileSystem.WriteAllTextAtomic(Path.Combine(directory, OrchestratorLayout.AnalysisMarkdownFileName), $"{analysis.Markdown()}\n\nThe report it read is `{OrchestratorLayout.AnalysisReportFileName}` beside this file, its hash `{hash}`.\n", CancellationToken.None);
        }
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> AskAsync(string startDirectory, string run, string? question, bool json, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        if (question is { Length: 0 })
        {
            return CommandOutcome.Usage("the question is empty: ask-orchestrator takes it as its argument, in the person's words");
        }

        if (OrchestrationRules.NameProblem(run) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        // Both commands only read: no sweep of what a killed engine's steps left running, no line in the run's log, and no
        // lock but the run's own section, held only for the writes of the call's own record - its facts, its reporter's place
        // and its ask.json - what a call leaves behind is its
        // own record, under the run's asks/ alone.
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);

        // As the run whose record was read: the call's record is never written to another made since by its name.
        if (_store.ReadStanding(OrchestratorLayout.Of(context.Layout, run)) is not { Layout: var layout })
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        // The run's state, held to the run read as its other records are (OrchestratorService.EngineHeld): one that does not read over a run
        // gone since is refused as gone, never in its words.
        if (OrchestratorService.EngineHeld(_store, _owner, layout, out var stateGone) is not { } read)
        {
            return stateGone is not null ? CommandOutcome.Refused(stateGone) : HandMade(layout, question, json, cancellationToken);
        }

        var (flow, engine) = read;

        // The definition the facts are read of, held to the run read: one not there, or not read, over a run gone since is
        // refused as gone, never in the other run's words.
        var (definition, gone) = DefinitionOf(layout);

        if (gone is not null)
        {
            return CommandOutcome.Refused(gone);
        }

        if (definition is null)
        {
            return CommandOutcome.Refused($"'{layout.DefinitionFile}' is not there, so run '{run}' holds no definition to ask about");
        }

        // Its questions and its updates, held to the run read as its definition is (OrchestrationStore.OfTheRun).
        var (questionsHeld, questionsGone) = _store.OfTheRun(layout, () => _store.ReadFlowQuestions(layout));
        var (updatesHeld, updatesGone) = questionsGone is null ? _store.OfTheRun(layout, () => _store.ReadFlowUpdates(layout)) : (null, null);

        var (notesHeld, notesGone) = (questionsGone ?? updatesGone) is null ? _store.OfTheRun(layout, () => _store.NotesOf(layout, flow)) : (null, null);

        if ((questionsGone ?? updatesGone ?? notesGone) is { } factsGone)
        {
            return CommandOutcome.Refused(factsGone);
        }

        var asOf = _clock.GetUtcNow();

        // What each step running is doing, by the one digest of it (FlowStepStates), held to the run read as its records are.
        var (running, runningGone) = states is null ? (null, null) : _store.RecordsOfTheRun(layout, () => states.Of(layout, flow, engine, FlowStatus.IsRunning, asOf));

        if (runningGone is not null)
        {
            return CommandOutcome.Refused(runningGone);
        }

        var facts = FlowStatus.Facts(FlowPlaced.Of(flow, definition, layout), questionsHeld, updatesHeld, engine, asOf, running, notesHeld);

        // The facts as the person reads them, as they are kept and as --json answers them: no key. The reporter is given
        // them with the directory each step is kept in after them, with its name (FlowReporterCall.Given), for a step's own
        // record in the run's directory keeps its link alone (FlowStatus.Keys).
        var text = string.Join("\n", facts);
        var told = FlowPlaced.ForAModel(flow) is var state && ReferenceEquals(state, flow) ? text
            : string.Join("\n", FlowStatus.Facts(FlowPlaced.Of(state, definition, layout), questionsHeld, updatesHeld, engine, asOf, running, notesHeld));
        var given = new FlowAskedFacts(text, FlowBlocker.Holding(flow, FlowInstanceTree.Of(flow)), FlowBlocker.Critical(flow), FlowReports.PlansOf(questionsHeld, layout));

        // The call's own record, in a directory the engine never reads: the facts as the person reads them, and what asking
        // cost. The files of the reporter's own attempt, where one runs, are kept by its runner under the same directory. The facts
        // - with, where a reporter is to be asked, the call's place held made once from inside the same door, and where
        // none is, the call's record beside them - go through the one door before any model, whose refusal of a run gone
        // since is the call's answer (BeforeTheModel); the record of a call a reporter was asked for is written once its
        // call has returned, or raised (KeptCall).
        var stamp = StampOf(asOf);
        var asks = Path.Combine(layout.AsksDirectory, stamp);
        var none = definition.Reporter is null ? "the workflow names no reporter, so no model words the run's facts" : null;
        var factsStand = false;
        FlowReported reported;

        try
        {
            var (held, factsRefused) = BeforeTheModel(
                layout,
                () =>
                {
                    PutFacts(asks, text, cancellationToken);
                    factsStand = true;

                    if (none is not null)
                    {
                        PutAsk(layout, asks, question, model: null, spent: null, none);
                    }
                },
                definition.Reporter is null ? null : asks,
                cancellationToken);

            if (factsRefused is not null)
            {
                return factsRefused;
            }

            if (definition.Reporter is not { } reporter)
            {
                // Why no model worded them is the one reason its record keeps, in --json's whyNot as in ask.json's.
                return Answered(
                    layout,
                    question is null ? Unworded(null, none) : (CommandOutcome.Failed(HarnessExit.ConfigInvalid, $"ask-orchestrator was refused: {none}"), none),
                    asks,
                    given,
                    answer: null,
                    cost: null,
                    json);
            }

            // The reporter takes the place the door held made (FlowReporterCall.Placed) and lets it go as its work ends; one that
            // ends before it takes it - its files not reading, no model to run on - has it let go here.
            var place = held!;

            using (place)
            {
                reported = await new RecordsAgentRunner(_contextLoader, _platform, agentRunner, _fileSystem, _store, _owner, keyStore, isolation, updates).ReportAsync(
                    new FlowReporterCall(
                        run,
                        definition.Name,
                        reporter,
                        told,
                        question,
                        layout.Directory,
                        stamp,
                        new FlowRunPlace(context.Layout.MainCheckoutRoot, layout.Name, flow.StartCommit, definition, flow.Branch))
                    {
                        Placed = () => place,
                        Keys = string.Join("\n", FlowStatus.Keys(flow, layout, _fileSystem)),
                    },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception raised) when (factsStand && definition.Reporter is not null)
        {
            // The facts stand, and the call a reporter was to answer ended in a raise before it answered - the place's making
            // inside the door, or the reporter's call itself: its record says so, written once the place is let go as every
            // call's record is (KeptCall), so the facts are never left without their record where it can be written. What
            // the raise means is read by the one reader of an end; a defect, or memory that ran out (KnownCauses.EndsTheWork), is raised as it came, a place the record's keeping
            // met raised beside it, a record that could not be kept told and the record named; anything else is the call's answer, as a reporter
            // that answered nothing is: the status its facts and 0 (130 for a stop) - 13 where the raise carries a place the
            // harness cannot look into, as every whole answer that met one ends (KnownCauses.AfterWhole), 130 still for a stop,
            // the place named after the facts either way - the question refused in the raise's own code, such a place named
            // after it - its record named and what became of its keeping said beside it, on every exit, by the one maker of the
            // two commands' answers (Answered).
            var meaning = KnownCauses.MeaningAmong(raised);
            var whyNot = $"the reporter's call ended before it answered: {meaning.Message.TrimEnd('.')}";
            var keptRaised = KeptCall(layout, "the answer's record", asks, () => PutAsk(layout, asks, question, model: null, spent: null, whyNot));

            if (KnownCauses.EndsTheWork(raised))
            {
                throw Ending(raised, keptRaised);
            }

            var ended = Unworded(meaning.ExitCode, whyNot);

            return Answered(
                layout,
                meaning.Untold is { } untold ? (KnownCauses.AfterTheEnd(ended.Outcome, untold, byThePlace: false), ended.WhyNot) : ended,
                asks,
                given,
                answer: null,
                cost: null,
                json,
                keptRaised);
        }

        // What the answer spent, where any turn of the reporter's was reported: the dollars as far as they were counted,
        // and why the rest is not known where a turn's cost could not be.
        var spent = reported.Cost.Spent;
        // The call's own record, written once the reporter's call has returned, whether a model was asked or not - its files
        // not reading, no model to run on, Claude Code missing among the reasons none was - through the one door that keeps
        // it (KeptCall), of the run that stands alone: the answer is paid for whatever became of the run as the model
        // worked, and its record that cannot be kept is said beside it.
        var kept = KeptCall(layout, "the answer's record", asks, () => PutAsk(layout, asks, question, reported.Model, spent, reported.WhyNot));

        if (reported.OutOfMemory is { } ranOut)
        {
            // The facts are no answer of a call memory ran out under: what it spent is recorded, and it ends the command.
            throw Ending(ranOut, kept);
        }

        if (question is null)
        {
            // The facts are the answer whatever became of the reporter's words, so the status succeeds where no model
            // worded them - but an interrupt that stopped its reporter ends it as an interrupt ends every command, the
            // facts and what the reporter spent still said and kept.
            return Answered(
                layout,
                reported.Answer is { } worded
                    ? (CommandOutcome.Ok(facts[0], [.. facts.Skip(1), string.Empty, worded]), reported.WhyNot)
                    : Unworded(reported.ExitCode, reported.WhyNot),
                asks,
                given,
                reported.Answer,
                reported.Cost,
                json,
                kept);
        }

        return reported.Answer is { } answered
            ? Answered(
                layout,
                (CommandOutcome.Ok($"run '{run}' answered the question, worded by {reported.Model ?? "its reporter"}", [.. facts, string.Empty, answered]), reported.WhyNot),
                asks,
                given,
                answered,
                reported.Cost,
                json,
                kept)
            : Answered(
                layout,
                Unworded(reported.ExitCode, reported.WhyNot),
                asks,
                given,
                answer: null,
                reported.Cost,
                json,
                kept);

        // What ends the command past any answer, as it came - beside a place that kept the call's record, where one did - its
        // record named beside it all the same: on every exit, as every answer names it.
        Exception Ending(Exception ended, CallKept record)
        {
            foreach (var line in record.Lines(AskRecord))
            {
                _output.Warn(question is null ? AskStatusCommand : AskCommand, line);
            }

            if (record.Met is { } place)
            {
                return KnownCauses.BesideFailure(ended, place.Met);
            }

            ExceptionDispatchInfo.Throw(ended);
            return ended;
        }

        // What a call no model worded answers, handed back with why no model worded it - the one reason its answer says, its
        // --json whyNot and its record keep - a status whose workflow names no reporter, a reporter that returned no answer,
        // and a call that raised before it answered alike, the one maker of them: the status its facts and 0 (130 for an
        // interrupt), the question refused in the code its end came to (20 where none was said); a question whose workflow
        // names no reporter is refused (12) before any is asked; a place a raise carried is said after it by the catch.
        (CommandOutcome Outcome, string? WhyNot) Unworded(int? code, string? whyNot)
            => (question is null
                ? new CommandOutcome(code == HarnessExit.Cancelled ? HarnessExit.Cancelled : HarnessExit.Success, facts[0], [.. facts.Skip(1), string.Empty, $"no model worded this: {whyNot}"])
                : CommandOutcome.Failed(code ?? HarnessExit.CommandFailed, $"ask-orchestrator was refused: no model worded an answer: {whyNot}", [.. facts, string.Empty]), whyNot);
    }

    /// <summary>The name of the file one call of the two ask commands keeps its own record in.</summary>
    internal const string AskFileName = "ask.json";

    /// <summary>
    /// What one of the two ask commands answers once the run's facts are read: its own record named, what the answer
    /// cost - the person's, never the run's - and, where <c>--json</c> was asked for, the facts and the answer apart.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="ended">The outcome as the facts and the answer leave it, with why no model worded them - null where one did - as the call's record keeps it.</param>
    /// <param name="asks">The call's own directory under the run's <c>asks/</c>.</param>
    /// <param name="facts">The facts.</param>
    /// <param name="answer">The reporter's answer; null where none worded them.</param>
    /// <param name="cost">What the reporter's run cost, as its one reader says it (<see cref="FlowAskedCost"/>) - the model that served it and what it spent, said only where the run was made; null where no reporter was asked.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="kept">What became of the call's own record (<see cref="KeptCall"/>); null where it was written before any model ran, whose directory is then looked at here as every call's is.</param>
    private CommandOutcome Answered(
        OrchestratorLayout layout,
        (CommandOutcome Outcome, string? WhyNot) ended,
        string asks,
        FlowAskedFacts facts,
        string? answer,
        FlowAskedCost? cost,
        bool json,
        CallKept? kept = null)
    {
        kept ??= KeptCall(layout, "the answer's record", asks, write: null);
        var (outcome, whyNot) = ended;
        var said = kept.Told(
            outcome with
            {
                Details =
                [
                    .. outcome.Details ?? [],
                    string.Empty,
                    FlowReports.CostSaid("answer", cost?.Model, cost?.Spent),
                    .. kept.Lines(AskRecord),
                ],
            },
            json);

        return json
            ? said with
            {
                Data = [ReportJson.Stopped(said.ExitCode, said.Message, FlowReports.AskDocument(facts, answer, whyNot, cost, kept.Recorded))],
                Quiet = true,
            }
            : said;
    }

    /// <summary>
    /// <see cref="BeforeTheModel(OrchestratorLayout, Action, string?, CancellationToken)"/> for writes that hold no place: the
    /// refusal of a run gone since, or null where they are written.
    /// </summary>
    /// <param name="layout">The run, as the command read it.</param>
    /// <param name="writes">The writes, made inside the door.</param>
    /// <param name="cancellationToken">Ends the door's wait to enter, before anything is written.</param>
    private CommandOutcome? BeforeTheModel(OrchestratorLayout layout, Action writes, CancellationToken cancellationToken)
        => BeforeTheModel(layout, writes, place: null, cancellationToken).Refused;

    /// <summary>
    /// The one answer of what an ask writes before any model is asked - its facts with the reporter's place, or its facts
    /// and its record where no model is to be asked, as one: <paramref name="writes"/> made through one door of the run the command read
    /// (<see cref="OrchestrationStore.IntoStanding{T}"/>), and <paramref name="place"/>, where one is given, held made once
    /// from inside it (<see cref="IFileSystem.MadeOnce"/>) for the reporter to take, so no door before the model is entered
    /// anywhere else; whose refusal of a run deleted, or made again by its name, since the command found it standing is the
    /// call's answer - refused (13) as gone, as every read of the ask refuses it, nothing of the call written - never
    /// raised past the command, nor the facts of one gone said. No model was asked, so nothing paid for is lost with them.
    /// Every ask's: a run's and an orchestrator's made by hand alike. A run deleted after the door - a place held removed
    /// after it is made - is the reporter's runner's to answer, as the removal it is: the question refused (13), the status
    /// still 0 with the facts, the removal said as why no model worded them.
    /// </summary>
    /// <param name="layout">The run, as the command read it.</param>
    /// <param name="writes">The writes, made inside the door.</param>
    /// <param name="place">The call's own place, which the writes make, to hold made once; null where none is held.</param>
    /// <param name="cancellationToken">
    /// The command's: ends the door's wait to enter, before anything is written (an interrupt while another holds the run's
    /// section ends the call, nothing of it written). Every ask's first door - nothing of the call is written before it -
    /// so no wait here keeps a put that stands: once inside, the record a call writes beside its facts is put whatever
    /// stop came, and the record of a call a reporter was asked for, once its facts stand, through its own door that
    /// waits whatever stop came (<see cref="Kept"/>).
    /// </param>
    /// <returns>The hold of the place, null where none was given; or the refusal, nothing held.</returns>
    private (IDisposable? Held, CommandOutcome? Refused) BeforeTheModel(OrchestratorLayout layout, Action writes, string? place, CancellationToken cancellationToken)
    {
        try
        {
            return (
                _store.IntoStanding<IDisposable?>(
                    layout,
                    () =>
                    {
                        writes();
                        return place is null ? null : _fileSystem.MadeOnce(place);
                    },
                    cancellationToken),
                null);
        }
        catch (HarnessException gone) when (KnownCauses.Answerable(gone) && OrchestratorGoneException.Is(gone))
        {
            return (null, CommandOutcome.Refused(gone.Message));
        }
    }

    /// <summary>
    /// Puts the facts a call was answered from, <c>facts.md</c>, as the person reads them - no step's key - inside the door of the run it is made through
    /// (<see cref="BeforeTheModel(OrchestratorLayout, Action, string?, CancellationToken)"/>). Its put's wait for a holder ends at
    /// the command's stop (<paramref name="cancellationToken"/>), nothing written.
    /// </summary>
    private void PutFacts(string asks, string facts, CancellationToken cancellationToken)
        => _fileSystem.WriteAllTextAtomic(Path.Combine(asks, "facts.md"), facts + "\n", cancellationToken);

    /// <summary>
    /// Puts the call's own record, <c>ask.json</c>, inside the door it is made through: the question, the model, the tokens,
    /// the cost - its dollars as far as they were counted, and why the rest is not known where a turn's cost could not be -
    /// or why no model ran. Put whatever stop came: the record of what the call spent and answered, which stands
    /// (<see cref="IFileSystem.WriteAtomic"/>).
    /// </summary>
    private void PutAsk(OrchestratorLayout layout, string asks, string? question, string? model, (FlowDollars Dollars, long Tokens)? spent, string? whyNot)
    {
        var record = new System.Text.Json.Nodes.JsonObject
        {
            ["schema"] = 1,
            ["run"] = layout.Name,
            ["command"] = question is null ? AskStatusCommand : AskCommand,
            ["at"] = FlowTimeConverter.Written(_clock.GetUtcNow()),
            ["question"] = question,
            ["model"] = model,
            ["usd"] = spent?.Dollars.Counted,
            ["tokens"] = spent?.Tokens,
            ["whyNot"] = whyNot,
        };

        if (spent?.Dollars.Uncounted is { } uncounted)
        {
            record["uncounted"] = uncounted;
        }

        JsonStateFile.Write(_fileSystem, Path.Combine(asks, AskFileName), record, CancellationToken.None);
    }

    /// <summary>
    /// What the two ask commands answer for an orchestrator that holds no run - one made by hand, which no flow runs:
    /// the orchestrator's own facts, said to be such, and no reporter's words, for it names none.
    /// </summary>
    /// <param name="layout">The orchestrator's layout.</param>
    /// <param name="question">The person's question (<c>ask-orchestrator</c>), refused over the tool's own and kept in the
    /// call's record as every ask's is; null for the status.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="cancellationToken">The command's: ends the wait to enter the orchestrator's section, nothing of the call written.</param>
    private CommandOutcome HandMade(OrchestratorLayout layout, string? question, bool json, CancellationToken cancellationToken)
    {
        // Its record and its agents, read as one held to the orchestrator read (OrchestrationStore.RecordsOfTheRun): one
        // deleted, or made again by its name, as they are read is refused as gone, never raised past the command.
        var (held, heldGone) = _store.RecordsOfTheRun(layout, () => new HandMadeRead(_store.ReadOrchestrator(layout), _store.Agents(layout)));

        if (heldGone is not null)
        {
            return CommandOutcome.Refused(heldGone);
        }

        var (record, agents) = (held!.Record, held.Agents);
        var facts = new List<string>
        {
            $"orchestrator '{layout.Name}' holds no run: it was made by hand, and these are list-orchestrator's facts of it",
            $"model {record?.Model ?? "unrecorded"}, at most {(record?.Parallel ?? OrchestratorRecord.DefaultParallel).ToString(CultureInfo.InvariantCulture)} agents open",
            agents.Count == 0
                ? "no agents"
                : $"agents: {string.Join(", ", agents.Select(agent => $"{agent.Name} ({(agent.Record?.State ?? "unreadable").ToLower(CultureInfo.InvariantCulture)})"))}",
            "list-orchestrator names its agents' worktrees",
        };

        // The call's own record, as every call keeps one: the orchestrator's own facts, the question asked and the command
        // that asked it, and why no model worded them - written as one, through the one door of the orchestrator the command
        // read, whose refusal over one gone since it was found standing is the answer (BeforeTheModel).
        var now = _clock.GetUtcNow();
        var asks = Path.Combine(layout.AsksDirectory, StampOf(now));
        var text = string.Join("\n", facts);
        const string whyNot = "the orchestrator holds no run";

        if (BeforeTheModel(
            layout,
            () =>
            {
                PutFacts(asks, text, cancellationToken);
                PutAsk(layout, asks, question, model: null, spent: null, whyNot);
            },
            cancellationToken) is { } refused)
        {
            return refused;
        }

        // Both exits answer as every ask's does (Answered): the record named, in the text and the --json document alike,
        // only where the one look at the call's directory finds it standing (KeptCall).
        return Answered(
            layout,
            (question is not null
                ? CommandOutcome.Failed(
                    HarnessExit.ConfigInvalid,
                    $"ask-orchestrator was refused: orchestrator '{layout.Name}' holds no run, so there is nothing to answer from and no reporter to answer",
                    [.. facts])
                : CommandOutcome.Ok(facts[0], [.. facts.Skip(1)]), whyNot),
            asks,
            new FlowAskedFacts(text),
            answer: null,
            cost: null,
            json);
    }

    /// <summary>What an ask reads of an orchestrator made by hand, as one read held to it (<see cref="HandMade"/>).</summary>
    /// <param name="Record">Its record; null where it holds none that is there.</param>
    /// <param name="Agents">Every agent directory of it, each with its record or why it has none that reads.</param>
    private sealed record HandMadeRead(OrchestratorRecord? Record, IReadOnlyList<AgentEntry> Agents);

    /// <summary>
    /// Why run <paramref name="run"/> of <paramref name="workflow"/> cannot start from <paramref name="checkout"/>: its
    /// pull request's base cannot be filled, or the checkout is not one a run starts from (<see cref="FlowCheckout.StartRefusal"/>,
    /// read against that base, else the remote's default branch); null where it can.
    /// </summary>
    internal static string? StartRefusal(FlowCheckout checkout, WorkflowDefinition workflow, IReadOnlyDictionary<string, string> inputs, string run)
        => Start(checkout, workflow, inputs, run).Refusal;

    /// <summary>
    /// <see cref="StartRefusal"/>, with the lists its line names part of, each whole (<see cref="FlowCheckout.StartNamed"/>):
    /// none where the base cannot be filled, or where the start is not refused.
    /// </summary>
    private static (string? Refusal, IReadOnlyDictionary<string, IReadOnlyList<string>>? Named) Start(FlowCheckout checkout, WorkflowDefinition workflow, IReadOnlyDictionary<string, string> inputs, string run)
    {
        var filled = FlowTemplate.PullRequestBase(workflow, inputs, run, out var problem);

        if (problem is not null)
        {
            return ($"run '{run}' of '{workflow.Name}' cannot start: its pull request's base cannot be filled: {problem}. Nothing was made.", null);
        }

        return checkout.StartRefusal(filled) is { } refusal
            ? ($"run '{run}' of '{workflow.Name}' cannot start: {refusal}. Nothing was made.", checkout.StartNamed(filled))
            : (null, null);
    }

    /// <summary>
    /// Loads the run's context and layout - or the refusal that answers for the command: a bad name (10), or no such run, or
    /// one being deleted (13, with nothing read of it past its record and nothing swept or written, for a run that is not
    /// there has no directory to log in, and nothing is written into one being deleted). What a killed engine's steps left
    /// running is swept by the command itself, once every refusal it gives has passed (<see cref="Swept"/>, or a session's
    /// claim, <see cref="EveryRun"/>).
    /// </summary>
    private async Task<(CommandOutcome? Refused, HarnessContext Context, OrchestratorLayout Layout)> LoadAsync(string startDirectory, string run, CancellationToken cancellationToken)
    {
        if (OrchestrationRules.NameProblem(run) is { } shape)
        {
            return (CommandOutcome.Usage(shape), null!, null!);
        }

        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        MaskTheLogs(context);

        // As the run whose record was read: what the command writes of it later is never written to another made since by its
        // name (OrchestrationStore.IntoStanding).
        var named = OrchestratorLayout.Of(context.Layout, run);

        // Every command loaded here changes the run or asks something of it, so its record and its deletion's mark are read once no
        // other program holds them: a scanner at either that moment refuses no command.
        if (_store.ReadToChange(() => _store.ReadStanding(named)) is not { Layout: var layout } read)
        {
            return (CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run)), context, named);
        }

        // A run whose deletion has begun reads as gone, by the one owner of it (OrchestrationStore.Gone), over the record
        // just read: refused as no run is, before its definition or anything else of it is read and with nothing swept or written.
        if (_store.ReadToChange(() => _store.GoneAsRead(named, read.Record)) is { } gone)
        {
            return (CommandOutcome.Refused(gone), context, layout);
        }

        // The run is there: whatever ends the command from here, it ended over this run.
        reached?.Reach(context.Layout, layout);
        return (null, context, layout);
    }

    /// <summary>
    /// Ends what the run's steps left running once their starter has gone, and removes its records
    /// (<see cref="ChildSessions"/>): the one sweep of a run verb that hands or asks the run something - an answer or a changed
    /// answer handed to its engine, an amendment handed or recorded, a pause or a stop asked - made by the command's one entry
    /// order, once every refusal it gives has passed and right before its first write: inside the section of the store's
    /// door that writes it, once that door's reads have passed (<see cref="OrchestrationStore.AskStopFile"/>,
    /// <see cref="OrchestrationStore.AddToInbox"/>, <see cref="OrchestrationStore.AddAmendmentToInbox"/>,
    /// <see cref="OrchestrationStore.AddUpdate"/>), as a session's claim sweeps once what stop.json asks and the state have
    /// read - so a refused one ends nothing and removes no record, as its "Nothing was changed." says. A command that goes on with the run sweeps every run at its
    /// session's claim instead (<see cref="EveryRun"/>), and <c>stop-orchestrator --now</c> once the engine is ended. What it
    /// ended, every document the command answers with says (<see cref="EndedChildSessions"/>).
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="command">The command, which the sweep's lines name.</param>
    private void Swept(OrchestratorLayout layout, string command) => _ = _children.SweepAsync(layout, command).GetAwaiter().GetResult();

    /// <summary>
    /// The sweep of every run of the repository that each act making this process a run's engine reads at the act itself - a
    /// new run's start (<see cref="FlowSessions.CreateAsync"/>), once every refusal of the start has passed, and a session's
    /// claim of a run already made (<see cref="FlowSessions.ClaimAsync"/>), inside the section that decides the run's owner,
    /// once its last look at the owner has found it gone or none and what stop.json asks and the run's state have read, and
    /// before the run is made or the owner taken: the one sweep of a resume, and of an answer that goes on with the run - so a record kept
    /// because its session holds this process refuses the engine whatever owner stood when the command began, one an answer
    /// was handed to and waited on among them, and the refusal leaves the owner file as it was.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    private Func<ChildSweep> EveryRun(HarnessContext context, string command)
        => () => _children.SweepAsync(_store.Orchestrators(context.Layout), command).GetAwaiter().GetResult();

    /// <summary>
    /// The repository's entry for the workflow the run began with, as it reads now in the definition tree - the main
    /// checkout, <paramref name="definitionTree"/>, whichever tree the command was typed in - which the session's resume
    /// holds to what the run's frozen definition says (<see cref="FlowResume.RefuseAChangedDefinition"/>), or the refusal
    /// (13) where the entry is no longer one that holds: a run goes on only under the definition it began with. The remote
    /// workflows the check resolved, each at the commit the run began with and read from the run's own copy first, go with
    /// the entry: the session keeps them again in that copy once it has claimed the run (<see cref="Resumed"/>), so a
    /// session reads every file it began with whatever a pruning did meanwhile, and nothing is written under the run's
    /// folder before the claim holds the run to being there.
    /// Each refusal is made here as the end it is (<see cref="RunEnd"/>): one worded from the run's records - its definition
    /// gone or not there, its workflow no longer one that holds - is the records', said as gone over a run gone since; a
    /// check that could not run and a configuration that cannot be read now are plain, and keep their code and words.
    /// </summary>
    private async Task<(CheckedEntry? Entry, RunEnd? Refused)> EntryAsync(string definitionTree, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        var (frozen, gone) = DefinitionOf(layout);

        if (gone is not null)
        {
            return (null, RunEnd.RefusedByItsRecords(gone));
        }

        if (frozen is null)
        {
            return (null, RunEnd.RefusedByItsRecords(NoDefinition(layout)));
        }

        WorkflowValidationReport report;
        var kept = WorkflowCache.OfRun(_fileSystem, layout);

        try
        {
            // The frozen definition goes with the check as the run's own record, with the copy the run keeps of the remote
            // workflows it began with: each remote use it holds is resolved to the commit the run began with, read from that
            // copy first, so a tag or branch that moved since, a pruning of the cache or the network not there changes no
            // run already started, and the check reads the very bytes the run's steps read.
            report = await _validation.CheckAsync(definitionTree, frozen.Name, cancellationToken, new WorkflowRunRecord(frozen, kept)).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // A check that could not run - a remote use's fetch with git missing (14), the forge not reached with nothing
            // standing in, git failing otherwise or answering what does not read (20), the scratch directory its clone is
            // made in that could not be made (16), a file of the workflow cache the disk would not give or write (16), the
            // cache's own work that could not be done (WorkflowCache.FailedExit) - is said as that, with its own code, never as a configuration that cannot be read.
            return (null, HarnessExit.RefusesTheRun(ex.ExitCode)
                ? CommandOutcome.Refused($"run '{layout.Name}' began of workflow '{frozen.Name}', and the repository's config cannot be read for it now: {ReportText.Sentence(ex.Message)} Nothing of the run was changed.")
                : CommandOutcome.Failed(ex.ExitCode, $"run '{layout.Name}' began of workflow '{frozen.Name}', and its definition could not be checked now: {ReportText.Sentence(ex.Message)} Nothing of the run was changed."));
        }

        if (report.Workflows.FirstOrDefault() is not { Holds: true, Definition: { } entry } check)
        {
            // Every file the check read as the run began is as it was, and the key slot holds: what no longer holds is a rule
            // of this version of the tool, so the run goes on by the definition it began with, and what the check finds is said.
            if (report.Workflows.FirstOrDefault() is { KeysHold: true } judged && WorkflowFilesRead.AllAsWritten(_fileSystem, definitionTree, frozen))
            {
                return (new CheckedEntry(frozen, judged with { Definition = frozen }, $"nothing in workflow '{frozen.Name}' or the configuration changed since run '{layout.Name}' began, but this version of the tool would not begin it: "
                    + $"{string.Join("; ", judged.Lines)}. The run goes on by the definition it began with."), null);
            }

            var resolvedRemote = report.Workflows.FirstOrDefault() is { ResolvedRemote: true } && report.Cache is { } cache ? $" - {WorkflowValidationService.CacheSaid(cache)} -" : string.Empty;

            return (null, RunEnd.OfItsRecords(CommandOutcome.Refused(
                $"run '{layout.Name}' began of workflow '{frozen.Name}', which the repository's config no longer declares as one that holds{resolvedRemote}; a run goes on only under the definition it began with. Nothing of the run was changed.",
                report.Workflows.FirstOrDefault()?.Lines ?? [WorkflowValidationReports.NoneDeclared])));
        }

        // Held to what the run began with before the session claims the run, whose claim sweeps (EveryRun), so a session
        // refused over a changed definition ends nothing; the take-up holds the definition it reads once it holds the run to
        // the same rule (FlowResume.Load).
        if (FlowResume.Changed(frozen.Name, layout, frozen, entry) is { } changed)
        {
            return (null, RunEnd.OfItsRecords(CommandOutcome.Refused(changed)));
        }

        // Read from the same files and yet saying something else: this version reads them in another way.
        var differently = WorkflowFilesRead.SameDefinition(frozen, entry) ? WorkflowFilesRead.ReadDifferently(frozen, entry) : [];

        return (new CheckedEntry(entry, check, differently.Count == 0 ? null
            : $"workflow '{frozen.Name}' did not change since run '{layout.Name}' began, but this version of the tool reads in it what the one that began the run did not, or in another way: "
                + $"{string.Join("; ", differently)}. The run goes on by the definition it began with; a new run takes these up."), null);
    }

    /// <summary>The repository's entry for the workflow a run began with, as its check let a session begin, and the remote workflows that check resolved, which the session keeps with the run (<see cref="EntryAsync"/>).</summary>
    /// <param name="Definition">The entry as it reads now.</param>
    /// <param name="Check">The check that read it, with the remote workflows it resolved, each at the commit the run began with, and what its agents need.</param>
    /// <param name="Note">What this version of the tool reads or judges otherwise than the one that began the run, from the same files; null where nothing is.</param>
    private sealed record CheckedEntry(WorkflowDefinition Definition, WorkflowCheck Check, string? Note)
    {
        /// <summary>The remote workflows the check resolved.</summary>
        public IReadOnlyList<WorkflowRemoteResolution> Remotes => Check.Remotes;
    }

    /// <summary>
    /// The refusal of a session over a run already made that a step still to come could not go on with, met before the run is
    /// claimed; null where nothing known now stops it, or where the run's state does not read, which the take-up refuses itself.
    /// </summary>
    private async Task<CommandOutcome?> UnreadyAsync(HarnessContext context, OrchestratorLayout layout, CheckedEntry entry, string command, CancellationToken cancellationToken)
    {
        if (readiness is null)
        {
            return null;
        }

        FlowFile? flow;

        try
        {
            flow = _store.ReadFlow(layout);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return null;
        }

        if (flow is null)
        {
            return null;
        }

        IReadOnlyList<ReadinessFinding> findings;

        try
        {
            findings = await readiness.OfResumeAsync(context, entry.Check, layout, flow, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return new CommandOutcome(unread.ExitCode, unread.Message);
        }

        if (Unready(findings, why => $"run '{layout.Name}' cannot go on: {why}. Nothing of the run was changed.") is { } unready)
        {
            return unready;
        }

        SayReadiness(command, findings);
        return null;
    }

    /// <summary>The refusal <paramref name="findings"/> make: the first fault's code and words, with every finding a line below; null where none is a fault.</summary>
    private static CommandOutcome? Unready(IReadOnlyList<ReadinessFinding> findings, Func<string, string> refused)
        => findings.FirstOrDefault(finding => finding.Kind == ReadinessKind.Fault) is { } first
            ? new CommandOutcome(first.Code, refused(first.What), findings is [_] ? (first.Command is null ? null : [first.Line]) : [.. findings.Select(finding => finding.Line)])
            : null;

    /// <summary>Warns of <paramref name="line"/>, which a start tells of its paths, where no look at the run's readiness told it before the run was made (<see cref="RunReadiness"/>).</summary>
    private void UnlessReadinessSays(string line)
    {
        if (readiness is null)
        {
            _output.Warn(RunCommand, line);
        }
    }

    /// <summary>Warns of what a session begins with that is no fault: what could not be told, and what a person would want to know.</summary>
    private void SayReadiness(string command, IEnumerable<ReadinessFinding> findings)
    {
        foreach (var finding in findings.Where(finding => finding.Kind is ReadinessKind.Unknown or ReadinessKind.Warning))
        {
            _output.Warn(command, finding.Line);
        }
    }

    /// <summary>
    /// The one wording of a run that holds no definition for a command to go on with - its <c>definition.json</c> not there:
    /// a resume's, an answer's, a changed answer's and an amendment's, before their claim and after it - where the read after
    /// the claim is the session's one (<see cref="Resumed"/>), handed to the take-up (<see cref="FlowResume.Load"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    private static string NoDefinition(OrchestratorLayout layout)
        => $"'{layout.DefinitionFile}' is not there, so run '{layout.Name}' holds no definition to go on with";

    /// <summary>
    /// What a session over a run already made goes on from, once it has claimed the run: the remote workflows the check
    /// resolved kept again in the run's own copy (<see cref="KeepRemotes"/>), then the definition it began with, the state it
    /// left reconciled and held to what <paramref name="entry"/> says, and the run as its records name it.
    /// </summary>
    private (WorkflowDefinition Definition, FlowRunContext Context, FlowResumeState? Resume) Resumed(OrchestratorLayout layout, CheckedEntry entry, string command)
    {
        if (entry.Note is { } note)
        {
            _output.Warn(command, note);
        }

        KeepRemotes(layout, entry.Definition.Name, entry.Remotes);

        var definition = _store.ReadDefinition(layout) ?? throw new HarnessException(HarnessExit.Refused, NoDefinition(layout));

        var resume = new FlowResume(_store, layout, _fileSystem).Load(entry.Definition, definition);

        return (definition, FlowRunContext.Resumed(definition, resume.File), resume);
    }

    /// <summary>How long the steps of the repository's runs work, said by <paramref name="command"/> where the record of it could not be read or written.</summary>
    private FlowStepWorks StepWorks(string command) => new(_fileSystem, _store, line => _output.Warn(command, line));

    /// <summary>
    /// Keeps the remote workflows a run began with in the run's own copy (<see cref="WorkflowCache.OfRun"/>) where it does not
    /// hold them whole, as a session begins - a start's and every later one's alike, each once it has claimed the run, so
    /// nothing is written under a run's folder that no live owner holds and that a deletion could have taken meanwhile.
    /// </summary>
    /// <param name="layout">The run, claimed.</param>
    /// <param name="workflow">The workflow the run began of, which a refusal names.</param>
    /// <param name="remotes">The remote workflows the session's check resolved.</param>
    /// <exception cref="HarnessException">
    /// Something of them could not be written: the session is refused in the cache's code, naming the copy and why.
    /// </exception>
    private void KeepRemotes(OrchestratorLayout layout, string workflow, IReadOnlyList<WorkflowRemoteResolution> remotes)
    {
        try
        {
            WorkflowCache.OfRun(_fileSystem, layout).Keep(remotes);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            throw new HarnessException(ex.ExitCode, $"run '{layout.Name}' began of workflow '{workflow}', and the remote workflows it began with could not be kept with it in '{layout.RemoteWorkflowsDirectory}': {ReportText.Sentence(ex.Message)}", ex);
        }
    }

    /// <summary>
    /// A run fact a template reads that the run's own state does not hold: where the step's instance works -
    /// its agent's worktree, the scratch and plans the run keeps for that agent, the rows it files - and this machine.
    /// Null for every other name, which reads nothing as it did.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The run's own places.</param>
    /// <param name="instance">The instance whose template is filled.</param>
    /// <param name="fact">The fact's name.</param>
    private string? RunFactOf(HarnessContext context, OrchestratorLayout layout, FlowInstance instance, string fact)
    {
        var agent = instance.WorksIn ?? instance.Made;

        return fact switch
        {
            "os" => _platform.PlatformKey,
            "worktree" when agent is not null => _store.ReadAgent(layout, agent)?.WorktreePath(context.Layout),
            "work" when agent is not null => layout.AgentPlaceAt(_fileSystem, agent).WorkDirectory,
            "plans" when agent is not null => layout.AgentPlaceAt(_fileSystem, agent).PlansDirectory,
            "rows" when agent is not null => layout.AgentPlaceAt(_fileSystem, agent).RowsDirectory,
            _ => null,
        };
    }

    /// <summary>
    /// Begins the masks the session keeps its records through (<see cref="SessionMasks"/>), told to what the command leaves
    /// at its end (<see cref="FlowRunReached.Masked"/>): first the secrets the configuration appoints that the key slot
    /// answers, built as every launch's mask is (<see cref="ReasonLaunch.Mask"/>), which holds it - or why it could not be
    /// built, which leaves the output logs without what only it would have masked. Never a failure of the session's: a
    /// slot that cannot be read for a failure no place made (<see cref="KnownCauses.Unplaced"/>) fails each step that reads
    /// it, as it always has. A place the walk could not see past - bare, or carried by a refusal - is never a slot that could
    /// not be read: the masks are said unbuilt, with why, and it is raised, the session answering it as a refusal met inside
    /// it (its first act inside them) - so the output logs leave out what only the mask would have masked, never taking a
    /// mask that was never built for one that holds no secret.
    /// </summary>
    private void BeginMasks(HarnessContext context)
    {
        var masks = SessionMasks.OfSession()!;
        reached?.Masked(masks);
        var (_, unbuilt, place) = MaskOf(context);

        if (unbuilt is not null)
        {
            masks.Unbuilt(unbuilt);
        }

        // The masks are said unbuilt before the place leaves: what is left at the command's end never reads a mask that
        // was never built as one that holds no secret, and leaves out what only it would have masked, saying why.
        if (place is not null)
        {
            ExceptionDispatchInfo.Throw(place);
        }
    }

    /// <summary>
    /// Builds the mask of the output logs the command leaves, where it leaves some (<see cref="FlowRunReached.LeavesLogs"/>), as
    /// soon as it has read the configuration: whatever it then does - an answer handed to an engine running elsewhere, a
    /// refusal before any session begins - its zip is masked as a session's is, a session's own masks added to it.
    /// </summary>
    private void MaskTheLogs(HarnessContext context)
    {
        if (reached is not { LeavesLogs: true })
        {
            return;
        }

        var masks = new SessionMasks();
        reached.Masked(masks);
        var (mask, unbuilt, _) = MaskOf(context);
        masks.Hold(mask);

        if (unbuilt is not null)
        {
            masks.Unbuilt(unbuilt);
        }
    }

    /// <summary>
    /// The mask of the secrets the configuration appoints that the key slot answers (<see cref="ReasonLaunch.Mask"/>), null
    /// where it holds none - or why it could not be built, with the place its read met where one stopped it.
    /// </summary>
    private (Runners.ActionValues? Mask, string? Unbuilt, Exception? Place) MaskOf(HarnessContext context)
    {
        if (Agents.AgentProviders.Resolve(context.Config).Providers is not { } providers)
        {
            return (null, "the configuration's providers do not resolve, so it appoints no secret a mask could be built of", null);
        }

        try
        {
            var mask = new ReasonLaunch(_fileSystem, keyStore, updates, isolation).Mask(context.Layout, providers);

            // A file of the slot that does not read may hold a secret the mask does not.
            return (mask, keyStore.Present(context.Layout).Problems is [var problem, ..] ? $"the key slot could not be read: {problem.TrimEnd('.')}" : null, null);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            return (null, $"the key slot could not be read: {ex.Message.TrimEnd('.')}", null);
        }
        catch (Exception untold) when (KnownCauses.Meaning(untold) is { Defect: false, Untold: not null })
        {
            return (null, $"the key slot could not be read: {untold.Message.TrimEnd('.')}", untold);
        }
    }

    /// <summary>
    /// Says, before a person's own idea is weighed, that its weighing costs beyond the run's budget, where the budget's question
    /// stands open: no other advice is paid for then (<see cref="FlowRecommendation.OverBudget"/>).
    /// </summary>
    /// <param name="questions">The run's questions.</param>
    /// <param name="kind">The kind of the question answered.</param>
    /// <param name="answer">The answer given.</param>
    private void SayWhatItCosts(FlowQuestionsFile questions, string kind, string answer)
    {
        if (answer == FlowQuestions.Idea && questions.Questions.Any(question => question is { State: "open", Kind: FlowQuestions.RunBudget }))
        {
            _output.Info(AnswerCommand, FlowAnswerDoes.WeighedBeyondTheBudget(kind));
        }
    }

    /// <summary>Says that <paramref name="command"/> kept a person's words as typed (<see cref="KeptAsTyped"/>), where <paramref name="why"/> says no mask could be built.</summary>
    private void SayUnmasked(string command, string? why)
    {
        if (why is not null)
        {
            _output.Warn(command, KeptAsTyped(why));
        }
    }

    /// <summary>What a command says where it keeps a person's words that no mask could be built for: that they stand in the run's records as typed, and why.</summary>
    /// <param name="why">Why no mask was built, as a clause.</param>
    private static string KeptAsTyped(string why)
        => $"your words are kept in the run's records as you typed them, a secret among them unmasked: {why}";

    /// <summary>
    /// How a session's engine masks a person's words as it is given them (<see cref="FlowCoordinator.PersonsWordsMasked"/>): by
    /// every mask the session holds as they come. Where the session could not build its configuration's, that is said, once.
    /// </summary>
    /// <param name="warn">Says it.</param>
    private static Func<string, string> WordsMasked(Action<string> warn)
    {
        var masks = SessionMasks.OfSession()!;
        var said = false;

        return words =>
        {
            var (mask, unbuilt) = masks.Current();

            if (unbuilt is not null && !said)
            {
                said = true;
                warn(KeptAsTyped(unbuilt));
            }

            return mask?.Redact(words) ?? words;
        };
    }

    /// <summary>
    /// One session of a run, from its owner claimed to its end: the engine built over the run's records, the answer it
    /// begins with, what was handed to an engine that ended before it took it, then driven - again, where an answer
    /// handed over as it ended settles the question it paused on - and the report written. However it ends, the run is left
    /// in one order (<see cref="FlowRunLeaving"/>): its records closed, then the run let go, then the answer and its line in
    /// the run's log - an end in order and a refusal met inside the session answered so, what the letting go met said after
    /// the answer, which stands, and a defect the answer meets as it is made raised with the session's place and what the
    /// letting go met beside it (<see cref="SessionHeldAsync"/>); a defect the session's work met logged once the run is let
    /// go - a line the log cannot take raised beside it - what the letting go met raised beside it; and whatever else leaves
    /// past every answer - a cancellation that ends the session where it stands, a defect met as its engine session begins,
    /// before its work, or while a refusal's answer is composed - let go as it leaves and raised, unanswered and unlogged, what the letting go met
    /// beside it (<see cref="FlowRunLeaving.HoldAsync{T}"/>). An answer it begins with that the
    /// command handed over first (<c>Inbox</c>, the entry's id) is that entry: weighed under its id, so the run records
    /// one outcome of it, and the inbox named on every exit. A command whose hold of the run began before the session - the
    /// answer command's, which weighs what it handed over once it holds the run - hands that hold in
    /// (<paramref name="held"/>), so it leaves the run in one hold; null where the session's hold is the command's whole.
    /// </summary>
    private async Task<CommandOutcome> SessionAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        string command,
        FlowRunClaimed claimed,
        Func<(WorkflowDefinition Definition, FlowRunContext Context, FlowResumeState? Resume)> begin,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        FlowInterrupts? interrupts,
        bool json,
        CancellationToken cancellationToken,
        bool again = false,
        FlowRunLeaving? held = null)
    {
        // What leaves the session past every answer of its own - a cancellation that ended it where it stood, a defect -
        // lets the run go as it leaves, where no exit let it go first, and what the letting go met, unsaid yet, is raised
        // beside it, neither hiding the other: the command's one hold of the run (FlowRunLeaving.HoldAsync).
        var leaving = held ?? new FlowRunLeaving(_owner, layout, claimed.Handed, line => _output.Warn(command, line));

        try
        {
            return await leaving.HoldAsync(() => SessionHeldAsync(context, layout, command, claimed, begin, answered, interrupts, json, leaving, cancellationToken, again)).ConfigureAwait(false);
        }
        finally
        {
            // The session's interrupts are counted for the whole of it, every drive of it alike, and cleared at its end.
            interrupts?.SessionEnded();
        }
    }

    /// <summary>
    /// A session of the run while it holds the run (<see cref="SessionAsync"/>). Its end in order is composed while its
    /// records are open, a refusal met inside it once the unwinding closed them, and each is answered once they are closed,
    /// the run let go first (<see cref="FlowRunLeaving.Answer{T}"/>): a place the letting go meets said after the answer,
    /// which stands, where the session said none before it, and an owner it could not let go said after it in a line of its
    /// own. A defect its work met is logged once its records are closed and the run let go, and raised beside what the
    /// letting go met (<see cref="FlowRunLeaving.Beside"/>) and whatever kept the log from taking its line.
    /// </summary>
    private async Task<CommandOutcome> SessionHeldAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        string command,
        FlowRunClaimed claimed,
        Func<(WorkflowDefinition Definition, FlowRunContext Context, FlowResumeState? Resume)> begin,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        FlowInterrupts? interrupts,
        bool json,
        FlowRunLeaving leaving,
        CancellationToken cancellationToken,
        bool again)
    {
        var said = new List<string>();
        var inbox = answered?.Inbox is not null;
        var offered = new Offered();
        var waited = new List<Waited>();

        // Whether the session was driven past the answer it began with, whether what became of what was handed to it is
        // said already, and what became of the command's own answer: what each exit of the session answers by.
        var driven = false;
        var told = false;
        FlowWeighed? own = null;

        // Whether the command's own answer, given straight to the session's start - under no inbox entry - was taken there:
        // the session's end says what it did where the session was driven, and what became of what was handed to the
        // session says it where the session ended before (SayWhatWasHandedOver).
        var takenStraight = false;

        // The places the walk could not see past met once the session's work was whole, the first named: every exit of the
        // session says them beside what it ends with, never thrown past what it writes.
        PlaceMet? met = null;

        // The session holds its run from here to its end: what it finds of where its trees are, and of the machine's gh
        // login, it finds once, for every layer its work passes through.
        using var session = EngineSession.Begin();

        // What the session says before anything else: a dead owner it reclaimed, or what a start could not hold its
        // checkout to, and what its claim says of what it took (FlowRunClaimed.TakenUp).
        said.AddRange(claimed.Lines);

        // To the person at the terminal alone, as the session begins: no answer of the session's says it, nor any document.
        if (!json)
        {
            _output.Info(command, ItemViewReports.HowToLook(layout.Name));
        }

        // Cut off by its terminal, the session answers for the run as every command over it does, the session itself
        // left where it stands.
        interrupts?.CutOffAnsweredBy((drain, hardStop) => CutOff(layout, command, drain, inbox, json, hardStop));

        // How the session ends - in order, composed while its records are open, or by a refusal met inside it, composed once
        // the unwinding closed them - answered once they are closed: the run's event log and its writer's claim ended with
        // the block that opened them, so a command that claims the run as it is let go never meets them held.
        (CommandOutcome Outcome, FlowRunResult Answer, PlaceMet? Met) exit;

        try
        {
            // The session's masks begun inside it: a place their slot's read meets is answered as any refusal met inside the
            // session is - its records named, its line in the run's log - never raised past the session's answer.
            BeginMasks(context);
            var (definition, runContext, resume) = begin();

            Action<string> warn = line => _output.Warn(command, line);

            // What a session before this one left of a fold it was killed in: nothing takes that part for the whole
            // before its step has gone again.
            if (resume is not null)
            {
                var part = await new FoldLedger(_store, _fileSystem, _clock).PartWayAsync(_gitClient, layout, context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);
                resume = resume with { FoldsPartWay = [.. part.Select(fold => fold.Fold.Instance)] };
            }

            // The records carry the request the claim handed on to the session until its engine acts on it (FlowState.Handed), so
            // a start that never goes on leaves it handed on in the run's state, for the session's answer to say it stays.
            using var records = new FlowRunRecords(_fileSystem, _store, layout, runContext, _clock, warn, claimed.Held, leaving.Closing, resume?.EventsRead);

            // The one tree the run's lists of paths are read against for its whole life - the tree of the commit it started
            // from, which no fold of the run changes - read once for the session: the plan's check, the holds, a step's
            // writes and a fold's within ask it alike. One that could not be read is warned of once, through the records'
            // warner, and every refusal its reading causes says why too.
            var startTree = await SubmoduleMends.WithSubmodulesAsync(
                await TreeDirectories.AtAsync(_gitClient, context.Layout.MainCheckoutRoot, runContext.StartCommit, _platform.PathComparison, cancellationToken).ConfigureAwait(false),
                _gitClient,
                _fileSystem,
                context.Layout.MainCheckoutRoot,
                cancellationToken).ConfigureAwait(false);

            if (startTree.UnreadWarning is { } unread)
            {
                warn(unread);
            }

            // What another process that waits for this one's launches, or is refused over them, says of it.
            pins?.Records?.Works($"run {layout.Name}");

            // The room its agents' worktrees need, read once: what the main checkout's HEAD holds as the session begins.
            var treeRoom = treeRooms is null || !FlowScope.Of(definition).All.Any(placed => placed.Step.Type == "create-agent" || (placed.Step.Type == "reason" && WorkflowStepTypes.MakesAgent(placed.Step)))
                ? null
                : await treeRooms.OfAsync(context, layout.Name, command, warn, cancellationToken).ConfigureAwait(false);

            // Every step is handed the run it belongs to, and each create-agent step the model its agent is made for,
            // resolved from the configuration as the definition's check resolves it; a run step claims its tree as the
            // configuration's runners say a run of it writes there. The inputs are what the run's steps read - a file
            // input the copy the run made of it as it started, where its records say it keeps one, else as given - in
            // every session alike; its records keep them as given.
            var looks = Looks?.Invoke() ?? default;
            var coordinator = new FlowCoordinator(
                definition,
                looks.Runner?.Invoke(_runner) ?? _runner,
                new ConfiguredRunnerFacts(context.Config, new FlowEarlierIssues(_store, _fileSystem, context.Layout, layout.Name), treeRoom),
                _clock,
                FlowInputs.AsRead(definition, runContext.Inputs, layout),
                looks.Records?.Invoke(records) ?? records,
                resume,
                layout.Name,
                new FlowRunPlace(context.Layout.MainCheckoutRoot, layout.Name, runContext.StartCommit, definition, runContext.Branch) { StartTree = startTree, Inputs = runContext.Inputs },
                Agents.AgentProviders.Resolve(context.Config).Providers is { } providers
                    ? WorkflowValidator.AgentModels(
                        definition,
                        providers,
                        (named, owner) => WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout).ReadText(context.Layout, owner ?? definition.Name, named, "an agent definition"))
                    : null,
                (owner, named) => WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout).ReadText(context.Layout, owner ?? definition.Name, named, "a workflow file"),
                (run, agent, token) => DeleteReadingAgentAsync(_store, _agents, _log, warn, context.Layout.MainCheckoutRoot, layout, agent, token),
                new AdvisorRunner(_contextLoader, _platform, _store, agentRunner, _fileSystem, keyStore, _output, isolation, _owner, worktrees, _gitClient, updates, _clock, treeRooms, legTools),
                updates: () => _store.ReadFlowUpdates(layout),
                workflowFileIfThere: named => WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout).ReadTextIfThere(context.Layout, definition.Name, named, "a workflow file"),
                runFacts: (instance, fact) => RunFactOf(context, layout, instance, fact),
                agentLive: agent => _store.ReadAgent(layout, agent) is { State: Orchestration.AgentStates.Live },
                startTreeDirectories: startTree.Meeting,
                newestCommit: () => FoldLedger.NewestCommit(_store.ReadFolds(layout)))
            {
                Looks = looks,
                PersonsWordsMasked = WordsMasked(warn),
            };
            looks.Made?.Invoke(coordinator);
            var before = _store.ReadFlowQuestions(layout);

            // What a session before this one recorded and left queued - an amendment given while no engine ran - is
            // taken first of what the session hands its engine, before the command's answer, the inbox's take and the
            // request the claim handed on, for the next session of the run takes it first.
            said.AddRange(coordinator.TakeQueuedUpdates());

            if (answered is { } given)
            {
                // The session begins with the command's own act: an answer to its open question, or - where it changes
                // one already given - a change held to its window and to once by the engine, which says why where it
                // was not taken. An answer the command handed over first is its inbox entry, weighed under the entry's
                // id by the one owner of an entry weighed once: taken or refused, the run's records hold it under that
                // id, so the inbox's pass below never weighs it a second time, and the poller empties it as settled. The
                // command met it unweighed once it held the run - one a session before weighed is the command's to
                // answer, before any session (AnswerOfWeighed) - so this session weighs it first. One to a question owing
                // the recommendation this session's start seeks - it was handed to a live engine, which takes it as it
                // seeks that - waits for the advice, and the session goes on: what became of it is answered once the
                // session has weighed it, below.
                string? problem;
                bool taken;

                if (again)
                {
                    taken = coordinator.TryChangeAnswer(given.Answer, given.Text, out problem, AnswerCommand, given.Question);
                }
                else if (given.Inbox is { } entry)
                {
                    var handed = coordinator.WeighHandedOver(given.Question, given.Answer, given.Text, AnswerCommand, entry);
                    offered[entry] = handed;
                    taken = handed is not { IsCompletedSuccessfully: true, Result.How: FlowHandedOver.Refused };
                    problem = taken ? null : handed.Result.Problem;

                    if (!handed.IsCompleted)
                    {
                        waited.Add(new Waited(entry, given.Answer, given.Question, handed));
                    }
                }
                else
                {
                    taken = coordinator.TryAnswer(given.Question, given.Answer, given.Text, out problem, AnswerCommand);
                }

                if (!taken)
                {
                    throw new HarnessException(HarnessExit.Refused, problem!);
                }

                takenStraight = given.Inbox is null;
            }

            // What was handed to an engine whose session ended before it took it is this session's to take - an answer to
            // a question owing the recommendation this session's start seeks waiting for that advice, as one handed to a
            // live engine's start does - and what cannot be read of it is said and left for the next session: the
            // command's own answer, recorded above, stands, and the run is driven on. What it takes, the poller empties
            // from the inbox at its first read. A place the take meets ends the session where it stands, before it is
            // driven, the inbox it stopped in named among the records all the same (Guarded).
            var (_, seenAtStart, untoldAtStart) = Guarded("handed to the engine as its session began", said, counted => TakeInbox(layout, coordinator, offered, said, counted, waited));
            inbox |= seenAtStart > 0;

            if (untoldAtStart is { } place)
            {
                ExceptionDispatchInfo.Throw(place);
            }

            FlowSessionEnd end;
            bool byThePlace;
            string? unemptied;
            driven = true;

            // What an engine that ended left asked, which the claim handed on to this session in the run's state, is handed to
            // its engine as its drive begins - after the queued updates, the command's answer and the inbox's take, and before
            // the engine's start, as the first poll hands what it reads - so the engine stands on it as its start begins, and
            // the write that ends that start takes it out of the state as acted on: a start that never goes on leaves it there,
            // for the run's next claim (FlowState.Handed, IFlowRecords.Unstand). It is what the session's records hold handed on
            // by now, never what the claim handed them: one a write made since closed is carried out by no engine.
            _ = coordinator.HandOn(records.Handed?.Asked);

            while (true)
            {
                (end, var drove) = await DriveAsync(layout, command, coordinator, claimed.Owner, interrupts, offered, cancellationToken).ConfigureAwait(false);

                // The last poll, the poller stopped: where an answer it takes settles the question the session paused
                // on, the run is driven again - a removal of it from the inbox that fails is tried again by that drive's
                // poller, for it is taken, while a place the emptying meets stops the run, said beside the session's end
                // below - and that drive's start takes what the engine stands on after the poll, as the line says.
                var (taken, seen, asked, standing, lastPolled) = LastPoll(layout, coordinator, claimed.Owner, offered, said);
                inbox |= seen > 0;
                (unemptied, var unemptiedAt) = Empty(layout, offered);

                // Every place met once the session's work was whole, in the order met - its way out's (a read-only agent's deletion's,
                // an advice's its end took), the poller's, the last poll's, the inbox's emptying of what it settled - is
                // said beside the session's end, which stands, and the run is never driven on past it. The place ended
                // the session where the poller's own pause (FlowPauseRequest.Poller) paused the run - which only a place
                // the poller met leaves standing, for a defect it met ends the session as a defect does; never a person's
                // pause, which keeps its 130 - or where an answer the last poll took before any place would have driven
                // it on.
                met = PlaceMet.With(PlaceMet.With(drove, lastPolled), unemptiedAt);
                var drivesOn = taken > 0 && end is { Status: FlowRunStatus.Paused, Pause: null };
                byThePlace = drivesOn || end is { Status: FlowRunStatus.Paused, Pause.Cause: FlowPauseRequest.Poller };
                var goesOn = drivesOn && met is null;

                if (asked is { } handed && goesOn && AskedAsTheSessionEnded(handed, standing) is { } line)
                {
                    said.Add(line);
                }

                if (goesOn)
                {
                    continue;
                }

                break;
            }

            // What became of what was handed to the session is said once it is over, by the one owner every exit of the
            // session says it by - the command's own answer among it, read from what the session weighed.
            (own, var settled) = SayWhatWasHandedOver(layout, answered, takenStraight: false, waited, offered, () => unemptied, said, ref met);
            told = true;
            inbox |= settled;

            var flow = _store.ReadFlow(layout)
                ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.FlowFile}' is not there after the session of run '{layout.Name}', which writes it at every change");

            // Before the run's report is made, which says how each of its agents stands.
            var kept = await DeleteReadOnlyAgentsAsync(
                flow.Status,
                end.ReadOnlyAgents,
                agent => DeleteReadingAgentAsync(_store, _agents, _log, warn, context.Layout.MainCheckoutRoot, layout, agent, CancellationToken.None, keepsChanged: true),
                agent => OrchestrationReports.DeleteAgentLine(layout.Name, agent),
                cancellationToken).ConfigureAwait(false);

            // Of a run that is over, done or failed: one that is paused or stopped is a person's to go on with at once, or was told to
            // end at once. The run's own state is on the disk by now, so whoever reads it reads it as ended while this goes on.
            Space.LeftoversTaken? freed = null;

            if (leftovers is not null && flow.Status is nameof(FlowRunStatus.Done) or nameof(FlowRunStatus.Failed))
            {
                _output.Info(command, "looking for what nothing uses any more, here and on the hosts runs of this repository used");
                freed = await leftovers.AtTheEndAsync(context.Layout.MainCheckoutRoot, layout, cancellationToken).ConfigureAwait(false);
                said.AddRange(freed.Lines());
            }

            FlowStepGraph.PutAwayRunPages(_fileSystem, _output, layout, flow);
            // The session is leaving the run: its report names each open question's next step as no engine running it
            // would, whatever owner the records still name as it is written.
            var source = SourceOf(layout, flow, FlowEngineState.NoEngine, _store.ReadDefinitionOrWhy(layout), FlowReportThresholds.Of(context.Config));
            var questions = source.Questions;
            // The session's end in its code and words, a place met once its work was whole said after them: 13 where the
            // session ended done or the place ended it, its own code otherwise (KnownCauses.AfterTheEnd).
            var ending = new CommandOutcome(ExitOf(end, flow), FlowReports.WithNotRun(end.Summary, flow));

            CommandOutcome Closing() => met is null ? ending : KnownCauses.AfterTheEnd(ending, met.Met, byThePlace);
            var (left, unwritten) = WriteReport(source, Closing());

            // How long the steps of a run that ended worked is kept for the runs after it: said where it could not be, and nothing else of the end comes of it.
            if (flow.Status is nameof(FlowRunStatus.Done) or nameof(FlowRunStatus.Failed) or nameof(FlowRunStatus.Stopped) && FlowPlaced.OrWhy(flow, definition, layout).Placed is { } placedSteps)
            {
                StepWorks(command).Record(context.Layout, placedSteps, _clock.GetUtcNow());
            }

            // The report is of the run's records, which hold nothing of a tree its end could not delete: said with the rest.
            left = [.. left, .. kept];

            // The report's write is the end's last step on its way out, never answered as an end of its own: a place it meets,
            // bare or carried by a refusal, is met as every other on the way is (PlaceMet.With, kept after every one met
            // before it), said after the end in its words and in the code KnownCauses.AfterTheEnd gives it - 13 where the session
            // ended done or the place ended it, its own otherwise; a failure no place made - a full disk - is said after the
            // end as every keeping on the way out is (KnownCauses.MetOnTheWayOut): an end done then failed in that failure's own
            // code (16 where a file failed), any other end
            // keeping its own code - a question's pause 1, a pause or a stop asked of the run 130, a failure its own.
            var placed = unwritten is null ? null : PlaceMet.Of(unwritten);
            met = PlaceMet.With(met, placed?.Met);
            var closing = unwritten is not null && placed is null ? KnownCauses.MetOnTheWayOut(Closing(), unwritten) : Closing();
            var (code, summary) = (closing.ExitCode, closing.Message);
            var named = RecordsOf(layout, inbox, flow);

            if (again && answered is { Answer: FlowQuestions.Idea } typed && questions?.Of(typed.Question)?.Ideas is [.., var newest])
            {
                // What was said of the words given to change the answer: the question they were given to is open no more, so nothing else says it.
                said.Add($"question '{typed.Question}': {newest.Said()}");
            }

            var result = new FlowRunResult(
                flow.Status,
                layout.Name,
                summary,
                questions?.Open ?? [],
                AnsweredSince(before, questions),
                end.PassedOver,
                end.Pause is { } pause ? HandedOff(layout, flow, pause.Handoffs) : [],
                left,
                flow.Spent,
                code,
                named)
            {
                Blocking = FlowBlocker.Holding(flow, FlowInstanceTree.Of(flow)),
                Critical = FlowBlocker.Critical(flow),
                Freed = freed,
            };
            var (outcome, answer) = SessionAnswer(layout.Name, answered, own, new FlowSessionSaid(summary, code), wentOn: true, result, said, [.. left, .. result.RecordLines], met?.Met);
            exit = (outcome, answer, met);
        }
        catch (Exception ex) when (!KnownCauses.Stopped(ex) && KnownCauses.MeaningAmong(ex) is { Defect: false } meaning)
        {
            // An end met inside the session that is no defect - a refusal: an answer the run does not take, a state that
            // cannot be taken up, a definition changed, a record the session's end could not read; a place the walk could
            // not see past that ended the session where it stood, at its start's take of the inbox among them; a cause the
            // tool knows; a failure of a file - a full disk is no defect of the tool's - by itself or met beside another end
            // - is answered as what it means, read by the one reader of what was raised, by itself or together with more
            // (KnownCauses.MeaningAmong), never by the type several were raised together as, naming the run's records as they stand; the
            // report is the last session's, for a session ended so is none. The place the end carries joins the places met:
            // every exit of the session says each, in the order met (FlowService.PlaceMet.With), and the end's own
            // words name its own place. What became of what was handed to the session
            // is said by the one owner its end in order says it by, where that end did not say it already: an answer a
            // refused start weighed was handed back, for the start wrote nothing, and stays in the inbox; one weighed and
            // settled leaves it now, as what a session settled does at its end; the command's own answer, refused as the
            // session's start weighed it, is the command's refusal here too, the session's own end said after it where the
            // session went on, and the place met said after the refusal; and one it gave straight to the start, taken there,
            // is said taken where the session ended before it was driven.
            met = PlaceMet.With(met, meaning.Untold);

            if (!told)
            {
                (own, var handed) = SayWhatWasHandedOver(
                    layout,
                    answered,
                    takenStraight && !driven,
                    waited,
                    offered,
                    () =>
                    {
                        var (unemptied, unemptiedAt) = Empty(layout, offered);
                        met = PlaceMet.With(met, unemptiedAt);
                        return unemptied;
                    },
                    said,
                    ref met);
                inbox |= handed;
            }

            // The run's state as it stands, read for the answer: a place the read meets - the one that ended the session,
            // where it stands still, or another - is kept as every place met is, and the run's records are named all the
            // same, for they are there, unread.
            PlaceMet? unread = null;
            var flow = SafeRead(() => _store.ReadFlowState(layout), ref unread);
            met = PlaceMet.With(met, unread?.Met);

            // The end in its code and words, everything met on the way but the end's own place said after them, in the order
            // met - a failure met beside that place in its own words, never dropped with it (PlaceMet.Beyond): the place never
            // ended it (KnownCauses.MetOnTheWayOut, KnownCauses.AfterTheEnd).
            var ending = new CommandOutcome(meaning.ExitCode, meaning.Message);
            var closing = PlaceMet.Beyond(met, meaning.Untold is { } endsAt ? PlaceMet.Of(endsAt) : null) is { } beyond ? KnownCauses.MetOnTheWayOut(ending, beyond) : ending;
            IReadOnlyList<FlowRecordPath> records = flow is not null || unread is not null ? RecordsOf(layout, inbox, flow) : inbox ? [new FlowRecordPath("inbox", layout.InboxFile)] : [];
            var result = FlowRunResult.Empty(closing.ExitCode, closing.Message) with
            {
                Run = layout.Name,
                Status = flow?.Status,
                Spent = flow?.Spent,
                Records = records,
            };
            var (outcome, answer) = SessionAnswer(layout.Name, answered, own, new FlowSessionSaid(closing.Message, closing.ExitCode), driven, result, said, [.. records.Select(record => record.Line)], met?.Met);
            exit = (outcome, answer, met);
        }
        catch (Exception ex) when (!KnownCauses.StoppedWithoutDefect(ex))
        {
            // A stop - read as what it began as (KnownCauses.Stopped), never by the type it was raised together with more
            // as - passes both catches, to end the session as every stop does, save one raised together with a defect, which
            // stays the defect it is (KnownCauses.StoppedWithoutDefect). A defect, in the run's log too, for whoever reads it later; the session's own answer is its. Its records closed
            // by the unwinding, the run is let go before the line is written, whatever the letting go meets: a place met once
            // the session's work was whole, what the letting go met - a place, an owner left standing, a defect of its own -
            // and whatever keeps the log from taking the line are each raised beside it, neither hiding the other
            // (KnownCauses.BesideFailure, the words of an end that carried a place kept; FlowRunLeaving.Beside): the defect
            // stays one, all said.
            var raised = KnownCauses.BesideFailure(ex, met?.Met);
            raised = leaving.Beside(raised) ?? raised;

            try
            {
                _ = _log.Append(
                    layout,
                    layout.Name,
                    command,
                    CommandOutcome.Failed(KnownCauses.MeaningAmong(raised).ExitCode, $"the session ended by a defect: {ReportText.Sentence(raised.Message)}"));
            }
            catch (Exception logged)
            {
                // The line the run's log could not take is said beside the defect, never dropped: a failure no place made in
                // words that name the log and the line it kept out, as the log's own answer says one (OrchestrationLog.Record);
                // a place, a refusal that carries one, or another defect as it came.
                raised = KnownCauses.BesideFailure(
                    raised,
                    KnownCauses.Unplaced(logged)
                        ? KnownCauses.UnplacedInOtherWords(logged, why => $"its log '{layout.LogFile(layout.Name)}' could not take the line of the session's defect: {why}")
                        : logged);
            }

            if (!ReferenceEquals(raised, ex))
            {
                throw raised;
            }

            throw;
        }

        // The session's records closed - the block that opened them is left - the run is let go, and then the session
        // answers: a place the letting go met said after the answer, after every place the session met before it, which the answer says - whether or not the session met any, and none said again (PlaceMet.Beyond); an owner it could not let go in a line of its own, either way (Released). A defect the answer meets as it
        // is made leaves with the session's own place and what the letting go met beside it (FlowRunLeaving.Answer).
        return leaving.Answer(
            (released, left) =>
            {
                var (place, beside) = Released(layout, exit.Met, released);
                var outcome = left.Count == 0 ? exit.Outcome : exit.Outcome with { Details = [.. exit.Outcome.Details ?? [], .. left] };
                return Ended(layout, command, outcome, exit.Answer, json, PlaceMet.Beyond(place, exit.Met), beside);
            },
            exit.Met?.Met);
    }

    /// <summary>
    /// What letting the run go met (<see cref="FlowRunLet"/>), as an answer in order says it: a place met after the owner joins
    /// the places met before it (<see cref="PlaceMet.With"/>), each said in the order met, and what kept the owner is
    /// said in a line of its own, whatever else was met (<see cref="LetGoBeside"/>) - but where the owner is itself the first
    /// place met, which the answer then ends on, with a place met after it beside it. What was met is read by the one reader
    /// of an end (<see cref="KnownCauses.MeaningAmong"/>): a defect raised once the answer's line is written, a place among
    /// the places, and a failure no place made - a full disk - said after the answer in its own words and code
    /// (<see cref="KnownCauses.MetOnTheWayOut"/>), never as a defect.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="met">The places met before the letting go; null where none was.</param>
    /// <param name="let">What the letting go came to; null where an exit said it already.</param>
    private static (PlaceMet? Met, LetGoBeside? Beside) Released(OrchestratorLayout layout, PlaceMet? met, FlowRunLet? let)
    {
        if (let is null or { Kept: null, Met: null })
        {
            return (met, null);
        }

        var meaning = let.Met is { } last ? KnownCauses.MeaningAmong(last) : null;
        var defect = meaning is { Defect: true } ? let.Met : null;
        var place = meaning is { Defect: false, Untold: not null } ? let.Met : null;
        var failed = meaning is { Defect: false, Untold: null } ? let.Met : null;

        if (met is null && let.Kept is { } owner && PlaceMet.Of(owner) is { } first)
        {
            return (PlaceMet.With(first, place), defect is null && failed is null ? null : new LetGoBeside(null, defect, failed));
        }

        return (
            PlaceMet.With(met, place),
            let.Kept is null && defect is null && failed is null ? null : new LetGoBeside(let.Kept is { } kept ? FlowRunOwner.Standing(layout, kept) : null, defect, failed));
    }

    /// <summary>
    /// What letting the run go met that an answer says beside its end, no place it ends on (<see cref="Released"/>): the owner
    /// left standing, in a line of its own after the answer, its code kept; and a defect, raised as it came once the answer's
    /// line is written.
    /// </summary>
    /// <param name="Owner">The line that says what kept the owner; null where it was let go, or the answer ends on it.</param>
    /// <param name="Defect">The defect the letting go met; null where none.</param>
    /// <param name="Failed">A failure no place made that the letting go met, said after the answer in its own words and code (<see cref="KnownCauses.MetOnTheWayOut"/>); null where none.</param>
    private sealed record LetGoBeside(string? Owner, Exception? Defect, Exception? Failed = null);

    /// <summary>
    /// Drives one session of the run to its end - the poller reading what another process asked of the engine beside
    /// it. Nothing cancels the session's own waiting: its hard stop - the second interrupt, a stop asked through
    /// <c>stop.json</c>, or a cancellation of <paramref name="cancellationToken"/> - asks the engine to stop where it
    /// stands, and the engine's loop, which alone owns the graph, cancels what is in flight and ends the session in
    /// order, stopped, its records saying so. A session cut off part way would leave its steps for a later session to
    /// take for stopped ones; how long the stop may take is the terminal's to bound (<see cref="FlowTerminal"/>). Beside
    /// the session's end, what stopped the poller, where something did - the run is paused by then, by the poller's own
    /// pause (<see cref="FlowPauseRequest.Poller"/>) unless one was asked before it: a place the walk could not see past,
    /// which the session's caller says beside its end - 13 where the poller's own pause paused the run, a pause asked
    /// before keeping its own code with the place said after it (<see cref="KnownCauses.AfterTheEnd"/>) - or a defect,
    /// which ends the session as a defect does, raised beside what its way out met - a place, or a refusal that carries one
    /// in its own words (<see cref="KnownCauses.BesideFailure"/>, which raises a bare place beside it as every part is, <see cref="KnownCauses.Together"/>);
    /// where the session itself raised, what stopped the poller is raised beside what it raised, neither hiding the other
    /// (<see cref="KnownCauses.BesideFailure"/>).
    /// </summary>
    /// <returns>
    /// The session's end, and every place met beside it once its work was whole, in the order met (<see cref="PlaceMet"/>):
    /// its way out's (<see cref="FlowSessionEnd.MetOnTheWayOut"/>), then the poller's, which paused the run - both kept where
    /// both met one; null where none was.
    /// </returns>
    private async Task<(FlowSessionEnd End, PlaceMet? Met)> DriveAsync(
        OrchestratorLayout layout,
        string command,
        FlowCoordinator coordinator,
        RunOwner engine,
        FlowInterrupts? interrupts,
        Offered offered,
        CancellationToken cancellationToken)
    {
        using var poll = new CancellationTokenSource();
        using var outer = cancellationToken.Register(coordinator.RequestStop);

        interrupts?.BoundTo(coordinator);
        var polling = PollAsync(layout, command, coordinator, engine, offered, poll.Token);
        FlowSessionEnd end;

        try
        {
            end = await coordinator.RunAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ending)
        {
            // What ended the session is raised beside what stopped the poller - a place or a defect - neither hiding the
            // other.
            var raised = KnownCauses.BesideFailure(ending, await PolledAsync().ConfigureAwait(false));

            if (ReferenceEquals(raised, ending))
            {
                throw;
            }

            throw raised;
        }

        var stopped = await PolledAsync().ConfigureAwait(false);

        if (stopped is not null && KnownCauses.Meaning(stopped) is not { Defect: false, Untold: not null })
        {
            // The poller's defect, which paused the run, ends the session as a defect does - in its own code and words, in
            // the answer and the run's log - never as the pause a person asks for, raised beside a place the session's way
            // out met, neither hiding the other; alone, it is raised again where the poller met it, its trace kept.
            ExceptionDispatchInfo.Throw(KnownCauses.BesideFailure(stopped, end.MetOnTheWayOut));
        }

        return (end, PlaceMet.With(PlaceMet.With(null, end.MetOnTheWayOut), stopped));

        // The poller stopped, and what it answered: the place it could not see past or the defect it met, where one
        // stopped it.
        async Task<Exception?> PolledAsync()
        {
            await poll.CancelAsync().ConfigureAwait(false);
            var untold = await polling.ConfigureAwait(false);
            interrupts?.Unbound();
            return untold;
        }
    }

    /// <summary>
    /// Reads what another process asked of the engine - at once, then every <see cref="FlowTimings.PollEvery"/>: a pause
    /// or a stop in <c>stop.json</c>, an answer, a changed answer or an amendment in <c>inbox.json</c> - and hands each to
    /// the engine, which alone applies it. It never waits on what it handed: each is offered, and emptied from the inbox
    /// once the loop has taken or refused it. What a tick meets that can pass - a file being replaced, a lock held - is said once and read again
    /// at the next; anything else is said, and the run is asked to pause rather than be left with nobody reading what
    /// is asked of it, by the poller's own pause (<see cref="FlowPauseRequest.Poller"/>), and what stopped it is handed
    /// back: a place the walk cannot see past, resumable - the session ends 13 naming it where the poller's own pause
    /// paused the run, and a pause a person asked before keeps its own code, the place said after it - or a defect, which
    /// ends the session as a defect does, never as the 130 a pause or a stop asked of the run ends it with.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command whose session it is.</param>
    /// <param name="coordinator">The engine.</param>
    /// <param name="engine">The session's owner, as its claim wrote it: what every request the poll takes is handed to (<see cref="FlowHanded.To"/>).</param>
    /// <param name="offered">What the session offered the engine of the inbox, by entry.</param>
    /// <param name="cancellationToken">Stops the poller.</param>
    /// <returns>The place the walk could not see past or the defect, where one stopped it; null otherwise.</returns>
    private async Task<Exception?> PollAsync(OrchestratorLayout layout, string command, FlowCoordinator coordinator, RunOwner engine, Offered offered, CancellationToken cancellationToken)
    {
        var said = new HashSet<string>(StringComparer.Ordinal);

        // Each failure no place made is said once, in its own words, and read again at the next poll.
        void Untaken(Exception ex, string what) => Said(ex, $"{what} could not be taken: {ex.Message.TrimEnd('.')}; it is read again at the next poll");

        void Said(Exception ex, string line)
        {
            if (said.Add(ex.Message))
            {
                FlowTerminal.Warn(_output, command, line);
            }
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // Taken into the run's state, then removed (IFlowRecords.Hand): a read that failed stays where it is, read
                // again at the next poll, and a request whose file could not lose it is handed on all the same, the file
                // removed by the next poll - apart from the inbox, whose answers are offered all the same.
                Tick(
                    layout,
                    coordinator,
                    engine,
                    offered,
                    untaken => Untaken(untaken, $"what was asked of the engine of run '{layout.Name}' through '{layout.StopFile}'"),
                    unremoved => Said(unremoved, FlowStopAsked.Unremoved($"the engine of run '{layout.Name}'", layout.StopFile, unremoved.Message)));
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                Untaken(ex, $"what was handed to the engine of run '{layout.Name}'");
            }
            catch (Exception untold) when (KnownCauses.Meaning(untold) is { Defect: false, Untold: not null })
            {
                // A place the walk could not see past, or a refusal raised carrying one - never taken for a record that
                // could not be read, read again at the next poll.
                FlowTerminal.Warn(_output, command, $"the engine of run '{layout.Name}' can no longer read what is asked of it: {untold.Message.TrimEnd('.')}; the run is asked to pause");
                coordinator.RequestPause(FlowPauseRequest.Poller);
                return untold;
            }
            catch (Exception ex)
            {
                FlowTerminal.Warn(_output, command, $"the engine of run '{layout.Name}' can no longer read what is asked of it ({ex.GetType().Name}: {ex.Message.TrimEnd('.')}); the run is asked to pause");
                coordinator.RequestPause(FlowPauseRequest.Poller);
                return ex;
            }

            try
            {
                await Task.Delay(_timings.PollEvery, _clock, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// One poll: the request taken and handed on, what the loop has settled emptied from the inbox, and each answer, change
    /// of an answer and amendment not yet offered offered under its entry's id - which the loop weighs once, never again
    /// where the run's records already hold it - and the run's notes handed on, where some came since. A request the take could not take for a failure no place made - a
    /// <c>stop.json</c> that does not read or could not be read, or a state that could not be written to take it - is handed
    /// to <paramref name="untaken"/> and stays where it is, apart from the inbox: it never keeps an answer handed to the
    /// engine from being offered, nor what the loop settled from being emptied.
    /// One taken into the run's state whose file could not lose it is the engine's all the same, its removal's failure handed
    /// to <paramref name="unremoved"/>.
    /// </summary>
    private void Tick(OrchestratorLayout layout, FlowCoordinator coordinator, RunOwner engine, Offered offered, Action<Exception> untaken, Action<Exception> unremoved)
    {
        try
        {
            if (coordinator.TakeAsked(engine).Unremoved is { } failed)
            {
                unremoved(failed);
            }
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            untaken(ex);
        }

        Settle(layout, offered);

        var inbox = _store.ReadInbox(layout);

        // Every answer, change of an answer and amendment handed over is offered at the poll that first reads it, as
        // the command that handed it over says: the loop weighs each once, a change within its window as from the
        // moment the command stamped, and an amendment against the gates as the run then stands.
        foreach (var entry in inbox?.Answers ?? [])
        {
            if (!offered.ContainsKey(entry.Id))
            {
                offered[entry.Id] = coordinator.OfferAnswerAsync(entry.Question, entry.Answer, entry.Text, AnswerCommand, entry.Id, entry.Again, entry.At);
            }
        }

        foreach (var entry in inbox?.Amendments ?? [])
        {
            if (!offered.ContainsKey(entry.Id))
            {
                offered[entry.Id] = coordinator.OfferAmendmentAsync(entry.Text, entry.Through ?? AmendCommand, entry.Id, entry.At, entry.Disagreement);
                _ = offered.Amendments.Add(entry.Id);
            }
        }

        // The notes sent to the work items' agents, by an agent of the run or by a person: the whole record, where it holds
        // more than the engine was handed. It is the engine that gives each, to a step that can take it.
        if (_store.ReadNotes(layout) is { } notes && notes.Notes.Count > offered.Notes)
        {
            offered.Notes = notes.Notes.Count;
            coordinator.TakeNotes(notes);
        }
    }

    /// <summary>
    /// The last poll of a session, its poller stopped: a pause or a stop asked as the session ended is taken as every poll
    /// takes one (<see cref="FlowCoordinator.TakeAsked"/>), and weighed against the session's end, which has come: closed by a done
    /// end, or acted on already by an end that serves it, it is handed to no engine nor session and said here once
    /// (<see cref="FlowStopAsked.AtTheEnd"/>); otherwise it is handed to the engine - the session an answer this poll takes
    /// drives the run on with takes what the engine then stands on as it begins, and where none follows it stays handed on
    /// in the run's state for the run's next session, said once as the run is let go (<see cref="FlowStopAsked.Left"/>) - and an
    /// answer the loop never weighed - never offered it, or handed back - is taken here. What the engine stands on is read
    /// of the engine once both are handed to it (<see cref="FlowCoordinator.AskedOfTheNextStart"/>), never of what
    /// <c>stop.json</c> held: an abort this poll takes, or a stop handed to it before, stands in the place of a pause asked
    /// beside it. The take is kept apart from the inbox, as every tick's is (<see cref="Tick"/>): a request it could not take
    /// for a failure no place made - a <c>stop.json</c> that does not read or could not be read, or a state that could not be
    /// written to take it - stays where it is, said in the failure's own words, then as one look then shows it
    /// (<see cref="FlowStopAsked.UntakenAsTheSessionEnded"/>, <see cref="StopAskedHolds"/>); one read whose file could not lose
    /// it is taken into the run's state all the same, said as such (<see cref="FlowStopAsked.Unremoved"/>); and the inbox is taken all the
    /// same; a place the take meets stops the poll, the inbox left for the next session (<see cref="Guarded"/>). What the inbox
    /// could not give is said and left for the next session of the run, and the session's end stands. Emptying the inbox of
    /// what the session settled is <see cref="Empty"/>'s, after, apart from the take: a removal that fails never unsays an
    /// answer taken.
    /// </summary>
    /// <returns>
    /// How many answers were taken, how many were read, what was asked through <c>stop.json</c> and handed to the engine -
    /// null where nothing was, or what was taken was closed or served by the session's end -
    /// what the engine's next start stands on after the poll, null where it stands on nothing, and the place the walk could
    /// not see past where the poll met one, which reads nothing more and is said beside the session's end; null otherwise.
    /// </returns>
    private (int Taken, int Seen, FlowAsked? Asked, FlowAsked? Standing, Exception? Untold) LastPoll(OrchestratorLayout layout, FlowCoordinator coordinator, RunOwner engine, Offered offered, List<string> said)
    {
        FlowAsked? asked = null;
        PlaceMet? met = null;

        try
        {
            (var take, asked, var unremoved) = coordinator.TakeAsked(engine);

            if (take is { How: not FlowTaken.Handed } over)
            {
                // Weighed against the session's end: acted on by it, or closed by the run's done end - handed to no session.
                said.Add(FlowStopAsked.AtTheEnd(over));
            }

            if (unremoved is not null)
            {
                said.Add(FlowStopAsked.Unremoved("the engine as its session ended", layout.StopFile, unremoved.Message));
            }
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            // Said in the failure's own words - stop.json's read, or the run's state that could not take it - then what holds
            // of the request as one look shows it: never a refusal of stop.json the take did not meet.
            StateRead? state = null;
            var look = Look(layout);
            said.Add(FlowStopAsked.UntakenAsTheSessionEnded(ex.Message, StopAskedHolds(layout, "it", mine: null, left: null, untaken: null, look, ref met, ref state)));

            // What the look at whether the run went met is the session's to say beside its end: a place as the poll's own,
            // after it; a failure no place made in its own words, in a line of its own.
            if (look.Unseen is { } unlooked)
            {
                if (PlaceMet.Of(unlooked) is null)
                {
                    said.Add(ReportText.Sentence(unlooked.Message));
                }
                else
                {
                    met = PlaceMet.With(met, unlooked);
                }
            }
        }
        catch (Exception place) when (KnownCauses.Meaning(place) is { Defect: false, Untold: not null })
        {
            said.Add(FlowStopAsked.UntakenAsTheSessionEnded(why: null, look: null));
            return (0, 1, null, coordinator.AskedOfTheNextStart, place);
        }

        // What the take took before a place stays counted (Guarded): an answer it took would have driven the run on.
        var (taken, seen, untold) = Guarded("handed to the engine as its session ended", said, counted => TakeInbox(layout, coordinator, offered, said, counted));

        return (taken, seen, asked, coordinator.AskedOfTheNextStart, PlaceMet.With(met, untold)?.Met);
    }

    /// <summary>
    /// What a session whose last poll's answer drives the run on says of a pause or a stop asked through <c>stop.json</c> as
    /// it ended (<paramref name="asked"/>), by what the engine stands on after that poll (<paramref name="standing"/>): taken
    /// by the start of the drive that follows where the engine stands on it; and, where the engine stands on another - a
    /// stop, asked of it by an abort the poll took or before the poll, beside the pause asked - that the other replaces it,
    /// and is what the drive's start takes. Null where the engine stands on nothing: what became of the request is said in
    /// the one wording of a request's fate, once - left handed on in the run's state as the run is let go
    /// (<see cref="FlowStopAsked.Left"/>), as it is where no drive follows.
    /// </summary>
    /// <param name="asked">What <c>stop.json</c> asked.</param>
    /// <param name="standing">What the next drive's start stands on; null where it stands on nothing.</param>
    private static string? AskedAsTheSessionEnded(FlowAsked asked, FlowAsked? standing)
    {
        var what = WordOf(asked);

        return standing switch
        {
            null => null,
            { } held when held == asked => $"a {what} asked as the session ended was handed to the engine, and the session the run is driven on with takes it as it begins",
            { } held => $"a {what} asked as the session ended was handed to the engine, and a {WordOf(held)} asked of it replaces it: the session the run is driven on with takes the {WordOf(held)} as it begins",
        };

        static string WordOf(FlowAsked ask) => ask.ToString().ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Empties from the inbox, between two drives, what the session settled (<see cref="Settle"/>), where what the removal
    /// meets is answered and never thrown: an answer taken stays taken, counted, and settled - never offered or taken
    /// again - and its removal is tried again by the next drive's poller, where the session goes on. A place the walk
    /// could not see past - or a refusal raised carrying one, read by the one reader of the place an exception carries
    /// (<see cref="KnownCauses.Meaning"/>) - is handed back beside why, for the session's end to say beside what it ends with
    /// (<see cref="PlaceMet"/>), never thrown past what the session writes.
    /// </summary>
    /// <returns>
    /// Why the inbox could not be emptied of what the session settled, null where it was; and the place the walk could not
    /// see past where the emptying met one, or the refusal that carried it, null otherwise.
    /// </returns>
    private (string? Why, Exception? Untold) Empty(OrchestratorLayout layout, Offered offered)
    {
        try
        {
            Settle(layout, offered);
            return (null, null);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            return (ex.Message.TrimEnd('.'), null);
        }
        catch (Exception untold) when (KnownCauses.Meaning(untold) is { Defect: false, Untold: not null })
        {
            return (untold.Message.TrimEnd('.'), untold);
        }
    }

    /// <summary>
    /// Every place the walk could not see past met for an answer that stands - a session's end, or a command's own over a
    /// run outside any session (<c>Ended</c>) - in the order met, carried one way to it from each source that met one, each
    /// kept by <see cref="With"/>: a session's sources are the two lists docs/architecture.md keeps - its end in order's, the
    /// run's letting go among them (<see cref="Released"/>), and its refusal's - and a command's those its end names, never
    /// repeated here. They are said after the answer, made one where they are said (<see cref="Met"/>,
    /// <see cref="KnownCauses.Together"/>, which says each once), none dropped for the first; what is decided by a place met
    /// is decided by the first (<see cref="Place"/>); whether the poller's ended a session is the end's own pause's cause
    /// (<see cref="FlowPauseRequest.Poller"/>), which only a place it met leaves standing. Each met is kept once, beside
    /// those before it, never copied: linear in the places met.
    /// </summary>
    private sealed class PlaceMet
    {
        private readonly PlaceMet? _before;
        private readonly Exception _last;

        private PlaceMet(PlaceMet? before, Exception last)
        {
            _before = before;
            _last = last;
            var place = KnownCauses.Meaning(last).Untold
                ?? throw new ArgumentException($"Only an end that names a place is met as one: {last.Message}", nameof(last));
            Place = before?.Place ?? place;
            Count = (before?.Count ?? 0) + 1;
        }

        /// <summary>The place the first met names, read by the one reader of the place an exception carries: what is decided by a place met is decided by it.</summary>
        public UntoldPathException Place { get; }

        /// <summary>How many were met.</summary>
        private int Count { get; }

        /// <summary>
        /// Every one met, in the order met, made one to be said (<see cref="KnownCauses.Together"/>): each the place
        /// (<see cref="UntoldPathException"/>), or an end raised that names one (<see cref="KnownCauses.Meaning"/>), its own
        /// words kept; one alone as it came.
        /// </summary>
        public Exception Met => KnownCauses.Together(Each());

        /// <summary>
        /// What was met so far, <paramref name="met"/>, with <paramref name="next"/> met after it where one was: every one
        /// kept, in the order met.
        /// </summary>
        /// <param name="met">What was met so far; null where nothing was.</param>
        /// <param name="next">The place met next, or an end that names one; null where none was.</param>
        public static PlaceMet? With(PlaceMet? met, Exception? next)
            => next is null ? met : new(met, next);

        /// <summary>The place <paramref name="end"/> names, met so; null where it names none.</summary>
        /// <param name="end">An end raised: a refusal, a failure, a place.</param>
        public static PlaceMet? Of(Exception end)
            => KnownCauses.Meaning(end).Untold is null ? null : new(null, end);

        /// <summary>
        /// What of <paramref name="met"/> was not said already, made one to be said beside an end in order, read by the one
        /// owner of what an answer says beyond what it said (<see cref="KnownCauses.Unsaid"/>): each met nothing of which was
        /// said as it came, else each part of it not said, a failure no place made beside a place said in its own words, one
        /// holding what no such answer takes alone kept whole, said as the place it names. All of it, as it came, where
        /// nothing was said; null where nothing is left.
        /// </summary>
        /// <param name="met">What was met; null where nothing was.</param>
        /// <param name="said">What was said already; null where nothing was.</param>
        public static Exception? Beyond(PlaceMet? met, PlaceMet? said)
            => met is null ? null : said is null ? met.Met : KnownCauses.Unsaid(said.Each(), met.Each());

        /// <summary>
        /// <paramref name="met"/> with every one <paramref name="more"/> met after it, in the order met: null where neither
        /// met any.
        /// </summary>
        /// <param name="met">What was met first; null where nothing was.</param>
        /// <param name="more">What was met after it; null where nothing was.</param>
        public static PlaceMet? Joined(PlaceMet? met, PlaceMet? more)
            => more is null ? met : more.Each().Aggregate(met, (before, next) => With(before, next));

        /// <summary>Each met, in the order met: one walk back, read forward.</summary>
        private Exception[] Each()
        {
            var each = new Exception[Count];

            for (var (at, node) = (Count - 1, this); node is not null; (at, node) = (at - 1, node._before))
            {
                each[at] = node._last;
            }

            return each;
        }
    }

    /// <summary>
    /// The line saying an answer the command handed over that no session settled - never weighed, its session refused
    /// before it was, or handed back by a start that wrote nothing - stays in the inbox, for the next session of the run to
    /// take.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    private static string StaysHandedOver(OrchestratorLayout layout, string answer, string question)
        => $"{HandedOverAbout(answer, question)} stays in '{layout.InboxFile}', and the next session of the run takes it";

    /// <summary>The line saying an answer the command handed over went with a run deleted since (<see cref="Look"/>): it stays nowhere, for no session to take.</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    private static string WentHandedOver(OrchestratorLayout layout, string answer, string question)
        => $"run '{layout.Name}' was deleted, and {HandedOverAbout(answer, question)} went with it";

    /// <summary>An answer handed over through the inbox, as every line that says what became of it names it.</summary>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    private static string HandedOverAbout(string answer, string question)
        => $"{(answer == FlowQuestions.Idea ? "your own idea" : $"the answer '{answer}'")} handed over for question '{question}'";

    /// <summary>An answer as the command's lines name it: its word, or that it is the person's own idea.</summary>
    private static string Named(string answer) => answer == FlowQuestions.Idea ? "your own idea" : $"'{answer}'";

    /// <summary>
    /// One answer handed over that waited for the recommendation its question owes, which the session's start seeks
    /// (<see cref="FlowCoordinator.WeighHandedOver"/>): its inbox entry's id, the answer and its question, and what the start
    /// settled it with once it had weighed it.
    /// </summary>
    /// <param name="Id">The inbox entry's id.</param>
    /// <param name="Answer">The answer handed over.</param>
    /// <param name="Question">The question it answers.</param>
    /// <param name="Weighed">What became of it, with why where it was refused; cancelled where the start never weighed it.</param>
    private sealed record Waited(string Id, string Answer, string Question, Task<FlowWeighed> Weighed);

    /// <summary>
    /// Writes the report of a session that ended in order (<see cref="FlowReports.Write"/>), its end's line and code in it:
    /// the last step of the end's way out, so what the write meets - a place the walk could not see past, bare or carried by
    /// a refusal, or a failure no place made, a full disk among them (<see cref="KnownCauses.UnplacedOrPlace"/>) - is handed
    /// back, for the session to say after its end, never in its place: a place kept as every place met on its way out is
    /// (<see cref="PlaceMet"/>), a failure as every keeping on the way out is (<see cref="KnownCauses.MetOnTheWayOut"/>) -
    /// report.md written first and report.json last (<see cref="FlowReports.Write"/>), so one that met it before report.md
    /// leaves neither new and one that met it at report.json leaves report.md saying this end beside the last session's
    /// report.json - never a machine record newer than its markdown - and none of what it would leave for a person said.
    /// </summary>
    /// <param name="source">The run's records as the session left them.</param>
    /// <param name="closing">The session's end, as the report says it.</param>
    /// <returns>What is left for a person, as the report says it - none where it was left unwritten - and what the write met; null where it met nothing.</returns>
    private (IReadOnlyList<string> Left, Exception? Unwritten) WriteReport(FlowRunReportSource source, CommandOutcome closing)
    {
        try
        {
            return (FlowReports.Write(_fileSystem, source, closing.Message, closing.ExitCode, _clock.GetUtcNow()), null);
        }
        catch (Exception unwritten) when (KnownCauses.UnplacedOrPlace(unwritten))
        {
            return ([], unwritten);
        }
    }

    /// <summary>
    /// Says, once the session is over - however it ended, in order or by a refusal met inside it - what became of what was
    /// handed to it through the inbox: the one owner of it, which every exit of the session calls. Each answer that waited
    /// for the recommendation the session's start sought (<see cref="SayWhatWaited"/>), those the session never settled
    /// (<see cref="SayUnsettled"/>) and those it settled that the inbox would not let go (<see cref="SayUnemptied"/>); and of
    /// the command's own answer (<see cref="OwnAnswerOf"/>) - read from what the run's records and the session hold of it,
    /// never from what the session still offers, which forgets an entry once it leaves the inbox - taken as the session
    /// began, said so; never weighed, or handed back by a start that wrote nothing, said to stay in the inbox for the next
    /// session (<see cref="StaysHandedOver"/>); and refused, the command's own line (<see cref="SessionAnswer"/>). The
    /// command's own answer given straight to the session's start - under no inbox entry - and taken there is said taken
    /// where the session ended before it was driven, a place its start's take of the inbox met among what ended it: the
    /// run's questions hold it, and no end of the session says what it did with it.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="answered">The answer the session began with; null where it began with none.</param>
    /// <param name="takenStraight">
    /// Whether <paramref name="answered"/>, given under no inbox entry, was taken as the session began, and the session ended
    /// before it was driven, so it is said here.
    /// </param>
    /// <param name="waited">The answers that waited for the start's advice, in the order handed over.</param>
    /// <param name="offered">What the session holds of what was handed over.</param>
    /// <param name="empty">
    /// Empties the inbox of what the session settled - asked once what it never settled is said, for the emptying forgets
    /// every offer completed - and says why it could not; null where it did, or nothing was left to empty.
    /// </param>
    /// <param name="said">What the session says.</param>
    /// <param name="met">
    /// What the session met so far, and a place the read of the run's records for the command's own answer met after it,
    /// where it met one: what the session holds of the answer says it then, and the place is said with the session's end.
    /// </param>
    /// <returns>What became of the command's own answer - null where it handed none, or the session settled none of it - and whether the inbox is named among the session's records.</returns>
    private (FlowWeighed? Own, bool Inbox) SayWhatWasHandedOver(
        OrchestratorLayout layout,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        bool takenStraight,
        List<Waited> waited,
        Offered offered,
        Func<string?> empty,
        List<string> said,
        ref PlaceMet? met)
    {
        var entry = answered?.Inbox;
        var own = entry is null ? null : OwnAnswerOf(layout, entry, offered, ref met);

        SayWhatWaited(waited, entry, said);
        var inbox = SayUnsettled(layout, offered, entry, said);

        if (answered is { Inbox: { } mine } given)
        {
            if (own is null)
            {
                said.Add(StaysHandedOver(layout, given.Answer, given.Question));
            }
            else if (own.How == FlowHandedOver.Taken && !waited.Any(answer => string.Equals(answer.Id, mine, StringComparison.Ordinal)))
            {
                // One that waited for the start's advice is said taken with what waited.
                said.Add($"{HandedOverAbout(given.Answer, given.Question)} was taken as the session began");
            }
        }
        else if (takenStraight && answered is { } straight)
        {
            said.Add($"{(straight.Answer == FlowQuestions.Idea ? Named(straight.Answer) : $"the answer '{straight.Answer}'")} for question '{straight.Question}' was taken as the session began");
        }

        inbox |= SayUnemptied(layout, offered, empty(), said);
        return (own, inbox);
    }

    /// <summary>
    /// What became of the answer the command handed over under its own inbox entry <paramref name="entry"/>, once its session
    /// is over: what the run's records hold under the entry's id - taken, or refused with the run's why - and otherwise what
    /// the session settled it with, which it keeps past the entry's leaving the inbox (<see cref="Offered.WhatBecameOf"/>),
    /// so a record the session's end could not read never turns an answer it weighed into one it never did. Null where
    /// neither holds it - never weighed, or handed back by a start that wrote nothing - so it stays in the inbox.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="entry">The inbox entry's id.</param>
    /// <param name="offered">What the session holds of what was handed over.</param>
    /// <param name="met">What the session met so far, and the place the read of its records met after it, where it met one.</param>
    private FlowWeighed? OwnAnswerOf(OrchestratorLayout layout, string entry, Offered offered, ref PlaceMet? met)
        => Weigh(layout, entry, ref met) switch
        {
            (_, { } refused) => new FlowWeighed(FlowHandedOver.Refused, refused.Why),
            ({ }, _) => new FlowWeighed(FlowHandedOver.Taken),
            _ => offered.WhatBecameOf(entry),
        };

    /// <summary>
    /// The command's answer once its session is over, however the session ended - its end in order, or an end met inside it
    /// that is no defect (a refusal, a place the walk could not see past, a cause the tool knows): where the run refused the answer the command handed over under its own inbox entry (<paramref name="own"/>)
    /// - it waited for the recommendation the session's start sought, and a stop or a pause asked as that start began
    /// sought none for it, or the session weighed it refused at once - the command's refusal, by the one rule an answer it
    /// handed over is answered by whichever session weighed it (<see cref="OwnRefused"/>): 13 with the run's why, whatever
    /// the session went on to do, its own end - its line and its code - said after it and kept beside it in the command's
    /// document (<see cref="FlowRunResult.Session"/>) where it went on, and a place the walk could not see past met on the
    /// way said after the refusal, which keeps its code (<see cref="KnownCauses.AfterTheEnd"/>): the session's line the
    /// refusal replaces never carries it alone. Otherwise the session's own end is the command's, the place said in it.
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answered">The answer the session began with; null where it began with none.</param>
    /// <param name="own">What became of the command's own answer (<see cref="SayWhatWasHandedOver"/>).</param>
    /// <param name="session">The session's own end: its line and its code.</param>
    /// <param name="wentOn">Whether the session was driven: false where the refusal of the answer it began with ended it first, so its end is that refusal's.</param>
    /// <param name="result">The session's document.</param>
    /// <param name="said">What the session said.</param>
    /// <param name="after">What the command says after it: what is left for a person, and the records.</param>
    /// <param name="met">
    /// Every place met on the way that the session's line says after it, in the order met, made one (<see cref="PlaceMet.Met"/>) -
    /// each the place, or an end that names one, in its own words; null where none was.
    /// </param>
    private static (CommandOutcome Outcome, FlowRunResult Result) SessionAnswer(
        string run,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        FlowWeighed? own,
        FlowSessionSaid session,
        bool wentOn,
        FlowRunResult result,
        IReadOnlyList<string> said,
        IReadOnlyList<string> after,
        Exception? met)
    {
        if (answered is { Inbox: not null } mine && own is { How: FlowHandedOver.Refused, Problem: { } why })
        {
            var refused = OwnRefused(run, mine.Answer, mine.Question, why, [.. said, .. wentOn ? new[] { $"the session it began went on without it: {session.Said}" } : [], .. after]);
            refused = met is null ? refused : KnownCauses.AfterTheEnd(refused, met, byThePlace: false);
            return (refused, result with { Summary = refused.Message, ExitCode = refused.ExitCode, Session = wentOn ? session : null });
        }

        return (new CommandOutcome(session.ExitCode, session.Summary, [.. said, .. after]), result);
    }

    /// <summary>
    /// Says what became of each answer handed over that waited for the recommendation its question owes - taken once it
    /// was sought, or not taken and why, a stop or a pause asked as the start began having sought none for it - once the
    /// session's start has weighed it, as what became of one weighed at once is said as it is weighed (<see cref="TakeInbox"/>).
    /// The command's own is the command's answer (<see cref="SessionAnswer"/>) where it was refused, and said here where it
    /// was taken; one the start never weighed, handed back, is said as one the session never settled is.
    /// </summary>
    /// <param name="waited">The answers that waited, in the order handed over.</param>
    /// <param name="own">The inbox entry the command handed its own answer over under; null where it handed none.</param>
    /// <param name="said">What the session says.</param>
    private static void SayWhatWaited(IEnumerable<Waited> waited, string? own, List<string> said)
    {
        foreach (var answer in waited.Where(answer => answer.Weighed.IsCompletedSuccessfully))
        {
            var about = $"{HandedOverAbout(answer.Answer, answer.Question)}, which waited for the recommendation its question owes,";

            switch (answer.Weighed.Result)
            {
                case { How: FlowHandedOver.Taken }:
                    said.Add($"{about} was taken once it was sought");
                    break;
                case { How: FlowHandedOver.Refused } refused when !string.Equals(answer.Id, own, StringComparison.Ordinal):
                    said.Add($"{about} was not taken: {refused.Problem}");
                    break;
            }
        }
    }

    /// <summary>
    /// What the command answers where the run refused the answer it handed over under its own inbox entry, whichever session
    /// weighed it - the engine it was handed to, one that claimed the run before the command's claim, or the command's own,
    /// whose start it waited for: the run's refusal (13) with the run's why, as the run's records hold it under the entry's
    /// id - the one rule of it, whatever the session that weighed it went on to do, for the act the command was asked for
    /// was not taken.
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="why">Why the run did not take it, as its records say.</param>
    /// <param name="details">What the command says after it.</param>
    private static CommandOutcome OwnRefused(string run, string answer, string question, string why, IReadOnlyList<string> details)
        => CommandOutcome.Refused(NotTaken(run, answer, question, why), details);

    /// <summary>
    /// The one owner of what the command answers for an answer it handed over under its own inbox entry that a session
    /// of the run weighed before the command's own session - the engine it was handed to, a session that claimed the run
    /// before the command's claim, live or gone since: taken, said taken; refused, the run's refusal (13) with the run's why
    /// (<see cref="OwnRefused"/>); the questions and the inbox named either way, after what the command said before - and
    /// a place the walk could not see past - one the command's claim was refused for, one its read of the run's owner met,
    /// one met emptying the inbox of the entry or letting the run go - said after it through the one owner of a place beside
    /// an end (<see cref="KnownCauses.AfterTheEnd"/>): what the run made of the answer stands, so the person is told it and
    /// the run's log keeps it. A place the lines said already - a refused claim's, in its refusal's words
    /// (<paramref name="saidAt"/>) - is the first met, said once, the command ending 13, every other place met said after
    /// the answer. Null where no session weighed it.
    /// </summary>
    /// <param name="weighed">What the run's questions hold under the entry's id (<see cref="FlowQuestionsFile.Weighed"/>).</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="said">
    /// What the command said before: a dead owner it reclaimed, an entry the inbox would not let go, or the refusal of its
    /// claim where no session of the run could begin.
    /// </param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="met">
    /// Every place met, in the order met: the one the command's claim was refused for, the one its read of the run's owner
    /// met, and the one the inbox's emptying of the entry or the run's letting go met; null where none was.
    /// </param>
    /// <param name="beside">What the command's letting go of the run met that the answer says beside its end (<see cref="Released"/>); null where there is none.</param>
    /// <param name="saidAt">The place <paramref name="said"/> says already, the first met; null where it says none.</param>
    private CommandOutcome? AnswerOfWeighed((FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) weighed, OrchestratorLayout layout, string run, string answer, string question, IReadOnlyList<string> said, bool json, PlaceMet? met = null, LetGoBeside? beside = null, PlaceMet? saidAt = null)
    {
        FlowRecordPath[] records = [new("questions", layout.QuestionsFile), new("inbox", layout.InboxFile)];
        CommandOutcome outcome;

        if (weighed.Took is not null)
        {
            outcome = new CommandOutcome(saidAt is null ? HarnessExit.Success : HarnessExit.Refused, Handed(run, answer, question), [.. said, "the run took it under its inbox entry, while the question was open"]);
        }
        else if (weighed.Refused is { } refusal)
        {
            outcome = OwnRefused(run, answer, question, refusal.Why, said);
        }
        else
        {
            return null;
        }

        // The place never made what the run made of the answer: taken, the work is whole and ends 13 naming it; refused,
        // the refusal keeps its code, the place said after it (Ended) - once, where the lines said it already.
        return Ended(layout, AnswerCommand, outcome, json, met: met, beside: beside, said: saidAt, records: records);
    }

    /// <summary>What the command says it did with an answer it handed to the engine running the run.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    private static string Handed(string run, string answer, string question)
        => $"handed {Named(answer)} for question '{question}' to the engine running '{run}'";

    /// <summary>
    /// The run's refusal of an answer the command handed over, as the run's records hold it under the entry's id
    /// (<see cref="OwnRefused"/>).
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="why">Why the run did not take it, as its records say.</param>
    private static string NotTaken(string run, string answer, string question, string why)
        => $"the engine running '{run}' did not take {Named(answer)} for question '{question}': {why}";

    /// <summary>
    /// Says the answers handed over that the session never settled - never weighed, or handed back by the loop, as a
    /// refused start hands back what it weighed - each of which stays in the inbox for the next session of the run; the
    /// command's own (<paramref name="own"/>) apart, which its own line says (<see cref="SayWhatWasHandedOver"/>).
    /// </summary>
    /// <returns>Whether there was one, so the inbox is named among the session's records.</returns>
    private static bool SayUnsettled(OrchestratorLayout layout, Offered offered, string? own, List<string> said)
    {
        var handed = offered
            .Where(pair => !pair.Value.IsCompletedSuccessfully && !string.Equals(pair.Key, own, StringComparison.Ordinal))
            .Select(pair => pair.Key)
            .ToList();

        if (handed.Count == 0)
        {
            return false;
        }

        said.Add($"{offered.Counted(handed)} handed to this engine {(handed.Count == 1 ? "was" : "were")} not taken before its session ended; {(handed.Count == 1 ? "it stays" : "they stay")} in '{layout.InboxFile}', and the next session of the run takes {(handed.Count == 1 ? "it" : "them")}");
        return true;
    }

    /// <summary>
    /// Says each answer or amendment the session settled - taken, or refused and recorded - that the inbox would not let
    /// go (<paramref name="unemptied"/>, why): it was weighed, and the run's records hold it under its entry's id, so the
    /// next session only empties it from the inbox.
    /// </summary>
    /// <returns>Whether there was one, so the inbox is named among the session's records.</returns>
    private static bool SayUnemptied(OrchestratorLayout layout, Offered offered, string? unemptied, List<string> said)
    {
        var settled = offered.Where(pair => pair.Value.IsCompletedSuccessfully).Select(pair => pair.Key).ToList();

        if (unemptied is null || settled.Count == 0)
        {
            return false;
        }

        said.Add($"{offered.Counted(settled)} this session settled could not be emptied from '{layout.InboxFile}': {unemptied}; {(settled.Count == 1 ? "it stays there, and the next session of the run only empties it" : "they stay there, and the next session of the run only empties them")}");
        return true;
    }

    /// <summary>
    /// What a session holds of what was handed to its engine through the inbox, by each entry's id: the answer or the
    /// amendment offered to the loop, or taken between two drives, with how it was settled - and which of them were
    /// amendments, so what is said of them names each by what it is.
    /// </summary>
    private sealed class Offered : Dictionary<string, Task<FlowWeighed>>
    {
        /// <summary>A session's entries, by their ids, none yet.</summary>
        public Offered()
            : base(StringComparer.Ordinal)
        {
        }

        /// <summary>The ids of the entries that are amendments of the request; every other is an answer.</summary>
        public HashSet<string> Amendments { get; } = new(StringComparer.Ordinal);

        /// <summary>How many of the run's notes the engine was handed.</summary>
        public int Notes { get; set; }

        /// <summary>
        /// What the session settled each entry it no longer holds with, by its id: kept as the entry is forgotten once the
        /// inbox lets it go (<see cref="Settle"/>), so what is said of an entry the session weighed never reads it as one
        /// it never weighed.
        /// </summary>
        public Dictionary<string, FlowWeighed> Weighed { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// What the session settled the entry <paramref name="id"/> with - an offer it still holds, completed, or one it
        /// forgot as it left the inbox; null where it settled none: never weighed, still under way, or handed back.
        /// </summary>
        public FlowWeighed? WhatBecameOf(string id)
            => TryGetValue(id, out var offer)
                ? offer.IsCompletedSuccessfully ? offer.Result : null
                : Weighed.GetValueOrDefault(id);

        /// <summary>The entries <paramref name="ids"/> counted by what each is: answers and amendments, each kind named once where any is.</summary>
        public string Counted(IReadOnlyCollection<string> ids)
        {
            var amendments = ids.Count(Amendments.Contains);

            return Names.Line(
                [
                    .. ids.Count - amendments > 0 ? [ReportText.Counted(ids.Count - amendments, "answer")] : Array.Empty<string>(),
                    .. amendments > 0 ? [ReportText.Counted(amendments, "amendment")] : Array.Empty<string>(),
                ],
                $"the run's {OrchestratorLayout.InboxFileName}");
        }
    }

    /// <summary>
    /// Reads what was asked of the engine between its drives - at a session's start or its end - where what cannot be
    /// read never ends the session: it is said, as <paramref name="what"/>, and left for the next session of the run. A
    /// place the walk could not see past - or a refusal raised carrying one, read by the one reader of the place an
    /// exception carries (<see cref="KnownCauses.Meaning"/>), never taken for a record that could not be read - stops the
    /// read too, and reads nothing more: what it did not take is said left for
    /// the next session of the run in the same way, and the place handed back, for the session to answer by it - its words
    /// said once, with the session's end. What the read took before it stopped, either way, stays counted
    /// (<see cref="InboxCount"/>), for it was taken, and the read stopped still names the inbox
    /// (<see cref="InboxCount.Stopped"/>) - the one way all of it is kept, at the start and at the end alike.
    /// </summary>
    /// <returns>
    /// How many answers were taken, how many were read - one stopped counted as read, for the inbox is named - and the
    /// place that stopped the read, or the refusal that carried it, where one did; null otherwise.
    /// </returns>
    private static (int Taken, int Seen, Exception? Untold) Guarded(string what, List<string> said, Action<InboxCount> read)
    {
        var counted = new InboxCount();

        try
        {
            read(counted);
            return (counted.Taken, counted.Seen, null);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            said.Add($"what was {what} could not be read: {ex.Message.TrimEnd('.')}; it stays for the next session of the run");
            counted.Stopped();
            return (counted.Taken, counted.Seen, null);
        }
        catch (Exception untold) when (KnownCauses.Meaning(untold) is { Defect: false, Untold: not null })
        {
            said.Add($"what was {what} could not all be taken - a place the walk could not see past stopped it; what was not taken stays for the next session of the run");
            counted.Stopped();
            return (counted.Taken, counted.Seen, untold);
        }
    }

    /// <summary>
    /// How many answers and amendments a take of the inbox took, and how many it read: counted as each is weighed, so a
    /// take that a failure or a place stopped part way still says what it took before it.
    /// </summary>
    private sealed class InboxCount
    {
        /// <summary>How many were taken.</summary>
        public int Taken { get; set; }

        /// <summary>How many were read.</summary>
        public int Seen { get; set; }

        /// <summary>
        /// The read stopped part way - by a failure or a place - which still names the inbox: counted as one read at
        /// least, what it read before kept.
        /// </summary>
        public void Stopped() => Seen = Math.Max(Seen, 1);
    }

    /// <summary>
    /// Empties from the inbox each answer the session settled - an offer the loop took, refused or found recorded already,
    /// which it settles only once what became of it is written (a session's start holds its writes, and hands back what
    /// it weighed where it is refused), and one weighed between two drives (<see cref="TakeInbox"/>) - and forgets each
    /// offer the loop handed back, which stays in the inbox for whoever takes it next. The one owner of emptying a
    /// settled answer: it is forgotten only once the inbox has let it go, what it was settled with kept
    /// (<see cref="Offered.Weighed"/>) - a removal that fails leaves it settled, tried
    /// again at the next poll or the next drive's end, and never offered to the engine nor taken a second time; one the
    /// inbox still holds as the session ends is settled by the run's records, under its entry's id, so the next session
    /// only empties it.
    /// </summary>
    private void Settle(OrchestratorLayout layout, Offered offered)
    {
        foreach (var (id, offer) in offered.Where(pair => pair.Value.IsCompleted).ToList())
        {
            if (!HandedBack(offer))
            {
                _ = _store.RemoveFromInbox(layout, id);
                offered.Weighed[id] = offer.Result;
            }

            _ = offered.Remove(id);
            _ = offered.Amendments.Remove(id);
        }
    }

    /// <summary>Whether the loop handed <paramref name="offer"/> back - cancelled as its session ended, never weighed, or weighed by a start that wrote nothing: the answer is no longer the session's, and stays in the inbox.</summary>
    private static bool HandedBack(Task<FlowWeighed> offer)
        => offer is { IsCompleted: true, IsCompletedSuccessfully: false };

    /// <summary>
    /// Takes everything in the inbox the session does not hold - never offered to the loop, or handed back by it -
    /// between two drives: each answer weighed by the engine under its entry's id
    /// (<see cref="FlowCoordinator.WeighHandedOver"/>) - one handed over as the session begins to a question owing the
    /// recommendation its start seeks waiting for that advice, said so, and settled as the start weighs it - and each amendment of
    /// the request weighed against the same gates
    /// (<see cref="FlowCoordinator.AmendmentHandedOver(string, string, out string?, string?, DateTimeOffset?, string?, FlowDisagreement?)"/>) -
    /// applied as a person's through <c>answer-orchestrator</c> or <c>amend-orchestrator-request</c>; or - where the
    /// run does not take it - said, its refusal recorded as the loop records one it refuses; or, where the run's
    /// records hold it already - a session before this one weighed it, and its removal failed or was cut off - only
    /// emptied from the inbox. Each is settled as one the loop weighed is - held as an offer completed - and counted
    /// then, so <see cref="Settle"/> empties it from the inbox and tries again where that fails, and nothing takes or
    /// offers it a second time. One that waits for the advice the start seeks joins <paramref name="waited"/>, for what
    /// became of it to be said once the start has weighed it (<see cref="SayWhatWaited"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="coordinator">The engine.</param>
    /// <param name="offered">What the session holds of what was handed over.</param>
    /// <param name="said">What the session says.</param>
    /// <param name="counted">How many were taken, and how many were read, counted as each is weighed.</param>
    /// <param name="waited">Where an answer that waits for the start's advice is kept; null between a session's drives, where none waits.</param>
    private void TakeInbox(OrchestratorLayout layout, FlowCoordinator coordinator, Offered offered, List<string> said, InboxCount counted, List<Waited>? waited = null)
    {
        var held = _store.ReadInbox(layout);

        foreach (var entry in held?.Answers ?? [])
        {
            if (offered.TryGetValue(entry.Id, out var offer) && !HandedBack(offer))
            {
                // The loop's to weigh still, or settled already and waiting to leave the inbox.
                continue;
            }

            counted.Seen++;
            var handed = coordinator.WeighHandedOver(entry.Question, entry.Answer, entry.Text, AnswerCommand, entry.Id, entry.Again, entry.At);
            var about = HandedOverAbout(entry.Answer, entry.Question);

            switch (handed is { IsCompletedSuccessfully: true } weighed ? weighed.Result : null)
            {
                case { How: FlowHandedOver.Taken }:
                    counted.Taken++;
                    said.Add($"{about} was taken from the inbox");
                    break;
                case { How: FlowHandedOver.Refused } refused:
                    said.Add($"{about} was not taken: {refused.Problem}");
                    break;
                case { How: FlowHandedOver.RecordedAlready }:
                    said.Add($"{about} was recorded by the run already, so it is only emptied from the inbox");
                    break;
                default:
                    // What became of it is said once the start has weighed it (SayWhatWaited).
                    said.Add($"{about} waits for the recommendation its question owes, which this session seeks first, and is weighed once it is sought");
                    waited?.Add(new Waited(entry.Id, entry.Answer, entry.Question, handed));
                    break;
            }

            offered[entry.Id] = handed;
        }

        foreach (var entry in held?.Amendments ?? [])
        {
            if (offered.TryGetValue(entry.Id, out var offer) && !HandedBack(offer))
            {
                continue;
            }

            counted.Seen++;
            var handed = coordinator.AmendmentHandedOver(entry.Text, entry.Through ?? AmendCommand, out var problem, entry.Id, entry.At, disagreement: entry.Disagreement);
            var about = "the amendment handed over";

            switch (handed)
            {
                case FlowHandedOver.Taken:
                    counted.Taken++;
                    said.Add($"{about} was taken from the inbox{(coordinator.TakenAs(entry.Id) is { } how ? $": {how}" : string.Empty)}");
                    break;
                case FlowHandedOver.Refused:
                    said.Add($"{about} was not taken: {problem}");
                    break;
                default:
                    said.Add($"{about} was recorded by the run already, so it is only emptied from the inbox");
                    break;
            }

            offered[entry.Id] = Task.FromResult(new FlowWeighed(handed, handed is FlowHandedOver.Refused ? problem : null));
            _ = offered.Amendments.Add(entry.Id);
        }
    }

    /// <summary>
    /// What a session's end exits with: 0 done; 21 failed where every failure that ended it was incomplete after its
    /// retries (<see cref="FlowRetry.RunsAgain"/>), else 20; 1 where a question waits - the budget's pause among them, for
    /// it leaves its own question; 130 a safe pause or a stop. A place met once the session's work was whole is said
    /// beside it by its caller (<see cref="KnownCauses.AfterTheEnd"/>): 13 where the session ended done or the place ended
    /// it - the poller's, whose own pause (<see cref="FlowPauseRequest.Poller"/>) only a place it met leaves standing here,
    /// for a defect it met ends the session as a defect does, so 130 stays the code of a pause or a stop asked of the run - a
    /// person's, or the pause a reason step asks where its every account is at its limit or its provider's service failed
    /// (<c>limits</c>), never the poller's - and this code otherwise.
    /// </summary>
    internal static int ExitOf(FlowSessionEnd end, FlowFile flow)
        => end.Status switch
        {
            FlowRunStatus.Done => HarnessExit.Success,
            FlowRunStatus.Failed when IncompleteEndings(flow, end.Failed) => HarnessExit.Incomplete,
            FlowRunStatus.Failed => HarnessExit.CommandFailed,
            FlowRunStatus.Paused when end.Pause is null || end.Pause.Cause == "budget" => FlowExit.Paused,
            _ => HarnessExit.Cancelled,
        };

    /// <summary>
    /// Whether every instance <paramref name="failed"/> names - each by its spelling, as a session's end says it, read back
    /// to the id the run's records name it by (<see cref="FlowInstanceTree.Find"/>) - ended with a code the retry table runs
    /// again - incomplete, its retries spent - read from its record alone: its code, and the cause its record keeps where
    /// the code cannot say it, as a refusal over a held lock. False where it names none. Linear in the run's records and the
    /// instances named.
    /// </summary>
    private static bool IncompleteEndings(FlowFile flow, IReadOnlyList<string> failed)
    {
        if (failed.Count == 0)
        {
            return false;
        }

        var ids = FlowInstanceTree.Of(flow);
        var records = flow.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

        return failed.All(spelt => ids.Find(spelt) is { } id
            && records.GetValueOrDefault(id) is { Exit: { } exit } step
            && FlowRetry.RunsAgain(exit, step.Cause is { } cause ? FlowRecordNames.Of<OutcomeCause>(cause) : OutcomeCause.None));
    }

    /// <summary>
    /// Each item agent's closure ledger the run's records name, read where each lies - for the report's convergence
    /// and its reopened-twice signal; empty where none reads - and each agent behind a link at its place, with the link's
    /// refusal, whose ledger is not read: nothing is looked at through the link (<see cref="AgentPlace.AtOrBehind"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state, whose steps name the agents they worked in.</param>
    private (List<(string Agent, FlowClosureLedgerFile Ledger)> Read, List<(string Agent, string Why)> Behind) LedgersOf(OrchestratorLayout layout, FlowFile flow)
    {
        var read = new List<(string Agent, FlowClosureLedgerFile Ledger)>();
        var behind = new List<(string Agent, string Why)>();

        foreach (var agent in flow.Steps.Where(step => step.Agent is { Length: > 0 }).Select(step => step.Agent!).Distinct(StringComparer.Ordinal))
        {
            var (place, link) = AgentPlace.AtOrBehind(layout, _fileSystem, agent);

            if (place is null)
            {
                behind.Add((agent, link!.Message));
            }
            else if (_store.ReadClosureLedger(place) is { } ledger)
            {
                read.Add((agent, ledger));
            }
        }

        return (read, behind);
    }

    /// <summary>
    /// Every record a session of the run writes, by what it is and its path - the inbox where the session took or left an
    /// answer in it, and, where the run uses remote workflows, its own copy of them and the user's workflow cache the
    /// check that let the session begin read them from and fetched them into.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="inbox">Whether the session took or left an answer in the inbox.</param>
    /// <param name="state">The run's facts as they were read for the answer; null where they are gone or do not read.</param>
    private IReadOnlyList<FlowRecordPath> RecordsOf(OrchestratorLayout layout, bool inbox, FlowState? state)
        =>
        [
            new("run", layout.Directory),
            new("state", layout.FlowFile),
            new("steps", layout.StepsFile),
            new("status", layout.WorkflowStatusFile),
            new("plan", layout.WorkflowPlanFile),
            new("questions", layout.QuestionsFile),
            new("updates", layout.UpdatesFile),
            new("issues", layout.PreExistingIssuesFile),
            new("affectedTests", layout.AffectedTestsFile),
            new("definition", layout.DefinitionFile),
            new("events", layout.EventsFile),
            new("spend", layout.SpendFile),
            new("report", layout.ReportFile),
            new("reportJson", layout.ReportJsonFile),
            new("folds", layout.FoldsFile),
            .. RemoteRecordsOf(layout),
            .. FixPlansOf(layout),
            .. inbox ? new[] { new FlowRecordPath("inbox", layout.InboxFile) } : [],
        ];

    /// <summary>Each fix plan a question of the run was answered with (<see cref="OrchestratorLayout.FixPlanFile"/>), by its file's name; none where none was made, or the run's plans cannot be looked at.</summary>
    private IEnumerable<FlowRecordPath> FixPlansOf(OrchestratorLayout layout)
    {
        PlaceMet? met = null;

        return SafeRead(() => _store.ReadFlowQuestions(layout), ref met)?.Questions
            .Where(question => question.Plan is not null)
            .Select(question => new FlowRecordPath(question.Plan!, layout.FixPlanFile(question.Plan!))) ?? [];
    }

    /// <summary>
    /// The run's own copy of the remote workflows it began with, and the user's workflow cache they were read from and
    /// fetched into, where the run keeps any - named too where its directory could not be looked at, for it may be there; none
    /// where it uses none.
    /// </summary>
    private IReadOnlyList<FlowRecordPath> RemoteRecordsOf(OrchestratorLayout layout)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(layout.RemoteWorkflowsDirectory))
        {
            return [];
        }

        return WorkflowCache.DefaultDirectoryIfNamed() is { } cache
            ? [new("remoteWorkflows", layout.RemoteWorkflowsDirectory), new("workflowCache", cache)]
            : [new("remoteWorkflows", layout.RemoteWorkflowsDirectory)];
    }

    /// <summary>Every answer the questions were given after <paramref name="before"/>: the ones this command gave, each with who gave it and what the engine did.</summary>
    private static IReadOnlyList<FlowAnswered> AnsweredSince(FlowQuestionsFile? before, FlowQuestionsFile? after)
    {
        var had = (before?.Questions ?? []).ToDictionary(question => question.Id, question => question.Answers.Count, StringComparer.Ordinal);

        return
        [
            .. (after?.Questions ?? []).SelectMany(question => question.Answers
                .Skip(had.GetValueOrDefault(question.Id))
                .Select(answer => new FlowAnswered(
                    question.Id,
                    answer.Answer,
                    answer.By?.Who,
                    answer.By is { Who: "configuration" } by ? by.Where : answer.By?.Through,
                    answer.Did))),
        ];
    }

    /// <summary>
    /// The run's document for a command that reached the run and none of its sessions: its status, its open questions and
    /// what it spent, as the records hold them - a place their reads meet kept (<see cref="SafeRead{T}(Func{T}, ref PlaceMet)"/>),
    /// and a record there that does not read for a failure no place made said after the command's own words, its code kept
    /// (<see cref="KnownCauses.Unread"/>): in its line and its document's summary alike, so a status or questions left out
    /// are never read as a run that holds none.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="outcome">The command's end, and what the reads could not read said after it.</param>
    /// <param name="met">What the command met so far, and the place the reads met after it, where they met one.</param>
    /// <param name="state">The run's state as the command read it, handed on so it is read once and its failure said once; null where the command did not read it.</param>
    private FlowRunResult ResultOf(OrchestratorLayout layout, ref CommandOutcome outcome, ref PlaceMet? met, StateRead? state)
    {
        state ??= ReadState(layout, ref met);

        var questions = SafeRead(() => _store.ReadFlowQuestions(layout), ref met, out var questionsUnread);

        // Said once: a failure the command's own words say already - a wait that could not read the state (WaitUnread) -
        // is handed on as said (StateRead.Said), never matched by its words.
        foreach (var unread in new[] { state.Unread, questionsUnread }.OfType<string>())
        {
            outcome = KnownCauses.Unread(outcome, unread);
        }

        return FlowRunResult.Empty(outcome.ExitCode, outcome.Message) with
        {
            Run = layout.Name,
            Status = state.Flow?.Status,
            Questions = questions?.Open ?? [],
            Spent = state.Flow?.Spent,
        };
    }

    /// <summary>
    /// What a session its terminal cut off answers, <paramref name="drain"/> after the second interrupt, while the session
    /// goes on behind it: the run and the command that goes on with it named, every record the run holds, the run's state
    /// as its records hold it, and the command's line in the run's log - what is left is what a crash leaves. The line is
    /// written under <paramref name="hardStop"/>, which has come: tried once, a stop met there said as a line the log could
    /// not take (<see cref="OrchestrationLog.Recorded"/>), the answer standing.
    /// </summary>
    private CommandOutcome CutOff(OrchestratorLayout layout, string command, TimeSpan drain, bool inbox, bool json, CancellationToken hardStop)
    {
        PlaceMet? unread = null;
        var records = RecordsOf(layout, inbox, SafeRead(() => _store.ReadFlowState(layout), ref unread));
        var outcome = CommandOutcome.Failed(HarnessExit.Cancelled, FlowTerminal.CutOffLine(drain, layout.Name));

        return Ended(layout, command, outcome, json, records: records, logStop: hardStop);
    }

    /// <summary>
    /// A refusal of a command over a run in the words of the run's own records, in the run's log and its document - said as
    /// gone where the run the command read no longer stands (<c>Ended</c>).
    /// </summary>
    private CommandOutcome Refuse(OrchestratorLayout layout, string command, string message, bool json)
        => Ended(layout, command, RunEnd.RefusedByItsRecords(message), json);

    /// <summary>
    /// A claim of the run refused, answered as what it is - its code and words, in the run's log and its document - and
    /// <paramref name="after"/> said after them: a place the refusal carries is the first met, which its words say
    /// themselves and no read of the answer says again, a place the reads meet said after them; and a refusal over the run's state, which the claim read and could
    /// not (<see cref="FlowStateFailedException"/>), is that state's one read, which the document reads no second time and
    /// says no second time (<see cref="StateRead.Said"/>). A refusal in the words of the run's records - its state that does
    /// not read, a <c>stop.json</c> that could not be taken - over a run gone since is said as gone, as every refusal in
    /// their words is; any other, a write the claim could not make among them, keeps its code and words
    /// (<see cref="RunEnd.Claimed"/>). The one answer of a refused claim, every command's that claims a run.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command whose claim was refused.</param>
    /// <param name="refused">The claim's refusal.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="after">What the command says after the refusal, and the records it names of a run that stands, as the end's one look at whether the run is gone finds it (<c>Ended</c>); null where nothing.</param>
    private CommandOutcome Refuse(OrchestratorLayout layout, string command, HarnessException refused, bool json, Func<bool, RunAfter>? after = null)
        => Ended(layout, command, RunEnd.Claimed(refused), json, said: PlaceMet.Of(refused), state: refused.InnerException is FlowStateFailedException ? StateRead.Said : null, after: after);

    /// <summary>
    /// The command's end over a run that reached none of its sessions, its document read from the run's records as they
    /// stand (<see cref="ResultOf"/>) and shaped by <paramref name="shaped"/>, where it is: every place those reads meet,
    /// after <paramref name="met"/>, met before them, is said after the answer, which stands, in the order met, as a record
    /// they could not read for a failure no place made is, its code kept. The one owner of what is said over a run deleted
    /// since the command read it, or made again by its name since (<see cref="Look"/>): no run to read, name or advise of -
    /// the command's own words stand, with a place met said after them, but a refusal in the words of the run's own records,
    /// which is then why the run no longer stands (<see cref="RunEnd"/>) - and nothing of the run is read (never another's
    /// status, questions or spend), no record named, nothing advised of it (<paramref name="records"/>, <paramref name="advice"/>),
    /// no line written to its log and no document read of it, so <c>--json</c> answers in the command's own shape of an early
    /// end. Of a run that stands, the records it names are named once, as both its document's records and its lines.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command.</param>
    /// <param name="end">
    /// The command's end, and whether it is a refusal worded from the run's own records and saying no place, as its maker
    /// decided (<see cref="RunEnd"/>): over a run deleted, or made again by its name, since the command read it, such a
    /// refusal is then why the run no longer stands, never the other run's words - the one look at it, for every such refusal.
    /// </param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="shaped">What the command makes of the document read; null where it takes it as read.</param>
    /// <param name="met">The places the command met before the reads, in the order met; null where it met none.</param>
    /// <param name="beside">What letting the run go met that the answer says beside its end (<see cref="Released"/>); null where there is none.</param>
    /// <param name="said">
    /// The place <paramref name="end"/> says itself - a claim refused for one (<see cref="FlowSessions.ClaimAsync"/>):
    /// the first met, said by the end's own words and never again after them, every other place met before or by the reads
    /// said after them (<see cref="PlaceMet.Beyond"/>); null where it says none.
    /// </param>
    /// <param name="state">The run's state as the command read it, which the document reads no second time (<see cref="StateRead"/>); null where the command did not read it.</param>
    /// <param name="records">
    /// The records the command names of a run that stands - its document's, and a line of each after its own lines and
    /// <paramref name="advice"/>, from the one list - null where it names those its document reads.
    /// </param>
    /// <param name="advice">What the command advises doing with a run that stands, after its own lines; null where nothing.</param>
    /// <param name="closing">
    /// Whether a refusal before anything was asked or answered says the pause or the stop the run's done end closed after its
    /// own words, where the state holds one and the run stands done (<see cref="NothingAsked"/>).
    /// </param>
    /// <param name="after">
    /// What the command says after its own words, and the records it names of a run that stands where it names none of its
    /// own (<paramref name="records"/>), each as a function of the end's one look at whether the run is gone - so a line that
    /// says where something stays is never said of a run that look found gone; null where nothing.
    /// </param>
    /// <param name="logStop">The stop the line in the run's log is written under; given none, its put stands whatever stop came and its waits end at the work's stop, said as a line the log could not take (<see cref="OrchestrationLog.Recorded"/>).</param>
    /// <param name="looked">
    /// The answer's look at whether the run went, made already and handed on (<see cref="Look"/>), which the end makes no
    /// second time; null where the end makes the one look itself. What it met is said after the answer, which reads the run
    /// as one that stands: a place joining the places met, in the order met, a failure no place made after them.
    /// </param>
    private CommandOutcome Ended(
        OrchestratorLayout layout,
        string command,
        RunEnd end,
        bool json,
        Func<FlowRunResult, FlowRunResult>? shaped = null,
        PlaceMet? met = null,
        LetGoBeside? beside = null,
        PlaceMet? said = null,
        StateRead? state = null,
        IReadOnlyList<FlowRecordPath>? records = null,
        IReadOnlyList<string>? advice = null,
        bool closing = false,
        Func<bool, RunAfter>? after = null,
        CancellationToken logStop = default,
        RunLook? looked = null)
    {
        var outcome = end.Outcome;
        var first = PlaceMet.Joined(said, met);
        var (gone, unseen) = looked ?? Look(layout);
        var then = after?.Invoke(gone is not null) ?? RunAfter.Nothing;

        // What the look met is said after the answer: a place among the places met, so one said already is said once; a
        // failure no place made after every place.
        var unplaced = unseen is not null && PlaceMet.Of(unseen) is null ? unseen : null;
        first = unplaced is null ? PlaceMet.With(first, unseen) : first;

        if (gone is not null)
        {
            outcome = end.OfTheRecords && said is null ? CommandOutcome.Refused(gone) : outcome;
            return Ended(layout, command, After(outcome), result: null, json, PlaceMet.Beyond(first, said), beside, logStop);
        }

        outcome = After(outcome);
        records ??= then.Records;

        if (closing)
        {
            state ??= ReadState(layout, ref first);

            if (state.Flow is { Closed: { } closed } flow && flow.Requests.Done)
            {
                outcome = outcome with { Details = [.. outcome.Details ?? [], FlowStopAsked.Closed(closed)] };
            }
        }

        if (advice is { Count: > 0 } || records is { Count: > 0 })
        {
            outcome = outcome with { Details = [.. outcome.Details ?? [], .. advice ?? [], .. (records ?? []).Select(record => record.Line)] };
        }

        var result = ResultOf(layout, ref outcome, ref first, state);

        if (records is not null)
        {
            result = result with { Records = records };
        }

        return Ended(layout, command, outcome, shaped is null ? result : shaped(result), json, KnownCauses.BesideFailure(PlaceMet.Beyond(first, said), unplaced), beside, logStop);

        CommandOutcome After(CommandOutcome ended)
            => then.Lines is { Count: > 0 } lines ? ended with { Details = [.. ended.Details ?? [], .. lines] } : ended;
    }

    /// <summary>
    /// What a command says after its own words, and the records it names of a run that stands, as the end's one look at
    /// whether the run is gone finds it (<c>Ended</c>'s <c>after</c>).
    /// </summary>
    /// <param name="Lines">The lines said after the command's own; null where none.</param>
    /// <param name="Records">The records named of a run that stands; null where it names none of these.</param>
    private sealed record RunAfter(IReadOnlyList<string>? Lines, IReadOnlyList<FlowRecordPath>? Records)
    {
        /// <summary>Nothing said after, and no record named.</summary>
        public static RunAfter Nothing { get; } = new(null, null);
    }

    /// <summary>
    /// The command's end over a run: its line in the run's log, and - asked for <c>--json</c> - its document, which
    /// names every record the command wrote or took, the log among them where it took the line. Every place met before it is written - by the
    /// reads of its answer, the inbox's emptying of an entry, the run's letting go (<paramref name="met"/>), in the order met - and a place the
    /// walk could not see past that the log's write meets are each said after the answer, which stands - in its line and its
    /// document alike - as a place met at a session's end is (<see cref="KnownCauses.AfterTheEnd"/>): a place the answer said
    /// already is not said again. An owner the run's letting go could not let go is said after the answer in a line of its
    /// own, its code kept, as a line the log could not take is; a failure no place made that it met - a full disk - is said
    /// after the answer in its own words and code (<see cref="KnownCauses.MetOnTheWayOut"/>); a defect of the letting go is
    /// raised once the answer's line is written (<paramref name="beside"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command.</param>
    /// <param name="outcome">The command's end.</param>
    /// <param name="result">Its document; null where the run was deleted since the command read it, which nothing is written to or named of.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="met">
    /// Everything met before the answer is written that it does not say, in the order met, made one (<see cref="PlaceMet.Beyond"/>):
    /// places, and a failure no place made met beside one, each said after the answer in its own words
    /// (<see cref="KnownCauses.MetOnTheWayOut"/>); null where none was.
    /// </param>
    /// <param name="beside">What letting the run go met that the answer says beside its end (<see cref="Released"/>); null where there is none.</param>
    /// <param name="logStop">The stop the line in the run's log is written under; given none, its put stands whatever stop came and its waits end at the work's stop, said as a line the log could not take (<see cref="OrchestrationLog.Recorded"/>).</param>
    private CommandOutcome Ended(OrchestratorLayout layout, string command, CommandOutcome outcome, FlowRunResult? result, bool json, Exception? met = null, LetGoBeside? beside = null, CancellationToken logStop = default)
    {
        if (met is not null)
        {
            outcome = KnownCauses.MetOnTheWayOut(outcome, met);
            result = result is null ? null : result with { Summary = outcome.Message, ExitCode = outcome.ExitCode };
        }

        if (beside is { Owner: { } standing })
        {
            outcome = outcome with { Details = [.. outcome.Details ?? [], standing] };
        }

        if (beside is { Failed: { } failed })
        {
            outcome = KnownCauses.MetOnTheWayOut(outcome, failed);
            result = result is null ? null : result with { Summary = outcome.Message, ExitCode = outcome.ExitCode };
        }

        if (result is null)
        {
            if (beside is { Defect: { } gone })
            {
                ExceptionDispatchInfo.Throw(gone);
            }

            return outcome;
        }

        var named = result;
        CommandOutcome recorded;

        try
        {
            (recorded, var taken) = _log.Recorded(layout, layout.Name, command, outcome, logStop);

            // The log is a record of the answer's only where it took its line: never one of a run deleted as the command ended.
            named = taken ? result with { Records = [.. result.Records, new FlowRecordPath("log", layout.LogFile(layout.Name))] } : result;
            recorded = recorded with { Facts = named };
        }
        catch (Exception logged) when (KnownCauses.Meaning(logged) is { Defect: false, Untold: not null })
        {
            // A place, or a refusal that carries one (OrchestrationLog.Record lets both through): never raised alone, the
            // answer and what was met before it lost.
            var said = KnownCauses.AfterTheEnd(
                outcome with { Details = [.. outcome.Details ?? [], $"its log '{layout.LogFile(layout.Name)}' could not take this line"] },
                logged,
                byThePlace: false);
            named = result with { Summary = said.Message, ExitCode = said.ExitCode };
            recorded = said with { Facts = named };
        }

        if (beside is { Defect: { } defect })
        {
            // The answer stands in the run's log; the defect is this tool's, raised as it came.
            ExceptionDispatchInfo.Throw(defect);
        }

        return json ? recorded with { Data = [FlowReports.Document(named)], Quiet = true } : recorded;
    }

    /// <summary>
    /// The handoffs among <paramref name="flow"/>'s steps that a pause wrote (<paramref name="written"/>, by instance),
    /// the pause's list read into a set once, so the walk is linear in the run's steps and the pause's handoffs.
    /// </summary>
    private List<FlowHandoffNamed> HandedOff(OrchestratorLayout layout, FlowFile flow, IEnumerable<string> written)
    {
        var pause = written.ToHashSet(StringComparer.Ordinal);
        return [.. FlowReports.HandoffsOf(_fileSystem, layout, flow).Where(handoff => pause.Contains(handoff.Instance))];
    }

    /// <summary>
    /// What <c>pause-orchestrator</c> answers once the pause is complete: each handoff it wrote, by its file, and each
    /// machine step still in progress, which the engine stays to record - after <paramref name="said"/>, the lines said first;
    /// a place the walk could not see past that the command met before it (<paramref name="met"/>) said after the answer,
    /// which stands (<c>Ended</c>). The run's steps are read here, once, for this answer alone: the facts its wait read at
    /// every look (<paramref name="state"/>) name none. Where they cannot be read the run is paused all the same, for the
    /// facts say so, and why no step of it is named is said after the answer's own words.
    /// </summary>
    private CommandOutcome Paused(OrchestratorLayout layout, FlowState state, bool json, IReadOnlyList<string> said, PlaceMet? met = null)
    {
        var pause = state.Pause!;
        var whole = SafeRead(() => _store.ReadFlow(layout), ref met, out var unread);
        var handoffs = whole is null ? [] : HandedOff(layout, whole, pause.Handoffs);

        // What runs is what the pause left to finish only while the state still says this pause complete: a session that took
        // the run up since runs steps of its own.
        var machine = whole?.Pause is { CompletedAt: not null } stands && stands.At == pause.At ? whole.MachineStepsRunning() : [];
        var records = new FlowRecordPath[] { new("stop", layout.StopFile), new("state", layout.FlowFile), new("status", layout.WorkflowStatusFile), new("plan", layout.WorkflowPlanFile) };

        var outcome = CommandOutcome.Ok(
            $"run '{layout.Name}' is paused{(handoffs.Count == 0 ? string.Empty : $"; {ReportText.Counted(handoffs.Count, "handoff")} written")}",
            [
                .. said,
                .. handoffs.Select(handoff => $"handoff of {handoff.Spelling}, written by the {handoff.By}: {handoff.File ?? $"not looked at: {handoff.Behind}"}"),
                .. machine.Count == 0 ? [] : new[]
                {
                    $"{ReportText.Counted(machine.Count, "machine step")} still in progress: {string.Join(", ", machine)}; the engine's process ends when {(machine.Count == 1 ? "it has" : "they have")}",
                },
            ]);

        if (unread is not null)
        {
            outcome = KnownCauses.Unread(outcome, unread);
        }

        return Ended(layout, PauseCommand, outcome, json, result => result with { Handoffs = handoffs }, met, state: StateRead.Read(state), records: records);
    }

    /// <summary>
    /// What a pause or a stop answers where the engine left before it saw it through - from one look at the run's records:
    /// its state, read once and handed on to the answer (<see cref="StateRead"/>); the request this command asked, taken back
    /// where <c>stop.json</c> holds it as asked, joined by no other's, so it reaches no later session
    /// (<see cref="OrchestrationStore.TakeBackStopFile"/>) - or, over a run that holds no state, which no session takes up, its
    /// own part of what the file holds, joined with others' or not - one another asked over it or beside it left as it
    /// stands, for its asker answers for it, and said (<see cref="FlowStopAsked.Kept"/>), unless what the file holds asks nothing of any engine
    /// any more by the run's state - closed, or to be closed over a run that ended done, taken back by --now, or the copy of
    /// ones acted on - which is taken out whoever asked it and said for what it is (<see cref="FlowStopAsked.Over"/>); one
    /// handed on in the run's state said as it holds
    /// there - to the session that holds the run now, whose engine stands on it as its start begins, or left by one that
    /// ended, for the next (<see cref="FlowStopAsked.Held"/>, <see cref="FlowStopAsked.Left"/>), never taken back, for it is
    /// the run's; one the run's done end closed said closed; and one in neither place taken by its engine
    /// (<see cref="FlowStopAsked.Taken"/>) - the engine that left, where no engine owns the run now, else the run's, for a
    /// session claimed since may hold what an engine took. What became of it is decided once, by its identity, by the one
    /// owner (<see cref="FlowStopAsked.Fate"/>) - from what the take-back found and the state as it left it, or, where the
    /// take-back could not be made, from what one look then reads of <c>stop.json</c> and the state
    /// (<see cref="StopAskedHolds"/>) - and said first, by that fate alone (<see cref="FlowStopAsked.Gone"/>); what else
    /// <c>stop.json</c> holds - asked since, or a copy that asks nothing - said after it, and so is the removal of the
    /// command's own request's copy the take-back took out, without its fate a second time, save one the take-back closed
    /// itself (<see cref="FlowStopAsked.OwnCopyRemoved"/>, <see cref="FlowStopFound.Closed"/>). All of it is read in one look inside
    /// the repository's one section, where every claim is made (<see cref="LeftLook"/>), so who holds the request is said from
    /// what that look found, never from records a claim changed between two reads. A run paused is paused, whoever paused
    /// it; one stopped by the stop asked is stopped; every other end is said as it is, and nothing was paused or stopped. Who
    /// goes on with the run - after a stop its engine took, the run ended stopped or paused, and after either command over a
    /// run left running - is said by the one owner of it from what the look found
    /// (<see cref="GoesOn"/>): never a resume that every claim of the run refuses - over a <c>stop.json</c> that cannot be
    /// taken, or an owner that does not read - nor one beside a session that claimed the run since. A
    /// request that could not be taken back - <c>stop.json</c> does not read, or it reads and cannot be removed - is looked
    /// at, and what holds there said in a line of its own, once: it stays asked for the run's next session, whose claim
    /// takes it as it begins, or refuses while it cannot (<see cref="FlowSessions.ClaimAsync"/>) - never said refused over a
    /// read of the file that failed and is whole at that look, which is said by itself; where the answer's first
    /// words say what became of it - closed, taken back by --now, or taken by its engine (<see cref="FlowStopAsked.WordsOf"/>)
    /// - the look's line beside them says only what they do not: that the file still holds its copy, and what else it holds,
    /// never its fate a second time. A take-back the run's
    /// state failed - it could not be read, or a done run's close could not be written - is said as the state's failure,
    /// once, in its own words, never as one of <c>stop.json</c>, whose request stays where it is. A section that could not
    /// be entered is answered as a wait that could not read how the run stands (<see cref="WaitUnread"/>). A state there
    /// that does not read is said so - never one the run does not hold - its failure's words said once, after the answer's,
    /// and a place the walk could not see past after the answer, which stands (<c>Ended</c>); and a request
    /// <c>stop.json</c> holds no more beside such a state is said untold - whether it stays asked could not be told, and the
    /// answer claims nothing of whether anything was paused or stopped - never taken by an engine, for only the state tells
    /// one handed on, taken back by --now or acted on.
    /// </summary>
    private CommandOutcome EngineLeft(OrchestratorLayout layout, string command, FlowStopFile mine, bool json)
    {
        var asked = mine.Stop is not null ? "stop" : "pause";

        // One look inside the repository's one section, where every claim is made - its hand-on and its owner alike: the
        // take-back first, then the state as it left it, then the run's owner, so who holds the request is read from what the
        // look found, never from records a claim changed between two reads. A section that could not be entered read none of
        // them: what kept it closed is said once, as what it is - never as a request that does not read, nor a state - beside
        // what one look outside it shows of the request (WaitUnread).
        LeftLook? look;
        RunLook? within = null;

        try
        {
            look = _store.AcrossRuns(layout, () =>
            {
                within = Look(layout);
                return within is { Gone: null, Unseen: null } ? LeftLook.Of(layout, mine, _store, this) : null;
            });
        }
        catch (Exception unentered) when (KnownCauses.UnplacedOrPlace(unentered))
        {
            return WaitUnread(layout, command, mine, unentered, json, state: null);
        }

        // A look inside the section that met something read none of it, as a section that could not be entered: answered as a
        // wait that could not read how the run stands, what it met said once (WaitUnread).
        if (within?.Unseen is { } unlooked)
        {
            return WaitUnread(layout, command, mine, unlooked, json, state: null);
        }

        // The run was deleted as the command waited, what it asked with it: no request stays, and nothing of the run is named
        // (Ended). The deletion is made in this section, so it is whole or not begun.
        if (look is null)
        {
            return Ended(layout, command, CommandOutcome.Refused(FlowStopAsked.WentWith(layout.Name, $"the {asked}")), json, looked: within);
        }

        // The look the answer's end makes, made where the request is looked at again, after the section, and handed on.
        RunLook? ending = null;

        var (found, taking, untakable, unremoved, stateFailed, asRead, reading, owner, ownerTold, owning) = look;
        var flow = asRead.Flow;
        var unread = PlaceMet.With(PlaceMet.With(taking, reading?.Met), owning?.Met);

        // The take-back's failure of the state is said once, by the answer's lines: the document says the look's own failure
        // to read it only where it is another.
        StateRead? state = stateFailed is not null && asRead.Unread == stateFailed ? StateRead.Said : asRead;
        bool? live = ownerTold && owner is null ? false : null;
        FlowAskedFate? fate;
        string? said = null;
        string? after = null;
        List<string> stands = [];

        // Whether the run's next claim is refused over stop.json, as the look that read it last found it.
        var stopUntaken = false;

        // Where stop.json held nothing, the take-back read no state, and the look's read of it alone tells where the request
        // went: one that could not be read tells nothing.
        var unheld = found is null && untakable is null && unremoved is null && taking is null && stateFailed is null;

        if (found is not null || (unheld && asRead.Whole))
        {
            // The take-back was made: what became of the command's own request is decided by the one owner, by its identity,
            // from what the take-back found and the state as it left it - or, where stop.json held nothing, the state the look
            // read after it.
            var decided = found is null ? flow : found.State;
            var takenBack = found?.TakenBack == true;
            fate = FlowStopAsked.Fate(mine, found?.Found, decided, takenBack);

            // Who holds a request handed on is read - the run's owner as the look found it, a session claimed since among it -
            // never guessed. One kept joined is kept by the run's state: over a run that holds none the take-back took the
            // command's own part out.
            said = fate == FlowAskedFate.Kept ? FlowStopAsked.Kept(mine, found!.Found, layout.StopFile, live: false)
                : fate == FlowAskedFate.Handed ? HandedHolds(decided!.Handed!, mine, owner)
                : null;

            // What stop.json holds that was asked since stays asked - never said to be taken by a session over a run that holds
            // no state (StateRead.HoldsNone), which none takes up; what the take-back took out that asks nothing - the copy
            // of requests acted on, of ones --now took back, or what a done run closed - is said for what it is, once; the
            // command's own request's copy alone, whose fate the answer says, said removed without that fate a second time
            // (FlowStopAsked.OwnCopyRemoved).
            var since = FlowStopAsked.Since(mine, found?.Found, decided, takenBack);
            var takenOut = takenBack ? found!.Found : null;
            after = since is not null ? FlowStopAsked.AskedSince(since, layout.StopFile, live: false, asRead.HoldsNone)
                : takenOut is not null && decided?.Weigh(takenOut) is { } kind && FlowRequestsHeld.AsksNothing(kind)
                    ? mine.HeldBy(takenOut) ? FlowStopAsked.OwnCopyRemoved(takenOut, kind, layout.StopFile, found!.Closed) : FlowStopAsked.Over(takenOut, kind, layout.StopFile)
                    : null;
        }
        else
        {
            // The take-back could not be made, or found nothing beside a state that could not be read: one look says what
            // holds, its fate decided by the same owner from what the look
            // read of stop.json and the state - the records first, and the run's done end only for one the file asks anew,
            // which it closes (FlowRequestsHeld.Done) - never taken for asked still. That stop.json could not lose the request
            // is the look's to say with what stays there, which every claim of a run that holds a state is refused over; a read of it that failed, in a
            // line of its own, for the look reads it again; the state's, said once in its own words, is never stop.json's.
            ending = Look(layout);
            var looked = StopAskedHolds(layout, $"the {asked}", mine, left: true, unremoved, ending, ref unread, ref state);
            stopUntaken = looked.Unread || unremoved is not null;
            fate = looked.Fate;
            var words = FlowStopAsked.WordsOf(fate, unheld);
            said = words == FlowFateWords.ByItsLine ? looked.Line : null;

            // Where the answer's first words say what became of the request - closed, taken back by --now, or taken by its
            // engine (FlowStopAsked.Gone) - the look adds only what they do not say: that stop.json still holds its copy, and
            // what else it holds; never its fate a second time. Left asked, or untold, the look's line says where it stands -
            // in those first words, where nothing was there to take back.
            if (words == FlowFateWords.Alone)
            {
                if (looked.Still is not null || looked.Besides is not null)
                {
                    stands.Add(ReportText.Apart(new[] { looked.Still, looked.Besides }.OfType<string>()));
                }
            }
            else if (words == FlowFateWords.Untaken)
            {
                stands.Add(looked.Line);
            }

            if (stateFailed is not null)
            {
                stands.Add(ReportText.Sentence(stateFailed));
            }

            stands = [.. FlowStopAsked.SaidOnce(stands, unremoved ?? untakable, looked)];
        }

        var closed = fate == FlowAskedFate.Closed;
        var status = flow?.Status;
        var records = new FlowRecordPath[] { new("stop", layout.StopFile), new("state", layout.FlowFile), new("report", layout.ReportFile) };
        var how = FlowStopAsked.Gone(fate, mine, said, live, unheld);

        if (after is not null)
        {
            how = $"{how}; {after}";
        }

        // A look's line that says why the file could not be taken ends as a sentence, and the answer goes on from it.
        how = how.TrimEnd('.');

        if (command == PauseCommand && flow?.Pause is { CompletedAt: not null } && status == nameof(FlowRunStatus.Paused))
        {
            return Paused(layout, flow, json, [$"{how}; the run is paused", .. stands], unread);
        }

        // Who goes on with the run, said by its one owner (GoesOn) from what this look found, never from a second one: the
        // session that claimed it since, where the look found its owner live; else a resume, or why each is refused. The state's
        // write is the take-back's close of a run that ended done alone, which neither answer below says it of.
        var goesOn = owner is not null ? ClaimantGoesOn : GoesOn(layout, asRead, ownerUnread: !ownerTold, stopUntaken, stateUnwritten: false);
        RunEnd outcome;

        if (command == StopCommand && !FlowStopAsked.TakenByNoEngine(fate) && status is nameof(FlowRunStatus.Stopped) or nameof(FlowRunStatus.Paused))
        {
            outcome = CommandOutcome.Ok(
                $"run '{layout.Name}' is {status!.ToLower(CultureInfo.InvariantCulture)}",
                [how, .. stands, goesOn]);
        }
        else
        {
            // A state there that the read could not read - a place met on the way to it, or a failure of its own - is
            // there, unread: never said to be none.
            var stateStands = status switch
            {
                null => asRead.HoldsNone ? "holds no state" : "has a state this process could not read",
                nameof(FlowRunStatus.Running) => $"was left running: its engine has gone without ending it - a crash, or stop-orchestrator --now - and {goesOn}",
                _ => $"is {status.ToLower(CultureInfo.InvariantCulture)}",
            };

            // A done run closes what was asked of it, whose words say why nothing was paused or stopped; and nothing is said to
            // have been where neither the state, unread, nor the request's fate tells that no engine carried it out.
            var untold = !asRead.Whole && !FlowStopAsked.TakenByNoEngine(fate);
            outcome = RunEnd.OfItsRecords(CommandOutcome.Refused(
                closed || untold ? $"run '{layout.Name}' {stateStands}; {how}" : $"run '{layout.Name}' {stateStands}; {how}, so nothing was {(asked == "pause" ? "paused" : "stopped")}",
                stands));
        }

        return Ended(layout, command, outcome, json, met: unread, state: state, records: records, looked: ending);
    }

    /// <summary>
    /// What a pause or a stop answers where its wait could not read what it waits on - the run's state, whether the request
    /// was taken, the engine's owner: never raised past what became of the request, which is looked at once and said as it
    /// holds (<see cref="StopAskedHolds"/>) - taken by the engine, staying asked for the engine's poll or the run's next
    /// session, handed on to a session, acted on, closed by a done run, taken back by <c>stop-orchestrator --now</c>, or there
    /// and unread, by its one fate (<see cref="FlowStopAsked.Fate"/>) - with what kept the wait from reading: a failure no place made
    /// (<see cref="KnownCauses.Unplaced"/>) in a line of its own and its code (<see cref="KnownCauses.UnplacedCode"/>); a place
    /// the walk could not see past, or a refusal carrying one, ending it refused (<see cref="HarnessExit.Refused"/>), said
    /// after the answer, which stands (<c>Ended</c>). The state the wait read, or could not, is handed on to the look and the
    /// answer (<paramref name="state"/>), so neither reads it a second time and its failure is said once.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="command">The command whose wait it was.</param>
    /// <param name="mine">The request the command asked.</param>
    /// <param name="unread">What kept the wait from reading.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    /// <param name="state">The run's state as the wait read it; null where it did not read it.</param>
    private CommandOutcome WaitUnread(OrchestratorLayout layout, string command, FlowStopFile mine, Exception unread, bool json, StateRead? state)
    {
        var asked = mine.Stop is not null ? "stop" : "pause";
        var place = PlaceMet.Of(unread);
        var met = place;
        var look = Look(layout);
        var holds = StopAskedHolds(layout, $"the {asked}", mine, left: false, untaken: null, look, ref met, ref state).Explained;
        var outcome = CommandOutcome.Failed(
            place is not null ? HarnessExit.Refused : KnownCauses.UnplacedCode(unread),
            $"waiting for the {asked} of '{layout.Name}' could not read how the run stands; {holds}",
            place is null ? [ReportText.Sentence(unread.Message)] : []);

        // What the look met that is what kept the wait from reading, said already, is not said again (RunLook.Beyond).
        return Ended(layout, command, outcome, json, met: met, state: state, records: [new FlowRecordPath("stop", layout.StopFile)], looked: look.Beyond(unread));
    }

    /// <summary>
    /// <c>stop-orchestrator --now</c>: the engine's process ended without asking it - only one of this machine's, only
    /// the process its owner names by its start, and never this one nor one whose tree holds this one - then its owner is
    /// removed and what its steps left running is ended: a contained child's session, a leg's process group, and a pause or
    /// a stop asked of it before, which its end serves, taken back - in <c>stop.json</c>, and handed on to its session in the
    /// run's state, by its claim or taken by its poll, where its engine had not acted on it yet - save where the run holds no
    /// state yet to record it taken back in, which is left as asked and said so, each asker's wait taking its own part back
    /// (<see cref="FlowStopAsked.Unrecorded"/>), and the answer saying no session goes on with a run that holds none - read
    /// from the state the answer read, once, whichever way the take-back went (<see cref="FlowStopAsked.NoSessionGoesOn"/>). A process that could not be ended is a failure, said;
    /// what is left is what a crash leaves, less those processes. A session that claimed the run between the engine's end
    /// and this command's section keeps what was asked - its own claim took it up - and is said to. A run deleted between the
    /// two is asked about in that section, before anything is removed or taken back (<see cref="Look"/>): the engine's end
    /// said, and that what was asked of it went with the run (<see cref="FlowStopAsked.WentWith"/>), nothing of it read or named.
    /// A look there that met something - a place, or a failure no place made - cannot tell whether the run there is the one
    /// the command read: its owner is not removed and nothing asked of it is taken back, the engine's end said with that, and
    /// what the look met said after the answer, which stands (13 for a place, 16 for a failure no place made).
    /// One deleted after the section - as the sweep ends what its steps left - is asked about again before anything of it is
    /// read for the answer, and said the same: never what was taken back, nor who goes on, read of a run that is gone.
    /// </summary>
    private async Task<CommandOutcome> EndNowAsync(OrchestratorLayout layout, RunOwner held, bool json, CancellationToken cancellationToken)
    {
        var name = _owner.Named(held);

        var ending = await _identity.EndWhereItStandsAsync(held, _timings.StopWait, cancellationToken).ConfigureAwait(false);

        if (ending.NothingMoreToDo($"the engine of run '{layout.Name}'", name, "owner", $"{StopCommand} {layout.Name}", _timings.StopWait) is { } nothingMore)
        {
            return Ended(layout, StopCommand, nothingMore, json);
        }

        // A pause or a stop asked of the engine before - one whose wait was cancelled, staying asked, or one handed on to its
        // session in the run's state, by its claim or taken by its poll, that its engine had not acted on - was asked of the
        // engine this ended where it stood, which keeps no pause beside it: taken back with it at once, inside the repository's
        // one section every claim is made in, as its owner is removed - so no session claimed once the engine is ended, whose
        // claim takes what it finds asked (FlowSessions.ClaimAsync), begins by applying it - recorded taken back in the run's
        // state before stop.json loses it, so a person waiting on it is told --now took it back (OrchestrationStore.TakeBackNow),
        // and said. One that cannot be taken back is said as it holds, once, by the file that failed: stop.json's, looked at
        // (StopAskedHolds); the state's, in its own words. Where another session claimed the run as its engine ended, what was
        // asked is that session's. What the section's own reads meet - the owner that could not be read or removed - never
        // escapes the answer, which stands: said after it, a place as a place is, a failure no place made in a line of its own,
        // and what was asked left as it stands.
        PlaceMet? met = null;
        string? untakable = null;
        string? ownerUnread = null;
        var ownerLeft = false;
        (bool ClaimedSince, FlowEndedNow? Back, bool Gone) took = (false, null, false);

        // The section's look at whether the run went (Look): one that met something cannot tell whether the run there is the
        // one the command read, so nothing of it is removed or taken back - said so, what the look met said after the answer.
        RunLook? within = null;

        try
        {
            took = _store.AcrossRuns(layout, () =>
            {
                if (_owner.Live(layout) is not null)
                {
                    return (true, (FlowEndedNow?)null, false);
                }

                // A run deleted since the command read it - its deletion no longer refused once its engine was ended - holds
                // nothing to take back, and nothing of it is read or written: asked here, in the section a deletion is made in.
                within = Look(layout);

                if (within.Gone is not null || within.Unseen is not null)
                {
                    return (false, null, within.Gone is not null);
                }

                _owner.RemoveGone(layout);

                // No owner stands, and no claim can be made inside the section: what stop.json asks anew and a request handed on
                // in the run's state - one no session's engine acted on, the ended engine's own, handed by its claim or taken by
                // its poll - are taken back, closed over a run that ended done, by the one owner of the rule
                // (FlowRequestsHeld): the state written first, then the file removed, so nothing leaves the file that the state
                // does not record, and a copy the file could not lose asks nothing.
                return (false, SafeRead(() => _store.TakeBackNow(layout), ref met, out untakable), false);
            });
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            ownerLeft = true;

            if (KnownCauses.Unplaced(unread))
            {
                ownerUnread = ReportText.Sentence($"its owner '{layout.OwnerFile}' could not be read or removed, so what was asked of it was not taken back: {unread.Message.TrimEnd('.')}");
            }
            else
            {
                met = PlaceMet.With(met, unread);
            }
        }

        if (within?.Unseen is not null)
        {
            ownerLeft = true;
            ownerUnread = $"whether run '{layout.Name}' still stands could not be told, so its owner was not removed and what was asked of it was not taken back";
        }

        // Gone already or ended now, the engine leaves its steps' children to the sweep, which ends what its owner's end left.
        var ended = (await _children.SweepAsync(layout, StopCommand).ConfigureAwait(false)).Ended;
        IReadOnlyList<string> endedWithIt = ended.Count == 0 ? [] : [$"what its steps left running was ended with it: {EndedChildSessions.Counted(ended)}"];

        // A run deleted in the section, or since - the answer reads the run's state and owner below, which a run that is gone
        // does not hold. The look after the sweep is the answer's, handed on to what holds of the request and to the end; a
        // section's look that met something is that look, never made twice.
        var look = took.Gone || within?.Unseen is not null ? within! : Look(layout);

        if (look.Gone is not null)
        {
            // The engine's end said, and that what was asked of it went with the run - no record named, nothing read of it,
            // no session said to go on (Ended, the one owner of the end over a run that is gone).
            return Ended(layout, StopCommand, CommandOutcome.Ok(
                ending.How == ProcessEnded.AlreadyGone ? $"the engine of run '{layout.Name}' ({name}) had already ended" : $"ended the engine of run '{layout.Name}' ({name}) where it stood",
                [.. endedWithIt, FlowStopAsked.WentWith(layout.Name, what: null)]), json, met: met, looked: look);
        }

        StateRead? state = null;
        var stopUntaken = false;

        IReadOnlyList<string> askedOfIt = took.ClaimedSince
            ? ["another session claimed the run as its engine ended: what was asked of the engine before is that session's"]
            : [.. TakenBackNow(layout, took.Back, untakable, ownerUnread, look, ref met, ref state, out stopUntaken), .. ownerUnread is null ? Array.Empty<string>() : [ownerUnread]];

        // The session that claimed the run since goes on with it; otherwise who does is read from what the next claim reads,
        // never from which way the take-back went (GoesOn).
        var goesOn = took.ClaimedSince ? ClaimantGoesOn
            : GoesOn(layout, StateOf(layout, ref met, ref state), ownerUnread: ownerLeft && !OwnerLooked(layout, ref met).Told, stopUntaken, stateUnwritten: took.Back?.StateUnwritten == true);

        if (ending.How == ProcessEnded.AlreadyGone)
        {
            return Ended(layout, StopCommand, CommandOutcome.Ok(
                $"the engine of run '{layout.Name}' ({name}) had already ended; {(took.ClaimedSince ? "another session has claimed the run since" : look.Unseen is not null ? "its owner was not removed" : ownerLeft ? "its owner could not be read or removed" : "its owner was removed")}",
                [.. endedWithIt, .. askedOfIt, goesOn]), json, met: met, state: state, looked: look);
        }

        return Ended(layout, StopCommand, CommandOutcome.Ok(
            $"ended the engine of run '{layout.Name}' ({name}) where it stood",
            [.. endedWithIt, .. askedOfIt, $"what it left is what a crash leaves; {goesOn}"]), json, met: met, state: state, looked: look);
    }

    /// <summary>Who goes on with a run a session claimed since its engine went: that session, for every other claim is refused while it holds the run.</summary>
    private const string ClaimantGoesOn = "the session that claimed it goes on with the run";

    /// <summary>
    /// Who goes on with a run whose engine is gone - ended by <c>stop-orchestrator --now</c>, or gone as a pause or a stop
    /// waited on it (<see cref="EngineLeft"/>) - no session having claimed it since (<see cref="ClaimantGoesOn"/>): none, over
    /// a run that holds no state yet, which no session takes up (<see cref="FlowStopAsked.NoSessionGoesOn"/>); else a resume,
    /// from the records - refused, and said so, while what its claim reads (<see cref="FlowRunOwner.Claim"/>) cannot be read or
    /// taken, or the state, which its claim writes, cannot be written, each file named: never a resume said to go on that every
    /// claim of the run refuses.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="state">The run's state as the answer read it.</param>
    /// <param name="ownerUnread">Whether the run's owner does not read.</param>
    /// <param name="stopUntaken">Whether <c>stop.json</c> could not be read, or taken out (<see cref="TakenBackNow"/>, <see cref="FlowStopLook.Unread"/>, <see cref="FlowStopFound.Unremoved"/>).</param>
    /// <param name="stateUnwritten">Whether the run's state read and could not be written (<see cref="FlowEndedNow.StateUnwritten"/>).</param>
    private static string GoesOn(OrchestratorLayout layout, StateRead state, bool ownerUnread, bool stopUntaken, bool stateUnwritten)
    {
        if (state.HoldsNone)
        {
            return FlowStopAsked.NoSessionGoesOn;
        }

        List<string> refusing = [];

        if (ownerUnread)
        {
            refusing.Add($"'{layout.OwnerFile}' does not read");
        }

        if (stopUntaken)
        {
            refusing.Add($"'{layout.StopFile}' cannot be taken");
        }

        if (!state.Whole)
        {
            refusing.Add($"'{layout.FlowFile}' does not read");
        }
        else if (stateUnwritten)
        {
            refusing.Add($"'{layout.FlowFile}' cannot be written");
        }

        return refusing.Count == 0
            ? $"{ResumeCommand} goes on from the records"
            : $"{ResumeCommand} is refused while {ReportText.Listed(refusing, "and")}: mending {(refusing.Count == 1 ? "it" : "them")} lets a session go on from the records";
    }

    /// <summary>
    /// What <c>stop-orchestrator --now</c> says of what was asked of the engine it ended, each said once, by what the one owner
    /// of the rule decided of it, as the take-back hands it back (<see cref="FlowEndedNow.Anew"/>,
    /// <see cref="FlowEndedNow.Closes"/>) - never decided here again: over a run that ended done, what <c>stop.json</c> asked
    /// anew closed, for a done run's state hands nothing on; otherwise what was taken back - asked anew in the file, and handed
    /// on to the ended engine's session; and the copy of one closed, taken back or acted on, removed, for what it is. A file
    /// that could not lose what the state records is said to hold its copy, which asks nothing; where the run holds no state
    /// yet, nothing was taken back, for nothing could record it, and what the file holds is said to stay there, each asker's
    /// wait on it taking its own part back (<see cref="FlowStopAsked.Unrecorded"/>) - the state read whole and not there kept
    /// for the answer, which reads it no second time. Where nothing could be
    /// taken back, the failure is said by the file that failed: <c>stop.json</c>'s read, said beside what one look then shows it
    /// holds (<see cref="StopAskedHolds"/>) - read whole by that look, no claim is refused over it, and where neither it nor
    /// the state holds a request, nothing is said of one (<see cref="FlowStopLook.Nothing"/>); the state's, in its own words, once - what the file asked anew said as the one owner
    /// decided it, closed by a done end, the file still holding it, or staying asked, and the request the state holds handed on
    /// named where it stays, for the run's next session, which takes it up as it begins. The answer's document reads the state
    /// as the take-back left it - or as read, where its write failed - never a state the take-back could not read. Where the
    /// owner could not be read or removed, which kept the take-back from being made and is said by itself, nothing - save a
    /// <c>stop.json</c> that does not read, which the run's next claim is refused over.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="back">What the take-back made; null where it was not made.</param>
    /// <param name="untakable">The words of <c>stop.json</c>'s failure, no place's, that kept the take-back from being made; null where none did.</param>
    /// <param name="ownerUnread">What is said of an owner that could not be read or removed, or was not for a look at whether the run went that met something; null where it was.</param>
    /// <param name="looked">The answer's look at whether the run went (<see cref="Look"/>), handed on to what holds of the request.</param>
    /// <param name="met">What was met so far, and the place a look met after it.</param>
    /// <param name="state">The run's state as said, for the answer's document, which reads it no second time.</param>
    /// <param name="untaken">Whether <c>stop.json</c> could not be read, or could not lose what it holds: every claim of the run is refused while it stays so.</param>
    private IReadOnlyList<string> TakenBackNow(OrchestratorLayout layout, FlowEndedNow? back, string? untakable, string? ownerUnread, RunLook looked, ref PlaceMet? met, ref StateRead? state, out bool untaken)
    {
        if (ownerUnread is not null)
        {
            var there = StopAskedHolds(layout, "what was asked of it before", mine: null, left: true, untaken: null, looked, ref met, ref state);
            untaken = there.Unread;
            return untaken ? [there.Line] : [];
        }

        if (back is null)
        {
            // stop.json could not be read, or a place kept the take-back from being made: what holds there is looked at, the
            // file's failure said once, in a line of its own where the look's words do not say it (FlowStopAsked.SaidOnce), and
            // the request the state holds handed on, which stays handed on for the run's next session, named - once: where the
            // look's line names it, by the fate it words (FlowStopAsked.WordsOf), it is not named again.
            var holds = StopAskedHolds(layout, "it", mine: null, left: true, untaken: null, looked, ref met, ref state);
            // A fact of the look that read the file: read whole now, no claim is refused over a read that failed before it.
            untaken = holds.Unread;

            if (holds.Nothing)
            {
                // Neither the file nor the state, both read whole, holds a request: nothing is said of one, as a take-back that
                // finds none says nothing - what kept this one from being made alone, where no place did.
                return FlowStopAsked.SaidOnce([], untakable, holds);
            }

            var staying = FlowStopAsked.WordsOf(holds.Fate) == FlowFateWords.ByItsLine ? null : StateOf(layout, ref met, ref state).Flow?.Handed;
            return FlowStopAsked.SaidOnce([FlowStopAsked.NotTakenBackNow(holds.Line), .. Staying(staying)], untakable, holds);
        }

        var (found, before, after, stateFailed, unremoved) = back;
        var (fresh, closes) = (back.Anew, back.Closes);
        untaken = unremoved is not null;

        if (stateFailed is not null)
        {
            // The state could not be read, or written to record what is taken back: nothing was, said once in the state's own
            // words. A state that did not read is that failure, which the answer's document says no second time; one read and
            // not written stands as read. What stop.json asks anew is said by what the one owner decided of it: closed by the
            // run's done end, which whoever takes it next closes, the file still holding it; else it stays asked - all of it,
            // where no state was read to weigh it by - and the request handed on stays handed on, for the next session.
            state = before is null ? StateRead.Said : StateRead.Read(before);
            var anew = before is null ? found : fresh;
            return
            [
                FlowStopAsked.NotTakenBackNow(ReportText.Sentence(stateFailed).TrimEnd('.')),
                .. closes is not null ? [FlowStopAsked.Copied(closes, FlowAskedFate.Closed, layout.StopFile, untaken: null)]
                    : anew is null ? Array.Empty<string>() : [FlowStopAsked.Stays(anew.What, layout.StopFile, live: false, untaken: null)],
                .. Staying(before?.Handed),
            ];
        }

        if (before is null)
        {
            // The run holds no state yet, as the take-back read it whole - which the answer reads no
            // second time: nothing records what the file held, so nothing was taken back - it stays there as asked, each
            // asker's wait taking its own part back, never taken out unrecorded for its waiter to be told an engine took it.
            state = StateRead.Read(null);
            return found is null ? [] : [FlowStopAsked.NotTakenBackNow(FlowStopAsked.Unrecorded(found, layout.StopFile))];
        }

        // The state as the take-back left it - written, or as read where nothing changed - for the answer's document, which
        // reads it no second time; what became of each request said by what the one owner decided, never decided here again.
        state = StateRead.Read(after ?? before);
        List<string> said = [];

        if (closes is not null)
        {
            // What the done run closed, once - what stop.json asked anew, for a done run's state hands nothing on: out of
            // the file, or, where the file could not lose it, still held there.
            said.Add(unremoved is null ? FlowStopAsked.Over(closes, FlowAskedFate.Closed, layout.StopFile) : FlowStopAsked.Copied(closes, FlowAskedFate.Closed, layout.StopFile, unremoved));
            unremoved = null;
        }
        else
        {
            if (fresh is not null)
            {
                said.Add(FlowStopAsked.TakenBackWith(fresh.What, polled: null));
            }

            if (before.Handed is { } handed)
            {
                said.Add(FlowStopAsked.TakenBackWith(handed.Asked.What, handed.Polled == true));
            }
        }

        if (back.Copy is { } copy)
        {
            // The copy of one closed, taken back or acted on, said for what it is: removed - or, where the file could not lose
            // it, still held there, asking nothing.
            said.Add(unremoved is null ? FlowStopAsked.Over(found!, copy, layout.StopFile) : FlowStopAsked.Copied(found!, copy, layout.StopFile, unremoved));
        }
        else if (unremoved is not null)
        {
            // The state records what the file still holds: its copy asks nothing, and the next poll, claim or take-back removes it.
            said.Add(FlowStopAsked.StillHeld(back.Left ?? FlowAskedFate.EndedNow, layout.StopFile, unremoved));
        }

        return said;

        IReadOnlyList<string> Staying(FlowHanded? handing)
            => handing is null ? [] : [FlowStopAsked.Left(handing.Asked.What, _owner.Named(handing.To), handing.Polled == true)];
    }

    /// <summary>
    /// A record read for an answer that must not fail for it: null where it is not there or does not read - past a place
    /// the walk could not see past among what does not read, which is never swallowed: kept with what was met before it
    /// (<paramref name="met"/>, after every one met before it, <see cref="PlaceMet.With"/>), for the answer to say
    /// after its own words, which stand (<see cref="KnownCauses.AfterTheEnd"/>) - the one way every such read keeps it, in a
    /// session and outside one alike.
    /// </summary>
    /// <param name="read">The read.</param>
    /// <param name="met">What was met so far, and the place this read met after it, where it met one.</param>
    private static T? SafeRead<T>(Func<T?> read, ref PlaceMet? met)
        where T : class
        => SafeRead(read, ref met, out _);

    /// <summary>
    /// A record read for an answer that must not fail for it (<see cref="SafeRead{T}(Func{T}, ref PlaceMet)"/>), the words
    /// of a failure no place made given too (<paramref name="unread"/>) - a refusal that carries no place, or a file failure,
    /// a take-back's removal of what it read among them (<see cref="OrchestrationStore.RemoveStopFile"/>), by the one rule of it
    /// (<see cref="KnownCauses.Unplaced"/>) - for an answer that says a record there that does not read, or stays where a
    /// take-back could not remove it, apart from one that is not there.
    /// </summary>
    /// <param name="read">The read.</param>
    /// <param name="met">What was met so far, and the place this read met after it, where it met one.</param>
    /// <param name="unread">The words of the failure that kept the record unread, where no place did; null otherwise.</param>
    private static T? SafeRead<T>(Func<T?> read, ref PlaceMet? met, out string? unread)
        where T : class
    {
        unread = null;

        try
        {
            return read();
        }
        catch (Exception failed) when (KnownCauses.UnplacedOrPlace(failed))
        {
            if (KnownCauses.Unplaced(failed))
            {
                unread = failed.Message;
            }
            else
            {
                met = PlaceMet.With(met, failed);
            }

            return null;
        }
    }

    /// <summary>
    /// What holds of a pause or a stop asked through <c>stop.json</c> as the command looks at it now, never raised past its
    /// answer - one look at each record, said as that look shows it in the one wording of it (<see cref="FlowStopAsked"/>).
    /// <c>stop.json</c> is read once: there and not a request (<see cref="FlowStopAsked.Unread"/>), or not to be looked at or
    /// read by this process, which tells nothing of it (<see cref="FlowStopAsked.Untold"/>) - the store's code tells the two
    /// apart (<see cref="OrchestrationStore.ReadStopFile"/>). Then the run's state, read once or handed in
    /// (<paramref name="state"/>), and what became of the command's own request decided by the one owner, by its identity,
    /// from the two (<see cref="FlowStopAsked.Fate"/>) - no other decision made before it - and said by that fate: staying
    /// asked, or kept joined with another asker's (<see cref="FlowStopAsked.Kept"/>); handed on to a session
    /// (<see cref="FlowStopAsked.Held"/>, <see cref="FlowStopAsked.Left"/>); closed by the run's done end - or asked anew of a
    /// run that ended done - or acted on by the engine, its copy in <c>stop.json</c> said for what it is, never as staying
    /// asked (<see cref="FlowStopAsked.Copied"/>); or taken by the engine (<see cref="FlowStopAsked.Taken"/>). What else
    /// <c>stop.json</c> holds - asked since (<see cref="FlowStopAsked.Since"/>), or another asker's copy that asks nothing
    /// (<see cref="FlowStopAsked.OthersCopy"/>) - is said after it, and kept apart too (<see cref="FlowStopLook.Besides"/>); and the
    /// failure of the file those words say is kept with them (<see cref="FlowStopLook.Says"/>), for the answer to say its own
    /// once, and so is that the file could not be read (<see cref="FlowStopLook.Unread"/>), which refuses every claim. Where the command asked none and looks at whatever was
    /// asked of the engine, what <c>stop.json</c> holds is said for what it is by the state - a copy that asks nothing, the
    /// copy of the request handed on, said as the state holds it - else staying asked; and where it holds nothing, the request
    /// the state holds handed on, else nothing (<see cref="FlowStopLook.OfNothing"/>): never that an engine took one no file
    /// tells of. Taken back by <c>stop-orchestrator --now</c> where the state records it so. A state that could not be read cannot tell what
    /// became of a request the file holds no more: that is said, its failure said once by the answer that is handed it.
    /// Whether the run's engine lives is looked at once, where the caller did not see it leave (<paramref name="left"/>), and
    /// said as that look shows it: live, gone, or not to be told. A place a look met is kept with what was met before it
    /// (<paramref name="met"/>, after every one met before it).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="mine">The request the command asked, as it wrote it; null where the command asked none and looks at what was asked of the engine.</param>
    /// <param name="left">
    /// Whether the run's engine is gone: true where the command saw it leave, false where it is looked at, and null where it
    /// is the asker's own session's, ending - its engine may drive the run on, or leave the request to the next session.
    /// </param>
    /// <param name="untaken">
    /// Why <c>stop.json</c>, read, could not lose the command's request - the failure of its removal, which every claim of a
    /// run that holds a state meets while it stands; null where none did, or the command asked none, which takes nothing out by this look: a read of the file that failed is no fact of this look, which reads it
    /// again, and its answer says it apart (<see cref="FlowStopAsked.SaidOnce"/>).
    /// </param>
    /// <param name="looked">
    /// The answer's look at whether the run went (<see cref="Look"/>), which the caller hands on to its end too, so what it
    /// met is said once, after the answer.
    /// </param>
    /// <param name="met">What was met so far, and the place the look met after it, where it met one.</param>
    /// <param name="state">The run's state as the command read it, which the look reads no second time; null where it was not read, and the look's read of it then.</param>
    private FlowStopLook StopAskedHolds(OrchestratorLayout layout, string what, FlowStopFile? mine, bool? left, string? untaken, RunLook looked, ref PlaceMet? met, ref StateRead? state)
    {
        FlowStopFile? found;

        // A run deleted since the command read it took what was asked of it with it: nothing there is of the run asked. A
        // look that met something cannot tell whether the run there is the one the command read, so nothing there is read
        // for it: whether the request stays asked is not told, and what the look met is said after the answer, by its end.
        if (looked.Gone is not null)
        {
            return new FlowStopLook(FlowStopAsked.WentWith(layout.Name, mine is null ? null : what));
        }

        if (looked.Unseen is not null)
        {
            return new FlowStopLook(FlowStopAsked.Untold(what, why: null));
        }

        try
        {
            found = _store.ReadStopFile(layout);
        }
        catch (Exception failed) when (KnownCauses.Unplaced(failed))
        {
            // The store's one answer of the kinds (ReadStopFile): a file there that does not read as a request is refused;
            // whether it is there that cannot be told, or a file this process could not read, is a failure - which tells
            // nothing of what is asked there, so it is never said to be a request that does not read. Over a run that holds no
            // state, its engine gone, a request that does not read asks nothing of any session, as one that reads does.
            if (KnownCauses.UnplacedCode(failed) != HarnessExit.Refused)
            {
                return new FlowStopLook(FlowStopAsked.Untold(what, failed.Message), Says: failed.Message, Unread: true);
            }

            var asksNoSession = StateOf(layout, ref met, ref state).HoldsNone && FlowStopAsked.AsksNoSession(Looked(left, layout, ref met).Live, stateless: true);
            return new FlowStopLook(FlowStopAsked.Unread(what, layout.StopFile, failed.Message, asksNoSession), Says: failed.Message, AsksNoSession: asksNoSession, Unread: true);
        }
        catch (Exception untold) when (KnownCauses.Meaning(untold) is { Defect: false, Untold: not null })
        {
            met = PlaceMet.With(met, untold);
            return new FlowStopLook(FlowStopAsked.Untold(what, why: null), Unread: true);
        }

        var (owner, live) = Looked(left, layout, ref met);

        // A state that could not be read cannot tell what became of a request the file holds no more: said so, its failure said
        // once by the answer. Read, it is what the one owner decides by.
        var asRead = StateOf(layout, ref met, ref state);
        var (read, stateless) = (asRead.Flow, asRead.HoldsNone);

        if (mine is null)
        {
            var kind = read?.Weigh(found);
            return FlowRequestsHeld.AsksNothing(kind)
                    ? new FlowStopLook(FlowStopAsked.Copied(found!, kind!.Value, layout.StopFile, untaken: null), kind)
                : kind == FlowAskedFate.Handed ? new FlowStopLook(HandedHolds(read!.Handed!, mine, Holder(left, owner, layout, ref met)), FlowAskedFate.Handed)
                : found is not null ? new FlowStopLook(FlowStopAsked.Stays(what, layout.StopFile, live, untaken: null, stateless), FlowAskedFate.Stays, AsksNoSession: FlowStopAsked.AsksNoSession(live, stateless))
                : !asRead.Whole ? new FlowStopLook(FlowStopAsked.Untold(what, why: null))
                : read?.Handed is { } handing ? new FlowStopLook(HandedHolds(handing, mine, Holder(left, owner, layout, ref met)), FlowAskedFate.Handed)
                : FlowStopLook.OfNothing;
        }

        var inFile = found is not null && mine.Within(found);
        FlowAskedFate? fate = asRead.Whole || inFile ? FlowStopAsked.Fate(mine, found, read) : null;
        string? still = null;
        var went = fate switch
        {
            FlowAskedFate.Stays => FlowStopAsked.Stays(what, layout.StopFile, live, untaken, stateless),
            FlowAskedFate.Kept => FlowStopAsked.Kept(mine, found!, layout.StopFile, live, stateless),
            FlowAskedFate.Closed or FlowAskedFate.EndedNow or FlowAskedFate.Acted when inFile => FlowStopAsked.Copied(found!, fate.Value, layout.StopFile, untaken),
            FlowAskedFate.Closed => FlowStopAsked.Closed(mine),
            FlowAskedFate.EndedNow => FlowStopAsked.TakenBackNow(mine.What),
            FlowAskedFate.Handed => HandedHolds(read!.Handed!, mine, Holder(left, owner, layout, ref met)),
            null => FlowStopAsked.Untold(what, why: null),
            _ => FlowStopAsked.Taken(what, live),
        };

        if (inFile && fate is { } copied && FlowRequestsHeld.AsksNothing(copied))
        {
            still = FlowStopAsked.StillHeld(copied, layout.StopFile, untaken);
        }

        // What else stop.json holds, said after where the command's own request went: one asked since, which stays asked, or
        // another asker's copy that asks nothing - each decided by the one owner (FlowStopAsked.Since, FlowStopAsked.OthersCopy)
        // and kept apart too, for an answer whose own words say where the command's request went.
        var others = FlowStopAsked.OthersCopy(mine, found, read);
        var since = FlowStopAsked.Since(mine, found, read);
        var besides = since is not null ? FlowStopAsked.AskedSince(since, layout.StopFile, live, stateless)
            : others is { } copy ? FlowStopAsked.Copied(found!, copy, layout.StopFile, untaken)
            : null;

        // Why the file could not be taken is said with what stays asked there, or the copy it still holds - the command's own
        // request's, or another's - and by no other of these words.
        return new FlowStopLook(
            besides is null ? went : $"{went}; {besides}",
            fate,
            still,
            besides,
            fate == FlowAskedFate.Stays || still is not null || others is not null ? untaken : null,
            (fate is FlowAskedFate.Stays or FlowAskedFate.Kept || since is not null) && FlowStopAsked.AsksNoSession(live, stateless));
    }

    /// <summary>
    /// The run's engine as a look at a request needs it: its live owner, or none, and whether it lives - gone where the command
    /// saw it leave, looked at once where it did not, and not to be told where it is the asker's own session's, ending.
    /// </summary>
    /// <param name="left">What the caller knows of it (<see cref="StopAskedHolds"/>).</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="met">What was met so far, and the place the look met after it, where it met one.</param>
    private (RunOwner? Owner, bool? Live) Looked(bool? left, OrchestratorLayout layout, ref PlaceMet? met)
    {
        if (left is not false)
        {
            return (null, left is true ? false : null);
        }

        var (owner, told) = OwnerLooked(layout, ref met);
        return (owner, told ? owner is not null : null);
    }

    /// <summary>
    /// The run's live owner a look at a request handed on reads to say who holds it: the one looked at already, or - where the
    /// command saw the engine leave, and looked at none - looked at now.
    /// </summary>
    private RunOwner? Holder(bool? left, RunOwner? owner, OrchestratorLayout layout, ref PlaceMet? met)
        => left is true ? OwnerLooked(layout, ref met).Owner : owner;

    /// <summary>
    /// The run's facts for a look at a request, read once - or as the command read it, handed in (<paramref name="state"/>) -
    /// for an answer that must not fail for it: a place the read meets kept with what was met before it
    /// (<paramref name="met"/>), and the state then said read by the answer, which reads it no second time; a failure no place
    /// made kept for the answer to say once (<see cref="StateRead"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="met">What was met so far, and the place the read met after it, where it met one.</param>
    /// <param name="state">The run's state as read, which this reads where it is null.</param>
    private StateRead StateOf(OrchestratorLayout layout, ref PlaceMet? met, ref StateRead? state) => state ??= ReadState(layout, ref met);

    /// <summary>One read of the run's facts for an answer that must not fail for it, as what it came to (<see cref="StateRead.Of"/>).</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="met">What was met so far, and the place the read met after it, where it met one.</param>
    private StateRead ReadState(OrchestratorLayout layout, ref PlaceMet? met)
    {
        PlaceMet? stateMet = null;
        var flow = SafeRead(() => _store.ReadFlowState(layout), ref stateMet, out var unread);
        met = PlaceMet.With(met, stateMet?.Met);
        return StateRead.Of(flow, unread, stateMet);
    }

    /// <summary>
    /// The run's owner, looked at once for what an answer says of a request: the live one, or none; and whether it could be
    /// told - a failure no place made leaves it untold, a place the walk could not see past kept with what was met before it
    /// (<paramref name="met"/>), neither raised past the answer.
    /// </summary>
    private (RunOwner? Owner, bool Told) OwnerLooked(OrchestratorLayout layout, ref PlaceMet? met)
    {
        try
        {
            return (_owner.Live(layout), true);
        }
        catch (Exception failed) when (KnownCauses.Unplaced(failed))
        {
            return (null, false);
        }
        catch (Exception untold) when (KnownCauses.Meaning(untold) is { Defect: false, Untold: not null })
        {
            met = PlaceMet.With(met, untold);
            return (null, false);
        }
    }

    /// <summary>
    /// What a request handed on in the run's state (<see cref="FlowState.Handed"/>) holds, said to the command that asked
    /// <paramref name="mine"/> within it - its fate decided handed on by the one owner (<see cref="FlowStopAsked.Fate"/>) - or
    /// to one that looks at whatever was asked: held by the session that holds the run now - its owner the one it was handed
    /// to (<paramref name="owner"/>) - whose engine takes it up as its start begins, or stands on it already
    /// (<see cref="FlowHanded.StoodOn"/>), or left by a session that ended, for the next; read, never guessed.
    /// </summary>
    /// <param name="handed">The request handed on.</param>
    /// <param name="mine">The request the command asked; null where it looks at whatever was asked.</param>
    /// <param name="owner">The run's live owner as looked at; null where none is, or it could not be told.</param>
    private string HandedHolds(FlowHanded handed, FlowStopFile? mine, RunOwner? owner)
    {
        var what = FlowStopAsked.JoinedAs(handed.Asked, mine);
        var holder = _owner.Named(handed.To);
        var holds = owner is { } live && ProcessOwner.Same(live, handed.To);

        return holds ? FlowStopAsked.Held(what, holder, handed.Polled == true, handed.StoodOn is not null) : FlowStopAsked.Left(what, holder, handed.Polled == true);
    }

    /// <summary>
    /// What a pause or a stop whose engine left found of its request in one look inside the repository's one section
    /// (<see cref="EngineLeft"/>): its take-back of the request it asked (<see cref="OrchestrationStore.TakeBackStopFile"/>),
    /// the run's state, and the run's live owner - each read for an answer that must not fail for it
    /// (<see cref="SafeRead{T}(Func{T}, ref PlaceMet)"/>, <see cref="OwnerLooked"/>), with what kept it unread.
    /// </summary>
    /// <param name="Found">What the take-back found; null where nothing was asked there, or it could not be made or taken out.</param>
    /// <param name="Taking">A place the take-back met; null where none.</param>
    /// <param name="Untakable">The words of a failure to read <c>stop.json</c>, no place's, that kept the take-back from being made; null where none did.</param>
    /// <param name="Unremoved">Why <c>stop.json</c>, read, could not lose what the take-back takes out (<see cref="FlowStopFound.Unremoved"/>); null where it lost it.</param>
    /// <param name="StateFailed">The words of a failure of the run's state, no place's, that kept the take-back from being made - its read, or a done run's close (<see cref="FlowStateFailedException"/>); null where none did.</param>
    /// <param name="State">The run's state as the look read it, after the take-back.</param>
    /// <param name="Reading">A place the state's read met; null where none.</param>
    /// <param name="Owner">The run's live owner; null where none is, or it could not be told.</param>
    /// <param name="OwnerTold">Whether whether one is could be told.</param>
    /// <param name="Owning">A place the owner's look met; null where none.</param>
    private sealed record LeftLook(FlowStopFound? Found, PlaceMet? Taking, string? Untakable, string? Unremoved, string? StateFailed, StateRead State, PlaceMet? Reading, RunOwner? Owner, bool OwnerTold, PlaceMet? Owning)
    {
        /// <summary>
        /// The look, made inside the section by its caller: the take-back first - the asker's own request, or whatever
        /// stop.json holds that asks nothing of any engine any more, by the state it reads in the run's own section
        /// (<see cref="OrchestrationStore.TakeBackStopFile"/>) - then the state as the take-back left it, then the owner.
        /// </summary>
        public static LeftLook Of(OrchestratorLayout layout, FlowStopFile mine, OrchestrationStore store, FlowService service)
        {
            PlaceMet? taking = null;
            string? stateFailed = null;
            var found = SafeRead(
                () =>
                {
                    try
                    {
                        return store.TakeBackStopFile(layout, mine);
                    }
                    catch (HarnessException failed) when (KnownCauses.Answerable(failed) && failed.InnerException is FlowStateFailedException)
                    {
                        // The run's state failed the take-back, which took nothing: said as the state's, never as stop.json's.
                        stateFailed = failed.Message;
                        return null;
                    }
                },
                ref taking,
                out var untakable);
            PlaceMet? reading = null;
            var state = service.ReadState(layout, ref reading);
            PlaceMet? owning = null;
            var (owner, told) = service.OwnerLooked(layout, ref owning);
            return new LeftLook(found is { Unremoved: null } ? found : null, taking, untakable, found?.Unremoved, stateFailed, state, reading, owner, told, owning);
        }
    }

    /// <summary>
    /// A command's end over a run as the one refusal end reads it (<c>Ended</c>): its outcome, and whether it is a refusal in
    /// the words of the run's own records - its definition, its state, its updates, its questions, what is asked of its engine
    /// in <c>stop.json</c> or handed to it in its inbox - which over a run deleted, or made again by its name, since the
    /// command read it is said as why the run no longer stands, never in words read of a run that is gone or another's.
    /// Whether it is, is decided where the refusal is made, by the makers here alone (<see cref="OfItsRecords"/>, <see cref="RefusedByItsRecords"/>,
    /// <see cref="Met"/>, <see cref="Claimed"/>); every other end - an answer, a write's failure, an owner's, any other refusal
    /// of a claim - is a plain outcome, and keeps its code and words over a run gone.
    /// </summary>
    /// <param name="Outcome">The command's end.</param>
    /// <param name="OfTheRecords">Whether it is a refusal in the words of the run's own records.</param>
    private readonly record struct RunEnd(CommandOutcome Outcome, bool OfTheRecords)
    {
        /// <summary>Any end but a refusal in the run's records' words: kept as it is whether the run stands or not.</summary>
        /// <param name="outcome">The command's end.</param>
        public static implicit operator RunEnd(CommandOutcome outcome) => new(outcome, OfTheRecords: false);

        /// <summary>A refusal worded from the run's own records, as <paramref name="refused"/> says it.</summary>
        /// <param name="refused">The refusal.</param>
        public static RunEnd OfItsRecords(CommandOutcome refused) => new(refused, OfTheRecords: true);

        /// <summary>A refusal worded from the run's own records, in <paramref name="message"/>.</summary>
        /// <param name="message">What the records say that refuses the command.</param>
        public static RunEnd RefusedByItsRecords(string message) => OfItsRecords(CommandOutcome.Refused(message));

        /// <summary>
        /// A refusal met in a store's work on the run's records alone - reading them and writing what the command hands or
        /// asks, never an owner's look, which its callers make apart (<c>EngineOf</c>, the amendment's) - as
        /// <paramref name="refused"/> words it: of the records where a record refused it - did not read, could not be read,
        /// would not take what was handed - and a write's where the file system failed a write, the failure itself or the
        /// cause the store kept of it (<see cref="KnownCauses.FileFailure"/>), which keeps its code and words. Which of its
        /// steps the store met it at, only what it raised says: the store keeps a write's failure as its cause, and a read's
        /// refusal is its own.
        /// </summary>
        /// <param name="refused">The refusal, in the command's words.</param>
        /// <param name="met">What the store raised, in its work on the run's records.</param>
        public static RunEnd Met(HarnessException refused, Exception met)
            => new(new CommandOutcome(refused.ExitCode, refused.Message), OfTheRecords: !Written(met));

        /// <summary>
        /// A claim's refusal (<see cref="FlowRunOwner.Claim"/>) as its maker marked it: of the records where it is in their
        /// words - the run's state that does not read (<see cref="FlowStateFailedException"/>), what <c>stop.json</c> asks that
        /// could not be taken (<see cref="FlowStopNotTakenException"/>) - read by <see cref="Met"/> as every refusal met in
        /// the store's work on them is, so a write's failure among them keeps its code and words; every other refusal of a
        /// claim - a live owner, an owner that does not read, a write the claim could not make - plain.
        /// </summary>
        /// <param name="refused">The claim's refusal.</param>
        public static RunEnd Claimed(HarnessException refused)
            => refused.InnerException is FlowStateFailedException or FlowStopNotTakenException && refused.InnerException.InnerException is { } met
                ? Met(refused, met)
                : new CommandOutcome(refused.ExitCode, refused.Message);

        /// <summary>Whether <paramref name="met"/> is a write's failure the file system made: itself, or the cause the store kept of it.</summary>
        /// <param name="met">What the store raised.</param>
        private static bool Written(Exception met)
            => KnownCauses.FileFailure(met) || met.InnerException is { } cause && KnownCauses.FileFailure(cause);
    }

    /// <summary>
    /// The run's facts as a command read them for its answer, handed on to the answer's document (<see cref="ResultOf"/>) so
    /// the state is read once and a failure no place made reading it said once - after the answer's words, never matched by
    /// them. One of three, told apart by what the read came to: read whole (<see cref="Whole"/>) - the state, or that the run
    /// holds none (<see cref="HoldsNone"/>), the one place that is decided; unread, with the failure's words for the document
    /// to say (<see cref="Unread"/>); or unread and said already (<see cref="Said"/>).
    /// </summary>
    private sealed record StateRead
    {
        private StateRead(bool whole, FlowState? flow, string? unread) => (Whole, Flow, Unread) = (whole, flow, unread);

        /// <summary>A state the command could not read, whose failure its own words say - or a place it met, which it keeps: nothing for the document to read or say again.</summary>
        public static StateRead Said { get; } = new(whole: false, flow: null, unread: null);

        /// <summary>Whether the state was read whole: what it says is known, and so is that the run holds none.</summary>
        public bool Whole { get; }

        /// <summary>The run's facts; null where the run holds no state, or it could not be read.</summary>
        public FlowState? Flow { get; }

        /// <summary>The words of the failure no place made that kept it unread, for the document to say; null where none did, or the command says them.</summary>
        public string? Unread { get; }

        /// <summary>Whether the run holds no state: read whole, and not there - never one that could not be read, nor one past a place met on the way to it.</summary>
        public bool HoldsNone => Whole && Flow is null;

        /// <summary>A state read whole.</summary>
        /// <param name="flow">The state; null where the run holds none.</param>
        public static StateRead Read(FlowState? flow) => new(whole: true, flow, unread: null);

        /// <summary>What one read made for an answer that must not fail for it came to (<see cref="SafeRead{T}(Func{T}, ref PlaceMet, out string)"/>).</summary>
        /// <param name="flow">The state read; null where it is not there, or did not read.</param>
        /// <param name="unread">The words of the failure no place made that kept it unread; null where none did.</param>
        /// <param name="met">The place the read met, which the answer keeps; null where none.</param>
        public static StateRead Of(FlowState? flow, string? unread, PlaceMet? met)
            => unread is not null ? new(whole: false, flow: null, unread) : met is not null ? Said : Read(flow);
    }

    /// <summary>A moment as the run's records hold it: to the whole second.</summary>
    private static DateTimeOffset Whole(DateTimeOffset moment) => moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerSecond));
}

/// <summary>Every question of a run as text, the open ones first: what it asked, and what became of it.</summary>
public static class QuestionsText
{
    /// <summary>The lines of <paramref name="questions"/>, open first.</summary>
    /// <param name="questions">The run's questions.</param>
    /// <param name="layout">The run's layout, which their plans' files are named in.</param>
    public static IEnumerable<string> Of(FlowQuestionsFile questions, OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(questions);

        foreach (var question in questions.Questions.OrderBy(entry => entry.State != "open").ThenBy(entry => entry.Id, StringComparer.Ordinal))
        {
            // What was said of the person's last idea stands before the question it left asked again.
            var said = question.IdeasSaid.ToList();

            if (said.Count > 0)
            {
                yield return $"question {question.Id}: {said[0]}";
            }

            yield return $"question {question.Id} ({question.Kind}, {question.State}){(said.Count > 0 && question.AskedAgain ? ", asked again" : string.Empty)}: {question.ProblemShown?.Happened ?? question.Kind}";

            foreach (var line in question.State == "open" ? (question.Questions ?? []).SelectMany(each => each.Said()) : [])
            {
                yield return $"  {line}";
            }

            if (question.Recommendation is { } recommended)
            {
                yield return $"  {recommended.Said(by: true)}";
            }

            foreach (var option in question.Options)
            {
                yield return $"  {option.Said()}";
            }

            foreach (var before in said.Skip(1))
            {
                yield return $"  before that, {before}";
            }

            foreach (var answer in question.Answers)
            {
                yield return $"  {AnswerOf(answer)}";
            }

            if (FlowReports.PlanOf(question, layout) is { } plan)
            {
                yield return $"  fix plan: {plan}";
            }
        }
    }

    /// <summary>
    /// One answer a question was given, as every document says it: the answer as the person saw it and who gave it, with its
    /// text; where their own idea became it, their words, the answer and why; and where a workaround was chosen, what it leaves
    /// unsolved by itself: whether the run built the solution since is said where what is left for a person is.
    /// </summary>
    /// <param name="answer">The answer.</param>
    public static string AnswerOf(FlowAnswerRecord answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        var text = answer.Text is { } given ? $"\"{given}\"" : null;
        var said = answer.Idea is { } idea
            ? $"answered by {Who(answer.By)} in their own words, \"{idea}\", which became '{answer.Answer}'{(text is null ? string.Empty : $" with {text}")}{(answer.Because is { } why ? $": {why}" : string.Empty)}"
            : $"answered '{answer.Shown}' by {Who(answer.By)}{(text is null ? string.Empty : $": {text}")}";

        return answer.Leaves is { } leaves ? $"{said}; a workaround, not a solution, which by itself leaves unsolved: {leaves}" : said;
    }

    /// <summary>Who gave an answer, in words: a person and how, the configuration and where, the input it came from.</summary>
    /// <param name="by">Who gave it, as the answer records it; null where it records nobody.</param>
    public static string Who(FlowAnswerBy? by)
        => by switch
        {
            null => "someone unknown",
            { Who: "person", Through: { } through } => $"a person, through {through}",
            { Who: "person" } => "a person",
            { Who: "configuration", Where: { } where } => $"the configuration, {where}",
            { Who: "configuration" } => "the configuration",
            { Who: "input", Input: { } input } => $"the input '{input}'",
            { Who: FlowQuestions.ByTheRun } => "the run itself",
            _ => by.Who,
        };
}
