using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Git;

/// <summary>
/// Whether a git directory keeps to itself and to its work tree, asked before a git of this tool's own writes there: git follows every link it meets in its own directory, and
/// takes the work tree its configuration names, so either has it write outside.
/// </summary>
internal static class GitOwnReach
{
    /// <summary>
    /// The first link in <paramref name="gitDirectory"/>, at any depth, each met as itself and none followed; null where it holds none. Its hooks are passed over: a template may
    /// link them, git only reads them, and this tool's own git runs none. So are the git directories it keeps of its submodules, each asked of as the one it is where git is run in
    /// that submodule: a look is as long as one repository, however many submodules there are. The links this tool's own mirror of the tree holds in its place there
    /// (<see cref="GitMirrors.PlaceName"/>) are known by where each stands and what it says (<see cref="TreeMirror.Holds"/>), none of which leads out of the place; any other in it is a link as
    /// one beside it is, for what an isolated process writes may make one there.
    /// </summary>
    /// <param name="fileSystem">The file system it is on.</param>
    /// <param name="gitDirectory">The git directory, whole.</param>
    /// <exception cref="IOException">It, or a directory in it, could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, or a directory in it.</exception>
    public static string? LinkIn(IFileSystem fileSystem, string gitDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var steps = HeldDirectory.Walk(
            fileSystem.Hold(gitDirectory, gitDirectory, make: false),
            static (entry, relative) => relative.Length > 0 || entry.Name is not ("hooks" or "modules"),
            CancellationToken.None);

        // A mirror was made by the git directory as it was pinned, which is its real path, and is looked at here by the one the copy is named by.
        var real = new Lazy<string>(() => fileSystem.ResolveLinks(gitDirectory));

        foreach (var step in steps)
        {
            if (step is { Kind: HeldWalkKind.Met, Relative.Length: 0, Entry.Name: "hooks" })
            {
                continue;
            }

            if (step is { Kind: HeldWalkKind.Met, Entry.Kind: PathKind.Link } && IsAMirrorsOwn(fileSystem, gitDirectory, real, step))
            {
                continue;
            }

            if (step is { Kind: HeldWalkKind.Met, Entry.Kind: PathKind.Link } or { Kind: HeldWalkKind.Fell, Why: LinkOnTheWayException })
            {
                return Path.Combine(gitDirectory, step.Relative, step.Entry.Said);
            }

            // One gone since it was listed holds nothing; what may not be read may hold a link.
            if (step is { Kind: HeldWalkKind.Fell or HeldWalkKind.Unread, Why: { } why } and not { Why: DirectoryNotFoundException })
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(why);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the link <paramref name="step"/> met is one this tool's mirror of a tree holds: of the tree whose git directory this is, or of a linked worktree of it, whose git
    /// directory is among its <c>worktrees</c>.
    /// </summary>
    private static bool IsAMirrorsOwn(IFileSystem fileSystem, string gitDirectory, Lazy<string> real, HeldWalkStep step)
    {
        var way = PathContainment.Forward(step.Relative).Split('/');
        var at = way is [GitMirrors.PlaceName, ..] ? 1 : way is ["worktrees", _, GitMirrors.PlaceName, ..] ? 3 : 0;

        if (at == 0)
        {
            return false;
        }

        var place = Path.Join(way[..at]);

        return TreeMirror.Holds(
            [Path.Join(gitDirectory, place), Path.Join(real.Value, place)],
            string.Join('/', way[at..]),
            step.Entry.Name,
            step.Directory.LinkOf(step.Entry.Name),
            within => fileSystem.Hold(gitDirectory, Path.Join(gitDirectory, place, within), make: false));
    }

    /// <summary>
    /// The configuration file of <paramref name="gitDirectory"/> that names another place than <paramref name="workTree"/> as its work tree (<c>core.worktree</c>), and the place as
    /// it names it; null where none does. Read from the two files git takes that setting from, each through the links it is by, as git reads it, and not from what they include; every one set
    /// is asked, not the last alone. A file git reads nothing of names none: git refuses it itself.
    /// </summary>
    /// <param name="fileSystem">The file system it is on.</param>
    /// <param name="gitDirectory">The git directory, whole.</param>
    /// <param name="workTree">The work tree it is to have, whole.</param>
    /// <exception cref="UntoldPathException">Where the place leads cannot be told past another, which is named.</exception>
    /// <exception cref="IOException">A file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    public static (string File, string Named)? WorkTreeElsewhere(IFileSystem fileSystem, string gitDirectory, string workTree)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        foreach (var file in new[] { "config", "config.worktree" }.Select(name => Path.Combine(gitDirectory, name)))
        {
            var led = fileSystem.KindOf(file) == PathKind.Link ? fileSystem.ResolveLinks(file) : file;

            if (fileSystem.KindOf(led) != PathKind.File)
            {
                continue;
            }

            foreach (var entry in Read(fileSystem, Path.GetDirectoryName(led)!, led).Where(static entry => entry is { Section: "core", Subsection: null, Key: "worktree" }))
            {
                if (!AgentIsolation.Names(fileSystem, gitDirectory, entry.Value ?? string.Empty, workTree))
                {
                    return (file, entry.Value ?? string.Empty);
                }
            }
        }

        return null;
    }

    /// <summary>What <paramref name="file"/> sets; nothing where git would refuse it.</summary>
    private static IReadOnlyList<GitConfigEntry> Read(IFileSystem fileSystem, string directory, string file)
    {
        using var opened = UnfollowedFiles.OpenRead(fileSystem, directory, file);
        using var bytes = new MemoryStream();
        opened.CopyTo(bytes);

        try
        {
            return GitConfigText.ReadBytes(bytes.ToArray());
        }
        catch (FormatException)
        {
            return [];
        }
    }
}
