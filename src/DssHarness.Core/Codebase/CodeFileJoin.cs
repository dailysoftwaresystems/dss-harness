using System.Globalization;
using System.Text;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The files' join: what links code to the files it reads and a project to the files it takes in, in every language by
/// one set of rules, from what each extract keeps of its strings (<see cref="FileExtract.Literals"/>), the paths its code
/// makes (<see cref="FileExtract.Paths"/>) and what a project says (<see cref="FileExtract.Items"/>) - as the keys' join
/// links code to configuration. It names no language, and it is made whole at every link: a path means what the tree
/// holds, so a file added or taken away is joined anew with everything that could name it.
/// </summary>
/// <remarks>
/// <para>
/// A path is looked for where the code runs from: its file's directory, each directory above it that holds a project, and
/// the tree's root - a copy a project makes standing, for this, in that project's directory - and, as the end of a longer
/// path, anywhere below the nearest project, for a path is often finished by code that is not read. Only where none of
/// those holds it, anywhere in the tree. What begins at its own file's directory is looked for there alone. A string that
/// names nothing there is no edge.
/// </para>
/// <para>
/// What a string names follows from what it says. A file is named by its whole name, with or without the directories
/// before it. A directory stands for every file in it, so a word alone is never one's name: a separator says it is, or
/// the code does, by joining it to others or listing it - and then one name alone is a directory's only where the code
/// runs from, since every <c>src</c> of a tree is called so, and what is below one of them says nothing of the others.
/// No name at all - <c>.</c>, <c>..</c>, the file's own directory by itself - is no place apart from where the code runs,
/// and reads nothing but a pattern given with it, which, but at the file's own directory, must hold a character that
/// tells one name from another. So what a word means follows from how it is written, and never from a list of words too
/// common, and nothing is dropped for how much it matches.
/// </para>
/// <para>
/// Several files one string can mean, those copied to one path, a directory's, a pattern's and those embedded by names
/// that begin or end alike are one node (<see cref="CodeFileSet"/>) with one edge to it, so the edges grow with the code
/// and never with what it reads. Every lookup is by a name: a path's last name, then each before it, through an index of
/// each ending made once, as it is asked for (<see cref="Endings"/>) - so the whole costs what the tree's paths and the
/// code's strings do, however many files one name has.
/// </para>
/// <para>
/// What a project's items take in costs what they write, too: the globs of one item that begin in one directory are one
/// set, which says each of them and what the item leaves out below that directory once (<see cref="CodeFilesLeft.Below"/>,
/// worked out once for the directory); the files below it are asked once of all its globs, and a file is held only
/// against the globs left out that its names may meet, each found by where it begins and what it names next.
/// </para>
/// </remarks>
internal sealed class CodeFileJoin
{
    /// <summary>What a path's names are written apart by, on one system or another.</summary>
    private const string Separators = "/\\";

    private readonly IReadOnlyList<CodeGraphFile> _files;

    /// <summary>The path of every file of the tree, in ordinal order.</summary>
    private readonly string[] _paths;

    /// <summary>The path of every file of the tree.</summary>
    private readonly HashSet<string> _held;

    /// <summary>Every directory that holds a file, or a copy of one; the tree's root is empty.</summary>
    private readonly HashSet<string> _directories = new(StringComparer.Ordinal);

    /// <summary>Every directory that holds a project, but for one that only names others.</summary>
    private readonly HashSet<string> _projects = new(StringComparer.Ordinal);

    /// <summary>The last name of every file, copy and directory: what a string that names one ends with.</summary>
    private readonly HashSet<string> _last = new(StringComparer.Ordinal);

    /// <summary>The files copied to each path a copy is seen at.</summary>
    private readonly Dictionary<string, List<string>> _copies = new(StringComparer.Ordinal);

    /// <summary>The files embedded by each name.</summary>
    private readonly Dictionary<string, List<string>> _embedded = new(StringComparer.Ordinal);

    /// <summary>The names files are embedded by, which a string may begin or end at a boundary of their names.</summary>
    private EmbeddedNames _embeddedNames = new([]);

    private readonly Dictionary<string, Reader> _readers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CodeFileSet> _sets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (SortedSet<string> Copied, SortedSet<string> Embedded)> _names = new(StringComparer.Ordinal);

    /// <summary>One reading after the join at a time (<see cref="ReadsOf"/>).</summary>
    private readonly Lock _reading = new();

    /// <summary>The sets the reading after the join under way found that the join holds none of: its own; none during the join.</summary>
    private Dictionary<string, CodeFileSet>? _readingSets;
    private readonly List<CodeEdge> _edges = [];

