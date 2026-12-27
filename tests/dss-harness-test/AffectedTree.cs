using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>
/// A tree of files held in memory as a sync would hold it, over this build's implementations: each file read by the one
/// that claims it and linked by the one linker. A change of it is linked again from what it was linked as before, as a
/// sync links it, so what a change reaches is asked of a graph kept up with the tree.
/// </summary>
internal sealed class AffectedTree
{
    private static readonly string Blob = new('0', 40);

    private readonly IReadOnlyDictionary<string, File> _files;
    private readonly CodeGraphLinked _linked;

    private AffectedTree(IReadOnlyDictionary<string, File> files, CodeGraphLinked? previous)
    {
        _files = files;

        var linking = files.Values.Select(file => file.Linked).ToList();
        _linked = previous is null ? CodeGraphLinker.Link(linking, TreeRoots.Any) : CodeGraphLinker.Relink(previous, linking, TreeRoots.Any);
        Queries = new CodebaseGraphQueries(Read(join: null));
    }

    /// <summary>The questions the tree answers.</summary>
    public CodebaseGraphQueries Queries { get; }

    /// <summary>The questions the tree answers as a view of a tree linked in this run answers them: keeping the join its link made (<see cref="CodebaseGraphRead.Join"/>).</summary>
    public CodebaseGraphQueries Joined => new(Read(_linked.Join));

    /// <summary>The tree of <paramref name="files"/>.</summary>
    public static AffectedTree Of(params (string Path, string Text)[] files) => new(Settled(files.ToDictionary(file => file.Path, file => Made(file.Path, file.Text), StringComparer.Ordinal)), previous: null);

    /// <summary>
    /// The tree of <paramref name="files"/>, its C# files bound by their compiler as C#'s resolver binds a project's
    /// (<see cref="BoundExtracts(ValueTuple{string, string}[])"/>); every other file read by the one that claims it.
    /// </summary>
    public static AffectedTree Bound(params (string Path, string Text)[] files) => new(Settled(BoundFiles(files, inError: false)), previous: null);

    /// <summary>The tree of <paramref name="files"/> bound as <see cref="Bound"/> binds them, with the package <paramref name="xunit"/> in place of xUnit v3's stand-in.</summary>
    public static AffectedTree BoundUnder(string xunit, params (string Path, string Text)[] files) => new(Settled(BoundFiles(files, inError: false, xunit: xunit)), previous: null);

    /// <summary>
    /// The tree of <paramref name="files"/> bound as <see cref="Bound"/> binds them, of which code the compiler cannot bind is
    /// what the row is of: the one bound tree a file in error is taken into.
    /// </summary>
    public static AffectedTree BoundInError(params (string Path, string Text)[] files) => new(Settled(BoundFiles(files, inError: true)), previous: null);

    /// <summary>
    /// The tree of <paramref name="files"/> bound as <see cref="Bound"/> binds one, built by the project files among them - each
    /// compiling the C# files of its folder and below, as an SDK project does - in place of one project of every C# file: the
    /// tree of a row of more than one assembly.
    /// </summary>
    public static AffectedTree BoundByProjects(params (string Path, string Text)[] files) => new(Settled(BoundFiles(files, inError: false, byProjects: true)), previous: null);

    /// <summary>
    /// What C#'s resolver reads of each C# file of <paramref name="files"/>, by its path: the C# files written to a folder of
    /// their own beside one SDK project at its root that compiles every one of them (<see cref="TreeProject"/>), bound as a sync
    /// binds a tree - C#'s resolver asking the build tool's double, the one every row asks (<see cref="CSharpTrees.BindAsync"/>),
    /// its restore, its properties and its compiler command line. The other files - a project file of the tree among them -
    /// are no part of that build: what they say is read by the implementation that claims them alone. Refused where the
    /// compiler cannot bind a reference of one, its words said, as a fixture is what it is of alone.
    /// </summary>
    public static IReadOnlyDictionary<string, FileExtract> BoundExtracts(params (string Path, string Text)[] files) => BoundExtracts(files, inError: false);

