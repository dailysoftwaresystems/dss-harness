using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Where a reading of a log ended, as text its caller keeps and hands back to read on from there
/// (<see cref="LogReadOn"/>): the place, with the mark of the line that ends at it (<see cref="LogLineMark"/>), so a log made
/// again since is told and never read as the rest of the one read. The one owner of the text, which means nothing to
/// anybody else.
/// </summary>
/// <param name="Place">Where the lines read end.</param>
/// <param name="Last">The mark of the last of them; <see langword="null"/> where none was read.</param>
public sealed record LogCursor(LogPlace Place, LogLineMark? Last)
{
    /// <summary>The start of a log, nothing of it read.</summary>
    public static LogCursor Start { get; } = new(default, null);

    /// <summary>The cursor <paramref name="text"/> spells.</summary>
    /// <param name="text">A cursor, as <see cref="ToString"/> writes one.</param>
    /// <param name="cursor">The cursor, where the text spells one.</param>
    /// <returns>Whether it does.</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out LogCursor? cursor)
    {
        cursor = null;

        if (text is null)
        {
            return false;
        }

        if (text == Start.ToString())
        {
            cursor = Start;
            return true;
        }

        if (text.Split('.') is not [var bytes, var lines, var start, var digest, var log]
            || !long.TryParse(bytes, NumberStyles.None, CultureInfo.InvariantCulture, out var end)
            || !int.TryParse(lines, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || !long.TryParse(start, NumberStyles.None, CultureInfo.InvariantCulture, out var began)
            || began >= end
            || count == 0
            || !Base64Url.IsValid(digest, out var length)
            || length != FileContentHash.ByteLength)
        {
            return false;
        }

        cursor = new LogCursor(new LogPlace(end, count), new LogLineMark(began, FileContentHash.Spelt(Base64Url.DecodeFromChars(digest)), log.Length == 0 ? LogId.None : new LogId(log)));

        // One spelling to a cursor: whatever else decodes to the same place is none this wrote.
        return cursor.ToString() == text;
    }

    /// <summary>The cursor as text: digits, letters, <c>-</c>, <c>_</c> and <c>.</c> alone.</summary>
    public override string ToString()
        => Last is not { } last ? "0"
            : string.Create(CultureInfo.InvariantCulture, $"{Place.Bytes}.{Place.Lines}.{last.Start}.{Base64Url.EncodeToString(Convert.FromHexString(last.Digest))}.{last.Log.Said}");
}
