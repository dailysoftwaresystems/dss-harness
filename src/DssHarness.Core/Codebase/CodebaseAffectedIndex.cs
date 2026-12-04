using System.Collections.Concurrent;
using System.Collections.Immutable;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What the walk of what changes affect (<see cref="CodebaseAffected"/>) asks of a view besides its edges: which tests a
/// type runs and which types run a test, what is declared in what, the projects and the tests of a folder, what code the
/// graph does not link may find, and where code finds declarations as it runs. Each is made once a view, the first time it
/// is asked for, in one pass over the view's nodes and extracts - each node, file and mark it goes through a counted step
/// (<see cref="Work"/>) - and knows no language: it reads the marks each implementation makes (<see cref="ExtractNode"/>)
/// and nothing else of them.
/// </summary>
internal sealed class CodebaseAffectedIndex
{
    /// <summary>What a type is built on.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Bases = GraphRelations.Edges(GraphRelations.Bases);

    /// <summary>What is built on a type and given its members: what inherits it or mixes it in.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Derived = GraphRelations.Edges(GraphRelations.Derived);

    /// <summary>What is built on a type at all.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Built = [.. Derived, (GraphSide.In, CodeEdgeKinds.Implements)];

    /// <summary>What gives a type the members of another: what it inherits and what it mixes in.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Given = [(GraphSide.Out, CodeEdgeKinds.Inherits), (GraphSide.Out, CodeEdgeKinds.MixesIn)];

    /// <summary>What a declaration declares itself.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Held = [(GraphSide.Out, CodeEdgeKinds.Contains)];

    /// <summary>What takes a file in.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Takers = [(GraphSide.In, CodeEdgeKinds.Includes)];

    /// <summary>What calls, uses or names a declaration: what a function that makes tests for its caller may be run from.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Calling =
    [
        .. GraphRelations.Edges(GraphRelations.Callers),
        .. GraphRelations.Edges(GraphRelations.Users),
        .. GraphRelations.Edges(GraphRelations.References),
    ];

    /// <summary>What a declaration calls, uses or names: those of <see cref="Calling"/> the other way.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Called = [.. Calling.Select(edge => (edge.Side == GraphSide.In ? GraphSide.Out : GraphSide.In, edge.Kind))];

    /// <summary>What a member overrides.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Overridden = GraphRelations.Edges(GraphRelations.Overrides);

    /// <summary>What makes or names a declaration, or is built on it.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Naming =
    [
        .. GraphRelations.Edges(GraphRelations.Tests),
        .. GraphRelations.Edges(GraphRelations.Callers),
        .. GraphRelations.Edges(GraphRelations.Users),
        .. GraphRelations.Edges(GraphRelations.References),
        .. Built,
    ];

    private readonly CodebaseGraphQueries _queries;
    private readonly ConcurrentDictionary<string, bool> _code = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _above = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Folders> _byLanguage = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ExtractDynamic[]> _unread = new(StringComparer.Ordinal);

    private readonly Dictionary<string, ImmutableSortedSet<string>> _callingFiles = new(StringComparer.Ordinal);

