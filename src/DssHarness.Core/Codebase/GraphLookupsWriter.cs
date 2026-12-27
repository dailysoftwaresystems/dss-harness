using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a graph's lookups are written from: a link's result, asked by its keys, and of it the owners and the files that are not
/// as the lookups beneath say (<see cref="LinkOwner"/>) - every one where there are none beneath.
/// </summary>
internal sealed class GraphLookupsSource
{
    /// <summary>Each owner whose part of the link moved, those gone among them.</summary>
    public required IEnumerable<LinkOwner> Owners { get; init; }

    /// <summary>Each file that was read otherwise, or whose entry says otherwise, those gone among them.</summary>
    public required IEnumerable<string> Files { get; init; }

    /// <summary>What the graph keeps of each file it holds.</summary>
    public required IReadOnlyDictionary<string, CodeGraphFileEntry> Entries { get; init; }

    /// <summary>The extract of a file, as it was linked; null where it has none.</summary>
    public required Func<string, FileExtract?> Extract { get; init; }

    /// <summary>Whether a telling of the generators of the tree's projects reads a file (<see cref="ICodeGraphResolver.TellsOfGenerators"/>).</summary>
    public required Func<CodeGraphFile, bool> Generates { get; init; }

    /// <summary>The node of an id; null where the link holds none.</summary>
    public required Func<string, CodeGraphSymbol?> Node { get; init; }

    /// <summary>The edges that leave the nodes of an owner, in the one order of edges.</summary>
    public required Func<LinkOwner, IReadOnlyList<CodeEdge>> Edges { get; init; }

    /// <summary>How many references of each node named nothing the repository declares.</summary>
    public required Func<string, int> External { get; init; }

    /// <summary>What the link signs of each node.</summary>
    public required Func<string, IReadOnlyList<string>> Signs { get; init; }

    /// <summary>What the link keeps for a change of its tree to be linked from, or what moved of it since the lookups beneath; null where they are to hold none of it.</summary>
    public LinkKeptEntries? Kept { get; init; }

    /// <summary>
    /// What <paramref name="linked"/>, the link of <paramref name="files"/>, holds; <paramref name="generates"/> says of a file whether a telling of generators reads it.
    /// </summary>
    public static GraphLookupsSource Of(CodeGraphLinked linked, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, IReadOnlyDictionary<string, CodeGraphFile> files, Func<CodeGraphFile, bool> generates) => new()
    {
        Owners = linked.Owners,
        Files = entries.Keys,
        Entries = entries,
        Extract = path => files.GetValueOrDefault(path)?.Extract,
        Generates = generates,
        Node = linked.SymbolOf,
        Edges = owner => linked.PartOf(owner)?.Edges ?? [],
        External = id => linked.External.GetValueOrDefault(id),
        Signs = id => linked.Signs.GetValueOrDefault(id) ?? [],
        Kept = LinkKeptEntries.Whole(LinkKeeping.Of(linked)),
    };

    /// <summary>What <paramref name="linked"/>, the link of <paramref name="files"/> that is written, holds, so too.</summary>
    public static GraphLookupsSource Of(LinkWritten linked, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, IReadOnlyDictionary<string, CodeGraphFile> files, Func<CodeGraphFile, bool> generates) => new()
    {
        Owners = linked.Symbols.Owners(),
        Files = entries.Keys,
        Entries = entries,
        Extract = path => files.GetValueOrDefault(path)?.Extract,
        Generates = generates,
        Node = linked.Symbols.Of,
        Edges = owner => [.. linked.Symbols.NodesOf(owner).SelectMany(node => linked.Output.Edges.From(node.Id))],
        External = id => linked.Output.External.GetValueOrDefault(id),
        Signs = id => linked.Output.Signs.GetValueOrDefault(id) ?? [],
        Kept = LinkKeptEntries.Whole(linked.Keeping),
    };

    /// <summary>
    /// What the link of <paramref name="beneath"/> holds with <paramref name="patch"/> made of it, of what that moved and of the files of
    /// <paramref name="moved"/>: each edge an owner gives read beneath, but those that moved. <paramref name="generates"/> says of a file whether a telling of generators reads it.
    /// </summary>
    public static GraphLookupsSource Of(LinkPatch patch, GraphLookupsFile beneath, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, Func<string, FileExtract?> extract, IEnumerable<string> moved, Func<CodeGraphFile, bool> generates)
    {
        var kept = new LinkKeptFile(beneath);
        var edges = patch.Edges.ToLookup(edge => edge.Key.From, StringComparer.Ordinal);
        var come = patch.Nodes.Values.OfType<CodeGraphSymbol>().ToLookup(LinkOwner.Of);

        return new()
        {
            Owners = patch.Owners,
            Files = moved,
            Entries = entries,
            Extract = extract,
            Generates = generates,
            Node = Node,
            Edges = owner => [.. (owner.OfFile ? beneath.HeldIn(owner.Name) : [owner.Name]).Concat(come[owner].Select(node => node.Id)).Distinct(StringComparer.Ordinal)
                .Where(id => Node(id) is { } node && LinkOwner.Of(node) == owner).SelectMany(Leaving).Order(KeptOutput.EdgeOrder)],
            External = id => patch.External.TryGetValue(id, out var count) ? count : kept.External(id),
            Signs = id => patch.Signs.TryGetValue(id, out var signs) ? signs : kept.Signs(id),
            Kept = LinkKeptEntries.Moved(patch),
        };

        CodeGraphSymbol? Node(string id) => patch.Nodes.TryGetValue(id, out var node) ? node : kept.Node(id);

        IEnumerable<CodeEdge> Leaving(string id)
        {
            var otherwise = edges[id].ToDictionary(edge => edge.Key, edge => edge.Value);
            return beneath.Out(id).Where(edge => !otherwise.ContainsKey((edge.From, edge.To, edge.Kind, edge.Line))).Concat(otherwise.Values.OfType<CodeEdge>());
        }
    }
}

