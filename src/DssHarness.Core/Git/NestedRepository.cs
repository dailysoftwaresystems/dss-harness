using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Git;

/// <summary>
/// A repository whose work tree is inside another's, as a submodule's is, and as an agent can make one in the tree it
/// writes. Where its git directory is, is read from its own files, and what it holds is listed by the git of the tree it
/// is in, over its index and its ignore rules, and none of its configuration.
/// </summary>
/// <param name="WorkTree">Its work tree, whole.</param>
/// <param name="GitDirectory">Its git directory, whole.</param>
/// <remarks>
/// Its configuration is whoever's wrote it, and its own git runs what that names. Measured with git 2.56: asked to list its
/// files, the git of one whose index lacked an object started the program its configuration fetches with, and listed
/// whatever directory <c>core.worktree</c> named.
/// </remarks>
public sealed record NestedRepository(string WorkTree, string GitDirectory)
{
    /// <summary>The index of its work tree, which need not be there.</summary>
    public string Index { get; init; } = Path.Combine(GitDirectory, "index");

    /// <summary>
    /// The files that say what it ignores besides the <c>.gitignore</c> files of its work tree, which outrank them, as each
    /// does the one before it. Each has to be there.
    /// </summary>
    public IReadOnlyList<string> Excludes { get; init; } = [];

    /// <summary>The setting that says how a repository names its objects, in its own configuration alone.</summary>
    private static readonly Regex NamesObjects = LinearRegex.Compile(@"(?m)^[ \t]*objectformat[ \t]*=[ \t]*""?(?<format>\w+)", RegexOptions.IgnoreCase);

    /// <summary>
    /// How it names its objects, as its configuration says: what each entry of an index holds, and git reads another's as
    /// its own repository's. Measured with git 2.56: the git of one that names them by SHA-1 listed names out of nothing
    /// from the index of one that does by SHA-256, and said nothing of it.
    /// </summary>
    /// <param name="fileSystem">Reads its configuration, and runs nothing it names.</param>
    /// <exception cref="IOException">Its configuration could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public string NamesObjectsBy(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var configuration = Path.Combine(SharedBy(GitDirectory), "config");

        return fileSystem.IsFileOrUnlooked(configuration) && NamesObjects.Match(fileSystem.ReadAllText(configuration)) is { Success: true } named
            ? named.Groups["format"].Value.ToLowerInvariant()
            : "sha1";
    }

    /// <summary>The name of the directory a repository keeps the git directories of its linked worktrees in.</summary>
    private const string Worktrees = "worktrees";

    /// <summary>
    /// The repository whose work tree <paramref name="directory"/> is: its git directory is the one its <c>.git</c> file
    /// names, and otherwise what is at its <c>.git</c>.
    /// </summary>
    /// <param name="fileSystem">Reads the file, never through a link.</param>
    /// <param name="directory">A directory that holds a <c>.git</c> of its own.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">Its <c>.git</c> file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static async Task<NestedRepository> AtAsync(IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
        => new(directory, await GitFile.NamedAsync(fileSystem, directory, cancellationToken).ConfigureAwait(false) ?? Path.Combine(directory, GitFile.Name));

    /// <summary>
    /// Whether git finds a repository of its own at <paramref name="directory"/>, which holds a <c>.git</c>: not where that is
    /// a file naming none, or one that is not there, nor a directory that is no git directory - from each of which git goes on
    /// upwards and answers for the repository around it.
    /// </summary>
    /// <param name="git">Asked of the git directory alone, running nothing its configuration names.</param>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">Its <c>.git</c> could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    internal static async Task<bool> IsAtAsync(IGitClient git, IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
    {
        var at = Path.Combine(directory, GitFile.Name);

        if (fileSystem.KindOf(at) == PathKind.File
            && (await GitFile.NamedAsync(fileSystem, directory, cancellationToken).ConfigureAwait(false) is not { } named || !fileSystem.StandsAtNameOrUnlooked(named)))
        {
            return false;
        }

        return await git.ResolveGitDirectoryAsync(directory, at, cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>
    /// The directory below <paramref name="root"/> that <paramref name="path"/> lies in and that holds a <c>.git</c> of its own -
    /// a file, a directory or anything else of that name, no link followed: another repository, or another worktree, whose files
    /// are none of the tree's at <paramref name="root"/>, whatever a listing of its git names. The outermost, by its path from
    /// there; null where there is none, or but the submodule whose files the caller handles, and what that one is in. Looked for on the disk alone.
    /// </summary>
    /// <param name="fileSystem">Looks.</param>
    /// <param name="root">The tree's root, whole.</param>
    /// <param name="path">A path from it, its names parted by <c>/</c>.</param>
    /// <param name="submodule">The submodule whose files are handled as the tree's own, by its path from the root; null for none.</param>
    public static string? Above(IFileSystem fileSystem, string root, string path, string? submodule)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(path);

        for (var at = path.IndexOf('/'); at > 0; at = path.IndexOf('/', at + 1))
        {
            var directory = path[..at];

            if (submodule is not null && (submodule == directory || submodule.StartsWith(directory + "/", StringComparison.Ordinal)))
            {
                continue;
            }

            if (fileSystem.StandsAtNameOrUnlooked(Path.Combine(root, directory, GitFile.Name)))
            {
                return directory;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether this is a linked worktree of the repository whose common git directory is <paramref name="common"/>: another tree
    /// of that one, no repository standing in it - told by its own <c>.git</c> file and the repository's record of it, which
    /// names this very place back, no git asked: a file that names a record that is not there, or another's, is no worktree's
    /// to git either. The one rule of it, for what a build's inputs leave out and what a sync does.
    /// </summary>
    /// <param name="fileSystem">Reads the record, and follows the links on the way to each.</param>
    /// <param name="common">A common git directory, whole, or nothing.</param>
    /// <exception cref="IOException">The record could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public bool IsLinkedWorktreeOf(IFileSystem fileSystem, string common)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return common.Length > 0 && SharedBy(GitDirectory) is var shared && shared != GitDirectory
            && PathCase.In(fileSystem, WorkTree) is var names
            && names.Equals(fileSystem.ResolveLinks(shared), fileSystem.ResolveLinks(common))
            && LinkedWorktrees.At(fileSystem, GitDirectory, OperatingSystem.IsWindows()).Record is { GitFile: var back }
            && names.Equals(back, Path.Combine(fileSystem.ResolveLinks(WorkTree), GitFile.Name));
    }

    /// <summary>
    /// The git directory that a repository's worktrees share, where <paramref name="gitDirectory"/> is that of one of them:
    /// the one a linked worktree's is in, and any other itself.
    /// </summary>
    /// <param name="gitDirectory">A git directory, whole.</param>
    public static string SharedBy(string gitDirectory)
        => Path.GetDirectoryName(gitDirectory) is { } parent && Path.GetFileName(parent) == Worktrees && Path.GetDirectoryName(parent) is { } shared
            ? shared
            : gitDirectory;
}
