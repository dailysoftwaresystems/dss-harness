using DssHarness.Core.Anchors;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Asks what a work item's own changes affect, for its test step, before any of its legs runs (<see cref="ItemAffected"/>).</summary>
public interface IItemAffected
{
    /// <summary>
    /// The ask of the step <paramref name="instance"/> of a work item, over the view of <paramref name="worksIn"/>'s tree as
    /// it stands; null where it is a step of no item.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="items">The run's work items, as the step is handed them (<see cref="FlowStepRun.Items"/>).</param>
    /// <param name="worksIn">The agent whose worktree the step's tests run in; <see langword="null"/> for the main tree.</param>
    /// <param name="name">The item's name as its step fills it, for a reader.</param>
    /// <param name="named">The units named for the item, which never come from the graph.</param>
    /// <param name="cancellationToken">Stops the telling and the reads.</param>
    Task<AffectedAsk?> AskAsync(FlowRunPlace place, HarnessContext context, string instance, FlowItems items, string? worksIn, string name, IReadOnlyList<AffectedNamed> named, CancellationToken cancellationToken);
}

/// <summary>
/// The ask of a work item's test step (<see cref="AffectedAsk"/>): what the item changed itself, folded or not
/// (<see cref="ItemChanges"/>), told in the codebase graph's words (<see cref="Affecting"/>) and walked over the view of the
/// tree the step's tests run in, with what each part of it changed was before that part. The one place an item's changes
/// become the graph's: nothing else maps one to the other. What that view owes a sync - each place an agent's write was
/// not synced into it, and its whole tree after a runner that writes it, by the run's sync log
/// (<see cref="CodeGraphSyncLine.OwedOf"/>) - is taken as changed beside the item's own changes until a sync of the view takes
/// it - a place by a sync by paths that took it or a whole one, or a check that looked at the file there, the whole tree by
/// a whole one: a place as a doubt of its
/// file, the whole tree, and a log that does not read, as a doubt of no one file.
/// A place owed is a change of what the view declares there: those declarations choose, as a change of each does, and what the
/// file there holds that the view does not is said and chooses no test.
/// </summary>
/// <param name="changes">Tells what the item changed itself, and what each part of it changed was before it.</param>
/// <param name="graph">Reads the view of the tree the step works in.</param>
/// <param name="fileSystem">Says whether the run has a graph.</param>
/// <param name="store">Reads the run's sync log, which says what the view owes.</param>
/// <param name="trees">Says what a file was without the item's changes.</param>
public sealed class ItemAffected(ItemChanges changes, ICodebaseGraphService graph, IFileSystem fileSystem, OrchestrationStore store, RerunTree trees) : IItemAffected
{
    /// <summary>
    /// The ask of the step <paramref name="instance"/> of a work item, the view of <paramref name="worksIn"/>'s tree as it
    /// stands - synced where the step started - or null where it is a step of no item. A run with no graph, and a view not
    /// made, ask with one doubt no project bounds, saying why: every leg runs whole. What the
    /// view owes a sync is taken as changed beside the item's own changes (<see cref="Owed"/>).
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="items">The run's work items, as the step is handed them (<see cref="FlowStepRun.Items"/>).</param>
    /// <param name="worksIn">The agent whose worktree the step's tests run in; <see langword="null"/> for the main tree.</param>
    /// <param name="name">The item's name as its plan spelled it, for a reader.</param>
    /// <param name="named">The units named for the item, which never come from the graph.</param>
    /// <param name="cancellationToken">Stops the telling and the reads.</param>
    /// <exception cref="UntoldPathException">Where the run's sync log leads cannot be told past a place, which is named.</exception>
    public async Task<AffectedAsk?> AskAsync(
        FlowRunPlace place,
        HarnessContext context,
        string instance,
        FlowItems items,
        string? worksIn,
        string name,
        IReadOnlyList<AffectedNamed> named,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(named);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var graphed = fileSystem.IsFileOrUnlooked(layout.GraphManifestFile);

        // What the unfolded part changed was before it is told as it is asked, which only a run with a graph can.
        if (await changes.OfAsync(place, context, instance, items, reach: graphed, sides: false, cancellationToken).ConfigureAwait(false) is not { } own)
        {
            return null;
        }

        if (!graphed)
        {
            return AffectedAsk.NoGraph(own.Item, name, named, "the run graphs no codebase, so nothing says which tests its changes reach");
        }

        if (await graph.ReadOnlyAsync(layout, worksIn, GraphAgentsWork.OfTheRun(context, worksIn), cancellationToken).ConfigureAwait(false) is not { } read)
        {
            return AffectedAsk.NoGraph(
                own.Item,
                name,
                named,
                $"the graph holds no view of {(worksIn is null ? "the main tree" : $"agent '{worksIn}''s worktree")}, so nothing says which tests its changes reach");
        }

        // The read holds the graph until the answer is made of it.
        using var holding = read;
        var view = new CodebaseGraphQueries(read);
        var (affecting, before, untold) = Affecting(own with { Doubts = [.. own.Doubts, .. Owed(layout, worksIn)] }, view);

        var programs = AffectedRunners.StartPrograms(context.Config, context.Layout.RepositoryRoot, fileSystem);

        return new AffectedAsk(
            own.Item,
            name,
            named,
            AffectedTests.Of(CodebaseAffected.Of(view, affecting, before, untold), programs))
        {
            Before = programs && affecting.Count > 0 ? await BeforeAsync().ConfigureAwait(false) : [],
            Unheld = [.. own.Before.Where(part => part.Unheld is not null).Select(part => new AffectedUnheld(part.Unheld!) { Fold = part.Fold })],
        };

        // Its sides, which no other ask needs: told again with them.
        async Task<IReadOnlyList<FileBefore>> BeforeAsync()
        {
            var (tree, why) = worksIn is null ? (context.Layout.MainCheckoutRoot, null) : changes.WorktreeOf(layout, context, worksIn);

            return tree is not null && await changes.OfAsync(place, context, instance, items, reach: false, sides: true, cancellationToken).ConfigureAwait(false) is { } sided
                ? await trees.BeforeAsync(tree, sided.InTreeOf(worksIn), AnchorIdRules.From(context.Config.Anchors), layout.TempDirectory, cancellationToken).ConfigureAwait(false)
                : [.. affecting.Select(change => change.Path).Distinct(StringComparer.Ordinal).Select(path => new FileBefore(path, true, null, why ?? "the item is no more"))];
        }
    }

    /// <summary>
    /// What the view of <paramref name="worksIn"/>'s tree owes a sync, as the run's sync log says it
    /// (<see cref="CodeGraphSyncLine.OwedOf"/>), each as a doubt of the item's: a place a sync that failed was to take into
    /// it - after an agent's write, or one the engine made of its own - a doubt of that file, its whole tree after a whole
    /// sync that failed or a runner that writes it a doubt of no one file - and a log that does not
    /// read as one a doubt of no one file too, for then nothing says what the view holds. Each is of that tree's view alone,
    /// so of <paramref name="worksIn"/>'s tree (<see cref="ItemDoubt.Agent"/>).
    /// </summary>
    /// <param name="layout">The run's orchestrator, whose sync log is read.</param>
    /// <param name="worksIn">The agent whose worktree's view the step's tests are chosen over; null for the base's.</param>
    private IReadOnlyList<ItemDoubt> Owed(OrchestratorLayout layout, string? worksIn)
    {
        IReadOnlyList<CodeGraphSyncLine> lines;

        try
        {
            lines = store.ReadGraphSyncs(layout);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return [new ItemDoubt(null, $"what the view its tests are chosen over owes a sync cannot be told: {HarnessException.CauseOf(ex).TrimEnd('.')}", Fold: null, worksIn)];
        }

        return
        [
            .. CodeGraphSyncLine.OwedOf(lines, worksIn ?? CodebaseGraphService.BaseView).Select(owed => owed.Path is { } path
                ? new ItemDoubt(path, $"the view its tests are chosen over may not hold it as the tree does: {owed.Why}", Fold: null, worksIn)
                : new ItemDoubt(null, $"the view its tests are chosen over may hold none of the tree as it is: {owed.Why}", Fold: null, worksIn)),
        ];
    }

    /// <summary>
    /// <paramref name="own"/> in the codebase graph's words, as <paramref name="view"/> holds the tree. What each part of it
    /// changed of the code is what the graph told of that part's sides (<see cref="GraphBefore.Changes"/>): each declaration by
    /// its own tokens, so a comment, white space or code moved as it was is no change - with each file no graph lists beside
    /// them. Of a part it could not tell, each declaration its lines name is a
    /// change of it, and each file a change of the file, whatever of it changed. A file's
    /// text reaches what imports or takes it in, and an owner not known or a fold cut off counts whole. A doubt of a
    /// file is a change of the file and of all the view says it declares, for any of it may have changed, and is said
    /// (<see cref="GraphAffectedDoubts.Untold"/>); one of no file leaves every test to run. What each part changed was before
    /// it is given where it was told, and where it was not the graph says so of each of its changes itself.
    /// </summary>
    /// <param name="own">What the item changed itself.</param>
    /// <param name="view">The view of the tree the item's tests run in.</param>
    public static (IReadOnlyList<GraphAffecting> Changes, IReadOnlyList<GraphBefore> Before, IReadOnlyList<GraphAffectedDoubt> Untold) Affecting(ItemOwnChanges own, CodebaseGraphQueries view)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(view);

        var affecting = new List<GraphAffecting>();
        var untold = new List<GraphAffectedDoubt>();

        affecting.AddRange(own.Before.Select(part => part.Before).OfType<GraphBefore>().SelectMany(part => part.Changes).Select(was => was.Change));
        affecting.AddRange(own.Declarations.Where(declaration => !declaration.Compared).Select(declaration => new GraphAffecting(declaration.Path) { Id = declaration.Id }));
        affecting.AddRange(own.Files.Where(file => !file.Compared || file.Kind == CodeFileChanges.Unlisted).Select(file => new GraphAffecting(file.Path)));

        foreach (var doubt in own.Doubts)
        {
            if (doubt.Path is not { } path)
            {
                untold.Add(new GraphAffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, doubt.Why));
                continue;
            }

            affecting.Add(new GraphAffecting(path));
            affecting.AddRange(view.Affecting.DeclaredIn(path).Select(id => new GraphAffecting(path) { Id = id }));
            untold.Add(new GraphAffectedDoubt(GraphAffectedDoubts.Untold, path, doubt.Why) { Below = doubt.Below });
        }

        return (affecting, [.. own.Before.Select(part => part.Before).OfType<GraphBefore>()], untold);
    }
}
