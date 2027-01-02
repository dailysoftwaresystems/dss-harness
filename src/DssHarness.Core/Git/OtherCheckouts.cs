using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The checkouts of other repositories that stand inside a tree without being part of it: a linked worktree of another one, and
/// one whose git directory is kept apart (<c>git clone --separate-git-dir</c>) - each told by a <c>.git</c> file that names a
/// git directory elsewhere. The one rule of it, for what a sync leaves behind, what a build's inputs leave out and what the
/// mirror of a tree names as one entry.
/// </summary>
/// <remarks>
/// Such a file is one an isolated work could write as well, to have its own changes taken for another repository's. So over a tree
/// such work writes, only two things are believed: what git listed there before the first of it began
/// (<see cref="GitDirectoryPins.KeepOthers"/>), and a git directory the work writes nothing of, whose record names this very
/// place back. A repository with a <c>.git</c> directory of its own is none: it is carried as a repository of its own.
/// </remarks>
internal static class OtherCheckouts
{
    /// <summary>The name of the directory a repository keeps its submodules' git directories in.</summary>
    private const string Modules = "modules";

    /// <summary>
    /// Whether <paramref name="nested"/> is the checkout of another repository. Whether the tree's index holds an entry at it or
    /// below it is the caller's to ask: there it is the tree's, whatever stands in it.
    /// </summary>
    /// <param name="fileSystem">Looks at the git directory it names, and runs nothing.</param>
    /// <param name="pins">What the live launches' work writes, and what stood there before it; null where nothing is pinned.</param>
    /// <param name="root">The tree's root, whole.</param>
    /// <param name="common">The common git directory of the tree's own repository, whole, or nothing where it is not known.</param>
    /// <param name="nested">The checkout, its git directory the one its <c>.git</c> file names.</param>
    /// <exception cref="IOException">What it names could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static bool Is(IFileSystem fileSystem, GitDirectoryPins? pins, string root, string common, NestedRepository nested)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(nested);

        if (pins?.OthersOf(root) is { } before && before.TryGetValue(From(root, nested.WorkTree), out var named) && PathContainment.AreSame(named, nested.GitDirectory, PathCase.Compared))
        {
            // It was one before the work began, and where a link of the work's leads now is not looked at.
            return nested.IsUnlooked(fileSystem, pins) || Apart(fileSystem, pins, common, nested);
        }

        // Whatever stands in the tree of an agent, its work may have made, pinned now or not: it began with none.
        if (pins?.Covers(root) != true && AgentRepositoryMark.OfMet(fileSystem, root) is null)
        {
            return Apart(fileSystem, pins, common, nested);
        }

        // A name on another machine is not so much as looked at: the work chose it, and the look would have the system sign in there.
        return !nested.IsUnlooked(fileSystem, pins) && !NestedRepository.IsOnAnotherShare(nested.GitDirectory, root)
            && Apart(fileSystem, pins, common, nested)
            && NestedRepository.SharedBy(nested.GitDirectory) != nested.GitDirectory
            && fileSystem.ResolveLinks(nested.GitDirectory) is var real
            && !PathContainment.IsBelow(fileSystem.ResolveLinks(root), real, PathCase.Compared)
            && !GitDirectoryPins.WorkWritesOf(pins, real);
    }

    /// <summary>The path of <paramref name="directory"/> from <paramref name="root"/>, its names parted by <c>/</c>.</summary>
    private static string From(string root, string directory) => PathContainment.Forward(Path.GetRelativePath(root, directory));

    /// <summary>
    /// Those of <paramref name="listed"/>, the paths git lists in the tree at <paramref name="root"/>, that are checkouts of other
    /// repositories, each by its path from there with the git directory its <c>.git</c> file names: asked before any work writes the tree.
    /// </summary>
    /// <param name="fileSystem">Looks at each, through no link.</param>
    /// <param name="root">The tree's root, whole.</param>
    /// <param name="common">The common git directory of the tree's own repository, whole.</param>
    /// <param name="listed">The untracked paths, a repository of its own with a separator after it, as git lists one.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    public static async Task<IReadOnlyDictionary<string, string>> AmongAsync(IFileSystem fileSystem, string root, string common, IReadOnlyList<GitName> listed, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, string>(PathCase.Comparer);

        foreach (var path in GitName.PathsOf(listed).Where(path => path.EndsWith('/')))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var whole = Path.Combine(root, path.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));

            try
            {
                if (fileSystem.KindOf(Path.Combine(whole, GitFile.Name)) == PathKind.File
                    && UnfollowedFiles.LinkOnTheWay(fileSystem, root, whole, itself: true) is null
                    && await NestedRepository.AtAsync(fileSystem, whole, cancellationToken).ConfigureAwait(false) is var nested
                    && Apart(fileSystem, pins: null, common, nested))
                {
                    found[From(root, whole)] = nested.GitDirectory;
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // One that cannot be looked at is none that is known: what it holds is then the tree's, and nothing is missed.
            }
        }

        return found;
    }

    /// <summary>
    /// Whether its git directory is one that stands elsewhere: another repository's record of a worktree that names this very place,
    /// or a repository's own that is neither the tree's, <paramref name="common"/>, nor a submodule's, which a git directory keeps among its modules.
    /// </summary>
    private static bool Apart(IFileSystem fileSystem, GitDirectoryPins? pins, string common, NestedRepository nested)
    {
        var directory = nested.GitDirectory;

        if (!nested.IsNamedByAFile || !IsGitDirectory(fileSystem, directory))
        {
            return false;
        }

        if (NestedRepository.SharedBy(directory) != directory)
        {
            return nested.IsNamedBack(fileSystem, pins);
        }

        if (common.Length > 0 && PathCase.In(fileSystem, nested.WorkTree).Equals(fileSystem.ResolveLinks(directory), fileSystem.ResolveLinks(common)))
        {
            return false;
        }

        for (var at = Path.GetDirectoryName(directory); at is not null; at = Path.GetDirectoryName(at))
        {
            if (Path.GetFileName(at) == Modules && Path.GetDirectoryName(at) is { } keeper && IsGitDirectory(fileSystem, keeper))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsGitDirectory(IFileSystem fileSystem, string directory)
        => fileSystem.StandsAtNameOrUnlooked(Path.Combine(directory, "HEAD"))
            && (fileSystem.IsDirectoryOrUnlooked(Path.Combine(directory, "objects")) || fileSystem.IsFileOrUnlooked(Path.Combine(directory, "commondir")));
}
