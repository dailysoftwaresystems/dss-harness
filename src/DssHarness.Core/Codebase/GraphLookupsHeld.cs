using NodeAt = DssHarness.Core.Codebase.CodebaseGraphQueries.NodeAt;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The lookups of a view held in this process (<see cref="IGraphLookups"/>): every one made at once from the view's nodes, its
/// edges and each file's extract, so the first answer pays for them all and the rest read them. What a view just linked is
/// answered from, and an agent's own.
/// </summary>
internal sealed class GraphLookupsHeld : IGraphLookups
{
    private readonly CodebaseGraphRead _read;
    private readonly Dictionary<string, CodeGraphSymbolEntry> _symbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CodeGraphSymbolEntry> _sets;
    private readonly Dictionary<string, CodeGraphSymbolEntry> _candidates;
    private readonly Dictionary<string, CodeGraphSymbolEntry> _generated;
    private readonly Dictionary<string, IReadOnlyList<NodeAt>> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NodeAt> _speaking = new(StringComparer.Ordinal);
    private readonly HashSet<(string Id, string Path)> _partsIn = [];
    private readonly Dictionary<(string Id, string Path), NodeAt> _declaredIn = [];
    private readonly Dictionary<string, List<string>> _inFile = new(StringComparer.Ordinal);
    private readonly ILookup<string, string> _byQualified;
    private readonly ILookup<string, string> _bySimple;
    private readonly ILookup<string, string> _byLoose;
    private readonly ILookup<string, CodeEdge> _out;
    private readonly ILookup<string, CodeEdge> _in;
    private readonly Dictionary<string, IReadOnlyList<string>> _parts;
    private readonly Dictionary<string, FileExtract?> _extracts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _testFiles;
    private readonly HashSet<string> _testsByType;
    private readonly SortedSet<string> _unheld = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ExtractDynamic>> _unplaced;
    private readonly Dictionary<string, IReadOnlyList<string>> _words = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _frequencies = new(StringComparer.Ordinal);

    /// <summary>Every reference that is no probe by the simple name it names: made once, where first asked.</summary>
    private readonly Lazy<ILookup<string, (string Path, string From, int Line)>> _references;
    private readonly Lazy<ILookup<string, string>> _leavingOut;

    /// <summary>What its compiler could not bind of the code of each declaration only generated code declares, by its id: made once, where first asked.</summary>
    private readonly Lazy<ILookup<string, ExtractDynamic>> _marks;

    /// <summary>Every reference of the view's extracts to what is declared outside the repository, by the name of that: made once, where first asked.</summary>
    private readonly Lazy<OutsideReferences> _outside;

    /// <summary>The files that say what a node none of them declares reaches, by that node: made once, where first asked.</summary>
    private readonly Lazy<ILookup<string, string>> _saying;

    /// <summary>What each extract of the view holds that a question of the whole tree looks for: made once, where first asked.</summary>
    private readonly Lazy<List<(string Path, GraphFileAnswers Answers)>> _answers;

