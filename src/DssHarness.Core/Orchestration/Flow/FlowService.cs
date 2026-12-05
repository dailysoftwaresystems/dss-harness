using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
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
    /// <param name="answer">The answer, spelled as the question's options spell it.</param>
    /// <param name="question">The question's id; null for the one the run has open.</param>
    /// <param name="text">The text the answer is given with, where it takes one.</param>
    /// <param name="textFile">A file holding that text, in the place of <paramref name="text"/>.</param>
    /// <param name="again">Whether it changes the last answer a person gave: a plan update, within its window and once.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="interrupts">The session's interrupts, as a terminal or a front end counts them.</param>
    /// <param name="cancellationToken">A hard stop of the session: the run ends stopped, in order.</param>
    Task<CommandOutcome> AnswerAsync(string startDirectory, string run, string answer, string? question, string? text, string? textFile, bool again, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default);

    /// <summary>Amends the request a run was started with: handed to the engine where one is running it (<c>inbox.json</c>), else recorded as a plan update <c>queued</c>, taken first when the run is next gone on with. Starts nothing.</summary>
    /// <param name="startDirectory">The directory the command acts on, and where <paramref name="textFile"/> is read from.</param>
    /// <param name="run">The run.</param>
    /// <param name="text">The amendment, in the person's words: it adds to the request, corrects it or narrows it.</param>
    /// <param name="textFile">A file holding the amendment, in the place of <paramref name="text"/>.</param>
    /// <param name="json">Whether to answer with the run's document.</param>
    /// <param name="cancellationToken">A hard stop of the command.</param>
    Task<CommandOutcome> AmendAsync(string startDirectory, string run, string? text, string? textFile, bool json, CancellationToken cancellationToken = default);

    /// <summary>The safe pause, asked of the engine running the run: waits until the pause is complete, names each handoff and each machine step still in progress.</summary>
    Task<CommandOutcome> PauseAsync(string startDirectory, string run, bool all, bool json, CancellationToken cancellationToken = default);

    /// <summary>The hard stop: asks the engine to stop where it stands and waits for it; <paramref name="now"/> ends its process without asking, on this machine only.</summary>
    Task<CommandOutcome> StopAsync(string startDirectory, string run, bool now, bool json, CancellationToken cancellationToken = default);

    /// <summary>Every question the run raised and what became of it, the open ones first, from <c>questions.json</c>.</summary>
    Task<CommandOutcome> QuestionsAsync(string startDirectory, string run, bool json, CancellationToken cancellationToken = default);

    /// <summary>
    /// The tool's own question about a run - what is happening now, what is done, what is left, what it waits for, and
    /// when it may finish - answered with the engine's facts and, where the workflow names a reporter, its words. Reads
    /// only: nothing of the run is written or locked but the command's own record under the run's <c>asks/</c>, and its
    /// cost is the person's, never the run's. Where no model words the facts, they are still the answer, and the command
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
    /// <param name="question">The person's question, in their words; null never reaches here, for that is the status command's own call.</param>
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
/// <param name="children">Ends what a killed engine's steps left running, first in every command over a run.</param>
/// <param name="pathBudget">Reckons the run's deepest paths against this machine's limit at its start.</param>
/// <param name="output">Says what the engine's poller met and what it did about it.</param>
/// <param name="gitClient">Reads the checkout a run starts from, by the probe its orient step reads.</param>
/// <param name="agents">Makes and deletes agents: the engine's own read-only agents among them.</param>
/// <param name="agentRunner">Works the run's advisor, whatever the client is.</param>
/// <param name="keyStore">The slot the advisor's model reads its key from.</param>
/// <param name="isolation">Decides the operating system's isolation the advisor's and the reporter's agents run under.</param>
/// <param name="clock">When the run's records are written, and how every wait of these commands is timed.</param>
/// <param name="timings">How often the commands look; <see cref="FlowTimings.Default"/> where not given.</param>
/// <param name="updates">Finds the Claude Code the advisor's and the reporter's orders start, never changing it; null where nothing starts one.</param>
/// <param name="reached">Told the run the command reached, as soon as its record is there for it; null where nothing reads it.</param>
public sealed class FlowService(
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
    IAgentService agents,
    Agents.IAgentRunner agentRunner,
    Secrets.AgentKeyStore keyStore,
    Agents.Isolation.IAgentIsolation isolation,
    TimeProvider? clock = null,
    FlowTimings? timings = null,
    Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null,
    FlowRunReached? reached = null) : IFlowService
{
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
        catch (HarnessException ex)
        {
            // A configuration or a request the check refuses refuses the start; a check that could not run - a remote
            // use's fetch with gh missing (14), the forge not reached with nothing standing in (21, or 20 where gh said no
            // connection was made), an answer of the forge's that does not read (20), or the workflow cache that could not
            // be worked on (21) - keeps its own code, its line naming the workflow cache.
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
        int files;

        try
        {
            resolved = FlowInputs.Resolve(workflow, given);
            checkout = await FlowCheckout.ReadAsync(_gitClient, context.Layout.MainCheckoutRoot, workflow, cancellationToken).ConfigureAwait(false);
            files = _pathBudget.Bounds(context.Config.Worktrees.PathLimit) && checkout.Head is { } head
                ? await WorktreeRoom.ForFilesAsync(_gitClient, context.Layout.MainCheckoutRoot, head, cancellationToken).ConfigureAwait(false)
                : 0;
        }
        catch (HarnessException ex)
        {
            return new CommandOutcome(ex.ExitCode, ex.Message);
        }

        // Inside the repository's one section: the test for another unfinished run, the name, the path budget its
        // worktrees would need, the record, the first status and the owner. Two starts cannot both pass the test, and
        // two cannot take one name.
        OrchestratorLayout layout;
        FlowRunContext runContext;
        IReadOnlyDictionary<string, IReadOnlyList<string>>? named = null;

        // Every agent of the run reads a file input's copy, so each is decided as an agent's read of it is: on the ground
        // the one builder of an agent's ground builds for it, under this configuration and this machine's places no agent
        // reaches.
        var launch = new ReasonLaunch(_fileSystem, _platform, keyStore, updates, isolation);
        var inputGround = Agents.Policy.AgentStepGround.OfFileInputs(
            context.Config,
            context.Layout.MainCheckoutRoot,
            launch.ClaudeDirectories(context.Config, context.Layout),
            launch.CredentialPlaces(context.Config));

        try
        {
            (layout, runContext) = await _sessions.CreateAsync(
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
                    var (refused, lists) = Start(checkout, workflow, FlowInputs.AsRead(workflow, resolved, OrchestratorLayout.Of(context.Layout, name), copies: true), name);
                    named = lists;
                    return refused ?? FlowRunPaths.RefusalAtStart(_pathBudget, context, name, workflow, _platform.PlatformKey, files);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex)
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

        // A base that cannot be told held the checkout's branch to nothing: the start says so, never silently. The remote
        // workflows the check resolved are kept with the run's frozen definition as the session begins - every file as
        // the check read and hashed it - and read from there as the run goes on, so no pruning of the user's cache takes
        // a file from a run that started; one that cannot be kept refuses the session, the owner let go.
        return await SessionAsync(
            context,
            layout,
            RunCommand,
            checkout.BaseUnknown(FlowTemplate.PullRequestBase(workflow, FlowInputs.AsRead(workflow, resolved, layout, runContext.InputCopies), layout.Name, out _)),
            () =>
            {
                WorkflowCache.OfRun(_fileSystem, layout).Keep(check.Remotes);
                return (workflow, runContext, null);
            },
            answered: null,
            interrupts,
            json,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> ResumeAsync(string startDirectory, string run, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default)
    {
        var (refused, context, layout) = await LoadAsync(startDirectory, run, ResumeCommand, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        var (entry, changed) = await EntryAsync(context.Layout.RepositoryRoot, layout, ResumeCommand, cancellationToken).ConfigureAwait(false);

        if (changed is not null)
        {
            return Ended(layout, ResumeCommand, changed, ResultOf(layout, changed), json);
        }

        string? reclaimed;

        try
        {
            reclaimed = await _sessions.ClaimAsync(context.Layout, layout, EveryRun(context, ResumeCommand), ResumeCommand, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex)
        {
            var outcome = new CommandOutcome(ex.ExitCode, ex.Message);
            return Ended(layout, ResumeCommand, outcome, ResultOf(layout, outcome), json);
        }

        return await SessionAsync(context, layout, ResumeCommand, reclaimed, () => Resumed(layout, entry!), answered: null, interrupts, json, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> AnswerAsync(
        string startDirectory,
        string run,
        string answer,
        string? question,
        string? text,
        string? textFile,
        bool again,
        bool json,
        FlowInterrupts? interrupts = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);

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

        var (refused, context, layout) = await LoadAsync(startDirectory, run, AnswerCommand, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        var questions = _store.ReadFlowQuestions(layout) ?? new FlowQuestionsFile(1, run, _clock.GetUtcNow(), []);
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
                return Refuse(layout, AnswerCommand, FlowAnswerRules.NoSetToChange(run), json);
            }

            // The answer is checked against the set's answers before anything of the run is touched, by the one rule
            // the engine holds it to: usage errors, never a run's refusals - and one that is the answer and the text
            // the set already has is one of them.
            if (FlowAnswerRules.Problem(set.Id, set.Options, answer, text, (set.Answers[^1].Answer, set.Answers[^1].Text)) is { } notAChange)
            {
                return CommandOutcome.Usage(notAChange);
            }

            var changes = FlowAnswerRules.TextOf(text);

            // A set is changed one time - the run's updates the authority, by the one rule the engine holds it to - and
            // the command says so as it says every other refusal of the run's own.
            if (FlowAnswerRules.ChangedAlready(run, set.Id, set.Answers.FirstOrDefault(answer => answer.ReplacedAt is not null)?.ReplacedAt, _store.ReadFlowUpdates(layout)?.Updates ?? []) is { } once)
            {
                return Refuse(layout, AnswerCommand, once, json);
            }

            // The definition the run began with says whether it takes a changed answer at all; where it does not, the
            // refusal is the command's, and nothing is started for it.
            var frozen = _store.ReadDefinition(layout)
                ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.DefinitionFile}' is not there, so run '{layout.Name}' holds no definition to go on with");

            if (frozen.Amend is not { ChangedAnswerMinutes: not null })
            {
                return Refuse(layout, AnswerCommand, $"orchestrator '{frozen.Name}' takes no changed answer: its amend names no changedAnswerMinutes", json);
            }

            // Where an engine is running the run, the change is handed to it and the command returns: the engine takes
            // it at its poll, within the set's window as from the moment stamped here.
            if (_owner.Live(layout) is not null)
            {
                return HandChangeOver(layout, run, set, answer, changes, json);
            }

            // The session is held to the definition it began with, as a resume is, and begins with the change: the
            // engine holds the set to its window and to once, and the change goes by the gates every update passes.
            var (entryOfChange, changedDefinition) = await EntryAsync(context.Layout.RepositoryRoot, layout, AnswerCommand, cancellationToken).ConfigureAwait(false);

            if (changedDefinition is not null)
            {
                return Ended(layout, AnswerCommand, changedDefinition, ResultOf(layout, changedDefinition), json);
            }

            string? reclaimedChange;

            try
            {
                reclaimedChange = await _sessions.ClaimAsync(context.Layout, layout, EveryRun(context, AnswerCommand), AnswerCommand, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex)
            {
                var outcome = new CommandOutcome(ex.ExitCode, ex.Message);
                return Ended(layout, AnswerCommand, outcome, ResultOf(layout, outcome), json);
            }

            return await SessionAsync(
                context,
                layout,
                AnswerCommand,
                reclaimedChange,
                () => Resumed(layout, entryOfChange!),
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
                return Refuse(layout, AnswerCommand, $"run '{run}' holds no question '{named}'", json);
            }

            if (entry.State != "open")
            {
                return Refuse(layout, AnswerCommand, $"question '{named}' of run '{run}' is {entry.State}{(open.Count > 0 ? $"; what is open now: {string.Join(", ", open.Select(one => one.Id))}" : string.Empty)}", json);
            }

            asked = entry;
        }
        else if (open.Count == 0)
        {
            return Refuse(layout, AnswerCommand, $"run '{run}' holds no open question", json);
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
        var engineRuns = _owner.Live(layout) is not null;

        // A question is answered recommended, by the one rule the engine holds a person's answer to: with no engine
        // running the run no advisor seeks a recommendation, so an answer to a question still owing one is refused
        // before anything of the run is touched - abort taken - naming its next step, the resume, which seeks it first.
        // A running engine weighs an answer handed to it by the same rule from its own state, an advice of its own under
        // way or not.
        if (!engineRuns
            && FlowAnswerRules.Unrecommended(run, asked.Id, answer, FlowAnswerRules.NextStepOf(asked, FlowEngineState.NoEngine)) is { } owed)
        {
            return Refuse(layout, AnswerCommand, owed, json);
        }

        // Where an engine is running the run, the answer is handed to it and the command returns: it lands in the
        // inbox under an id of its own, the engine takes it at its poll, and no second engine is started. An engine
        // whose session ends before it took it leaves it there, and the next session of the run takes it - this
        // command waits out that taking, and where the owner went with its session, so that no session is left to
        // read the inbox, this command is that next session itself, and its answer is the entry it handed over.
        string? handedUnder = null;

        if (engineRuns)
        {
            handedUnder = FlowInboxAnswer.NewId();
            _store.AddToInbox(layout, new FlowInboxAnswer(handedUnder, asked.Id, answer, _clock.GetUtcNow(), takes));
        }

        // A refusal before the session begins that no session of the run can take up - the definition changed, another
        // run unfinished, a state no session can take up - leaves an answer handed over where it is: in the inbox, for
        // the next session of the run to take - said, and the inbox named.
        CommandOutcome NotBegun(CommandOutcome outcome)
        {
            if (handedUnder is null)
            {
                return Ended(layout, AnswerCommand, outcome, ResultOf(layout, outcome), json);
            }

            var left = outcome with
            {
                Details =
                [
                    .. outcome.Details ?? [],
                    StaysHandedOver(layout, answer, asked.Id),
                    $"inbox: {layout.InboxFile}",
                ],
            };

            return Ended(layout, AnswerCommand, left, ResultOf(layout, left) with { Records = [new FlowRecordPath("inbox", layout.InboxFile)] }, json);
        }

        // The session is held to the definition it began with, as a resume is.
        WorkflowDefinition? declared;
        string? reclaimed;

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
                (declared, var changed) = await EntryAsync(context.Layout.RepositoryRoot, layout, AnswerCommand, cancellationToken).ConfigureAwait(false);

                if (changed is not null)
                {
                    return NotBegun(changed);
                }

                reclaimed = await _sessions.ClaimAsync(context.Layout, layout, EveryRun(context, AnswerCommand), AnswerCommand, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (HarnessException ex)
            {
                // A claim refused with the answer handed over is not the answer's refusal where a session claimed the
                // run first: that session takes the inbox as it begins. The owner is looked at before the entry is
                // weighed, for a session writes what it made of the entry before it lets the run go: weighed, the
                // command answers what the run made of it; not, with another session's live owner holding the run, it
                // waits on the same entry as one handed to that owner. An owner that is this process is no other
                // session, and nothing would ever take the entry while the command waited on itself.
                if (handedUnder is not null)
                {
                    var live = _owner.Live(layout) is not null && !_owner.Holds(layout);

                    if (AnswerOfWeighed(Weigh(layout, handedUnder), layout, run, answer, asked.Id, [], json) is { } settled)
                    {
                        return settled;
                    }

                    if (live)
                    {
                        continue;
                    }
                }

                return NotBegun(new CommandOutcome(ex.ExitCode, ex.Message));
            }
        }

        // The command holds the run now, and no session but its own weighs its entry from here on. One a session weighed
        // between the engine's going and this claim - taking the inbox as it began - is settled by what the records hold
        // under its id, answered as the hand-over answers it, and emptied from the inbox as settled: no session is driven
        // over an answer the run has already taken, or refused.
        if (handedUnder is not null && Weigh(layout, handedUnder) is { } weighed && weighed is not (null, null))
        {
            try
            {
                List<string> said = reclaimed is null ? [] : [reclaimed];
                var settled = new Offered { [handedUnder] = Task.FromResult(new FlowWeighed(FlowHandedOver.RecordedAlready)) };
                _ = SayUnemptied(layout, settled, Empty(layout, settled), said);

                return AnswerOfWeighed(weighed, layout, run, answer, asked.Id, said, json)!;
            }
            finally
            {
                _owner.Release(layout);
            }
        }

        // The session begins with the answer: the question it names, answered by a person through this command - under
        // the inbox entry it was handed over under, where it was, so the run weighs that entry once - and everything
        // that can run after it.
        return await SessionAsync(context, layout, AnswerCommand, reclaimed, () => Resumed(layout, declared!), (asked.Id, answer, takes, handedUnder), interrupts, json, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits on an answer handed to the engine running the run, under the inbox entry it was written under - on the
    /// service's clock, for as long as the engine lives, told every five minutes - until the run's questions say what
    /// became of that entry, or the engine's owner is gone: the engine it was handed to, or a session that claimed the run
    /// since, which takes the inbox as it begins - the entry is never handed over twice. An engine writes what it made of an entry before it
    /// lets its owner go, so where the owner is seen gone the entry is weighed once more, and that weighing answers: a
    /// read made before the look at the owner may have missed what the engine wrote as it left. Weighed, the command
    /// answers what the run made of it (<see cref="AnswerOfWeighed"/>); not, with the engine still running, it answers
    /// that the engine takes it at its poll. Every answer names the inbox, a cancelled wait's among them, for the entry
    /// stands.
    /// </summary>
    /// <returns>The command's answer where it ends here; null where the owner is gone and the entry not weighed, which the command's own session takes.</returns>
    private async Task<CommandOutcome?> WaitOnHandedAsync(OrchestratorLayout layout, string run, FlowQuestionEntry asked, string answer, string entry, bool json, CancellationToken cancellationToken)
    {
        var records = new[] { new FlowRecordPath("inbox", layout.InboxFile) };
        (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) Weighed() => Weigh(layout, entry);

        // Waited for while the entry is unweighed and the engine it was handed to lives, for as long as that is: an engine
        // reads its inbox at every poll, and one busy past it is waited for, never answered for.
        var waited = await Waits.WhileHeldAsync(
            _ => Task.FromResult(Weighed() is (null, null) ? _owner.Holder(layout) : null),
            _owner.Liveness(layout),
            new WaitWatch($"the engine running '{run}' to take '{answer}' for question '{asked.Id}'", told => _output.Info(AnswerCommand, told.Line()), Bound: null, _clock),
            cancellationToken).ConfigureAwait(false);
        var weighed = Weighed();

        if (waited.Kind == WaitEndKind.Cancelled)
        {
            var cancelled = CommandOutcome.Failed(
                HarnessExit.Cancelled,
                $"waiting for the engine running '{run}' to take '{answer}' for question '{asked.Id}' was cancelled; the answer stays handed over, and the engine takes it at its poll",
                [$"inbox: {layout.InboxFile}"]);

            return Ended(layout, AnswerCommand, cancelled, ResultOf(layout, cancelled) with { Records = records }, json);
        }

        // The owner seen gone, what became of the entry is read after it: the last poll of the engine's session may have
        // weighed it between this command's read and its look at the owner.
        var gone = weighed is (null, null) && _owner.Live(layout) is null;

        if (gone)
        {
            weighed = Weighed();
        }

        if (AnswerOfWeighed(weighed, layout, run, answer, asked.Id, [], json) is { } settled)
        {
            return settled;
        }

        if (!gone)
        {
            var reads = new CommandOutcome(
                HarnessExit.Success,
                Handed(run, answer, asked.Id),
                [
                    $"the engine reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and takes it while the question is open; where its session ends first, the next session of the run takes it",
                    $"inbox: {layout.InboxFile}",
                ]);

            return Ended(layout, AnswerCommand, reads, ResultOf(layout, reads) with { Records = records }, json);
        }

        return null;
    }

    /// <summary>What the run's questions hold under the inbox entry <paramref name="entry"/>: taken, refused, or neither - and neither where they cannot be read.</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="entry">The inbox entry's id.</param>
    private (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) Weigh(OrchestratorLayout layout, string entry)
        => SafeRead(() => _store.ReadFlowQuestions(layout))?.Weighed(entry) ?? (null, null);

    /// <summary>Holds a changed answer to the engine running the run, under an id of its own, and returns: the engine takes it at its poll, within the set's window as from the moment stamped here.</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="set">The set the answer changes.</param>
    /// <param name="answer">The new answer, spelled as the set's options spell it.</param>
    /// <param name="text">The text given with it, where the answer takes one.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    private CommandOutcome HandChangeOver(OrchestratorLayout layout, string run, FlowQuestionEntry set, string answer, string? text, bool json)
    {
        _store.AddToInbox(layout, new FlowInboxAnswer(FlowInboxAnswer.NewId(), set.Id, answer, _clock.GetUtcNow(), text, Again: true));

        var handed = new CommandOutcome(
            HarnessExit.Success,
            $"handed '{answer}' to change the answer of question '{set.Id}' to the engine running '{run}'",
            [
                $"the engine reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and takes it while the set is still the last a person answered and inside its window; where its session ends first, the next session of the run takes it",
                $"inbox: {layout.InboxFile}",
            ]);

        return Ended(layout, AnswerCommand, handed, ResultOf(layout, handed) with { Records = [new FlowRecordPath("inbox", layout.InboxFile)] }, json);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> AmendAsync(string startDirectory, string run, string? text, string? textFile, bool json, CancellationToken cancellationToken = default)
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

        var (refused, context, layout) = await LoadAsync(startDirectory, run, AmendCommand, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        var definition = _store.ReadDefinition(layout)
            ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.DefinitionFile}' is not there, so run '{layout.Name}' holds no definition to go on with");

        if (definition.Amend is not { Input: not null })
        {
            return Refuse(layout, AmendCommand, $"orchestrator '{definition.Name}' takes no amended request: its amend names no input", json);
        }

        var flow = _store.ReadFlow(layout)
            ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.FlowFile}' is not there, so run '{layout.Name}' holds no state to weigh an amendment against");

        // The gates every change passes, read of the run as it stands; nothing is recorded for one they refuse.
        if (FlowUpdateGates.Refused(definition, flow, _store.ReadFlowUpdates(layout), FlowUpdateCauses.Amendment) is { } gate)
        {
            return Refuse(layout, AmendCommand, gate, json);
        }

        // Where an engine is running the run, the amendment is handed to it and the command returns: it lands in the
        // inbox under an id of its own, the engine weighs it against the same gates at its poll, and no second engine
        // is started. An engine whose session ends before it took it leaves it there, and the next session takes it.
        // Where none is, the amendment is recorded queued, and taken first when the run is next gone on with. Which of
        // the two is decided in the repository's one section, where every session claims the run: an engine that starts
        // meanwhile claims the run either before - and the amendment is handed to it - or after the entry is written,
        // and reads it then; never between, where it would write the run's updates whole over an entry it never read.
        var given = _clock.GetUtcNow();
        var entry = _sessions.AcrossRuns(context!.Layout, () =>
        {
            if (_owner.Live(layout) is not null)
            {
                _store.AddAmendmentToInbox(layout, new FlowInboxAmendment(FlowInboxAmendment.NewId(), text, given, AmendCommand));
                return null;
            }

            return _store.AddUpdate(layout, run, given, id => new FlowUpdateEntry(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, given, Amendment: text, Through: AmendCommand));
        });

        if (entry is null)
        {
            var handed = new CommandOutcome(
                HarnessExit.Success,
                $"handed the amendment to the engine running '{run}'",
                [
                    $"the engine reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and takes it where the run can carry it; where its session ends first, the next session of the run takes it",
                    $"inbox: {layout.InboxFile}",
                ]);

            return Ended(layout, AmendCommand, handed, ResultOf(layout, handed) with { Records = [new FlowRecordPath("inbox", layout.InboxFile)] }, json);
        }

        // No engine runs the run: the amendment is recorded, and taken first when the run is next gone on with - by
        // resume-orchestrator or by an answer. The command starts nothing, and says so.
        var recorded = new CommandOutcome(
            HarnessExit.Success,
            $"the amendment is recorded as update {entry.Id} of run '{run}', and is taken first when the run is next gone on with",
            [
                "this command starts nothing; resume-orchestrator, or an answer, takes it before anything else runs",
                $"updates: {layout.UpdatesFile}",
            ]);

        return Ended(layout, AmendCommand, recorded, ResultOf(layout, recorded) with { Records = [new FlowRecordPath("updates", layout.UpdatesFile)] }, json);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> PauseAsync(string startDirectory, string run, bool all, bool json, CancellationToken cancellationToken = default)
    {
        var (refused, _, layout) = await LoadAsync(startDirectory, run, PauseCommand, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        if (_owner.Live(layout) is null)
        {
            return Refuse(layout, PauseCommand, $"run '{run}' is not being run by an engine: there is nothing to pause", json);
        }

        // A pause asked of the engine from any terminal on the machine: written under the run's own section, read by
        // the engine at its poll, and waited for here until the pause is complete. A pause recorded before this one
        // was asked - the last session's, still in the state a new session has not written yet - is not this one's.
        var asked = Whole(_clock.GetUtcNow());
        _store.WriteStopFile(layout, new FlowStopFile(1, new FlowStopPause(all, _clock.GetUtcNow())));

        while (true)
        {
            var flow = _store.ReadFlow(layout);
            var taken = _fileSystem.KindOf(layout.StopFile) == PathKind.None;

            if (taken && flow?.Pause is { CompletedAt: not null } pause && (pause.At >= asked || flow.Status == nameof(FlowRunStatus.Running)))
            {
                return Paused(layout, flow, json, said: null);
            }

            if (_owner.Live(layout) is null)
            {
                return EngineLeft(layout, PauseCommand, "pause", json);
            }

            try
            {
                await Task.Delay(_timings.WatchEvery, _clock, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var cancelled = CommandOutcome.Failed(
                    HarnessExit.Cancelled,
                    $"waiting for the pause of '{run}' was cancelled; the pause stays asked, and the engine takes it at its poll",
                    [$"stop: {layout.StopFile}"]);

                return Ended(layout, PauseCommand, cancelled, ResultOf(layout, cancelled) with { Records = [new FlowRecordPath("stop", layout.StopFile)] }, json);
            }
        }
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> StopAsync(string startDirectory, string run, bool now, bool json, CancellationToken cancellationToken = default)
    {
        var (refused, _, layout) = await LoadAsync(startDirectory, run, StopCommand, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        if (_owner.Live(layout) is not { } held)
        {
            return Refuse(layout, StopCommand, $"run '{run}' is not being run by an engine: there is nothing to stop", json);
        }

        if (now)
        {
            return await EndNowAsync(layout, held, json, cancellationToken).ConfigureAwait(false);
        }

        _store.WriteStopFile(layout, new FlowStopFile(1, Stop: new FlowStopStop(_clock.GetUtcNow())));

        // Waited for while the engine lives, for as long as it takes to stop where it stands - told every five minutes,
        // naming it - and never refused for how long that is: --now is the person's hard stop, and the command's own
        // cancellation leaves the stop asked.
        var waited = await Waits.WhileHeldAsync(
            _ => Task.FromResult(_owner.Holder(layout)),
            _owner.Liveness(layout),
            new WaitWatch($"run '{run}' to stop", told => _output.Info(StopCommand, told.Line()), Bound: null, _clock),
            cancellationToken).ConfigureAwait(false);

        if (waited.Kind == WaitEndKind.Cancelled)
        {
            var cancelled = CommandOutcome.Failed(
                HarnessExit.Cancelled,
                $"waiting for run '{run}' to stop was cancelled; the stop stays asked, and the engine takes it at its poll",
                [$"{StopCommand} {run} --now ends its process where it stands", $"stop: {layout.StopFile}"]);

            return Ended(layout, StopCommand, cancelled, ResultOf(layout, cancelled) with { Records = [new FlowRecordPath("stop", layout.StopFile)] }, json);
        }

        return EngineLeft(layout, StopCommand, "stop", json);
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> QuestionsAsync(string startDirectory, string run, bool json, CancellationToken cancellationToken = default)
    {
        const string command = "list-orchestrator";
        var (refused, _, layout) = await LoadAsync(startDirectory, run, command, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        if (_store.ReadFlowQuestions(layout) is not { } questions)
        {
            return Refuse(layout, command, $"run '{run}' holds no questions: '{layout.QuestionsFile}' is not there", json);
        }

        return CommandOutcome.Ok(
            $"run '{run}' raised {ReportText.Counted(questions.Questions.Count, "question")}",
            [.. QuestionsText.Of(questions), $"questions: {layout.QuestionsFile}"]);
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

        if (top is < 1)
        {
            return CommandOutcome.Usage($"--top takes how many of the signal lists to name, from 1, not '{top?.ToString(System.Globalization.CultureInfo.InvariantCulture)}'");
        }

        // The command only reads: the report is built from the records as they stand, and nothing is written - not
        // even the report the session's end writes, which this answers as the same builder would.
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, run);

        if (_store.ReadOrchestrator(layout) is null)
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        // The run's state is read with what its engine is doing, by the one path every reader of the two takes.
        if (OrchestratorService.EngineOf(_store, _owner, layout) is not { } read)
        {
            return CommandOutcome.Refused($"run '{run}' holds no '{layout.FlowFile}' to report on");
        }

        var (flow, engine) = read;

        // A row asked of an instance the run does not hold is refused, named: an empty table would say the run ran none.
        var wanted = steps is { Count: > 0 } named ? named.ToHashSet(StringComparer.Ordinal) : null;
        var unknown = wanted?.Where(instance => !flow.Steps.Any(step => step.Instance == instance)).Order(StringComparer.Ordinal).ToList() ?? [];

        if (unknown.Count > 0)
        {
            return CommandOutcome.Usage($"--steps names {string.Join(", ", unknown.Select(instance => $"'{instance}'"))}, which run '{run}' does not hold");
        }

        var report = FlowRunReport.Of(SourceOf(layout, flow, engine, FlowReportThresholds.Of(context.Config, top), by, wanted));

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
    /// which it was rather than the read refusing the whole report - with what its engine is doing and the thresholds every
    /// report of the run is computed by.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state.</param>
    /// <param name="engine">What the run's engine is doing, as the read and the analysis read it (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>); none for the session's end, which is leaving the run.</param>
    /// <param name="thresholds">The thresholds its signals are computed by (<see cref="FlowReportThresholds.Of"/>).</param>
    /// <param name="by">What the dollars are grouped by; null for the model.</param>
    /// <param name="steps">The instances whose rows alone the steps table keeps; null for every one.</param>
    private FlowRunReportSource SourceOf(OrchestratorLayout layout, FlowFile flow, FlowEngineState engine, FlowReportThresholds thresholds, string? by = null, IReadOnlySet<string>? steps = null)
    {
        var (events, torn) = FlowEventLog.Read(_fileSystem, layout.EventsFile);
        var (definition, why) = _store.ReadDefinitionOrWhy(layout);
        var (affected, affectedWhy) = _store.ReadAffectedTestsOrWhy(layout);
        var proofs = new List<FlowProof>();
        var proofsUnread = new List<(string File, string Why)>();

        foreach (var step in flow.Steps.Where(step => step.Type == "test"))
        {
            var file = Path.Combine(layout.InstanceDirectory(step.Instance, step.Agent), OrchestratorLayout.ProofFileName);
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
            LedgersOf(layout, flow),
            definition,
            thresholds,
            EventsSetAside: torn,
            By: by,
            Steps: steps,
            NextRound: _store.ReadNextRound(layout),
            DefinitionWhy: why,
            Engine: engine,
            Affected: affected,
            AffectedWhy: affectedWhy,
            Proofs: proofs,
            ProofsUnread: proofsUnread);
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
        var layout = OrchestratorLayout.Of(context.Layout, run);

        if (_store.ReadOrchestrator(layout) is null)
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        if (OrchestratorService.EngineOf(_store, _owner, layout) is not { } read)
        {
            return CommandOutcome.Refused($"run '{run}' holds no '{layout.FlowFile}' to analyse");
        }

        var (flow, engine) = read;

        var (definition, definitionWhy) = _store.ReadDefinitionOrWhy(layout);

        if (definition is null)
        {
            return CommandOutcome.Refused(definitionWhy is { } why
                ? $"'{layout.DefinitionFile}' does not read: {why}, so run '{run}' holds no definition to analyse"
                : $"'{layout.DefinitionFile}' is not there, so run '{run}' holds no definition to analyse");
        }

        var report = FlowRunReport.Of(SourceOf(layout, flow, engine, FlowReportThresholds.Of(context.Config)));
        var said = report.ToJsonString(ReportJson.Options);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(said)));

        var at = _clock.GetUtcNow();
        var stamp = StampOf(at);
        var directory = Path.Combine(layout.AnalysisDirectory, stamp);
        var analysed = await new RecordsAgentRunner(_contextLoader, _platform, agentRunner, _fileSystem, keyStore, isolation, updates)
            .AnalyzeAsync(new FlowAnalystCall(layout.Name, report, layout.Directory, stamp, new FlowRunPlace(context.Layout.MainCheckoutRoot, layout.Name, flow.StartCommit, definition, flow.Branch)), cancellationToken)
            .ConfigureAwait(false);

        // What a run of the analyst leaves is kept whatever it answered - the report it read, the very bytes its hash
        // names, and the analysis or why it was refused, with what it cost - and every record is named on every exit.
        if (analysed.Ran)
        {
            WriteAnalysis(directory, layout.Name, said, hash, analysed, at);
        }

        var cost = analysed.Ran
            ? FlowReports.CostSaid("analysis", analysed.Model, analysed.Tokens is { } used ? (analysed.Dollars, used) : null)
            : null;
        var records = AnalysisRecordsOf(directory, analysed);

        if (analysed.Analysis is not { } analysis)
        {
            var refused = analysed.Ran
                ? $"analyze-orchestrator-report was refused: the analyst's run gave no analysis that holds: {analysed.WhyNot}"
                : $"analyze-orchestrator-report was refused: no model analysed it: {analysed.WhyNot}";
            var exit = analysed.ExitCode ?? HarnessExit.CommandFailed;

            // The directory is named wherever any record of the call exists, by the same rule the text's records lines
            // read, so a script is told where they are as a reader is.
            return CommandOutcome.Failed(exit, refused, [.. cost is null ? [] : new[] { cost }, .. records])
                with { Data = json ? [FlowReports.AnalysisRefused(exit, refused, hash, analysed, AnyAnalysisRecord(directory, analysed) ? directory : string.Empty)] : [] };
        }

        if (json)
        {
            return CommandOutcome.Ok($"run '{run}' analysed by {analysed.Model}")
                with
                {
                    Data = [FlowReports.AnalysisDocument(analysis, hash, analysed, directory)],
                    Quiet = true,
                };
        }

        var body = markdown ? analysis.Markdown() : analysis.Text();
        return CommandOutcome.Ok($"{body}\n\n{cost}\n\n{string.Join("\n", records)}");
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
    /// where no analyst ran.
    /// </summary>
    /// <param name="directory">The analysis's own directory.</param>
    /// <param name="analysed">What the analyst's run answered.</param>
    private IReadOnlyList<string> AnalysisRecordsOf(string directory, FlowAnalysed analysed)
    {
        var records = AnalysisRecordFiles(directory)
            .Where(record => _fileSystem.FileExists(record.Path))
            .Select(record => $"{record.What}: {record.Path}")
            .ToList();

        return AnyAnalysisRecord(directory, analysed)
            ? [$"records: {directory}", .. records]
            : ["records: none was written, for no analyst ran"];
    }

    /// <summary>
    /// Whether any record of the call exists: a file its analyst's run left behind, or a run that was made and its
    /// records still to come - the one rule the text's records lines and the answer's record member read, so the two
    /// name the same place whatever became of the run.
    /// </summary>
    /// <param name="directory">The analysis's own directory.</param>
    /// <param name="analysed">What the analyst's run answered.</param>
    private bool AnyAnalysisRecord(string directory, FlowAnalysed analysed)
        => analysed.Ran || AnalysisRecordFiles(directory).Any(record => _fileSystem.FileExists(record.Path));

    /// <summary>The files a run of the analyst leaves in its own directory, by what each is.</summary>
    /// <param name="directory">The analysis's own directory.</param>
    private static (string What, string Path)[] AnalysisRecordFiles(string directory)
        =>
        [
            ("analysis", Path.Combine(directory, OrchestratorLayout.AnalysisFileName)),
            ("analysisMarkdown", Path.Combine(directory, OrchestratorLayout.AnalysisMarkdownFileName)),
            ("report", Path.Combine(directory, OrchestratorLayout.AnalysisReportFileName)),
            ("stream", Path.Combine(directory, Agents.StoredStream.FileName)),
        ];

    /// <summary>
    /// Writes what one run of the analyst leaves where the run keeps its analyses: the report it read - the very bytes
    /// whose hash the analysis names - and, in JSON, the analysis or why none held, with what it cost; and the analysis
    /// said as Markdown where one was given. The engine never reads any of them.
    /// </summary>
    /// <param name="directory">The analysis's own directory.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="report">The report the analyst read, as the bytes it was given.</param>
    /// <param name="hash">The hash of those bytes.</param>
    /// <param name="analysed">What the analyst's run answered and spent.</param>
    /// <param name="at">When the analysis was made.</param>
    private void WriteAnalysis(string directory, string run, string report, string hash, FlowAnalysed analysed, DateTimeOffset at)
    {
        _fileSystem.WriteAllTextAtomic(Path.Combine(directory, OrchestratorLayout.AnalysisReportFileName), report);
        JsonStateFile.Write(
            _fileSystem,
            Path.Combine(directory, OrchestratorLayout.AnalysisFileName),
            new JsonObject
            {
                ["schema"] = 1,
                ["run"] = run,
                ["at"] = FlowTimeConverter.Written(at),
                ["reportHash"] = hash,
                ["model"] = analysed.Model,
                ["usd"] = analysed.Usd,
                ["tokens"] = analysed.Tokens,
                ["uncounted"] = analysed.Uncounted,
                ["analysis"] = analysed.Analysis?.Document(),
                ["refused"] = analysed.Analysis is null ? analysed.WhyNot : null,
            });

        if (analysed.Analysis is { } analysis)
        {
            _fileSystem.WriteAllTextAtomic(Path.Combine(directory, OrchestratorLayout.AnalysisMarkdownFileName), $"{analysis.Markdown()}\n\nThe report it read is `{OrchestratorLayout.AnalysisReportFileName}` beside this file, its hash `{hash}`.\n");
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

        // Both commands only read: no sweep of what a killed engine's steps left running, no lock, no line in the run's
        // log - what a call leaves behind is its own record, under the run's asks/ alone.
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, run);

        if (_store.ReadOrchestrator(layout) is null)
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        if (OrchestratorService.EngineOf(_store, _owner, layout) is not { } read)
        {
            return HandMade(layout, question is not null, json);
        }

        var (flow, engine) = read;

        var definition = _store.ReadDefinition(layout);

        if (definition is null)
        {
            return CommandOutcome.Refused($"'{layout.DefinitionFile}' is not there, so run '{run}' holds no definition to ask about");
        }

        var asOf = _clock.GetUtcNow();
        var facts = FlowStatus.Facts(definition, flow, _store.ReadFlowQuestions(layout), _store.ReadFlowUpdates(layout), engine, asOf);
        var text = string.Join("\n", facts);

        // The call's own record, in a directory the engine never reads: the facts as given, and what asking cost. The
        // files of the reporter's own attempt, where one runs, are kept by its runner under the same directory.
        var stamp = StampOf(asOf);
        var asks = Path.Combine(layout.AsksDirectory, stamp);
        _fileSystem.WriteAllTextAtomic(Path.Combine(asks, "facts.md"), text + "\n");

        if (definition.Reporter is not { } reporter)
        {
            var none = "the workflow names no reporter, so no model words the run's facts";

            WriteAsk(layout, asks, question, model: null, spent: null, none);

            return question is null
                ? Answered(layout, CommandOutcome.Ok(facts[0], [.. facts.Skip(1), string.Empty, $"no model worded this: {none}"]), asks, text, null, null, null, null, json)
                : Answered(
                    layout,
                    CommandOutcome.Failed(HarnessExit.ConfigInvalid, $"ask-orchestrator was refused: {none}"),
                    asks,
                    text,
                    answer: null,
                    whyNot: null,
                    model: null,
                    cost: null,
                    json);
        }

        var reported = await new RecordsAgentRunner(_contextLoader, _platform, agentRunner, _fileSystem, keyStore, isolation, updates).ReportAsync(
            new FlowReporterCall(
                run,
                definition.Name,
                reporter,
                text,
                question,
                layout.Directory,
                stamp,
                new FlowRunPlace(context.Layout.MainCheckoutRoot, layout.Name, flow.StartCommit, definition, flow.Branch)),
            cancellationToken).ConfigureAwait(false);

        // What the answer spent, where any turn of the reporter's was reported: the dollars as far as they were counted,
        // and why the rest is not known where a turn's cost could not be.
        (FlowDollars Dollars, long Tokens)? spent = reported.Tokens is { } used ? (reported.Dollars, used) : null;
        WriteAsk(layout, asks, question, reported.Model, spent, reported.WhyNot);

        if (question is null)
        {
            // The facts are the answer whatever became of the reporter's words, so the status succeeds where no model
            // worded them - but an interrupt that stopped its reporter ends it as an interrupt ends every command, the
            // facts and what the reporter spent still said and kept.
            return Answered(
                layout,
                reported.Answer is { } worded
                    ? CommandOutcome.Ok(facts[0], [.. facts.Skip(1), string.Empty, worded])
                    : new CommandOutcome(
                        reported.ExitCode == HarnessExit.Cancelled ? HarnessExit.Cancelled : HarnessExit.Success,
                        facts[0],
                        [.. facts.Skip(1), string.Empty, $"no model worded this: {reported.WhyNot}"]),
                asks,
                text,
                reported.Answer,
                reported.WhyNot,
                reported.Model,
                spent,
                json);
        }

        return reported.Answer is { } answered
            ? Answered(
                layout,
                CommandOutcome.Ok($"run '{run}' answered the question, worded by {reported.Model ?? "its reporter"}", [.. facts, string.Empty, answered]),
                asks,
                text,
                answered,
                null,
                reported.Model,
                spent,
                json)
            : Answered(
                layout,
                CommandOutcome.Failed(
                    reported.ExitCode ?? HarnessExit.CommandFailed,
                    $"ask-orchestrator was refused: no model worded an answer: {reported.WhyNot}",
                    [.. facts, string.Empty]),
                asks,
                text,
                answer: null,
                reported.WhyNot,
                reported.Model,
                spent,
                json);
    }

    /// <summary>The name of the file one call of the two ask commands keeps its own record in.</summary>
    private const string AskFileName = "ask.json";

    /// <summary>
    /// What one of the two ask commands answers once the run's facts are read: its own record named, what the answer
    /// cost - the person's, never the run's - and, where <c>--json</c> was asked for, the facts and the answer apart.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="outcome">The outcome as the facts and the answer leave it.</param>
    /// <param name="asks">The call's own directory under the run's <c>asks/</c>.</param>
    /// <param name="facts">The facts as text.</param>
    /// <param name="answer">The reporter's answer; null where none worded them.</param>
    /// <param name="whyNot">Why no model worded them; null where one did.</param>
    /// <param name="model">The model that served the reporter, where one did.</param>
    /// <param name="cost">What the answer spent - its dollars as far as they were counted, and why the rest is not known where a turn's cost could not be, and the tokens its clients reported; null where nothing was reported.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    private CommandOutcome Answered(
        OrchestratorLayout layout,
        CommandOutcome outcome,
        string asks,
        string facts,
        string? answer,
        string? whyNot,
        string? model,
        (FlowDollars Dollars, long Tokens)? cost,
        bool json)
    {
        var said = outcome with
        {
            Details =
            [
                .. outcome.Details ?? [],
                string.Empty,
                FlowReports.CostSaid("answer", model, cost),
                $"Record: {asks}",
            ],
        };

        return json
            ? said with
            {
                Data = [ReportJson.Stopped(said.ExitCode, said.Message, FlowReports.AskDocument(facts, answer, whyNot, model, cost?.Dollars, cost?.Tokens, asks))],
                Quiet = true,
            }
            : said;
    }

    /// <summary>
    /// Writes the call's own record, <c>ask.json</c>: the question, the model, the tokens, the cost - its dollars as far as
    /// they were counted, and why the rest is not known where a turn's cost could not be - or why no model ran.
    /// </summary>
    private void WriteAsk(OrchestratorLayout layout, string asks, string? question, string? model, (FlowDollars Dollars, long Tokens)? spent, string? whyNot)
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

        JsonStateFile.Write(_fileSystem, Path.Combine(asks, AskFileName), record);
    }

    /// <summary>
    /// What the two ask commands answer for an orchestrator that holds no run - one made by hand, which no flow runs:
    /// the orchestrator's own facts, said to be such, and no reporter's words, for it names none.
    /// </summary>
    /// <param name="layout">The orchestrator's layout.</param>
    /// <param name="asked">Whether the person's question was asked (<c>ask-orchestrator</c>), refused over the tool's own.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    private CommandOutcome HandMade(OrchestratorLayout layout, bool asked, bool json)
    {
        var record = _store.ReadOrchestrator(layout);
        var agents = _store.Agents(layout);
        var facts = new List<string>
        {
            $"orchestrator '{layout.Name}' holds no run: it was made by hand, and these are list-orchestrator's facts of it",
            $"model {record?.Model ?? "unrecorded"}, at most {(record?.Parallel ?? OrchestratorRecord.DefaultParallel).ToString(CultureInfo.InvariantCulture)} agents open",
            agents.Count == 0
                ? "no agents"
                : $"agents: {string.Join(", ", agents.Select(agent => $"{agent.Name} ({(agent.Record?.State ?? "unreadable").ToLower(CultureInfo.InvariantCulture)})"))}",
            "list-orchestrator names its agents' worktrees",
        };

        // The call's own record, as every call keeps one: the orchestrator's own facts, and why no model worded them.
        var now = _clock.GetUtcNow();
        var asks = Path.Combine(layout.AsksDirectory, StampOf(now));
        _fileSystem.WriteAllTextAtomic(Path.Combine(asks, "facts.md"), string.Join("\n", facts) + "\n");
        WriteAsk(layout, asks, question: null, model: null, spent: null, whyNot: "the orchestrator holds no run");

        var text = string.Join("\n", facts);

        if (!asked)
        {
            return Answered(layout, CommandOutcome.Ok(facts[0], [.. facts.Skip(1)]), asks, text, null, "the orchestrator holds no run", null, null, json);
        }

        var refused = CommandOutcome.Failed(
            HarnessExit.ConfigInvalid,
            $"ask-orchestrator was refused: orchestrator '{layout.Name}' holds no run, so there is nothing to answer from and no reporter to answer",
            [.. facts, string.Empty, $"record: {asks}"]);

        return json
            ? refused with { Data = [ReportJson.Stopped(refused.ExitCode, refused.Message, FlowReports.AskDocument(text, null, "the orchestrator holds no run", null, null, null, asks))], Quiet = true }
            : refused;
    }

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
    /// Loads the run's context and layout, and sweeps what a killed engine's steps left running before anything else of
    /// the run is read - or the refusal that answers for the command: a bad name (10), or no such run (13, with nothing
    /// written, for a run that is not there has no directory to log in).
    /// </summary>
    private async Task<(CommandOutcome? Refused, HarnessContext Context, OrchestratorLayout Layout)> LoadAsync(string startDirectory, string run, string command, CancellationToken cancellationToken)
    {
        if (OrchestrationRules.NameProblem(run) is { } shape)
        {
            return (CommandOutcome.Usage(shape), null!, null!);
        }

        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, run);

        if (_store.ReadOrchestrator(layout) is null)
        {
            return (CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run)), context, layout);
        }

        // The run is there: whatever ends the command from here, it ended over this run.
        reached?.Reach(context.Layout, layout);
        await _children.SweepAsync(layout, command).ConfigureAwait(false);
        return (null, context, layout);
    }

    /// <summary>
    /// The sweep of every run of the repository, as <c>list-orchestrator</c> sweeps them, that each act making this process a
    /// run's engine reads at the act itself - a new run's start (<see cref="FlowSessions.CreateAsync"/>) and a session's claim
    /// of a run already made (<see cref="FlowSessions.ClaimAsync"/>), inside the section that decides the run's owner, once
    /// its last look at the owner has found it gone or none and before the run is made or the owner taken - so a record kept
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
    /// workflows the check resolved, each at the commit the run began with and read from the run's own copy first, are
    /// kept again in that copy where it does not hold them whole, so a session reads every file it began with whatever a
    /// pruning did meanwhile. What an earlier release kept that this build retired - in the frozen definition, and in the
    /// agents' files of the remote workflows the run began with - is dropped, never refused, and said once the entry holds,
    /// each a warning under <paramref name="command"/> (<see cref="FrozenDefinition.Dropped"/>).
    /// </summary>
    private async Task<(WorkflowDefinition? Entry, CommandOutcome? Refused)> EntryAsync(string definitionTree, OrchestratorLayout layout, string command, CancellationToken cancellationToken)
    {
        var dropped = new List<string>();
        var frozen = _store.ReadDefinition(layout, dropped.Add);

        if (frozen is null)
        {
            return (null, CommandOutcome.Refused($"'{layout.DefinitionFile}' is not there, so run '{layout.Name}' holds no definition to go on with"));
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
        catch (HarnessException ex)
        {
            // A check that could not run - a remote use's fetch with gh missing (14), the forge not reached with nothing
            // standing in (21, or 20 where gh said no connection was made), an answer of the forge's that does not read
            // (20), the workflow cache that could not be worked on (21) - is said as that, with its own code, never as a
            // configuration that cannot be read.
            return (null, HarnessExit.RefusesTheRun(ex.ExitCode)
                ? CommandOutcome.Refused($"run '{layout.Name}' began of workflow '{frozen.Name}', and the repository's config cannot be read for it now: {ex.Message.TrimEnd('.')}. Nothing of the run was changed.")
                : CommandOutcome.Failed(ex.ExitCode, $"run '{layout.Name}' began of workflow '{frozen.Name}', and its definition could not be checked now: {ex.Message.TrimEnd('.')}. Nothing of the run was changed."));
        }

        if (report.Workflows.FirstOrDefault() is not { Holds: true, Definition: { } entry } check)
        {
            var resolvedRemote = report.Workflows.FirstOrDefault() is { ResolvedRemote: true } && report.Cache is { } cache ? $" - {WorkflowValidationService.CacheSaid(cache)} -" : string.Empty;

            return (null, CommandOutcome.Refused(
                $"run '{layout.Name}' began of workflow '{frozen.Name}', which the repository's config no longer declares as one that holds{resolvedRemote}; a run goes on only under the definition it began with. Nothing of the run was changed.",
                report.Workflows.FirstOrDefault()?.Lines ?? [WorkflowValidationReports.NoneDeclared]));
        }

        try
        {
            kept.Keep(check.Remotes);
        }
        catch (HarnessException ex)
        {
            return (null, CommandOutcome.Failed(ex.ExitCode, $"run '{layout.Name}' began of workflow '{frozen.Name}', and the remote workflows it began with could not be kept with it again in '{layout.RemoteWorkflowsDirectory}': {ex.Message.TrimEnd('.')}. Nothing else of the run was changed."));
        }

        foreach (var sentence in dropped.Concat(check.Dropped))
        {
            FlowTerminal.Warn(_output, command, sentence);
        }

        return (entry, null);
    }

    /// <summary>What a session over a run already made goes on from: the definition it began with, the state it left reconciled and held to what <paramref name="entry"/> says, and the run as its records name it.</summary>
    private (WorkflowDefinition Definition, FlowRunContext Context, FlowResumeState? Resume) Resumed(OrchestratorLayout layout, WorkflowDefinition entry)
    {
        var definition = _store.ReadDefinition(layout)
            ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.DefinitionFile}' is not there, so run '{layout.Name}' holds no definition to go on with");

        var resume = new FlowResume(_store, layout, _fileSystem).Load(entry);

        return (definition, FlowRunContext.Resumed(definition, resume.File), resume);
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
            "work" when agent is not null => layout.WorkDirectory(agent),
            "plans" when agent is not null => layout.PlansDirectory(agent),
            "rows" when agent is not null => layout.RowsDirectory(agent),
            _ => null,
        };
    }

    /// <summary>
    /// Begins the masks the session keeps its records through (<see cref="SessionMasks"/>), told to what the command leaves
    /// at its end (<see cref="FlowRunReached.Masked"/>): first the secrets the configuration appoints that the key slot
    /// answers, built as every launch's mask is (<see cref="ReasonLaunch.Mask"/>), which holds it - or why it could not be
    /// built, which leaves the output logs without what only it would have masked. Never a failure of the session's: a
    /// slot that cannot be read fails each step that reads it, as it always has.
    /// </summary>
    private void BeginMasks(HarnessContext context)
    {
        var masks = SessionMasks.OfSession()!;
        reached?.Masked(masks);

        if (Agents.AgentProviders.Resolve(context.Config).Providers is not { } providers)
        {
            masks.Unbuilt("the configuration's providers do not resolve, so it appoints no secret a mask could be built of");
            return;
        }

        try
        {
            _ = new ReasonLaunch(_fileSystem, _platform, keyStore, updates, isolation).Mask(context.Layout, providers);
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
        {
            masks.Unbuilt($"the key slot could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// One session of a run, from its owner claimed to its end: the engine built over the run's records, the answer it
    /// begins with, what was handed to an engine that ended before it took it, then driven - again, where an answer
    /// handed over as it ended settles the question it paused on - and the report written. However it ends - a
    /// refusal, a defect - the owner is released and the outcome is in the run's log. An answer it begins with that the
    /// command handed over first (<c>Inbox</c>, the entry's id) is that entry: weighed under its id, so the run records
    /// one outcome of it, and the inbox named on every exit.
    /// </summary>
    private async Task<CommandOutcome> SessionAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        string command,
        string? opening,
        Func<(WorkflowDefinition Definition, FlowRunContext Context, FlowResumeState? Resume)> begin,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        FlowInterrupts? interrupts,
        bool json,
        CancellationToken cancellationToken,
        bool again = false)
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

        // The session holds its run from here to its end: what it finds of where its trees are, and of the machine's gh
        // login, it finds once, for every layer its work passes through.
        using var session = EngineSession.Begin();
        BeginMasks(context);

        // What the session says before anything else: a dead owner it reclaimed, or what a start could not hold its
        // checkout to.
        if (opening is not null)
        {
            said.Add(opening);
        }

        // Cut off by its terminal, the session answers for the run as every command over it does, the session itself
        // left where it stands.
        interrupts?.CutOffAnsweredBy(drain => CutOff(layout, command, drain, inbox, json));

        try
        {
            var (definition, runContext, resume) = begin();

            Action<string> warn = line => _output.Warn(command, line);
            using var records = new FlowRunRecords(_fileSystem, _store, layout, runContext, _clock, warn);

            // The one tree the run's lists of paths are read against for its whole life - the tree of the commit it started
            // from, which no fold of the run changes - read once for the session: the plan's check, the holds, a step's
            // writes and a fold's within ask it alike. One that could not be read is warned of once, through the records'
            // warner, and every refusal its reading causes says why too.
            var startTree = await TreeDirectories.AtAsync(_gitClient, context.Layout.MainCheckoutRoot, runContext.StartCommit, _platform.PathComparison, cancellationToken).ConfigureAwait(false);

            if (startTree.UnreadWarning is { } unread)
            {
                warn(unread);
            }

            // Every step is handed the run it belongs to, and each create-agent step the model its agent is made for,
            // resolved from the configuration as the definition's check resolves it; a run step claims its tree as the
            // configuration's runners say a run of it writes there. The inputs are what the run's steps read - a file
            // input the copy the run made of it as it started, where its records say it keeps one, else as given - in
            // every session alike; its records keep them as given.
            var coordinator = new FlowCoordinator(
                definition,
                _runner,
                new ConfiguredRunnerFacts(context.Config),
                _clock,
                FlowInputs.AsRead(definition, runContext.Inputs, layout, runContext.InputCopies),
                records,
                resume,
                layout.Name,
                new FlowRunPlace(context.Layout.MainCheckoutRoot, layout.Name, runContext.StartCommit, definition, runContext.Branch) { StartTree = startTree },
                Agents.AgentProviders.Resolve(context.Config).Providers is { } providers
                    ? WorkflowValidator.AgentModels(
                        definition,
                        providers,
                        (named, owner) => WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout).ReadText(context.Layout, owner ?? definition.Name, named, "an agent definition"),
                        DefinitionReading.OfRun)
                    : null,
                (owner, named) => WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout).ReadText(context.Layout, owner ?? definition.Name, named, "a workflow file"),
                async (run, agent, token) =>
                {
                    // The engine's own deleting of a read-only agent whose work is over: applied, with nothing to fold
                    // and its tree removed, and its failure - refused, or thrown - said in the run's log, for the
                    // run goes on whatever it did. An agent with no record is deleted already, by an earlier session of
                    // the run's or by its person, and nothing is left to delete or to say.
                    CommandOutcome outcome;

                    try
                    {
                        if (_store.ReadAgent(layout, agent) is null)
                        {
                            return CommandOutcome.Ok($"agent '{agent}' of '{layout.Name}' is deleted already");
                        }

                        outcome = (await _agents.DeleteAsync(
                            new DeleteAgentRequest(context.Layout.MainCheckoutRoot, layout.Name, agent, new FoldAllowances(), Apply: true, DiscardUncommitted: false) { ByRun = true },
                            token).ConfigureAwait(false)).Outcome;
                    }
                    catch (HarnessException refused)
                    {
                        outcome = CommandOutcome.Failed(refused.ExitCode, refused.Message);
                    }
                    catch (Exception failed) when (failed is not OperationCanceledException)
                    {
                        outcome = CommandOutcome.Failed(HarnessExit.InternalError, $"deleting agent '{agent}' failed: {failed.Message}");
                    }

                    if (!outcome.Succeeded)
                    {
                        _ = _log.Append(layout, agent, "delete-agent", outcome);
                    }

                    return outcome;
                },
                new AdvisorRunner(_contextLoader, _platform, _store, agentRunner, _fileSystem, keyStore, _output, isolation, _owner, updates, _clock),
                updates: () => _store.ReadFlowUpdates(layout),
                workflowFileIfThere: named => WorkflowNamedFiles.OfRun(_fileSystem, _platform.PathComparison, layout).ReadTextIfThere(context.Layout, definition.Name, named, "a workflow file"),
                runFacts: (instance, fact) => RunFactOf(context, layout, instance, fact),
                agentLive: agent => _store.ReadAgent(layout, agent) is { State: Orchestration.AgentStates.Live },
                startTreeDirectories: startTree.Meeting);
            var before = _store.ReadFlowQuestions(layout);

            // What a session before this one recorded and left queued - an amendment given while no engine ran - is
            // taken before anything else, for the next session of the run takes it first.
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
            }

            // What was handed to an engine whose session ended before it took it is this session's to take - an answer to
            // a question owing the recommendation this session's start seeks waiting for that advice, as one handed to a
            // live engine's start does - and what cannot be read of it is said and left for the next session: the
            // command's own answer, recorded above, stands, and the run is driven on. What it takes, the poller empties
            // from the inbox at its first read.
            inbox |= Guarded("handed to the engine as its session began", said, () => TakeInbox(layout, coordinator, offered, said, waited)).Seen > 0;

            FlowSessionEnd end;
            string? unemptied;
            driven = true;

            while (true)
            {
                end = await DriveAsync(layout, command, coordinator, interrupts, offered, cancellationToken).ConfigureAwait(false);

                // The last poll, the poller stopped: where an answer it takes settles the question the session paused
                // on, the run is driven again - whatever emptying the inbox of it then meets, for it is taken - and that
                // drive's start takes what the engine stands on after the poll, as the line says.
                var (taken, seen, asked, standing) = LastPoll(layout, coordinator, offered, said);
                inbox |= seen > 0;
                unemptied = Empty(layout, offered);
                var goesOn = taken > 0 && end is { Status: FlowRunStatus.Paused, Pause: null };

                if (asked is { } handed)
                {
                    said.Add(AskedAsTheSessionEnded(handed, goesOn ? standing : null));
                }

                if (goesOn)
                {
                    continue;
                }

                break;
            }

            // What became of what was handed to the session is said once it is over, by the one owner every exit of the
            // session says it by - the command's own answer among it, read from what the session weighed.
            (own, var settled) = SayWhatWasHandedOver(layout, answered, waited, offered, () => unemptied, said);
            told = true;
            inbox |= settled;

            var flow = _store.ReadFlow(layout)
                ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.FlowFile}' is not there after the session of run '{layout.Name}', which writes it at every change");

            FlowStepGraph.PutAwayRunPages(_fileSystem, _output, layout, flow);
            // The session is leaving the run: its report names each open question's next step as no engine running it
            // would, whatever owner the records still name as it is written.
            var source = SourceOf(layout, flow, FlowEngineState.NoEngine, FlowReportThresholds.Of(context.Config));
            var questions = source.Questions;
            var exit = ExitOf(end, flow);
            var left = FlowReports.Write(_fileSystem, source, end.Summary, exit, _clock.GetUtcNow());
            var named = RecordsOf(layout, inbox);

            var result = new FlowRunResult(
                flow.Status,
                layout.Name,
                end.Summary,
                questions?.Open ?? [],
                AnsweredSince(before, questions),
                end.PassedOver,
                end.Pause is { } pause ? [.. FlowReports.HandoffsOf(layout, flow).Where(handoff => pause.Handoffs.Contains(handoff.Instance, StringComparer.Ordinal))] : [],
                left,
                flow.Spent,
                exit,
                named);
            var (outcome, answer) = SessionAnswer(layout.Name, answered, own, new FlowSessionSaid(end.Summary, exit), wentOn: true, result, said, [.. left, .. result.RecordLines]);

            return Ended(layout, command, outcome, answer, json);
        }
        catch (HarnessException ex)
        {
            // A refusal met inside the session - an answer the run does not take, a state that cannot be taken up, a
            // definition changed, a record the session's end could not read - is answered as a refusal, naming the run's
            // records as they stand; the report is the last session's, for a refused session is none. What became of
            // what was handed to the session is said by the one owner its end in order says it by, where that end did not
            // say it already: an answer a refused start weighed was handed back, for the start wrote nothing, and stays in
            // the inbox; one weighed and settled leaves it now, as what a session settled does at its end; and the
            // command's own answer, refused as the session's start weighed it, is the command's refusal here too, the
            // session's own end said after it where the session went on.
            if (!told)
            {
                (own, var handed) = SayWhatWasHandedOver(layout, answered, waited, offered, () => Empty(layout, offered), said);
                inbox |= handed;
            }

            var flow = SafeRead(() => _store.ReadFlow(layout));
            IReadOnlyList<FlowRecordPath> records = flow is not null ? RecordsOf(layout, inbox) : inbox ? [new FlowRecordPath("inbox", layout.InboxFile)] : [];
            var result = FlowRunResult.Empty(ex.ExitCode, ex.Message) with
            {
                Run = layout.Name,
                Status = flow?.Status,
                Spent = flow?.Spent,
                Records = records,
            };
            var (outcome, answer) = SessionAnswer(layout.Name, answered, own, new FlowSessionSaid(ex.Message, ex.ExitCode), driven, result, said, [.. records.Select(record => $"{record.What}: {record.Path}")]);

            return Ended(layout, command, outcome, answer, json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A defect: in the run's log too, for whoever reads it later; the session's own answer is the defect's.
            _ = _log.Record(layout, layout.Name, command, CommandOutcome.Failed(HarnessExit.InternalError, $"the session ended by a defect: {ex.Message}"));
            throw;
        }
        finally
        {
            // The session's interrupts are counted for the whole of it, every drive of it alike, and cleared at its end.
            interrupts?.SessionEnded();
            _owner.Release(layout);
        }
    }

    /// <summary>
    /// Drives one session of the run to its end - the poller reading what another process asked of the engine beside
    /// it. Nothing cancels the session's own waiting: its hard stop - the second interrupt, a stop asked through
    /// <c>stop.json</c>, or a cancellation of <paramref name="cancellationToken"/> - asks the engine to stop where it
    /// stands, and the engine's loop, which alone owns the graph, cancels what is in flight and ends the session in
    /// order, stopped, its records saying so. A session cut off part way would leave its steps for a later session to
    /// take for stopped ones; how long the stop may take is the terminal's to bound (<see cref="FlowTerminal"/>).
    /// </summary>
    private async Task<FlowSessionEnd> DriveAsync(
        OrchestratorLayout layout,
        string command,
        FlowCoordinator coordinator,
        FlowInterrupts? interrupts,
        Offered offered,
        CancellationToken cancellationToken)
    {
        using var poll = new CancellationTokenSource();
        using var outer = cancellationToken.Register(coordinator.RequestStop);

        interrupts?.BoundTo(coordinator);
        var polling = PollAsync(layout, command, coordinator, offered, poll.Token);

        try
        {
            return await coordinator.RunAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await poll.CancelAsync().ConfigureAwait(false);
            await polling.ConfigureAwait(false);
            interrupts?.Unbound();
        }
    }

    /// <summary>
    /// Reads what another process asked of the engine - at once, then every <see cref="FlowTimings.PollEvery"/>: a pause
    /// or a stop in <c>stop.json</c>, an answer, a changed answer or an amendment in <c>inbox.json</c> - and hands each to
    /// the engine, which alone applies it. It never waits on what it handed: each is offered, and emptied from the inbox
    /// once the loop has taken or refused it. What a tick meets that can pass - a file being replaced, a lock held - is said once and read again
    /// at the next; anything else is said, and the run is asked to pause rather than be left with nobody reading what
    /// is asked of it.
    /// </summary>
    private async Task PollAsync(OrchestratorLayout layout, string command, FlowCoordinator coordinator, Offered offered, CancellationToken cancellationToken)
    {
        var said = new HashSet<string>(StringComparer.Ordinal);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                Tick(layout, coordinator, offered);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HarnessException)
            {
                if (said.Add(ex.Message))
                {
                    FlowTerminal.Warn(_output, command, $"what was asked of the engine of run '{layout.Name}' could not be read: {ex.Message.TrimEnd('.')}; it is read again at the next poll");
                }
            }
            catch (Exception ex)
            {
                FlowTerminal.Warn(_output, command, $"the engine of run '{layout.Name}' can no longer read what is asked of it ({ex.GetType().Name}: {ex.Message.TrimEnd('.')}); the run is asked to pause");
                coordinator.RequestPause("command");
                return;
            }

            try
            {
                await Task.Delay(_timings.PollEvery, _clock, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// One poll: the request taken and handed on, what the loop has settled emptied from the inbox, and each answer, change
    /// of an answer and amendment not yet offered offered under its entry's id - which the loop weighs once, never again
    /// where the run's records already hold it.
    /// </summary>
    private void Tick(OrchestratorLayout layout, FlowCoordinator coordinator, Offered offered)
    {
        _ = HandOnWhatIsAsked(layout, coordinator);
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
                offered[entry.Id] = coordinator.OfferAmendmentAsync(entry.Text, entry.Through ?? AmendCommand, entry.Id, entry.At);
                _ = offered.Amendments.Add(entry.Id);
            }
        }
    }

    /// <summary>
    /// The last poll of a session, its poller stopped: a pause or a stop asked as the session ended is handed to the engine
    /// as every poll hands one (<see cref="HandOnWhatIsAsked"/>) - the session an answer this poll takes drives the run on
    /// with takes what the engine then stands on as it begins, and where none follows it ends with this session - and an
    /// answer the loop never weighed - never offered it, or handed back - is taken here. What the engine stands on is read
    /// of the engine once both are handed to it (<see cref="FlowCoordinator.AskedOfTheNextStart"/>), never of what
    /// <c>stop.json</c> held: an abort this poll takes, or a stop handed to it before, stands in the place of a pause asked
    /// beside it. What cannot be read is said and left for the next session of the run, and the session's end stands.
    /// Emptying the inbox of what the session settled is <see cref="Empty"/>'s, after, apart from the take: a removal that
    /// fails never unsays an answer taken.
    /// </summary>
    /// <returns>
    /// How many answers were taken, how many were read, what was asked through <c>stop.json</c> - null where nothing was -
    /// and what the engine's next start stands on after the poll, null where it stands on nothing.
    /// </returns>
    private (int Taken, int Seen, FlowAsked? Asked, FlowAsked? Standing) LastPoll(OrchestratorLayout layout, FlowCoordinator coordinator, Offered offered, List<string> said)
    {
        FlowAsked? asked = null;
        var (taken, seen) = Guarded("asked of the engine as its session ended", said, () =>
        {
            asked = HandOnWhatIsAsked(layout, coordinator);
            return TakeInbox(layout, coordinator, offered, said);
        });

        return (taken, seen, asked, coordinator.AskedOfTheNextStart);
    }

    /// <summary>
    /// What a session says of a pause or a stop asked through <c>stop.json</c> as it ended (<paramref name="asked"/>), by what
    /// the engine stands on after its last poll (<paramref name="standing"/>): taken with the session where no drive follows
    /// it, or the engine stands on nothing; taken by the start of the drive that follows where the engine stands on it; and,
    /// where the engine stands on another - a stop, asked of it by an abort the poll took or before the poll, beside the pause
    /// asked - that the other replaces it, and is what the drive's start takes.
    /// </summary>
    /// <param name="asked">What <c>stop.json</c> asked.</param>
    /// <param name="standing">What the next drive's start stands on; null where no drive follows, or it stands on nothing.</param>
    private static string AskedAsTheSessionEnded(FlowAsked asked, FlowAsked? standing)
    {
        var what = WordOf(asked);

        return standing switch
        {
            null => $"a {what} asked as the session ended was taken with it",
            { } held when held == asked => $"a {what} asked as the session ended was handed to the engine, and the session the run is driven on with takes it as it begins",
            { } held => $"a {what} asked as the session ended was handed to the engine, and a {WordOf(held)} asked of it replaces it: the session the run is driven on with takes the {WordOf(held)} as it begins",
        };

        static string WordOf(FlowAsked ask) => ask.ToString().ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Takes what another process asked of the engine through <c>stop.json</c> and hands it to the engine, which alone
    /// applies it: the safe pause - its machine steps stopped too where it says all - or the hard stop, everything in flight
    /// cancelled and ended stopped by the loop, which alone owns the graph. The one owner of an ask a poll takes, every
    /// tick's (<see cref="Tick"/>) and the session's last (<see cref="LastPoll"/>) alike: what is taken from the file is
    /// never only removed, so a stop or a pause read as a session ends reaches the engine as one read while it runs does,
    /// and the next session it drives takes it as it begins, as it takes one asked between sessions by any other way - by
    /// the engine's own rule of what it stands on, a stop asked of it keeping no pause beside it.
    /// </summary>
    /// <returns>What was asked, or null where nothing was: what the engine stands on after it is the engine's to say (<see cref="FlowCoordinator.AskedOfTheNextStart"/>).</returns>
    private FlowAsked? HandOnWhatIsAsked(OrchestratorLayout layout, FlowCoordinator coordinator)
    {
        switch (_store.TakeStopFile(layout))
        {
            case { Pause: { } pause }:
                coordinator.RequestPause("command", pause.All);
                return FlowAsked.Pause;

            case { Stop: not null }:
                coordinator.RequestStop();
                return FlowAsked.Stop;

            default:
                return null;
        }
    }

    /// <summary>
    /// Empties from the inbox, between two drives, what the session settled (<see cref="Settle"/>), where what the removal
    /// meets is answered and never thrown: an answer taken stays taken, counted, and settled - never offered or taken
    /// again - and its removal is tried again by the next drive's poller, where the session goes on.
    /// </summary>
    /// <returns>Why the inbox could not be emptied of what the session settled; null where it was.</returns>
    private string? Empty(OrchestratorLayout layout, Offered offered)
    {
        try
        {
            Settle(layout, offered);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HarnessException)
        {
            return ex.Message.TrimEnd('.');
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

    /// <summary>An answer handed over through the inbox, as every line that says what became of it names it.</summary>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    private static string HandedOverAbout(string answer, string question)
        => $"the answer '{answer}' handed over for question '{question}'";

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
    /// Says, once the session is over - however it ended, in order or by a refusal met inside it - what became of what was
    /// handed to it through the inbox: the one owner of it, which every exit of the session calls. Each answer that waited
    /// for the recommendation the session's start sought (<see cref="SayWhatWaited"/>), those the session never settled
    /// (<see cref="SayUnsettled"/>) and those it settled that the inbox would not let go (<see cref="SayUnemptied"/>); and of
    /// the command's own answer (<see cref="OwnAnswerOf"/>) - read from what the run's records and the session hold of it,
    /// never from what the session still offers, which forgets an entry once it leaves the inbox - taken as the session
    /// began, said so; never weighed, or handed back by a start that wrote nothing, said to stay in the inbox for the next
    /// session (<see cref="StaysHandedOver"/>); and refused, the command's own line (<see cref="SessionAnswer"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="answered">The answer the session began with; null where it began with none.</param>
    /// <param name="waited">The answers that waited for the start's advice, in the order handed over.</param>
    /// <param name="offered">What the session holds of what was handed over.</param>
    /// <param name="empty">
    /// Empties the inbox of what the session settled - asked once what it never settled is said, for the emptying forgets
    /// every offer completed - and says why it could not; null where it did, or nothing was left to empty.
    /// </param>
    /// <param name="said">What the session says.</param>
    /// <returns>What became of the command's own answer - null where it handed none, or the session settled none of it - and whether the inbox is named among the session's records.</returns>
    private (FlowWeighed? Own, bool Inbox) SayWhatWasHandedOver(
        OrchestratorLayout layout,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        List<Waited> waited,
        Offered offered,
        Func<string?> empty,
        List<string> said)
    {
        var entry = answered?.Inbox;
        var own = entry is null ? null : OwnAnswerOf(layout, entry, offered);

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
    private FlowWeighed? OwnAnswerOf(OrchestratorLayout layout, string entry, Offered offered)
        => Weigh(layout, entry) switch
        {
            (_, { } refused) => new FlowWeighed(FlowHandedOver.Refused, refused.Why),
            ({ }, _) => new FlowWeighed(FlowHandedOver.Taken),
            _ => offered.WhatBecameOf(entry),
        };

    /// <summary>
    /// The command's answer once its session is over, however the session ended - its end in order, or a refusal met
    /// inside it: where the run refused the answer the command handed over under its own inbox entry (<paramref name="own"/>)
    /// - it waited for the recommendation the session's start sought, and a stop or a pause asked as that start began
    /// sought none for it, or the session weighed it refused at once - the command's refusal, by the one rule an answer it
    /// handed over is answered by whichever session weighed it (<see cref="OwnRefused"/>): 13 with the run's why, whatever
    /// the session went on to do, its own end - its line and its code - said after it and kept beside it in the command's
    /// document (<see cref="FlowRunResult.Session"/>) where it went on. Otherwise the session's own end is the command's.
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answered">The answer the session began with; null where it began with none.</param>
    /// <param name="own">What became of the command's own answer (<see cref="SayWhatWasHandedOver"/>).</param>
    /// <param name="session">The session's own end: its line and its code.</param>
    /// <param name="wentOn">Whether the session was driven: false where the refusal of the answer it began with ended it first, so its end is that refusal's.</param>
    /// <param name="result">The session's document.</param>
    /// <param name="said">What the session said.</param>
    /// <param name="after">What the command says after it: what is left for a person, and the records.</param>
    private static (CommandOutcome Outcome, FlowRunResult Result) SessionAnswer(
        string run,
        (string Question, string Answer, string? Text, string? Inbox)? answered,
        FlowWeighed? own,
        FlowSessionSaid session,
        bool wentOn,
        FlowRunResult result,
        IReadOnlyList<string> said,
        IReadOnlyList<string> after)
    {
        if (answered is { Inbox: not null } mine && own is { How: FlowHandedOver.Refused, Problem: { } why })
        {
            var refused = OwnRefused(run, mine.Answer, mine.Question, why, [.. said, .. wentOn ? new[] { $"the session it began went on without it: {session.Said}" } : [], .. after]);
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
    /// (<see cref="OwnRefused"/>); the questions and the inbox named either way, after what the command said before. Null
    /// where no session weighed it.
    /// </summary>
    /// <param name="weighed">What the run's questions hold under the entry's id (<see cref="FlowQuestionsFile.Weighed"/>).</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="said">What the command said before: a dead owner it reclaimed, an entry the inbox would not let go.</param>
    /// <param name="json">Whether the command answers in its own JSON shape.</param>
    private CommandOutcome? AnswerOfWeighed((FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) weighed, OrchestratorLayout layout, string run, string answer, string question, IReadOnlyList<string> said, bool json)
    {
        FlowRecordPath[] records = [new("questions", layout.QuestionsFile), new("inbox", layout.InboxFile)];
        var named = records.Select(record => $"{record.What}: {record.Path}");
        CommandOutcome outcome;

        if (weighed.Took is not null)
        {
            outcome = new CommandOutcome(HarnessExit.Success, Handed(run, answer, question), [.. said, "the run took it under its inbox entry, while the question was open", .. named]);
        }
        else if (weighed.Refused is { } refusal)
        {
            outcome = OwnRefused(run, answer, question, refusal.Why, [.. said, .. named]);
        }
        else
        {
            return null;
        }

        return Ended(layout, AnswerCommand, outcome, ResultOf(layout, outcome) with { Records = records }, json);
    }

    /// <summary>What the command says it did with an answer it handed to the engine running the run.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    private static string Handed(string run, string answer, string question)
        => $"handed '{answer}' for question '{question}' to the engine running '{run}'";

    /// <summary>
    /// The run's refusal of an answer the command handed over, as the run's records hold it under the entry's id
    /// (<see cref="OwnRefused"/>).
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="answer">The answer handed over.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="why">Why the run did not take it, as its records say.</param>
    private static string NotTaken(string run, string answer, string question, string why)
        => $"the engine running '{run}' did not take '{answer}' for question '{question}': {why}";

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
    /// read never ends the session: it is said, as <paramref name="what"/>, and left for the next session of the run.
    /// </summary>
    /// <returns>How many answers were taken, and how many were read - one unread counted as read, for the inbox is named.</returns>
    private static (int Taken, int Seen) Guarded(string what, List<string> said, Func<(int Taken, int Seen)> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HarnessException)
        {
            said.Add($"what was {what} could not be read: {ex.Message.TrimEnd('.')}; it stays for the next session of the run");
            return (0, 1);
        }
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
    /// (<see cref="FlowCoordinator.AmendmentHandedOver(string, string, out string?, string?, DateTimeOffset?, string?)"/>) -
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
    /// <param name="waited">Where an answer that waits for the start's advice is kept; null between a session's drives, where none waits.</param>
    /// <returns>How many were taken, and how many were read.</returns>
    private (int Taken, int Seen) TakeInbox(OrchestratorLayout layout, FlowCoordinator coordinator, Offered offered, List<string> said, List<Waited>? waited = null)
    {
        var taken = 0;
        var seen = 0;
        var held = _store.ReadInbox(layout);

        foreach (var entry in held?.Answers ?? [])
        {
            if (offered.TryGetValue(entry.Id, out var offer) && !HandedBack(offer))
            {
                // The loop's to weigh still, or settled already and waiting to leave the inbox.
                continue;
            }

            seen++;
            var handed = coordinator.WeighHandedOver(entry.Question, entry.Answer, entry.Text, AnswerCommand, entry.Id, entry.Again, entry.At);
            var about = HandedOverAbout(entry.Answer, entry.Question);

            switch (handed is { IsCompletedSuccessfully: true } weighed ? weighed.Result : null)
            {
                case { How: FlowHandedOver.Taken }:
                    taken++;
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

            seen++;
            var handed = coordinator.AmendmentHandedOver(entry.Text, entry.Through ?? AmendCommand, out var problem, entry.Id, entry.At);
            var about = "the amendment handed over";

            switch (handed)
            {
                case FlowHandedOver.Taken:
                    taken++;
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

        return (taken, seen);
    }

    /// <summary>
    /// What a session's end exits with: 0 done; 21 failed where every failure that ended it was incomplete after its
    /// retries (<see cref="FlowRetry.RunsAgain"/>), else 20; 1 where a question waits - the budget's pause among them, for
    /// it leaves its own question; 130 a safe pause or a stop.
    /// </summary>
    internal static int ExitOf(FlowSessionEnd end, FlowFile flow)
        => end.Status switch
        {
            FlowRunStatus.Done => HarnessExit.Success,
            FlowRunStatus.Failed when end.Failed.Count > 0 && end.Failed.All(id => IncompleteEnding(flow, id)) => HarnessExit.Incomplete,
            FlowRunStatus.Failed => HarnessExit.CommandFailed,
            FlowRunStatus.Paused when end.Pause is null || end.Pause.Cause == "budget" => FlowExit.Paused,
            _ => HarnessExit.Cancelled,
        };

    /// <summary>
    /// Whether the instance <paramref name="id"/> ended with a code the retry table runs again - incomplete, its retries
    /// spent - read from its record alone: its code, and the cause its record keeps where the code cannot say it, as a
    /// refusal over a held lock.
    /// </summary>
    private static bool IncompleteEnding(FlowFile flow, string id)
        => flow.Steps.FirstOrDefault(step => string.Equals(step.Instance, id, StringComparison.Ordinal)) is { Exit: { } exit } step
            && FlowRetry.RunsAgain(exit, step.Cause is { } cause ? FlowRecordNames.Of<OutcomeCause>(cause) : OutcomeCause.None);

    /// <summary>
    /// Each item agent's closure ledger the run's records name, read where each lies - for the report's convergence
    /// and its reopened-twice signal; empty where none reads.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state, whose steps name the agents they worked in.</param>
    private List<(string Agent, FlowClosureLedgerFile Ledger)> LedgersOf(OrchestratorLayout layout, FlowFile flow)
        => [.. flow.Steps
            .Where(step => step.Agent is { Length: > 0 })
            .Select(step => step.Agent!)
            .Distinct(StringComparer.Ordinal)
            .Select(agent => (Agent: agent, Ledger: _store.ReadClosureLedger(layout, agent)))
            .Where(read => read.Ledger is not null)
            .Select(read => (read.Agent, read.Ledger!))];

    /// <summary>
    /// Every record a session of the run writes, by what it is and its path - the inbox where the session took or left an
    /// answer in it, and, where the run uses remote workflows, its own copy of them and the user's workflow cache the
    /// check that let the session begin read them from and fetched them into.
    /// </summary>
    private IReadOnlyList<FlowRecordPath> RecordsOf(OrchestratorLayout layout, bool inbox)
        =>
        [
            new("run", layout.Directory),
            new("state", layout.FlowFile),
            new("status", layout.WorkflowStatusFile),
            new("questions", layout.QuestionsFile),
            new("updates", layout.UpdatesFile),
            new("issues", layout.PreExistingIssuesFile),
            new("affectedTests", layout.AffectedTestsFile),
            new("definition", layout.DefinitionFile),
            new("events", layout.EventsFile),
            new("report", layout.ReportFile),
            new("reportJson", layout.ReportJsonFile),
            new("folds", layout.FoldsFile),
            .. RemoteRecordsOf(layout),
            .. inbox ? new[] { new FlowRecordPath("inbox", layout.InboxFile) } : [],
        ];

    /// <summary>
    /// The run's own copy of the remote workflows it began with, and the user's workflow cache they were read from and
    /// fetched into, where the run keeps any; none where it uses none.
    /// </summary>
    private IReadOnlyList<FlowRecordPath> RemoteRecordsOf(OrchestratorLayout layout)
    {
        if (!_fileSystem.DirectoryExists(layout.RemoteWorkflowsDirectory))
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

    /// <summary>The run's document for a command that reached the run and none of its sessions: its status, its open questions and what it spent, as the records hold them.</summary>
    private FlowRunResult ResultOf(OrchestratorLayout layout, CommandOutcome outcome)
    {
        var flow = SafeRead(() => _store.ReadFlow(layout));
        var questions = SafeRead(() => _store.ReadFlowQuestions(layout));

        return FlowRunResult.Empty(outcome.ExitCode, outcome.Message) with
        {
            Run = layout.Name,
            Status = flow?.Status,
            Questions = questions?.Open ?? [],
            Spent = flow?.Spent,
        };
    }

    /// <summary>
    /// What a session its terminal cut off answers, <paramref name="drain"/> after the second interrupt, while the session
    /// goes on behind it: the run and the command that goes on with it named, every record the run holds, the run's state
    /// as its records hold it, and the command's line in the run's log - what is left is what a crash leaves.
    /// </summary>
    private CommandOutcome CutOff(OrchestratorLayout layout, string command, TimeSpan drain, bool inbox, bool json)
    {
        var records = RecordsOf(layout, inbox);
        var outcome = CommandOutcome.Failed(HarnessExit.Cancelled, FlowTerminal.CutOffLine(drain, layout.Name), [.. records.Select(record => $"{record.What}: {record.Path}")]);

        return Ended(layout, command, outcome, ResultOf(layout, outcome) with { Records = records }, json);
    }

    /// <summary>A refusal of a command over a run, in the run's log and its document.</summary>
    private CommandOutcome Refuse(OrchestratorLayout layout, string command, string message, bool json)
    {
        var outcome = CommandOutcome.Refused(message);
        return Ended(layout, command, outcome, ResultOf(layout, outcome), json);
    }

    /// <summary>
    /// The command's end over a run: its line in the run's log, and - asked for <c>--json</c> - its document, which
    /// names every record the command wrote or took, the log among them.
    /// </summary>
    private CommandOutcome Ended(OrchestratorLayout layout, string command, CommandOutcome outcome, FlowRunResult result, bool json)
    {
        var named = result with { Records = [.. result.Records, new FlowRecordPath("log", layout.LogFile(layout.Name))] };
        var recorded = _log.Record(layout, layout.Name, command, outcome with { Facts = named });

        return json ? recorded with { Data = [FlowReports.Document(named)], Quiet = true } : recorded;
    }

    /// <summary>
    /// What <c>pause-orchestrator</c> answers once the pause is complete: each handoff it wrote, by its file, and each
    /// machine step still in progress, which the engine stays to record.
    /// </summary>
    private CommandOutcome Paused(OrchestratorLayout layout, FlowFile flow, bool json, string? said)
    {
        var pause = flow.Pause!;
        var handoffs = FlowReports.HandoffsOf(layout, flow).Where(handoff => pause.Handoffs.Contains(handoff.Instance, StringComparer.Ordinal)).ToList();
        var machine = flow.MachineStepsRunning();
        var records = new FlowRecordPath[] { new("stop", layout.StopFile), new("state", layout.FlowFile), new("status", layout.WorkflowStatusFile) };

        var outcome = CommandOutcome.Ok(
            $"run '{layout.Name}' is paused{(handoffs.Count == 0 ? string.Empty : $"; {ReportText.Counted(handoffs.Count, "handoff")} written")}",
            [
                .. said is null ? [] : new[] { said },
                .. handoffs.Select(handoff => $"handoff of {handoff.Instance}, written by the {handoff.By}: {handoff.File}"),
                .. machine.Count == 0 ? [] : new[]
                {
                    $"{ReportText.Counted(machine.Count, "machine step")} still in progress: {string.Join(", ", machine)}; the engine's process ends when {(machine.Count == 1 ? "it has" : "they have")}",
                },
                .. records.Select(record => $"{record.What}: {record.Path}"),
            ]);

        var result = ResultOf(layout, outcome) with { Handoffs = handoffs, Records = records };
        return Ended(layout, PauseCommand, outcome, result, json);
    }

    /// <summary>
    /// What a pause or a stop answers where the engine left before it saw it through - from the run's own state: a
    /// request it never took is taken back, so it reaches no later session; a run paused is paused, whoever paused it;
    /// one stopped by the stop asked is stopped; every other end is said as it is, and nothing was paused or stopped.
    /// </summary>
    private CommandOutcome EngineLeft(OrchestratorLayout layout, string command, string asked, bool json)
    {
        var untaken = _store.TakeStopFile(layout) is not null;
        var flow = SafeRead(() => _store.ReadFlow(layout));
        var status = flow?.Status;
        var records = new FlowRecordPath[] { new("stop", layout.StopFile), new("state", layout.FlowFile), new("report", layout.ReportFile) };
        var how = untaken ? $"its engine ended before it took the {asked}, which was taken back" : $"its engine took the {asked} and left";

        if (command == PauseCommand && flow?.Pause is { CompletedAt: not null } && status == nameof(FlowRunStatus.Paused))
        {
            return Paused(layout, flow, json, $"{how}; the run is paused");
        }

        CommandOutcome outcome;

        if (command == StopCommand && !untaken && status is nameof(FlowRunStatus.Stopped) or nameof(FlowRunStatus.Paused))
        {
            outcome = CommandOutcome.Ok(
                $"run '{layout.Name}' is {status!.ToLower(CultureInfo.InvariantCulture)}",
                [how, $"{ResumeCommand} goes on with it where it stands", .. records.Select(record => $"{record.What}: {record.Path}")]);
        }
        else
        {
            var stands = status switch
            {
                null => "holds no state",
                nameof(FlowRunStatus.Running) => "was left running: its engine has gone without ending it - a crash, or stop-orchestrator --now - and resume-orchestrator goes on with it",
                _ => $"is {status.ToLower(CultureInfo.InvariantCulture)}",
            };

            outcome = CommandOutcome.Refused(
                $"run '{layout.Name}' {stands}; {how}, so nothing was {(asked == "pause" ? "paused" : "stopped")}",
                [.. records.Select(record => $"{record.What}: {record.Path}")]);
        }

        return Ended(layout, command, outcome, ResultOf(layout, outcome) with { Records = records }, json);
    }

    /// <summary>
    /// <c>stop-orchestrator --now</c>: the engine's process ended without asking it - only one of this machine's, only
    /// the process its owner names by its start, and never this one nor one whose tree holds this one - then its owner is
    /// removed and what its steps left running is ended: a contained child's session, a leg's process group. A process that
    /// could not be ended is a failure, said; what is left is what a crash leaves, less those processes.
    /// </summary>
    private async Task<CommandOutcome> EndNowAsync(OrchestratorLayout layout, RunOwner held, bool json, CancellationToken cancellationToken)
    {
        var name = _owner.Named(held);

        CommandOutcome Answer(CommandOutcome outcome) => Ended(layout, StopCommand, outcome, ResultOf(layout, outcome), json);

        var ending = await _identity.EndWhereItStandsAsync(held.Machine, held.ProcessId, held.Stamp, _timings.StopWait, cancellationToken).ConfigureAwait(false);

        if (ending.NothingMoreToDo($"the engine of run '{layout.Name}'", name, "owner", $"{StopCommand} {layout.Name}", _timings.StopWait) is { } nothingMore)
        {
            return Answer(nothingMore);
        }

        // Gone already or ended now, the engine leaves its steps' children to the sweep, which ends what its owner's end left.
        _owner.RemoveGone(layout);
        var ended = (await _children.SweepAsync(layout, StopCommand).ConfigureAwait(false)).Ended;
        IReadOnlyList<string> endedWithIt = ended.Count == 0 ? [] : [$"what its steps left running was ended with it: {EndedChildSessions.Counted(ended)}"];

        if (ending.How == ProcessEnded.AlreadyGone)
        {
            return Answer(CommandOutcome.Ok(
                $"the engine of run '{layout.Name}' ({name}) had already ended; its owner was removed",
                [.. endedWithIt, $"{ResumeCommand} goes on from the records"]));
        }

        return Answer(CommandOutcome.Ok(
            $"ended the engine of run '{layout.Name}' ({name}) where it stood",
            [.. endedWithIt, $"what it left is what a crash leaves; {ResumeCommand} goes on from the records"]));
    }

    /// <summary>A record read for an answer that must not fail for it: null where it is not there or does not read.</summary>
    private static T? SafeRead<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (HarnessException)
        {
            return null;
        }
    }

    /// <summary>A moment as the run's records hold it: to the whole second.</summary>
    private static DateTimeOffset Whole(DateTimeOffset moment) => moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerSecond));
}

/// <summary>Every question of a run as text, the open ones first: what it asked, and what became of it.</summary>
public static class QuestionsText
{
    /// <summary>The lines of <paramref name="questions"/>, open first.</summary>
    public static IEnumerable<string> Of(FlowQuestionsFile questions)
    {
        ArgumentNullException.ThrowIfNull(questions);

        foreach (var question in questions.Questions.OrderBy(entry => entry.State != "open").ThenBy(entry => entry.Id, StringComparer.Ordinal))
        {
            yield return $"question {question.Id} ({question.Kind}, {question.State}): {question.ProblemShown?.Happened ?? question.Kind}";

            if (question.Recommendation is { } said)
            {
                yield return $"  {RecommendationOf(said)}";
            }

            foreach (var option in question.Options)
            {
                yield return $"  {option.Answer}: {option.Does}";
            }

            foreach (var answer in question.Answers)
            {
                yield return $"  answered '{answer.Answer}' by {Who(answer.By)}{(answer.Text is { } given ? $": \"{given}\"" : string.Empty)}";
            }
        }
    }

    /// <summary>
    /// A question's recommendation as the listing says it: what is recommended and why, with who gave it - or, where none
    /// was obtained, why. The report's own saying of it stays the one in <see cref="FlowReports"/>; this is the listing's,
    /// beside the answers a reader may still give.
    /// </summary>
    /// <param name="said">The recommendation, as the question holds it.</param>
    private static string RecommendationOf(FlowRecommendation said)
        => said.State == "given"
            ? $"recommended: '{said.Answer}'{(said.Why is { } why ? $", {why}" : string.Empty)}{(said.By is { } by ? $" (by {by})" : string.Empty)}"
            : said.Why ?? "no recommendation was sought";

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
            _ => by.Who,
        };
}
