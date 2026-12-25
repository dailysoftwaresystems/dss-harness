using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>How the entries of one key, in the files of a graph's lookups that lie one over another, make the one that is read.</summary>
internal enum GraphLayered
{
    /// <summary>The newest file's is the entry; one of no bytes says the key is gone.</summary>
    Newest,

    /// <summary>The entry is a set of numbers, of which each file says those it takes out and those it puts in (<see cref="GraphNumbers"/>).</summary>
    Numbers,

    /// <summary>The entry is a count, to which each file adds.</summary>
    Count,
}

/// <summary>
/// A graph's lookups as they are read: a file made whole and, over it, one for each change written since that is not folded in
/// yet (<see cref="GraphLookupsWriter"/>), the newest last. What a key holds is what the files say of it together, by the rule
/// of its table (<see cref="GraphLookupTables.LayeredAs"/>), so a change is written as what it changed.
/// </summary>
/// <param name="files">The files, the oldest first.</param>
internal sealed class GraphLayers(IReadOnlyList<GraphTables> files)
{
    /// <summary>What <paramref name="table"/> holds at <paramref name="key"/>, of a table whose newest entry is the one; null where it holds none.</summary>
    public ReadOnlyMemory<byte>? Find(string table, byte[] key)
    {
        for (var at = files.Count - 1; at >= 0; at--)
        {
            // Never by a conditional: null beside a value of bytes is no bytes there, not none.
            if (files[at].Find(table, key) is { } value)
            {
                if (value.Length == 0)
                {
                    return null;
                }

                return value;
            }
        }

        return null;
    }

    /// <summary>The numbers <paramref name="table"/> holds at <paramref name="key"/>, in their order.</summary>
    public IReadOnlyList<int> Numbers(string table, byte[] key) => GraphNumbers.Of(Alike(table, key));

    /// <summary>Those numbers in no order, each read as it is come to (<see cref="GraphNumbers.Each"/>).</summary>
    public IEnumerable<int> EachNumber(string table, byte[] key) => GraphNumbers.Each(Alike(table, key));

    private IReadOnlyList<ReadOnlyMemory<byte>> Alike(string table, byte[] key)
        => [.. files.Select(file => file.Find(table, key)).Where(value => value is not null).Select(value => value!.Value)];

    /// <summary>The count <paramref name="table"/> holds at <paramref name="key"/>; 0 where it holds none.</summary>
    public int Count(string table, byte[] key) => files.Sum(file => file.Find(table, key) is { } value ? GraphNumbers.CountOf(value) : 0);

    /// <summary>Every entry of <paramref name="table"/>, in the order of its keys.</summary>
    public IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>> Each(string table) => Merged(files, table, over: false);

    /// <summary>Every entry of <paramref name="table"/> whose key begins with <paramref name="beginning"/>, in the order of its keys: those alone are read.</summary>
    public IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>> Beginning(string table, byte[] beginning)
        => Merged([.. files.Select(file => file.From(table, beginning).TakeWhile(entry => entry.Key.AsSpan().StartsWith(beginning)))], GraphLookupTables.LayeredAs(table), over: false);

    /// <summary>
    /// The entries of <paramref name="table"/> as <paramref name="files"/> make them together, in the order of its keys: what is read of them, and what the one file they are
    /// folded into holds. Where that file lies <paramref name="over"/> another, what is gone is still said.
    /// </summary>
    public static IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>> Merged(IReadOnlyList<GraphTables> files, string table, bool over)
        => files.Count == 1 && (over || !files[0].LiesOver) ? files[0].Each(table) : Merged([.. files.Select(file => file.Each(table))], GraphLookupTables.LayeredAs(table), over);

    private static IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>> Merged(IReadOnlyList<IEnumerable<KeyValuePair<byte[], ReadOnlyMemory<byte>>>> each, GraphLayered layered, bool over)
    {
        // The next entry of each file, by its key, then its file's age: the entries of one key come together, the oldest first.
        var next = new PriorityQueue<IEnumerator<KeyValuePair<byte[], ReadOnlyMemory<byte>>>, (byte[] Key, int Age)>(Comparer<(byte[] Key, int Age)>.Create(static (one, other)
            => one.Key.AsSpan().SequenceCompareTo(other.Key) is var key and not 0 ? key : one.Age.CompareTo(other.Age)));

        try
        {
            for (var age = 0; age < each.Count; age++)
            {
                Take(each[age].GetEnumerator(), age);
            }

            while (next.TryDequeue(out var first, out var at))
            {
                var alike = new List<ReadOnlyMemory<byte>> { first.Current.Value };
                Take(first, at.Age);

                while (next.TryPeek(out var following, out var then) && then.Key.AsSpan().SequenceEqual(at.Key))
                {
                    _ = next.Dequeue();
                    alike.Add(following.Current.Value);
                    Take(following, then.Age);
                }

                if (Made(alike, layered, over) is { } value)
                {
                    yield return new(at.Key, value);
                }
            }
        }
        finally
        {
            foreach (var (left, _) in next.UnorderedItems)
            {
                left.Dispose();
            }
        }

        void Take(IEnumerator<KeyValuePair<byte[], ReadOnlyMemory<byte>>> entries, int age)
        {
            if (entries.MoveNext())
            {
                next.Enqueue(entries, (entries.Current.Key, age));
            }
            else
            {
                entries.Dispose();
            }
        }
    }

