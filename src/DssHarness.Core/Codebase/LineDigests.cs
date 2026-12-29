using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The digests of runs of a file's lines (<see cref="CodeGraphIds.Digest(CodeText, int, int)"/>), any number of them one after another through the
/// same hash, encoder and buffers: a file's nodes are each digested in the memory of a piece, and all of them together in the memory of that one piece.
/// Used by one thread at a time, and by none once a read of a line failed: what was taken of it is still in the hash.
/// </summary>
internal sealed class LineDigests : IDisposable
{
    /// <summary>How many characters of a line are read at a time: each piece past a line's first is a counted step (<see cref="Work.Step"/>), so a row of a long line counts at sizes that are whole pieces of it.</summary>
    internal const int Piece = 4096;

    private readonly RunningHash _hash = FileContentHash.Running();
    private readonly Encoder _encoder = Encoding.UTF8.GetEncoder();
    private readonly char[] _piece = new char[Piece];
    private readonly byte[] _bytes = new byte[4 * Piece];

    /// <summary>The digest of the lines <paramref name="start"/> to <paramref name="end"/> of <paramref name="lines"/> (<see cref="CodeGraphIds.Digest(IReadOnlyList{string}, int, int)"/>).</summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive.</param>
    public string Of(IReadOnlyList<string> lines, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Within(start, end, lines.Count);

        for (var line = start; line <= end; line++)
        {
            Begin(line, start);
            Encode(lines[line - 1], flush: false);
        }

        return End();
    }

    /// <summary>The digest of the lines <paramref name="start"/> to <paramref name="end"/> of <paramref name="text"/> (<see cref="CodeGraphIds.Digest(CodeText, int, int)"/>).</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive.</param>
    public string Of(CodeText text, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.LineIndex;
        Within(start, end, lines.Count);

        for (var line = start; line <= end; line++)
        {
            Begin(line, start);
            var (from, to) = lines.Span(text, line);

            for (var at = from; at < to;)
            {
                var count = (int)Math.Min(_piece.Length, to - at);
                text.CopyTo(at, _piece.AsSpan(0, count));
                Encode(_piece.AsSpan(0, count), flush: false);
                at += count;

                // Each piece after a line's first is a step: a long line read once for each thing that stands on it is seen as that.
                if (at < to)
                {
                    Work.Step();
                }
            }
        }

        return End();
    }

    /// <inheritdoc/>
    public void Dispose() => _hash.Dispose();

    private static void Within(int start, int end, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(start, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, count);
    }

    /// <summary>A line begins: each but the first after the line feed that parts it from the one before.</summary>
    private void Begin(int line, int start)
    {
        if (line > start)
        {
            Encode("\n", flush: false);
        }
    }

    /// <summary>The lines end: the digest of all that was taken, and nothing of it left in the hash or the encoder for the next.</summary>
    private string End()
    {
        Encode([], flush: true);
        return _hash.Content();
    }

    /// <summary>
    /// Characters taken into the hash as the UTF-8 bytes they are, through one encoder, so a line given in pieces is hashed as it would be whole and the bytes
    /// are those of the joined string's.
    /// </summary>
    private void Encode(ReadOnlySpan<char> characters, bool flush)
    {
        while (true)
        {
            _encoder.Convert(characters, _bytes, flush, out var used, out var written, out var completed);
            _hash.Append(_bytes.AsSpan(0, written));
            characters = characters[used..];

            if (characters.IsEmpty && (!flush || completed))
            {
                return;
            }
        }
    }
}
