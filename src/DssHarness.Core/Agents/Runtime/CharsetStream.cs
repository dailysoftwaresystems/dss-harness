using DssHarness.Core.FileSystem;
using DssHarness.Core.Pages;
using DssHarness.Core.Text;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// A file's bytes as the tools that read a text a block at a time take them (<see cref="StreamedText"/>, <see cref="TextPages"/>): those of a file of another character set (<see cref="CharacterSet"/>), which they do not
/// read, turned into UTF-8, and every other's as they are. The one place such a file is turned for them.
/// </summary>
internal static class CharsetStream
{
    /// <summary>
    /// <paramref name="stream"/>, or the UTF-8 of its text where it is neither UTF-8 nor UTF-16 by its mark and <paramref name="said"/> gives its set. It is read through once to tell, where anything says the set of
    /// such a file, and held whole where it is turned. One that no set reads is given as it is, for its reader to stop where its text does, as at a file nothing says the set of: what stands before that is read.
    /// </summary>
    /// <param name="stream">The file's bytes, from its start: the stream given back is its caller's in its place.</param>
    /// <param name="path">The file, as a refusal names it.</param>
    /// <param name="said">What says its set (<see cref="Codebase.ICodebaseGraphService.CharsetsOf"/>); null where nothing does.</param>
    /// <param name="unread">Why no set reads it, which its reader says where it stops (<see cref="StreamedText.OpenAsync"/>): none is told, or it does not hold the file's bytes; null where one is not asked for.</param>
    public static Stream Opened(Stream stream, string path, Func<CharacterSet?>? said, out string? unread)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(path);

        unread = null;

        if (said is null)
        {
            return stream;
        }

        var opened = stream;

        try
        {
            if (!opened.CanSeek)
            {
                opened = new MemoryStream();
                stream.CopyTo(opened);
                stream.Dispose();
                opened.Position = 0;
            }

            if (InASet(opened, path, said) is { } reading)
            {
                if (reading.IsRead)
                {
                    opened.Dispose();
                    return new MemoryStream(Utf8Text.Encode(reading.Text.Text), writable: false);
                }

                unread = reading.Why;
            }

            opened.Position = 0;
            return opened;
        }
        catch
        {
            stream.Dispose();
            opened.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The UTF-8 of the text of <paramref name="stream"/> and the set it is in, where it is neither UTF-8 nor UTF-16 by its mark; null of one that is read as it is, or is no text in any set. It is read through once to
    /// tell, and held whole where it is turned.
    /// </summary>
    /// <param name="stream">The file's bytes, from its start, which can be gone back to.</param>
    /// <param name="path">The file, as a refusal names it.</param>
    /// <param name="said">What says its set.</param>
    /// <exception cref="InvalidDataException">No set is told, or it does not hold the file's bytes, with why.</exception>
    public static (byte[] Utf8, string Set)? Turned(Stream stream, string path, Func<CharacterSet?> said)
        => InASet(stream, path, said) is not { } reading ? null
            : reading.IsRead ? (Utf8Text.Encode(reading.Text.Text), reading.Text.Set!)
            : throw TextPages.NotText(path, $"is no text this tool reads: {reading.Why}", reading.Binary, reading.Why);

    /// <summary>What the bytes of <paramref name="stream"/> read as in the set <paramref name="said"/> gives, or why in none; null of one that is read as it is, or is no text in any set.</summary>
    private static EncodedTextReading? InASet(Stream stream, string path, Func<CharacterSet?> said)
    {
        if (IsText(stream, path))
        {
            return null;
        }

        stream.Position = 0;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return EncodedText.Read(bytes, said);
    }

    /// <summary>Whether the text of <paramref name="stream"/> is read as it is, or is none in any set.</summary>
    private static bool IsText(Stream stream, string path)
    {
        try
        {
            using var text = StreamedText.Open(stream, path, hash: null);
            var chunk = new char[16 * 1024];

            while (text.Read(chunk) > 0)
            {
                Work.Step();
            }

            return true;
        }
        catch (StreamedTextUnreadException ex)
        {
            return ex.Binary || ex.Why == EncodedText.NotUtf16Why;
        }
    }
}
