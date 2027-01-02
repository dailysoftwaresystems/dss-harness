using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// The steps of a build of CMake's that run commands of the project's own, a link and what it runs before and after it (<c>POST_BUILD</c>) among them, by what each takes in: its inputs, the places its command names, and what it said it read as it ran; and each compile of an assembler's source, by what its assembler takes in, which no code says (<see cref="AssembledObjects"/>). A place of the
/// tree is told by how it is spelt and by where its links lead, as the tree tells its files.
/// </summary>
internal sealed class OwnSteps
{
    /// <summary>The rule such a step runs by, where it is no link's.</summary>
    internal const string Rule = "CUSTOM_COMMAND";

    /// <summary>The scripts by which a framework's CMake code asks a program for its tests once it is linked (<c>gtest_discover_tests</c> and its like).</summary>
    private static readonly string[] Discovers = ["GoogleTestAddTests.cmake", "CatchAddTests.cmake", "doctestAddTests.cmake"];

    /// <summary>What such a script is told by where the tests run: a directory to run in, as one a command goes to, and nothing it reads.</summary>
    private const string RunsTestsIn = "TEST_WORKING_DIR=";

    private readonly StringComparer _paths;
    private readonly StringComparison _comparison;
    private readonly RealPaths _real;
    private readonly string _build;

    /// <summary>The tree's root, as it is spelt and as it is.</summary>
    private readonly IReadOnlyList<string> _roots;
    private readonly Dictionary<string, List<NinjaEdge>> _takenBy;
    private readonly Dictionary<string, List<NinjaEdge>> _namedBy;

    /// <summary>By a directory, each step that copies all it holds.</summary>
    private readonly Dictionary<string, List<NinjaEdge>> _copiedBy;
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
        _copiedBy = new(paths);

        var whole = IncludeSearch.WholeFrom(now.Build);
        var programs = _edges.Where(CMakeNinjaRule.LinksAProgram).SelectMany(edge => Work.Each(edge.Outputs)).Select(whole).OfType<string>().ToHashSet(paths);

        foreach (var edge in _edges.Where(edge => edge.Rule == Rule || CMakeNinjaRule.Links(edge)))
        {
            // What a link makes of the build's own objects and libraries is followed by its inputs: here it is what it takes of the tree, and which program a command beside it runs.
            var links = edge.Rule != Rule;
            var makes = edge.Outputs.Select(whole).OfType<string>().ToHashSet(paths);
            MaySayMore |= !links && edge.Deps is not null;

            foreach (var place in Work.Each(edge.Inputs).Select(whole).OfType<string>().Where(IsTaken).SelectMany(PlacesOf).Distinct(paths))
            {
                Into(_takenBy, place).Add(edge);
            }

            var commands = CommandsOf(edge, system).ToList();

            // What it makes is no more taken in for being named.
            foreach (var place in commands.SelectMany(command => Work.Each(NamedBy(command.Words, command.From))).Where(place => !makes.Contains(place) && IsTaken(place)).SelectMany(PlacesOf).Distinct(paths))
            {
                Into(_namedBy, place).Add(edge);
            }

            foreach (var place in commands.SelectMany(command => CopiedBy(command.Words).Select(directory => SpeltPath.Whole(directory, command.From))).OfType<string>().Select(Path.TrimEndingDirectorySeparator).SelectMany(PlacesOf).Distinct(paths))
            {
                Into(_copiedBy, place).Add(edge);
            }

            bool IsTaken(string place) => !links || programs.Contains(place) || IsOfTheTree(place);
        }

        var assembled = AssembledObjects.In(files, now.Build).Objects.ToDictionary(one => one.Key, one => one.Value.TakenIn.Keys, paths);

