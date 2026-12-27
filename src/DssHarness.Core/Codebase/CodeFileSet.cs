using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using DssHarness.Core.Repository;
using DssHarness.Core.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The files something reads, or a project takes in, at once, as one node of the graph
/// (<see cref="CodeNodeKinds.Files"/>): every file whose path a pattern matches, or - where it says so
/// (<see cref="Embedded"/>) - every one a project embeds by a name the pattern matches. It says which files are in it and
/// keeps none of them: each file is asked by its own names (<see cref="CodeFileSets"/>), so a file added to a folder that
/// is read is in what reads it.
/// </summary>
/// <param name="Pattern">
/// Of paths, a glob from the tree's root matched against a file's whole path: <c>*</c> and <c>?</c> within one name,
/// <c>**</c> any number of names - one or more at its end. Of the names files are embedded by, such a name whole, the
/// text one begins with and a <c>*</c>, or a <c>*</c> and the text one ends with, that <c>*</c> standing for anything.
/// </param>
public sealed record CodeFileSet(string Pattern)
{
    /// <summary>Whether the pattern is of the names projects embed files by, and not of paths.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Embedded { get; init; }

    /// <summary>
    /// The other globs of paths whose files it holds too, each from the tree's root and beginning with the directory
    /// <see cref="Pattern"/> does: the globs of one item of a project that begin there, which are one set, what the item
    /// leaves out said once for all of them; <see langword="null"/> where it has none.
    /// </summary>
    public IReadOnlyList<string>? Also { get; init; }

    /// <summary>The globs of the paths left out of it, each from the tree's root; <see langword="null"/> where none is.</summary>
    public IReadOnlyList<string>? Except { get; init; }

    /// <summary>Each glob of paths whose files it holds: <see cref="Pattern"/>, then <see cref="Also"/>.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Patterns => Also is null ? [Pattern] : [Pattern, .. Also];

    /// <summary>
    /// The id of its node: one for each set, told apart by what the set holds - each other glob it holds after a
    /// <c>///</c>, then the globs left out of it after a <c>//</c>, which no path and no glob from a tree's root holds, nor
    /// begins with a separator. It grows with its globs, each written once.
    /// </summary>
    [JsonIgnore]
    public string Id => (Embedded ? EmbeddedPrefix : PathsPrefix) + string.Concat([Pattern, .. (Also ?? []).Select(also => $"///{also}"), .. (Except ?? []).Select(except => $"//{except}")]);

    /// <summary>How an answer names it: its patterns, what is left out of it, and that it is of the names files are embedded by where it is.</summary>
    [JsonIgnore]
    public string Said => (Embedded ? $"embedded as {Pattern}" : string.Join(", ", Patterns)) + (Except is { Count: > 0 } except ? $" except {string.Join(", ", except)}" : string.Empty);

    /// <summary>What the id of a set of paths begins with: no language's name is <see cref="CodeNodeKinds.Files"/>.</summary>
    private const string PathsPrefix = CodeNodeKinds.Files + ":";

    /// <summary>What the id of a set of embedded names begins with: a separator no pattern of paths begins with.</summary>
    private const string EmbeddedPrefix = CodeNodeKinds.Files + ":/";

