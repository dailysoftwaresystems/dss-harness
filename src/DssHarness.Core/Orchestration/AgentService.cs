using System.Runtime.ExceptionServices;
using System.Text.Json;
using DssHarness.Core.Anchors;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using static DssHarness.Core.Orchestration.AgentWorktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>Creating, seeding, refreshing, rebasing, folding and deleting an orchestrator's agents.</summary>
public interface IAgentService : IUseCase
{
    /// <summary>
    /// Creates an agent of an orchestrator: its record, its worktree below the directory named for the orchestrator,
    /// and its seed - the main tree's uncommitted state handed to it, each changed file copied into the worktree and each
    /// deletion made there, every path's digest recorded - unless <paramref name="empty"/>. Refused past the orchestrator's
    /// limit of open agents. Run again for an agent that exists, it records only the session.
    /// </summary>
    Task<CommandOutcome> CreateAsync(string startDirectory, string orchestrator, string agent, string model, bool empty, string? session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Seeds a live agent again with the main tree's uncommitted state, and every path the main tree holds otherwise than
    /// the agent shares it, committed or not: refused where its worktree holds changes of its own, unless
    /// <paramref name="force"/>; <paramref name="empty"/> hands it nothing more, keeping what it was handed before.
    /// </summary>
    Task<CommandOutcome> SeedAsync(string startDirectory, string orchestrator, string agent, bool empty, bool force, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands a live agent every path <paramref name="request"/> weighs - under the paths it names, the anchor registries'
    /// directory where it names none, or anywhere in the tree - that the main tree holds otherwise than the agent shares it,
    /// committed or not, and records them as handed to it, so its fold leaves them out; refused, copying nothing, where the
    /// agent changed or deleted one of them that the request does not leave as it is, by name. A dry run until
    /// <paramref name="apply"/>, which names who holds what it needs. <paramref name="json"/> answers with one document.
    /// </summary>
    Task<CommandOutcome> RefreshAsync(string startDirectory, string orchestrator, string agent, RefreshRequest request, bool apply, CancellationToken cancellationToken = default, bool json = false);

    /// <summary>
    /// Moves a live agent's base to the main tree's HEAD: what the main tree committed since comes into its worktree as git
    /// holds it, and its own changes and what it was handed stay; refused, moving nothing, where it changed a path the main
    /// tree committed a change to since, unless <paramref name="request"/> names that path - to be merged, where a
    /// three-way merge of the two is clean, or as reconciled by hand. A dry run until <paramref name="apply"/>, which names
    /// who holds what it needs; run again after one that stopped part way, it finishes it. <paramref name="json"/> answers
    /// with one document.
    /// </summary>
    Task<CommandOutcome> RebaseAsync(string startDirectory, string orchestrator, string agent, RebaseRequest request, bool apply, CancellationToken cancellationToken = default, bool json = false);

    /// <summary>
    /// Folds a live agent's work into the main tree, then applies the anchor rows it declared anew: every path it changed
    /// or shares with the main tree, and every row, is measured first, and nothing is written while any is refused. A dry
    /// run until <paramref name="apply"/>, which names who holds what it needs. Its worktree is never removed, and what
    /// the fold wrote is recorded as shared: a review can still send it back. <paramref name="allowances"/> is what the
    /// person folding it lets through that the fold otherwise refuses. <paramref name="json"/> answers with one document.
    /// </summary>
    Task<CommandOutcome> FoldAsync(string startDirectory, string orchestrator, string agent, FoldAllowances allowances, bool apply, CancellationToken cancellationToken = default, bool json = false);

    /// <summary>
    /// Deletes an agent: folds what is left of its work and applies its rows - or, where
    /// <paramref name="discardUncommitted"/>, abandons it with nothing folded - keeps its Claude transcripts in its
    /// orchestrator's logs directory and its evidence in its own directory, each proved, closes it, and removes its
    /// worktree and the copies hosts keep of it, never forced; its directory stays as its history. Run again for a closed
    /// agent, it folds nothing and finishes the removal. A dry run until <paramref name="apply"/>, which names who holds
    /// what it needs, a copy of the worktree among it. <paramref name="allowances"/> is what the person deleting it lets
    /// its fold through that it otherwise refuses. <paramref name="json"/> answers with one document.
    /// </summary>
    Task<CommandOutcome> DeleteAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        FoldAllowances allowances,
        bool apply,
        bool discardUncommitted,
        CancellationToken cancellationToken = default,
        bool json = false);

    /// <summary>
    /// Creates an agent, as the request says: the answer carries what its making knows beyond its lines, where its
    /// worktree is and what its seed recorded, as <see cref="AgentCreated"/> facts.
    /// </summary>
    Task<UseCaseResult<AgentCreated>> CreateAsync(AgentCreateRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Brings a live agent that only reads to the main checkout's HEAD - or to the commit the request asks, which its step
    /// names - as one of its steps starts: its tree made where it is not there - a record an older tool wrote names none -
    /// else checked out at that commit, forced and detached, and cleaned of every file git does not track, ignored ones
    /// included, so what the agent wrote there before is gone and the tree is exactly what that commit holds. A commit asked
    /// that names none the repository holds - blank among them - is refused before anything is held, nothing changed. The
    /// answer carries <see cref="AgentReady"/> facts.
    /// </summary>
    Task<UseCaseResult<AgentReady>> ReadyAsync(AgentReadyRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Seeds a live agent again, as the request says: the answer carries what it was handed, as
    /// <see cref="AgentSeeded"/> facts.
    /// </summary>
    Task<UseCaseResult<AgentSeeded>> SeedAsync(AgentSeedRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands a live agent what the request weighs, as the request says: the answer carries
    /// <see cref="AgentVerbFacts"/>, whatever form it is asked in.
    /// </summary>
    Task<UseCaseResult<AgentVerbFacts>> RefreshAsync(RefreshAgentRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves a live agent's base, as the request says: the answer carries <see cref="AgentVerbFacts"/>, whatever form
    /// it is asked in.
    /// </summary>
    Task<UseCaseResult<AgentVerbFacts>> RebaseAsync(RebaseAgentRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Folds a live agent's work into the main tree, as the request says: the answer carries
    /// <see cref="AgentVerbFacts"/>, whatever form it is asked in - what the fold wrote among them, where it wrote.
    /// </summary>
    Task<UseCaseResult<AgentVerbFacts>> FoldAsync(FoldAgentRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an agent, as the request says: the answer carries <see cref="AgentVerbFacts"/>, whatever form it is
    /// asked in - what its last fold wrote among them, where it wrote one.
    /// </summary>
    Task<UseCaseResult<AgentVerbFacts>> DeleteAsync(DeleteAgentRequest request, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IAgentService"/>
/// <remarks>
/// Once a command has written anything - the main tree, an agent's worktree, or an agent's record - it is no longer
/// interrupted, and whatever it meets from there on is answered as a change begun and not finished
/// (<see cref="HarnessExit.Incomplete"/>), saying what is in and how running it again goes on: never as a refusal, which
/// says nothing changed. Each run that reaches an agent's record, or makes one, is a line in its log, refusals included;
/// a dry run is not.
/// </remarks>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="gitClient">Reads both trees' state from git.</param>
/// <param name="fileSystem">Reads and writes both trees and the records.</param>
/// <param name="platform">How paths compare, and whether files have an execute bit.</param>
/// <param name="output">Where the worktree inspection says what it saw.</param>
/// <param name="permissions">Reads a file's execute bit.</param>
/// <param name="worktrees">Makes and removes agents' worktrees.</param>
/// <param name="hostCopies">Removes the copies hosts keep of an agent's worktree, and says which runs hold one.</param>
/// <param name="runLock">Holds the main tree, and an agent's worktree, while they are written.</param>
/// <param name="treeHolders">Says who holds what a dry run's --apply takes, and where each holder's leg stands.</param>
/// <param name="anchorLocator">Where the anchor registries are, which refresh-agent refreshes by default.</param>
/// <param name="anchors">Applies an agent's rows.</param>
/// <param name="sync">Says what a sync of a tree withholds, which the arm registry a command merges into it is judged by.</param>
/// <param name="transcripts">Finds and keeps an agent's Claude transcripts.</param>
/// <param name="store">The records.</param>
/// <param name="log">The logs.</param>
/// <param name="sessions">Ends what an orchestrator's steps left running once their starter has gone - a contained child's session, a leg's process group - first in every command over it.</param>
/// <param name="clock">When things happen.</param>
/// <param name="processContext">This process's current directory, read per call: where a verb was typed, when none is named.</param>
/// <param name="listings">The one reading of the arms registry, which judges a manual lane's closing records where it holds arms.</param>
public sealed class AgentService(
    IHarnessContextLoader contextLoader,
    IGitClient gitClient,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output,
    IFilePermissions permissions,
    IWorktreeService worktrees,
    IHostCopyRemover hostCopies,
    RunLock runLock,
    TreeHolders treeHolders,
    IAnchorRegistryLocator anchorLocator,
    IAnchorRegistryService anchors,
    ISyncService sync,
    ClaudeTranscripts transcripts,
    OrchestrationStore store,
    OrchestrationLog log,
    ChildSessions sessions,
    TimeProvider clock,
    IProcessContext processContext,
    Mutations.ArmListingReader listings) : IAgentService
{
    /// <summary>The command that creates an agent.</summary>
    public const string CreateCommand = "create-agent";

    /// <summary>The command that seeds one again.</summary>
    public const string SeedCommand = "seed-agent";

    /// <summary>The command that refreshes one.</summary>
    public const string RefreshCommand = "refresh-agent";

    /// <summary>The command that moves one's base to the main tree's HEAD.</summary>
    public const string RebaseCommand = "rebase-agent";

    /// <summary>The command that folds one.</summary>
    public const string FoldCommand = "fold-agent";

    /// <summary>The command that deletes one.</summary>
    public const string DeleteCommand = "delete-agent";

    /// <summary>
    /// The option of <see cref="CreateCommand"/> that makes an agent that only reads: the engine's own, for a read-only
    /// reason step.
    /// </summary>
    public const string ReadsOnlyOption = "--reads-only";

    /// <summary>
    /// The option of <see cref="CreateCommand"/> that once made an agent with no worktree, retired since every agent has a
    /// tree of its own: refused, naming <see cref="ReadsOnlyOption"/>, which took its place.
    /// </summary>
    public const string RetiredNoWorktreeOption = "--no-worktree";

    /// <summary>
    /// What a read-only agent's log names the bringing of its tree to the main checkout's HEAD, or to the commit its step
    /// names, by: the type of the one kind
    /// of step that works as such an agent, whose start asks it.
    /// </summary>
    public const string ReadyLine = "reason";

    /// <summary>The refusal of <see cref="RetiredNoWorktreeOption"/>, naming what took its place: a constant, as the option's own name is.</summary>
    public const string RetiredNoWorktree
        = $"{RetiredNoWorktreeOption} is retired: every agent has a tree of its own now, and an agent that only reads is made with "
            + $"{ReadsOnlyOption}, its tree brought to the main checkout's HEAD, or to the commit its step names, as each of its steps starts. Nothing was changed.";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly IFilePermissions _permissions = permissions;
    private readonly IWorktreeService _worktrees = worktrees;
    private readonly IHostCopyRemover _hostCopies = hostCopies;
    private readonly RunLock _runLock = runLock;
    private readonly TreeHolders _treeHolders = treeHolders;
    private readonly IAnchorRegistryLocator _anchorLocator = anchorLocator;
    private readonly IAnchorRegistryService _anchors = anchors;
    private readonly ISyncService _sync = sync;
    private readonly ClaudeTranscripts _transcripts = transcripts;
    private readonly OrchestrationStore _store = store;
    private readonly OrchestrationLog _log = log;
    private readonly ChildSessions _sessions = sessions;
    private readonly TimeProvider _clock = clock;
    private readonly IProcessContext _processContext = processContext;
    private readonly Mutations.ArmListingReader _listings = listings;
    private readonly AgentFold _fold = new(gitClient, fileSystem, permissions, platform);
    private readonly AgentEvidence _evidence = new(fileSystem, platform);

    public Task<CommandOutcome> CreateAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        string model,
        bool empty,
        string? session,
        CancellationToken cancellationToken = default)
        => CreateAsync(startDirectory, orchestrator, agent, model, empty, session, readsOnly: false, cancellationToken);

    /// <summary>
    /// Creates an agent, of either kind: with a worktree of its own whose work is folded, or - where
    /// <paramref name="readsOnly"/> is set - one that only reads, which the engine makes for a read-only reason step and
    /// nothing else does: a tree of its own as well, made by the same making, at the main checkout's HEAD, for the step
    /// attempt <paramref name="readiedFor"/> names where it names one.
    /// </summary>
    private async Task<CommandOutcome> CreateAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        string model,
        bool empty,
        string? session,
        bool readsOnly,
        CancellationToken cancellationToken,
        AgentReadiedFor? readiedFor = null)
    {
        if (readsOnly && empty)
        {
            return CommandOutcome.Usage(
                "--empty hands an agent's worktree nothing of the main tree's uncommitted state, and an agent made with "
                + $"{ReadsOnlyOption} is handed none: its tree is the main checkout's HEAD. Give one or the other. Nothing was changed.");
        }

        // An agent that only reads records no session, and deleting it looks for no transcript: the engine, which alone
        // makes one, hands it none.
        if (readsOnly && session is not null)
        {
            return CommandOutcome.Usage(
                "--session records the Claude session whose transcripts delete-agent keeps, and an agent made with "
                + $"{ReadsOnlyOption} records none, so deleting it looks for none. Give one or the other. Nothing was changed.");
        }

        if ((Shape(orchestrator, agent) ?? OrchestrationRules.ModelProblem(model) ?? OrchestrationRules.SessionProblem(session)) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var (context, layout, _) = await OrchestratorAsync(startDirectory, orchestrator, CreateCommand, cancellationToken).ConfigureAwait(false);

        if (!WorktreeName.Validate(agent, context.Config.Worktrees.MaxNameLength).TryGetName(out _, out var length))
        {
            return CommandOutcome.Usage(length);
        }

        if (_store.ReadAgent(layout, agent) is { } existing)
        {
            return Again(layout, existing, model, empty, session, readsOnly);
        }

        var main = context.Layout.MainCheckoutRoot;
        var address = WorktreeAddress.Nested(orchestrator, agent);

        // git's worktrees are not listed for an agent that only reads: it counts against no limit, its tree being scratch.
        IReadOnlyList<WorktreeListing> listed = readsOnly
            ? []
            : await _worktrees.ListAsync(main, cancellationToken).ConfigureAwait(false);
        var now = _clock.GetUtcNow();

        // Counted and taken in one step, under the orchestrator's own lock, from its record as it is then: two agents made
        // together can never both take its last place, and an orchestrator deleted meanwhile is never given an agent.
        var refused = _store.Exclusively(layout, () =>
        {
            if (_store.ReadOrchestrator(layout) is not { } current)
            {
                return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(orchestrator));
            }

            if (_fileSystem.DirectoryExists(layout.AgentDirectory(agent)))
            {
                // The run itself places a step's records under the agent the engine named for it before the agent is
                // made - the name is written before the record that says the step runs, and the making is the step
                // runner's - so a directory that holds only what a run keeps there (its steps, the agent's work and
                // plans) is the engine's own placement, and the agent is made in it. Anything else in it is unknown,
                // and refused as one.
                var unknown = _fileSystem.EnumerateDirectories(layout.AgentDirectory(agent))
                    .Select(directory => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)))
                    .Where(name => name is not (OrchestratorLayout.StepsDirectoryName or OrchestratorLayout.WorkDirectoryName or OrchestratorLayout.PlansDirectoryName))
                    .Concat(_fileSystem.EnumerateFiles(layout.AgentDirectory(agent), recursive: false).Select(file => Path.GetFileName(file)))
                    .ToList();

                if (unknown.Count > 0)
                {
                    return CommandOutcome.Refused($"'{layout.AgentDirectory(agent)}' is there already, and no record in it names an agent. Nothing was created.");
                }
            }

            if (readsOnly)
            {
                // Its two directories - which every agent gets outside its tree, and nothing a re-run refuses, being not
                // its own directory - and its record, naming the tree it is given: nothing is handed over and nothing
                // held, and it counts against no limit, the limit being a limit on the worktrees whose work is folded.
                // Its tree is made below, by the making every agent's is made by, once the record says whose it is.
                _fileSystem.CreateDirectory(layout.WorkDirectory(agent));
                _fileSystem.CreateDirectory(layout.PlansDirectory(agent));

                _store.WriteAgent(layout, new AgentRecord
                {
                    Kind = AgentRecord.KindName,
                    Name = agent,
                    Orchestrator = orchestrator,
                    Model = model,
                    CreatedAt = now,
                    Access = AgentRecord.AccessRead,
                    Worktree = address.Name,
                    Tree = AgentRecord.TreeRepository,
                    WorktreesRoot = PathPatterns.Normalize(context.Config.Worktrees.Root),
                    State = AgentStates.Live,
                });

                return null;
            }

            var open = OrchestrationRules.OpenAgents(orchestrator, _store.Agents(layout), listed.Select(worktree => worktree.Name));

            if (open.Count >= current.Parallel)
            {
                return CommandOutcome.Refused(
                    $"Orchestrator '{orchestrator}' already has {ReportText.Counted(open.Count, "open agent")}, its limit: {string.Join(", ", open)}. "
                    + $"Delete one with {OrchestrationReports.DeleteAgentLine(orchestrator, "<agent>")}, or raise the limit with "
                    + $"{OrchestrationReports.Line(OrchestratorService.CreateCommand, orchestrator, "--model", current.Model, "--parallel", "<n>")}. Nothing was created.");
            }

            _store.WriteAgent(layout, new AgentRecord
            {
                Kind = AgentRecord.KindName,
                Name = agent,
                Orchestrator = orchestrator,
                Model = model,
                CreatedAt = now,
                Worktree = address.Name,
                Tree = AgentRecord.TreeRepository,
                WorktreesRoot = PathPatterns.Normalize(context.Config.Worktrees.Root),
                Session = session,
                State = AgentStates.Live,
                ChangesKept = true,
            });

            return null;
        });

        if (refused is not null)
        {
            return _store.ReadOrchestrator(layout) is null ? refused : _log.Record(layout, orchestrator, CreateCommand, refused);
        }

        if (readsOnly)
        {
            // Its record and its two directories are written, and its tree is made as the start of each of its steps makes
            // one that is not there: by the one making of every agent's tree, at the main checkout's HEAD. The log line is
            // the last of it.
            var made = await ReadyTreeAsync(context, layout, _store.ReadAgent(layout, agent)!, CreateCommand, commit: null, asked: null, readiedFor, cancellationToken).ConfigureAwait(false);

            if (made.Facts is not AgentReady ready)
            {
                // The record stays, live: an agent that only reads holds nothing but records and its tree, and the start of
                // its next step makes a tree that is not there.
                return _log.Record(layout, agent, CreateCommand, CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Agent '{agent}' of '{orchestrator}' was created to only read, and its tree could not be made: {made.Message.TrimEnd('.')}. "
                    + $"Its record is kept: the start of its next step makes the tree, and {OrchestrationReports.DeleteAgentLine(orchestrator, agent)} deletes it.",
                    [$"record {layout.AgentRecordFile(agent)}", .. made.Details ?? []]));
            }

            return _log.Record(layout, agent, CreateCommand, CommandOutcome.Ok(
                $"Agent '{agent}' of '{orchestrator}' was created to only read: its tree is the main checkout's HEAD, brought there again - or to the commit its step names - as each of its "
                + $"steps starts, and nothing it writes there or in '{layout.WorkDirectory(agent)}' is ever folded",
                [$"record {layout.AgentRecordFile(agent)}", ready.Tree, $"base {OrchestrationReports.Base(ready.Commit)}", layout.WorkDirectory(agent), layout.PlansDirectory(agent)]));
        }

        // Until its worktree is made, the agent's directory holds only its place, which every way out before then gives
        // back - a refusal, an interruption, or a hand-over refused - and none after, when the worktree is there.
        Hold hold;
        Handable handable;

        try
        {
            // Seeding reads the main tree, which a fold writes: held while the worktree is made and handed what it is
            // handed, so the seed is one moment of it.
            hold = await HoldAsync(context.Layout, CreateCommand, met: null, cancellationToken, main).ConfigureAwait(false);

            if (hold.Refusal is { } held)
            {
                return _log.Record(layout, orchestrator, CreateCommand, GiveBack(layout, agent, held));
            }

            IReadOnlyList<SubmodulePath> inSubmodules;

            try
            {
                // What it is to be handed is checked before its worktree is made: a hand-over refused leaves nothing behind -
                // one into a submodule the worktree made from the main tree's HEAD would record among it.
                handable = empty ? Handable.None : await _fold.HandableAsync(main, Floor(context), within: null, cancellationToken).ConfigureAwait(false);
                inSubmodules = await _fold.InSubmodulesAsync(main, [.. handable.Deletions, .. handable.Files], "HEAD", cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await hold.Handles.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            if (inSubmodules.Count > 0)
            {
                await hold.Handles.DisposeAsync().ConfigureAwait(false);

                return _log.Record(
                    layout,
                    orchestrator,
                    CreateCommand,
                    GiveBack(layout, agent, InSubmodules("Creating", agent, orchestrator, inSubmodules, "commit them in the main tree first, or create it with --empty", "Nothing was created.")));
            }
        }
        catch
        {
            if (GiveBack(layout, agent) is { } left)
            {
                _output.Warn(CreateCommand, left);
            }

            throw;
        }

        await using (hold.Handles)
        {
            // Never interrupted from here: git killed part way through making a worktree leaves one half made, still
            // registered, and never cleaned up after.
            var created = await _worktrees.CreateAtAsync(main, address, CancellationToken.None).ConfigureAwait(false);

            if (!created.Succeeded)
            {
                return _log.Record(layout, orchestrator, CreateCommand, GiveBack(layout, agent, created.Outcome with { Message = $"{created.Outcome.Message.TrimEnd('.')}. No agent was created." }));
            }

            return _log.Record(layout, agent, CreateCommand, await FinishMakingAsync(context, layout, agent, created, handable, empty, session).ConfigureAwait(false));
        }
    }

    /// <summary>Gives back the place taken for an agent whose worktree was never made; why it could not be, beside <paramref name="outcome"/>.</summary>
    private CommandOutcome GiveBack(OrchestratorLayout layout, string agent, CommandOutcome outcome)
        => GiveBack(layout, agent) is { } left ? outcome with { Details = [.. outcome.Details ?? [], left] } : outcome;

    /// <summary>Gives back the place taken for an agent whose worktree was never made; why it could not be, or null.</summary>
    private string? GiveBack(OrchestratorLayout layout, string agent)
    {
        try
        {
            _fileSystem.DeleteDirectory(layout.AgentDirectory(agent));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"the place taken for agent '{agent}', '{layout.AgentDirectory(agent)}', could not be given back: {ex.Message.TrimEnd('.')}. Delete it by hand.";
        }
    }

    /// <summary>
    /// What makes an agent whose worktree now exists whole: its base, its directories and its seed - never interrupted, and
    /// never stopping part way without saying what it made, where its records are, and how to finish.
    /// </summary>
    private async Task<CommandOutcome> FinishMakingAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        string agent,
        WorktreeOutcome created,
        Handable handable,
        bool empty,
        string? session)
    {
        var orchestrator = layout.Name;
        var what = $"Agent '{agent}' of '{orchestrator}' was created at '{created.Path}'";
        var based = false;

        // Each exit names its records as they stand then: the seed and the bytes kept beside it where they were written.
        string[] Named() => [$"record {layout.AgentRecordFile(agent)}", .. SeedRecords(layout, agent)];

        try
        {
            if (created.BaseCommit is not { } baseCommit)
            {
                return CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"{what}, and the commit its worktree was made from cannot be read, so nothing of it can be measured. "
                    + $"{OrchestrationReports.DeleteAgentLine(orchestrator, agent, "--apply --discard-uncommitted")} drops it.",
                    Named());
            }

            _store.UpdateAgent(layout, agent, current => current with { Base = baseCommit });
            based = true;
            _fileSystem.CreateDirectory(layout.WorkDirectory(agent));
            _fileSystem.CreateDirectory(layout.PlansDirectory(agent));
            _fileSystem.CreateDirectory(layout.RowsDirectory(agent));

            var ledger = Ledger(layout, agent, new SeedRecord { SeededAt = _clock.GetUtcNow(), Empty = empty, Paths = [] });
            var (handed, stopped) = await _fold.HandAsync(context.Layout.MainCheckoutRoot, created.Path, handable, ledger, held: null, CancellationToken.None).ConfigureAwait(false);

            // A hand-over that stopped is recorded as one, so the agent is never taken as whole with part of what it was to
            // be handed: every command that meets it says its making did not finish, until a seed finishes it.
            var (seed, notes) = WriteSeed(layout, agent, ledger, handOverStopped: stopped is not null);

            if (stopped is not null)
            {
                return CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"{what}, and handing it the main tree's uncommitted state stopped after {handed} of {ReportText.Counted(handable.Count, "path")}: {stopped}. "
                    + $"Its seed records the {handed} it was handed. {Remedy(orchestrator, agent, based)}",
                    [.. notes, .. Named()]);
            }

            return CommandOutcome.Ok(
                $"created agent '{agent}' of orchestrator '{orchestrator}'",
                [
                    created.Path,
                    $"base {OrchestrationReports.Base(baseCommit)}",
                    seed.Empty ? "handed nothing, as asked" : $"handed {ReportText.Counted(handed, "path")} of the main tree's uncommitted state",
                    .. NotHanded(handable),
                    .. notes,
                    .. Named(),
                    $"plans {layout.PlansDirectory(agent)}",
                    $"work {layout.WorkDirectory(agent)}",
                    $"rows {layout.RowsDirectory(agent)}",
                ])
                with
            {
                // What the making knows beyond its lines rides it: where the worktree is, what it was made from and handed.
                Facts = new AgentCreated(orchestrator, agent, created.Path, baseCommit, empty, session),
            };
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            return CommandOutcome.Failed(
                HarnessExit.Incomplete,
                $"{what}, and making it did not finish: {ex.Message.TrimEnd('.')}. {Remedy(orchestrator, agent, based)}",
                Named());
        }
    }

    /// <summary>How an agent whose making stopped part way is finished, or dropped: seeding needs the base its worktree records.</summary>
    private static string Remedy(string orchestrator, string agent, bool based)
        => based
            ? $"{OrchestrationReports.Line(SeedCommand, orchestrator, agent, "--force")} finishes it once that is dealt with, and "
                + $"{OrchestrationReports.DeleteAgentLine(orchestrator, agent, "--apply --discard-uncommitted")} drops it."
            : $"{OrchestrationReports.DeleteAgentLine(orchestrator, agent, "--apply --discard-uncommitted")} drops it; nothing else can finish it, "
                + "since its record names no commit its worktree was made from.";

    /// <summary>
    /// What running create-agent again does: records the session, and nothing else - and nothing at all for an agent that
    /// only reads, which records none, and whose tree the start of each of its steps brings to the main checkout's HEAD, or to
    /// the commit the step names.
    /// </summary>
    private CommandOutcome Again(OrchestratorLayout layout, AgentRecord existing, string model, bool empty, string? session, bool readsOnly)
    {
        if (existing.State == AgentStates.Deleted)
        {
            return CommandOutcome.Refused(
                $"{Agent(existing)} was deleted at {OrchestrationReports.Moment(existing.DeletedAt!.Value)}, and its directory is kept as its history: "
                + "an agent's name is never used twice. Choose another name.");
        }

        // A closed agent's removal began: it is never made or seeded again, and only deleting it again is open.
        if (existing.State == AgentStates.Closed)
        {
            return CommandOutcome.Refused(
                $"{Agent(existing)} is closed and its worktree's removal began, so it is never made again: "
                + $"{OrchestrationReports.DeleteAgentLine(existing.Orchestrator, existing.Name)} finishes the removal, and an agent's name is "
                + "never used twice. Nothing was changed.");
        }

        // The two kinds of agent are two agents: the option that makes one is never the one that answers for the other.
        if (readsOnly && !existing.Reads)
        {
            return CommandOutcome.Refused($"{Agent(existing)} has a worktree whose work is folded: an agent that only reads is another agent. Nothing was changed.");
        }

        if (!readsOnly && existing.Reads)
        {
            return CommandOutcome.Refused($"{Agent(existing)} only reads: an agent whose work is folded is another agent. Nothing was changed.");
        }

        // One that only reads records no session, so run again there is nothing create-agent records of it: no session
        // reaches here beside --reads-only.
        if (!string.Equals(existing.Model, model, StringComparison.Ordinal) || empty)
        {
            return CommandOutcome.Refused(
                $"{Agent(existing)} exists, created for model '{existing.Model}'. "
                + (existing.Reads
                    ? "Run again, create-agent changes nothing of an agent that only reads. Nothing was changed."
                    : $"Run again, create-agent records only a session (--session); {OrchestrationReports.Line(SeedCommand, existing.Orchestrator, existing.Name)} "
                        + "seeds it again. Nothing was changed."));
        }

        // An agent whose making stopped part way is said to be one, never "already as asked"; one that only reads has no
        // making that can stop part way: where its tree is not there, its next step's start makes it.
        if (!existing.Reads && existing.State == AgentStates.Live && MakingUnfinished(existing, _store.ReadSeed(layout, existing.Name)) is { } unfinished)
        {
            return CommandOutcome.Refused($"{Agent(existing)} exists, and making it did not finish: {unfinished}.");
        }

        if (session is null || session == existing.Session)
        {
            return CommandOutcome.Ok($"{Lower(Agent(existing))} is already as asked", [$"record {layout.AgentRecordFile(existing.Name)}"]);
        }

        _store.UpdateAgent(layout, existing.Name, current => current with { Session = session });

        return _log.Record(layout, existing.Name, CreateCommand, CommandOutcome.Ok(
            $"{Lower(Agent(existing))} now records session {session}",
            [$"record {layout.AgentRecordFile(existing.Name)}"]));
    }

    public async Task<CommandOutcome> SeedAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        bool empty,
        bool force,
        CancellationToken cancellationToken = default)
    {
        if (Shape(orchestrator, agent) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var at = await LiveAgentAsync(startDirectory, orchestrator, agent, SeedCommand, cancellationToken).ConfigureAwait(false);

        if (at.Refusal is { } refusal)
        {
            return refusal;
        }

        var met = new HoldersMet();
        var outcome = await SeedLiveAsync(at, empty, force, met, cancellationToken).ConfigureAwait(false);

        return Recorded(at.Layout!, agent, SeedCommand, outcome, met);
    }

    /// <summary>Seeding a live agent again, once it is found.</summary>
    private async Task<CommandOutcome> SeedLiveAsync(AgentAt at, bool empty, bool force, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (at.Context!, at.Layout!, at.Record!, at.Path!);
        var main = context.Layout.MainCheckoutRoot;
        var previous = _store.ReadSeed(layout, record.Name);
        var unseeded = new SeedRecord { SeededAt = _clock.GetUtcNow(), Empty = empty, Paths = [] };
        Handable handable;
        IReadOnlyDictionary<string, FileIdentity?> holding;
        IReadOnlyList<string> taken = [];

        // What it is handed is weighed against its base: never while a move of that base stands part way, or with its HEAD
        // elsewhere.
        if (record.Base is not null && await OffBaseAsync(main, record, path, cancellationToken).ConfigureAwait(false) is { } off)
        {
            return off.Refusal;
        }

        try
        {
            // Seeding overwrites by path, and an agent never reads again a file it believes it owns: seeded while it works,
            // it would go on over files replaced under it. So a worktree with changes of its own is refused, unless forced;
            // a copy it was handed and left alone is not its own.
            if (!empty && !force)
            {
                var own = await _fold.OwnAsync(path, previous, Floor(context), cancellationToken).ConfigureAwait(false);

                if (own.Count > 0)
                {
                    return CommandOutcome.Refused(
                        $"{Agent(record)} already holds {ReportText.Counted(own.Count, "changed path")} of its own - {Names.All(own)} - and seeding it now would overwrite "
                        + "them. Seed an agent before it starts; --empty hands it nothing more, and --force seeds it anyway.");
                }
            }

            // Every path is checked before any is copied: the main tree's uncommitted state, and every path it holds otherwise
            // than the agent shares it - committed since its base, or moved since it was handed.
            handable = empty
                ? Handable.None
                : await _fold.MovedAsync(main, record.Base!, previous ?? unseeded, Floor(context), within: null, everyUncommitted: true, cancellationToken).ConfigureAwait(false);

            // Forced or not: what it holds there is either written through, out of its worktree, or stops the hand-over.
            if (_fold.InTheWayOfHanding(path, handable) is { Count: > 0 } inTheWay)
            {
                return InTheWay("Seeding", record, inTheWay);
            }

            if (await _fold.InSubmodulesAsync(path, [.. handable.Deletions, .. handable.Files], commit: null, cancellationToken).ConfigureAwait(false) is { Count: > 0 } inSubmodules)
            {
                return InSubmodules("Seeding", record.Name, record.Orchestrator, inSubmodules, ByRebasing, NothingWritten);
            }

            // Forced or not, what it is written over is what was weighed here: a file its session writes meanwhile stops it.
            holding = await _fold.HoldingAsync(path, [.. handable.Deletions, .. handable.Files], cancellationToken).ConfigureAwait(false);

            // What it is handed over of the agent's own change, which only a fold's weighing tells whole - of a run's agent
            // alone, and never of one whose making this finishes, which has not worked yet. Where that cannot be weighed, any
            // of it may be the agent's own, and it is handed all the same.
            if (handable.Count > 0 && previous is not null && MakingUnfinished(record, previous) is null && _fileSystem.FileExists(layout.FlowFile))
            {
                taken = [.. handable.Files, .. handable.Deletions];

                try
                {
                    var weighed = await _fold.MeasureAsync(
                        main,
                        path,
                        record.Base!,
                        previous,
                        [],
                        TwoChangePolicy.Of(context, []),
                        changes: null,
                        Floor(context),
                        cancellationToken).ConfigureAwait(false);

                    taken = [.. weighed.Own.Select(own => own.Path).Intersect(taken, StringComparer.Ordinal)];
                }
                catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
                {
                    // Weighed for what is recorded alone: a seed asked for nothing of it.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CommandOutcome.Failed(HarnessExit.CommandFailed, $"{Agent(record)} was not seeded: what it or the main tree holds cannot be read - {ex.Message.TrimEnd('.')}. Nothing was written.");
        }

        // The agent's worktree is held too: a leg building in it would be building what is being replaced.
        var hold = await HoldAsync(context.Layout, SeedCommand, met, cancellationToken, main, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // What it was handed before stays recorded until it is handed again; handed nothing more, it keeps all of it. A
            // seed that finishes finishes a making's hand-over that stopped; one that stops again leaves it unfinished.
            var start = (previous ?? unseeded) with
            {
                SeededAt = _clock.GetUtcNow(),
                Empty = empty && previous?.Weighed.Any() != true,
                HandOverStopped = null,
            };
            int handed;
            string? stopped;
            IReadOnlyList<string> notes;

            TakenByHand(layout, record.Name, taken, met);

            try
            {
                var ledger = Ledger(layout, record.Name, start);
                (handed, stopped) = await _fold.HandAsync(main, path, handable, ledger, holding, CancellationToken.None).ConfigureAwait(false);
                (_, notes) = WriteSeed(layout, record.Name, ledger, handOverStopped: stopped is not null && previous?.HandOverStopped is true);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Seeding {Lower(Agent(record))} copied what it could and could not record it: {ex.Message.TrimEnd('.')}. Its worktree may hold "
                    + $"copies its seed does not name; run {OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name, "--force")} again once that is dealt with.",
                    SeedRecords(layout, record.Name));
            }

            if (stopped is not null)
            {
                return CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Seeding {Lower(Agent(record))} stopped after {handed} of {ReportText.Counted(handable.Count, "path")}: {stopped}. Its seed records what it was handed; "
                    + $"run {OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name, "--force")} again once that is dealt with.",
                    [.. notes, .. SeedRecords(layout, record.Name)]);
            }

            if (empty)
            {
                return CommandOutcome.Ok(
                    previous is { } before && before.Weighed.Any()
                        ? $"seeded {Lower(Agent(record))} with nothing more, as asked: what it was handed before stays recorded"
                        : $"seeded {Lower(Agent(record))} with nothing, as asked",
                    [.. await BehindAsync(main, record).ConfigureAwait(false), .. notes, .. SeedRecords(layout, record.Name)])
                    with { Facts = new AgentSeeded(record.Orchestrator, record.Name, Empty: true, Handed: 0) };
            }

            return CommandOutcome.Ok(
                $"seeded {Lower(Agent(record))} with {ReportText.Counted(handed, "path")}",
                [.. NotHanded(handable), .. await BehindAsync(main, record).ConfigureAwait(false), .. notes, .. SeedRecords(layout, record.Name)])
                with { Facts = new AgentSeeded(record.Orchestrator, record.Name, Empty: false, Handed: handed) };
        }
    }

    /// <summary>
    /// Said where the agent's base is not the main tree's HEAD: what the main tree committed since reaches it only as copies
    /// it is handed, until rebase-agent moves its base there. Never a failure where it cannot be told, since what it reports
    /// on is written.
    /// </summary>
    private async Task<IEnumerable<string>> BehindAsync(string main, AgentRecord record)
    {
        try
        {
            var head = await _gitClient.ResolveCommitAsync(main, "HEAD", CancellationToken.None).ConfigureAwait(false);

            return head is null || head == record.Base
                ? []
                : [$"its base {OrchestrationReports.Base(record.Base)} is not the main tree's HEAD {OrchestrationReports.Base(head)}: what the main tree "
                    + $"committed since reaches it as copies it is handed; {OrchestrationReports.Line(RebaseCommand, record.Orchestrator, record.Name, "--apply")} "
                    + "moves its base there"];
        }
        catch (HarnessException ex)
        {
            return [$"whether the main tree's HEAD is still its base cannot be told: {ex.Message.TrimEnd('.')}"];
        }
    }

    public Task<CommandOutcome> RefreshAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        RefreshRequest request,
        bool apply,
        CancellationToken cancellationToken = default,
        bool json = false)
        => RefreshAskedAsync(startDirectory, orchestrator, agent, request, own: null, apply, json, cancellationToken);

    /// <summary>
    /// Refreshing an agent, its <c>--apply</c> held to what a step of a run told before it (<paramref name="own"/>,
    /// <see cref="RefreshAgentRequest.Told"/>).
    /// </summary>
    private async Task<CommandOutcome> RefreshAskedAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        RefreshRequest request,
        AgentOwnTold? own,
        bool apply,
        bool json,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if ((Shape(orchestrator, agent) ?? request.Problem()) is { } shape)
        {
            return Answered(CommandOutcome.Usage(shape), json);
        }

        var at = await LiveAgentAsync(startDirectory, orchestrator, agent, RefreshCommand, cancellationToken).ConfigureAwait(false);

        if (at.Refusal is { } refusal)
        {
            return Answered(refusal, json);
        }

        var met = new HoldersMet();
        var outcome = await RefreshLiveAsync(at, request, own, apply, json, met, cancellationToken).ConfigureAwait(false);
        var answered = apply ? Recorded(at.Layout!, agent, RefreshCommand, outcome, met) : outcome;

        // Asked for one document, what the live agent answered brings one: the dry run's own exits bring theirs, and the
        // rest - an --apply's, and a refusal met there before anything was weighed - say what the code alone says, save an
        // --apply refused at its hold, which names the run it met. A usage error or a refusal returned above, before the
        // agent was found, brings the same document, empty, as the command's plumbing answers every exit that brings
        // none - and its facts, which say as much.
        return Answered(answered, apply, json, met);
    }

    /// <summary>Refreshing a live agent, once it is found.</summary>
    private async Task<CommandOutcome> RefreshLiveAsync(AgentAt at, RefreshRequest request, AgentOwnTold? own, bool apply, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (at.Context!, at.Layout!, at.Record!, at.Path!);
        var floor = Floor(context);
        var main = context.Layout.MainCheckoutRoot;

        // What its plan names, once it is measured: carried by every answer after, its dry run's and its --apply's.
        AgentPlanned? planned = null;

        // Who holds what this command's --apply takes, named on every exit a dry run makes, refused or not: the refusal a
        // dry run is refused with, and the failure it meets, keep their own words and gain the holders' lines.
        CommandOutcome RefusedInDry(CommandOutcome refused)
            => !apply ? Dry(json, context.Layout, RefreshCommand, refused, RequestStanding.Refused, new Typed([], [], planned), main, path) : refused;

        var seed = _store.ReadSeed(layout, record.Name);

        if (seed is null || MakingUnfinished(record, seed) is not null)
        {
            return RefusedInDry(CommandOutcome.Refused($"{Agent(record)} is not whole - making it stopped part way: {MakingUnfinished(record, seed)}."));
        }

        // What it is handed is weighed against its base: never while a move of that base stands part way, or with its HEAD
        // elsewhere.
        if (await OffBaseAsync(main, record, path, cancellationToken).ConfigureAwait(false) is { } off)
        {
            return RefusedInDry(off.Refusal);
        }

        // Every path the main tree moved, off the floor, where all are asked for: no prefix names them.
        IReadOnlyList<string>? prefixes = request.All
            ? null
            : request.Paths.Count > 0 ? [.. request.Paths.Select(PathPatterns.Normalize)] : await RegistryDirectoriesAsync(context, cancellationToken).ConfigureAwait(false);

        if (prefixes?.FirstOrDefault(prefix => TreeFloor.Covers(floor, prefix)) is { } floored)
        {
            return RefusedInDry(CommandOutcome.Usage($"'{floored}' is never handed to an agent: {string.Join(", ", floor)} stay in their own tree."));
        }

        var under = prefixes is null ? string.Empty : $" under {string.Join(", ", prefixes)}";
        var except = request.Except.Select(PathPatterns.Normalize).ToHashSet(StringComparer.Ordinal);
        var stale = request.Stale.Select(PathPatterns.Normalize).ToHashSet(StringComparer.Ordinal);
        var policy = TwoChangePolicy.Of(context, request.Merge);

        if (policy.NamedNeverMerged().ToList() is { Count: > 0 } never)
        {
            return RefusedInDry(CommandOutcome.Refused($"{string.Join("; ", never.Select(named => named.Why))}. Nothing was copied."));
        }

        // The line that asks for this refresh again, with everything it was asked: its paths or --all, and each path left
        // as the agent changed it. Said bare, it asked for another refresh - of the registries' directory alone, and
        // refused over the very changes this one was told to leave.
        var again = OrchestrationReports.Line(RefreshCommand, record.Orchestrator, record.Name, request.Arguments(), "--apply");

        var (weighed, stop) = await WeighedAsync(cancellationToken).ConfigureAwait(false);

        if (stop is not null)
        {
            return stop;
        }

        if (weighed!.Nothing)
        {
            return CommandOutcome.Ok(weighed.Holds, weighed.Lines);
        }

        if (!apply)
        {
            return Dry(
                json,
                context.Layout,
                RefreshCommand,
                CommandOutcome.Ok(
                    (weighed.All.Count, weighed.Merges.Count) switch
                    {
                        (0, 0) => $"{weighed.Holds}; {weighed.Alike} of them {(weighed.Alike == 1 ? "is" : "are")} not recorded as shared yet: pass --apply to record them",
                        (0, _) => $"dry run: {weighed.Merging}{(weighed.Alike == 0 ? string.Empty : $", and {weighed.Alike} recorded as shared")}; pass --apply to write them",
                        _ => $"dry run: {ReportText.Counted(weighed.All.Count, "path")} would be refreshed into {Lower(Agent(record))}"
                            + $"{(weighed.Alike == 0 ? string.Empty : $", and {weighed.Alike} recorded as shared")}"
                            + $"{(weighed.Merges.Count == 0 ? string.Empty : $", and {weighed.Merges.Count} merged into its worktree as its own change")}; pass --apply to hand them over",
                    },
                    weighed.Lines),
                RequestStanding.Sound,
                new Typed([], [], planned),
                main,
                path);
        }

        // The agent's worktree is held too: a leg building in it would be building what is being replaced.
        var hold = await HoldAsync(context.Layout, RefreshCommand, met, cancellationToken, main, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // The tree's lock for the refresh's apply too: the hand-over reads what a side-task writes, and the merge writes
            // what it writes, so neither meets the other part way. Weighed again under it, so what is handed and merged is
            // what was weighed, and what its answer names.
            using var tree = await TreeAsync(main, met, cancellationToken).ConfigureAwait(false);

            (weighed, stop) = await WeighedAsync(cancellationToken).ConfigureAwait(false);

            if (stop is not null)
            {
                return stop;
            }

            if (weighed!.Nothing)
            {
                return CommandOutcome.Ok(weighed.Holds, weighed.Lines);
            }

            var (plan, all, merges, alike) = (weighed.Plan, weighed.All, weighed.Merges, weighed.Alike);
            int handed;
            var merged = 0;
            string? stopped;
            IReadOnlyList<string> notes;

            if (await TakingInAsync(layout, record, path, planned!, own, "refreshed", met, cancellationToken).ConfigureAwait(false) is { } unexpected)
            {
                return unexpected;
            }

            try
            {
                var ledger = Ledger(layout, record.Name, seed);
                await _fold.AlikeAsync(path, plan, ledger).ConfigureAwait(false);
                (handed, stopped) = await _fold.HandAsync(main, path, plan.Handed, ledger, plan.Held, CancellationToken.None).ConfigureAwait(false);

                // Each merge once everything else is handed: a merge stopped part way leaves the paths handed recorded.
                if (stopped is null)
                {
                    (merged, stopped) = await _fold.MergeRefreshAsync(main, plan, ledger).ConfigureAwait(false);
                }

                (_, notes) = WriteSeed(layout, record.Name, ledger);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Refreshing {Lower(Agent(record))} handed over what it could and could not record it: {ex.Message.TrimEnd('.')}. Run "
                    + $"{again} again once that is dealt with.",
                    SeedRecords(layout, record.Name));
            }

            var recorded = alike == 0 ? string.Empty : $", and recorded {alike} it already held as the main tree does";

            return stopped is not null
                ? CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Refreshing {Lower(Agent(record))} stopped after {handed} of {ReportText.Counted(all.Count, "path")}"
                    + $"{(merges.Count == 0 ? string.Empty : $" and merging {merged} of {merges.Count}")}: {stopped}. Its seed records the {handed} handed"
                    + $"{(merges.Count == 0 ? string.Empty : $", the {merged} merged")}"
                    + $"{(alike == 0 ? string.Empty : $" and the {alike} it already held as the main tree does")}; run {again} again once that is dealt with.",
                    [.. notes, .. SeedRecords(layout, record.Name)])
                : CommandOutcome.Ok(
                    (all.Count, merges.Count) switch
                    {
                        (0, 0) => $"{weighed.Holds}, and recorded {alike} of them as shared",
                        (0, _) => $"{weighed.Merging}{recorded}",
                        _ => $"refreshed {ReportText.Counted(all.Count, "path")} into {Lower(Agent(record))}, recorded as handed to it, so its fold leaves them out"
                            + $"{recorded}{(merges.Count == 0 ? string.Empty : $", and merged {merges.Count} into its worktree as its own change")}",
                    },
                    [.. weighed.Lines, .. notes, .. SeedRecords(layout, record.Name)]);
        }

