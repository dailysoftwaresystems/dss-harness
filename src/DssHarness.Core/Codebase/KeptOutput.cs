using System.Collections.Immutable;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What gave a part of a link's output (<see cref="KeptOutput"/>): the pass that made it and what it made it of.
/// </summary>
/// <param name="Pass">
/// The pass that made the part: what a file's references found, taken (<see cref="References"/>); a pass made of each file
/// alone (<see cref="FilePasses"/>); one made for each node - a type's dispatches (<see cref="Dispatches"/>), a test's
/// <c>tests</c> edges (<see cref="Tests"/>), the documents a node's code reads joined to what it binds them to
/// (<see cref="Documents"/>); or one made for each qualified name, its parts' <c>partOf</c> edges (<see cref="Parts"/>).
/// </param>
/// <param name="Of">The path of the file the part was made of, or the id of the node or the qualified name it was made for.</param>
internal readonly record struct OutputOwner(string Pass, string Of)
{
    /// <summary>The pass that takes what one file's references found: its edges, its counts, its signs and its sets.</summary>
    public const string References = "references";

    /// <summary>The pass that makes each <c>contains</c> edge of a file's declarations.</summary>
    public const string Structure = "structure";

    /// <summary>The pass that makes a file's <c>imports</c> edges.</summary>
    public const string Imports = "imports";

    /// <summary>The pass that makes each edge a file's compiler says that no file before it in the paths' order says.</summary>
    public const string Said = "said";

    /// <summary>The pass that makes each <c>declares</c> edge of a file's prototypes.</summary>
    public const string Declares = "declares";

    /// <summary>
    /// The pass that makes what a file gives the files' join (<see cref="CodeFileJoin"/>): each <c>includes</c> and
    /// <c>imports</c> of what its items take in, each <c>reads</c> of its code, the sets of files those lead to, and what its
    /// node shows of the names its projects give it.
    /// </summary>
    public const string Joins = "joins";

    /// <summary>
    /// The pass that joins each string of a file to the keys of an assembly's metadata of its name that a project above the
    /// file declares: a <c>uses</c> edge from the code that holds it to the key, or to the set of them where several are.
    /// </summary>
    public const string Keys = "keys";

    /// <summary>The pass that makes each <c>dispatches</c> edge of one type, by the type's id: from each member of an interface it implements to the member that answers it.</summary>
    public const string Dispatches = "dispatches";

    /// <summary>The pass that makes each <c>tests</c> edge of one test, by its id: from it to each member it calls.</summary>
    public const string Tests = "tests";

    /// <summary>
    /// The pass that makes each <c>partOf</c> edge of the parts of one qualified name, by the name: from each part's id to the
    /// first of the ids of the parts that are one declaration with it.
    /// </summary>
    public const string Parts = "parts";

    /// <summary>
    /// The pass that joins the keys of each document the code of one node reads, by the node's id: to the member of the type a
    /// read binds the document to that each key comes to, or - of a read that binds none of it - a doubt at the code that reads.
    /// </summary>
    public const string Documents = "documents";

    /// <summary>The passes made of each file alone, each read under what it reads, in the order a link makes them.</summary>
    public static IReadOnlyList<string> FilePasses { get; } = [Structure, Imports, Said, Declares, Joins, Keys];

    /// <summary>Whether <paramref name="pass"/> is the files' join of a file, or the keys' join of a node made of it: what no finding of a reference reads, so a change of what they read makes them anew alone.</summary>
    public static bool IsOfJoins(string pass) => pass is Joins or Documents;

    /// <summary>What the references of the file at <paramref name="path"/> found, taken.</summary>
    public static OutputOwner ReferencesOf(string path) => new(References, path);
}

