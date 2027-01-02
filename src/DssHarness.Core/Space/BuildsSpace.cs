using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// The build directories the legs of a tree left in its <c>build</c> folder, each told by the record a build of this tool writes
/// in it, and removed as every removal of one is (<see cref="BuildDirectoryRemoval"/>).
/// </summary>
/// <param name="fileSystem">Lists and measures them.</param>
/// <param name="runLock">Says who holds one.</param>
/// <param name="loss">Says what work a repository in one holds.</param>
/// <param name="clock">Dates the note its tree's next build reads.</param>
public sealed class BuildsSpace(IFileSystem fileSystem, RunLock runLock, RepositoryLoss loss, TimeProvider clock)
{
    private readonly BuildDirectoryRemoval _removal = new(runLock, fileSystem);

    /// <summary>Each build <paramref name="tree"/> keeps.</summary>
    /// <param name="layout">The repository whose lock holds the tree's builds.</param>
    /// <param name="repository">The repository, as items name it.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <param name="only">Which variants' builds are looked at, by their directories' names; every one where left out.</param>
    /// <exception cref="IOException">The folder of the builds could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public async Task<IReadOnlyList<SpaceItem>> FindAsync(HarnessLayout layout, string repository, RepositoryTree tree, SpaceRules rules, CancellationToken cancellationToken, Func<string, bool>? only = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(rules);

        var items = new List<SpaceItem>();

        foreach (var directory in In(tree, only))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var measure = rules.Measures.Of(fileSystem, directory, cancellationToken);
            var held = Holding(layout, tree.Root, directory) ?? await loss.HeldInAsync(directory, tree.Root, rules.Measures, cancellationToken).ConfigureAwait(false);
            var item = new SpaceItem(
                repository,
                SpaceKind.Build,
                directory,
                What(directory, tree),
                measure.Bytes,
                measure.LastWrittenUtc,
                SpaceStanding.InUse,
                held ?? "the next build makes it again")
            {
                Unread = measure.Unread,
                Tree = tree.Root,
            };

