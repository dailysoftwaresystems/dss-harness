using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using NodeAt = DssHarness.Core.Codebase.CodebaseGraphQueries.NodeAt;

namespace DssHarness.Core.Codebase;

/// <summary>What a graph's lookups on the disk were made of, and what a sync that finds them standing says of the graph with no other read of it.</summary>
/// <param name="Graph">The digest of the manifest the graph was linked from.</param>
/// <param name="Linker">The revision of the linker that linked it.</param>
/// <param name="Tree">Where the tree it was linked of stood.</param>
/// <param name="KeyNaming">The naming policies its keys were joined under; null for the default.</param>
/// <param name="Nodes">How many nodes it holds, its sets, its candidates and what only generated code declares among them.</param>
/// <param name="Edges">How many edges.</param>
/// <param name="EdgeKinds">How many of each kind.</param>
/// <param name="Languages">How many files each implementation read, and the nodes they hold.</param>
/// <param name="Names">How many nodes have a name, which a word's weight is counted among.</param>
/// <param name="NextNode">The number the next node that comes is given.</param>
/// <param name="NextFile">The number the next file that comes is given.</param>
internal sealed record GraphLookupsMade(
    string Graph,
    int Linker,
    string? Tree,
    IReadOnlyList<string>? KeyNaming,
    int Nodes,
    int Edges,
    IReadOnlyList<CodebaseGraphEdgeKind> EdgeKinds,
    IReadOnlyList<CodebaseGraphLanguage> Languages,
    int Names,
    int NextNode,
    int NextFile)
{
    /// <summary>
    /// How many nodes other than files' of each scheme it holds, where its lookups hold what a change of its tree is linked from
    /// (<see cref="LinkKeptFile"/>); null where they do not, and a change is linked from the whole tree.
    /// </summary>
    public IReadOnlyDictionary<string, int>? Schemes { get; init; }

    /// <summary>What each project file whose build runs generators no table names was linked with (<see cref="CodeGraphFile.Generators"/>), by its path, which no extract holds; null where none does.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Generators { get; init; }

    /// <summary>How many references the last link of the whole tree found (<see cref="CodeGraphLinked.References"/>): what a link of it costs, and so when it is less work than linking what a change reaches (<see cref="LinkPatcher"/>).</summary>
    public int References { get; init; }

    /// <summary>Whether the lookups are those of the manifest of <paramref name="graph"/>, linked as this build links a tree standing at <paramref name="tree"/> under <paramref name="keyNaming"/>: the manifest's digest is of its files alone, so it says neither where they stood nor how their keys were joined.</summary>
    public bool IsOf(string graph, string tree, IReadOnlyList<string>? keyNaming)
        => Graph == graph && Linker == CodeGraphLinker.Revision && CodebaseGraphShape.LinkedAlike(Tree, KeyNaming, tree, keyNaming);
}

/// <summary>The record of a graph's lookups, <c>lookups/&lt;digest&gt;.json</c>: what they were made of, and the files that hold them.</summary>
/// <param name="Made">What they were made of.</param>
/// <param name="Files">The files, the oldest first, each over those before it.</param>
internal sealed record GraphLookupsRecord(GraphLookupsMade Made, IReadOnlyList<GraphLookupsRecordFile> Files)
{
    /// <summary>What is wrong with the record; null where nothing is.</summary>
    public string? Problem()
        => Made is null || string.IsNullOrWhiteSpace(Made.Graph) || Made.EdgeKinds is null || Made.Languages is null ? "it says nothing of what its lookups were made of"
            : Files is not { Count: > 0 } ? "it names no file"
            : Files.Any(file => file is null || string.IsNullOrWhiteSpace(file.Name) || Path.GetFileName(file.Name) != file.Name || string.IsNullOrWhiteSpace(file.Digest)) ? "it names a file by nothing, or by more than a name beside it"
            : null;
}

/// <summary>One file a graph's lookups are held in, as their record names it.</summary>
/// <param name="Name">Its name, beside the record.</param>
/// <param name="Digest">Its directory's digest (<see cref="GraphTables.Digest"/>), so no other is read for it.</param>
internal sealed record GraphLookupsRecordFile(string Name, string Digest);

/// <summary>One file of a graph's lookups, open.</summary>
/// <param name="Name">Its name in their directory; null of what this process alone holds, over files that are another graph's.</param>
/// <param name="Tables">What it holds.</param>
internal sealed record GraphLookupsLayer(string? Name, GraphTables Tables);

/// <summary>
/// A graph's lookups as this process opened them: held by the tree they are of, and read by every view of it. Those of an agent's view, or of one side of
/// a change, are the files of the graph they were linked from with one layer over them, on no disk, that holds what is otherwise.
/// </summary>
/// <param name="Layers">Their files, the oldest first.</param>
/// <param name="Made">What they were made of.</param>
internal sealed record GraphLookupsKept(IReadOnlyList<GraphLookupsLayer> Layers, GraphLookupsMade Made)
{
    private volatile bool _unread;

    /// <summary>The files, read as one.</summary>
    public GraphLayers Read { get; } = new([.. Layers.Select(layer => layer.Tables)]);

    /// <summary>Whether a record on the disk names them all: not where a layer is this process's alone, nor where the graph they are of was no longer the one on the disk as they were written.</summary>
    public bool Recorded { get; init; } = Layers.All(layer => layer.Name is not null);

    /// <summary>The record that names them.</summary>
    public GraphLookupsRecord Record => new(Made, [.. Layers.Select(layer => new GraphLookupsRecordFile(layer.Name ?? throw new InvalidOperationException("a layer on no disk is named by no record"), layer.Tables.Digest))]);

    /// <summary>Whether a part of a file was found not to read, so no view made since reads them.</summary>
    public bool Unread
    {
        get => _unread;
        set => _unread = value;
    }
}

/// <summary>
/// The lookups of a graph read by place from the files they are kept in (<see cref="IGraphLookups"/>): an answer reads what it
/// asks for and no more, however large the graph. They answer what the lookups a view held in this process does
/// (<see cref="GraphLookupsHeld"/>), and are written by <see cref="GraphLookupsWriter"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each file's own is one entry a table, so what a change of one file moves is that file's entries: its declarations with their
/// lines, its literals, the references it makes, and the edges it gives. An edge is kept once, with the owner that gives it
/// (<see cref="LinkOwner"/>), and what reaches a node is kept as the owners that give an edge to it, never with a line, so a line
/// that moves moves one entry. What an edit elsewhere can change of a node - whether it is a test by its type or its macro,
/// how long its handle is - is no entry of it: it is asked of the graph as it stands.
/// </para>
/// <para>
/// Every block is checked as it is read (<see cref="GraphTables"/>). One that is not what its file names, or a file that can no
/// longer be read, ends the reading of them, never the answer: from then on every question is answered by the lookups of
/// the view made in this process, which are the same, and the files are said and made again.
/// </para>
/// </remarks>
internal sealed class GraphLookupsFile : IGraphLookups
{
    private readonly GraphLayers _tables;
    private readonly Func<IGraphLookups> _held;
    private readonly Action<string> _unread;
    private readonly Func<string, FileExtract?> _extract;
    private readonly Func<string, bool> _mayRead;
    private readonly ConcurrentDictionary<string, FileExtract?> _extracts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, GraphFileSaid?> _said = new(StringComparer.Ordinal);

