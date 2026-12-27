using NodeAt = DssHarness.Core.Codebase.CodebaseGraphQueries.NodeAt;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a view of the codebase graph is looked up by: each question an answer asks of its nodes, its edges and its files, by
/// the one key it asks it with. The one seam between the queries (<see cref="CodebaseGraphQueries"/>), which say what an answer
/// is, and where the view is held: in this process, every lookup made of it at once (<see cref="GraphLookupsHeld"/>).
/// </summary>
/// <remarks>
/// A node here is a declaration or a file; a set of files, a set of candidates and a declaration only generated code declares
/// are asked for apart, for no answer names one as a declaration. What is asked of a key the view does not hold is answered
/// with nothing, never raised.
/// </remarks>
internal interface IGraphLookups
{
    /// <summary>Every node the view holds, by id: what is asked of the whole graph alone walks it.</summary>
    IEnumerable<string> Ids { get; }

    /// <summary>The ids of the nodes of <paramref name="kind"/>, in their order.</summary>
    IEnumerable<string> OfKind(string kind);

    /// <summary>The node <paramref name="id"/> names; null where the view holds none.</summary>
    CodeGraphSymbolEntry? Symbol(string id);

    /// <summary>Whether <paramref name="id"/> names a node an answer may name: a declaration or a file (<see cref="Symbol"/>).</summary>
    bool Holds(string id);

    /// <summary>The kind of what <paramref name="id"/> names, a set, a set of candidates and what only generated code declares among them; null where it names nothing.</summary>
    string? KindOf(string id);

    /// <summary>The set of files <paramref name="id"/> names; null where it names none.</summary>
    CodeGraphSymbolEntry? SetOf(string id);

    /// <summary>Every set of files the view holds.</summary>
    IEnumerable<CodeGraphSymbolEntry> Sets { get; }

    /// <summary>The set of candidates <paramref name="id"/> names (<see cref="CodeNodeKinds.Candidates"/>); null where it names none.</summary>
    CodeGraphSymbolEntry? CandidatesOf(string id);

    /// <summary>
    /// The declaration only generated code declares that <paramref name="id"/> names (<see cref="CodeNodeKinds.Generated"/>): in no
    /// file, a node a walk goes to and through as any other - what calls it and a written override of it to it, it to what
    /// answers it; null where it names none.
    /// </summary>
    CodeGraphSymbolEntry? GeneratedOf(string id);

    /// <summary>The id of the node whose handle is <paramref name="handle"/>; null where none's is.</summary>
    string? Handled(string handle);

    /// <summary>The ids of the nodes whose qualified name is <paramref name="name"/>.</summary>
    IEnumerable<string> Qualified(string name);

    /// <summary>The ids of the nodes whose simple name, or one of whose element selectors, is <paramref name="name"/>.</summary>
    IEnumerable<string> Simple(string name);

    /// <summary>
    /// The ids of the keys whose path holds a quoted name and whose loose form (<see cref="CodeKeyPaths.Unescaped"/>), the names'
    /// own dots as they are, is <paramref name="name"/>: read by the queries alone, never by the linker.
    /// </summary>
    IEnumerable<string> Loose(string name);

    /// <summary>The name each node the view holds is found by, in the order of their ids: no card made of any.</summary>
    IEnumerable<GraphNamed> Named { get; }

    /// <summary>
    /// The nodes whose simple name <paramref name="simple"/> says yes to, or whose qualified name <paramref name="qualified"/> does, each once,
    /// in the order of their ids: each name asked once, however many nodes it is of. One more a selector names may be among them.
    /// </summary>
    IEnumerable<GraphNamed> Like(Func<string, bool> simple, Func<string, bool> qualified);

    /// <summary>The nodes whose qualified name, summary and path hold every one of <paramref name="words"/> between them (<see cref="CodebaseGraphQueries.Split"/>), in the order of their ids.</summary>
    IEnumerable<GraphNamed> Worded(IReadOnlyCollection<string> words);

    /// <summary>Every declaration of the node <paramref name="id"/>, by file; none of a file, and none where the view holds no such node.</summary>
    IReadOnlyList<NodeAt> Declared(string id);

    /// <summary>The declaration that speaks for the node <paramref name="id"/>; null where the view holds no such node.</summary>
    NodeAt? Speaking(string id);