            items.Add(held is null ? rules.Weighed(item) : item);
        }

        return items;
    }

    /// <summary>
    /// Each build <paramref name="tree"/> keeps of the variants <paramref name="only"/> tells that began no later than <paramref name="before"/>, with the size its last
    /// finished build recorded (<see cref="BuildRecord.BytesIn"/>): what is told after every run of legs, so no build is walked for it, nor looked through for what it holds.
    /// </summary>
    /// <param name="repository">The repository, as items name it.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="only">Which variants' builds, by their directories' names.</param>
    /// <param name="before">When the last build of one began, at the latest.</param>
    /// <param name="why">Why each is told.</param>
    /// <exception cref="IOException">The folder of the builds, or a record in it, could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public IReadOnlyList<SpaceItem> Recorded(string repository, RepositoryTree tree, Func<string, bool> only, DateTimeOffset before, string why)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(only);

        return [.. In(tree, only)
            .Select(directory => (Directory: directory, Began: new DateTimeOffset(fileSystem.LastWriteTimeUtc(Path.Combine(directory, BuildRecord.FileName)), TimeSpan.Zero)))
            .Where(build => build.Began <= before)
            .Select(build => new SpaceItem(repository, SpaceKind.Build, build.Directory, What(build.Directory, tree), BuildRecord.BytesIn(fileSystem, build.Directory), build.Began, SpaceStanding.Listed, why) { Tree = tree.Root })];
    }

    private static string What(string directory, RepositoryTree tree) => $"build {Path.GetFileName(directory)} of {tree.Name}";

    /// <summary>The directories of the builds <paramref name="tree"/> keeps: what a removal left aside, a link, and a folder no build of this tool recorded are none of its.</summary>
    private IEnumerable<string> In(RepositoryTree tree, Func<string, bool>? only)
    {
        var root = Path.Combine(tree.Root, VariantKey.BuildRootName);

        return !fileSystem.IsDirectoryOrUnlooked(root) || UnfollowedFiles.LinkOnTheWay(fileSystem, tree.Root, root, itself: true) is not null
            ? []
            : fileSystem.EnumerateDirectories(root)
                .Order(StringComparer.Ordinal)
                .Where(directory => RemovalAside.Was(Path.GetFileName(directory)) is null
                    && only?.Invoke(Path.GetFileName(directory)) != false
                    && !fileSystem.IsLink(directory)
                    && fileSystem.IsFileOrUnlooked(Path.Combine(directory, BuildRecord.FileName)));
    }

    /// <summary>Removes the build <paramref name="item"/> is, where nothing holds it still and no work would go with it, and leaves its tree's next build the note of why it starts from nothing.</summary>
    /// <param name="layout">The repository whose lock holds the tree's builds.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="why">Why it goes, as the next build of it says: <c>as 'free-disk' was asked to</c>.</param>
    /// <param name="cancellationToken">Stops the removal before it begins.</param>
    public async Task<SpaceRemoval> RemoveAsync(HarnessLayout layout, string tree, SpaceItem item, string why, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (UnfollowedFiles.LinkOnTheWay(fileSystem, tree, item.Path, itself: true) is { } link)
        {
            return new SpaceRemoval(item, Gone: false, $"a link stands on the way to it now, '{link}'");
        }

        if ((Holding(layout, tree, item.Path) ?? await loss.HeldInAsync(item.Path, tree, new FolderMeasures(), cancellationToken).ConfigureAwait(false)) is { } held)
        {
            return new SpaceRemoval(item, Gone: false, held);
        }

        var variant = Path.GetFileName(item.Path);
        var removed = _removal.Remove(layout, tree, item.Path, PlacedLeg.BuildLock(HostId.Local, tree, variant, RunId.New(), FreeDiskService.CommandName));

        if (removed.Moved)
        {
            try
            {
                ReclaimedBuildNote.Write(fileSystem, item.Path, $"its build directory was removed {IdleBuilds.Said(clock.GetUtcNow().UtcDateTime)}, {why}");
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The build is gone all the same: its next one starts from nothing without saying why.
            }
        }

        // A place that could not be told ends the command, as it ends every other's removal.
        if (removed.Met is { SourceException: var met } raised && !KnownCauses.FileFailure(met) && !KnownCauses.Answerable(met))
        {
            raised.Throw();
        }

        return removed switch
        {
            { DirectoryGone: true, Met: null } => new SpaceRemoval(item, Gone: true, Why: null),
            { HeldBy: { } holder } => new SpaceRemoval(item, Gone: false, $"a run holds it: {holder}"),
            { Met.SourceException: var failure } => new SpaceRemoval(item, Gone: false, string.Join("; ", removed.PartWay(item.Path, "the next removal of that build").Prepend(failure.Message.TrimEnd('.')))),
            _ => new SpaceRemoval(item, Gone: false, "it was not there any more"),
        };
    }

    /// <summary>Finishes each removal of a build of <paramref name="tree"/> that was cut off: what it had moved aside, and no process still removes.</summary>
    /// <param name="repository">The repository, as items name it.</param>
    /// <param name="tree">The tree.</param>
    /// <exception cref="IOException">The folder of the builds could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public IReadOnlyList<SpaceRemoval> FinishCutOff(string repository, RepositoryTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var root = Path.Combine(tree.Root, VariantKey.BuildRootName);

        if (!fileSystem.IsDirectoryOrUnlooked(root) || UnfollowedFiles.LinkOnTheWay(fileSystem, tree.Root, root, itself: true) is not null)
        {
            return [];
        }

        var finished = new List<SpaceRemoval>();

        foreach (var was in fileSystem.EnumerateDirectories(root).Select(directory => RemovalAside.Was(Path.GetFileName(directory))).OfType<string>().Distinct(StringComparer.Ordinal).ToList())
        {
            foreach (var aside in _removal.LeftAside(Path.Combine(root, was)))
            {
                var item = new SpaceItem(repository, SpaceKind.Build, aside, $"what a removal of build {was} of {tree.Name} left when it was cut off", null, null, SpaceStanding.Recommended, string.Empty) { Tree = tree.Root };

                try
                {
                    finished.Add(new SpaceRemoval(item with { Bytes = BuildDirectoryRemoval.DeleteCounting(fileSystem, tree.Root, aside) }, Gone: true, Why: null));
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    finished.Add(new SpaceRemoval(item, Gone: false, ex.Message.TrimEnd('.')));
                }
            }
        }

        return finished;
    }

    /// <summary>What holds the build, or why that is not told; <see langword="null"/> where nothing does.</summary>
    private string? Holding(HarnessLayout layout, string tree, string directory)
    {
        try
        {
            return BuildHolders.Of(runLock, layout, tree, directory, FreeDiskService.CommandName);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return $"whether a run holds it is not told: {ex.Message.TrimEnd('.')}";
        }
    }
}