    /// <summary>What each file holds that a question of the whole tree looks for: read once, where first asked.</summary>
    private readonly Lazy<List<(string Path, GraphFileAnswers Answers)>> _answers;
    private readonly ConcurrentDictionary<int, GraphLookupsNode> _nodes = new();
    private readonly ConcurrentDictionary<int, GraphLookupsName> _names = new();
    private readonly ConcurrentDictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<int, string> _handles = new();
    private readonly ConcurrentDictionary<int, string> _paths = new();
    private readonly ConcurrentDictionary<string, FileDeclared> _declared = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(bool OfFile, int Owner), ILookup<int, EdgeRecord>> _leaving = new();
    private readonly ConcurrentDictionary<(bool OfFile, int Owner), ILookup<int, EdgeRecord>> _reaching = new();
    private readonly ConcurrentDictionary<string, bool> _testedTypes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _writesTest = new(StringComparer.Ordinal);
    private readonly Lock _ending = new();
    private IGraphLookups? _instead;

    /// <summary>Reads <paramref name="kept"/>.</summary>
    /// <param name="kept">The files, open, and what they were made of.</param>
    /// <param name="extract">Reads the extract of a file by its path.</param>
    /// <param name="held">Makes the lookups of the view in this process, which answer once a file does not read.</param>
    /// <param name="unread">Told once why one does not read.</param>
    /// <param name="mayRead">Whether an implementation the graph uses may read a file; every file where it is not given.</param>
    public GraphLookupsFile(GraphLookupsKept kept, Func<string, FileExtract?> extract, Func<IGraphLookups> held, Action<string> unread, Func<string, bool>? mayRead = null)
    {
        ArgumentNullException.ThrowIfNull(kept);
        (Kept, _tables) = (kept, kept.Read);
        (_extract, _held, _unread, _mayRead) = (extract, held, unread, mayRead ?? (_ => true));
        _answers = new(() => [.. _tables.Each(GraphLookupTables.Answers).Select(entry => (Encoding.UTF8.GetString(entry.Key), (GraphFileAnswers)(entry.Value.Span[0] | (entry.Value.Span[1] << 8))))], LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>The files read.</summary>
    internal GraphLookupsKept Kept { get; }

    /// <summary>What they were made of.</summary>
    internal GraphLookupsMade Made => Kept.Made;

    /// <inheritdoc/>
    public string Graph => Made.Graph;

    /// <inheritdoc/>
    public IEnumerable<string> Ids => Asked<IEnumerable<string>>(() => InOrder(EveryNode().Where(node => node.Held).Select(node => node.Id)), held => held.Ids);

    /// <inheritdoc/>
    public IEnumerable<CodeGraphSymbolEntry> Sets
        => Asked<IEnumerable<CodeGraphSymbolEntry>>(() => [.. NodesOf(CodeNodeKinds.Files).Select(EntryOf).OrderBy(node => node.Id, StringComparer.Ordinal)], held => held.Sets);

    /// <inheritdoc/>
    public IEnumerable<string> OfKind(string kind) => Asked<IEnumerable<string>>(() => InOrder(NodesOf(kind).Where(node => node.Held).Select(node => node.Id)), held => held.OfKind(kind));

    /// <inheritdoc/>
    public IEnumerable<GraphNamed> Named
        => Asked<IEnumerable<GraphNamed>>(() => NamedAt(_tables.Each(GraphLookupTables.Names).Select(entry => GraphTablesForm.Number(entry.Key))), held => held.Named);

    /// <inheritdoc/>
    public IEnumerable<GraphNamed> Like(Func<string, bool> simple, Func<string, bool> qualified)
        => Asked<IEnumerable<GraphNamed>>(
            () => NamedAt(NumbersWhere(GraphLookupTables.Simple, simple, name => name.Selectors.Prepend(name.Named.Name)).Concat(NumbersWhere(GraphLookupTables.Qualified, qualified, name => [name.Named.Qualified]))),
            held => held.Like(simple, qualified));

    /// <inheritdoc/>
    public IEnumerable<GraphNamed> Worded(IReadOnlyCollection<string> words)
        => Asked<IEnumerable<GraphNamed>>(
            () =>
            {
                var holding = words.Distinct(StringComparer.Ordinal).Select(word => NumbersOf(GraphLookupTables.Words, word)).OrderBy(numbers => numbers.Count).ToList();
                return holding.Count == 0 ? Named : NamedAt(holding.Skip(1).Aggregate<IReadOnlyList<int>, IEnumerable<int>>(holding[0], (kept, next) => kept.Intersect(next)));
            },
            held => held.Worded(words));

    /// <inheritdoc/>
    public IEnumerable<KeyValuePair<string, FileExtract?>> Extracts
        => Asked<IEnumerable<string>>(() => PathsIn(GraphLookupTables.Paths), held => [.. held.Extracts.Select(file => file.Key)]).Select(path => KeyValuePair.Create(path, Extract(path)));

    /// <inheritdoc/>
    public IEnumerable<GraphFileLiterals> Literals
        => Asked<IEnumerable<GraphFileLiterals>>(
            () => [.. _tables.Each(GraphLookupTables.Literals).Select(entry => new GraphFileLiterals(
                Encoding.UTF8.GetString(entry.Key),
                GraphBytes.Listed(entry.Value, reader => new GraphFileLiteral(reader.ReadString(), GraphBytes.Listed(reader, one => (one.Read7BitEncodedInt(), GraphBytes.Optional(one, FromOf)))))))],
            held => held.Literals);

    /// <inheritdoc/>
    public IReadOnlySet<string> Unheld
        => Asked<IReadOnlySet<string>>(
            () => new SortedSet<string>(_extracts.Where(asked => asked.Value is null && _tables.Find(GraphLookupTables.Said, GraphTablesForm.Key(asked.Key)) is not null).Select(asked => asked.Key), StringComparer.Ordinal),
            held => held.Unheld);

    /// <inheritdoc/>
    public IReadOnlyList<string> Answering(GraphFileAnswers asked) => Asked<IReadOnlyList<string>>(() => AnswersKept(asked), held => held.Answering(asked));

    /// <inheritdoc/>
    public GraphFileUnsaid Unsaid(string path) => Asked(() => UnsaidIn(path), held => held.Unsaid(path));

    /// <summary>What the code of the file at <paramref name="path"/> leaves unsaid, as these files hold it.</summary>
    /// <exception cref="InvalidDataException">A part of the lookups does not read.</exception>
    internal GraphFileUnsaid UnsaidIn(string path) => _tables.Find(GraphLookupTables.Unsaid, GraphTablesForm.Key(path)) is { } value ? GraphFileUnsaid.Read(value) : GraphFileUnsaid.None;

    /// <inheritdoc/>
    public IReadOnlyList<string> Saying(string id) => Asked<IReadOnlyList<string>>(() => InOrder(FilesBy(GraphLookupTables.Saying, id)), held => held.Saying(id));

    /// <summary>
    /// The files, by path, that a telling of the generators of the tree's projects reads (<see cref="ICodeGraphResolver.TellsOfGenerators"/>), as
    /// they were linked.
    /// </summary>
    /// <exception cref="InvalidDataException">A part of the lookups does not read.</exception>
    internal IReadOnlyList<string> Generating() => AnswersKept(GraphFileAnswers.Generators);

    private List<string> AnswersKept(GraphFileAnswers asked) => InOrder(_answers.Value.Where(file => (file.Answers & asked) != 0).Select(file => file.Path));

    /// <inheritdoc/>
    public IReadOnlyList<string> Untold => Asked<IReadOnlyList<string>>(() => [.. PathsIn(GraphLookupTables.Untold).Where(_mayRead)], held => held.Untold);

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? Symbol(string id) => Asked(() => NodeOf(id) is { Held: true } node ? EntryOf(node) : null, held => held.Symbol(id));

    /// <inheritdoc/>
    public bool Holds(string id) => Asked(() => NodeOf(id) is { Held: true }, held => held.Holds(id));

    /// <inheritdoc/>
    public string? KindOf(string id) => Asked(() => NodeOf(id)?.Kind, held => held.KindOf(id));

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? SetOf(string id) => Asked(() => NodeOf(id) is { Set: not null } node ? EntryOf(node) : null, held => held.SetOf(id));

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? CandidatesOf(string id) => Asked(() => NodeOf(id) is { Kind: CodeNodeKinds.Candidates } node ? EntryOf(node) : null, held => held.CandidatesOf(id));

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? GeneratedOf(string id) => Asked(() => NodeOf(id) is { Kind: CodeNodeKinds.Generated } node ? EntryOf(node) : null, held => held.GeneratedOf(id));

    /// <inheritdoc/>
    public string? Handled(string handle)
        => Asked(
            () => handle.Length >= CodeGraphIds.HandleLength && FileContentHash.SpellsPrefix(handle) && HashedAs(handle).ToList() is [var id] && NodeOf(id) is { Held: true } && HandleOf(id) == handle ? id : null,
            held => held.Handled(handle));

    /// <inheritdoc/>
    public IEnumerable<string> Qualified(string name) => Asked<IEnumerable<string>>(() => IdsBy(GraphLookupTables.Qualified, name), held => held.Qualified(name));

    /// <inheritdoc/>
    public IEnumerable<string> Simple(string name) => Asked<IEnumerable<string>>(() => IdsBy(GraphLookupTables.Simple, name), held => held.Simple(name));

    /// <inheritdoc/>
    public IEnumerable<string> Loose(string name) => Asked<IEnumerable<string>>(() => IdsBy(GraphLookupTables.Loose, name), held => held.Loose(name));

    /// <inheritdoc/>
    public IReadOnlyList<NodeAt> Declared(string id)
        => Asked<IReadOnlyList<NodeAt>>(() => NodeOf(id) is { Held: true } node ? [.. node.Paths.SelectMany(path => DeclaredAt(id, PathAt(path)))] : [], held => held.Declared(id));

    /// <inheritdoc/>
    public NodeAt? Speaking(string id)
        => Asked(
            () =>
            {
                if (NodeOf(id) is not { Held: true } node)
                {
                    return null;
                }

                if (node.Speaking is { } speaking)
                {
                    return DeclaredAt(id, PathAt(speaking.File))[speaking.At];
                }

                var path = node.Paths.Count > 0 ? PathAt(node.Paths[0]) : string.Empty;
                return new NodeAt(path, GraphLookupsHeld.Alone(node.Id, node.Kind, path, node.Lines));
            },
            held => held.Speaking(id));

    /// <inheritdoc/>
    public NodeAt? DeclaredIn(string id, string path) => Asked(() => NodeOf(id) is { Held: true } ? DeclaredAt(id, path).MinBy(one => one.Node.Start) : null, held => held.DeclaredIn(id, path));

    /// <inheritdoc/>
    public bool IsPartIn(string id, string path) => Asked(() => NumberOf(id) is { } number && DeclaredBy(path).Holding.Contains(number), held => held.IsPartIn(id, path));

    /// <inheritdoc/>
    public IReadOnlyList<string> InFile(string path) => Asked<IReadOnlyList<string>>(() => InOrder(DeclaredBy(path).Holding.Select(number => NodeAtNumber(number).Id)), held => held.InFile(path));

    /// <inheritdoc/>
    public IReadOnlyList<string> OtherParts(string id)
        => Asked<IReadOnlyList<string>>(
            () => InOrder(EdgesOut(id).Where(edge => edge.Kind == CodeEdgeKinds.PartOf).Select(edge => edge.To)
                .Concat(EdgesIn(id).Where(edge => edge.Kind == CodeEdgeKinds.PartOf).Select(edge => edge.From))
                .Distinct(StringComparer.Ordinal)),
            held => held.OtherParts(id));

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> Out(string id) => Asked<IEnumerable<CodeEdge>>(() => EdgesOut(id), held => held.Out(id));

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> In(string id) => Asked<IEnumerable<CodeEdge>>(() => EdgesIn(id), held => held.In(id));

    /// <inheritdoc/>
    public GraphFileSaid? Said(string path)
        => _said.GetOrAdd(path, at => Asked(
            () =>
            {
                if (_tables.Find(GraphLookupTables.Said, GraphTablesForm.Key(at)) is not { } value)
                {
                    return null;
                }

                using var reader = GraphBytes.Reading(value);
                return new GraphFileSaid(reader.ReadBoolean(), reader.ReadBoolean(), GraphBytes.Listed(reader, MarkOf), GraphBytes.Listed(reader, LackOf));
            },
            held => held.Said(at)));

    /// <inheritdoc/>
    public IReadOnlyList<(string From, int Line)> Making(string path) => Asked(() => GraphLookupsHeld.InOrder(ReferencesIn(path).SelectMany(named => named.Made)), held => held.Making(path));

    /// <inheritdoc/>
    public FileExtract? Extract(string path) => _extracts.GetOrAdd(path, _extract);

    /// <inheritdoc/>
    public IEnumerable<(string Path, string From, int Line)> References(string name)
        => Asked<IEnumerable<(string Path, string From, int Line)>>(
            () => [.. FilesBy(GraphLookupTables.Naming, name).SelectMany(path => ReferencesIn(path).Where(named => named.Name == name).SelectMany(named => named.Made).Select(made => (path, made.From, made.Line)))],
            held => held.References(name));

    /// <inheritdoc/>
    public IReadOnlyList<string> FilesNaming(string name) => Asked<IReadOnlyList<string>>(() => InOrder(FilesBy(GraphLookupTables.Naming, name)), held => held.FilesNaming(name));

    /// <inheritdoc/>
    public IReadOnlyList<string> FilesLeavingOut(string name) => Asked<IReadOnlyList<string>>(() => InOrder(FilesBy(GraphLookupTables.LeavingOut, name)), held => held.FilesLeavingOut(name));

    /// <inheritdoc/>
    public IEnumerable<(string Asked, string Name)> OutsideAsked(string last)
        => Asked<IEnumerable<(string Asked, string Name)>>(
            () => [.. _tables.Beginning(GraphLookupTables.OutsideAsked, GraphTablesForm.Key(GraphOutside.KeyOf(last))).Select(entry => GraphOutside.AskedBy(Encoding.UTF8.GetString(entry.Key)))
                .OrderBy(asked => asked.Asked, StringComparer.Ordinal).ThenBy(asked => asked.Name, StringComparer.Ordinal)],
            held => held.OutsideAsked(last));

    /// <inheritdoc/>
    public IEnumerable<(string Path, string From, int Line, string Kind)> OutsideMade(string name)
        => Asked<IEnumerable<(string Path, string From, int Line, string Kind)>>(
            () => [.. FilesBy(GraphLookupTables.OutsideNaming, name).SelectMany(path => OutsideIn(path).Where(one => one.Name == name).Select(one => (path, one.From, one.Line, one.Kind)))],
            held => held.OutsideMade(name));

    /// <inheritdoc/>
    public IEnumerable<ExtractDynamic> MarksOf(string id)
        => Asked<IEnumerable<ExtractDynamic>>(() => [.. FilesBy(GraphLookupTables.Marking, id).SelectMany(MarksIn).Where(mark => mark.Node!.Whole() == id)], held => held.MarksOf(id));

    /// <inheritdoc/>
    public bool IsTestFile(string path)
        => Asked(() => DeclaredBy(path) is var file && (file.HoldsTest || file.ByType.Any(IsTestedByType) || file.ByMacro.Any(IsTestedByMacro)), held => held.IsTestFile(path));

    /// <inheritdoc/>
    public bool IsTestByType(string id) => Asked(() => IsTestedByType(id), held => held.IsTestByType(id));

    /// <inheritdoc/>
    public IReadOnlyList<ExtractDynamic> Unplaced(string path)
        => Asked<IReadOnlyList<ExtractDynamic>>(
            () => [.. DeclaredBy(path).Holding.Select(NodeAtNumber)
                .Where(node => node.Signs.Contains(CodeGraphResolverMarks.Unplaced, StringComparer.Ordinal))
                .OrderBy(node => node.Id, StringComparer.Ordinal)
                .Select(node => DeclaredBy(path).Of(node.Id).MinBy(part => part.Start))
                .OfType<ExtractNode>()
                .Select(part => GraphLookupsHeld.UnplacedAt(part.Start))],
            held => held.Unplaced(path));

    /// <inheritdoc/>
    public int External(string id) => Asked(() => NodeOf(id)?.External ?? 0, held => held.External(id));

    /// <inheritdoc/>
    public IReadOnlyList<string> Signs(string id) => Asked(() => NodeOf(id)?.Signs ?? [], held => held.Signs(id));

    /// <inheritdoc/>
    public IReadOnlyList<string> Words(string id) => Speaking(id) is { } speaking ? GraphLookupsHeld.WordsOf(speaking.Node.Qualified.Whole()) : [];

    /// <inheritdoc/>
    public double WeightOf(string word)
        => Asked(() => _tables.Count(GraphLookupTables.Weights, GraphTablesForm.Key(word)) is > 0 and var count ? GraphLookupsHeld.Weight(count, Made.Names) : 1.0, held => held.WeightOf(word));

    /// <summary>The number of the node <paramref name="id"/>; null where the graph holds none.</summary>
    internal int? NumberOf(string id)
    {
        if (_numbers.TryGetValue(id, out var known))
        {
            return known;
        }

        // The nodes whose id's hash begins as this one's does: one, but where two of the graph's begin alike.
        foreach (var number in _tables.Numbers(GraphLookupTables.Handles, GraphLookupsNode.HashOf(id)))
        {
            if (NodeAtNumber(number).Id == id)
            {
                return _numbers.GetOrAdd(id, number);
            }
        }

        return null;
    }

    /// <summary>The number of the file at <paramref name="path"/>; null where the graph holds none.</summary>
    internal int? FileNumberOf(string path) => _tables.Find(GraphLookupTables.Paths, GraphTablesForm.Key(path)) is { } number ? GraphTablesForm.Number(number.Span) : null;

    /// <summary>The path of the file of <paramref name="number"/>.</summary>
    internal string PathAt(int number)
        => _paths.GetOrAdd(number, at => Encoding.UTF8.GetString((_tables.Find(GraphLookupTables.Path, GraphTablesForm.Key(at)) ?? throw new InvalidDataException("the graph's lookups name a file they do not hold")).Span));

    /// <summary>The entry of the node <paramref name="id"/>; null where the graph holds none.</summary>
    internal GraphLookupsNode? NodeOf(string id) => NumberOf(id) is { } number ? NodeAtNumber(number) : null;

    /// <summary>What the node of <paramref name="number"/> is found by; null where it has no name.</summary>
    internal GraphLookupsName? NameOf(int number)
        => Contained(number, _names, NodeAtNumber(number).Container is null ? _ => null : at => NodeAtNumber(at).Container, at => _tables.Find(GraphLookupTables.Names, GraphTablesForm.Key(at)), (at, value, container) =>
        {
            var node = NodeAtNumber(at);
            return GraphLookupsName.Read(value, node.Id, node.Kind, container?.Named.Qualified, PathAt);
        });

    /// <summary>
    /// The entry of <paramref name="number"/>, which is written against its container's, and that one against its own: each read from the first on
    /// the way that is known, or that none contains, down, a step each. Null where it holds none.
    /// </summary>
    private static T? Contained<T>(int number, ConcurrentDictionary<int, T> known, Func<int, int?> containerOf, Func<int, ReadOnlyMemory<byte>?> find, Func<int, ReadOnlyMemory<byte>, T?, T> read)
        where T : class
    {
        if (known.TryGetValue(number, out var held))
        {
            return held;
        }

        var left = new Stack<(int Number, ReadOnlyMemory<byte> Value)>();
        T? container = null;

        for (int? at = number; at is { } one && !known.TryGetValue(one, out container); at = containerOf(one))
        {
            Work.Step();

            if (find(one) is not { } value)
            {
                break;
            }

            left.Push((one, value));
        }

        while (left.TryPop(out var next))
        {
            var (under, within) = (next, container);
            container = known.GetOrAdd(under.Number, _ => read(under.Number, under.Value, within));
        }

        return container;
    }

    /// <summary>The nodes the file at <paramref name="path"/> holds a part of, by id.</summary>
    internal IEnumerable<string> HeldIn(string path) => DeclaredBy(path).Holding.Select(number => NodeAtNumber(number).Id);

    /// <summary>The declarations of the node <paramref name="id"/> in the file at <paramref name="path"/> as its extract holds them, in the file's order.</summary>
    internal IReadOnlyList<ExtractNode> PartsIn(string id, string path) => DeclaredBy(path).Of(id);

    /// <summary>The names the references of the file at <paramref name="path"/> name.</summary>
    internal IEnumerable<string> NamesIn(string path) => ReferencesIn(path).Select(named => named.Name);

    /// <summary>The names the code of the file at <paramref name="path"/> no build compiles writes.</summary>
    internal IReadOnlyList<string> LeftOutIn(string path) => _tables.Find(GraphLookupTables.LeftOut, GraphTablesForm.Key(path)) is { } value ? GraphBytes.Listed(value, reader => reader.ReadString()) : [];

    /// <summary>What the file at <paramref name="path"/> names that is declared outside the repository.</summary>
    internal IReadOnlyList<GraphOutside> OutsideIn(string path)
        => _tables.Find(GraphLookupTables.Outside, GraphTablesForm.Key(path)) is { } value
            ? GraphBytes.Listed(value, reader => new GraphOutside(reader.ReadString(), GraphBytes.Optional(reader, one => one.ReadString()), FromOf(reader), reader.Read7BitEncodedInt(), reader.ReadString()))
            : [];

    /// <summary>What the file at <paramref name="path"/> says no compiler could bind of the code of declarations only generated code declares.</summary>
    internal IReadOnlyList<ExtractDynamic> MarksIn(string path) => _tables.Find(GraphLookupTables.Marks, GraphTablesForm.Key(path)) is { } value ? GraphBytes.Listed(value, MarkOf) : [];

    /// <summary>The numbers of the nodes the edges of an owner reach.</summary>
    internal IEnumerable<int> ReachedBy(bool ofFile, int owner) => EdgesOf((ofFile, owner)).Select(edge => edge.To).Distinct();

    /// <summary>An owner of edges as what reaches a node names it: its number, and whether it is a file's.</summary>
    internal static int OwnerNumber(bool ofFile, int number) => (number << 1) | (ofFile ? 1 : 0);

    /// <summary>Writes <paramref name="mark"/>, as <see cref="MarkOf"/> reads it.</summary>
    internal static void MarkWritten(BinaryWriter value, ExtractDynamic mark)
    {
        value.Write7BitEncodedInt(mark.Line);
        value.Write(mark.Why);
        value.Write(mark.Kind);
        value.Write(mark.Unread);
        GraphBytes.Optional(value, mark.Node?.Whole(), static (one, node) => one.Write(node));
    }

    /// <summary>Writes <paramref name="lack"/>, as <see cref="LackOf"/> reads it.</summary>
    internal static void LackWritten(BinaryWriter value, ExtractLack lack)
    {
        value.Write(lack.Language);
        value.Write(lack.Why);
        value.Write(lack.OfASide);
        GraphBytes.Optional(value, lack.Project, static (one, project) => one.Write(project));
    }

    private static ExtractLack LackOf(BinaryReader reader)
        => new(reader.ReadString(), reader.ReadString()) { OfASide = reader.ReadBoolean(), Project = GraphBytes.Optional(reader, one => one.ReadString()) };

    private static ExtractDynamic MarkOf(BinaryReader reader)
        => new(reader.Read7BitEncodedInt(), reader.ReadString(), reader.ReadString()) { Unread = reader.ReadBoolean(), Node = GraphBytes.Optional(reader, one => one.ReadString()) is { } node ? QualifiedName.Of(node) : null };

    /// <summary>
    /// What <paramref name="ask"/> answers of the files; where a block of one does not read, what the view's own lookups answer
    /// (<paramref name="instead"/>), and of every question after.
    /// </summary>
    private T Asked<T>(Func<T> ask, Func<IGraphLookups, T> instead)
    {
        if (Volatile.Read(ref _instead) is { } already)
        {
            return instead(already);
        }

        string why;

        try
        {
            return ask();
        }
        catch (InvalidDataException ex)
        {
            why = ex.Message;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            why = ex.Message;
        }

        lock (_ending)
        {
            if (_instead is null)
            {
                _unread(why);
                Volatile.Write(ref _instead, _held());
            }
        }

        return instead(_instead);
    }

    /// <summary>Every node, each kept as it is read: what asks of all of them asks of each after with no search.</summary>
    internal IEnumerable<GraphLookupsNode> EveryNode()
    {
        foreach (var entry in _tables.Each(GraphLookupTables.Nodes))
        {
            var number = GraphTablesForm.Number(entry.Key);
            var node = NodeAtNumber(number);
            _numbers.TryAdd(node.Id, number);
            yield return node;
        }
    }

    private GraphLookupsNode NodeAtNumber(int number)
    {
        // Asked of every edge and part an answer goes through, and nearly always known: what reads one not known is made only for that one.
        return _nodes.TryGetValue(number, out var known) ? known : Read(number);

        GraphLookupsNode Read(int one)
            => Contained(one, _nodes, at => GraphLookupsNode.ContainerOf(Find(at)!.Value), Find, (_, value, container) => GraphLookupsNode.Read(value, container?.Id))!;

        ReadOnlyMemory<byte>? Find(int at) => _tables.Find(GraphLookupTables.Nodes, GraphTablesForm.Key(at)) ?? throw new InvalidDataException("the graph's lookups name a node they do not hold");
    }

    private CodeGraphSymbolEntry EntryOf(GraphLookupsNode node) => new(node.Id, HandleOf(node.Id), node.Kind, [.. node.Paths.Select(PathAt)]) { Names = node.Names, Set = node.Set };

    /// <summary>
    /// The handle of the node <paramref name="id"/>, as <see cref="CodeGraphIds.Handles"/> gives it among every node's: as much of its
    /// hash as no other's begins with. Told by the hashes that begin as it does alone, so a node come or gone writes no other's.
    /// </summary>
    private string HandleOf(string id) => _handles.GetOrAdd(NumberOf(id)!.Value, _ =>
    {
        var hash = FileContentHash.OfText(id);
        var length = CodeGraphIds.HandleLength;

        foreach (var other in HashedAs(hash[..length]).Where(other => other != id).Select(FileContentHash.OfText))
        {
            length = Math.Max(length, Math.Min(hash.Length, hash.AsSpan().CommonPrefixLength(other) + 1));
        }

        return hash[..length];
    });

    /// <summary>The ids whose hash begins with <paramref name="beginning"/>.</summary>
    private IEnumerable<string> HashedAs(string beginning)
        => _tables.Beginning(GraphLookupTables.Handles, Convert.FromHexString(beginning.AsSpan(0, Math.Min(beginning.Length / 2, GraphLookupsNode.HashBytes) * 2)))
            .SelectMany(entry => GraphNumbers.Of([entry.Value]))
            .Select(number => NodeAtNumber(number).Id)
            .Where(id => FileContentHash.OfText(id).StartsWith(beginning, StringComparison.Ordinal));

    private IReadOnlyList<int> NumbersOf(string table, string text) => _tables.Numbers(table, GraphTablesForm.NameKey(text));

    /// <summary>The nodes <paramref name="table"/> holds under each name <paramref name="asked"/> says yes to; a name it holds by its digest is one of those <paramref name="namesOf"/> gives of a node it holds there.</summary>
    private IEnumerable<int> NumbersWhere(string table, Func<string, bool> asked, Func<GraphLookupsName, IEnumerable<string>> namesOf)
    {
        foreach (var entry in _tables.Each(table))
        {
            var numbers = GraphNumbers.Of([entry.Value]);
            var name = GraphTablesForm.NameOf(entry.Key) ?? namesOf(NameOf(numbers[0])!).First(one => GraphTablesForm.NameKey(one).AsSpan().SequenceEqual(entry.Key));

            foreach (var number in asked(name) ? numbers : [])
            {
                yield return number;
            }
        }
    }

    private IEnumerable<GraphLookupsNode> NodesOf(string kind) => NumbersOf(GraphLookupTables.Kinds, kind).Select(NodeAtNumber);

    private List<string> IdsBy(string table, string name) => InOrder(NumbersOf(table, name).Select(number => NodeAtNumber(number).Id));

    private List<string> FilesBy(string table, string name) => InOrder(NumbersOf(table, name).Select(PathAt));

    private List<string> PathsIn(string table) => InOrder(_tables.Each(table).Select(entry => Encoding.UTF8.GetString(entry.Key)));

    /// <summary>What each node of <paramref name="numbers"/> is found by, each once; none of a node that has no name.</summary>
    private List<GraphNamed> NamedAt(IEnumerable<int> numbers) => InOrder(numbers.Distinct().Select(NameOf).OfType<GraphLookupsName>().Select(name => name.Named));

    /// <summary>Ids, or paths, in their one order, which their numbers' is not once one has come.</summary>
    private static List<string> InOrder(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];

    private static List<GraphNamed> InOrder(IEnumerable<GraphNamed> named) => [.. named.OrderBy(one => one.Id, StringComparer.Ordinal)];

    private FileDeclared DeclaredBy(string path) => _declared.GetOrAdd(path, at =>
    {
        if (_tables.Find(GraphLookupTables.Holding, GraphTablesForm.Key(at)) is not { } holding)
        {
            return FileDeclared.None;
        }

        using var reader = GraphBytes.Reading(holding);

        return new FileDeclared(
            [.. GraphBytes.Listed(reader, one => one.Read7BitEncodedInt())],
            reader.ReadBoolean(),
            GraphBytes.Listed(reader, FromOf),
            GraphBytes.Listed(reader, FromOf),
            () => _tables.Find(GraphLookupTables.Declarations, GraphTablesForm.Key(at)) is { } declarations ? JsonSerializer.Deserialize<FileExtract>(declarations.Span, JsonStateFile.LineOptions)!.Nodes : []);
    });

    /// <summary>The declarations of the node <paramref name="id"/> in the file at <paramref name="path"/>, each as the link says it is (<see cref="Linked"/>).</summary>
    private List<NodeAt> DeclaredAt(string id, string path) => [.. DeclaredBy(path).Of(id).Select(node => new NodeAt(path, Linked(node)))];

    /// <summary>
    /// A node as the link says it is: a use of a macro a test where its macro writes one, and else listed by nothing; such a
    /// macro what its uses are made of, listed by nothing itself (<see cref="CodeGraphLinker.TestsByMacro"/>).
    /// </summary>
    private ExtractNode Linked(ExtractNode node)
        => node.TestByMacro ? (IsTestedByMacro(node.Id.Whole()) ? node with { Test = true } : node with { Listed = null })
            : CodeGraphLinker.IsTestMacro(node) && IsUsedMacro(node.Id.Whole()) ? node with { Listed = null }
            : node;

    /// <summary>Every declaration of the node <paramref name="id"/> as its files' extracts hold them.</summary>
    private IEnumerable<ExtractNode> Parts(string id) => NodeOf(id) is { Held: true } node ? node.Paths.SelectMany(path => DeclaredBy(PathAt(path)).Of(id)) : [];

    /// <summary>Whether the declaration <paramref name="id"/> is a test by its type, by the linker's one rule of it (<see cref="CodeGraphLinker.TestsByType"/>), asked up from it alone.</summary>
    private bool IsTestedByType(string id) => IsTestedType(id) || Parts(id).Any(node => CodeGraphLinker.MemberTestedByType(node, IsTestedType));

    private bool IsTestedType(string id) => _testedTypes.GetOrAdd(id, type => Parts(type).ToList() is var parts && parts.Any(part => part.TestByType) && CodeGraphLinker.TestedByType(parts, Reaches(
        type,
        at => EdgesOut(at).Where(edge => CodeGraphLinker.IsBuilt(edge.Kind)).Select(edge => edge.To),
        at => Parts(at).Any(CodeGraphLinker.IsTestBase))));

    /// <summary>Whether the declaration <paramref name="id"/> is a test by the macro it is written by, by the linker's one rule of it (<see cref="CodeGraphLinker.TestsByMacro"/>).</summary>
    private bool IsTestedByMacro(string id) => Parts(id).Any(node => node.TestByMacro) && EdgesOut(id).Any(edge => CodeGraphLinker.TestByMacroCall(marked: true, edge, WritesTest));

    private bool IsInMacroWalk(string id) => CodeGraphLinker.InMacroWalk(id, at => Parts(at).Any(CodeGraphLinker.IsMacro));

    /// <summary>Whether the text of the macro <paramref name="id"/>, or of one it calls, any number down, writes a framework's test.</summary>
    private bool WritesTest(string id) => _writesTest.GetOrAdd(id, macro => IsInMacroWalk(macro) && Reaches(
        macro,
        at => EdgesOut(at).Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.To).Where(IsInMacroWalk),
        at => Parts(at).Any(CodeGraphLinker.IsTestMacro)));

    /// <summary>Whether the uses of the macro <paramref name="id"/>, or of one whose text calls it, any number up, are tests.</summary>
    private bool IsUsedMacro(string id) => Reaches(
        id,
        at => EdgesIn(at).Where(edge => edge.Kind == CodeEdgeKinds.Calls && IsInMacroWalk(edge.From) && WritesTest(edge.From)).Select(edge => edge.From),
        at => EdgesIn(at).Any(edge => CodeGraphLinker.TestByMacroCall(Parts(edge.From).Any(node => node.TestByMacro), edge, WritesTest)));

    /// <summary>Whether <paramref name="found"/> says yes of <paramref name="from"/> or of any node <paramref name="next"/> leads to, each asked once.</summary>
    private static bool Reaches(string from, Func<string, IEnumerable<string>> next, Func<string, bool> found)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { from };
        var left = new Stack<string>([from]);

        while (left.TryPop(out var at))
        {
            Work.Step();

            if (found(at))
            {
                return true;
            }

            foreach (var one in next(at).Where(seen.Add))
            {
                left.Push(one);
            }
        }

        return false;
    }

