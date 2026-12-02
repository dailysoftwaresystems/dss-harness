using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Git;

/// <summary>
/// The git directories of each tree an isolated agent works over, as git named them before the agent's launch: every later
/// git of this tool's own in that tree's root runs with them given (<c>GIT_DIR</c>, <c>GIT_COMMON_DIR</c>,
/// <c>GIT_WORK_TREE</c>), never with what the tree's own files say then - a worktree's <c>.git</c> file, a linked
/// worktree's <c>commondir</c> and <c>gitdir</c> - so a redirection written into any of them by a command leads nowhere.
/// Held for this process's life; the isolation seals those files too, so a later process reads them as they were.
/// </summary>
/// <remarks>
/// Given in the root alone (<see cref="Of"/>): in a directory below the tree, git finds the repository as it would - the
/// tree's own, or another made there (<see cref="Above"/> says which, for a question to be asked over the tree's mirror).
/// </remarks>
public sealed class GitDirectoryPins
{
    private readonly ConcurrentDictionary<string, GitDirectoryPin> _pins = new(StringComparer.Ordinal);

    /// <summary>Pins <paramref name="tree"/>'s git directories as git named them.</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    /// <param name="gitDirectory">Its own git directory.</param>
    /// <param name="commonDirectory">The common directory it shares.</param>
    /// <param name="hidden">The places the launch's isolation hides, for the mirror made of the tree to leave a link into them out of (<see cref="FileSystem.TreeMirror"/>); none where left out.</param>
    public void Pin(string tree, string gitDirectory, string commonDirectory, IReadOnlyList<IsolatedPath>? hidden = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(commonDirectory);

        _pins[Key(tree)] = new GitDirectoryPin(Key(tree), gitDirectory, commonDirectory) { Hidden = hidden ?? [] };
    }

    /// <summary>The pin of the tree whose root is <paramref name="directory"/>; null where none is pinned there.</summary>
    /// <param name="directory">The directory git is run in.</param>
    public GitDirectoryPin? Of(string directory)
        => string.IsNullOrWhiteSpace(directory) ? null : _pins.GetValueOrDefault(Key(directory));

    /// <summary>
    /// The pin of the tree a question in <paramref name="directory"/> asks about: the tree whose root it is, or, where it is
    /// below one, the deepest such - unless a repository of its own stands between, a <c>.git</c> in <paramref name="directory"/>
    /// or in any directory below that tree on the way up to it, which git asked there would find first. Null where none is.
    /// </summary>
    /// <param name="directory">The directory the question is asked in.</param>
    /// <param name="fileSystem">Says whether a <c>.git</c> stands in a directory.</param>
    public GitDirectoryPin? Above(string directory, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        var key = Key(directory);

        if (_pins.TryGetValue(key, out var exact))
        {
            return exact;
        }

        GitDirectoryPin? below = null;

        foreach (var pin in _pins.Values)
        {
            if (key.StartsWith(pin.Tree + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && (below is null || pin.Tree.Length > below.Tree.Length))
            {
                below = pin;
            }
        }

        // A repository of its own between the tree and the directory ends the tree: the agent's trees are made below a main
        // checkout of their own, and a question there is not a question about the checkout.
        return below is not null && !RepositoryOfItsOwnBelow(below.Tree, key, fileSystem) ? below : null;
    }

    /// <summary>
    /// Whether a <c>.git</c> stands in <paramref name="below"/> or in any directory below <paramref name="tree"/> on the way
    /// up from it to the tree.
    /// </summary>
    private static bool RepositoryOfItsOwnBelow(string tree, string below, IFileSystem fileSystem)
    {
        for (var at = below; at.Length > tree.Length; at = Path.GetDirectoryName(at) ?? tree)
        {
            var git = Path.Combine(at, ".git");

            if (fileSystem.DirectoryExists(git) || fileSystem.FileExists(git))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A directory as the pins are kept by: whole, with no separator at its end.</summary>
    private static string Key(string directory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
}

/// <summary>One tree's git directories, pinned (<see cref="GitDirectoryPins"/>).</summary>
/// <param name="Tree">The tree's root.</param>
/// <param name="GitDirectory">Its own git directory.</param>
/// <param name="CommonDirectory">The common directory it shares.</param>
public sealed record GitDirectoryPin(string Tree, string GitDirectory, string CommonDirectory)
{
    /// <summary>The places the isolation of the launch that pinned the tree hides: a mirror of the tree leaves a link into one out (<see cref="FileSystem.TreeMirror"/>).</summary>
    public IReadOnlyList<IsolatedPath> Hidden { get; init; } = [];
}