    private Endings _fileEndings = new([]);
    private Endings _directoryEndings = new([]);

    private CodeFileJoin(IReadOnlyList<CodeGraphFile> files)
    {
        _files = files;
        _paths = [.. files.Select(file => file.Path).Order(StringComparer.Ordinal)];
        _held = _paths.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The files' join of <paramref name="files"/>, a tree's.</summary>
    /// <param name="files">Every file of the graph, once each, whatever became of it: one with no extract is a file others read.</param>
    public static CodeFilesJoined Of(IReadOnlyList<CodeGraphFile> files) => Join(files).Joined;

    /// <summary>
    /// The join of <paramref name="files"/>, kept: what it joined (<see cref="Joined"/>), and able to read the strings of
    /// one file more against the tree as it was joined (<see cref="ReadsOf"/>), so a tree is joined once however many ask
    /// of it after.
    /// </summary>
    /// <param name="files">Every file of the graph, once each, whatever became of it.</param>
    internal static CodeFileJoin Join(IReadOnlyList<CodeGraphFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var join = new CodeFileJoin(files);

        foreach (var path in join._paths)
        {
            Work.Step();
            join.Seen(path);
        }

        join.Include();
        join.Index();
        join.Read();
        join.Joined = new CodeFilesJoined(
            join._edges,
            join._sets,
            join._names.ToDictionary(names => names.Key, names => new CodeFileNames([.. names.Value.Copied], [.. names.Value.Embedded]), StringComparer.Ordinal));

        return join;
    }

    /// <summary>What the join joined: the edges, the sets and the names of its files.</summary>
    internal CodeFilesJoined Joined { get; private set; } = null!;

    /// <summary>
    /// What <paramref name="files"/>' code reads, against the tree as it was joined: an edge for each place each string
    /// and each path names something the tree holds - for files the tree keeps out of its links, asked of after the join -
    /// with each set those edges lead to that the join holds none of. The join is the view's, which answers from any number
    /// of threads at once, so a reading after it never changes it: the sets it finds are its answer's own, never added to
    /// the join's (<see cref="Joined"/>), and one reading at a time is made, as what it learns of where a folder's code runs
    /// is kept for the next.
    /// </summary>
    /// <param name="files">Files of the tree, with the strings and paths their code keeps.</param>
    internal (IReadOnlyList<CodeEdge> Edges, IReadOnlyDictionary<string, CodeFileSet> Sets) ReadsOf(IEnumerable<CodeGraphFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        lock (_reading)
        {
            var sets = new Dictionary<string, CodeFileSet>(StringComparer.Ordinal);
            _readingSets = sets;

            try
            {
                return ([.. files.SelectMany(Reading)], sets);
            }
            finally
            {
                _readingSets = null;
            }
        }
    }

    /// <summary>Keeps the last name of <paramref name="path"/>, where a file or a copy of one is seen, and every directory above it.</summary>
    private void Seen(string path)
    {
        _last.Add(CodeGraphIds.FileName(path));

        for (var directory = CodeGraphIds.DirectoryOf(path); _directories.Add(directory) && directory.Length > 0; directory = CodeGraphIds.DirectoryOf(directory))
        {
            Work.Step();
            _last.Add(CodeGraphIds.FileName(directory));
        }
    }

    /// <summary>What each project takes in: its edges, and the names it gives each file it copies or embeds.</summary>
    private void Include()
    {
        foreach (var file in _files)
        {
            Work.Step();
            if (file.Extract is not { } extract)
            {
                continue;
            }

            var project = extract.Nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Project);
            var directory = CodeGraphIds.DirectoryOf(file.Path);

            if (project is not null && project.SubKind != CodeSubKinds.Solution)
            {
                _projects.Add(directory);
            }

            // Of the project's items that copy a file, the last says where it is seen, and of those that embed it, by what name.
            var copied = new Dictionary<string, string>(StringComparer.Ordinal);
            var embedded = new Dictionary<string, string>(StringComparer.Ordinal);
            var from = project?.Id.Whole() ?? CodeGraphIds.FileId(file.Path);

            foreach (var item in extract.Items ?? [])
            {
                Work.Step();
                var except = new CodeFilesLeft([.. (item.Except ?? []).Select(written => Taken(directory, written)).OfType<string>().Distinct(StringComparer.Ordinal)]);
                List<string> taken = [.. item.Files.Select(written => Taken(directory, written)).OfType<string>().Distinct(StringComparer.Ordinal).Where(glob => GlobPattern.IsPattern(glob) || !except.Holds(glob))];

                // The item's globs that begin in one directory are one set, of what the item leaves out told by what may be in
                // it alone; a file it names is a node of its own. Each is taken where the first of it is written.
                var sets = taken.Where(GlobPattern.IsPattern).GroupBy(glob => CodeFileSet.Begins(glob), StringComparer.Ordinal)
                    .ToDictionary(globs => globs.Key, globs => new CodeFileSet(globs.First()) { Also = globs.Skip(1).ToList() is { Count: > 0 } also ? also : null }, StringComparer.Ordinal);

                foreach (var glob in taken)
                {
                    Work.Step();
                    var whole = GlobPattern.IsPattern(glob) ? sets[CodeFileSet.Begins(glob)] : null;

                    if (whole is not null && whole.Pattern != glob)
                    {
                        continue;
                    }

                    var left = whole is null ? except : except.Below(whole.Directory);
                    var set = whole is null ? null : whole with { Except = left.Globs.Count > 0 ? left.Globs : null };

                    if ((set is null ? CodeGraphIds.FileId(glob) : Keep(set)) is { } id)
                    {
                        _edges.Add(new CodeEdge(from, id, CodeEdgeKinds.Includes, item.Line, CodeConfidences.Exact));

                        if (item.Builds)
                        {
                            _edges.Add(new CodeEdge(CodeGraphIds.FileId(file.Path), id, CodeEdgeKinds.Imports, item.Line, CodeConfidences.Exact));
                        }
                    }

                    // A name for each file is made only where the project gives it one: what it only takes in is found where it stands.
                    if (!item.Copies && item.Embedded is null)
                    {
                        continue;
                    }

                    foreach (var (path, between) in (set is null ? [(glob, string.Empty)] : Matched(set)).Where(one => !left.Holds(one.Path)))
                    {
                        Work.Step();
                        var seen = item.Seen is { } template ? Filled(template, path, between, null)
                            : directory.Length == 0 || path.StartsWith(directory + "/", StringComparison.Ordinal) ? path[(directory.Length == 0 ? 0 : directory.Length + 1)..]
                            : between + CodeGraphIds.FileName(path);

                        if (item.Copies && CodeGraphIds.Normalize(CodeGraphIds.In(directory, seen)) is { Length: > 0 } at)
                        {
                            copied[path] = at;
                        }

                        if (item.Embedded is { } named)
                        {
                            embedded[path] = Filled(named, path, between, seen);
                        }
                    }
                }
            }

            foreach (var (path, at) in copied.Where(copy => !string.Equals(copy.Key, copy.Value, StringComparison.Ordinal)))
            {
                Work.Step();
                // Projects of one directory may copy a file to one place, where it is one file.
                if (NamesOf(path).Copied.Add(at))
                {
                    (_copies.TryGetValue(at, out var files) ? files : _copies[at] = []).Add(path);
                    Seen(at);
                }
            }

            foreach (var (path, name) in embedded.Where(one => one.Value.Length > 0))
            {
                Work.Step();
                NamesOf(path).Embedded.Add(name);
            }
        }
    }