/// <summary>
/// What one owner gave a link's output (<see cref="OutputOwner"/>): each edge it made, as often as it made it; the node of
/// each reference it took that named nothing the repository declares, once for each; each sign it gave with its node;
/// each set of candidates it holds; and each node of a declaration only generated code declares an edge of it names.
/// </summary>
/// <param name="Edges">Each edge it made, as often as it made it.</param>
/// <param name="External">The node of each reference it took that named nothing the repository declares, once for each.</param>
/// <param name="Signs">Each sign it gave, with the node it is of, each once.</param>
/// <param name="Sets">Each set of candidates it holds, each once.</param>
internal sealed record OwnedOutput(
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyList<string> External,
    IReadOnlyList<(string Id, string Sign)> Signs,
    IReadOnlyList<CodeCandidateSet> Sets)
{
    /// <summary>A part being made: what an owner gives, put in as it is given.</summary>
    internal sealed class Builder
    {
        private readonly List<CodeEdge> _edges = [];
        private readonly List<string> _external = [];
        private readonly HashSet<(string Id, string Sign)> _signs = [];
        private readonly Dictionary<string, CodeCandidateSet> _sets = new(StringComparer.Ordinal);

        /// <summary>Each edge given so far, as often as it was given.</summary>
        public IReadOnlyList<CodeEdge> Edges => _edges;

        /// <summary>
        /// Gives <paramref name="edge"/> once more, and holds the node of each end of it that is a member only generated code
        /// declares (<see cref="CodeGraphGeneratedMember"/>): the one rule of when such a node is held - while an edge names it.
        /// </summary>
        public void Edge(CodeEdge edge)
        {
            _edges.Add(edge);

            foreach (var end in (ReadOnlySpan<string>)[edge.From, edge.To])
            {
                if (CodeGraphGeneratedMember.Is(end))
                {
                    _generated.Add(end);
                }
            }
        }

        /// <summary>Counts one more reference of the node <paramref name="id"/> that named nothing the repository declares.</summary>
        public void External(string id) => _external.Add(id);

        /// <summary>Gives <paramref name="sign"/> of the node <paramref name="id"/>, once however often it is given.</summary>
        public void Sign(string id, string sign) => _signs.Add((id, sign));

        /// <summary>Holds <paramref name="set"/>, once however often it is held: whether it was not held before.</summary>
        public bool Hold(CodeCandidateSet set) => _sets.TryAdd(set.Id, set);

        /// <summary>The set of candidates of id <paramref name="id"/> it holds; none where it holds none.</summary>
        public CodeCandidateSet? Set(string id) => _sets.GetValueOrDefault(id);

        /// <summary>Holds the set of files <paramref name="set"/>, once however often it is held.</summary>
        public void Hold(CodeFileSet set) => _files.TryAdd(set.Id, set);

        /// <summary>The part as given; none where it gives nothing.</summary>
        public OwnedOutput? ToOwned()
            => _edges.Count == 0 && _external.Count == 0 && _signs.Count == 0 && _sets.Count == 0 && _files.Count == 0
                ? null
                : new OwnedOutput([.. _edges], [.. _external], [.. _signs], [.. _sets.Values]) { Files = [.. _files.Values], Generated = [.. _generated] };

        private readonly Dictionary<string, CodeFileSet> _files = new(StringComparer.Ordinal);

        /// <summary>The nodes of declarations only generated code declares its edges name, each once (<see cref="Edge"/>).</summary>
        private readonly HashSet<string> _generated = new(StringComparer.Ordinal);
    }

    /// <summary>Each set of files it holds - one the files' join leads an edge to (<see cref="CodeFileJoin"/>) - each once.</summary>
    public IReadOnlyList<CodeFileSet> Files { get; init; } = [];

    /// <summary>The id of each node of a declaration only generated code declares one of its edges names (<see cref="CodeNodeKinds.Generated"/>), each once.</summary>
    public IReadOnlyList<string> Generated { get; init; } = [];
}

/// <summary>
/// What a link answers, kept by what gave it - each owner's part (<see cref="OwnedOutput"/>) - and summed over every owner
/// into the answer: each edge once, at its place in the one order of edges (<see cref="EdgeOrder"/>), as sure as the
/// surest that gave it; each node's count of references that named nothing and each node's signs, each once - the nodes,
/// and each node's signs, in ordinal order; and each set of candidates some owner holds, by id, with its edge to each member while one does. Persistent, as the
/// link's tables are (<see cref="KeptTable{TKey, TValue}"/>): a link made from another replaces the parts of the owners its
/// change reaches alone (<see cref="Builder.Replace"/>) - a step in the depth of each map for each value the part held and
/// holds - and shares every other with it; so what it answers is changed in steps of what changed, never made by a walk or
/// a sort of the whole, and two outputs made from one share all neither changed.
/// </summary>
internal sealed partial class KeptOutput
{
    /// <summary>
    /// The one order of a link's edges: by the id each leaves, then the id it reaches, its kind and its line - the ids and
    /// the kind ordinal. An edge's place in it is its own, whatever found it and whenever, so a link made again holds its
    /// edges in the order a whole link of the same tree does, whatever links came before.
    /// </summary>
    public static IComparer<CodeEdge> EdgeOrder { get; } = Comparer<CodeEdge>.Create(static (one, other) =>
        string.CompareOrdinal(one.From, other.From) is var from and not 0 ? from
            : string.CompareOrdinal(one.To, other.To) is var to and not 0 ? to
            : string.CompareOrdinal(one.Kind, other.Kind) is var kind and not 0 ? kind
            : one.Line.CompareTo(other.Line));

    /// <summary>
    /// <paramref name="edges"/> as the set in the one order of edges (<see cref="EdgeOrder"/>) they are, where they are one - as
    /// a link's output gives them; none where they are given otherwise. The one recognition of edges held so, which
    /// <see cref="Ordered"/> and every reader that asks edges by their place go through.
    /// </summary>
    /// <param name="edges">The edges.</param>
    public static ImmutableSortedSet<CodeEdge>? InOrder(IEnumerable<CodeEdge> edges)
        => edges is ImmutableSortedSet<CodeEdge> set && set.KeyComparer == EdgeOrder ? set : null;

    /// <summary>
    /// <paramref name="edges"/> as a set in the one order of edges: as they are where they are one already (<see cref="InOrder"/>),
    /// else made once, one edge at each place.
    /// </summary>
    /// <param name="edges">The edges.</param>
    public static ImmutableSortedSet<CodeEdge> Ordered(IEnumerable<CodeEdge> edges) => InOrder(edges) ?? Work.Each(edges).ToImmutableSortedSet(EdgeOrder);