        // What the refresh would hand and merge, and what its answer says of it; or why it cannot, as the answer it stops
        // with: measured, nothing written. An --apply weighs it again under its holds and the tree's lock.
        async Task<(RefreshWeighed? Weighed, CommandOutcome? Stop)> WeighedAsync(CancellationToken token)
        {
            RefreshPlan plan;

            try
            {
                plan = await _fold.MeasureRefreshAsync(
                    main,
                    path,
                    record.Base!,
                    seed,
                    floor,
                    prefixes,
                    except,
                    stale,
                    policy,
                    Changes(context, layout, record.Name, keeping: apply),
                    token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (null, !apply
                    ? Dry(json, context.Layout, RefreshCommand, CommandOutcome.Failed(HarnessExit.CommandFailed, $"{Agent(record)} was not refreshed: what it or the main tree holds cannot be read - {ex.Message.TrimEnd('.')}. Nothing was copied."), null, main, path)
                    : CommandOutcome.Failed(HarnessExit.CommandFailed, $"{Agent(record)} was not refreshed: what it or the main tree holds cannot be read - {ex.Message.TrimEnd('.')}. Nothing was copied."));
            }

            planned = met.Planned = PlannedOf(plan, policy);

            var (moved, left, changed, inTheWay, alike) = (plan.Handed, plan.Left, plan.Changed, plan.InTheWay, plan.Alike);

            // Never silent, and never a guess: a name that leaves nothing out is the typo it usually is.
            if (except.Where(relative => !left.Contains(relative, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } stray)
            {
                return (null, RefusedInDry(CommandOutcome.Refused(
                    $"{RefreshRequest.ExceptOption} {Names.All([.. stray.Select(relative => $"'{relative}'")])} names no path to refresh{under} that "
                    + $"{Lower(Agent(record))} changed, so it leaves nothing out: check its spelling. Nothing was copied.")));
            }

            if (plan.StaleStray.Count > 0)
            {
                return (null, RefusedInDry(CommandOutcome.Refused(
                    $"{RefreshRequest.StaleOption} {Names.All([.. plan.StaleStray.Select(relative => $"'{relative}'")])} names no path{under} whose copy in "
                    + "the agent is not the main tree's, so it hands nothing: check its spelling. Nothing was copied.")));
            }

            if (plan.MergeStray.Count > 0)
            {
                return (null, RefusedInDry(CommandOutcome.Refused(
                    $"{FoldAllowances.MergeOption} {Names.All([.. plan.MergeStray.Select(relative => $"'{relative}'")])} names no path{under} the refresh "
                    + "weighs, so it merges nothing: check its spelling. Nothing was copied.")));
            }

            // The main tree's whole history was searched: a copy it never held is not stale, however old.
            if (plan.StaleRefused.Count > 0)
            {
                return (null, plan.StaleRefused is [var one]
                    ? RefusedInDry(CommandOutcome.Refused($"{one} Nothing was copied."))
                    : RefusedInDry(CommandOutcome.Refused(
                        $"{ReportText.Counted(plan.StaleRefused.Count, "path")} named with {RefreshRequest.StaleOption} are not proved stale, each said below. Nothing was copied.",
                        [.. plan.StaleRefused.Select(why => $"  {why}")])));
            }

            if (changed.Count > 0)
            {
                var staleOnes = changed.Where(change => change.StaleAt is not null).Select(change => change.Path).ToList();
                var mergeable = plan.Mergeable;

                // What each option says of a path, said of those this refusal offers: one, or several, none a --force.
                List<string> says = [$"{RefreshRequest.ExceptOption} says the path stays the agent's change, for its fold to weigh against what the main tree holds"];

                if (staleOnes.Count > 0)
                {
                    says.Add($"{RefreshRequest.StaleOption} says its copy is not the agent's work, and is taken only where the main tree's history holds those very bytes at that path");
                }

                if (mergeable.Count > 0)
                {
                    says.Add($"{FoldAllowances.MergeOption} writes a clean three-way merge into its worktree as its change, and a clean textual merge proves nothing about the program");
                }

                var weighing = Weighed(changed.Count, mergeable, plan.Conflicting, [], rowsOtherwiseRefused: false);

                return (null, Weighs(CommandOutcome.Refused(
                    $"{Agent(record)} changed {changed.Count} of the path(s) to refresh - {Names.All([.. changed.Select(change => change.Path)])} - and "
                    + "refreshing would undo those changes. Nothing was copied.",
                    [
                        .. changed.Select(change => new[] { change.StaleAt is { } commit ? StaleSaid(commit) : null, change.Merge }.OfType<string>().ToList() is { Count: > 0 } said
                            ? $"  {change.Path}   ({string.Join("; ", said)})"
                            : $"  {change.Path}"),
                        .. plan.Shown,
                        $"To hand it every other path and leave these as it changed them, run again with {RefreshRequest.ExceptOption} <path> for each:",
                        $"  {string.Join(' ', OrchestrationReports.PathArguments(RefreshRequest.ExceptOption, left.Concat(changed.Select(change => change.Path)).Order(StringComparer.Ordinal)))}",
                        .. staleOnes.Count == 0
                            ? Array.Empty<string>()
                            : [
                                $"{staleOnes.Count} of them {(staleOnes.Count == 1 ? "holds" : "hold")} bytes the main tree itself held at that path: copies gone stale, where nobody changed them on purpose. "
                                    + "To hand it the main tree's copy of each instead, name them:",
                                $"  {string.Join(' ', OrchestrationReports.PathArguments(RefreshRequest.StaleOption, staleOnes))}",
                            ],
                        .. mergeable.Count == 0
                            ? Array.Empty<string>()
                            : [
                                $"{mergeable.Count} of them {(mergeable.Count == 1 ? "merges" : "merge")} clean with the main tree's copy. To write "
                                    + $"{(mergeable.Count == 1 ? "the merge" : "each merge")} into its worktree as its change, name {(mergeable.Count == 1 ? "it" : "them")}:",
                                $"  {string.Join(' ', OrchestrationReports.PathArguments(FoldAllowances.MergeOption, mergeable))}",
                            ],
                        says.Count == 1 ? $"{says[0]}; it is not a --force." : $"{string.Join("; ", says)}. None is a --force.",
                    ])));

                // Weighed by the one rule a fold is: a clean merge nobody asked for a consent it lacks, a conflict told apart.
                CommandOutcome Weighs(CommandOutcome refused)
                {
                    if (!apply)
                    {
                        return Dry(json, context.Layout, RefreshCommand, refused, weighing.Standing, new Typed(weighing.Needs, weighing.Reasons, planned), main, path);
                    }

                    met.Reasons = Applying(weighing.Needs, weighing.Reasons);
                    return refused;
                }
            }

            if (inTheWay.Count > 0)
            {
                return (null, RefusedInDry(InTheWay("Refreshing", record, inTheWay)));
            }

            if (plan.InSubmodules.Count > 0)
            {
                return (null, RefusedInDry(InSubmodules("Refreshing", record.Name, record.Orchestrator, plan.InSubmodules, ByRebasing, NothingWritten)));
            }

            var all = moved.Files.Concat(moved.Deletions).Order(StringComparer.Ordinal).ToList();
            var behind = await BehindAsync(main, record).ConfigureAwait(false);

            // Handed like any other path, and listed apart, each with the commit its copy is the main tree's own at.
            var staleHanded = plan.Stale.Select(copy => copy.Path).ToHashSet(StringComparer.Ordinal);
            IReadOnlyList<string> handedLines = [.. all.Where(relative => !staleHanded.Contains(relative)).Select(relative => $"  {relative}")];
            IReadOnlyList<string> staleLines = plan.Stale.Count == 0
                ? []
                : [
                    $"{ReportText.Counted(plan.Stale.Count, "path")} named with {RefreshRequest.StaleOption}, whose copy is the main tree's own at an earlier commit, "
                        + $"{(apply ? "handed" : "to hand")} the main tree's copy:",
                    .. plan.Stale.Select(copy => $"  {copy.Path}   ({StaleSaid(copy.Commit)})"),
                ];

            // Never silent, and never taken for more than it is: git merged the text, and nobody has built it.
            var merges = plan.Merged.Select(merge => merge.Merge).ToList();
            IReadOnlyList<string> mergedLines = merges.Count == 0
                ? []
                : [
                    $"{ReportText.Counted(merges.Count, "path")} both trees changed, merged three-way, {(apply ? "written" : "to write")} into its worktree as its own "
                        + $"change, for its fold to write, and {(apply ? "recorded" : "to record")} as handed the main tree's copy - a clean textual merge proves "
                        + "nothing about the program:",
                    .. OrchestrationReports.MergedLines(merges),
                ];

            // Recorded as shared, so its record says what it holds: dropped unrecorded, the next move of the main tree reads
            // its copy as its change. Never silent, and written only with --apply.
            IReadOnlyList<string> alikeLines = alike.Count == 0
                ? []
                : [$"{ReportText.Counted(alike.Count, "path")} it already holds as the main tree does, {(apply ? "recorded" : "to record")} as shared:", .. alike.Select(relative => $"  {relative}")];

            // Never silent: a path left out without a word is how a change of the main tree's goes missing while the refresh succeeds.
            IReadOnlyList<string> leftLines = left.Count == 0
                ? []
                : [$"{ReportText.Counted(left.Count, "path")} it changed, named with {RefreshRequest.ExceptOption}, {(apply ? "left" : "to leave")} as it changed them:", .. left.Select(relative => $"  {relative}")];

            // What a summary says of the merges, beside what is handed; or alone, where nothing else is.
            var merging = $"{ReportText.Counted(merges.Count, "path")} {(apply ? "merged" : "would be merged")} into the worktree of {Lower(Agent(record))} as its own "
                + "change, recorded as handed the main tree's copy";

            return (
                new RefreshWeighed(
                    plan,
                    all,
                    merges,
                    alike.Count,
                    $"{Lower(Agent(record))} holds the main tree's copy of every {(left.Count > 0 ? "other " : string.Empty)}changed path{under}",
                    merging,
                    [.. handedLines, .. staleLines, .. mergedLines, .. alikeLines, .. leftLines, .. NotHanded(moved), .. behind]),
                null);
        }
    }

    /// <summary>
    /// What a refresh weighed, and what its answer says of it: its plan, every path it hands, each merge, how many paths it
    /// records as shared, the sentence that says the agent holds the main tree's copy, the one that says what is merged,
    /// and every line its answer carries.
    /// </summary>
    private sealed record RefreshWeighed(RefreshPlan Plan, IReadOnlyList<string> All, IReadOnlyList<MergedPath> Merges, int Alike, string Holds, string Merging, IReadOnlyList<string> Lines)
    {
        /// <summary>Whether it hands, merges and records nothing: the agent holds the main tree's copy of everything already.</summary>
        public bool Nothing => All.Count == 0 && Alike == 0 && Merges.Count == 0;
    }

    /// <summary>What a stale copy's line says of it, to stand in brackets: the commit of the main tree's history that holds its very bytes.</summary>
    private static string StaleSaid(string commit) => $"its bytes are the main tree's at {ReportText.Commit(commit)}";

    public Task<CommandOutcome> RebaseAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        RebaseRequest request,
        bool apply,
        CancellationToken cancellationToken = default,
        bool json = false)
        => RebaseAskedAsync(startDirectory, orchestrator, agent, request, own: null, apply, json, cancellationToken);

