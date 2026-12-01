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

    /// <summary>
    /// The same, as of no index: each file it tracks is then one it would add, but for those of a directory it is told to
    /// ignore.
    /// </summary>
    public NestedRepository WithoutIndex() => this with { Index = Path.Combine(Path.GetTempPath(), $"dssharness-no-index-{Guid.NewGuid():N}") };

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

        return fileSystem.FileExists(configuration) && NamesObjects.Match(fileSystem.ReadAllText(configuration)) is { Success: true } named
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
    /// The git directory that a repository's worktrees share, where <paramref name="gitDirectory"/> is that of one of them:
    /// the one a linked worktree's is in, and any other itself.
    /// </summary>
    /// <param name="gitDirectory">A git directory, whole.</param>
    public static string SharedBy(string gitDirectory)
        => Path.GetDirectoryName(gitDirectory) is { } parent && Path.GetFileName(parent) == Worktrees && Path.GetDirectoryName(parent) is { } shared
            ? shared
            : gitDirectory;
}
