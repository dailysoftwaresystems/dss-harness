using System.Text;
using DssHarness.Core.Codebase;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>What a tar says of one entry.</summary>
/// <param name="Name">Its name: its extended header's, else the one GNU keeps before it, else its own header's.</param>
/// <param name="Type">What it is, as its header's letter says.</param>
/// <param name="Length">How many bytes it holds.</param>
/// <param name="InPieces">Whether they are the pieces of a file with holes, which are not put together here.</param>
internal sealed record TarEntryHead(string Name, char Type, long Length, bool InPieces);

/// <summary>
/// Reads a tar's entries in their order from one stream, read once from its first byte to its last: the first form, ustar's,
/// pax's and GNU's. Of the headers that go before an entry, which may say any size, a name and a size alone are held, and a
/// name only as long as a path may be (<see cref="CodeGraphIds.LongestPath"/>): every other word in them is passed over as it
/// comes. .NET's own reader holds each such header whole, in as much memory as a stranger's archive says.
/// </summary>
/// <param name="tar">The tar, from its first byte.</param>
internal sealed class TarReading(Stream tar)
{
    /// <summary>The bytes a tar is written in, each header one of them.</summary>
    public const int Block = 512;

    /// <summary>The most bytes a name is held in: the longest path, each letter of it three.</summary>
    private const int MostOfAName = CodeGraphIds.LongestPath * 3;

    private const int NameLength = 100, SizeAt = 124, SizeLength = 12, SumAt = 148, SumLength = 8, KindAt = 156, MagicAt = 257, PrefixAt = 345, PrefixLength = 155;

    /// <summary>Where a header says that a map of holes goes on in the next block, and where such a block says it.</summary>
    private const int MapGoesOnAt = 482, MapGoesOnAgainAt = 504;

    /// <summary>The longest key told from another.</summary>
    private const int LongestKey = 16;

    private readonly byte[] _few = new byte[4096];
    private int _at;
    private int _filled;

    /// <summary>How many of the bytes of what is read now are left, and how many of zeros after them.</summary>
    private long _left;
    private int _padding;

    /// <summary>The entry's number, from 1.</summary>
    private int _number;

    /// <summary>What is said of every entry until its own headers say otherwise.</summary>
    private Words _ofAll;

    /// <summary>Whether <paramref name="block"/> is a header: the sum it says of its own bytes, its sum's own read as spaces, is theirs.</summary>
    /// <param name="block">A block.</param>
    public static bool IsHeader(ReadOnlySpan<byte> block)
    {
        if (block.Length != Block || Octal(block.Slice(SumAt, SumLength)) is not { } said)
        {
            return false;
        }

        var sum = 0L;

        for (var index = 0; index < block.Length; index++)
        {
            sum += index is >= SumAt and < SumAt + SumLength ? ' ' : block[index];
        }

        return said == sum;
    }

    /// <summary>The next entry, whatever was left of the last one's bytes passed over; null at the tar's end, its block of zeros.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ArchiveRefusedException">It is broken, or cut short.</exception>
    public async Task<TarEntryHead?> NextAsync(CancellationToken cancellationToken)
    {
        var block = new byte[Block];
        var own = new Words();
        string? longName = null;

        _number++;

        while (true)
        {
            await PassAsync(cancellationToken).ConfigureAwait(false);
            await BlockAsync(block, cancellationToken).ConfigureAwait(false);

            if (!block.AsSpan().ContainsAnyExcept((byte)0))
            {
                return null;
            }

            if (!IsHeader(block))
            {
                throw Broken("a header in it does not hold the bytes its checksum was made of");
            }

            var type = (char)block[KindAt];
            var size = Size(block.AsSpan(SizeAt, SizeLength));

            switch (type)
            {
                case 'x':
                    Begin(size);
                    own = await WordsAsync(own, cancellationToken).ConfigureAwait(false);
                    continue;
                case 'g':
                    // Of every entry after it, until another says otherwise.
                    Begin(size);
                    _ofAll = await WordsAsync(_ofAll, cancellationToken).ConfigureAwait(false);
                    continue;
                case 'L':
                    Begin(size);
                    longName = await NameAsync(size, cancellationToken).ConfigureAwait(false);
                    continue;
                case 'K':
                    // The place a link leads to, which none is made of.
                    Begin(size);
                    continue;
            }

            var name = NameIn(block);

            if (type == 'S')
            {
                // GNU's file with holes: more of the map of them stands in blocks of its own, before the bytes.
                for (var more = block[MapGoesOnAt] != 0; more; more = block[MapGoesOnAgainAt] != 0)
                {
                    await BlockAsync(block, cancellationToken).ConfigureAwait(false);
                }
            }

            // A link, a device and a directory hold no bytes, whatever size their header says.
            var length = type is >= '1' and <= '6' ? 0 : own.Size ?? _ofAll.Size ?? size;
            Begin(length);

            return new TarEntryHead(own.Name ?? longName ?? _ofAll.Name ?? name, type, length, type == 'S' || own.InPieces || _ofAll.InPieces);
        }
    }

