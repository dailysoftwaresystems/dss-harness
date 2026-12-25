using DssHarness.Core.FileSystem;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>What pytest gave one test, as the graph names it.</summary>
internal sealed record PythonTestUse
{
    /// <summary>The test's node, by its id.</summary>
    public string Test { get; init; } = string.Empty;

    /// <summary>The node of each fixture it is given, or its outside id, by the name it is asked for by.</summary>
    public IReadOnlyDictionary<string, string> Fixtures { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>What pytest said of one file's tests.</summary>
internal sealed record PythonTestFile
{
    /// <summary>What pytest's answer was made of (<see cref="PythonFixtures.KeysOf"/>).</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Each test of it that is given a fixture.</summary>
    public IReadOnlyList<PythonTestUse> Uses { get; init; } = [];
}

/// <summary>
/// Which fixture each name a test or a fixture asks for is, by what pytest gave the tests (<see cref="PytestFixtures"/>): a test's by
/// its own answer, a class's or a module's by each test of it, and one fixture's by each test given that fixture, for which one
/// a name is may differ from test to test. A fixture that asks for one of its own name, in whose place it stands, is told nothing
/// of: pytest names the one that stands first alone.
/// </summary>
internal sealed class PythonFixtures
{
    /// <summary>What no test's answer names, of a project pytest was not asked of.</summary>
    public static PythonFixtures None { get; } = new([], _ => null);

    private readonly Dictionary<(string From, string Name), SortedSet<string>> _given = [];
    private readonly Dictionary<string, SortedDictionary<string, string>> _unasked = new(StringComparer.Ordinal);

    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>Put together from what pytest gave each test. A step for each name each test, what holds it and each fixture it is given asks for.</summary>
    /// <param name="uses">The tests.</param>
    /// <param name="asks">What a node asks for and what holds it, by its id; null of none the graph holds.</param>
    public PythonFixtures(IEnumerable<PythonTestUse> uses, Func<string, (IReadOnlyList<string> Names, string? Holder)?> asks)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(asks);

        foreach (var use in uses)
        {
            var named = new HashSet<string>(StringComparer.Ordinal);
            _told.Add(use.Test);

            for (var from = use.Test; from is not null && asks(from) is var (names, holder); from = holder)
            {
                Give(from, names);
            }

            foreach (var fixture in use.Fixtures.Values.Distinct(StringComparer.Ordinal))
            {
                if (asks(fixture) is var (names, _))
                {
                    Give(fixture, names);
                }
            }

            // What it is given and nothing it holds asks for is used for it all the same: an autouse fixture.
            foreach (var (name, fixture) in Work.Each(use.Fixtures).Where(given => !named.Contains(given.Key) && !CodeGraphOutside.Is(given.Value)))
            {
                (_unasked.TryGetValue(use.Test, out var held) ? held : _unasked[use.Test] = new(StringComparer.Ordinal))[name] = fixture;
            }

            void Give(string from, IReadOnlyList<string> names)
            {
                foreach (var name in Work.Each(names))
                {
                    named.Add(name);

                    if (use.Fixtures.TryGetValue(name, out var fixture) && fixture != from)
                    {
                        (_given.TryGetValue((from, name), out var held) ? held : _given[(from, name)] = new(StringComparer.Ordinal)).Add(fixture);
                    }
                }
            }
        }
    }

    /// <summary>The fixtures the name <paramref name="name"/> is where the node <paramref name="from"/> asks for it; none where pytest named none.</summary>
    public IReadOnlyCollection<string> Of(string from, string name) => _given.TryGetValue((from, name), out var found) ? found : [];

    /// <summary>The fixtures used for the test <paramref name="test"/> that nothing asks for, by name.</summary>
    public IEnumerable<string> UsedFor(string test) => _unasked.TryGetValue(test, out var found) ? found.Values : [];

    /// <summary>
    /// <paramref name="extract"/>, bound but for its fixtures, with each name a test or a fixture asks for bound to what pytest gave it,
    /// and each fixture used for a test that asks for none; one pytest named none for is bound to nothing, said at its line with
    /// <paramref name="why"/>, but where the reader only asks whether there is one. Where the project lacks what names them
    /// (<paramref name="lack"/>), a file that asks for one is said lacking it, its other names bound all the same: every test of the
    /// project then runs where a change comes to it.
    /// </summary>
    /// <param name="extract">A file's extract.</param>
    /// <param name="why">Why one may have none.</param>
    /// <param name="lack">What the project lacks to have them named; null where pytest answered of it.</param>
    public FileExtract Bind(FileExtract extract, string why, ExtractLack? lack = null)
    {
        ArgumentNullException.ThrowIfNull(extract);

        if (!extract.References.Any(Asks) && !extract.Nodes.Any(node => _unasked.ContainsKey(node.Id.Whole())))
        {
            return extract;
        }

        var marks = new List<ExtractDynamic>();
        var edges = (extract.Edges ?? []).ToList();

        foreach (var node in Work.Each(extract.Nodes))
        {
            edges.AddRange(UsedFor(node.Id.Whole()).Select(fixture => new ExtractEdge(node.Id.Whole(), fixture, CodeEdgeKinds.Uses, node.Start)));
        }

        var references = Work.Each(extract.References).Select(reference =>
        {
            if (!Asks(reference))
            {
                return reference;
            }

            // The one name pytest keeps for what is asking, which no file declares.
            if (reference.Name == "request")
            {
                return reference with { Targets = [CodeGraphOutside.Of("_pytest", "_pytest.fixtures.FixtureRequest")] };
            }

            var found = Of(reference.From.Whole(), reference.Name);

            // Of a test it told of, a name it does not give is no fixture: a value a mark of a class it is built on gives it.
            if (found.Count == 0 && !reference.Probe && !_told.Contains(reference.From.Whole()))
            {
                marks.Add(new(reference.Line, $"the fixture {reference.Name}, bound to nothing: {why}", Unbound));
            }

            return reference with { Targets = [.. found] };
        }).ToList();

        var bound = extract with { References = references, Edges = edges.Count > 0 ? edges : null };

        return lack is not null && marks.Count > 0
            ? bound with { Lack = lack, Dynamic = [new(1, lack.Why, CodeGraphResolverMarks.Unbound), .. extract.Dynamic] }
            : bound with { Dynamic = [.. extract.Dynamic, .. marks.DistinctBy(mark => (mark.Line, mark.Why))] };
    }

    /// <summary>The kind of the marks it makes: a fixture pytest named none for.</summary>
    internal const string Unbound = "unbound-fixture";

    /// <summary>What pytest names no fixture for, said of each file it was asked of.</summary>
    internal const string NotNamed = "pytest names none a test of the file is given, or cannot collect the file";

    /// <summary>Whether <paramref name="reference"/> asks for a fixture by its name.</summary>
    internal static bool Asks(ExtractReference reference) => reference.Qualifier?.Kind == CodeQualifierKinds.Fixture || (reference is { Qualifier.Kind: CodeQualifierKinds.Own, Kind: CodeEdgeKinds.References });

    /// <summary>
    /// What pytest's answer of each file of <paramref name="paths"/> is made of: a digest of the file, of each <c>conftest.py</c> above it,
    /// and of what pytest runs by; and of every file those import, however far, as a fixture is one of a file by whatever import of an
    /// import gives it - of one that makes a fixture, or names pytest, all it holds, and of any other what it imports, so an edit of code
    /// a test calls asks pytest nothing. A step a file and an import of it, however many files of tests reach it.
    /// </summary>
    /// <param name="paths">The files' paths from the tree's root.</param>
    /// <param name="blobOf">What a file of the tree holds, by its path; null where there is none.</param>
    /// <param name="importsOf">The files of the tree a file imports.</param>
    /// <param name="extractOf">What the graph holds of a file, by its path.</param>
    /// <param name="by">What pytest runs by: its installation and its configuration.</param>
    public static IReadOnlyDictionary<string, string> KeysOf(IReadOnlyCollection<string> paths, Func<string, string?> blobOf, Func<string, IEnumerable<string>> importsOf, Func<string, FileExtract?> extractOf, string by)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(blobOf);
        ArgumentNullException.ThrowIfNull(importsOf);
        ArgumentNullException.ThrowIfNull(extractOf);

        var asked = paths.ToHashSet(StringComparer.Ordinal);
        var digests = ReachedDigests.Of(asked, file => Loads(file, asked.Contains(file), blobOf, importsOf), Holds);
        return asked.ToDictionary(path => path, path => FileContentHash.HalfOf(FileContentHash.OfText($"{by}\n{blobOf(path)}\n{digests[path]}")), StringComparer.Ordinal);

        string Holds(string file)
            => blobOf(file) is not { } blob ? string.Empty
                : IsConftest(file) || extractOf(file) is not { } extract || Work.Each(extract.Nodes).Any(node => node.SubKind == CodeSubKinds.Fixture) || extract.Imports.Any(import => import.Form == CodeImportForms.Rooted && import.Target.Split('/')[0].Contains("pytest", StringComparison.Ordinal)) ? blob
                : string.Join('\n', Work.Each(extract.Imports).Select(import => $"{import.Form} {import.Target} {import.Prefix} {string.Join(',', import.Show ?? [])} {string.Join(',', import.Hide ?? [])}"));
    }

