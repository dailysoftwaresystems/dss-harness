using System.Text;

namespace DssHarness.Core.Git;

/// <summary>
/// The one reading of a git directory's <c>objects/info/alternates</c>: each object directory it names, whole - a line from
/// the store's own directory where it is not whole - its comments and empty lines passed, as git reads them. What the
/// mirror makes of one (<see cref="FileSystem.TreeMirror"/>) and what tells whether a sealed tree borrows objects the work
/// may write (<see cref="GitDirectoryPins.BorrowsWritten"/>) read it alike.
/// </summary>
internal static class GitAlternates
{
    /// <summary>How the file is read as text: UTF-8, a byte that is none refused, never replaced.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Each object directory <paramref name="bytes"/> name, whole, with no separator at its end, in order.</summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <param name="objects">The object directory the file is in, whole.</param>
    /// <exception cref="DecoderFallbackException">It is no UTF-8.</exception>
    /// <exception cref="ArgumentException">A line names no path the system can make whole.</exception>
    public static IReadOnlyList<string> Named(byte[] bytes, string objects)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        return [.. StrictUtf8.GetString(bytes).Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => Path.TrimEndingDirectorySeparator(Path.GetFullPath(line, objects)))];
    }
}
