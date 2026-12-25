using System.Text;

namespace DssHarness.Core;

/// <summary>
/// A table of the Unicode Character Database's that the core embeds, read in the order its generator under
/// <c>.github/scripts</c> wrote it: a byte, a number - each an LEB128 varint - or a text at a time. The one reader of every
/// such table - Unicode's names (<see cref="Codebase.Lexing.UnicodeNames"/>), how its characters fold
/// (<see cref="FileSystem.UnicodeFolding"/>) - so each reads its bytes alike and says alike, naming itself, where they do
/// not read back.
/// </summary>
/// <param name="bytes">The table's bytes.</param>
/// <param name="table">What the table is, as what is said where it does not read back names it.</param>
internal ref struct UnicodeTableReading(ReadOnlySpan<byte> bytes, string table)
{
    private ReadOnlySpan<byte> _rest = bytes;

    /// <summary>Whether every byte is read.</summary>
    public readonly bool Ended => _rest.IsEmpty;

    /// <summary>
    /// The reading of the table embedded as <paramref name="resource"/>, named <paramref name="table"/> once: a build that
    /// embeds none throws, since the build embeds every table and no file of a repository writes one.
    /// </summary>
    /// <param name="resource">The table's name among the core's embedded resources (<c>DssHarness.Core.csproj</c>).</param>
    /// <param name="table">What the table is.</param>
    public static UnicodeTableReading Embedded(string resource, string table)
    {
        using var stream = typeof(UnicodeTableReading).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{table} is not embedded in this build");

        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return new UnicodeTableReading(bytes, table);
    }

    /// <summary>What a read of this table past its end, or of a byte no record should hold, throws.</summary>
    /// <param name="why">What does not read back.</param>
    public readonly InvalidOperationException Malformed(string why) => new($"{table} embedded in this build does not read back: {why}");

    /// <summary>Whether what stands first is <paramref name="magic"/>, read past where it is.</summary>
    /// <param name="magic">The bytes a table of its kind begins with.</param>
    public bool Is(ReadOnlySpan<byte> magic)
    {
        if (!_rest.StartsWith(magic))
        {
            return false;
        }

        _rest = _rest[magic.Length..];
        return true;
    }

    /// <summary>The next byte.</summary>
    public byte Byte()
    {
        if (_rest.IsEmpty)
        {
            throw Malformed("it ends before every record of it is read");
        }

        var first = _rest[0];
        _rest = _rest[1..];
        return first;
    }

    /// <summary>The next number: its low seven bits a byte, the next byte's high bit saying another follows.</summary>
    public int Number()
    {
        var value = 0;

        for (var shift = 0; ; shift += 7)
        {
            var next = Byte();

            if (shift == 28 && next > 7)
            {
                throw Malformed("a number is wider than an integer holds");
            }

            value |= (next & 0x7F) << shift;

            if (next < 0x80)
            {
                return value;
            }
        }
    }

    /// <summary>The last code point Unicode has.</summary>
    public const int LastCodePoint = 0x10FFFF;

    /// <summary>
    /// The next count of records, each at least <paramref name="eachAtLeast"/> bytes: refused where more are counted than
    /// the bytes left could hold, so nothing is made ready for records the table cannot hold.
    /// </summary>
    /// <param name="eachAtLeast">The fewest bytes one record is written in.</param>
    public int Count(int eachAtLeast)
    {
        var count = Number();

        if (count > _rest.Length / eachAtLeast)
        {
            throw Malformed($"{count} records are counted where {_rest.Length} bytes are left");
        }

        return count;
    }

    /// <summary>
    /// The code point the next number leads to from <paramref name="before"/>, the one written before it, as its
    /// difference from that one - which is 0 for none but the first, so no code point is written twice: refused where it
    /// is, and past the last code point.
    /// </summary>
    /// <param name="before">The code point written before; 0 for the first.</param>
    /// <param name="first">Whether it is the first written.</param>
    /// <param name="what">What is written of each code point, as what is said where it does not read back names it.</param>
    public int After(int before, bool first, string what)
    {
        var difference = Number();

        if (difference == 0 && !first)
        {
            throw Malformed($"{what} is written twice for {before:X}");
        }

        if (difference > LastCodePoint - before)
        {
            throw Malformed($"{what} is written past the last code point, after {before:X}");
        }

        return before + difference;
    }

    /// <summary>
    /// The next range of code points, written after <paramref name="end"/> - the code point after the last of the range
    /// before it, 0 for the first: its first's distance from there, then its length less one, as two numbers - refused
    /// where any of it lies past the last code point.
    /// </summary>
    /// <param name="end">The code point after the last of the range written before; 0 for the first.</param>
    /// <param name="what">What each range is, as what is said where it does not read back names it.</param>
    /// <returns>Its first code point and its last.</returns>
    public (int First, int Last) Range(int end, string what)
    {
        var distance = Number();
        var length = Number();

        if (distance > LastCodePoint - end || length > LastCodePoint - end - distance)
        {
            throw Malformed($"{what} is written past the last code point, after {end:X}");
        }

        return (end + distance, end + distance + length);
    }

    /// <summary>
    /// Adds <paramref name="value"/> to <paramref name="into"/> by <paramref name="key"/>: refused where the table wrote
    /// that key before, as <paramref name="into"/> compares keys, for a table writes each once.
    /// </summary>
    /// <param name="into">What the table's records are read into.</param>
    /// <param name="key">The record's key.</param>
    /// <param name="value">What it holds.</param>
    /// <param name="what">What the key is, said before it where it does not read back (<c>the name</c>).</param>
    public readonly void Once<TValue>(Dictionary<string, TValue> into, string key, TValue value, string what)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (!into.TryAdd(key, value))
        {
            throw Malformed($"{what} '{key}' is written twice");
        }
    }

    /// <summary>The next number, a code point written whole: refused past the last code point.</summary>
    /// <param name="what">What it is, said before it where it does not read back (<c>an alias's code is</c>).</param>
    public int CodePoint(string what)
    {
        var point = Number();

        if (point > LastCodePoint)
        {
            throw Malformed($"{what} {point:X}, past the last code point");
        }

        return point;
    }

    /// <summary>The next text: its length in bytes, then as many, ASCII.</summary>
    public string Text()
    {
        var length = Number();

        if (length > _rest.Length)
        {
            throw Malformed("a text ends past the table's end");
        }

        var text = Encoding.ASCII.GetString(_rest[..length]);
        _rest = _rest[length..];
        return text;
    }
}
