using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The ask of a change given by the sides of its files, as a work item's test step asks of its item's: the one way from
/// such sides to <see cref="AffectedAsk"/>, for whoever has no run's records of the change - an arm's, and what a checkout
/// holds otherwise than the commit its change began from.
/// </summary>
internal static class SidesAffected
{
    /// <summary>
    /// The tree of <paramref name="request"/> synced into its graph - its view, or the base where it names no worktree - the
    /// <paramref name="sides"/> compared over that view with what reached them before told
    /// (<see cref="ICodebaseGraphService.CompareAsync"/>), told as a fold tells a change (<see cref="ItemChanges.Tell"/>),
    /// and walked (<see cref="ItemAffected.Affecting"/>, <see cref="CodebaseAffected"/>, <see cref="AffectedTests.Of"/>).
    /// </summary>
    /// <param name="graphs">The one graph service every graph is read and written by.</param>
    /// <param name="request">The tree, the graph it is kept in, and why.</param>
    /// <param name="item">What stands for the item.</param>
    /// <param name="name">Its name, for a reader.</param>
    /// <param name="sides">Both sides of each file the change is of, each path once.</param>
    /// <param name="untold">What of the change no side tells, each with why.</param>
    /// <param name="programs">Whether a leg of the repository starts programs (<see cref="AffectedRunners.StartPrograms"/>), so the files one may be made of are asked too.</param>
    /// <param name="was">Answers what each file was, asked only where a leg's programs may be built (<see cref="AffectedAsk.Before"/>).</param>
    /// <param name="cancellationToken">Stops the sync, the compare and the reads.</param>
    public static async Task<AffectedAsk> AskAsync(
        ICodebaseGraphService graphs,
        CodebaseGraphSync request,
        string item,
        string name,
        IReadOnlyList<CodeFileSides> sides,
        IReadOnlyList<FlowOwnDoubt> untold,
        bool programs,
        Func<CancellationToken, Task<IReadOnlyList<FileBefore>>> was,
        CancellationToken cancellationToken)
    {
        // The tree's graph made or brought up to date first, as a step's start syncs the tree it works in: a compare
        // makes no graph where there is none.
        await graphs.SyncAsync(request, cancellationToken).ConfigureAwait(false);

        var compared = await graphs.CompareAsync(request, sides, reach: true, cancellationToken).ConfigureAwait(false);
        var declarations = new List<FlowOwnDeclaration>();
        var changed = new List<FlowOwnFile>();
        var doubts = new List<FlowOwnDoubt>(untold);

        foreach (var file in compared.Files)
        {
            if (file.Uncompared is { } why)
            {
                doubts.Add(new FlowOwnDoubt(file.Path, why));
            }
            else
            {
                ItemChanges.Tell(file, null, declarations, changed);
            }
        }

        var own = ItemOwnChanges.Of(
            item,
            [new ItemPart(new FlowOwnChanges(FlowOwnChanges.CurrentSchema, null, declarations, changed, [], doubts) { Before = compared.Before, Unheld = compared.Unheld }, request.Agent ?? CodebaseGraphService.BaseView, Fold: null, Partly: false)],
            [],
            []);

        if (await graphs.ReadOnlyAsync(request.Run, request.Agent, request.AgentsWork, cancellationToken).ConfigureAwait(false) is not { } read)
        {
            return AffectedAsk.NoGraph(item, name, [], $"the graph holds no view of '{request.Tree}', so nothing says which tests the change reaches");
        }

        // The read holds the graph until the answer is made of it.
        using var holding = read;
        var view = new CodebaseGraphQueries(read);
        var (affecting, before, unseen) = ItemAffected.Affecting(own, view);

        // What a link led to that the change took away, no view holds.
        unseen = [.. unseen, .. sides.Where(file => file is { WasLink: true, After: CodeFileSide.None }).Select(file => new GraphAffectedDoubt(GraphAffectedDoubts.Untold, file.Path, "it was a link, which the graph does not follow") { Below = true })];

        return new AffectedAsk(item, name, [], AffectedTests.Of(CodebaseAffected.Of(view, affecting, before, unseen), programs))
        {
            Before = programs && sides.Count + untold.Count > 0 ? await was(cancellationToken).ConfigureAwait(false) : [],
            Unheld = compared.Unheld is { } unheld ? [new AffectedUnheld(unheld)] : [],
        };
    }
}
