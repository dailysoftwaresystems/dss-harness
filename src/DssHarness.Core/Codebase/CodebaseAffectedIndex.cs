using System.Collections.Frozen;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What the walk of what changes affect (<see cref="CodebaseAffected"/>) asks of a view besides its edges: which tests a
/// type runs and which types run a test, what is declared in what, the projects and the tests of a folder, and which edges
/// are references bound to one declaration (<see cref="Sure"/>). Each is made once a view, the first time it
/// is asked for, in one pass over the view's nodes and extracts - each node, file and mark it goes through a counted step
/// (<see cref="Work"/>) - and knows no language: it reads the marks each implementation makes (<see cref="ExtractNode"/>)
/// and nothing else of them.
/// </summary>
internal sealed class CodebaseAffectedIndex
{
    /// <summary>What is built on a type and given its members: what inherits it or mixes it in.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Derived = GraphRelations.Edges(GraphRelations.Derived);

    /// <summary>What gives a type the members of another: what it inherits and what it mixes in.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Given = [(GraphSide.Out, CodeEdgeKinds.Inherits), (GraphSide.Out, CodeEdgeKinds.MixesIn)];

    /// <summary>What a declaration declares itself.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Held = [(GraphSide.Out, CodeEdgeKinds.Contains)];

    /// <summary>What takes a file in.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Takers = [(GraphSide.In, CodeEdgeKinds.Includes)];

    /// <summary>What calls, uses or names a declaration: what a function that makes tests for its caller may be run from.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Calling =
        [.. new[] { GraphRelations.Callers, GraphRelations.Users, GraphRelations.References }.SelectMany(GraphRelations.Edges).Distinct()];

    /// <summary>What a declaration calls, uses or names: those of <see cref="Calling"/> the other way.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Called = [.. Calling.Select(edge => (edge.Side == GraphSide.In ? GraphSide.Out : GraphSide.In, edge.Kind))];

    /// <summary>What a member overrides.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Overridden = GraphRelations.Edges(GraphRelations.Overrides);

    /// <summary>What imports a file.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Importers = [(GraphSide.In, CodeEdgeKinds.Imports)];

    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Imported = [(GraphSide.Out, CodeEdgeKinds.Imports)];

    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> BuiltBy = [(GraphSide.In, CodeEdgeKinds.ProjectReference)];

    private readonly CodebaseGraphQueries _queries;
    private readonly ConcurrentDictionary<string, bool> _code = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<(string Folder, string Id)>> _above = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Folders> _byLanguage = new(StringComparer.Ordinal);

    /// <summary>Of each kind of project, the files with tests of a language it builds by standing above them (<see cref="TestsBuiltUnder"/>).</summary>
    private readonly ConcurrentDictionary<string, Folders> _builtBy = new(StringComparer.Ordinal);

    /// <summary>What of the code below each project file its items make its own (<see cref="CodeOf"/>), read once; none where they say all of it is.</summary>
    private readonly ConcurrentDictionary<string, HeldCode?> _held = new(StringComparer.Ordinal);

    /// <summary>The tests below each project file that says which of the code there is its own, that its code holds, by the file's path (<see cref="TestsHeldBy"/>).</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _heldTests = new(StringComparer.Ordinal);

    /// <summary>Whether each file is built only where what is not seen takes it in (<see cref="IsBuiltUntold"/>), by its path, told once.</summary>
    private readonly ConcurrentDictionary<string, bool> _builtUntold = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ExtractDynamic[]> _unread = new(StringComparer.Ordinal);

    private readonly Dictionary<string, ImmutableSortedSet<string>> _callingFiles = new(StringComparer.Ordinal);
    private readonly Lock _calling = new();
    private readonly Lazy<Dictionary<string, List<string>>> _projects;
    private readonly Lazy<Tests> _tests;
    private readonly Lazy<HashSet<string>> _withTests;
    private readonly Lazy<Folders> _tested;
    private readonly Lazy<HashSet<string>> _making;

    /// <summary>The files that import one that may say which of the code below a project is its own, at any remove (<see cref="CodeSaid"/>).</summary>
    private readonly Lazy<HashSet<string>> _codeSaid;

    /// <summary>What the code of each file leaves unsaid, by its path, read once and only of the files whose code is asked about.</summary>
    private readonly ConcurrentDictionary<string, GraphFileUnsaid> _unsaidOf = new(StringComparer.Ordinal);

    /// <summary>What the code of each file calls otherwise than as the run of an initializer, by its path, read of the few asked about.</summary>
    private readonly ConcurrentDictionary<string, HashSet<(string From, string To)>> _calledIn = new(StringComparer.Ordinal);

    private readonly Lazy<List<(string Path, ExtractDynamic Mark)>> _unbound;

    /// <summary>The types that run the tests of a type, and those of them that are test types.</summary>
    private readonly (Narrowed All, Narrowed TestTypes) _runners;

    /// <summary>The types whose tests a type runs: those that declare one any type runs, and, where it is a test type, those that declare any.</summary>
    private readonly (Narrowed All, Narrowed TestTypes) _declaring;

    /// <summary>The members one overrides that are a test, or are run with what holds them, those between passed over.</summary>
    private readonly Narrowed _marking;

    /// <summary>The index of <paramref name="queries"/>' view.</summary>
    /// <param name="queries">The view.</param>
    public CodebaseAffectedIndex(CodebaseGraphQueries queries)
    {
        ArgumentNullException.ThrowIfNull(queries);

        _queries = queries;
        Definitions = new CodebaseAffectedDefinitions(queries);
        _projects = new(ProjectsByFolder);
        _tests = new(TestsDeclared);
        _runners = (Narrow(Derived, type => !RunsNone(type)), Narrow(Derived, type => !RunsNone(type) && IsTestType(type)));
        _declaring = (Narrow(Given, type => _tests.Value.Of[type].Any(test => !test.ByType)), Narrow(Given, type => _tests.Value.Of.Contains(type)));
        _marking = Narrow(Overridden, member => MarkOf(member) is not null);
        _withTests = new(WithTests);
        _tested = new(() => new Folders(_withTests.Value));
        _codeSaid = new(CodeSaid);
        _making = new(Making);
        _links = new(() => Work.Each(_queries.Files).Where(file => file.Value.State == CodeFileStates.Link).Select(file => (Link: file.Key, To: _queries.Root.LeadsTo(file.Key)))
            .Where(link => link.To is not null && !_queries.Root.Paths.Equals(link.To, link.Link)).ToLookup(link => link.To!, link => link.Link, _queries.Root.Paths));
        _unbound = new(UnboundFiles);
        _unboundNames = new(() => Work.Each(_queries.Answering(GraphFileAnswers.Unbound))
            .SelectMany(path => (_queries.ExtractOf(path)?.Dynamic ?? []).Where(mark => mark.Unbound is not null && mark.Kind != CodeGraphLimit.MetByShape).GroupBy(mark => mark.Unbound!, StringComparer.Ordinal).Select(name => (Name: name.Key, File: (path, name.Count()))))
            .ToLookup(name => name.Name, name => name.File, StringComparer.Ordinal));
        _shapes = new(() => Work.Each(_queries.Answering(GraphFileAnswers.Unbound))
            .SelectMany(path => (_queries.ExtractOf(path)?.Dynamic ?? []).Where(mark => mark is { Kind: CodeGraphLimit.MetByShape, Unbound: not null, Node: not null }).Select(mark => (Key: (mark.Unbound!, _queries.Files[path].Language ?? string.Empty), Id: mark.Node!.Whole())).Distinct())
            .GroupBy(member => member.Key, member => member.Id).ToDictionary(name => name.Key, name => name.ToList()));
        _shaped = new(() => _shapes.Value.Values.SelectMany(name => name).ToHashSet(StringComparer.Ordinal));
        _shaping = Narrow(Overridden, member => _shaped.Value.Contains(member));
        _unseen = new(UnseenByKind);
        _builtOn = new(BuiltOnBeside);
        _lacks = new(() => new CodebaseAffectedLacks(_queries, this, Lacking));
        _ofProject = new(() => Work.Each(_queries.Files.Keys).SelectMany(path => ProjectsOf(path).Select(project => (project, path))).ToLookup(one => one.project, one => one.path, StringComparer.Ordinal));
        _lacking = new(() =>
        [
            .. Work.Each(_queries.Answering(GraphFileAnswers.Lacking))
                .SelectMany(path => _queries.LacksIn(path).Select(lack => (Path: path, Lack: lack)))
                .Concat(UnreadProjects().Select(project => (project.Path, Lack: new ExtractLack(project.Language, $"the graph reads no {project.Language}, so what that code does with what it is given is not told"))))
                .GroupBy(file => file.Lack, file => file.Path)
                .OrderBy(lack => lack.Key.Language, StringComparer.Ordinal)
                .ThenBy(lack => lack.Key.Project, StringComparer.Ordinal)
                .ThenBy(lack => lack.Key.Why, StringComparer.Ordinal)
                .Select(lack => new GraphLacking(lack.Key, [.. lack])),
        ]);
    }

    /// <summary>The definitions of one name that several files each hold, a program's own each.</summary>
    public CodebaseAffectedDefinitions Definitions { get; }

    // ---- What a file is ----

    /// <summary>
    /// Whether the file at <paramref name="path"/> is code: one of a language a project builds
    /// (<see cref="ICodeGraphExtractor.BuiltBy"/>), whatever is in it - a module that only hands on what others export, a
    /// header that only includes others - or one that declares something code may call or make, and not data alone.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool IsCode(string path)
        => _code.GetOrAdd(path, of => ReadersOf(of).Any(reader => reader.BuiltBy is not null)
            || _queries.InFile(of).SelectMany(_queries.PartsOf).Any(part => part.Path == of
                && part.Node.Kind is CodeNodeKinds.Type or CodeNodeKinds.Member
                && !CodeSubKinds.IsData(part.Node.SubKind)));

