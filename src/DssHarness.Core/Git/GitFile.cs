using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The <c>.git</c> of a work tree whose git directory is elsewhere: a file that names it, read one way alone, as git reads
/// one (<see cref="Followed"/>) - by the tool's own questions of a worktree, by the judgement of a pin below a pinned tree,
/// and by the mirror of a tree - so no reading the tool acts on names another place than git would go.
/// </summary>
internal static class GitFile
{
    /// <summary>What a work tree calls its git directory, or the file that names it.</summary>
    public const string Name = ".git";

    /// <summary>Whether <paramref name="path"/> ends at an entry of that name, in any case, as Windows opens it.</summary>
    /// <param name="path">A path.</param>
    internal static bool Names(string path) => Path.GetFileName(path.AsSpan()).Equals(Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The most bytes git reads of a <c>.git</c> file: one that holds more names no git directory to git, which refuses to read
    /// it (git's <c>read_gitfile_gently</c>, <c>READ_GITFILE_ERR_TOO_LARGE</c>, at one mebibyte).
    /// </summary>
    internal const int Largest = 1 << 20;

    /// <summary>What git's own reading of a <c>.git</c> file takes before the path: these eight bytes exactly, the space among them.</summary>
    private static ReadOnlySpan<byte> Start => "gitdir: "u8;

    /// <summary>How the path a <c>.git</c> file names is read as text: UTF-8 alone, a byte that is none refused, never replaced.</summary>
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The full path the <c>.git</c> file in <paramref name="directory"/> names, or <see langword="null"/> where its
    /// <c>.git</c> is no such file, or one git takes for no path: read without following a link - a worktree's own files are
    /// a place its agent's work writes - and whole, as git reads it (<see cref="Followed"/>), so a second line is part of
    /// the path git follows and a file larger than git reads names nothing.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="directory">The work tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">It could not be read, or it names a path that is no UTF-8 or that can be no file.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static async Task<string?> NamedAsync(IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = Path.Combine(directory, Name);

        if (!fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        var opened = UnfollowedFiles.OpenRead(fileSystem, directory, file);
        byte[] content;

        await using (opened.ConfigureAwait(false))
        {
            // One byte past what git reads tells a file git refuses from one it reads whole.
            var buffer = new byte[Largest + 1];
            var length = 0;
            int got;

            while (length < buffer.Length && (got = await opened.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                length += got;
            }

            content = buffer[..length];
        }

        return Named(content, directory);
    }

    /// <summary>
    /// The full path git follows of a <c>.git</c> file in <paramref name="directory"/> that holds <paramref name="content"/>
    /// (<see cref="Followed"/>), made whole from that directory; <see langword="null"/> where git takes it for no path.
    /// </summary>
    /// <param name="content">The file's bytes, whole.</param>
    /// <param name="directory">The work tree the file is in, whole.</param>
    /// <exception cref="IOException">It names a path that is no UTF-8, or one that can be no file.</exception>
    internal static string? Named(ReadOnlySpan<byte> content, string directory)
        => Followed(content) is { } followed ? SpeltPath.WholeOrThrow(followed, SpeltPath.ByName(directory)) : null;

    /// <summary>
    /// The path git follows of a <c>.git</c> file that holds <paramref name="content"/>, as git's own reading takes it
    /// (<c>read_gitfile_gently</c>): the whole file, not its first line - after <c>gitdir: </c>, its space among it, each
    /// line feed and carriage return at the file's very end taken off, and up to its first NUL, as git hands the path on as a
    /// C string - so a second line is part of the path git follows, and a path that starts with a space starts with one.
    /// <see langword="null"/> where git takes it for no path: larger than git reads (<see cref="Largest"/>), no such start,
    /// or nothing after it. The one reading of a <c>.git</c> file: the tool's own (<see cref="NamedAsync"/>), a pin's
    /// judgement (<see cref="GitDirectoryPins.Above"/>) and a mirror's (<see cref="TreeMirror"/>), where any other would let
    /// a file lead git where the reading never looked.
    /// </summary>
    /// <param name="content">The file's bytes, whole.</param>
    /// <exception cref="IOException">The path git follows is no UTF-8: no name the tool takes for it says it.</exception>
    internal static string? Followed(ReadOnlySpan<byte> content)
    {
        if (content.Length > Largest || !content.StartsWith(Start))
        {
            return null;
        }

        var end = content.Length;

        // A line feed is 10, a carriage return 13.
        while (end > 0 && content[end - 1] is 10 or 13)
        {
            end--;
        }

        if (end <= Start.Length)
        {
            return null;
        }

        var path = content[Start.Length..end];
        var nul = path.IndexOf((byte)0);

        if (nul >= 0)
        {
            path = path[..nul];
        }

        if (path.IsEmpty)
        {
            return null;
        }

        try
        {
            return Strict.GetString(path);
        }
        catch (DecoderFallbackException ex)
        {
            throw new IOException("the path it names is no UTF-8, which no name the tool takes says", ex);
        }
    }
}