    /// <summary>
    /// What C#'s resolver reads of each C# file of <paramref name="files"/>, as <see cref="BoundExtracts(ValueTuple{string, string}[])"/>
    /// reads them, their project compiling them in the C# <paramref name="language"/> names - its <c>LangVersion</c>, <c>preview</c>
    /// among them.
    /// </summary>
    public static IReadOnlyDictionary<string, FileExtract> BoundExtractsIn(string language, params (string Path, string Text)[] files) => BoundExtracts(files, inError: false, language: language);

    /// <summary>
    /// What C#'s resolver reads of each C# file of <paramref name="files"/>, as <see cref="BoundExtracts(ValueTuple{string, string}[])"/>
    /// reads them, built by the project files among them as <see cref="BoundByProjects"/> builds them: the extracts of a row of
    /// more than one assembly.
    /// </summary>
    public static IReadOnlyDictionary<string, FileExtract> BoundExtractsByProjects(params (string Path, string Text)[] files) => BoundExtracts(files, inError: false, byProjects: true);

    /// <summary>
    /// What C#'s resolver reads of each C# file of <paramref name="files"/>, a file in error taken where <paramref name="inError"/>
    /// says so: built by the project files among them where <paramref name="byProjects"/> says so, else by one project of them all,
    /// compiled in the C# <paramref name="language"/> names, its framework's default where null.
    /// </summary>
    private static IReadOnlyDictionary<string, FileExtract> BoundExtracts(IReadOnlyList<(string Path, string Text)> files, bool inError, bool byProjects = false, string? language = null)
        => BoundTree(files, inError, byProjects, language).Extracts;

