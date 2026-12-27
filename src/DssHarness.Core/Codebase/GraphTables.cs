using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A file of sorted tables read by place: the form the codebase graph's lookups are kept in on the disk
/// (<see cref="GraphTablesWriter"/> writes one, <see cref="GraphTables"/> reads it). A table is a tree of blocks, its leaves the
/// entries in the order of their keys' bytes and each level above them the first key of every block beneath with where that
/// block lies, so a lookup reads one block a level and a scan the leaves in turn.
/// </summary>
/// <remarks>
/// Each block is named, where it is pointed at, by its digest, and the last bytes of the file name the directory of its
/// tables the same way: a file cut short, or with one block another's or changed, is found so as that block is read, and never
/// read as something it does not say. A block is deflated where that makes it smaller.
/// </remarks>
internal static class GraphTablesForm
{
    /// <summary>What a file of tables ends with, its form's revision last: one of another form is not read as this one.</summary>
    public static ReadOnlySpan<byte> Mark => "dssgraph"u8;

    /// <summary>The revision of the form this build writes, and the one it reads.</summary>
    public const int Revision = 8;

    /// <summary>How many bytes of entries a block is closed at, a longer entry being a block of its own: what one read of a lookup costs.</summary>
    public const int BlockBytes = 16 * 1024;

    /// <summary>The bytes of a file's end: where its directory lies, that block's digest, the revision and the mark.</summary>
    public static int EndBytes => sizeof(long) + sizeof(int) + FileContentHash.ByteLength + sizeof(int) + Mark.Length;

    /// <summary>The key a table of texts holds <paramref name="text"/> by: its UTF-8 bytes, whose order is the table's.</summary>
    public static byte[] Key(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>How many bytes of a name its key holds whole: one longer is held by its digest, so a table of names grows with how many they are, never with how deep the file nests that declares them.</summary>
    public const int WholeKeyBytes = 256;

    /// <summary>What the key of a name held by its digest begins with: a byte no text's does.</summary>
    private const byte Digested = 0xFF;

    /// <summary>The key a table of names holds <paramref name="name"/> by: itself where it is short, else its digest.</summary>
    public static byte[] NameKey(string name) => Key(name) is { Length: <= WholeKeyBytes } key ? key : [Digested, .. Convert.FromHexString(FileContentHash.OfText(name))];

    /// <summary>The name <paramref name="key"/> holds whole (<see cref="NameKey"/>); null where it holds a digest of it.</summary>
    public static string? NameOf(byte[] key) => key is [Digested, ..] ? null : Encoding.UTF8.GetString(key);

    /// <summary>The number <paramref name="key"/> is (<see cref="Key(int)"/>).</summary>
    public static int Number(ReadOnlySpan<byte> key) => BinaryPrimitives.ReadInt32BigEndian(key);

    /// <summary>The key a table of numbers holds <paramref name="number"/> by, its bytes in the order the numbers are.</summary>
    public static byte[] Key(int number)
    {
        var key = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(key, number);
        return key;
    }
}

/// <summary>Where a block lies in its file, and the digest of its bytes there.</summary>
/// <param name="Offset">Its first byte's place.</param>
/// <param name="Length">How many bytes it is.</param>
/// <param name="Digest">The digest of those bytes.</param>
internal readonly record struct GraphBlockAt(long Offset, int Length, byte[] Digest)
{
    /// <summary>Writes the place to <paramref name="writer"/>.</summary>
    public void Write(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt64(Offset);
        writer.Write7BitEncodedInt(Length);
        writer.Write(Digest);
    }

    /// <summary>The place <see cref="Write"/> wrote.</summary>
    public static GraphBlockAt Read(BinaryReader reader) => new(reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt(), reader.ReadBytes(FileContentHash.ByteLength));
}

/// <summary>
/// Writes a file of tables (<see cref="GraphTablesForm"/>) to a stream, one table after another, holding one block of each level
/// of the table under way and no more of it: what it writes costs by what it is given.
/// </summary>
/// <param name="to">Where the file goes; its writer puts it in place whole (<see cref="IFileSystem.WriteAtomic"/>).</param>
internal sealed class GraphTablesWriter(Stream to)
{
    private readonly List<(string Name, long Count, GraphBlockAt? Root)> _tables = [];
    private long _written;