    /// <summary>
    /// Of each set of candidates whose files callers inside its members bring (<see cref="CallingFiles"/>): for each such
    /// member, each file that only such callers bring, with every member a caller that brings it is inside.
    /// </summary>
    private readonly Dictionary<string, Dictionary<string, List<(string File, HashSet<string> Within)>>> _inside = new(StringComparer.Ordinal);
    private readonly Lock _calling = new();
    private readonly Lazy<Dictionary<string, List<string>>> _projects;
    private readonly Lazy<Tests> _tests;
    private readonly Lazy<HashSet<string>> _withTests;
    private readonly Lazy<Folders> _tested;
    private readonly Lazy<HashSet<string>> _handedOn;
    private readonly Lazy<HashSet<string>> _marked;
    private readonly Lazy<HashSet<string>> _making;
    private readonly Lazy<Reflection> _reflection;
    private readonly Lazy<ILookup<string, string>> _generated;
    private readonly Lazy<GeneratedReads> _generatedReads;
    private readonly Lazy<ILookup<string, WideMark>> _wide;
    private readonly Lazy<ILookup<string, WideMark>> _wideIn;
    private readonly Lazy<ILookup<string, (string Runner, IReadOnlyList<string> Keys, IReadOnlyList<string> Untold)>> _programRunners;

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
        _projects = new(ProjectsByFolder);
        _tests = new(TestsDeclared);
        _runners = (Narrow(Derived, type => !RunsNone(type)), Narrow(Derived, type => !RunsNone(type) && IsTestType(type)));
        _declaring = (Narrow(Given, type => _tests.Value.Of[type].Any(test => !test.ByType)), Narrow(Given, type => _tests.Value.Of.Contains(type)));
        _marking = Narrow(Overridden, member => MarkOf(member) is not null);
        _withTests = new(WithTests);
        _tested = new(() => new Folders(_withTests.Value));
        _handedOn = new(HandedOn);
        _marked = new(Marked);
        _making = new(Making);
        _reflection = new(() => new Reflection(_queries));
        _generated = new(NamesInGenerated);
        _generatedReads = new(() => new GeneratedReads(_queries));
        _wide = new(WideByFolder);
        _wideIn = new(() => WideMarks().ToLookup(mark => mark.Path, StringComparer.Ordinal));
        _programRunners = new(ProgramRunners);
    }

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

    /// <summary>Whether what the file at <paramref name="path"/> imports is its importers' too: it exports what it imports, or shares it.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool HandsOn(string path)
        => (_queries.ExtractOf(path)?.Imports ?? []).Any(import => import.Export || import.Reexports || import.Shares);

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

    /// <summary>
    /// The marks that say what their code loads or runs may be any file of their projects (<see cref="ExtractDynamic.ProjectWide"/>)
    /// filed under <paramref name="folder"/>, one of their projects' folders - the tree's root, where its file is built with
    /// none: a change of a file below it, at any depth, may be of each. Found by the folder, at a step, and each mark read a
    /// step, so a batch of changes asks it once of each folder its files stand in or below (<see cref="CodebaseAffected"/>),
    /// never once a change.
    /// </summary>
    /// <param name="folder">A folder, relative to the tree with forward separators; empty for its root.</param>
    public IEnumerable<WideMark> WideAt(string folder)
    {
        Work.Step();
        return Work.Each(_wide.Value[folder]);
    }

    /// <summary>Every mark of <see cref="WideAt"/>, each once, a counted step each, whatever folders it is filed under.</summary>
    public IEnumerable<WideMark> WideMarks() => Work.Each(_wide.Value.SelectMany(folder => folder).Distinct<WideMark>(ReferenceEqualityComparer.Instance));

    /// <summary>The marks of <see cref="WideAt"/> the file at <paramref name="path"/> holds, found at a step, each read a step.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IEnumerable<WideMark> WideIn(string path)
    {
        Work.Step();
        return Work.Each(_wideIn.Value[path]);
    }

    /// <summary>
    /// The marks of <see cref="WideAt"/>, by each folder of their file's projects: one pass over the files the view lists with
    /// such a mark (<see cref="CodebaseGraphQueries.WideFiles"/>) and their marks, each a counted step. Each is a doubt of its
    /// file's projects' tests, but one that names a folder (<see cref="ExtractDynamic.Folder"/>), which is of those below that
    /// folder (<see cref="TestedBelow"/>) - told once a folder, however many marks name it.
    /// </summary>
    private ILookup<string, WideMark> WideByFolder()
    {
        var told = new Dictionary<string, ImmutableSortedSet<string>?>(StringComparer.Ordinal);

        return Work.Each(_queries.WideFiles)
            .SelectMany(path => Work.Each(_queries.ExtractOf(path)?.Dynamic ?? []).Where(mark => mark.ProjectWide).Select(mark => (Path: path, Mark: mark)))
            .Select(marked => (marked.Path, marked.Mark, Projects: ProjectsOf(marked.Path)))
            .Select(marked => new WideMark(
                marked.Path,
                marked.Mark,
                marked.Mark.Folder is { } folder ? TestedBelow(folder, told) : marked.Projects,
                [.. marked.Projects.SelectMany(FoldersOf).DefaultIfEmpty(string.Empty).Distinct(StringComparer.Ordinal)]))
            .SelectMany(marked => marked.Folders.Select(folder => (Folder: folder, Marked: marked)))
            .ToLookup(one => one.Folder, one => one.Marked, StringComparer.Ordinal);
    }

    /// <summary>
    /// The projects of the tests the view sees below <paramref name="folder"/>, by id in order: of each file with tests there,
    /// at any depth, its projects (<see cref="ProjectsOf"/>). None - so every test is in doubt - where it sees no test there,
    /// as of a folder outside the tree, or a file of tests there is built with none: which tests are there is not told by any
    /// project. Each folder's are told once into <paramref name="told"/>, after the folders in it - the most of theirs and its
    /// own files' kept whole and the others added to them - so marks that name one folder, or folders one inside another, go
    /// through what is below it once: a step for each folder, each file and each project added, never one a mark.
    /// </summary>
    /// <param name="folder">A folder, by its path from the tree's root.</param>
    /// <param name="told">What each folder told before holds below it: its projects, none where it holds no test, and null where a test there is built with none.</param>
    private IReadOnlyList<string> TestedBelow(string folder, Dictionary<string, ImmutableSortedSet<string>?> told)
    {
        // A folder is opened, and told once each folder in it is.
        var left = new Stack<(string Folder, bool Opened)>([(folder, false)]);

        while (left.TryPop(out var at))
        {
            if (told.ContainsKey(at.Folder))
            {
                continue;
            }

            var (files, folders) = TestsUnder(at.Folder);

            if (!at.Opened)
            {
                left.Push((at.Folder, true));

                foreach (var inner in Work.Each(folders))
                {
                    left.Push((inner, false));
                }

                continue;
            }

            told[at.Folder] = Together(
            [
                .. folders.Select(inner => told[inner]),
                .. Work.Each(files).Select(file => ProjectsOf(file) is { Count: > 0 } of ? ImmutableSortedSet.CreateRange<string>(StringComparer.Ordinal, of) : null),
            ]);
        }

        return told[folder] is { Count: > 0 } projects ? [.. projects] : [];

        // A file of tests built with no project leaves every test in doubt; else the largest kept whole, each other's project added a step each.
        static ImmutableSortedSet<string>? Together(List<ImmutableSortedSet<string>?> sets)
        {
            if (sets.Exists(set => set is null))
            {
                return null;
            }

            var largest = sets.MaxBy(set => set!.Count) ?? ImmutableSortedSet<string>.Empty.WithComparer(StringComparer.Ordinal);
            return sets.Where(set => !ReferenceEquals(set, largest)).Aggregate(largest, (whole, set) => whole.Union(Work.Each(set!)));
        }
    }

    /// <summary>The name of the implementation that made the node <paramref name="id"/>, which its id begins with.</summary>
    /// <param name="id">A declaration's id.</param>
    public static string LanguageOf(string id) => id[..Math.Max(id.IndexOf(':', StringComparison.Ordinal), 0)];

    // ---- Projects and folders ----

    /// <summary>
    /// The projects the file at <paramref name="path"/> is built with, by id: of each kind of project that builds files of
    /// its language (<see cref="ICodeGraphExtractor.BuiltBy"/>) the nearest above it, and each project that takes it in,
    /// wherever it stands. None where the graph reads none.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public IReadOnlyList<string> ProjectsOf(string path)
    {
        var readers = ReadersOf(path);
        var any = readers.Count == 0 || readers.Any(reader => reader.BuiltBy is null);

        return
        [
            .. _above.GetOrAdd(CodeGraphIds.DirectoryOf(path), Above)
                .Where(id => any || readers.Any(reader => reader.BuiltBy!.Contains(LanguageOf(id), StringComparer.Ordinal)))
                .Concat(Takes(path))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>Whether the project <paramref name="id"/> names only names others, and builds nothing itself.</summary>
    /// <param name="id">A project's id, the view's.</param>
    public bool IsSolution(string id) => _queries.PartsOf(id).Any(part => part.Node.SubKind == CodeSubKinds.Solution);

    /// <summary>The folder of each file that declares the project <paramref name="id"/> names; the tree's root is empty.</summary>
    /// <param name="id">A project's id, the view's.</param>
    public IEnumerable<string> FoldersOf(string id)
        => _queries.PartsOf(id).Select(part => CodeGraphIds.DirectoryOf(part.Path)).Distinct(StringComparer.Ordinal);

    /// <summary>Whether the file at <paramref name="path"/> declares a test in no type, or a type that runs one.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool HasTests(string path) => _withTests.Value.Contains(path);

    /// <summary>The files with tests directly in <paramref name="folder"/>, and the folders directly in it that hold some at any depth.</summary>
    /// <param name="folder">A folder, relative to the tree with forward separators; empty for its root.</param>
    public (IReadOnlyCollection<string> Files, IReadOnlyCollection<string> Folders) TestsUnder(string folder) => _tested.Value.In(folder);

    /// <summary>The files of <paramref name="language"/> directly in <paramref name="folder"/>, and the folders directly in it that hold some at any depth.</summary>
    /// <param name="language">An implementation's name.</param>
    /// <param name="folder">A folder, relative to the tree with forward separators; empty for its root.</param>
    public (IReadOnlyCollection<string> Files, IReadOnlyCollection<string> Folders) FilesUnder(string language, string folder)
        => _byLanguage.GetOrAdd(language, of => new Folders(Work.Each(_queries.Files).Where(file => file.Value.Language == of).Select(file => file.Key))).In(folder);

    /// <summary>The implementation that read the file at <paramref name="path"/>; of one the view does not hold, or holds unread, each that may read its name.</summary>
    private IReadOnlyList<ICodeGraphExtractor> ReadersOf(string path)
        => _queries.Files.GetValueOrDefault(path)?.Language is { } language
            ? [.. CodeGraphExtractors.OfThisBuild.All.Where(extractor => extractor.Language == language)]
            : [.. CodeGraphExtractors.OfThisBuild.ClaimantsOf(path).Select(claimed => claimed.Extractor)];

    private IEnumerable<string> Takes(string path)
        => _queries.Steps(CodeGraphIds.FileId(path), Takers).Select(step => step.To).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Project);

    /// <summary>Of each kind of project, the nearest in <paramref name="folder"/> or above it: every one of that kind in the nearest folder that holds any.</summary>
    private IReadOnlyList<string> Above(string folder)
    {
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        var above = new List<string>();

        for (var at = folder; ; at = CodeGraphIds.DirectoryOf(at))
        {
            Work.Step();

            // Every project of a kind there, and none of that kind further up.
            var found = (_projects.Value.GetValueOrDefault(at) ?? []).Where(id => !kinds.Contains(LanguageOf(id))).ToList();
            above.AddRange(found);
            kinds.UnionWith(found.Select(LanguageOf));

            if (at.Length == 0)
            {
                return above;
            }
        }
    }

    /// <summary>
    /// The projects that build what the project <paramref name="id"/> names builds to run it, rather than to call its code
    /// (<see cref="FileExtract.Runs"/>), each once by id, with each key of its own a path to that is given under, by id:
    /// none where it gives none, so what finds the program is not seen; and why it cannot be told that a task of it that names
    /// no target builds the program, each once - its project's default targets as that project's file says them build no
    /// path of it, or are not to be told (<see cref="FileExtract.DefaultTargets"/>, which its implementation gives only
    /// then) - none where every task that builds it does.
    /// </summary>
    /// <param name="id">A project's id, the view's.</param>
    public IEnumerable<(string Runner, IReadOnlyList<string> Keys, IReadOnlyList<string> Untold)> ProgramRunnersOf(string id) => _programRunners.Value[id];

    /// <summary>
    /// What <see cref="ProgramRunnersOf"/> answers, of every project at once: each project file's programs, each found by the
    /// file its path names from the project file's folder, and each key by its name among the file's keys in no scope - in
    /// one pass over the projects and the declarations of their files.
    /// </summary>
    private ILookup<string, (string Runner, IReadOnlyList<string> Keys, IReadOnlyList<string> Untold)> ProgramRunners()
    {
        var runs = new Dictionary<(string Program, string Runner), List<string>>();
        var untold = new Dictionary<(string Program, string Runner), List<string>>();

        foreach (var runner in Work.Each(_queries.Nodes).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Project))
        {
            foreach (var path in _queries.PartsOf(runner).Select(part => part.Path).Distinct(StringComparer.Ordinal))
            {
                if (_queries.ExtractOf(path)?.Runs is not { } programs)
                {
                    continue;
                }

                var keys = Work.Each(_queries.InFile(path))
                    .SelectMany(held => _queries.PartsOf(held).Where(part => part.Path == path && part.Node is { SubKind: CodeSubKinds.Key, Scope: null }).Select(part => (part.Node.Name, Id: held)))
                    .ToLookup(key => key.Name, key => key.Id, StringComparer.Ordinal);

                foreach (var run in Work.Each(programs))
                {
                    var file = CodeGraphIds.Normalize(CodeGraphIds.In(CodeGraphIds.DirectoryOf(path), run.Project));

                    foreach (var program in (file is null ? [] : _queries.InFile(file)).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Project && id != runner))
                    {
                        var given = runs.TryGetValue((program, runner), out var held) ? held : runs[(program, runner)] = [];
                        given.AddRange(run.Key is { } key ? keys[key] : []);

                        // A task that names no target builds what the program's project builds by default, as its own file says:
                        // an SDK's, or targets that give its path, build it; anything else cannot be told to, and is in doubt.
                        if (run.ByDefault && _queries.ExtractOf(file!)?.DefaultTargets is { } defaults)
                        {
                            var why = defaults.Count == 0
                                ? "its task names no target, and what the program's project builds by default is not to be told from its file"
                                : $"its task names no target, and the program's project builds {string.Join(";", defaults)} by default, which gives no path of what it builds";
                            var whys = untold.TryGetValue((program, runner), out var said) ? said : untold[(program, runner)] = [];
                            whys.Add(why);
                        }
                    }
                }
            }
        }

        return runs
            .OrderBy(run => run.Key.Runner, StringComparer.Ordinal)
            .ToLookup(
                run => run.Key.Program,
                run => (
                    Runner: run.Key.Runner,
                    Keys: (IReadOnlyList<string>)[.. run.Value.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                    Untold: (IReadOnlyList<string>)[.. (untold.GetValueOrDefault(run.Key) ?? []).Distinct(StringComparer.Ordinal)]),
                StringComparer.Ordinal);
    }

    /// <summary>Each project that builds something, rather than only naming others, by the folder of each file that declares it.</summary>
    private Dictionary<string, List<string>> ProjectsByFolder()
        => Work.Each(_queries.Nodes)
            .Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Project && !IsSolution(id))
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
    public IEnumerable<string> HeldBy(string id) => _queries.StepsBySet(id, Held).Select(step => step.To);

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

    /// <summary>Whether a runner runs no test of the type <paramref name="type"/> names itself.</summary>
    /// <param name="type">A type's id, the view's.</param>
    public bool RunsNone(string type) => _queries.PartsOf(type).Any(part => part.Node.RunsNone);

    /// <summary>Whether no value is made of the type <paramref name="type"/> names itself.</summary>
    private bool IsUnmade(string type) => _queries.PartsOf(type).Any(part => part.Node.Unmade);

    /// <summary>Whether the type <paramref name="type"/> names is a test type: its file marks it one, or the types it is built on make it one.</summary>
    /// <param name="type">A type's id, the view's.</param>
    public bool IsTestType(string type) => _queries.IsTestByType(type) || _queries.PartsOf(type).Any(part => part.Node.Test);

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
    /// calls alone (<see cref="MadeBy"/>). A set of candidates it calls one of whose members is such a function is one of
    /// them (<see cref="CallsThrough"/>), whose place goes on to those members, so many that call a set of many take a step
    /// each and the set's members one each, never each of them each member.
    /// </summary>
    /// <param name="id">A declaration's id, the view's: a group, a test, a file's top, such a function or such a set.</param>
    public IEnumerable<string> MakingCalled(string id)
    {
        var making = _making.Value;

        return making.Count == 0 ? [] : _queries.StepsWalked(id, Called).Select(step => step.To).Where(making.Contains).Distinct(StringComparer.Ordinal);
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
    /// that is no function calling any of them, and those of each set that calls one of them - the largest of those kept
    /// whole and the others' added to it, so a function that one function alone calls, and no other code, shares that one's
    /// files, the same set. A set of candidates one of whose members it is goes as a function does (<see cref="CallsThrough"/>):
    /// its files are told once, those of what calls the set, and each member shares them - but for what calls the set from
    /// inside one member, a test or a group that member makes: the link cannot tell which member it calls, so it calls every
    /// other, and is the own of the one it is inside, as a caller a function declares itself is never its caller - so a file
    /// only such callers bring is taken out for the members they are all inside alone. A set that calls a function that
    /// calls it in turn is one with those, whose files they share whole. So the work is a step for each function and each
    /// set, each way between two, each file added and each file a caller inside a member brings, however many functions
    /// that make tests a function calls, or a set holds, never a walk of every caller for each of them.
    /// </summary>
    private ImmutableSortedSet<string> CallingFiles(string function)
    {
        lock (_calling)
        {
            if (_callingFiles.TryGetValue(function, out var known))
            {
                return known;
            }

            // A set is closed after every set that calls it, so what each of those is called in is known.
            foreach (var alike in Components.Of([function], one => Callers(one).Where(caller => CallsThrough(caller) && !_callingFiles.ContainsKey(caller)), StringComparer.Ordinal))
            {
                var members = alike.ToHashSet(StringComparer.Ordinal);
                var own = ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal);
                var called = new List<ImmutableSortedSet<string>>();

                // A set alone: its members, and each file a caller inside some of them brings, with those it is inside.
                var held = alike is [var set] && _queries.IsCandidates(set) ? _queries.StepsWalked(set, Called).Select(step => step.To).ToHashSet(StringComparer.Ordinal) : null;
                var inside = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

                foreach (var caller in alike.SelectMany(Callers))
                {
                    Work.Step();

                    if (!CallsThrough(caller))
                    {
                        IEnumerable<string> paths = CodeGraphIds.PathOf(caller) is { } path ? [path] : _queries.PartsOf(caller).Select(part => part.Path);
                        List<string> within = held is null ? [] : [.. Around(caller).Where(held.Contains)];

                        if (within.Count == 0)
                        {
                            own.UnionWith(paths);
                            continue;
                        }

                        foreach (var one in paths)
                        {
                            Work.Step();
                            (inside.TryGetValue(one, out var those) ? those : inside[one] = new(StringComparer.Ordinal)).UnionWith(within);
                        }
                    }
                    else if (!members.Contains(caller))
                    {
                        called.Add(Taken(caller, members));
                    }
                }

                var files = Together([.. called, own.ToImmutable()]);

                // A file only callers inside members bring is the set's, and theirs to take out (Taken).
                if (held is not null && inside.Where(file => !files.Contains(file.Key)).ToList() is { Count: > 0 } only)
                {
                    files = files.Union(only.Select(file => file.Key));
                    _inside[alike[0]] = only
                        .SelectMany(file => file.Value.Select(member => (Member: member, File: file.Key, Within: file.Value)))
                        .GroupBy(one => one.Member, StringComparer.Ordinal)
                        .ToDictionary(member => member.Key, member => member.Select(one => (one.File, one.Within)).ToList(), StringComparer.Ordinal);
                }

                foreach (var one in alike)
                {
                    _callingFiles[one] = files;
                }
            }

            return _callingFiles[function];
        }

        // What it declares itself names it - a test it makes refers to it - and is run where it is. A set of candidates it is
        // one of calls it, and is called by what names the set, once a set: what names it from inside one of its members
        // may name another, so it calls each.
        IEnumerable<string> Callers(string one) => _queries.StepsWalked(one, Calling).Select(step => step.To).Where(caller => !Around(caller).Contains(one, StringComparer.Ordinal));

        // What calls the set from inside its own members alone - every one it is inside among them - calls none of them:
        // the set's files but those, each a step; the same set where none is.
        ImmutableSortedSet<string> Taken(string caller, HashSet<string> members)
        {
            if (!_inside.TryGetValue(caller, out var byMember))
            {
                return _callingFiles[caller];
            }

            List<string> gone = [.. Work.Each(members.Where(byMember.ContainsKey).SelectMany(member => byMember[member])).Where(one => one.Within.IsSubsetOf(members)).Select(one => one.File)];
            return gone.Count == 0 ? _callingFiles[caller] : _callingFiles[caller].Except(gone);
        }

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
    /// over its nodes, each a counted step, and a walk of what calls them.
    /// </summary>
    private HashSet<string> Making()
        => Walk.Visit(
                Work.Each(_queries.Nodes)
                    .Where(id => _queries.PartsOf(id).Any(part => part.Node is { Test: true, WithHolder: true }))
                    .Select(id => _queries.PartsOf(id).Select(part => Holder(part.Node)).OfType<string>().FirstOrDefault())
                    .OfType<string>()
                    .Where(IsFunction),
                one => one,
                one => _queries.StepsWalked(one, Calling).Select(step => step.To).Where(CallsThrough),
                comparer: StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Whether what calls the node <paramref name="id"/> names calls on through it, as the functions that make tests where
    /// they are called are told (<see cref="MakingCalled"/>, <see cref="CalledIn"/>): a function, or a set of candidates
    /// (<see cref="CodeCandidateSet"/>) - a node of those walks of its own, what names it calling each member, gone through
    /// once however many of its members they reach.
    /// </summary>
    private bool CallsThrough(string id) => IsFunction(id) || _queries.IsCandidates(id);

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

    /// <summary>
    /// The declarations <paramref name="keeps"/> takes of those one edge of <paramref name="edges"/> after another reaches
    /// (<see cref="Narrowed"/>): a set of candidates among them a node of its own (<see cref="Next"/>), gone through once
    /// however many of its members lead to it or it leads to, and never one taken - so the types built on a name m types
    /// share, n of them, are m + n steps from those m, never m x n.
    /// </summary>
    private Narrowed Narrow(IReadOnlyList<(GraphSide Side, string Kind)> edges, Func<string, bool> keeps)
        => new(id => Next(id, edges), id => !_queries.IsCandidates(id) && keeps(id));

    /// <summary>What one edge of <paramref name="edges"/> reaches from <paramref name="id"/>: a set of candidates a node of its own, which reaches its members.</summary>
    private IEnumerable<string> Next(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges) => _queries.StepsWalked(id, edges).Select(step => step.To);

    private Tests TestsDeclared()
    {
        var tests = Work.Each(_queries.Nodes)
            .Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Member)
            .Order(StringComparer.Ordinal)
            .Select(id => (Id: id, At: _queries.PartsOf(id).FirstOrDefault(part => part.Node.Listed is not null)))
            .Where(test => test.At is not null)
            .Select(test => (test.Id, test.At!.Path, Type: TypeOf(test.At.Node), test.At.Node.Listed!.ByType, test.At.Node.Listed!.BuiltOn))
            .ToList();

        return new Tests(
            tests.Where(test => test.Type is not null).ToLookup(test => test.Type!, test => (test.Id, test.ByType, test.BuiltOn), StringComparer.Ordinal),
            tests.Where(test => test.Type is null).ToLookup(test => test.Path, test => test.Id, StringComparer.Ordinal));
    }

    private HashSet<string> WithTests()
        => _tests.Value.InNone.Select(tests => tests.Key)
            .Concat(Work.Each(_queries.Nodes).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Type && RunsTests(id)).SelectMany(_queries.PartsOf).Select(part => part.Path))
            .ToHashSet(StringComparer.Ordinal);

    // ---- What the graph does not link ----

    /// <summary>
    /// Whether code the graph does not link may call or make what the type <paramref name="type"/> names declares: it, or a
    /// type it is built on, is marked found (<see cref="ExtractNode.Found"/>) or is built on something the tree does not
    /// hold, whose own code may.
    /// </summary>
    /// <param name="type">A type's id, the view's.</param>
    public bool IsHandedOn(string type) => _handedOn.Value.Contains(type);

    /// <summary>
    /// Why something the graph does not link may be what makes or calls the declaration <paramref name="id"/> names, as a
    /// doubt says it: of a type that may be made, runs no tests and is no program's own, where nothing linked makes or
    /// names it and it is handed on (<see cref="IsHandedOn"/>) or its language's code finds declarations as it runs - and,
    /// where a mark of its own says what finds it, where nothing but tests does; of a member in no type, where such a mark
    /// is on it and nothing but tests names it; and of a use of a macro where a declaration stands
    /// (<see cref="ExtractNode.TestByMacro"/>) that the link finds writes no test, for what it declares is not read. Null for
    /// any other.
    /// </summary>
    /// <param name="id">A type's or a member's id, the view's.</param>
    public string? Unlinked(string id)
    {
        // A use of a macro where a declaration stands that the link finds writes no test: what it declares is not read.
        if (_queries.PartsOf(id).Any(part => part.Node is { TestByMacro: true, Listed: null }))
        {
            return "it is a use of a macro where a declaration stands, which is not expanded, and the link finds no test its macro writes, so what it declares is not known";
        }

        var marked = _marked.Value.Contains(id);

        if (_queries.KindOfNode(id) == CodeNodeKinds.Type
            ? IsUnmade(id) || RunsTests(id) || IsTestType(id) || HeldBy(id).Any(held => _queries.PartsOf(held).Any(part => part.Node.Top)) || !(marked || IsHandedOn(id) || _reflection.Value.Languages.Contains(LanguageOf(id)))
            : !marked || _queries.PartsOf(id).Any(part => part.Node.Test || part.Node.Listed is not null || Holder(part.Node) is not null))
        {
            return null;
        }

        var own = _queries.OneDeclaration(id).ToHashSet(StringComparer.Ordinal);
        var test = IsTestCode(id);
        var tested = false;

        foreach (var step in own.Concat(own.SelectMany(HeldBy).Where(held => _queries.KindOfNode(held) == CodeNodeKinds.Member)).SelectMany(of => _queries.StepsWalked(of, Naming)))
        {
            // An edge of candidates, and a set of them, which is one step however many name it, may be of another
            // declaration of its name, which says nothing of this one.
            if (step.Confidence == CodeConfidences.Candidates || _queries.IsCandidates(step.To) || Around(step.To).Any(own.Contains))
            {
                continue;
            }

            if (!marked || test || !IsTestCode(step.To))
            {
                return null;
            }

            tested = true;
        }

        return tested ? "nothing but tests makes or names it, and a mark on it says code that does not name it may find it"
            : "nothing linked makes or names it, and code that does not name it may find it";
    }

    /// <summary>
    /// What the marks on <paramref name="ids"/>, and what those are built on, say how other code may find, by id, each
    /// once: each of them, what each member among them is declared in, and every type built on one of those.
    /// </summary>
    /// <param name="ids">Declarations, by id, of the view or not.</param>
    public IEnumerable<string> FoundWith(IEnumerable<string> ids)
        => AndBuilt(ids.SelectMany(id => _queries.PartsOf(id)
            .Where(part => part.Node.Kind == CodeNodeKinds.Member)
            .Select(part => Holder(part.Node))
            .OfType<string>()
            .Prepend(id)));

    /// <summary>The code that finds declarations as it runs and holds <paramref name="name"/> in one of its strings, by id.</summary>
    /// <param name="name">A declaration's simple name.</param>
    public IEnumerable<string> FindingByName(string name) => _reflection.Value.Named[name];

    /// <summary>Whether the code of the node <paramref name="id"/> names finds declarations as it runs.</summary>
    /// <param name="id">A node's id, the view's.</param>
    public bool Finds(string id) => _reflection.Value.Ids.Contains(id);

    /// <summary>The generated files the view keeps out of its links whose code holds <paramref name="name"/>, by path.</summary>
    /// <param name="name">A declaration's simple name.</param>
    public IEnumerable<string> GeneratedHolding(string name) => _generated.Value[name];

    /// <summary>
    /// What the generated files the view keeps out of its links read the file at <paramref name="path"/> by, as the
    /// files' join finds it (<see cref="CodeFileJoin"/>): the file, and each set of files it is in, by id.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators: one it holds, or held.</param>
    public IEnumerable<string> ReadInGenerated(string path) => _generatedReads.Value.Of(path);

    /// <summary>The generated files that read what <paramref name="id"/> names, by path; none where no such file does.</summary>
    /// <param name="id">A file's id, or a set's.</param>
    public IEnumerable<string> GeneratedReading(string id) => _generatedReads.Value.Reading(id);

    /// <summary>The declaration <paramref name="id"/> names and each it is declared in, from it out.</summary>
    private IEnumerable<string> Around(string id)
        => Walk.Visit([id], at => at, at => _queries.PartsOf(at).Select(part => Holder(part.Node)).OfType<string>(), comparer: StringComparer.Ordinal);

    /// <summary>Whether the node <paramref name="id"/> names is in a file that declares tests.</summary>
    private bool IsTestCode(string id)
        => CodeGraphIds.PathOf(id) is { } path ? _queries.TestFile(path) : _queries.PartsOf(id).Any(part => _queries.TestFile(part.Path));

    /// <summary>The types and the members marked found, with the type each such member is declared in and every type built on one.</summary>
    private HashSet<string> Marked() => FoundWith(Work.Each(_queries.Nodes).Where(id => _queries.PartsOf(id).Any(part => part.Node.Found))).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Each of <paramref name="ids"/> and every type built on one, once - a set of candidates of the bases a type may be
    /// built on gone through once, however many of its members the walk reaches, and no type itself.
    /// </summary>
    private IEnumerable<string> AndBuilt(IEnumerable<string> ids)
        => Walk.Visit(ids, id => id, id => _queries.StepsWalked(id, Built).Select(step => step.To), comparer: StringComparer.Ordinal).Where(id => !_queries.IsCandidates(id));

    private HashSet<string> HandedOn()
    {
        // The names each type writes of what it is built on: one that none of its linked bases has is of something outside.
        var written = Work.Each(_queries.Files.Keys)
            .Where(path => !_queries.IsKeptOut(path))
            .SelectMany(path => Work.Each(_queries.ExtractOf(path)?.References ?? []))
            .Where(reference => !reference.Probe && reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements or CodeEdgeKinds.MixesIn)
            .ToLookup(reference => reference.From.Whole(), reference => reference.Name, StringComparer.Ordinal);

        // The names of the members of each set of candidates of bases, told once a set however many types may be built on it.
        var named = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        var itself = Work.Each(_queries.Nodes).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Type && (_queries.PartsOf(id).Any(part => part.Node.Found) || BuiltOutside(id)));

        return AndBuilt(itself).ToHashSet(StringComparer.Ordinal);

        // A set of candidates it may be built on is one step, its members' names looked up in the set's own: so a type costs
        // what it writes and links itself, never what each set holds.
        bool BuiltOutside(string type)
        {
            var bases = _queries.StepsWalked(type, Bases).Select(step => step.To).ToList();
            var linked = bases.Where(to => !_queries.IsCandidates(to)).SelectMany(Names).ToHashSet(StringComparer.Ordinal);
            var sets = bases.Where(_queries.IsCandidates).Select(NamesIn).ToList();

            return written[type].Any(name => !linked.Contains(name) && !sets.Exists(set => set.Contains(name)));
        }

        HashSet<string> NamesIn(string set)
            => named.TryGetValue(set, out var known) ? known : named[set] = _queries.StepsWalked(set, Bases).SelectMany(step => Names(step.To)).ToHashSet(StringComparer.Ordinal);

        IEnumerable<string> Names(string id) => _queries.PartsOf(id).Select(part => part.Node.Name);
    }

    private ILookup<string, string> NamesInGenerated()
        => Work.Each(_queries.KeptOutFiles)
            .Select(path => (Path: path, Extract: _queries.ExtractOf(path)))
            .SelectMany(file => Work.Each((file.Extract?.Nodes ?? []).Select(node => node.Name)
                .Concat((file.Extract?.References ?? []).Select(reference => reference.Name)))
                .Distinct(StringComparer.Ordinal)
                .Select(name => (Name: name, file.Path)))
            .ToLookup(named => named.Name, named => named.Path, StringComparer.Ordinal);

    /// <summary>
    /// What the generated files a view keeps out of its links read: their strings and the paths their code makes, joined
    /// to the tree as those of the files it links are. Where the view keeps the join its link made
    /// (<see cref="CodebaseGraphQueries.Join"/>), they are read against that, and the tree is not joined again - the
    /// kept-out files the view lists as it is indexed (<see cref="CodebaseGraphQueries.KeptOutFiles"/>) gone through alone,
    /// and of the sets their reading leads to those they read alone indexed, each a counted step, however many files the view
    /// holds and however many sets the rest of its code reads - a set the join holds none of the reading's own
    /// (<see cref="CodeFileJoin.ReadsOf"/>), so the join, which views over it ask from any number of threads at once, is never
    /// changed; where it does not, a view read back from the store, the tree is joined once for them.
    /// </summary>
    private sealed class GeneratedReads
    {
        private readonly CodeFileSets _sets;
        private readonly IReadOnlyDictionary<string, CodeFileNames> _names;
        private readonly ILookup<string, string> _readers;

        public GeneratedReads(CodebaseGraphQueries queries)
        {
            var kept = queries.KeptOutFiles;
            IReadOnlyList<CodeEdge> edges = [];
            Func<string, CodeFileSet?>? sets = null;
            IReadOnlyDictionary<string, CodeFileNames>? names = null;

            if (kept.Count > 0 && queries.Join is { } join)
            {
                var (read, own) = join.ReadsOf(Work.Each(kept).Select(path => new CodeGraphFile(path, queries.Files[path].Language, Read(path))));
                edges = read;
                sets = id => own.GetValueOrDefault(id) ?? join.Joined.Sets.GetValueOrDefault(id);
                names = join.Joined.Names;
            }
            else if (kept.Count > 0)
            {
                var whole = CodeFileJoin.Of([.. Work.Each(queries.Files).Select(file => new CodeGraphFile(file.Key, file.Value.Language, Read(file.Key)))]);
                edges = whole.Edges;
                sets = id => whole.Sets.GetValueOrDefault(id);
                names = whole.Names;
            }

            _names = names ?? new Dictionary<string, CodeFileNames>(StringComparer.Ordinal);
            _readers = Work.Each(edges)
                .Where(edge => edge.Kind == CodeEdgeKinds.Reads)
                .Select(edge => (edge.To, Path: CodeGraphIds.PathOf(edge.From)!))
                .Distinct()
                .ToLookup(read => read.To, read => read.Path, StringComparer.Ordinal);

            // Of the sets the generated files' reading leads to - the view's join's, or that reading's own - those the generated
            // files read alone: what any other file reads is no answer here.
            _sets = new CodeFileSets(sets is null ? [] : Work.Each(_readers).Select(read => sets(read.Key)).OfType<CodeFileSet>());

            // Of a generated file, what it reads, each the file's own; of any other, what its project takes in.
            FileExtract? Read(string path)
                => queries.ExtractOf(path) is not { } extract ? null
                    : !queries.IsKeptOut(path) ? extract with { Literals = null, Paths = null }
                    : new FileExtract([])
                    {
                        Literals = extract.Literals is null ? null : [.. extract.Literals.Select(literal => literal with { Places = [.. literal.Places.Select(place => place with { Node = null })] })],
                        Paths = extract.Paths is null ? null : [.. extract.Paths.Select(made => made with { Node = null })],
                    };
        }

        public IEnumerable<string> Of(string path)
            => _sets.Holding(path, _names.GetValueOrDefault(path)).Prepend(CodeGraphIds.FileId(path)).Where(_readers.Contains);

        public IEnumerable<string> Reading(string id) => _readers[id].Order(StringComparer.Ordinal);
    }

    /// <summary>The tests of a view.</summary>
    /// <param name="Of">Those each type declares, each with whether only a test type runs it, and whether only one built on it does.</param>
    /// <param name="InNone">Those each file declares in no type.</param>
    private sealed record Tests(ILookup<string, (string Id, bool ByType, bool BuiltOn)> Of, ILookup<string, string> InNone);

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

    /// <summary>Where a view's code finds declarations as it runs (<see cref="ExtractDynamic.Reflects"/>).</summary>
    private sealed class Reflection
    {
        public Reflection(CodebaseGraphQueries queries)
        {
            var named = new HashSet<(string Name, string Id)>();

            foreach (var (path, entry) in Work.Each(queries.Files).Where(file => !queries.IsKeptOut(file.Key)))
            {
                if (queries.ExtractOf(path) is not { } extract || !Work.Each(extract.Dynamic).Any(mark => mark.Reflects))
                {
                    continue;
                }

                // The code each mark stands in: what it finds by a name holds that in a string of its own, or one on the mark's line.
                var itself = CodeGraphIds.FileId(path);
                var finding = Work.Each(extract.Dynamic).Where(mark => mark.Reflects).Select(mark => mark.Line).Distinct().ToDictionary(line => line, line => queries.IdAtLine(path, line) ?? itself);
                var ids = finding.Values.ToHashSet(StringComparer.Ordinal);

                Ids.UnionWith(ids);
                Languages.Add(entry.Language ?? string.Empty);

                foreach (var literal in Work.Each(extract.Literals ?? []))
                {
                    var holding = Work.Each(literal.Places)
                        .Select(place => (Node: place.Node?.Whole() ?? itself, place.Line))
                        .Select(place => ids.Contains(place.Node) ? place.Node : finding.GetValueOrDefault(place.Line))
                        .OfType<string>()
                        .Distinct(StringComparer.Ordinal)
                        .ToList();

                    if (holding.Count > 0)
                    {
                        named.UnionWith(Words(literal.Value).SelectMany(word => holding.Select(id => (word, id))));
                    }
                }
            }

            Named = named.OrderBy(one => one.Id, StringComparer.Ordinal).ToLookup(one => one.Name, one => one.Id, StringComparer.Ordinal);
        }

        /// <summary>What finds them, by id: each declaration, and each file for what it does outside every one.</summary>
        public HashSet<string> Ids { get; } = new(StringComparer.Ordinal);

        /// <summary>Those by each name one of their strings holds.</summary>
        public ILookup<string, string> Named { get; }

        /// <summary>The implementations that read them.</summary>
        public HashSet<string> Languages { get; } = new(StringComparer.Ordinal);

        /// <summary>The names <paramref name="text"/> holds, each once: its runs of the characters a name is of.</summary>
        private static HashSet<string> Words(string text)
        {
            var words = new HashSet<string>(StringComparer.Ordinal);

            for (int at = 0, from = 0; at <= text.Length; at++)
            {
                if (at < text.Length && CodebaseGraphQueries.WordCharacter(text[at]))
                {
                    continue;
                }

                if (at > from)
                {
                    words.Add(text[from..at]);
                }

                from = at + 1;
            }

            return words;
        }
    }
}

/// <summary>
/// A mark that says what its code loads or runs may be any file of its projects (<see cref="ExtractDynamic.ProjectWide"/>),
/// as a change of a file below their folders meets it (<see cref="CodebaseAffectedIndex.WideAt"/>) - and one that names a
/// folder (<see cref="ExtractDynamic.Folder"/>) as whatever reaches its file meets it too (<see cref="CodebaseAffectedIndex.WideIn"/>).
/// </summary>
/// <param name="Path">The file it is in, relative to the tree with forward separators.</param>
/// <param name="Mark">The mark.</param>
/// <param name="Projects">
/// The projects whose tests it is a doubt of, by id: those its file is built with, or of the tests below the folder it names
/// (<see cref="ExtractDynamic.Folder"/>); none where that is none, and every test is in doubt.
/// </param>
/// <param name="Folders">The folders a change of a file below meets it at: its file's projects', or the tree's root where it is built with none.</param>
internal sealed record WideMark(string Path, ExtractDynamic Mark, IReadOnlyList<string> Projects, IReadOnlyList<string> Folders);