    private List<EdgeRecord> EdgesOf((bool OfFile, int Owner) owner)
        => _tables.Find(owner.OfFile ? GraphLookupTables.EdgesOfFile : GraphLookupTables.EdgesOfNode, GraphTablesForm.Key(owner.Owner)) is { } value
            ? GraphBytes.Listed(value, reader => new EdgeRecord(reader.Read7BitEncodedInt(), reader.Read7BitEncodedInt(), reader.ReadByte(), reader.ReadByte(), reader.Read7BitEncodedInt()))
            : [];

    private List<CodeEdge> EdgesOut(string id)
    {
        if (NumberOf(id) is not { } number)
        {
            return [];
        }

        // Whose they are, by the one rule of it (LinkOwner.Of): its one file's, else its own.
        var owner = NodeAtNumber(number).Paths is [var file] ? (OfFile: true, Owner: file) : (OfFile: false, Owner: number);
        return [.. _leaving.GetOrAdd(owner, of => EdgesOf(of).ToLookup(edge => edge.From))[number].Select(EdgeOf)];
    }

    private List<CodeEdge> EdgesIn(string id)
        => NumberOf(id) is not { } number ? []
            : [.. _tables.Numbers(GraphLookupTables.Reaching, GraphTablesForm.Key(number))
                .SelectMany(owner => _reaching.GetOrAdd(((owner & 1) != 0, owner >> 1), of => EdgesOf(of).ToLookup(edge => edge.To))[number])
                .Select(EdgeOf)
                .Order(KeptOutput.EdgeOrder)];

