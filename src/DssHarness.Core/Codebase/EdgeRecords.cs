using System.Collections.Frozen;

namespace DssHarness.Core.Codebase;

/// <summary>
/// One edge as a link that is written alone holds it: its two nodes by number, its kind, its line and how sure it is, in 16 bytes. Two are in
/// the one order of edges (<see cref="KeptOutput.EdgeOrder"/>) as their two halves are, where the numbers of the nodes are in the order of
/// their ids; those of one place stand together then, the surest first.
/// </summary>
/// <param name="Ends">The node it leaves, then the node it reaches.</param>
/// <param name="Rest">Its kind, its line and how sure it is.</param>
internal readonly record struct EdgeRecord(ulong Ends, ulong Rest)
{
    /// <summary>Every kind of edge, in ordinal order: a record holds a kind by its place here.</summary>
    private static readonly string[] Kinds = [.. CodeEdgeKinds.All.Order(StringComparer.Ordinal)];

    private static readonly FrozenDictionary<string, int> KindAt = Kinds.Select((kind, at) => (kind, at)).ToFrozenDictionary(one => one.kind, one => one.at, StringComparer.Ordinal);

    /// <summary>What has a line below none come before every other: a line is counted from the least a number holds.</summary>
    private const uint LowestLine = 0x8000_0000;

    /// <summary>The edge <paramref name="edge"/> between the nodes numbered <paramref name="from"/> and <paramref name="to"/>.</summary>
    public static EdgeRecord Of(int from, int to, CodeEdge edge)
        => new(Between(from, to), ((ulong)KindAt[edge.Kind] << 40) | ((ulong)((uint)edge.Line ^ LowestLine) << 8) | (uint)CodeConfidences.Rank(edge.Confidence));

    /// <summary>The number of the node it leaves.</summary>
    public int From => (int)(Ends >> 32);

    /// <summary>The number of the node it reaches.</summary>
    public int To => (int)(uint)Ends;

    /// <summary>Its kind.</summary>
    public string Kind => Kinds[(int)(Rest >> 40)];

    /// <summary>Its line.</summary>
    public int Line => (int)((uint)(Rest >> 8) ^ LowestLine);

    /// <summary>How sure it is, by rank (<see cref="CodeConfidences.All"/>).</summary>
    public int Rank => (int)(Rest & 0xff);

    /// <summary>The same edge between the nodes of the numbers <paramref name="now"/> gives in place of its own.</summary>
    public EdgeRecord Numbered(int[] now) => this with { Ends = Between(now[From], now[To]) };

    /// <summary>Whether <paramref name="other"/> is at its place: of its ends, its kind and its line, however sure.</summary>
    public bool SamePlace(EdgeRecord other) => Ends == other.Ends && Rest >> 8 == other.Rest >> 8;

    private static ulong Between(int from, int to) => ((ulong)(uint)from << 32) | (uint)to;

    /// <summary>
    /// <paramref name="records"/> in the order of their halves, <see cref="Ends"/> before <see cref="Rest"/>: put in it a part of a half at a time, the
    /// lowest first, each a step a record, and none for a part all hold alike - so in steps of the records, however many they are. What it is given is used up.
    /// </summary>
    public static EdgeRecord[] InOrder(EdgeRecord[] records)
    {
        const int Bits = 11;
        const int Mask = (1 << Bits) - 1;

        if (records.Length < 2)
        {
            return records;
        }

        var (from, to) = (records, new EdgeRecord[records.Length]);
        var places = new int[Mask + 1];

        foreach (var ends in (ReadOnlySpan<bool>)[false, true])
        {
            var first = ends ? from[0].Ends : from[0].Rest;
            ulong differ = 0;

            foreach (var record in from)
            {
                differ |= (ends ? record.Ends : record.Rest) ^ first;
            }

            for (var shift = 0; shift < sizeof(ulong) * 8; shift += Bits)
            {
                if (((differ >> shift) & Mask) == 0)
                {
                    continue;
                }

                Work.Steps(from.Length);
                Array.Clear(places);

                foreach (var record in from)
                {
                    places[(int)((ends ? record.Ends : record.Rest) >> shift) & Mask]++;
                }

                var before = 0;

                for (var at = 0; at < places.Length; at++)
                {
                    (places[at], before) = (before, before + places[at]);
                }

                foreach (var record in from)
                {
                    to[places[(int)((ends ? record.Ends : record.Rest) >> shift) & Mask]++] = record;
                }

                (from, to) = (to, from);
            }
        }

        return from;
    }
}

