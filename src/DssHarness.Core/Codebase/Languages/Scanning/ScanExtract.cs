using System.Globalization;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>
/// One file's extract as a scanned language's reader gathers it: nodes added by a key the reader holds while it walks,
/// each given its id once the file is read - every declaration with a body before every one without, so a prototype of
/// a definition in the same file never takes the definition's id; parts of one namespace in a file one node.
/// </summary>
internal sealed class ScanExtract
{
    private const char KeyMark = '\u0001';

    private readonly List<ExtractNode> _nodes = [];
    private readonly List<QualifiedName> _wanted = [];
    private readonly HashSet<(QualifiedName Parent, string Name)> _held = [];
    private readonly Dictionary<(QualifiedName Wanted, string Kind, QualifiedName? Parent), QualifiedName> _parts = [];
    private readonly Dictionary<QualifiedName, ExtractScope> _scopes = [];
    private readonly List<ExtractImport> _imports = [];
    private readonly List<ExtractReference> _references = [];
    private readonly List<ExtractDynamic> _dynamic = [];
    private readonly ExtractLiterals _literals = new();
    private readonly List<ExtractPath> _paths = [];
    private readonly HashSet<ExtractBuiltInCall> _builtIn = [];

    /// <summary>Where each node a reader placed stands (<see cref="Place"/>), in the order they were placed.</summary>
    private readonly List<ScanPlace> _places = [];

    /// <summary>The id each node was given by its key, once the extract is built.</summary>
    private Dictionary<QualifiedName, QualifiedName> _given = [];

    /// <summary>The key of the node of what the file's top does outside its declarations, where the reader made one.</summary>
    private QualifiedName? _top;

    /// <summary>Why the file is generated code, where the reader knows; <see langword="null"/> where it is not.</summary>
    public string? Generated { get; set; }

    /// <summary>The names an import of the file that takes what it publishes makes visible (<see cref="FileExtract.Published"/>); <see langword="null"/> where its language has no such import.</summary>
    public IReadOnlyList<string>? Published { get; set; }

    /// <summary>Whether a name the file's code reads that none of its scopes declares and none of its imports makes visible is bound by nothing (<see cref="FileExtract.BoundWithin"/>).</summary>
    public bool BoundWithin { get; set; }

    /// <summary>Whether the file is the one that says its directory is one unit of its language's layout (<see cref="FileExtract.FolderUnit"/>).</summary>
    public bool FolderUnit { get; set; }

    /// <summary>Whether what the file publishes holds what its own imports that take a file's published names take (<see cref="FileExtract.PublishesTaken"/>).</summary>
    public bool PublishesTaken { get; set; }

    /// <summary>The roots a test runner's configuration gives (<see cref="FileExtract.LoadRoots"/>); <see langword="null"/> where they are not all told.</summary>
    public IReadOnlyList<ExtractRoot>? LoadRoots { get; set; }

    /// <summary>
    /// Whether the references added now are made around their node rather than in its body (<see cref="ExtractReference.Around"/>):
    /// set while a reader reads a declaration's header - a Python function's decorators, annotations and defaults, a class's decorators,
    /// type parameters' bounds and bases - and unset after.
    /// </summary>
    public bool Around { get; set; }

    /// <summary>
    /// One string literal of the file, decoded, on <paramref name="line"/>, written in the code of the node of the key
    /// <paramref name="from"/> - none where it is written at the file's top, outside every declaration, whose node it is
    /// once the reader makes one (<see cref="Top"/>) - kept by the one rule every reader keeps them by
    /// (<see cref="ExtractLiterals"/>); <paramref name="joined"/> where its text is part of a path the code makes there
    /// (<see cref="ScanPaths"/>).
    /// </summary>
    public void Literal(string value, int line, QualifiedName? from, bool joined = false) => _literals.Add(value, line, from, joined);

    /// <summary>Adds a path the file's code makes, by the node of the key it names, as <see cref="Literal"/> takes one.</summary>
    public void Path(ExtractPath path) => _paths.Add(path);

