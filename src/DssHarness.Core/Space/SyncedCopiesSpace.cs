using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Space;

/// <summary>
/// The copies syncs made on this machine that no settings and no record name to it: each told by the marker a sync leaves in the
/// copy it makes, never by its folder's name, and removed by the one removal there is of a host's copy
/// (<see cref="LocalSyncTransport.RemoveCopyAsync"/>), which holds every run off it, leaves a folder a sync took over from somebody,
/// and takes the marker last.
/// </summary>
/// <param name="transport">Reads and removes them.</param>
/// <param name="fileSystem">Lists the folders.</param>
public sealed class SyncedCopiesSpace(LocalSyncTransport transport, IFileSystem fileSystem)
{
    /// <summary>Whether a sync's marker stands in <paramref name="directory"/>.</summary>
    /// <param name="directory">The folder.</param>
    public bool IsMarked(string directory) => fileSystem.IsFileOrUnlooked(HarnessLayout.SyncedCopyMarkerIn(directory));

    /// <summary>Each marked folder beside one of <paramref name="places"/>, where the copies one person's settings name mostly stand together; each parent is looked in once.</summary>
    /// <param name="places">The repositories and copies known.</param>
    /// <param name="comparer">How this machine compares paths.</param>
    /// <param name="unread">Said of a parent that cannot be listed.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    public IEnumerable<string> Beside(IEnumerable<string> places, StringComparer comparer, List<string> unread, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(unread);

        // The copies kept in a tree are that tree's own items.
        var parents = places
            .Select(Path.GetDirectoryName)
            .OfType<string>()
            .Where(parent => Path.GetFileName(parent) is not (HarnessLayout.LegsDirectoryName or HarnessLayout.MutationsDirectoryName))
            .Distinct(comparer)
            .ToList();

        foreach (var parent in parents)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<string> marked = [];

            try
            {
                marked.AddRange(fileSystem.EnumerateDirectories(parent).Where(directory => !fileSystem.IsLink(directory) && IsMarked(directory)));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                unread.Add($"'{parent}' could not be looked in for copies: {Output.ReportText.Sentence(ex.Message)}");
            }

            foreach (var directory in marked)
            {
                yield return directory;
            }
        }
    }

    /// <summary>What the marker in <paramref name="directory"/> says it was made from; <see langword="null"/> where it is no copy a sync made whole.</summary>
    /// <param name="directory">The folder.</param>
    public SyncedCopyOrigin? OriginOf(string directory)
    {
        if (!IsMarked(directory))
        {
            return null;
        }

        var (origin, tree, madeBy) = transport.MadeFrom(directory);

        return origin == CopyOrigin.Made ? new SyncedCopyOrigin(tree, madeBy) : null;
    }

    /// <summary>Removes the copy <paramref name="item"/> is, where its marker still says a sync made it and no run holds it.</summary>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    public async Task<SpaceRemoval> RemoveAsync(SpaceItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (fileSystem.IsLink(item.Path))
        {
            return new SpaceRemoval(item, Gone: false, "a link stands in its place now");
        }

        return OriginOf(item.Path) is null
            ? new SpaceRemoval(item, Gone: false, "no marker there says a sync made it any more")
            : (await transport.RemoveCopyAsync(item.Path, cancellationToken).ConfigureAwait(false)).As switch
            {
                CopyRemoval.Removed => new SpaceRemoval(item, Gone: true, Why: null),
                CopyRemoval.Absent => new SpaceRemoval(item, Gone: false, "it was not there any more"),
                _ => new SpaceRemoval(item, Gone: false, "no marker there says a sync made it any more"),
            };
    }
}

/// <summary>What a copy's marker says it was made from.</summary>
/// <param name="Tree">The tree, as the machine that synced it spells it; <see langword="null"/> where the marker names none.</param>
/// <param name="MadeBy">The machine that made it, by its name.</param>
public sealed record SyncedCopyOrigin(string? Tree, string? MadeBy);
