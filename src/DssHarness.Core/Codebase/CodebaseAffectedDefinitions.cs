using System.Collections.Concurrent;
using System.Globalization;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The definitions of one name that several files of a view each hold (<see cref="ICodeGraphExtractor.DefinesForItsProgram"/>):
/// two programs of a tree may each define a <c>check</c>, which are one node of the graph and two functions. Which of them
/// a reference is bound to is told as far as the code tells it: a reference in a file that holds one is that one's, as a
/// compiler binds it; one in any other file is of the program it is built into, which a build says and no file does, so it
/// is any's. So what changes affect goes through each definition as a place of its own (<see cref="CodebaseAffectedPlaces.Defined"/>).
/// </summary>
/// <remarks>
/// The definitions of one name are told apart by their file and their id: a file that declares a name twice - a prototype
/// and its definition, one under each branch of a condition - gives the later ones a place after the id,
/// and all of them are one name here. What names them is told once a name, a step for each reference, however many files
/// define it.
/// </remarks>
/// <param name="queries">The view.</param>
internal sealed class CodebaseAffectedDefinitions(CodebaseGraphQueries queries)
{
    private readonly ConcurrentDictionary<string, bool> _defining = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Named> _named = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Named?> _ofIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ILookup<string, string>> _qualified = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ILookup<string, (int Line, string Name, IReadOnlyList<string> Targets)>> _madeIn = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Making> _making = new(StringComparer.Ordinal);

    /// <summary>One definition of a name.</summary>
    /// <param name="Path">The file that holds it, relative to the tree with forward separators.</param>
    /// <param name="Id">Its node's id.</param>
    /// <param name="GivesWay">Whether a reference beside it may be bound to another (<see cref="ICodeGraphExtractor.GivesWay"/>).</param>
    public sealed record At(string Path, string Id, bool GivesWay);

    /// <summary>What defines one name.</summary>
    /// <param name="Name">The name, as an id says it: that of the first of its nodes.</param>
    /// <param name="Ids">The ids of its nodes, those that only declare it among them.</param>
    /// <param name="Of">Its definitions, by the file that holds them.</param>
    public sealed record Named(string Name, IReadOnlyList<string> Ids, IReadOnlyDictionary<string, IReadOnlyList<At>> Of)
    {
        /// <summary>Whether several files each define it.</summary>
        public bool Several => Of.Count > 1;

        /// <summary>Whether the file at <paramref name="path"/> defines the node <paramref name="id"/> names.</summary>
        public bool Holds(string path, string id) => Of.TryGetValue(path, out var held) && held.Any(one => one.Id == id);

        /// <summary>The definitions a reference in the file at <paramref name="path"/> to the node <paramref name="id"/> names is bound to: that file's own; none where it holds none, or one a reference beside it may pass over.</summary>
        public IReadOnlyList<At> Own(string path, string id)
        {
            if (!Of.TryGetValue(path, out var held) || held.Any(one => one.GivesWay))
            {
                return [];
            }

            return held.Where(one => one.Id == id).ToList() is { Count: > 0 } itself ? itself : held;
        }
    }

    /// <summary>What defines the name of the node <paramref name="id"/>, looked for once an id, for each of its definitions asks it; null where its language has no such definitions, and of a node that is none.</summary>
    /// <param name="id">A node's id.</param>
    public Named? Of(string id) => _ofIds.GetOrAdd(id, NamedAs);

    private Named? NamedAs(string id)
    {
        if (queries.PartsOf(id) is not [var part, ..] || part.Node.Kind != CodeNodeKinds.Member || !Defining(part.Path))
        {
            return null;
        }

        return _named.GetOrAdd(NameOf(id), name =>
        {
            IReadOnlyList<string> ids = [.. Work.Each(NamesOf(part.Node.Qualified.Whole())[name]).Order(StringComparer.Ordinal)];

            return new Named(name, ids, ids
                .SelectMany(one => Work.Each(queries.PartsOf(one)).Select(at => (Id: one, At: at)))
                .Where(one => ReaderOf(one.At.Path)?.DefinesForItsProgram(one.At.Node) == true)
                .GroupBy(one => one.At.Path, StringComparer.Ordinal)
                .ToDictionary(
                    file => file.Key,
                    file => (IReadOnlyList<At>)[.. file.GroupBy(one => one.Id, StringComparer.Ordinal).Select(same => new At(file.Key, same.Key, same.Any(one => ReaderOf(file.Key)!.GivesWay(one.At.Node))))],
                    StringComparer.Ordinal));
        });
    }

    /// <summary>The ids of the nodes whose qualified name is <paramref name="qualified"/>, by the name each says (<see cref="NameOf"/>): gone through once, for a tree of programs holds a name of its own - a <c>main</c>, a static function - in each.</summary>
    private ILookup<string, string> NamesOf(string qualified)
        => _qualified.GetOrAdd(qualified, of => Work.Each(queries.QualifiedAs(of)).Distinct(StringComparer.Ordinal).ToLookup(NameOf, StringComparer.Ordinal));