/// <summary>
/// Writes a graph's lookups: whole, or as what changed of the ones beneath, a file of its own over theirs
/// (<see cref="GraphLayers"/>). The one maker of every entry either way, so a graph changed a file at a time holds what one made
/// whole does.
/// </summary>
/// <remarks>
/// What it reads and writes grows with the owners and the files given: an owner's edges, a file's declarations, literals and
/// references are entries of its own, and a name, a word or a node reached names what came and what went of its numbers. A file
/// written over others is folded into those that are not over twice as large, so they are never more than the size of the graph
/// counted in twos, and what is written of a change is written again as often at most. Each table is made of the link and of what the files
/// say alone, never of another table, so they are made side by side (<see cref="SideBySide"/>), each let go of all it was made of as it is, and put
/// in the file in their order: the file is the same whichever ends first.
/// </remarks>
/// <param name="source">What they are written from.</param>
/// <param name="beneath">The lookups beneath; null where there are none.</param>
internal sealed class GraphLookupsWriter(GraphLookupsSource source, GraphLookupsFile? beneath)
{
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _files = new(StringComparer.Ordinal);

    /// <summary>What the files name outside the repository, each name once: thousands name the framework's.</summary>
    private readonly SharedTexts _texts = new();

    /// <summary>What makes each table's entries, in the order of their keys: asked once, by one thread, and let go of then.</summary>
    private readonly Dictionary<string, Func<bool, IEnumerable<KeyValuePair<byte[], byte[]>>>> _making = new(StringComparer.Ordinal);
    private int _nextNode = beneath?.Made.NextNode ?? 0;
    private int _nextFile = beneath?.Made.NextFile ?? 0;
    private int _nodes = beneath?.Made.Nodes ?? 0;
    private int _named = beneath?.Made.Names ?? 0;

    /// <summary>The order of keys: byte by byte.</summary>
    internal static IComparer<byte[]> ByBytes { get; } = Comparer<byte[]>.Create(static (one, other) => one.AsSpan().SequenceCompareTo(other));

    /// <summary>
    /// Writes the lookups into <paramref name="directory"/> and answers them, open; null where an entry names an extract that is not held, whose
    /// file the next sync makes again. Each file is put in place whole, under a name no other has.
    /// </summary>
    /// <param name="files">The file system.</param>
    /// <param name="directory">The directory of the graph's lookups.</param>
    /// <param name="made">What they are made of, given how many nodes and names they hold and the next numbers of a node and a file.</param>
    /// <param name="cancellationToken">Stops the writing.</param>
    public GraphLookupsKept? Write(IFileSystem files, string directory, Func<(int Nodes, int Names, int NextNode, int NextFile), GraphLookupsMade> made, CancellationToken cancellationToken)
    {
        if (!Make())
        {
            return null;
        }

        var name = $"{Guid.NewGuid():N}.bin";
        var path = Path.Combine(directory, name);
        List<GraphLookupsLayer> under = [];

        if (beneath is null)
        {
            files.WriteAtomic(path, stream => Write(stream, over: false), cancellationToken);
        }
        else
        {
            // The file of this change, folded with each beneath it that is on no disk, or is not over twice as large as what is folded so far.
            (under, var folded) = Folded((layer, bytes) => layer.Name is null || layer.Tables.Bytes <= 2 * bytes);
            files.WriteAtomic(path, stream => Fold(stream, folded, over: under.Count > 0), cancellationToken);
        }

        return new([.. under, new(name, new GraphTables(files, path))], made((_nodes, _named, _nextNode, _nextFile)));
    }

    /// <summary>
    /// The lookups with what changed of those beneath over them in this process alone, written to no disk: one layer, whatever others such lay there before.
    /// Null where an entry names an extract that is not held.
    /// </summary>
    /// <param name="made">What they are made of (<see cref="Write(IFileSystem, string, Func{ValueTuple{int, int, int, int}, GraphLookupsMade}, CancellationToken)"/>).</param>
    public GraphLookupsKept? Layer(Func<(int Nodes, int Names, int NextNode, int NextFile), GraphLookupsMade> made)
    {
        if (!Make())
        {
            return null;
        }

        var (under, folded) = Folded(static (layer, _) => layer.Name is null);
        var tables = folded is [var alone] ? alone : Held(stream => Fold(stream, folded, over: true));
        return new([.. under, new(null, tables)], made((_nodes, _named, _nextNode, _nextFile)));
    }

    /// <summary>What changed, with each layer beneath it <paramref name="with"/> says is folded into it, the oldest first, given how large what is folded so far is; and those left under them.</summary>
    private (List<GraphLookupsLayer> Under, List<GraphTables> Folded) Folded(Func<GraphLookupsLayer, long, bool> with)
    {
        List<GraphLookupsLayer> under = [.. beneath!.Kept.Layers];
        var over = Held(stream => Write(stream, over: true));
        var folded = new List<GraphTables> { over };
        var bytes = over.Bytes;

        while (under.Count > 0 && with(under[^1], bytes))
        {
            folded.Insert(0, under[^1].Tables);
            bytes += under[^1].Tables.Bytes;
            under.RemoveAt(under.Count - 1);
        }

        return (under, folded);
    }

