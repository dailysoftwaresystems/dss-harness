using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;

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
/// counted in twos, and what is written of a change is written again as often at most.
/// </remarks>
/// <param name="source">What they are written from.</param>
/// <param name="beneath">The lookups beneath; null where there are none.</param>
internal sealed class GraphLookupsWriter(GraphLookupsSource source, GraphLookupsFile? beneath)
{
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<byte[], NumbersMoved>> _sets = new(StringComparer.Ordinal);
    private readonly Dictionary<byte[], int> _weights = new(SameBytes.Are);

    /// <summary>What the files name outside the repository, each name once: thousands name the framework's.</summary>
    private readonly SharedTexts _texts = new();
    private readonly Dictionary<string, IReadOnlyList<KeyValuePair<byte[], Func<byte[]>>>> _entries = new(StringComparer.Ordinal);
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

        foreach (var table in GraphLookupTables.All)
        {
            writer.Table(table, GraphLookupTables.IsKept(table) ? source.Kept?.Of(table, NumberOfFile) ?? [] : GraphLookupTables.LayeredAs(table) switch
            {
                GraphLayered.Count => _weights.Where(word => word.Value != 0).OrderBy(word => word.Key, ByBytes).Select(word => KeyValuePair.Create(word.Key, GraphNumbers.CountWritten(word.Value))),
                GraphLayered.Numbers => _sets.TryGetValue(table, out var sets)
                    ? sets.OrderBy(set => set.Key, ByBytes).Select(set => (set.Key, Moved: set.Value.Told())).Where(set => set.Moved.Gone.Count > 0 || set.Moved.Come.Count > 0)
                        .Select(set => KeyValuePair.Create(set.Key, GraphNumbers.Written(set.Moved.Gone, set.Moved.Come)))
                    : [],
                _ => _entries.TryGetValue(table, out var entries) ? Moved(table, entries, over) : [],
            });
        }

