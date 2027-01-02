using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// The copies of a tree kept in it - its legs' in <c>.legs</c>, its sweeps' in <c>.m</c> -, each removed by the one removal there is
/// of copies kept in a tree (<see cref="LocalSyncTransport.RemoveInSlotAsync"/>), by the family's own claims.
/// </summary>
/// <param name="transport">Lists and removes them.</param>
/// <param name="runLock">Says which run holds a leg's copy.</param>
/// <param name="fileSystem">Reads the sweeps' claims, and dates a copy.</param>
/// <param name="loss">Says what work a repository in what was built in one holds.</param>
/// <param name="output">Where a claim's release is said.</param>
/// <param name="identity">Tells whether the process that claimed a copy still runs.</param>
public sealed class KeptCopiesSpace(LocalSyncTransport transport, RunLock runLock, IFileSystem fileSystem, RepositoryLoss loss, IHarnessOutput output, IProcessIdentity identity)
{
    /// <summary>Each copy kept in <paramref name="tree"/>.</summary>
    /// <param name="layout">The repository whose lock holds the copies.</param>
    /// <param name="repository">The repository, as items name it.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <param name="only">Which variants' copies are looked at, by the key their names begin with (<see cref="Build.VariantKey.CopyKey"/>); every one where left out.</param>
    /// <exception cref="IOException">A slot of the tree could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public async Task<IReadOnlyList<SpaceItem>> FindAsync(HarnessLayout layout, string repository, RepositoryTree tree, SpaceRules rules, CancellationToken cancellationToken, Func<string, bool>? only = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(rules);

        var items = new List<SpaceItem>();

        foreach (var kind in new[] { SpaceKind.LegCopy, SpaceKind.MutationWorker })
        {
            var claims = ClaimsOf(kind, layout);

            foreach (var copy in await transport.ListInSlotAsync(tree.Root, SlotOf(kind), name => claims.Names(name) && only?.Invoke(name[..Build.VariantKey.CopyKeyLength]) != false, cancellationToken).ConfigureAwait(false))
            {
                // A folder under a copy's name that no sync made is somebody's.
                if (copy.Origin != CopyOrigin.Made)
                {
                    continue;
                }

                var held = Holding(claims, copy) ?? await BuiltAsync(copy.Path, rules.Measures, cancellationToken).ConfigureAwait(false);
                var item = new SpaceItem(
                    repository,
                    kind,
                    copy.Path,
                    kind == SpaceKind.LegCopy ? $"a leg's copy of {tree.Name}" : $"a mutation worker of {tree.Name}",
                    copy.Bytes,
                    LastUsed(copy.Path),
                    SpaceStanding.InUse,
                    held ?? (kind == SpaceKind.LegCopy ? "the next run of the leg makes it again" : "the next sweep makes it again"))
                {
                    Unread = copy.Unmeasured is null ? null : "its files could not be counted",
                    Tree = tree.Root,
                };

                items.Add(held is null ? rules.Weighed(item) : item);
            }
        }

