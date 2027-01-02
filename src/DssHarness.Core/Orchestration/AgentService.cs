using System.Runtime.ExceptionServices;
using System.Text.Json;
using DssHarness.Core.Anchors;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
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
    /// <exception cref="UntoldPathException">
    /// Where a path measured before anything is written leads cannot be told past a place, which is named; nothing was
    /// written. Met once something is written, the place is answered 13 instead, naming it beside what was written and how
    /// to finish it.
    /// </exception>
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
    /// <exception cref="UntoldPathException">
    /// Where a path measured before anything is written leads cannot be told past a place, which is named; nothing was
    /// written. Met once something is written, the place is answered 13 instead, naming it beside what was written and how
    /// to finish it.
    /// </exception>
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
    /// <exception cref="UntoldPathException">
    /// Where a path measured before anything is written leads cannot be told past a place, which is named; nothing was
    /// written. Met once something is written, the place is answered 13 instead, naming it beside what was written and how
    /// to finish it.
    /// </exception>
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
/// <param name="sessions">Ends what an orchestrator's steps left running once their starter has gone - a contained child's session, a leg's process group - in every command over it, once every refusal it gives has passed, right before its first write.</param>
/// <param name="clock">When things happen.</param>
/// <param name="processContext">This process's current directory, read per call: where a verb was typed, when none is named.</param>
/// <param name="listings">The one reading of the arms registry, which judges a manual lane's closing records where it holds arms.</param>
/// <param name="local">Finds the copies hosts keep in an agent's worktree, which no fold reads as the agent's work.</param>
/// <param name="copies">The record of which hosts hold a copy of an agent's worktree.</param>
/// <param name="identity">How the liveness of a run's engine is told, through the run's one owner of it (<see cref="Flow.FlowRunOwner"/>): one that is live may be making the agent a folder with no record is for.</param>
/// <param name="graph">Says the character set of a source whose bytes do not, as the tree's builds name it, for the lines of a conflict shown.</param>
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
    Mutations.ArmListingReader listings,
    LocalSyncTransport local,
    HostCopyRecord copies,
    IProcessIdentity identity,
    Codebase.ICodebaseGraphService graph) : IAgentService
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
    /// What a read-only agent's log names the bringing of its tree to the main checkout's HEAD, or to the commit its step
    /// names, by: the type of the one kind
    /// of step that works as such an agent, whose start asks it.
    /// </summary>
    public const string ReadyLine = "reason";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly IFilePermissions _permissions = permissions;
    private readonly IWorktreeService _worktrees = worktrees;
    private readonly IHostCopyRemover _hostCopies = hostCopies;
    private readonly HostCopyRecord _copies = copies;
    private readonly Flow.FlowRunOwner _owner = new(store, identity, clock);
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
    private readonly AgentFold _fold = new(gitClient, fileSystem, permissions, platform, local);

    /// <summary>What weighs and moves the work of <paramref name="record"/>, each path asked of the repository it lies in (<see cref="AgentRecord.Mends"/>).</summary>
    private AgentFold FoldOf(AgentRecord record) => record.Mends is { } mends ? new(_gitClient, _fileSystem, _permissions, _platform, local, mends) : _fold;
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
    /// nothing else does: a tree of its own as well, made by the same making, at the main checkout's HEAD or at
    /// <paramref name="commit"/>, for the step attempt <paramref name="readiedFor"/> names where it names one. Held to the orchestrator's limit of open agents, save
    /// where a run asks it (<paramref name="byRun"/>, <see cref="AgentCreateRequest.ByRun"/>).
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
        AgentReadiedFor? readiedFor = null,
        bool byRun = false,
        string? commit = null,
        IEnumerable<string>? mends = null)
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

        var (context, layout, _) = await OrchestratorAsync(startDirectory, orchestrator, cancellationToken).ConfigureAwait(false);

        if (!WorktreeName.Validate(agent, context.Config.Worktrees.MaxNameLength).TryGetName(out _, out var length))
        {
            return CommandOutcome.Usage(length);
        }

        var met = new HoldersMet();

        try
        {
            if (_store.ReadAgent(layout, agent) is { } existing)
            {
                var again = Again(layout, existing, model, empty, session, readsOnly, met);

                return again.Succeeded ? again : _log.Record(layout, orchestrator, CreateCommand, again);
            }
        }
        catch (Exception ex) when (!met.Writes && KnownCauses.UnplacedOrPlace(ex) && !OrchestratorGoneException.Is(ex))
        {
            return NotCreated(KnownCauses.PartWay(ex), unread: false);
        }

        var main = context.Layout.MainCheckoutRoot;
        var address = WorktreeAddress.Nested(orchestrator, agent);

        // git's worktrees are not listed for an agent that only reads: it counts against no limit, its tree being scratch.
        IReadOnlyList<WorktreeListing> listed;

        try
        {
            listed = readsOnly
                ? []
                : await _worktrees.ListAsync(main, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            return NotCreated(KnownCauses.PartWay(ex), TreeUnread(ex));
        }

        var now = _clock.GetUtcNow();

        // Counted and taken in one step, under the orchestrator's own lock, from its record as it is then, through the one door
        // of an orchestrator that stands (OrchestrationStore.IntoStanding): two agents made together can never both take its
        // last place, and an orchestrator deleted meanwhile, or made again by its name, is never given an agent: the door's
        // refusal is the command's, raised as it came, nothing made and nothing read of the orchestrator again. The agent's
        // place is asked under the lock too, and everything listed or made of it inside goes through that answer, so a link
        // put there meanwhile is refused before anything is read, written or made through it.
        // Anything else that ends the step before its first write - that link, another agent's record that cannot be read, the
        // section that cannot be entered - is the command's own refusal, as before it.
        AgentPlace? place = null;
        CommandOutcome? refused;

        try
        {
            refused = _store.IntoStanding(layout, Placed);
        }
        catch (Exception ex) when (!met.Writes && KnownCauses.UnplacedOrPlace(ex) && !OrchestratorGoneException.Is(ex))
        {
            return NotCreated(KnownCauses.PartWay(ex), unread: false);
        }

        if (refused is not null)
        {
            return _log.Record(layout, orchestrator, CreateCommand, refused);
        }

        var taken = place!;

        if (readsOnly)
        {
            // Its record and its two directories are written, and its tree is made as the start of each of its steps makes
            // one that is not there: by the one making of every agent's tree, at the commit asked, else at the main checkout's
            // HEAD. The log line is the last of it.
            CommandOutcome toRead;

            try
            {
                // A whole id is taken as it is, and the making says where the repository does not hold it; any other name is
                // read now. One that names no commit is no attempt's: the step's start says so, in the words it has for it.
                var at = commit?.Trim() is { Length: > 0 } named
                    ? GitObjectId.IsWhole(named) ? named : await _gitClient.ResolveCommitAsync(context.Layout.MainCheckoutRoot, named, cancellationToken).ConfigureAwait(false)
                    : null;
                var made = commit is null || at is not null ? readiedFor : null;

                toRead = await ReadyTreeAsync(context, layout, _store.ReadAgent(layout, agent)!, CreateCommand, sweeps: false, at, at is null ? null : commit, made, CreatedToRead, cancellationToken)
                    .ConfigureAwait(false);

                if (!toRead.Succeeded && at is not null && await _gitClient.ResolveCommitAsync(context.Layout.MainCheckoutRoot, at, cancellationToken).ConfigureAwait(false) is null)
                {
                    toRead = CommandOutcome.Refused(
                        $"'{ReportText.Printable(commit!)}', the commit asked for the tree of agent '{agent}' of '{orchestrator}', names no commit of the repository; "
                        + "name one the main checkout's repository holds. The agent was created to only read, and its tree was not made.");
                }
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                // Raised once its record was written, before its tree was begun: the agent is there, and said to be.
                var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

                toRead = CreatedToRead(partWay.Outcome(partWay.Why));
            }

            return _log.Record(layout, agent, CreateCommand, toRead);

            // The record stays, live, where the tree is not ready, a place that stopped it carried on: an agent that only reads holds nothing but records and
            // its tree, and the start of its next step makes a tree that is not there.
            CommandOutcome CreatedToRead(CommandOutcome made) => made.Facts is AgentReady ready
                ? CommandOutcome.Ok(
                    $"Agent '{agent}' of '{orchestrator}' was created to only read: its tree is {(ready.Asked is null ? "the main checkout's HEAD, brought there again" : $"the commit {ReportText.Commit(ready.Commit)}, brought to the main checkout's HEAD again")} - or to the commit its step names - as each of its "
                    + $"steps starts, and nothing it writes there or in '{taken.WorkDirectory}' is ever folded",
                    [$"record {taken.RecordFile}", ready.Tree, $"base {OrchestrationReports.Base(ready.Commit)}", taken.WorkDirectory, taken.PlansDirectory])
                : KnownCauses.PartWay(made, HarnessExit.Incomplete).Outcome(
                    $"Agent '{agent}' of '{orchestrator}' was created to only read, and its tree is not ready: {ReportText.Sentence(made.Message)} "
                    + $"Its record is kept: the start of its next step makes the tree, and {OrchestrationReports.DeleteAgentLine(orchestrator, agent)} deletes it.",
                    [$"record {taken.RecordFile}", .. made.Details ?? []]);
        }

        // Until its worktree is made, the agent's directory holds only its place, which every way out before then gives
        // back - a refusal, an interruption, or a hand-over refused - and none after, when the worktree is there.
        var making = false;

        // Whose log the line is written in: the orchestrator's until there is an agent.
        var subject = orchestrator;
        CommandOutcome outcome;

        try
        {
            // Seeding reads the main tree, which a fold writes: held while the worktree is made and handed what it is
            // handed, so the seed is one moment of it.
            var hold = await HoldAsync(context.Layout, CreateCommand, met: null, cancellationToken, main).ConfigureAwait(false);

            outcome = hold.Refusal is { } held
                ? GiveBack(layout, taken, held)
                : await RunLockHandle.WhileHeldAsync(hold.Handles, MadeAsync).ConfigureAwait(false);
        }
        catch (Exception ex) when (!making && KnownCauses.UnplacedOrPlace(ex))
        {
            // Raised before anything was made: a path no hand-over takes, a main tree that cannot be read, git that could not
            // answer, a run lock that cannot be written, a place that cannot be seen past.
            outcome = GiveBack(layout, taken, NotCreatedAs(KnownCauses.PartWay(ex), TreeUnread(ex)));
        }
        catch when (!making)
        {
            if (GiveBack(layout, taken) is { } left)
            {
                _output.Warn(CreateCommand, left);
            }

            throw;
        }

        return _log.Record(layout, subject, CreateCommand, outcome);

        // What ended create-agent before it wrote anything, in its own words and the orchestrator's log.
        CommandOutcome NotCreated(KnownCauses.PartWayOf ended, bool unread)
            => _log.Record(layout, orchestrator, CreateCommand, NotCreatedAs(ended, unread));

        CommandOutcome NotCreatedAs(KnownCauses.PartWayOf ended, bool unread)
            => NotHandedOver(ended, unread, $"Agent '{agent}' of '{orchestrator}' was not created", "what the main tree holds", "Nothing was created.");

        // The agent's place taken, its record written there; or why it is not, nothing written.
        CommandOutcome? Placed()
        {
            var current = _store.ReadOrchestrator(layout)!;
            place = layout.AgentPlaceAt(_fileSystem, agent);

            if (place.Kind == PathKind.Directory)
            {
                // The run itself places a step's records under the agent the engine named for it before the agent is
                // made - the name is written before the record that says the step runs, and the making is the step
                // runner's - so a directory that holds only what a run keeps there (its steps, the agent's work and
                // plans) is the engine's own placement, and the agent is made in it. Anything else in it is unknown,
                // and refused as one.
                var unknown = _fileSystem.EnumerateDirectories(place.Directory)
                    .Select(directory => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)))
                    .Where(name => name is not (OrchestratorLayout.StepsDirectoryName or OrchestratorLayout.WorkDirectoryName or OrchestratorLayout.PlansDirectoryName))
                    .Concat(_fileSystem.EnumerateFiles(place.Directory, recursive: false).Select(file => Path.GetFileName(file)))
                    .ToList();

                if (unknown.Count > 0)
                {
                    return CommandOutcome.Refused($"'{place.Directory}' is there already, and no record in it names an agent. Nothing was created.");
                }
            }

            if (readsOnly)
            {
                // Its two directories - which every agent gets outside its tree, and nothing a re-run refuses, being not
                // its own directory - and its record, naming the tree it is given: nothing is handed over and nothing
                // held, and it counts against no limit, the limit being a limit on the worktrees whose work is folded.
                // Its tree is made below, by the making every agent's is made by, once the record says whose it is. Every
                // refusal of the making has passed: what the orchestrator's steps left running is swept first (Swept).
                Swept(layout, CreateCommand);
                met.Writes = true;
                _fileSystem.CreateDirectory(place.WorkDirectory);
                _fileSystem.CreateDirectory(place.PlansDirectory);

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

            var (paused, ownPool) = FlowStatus.CountsBeside(byRun || open.Count < current.Parallel ? null : _store.ReadFlow(layout), open);
            var counted = open.Except([.. paused, .. ownPool], StringComparer.Ordinal).ToList();

            if (!byRun && counted.Count >= current.Parallel)
            {
                return CommandOutcome.Refused(
                    $"Orchestrator '{orchestrator}' already has {ReportText.Counted(counted.Count, "open agent")}, its limit: {string.Join(", ", counted)}{(paused.Count > 0 ? $"; paused beside them, and not counted: {string.Join(", ", paused)}" : string.Empty)}. "
                    + $"Delete one with {OrchestrationReports.DeleteAgentLine(orchestrator, "<agent>")}, or raise the limit with "
                    + $"{OrchestrationReports.Line(OrchestratorService.CreateCommand, orchestrator, "--model", current.Model, "--parallel", "<n>")}. Nothing was created.");
            }

            // Every refusal of the making has passed, its limit's last: what the orchestrator's steps left running is swept
            // right before its first write (Swept).
            Swept(layout, CreateCommand);
            met.Writes = true;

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
        }

        async Task<CommandOutcome> MadeAsync()
        {
            if (!empty && await HalfFoldAsync(context.Layout, orchestrator, mends, CreateCommand, "An agent made now", cancellationToken).ConfigureAwait(false) is { } half)
            {
                return GiveBack(layout, taken, half with { Message = $"{half.Message} Nothing was created." });
            }

            // What it is to be handed is checked before its worktree is made: a hand-over refused leaves nothing behind -
            // one into a submodule the worktree made from the main tree's HEAD would record among it. It is weighed again
            // for the hand-over (FinishMakingAsync), so no write of the main tree waits while the worktree is made.
            var handable = empty ? Handable.None : await _fold.HandableAsync(main, Floor(context), within: null, cancellationToken).ConfigureAwait(false);
            var inSubmodules = await _fold.InSubmodulesAsync(main, [.. handable.Deletions, .. handable.Files], "HEAD", cancellationToken).ConfigureAwait(false);

            if (inSubmodules.Count > 0)
            {
                return GiveBack(layout, taken, InSubmodules("Creating", agent, orchestrator, inSubmodules, "commit them in the main tree first, or create it with --empty", "Nothing was created."));
            }

            // Never interrupted from here: git killed part way through making a worktree leaves one half made, still
            // registered, and never cleaned up after.
            making = true;

            var created = await _worktrees.CreateAtAsync(main, address, CancellationToken.None).ConfigureAwait(false);

            if (!created.Succeeded)
            {
                return GiveBack(layout, taken, created.Outcome with { Message = $"{ReportText.Sentence(created.Outcome.Message)} No agent was created." });
            }

            subject = agent;

            return await FinishMakingAsync(context, layout, taken, created, [.. handable.Deletions, .. handable.Files], empty, session, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Why the main tree is handed to no agent now: it holds part of a fold of a run whose write ended part way, a process
    /// killed or a write failed. Null where it holds none in part, or only of a fold of a step <paramref name="mends"/> names,
    /// which the agent is to put right. Asked where the main tree is held whole.
    /// </summary>
    private async Task<CommandOutcome?> HalfFoldAsync(HarnessLayout layout, string orchestrator, IEnumerable<string>? mends, string command, string who, CancellationToken cancellationToken)
    {
        var half = await new Flow.FoldLedger(_store, _fileSystem, _clock).PartWayAsync(
            _gitClient,
            layout,
            part => part.Run.Name == orchestrator && mends?.Contains(part.Fold.Instance, StringComparer.Ordinal) == true,
            (run, why) => _output.Warn(command, $"whether the main tree holds part of a fold of run '{run.Name}' cannot be told: {ReportText.Sentence(why.Message)}"),
            cancellationToken).ConfigureAwait(false);

        return half is null ? null
            : CommandOutcome.Refused(
                $"The main tree holds part of {half.Said}. {who} would be handed that part. {half.Ends}; --empty hands an agent nothing of the main tree.") with { Cause = OutcomeCause.FoldUnfinished };
    }

    /// <summary>Gives back the place taken for an agent whose worktree was never made; why it could not be, beside <paramref name="outcome"/>.</summary>
    private CommandOutcome GiveBack(OrchestratorLayout layout, AgentPlace place, CommandOutcome outcome)
        => GiveBack(layout, place) is { } left ? outcome with { Details = [.. outcome.Details ?? [], left] } : outcome;

    /// <summary>
    /// Gives back the place taken for an agent whose worktree was never made; why it could not be, or null. The place is asked
    /// again right before it goes: one a link stands on the way to now is not the one taken, and nothing is removed through it.
    /// </summary>
    private string? GiveBack(OrchestratorLayout layout, AgentPlace place)
    {
        try
        {
            var (now, behind) = AgentPlace.AtOrBehind(layout, _fileSystem, place.Name);

            if (now is null)
            {
                return $"the place taken for agent '{place.Name}', '{place.Directory}', was not given back: {behind!.Message}";
            }

            _fileSystem.DeleteDirectory(now.Directory);
            return null;
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            return $"the place taken for agent '{place.Name}', '{place.Directory}', could not be given back: {ReportText.Sentence(ex.Message)} Delete it by hand.";
        }
    }

    /// <summary>
    /// What makes an agent whose worktree now exists whole: its base, its directories and its seed - never stopping part way
    /// without saying what it made, where its records are, and how to finish. What it is handed is weighed here, under the
    /// main tree's lock, against the commit its worktree was made from, as a seed's is: one moment of the main tree, what it
    /// committed since the worktree was made among it. The wait for that lock and the weighing end with
    /// <paramref name="cancellationToken"/>, which leaves the agent unfinished and says so; the hand-over never does.
    /// </summary>
    private async Task<CommandOutcome> FinishMakingAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentPlace place,
        WorktreeOutcome created,
        IReadOnlyList<string> asked,
        bool empty,
        string? session,
        CancellationToken cancellationToken)
    {
        var orchestrator = layout.Name;
        var agent = place.Name;
        var what = $"Agent '{agent}' of '{orchestrator}' was created at '{created.Path}'";
        var based = false;

        // Each exit names its records as they stand then: the seed and the bytes kept beside it where they were written.
        string[] Named() => [$"record {place.RecordFile}", .. SeedRecords(place)];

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
            _fileSystem.CreateDirectory(place.WorkDirectory);
            _fileSystem.CreateDirectory(place.PlansDirectory);
            _fileSystem.CreateDirectory(place.RowsDirectory);

            var main = context.Layout.MainCheckoutRoot;
            var unseeded = new SeedRecord { SeededAt = _clock.GetUtcNow(), Empty = empty, Paths = [] };

            using var tree = empty ? null : await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false);

            // The commit its worktree was made from is HEAD still, all but always: what is uncommitted is all there is to hand.
            var uncommitted = empty ? Handable.None : await _fold.HandableAtAsync(main, Floor(context), baseCommit, cancellationToken).ConfigureAwait(false);
            var behind = uncommitted is null;
            var handable = uncommitted ?? await _fold.MovedAsync(main, baseCommit, unseeded, Floor(context), within: null, everyUncommitted: true, cancellationToken).ConfigureAwait(false);

            // Asked again of what no look before the making found: the main tree may have written into one since.
            if (new[] { handable.Deletions, handable.Files }.Any(paths => paths.Except(asked, StringComparer.Ordinal).Any())
                && await _fold.InSubmodulesAsync(created.Path, [.. handable.Deletions, .. handable.Files], commit: null, cancellationToken).ConfigureAwait(false) is { Count: > 0 } inSubmodules)
            {
                return InSubmodules("Making", agent, orchestrator, inSubmodules, "commit them in the main tree first", $"{what}, and was handed nothing. {Remedy(orchestrator, agent, based, seeded: false)}") with { ExitCode = HarnessExit.Incomplete };
            }

            var ledger = Ledger(layout, agent, unseeded);
            var (handed, stopped) = await _fold.HandAsync(main, created.Path, handable, ledger, held: null).ConfigureAwait(false);

            // A hand-over that stopped is recorded as one, so the agent is never taken as whole with part of what it was to
            // be handed: every command that meets it says its making did not finish, until a seed finishes it.
            var (seed, notes) = WriteSeed(layout, agent, ledger, handOverStopped: stopped is not null);

            if (stopped is not null)
            {
                // What stopped it ends it through the one owner of a stop part way: 13 naming a place the walk could not
                // see past, beside what it handed and its seed recording it.
                var partWay = KnownCauses.PartWay(stopped, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"{what}, and handing it the main tree's uncommitted state stopped after {handed} of {ReportText.Counted(handable.Count, "path")}: "
                    + $"{ReportText.Sentence(partWay.Why)} Its seed records the {handed} it was handed. {Remedy(orchestrator, agent, based, seeded: true)}",
                    [.. notes, .. Named()]);
            }

            return CommandOutcome.Ok(
                $"created agent '{agent}' of orchestrator '{orchestrator}'",
                [
                    created.Path,
                    $"base {OrchestrationReports.Base(baseCommit)}",
                    .. created.Submodules,
                    seed.Empty ? "handed nothing, as asked" : $"handed {ReportText.Counted(handed, "path")} of the main tree's uncommitted state",
                    .. NotHanded(handable),
                    .. !behind ? [] : await BehindAsync(main, _store.ReadAgent(layout, agent)!).ConfigureAwait(false),
                    .. notes,
                    .. Named(),
                    $"plans {place.PlansDirectory}",
                    $"work {place.WorkDirectory}",
                    $"rows {place.RowsDirectory}",
                ])
                with
            {
                // What the making knows beyond its lines rides it: where the worktree is, what it was made from and handed.
                Facts = new AgentCreated(orchestrator, agent, created.Path, baseCommit, empty, session) { Waited = tree?.Waited ?? TimeSpan.Zero },
            };
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

            return partWay.Outcome(
                $"{what}, and making it did not finish: {ReportText.Sentence(partWay.Why)} {Remedy(orchestrator, agent, based, seeded: false)}",
                Named());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _output.Warn(CreateCommand, $"{what}, and was stopped before it was handed the main tree's uncommitted state. {Remedy(orchestrator, agent, based, seeded: false)}");
            throw;
        }
    }

    /// <summary>
    /// How an agent whose making stopped part way is finished, or dropped: seeding needs the base its worktree records, and
    /// is forced only where no seed records what it was handed, which a plain one would take for its own work.
    /// </summary>
    private static string Remedy(string orchestrator, string agent, bool based, bool seeded)
        => based
            ? $"{(seeded ? OrchestrationReports.Line(SeedCommand, orchestrator, agent) : OrchestrationReports.Line(SeedCommand, orchestrator, agent, "--force"))} finishes it once that is dealt with, and "
                + $"{OrchestrationReports.DeleteAgentLine(orchestrator, agent, "--apply --discard-uncommitted")} drops it."
            : $"{OrchestrationReports.DeleteAgentLine(orchestrator, agent, "--apply --discard-uncommitted")} drops it; nothing else can finish it, "
                + "since its record names no commit its worktree was made from.";

    /// <summary>
    /// What running create-agent again does: records the session, and nothing else - and nothing at all for an agent that
    /// only reads, which records none, and whose tree the start of each of its steps brings to the main checkout's HEAD, or to
    /// the commit the step names.
    /// </summary>
    private CommandOutcome Again(OrchestratorLayout layout, AgentRecord existing, string model, bool empty, string? session, bool readsOnly, HoldersMet met)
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

        // Named before anything is written, so no ask of the agent's place stands between the write and its answer.
        var recordLine = $"record {layout.AgentPlaceAt(_fileSystem, existing.Name).RecordFile}";

        if (session is null || session == existing.Session)
        {
            return CommandOutcome.Ok($"{Lower(Agent(existing))} is already as asked", [recordLine]);
        }

        // Run again with every refusal passed, the session its one write: swept right before it (Swept).
        Swept(layout, CreateCommand);
        met.Writes = true;
        _store.UpdateAgent(layout, existing.Name, current => current with { Session = session });

        return _log.Record(layout, existing.Name, CreateCommand, CommandOutcome.Ok(
            $"{Lower(Agent(existing))} now records session {session}",
            [recordLine]));
    }

    public Task<CommandOutcome> SeedAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        bool empty,
        bool force,
        CancellationToken cancellationToken = default)
        => SeedAsync(startDirectory, orchestrator, agent, empty, force, mends: null, cancellationToken);

    /// <summary>As the seed above, of an agent made to put the failure of the steps <paramref name="mends"/> names right (<see cref="AgentSeedRequest.Mends"/>).</summary>
    private async Task<CommandOutcome> SeedAsync(
        string startDirectory,
        string orchestrator,
        string agent,
        bool empty,
        bool force,
        IEnumerable<string>? mends,
        CancellationToken cancellationToken)
    {
        if (Shape(orchestrator, agent) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var at = await HandedToAsync(startDirectory, orchestrator, agent, SeedCommand, recorded: true, cancellationToken).ConfigureAwait(false);

        if (at.Refusal is { } refusal)
        {
            return refusal;
        }

        var met = new HoldersMet();
        CommandOutcome outcome;

        try
        {
            outcome = await SeedLiveAsync(at, empty, force, mends, met, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!met.Writes && KnownCauses.UnplacedOrPlace(ex) && !OrchestratorGoneException.Is(ex))
        {
            outcome = NotHandedTo(KnownCauses.PartWay(ex), TreeUnread(ex), agent, orchestrator, SeedCommand);
        }

        return Recorded(at.Layout!, agent, SeedCommand, outcome, met);
    }

    /// <summary>Seeding a live agent again, once it is found.</summary>
    private async Task<CommandOutcome> SeedLiveAsync(AgentAt at, bool empty, bool force, IEnumerable<string>? mends, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, place, path) = (at.Context!, at.Layout!, at.Record!, at.Place!, at.Path!);
        var main = context.Layout.MainCheckoutRoot;
        var previous = _store.ReadSeed(layout, record.Name);
        var unseeded = new SeedRecord { SeededAt = _clock.GetUtcNow(), Empty = empty, Paths = [] };

        // Refused before anything is held where it can be; what it is handed is weighed again once it holds the trees.
        var (weighed, refused) = await WeighedAsync(cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        // The agent's worktree is held too: a leg building in it would be building what is being replaced.
        var hold = await HoldAsync(context.Layout, SeedCommand, met, cancellationToken, main, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
        {
            // The tree's lock, for the hand-over reads what a side-task, a fold and a commit write: weighed again under it, so
            // what is handed is one moment of the main tree, never the half of a write that was under way as it was first
            // weighed. A seed that hands nothing reads nothing of it, and waits for nobody.
            using var tree = empty ? null : await TreeAsync(main, met, cancellationToken).ConfigureAwait(false);

            if (!empty)
            {
                if (await HalfFoldAsync(context.Layout, record.Orchestrator, mends, SeedCommand, "An agent seeded now", cancellationToken).ConfigureAwait(false) is { } half)
                {
                    return half with { Message = $"{half.Message} {NothingWritten}" };
                }

                (weighed, refused) = await WeighedAsync(cancellationToken).ConfigureAwait(false);

                if (refused is not null)
                {
                    return refused;
                }
            }

            var (handable, holding, taken) = weighed!;

            // What it was handed before stays recorded until it is handed again; handed nothing more, it keeps all of it. A
            // seed that finishes finishes a making's hand-over that stopped; one that stops again leaves it unfinished.
            var start = (previous ?? unseeded) with
            {
                SeededAt = _clock.GetUtcNow(),
                Empty = empty && previous?.Weighed.Any() != true,
                HandOverStopped = null,
            };
            int handed;
            Exception? stopped;
            IReadOnlyList<string> notes;

            // Every refusal of the seed has passed, its hold's last: swept right before its first write (Swept) - the run's
            // ledger, which may still not read, and nothing is written then.
            Swept(layout, SeedCommand);
            TakenByHand(layout, record.Name, taken, met);
            met.Writes = true;

            try
            {
                var ledger = Ledger(layout, record.Name, start);
                (handed, stopped) = await FoldOf(record).HandAsync(main, path, handable, ledger, holding).ConfigureAwait(false);
                (_, notes) = WriteSeed(layout, record.Name, ledger, handOverStopped: stopped is not null && previous?.HandOverStopped is true);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"Seeding {Lower(Agent(record))} copied what it could and could not record it: {ReportText.Sentence(partWay.Why)} Its worktree may hold "
                    + $"copies its seed does not name; run {OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name, "--force")} again once that is dealt with.",
                    SeedRecords(place));
            }

            if (stopped is not null)
            {
                // Never --force here: what it was handed is recorded, so a plain seed goes on from it, and a file the agent's
                // session saved, which stopped this one, is refused as the agent's own and never written over.
                var partWay = KnownCauses.PartWay(stopped, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"Seeding {Lower(Agent(record))} stopped after {handed} of {ReportText.Counted(handable.Count, "path")}: {ReportText.Sentence(partWay.Why)} Its seed records "
                    + $"what it was handed; run {OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name)} again once that is dealt with.",
                    [.. notes, .. SeedRecords(place)]);
            }

            if (empty)
            {
                return CommandOutcome.Ok(
                    previous is { } before && before.Weighed.Any()
                        ? $"seeded {Lower(Agent(record))} with nothing more, as asked: what it was handed before stays recorded"
                        : $"seeded {Lower(Agent(record))} with nothing, as asked",
                    [.. await BehindAsync(main, record).ConfigureAwait(false), .. notes, .. SeedRecords(place)])
                    with { Facts = new AgentSeeded(record.Orchestrator, record.Name, Empty: true, Handed: 0) };
            }

            return CommandOutcome.Ok(
                $"seeded {Lower(Agent(record))} with {ReportText.Counted(handed, "path")}",
                [.. NotHanded(handable), .. await BehindAsync(main, record).ConfigureAwait(false), .. notes, .. SeedRecords(place)])
                with { Facts = new AgentSeeded(record.Orchestrator, record.Name, Empty: false, Handed: handed) { Waited = met.Waited } };
        }).ConfigureAwait(false);

        async Task<(SeedWeighed? Weighed, CommandOutcome? Refusal)> WeighedAsync(CancellationToken stopping)
        {
            IReadOnlyList<string> taken = [];

            // What it is handed is weighed against its base: never while a move of that base stands part way, or with its HEAD
            // elsewhere.
            if (record.Base is not null && await OffBaseAsync(main, record, path, stopping).ConfigureAwait(false) is { } off)
            {
                return (null, off.Refusal);
            }

            // Every path is checked before any is copied: the main tree's uncommitted state, and every path it holds otherwise
            // than the agent shares it - committed since its base, or moved since it was handed.
            var handable = empty
                ? Handable.None
                : await FoldOf(record).MovedAsync(main, record.Base!, previous ?? unseeded, Floor(context), within: null, everyUncommitted: true, stopping).ConfigureAwait(false);

            // Forced or not, what it is written over is what was weighed here: a file its session writes meanwhile stops it. Weighed
            // before anything asks whose the files are, so one written after that answer is never taken for what was weighed.
            var holding = await FoldOf(record).HoldingAsync(path, [.. handable.Deletions, .. handable.Files], stopping).ConfigureAwait(false);

            // Asked before whose the files are: what lies in a submodule is another repository's, whoever changed it, and no answer
            // but moving the agent's base brings it in.
            if (await FoldOf(record).InSubmodulesAsync(path, [.. handable.Deletions, .. handable.Files], commit: null, stopping).ConfigureAwait(false) is { Count: > 0 } inSubmodules)
            {
                return (null, InSubmodules("Seeding", record.Name, record.Orchestrator, inSubmodules, ByRebasing, NothingWritten));
            }

            // Seeding overwrites by path, and an agent never reads again a file it believes it owns: seeded while it works,
            // it would go on over files replaced under it. So a worktree with changes of its own is refused, unless forced, by
            // the one rule its fold weighs them by, and so is a file of its own making in the way of what is handed that git
            // ignores; a copy it was handed and left alone is not its own.
            if (!empty && !force)
            {
                // What a fold takes is asked last, so a file written meanwhile is listed there and never said to be one no fold takes.
                // A path to be handed that both trees hold alike loses nothing: it is handed, and recorded as shared.
                var under = await FoldOf(record).OwnUnderAsync(main, path, record.Base!, previous ?? unseeded, handable, holding, stopping).ConfigureAwait(false);
                var foldable = await FoldOf(record).OwnWorkAsync(path, previous, Floor(context), "what the agent changed cannot be told", stopping).ConfigureAwait(false);
                var alike = await FoldOf(record).HeldAlikeAsync(main, path, foldable.Intersect(handable.Deletions.Concat(handable.Files), StringComparer.Ordinal), holding, stopping).ConfigureAwait(false);
                IReadOnlyList<string> folded = [.. foldable.Where(relative => !alike.Contains(relative))];

                // Two names of one file, where the worktree finds a name in any case, are said once: by the one a fold takes.
                IReadOnlyList<string> own = [.. folded.Union(under, PathCase.In(_fileSystem, path)).Order(StringComparer.Ordinal)];

                if (own.Count > 0)
                {
                    return (null, CommandOutcome.Refused(
                        $"{Agent(record)} already holds {ReportText.Counted(own.Count, "changed path")} {(previous is null ? "that may be its own" : "of its own")} - {Names.All(own)} - "
                        + "and seeding it now would overwrite them. Seed an agent before it starts; --empty hands it nothing more, and --force seeds it anyway.",
                        [.. await OwnLinesAsync(main, record, path, previous, own, folded, Floor(context), stopping).ConfigureAwait(false)]));
                }
            }

            // Forced or not: what it holds there is either written through, out of its worktree, or stops the hand-over.
            if (FoldOf(record).InTheWayOfHanding(path, handable) is { Count: > 0 } inTheWay)
            {
                return (null, InTheWay("Seeding", record, inTheWay));
            }

            // What it is handed over of the agent's own change, which only a fold's weighing tells whole - of a run's agent
            // alone, and never of one whose making this finishes, which has not worked yet. Where that cannot be weighed, any
            // of it may be the agent's own, and it is handed all the same.
            if (handable.Count > 0 && previous is not null && MakingUnfinished(record, previous) is null && _fileSystem.IsFileOrUnlooked(layout.FlowFile))
            {
                taken = [.. handable.Files, .. handable.Deletions];

                try
                {
                    var weighed = await FoldOf(record).MeasureAsync(
                        main,
                        path,
                        record.Base!,
                        previous,
                        [],
                        TwoChangePolicy.Of(context, []),
                        changes: null,
                        Floor(context),
                        stopping).ConfigureAwait(false);

                    taken = [.. weighed.Own.Select(own => own.Path).Intersect(taken, StringComparer.Ordinal)];
                }
                catch (Exception ex) when (KnownCauses.Unplaced(ex))
                {
                    // Weighed for what is recorded alone: a seed asked for nothing of it, so a failure no place made leaves
                    // it unweighed. A path whose walk met a place it could not see past - bare, or carried by a refusal - is
                    // never weighed as unweighable: it is raised, naming the place.
                }
            }

            return (new SeedWeighed(handable, holding, taken), null);
        }
    }

    /// <summary>What a seed hands, as it was weighed.</summary>
    /// <param name="Handable">What of the main tree it hands.</param>
    /// <param name="Holding">What the agent's worktree held at each path of it, which alone is written over (<see cref="AgentFold.HoldingAsync"/>).</param>
    /// <param name="Taken">The paths of the agent's own change it takes, for the run's ledger (<see cref="TakenByHand"/>).</param>
    private sealed record SeedWeighed(Handable Handable, IReadOnlyDictionary<string, FileIdentity?> Holding, IReadOnlyList<string> Taken);

    /// <summary>
    /// What a seed refused over the agent's own work says of each path - whether the agent changed what it was handed, changed
    /// what its base holds, or made it itself, and where no fold takes it - and then what keeps the work: a fold first, or a
    /// refresh of every other path that leaves these as they are. For one whose making stopped part way, which neither takes, a
    /// seed that finishes it with or without them; with no seed at all, nothing tells its work from a copy its making handed it.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="record">The agent.</param>
    /// <param name="worktree">Its worktree.</param>
    /// <param name="seed">What it shares with the main tree; null where its making stopped before that was recorded.</param>
    /// <param name="own">The paths of its own, in the order they are said.</param>
    /// <param name="folded">Those a fold of it takes.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<IReadOnlyList<string>> OwnLinesAsync(
        string main,
        AgentRecord record,
        string worktree,
        SeedRecord? seed,
        IReadOnlyList<string> own,
        IReadOnlyList<string> folded,
        IReadOnlyList<string> floor,
        CancellationToken cancellationToken)
    {
        const string Made = "made by it";
        const string Untold = "a copy its making handed it, or its own work: no seed records which";
        var shared = (seed?.Weighed ?? []).ToHashSet(StringComparer.Ordinal);
        var taken = folded.ToHashSet(StringComparer.Ordinal);
        var based = await _gitClient.HeldAtAsync(worktree, record.Base!, [.. own.Where(path => !shared.Contains(path))], cancellationToken).ConfigureAwait(false);
        var lines = own
            .Select(path =>
            {
                var did = FoldOf(record).KindIn(worktree, path) == PathKind.None ? "deleted" : "changed";
                var what = seed is null ? Untold
                    : shared.Contains(path) ? $"handed to it, and {did} by it since"
                    : based[path].IsNothing ? Made
                    : $"{did} by it, never handed to it";

                return $"  {ReportText.Printable(path)}: {what}{(taken.Contains(path) ? string.Empty : $"; git {(based.TryGetValue(path, out var held) && held.IsNothing ? "ignores it" : "lists no change of it")}, so no fold takes it - copy it elsewhere to keep it")}";
            })
            .ToList();

        if (seed is null || MakingUnfinished(record, seed) is not null)
        {
            lines.Add("making it stopped part way, so neither a fold nor a refresh takes it until a seed finishes it: "
                + $"{OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name, "--empty")} finishes it, leaves each of these as its own and hands it nothing of the rest of the main tree's uncommitted state, and "
                + $"{OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name, "--force")} finishes it and writes the main tree's over them");

            return lines;
        }

        if (taken.Count > 0)
        {
            lines.Add($"to keep what a fold takes, fold it into the main tree first, then seed it again: {OrchestrationReports.Line(FoldCommand, record.Orchestrator, record.Name)}");
        }

        // What the refresh leaves out by name is what it would be refused over, told by its own weighing: one naming any other
        // path is refused as naming none, and it leaves such a path as it is unasked.
        var refusing = await FoldOf(record).RefusingARefreshAsync(main, worktree, record.Base!, seed, floor, cancellationToken).ConfigureAwait(false);
        var others = new RefreshRequest { All = true, Except = [.. refusing] };
        lines.Add($"to hand it every other path and leave these as they are: {OrchestrationReports.Line(RefreshCommand, record.Orchestrator, record.Name, others.Arguments())}");

        return lines;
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
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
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

        var at = await HandedToAsync(startDirectory, orchestrator, agent, RefreshCommand, recorded: apply, cancellationToken).ConfigureAwait(false);

        if (at.Refusal is { } refusal)
        {
            return Answered(refusal, json);
        }

        var met = new HoldersMet();
        CommandOutcome outcome;

        try
        {
            outcome = await RefreshLiveAsync(at, request, own, apply, json, met, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!met.Writes && KnownCauses.UnplacedOrPlace(ex) && !OrchestratorGoneException.Is(ex))
        {
            var refused = NotHandedTo(KnownCauses.PartWay(ex), TreeUnread(ex), agent, orchestrator, RefreshCommand);

            // A dry run's in its own document, its request standing as what it met has it, by the one rule of that.
            outcome = apply
                ? refused
                : Dry(json, at.Context!.Layout, RefreshCommand, refused, DryRuns.StandingOf(refused), Typed.None, ApplyMeets.BeforeItsHold, at.Context.Layout.MainCheckoutRoot, at.Path!);
        }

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
        var (context, layout, record, place, path) = (at.Context!, at.Layout!, at.Record!, at.Place!, at.Path!);
        var floor = Floor(context);
        var main = context.Layout.MainCheckoutRoot;

        // What its plan names, once it is measured: carried by every answer after, its dry run's and its --apply's.
        AgentPlanned? planned = null;

        // Who holds what this command's --apply takes, named on every exit a dry run makes, refused or not: the refusal a
        // dry run is refused with, and the failure it meets, keep their own words and gain the holders' lines - and their own
        // code, since its --apply weighs all of it before its hold.
        CommandOutcome RefusedInDry(CommandOutcome refused)
            => !apply ? Dry(json, context.Layout, RefreshCommand, refused, RequestStanding.Refused, new Typed([], [], planned), ApplyMeets.BeforeItsHold, main, path) : refused;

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
            return RefusedInDry(CommandOutcome.Refused($"{ReportText.Apart(never.Select(named => named.Why))}. Nothing was copied."));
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

        // The agent's worktree is held whole: a leg building in it would be building what is being replaced. The main tree is
        // only read, and shared with whatever reads or builds in it (TakesOf).
        var hold = await HoldAsync(context.Layout, RefreshCommand, met, cancellationToken, main, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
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
            Exception? stopped;
            IReadOnlyList<string> notes;

            if (await TakingInAsync(layout, record, path, planned!, own, "refreshed", RefreshCommand, met, cancellationToken).ConfigureAwait(false) is { } unexpected)
            {
                return unexpected;
            }

            try
            {
                var ledger = Ledger(layout, record.Name, seed);
                await FoldOf(record).AlikeAsync(path, plan, ledger).ConfigureAwait(false);
                (handed, stopped) = await FoldOf(record).HandAsync(main, path, plan.Handed, ledger, plan.Held).ConfigureAwait(false);

                // Each merge once everything else is handed: a merge stopped part way leaves the paths handed recorded.
                if (stopped is null)
                {
                    (merged, stopped) = await FoldOf(record).MergeRefreshAsync(main, plan, ledger).ConfigureAwait(false);
                }

                (_, notes) = WriteSeed(layout, record.Name, ledger);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"Refreshing {Lower(Agent(record))} handed over what it could and could not record it: {ReportText.Sentence(partWay.Why)} Run "
                    + $"{again} again once that is dealt with.",
                    SeedRecords(place));
            }

            if (stopped is not null)
            {
                // What stopped the hand-over or a merge ends it through the one owner of a stop part way: 13 naming a place
                // the walk could not see past, beside what it handed and merged and its seed recording them.
                var partWay = KnownCauses.PartWay(stopped, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"Refreshing {Lower(Agent(record))} stopped after {handed} of {ReportText.Counted(all.Count, "path")}"
                    + $"{(merges.Count == 0 ? string.Empty : $" and merging {merged} of {merges.Count}")}: {ReportText.Sentence(partWay.Why)} Its seed records the {handed} handed"
                    + $"{(merges.Count == 0 ? string.Empty : $", the {merged} merged")}"
                    + $"{(alike == 0 ? string.Empty : $" and the {alike} it already held as the main tree does")}; run {again} again once that is dealt with.",
                    [.. notes, .. SeedRecords(place)]);
            }

            var recorded = alike == 0 ? string.Empty : $", and recorded {alike} it already held as the main tree does";

            return CommandOutcome.Ok(
                (all.Count, merges.Count) switch
                {
                    (0, 0) => $"{weighed.Holds}, and recorded {alike} of them as shared",
                    (0, _) => $"{weighed.Merging}{recorded}",
                    _ => $"refreshed {ReportText.Counted(all.Count, "path")} into {Lower(Agent(record))}, recorded as handed to it, so its fold leaves them out"
                        + $"{recorded}{(merges.Count == 0 ? string.Empty : $", and merged {merges.Count} into its worktree as its own change")}",
                },
                [.. weighed.Lines, .. notes, .. SeedRecords(place)]);
        }).ConfigureAwait(false);

        // What the refresh would hand and merge, and what its answer says of it; or why it cannot, as the answer it stops
        // with: measured, nothing written. An --apply weighs it again under its holds and the tree's lock.
        async Task<(RefreshWeighed? Weighed, CommandOutcome? Stop)> WeighedAsync(CancellationToken token)
        {
            var plan = await FoldOf(record).MeasureRefreshAsync(
                main,
                path,
                record.Base!,
                seed,
                floor,
                prefixes,
                except,
                stale,
                policy,
                Changes(context, layout, record, keeping: apply),
                token).ConfigureAwait(false);

            planned = met.Planned = PlannedOf(plan, policy);

            var (moved, left, changed, inTheWay, alike) = (plan.Handed, plan.Left, plan.Changed, plan.InTheWay, plan.Alike);

            // Never silent, and never a guess: a name that leaves nothing out is the typo it usually is.
            if (except.Where(relative => !left.Contains(relative, StringComparer.Ordinal) && !moved.Marked.Contains(relative, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } stray)
            {
                return (null, RefusedInDry(CommandOutcome.Refused(
                    $"{RefreshRequest.ExceptOption} {Names.All([.. stray.Select(relative => $"'{relative}'")])} names no path to refresh{under} that "
                    + $"{Lower(Agent(record))} changed, so it leaves nothing out: check its spelling. Nothing was copied.",
                    OnMounts(moved))));
            }

            if (plan.StaleStray.Count > 0)
            {
                return (null, RefusedInDry(CommandOutcome.Refused(
                    $"{RefreshRequest.StaleOption} {Names.All([.. plan.StaleStray.Select(relative => $"'{relative}'")])} names no path{under} whose copy in "
                    + "the agent is not the main tree's, so it hands nothing: check its spelling. Nothing was copied.",
                    OnMounts(moved))));
            }

            if (plan.MergeStray.Count > 0)
            {
                return (null, RefusedInDry(CommandOutcome.Refused(
                    $"{FoldAllowances.MergeOption} {Names.All([.. plan.MergeStray.Select(relative => $"'{relative}'")])} names no path{under} the refresh "
                    + "weighs, so it merges nothing: check its spelling. Nothing was copied.",
                    OnMounts(moved))));
            }

            // The main tree's whole history was searched: a copy it never held is not stale, however old.
            if (plan.StaleRefused.Count > 0)
            {
                return (null, plan.StaleRefused is [var one]
                    ? RefusedInDry(CommandOutcome.Refused($"{one} Nothing was copied."))
                    : RefusedInDry(CommandOutcome.Refused(
                        $"{ReportText.Counted(plan.StaleRefused.Count, "path")} named with {RefreshRequest.StaleOption} are not proved stale, each said above. Nothing was copied.",
                        [.. plan.StaleRefused.Select(why => $"  {why}")])));
            }

            // Before what the agent changed: a path in a submodule is another repository's, whoever changed it.
            if (plan.InSubmodules.Count > 0)
            {
                return (null, RefusedInDry(InSubmodules("Refreshing", record.Name, record.Orchestrator, plan.InSubmodules, ByRebasing, NothingWritten)));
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
                        says.Count == 1 ? $"{says[0]}; it is not a --force." : $"{ReportText.Apart(says)}. None is a --force.",
                    ])));

                // Weighed by the one rule a fold is: a clean merge nobody asked for a consent it lacks, a conflict told apart.
                CommandOutcome Weighs(CommandOutcome refused)
                {
                    if (!apply)
                    {
                        return Dry(json, context.Layout, RefreshCommand, refused, weighing.Standing, new Typed(weighing.Needs, weighing.Reasons, planned), ApplyMeets.BeforeItsHold, main, path);
                    }

                    met.Reasons = Applying(weighing.Needs, weighing.Reasons);
                    return refused;
                }
            }

            if (inTheWay.Count > 0)
            {
                return (null, RefusedInDry(InTheWay("Refreshing", record, inTheWay)));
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
                    $"{Lower(Agent(record))} holds the main tree's copy of every {(left.Count + moved.Marked.Count > 0 ? "other " : string.Empty)}changed path{under}",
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

        var at = await LiveAgentAsync(startDirectory, orchestrator, agent, cancellationToken).ConfigureAwait(false);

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
        var (context, layout, record, place, path) = (at.Context!, at.Layout!, at.Record!, at.Place!, at.Path!);
        var main = context.Layout.MainCheckoutRoot;
        var recordLine = $"record {place.RecordFile}";
        var from = record.Base!;

        // A rebase takes the worktree alone, never the main tree: who holds it is named on every exit a dry run makes, and
        // what its --apply refuses before its hold keeps its own code.
        CommandOutcome RefusedInDry(CommandOutcome refused)
            => !apply ? Dry(json, context.Layout, RebaseCommand, refused, RequestStanding.Refused, Typed.None, ApplyMeets.BeforeItsHold, path) : refused;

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
                return Dry(json, context.Layout, RebaseCommand, stop, weighed.Standing, new Typed(weighed.Needs, weighed.Reasons, planned), ApplyMeets.BeforeItsHold, path);
            }

            met.Reasons = weighed.Standing == RequestStanding.Refused || weighed.Standing == RequestStanding.NeedsConsent ? Applying(weighed.Needs, weighed.Reasons) : [];
            return stop;
        }

        var modules = new AgentSubmodules(_gitClient, _fileSystem);

        if (!apply)
        {
            var goes = await modules.DiscardedAsync(main, path, from, to, cancellationToken).ConfigureAwait(false);

            return Dry(
                json,
                context.Layout,
                RebaseCommand,
                CommandOutcome.Ok($"dry run: the base of {Lower(Agent(record))} would move {moving}; pass --apply to move it", [.. RebaseLines(plan!, applied: false), .. goes]),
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

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
        {
            // The tree's lock for the move of the base: what it keeps alive in the main checkout and what it settles there
            // are the main tree's git's own, taken apart from a side-task's writes and legs as every engine write is.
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

            if (await TakingInAsync(layout, record, path, met.Planned!, own, "rebased", RebaseCommand, met, cancellationToken).ConfigureAwait(false) is { } unexpected)
            {
                return unexpected;
            }

            // The commit the move goes to is kept alive in the main checkout before anything is recorded or written: an agent's
            // repository borrows it from that store, and the main tree's branch can move past it while the move runs. Kept
            // beside the base's keepalive, so the commit the worktree stands on is kept by one or the other at every moment.
            if (await WorktreeKeepalive.WriteMovingAsync(_gitClient, main, record.Worktree!, to, CancellationToken.None).ConfigureAwait(false) is { } unkept)
            {
                return CommandOutcome.Failed(
                    GitFailure.Exit,
                    $"The base of {Lower(Agent(record))} was not moved: the commit it would move to, {OrchestrationReports.Base(to)}, could not be kept alive in "
                    + $"the main checkout as '{WorktreeKeepalive.MovingRef(record.Worktree!)}': {ReportText.Sentence(unkept)} Nothing was changed.",
                    [recordLine]);
            }

            // Never interrupted from here. Where the move goes is recorded first, then what the new base brings is written,
            // then HEAD and the index move, then the record names the new base: stopped anywhere, its record says where it
            // was going and its worktree stands on one of the two commits, so running it again finishes it there - and every
            // other command refuses it until then, since what was written would read as the agent's work.
            IReadOnlyList<string> submodules = [];
            IReadOnlyList<string> lost = [];

            try
            {
                if (!finishing || !told.SequenceEqual(record.MovingWith ?? [], StringComparer.Ordinal))
                {
                    _store.UpdateAgent(layout, record.Name, current => current with { Moving = to, MovingWith = told.Count > 0 ? told : null });
                }

                // What git writes over or removes is what was weighed under the hold: a file the agent's session wrote since
                // stops the move here, before git writes anything.
                await FoldOf(record).RequireTakenAsync(path, plan!).ConfigureAwait(false);

                // The old names of files renamed in case alone that the first checkout took out of the agent's index are
                // recorded once its git ends, whether it wrote everything or stopped part way: run again, the move takes
                // such a name for its own removal only where so recorded, git leaving the index and the disk alike after it
                // and after a git rm of the agent's session.
                ExceptionDispatchInfo? stoppedAt = null;

                // The submodules the new base has no more go first, as git writes no file where one stands; the rest come last,
                // before the record names the new base, so a move stopped between them is finished by the next.
                // What goes with them is asked first, and said however the move ends: run again, it finds them gone.
                lost = await modules.DiscardedAsync(main, path, from, to, CancellationToken.None).ConfigureAwait(false);
                await new AgentRepositories(_gitClient, _fileSystem).CutAsThereAsync(main, path, CancellationToken.None).ConfigureAwait(false);
                var listed = await modules.TakeOutAsync(main, path, from, to, CancellationToken.None).ConfigureAwait(false);

                try
                {
                    await _gitClient.CheckOutAtAsync(path, to, plan!.Written, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (Unfinished(ex))
                {
                    stoppedAt = ExceptionDispatchInfo.Capture(ex);
                }

                if (await FoldOf(record).RemovedByTheMoveAsync(path, plan!).ConfigureAwait(false) is { Count: > 0 } removed)
                {
                    _store.UpdateAgent(
                        layout,
                        record.Name,
                        current => current with { MovingRemoved = [.. (current.MovingRemoved ?? []).Union(removed, StringComparer.Ordinal)] });
                }

                stoppedAt?.Throw();

                // What is written last goes where directories stood, which git removes whole with whatever was put there since.
                if (plan!.WrittenLast.Count > 0)
                {
                    FoldOf(record).RequireRoom(path, plan);
                }

                await _gitClient.CheckOutAtAsync(path, to, plan.WrittenLast, CancellationToken.None).ConfigureAwait(false);

                // Each merge over the agent's file as it was weighed, before HEAD moves: stopped after, a run again finds the
                // path both changed still, and merges it again to the same bytes.
                foreach (var merge in plan.Merged)
                {
                    await FoldOf(record).WriteMergeAsync(merge).ConfigureAwait(false);
                }

                await _gitClient.ResetToAsync(path, to, CancellationToken.None).ConfigureAwait(false);
                (submodules, var unplaced) = await modules.PlaceMovedAsync(record.Worktree!, main, path, to, listed, discards: false, CancellationToken.None).ConfigureAwait(false);

                if (unplaced is not null)
                {
                    throw GitFailure.Of(unplaced);
                }

                _store.UpdateAgent(layout, record.Name, current => current with { Base = to, Moving = null, MovingWith = null, MovingRemoved = null });
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"Moving the base of {Lower(Agent(record))} {moving} stopped part way: {ReportText.Sentence(partWay.Why)} Its worktree may hold part of what the new "
                    + $"base brings; run {again} again once that is dealt with, and it finishes it.",
                    [recordLine, .. lost]);
            }

            var details = new List<string>([.. RebaseLines(plan, applied: true), .. submodules, .. lost]);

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
        }).ConfigureAwait(false);

        // What moving it brings in and keeps, or why it cannot move: nothing is written either way.
        async Task<(RebasePlan? Plan, CommandOutcome? Stop)> MeasuredAsync(CancellationToken token)
        {
            RebasePlan measured;

            try
            {
                // A submodule's files come with the commit the new base records of it, never one by one: the move weighs the tree's own, and what the
                // agent changed in one that moves is folded first.
                if (await FoldOf(record).MendsAMoveLosesAsync(path, from, to, token).ConfigureAwait(false) is [_, ..] lost)
                {
                    return (null, CommandOutcome.Refused(
                        $"The base of {Lower(Agent(record))} cannot move {moving}: the new base records another commit of a submodule it changed, and the move would lose its work there. Nothing was changed.",
                        [
                            .. lost.Select(path => $"  {path}"),
                            $"fold it into the main tree first: {OrchestrationReports.Line(FoldCommand, record.Orchestrator, record.Name)}",
                        ]));
                }

                measured = await _fold.MeasureRebaseAsync(
                        path, from, to, seed, request.Settled, policy, Changes(context, layout, record, keeping: false), finishing, record.MovingRemoved ?? [], token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (TreeUnread(ex))
            {
                return (null, CommandOutcome.Failed(
                    KnownCauses.UnplacedCode(ex),
                    $"The base of {Lower(Agent(record))} was not moved: what it holds cannot be read - {ReportText.Sentence(ex.Message)} Nothing was changed."));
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
                    GitFailure.Exit,
                    $"{Agent(record)}'s HEAD is {at}, and its base is {based}, and how its HEAD came off its base - moved by hand, or a commit made "
                        + "inside it - cannot be told: the main checkout's HEAD names no commit. Nothing was changed."));
            }

            parted = await _gitClient.MergeBaseAsync(path, head, [record.Base!], cancellationToken).ConfigureAwait(false);
            inMain = parted == record.Base && await _gitClient.MergeBaseAsync(path, head, [mainHead], cancellationToken).ConfigureAwait(false) == head;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Whatever kept it from being told, said in its own code: git's failing, a file the harness met, a refusal.
            return HeadMoved.Refusing(CommandOutcome.Failed(
                ex.ExitCode,
                $"{Agent(record)}'s HEAD is {at}, and its base is {based}, and how its HEAD came off its base - moved by hand, or a commit made inside it - "
                + $"cannot be told: {ReportText.Sentence(ex.Message)} Nothing was changed."));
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

        var at = await LiveAgentAsync(startDirectory, orchestrator, agent, cancellationToken).ConfigureAwait(false);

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
        var (context, layout, record, place, path) = (at.Context!, at.Layout!, at.Record!, at.Place!, at.Path!);
        var policy = TwoChangePolicy.Of(context, []);
        var (unfoldable, seed) = await UnfoldableAsync(context.Layout.MainCheckoutRoot, layout, record, path, cancellationToken).ConfigureAwait(false);

        // A fold takes the main tree and the agent's worktree: who holds either is named on every exit a dry run makes. An
        // agent that cannot be folded is refused before its --apply's hold, and keeps its own code.
        string[] heldTrees = [context.Layout.MainCheckoutRoot, path];

        if (unfoldable is not null)
        {
            return !apply ? Dry(json, context.Layout, FoldCommand, unfoldable, DryRuns.StandingOf(unfoldable), Typed.None, ApplyMeets.BeforeItsHold, heldTrees) : unfoldable;
        }

        if (!apply)
        {
            var measured = await MeasureAsync(context, layout, record, path, seed!, allowances, deleting: false, byRun, AnchorBatchMode.Plan, cancellationToken, ownOnly).ConfigureAwait(false);

            var (standing, typed) = Consents(measured, policy);

            if (measured.Refusal is { } refused)
            {
                return Dry(json, context.Layout, FoldCommand, refused, standing, typed, heldTrees);
            }

            var apart = await new AgentSubmodules(_gitClient, _fileSystem).NotFoldedAsync(context.Layout.MainCheckoutRoot, path, record.Base!, cancellationToken, record.Mends).ConfigureAwait(false);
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
                    [.. OrchestrationReports.FoldAndRowLines(measured.Plan, measured.Rows, place.RowsDirectory, applied: false), .. apart, .. judged, .. line]),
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

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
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

            // What the agent changed in a submodule stays behind, and is named before anything is written.
            var apart = await new AgentSubmodules(_gitClient, _fileSystem).NotFoldedAsync(context.Layout.MainCheckoutRoot, path, record.Base!, cancellationToken, record.Mends).ConfigureAwait(false);

            // Every refusal of the fold has passed: swept right before its first write (Swept).
            Swept(layout, FoldCommand);

            var written = await WriteRecordedAsync(context, layout, record, place, path, seed!, measured, tree, intent, met).ConfigureAwait(false);

            // What the fold wrote rides the answer as its facts, whatever form the answer is asked in - as far as it went,
            // where it stopped part way, since that much is in the main tree now.
            met.Folded = FoldedOf(written, context);

            return written.Failure ?? CommandOutcome.Ok(
                $"folded {Lower(Agent(record))}: wrote {ReportText.Counted(measured.Plan!.Written.Count, "path")} into the main tree, "
                + $"{Merging(measured.Plan, "merged")}{Handing(measured.Plan, "handed")}removed {measured.Plan.Deleted.Count} and applied {ReportText.Counted(written.Rows.Planned, "row")}; its worktree is kept, and what the fold wrote is "
                + "recorded as shared, so a fold after a review weighs the agent's change of it",
                [.. OrchestrationReports.FoldAndRowLines(measured.Plan, written.Rows, place.RowsDirectory, applied: true), .. apart, .. written.Notes, .. Records(place)]);
        }).ConfigureAwait(false);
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
    /// A folder at the agent's name with no record in it is no agent, and is taken away as what it is
    /// (<see cref="DeleteUnrecorded"/>) - one of the orchestrator's own name too, which an earlier release left where it gave
    /// a run's agent that name; with no such folder there, that name is refused as no agent's.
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
        CancellationToken cancellationToken,
        bool keepsChanged = false)
    {
        ArgumentNullException.ThrowIfNull(allowances);

        if ((OrchestrationRules.NameProblem(orchestrator) ?? OrchestrationRules.NameProblem(agent) ?? allowances.Problem()) is { } shape)
        {
            return Answered(CommandOutcome.Usage(shape), json);
        }

        if (discardUncommitted && allowances.Given.Count > 0)
        {
            return Answered(
                CommandOutcome.Usage($"{Letting(allowances)}, and --discard-uncommitted folds nothing: give one or the other."),
                json);
        }

        var found = await FindAsync(startDirectory, orchestrator, agent, cancellationToken).ConfigureAwait(false);

        if (found.Refusal is { } refusal)
        {
            if (found.Place is not { Kind: PathKind.Directory } left)
            {
                return Answered(OrchestrationRules.AgentNameProblem(orchestrator, agent) is { } own ? CommandOutcome.Usage(own) : refusal, json);
            }

            var none = new HoldersMet();
            var taken = DeleteUnrecorded(found.Context!, found.Layout!, left, apply);

            return Answered(apply ? Recorded(found.Layout!, agent, DeleteCommand, taken, none) : taken, apply, json, none);
        }

        var met = new HoldersMet();
        var outcome = await DeleteFoundAsync(found.Context!, found.Layout!, found.Record!, found.Place!, allowances, expected, intent, byRun, apply, discardUncommitted, json, met, keepsChanged, cancellationToken).ConfigureAwait(false);
        var answered = apply ? Recorded(found.Layout!, agent, DeleteCommand, outcome, met) : outcome;

        // Asked for one document, what the agent found answered brings one, and what was returned above brings the same
        // document, empty, with its facts, as refresh-agent says.
        return Answered(answered, apply, json, met);
    }

    /// <summary>
    /// Takes away the folder at <paramref name="place"/>, which holds no record (<see cref="AgentEntry.Unrecorded"/>): a crash
    /// or a full disk between the folder and its record left it, or a step whose agent was never made. It names no agent, so
    /// nothing is folded and nothing kept as history: the folder goes, and is said. Refused (13), nothing changed, while a
    /// live engine owns the run, which may be making that agent; where a tree stands at the agent's place, which
    /// <c>delete-worktree</c> removes; where the folder keeps what <c>--delete-evidence</c> guards (<see cref="AgentKept"/>, and
    /// every file of its steps), which goes with the orchestrator alone; and where a link was put at it, or a record in it, since.
    /// Its dry run asks what its --apply asks, and says what would go.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="layout">The orchestrator.</param>
    /// <param name="place">The folder's place, as it was found.</param>
    /// <param name="apply">Whether it is taken away now.</param>
    private CommandOutcome DeleteUnrecorded(HarnessContext context, OrchestratorLayout layout, AgentPlace place, bool apply)
        => _store.Exclusively(layout, () =>
        {
            CommandOutcome Refused(string why)
                => CommandOutcome.Refused($"'{place.Directory}', which holds no record of an agent, was not taken away: {why} Nothing was changed.");

            if (_store.ReadAgent(layout, place.Name) is not null)
            {
                return Refused("an agent's record was written in it since.");
            }

            if (_owner.Live(layout) is { } held)
            {
                return Refused(
                    $"a live engine owns the run ({_owner.Named(held)}), and may be making that agent. "
                    + $"{OrchestrationReports.Line(Flow.FlowService.PauseCommand, layout.Name)} pauses it.");
            }

            var address = WorktreeAddress.Nested(layout.Name, place.Name);
            var tree = address.PathUnder(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root));

            if (_fileSystem.KindOf(tree) != PathKind.None)
            {
                return Refused($"'{tree}' is there, where that agent's worktree would be. {OrchestrationReports.Line(WorktreeService.DeleteCommand, address.Name)} removes it first.");
            }

            var kept = AgentKept.Of(_fileSystem, layout, place) with { Steps = AgentKept.Files(_fileSystem, place.StepsDirectory) };

            if (kept.Any)
            {
                return Refused(
                    $"it keeps {AgentKept.Said([kept])}. It stands in the way of nothing, and "
                    + $"{OrchestrationReports.Line(OrchestratorService.DeleteCommand, layout.Name, "--delete-evidence")} deletes it with its orchestrator.");
            }

            const string What = "which holds no record, so names no agent: a making that ended before its record was written left it";

            if (!apply)
            {
                return CommandOutcome.Ok($"dry run: takes away '{place.Directory}', {What}; pass --apply to do it");
            }

            // Every refusal has passed: swept right before its first write, as every command sweeps (Swept).
            Swept(layout, DeleteCommand);

            if (place.LinkNow(_fileSystem) is { } link)
            {
                return Refused($"a link was put at '{link}' since, and nothing is removed through one.");
            }

            try
            {
                _fileSystem.DeleteDirectory(place.Directory);
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

                return partWay.Outcome(
                    $"'{place.Directory}', which holds no record of an agent, is not taken away yet: {ReportText.Sentence(partWay.Why)} "
                    + $"{OrchestrationReports.DeleteAgentLine(layout.Name, place.Name)} run again finishes it.",
                    []);
            }

            return CommandOutcome.Ok($"took away '{place.Directory}', {What}");
        });

    /// <summary>Deleting an agent, once its record is found.</summary>
    private async Task<CommandOutcome> DeleteFoundAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        AgentPlace place,
        FoldAllowances allowances,
        AgentPlanned? expected,
        Flow.FoldIntent? intent,
        bool byRun,
        bool apply,
        bool discardUncommitted,
        bool json,
        HoldersMet met,
        bool keepsChanged,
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
            return await DeleteReadingAsync(context, layout, record, place, allowances, apply, discardUncommitted, json, met, keepsChanged, cancellationToken).ConfigureAwait(false);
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
        var target = new Target(context, layout, record, place, WorktreeAddress.Nested(record.Orchestrator, record.Name), path, standing);

        return record.State == AgentStates.Closed
            ? await FinishAsync(target, allowances, apply, json, met, cancellationToken).ConfigureAwait(false)
            : await CloseAsync(target, allowances, expected, intent, byRun, apply, discardUncommitted, json, met, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deleting an agent that only reads: its tree removed (<see cref="RemoveReadingTreeAsync"/>) - nothing of it is ever
    /// folded, so nothing is folded now - and then one write, live to deleted, the path the states already have for an agent
    /// with nothing to close. No transcript is looked for, because it records no session, and no evidence is kept: its tree
    /// is scratch, discarded as each of its steps starts. Its directory stays, as every deleted agent's does. A tree gone
    /// already - removed by hand, or a record an older tool wrote, which names none - goes through the same removal, which
    /// clears what is left of it: the commit it stood on, its copies on hosts, and git's record of it only where git keeps one
    /// - its tree is a repository of its own, which git keeps no record of, so only where someone made a linked worktree at
    /// its place by hand, and one removed by hand with no copy on a host leaves nothing; its dry run says which of them are left, as the removal reads them
    /// (<see cref="LeftAsync"/>), or that nothing is. A record of the copies hosts keep that cannot be read ends it before anything
    /// goes (<see cref="HostCopiesOf(Target)"/>). The removal is the deletion's first write, so one that refused or failed leaves
    /// the agent as it was and ends the deletion in its own code; one that found nothing of the tree anywhere is nothing left
    /// (<see cref="StoppedBy"/>). Its dry run is answered as every deletion's is (<see cref="DryRemovalAsync"/>), which asks what
    /// that removal asks.
    /// </summary>
    private async Task<CommandOutcome> DeleteReadingAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        AgentRecord record,
        AgentPlace place,
        FoldAllowances allowances,
        bool apply,
        bool discard,
        bool json,
        HoldersMet met,
        bool keepsChanged,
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

        // Read as its removal reads it: a file or a link to nothing there is no tree, and that removal says what it is.
        var there = _fileSystem.IsDirectoryOrUnlooked(path);
        var address = WorktreeAddress.Nested(record.Orchestrator, record.Name);
        WorktreeOutcome? removed = null;
        List<string> lines = [$"record {place.RecordFile}", TranscriptsPlan(record), .. nothing];

        var target = new Target(context, layout, record, place, address, path, new WorktreeStanding(there ? Standing.Registered : Standing.Gone, null, null));

        if (!apply)
        {
            // The line that does it leaves out the options that have nothing to act on, so none of them reads as doing
            // something.
            var tail = nothing.Count == 0 ? "pass --apply to do it" : $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} does it";

            // What its removal would clear of a tree gone already, read as that removal reads it; what of it cannot be told is
            // the removal's stop, which the one composition of a deletion's dry run asks and says.
            var (left, untold) = there ? ([], []) : await LeftAsync(context, path, address).ConfigureAwait(false);

            return await DryRemovalAsync(
                json,
                target,
                CommandOutcome.Ok(
                    $"dry run: deleting {Lower(Agent(record))} folds nothing - it only reads - "
                    + (there
                        ? $"removes its tree at '{path}' with whatever it wrote there, and marks it deleted; {tail}"
                        : $"finds its tree at '{path}' gone "
                            + (left.Count > 0 ? $"and clears what is left of it - {ReportText.Apart(left)} -"
                                : untold.Count > 0 ? "and clears what is left of it"
                                : "with nothing left of it - no record of git's, no copy on a host -")
                            + $" and marks it deleted; {tail}"),
                    [.. lines]),
                RequestStanding.Sound,
                Typed.None,
                ApplyMeets.UnderItsHold,
                cancellationToken,
                there ? [path] : []).ConfigureAwait(false);
        }

        // A tree gone already holds nothing to hold: what is left of it - the commit it stood on, its copies on hosts, and
        // git's record where git keeps one, of a linked worktree someone made there by hand - is delete-worktree's to clear.
        if (!there)
        {
            return await DeletedAsync().ConfigureAwait(false);
        }

        // Held while it goes, as every agent's worktree is: a run holding it is named, and nothing is removed.
        var hold = await HoldAsync(target, met, cancellationToken, path).ConfigureAwait(false);

        return hold.Refusal ?? await RunLockHandle.WhileHeldAsync(hold.Handles, DeletedAsync).ConfigureAwait(false);

        // Its record says it is deleted under the hold its tree went under, so nothing giving that up meets leaves an agent
        // whose tree is gone recorded live.
        async Task<CommandOutcome> DeletedAsync()
        {
            if (await RemovedAsync().ConfigureAwait(false) is { } stopped)
            {
                return stopped;
            }

            try
            {
                _store.UpdateAgent(
                    layout,
                    record.Name,
                    current => current with { State = AgentStates.Deleted, DeletedAt = _clock.GetUtcNow(), Abandoned = false });
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                // Its tree went before its record could say so: a stop of the deletion, which run again marks it deleted - in
                // what stopped it's own code, as its record still says it is live, and beside what the removal took.
                var unmarked = KnownCauses.PartWay(ex, KnownCauses.CodeOfWhatStopped(ex));

                return NotDeleted(unmarked with { Why = $"its tree is gone, and its record could not be written to say so: {unmarked.Why.TrimEnd('.')}" });
            }

            // Unlogged here, as every delete path's apply is: the caller logs it once.
            return OnceRemoved(
                CommandOutcome.Ok(
                    $"deleted {Lower(Agent(record))}, which only read: nothing was folded, its tree is gone, and its directory is kept as its history",
                    lines),
                removed);
        }

        // Its first write is the tree's removal, there or gone already: swept inside delete-worktree, once every check of the
        // removal has passed and right before the first thing goes, so a removal its checks refuse ends nothing (Swept) - a
        // copy a run or a sweep takes in the tree between the check and the removal still keeps the tree, after the sweep.
        // What ends the deletion there, or null where it goes on.
        async Task<CommandOutcome?> RemovedAsync()
        {
            // Which copies hosts keep of it, read under the hold before anything goes, as every deletion reads them and as its
            // dry run does: one that could not tell them would remove the tree and leave the rest unfinished.
            if (HostCopiesOf(context, record, path).Unread is { } copiesUnread)
            {
                return copiesUnread;
            }

            WorktreeOutcome removal;

            try
            {
                removal = await RemoveReadingTreeAsync(_worktrees, context.Layout.MainCheckoutRoot, record, () => Swept(layout, DeleteCommand), within: met.Run, keepsChanged: keepsChanged).ConfigureAwait(false);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                // Raised rather than answered, it ends the deletion as a stop it answered does, in its own code: nothing of the
                // deletion was written before it.
                var raised = KnownCauses.PartWay(ex, KnownCauses.CodeOfWhatStopped(ex));

                return NotDeleted(await HeldNowAsync(raised with { Why = raised.Why.TrimEnd('.') }, KnownCauses.PartWay(ex, KnownCauses.CodeOfWhatStopped(ex)).Outcome(raised.Why, []), removal: null, context, record, path, met).ConfigureAwait(false));
            }

            lines.Add(RemovalLine(removal, address));
            lines.AddRange((removal.Outcome.Details ?? []).Select(detail => $"  {detail}"));

            // The exit code alone is not proof: the agent is deleted only once its tree is gone - and a removal a place the walk
            // could not see past stopped part way ends it in the removal answer's own code (13 where the place alone stopped
            // it), the stop's words first and the place carried on; one that refused or failed, its tree there or not, ends it
            // in its own code too, its words first and the tree still there after them: nothing of the deletion was written
            // before it (StoppedBy).
            IReadOnlyList<string> left = TreeLeft(_fileSystem, path, removal).Said is { } said ? [said] : [];

            if (StoppedBy(removal, left, begun: false, removal.Unforgotten) is not { } ended)
            {
                // Its removal asked of every copy and took each, so nobody held any.
                met.Held = TreeHeld.Nobody;
                removed = removal;
                return null;
            }

            return NotDeleted(await HeldNowAsync(ended.Stop, removal.Outcome, removal, context, record, path, met).ConfigureAwait(false));
        }

        // The lines name the record already, first of all: said once, the agent's other records after them.
        CommandOutcome NotDeleted(KnownCauses.PartWayOf stoppedBy)
            => stoppedBy.Outcome(
                $"{Agent(record)} is not deleted yet: {stoppedBy.Why}. Deal with what is named, then run "
                + $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} again.",
                [.. lines, .. Records(place).Except(lines, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// What ends a deletion's <c>--apply</c>, <paramref name="stopped"/>, as its dry run at that moment says it: whatever stopped
    /// its removal, an answer of it or what it raised, and whatever the deletion had written before, its document is told of every run and every sweep that holds a
    /// copy of the tree at <paramref name="path"/> - those hosts keep and those kept in the tree - read by the reading its dry
    /// run reads them by, the lock asked for the tree its --apply took, within its own hold, as that dry run asks it
    /// (<see cref="AtHold"/>), so a lock that does not read is said as that wherever nothing else asks it; and of those a host
    /// itself answered a sweep or a run there holds, which a dry run, asking no host, cannot name. And where what stopped it ends by itself (<see cref="OutcomeCauses.IsWaited"/>) - as it can only where
    /// nothing had been written (<see cref="StoppedBy"/>) - the request is sound only where nothing else known now stops the
    /// removal: what keeps who holds the copies from being told, a copy kept in the tree that cannot be removed as it stands
    /// among it, or a copy a host keeps that cannot be told, is there
    /// once that has ended, so waiting is no answer, the cause is dropped and the request stands refused - but where the lock or
    /// the record of the copies hosts keep could not be read, as that failure has it, as its dry run says it
    /// (<see cref="DryRuns.StandingOver(RequestStanding?, HarnessException)"/>, <see cref="HoldersMet.Unread"/>) - and where what could
    /// not be read is met at the removal alone, by the one rule of which of the two decides (<see cref="RemovalStop.Beside"/>,
    /// <see cref="HoldersMet.Stop"/>): a removal ended over what no waiting changes keeps its own. Whatever could not be
    /// told - the lock, the record of the copies hosts keep, a family of copies kept in the tree or one of it, a place the look
    /// at them cannot see past - never replaces what ended the deletion, nor the holders that were named
    /// (<see cref="TreeHeld.Untold"/>): it is said after it, once, and not again where that end says it already.
    /// </summary>
    /// <param name="stopped">What ends the deletion.</param>
    /// <param name="ended">What its removal answered, or raised, before how far the deletion had gone by then made that its own code; <see langword="null"/> where it was not asked.</param>
    /// <param name="removal">What delete-worktree answered; <see langword="null"/> where it was not asked, or raised.</param>
    /// <param name="context">The repository.</param>
    /// <param name="record">The agent being deleted.</param>
    /// <param name="path">Its tree.</param>
    /// <param name="met">What the answer's document is composed from.</param>
    private async Task<KnownCauses.PartWayOf> HeldNowAsync(
        KnownCauses.PartWayOf stopped,
        CommandOutcome? ended,
        WorktreeOutcome? removal,
        HarnessContext context,
        AgentRecord record,
        string path,
        HoldersMet met)
    {
        var address = WorktreeAddress.Nested(record.Orchestrator, record.Name);
        var kept = await _worktrees.CopiesHeldAsync(address.Name, context.Layout, path, met.Run, CancellationToken.None).ConfigureAwait(false);
        var (copies, _, unread) = HostCopiesOf(context, record, path);

        // The lock asked for the tree the --apply took too, within its own hold, as its dry run asks it at its hold (AtHold): so
        // the lock is read whatever else is asked, and one that does not read is said as that, never only as the worktree's own
        // lock - nobody else can hold the tree meanwhile, so nobody is named for it. Only where it took one: an --apply that
        // took no hold - a tree gone before it - asks the lock nothing of it, as its dry run asks nothing.
        IReadOnlyList<LockRequest> takes = met.Run is { } run
            ? [.. _runLock.LocalTreesWhole(DeleteCommand, RunId.New(), path).Select(take => take with { Within = run })]
            : [];
        var held = (_treeHolders.Read(context.Layout, takes, copies, kept) with { HostCopiesUnread = unread }).And(removal?.HeldOnHosts ?? []);

        met.Held = held;

        // What its dry run ends on before it weighs any removal - a lock that could not be read, what else it meets at the hold, a
        // record of host copies that could not be read - is what must be put right, not the request: it stands as that failure
        // has it, whatever stopped the removal, as that dry run ends there too (DryRuns.StandingOver).
        met.Unread = held.Unread ?? (held.FirstFailed is { AtHold: true } atHold ? atHold.Failure : null) ?? held.HostCopiesUnread;

        // What its dry run meets at the removal alone, what else kept who holds from being told, is weighed beside what ended
        // this one, as that dry run weighs it (RemovalStop.Beside).
        if (met.Unread is null && held.FirstFailed?.Failure is { } atRemoval)
        {
            met.Stop = RemovalStop.Beside(
                ended is null ? null : new RemovalStop(stopped, DryRuns.StandingOf(ended)),
                RemovalStop.Over(atRemoval, atRemoval.Message, begins: stopped.ExitCode == HarnessExit.Incomplete));
        }

        // What hosts keep that cannot be told is what a wait turns into a refusal over, so that refusal names it.
        var hosts = stopped.Cause.IsWaited() ? ReportText.Apart(HostCopiesLeft(context, path, address).Untold.Select(told => told.Why)) : string.Empty;
        var said = new List<string> { stopped.Why };

        if (hosts.Length > 0 && !stopped.Why.Contains(hosts, StringComparison.Ordinal))
        {
            said.Add(hosts);
        }

        // A copy, or a family of them, the removal ended over is a line of its own already; anything else it ended over is in its
        // words (Unsaid).
        said.AddRange(Unsaid(held.Untold, new HashSet<string>(removal?.Outcome.Details ?? [], StringComparer.Ordinal), said));

        return stopped with
        {
            Why = ReportText.Apart(said),
            Cause = hosts.Length > 0 || held.Untold.Count > 0 ? OutcomeCause.None : stopped.Cause,
        };
    }

    /// <summary>
    /// What of <paramref name="untold"/> a stopped deletion has not said yet, in its order: one copy kept in the tree by its whole
    /// line, which no other words hold, so looked for among the removal's own lines alone (<paramref name="lines"/>); anything
    /// else - the lock, the record of the copies hosts keep, a family of copies, a place, the worktree's own lock, a few at most -
    /// among those lines and by why alone in the words said already (<paramref name="said"/>). Told apart by type
    /// (<see cref="HoldersUntold.OfOneCopy"/>), never by text, so the work is linear in what it is given: each copy one look in a
    /// set, each other reason one read of the words said.
    /// </summary>
    /// <param name="untold">What kept a part of who holds from being told (<see cref="TreeHeld.Untold"/>).</param>
    /// <param name="lines">The lines the removal said.</param>
    /// <param name="said">The words said already: what ended the deletion, and what hosts keep that cannot be told.</param>
    internal static IReadOnlyList<string> Unsaid(IReadOnlyList<HoldersUntold> untold, IReadOnlySet<string> lines, IReadOnlyList<string> said)
    {
        ArgumentNullException.ThrowIfNull(untold);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(said);

        List<string> unsaid = [];

        foreach (var each in untold)
        {
            Work.Step();

            if (lines.Contains(each.Said) || (!each.OfOneCopy && said.Any(words => Read(words).Contains(each.Why, StringComparison.Ordinal))))
            {
                continue;
            }

            unsaid.Add(each.Said);
        }

        return unsaid;

        static string Read(string words)
        {
            Work.Steps(words.Length);
            return words;
        }
    }

    /// <summary>
    /// The removal of the tree of an agent that only reads, whichever command deletes it - delete-agent, the engine's own
    /// deletion of it once its work is over, delete-orchestrator: through delete-worktree, as the agent's, never forced, its
    /// uncommitted changes and its evidence roots going with it - nothing in it is ever anyone's work, and the start of each
    /// of its steps discards it all the same - while every other check of a removal stands: a copy a run or a sweep keeps in
    /// it, and what another program holds there, keep it; the copies hosts keep of it go with it. A tree gone already goes the
    /// same way: the commit it stood on forgotten, its copies on hosts asked, and git's record of it cleared where git keeps
    /// one - never of a repository of its own, only of a linked worktree someone made there by hand - which, where nothing of it is
    /// left, finds nothing (<see cref="WorktreeOutcome.NothingLeft"/>). The one owner of how such a tree is removed.
    /// </summary>
    /// <param name="worktrees">The worktree service that removes it.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="record">The agent's record.</param>
    /// <param name="taking">
    /// What the caller decides once every check of the removal has passed and right before its first write - delete-agent's
    /// sweep (<see cref="IWorktreeService.DeleteAsync"/>), which a copy taken in the tree between the check and the removal
    /// still refuses after it ran; null where nothing is, as for delete-orchestrator, whose first write is the mark of its
    /// deletion, made before.
    /// </param>
    /// <param name="records">What a deletion of the trees of many such agents reads once for all of them; null where it is of one.</param>
    /// <param name="within">The caller's run that holds the tree already, as delete-agent's does; null where it holds nothing, as delete-orchestrator's does not.</param>
    /// <param name="keepsChanged">Whether what the tree holds of its own keeps it instead, the removal refused (<see cref="DeleteAgentRequest.KeepsChanged"/>).</param>
    internal static Task<WorktreeOutcome> RemoveReadingTreeAsync(IWorktreeService worktrees, string mainCheckoutRoot, AgentRecord record, Action? taking = null, RemovalRecords? records = null, RunId? within = null, bool keepsChanged = false)
    {
        ArgumentNullException.ThrowIfNull(worktrees);
        ArgumentNullException.ThrowIfNull(record);

        return worktrees.DeleteAsync(
            mainCheckoutRoot,
            WorktreeAddress.Nested(record.Orchestrator, record.Name).Name,
            force: false,
            ReadingTreeGoes.Evidence && !keepsChanged,
            ReadingTreeGoes.Uncommitted && !keepsChanged,
            asItsAgent: true,
            taking,
            records,
            within,
            CancellationToken.None);
    }

    /// <summary>
    /// What of the tree of an agent that only reads goes with it: its evidence roots and its uncommitted changes, nothing in
    /// it being ever anyone's work (<see cref="RemoveReadingTreeAsync"/>) - and what the dry run of any deletion leaves out of the
    /// checks of the removal it asks (<see cref="RemovalStopAsync"/>), an agent that works having both dealt with before its own.
    /// </summary>
    private static (bool Evidence, bool Uncommitted) ReadingTreeGoes => (Evidence: true, Uncommitted: true);

    /// <summary>
    /// What a deletion says of the tree at <paramref name="path"/> of an agent that only reads once its removal answered
    /// <paramref name="removal"/>: that it is still there, only where it was seen there - what stands at the name is asked, a
    /// link too (<see cref="WorktreeInspector.StandsAt"/>). Null where nothing of a tree stands there, as where a file does;
    /// and where the look failed, that it cannot be told, in the look's own words, so no look that failed is ever taken for a
    /// tree gone - save where the removal answered and did not finish, whose own words say what it could not tell. A removal
    /// that raised said nothing of the look, so the look's failure is said after what it raised. With whether it stands, null
    /// where the look failed. The one owner of the look, for delete-agent and delete-orchestrator alike, asked of a removal
    /// that raised too.
    /// </summary>
    /// <param name="fileSystem">Looks at the name.</param>
    /// <param name="path">The tree's place.</param>
    /// <param name="removal">What delete-worktree answered; <see langword="null"/> where it raised.</param>
    internal static (bool? Stands, string? Said) TreeLeft(IFileSystem fileSystem, string path, WorktreeOutcome? removal)
    {
        try
        {
            return WorktreeInspector.StandsAt(fileSystem, path) ? (true, $"its tree '{path}' is still there") : (false, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, removal is { } answered && RemovalUnfinished(answered) ? null : $"whether its tree '{path}' is still there cannot be told: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Whether <paramref name="removal"/> did not do what it was asked: one that found nothing of the tree anywhere did
    /// (<see cref="WorktreeOutcome.NothingLeft"/>), and so did one that ended in what giving its holds back met once it was done
    /// (<see cref="WorktreeOutcome.MetOnceDone"/>). Named apart from <see cref="Unfinished(Exception)"/>, which catches ask, so
    /// a reading of a catch's filter finds the one it calls.
    /// </summary>
    internal static bool RemovalUnfinished(WorktreeOutcome removal) => removal is { Succeeded: false, NothingLeft: false, MetOnceDone: null };

    /// <summary>
    /// What a deletion of an agent's tree ends with once it was done and <paramref name="removal"/> had removed the tree:
    /// <paramref name="done"/>, and after it what giving the removal's own holds back met (<see cref="WorktreeOutcome.MetOnceDone"/>),
    /// said beside it in its code (<see cref="KnownCauses.MetOnTheWayOut"/>) - never in its place, the agent left recorded live
    /// over a tree that is gone.
    /// </summary>
    /// <param name="done">What the deletion answers.</param>
    /// <param name="removal">What delete-worktree answered; null where it was not asked.</param>
    private static CommandOutcome OnceRemoved(CommandOutcome done, WorktreeOutcome? removal)
        => removal?.MetOnceDone is { } met ? KnownCauses.MetOnTheWayOut(done, met) : done;

    /// <summary>
    /// The line a deletion says of the removal of the tree at <paramref name="address"/> of an agent, as delete-worktree
    /// answered it (<see cref="RemoveReadingTreeAsync"/> for one that only reads): its answer - or, where it found nothing of
    /// the tree anywhere (<see cref="WorktreeOutcome.NothingLeft"/>), that nothing was left, never its refusal of a worktree
    /// by that name. The one wording of it, delete-agent's - of an agent that works and of one that only reads - and
    /// delete-orchestrator's alike.
    /// </summary>
    /// <param name="removal">What delete-worktree answered.</param>
    /// <param name="address">The tree's address.</param>
    internal static string RemovalLine(WorktreeOutcome removal, WorktreeAddress address)
    {
        ArgumentNullException.ThrowIfNull(removal);
        ArgumentNullException.ThrowIfNull(address);

        return removal.NothingLeft
            ? $"{WorktreeService.DeleteCommand} {address.Name}: nothing of it was left - no directory, no record of git's, no copy on a host"
            : $"{WorktreeService.DeleteCommand} {address.Name}: {removal.Outcome.Message}";
    }

    /// <summary>What is said of git's record of the tree at <paramref name="path"/> where it is left.</summary>
    internal static string StillRecorded(string path) => $"git still records '{path}' as a worktree";

    /// <summary>
    /// Deleting a live agent: its fold and rows - or nothing, abandoning it - then its transcripts and evidence kept, its
    /// closing recorded, and its worktree's removal asked for.
    /// </summary>
    private async Task<CommandOutcome> CloseAsync(Target target, FoldAllowances allowances, AgentPlanned? expected, Flow.FoldIntent? intent, bool byRun, bool apply, bool discard, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, place, path) = (target.Context, target.Layout, target.Record, target.Place, target.Path);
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
                // Named on every exit a dry run makes, refused or not: who holds what its --apply takes - in the refusal's own
                // code, which its --apply meets before its hold.
                return !apply
                    ? await DryRemovalAsync(json, target, unfoldable, DryRuns.StandingOf(unfoldable), Typed.None, ApplyMeets.BeforeItsHold, cancellationToken, context.Layout.MainCheckoutRoot, path).ConfigureAwait(false)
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

                return await DryRemovalAsync(json, target, refusal, refusedStanding, refusedTyped, ApplyMeets.UnderItsHold, cancellationToken, context.Layout.MainCheckoutRoot, path).ConfigureAwait(false);
            }

            // Which git worktree this is, as its --apply reads it before it writes: one that cannot be read fails both alike.
            if (StampOf(target).Failure is { } unread)
            {
                return await DryRemovalAsync(json, target, unread, standing: null, Typed.None, ApplyMeets.UnderItsHold, cancellationToken, context.Layout.MainCheckoutRoot, path).ConfigureAwait(false);
            }

            var evidence = dry.Evidence.Files.Count == 0
                ? "its evidence roots hold nothing to keep"
                : $"{ReportText.Counted(dry.Evidence.Files.Count, "evidence file")}, to be kept in a directory named for the run in '{place.EvidenceDirectory}'";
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
                        ? [$"{ReportText.Counted(dry.Discarded.Count, "changed path")} discarded:", .. dry.Discarded.Select(relative => $"  {relative}"), "files git ignores that it was never handed are deleted with its worktree too, and are not listed"]
                        : OrchestrationReports.FoldAndRowLines(dry.Fold!.Plan, dry.Fold.Rows, place.RowsDirectory, applied: false),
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
                ApplyMeets.UnderItsHold,
                cancellationToken,
                context.Layout.MainCheckoutRoot,
                path).ConfigureAwait(false);
        }

        var hold = await HoldAsync(target, met, cancellationToken, context.Layout.MainCheckoutRoot, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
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

            // Every refusal of the deletion has passed: swept right before its first write, its fold's or its evidence's (Swept).
            Swept(layout, DeleteCommand);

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
                var written = await WriteRecordedAsync(context, layout, record, place, path, seed!, fold, tree!, intent, met).ConfigureAwait(false);

                // The work the delete folded back rides the answer as its facts, whatever form the answer is asked in - as
                // far as it went, where it stopped part way, since that much is in the main tree now.
                met.Folded = FoldedOf(written, context);

                if (written.Failure is { } failure)
                {
                    return failure with { Message = $"{failure.Message} Nothing was removed." };
                }

                seed = written.Seed;
                lines.AddRange(OrchestrationReports.FoldAndRowLines(fold.Plan, written.Rows, place.RowsDirectory, applied: true));
                notes = written.Notes;
            }

            IReadOnlyList<string> Live() => [.. lines, .. notes, .. Records(place)];

            // Until the closing is recorded, the agent is live: anything that stops it here says what is in, and a run again
            // measures it afresh.
            const int stopped = HarnessExit.Incomplete;
            EvidenceKept kept;

            try
            {
                if (!discard)
                {
                    // Nothing may be left to fold: the removal discards the worktree's uncommitted work on this measurement alone.
                    var after = await FoldOf(record).MeasureAsync(
                        context.Layout.MainCheckoutRoot,
                        path,
                        record.Base!,
                        seed!,
                        allowances.Settled,
                        TwoChangePolicy.Of(context, allowances.Merge) with { ByRun = byRun },
                        Changes(context, layout, record, keeping: false),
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
                        discard ? lost.ExitCode : stopped,
                        $"{Agent(record)} was not deleted, because its transcripts could not be kept: {lost.Message}. {what}; its worktree is kept, and nothing "
                        + $"was removed. Run {again} again once that is dealt with.",
                        Live());
                }

                // The evidence roots named before the fold and after it: a fold can bring a change of worktrees.evidenceRoots into
                // the main tree's configuration, and a root it dropped would go unkept.
                var reloaded = await _contextLoader.LoadAsync(context.Layout.MainCheckoutRoot, CancellationToken.None).ConfigureAwait(false);
                var roots = context.Config.Worktrees.EvidenceRoots.Concat(reloaded.Config.Worktrees.EvidenceRoots).Distinct(StringComparer.Ordinal).ToList();
                var keeping = OrchestratorLayout.KeptEvidence(hold.Run.ToString());
                var destination = layout.AgentPlaceAt(_fileSystem, record.Name).KeptEvidence(keeping);
                kept = await _evidence.KeepAsync(path, roots, measured.Evidence.Files, destination, CancellationToken.None).ConfigureAwait(false);

                if (kept.Problem is { } problem)
                {
                    return CommandOutcome.Failed(
                        discard ? problem.Code : stopped,
                        $"{Agent(record)} was not deleted, because its evidence could not be kept: {problem.Why}. {what}; its worktree and its evidence are "
                        + "kept, and nothing was removed.",
                        Live());
                }

                lines.Add(EvidenceLine(kept, destination));
                var holding = await FoldOf(record).HeldAsync(path, seed, [], Floor(context), CancellationToken.None).ConfigureAwait(false);
                target = target with { Record = Close(target, stamp!, discard, kept.Kept.Count > 0 ? keeping : string.Empty, holding) };
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                // Discarded, nothing went in: what stopped it ends it in its code (KnownCauses.CodeOfWhatStopped).
                var partWay = KnownCauses.PartWay(ex, discard ? KnownCauses.CodeOfWhatStopped(ex) : stopped);

                return partWay.Outcome(
                    $"{Agent(record)} was not deleted: {ReportText.Sentence(partWay.Why)} {what}; its worktree is kept, and nothing was removed. Run "
                    + $"{again} again once that is dealt with.",
                    Live());
            }

            return await AfterClosingAsync(target, kept.Kept, lines, met).ConfigureAwait(false);
        }).ConfigureAwait(false);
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
    private async Task<CommandOutcome> AfterClosingAsync(Target target, IReadOnlyDictionary<string, string> kept, List<string> lines, HoldersMet met)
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

            return await RemoveAsync(target, lines, begun: true, met).ConfigureAwait(false);
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            return await ClosedByAsync(target, ex, lines, met).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Deleting a closed agent again: nothing is folded; its worktree is compared with what closing it recorded, never with
    /// the main tree, its evidence and transcripts are kept again, and its removal is asked for again.
    /// </summary>
    private async Task<CommandOutcome> FinishAsync(Target target, FoldAllowances allowances, bool apply, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (context, layout, record, place, path) = (target.Context, target.Layout, target.Record, target.Place, target.Path);
        var closing = record.Closing!;

        if (allowances.Given.Count > 0)
        {
            return CommandOutcome.Usage(
                $"{Letting(allowances)}, and {Lower(Agent(record))}, closed at "
                + $"{OrchestrationReports.Moment(closing.At)}, is never folded again. Nothing was read, written or removed.");
        }

        var was = $"{Agent(record)} was closed at {OrchestrationReports.Moment(closing.At)} - "
            + (record.Abandoned is true ? "abandoned, with nothing folded" : "its fold and rows are in the main tree")
            + (closing.Evidence.Length > 0 ? $", its evidence kept in '{place.KeptEvidence(closing.Evidence)}'" : string.Empty)
            + " - and its worktree's removal did not finish";
        var removal = OrchestrationReports.Line(WorktreeService.DeleteCommand, target.Address.Name, "--discard-uncommitted", "--delete-evidence");
        var again = OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name);

        switch (target.Standing.Kind)
        {
            case Standing.Registered:
                string? stamp;

                try
                {
                    stamp = WorktreeStamp.Of(_fileSystem, target.Standing.AdministrativeDirectory!);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    return await EndedAsync(CommandOutcome.Failed(
                        KnownCauses.UnplacedCode(ex),
                        $"{was}. Which git worktree '{path}' is cannot be read now - {ex.Message.TrimEnd('.')} - so whether it is the one closed then "
                        + $"cannot be told. Nothing of it was read or removed; run {again} again once it can be read.")).ConfigureAwait(false);
                }

                if (stamp is null)
                {
                    return await EndedAsync(CommandOutcome.Refused(
                        $"{was}. git names no '{WorktreeStamp.FileName}' in the git directory of '{path}', so whether it is the worktree closed then "
                        + $"or one made there since cannot be told. Nothing of it was read or removed: once what it holds is copied out, {removal} "
                        + $"removes it, and {again} then finishes this agent.")).ConfigureAwait(false);
                }

                if (stamp != closing.Stamp)
                {
                    return await EndedAsync(CommandOutcome.Refused(
                        $"{was}. '{path}' is not the worktree closed then: git knows it as another, made there since. Nothing of it was read or removed, "
                        + $"and it is not this agent's: {OrchestrationReports.Line(WorktreeService.DeleteCommand, target.Address.Name)} removes it once what "
                        + $"it holds is kept, and {again} then finishes this agent.")).ConfigureAwait(false);
                }

                IReadOnlyList<string> changed;

                try
                {
                    changed = await FoldOf(record)
                        .ChangedSinceAsync(context.Layout.MainCheckoutRoot, path, closing, _store.ReadSeed(layout, record.Name), Floor(context), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (TreeUnread(ex))
                {
                    return await EndedAsync(CommandOutcome.Failed(
                        KnownCauses.UnplacedCode(ex),
                        $"{was}. What its worktree holds cannot be read now - {ex.Message.TrimEnd('.')} - so whether work was done in it since cannot be told. "
                        + $"Nothing of it was removed; run {again} again once it can be read.")).ConfigureAwait(false);
                }

                if (changed.Count > 0)
                {
                    return await EndedAsync(CommandOutcome.Failed(
                        HarnessExit.Incomplete,
                        $"{was}, and its worktree holds {ReportText.Counted(changed.Count, "file")} its closing did not record, changed or new since: work done in an agent "
                        + $"already closed, which nothing folds again and nothing discards unseen. Copy it out, then remove the worktree with {removal}, "
                        + $"and {again} finishes this agent.",
                        [.. changed.Select(relative => $"  {relative}"), .. Records(place)])).ConfigureAwait(false);
                }

                break;

            case Standing.Husk or Standing.Gone:
                break;

            default:
                return CommandOutcome.Refused(Unusable(record, path, target.Standing));
        }

        // A directory that is no longer a git worktree is refused for itself before the hold: every --apply of it leaves the removal
        // unfinished, so its request stands refused, dry run and --apply alike, whatever the hold meets - a run holding it among
        // it, which is then not all that is in the way (HoldersMet.RefusedForItself).
        if (target.Standing.Kind == Standing.Husk)
        {
            met.RefusedForItself = Husk(target, was, applied: true);
        }

        if (!apply)
        {
            // A directory that is no longer a git worktree: every --apply keeps its evidence again and leaves the removal
            // unfinished, so its dry run answers as that --apply does, keeping nothing - and asks nothing of the removal,
            // nor of the copies it takes, which that --apply stops before it reaches: like a refusal met before the
            // deletion is weighed, a dry run of a deletion DryRemovalAsync does not compose.
            if (target.Standing.Kind == Standing.Husk)
            {
                return Dry(json, context.Layout, DeleteCommand, CommandOutcome.Failed(HarnessExit.Incomplete, Husk(target, was, applied: false)), met.Standing, path);
            }

            // Closed or gone, the removal's questions are the same ones a live agent's dry run asks, unqualified by the
            // agent's state: a copy a run holds leaves the --apply's removal unfinished, and the dry run says so.
            return await DryRemovalAsync(
                json,
                target,
                CommandOutcome.Ok($"dry run: {Lower(was)}; pass --apply to {(target.Standing.Kind == Standing.Gone ? "finish the removal" : "keep its evidence again and finish the removal")}"),
                RequestStanding.Sound,
                Typed.None,
                ApplyMeets.UnderItsHold,
                cancellationToken,
                path).ConfigureAwait(false);
        }

        var hold = target.Standing.Kind == Standing.Husk
            ? await HoldAsync(context.Layout, DeleteCommand, met, cancellationToken, path).ConfigureAwait(false)
            : await HoldAsync(target, met, cancellationToken, path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
        {
            // Which copies hosts keep of it, read before anything is kept again, as its dry run reads them - save for a
            // directory that is no longer a git worktree, whose --apply stops before the removal, and whose dry run asks
            // nothing of it.
            if (target.Standing.Kind != Standing.Husk && HostCopiesOf(target).Unread is { } copiesUnread)
            {
                return copiesUnread;
            }

            // Every refusal of the deletion has passed: swept right before its first write (Swept).
            Swept(layout, DeleteCommand);

            var lines = new List<string>();

            try
            {
                var transcripts = await TranscriptsAsync(layout, record).ConfigureAwait(false);
                lines.AddRange(transcripts.Lines);

                if (transcripts.Failed is { } lost)
                {
                    return Closed(target, new KnownCauses.PartWayOf(HarnessExit.Incomplete, $"its transcripts could not be kept: {lost.Message}"), lines);
                }

                if (target.Standing.Kind == Standing.Gone)
                {
                    return await RemoveAsync(target, lines, begun: true, met).ConfigureAwait(false);
                }

                // Kept again, into a directory of its own: a run that held a file open when the removal stopped may have gone
                // on writing it, and one directory for both would refuse every run after the first as a clash. Nothing was
                // measured before, so nothing is compared with a measure.
                var destination = layout.AgentPlaceAt(_fileSystem, record.Name).KeptEvidence(OrchestratorLayout.KeptEvidence(hold.Run.ToString()));
                var kept = await _evidence.KeepAsync(path, context.Config.Worktrees.EvidenceRoots, measured: null, destination, CancellationToken.None).ConfigureAwait(false);

                if (kept.Problem is { } problem)
                {
                    return Closed(target, new KnownCauses.PartWayOf(HarnessExit.Incomplete, $"its evidence could not be kept again: {problem.Why}"), lines);
                }

                lines.Add(EvidenceLine(kept, destination));

                if (target.Standing.Kind == Standing.Husk)
                {
                    // Never forced from here: --force checks nothing, and a directory with no .git of its own is what a removal
                    // that stopped part way leaves - or a directory made there since, which nothing here can tell apart.
                    return CommandOutcome.Failed(HarnessExit.Incomplete, Husk(target, was, applied: true), [.. lines, .. Records(place)]);
                }

                return await AfterClosingAsync(target, kept.Kept, lines, met).ConfigureAwait(false);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                return await ClosedByAsync(target, ex, lines, met).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        // What ends the deletion of a worktree git still knows before its removal is weighed - which git worktree it is not
        // told, or not the one closed, or work done in it since - ends its --apply alike before anything is taken; its dry run
        // is answered as every deletion's is (DryRemovalAsync): who holds what that --apply takes, and past it a record of the
        // copies hosts keep that cannot be read, which heldUnread names - in that end's own code, met before the hold.
        async Task<CommandOutcome> EndedAsync(CommandOutcome ended)
            => apply ? ended : await DryRemovalAsync(json, target, ended, DryRuns.StandingOf(ended), Typed.None, ApplyMeets.BeforeItsHold, cancellationToken, path).ConfigureAwait(false);
    }

    /// <summary>Deleting a live agent whose worktree is gone, with nothing folded: its transcripts kept, and what is left of the worktree removed.</summary>
    private async Task<CommandOutcome> AbandonGoneAsync(Target target, bool apply, bool json, HoldersMet met, CancellationToken cancellationToken)
    {
        var (layout, record, place) = (target.Layout, target.Record, target.Place);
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
                ApplyMeets.UnderItsHold,
                cancellationToken,
                target.Path).ConfigureAwait(false);
        }

        var hold = await HoldAsync(target, met, cancellationToken, target.Path).ConfigureAwait(false);

        if (hold.Refusal is { } held)
        {
            return held;
        }

        return await RunLockHandle.WhileHeldAsync(hold.Handles, async () =>
        {
            // Which copies hosts keep of it, read before anything is kept, as its dry run reads them.
            if (HostCopiesOf(target).Unread is { } copiesUnread)
            {
                return copiesUnread;
            }

            // Every refusal of the deletion has passed: swept right before its first write (Swept).
            Swept(layout, DeleteCommand);

            var transcripts = await TranscriptsAsync(layout, record).ConfigureAwait(false);

            if (transcripts.Failed is { } lost)
            {
                return CommandOutcome.Failed(
                    lost.ExitCode,
                    $"{Agent(record)} was not deleted, because its transcripts could not be kept: {lost.Message}. Nothing was removed; run {again} again once "
                    + "that is dealt with.",
                    [.. transcripts.Lines, .. Records(place)]);
            }

            // With no closing to write, a transcript kept is all this deletion writes before its removal: where none was, that
            // removal is its first write, and ends it in its own code. What its removal took is said whatever ends it then: the
            // one list both answer with.
            var lines = new List<string>(transcripts.Lines);

            try
            {
                return await RemoveAsync(target, lines, begun: transcripts.Kept, met).ConfigureAwait(false);
            }
            catch (Exception ex) when (Unfinished(ex))
            {
                var raised = KnownCauses.PartWay(ex, RemovalEnd(KnownCauses.CodeOfWhatStopped(ex), transcripts.Kept));
                var partWay = await HeldNowAsync(raised with { Why = raised.Why.TrimEnd('.') }, KnownCauses.PartWay(ex, KnownCauses.CodeOfWhatStopped(ex)).Outcome(raised.Why, []), removal: null, target.Context, record, target.Path, met).ConfigureAwait(false);

                return partWay.Outcome(
                    $"{Agent(record)} was not deleted: {ReportText.Sentence(partWay.Why)} Run {again} again once that is dealt with.",
                    [.. lines, .. Records(place)]);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes an agent's worktree and the copies hosts keep of it through delete-worktree - never forced, its evidence
    /// check kept - then proves it: the directory gone, git's record of it gone, and no copy of it recorded on a host that
    /// its removal deals with (<see cref="LeftAsync"/>), its line said as every deletion of an agent's tree says it
    /// (<see cref="RemovalLine"/>). Only then is the agent deleted, its closing kept as its history; a removal that refused or
    /// failed ends the deletion, the removal's words first and what is left after them (<see cref="StoppedBy"/>): incomplete
    /// where the deletion has written of its own by then - a closing, its fold with it, or a transcript of an agent whose
    /// worktree is gone - and in the removal's own code where it has not, as its dry run says it would
    /// (<see cref="Begins"/>). Anything left after one that succeeded makes it incomplete.
    /// </summary>
    /// <param name="target">The agent being deleted.</param>
    /// <param name="lines">What is said of the deletion so far, added to.</param>
    /// <param name="begun">Whether the deletion has written of its own: a closing, or at least one transcript kept.</param>
    /// <param name="met">What the answer's document is composed from.</param>
    private async Task<CommandOutcome> RemoveAsync(Target target, List<string> lines, bool begun, HoldersMet met)
    {
        var record = target.Record;

        // Closed, it records whether it was abandoned; still live, its worktree is gone and nothing of it can be folded.
        var abandoned = record.Abandoned ?? true;
        WorktreeOutcome? removal = null;

        // Whether a record of git's names its worktree before the removal asks git to clear it: that one is its own then, so
        // another that cannot be read is not, and keeps nothing of it from being told once it went.
        var named = (await RecordLeftAsync(target.Context, target.Path).ConfigureAwait(false)).Recorded;

        if (await LeavesToRemoveAsync(target).ConfigureAwait(false))
        {
            removal = await _worktrees
                .DeleteAsync(target.Context.Layout.MainCheckoutRoot, target.Address.Name, force: false, deleteEvidence: false, discardUncommitted: true, asItsAgent: true, within: met.Run, cancellationToken: CancellationToken.None)
                .ConfigureAwait(false);

            lines.Add(RemovalLine(removal, target.Address));
            lines.AddRange((removal.Outcome.Details ?? []).Select(detail => $"  {detail}"));
        }

        // A worktree gone before delete-worktree was asked leaves the main checkout keeping the commit it stood on alive for
        // nothing: forgotten here, as delete-worktree forgets it with the worktree. One that cannot be is what is left, whichever
        // was to forget it (StoppedBy).
        var unforgotten = removal is null
            ? await WorktreeKeepalive.ForgetAsync(_gitClient, _fileSystem, target.Context.Layout.MainCheckoutRoot, target.Address.Name, CancellationToken.None).ConfigureAwait(false)
            : removal.Unforgotten;

        // The exit code alone is not proof - and a removal a place the walk could not see past stopped part way ends the
        // deletion in the removal answer's own code (13 where the place alone stopped it), the stop's words first and the
        // place carried on, whatever is left; one that refused or failed ends it with its words first and what is left after
        // them (StoppedBy).
        var (stillLeft, untold) = await LeftAsync(target.Context, target.Path, target.Address, named).ConfigureAwait(false);

        if (StoppedBy(removal, [.. stillLeft, .. untold], begun, unforgotten) is { } ended)
        {
            var stoppedBy = await HeldNowAsync(ended.Stop, removal?.Outcome, removal, target.Context, record, target.Path, met).ConfigureAwait(false);

            return record.State == AgentStates.Closed
                ? Closed(target, stoppedBy, lines)
                : stoppedBy.Outcome(
                    $"{Agent(record)} is not deleted yet: {stoppedBy.Why}. Deal with what is named, then run "
                    + $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted")} again.",
                    [.. lines, .. Records(target.Place)]);
        }

        // Its removal asked of every copy and took each, so nobody held any.
        met.Held = TreeHeld.Nobody;
        _store.UpdateAgent(target.Layout, record.Name, current => current with { State = AgentStates.Deleted, DeletedAt = _clock.GetUtcNow(), Abandoned = abandoned });

        // Nothing merges from them any more: they go once its record says it is deleted, and one that cannot is said, never
        // a deletion left unfinished.
        if (Copies(target.Place).Remove() is { } stillKept)
        {
            lines.Add(stillKept);
        }

        return OnceRemoved(
            CommandOutcome.Ok(
                $"deleted {Lower(Agent(record))}: {(abandoned ? "abandoned, with nothing folded" : "its fold and rows are in the main tree")}, "
                + "and its worktree, git's record of it and every copy of it recorded on a host are gone; its directory is kept as its history",
                [.. lines, .. Records(target.Place)]),
            removal);
    }

    /// <summary>
    /// Whether delete-worktree has anything of the agent's worktree to remove: the worktree there, or something of one gone -
    /// or what cannot be told of it - read as its removal reads it (<see cref="LeftAsync"/>). Where nothing is, nothing is asked
    /// of it, by an <c>--apply</c> and by its dry run alike: it would answer that nothing of the tree is left.
    /// </summary>
    /// <param name="target">The agent being deleted.</param>
    private async Task<bool> LeavesToRemoveAsync(Target target)
        => target.Standing.Kind != Standing.Gone || (await LeftAsync(target.Context, target.Path, target.Address).ConfigureAwait(false)) is not ([], []);

    /// <summary>
    /// Whether the deletion of an agent writes anything of its own before its removal is asked for - what
    /// <see cref="RemoveAsync"/> is told once it has, foretold for its dry run: a closing, which an agent that works is given
    /// where its worktree is there and a closed one has, or a transcript kept, which of a live one whose worktree is gone is all
    /// there is to write and is looked for where the --apply finds it. The deletion of one that only reads writes nothing.
    /// </summary>
    /// <param name="target">The agent whose deletion is asked about.</param>
    private bool Begins(Target target)
        => !target.Record.Reads
            && (target.Record.State == AgentStates.Closed
                || target.Standing.Kind != Standing.Gone
                || (target.Record.Session is { } session && _transcripts.Find(session).Files.Count > 0));

    /// <summary>
    /// What would stop the removal of an agent's tree, or null where nothing known now would: each check of the removal, of a
    /// tree there and of git's record of one gone alike (<see cref="IWorktreeService.MeasureDeletionAsync"/>), its evidence and
    /// its uncommitted changes waived, which go with an agent that only reads and which the deletion of one that works keeps and
    /// folds or discards first; then what of the tree cannot be told, so nothing could prove it gone - a copy a host keeps
    /// (<see cref="HostCopiesLeft"/>), and, of the worktree of an agent that works, git's record of it, which that deletion looks
    /// for once the worktree went (<see cref="LeftAsync"/>) - ended by the same owner (<see cref="StoppedBy"/>,
    /// <see cref="RemovalEnd"/>). What waiting does not change decides over what ends by itself
    /// (<see cref="OutcomeCauses.IsWaited"/>): files another program holds open are the stop, the request sound, only where
    /// nothing else is, and otherwise end the removal still, in their code and no wait (<see cref="RemovalStop.Beside"/>), said
    /// beside it - as a copy held in the tree does beside what cannot be told. Alone, a copy kept in the tree that a run or a sweep holds is no stop here: it
    /// is answered beside its holder (<see cref="DryRuns.Answer"/>), and a check that refuses beside it is the stop.
    /// </summary>
    /// <param name="target">The agent whose deletion is asked about.</param>
    /// <param name="begun">Whether the deletion writes anything of its own before its removal.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <returns>What ends it, with the lines that say it: what it is, then those the removal's own answer gives.</returns>
    private async Task<(RemovalStop Stop, IReadOnlyList<string> Lines)?> RemovalStopAsync(Target target, bool begun, CancellationToken cancellationToken)
    {
        if (!await LeavesToRemoveAsync(target).ConfigureAwait(false))
        {
            return null;
        }

        var measured = await _worktrees
            .MeasureDeletionAsync(target.Context.Layout.MainCheckoutRoot, target.Address.Name, ReadingTreeGoes.Evidence, ReadingTreeGoes.Uncommitted, asItsAgent: true, cancellationToken)
            .ConfigureAwait(false);

        var refused = measured is null or { Cause: OutcomeCause.LockHeld } ? ((RemovalStop Stop, IReadOnlyList<string> Lines)?)null : Stop(StoppedBy(WorktreeOutcome.Failed(measured), [], begun, [])!.Value.Stop, measured);

        if (refused is not null && !measured!.Cause.IsWaited())
        {
            return refused;
        }

        var untold = HostCopiesLeft(target.Context, target.Path, target.Address).Untold;

        // Of a worktree gone already, git's record is the check's above; an agent that only reads has its tree alone proved gone.
        if (!target.Record.Reads && target.Standing.Kind != Standing.Gone && (await RecordLeftAsync(target.Context, target.Path).ConfigureAwait(false)).Untold is { } record)
        {
            untold.Add(record);
        }

        if (untold.Count == 0)
        {
            return refused;
        }

        var left = CommandOutcome.Failed(CopyLeft.EndOf(untold.Select(told => told.Left)), ReportText.Apart(untold.Select(told => told.Why)));
        var stop = Stop(new KnownCauses.PartWayOf(RemovalEnd(left.ExitCode, begun), left.Message), left);

        // What stops the removal first, files another program holds or a copy a run or a sweep does, ends it still, though no wait
        // beside what waiting does not change: weighed by the one rule of the two (RemovalStop.Beside), as the --apply ends.
        var waited = refused?.Stop ?? (measured is { Cause: OutcomeCause.LockHeld } ? RemovalStop.Held(begun) : null);

        return (RemovalStop.Beside(waited, stop.Stop), [.. stop.Lines, .. refused?.Lines ?? []]);

        static (RemovalStop Stop, IReadOnlyList<string> Lines) Stop(KnownCauses.PartWayOf end, CommandOutcome met)
            => (new(end, DryRuns.StandingOf(met)), [$"its removal could not finish now: {end.Why.TrimEnd('.')}", .. (met.Details ?? []).Select(detail => $"  {detail}")]);
    }

    /// <summary>
    /// What a deletion ends with where its worktree's removal answered <paramref name="removal"/> and <paramref name="left"/>
    /// is what is left of it, or null where nothing is and nothing stopped it - with each thing left, beside what the removal
    /// itself answers, as a clause of its own, for an answer that says the end of one of several trees alone to say the others'
    /// on their lines. A removal a place the walk could not see past
    /// stopped part way (<see cref="CommandOutcome.Untold"/>) ends it as the one owner of a stop part way composes it
    /// (<see cref="KnownCauses.PartWay(CommandOutcome, int)"/>): the removal answer's own code - 13 where the place alone
    /// stopped it - and the words of the end that stopped it said first, whatever is left after them, and
    /// the place carried on. A removal that did not succeed otherwise - refused or failed, the tree there still or gone
    /// already: a copy a run keeps in it, commits no ref of the main checkout reaches, what another program holds there,
    /// git's record of a gone tree not cleared, the copies hosts keep of it not all dealt with - ends it with its own words
    /// first and what is left after them, in the code <see cref="RemovalEnd"/> gives: that removal's own where nothing of the
    /// deletion was written before it, incomplete (21) where something was. A ref of the main checkout that keeps the commit the
    /// tree stood on alive and that git would not remove (<paramref name="unforgotten"/>) is left too, said after what else is,
    /// and ends it by the same rule in git's code where no removal refused, whether delete-worktree was asked or not. Incomplete where the removal
    /// answered that it succeeded, or was not asked, and something is still left that nothing failed over, why being what is
    /// left. A removal that found nothing of
    /// the tree anywhere (<see cref="WorktreeOutcome.NothingLeft"/>) is no failure here: nothing is left. Nor is one that was
    /// done and whose holds, given back, left a claim (<see cref="WorktreeOutcome.MetOnceDone"/>): the deletion goes on, and
    /// says that beside its own end (<see cref="OnceRemoved"/>). Where the removal's
    /// own refusal ends it, so does what that refusal was for (<see cref="CommandOutcome.Cause"/>): a copy a run or a sweep
    /// holds is waited for, and the same deletion, asked again, goes through.
    /// </summary>
    /// <param name="removal">What delete-worktree answered; null where it was not asked.</param>
    /// <param name="left">What is left, each said as a clause.</param>
    /// <param name="begun">Whether anything of the deletion was written before the removal was asked (<see cref="RemovalEnd"/>).</param>
    /// <param name="unforgotten">
    /// Each ref that keeps the commit the tree stood on alive and that git would not remove, with why - as delete-worktree
    /// answered them (<see cref="WorktreeOutcome.Unforgotten"/>), or as the deletion met them where it was not asked; empty
    /// where each is gone.
    /// </param>
    /// <remarks>
    /// The one owner of how a removal of an agent's tree ends a deletion: delete-agent, its dry run of an agent that only
    /// reads, and delete-orchestrator's removal of the tree of such an agent end by it alike - so no deletion marks an agent
    /// deleted over a removal that did not finish.
    /// </remarks>
    internal static (KnownCauses.PartWayOf Stop, IReadOnlyList<string> Left)? StoppedBy(WorktreeOutcome? removal, IReadOnlyList<string> left, bool begun, IReadOnlyList<(string Ref, string Why)> unforgotten)
    {
        left = [.. left, .. unforgotten.Select(kept => $"the main checkout still keeps the commit it stood on alive at '{kept.Ref}', which could not be removed: {kept.Why.TrimEnd('.')}")];

        var unfinished = removal is not null && RemovalUnfinished(removal) ? removal.Outcome : null;

        // One done, whatever giving its holds back then met - a place among it - stopped at nothing.
        var answered = removal is { MetOnceDone: null } ? removal.Outcome : null;

        if (answered?.Untold is null && left.Count == 0 && unfinished is null)
        {
            return null;
        }

        var stopped = answered is null ? null : KnownCauses.PartWay(answered, HarnessExit.Incomplete);

        if (stopped?.Untold is null)
        {
            if (unfinished is null)
            {
                return (new(unforgotten.Count > 0 ? RemovalEnd(GitFailure.Exit, begun) : HarnessExit.Incomplete, ReportText.Apart(left)), left);
            }

            return (new(RemovalEnd(unfinished.ExitCode, begun), After($"{WorktreeService.DeleteCommand} did not finish: {unfinished.Message.TrimEnd('.')}")) { Cause = begun ? OutcomeCause.None : unfinished.Cause }, left);
        }

        return (stopped with { Why = After(stopped.Why.TrimEnd('.')) }, left);

        string After(string first) => ReportText.Apart([first, .. left]);
    }

    /// <summary>
    /// The code a deletion ends in whose removal of an agent's tree did not finish, by what the deletion had written by then:
    /// the removal's own (<paramref name="removal"/>) where nothing was - the agent is as it was, so the end is the removal's -
    /// and incomplete (21) where something was: a fold and its closing, a transcript kept, the mark of an orchestrator's
    /// deletion, which run again goes on from there. The one rule of it, for an <c>--apply</c> (<see cref="StoppedBy"/>) and for
    /// the dry run that foretells it (<see cref="DryRuns.Answer"/>) - save a place the look could not see past, which ends either
    /// refused (13), naming the place, whatever had been written (<see cref="KnownCauses.PartWay(Exception, int)"/>): this
    /// decides only the other ends.
    /// </summary>
    /// <param name="removal">The code the removal ended in.</param>
    /// <param name="begun">Whether anything of the deletion was written before the removal.</param>
    internal static int RemovalEnd(int removal, bool begun) => begun ? HarnessExit.Incomplete : removal;

    /// <summary>
    /// What is said of a closed agent whose removal <paramref name="stopped"/> stopped, as <see cref="KnownCauses.PartWay(Exception, int)"/> ends it,
    /// its document told who holds its copies as one whose removal answered a stop is (<see cref="HeldNowAsync"/>).
    /// </summary>
    private async Task<CommandOutcome> ClosedByAsync(Target target, Exception stopped, IReadOnlyList<string> lines, HoldersMet met)
    {
        var partWay = KnownCauses.PartWay(stopped, HarnessExit.Incomplete);
        var ended = await HeldNowAsync(partWay with { Why = partWay.Why.TrimEnd('.') }, KnownCauses.PartWay(stopped, KnownCauses.CodeOfWhatStopped(stopped)).Outcome(partWay.Why, []), removal: null, target.Context, target.Record, target.Path, met).ConfigureAwait(false);

        return Closed(target, ended, lines);
    }

    /// <summary>
    /// What is said of a closed agent whose removal <paramref name="stopped"/> stopped - its code, why, and the place that
    /// stopped it carried on where one did: what stopped it, what is in, and that running delete-agent again finishes it.
    /// </summary>
    private CommandOutcome Closed(Target target, KnownCauses.PartWayOf stopped, IReadOnlyList<string> lines)
    {
        var record = target.Record;

        return stopped.Outcome(
            $"{Agent(record)} is closed and not deleted yet: {stopped.Why}. "
            + (record.Abandoned is true ? "Nothing of it was folded" : "Its fold and rows are in the main tree")
            + $", and it is closed, so nothing folds it again. Deal with what is named, then run {OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} "
            + "again: it folds nothing, and finishes the removal or names what stops it.",
            [.. lines, .. Records(target.Place)]);
    }

    /// <summary>
    /// What is left of an agent's tree at <paramref name="path"/>, its address <paramref name="address"/>: its directory, git's
    /// record of it, and the copies recorded on hosts that its removal deals with (<see cref="HostCopiesLeft"/>) - asked alike by
    /// the deletion of an agent that works, before and after its removal, and by the dry run of any deletion of one whose tree is
    /// gone. git's record is looked for among git's records themselves (<see cref="RecordLeftAsync"/>), so another worktree no
    /// reader can tell never keeps this one's from being told. What cannot be told - the directory, git's record, what hosts keep - is said apart (<c>Untold</c>), in
    /// the order a removal meets it, never taken for nothing left.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="path">The tree.</param>
    /// <param name="address">Its address.</param>
    /// <param name="named">
    /// Whether a record of git's that reads named the tree before its removal: git keeps one of a worktree, so one that cannot be
    /// read is another's, as the dry run, which still finds its own, has it.
    /// </param>
    private async Task<(List<string> Left, List<string> Untold)> LeftAsync(HarnessContext context, string path, WorktreeAddress address, bool named = false)
    {
        var left = new List<string>();
        var untold = new List<string>();

        try
        {
            if (_fileSystem.KindOf(path) != PathKind.None)
            {
                left.Add($"'{path}' is still there");
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            untold.Add($"whether '{path}' is still there cannot be told: {ex.Message.TrimEnd('.')}");
        }

        var recorded = await RecordLeftAsync(context, path).ConfigureAwait(false);
        var copies = HostCopiesLeft(context, path, address);

        return (
            [.. left, .. recorded.Recorded ? [StillRecorded(path)] : Array.Empty<string>(), .. copies.Left],
            [.. untold, .. !named && recorded.Untold is { } record ? [record.Why] : Array.Empty<string>(), .. copies.Untold.Select(told => told.Why)]);
    }

    /// <summary>
    /// Whether git still records a worktree at <paramref name="path"/>, looked for among git's records themselves
    /// (<see cref="WorktreeInspector.RecordDirectoryAsync"/>) - or why that cannot be told, as what is left so weighs.
    /// </summary>
    private async Task<(bool Recorded, (string Why, CopyLeft Left)? Untold)> RecordLeftAsync(HarnessContext context, string path)
    {
        try
        {
            return (await Inspector().RecordDirectoryAsync(context.Layout.MainCheckoutRoot, path, CancellationToken.None).ConfigureAwait(false) is not null, null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (false, ($"whether git still records '{path}' as a worktree cannot be told: {ex.Message.TrimEnd('.')}", CopyLeft.Refused(ex.ExitCode)));
        }
    }

    /// <summary>
    /// The copies hosts keep of an agent's tree at <paramref name="path"/>, its address <paramref name="address"/>, that its
    /// removal deals with, read by the removal's own reading of whose a copy kept under its name is
    /// (<see cref="TreeKeys.Spared"/>) - its own tree's, or another's seen to be gone; another tree's that is there is left for
    /// it, and is none of this one's. What cannot be told - the record of host copies, a copy whose tree cannot be looked at or
    /// whose way the system fails to walk, each other copy told all the same - is said apart (<c>Untold</c>), each as the
    /// removal leaves it (<see cref="CopyLeft"/>), which one rule ranks (<see cref="CopyLeft.EndOf"/>). All of the tree that its removal meets once
    /// its checks have passed (<see cref="IWorktreeService.MeasureDeletionAsync"/>), and so all the dry run of deleting an agent
    /// that only reads asks of it beside them, its tree there or gone.
    /// </summary>
    private (List<string> Left, List<(string Why, CopyLeft Left)> Untold) HostCopiesLeft(HarnessContext context, string path, WorktreeAddress address)
    {
        try
        {
            var copies = _copies.RemovalCopiesOf(context.Layout, address.CopyName, path, new RemovalRecords());

            return (
                copies.Removed.Count > 0
                    ? [$"the record of host copies still holds {ReportText.Counted(copies.Removed.Count, "copy")} of it: {string.Join(", ", copies.Removed.Select(copy => $"{copy.Host}: {copy.Path}"))}"]
                    : [],
                [.. copies.Untold.Select(copy => (CannotBeTold(copy.Entry, copy.Why), copy.Failure is { } failed ? CopyLeft.Refused(KnownCauses.UnplacedCode(failed)) : CopyLeft.Untold))]);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return ([], [(TreeHeld.HostCopiesUntold(ex.Message), CopyLeft.Refused(ex.ExitCode))]);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ([], [(TreeHeld.HostCopiesUntold(ex.Message), CopyLeft.Refused(KnownCauses.UnplacedCode(ex)))]);
        }

        static string CannotBeTold(HostCopyEntry entry, string why)
            => $"whether the worktree at '{entry.Tree}', whose copy {entry.Host}: {entry.Path} is kept under its name, is gone cannot be told: {why.TrimEnd('.')}";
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
                discarded = await FoldOf(record).DiscardedAsync(path, seed, Floor(context), cancellationToken).ConfigureAwait(false);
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
        catch (Exception ex) when (TreeUnread(ex))
        {
            return new ClosingMeasure(fold, discarded, none, CommandOutcome.Failed(
                KnownCauses.UnplacedCode(ex),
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
        var policy = TwoChangePolicy.Of(context, allowances.Merge) with { ByRun = byRun };
        FoldPlan plan;

        try
        {
            // What a search of the main tree's history finds for a seed with no kept copy is kept by a fold that goes on to
            // write - a deletion's among them, which may stop after its fold with the agent live - and never by a dry run,
            // which writes nothing.
            plan = await FoldOf(record).MeasureAsync(
                main,
                path,
                record.Base!,
                seed,
                allowances.Settled,
                policy,
                ownOnly ? null : Changes(context, layout, record, keeping: mode != AnchorBatchMode.Plan),
                Floor(context),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (TreeUnread(ex))
        {
            return new Measured(null, null, [], new AgentRowsPlan(new AnchorBatch([], []), []), CommandOutcome.Failed(
                KnownCauses.UnplacedCode(ex),
                $"{Agent(record)} was not {verb}: what it changed cannot be read - {ReportText.Sentence(ex.Message)} {nothing}"));
        }

        // A registry the agent changed as a file would be written over by the fold and then changed again by its rows, which
        // were weighed against the registry before the fold wrote it: an agent's rows go in through its rows directory only.
        // The policy never takes a merge of one, and a merged one would be refused here all the same.
        var filedAsFiles = plan.Written.Concat(plan.Deleted).Concat(plan.Merged.Select(merge => merge.Path)).Where(policy.AnchorRegistries.Contains).Order(StringComparer.Ordinal)
            .Select(changed => $"'{changed}' is an anchor registry, which a fold changes only through the rows the agent files in "
                + $"'{layout.AgentPlaceAt(_fileSystem, record.Name).RowsDirectory}', never as a file: file its rows there instead, or reconcile the file by hand")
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
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            var why = $"its rows, or the registries they go in, cannot be read - {ex.Message.TrimEnd('.')}";

            return new Measured(plan, null, [], new AgentRowsPlan(new AnchorBatch([], []), []) { Untold = why }, CommandOutcome.Failed(
                KnownCauses.UnplacedCode(ex),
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
            // A step of a run keeps the summary alone, and what stands here is for a person to settle: it names the paths.
            what.Add($"{plan.Refusals.Count} of its paths cannot be folded"
                + (byRun && plan.Withheld.Count > 0
                    ? $", {Names.All([.. plan.Withheld.Select(path => $"'{path}'")])} over an uncommitted change in the main tree where git was told not to look, which only a person hands an agent: "
                        + $"fold it by hand with {FoldAllowances.SettledOption}, or {FoldAllowances.MergeOption} where a merge is clean"
                    : string.Empty));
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
            $"{Agent(record)} was not {verb}: {ReportText.Clauses(what, "and")}. {nothing}",
            [.. OrchestrationReports.RefusalLines(plan, rowsPlan, layout.AgentPlaceAt(_fileSystem, record.Name).RowsDirectory, merging)]));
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
        var directory = layout.AgentPlaceAt(_fileSystem, record.Name).RowsDirectory;
        var (declared, problems) = AgentRows.Read(_fileSystem, directory);

        if (problems.Count > 0)
        {
            return (new AgentRowsPlan(new AnchorBatch([], problems), []) { Untold = ReportText.Apart(problems) }, new AnchorBatchRequest([]), declared);
        }

        var applied = (_store.ReadAppliedRows(layout, record.Name)?.Rows ?? []).ToDictionary(row => row.Id, AnchorIdMatch.Comparer);
        var filed = declared.Select(row => row.Id).ToHashSet(AnchorIdMatch.Comparer);

        // What the agent said of issues through its tools is made into rows inside the registries' own lock, onto what they hold
        // then: only what no fold of it took in yet. One id both filed as a row and said of an issue is no one thing to weigh.
        var issues = _store.ReadAgentIssues(layout, record.Name);
        List<AnchorComposedRow> composed = [.. (issues?.Untaken() ?? []).Select(said => ComposedIssue.RowOf(said.Key, [.. said.Select(entry => entry.Said)], context.Config.Anchors))];
        var twice = composed.Where(row => filed.Contains(row.Id)).Select(row => $"'{row.Id}' is filed in '{directory}' and changed with the agent's issue tools: take one of the two away").ToList();
        composed.RemoveAll(row => filed.Contains(row.Id));
        filed.UnionWith(composed.Select(row => row.Id));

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
            Composed = composed,
            AcceptLost = [.. lost.Where(cell => filed.Contains(cell.Id))],
            AcceptOver = [.. over.Where(cell => filed.Contains(cell.Id))],
            Earlier = declared
                .Select(row => (row.Id, Earlier: applied.GetValueOrDefault(row.Id)))
                .Where(row => row.Earlier is not null)
                .ToDictionary(row => row.Id, row => row.Earlier!, AnchorIdMatch.Comparer),
            Roots = roots,
        };

        var batch = await _anchors.ApplyAsync(main, request, mode, cancellationToken).ConfigureAwait(false);
        var ofIssues = composed.Select(row => row.Id).ToHashSet(AnchorIdMatch.Comparer);
        var untouched = batch.Rows.Where(outcome => outcome.Action == AnchorRowAction.Untouched && !ofIssues.Contains(outcome.Id)).Select(outcome => outcome.Id).ToList();

        // Where the configuration says a lane folded by hand closes its classes by record, every row it declares whose
        // status moves to closed is judged before the fold is weighed - an issue its agent closed through the tools brings its
        // own proof, what was done and what shows it, and is held to none: its closure.json read against the record's own schema and its
        // classes closed by the same rules the run's class-closure check reads - searched by data and measurements read
        // as given, their command lines, for no stored stream holds a manual lane's calls. A run's own fold is no lane
        // folded by hand: its builder answers its record in its answer, which the run's class-closure check judged.
        var closure = byRun || context.Config.Anchors.Closure == Configuration.AnchorSettings.DefaultClosure
            ? (Problems: new List<(string Problem, bool Judged)>(), Judged: 0)
            : await ClosureProblemsAsync(context, worktree, declared, batch, cancellationToken).ConfigureAwait(false);

        return (
            new AgentRowsPlan(
                batch with { Problems = [.. unfiled, .. twice, .. batch.Problems, .. closure.Problems.Select(problem => problem.Problem)] },
                untouched)
            {
                Closure = [.. closure.Problems.Select(problem => problem.Problem)],
                ClosureJudged = closure.Judged,
                Issues = ofIssues,
                IssuesSaid = issues?.Said.Count ?? 0,
                Registries = [.. batch.Registries.Select(change => new AgentOwnRegistry(
                    PathPatterns.Normalize(change.Registry.RelativePath),
                    new FileIdentity(change.Before, _fold.IsExecutable(change.Registry.FullPath)),
                    change.After))],

                // A row refused is in no outcome, and what it would change in no registry's text.
                Untold = batch.Rows.Count < declared.Count + composed.Count ? ReportText.Apart(batch.Problems) : null,
            },
            request,
            declared);
    }

    /// <summary>
    /// Why the closing records of rows that close refuse the fold, and how many were judged: a row whose status moves to
    /// closed holds none, or the record it holds does not close its classes - read against the schema the run's own
    /// implement answer is held to, and judged by <see cref="ClassClosureRules"/> as a manual lane is judged, its searches
    /// and measurements read as given, its arms against the registry the lane's worktree holds, where an arm its work adds
    /// stands before the fold merges it in. Every problem met is in the list, a count of a class that does not read among
    /// them (<see cref="ClassClosureRecord.Read"/>) - said once where the schema already said it - so the fold refuses with
    /// the whole list, never with the first.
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

            IReadOnlyList<Schemas.JsonSchemaProblem> said = ClassClosureRules.RecordSchema() is { } schema ? Schemas.JsonSchemaSubset.PlacedProblems(schema, read) : [];

            foreach (var problem in said)
            {
                problems.Add(($"'{row.Id}': {problem.Text}", true));
            }

            if (!armsRead)
            {
                arms = await _listings.DeclaredArmsAsync(await _contextLoader.LoadAsync(worktree, cancellationToken).ConfigureAwait(false), FoldCommand, cancellationToken).ConfigureAwait(false);
                armsRead = true;
            }

            // A count that does not read is one more problem of the list, never a refusal in its place: the fold says every
            // problem it meets. Where the schema already said one of the same count - which it holds by the rule the count's
            // bound reads it by: one below none, past what a count holds, a text, a fraction, null - it is said once, as the
            // schema said it; one the schema did not say is said by the bound. The same count is the same place in the
            // record, never words alike (ClosureCountUnread.Unsaid, linear in the problems and the counts).
            // A class whose count does not read is no record, so it is never judged as if it counted none; and a record whose
            // every class is so is not said to name none.
            var counts = new ClosureCounts($"The {AgentRows.ClosureCell} of '{row.Id}'", "the fold");
            List<ClassClosureRecord> entries = [];
            List<ClosureCountUnread> unread = [];
            var index = 0;

            foreach (var entry in read as System.Text.Json.Nodes.JsonArray ?? [])
            {
                var (reading, uncounted) = ClassClosureRecord.Read(entry, JsonPlace.Root.Item(index++), counts);

                if (uncounted is { } count)
                {
                    unread.Add(count);
                }
                else if (reading is { } closing)
                {
                    entries.Add(closing);
                }
            }

            foreach (var count in ClosureCountUnread.Unsaid(said, unread))
            {
                problems.Add((count.Refusal, true));
            }

            if (entries.Count > 0 || unread.Count == 0)
            {
                var verdict = ClassClosureRules.Judge([], entries, ClassClosureProof.Manual(arms, _platform.PathComparison));

                foreach (var problem in verdict.Problems)
                {
                    problems.Add(($"'{row.Id}': {problem}", true));
                }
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
            .Select(registry => PathPatterns.Normalize(registry.RelativePath))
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
            return (WorktreeStamp.Of(_fileSystem, target.Standing.AdministrativeDirectory!)
                ?? throw new IOException($"git names no '{WorktreeStamp.FileName}' in its git directory"), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, CommandOutcome.Failed(
                KnownCauses.UnplacedCode(ex),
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
    private async Task<Written> WriteRecordedAsync(HarnessContext context, OrchestratorLayout layout, AgentRecord record, AgentPlace place, string path, SeedRecord seed, Measured measured, MachineWideHold tree, Flow.FoldIntent? intent, HoldersMet met)
    {
        if (intent is null)
        {
            TakenByHand(layout, record.Name, measured.Plan!.Own.Select(own => own.Path).Concat(RegistriesOf(measured.Rows.Batch.Rows)), met);
            return await WriteAsync(context, layout, record, place, path, seed, measured, tree, writes: null).ConfigureAwait(false);
        }

        var main = context.Layout.MainCheckoutRoot;
        Written written;

        intent.Writing(tree);

        try
        {
            using var writes = intent.Writes();
            written = await WriteAsync(context, layout, record, place, path, seed, measured, tree, writes).ConfigureAwait(false);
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
    /// what was told is never recorded of another change. Its last refusal passed, what the orchestrator's steps left running
    /// is swept right before the first write (<see cref="Swept"/>): the refresh's or the move's.
    /// </summary>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="record">The agent.</param>
    /// <param name="worktree">Its worktree.</param>
    /// <param name="planned">What the verb measured under its hold.</param>
    /// <param name="told">What the step told; null where a person ran it.</param>
    /// <param name="done">What was not done, where it does not go on.</param>
    /// <param name="command">The command taking it in, which the sweep's lines name.</param>
    /// <param name="met">Told the ledger, and why it does not go on.</param>
    /// <param name="cancellationToken">Stops the reading of what the worktree holds, before anything is recorded.</param>
    private async Task<CommandOutcome?> TakingInAsync(
        OrchestratorLayout layout,
        AgentRecord record,
        string worktree,
        AgentPlanned planned,
        AgentOwnTold? told,
        string done,
        string command,
        HoldersMet met,
        CancellationToken cancellationToken)
    {
        if (told is null)
        {
            Swept(layout, command);
            TakenByHand(layout, record.Name, planned.TakenIn, met);
            met.Writes = true;
            return null;
        }

        // A path that is not read was told from no file, so there is none to hold it to.
        var read = (told.Own ?? []).Where(path => !path.Unread).ToList();
        IReadOnlyDictionary<string, FileIdentity?> holding;

        try
        {
            holding = await FoldOf(record).HoldingAsync(worktree, read.Select(path => path.Path), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return CommandOutcome.Failed(KnownCauses.UnplacedCode(ex), $"{Agent(record)} was not {done}: what it holds cannot be read - {ReportText.Sentence(ex.Message)} Nothing was written.");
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

        Swept(layout, command);
        Taking(layout, told.Instance, record.Name, told.Own?.Select(path => path.Path) ?? told.TakenIn, told.Changes is { } changes ? (changes, told.Ids) : null, met);
        met.Writes = true;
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
    private void Taking(OrchestratorLayout layout, string? instance, string agent, IEnumerable<string> paths, (Flow.FlowOwnChanges Changes, Flow.FlowInstanceTree Ids)? told, HoldersMet met)
    {
        if (paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } taken && _fileSystem.IsFileOrUnlooked(layout.FlowFile))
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
        AgentPlace place,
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
        var applied = await FoldOf(record).ApplyAsync(main, path, plan, writes is null ? null : writes.Wrote, writes is null ? null : writes.Coming).ConfigureAwait(false);
        var progress = $"after writing {applied.Written.Count} of {ReportText.Counted(plan.Written.Count, "path")}"
            + (plan.Merged.Count == 0 ? string.Empty : $", merging {applied.Merged.Count} of {plan.Merged.Count}")
            + $" and removing {applied.Deleted.Count} of {plan.Deleted.Count}"
            + (plan.Handed.Count == 0 ? string.Empty : $", then handing the agent {applied.Handed.Count} of {plan.Handed.Count} settled by hand");
        SeedRecord folded;
        IReadOnlyList<string> notes;

        try
        {
            var ledger = Ledger(layout, record.Name, seed);
            await FoldOf(record).FoldedAsync(ledger, plan, applied, main, path).ConfigureAwait(false);
            writes?.Sharing();
            (folded, notes) = WriteSeed(layout, record.Name, ledger);
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

            return new Written(
                partWay.Outcome(
                    $"Folding {Lower(Agent(record))} wrote into the main tree {progress}, and its seed could not record what it wrote: "
                    + $"{ReportText.Sentence(partWay.Why)} Its rows were not applied; run it again once that is dealt with - a fold run again finds what it "
                    + "wrote already in, records it, and measures the rest afresh.",
                    Records(place)),
                measured.Rows,
                seed,
                [],
                applied,
                RowsApplied: false);
        }

        // What is said of the kept copies stands beside the records on every way out from here, named as they stand once
        // the seed is written: a fold may have kept the agent's first copies.
        IReadOnlyList<string> records = [.. notes, .. Records(place)];

        // A place the walk could not see past stops it as a file failure does, after what it wrote is recorded: it ends 13
        // naming the place, beside what is in, never as a fold that did nothing.
        if (applied.Stopped is { } stop)
        {
            var partWay = KnownCauses.PartWay(stop, HarnessExit.Incomplete);

            return new Written(
                partWay.Outcome(
                    $"Folding {Lower(Agent(record))} stopped part way, {progress}: {ReportText.Sentence(partWay.Why)} What it wrote is in the main tree and recorded "
                    + "as shared, and its rows were not applied; run it again once that is dealt with - a fold run again measures the rest afresh.",
                    records),
                measured.Rows,
                folded,
                notes,
                applied,
                RowsApplied: false);
        }

        if (measured.Request is not { } request || (request.Rows.Count == 0 && request.Composed.Count == 0))
        {
            return new Written(null, measured.Rows, folded, notes, applied, RowsApplied: true);
        }

        AnchorBatch batch;
        KnownCauses.PartWayOf? rowsStopped = null;

        try
        {
            batch = await _anchors.ApplyAsync(main, writes is null ? request : request with { Writing = writes.Coming }, AnchorBatchMode.Apply, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            rowsStopped = KnownCauses.PartWay(ex, HarnessExit.Incomplete);
            batch = new AnchorBatch(measured.Rows.Batch.Rows, []) { Failure = rowsStopped.Why.TrimEnd('.') };
        }

        var rows = measured.Rows with { Batch = batch };

        if (!batch.Succeeded)
        {
            var failed = $"{Agent(record)} is folded into the main tree, and applying its rows failed{(batch.Failure is { } failure ? $": {failure}" : string.Empty)}. Its "
                + "worktree is kept. Correct the cause and run again: the fold finds its own writes recorded as shared, and a row already as declared "
                + "is not written again.";
            List<string> failedLines = [.. OrchestrationReports.RowLines(batch), .. records];

            return new Written(
                rowsStopped?.Outcome(failed, failedLines) ?? CommandOutcome.Failed(HarnessExit.Incomplete, failed, failedLines),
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

            if (request.Composed.Count > 0)
            {
                _store.TakeIssues(layout, record.Name, measured.Rows.IssuesSaid);
            }

            _store.WriteAppliedRows(layout, record.Name, new AppliedRowsRecord { Rows = [.. kept.Values.OrderBy(row => row.Id, StringComparer.Ordinal)] });
        }
        catch (Exception ex) when (Unfinished(ex))
        {
            var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

            return new Written(
                partWay.Outcome(
                    $"{Agent(record)} is folded into the main tree and its rows are in the registries, and the record of the rows it applied could not be "
                    + $"written: {ReportText.Sentence(partWay.Why)} Run it again once that is dealt with: a row already as declared is recorded, not written again.",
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
                    + $"{OrchestrationReports.Line(SeedCommand, record.Orchestrator, record.Name)} hands it the rest"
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
    /// The orchestrator named, in the main checkout's context - every command on an orchestrator's agents starts here;
    /// refused where it has no record, or reads as gone (<see cref="OrchestrationStore.Gone"/>: its deletion has begun),
    /// nothing swept or written. What its steps left running is swept by the command itself, once every refusal it gives
    /// has passed (<see cref="Swept"/>).
    /// </summary>
    /// <param name="startDirectory">Where the command was typed.</param>
    /// <param name="orchestrator">The orchestrator's name.</param>
    /// <param name="cancellationToken">Stops the search for the repository.</param>
    private async Task<(HarnessContext Context, OrchestratorLayout Layout, OrchestratorRecord Record)> OrchestratorAsync(
        string startDirectory,
        string orchestrator,
        CancellationToken cancellationToken)
    {
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);

        // As the orchestrator whose record was read: what the command writes of it later is never written to another made
        // since by its name (OrchestrationStore.IntoStanding).
        var named = OrchestratorLayout.Of(context.Layout, orchestrator);

        if (_store.ReadStanding(named) is not { } read)
        {
            throw new HarnessException(HarnessExit.Refused, OrchestrationReports.NoOrchestrator(orchestrator));
        }

        // One whose deletion has begun reads as gone, by the one owner of it (OrchestrationStore.Gone): no agent command reads
        // it as standing or writes into it, nothing swept or written.
        if (_store.GoneAsRead(named, read.Record) is { } gone)
        {
            throw new HarnessException(HarnessExit.Refused, gone);
        }

        return (context, read.Layout, read.Record);
    }

    /// <summary>
    /// Ends what the orchestrator's steps left running once their starter has gone, and removes its records
    /// (<see cref="ChildSessions"/>): the one sweep of every agent command, made by the command's one entry order - once
    /// every refusal it gives has passed, right before its first write - so a refused one ends nothing and removes no record,
    /// as its "Nothing was changed." says. A command that writes nothing - a dry run, or one that finds nothing to do -
    /// sweeps nothing. What it ended, every document the command answers with says, whatever it goes on to meet
    /// (<see cref="EndedChildSessions"/>).
    /// </summary>
    /// <param name="layout">The orchestrator.</param>
    /// <param name="command">The command, which the sweep's lines name.</param>
    private void Swept(OrchestratorLayout layout, string command) => _ = _sessions.SweepAsync(layout, command).GetAwaiter().GetResult();

    /// <summary>
    /// The agent named, of the orchestrator named, with its record and its place: every command on an existing agent starts
    /// here. The place is asked once, before anything is written, and every line an answer names a record of the agent by is
    /// made from it (<see cref="Records"/>, <see cref="SeedRecords"/>), so a link put there meanwhile never turns the answer of
    /// what was written into the refusal of a line of it; each read and write of the store keeps its own ask.
    /// </summary>
    private async Task<AgentAt> FindAsync(string startDirectory, string orchestrator, string agent, CancellationToken cancellationToken)
    {
        var (context, layout, _) = await OrchestratorAsync(startDirectory, orchestrator, cancellationToken).ConfigureAwait(false);

        return Found(context, layout, agent);
    }

    /// <summary>
    /// The agent named, of the orchestrator found, with its record; refused where it has none, with the place of what stands
    /// at its name, which a deletion takes away where it is a folder (<see cref="DeleteUnrecorded"/>).
    /// </summary>
    private AgentAt Found(HarnessContext context, OrchestratorLayout layout, string agent)
        => _store.ReadAgent(layout, agent) is { } record
            ? new AgentAt(null, context, layout, record, layout.AgentPlaceAt(_fileSystem, agent))
            : new AgentAt(CommandOutcome.Refused($"Orchestrator '{layout.Name}' has no agent named '{agent}'."), context, layout, Place: layout.AgentPlaceAt(_fileSystem, agent));

    /// <summary>
    /// The live agent seed-agent or refresh-agent hands what the main tree holds (<see cref="LiveAsync"/>) - or why it does not,
    /// once its orchestrator is found: refused, or what was raised as the verb's own refusal
    /// (<see cref="NotHandedOver"/>), recorded in the agent's log, or the
    /// orchestrator's where the agent's record was not read.
    /// </summary>
    /// <param name="startDirectory">Where the command was typed.</param>
    /// <param name="orchestrator">The orchestrator's name.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="command">The command: seed-agent or refresh-agent.</param>
    /// <param name="recorded">Whether what it refuses is recorded: never a dry run's.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    private async Task<AgentAt> HandedToAsync(string startDirectory, string orchestrator, string agent, string command, bool recorded, CancellationToken cancellationToken)
    {
        var (context, layout, _) = await OrchestratorAsync(startDirectory, orchestrator, cancellationToken).ConfigureAwait(false);
        var subject = orchestrator;
        CommandOutcome refused;

        try
        {
            var found = Found(context, layout, agent);

            if (found.Record is not null)
            {
                subject = agent;
            }

            var at = await LiveAsync(found, cancellationToken).ConfigureAwait(false);

            if (at.Refusal is not { } refusal)
            {
                return at;
            }

            refused = refusal;
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex) && !OrchestratorGoneException.Is(ex))
        {
            refused = NotHandedTo(KnownCauses.PartWay(ex), unread: false, agent, orchestrator, command);
        }

        return new AgentAt(recorded ? _log.Record(layout, subject, command, refused) : refused);
    }

    /// <summary>A live agent whose worktree git records as its own, and whose making finished: what rebasing and folding work on.</summary>
    private async Task<AgentAt> LiveAgentAsync(string startDirectory, string orchestrator, string agent, CancellationToken cancellationToken)
        => await LiveAsync(await FindAsync(startDirectory, orchestrator, agent, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The agent <paramref name="found"/>, live, its worktree git's record of it and its making finished: what seeding,
    /// refreshing, rebasing and folding work on; or why it is not - in the code of what kept git or the disk from telling, where
    /// something did, refused otherwise.
    /// </summary>
    private async Task<AgentAt> LiveAsync(AgentAt found, CancellationToken cancellationToken)
    {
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
                        + $"{OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name)} finishes deleting it."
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
            return new AgentAt(CommandOutcome.Failed(standing.Code, Unusable(record, path, standing)));
        }

        // Seeding is how an agent never seeded is made whole, so only a missing base refuses here.
        if (record.Base is null)
        {
            return new AgentAt(CommandOutcome.Refused($"{Agent(record)} is not whole - making it stopped part way: {MakingUnfinished(record, seed: null)}."));
        }

        if (await UnkeptAsync(context, record, cancellationToken).ConfigureAwait(false) is { } unkept)
        {
            return new AgentAt(unkept);
        }

        return found with { Path = path };
    }

    /// <summary>
    /// Why the commit an agent's repository stands on is not kept alive in the main checkout's store, which the repository
    /// borrows it from, refused, or in git's own code where git could not say; null where it is: a keepalive ref - the base's, or a move's under way - names it there.
    /// </summary>
    /// <remarks>
    /// Kept by nothing, the commit goes with the main checkout's next prune once its branch has moved on, and every question
    /// asked of the agent's repository then answers "bad object" - never another commit's content. One removed by hand, or
    /// by a rewrite of the main checkout's history, is said with the way back while the commit is still there.
    /// </remarks>
    private async Task<CommandOutcome?> UnkeptAsync(HarnessContext context, AgentRecord record, CancellationToken cancellationToken)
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

            return CommandOutcome.Refused($"{Agent(record)}: the main checkout keeps nothing alive at '{reference}' for {OrchestrationReports.Base(record.Base!)}, the commit its "
                + "repository stands on and borrows from the main checkout's store. Nothing was read, written or removed: "
                + (there
                    ? $"'git -C {ReportText.Printable(main)} update-ref {reference} {record.Base}' keeps it again, while it is there"
                    : $"the commit is gone from the main checkout's store, so {OrchestrationReports.Line(WorktreeService.DeleteCommand, name, "--force")} removes its "
                        + $"repository, once what it holds is copied out, and {OrchestrationReports.DeleteAgentLine(record.Orchestrator, record.Name, "--apply --discard-uncommitted")} then drops the agent")
                + ".");
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return CommandOutcome.Failed(
                ex.ExitCode,
                $"{Agent(record)}: whether the main checkout keeps alive the commit its repository stands on, {OrchestrationReports.Base(record.Base!)}, "
                + $"cannot be told: {ReportText.Sentence(ex.Message)} Nothing was read, written or removed.");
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
        _ => $"Whether '{path}', the worktree of {Lower(Agent(record))}, is a worktree of this repository cannot be told: {ReportText.Sentence(standing.Why ?? string.Empty)} Nothing was read, written or removed.",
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

    /// <summary>
    /// The answer a dry run gives, with the consents its request lacks and the reasons it is refused for, typed, who holds the
    /// trees its <c>--apply</c> takes asked and nothing else: all that the --apply of every verb but a deletion takes. A
    /// deletion's takes the copies of its worktree too, so a deletion answered here says they were not asked of
    /// (<see cref="TreeHeld.CopiesUnasked"/>), and every other is <see cref="DryRemovalAsync"/>'s.
    /// </summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="command">The command whose --apply takes the trees.</param>
    /// <param name="planned">What the verb composed: its summary and its lines, or the failure or refusal it met.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="trees">The trees its --apply takes, by their own paths.</param>
    private CommandOutcome Dry(bool json, HarnessLayout layout, string command, CommandOutcome planned, RequestStanding? standing, Typed typed, params string[] trees)
        => Dry(json, layout, command, planned, standing, typed, ApplyMeets.UnderItsHold, trees);

    /// <summary>
    /// The answer a dry run gives, as <see cref="Dry(bool, HarnessLayout, string, CommandOutcome, RequestStanding?, Typed, string[])"/>
    /// gives it, met where its --apply meets it (<see cref="ApplyMeets"/>): what that --apply refuses before its hold keeps its own code.
    /// </summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="command">The command whose --apply takes the trees.</param>
    /// <param name="planned">What the verb composed: its summary and its lines, or the failure or refusal it met.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="meets">Where its --apply meets <paramref name="planned"/>.</param>
    /// <param name="trees">The trees its --apply takes, by their own paths.</param>
    private CommandOutcome Dry(bool json, HarnessLayout layout, string command, CommandOutcome planned, RequestStanding? standing, Typed typed, ApplyMeets meets, params string[] trees)
    {
        ArgumentNullException.ThrowIfNull(planned);

        var holders = _treeHolders.Read(layout, TakesOf(layout, command, RunId.New(), trees), [], KeptCopiesAsked.None) with { CopiesUnasked = command == DeleteCommand };

        // Its --apply takes those trees and asks no copy kept in a worktree, so all this reading meets is met at its hold, and no
        // removal is weighed - a deletion's dry run that weighs its removal answers through DryRemovalAsync, by its own Begins: how
        // far a deletion had gone by its removal is never asked here, whatever is passed for it.
        return Dry(json, planned, standing, typed, holders, begins: true, meets: meets);
    }

    /// <summary>The answer a dry run gives, its holders already read.</summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="planned">What the verb composed.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="holders">Who holds what its --apply takes.</param>
    /// <param name="begins">Whether the --apply of a deletion writes anything of its own before its removal (<see cref="DryRuns.Answer"/>).</param>
    /// <param name="stop">What would stop a deletion's removal beside what is kept in its worktree (<see cref="DryRuns.Answer"/>).</param>
    /// <param name="meets">Where its --apply meets <paramref name="planned"/> (<see cref="DryRuns.Answer"/>).</param>
    private static CommandOutcome Dry(
        bool json,
        CommandOutcome planned,
        RequestStanding? standing,
        Typed typed,
        TreeHeld holders,
        bool begins,
        RemovalStop? stop = null,
        ApplyMeets meets = ApplyMeets.UnderItsHold)
    {
        var answer = DryRuns.Answer(
            planned with { Details = [.. planned.Details ?? [], .. HolderLines(holders)] },
            standing,
            holders,
            begins,
            stop,
            meets);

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
    /// The answer a dry run of a deletion gives, of an agent that works and of one that only reads alike, whatever it composed -
    /// the plan of the deletion, or the refusal or the failure it met first - asked with the
    /// removal's own questions whatever the agent's state: who holds the copies of the worktree is asked in every one of them
    /// that weighs the deletion, never said to be nobody where nobody was asked - a refusal met before the deletion is weighed
    /// answers without it, nobody asked (heldNow null); a closed agent's directory that is no git worktree any more, whose
    /// --apply never reaches its removal (<see cref="FinishAsync"/>), asks the lock for its trees alone
    /// (<see cref="TreeHeld.CopiesUnasked"/>), a run holding one of them named and refusing it, heldNow null only where nobody
    /// holds them. The lock is asked first, for the trees its <c>--apply</c> takes,
    /// spelled as that --apply spells them, and the copies hosts keep: a tree a run holds, a lock file that cannot be read, and
    /// what else that reading met at the hold (<see cref="HeldFailureMet.Hold"/>), end that --apply at its hold, so nothing of the
    /// removal is asked then, the copies kept in the worktree among it - that reading asks the trees and the copies hosts keep
    /// alone; what the removal would meet now is that run's doing as much as anyone's, and is there to be asked once it has
    /// ended. What it met in a lock that --apply takes only at its removal (<see cref="HeldFailureMet.RepositoryAtRemoval"/>) - the
    /// repository's, where it takes no tree there - is that removal's, weighed with all else the removal meets and ended by how far
    /// the deletion had gone by then (<see cref="Begins"/>). Otherwise what would be left of the copies kept in the
    /// worktree itself is asked, each line in its family's own words: one a run or a sweep holds does not refuse the --apply,
    /// which goes as far as the removal and leaves it unfinished - and ends in that removal's own refusal where it has nothing of
    /// its own to write first (<see cref="Begins"/>); what is kept there that the removal cannot take as it stands leaves it
    /// unfinished too, until that is put right; a directory there no sync made goes with the worktree, and is only said. What
    /// else would stop that removal (<see cref="RemovalStopAsync"/>) ends a sound request in the code the --apply's ends in, and is
    /// a line of any other that was weighed whole; one refused or failed as it was weighed stops before that, and is not asked it. A record of host copies that cannot be read - or a copy it records whose tree, or the worktree's own,
    /// the system fails to walk - ends a sound request as its --apply ends before it writes anything (<see cref="HostCopiesOf(Target)"/>),
    /// in the code of what was met and its request as that says (<see cref="DryRuns.StandingOf"/>), with the lines it weighed, and
    /// is a line of any other.
    /// </summary>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="target">The agent whose deletion is asked about.</param>
    /// <param name="planned">What the dry run composed: its summary and its lines.</param>
    /// <param name="standing">How the request stands.</param>
    /// <param name="typed">Each consent the request lacks and each reason it is refused for, by kind, as its measure typed them.</param>
    /// <param name="meets">
    /// Where its --apply meets <paramref name="planned"/>: what that --apply refuses before its hold - an agent that cannot be
    /// folded, which git worktree a closed agent's is not told, or not the one closed, or work done in it since - keeps its own
    /// code (<see cref="ApplyMeets.BeforeItsHold"/>), who holds and a lock file that cannot be read named all the same.
    /// </param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <param name="trees">The trees its --apply takes, by their own paths.</param>
    private async Task<CommandOutcome> DryRemovalAsync(
        bool json,
        Target target,
        CommandOutcome planned,
        RequestStanding? standing,
        Typed typed,
        ApplyMeets meets,
        CancellationToken cancellationToken,
        params string[] trees)
    {
        ArgumentNullException.ThrowIfNull(planned);

        var layout = target.Context.Layout;
        var takes = _runLock.LocalTreesWhole(DeleteCommand, RunId.New(), trees);
        var (atHold, copies, unread, why) = AtHold(target, takes);
        var begins = Begins(target);

        // Only what its --apply meets at its hold ends the dry run there: a run holding a tree, a lock file that does not read, and
        // what else the reading of who holds met at that hold. What it met in a lock that --apply takes only at its removal - the
        // repository's own, where it takes no tree there - is that removal's, weighed with everything else that removal meets.
        if (atHold.HoldsATree || atHold.Unread is not null || atHold.FirstFailed is { AtHold: true })
        {
            return Dry(json, Past(planned, unread), standing, typed, atHold, begins, meets: meets);
        }

        var leftInIt = await _worktrees.CopiesHeldAsync(target.Address.Name, layout, target.Path, cancellationToken: cancellationToken).ConfigureAwait(false);

        // Read again with the copies kept in the worktree, each holder of one named from the same reading as every other's: a run
        // that took a tree meanwhile is named by it, and weighed by the one rule with what was found.
        TreeHeld Held() => _treeHolders.Read(layout, takes, copies, leftInIt) with { HostCopiesUnread = why };

        if (unread is not null)
        {
            // Its --apply reads them once its request stands: what refuses or fails it, and a consent nobody gave, comes before
            // that, and what comes after is a line.
            return standing is RequestStanding.Sound && planned.Succeeded
                ? Dry(json, unread with { Details = planned.Details }, DryRuns.StandingOver(standing, why!), typed with { Reasons = [] }, Held(), begins, meets: meets)
                : Dry(json, Past(planned, unread), standing, typed, Held(), begins, meets: meets);
        }

        // A copy kept in the worktree that the removal cannot take as it stands is what that removal meets first, and is answered
        // by the one rule; beside one a run or a sweep holds, what waiting does not change is asked as the removal asks it.
        RemovalStop? stop = null;

        if (planned.Succeeded && leftInIt.Stop is null && await RemovalStopAsync(target, begins, cancellationToken).ConfigureAwait(false) is { } met)
        {
            stop = met.Stop;
            planned = planned with { Details = [.. planned.Details ?? [], .. met.Lines] };
        }

        return Dry(json, planned, standing, typed, Held(), begins, stop, meets);
    }

    /// <summary>
    /// Who holds what the --apply of <paramref name="target"/>'s deletion takes, as its hold meets them: the lock asked for
    /// <paramref name="takes"/> and for the copies hosts keep of the worktree, nothing of the copies kept in it asked - and
    /// why those hosts' copies cannot be told, where the record of them does not read. The one composition of it, for the
    /// deletion's dry run (<see cref="DryRemovalAsync"/>) and for its --apply's hold over a lock that does not read
    /// (<see cref="HoldAsync(Target, HoldersMet, CancellationToken, string[])"/>), so both say the same of each.
    /// </summary>
    /// <param name="target">The agent being deleted.</param>
    /// <param name="takes">The trees its --apply takes, as the lock is asked for them.</param>
    private (TreeHeld Held, IReadOnlyList<LockRequest> Copies, CommandOutcome? Unread, HarnessException? Why) AtHold(Target target, IReadOnlyList<LockRequest> takes)
    {
        var (copies, unread, why) = HostCopiesOf(target);

        return (_treeHolders.Read(target.Context.Layout, takes, copies, KeptCopiesAsked.None) with { HostCopiesUnread = why }, copies, unread, why);
    }

    /// <summary>
    /// What the dry run of a deletion says where something else ends its --apply before that reads the record of the copies hosts
    /// keep: <paramref name="planned"/> with a line of that record where it cannot be read, as the --apply would stop over it
    /// once what refuses it first is dealt with. The one line of it, whatever comes first - a refusal of its fold, a consent
    /// nobody gave, which git worktree it is not told, a run that holds its trees or a lock that does not read.
    /// </summary>
    /// <param name="planned">What the dry run composed.</param>
    /// <param name="unread">Why that record could not be read (<see cref="HostCopiesOf(Target)"/>); null where it could.</param>
    private static CommandOutcome Past(CommandOutcome planned, CommandOutcome? unread)
        => unread is null
            ? planned
            : planned with { Details = [.. planned.Details ?? [], $"past that, --apply would stop before it writes anything: {unread.Message}"] };

    /// <summary>
    /// The locks the removal of the copies hosts keep of the agent's worktree takes, read from the record of host copies -
    /// by a dry run of the deletion, and by its --apply before it writes anything; or, where that record cannot be read, or
    /// it records a copy under the worktree's name and the system fails to walk the way to that copy's tree or to the
    /// worktree's own, the end both give, in the code of what was met - a record that does not read as one refused
    /// (<see cref="HarnessExit.Refused"/>), one the disk would not give, or a way the system fails to walk, a file failure
    /// the harness met (<see cref="HarnessExit.FileFailed"/>): no removal could tell which copies are the worktree's to
    /// remove, and one that went ahead would leave the agent closed and its removal unfinished. A way that leads nowhere, or
    /// past a place that cannot be seen past, is no such failure: it is keyed as spelt (<see cref="HostCopyRecord.KeyOf"/>),
    /// and the deletion goes on. A worktree with no copy recorded is walked by nothing here.
    /// </summary>
    /// <param name="target">The agent being deleted.</param>
    /// <returns>The locks; or the end both give, and why alone, in the words it was met in.</returns>
    private (IReadOnlyList<LockRequest> Copies, CommandOutcome? Unread, HarnessException? Why) HostCopiesOf(Target target)
        => HostCopiesOf(target.Context, target.Record, target.Path);

    /// <summary>The locks the removal of the copies hosts keep of the tree at <paramref name="path"/> takes, as <see cref="HostCopiesOf(Target)"/> says them.</summary>
    private (IReadOnlyList<LockRequest> Copies, CommandOutcome? Unread, HarnessException? Why) HostCopiesOf(HarnessContext context, AgentRecord record, string path)
    {
        var (copies, unread) = HostCopiesOf(_hostCopies, context, record, path, new RemovalRecords());

        return (copies, unread is null ? null : CommandOutcome.Failed(unread.ExitCode, $"{Agent(record)} was not deleted: {ReportText.Sentence(unread.Message)} Nothing was removed."), unread);
    }

    /// <summary>
    /// The locks the removal of the copies hosts keep of the tree at <paramref name="path"/> takes, or why they cannot be told,
    /// as <see cref="HostCopiesOf(Target)"/> says both: the one reading of them, for every command that deletes an agent's tree -
    /// delete-agent, its dry run, and delete-orchestrator for the tree of each of its agents that only reads.
    /// </summary>
    /// <param name="hostCopies">Tells which copies a tree's removal takes.</param>
    /// <param name="context">The repository.</param>
    /// <param name="record">The agent.</param>
    /// <param name="path">Its tree.</param>
    /// <param name="records">What the deletion has read already, for this tree and every other it deletes: the copies' record is read once for all of them.</param>
    internal static (IReadOnlyList<LockRequest> Copies, HarnessException? Unread) HostCopiesOf(IHostCopyRemover hostCopies, HarnessContext context, AgentRecord record, string path, RemovalRecords records)
    {
        ArgumentNullException.ThrowIfNull(hostCopies);
        ArgumentNullException.ThrowIfNull(record);

        try
        {
            return (hostCopies.RemovalLocks(context, WorktreeAddress.Nested(record.Orchestrator, record.Name).CopyName, path, RunId.New(), records), null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return ([], ex);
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
    /// What fold-agent, refresh-agent, rebase-agent or delete-agent answers once its outcome is in: one document where
    /// <paramref name="json"/> asks and the outcome brings none - an --apply refused at its hold, or by its removal over a copy
    /// a run or a sweep holds with nothing written, sound, nothing in it to correct, the run it met in heldNow - save one refused
    /// for itself before its hold, refused beside that run (<see cref="HoldersMet.Standing"/>), as its dry run answers it; one
    /// whose hold met a lock file that does not read standing as that failure has it, refused for
    /// 13 and none for 16, heldNow null and the lock in heldUnread (<see cref="HoldersMet.Unread"/>, <see cref="DryRuns.StandingOver(RequestStanding?, HarnessException)"/>)
    /// - save a request refused for itself before its hold, a closed agent's directory that is no git worktree any more, which
    /// stays refused (<see cref="HoldersMet.Standing"/>), as every other answer of it does, its dry run's alike -
    /// as a deletion whose removal stopped, whatever stopped it, stands where its lock or its record of host copies does not
    /// read; a deletion whose removal stopped, whatever stopped it, with each holder of a copy of its worktree
    /// in heldNow; any other as it stands, heldNow empty where it asked and nobody held, null where it asked nobody, and null
    /// too where it asked, nobody is named and a part of it could not be told, which heldUnread says
    /// (<see cref="TreeHeld.Whole"/>, <see cref="TreeHeld.Untold"/>) -
    /// and the outcome itself otherwise. Either way the answer carries its facts, composed here: what a dry run already
    /// knew keeps what it knew, and what an --apply wrote rides with it.
    /// </summary>
    /// <param name="answered">The outcome, with its log's line where an --apply wrote one.</param>
    /// <param name="apply">Whether --apply was given.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="met">Who the --apply found holding what it takes, where it asked, and what it folded, where it folded.</param>
    private static CommandOutcome Answered(CommandOutcome answered, bool apply, bool json, HoldersMet met)
    {
        var had = answered.Facts as AgentVerbFacts;
        var standing = had is not null ? had.Standing
            : met.Unread is { } unread ? DryRuns.StandingOver(met.Standing, unread)
            : met.Stop is { } stop ? DryRuns.StandingOver(met.Standing, stop)
            : DryRuns.StandingOver(met.Standing, answered);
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
        var tree = await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false);

        met.Waited = tree.Waited;
        return tree;
    }

    /// <summary>
    /// What the --apply of <paramref name="command"/> takes of <paramref name="trees"/>, asked alike by its hold and by its dry
    /// run: each whole, but the main tree of a refresh, which only reads it - shared, under a variant of that run's own, so the
    /// legs that build and test there go on beside it, as it goes on beside them, and a fold, a sync and whatever else takes the
    /// tree whole waits for it, or has it wait. What writes the tree in place - a side-task, a fold - it meets at the tree's own
    /// lock (<see cref="TreeAsync"/>).
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="command">The command whose --apply takes them.</param>
    /// <param name="runId">The run that takes them.</param>
    /// <param name="trees">The trees, by their own paths.</param>
    private IReadOnlyList<LockRequest> TakesOf(HarnessLayout layout, string command, RunId runId, string[] trees)
        =>
        [
            .. _runLock.LocalTreesWhole(command, runId, trees).Zip(trees, (take, tree) => command == RefreshCommand && tree == layout.MainCheckoutRoot
                ? take with { Scope = LockScope.TreeShared, Variant = $"{RefreshCommand}-{runId}" }
                : take),
        ];

    /// <summary>
    /// Takes each of <paramref name="trees"/> on this machine whole for the --apply of <paramref name="command"/>, as
    /// <see cref="HoldAsync(HarnessLayout, string, HoldersMet?, Func{IReadOnlyList{LockRequest}, TreeHeld}?, CancellationToken, string[])"/>
    /// says, who holds them read where the lock file does not read as every dry run but that of a deletion that weighs its
    /// removal reads it: the trees alone - a closed agent's whose directory is no git worktree any more among them.
    /// </summary>
    private Task<Hold> HoldAsync(HarnessLayout layout, string command, HoldersMet? met, CancellationToken cancellationToken, params string[] trees)
        => HoldAsync(layout, command, met, unread: null, cancellationToken, trees);

    /// <summary>
    /// Takes each of <paramref name="trees"/> on this machine whole for the --apply of <paramref name="target"/>'s deletion,
    /// as <see cref="HoldAsync(HarnessLayout, string, HoldersMet?, Func{IReadOnlyList{LockRequest}, TreeHeld}?, CancellationToken, string[])"/>
    /// says, who holds them read where the lock file does not read as that deletion's dry run reads it (<see cref="AtHold"/>):
    /// the trees and the copies hosts keep, and why those copies cannot be told where the record of them does not read either.
    /// </summary>
    private Task<Hold> HoldAsync(Target target, HoldersMet met, CancellationToken cancellationToken, params string[] trees)
        => HoldAsync(target.Context.Layout, DeleteCommand, met, takes => AtHold(target, takes).Held, cancellationToken, trees);

    /// <summary>
    /// Takes each of <paramref name="trees"/> on this machine whole, as a sync takes a copy: no leg builds in it, and no other
    /// fold, seed or deletion writes it, meanwhile. All of them, or none; the run's id names what it keeps. Where a run is in
    /// the way, <paramref name="met"/> - where given - is told that run, as a dry run at that moment names it, and the refusal
    /// carries the held lock's cause, a wait, only where that run is the one thing in the way - which, as the hold has weighed
    /// nothing else that waiting does not change, is where the request was not refused for itself before the hold
    /// (<see cref="HoldersMet.RefusedForItself"/>), the dry run's rule (<see cref="DryRuns.OnlyTheRun"/>) weighing the rest:
    /// a request refused for itself before the hold is refused in its own words,
    /// the run named on a line of its own and the one sentence that says it also holds what the --apply needs
    /// (<see cref="TreeHolders.AlsoHeld"/>), nothing to wait for, as its dry run answers it. Where the take
    /// raised lock files it could not read and nothing else - told by type (<see cref="RunLock.Unread"/>) - the hold is answered
    /// as the verb's dry run answers a sound request, never raised, since nothing the verb weighs under its hold - a consent it
    /// lacks among them - was weighed: who holds read by the one reader of it (<see cref="TreeHolders.Read"/>) as that dry run
    /// reads it (<paramref name="unread"/>), its failure the one answered, else the take's, where the lock reads again by then -
    /// save that where it reads again and its reading met what else keeps who holds from being told at the hold
    /// (<see cref="TreeHeld.Failed"/>), that is answered as the dry run at that moment answers it, in its own code and words and
    /// the request standing over that end -
    /// in the code that failure carries, a place its way could not be seen past carried on
    /// (<see cref="KnownCauses.PartWay(Exception, int)"/>), <paramref name="met"/> told that reading (<see cref="TreeHeld.Unread"/>,
    /// heldUnread, beside what else it could not tell) and the request standing over the lock's failure as it stood before the
    /// hold (<see cref="HoldersMet.Unread"/>, <see cref="HoldersMet.Standing"/>, <see cref="DryRuns.StandingOver(RequestStanding?, HarnessException)"/>):
    /// a sound one as that failure has it, one refused for itself before the hold refused - and either way one refused for itself
    /// says so after what the hold met, in that refusal's own words (<see cref="HoldersMet.RefusedForItself"/>), as its dry run
    /// keeps that refusal in its summary. Anything else the take met - a lock file that could
    /// not be written, a claim on it that could not be made or was left, beside a read that failed or alone - is raised in its
    /// own words, as it came.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="command">The command whose --apply takes the trees.</param>
    /// <param name="met">What the answer's document is composed from; null where the verb answers with none.</param>
    /// <param name="unread">
    /// Who holds what the --apply takes, read as its dry run reads them at its hold (<see cref="AtHold"/> for a deletion); null
    /// for the trees alone.
    /// </param>
    /// <param name="cancellationToken">Stops the taking.</param>
    /// <param name="trees">The trees, by their own paths.</param>
    private async Task<Hold> HoldAsync(HarnessLayout layout, string command, HoldersMet? met, Func<IReadOnlyList<LockRequest>, TreeHeld>? unread, CancellationToken cancellationToken, string[] trees)
    {
        var runId = RunId.New();
        var requests = TakesOf(layout, command, runId, trees);
        LockAttempts asked;

        try
        {
            asked = await _runLock.TryAcquireEachAsync(layout, requests, LockForcing.Unoffered, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && RunLock.Unread(ex))
        {
            // Nothing taken, and nothing raised but lock files that could not be read: who holds is read by the one reading of
            // it, as the dry run at that moment reads it, its failure the one answered - or the take's, where the lock reads
            // again by then. A take that met anything else - a lock file that could not be written, a claim that could not be
            // made or was left, beside a read that failed or alone - passes this catch, raised as it came in its own words.
            var read = unread?.Invoke(requests) ?? _treeHolders.Read(layout, requests, [], KeptCopiesAsked.None);

            // A request refused for itself before the hold meets that refusal still, whatever the hold met: said as what it is,
            // never as a request the lock alone holds off, as its dry run keeps that refusal in its summary.
            var own = met?.RefusedForItself is { } refusal ? $"the request is refused for itself all the same: {refusal}" : null;

            // The lock reads again by then, and its reading met what else keeps who holds from being told at the hold - a tree
            // an entry names whose way cannot be walked, above all: answered as the dry run at that moment answers it
            // (DryRuns.Answer), in that failure's own code and words, a place carried on, the request standing over that end -
            // never the take's failure, gone by then, with a wait for the lock to read.
            if (read is { Unread: null, FirstFailed: { AtHold: true } failed })
            {
                if (met is not null)
                {
                    met.Held = read;
                }

                return new Hold(
                    [],
                    KnownCauses.PartWay(failed.Failure).Outcome($"{ReportText.Sentence(failed.Words)} Nothing was changed{(own is null ? "." : $"; {own}")}"),
                    runId);
            }

            var locked = read.Unread ?? ex;

            if (met is not null)
            {
                met.Held = read with { Unread = locked };
                met.Unread = locked;
            }

            // Run again once the lock file can be read - save a request refused for itself, which meets that refusal still.
            var after = own ?? "run it again once the lock file can be read.";

            return new Hold(
                [],
                KnownCauses.PartWay(locked, locked.ExitCode).Outcome($"{ReportText.Sentence(locked.Message)} Nothing was changed; {after}"),
                runId);
        }

        var (attempts, left) = asked;
        IReadOnlyList<RunLockHandle> handles = [.. attempts.Select(attempt => attempt.Handle).OfType<RunLockHandle>()];

        if (handles.Count < requests.Count)
        {
            var (request, attempt) = requests.Zip(attempts).First(asked => asked.Second.Holder is not null);
            var refused = _treeHolders.Refused(layout, request, attempt);

            if (met is not null)
            {
                met.Held = refused.Held;
            }

            // A run in the way is waited out, not put right: the caller that can try again knows to - but only where it is the
            // one thing in the way. At its hold the --apply has weighed nothing else that waiting does not change, so what it
            // knows of that is whether its request was refused for itself before the hold (HoldersMet.RefusedForItself) - the
            // dry run's rule (DryRuns.OnlyTheRun) weighs the rest, which the dry run reads. A request refused for itself meets
            // that again once the run has ended: its own words, the run beside them, nothing to wait for.
            var answer = met?.RefusedForItself is not { } own
                ? CommandOutcome.Refused($"{refused.Said} Nothing was changed; run it again once that is done.") with { Cause = OutcomeCause.LockHeld }
                : CommandOutcome.Refused(TreeHolders.AndHeld(own), HolderLines(refused.Held));

            // Those it did take given back once the refusal is made, so a claim that leaves is said after it, never in its place.
            var said = await RunLockHandle.WhileHeldAsync(handles, () => Task.FromResult(answer)).ConfigureAwait(false);

            // So is one the take itself left, what it took given back with it.
            return new Hold([], left is null ? said : KnownCauses.MetOnTheWayOut(said, left), runId);
        }

        // Asked of every tree it takes, and nobody holds one. A deletion takes the copies of its worktree too, which only its
        // removal asks of: until then who holds one is not told, and is never said to be nobody.
        if (met is not null && command != DeleteCommand)
        {
            met.Held = TreeHeld.Nobody;
        }

        if (met is not null)
        {
            met.Run = runId;
        }

        return new Hold(handles, null, runId);
    }

    /// <summary>
    /// Copies the agent's Claude transcripts into its orchestrator's logs directory: the lines that say what was kept and
    /// where, why a transcript found could not be kept, and whether any was. None found, or a directory that could not be
    /// looked in, is said and stops nothing.
    /// </summary>
    private async Task<(IReadOnlyList<string> Lines, HarnessException? Failed, bool Kept)> TranscriptsAsync(OrchestratorLayout layout, AgentRecord record)
    {
        if (record.Session is null)
        {
            return ([TranscriptsPlan(record)], null, false);
        }

        var kept = await _transcripts.CopyAsync(record.Session, layout.TranscriptsDirectory(record.Name), CancellationToken.None).ConfigureAwait(false);
        var lines = new List<string>
        {
            kept.Kept.Count == 0 && kept.Failed is null
                ? $"no transcript of session {record.Session} was found under '{kept.Searched}'"
                : $"kept {ReportText.Counted(kept.Kept.Count, "transcript file")} of session {record.Session} in '{layout.TranscriptsDirectory(record.Name)}', each read back",
        };

        lines.AddRange(kept.Unread.Select(unread => $"a directory transcripts may be in could not be looked in: {unread}"));

        return (lines, kept.Failed, kept.Kept.Count > 0);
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
    /// What a hand-over leaves out, said: an untracked directory git will not look into, a symbolic link the main tree
    /// committed, and a change in a file git was told not to look at, are never handed to an agent.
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
            .. handable.Marked.Count == 0
                ? Array.Empty<string>()
                : [$"not handed: {Names.All(handable.Marked)} - changed in the main tree where git was told not to look (assume-unchanged or skip-worktree), which is "
                    + "taken for a person's own change; the agent keeps its copy, and rebase-agent brings in what the main tree committed"],
            .. OnMounts(handable) ?? [],
        ];

    /// <summary>What is said of each volume mounted in the main tree that a path asked for by name lies on, as nothing on it is handed; null where none does.</summary>
    private static IReadOnlyList<string>? OnMounts(Handable handable)
        => handable.OnMounts.Count == 0
            ? null
            : [$"not handed: what lies in {Names.All(handable.OnMounts)} - a volume mounted in the main tree, passed over as a link is, never handed to an agent"];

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

    /// <summary>
    /// Where the records of the agent at <paramref name="place"/> are, as every exit after one is written names them: each
    /// that is there. Of the place the command took before it wrote anything, never asked again.
    /// </summary>
    private string[] Records(AgentPlace place)
        =>
        [
            $"record {place.RecordFile}",
            .. SeedRecords(place),
            .. _fileSystem.IsFileOrUnlooked(place.AppliedRowsFile) ? [$"applied rows {place.AppliedRowsFile}"] : Array.Empty<string>(),
        ];

    /// <summary>
    /// Where the seed of the agent at <paramref name="place"/> and the bytes kept beside it are, as every exit of a command
    /// that writes them names them: each that is there.
    /// </summary>
    private string[] SeedRecords(AgentPlace place)
        => [
            .. _fileSystem.IsFileOrUnlooked(place.SeedFile) ? [$"seed {place.SeedFile}"] : Array.Empty<string>(),
            .. _fileSystem.IsDirectoryOrUnlooked(place.SharedDirectory) ? [$"shared {place.SharedDirectory}"] : Array.Empty<string>(),
        ];

    /// <summary>
    /// This process's working directory where it stands in <paramref name="path"/>, as either leads, or as spelt where their
    /// links lead round to themselves; <see langword="null"/> where it does not, or where it cannot be read - a directory since
    /// removed is in no worktree that is there (<see cref="CurrentDirectory.OrNone"/>). Never told as spelt past a place the walk
    /// could not see past - a link that could not be read or followed among them
    /// (<see cref="UntoldPathException"/>): that is raised, and the deletion refused naming the place before anything is
    /// written or removed.
    /// </summary>
    private string? StandsIn(string path)
    {
        if (CurrentDirectory.OrNone(() => _processContext.CurrentDirectory) is not { } here)
        {
            return null;
        }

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
    private SharedCopies Copies(OrchestratorLayout layout, string agent) => Copies(layout.AgentPlaceAt(_fileSystem, agent));

    /// <summary>The same of an agent whose place was taken already, asked again at each write and removal of them (<see cref="SharedCopies"/>).</summary>
    private SharedCopies Copies(AgentPlace place) => new(_fileSystem, _permissions, place);

    /// <summary>What measures a three-way merge of a path both trees changed, for one agent and one command.</summary>
    /// <param name="context">The repository, whose main checkout's history is read where no copy of shared bytes was kept.</param>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="record">The agent, whose kept copies are what both trees held at a shared path, and whose submodules it may change are asked in their own repository.</param>
    /// <param name="keeping">Whether bytes found in that history are kept: true of a command that goes on to write.</param>
    private TwoChanges Changes(HarnessContext context, OrchestratorLayout layout, AgentRecord record, bool keeping)
        => new(_gitClient, _fileSystem, _sync, Copies(layout, record.Name), context.Layout.MainCheckoutRoot, keeping, CharsetsOf(context, layout), record.Mends);

    /// <summary>What says the character set of each file of the main checkout, by its path, where its bytes do not (<see cref="Codebase.ICodebaseGraphService.CharsetsOf"/>).</summary>
    private Func<string, Func<CharacterSet?>?> CharsetsOf(HarnessContext context, OrchestratorLayout layout)
    {
        var request = new Codebase.CodebaseGraphSync(context.Layout, layout, Codebase.CodebaseGraphShape.Default, context.Config.Worktrees.Root, Rebuild: false, "a merge of two changes");
        return graph.CharsetsOf(request);
    }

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
    /// escape, saying what was written and how to finish or undo it: the file system's, git's and the tool's own refusals, a
    /// record that does not read, a configuration that no longer loads - a fold can bring a change of it into the main tree
    /// - and a place the harness cannot look into, which its answer ends 13 naming, beside the same lines, and carries on
    /// (<see cref="KnownCauses.PartWay(Exception, int)"/>, which every catch asking this ends by, its answer made by
    /// <see cref="KnownCauses.PartWayOf.Outcome"/>).
    /// </summary>
    internal static bool Unfinished(Exception exception)
        => KnownCauses.FileFailureOrUntoldPlace(exception) || KnownCauses.Answerable(exception) || exception is JsonException or ConfigException;

    /// <summary>
    /// Whether <paramref name="exception"/> is what a read of an agent's worktree, or of the main tree beside it, could not
    /// get past: a file failure, or a directory of the worktree the walk for the copies hosts keep in it could not look in,
    /// or, in the agent's worktree, a volume mounted on one, which may hold such a copy (<see cref="AgentFold.AgentChangedAsync"/>,
    /// <see cref="HarnessException.OneDirectorys"/>) - each said by the command reading as its own, in its code, naming the
    /// directory and what was left as it was; never a place the harness cannot look into, nor another refusal.
    /// </summary>
    private static bool TreeUnread(Exception exception)
        => KnownCauses.FileFailure(exception) || exception is HarnessException { OneDirectorys: true, Untold: null };

    /// <summary>
    /// What create-agent, seed-agent and refresh-agent answer where something raised ended one before it wrote anything - a
    /// path no hand-over takes, a tree that cannot be read, git that could not answer, a lock that cannot be written, a place
    /// that cannot be seen past: its own refusal, in the code and words of what ended it, a place carried on, recorded as every
    /// answer of it is. The one rule of the three.
    /// </summary>
    /// <param name="ended">What ended it (<see cref="KnownCauses.PartWay(Exception)"/>).</param>
    /// <param name="unread">Whether it is a read of a tree that could not be made (<see cref="TreeUnread"/>).</param>
    /// <param name="undone">What was not done, as a sentence's first words.</param>
    /// <param name="read">What could not be read, where it is one.</param>
    /// <param name="nothing">What is said of what was written: nothing.</param>
    private static CommandOutcome NotHandedOver(KnownCauses.PartWayOf ended, bool unread, string undone, string read, string nothing)
        => ended.Outcome($"{undone}: {(unread ? $"{read} cannot be read - " : string.Empty)}{ReportText.Sentence(ended.Why)} {nothing}");

    /// <summary>The same of a hand-over to an agent that is there: seed-agent's or refresh-agent's, as <paramref name="command"/> says.</summary>
    private static CommandOutcome NotHandedTo(KnownCauses.PartWayOf ended, bool unread, string agent, string orchestrator, string command)
        => NotHandedOver(
            ended,
            unread,
            $"Agent '{agent}' of '{orchestrator}' was not {(command == SeedCommand ? "seeded" : "refreshed")}",
            "what it or the main tree holds",
            command == SeedCommand ? "Nothing was written." : "Nothing was copied.");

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
        AgentPlace? Place = null,
        string? Path = null);

    /// <summary>An agent being deleted, and what its worktree is.</summary>
    private sealed record Target(HarnessContext Context, OrchestratorLayout Layout, AgentRecord Record, AgentPlace Place, WorktreeAddress Address, string Path, WorktreeStanding Standing);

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
                request.ReadiedFor,
                request.ByRun,
                request.Commit,
                request.Mends).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IAgentService.ReadyAsync(AgentReadyRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentReady>> ReadyAsync(AgentReadyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Shape(request.Orchestrator, request.Agent) is { } shape)
        {
            return UseCaseResult<AgentReady>.From(CommandOutcome.Usage(shape));
        }

        var found = await FindAsync(request.StartDirectory, request.Orchestrator, request.Agent, cancellationToken).ConfigureAwait(false);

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
            _log.Record(layout, record.Name, ReadyLine, await ReadyTreeAsync(context, layout, record, ReadyLine, sweeps: true, commit, request.Commit, request.For, made => made, cancellationToken).ConfigureAwait(false)));
    }

    /// <summary>
    /// Brings the tree of an agent that only reads to the main checkout's HEAD - or to <paramref name="commit"/>, where one
    /// was asked - held while it is written as every agent's worktree is: made where nothing is at its path - by the one
    /// making of every agent's tree (<see cref="IWorktreeService.CreateAtAsync"/>), at that commit in the first
    /// place - else, where its repository stands there, brought to that commit with
    /// whatever the agent wrote there before discarded (<see cref="BringToAsync"/>); anything else there is refused, nothing
    /// read, written or removed. Before the making or the bringing touches the tree its record names no step attempt as
    /// the one it stands for (<see cref="AgentRecord.ReadiedFor"/>), so one stopped part way is never read as a tree any
    /// attempt left or was brought; once it stands there it names the attempt it was brought for, the tree and the commit it stands on - a record an older tool wrote, naming no tree, is
    /// given the tree's three facts - and the answer carries <see cref="AgentReady"/> facts. Once the making or the
    /// bringing has begun it is never interrupted.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The agent's orchestrator.</param>
    /// <param name="record">The agent's record: a live agent that only reads.</param>
    /// <param name="command">What the hold names as holding the tree.</param>
    /// <param name="sweeps">
    /// Whether what the orchestrator's steps left running is swept here, once every refusal has passed and right before the
    /// record's first write (<see cref="Swept"/>): false where the command swept before it wrote the agent's record.
    /// </param>
    /// <param name="commit">The commit the tree is brought to, as the main checkout's repository resolved the one asked; null for the main checkout's HEAD.</param>
    /// <param name="asked">The commit asked, as it was named; null where none was.</param>
    /// <param name="readiedFor">The step attempt the tree is brought for; null where none is named.</param>
    /// <param name="said">
    /// What the command answers of what the making came to, made before the tree's hold is given up: a claim that leaves is
    /// said beside the command's own answer (<see cref="RunLockHandle"/>).
    /// </param>
    /// <param name="cancellationToken">Stops the hold's taking, and the asking of what is at the tree's path.</param>
    private async Task<CommandOutcome> ReadyTreeAsync(HarnessContext context, OrchestratorLayout layout, AgentRecord record, string command, bool sweeps, string? commit, string? asked, AgentReadiedFor? readiedFor, Func<CommandOutcome, CommandOutcome> said, CancellationToken cancellationToken)
    {
        var main = context.Layout.MainCheckoutRoot;
        var address = WorktreeAddress.Nested(record.Orchestrator, record.Name);
        var (path, moved) = TreeOf(context, record);

        // Named before anything is written: what is met once the first write is made, the record's own last write among it, is
        // answered part way beside this line (BroughtAsync), never raised as if nothing was written.
        var recordLine = $"record {layout.AgentPlaceAt(_fileSystem, record.Name).RecordFile}";

        if (moved is not null)
        {
            return said(CommandOutcome.Refused(moved));
        }

        var hold = await HoldAsync(context.Layout, command, met: null, cancellationToken, path).ConfigureAwait(false);

        return hold.Refusal is { } held
            ? said(held)
            : await RunLockHandle.WhileHeldAsync(hold.Handles, async () => said(await BroughtAsync().ConfigureAwait(false))).ConfigureAwait(false);

        async Task<CommandOutcome> BroughtAsync()
        {
            // Whether the record's first write is made, and what the tree came to once it stood where it was to.
            var begun = false;
            string? done = null;

            try
            {
                return await OnAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (begun && Unfinished(ex))
            {
                var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

                return partWay.Outcome(
                    done is null
                        ? $"Bringing the tree of {Lower(Agent(record))}, '{path}', to {(commit is null ? "the main checkout's HEAD" : ReportText.Commit(commit))} stopped part way: {ReportText.Sentence(partWay.Why)}"
                        : $"The tree of {Lower(Agent(record))}, '{path}', {done}, and its record could not be written to say so: {ReportText.Sentence(partWay.Why)}",
                    [path, recordLine]);
            }

            async Task<CommandOutcome> OnAsync()
            {
                // What is at its path is asked as every agent's tree is, as the repository of its own it is made: what a record an
                // older tool wrote names nothing of is that too.
                var standing = await StandingAsync(context, record with { Worktree = address.Name, Tree = AgentRecord.TreeRepository }, path, cancellationToken).ConfigureAwait(false);
                var target = commit is null ? "the main checkout's HEAD" : ReportText.Commit(commit);
                string stands;
                bool made;
                IReadOnlyList<string> submodules = [];

                // The record names nobody the tree stands for before anything of the tree is touched: a making or a bringing
                // stopped part way leaves none that names an attempt, neither the one before it nor the one it is for, whose next
                // try brings it again. Every refusal
                // has passed by then, what stands at its path among them: the sweep comes right before it (Swept).
                void BroughtForNone()
                {
                    if (sweeps)
                    {
                        Swept(layout, command);
                    }

                    _store.UpdateAgent(layout, record.Name, current => current with { ReadiedFor = null });
                    begun = true;
                }

                switch (standing.Kind)
                {
                    case Standing.Gone:
                        BroughtForNone();

                        // Never interrupted from here: git killed part way through making a tree leaves one half made.
                        var created = await _worktrees.CreateAtAsync(main, address, CancellationToken.None, commit).ConfigureAwait(false);

                        if (!created.Succeeded || created.BaseCommit is not { } at)
                        {
                            return created.Outcome.Succeeded
                                ? GitFailure.Answer($"The tree of {Lower(Agent(record))} was made at '{path}', and the commit it was made at cannot be read.")
                                : created.Outcome;
                        }

                        (stands, made, submodules) = (at, true, created.Submodules);
                        break;

                    case Standing.Registered:
                        BroughtForNone();

                        var (brought, failure, placed) = await BringToAsync(main, address, path, commit, record.Base).ConfigureAwait(false);

                        if (failure is not null)
                        {
                            return GitFailure.Answer($"The tree of {Lower(Agent(record))}, '{path}', was not brought to {target}: {ReportText.Sentence(failure)}");
                        }

                        (stands, made, submodules) = (brought!, false, placed);
                        break;

                    default:
                        return CommandOutcome.Refused(Unusable(record, path, standing));
                }

                var where = commit is null ? "the main checkout's HEAD" : $"{ReportText.Commit(stands)}, the commit asked";
                done = made ? $"was made at {where}" : $"was brought to {where}";

                var configured = PathPatterns.Normalize(context.Config.Worktrees.Root);

                _store.UpdateAgent(layout, record.Name, current => current with
                {
                    Worktree = address.Name,
                    Tree = AgentRecord.TreeRepository,
                    WorktreesRoot = current.WorktreesRoot ?? configured,
                    Base = stands,
                    ReadiedFor = readiedFor,
                });

                return CommandOutcome.Ok(
                    made
                        ? $"made the tree of {Lower(Agent(record))} at {where}"
                        : $"brought the tree of {Lower(Agent(record))} to {where}, whatever was written in it discarded",
                    [path, $"base {OrchestrationReports.Base(stands)}", .. submodules, recordLine])
                    with
                {
                    Facts = new AgentReady(record.Orchestrator, record.Name, path, stands, made, asked),
                };
            }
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
    /// <param name="from">The commit it stands at, as its record names it; null where it names none.</param>
    private async Task<(string? Commit, string? Failure, IReadOnlyList<string> Submodules)> BringToAsync(string mainCheckoutRoot, WorktreeAddress address, string path, string? commit, string? from)
    {
        if ((commit ?? await _gitClient.ResolveCommitAsync(mainCheckoutRoot, "HEAD", CancellationToken.None).ConfigureAwait(false)) is not { } head)
        {
            return (null, $"'{ReportText.Printable(mainCheckoutRoot)}' has no commit yet; commit something there first. Nothing was changed", []);
        }

        if (await WorktreeKeepalive.WriteBaseAsync(_gitClient, mainCheckoutRoot, address.Name, head, CancellationToken.None).ConfigureAwait(false) is { } unkept)
        {
            return (null, $"the commit it is brought to, {ReportText.Commit(head)}, could not be kept alive in the main checkout as '{WorktreeKeepalive.BaseRef(address.Name)}': "
                + $"{ReportText.Sentence(unkept)} Nothing of the tree was changed", []);
        }

        // Its submodules move with it: those the commit has no more go before git moves the tree, and the rest are brought after,
        // whatever was written in one discarded as in the tree.
        var modules = new AgentSubmodules(_gitClient, _fileSystem);
        var listed = await modules.TakeOutAsync(mainCheckoutRoot, path, from, head, CancellationToken.None).ConfigureAwait(false);

        await new AgentRepositories(_gitClient, _fileSystem).CutAsThereAsync(mainCheckoutRoot, path, CancellationToken.None).ConfigureAwait(false);

        var checkedOut = await _gitClient.RunAsync(path, ["checkout", "--quiet", "--force", "--detach", head], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!checkedOut.Succeeded)
        {
            return (null, GitFailure.Said($"git could not check out {ReportText.Commit(head)} in it: {checkedOut.FailureMessage}", checkedOut), []);
        }

        // Forced twice, so a repository the agent made inside its tree goes too; ignored files as well, so what it built goes
        // with what it wrote.
        var cleaned = await _gitClient.RunAsync(path, ["clean", "--quiet", "--force", "--force", "-d", "-x"], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!cleaned.Succeeded)
        {
            return (null, GitFailure.Said($"git could not take out of it what it does not track: {cleaned.FailureMessage}", cleaned), []);
        }

        var at = await _gitClient.ResolveCommitAsync(path, "HEAD", CancellationToken.None).ConfigureAwait(false);

        if (at != head)
        {
            return (null, $"it was checked out at {ReportText.Commit(head)}, and its HEAD reads {(at is null ? "no commit" : ReportText.Commit(at))}", []);
        }

        // What was in the tree is discarded on purpose, a commit made in it too: HEAD's log, which says HEAD went away from it,
        // is emptied, or the tree's deletion would be kept for it (LeftCommits).
        var forgotten = await _gitClient.RunAsync(path, ["reflog", "expire", "--expire=all", "HEAD"], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!forgotten.Succeeded)
        {
            return (null, GitFailure.Said($"git could not take what HEAD was moved off out of its log: {forgotten.FailureMessage}", forgotten), []);
        }

        var (submodules, unplaced) = await modules.PlaceMovedAsync(address.Name, mainCheckoutRoot, path, head, listed, discards: true, CancellationToken.None).ConfigureAwait(false);

        if (unplaced is not null)
        {
            return (null, unplaced, []);
        }

        var status = await _gitClient.RunAsync(path, ["status", "--porcelain=v1", "-z", "--ignored", "--untracked-files=all"], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        if (!status.Succeeded)
        {
            return (null, GitFailure.Said($"what it holds could not be read: {status.FailureMessage}", status), []);
        }

        IReadOnlyList<string> left = [.. status.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Length > 3 ? entry[3..] : entry)];

        return left.Count == 0
            ? (head, null, submodules)
            : (null, $"git still lists {ReportText.Counted(left.Count, "path")} in it that the commit does not hold as it is: {Names.All(left)}", []);
    }

    /// <inheritdoc cref="IAgentService.SeedAsync(AgentSeedRequest, CancellationToken)"/>
    public async Task<UseCaseResult<AgentSeeded>> SeedAsync(AgentSeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<AgentSeeded>.From(
            await SeedAsync(request.StartDirectory, request.Orchestrator, request.Agent, request.Empty, request.Force, request.Mends, cancellationToken).ConfigureAwait(false));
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
            await DeleteHeldAsync(request.StartDirectory, request.Orchestrator, request.Agent, request.Allowances, request.Expected, request.Intent, request.ByRun, request.Apply, request.DiscardUncommitted, request.Json, cancellationToken, request.KeepsChanged).ConfigureAwait(false));
    }

    /// <summary>What deleting a live agent measured before writing anything, and why it cannot go on where it cannot.</summary>
    private sealed record ClosingMeasure(Measured? Fold, IReadOnlyList<string> Discarded, EvidenceFound Evidence, CommandOutcome? Refusal);

    /// <summary>The trees held, or why they could not be, and the run's id.</summary>
    private sealed record Hold(IReadOnlyList<RunLockHandle> Handles, CommandOutcome? Refusal, RunId Run);

    /// <summary>
    /// Who an --apply found holding what it takes - the run in its way at its hold, or, once its removal stopped, whatever
    /// stopped it, each holder of a copy of the worktree - told by what asked to the verb that answers with one document, so
    /// its heldNow names the run its refusal names.
    /// </summary>
    private sealed class HoldersMet
    {
        /// <summary>
        /// Each holder, as a dry run at that moment names it: none where it asked and nobody held; <see langword="null"/> where
        /// it asked nobody, as a deletion refused before its removal has not asked of its copies. A reading that asked, names
        /// nobody and could not tell a part (<see cref="TreeHeld.Whole"/>) answers heldNow null all the same, heldUnread saying
        /// what could not be told (<see cref="TreeHeld.Untold"/>).
        /// </summary>
        public TreeHeld? Held { get; set; }

        /// <summary>
        /// The run that holds what the --apply took (<see cref="HoldAsync(HarnessLayout, string, HoldersMet?, Func{IReadOnlyList{LockRequest}, TreeHeld}?, CancellationToken, string[])"/>), which what it asks of those trees is asked within
        /// (<see cref="LockRequest.Within"/>); <see langword="null"/> before, and where it holds nothing.
        /// </summary>
        public RunId? Run { get; set; }

        /// <summary>What a fold applied, where this --apply wrote one; <see langword="null"/> where it folded nothing.</summary>
        public AgentFolded? Folded { get; set; }

        /// <summary>What the plan of the verb names, measured under its hold; <see langword="null"/> before, and where none was measured.</summary>
        public AgentPlanned? Planned { get; set; }

        /// <summary>How long the apply waited for the main tree's lock, which a side-task held; zero where it did not wait.</summary>
        public TimeSpan Waited { get; set; }

        /// <summary>
        /// Whether the command has come past its first write - the line of the run's ledger, where it keeps one there, among
        /// what may still end it before: until then what is raised is a refusal that wrote nothing, answered in the verb's own
        /// words (<see cref="NotHandedOver"/>), and never after.
        /// </summary>
        public bool Writes { get; set; }

        /// <summary>
        /// The run's ledger of its folds, where the command recorded in it what it takes of the agent's own change;
        /// <see langword="null"/> where it recorded nothing there.
        /// </summary>
        public string? Ledger { get; set; }

        /// <summary>The reasons the --apply's own measure was refused for, by kind, where it typed any; empty otherwise.</summary>
        public IReadOnlyList<RefusalKind> Reasons { get; set; } = [];

        /// <summary>
        /// Why the run lock could not be read, else what else a dry run meets at the hold (<see cref="TreeHeld.FirstFailed"/>), else why the record of the copies hosts keep could not be read: where an --apply's hold met a lock file
        /// that does not read, of every verb that takes one (<see cref="HoldAsync(HarnessLayout, string, HoldersMet?, Func{IReadOnlyList{LockRequest}, TreeHeld}?, CancellationToken, string[])"/>),
        /// or where a deletion's removal stopped, whatever stopped it (<see cref="HeldNowAsync"/>) - its request standing as
        /// that has it (<see cref="DryRuns.StandingOver(RequestStanding?, HarnessException)"/>), heldNow null in the hold's case alone, a stopped removal naming
        /// every holder it read beside it; <see langword="null"/> where both read, or nothing stopped.
        /// </summary>
        public HarnessException? Unread { get; set; }

        /// <summary>
        /// What stopped a deletion's removal, weighed beside what kept who holds from being told that its dry run meets at the
        /// removal alone - a lock read apart, the record of the holds on hosts' copies - by their
        /// one rule (<see cref="RemovalStop.Beside"/>): its request stands as that has it
        /// (<see cref="DryRuns.StandingOver(RequestStanding?, RemovalStop)"/>); <see langword="null"/> where nothing such was met.
        /// </summary>
        public RemovalStop? Stop { get; set; }

        /// <summary>
        /// Why the request is refused for itself before its --apply's hold, in the words its --apply says it in: a closed agent's
        /// directory that is no git worktree any more, which every --apply leaves unfinished; <see langword="null"/> where
        /// nothing the verb refuses the request for itself was met before the hold.
        /// </summary>
        public string? RefusedForItself { get; set; }

        /// <summary>
        /// How the request stood before its --apply's hold, which what that --apply met is weighed over
        /// (<see cref="DryRuns.StandingOver(RequestStanding?, CommandOutcome)"/>): sound where nothing refused it for itself
        /// before it; refused where something did (<see cref="RefusedForItself"/>), as its dry run stands it - so its --apply's
        /// request is refused over a lock the disk would not give, and beside a run holding its tree, as over anything else,
        /// never null and never a wait.
        /// </summary>
        public RequestStanding Standing => RefusedForItself is null ? RequestStanding.Sound : RequestStanding.Refused;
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
}