    /// <summary>
    /// Moving an agent's base, its <c>--apply</c> held to what a step of a run told before it (<paramref name="own"/>,
    /// <see cref="RebaseAgentRequest.Told"/>).
    /// </summary>
    private async Task<CommandOutcome> RebaseAskedAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        RebaseRequest request,
        AgentOwnTold? own,
        bool apply,
        bool json,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if ((Shape(orchestrator, agent) ?? request.Problem()) is { } shape)
        {
            return Answered(CommandOutcome.Usage(shape), json);
        }

        var at = await LiveAgentAsync(startDirectory, orchestrator, agent, RebaseCommand, cancellationToken).ConfigureAwait(false);

        if (at.Refusal is { } refusal)
        {
            return Answered(refusal, json);
        }

        var met = new HoldersMet();
        var outcome = await RebaseLiveAsync(at, request, own, apply, json, met, cancellationToken).ConfigureAwait(false);
        var answered = apply ? Recorded(at.Layout!, agent, RebaseCommand, outcome, met) : outcome;

        // Asked for one document, what the live agent answered brings one, and what was returned above brings the same
        // document, empty, with its facts, as refresh-agent says.
        return Answered(answered, apply, json, met);
    }

    /// <summary>Moving a live agent's base, once it is found.</summary>
    private async Task<CommandOutcome> RebaseLiveAsync(AgentAt at, RebaseRequest request, AgentOwnTold? own, bool apply, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (at.Context!, at.Layout!, at.Record!, at.Path!);
        var main = context.Layout.MainCheckoutRoot;
        var recordLine = $"record {layout.AgentRecordFile(record.Name)}";
        var from = record.Base!;

        // A rebase takes the worktree alone, never the main tree: who holds it is named on every exit a dry run makes.
        CommandOutcome RefusedInDry(CommandOutcome refused)
            => !apply ? Dry(json, context.Layout, RebaseCommand, refused, RequestStanding.Refused, path) : refused;

        var seed = _store.ReadSeed(layout, record.Name);

        if (seed is null || MakingUnfinished(record, seed) is not null)
        {
            return RefusedInDry(CommandOutcome.Refused($"{Agent(record)} is not whole - making it stopped part way: {MakingUnfinished(record, seed)}."));
        }

        if (await _gitClient.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return RefusedInDry(CommandOutcome.Refused($"The main tree has no commit for the base of {Lower(Agent(record))} to move to. Nothing was changed."));
        }

        string to;

        if (await OffBaseAsync(main, record, path, cancellationToken).ConfigureAwait(false) is not { } off)
        {
            if (head == from)
            {
                return CommandOutcome.Ok($"the base of {Lower(Agent(record))} is the main tree's HEAD {OrchestrationReports.Base(head)} already", [recordLine]);
            }

            to = head;
        }
        else if (off.StoppedAt is { } stoppedAt)
        {
            // A move its record says stopped part way: finished where it was going, whatever the main tree did since, and
            // what it wrote then held as the new base holds it.
            to = stoppedAt;
        }
        else
        {
            return RefusedInDry(off.Refusal);
        }

        var finishing = record.Moving is not null;
        var moving = $"from {OrchestrationReports.Base(from)} to {(to == head ? "the main tree's HEAD " : "the main tree's commit ")}{OrchestrationReports.Base(to)}";
        var policy = TwoChangePolicy.Of(context, request.Merge);

        // The line that finishes this move, with every path it was told to merge or keep: said bare, it was refused over
        // the very paths this one was let through. Recorded with the move, so whichever command meets it stopped names it.
        List<string> told = [.. request.Arguments()];
        var again = OrchestrationReports.Line(RebaseCommand, [record.Orchestrator, record.Name, "--apply", .. told]);
        var (plan, stop) = await MeasuredAsync(cancellationToken).ConfigureAwait(false);
        var planned = met.Planned = plan is null ? null : PlannedOf(plan, policy, finishing);

        if (stop is not null)
        {
            var weighed = RebaseWeighed(stop, plan);

            if (!apply)
            {
                return Dry(json, context.Layout, RebaseCommand, stop, weighed.Standing, new Typed(weighed.Needs, weighed.Reasons, planned), path);
            }

            met.Reasons = weighed.Standing == RequestStanding.Refused || weighed.Standing == RequestStanding.NeedsConsent ? Applying(weighed.Needs, weighed.Reasons) : [];
            return stop;
        }

        if (!apply)
        {
            return Dry(
                json,
                context.Layout,
                RebaseCommand,
                CommandOutcome.Ok($"dry run: the base of {Lower(Agent(record))} would move {moving}; pass --apply to move it", [.. RebaseLines(plan!, applied: false)]),
                RequestStanding.Sound,
                new Typed([], [], planned),
                path);
        }

        // The agent's worktree is held: a leg building in it would be building what is being replaced. Measured again under
        // the hold, so what is written is what was weighed.
        var hold = await HoldAsync(context.Layout, RebaseCommand, met, cancellationToken, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // The tree's lock for the move of the base: what it keeps alive in the main checkout and what it settles there
            // are the main tree's git's own, taken apart from a side-task's writes and commands as every engine write is.
            using var tree = await TreeAsync(main, met, cancellationToken).ConfigureAwait(false);

            (plan, stop) = await MeasuredAsync(cancellationToken).ConfigureAwait(false);

            // What is written is what was weighed under the hold, and what its answer names.
            met.Planned = plan is null ? null : PlannedOf(plan, policy, finishing);

            if (stop is not null)
            {
                var weighed = RebaseWeighed(stop, plan);
                met.Reasons = weighed.Standing == RequestStanding.Refused || weighed.Standing == RequestStanding.NeedsConsent ? Applying(weighed.Needs, weighed.Reasons) : [];
                return stop;
            }

            if (await TakingInAsync(layout, record, path, met.Planned!, own, "rebased", met, cancellationToken).ConfigureAwait(false) is { } unexpected)
            {
                return unexpected;
            }

            // The commit the move goes to is kept alive in the main checkout before anything is recorded or written: an agent's
            // repository borrows it from that store, and the main tree's branch can move past it while the move runs. Kept
            // beside the base's keepalive, so the commit the worktree stands on is kept by one or the other at every moment.
            if (await WorktreeKeepalive.WriteMovingAsync(_gitClient, main, record.Worktree!, to, CancellationToken.None).ConfigureAwait(false) is { } unkept)
            {
                return CommandOutcome.Failed(
                    HarnessExit.CommandFailed,
                    $"The base of {Lower(Agent(record))} was not moved: the commit it would move to, {OrchestrationReports.Base(to)}, could not be kept alive in "
                    + $"the main checkout as '{WorktreeKeepalive.MovingRef(record.Worktree!)}': {unkept.TrimEnd('.')}. Nothing was changed.",
                    [recordLine]);
            }

            // Never interrupted from here. Where the move goes is recorded first, then what the new base brings is written,
            // then HEAD and the index move, then the record names the new base: stopped anywhere, its record says where it
            // was going and its worktree stands on one of the two commits, so running it again finishes it there - and every
            // other command refuses it until then, since what was written would read as the agent's work.
            try
            {
                if (!finishing || !told.SequenceEqual(record.MovingWith ?? [], StringComparer.Ordinal))
                {
                    _store.UpdateAgent(layout, record.Name, current => current with { Moving = to, MovingWith = told.Count > 0 ? told : null });
                }

                // What git writes over or removes is what was weighed under the hold: a file the agent's session wrote since
                // stops the move here, before git writes anything.
                await _fold.RequireTakenAsync(path, plan!).ConfigureAwait(false);

                // The old names of files renamed in case alone that the first checkout took out of the agent's index are
                // recorded once its git ends, whether it wrote everything or stopped part way: run again, the move takes
                // such a name for its own removal only where so recorded, git leaving the index and the disk alike after it
                // and after a git rm of the agent's session.
                ExceptionDispatchInfo? stoppedAt = null;

                try
                {
                    await _gitClient.CheckOutAtAsync(path, to, plan!.Written, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (Unfinished(ex))
                {
                    stoppedAt = ExceptionDispatchInfo.Capture(ex);
                }

                if (await _fold.RemovedByTheMoveAsync(path, plan!).ConfigureAwait(false) is { Count: > 0 } removed)
                {
                    _store.UpdateAgent(
                        layout,
                        record.Name,
                        current => current with { MovingRemoved = [.. (current.MovingRemoved ?? []).Union(removed, StringComparer.Ordinal)] });
                }

                stoppedAt?.Throw();
                await _gitClient.CheckOutAtAsync(path, to, plan!.WrittenLast, CancellationToken.None).ConfigureAwait(false);

                // Each merge over the agent's file as it was weighed, before HEAD moves: stopped after, a run again finds the
                // path both changed still, and merges it again to the same bytes.
                foreach (var merge in plan.Merged)
                {
                    await _fold.WriteMergeAsync(merge).ConfigureAwait(false);
                }

                await _gitClient.ResetToAsync(path, to, CancellationToken.None).ConfigureAwait(false);
                _store.UpdateAgent(layout, record.Name, current => current with { Base = to, Moving = null, MovingWith = null, MovingRemoved = null });
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Moving the base of {Lower(Agent(record))} {moving} stopped part way: {ex.Message.TrimEnd('.')}. Its worktree may hold part of what the new "
                    + $"base brings; run {again} again once that is dealt with, and it finishes it.",
                    [recordLine]);
            }

            var details = new List<string>(RebaseLines(plan, applied: true));

            // Once its record names the new base, the main checkout keeps that commit as the base and the move's keepalive goes.
            if (await WorktreeKeepalive.SettleAsync(_gitClient, main, record.Worktree!, to, CancellationToken.None).ConfigureAwait(false) is { } unsettled)
            {
                details.Add(
                    $"its base is recorded in its record, and the main checkout's keepalives of it could not be settled: {unsettled.TrimEnd('.')}; "
                    + $"'git update-ref {WorktreeKeepalive.BaseRef(record.Worktree!)} {to}' and 'git update-ref -d {WorktreeKeepalive.MovingRef(record.Worktree!)}' settle them");
            }

            if (to != head)
            {
                details.Add(
                    $"the main tree's HEAD is {OrchestrationReports.Base(head)} now: run {OrchestrationReports.Line(RebaseCommand, record.Orchestrator, record.Name, "--apply")} "
                    + "again to move its base there");
            }

            details.Add(recordLine);

            return CommandOutcome.Ok($"moved the base of {Lower(Agent(record))} {moving}", details);
        }

        // What moving it brings in and keeps, or why it cannot move: nothing is written either way.
        async Task<(RebasePlan? Plan, CommandOutcome? Stop)> MeasuredAsync(CancellationToken token)
        {
            RebasePlan measured;

            try
            {
                measured = await _fold.MeasureRebaseAsync(
                        path, from, to, seed, request.Settled, policy, Changes(context, layout, record.Name, keeping: false), finishing, record.MovingRemoved ?? [], token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (null, CommandOutcome.Failed(
                    HarnessExit.CommandFailed,
                    $"The base of {Lower(Agent(record))} was not moved: what it holds cannot be read - {ex.Message.TrimEnd('.')}. Nothing was changed."));
            }

            // The command that names every path whose merge is clean and that nobody asked for, beside what this one was given.
            var merging = measured.Mergeable.Count == 0
                ? null
                : OrchestrationReports.Line(RebaseCommand, [record.Orchestrator, record.Name, .. (request with { Merge = [.. request.Merge, .. measured.Mergeable] }).Arguments()]);

            return measured.Refusals.Count == 0
                ? (measured, null)
                : (measured, CommandOutcome.Refused(
                    $"The base of {Lower(Agent(record))} cannot move {moving}: {ReportText.Counted(measured.Refusals.Count, "problem")}, and nothing was changed.",
                    [.. RebaseRefusalLines(measured, merging)]));
        }
    }

    /// <summary>What moving an agent's base brings in, keeps and leaves alone, every path the two commits hold differently in exactly one list.</summary>
    private static IEnumerable<string> RebaseLines(RebasePlan plan, bool applied)
    {
        if (plan.Settled.Count > 0)
        {
            // Never silent: a path kept without a word is how a change of the main tree's goes missing while the move succeeds.
            yield return $"{ReportText.Counted(plan.Settled.Count, "path")} it changed, declared settled by hand, {(applied ? "kept" : "to keep")} as its own change on the new base:";

            foreach (var path in plan.Settled)
            {
                yield return $"  {path}";
            }
        }

        if (plan.Merged.Count > 0)
        {
            // Never silent, and never taken for more than it is: git merged the text, and nobody has built it.
            yield return $"{ReportText.Counted(plan.Merged.Count, "path")} it changed that the main tree committed a change to, merged three-way, "
                + $"{(applied ? "written" : "to write")} into its worktree as its own change on the new base - a clean textual merge proves nothing about the program:";

            foreach (var line in OrchestrationReports.MergedLines(plan.Merged))
            {
                yield return line;
            }
        }

        yield return $"{ReportText.Counted(plan.Taken.Count, "path")} the main tree committed since {(applied ? "came" : "come")} into its worktree as git holds them:";

        foreach (var path in plan.Taken)
        {
            yield return $"  {path}";
        }

        if (plan.Kept.Count > 0)
        {
            yield return $"and {ReportText.Counted(plan.Kept.Count, "path")} it shares with the main tree, handed to it or folded, {(applied ? "stayed" : "stay")} as its seed "
                + "records them; refresh-agent hands it any the main tree moved since:";

            foreach (var path in plan.Kept)
            {
                yield return $"  {path}";
            }
        }

        if (plan.AlreadyThere.Count > 0)
        {
            yield return $"and {ReportText.Counted(plan.AlreadyThere.Count, "path")} it holds as the new base does already, with nothing to write:";

            foreach (var path in plan.AlreadyThere)
            {
                yield return $"  {path}";
            }
        }
    }

    /// <summary>
    /// Why an agent's base cannot be moved, each path with its reason and what a three-way merge of it gives, the conflicts
    /// of each that conflicts, and how a path both changed is let through: merged where its merge is clean, or reconciled
    /// by hand.
    /// </summary>
    /// <param name="plan">A move with refusals.</param>
    /// <param name="merging">The command that names every path whose merge is clean and was not asked for, quoted; null where there is none.</param>
    private static IEnumerable<string> RebaseRefusalLines(RebasePlan plan, string? merging)
    {
        foreach (var refusal in plan.Refusals)
        {
            yield return $"  {refusal}";
        }

        foreach (var line in plan.Shown)
        {
            yield return line;
        }

        yield return "A path the agent changed that the main tree committed a change to since is two changes of one file. Where a three-way merge "
            + $"of the two is clean, {FoldAllowances.MergeOption} <path> writes it into the agent's worktree as its own change on the new base: it is "
            + "never taken unasked, and a clean textual merge proves nothing about the program. Otherwise reconcile the agent's copy with what the "
            + $"main tree committed by hand, then run again naming the path with {FoldAllowances.SettledOption} <path>, which keeps its copy as its "
            + "own change on the new base. Neither is a --force.";

        if (merging is not null)
        {
            yield return OrchestrationReports.MergingLine(plan.Mergeable.Count, merging);
        }
    }

    /// <summary>
    /// Why an agent cannot be worked with as it stands - a move of its base that its record says stopped part way, which
    /// rebase-agent alone finishes, or a HEAD that is not its base - or <see langword="null"/> where its HEAD is its base and
    /// no move of it is under way. Every command that weighs or writes its worktree asks this first: what a stopped move
    /// wrote reads as the agent's work, and a HEAD off its base weighs that work against the wrong commit.
    /// </summary>
    private async Task<HeadMoved?> OffBaseAsync(string main, AgentRecord record, string path, CancellationToken cancellationToken)
    {
        var head = await _gitClient.ResolveCommitAsync(path, "HEAD", cancellationToken).ConfigureAwait(false);

        // Stopped before HEAD moved, or after and before the record named the new base: where else HEAD is, a hand moved it.
        if (record.Moving is { } moving && (head == record.Base || head == moving))
        {
            return HeadMoved.Stopped(
                moving,
                CommandOutcome.Refused(
                    $"Moving the base of {Lower(Agent(record))} from {OrchestrationReports.Base(record.Base)} to {OrchestrationReports.Base(moving)} stopped part way, "
                    + "and its worktree may hold part of what the new base brings: "
                    + $"{OrchestrationReports.Line(RebaseCommand, [record.Orchestrator, record.Name, "--apply", .. record.MovingWith ?? []])} finishes it."));
        }

        return head == record.Base ? null : await HeadMovedAsync(main, record, path, head, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Why an agent whose HEAD is neither its base nor, where a move of its base stands stopped part way, where that move
    /// goes cannot be worked with as it stands, and what puts it right - each told from git's history, never guessed where
    /// git cannot say: a HEAD naming no commit; one before its base, moved back by hand; one after it that the main tree's
    /// history does not hold, a commit made inside it; and any other, moved there by hand. Only a move its record names is
    /// ever finished: a HEAD moved by hand is never taken for one, which would move its base to wherever the hand put it.
    /// </summary>
    private async Task<HeadMoved> HeadMovedAsync(string main, AgentRecord record, string path, string? head, CancellationToken cancellationToken)
    {
        var based = OrchestrationReports.Base(record.Base);

        if (head is null)
        {
            return HeadMoved.Refusing(CommandOutcome.Refused(
                $"{Agent(record)}'s HEAD names no commit - a branch with none yet was checked out in it - so its work cannot be weighed against its base {based}: "
                + $"'git -C \"{path}\" reset --soft {record.Base}' puts its HEAD back on its base, its files as they are; then run again."));
        }

        var at = OrchestrationReports.Base(head);
        string? parted;
        bool inMain;

        try
        {
            // Where HEAD and its base part says which comes first; a commit after the base that the main tree's history holds
            // is the main tree's, put there by hand, where one it does not hold was made inside the agent. Asked in the
            // agent's own tree, which reads every object of the main checkout's through its alternates and holds what its own
            // store made - a commit made inside a repository of its own reaches no store of the main checkout's - with the
            // main tree's HEAD named by its id, for a tree of its own holds no ref of the main checkout's.
            var mainHead = await _gitClient.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false);

            if (mainHead is null)
            {
                return HeadMoved.Refusing(CommandOutcome.Failed(
                    HarnessExit.CommandFailed,
                    $"{Agent(record)}'s HEAD is {at}, and its base is {based}, and how its HEAD came off its base - moved by hand, or a commit made "
                        + "inside it - cannot be told: the main checkout's HEAD names no commit. Nothing was changed."));
            }

            parted = await _gitClient.MergeBaseAsync(path, head, [record.Base!], cancellationToken).ConfigureAwait(false);
            inMain = parted == record.Base && await _gitClient.MergeBaseAsync(path, head, [mainHead], cancellationToken).ConfigureAwait(false) == head;
        }
        catch (HarnessException ex)
        {
            return HeadMoved.Refusing(CommandOutcome.Failed(
                HarnessExit.CommandFailed,
                $"{Agent(record)}'s HEAD is {at}, and its base is {based}, and how its HEAD came off its base - moved by hand, or a commit made inside it - "
                + $"cannot be told: {ex.Message.TrimEnd('.')}. Nothing was changed."));
        }

        var putBack = $"Put it back on its base the way it was moved off it - after a checkout, 'git -C \"{path}\" checkout {record.Base}'; after a reset, "
            + $"'git -C \"{path}\" reset --soft {record.Base}' - and run again.";

        return HeadMoved.Refusing(CommandOutcome.Refused(
            parted == head
                ? $"{Agent(record)}'s HEAD is {at}, a commit before its base {based}: it was moved back by hand, which no move of its base does, so folding or "
                    + $"moving it now would weigh its work against the wrong commit. {putBack}"
                : parted == record.Base && !inMain
                    ? $"{Agent(record)}'s HEAD is {at}, and its base is {based}: a commit made inside it hides its changes from git status, the only list of paths "
                        + "a fold reads, so folding it now would take part of its work and silently drop the rest. Agents never commit; "
                        + $"'git -C \"{path}\" reset --soft {record.Base}' turns its commits back into uncommitted changes a fold reads, where that is what is wanted."
                    : $"{Agent(record)}'s HEAD is {at}, "
                        + (parted == record.Base
                            ? $"a commit of the main tree's after its base {based}, "
                                + (record.Moving is { } moving
                                    ? $"while a move of its base to {OrchestrationReports.Base(moving)} stands stopped part way"
                                    : "though no move of its base is under way")
                            : $"a commit neither before nor after its base {based}")
                        + $": it was moved there by hand, so folding or moving it now would weigh its work against the wrong commit. {putBack}"));
    }

    public Task<CommandOutcome> FoldAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        FoldAllowances allowances,
        bool apply,
        CancellationToken cancellationToken = default,
        bool json = false)
        => FoldHeldAsync(startDirectory, orchestrator, agent, allowances, expected: null, intent: null, byRun: false, ownOnly: false, apply, json, cancellationToken);

    /// <summary>
    /// Folding an agent, its <c>--apply</c> held to what its dry run named where <paramref name="expected"/> is given, and its
    /// write recorded under its hold in the run's ledger of its folds where <paramref name="intent"/> is; held to no
    /// <c>closure.json</c> where a run asks it (<paramref name="byRun"/>, <see cref="FoldAgentRequest.ByRun"/>), and its dry
    /// run measuring no merge where only what the agent changed is asked (<paramref name="ownOnly"/>,
    /// <see cref="FoldAgentRequest.OwnOnly"/>).
    /// </summary>
    private async Task<CommandOutcome> FoldHeldAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        FoldAllowances allowances,
        AgentPlanned? expected,
        Flow.FoldIntent? intent,
        bool byRun,
        bool ownOnly,
        bool apply,
        bool json,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(allowances);

        if ((Shape(orchestrator, agent) ?? allowances.Problem()) is { } shape)
        {
            return Answered(CommandOutcome.Usage(shape), json);
        }

        var at = await LiveAgentAsync(startDirectory, orchestrator, agent, FoldCommand, cancellationToken).ConfigureAwait(false);

        if (at.Refusal is { } refusal)
        {
            return Answered(refusal, json);
        }

        var met = new HoldersMet();
        var outcome = await FoldLiveAsync(at, allowances, expected, intent, byRun, ownOnly, apply, json, met, cancellationToken).ConfigureAwait(false);
        var answered = apply ? Recorded(at.Layout!, agent, FoldCommand, outcome, met) : outcome;

        // Asked for one document, what the live agent answered brings one, and what was returned above brings the same
        // document, empty, with its facts, as refresh-agent says.
        return Answered(answered, apply, json, met);
    }

    /// <summary>Folding a live agent, once it is found.</summary>
    private async Task<CommandOutcome> FoldLiveAsync(
        AgentAt at,
        FoldAllowances allowances,
        AgentPlanned? expected,
        Flow.FoldIntent? intent,
        bool byRun,
        bool ownOnly,
        bool apply,
        bool json,
        HoldersMet met,
        CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (at.Context!, at.Layout!, at.Record!, at.Path!);
        var policy = TwoChangePolicy.Of(context, []);
        var (unfoldable, seed) = await UnfoldableAsync(context.Layout.MainCheckoutRoot, layout, record, path, cancellationToken).ConfigureAwait(false);

        // A fold takes the main tree and the agent's worktree: who holds either is named on every exit a dry run makes.
        string[] heldTrees = [context.Layout.MainCheckoutRoot, path];

        if (unfoldable is not null)
        {
            return !apply ? Dry(json, context.Layout, FoldCommand, unfoldable, DryRuns.StandingOf(unfoldable), heldTrees) : unfoldable;
        }

        if (!apply)
        {
            var measured = await MeasureAsync(context, layout, record, path, seed!, allowances, deleting: false, byRun, AnchorBatchMode.Plan, cancellationToken, ownOnly).ConfigureAwait(false);

            var (standing, typed) = Consents(measured, policy);

            if (measured.Refusal is { } refused)
            {
                return Dry(json, context.Layout, FoldCommand, refused, standing, typed, heldTrees);
            }

            var (tail, line) = Ending(FoldCommand, record, allowances, measured.Rows.Batch, "write them");

            // What a manual lane cannot prove is said where its records were judged: no stored stream holds its calls, so
            // its searches and measurements are read as given, their command lines.
            var judged = measured.Rows.ClosureJudged > 0
                ? [$"  {ReportText.Counted(measured.Rows.ClosureJudged, "closing record")} judged as the run's class-closure check judges: their searches and measurements are read as given, their command lines, for no stored stream holds them"]
                : Array.Empty<string>();

            return Dry(
                json,
                context.Layout,
                FoldCommand,
                CommandOutcome.Ok(
                    $"dry run: folding {Lower(Agent(record))} writes {ReportText.Counted(measured.Plan!.Written.Count, "path")} into the main tree, "
                    + $"{Merging(measured.Plan, "merges")}{Handing(measured.Plan, "hands")}removes {measured.Plan.Deleted.Count} and applies {ReportText.Counted(measured.Rows.Planned, "row")}; {tail}",
                    [.. OrchestrationReports.FoldAndRowLines(measured.Plan, measured.Rows, layout.RowsDirectory(record.Name), applied: false), .. judged, .. line]),
                standing,
                typed,
                heldTrees);
        }

        // The agent's worktree is held too: a leg building in it would be writing what is being folded.
        var hold = await HoldAsync(context.Layout, FoldCommand, met, cancellationToken, context.Layout.MainCheckoutRoot, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // The tree's lock before the measure: what is written is what was weighed, never a file a side-task's write or
            // command was part way through between the two.
            using var tree = await TreeAsync(context.Layout.MainCheckoutRoot, met, cancellationToken).ConfigureAwait(false);
            var measured = await MeasureAsync(context, layout, record, path, seed!, allowances, deleting: false, byRun, AnchorBatchMode.Check, cancellationToken).ConfigureAwait(false);

            // What it set out to write rides its answer, as measured under the hold.
            met.Planned = PlannedOf(measured, policy);

            if (measured.Refusal is { } refused)
            {
                // Typed as its dry run's would be, a consent nobody gave besides: a conflict told from every other refusal
                // without reading a line.
                met.Reasons = ApplyReasons(measured, policy);
                return refused;
            }

            if (Unexpected(record, expected, met.Planned, deleting: false) is { } unexpected)
            {
                met.Reasons = [RefusalKind.Other];
                return unexpected;
            }

            var written = await WriteRecordedAsync(context, layout, record, path, seed!, measured, tree, intent, met).ConfigureAwait(false);

            // What the fold wrote rides the answer as its facts, whatever form the answer is asked in - as far as it went,
            // where it stopped part way, since that much is in the main tree now.
            met.Folded = FoldedOf(written, context);

            return written.Failure ?? CommandOutcome.Ok(
                $"folded {Lower(Agent(record))}: wrote {ReportText.Counted(measured.Plan!.Written.Count, "path")} into the main tree, "
                + $"{Merging(measured.Plan, "merged")}{Handing(measured.Plan, "handed")}removed {measured.Plan.Deleted.Count} and applied {ReportText.Counted(written.Rows.Planned, "row")}; its worktree is kept, and what the fold wrote is "
                + "recorded as shared, so a fold after a review weighs the agent's change of it",
                [.. OrchestrationReports.FoldAndRowLines(measured.Plan, written.Rows, layout.RowsDirectory(record.Name), applied: true), .. written.Notes, .. Records(layout, record)]);
        }
    }

    public Task<CommandOutcome> DeleteAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        FoldAllowances allowances,
        bool apply,
        bool discardUncommitted,
        CancellationToken cancellationToken = default,
        bool json = false)
        => DeleteHeldAsync(startDirectory, orchestrator, agent, allowances, expected: null, intent: null, byRun: false, apply, discardUncommitted, json, cancellationToken);

    /// <summary>
    /// Deleting an agent, the <c>--apply</c> of its fold held to what its dry run named where <paramref name="expected"/> is
    /// given, and that fold's write recorded under its hold in the run's ledger of its folds where <paramref name="intent"/> is;
    /// held to no <c>closure.json</c> where a run asks it (<paramref name="byRun"/>, <see cref="DeleteAgentRequest.ByRun"/>).
    /// </summary>
    private async Task<CommandOutcome> DeleteHeldAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        FoldAllowances allowances,
        AgentPlanned? expected,
        Flow.FoldIntent? intent,
        bool byRun,
        bool apply,
        bool discardUncommitted,
        bool json,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(allowances);

        if ((Shape(orchestrator, agent) ?? allowances.Problem()) is { } shape)
        {
            return Answered(CommandOutcome.Usage(shape), json);
        }

        if (discardUncommitted && allowances.Given.Count > 0)
        {
            return Answered(
                CommandOutcome.Usage($"{Letting(allowances)}, and --discard-uncommitted folds nothing: give one or the other."),
                json);
        }

        var found = await FindAsync(startDirectory, orchestrator, agent, DeleteCommand, cancellationToken).ConfigureAwait(false);

        if (found.Refusal is { } refusal)
        {
            return Answered(refusal, json);
        }

        var met = new HoldersMet();
        var outcome = await DeleteFoundAsync(found.Context!, found.Layout!, found.Record!, allowances, expected, intent, byRun, apply, discardUncommitted, json, met, cancellationToken).ConfigureAwait(false);
        var answered = apply ? Recorded(found.Layout!, agent, DeleteCommand, outcome, met) : outcome;

        // Asked for one document, what the agent found answered brings one, and what was returned above brings the same
        // document, empty, with its facts, as refresh-agent says.
        return Answered(answered, apply, json, met);
    }

    /// <summary>Deleting an agent, once its record is found.</summary>
    private async Task<CommandOutcome> DeleteFoundAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        FoldAllowances allowances,
        AgentPlanned? expected,
        Flow.FoldIntent? intent,
        bool byRun,
        bool apply,
        bool discardUncommitted,
        bool json,
        HoldersMet met,
        CancellationToken cancellationToken)
    {
        if (record.State == AgentStates.Deleted)
        {
            return CommandOutcome.Refused(
                $"{Agent(record)} was deleted at {OrchestrationReports.Moment(record.DeletedAt!.Value)}: nothing of it is left to delete, and its "
                + "directory is kept as its history.");
        }

        if (record.Reads)
        {
            return await DeleteReadingAsync(context, layout, record, allowances, apply, discardUncommitted, json, met, cancellationToken).ConfigureAwait(false);
        }

        var (path, moved) = WorktreeOf(context, record);

        if (moved is not null)
        {
            return CommandOutcome.Refused(moved);
        }

        // A removal cannot take a directory a process stands in: Windows refuses it, naming this process, and elsewhere the
        // process is left standing in a directory that is gone. A dry run is refused as its --apply is.
        if (StandsIn(path) is { } here)
        {
            return CommandOutcome.Refused(
                $"This process's working directory '{here}' is inside the worktree of {Lower(Agent(record))}, '{path}', which deleting the agent "
                + "removes. Nothing was written or removed: run it from the main tree.");
        }

        var standing = await StandingAsync(context, record, path, cancellationToken).ConfigureAwait(false);
        var target = new Target(context, layout, record, WorktreeAddress.Nested(record.Orchestrator, record.Name), path, standing);

        return record.State == AgentStates.Closed
            ? await FinishAsync(target, allowances, apply, json, met, cancellationToken).ConfigureAwait(false)
            : await CloseAsync(target, allowances, expected, intent, byRun, apply, discardUncommitted, json, met, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deleting an agent that only reads: its tree removed (<see cref="RemoveReadingTreeAsync"/>) - nothing of it is ever
    /// folded, so nothing is folded now - and then one write, live to deleted, the path the states already have for an agent
    /// with nothing to close. No transcript is looked for, because it records no session, and no evidence is kept: its tree
    /// is scratch, discarded as each of its steps starts. Its directory stays, as every deleted agent's does. A record an
    /// older tool wrote names no tree, and a tree not there has nothing to remove.
    /// </summary>
    private async Task<CommandOutcome> DeleteReadingAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        FoldAllowances allowances,
        bool apply,
        bool discard,
        bool json,
        HoldersMet met,
        CancellationToken cancellationToken)
    {
        // --discard-uncommitted and the allowances act on the changes a fold would take and on what it would write, and
        // nothing of this agent is ever folded: each is said to have nothing to act on, never silently ignored.
        var nothing = new List<string>();

        if (discard)
        {
            nothing.Add("--discard-uncommitted keeps an agent's changes out of its fold, and nothing of an agent that only reads is ever folded");
        }

        if (allowances.Given.Count > 0)
        {
            nothing.Add("the allowances let a fold write, and there is nothing of this agent to fold");
        }

        var (path, moved) = TreeOf(context, record);

        if (moved is not null)
        {
            return CommandOutcome.Refused(moved);
        }

        // A removal cannot take a directory a process stands in, and a dry run is refused as its --apply is.
        if (StandsIn(path) is { } here)
        {
            return CommandOutcome.Refused(
                $"This process's working directory '{here}' is inside the tree of {Lower(Agent(record))}, '{path}', which deleting the agent "
                + "removes. Nothing was written or removed: run it from the main tree.");
        }

        var there = Exists(path);
        List<string> lines = [$"record {layout.AgentRecordFile(record.Name)}", TranscriptsPlan(record), .. nothing];

        if (!apply)
        {
            // The line that does it leaves out the options that have nothing to act on, so none of them reads as doing
            // something.
            var tail = nothing.Count == 0 ? "pass --apply to do it" : $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} does it";

            return Dry(
                json,
                context.Layout,
                DeleteCommand,
                CommandOutcome.Ok(
                    $"dry run: deleting {Lower(Agent(record))} folds nothing - it only reads - "
                    + (there ? $"removes its tree at '{path}' with whatever it wrote there, " : "has no tree to remove, ")
                    + $"and marks it deleted; {tail}",
                    [.. lines]),
                RequestStanding.Sound,
                there ? [path] : []);
        }

        if (there)
        {
            // Held while it goes, as every agent's worktree is: a run holding it is named, and nothing is removed.
            var hold = await HoldAsync(context.Layout, DeleteCommand, met, cancellationToken, path).ConfigureAwait(false);

            if (hold.Refusal is { } held)
            {
                return held;
            }

            await using (hold.Handles)
            {
                var removal = await RemoveReadingTreeAsync(_worktrees, context.Layout.MainCheckoutRoot, record).ConfigureAwait(false);

                lines.Add($"{WorktreeService.DeleteCommand} {WorktreeAddress.Nested(record.Orchestrator, record.Name).Name}: {removal.Outcome.Message}");
                lines.AddRange((removal.Outcome.Details ?? []).Select(detail => $"  {detail}"));

                // The exit code alone is not proof: the agent is deleted only once its tree is gone.
                if (Exists(path))
                {
                    return CommandOutcome.Failed(
                        HarnessExit.Incomplete,
                        $"{Agent(record)} is not deleted yet: its tree '{path}' is still there. Deal with what is named, then run "
                        + $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} again.",
                        [.. lines, .. Records(layout, record)]);
                }
            }
        }
        else
        {
            // A tree gone before it was asked to go leaves the main checkout keeping the commit it stood on alive for nothing.
            foreach (var (reference, why) in await WorktreeKeepalive.ForgetAsync(_gitClient, context.Layout.MainCheckoutRoot, WorktreeAddress.Nested(record.Orchestrator, record.Name).Name, CancellationToken.None).ConfigureAwait(false))
            {
                lines.Add($"the main checkout still keeps the commit its tree stood on alive at '{reference}', which could not be removed: {why.TrimEnd('.')}; "
                    + $"'git update-ref -d {reference}' removes it");
            }
        }

        _store.UpdateAgent(
            layout,
            record.Name,
            current => current with { State = AgentStates.Deleted, DeletedAt = _clock.GetUtcNow(), Abandoned = false });

        // Unlogged here, as every delete path's apply is: the caller logs it once.
        return CommandOutcome.Ok(
            $"deleted {Lower(Agent(record))}, which only read: nothing was folded, its tree is gone, and its directory is kept as its history",
            lines);
    }

    /// <summary>
    /// The removal of the tree of an agent that only reads, whichever command deletes it - delete-agent, the engine's own
    /// deletion of it once its work is over, delete-orchestrator: through delete-worktree, as the agent's, never forced, its
    /// uncommitted changes and its evidence roots going with it - nothing in it is ever anyone's work, and the start of each
    /// of its steps discards it all the same - while every other check of a removal stands: a copy a run or a sweep keeps in
    /// it, and what another program holds there, keep it; the copies hosts keep of it go with it. The one owner of how such
    /// a tree is removed.
    /// </summary>
    /// <param name="worktrees">The worktree service that removes it.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="record">The agent's record.</param>
    internal static Task<WorktreeOutcome> RemoveReadingTreeAsync(IWorktreeService worktrees, string mainCheckoutRoot, AgentRecord record)
    {
        ArgumentNullException.ThrowIfNull(worktrees);
        ArgumentNullException.ThrowIfNull(record);

        return worktrees.DeleteAsync(
            mainCheckoutRoot,
            WorktreeAddress.Nested(record.Orchestrator, record.Name).Name,
            force: false,
            deleteEvidence: true,
            discardUncommitted: true,
            asItsAgent: true,
            CancellationToken.None);
    }

    /// <summary>Whether anything is at <paramref name="path"/>; a path that cannot be looked at is said to be there, never gone.</summary>
    private bool Exists(string path)
    {
        try
        {
            return _fileSystem.KindOf(path) != PathKind.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Deleting a live agent: its fold and rows - or nothing, abandoning it - then its transcripts and evidence kept, its
    /// closing recorded, and its worktree's removal asked for.
    /// </summary>
    private async Task<CommandOutcome> CloseAsync(Target target, FoldAllowances allowances, AgentPlanned? expected, Flow.FoldIntent? intent, bool byRun, bool apply, bool discard, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (target.Context, target.Layout, target.Record, target.Path);
        var policy = TwoChangePolicy.Of(context, []);

        switch (target.Standing.Kind)
        {
            case Standing.Gone when discard:
                return await AbandonGoneAsync(target, apply, json, met, cancellationToken).ConfigureAwait(false);

            case Standing.Gone:
                return CommandOutcome.Refused(
                    $"{Agent(record)} has no worktree at '{path}', so nothing of it can be folded. --discard-uncommitted deletes it with nothing "
                    + "folded, keeping its transcripts.");

            case not Standing.Registered:
                return CommandOutcome.Refused(Unusable(record, path, target.Standing));
        }

        var seed = discard ? _store.ReadSeed(layout, record.Name) : null;

        if (!discard)
        {
            var (unfoldable, found) = await UnfoldableAsync(context.Layout.MainCheckoutRoot, layout, record, path, cancellationToken).ConfigureAwait(false);

            if (unfoldable is not null)
            {
                // Named on every exit a dry run makes, refused or not: who holds what its --apply takes.
                return !apply
                    ? Dry(json, context.Layout, DeleteCommand, unfoldable, DryRuns.StandingOf(unfoldable), context.Layout.MainCheckoutRoot, path)
                    : unfoldable;
            }

            seed = found;
        }

        if (!apply)
        {
            var dry = await MeasureClosingAsync(target, seed, allowances, discard, byRun, AnchorBatchMode.Plan, cancellationToken).ConfigureAwait(false);

            if (dry.Refusal is { } refusal)
            {
                // Weighed as the fold's own only where the refusal is the fold's: a closing whose fold measured clean and
                // then could not read its evidence failed for that, and stands as its failure does.
                var (refusedStanding, refusedTyped) = dry.Fold is { } measuredFold && ReferenceEquals(refusal, measuredFold.Refusal)
                    ? Consents(measuredFold, policy)
                    : (DryRuns.StandingOf(refusal), Typed.None);

                return Dry(json, context.Layout, DeleteCommand, refusal, refusedStanding, refusedTyped, context.Layout.MainCheckoutRoot, path);
            }

            // Which git worktree this is, as its --apply reads it before it writes: one that cannot be read fails both alike.
            if (StampOf(target).Failure is { } unread)
            {
                return Dry(json, context.Layout, DeleteCommand, unread, standing: null, context.Layout.MainCheckoutRoot, path);
            }

            var evidence = dry.Evidence.Files.Count == 0
                ? "its evidence roots hold nothing to keep"
                : $"{ReportText.Counted(dry.Evidence.Files.Count, "evidence file")}, to be kept in a directory named for the run in '{layout.EvidenceDirectory(record.Name)}'";
            var (tail, line) = Ending(DeleteCommand, record, allowances, dry.Fold?.Rows.Batch, "do it");

            var planned = CommandOutcome.Ok(
                $"dry run: deleting {Lower(Agent(record))} "
                + (discard
                    ? $"discards {ReportText.Counted(dry.Discarded.Count, "changed path")}, folding nothing"
                    : $"folds {ReportText.Counted(dry.Fold!.Plan!.Written.Count, "path")}, {Merging(dry.Fold.Plan, "merges")}{Handing(dry.Fold.Plan, "hands")}removes {dry.Fold.Plan.Deleted.Count} and applies "
                        + ReportText.Counted(dry.Fold.Rows.Planned, "row"))
                + $", keeps its transcripts and {ReportText.Counted(dry.Evidence.Files.Count, "evidence file")}, then removes its worktree and its copies on hosts; {tail}",
                [
                    .. discard
                        ? [$"{ReportText.Counted(dry.Discarded.Count, "changed path")} discarded:", .. dry.Discarded.Select(relative => $"  {relative}")]
                        : OrchestrationReports.FoldAndRowLines(dry.Fold!.Plan, dry.Fold.Rows, layout.RowsDirectory(record.Name), applied: false),
                    evidence,
                    TranscriptsPlan(record),
                    .. line,
                ]);

            var (closingStanding, closingTyped) = dry.Fold is { } fold ? Consents(fold, policy) : (RequestStanding.Sound, Typed.None);

            return await DryRemovalAsync(
                json,
                target,
                planned,
                closingStanding,
                closingTyped,
                cancellationToken,
                context.Layout.MainCheckoutRoot,
                path).ConfigureAwait(false);
        }

        var hold = await HoldAsync(context.Layout, DeleteCommand, met, cancellationToken, context.Layout.MainCheckoutRoot, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // A deletion that folds weighs and writes its fold under the tree's lock, as a fold does, and holds it until it
            // has proved nothing is left to fold; one that discards writes nothing of the main tree, and takes none.
            using var tree = discard ? null : await TreeAsync(context.Layout.MainCheckoutRoot, met, cancellationToken).ConfigureAwait(false);
            var measured = await MeasureClosingAsync(target, seed, allowances, discard, byRun, AnchorBatchMode.Check, cancellationToken).ConfigureAwait(false);

            // What its fold set out to write rides its answer, as measured under the hold.
            met.Planned = measured.Fold is { } measuredFold ? PlannedOf(measuredFold, policy) : null;

            if (measured.Refusal is { } refused)
            {
                // Typed as its dry run's would be, a consent nobody gave besides, where the refusal is the fold's own.
                met.Reasons = measured.Fold is { } refusedFold && ReferenceEquals(refused, refusedFold.Refusal) ? ApplyReasons(refusedFold, policy) : [];
                return refused;
            }

            if (!discard && Unexpected(record, expected, met.Planned, deleting: true) is { } unexpected)
            {
                met.Reasons = [RefusalKind.Other];
                return unexpected;
            }

            // Which git worktree this is, read before anything is written: its closing records it, and a worktree whose
            // identity cannot be read is never closed.
            var (stamp, unreadable) = StampOf(target);

            if (unreadable is not null)
            {
                return unreadable;
            }

            // Which copies hosts keep of it, read before anything is written, as its dry run reads them: a removal that could
            // not tell them would leave an agent closed and its removal unfinished.
            if (HostCopiesOf(target).Unread is { } copiesUnread)
            {
                return copiesUnread;
            }

            var lines = new List<string>();
            var what = discard ? "Nothing of it was folded" : "Its fold and rows are in the main tree";
            var again = OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, discard ? "--apply --discard-uncommitted" : "--apply");

            // What is said of the copies its fold kept, said only where the agent outlives this command: once it is closed,
            // nothing folds it again, and they go with it.
            IReadOnlyList<string> notes = [];

            if (!discard)
            {
                var fold = measured.Fold!;
                // Recorded in the run's ledger under the hold it is written under, which is let go before the transcripts,
                // the evidence and the worktree's removal: a throw or a crash in any of them leaves what it left recorded.
                var written = await WriteRecordedAsync(context, layout, record, path, seed!, fold, tree!, intent, met).ConfigureAwait(false);

                // The work the delete folded back rides the answer as its facts, whatever form the answer is asked in - as
                // far as it went, where it stopped part way, since that much is in the main tree now.
                met.Folded = FoldedOf(written, context);

                if (written.Failure is { } failure)
                {
                    return failure with { Message = $"{failure.Message} Nothing was removed." };
                }

                seed = written.Seed;
                lines.AddRange(OrchestrationReports.FoldAndRowLines(fold.Plan, written.Rows, layout.RowsDirectory(record.Name), applied: true));
                notes = written.Notes;
            }

            IReadOnlyList<string> Live() => [.. lines, .. notes, .. Records(layout, record)];

            // Until the closing is recorded, the agent is live: anything that stops it here says what is in, and a run again
            // measures it afresh.
            var stopped = discard ? HarnessExit.CommandFailed : HarnessExit.Incomplete;
            EvidenceKept kept;

            try
            {
                if (!discard)
                {
                    // Nothing may be left to fold: the removal discards the worktree's uncommitted work on this measurement alone.
                    var after = await _fold.MeasureAsync(
                        context.Layout.MainCheckoutRoot,
                        path,
                        record.Base!,
                        seed!,
                        allowances.Settled,
                        TwoChangePolicy.Of(context, allowances.Merge),
                        Changes(context, layout, record.Name, keeping: false),
                        Floor(context),
                        CancellationToken.None).ConfigureAwait(false);

                    if (!after.NothingLeft)
                    {
                        return CommandOutcome.Failed(
                            HarnessExit.Incomplete,
                            $"{Agent(record)} was not deleted: after its fold was written, it still differs from the main tree - "
                            + $"{Names.All([.. after.Written, .. after.Merged.Select(merge => merge.Path), .. after.Deleted, .. after.Handed.Files.Concat(after.Handed.Deletions), .. after.Refusals])}. {what}, and its worktree is kept; nothing was removed.",
                            Live());
                    }
                }

                // The main tree is let go: what follows keeps the agent's transcripts and evidence and removes its worktree,
                // none of it the main tree's.
                tree?.Dispose();

                var transcripts = await TranscriptsAsync(layout, record).ConfigureAwait(false);
                lines.AddRange(transcripts.Lines);

                if (transcripts.Failed is { } lost)
                {
                    return CommandOutcome.Failed(
                        stopped,
                        $"{Agent(record)} was not deleted, because its transcripts could not be kept: {lost}. {what}; its worktree is kept, and nothing "
                        + $"was removed. Run {again} again once that is dealt with.",
                        Live());
                }

                // The evidence roots named before the fold and after it: a fold can bring a change of worktrees.evidenceRoots into
                // the main tree's configuration, and a root it dropped would go unkept.
                var reloaded = await _contextLoader.LoadAsync(context.Layout.MainCheckoutRoot, CancellationToken.None).ConfigureAwait(false);
                var roots = context.Config.Worktrees.EvidenceRoots.Concat(reloaded.Config.Worktrees.EvidenceRoots).Distinct(StringComparer.Ordinal).ToList();
                var keeping = OrchestratorLayout.KeptEvidence(hold.Run.ToString());
                var destination = layout.KeptEvidence(record.Name, keeping);
                kept = await _evidence.KeepAsync(path, roots, measured.Evidence.Files, destination, CancellationToken.None).ConfigureAwait(false);

                if (kept.Problem is { } problem)
                {
                    return CommandOutcome.Failed(
                        stopped,
                        $"{Agent(record)} was not deleted, because its evidence could not be kept: {problem}. {what}; its worktree and its evidence are "
                        + "kept, and nothing was removed.",
                        Live());
                }

                lines.Add(EvidenceLine(kept, destination));
                var holding = await _fold.HeldAsync(path, seed, [], Floor(context), CancellationToken.None).ConfigureAwait(false);
                target = target with { Record = Close(target, stamp!, discard, kept.Kept.Count > 0 ? keeping : string.Empty, holding) };
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return CommandOutcome.Failed(
                    stopped,
                    $"{Agent(record)} was not deleted: {ex.Message.TrimEnd('.')}. {what}; its worktree is kept, and nothing was removed. Run "
                    + $"{again} again once that is dealt with.",
                    Live());
            }

            return await AfterClosingAsync(target, kept.Kept, lines).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Records the agent closed, before its worktree's removal is asked for: from here nothing folds it again, and running
    /// delete-agent again finishes the removal, never reading the debris of one that stopped part way as the agent's work.
    /// </summary>
    /// <exception cref="HarnessException">Its record changed since it was read, as by a command run beside this one.</exception>
    private AgentRecord Close(Target target, string stamp, bool abandoned, string evidence, Dictionary<string, string?> held)
    {
        var closed = _store.UpdateAgent(target.Layout, target.Record.Name, current => current.State != AgentStates.Live ? null : current with
        {
            State = AgentStates.Closed,
            Abandoned = abandoned,
            Closing = new AgentClosing { At = _clock.GetUtcNow(), Evidence = evidence, Stamp = stamp, Held = held },
        });

        return closed.State == AgentStates.Closed
            ? closed
            : throw new HarnessException(HarnessExit.Refused, $"its record says it is {closed.State} now, changed since this command read it");
    }

    /// <summary>
    /// What follows the closing: the kept originals deleted and the worktree's removal asked for. The agent is closed, so
    /// anything that stops it says so, and delete-agent run again finishes it.
    /// </summary>
    private async Task<CommandOutcome> AfterClosingAsync(Target target, IReadOnlyDictionary<string, string> kept, List<string> lines)
    {
        try
        {
            // The originals go only where they still hold what was kept; the removal then keeps its evidence check, so a
            // file written since stops it rather than going with it.
            var deleted = await _evidence.DeleteKeptAsync(target.Path, kept, CancellationToken.None).ConfigureAwait(false);

            if (deleted.Left.Count > 0)
            {
                lines.Add($"{ReportText.Counted(deleted.Left.Count, "evidence file")} were left: {Names.All(deleted.Left)}");
            }

            return await RemoveAsync(target, lines).ConfigureAwait(false);
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            return Closed(target, ex.Message.TrimEnd('.'), lines);
        }
    }

    /// <summary>
    /// Deleting a closed agent again: nothing is folded; its worktree is compared with what closing it recorded, never with
    /// the main tree, its evidence and transcripts are kept again, and its removal is asked for again.
    /// </summary>
    private async Task<CommandOutcome> FinishAsync(Target target, FoldAllowances allowances, bool apply, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (target.Context, target.Layout, target.Record, target.Path);
        var closing = record.Closing!;

        if (allowances.Given.Count > 0)
        {
            return CommandOutcome.Usage(
                $"{Letting(allowances)}, and {Lower(Agent(record))}, closed at "
                + $"{OrchestrationReports.Moment(closing.At)}, is never folded again. Nothing was read, written or removed.");
        }

        var was = $"{Agent(record)} was closed at {OrchestrationReports.Moment(closing.At)} - "
            + (record.Abandoned is true ? "abandoned, with nothing folded" : "its fold and rows are in the main tree")
            + (closing.Evidence.Length > 0 ? $", its evidence kept in '{layout.KeptEvidence(record.Name, closing.Evidence)}'" : string.Empty)
            + " - and its worktree's removal did not finish";
        var removal = OrchestrationReports.Line(WorktreeService.DeleteCommand, target.Address.Name, "--discard-uncommitted", "--delete-evidence");
        var again = OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name);

        switch (target.Standing.Kind)
        {
            case Standing.Registered:
                string? stamp;

                try
                {
                    stamp = WorktreeStamp.Of(_fileSystem, target.Standing.AdministrativeDirectory!, record.OwnRepository);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return CommandOutcome.Refused(
                        $"{was}. Which git worktree '{path}' is cannot be read now - {ex.Message.TrimEnd('.')} - so whether it is the one closed then "
                        + $"cannot be told. Nothing of it was read or removed; run {again} again once it can be read.");
                }

                if (stamp is null)
                {
                    return CommandOutcome.Refused(
                        $"{was}. git names no '{WorktreeStamp.FileOf(record.OwnRepository)}' in the git directory of '{path}', so whether it is the worktree closed then "
                        + $"or one made there since cannot be told. Nothing of it was read or removed: once what it holds is copied out, {removal} "
                        + $"removes it, and {again} then finishes this agent.");
                }

                if (stamp != closing.Stamp)
                {
                    return CommandOutcome.Refused(
                        $"{was}. '{path}' is not the worktree closed then: git knows it as another, made there since. Nothing of it was read or removed, "
                        + $"and it is not this agent's: {OrchestrationReports.Line(WorktreeService.DeleteCommand, target.Address.Name)} removes it once what "
                        + $"it holds is kept, and {again} then finishes this agent.");
                }

                var changed = await _fold
                    .ChangedSinceAsync(context.Layout.MainCheckoutRoot, path, closing, _store.ReadSeed(layout, record.Name), Floor(context), cancellationToken)
                    .ConfigureAwait(false);

                if (changed.Count > 0)
                {
                    return CommandOutcome.Failed(
                        HarnessExit.Incomplete,
                        $"{was}, and its worktree holds {ReportText.Counted(changed.Count, "file")} its closing did not record, changed or new since: work done in an agent "
                        + $"already closed, which nothing folds again and nothing discards unseen. Copy it out, then remove the worktree with {removal}, "
                        + $"and {again} finishes this agent.",
                        [.. changed.Select(relative => $"  {relative}"), .. Records(layout, record)]);
                }

                break;

            case Standing.Husk or Standing.Gone:
                break;

            default:
                return CommandOutcome.Refused(Unusable(record, path, target.Standing));
        }

        if (!apply)
        {
            // A directory that is no longer a git worktree: every --apply keeps its evidence again and leaves the removal
            // unfinished, so its dry run answers as that --apply does, keeping nothing - and asks nothing of the removal,
            // which that --apply stops before it reaches.
            if (target.Standing.Kind == Standing.Husk)
            {
                return Dry(json, context.Layout, DeleteCommand, CommandOutcome.Failed(HarnessExit.Incomplete, Husk(target, was, applied: false)), RequestStanding.Refused, path);
            }

            // Closed or gone, the removal's questions are the same ones a live agent's dry run asks, unqualified by the
            // agent's state: a copy a run holds leaves the --apply's removal unfinished, and the dry run says so.
            return await DryRemovalAsync(
                json,
                target,
                CommandOutcome.Ok($"dry run: {Lower(was)}; pass --apply to {(target.Standing.Kind == Standing.Gone ? "finish the removal" : "keep its evidence again and finish the removal")}"),
                RequestStanding.Sound,
                Typed.None,
                cancellationToken,
                path).ConfigureAwait(false);
        }

        var hold = await HoldAsync(context.Layout, DeleteCommand, met, cancellationToken, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // Which copies hosts keep of it, read before anything is kept again, as its dry run reads them - save for a
            // directory that is no longer a git worktree, whose --apply stops before the removal, and whose dry run asks
            // nothing of it.
            if (target.Standing.Kind != Standing.Husk && HostCopiesOf(target).Unread is { } copiesUnread)
            {
                return copiesUnread;
            }

            var lines = new List<string>();

            try
            {
                var transcripts = await TranscriptsAsync(layout, record).ConfigureAwait(false);
                lines.AddRange(transcripts.Lines);

                if (transcripts.Failed is { } lost)
                {
                    return Closed(target, $"its transcripts could not be kept: {lost}", lines);
                }

                if (target.Standing.Kind == Standing.Gone)
                {
                    return await RemoveAsync(target, lines).ConfigureAwait(false);
                }

                // Kept again, into a directory of its own: a run that held a file open when the removal stopped may have gone
                // on writing it, and one directory for both would refuse every run after the first as a clash. Nothing was
                // measured before, so nothing is compared with a measure.
                var destination = layout.KeptEvidence(record.Name, OrchestratorLayout.KeptEvidence(hold.Run.ToString()));
                var kept = await _evidence.KeepAsync(path, context.Config.Worktrees.EvidenceRoots, measured: null, destination, CancellationToken.None).ConfigureAwait(false);

                if (kept.Problem is { } problem)
                {
                    return Closed(target, $"its evidence could not be kept again: {problem}", lines);
                }

                lines.Add(EvidenceLine(kept, destination));

                if (target.Standing.Kind == Standing.Husk)
                {
                    // Never forced from here: --force checks nothing, and a directory with no .git of its own is what a removal
                    // that stopped part way leaves - or a directory made there since, which nothing here can tell apart.
                    return CommandOutcome.Failed(HarnessExit.Incomplete, Husk(target, was, applied: true), [.. lines, .. Records(layout, record)]);
                }

                return await AfterClosingAsync(target, kept.Kept, lines).ConfigureAwait(false);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return Closed(target, ex.Message.TrimEnd('.'), lines);
            }
        }
    }

    /// <summary>Deleting a live agent whose worktree is gone, with nothing folded: its transcripts kept, and what is left of the worktree removed.</summary>
    private async Task<CommandOutcome> AbandonGoneAsync(Target target, bool apply, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (layout, record) = (target.Layout, target.Record);
        var again = OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted");

        if (!apply)
        {
            // The worktree asked about as its --apply asks for it, keyed as the lock keys it, beside the removal's other
            // questions: a run holding what the removal takes is named, and a copy a run holds leaves it unfinished.
            return await DryRemovalAsync(
                json,
                target,
                CommandOutcome.Ok(
                    $"dry run: {Lower(Agent(record))} has no worktree at '{target.Path}'; pass --apply to delete it with nothing folded, keeping its "
                    + "transcripts, once git's record of its worktree and every copy of it on a host are gone",
                    [TranscriptsPlan(record)]),
                RequestStanding.Sound,
                Typed.None,
                cancellationToken,
                target.Path).ConfigureAwait(false);
        }

        var hold = await HoldAsync(target.Context.Layout, DeleteCommand, met, cancellationToken, target.Path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // Which copies hosts keep of it, read before anything is kept, as its dry run reads them.
            if (HostCopiesOf(target).Unread is { } copiesUnread)
            {
                return copiesUnread;
            }

            var transcripts = await TranscriptsAsync(layout, record).ConfigureAwait(false);

            if (transcripts.Failed is { } lost)
            {
                return CommandOutcome.Failed(
                    HarnessExit.CommandFailed,
                    $"{Agent(record)} was not deleted, because its transcripts could not be kept: {lost}. Nothing was removed; run {again} again once "
                    + "that is dealt with.",
                    [.. transcripts.Lines, .. Records(layout, record)]);
            }

            try
            {
                return await RemoveAsync(target, [.. transcripts.Lines]).ConfigureAwait(false);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return CommandOutcome.Failed(
                    HarnessExit.CommandFailed,
                    $"{Agent(record)} was not deleted: {ex.Message.TrimEnd('.')}. Run {again} again once that is dealt with.",
                    [.. transcripts.Lines, .. Records(layout, record)]);
            }
        }
    }

    /// <summary>
    /// Removes an agent's worktree and the copies hosts keep of it through delete-worktree - never forced, its evidence
    /// check kept - then proves it: the directory gone, git's record of it gone, and no copy of it recorded on a host. Only
    /// then is the agent deleted, its closing kept as its history; anything left makes the deletion incomplete, naming
    /// what is left.
    /// </summary>
    private async Task<CommandOutcome> RemoveAsync(Target target, List<string> lines)
    {
        var record = target.Record;

        // Closed, it records whether it was abandoned; still live, its worktree is gone and nothing of it can be folded.
        var abandoned = record.Abandoned ?? true;
        WorktreeOutcome? removal = null;

        // Nothing is asked of delete-worktree where nothing is left for it: it would answer that no such worktree exists.
        if (target.Standing.Kind != Standing.Gone || (await LeftAsync(target).ConfigureAwait(false)).Count > 0)
        {
            removal = await _worktrees
                .DeleteAsync(target.Context.Layout.MainCheckoutRoot, target.Address.Name, force: false, deleteEvidence: false, discardUncommitted: true, asItsAgent: true, CancellationToken.None)
                .ConfigureAwait(false);

            lines.Add($"{WorktreeService.DeleteCommand} {target.Address.Name}: {removal.Outcome.Message}");
            lines.AddRange((removal.Outcome.Details ?? []).Select(detail => $"  {detail}"));
        }

        // A worktree gone before delete-worktree was asked leaves the main checkout keeping the commit it stood on alive for
        // nothing: forgotten here, as delete-worktree forgets it with the worktree. One that cannot be is what is left.
        var unforgotten = removal is null
            ? await WorktreeKeepalive.ForgetAsync(_gitClient, target.Context.Layout.MainCheckoutRoot, target.Address.Name, CancellationToken.None).ConfigureAwait(false)
            : [];

        // The exit code alone is not proof.
        var left = await LeftAsync(target).ConfigureAwait(false);
        left.AddRange(unforgotten.Select(kept => $"the main checkout still keeps the commit it stood on alive at '{kept.Ref}', which could not be removed: {kept.Why.TrimEnd('.')}"));

        if (removal is { Succeeded: false } && left.Count == 0)
        {
            left.Add($"{WorktreeService.DeleteCommand} exited {removal.Outcome.ExitCode} although the worktree, git's record of it and every recorded copy are gone, and its lines say why");
        }

        if (left.Count > 0)
        {
            return record.State == AgentStates.Closed
                ? Closed(target, string.Join("; ", left), lines)
                : CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"{Agent(record)} is not deleted yet: {string.Join("; ", left)}. Deal with what is named, then run "
                    + $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted")} again.",
                    [.. lines, .. Records(target.Layout, record)]);
        }

        _store.UpdateAgent(target.Layout, record.Name, current => current with { State = AgentStates.Deleted, DeletedAt = _clock.GetUtcNow(), Abandoned = abandoned });

        // Nothing merges from them any more: they go once its record says it is deleted, and one that cannot is said, never
        // a deletion left unfinished.
        if (Copies(target.Layout, record.Name).Remove() is { } stillKept)
        {
            lines.Add(stillKept);
        }

        return CommandOutcome.Ok(
            $"deleted {Lower(Agent(record))}: {(abandoned ? "abandoned, with nothing folded" : "its fold and rows are in the main tree")}, "
            + "and its worktree, git's record of it and every copy of it recorded on a host are gone; its directory is kept as its history",
            [.. lines, .. Records(target.Layout, record)]);
    }

    /// <summary>What is said of a closed agent whose removal stopped: what stopped it, what is in, and that running delete-agent again finishes it.</summary>
    private CommandOutcome Closed(Target target, string why, IReadOnlyList<string> lines)
    {
        var record = target.Record;

        return CommandOutcome.Failed(
            HarnessExit.Incomplete,
            $"{Agent(record)} is closed and not deleted yet: {why}. "
            + (record.Abandoned is true ? "Nothing of it was folded" : "Its fold and rows are in the main tree")
            + $", and it is closed, so nothing folds it again. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} "
            + "again: it folds nothing, and finishes the removal or names what stops it.",
            [.. lines, .. Records(target.Layout, record)]);
    }

    /// <summary>
    /// What is left of an agent's worktree: its directory, git's record of it, and copies recorded on hosts. A question that
    /// cannot be answered is named as that, never taken for nothing left.
    /// </summary>
    private async Task<List<string>> LeftAsync(Target target)
    {
        var left = new List<string>();
        var path = target.Path;

        try
        {
            if (_fileSystem.KindOf(path) != PathKind.None)
            {
                left.Add($"'{path}' is still there");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            left.Add($"whether '{path}' is still there cannot be told: {ex.Message.TrimEnd('.')}");
        }

        try
        {
            if (await Inspector().FindRecordAsync(target.Context.Layout.MainCheckoutRoot, path, CancellationToken.None).ConfigureAwait(false) is not null)
            {
                left.Add($"git still records '{path}' as a worktree");
            }
        }
        catch (HarnessException ex)
        {
            left.Add($"whether git still records '{path}' as a worktree cannot be told: {ex.Message.TrimEnd('.')}");
        }

        try
        {
            var copies = new HostCopyRecord(_fileSystem, _platform.PathComparison).Of(target.Context.Layout, target.Address.CopyName);

            if (copies.Count > 0)
            {
                left.Add($"the record of host copies still holds {ReportText.Counted(copies.Count, "copy")} of it: {string.Join(", ", copies.Select(copy => $"{copy.Host}: {copy.Path}"))}");
            }
        }
        catch (HarnessException ex)
        {
            left.Add($"the record of host copies cannot be read: {ex.Message.TrimEnd('.')}");
        }

        return left;
    }

    /// <summary>
    /// A live agent's fold and rows, and what its evidence roots hold - or, abandoning it, what it changed - measured
    /// before anything is written: every refusal is collected, and any one leaves everything as it was.
    /// </summary>
    private async Task<ClosingMeasure> MeasureClosingAsync(
        Target target,
        SeedRecord? seed,
        FoldAllowances allowances,
        bool discard,
        bool byRun,
        AnchorBatchMode mode,
        CancellationToken cancellationToken)
    {
        var (context, layout, record, path) = (target.Context, target.Layout, target.Record, target.Path);
        var none = new EvidenceFound(new Dictionary<string, string>(), []);
        Measured? fold = null;
        IReadOnlyList<string> discarded = [];

        try
        {
            if (discard)
            {
                discarded = await _fold.ChangedAsync(path, Floor(context), "what the agent changed cannot be told", within: null, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                fold = await MeasureAsync(context, layout, record, path, seed!, allowances, deleting: true, byRun, mode, cancellationToken).ConfigureAwait(false);

                if (fold.Refusal is { } refusal)
                {
                    return new ClosingMeasure(fold, discarded, none, refusal);
                }
            }

            return new ClosingMeasure(fold, discarded, await _evidence.FindAsync(path, context.Config.Worktrees.EvidenceRoots, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ClosingMeasure(fold, discarded, none, CommandOutcome.Failed(
                HarnessExit.CommandFailed,
                $"{Agent(record)} was not deleted: {ex.Message.TrimEnd('.')}, and what cannot be read is never taken for nothing there. Nothing was written or removed."));
        }
    }

    /// <summary>
    /// An agent's fold and rows, measured and checked: nothing is written, and every refusal of either is collected.
    /// <paramref name="mode"/> is how far the rows are held to what applying them would refuse: a dry run shows a cell
    /// that would lose stored text, and a run that goes on to write refuses it unless it was accepted. A run's fold
    /// (<paramref name="byRun"/>) holds its rows to no <c>closure.json</c>. Asked only what the agent changed itself
    /// (<paramref name="ownOnly"/>), it measures no merge, and no plan of it is to be written.
    /// </summary>
    private async Task<Measured> MeasureAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        string path,
        SeedRecord seed,
        FoldAllowances allowances,
        bool deleting,
        bool byRun,
        AnchorBatchMode mode,
        CancellationToken cancellationToken,
        bool ownOnly = false)
    {
        var main = context.Layout.MainCheckoutRoot;
        var verb = deleting ? "deleted" : "folded";
        var nothing = deleting ? "Nothing was written or removed." : "Nothing was written.";
        var policy = TwoChangePolicy.Of(context, allowances.Merge);
        FoldPlan plan;

        try
        {
            // What a search of the main tree's history finds for a seed with no kept copy is kept by a fold that goes on to
            // write - a deletion's among them, which may stop after its fold with the agent live - and never by a dry run,
            // which writes nothing.
            plan = await _fold.MeasureAsync(
                main,
                path,
                record.Base!,
                seed,
                allowances.Settled,
                policy,
                ownOnly ? null : Changes(context, layout, record.Name, keeping: mode != AnchorBatchMode.Plan),
                Floor(context),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Measured(null, null, [], new AgentRowsPlan(new AnchorBatch([], []), []), CommandOutcome.Failed(
                HarnessExit.CommandFailed,
                $"{Agent(record)} was not {verb}: what it changed cannot be read - {ex.Message.TrimEnd('.')}. {nothing}"));
        }

        // A registry the agent changed as a file would be written over by the fold and then changed again by its rows, which
        // were weighed against the registry before the fold wrote it: an agent's rows go in through its rows directory only.
        // The policy never takes a merge of one, and a merged one would be refused here all the same.
        var filedAsFiles = plan.Written.Concat(plan.Deleted).Concat(plan.Merged.Select(merge => merge.Path)).Where(policy.AnchorRegistries.Contains).Order(StringComparer.Ordinal)
            .Select(changed => $"'{changed}' is an anchor registry, which a fold changes only through the rows the agent files in "
                + $"'{layout.RowsDirectory(record.Name)}', never as a file: file its rows there instead, or reconcile the file by hand")
            .ToList();

        if (filedAsFiles.Count > 0)
        {
            plan = plan with { Refusals = [.. plan.Refusals, .. filedAsFiles] };
        }

        (AgentRowsPlan Plan, AnchorBatchRequest Request, IReadOnlyList<AnchorRowDeclaration> All) rows;

        try
        {
            // The directories at the top of the tree its fold makes count as the tree's, before its files are written and
            // after, so a path a row cites into one of them is judged the same both times.
            var roots = plan.Written.Where(written => written.Contains('/', StringComparison.Ordinal)).Select(written => written[..written.IndexOf('/', StringComparison.Ordinal)]);
            rows = await MeasureRowsAsync(main, context, layout, record, path, allowances, mode, byRun, [.. roots.Distinct(StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var why = $"its rows, or the registries they go in, cannot be read - {ex.Message.TrimEnd('.')}";

            return new Measured(plan, null, [], new AgentRowsPlan(new AnchorBatch([], []), []) { Untold = why }, CommandOutcome.Failed(
                HarnessExit.CommandFailed,
                $"{Agent(record)} was not {verb}: {why}. {nothing}"));
        }

        var (rowsPlan, request, all) = rows;

        if (plan.Refusals.Count == 0 && rowsPlan.Batch.Succeeded)
        {
            return new Measured(plan, request, all, rowsPlan, null);
        }

        var what = new List<string>();

        if (plan.Refusals.Count > 0)
        {
            what.Add($"{plan.Refusals.Count} of its paths cannot be folded");
        }

        if (!rowsPlan.Batch.Succeeded)
        {
            what.Add($"{ReportText.Counted(rowsPlan.Batch.Problems.Count, "problem")} with its rows");
        }

        // The command that names every path whose merge is clean and that nobody asked for, beside what this one was given.
        var merging = plan.Mergeable.Count == 0
            ? null
            : OrchestrationReports.Line(
                deleting ? DeleteCommand : FoldCommand,
                [record.Orchestrator, record.Name, .. (allowances with { Merge = [.. allowances.Merge, .. plan.Mergeable] }).Arguments()]);

        return new Measured(plan, request, all, rowsPlan, CommandOutcome.Refused(
            $"{Agent(record)} was not {verb}: {string.Join(", and ", what)}. {nothing}",
            [.. OrchestrationReports.RefusalLines(plan, rowsPlan, layout.RowsDirectory(record.Name), merging)]));
    }

    /// <summary>How many paths a fold merges, as its summary says it between what it writes and what it removes; nothing where it merges none.</summary>
    /// <param name="plan">The fold measured.</param>
    /// <param name="verb">"merges", of a fold to come; "merged", of one written.</param>
    private static string Merging(FoldPlan plan, string verb) => plan.Merged.Count == 0 ? string.Empty : $"{verb} {plan.Merged.Count}, ";

    /// <summary>What a fold's summary says of the paths settled by hand it hands the agent, where there are any.</summary>
    private static string Handing(FoldPlan plan, string verb) => plan.Handed.Count == 0 ? string.Empty : $"{verb} the agent {plan.Handed.Count} settled by hand, ";

    /// <summary>
    /// The agent's rows as a fold weighs them, every one it declares sent with what an earlier fold of it recorded, planned
    /// or checked as applying them would write them (<paramref name="mode"/>): one never applied, making only the rows named
    /// new and losing no stored text nobody accepted; one an earlier fold applied and it declares as it did then, left
    /// untouched; any other weighed cell by cell, inside the registries' own lock, against what they took since - each cell
    /// both changed otherwise written only where --accept-over names it.
    /// </summary>
    /// <remarks>
    /// --new, --accept-lost and --accept-over name rows the agent filed; one naming a row it did not file is refused. A row
    /// an earlier fold of the agent applied is an existing row now - made or changed by that fold - so a --new naming it is
    /// let stand, as is a consent naming a row the agent declares as that fold applied it: the command line of that fold
    /// runs again.
    /// </remarks>
    private async Task<(AgentRowsPlan Plan, AnchorBatchRequest Request, IReadOnlyList<AnchorRowDeclaration> All)> MeasureRowsAsync(
        string main,
        Repository.HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        string worktree,
        FoldAllowances allowances,
        AnchorBatchMode mode,
        bool byRun,
        IReadOnlyList<string> roots,
        CancellationToken cancellationToken)
    {
        var directory = layout.RowsDirectory(record.Name);
        var (declared, problems) = AgentRows.Read(_fileSystem, directory);

        if (problems.Count > 0)
        {
            return (new AgentRowsPlan(new AnchorBatch([], problems), []) { Untold = string.Join("; ", problems) }, new AnchorBatchRequest([]), declared);
        }

        var applied = (_store.ReadAppliedRows(layout, record.Name)?.Rows ?? []).ToDictionary(row => row.Id, AnchorIdMatch.Comparer);
        var filed = declared.Select(row => row.Id).ToHashSet(AnchorIdMatch.Comparer);
        var named = allowances.New.Distinct(AnchorIdMatch.Comparer).ToList();
        var (lost, over) = (allowances.LostCells, allowances.OverCells);

        string Unfiled(string option, string what) => $"{option} {what} names no row filed in '{directory}': drop it, or correct the id.";

        var unfiled = named.Where(id => !filed.Contains(id)).Select(id => Unfiled(AnchorBatchRequest.NewOption, id))
            .Concat(lost.Where(cell => !filed.Contains(cell.Id)).Select(cell => Unfiled(AnchorBatchRequest.AcceptLostOption, cell.ToString())))
            .Concat(over.Where(cell => !filed.Contains(cell.Id)).Select(cell => Unfiled(AnchorBatchRequest.AcceptOverOption, cell.ToString())))
            .Order(StringComparer.Ordinal)
            .ToList();

        // Every row it declares, each with what an earlier fold of it recorded: weighed inside the registries' own lock, a row
        // declared as it was then left as they hold it, any other cell by cell against what they took since.
        var request = new AnchorBatchRequest(declared)
        {
            New = [.. named.Where(id => filed.Contains(id) && !applied.ContainsKey(id))],
            AcceptLost = [.. lost.Where(cell => filed.Contains(cell.Id))],
            AcceptOver = [.. over.Where(cell => filed.Contains(cell.Id))],
            Earlier = applied.Where(row => filed.Contains(row.Key)).ToDictionary(row => row.Key, row => row.Value, AnchorIdMatch.Comparer),
            Roots = roots,
        };

        var batch = await _anchors.ApplyAsync(main, request, mode, cancellationToken).ConfigureAwait(false);
        var untouched = batch.Rows.Where(outcome => outcome.Action == AnchorRowAction.Untouched).Select(outcome => outcome.Id).ToList();

        // Where the configuration says a lane folded by hand closes its classes by record, every row whose status moves
        // to closed is judged before the fold is weighed: its closure.json read against the record's own schema and its
        // classes closed by the same rules the run's class-closure check reads - searched by data and measurements read
        // as given, their command lines, for no stored stream holds a manual lane's calls. A run's own fold is no lane
        // folded by hand: its builder answers its record in its answer, which the run's class-closure check judged.
        var closure = byRun || context.Config.Anchors.Closure == Configuration.AnchorSettings.DefaultClosure
            ? (Problems: new List<(string Problem, bool Judged)>(), Judged: 0)
            : await ClosureProblemsAsync(context, worktree, declared, batch, cancellationToken).ConfigureAwait(false);

        return (
            new AgentRowsPlan(
                batch with { Problems = [.. unfiled, .. batch.Problems, .. closure.Problems.Select(problem => problem.Problem)] },
                untouched)
            {
                Closure = [.. closure.Problems.Select(problem => problem.Problem)],
                ClosureJudged = closure.Judged,
                Registries = [.. batch.Registries.Select(change => new AgentOwnRegistry(
                    AnchorRegistryLocator.Normalize(change.Registry.RelativePath),
                    new FileIdentity(change.Before, _fold.IsExecutable(change.Registry.FullPath)),
                    change.After))],

                // A row refused is in no outcome, and what it would change in no registry's text.
                Untold = batch.Rows.Count < declared.Count ? string.Join("; ", batch.Problems) : null,
            },
            request,
            declared);
    }

    /// <summary>
    /// Why the closing records of rows that close refuse the fold, and how many were judged: a row whose status moves to
    /// closed holds none, or the record it holds does not close its classes - read against the schema the run's own
    /// implement answer is held to, and judged by <see cref="ClassClosureRules"/> as a manual lane is judged, its searches
    /// and measurements read as given, its arms against the registry the lane's worktree holds, where an arm its work adds
    /// stands before the fold merges it in.
    /// </summary>
    private async Task<(List<(string Problem, bool Judged)> Problems, int Judged)> ClosureProblemsAsync(
        Repository.HarnessContext context,
        string worktree,
        IReadOnlyList<AnchorRowDeclaration> declared,
        AnchorBatch batch,
        CancellationToken cancellationToken)
    {
        var problems = new List<(string Problem, bool Judged)>();
        var judged = 0;
        var byId = declared.ToDictionary(row => row.Id, AnchorIdMatch.Comparer);
        var armsRead = false;
        IReadOnlyList<(string Id, string Site)>? arms = null;

        foreach (var outcome in batch.Rows)
        {
            if (outcome.Action == AnchorRowAction.Untouched
                || outcome.Change is not { } change
                || !Anchors.AnchorStatus.IsClosed(change.StatusAfter)
                || (change.StatusBefore is { } before && Anchors.AnchorStatus.IsClosed(before)))
            {
                continue;
            }

            if (!byId.TryGetValue(outcome.Id, out var row) || row.Closure is not { Length: > 0 } record)
            {
                if (byId.TryGetValue(outcome.Id, out var filed))
                {
                    problems.Add((
                        $"'{filed.Id}' closes, and this repository's lanes close their classes by record: its directory holds no "
                        + $"{AgentRows.ClosureCell}. Write the record - the classes, their sites, their searches and their measurements - "
                        + "or the row does not close",
                        Judged: false));
                }

                continue;
            }

            System.Text.Json.Nodes.JsonNode? read;

            try
            {
                read = Json.JsonDepth.ParseNode(record);
            }
            catch (System.Text.Json.JsonException ex)
            {
                problems.Add(($"'{row.Id}' holds a {AgentRows.ClosureCell} that does not read as JSON: {ex.Message.TrimEnd('.')}", true));
                judged++;
                continue;
            }

            judged++;

            if (ClassClosureRules.RecordSchema() is { } schema)
            {
                foreach (var problem in Schemas.JsonSchemaSubset.Problems(schema, read))
                {
                    problems.Add(($"'{row.Id}': {problem}", true));
                }
            }

            if (!armsRead)
            {
                arms = await _listings.DeclaredArmsAsync(await _contextLoader.LoadAsync(worktree, cancellationToken).ConfigureAwait(false), FoldCommand, cancellationToken).ConfigureAwait(false);
                armsRead = true;
            }

            List<ClassClosureRecord> entries = [.. (read as System.Text.Json.Nodes.JsonArray ?? []).Select(ClassClosureRecord.In).OfType<ClassClosureRecord>()];
            var verdict = ClassClosureRules.Judge([], entries, ClassClosureProof.Manual(arms, _platform.PathComparison));

            foreach (var problem in verdict.Problems)
            {
                problems.Add(($"'{row.Id}': {problem}", true));
            }
        }

        return (problems, judged);
    }

    /// <summary>That the options <paramref name="allowances"/> gives let a fold through what it otherwise refuses, for a refusal of them.</summary>
    private static string Letting(FoldAllowances allowances)
        => $"{Names.All(allowances.Given)} {(allowances.Given.Count == 1 ? "lets" : "let")} a fold through what it otherwise refuses";

    /// <summary>
    /// How the summary of a dry run of a fold ends, and the line it points at: where its rows have cells that need a
    /// consent nobody gave - stored text a cell does not keep, or a cell the registries and the agent both changed - that
    /// --apply refuses it, writing nothing, until each is named, with --accept-lost or --accept-over; and the line opening
    /// "to <paramref name="what"/>:" with the command that does it: what the dry run was let through, and the consent for
    /// each. The summary names that line by its opening words rather than by where it stands: it is the last of the
    /// details, and every report prints its summary after them. Otherwise, that --apply does <paramref name="what"/>. Like
    /// every command line a report names, it runs from where the dry run ran.
    /// </summary>
    private static (string Tail, IReadOnlyList<string> Line) Ending(string command, AgentRecord record, FoldAllowances allowances, AnchorBatch? rows, string what)
    {
        var (lost, over) = (rows?.Unaccepted ?? [], rows?.UnacceptedOver ?? []);

        if (lost.Count + over.Count == 0)
        {
            return ($"pass --apply to {what}", []);
        }

        var accepting = allowances with
        {
            AcceptLost = [.. allowances.AcceptLost, .. lost.Select(cell => cell.ToString())],
            AcceptOver = [.. allowances.AcceptOver, .. over.Select(cell => cell.ToString())],
        };
        var opening = $"to {what}:";
        var naming = $"the line '{opening}' above is the command that does it";

        // With no cell both changed, the sentence a dry run always said of a loss.
        var tail = over.Count == 0
            ? $"{ReportText.Counted(lost.Count, "cell")} of its rows do not keep their stored text word for word, and --apply refuses it, writing nothing, "
                + $"until each is named with {AnchorBatchRequest.AcceptLostOption}, once its word diff above is read: {naming}"
            : $"{ReportText.Counted(lost.Count + over.Count, "cell")} of its rows need a consent --apply refuses it without, writing nothing - "
                + string.Join(
                    ", ",
                    new[]
                    {
                        lost.Count == 0 ? null : $"{lost.Count} that does not keep its stored text word for word ({AnchorBatchRequest.AcceptLostOption})",
                        $"{over.Count} that the registries and the agent both changed ({AnchorBatchRequest.AcceptOverOption})",
                    }.OfType<string>())
                + $" - once each diff above is read: {naming}";

        return (tail, [$"{opening} {OrchestrationReports.Line(command, [record.Orchestrator, record.Name, "--apply", .. accepting.Arguments()])}"]);
    }

    /// <summary>How a dry run's request stands where its rows were planned: needing a consent where a cell of them waits for one, sound otherwise.</summary>
    private static RequestStanding Consenting(AnchorBatch rows)
        => rows.Unaccepted.Count + rows.UnacceptedOver.Count > 0 ? RequestStanding.NeedsConsent : RequestStanding.Sound;

    /// <summary>
    /// The consents a measured fold or closing lacks, the reasons it is refused for, and how its request stands with them.
    /// The cells a plan shows are the consents they always were; and where the measurement refused the request, rows no
    /// registry holds that nobody named new and clean merges nobody asked for are consents it lacks too - the whole
    /// refusal, where each of its problems is one of those, is the consent it sounds like rather than a fault to put right,
    /// and stands as needing one. Any other refusal - a path that conflicts, a misspelled option, a row that does not read -
    /// is put right, and stands as it did, its reasons typed: a conflict apart from everything else. A measurement that
    /// failed - what it changed, its rows or the registries they go in unread - is no refusal at all, and stands as its
    /// failure does, whatever it counted: nothing it would have counted was read.
    /// </summary>
    /// <param name="measured">What the fold measured, or a closing's fold.</param>
    /// <param name="policy">How each path both trees changed is resolved, which names the arm registry.</param>
    private static (RequestStanding? Standing, Typed Typed) Consents(Measured measured, TwoChangePolicy policy)
    {
        var batch = measured.Rows.Batch;
        var planned = PlannedOf(measured, policy);
        List<ConsentKind> rowNeeds = [];

        if (batch.UnnamedNew.Count > 0)
        {
            rowNeeds.Add(ConsentKind.FoldNewRows);
        }

        if (batch.Unaccepted.Count > 0)
        {
            rowNeeds.Add(ConsentKind.FoldLostRows);
        }

        if (batch.UnacceptedOver.Count > 0)
        {
            rowNeeds.Add(ConsentKind.FoldOverCells);
        }

        var needs = NeedsOf(rowNeeds, measured.Plan?.Mergeable ?? []);

        // Where a closing record refused the fold, the refusal is typed as its own kind: no consent lifts it - the record
        // is written or the row does not close - so it is never weighed as a consent it sounds like.
        var closureRefused = measured.Rows.Closure.Count > 0;

        if (measured.Refusal is { } refused)
        {
            var standing = DryRuns.StandingOf(refused);

            if (standing != RequestStanding.Refused)
            {
                return (standing, new Typed(needs, [], planned));
            }

            if (measured.Plan is not { } plan)
            {
                return (standing, new Typed(needs, [RefusalKind.Other], planned));
            }

            var weighed = Weighed(
                plan.Refusals.Count,
                plan.Mergeable,
                plan.Conflicting,
                rowNeeds,
                batch.Problems.Count > batch.UnnamedNew.Count + measured.Rows.Closure.Count,
                closureRefused);

            return (weighed.Standing, new Typed(weighed.Needs, weighed.Reasons, planned));
        }

        return (Consenting(batch), new Typed(needs, [], planned));
    }

    /// <summary>
    /// How a refused plan of the fold family stands - a fold's, a deletion's fold's, a refresh's or a move of an agent's base -
    /// the one rule all four are weighed by: needing consent where every refusal is a clean merge nobody asked for and its
    /// rows lack only consents too, and refused otherwise - for a conflict where a path both changed has a merge that
    /// conflicts, for a closing record where a row that closes holds none that closes its classes, and for something else
    /// where any refusal is neither those nor a clean merge, or a row is refused for more than a consent. A clean merge
    /// nobody asked for is a consent the request lacks, whatever else refuses it.
    /// </summary>
    /// <param name="refusals">How many paths its plan refuses, clean merges and conflicts among them.</param>
    /// <param name="mergeable">The paths both changed whose merge is clean and that nobody named to be merged.</param>
    /// <param name="conflicting">The paths both changed whose merge conflicts.</param>
    /// <param name="rowNeeds">The consents its rows lack; none for a refresh and a move of an agent's base.</param>
    /// <param name="rowsOtherwiseRefused">Whether a row is refused for more than a consent it lacks, a closing record apart.</param>
    /// <param name="closureRefused">Whether a closing record refused it: a row that closes, holding none that closes its classes.</param>
    private static (RequestStanding Standing, IReadOnlyList<ConsentKind> Needs, IReadOnlyList<RefusalKind> Reasons) Weighed(
        int refusals,
        IReadOnlyList<string> mergeable,
        IReadOnlyList<string> conflicting,
        IReadOnlyList<ConsentKind> rowNeeds,
        bool rowsOtherwiseRefused,
        bool closureRefused = false)
    {
        var needs = NeedsOf(rowNeeds, mergeable);

        // Refused with nothing it lacks would read as a consent nobody can give: what refused it is something else.
        if (refusals == mergeable.Count && !rowsOtherwiseRefused && !closureRefused && needs.Count > 0)
        {
            return (RequestStanding.NeedsConsent, needs, []);
        }

        var otherwise = refusals > conflicting.Count + mergeable.Count || rowsOtherwiseRefused || closureRefused;

        return (
            RequestStanding.Refused,
            needs,
            [
                .. conflicting.Count > 0 ? [RefusalKind.Conflict] : Array.Empty<RefusalKind>(),
                .. closureRefused ? [RefusalKind.Closure] : Array.Empty<RefusalKind>(),
                .. otherwise ? [RefusalKind.Other] : Array.Empty<RefusalKind>(),
            ]);
    }

    /// <summary>The consents a plan lacks: those its rows lack, and <c>--merge</c> where a path both trees changed merges cleanly and nobody named it.</summary>
    /// <param name="rowNeeds">The consents its rows lack.</param>
    /// <param name="mergeable">The paths both changed whose merge is clean and that nobody named to be merged.</param>
    private static IReadOnlyList<ConsentKind> NeedsOf(IReadOnlyList<ConsentKind> rowNeeds, IReadOnlyList<string> mergeable)
        => mergeable.Count > 0 ? [.. rowNeeds, ConsentKind.FoldTwoChanges] : rowNeeds;

    /// <summary>
    /// The reasons an <c>--apply</c> its own measure refused is refused for, by kind: as its dry run types them, and a
    /// consent nobody gave as something else besides - an <c>--apply</c> refuses what its dry run asks, so a request refused
    /// for a conflicting path and a clean merge nobody asked for is never read as refused for conflicts alone.
    /// </summary>
    /// <param name="needs">The consents its measure lacks.</param>
    /// <param name="reasons">The reasons its measure typed.</param>
    private static IReadOnlyList<RefusalKind> Applying(IReadOnlyList<ConsentKind> needs, IReadOnlyList<RefusalKind> reasons)
        => needs.Count > 0 && !reasons.Contains(RefusalKind.Other) ? [.. reasons, RefusalKind.Other] : reasons.Count > 0 ? reasons : [RefusalKind.Other];

    /// <summary>
    /// How a move of an agent's base stands where its measure stopped it: by the one rule where its plan was measured and
    /// refuses it, as its stop stands otherwise - a refusal of something else where it could not be measured.
    /// </summary>
    /// <param name="stop">Why it stopped.</param>
    /// <param name="plan">What it measured; null where it could not be measured.</param>
    private static (RequestStanding? Standing, IReadOnlyList<ConsentKind> Needs, IReadOnlyList<RefusalKind> Reasons) RebaseWeighed(CommandOutcome stop, RebasePlan? plan)
        => (DryRuns.StandingOf(stop), plan) switch
        {
            (RequestStanding.Refused, { } measured) when measured.Refusals.Count > 0 => Weighed(measured.Refusals.Count, measured.Mergeable, measured.Conflicting, [], rowsOtherwiseRefused: false),
            (RequestStanding.Refused, _) => (RequestStanding.Refused, [], [RefusalKind.Other]),
            var (standing, _) => (standing, [], []),
        };

    /// <summary>
    /// Why an <c>--apply</c> held to what its dry run named does not go on, where what it measured under its hold writes
    /// anything else - the trees moved between the two - or null where it writes exactly that, or was held to nothing.
    /// </summary>
    /// <param name="record">The agent.</param>
    /// <param name="expected">What its dry run named; null where it is held to nothing.</param>
    /// <param name="planned">What it measured under its hold; null where nothing was measured.</param>
    /// <param name="deleting">Whether the fold is a deletion's, which is said as one.</param>
    private static CommandOutcome? Unexpected(AgentRecord record, AgentPlanned? expected, AgentPlanned? planned, bool deleting)
    {
        if (expected is null)
        {
            return null;
        }

        var difference = planned is null ? "nothing was measured" : planned.DifferenceFrom(expected);

        return difference is null
            ? null
            : CommandOutcome.Refused(
                $"{Agent(record)} was not {(deleting ? "deleted" : "folded")}: what it would write is not what its dry run named - {difference}. "
                + (deleting ? "Nothing was written or removed." : "Nothing was written."));
    }

    /// <summary>
    /// The registry files <paramref name="rows"/> change, as git names them: the one a row moves out of and the one it goes
    /// into, of each row applied - new or changed - distinct and in order.
    /// </summary>
    /// <param name="rows">The rows weighed.</param>
    private static IReadOnlyList<string> RegistriesOf(IEnumerable<AnchorRowOutcome> rows)
        => [.. rows
            .Where(row => row.Action is AnchorRowAction.New or AnchorRowAction.Changed)
            .SelectMany(row => new[] { row.Change?.From, row.Change?.To })
            .OfType<AnchorRegistry>()
            .Select(registry => AnchorRegistryLocator.Normalize(registry.RelativePath))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// What a measured fold, or a deletion's fold, names: what it writes, merges, hands, removes and applies, the registry
    /// files its rows change, and what each consent it lacks and each conflict it meets is about; null where nothing was
    /// planned.
    /// </summary>
    /// <param name="measured">What the fold measured.</param>
    /// <param name="policy">How each path both trees changed is resolved, which names the arm registry.</param>
    private static AgentPlanned? PlannedOf(Measured measured, TwoChangePolicy policy)
    {
        if (measured.Plan is not { } plan)
        {
            return null;
        }

        var batch = measured.Rows.Batch;

        return Planned([], [], [.. plan.Handed.Files, .. plan.Handed.Deletions], [.. plan.Merged.Select(merge => merge.Path)], policy) with
        {
            Written = plan.Written,
            Deleted = plan.Deleted,
            Registries = RegistriesOf(batch.Rows),
            Rows = [.. batch.Rows.Where(row => row.Action is AnchorRowAction.New or AnchorRowAction.Changed).Select(row => row.Id)],
            Mergeable = plan.Mergeable,
            Conflicting = plan.Conflicting,
            NewRows = batch.UnnamedNew,
            LostCells = [.. batch.Unaccepted.Select(cell => cell.ToString())],
            OverCells = [.. batch.UnacceptedOver.Select(cell => cell.ToString())],
            Own = plan.Own,
            OwnRegistries = measured.Rows.Registries,
            RowsUntold = measured.Rows.Untold,
        };
    }

    /// <summary>
    /// The reasons a request's facts carry for its standing: those typed where it stands refused, something else where it
    /// stands refused and nothing typed one - a refusal of its state, its arguments, or kept copies its removal cannot
    /// take - and none where it does not stand refused.
    /// </summary>
    /// <param name="standing">How the request stands, as its answer says it.</param>
    /// <param name="typed">The reasons its measure typed, where it typed any.</param>
    private static IReadOnlyList<RefusalKind> Reasons(RequestStanding? standing, IReadOnlyList<RefusalKind> typed)
        => standing != RequestStanding.Refused ? [] : typed.Count > 0 ? typed : [RefusalKind.Other];

    /// <summary>
    /// What a fold wrote, removed, merged, handed and applied, as its answer's facts carry it - as far as it went, where it
    /// stopped part way - with the arm registry, merged by arm, apart from the paths merged as text; or null where it did
    /// none of that, which is the one way an answer says a fold did nothing.
    /// </summary>
    /// <param name="written">What writing the measured fold answered.</param>
    /// <param name="context">The repository and its configuration, which name the arm registry.</param>
    private static AgentFolded? FoldedOf(Written written, HarnessContext context)
    {
        var policy = TwoChangePolicy.Of(context, []);
        var rows = written.RowsApplied ? written.Rows.Batch.Rows : [];
        var folded = new AgentFolded(
            written.Applied.Written,
            written.Applied.Deleted,
            [.. written.Applied.Merged.Where(path => policy.RuleFor(path) != TwoChangeRule.Arms)],
            written.Applied.Merged.FirstOrDefault(path => policy.RuleFor(path) == TwoChangeRule.Arms),
            written.Applied.Handed,
            RegistriesOf(rows),
            [.. rows.Where(row => row.Action is AnchorRowAction.New or AnchorRowAction.Changed).Select(row => row.Id)],
            [.. rows.SelectMany(row => row.Over).Where(cell => cell.Accepted).Select(cell => cell.Cell.ToString())]);

        return folded is { Written.Count: 0, Deleted.Count: 0, Merged.Count: 0, ArmRegistry: null, Handed.Count: 0, Registries.Count: 0, Rows.Count: 0, OverCells.Count: 0 }
            ? null
            : folded;
    }

    /// <summary>
    /// What a refresh's plan names, as its answer's facts carry it: what it hands and what it merges, the arm registry
    /// apart from the paths merged as text.
    /// </summary>
    /// <param name="plan">What the refresh measured.</param>
    /// <param name="policy">How each path both trees changed is resolved, which names the arm registry.</param>
    private static AgentPlanned PlannedOf(RefreshPlan plan, TwoChangePolicy policy)
        => Planned([], [], [.. plan.Handed.Files, .. plan.Handed.Deletions], [.. plan.Merged.Select(merge => merge.Merge.Path)], policy) with
        {
            Mergeable = plan.Mergeable,
            Conflicting = plan.Conflicting,
            TakenIn = [.. plan.Alike.Concat(plan.Merged.Select(merge => merge.Merge.Path)).Order(StringComparer.Ordinal)],
        };

    /// <summary>
    /// What a move of an agent's base names, as its answer's facts carry it: what it takes, what it keeps and what it
    /// merges, the arm registry apart from the paths merged as text.
    /// </summary>
    /// <param name="plan">What the move measured.</param>
    /// <param name="policy">How each path both changed is resolved, which names the arm registry.</param>
    /// <param name="finishing">
    /// Whether it finishes a move that stopped part way, which recorded what it takes in as it began: what that move wrote
    /// since reads as the agent's work until it is done.
    /// </param>
    private static AgentPlanned PlannedOf(RebasePlan plan, TwoChangePolicy policy, bool finishing)
        => Planned(plan.Taken, plan.Kept, [], [.. plan.Merged.Select(merge => merge.Path)], policy) with
        {
            Mergeable = plan.Mergeable,
            Conflicting = plan.Conflicting,
            TakenIn = finishing ? [] : [.. plan.AlreadyThere.Concat(plan.Settled).Concat(plan.Merged.Select(merge => merge.Path)).Order(StringComparer.Ordinal)],
        };

    private static AgentPlanned Planned(IReadOnlyList<string> taken, IReadOnlyList<string> kept, IReadOnlyList<string> handed, IReadOnlyList<string> merged, TwoChangePolicy policy)
        => new(
            taken,
            kept,
            handed,
            [.. merged.Where(path => policy.RuleFor(path) != TwoChangeRule.Arms)],
            merged.FirstOrDefault(path => policy.RuleFor(path) == TwoChangeRule.Arms));

    /// <summary>The reasons a fold's <c>--apply</c> its own measure refused is refused for, by kind, as <see cref="Applying"/> gives them.</summary>
    /// <param name="measured">What the --apply measured, refused.</param>
    /// <param name="policy">How each path both trees changed is resolved, which names the arm registry.</param>
    private static IReadOnlyList<RefusalKind> ApplyReasons(Measured measured, TwoChangePolicy policy)
    {
        var (_, typed) = Consents(measured, policy);

        return Applying(typed.Needs, typed.Reasons);
    }

    /// <summary>
    /// Which git worktree a live agent's is, read before anything of it is written - its closing records it - or the failure
    /// that ends a deletion where it cannot be read: the same for a dry run as for its --apply.
    /// </summary>
    private (string? Stamp, CommandOutcome? Failure) StampOf(Target target)
    {
        try
        {
            return (WorktreeStamp.Of(_fileSystem, target.Standing.AdministrativeDirectory!, target.Record.OwnRepository)
                ?? throw new IOException($"git names no '{WorktreeStamp.FileOf(target.Record.OwnRepository)}' in its git directory"), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, CommandOutcome.Failed(
                HarnessExit.CommandFailed,
                $"{Agent(target.Record)} was not deleted: which git worktree '{target.Path}' is cannot be read - {ex.Message.TrimEnd('.')} - so its closing "
                + "could not record it. Nothing was written or removed."));
        }
    }

    /// <summary>
    /// What is said of a closed agent whose directory is no longer a git worktree, which every --apply of delete-agent keeps
    /// the evidence of again and cannot remove: the sentence its --apply ends with, and its dry run's, which keeps nothing.
    /// </summary>
    /// <param name="target">The closed agent.</param>
    /// <param name="was">What closing it recorded, as a sentence.</param>
    /// <param name="applied">Whether its evidence was kept again, rather than only weighed.</param>
    private static string Husk(Target target, string was, bool applied)
        => (applied ? $"{was}. " : $"dry run: {Lower(was)}; --apply keeps its evidence again and cannot finish the removal: ")
            + $"'{target.Path}' is no longer a git worktree - it holds no .git of its own - which is what a removal that stopped part way leaves, or a "
            + "directory made there since. Look at what else it holds; once nothing in it is needed, "
            + $"{OrchestrationReports.Line(WorktreeService.DeleteCommand, target.Address.Name, "--force")} removes it - nothing here forces it - and "
            + $"{OrchestrationReports.DeleteAgentLine(target.Record.Orchestrator, target.Record.Name)} then finishes this agent.";

    /// <summary>
    /// <see cref="WriteAsync"/>, recorded in the run's ledger of its folds where a step of a run folds through one
    /// (<paramref name="intent"/>): that the write begins, right before its first write, and what it left at each path once
    /// it is done - or has thrown part way, before the throw goes on - both under <paramref name="tree"/>, before it is let
    /// go. Whatever comes after - the verb's answer, a throw, a crash, a side-task's write let in once the hold is let go -
    /// the fold is settled by what it left; only a crash part way through the write itself leaves the ledger to read the
    /// tree, with what the write wrote down of itself as it went all that is certain to be its own
    /// (<see cref="Flow.FoldWrites"/>). A fold a person ran has no entry there, and nothing of its write is recorded: of
    /// an agent of a run, only each path it changed itself is, and each registry its rows change
    /// (<see cref="TakenByHand"/>).
    /// </summary>
    private async Task<Written> WriteRecordedAsync(HarnessContext context, OrchestratorLayout layout, AgentRecord record, string path, SeedRecord seed, Measured measured, MachineWideHold tree, Flow.FoldIntent? intent, HoldersMet met)
    {
        if (intent is null)
        {
            TakenByHand(layout, record.Name, measured.Plan!.Own.Select(own => own.Path).Concat(RegistriesOf(measured.Rows.Batch.Rows)), met);
            return await WriteAsync(context, layout, record, path, seed, measured, tree, writes: null).ConfigureAwait(false);
        }

        var main = context.Layout.MainCheckoutRoot;
        Written written;

        intent.Writing(tree);

        try
        {
            using var writes = intent.Writes();
            written = await WriteAsync(context, layout, record, path, seed, measured, tree, writes).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // What it wrote before the throw is recorded all the same, still under the hold; where even that fails, the
            // write stays begun and unrecorded, which the step settles from the tree, and what goes on is the write's own
            // exception.
            try
            {
                await intent.WrittenAsync(main, tree).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Left writing: the step reads what it left from the tree, under the lock.
            }

            throw;
        }

        await intent.WrittenAsync(main, tree).ConfigureAwait(false);
        return written;
    }

    /// <summary>
    /// What a command that writes answers, once <paramref name="outcome"/> is known: its line in the agent's log, and each
    /// record it wrote beside its agent's own - the run's ledger, where it recorded what it took there - named after what
    /// it says, however it ended.
    /// </summary>
    private CommandOutcome Recorded(OrchestratorLayout layout, string agent, string command, CommandOutcome outcome, HoldersMet met)
        => _log.Record(layout, agent, command, met.Ledger is { } ledger ? outcome with { Details = [.. outcome.Details ?? [], $"ledger {ledger}"] } : outcome);

    /// <summary>
    /// Records, of an agent of a run, that a refresh or a move of its base is about to take in what the agent changed itself
    /// at each path <paramref name="planned"/> takes in, under its holds, right before it writes anything: what a step told
    /// before it, or, where a person ran it, only that it does (<see cref="TakenByHand"/>). Or why it does not go on, where
    /// what it takes in, or what the worktree holds there, is not what the step told: its trees moved between the two, and
    /// what was told is never recorded of another change.
    /// </summary>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="record">The agent.</param>
    /// <param name="worktree">Its worktree.</param>
    /// <param name="planned">What the verb measured under its hold.</param>
    /// <param name="told">What the step told; null where a person ran it.</param>
    /// <param name="done">What was not done, where it does not go on.</param>
    /// <param name="met">Told the ledger, and why it does not go on.</param>
    /// <param name="cancellationToken">Stops the reading of what the worktree holds, before anything is recorded.</param>
    private async Task<CommandOutcome?> TakingInAsync(
        OrchestratorLayout layout,
        AgentRecord record,
        string worktree,
        AgentPlanned planned,
        AgentOwnTold? told,
        string done,
        HoldersMet met,
        CancellationToken cancellationToken)
    {
        if (told is null)
        {
            TakenByHand(layout, record.Name, planned.TakenIn, met);
            return null;
        }

        // A path that is not read was told from no file, so there is none to hold it to.
        var read = (told.Own ?? []).Where(path => !path.Unread).ToList();
        IReadOnlyDictionary<string, FileIdentity?> holding;

        try
        {
            holding = await _fold.HoldingAsync(worktree, read.Select(path => path.Path), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CommandOutcome.Failed(HarnessExit.CommandFailed, $"{Agent(record)} was not {done}: what it holds cannot be read - {ex.Message.TrimEnd('.')}. Nothing was written.");
        }

        var moved = planned.TakenIn.Except(told.TakenIn, StringComparer.Ordinal)
            .Concat(told.TakenIn.Except(planned.TakenIn, StringComparer.Ordinal))
            .Concat(read.Where(path => holding.GetValueOrDefault(path.Path) != path.After).Select(path => path.Path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        if (moved.Count > 0)
        {
            met.Reasons = [RefusalKind.Other];
            return CommandOutcome.Refused(
                $"{Agent(record)} was not {done}: what it would take in of the agent's own change is not what was told before it - "
                + $"{string.Join(", ", moved.Select(path => $"'{path}'"))}. Nothing was written.");
        }

        Taking(layout, told.Instance, record.Name, told.Own?.Select(path => path.Path) ?? told.TakenIn, told.Changes, met);
        return null;
    }

    /// <summary>
    /// Records, of an agent of a run, that a command a person ran is about to take what the agent changed itself at
    /// <paramref name="paths"/> - fold it, take it in with what the main tree holds alike, or hand it over - under the
    /// command's holds, before it writes anything. No step told what it changed there, so the work item it is of holds a
    /// doubt at each of them, and never nothing (<see cref="Flow.ItemChanges"/>).
    /// </summary>
    private void TakenByHand(OrchestratorLayout layout, string agent, IEnumerable<string> paths, HoldersMet met)
        => Taking(layout, instance: null, agent, paths, told: null, met);

    /// <summary>
    /// Appends to the run's ledger that a command takes the agent's own change of <paramref name="paths"/>
    /// (<see cref="Flow.FoldLedger.Move"/>): nothing of no path, nor outside a run. Where it does, <paramref name="met"/> is
    /// told the ledger, which every exit after it names.
    /// </summary>
    private void Taking(OrchestratorLayout layout, string? instance, string agent, IEnumerable<string> paths, Flow.FlowOwnChanges? told, HoldersMet met)
    {
        if (paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } taken && _fileSystem.FileExists(layout.FlowFile))
        {
            _ = new Flow.FoldLedger(_store, _fileSystem, _clock).Move(layout, instance, agent, taken, told);
            met.Ledger = layout.FoldsFile;
        }
    }

    /// <summary>
    /// Writes a measured fold into the main tree, records what it wrote as shared, then applies the rows the agent declared
    /// anew and records them as applied, never interrupted: the rows as written and the seed as recorded, or - once anything
    /// is written - what stopped it, as a change begun and not finished. All of it under <paramref name="tree"/>, the main
    /// tree's lock its caller took before it measured, so what is written is what was weighed - the rows it applies among
    /// it, for they write the registries the repository keeps in its tree. What it writes into the main tree it writes down
    /// in <paramref name="writes"/> as it goes, where that is given, and there that it records it as shared before it does.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="tree"/> was let go: nothing is written outside the lock.</exception>
    private async Task<Written> WriteAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        string path,
        SeedRecord seed,
        Measured measured,
        MachineWideHold tree,
        Flow.FoldWrites? writes)
    {
        if (tree.Released)
        {
            throw new InvalidOperationException("a fold writes the main tree under the tree's lock alone, and the hold it was given was let go");
        }

        var main = context.Layout.MainCheckoutRoot;
        var plan = measured.Plan!;
        var applied = await _fold.ApplyAsync(main, path, plan, writes is null ? null : writes.Wrote).ConfigureAwait(false);
        var progress = $"after writing {applied.Written.Count} of {ReportText.Counted(plan.Written.Count, "path")}"
            + (plan.Merged.Count == 0 ? string.Empty : $", merging {applied.Merged.Count} of {plan.Merged.Count}")
            + $" and removing {applied.Deleted.Count} of {plan.Deleted.Count}"
            + (plan.Handed.Count == 0 ? string.Empty : $", then handing the agent {applied.Handed.Count} of {plan.Handed.Count} settled by hand");
        SeedRecord folded;
        IReadOnlyList<string> notes;

        try
        {
            var ledger = Ledger(layout, record.Name, seed);
            await _fold.FoldedAsync(ledger, plan, applied, main, path).ConfigureAwait(false);
            writes?.Sharing();
            (folded, notes) = WriteSeed(layout, record.Name, ledger);
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            return new Written(
                CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Folding {Lower(Agent(record))} wrote into the main tree {progress}, and its seed could not record what it wrote: "
                    + $"{ex.Message.TrimEnd('.')}. Its rows were not applied; run it again once that is dealt with - a fold run again finds what it "
                    + "wrote already in, records it, and measures the rest afresh.",
                    Records(layout, record)),
                measured.Rows,
                seed,
                [],
                applied,
                RowsApplied: false);
        }

        // What is said of the kept copies stands beside the records on every way out from here, named as they stand once
        // the seed is written: a fold may have kept the agent's first copies.
        IReadOnlyList<string> records = [.. notes, .. Records(layout, record)];

        if (applied.Stopped is { } why)
        {
            return new Written(
                CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"Folding {Lower(Agent(record))} stopped part way, {progress}: {why.TrimEnd('.')}. What it wrote is in the main tree and recorded "
                    + "as shared, and its rows were not applied; run it again once that is dealt with - a fold run again measures the rest afresh.",
                    records),
                measured.Rows,
                folded,
                notes,
                applied,
                RowsApplied: false);
        }

        if (measured.Request is not { Rows.Count: > 0 } request)
        {
            return new Written(null, measured.Rows, folded, notes, applied, RowsApplied: true);
        }

        AnchorBatch batch;

        try
        {
            batch = await _anchors.ApplyAsync(main, request, AnchorBatchMode.Apply, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            batch = new AnchorBatch(measured.Rows.Batch.Rows, []) { Failure = ex.Message.TrimEnd('.') };
        }

        var rows = measured.Rows with { Batch = batch };

        if (!batch.Succeeded)
        {
            return new Written(
                CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"{Agent(record)} is folded into the main tree, and applying its rows failed{(batch.Failure is { } failure ? $": {failure}" : string.Empty)}. Its "
                    + "worktree is kept. Correct the cause and run again: the fold finds its own writes recorded as shared, and a row already as declared "
                    + "is not written again.",
                    [.. OrchestrationReports.RowLines(batch), .. records]),
                rows,
                folded,
                notes,
                applied,
                RowsApplied: false);
        }

        try
        {
            var kept = (_store.ReadAppliedRows(layout, record.Name)?.Rows ?? []).ToDictionary(row => row.Id, StringComparer.Ordinal);

            foreach (var row in measured.All)
            {
                kept[row.Id] = row;
            }

            _store.WriteAppliedRows(layout, record.Name, new AppliedRowsRecord { Rows = [.. kept.Values.OrderBy(row => row.Id, StringComparer.Ordinal)] });
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            return new Written(
                CommandOutcome.Failed(
                    HarnessExit.Incomplete,
                    $"{Agent(record)} is folded into the main tree and its rows are in the registries, and the record of the rows it applied could not be "
                    + $"written: {ex.Message.TrimEnd('.')}. Run it again once that is dealt with: a row already as declared is recorded, not written again.",
                    [.. OrchestrationReports.RowLines(batch), .. records]),
                rows,
                folded,
                notes,
                applied,
                RowsApplied: true);
        }

        return new Written(null, rows, folded, notes, applied, RowsApplied: true);
    }

    /// <summary>
    /// Why a live agent's work cannot be folded as it stands - not whole, a move of its base that stopped part way, or a
    /// HEAD off its base - or its seed, where it can.
    /// </summary>
    private async Task<(CommandOutcome? Refusal, SeedRecord? Seed)> UnfoldableAsync(string main, OrchestratorLayout layout, AgentRecord record, string path, CancellationToken cancellationToken)
    {
        var seed = _store.ReadSeed(layout, record.Name);

        if (MakingUnfinished(record, seed) is { } unfinished)
        {
            return (CommandOutcome.Refused($"{Agent(record)} is not whole - making it stopped part way: {unfinished}."), null);
        }

        return await OffBaseAsync(main, record, path, cancellationToken).ConfigureAwait(false) is { } off ? (off.Refusal, null) : (null, seed);
    }

    /// <summary>
    /// Why an agent whose making stopped part way is not whole, and what finishes it or drops it; null where it is whole.
    /// The one wording of it, whichever command meets it.
    /// </summary>
    /// <param name="record">The agent's record.</param>
    /// <param name="seed">Its seed, or null where it was never seeded.</param>
    internal static string? MakingUnfinished(AgentRecord record, SeedRecord? seed)
        => record.Reads ? null
        : record.Base is null
            ? $"it records no commit its worktree was made from, so nothing of it can be measured; "
                + $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted")} drops it"
            : seed is null
                ? "it was never seeded, and its seed is what tells its work from what it was handed; "
                    + $"{OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name)} seeds it, with --empty where it is to be handed nothing"
            : seed.HandOverStopped is true
                ? "handing it the main tree's uncommitted state stopped part way, and its seed names only what it was handed; "
                    + $"{OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name, "--force")} hands it the rest"
                : null;

    /// <summary>The directories the anchor registries are kept in, relative to the tree: what an agent is refreshed with where no path is named.</summary>
    private async Task<IReadOnlyList<string>> RegistryDirectoriesAsync(HarnessContext context, CancellationToken cancellationToken)
    {
        var registries = await _anchorLocator.LocateAsync(context, cancellationToken).ConfigureAwait(false);

        return [.. registries.All
            .Select(registry => PathPatterns.Normalize(registry.RelativePath))
            .Select(relative => relative.Contains('/', StringComparison.Ordinal) ? relative[..relative.LastIndexOf('/')] : relative)
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The orchestrator named, in the main checkout's context, once what its steps left running once their starter has gone
    /// is ended - every command on an orchestrator's agents starts here; refused where it has no record.
    /// </summary>
    /// <param name="startDirectory">Where the command was typed.</param>
    /// <param name="orchestrator">The orchestrator's name.</param>
    /// <param name="command">The command, which the sweep's lines name.</param>
    /// <param name="cancellationToken">Stops the search for the repository.</param>
    private async Task<(HarnessContext Context, OrchestratorLayout Layout, OrchestratorRecord Record)> OrchestratorAsync(
        string startDirectory,
        string orchestrator,
        string command,
        CancellationToken cancellationToken)
    {
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, orchestrator);

        if (_store.ReadOrchestrator(layout) is not { } record)
        {
            throw new HarnessException(HarnessExit.Refused, OrchestrationReports.NoOrchestrator(orchestrator));
        }

        // Before anything else of it is read: what its steps left running once their starter has gone. What
        // it ended, every document this command answers with says, whatever it goes on to meet (EndedChildSessions).
        await _sessions.SweepAsync(layout, command).ConfigureAwait(false);

        return (context, layout, record);
    }

    /// <summary>The agent named, of the orchestrator named, with its record: every command on an existing agent starts here.</summary>
    private async Task<AgentAt> FindAsync(string startDirectory, string orchestrator, string agent, string command, CancellationToken cancellationToken)
    {
        var (context, layout, _) = await OrchestratorAsync(startDirectory, orchestrator, command, cancellationToken).ConfigureAwait(false);

        return _store.ReadAgent(layout, agent) is { } record
            ? new AgentAt(null, context, layout, record)
            : new AgentAt(CommandOutcome.Refused($"Orchestrator '{orchestrator}' has no agent named '{agent}'."));
    }

    /// <summary>A live agent whose worktree git records as its own, and whose making finished: what seeding, refreshing and folding work on.</summary>
    private async Task<AgentAt> LiveAgentAsync(string startDirectory, string orchestrator, string agent, string command, CancellationToken cancellationToken)
    {
        var found = await FindAsync(startDirectory, orchestrator, agent, command, cancellationToken).ConfigureAwait(false);

        if (found.Refusal is not null)
        {
            return found;
        }

        var (context, record) = (found.Context!, found.Record!);

        if (record.State != AgentStates.Live)
        {
            return new AgentAt(CommandOutcome.Refused(
                record.State == AgentStates.Closed
                    ? $"{Agent(record)} is closed: its deletion began, and it is never seeded, refreshed or folded again. "
                        + $"{OrchestrationReports.DeleteAgentLine(orchestrator, agent)} finishes deleting it."
                    : $"{Agent(record)} was deleted at {OrchestrationReports.Moment(record.DeletedAt!.Value)}."));
        }

        // An agent that only reads is never seeded, refreshed, rebased or folded, and git is asked nothing about it - only
        // the repository was found, as every command finds it: this one refusal is every verb's.
        if (record.Reads)
        {
            return new AgentAt(CommandOutcome.Refused(
                $"{Agent(record)} only reads: its tree is the main checkout's HEAD, or the commit its step names, as each of its steps starts, and there is nothing of it to seed, "
                + "refresh, rebase or fold."));
        }

        var (path, moved) = WorktreeOf(context, record);

        if (moved is not null)
        {
            return new AgentAt(CommandOutcome.Refused(moved));
        }

        var standing = await StandingAsync(context, record, path, cancellationToken).ConfigureAwait(false);

        if (standing.Kind != Standing.Registered)
        {
            return new AgentAt(CommandOutcome.Refused(Unusable(record, path, standing)));
        }

        // Seeding is how an agent never seeded is made whole, so only a missing base refuses here.
        if (record.Base is null)
        {
            return new AgentAt(CommandOutcome.Refused($"{Agent(record)} is not whole - making it stopped part way: {MakingUnfinished(record, seed: null)}."));
        }

        if (record.OwnRepository && await UnkeptAsync(context, record, cancellationToken).ConfigureAwait(false) is { } unkept)
        {
            return new AgentAt(CommandOutcome.Refused(unkept));
        }

        return found with { Path = path };
    }

    /// <summary>
    /// Why the commit an agent's repository stands on is not kept alive in the main checkout's store, which the repository
    /// borrows it from; null where it is: a keepalive ref - the base's, or a move's under way - names it there.
    /// </summary>
    /// <remarks>
    /// Kept by nothing, the commit goes with the main checkout's next prune once its branch has moved on, and every question
    /// asked of the agent's repository then answers "bad object" - never another commit's content. One removed by hand, or
    /// by a rewrite of the main checkout's history, is said with the way back while the commit is still there.
    /// </remarks>
    private async Task<string?> UnkeptAsync(HarnessContext context, AgentRecord record, CancellationToken cancellationToken)
    {
        var main = context.Layout.MainCheckoutRoot;
        var name = record.Worktree!;
        var reference = WorktreeKeepalive.BaseRef(name);

        try
        {
            if (await WorktreeKeepalive.ReadBaseAsync(_gitClient, main, name, cancellationToken).ConfigureAwait(false) == record.Base
                || await WorktreeKeepalive.ReadMovingAsync(_gitClient, main, name, cancellationToken).ConfigureAwait(false) == record.Base)
            {
                return null;
            }

            var there = await _gitClient.ResolveCommitAsync(main, record.Base!, cancellationToken).ConfigureAwait(false) is not null;

            return $"{Agent(record)}: the main checkout keeps nothing alive at '{reference}' for {OrchestrationReports.Base(record.Base!)}, the commit its "
                + "repository stands on and borrows from the main checkout's store. Nothing was read, written or removed: "
                + (there
                    ? $"'git -C {ReportText.Printable(main)} update-ref {reference} {record.Base}' keeps it again, while it is there"
                    : $"the commit is gone from the main checkout's store, so {OrchestrationReports.Line(WorktreeService.DeleteCommand, name, "--force")} removes its "
                        + $"repository, once what it holds is copied out, and {OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted")} then drops the agent")
                + ".";
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.CommandFailed)
        {
            return $"{Agent(record)}: whether the main checkout keeps alive the commit its repository stands on, {OrchestrationReports.Base(record.Base!)}, "
                + $"cannot be told: {ex.Message.TrimEnd('.')}. Nothing was read, written or removed.";
        }
    }

    /// <summary>
    /// Where the tree of an agent that only reads is, or is made: as <see cref="WorktreeOf"/> says for any agent - under the
    /// worktrees root its record names, which the configuration must still name - and, where its record names none, as one
    /// an older tool wrote, under the root the configuration names, where its next step's start makes it.
    /// </summary>
    private static (string Path, string? Moved) TreeOf(HarnessContext context, AgentRecord record)
        => record.WorktreesRoot is null
            ? (WorktreeAddress.Nested(record.Orchestrator, record.Name).PathUnder(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root)), null)
            : WorktreeOf(context, record);

    /// <summary>
    /// Where an agent's worktree is: under the worktrees root it was made under, which the configuration must still name,
    /// since delete-worktree looks for it under the root the configuration names. Why not, where it does not. Asked only of
    /// a record that names its worktrees root (<see cref="TreeOf"/>).
    /// </summary>
    private static (string Path, string? Moved) WorktreeOf(HarnessContext context, AgentRecord record)
    {
        var configured = PathPatterns.Normalize(context.Config.Worktrees.Root);
        var path = record.WorktreePath(context.Layout)!;

        return string.Equals(configured, record.WorktreesRoot, StringComparison.Ordinal)
            ? (path, null)
            : (path, $"{Agent(record)}'s worktree was made under worktrees root '{record.WorktreesRoot}', and the configuration names '{configured}' now, "
                + $"where delete-worktree looks for it. Nothing was read, written or removed: name '{record.WorktreesRoot}' as worktrees.root again while "
                + "the agent's worktree is there.");
    }

    /// <summary>What the directory at an agent's worktree path is to git (<see cref="AgentWorktrees.StandingAsync"/>).</summary>
    private Task<WorktreeStanding> StandingAsync(HarnessContext context, AgentRecord record, string path, CancellationToken cancellationToken)
        => AgentWorktrees.StandingAsync(_fileSystem, Inspector(), context.Layout.MainCheckoutRoot, record, path, cancellationToken);

    /// <summary>Why an agent's worktree cannot be worked on as it stands.</summary>
    private static string Unusable(AgentRecord record, string path, WorktreeStanding standing) => standing.Kind switch
    {
        Standing.Gone => $"{Agent(record)} has no worktree at '{path}'; {OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted")} deletes it with nothing folded.",
        Standing.Husk => $"{Agent(record)}: '{path}' is no worktree - {standing.Why} - so every question asked of it would be answered by the main tree. "
            + "Nothing was read, written or removed. What a removal that stopped part way leaves is finished by "
            + $"{OrchestrationReports.Line(WorktreeService.DeleteCommand, WorktreeAddress.Nested(record.Orchestrator, record.Name).Name, "--force")} once what it holds is kept.",
        Standing.Foreign => $"{Agent(record)}: '{path}' is not a worktree of this repository - {standing.Why}. Nothing was read, written or removed.",
        Standing.Moved => $"{Agent(record)}: {standing.Why}. Nothing was read, written or removed.",
        _ => $"Whether '{path}', the worktree of {Lower(Agent(record))}, is a worktree of this repository cannot be told: {standing.Why?.TrimEnd('.')}. Nothing was read, written or removed.",
    };

    /// <summary>
    /// The answer a dry run gives: what the verb composed - its lines named with who holds what its <c>--apply</c> takes,
    /// every holder, whether the dry run is otherwise refused or not - and the code the one rule gives it. As one document
    /// where <paramref name="json"/> asks.
    /// </summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="command">The command whose --apply takes the trees.</param>
    /// <param name="planned">What the verb composed: its summary and its lines, or the failure or refusal it met.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="trees">The trees its --apply takes, by their own paths.</param>
    private CommandOutcome Dry(bool json, HarnessLayout layout, string command, CommandOutcome planned, RequestStanding? standing, params string[] trees)
        => Dry(json, layout, command, planned, standing, Typed.None, trees);

    /// <summary>The answer a dry run gives, with the consents its request lacks and the reasons it is refused for, typed.</summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="command">The command whose --apply takes the trees.</param>
    /// <param name="planned">What the verb composed: its summary and its lines, or the failure or refusal it met.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="trees">The trees its --apply takes, by their own paths.</param>
    private CommandOutcome Dry(bool json, HarnessLayout layout, string command, CommandOutcome planned, RequestStanding? standing, Typed typed, params string[] trees)
    {
        ArgumentNullException.ThrowIfNull(planned);

        var holders = _treeHolders.Read(layout, _runLock.LocalTreesWhole(command, RunId.New(), trees), [], []);

        return Dry(json, planned, standing, typed, holders);
    }

    /// <summary>The answer a dry run gives, its holders already read.</summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="planned">What the verb composed.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="holders">Who holds what its --apply takes.</param>
    private static CommandOutcome Dry(bool json, CommandOutcome planned, RequestStanding? standing, Typed typed, TreeHeld holders)
    {
        var answer = DryRuns.Answer(
            planned with { Details = [.. planned.Details ?? [], .. HolderLines(holders)] },
            standing,
            holders);

        // The facts ride the answer whatever form it is asked in: a step of a run will read them typed, and the document
        // is them serialised. The reasons follow the answer's standing, not the measure's: one the one rule made refused -
        // copies its removal cannot take - is refused for something no measure typed.
        var facts = new AgentVerbFacts(
            answer.Outcome.ExitCode,
            answer.Outcome.Message,
            Applied: false,
            answer.Standing,
            holders,
            answer.Outcome.Details ?? [],
            typed.Needs,
            Reasons(answer.Standing, typed.Reasons),
            Folded: null,
            typed.Planned);

        return json ? OrchestrationReports.Document(answer.Outcome, facts) : answer.Outcome with { Facts = facts };
    }

    /// <summary>
    /// The answer a dry run of a deletion gives, asked with the removal's own questions whatever the agent's state: the
    /// copies hosts keep of its worktree - asked for by their own requests, as the removal asks it - what would be left
    /// of the copies kept in the worktree itself, each line in its family's own words, and who holds the trees its
    /// <c>--apply</c> takes, spelled as that --apply spells them. A copy a run or a sweep holds does not refuse the
    /// --apply, which goes as far as the removal and leaves it unfinished; what is kept in the worktree that the removal
    /// cannot take as it stands leaves it unfinished too, until that is put right; a directory there no sync made goes
    /// with the worktree, and is only said. A record of host copies that cannot be read refuses it, as its --apply is
    /// refused reading that record before it writes anything (<see cref="HostCopiesOf"/>), with the lines it weighed and
    /// who holds the trees that --apply takes.
    /// </summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="target">The agent whose deletion is asked about.</param>
    /// <param name="planned">What the dry run composed: its summary and its lines.</param>
    /// <param name="standing">How the request stands.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <param name="trees">The trees its --apply takes, by their own paths.</param>
    private async Task<CommandOutcome> DryRemovalAsync(bool json, Target target, CommandOutcome planned, RequestStanding? standing, Typed typed, CancellationToken cancellationToken, params string[] trees)
    {
        ArgumentNullException.ThrowIfNull(planned);

        var layout = target.Context.Layout;
        var (copies, unread) = HostCopiesOf(target);

        if (unread is not null)
        {
            return Dry(json, unread with { Details = planned.Details }, RequestStanding.Refused, typed with { Reasons = [] }, _treeHolders.Read(layout, _runLock.LocalTreesWhole(DeleteCommand, RunId.New(), trees), [], []));
        }

        var leftInIt = await _worktrees.CopiesHeldAsync(target.Address.Name, layout, target.Path, cancellationToken).ConfigureAwait(false);

        // The lock is asked once, for the trees and the hosts' copies alike, so a lock that cannot be read is said by the one
        // rule's row for it; and what is kept in the worktree that the removal cannot take as it stands is weighed by that
        // rule, in its order, with every holder: below a lock that cannot be read and a tree a run holds, either of which
        // refuses the --apply before it goes anywhere near the removal.
        return Dry(json, planned, standing, typed, _treeHolders.Read(layout, _runLock.LocalTreesWhole(DeleteCommand, RunId.New(), trees), copies, leftInIt));
    }

    /// <summary>
    /// The locks the removal of the copies hosts keep of the agent's worktree takes, read from the record of host copies -
    /// by a dry run of the deletion, and by its --apply before it writes anything; or, where that record cannot be read,
    /// the refusal both give: no removal could tell which copies are the worktree's to remove, and one that went ahead would
    /// leave the agent closed and its removal unfinished.
    /// </summary>
    /// <param name="target">The agent being deleted.</param>
    private (IReadOnlyList<LockRequest> Copies, CommandOutcome? Unread) HostCopiesOf(Target target)
    {
        try
        {
            return (_hostCopies.RemovalLocks(target.Context, target.Address.CopyName, target.Path, RunId.New()), null);
        }
        catch (HarnessException ex)
        {
            return ([], CommandOutcome.Refused($"{Agent(target.Record)} was not deleted: {ex.Message.TrimEnd('.')}. Nothing was removed."));
        }
    }

    /// <summary>
    /// Every holder, as the dry runs' lines say them, and what the families of copies say would be left: a holder of a copy
    /// kept in the worktree is named on its family's line, never on a <c>held now:</c> line besides.
    /// </summary>
    /// <param name="holders">Who holds what the --apply takes.</param>
    private static IReadOnlyList<string> HolderLines(TreeHeld holders)
    {
        List<string> lines =
        [
            .. holders.Holders.Where(holder => !holder.HoldsKeptCopy).Select(holder => $"held now: {holder.Said}"),
            .. holders.KeptCopies.Select(line => line.Line),
        ];

        if (holders.StandingUnread is { } unread)
        {
            lines.Add($"where each run's leg stands cannot be told: {unread}");
        }

        return lines;
    }

    /// <summary>
    /// How a request stands that was answered rather than planned: sound where it went through, refused where something of
    /// it must be put right, and nothing said where what it weighs could not be read or it stopped part way.
    /// </summary>
    /// <param name="outcome">The outcome an --apply met.</param>
    private static RequestStanding? StandingOfApply(CommandOutcome outcome)
        => outcome.Succeeded
            ? RequestStanding.Sound
            : outcome.ExitCode is HarnessExit.Refused or HarnessExit.UsageError ? RequestStanding.Refused : null;

    /// <summary>
    /// What fold-agent, refresh-agent, rebase-agent or delete-agent answers once its outcome is in: one document where
    /// <paramref name="json"/> asks and the outcome brings none - an --apply refused at its hold sound, nothing in it to
    /// correct, the run it met in heldNow, as its dry run at that moment answers; any other as it stands, nobody asked -
    /// and the outcome itself otherwise. Either way the answer carries its facts, composed here: what a dry run already
    /// knew keeps what it knew, and what an --apply wrote rides with it.
    /// </summary>
    /// <param name="answered">The outcome, with its log's line where an --apply wrote one.</param>
    /// <param name="apply">Whether --apply was given.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="met">The run the --apply's hold met, where one was in its way, and what it folded, where it folded.</param>
    private static CommandOutcome Answered(CommandOutcome answered, bool apply, bool json, HoldersMet met)
    {
        var had = answered.Facts as AgentVerbFacts;
        var standing = had?.Standing ?? (met.Held is null ? StandingOfApply(answered) : RequestStanding.Sound);
        var facts = new AgentVerbFacts(
            answered.ExitCode,
            answered.Message,
            apply,
            standing,
            had?.Holders ?? met.Held,
            answered.Details ?? [],
            had?.Needs ?? [],
            had?.Refusals ?? Reasons(standing, met.Reasons),
            met.Folded ?? had?.Folded,
            had?.Planned ?? met.Planned,
            met.Waited);

        return json && answered.Data.Count == 0
            ? OrchestrationReports.Document(answered, facts)
            : answered with { Facts = facts };
    }

    /// <summary>
    /// What fold-agent, refresh-agent, rebase-agent or delete-agent answers where it stopped before anything was weighed -
    /// its arguments a usage error, its agent not found or not one the verb works on: facts that say exactly that -
    /// nothing applied, no standing, nobody asked, no lines, nothing needed and no reason typed - and, where
    /// <paramref name="json"/> asks, the document's stopped form, which says the same as the command's plumbing says it
    /// for every exit that brings no document.
    /// </summary>
    /// <param name="stopped">The usage error or the refusal it stopped with.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    private static CommandOutcome Answered(CommandOutcome stopped, bool json)
    {
        var facts = new AgentVerbFacts(stopped.ExitCode, stopped.Message, Applied: false, Standing: null, Holders: null, Lines: [], Needs: [], Refusals: []);

        return json && stopped.Data.Count == 0
            ? stopped with { Data = [OrchestrationReports.Stopped(stopped.ExitCode, stopped.Message)], Quiet = true, Facts = facts }
            : stopped with { Facts = facts };
    }

    /// <summary>
    /// The main tree's lock, taken for an engine write as every one takes it (<see cref="MainTreeWriteLock"/>): waited for
    /// as long as <paramref name="cancellationToken"/> leaves it - a side-task's command can run long - and how long it
    /// waited told to <paramref name="met"/>, which the step's record says. The command's stop ends the wait with nothing
    /// weighed or written; the hold is the one its whole write is made under.
    /// </summary>
    /// <exception cref="OperationCanceledException">The command was stopped while it waited.</exception>
    private static async Task<MachineWideHold> TreeAsync(string main, HoldersMet met, CancellationToken cancellationToken)
    {
        var tree = await MainTreeWriteLock.HoldAsync(main, cancellationToken).ConfigureAwait(false)
            ?? throw new OperationCanceledException(cancellationToken);

        met.Waited = tree.Waited;
        return tree;
    }

    /// <summary>
    /// Takes each of <paramref name="trees"/> on this machine whole, as a sync takes a copy: no leg builds in it, and no other
    /// fold, seed or deletion writes it, meanwhile. All of them, or none; the run's id names what it keeps. Where a run is in
    /// the way, <paramref name="met"/> - where given - is told that run, as a dry run at that moment names it.
    /// </summary>
    private async Task<Hold> HoldAsync(HarnessLayout layout, string command, HoldersMet? met, CancellationToken cancellationToken, params string[] trees)
    {
        var runId = RunId.New();
        var handles = new List<RunLockHandle>();

        foreach (var request in _runLock.LocalTreesWhole(command, runId, trees))
        {
            var attempt = await _runLock.TryAcquireAsync(layout, request, cancellationToken).ConfigureAwait(false);

            if (attempt.Handle is not { } handle)
            {
                await new Handles(handles).DisposeAsync().ConfigureAwait(false);
                var refused = _treeHolders.Refused(request, attempt.Holder!);

                if (met is not null)
                {
                    met.Held = refused.Held;
                }

                return new Hold(new Handles([]), CommandOutcome.Refused($"{refused.Said} Nothing was changed; run it again once that is done.")
                with
                {
                    // A run in the way is waited out, not put right: the caller that can try again knows to.
                    Cause = OutcomeCause.LockHeld,
                }, runId);
            }

            handles.Add(handle);
        }

        return new Hold(new Handles(handles), null, runId);
    }

    /// <summary>
    /// Copies the agent's Claude transcripts into its orchestrator's logs directory: the lines that say what was kept and
    /// where, and why a transcript found could not be kept. None found, or a directory that could not be looked in, is said
    /// and stops nothing.
    /// </summary>
    private async Task<(IReadOnlyList<string> Lines, string? Failed)> TranscriptsAsync(OrchestratorLayout layout, AgentRecord record)
    {
        if (record.Session is null)
        {
            return ([TranscriptsPlan(record)], null);
        }

        var kept = await _transcripts.CopyAsync(record.Session, layout.TranscriptsDirectory(record.Name), CancellationToken.None).ConfigureAwait(false);
        var lines = new List<string>
        {
            kept.Kept.Count == 0 && kept.Failed is null
                ? $"no transcript of session {record.Session} was found under '{kept.Searched}'"
                : $"kept {ReportText.Counted(kept.Kept.Count, "transcript file")} of session {record.Session} in '{layout.TranscriptsDirectory(record.Name)}', each read back",
        };

        lines.AddRange(kept.Unread.Select(unread => $"a directory transcripts may be in could not be looked in: {unread}"));

        return (lines, kept.Failed);
    }

    /// <summary>
    /// What deleting an agent says of its transcripts before it looks: whose it looks for, or that it looks for none - and
    /// how one is recorded, save for an agent that only reads, which never records one.
    /// </summary>
    private static string TranscriptsPlan(AgentRecord record)
        => record.Session is not null
            ? $"transcripts: session {record.Session}'s, where Claude Code keeps them"
            : record.Reads
                ? "no Claude session is recorded for it - an agent that only reads records none - so no transcript is looked for"
                : $"no Claude session is recorded for it, so no transcript is looked for; {OrchestrationReports.Line(CreateCommand, record.Orchestrator, record.Name, "--model", record.Model, "--session", "<id>")} records one";

    private static string EvidenceLine(EvidenceKept kept, string destination)
        => (kept.Kept.Count == 0 ? "its evidence roots held nothing to keep" : $"kept {ReportText.Counted(kept.Kept.Count, "evidence file")} in '{destination}', each proved")
            + (kept.Linked.Count == 0 ? string.Empty : $"; {string.Join(", ", kept.Linked)} {(kept.Linked.Count == 1 ? "is a link" : "are links")}, and what a link leads to stays where it is");

    /// <summary>
    /// What a hand-over leaves out, said: an untracked directory git will not look into, and a symbolic link the main tree
    /// committed, are never handed to an agent.
    /// </summary>
    private static IEnumerable<string> NotHanded(Handable handable)
        => [
            .. handable.Directories.Count == 0
                ? Array.Empty<string>()
                : [$"not handed: {Names.All(handable.Directories)} - a directory git will not look into, a repository of its own, which a fold never moves"],
            .. handable.Links.Count == 0
                ? Array.Empty<string>()
                : [$"not handed: {Names.All(handable.Links)} - a symbolic link the main tree committed, never handed as the file it leads to; rebase-agent "
                    + "brings it in as git holds it"],
        ];

    /// <summary>
    /// A hand-over refused for what the agent holds of its own in its way, <paramref name="own"/>: written over, or through
    /// a link out of its worktree.
    /// </summary>
    private static CommandOutcome InTheWay(string doing, AgentRecord record, IReadOnlyList<string> own)
        => CommandOutcome.Refused(
            $"{doing} {Lower(Agent(record))} would write over or through {ReportText.Counted(own.Count, "path")} of its own - {Names.All(own)} - where the main tree "
            + "holds a directory, or a file in place of the directory they are in: move them aside, and run again. Nothing was written.");

    /// <summary>What brings in what a live agent is refused for in a submodule of its worktree, where the main tree committed it.</summary>
    private const string ByRebasing = "where the main tree committed them, rebase-agent brings them in as git holds them";

    /// <summary>What a hand-over refused before anything was written leaves.</summary>
    private const string NothingWritten = "Nothing was written.";

    /// <summary>
    /// A hand-over refused for what it would write into or remove from a submodule of the agent's worktree,
    /// <paramref name="paths"/>: another repository, which no hand-over writes into.
    /// </summary>
    /// <param name="doing">What would hand them over, to open the sentence.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="orchestrator">Its orchestrator's name.</param>
    /// <param name="paths">Each path, with the submodule it is or lies in.</param>
    /// <param name="remedy">What brings them in instead.</param>
    /// <param name="nothing">What was left as it was, as a sentence.</param>
    private static CommandOutcome InSubmodules(string doing, string agent, string orchestrator, IReadOnlyList<SubmodulePath> paths, string remedy, string nothing)
        => CommandOutcome.Refused(
            $"{doing} agent '{agent}' of '{orchestrator}' would write into or remove from {ReportText.Counted(paths.Count, "path")} of a submodule of its worktree - "
            + $"{Names.All([.. paths.Select(path => path.Path == path.Submodule ? $"'{path.Path}'" : $"'{path.Path}' in '{path.Submodule}'")])} - a "
            + $"repository of its own, which a hand-over never writes into or removes from: {remedy}. {nothing}");

    /// <summary>Where the agent's records are, as every exit after one is written names them: each that is there.</summary>
    private string[] Records(OrchestratorLayout layout, AgentRecord record)
        => [
            $"record {layout.AgentRecordFile(record.Name)}",
            .. SeedRecords(layout, record.Name),
            .. _fileSystem.FileExists(layout.AppliedRowsFile(record.Name)) ? [$"applied rows {layout.AppliedRowsFile(record.Name)}"] : Array.Empty<string>(),
        ];

    /// <summary>
    /// Where the agent's seed and the bytes kept beside it are, as every exit of a command that writes them names them: each
    /// that is there.
    /// </summary>
    private string[] SeedRecords(OrchestratorLayout layout, string agent)
        => [
            .. _fileSystem.FileExists(layout.SeedFile(agent)) ? [$"seed {layout.SeedFile(agent)}"] : Array.Empty<string>(),
            .. _fileSystem.DirectoryExists(layout.SharedDirectory(agent)) ? [$"shared {layout.SharedDirectory(agent)}"] : Array.Empty<string>(),
        ];

    private string? StandsIn(string path)
    {
        var here = _processContext.CurrentDirectory;

        try
        {
            return PathContainment.IsInsideOrSame(_fileSystem.ResolveLinks(path), _fileSystem.ResolveLinks(here), _platform.PathComparison) ? here : null;
        }
        catch (IOException)
        {
            return PathContainment.IsInsideOrSame(path, here, _platform.PathComparison) ? here : null;
        }
    }

    private WorktreeInspector Inspector() => new(_gitClient, _fileSystem, _platform, _output);

    /// <summary>
    /// The recorder of what <paramref name="agent"/> shares with the main tree, starting from <paramref name="seed"/>, its
    /// bytes kept beside its seed.
    /// </summary>
    private SharedLedger Ledger(OrchestratorLayout layout, string agent, SeedRecord seed) => new(seed, Copies(layout, agent));

    /// <summary>The bytes <paramref name="agent"/> shares with the main tree, kept beside its seed.</summary>
    private SharedCopies Copies(OrchestratorLayout layout, string agent) => new(_fileSystem, _permissions, layout, agent);

    /// <summary>What measures a three-way merge of a path both trees changed, for one agent and one command.</summary>
    /// <param name="context">The repository, whose main checkout's history is read where no copy of shared bytes was kept.</param>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="agent">The agent, whose kept copies are what both trees held at a shared path.</param>
    /// <param name="keeping">Whether bytes found in that history are kept: true of a command that goes on to write.</param>
    private TwoChanges Changes(HarnessContext context, OrchestratorLayout layout, string agent, bool keeping)
        => new(_gitClient, _fileSystem, _sync, Copies(layout, agent), context.Layout.MainCheckoutRoot, keeping);

    /// <summary>
    /// Writes what <paramref name="ledger"/> recorded as the agent's seed, then prunes the bytes kept beside it to what that
    /// seed names: the last two of a command's writes, after the trees and the kept copies, so that, stopped anywhere, the
    /// seed never names a path the trees do not hold as recorded. Every command that writes a seed writes it here.
    /// </summary>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="ledger">What the command recorded.</param>
    /// <param name="handOverStopped">
    /// Whether the seed says its hand-over stopped part way as the agent was made (<see cref="SeedRecord.HandOverStopped"/>);
    /// false keeps what the seed the ledger started from says.
    /// </param>
    /// <returns>
    /// The seed written, and what is said of the kept copies: each path whose bytes could not be kept, and each copy the
    /// seed no longer names that could not be removed.
    /// </returns>
    private (SeedRecord Seed, IReadOnlyList<string> Notes) WriteSeed(OrchestratorLayout layout, string agent, SharedLedger ledger, bool handOverStopped = false)
    {
        var seed = handOverStopped ? ledger.Build() with { HandOverStopped = true } : ledger.Build();
        _store.WriteSeed(layout, agent, seed);

        return (seed, [.. ledger.NotKept, .. ledger.Kept.Prune(seed)]);
    }

    private static IReadOnlyList<string> Floor(HarnessContext context) => TreeFloor.OfAgentMoves(context.Config.Worktrees.Root);

    private static string? Shape(string orchestrator, string agent)
        => OrchestrationRules.NameProblem(orchestrator)
            ?? OrchestrationRules.NameProblem(agent)
            ?? OrchestrationRules.AgentNameProblem(orchestrator, agent);

    /// <summary>
    /// Whether <paramref name="exception"/> is one a step after a first write can meet and must answer, rather than let
    /// escape: the file system's, git's and the tool's own refusals, a record that does not read, and a configuration that
    /// no longer loads - a fold can bring a change of it into the main tree.
    /// </summary>
    private static bool Unfinished(Exception exception)
        => exception is IOException or UnauthorizedAccessException or HarnessException or JsonException or ConfigException;

    private static string Agent(AgentRecord record) => $"Agent '{record.Name}' of '{record.Orchestrator}'";

    /// <summary>A sentence's opening words, to follow others.</summary>
    private static string Lower(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    /// <summary>
    /// An agent that cannot be worked with as it stands: where a move of its base that its record names stopped part way was
    /// going, which rebase-agent finishes, or none - a HEAD off its base; and why it cannot be folded, deleted, seeded or
    /// refreshed as it stands - nor moved, where no move is under way.
    /// </summary>
    private sealed record HeadMoved
    {
        private HeadMoved(string? stoppedAt, CommandOutcome refusal) => (StoppedAt, Refusal) = (stoppedAt, refusal);

        /// <summary>Where a move of its base that its record says stopped part way was going; null where it is no such move.</summary>
        public string? StoppedAt { get; }

        /// <summary>Why it cannot be worked with as it stands.</summary>
        public CommandOutcome Refusal { get; }

        /// <summary>A move of its base that its record says stopped part way, going to <paramref name="at"/>.</summary>
        public static HeadMoved Stopped(string at, CommandOutcome refusal) => new(at, refusal);

        /// <summary>Anything else: nothing here finishes it.</summary>
        public static HeadMoved Refusing(CommandOutcome refusal) => new(null, refusal);
    }

    /// <summary>An agent found - or a live one to work on, with its worktree - or why it cannot be.</summary>
    private sealed record AgentAt(
        CommandOutcome? Refusal,
        HarnessContext? Context = null,
        OrchestratorLayout? Layout = null,
        AgentRecord? Record = null,
        string? Path = null);

    /// <summary>An agent being deleted, and what its worktree is.</summary>
    private sealed record Target(HarnessContext Context, OrchestratorLayout Layout, AgentRecord Record, WorktreeAddress Address, string Path, WorktreeStanding Standing);

    /// <summary>
    /// An agent's fold and rows, measured: the rows declared anew with what applying them is allowed - null where they were
    /// never weighed - every row declared, and why they cannot be written where they cannot.
    /// </summary>
    private sealed record Measured(FoldPlan? Plan, AnchorBatchRequest? Request, IReadOnlyList<AnchorRowDeclaration> All, AgentRowsPlan Rows, CommandOutcome? Refusal);

    /// <summary>
    /// What writing a measured fold answered, and what it did, on every exit: why it stopped where it did, its rows as they
    /// were applied, its seed as recorded, the fold's own paths as far as it wrote them, and its notes.
    /// </summary>
    /// <param name="Failure">Why it stopped part way; null where it wrote everything.</param>
    /// <param name="Rows">The rows as applying them left them.</param>
    /// <param name="Seed">The seed as recorded.</param>
    /// <param name="Notes">What is said of the kept copies beside the records.</param>
    /// <param name="Applied">What the fold wrote, merged, removed and handed into the trees, as far as it went - all of it, or part where it stopped part way.</param>
    /// <param name="RowsApplied">Whether its rows are in the registries: false where it stopped before applying them, or applying them failed and was put back.</param>
    private sealed record Written(CommandOutcome? Failure, AgentRowsPlan Rows, SeedRecord Seed, IReadOnlyList<string> Notes, FoldApplied Applied, bool RowsApplied);

    /// <inheritdoc cref="IAgentService.CreateAsync(AgentCreateRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentCreated>> CreateAsync(AgentCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<AgentCreated>.From(
            await CreateAsync(
                request.StartDirectory,
                request.Orchestrator,
                request.Agent,
                request.Model,
                request.Empty,
                request.Session,
                request.ReadsOnly,
                cancellationToken,
                request.ReadiedFor).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IAgentService.ReadyAsync(AgentReadyRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentReady>> ReadyAsync(AgentReadyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Shape(request.Orchestrator, request.Agent) is { } shape)
        {
            return UseCaseResult<AgentReady>.From(CommandOutcome.Usage(shape));
        }

        var found = await FindAsync(request.StartDirectory, request.Orchestrator, request.Agent, ReadyLine, cancellationToken).ConfigureAwait(false);

        if (found.Refusal is { } refusal)
        {
            return UseCaseResult<AgentReady>.From(refusal);
        }

        var (context, layout, record) = (found.Context!, found.Layout!, found.Record!);

        if (record.State != AgentStates.Live)
        {
            return UseCaseResult<AgentReady>.From(CommandOutcome.Refused(
                $"{Agent(record)} is {record.State}: a tree is brought to the main checkout's HEAD, or to the commit asked, only for a live agent that only reads. Nothing was changed."));
        }

        if (!record.Reads)
        {
            return UseCaseResult<AgentReady>.From(CommandOutcome.Refused(
                $"{Agent(record)} has a worktree whose work is folded: only the tree of an agent that only reads is brought to the main checkout's HEAD, "
                + "or to the commit asked, whatever was written in it discarded. Nothing was changed."));
        }

        // The commit asked is read before anything is held or written, as git reads a commit: a value that names none -
        // blank, as a template filled to nothing is, or one the repository does not hold - is refused, never read as the
        // main checkout's HEAD in its place, and the tree is left as it stands.
        string? commit = null;

        if (request.Commit is { } asked)
        {
            if (string.IsNullOrWhiteSpace(asked))
            {
                return UseCaseResult<AgentReady>.From(CommandOutcome.Refused(
                    $"The commit asked for the tree of {Lower(Agent(record))} is blank, and names no commit; name one the repository holds. Nothing was changed."));
            }

            commit = await _gitClient.ResolveCommitAsync(context.Layout.MainCheckoutRoot, asked.Trim(), cancellationToken).ConfigureAwait(false);

            if (commit is null)
            {
                return UseCaseResult<AgentReady>.From(CommandOutcome.Refused(
                    $"'{ReportText.Printable(asked)}', the commit asked for the tree of {Lower(Agent(record))}, names no commit of the repository; "
                    + "name one the main checkout's repository holds. Nothing was changed."));
            }
        }

        return UseCaseResult<AgentReady>.From(
            _log.Record(layout, record.Name, ReadyLine, await ReadyTreeAsync(context, layout, record, ReadyLine, commit, request.Commit, request.For, cancellationToken).ConfigureAwait(false)));
    }

    /// <summary>
    /// Brings the tree of an agent that only reads to the main checkout's HEAD - or to <paramref name="commit"/>, where one
    /// was asked - held while it is written as every agent's worktree is: made where nothing is at its path - by the one
    /// making of every agent's tree (<see cref="IWorktreeService.CreateAtAsync"/>), at the main checkout's HEAD, and brought
    /// on to the commit asked where that is another - else, where its repository stands there, brought to that commit with
    /// whatever the agent wrote there before discarded (<see cref="BringToAsync"/>); anything else there is refused, nothing
    /// read, written or removed. Before the making or the bringing touches the tree its record names the step attempt it is
    /// brought for (<see cref="AgentRecord.ReadiedFor"/>), so one stopped part way is never read as the tree an earlier
    /// attempt left; it then names the tree and the commit it stands on - a record an older tool wrote, naming no tree, is
    /// given the tree's three facts - and the answer carries <see cref="AgentReady"/> facts. Once the making or the
    /// bringing has begun it is never interrupted.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="record">The agent's record: a live agent that only reads.</param>
    /// <param name="command">What the hold names as holding the tree.</param>
    /// <param name="commit">The commit the tree is brought to, as the main checkout's repository resolved the one asked; null for the main checkout's HEAD.</param>
    /// <param name="asked">The commit asked, as it was named; null where none was.</param>
    /// <param name="readiedFor">The step attempt the tree is brought for; null where none is named.</param>
    /// <param name="cancellationToken">Stops the hold's taking, and the asking of what is at the tree's path.</param>
    private async Task<CommandOutcome> ReadyTreeAsync(HarnessContext context, OrchestratorLayout layout, AgentRecord record, string command, string? commit, string? asked, AgentReadiedFor? readiedFor, CancellationToken cancellationToken)
    {
        var main = context.Layout.MainCheckoutRoot;
        var address = WorktreeAddress.Nested(record.Orchestrator, record.Name);
        var (path, moved) = TreeOf(context, record);

        if (moved is not null)
        {
            return CommandOutcome.Refused(moved);
        }

        var hold = await HoldAsync(context.Layout, command, met: null, cancellationToken, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        await using (hold.Handles)
        {
            // What is at its path is asked as every agent's tree is, as the repository of its own it is made: what a record an
            // older tool wrote names nothing of is that too.
            var standing = await StandingAsync(context, record with { Worktree = address.Name, Tree = AgentRecord.TreeRepository }, path, cancellationToken).ConfigureAwait(false);
            var target = commit is null ? "the main checkout's HEAD" : ReportText.Commit(commit);
            string stands;
            bool made;

            // Who the tree is brought for is the record's before anything of the tree is touched: a making or a bringing
            // stopped part way leaves no record that names the attempt before it as the one the tree stands for.
            void BroughtFor() => _store.UpdateAgent(layout, record.Name, current => current with { ReadiedFor = readiedFor });

            switch (standing.Kind)
            {
                case Standing.Gone:
                    BroughtFor();

                    // Never interrupted from here: git killed part way through making a tree leaves one half made.
                    var created = await _worktrees.CreateAtAsync(main, address, CancellationToken.None).ConfigureAwait(false);

                    if (!created.Succeeded || created.BaseCommit is not { } at)
                    {
                        return created.Outcome.Succeeded
                            ? CommandOutcome.Failed(HarnessExit.CommandFailed, $"The tree of {Lower(Agent(record))} was made at '{path}', and the commit it was made at cannot be read.")
                            : created.Outcome;
                    }

                    (stands, made) = (at, true);

                    // Made at the main checkout's HEAD, by the one making: a commit asked that is another is where it is
                    // brought on, as a tree that was there is brought.
                    if (commit is not null && commit != at)
                    {
                        var (on, unbrought) = await BringToAsync(main, address, path, commit).ConfigureAwait(false);

                        if (unbrought is not null)
                        {
                            return CommandOutcome.Failed(HarnessExit.CommandFailed, $"The tree of {Lower(Agent(record))} was made at '{path}', at the main checkout's HEAD, and not brought to {target}: {unbrought.TrimEnd('.')}.");
                        }

                        stands = on!;
                    }

                    break;

                case Standing.Registered:
                    BroughtFor();

                    var (brought, failure) = await BringToAsync(main, address, path, commit).ConfigureAwait(false);

                    if (failure is not null)
                    {
                        return CommandOutcome.Failed(HarnessExit.CommandFailed, $"The tree of {Lower(Agent(record))}, '{path}', was not brought to {target}: {failure.TrimEnd('.')}.");
                    }

                    (stands, made) = (brought!, false);
                    break;

                default:
                    return CommandOutcome.Refused(Unusable(record, path, standing));
            }

            var configured = PathPatterns.Normalize(context.Config.Worktrees.Root);

            _store.UpdateAgent(layout, record.Name, current => current with
            {
                Worktree = address.Name,
                Tree = AgentRecord.TreeRepository,
                WorktreesRoot = current.WorktreesRoot ?? configured,
                Base = stands,
            });

            var where = commit is null ? "the main checkout's HEAD" : $"{ReportText.Commit(stands)}, the commit asked";

            return CommandOutcome.Ok(
                made
                    ? $"made the tree of {Lower(Agent(record))} at {where}"
                    : $"brought the tree of {Lower(Agent(record))} to {where}, whatever was written in it discarded",
                [path, $"base {OrchestrationReports.Base(stands)}", $"record {layout.AgentRecordFile(record.Name)}"])
                with
            {
                Facts = new AgentReady(record.Orchestrator, record.Name, path, stands, made, asked),
            };
        }
    }

    /// <summary>
    /// Brings the agent's repository at <paramref name="path"/> to <paramref name="commit"/>, or to the main checkout's HEAD
    /// where it is null: the commit kept alive first, as its making keeps the one it is made at - the repository holds no
    /// ref the main checkout's gc reads - then checked out there, forced and detached, every tracked file put back as the
    /// commit holds it, and cleaned of every file git does not track, ignored ones and repositories of their own included;
    /// then proved, for git's exit codes are not taken as proof: its HEAD that commit, and git listing nothing in it that the
    /// commit does not hold as it is. Never interrupted. The commit, or why it could not be.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="address">The agent's address, which names the keepalive.</param>
    /// <param name="path">The agent's repository.</param>
    /// <param name="commit">The commit it is brought to, one the main checkout's repository holds; null for the main checkout's HEAD.</param>
    private async Task<(string? Commit, string? Failure)> BringToAsync(string mainCheckoutRoot, WorktreeAddress address, string path, string? commit)
    {
        if ((commit ?? await _gitClient.ResolveCommitAsync(mainCheckoutRoot, "HEAD", CancellationToken.None).ConfigureAwait(false)) is not { } head)
        {
            return (null, $"'{ReportText.Printable(mainCheckoutRoot)}' has no commit yet; commit something there first. Nothing was changed");
        }

        if (await WorktreeKeepalive.WriteBaseAsync(_gitClient, mainCheckoutRoot, address.Name, head, CancellationToken.None).ConfigureAwait(false) is { } unkept)
        {
            return (null, $"the commit it is brought to, {ReportText.Commit(head)}, could not be kept alive in the main checkout as '{WorktreeKeepalive.BaseRef(address.Name)}': "
                + $"{unkept.TrimEnd('.')}. Nothing of the tree was changed");
        }

        var checkedOut = await _gitClient.RunAsync(path, ["checkout", "--quiet", "--force", "--detach", head], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!checkedOut.Succeeded)
        {
            return (null, $"git could not check out {ReportText.Commit(head)} in it: {checkedOut.FailureMessage}");
        }

        // Forced twice, so a repository the agent made inside its tree goes too; ignored files as well, so what it built goes
        // with what it wrote.
        var cleaned = await _gitClient.RunAsync(path, ["clean", "--quiet", "--force", "--force", "-d", "-x"], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!cleaned.Succeeded)
        {
            return (null, $"git could not take out of it what it does not track: {cleaned.FailureMessage}");
        }

        var at = await _gitClient.ResolveCommitAsync(path, "HEAD", CancellationToken.None).ConfigureAwait(false);

        if (at != head)
        {
            return (null, $"it was checked out at {ReportText.Commit(head)}, and its HEAD reads {(at is null ? "no commit" : ReportText.Commit(at))}");
        }

        var status = await _gitClient.RunAsync(path, ["status", "--porcelain=v1", "-z", "--ignored", "--untracked-files=all"], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!status.Succeeded)
        {
            return (null, $"what it holds could not be read: {status.FailureMessage}");
        }

        IReadOnlyList<string> left = [.. status.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Length > 3 ? entry[3..] : entry)];

        return left.Count == 0
            ? (head, null)
            : (null, $"git still lists {ReportText.Counted(left.Count, "path")} in it that the commit does not hold as it is: {Names.All(left)}");
    }

    /// <inheritdoc cref="IAgentService.SeedAsync(AgentSeedRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentSeeded>> SeedAsync(AgentSeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<AgentSeeded>.From(
            await SeedAsync(request.StartDirectory, request.Orchestrator, request.Agent, request.Empty, request.Force, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IAgentService.RefreshAsync(RefreshAgentRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentVerbFacts>> RefreshAsync(RefreshAgentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<AgentVerbFacts>.From(
            await RefreshAskedAsync(request.StartDirectory, request.Orchestrator, request.Agent, request.Request, request.Told, request.Apply, request.Json, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IAgentService.RebaseAsync(RebaseAgentRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentVerbFacts>> RebaseAsync(RebaseAgentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<AgentVerbFacts>.From(
            await RebaseAskedAsync(request.StartDirectory, request.Orchestrator, request.Agent, request.Request, request.Told, request.Apply, request.Json, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IAgentService.FoldAsync(FoldAgentRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentVerbFacts>> FoldAsync(FoldAgentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request is { OwnOnly: true, Apply: true })
        {
            throw new InvalidOperationException("A fold that measures no merge is never applied.");
        }

        return UseCaseResult<AgentVerbFacts>.From(await FoldHeldAsync(
            request.StartDirectory,
            request.Orchestrator,
            request.Agent,
            request.Allowances,
            request.Expected,
            request.Intent,
            request.ByRun,
            request.OwnOnly,
            request.Apply,
            request.Json,
            cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IAgentService.DeleteAsync(DeleteAgentRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentVerbFacts>> DeleteAsync(DeleteAgentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<AgentVerbFacts>.From(
            await DeleteHeldAsync(request.StartDirectory, request.Orchestrator, request.Agent, request.Allowances, request.Expected, request.Intent, request.ByRun, request.Apply, request.DiscardUncommitted, request.Json, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>What deleting a live agent measured before writing anything, and why it cannot go on where it cannot.</summary>
    private sealed record ClosingMeasure(Measured? Fold, IReadOnlyList<string> Discarded, EvidenceFound Evidence, CommandOutcome? Refusal);

    /// <summary>The trees held, or why they could not be, and the run's id.</summary>
    private sealed record Hold(Handles Handles, CommandOutcome? Refusal, RunId Run);

    /// <summary>
    /// The run an --apply's hold met in its way, told by the hold to the verb that answers with one document, so its heldNow
    /// names the run its refusal names.
    /// </summary>
    private sealed class HoldersMet
    {
        /// <summary>The run met, as a dry run at that moment names it; <see langword="null"/> where no hold was refused.</summary>
        public TreeHeld? Held { get; set; }

        /// <summary>What a fold applied, where this --apply wrote one; <see langword="null"/> where it folded nothing.</summary>
        public AgentFolded? Folded { get; set; }

        /// <summary>What the plan of the verb names, measured under its hold; <see langword="null"/> before, and where none was measured.</summary>
        public AgentPlanned? Planned { get; set; }

        /// <summary>How long the apply waited for the main tree's lock, which a side-task held; zero where it did not wait.</summary>
        public TimeSpan Waited { get; set; }

        /// <summary>
        /// The run's ledger of its folds, where the command recorded in it what it takes of the agent's own change;
        /// <see langword="null"/> where it recorded nothing there.
        /// </summary>
        public string? Ledger { get; set; }

        /// <summary>The reasons the --apply's own measure was refused for, by kind, where it typed any; empty otherwise.</summary>
        public IReadOnlyList<RefusalKind> Reasons { get; set; } = [];
    }

    /// <summary>
    /// What a request's measure typed: each consent it lacks and each reason it is refused for, by kind, which its standing
    /// is typed by, and what its plan names.
    /// </summary>
    /// <param name="Needs">Each consent the request lacks, by kind, and nothing else.</param>
    /// <param name="Reasons">Each reason its measure refused it for, by kind; empty where it typed none.</param>
    /// <param name="Planned">What the plan of the verb names; <see langword="null"/> where none was measured.</param>
    private sealed record Typed(IReadOnlyList<ConsentKind> Needs, IReadOnlyList<RefusalKind> Reasons, AgentPlanned? Planned = null)
    {
        /// <summary>Nothing lacked and nothing typed.</summary>
        public static Typed None { get; } = new([], []);
    }

    /// <summary>Locks let go together, in the reverse of the order they were taken.</summary>
    private sealed class Handles(IReadOnlyList<RunLockHandle> handles) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var handle in handles.Reverse())
            {
                await handle.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