        return items;
    }

    /// <summary>Removes the copy <paramref name="item"/> is, and no other of its slot, where nothing holds it still.</summary>
    /// <param name="layout">The repository whose lock holds the copies.</param>
    /// <param name="tree">The tree that keeps it.</param>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="cancellationToken">Stops the removal before it begins.</param>
    public async Task<SpaceRemoval> RemoveAsync(HarnessLayout layout, string tree, SpaceItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (UnfollowedFiles.LinkOnTheWay(fileSystem, tree, item.Path, itself: true) is { } link)
        {
            return new SpaceRemoval(item, Gone: false, $"a link stands on the way to it now, '{link}'");
        }

        if (await BuiltAsync(item.Path, new FolderMeasures(), cancellationToken).ConfigureAwait(false) is { } held)
        {
            return new SpaceRemoval(item, Gone: false, held);
        }

        var removal = await transport
            .RemoveInSlotAsync(tree, SlotOf(item.Kind), OfOne(ClaimsOf(item.Kind, layout), Path.GetFileName(item.Path)), measureOnly: false, cancellationToken)
            .ConfigureAwait(false);

        return removal.Left.Count > 0 ? new SpaceRemoval(item, Gone: false, removal.Left[0].Told().TrimEnd('.'))
            : removal.Removed.Count > 0 ? new SpaceRemoval(item, Gone: true, Why: null)
            : new SpaceRemoval(item, Gone: false, "it was not there any more");
    }

    /// <summary>What work would go with what was built in the copy, all else in it being the tree's own files; <see langword="null"/> where none would.</summary>
    private async Task<string?> BuiltAsync(string copy, FolderMeasures measures, CancellationToken cancellationToken)
        => Path.Combine(copy, Build.VariantKey.BuildRootName) is var build && fileSystem.IsDirectoryOrUnlooked(build) ? await loss.HeldInAsync(build, copy, measures, cancellationToken).ConfigureAwait(false) : null;

    private static string SlotOf(SpaceKind kind) => kind == SpaceKind.LegCopy ? HarnessLayout.LegsDirectoryName : HarnessLayout.MutationsDirectoryName;

    private ICopyClaims ClaimsOf(SpaceKind kind, HarnessLayout layout)
        => kind == SpaceKind.LegCopy ? LegCopies.Claims(runLock, layout, FreeDiskService.CommandName) : MutationWorkers.CopyClaims(fileSystem, output, identity);

    /// <summary>What holds the copy, or why that is not told; <see langword="null"/> where nothing does.</summary>
    private static string? Holding(ICopyClaims claims, HostCopyFound copy)
    {
        try
        {
            return claims.Keeping(copy)?.Told().TrimEnd('.');
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return $"whether a run holds it is not told: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>When a sync or a build last wrote in the copy, as its own top folder and its builds say; walked no deeper, for its files were counted already.</summary>
    private DateTimeOffset? LastUsed(string copy)
    {
        try
        {
            var build = Path.Combine(copy, Build.VariantKey.BuildRootName);
            var marker = HarnessLayout.SyncedCopyMarkerIn(copy);
            var newest = fileSystem.DirectoryLastWriteTimeUtc(copy);

            foreach (var written in (string[])[.. fileSystem.IsFileOrUnlooked(marker) ? [marker] : Array.Empty<string>(), .. fileSystem.IsDirectoryOrUnlooked(build)
                ? fileSystem.EnumerateDirectories(build).Select(directory => Path.Combine(directory, Build.BuildRecord.FileName)).Where(fileSystem.IsFileOrUnlooked)
                : []])
            {
                newest = newest >= fileSystem.LastWriteTimeUtc(written) ? newest : fileSystem.LastWriteTimeUtc(written);
            }

            return new DateTimeOffset(newest, TimeSpan.Zero);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    private static ICopyClaims OfOne(ICopyClaims claims, string name) => claims is ILockedCopyClaims locked ? new OneLocked(locked, name) : new One(claims, name);

    /// <summary>A family's claims, asked of the one copy named: every other of its slot is none of the removal's.</summary>
    private class One(ICopyClaims claims, string name) : ICopyClaims
    {
        public KeptCopy Copy => claims.Copy;

        public bool Names(string other) => string.Equals(other, name, StringComparison.Ordinal) && claims.Names(other);

        public string SaidHeld(string holder) => claims.SaidHeld(holder);

        public WorkerLeft? Keeping(HostCopyFound copy) => claims.Keeping(copy);

        public void Forget(string copy) => claims.Forget(copy);
    }

    private sealed class OneLocked(ILockedCopyClaims claims, string name) : One(claims, name), ILockedCopyClaims
    {
        public IReadOnlyList<WorkerLeft?> KeepingEach(IReadOnlyList<HostCopyFound> copies, Action<int>? whileFree) => claims.KeepingEach(copies, whileFree);
    }
}
