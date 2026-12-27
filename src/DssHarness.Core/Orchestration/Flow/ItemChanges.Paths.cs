using DssHarness.Core.Codebase;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One file a work item changed itself so far, by its name alone.</summary>
/// <param name="Path">The file.</param>
/// <param name="Change">What became of it (<see cref="CodeChanges"/>).</param>
public sealed record ItemPath(string Path, string Change);

/// <summary>The files a work item changed itself so far, by their names alone.</summary>
/// <param name="Files">Each file, once, in the order of the paths: one that came back to what stood there before the item is none.</param>
/// <param name="Doubts">What of it could not be told, each with why: it never means that nothing changed.</param>
public sealed record ItemPaths(IReadOnlyList<ItemPath> Files, IReadOnlyList<ItemDoubt> Doubts);

/// <content>Which files work items changed, by their names alone.</content>
public sealed partial class ItemChanges
{
    /// <summary>
    /// Which files each of <paramref name="wanted"/> changed itself, folded or not, as <see cref="OfAsync"/> tells an item's
    /// change - but no content is read or kept, and the graph is asked nothing: the names alone. Each agent of theirs is
    /// weighed once, and the run's ledger and each entry's record are read once, for all of them. Writes nothing of the run.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="wanted">The items, as the run's records name them.</param>
    /// <param name="items">The run's work items.</param>
    /// <param name="cancellationToken">Stops the weighing.</param>
    public async Task<IReadOnlyDictionary<string, ItemPaths>> PathsAsync(FlowRunPlace place, HarnessContext context, IReadOnlyList<string> wanted, FlowItems items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(items);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        using var contents = ContentsOf(layout, context, alone: true);
        var doubts = wanted.ToDictionary(item => item, _ => new List<ItemDoubt>(), StringComparer.Ordinal);
        var unfolded = wanted.ToDictionary(item => item, _ => new List<ItemPart>(), StringComparer.Ordinal);

        // Weighed before the ledger is read, as an item's whole change is told (ToldOfAsync): whatever takes a change of an
        // agent meanwhile records it first.
        foreach (var item in wanted)
        {
            foreach (var agent in items.AgentsOf(item))
            {
                if (await UnfoldedAsync(layout, place, context, item, items, agent, reach: false, sides: false, compare: false, contents, doubts[item], cancellationToken).ConfigureAwait(false) is { } held)
                {
                    unfolded[item].Add(held);
                }
            }
        }

        var ledgerDoubts = new List<ItemDoubt>();
        var recorded = Recorded(layout, LedgerOf(layout, ledgerDoubts), items, wanted, item => doubts[item]);

        return wanted.ToDictionary(item => item, item => PathsOf([.. recorded[item], .. unfolded[item]], [.. ledgerDoubts, .. doubts[item]]), StringComparer.Ordinal);
    }

    /// <summary>
    /// Each file <paramref name="parts"/> changed, oldest part first: what stood there before the first change of it, against
    /// what the last left. An anchor registry the item's rows change, which no part weighs as a path, is changed. The files
    /// are sorted by their paths, n log n, for they come in the order of the parts that hold them.
    /// </summary>
    private static ItemPaths PathsOf(IReadOnlyList<ItemPart> parts, IReadOnlyList<ItemDoubt> doubts)
    {
        var files = new Dictionary<string, (FlowOwnHeld? Before, FlowOwnHeld? After)>(StringComparer.Ordinal);
        var rows = new HashSet<string>(StringComparer.Ordinal);

        foreach (var told in parts.Select(part => part.Told))
        {
            // What a commit holds is weighed by git's id of it, and what a worktree holds by its SHA-256: a part that kept the
            // sides names the first by that too, so a file put back to what the commit held is told from one that differs.
            var kept = told.Sides.Where(sides => sides is { Rows: not true, Before: not null }).ToDictionary(sides => sides.Path, sides => sides.Before!, StringComparer.Ordinal);

            foreach (var path in told.Paths)
            {
                files[path.Path] = (
                    files.TryGetValue(path.Path, out var known) ? known.Before
                        : kept.TryGetValue(path.Path, out var side) ? new FlowOwnHeld(side.Digest, side.Executable, side.Link)
                        : path.Before,
                    path.After);
            }

            rows.UnionWith(told.Files.Where(file => file.Kind == FlowOwnFile.Rows).Select(file => file.Path));
        }

        return new ItemPaths(
            [
                .. files.Where(file => file.Value.Before != file.Value.After)
                    .Select(file => new ItemPath(file.Key, file.Value.Before is null ? CodeChanges.Added : file.Value.After is null ? CodeChanges.Removed : CodeChanges.Changed))
                    .Concat(rows.Where(path => !files.ContainsKey(path)).Select(path => new ItemPath(path, CodeChanges.Changed)))
                    .OrderBy(file => file.Path, StringComparer.Ordinal),
            ],
            [.. doubts, .. parts.SelectMany(part => DoubtsOf(part.Told).Select(doubt => new ItemDoubt(doubt.Path, doubt.Why, part.Fold, part.Agent)))]);
    }

    /// <summary>What <paramref name="told"/> could not tell of the names alone: a doubt of a path it weighed is of what changed in it, which no name asks.</summary>
    private static IEnumerable<FlowOwnDoubt> DoubtsOf(FlowOwnChanges told)
    {
        var weighed = told.Paths.Select(path => path.Path).ToHashSet(StringComparer.Ordinal);
        return told.Doubts.Where(doubt => doubt.Path is null || !weighed.Contains(doubt.Path));
    }
}
