using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Which fixture one of its own name stands before, so is given it where it asks for that name - a <c>conftest.py</c>'s <c>cart(cart)</c>, which takes the one of the folder above on -: of a name with several fixtures pytest says the one
/// that stands first alone, and has no way to say the next. The next is the nearest around it, as pytest puts them (its documentation, "Override a fixture on various levels"): of the classes around a class's own; of its module; of the <c>conftest.py</c> of each folder
/// above, from the nearest, its own and what it takes from another file; and last of what the file itself has pytest load. One the module takes from another file is the module's own, where no function of the module
/// has its name; whether it does, or has pytest load that file, is not told here, so it is one it may be beside the nearest <c>conftest.py</c>'s. Where a
/// file takes the name from several others, each is one it may be.
/// </summary>
/// <param name="files">The project's files.</param>
/// <param name="factsOf">What was read of a file, by its path; null where the graph holds none.</param>
/// <param name="isFile">Whether the tree holds a file, by its path.</param>
/// <param name="importsOf">The files of the tree a file imports.</param>
/// <param name="uses">What pytest gave the tests, which says the name of each fixture given.</param>
internal sealed class PythonFixtureLevels(IReadOnlyCollection<string> files, Func<string, PythonFileFacts?> factsOf, Func<string, bool> isFile, Func<string, IEnumerable<string>> importsOf, IEnumerable<PythonTestUse> uses)
{
    private readonly Dictionary<(string Fixture, string Name), IReadOnlyCollection<string>> _before = [];

    /// <summary>What each file looked at declares.</summary>
    private readonly Dictionary<string, Declared> _declared = new(StringComparer.Ordinal);

    /// <summary>The fixtures by name of all that each file looked at loads, however far.</summary>
    private readonly Dictionary<string, ILookup<string, string>> _loaded = new(StringComparer.Ordinal);

    /// <summary>The file of each fixture.</summary>
    private readonly Lazy<Dictionary<string, string>> _fileOf = new(() => Work.Each(files).SelectMany(file => Work.Each(factsOf(file)?.Asks ?? []).Where(asker => asker.Fixture).Select(asker => (asker.Id, file))).DistinctBy(fixture => fixture.Id).ToDictionary(StringComparer.Ordinal));

    /// <summary>The names each fixture was given by, which its decorator may give it another than its function's.</summary>
    private readonly Lazy<ILookup<string, string>> _names = new(() => uses.SelectMany(use => Work.Each(use.Fixtures)).Select(given => (given.Value, given.Key)).Distinct().ToLookup(given => given.Value, given => given.Key, StringComparer.Ordinal));

    /// <summary>
    /// The fixtures named <paramref name="name"/> the fixture <paramref name="fixture"/>, of that name, stands before; none where none is found. Looked for once a fixture: a step a class around it and a folder above it; what
    /// a file declares is gone over once, and what one loads once for each file whose loading is asked of.
    /// </summary>
    /// <param name="fixture">Its id.</param>
    /// <param name="name">The name.</param>
    public IReadOnlyCollection<string> Before(string fixture, string name)
        => _before.TryGetValue((fixture, name), out var held) ? held : _before[(fixture, name)] = _fileOf.Value.TryGetValue(fixture, out var file) ? Looked(fixture, name, file) : [];

    private IReadOnlyCollection<string> Looked(string fixture, string name, string file)
    {
        var (asks, fixtures) = Of(file);
        var holding = asks[fixture].Holder;
        var inClass = holding is not null && asks.TryGetValue(holding, out var holds) && holds.Holder is not null;

        for (var holder = holding; holder is not null && asks.TryGetValue(holder, out var around) && around.Holder is { } outer; holder = outer)
        {
            Work.Step();

            if (fixtures[(outer, name)].Where(found => found != fixture).ToList() is { Count: > 0 } found)
            {
                return found;
            }
        }

        // A function of the module takes the place of one of its name the module took from another file, as a name of Python holds one thing.
        var taken = Loading(file)[name].Where(found => found != fixture).ToList();
        var own = taken.Where(found => inClass || FunctionOf(found) != FunctionOf(fixture)).ToList();
        var folder = FolderOf(file);

        for (var above = !IsConftest(file) ? folder : folder.Length > 0 ? FolderOf(folder) : null; above is not null; above = above.Length > 0 ? FolderOf(above) : null)
        {
            Work.Step();
            var conftest = above.Length == 0 ? Conftest : $"{above}/{Conftest}";

            if (isFile(conftest) && Loaded(conftest, name) is { Count: > 0 } found)
            {
                return [.. own.Union(found, StringComparer.Ordinal)];
            }
        }

        return taken;
    }

    /// <summary>The fixtures named <paramref name="name"/> the file <paramref name="file"/> gives: its own, else those of the files it loads.</summary>
    private List<string> Loaded(string file, string name) => Of(file).Named[name].ToList() is { Count: > 0 } own ? own : [.. Loading(file)[name]];

    /// <summary>The fixtures, by name, of every file <paramref name="file"/> loads, however far, and none of its own.</summary>
    private ILookup<string, string> Loading(string file)
        => _loaded.TryGetValue(file, out var held) ? held
            : _loaded[file] = Walk.Visit([file], path => path, path => importsOf(path), comparer: StringComparer.Ordinal).Where(path => path != file)
                .SelectMany(path => Of(path).Named.SelectMany(named => Work.Each(named).Select(id => (named.Key, Id: id)))).ToLookup(named => named.Key, named => named.Id, StringComparer.Ordinal);

    private Declared Of(string file)
    {
        if (!_declared.TryGetValue(file, out var held))
        {
            var asks = Work.Each(factsOf(file)?.Asks ?? []).DistinctBy(asker => asker.Id).ToDictionary(asker => asker.Id, StringComparer.Ordinal);
            var named = Work.Each(asks.Values).Where(asker => asker.Fixture).SelectMany(asker => NamesOf(asker.Id).Select(name => (asker.Holder, Name: name, asker.Id))).ToList();
            _declared[file] = held = new(asks, named.ToLookup(one => (one.Holder, one.Name), one => one.Id)) { Named = named.ToLookup(one => one.Name, one => one.Id, StringComparer.Ordinal) };
        }

        return held;
    }

    /// <summary>What a file declares: each node that asks or holds one that does, by its id, and its fixtures by what holds them and their name.</summary>
    private sealed record Declared(IReadOnlyDictionary<string, PythonAsker> Asks, ILookup<(string? Holder, string Name), string> Fixtures)
    {
        /// <summary>Its fixtures by their name alone.</summary>
        public required ILookup<string, string> Named { get; init; }
    }

    private IEnumerable<string> NamesOf(string fixture) => _names.Value.Contains(fixture) ? _names.Value[fixture] : [FunctionOf(fixture)];

    private static string FunctionOf(string fixture) => fixture[(fixture.LastIndexOf('.') + 1)..].Split('~')[0];

    private const string Conftest = "conftest.py";

    private static bool IsConftest(string file) => file[(file.LastIndexOf('/') + 1)..] == Conftest;

    private static string FolderOf(string file) => file.LastIndexOf('/') is var at and >= 0 ? file[..at] : string.Empty;
}