    /// <summary>What <paramref name="alike"/>, one key's entries, the oldest first, make together; null where that is nothing to hold.</summary>
    private static ReadOnlyMemory<byte>? Made(IReadOnlyList<ReadOnlyMemory<byte>> alike, GraphLayered layered, bool over)
    {
        switch (layered)
        {
            case GraphLayered.Count:
                var count = alike.Sum(GraphNumbers.CountOf);

                if (count == 0)
                {
                    return null;
                }

                return GraphNumbers.CountWritten(count);

            case GraphLayered.Numbers:
                return GraphNumbers.Together(alike, over);

            default:
                if (alike[^1].Length == 0 && !over)
                {
                    return null;
                }

                return alike[^1];
        }
    }
}

/// <summary>A set of numbers as an entry of a graph's lookups holds it: those it takes out of what lies beneath it and those it puts in, each as how far past the one before it.</summary>
internal static class GraphNumbers
{
    /// <summary>The entry that takes out <paramref name="gone"/> and puts in <paramref name="come"/>.</summary>
    public static byte[] Written(IEnumerable<int> gone, IEnumerable<int> come) => GraphBytes.Written(writer =>
    {
        Rise(writer, gone);
        Rise(writer, come);
    });

    /// <summary>Writes <paramref name="numbers"/> as <see cref="Rising"/> reads them.</summary>
    private static void Rise(BinaryWriter writer, IEnumerable<int> numbers)
    {
        int[] rising = [.. numbers];
        Array.Sort(rising);
        writer.Write7BitEncodedInt(rising.Length);
        var at = -1;

        foreach (var number in rising)
        {
            Work.Step();
            writer.Write7BitEncodedInt(number - at);
            at = number;
        }
    }

    /// <summary>The numbers <paramref name="alike"/>, the entries of one key, the oldest first, hold together, in their order.</summary>
    public static IReadOnlyList<int> Of(IReadOnlyList<ReadOnlyMemory<byte>> alike)
        => alike.Count == 0 ? [] : alike.Count == 1 ? Read(alike[0]).Come : [.. Folded(alike).Come.Order()];

    /// <summary>
    /// Those numbers, the newest entry's first, each read as it is come to: what asks only whether one is there that it does not know
    /// stops at the first, however many there are.
    /// </summary>
    public static IEnumerable<int> Each(IReadOnlyList<ReadOnlyMemory<byte>> alike)
    {
        // What a newer entry takes out or puts in is told by that one.
        var told = new HashSet<int>();

        for (var at = alike.Count - 1; at >= 0; at--)
        {
            using var reader = GraphBytes.Reading(alike[at]);
            var gone = Rising(reader).ToList();

            foreach (var number in Rising(reader))
            {
                if (at == 0 ? !told.Contains(number) : told.Add(number))
                {
                    yield return number;
                }
            }

            told.UnionWith(gone);
        }
    }

    /// <summary>The one entry that says what <paramref name="alike"/> do; null where that is nothing. What they take out is said only where the entry lies <paramref name="over"/> another.</summary>
    public static ReadOnlyMemory<byte>? Together(IReadOnlyList<ReadOnlyMemory<byte>> alike, bool over)
    {
        var (gone, come) = Folded(alike);

        if (come.Count == 0 && (!over || gone.Count == 0))
        {
            return null;
        }

        return Written(over ? gone : [], come);
    }

    private static (HashSet<int> Gone, HashSet<int> Come) Folded(IReadOnlyList<ReadOnlyMemory<byte>> alike)
    {
        var (gone, come) = (new HashSet<int>(), new HashSet<int>());

        foreach (var (without, with) in alike.Select(Read))
        {
            gone.UnionWith(without);
            come.ExceptWith(without);
            come.UnionWith(with);
        }

        return (gone, come);
    }

