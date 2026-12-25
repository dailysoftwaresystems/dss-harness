using System.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>One line of a file: its text, without the line feed that ended it, and whether one did.</summary>
/// <param name="Text">The line, as it is between one line feed and the next - a carriage return before the feed kept.</param>
/// <param name="Ended">Whether a line feed ended it: the last line of a file being appended to may not be whole yet.</param>
public readonly record struct FileLine(string Text, bool Ended);

/// <summary>
/// The lines of a file, read through <see cref="IFileSystem.OpenRead"/> a block at a time - never the whole file at once,
/// as a log that grows with its run would be - each split at a line feed alone, as every log the harness keeps is
/// written.
/// </summary>
public static class FileLines
{
    /// <summary>How many characters are read at a time: a block, whatever a line's length.</summary>
    private const int Block = 16 << 10;

    /// <summary>The lines of <paramref name="path"/>, in order, read as they are asked for: UTF-8, unless a byte order mark says otherwise.</summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <returns>Each line; a file that ends with a line feed has no empty line after it.</returns>
    public static IEnumerable<FileLine> Read(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return Lines(fileSystem, path);
    }

    private static IEnumerable<FileLine> Lines(IFileSystem fileSystem, string path)
    {
        using var reader = Reader(fileSystem.OpenRead(path), leaveOpen: false);
        var line = new StringBuilder();
        var block = new char[Block];
        int read;

        while ((read = reader.Read(block, 0, block.Length)) > 0)
        {
            var rest = block.AsMemory(0, read);

            for (var feed = rest.Span.IndexOf('\n'); feed >= 0; feed = rest.Span.IndexOf('\n'))
            {
                line.Append(rest.Span[..feed]);
                yield return new FileLine(line.ToString(), Ended: true);
                line.Clear();
                rest = rest[(feed + 1)..];
            }

            line.Append(rest.Span);
        }

        if (line.Length > 0)
        {
            yield return new FileLine(line.ToString(), Ended: false);
        }
    }

    /// <summary>
    /// Whether the whole lines of the log at <paramref name="path"/> - its bytes up to the end of its last whole line, by the one
    /// rule of which lines of a log are whole, as its reader sets the rest aside and its next writer takes it back
    /// (<see cref="LogLines.EndOfWhole"/>) - end with <paramref name="end"/>; for an empty <paramref name="end"/>, whether it
    /// holds no whole line. Read back from its end where its stream can be placed - the lines not whole and the bytes of
    /// <paramref name="end"/> alone - else read through once, the bytes before the end of its latest whole line kept as they pass: what
    /// tells whether a log's last whole line is still the one a writer left, by what that line ends with, whatever the
    /// log's length. A log shortened while its bytes are read back - its torn line taken back by its next writer between the
    /// look at its length and the read - answers no, as one that no longer ends so; one shortened after they were read
    /// answers as they were, which holds, for a take-back changes no whole line.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The log.</param>
    /// <param name="end">The bytes its whole lines must end with; empty for none.</param>
    /// <exception cref="FileNotFoundException">No file is there.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public static bool WholeLinesEndWith(IFileSystem fileSystem, string path, ReadOnlySpan<byte> end)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        using var stream = fileSystem.OpenRead(path);
        var last = new byte[end.Length];

        if (stream.CanSeek)
        {
            try
            {
                var ended = LogLines.EndOfWhole(
                    (at, into) =>
                    {
                        stream.Seek(at, SeekOrigin.Begin);
                        stream.ReadExactly(into);
                        return into.Length;
                    },
                    stream.Length,
                    batched: false);

                if (ended < last.Length || (last.Length == 0 && ended > 0))
                {
                    return false;
                }

                stream.Seek(ended - last.Length, SeekOrigin.Begin);
                stream.ReadExactly(last);
                return end.SequenceEqual(last);
            }
            catch (EndOfStreamException)
            {
                // Shorter than its length said a moment before: its next writer took its torn line back meanwhile.
                return false;
            }
        }

        // Read through once: the bytes up to the end of the latest whole line seen - one a line feed ended with no NUL in it,
        // by the one rule (LogLines) - are kept, the last of them as many as end holds.
        var block = new byte[Math.Max(Block, last.Length)];
        var tail = new byte[last.Length];
        var total = 0L;
        var whole = 0L;
        var nul = false;
        int read;

        while ((read = stream.Read(block, 0, block.Length)) > 0)
        {
            for (var from = 0; block.AsSpan(from, read - from).IndexOfAny((byte)'\n', (byte)0) is var at and >= 0; from += at + 1)
            {
                if (block[from + at] == 0)
                {
                    nul = true;
                    continue;
                }

                if (!nul)
                {
                    tail.CopyTo(last);
                    Kept(last, block.AsSpan(0, from + at + 1));
                    whole = total + from + at + 1;
                }

                nul = false;
            }

            Kept(tail, block.AsSpan(0, read));
            total += read;
        }

        return last.Length == 0 ? whole == 0 : whole >= last.Length && end.SequenceEqual(last);

        // The last bytes of what kept held followed by more, as many as kept holds.
        static void Kept(Span<byte> kept, ReadOnlySpan<byte> more)
        {
            if (more.Length >= kept.Length)
            {
                more[^kept.Length..].CopyTo(kept);
            }
            else
            {
                kept[more.Length..].CopyTo(kept);
                more.CopyTo(kept[^more.Length..]);
            }
        }
    }

    /// <summary>How a file's text is read: UTF-8, unless a byte order mark says otherwise.</summary>
    private static StreamReader Reader(Stream stream, bool leaveOpen)
        => new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: -1, leaveOpen: leaveOpen);
}