    /// <summary>Adds a call of a function the language gives, by the node of the key it names, as <see cref="Literal"/> takes one; once a line.</summary>
    public void BuiltIn(ExtractBuiltInCall call) => _builtIn.Add(call);

    /// <summary>
    /// Says the node of the key <paramref name="key"/> is what the file's top does outside its declarations - a module's,
    /// a script's - the node of every literal written there, made the first time a reference needs it, which the extract
    /// says it is (<see cref="ExtractNode.Top"/>).
    /// </summary>
    public void Top(QualifiedName key) => _top = key;

    /// <summary>
    /// Adds <paramref name="node"/>, whose <see cref="ExtractNode.Id"/> is the id it would take and whose
    /// <see cref="ExtractNode.Parent"/> is the key of the node that holds it; answers its key.
    /// </summary>
    public QualifiedName Add(ExtractNode node)
    {
        var key = QualifiedName.Of(string.Create(CultureInfo.InvariantCulture, $"{KeyMark}{_nodes.Count}"));

        _wanted.Add(node.Id);
        _nodes.Add(node with { Id = key });

        if (node.Parent is { } parent)
        {
            _held.Add((parent, node.Name));
        }

        return key;
    }

    /// <summary>
    /// Says where the node of <paramref name="key"/> stands in the text: where a compiler says it is declared
    /// (<see cref="ExtractNode.At"/>), and the code it holds, from <paramref name="start"/> to <paramref name="end"/>, none where
    /// they are one. A node of several parts is placed once for each.
    /// </summary>
    public void Place(QualifiedName key, long at, long start, long end) => _places.Add(new ScanPlace(key, at, start, end));

    /// <summary>Where each node placed stands, by its key, in the order they were placed.</summary>
    public IReadOnlyList<ScanPlace> Places => _places;

    /// <summary>The id the node of <paramref name="key"/> was given, once the extract is built (<see cref="Build"/>).</summary>
    public QualifiedName IdOf(QualifiedName key) => _given[key];

    /// <summary>Whether the node of the key <paramref name="parent"/> holds a node named <paramref name="name"/>, as the nodes were added.</summary>
    public bool Holds(QualifiedName parent, string name) => _held.Contains((parent, name));

    /// <summary>
    /// <paramref name="node"/> as a part of the node of its id, kind and holder the file already declares, which then runs
    /// from its first line to <paramref name="node"/>'s last; added where there is none. Answers its key.
    /// </summary>
    public QualifiedName Part(ExtractNode node)
    {
        if (_parts.TryGetValue((node.Id, node.Kind, node.Parent), out var key))
        {
            var at = IndexOf(key);
            _nodes[at] = _nodes[at] with { End = Math.Max(_nodes[at].End, node.End) };
            return key;
        }

        return _parts[(node.Id, node.Kind, node.Parent)] = Add(node);
    }

    /// <summary>The node of <paramref name="key"/>, as added.</summary>
    public ExtractNode Node(QualifiedName key) => _nodes[IndexOf(key)];

    /// <summary>
    /// Changes the node of <paramref name="key"/> to what <paramref name="change"/> makes of it - what the file says of a
    /// declaration after it, as a JavaScript module's <c>export { a }</c> does - its key and the id it would take kept.
    /// </summary>
    public void Change(QualifiedName key, Func<ExtractNode, ExtractNode> change)
    {
        var at = IndexOf(key);
        _nodes[at] = change(_nodes[at]) with { Id = key, Parent = _nodes[at].Parent };
    }

    /// <summary>Declares the scope <paramref name="name"/>, once: its first declaration says whether it is open and what holds it.</summary>
    public void Scope(QualifiedName name, bool open, QualifiedName? parent) => _scopes.TryAdd(name, new ExtractScope(name, open) { Parent = parent });

    /// <summary>Adds an import, in the order the file makes it.</summary>
    public void Import(ExtractImport import) => _imports.Add(import);