    /// <summary>Writes the table <paramref name="name"/> of <paramref name="entries"/>, given in the order of their keys' bytes, each key once.</summary>
    /// <param name="name">The table's name in the file.</param>
    /// <param name="entries">The entries.</param>
    /// <exception cref="ArgumentException">A key is not after the one before it, or the table is written already.</exception>
    public void Table(string name, IEnumerable<KeyValuePair<byte[], byte[]>> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(entries);

        if (_tables.Any(table => table.Name == name))
        {
            throw new ArgumentException($"The table '{name}' is written already.", nameof(name));
        }

        var levels = new List<GraphTableBlock> { new() };
        byte[]? before = null;
        long count = 0;

        foreach (var (key, value) in Work.Each(entries))
        {
            before = GraphTableBlock.After(before, key, name);
            count++;
            Put(levels, 0, key, value);
        }

        _tables.Add((name, count, count == 0 ? null : Closed(levels, from: 0)));
    }

    /// <summary>Writes the table <paramref name="name"/>, whose leaves <paramref name="made"/> holds: the very bytes its entries given here would be.</summary>
    /// <param name="name">The table's name in the file.</param>
    /// <param name="made">What was made of its entries.</param>
    /// <exception cref="ArgumentException">The table is written already.</exception>
    public void Table(string name, GraphTableMade made)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(made);

        if (_tables.Any(table => table.Name == name))
        {
            throw new ArgumentException($"The table '{name}' is written already.", nameof(name));
        }

        GraphBlockAt? root = null;

        if (made.Leaves is [var alone])
        {
            root = Placed(alone.Stored);
        }
        else if (made.Leaves.Count > 0)
        {
            var levels = new List<GraphTableBlock> { new() };

            foreach (var leaf in made.Leaves)
            {
                Above(levels, 0, leaf.First, Placed(leaf.Stored));
            }

            root = Closed(levels, from: 1);
        }

        _tables.Add((name, made.Count, root));
    }

    /// <summary>Ends the file: its tables' directory, <paramref name="head"/> with it, then where that lies.</summary>
    /// <param name="head">What the file says of itself: what it was made of.</param>
    public void End(string head)
    {
        ArgumentNullException.ThrowIfNull(head);

        using var held = new MemoryStream();
        using var writer = new BinaryWriter(held, Encoding.UTF8);
        writer.Write(head);
        writer.Write7BitEncodedInt(_tables.Count);

        foreach (var (name, count, root) in _tables)
        {
            writer.Write(name);
            writer.Write7BitEncodedInt64(count);
            root?.Write(writer);
        }

        writer.Flush();
        var directory = Stored(held.ToArray());
        var end = new byte[GraphTablesForm.EndBytes];
        var rest = end.AsSpan();
        BinaryPrimitives.WriteInt64LittleEndian(rest, directory.Offset);
        rest = rest[sizeof(long)..];
        BinaryPrimitives.WriteInt32LittleEndian(rest, directory.Length);
        rest = rest[sizeof(int)..];
        directory.Digest.CopyTo(rest);
        rest = rest[FileContentHash.ByteLength..];
        BinaryPrimitives.WriteInt32LittleEndian(rest, GraphTablesForm.Revision);
        GraphTablesForm.Mark.CopyTo(rest[sizeof(int)..]);
        to.Write(end);
    }

    /// <summary>Puts an entry in the block under way of <paramref name="level"/>, writing that block first where the entry would not lie in it.</summary>
    private void Put(List<GraphTableBlock> levels, int level, byte[] key, byte[] value)
    {
        if (!levels[level].Takes(key, value))
        {
            Up(levels, level);
        }

        levels[level].Put(key, value);
    }

