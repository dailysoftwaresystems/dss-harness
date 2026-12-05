using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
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
    /// <param name="worksIn">The agent whose worktree the step's tests run in; <see langword="null"/> for the main tree.</param>
    /// <param name="name">The item's name as its step fills it, for a reader.</param>
    /// <param name="named">The units named for the item, which never come from the graph.</param>
    /// <param name="cancellationToken">Stops the telling and the reads.</param>
    Task<AffectedAsk?> AskAsync(FlowRunPlace place, HarnessContext context, string instance, string? worksIn, string name, IReadOnlyList<AffectedNamed> named, CancellationToken cancellationToken);
}

/// <summary>
/// The ask of a work item's test step (<see cref="AffectedAsk"/>): what the item changed itself, folded or not
/// (<see cref="ItemChanges"/>), told in the codebase graph's words (<see cref="Affecting"/>) and walked over the view of the
/// tree the step's tests run in, with what each part of it changed was before that part. The one place an item's changes
/// become the graph's: nothing else maps one to the other.
/// </summary>
/// <param name="changes">Tells what the item changed itself, and what each part of it changed was before it.</param>
/// <param name="graph">Reads the view of the tree the step works in.</param>
/// <param name="fileSystem">Says whether the run has a graph.</param>
public sealed class ItemAffected(ItemChanges changes, ICodebaseGraphService graph, IFileSystem fileSystem) : IItemAffected
{
    /// <summary>
    /// The ask of the step <paramref name="instance"/> of a work item, the view of <paramref name="worksIn"/>'s tree as it
    /// stands - synced where the step started - or null where it is a step of no item. A run with no graph, and a view not
    /// made, ask with one doubt no project bounds, saying why: every leg runs whole, more tests and never fewer.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="worksIn">The agent whose worktree the step's tests run in; <see langword="null"/> for the main tree.</param>
    /// <param name="name">The item's name as its plan spelled it, for a reader.</param>
    /// <param name="named">The units named for the item, which never come from the graph.</param>
    /// <param name="cancellationToken">Stops the telling and the reads.</param>
    public async Task<AffectedAsk?> AskAsync(
        FlowRunPlace place,
        HarnessContext context,
        string instance,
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
        var graphed = fileSystem.FileExists(layout.GraphManifestFile);

        // What the unfolded part changed was before it is told as it is asked, which only a run with a graph can.
        if (await changes.OfAsync(place, context, instance, reach: graphed, sides: false, cancellationToken).ConfigureAwait(false) is not { } own)
        {
            return null;
        }

        if (!graphed)
        {
            return AffectedAsk.NoGraph(own.Item, name, named, "the run graphs no codebase, so nothing says which tests its changes reach");
        }

        if (await graph.ReadOnlyAsync(layout, worksIn, cancellationToken).ConfigureAwait(false) is not { } read)
        {
            return AffectedAsk.NoGraph(
                own.Item,
                name,
                named,
                $"the graph holds no view of {(worksIn is null ? "the main tree" : $"agent '{worksIn}''s worktree")}, so nothing says which tests its changes reach");
        }

        var view = new CodebaseGraphQueries(read);
        var (affecting, before, untold) = Affecting(own, view);

        return new AffectedAsk(own.Item, name, named, AffectedTests.Of(CodebaseAffected.Of(view, affecting, before, untold)))
        {
            Unheld = [.. own.Before.Where(part => part.Unheld is not null).Select(part => new AffectedUnheld(part.Unheld!) { Fold = part.Fold })],
        };
    }

    /// <summary>
    /// <paramref name="own"/> in the codebase graph's words, as <paramref name="view"/> holds the tree. Each declaration is a
    /// change of it, as often as the item's parts changed it; each file a change of the file, whatever of it changed - its
    /// text read by a test is reached by what reads it, and an owner not known or a fold cut off counts whole. A doubt of a
    /// file is a change of the file and of all the view says it declares, for any of it may have changed, and an
    /// <see cref="GraphAffectedDoubts.Untold"/> doubt of its projects; one of no file is a doubt no project bounds. What each
    /// part changed was before it is given where it was told, and where it was not the graph holds each of its changes in
    /// doubt itself.
    /// </summary>
    /// <param name="own">What the item changed itself.</param>
    /// <param name="view">The view of the tree the item's tests run in.</param>
    public static (IReadOnlyList<GraphAffecting> Changes, IReadOnlyList<GraphBefore> Before, IReadOnlyList<GraphAffectedDoubt> Untold) Affecting(ItemOwnChanges own, CodebaseGraphQueries view)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(view);

        var affecting = new List<GraphAffecting>();
        var untold = new List<GraphAffectedDoubt>();

        affecting.AddRange(own.Declarations.Select(declaration => new GraphAffecting(declaration.Path) { Id = declaration.Id }));
        affecting.AddRange(own.Files.Select(file => new GraphAffecting(file.Path)));

        foreach (var doubt in own.Doubts)
        {
            if (doubt.Path is not { } path)
            {
                untold.Add(new GraphAffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, doubt.Why));
                continue;
            }

            affecting.Add(new GraphAffecting(path));
            affecting.AddRange(view.Affecting.DeclaredIn(path).Select(id => new GraphAffecting(path) { Id = id }));
            untold.Add(new GraphAffectedDoubt(GraphAffectedDoubts.Untold, path, doubt.Why) { Projects = view.Affecting.ProjectsOf(path) });
        }

        return (affecting, [.. own.Before.Select(part => part.Before).OfType<GraphBefore>()], untold);
    }
}