    /// <summary>
    /// Whether edges of <paramref name="kind"/> are kept by the node each leaves and by the node each reaches too
    /// (<see cref="From"/>, <see cref="To"/>): the kinds the passes over edges read - a base's, which the dispatches walk up
    /// and the tests built on a type walk down, and a call, which the tests take and the macros that write one walk up.
    /// </summary>
    public static bool Indexed(string kind) => kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements or CodeEdgeKinds.MixesIn or CodeEdgeKinds.Calls;

    /// <summary>The output of no owner.</summary>
    public static readonly KeptOutput Empty = new(
        KeptTable<OutputOwner, OwnedOutput>.Whole(new Dictionary<OutputOwner, OwnedOutput>()),
        KeptTable<(string From, string To, string Kind, int Line), ImmutableArray<int>>.Whole(new Dictionary<(string From, string To, string Kind, int Line), ImmutableArray<int>>()),
        ImmutableSortedSet.Create(EdgeOrder),
        ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal),
        KeptCounts<(string Id, string Sign)>.Whole([]),
        ImmutableSortedDictionary.Create<string, IReadOnlyList<string>>(StringComparer.Ordinal),
        KeptCounts<string>.Whole([], StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, CodeCandidateSet>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, ImmutableSortedSet<CodeEdge>>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, ImmutableSortedSet<CodeEdge>>(StringComparer.Ordinal),
        KeptCounts<string>.Whole([], StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, CodeFileSet>(StringComparer.Ordinal))
    {
        Kinds = KeptCounts.None,
        Schemes = KeptCounts.None,
        GeneratedHeld = KeptCounts<string>.Whole([], StringComparer.Ordinal),
        Generated = ImmutableSortedSet.Create<string>(StringComparer.Ordinal),
    };

    /// <summary>
    /// The output of <paramref name="parts"/>, each owner's once, made at once: what each put in <see cref="Empty"/> by
    /// <see cref="Builder.Replace"/> gives, its sums made in plain tables - which every output made from it reads under its
    /// own changes - and its edges put in their order by one sort.
    /// </summary>
    /// <param name="parts">Each owner with its part.</param>
    /// <exception cref="ArgumentException">An owner is given twice.</exception>
    public static KeptOutput Whole(IEnumerable<(OutputOwner Owner, OwnedOutput Part)> parts)
    {
        var owned = new Dictionary<OutputOwner, OwnedOutput>();
        var given = new Dictionary<(string From, string To, string Kind, int Line), int[]>();
        var external = new Dictionary<string, int>(StringComparer.Ordinal);
        var signsGiven = new Dictionary<(string Id, string Sign), int>();
        var signs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var setsHeld = new Dictionary<string, int>(StringComparer.Ordinal);
        var sets = new Dictionary<string, CodeCandidateSet>(StringComparer.Ordinal);
        var filesHeld = new Dictionary<string, int>(StringComparer.Ordinal);
        var files = new Dictionary<string, CodeFileSet>(StringComparer.Ordinal);
        var generatedHeld = new Dictionary<string, int>(StringComparer.Ordinal);

        void Give(CodeEdge edge)
        {
            Work.Step();

            var place = (edge.From, edge.To, edge.Kind, edge.Line);

            if (!given.TryGetValue(place, out var counts))
            {
                given[place] = counts = new int[CodeConfidences.All.Count];
            }

            counts[CodeConfidences.Rank(edge.Confidence)]++;
        }

        foreach (var (owner, part) in parts)
        {
            owned.Add(owner, part);

            foreach (var edge in part.Edges)
            {
                Give(edge);
            }

            foreach (var id in Work.Each(part.External))
            {
                external[id] = external.GetValueOrDefault(id) + 1;
            }

            foreach (var (id, sign) in Work.Each(part.Signs))
            {
                if ((signsGiven[(id, sign)] = signsGiven.GetValueOrDefault((id, sign)) + 1) == 1)
                {
                    (signs.TryGetValue(id, out var of) ? of : signs[id] = []).Add(sign);
                }
            }

            foreach (var set in Work.Each(part.Sets))
            {
                if ((setsHeld[set.Id] = setsHeld.GetValueOrDefault(set.Id) + 1) == 1)
                {
                    sets[set.Id] = set;

                    foreach (var edge in MemberEdges(set))
                    {
                        Give(edge);
                    }
                }
            }

            foreach (var set in Work.Each(part.Files))
            {
                if ((filesHeld[set.Id] = filesHeld.GetValueOrDefault(set.Id) + 1) == 1)
                {
                    files[set.Id] = set;
                }
            }

            foreach (var id in Work.Each(part.Generated))
            {
                generatedHeld[id] = generatedHeld.GetValueOrDefault(id) + 1;
            }
        }

        var edges = ImmutableSortedSet.CreateRange(EdgeOrder, given.Select(pair => new CodeEdge(pair.Key.From, pair.Key.To, pair.Key.Kind, pair.Key.Line, Surest(pair.Value)!)));

        return new(
            KeptTable<OutputOwner, OwnedOutput>.Whole(owned),
            KeptTable<(string From, string To, string Kind, int Line), ImmutableArray<int>>.Whole(given.ToDictionary(pair => pair.Key, pair => ImmutableArray.Create(pair.Value))),
            edges,
            external.ToImmutableSortedDictionary(StringComparer.Ordinal),
            KeptCounts<(string Id, string Sign)>.Counted(signsGiven),
            signs.ToImmutableSortedDictionary(pair => pair.Key, IReadOnlyList<string> (pair) => ImmutableSortedSet.CreateRange(StringComparer.Ordinal, pair.Value), StringComparer.Ordinal),
            KeptCounts<string>.Counted(setsHeld, StringComparer.Ordinal),
            sets.ToImmutableSortedDictionary(StringComparer.Ordinal),
            ByNode(edges, edge => edge.From),
            ByNode(edges, edge => edge.To),
            KeptCounts<string>.Counted(filesHeld, StringComparer.Ordinal),
            files.ToImmutableSortedDictionary(StringComparer.Ordinal))
        {
            Kinds = KeptCounts.Of(edges.Select(edge => edge.Kind)),
            Schemes = KeptCounts.Of(sets.Keys.Concat(files.Keys).Concat(generatedHeld.Keys).Select(CodeGraphIds.Scheme)),
            GeneratedHeld = KeptCounts<string>.Counted(generatedHeld, StringComparer.Ordinal),
            Generated = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, generatedHeld.Keys),
        };
    }