    /// <summary>
    /// Every fixture the file of tests at <paramref name="path"/> may be given: each one a file it loads, however far, declares - by what it
    /// imports, and by the <c>conftest.py</c> of its folder and of each above it. What stands for what pytest gives its tests where pytest
    /// cannot collect it. A step a file it loads, and one for each declaration of those.
    /// </summary>
    /// <param name="path">The file's path from the tree's root.</param>
    /// <param name="blobOf">What a file of the tree holds, by its path; null where there is none.</param>
    /// <param name="importsOf">The files of the tree a file imports.</param>
    /// <param name="extractOf">What the graph holds of a file, by its path.</param>
    public static IReadOnlyList<string> Reaching(string path, Func<string, string?> blobOf, Func<string, IEnumerable<string>> importsOf, Func<string, FileExtract?> extractOf)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(blobOf);
        ArgumentNullException.ThrowIfNull(importsOf);
        ArgumentNullException.ThrowIfNull(extractOf);

        return [.. Walk.Visit([path], file => file, file => Loads(file, file == path, blobOf, importsOf), comparer: StringComparer.Ordinal)
            .SelectMany(file => Work.Each(extractOf(file)?.Nodes ?? [])).Where(node => node.SubKind == CodeSubKinds.Fixture).Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>Every file pytest loads for the files of tests <paramref name="paths"/>, however far, and each <c>conftest.py</c> it would, were it there. A step a file and an import of it.</summary>
    /// <param name="paths">The files' paths from the tree's root.</param>
    /// <param name="blobOf">What a file of the tree holds, by its path; null where there is none.</param>
    /// <param name="importsOf">The files of the tree a file imports.</param>
    public static IReadOnlyCollection<string> Loaded(IReadOnlyCollection<string> paths, Func<string, string?> blobOf, Func<string, IEnumerable<string>> importsOf)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(blobOf);
        ArgumentNullException.ThrowIfNull(importsOf);

        var tests = paths.ToHashSet(StringComparer.Ordinal);
        return [.. Walk.Visit(tests, file => file, file => Loads(file, tests.Contains(file), blobOf, importsOf), comparer: StringComparer.Ordinal)];
    }

    /// <summary>The files pytest loads with the file <paramref name="file"/>: each it imports, and the <c>conftest.py</c> beside a file of tests, or in the folder above another.</summary>
    private static IEnumerable<string> Loads(string file, bool tests, Func<string, string?> blobOf, Func<string, IEnumerable<string>> importsOf)
    {
        var folder = FolderOf(file);
        var above = !IsConftest(file) ? tests ? InFolder(folder) : null : folder.Length > 0 ? InFolder(FolderOf(folder)) : null;

        return (blobOf(file) is null ? [] : importsOf(file)).Concat(above is null ? [] : [above]);

        static string InFolder(string folder) => folder.Length == 0 ? "conftest.py" : $"{folder}/conftest.py";
    }

    private static string FolderOf(string file) => file.LastIndexOf('/') is var at and >= 0 ? file[..at] : string.Empty;

    private static bool IsConftest(string file) => file == "conftest.py" || file.EndsWith("/conftest.py", StringComparison.Ordinal);
}