    /// <summary>
    /// Whether what the file at <paramref name="path"/> imports it only links to (<see cref="ICodeGraphExtractor.LinksAlone"/>):
    /// what reads it reads its own text alone.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool LinksAlone(string path) => ReadersOf(path).Any(reader => reader.LinksAlone);

    /// <summary>Whether what the file at <paramref name="path"/> imports is its importers' too: it exports what it imports, or shares it.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool HandsOn(string path)
        => (_queries.ExtractOf(path)?.Imports ?? []).Any(import => import.Export || import.Reexports || import.Shares);

    /// <summary>
    /// Each file its language's resolver bound to nothing (<see cref="CodeGraphResolverMarks.Unbound"/>), by path in order,
    /// with the first mark that says why: a step each such file, and no other read.
    /// </summary>
    public IReadOnlyList<(string Path, ExtractDynamic Mark)> Unbound => _unbound.Value;

    /// <summary>By its name, how often each file's code writes a name its resolver binds to nothing (<see cref="ExtractDynamic.Unbound"/>): one read of each such file.</summary>
    public ILookup<string, (string Path, int Places)> UnboundNames => _unboundNames.Value;

    private readonly Lazy<ILookup<string, (string Path, int Places)>> _unboundNames;

    /// <summary>Whether the view holds a member of a type a class meets by its shape alone, so that <see cref="ShapesOf"/> may tell any.</summary>
    public bool HasShapes => _shapes.Value.Count > 0;

    /// <summary>By name and language, the members of the types a class meets by its shape alone (<see cref="CodeGraphLimit.MetByShape"/>), by id: one read of each file that marks one.</summary>
    private readonly Lazy<Dictionary<(string Name, string Language), List<string>>> _shapes;

    /// <summary>Those members, by id.</summary>
    private readonly Lazy<HashSet<string>> _shaped;

    /// <summary>Those of them a member overrides, or is.</summary>
    private readonly Narrowed _shaping;