    /// <summary>Makes every lookup of <paramref name="read"/>.</summary>
    /// <param name="read">The view, as a sync or a check or the read-only open left it.</param>
    public GraphLookupsHeld(CodebaseGraphRead read)
    {
        ArgumentNullException.ThrowIfNull(read);

        _read = read;
        var symbols = read.Symbols;
        var untold = new SortedSet<string>(StringComparer.Ordinal);

        // Each file's extract is read once: a view read from disk reads it from its record at each ask. A file whose entry
        // names an extract that no longer reads - every file read is a node of the link - has its declarations in no
        // answer, and is said. Every file of the view is a node of the link, so no pass over the view's files is made.
        foreach (var path in symbols.Nodes.SelectMany(symbol => symbol.Paths))
        {
            if (_extracts.ContainsKey(path))
            {
                continue;
            }

            _extracts[path] = read.Extract(path);

            if (!read.Files.TryGetValue(path, out var entry))
            {
                continue;
            }

            if (_extracts[path] is null && entry.Extract is not null)
            {
                _unheld.Add(path);
            }

            // A file given to no implementation that one the graph uses claims holds what is untold; one only the
            // fallback would read holds nothing the graph says.
            if (CodeFileStates.Untold(entry.State) && read.MayRead(path))
            {
                untold.Add(path);
            }
        }

        _references = new(() => _extracts.OrderBy(file => file.Key, StringComparer.Ordinal)
            .SelectMany(file => (file.Value?.References ?? []).Where(reference => !reference.Probe).Select(reference => (reference.Name, Place: (file.Key, reference.From.Whole(), reference.Line))))
            .ToLookup(reference => reference.Name, reference => reference.Place, StringComparer.Ordinal));

        _testsByType = CodeGraphLinker.TestsByType(_extracts.Values.SelectMany(extract => extract?.Nodes ?? []), symbols.Edges).ToHashSet(StringComparer.Ordinal);

        // A use of a macro is a test where the link found the macro it calls writes one, and the code it is elsewhere; a macro
        // whose uses are tests is no test itself, but what they are made of (CodeGraphLinker.TestsByMacro).
        var (byMacro, macros) = CodeGraphLinker.TestsByMacro(_extracts.Values.SelectMany(extract => extract?.Nodes ?? []), symbols.Edges);
        _testFiles = _extracts.Where(file => file.Value?.Nodes.Any(node => node.Test || (node.TestByType && _testsByType.Contains(node.Id.Whole())) || (node.TestByMacro && byMacro.Contains(node.Id.Whole()))) == true).Select(file => file.Key).ToHashSet(StringComparer.Ordinal);

        _sets = symbols.Nodes.Where(symbol => symbol.Set is not null).ToDictionary(symbol => symbol.Id, StringComparer.Ordinal);
        _candidates = symbols.Nodes.Where(symbol => symbol.Kind == CodeNodeKinds.Candidates).ToDictionary(symbol => symbol.Id, StringComparer.Ordinal);
        _generated = symbols.Nodes.Where(symbol => symbol.Kind == CodeNodeKinds.Generated).ToDictionary(symbol => symbol.Id, StringComparer.Ordinal);

        _marks = new(() => Work.Each(_extracts)
            .SelectMany(file => file.Value?.Built?.Dynamic ?? [])
            .Where(mark => mark.Node is not null && CodeGraphResolverMarks.IsOne(mark.Kind))
            .ToLookup(mark => mark.Node!.Whole(), StringComparer.Ordinal));
        _outside = new(ReadOutside);
        _leavingOut = new(() => Work.Each(_extracts.OrderBy(file => file.Key, StringComparer.Ordinal)).SelectMany(file => (file.Value?.LeftOut ?? []).Select(name => (Name: name, file.Key)))
            .ToLookup(left => left.Name, left => left.Key, StringComparer.Ordinal));
        _saying = new(() => Work.Each(_extracts.Where(file => read.Files[file.Key].State != CodeFileStates.Generated).OrderBy(file => file.Key, StringComparer.Ordinal)).SelectMany(file => GraphFileUnsaid.Of(file.Key, file.Value).Foreign.Select(node => (Node: node, file.Key)))
            .ToLookup(said => said.Node, said => said.Key, StringComparer.Ordinal));
        _answers = new(() => [.. Work.Each(_extracts).Select(file => (file.Key, GraphFileAnswersOf.Extract(file.Value)))]);

        // Each file's nodes by their ids, made once a file rather than looked for once a node.
        var declared = _extracts.ToDictionary(file => file.Key, file => (file.Value?.Nodes ?? []).ToLookup(node => node.Id), StringComparer.Ordinal);
        var byQualified = new List<(string Name, string Id)>();
        var bySimple = new List<(string Name, string Id)>();
        var byLoose = new List<(string Name, string Id)>();

        foreach (var symbol in symbols.Nodes.Where(node => node.Set is null && node.Kind is not (CodeNodeKinds.Candidates or CodeNodeKinds.Generated)))
        {
            List<NodeAt> at = [.. symbol.Paths.SelectMany(path => declared[path][symbol.Id].Select(node => new NodeAt(path, Linked(node))))];

            // A declaration whose extract the graph no longer holds has no lines to name: it is left out, and its file said.
            if (at.Count == 0 && !string.Equals(symbol.Kind, CodeNodeKinds.File, StringComparison.Ordinal))
            {
                _unheld.UnionWith(symbol.Paths);
                continue;
            }

            _symbols.Add(symbol.Id, symbol);
            _handles.Add(symbol.Handle, symbol.Id);

            foreach (var path in symbol.Paths)
            {
                if (_partsIn.Add((symbol.Id, path)))
                {
                    (_inFile.TryGetValue(path, out var ids) ? ids : _inFile[path] = []).Add(symbol.Id);
                }
            }

            // Each file's first declaration of the node, by the line it begins on, read once here: a node declared in many
            // files - a namespace, a partial type - is never looked through again for the one a file holds.
            foreach (var one in at)
            {
                if (!_declaredIn.TryGetValue((symbol.Id, one.Path), out var first) || one.Node.Start < first.Node.Start)
                {
                    _declaredIn[(symbol.Id, one.Path)] = one;
                }
            }

            _nodes[symbol.Id] = at;

            var speaking = (_speaking[symbol.Id] = SpeakingOf(symbol, at)).Node;
            var qualified = speaking.Qualified.Whole();
            byQualified.Add((qualified, symbol.Id));
            bySimple.Add((speaking.Name, symbol.Id));

            // A key whose path holds a quoted name is asked for by its loose form too. Only keys: a section's or a code
            // node's path is no key path, and code splits a dotted literal, so the linker never reads this form.
            if (speaking.SubKind == CodeSubKinds.Key && CodeKeyPaths.Unescaped(qualified) is var loose && loose != qualified)
            {
                byLoose.Add((loose, symbol.Id));
            }

            // A component is named by each of its element selectors too, as markup writes them: app-cart reaches its component.
            foreach (var selector in (speaking.Selectors ?? []).Distinct(StringComparer.Ordinal).Where(selector => selector != speaking.Name))
            {
                bySimple.Add((selector, symbol.Id));
            }

            _words[symbol.Id] = WordsOf(qualified);
        }

        Untold = [.. untold];
        _unplaced = UnplacedMarks(symbols);
        _byQualified = byQualified.ToLookup(name => name.Name, name => name.Id, StringComparer.Ordinal);
        _bySimple = bySimple.ToLookup(name => name.Name, name => name.Id, StringComparer.Ordinal);
        _byLoose = byLoose.ToLookup(name => name.Name, name => name.Id, StringComparer.Ordinal);

        foreach (var word in _words.Values.SelectMany(list => list.Distinct(StringComparer.Ordinal)))
        {
            _frequencies[word] = _frequencies.GetValueOrDefault(word) + 1;
        }

        _out = symbols.Edges.ToLookup(edge => edge.From, StringComparer.Ordinal);
        _in = symbols.Edges.ToLookup(edge => edge.To, StringComparer.Ordinal);
        _parts = symbols.Edges.Where(edge => string.Equals(edge.Kind, CodeEdgeKinds.PartOf, StringComparison.Ordinal))
            .SelectMany(edge => new[] { (edge.From, edge.To), (edge.To, edge.From) })
            .GroupBy(pair => pair.Item1, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(pair => pair.Item2).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], StringComparer.Ordinal);