    /// <summary>Whether <paramref name="id"/> is the id of a set of files (<see cref="Id"/>), whether or not a view holds it.</summary>
    /// <param name="id">A node's id.</param>
    public static bool IsId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.StartsWith(PathsPrefix, StringComparison.Ordinal);
    }

    /// <summary>Every file at <paramref name="path"/>: the one that stands there, and those projects copy there.</summary>
    /// <param name="path">A path, from the tree's root with forward separators.</param>
    public static CodeFileSet At(string path) => new(Named(path));

    /// <summary>What the items of the project's file at <paramref name="path"/> take in, one set for each path or glob they write, whether or not the tree holds a file of it, or the folder it begins in; none of one out of the tree.</summary>
    /// <param name="path">The file's path, from the tree's root.</param>
    /// <param name="extract">What was read of it.</param>
    internal static IEnumerable<CodeFileSet> Named(string path, FileExtract extract)
        => Work.Each((extract.Items ?? []).SelectMany(item => item.Files)).Select(written => CodeGraphIds.Normalize(CodeGraphIds.In(CodeGraphIds.DirectoryOf(path), written)))
            .OfType<string>().Where(glob => GlobPattern.ProblemOfFiles(glob) is null).Distinct(StringComparer.Ordinal).Select(glob => new CodeFileSet(glob));

    /// <summary>Every file of the folder <paramref name="folder"/> - the tree's root where it is empty - that <paramref name="within"/> matches below it.</summary>
    /// <param name="folder">A folder, from the tree's root with forward separators.</param>
    /// <param name="within">A glob of the paths below it.</param>
    public static CodeFileSet Under(string folder, string within) => new(folder.Length == 0 ? within : $"{Named(folder)}/{within}");

    /// <summary>
    /// Every file of <paramref name="folder"/> and of the folders below it whose path ends with <paramref name="names"/> -
    /// and, where <paramref name="within"/> is given, every file it matches below each folder whose path does.
    /// </summary>
    /// <param name="folder">A folder, from the tree's root with forward separators; empty for the root.</param>
    /// <param name="names">The names the path ends with, joined by forward separators.</param>
    /// <param name="within">A glob of the paths below a folder that ends so; <see langword="null"/> where a file does.</param>
    public static CodeFileSet Ending(string folder, string names, string? within = null)
        => Under(folder, within is null ? $"**/{Named(names)}" : $"**/{Named(names)}/{within}");

    /// <summary>
    /// The glob that matches <paramref name="path"/>. One of its names may hold a wildcard, which matches itself, and
    /// other names too: <c>**</c> in one, which no glob's name holds, is <c>*</c> there.
    /// </summary>
    private static string Named(string path)
    {
        while (path.Contains("**", StringComparison.Ordinal))
        {
            path = path.Replace("**", "*", StringComparison.Ordinal);
        }

        return path;
    }

    /// <summary>The directory its patterns of paths begin with: their names before the first that holds a wildcard, or before their last; the tree's root is empty.</summary>
    [JsonIgnore]
    public string Directory => Begins(Pattern);

    /// <summary>The directory the glob <paramref name="pattern"/> begins with (<see cref="Directory"/>).</summary>
    internal static string Begins(string pattern) => string.Join('/', pattern.Split('/').SkipLast(1).TakeWhile(name => !GlobPattern.IsPattern(name)));

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => string.IsNullOrEmpty(Pattern) ? "it matches nothing: its pattern is empty"
            : Embedded && Pattern.Trim('*') is var named && (named.Length == 0 || Pattern.Length > named.Length + 1) ? $"its pattern '{Pattern}' is of the names files are embedded by, and is no such name, nor a '*' and the text of one"
            : Embedded && Except is not null ? $"its pattern '{Pattern}' is of the names files are embedded by, and leaves paths out"
            : Embedded && Also is not null ? $"its pattern '{Pattern}' is of the names files are embedded by, and it holds other patterns"
            : Except is { } except && (except.Count == 0 || except.Any(string.IsNullOrEmpty)) ? "a pattern it leaves out is empty, or it lists none"
            : Also is { } also && (also.Count == 0 || also.Any(string.IsNullOrEmpty)) ? "another pattern it holds is empty, or it lists none"
            : Embedded ? null
            : Patterns.Concat(Except ?? []).Select(pattern => GlobPattern.ProblemOfFiles(pattern) is { } wrong ? $"its pattern '{pattern}' {wrong}" : null).FirstOrDefault(wrong => wrong is not null)
                ?? (Also ?? []).Where(also => Begins(also) != Directory).Select(also => $"its pattern '{also}' begins in another directory than '{Pattern}' does").FirstOrDefault();
}

/// <summary>
/// The names a file is known by besides its path, as the projects that take it in say: what code finds it by where it
/// does not stand (<see cref="ExtractItem"/>).
/// </summary>
/// <param name="Copied">
/// The paths it is seen at where a project copies it, each from the tree's root as though the file stood in that
/// project's folder: <c>tests/App.Tests/data/a.json</c> for a file linked into that project as <c>data/a.json</c>.
/// </param>
/// <param name="Embedded">The names projects embed it by.</param>
public sealed record CodeFileNames(IReadOnlyList<string> Copied, IReadOnlyList<string> Embedded)
{
    /// <summary>What is wrong with them; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => Copied is null || Embedded is null || (Copied.Count == 0 && Embedded.Count == 0) || Copied.Concat(Embedded).Any(string.IsNullOrEmpty)
            ? "a name it is copied to or embedded by is empty, or it has neither"
            : null;
}