    /// <summary>The edges of <paramref name="edges"/> of a kind kept by node (<see cref="Indexed"/>), by the node <paramref name="node"/> says, each node's in the one order of edges.</summary>
    private static ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>> ByNode(IEnumerable<CodeEdge> edges, Func<CodeEdge, string> node)
        => edges.Where(edge => Indexed(edge.Kind)).GroupBy(node, StringComparer.Ordinal)
            .ToImmutableSortedDictionary(group => group.Key, group => ImmutableSortedSet.CreateRange(EdgeOrder, group), StringComparer.Ordinal);

    /// <summary>The edge of the set of candidates <paramref name="set"/> to each member - of its kind, <c>exact</c>, at line 0, for a set is in no file - in its members' order.</summary>
    private static IEnumerable<CodeEdge> MemberEdges(CodeCandidateSet set)
        => set.Members.Select(member => new CodeEdge(set.Id, member, set.Kind, 0, CodeConfidences.Exact));

    /// <summary>The surest confidence <paramref name="given"/> counts an edge given at, by rank; none where it counts none.</summary>
    private static string? Surest(IReadOnlyList<int> given)
    {
        for (var rank = 0; rank < given.Count; rank++)
        {
            if (given[rank] > 0)
            {
                return CodeConfidences.All[rank];
            }
        }

        return null;
    }

    /// <summary>Each owner's part.</summary>
    private readonly KeptTable<OutputOwner, OwnedOutput> _owned;

    /// <summary>How often each edge was given at each confidence, by its place, the confidences by their rank (<see cref="CodeConfidences.All"/>).</summary>
    private readonly KeptTable<(string From, string To, string Kind, int Line), ImmutableArray<int>> _given;

    /// <summary>How many owners gave each sign of each node.</summary>
    private readonly KeptCounts<(string Id, string Sign)> _signsGiven;

    /// <summary>How many owners hold each set of candidates, by its id.</summary>
    private readonly KeptCounts<string> _setsHeld;

    /// <summary>How many owners hold each set of files, by its id.</summary>
    private readonly KeptCounts<string> _filesHeld;

    private KeptOutput(
        KeptTable<OutputOwner, OwnedOutput> owned,
        KeptTable<(string From, string To, string Kind, int Line), ImmutableArray<int>> given,
        ImmutableSortedSet<CodeEdge> edges,
        ImmutableSortedDictionary<string, int> external,
        KeptCounts<(string Id, string Sign)> signsGiven,
        ImmutableSortedDictionary<string, IReadOnlyList<string>> signs,
        KeptCounts<string> setsHeld,
        ImmutableSortedDictionary<string, CodeCandidateSet> sets,
        ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>> from,
        ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>> to,
        KeptCounts<string> filesHeld,
        ImmutableSortedDictionary<string, CodeFileSet> files)
    {
        _filesHeld = filesHeld;
        Files = files;
        _owned = owned;
        _given = given;
        Edges = edges;
        External = external;
        _signsGiven = signsGiven;
        Signs = signs;
        _setsHeld = setsHeld;
        Sets = sets;
        From = from;
        To = to;
    }

    /// <summary>Every edge, once, in the one order of edges (<see cref="EdgeOrder"/>), each as sure as the surest that gave it.</summary>
    public ImmutableSortedSet<CodeEdge> Edges { get; }

    /// <summary>The edge it holds at <paramref name="place"/> - its ends, its kind and its line - as sure as it holds it: a step in the depth of the set; none where it holds none.</summary>
    /// <param name="place">The edge's place.</param>
    public CodeEdge? EdgeAt((string From, string To, string Kind, int Line) place)
        => Edges.TryGetValue(new CodeEdge(place.From, place.To, place.Kind, place.Line, CodeConfidences.Exact), out var held) ? held : null;