/// <summary>
/// Edges given one after another, in any order and as often as they are, each held as a record (<see cref="EdgeRecord"/>) and its nodes' ids once: what a
/// link that is written alone gives as it goes, put in the one order of edges once (<see cref="Ordered"/>).
/// </summary>
internal sealed class EdgesGiven
{
    /// <summary>How many records are held together: a megabyte of them.</summary>
    private const int Together = 1 << 16;

    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly List<string> _ids = [];
    private List<EdgeRecord[]> _full = [];
    private EdgeRecord[] _last = [];
    private int _held;

    /// <summary>Gives <paramref name="edge"/> once more.</summary>
    public void Give(CodeEdge edge)
    {
        Work.Step();

        if (_held == _last.Length)
        {
            if (_held > 0)
            {
                _full.Add(_last);
            }

            (_last, _held) = (new EdgeRecord[Together], 0);
        }

        _last[_held++] = EdgeRecord.Of(NumberOf(edge.From), NumberOf(edge.To), edge);
    }

    /// <summary>The edges given that <paramref name="which"/> takes, in the one order of edges: those given are held on.</summary>
    public EdgesOrdered Ordered(Func<EdgeRecord, bool> which)
    {
        var taken = 0;

        foreach (var (records, count) in Held())
        {
            foreach (var record in records.AsSpan(0, count))
            {
                Work.Step();
                taken += which(record) ? 1 : 0;
            }
        }

        var (ids, now) = InOrder();
        var all = new EdgeRecord[taken];
        var at = 0;

        foreach (var (records, count) in Held())
        {
            foreach (var record in records.AsSpan(0, count))
            {
                if (which(record))
                {
                    all[at++] = record.Numbered(now);
                }
            }
        }

        return new(all, ids, _numbers, now);
    }

    /// <summary>Every edge given, in the one order of edges: each let go of here as it is taken, so all are never held twice but while they are put in order. Nothing is given after.</summary>
    public EdgesOrdered Whole()
    {
        var (ids, now) = InOrder();
        var all = new EdgeRecord[(_full.Count * Together) + _held];
        var at = 0;
        var full = _full;
        _full = [];

        for (var part = 0; part <= full.Count; part++)
        {
            var records = part < full.Count ? full[part] : _last;

            foreach (var record in records.AsSpan(0, part < full.Count ? records.Length : _held))
            {
                Work.Step();
                all[at++] = record.Numbered(now);
            }

            if (part < full.Count)
            {
                full[part] = [];
            }
        }

        (_last, _held) = ([], 0);
        return new(all, ids, _numbers, now);
    }

    private IEnumerable<(EdgeRecord[] Records, int Count)> Held() => _full.Select(records => (records, records.Length)).Append((_last, _held));

    /// <summary>The ids of the nodes in ordinal order, and the place there of each by its number.</summary>
    private (string[] Ids, int[] Now) InOrder()
    {
        string[] ids = [.. _ids];
        var numbers = Enumerable.Range(0, ids.Length).ToArray();
        Array.Sort(ids, numbers, StringComparer.Ordinal);
        var now = new int[ids.Length];

        for (var at = 0; at < numbers.Length; at++)
        {
            now[numbers[at]] = at;
        }

        return (ids, now);
    }

    private int NumberOf(string id)
    {
        if (!_numbers.TryGetValue(id, out var number))
        {
            _numbers[id] = number = _ids.Count;
            _ids.Add(id);
        }

        return number;
    }
}

/// <summary>
/// Edges in the one order of edges (<see cref="KeptOutput.EdgeOrder"/>), each once, as sure as the surest it was given at, asked by the node they leave or
/// the node they reach: a step each edge answered, each made as it is asked.
/// </summary>
internal sealed class EdgesOrdered
{
    private readonly string[] _ids;
    private readonly Dictionary<string, int> _numbers;
    private readonly int[] _now;
    private readonly EdgeRecord[] _edges;

    /// <summary>Where the edges of each node begin among them, by the node's place, and past the last where they end.</summary>
    private readonly int[] _leaving;

    /// <summary>The places of the edges by the node each reaches, and where those of each node begin: made where it is first asked.</summary>
    private readonly Lazy<(int[] Edges, int[] Starts)> _reaching;