    private CodeEdge EdgeOf(EdgeRecord edge) => new(NodeAtNumber(edge.From).Id, NodeAtNumber(edge.To).Id, CodeEdgeKinds.All[edge.Kind], edge.Line, CodeConfidences.All[edge.Confidence]);

    /// <summary>The references the file at <paramref name="path"/> makes, by the name each names.</summary>
    private List<(string Name, List<(string From, int Line)> Made)> ReferencesIn(string path)
        => _tables.Find(GraphLookupTables.Named, GraphTablesForm.Key(path)) is { } value
            ? GraphBytes.Listed(value, reader => (reader.ReadString(), GraphBytes.Listed(reader, one => (FromOf(one), one.Read7BitEncodedInt()))))
            : [];

    /// <summary>A node written by its number, or by its id where the graph holds none of it.</summary>
    private string FromOf(BinaryReader reader) => reader.Read7BitEncodedInt() is > 0 and var number ? NodeAtNumber(number - 1).Id : reader.ReadString();

    /// <summary>One edge as its owner's entry holds it: its ends by number, its kind and its sureness by their places.</summary>
    private readonly record struct EdgeRecord(int From, int To, byte Kind, byte Confidence, int Line);

    /// <summary>What one file declares: the nodes it holds a part of, whether it holds a test and which of its declarations may be one, and its declarations, read where first asked.</summary>
    private sealed class FileDeclared(HashSet<int> holding, bool holdsTest, List<string> byType, List<string> byMacro, Func<IReadOnlyList<ExtractNode>> nodes)
    {
        public static FileDeclared None { get; } = new([], holdsTest: false, [], [], () => []);