    /// <summary>Every edge that leaves the node <paramref name="from"/>, in the one order of edges: a step in the depth of the set each, whatever else it holds.</summary>
    /// <param name="from">The node's id.</param>
    public IEnumerable<CodeEdge> EdgesFrom(string from)
    {
        var at = Edges.IndexOf(new CodeEdge(from, string.Empty, string.Empty, int.MinValue, CodeConfidences.Exact));

        for (at = at < 0 ? ~at : at; at < Edges.Count && Edges[at] is var edge && edge.From == from; at++)
        {
            Work.Step();
            yield return edge;
        }
    }

    /// <summary>For each node, in ordinal order, how many of the references taken of it named nothing the repository declares; a node of none is not here.</summary>
    public ImmutableSortedDictionary<string, int> External { get; }

    /// <summary>For each node, in ordinal order, the signs given of it, each once, in ordinal order; a node given none is not here.</summary>
    public ImmutableSortedDictionary<string, IReadOnlyList<string>> Signs { get; }

    /// <summary>Each set of candidates an owner holds, by its id, in ordinal order.</summary>
    public ImmutableSortedDictionary<string, CodeCandidateSet> Sets { get; }

    /// <summary>Each set of files an owner holds (<see cref="OwnedOutput.Files"/>), by its id, in ordinal order.</summary>
    public ImmutableSortedDictionary<string, CodeFileSet> Files { get; }

    /// <summary>How many of <see cref="Edges"/> are of each kind, by kind in ordinal order: changed as an edge comes or goes, never counted of every edge.</summary>
    public required ImmutableSortedDictionary<string, int> Kinds { get; init; }

    /// <summary>
    /// How many nodes the sets it holds are of each scheme (<see cref="CodeGraphIds.Scheme"/>) - the sets of files and of
    /// candidates - and the declarations only generated code declares (<see cref="Generated"/>), by scheme in ordinal order:
    /// changed as one comes or goes.
    /// </summary>
    public required ImmutableSortedDictionary<string, int> Schemes { get; init; }

    /// <summary>How many owners hold each node of a declaration only generated code declares (<see cref="OwnedOutput.Generated"/>), by its id.</summary>
    internal required KeptCounts<string> GeneratedHeld { private get; init; }

    /// <summary>The id of each node of a declaration only generated code declares an owner holds (<see cref="CodeNodeKinds.Generated"/>), in ordinal order.</summary>
    public required ImmutableSortedSet<string> Generated { get; init; }

    /// <summary>
    /// Every edge of a kind the passes over edges read (<see cref="Indexed"/>), as <see cref="Edges"/> holds it, by the node it
    /// leaves, in ordinal order, each node's in the one order of edges: what a pass over the edges of one node reads of them,
    /// a step in the depth of the map, whatever else the output holds. A node that leaves none is not here.
    /// </summary>
    public ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>> From { get; }

    /// <summary>The edges <see cref="From"/> holds, by the node each reaches instead.</summary>
    public ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>> To { get; }

    /// <summary>The part the owner <paramref name="owner"/> gave; none where it gave none.</summary>
    public OwnedOutput? Of(OutputOwner owner) => _owned.GetValueOrDefault(owner);

    /// <summary>A builder of the output made from this one by replacing owners' parts, which shares all it does not change.</summary>
    public Builder ToBuilder()
        => new(_owned.ToBuilder(), _given.ToBuilder(), Edges.ToBuilder(), External.ToBuilder(), _signsGiven.ToBuilder(), Signs.ToBuilder(), _setsHeld.ToBuilder(), Sets.ToBuilder(), From.ToBuilder(), To.ToBuilder())
        {
            FilesHeld = _filesHeld.ToBuilder(),
            Files = Files.ToBuilder(),
            Kinds = Kinds.ToBuilder(),
            Schemes = Schemes.ToBuilder(),
            GeneratedHeld = GeneratedHeld.ToBuilder(),
            Generated = Generated.ToBuilder(),
        };

    /// <summary>The changes of an output under way: each owner's part replaced in steps of what it held and holds.</summary>
    internal sealed class Builder
    {
        private readonly KeptTable<OutputOwner, OwnedOutput>.Builder _owned;
        private readonly KeptTable<(string From, string To, string Kind, int Line), ImmutableArray<int>>.Builder _given;
        private readonly ImmutableSortedSet<CodeEdge>.Builder _edges;
        private readonly ImmutableSortedDictionary<string, int>.Builder _external;
        private readonly KeptCounts<(string Id, string Sign)>.Builder _signsGiven;
        private readonly ImmutableSortedDictionary<string, IReadOnlyList<string>>.Builder _signs;
        private readonly KeptCounts<string>.Builder _setsHeld;
        private readonly ImmutableSortedDictionary<string, CodeCandidateSet>.Builder _sets;
        private readonly ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>>.Builder _from;
        private readonly ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>>.Builder _to;

        /// <summary>Each edge of a kind kept by the node it leaves put in or taken out, or made otherwise sure, since the builder was made or last told it (<see cref="TakeMoved"/>).</summary>
        private List<CodeEdge> _moved = [];

        /// <summary>What the changes touched since the builder was made (<see cref="Touched"/>).</summary>
        private readonly OutputTouched _touched = new();