        writer.End(over ? GraphTables.Over : string.Empty);
    }

    /// <summary>Those of <paramref name="entries"/> that are not what the files beneath hold: one of no bytes is of a key that is gone, and is none where nothing beneath held it.</summary>
    private IEnumerable<KeyValuePair<byte[], byte[]>> Moved(string table, IReadOnlyList<KeyValuePair<byte[], Func<byte[]>>> entries, bool over)
        => entries.Select(entry => KeyValuePair.Create(entry.Key, entry.Value()))
            .Where(entry => over ? !(beneath!.Kept.Read.Find(table, entry.Key) ?? ReadOnlyMemory<byte>.Empty).Span.SequenceEqual(entry.Value) : entry.Value.Length > 0);

    /// <summary>Makes every entry; false where an extract an entry names is not held.</summary>
    private bool Make()
    {
        var owners = source.Owners.Distinct().ToList();
        List<string> touched = [.. source.Files.Concat(owners.Where(owner => owner.OfFile).Select(owner => owner.Name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var now = new Dictionary<string, FileNow>(StringComparer.Ordinal);
        var ids = new SortedSet<string>(owners.Where(owner => !owner.OfFile).Select(owner => owner.Name), StringComparer.Ordinal);

        if (!touched.All(Taken))
        {
            return false;
        }

        // A node that was of one file alone, and is of another too now or of that one alone, may hold what others there are written
        // against (GraphLookupsNode.Container): they are written again with it.
        foreach (var path in Work.Each(ids).Select(id => source.Node(id) is null ? null : beneath?.NodeOf(id)).Select(was => was is { Paths: [var only] } ? beneath!.PathAt(only) : null)
            .OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Where(path => !now.ContainsKey(path)).ToList())
        {
            touched.Add(path);

            if (!Taken(path))
            {
                return false;
            }
        }

        // A file's number and a node's are given once, in the order of their names where many come together.
        foreach (var path in touched)
        {
            _files[path] = beneath?.FileNumberOf(path) ?? _nextFile++;
        }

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
        return true;

        // What the file at a path holds now, and the nodes it held; false where its extract is not held.
        bool Taken(string path)
        {
            Work.Step();
            var entry = source.Entries.GetValueOrDefault(path);
            var held = entry is not null && source.Node(CodeGraphIds.FileId(path)) is not null;
            var extract = held ? source.Extract(path) : null;

            // Generated code the graph keeps out is linked by none of its extract, which its entry names (CodebaseGraphService.Linked).
            if (held && extract is null && entry is { Extract: not null, State: not CodeFileStates.Generated })
            {
                return false;
            }

            string[] holding = !held ? []
                : [.. (extract?.Nodes ?? []).Select(node => node.Id.Whole()).Append(CodeGraphIds.FileId(path)).Select(source.Node).OfType<CodeGraphSymbol>()
                    .Where(node => node.Paths.Contains(path, StringComparer.Ordinal)).Select(node => node.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            now[path] = new(held ? entry : null, extract, holding, new(() => (extract?.Nodes ?? []).ToLookup(node => node.Id.Whole() is var id && source.Node(id) is { } known ? known.Id : id, StringComparer.Ordinal)));
            ids.UnionWith(holding);
            ids.UnionWith(beneath?.HeldIn(path) ?? []);
            return true;
        }
    }

    private bool Nodes(SortedSet<string> ids, Dictionary<string, FileNow> now)
    {
        var nodes = new List<KeyValuePair<byte[], Func<byte[]>>>();
        var names = new List<KeyValuePair<byte[], Func<byte[]>>>();
        var qualified = new Dictionary<int, string>();
        var containers = Containers(now.Keys);

        foreach (var id in Work.Each(ids))
        {
            var number = _numbers[id];
            var was = beneath?.NodeOf(id);
            var wasNamed = was is { Held: true } ? beneath!.NameOf(number) : null;
            var node = source.Node(id);
            GraphLookupsNode? record = null;
            GraphLookupsName? named = null;

            if (node is not null)
            {
                if (Recorded(node, was, now) is not { } made)
                {
                    return false;
                }

                (record, named) = (made.Record with { Container = containers.TryGetValue(id, out var within) ? _numbers[within] : null }, made.Named ?? wasNamed);
            }

            if (named is not null)
            {
                qualified[number] = named.Named.Qualified;
            }

            nodes.Add(new(GraphTablesForm.Key(number), () => record?.Written(containers.GetValueOrDefault(id)) ?? []));
            names.Add(new(GraphTablesForm.Key(number), () => named?.Written(NumberOfFile(named.Named.Path), record!.Container is { } within ? qualified.GetValueOrDefault(within) : null) ?? []));

            _nodes += (record is null ? 0 : 1) - (was is null ? 0 : 1);
            _named += (named is null ? 0 : 1) - (wasNamed is null ? 0 : 1);
            Said(number, was, wasNamed, come: false);
            Said(number, record, named, come: true);
        }

        _entries[GraphLookupTables.Nodes] = InOrder(nodes);
        _entries[GraphLookupTables.Names] = InOrder(names);
        return true;
    }

    /// <summary>
    /// The node each node of the files at <paramref name="paths"/> has its id written against (<see cref="GraphLookupsNode.Container"/>): the first that
    /// contains it, where both are of that file alone, its id is the shorter - so none is written, through others, against itself - and they begin alike.
    /// </summary>
    private Dictionary<string, string> Containers(IEnumerable<string> paths)
    {
        var containers = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            foreach (var edge in Work.Each(source.Edges(new(OfFile: true, path))))
            {
                if (edge.Kind == CodeEdgeKinds.Contains && edge.From.Length < edge.To.Length && edge.From[0] == edge.To[0]
                    && source.Node(edge.From) is { Set: null, Paths: [var from] } && source.Node(edge.To) is { Set: null, Paths: [var to] } && from == path && to == path)
                {
                    containers.TryAdd(edge.To, edge.From);
                }
            }
        }

        return containers;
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

    /// <summary>What the node of <paramref name="number"/> is looked up by, as <paramref name="record"/> and <paramref name="named"/> say it: put in where it is so now, taken out where it was.</summary>
    private void Said(int number, GraphLookupsNode? record, GraphLookupsName? named, bool come)
    {
        if (record is null)
        {
            return;
        }

        Put(GraphLookupTables.Kinds, record.Kind, number, come);
        Put(GraphLookupTables.Handles, GraphLookupsNode.HashOf(record.Id), number, come);

        if (named is null)
        {
            return;
        }

        var qualified = named.Named.Qualified;
        Put(GraphLookupTables.Qualified, qualified, number, come);

        // A component is named by each of its element selectors too, as markup writes them: app-cart reaches its component.
        foreach (var name in named.Selectors.Prepend(named.Named.Name).Distinct(StringComparer.Ordinal))
        {
            Put(GraphLookupTables.Simple, name, number, come);
        }

        if (named.IsKey && CodeKeyPaths.Unescaped(qualified) is var loose && loose != qualified)
        {
            Put(GraphLookupTables.Loose, loose, number, come);
        }

        foreach (var word in GraphLookupsHeld.WordsOf(named.Named).Distinct(StringComparer.Ordinal))
        {
            Put(GraphLookupTables.Words, word, number, come);
        }

        foreach (var word in GraphLookupsHeld.WordsOf(qualified).Distinct(StringComparer.Ordinal))
        {
            var key = GraphTablesForm.Key(word);
            _weights[key] = _weights.GetValueOrDefault(key) + (come ? 1 : -1);
        }
    }

    private void Files(List<string> touched, Dictionary<string, FileNow> now)
    {
        _entries[GraphLookupTables.Path] = InOrder(touched.Select(path => new KeyValuePair<byte[], Func<byte[]>>(GraphTablesForm.Key(_files[path]), () => now[path].Entry is null ? [] : GraphTablesForm.Key(path))));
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
            value.Write(extract.Dynamic.Count > 0);
            GraphBytes.List(value, extract.Marks, GraphLookupsFile.MarkWritten);
            GraphBytes.List(value, GraphFileSaid.LacksOf(extract), GraphLookupsFile.LackWritten);
        }));
        Each(GraphLookupTables.Answers, (path, file) =>
        {
            var answers = GraphFileAnswersOf.Extract(file.Extract)
                | (source.Generates(new CodeGraphFile(path, file.Entry!.Language, file.Extract)) ? GraphFileAnswers.Generators : GraphFileAnswers.None);
            return answers == GraphFileAnswers.None ? [] : [(byte)answers, (byte)((int)answers >> 8)];
        });
        var unsaid = new Dictionary<string, GraphFileUnsaid>(StringComparer.Ordinal);
        Each(GraphLookupTables.Unsaid, (path, _) => unsaid[path].Written());
        Each(GraphLookupTables.Untold, (path, file) => CodeFileStates.Untold(file.Entry!.State) ? [1] : []);

        // What a file names is its own entry, and each name says which files name it.
        var naming = new Dictionary<string, List<(string Name, List<ExtractReference> Made)>>(StringComparer.Ordinal);
        var outside = new Dictionary<string, List<GraphOutside>>(StringComparer.Ordinal);
        var marks = new Dictionary<string, List<ExtractDynamic>>(StringComparer.Ordinal);

        foreach (var path in Work.Each(touched))
        {
            var (file, number) = (now[path], _files[path]);
            naming[path] = [.. (file.Extract?.References ?? []).Where(reference => !reference.Probe).GroupBy(reference => reference.Name, StringComparer.Ordinal)
                .OrderBy(name => name.Key, StringComparer.Ordinal).Select(name => (name.Key, name.ToList()))];
            outside[path] = [.. OutsideOf(path, file)];
            marks[path] = [.. (file.Extract?.Built?.Dynamic ?? []).Where(mark => mark.Node is not null && CodeGraphResolverMarks.IsOne(mark.Kind))];

            unsaid[path] = GraphFileUnsaid.Of(path, file.Extract);

            Turned(GraphLookupTables.Saying, number, beneath?.UnsaidIn(path).Foreign, unsaid[path].Foreign);
            Turned(GraphLookupTables.Naming, number, beneath?.NamesIn(path), naming[path].Select(name => name.Name));
            Turned(GraphLookupTables.OutsideNaming, number, beneath?.OutsideIn(path).Select(one => one.Name), outside[path].Select(one => one.Name));
            Turned(GraphLookupTables.OutsideAsked, number, beneath?.OutsideIn(path).SelectMany(one => one.Keys), outside[path].SelectMany(one => one.Keys));
            Turned(GraphLookupTables.Marking, number, beneath?.MarksIn(path).Select(mark => mark.Node!.Whole()), marks[path].Select(mark => mark.Node!.Whole()));
        }

        Each(GraphLookupTables.Named, (path, _) => naming[path].Count == 0 ? [] : GraphBytes.Listing(naming[path], (value, name) =>
        {
            value.Write(name.Name);
            GraphBytes.List(value, name.Made, (made, reference) =>
            {
                From(made, reference.From.Whole());
                made.Write7BitEncodedInt(reference.Line);
            });
        }));
        Each(GraphLookupTables.Outside, (path, _) => outside[path].Count == 0 ? [] : GraphBytes.Listing(outside[path], (value, one) =>
        {
            value.Write(one.Name);
            GraphBytes.Optional(value, one.On, static (on, name) => on.Write(name));
            From(value, one.From);
            value.Write7BitEncodedInt(one.Line);
            value.Write(one.Kind);
        }));
        Each(GraphLookupTables.Marks, (path, _) => marks[path].Count == 0 ? [] : GraphBytes.Listing(marks[path], GraphLookupsFile.MarkWritten));

        void Each(string table, Func<string, FileNow, byte[]> value)
            => _entries[table] = InOrder(touched.Select(path => new KeyValuePair<byte[], Func<byte[]>>(GraphTablesForm.Key(path), () => now[path].Entry is null ? [] : value(path, now[path]))));

        void Turned(string table, int number, IEnumerable<string>? was, IEnumerable<string> now)
        {
            foreach (var key in (was ?? []).Distinct(StringComparer.Ordinal))
            {
                Put(table, key, number, come: false);
            }

            foreach (var key in now.Distinct(StringComparer.Ordinal))
            {
                Put(table, key, number, come: true);
            }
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
        var (ofFile, ofNode) = (new List<KeyValuePair<byte[], Func<byte[]>>>(), new List<KeyValuePair<byte[], Func<byte[]>>>());

        foreach (var owner in Work.Each(owners))
        {
            var edges = source.Edges(owner);
            var number = owner.OfFile ? _files[owner.Name] : _numbers[owner.Name];
            (owner.OfFile ? ofFile : ofNode).Add(new(GraphTablesForm.Key(number), () => edges.Count == 0 ? [] : GraphBytes.Listing(edges, (value, edge) =>
            {
                value.Write7BitEncodedInt(NumberOf(edge.From));
                value.Write7BitEncodedInt(NumberOf(edge.To));
                value.Write((byte)Kinds[edge.Kind]);
                value.Write((byte)Confidences[edge.Confidence]);
                value.Write7BitEncodedInt(edge.Line);
            })));

            // What reaches a node names the owners that give an edge to it, never an edge: a line that moves moves none of them.
            var by = GraphLookupsFile.OwnerNumber(owner.OfFile, number);

            foreach (var to in beneath?.ReachedBy(owner.OfFile, number) ?? [])
            {
                Put(GraphLookupTables.Reaching, GraphTablesForm.Key(to), by, come: false);
            }

            foreach (var to in edges.Select(edge => edge.To).Distinct(StringComparer.Ordinal))
            {
                Put(GraphLookupTables.Reaching, GraphTablesForm.Key(NumberOf(to)), by, come: true);
            }
        }

        _entries[GraphLookupTables.EdgesOfFile] = InOrder(ofFile);
        _entries[GraphLookupTables.EdgesOfNode] = InOrder(ofNode);
    }

    private static Dictionary<string, int> Kinds { get; } = CodeEdgeKinds.All.Select((kind, at) => (kind, at)).ToDictionary(one => one.kind, one => one.at, StringComparer.Ordinal);

    private static Dictionary<string, int> Confidences { get; } = CodeConfidences.All.Select((confidence, at) => (confidence, at)).ToDictionary(one => one.confidence, one => one.at, StringComparer.Ordinal);

    private int NumberOf(string id) => _numbers.TryGetValue(id, out var number) ? number : beneath?.NumberOf(id) ?? throw new InvalidOperationException($"the link names the node '{id}', which it says no part of moved, and the graph's lookups hold none");

    private int NumberOfFile(string path) => _files.TryGetValue(path, out var number) ? number : beneath?.FileNumberOf(path) ?? throw new InvalidOperationException($"the link names the file '{path}', which it says did not move, and the graph's lookups hold none");

    private void Put(string table, string key, int number, bool come) => Put(table, table == GraphLookupTables.OutsideAsked ? GraphTablesForm.Key(key) : GraphTablesForm.NameKey(key), number, come);

    /// <summary>Puts <paramref name="number"/> in what <paramref name="table"/> holds at <paramref name="key"/>, or takes it out: taken out and put in again, it is neither. Each once at most.</summary>
    private void Put(string table, byte[] key, int number, bool come)
    {
        var sets = _sets.TryGetValue(table, out var known) ? known : _sets[table] = new(SameBytes.Are);
        (sets.TryGetValue(key, out var set) ? set : sets[key] = new()).Add(number, come);
    }

    private static List<KeyValuePair<byte[], Func<byte[]>>> InOrder(IEnumerable<KeyValuePair<byte[], Func<byte[]>>> entries) => [.. entries.OrderBy(entry => entry.Key, ByBytes)];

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