        // A node as the link says it is: a use of a macro a test where its macro writes one, and else listed by nothing; such a
        // macro what its uses are made of, listed by nothing itself.
        ExtractNode Linked(ExtractNode node)
            => node.TestByMacro ? (byMacro.Contains(node.Id.Whole()) ? node with { Test = true } : node with { Listed = null })
                : node is { Test: true, SubKind: "macro" } && macros.Contains(node.Id.Whole()) ? node with { Listed = null }
                : node;
    }

    /// <inheritdoc/>
    public IEnumerable<string> Ids => _symbols.Keys;

    /// <inheritdoc/>
    public IEnumerable<string> OfKind(string kind) => _symbols.Values.Where(symbol => symbol.Kind == kind).Select(symbol => symbol.Id);

    /// <inheritdoc/>
    public IEnumerable<CodeGraphSymbolEntry> Sets => _sets.Values;

    /// <inheritdoc/>
    public IEnumerable<KeyValuePair<string, FileExtract?>> Extracts => _extracts;

    /// <inheritdoc/>
    public IReadOnlySet<string> Unheld => _unheld;

    /// <inheritdoc/>
    public IReadOnlyList<string> Untold { get; }

    /// <inheritdoc/>
    public IReadOnlyList<string> Answering(GraphFileAnswers asked)
        => [.. _answers.Value.Where(file => (file.Answers & asked) != 0).Select(file => file.Path).Order(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public GraphFileUnsaid Unsaid(string path) => GraphFileUnsaid.Of(path, Extract(path));

    /// <inheritdoc/>
    public IReadOnlyList<string> Saying(string id) => [.. _saying.Value[id]];

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? Symbol(string id) => _symbols.GetValueOrDefault(id);

    /// <inheritdoc/>
    public bool Holds(string id) => _symbols.ContainsKey(id);

    /// <inheritdoc/>
    public string? KindOf(string id) => (Symbol(id) ?? SetOf(id) ?? CandidatesOf(id) ?? GeneratedOf(id))?.Kind;

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? SetOf(string id) => _sets.GetValueOrDefault(id);

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? CandidatesOf(string id) => _candidates.GetValueOrDefault(id);

    /// <inheritdoc/>
    public CodeGraphSymbolEntry? GeneratedOf(string id) => _generated.GetValueOrDefault(id);

    /// <inheritdoc/>
    public string? Handled(string handle) => _handles.GetValueOrDefault(handle);

    /// <inheritdoc/>
    public IEnumerable<string> Qualified(string name) => _byQualified[name];

    /// <inheritdoc/>
    public IEnumerable<string> Simple(string name) => _bySimple[name];

    /// <inheritdoc/>
    public IEnumerable<string> Loose(string name) => _byLoose[name];

    /// <inheritdoc/>
    public IReadOnlyList<NodeAt> Declared(string id) => _nodes.GetValueOrDefault(id, []);

    /// <inheritdoc/>
    public NodeAt? Speaking(string id) => _speaking.GetValueOrDefault(id);

    /// <inheritdoc/>
    public NodeAt? DeclaredIn(string id, string path) => _declaredIn.GetValueOrDefault((id, path));

    /// <inheritdoc/>
    public bool IsPartIn(string id, string path) => _partsIn.Contains((id, path));

    /// <inheritdoc/>
    public IReadOnlyList<string> InFile(string path) => _inFile.TryGetValue(path, out var ids) ? ids : [];

    /// <inheritdoc/>
    public IReadOnlyList<string> OtherParts(string id) => _parts.GetValueOrDefault(id, []);

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> Out(string id) => _out[id];

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> In(string id) => _in[id];

    /// <inheritdoc/>
    public FileExtract? Extract(string path) => _extracts.TryGetValue(path, out var extract) ? extract : _read.Extract(path);

    /// <inheritdoc/>
    public IEnumerable<(string Path, string From, int Line)> References(string name) => _references.Value[name];

    /// <inheritdoc/>
    public IReadOnlyList<string> FilesNaming(string name) => [.. _references.Value[name].Select(made => made.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public IReadOnlyList<string> FilesLeavingOut(string name) => [.. _leavingOut.Value[name]];

    /// <inheritdoc/>
    public bool IsTestFile(string path) => _testFiles.Contains(path);

    /// <inheritdoc/>
    public bool IsTestByType(string id) => _testsByType.Contains(id);

    /// <inheritdoc/>
    public IReadOnlyList<ExtractDynamic> Unplaced(string path) => _unplaced.TryGetValue(path, out var marks) ? marks : [];

    /// <inheritdoc/>
    public int External(string id) => _read.Symbols.External.GetValueOrDefault(id);

    /// <inheritdoc/>
    public IReadOnlyList<string> Signs(string id) => _read.Symbols.Signs.GetValueOrDefault(id) ?? [];

    /// <inheritdoc/>
    public string Graph => _read.Symbols.Graph;

    /// <inheritdoc/>
    public IReadOnlyList<string> Words(string id) => _words.GetValueOrDefault(id, []);

    /// <inheritdoc/>
    public double WeightOf(string word) => _frequencies.TryGetValue(word, out var count) ? Weight(count, Names) : 1.0;

    /// <inheritdoc/>
    public IEnumerable<GraphNamed> Named
        => _symbols.Keys.Select(NamedOf);

    /// <inheritdoc/>
    public IEnumerable<GraphNamed> Like(Func<string, bool> simple, Func<string, bool> qualified)
        => NamedOf(_bySimple.Where(name => simple(name.Key)).Concat(_byQualified.Where(name => qualified(name.Key))).SelectMany(name => name));

    /// <inheritdoc/>
    public IEnumerable<GraphNamed> Worded(IReadOnlyCollection<string> words) => Named.Where(named => !words.Except(WordsOf(named), StringComparer.Ordinal).Any());

    /// <summary>What each of <paramref name="ids"/> is found by, each once, in their order.</summary>
    private IEnumerable<GraphNamed> NamedOf(IEnumerable<string> ids) => ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(NamedOf);

    private GraphNamed NamedOf(string id)
    {
        var (path, node) = _speaking[id];
        return new GraphNamed(id, _symbols[id].Kind, node.Name, node.Qualified.Whole(), path, node.Summary);
    }

    /// <summary>The words a query is asked of in what a node is found by: its qualified name's, its summary's and its path's.</summary>
    internal static IEnumerable<string> WordsOf(GraphNamed named)
        => CodebaseGraphQueries.Split(named.Qualified).Concat(CodebaseGraphQueries.Split(named.Summary ?? string.Empty)).Concat(CodebaseGraphQueries.Split(named.Path));

    /// <inheritdoc/>
    public GraphFileSaid? Said(string path) => Extract(path) is { } extract ? new(extract.Bound, extract.HoldsUnbound, [.. extract.Marks], GraphFileSaid.LacksOf(extract)) : null;

    /// <inheritdoc/>
    public IReadOnlyList<(string From, int Line)> Making(string path)
        => InOrder((Extract(path)?.References ?? []).Where(reference => !reference.Probe).Select(reference => (reference.From.Whole(), reference.Line)));

    /// <summary>Each of <paramref name="making"/> once, by line, then id: the one order of them (<see cref="IGraphLookups.Making"/>).</summary>
    internal static IReadOnlyList<(string From, int Line)> InOrder(IEnumerable<(string From, int Line)> making)
        => [.. Work.Each(making).Distinct().OrderBy(one => one.Line).ThenBy(one => one.From, StringComparer.Ordinal)];

    /// <inheritdoc/>
    public IEnumerable<GraphFileLiterals> Literals
        => _extracts.Where(file => file.Value?.Literals is { Count: > 0 })
            .OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => new GraphFileLiterals(file.Key, [.. file.Value!.Literals!.Select(literal => new GraphFileLiteral(literal.Value, [.. literal.Places.Select(place => (place.Line, place.Node?.Whole()))]))]));

    /// <inheritdoc/>
    public IEnumerable<(string Asked, string Name)> OutsideAsked(string last) => _outside.Value.ByLast[last].OrderBy(one => one.Asked, StringComparer.Ordinal).ThenBy(one => one.Name, StringComparer.Ordinal);

    /// <inheritdoc/>
    public IEnumerable<(string Path, string From, int Line, string Kind)> OutsideMade(string name) => _outside.Value.ByName.TryGetValue(name, out var made) ? made : [];

    /// <inheritdoc/>
    public IEnumerable<ExtractDynamic> MarksOf(string id) => _marks.Value[id];

    /// <summary>The nodes of each qualified name, as what holds two givers to each other asks them.</summary>
    internal ILookup<string, string> ByQualified => _byQualified;

    /// <summary>The nodes of each simple name.</summary>
    internal ILookup<string, string> BySimple => _bySimple;

    /// <summary>The keys of each loose name.</summary>
    internal ILookup<string, string> ByLoose => _byLoose;

    /// <summary>Every reference that is no probe, by the name it names.</summary>
    internal ILookup<string, (string Path, string From, int Line)> EveryReference => _references.Value;

    /// <summary>Every name code no build compiles writes, with the files whose code does.</summary>
    internal ILookup<string, string> EveryLeftOut => _leavingOut.Value;

    /// <summary>Every reference to what is declared outside the repository, by the name of that.</summary>
    internal IReadOnlyDictionary<string, List<(string Path, string From, int Line, string Kind)>> EveryOutsideMade => _outside.Value.ByName;

    /// <summary>What is declared outside the repository, by the last place of each name it is asked by.</summary>
    internal ILookup<string, (string Asked, string Name)> EveryOutsideAsked => _outside.Value.ByLast;

    /// <summary>How many names hold each word.</summary>
    internal IReadOnlyDictionary<string, int> Frequencies => _frequencies;

    /// <summary>How many nodes have a name.</summary>
    internal int Names => _words.Count;

    /// <summary>The words of <paramref name="qualified"/>, a node's qualified name.</summary>
    internal static IReadOnlyList<string> WordsOf(string qualified) => [.. CodebaseGraphQueries.Split(qualified)];

    /// <summary>The weight of a word <paramref name="count"/> of <paramref name="names"/> names hold (<see cref="WeightOf"/>).</summary>
    internal static double Weight(int count, int names) => Math.Log((Math.Max(1, names) + 1.0) / (count + 1.0)) + 1.0;

    /// <summary>The mark of a declaration that begins at <paramref name="line"/> and names a declaration of the repository no file of the graph holds.</summary>
    internal static ExtractDynamic UnplacedAt(int line) => new(line, "a name its resolver bound to a declaration of the repository no file of the graph holds", CodeGraphResolverMarks.Unplaced);

    /// <summary>What is said of a node the view holds no declaration of: a file, by its lines.</summary>
    internal static ExtractNode Alone(string id, string kind, string path, int lines) => new(id, kind, CodeGraphIds.FileName(path), path, 1, lines, string.Empty);

    /// <summary>
    /// Every reference the view's extracts make to what is declared outside the repository, as the implementation that read its file names it
    /// (<see cref="ICodeGraphExtractor.OutsideNamesOf"/>). Read in what is
    /// linear in the references; it chooses no test and joins no node, for no edge is made of it.
    /// </summary>
    private OutsideReferences ReadOutside()
    {
        var byName = new Dictionary<string, List<(string Path, string From, int Line, string Kind)>>(StringComparer.Ordinal);
        var asked = new HashSet<(string Asked, string Name)>();

        foreach (var (path, extract) in _extracts.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            foreach (var one in GraphOutside.Of(path, extract, _read.Files.GetValueOrDefault(path)?.Language, _out[CodeGraphIds.FileId(path)], _symbols.ContainsKey))
            {
                (byName.TryGetValue(one.Name, out var made) ? made : byName[one.Name] = []).Add((path, one.From, one.Line, one.Kind));
                asked.Add((one.Name, one.Name));

                if (one.On is { } on)
                {
                    asked.Add((on, one.Name));
                }
            }
        }

        return new(byName, asked.ToLookup(one => GraphOutside.Last(one.Asked), StringComparer.Ordinal));
    }

    /// <summary>The references to what is declared outside the repository.</summary>
    /// <param name="ByName">Each reference, by the qualified name of what it names.</param>
    /// <param name="ByLast">Each name one is asked by, with its own, by the last place of the first.</param>
    private sealed record OutsideReferences(IReadOnlyDictionary<string, List<(string Path, string From, int Line, string Kind)>> ByName, ILookup<string, (string Asked, string Name)> ByLast);

    /// <summary>The declaration that speaks for <paramref name="symbol"/> among <paramref name="at"/>, every one the view holds of it.</summary>
    private NodeAt SpeakingOf(CodeGraphSymbolEntry symbol, IReadOnlyList<NodeAt> at)
    {
        if (at.Count == 0)
        {
            // A file node, or a node whose extract the view no longer holds: its card is what the symbol alone says, a
            // file's span its lines.
            var path = symbol.Paths.Count > 0 ? symbol.Paths[0] : string.Empty;
            var lines = _read.Files.TryGetValue(path, out var entry) && entry.Lines is { } count ? Math.Max(1, count) : 1;
            return new NodeAt(path, Alone(symbol.Id, symbol.Kind, path, lines));
        }

        // The declaration with a body speaks for a symbol spread over partials and prototypes; else the first by path.
        var ordered = at.OrderBy(one => one.Path, StringComparer.Ordinal).ThenBy(one => one.Node.Start).ToList();
        return ordered.FirstOrDefault(one => one.Node.BodyStart is not null) ?? ordered[0];
    }

    /// <summary>
    /// The marks of the names a resolver bound to a declaration of the repository no file of the graph holds, by file: one where
    /// each node that signs one begins in each file of it.
    /// </summary>
    private Dictionary<string, List<ExtractDynamic>> UnplacedMarks(CodeGraphSymbolsFile symbols)
    {
        var marks = new Dictionary<string, List<ExtractDynamic>>(StringComparer.Ordinal);

        foreach (var (id, signs) in symbols.Signs)
        {
            Work.Step();

            if (!signs.Contains(CodeGraphResolverMarks.Unplaced, StringComparer.Ordinal))
            {
                continue;
            }

            foreach (var part in Declared(id).GroupBy(part => part.Path, StringComparer.Ordinal).Select(file => file.MinBy(part => part.Node.Start)!))
            {
                Work.Step();

                (marks.TryGetValue(part.Path, out var own) ? own : marks[part.Path] = [])
                    .Add(UnplacedAt(part.Node.Start));
            }
        }

        return marks;
    }
}