    /// <summary>
    /// Adds a reference made from the node of the key <paramref name="from"/>; answers its place among the file's
    /// references - what a reference made for the next name of a chain links its qualifier to
    /// (<see cref="ExtractQualifier.Link"/>) - or -1 where it names nothing, as a blank text does, and is not added. A
    /// <paramref name="probe"/> asks whether a declaration is there (<see cref="ExtractReference.Probe"/>): where none is, no
    /// doubt is counted. One added while <see cref="Around"/> is set is made around its node
    /// (<see cref="ExtractReference.Around"/>). Where the name it names begins in the file's text is <paramref name="at"/>
    /// (<see cref="ExtractReference.At"/>), null where its reader says none.
    /// </summary>
    public int Reference(QualifiedName from, string kind, string name, int line, int? arity = null, ExtractQualifier? qualifier = null, bool probe = false, long? at = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return -1;
        }

        _references.Add(new ExtractReference(from, kind, name, line) { Arity = arity, Qualifier = qualifier, Probe = probe, Around = Around, At = (int?)at });
        _stood.Add(at ?? Here);
        return _references.Count - 1;
    }

    /// <summary>The variables of the file a function gives a value by a name its reader makes no reference of, as Python's under a <c>global</c>, with where that stands.</summary>
    private readonly List<(QualifiedName From, string Name, long At)> _givenBy = [];

    /// <summary>Each call that registers a test or a group, from its first character to its last, and whether it is a group's.</summary>
    private readonly List<(long Start, long End, bool Group)> _registered = [];

    /// <summary>Where the code under way stood as each reference was made (<see cref="Here"/>).</summary>
    private readonly List<long> _stood = [];

    /// <summary>Where the code a reader reads stands: the token it is at, which the references made there are of.</summary>
    public long Here { get; set; }

    /// <summary>The statements of the file, as its reader tells them of its text, by the calls that register tests and groups, and by whether a name alone is one the repository gives it.</summary>
    public Func<IReadOnlyList<(long Start, long End, bool Group)>, Func<string, bool>, ScanSteps>? Steps { get; set; }

    /// <summary>What the variables of the file are made of as it is loaded: the variable, and where a part of what gives it a value stands.</summary>
    private readonly List<(QualifiedName Variable, long Start, long End)> _made = [];

    /// <summary>
    /// For each of <paramref name="places"/>, in order, that stands in what a variable of the file is made of as it is loaded, those
    /// variables, by id, once the extract is built (<see cref="Build"/>).
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<QualifiedName>> MadeAt(IReadOnlyList<long> places)
    {
        var variables = new Dictionary<long, HashSet<QualifiedName>>();

        foreach (var (variable, start, end) in _made)
        {
            for (var at = First(places, start); at < places.Count && places[at] < end; at++)
            {
                Work.Step();
                (variables.TryGetValue(places[at], out var all) ? all : variables[places[at]] = []).Add(IdOf(variable));
            }
        }

        return variables.ToDictionary(place => place.Key, place => (IReadOnlyList<QualifiedName>)[.. place.Value]);
    }

    /// <summary>The first of <paramref name="places"/>, which stand in order, at <paramref name="start"/> or past it, by its index; how many there are where none is.</summary>
    private static int First(IReadOnlyList<long> places, long start)
    {
        var (low, high) = (0, places.Count);

        while (low < high)
        {
            Work.Step();
            var middle = (low + high) / 2;
            (low, high) = places[middle] < start ? (middle + 1, high) : (low, middle);
        }

        return low;
    }

    /// <summary>Where the names stand that a reference surely gives a value (<see cref="ExtractReference.Gives"/>).</summary>
    public IReadOnlySet<long> GivenAt => _givenAt;

    private readonly HashSet<long> _givenAt = [];

    /// <summary>Notes that the code of the node of <paramref name="from"/> gives the variable <paramref name="name"/> of the file a value at the character <paramref name="at"/>, where its reader makes no reference of it.</summary>
    public void GivenBy(QualifiedName from, string name, long at) => _givenBy.Add((from, name, at));

    /// <summary>
    /// Notes the call, from the character <paramref name="start"/> to <paramref name="end"/>, that registers a test, whose functions
    /// run later, or a <paramref name="group"/>, whose function runs as the file is loaded.
    /// </summary>
    public void Registers(long start, long end, bool group) => _registered.Add((start, end, group));

    /// <summary>
    /// Gives each node what its own code does of what the file declares (<see cref="ExtractNode.AtLoad"/>), each reference that
    /// gives a value that it does, and each variable of the file what such code makes it of, now that all of the file is known:
    /// nothing in a file with no test, which none of it is asked of.
    /// </summary>
    private void GiveLoads()
    {
        if (_references.Count == 0 || Steps is null || !_nodes.Any(node => node.Test || node.TestByType))
        {
            return;
        }

        var steps = Steps(_registered, Shown);

        foreach (var (at, place) in _stood.Index())
        {
            if (_references[at].Kind == CodeEdgeKinds.Uses && steps.Gives(place) is true)
            {
                _references[at] = _references[at] with { Gives = true };
                _givenAt.Add(place);
            }
        }

        if (!_nodes.Any(IsLoaded))
        {
            return;
        }

        var members = new ExtractMembers(_nodes, _references);
        var does = Does(steps, members);
        var loaded = Loaded(does, members);
        var calls = does.Where(one => one.Does.Said is null && loaded.Contains(one.From)).ToLookup(one => MemberOf(one.Does));
        var order = _stood.Index().OrderBy(one => one.Item).ToList();
        (IReadOnlyList<int>, IReadOnlyList<long>) stands = ([.. order.Select(one => one.Index)], [.. order.Select(one => one.Item)]);

        // What one variable is made of is told once, however many statements give it a value.
        var made = does.Where(one => one.Does.Said is not null && loaded.Contains(one.From))
            .GroupBy(one => MemberOf(one.Does))
            .ToDictionary(variable => variable.Key, variable => MadeOf(variable.Key, (members[variable.Key].FirstOrDefault(IsKept) ?? members[variable.Key].First()).Id, [.. variable]));

        foreach (var node in does.GroupBy(one => one.From))
        {
            IReadOnlyList<ExtractLoaded> all = [.. node.Select(one => one.Does.Said is null ? one.Does : one.Does with
            {
                Said = steps.Said(one.At),
                Of = loaded.Contains(one.From) ? made[MemberOf(one.Does)] : null,
            }).Distinct()];
            Change(node.Key, each => each with { AtLoad = all });
        }

        // A variable is made of the statements that give it a value as the file is loaded, of all that has a say in them
        // (ScanSteps.Of), and, where one is a function's, of what each call of that at load gives it.
        string? MadeOf(ExtractMember member, QualifiedName variable, IReadOnlyList<(QualifiedName From, ExtractLoaded Does, long At)> gives)
        {
            var through = new HashSet<ExtractMember>();
            var places = gives.Select(one => one.At).ToList();
            var from = new Queue<QualifiedName>(gives.Select(one => one.From).Distinct());

            while (from.TryDequeue(out var holder))
            {
                Work.Step();

                if (IsLoaded(Node(holder)) || !through.Add(members.Of(Node(holder))))
                {
                    continue;
                }

                foreach (var call in calls[members.Of(Node(holder))])
                {
                    Work.Step();
                    places.Add(call.At);
                    from.Enqueue(call.From);
                }
            }

            var parts = steps.Of(places);
            var told = new HashSet<int>();

            foreach (var (start, end) in parts.SelectMany(steps.Places))
            {
                _made.Add((variable, start, end));

                foreach (var reference in Standing(stands, start, end))
                {
                    if (_references[reference] is { Kind: CodeEdgeKinds.Calls or CodeEdgeKinds.Uses or CodeEdgeKinds.Instantiates or CodeEdgeKinds.References } its
                        && its.From != variable && !its.Gives && !members.Of(its).Any(named => named == member || through.Contains(named)) && told.Add(reference))
                    {
                        _references.Add(its with { From = variable, Gives = false });
                    }
                }
            }

            var said = gives.Select(one => steps.Said(one.At)).ToHashSet(StringComparer.Ordinal);
            var others = string.Join('\n', parts.Select(steps.Text).Where(text => text.Length > 0 && !said.Contains(text)).Distinct(StringComparer.Ordinal));
            return others.Length == 0 ? null : FileContentHash.HalfOf(FileContentHash.OfText(others));
        }
    }

    /// <summary>The nodes whose own code runs as the file is loaded: each group and each type, and each function of the file any of those calls.</summary>
    private HashSet<QualifiedName> Loaded(IReadOnlyList<(QualifiedName From, ExtractLoaded Does, long At)> does, ExtractMembers members)
    {
        var calls = does.Where(one => one.Does.Said is null).ToLookup(one => one.From, one => MemberOf(one.Does));
        var loaded = does.Select(one => one.From).Where(from => IsLoaded(Node(from))).ToHashSet();
        var open = new Queue<QualifiedName>(loaded);
        var called = new HashSet<ExtractMember>();

        while (open.TryDequeue(out var from))
        {
            foreach (var function in calls[from].Where(called.Add).SelectMany(name => members[name]).Select(node => node.Id).Where(loaded.Add))
            {
                Work.Step();
                open.Enqueue(function);
            }
        }

        return loaded;
    }

    /// <summary>Whether the code of <paramref name="node"/> runs as its file is loaded: a group's of tests, or a type's body's, where the language runs that then (<see cref="BodiesRun"/>).</summary>
    private bool IsLoaded(ExtractNode node) => node is { Test: true, SubKind: "testGroup" } || (BodiesRun && node.Kind == CodeNodeKinds.Type);

    /// <summary>Whether a type's body runs as its file is loaded, as JavaScript's and Python's do.</summary>
    public bool BodiesRun { get; set; }

    /// <summary>The references that stand from <paramref name="start"/> to before <paramref name="end"/>, of <paramref name="stands"/>, in the order they stand.</summary>
    private static IEnumerable<int> Standing((IReadOnlyList<int> References, IReadOnlyList<long> Places) stands, long start, long end)
    {
        for (var at = First(stands.Places, start); at < stands.Places.Count && stands.Places[at] < end; at++)
        {
            Work.Step();
            yield return stands.References[at];
        }
    }

    /// <summary>
    /// What the code of each node that may run as the file is loaded does of what the file declares, in the order it is written, with
    /// where: each variable it may give a value, by any shape that is not surely a read (<see cref="ScanSteps.Gives(long)"/>), and each
    /// function it calls, or names and so may have called. None of what a test or a hook runs, which runs later.
    /// </summary>
    private List<(QualifiedName From, ExtractLoaded Does, long At)> Does(ScanSteps steps, ExtractMembers members)
    {
        var does = _givenBy.Select(given => (From: HolderOf(given.From), Does: new ExtractLoaded(given.Name, string.Empty), given.At)).ToList();

        foreach (var (at, place) in _stood.Index())
        {
            Work.Step();
            var its = _references[at];

            if (its.From == _top || its.Kind is not (CodeEdgeKinds.Calls or CodeEdgeKinds.Uses or CodeEdgeKinds.Instantiates) || steps.RunsLater(place))
            {
                continue;
            }

            var gives = its.Kind == CodeEdgeKinds.Uses && steps.Gives(place) is not null;

            foreach (var member in members.Of(its).Concat(members.Through(its, steps.Through(place)) is { } reached ? [reached] : []))
            {
                Work.Step();

                var holder = Node(HolderOf(its.From));

                // What a type's body gives the type itself changes with the type.
                if (gives && members[member].Any(IsKept) && !(holder.Kind == CodeNodeKinds.Type && ExtractMembers.Own(holder.Qualified) == member.On))
                {
                    does.Add((holder.Id, new ExtractLoaded(member.Name, string.Empty) { On = member.On }, place));
                }

                // A variable may hold a function, or an object with some: what is written of it may run then.
                does.Add((holder.Id, new ExtractLoaded(member.Name) { On = member.On }, place));
            }
        }

        var doing = does.Where(one => one.Does.Said is not null).Select(one => one.From).ToHashSet();

        // What the file's top does is a change of the file itself, and a variable whose own code does nothing is only named.
        return [.. does.Where(one => one.From != _top && Node(one.From) is var node && (IsLoaded(node) || node is { Kind: CodeNodeKinds.Member, Test: false, Top: false })
            && members[MemberOf(one.Does)].Any(member => one.Does.Said is not null || !ExtractMembers.IsVariable(member) || doing.Contains(member.Id))).Distinct().OrderBy(one => one.At)];
    }

    private static ExtractMember MemberOf(ExtractLoaded does) => new(does.On, does.Name);

    /// <summary>The node whose code the code of <paramref name="from"/> runs with: the group a test is registered in, by what stands beside its functions, and the type whose body gives a member its value.</summary>
    private QualifiedName HolderOf(QualifiedName from)
        => (_givers ??= Givers()).TryGetValue(from, out var giver) ? giver : Node(from) is { Parent: { } parent } node && (node is { Test: true, SubKind: not "testGroup" } ? Node(parent) is { Test: true, SubKind: "testGroup" } : node.Kind == CodeNodeKinds.Member && !node.Test && ExtractMembers.IsVariable(node) && Node(parent).Kind == CodeNodeKinds.Type)
            ? parent : from;

    /// <summary>Whether <paramref name="node"/> holds a value the file's code finds there again by its name: a variable of the file's, or a type's own; a value's own is found through what holds that, which what changes it is made on.</summary>
    private bool IsKept(ExtractNode node)
        => ExtractMembers.IsVariable(node) && (StaticsUnmarked || node.Parent is not { } parent || Node(parent).Kind != CodeNodeKinds.Type || node.Modifiers.Any(modifier => modifier is CodeModifiers.Static or CodeModifiers.Constant));

    /// <summary>Whether the language's own reader does not say which members are a type's own, as Python's does not (<see cref="CodeModifiers.Static"/>).</summary>
    public bool StaticsUnmarked { get; set; }

    /// <summary>The function each member of a type is first given a value in, where one of the type's is that: Python's <c>self.at = make()</c>.</summary>
    private Dictionary<QualifiedName, QualifiedName>? _givers;

    private Dictionary<QualifiedName, QualifiedName> Givers()
    {
        var givers = new Dictionary<QualifiedName, QualifiedName>();

        foreach (var type in Work.Each(_nodes).Where(node => node.Kind == CodeNodeKinds.Member && node.Parent is { } parent && Node(parent).Kind == CodeNodeKinds.Type).GroupBy(node => node.Parent!))
        {
            ExtractNode? function = null;

            foreach (var member in type.OrderBy(node => node.Start))
            {
                Work.Step();

                if (!ExtractMembers.IsVariable(member))
                {
                    function = member;
                }
                else if (function is not null && member.Start > function.Start && member.Start <= function.End)
                {
                    givers[member.Id] = function.Id;
                }
            }
        }

        return givers;
    }

    /// <summary>Whether the repository gives the file what it calls <paramref name="name"/>: it declares it, or imports it of a file.</summary>
    private bool Shown(string name)
        => (_shown ??= [.. _nodes.Select(node => node.Name), .. _imports.Where(import => import.Form is CodeImportForms.Relative or CodeImportForms.Own).SelectMany(import => import.Show ?? [])]).Contains(name);

    private HashSet<string>? _shown;

    /// <summary>The reference at <paramref name="at"/>, as added (<see cref="Reference"/>).</summary>
    public ExtractReference ReferenceAt(int at) => _references[at];

    /// <summary>
    /// Marks <paramref name="line"/> dynamic, with why, of the <paramref name="kind"/> its implementation's help tells the limit that
    /// says it by (<see cref="CodeGraphLimit.Signs"/>), so an answer says of the file that limit in full:
    /// <paramref name="unread"/> where code there is no part of the extract (<see cref="ExtractDynamic.Unread"/>).
    /// </summary>
    public void Dynamic(int line, string why, string kind, bool unread = false)
        => _dynamic.Add(new ExtractDynamic(line, why, kind) { Unread = unread });

    /// <summary>Adds <paramref name="mark"/>, whose node is named by its key.</summary>
    public void Dynamic(ExtractDynamic mark) => _dynamic.Add(mark);

    /// <summary>The nodes added so far, each by its key, in the order they were.</summary>
    public IReadOnlyList<ExtractNode> Nodes => _nodes;

    /// <summary>The extract, every node given its id: those with a body first, in the order they were added, then those without.</summary>
    public FileExtract Build()
    {
        GiveLoads();
        var ids = new ExtractIds();
        var given = _given = [];

        foreach (var prototypes in (bool[])[false, true])
        {
            for (var at = 0; at < _nodes.Count; at++)
            {
                if (_nodes[at].Prototype == prototypes)
                {
                    given[_nodes[at].Id] = ids.Next(_wanted[at]);
                }
            }
        }

        return new FileExtract([.. _nodes.Select(node => node.Id == _top ? node with { Top = true } : node)])
        {
            Scopes = [.. _scopes.Values],
            Imports = _imports,
            References = _references,
            Generated = Generated,
            Dynamic = _dynamic,
            Literals = _literals.Kept(from => from ?? _top),
            Paths = _paths.Count > 0 ? [.. _paths.Select(path => path with { Node = path.Node ?? _top })] : null,
            BuiltInCalls = _builtIn.Count > 0 ? [.. _builtIn.Select(call => call with { Node = call.Node ?? _top }).OrderBy(call => call.Line).ThenBy(call => call.Name, StringComparer.Ordinal)] : null,
            Published = Published,
            BoundWithin = BoundWithin,
            FolderUnit = FolderUnit,
            PublishesTaken = PublishesTaken,
            LoadRoots = LoadRoots,
        }.Renamed(key => given[key]) with
        {
            CodeOrders = _orders.Count > 0 ? [.. _orders.Select(order => new CodeOrder(given[order.Key.Type], string.Empty, order.Key.Part, [.. order.Value.Select(member => (given[member].Whole(), true))]))] : null,
        };
    }

    /// <summary>Says that <paramref name="member"/> stands next, in the order the text writes them, among the members of <paramref name="type"/> whose order is code (<see cref="CodeOrder"/>).</summary>
    /// <param name="type">The type, by its key.</param>
    /// <param name="part">What their order is of.</param>
    /// <param name="member">The member, by its key; null where the type is said to have such an order before any is read, so one of none is told from none.</param>
    public void Ordered(QualifiedName type, char part, QualifiedName? member = null)
    {
        if (!_orders.TryGetValue((type, part), out var members))
        {
            _orders[(type, part)] = members = [];
        }

        if (member is not null)
        {
            members.Add(member);
        }
    }

    private readonly Dictionary<(QualifiedName Type, char Part), List<QualifiedName>> _orders = [];

    private static int IndexOf(QualifiedName key) => int.Parse(key.Whole().AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
}

/// <summary>Where a node stands in its file's text (<see cref="ScanExtract.Place"/>).</summary>
/// <param name="Node">The node, by its key while the file is read.</param>
/// <param name="At">Where a compiler says it is declared: its name, or the declaration where it has none.</param>
/// <param name="Start">Where the code it holds begins.</param>
/// <param name="End">Where that ends; where it begins, of a node that holds none.</param>
internal sealed record ScanPlace(QualifiedName Node, long At, long Start, long End);