    /// <summary>
    /// What <see cref="BoundExtracts(IReadOnlyList{ValueTuple{string, string}}, bool, bool, string?)"/> reads, with the file of
    /// each project that compiled them whose own code says anything - generated code the graph keeps out, what a generator wrote -
    /// by its path and its text: what that code reaches is on its extract, as a sync keeps it.
    /// </summary>
    private static (IReadOnlyDictionary<string, FileExtract> Extracts, IReadOnlyList<(string Path, string Text, ExtractBuilt Built)> Projects) BoundTree(IReadOnlyList<(string Path, string Text)> files, bool inError, bool byProjects, string? language, string xunit = "xunit.v3")
    {
        var sources = files.Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal) || RazorDouble.Is(file.Path)).ToList();
        var program = sources.Where(file => !RazorDouble.Is(file.Path)).Any(file => CSharpSyntaxTree.ParseText(file.Text).GetCompilationUnitRoot().Members.Any(member => member is GlobalStatementSyntax));
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        (string Path, string Text)[] projects = byProjects ? [.. files.Where(file => file.Path.EndsWith(".csproj", StringComparison.Ordinal))] : [(TreeProject, (Tree(program, language, xunit) with { Razor = sources.Any(file => RazorDouble.Is(file.Path)) }).Text)];
        var text = projects.ToDictionary(project => project.Path, project => project.Text, StringComparer.Ordinal);
        var binding = CSharpTrees.BindingAsync(build, temp, CSharpTrees.Write(temp, [.. projects, .. sources]), path => text.TryGetValue(path, out var project) ? Made(path, project).Extract : null).GetAwaiter().GetResult();
        var bound = binding.Files;
        var own = binding.Projects
            .Where(project => project.Value.Extract.Built is { } built && (built.Reaches.Count > 0 || built.Files.Count > 0 || built.Dynamic is not null || built.Edges is not null || built.Types is not null))
            .Select(project => (project.Key, text[project.Key], project.Value.Extract.Built!))
            .ToList();

        // Generated code the graph keeps out is compiled by the project and bound by none: it is read as any other file is.
        var extracts = sources.Where(file => bound.ContainsKey(file.Path)).ToDictionary(file => file.Path, file => bound[file.Path].Extract, StringComparer.Ordinal);
        var errors = extracts.OrderBy(file => file.Key, StringComparer.Ordinal)
            .SelectMany(file => file.Value.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.InError).Select(mark => $"{file.Key}:{mark.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {mark.Why}"))
            .ToList();

        return inError || errors.Count == 0
            ? (extracts, own)
            : throw new InvalidOperationException($"A bound fixture does not compile - make it compile, or bind it by BoundInError where its error is what the row is of: {string.Join("; ", errors)}");
    }

    /// <summary>The project file every bound tree's C# files are compiled by, at its root.</summary>
    private const string TreeProject = "Tree.csproj";

    /// <summary>
    /// The project every bound tree's C# files are compiled by: a program where <paramref name="program"/> says one of them holds
    /// top-level statements, a library otherwise; with the usings an SDK project gives every file, and the packages the double
    /// serves of xUnit v3's attributes and assertions, the dependency injection, System.CommandLine, and the libraries whose
    /// scanners C#'s resolver models (<see cref="LibraryStandIns"/>); in the C# <paramref name="language"/> names, its framework's
    /// default where null.
    /// </summary>
    private static MsbuildProject Tree(bool program, string? language = null, string xunit = "xunit.v3")
        => new() { Exe = program, LangVersion = language, Packages = [xunit, "Microsoft.Extensions.DependencyInjection", "System.CommandLine", LibraryStandIns.Package] };

    /// <summary>The bound tree with each of <paramref name="files"/> added, or its text changed, every C# file bound again.</summary>
    public AffectedTree BoundWith(params (string Path, string Text)[] files)
        => new(Settled(BoundFiles([.. _files.Where(file => !files.Any(other => other.Path == file.Key)).Select(file => (file.Key, file.Value.Text!)), .. files], inError: false)), _linked);

    /// <summary>
    /// The bound tree as a sync by paths makes it of each of <paramref name="files"/>, added or changed: the tree they make is
    /// bound - built by the project files among it where <paramref name="byProjects"/> says so - and those files take what it
    /// binds of them, each project's file too, whose own code a sync reads again with its build; every other file keeps the
    /// extract it was linked with before, and the tree is linked again from that link, as a link of the named paths alone is.
    /// </summary>
    public AffectedTree BoundByPaths(bool byProjects, params (string Path, string Text)[] files)
    {
        var bound = BoundFiles([.. _files.Where(file => !files.Any(other => other.Path == file.Key)).Select(file => (file.Key, file.Value.Text!)), .. files], inError: false, byProjects);

        return new(
            Settled(bound.ToDictionary(file => file.Key, file => files.Any(named => named.Path == file.Key) || !_files.TryGetValue(file.Key, out var was) || !was.Bound ? file.Value : was, StringComparer.Ordinal)),
            _linked);
    }

    /// <summary>The tree with each of <paramref name="files"/> added, or its text changed.</summary>
    public AffectedTree With(params (string Path, string Text)[] files)
        => new(
            Settled(_files.Where(file => !files.Any(other => other.Path == file.Key)).Select(file => (file.Key, file.Value)).Concat(files.Select(file => (Key: file.Path, Value: Made(file.Path, file.Text))))
                .ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal)),
            _linked);

    /// <summary>The tree with each of <paramref name="files"/> added, as its extract says it is, in no language's words: what the core reads of one, whatever makes it.</summary>
    public AffectedTree With(params (string Path, FileExtract Extract)[] files)
        => new(_files.Concat(files.Select(file => KeyValuePair.Create(file.Path, Made(file.Path, file.Extract)))).ToDictionary(StringComparer.Ordinal), _linked);

    /// <summary>
    /// The tree with the file at <paramref name="path"/> bound to nothing with <paramref name="why"/>, as the graph's service
    /// binds one its resolver cannot bind (<see cref="FileExtract.UnboundBy(string, bool)"/>): its declarations kept, no reference of it linked.
    /// </summary>
    public AffectedTree Unbound(string path, string why) => Rebound(path, extract => extract.UnboundBy(why));

    /// <summary>The tree with the file at <paramref name="path"/> bound to nothing with its whole project, as its resolver lacked <paramref name="lack"/> to bind it.</summary>
    public AffectedTree Lacking(string path, ExtractLack lack) => Rebound(path, extract => extract.UnboundBy(lack));

    /// <summary>
    /// The tree with <paramref name="built"/> what the own code of the project at <paramref name="path"/> reaches, as its
    /// resolver may say it: kept on its file's extract as that file is read again (<see cref="Settled"/>).
    /// </summary>
    public AffectedTree Building(string path, ExtractBuilt built)
        => new(_files.Where(file => file.Key != path).Append(new(path, WithBuilt(_files[path], built))).ToDictionary(StringComparer.Ordinal), _linked);

    /// <summary><paramref name="file"/>, a project's, with <paramref name="built"/> what its own code reaches, said of it as it is read again too.</summary>
    private static File WithBuilt(File file, ExtractBuilt built)
    {
        Assert.Null(built.Problem());
        var extract = file.Extract! with { Built = built };
        return file with { Linked = file.Linked with { Extract = extract }, Extract = extract };
    }

    /// <summary>The tree with the extract its resolver gave the file at <paramref name="path"/> made <paramref name="bound"/> of it, as a resolver may answer.</summary>
    public AffectedTree Rebound(string path, Func<FileExtract, FileExtract> bound)
    {
        var file = _files[path];
        var extract = bound(file.Extract!);

        return new(_files.Where(one => one.Key != path).Append(new(path, file with { Linked = file.Linked with { Extract = extract }, Extract = extract })).ToDictionary(StringComparer.Ordinal), _linked);
    }

    /// <summary>The tree with each of <paramref name="paths"/> taken out.</summary>
    public AffectedTree Without(params string[] paths) => new(Settled(_files.Where(file => !paths.Contains(file.Key)).ToDictionary(StringComparer.Ordinal)), _linked);

    /// <summary>The tree with the file at <paramref name="path"/> held in <paramref name="state"/>, as a sync holds one it does not read, with <paramref name="why"/>.</summary>
    public AffectedTree Held(string path, string state, string? why = null)
        => new(
            _files.Where(file => file.Key != path).Append(new(path, new File(new CodeGraphFileEntry(Blob, state, 1) { Why = why }, new CodeGraphFile(path, null, null), null)))
                .ToDictionary(StringComparer.Ordinal),
            _linked);

    /// <summary>The tree with the file at <paramref name="path"/> read by the fallback, as where <c>codebaseGraph.languages</c> leaves out what claims it.</summary>
    public AffectedTree LeftOut(string path)
        => new(
            _files.Where(file => file.Key != path).Append(new(path, Made(path, string.Empty, CodeGraphExtractors.OfThisBuild.Fallback)))
                .ToDictionary(StringComparer.Ordinal),
            _linked);

    /// <summary>What of the code this tree holds otherwise than <paramref name="before"/>, as a comparison of the files that differ tells it (<see cref="CodebaseCodeChanges"/>).</summary>
    public IReadOnlyList<GraphAffecting> ChangesSince(AffectedTree before)
    {
        var (sides, bound) = SidesSince(before);
        return CodebaseCodeChanges.OfAsync(sides, before.Queries, Queries, bound, relinked: null, path => Task.FromResult(Side(this, path))).GetAwaiter().GetResult();
    }

    /// <summary>Both sides of each file whose text <paramref name="before"/> holds otherwise, read to be compared, and each file whose extract it does.</summary>
    public (IReadOnlyList<CodeComparedSides> Sides, IReadOnlyList<(string Path, FileExtract? Then, FileExtract? Now)> Bound) SidesSince(AffectedTree before)
    {
        var paths = before._files.Keys.Union(_files.Keys).Order(StringComparer.Ordinal).ToList();

        return (
            [
                .. paths.Where(path => before._files.GetValueOrDefault(path)?.Text != _files.GetValueOrDefault(path)?.Text).Select(path =>
                {
                    var language = (_files.GetValueOrDefault(path) ?? before._files[path]).Entry.Language;
                    var reader = CodeGraphExtractors.OfThisBuild.Find(language!)!;
                    return new CodeComparedSides(path, Side(before, path), Side(this, path)) { Language = language, Compiled = (reader.CompiledTo ?? language) == CSharpExtractor.Name, Built = reader.BuiltBy is not null, Named = reader.NamesByPath, ImportsRun = reader.ImportsRun };
                }),
            ],
            [
                .. paths.Select(path => (path, before._files.GetValueOrDefault(path)?.Linked.Extract, _files.GetValueOrDefault(path)?.Linked.Extract)).Where(file => !ReferenceEquals(file.Item2, file.Item3)),
            ]);
    }

    /// <summary>Whether it holds a file at <paramref name="path"/>.</summary>
    public bool Has(string path) => _files.ContainsKey(path);

    /// <summary>The file at <paramref name="path"/> of <paramref name="tree"/> read as a side of a change is: under the units its declarations are named under, each one's own code told.</summary>
    private static FileExtract? Side(AffectedTree tree, string path)
    {
        if (tree._files.GetValueOrDefault(path) is not { Text: { } text } file)
        {
            return null;
        }

        var reader = CodeGraphExtractors.OfThisBuild.Find(file.Entry.Language!)!;
        var input = new CodeFileInput(path, text) { Compared = true, Builds = file.Extract?.Builds ?? [], Units = [.. (file.Extract?.Nodes ?? []).Select(node => CSharpIds.AssemblyOf(node.Id.Whole())).OfType<string>().Distinct(StringComparer.Ordinal)], Type = (file.Extract?.Nodes ?? []).FirstOrDefault(node => node.Kind == CodeNodeKinds.Type)?.Qualified.Whole() };
        var extract = reader.Extract(input);
        return extract.Codes is null ? CodeOwnCode.Told(extract, reader.TokensOf(input) ?? []) : extract;
    }

    /// <summary>The text of the file at <paramref name="path"/>.</summary>
    public string TextOf(string path) => _files[path].Text!;

    /// <summary>What <paramref name="changes"/> affect, where none changed what leads to or from what it names: the tree was as it is.</summary>
    public CodebaseAffected Affected(params GraphAffecting[] changes) => AffectedSince(this, changes);

    /// <summary>What <paramref name="changes"/> affect, made together of <paramref name="before"/>, the tree without them.</summary>
    public CodebaseAffected AffectedSince(AffectedTree before, params GraphAffecting[] changes) => CodebaseAffected.Of(Queries, changes, [before.Before(this, changes)]);

    /// <summary>What <paramref name="changes"/> changed was in this tree, as far as it is so no more in <paramref name="after"/>, the tree with them.</summary>
    public GraphBefore Before(AffectedTree after, params GraphAffecting[] changes) => CodebaseAffected.Before(Queries, after.Queries, changes);

    /// <summary>What a change of the declaration <paramref name="id"/> affects, or, where it names none, of the file at <paramref name="path"/>.</summary>
    public CodebaseAffected Affected(string path, string? id = null) => Affected(new GraphAffecting(path) { Id = id });

    /// <summary>
    /// What taking out the declaration <paramref name="id"/>, or the file at <paramref name="path"/> where it names none,
    /// affects: <paramref name="after"/> is the tree without it.
    /// </summary>
    public CodebaseAffected AffectedWithout(AffectedTree after, string path, string? id = null) => after.AffectedSince(this, new GraphAffecting(path) { Id = id });

    /// <summary>Each of <paramref name="tests"/> by its id, after the type that runs it where that is not the one that declares it, in order.</summary>
    public static IReadOnlyList<string> Named(IEnumerable<GraphAffectedTest> tests)
        => [.. tests.Select(test => test.RunBy is { } type && !test.Id.StartsWith($"{type}.", StringComparison.Ordinal) ? $"{type} runs {test.Id}" : test.Id).Order(StringComparer.Ordinal)];

    /// <summary>Each step out of the node <paramref name="id"/> over an edge a reference is of, a dispatch's among them.</summary>
    public static IEnumerable<GraphStep> Out(CodebaseGraphQueries queries, string id) => queries.Steps(id, [.. CodeEdgeKinds.Referenced.Append(CodeEdgeKinds.Dispatches).Select(kind => (GraphSide.Out, kind))]);

    /// <summary>The steps of a path, a line each: the first node's name and what became of it, then each step's name and how it stands to the one before.</summary>
    public static IReadOnlyList<string> Said(IEnumerable<GraphAffectedStep> path) => [.. path.Select(step => $"{step.Name} {step.Said}")];

    /// <summary>
    /// Each of <paramref name="files"/>, its C# files bound by their compiler as one project's (<see cref="Bound"/>) - one its
    /// extract says is generated kept out of the links as a sync keeps it, read as its reader reads it - and each project of them
    /// whose own code says anything with what that code reaches on its file's extract: the one that compiles every bound tree
    /// (<see cref="TreeProject"/>) a file of the tree where it does.
    /// </summary>
    private static Dictionary<string, File> BoundFiles(IReadOnlyList<(string Path, string Text)> files, bool inError, bool byProjects = false, string xunit = "xunit.v3")
    {
        var (bound, projects) = BoundTree(files, inError, byProjects, language: null, xunit);
        var tree = files.Where(file => !projects.Any(project => project.Path == file.Path)).ToDictionary(
            file => file.Path,
            file => bound.TryGetValue(file.Path, out var extract)
                ? new File(
                    new CodeGraphFileEntry(Blob, extract.Generated is null ? CodeFileStates.Parsed : CodeFileStates.Generated, file.Text.Length) { Language = LanguageOf(file.Path), Lines = CodeText.Of(file.Text).Lines.Count, Extract = CodeGraphIds.ExtractName(Blob, file.Path, LanguageOf(file.Path), CodeGraphExtractors.OfThisBuild.Find(LanguageOf(file.Path))!.Version, "bound:tree"), Settings = "bound:tree" },
                    new CodeGraphFile(file.Path, LanguageOf(file.Path), extract.Generated is null ? extract : null),
                    extract)
                {
                    Text = file.Text,
                    Bound = true,
                }
                : Made(file.Path, file.Text),
            StringComparer.Ordinal);

        foreach (var (path, text, built) in projects)
        {
            tree[path] = WithBuilt(Made(path, text), built);
        }

        return tree;

        static string LanguageOf(string path) => RazorDouble.Is(path) ? RazorExtractor.Name : CSharpExtractor.Name;
    }

    private static File Made(string path, FileExtract extract)
    {
        const string Toy = "toy";
        var lines = extract.Nodes.Select(node => node.End).DefaultIfEmpty(1).Max();

        Assert.Null(extract.Problem(Toy, lines));

        return new File(
            new CodeGraphFileEntry(Blob, CodeFileStates.Parsed, 1) { Language = Toy, Lines = lines, Extract = CodeGraphIds.ExtractName(Blob, path, Toy, 1) },
            new CodeGraphFile(path, Toy, extract),
            extract);
    }

    /// <summary>
    /// <paramref name="files"/>, each read with the settings the configurations among them give it, as a sync links a tree
    /// (<see cref="CodeGraphSettings"/>): each read with others read again with these.
    /// </summary>
    private static Dictionary<string, File> Settled(Dictionary<string, File> files)
    {
        // C and C++ are bound together by clang, as a sync binds them: once more wherever one of them came, went or changed.
        if (files.Any(file => ClangTrees.Is(file.Key) && file.Value is { Bound: false, Text: not null }))
        {
            files = WithClang(files);
        }

        var settings = CodeGraphSettings.Of(files.Select(file => (file.Key, file.Value.Extract)), []);

        return files.ToDictionary(
            file => file.Key,
            file => !file.Value.Bound && file.Value.Text is { } text && file.Value.Entry.Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language) is { } reader
                && settings.For(file.Key, reader.Takes) is var given && given.Digest != file.Value.Entry.Settings
                    ? Again(file.Value, Made(file.Key, text, reader, given))
                    : file.Value,
            StringComparer.Ordinal);

        // A file read again keeps what its project's own code reaches, which its text does not say.
        static File Again(File was, File now) => was.Extract?.Built is { } built ? WithBuilt(now, built) : now;
    }

    /// <summary><paramref name="files"/> with each C and C++ file bound by clang with the others (<see cref="ClangTrees.Extracts"/>).</summary>
    private static Dictionary<string, File> WithClang(Dictionary<string, File> files)
    {
        var held = files.Where(file => file.Value.Text is not null).Select(file => (file.Key, file.Value.Text!)).ToList();
        var read = held.Where(file => ClangTrees.Is(file.Key)).ToDictionary(file => file.Key, file => Made(file.Key, file.Item2), StringComparer.Ordinal);
        var bound = ClangTrees.Extracts(held, path => read[path].Extract!);

        return files.ToDictionary(
            file => file.Key,
            file => bound.TryGetValue(file.Key, out var extract) ? read[file.Key] with { Linked = file.Value.Linked with { Extract = extract }, Extract = extract, Bound = true } : file.Value,
            StringComparer.Ordinal);
    }

    private static File Made(string path, string text, ICodeGraphExtractor? reader = null, GivenSettings? settings = null)
    {
        CodeText held = text;
        var extractor = reader ?? CodeGraphExtractors.OfThisBuild.Route(path, held).Extractor ?? throw new InvalidOperationException($"Nothing reads {path}.");
        var input = new CodeFileInput(path, held) { Settings = settings?.Settings ?? [] };
        var digest = settings?.Digest;
        var extract = extractor.Extract(input).WithDigests(held);

        Assert.Null(extract.Problem(extractor.Language, input.Lines.Count));

        var state = extract.Generated is not null ? CodeFileStates.Generated
            : extractor.Claims.Fallback ? CodeFileStates.Listed
            : extractor.Outlines ? CodeFileStates.Outlined
            : CodeFileStates.Parsed;

        return new File(
            new CodeGraphFileEntry(Blob, state, text.Length) { Language = extractor.Language, Lines = input.Lines.Count, Extract = CodeGraphIds.ExtractName(Blob, path, extractor.Language, extractor.Version, digest), Settings = digest },
            new CodeGraphFile(path, extractor.Language, state == CodeFileStates.Generated ? null : extract),
            extract)
        {
            Text = text,
        };
    }

    private CodebaseGraphRead Read(CodeFileJoin? join)
    {
        var symbols = CodeGraphSymbolsFile.Of(_linked, Blob);

        return new CodebaseGraphRead(
            "base",
            TreeRoots.Any,
            head: null,
            _files.ToDictionary(file => file.Key, file => file.Value.Entry, StringComparer.Ordinal),
            linked: null,
            _files.Where(file => file.Value.Extract is not null).ToDictionary(file => file.Key, file => file.Value.Extract!, StringComparer.Ordinal),
            () => symbols,
            (_, _, _) => null,
            join);
    }

    /// <summary>One file: its entry, what the linker is given of it, and its extract, which a file left out of the link has too.</summary>
    private sealed record File(CodeGraphFileEntry Entry, CodeGraphFile Linked, FileExtract? Extract)
    {
        /// <summary>Its text, where it was read.</summary>
        public string? Text { get; init; }

        /// <summary>Whether its compiler bound it (<see cref="AffectedTree.Bound"/>): read again by its resolver alone, never by the reader that claims it.</summary>
        public bool Bound { get; init; }
    }
}
