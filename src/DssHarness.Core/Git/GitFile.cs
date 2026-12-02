using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>The <c>.git</c> of a work tree whose git directory is elsewhere: a file that names it, as git reads one.</summary>
internal static class GitFile
{
    /// <summary>What a work tree calls its git directory, or the file that names it.</summary>
    public const string Name = ".git";

    private const string Prefix = "gitdir:";

    /// <summary>
    /// The full path the <c>.git</c> file in <paramref name="directory"/> names, or <see langword="null"/> where its
    /// <c>.git</c> is no such file: read without following a link - a worktree's own files are a place its agent's commands
    /// write - and its first line read whole, as git reads it, however long the path it names.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="directory">The work tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">It could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static async Task<string?> NamedAsync(IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = Path.Combine(directory, Name);

        if (!fileSystem.FileExists(file))
        {
            return null;
        }

        string? line;
        var opened = UnfollowedFiles.OpenRead(fileSystem, directory, file);

        await using (opened.ConfigureAwait(false))
        {
            line = await FileLines.FirstLineWholeAsync(opened, cancellationToken).ConfigureAwait(false);
        }

        return Named(line, directory);
    }

    /// <summary>
    /// The full path that <paramref name="line"/>, the first line of a <c>.git</c> file in <paramref name="directory"/>, names,
    /// or <see langword="null"/> where it names no git directory: read as git reads it. The one reading, for the file read
    /// by path (<see cref="NamedAsync"/>) and for one read by its handle (<see cref="TreeMirror"/>).
    /// </summary>
    /// <param name="line">The first line of the file, or <see langword="null"/> where it has none.</param>
    /// <param name="directory">The work tree the file is in, whole.</param>
    /// <exception cref="IOException">It names nothing.</exception>
    internal static string? Named(string? line, string directory)
        => line is not null && line.StartsWith(Prefix, StringComparison.Ordinal) && line[Prefix.Length..].Trim() is { Length: > 0 } named
            ? SpeltPath.WholeOrThrow(named, SpeltPath.ByName(directory))
            : null;
}