        private readonly Lazy<ILookup<string, ExtractNode>> _byId = new(() => nodes().ToLookup(node => node.Id.Whole(), StringComparer.Ordinal), LazyThreadSafetyMode.PublicationOnly);

        public HashSet<int> Holding => holding;

        public bool HoldsTest => holdsTest;

        public IReadOnlyList<string> ByType => byType;

        public IReadOnlyList<string> ByMacro => byMacro;

        /// <summary>Each declaration of the node <paramref name="id"/> in the file, in the file's order.</summary>
        public IReadOnlyList<ExtractNode> Of(string id) => [.. _byId.Value[id]];
    }
}

/// <summary>One node's entry in a graph's lookups: what the graph says of it that no one file does.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Held">Whether an answer names it: a declaration or a file, no set of either and nothing only generated code declares.</param>
/// <param name="Paths">Its files, by number.</param>
internal sealed record GraphLookupsNode(string Id, string Kind, bool Held, IReadOnlyList<int> Paths)
{
    /// <summary>How much of an id's hash its handle is looked up by.</summary>
    public const int HashBytes = 8;

    /// <summary>
    /// The node of its file whose id this one's is written against, by number: the one that contains it, where each is declared in that
    /// file alone, so the two are written together. Null where its id is written whole. So a file nested any depth is
    /// kept in bytes that grow with its depth, never with the square of it.
    /// </summary>
    public int? Container { get; init; }