/// <summary>
/// The files of a tree by all each is seen as - its path, each place a project copies it to, each name one embeds it by -
/// so those of one set are found among those its pattern may match, and never among them all: by the last name it names,
/// the directory it begins with, or the text an embedded name begins or ends with.
/// </summary>
internal sealed class CodeFilesSeen
{
    /// <summary>Each path a file is seen at, in order, with the file's own.</summary>
    private readonly (string Seen, string Path)[] _paths;

    /// <summary>Those files by the last name of each such path.</summary>
    private readonly ILookup<string, string> _byName;

    /// <summary>Each name a file is embedded by, in order, with the file's path.</summary>
    private readonly (string Seen, string Path)[] _embedded;

    /// <summary>The same by each name read backwards, in that order.</summary>
    private readonly (string Seen, string Path)[] _backwards;

    /// <summary>Indexes <paramref name="files"/>.</summary>
    /// <param name="files">Each file's path, from the tree's root with forward separators, and the other names it is known by, where it has any.</param>
    public CodeFilesSeen(IEnumerable<(string Path, CodeFileNames? Names)> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        List<(string Path, CodeFileNames? Names)> all = [.. Work.Each(files)];

        _paths = Ordered(all.SelectMany(file => (file.Names?.Copied ?? []).Prepend(file.Path).Select(seen => (seen, file.Path))));
        _byName = _paths.ToLookup(seen => CodeGraphIds.FileName(seen.Seen), seen => seen.Path, StringComparer.Ordinal);
        _embedded = Ordered(all.SelectMany(file => (file.Names?.Embedded ?? []).Select(name => (name, file.Path))));
        _backwards = Ordered(_embedded.Select(name => (Backwards(name.Seen), name.Path)));
    }

    /// <summary>
    /// The path of each file that may be in <paramref name="set"/>; one seen several ways may be told as often. Of a set of
    /// several patterns, which all begin in one directory, those its last names name where each is a name, and else
    /// those below that directory, once.
    /// </summary>
    /// <param name="set">A set of files.</param>
    public IEnumerable<string> MayBeIn(CodeFileSet set)
    {
        ArgumentNullException.ThrowIfNull(set);

        return set.Embedded
            ? set.Pattern[0] == '*' ? Beginning(_backwards, Backwards(set.Pattern[1..])) : Beginning(_embedded, set.Pattern.TrimEnd('*'))
            : set.Patterns.Select(pattern => CodeGraphIds.FileName(pattern)).ToList() is var last && !last.Exists(name => GlobPattern.IsPattern(name)) ? last.Distinct(StringComparer.Ordinal).SelectMany(name => _byName[name])
            : Beginning(_paths, set.Directory is { Length: > 0 } directory ? directory + "/" : string.Empty);
    }

    /// <summary>Where, of <paramref name="count"/> texts in ordinal order, those that begin with <paramref name="text"/> stand: from the first, and up to the one past the last.</summary>
    /// <param name="count">How many there are.</param>
    /// <param name="at">The text at a place.</param>
    /// <param name="text">What they begin with; all begin with none.</param>
    internal static (int From, int To) Beginning(int count, Func<int, string> at, string text)
    {
        ArgumentNullException.ThrowIfNull(at);

        return (Bisect.First(count, place => Compared(place) >= 0), Bisect.First(count, place => Compared(place) > 0));

        int Compared(int place) => string.CompareOrdinal(at(place), 0, text, 0, text.Length);
    }

    private static IEnumerable<string> Beginning((string Seen, string Path)[] seen, string text)
    {
        var (from, to) = Beginning(seen.Length, at => seen[at].Seen, text);
        return new ArraySegment<(string Seen, string Path)>(seen, from, to - from).Select(one => one.Path);
    }

    private static (string Seen, string Path)[] Ordered(IEnumerable<(string Seen, string Path)> seen) => [.. seen.OrderBy(one => one.Seen, StringComparer.Ordinal)];

    /// <summary><paramref name="text"/> read backwards.</summary>
    /// <param name="text">Any text.</param>
    internal static string Backwards(string text)
        => string.Create(text.Length, text, (backwards, forwards) =>
        {
            forwards.CopyTo(backwards);
            backwards.Reverse();
        });
}

/// <summary>
/// The files that globs leave out, by path. A glob that is one path is looked up and never matched, and of those that hold
/// a wildcard a file is matched only against those its names may meet, found as a graph's sets are; and those that may
/// leave out a file of one directory are found by the directories they begin with, however many are of others.
/// </summary>
internal sealed class CodeFilesLeft
{
    private readonly HashSet<string> _paths;

