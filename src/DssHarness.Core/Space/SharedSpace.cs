using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// What this tool keeps only to have it at hand: a checkout's codebase graph, which the next ask of it makes again, and the
/// remote workflows no run used for long, which a run that uses one again fetches again.
/// </summary>
/// <param name="workflows">Lists and prunes the workflows kept.</param>
/// <param name="fileSystem">Measures and removes the graph.</param>
public sealed class SharedSpace(IWorkflowCacheService workflows, IFileSystem fileSystem)
{
    /// <summary>The graph <paramref name="tree"/> keeps for itself; <see langword="null"/> where it keeps none.</summary>
    /// <param name="repository">The repository, as items name it.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="rules">What it is weighed by.</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    public SpaceItem? Graph(string repository, RepositoryTree tree, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(rules);

        var directory = Path.Combine(tree.Root, HarnessLayout.DirectoryName, HarnessLayout.CodebaseGraphDirectoryName);

        if (!fileSystem.IsDirectoryOrUnlooked(directory) || UnfollowedFiles.LinkOnTheWay(fileSystem, tree.Root, directory, itself: true) is not null)
        {
            return null;
        }

        var measure = rules.Measures.Of(fileSystem, directory, cancellationToken);

        return rules.Weighed(new SpaceItem(repository, SpaceKind.Graph, directory, $"the codebase graph of {tree.Name}", measure.Bytes, measure.LastWrittenUtc, SpaceStanding.Listed, "the next ask of it makes it again")
        {
            Unread = measure.Unread,
            Tree = tree.Root,
        });
    }

    /// <summary>
    /// Removes the graph <paramref name="item"/> is: moved aside whole and then removed, so a server that still answers from it finds
    /// all of it or none, and makes it again where it finds none.
    /// </summary>
    /// <param name="item">The item, as a listing gave it.</param>
    public SpaceRemoval RemoveGraph(SpaceItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (UnfollowedFiles.LinkOnTheWay(fileSystem, item.Tree, item.Path, itself: true) is { } link)
        {
            return new SpaceRemoval(item, Gone: false, $"a link stands on the way to it now, '{link}'");
        }

        try
        {
            var aside = RemovalAside.Of(item.Path);

            UnfollowedFiles.Move(fileSystem, item.Tree, item.Path, aside, replace: false);
            _ = BuildDirectoryRemoval.DeleteCounting(fileSystem, item.Tree, aside);
            return new SpaceRemoval(item, Gone: true, Why: null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new SpaceRemoval(item, Gone: false, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>The remote workflows kept that no run used for as long as <paramref name="rules"/> asks, as one item; <see langword="null"/> where there are none.</summary>
    /// <param name="rules">What they are weighed by.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">The cache could not be read.</exception>
    public async Task<SpaceItem?> WorkflowsAsync(SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var report = await workflows.ListAsync(cancellationToken).ConfigureAwait(false);
        var unused = report.Listed.Where(listed => Newest(listed) is var used && rules.Now - used >= rules.Unused).ToList();

        return unused.Count == 0
            ? null
            : new SpaceItem(
                string.Empty,
                SpaceKind.Cache,
                report.Directory,
                $"{ReportText.Counted(unused.Count, "remote workflow")} kept that no run used for {ReportText.Counted((int)rules.Unused.TotalDays, "day")}",
                unused.Sum(listed => listed.Bytes),
                unused.Max(Newest),
                SpaceStanding.Recommended,
                "a run that uses one again fetches it again");

        static DateTimeOffset Newest(WorkflowCacheListed listed) => listed.Entry.LastUsedAt > listed.Entry.FetchedAt ? listed.Entry.LastUsedAt : listed.Entry.FetchedAt;
    }

    /// <summary>Prunes the workflows <paramref name="item"/> is, each decided again as it goes.</summary>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="unusedDays">The days the listing asked.</param>
    /// <param name="cancellationToken">Stops the pruning before it begins.</param>
    public async Task<SpaceRemoval> PruneAsync(SpaceItem item, int unusedDays, CancellationToken cancellationToken)
    {
        var pruned = WorkflowCacheReports.Render(await workflows.PruneAsync(unusedDays, cancellationToken).ConfigureAwait(false), json: false);

        return pruned.Succeeded ? new SpaceRemoval(item, Gone: true, Why: null) : new SpaceRemoval(item, Gone: false, pruned.Message.TrimEnd('.'));
    }
}