    /// <summary>
    /// What <paramref name="written"/>, relative to <paramref name="directory"/>, takes in or leaves out, from the tree's
    /// root: the file it names, or the glob it is; <see langword="null"/> where it climbs out of the tree, names no file
    /// the tree holds - a directory among them, as MSBuild's items do, a reader that means everything in one writing the
    /// glob of it (<see cref="ExtractItem.Files"/>) - or is no glob a set holds.
    /// </summary>
    private string? Taken(string directory, string written)
    {
        if (CodeGraphIds.Normalize(CodeGraphIds.In(directory, written)) is not { } path)
        {
            return null;
        }

        var glob = GlobPattern.IsPattern(path) || _held.Contains(path) ? path : null;

        return glob is not null && GlobPattern.Problem(glob) is null && _directories.Contains(CodeFileSet.Begins(glob)) ? glob : null;
    }

    /// <summary>
    /// Each file of the tree a pattern of <paramref name="set"/> matches, whatever it leaves out, with the directories
    /// between the one its patterns begin with and the file, each followed by a separator: of the files of that
    /// directory, each asked once of all its patterns at once, through their index (<see cref="CodeFileSets"/>), so an
    /// item of many globs costs the files below their directory and not those times its globs.
    /// </summary>
    private IEnumerable<(string Path, string Between)> Matched(CodeFileSet set)
    {
        var begins = set.Directory;
        var first = begins.Length == 0 ? 0 : begins.Length + 1;
        var patterns = new CodeFileSets([set with { Except = null }]);
        var (from, to) = Endings.Below(_paths, begins);

        for (var at = from; at < to; at++)
        {
            Work.Step();
            var path = _paths[at];

            if (GlobPattern.Reads(path) && patterns.Holding(path, null).Count > 0)
            {
                yield return (path, path[first..(path.LastIndexOf('/') + 1 is var last && last > first ? last : first)]);
            }
        }
    }