    /// <summary><see cref="Of"/> where several files each define the name of <paramref name="id"/>; null otherwise.</summary>
    /// <param name="id">A node's id.</param>
    public Named? SeveralOf(string id) => Of(id) is { Several: true } named ? named : null;

    /// <summary>
    /// The files whose code of the node <paramref name="from"/> makes the references on <paramref name="lines"/> to
    /// the node <paramref name="reached"/>: its one file; of a node several hold, each whose compiler binds one there to that node, else each that names it on one of those lines - each that
    /// makes a reference there, where none does by that name, which a name for another may hide, and all of them where none
    /// makes any.
    /// </summary>
    /// <param name="from">A node's id, or a file's.</param>
    /// <param name="lines">The lines of its edges.</param>
    /// <param name="reached">The id of what they reach.</param>
    /// <param name="name">The simple name of that.</param>
    public IReadOnlyList<string> FilesMaking(string from, IReadOnlyList<int> lines, string reached, string name)
    {
        if (CodeGraphIds.PathOf(from) is { } file)
        {
            return [file];
        }

        var making = _making.GetOrAdd(from, MadeBy);

        if (making.Paths.Count < 2)
        {
            return making.Paths;
        }

        IReadOnlyList<string> files = [.. Work.Each(lines).Distinct()
            .SelectMany(line => making.ByTarget[(line, reached)].ToList() is { Count: > 0 } bound ? bound
                : making.ByName[(line, name)].ToList() is { Count: > 0 } named ? named : making.ByLine[line])
            .Distinct(StringComparer.Ordinal)];

        return files.Count > 0 ? files : making.Paths;
    }

    /// <summary>The files that hold the code of the node <paramref name="from"/>, and which references each makes.</summary>
    private Making MadeBy(string from)
    {
        // One only the compiler makes stands in no file, and is of the one that is compiled.
        if (CodeGraphGeneratedMember.Is(from))
        {
            return new Making(CodeGraphGeneratedMember.FileOf(from) is var of && queries.Files.ContainsKey(of) ? [of] : [], Nothing<(int, string)>(), Nothing<(int, string)>(), Nothing<int>());
        }

        var parts = queries.PartsOf(from);
        List<string> paths = [.. parts.Where(part => !part.Node.Prototype).Select(part => part.Path).Distinct(StringComparer.Ordinal)];

        if (paths.Count == 0)
        {
            paths = [.. parts.Select(part => part.Path).Distinct(StringComparer.Ordinal)];
        }

        var made = paths.Count < 2 ? [] : paths.SelectMany(path => _madeIn.GetOrAdd(path, ReferencesOf)[from].Select(one => (Path: path, one.Line, one.Name, one.Targets))).ToList();

        return new Making(paths, made.SelectMany(one => one.Targets.Select(target => (one.Path, one.Line, Target: target))).ToLookup(one => (one.Line, one.Target), one => one.Path), made.ToLookup(one => (one.Line, one.Name), one => one.Path), made.ToLookup(one => one.Line, one => one.Path));
    }

    private static ILookup<TKey, string> Nothing<TKey>() => Array.Empty<(TKey Key, string Path)>().ToLookup(one => one.Key, one => one.Path);

    private ILookup<string, (int Line, string Name, IReadOnlyList<string> Targets)> ReferencesOf(string path)
        => Work.Each(queries.ExtractOf(path)?.References ?? []).Where(reference => !reference.Probe)
            .ToLookup(reference => reference.From.Whole(), reference => (reference.Line, reference.Name, reference.Targets ?? []), StringComparer.Ordinal);

    /// <summary>Whether the language of the file at <paramref name="path"/> has definitions of a program's own.</summary>
    private bool Defining(string path)
        => queries.Files.GetValueOrDefault(path)?.Language is { } language && _defining.GetOrAdd(language, of => CodeGraphExtractors.OfThisBuild.Find(of) is { DefinesByProgram: true });

    private ICodeGraphExtractor? ReaderOf(string path) => Defining(path) ? CodeGraphExtractors.OfThisBuild.Find(queries.Files[path].Language!) : null;

    /// <summary><paramref name="id"/> without the place its file gave it after another of its name.</summary>
    private static string NameOf(string id)
        => id.LastIndexOf('~') is > 0 and var at && int.TryParse(id.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _) ? id[..at] : id;

    /// <summary>The files that hold a node's code, and which of them make a reference by its line, and by its line and its name.</summary>
    private sealed record Making(IReadOnlyList<string> Paths, ILookup<(int Line, string Target), string> ByTarget, ILookup<(int Line, string Name), string> ByName, ILookup<int, string> ByLine);
}