    /// <summary>Those that hold a wildcard, found as a graph's sets are (<see cref="CodeFileSets"/>): each by where it begins and what it names next.</summary>
    private readonly Lazy<CodeFileSets> _globs;

    /// <summary>Each of them after the directory it begins with and a separator, in that order.</summary>
    private readonly Lazy<(string Within, string Glob)[]> _begun;

    /// <summary>Those that hold a wildcard, by the directory each begins with, as a tree of its names.</summary>
    private readonly Lazy<Folder> _wild;

    /// <summary>Those that may leave out a file below each directory asked of, made once for it however many globs begin there.</summary>
    private readonly Dictionary<string, CodeFilesLeft> _below = new(StringComparer.Ordinal);

    /// <summary>The files <paramref name="globs"/> leave out.</summary>
    /// <param name="globs">Globs of whole paths, each from the tree's root with forward separators.</param>
    public CodeFilesLeft(IReadOnlyList<string> globs)
    {
        ArgumentNullException.ThrowIfNull(globs);

        Globs = globs;
        _paths = globs.Where(glob => !GlobPattern.IsPattern(glob)).ToHashSet(StringComparer.Ordinal);
        _globs = new(() => new CodeFileSets(globs.Where(GlobPattern.IsPattern).Select(glob => new CodeFileSet(glob))));
        _begun = new(() =>
        [
            .. globs.Select(glob => (Within: CodeGraphIds.In(CodeFileSet.Begins(glob), string.Empty), Glob: glob))
                .OrderBy(one => one.Within, StringComparer.Ordinal),
        ]);
        _wild = new(() =>
        {
            var root = new Folder();

            foreach (var glob in globs.Where(GlobPattern.IsPattern))
            {
                var begins = CodeFileSet.Begins(glob);
                var folder = root;

                foreach (var name in begins.Length == 0 ? [] : begins.Split('/'))
                {
                    folder = folder.Names.TryGetValue(name, out var known) ? known : folder.Names[name] = new Folder();
                }

                folder.Globs.Add(glob);
            }

            return root;
        });
    }

    /// <summary>The globs, as they were given.</summary>
    public IReadOnlyList<string> Globs { get; }

    /// <summary>
    /// Whether the file at <paramref name="path"/> is left out: by a path, looked up, or by a glob found by where it begins
    /// and the names that follow, so a file is matched only against those that may match it, however many others there are.
    /// </summary>
    /// <param name="path">A file's path, from the tree's root with forward separators.</param>
    public bool Holds(string path) => _paths.Contains(path) || (_globs.Value is { None: false } globs && globs.Holding(path, null).Count > 0);

    /// <summary>
    /// Those that may leave out a file in <paramref name="directory"/> or below it, in order: each that begins there, and
    /// each that begins above it with a wildcard, since one that is a path is of its own directory alone - those above
    /// found by walking the directory's names once from the root. Made once for each directory, so the globs of an item
    /// that begin in one are told what may leave theirs out at the cost of one.
    /// </summary>
    /// <param name="directory">A directory, from the tree's root with forward separators; empty for the root.</param>
    public CodeFilesLeft Below(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);

        if (_below.TryGetValue(directory, out var made))
        {
            return made;
        }

        var begun = _begun.Value;
        var (from, to) = CodeFilesSeen.Beginning(begun.Length, at => begun[at].Within, CodeGraphIds.In(directory, string.Empty));
        List<string> below = [.. new ArraySegment<(string Within, string Glob)>(begun, from, to - from).Select(one => one.Glob)];

        // Each folder above it, the tree's root first, as far as any glob with a wildcard begins in one.
        var above = _wild.Value;

        foreach (var name in directory.Length == 0 ? [] : directory.Split('/'))
        {
            below.AddRange(above.Globs);

            if (!above.Names.TryGetValue(name, out var next))
            {
                break;
            }

            above = next;
        }

        return _below[directory] = new CodeFilesLeft([.. below.Order(StringComparer.Ordinal)]);
    }

    /// <summary>A folder globs begin with: the folders below it by their names, and the globs with a wildcard that begin in it.</summary>
    private sealed class Folder
    {
        public Dictionary<string, Folder> Names { get; } = new(StringComparer.Ordinal);

        public List<string> Globs { get; } = [];
    }
}