    /// <summary>The first declaration of the node <paramref name="id"/> in the file at <paramref name="path"/>, the one that begins first there; null where the file declares none.</summary>
    NodeAt? DeclaredIn(string id, string path);

    /// <summary>Whether the file at <paramref name="path"/> holds a part of the node <paramref name="id"/>.</summary>
    bool IsPartIn(string id, string path);

    /// <summary>The ids of the nodes the file at <paramref name="path"/> holds a part of, in the view's order.</summary>
    IReadOnlyList<string> InFile(string path);

    /// <summary>The other parts of the declaration <paramref name="id"/> is one of, either way <see cref="CodeEdgeKinds.PartOf"/> joins them, in order.</summary>
    IReadOnlyList<string> OtherParts(string id);

    /// <summary>The edges that leave the node <paramref name="id"/>, in the view's order.</summary>
    IEnumerable<CodeEdge> Out(string id);

    /// <summary>The edges that reach the node <paramref name="id"/>, in the view's order.</summary>
    IEnumerable<CodeEdge> In(string id);

    /// <summary>The extract of the file at <paramref name="path"/> as the view holds it; null where it holds none.</summary>
    FileExtract? Extract(string path);

    /// <summary>What the extract of the file at <paramref name="path"/> says of how much of it is bound; null where the view holds none.</summary>
    GraphFileSaid? Said(string path);

    /// <summary>Each node the file at <paramref name="path"/> makes a reference from, with the line, a probe left out: each once, by line, then id.</summary>
    IReadOnlyList<(string From, int Line)> Making(string path);

    /// <summary>The path of every file the view links, each with its extract, null where it holds none: what is asked of every file alone walks it.</summary>
    IEnumerable<KeyValuePair<string, FileExtract?>> Extracts { get; }

    /// <summary>The literals of each file that holds one, by path.</summary>
    IEnumerable<GraphFileLiterals> Literals { get; }

    /// <summary>
    /// What the view's references name outside the repository and are asked by a name whose last place is <paramref name="last"/>
    /// (<see cref="CodebaseGraphQueries.OutsideNamed"/>): the name each is asked by, with its own.
    /// </summary>
    IEnumerable<(string Asked, string Name)> OutsideAsked(string last);

    /// <summary>Every reference to what is declared outside the repository as <paramref name="name"/>: its file, the node it is made from, its line and the kind of edge it would be.</summary>
    IEnumerable<(string Path, string From, int Line, string Kind)> OutsideMade(string name);

    /// <summary>What its compiler could not bind of the code of the declaration <paramref name="id"/> only generated code declares (<see cref="ExtractBuilt.Dynamic"/>).</summary>
    IEnumerable<ExtractDynamic> MarksOf(string id);

    /// <summary>Every reference named <paramref name="name"/> that is no probe: its file, the node it is made from and its line.</summary>
    IEnumerable<(string Path, string From, int Line)> References(string name);

    /// <summary>The files, by path, that hold such a reference (<see cref="References"/>): what is asked of a name with no file of it read.</summary>
    IReadOnlyList<string> FilesNaming(string name);

    /// <summary>The files, by path, whose code no build compiles writes <paramref name="name"/> (<see cref="FileExtract.LeftOut"/>): they may name what it names, and no build runs what does.</summary>
    IReadOnlyList<string> FilesLeavingOut(string name);

    /// <summary>
    /// Whether the file at <paramref name="path"/> declares a test - its implementation marks one, or the link finds a declaration a
    /// test by a type another file declares (<see cref="CodeGraphLinker.TestsByType"/>) -, and so is test code whole: its classes, fixtures
    /// and helpers beside the tests. Never one a file only marks as one that may be, which no runner may collect.
    /// </summary>
    bool IsTestFile(string path);

    /// <summary>Whether the declaration <paramref name="id"/> is a test by its type (<see cref="CodeGraphLinker.TestsByType"/>).</summary>
    bool IsTestByType(string id);

    /// <summary>
    /// The files, by path, an answer lost something of, as the graph no longer holds the extract their entry names: every such file of a view linked
    /// in this process, whose declarations are in no answer; of lookups on the disk, which hold what an extract said, those an ask needed the
    /// extract itself of, as far as it was asked (<see cref="Extract"/>).
    /// </summary>
    IReadOnlySet<string> Unheld { get; }