    /// <summary>Writes the block under way of <paramref name="level"/> and puts where it lies in the level above.</summary>
    private void Up(List<GraphTableBlock> levels, int level)
    {
        var (first, bytes) = levels[level].Taken();
        Above(levels, level, first, Stored(bytes));
    }

    /// <summary>Puts <paramref name="at"/>, where a block of <paramref name="level"/> that begins with <paramref name="first"/> lies, in the level above it.</summary>
    private void Above(List<GraphTableBlock> levels, int level, byte[] first, GraphBlockAt at)
    {
        using var held = new MemoryStream();
        using var writer = new BinaryWriter(held);
        at.Write(writer);
        writer.Flush();

        if (levels.Count == level + 1)
        {
            levels.Add(new GraphTableBlock { Level = level + 1 });
        }

        Put(levels, level + 1, first, held.ToArray());
    }

    /// <summary>Writes every block still under way from the level <paramref name="from"/> up, and answers where the table's root lies.</summary>
    private GraphBlockAt Closed(List<GraphTableBlock> levels, int from)
    {
        for (var level = from; ; level++)
        {
            if (level == levels.Count - 1)
            {
                return Stored(levels[level].Taken().Bytes);
            }

            Up(levels, level);
        }
    }

    /// <summary>Writes a block of <paramref name="bytes"/>, deflated where that is shorter, and answers where it lies.</summary>
    private GraphBlockAt Stored(byte[] bytes) => Placed(GraphStoredBlock.Of(bytes));

    /// <summary>Writes <paramref name="block"/>, and answers where it lies.</summary>
    private GraphBlockAt Placed(GraphStoredBlock block)
    {
        var at = new GraphBlockAt(_written, block.Bytes.Length, block.Digest);
        to.Write(block.Bytes);
        _written += block.Bytes.Length;
        return at;
    }
}

