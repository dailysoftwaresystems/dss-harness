using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The one way the tool itself reaches a file of a git directory by a name git answered (<c>rev-parse --git-path</c>) - a
/// <c>MERGE_HEAD</c>, a <c>shallow</c>, an index it copies or puts in place: through the file's directory held by its handle
/// from the repository's top where the directory is below it - its <c>.git</c> opened as itself, a link there refused - and
/// from itself where it is elsewhere, a linked worktree's; and a file opened only where it is a regular file, so a pipe the
/// work put in a git directory it writes is refused, never waited on (<see cref="HeldDirectory.OpenRead"/>).
/// </summary>
internal static class GitDirectoryFiles
{
    /// <summary>The directory <paramref name="path"/> is in, held from <paramref name="top"/> where it is below it.</summary>
    /// <param name="fileSystem">Holds the directory.</param>
    /// <param name="top">The repository's top, as asked.</param>
    /// <param name="path">A file of its git directory, whole, as git named it.</param>
    /// <exception cref="IOException">A directory on the way is a link, is not there, or could not be opened.</exception>
    public static HeldDirectory Held(IFileSystem fileSystem, string top, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var parent = Path.GetDirectoryName(path)!;

        return fileSystem.Hold(PathContainment.IsInsideOrSame(top, parent, HeldDirectory.NamesCompared) ? top : parent, parent, make: false);
    }

    /// <summary>
    /// The bytes of the file <paramref name="path"/>, read as <see cref="Held"/> reaches it; null where nothing is there - the
    /// file, or a directory on the way to it, missing or a file in the directory's stead, as it stands or gone between the
    /// look and the read - as git finds no file there: a git directory with no <c>objects/info</c> names no alternates.
    /// </summary>
    /// <param name="fileSystem">Holds its directory.</param>
    /// <param name="top">The repository's top, as asked.</param>
    /// <param name="path">A file of its git directory, whole, as git named it.</param>
    /// <exception cref="IOException">It is no regular file, a directory on the way is a link, or it could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static byte[]? Read(IFileSystem fileSystem, string top, string path)
    {
        try
        {
            using var held = Held(fileSystem, top, path);
            var name = Path.GetFileName(path);

            if (held.KindOf(name) is PathKind.None)
            {
                return null;
            }

            using var read = held.OpenRead(name);
            using var bytes = new MemoryStream();
            read.CopyTo(bytes);

            return bytes.ToArray();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