    /// <summary>
    /// <paramref name="template"/>, a name an item gives each file (<see cref="ExtractItem"/>), filled for
    /// <paramref name="path"/> - <paramref name="between"/> its directories below the one the glob begins with, and
    /// <paramref name="seen"/> where its project sees it, where that is known - read once from its start, so a file's own
    /// name that holds braces fills nothing. The one rule of filling one: an MSBuild project asks it of one file too.
    /// </summary>
    /// <param name="template">The name.</param>
    /// <param name="path">The file.</param>
    /// <param name="between">Its directories below the one its glob begins with; empty for a file named alone.</param>
    /// <param name="seen">Where its project sees it; <see langword="null"/> where that is not known.</param>
    internal static string Filled(string template, string path, string between, string? seen)
    {
        var name = CodeGraphIds.FileName(path);
        var dot = name.LastIndexOf('.');
        var filled = new StringBuilder();

        for (var at = 0; at < template.Length;)
        {
            var end = template[at] == '{' ? template.IndexOf('}', at) : -1;

            var value = end < 0 ? null : template[at..(end + 1)] switch
            {
                "{dir}" => between,
                "{name}" => dot > 0 ? name[..dot] : name,
                "{ext}" => dot > 0 ? name[dot..] : string.Empty,
                "{path}" => seen,
                "{dotted}" when seen is not null => string.Concat(CodeGraphIds.DirectoryOf(seen.Replace('\\', '/')).Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Identifier)),
                _ => null,
            };

            if (value is null)
            {
                filled.Append(template[at++]);
            }
            else
            {
                filled.Append(value);
                at = end + 1;
            }
        }

