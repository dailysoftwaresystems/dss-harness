using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The one way the tool itself reaches a file of a git directory by a name git answered (<c>rev-parse --git-path</c>) - a
/// <c>MERGE_HEAD</c>, a <c>shallow</c>, an index it copies or puts in place: through the file's directory held by its handle
/// from the repository's top where the directory is below it, and from itself where it is elsewhere, a linked worktree's;
/// and a file opened only where it is a regular file, so a pipe the work put in a git directory it writes is refused, never
/// waited on (<see cref="HeldDirectory.OpenRead"/>). A <c>.git</c> that is a link - a git directory kept elsewhere, as git
/// allows - is refused where a live launch's work writes the tree, which could have put the link there to lead the tool's
/// read anywhere; and followed as git follows it where none does - the person's own repository: the git directory it leads
/// to held as an anchor of its own, every name below it still by handles (<see cref="IFileSystem.Hold"/>).
/// </summary>
internal static class GitDirectoryFiles
{
    /// <summary>
    /// The directory <paramref name="path"/> is in, held from <paramref name="top"/> where it is below it - from the git
    /// directory a <c>.git</c> link leads to where no live launch's work writes the tree.
    /// </summary>
    /// <param name="fileSystem">Holds the directory.</param>
    /// <param name="top">The repository's top, as asked.</param>
    /// <param name="path">A file of its git directory, whole, as git named it.</param>
    /// <param name="workWrites">Whether any live launch's work may write a place, whole (<see cref="GitDirectoryPins.WorkWrites"/>).</param>
    /// <exception cref="IOException">A directory on the way is a link that is not followed, is not there, or could not be opened.</exception>
    public static HeldDirectory Held(IFileSystem fileSystem, string top, string path, Func<string, bool> workWrites)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(workWrites);

        var parent = Path.GetDirectoryName(path)!;

        if (!PathContainment.IsInsideOrSame(top, parent, HeldDirectory.NamesCompared))
        {
            return fileSystem.Hold(parent, parent, make: false);
        }

        var git = Path.Join(top, ".git");

        // Its .git a link no work could have put there: held where it leads, as git reads it, and below that by handles.
        var followed = PathContainment.IsInsideOrSame(git, parent, HeldDirectory.NamesCompared) && fileSystem.IsLink(git) && !workWrites(top);

        return fileSystem.Hold(followed ? git : top, parent, make: false);
    }

    /// <summary>
    /// The bytes of the file <paramref name="path"/>, read as <see cref="Held"/> reaches it; null where nothing is there - the
    /// file, or a directory on the way to it, missing or a file in the directory's stead, as it stands or gone between the
    /// look and the read - as git finds no file there: a git directory with no <c>objects/info</c> names no alternates.
    /// </summary>
    /// <param name="fileSystem">Holds its directory.</param>
    /// <param name="top">The repository's top, as asked.</param>
    /// <param name="path">A file of its git directory, whole, as git named it.</param>
    /// <param name="workWrites">Whether any live launch's work may write a place, whole (<see cref="GitDirectoryPins.WorkWrites"/>).</param>
    /// <exception cref="IOException">It is no regular file, a directory on the way is a link that is not followed, or it could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static byte[]? Read(IFileSystem fileSystem, string top, string path, Func<string, bool> workWrites)
        => Read(() => Held(fileSystem, top, path, workWrites), Path.GetFileName(path), out _);

    /// <summary>
    /// The bytes of the file <paramref name="name"/> in the directory <paramref name="hold"/> holds, opened only where it is a
    /// regular file, a pipe refused unopened; null where nothing is there - the file, or a directory on the way to it, missing
    /// or a file in the directory's stead, as it stands or gone between the look and the read. The one read of a git
    /// directory's file once its directory is held, whoever holds it.
    /// </summary>
    /// <param name="hold">Holds the file's directory.</param>
    /// <param name="name">The file's name in it.</param>
    /// <param name="directory">
    /// The directory as the system names it by its handle, each link on its way followed - as git resolves a path the file
    /// names from it; null where nothing is there.
    /// </param>
    /// <exception cref="IOException">It is no regular file, a directory on the way is a link that is not followed, or it could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static byte[]? Read(Func<HeldDirectory> hold, string name, out string? directory)
    {
        ArgumentNullException.ThrowIfNull(hold);

        directory = null;

        try
        {
            using var held = hold();

            if (held.KindOf(name) is PathKind.None)
            {
                return null;
            }

            using var read = held.OpenRead(name);
            using var bytes = new MemoryStream();
            read.CopyTo(bytes);
            directory = held.FinalPath();

            return bytes.ToArray();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