        /// <summary>
        /// What the changes since the builder was made touched of the output: the place of each edge put in, taken out or made
        /// otherwise sure, each node whose count of references that named nothing or whose signs moved, each set of files or
        /// of candidates held or let go - every key whose value may differ from the output it was made from, and perhaps some
        /// whose value came back.
        /// </summary>
        public OutputTouched Touched => _touched;

        /// <summary>Takes, of each owner whose part is replaced, the one it gave before the first and the one it gives after the last; none where none is asked for.</summary>
        public Dictionary<OutputOwner, (OwnedOutput? Was, OwnedOutput? Now)>? Replaced { private get; set; }

        /// <summary>How many owners hold each set of files, being changed.</summary>
        public required KeptCounts<string>.Builder FilesHeld { private get; init; }

        /// <summary>The sets of files held, by id, being changed.</summary>
        public required ImmutableSortedDictionary<string, CodeFileSet>.Builder Files { private get; init; }

        /// <summary>How many edges of each kind the output holds, being changed (<see cref="KeptOutput.Kinds"/>).</summary>
        public required ImmutableSortedDictionary<string, int>.Builder Kinds { private get; init; }

        /// <summary>How many nodes the sets held are of each scheme, being changed (<see cref="KeptOutput.Schemes"/>).</summary>
        public required ImmutableSortedDictionary<string, int>.Builder Schemes { private get; init; }

        /// <summary>How many owners hold each node of a declaration only generated code declares, being changed.</summary>
        public required KeptCounts<string>.Builder GeneratedHeld { private get; init; }

        /// <summary>The nodes of declarations only generated code declares held, being changed (<see cref="KeptOutput.Generated"/>).</summary>
        public required ImmutableSortedSet<string>.Builder Generated { private get; init; }

        /// <summary>The set of files of id <paramref name="id"/> some owner holds, as the output stands now; none where none does.</summary>
        public CodeFileSet? FileSet(string id) => Files.GetValueOrDefault(id);

        internal Builder(
            KeptTable<OutputOwner, OwnedOutput>.Builder owned,
            KeptTable<(string From, string To, string Kind, int Line), ImmutableArray<int>>.Builder given,
            ImmutableSortedSet<CodeEdge>.Builder edges,
            ImmutableSortedDictionary<string, int>.Builder external,
            KeptCounts<(string Id, string Sign)>.Builder signsGiven,
            ImmutableSortedDictionary<string, IReadOnlyList<string>>.Builder signs,
            KeptCounts<string>.Builder setsHeld,
            ImmutableSortedDictionary<string, CodeCandidateSet>.Builder sets,
            ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>>.Builder from,
            ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>>.Builder to)
        {
            _owned = owned;
            _given = given;
            _edges = edges;
            _external = external;
            _signsGiven = signsGiven;
            _signs = signs;
            _setsHeld = setsHeld;
            _sets = sets;
            _from = from;
            _to = to;
        }

        /// <summary>The edges of a kind kept by the node each leaves (<see cref="Indexed"/>) that leave <paramref name="id"/>, as the output stands now, in the one order of edges.</summary>
        public IEnumerable<CodeEdge> From(string id) => _from.TryGetValue(id, out var leaving) ? leaving : [];

        /// <summary>The edges of a kind kept by node (<see cref="Indexed"/>) that reach <paramref name="id"/>, as the output stands now, in the one order of edges.</summary>
        public IEnumerable<CodeEdge> To(string id) => _to.TryGetValue(id, out var reaching) ? reaching : [];

        /// <summary>Each node that leaves an edge of a kind kept by the node it leaves, as the output stands now, in ordinal order.</summary>
        public IEnumerable<string> Leaving => _from.Keys;

        /// <summary>
        /// Each edge of a kind kept by the node it leaves (<see cref="Indexed"/>) the output put in, took out or made otherwise
        /// sure since the builder was made or last told them, as often as it did - once told, never told again: what a pass
        /// that read the edges leaving a node is made again by.
        /// </summary>
        public List<CodeEdge> TakeMoved()
        {
            var moved = _moved;
            _moved = [];
            return moved;
        }

        /// <summary>Every edge the output holds as it stands now, once, in the one order of edges.</summary>
        public IEnumerable<CodeEdge> Edges => _edges;

        /// <summary>The set of candidates of id <paramref name="id"/> some owner holds as the output stands now; none where none does.</summary>
        public CodeCandidateSet? Set(string id) => _sets.GetValueOrDefault(id);

        /// <summary>
        /// Puts <paramref name="now"/> as the part of <paramref name="owner"/> in place of the one it gave before, if any - what
        /// that one gave taken out of the sums and what this one gives put in - or takes the owner's part out, where
        /// <paramref name="now"/> is none.
        /// </summary>
        public void Replace(OutputOwner owner, OwnedOutput? now)
        {
            // What the part gives now is put in before what it gave is taken out: an edge it gives either way never leaves the
            // output, nor is told moved (TakeMoved).
            if (now is not null)
            {
                Give(now, 1);
            }

            if (_owned.TryGetValue(owner, out var was))
            {
                Give(was, -1);
                _owned.Remove(owner);
            }

            if (Replaced is { } replaced)
            {
                replaced[owner] = (replaced.TryGetValue(owner, out var told) ? told.Was : was, now);
            }

            if (now is not null)
            {
                _owned.Set(owner, now);
            }
        }

