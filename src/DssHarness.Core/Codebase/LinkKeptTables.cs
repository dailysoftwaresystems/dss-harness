using System.Buffers.Binary;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a link keeps for a change of its tree to be linked from, as the tables of a graph's lookups hold it: who holds and reads
/// each key, by its hash (<see cref="LinkKeyHash"/>), and how often what was given more than once was. A whole link's
/// (<see cref="LinkKeeping"/>), or what a change moved of it (<see cref="LinkPatch"/>).
/// </summary>
/// <param name="entries">Makes the entries of a table, given a file's number.</param>
internal sealed class LinkKeptEntries(Func<string, Func<string, int>, IEnumerable<KeyValuePair<byte[], byte[]>>> entries)
{
    /// <summary>The entries of <paramref name="table"/>, in the order of their keys, each file by the number <paramref name="numberOf"/> gives it.</summary>
    public IEnumerable<KeyValuePair<byte[], byte[]>> Of(string table, Func<string, int> numberOf) => entries(table, numberOf);

    /// <summary>All <paramref name="keeping"/> holds.</summary>
    public static LinkKeptEntries Whole(LinkKeeping keeping) => new((table, numberOf) => table switch
    {
        GraphLookupTables.Holds => Under(keeping.Holds.Select(file => (numberOf(file.Key), file.Value))),
        GraphLookupTables.Reads => Under(keeping.Reads.Files.Select(file => (numberOf(file.Key), file.Value))),
        GraphLookupTables.Joins => Under(keeping.Reads.Joins.Select(file => (numberOf(file.Key), file.Value))),
        GraphLookupTables.Through => Under(keeping.Reads.Parts.Select(part => ((int)part.Key, part.Value))),
        _ => Given(keeping.Given.Select(given => KeyValuePair.Create(given.Of, (IReadOnlyList<int>?)given.Times))),
    });

    /// <summary>What <paramref name="patch"/> moved.</summary>
    public static LinkKeptEntries Moved(LinkPatch patch) => new((table, numberOf) => table switch
    {
        GraphLookupTables.Holds => Moved(patch.Holds, numberOf),
        GraphLookupTables.Reads => Moved(patch.Reads, numberOf),
        GraphLookupTables.Joins => Moved(patch.Joins, numberOf),
        GraphLookupTables.Through => Moved(patch.Through, static part => (int)part),
        _ => Given(patch.Given),
    });

    /// <summary>The key of a table of <paramref name="hash"/>es: their bytes in the order they count.</summary>
    public static byte[] Key(uint hash)
    {
        var key = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(key, hash);
        return key;
    }

    /// <summary>The key of what is given of the name <paramref name="what"/> (<see cref="OutputGiven"/>): the first 16 bytes of its digest, which no two share.</summary>
    public static byte[] Key(string what) => Convert.FromHexString(FileContentHash.OfText(what).AsSpan(0, 32));

    /// <summary>Each key with the numbers of those that stand under it.</summary>
    private static IEnumerable<KeyValuePair<byte[], byte[]>> Under(IEnumerable<(int Number, HashSet<uint> Keys)> all)
    {
        // Each pair as one number that orders by the key, then by who stands under it.
        var pairs = all.SelectMany(one => one.Keys.Select(key => ((ulong)key << 32) | (uint)one.Number)).ToArray();
        Array.Sort(pairs);

        for (var at = 0; at < pairs.Length;)
        {
            var (key, numbers) = ((uint)(pairs[at] >> 32), new List<int>());

            for (; at < pairs.Length && (uint)(pairs[at] >> 32) == key; at++)
            {
                Work.Step();
                numbers.Add((int)(uint)pairs[at]);
            }

            yield return new(Key(key), GraphNumbers.Written([], numbers));
        }
    }

    private static IEnumerable<KeyValuePair<byte[], byte[]>> Moved<T>(LinkMoved<T> moved, Func<T, int> numberOf)
        => Work.Each(moved.Gone.Keys.Union(moved.Come.Keys).Order())
            .Select(key => KeyValuePair.Create(Key(key), GraphNumbers.Written((moved.Gone.GetValueOrDefault(key) ?? []).Select(numberOf), (moved.Come.GetValueOrDefault(key) ?? []).Select(numberOf))));

    /// <summary>How often each thing is given; one given once, or no more, holds nothing.</summary>
    private static IEnumerable<KeyValuePair<byte[], byte[]>> Given(IEnumerable<KeyValuePair<string, IReadOnlyList<int>?>> given)
        => Work.Each(given).Select(one => KeyValuePair.Create(Key(one.Key), one.Value is { } times ? GraphBytes.Listing(times, static (value, count) => value.Write7BitEncodedInt(count)) : []))
            .OrderBy(entry => entry.Key, GraphLookupsWriter.ByBytes);
}

/// <summary>What the link a graph's lookups were written of answers and keeps (<see cref="ILinkKept"/>), read from them by place.</summary>
/// <param name="lookups">The lookups, which hold it (<see cref="GraphLookupsMade.Schemes"/>).</param>
internal sealed class LinkKeptFile(GraphLookupsFile lookups) : ILinkKept
{
    private readonly GraphLayers _tables = lookups.Kept.Read;

    /// <summary>
    /// The lookups <paramref name="kept"/>, read for a change to be linked from: a part of them that does not read ends it
    /// (<see cref="InvalidDataException"/>), for nothing else in this process answers in their place.
    /// </summary>
    public static GraphLookupsFile Open(GraphLookupsKept kept)
    {
        var why = "a part of them does not read";
        return new(kept, _ => null, () => throw new InvalidDataException(why), said => why = said);
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<string> Holding(uint key) => [.. _tables.Numbers(GraphLookupTables.Holds, LinkKeptEntries.Key(key)).Select(lookups.PathAt)];

    /// <inheritdoc/>
    public IEnumerable<string> Reading(uint key) => _tables.EachNumber(GraphLookupTables.Reads, LinkKeptEntries.Key(key)).Select(lookups.PathAt);

    /// <inheritdoc/>
    public IEnumerable<string> Joining(uint key) => _tables.EachNumber(GraphLookupTables.Joins, LinkKeptEntries.Key(key)).Select(lookups.PathAt);

    /// <inheritdoc/>
    public IEnumerable<uint> ReadThrough(uint key) => _tables.EachNumber(GraphLookupTables.Through, LinkKeptEntries.Key(key)).Select(part => (uint)part);

    /// <inheritdoc/>
    public CodeGraphSymbol? Node(string id)
        => lookups.NodeOf(id) is { } node ? new CodeGraphSymbol(node.Id, node.Kind, [.. node.Paths.Select(lookups.PathAt)]) { Names = node.Names, Set = node.Set } : null;

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> Leaving(string id) => lookups.Out(id);

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> Reaching(string id) => lookups.In(id);

    /// <inheritdoc/>
    public int External(string id) => lookups.NodeOf(id)?.External ?? 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> Signs(string id) => lookups.NodeOf(id)?.Signs ?? [];

    /// <inheritdoc/>
    public IReadOnlyList<int>? Given(string what)
        => _tables.Find(GraphLookupTables.Given, LinkKeptEntries.Key(what)) is { } times ? GraphBytes.Listed(times, static reader => reader.Read7BitEncodedInt()) : null;
}