    /// <summary>Which declaration speaks for it; null where it is a file, a set or what only generated code declares.</summary>
    public GraphSpeaking? Speaking { get; init; }

    /// <summary>How many lines it has, where it is a file.</summary>
    public int Lines { get; init; }

    /// <summary>How many references made from it named nothing the repository declares.</summary>
    public int External { get; init; }

    /// <summary>What the link signs of it.</summary>
    public IReadOnlyList<string> Signs { get; init; } = [];

    /// <summary>The names a project gives it, where it is a file.</summary>
    public CodeFileNames? Names { get; init; }

    /// <summary>The files it is, where it is a set of them.</summary>
    public CodeFileSet? Set { get; init; }

    /// <summary>The container an entry's id is written against (<see cref="Container"/>), read alone.</summary>
    public static int? ContainerOf(ReadOnlyMemory<byte> value)
    {
        using var reader = GraphBytes.Reading(value);
        return reader.Read7BitEncodedInt() is > 0 and var within ? within - 1 : null;
    }

    /// <summary>What the handle of the node <paramref name="id"/> is looked up by.</summary>
    public static byte[] HashOf(string id) => Convert.FromHexString(FileContentHash.OfText(id).AsSpan(0, 2 * HashBytes));

    /// <summary>The entry's bytes, its id written against <paramref name="container"/>'s, which is null where it has none (<see cref="Container"/>).</summary>
    public byte[] Written(string? container) => GraphBytes.Written(writer =>
    {
        writer.Write7BitEncodedInt(Container is { } within ? within + 1 : 0);
        GraphBytes.Against(writer, Id, container);
        writer.Write(Kind);
        writer.Write(Held);
        GraphBytes.List(writer, Paths, static (value, path) => value.Write7BitEncodedInt(path));
        writer.Write(Speaking is not null);

        if (Speaking is { } speaking)
        {
            writer.Write7BitEncodedInt(speaking.File);
            writer.Write(speaking.Bodiless);
            writer.Write7BitEncodedInt(speaking.Start);
            writer.Write7BitEncodedInt(speaking.At);
        }

        writer.Write7BitEncodedInt(Lines);
        writer.Write7BitEncodedInt(External);
        GraphBytes.List(writer, Signs, static (value, sign) => value.Write(sign));
        GraphBytes.Optional(writer, Names, static (value, names) => value.Write(JsonSerializer.Serialize(names, JsonStateFile.LineOptions)));
        GraphBytes.Optional(writer, Set, static (value, set) => value.Write(JsonSerializer.Serialize(set, JsonStateFile.LineOptions)));
    });