        /// <summary>The output as the changes left it.</summary>
        public KeptOutput ToImmutable()
            => new(_owned.ToImmutable(), _given.ToImmutable(), _edges.ToImmutable(), _external.ToImmutable(), _signsGiven.ToImmutable(), _signs.ToImmutable(), _setsHeld.ToImmutable(), _sets.ToImmutable(), _from.ToImmutable(), _to.ToImmutable(), FilesHeld.ToImmutable(), Files.ToImmutable())
            {
                Kinds = Kinds.ToImmutable(),
                Schemes = Schemes.ToImmutable(),
                GeneratedHeld = GeneratedHeld.ToImmutable(),
                Generated = Generated.ToImmutable(),
            };

        /// <summary>Puts what <paramref name="part"/> gives in the sums once more (<paramref name="by"/> 1), or takes it out once (-1).</summary>
        private void Give(OwnedOutput part, int by)
        {
            foreach (var edge in part.Edges)
            {
                Edge(edge, by);
            }

            foreach (var id in part.External)
            {
                KeptCounts.Add(_external, id, by);
                _touched.External.Add(id);
            }

            foreach (var (id, sign) in part.Signs)
            {
                Sign(id, sign, by);
            }

            foreach (var set in part.Sets)
            {
                Set(set, by);
            }

            foreach (var set in part.Files)
            {
                Work.Step();

                // Where the first holds it, or the last lets go.
                if (FilesHeld.Move(set.Id, by))
                {
                    if (by > 0)
                    {
                        Files[set.Id] = set;
                    }
                    else
                    {
                        Files.Remove(set.Id);
                    }

                    KeptCounts.Add(Schemes, CodeGraphIds.Scheme(set.Id), by);
                    _touched.Sets.Add(set.Id);
                }
            }

            foreach (var id in part.Generated)
            {
                Work.Step();

                // Where the first holds it, or the last lets go.
                if (GeneratedHeld.Move(id, by))
                {
                    if (by > 0)
                    {
                        Generated.Add(id);
                    }
                    else
                    {
                        Generated.Remove(id);
                    }

                    KeptCounts.Add(Schemes, CodeGraphIds.Scheme(id), by);
                    _touched.Sets.Add(id);
                }
            }
        }

        /// <summary>
        /// Gives <paramref name="edge"/> once more, or takes it out once: the edge the output holds at its place made as sure
        /// as the surest given there, put in where it is the first, taken out where it was the last.
        /// </summary>
        /// <exception cref="InvalidOperationException">It is taken out at a confidence it was given at fewer times (<see cref="KeptCounts.Moved"/>).</exception>
        private void Edge(CodeEdge edge, int by)
        {
            Work.Step();

            var place = (edge.From, edge.To, edge.Kind, edge.Line);
            var was = _given.TryGetValue(place, out var held) ? held : ImmutableArray.Create(new int[CodeConfidences.All.Count]);
            var rank = CodeConfidences.Rank(edge.Confidence);
            var now = was.SetItem(rank, KeptCounts.Moved(edge, was[rank], by));
            var (surest, before) = (Surest(now), Surest(was));

            if (surest is null)
            {
                _given.Remove(place);
            }
            else
            {
                _given.Set(place, now);
            }

            if (string.Equals(surest, before, StringComparison.Ordinal))
            {
                return;
            }

            _touched.Edges.Add(place);

            if (before is not null)
            {
                _edges.Remove(edge);
            }

            if (surest is not null)
            {
                _edges.Add(edge with { Confidence = surest });
            }

            // An edge come or gone - not one made otherwise sure - moves its kind's count.
            if (before is null || surest is null)
            {
                KeptCounts.Add(Kinds, edge.Kind, before is null ? 1 : -1);
            }

            if (Indexed(edge.Kind))
            {
                Index(_from, edge.From, edge, before is not null, surest);
                Index(_to, edge.To, edge, before is not null, surest);
                _moved.Add(edge);
            }
        }

        /// <summary>Puts <paramref name="edge"/> in place in <paramref name="index"/>, under <paramref name="node"/>: the one held taken out where <paramref name="held"/>, and the edge as sure as <paramref name="surest"/> put in where it stands.</summary>
        private static void Index(ImmutableSortedDictionary<string, ImmutableSortedSet<CodeEdge>>.Builder index, string node, CodeEdge edge, bool held, string? surest)
        {
            var edges = index.TryGetValue(node, out var kept) ? kept : ImmutableSortedSet.Create(EdgeOrder);
            edges = held ? edges.Remove(edge) : edges;
            edges = surest is null ? edges : edges.Add(edge with { Confidence = surest });

            if (edges.IsEmpty)
            {
                index.Remove(node);
            }
            else
            {
                index[node] = edges;
            }
        }

