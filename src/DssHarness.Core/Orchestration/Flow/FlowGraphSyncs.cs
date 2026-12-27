using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The syncs of a run's codebase graph the engine makes of its own, each under the claim its step already holds and none a
/// step: the view of a step that reads it where it starts (<see cref="FlowStepRunners.ReadsViewAtStart"/>) - the agent's
/// worktree it works in - and the view of the own tree of an agent that only reads once its step's runner brought that
/// tree to the main checkout's HEAD or to the commit the step names, or found it as the attempt an answer goes on with left
/// it (<see cref="ReadiedAsync"/>); the base by the paths the run's folds changed that the graph has not taken
/// yet, after each fold and deletion and before its next attempt does anything; the target's view after a refresh or a
/// rebase, where it has one; the view of a leg step's tree checked by the files its red legs' digests name, which their
/// places' declarations are read from (<see cref="DeclarationsAsync"/>); and the view of each agent that is no longer live
/// dropped. Each only where the run has a graph, and none fails its step - the graph is a map - save by memory that ran out (<see cref="KnownCauses.EndsTheWork"/>), and one that
/// fails is said: a line of <c>sync.jsonl</c> that says why and, for a sync of a view, what the view owes - taken as changed by
/// every answer of the tests changes affect over it until a sync of it takes it: a path by its path or whole, or a check
/// that looks at the file there, the whole tree whole - and a warning that says what takes it up again.
/// </summary>
/// <param name="graph">Syncs the graph.</param>
/// <param name="store">Reads an agent's record and the run's ledger of its folds.</param>
/// <param name="ledger">Records which folds the graph took.</param>
/// <param name="contextLoader">Finds the repository and its configuration, for a step whose runner has not.</param>
/// <param name="platform">This machine.</param>
/// <param name="fileSystem">Says whether the run has a graph.</param>
/// <param name="output">Hears a sync that failed.</param>
/// <param name="time">The clock a failed sync's line is written by.</param>
public sealed class FlowGraphSyncs(
    ICodebaseGraphService graph,
    OrchestrationStore store,
    FoldLedger ledger,
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IFileSystem fileSystem,
    IHarnessOutput output,
    TimeProvider time)
{
    /// <summary>
    /// A whole sync of a tree, which takes every file it lists: one it could not read is counted in its line of
    /// <c>sync.jsonl</c> (<see cref="CodeGraphSyncLine.Unreadable"/>), since no step answers for the engine's own syncs.
    /// </summary>
    private async Task<bool> Whole(CodebaseGraphSync request, CancellationToken cancellationToken)
    {
        _ = await graph.SyncAsync(request, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>What a view's sync that failed is taken up by.</summary>
    private const string ViewAgain = "the next sync of that view brings it up to date";

    /// <summary>
    /// The commit a step's tree started from, which the tree is compared with where what differs is asked of the tree: for
    /// the files a pack says differ, and for change-first of a step of no work item - an item's own changes are told from no
    /// commit (<see cref="ItemChanges"/>), for the difference holds what its agent was handed, and not what it folded before
    /// a rebase. An agent's worktree's base as its record says it - where its worktree was made, or where its last rebase
    /// moved it; a refresh moves none - and for the tree of an agent that only reads, which holds what the main checkout
    /// committed or the commit its step names, and the main checkout, which a step with no agent works in, the commit the
    /// run started from. Null where neither is recorded: a worktree not made yet, a run started beside the tree's history.
    /// </summary>
    /// <param name="agent">The record of the agent the step works in; null for a step with none.</param>
    /// <param name="startCommit">The commit the run started from, as its records keep it; null where they name none.</param>
    public static string? ChangesBase(AgentRecord? agent, string? startCommit)
        => agent is { Reads: false } ? agent.Base : startCommit;

    /// <summary>
    /// The request a sync or a read of the run's graph is made with, the one place it is built: the run's own graph in the
    /// one shape the run settles (<see cref="FlowUse.GraphOf"/>) - the same for every sync at a step's start and end, every
    /// serving and every graphify step - the configured worktrees root, and - where the view is an agent's worktree
    /// (<see cref="WorktreeOf"/>) - that worktree, so every call of the graph service made through it acts on the tree the
    /// view is of and never on the main checkout in its place.
    /// </summary>
    /// <param name="context">The repository's context.</param>
    /// <param name="place">The run's place, whose resolved workflow settles the graph's shape.</param>
    /// <param name="why">What asked for it, as the graph's sync log says it.</param>
    /// <param name="worktree">The agent's worktree whose view is asked; null for the base.</param>
    /// <param name="rebuild">Whether every file of the tree is extracted again, no extract reused.</param>
    public static CodebaseGraphSync RequestOf(HarnessContext context, FlowRunPlace place, string why, CodebaseGraphWorktree? worktree = null, bool rebuild = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(place);

        return new CodebaseGraphSync(
            context.Layout,
            OrchestratorLayout.Of(context.Layout, place.Run),
            FlowUse.GraphOf(place.Definition)?.Shape ?? CodebaseGraphShape.Default,
            context.Config.Worktrees.Root,
            rebuild,
            why)
        {
            Worktree = worktree,
            AgentsWork = GraphAgentsWork.OfTheRun(context, worktree?.Agent),
        };
    }

    /// <summary>
    /// The request of <paramref name="agent"/>'s view as the engine that ran <paramref name="run"/> makes it (<see cref="RequestOf"/>), for a command
    /// that is not that engine: the shape of the workflow the run froze as it began (<see cref="OrchestrationStore.ReadDefinition"/>), never of the
    /// workflow's file as it stands now, and the worktree the agent's record names, where it stands as that agent's
    /// (<see cref="AgentWorktrees.StandingAsync"/>) - of a live agent alone, as the engine keeps no other's view.
    /// </summary>
    /// <param name="context">The repository's context, the main checkout's.</param>
    /// <param name="store">Reads the run's workflow and the agent's record.</param>
    /// <param name="fileSystem">Looks at the worktree's place.</param>
    /// <param name="inspector">Asks git what stands there.</param>
    /// <param name="run">The run, as the command read it.</param>
    /// <param name="agent">The agent whose view it is.</param>
    /// <param name="why">What asked for it, as the graph's sync log says it.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// The run's workflow or the agent's record is not there or does not read, the run no longer stands, the agent is not live, or its worktree is not
    /// placed, is gone, or is not that agent's (<see cref="HarnessExit.Refused"/>, naming which); or one could not be read, or told, at all, by its cause.
    /// </exception>
    internal static async Task<CodebaseGraphSync> RequestOfTheRunAsync(HarnessContext context, OrchestrationStore store, IFileSystem fileSystem, Worktrees.WorktreeInspector inspector, OrchestratorLayout run, string agent, string why, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(run);

        var (definition, gone) = store.OfTheRun(run, () => store.ReadDefinition(run));

        if (definition is null)
        {
            throw new HarnessException(HarnessExit.Refused, gone ?? $"'{run.DefinitionFile}', the workflow the run runs, is not there");
        }

        if (store.ReadAgent(run, agent) is not { State: AgentStates.Live } record)
        {
            throw new HarnessException(HarnessExit.Refused, $"run '{run.Name}' has no live agent '{agent}'");
        }

        var worktree = record.WorktreePath(context.Layout)
            ?? throw new HarnessException(HarnessExit.Refused, $"the record of agent '{agent}' of run '{run.Name}' names no worktree");
        var standing = await AgentWorktrees.StandingAsync(fileSystem, inspector, context.Layout.MainCheckoutRoot, record, worktree, cancellationToken).ConfigureAwait(false);

        if (standing.Kind != AgentWorktrees.Standing.Registered)
        {
            throw new HarnessException(standing.Code, $"the worktree of agent '{agent}' of run '{run.Name}', '{worktree}', {(standing.Kind == AgentWorktrees.Standing.Gone ? "is gone" : $"cannot be read as that agent's: {standing.Why}")}");
        }

        return RequestOf(context, new FlowRunPlace(context.Layout.MainCheckoutRoot, run.Name, StartCommit: null, definition), why, new CodebaseGraphWorktree(agent, worktree));
    }

    /// <summary>
    /// The worktree whose view <paramref name="agent"/>'s steps are served and synced, as <paramref name="step"/> asks it:
    /// its own, where its record names one - the tree of an agent that only reads as well, for the step that readies it and
    /// reads it (<see cref="ViewsOwnTree"/>), so every agent with a tree of its own is served the view of the tree it reads;
    /// null for an agent that only reads on any other step, whose tree stands as its last step left it - the base is its
    /// view there - and for one whose worktree its record does not place.
    /// </summary>
    /// <param name="fileSystem">Looks for a link on the worktree's way (<see cref="AgentWorktrees.WorkedIn"/>).</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="record">The agent's record.</param>
    /// <param name="layout">The repository's layout, which places the worktree under the worktrees root.</param>
    /// <param name="step">The step the view is asked for.</param>
    /// <exception cref="Results.HarnessException">The worktree is reached through a link, or whether it is could not be told (<see cref="AgentWorktrees.WorkedIn"/>).</exception>
    public static CodebaseGraphWorktree? WorktreeOf(IFileSystem fileSystem, string agent, AgentRecord record, HarnessLayout layout, WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(step);

        return record.Reads && !ViewsOwnTree(record, step) ? null : AgentWorktrees.WorkedIn(fileSystem, record, layout) is { } worktree ? new CodebaseGraphWorktree(agent, worktree) : null;
    }

    /// <summary>
    /// Whether <paramref name="step"/>, working as the agent <paramref name="record"/> is of, is served the view of that agent's
    /// own tree though the agent only reads: a reason step, whose runner brings that tree to the main checkout's HEAD - or to
    /// the commit the step names (<c>commit</c>) - before anything of the step reads it, so the tree holds what that commit
    /// holds and never the main checkout's uncommitted changes, nor a fold that landed since; the graph it is served - the
    /// declarations, outlines and narrowing of its reads among it, and the working set its reads are placed by - is of that
    /// tree, never of the main checkout beside it. Such a view is synced once the step's runner readied the tree - or found
    /// it as the attempt an answer goes on with left it, what that attempt wrote there among it (<see cref="ReadiedAsync"/>) -
    /// never at the step's start before it, when the tree may stand as the agent's last step left it.
    /// </summary>
    /// <param name="record">The record of the agent the step works as.</param>
    /// <param name="step">The step, its templates filled.</param>
    public static bool ViewsOwnTree(AgentRecord record, WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(step);

        return record.Reads && step is { Type: "reason" };
    }

    /// <summary>
    /// A step that reads the graph's view starts - a reason step, or a class-closure check
    /// (<see cref="FlowStepRunners.ReadsViewAtStart"/>): its view is synced by a whole listing - the agent's worktree it
    /// works in, the base for a step of no agent's - where the run has a graph, so the agent's own work since its last step
    /// is in what it is served, or what it judges. A step whose agent only reads views its own tree
    /// (<see cref="ViewsOwnTree"/>) and is synced by <see cref="ReadiedAsync"/> instead, once its tree stands where the step
    /// reads it: here it may still stand as the agent's last step left it.
    /// </summary>
    /// <param name="run">The step's run.</param>
    /// <param name="cancellationToken">Stops the sync, and the step with it.</param>
    public async Task AtStartAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (run.Place is not { } given)
        {
            return;
        }

        FlowRunPlace place;
        HarnessContext context;

        // The repository and its configuration are found again for the hook alone: one that does not read is said, and
        // the step goes on to find it as its own runner does.
        try
        {
            (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            Said(run, given.Run, layout: null, run.WorksIn ?? CodebaseGraphService.BaseView, $"{run.Spelling}:start", ex, "synced", ViewAgain, owed: []);
            return;
        }

        await SyncAsync(run, place, context, run.WorksIn, $"{run.Spelling}:start", Whole, owes: [], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The tree of <paramref name="agent"/>, an agent that only reads, stands where <paramref name="run"/>'s step reads it
    /// (<see cref="ViewsOwnTree"/>) - brought to the main checkout's HEAD or to the commit the step names, or as the attempt
    /// an answer goes on with left it: that tree's own view is synced by a whole
    /// listing, held against the base as every agent's view is - each file whose extract the base or an earlier sync of the
    /// view made read again by none, and the view linked from the base's link, so the sync costs what the tree holds
    /// otherwise than the base - where the run has a graph: what the step is served is the tree it reads, as it stands.
    /// Nothing where the step views no tree of its own.
    /// </summary>
    /// <param name="run">The step's run, its templates filled.</param>
    /// <param name="agent">The agent it works as.</param>
    /// <param name="cancellationToken">Stops the sync, and the step with it.</param>
    public async Task ReadiedAsync(FlowStepRun run, string agent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);

        if (run.Place is not { } given)
        {
            return;
        }

        FlowRunPlace place;
        HarnessContext context;

        try
        {
            (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            Said(run, given.Run, layout: null, agent, $"{run.Spelling}:start", ex, "synced", ViewAgain, owed: []);
            return;
        }

        await SyncAsync(run, place, context, agent, $"{run.Spelling}:start", Whole, owes: [], cancellationToken, readied: true).ConfigureAwait(false);
    }

    /// <summary>
    /// A fold or a deletion was settled, or an attempt of one starts: the base is synced by every path the run's folds
    /// changed in the main tree that the graph has not taken yet - this fold's, and any an earlier sync left, failed or
    /// stopped or cut off by a crash - and each fold it took is recorded so, where the run has a graph.
    /// </summary>
    /// <param name="run">The step's run.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="cancellationToken">Stops the sync; what it owes stays owed.</param>
    public async Task AfterFoldAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var why = $"{run.Spelling}:{run.Step.Type}";

        // A run with no graph owes it nothing: its first sync lists the main tree whole.
        if (!fileSystem.IsFileOrUnlooked(layout.GraphManifestFile))
        {
            return;
        }

        IReadOnlyList<FlowFoldEntry> owed;

        try
        {
            owed = FoldLedger.Ungraphed(store.ReadFolds(layout));
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            // What the folds owe cannot be told: the base owes its whole tree until a whole sync of it goes through.
            Said(run, place.Run, layout, CodebaseGraphService.BaseView, why, ex, "synced", FoldAgain, owed: []);
            return;
        }

        if (owed.Count == 0)
        {
            return;
        }

        var paths = FoldLedger.Changed(owed);

        // A graph whose manifest does not read takes no path: the folds stay owed, and it is said with why - told by its
        // refusal's own mark (HarnessException.Unreadable), so any other refusal of the sync, a lock of the graph's journal
        // another user holds among them, is said as a sync that failed, which the next fold takes up.
        async Task<bool> TakesAsync(CodebaseGraphSync request, CancellationToken token)
        {
            try
            {
                return await graph.SyncPathsAsync(request, paths, token).ConfigureAwait(false) is not null;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Unreadable)
            {
                Said(run, place.Run, layout, CodebaseGraphService.BaseView, why, ex, "synced", WholeAgain, paths);
                return false;
            }
        }

        if (paths.Count > 0 && !await SyncAsync(run, place, context, agent: null, why, TakesAsync, paths, cancellationToken, FoldAgain).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            ledger.Graphed(layout, [.. owed.Select(entry => entry.Id)]);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            Said(run, place.Run, layout, CodebaseGraphService.BaseView, why, ex, "recorded as synced", FoldAgain, owed: null);
        }
    }

    /// <summary>
    /// A refresh or a rebase moved <paramref name="agent"/>'s worktree: its view is synced by a whole listing of it, where
    /// the run has made one. The main tree is only read by either, so the base does not move.
    /// </summary>
    /// <param name="run">The step's run.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="agent">The agent whose worktree moved.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    public Task AfterMoveAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, string agent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);

        return fileSystem.IsFileOrUnlooked(OrchestratorLayout.Of(context.Layout, place.Run).GraphViewFile(agent))
            ? SyncAsync(run, place, context, agent, $"{run.Spelling}:{run.Step.Type}", Whole, owes: [], cancellationToken)
            : Task.CompletedTask;
    }

    /// <summary>
    /// An agent was deleted: the view of every agent of the run that is no longer live leaves its graph, where the run has
    /// one - this one's, and any a drop that failed left - and what only it named is removed when the last sync under way
    /// ends. The engine's every other sync of the run's graph drops them too.
    /// </summary>
    /// <param name="run">The step's run.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="cancellationToken">Cancels the wait for a sync of a view.</param>
    public Task AfterDeleteAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);

        // A run with no graph has no view to drop.
        return DropGoneAsync(run, place, OrchestratorLayout.Of(context.Layout, place.Run), cancellationToken);
    }

    /// <summary>What a base sync by a fold's paths that failed is taken up by.</summary>
    private const string FoldAgain = "the paths it owes are synced again by the next fold or deletion, and by this step's next attempt";

    /// <summary>What a check of a leg step's view that failed leaves.</summary>
    private const string Undeclared = "its red legs' places are said with no declaration, and the next check of that view asks again";

    /// <summary>
    /// The declarations a leg step's red legs' digests are joined with (<see cref="ResultDigest.Declared"/>), read where the
    /// run's graph is: the view of the tree the step's legs ran in - the agent's it works in, the base for one that reads
    /// and for a step of the main tree - checked first by <paramref name="files"/>, the files of the tree the digests'
    /// places name, as every answer the graph gives checks the files it names
    /// (<see cref="ICodebaseGraphService.CheckAsync"/>), and asked of each place by its line
    /// (<see cref="CodebaseGraphQueries.AtLine(string, int)"/>): the declaration - a type, a member, a section - the graph holds there,
    /// with its kind, its qualified name and its handle in the view; none where the line is held by no declaration, a file's
    /// or a namespace's own lines. Null where the run keeps no graph of that tree - none at all, or no view of the agent's
    /// worktree yet, which only a step that reads its view makes - or the agent is no longer live; and where the check
    /// failed, said as every sync of the engine's own that fails is, the step going on with its places joined to none. The
    /// answer holds the graph by the check's answer until its taker disposes it, every place asked.
    /// </summary>
    /// <param name="run">The leg step's run.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="files">The files of the tree the digests' places name, relative to it with forward separators.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    public async Task<GraphDeclarations?> DeclarationsAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(files);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        CodebaseGraphQueries? checkedView = null;

        async Task<bool> CheckAsync(CodebaseGraphSync request, CancellationToken token)
        {
            // An agent's worktree its run made no view of has no graph yet: a check would sync the whole view first.
            if (request.Worktree is { } worktree && !fileSystem.IsFileOrUnlooked(layout.GraphViewFile(worktree.Agent)))
            {
                return false;
            }

            // The one check the sync makes: its answer holds the graph until the declarations made of it are let go.
            checkedView = new CodebaseGraphQueries((await graph.CheckAsync(request, files, token).ConfigureAwait(false)).Read);
            return true;
        }

        await SyncAsync(run, place, context, run.WorksIn, $"{run.Spelling}:{run.Step.Type}", CheckAsync, files, cancellationToken, Undeclared).ConfigureAwait(false);

        if (checkedView is not { } view)
        {
            return null;
        }

        return new GraphDeclarations(
            (file, line) => view.AtLine(file, line) is { } card && CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal)
                ? new EnclosingDeclaration(card.Kind, card.Qualified, card.Handle)
                : null,
            view);
    }

    /// <summary>What a base sync by a fold's paths of a graph whose manifest does not read is taken up by.</summary>
    private const string WholeAgain = "the paths the run's folds changed stay owed until a whole sync builds the graph again";

    /// <summary>
    /// Drops the view of each agent of the run whose record says it is no longer live - deleted, closed, or none - one
    /// at a time under that view's gate; one that fails is said, and the engine's next sync of the graph tries it again.
    /// </summary>
    private async Task DropGoneAsync(FlowStepRun run, FlowRunPlace place, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        const string Again = "the engine's next sync of the run's graph drops it again";
        var why = $"{run.Spelling}:{run.Step.Type}";
        IReadOnlyList<string> views;

        try
        {
            views = store.GraphViews(layout);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            // No view is named by a listing that did not read: it is said, with no line of any view's.
            Said(run, place.Run, layout: null, "of an agent no longer live", why, ex, "dropped", Again, owed: null);
            return;
        }

        foreach (var agent in views)
        {
            try
            {
                if (store.ReadAgent(layout, agent) is not { State: AgentStates.Live })
                {
                    await graph.DropViewAsync(layout, agent, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
            {
                Said(run, place.Run, layout, agent, why, ex, "dropped", Again, owed: null);
            }
        }
    }

    /// <summary>
    /// One sync of the view of <paramref name="agent"/>'s worktree - the base where it names none, or its agent reads only
    /// on a step that does not view the reader's own tree (<see cref="ViewsOwnTree"/>) - where the run has a graph and the
    /// agent is live, after the views of agents no longer live are dropped; one that fails is said, and never fails the step,
    /// and leaves the view owing what it was to take (<paramref name="owes"/>).
    /// </summary>
    /// <param name="run">The step's run.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="agent">The agent whose view is synced; null for the base.</param>
    /// <param name="why">What asked for it, as the graph's sync log says it.</param>
    /// <param name="sync">Makes the sync of the request built.</param>
    /// <param name="owes">
    /// What the view owes where the sync fails, as the line that says so names it (<see cref="CodeGraphSyncLine.Owed"/>): none
    /// of its paths for a whole sync, which owes the whole tree; the paths a sync by paths was given, or the files a check
    /// was.
    /// </param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <param name="again">What a sync that failed is taken up by, as its warning says.</param>
    /// <param name="readied">
    /// Whether the reader's tree was just found standing where its step reads it - brought to the main checkout's HEAD or
    /// the commit its step names, or as the attempt an answer goes on with left it (<see cref="ReadiedAsync"/>): that tree's
    /// own view is synced then, and only then - before it, the tree may stand as the agent's last step left it.
    /// </param>
    /// <returns>
    /// Whether the sync was made and went through: a sync by paths of a graph whose manifest does not read takes nothing,
    /// said with why, and what it was given stays owed until the whole sync that builds the graph again.
    /// </returns>
    private async Task<bool> SyncAsync(
        FlowStepRun run,
        FlowRunPlace place,
        HarnessContext context,
        string? agent,
        string why,
        Func<CodebaseGraphSync, CancellationToken, Task<bool>> sync,
        IReadOnlyList<string> owes,
        CancellationToken cancellationToken,
        string again = ViewAgain,
        bool readied = false)
    {
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);

        if (!fileSystem.IsFileOrUnlooked(layout.GraphManifestFile))
        {
            return false;
        }

        await DropGoneAsync(run, place, layout, cancellationToken).ConfigureAwait(false);

        var request = RequestOf(context, place, why);

        // The view it is asked of: the agent's until its record says it reads, and the base's then.
        var view = agent ?? CodebaseGraphService.BaseView;

        try
        {
            if (agent is not null)
            {
                // An agent that only reads is served its own tree's view on the step that readies it, synced once its
                // runner found the tree where the step reads it, and only then; on any other step its view is the base.
                switch (store.ReadAgent(layout, agent))
                {
                    case { State: AgentStates.Live } record when ViewsOwnTree(record, run.Step) != readied:
                        return false;

                    case { State: AgentStates.Live } record when WorktreeOf(fileSystem, agent, record, context.Layout, run.Step) is { } worktree:
                        request = request with { Worktree = worktree };
                        break;

                    case { State: AgentStates.Live, Reads: true }:
                        view = CodebaseGraphService.BaseView;
                        break;

                    default:
                        return false;
                }
            }

            return await sync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            Said(run, place.Run, layout, view, why, ex, "synced", again, owes);
            return false;
        }
    }

    /// <summary>
    /// What a sync or a drop of the engine's own that failed leaves: a line of <c>sync.jsonl</c> that says why - where the
    /// run's place was found - and, for a sync of a view, what the view owes (<paramref name="owed"/>: none of its paths for
    /// its whole tree, the paths it was to take otherwise; null where it owes nothing - a drop, or a fold the graph took whose
    /// ledger was not marked), which every answer of the tests changes affect over it takes as changed until a sync of it takes
    /// it - a path by a sync by paths that took it or by a whole one, or a check that looked at the file there, the whole
    /// tree by a whole one (<see cref="CodeGraphSyncLine.TakesAPlace"/>) - as after an agent's write
    /// (<see cref="CodeGraphSyncLine.OwedOf"/>); and a warning that says what takes
    /// it up again, and what is owed meanwhile; its step goes on. A line that cannot be written is said in the
    /// warning alone, which then says no answer takes what the view owes as changed.
    /// </summary>
    private void Said(FlowStepRun run, string runName, OrchestratorLayout? layout, string view, string why, Exception ex, string done, string again, IReadOnlyList<string>? owed)
    {
        // What the view owes is taken as changed only where the line that names it is written. The step goes on past the failure,
        // so what failed is said alone, never what its refusal says became of a command (HarnessException.CauseOf).
        var held = false;
        var failed = HarnessException.CauseOf(ex);

        if (layout is not null)
        {
            try
            {
                store.AppendGraphSync(layout, new CodeGraphSyncLine(time.GetUtcNow(), view, why, 0, 0, 0, 0, 0, 0) { Failed = failed, Owed = owed });
                held = true;
            }
            catch (Exception unwritten) when (!KnownCauses.Stop(unwritten) && !KnownCauses.OutOfMemory(unwritten) && unwritten is not UntoldPathException)
            {
                output.Warn(run.Step.Type ?? "graph", $"the codebase graph's sync log of run '{runName}' was not written: {ReportText.Sentence(HarnessException.CauseOf(unwritten))}");
            }
        }

        var doubt = owed is null ? string.Empty
            : held ? (owed.Count == 0
                ? " Until a whole sync of it goes through, every answer of the tests changes affect over it runs every test."
                : $" Every answer of the tests changes affect over it takes each place it was to take as changed until {CodeGraphSyncLine.TakesAPlace}.")
            : " No line of the graph's sync log says what it owes, so no answer of the tests changes affect takes that as changed.";

        output.Warn(run.Step.Type ?? "graph", $"the codebase graph's view '{view}' of run '{runName}' was not {done} ({why}): {ReportText.Sentence(failed)} The step goes on; {again}.{doubt}");
    }
}