    /// <summary>Reads some of the bytes of the entry last given; 0 at their end.</summary>
    /// <param name="into">Where to.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ArchiveRefusedException">The tar ends before them.</exception>
    public async ValueTask<int> ReadAsync(Memory<byte> into, CancellationToken cancellationToken)
    {
        if (_left == 0 || into.IsEmpty)
        {
            return 0;
        }

        var read = await SomeAsync(into[..(int)Math.Min(into.Length, _left)], cancellationToken).ConfigureAwait(false);
        _left -= read;

        return read;
    }

    /// <summary>The name a header holds itself, its first part apart where its form has one.</summary>
    private static string NameIn(ReadOnlySpan<byte> header)
    {
        var name = Text(header[..NameLength]);

        // "ustar" and no more is POSIX's; GNU writes a space after it, and other words where the first part would be.
        return header.Slice(MagicAt, 6).SequenceEqual("ustar\0"u8) && Text(header.Slice(PrefixAt, PrefixLength)) is { Length: > 0 } prefix
            ? $"{prefix}/{name}"
            : name;
    }

    /// <summary>The name in the bytes begun, to their first zero, as GNU keeps a long one.</summary>
    private async Task<string> NameAsync(long size, CancellationToken cancellationToken)
    {
        using var name = new MemoryStream();

        for (var index = 0L; index < size && await ByteAsync(cancellationToken).ConfigureAwait(false) is not 0 and var letter; index++)
        {
            if (name.Length == MostOfAName)
            {
                throw TooLong();
            }

            name.WriteByte(letter);
        }

        return Encoding.UTF8.GetString(name.GetBuffer(), 0, (int)name.Length);
    }

    /// <summary>
    /// The words of the extended header begun: each its own length in digits, a space, its key, <c>=</c>, its value and a line's
    /// end, that length counting them all. The value of a key not asked for is passed over.
    /// </summary>
    /// <param name="words">What was said before it.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<Words> WordsAsync(Words words, CancellationToken cancellationToken)
    {
        var key = new byte[LongestKey];

        while (Unread > 0)
        {
            var before = Unread;
            var length = 0L;
            byte letter;

            while ((letter = await ByteAsync(cancellationToken).ConfigureAwait(false)) != ' ')
            {
                if (letter is < (byte)'0' or > (byte)'9' || length > before / 10)
                {
                    throw Broken(NotWords);
                }

                length = (length * 10) + letter - '0';
            }

            // Where the word ends, by its length: in the header, and past what was read of it.
            var end = before - length;
            var keyLength = 0;

            if (end < 0 || end >= Unread)
            {
                throw Broken(NotWords);
            }

            while (Unread > end && (letter = await ByteAsync(cancellationToken).ConfigureAwait(false)) != '=')
            {
                if (keyLength < LongestKey)
                {
                    key[keyLength++] = letter;
                }
            }

            var value = Unread - end - 1;

            if (value < 0)
            {
                throw Broken(NotWords);
            }

            var said = Encoding.ASCII.GetString(key, 0, keyLength);

            if (said is "path" && value > 0)
            {
                words = words with { Name = await ValueAsync(value, cancellationToken).ConfigureAwait(false) };
            }
            else if (said is "size" && value > 0)
            {
                var digits = 0L;

                for (; value > 0; value--)
                {
                    letter = await ByteAsync(cancellationToken).ConfigureAwait(false);

                    if (letter is < (byte)'0' or > (byte)'9' || digits > (long.MaxValue - 9) / 10)
                    {
                        throw Broken(NoSize);
                    }

                    digits = (digits * 10) + letter - '0';
                }

                words = words with { Size = digits };
            }
            else
            {
                words = words with { InPieces = words.InPieces || said.StartsWith("GNU.sparse.", StringComparison.Ordinal) };
                await SkipAsync(value, cancellationToken).ConfigureAwait(false);
            }

            if (await ByteAsync(cancellationToken).ConfigureAwait(false) != '\n')
            {
                throw Broken(NotWords);
            }
        }

        return words;
    }