    /// <summary>What <paramref name="folded"/>, the oldest first, hold together, as one file; lying <paramref name="over"/> others, or over none.</summary>
    private static void Fold(Stream to, IReadOnlyList<GraphTables> folded, bool over)
    {
        var writer = new GraphTablesWriter(to);

        foreach (var table in GraphLookupTables.All)
        {
            writer.Table(table, GraphLayers.Merged(folded, table, over).Select(entry => KeyValuePair.Create(entry.Key, entry.Value.ToArray())));
        }

        writer.End(over ? GraphTables.Over : string.Empty);
    }

    private static GraphTables Held(Action<Stream> write)
    {
        using var held = new MemoryStream();
        write(held);
        var bytes = held.ToArray();
        return new(() => new MemoryStream(bytes, writable: false), "what changed of the graph's lookups");
    }

    private void Write(Stream to, bool over)
    {
        var writer = new GraphTablesWriter(to);
        var tables = GraphLookupTables.All;
        var making = tables.Select(table => _making.GetValueOrDefault(table)).ToArray();
        _making.Clear();
        var made = SideBySide.Each([.. Enumerable.Range(0, tables.Count)], Made);

        for (var at = 0; at < made.Length; at++)
        {
            writer.Table(tables[at], made[at]);
            made[at] = null!;
        }

        writer.End(over ? GraphTables.Over : string.Empty);

        GraphTableMade Made(int at)
        {
            var maker = new GraphTableMaker(tables[at]);
            var entries = making[at];
            making[at] = null;

            foreach (var (key, value) in entries?.Invoke(over) ?? [])
            {
                maker.Put(key, value);
            }

            return maker.Made();
        }
    }

    /// <summary>
    /// <paramref name="table"/> is made of <paramref name="entries"/>, each as <paramref name="value"/> gives it: those that are not what the files beneath hold,
    /// one of no bytes being of a key that is gone, and none where nothing beneath held it.
    /// </summary>
    private void Entries<T>(string table, IEnumerable<T> entries, Func<T, byte[]> key, Func<T, byte[]> value)
        => _making[table] = over => entries.Select(entry => (Key: key(entry), Of: entry)).OrderBy(entry => entry.Key, ByBytes).Select(entry => KeyValuePair.Create(entry.Key, value(entry.Of)))
            .Where(entry => over ? !(beneath!.Kept.Read.Find(table, entry.Key) ?? ReadOnlyMemory<byte>.Empty).Span.SequenceEqual(entry.Value) : entry.Value.Length > 0);

    /// <summary><paramref name="table"/> is made of the numbers <paramref name="moved"/> says came to and went of each key.</summary>
    private void Numbers(string table, Func<IEnumerable<(byte[] Key, int Number, bool Come)>> moved)
        => _making[table] = _ =>
        {
            var sets = new Dictionary<byte[], NumbersMoved>(SameBytes.Are);

            foreach (var (key, number, come) in Work.Each(moved()))
            {
                (sets.TryGetValue(key, out var set) ? set : sets[key] = new()).Add(number, come);
            }

            return sets.OrderBy(set => set.Key, ByBytes).Select(set => (set.Key, Moved: set.Value.Told())).Where(set => set.Moved.Gone.Count > 0 || set.Moved.Come.Count > 0)
                .Select(set => KeyValuePair.Create(set.Key, GraphNumbers.Written(set.Moved.Gone, set.Moved.Come)));
        };