/// <summary>
/// Which sets of files (<see cref="CodeFileSet"/>) hold a file, by its names, over every set of a graph, in work linear in
/// the file's name beside the sets it may be in, each of those asked once. A set is found by where its pattern begins - a
/// tree of folders, walked once along the file's path - and, where its pattern names any number of folders and then a run
/// of names, by that run, which one automaton over the runs of every set, each read from its end, finds in one reading of
/// the path's names from its end (the one search for many runs at once, <see cref="RunsSearch{T}"/>, each name an item) -
/// each run told once, at the last place the path holds it, and once more where the path ends with it; of the globs below
/// a folder so found, only those whose literal end the file's name ends
/// with - a tree of those ends, read back from its name's last character - may hold it, and each of those is matched
/// whole against the file's path once, however often the path reaches it. An embedded name is read once forwards and once
/// backwards over trees of the texts embedded sets begin and end with.
/// </summary>
internal sealed class CodeFileSets
{
    /// <summary>The folders sets begin with, as a tree of their names from the tree's root.</summary>
    private readonly Folder _root = new(0);

    /// <summary>The runs of names sets name at any depth below a folder, each once, with the sets of it by the folder each begins in.</summary>
    private readonly List<(string[] Names, Dictionary<Folder, Ended> Sets)> _runs = [];

    /// <summary>Each run of <see cref="_runs"/> by its names joined, while the sets are indexed: what a pattern's run is kept once by.</summary>
    private readonly Dictionary<string, int> _runOf = new(StringComparer.Ordinal);

    /// <summary>
    /// The search that finds every run of <see cref="_runs"/>, each read from its end, wherever a path's names read from their
    /// end hold it, made once all are known; null where there is none.
    /// </summary>
    private readonly RunsSearch<string>? _search;

    /// <summary>
    /// What each ask of a path tells the runs it holds by (<see cref="RunsSearch{T}.Marks"/>), handed from one ask to the next
    /// and let go place by place - those its ask told of - so an ask costs its own path, never every place of the search, and
    /// asks at once each take their own.
    /// </summary>
    private readonly ConcurrentBag<RunsSearch<string>.Marks> _told = [];

    /// <summary>The sets of one embedded name by that name.</summary>
    private readonly Dictionary<string, string> _whole = new(StringComparer.Ordinal);

    /// <summary>The sets of embedded names by the text such a name begins with, as a tree of its characters.</summary>
    private readonly Letters _beginning = new();

    /// <summary>The sets of embedded names by the text such a name ends with, as a tree of its characters read backwards.</summary>
    private readonly Letters _closing = new();

    /// <summary>Whether a set of paths is held.</summary>
    private readonly bool _paths;

    /// <summary>Whether a set of the names files are embedded by, of the text one begins or ends with, is held.</summary>
    private readonly bool _parts;

    /// <summary>Indexes <paramref name="sets"/>, each by the id of its node.</summary>
    /// <param name="sets">The graph's sets of files.</param>
    public CodeFileSets(IEnumerable<CodeFileSet> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);

        foreach (var set in sets)
        {
            Work.Step();

            if (set.Embedded)
            {
                if (set.Pattern[0] == '*')
                {
                    _closing.Add(set.Pattern.AsSpan(1), backwards: true).Id = set.Id;
                    _parts = true;
                }
                else if (set.Pattern[^1] == '*')
                {
                    _beginning.Add(set.Pattern.AsSpan(0, set.Pattern.Length - 1), backwards: false).Id = set.Id;
                    _parts = true;
                }
                else
                {
                    _whole[set.Pattern] = set.Id;
                }

                continue;
            }

            // Each of its patterns finds it, what it leaves out held once for all of them.
            var left = new CodeFilesLeft(set.Except ?? []);

            foreach (var pattern in set.Patterns)
            {
                Add(new Rule(set.Id, left, pattern), pattern);
                _paths = true;
            }
        }

