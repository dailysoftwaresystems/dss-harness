using System.Collections.Immutable;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What a link answers and keeps (<see cref="ILinkKept"/>), held in tables a row makes of a whole link and changes by each patch
/// (<see cref="LinkPatch"/>) as the record on the disk is: a row holds it to be what a whole link of the tree as it stands leaves.
/// </summary>
internal sealed class LinkKeptHeld : ILinkKept
{
    private readonly Dictionary<uint, HashSet<string>> _holding = [];
    private readonly Dictionary<uint, HashSet<string>> _reading = [];
    private readonly Dictionary<uint, HashSet<string>> _joining = [];
    private readonly Dictionary<uint, HashSet<uint>> _through = [];

    /// <summary>What <paramref name="linked"/>, a link of a whole tree, answers and keeps.</summary>
    public LinkKeptHeld(CodeGraphLinked linked)
    {
        var keeping = LinkKeeping.Of(linked);

        Under(_holding, keeping.Holds);
        Under(_reading, keeping.Reads.Files);
        Under(_joining, keeping.Reads.Joins);
        Under(_through, keeping.Reads.Parts);
        Given = keeping.Given.ToDictionary(given => given.Of, given => given.Times, StringComparer.Ordinal);
        Nodes = linked.Symbols.ToDictionary(node => node.Id, StringComparer.Ordinal);
        Edges = linked.Edges.ToImmutableSortedSet(KeptOutput.EdgeOrder).ToBuilder();
        External = linked.External.ToDictionary(StringComparer.Ordinal);
        Signs = linked.Signs.ToDictionary(StringComparer.Ordinal);
        Kinds = linked.Kinds!.ToDictionary(StringComparer.Ordinal);
        Schemes = linked.Schemes!.ToDictionary(StringComparer.Ordinal);

        static void Under<T>(Dictionary<uint, HashSet<T>> into, IEnumerable<KeyValuePair<T, HashSet<uint>>> from)
        {
            foreach (var (one, keys) in from)
            {
                foreach (var key in keys)
                {
                    (into.TryGetValue(key, out var held) ? held : into[key] = []).Add(one);
                }
            }
        }
    }

    public Dictionary<string, CodeGraphSymbol> Nodes { get; }

    public ImmutableSortedSet<CodeEdge>.Builder Edges { get; }

    public Dictionary<string, int> External { get; }

    public Dictionary<string, IReadOnlyList<string>> Signs { get; }

    public Dictionary<string, int> Kinds { get; }

    public Dictionary<string, int> Schemes { get; }

    public Dictionary<string, IReadOnlyList<int>> Given { get; }

    /// <summary>Who holds each key, in order: what two records are held to one another by.</summary>
    public IReadOnlyList<string> Holds => [.. _holding.Where(key => key.Value.Count > 0).OrderBy(key => key.Key).Select(key => $"{key.Key}: {string.Join(' ', key.Value.Order(StringComparer.Ordinal))}")];

    /// <summary>The files that read each key, itself or through any part of reads, but those whose joins alone do.</summary>
    public Dictionary<uint, HashSet<string>> Readers => ReadersIn(_reading);

    /// <summary>The files whose joins read each key, so.</summary>
    public Dictionary<uint, HashSet<string>> Joiners => ReadersIn(_joining);

    private Dictionary<uint, HashSet<string>> ReadersIn(Dictionary<uint, HashSet<string>> reading)
        => reading.Keys.Concat(_through.Keys).Distinct().ToDictionary(key => key, key =>
        {
            var (files, met, pending) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<uint>(), new Stack<uint>([key]));

            while (pending.TryPop(out var at))
            {
                if (met.Add(at))
                {
                    files.UnionWith(reading.GetValueOrDefault(at) ?? []);
                    ((ILinkKept)this).ReadThrough(at).Select(LinkKeyHash.Part).ToList().ForEach(pending.Push);
                }
            }

            return files;
        });

    /// <summary>Makes <paramref name="patch"/> of it.</summary>
    public void Take(LinkPatch patch)
    {
        foreach (var (id, node) in patch.Nodes)
        {
            Put(Nodes, id, node);
        }

        foreach (var (place, edge) in patch.Edges)
        {
            Edges.Remove(new CodeEdge(place.From, place.To, place.Kind, place.Line, CodeConfidences.Exact));

            if (edge is not null)
            {
                Edges.Add(edge);
            }
        }

        foreach (var (id, count) in patch.External)
        {
            Counted(External, id, count);
        }

        foreach (var (id, signs) in patch.Signs)
        {
            Put(Signs, id, signs.Count > 0 ? signs : null);
        }

        foreach (var (kind, by) in patch.Kinds)
        {
            Counted(Kinds, kind, Kinds.GetValueOrDefault(kind) + by);
        }

        foreach (var (scheme, by) in patch.Schemes)
        {
            Counted(Schemes, scheme, Schemes.GetValueOrDefault(scheme) + by);
        }

        foreach (var (what, times) in patch.Given)
        {
            Put(Given, what, times);
        }

        Moved(_holding, patch.Holds);
        Moved(_reading, patch.Reads);
        Moved(_joining, patch.Joins);
        Moved(_through, patch.Through);

        static void Put<T>(Dictionary<string, T> into, string key, T? value)
            where T : class
        {
            if (value is null)
            {
                Assert.True(into.Remove(key), key);
            }
            else
            {
                into[key] = value;
            }
        }

        static void Counted(Dictionary<string, int> into, string key, int count)
        {
            if (count == 0)
            {
                into.Remove(key);
            }
            else
            {
                into[key] = count;
            }
        }

        static void Moved<T>(Dictionary<uint, HashSet<T>> into, LinkMoved<T> moved)
        {
            foreach (var (key, gone) in moved.Gone)
            {
                into.GetValueOrDefault(key)?.ExceptWith(gone);
            }

            foreach (var (key, come) in moved.Come)
            {
                (into.TryGetValue(key, out var held) ? held : into[key] = []).UnionWith(come);
            }
        }
    }

    IReadOnlyCollection<string> ILinkKept.Holding(uint key) => _holding.GetValueOrDefault(key) ?? [];

    IEnumerable<string> ILinkKept.Reading(uint key) => _reading.GetValueOrDefault(key) ?? [];

    IEnumerable<string> ILinkKept.Joining(uint key) => _joining.GetValueOrDefault(key) ?? [];

    IEnumerable<uint> ILinkKept.ReadThrough(uint key) => _through.GetValueOrDefault(key) ?? [];

    CodeGraphSymbol? ILinkKept.Node(string id) => Nodes.GetValueOrDefault(id);

    IEnumerable<CodeEdge> ILinkKept.Leaving(string id) => Edges.Where(edge => edge.From == id);

    IEnumerable<CodeEdge> ILinkKept.Reaching(string id) => Edges.Where(edge => edge.To == id);

    int ILinkKept.External(string id) => External.GetValueOrDefault(id);

    IReadOnlyList<string> ILinkKept.Signs(string id) => Signs.GetValueOrDefault(id) ?? [];

    IReadOnlyList<int>? ILinkKept.Given(string what) => Given.GetValueOrDefault(what);
}