    /// <summary>Makes every entry; false where an extract an entry names is not held.</summary>
    private bool Make()
    {
        var owners = source.Owners.Distinct().ToList();
        List<string> touched = [.. source.Files.Concat(owners.Where(owner => owner.OfFile).Select(owner => owner.Name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var now = new Dictionary<string, FileNow>(StringComparer.Ordinal);
        var all = new HashSet<string>(owners.Where(owner => !owner.OfFile).Select(owner => owner.Name), StringComparer.Ordinal);

        if (!Taken(touched))
        {
            return false;
        }

        // A node that was of one file alone, and is of another too now or of that one alone, may hold what others there are written
        // against (GraphLookupsNode.Container): they are written again with it.
        if (beneath is not null)
        {
            string[] with = [.. Work.Each(all).Select(id => source.Node(id) is null ? null : beneath.NodeOf(id)).Select(was => was is { Paths: [var only] } ? beneath.PathAt(only) : null)
                .OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Where(path => !now.ContainsKey(path))];
            touched.AddRange(with);

            if (!Taken(with))
            {
                return false;
            }
        }

        // A file's number and a node's are given once, in the order of their names where many come together.
        foreach (var path in touched)
        {
            _files[path] = beneath?.FileNumberOf(path) ?? _nextFile++;
        }

        string[] ids = [.. all];
        Array.Sort(ids, StringComparer.Ordinal);

        foreach (var id in ids)
        {
            _numbers[id] = beneath?.NumberOf(id) ?? _nextNode++;
        }

        if (!Nodes(ids, now))
        {
            return false;
        }

        Files(touched, now);
        Edges(owners);

        foreach (var table in GraphLookupTables.All.Where(GraphLookupTables.IsKept))
        {
            _making[table] = _ => source.Kept?.Of(table, NumberOfFile) ?? [];
        }

        return true;

        // What each file holds now, and the nodes it held; false where the extract of one is not held.
        bool Taken(IReadOnlyList<string> paths)
        {
            var taken = SideBySide.Each(paths, Holding);

            for (var at = 0; at < taken.Length; at++)
            {
                if (taken[at] is not { } file)
                {
                    return false;
                }

                now[paths[at]] = file.Now;
                all.UnionWith(file.Now.Holding);
                all.UnionWith(file.Held);
            }

            return true;
        }

        (FileNow Now, IReadOnlyList<string> Held)? Holding(string path)
        {
            Work.Step();
            var entry = source.Entries.GetValueOrDefault(path);
            var held = entry is not null && source.Node(CodeGraphIds.FileId(path)) is not null;
            var extract = held ? source.Extract(path) : null;

            // Generated code the graph keeps out is linked by none of its extract, which its entry names (CodebaseGraphService.Linked).
            if (held && extract is null && entry is { Extract: not null, State: not CodeFileStates.Generated })
            {
                return null;
            }

            string[] holding = !held ? []
                : [.. (extract?.Nodes ?? []).Select(node => node.Id.Whole()).Append(CodeGraphIds.FileId(path)).Select(source.Node).OfType<CodeGraphSymbol>()
                    .Where(node => node.Paths.Contains(path, StringComparer.Ordinal)).Select(node => node.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            var file = new FileNow(held ? entry : null, extract, holding, new(() => (extract?.Nodes ?? []).ToLookup(node => node.Id.Whole() is var id && source.Node(id) is { } known ? known.Id : id, StringComparer.Ordinal)));
            return (file, [.. beneath?.HeldIn(path) ?? []]);
        }
    }

    private bool Nodes(string[] ids, Dictionary<string, FileNow> now)
    {
        var qualified = new Dictionary<int, string>();
        var containers = Containers([.. now.Keys]);
        var nodes = SideBySide.Each(ids, Told);

        if (nodes.Contains(null))
        {
            return false;
        }

        foreach (var node in Work.Each(nodes).OfType<NodeTold>())
        {
            if (node.Named is not null)
            {
                qualified[node.Number] = node.Named.Named.Qualified;
            }

            _nodes += (node.Record is null ? 0 : 1) - (node.Was is null ? 0 : 1);
            _named += (node.Named is null ? 0 : 1) - (node.WasNamed is null ? 0 : 1);
        }

        Entries(GraphLookupTables.Nodes, nodes, Key, node => node!.Record?.Written(containers.GetValueOrDefault(node.Id)) ?? []);
        Entries(GraphLookupTables.Names, nodes, Key, node => node!.Named?.Written(NumberOfFile(node.Named.Named.Path), node.Record!.Container is { } within ? qualified.GetValueOrDefault(within) : null) ?? []);
        By(GraphLookupTables.Kinds, static (record, _) => [record.Kind]);
        Numbers(GraphLookupTables.Handles, () => Said<byte[]>(static (record, _) => [GraphLookupsNode.HashOf(record.Id)], static key => key));
        By(GraphLookupTables.Qualified, static (_, named) => named is null ? [] : [named.Named.Qualified]);

        // A component is named by each of its element selectors too, as markup writes them: app-cart reaches its component.
        By(GraphLookupTables.Simple, static (_, named) => named is null ? [] : named.Selectors.Prepend(named.Named.Name).Distinct(StringComparer.Ordinal));
        By(GraphLookupTables.Loose, static (_, named) => named is { IsKey: true } && CodeKeyPaths.Unescaped(named.Named.Qualified) is var loose && loose != named.Named.Qualified ? [loose] : []);
        By(GraphLookupTables.Words, static (_, named) => named is null ? [] : GraphLookupsHeld.WordsOf(named.Named).Distinct(StringComparer.Ordinal));
        _making[GraphLookupTables.Weights] = _ =>
        {
            var weights = new Dictionary<byte[], int>(SameBytes.Are);

            foreach (var (key, _, come) in Work.Each(Said(static (_, named) => named is null ? [] : GraphLookupsHeld.WordsOf(named.Named.Qualified).Distinct(StringComparer.Ordinal), GraphTablesForm.Key)))
            {
                weights[key] = weights.GetValueOrDefault(key) + (come ? 1 : -1);
            }

            return weights.Where(word => word.Value != 0).OrderBy(word => word.Key, ByBytes).Select(word => KeyValuePair.Create(word.Key, GraphNumbers.CountWritten(word.Value)));
        };
        return true;

        static byte[] Key(NodeTold? node) => GraphTablesForm.Key(node!.Number);

        void By(string table, Func<GraphLookupsNode, GraphLookupsName?, IEnumerable<string>> keys) => Numbers(table, () => Said(keys, GraphTablesForm.NameKey));

        // What each node is looked up by, as it was - taken out - and as it is.
        IEnumerable<(byte[] Key, int Number, bool Come)> Said<T>(Func<GraphLookupsNode, GraphLookupsName?, IEnumerable<T>> keys, Func<T, byte[]> key)
        {
            foreach (var node in nodes)
            {
                foreach (var said in node!.Was is { } was ? keys(was, node.WasNamed) : [])
                {
                    yield return (key(said), node.Number, false);
                }

                foreach (var said in node.Record is { } record ? keys(record, node.Named) : [])
                {
                    yield return (key(said), node.Number, true);
                }
            }
        }

        // The node of an id as it was and as it is; null where no file holds a declaration the link says it has.
        NodeTold? Told(string id)
        {
            Work.Step();
            var number = _numbers[id];
            var was = beneath?.NodeOf(id);
            var wasNamed = was is { Held: true } ? beneath!.NameOf(number) : null;

            if (source.Node(id) is not { } node)
            {
                return new(id, number, was, wasNamed, null, null);
            }

            return Recorded(node, was, now) is { } made
                ? new(id, number, was, wasNamed, made.Record with { Container = containers.TryGetValue(id, out var within) ? _numbers[within] : null }, made.Named ?? wasNamed)
                : null;
        }
    }

    /// <summary>
    /// The node each node of the files at <paramref name="paths"/> has its id written against (<see cref="GraphLookupsNode.Container"/>): the first that
    /// contains it, where both are of that file alone, its id is the shorter - so none is written, through others, against itself - and they begin alike.
    /// </summary>
    private Dictionary<string, string> Containers(IReadOnlyList<string> paths)
    {
        var containers = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (node, within) in SideBySide.Each(paths, Within).SelectMany(static file => file))
        {
            containers.TryAdd(node, within);
        }

        return containers;

        List<(string Node, string Within)> Within(string path)
            => [.. Work.Each(source.Edges(new(OfFile: true, path)))
                .Where(edge => edge.Kind == CodeEdgeKinds.Contains && edge.From.Length < edge.To.Length && edge.From[0] == edge.To[0]
                    && source.Node(edge.From) is { Set: null, Paths: [var from] } && source.Node(edge.To) is { Set: null, Paths: [var to] } && from == path && to == path)
                .Select(edge => (edge.To, edge.From))];
    }

    /// <summary>
    /// The entry of <paramref name="node"/>, <paramref name="was"/> before, and what it is found by where that is not as it was; null where no file
    /// holds a declaration the link says it has. The declaration that speaks for one of many files is read of the files touched
    /// alone, but where the one that spoke is among them and is gone, or is passed by another there.
    /// </summary>
    private (GraphLookupsNode Record, GraphLookupsName? Named)? Recorded(CodeGraphSymbol node, GraphLookupsNode? was, Dictionary<string, FileNow> now)
    {
        var record = new GraphLookupsNode(node.Id, node.Kind, node.Set is null && node.Kind is not (CodeNodeKinds.Candidates or CodeNodeKinds.Generated), [.. node.Paths.Select(NumberOfFile)])
        {
            External = source.External(node.Id),
            Signs = source.Signs(node.Id),
            Names = node.Names,
            Set = node.Set,
        };

        if (!record.Held)
        {
            return (record, null);
        }

        var spoke = was?.Speaking is { } before && beneath!.PathAt(before.File) is var at && node.Paths.Contains(at, StringComparer.Ordinal) ? (Path: at, before.Bodiless, before.Start, before.At) : default((string Path, bool Bodiless, int Start, int At)?);
        var speaking = node.Paths.Where(path => was?.Speaking is null || now.ContainsKey(path)).SelectMany(Parts).Order(GraphSpeaking.Order).Cast<(string Path, bool Bodiless, int Start, int At)?>().FirstOrDefault();

        if (spoke is { } old)
        {
            if (!now.ContainsKey(old.Path))
            {
                speaking = speaking is { } other && GraphSpeaking.Order.Compare(other, old) < 0 ? other : old;
            }
            else if (speaking is not { } first || GraphSpeaking.Order.Compare(first, old) > 0)
            {
                speaking = Every();
            }
        }
        else if (was?.Speaking is not null)
        {
            speaking = Every();
        }

        if (speaking is not { } one)
        {
            if (node.Kind != CodeNodeKinds.File)
            {
                return null;
            }

            var path = node.Paths[0];
            var alone = GraphLookupsHeld.Alone(node.Id, node.Kind, path, source.Entries[path].Lines is { } count ? Math.Max(1, count) : 1);
            return (record with { Lines = alone.End }, NamedBy(path, alone));
        }

        record = record with { Speaking = new(NumberOfFile(one.Path), one.Bodiless, one.Start, one.At) };

        // One that spoke before, in a file that did not move, is named as it was.
        return (record, now.TryGetValue(one.Path, out var file) ? NamedBy(one.Path, file.ById.Value[node.Id].ElementAt(one.At))
            : one == spoke ? null
            : NamedBy(one.Path, beneath!.PartsIn(node.Id, one.Path)[one.At]));

        (string Path, bool Bodiless, int Start, int At)? Every()
            => node.Paths.SelectMany(Parts).Order(GraphSpeaking.Order).Cast<(string Path, bool Bodiless, int Start, int At)?>().FirstOrDefault();

        IEnumerable<(string Path, bool Bodiless, int Start, int At)> Parts(string path)
            => (now.TryGetValue(path, out var file) ? file.ById.Value[node.Id] : beneath!.PartsIn(node.Id, path)).Select((part, place) => (path, part.BodyStart is null, part.Start, place));

        GraphLookupsName NamedBy(string path, ExtractNode by)
            => new(new GraphNamed(node.Id, node.Kind, by.Name, by.Qualified.Whole(), path, by.Summary), by.SubKind == CodeSubKinds.Key, by.Selectors ?? []);
    }

    private void Files(List<string> touched, Dictionary<string, FileNow> now)
    {
        // What each file says beside its declarations: what it names, inside the repository and out of it, what no compiler could bind, and what it leaves unsaid.
        var said = touched.Zip(SideBySide.Each(touched, Said)).ToDictionary(file => file.First, file => file.Second, StringComparer.Ordinal);

        Entries(GraphLookupTables.Path, touched, path => GraphTablesForm.Key(_files[path]), path => now[path].Entry is null ? [] : GraphTablesForm.Key(path));
        Each(GraphLookupTables.Paths, (path, _) => GraphTablesForm.Key(_files[path]));
        Each(GraphLookupTables.Declarations, (_, file) => file.Extract is null ? [] : JsonSerializer.SerializeToUtf8Bytes(new FileExtract(file.Extract.Nodes), JsonStateFile.LineOptions));
        Each(GraphLookupTables.Holding, (_, file) => GraphBytes.Written(value =>
        {
            GraphBytes.List(value, file.Holding.Select(id => _numbers[id]), static (one, number) => one.Write7BitEncodedInt(number));
            value.Write(file.Extract?.Nodes.Any(node => node.Test) == true);
            GraphBytes.List(value, (file.Extract?.Nodes ?? []).Where(node => node.TestByType).Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal), From);
            GraphBytes.List(value, (file.Extract?.Nodes ?? []).Where(node => node.TestByMacro).Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal), From);
        }));
        Each(GraphLookupTables.Literals, (_, file) => file.Extract?.Literals is not { Count: > 0 } literals ? [] : GraphBytes.Listing(literals, (value, literal) =>
        {
            value.Write(literal.Value);
            GraphBytes.List(value, literal.Places, (place, at) =>
            {
                place.Write7BitEncodedInt(at.Line);
                GraphBytes.Optional(place, at.Node?.Whole(), From);
            });
        }));
        Each(GraphLookupTables.Said, (_, file) => file.Extract is not { } extract ? [] : GraphBytes.Written(value =>
        {
            value.Write(extract.Bound);
            value.Write(extract.HoldsUnbound);
            GraphBytes.List(value, extract.Marks, GraphLookupsFile.MarkWritten);
            GraphBytes.List(value, GraphFileSaid.LacksOf(extract), GraphLookupsFile.LackWritten);
        }));
        Each(GraphLookupTables.Answers, (path, file) =>
        {
            var answers = GraphFileAnswersOf.Extract(file.Extract)
                | (source.Generates(new CodeGraphFile(path, file.Entry!.Language, file.Extract)) ? GraphFileAnswers.Generators : GraphFileAnswers.None);
            return answers == GraphFileAnswers.None ? [] : [(byte)answers, (byte)((int)answers >> 8)];
        });
        Each(GraphLookupTables.Unsaid, (path, _) => said[path].Unsaid.Written());
        Each(GraphLookupTables.Untold, (path, file) => CodeFileStates.Untold(file.Entry!.State) ? [1] : []);

        // What a file names is its own entry, and each name says which files name it.
        Turned(GraphLookupTables.Saying, path => beneath?.UnsaidIn(path).Foreign, static file => file.Unsaid.Foreign);
        Turned(GraphLookupTables.Naming, path => beneath?.NamesIn(path), static file => file.Naming.Select(name => name.Name));
        Turned(GraphLookupTables.LeavingOut, path => beneath?.LeftOutIn(path), static file => file.LeftOut);
        Turned(GraphLookupTables.OutsideNaming, path => beneath?.OutsideIn(path).Select(one => one.Name), static file => file.Outside.Select(one => one.Name));
        Turned(GraphLookupTables.OutsideAsked, path => beneath?.OutsideIn(path).SelectMany(one => one.Keys), static file => file.Outside.SelectMany(one => one.Keys));
        Turned(GraphLookupTables.Marking, path => beneath?.MarksIn(path).Select(mark => mark.Node!.Whole()), static file => file.Marks.Select(mark => mark.Node!.Whole()));

        Each(GraphLookupTables.Named, (path, _) => said[path].Naming.Count == 0 ? [] : GraphBytes.Listing(said[path].Naming, (value, name) =>
        {
            value.Write(name.Name);
            GraphBytes.List(value, name.Made, (made, reference) =>
            {
                From(made, reference.From.Whole());
                made.Write7BitEncodedInt(reference.Line);
            });
        }));
        Each(GraphLookupTables.LeftOut, (path, _) => said[path].LeftOut.Count == 0 ? [] : GraphBytes.Listing(said[path].LeftOut, static (value, name) => value.Write(name)));
        Each(GraphLookupTables.Outside, (path, _) => said[path].Outside.Count == 0 ? [] : GraphBytes.Listing(said[path].Outside, (value, one) =>
        {
            value.Write(one.Name);
            GraphBytes.Optional(value, one.On, static (on, name) => on.Write(name));
            From(value, one.From);
            value.Write7BitEncodedInt(one.Line);
            value.Write(one.Kind);
        }));
        Each(GraphLookupTables.Marks, (path, _) => said[path].Marks.Count == 0 ? [] : GraphBytes.Listing(said[path].Marks, GraphLookupsFile.MarkWritten));

        FileSaid Said(string path)
        {
            Work.Step();
            var file = now[path];

            return new(
                [.. (file.Extract?.References ?? []).Where(reference => !reference.Probe).GroupBy(reference => reference.Name, StringComparer.Ordinal)
                    .OrderBy(name => name.Key, StringComparer.Ordinal).Select(name => (name.Key, name.ToList()))],
                [.. OutsideOf(path, file)],
                [.. (file.Extract?.Built?.Dynamic ?? []).Where(mark => mark.Node is not null && CodeGraphResolverMarks.IsOne(mark.Kind))],
                GraphFileUnsaid.Of(path, file.Extract),
                file.Extract?.LeftOut ?? []);
        }

        void Each(string table, Func<string, FileNow, byte[]> value) => Entries(table, touched, GraphTablesForm.Key, path => now[path].Entry is null ? [] : value(path, now[path]));

        void Turned(string table, Func<string, IEnumerable<string>?> was, Func<FileSaid, IEnumerable<string>> now)
        {
            Func<string, byte[]> key = table == GraphLookupTables.OutsideAsked ? GraphTablesForm.Key : GraphTablesForm.NameKey;
            Numbers(table, () => touched.SelectMany(path => (was(path) ?? []).Distinct(StringComparer.Ordinal).Select(name => (key(name), _files[path], false))
                .Concat(now(said[path]).Distinct(StringComparer.Ordinal).Select(name => (key(name), _files[path], true)))));
        }

        // A node by its number, or by its id where the graph holds none of it.
        void From(BinaryWriter value, string id)
        {
            if (_numbers.TryGetValue(id, out var from) && source.Node(id) is not null)
            {
                value.Write7BitEncodedInt(from + 1);
            }
            else
            {
                value.Write7BitEncodedInt(0);
                value.Write(id);
            }
        }
    }

    /// <summary>What the file at <paramref name="path"/> names that is declared outside the repository, each made from a node the graph holds.</summary>
    private IEnumerable<GraphOutside> OutsideOf(string path, FileNow file)
        => file.Entry is null ? [] : GraphOutside.Of(path, file.Extract, file.Entry.Language, source.Edges(new(OfFile: true, path)), id => source.Node(id) is { } node && node.Set is null && node.Kind is not (CodeNodeKinds.Candidates or CodeNodeKinds.Generated))
            .Select(one => one with { Name = _texts.Of(one.Name), On = one.On is { } on ? _texts.Of(on) : null, From = source.Node(one.From)!.Id });

    private void Edges(List<LinkOwner> owners)
    {
        Of(GraphLookupTables.EdgesOfFile, [.. owners.Where(owner => owner.OfFile)]);
        Of(GraphLookupTables.EdgesOfNode, [.. owners.Where(owner => !owner.OfFile)]);

        // What reaches a node names the owners that give an edge to it, never an edge: a line that moves moves none of them.
        Numbers(GraphLookupTables.Reaching, () => owners.SelectMany(owner =>
        {
            var by = GraphLookupsFile.OwnerNumber(owner.OfFile, Number(owner));
            return (beneath?.ReachedBy(owner.OfFile, Number(owner)) ?? []).Select(to => (GraphTablesForm.Key(to), by, false))
                .Concat(source.Edges(owner).Select(edge => edge.To).Distinct(StringComparer.Ordinal).Select(to => (GraphTablesForm.Key(NumberOf(to)), by, true)));
        }));

        // An owner's edges are asked where they are written, never held for all of them.
        void Of(string table, List<LinkOwner> of) => Entries(table, of, owner => GraphTablesForm.Key(Number(owner)), owner => source.Edges(owner) is { Count: > 0 } edges ? GraphBytes.Listing(edges, (value, edge) =>
        {
            value.Write7BitEncodedInt(NumberOf(edge.From));
            value.Write7BitEncodedInt(NumberOf(edge.To));
            value.Write((byte)Kinds[edge.Kind]);
            value.Write((byte)Confidences[edge.Confidence]);
            value.Write7BitEncodedInt(edge.Line);
        }) : []);

        int Number(LinkOwner owner) => owner.OfFile ? _files[owner.Name] : _numbers[owner.Name];
    }

    private static Dictionary<string, int> Kinds { get; } = CodeEdgeKinds.All.Select((kind, at) => (kind, at)).ToDictionary(one => one.kind, one => one.at, StringComparer.Ordinal);

    private static Dictionary<string, int> Confidences { get; } = CodeConfidences.All.Select((confidence, at) => (confidence, at)).ToDictionary(one => one.confidence, one => one.at, StringComparer.Ordinal);

    private int NumberOf(string id) => _numbers.TryGetValue(id, out var number) ? number : beneath?.NumberOf(id) ?? throw new InvalidOperationException($"the link names the node '{id}', which it says no part of moved, and the graph's lookups hold none");

    private int NumberOfFile(string path) => _files.TryGetValue(path, out var number) ? number : beneath?.FileNumberOf(path) ?? throw new InvalidOperationException($"the link names the file '{path}', which it says did not move, and the graph's lookups hold none");

    /// <summary>
    /// What came to and went of one key's numbers, held as it is said and told once: most keys of a graph are one node's alone, and
    /// there are several for each node, so one number takes no more than itself.
    /// </summary>
    private sealed class NumbersMoved
    {
        // One that came as it is; one that went as its complement.
        private int _first;
        private int[] _more = [];
        private int _count;

        public void Add(int number, bool come)
        {
            var said = come ? number : ~number;

            if (_count == 0)
            {
                _first = said;
            }
            else
            {
                if (_count - 1 == _more.Length)
                {
                    Array.Resize(ref _more, Math.Max(2, 2 * _more.Length));
                }

                _more[_count - 1] = said;
            }

            _count++;
        }

        /// <summary>Those that went and those that came, but each that did both.</summary>
        public (IReadOnlyCollection<int> Gone, IReadOnlyCollection<int> Come) Told()
        {
            if (_count == 1)
            {
                return _first < 0 ? ([~_first], []) : ([], [_first]);
            }

            var (gone, come) = (new HashSet<int>(), new HashSet<int>());

            foreach (var said in _more.Take(_count - 1).Prepend(_first))
            {
                Work.Step();
                _ = said < 0 ? gone.Add(~said) : come.Add(said);
            }

            var both = gone.Intersect(come).ToList();
            gone.ExceptWith(both);
            come.ExceptWith(both);
            return (gone, come);
        }
    }

    /// <summary>Keys alike in every byte.</summary>
    private sealed class SameBytes : IEqualityComparer<byte[]>
    {
        public static SameBytes Are { get; } = new();

        public bool Equals(byte[]? one, byte[]? other) => one.AsSpan().SequenceEqual(other);

        public int GetHashCode(byte[] key)
        {
            var hash = new HashCode();
            hash.AddBytes(key);
            return hash.ToHashCode();
        }
    }

    /// <summary>One node as it was, and as it is: of each, what is recorded and what it is found by; null where the graph held none, or holds none, or finds it by nothing.</summary>
    private sealed record NodeTold(string Id, int Number, GraphLookupsNode? Was, GraphLookupsName? WasNamed, GraphLookupsNode? Record, GraphLookupsName? Named);

    /// <summary>What one file says beside its declarations: the references it makes by the name, what it names outside the repository, what no compiler could bind of declarations of generated code alone, what it leaves unsaid, and the names of its code no build compiles.</summary>
    private sealed record FileSaid(IReadOnlyList<(string Name, List<ExtractReference> Made)> Naming, IReadOnlyList<GraphOutside> Outside, IReadOnlyList<ExtractDynamic> Marks, GraphFileUnsaid Unsaid, IReadOnlyList<string> LeftOut);

    /// <summary>One file as it is now: its entry - null where it is gone -, its extract, the nodes it holds a part of, by id, and its declarations by theirs.</summary>
    private sealed record FileNow(CodeGraphFileEntry? Entry, FileExtract? Extract, IReadOnlyList<string> Holding, Lazy<ILookup<string, ExtractNode>> ById);
}

/// <summary>Which declaration speaks for a node, and what it is chosen by: one with a body before one with none, then by path, then by the line it begins on, then by its place.</summary>
/// <param name="File">Its file, by number.</param>
/// <param name="Bodiless">Whether it has no body.</param>
/// <param name="Start">The line it begins on.</param>
/// <param name="At">Its place among that file's declarations of the node.</param>
internal readonly record struct GraphSpeaking(int File, bool Bodiless, int Start, int At)
{
    /// <summary>The one order they are chosen by.</summary>
    public static IComparer<(string Path, bool Bodiless, int Start, int At)> Order { get; } = Comparer<(string Path, bool Bodiless, int Start, int At)>.Create(static (one, other)
        => one.Bodiless != other.Bodiless ? one.Bodiless.CompareTo(other.Bodiless)
            : string.CompareOrdinal(one.Path, other.Path) is var path and not 0 ? path
            : one.Start != other.Start ? one.Start.CompareTo(other.Start)
            : one.At.CompareTo(other.At));
}

/// <summary>One name a file names what is declared outside the repository by.</summary>
/// <param name="Name">The qualified name of what it names.</param>
/// <param name="On">The name it is asked by too, on the type of its first parameter; null where it is by none.</param>
/// <param name="From">The node it is made from.</param>
/// <param name="Line">Its line.</param>
/// <param name="Kind">The kind of edge it would be.</param>
internal sealed record GraphOutside(string Name, string? On, string From, int Line, string Kind)
{
    /// <summary>The keys it is asked by: the last place of each name it is asked by, that name, and its own.</summary>
    public IEnumerable<string> Keys => (On is null ? [Name] : new[] { Name, On }).Select(asked => $"{KeyOf(Last(asked))}{asked}\0{Name}");

    /// <summary>What every key of a name whose last place is <paramref name="last"/> begins with.</summary>
    public static string KeyOf(string last) => last + "\0";

    /// <summary>The name <paramref name="key"/> asks by, and the declaration's own.</summary>
    public static (string Asked, string Name) AskedBy(string key) => key.Split('\0') is [_, var asked, var name] ? (asked, name) : throw new InvalidDataException("the graph's lookups hold a name outside the repository that is none");

    /// <summary>The last place of <paramref name="name"/>.</summary>
    public static string Last(string name) => name[(name.LastIndexOf('.') + 1)..];

    /// <summary>
    /// What <paramref name="extract"/>, of the file at <paramref name="path"/>, names that is declared outside the repository, as the implementation that read it
    /// names it (<see cref="ICodeGraphExtractor.OutsideNamesOf"/>), each made from a node <paramref name="holds"/> says the view has.
    /// It chooses no test and joins no node, for no edge is made of it.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="extract">Its extract; null where none is held.</param>
    /// <param name="language">The implementation that read it.</param>
    /// <param name="edges">The edges that leave it, its imports among them.</param>
    /// <param name="holds">Whether the view holds a node.</param>
    public static IEnumerable<GraphOutside> Of(string path, FileExtract? extract, string? language, IEnumerable<CodeEdge> edges, Func<string, bool> holds)
    {
        if (extract is null || language is null || CodeGraphExtractors.OfThisBuild.Find(language) is not { } extractor)
        {
            return [];
        }

        var file = CodeGraphIds.FileId(path);
        var imported = Work.Each(edges).Where(edge => edge.From == file && edge.Kind == CodeEdgeKinds.Imports && CodeGraphIds.PathOf(edge.To) is not null)
            .ToLookup(edge => edge.Line, edge => CodeGraphIds.PathOf(edge.To)!);

        return Work.Each(extractor.OutsideNamesOf(extract, imported))
            .Select(naming => new GraphOutside(naming.Name, naming.On, naming.From?.Whole() ?? file, naming.Line, naming.Kind))
            .Where(naming => holds(naming.From));
    }
}