        return filled.ToString();
    }

    /// <summary>
    /// A directory's name as a part of a name a file is embedded by, followed by its dot: each of its own dotted parts made
    /// an identifier - what no identifier holds an underscore, and a first character that only may follow one put after an
    /// underscore - and a name that would be an underscore alone two, as a .NET resource's default name is made.
    /// </summary>
    private static string Identifier(string directory)
    {
        static bool Connects(char character) => char.GetUnicodeCategory(character) == UnicodeCategory.ConnectorPunctuation;

        static bool Follows(char character) => char.IsLetterOrDigit(character) || Connects(character)
            || char.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

        static string Part(string part)
        {
            if (part.Length == 0)
            {
                return part;
            }

            var made = new StringBuilder();

            if (!char.IsLetter(part[0]) && !Connects(part[0]))
            {
                made.Append('_');
            }

            if (Follows(part[0]))
            {
                made.Append(part[0]);
            }

            foreach (var character in part.AsSpan(1))
            {
                made.Append(Follows(character) ? character : '_');
            }

            return made.ToString();
        }

        var identifier = string.Join('.', directory.Split('.').Select(Part));
        return (identifier == "_" ? "__" : identifier) + ".";
    }

    /// <summary>The names kept so far of the file at <paramref name="path"/>.</summary>
    private (SortedSet<string> Copied, SortedSet<string> Embedded) NamesOf(string path)
        => _names.TryGetValue(path, out var names) ? names : _names[path] = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));

    /// <summary>The indexes a path and an embedded name are looked up in, once every copy and every embedded name is known.</summary>
    private void Index()
    {
        _fileEndings = new Endings([.. _paths.Concat(_copies.Keys.Where(copy => !_held.Contains(copy))).Order(StringComparer.Ordinal)]);
        _directoryEndings = new Endings([.. _directories.Where(directory => directory.Length > 0).Order(StringComparer.Ordinal)]);

        foreach (var (path, (_, embedded)) in _names)
        {
            Work.Step();
            foreach (var name in embedded)
            {
                (_embedded.TryGetValue(name, out var files) ? files : _embedded[name] = []).Add(path);
            }
        }

        _embeddedNames = new EmbeddedNames(_names.SelectMany(file => file.Value.Embedded.Select(name => (name, file.Key))));
    }

    /// <summary>What each file's code reads: an edge for each place each string and each path names something the tree holds.</summary>
    private void Read() => _edges.AddRange(_files.SelectMany(Reading));

    /// <summary>What <paramref name="file"/>'s code reads: an edge for each place each string and each path names something the tree holds.</summary>
    private IEnumerable<CodeEdge> Reading(CodeGraphFile file)
    {
        Work.Step();

        if (file.Extract is not { } extract)
        {
            yield break;
        }

        var reader = ReaderOf(CodeGraphIds.DirectoryOf(file.Path));
        var itself = CodeGraphIds.FileId(file.Path);

        foreach (var literal in extract.Literals ?? [])
        {
            Work.Step();
            // A part of a path the code makes names nothing of its own; what a file is embedded by is made of no path's names.
            var named = literal.Places.Any(place => !place.Joined) ? Written(reader, literal.Value) : Found.Nothing;
            var embedded = EmbeddedAs(literal.Value);

            foreach (var place in named.Ids.Count + embedded.Ids.Count > 0 ? literal.Places : [])
            {
                Work.Step();
                var from = place.Node?.Whole() ?? itself;
                var line = place.Line;

                foreach (var edge in Edges(from, place.Joined ? Found.Nothing : named, line))
                {
                    yield return edge;
                }

                foreach (var edge in Edges(from, embedded, line))
                {
                    yield return edge;
                }
            }
        }

        foreach (var path in extract.Paths ?? [])
        {
            Work.Step();

            foreach (var edge in Edges(path.Node?.Whole() ?? itself, Meant(reader, path.Names, path.Beside, directory: true, path.Within), path.Line))
            {
                yield return edge;
            }
        }
    }

    /// <summary>An edge from <paramref name="from"/> on <paramref name="line"/> to each thing <paramref name="found"/> holds.</summary>
    private static IEnumerable<CodeEdge> Edges(string from, Found found, int line)
        => found.Ids.Select(id => new CodeEdge(from, id, CodeEdgeKinds.Reads, line, found.Confidence));

    /// <summary>
    /// What the string <paramref name="value"/> names for <paramref name="reader"/>: told first by its last name, which
    /// most strings give no file and no directory, so a string is cleaned and looked for only where it can name one.
    /// </summary>
    private Found Written(Reader reader, string value)
    {
        var text = value.AsSpan().Trim(Separators);
        var last = text[(text.LastIndexOfAny(Separators) + 1)..];

        // No file and no directory has an empty name, so a text of separators alone, or none, is none of one.
        if (!_last.GetAlternateLookup<ReadOnlySpan<char>>().Contains(last))
        {
            return Found.Nothing;
        }

        // A separator between two names, or after the last, says a directory may be meant; one before the first says nothing of it.
        return Meant(reader, CodeGraphIds.Clean(value), beside: false, directory: last.Length < text.Length || value[^1] is '/' or '\\', within: null);
    }

    /// <summary>
    /// What the path of the names <paramref name="written"/> is for <paramref name="reader"/>: the file it names, else -
    /// where <paramref name="directory"/> says one may be meant, or <paramref name="within"/> says what of it - the
    /// directory, as the set of what is read of it.
    /// </summary>
    /// <param name="reader">Where the code runs from.</param>
    /// <param name="written">The names, cleaned.</param>
    /// <param name="beside">Whether they begin at its file's directory.</param>
    /// <param name="directory">Whether they may name a directory.</param>
    /// <param name="within">The glob of what is read below the directory they name; none where they are the whole path.</param>
    private Found Meant(Reader reader, string written, bool beside, bool directory, string? within)
    {
        string[] names = written == "." ? [] : written.Split('/');
        var climbs = names.TakeWhile(name => name == "..").Count();
        var named = string.Join('/', names[climbs..]);

        // No name at all is no place but the one it begins at, which is its own only at its file's directory: there what it
        // says of the files below is read, and anywhere else only a pattern that tells one name from another.
        if (named.Length == 0 && (within is null || (!beside && !within.AsSpan().ContainsAnyExcept("*?/."))))
        {
            return Found.Nothing;
        }

        return named.Length > 0 && within is null && Look(reader, written, named, climbs > 0, beside, directories: false, null) is { Ids.Count: > 0 } file ? file
            : directory || within is not null ? Look(reader, written, named, climbs > 0, beside, directories: true, within ?? "**")
            : Found.Nothing;
    }

    /// <summary>
    /// The files <paramref name="written"/> names for <paramref name="reader"/> - or, where <paramref name="directories"/>
    /// says so, what <paramref name="within"/> takes of the directories it names: at its file's directory alone where it
    /// begins there; else at each place the code runs from and, as the end of a longer path, below the nearest project -
    /// and, where none of those holds it, anywhere in the tree. Several it ends are one set.
    /// </summary>
    /// <param name="reader">Where the code runs from.</param>
    /// <param name="written">The names, with the climbs they begin with.</param>
    /// <param name="named">The names past those climbs.</param>
    /// <param name="climbs">Whether they begin with any.</param>
    /// <param name="beside">Whether they begin at its file's directory.</param>
    /// <param name="directories">Whether they name directories, and not files.</param>
    /// <param name="within">The glob of what is read below a directory they name.</param>
    private Found Look(Reader reader, string written, string named, bool climbs, bool beside, bool directories, string? within)
    {
        var ids = new List<string>();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var several = false;

        void Take(string? at)
        {
            if (at is null)
            {
                return;
            }

            // What is copied to one path, and the file that stands there, are one set: that path's.
            var copies = directories ? null : _copies.GetValueOrDefault(at);
            var files = (copies?.Count ?? 0) + (!directories && _held.Contains(at) ? 1 : 0);

            var found = directories ? (_directories.Contains(at) ? Keep(CodeFileSet.Under(at, within!)) : null)
                : files > 1 ? Keep(CodeFileSet.At(at))
                : files == 1 ? CodeGraphIds.FileId(copies is null ? at : copies[0])
                : null;

            if (found is not null && taken.Add(found))
            {
                ids.Add(found);
                several |= files > 1;
            }
        }

        if (beside)
        {
            Take(CodeGraphIds.Normalize(CodeGraphIds.In(reader.Directory, written)));
            return new Found(ids, ids.Count == 1 && !several ? CodeConfidences.Exact : CodeConfidences.Candidates);
        }

        // The end of a longer path is looked for by a file's name, and by two of a directory's: one directory's name alone
        // tells it from no other of that name.
        var names = named.Split('/');
        var ends = named.Length > 0 && (!directories || names.Length > 1);

        bool Ended(string below)
        {
            var (count, first) = (directories ? _directoryEndings : _fileEndings).Below(below, names);

            if (count == 1)
            {
                Take(first);
            }
            else if (count > 1 && Keep(CodeFileSet.Ending(below, named, directories ? within : null)) is { } set)
            {
                ids.Add(set);
            }

            return count > 1;
        }

        var ended = ends && Ended(reader.Project);

        foreach (var place in reader.Places)
        {
            Work.Step();
            // Below the nearest project, what several paths end with is in their set already.
            string?[] looked = climbs ? [CodeGraphIds.Normalize(CodeGraphIds.In(place, written)), CodeGraphIds.Normalize(CodeGraphIds.In(place, named))] : [CodeGraphIds.Normalize(CodeGraphIds.In(place, written))];

            foreach (var at in looked)
            {
                Work.Step();
                if (at is not null && !(ended && Endings.IsBelow(at, reader.Project)))
                {
                    Take(at);
                }
            }
        }

        ended |= ids.Count == 0 && ends && reader.Project.Length > 0 && Ended(string.Empty);

        return new Found(ids, ids.Count == 1 && !ended && !several ? CodeConfidences.Unique : CodeConfidences.Candidates);
    }

    /// <summary>
    /// What the string <paramref name="value"/> names by what projects embed files by: a whole such name, one's ending of
    /// two names or more, or - where it ends with the separator it goes on after - the beginning of every one it begins.
    /// </summary>
    private Found EmbeddedAs(string value)
    {
        if (_embedded.Count == 0)
        {
            return Found.Nothing;
        }

        if (_embedded.TryGetValue(value, out var whole))
        {
            return whole.Count == 1 ? new Found([CodeGraphIds.FileId(whole[0])], CodeConfidences.Unique) : Several(value, CodeConfidences.Candidates);
        }

        // An ending may be written with the separator it begins after: ".Templates.a.json".
        var ending = value.Length > 1 && CodeFileSets.IsBoundary(value[0]) ? value[1..] : value;

        if (_embeddedNames.Ends(ending, out var one))
        {
            return one is not null ? new Found([CodeGraphIds.FileId(one)], CodeConfidences.Unique) : Several($"*{ending}", CodeConfidences.Candidates);
        }

        return _embeddedNames.Begins(value) ? Several($"{value}*", CodeConfidences.Unique) : Found.Nothing;

        Found Several(string pattern, string confidence)
            => Keep(new CodeFileSet(pattern) { Embedded = true }) is { } set ? new Found([set], confidence) : Found.Nothing;
    }

    /// <summary>
    /// The id of <paramref name="set"/>, kept as one of the graph's - by a reading after the join, as that reading's own
    /// (<see cref="ReadsOf"/>), the join's left as it was; <see langword="null"/> where it is none a graph holds.
    /// </summary>
    private string? Keep(CodeFileSet set)
    {
        var id = set.Id;

        if (_sets.ContainsKey(id) || _readingSets?.ContainsKey(id) == true)
        {
            return id;
        }

        if (set.Problem() is not null)
        {
            return null;
        }

        (_readingSets ?? _sets)[id] = set;
        return id;
    }

    /// <summary>Where the code of the files of <paramref name="directory"/> runs from, found once.</summary>
    private Reader ReaderOf(string directory)
    {
        if (_readers.TryGetValue(directory, out var reader))
        {
            return reader;
        }

        List<string> places = [directory];
        string? project = null;

        for (var above = directory; ; above = CodeGraphIds.DirectoryOf(above))
        {
            Work.Step();
            if (_projects.Contains(above))
            {
                project ??= above;
                places.Add(above);
            }

            if (above.Length == 0)
            {
                break;
            }
        }

        places.Add(string.Empty);

        return _readers[directory] = new Reader(directory, [.. places.Distinct(StringComparer.Ordinal)], project ?? string.Empty);
    }

    /// <summary>Where the code of a directory's files runs from.</summary>
    /// <param name="Directory">The directory.</param>
    /// <param name="Places">That directory, each above it that holds a project, and the tree's root, each once.</param>
    /// <param name="Project">The directory of the nearest project above it, its own among them; empty where none is.</param>
    private sealed record Reader(string Directory, IReadOnlyList<string> Places, string Project);

    /// <summary>
    /// The names files are embedded by, in order as they are written and as they read backwards, so a string is told as
    /// the beginning of one, or its ending, at a boundary of its names by searching each order: nothing is kept of a name
    /// but itself and its reading backwards, however many boundaries it has, and a string is asked in work linear in its
    /// length beside the search.
    /// </summary>
    private sealed class EmbeddedNames
    {
        private readonly (string Name, string Path)[] _forwards;

        private readonly (string Name, string Path)[] _backwards;

        /// <summary>For each place of <see cref="_backwards"/>, the first after it of another file's name, so whether a stretch of them is one file's is told at once.</summary>
        private readonly int[] _otherAfter;

        /// <summary>Orders <paramref name="names"/>, each name a file is embedded by with the file's path.</summary>
        public EmbeddedNames(IEnumerable<(string Name, string Path)> names)
        {
            _forwards = [.. names.OrderBy(one => one.Name, StringComparer.Ordinal)];
            _backwards = [.. _forwards.Select(one => (CodeFilesSeen.Backwards(one.Name), one.Path)).OrderBy(one => one.Item1, StringComparer.Ordinal)];
            _otherAfter = new int[_backwards.Length];

            for (var at = _backwards.Length - 1; at >= 0; at--)
            {
                _otherAfter[at] = at + 1 == _backwards.Length ? _backwards.Length
                    : _backwards[at + 1].Path != _backwards[at].Path ? at + 1
                    : _otherAfter[at + 1];
            }
        }

        /// <summary>Whether <paramref name="value"/>, which ends with the separator it goes on after, begins a name: one it is not the whole of, which is looked up first.</summary>
        public bool Begins(string value)
        {
            if (value.Length == 0 || !CodeFileSets.IsBoundary(value[^1]))
            {
                return false;
            }

            var (from, to) = CodeFilesSeen.Beginning(_forwards.Length, at => _forwards[at].Name, value);
            return from < to;
        }

        /// <summary>
        /// Whether <paramref name="ending"/>, of two names or more, ends a name after a boundary of its names: one name alone
        /// - an extension, a word - ends too many to be read as the end of one. <paramref name="file"/> is the one file of
        /// all it ends, or <see langword="null"/> where they are several files'.
        /// </summary>
        public bool Ends(string ending, out string? file)
        {
            file = null;

            if (!ending.AsSpan().ContainsAny('.', '/'))
            {
                return false;
            }

            var backwards = CodeFilesSeen.Backwards(ending);
            var found = false;
            var several = false;

            foreach (var boundary in new[] { '.', '/' })
            {
                var (from, to) = CodeFilesSeen.Beginning(_backwards.Length, at => _backwards[at].Name, backwards + boundary);

                if (from == to)
                {
                    continue;
                }

                several |= _otherAfter[from] < to || (found && file != _backwards[from].Path);
                file = _backwards[from].Path;
                found = true;
            }

            if (several)
            {
                file = null;
            }

            return found;
        }
    }

    /// <summary>What a string or a path was found to name: the ids of files and of sets of files, and how sure each is.</summary>
    private sealed record Found(IReadOnlyList<string> Ids, string Confidence)
    {
        public static Found Nothing { get; } = new([], CodeConfidences.Candidates);
    }

    /// <summary>
    /// Paths by how they end: the ones whose last name is one name, of those the ones whose name before it is another, and
    /// so on, each such group made from the one it is part of the first time it is asked for - so every path is put in a
    /// group once for each of its names at most, and a lookup costs the names it gives.
    /// </summary>
    /// <param name="paths">The paths, in ordinal order.</param>
    private sealed class Endings(IReadOnlyList<string> paths)
    {
        private readonly Group _all = new([.. Enumerable.Range(0, paths.Count)]);

        /// <summary>How many of the paths below <paramref name="directory"/> - of them all, where that is the tree's root - end with <paramref name="names"/>, and the first of them.</summary>
        public (int Count, string? First) Below(string directory, IReadOnlyList<string> names)
        {
            var group = _all;

            for (var read = 0; read < names.Count; read++)
            {
                group.Before ??= Before(group, read);

                if (!group.Before.TryGetValue(names[names.Count - 1 - read], out var next))
                {
                    return (0, null);
                }

                group = next;
            }

            var (from, to) = Below(directory, group.Paths.Length, at => paths[group.Paths[at]]);
            return (to - from, to > from ? paths[group.Paths[from]] : null);
        }

        /// <summary>Where, in <paramref name="paths"/> in ordinal order, those below <paramref name="directory"/> begin, and past which they end: all of them, where it is the tree's root.</summary>
        public static (int From, int To) Below(string[] paths, string directory) => Below(directory, paths.Length, at => paths[at]);

        /// <summary>Whether <paramref name="path"/> is below <paramref name="directory"/>, as every path is below the tree's root.</summary>
        public static bool IsBelow(string path, string directory) => directory.Length == 0 || path.StartsWith(directory + "/", StringComparison.Ordinal);

        /// <summary>
        /// Where, of <paramref name="count"/> paths in ordinal order, those below <paramref name="directory"/> begin and end:
        /// they stand together, as each begins with its name and a separator.
        /// </summary>
        private static (int From, int To) Below(string directory, int count, Func<int, string> path)
            => CodeFilesSeen.Beginning(count, path, directory.Length == 0 ? string.Empty : directory + "/");

        /// <summary>The paths of <paramref name="group"/>, whose last <paramref name="read"/> names are alike, by the name before those; one with no name left is in none.</summary>
        private Dictionary<string, Group> Before(Group group, int read)
        {
            var before = new Dictionary<string, List<int>>(StringComparer.Ordinal);

            foreach (var at in group.Paths)
            {
                if (NameFromEnd(paths[at], read) is { } name)
                {
                    (before.TryGetValue(name, out var alike) ? alike : before[name] = []).Add(at);
                }
            }

            return before.ToDictionary(alike => alike.Key, alike => new Group([.. alike.Value]), StringComparer.Ordinal);
        }

        /// <summary>The name of <paramref name="path"/> with <paramref name="read"/> names after it; <see langword="null"/> where it has too few.</summary>
        private static string? NameFromEnd(string path, int read)
        {
            var end = path.Length;

            for (; read > 0; read--)
            {
                end = end > 0 ? path.LastIndexOf('/', end - 1) : -1;

                if (end < 0)
                {
                    return null;
                }
            }

            return end == 0 ? null : path[(path.LastIndexOf('/', end - 1) + 1)..end];
        }

        /// <summary>Paths whose last names are alike, by their places in ordinal order, and - once asked for - by the name before those.</summary>
        private sealed class Group(int[] paths)
        {
            public int[] Paths { get; } = paths;

            public Dictionary<string, Group>? Before { get; set; }
        }
    }
}

/// <summary>What the files' join made of a tree (<see cref="CodeFileJoin"/>).</summary>
/// <param name="Edges">Its edges: each place code reads something, and each item a project takes in.</param>
/// <param name="Sets">The sets of files those edges reach, by the id of each one's node.</param>
/// <param name="Names">The names each file is known by besides its path, where a project gives it some, by path.</param>
internal sealed record CodeFilesJoined(
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyDictionary<string, CodeFileSet> Sets,
    IReadOnlyDictionary<string, CodeFileNames> Names);
