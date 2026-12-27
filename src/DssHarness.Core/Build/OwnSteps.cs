using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// The steps of a build of CMake's that ninja or make makes that run commands of the project's own, by what each takes in: its inputs, the places its command names, and what it said it read as it ran. A place of the
/// tree is told by how it is spelt and by where its links lead, as the tree tells its files.
/// </summary>
internal sealed class OwnSteps
{
    /// <summary>The rule such a step runs by.</summary>
    internal const string Rule = "CUSTOM_COMMAND";

    private readonly StringComparer _paths;
    private readonly StringComparison _comparison;
    private readonly RealPaths _real;
    private readonly string _build;

    /// <summary>The tree's root, as it is spelt and as it is.</summary>
    private readonly IReadOnlyList<string> _roots;
    private readonly Dictionary<string, List<NinjaEdge>> _takenBy;
    private readonly Dictionary<string, List<NinjaEdge>> _namedBy;
    private readonly IReadOnlyList<NinjaEdge> _edges;
    private readonly HashSet<NinjaEdge> _saying = new(ReferenceEqualityComparer.Instance);

    /// <summary>Those of <paramref name="made"/>.</summary>
    /// <param name="files">Follows links.</param>
    /// <param name="made">The build's manifest.</param>
    /// <param name="now">Its directory and its tree, whole.</param>
    /// <param name="system">The system it is run on.</param>
    /// <param name="paths">How two of its paths compare.</param>
    internal OwnSteps(IFileSystem files, NinjaManifest made, (string Build, string Tree) now, PlatformId system, StringComparer paths)
    {
        (_paths, _comparison, _real, _build, _edges) = (paths, PathCase.ComparisonOf(paths), new(files), now.Build, [.. made.Edges]);
        _roots = [.. new[] { now.Tree, _real.Of(now.Tree) }.Distinct(paths)];
        _takenBy = new(paths);
        _namedBy = new(paths);

        var whole = IncludeSearch.WholeFrom(now.Build);

        foreach (var edge in made.Edges.Where(edge => edge.Rule == Rule))
        {
            MaySayMore |= edge.Deps is not null;

            foreach (var place in Work.Each(edge.Inputs).Select(whole).OfType<string>().SelectMany(PlacesOf).Distinct(paths))
            {
                Into(_takenBy, place).Add(edge);
            }

            // What it makes is no more taken in for being named.
            var makes = edge.Outputs.Select(whole).OfType<string>().ToHashSet(paths);

            foreach (var place in Work.Each(NamedBy(edge, now.Build, system)).Where(place => !makes.Contains(place)).SelectMany(PlacesOf).Distinct(paths))
            {
                Into(_namedBy, place).Add(edge);
            }
        }
    }

    /// <summary>Whether one of them says what it read only as it ran.</summary>
    internal bool MaySayMore { get; }

    /// <summary>Each place their commands name, with the steps that do.</summary>
    internal IReadOnlyDictionary<string, List<NinjaEdge>> Named => _namedBy;

    /// <summary>Takes it that <paramref name="edge"/> said it read <paramref name="file"/>, whole.</summary>
    internal void Said(NinjaEdge edge, string file)
    {
        _ = _saying.Add(edge);

        foreach (var place in PlacesOf(file))
        {
            Into(_takenBy, place).Add(edge);
        }
    }

    /// <summary>Whether one may take in one of <paramref name="changed"/>, from the tree's root: it names one, or a directory that holds one, or says what it read only as it ran.</summary>
    internal bool MayTake(IReadOnlyList<string> changed) => changed.Count > 0 && (MaySayMore || changed.Any(file => Taking(file).Any() || Holding(file) is not null));

    /// <summary>Each program the build links that one of them runs or takes in, whole.</summary>
    internal IEnumerable<string> Programs()
        => _edges.Where(CMakeNinjaRule.LinksAProgram).SelectMany(edge => Work.Each(edge.Outputs)).Select(IncludeSearch.WholeFrom(_build)).OfType<string>().Where(file => _takenBy.ContainsKey(file) || _namedBy.ContainsKey(file));

    /// <summary>Each step that takes in the file at <paramref name="name"/>, from the tree's root, once: one its command names and its inputs do not is read by it all the same.</summary>
    internal IEnumerable<NinjaEdge> Taking(string name) => _roots.SelectMany(root => At(SpeltPath.ByName(name, root))).Distinct<NinjaEdge>(ReferenceEqualityComparer.Instance);

    /// <summary>Each step that takes in the file of the build at <paramref name="file"/>, whole, once.</summary>
    internal IEnumerable<NinjaEdge> TakingOfTheBuild(string file) => At(file).Distinct<NinjaEdge>(ReferenceEqualityComparer.Instance);

    /// <summary>The nearest directory of the tree that holds the file at <paramref name="name"/> and that a command names whose step does not say what it reads, with those steps; null where there is none.</summary>
    internal (string Directory, IReadOnlyList<NinjaEdge> Edges)? Holding(string name)
    {
        for (var end = name.LastIndexOf('/'); end > 0; end = name.LastIndexOf('/', end - 1))
        {
            var directory = name[..end];

            if (_roots.SelectMany(root => _namedBy.GetValueOrDefault(SpeltPath.ByName(directory, root), [])).Where(edge => !_saying.Contains(edge)).Distinct<NinjaEdge>(ReferenceEqualityComparer.Instance).ToList() is { Count: > 0 } edges)
            {
                return (directory, edges);
            }
        }

        return null;
    }

    private IEnumerable<NinjaEdge> At(string place) => _takenBy.GetValueOrDefault(place, []).Concat(_namedBy.GetValueOrDefault(place, []));

    /// <summary>A place as it is spelt, and, where it is of the tree and none of the build's own, where its links lead.</summary>
    private IEnumerable<string> PlacesOf(string place)
    {
        yield return place;

        if (!SpeltPath.Holds(_build, place, _comparison) && _roots.Any(root => SpeltPath.Holds(root, place, _comparison)) && _real.Of(place) is var real && !_paths.Equals(real, place))
        {
            yield return real;
        }
    }

    /// <summary>Each place a word of a step's command names, whole: by itself, after its <c>=</c>, or as a compiler is given a directory.</summary>
    private static IEnumerable<string> NamedBy(NinjaEdge edge, string directory, PlatformId system)
        => NamedLibraries.WordsOf(edge.Command, system)
            .Select(word => word.StartsWith("-I", StringComparison.Ordinal) ? word[2..] : word[(word.IndexOf('=') + 1)..])
            .Where(word => word.Length > 0)
            .Select(word => SpeltPath.Whole(word, directory))
            .OfType<string>()
            .Select(Path.TrimEndingDirectorySeparator);

    private static List<NinjaEdge> Into(Dictionary<string, List<NinjaEdge>> of, string key)
    {
        if (!of.TryGetValue(key, out var held))
        {
            of[key] = held = [];
        }

        return held;
    }
}