    private static (List<int> Gone, List<int> Come) Read(ReadOnlyMemory<byte> value)
    {
        using var reader = GraphBytes.Reading(value);
        return ([.. Rising(reader)], [.. Rising(reader)]);
    }

    /// <summary>The numbers of one list of an entry, each read as it is come to: a list is read whole before the one after it.</summary>
    private static IEnumerable<int> Rising(BinaryReader reader)
    {
        var at = -1;

        for (var left = reader.Read7BitEncodedInt(); left > 0; left--)
        {
            Work.Step();
            yield return at += reader.Read7BitEncodedInt();
        }
    }

    /// <summary>The entry that adds <paramref name="count"/>, which may be less than none.</summary>
    public static byte[] CountWritten(int count) => GraphBytes.Written(writer => writer.Write7BitEncodedInt((count << 1) ^ (count >> 31)));

    /// <summary>What an entry adds.</summary>
    public static int CountOf(ReadOnlyMemory<byte> value)
    {
        using var reader = GraphBytes.Reading(value);
        var held = reader.Read7BitEncodedInt();
        return (int)((uint)held >> 1) ^ -(held & 1);
    }
}

/// <summary>How a value of a graph's lookups is written and read: numbers in as few bytes as they need, a list after its length, what may be none after whether it is there.</summary>
internal static class GraphBytes
{
    /// <summary>The bytes <paramref name="write"/> writes.</summary>
    public static byte[] Written(Action<BinaryWriter> write)
    {
        using var held = new MemoryStream();
        using var writer = new BinaryWriter(held, Encoding.UTF8);
        write(writer);
        writer.Flush();
        return held.ToArray();
    }

    /// <summary>The bytes of <paramref name="all"/>, each written by <paramref name="write"/>.</summary>
    public static byte[] Listing<T>(IEnumerable<T> all, Action<BinaryWriter, T> write) => Written(writer => List(writer, all, write));

    /// <summary>Writes <paramref name="all"/> after how many they are.</summary>
    public static void List<T>(BinaryWriter writer, IEnumerable<T> all, Action<BinaryWriter, T> write)
    {
        T[] each = [.. all];
        writer.Write7BitEncodedInt(each.Length);

        foreach (var one in Work.Each(each))
        {
            write(writer, one);
        }
    }

    /// <summary>Writes <paramref name="value"/> after whether it is there.</summary>
    public static void Optional<T>(BinaryWriter writer, T? value, Action<BinaryWriter, T> write)
        where T : class
    {
        writer.Write(value is not null);

        if (value is not null)
        {
            write(writer, value);
        }
    }

    /// <summary>What <see cref="Optional{T}(BinaryWriter, T, Action{BinaryWriter, T})"/> wrote.</summary>
    public static T? Optional<T>(BinaryReader reader, Func<BinaryReader, T> read)
        where T : class
        => reader.ReadBoolean() ? read(reader) : null;

    /// <summary>Writes <paramref name="text"/> as what it keeps of the beginning of <paramref name="other"/> and the rest; whole where that is null.</summary>
    public static void Against(BinaryWriter writer, string text, string? other)
    {
        var kept = text.AsSpan().CommonPrefixLength(other);

        // Never between the two halves of a pair, which no text holds alone.
        kept -= kept > 0 && char.IsHighSurrogate(text[kept - 1]) ? 1 : 0;
        writer.Write7BitEncodedInt(kept);
        writer.Write(text[kept..]);
    }

    /// <summary>What <see cref="Against(BinaryWriter, string, string?)"/> wrote against <paramref name="other"/>.</summary>
    public static string Against(BinaryReader reader, string? other)
    {
        var kept = reader.Read7BitEncodedInt();
        return string.Concat(other.AsSpan(0, kept), reader.ReadString());
    }

    /// <summary>A reader of <paramref name="value"/>.</summary>
    public static BinaryReader Reading(ReadOnlyMemory<byte> value)
        => new(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(value, out var held) ? new MemoryStream(held.Array!, held.Offset, held.Count, writable: false) : new MemoryStream(value.ToArray()), Encoding.UTF8);

    /// <summary>The list <paramref name="value"/> is.</summary>
    public static List<T> Listed<T>(ReadOnlyMemory<byte> value, Func<BinaryReader, T> read)
    {
        using var reader = Reading(value);
        return Listed(reader, read);
    }

    /// <summary>What <see cref="List"/> wrote.</summary>
    public static List<T> Listed<T>(BinaryReader reader, Func<BinaryReader, T> read)
    {
        var all = new List<T>();

        for (var left = reader.Read7BitEncodedInt(); left > 0; left--)
        {
            Work.Step();
            all.Add(read(reader));
        }

        return all;
    }
}