    /// <summary>The files given to no implementation that one the graph uses claims, by path: what they hold is untold.</summary>
    IReadOnlyList<string> Untold { get; }

    /// <summary>
    /// The files, by path, whose extract holds <paramref name="asked"/> - one of what the lookups keep of each file but what its resolver alone
    /// tells (<see cref="GraphLookupsFile.Generating"/>): what a question of the whole tree reads, and no other file.
    /// </summary>
    /// <param name="asked">What the question looks for.</param>
    IReadOnlyList<string> Answering(GraphFileAnswers asked);

    /// <summary>What the code of the file at <paramref name="path"/> leaves unsaid of what it names (<see cref="GraphFileUnsaid"/>).</summary>
    GraphFileUnsaid Unsaid(string path);

    /// <summary>The files, by path, that say what is asked of the node <paramref name="id"/> names and declare it not (<see cref="GraphFileUnsaid.Foreign"/>).</summary>
    IReadOnlyList<string> Saying(string id);

    /// <summary>The marks the link put in the file at <paramref name="path"/>: a name its resolver bound to a declaration of the repository no file of the graph holds.</summary>
    IReadOnlyList<ExtractDynamic> Unplaced(string path);

    /// <summary>How many references made from the node <paramref name="id"/> name what nothing of the repository answers.</summary>
    int External(string id);

    /// <summary>What the link signs of the node <paramref name="id"/>: why it may miss an edge of it.</summary>
    IReadOnlyList<string> Signs(string id);

    /// <summary>The digest of the manifest the view's link was made from (<see cref="CodeGraphSymbolsFile.Graph"/>).</summary>
    string Graph { get; }

    /// <summary>The words of the qualified name of the node <paramref name="id"/>, in their order.</summary>
    IReadOnlyList<string> Words(string id);

    /// <summary>How rare <paramref name="word"/> is among the view's names - a common word (Async, Service) parts few nodes, a rare one many -; one where no name holds it.</summary>
    double WeightOf(string word);
}

/// <summary>What a node is found by: its name, and what stands beside it in the order of what is found.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Name">Its simple name.</param>
/// <param name="Qualified">Its qualified name.</param>
/// <param name="Path">The file of the declaration that is named.</param>
/// <param name="Summary">What its comment says of it; null where nothing does.</param>
internal sealed record GraphNamed(string Id, string Kind, string Name, string Qualified, string Path, string? Summary);

/// <summary>What a file's extract says of how much of it is bound (<see cref="FileExtract"/>).</summary>
/// <param name="Bound">Whether a compiler bound it.</param>
/// <param name="Dynamic">Whether it holds a place its implementation could not bind itself (<see cref="FileExtract.HoldsUnbound"/>).</param>
/// <param name="Marks">Every such place, its project's own code's among them (<see cref="FileExtract.Marks"/>).</param>
/// <param name="Lacks">What its resolver lacked to bind it (<see cref="FileExtract.Lack"/>), and the project it declares (<see cref="ExtractBuilt.Lack"/>), each once.</param>
internal sealed record GraphFileSaid(bool Bound, bool Dynamic, IReadOnlyList<ExtractDynamic> Marks, IReadOnlyList<ExtractLack> Lacks)
{
    /// <summary>What <paramref name="extract"/> lacks.</summary>
    public static IReadOnlyList<ExtractLack> LacksOf(FileExtract extract) => [.. new[] { extract.Lack, extract.Built?.Lack }.OfType<ExtractLack>().Distinct()];
}

/// <summary>The literals one file holds.</summary>
/// <param name="Path">The file.</param>
/// <param name="Literals">Each value once.</param>
internal sealed record GraphFileLiterals(string Path, IReadOnlyList<GraphFileLiteral> Literals);

/// <summary>One value a file writes as a string literal.</summary>
/// <param name="Value">The value.</param>
/// <param name="Places">Each line it stands on, with the id of the node whose code holds it; null for what the file's top holds.</param>
internal sealed record GraphFileLiteral(string Value, IReadOnlyList<(int Line, string? Node)> Places);