    /// <summary>What <see cref="Written"/> wrote.</summary>
    public static GraphLookupsNode Read(ReadOnlyMemory<byte> value, string? container)
    {
        using var reader = GraphBytes.Reading(value);
        var within = reader.Read7BitEncodedInt();

        return new(GraphBytes.Against(reader, container), reader.ReadString(), reader.ReadBoolean(), GraphBytes.Listed(reader, one => one.Read7BitEncodedInt()))
        {
            Container = within > 0 ? within - 1 : null,
            Speaking = reader.ReadBoolean() ? new(reader.Read7BitEncodedInt(), reader.ReadBoolean(), reader.Read7BitEncodedInt(), reader.Read7BitEncodedInt()) : null,
            Lines = reader.Read7BitEncodedInt(),
            External = reader.Read7BitEncodedInt(),
            Signs = GraphBytes.Listed(reader, one => one.ReadString()),
            Names = GraphBytes.Optional(reader, one => JsonSerializer.Deserialize<CodeFileNames>(one.ReadString(), JsonStateFile.LineOptions)!),
            Set = GraphBytes.Optional(reader, one => JsonSerializer.Deserialize<CodeFileSet>(one.ReadString(), JsonStateFile.LineOptions)!),
        };
    }
}

/// <summary>What a node is found by, as a graph's lookups keep it: every name it is looked up by is made of this.</summary>
/// <param name="Named">Its names, its summary and the file of the declaration that is named.</param>
/// <param name="IsKey">Whether it is a configuration's key, whose loose form is asked for too.</param>
/// <param name="Selectors">The element selectors it is named by too.</param>
internal sealed record GraphLookupsName(GraphNamed Named, bool IsKey, IReadOnlyList<string> Selectors)
{
    /// <summary>The entry's bytes, its file by its number, <paramref name="file"/>, and its qualified name written against <paramref name="container"/>, that of the node its id is written against; null where there is none.</summary>
    public byte[] Written(int file, string? container) => GraphBytes.Written(writer =>
    {
        writer.Write(Named.Name);
        GraphBytes.Against(writer, Named.Qualified, container);
        writer.Write7BitEncodedInt(file);
        GraphBytes.Optional(writer, Named.Summary, static (value, summary) => value.Write(summary));
        writer.Write(IsKey);
        GraphBytes.List(writer, Selectors, static (value, selector) => value.Write(selector));
    });

