using DssHarness.Core;

namespace DssHarness.Tests;

/// <summary>
/// A table of the Unicode Character Database's that does not read back is refused naming what in it does not
/// (<see cref="UnicodeTableReading"/>), never by a fault of what reads it: a count of more records than the bytes left
/// could hold, before anything is made ready for them; a code point written twice; one led to past the last code point,
/// by a difference however wide; one written whole past the last; a range that starts or ends past the last; and a name
/// written twice.
/// </summary>
public sealed class UnicodeTableReadingTests
{
    /// <summary>Each fault of a table, refused in the words that name it.</summary>
    [Fact]
    public void ATableThatDoesNotReadBack_IsRefusedNamingWhatDoesNot()
    {
        const string Said = "a table embedded in this build does not read back: ";

        Assert.Equal(
            [
                Said + "5 records are counted where 1 bytes are left",
                Said + "a class is written twice for 41",
                Said + "a mapping is written past the last code point, after 10FFFF",
                Said + "a mapping is written past the last code point, after 10",
                Said + "41 is mapped to 110000, past the last code point",
                Said + "an ignorable range is written past the last code point, after 10FFFB",
                Said + "an ignorable range is written past the last code point, after 10FFFB",
                Said + "the name 'A' is written twice",
                "read back: 41",
                "read back: 15",
                "read back: 2",
            ],
            new[]
            {
                Refused([0x05, 0x00], (ref UnicodeTableReading reading) => reading.Count(eachAtLeast: 1)),
                Refused([0x41, 0x00], (ref UnicodeTableReading reading) => reading.After(reading.After(0, first: true, "a class"), first: false, "a class")),
                Refused([0x01], (ref UnicodeTableReading reading) => reading.After(UnicodeTableReading.LastCodePoint, first: false, "a mapping")),
                Refused([0xFF, 0xFF, 0xFF, 0xFF, 0x07], (ref UnicodeTableReading reading) => reading.After(0x10, first: false, "a mapping")),
                Refused([0x80, 0x80, 0x44], (ref UnicodeTableReading reading) => reading.CodePoint("41 is mapped to")),
                Refused([0x05, 0x00], (ref UnicodeTableReading reading) => reading.Range(UnicodeTableReading.LastCodePoint - 4, "an ignorable range").Last),
                Refused([0x00, 0x05], (ref UnicodeTableReading reading) => reading.Range(UnicodeTableReading.LastCodePoint - 4, "an ignorable range").Last),
                Refused([], (ref UnicodeTableReading reading) => Named(ref reading, "A", "A")),
                Refused([0x41], (ref UnicodeTableReading reading) => reading.After(0, first: true, "a class")),
                Refused([0x02, 0x03], (ref UnicodeTableReading reading) => reading.Range(0x10, "an ignorable range").Last),
                Refused([], (ref UnicodeTableReading reading) => Named(ref reading, "A", "B")),
            });
    }

    /// <summary>How many names <paramref name="first"/> and <paramref name="second"/> are, read as a table's records each once.</summary>
    private static int Named(ref UnicodeTableReading reading, string first, string second)
    {
        var named = new Dictionary<string, int>(StringComparer.Ordinal);

        reading.Once(named, first, 1, "the name");
        reading.Once(named, second, 2, "the name");

        return named.Count;
    }

    /// <summary>What reads a table, as one of its own reads it.</summary>
    private delegate int Reads(ref UnicodeTableReading reading);

    /// <summary>What reading <paramref name="bytes"/> by <paramref name="read"/> is refused with; what it read, where it reads back.</summary>
    private static string Refused(byte[] bytes, Reads read)
    {
        var reading = new UnicodeTableReading(bytes, "a table");

        try
        {
            return $"read back: {read(ref reading):X}";
        }
        catch (InvalidOperationException refused)
        {
            return refused.Message;
        }
    }
}