    /// <summary>What <see cref="ShapesOf"/> found, said: the first by its name, and how many more there are of it.</summary>
    internal static string ShapeSaid(string first, int count) => $"'{ReportText.Printable(first)}'{(count > 1 ? $" ({(count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} more of that name)" : string.Empty)}";

    /// <summary>
    /// The members, of the types a class meets by its shape alone, through which the member <paramref name="id"/> names may be reached and
    /// no link says so: the first of its name, and how many there are, each one it overrides left out, for what reaches
    /// those is linked. Of a language that shares names with the member's alone (<see cref="CodeGraphExtractors.Naming"/>). None of what no type holds, nor of such a member itself. Looks at one more than it leaves out, however many there are of the name.
    /// </summary>
    /// <param name="id">A declaration's id, the view's.</param>
    public (string First, int Count)? ShapesOf(string id)
    {
        if (_shapes.Value.Count == 0 || _shaped.Value.Contains(id)
            || _queries.PartsOf(id).FirstOrDefault() is not { Node: { Kind: CodeNodeKinds.Member, Parent: { } parent } node } part
            || _queries.KindOfNode(parent.Whole()) != CodeNodeKinds.Type
            || _queries.Files[part.Path].Language is not { } language)
        {
            return null;
        }

        var named = CodeGraphExtractors.OfThisBuild.Naming(language).Select(of => _shapes.Value.GetValueOrDefault((node.Name, of), [])).Where(of => of.Count > 0).ToList();

        if (named.Count == 0)
        {
            return null;
        }

        var linked = _shaping.From(id).ToHashSet(StringComparer.Ordinal);
        return named.SelectMany(of => of).FirstOrDefault(member => !linked.Contains(member)) is { } first ? (first, named.Sum(of => of.Count) - linked.Count) : null;
    }

    /// <summary>What a language's resolver lacked to bind a project of the view, each once, in order, with the files it left bound to nothing (<see cref="FileExtract.Lack"/>) and the project's own that says so (<see cref="ExtractBuilt.Lack"/>): one look at each such file, and no read of its extract.</summary>
    public IReadOnlyList<GraphLacking> Lacking => _lacking.Value;

    /// <summary>Each file its language's tool failed on alone (<see cref="ExtractDynamic.ToolFailed"/>), by path.</summary>
    public IReadOnlySet<string> Failed => _failed ??= Unbound.Where(file => file.Mark.ToolFailed).Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

    private IReadOnlySet<string>? _failed;

    private readonly Lazy<IReadOnlyList<GraphLacking>> _lacking;

    /// <summary>
    /// Each project file of the view that builds code no implementation reads, by path in order, with the language (<see cref="ICodeGraphExtractor.UnreadLanguageOf"/>): what a language's
    /// resolver lacks, no resolver is there to lack, so its project is taken whole alike.
    /// </summary>
    private IEnumerable<(string Path, string Language)> UnreadProjects()
        => Work.Each(_queries.NodesOf(CodeNodeKinds.Project)).SelectMany(_queries.PartsOf).Select(part => part.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(path => (Path: path, Language: UnreadLanguageOf(path)!)).Where(project => project.Language is not null);

    /// <summary>The language of the code the project file at <paramref name="path"/> builds, where no implementation reads it (<see cref="ICodeGraphExtractor.UnreadLanguageOf"/>); null for any other file.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public string? UnreadLanguageOf(string path) => ReadersOf(path).Select(reader => reader.UnreadLanguageOf(path)).FirstOrDefault(language => language is not null);

    /// <summary>
    /// Whether a change of the file at <paramref name="path"/>, which is of the project <paramref name="id"/> (<see cref="ProjectsOf(string)"/>), may change what the project's code does. Of a project
    /// whose code no implementation reads, only one of its project files, one an item of it takes in, and one of a kind it is built of by where it stands
    /// (<see cref="ICodeGraphExtractor.UnreadFilesOf"/>): that any other stands below it says nothing of it, and a project read by none is so always. Of any other project, each.
    /// </summary>
    /// <param name="id">A project's id, the view's.</param>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public bool MayBuildOf(string id, string path)
    {
        var files = _queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal).ToList();

        return !files.Exists(file => UnreadLanguageOf(file) is not null)
            || files.Contains(path, StringComparer.Ordinal)
            || files.SelectMany(file => ReadersOf(file).SelectMany(reader => reader.UnreadFilesOf(file))).Any(ending => path.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            || Takes(path).Contains(id, StringComparer.Ordinal);
    }

    private List<(string Path, ExtractDynamic Mark)> UnboundFiles()
        =>
        [
            .. Work.Each(_queries.Answering(GraphFileAnswers.Unbound))
                .Select(path => (Path: path, Mark: _queries.ExtractOf(path)?.Dynamic.FirstOrDefault(mark => mark.Kind == CodeGraphResolverMarks.Unbound)!))
                .Where(file => file.Mark is not null),
        ];

    /// <summary>
    /// What was not read of the file at <paramref name="path"/> (<see cref="ExtractDynamic.Unread"/>) on its lines from
    /// <paramref name="start"/> to <paramref name="end"/>, in order: found by its place among the file's, so
    /// asking it of each of a file's declarations costs what their spans hold, and not what the file does each time.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive, no earlier than <paramref name="start"/>.</param>
    public IReadOnlyList<ExtractDynamic> Unread(string path, int start = 1, int end = int.MaxValue)
    {
        var marks = _unread.GetOrAdd(path, of => [.. Work.Each(_queries.ExtractOf(of)?.Dynamic ?? []).Where(mark => mark.Unread).OrderBy(mark => mark.Line)]);
        var from = Bisect.First(marks.Length, at => marks[at].Line >= start);

        return new ArraySegment<ExtractDynamic>(marks, from, Bisect.First(marks.Length, at => marks[at].Line > end) - from);
    }

    /// <summary>The name of the implementation that made the node <paramref name="id"/>, which its id begins with.</summary>
    /// <param name="id">A declaration's id.</param>
    public static string LanguageOf(string id) => id[..Math.Max(id.IndexOf(':', StringComparison.Ordinal), 0)];

    // ---- Projects whose language's tool was lacking ----

    /// <summary>The projects the view's own lacks left bound to nothing (<see cref="Lacking"/>).</summary>
    public CodebaseAffectedLacks Lacks => _lacks.Value;

    private readonly Lazy<CodebaseAffectedLacks> _lacks;

    /// <summary>Each file of the view a project is built of (<see cref="ProjectsOf(string)"/>), by the project's id: each file's projects asked once.</summary>
    /// <param name="id">A project's id, the view's.</param>
    public IEnumerable<string> FilesOfProject(string id) => _ofProject.Value[id];

    /// <summary>Whether a change of the file at <paramref name="path"/> may be one of what a project's code does: not of a document, whose links lead nowhere from what they name.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public bool IsBuiltOf(string path) => !LinksAlone(path);

    /// <summary>
    /// The projects something says are built on the project <paramref name="id"/>, by id, each once: by a reference a project file writes to it, or to the project of
    /// another kind that holds its files too - an npm package beside a tsconfig (<see cref="Beside"/>); by a dependency a project file
    /// writes by its name in any spelling its tools take for one (<see cref="ProjectKey"/>); by what the build tool resolved
    /// (<see cref="ExtractBuilt.References"/>); by the directory a file it is built with installs it from (<see cref="FileExtract.ProjectsAt"/>); and by code of one of a kind of them that imports a file of it, as its text says. For
    /// running tests alone, never a link.
    /// </summary>
    /// <param name="id">A project's id, the view's.</param>
    public IEnumerable<string> BuiltOn(string id)
    {
        IReadOnlyList<string> its = [id, .. Beside(id)];
        var kinds = its.Select(LanguageOf).ToHashSet(StringComparer.Ordinal);

        return its.SelectMany(project => Sure(project, BuiltBy).Select(step => step.To).Concat(_builtOn.Value[project]))
            .Concat(Work.Each(FilesOfProject(id)).SelectMany(file => _queries.Steps(CodeGraphIds.FileId(file), Importers)).Select(step => CodeGraphIds.PathOf(step.To)).OfType<string>().Where(IsCode).SelectMany(ProjectsOf).Where(project => kinds.Contains(LanguageOf(project))))
            .Where(project => !IsSolution(project) && !its.Contains(project, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// The projects of another kind the files of the project <paramref name="id"/> are of too, by where they stand: of each kind that
    /// builds a language its own does, the nearest at its folder or above it.
    /// </summary>
    private IEnumerable<string> Beside(string id)
        => FoldersOf(id).SelectMany(folder => _above.GetOrAdd(folder, Above)).Select(project => project.Id)
            .Where(project => LanguageOf(project) != LanguageOf(id) && BuildAlike(LanguageOf(project), LanguageOf(id)))
            .Distinct(StringComparer.Ordinal);

    /// <summary>Whether two kinds of project build one language by standing above its files (<see cref="ICodeGraphExtractor.BuiltBy"/>).</summary>
    private static bool BuildAlike(string one, string other)
        => CodeGraphExtractors.OfThisBuild.All.Any(reader => reader.BuiltBy is { } kinds && kinds.Contains(one, StringComparer.Ordinal) && kinds.Contains(other, StringComparer.Ordinal));

    /// <summary>
    /// The projects of <paramref name="kind"/> whose files do not tell the whole of what they are built on, by id: one whose file,
    /// or a file it imports at any remove, says so (<see cref="FileExtract.ProjectsUnseen"/>), is not read whole, names a project by
    /// a value a build computes, or stands beside a file whose code says it (<see cref="ICodeGraphExtractor.ProjectsSaidBeside"/>) - but one whose build tool told it
    /// (<see cref="ExtractBuilt.References"/>). Each may be built on any project of its kind.
    /// </summary>
    /// <param name="kind">The name of the implementation that reads a kind of project.</param>
    public IReadOnlyList<string> Unseen(string kind) => _unseen.Value.GetValueOrDefault(kind) ?? [];

    private Dictionary<string, List<string>> UnseenByKind()
    {
        // A file that is no project, and says that of each project that imports it.
        var said = Walk.Visit(
                Work.Each(_queries.Answering(GraphFileAnswers.ProjectsUnseen)).Where(path => !_queries.IsKeptOut(path) && !_queries.InFile(path).Any(id => _queries.KindOfNode(id) == CodeNodeKinds.Project)).Select(CodeGraphIds.FileId),
                id => id,
                id => Sure(id, Importers).Select(step => step.To),
                comparer: StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        return Work.Each(_projects.Value.Values.SelectMany(ids => ids).Distinct(StringComparer.Ordinal))
            .Where(id => _queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal).Any(path => _queries.ExtractOf(path) is { } extract
                && extract.Built?.References is null
                && (extract.ProjectsUnseen
                    || extract.Dynamic.Any(mark => mark.Unread)
                    || said.Contains(CodeGraphIds.FileId(path))
                    || extract.References.Any(reference => reference.Kind == CodeEdgeKinds.ProjectReference && ProjectKey(LanguageOf(id), reference.Name) is null)
                    || (Kinds.TryGetValue(LanguageOf(id), out var reader) && reader.ProjectsSaidBeside.Any(name => _queries.Files.ContainsKey(CodeGraphIds.In(CodeGraphIds.DirectoryOf(path), name)))))))
            .GroupBy(LanguageOf, StringComparer.Ordinal)
            .ToDictionary(kind => kind.Key, kind => kind.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
    }

    /// <summary>The implementation that reads each kind of project, by its name.</summary>
    private static readonly FrozenDictionary<string, ICodeGraphExtractor> Kinds = CodeGraphExtractors.OfThisBuild.All.ToFrozenDictionary(reader => reader.Language, StringComparer.Ordinal);

    /// <summary>What <paramref name="name"/> names in a project of <paramref name="kind"/>, however it is spelled there (<see cref="ICodeGraphExtractor.ProjectKey"/>); null where a build computes it.</summary>
    private static string? ProjectKey(string kind, string name) => Kinds.TryGetValue(kind, out var reader) ? reader.ProjectKey(name) : name;

    /// <summary>
    /// The projects built on each project, by its id, that no link of the graph says: each its build tool says references it, each of its
    /// kind that names it by another spelling its tools take for the same name (<see cref="ProjectKey"/>), and each of its kind built with a file
    /// that installs it from its directory (<see cref="FileExtract.ProjectsAt"/>).
    /// </summary>
    private ILookup<string, string> BuiltOnBeside()
    {
        var named = _queries.NodesOf(CodeNodeKinds.Project)
            .SelectMany(id => _queries.PartsOf(id).Select(part => (Kind: LanguageOf(id), Key: ProjectKey(LanguageOf(id), part.Node.Name), part.Node.Name, Id: id)))
            .Where(project => project.Key is not null)
            .ToLookup(project => (project.Kind, project.Key), project => (project.Name, project.Id));

        var standing = _queries.NodesOf(CodeNodeKinds.Project)
            .SelectMany(id => _queries.PartsOf(id).Select(part => (Kind: LanguageOf(id), Directory: CodeGraphIds.DirectoryOf(part.Path), Id: id)).Distinct())
            .ToLookup(project => (project.Kind, project.Directory), project => project.Id);
        var installs = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        // The directories a file that is no project, read by the implementation of the project it is built with, installs projects from, each file read once.
        IReadOnlyList<string> Installed(string file, string kind)
        {
            if (_queries.Files.GetValueOrDefault(file)?.Language != kind)
            {
                return [];
            }

            if (!installs.TryGetValue(file, out var directories))
            {
                installs[file] = directories = [.. (_queries.ExtractOf(file)?.ProjectsAt ?? []).Select(written => CodeGraphIds.Beside(file, written)).OfType<string>()];
            }

            return directories;
        }

        // The file, with each it takes in that says such directories, at any remove.
        IEnumerable<string> Installing(string file, string kind)
            => _queries.Files.GetValueOrDefault(file)?.Language != kind || _queries.InFile(file).Any(id => _queries.KindOfNode(id) == CodeNodeKinds.Project) ? []
                : Walk.Visit([file], one => one, one => Sure(CodeGraphIds.FileId(one), Imported).Select(step => CodeGraphIds.PathOf(step.To)).OfType<string>().Where(next => _queries.Files.GetValueOrDefault(next)?.Language == kind), comparer: StringComparer.Ordinal);

        return Work.Each(_queries.NodesOf(CodeNodeKinds.Project))
            .SelectMany(id => _queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal).Select(path => (Id: id, Kind: LanguageOf(id), Path: path, Extract: _queries.ExtractOf(path))))
            .SelectMany(project => (project.Extract?.Built?.References ?? []).SelectMany(_queries.InFile).Where(on => _queries.KindOfNode(on) == CodeNodeKinds.Project)
                .Concat((project.Extract?.References ?? []).Where(reference => reference.Kind == CodeEdgeKinds.ProjectReference && ProjectKey(project.Kind, reference.Name) is not null)
                    .SelectMany(reference => named[(project.Kind, ProjectKey(project.Kind, reference.Name))].Where(on => on.Name != reference.Name).Select(on => on.Id)))
                .Concat(Sure(CodeGraphIds.FileId(project.Path), Imported).Select(step => CodeGraphIds.PathOf(step.To)).OfType<string>()
                    .SelectMany(file => Installing(file, project.Kind)).Distinct(StringComparer.Ordinal).SelectMany(file => Installed(file, project.Kind)).SelectMany(directory => standing[(project.Kind, directory)]))
                .Select(on => (On: on, project.Id)))
            .ToLookup(one => one.On, one => one.Id, StringComparer.Ordinal);
    }

    private readonly Lazy<Dictionary<string, List<string>>> _unseen;
    private readonly Lazy<ILookup<string, string>> _builtOn;
    private readonly Lazy<ILookup<string, string>> _ofProject;

    // ---- Projects and folders ----

    /// <summary>
    /// The projects the file at <paramref name="path"/> is built with, by id: of each kind of project that builds files of
    /// its language (<see cref="ICodeGraphExtractor.BuiltBy"/>) the nearest above it whose code holds it - past one whose
    /// items keep it out (<see cref="FileExtract.Code"/>) - and each project that takes it in, wherever it stands. None where
    /// the graph reads none.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public IReadOnlyList<string> ProjectsOf(string path)
        => [.. Nearest(path, ReadersOf(path)).Concat(Takes(path)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Those of <see cref="ProjectsOf(string)"/> that build a file of its language (<see cref="ICodeGraphExtractor.BuiltBy"/>): none that only takes the file in as data, as a C# project
    /// that embeds a script does, whose own code is bound whether or not the script's is. None of a project's file that was not read: which project it declares is not known, and one that stands above it is another.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public IReadOnlyList<string> BuildersOf(string path)
        => ReadersOf(path) is var readers && !(readers.Count > 0 && readers.All(reader => reader.BuiltBy is null) && IsUnread(path)) ? [.. ProjectsOf(path).Where(project => Builds(readers, LanguageOf(project)))] : [];

    /// <summary>
    /// Of each kind of project that builds files of the language of the file at <paramref name="path"/>, read by
    /// <paramref name="readers"/>, the nearest at or above it whose code holds it (<see cref="Holds"/>): those of the kind in
    /// the nearest folder that holds any, and, where none of them does, those of the kind nearest above that folder - a
    /// step for each folder so gone through.
    /// </summary>
    private IEnumerable<string> Nearest(string path, IReadOnlyList<ICodeGraphExtractor> readers)
    {
        var nearest = _above.GetOrAdd(CodeGraphIds.DirectoryOf(path), Above).Where(project => Builds(readers, LanguageOf(project.Id)));

        foreach (var kind in nearest.GroupBy(project => LanguageOf(project.Id), StringComparer.Ordinal))
        {
            for (List<(string Folder, string Id)> at = [.. kind]; at.Count > 0;)
            {
                Work.Step();

                if (at.Where(project => Holds(project.Id, project.Folder, path, readers)).Select(project => project.Id).ToList() is { Count: > 0 } holding)
                {
                    foreach (var id in holding)
                    {
                        yield return id;
                    }

                    break;
                }

                at = at[0].Folder.Length == 0 ? [] : [.. _above.GetOrAdd(CodeGraphIds.DirectoryOf(at[0].Folder), Above).Where(project => LanguageOf(project.Id) == kind.Key)];
            }
        }
    }

    /// <summary>The projects of a kind that builds its files that stand at or above the file at <paramref name="path"/>, by id, the nearest first, whether or not their code holds it.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IEnumerable<string> ProjectsAbove(string path)
    {
        var readers = ReadersOf(path);

        for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
        {
            Work.Step();

            foreach (var id in (_projects.Value.GetValueOrDefault(folder) ?? []).Where(id => Builds(readers, LanguageOf(id))))
            {
                yield return id;
            }

            if (folder.Length == 0)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// Whether a project of <paramref name="kind"/> builds a file read by <paramref name="readers"/> by standing above it
    /// (<see cref="ICodeGraphExtractor.BuiltBy"/>): one of a language its kind builds, and one read as data or by none.
    /// </summary>
    private static bool Builds(IReadOnlyList<ICodeGraphExtractor> readers, string kind)
        => readers.Count == 0 || readers.Any(reader => reader.BuiltBy is null || reader.BuiltBy.Contains(kind, StringComparer.Ordinal));

    /// <summary>
    /// Whether the project <paramref name="id"/>, declared in <paramref name="folder"/>, holds the file at
    /// <paramref name="path"/> below it, read by <paramref name="readers"/>, by where it stands: where a file that declares it
    /// there says nothing of which of the code below it is its own, or the file is of no language it says so of, or its code
    /// holds the file (<see cref="FileExtract.Code"/>).
    /// </summary>
    private bool Holds(string id, string folder, string path, IReadOnlyList<ICodeGraphExtractor> readers)
        => _queries.PartsOf(id).Select(part => part.Path).Where(file => CodeGraphIds.DirectoryOf(file) == folder).Distinct(StringComparer.Ordinal)
            .Any(file => IsCodeOf(CodeOf(file), folder, path, readers));

    /// <summary>
    /// Whether <paramref name="code"/>, what of the code below <paramref name="folder"/> a project file there makes its
    /// own, holds the file at <paramref name="path"/> below it, read by <paramref name="readers"/>: where it says nothing,
    /// where what it imports may say more (<see cref="HeldCode.Untold"/>), where the file is of no language it says of, and
    /// where it takes the file in.
    /// </summary>
    private static bool IsCodeOf(HeldCode? code, string folder, string path, IReadOnlyList<ICodeGraphExtractor> readers)
        => code is null || code.Untold || IsToldCodeOf(code, folder, path, readers);

    /// <summary>
    /// Whether <paramref name="code"/> holds the file at <paramref name="path"/> below <paramref name="folder"/> by what its
    /// project's own items say, whatever it imports may say more: where the file is of no language it says of, and where it
    /// takes the file in.
    /// </summary>
    private static bool IsToldCodeOf(HeldCode code, string folder, string path, IReadOnlyList<ICodeGraphExtractor> readers)
        => (!code.Alone && !readers.Any(reader => code.Languages.Contains(reader.Language, StringComparer.Ordinal)))
            || code.Holds(folder.Length == 0 ? path : path[(folder.Length + 1)..]);

    /// <summary>
    /// What of the code below it the project file at <paramref name="path"/> makes its own, read once; none where it says nothing
    /// of it. Where what it imports may say more of it than its items do (<see cref="ExtractCode.Untold"/>), or a file it
    /// imports, at any remove, may (<see cref="FileExtract.SaysOfCode"/>, <see cref="CodeSaid"/>), every file below it is its
    /// code (<see cref="HeldCode.Untold"/>), and its items say only which of them they take in themselves - but of a project of code no implementation reads, which
    /// compiles none of what one does, whatever a file it imports adds.
    /// </summary>
    private HeldCode? CodeOf(string path)
        => _held.GetOrAdd(path, of => _queries.ExtractOf(of)?.Code is { } code ? new HeldCode(code, code.Untold || (!code.Alone && UnreadLanguageOf(of) is null && _codeSaid.Value.Contains(CodeGraphIds.FileId(of)))) : null);

    /// <summary>
    /// Whether the file at <paramref name="path"/> is built only where what is not seen takes it in: a project of a kind that
    /// builds its language stands at or above it, no project takes it in by name, and of each such kind the nearest that
    /// holds it does so only as what it imports may say more of its code than its items do (<see cref="HeldCode.Untold"/>),
    /// which leave the file out - or none holds it, each above it leaving it out by its own items, as a test project leaves
    /// out the fixtures below it. A runner's listing then says whether it is built: a test of it no unit holds is built by
    /// none, never a reason to run a leg whole, as a test of one a project's own items hold is. False where no project of
    /// such a kind stands above it - a test built by none the graph sees.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool IsBuiltUntold(string path)
        => _builtUntold.GetOrAdd(path, of =>
        {
            var readers = ReadersOf(of);
            var nearest = Nearest(of, readers).ToList();
            var above = nearest.Count > 0 || _above.GetOrAdd(CodeGraphIds.DirectoryOf(of), Above).Any(project => Builds(readers, LanguageOf(project.Id)));

            return above && !Takes(of).Any() && !nearest.Exists(id => HoldsTold(id, of, readers));
        });

    /// <summary>
    /// Whether a file above the file at <paramref name="path"/> that declares the project <paramref name="id"/> holds it by
    /// what the project's own items say (<see cref="IsToldCodeOf"/>), or says nothing of which of the code below it is its own.
    /// </summary>
    private bool HoldsTold(string id, string path, IReadOnlyList<ICodeGraphExtractor> readers)
        => _queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal)
            .Select(file => (File: file, Folder: CodeGraphIds.DirectoryOf(file)))
            .Where(of => of.Folder.Length == 0 || path.StartsWith(of.Folder + "/", StringComparison.Ordinal))
            .Any(of => CodeOf(of.File) is not { } code || IsToldCodeOf(code, of.Folder, path, readers));

    /// <summary>
    /// The files, by id, that import one that may say which of the code below a project is its own
    /// (<see cref="FileExtract.SaysOfCode"/>), at any remove - found by one walk from those, back along every import, each file
    /// once.
    /// </summary>
    private HashSet<string> CodeSaid()
        => Walk.Visit(
                Work.Each(_queries.Answering(GraphFileAnswers.SaysOfCode)).Where(path => !_queries.IsKeptOut(path)).Select(CodeGraphIds.FileId),
                id => id,
                id => Sure(id, Importers).Select(step => step.To),
                comparer: StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The project <paramref name="id"/>'s own tests by where they stand, by the folder of each file that declares it: every
    /// file with tests below it of a language its kind builds (<see cref="TestsBuiltUnder"/>) - none told here where that
    /// file says nothing of which of the code below it is its own, so a walk goes through them by the folder and the kind,
    /// once for every project of the kind there - or, where it says which (<see cref="FileExtract.Code"/>), those of them its
    /// code holds (<see cref="IsCodeOf"/>), told once a project file, each a counted step.
    /// </summary>
    /// <param name="id">A project's id, the view's.</param>
    public IEnumerable<(string Folder, IReadOnlyList<string>? Held)> TestsHeldBy(string id)
        => _queries.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal)
            .Select(file => (File: file, Folder: CodeGraphIds.DirectoryOf(file), Code: CodeOf(file)))
            .Select(of => (of.Folder, of.Code is { Untold: false } code ? _heldTests.GetOrAdd(of.File, _ => HeldBelow(LanguageOf(id), of.Folder, code)) : null));

    /// <summary>The files with tests below <paramref name="folder"/>, at any depth, of a language a project of <paramref name="kind"/> builds, that <paramref name="code"/> holds, in order.</summary>
    private IReadOnlyList<string> HeldBelow(string kind, string folder, HeldCode code)
    {
        var held = new List<string>();
        var left = new Stack<string>([folder]);

        while (left.TryPop(out var at))
        {
            var (files, folders) = TestsBuiltUnder(kind, at);
            held.AddRange(Work.Each(files).Where(file => IsCodeOf(code, folder, file, ReadersOf(file))));

            foreach (var inner in Work.Each(folders))
            {
                left.Push(inner);
            }
        }

        return [.. held.Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether the project <paramref name="id"/> names only names others, and builds nothing itself.</summary>
    /// <param name="id">A project's id, the view's.</param>
    public bool IsSolution(string id) => _queries.PartsOf(id).Any(part => part.Node.SubKind == CodeSubKinds.Solution);

    /// <summary>The folder of each file that declares the project <paramref name="id"/> names; the tree's root is empty.</summary>
    /// <param name="id">A project's id, the view's.</param>
    public IEnumerable<string> FoldersOf(string id)
        => _queries.PartsOf(id).Select(part => CodeGraphIds.DirectoryOf(part.Path)).Distinct(StringComparer.Ordinal);

    /// <summary>Whether the file at <paramref name="path"/> declares a test in no type, or a type that runs one - a project's, where its own code does (<see cref="GeneratedRunnersOf"/>).</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool HasTests(string path) => _withTests.Value.Contains(path);

    /// <summary>The files with tests directly in <paramref name="folder"/>, and the folders directly in it that hold some at any depth.</summary>
    /// <param name="folder">A folder, relative to the tree with forward separators; empty for its root.</param>
    public (IReadOnlyCollection<string> Files, IReadOnlyCollection<string> Folders) TestsUnder(string folder) => _tested.Value.In(folder);

    /// <summary>
    /// The files with tests directly in <paramref name="folder"/> of a language a project of <paramref name="kind"/> builds by
    /// standing above them (<see cref="ICodeGraphExtractor.BuiltBy"/>), and the folders directly in it that hold some at any
    /// depth: what of the tests below a project of the kind standing there are its own by where they stand.
    /// </summary>
    /// <param name="kind">The name of the implementation that reads a kind of project.</param>
    /// <param name="folder">A folder, relative to the tree with forward separators; empty for its root.</param>
    public (IReadOnlyCollection<string> Files, IReadOnlyCollection<string> Folders) TestsBuiltUnder(string kind, string folder)
        => _builtBy.GetOrAdd(kind, of => new Folders(Work.Each(_withTests.Value).Where(file => Builds(ReadersOf(file), of)))).In(folder);

    /// <summary>The files of <paramref name="language"/> directly in <paramref name="folder"/>, and the folders directly in it that hold some at any depth.</summary>
    /// <param name="language">An implementation's name.</param>
    /// <param name="folder">A folder, relative to the tree with forward separators; empty for its root.</param>
    public (IReadOnlyCollection<string> Files, IReadOnlyCollection<string> Folders) FilesUnder(string language, string folder)
        => _byLanguage.GetOrAdd(language, of => new Folders(Work.Each(_queries.Files).Where(file => file.Value.Language == of).Select(file => file.Key))).In(folder);

    /// <summary>
    /// Whether the node <paramref name="id"/> names, or the file, is of a language whose types are gone as it runs
    /// (<see cref="ICodeGraphExtractor.ErasesTypes"/>), in every file that declares it.
    /// </summary>
    /// <param name="id">A node's id, or a file's.</param>
    public bool ErasesTypes(string id) => FilesDeclaring(id) is { Count: > 0 } paths && paths.All(path => _erases.GetOrAdd(path, of => ReadersOf(of) is { Count: > 0 } readers && readers.All(reader => reader.ErasesTypes)));

    /// <summary>Whether the node <paramref name="id"/> names, or the file, is of a language whose compiler makes code of the types it is given (<see cref="ICodeGraphExtractor.CompilesTypes"/>), in any file that declares it.</summary>
    /// <param name="id">A node's id, or a file's.</param>
    public bool CompilesTypes(string id) => FilesDeclaring(id).Any(path => ReadersOf(path).Any(reader => reader.CompilesTypes));

    private List<string> FilesDeclaring(string id) => CodeGraphIds.PathOf(id) is { } file ? [file] : [.. _queries.PartsOf(id).Select(part => part.Path)];

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _erases = new(StringComparer.Ordinal);

    /// <summary>The implementation that read the file at <paramref name="path"/>; of one the view does not hold, or holds unread, each that may read its name.</summary>
    internal IReadOnlyList<ICodeGraphExtractor> ReadersOf(string path)
        => _queries.Files.GetValueOrDefault(path)?.Language is { } language
            ? [.. CodeGraphExtractors.OfThisBuild.All.Where(extractor => extractor.Language == language)]
            : [.. CodeGraphExtractors.OfThisBuild.ClaimantsOf(path).Select(claimed => claimed.Extractor)];

    /// <summary>
    /// Whether the view holds the file at <paramref name="path"/> and nothing of what is in it, though code may be: one it could not read, whatever stopped it, a link it does not follow, or one whose kept extract does
    /// not read back, and generated code it is told to keep out, which a build compiles all the same. Not a binary file.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal bool IsUnread(string path)
        => _queries.Files.TryGetValue(path, out var entry)
            && (CodeFileStates.Declares(entry.State) ? _queries.IsUnheld(path) || _queries.ExtractOf(path) is null : entry.State != CodeFileStates.Binary);

    /// <summary>
    /// The languages the file at <paramref name="path"/> may be code of, by their implementations' names: of a project's file, each whose code such a project builds (<see cref="ICodeGraphExtractor.BuiltBy"/>); none of a
    /// file of no code.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    internal IReadOnlyList<string> LanguagesOf(string path)
        => ReadersOf(path) is var readers && readers.Where(reader => reader.BuiltBy is not null).Select(reader => reader.Language).ToList() is { Count: > 0 } code ? code
            : [.. CodeGraphExtractors.OfThisBuild.All.Where(of => readers.Any(reader => of.BuiltBy?.Contains(reader.Language, StringComparer.Ordinal) == true)).Select(of => of.Language)];

    /// <summary>
    /// The languages of what a change of <paramref name="path"/>, which could not be read, may be a change of: its own (<see cref="LanguagesOf(string)"/>); of a link whose name says none those of the file it leads to, else, as of a submodule, those of the projects it stands in, which build what is below it.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="below">Whether what the change moved or took away there stood for what is below it (<see cref="GraphAffectedDoubt.Below"/>).</param>
    internal IReadOnlyList<string> LanguagesOf(string path, bool below)
    {
        var own = LanguagesOf(path);
        var entry = _queries.Files.GetValueOrDefault(path);

        if (own.Count > 0 || ReadersOf(path).Count > 0 || !(below || entry is { State: CodeFileStates.Link }))
        {
            return own;
        }

        if (entry is { State: CodeFileStates.Link } && _queries.Root.LeadsTo(path) is { } file && _queries.Files.ContainsKey(file))
        {
            return LanguagesOf(file);
        }

        var kinds = BuildersOf(path).Select(LanguageOf).ToHashSet(StringComparer.Ordinal);
        return [.. CodeGraphExtractors.OfThisBuild.All.Where(of => of.BuiltBy?.Any(kinds.Contains) == true).Select(of => of.Language)];
    }

    private readonly Lazy<ILookup<string, string>> _links;

    /// <summary>
    /// Every other path of the tree that leads to the file at <paramref name="path"/>, through a link the view holds at the file or at a folder it stands in, and through a link that leads to that link in turn: each link is gone
    /// through once, so two that lead round to each other end.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    internal IReadOnlyList<string> PathsTo(string path)
    {
        if (_links.Value.Count == 0)
        {
            return [];
        }

        var through = new HashSet<string>(StringComparer.Ordinal);
        var paths = new List<string> { path };

        for (var next = 0; next < paths.Count; next++)
        {
            var at = paths[next];

            for (var place = at; ; place = CodeGraphIds.DirectoryOf(place))
            {
                foreach (var link in Work.Each(_links.Value[place]).Where(through.Add))
                {
                    paths.Add(place.Length == 0 ? $"{link}/{at}" : link + at[place.Length..]);
                }

                if (place.Length == 0)
                {
                    break;
                }
            }
        }

        return [.. paths.Skip(1)];
    }

    private IEnumerable<string> Takes(string path)
        => _queries.Steps(CodeGraphIds.FileId(path), Takers).Select(step => step.To).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Project);

    /// <summary>Of each kind of project, the nearest in <paramref name="folder"/> or above it, with the folder it stands in: every one of that kind in the nearest folder that holds any.</summary>
    private IReadOnlyList<(string Folder, string Id)> Above(string folder)
    {
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        var above = new List<(string Folder, string Id)>();

        for (var at = folder; ; at = CodeGraphIds.DirectoryOf(at))
        {
            Work.Step();

            // Every project of a kind there, and none of that kind further up.
            var found = (_projects.Value.GetValueOrDefault(at) ?? []).Where(id => !kinds.Contains(LanguageOf(id))).ToList();
            above.AddRange(found.Select(id => (at, id)));
            kinds.UnionWith(found.Select(LanguageOf));

            if (at.Length == 0)
            {
                return above;
            }
        }
    }

    /// <summary>Each project that builds something, rather than only naming others, by the folder of each file that declares it.</summary>
    private Dictionary<string, List<string>> ProjectsByFolder()
        => Work.Each(_queries.NodesOf(CodeNodeKinds.Project))
            .Where(id => !IsSolution(id))
            .SelectMany(id => FoldersOf(id).Select(folder => (Folder: folder, Id: id)))
            .GroupBy(project => project.Folder, StringComparer.Ordinal)
            .ToDictionary(folder => folder.Key, folder => folder.Select(project => project.Id).Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

    // ---- What is declared in what ----

    /// <summary>
    /// The type or the member - a group of tests, a function - that <paramref name="node"/> is declared in, by id: what its
    /// file nests it in, else the type whose scope it is declared in from outside, as a C++ method's definition is. Null
    /// where it is declared in neither.
    /// </summary>
    /// <param name="node">A declaration, as a file's extract holds it.</param>
    public string? Holder(ExtractNode node)
    {
        if (node.Parent?.Whole() is { } parent)
        {
            return _queries.KindOfNode(parent) is CodeNodeKinds.Type or CodeNodeKinds.Member ? parent : null;
        }

        if (node is not { Kind: CodeNodeKinds.Member, Scope: { } scope })
        {
            return null;
        }

        var language = LanguageOf(node.Id.Whole());

        return _queries.QualifiedAs(scope.Whole()).FirstOrDefault(id => _queries.KindOfNode(id) == CodeNodeKinds.Type && LanguageOf(id) == language);
    }

    /// <summary>What the declaration <paramref name="id"/> names declares itself, by id.</summary>
    /// <param name="id">A declaration's id, the view's.</param>
    public IEnumerable<string> HeldBy(string id) => Sure(id, Held).Select(step => step.To);

    /// <summary>
    /// What <paramref name="changes"/> may have changed, by id, each once: the declaration one names, or its file and all
    /// that declares a part of, with everything declared in those - but a namespace, which holds what other files declare.
    /// </summary>
    /// <param name="changes">Changes, of what the view holds or not.</param>
    public IEnumerable<string> ChangedBy(IEnumerable<GraphAffecting> changes)
        => Walk.Visit(
            Own(changes.SelectMany(change => change.Id is { } id ? [id] : _queries.InFile(change.Path))),
            changed => changed,
            changed => Own(HeldBy(changed)),
            comparer: StringComparer.Ordinal);

    /// <summary>
    /// What the file at <paramref name="path"/> declares, or declares a part of, by id, each once - but a namespace, which
    /// holds what other files declare, and the file itself: each a change of the file may have changed. None where the view
    /// holds no such file.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IEnumerable<string> DeclaredIn(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var file = CodeGraphIds.FileId(path);

        return Own(_queries.InFile(path)).Where(id => id != file).Distinct(StringComparer.Ordinal);
    }

    /// <summary>Those of <paramref name="ids"/> that are no namespace: a namespace holds what other files declare too.</summary>
    private IEnumerable<string> Own(IEnumerable<string> ids) => ids.Where(id => _queries.KindOfNode(id) != CodeNodeKinds.Namespace);

    // ---- The tests ----

    /// <summary>
    /// Whether a runner runs no test of the type <paramref name="type"/> names itself: no value of it can be made. Of one only generated code
    /// declares, as that says it (<see cref="CodebaseGraphQueries.GeneratedType"/>); any other declaration of such code - a
    /// constructor, which is built on what its type is - is no type, and runs none.
    /// </summary>
    /// <param name="type">The view's id of a type, or of what is built on one.</param>
    public bool RunsNone(string type)
        => CodeGraphGeneratedMember.Is(type) ? _queries.GeneratedType(type) is not { Type.RunsNone: false } : _queries.PartsOf(type).Any(part => part.Node.RunsNone);

    /// <summary>Whether the type <paramref name="type"/> names is a test type: its file marks it one, or the types it is built on make it one.</summary>
    /// <param name="type">A type's id, the view's.</param>
    public bool IsTestType(string type) => _queries.IsTestByType(type) || _queries.GeneratedType(type) is { Type.Test: true } || _queries.PartsOf(type).Any(part => part.Node.Test);

    /// <summary>The types only the own code of the project whose file is at <paramref name="path"/> declares that run a test, by id: no other file holds one.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IEnumerable<string> GeneratedRunnersOf(string path) => _queries.GeneratedTypesOf(path).Where(RunsTests);

    /// <summary>Whether the type <paramref name="type"/> names runs a test: one it declares, or one a type it is built on does.</summary>
    /// <param name="type">A type's id, the view's.</param>
    public bool RunsTests(string type) => !RunsNone(type) && (IsTestType(type) ? _declaring.TestTypes : _declaring.All).Reaches(type);

    /// <summary>The tests the type <paramref name="type"/> names runs, by id: each it declares, and each a type it is built on does, that is run in it.</summary>
    /// <param name="type">A type's id, the view's.</param>
    public IEnumerable<string> TestsOf(string type)
    {
        if (RunsNone(type))
        {
            return [];
        }

        var all = IsTestType(type);

        // One only a type built on its holder runs is none of the holder's own.
        return (all ? _declaring.TestTypes : _declaring.All).From(type)
            .SelectMany(holder => _tests.Value.Of[holder].Where(test => !test.BuiltOn || !string.Equals(holder, type, StringComparison.Ordinal)))
            .Where(test => all || !test.ByType)
            .Select(test => test.Id);
    }

    /// <summary>
    /// The types that run a test that the type <paramref name="type"/> names declares, or declares again, by id: that one
    /// and each given its members, but for those a runner runs none of, and, where only a test type runs it, for those
    /// that are none - and for that one itself, where only a type built on it runs it (<see cref="ExtractTest.BuiltOn"/>).
    /// </summary>
    /// <param name="type">A type's id, the view's.</param>
    /// <param name="listed">What a runner lists the test by.</param>
    public IEnumerable<string> RunnersOf(string type, ExtractTest listed)
    {
        ArgumentNullException.ThrowIfNull(listed);

        var runners = (listed.ByType ? _runners.TestTypes : _runners.All).From(type);
        return listed.BuiltOn ? runners.Where(runner => !string.Equals(runner, type, StringComparison.Ordinal)) : runners;
    }

    /// <summary>
    /// Each member the one <paramref name="id"/> names overrides, however many are between, that its own marks say is a
    /// test or is run with what holds it - as a test framework reads them of an override that has none of its own - with
    /// the declaration that says so.
    /// </summary>
    /// <param name="id">A member's id, the view's.</param>
    public IEnumerable<(string Id, ExtractNode Node)> MarkedAbove(string id)
        => Next(id, Overridden).SelectMany(_marking.From).Distinct(StringComparer.Ordinal).Select(marked => (marked, MarkOf(marked)!));

    /// <summary>
    /// The files the test <paramref name="id"/> names is run in, where it is made in a function its caller calls - it, or a
    /// group around it, runs with a function and in no group its own file writes around it (<see cref="ExtractNode.WithHolder"/>):
    /// the files of the code that calls the function, through each function that calls that one in turn - a test, a group, a
    /// file's top or a type's own code - by path in order; none where nothing linked calls it, so the file it runs in is not
    /// known. <see langword="null"/> for any other test, which its own file runs. Told once a function, after the functions
    /// that call it (<see cref="CallingFiles"/>): one set, shared by every test of the function and by each function that
    /// only one function calls.
    /// </summary>
    /// <param name="id">A test's id, the view's.</param>
    public IReadOnlyList<string>? CalledIn(string id) => MakerOf(id) is { } maker ? CallingFiles(maker) : null;

    /// <summary>
    /// The functions the declaration <paramref name="id"/> names calls, uses or names itself from which a function that makes
    /// tests or groups to run where it is called (<see cref="CalledIn"/>) is reached - such a function, or one that calls such
    /// a function in turn - by id, each once: none where it calls none. What each makes is its own place of the walk of what
    /// changes affect, so each function is gone through once however many call it, and a caller steps to the functions it
    /// calls alone (<see cref="MadeBy"/>). Never the function a test or a group is itself made by (<see cref="ExtractNode.MadeBy"/>): what that makes
    /// for this call is this one.
    /// </summary>
    /// <param name="id">A declaration's id, the view's: a group, a test, a file's top or such a function.</param>
    public IEnumerable<string> MakingCalled(string id)
    {
        var making = _making.Value;

        if (making.Count == 0)
        {
            return [];
        }

        var by = _queries.PartsOf(id).Select(part => part.Node.MadeBy).OfType<string>().FirstOrDefault();
        return Sure(id, Called).Select(step => step.To).Where(to => to != by && making.Contains(to)).Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// The tests and the groups the function <paramref name="function"/> names makes itself to run where it is called
    /// (<see cref="CalledIn"/>), by id; what the functions it calls make is theirs (<see cref="MakingCalled"/>).
    /// </summary>
    /// <param name="function">A function's id, the view's.</param>
    public IEnumerable<string> MadeBy(string function)
        => HeldBy(function).Where(held => _queries.PartsOf(held).Any(part => part.Node is { Test: true, WithHolder: true }));

    /// <summary>The function the test <paramref name="id"/> names, or a group around it, runs with, where it is made there for its caller (<see cref="CalledIn"/>); null where none is.</summary>
    private string? MakerOf(string id)
    {
        for (var node = _queries.PartsOf(id).Select(part => part.Node).FirstOrDefault(); node is not null;)
        {
            Work.Step();

            if (Holder(node) is not { } holder || _queries.PartsOf(holder).Select(part => part.Node).FirstOrDefault() is not { } held)
            {
                return null;
            }

            // A group around it written in its file: what runs it runs that.
            if (held.Test)
            {
                node = held;
                continue;
            }

            return node.WithHolder && _queries.KindOfNode(holder) == CodeNodeKinds.Member ? holder : null;
        }

        return null;
    }

    /// <summary>
    /// The files of the code that calls <paramref name="function"/>, through each function that calls that one in turn, as
    /// <see cref="CalledIn"/> says them, by path in order. Each function's are made once a view, after those of every function
    /// that calls it: functions that call one another are one set, gone through once, whose files are those of the code
    /// that is no function calling any of them, and those of each function that calls one of them - the largest of those kept
    /// whole and the others' added to it, so a function that one function alone calls, and no other code, shares that one's
    /// files, the same set. So the work is a step for each function, each way between two and each file added, however many
    /// functions that make tests a function calls, never a walk of every caller for each of them.
    /// </summary>
    private ImmutableSortedSet<string> CallingFiles(string function)
    {
        lock (_calling)
        {
            if (_callingFiles.TryGetValue(function, out var known))
            {
                return known;
            }

            // A set is closed after every one that calls it, so what each of those is called in is known.
            foreach (var alike in Components.Of([function], one => Callers(one).Where(caller => IsFunction(caller) && !_callingFiles.ContainsKey(caller)), StringComparer.Ordinal))
            {
                var members = alike.ToHashSet(StringComparer.Ordinal);
                var own = ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal);
                var through = new HashSet<string>(StringComparer.Ordinal);

                foreach (var caller in alike.SelectMany(Callers))
                {
                    Work.Step();

                    if (!IsFunction(caller))
                    {
                        own.UnionWith(CodeGraphIds.PathOf(caller) is { } path ? [path] : _queries.PartsOf(caller).Select(part => part.Path));
                    }
                    else if (!members.Contains(caller))
                    {
                        through.Add(caller);
                    }
                }

                var files = Together([.. through.Select(one => _callingFiles[one]), own.ToImmutable()]);

                foreach (var one in alike)
                {
                    _callingFiles[one] = files;
                }
            }

            return _callingFiles[function];
        }

        // What it declares itself names it - a test it makes refers to it - and is run where it is.
        IEnumerable<string> Callers(string one) => Sure(one, Calling).Select(step => step.To).Where(caller => !Around(caller).Contains(one, StringComparer.Ordinal));

        // The largest kept whole, each other's file added to it a step each, each set once: one alone is itself, the same set.
        static ImmutableSortedSet<string> Together(List<ImmutableSortedSet<string>> sets)
        {
            var largest = sets.MaxBy(set => set.Count)!;

            return sets
                .Where(set => set.Count > 0 && !ReferenceEquals(set, largest))
                .Distinct<ImmutableSortedSet<string>>(ReferenceEqualityComparer.Instance)
                .Aggregate(largest, (whole, set) => whole.Union(Work.Each(set)));
        }
    }

    /// <summary>
    /// The functions that make tests or groups to run where they are called (<see cref="CalledIn"/>), and each function that
    /// calls one of those, itself or through others: those <see cref="MakingCalled"/> answers, made once a view in one pass
    /// over what may be a test of it (<see cref="MayBeTests"/>), and a walk of what calls them.
    /// </summary>
    private HashSet<string> Making()
        => Walk.Visit(
                MayBeTests()
                    .Where(id => _queries.PartsOf(id).Any(part => part.Node is { Test: true, WithHolder: true }))
                    .Select(id => _queries.PartsOf(id).Select(part => Holder(part.Node)).OfType<string>().FirstOrDefault())
                    .OfType<string>()
                    .Where(IsFunction),
                one => one,
                one => Sure(one, Calling).Select(step => step.To).Where(IsFunction),
                comparer: StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether the node <paramref name="id"/> names is a function: a member that is no test, no group and no file's top, nor a data file's key.</summary>
    private bool IsFunction(string id)
        => _queries.KindOfNode(id) == CodeNodeKinds.Member
            && _queries.PartsOf(id).All(part => part.Node is { Test: false, Top: false, Listed: null } && !CodeSubKinds.IsData(part.Node.SubKind));

    /// <summary>The tests the file at <paramref name="path"/> declares in no type, by id.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IEnumerable<string> TestsIn(string path) => _tests.Value.InNone[path];

    /// <summary>The type <paramref name="node"/>, a test, is a member of, by id; null where it is in a group, or in nothing.</summary>
    private string? TypeOf(ExtractNode node) => Holder(node) is { } holder && _queries.KindOfNode(holder) == CodeNodeKinds.Type ? holder : null;

    /// <summary>The declaration of the member <paramref name="member"/> names that says it is a test or is run with what holds it; null where none does.</summary>
    private ExtractNode? MarkOf(string member) => _queries.PartsOf(member).Select(part => part.Node).FirstOrDefault(node => node.Listed is not null || node.WithHolder);

    /// <summary>The declarations <paramref name="keeps"/> takes of those one edge of <paramref name="edges"/> after another reaches (<see cref="Narrowed"/>, <see cref="Sure"/>).</summary>
    private Narrowed Narrow(IReadOnlyList<(GraphSide Side, string Kind)> edges, Func<string, bool> keeps) => new(id => Next(id, edges), keeps);

    /// <summary>What one edge of <paramref name="edges"/> reaches from <paramref name="id"/>.</summary>
    private IEnumerable<string> Next(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges) => Sure(id, edges).Select(step => step.To);

    /// <summary>What the files with a declaration a runner may list, or a test run with what holds it, declare, by id, each once: every test of the view, and no declaration of any other file.</summary>
    private IEnumerable<string> MayBeTests() => Work.Each(_queries.Answering(GraphFileAnswers.Tests)).SelectMany(path => Work.Each(_queries.InFile(path))).Distinct(StringComparer.Ordinal);

    private Tests TestsDeclared()
    {
        var tests = MayBeTests()
            .Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Member)
            .Select(id => (Id: id, At: _queries.PartsOf(id).FirstOrDefault(part => part.Node.Listed is not null)))
            .Where(test => test.At is not null)
            .OrderBy(test => test.Id, StringComparer.Ordinal)
            .Select(test => (test.Id, test.At!.Path, Type: TypeOf(test.At.Node), test.At.Node.Listed!.ByType, test.At.Node.Listed!.BuiltOn))
            .ToList();

        return new Tests(
            tests.Where(test => test.Type is not null).ToLookup(test => test.Type!, test => (test.Id, test.ByType, test.BuiltOn), StringComparer.Ordinal),
            tests.Where(test => test.Type is null).ToLookup(test => test.Path, test => test.Id, StringComparer.Ordinal));
    }

    /// <summary>
    /// The files with tests (<see cref="HasTests"/>): of those declared in no type, theirs; of the types that declare one and all built on
    /// them, at any remove, each that runs one; and the projects whose own code does. Every type that runs a test is among
    /// those, for it runs what it declares and what it is built on declares.
    /// </summary>
    private HashSet<string> WithTests()
        => _tests.Value.InNone.Select(tests => tests.Key)
            .Concat(Walk.Visit(_tests.Value.Of.Select(tests => tests.Key), type => type, type => Next(type, Derived), comparer: StringComparer.Ordinal)
                .Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Type && RunsTests(id)).SelectMany(_queries.PartsOf).Select(part => part.Path))
            .Concat(Work.Each(_queries.GeneratedTypeFiles).Where(path => GeneratedRunnersOf(path).Any()))
            .ToHashSet(StringComparer.Ordinal);

    // ---- What an edge says ----

    /// <summary>
    /// Each step over <paramref name="edges"/> from the node <paramref name="id"/> names that is a reference bound to one
    /// declaration, a set of files a node of its own (<see cref="CodebaseGraphQueries.StepsWalked"/>): never one of several
    /// declarations a name may be of, nor one its reader could not bind (<see cref="CodeConfidences.Unsure"/>), so nothing is
    /// reached by a name alone. The one owner of which edges what changes affect is followed by.
    /// </summary>
    /// <param name="id">A node's id, the view's, a set of files' among them - or the id of a file it holds no more.</param>
    /// <param name="edges">The kinds to follow, each with the side it is followed from.</param>
    public IEnumerable<GraphStep> Sure(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges)
        => _queries.StepsWalked(id, edges).Where(IsSure);

    /// <summary><see cref="Sure"/>, each step with the lines of the edges it is (<see cref="GraphStep.Lines"/>).</summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="edges">The kinds to follow, each with the side it is followed from.</param>
    public IEnumerable<GraphStep> SureAt(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges)
        => _queries.StepsWalked(id, edges, lines: true).Where(IsSure);

    private bool IsSure(GraphStep step) => !CodeConfidences.Unsure(step.Confidence) && !_queries.IsCandidates(step.To);

    /// <summary>Whether the node <paramref name="id"/> names is declared in a file its language's resolver bound (<see cref="FileExtract.Bound"/>), whose references say what they reach.</summary>
    /// <param name="id">A node's id, the view's.</param>
    public bool IsBound(string id) => _queries.PartsOf(id).FirstOrDefault() is { } part && _queries.BoundOf(part.Path) == true;

    /// <summary>
    /// Whether the code of the node <paramref name="from"/> names, which makes a value of the type <paramref name="type"/>, says
    /// of each place it makes one the constructor it runs, as its compiler binds it (<see cref="ExtractReference.Constructor"/>)
    /// - a <c>with</c>, its copy constructor: false where a place of it says none, and of a file no compiler binds.
    /// </summary>
    /// <param name="from">The id of the node whose code makes one.</param>
    /// <param name="type">The type's id.</param>
    public bool SaysConstructor(string from, string type) => IsBound(from) && !FilesOf(from).Any(path => UnsaidIn(path).Makes.Contains((from, type)));

    /// <summary>
    /// Whether the code of the node <paramref name="from"/> names, which names the type <paramref name="type"/>, names it only as
    /// the type a declaration is of, as its compiler binds it (<see cref="ExtractReference.MakesNone"/>) - a parameter's, a
    /// return's, a field's, a variable's, a cast's, a pattern's -, or otherwise where none is made, and so makes no value of it by naming it: false where a
    /// place gives it where one is made - a container's type argument - and of a file no compiler binds.
    /// </summary>
    /// <param name="from">The id of the node whose code names it.</param>
    /// <param name="type">The type's id.</param>
    public bool NamesOnlyAsDeclared(string from, string type) => IsBound(from) && !FilesOf(from).Any(path => UnsaidIn(path).Names.Contains((from, type)));

    /// <summary>
    /// Whether the call of the member <paramref name="to"/> from <paramref name="from"/> only says that making a value runs the
    /// member's initializer (<see cref="ExtractEdge.Initializes"/>): false where the code of <paramref name="from"/> calls it too,
    /// as one that invokes the delegate it holds does.
    /// </summary>
    /// <param name="from">The id of the node that runs it.</param>
    /// <param name="to">The member's id.</param>
    public bool OnlyInitializes(string from, string to)
    {
        var files = FilesOf(from);

        // A file that says so calls it nowhere: each other that holds code of the node is asked whether it does.
        return files.Any(Runs) && !files.Where(path => !Runs(path)).Any(path => _calledIn.GetOrAdd(path, CalledIn).Contains((from, to)));

        bool Runs(string path) => UnsaidIn(path).Runs.Contains((from, to));

        HashSet<(string From, string To)> CalledIn(string path) => _queries.ExtractOf(path) is { } extract ? [.. GraphFileUnsaid.Called(path, extract)] : [];
    }

    /// <summary>The files that say what the node <paramref name="from"/> names reaches, each a step (<see cref="CodebaseGraphQueries.SayingOf"/>).</summary>
    private List<string> FilesOf(string from) => [.. Work.Each(_queries.SayingOf(from))];

    private GraphFileUnsaid UnsaidIn(string path) => _unsaidOf.GetOrAdd(path, _queries.UnsaidOf);

    /// <summary>The declaration <paramref name="id"/> names and each it is declared in, from it out.</summary>
    private IEnumerable<string> Around(string id)
        => Walk.Visit([id], at => at, at => _queries.PartsOf(at).Select(part => Holder(part.Node)).OfType<string>(), comparer: StringComparer.Ordinal);

    /// <summary>The tests of a view.</summary>
    /// <param name="Of">Those each type declares, each with whether only a test type runs it, and whether only one built on it does.</param>
    /// <param name="InNone">Those each file declares in no type.</param>
    private sealed record Tests(ILookup<string, (string Id, bool ByType, bool BuiltOn)> Of, ILookup<string, string> InNone);

    /// <summary>
    /// What of the files below a project file its items make its code (<see cref="ExtractCode"/>), read once: each step's
    /// paths by their text, and its globs by the folder each begins in (<see cref="CodeFileSet.Begins"/>), so a file is
    /// matched against those that may name it alone - those of its own path, and the globs that begin in a folder above it -
    /// and the last of them that takes it in or out decides, each a counted step.
    /// </summary>
    private sealed class HeldCode
    {
        private readonly ExtractCode _code;

        /// <summary>Whether what its project imports may say more of its code than its items do: every file below it is its code then.</summary>
        public bool Untold { get; }

        /// <summary>Whether its project builds what the steps take in alone (<see cref="ExtractCode.Alone"/>).</summary>
        public bool Alone => _code.Alone;

        /// <summary>The steps that name each path, by their order.</summary>
        private readonly Dictionary<string, List<int>> _paths = new(StringComparer.Ordinal);

        /// <summary>The globs of the steps, by the folder each begins in, each with its step's order.</summary>
        private readonly Dictionary<string, List<(int Step, GlobPattern Glob)>> _globs = new(StringComparer.Ordinal);

        /// <summary>What each step leaves out of the files it takes in - its paths and its globs - by its order; none where it leaves nothing out.</summary>
        private readonly List<(HashSet<string> Paths, List<GlobPattern> Globs)?> _except = [];

        public HeldCode(ExtractCode code, bool untold)
        {
            _code = code;
            Untold = untold;

            for (var at = 0; at < code.Steps.Count; at++)
            {
                foreach (var file in Work.Each(code.Steps[at].Files))
                {
                    if (GlobPattern.IsPattern(file))
                    {
                        var begins = CodeFileSet.Begins(file);
                        (_globs.TryGetValue(begins, out var globs) ? globs : _globs[begins] = []).Add((at, GlobPattern.OfFiles(file)));
                    }
                    else
                    {
                        (_paths.TryGetValue(file, out var steps) ? steps : _paths[file] = []).Add(at);
                    }
                }

                _except.Add(code.Steps[at].Except is { } except
                    ? (except.Where(file => !GlobPattern.IsPattern(file)).ToHashSet(StringComparer.Ordinal), [.. Work.Each(except).Where(GlobPattern.IsPattern).Select(GlobPattern.OfFiles)])
                    : null);
            }
        }

        /// <summary>The languages whose files it says of.</summary>
        public IReadOnlyList<string> Languages => _code.Languages;

        /// <summary>Whether the file at <paramref name="below"/>, from the project file's folder, is the project's code: as the last step that names it says - one that takes files in naming it only where it does not leave it out - and as where it stands says where none does.</summary>
        public bool Holds(string below)
        {
            var named = new List<int>(_paths.GetValueOrDefault(below) ?? []);

            for (var folder = CodeGraphIds.DirectoryOf(below); ; folder = CodeGraphIds.DirectoryOf(folder))
            {
                named.AddRange(Work.Each(_globs.GetValueOrDefault(folder) ?? []).Where(glob => CodeFileSets.Matches(glob.Glob, below)).Select(glob => glob.Step));

                if (folder.Length == 0)
                {
                    break;
                }
            }

            foreach (var at in Work.Each(named.OrderDescending()))
            {
                if (_code.Steps[at].Out)
                {
                    return false;
                }

                if (_except[at] is not { } except || !(except.Paths.Contains(below) || except.Globs.Exists(glob => CodeFileSets.Matches(glob, below))))
                {
                    return true;
                }
            }

            return _code.ByPlace;
        }
    }

    /// <summary>Files by the folder each is in, and folders by the one each is in, so what is below a folder is gone through once.</summary>
    private sealed class Folders
    {
        private readonly Dictionary<string, (SortedSet<string> Files, SortedSet<string> Folders)> _held = new(StringComparer.Ordinal);

        public Folders(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                Work.Step();
                var folder = CodeGraphIds.DirectoryOf(path);
                Of(folder).Files.Add(path);

                while (folder.Length > 0 && Of(CodeGraphIds.DirectoryOf(folder)).Folders.Add(folder))
                {
                    Work.Step();
                    folder = CodeGraphIds.DirectoryOf(folder);
                }
            }
        }

        public (IReadOnlyCollection<string> Files, IReadOnlyCollection<string> Folders) In(string folder)
            => _held.TryGetValue(folder, out var held) ? (held.Files, held.Folders) : (Array.Empty<string>(), Array.Empty<string>());

        private (SortedSet<string> Files, SortedSet<string> Folders) Of(string folder)
            => _held.TryGetValue(folder, out var held) ? held : _held[folder] = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
    }

    /// <summary>
    /// The types <paramref name="keeps"/> takes of those reached from one by <paramref name="next"/>, itself among them.
    /// Types that all lead to one another are one group, and a group that holds none kept and leads on one way alone is
    /// passed over for the group it leads to, found once: so a chain of types none of which is kept, of any length, is gone
    /// through once for all that ask, and what leads to none kept never again.
    /// </summary>
    /// <param name="next">The types one step from a type.</param>
    /// <param name="keeps">Whether a type is one asked for.</param>
    private sealed class Narrowed(Func<string, IEnumerable<string>> next, Func<string, bool> keeps)
    {
        private readonly Dictionary<string, Group?> _groups = new(StringComparer.Ordinal);
        private readonly Lock _finding = new();

        /// <summary>Whether a kept type is reached from <paramref name="type"/>.</summary>
        public bool Reaches(string type) => GroupOf(type) is not null;

        /// <summary>Each kept type reached from <paramref name="type"/>, once.</summary>
        public IEnumerable<string> From(string type)
            => GroupOf(type) is { } first
                ? Walk.Visit<Group, Group>([first], group => group, group => group.Next).SelectMany(group => group.Kept)
                : [];

        /// <summary>The first group from <paramref name="type"/> on that holds a kept type or leads to such groups several ways; null where none does.</summary>
        private Group? GroupOf(string type)
        {
            lock (_finding)
            {
                if (_groups.TryGetValue(type, out var known))
                {
                    return known;
                }

                // A group is found after every one it leads to, so where each of those leads is known already.
                foreach (var alike in Components.Of([type], one => next(one).Where(to => !_groups.ContainsKey(to)), StringComparer.Ordinal))
                {
                    var members = alike.ToHashSet(StringComparer.Ordinal);
                    var kept = alike.Where(keeps).Order(StringComparer.Ordinal).ToList();
                    var leads = alike.SelectMany(next).Where(to => !members.Contains(to)).Select(to => _groups[to]).OfType<Group>().Distinct().ToList();
                    var group = kept.Count > 0 || leads.Count > 1 ? new Group(kept, leads) : leads.FirstOrDefault();

                    foreach (var member in alike)
                    {
                        _groups[member] = group;
                    }
                }

                return _groups[type];
            }
        }

        /// <summary>Types that all lead to one another: those kept, and the groups they lead to.</summary>
        private sealed class Group(IReadOnlyList<string> kept, IReadOnlyList<Group> next)
        {
            public IReadOnlyList<string> Kept { get; } = kept;

            public IReadOnlyList<Group> Next { get; } = next;
        }
    }
}