        _search = _runs.Count == 0 ? null : new RunsSearch<string>([.. _runs.Select(run => (ReadOnlyMemory<string>)run.Names.Reverse().ToArray())]);
    }

    /// <summary>Whether there is no set.</summary>
    public bool None => !_paths && !_parts && _whole.Count == 0;

    /// <summary>The id of each set that holds the file at <paramref name="path"/>, by its path or by one of <paramref name="names"/>, each once, in order.</summary>
    /// <param name="path">A file's path, from the tree's root with forward separators: one the tree holds, or held.</param>
    /// <param name="names">The other names it is known by, where it has any.</param>
    public IReadOnlyCollection<string> Holding(string path, CodeFileNames? names)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var holding = new SortedSet<string>(StringComparer.Ordinal);

        if (None)
        {
            return holding;
        }

        if (_paths)
        {
            Holding(path, path, holding);

            // A place a copy is made at that no pattern reads is asked of no set: the join said so on the file's node (CodeFileJoin).
            foreach (var copied in (names?.Copied ?? []).Where(GlobPattern.Reads))
            {
                Holding(copied, path, holding);
            }
        }

        foreach (var embedded in names?.Embedded ?? [])
        {
            if (_whole.TryGetValue(embedded, out var whole))
            {
                holding.Add(whole);
            }

            if (_parts)
            {
                _beginning.Take(embedded, backwards: false, holding);
                _closing.Take(embedded, backwards: true, holding);
            }
        }

        return holding;
    }

    /// <summary>Whether <paramref name="character"/> parts the names of a name a file is embedded by: a dot, as a resource's default name has, or a separator, as one made of a path has.</summary>
    internal static bool IsBoundary(char character) => character is '.' or '/';

    /// <summary>
    /// Takes into <paramref name="into"/> each set that holds the file seen at <paramref name="seen"/>, whose own path is
    /// <paramref name="path"/> - what a set leaves out is a path: its names cut once; the folders sets begin with walked
    /// once from the root along them; the runs found by the one search for them (<see cref="RunsSearch{T}"/>) in one reading of
    /// the names from the last but one back - each run told once, where it stands last before the file's own name, which every
    /// set of it that a place it stands at takes is taken by - and the names the path ends with read back along the runs'
    /// last names as far as a run goes, for the runs it ends with; of a run found, the sets that begin in a folder above it
    /// found once, by those folders or by the run's own, whichever are fewer.
    /// </summary>
    private void Holding(string seen, string path, SortedSet<string> into)
    {
        var names = seen.Split('/');
        var asked = new Asked(seen, names[^1], path, into);

        // The folders sets begin with that the path goes through, the tree's root first: the folder of its first so many
        // names, never of its last, which is the file's.
        var folders = new List<Folder> { _root };

        while (folders.Count < names.Length && folders[^1].Names.TryGetValue(names[folders.Count - 1], out var folder))
        {
            folders.Add(folder);
        }

        foreach (var folder in folders)
        {
            folder.Below?.Take(asked);
            Work.Step();
        }

        if (_search is null)
        {
            return;
        }

        var reached = new Dictionary<int, List<(Folder Folder, Ended Ended)>>();
        var told = _told.TryTake(out var kept) ? kept : _search.NewMarks();
        var found = new List<int>();
        var state = 0;

        // Read from the last name but one back: a run is told where it is first met so, the last place it stands at before the
        // file's own name - where it begins deepest, so every set of it that begins in a folder above any place it stands at
        // begins above that one.
        for (var at = names.Length - 2; at >= 0; at--)
        {
            state = _search.Next(state, names[at]);
            found.Clear();
            _search.Ended(state, told, found);

            foreach (var run in found)
            {
                // Each set that goes on below a folder so named and begins in a folder above this one.
                foreach (var (begins, sets) in Reached(run))
                {
                    if (begins.Depth > at)
                    {
                        break;
                    }

                    sets.Below?.Take(asked);
                }
            }
        }

        told.Reset();
        _told.Add(told);

        // The runs the path ends with: read back from its last name while every name read is of a run's end, the run whole
        // where as many names as it has are read - each set that names a file so and begins in a folder above it.
        state = 0;

        for (var at = names.Length - 1; at >= 0; at--)
        {
            state = _search.Next(state, names[at]);

            if (_search.Depth(state) != names.Length - at)
            {
                break;
            }

            if (_search.Longest(state) is var run and >= 0 && _runs[run].Names.Length == names.Length - at)
            {
                foreach (var (begins, sets) in Reached(run))
                {
                    if (begins.Depth > at)
                    {
                        break;
                    }

                    foreach (var rule in sets.Files)
                    {
                        asked.Take(rule, whole: false);
                    }
                }
            }
        }

        // Of a run the path holds, the sets of it that begin in a folder the path goes through, the shallowest first: found once a path.
        List<(Folder Folder, Ended Ended)> Reached(int run) => reached.TryGetValue(run, out var known) ? known : reached[run] = OnPath(_runs[run].Sets);

        // Of the sets of a run, those that begin in a folder the path goes through, the shallowest first: found by those
        // folders, or by the run's sets, whichever are fewer.
        List<(Folder Folder, Ended Ended)> OnPath(Dictionary<Folder, Ended> sets)
        {
            var chain = new List<(Folder Folder, Ended Ended)>();

            if (sets.Count < folders.Count)
            {
                foreach (var (begins, ended) in sets)
                {
                    if (begins.Depth < folders.Count && folders[begins.Depth] == begins)
                    {
                        chain.Add((begins, ended));
                    }
                }

                chain.Sort((one, other) => one.Folder.Depth.CompareTo(other.Folder.Depth));
                return chain;
            }

            foreach (var begins in folders)
            {
                if (sets.TryGetValue(begins, out var ended))
                {
                    chain.Add((begins, ended));
                }
            }

            return chain;
        }
    }

    /// <summary>Keeps the set of <paramref name="rule"/> by the names its <paramref name="pattern"/> begins with, and - where any number of names may follow those - the ones it goes on with.</summary>
    private void Add(Rule rule, string pattern)
    {
        var names = pattern.Split('/');
        var first = 0;
        var folder = _root;

        // The last name is never a folder's: a pattern that is one path is that path's folder and its own name.
        while (first < names.Length - 1 && !GlobPattern.IsPattern(names[first]))
        {
            folder = folder.Of(names[first]);
            first++;
        }

        var next = first + 1;

        while (names[first] == "**" && next < names.Length && !GlobPattern.IsPattern(names[next]))
        {
            next++;
        }

        if (next == first + 1)
        {
            (folder.Below ??= new Below()).Add(rule, string.Join('/', names[first..]));
            return;
        }

        var runNames = names[(first + 1)..next];
        var key = string.Join('/', runNames);

        if (!_runOf.TryGetValue(key, out var run))
        {
            _runOf[key] = run = _runs.Count;
            _runs.Add((runNames, []));
        }

        var sets = _runs[run].Sets;
        var ended = sets.TryGetValue(folder, out var had) ? had : sets[folder] = new Ended();

        if (next == names.Length)
        {
            ended.Files.Add(rule);
        }
        else
        {
            (ended.Below ??= new Below()).Add(rule, string.Join('/', names[next..]));
        }
    }

    /// <summary>One pattern of a set: the id of the set's node, what is left out of it, and the pattern, matched only where its folders and runs leave it in doubt.</summary>
    private sealed class Rule(string id, CodeFilesLeft left, string pattern)
    {
        private GlobPattern? _glob;

        public string Id { get; } = id;

        public CodeFilesLeft Left { get; } = left;

        public GlobPattern Glob => _glob ??= GlobPattern.OfFiles(pattern);
    }

    /// <summary>
    /// One file seen at one path asked of the sets, and the sets taken so far. Each pattern of a set is asked once: each
    /// stands below one folder, or ends one run below one, and each of those is reached once however often the path
    /// holds the run: told once where it stands last before the file's own name, and once where the path ends with it.
    /// </summary>
    private sealed class Asked(string seen, string last, string path, SortedSet<string> into)
    {
        /// <summary>The file's own name, its path's last.</summary>
        public string Last { get; } = last;

        /// <summary>
        /// Takes the set of <paramref name="rule"/>, where none of its patterns took it yet: its pattern matched against the
        /// path seen where its folders and its runs leave it in doubt (<paramref name="whole"/>), and the file left out of
        /// it by none.
        /// </summary>
        public void Take(Rule rule, bool whole)
        {
            Work.Step();

            if (!into.Contains(rule.Id) && (!whole || Matches(rule.Glob, seen)) && !rule.Left.Holds(path))
            {
                into.Add(rule.Id);
            }
        }
    }

    /// <summary>A folder sets begin with: how many names it has, the folders below it by their names, and the sets that go on below it with a wildcard.</summary>
    private sealed class Folder(int depth)
    {
        public int Depth { get; } = depth;

        public Dictionary<string, Folder> Names { get; } = new(StringComparer.Ordinal);

        public Below? Below { get; set; }

        /// <summary>The folder below it named <paramref name="name"/>, made where it has none yet.</summary>
        public Folder Of(string name) => Names.TryGetValue(name, out var folder) ? folder : Names[name] = new Folder(Depth + 1);
    }

    /// <summary>What follows one run of names at any depth below one folder: the sets that name a file so, and those that go on below a folder so named.</summary>
    private sealed class Ended
    {
        public List<Rule> Files { get; } = [];

        public Below? Below { get; set; }
    }

    /// <summary>
    /// A tree of the texts embedded names begin or end with, by their characters: an embedded name is read along it once,
    /// and each text it holds there that ends at a boundary of its names is a set's.
    /// </summary>
    private sealed class Letters
    {
        private Dictionary<char, Letters>? _next;

        /// <summary>The id of the set of the text that ends here; <see langword="null"/> where none does.</summary>
        public string? Id { get; set; }

        /// <summary>The place <paramref name="text"/> ends at, read forwards or <paramref name="backwards"/>, made where it is not yet.</summary>
        public Letters Add(ReadOnlySpan<char> text, bool backwards)
        {
            var place = this;

            for (var at = 0; at < text.Length; at++)
            {
                var character = text[backwards ? text.Length - 1 - at : at];
                place._next ??= new Dictionary<char, Letters>();
                place = place._next.TryGetValue(character, out var known) ? known : place._next[character] = new Letters();
            }

            return place;
        }

        /// <summary>
        /// Takes into <paramref name="into"/> the set of each text <paramref name="name"/> begins with - or ends with, read
        /// <paramref name="backwards"/> - that stops at a boundary of its names (<see cref="IsBoundary"/>): its last character
        /// one, or the character before it one. Never the whole name, which a set of one embedded name holds.
        /// </summary>
        public void Take(string name, bool backwards, SortedSet<string> into)
        {
            var place = this;

            for (var read = 1; read < name.Length; read++)
            {
                var character = name[backwards ? name.Length - read : read - 1];

                if (place._next is null || !place._next.TryGetValue(character, out var next))
                {
                    return;
                }

                place = next;

                if (place.Id is { } id && IsBoundary(backwards ? name[name.Length - read - 1] : character))
                {
                    into.Add(id);
                }
            }
        }
    }

    /// <summary>
    /// The sets whose pattern goes on below one folder: those that take everything there, and each other by the literal
    /// text its glob ends with, kept in a tree of those texts read backwards, so a file's name is read once from its last
    /// character and only the globs that end as it does are matched.
    /// </summary>
    private sealed class Below
    {
        private readonly List<Rule> _everything = [];
        private readonly Ending _ends = new();

        public void Add(Rule rule, string within)
        {
            if (within == "**")
            {
                _everything.Add(rule);
                return;
            }

            var end = within[(within.AsSpan().LastIndexOfAny('*', '?', '/') + 1)..];
            var place = _ends;

            for (var at = end.Length - 1; at >= 0; at--)
            {
                place = place.Of(end[at]);
            }

            (place.Rules ??= []).Add(rule);
        }

        /// <summary>Takes each set below the folder that holds the file <paramref name="asked"/> is of.</summary>
        public void Take(Asked asked)
        {
            foreach (var rule in _everything)
            {
                asked.Take(rule, whole: false);
            }

            var name = asked.Last;
            var place = _ends;

            for (var read = 0; ; read++)
            {
                foreach (var rule in place.Rules ?? [])
                {
                    asked.Take(rule, whole: true);
                }

                if (read == name.Length || place.Next is not { } next || !next.TryGetValue(name[name.Length - 1 - read], out var on))
                {
                    return;
                }

                place = on;
            }
        }

        /// <summary>A place in the tree of the texts the globs end with, read backwards: where each character before goes, and the globs whose text ends here.</summary>
        private sealed class Ending
        {
            public Dictionary<char, Ending>? Next { get; private set; }

            public List<Rule>? Rules { get; set; }

            /// <summary>The place <paramref name="character"/> before this goes to, made where it is not yet.</summary>
            public Ending Of(char character)
            {
                Next ??= new Dictionary<char, Ending>();
                return Next.TryGetValue(character, out var known) ? known : Next[character] = new Ending();
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="pattern"/> matches <paramref name="path"/>: never where the path is one no pattern reads
    /// (<see cref="GlobPattern.Reads"/>), left out unsaid here, for none reaches it - a file of a graph is one a pattern
    /// reads (the sync keeps no other, and says why: <c>Sync.Unkept</c>), and a place a copy is made at that none reads is
    /// asked of no set (<see cref="Holding(string, CodeFileNames)"/>), said on its file's node by the join.
    /// </summary>
    internal static bool Matches(GlobPattern pattern, string path) => GlobPattern.Reads(path) && pattern.Matches(path);
}