        foreach (var edge in _edges.Where(edge => edge is { Rule: not Rule, Source: { } source } && NinjaRebuildGraph.IsAssemblers(source)))
        {
            // Its source is a compile's, which is told as every other is.
            var source = whole(edge.Source!);

            foreach (var place in Work.Each(edge.Inputs).Select(whole).Concat(edge.Outputs.Select(whole).OfType<string>().SelectMany(output => assembled.GetValueOrDefault(output) ?? [])).OfType<string>()
                .Where(place => !paths.Equals(place, source) && IsOfTheTree(place)).SelectMany(PlacesOf).Distinct(paths))
            {
                Into(_takenBy, place).Add(edge);
            }
        }

        bool IsOfTheTree(string place) => !SpeltPath.Holds(_build, place, _comparison) && _roots.Any(root => SpeltPath.Holds(root, place, _comparison));

        // The words of each command it runs and the directory it runs in, those of a script CMake wrote for commands too long for a line among them.
        IEnumerable<(IReadOnlyList<string> Words, string From)> CommandsOf(NinjaEdge edge, PlatformId system)
        {
            foreach (var command in WordsIn(edge.Command))
            {
                yield return command;

                foreach (var script in command.Words.Where(word => Path.GetExtension(word) is ".bat" or ".sh").Select(whole).OfType<string>()
                    .Where(file => SpeltPath.Holds(_build, file, _comparison) && file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains(CMakeBuilds.OwnDirectoryName) && files.IsFileOrUnlooked(file)))
                {
                    foreach (var line in WordsIn(files.ReadAllText(script)))
                    {
                        yield return line;
                    }
                }
            }

            // The quote cmd takes a whole line in is none of a word's.
            IEnumerable<(IReadOnlyList<string> Words, string From)> WordsIn(string text)
                => From(Work.Each(text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Select(line => NamedLibraries.WordsOf(system == PlatformId.Windows ? line.Replace("cmd.exe /C \"", "cmd.exe /C ", StringComparison.OrdinalIgnoreCase) : line, system)));

            // Each part of a line by the directory it is run in: the build's, until it goes to another.
            IEnumerable<(IReadOnlyList<string> Words, string From)> From(IEnumerable<IReadOnlyList<string>> lines)
            {
                var from = now.Build;

                foreach (var line in lines)
                {
                    var part = 0;

                    for (var at = 0; at < line.Count; at++)
                    {
                        if (line[at] != "cd" || at + 1 == line.Count)
                        {
                            continue;
                        }

                        yield return ([.. line.Skip(part).Take(at - part)], from);
                        at += line[at + 1].Equals("/D", StringComparison.OrdinalIgnoreCase) && at + 2 < line.Count ? 2 : 1;
                        from = SpeltPath.Whole(line[at], from) ?? from;
                        part = at + 1;

                        // What is run in a directory may read what is there, but the tree's root holds every file, and is gone to for any reason.
                        if (!_roots.Contains(Path.TrimEndingDirectorySeparator(from), _paths))
                        {
                            yield return ([from], from);
                        }
                    }

                    yield return ([.. line.Skip(part)], from);
                }
            }
        }
    }

    /// <summary>Whether one of them says what it read only as it ran.</summary>
    internal bool MaySayMore { get; }

    /// <summary>Each place their commands name, with the steps that do.</summary>
    internal IReadOnlyDictionary<string, List<NinjaEdge>> Named => _namedBy;

    /// <summary>Each step that says what it read only as it ran, with what it takes in otherwise.</summary>
    internal IEnumerable<NinjaEdge> Saying => _edges.Where(edge => edge.Rule == Rule && edge.Deps is not null);

    /// <summary>Each place they take in or their commands name.</summary>
    internal IEnumerable<string> Places => _takenBy.Keys.Concat(_namedBy.Keys);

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
    internal bool MayTake(IReadOnlyList<string> changed) => changed.Count > 0 && (MaySayMore || changed.Any(IsNamed));

    /// <summary>Whether one names <paramref name="file"/>, from the tree's root, or a directory that holds it.</summary>
    internal bool IsNamed(string file) => Taking(file).Any() || Holding(file) is not null;