    /// <summary>The edges <paramref name="given"/>, in any order, their nodes numbered by the order of their ids.</summary>
    /// <param name="given">The edges, used up.</param>
    /// <param name="ids">The nodes' ids, in ordinal order.</param>
    /// <param name="numbers">The number of each id, by which <paramref name="now"/> gives its place.</param>
    /// <param name="now">The place of each id among <paramref name="ids"/>, by its number.</param>
    public EdgesOrdered(EdgeRecord[] given, string[] ids, Dictionary<string, int> numbers, int[] now)
    {
        (_ids, _numbers, _now) = (ids, numbers, now);
        _edges = EdgeRecord.InOrder(given);
        var often = new List<(EdgeRecord Edge, int[] Times)>();

        for (var at = 0; at < _edges.Length;)
        {
            var (edge, first) = (_edges[at], at);

            while (at < _edges.Length && _edges[at].SamePlace(edge))
            {
                Work.Step();
                at++;
            }

            if (at - first > 1)
            {
                var times = new int[CodeConfidences.All.Count];

                foreach (var one in _edges.AsSpan(first, at - first))
                {
                    times[one.Rank]++;
                }

                often.Add((edge, times));
            }

            _edges[Count++] = edge;
        }

        // What is past the last is of no edge.
        Array.Resize(ref _edges, Count);
        Often = often;
        _leaving = Starts(edge => edge.From);
        _reaching = new(ByReached);
    }

    /// <summary>How many edges there are.</summary>
    public int Count { get; }

    /// <summary>How often each edge given more often than once was, by how sure (<see cref="CodeConfidences.All"/>).</summary>
    private List<(EdgeRecord Edge, int[] Times)> Often { get; }

    /// <summary>The place of each edge given more often than once, with how often it was, by how sure.</summary>
    public IEnumerable<((string From, string To, string Kind, int Line) Place, IReadOnlyList<int> Times)> GivenOften
        => Often.Select(one => ((_ids[one.Edge.From], _ids[one.Edge.To], one.Edge.Kind, one.Edge.Line), (IReadOnlyList<int>)one.Times));

    /// <summary>The kind of each edge.</summary>
    public IEnumerable<string> Kinds => _edges.Select(edge => edge.Kind);

    /// <summary>Each node that leaves an edge, in ordinal order.</summary>
    public IEnumerable<string> Nodes => Enumerable.Range(0, _ids.Length).Where(at => _leaving[at] < _leaving[at + 1]).Select(at => _ids[at]);

    /// <summary>Each edge that leaves the node <paramref name="id"/>, in the one order of edges.</summary>
    public IEnumerable<CodeEdge> From(string id)
    {
        if (PlaceOf(id) is not { } node)
        {
            yield break;
        }

        for (var at = _leaving[node]; at < _leaving[node + 1]; at++)
        {
            Work.Step();
            yield return Made(_edges[at]);
        }
    }

    /// <summary>Each edge that reaches the node <paramref name="id"/>, in the one order of edges.</summary>
    public IEnumerable<CodeEdge> To(string id)
    {
        if (PlaceOf(id) is not { } node)
        {
            yield break;
        }

        var (edges, starts) = _reaching.Value;

        for (var at = starts[node]; at < starts[node + 1]; at++)
        {
            Work.Step();
            yield return Made(_edges[edges[at]]);
        }
    }

    /// <summary>The place of the node <paramref name="id"/>; none of one no edge named when these were put in order.</summary>
    private int? PlaceOf(string id) => _numbers.TryGetValue(id, out var number) && number < _now.Length ? _now[number] : null;

    private CodeEdge Made(EdgeRecord edge) => new(_ids[edge.From], _ids[edge.To], edge.Kind, edge.Line, CodeConfidences.All[edge.Rank]);

    private int[] Starts(Func<EdgeRecord, int> node)
    {
        var starts = new int[_ids.Length + 1];

        foreach (var edge in _edges)
        {
            starts[node(edge) + 1]++;
        }

        for (var at = 1; at < starts.Length; at++)
        {
            starts[at] += starts[at - 1];
        }

        return starts;
    }

    private (int[] Edges, int[] Starts) ByReached()
    {
        var starts = Starts(edge => edge.To);
        var next = starts.ToArray();
        var edges = new int[_edges.Length];

        for (var at = 0; at < _edges.Length; at++)
        {
            Work.Step();
            edges[next[_edges[at].To]++] = at;
        }

        return (edges, starts);
    }
}