    /// <summary>What <see cref="Written"/> wrote of the node <paramref name="id"/>, its file's path given by <paramref name="pathAt"/>.</summary>
    public static GraphLookupsName Read(ReadOnlyMemory<byte> value, string id, string kind, string? container, Func<int, string> pathAt)
    {
        using var reader = GraphBytes.Reading(value);

        return new(
            new(id, kind, reader.ReadString(), GraphBytes.Against(reader, container), pathAt(reader.Read7BitEncodedInt()), GraphBytes.Optional(reader, one => one.ReadString())),
            reader.ReadBoolean(),
            GraphBytes.Listed(reader, one => one.ReadString()));
    }
}

/// <summary>The names of the tables a graph's lookups are kept in (<see cref="GraphLookupsFile"/>).</summary>
internal static class GraphLookupTables
{
    /// <summary>The nodes whose id's hash begins so: what a node is found by its id by, and a handle told by.</summary>
    public const string Handles = "handles";

    /// <summary>Each node by its number: what no one file says of it.</summary>
    public const string Nodes = "nodes";

    /// <summary>The nodes of a kind.</summary>
    public const string Kinds = "kinds";

    /// <summary>What each node is found by, by its number.</summary>
    public const string Names = "names";

    /// <summary>Each file's number, by its path.</summary>
    public const string Paths = "paths";

    /// <summary>Each file's path, by its number.</summary>
    public const string Path = "path";

    /// <summary>The nodes of a qualified name.</summary>
    public const string Qualified = "qualified";

    /// <summary>The nodes of a simple name.</summary>
    public const string Simple = "simple";

    /// <summary>The keys of a loose name.</summary>
    public const string Loose = "loose";

    /// <summary>The nodes whose name, summary or path hold a word.</summary>
    public const string Words = "words";

    /// <summary>How many qualified names hold a word.</summary>
    public const string Weights = "weights";

    /// <summary>A file's declarations.</summary>
    public const string Declarations = "declarations";

    /// <summary>The nodes a file holds a part of, whether it holds a test, and which of its declarations may be one.</summary>
    public const string Holding = "holding";

    /// <summary>A file's literals.</summary>
    public const string Literals = "literals";

    /// <summary>What a file's extract says of how much of it is bound.</summary>
    public const string Said = "said";

    /// <summary>The references a file makes, by the name.</summary>
    public const string Named = "named";

    /// <summary>The files that make a reference of a name.</summary>
    public const string Naming = "naming";

    /// <summary>The names the code of a file no build compiles writes.</summary>
    public const string LeftOut = "leftOut";

    /// <summary>The files whose code no build compiles writes a name.</summary>
    public const string LeavingOut = "leavingOut";

    /// <summary>The edges a file gives.</summary>
    public const string EdgesOfFile = "edgesOfFile";

    /// <summary>The edges a node no one file declares gives.</summary>
    public const string EdgesOfNode = "edgesOfNode";

    /// <summary>The owners that give an edge to a node.</summary>
    public const string Reaching = "reaching";

    /// <summary>What a file names that is declared outside the repository.</summary>
    public const string Outside = "outside";

    /// <summary>The files that name a declaration outside the repository.</summary>
    public const string OutsideNaming = "outsideNaming";

    /// <summary>The files that name one, by the last place of a name it is asked by, that name and its own.</summary>
    public const string OutsideAsked = "outsideAsked";

    /// <summary>What a file says no compiler could bind of the code of declarations only generated code declares.</summary>
    public const string Marks = "marks";

    /// <summary>The files that say so of a declaration.</summary>
    public const string Marking = "marking";

    /// <summary>The files whose content is untold.</summary>
    public const string Untold = "untold";

    /// <summary>What a file's extract holds that a question of the whole tree looks for (<see cref="GraphFileAnswers"/>); no entry of one that holds none.</summary>
    public const string Answers = "answers";

    /// <summary>What a file's code leaves unsaid of what it names (<see cref="GraphFileUnsaid"/>); no entry of one that leaves nothing.</summary>
    public const string Unsaid = "unsaid";

    /// <summary>The files that say of a node they do not declare what is asked of one (<see cref="GraphFileUnsaid.Foreign"/>), by that node.</summary>
    public const string Saying = "saying";

    /// <summary>The files that hold a part of a key of the linker's, by its hash (<see cref="ILinkKept.Holding"/>).</summary>
    public const string Holds = "holds";

    /// <summary>The files that read one (<see cref="ILinkKept.Reading"/>).</summary>
    public const string Reads = "reads";

    /// <summary>The files whose part of the files' join reads one (<see cref="ILinkKept.Joining"/>).</summary>
    public const string Joins = "joins";

    /// <summary>The parts of reads that read one (<see cref="ILinkKept.ReadThrough"/>).</summary>
    public const string Through = "through";

    /// <summary>How often what the link was given more than once was (<see cref="ILinkKept.Given"/>).</summary>
    public const string Given = "given";

    /// <summary>Whether <paramref name="table"/> is of what a change of the tree is linked from, which no answer reads.</summary>
    public static bool IsKept(string table) => table is Holds or Reads or Joins or Through or Given;

    /// <summary>Every table, in the order they are written in.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Handles, Nodes, Kinds, Names, Paths, Path, Qualified, Simple, Loose, Words, Weights, Declarations, Holding, Literals, Said,
        Named, Naming, LeftOut, LeavingOut, EdgesOfFile, EdgesOfNode, Reaching, Outside, OutsideNaming, OutsideAsked, Marks, Marking, Untold, Answers, Unsaid, Saying,
        Holds, Reads, Joins, Through, Given,
    ];

    /// <summary>How the entries of <paramref name="table"/> in the files that lie one over another make the one that is read.</summary>
    public static GraphLayered LayeredAs(string table) => table switch
    {
        Handles or Kinds or Qualified or Simple or Loose or Words or Naming or LeavingOut or Reaching or OutsideNaming or OutsideAsked or Marking or Saying or Holds or Reads or Joins or Through => GraphLayered.Numbers,
        Weights => GraphLayered.Count,
        _ => GraphLayered.Newest,
    };
}