    private const string NotWords = "an extended header in it does not read";

    private const string NoSize = "a header in it says a size no file has";

    private async Task<string> ValueAsync(long length, CancellationToken cancellationToken)
    {
        if (length > MostOfAName)
        {
            throw TooLong();
        }

        var value = new byte[length];

        for (var index = 0; index < value.Length; index++)
        {
            value[index] = await ByteAsync(cancellationToken).ConfigureAwait(false);
        }

        return Encoding.UTF8.GetString(value);
    }

    /// <summary>How many of the bytes begun are not handed out: those left in the tar, and those read of it already.</summary>
    private long Unread => _left + _filled - _at;

    private void Begin(long length)
    {
        _left = length;
        _padding = (int)((Block - (length % Block)) % Block);
        (_at, _filled) = (0, 0);
    }

    /// <summary>The next byte of a header's own bytes, never past them.</summary>
    private async ValueTask<byte> ByteAsync(CancellationToken cancellationToken)
    {
        if (_at == _filled)
        {
            (_at, _filled) = (0, await ReadAsync(_few, cancellationToken).ConfigureAwait(false));

            if (_filled == 0)
            {
                throw Broken(NotWords);
            }
        }

        return _few[_at++];
    }

    private async Task SkipAsync(long count, CancellationToken cancellationToken)
    {
        while (count > _filled - _at)
        {
            count -= _filled - _at;
            (_at, _filled) = (0, await ReadAsync(_few, cancellationToken).ConfigureAwait(false));

            if (_filled == 0)
            {
                throw Broken(NotWords);
            }
        }

        _at += (int)count;
    }

    /// <summary>Passes over what is left of the bytes begun, and the zeros after them.</summary>
    private async Task PassAsync(CancellationToken cancellationToken)
    {
        while (await ReadAsync(_few, cancellationToken).ConfigureAwait(false) > 0)
        {
        }

        while (_padding > 0)
        {
            _padding -= await SomeAsync(_few.AsMemory(0, _padding), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task BlockAsync(byte[] block, CancellationToken cancellationToken)
    {
        for (var read = 0; read < block.Length;)
        {
            read += await SomeAsync(block.AsMemory(read), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>One byte at the least of the tar, as many as it gives.</summary>
    private async ValueTask<int> SomeAsync(Memory<byte> into, CancellationToken cancellationToken)
        => await ArchiveUnpacking.ReadAsync(async () => await tar.ReadAsync(into, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false) is var read and > 0
            ? read
            : throw new ArchiveRefusedException("it is cut short: a tar ends with a block of zeros, and it has none");

    /// <summary>The size a header says: digits, or, its first bit set, a number of its bytes.</summary>
    private static long Size(ReadOnlySpan<byte> field)
    {
        if ((field[0] & 0x80) == 0)
        {
            return Octal(field) ?? throw Broken(NoSize);
        }

        // The bits above a long's, and its own first, which would make it less than nothing.
        if ((field[0] & 0x7F) != 0 || field[1..4].ContainsAnyExcept((byte)0) || field[4] >= 0x80)
        {
            throw Broken(NoSize);
        }

        return System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(field[4..]);
    }

    /// <summary>A number in octal digits, spaces before it and a space or a zero after it; 0 where there is none, null where it is something else.</summary>
    private static long? Octal(ReadOnlySpan<byte> field)
    {
        var digits = field.TrimStart((byte)' ');
        var end = digits.IndexOfAny((byte)' ', (byte)0);
        var number = 0L;

        foreach (var digit in end < 0 ? digits : digits[..end])
        {
            if (digit is < (byte)'0' or > (byte)'7')
            {
                return null;
            }

            number = (number << 3) + digit - '0';
        }

        return number;
    }

    private static string Text(ReadOnlySpan<byte> field) => Encoding.UTF8.GetString(field.IndexOf((byte)0) is var end and >= 0 ? field[..end] : field);

    private static ArchiveRefusedException Broken(string why) => new($"it is broken: {why}");

    private ArchiveRefusedException TooLong() => new($"its entry {_number} has a name this system holds no entry by");

    /// <summary>What extended headers say of an entry.</summary>
    private readonly record struct Words(string? Name, long? Size, bool InPieces);
}