        /// <summary>Gives the sign <paramref name="sign"/> of the node <paramref name="id"/> once more, or takes it out once: the node's signs changed where it is the first or was the last.</summary>
        private void Sign(string id, string sign, int by)
        {
            Work.Step();

            // Where the first gives it, or the last takes it out.
            if (_signsGiven.Move((id, sign), by))
            {
                var signs = _signs.TryGetValue(id, out var holds) ? (ImmutableSortedSet<string>)holds : ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
                signs = by > 0 ? signs.Add(sign) : signs.Remove(sign);

                if (signs.IsEmpty)
                {
                    _signs.Remove(id);
                }
                else
                {
                    _signs[id] = signs;
                }

                _touched.Signs.Add(id);
            }
        }

        /// <summary>
        /// Holds <paramref name="set"/> by one owner more, or one fewer: where the first holds it, it is held with its edge to
        /// each member (<see cref="MemberEdges"/>), and where the last lets go, both go.
        /// </summary>
        private void Set(CodeCandidateSet set, int by)
        {
            Work.Step();

            // Where the first gives it, or the last takes it out.
            if (_setsHeld.Move(set.Id, by))
            {
                if (by > 0)
                {
                    _sets[set.Id] = set;
                }
                else
                {
                    _sets.Remove(set.Id);
                }

                KeptCounts.Add(Schemes, CodeGraphIds.Scheme(set.Id), by);
                _touched.Sets.Add(set.Id);

                foreach (var edge in MemberEdges(set))
                {
                    Edge(edge, by);
                }
            }
        }
    }
}

/// <summary>
/// Counts kept by key from link to link, each changed by one value at a time and gone at none: the one way a link keeps
/// what it sums of what it holds - each node's references that named nothing, the edges of each kind, the nodes of each
/// scheme - so a link made again changes them by its change alone, never by a count of the whole.
/// </summary>
internal static class KeptCounts
{
    /// <summary>No count.</summary>
    public static ImmutableSortedDictionary<string, int> None { get; } = ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);

    /// <summary>How often each of <paramref name="keys"/> is given, by key in ordinal order: a step each.</summary>
    /// <param name="keys">The keys, each as often as it counts.</param>
    public static ImmutableSortedDictionary<string, int> Of(IEnumerable<string> keys)
        => Work.Each(keys).CountBy(key => key, StringComparer.Ordinal).ToImmutableSortedDictionary(StringComparer.Ordinal);

    /// <summary>The count of <paramref name="key"/> in <paramref name="counts"/> moved by <paramref name="by"/>: a step, the key gone at none.</summary>
    /// <param name="counts">The counts being changed.</param>
    /// <param name="key">The key.</param>
    /// <param name="by">How much it moves, up or down.</param>
    /// <exception cref="InvalidOperationException">It would count less than none (<see cref="Moved"/>).</exception>
    public static void Add(ImmutableSortedDictionary<string, int>.Builder counts, string key, int by)
    {
        Work.Step();

        var count = Moved(key, counts.GetValueOrDefault(key), by);

        if (count == 0)
        {
            counts.Remove(key);
        }
        else
        {
            counts[key] = count;
        }
    }

    /// <summary>
    /// The count of <paramref name="key"/>, <paramref name="held"/> before, moved by <paramref name="by"/>: the one rule of
    /// every count a link keeps while something holds what it counts - a set's (<see cref="KeptCounts{T}"/>), the sums
    /// above, how often a value's names come to a place of a tree of names (<see cref="KeptPrefixes"/>), how often an
    /// output's edge was given at each confidence (<see cref="KeptOutput"/>), how many names end at and run through a place
    /// of a trie of dotted names (<see cref="CodeGraphLinker.NameTrie"/>), how many whole roots' addresses come to or pass a
    /// place of the tree of addresses (<see cref="CodeGraphLinker.AddressPlaces"/>) and the projects' sums of the link's
    /// tables (<see cref="CodeGraphLinker.LinkTables.ProjectsUntold"/>, <see cref="CodeGraphLinker.LinkTables.ProjectsGenerating"/>)
    /// - a count never below none, so a take of what was not put in, or of more than was, is a defect of what takes it out,
    /// told, never a count that reads as held or one passed over.
    /// </summary>
    /// <exception cref="InvalidOperationException">The count would be below none.</exception>
    public static int Moved<TKey>(TKey key, int held, int by)
        => held + by is var count and >= 0 ? count : throw new InvalidOperationException($"the count of '{key}', {held}, is taken out by {-by}: below none");
}

/// <summary>
/// What the changes of an output under way touched (<see cref="KeptOutput.Builder.Touched"/>), each key once: what a link made
/// again says it changed (<see cref="LinkChange"/>), so what it answers is written again by those keys alone.
/// </summary>
internal sealed class OutputTouched
{
    /// <summary>The place of each edge put in, taken out or made otherwise sure.</summary>
    public HashSet<(string From, string To, string Kind, int Line)> Edges { get; } = [];

    /// <summary>Each node whose count of references that named nothing the repository declares moved.</summary>
    public HashSet<string> External { get; } = new(StringComparer.Ordinal);

    /// <summary>Each node whose signs moved.</summary>
    public HashSet<string> Signs { get; } = new(StringComparer.Ordinal);

    /// <summary>Each set of files or of candidates, and each node of a declaration only generated code declares, held first or let go last, by its id.</summary>
    public HashSet<string> Sets { get; } = new(StringComparer.Ordinal);
}
