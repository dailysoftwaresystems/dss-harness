using System.Text.Json.Serialization;
using DssHarness.Core.Repository;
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

    /// <summary>The set whose node is <paramref name="id"/> (<see cref="Id"/>).</summary>
    /// <param name="id">A set's id, whether or not a view holds it.</param>
    internal static CodeFileSet Of(string id)
    {
        if (id.StartsWith(EmbeddedPrefix, StringComparison.Ordinal))
        {
            return new CodeFileSet(id[EmbeddedPrefix.Length..]) { Embedded = true };
        }

        // After the first glob, each that begins with a separator is another it holds, and each after those one left out.
        var globs = id[PathsPrefix.Length..].Split("//");
        var also = 1;

        while (also < globs.Length && globs[also].StartsWith('/'))
        {
            also++;
        }

        return new CodeFileSet(globs[0])
        {
            Also = also > 1 ? [.. globs[1..also].Select(glob => glob[1..])] : null,
            Except = globs.Length > also ? globs[also..] : null,
        };
    }

    /// <summary>Every file at <paramref name="path"/>: the one that stands there, and those projects copy there.</summary>
    /// <param name="path">A path, from the tree's root with forward separators.</param>
    public static CodeFileSet At(string path) => new(Named(path));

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
            : Patterns.Concat(Except ?? []).Select(pattern => GlobPattern.Problem(pattern) is { } wrong ? $"its pattern '{pattern}' {wrong}" : null).FirstOrDefault(wrong => wrong is not null)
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

        List<(string Path, CodeFileNames? Names)> all = [.. files];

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

    private static string Backwards(string text)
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

    /// <summary>Those that hold a wildcard, by the directory each begins with.</summary>
    private readonly Lazy<ILookup<string, string>> _wild;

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
        _wild = new(() => globs.Where(GlobPattern.IsPattern).ToLookup(CodeFileSet.Begins, StringComparer.Ordinal));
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
    /// each that begins above it with a wildcard, since one that is a path is of its own directory alone. Made once for
    /// each directory, so the globs of an item that begin in one are told what may leave theirs out at the cost of one.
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

        for (var above = directory; above.Length > 0;)
        {
            above = CodeGraphIds.DirectoryOf(above);
            below.AddRange(_wild.Value[above]);
        }

        return _below[directory] = new CodeFilesLeft([.. below.Order(StringComparer.Ordinal)]);
    }
}

/// <summary>
/// Which sets of files (<see cref="CodeFileSet"/>) hold a file, by its names, over every set of a graph. Each set is found
/// by where its pattern begins and what it names next, so a file is asked as many lookups as its path has runs of names -
/// never once a set - and only the globs of a folder it is in that end as its own name does are matched against it.
/// </summary>
internal sealed class CodeFileSets
{
    /// <summary>The sets whose pattern begins with a folder, by that folder.</summary>
    private readonly Dictionary<string, Below> _at = new(StringComparer.Ordinal);

    /// <summary>The sets whose pattern names, at any depth below a folder, the names they go on with - by those names, then by that folder.</summary>
    private readonly Dictionary<string, Dictionary<string, Ended>> _ending = new(StringComparer.Ordinal);

    /// <summary>The sets of one embedded name by that name.</summary>
    private readonly Dictionary<string, string> _whole = new(StringComparer.Ordinal);

    /// <summary>The sets of embedded names by the text such a name begins with.</summary>
    private readonly Dictionary<string, string> _beginning = new(StringComparer.Ordinal);

    /// <summary>The sets of embedded names by the text such a name ends with.</summary>
    private readonly Dictionary<string, string> _closing = new(StringComparer.Ordinal);

    /// <summary>Indexes <paramref name="sets"/>, each by the id of its node.</summary>
    /// <param name="sets">The graph's sets of files.</param>
    public CodeFileSets(IEnumerable<CodeFileSet> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);