    /// <summary>Each program the build links that one of them runs or takes in, whole.</summary>
    internal IEnumerable<string> Programs()
        => _edges.Where(CMakeNinjaRule.LinksAProgram).SelectMany(edge => Work.Each(edge.Outputs)).Select(IncludeSearch.WholeFrom(_build)).OfType<string>().Where(file => _takenBy.ContainsKey(file) || _namedBy.ContainsKey(file));

    /// <summary>Each step that takes in the file at <paramref name="name"/>, from the tree's root, once: one its command names and its inputs do not is read by it all the same.</summary>
    internal IEnumerable<NinjaEdge> Taking(string name) => _roots.SelectMany(root => At(SpeltPath.ByName(name, root)).Concat(Copying(name, root))).Distinct<NinjaEdge>(ReferenceEqualityComparer.Instance);

    /// <summary>Each step that takes in the file of the build at <paramref name="file"/>, whole, once.</summary>
    internal IEnumerable<NinjaEdge> TakingOfTheBuild(string file) => At(file).Distinct<NinjaEdge>(ReferenceEqualityComparer.Instance);

    /// <summary>The nearest directory of the tree that holds the file at <paramref name="name"/> and that a command names whose step does not say what it reads, with those steps; null where there is none.</summary>
    internal (string Directory, IReadOnlyList<NinjaEdge> Edges)? Holding(string name)
    {
        for (var end = name.LastIndexOf('/'); end > 0; end = name.LastIndexOf('/', end - 1))
        {
            var directory = name[..end];

            if (Unsaid(_roots.Select(root => SpeltPath.ByName(directory, root))) is { Count: > 0 } edges)
            {
                return (directory, edges);
            }
        }

        // One that names the tree's root, but to run there, may read any file.
        return Unsaid(_roots) is { Count: > 0 } any ? (".", any) : null;

        List<NinjaEdge> Unsaid(IEnumerable<string> directories)
            => [.. directories.SelectMany(directory => _namedBy.GetValueOrDefault(directory, [])).Where(edge => !_saying.Contains(edge)).Distinct<NinjaEdge>(ReferenceEqualityComparer.Instance)];
    }

    /// <summary>Each step that copies a directory that holds the file, at any remove.</summary>
    private IEnumerable<NinjaEdge> Copying(string name, string root)
    {
        for (var end = _copiedBy.Count == 0 ? 0 : name.LastIndexOf('/'); end > 0; end = name.LastIndexOf('/', end - 1))
        {
            Work.Step();

            foreach (var edge in _copiedBy.GetValueOrDefault(SpeltPath.ByName(name[..end], root), []))
            {
                yield return edge;
            }
        }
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
    private static IEnumerable<string> NamedBy(IReadOnlyList<string> words, string directory)
        => (words.Any(word => Discovers.Contains(Path.GetFileName(word), StringComparer.Ordinal)) ? words.Where(word => !word.Contains(RunsTestsIn, StringComparison.Ordinal)) : words)
            .Select(word => word.StartsWith("-I", StringComparison.Ordinal) ? word[2..] : word[(word.IndexOf('=') + 1)..])
            .Where(word => word.Length > 0)
            .Select(word => SpeltPath.Whole(word, directory))
            .OfType<string>()
            .Select(Path.TrimEndingDirectorySeparator);

    /// <summary>Each directory that a command of <paramref name="words"/> has CMake copy whole (<c>cmake -E copy_directory</c>, and its kinds that copy only what changed): each it names but the last, where it copies to.</summary>
    private static IEnumerable<string> CopiedBy(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count; at++)
        {
            if (words[at - 1] == "-E" && words[at].StartsWith("copy_directory", StringComparison.Ordinal))
            {
                foreach (var directory in words.Skip(at + 1).TakeWhile(word => word is not ("&&" or "||" or "&" or ";")).Where(word => !word.StartsWith('-')).SkipLast(1))
                {
                    yield return directory;
                }
            }
        }
    }

    private static List<NinjaEdge> Into(Dictionary<string, List<NinjaEdge>> of, string key)
    {
        if (!of.TryGetValue(key, out var held))
        {
            of[key] = held = [];
        }

        return held;
    }
}