/// <summary>A block as its file holds it, wherever in it: its bytes, deflated where that is shorter, and their digest.</summary>
/// <param name="Bytes">The bytes.</param>
/// <param name="Digest">Their digest.</param>
internal readonly record struct GraphStoredBlock(byte[] Bytes, byte[] Digest)
{
    /// <summary>The block of <paramref name="bytes"/>.</summary>
    public static GraphStoredBlock Of(byte[] bytes)
    {
        using var held = new MemoryStream();
        held.WriteByte(1);

        using (var deflating = new DeflateStream(held, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflating.Write(bytes);
        }

        var stored = held.Length <= bytes.Length ? held.ToArray() : [0, .. bytes];
        return new(stored, FileContentHash.BytesOf(stored));
    }
}

/// <summary>A table made of its entries before its place in a file is known (<see cref="GraphTableMaker"/>): its leaves as the file holds them, which no place is part of.</summary>
/// <param name="Leaves">Each leaf, with its first key.</param>
/// <param name="Count">How many entries they hold.</param>
internal sealed record GraphTableMade(IReadOnlyList<(byte[] First, GraphStoredBlock Stored)> Leaves, long Count);

/// <summary>
/// Makes the leaves of a table of the entries it is given, one after another, holding no entry of a leaf that is made: what several tables are made at
/// once by, and what a table whose entries come a part at a time is.
/// </summary>
/// <param name="name">The table's name.</param>
internal sealed class GraphTableMaker(string name)
{
    private readonly List<(byte[] First, GraphStoredBlock Stored)> _leaves = [];
    private readonly GraphTableBlock _block = new();
    private byte[]? _before;
    private long _count;

    /// <summary>Puts <paramref name="value"/> at <paramref name="key"/>.</summary>
    /// <exception cref="ArgumentException">The key is not after the one before it.</exception>
    public void Put(byte[] key, byte[] value)
    {
        Work.Step();
        _before = GraphTableBlock.After(_before, key, name);
        _count++;

        if (!_block.Takes(key, value))
        {
            Close();
        }

        _block.Put(key, value);
    }

    /// <summary>The table of what was put. Nothing is put after.</summary>
    public GraphTableMade Made()
    {
        if (_block.Bytes > 0)
        {
            Close();
        }

        return new(_leaves, _count);
    }

    private void Close()
    {
        var (first, bytes) = _block.Taken();
        _leaves.Add((first, GraphStoredBlock.Of(bytes)));
    }
}

/// <summary>The block under way of one level of a table: each entry's key by what it does not share with the one before it.</summary>
internal sealed class GraphTableBlock
{
    private readonly MemoryStream _held = new();
    private byte[]? _first;
    private byte[] _last = [];

    /// <summary>How many levels lie beneath it: none beneath a leaf.</summary>
    public int Level { get; init; }

    /// <summary>How many bytes of entries it holds.</summary>
    public long Bytes => _held.Length;

    /// <summary>Whether an entry lies in it beside those it holds (<see cref="GraphTablesForm.BlockBytes"/>).</summary>
    public bool Takes(byte[] key, byte[] value) => Bytes == 0 || Bytes + key.Length + value.Length <= GraphTablesForm.BlockBytes;

    /// <summary><paramref name="key"/>, held to be after <paramref name="before"/>, the one before it in the table <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentException">It is not.</exception>
    public static byte[] After(byte[]? before, byte[] key, string name)
        => before is null || before.AsSpan().SequenceCompareTo(key) < 0 ? key : throw new ArgumentException($"The table '{name}' is given a key that is not after the one before it.", nameof(key));

    public void Put(byte[] key, byte[] value)
    {
        using var writer = new BinaryWriter(_held, Encoding.UTF8, leaveOpen: true);

        if (_first is null)
        {
            _first = key;
            writer.Write7BitEncodedInt(Level);
        }

        var shared = _last.AsSpan().CommonPrefixLength(key);
        writer.Write7BitEncodedInt(shared);
        writer.Write7BitEncodedInt(key.Length - shared);
        writer.Write(key.AsSpan(shared));
        writer.Write7BitEncodedInt(value.Length);
        writer.Write(value);
        _last = key;
    }

    /// <summary>The block's first key and bytes, the block begun anew.</summary>
    public (byte[] First, byte[] Bytes) Taken()
    {
        var taken = (_first!, _held.ToArray());
        _held.SetLength(0);
        _first = null;
        _last = [];
        return taken;
    }
}

/// <summary>
/// A file of tables (<see cref="GraphTablesForm"/>) open to be read by place: a lookup reads the blocks on its way, each once and
/// checked against its digest, so it costs by what it finds. Asked by many at once.
/// </summary>
internal sealed class GraphTables
{
    /// <summary>The head of a file that lies over others: what it holds is what changed of theirs (<see cref="GraphLayers"/>).</summary>
    public const string Over = "over";

    private readonly Func<Stream> _open;
    private readonly string _path;
    private readonly ConcurrentDictionary<long, Block> _blocks = new();
    private readonly Dictionary<string, (long Count, GraphBlockAt? Root)> _tables = new(StringComparer.Ordinal);
    private long _read;
    private volatile bool _unread;

    /// <summary>Opens the file at <paramref name="path"/> and reads its directory.</summary>
    /// <param name="files">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <exception cref="InvalidDataException">It is no whole file of tables of this build's form.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public GraphTables(IFileSystem files, string path)
        : this(() => files.OpenRead(path), path)
    {
    }

    /// <summary>Reads the directory of what <paramref name="open"/> opens.</summary>
    /// <param name="open">Opens it, for each block that is read: it is held open for none.</param>
    /// <param name="path">What it is, as a refusal names it.</param>
    /// <exception cref="InvalidDataException">It is no whole file of tables of this build's form.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public GraphTables(Func<Stream> open, string path)
    {
        ArgumentNullException.ThrowIfNull(open);
        _open = open;
        _path = path;

        using var file = open();
        Bytes = file.Length;
        Head = Directory(file);
    }

    /// <summary>How long the file is.</summary>
    public long Bytes { get; }

    /// <summary>The digest of the file's directory, which names every block's: no other file has it.</summary>
    public string Digest { get; private set; } = string.Empty;

    /// <summary>Whether what it holds is what changed of files beneath it.</summary>
    public bool LiesOver => Head == Over;

    /// <summary>What the file says it was made of.</summary>
    public string Head { get; }

    /// <summary>Whether a block of it was met that did not read: of several files read as one, which it was.</summary>
    public bool DidNotRead => _unread;

    /// <summary>How many bytes of the file were read: what the lookups asked of it cost.</summary>
    internal long BytesRead => Interlocked.Read(ref _read);

    /// <summary>How many entries the table <paramref name="name"/> holds; none where the file has no such table.</summary>
    public long Count(string name) => _tables.GetValueOrDefault(name).Count;

    /// <summary>The value the table <paramref name="name"/> holds of <paramref name="key"/>; null where it holds none.</summary>
    /// <exception cref="InvalidDataException">A block on the way is not the one the file named, or could not be read.</exception>
    public ReadOnlyMemory<byte>? Find(string name, byte[] key)
    {
        if (_tables.GetValueOrDefault(name).Root is not { } at)
        {
            return null;
        }

        while (true)
        {
            var block = BlockAt(at);
            var place = block.Of(key);

            if (block.Level == 0)
            {
                // Never by a conditional: null beside a value of bytes is no bytes there, not none.
                if (place >= 0 && block.Entries[place].Key.AsSpan().SequenceEqual(key))
                {
                    return block.Entries[place].Value;
                }

                return null;
            }

            if (place < 0)
            {
                return null;
            }

            at = block.Beneath[place];
        }
    }

    /// <summary>Every entry of the table <paramref name="name"/> in the order of their keys, each block read as it is reached.</summary>
    /// <exception cref="InvalidDataException">A block is not the one the file named, or could not be read.</exception>
    public IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>> Each(string name) => From(name, []);

    /// <summary>Every entry of the table <paramref name="name"/> whose key is not before <paramref name="key"/>, in the order of the keys: the blocks before it are not read, nor one after the last entry taken.</summary>
    /// <param name="name">The table.</param>
    /// <param name="key">The key.</param>
    public IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>> From(string name, byte[] key)
    {
        if (_tables.GetValueOrDefault(name).Root is not { } root)
        {
            yield break;
        }

        // The blocks still to be read, the next one last: a level's blocks are put there as their parent is read.
        var left = new Stack<GraphBlockAt>([root]);

        while (left.TryPop(out var at))
        {
            var block = BlockAt(at);
            var first = Math.Max(0, block.Of(key));

            if (block.Level > 0)
            {
                for (var place = block.Entries.Count - 1; place >= first; place--)
                {
                    left.Push(block.Beneath[place]);
                }

                continue;
            }

            for (var place = first; place < block.Entries.Count; place++)
            {
                if (block.Entries[place].Key.AsSpan().SequenceCompareTo(key) >= 0)
                {
                    yield return block.Entries[place];
                }
            }
        }
    }

    /// <summary>Lets go of every block read: each is read again where it is next asked.</summary>
    public void LetGo() => _blocks.Clear();

    /// <summary>Reads the file's end and its directory, and answers what the file says of itself.</summary>
    private string Directory(Stream file)
    {
        var end = new byte[GraphTablesForm.EndBytes];

        if (Bytes < end.Length)
        {
            throw Unread("it is shorter than the end of one");
        }

        file.Position = Bytes - end.Length;
        file.ReadExactly(end);
        var rest = end.AsSpan();

        if (!rest[^GraphTablesForm.Mark.Length..].SequenceEqual(GraphTablesForm.Mark))
        {
            throw Unread("it does not end as one");
        }

        var offset = BinaryPrimitives.ReadInt64LittleEndian(rest);
        var length = BinaryPrimitives.ReadInt32LittleEndian(rest[sizeof(long)..]);
        var digest = rest.Slice(sizeof(long) + sizeof(int), FileContentHash.ByteLength).ToArray();

        if (BinaryPrimitives.ReadInt32LittleEndian(rest[(sizeof(long) + sizeof(int) + FileContentHash.ByteLength)..]) is var revision && revision != GraphTablesForm.Revision)
        {
            throw Unread($"its form is of revision {revision}, and this build reads {GraphTablesForm.Revision}");
        }

        Digest = Convert.ToHexStringLower(digest);
        using var reader = new BinaryReader(new MemoryStream(Read(new GraphBlockAt(offset, length, digest))), Encoding.UTF8);
        var head = reader.ReadString();

        for (var left = reader.Read7BitEncodedInt(); left > 0; left--)
        {
            var name = reader.ReadString();
            var count = reader.Read7BitEncodedInt64();
            _tables.Add(name, (count, count == 0 ? null : GraphBlockAt.Read(reader)));
        }

        return head;
    }

    private Block BlockAt(GraphBlockAt at) => _blocks.GetOrAdd(at.Offset, _ => new Block(Read(at)));

    /// <summary>
    /// The bytes of the block at <paramref name="at"/> as they were given to be written, once they are the ones the file named. A file that went, was cut short or is another's to read
    /// since it was opened does not read, as one that says something else does not: what reads it need not tell the two apart, nor from a failure of what it writes meanwhile.
    /// </summary>
    private byte[] Read(GraphBlockAt at)
    {
        try
        {
            return Stored(at);
        }
        catch (InvalidDataException)
        {
            _unread = true;
            throw;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _unread = true;
            throw new InvalidDataException($"'{_path}', a file of the graph's lookups, could not be read: {ex.Message}", ex);
        }
    }

    private byte[] Stored(GraphBlockAt at)
    {
        if (at.Offset < 0 || at.Length <= 0 || at.Length > Bytes - at.Offset)
        {
            throw Unread("a block lies past its end");
        }

        var stored = new byte[at.Length];

        using (var file = _open())
        {
            file.Position = at.Offset;
            file.ReadExactly(stored);
        }

        Interlocked.Add(ref _read, stored.Length);

        if (!FileContentHash.BytesOf(stored).AsSpan().SequenceEqual(at.Digest))
        {
            throw Unread($"the {stored.Length} bytes at {at.Offset} are not the block it names there");
        }

        if (stored[0] == 0)
        {
            return stored[1..];
        }

        using var inflated = new MemoryStream();
        using var inflating = new DeflateStream(new MemoryStream(stored, 1, stored.Length - 1), CompressionMode.Decompress);
        inflating.CopyTo(inflated);
        return inflated.ToArray();
    }

    private InvalidDataException Unread(string why) => new($"'{_path}' is no whole file of the graph's lookups: {why}");

    /// <summary>A block's entries, each with its key whole.</summary>
    private sealed class Block
    {
        public Block(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            Level = reader.Read7BitEncodedInt();
            var last = Array.Empty<byte>();

            while (reader.BaseStream.Position < bytes.Length)
            {
                var shared = reader.Read7BitEncodedInt();
                last = [.. last.AsSpan(0, shared), .. reader.ReadBytes(reader.Read7BitEncodedInt())];
                var length = reader.Read7BitEncodedInt();
                var value = (int)reader.BaseStream.Position;
                Entries.Add(new(last, bytes.AsMemory(value, length)));

                if (Level > 0)
                {
                    Beneath.Add(GraphBlockAt.Read(reader));
                }

                reader.BaseStream.Position = value + length;
            }
        }

        /// <summary>How many levels lie beneath it.</summary>
        public int Level { get; }

        public List<KeyValuePair<byte[], ReadOnlyMemory<byte>>> Entries { get; } = [];

        /// <summary>The block each entry of one that has levels beneath it names, read once with them: every key looked for goes by one. None of a block of the last level.</summary>
        public List<GraphBlockAt> Beneath { get; } = [];

        /// <summary>The place of the last entry whose key is <paramref name="key"/> or before it; -1 where every key is after it.</summary>
        public int Of(byte[] key)
        {
            var (low, high) = (0, Entries.Count);

            while (low < high)
            {
                var middle = low + ((high - low) / 2);

                if (Entries[middle].Key.AsSpan().SequenceCompareTo(key) <= 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low - 1;
        }
    }
}