        foreach (var set in sets)
        {
            if (set.Embedded)
            {
                var (by, text) = set.Pattern[0] == '*' ? (_closing, set.Pattern[1..])
                    : set.Pattern[^1] == '*' ? (_beginning, set.Pattern[..^1])
                    : (_whole, set.Pattern);

                by[text] = set.Id;
                continue;
            }

            // Each of its patterns finds it, what it leaves out held once for all of them.
            var left = new CodeFilesLeft(set.Except ?? []);

            foreach (var pattern in set.Patterns)
            {
                Add(new Rule(set.Id, left), pattern);
            }
        }
    }

    /// <summary>Whether there is no set.</summary>
    public bool None => _at.Count == 0 && _ending.Count == 0 && _whole.Count == 0 && _beginning.Count == 0 && _closing.Count == 0;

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

        Holding(path, path, holding);

        foreach (var copied in names?.Copied ?? [])
        {
            Holding(copied, path, holding);
        }

        foreach (var embedded in names?.Embedded ?? [])
        {
            Take(_whole, embedded, holding);

            for (var at = 1; at < embedded.Length; at++)
            {
                if (IsBoundary(embedded[at - 1]))
                {
                    Take(_beginning, embedded[..at], holding);
                    Take(_closing, embedded[at..], holding);
                }
            }
        }

        return holding;

        static void Take(Dictionary<string, string> by, string text, SortedSet<string> into)
        {
            if (by.TryGetValue(text, out var id))
            {
                into.Add(id);
            }
        }
    }

    /// <summary>Whether <paramref name="character"/> parts the names of a name a file is embedded by: a dot, as a resource's default name has, or a separator, as one made of a path has.</summary>
    internal static bool IsBoundary(char character) => character is '.' or '/';

    /// <summary>Takes into <paramref name="into"/> each set that holds the file seen at <paramref name="seen"/>, whose own path is <paramref name="path"/> - what a set leaves out is a path.</summary>
    private void Holding(string seen, string path, SortedSet<string> into)
    {
        // Where each name begins, and where the last one ends.
        List<int> starts = [0];

        for (var at = 0; at < seen.Length; at++)
        {
            if (seen[at] == '/')
            {
                starts.Add(at + 1);
            }
        }

        string Folder(int names) => names == 0 ? string.Empty : seen[..(starts[names] - 1)];

        for (var names = 0; names < starts.Count; names++)
        {
            if (_at.TryGetValue(Folder(names), out var below))
            {
                below.Take(seen[starts[names]..], path, into);
            }
        }

        if (_ending.Count == 0)
        {
            return;
        }

        for (var first = 0; first < starts.Count; first++)
        {
            for (var past = first + 1; past <= starts.Count; past++)
            {
                var run = past == starts.Count ? seen[starts[first]..] : seen[starts[first]..(starts[past] - 1)];

                if (!_ending.TryGetValue(run, out var folders))
                {
                    continue;
                }

                for (var names = 0; names <= first; names++)
                {
                    if (!folders.TryGetValue(Folder(names), out var ended))
                    {
                        continue;
                    }

                    if (past < starts.Count)
                    {
                        ended.Below?.Take(seen[starts[past]..], path, into);
                    }
                    else
                    {
                        foreach (var rule in ended.Files.Where(rule => !into.Contains(rule.Id) && !rule.Left.Holds(path)))
                        {
                            into.Add(rule.Id);
                        }
                    }
                }
            }
        }
    }

    /// <summary>Keeps the set of <paramref name="rule"/> by the names its <paramref name="pattern"/> begins with, and - where any number of names may follow those - the ones it goes on with.</summary>
    private void Add(Rule rule, string pattern)
    {
        var names = pattern.Split('/');
        var first = 0;

        // The last name is never a folder's: a pattern that is one path is that path's folder and its own name.
        while (first < names.Length - 1 && !GlobPattern.IsPattern(names[first]))
        {
            first++;
        }

        var folder = string.Join('/', names[..first]);
        var next = first + 1;

        while (names[first] == "**" && next < names.Length && !GlobPattern.IsPattern(names[next]))
        {
            next++;
        }

        if (next == first + 1)
        {
            Below.Of(_at, folder).Add(rule, string.Join('/', names[first..]));
            return;
        }

        var run = string.Join('/', names[(first + 1)..next]);
        var folders = _ending.TryGetValue(run, out var known) ? known : _ending[run] = new Dictionary<string, Ended>(StringComparer.Ordinal);
        var ended = folders.TryGetValue(folder, out var had) ? had : folders[folder] = new Ended();

        if (next == names.Length)
        {
            ended.Files.Add(rule);
        }
        else
        {
            (ended.Below ??= new Below()).Add(rule, string.Join('/', names[next..]));
        }
    }

    /// <summary>One set: the id of its node, and what is left out of it.</summary>
    private sealed record Rule(string Id, CodeFilesLeft Left);

    /// <summary>What follows one run of names at any depth below one folder: the sets that name a file so, and those that go on below a folder so named.</summary>
    private sealed class Ended
    {
        public List<Rule> Files { get; } = [];

        public Below? Below { get; set; }
    }

    /// <summary>
    /// The sets whose pattern goes on below one folder: those that take everything there, and each other by the text its
    /// glob ends with, so a file is matched against the globs alone that end as its name does.
    /// </summary>
    private sealed class Below
    {
        private readonly List<Rule> _everything = [];
        private readonly Dictionary<string, List<(Rule Rule, GlobPattern Within)>> _byEnd = new(StringComparer.Ordinal);
        private readonly SortedSet<int> _ends = [];

        /// <summary>The sets below <paramref name="folder"/> of <paramref name="folders"/>, made where it has none yet.</summary>
        public static Below Of(Dictionary<string, Below> folders, string folder)
            => folders.TryGetValue(folder, out var below) ? below : folders[folder] = new Below();

        public void Add(Rule rule, string within)
        {
            if (within == "**")
            {
                _everything.Add(rule);
                return;
            }

            var end = within[(within.AsSpan().LastIndexOfAny('*', '?', '/') + 1)..];
            (_byEnd.TryGetValue(end, out var alike) ? alike : _byEnd[end] = []).Add((rule, GlobPattern.OfFiles(within)));
            _ends.Add(end.Length);
        }

        /// <summary>Takes each set that holds the file at <paramref name="rest"/> below the folder, whose whole path is <paramref name="path"/>.</summary>
        public void Take(string rest, string path, SortedSet<string> into)
        {
            foreach (var rule in _everything.Where(rule => !into.Contains(rule.Id) && !rule.Left.Holds(path)))
            {
                into.Add(rule.Id);
            }

            var name = rest[(rest.LastIndexOf('/') + 1)..];

            foreach (var length in _ends)
            {
                if (length > name.Length)
                {
                    break;
                }

                foreach (var (rule, within) in _byEnd.TryGetValue(name[^length..], out var alike) ? alike : [])
                {
                    if (!into.Contains(rule.Id) && Matches(within, rest) && !rule.Left.Holds(path))
                    {
                        into.Add(rule.Id);
                    }
                }
            }
        }
    }

    /// <summary>Whether <paramref name="pattern"/> matches <paramref name="path"/>: never where the path is one no pattern reads (<see cref="GlobPattern.Reads"/>).</summary>
    internal static bool Matches(GlobPattern pattern, string path) => GlobPattern.Reads(path) && pattern.Matches(path);
}
