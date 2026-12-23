using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The files' join: what links code to the files it reads and a project to the files it takes in, in every language by
/// one set of rules, from what each extract keeps of its strings (<see cref="FileExtract.Literals"/>), the paths its code
/// makes (<see cref="FileExtract.Paths"/>) and what a project says (<see cref="FileExtract.Items"/>) - and of the reads, those
/// that bind what they read to a type (<see cref="ExtractBinding"/>), which the keys' join follows. It names no language.
/// What it looks things up in is kept from one link to the next and changed by the paths a change touched alone
/// (<see cref="Changed"/>); what it joins is made whole of those tables (<see cref="Joined"/>): a path means what the tree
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
/// and never with what it reads. Every lookup is by a name: a path's last name, then each before it, through a tree of
/// the names read from the last that is kept as the paths come and go, each ending a place of it that every path ending
/// alike shares (<see cref="KeptPrefixes"/>, <see cref="Tables.FileEndings"/>) - so what it keeps of the endings is a name
/// a place, what the tree's places and directories write at most, and the whole costs what those and the code's strings
/// do, however many files one name has. The names files are embedded by are kept so too, read from their first and from
/// their last.
/// </para>
/// <para>
/// What a project's items take in costs what they write, too: the globs of one item that begin in one directory are one
/// set, which says each of them and what the item leaves out below that directory once (<see cref="CodeFilesLeft.Below"/>,
/// worked out once for the directory); the files below it are asked once of all its globs, and a file is held only
/// against the globs left out that its names may meet, each found by where it begins and what it names next. The items
/// that name the files they take in are kept by where their globs begin (<see cref="Tables.NamingBelow"/>), so a file's
/// names are made of the items above it alone, and a project's items changed make again the names of the files below
/// where they begin and no other.
/// </para>
/// </remarks>
internal sealed class CodeFileJoin
{
    /// <summary>What a path's names are written apart by, on one system or another.</summary>
    private const string Separators = "/\\";

    /// <summary>Each boundary of the names of a name files are embedded by (<see cref="CodeFileSets.IsBoundary"/>), as a text.</summary>
    private static readonly string[] Boundaries = [".", "/"];

    /// <summary>The order the items that name files are kept in: by the file that says them, then as it says them.</summary>
    private static readonly Comparer<Naming> NamingOrder = Comparer<Naming>.Create(static (one, other) =>
        string.CompareOrdinal(one.Path, other.Path) is var path and not 0 ? path
        : one.Item != other.Item ? one.Item.CompareTo(other.Item)
        : one.Glob.CompareTo(other.Glob));

    private static readonly ImmutableSortedSet<string> NoPaths = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    private static readonly ImmutableSortedSet<Naming> NoNamings = ImmutableSortedSet.Create<Naming>(NamingOrder);

    /// <summary>What it looks things up in, kept from one join to the next (<see cref="Changed"/>).</summary>
    private readonly Tables _tables;

    /// <summary>What each lookup of the reading under way reads is told to (<see cref="FileOf"/>); none where nothing asks.</summary>
    private Action<Lookup, string>? _told;

    private readonly Dictionary<string, Reader> _readers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CodeFileSet> _sets = new(StringComparer.Ordinal);

    /// <summary>One reading at a time: the join's own (<see cref="Joined"/>), or one file's (<see cref="FileOf"/>).</summary>
    private readonly Lock _reading = new();

    /// <summary>The sets the reading after the join under way found that the join holds none of: its own; none during the join.</summary>
    private Dictionary<string, CodeFileSet>? _readingSets;

    /// <summary>What it joined, once made (<see cref="Joined"/>).</summary>
    private CodeFilesJoined? _joined;

    private CodeFileJoin(Tables tables, IReadOnlyList<(Lookup Lookup, string Key)> altered)
    {
        _tables = tables;
        Altered = altered;
    }

    /// <summary>
    /// What a lookup of the join reads (<see cref="FileOf"/>), each of a key - a text - that a change alters where what the lookup
    /// finds by it may be otherwise (<see cref="Altered"/>).
    /// </summary>
    internal enum Lookup
    {
        /// <summary>Whether a file, a copy of one or a directory stands at a place, and which files are copied there: by the place.</summary>
        At,

        /// <summary>Whether a file, a copy or a directory has a last name: by the name.</summary>
        Last,

        /// <summary>Whether a directory holds a project: by the directory.</summary>
        Project,

        /// <summary>The places a file or a copy stands that end with some names: by the place of the names in the tree of endings (<see cref="KeptPrefixes"/>).</summary>
        FileEnding,

        /// <summary>The directories that end with some names: by the place of the names in the tree of endings (<see cref="KeptPrefixes"/>).</summary>
        DirectoryEnding,

        /// <summary>The files embedded by a name: by the name.</summary>
        Embedded,

        /// <summary>
        /// The files embedded by names that begin with a text, or whether any is: by the place of the text's names in the tree
        /// of beginnings (<see cref="KeptPrefixes"/>) - its files, or its standing alone.
        /// </summary>
        EmbeddedBegins,

        /// <summary>The files embedded by names that end with a text: by the place of the text's names in the tree of endings (<see cref="KeptPrefixes"/>).</summary>
        EmbeddedEnds,

        /// <summary>The names a file is known by and what its node shows of them: by its path.</summary>
        Names,

        /// <summary>The places a file or a copy stands below a directory: by the directory, the tree's root among them.</summary>
        Below,
    }

    /// <summary>The join of no file: what a join of a whole tree is made from.</summary>
    internal static CodeFileJoin Empty { get; } = new(Tables.None, []);

    /// <summary>
    /// The keys whose lookups may find otherwise in this join than in the one it was made from (<see cref="Changed"/>): each
    /// place a file, a copy or a directory came to or went from, or whose copies changed; each directory above a place a file
    /// or a copy came to or went from; each last name and project's directory come or gone; each place of a tree of endings
    /// or beginnings made or taken out, or whose values changed (<see cref="KeptPrefixes"/>); each embedded name whose files
    /// changed; each file whose names changed.
    /// None of a join made from none.
    /// </summary>
    internal IReadOnlyList<(Lookup Lookup, string Key)> Altered { get; }

    /// <summary>The places of the tree a lookup is keyed by the places of (<see cref="KeptPrefixes"/>), each with the one above it and the name it adds; none of a lookup keyed by a text.</summary>
    internal IEnumerable<(int Place, int Above, string Name)> PlacesOf(Lookup lookup) => TreeOf(lookup)?.Places ?? [];

    /// <summary>The place the name <paramref name="name"/> adds below <paramref name="above"/> in the tree a lookup is keyed by the places of, a step; none where no name comes to it, or the lookup is keyed by a text.</summary>
    internal int? PlaceOf(Lookup lookup, int above, string name) => TreeOf(lookup)?.Below(above, name);

    /// <summary>Whether <paramref name="lookup"/> is keyed by the places of a tree, and by no text.</summary>
    internal static bool IsByPlace(Lookup lookup) => Empty.TreeOf(lookup) is not null;

    private KeptPrefixes? TreeOf(Lookup lookup) => lookup switch
    {
        Lookup.FileEnding => _tables.FileEndings,
        Lookup.DirectoryEnding => _tables.DirectoryEndings,
        Lookup.EmbeddedBegins => _tables.EmbeddedBegins,
        Lookup.EmbeddedEnds => _tables.EmbeddedEnds,
        _ => null,
    };

    /// <summary>
    /// The join of the file at <paramref name="path"/> alone, by the names this one gives it: what it alters (<see cref="Altered"/>)
    /// is every key a lookup finds the file by, or a directory above it, whatever stands beside it.
    /// </summary>
    internal CodeFileJoin Alone(string path)
    {
        var making = new Making(Tables.None);

        making.Files[path] = new CodeGraphFile(path, null, null);
        making.Paths.Add(path);
        making.Altered.Add((Lookup.At, path));
        making.Altered.Add((Lookup.Names, path));
        making.Located(path, was: false, now: true);
        making.Named(path, _tables.Names.GetValueOrDefault(path));
        return new CodeFileJoin(making.ToTables(making.Paths.ToImmutable()), making.Altered);
    }

    /// <summary>The names the file at <paramref name="path"/> is known by besides its path; none where its projects give it none.</summary>
    internal CodeFileNames? NamesOf(string path) => _tables.Names.TryGetValue(path, out var named) ? named.Said : null;

    /// <summary>
    /// How many characters the trees its endings and beginnings are kept in hold together (<see cref="KeptPrefixes.Characters"/>):
    /// each name of the places files and copies stand, of the directories and of the names files are embedded by, once at
    /// most - shared by all that end or begin alike - and never an ending written whole.
    /// </summary>
    internal long EndingsKept => _tables.FileEndings.Characters + _tables.DirectoryEndings.Characters + _tables.EmbeddedBegins.Characters + _tables.EmbeddedEnds.Characters;

    /// <summary>
    /// The files of <paramref name="set"/>, by path in ordinal order, found by lookups in the join's tables alone - each told
    /// to <paramref name="told"/> by what it read (<see cref="Lookup"/>), so what asks is made again where a change alters
    /// what it found: of a set of paths whose patterns' last names are names, the places so named; of one whose last names
    /// hold a wildcard, the places below the directory its patterns begin with; of a set of embedded names, the files
    /// embedded by that name, by a name that begins with its text, or by one that ends with its text after a boundary of
    /// its names. Each file standing at such a place or copied there is then asked of the set by its path and names
    /// (<see cref="CodeFileSets.Holding(string, CodeFileNames?)"/>), so the set's files are found among those it may hold, never among them all.
    /// </summary>
    /// <param name="set">A set of files the join made.</param>
    /// <param name="told">What each lookup reads is told to.</param>
    internal IReadOnlyList<string> FilesOf(CodeFileSet set, Action<Lookup, string> told)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(told);

        var may = new SortedSet<string>(StringComparer.Ordinal);

        void Files(Lookup lookup, KeptPrefixes table, IReadOnlyList<string> names) => may.UnionWith(table.Of(names, stands: false, key => told(lookup, key)));

        if (set.Embedded)
        {
            if (set.Pattern[0] == '*')
            {
                foreach (var boundary in Boundaries)
                {
                    Files(Lookup.EmbeddedEnds, _tables.EmbeddedEnds, NamesFromLast(boundary + set.Pattern[1..]));
                }
            }
            else if (set.Pattern[^1] == '*')
            {
                Files(Lookup.EmbeddedBegins, _tables.EmbeddedBegins, NamesFromFirst(set.Pattern[..^1]));
            }
            else
            {
                told(Lookup.Embedded, set.Pattern);
                may.UnionWith(_tables.Embedded.TryGetValue(set.Pattern, out var files) ? files : NoPaths);
            }
        }
        else
        {
            var last = set.Patterns.Select(CodeGraphIds.FileName).Distinct(StringComparer.Ordinal).ToList();
            IEnumerable<string> places;

            if (last.Exists(GlobPattern.IsPattern))
            {
                told(Lookup.Below, set.Directory);
                places = Below(_tables.Places, set.Directory);
            }
            else
            {
                places = last.SelectMany(name => _tables.FileEndings.Of([name], stands: false, key => told(Lookup.FileEnding, key)));
            }

            foreach (var place in places)
            {
                Work.Step();
                told(Lookup.At, place);

                if (_tables.Files.ContainsKey(place))
                {
                    may.Add(place);
                }

                may.UnionWith(_tables.Copies.TryGetValue(place, out var copies) ? copies : NoPaths);
            }
        }

        var alone = new CodeFileSets([set]);

        return [.. may.Where(path =>
        {
            told(Lookup.Names, path);
            return alone.Holding(path, NamesOf(path)).Count > 0;
        })];
    }

    /// <summary>
    /// What <paramref name="file"/> gives the join, against the tree as it is joined: each <c>includes</c> and
    /// <c>imports</c> of what its items take in and each read of its code (<see cref="Joined"/>), the reads that bind what they
    /// read, every set of files those edges lead to, and what its node shows of its names - each lookup it made told to
    /// <paramref name="told"/> by what it read (<see cref="Lookup"/>), so a link keeps it as the file's own and makes it again
    /// where a change alters what it read (<see cref="Altered"/>).
    /// </summary>
    internal (IReadOnlyList<CodeEdge> Edges, IReadOnlyList<CodeFileBound> Bound, IReadOnlyList<CodeFileSet> Sets, IReadOnlyList<string> Signs) FileOf(CodeGraphFile file, Action<Lookup, string> told)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(told);

        lock (_reading)
        {
            var sets = new Dictionary<string, CodeFileSet>(StringComparer.Ordinal);
            (_told, _readingSets) = (told, sets);

            try
            {
                var bound = new List<CodeFileBound>();
                List<CodeEdge> edges = [.. Includes(file), .. Reading(file, bound)];

                told(Lookup.Names, file.Path);
                IReadOnlyList<string> signs = _tables.Names.TryGetValue(file.Path, out var named) ? named.Signs : [];

                return (edges, bound, [.. sets.Values], signs);
            }
            finally
            {
                (_told, _readingSets) = (null, null);
            }
        }
    }

    /// <summary>The files' join of <paramref name="files"/>, a tree's.</summary>
    /// <param name="files">Every file of the graph, once each, whatever became of it: one with no extract is a file others read.</param>
    public static CodeFilesJoined Of(IReadOnlyList<CodeGraphFile> files) => Join(files).Joined;

    /// <summary>
    /// The join of <paramref name="files"/>, kept: what it joined (<see cref="Joined"/>), so a tree is joined once however many ask of it after.
    /// </summary>
    /// <param name="files">Every file of the graph, once each, whatever became of it.</param>
    internal static CodeFileJoin Join(IReadOnlyList<CodeGraphFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        return Empty.Changed([.. files.Select(file => (file.Path, (CodeGraphFile?)file))]);
    }

    /// <summary>
    /// The join of this one's tree with <paramref name="touched"/> made: its tables changed by those paths alone - each
    /// file come, changed or gone, the places it and the copies of it stand, the directories above them, the projects, the
    /// items that name what they take in - and the names of the files those reach made again: each touched, and each below
    /// where the globs of an item that names files begin, where a change made the item otherwise or took it out. The rest
    /// of both are shared, so a change costs what it touches and the names it changes, never a walk of the tree.
    /// </summary>
    /// <param name="touched">Each path the change touched, with the file it holds now; none where it went.</param>
    internal CodeFileJoin Changed(IEnumerable<(string Path, CodeGraphFile? Now)> touched)
    {
        ArgumentNullException.ThrowIfNull(touched);

        var making = new Making(_tables);
        var named = new HashSet<string>(StringComparer.Ordinal);
        var below = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (path, now) in touched)
        {
            Work.Step();
            var was = making.Files.GetValueOrDefault(path);

            if (was is null && now is null)
            {
                continue;
            }

            if (now is null)
            {
                making.Files.Remove(path);
                making.Paths.Remove(path);
            }
            else
            {
                making.Files[path] = now;
                making.Paths.Add(path);
            }

            if (was is null || now is null)
            {
                making.Altered.Add((Lookup.At, path));
            }

            var copied = making.Copies.TryGetValue(path, out _);
            making.Located(path, was is not null || copied, now is not null || copied);

            var directory = CodeGraphIds.DirectoryOf(path);

            // Whether the directory holds a project is altered where a project came to it or left it alone: a project file
            // changed, a project before and after, holds it as it did, so it reads again nothing of what reads that.
            var projects = (IsProject(now) ? 1 : 0) - (IsProject(was) ? 1 : 0);

            if (projects != 0 && making.Projects.Move(directory, projects))
            {
                making.Altered.Add((Lookup.Project, directory));
            }

            // The items that name the files they take in, made again where the file says them otherwise: the names of the
            // files where they begin, before and after, are made again with them.
            var before = making.NamingsOf.TryGetValue(path, out var held) ? held : [];
            ImmutableArray<Naming> after = [.. Namings(path, now)];

            if (!before.Select(naming => naming.Says).SequenceEqual(after.Select(naming => naming.Says), StringComparer.Ordinal))
            {
                foreach (var naming in before)
                {
                    making.Name(naming, add: false);
                    Reaches(naming);
                }

                foreach (var naming in after)
                {
                    making.Name(naming, add: true);
                    Reaches(naming);
                }

                if (after.IsEmpty)
                {
                    making.NamingsOf.Remove(path);
                }
                else
                {
                    making.NamingsOf.Set(path, after);
                }
            }

            named.Add(path);
        }

        var paths = making.Paths.ToImmutable();

        foreach (var directory in below)
        {
            named.UnionWith(Below(paths, directory));
        }

        foreach (var path in named)
        {
            making.Named(path, making.Files.ContainsKey(path) ? making.NamesOf(path) : null);
        }

        return new CodeFileJoin(making.ToTables(paths), making.Altered);

        void Reaches(Naming naming)
        {
            if (naming.Set is { } set)
            {
                below.Add(set.Directory);
            }
            else
            {
                named.Add(naming.Named!);
            }
        }
    }

    /// <summary>What the join joined: the edges, the sets and the names of its files - made of its tables once, as it is first asked for.</summary>
    internal CodeFilesJoined Joined
    {
        get
        {
            lock (_reading)
            {
                return _joined ??= Made();
            }
        }
    }

    /// <summary>What the join joins: what each project takes in, then what each file's code reads, of every file in their paths' order; the names each file is known by, and what its node shows.</summary>
    private CodeFilesJoined Made()
    {
        var edges = new List<CodeEdge>();
        var bound = new List<CodeFileBound>();

        foreach (var file in _tables.Files.Values)
        {
            edges.AddRange(Includes(file));
        }

        foreach (var file in _tables.Files.Values)
        {
            edges.AddRange(Reading(file, bound));
        }

        var names = _tables.Names.Pairs.ToList();

        return new CodeFilesJoined(
            edges,
            _sets,
            names.ToDictionary(pair => pair.Key, pair => pair.Value.Said, StringComparer.Ordinal))
        {
            Bound = bound,
            Signs = names.Where(pair => pair.Value.Signs.Length > 0).ToDictionary(pair => CodeGraphIds.FileId(pair.Key), IReadOnlyList<string> (pair) => [.. pair.Value.Signs], StringComparer.Ordinal),
        };
    }

    /// <summary>Whether <paramref name="file"/> is a project's - its first project node one that does not only name others, a solution.</summary>
    private static bool IsProject(CodeGraphFile? file)
        => file?.Extract?.Nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Project) is { } project && project.SubKind != CodeSubKinds.Solution;

    /// <summary>
    /// What <paramref name="file"/>'s items take in: an <c>includes</c> edge from its project - its own node where it holds
    /// none - to each file it names and each set of the globs of an item that begin in one directory, and an <c>imports</c>
    /// from the file to each where the build makes something of it.
    /// </summary>
    private IEnumerable<CodeEdge> Includes(CodeGraphFile file)
    {
        Work.Step();

        if (file.Extract is not { Items: { } items } extract)
        {
            yield break;
        }

        var directory = CodeGraphIds.DirectoryOf(file.Path);
        var from = extract.OwnerIn(file.Path);

        foreach (var item in items)
        {
            Work.Step();

            foreach (var (glob, set, _) in Globs(directory, item, Taken))
            {
                if ((set is null ? CodeGraphIds.FileId(glob) : Keep(set)) is { } id)
                {
                    yield return new CodeEdge(from, id, CodeEdgeKinds.Includes, item.Line, CodeConfidences.Exact);

                    if (item.Builds)
                    {
                        yield return new CodeEdge(CodeGraphIds.FileId(file.Path), id, CodeEdgeKinds.Imports, item.Line, CodeConfidences.Exact);
                    }
                }
            }
        }
    }

    /// <summary>
    /// What <paramref name="item"/>, of a file of <paramref name="directory"/>, takes in, each as <paramref name="taken"/>
    /// reads what it writes: each file it names, with what it leaves out; and the globs of it that begin in one directory as
    /// one set, at the first of them, of what it leaves out told by what may be in it alone.
    /// </summary>
    private static IEnumerable<(string Glob, CodeFileSet? Set, CodeFilesLeft Left)> Globs(string directory, ExtractItem item, Func<string, string, string?> taken)
    {
        var except = new CodeFilesLeft([.. (item.Except ?? []).Select(written => taken(directory, written)).OfType<string>().Distinct(StringComparer.Ordinal)]);
        List<string> globs = [.. item.Files.Select(written => taken(directory, written)).OfType<string>().Distinct(StringComparer.Ordinal).Where(glob => GlobPattern.IsPattern(glob) || !except.Holds(glob))];

        // The item's globs that begin in one directory are one set, of what the item leaves out told by what may be in it
        // alone; a file it names is a node of its own. Each is taken where the first of it is written.
        var sets = globs.Where(GlobPattern.IsPattern).GroupBy(glob => CodeFileSet.Begins(glob), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new CodeFileSet(group.First()) { Also = group.Skip(1).ToList() is { Count: > 0 } also ? also : null }, StringComparer.Ordinal);

        foreach (var glob in globs)
        {
            Work.Step();
            var whole = GlobPattern.IsPattern(glob) ? sets[CodeFileSet.Begins(glob)] : null;

            if (whole is not null && whole.Pattern != glob)
            {
                continue;
            }

            var left = whole is null ? except : except.Below(whole.Directory);
            yield return (glob, whole is null ? null : whole with { Except = left.Globs.Count > 0 ? left.Globs : null }, left);
        }
    }

    /// <summary>
    /// What <paramref name="written"/>, relative to <paramref name="directory"/>, takes in or leaves out, from the tree's
    /// root: the file it names, or the glob it is; <see langword="null"/> where it climbs out of the tree, names no file
    /// the tree holds - a directory among them, as MSBuild's items do, a reader that means everything in one writing the
    /// glob of it (<see cref="ExtractItem.Files"/>) - or is no glob a set holds.
    /// </summary>
    private string? Taken(string directory, string written)
        => Anywhere(directory, written) is { } glob && (GlobPattern.IsPattern(glob) || IsFile(glob)) && IsDirectory(CodeFileSet.Begins(glob)) ? glob : null;

    /// <summary>Whether a file of the tree stands at <paramref name="place"/>, told by the place (<see cref="Lookup.At"/>).</summary>
    private bool IsFile(string place)
    {
        Told(Lookup.At, place);
        return _tables.Files.ContainsKey(place);
    }

    /// <summary>Whether a file or a copy of one stands below <paramref name="place"/>, the tree's root among them, told by the place (<see cref="Lookup.At"/>).</summary>
    private bool IsDirectory(string place)
    {
        Told(Lookup.At, place);
        return _tables.Directories.Contains(place);
    }

    /// <summary>Tells the reading under way it read <paramref name="key"/> of <paramref name="lookup"/>, where one asks.</summary>
    private void Told(Lookup lookup, string key) => _told?.Invoke(lookup, key);

    /// <summary>
    /// What <paramref name="written"/>, relative to <paramref name="directory"/>, would take in whatever the tree holds: the
    /// path or glob from the tree's root; <see langword="null"/> where it climbs out of the tree or is no glob a set holds.
    /// What names a file of the tree takes in no other, so its names are told of the files the tree holds alone.
    /// </summary>
    private static string? Anywhere(string directory, string written)
        => CodeGraphIds.Normalize(CodeGraphIds.In(directory, written)) is { } path && GlobPattern.ProblemOfFiles(path) is null ? path : null;

    /// <summary>The items of the file at <paramref name="path"/> that name the files they take in - copy or embed them - each glob of each.</summary>
    private static IEnumerable<Naming> Namings(string path, CodeGraphFile? file)
    {
        var directory = CodeGraphIds.DirectoryOf(path);

        foreach (var (item, at) in (file?.Extract?.Items ?? []).Select((item, at) => (item, at)))
        {
            Work.Step();

            if (!item.Copies && item.Embedded is null)
            {
                continue;
            }

            var glob = 0;

            foreach (var (taken, set, left) in Globs(directory, item, Anywhere))
            {
                yield return new Naming(path, at, glob++, directory, item, set, set is null ? taken : null, left);
            }
        }
    }

    /// <summary>
    /// The names <paramref name="namings"/> - the items above it, in their order - give the file at <paramref name="path"/>:
    /// of each project's, the last that copies it says where it is seen and the last that embeds it by what name; a copy
    /// where it stands is no other name, and one where no pattern reads is said on its node.
    /// </summary>
    private static FileNamed? Named(string path, IEnumerable<Naming> namings)
    {
        var copied = new SortedSet<string>(StringComparer.Ordinal);
        var embedded = new SortedSet<string>(StringComparer.Ordinal);
        var signs = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var project in namings.GroupBy(naming => naming.Path, StringComparer.Ordinal))
        {
            string? at = null;
            string? name = null;

            foreach (var naming in project)
            {
                Work.Step();

                if (naming.Left.Holds(path) || naming.Between(path) is not { } between)
                {
                    continue;
                }

                var directory = naming.Directory;
                var item = naming.Said;
                var seen = item.Seen is { } template ? Filled(template, path, between, null)
                    : directory.Length == 0 || path.StartsWith(directory + "/", StringComparison.Ordinal) ? path[(directory.Length == 0 ? 0 : directory.Length + 1)..]
                    : between + CodeGraphIds.FileName(path);

                if (item.Copies && CodeGraphIds.Normalize(CodeGraphIds.In(directory, seen)) is { Length: > 0 } copy)
                {
                    at = copy;
                }

                if (item.Embedded is { } embedding)
                {
                    name = Filled(embedding, path, between, seen);
                }
            }

            if (at is not null && !string.Equals(at, path, StringComparison.Ordinal))
            {
                // A place no pattern reads is one no set of files can be asked of (CodeFileSets.Holding): said on the file's node.
                if (GlobPattern.Unread(at) is { } why)
                {
                    signs.Add($"a project copies it to '{at}', no path a pattern reads ({GlobPattern.Cause(why)}), so which sets of files hold it there cannot be asked");
                }

                copied.Add(at);
            }

            if (name is { Length: > 0 })
            {
                embedded.Add(name);
            }
        }

        return copied.Count + embedded.Count + signs.Count == 0 ? null : new FileNamed([.. copied], [.. embedded], [.. signs]);
    }

    /// <summary>Each path of <paramref name="paths"/>, in ordinal order, below <paramref name="directory"/>: all of them, where it is the tree's root.</summary>
    private static IEnumerable<string> Below(ImmutableSortedSet<string> paths, string directory)
    {
        var (from, to) = Range(paths, directory);

        for (var at = from; at < to; at++)
        {
            Work.Step();
            yield return paths[at];
        }
    }

    /// <summary>
    /// Where, in <paramref name="paths"/> in ordinal order, those below <paramref name="directory"/> begin, and past which
    /// they end: they stand together, as each begins with its name and a separator - and a <c>0</c> is the character after
    /// the separator.
    /// </summary>
    private static (int From, int To) Range(ImmutableSortedSet<string> paths, string directory)
        => directory.Length == 0 ? (0, paths.Count) : (Place(paths, directory + "/"), Place(paths, directory + "0"));

    /// <summary>The place in <paramref name="paths"/> of the first that is not before <paramref name="text"/>.</summary>
    private static int Place(ImmutableSortedSet<string> paths, string text) => paths.IndexOf(text) is var at && at < 0 ? ~at : at;

    /// <summary>Whether <paramref name="path"/> is below <paramref name="directory"/>, as every path is below the tree's root.</summary>
    private static bool IsBelow(string path, string directory) => directory.Length == 0 || path.StartsWith(directory + "/", StringComparison.Ordinal);

    /// <summary>
    /// The names of <paramref name="path"/> from its last: what its endings are kept and looked up by
    /// (<see cref="KeptPrefixes"/>), each ending the names from the last to one of them.
    /// </summary>
    private static string[] PathFromLast(string path)
    {
        var names = path.Split('/');
        Array.Reverse(names);
        return names;
    }

    /// <summary>
    /// The names of the name files are embedded by <paramref name="name"/> from its first, each ending with a boundary of
    /// its names (<see cref="CodeFileSets.IsBoundary"/>) but the last, which ends as the name does: what its beginnings are
    /// kept and looked up by (<see cref="KeptPrefixes"/>), each beginning that ends with a boundary the names to one of them.
    /// </summary>
    private static List<string> NamesFromFirst(string name)
    {
        var names = new List<string>();
        var from = 0;

        for (var at = 0; at < name.Length; at++)
        {
            if (CodeFileSets.IsBoundary(name[at]))
            {
                names.Add(name[from..(at + 1)]);
                from = at + 1;
            }
        }

        if (from < name.Length)
        {
            names.Add(name[from..]);
        }

        return names;
    }

    /// <summary>
    /// The names of the name files are embedded by <paramref name="name"/> from its last, each beginning with a boundary of
    /// its names but the last, which begins as the name does: what its endings are kept and looked up by
    /// (<see cref="KeptPrefixes"/>), each ending that begins with a boundary the names to one of them.
    /// </summary>
    private static List<string> NamesFromLast(string name)
    {
        var names = new List<string>();
        var to = name.Length;

        for (var at = name.Length - 1; at >= 0; at--)
        {
            if (CodeFileSets.IsBoundary(name[at]))
            {
                names.Add(name[at..to]);
                to = at;
            }
        }

        if (to > 0)
        {
            names.Add(name[..to]);
        }

        return names;
    }

    /// <summary>The names of an embedded name its beginnings are kept by: those from its first, but a last that ends with no boundary, which begins none.</summary>
    private static List<string> Beginnings(string name)
    {
        var names = NamesFromFirst(name);

        if (names.Count > 0 && !CodeFileSets.IsBoundary(names[^1][^1]))
        {
            names.RemoveAt(names.Count - 1);
        }

        return names;
    }

    /// <summary>The names of an embedded name its endings are kept by: those from its last, but a last that begins with no boundary, which ends none.</summary>
    private static List<string> Endings(string name)
    {
        var names = NamesFromLast(name);

        if (names.Count > 0 && !CodeFileSets.IsBoundary(names[^1][0]))
        {
            names.RemoveAt(names.Count - 1);
        }

        return names;
    }

    /// <summary>Puts <paramref name="value"/> in the set of <paramref name="key"/>, or takes it out: a key of an empty set is none.</summary>
    private static void Put<T>(KeptTable<string, ImmutableSortedSet<T>>.Builder table, string key, T value, bool add, ImmutableSortedSet<T> none)
    {
        Work.Step();
        var had = table.TryGetValue(key, out var held) ? held : none;
        var has = add ? had.Add(value) : had.Remove(value);

        if (has.IsEmpty)
        {
            table.Remove(key);
        }
        else
        {
            table.Set(key, has);
        }
    }

    /// <summary>
    /// What the join looks things up in: what a join of a whole tree makes from none, and what one made from another
    /// changes by the paths its change touched (<see cref="Changed"/>), sharing the rest - each table persistent
    /// (<see cref="KeptTable{TKey, TValue}"/>).
    /// </summary>
    /// <param name="Files">Each file, by its path.</param>
    /// <param name="Paths">Their paths, in ordinal order, so those below a directory are found by their places.</param>
    /// <param name="Places">Each place a file or a copy of one stands, in ordinal order, so those below a directory are found by their places.</param>
    /// <param name="Directories">Each directory a file or a copy of one stands below - the tree's root among them - with how many do.</param>
    /// <param name="Last">The last name of each place a file or a copy stands and of each directory but the root, with how many hold it.</param>
    /// <param name="Projects">Each directory that holds a project, but for one that only names others, with how many it holds.</param>
    /// <param name="NamingsOf">The items of each file that name the files they take in (<see cref="Naming"/>), by its path.</param>
    /// <param name="NamingBelow">Those of them whose globs are one set, by the directory the set begins with.</param>
    /// <param name="NamingAt">Those of them that name one file, by the file's path.</param>
    /// <param name="Names">The names each file is known by besides its path, where its projects give it some, and what its node shows of them.</param>
    /// <param name="Copies">The files copied to each place, by the place.</param>
    /// <param name="FileEndings">The places a file or a copy stands, by each ending of their names: a tree of their names from the last (<see cref="PathFromLast"/>).</param>
    /// <param name="DirectoryEndings">The directories but the root, by each ending of their names: a tree of their names from the last.</param>
    /// <param name="Embedded">The files embedded by each name, by the name.</param>
    /// <param name="EmbeddedBegins">The files embedded by names that begin with each beginning that ends with a boundary: a tree of their names from the first (<see cref="Beginnings"/>).</param>
    /// <param name="EmbeddedEnds">The files embedded by names that end with each ending that begins with a boundary: a tree of their names from the last (<see cref="Endings"/>).</param>
    private sealed record Tables(
        ImmutableSortedDictionary<string, CodeGraphFile> Files,
        ImmutableSortedSet<string> Paths,
        ImmutableSortedSet<string> Places,
        KeptCounts<string> Directories,
        KeptCounts<string> Last,
        KeptCounts<string> Projects,
        KeptTable<string, ImmutableArray<Naming>> NamingsOf,
        KeptTable<string, ImmutableSortedSet<Naming>> NamingBelow,
        KeptTable<string, ImmutableSortedSet<Naming>> NamingAt,
        KeptTable<string, FileNamed> Names,
        KeptTable<string, ImmutableSortedSet<string>> Copies,
        KeptPrefixes FileEndings,
        KeptPrefixes DirectoryEndings,
        KeptTable<string, ImmutableSortedSet<string>> Embedded,
        KeptPrefixes EmbeddedBegins,
        KeptPrefixes EmbeddedEnds)
    {
        /// <summary>The tables of no file.</summary>
        public static Tables None { get; } = new(
            ImmutableSortedDictionary.Create<string, CodeGraphFile>(StringComparer.Ordinal),
            NoPaths,
            NoPaths,
            KeptCounts<string>.Whole([], StringComparer.Ordinal),
            KeptCounts<string>.Whole([], StringComparer.Ordinal),
            KeptCounts<string>.Whole([], StringComparer.Ordinal),
            Empty<ImmutableArray<Naming>>(),
            Empty<ImmutableSortedSet<Naming>>(),
            Empty<ImmutableSortedSet<Naming>>(),
            Empty<FileNamed>(),
            Empty<ImmutableSortedSet<string>>(),
            KeptPrefixes.Empty,
            KeptPrefixes.Empty,
            Empty<ImmutableSortedSet<string>>(),
            KeptPrefixes.Empty,
            KeptPrefixes.Empty);

        private static KeptTable<string, T> Empty<T>() => KeptTable<string, T>.Whole(new Dictionary<string, T>(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>The tables being changed (<see cref="Changed"/>): each a builder of the one it is made from.</summary>
    private sealed class Making(Tables tables)
    {
        public ImmutableSortedDictionary<string, CodeGraphFile>.Builder Files { get; } = tables.Files.ToBuilder();

        public ImmutableSortedSet<string>.Builder Paths { get; } = tables.Paths.ToBuilder();

        public KeptCounts<string>.Builder Projects { get; } = tables.Projects.ToBuilder();

        public KeptTable<string, ImmutableArray<Naming>>.Builder NamingsOf { get; } = tables.NamingsOf.ToBuilder();

        public KeptTable<string, ImmutableSortedSet<string>>.Builder Copies { get; } = tables.Copies.ToBuilder();

        /// <summary>The keys the changes altered so far (<see cref="Altered"/>).</summary>
        public List<(Lookup Lookup, string Key)> Altered { get; } = [];

        private readonly ImmutableSortedSet<string>.Builder _places = tables.Places.ToBuilder();
        private readonly KeptCounts<string>.Builder _directories = tables.Directories.ToBuilder();
        private readonly KeptCounts<string>.Builder _last = tables.Last.ToBuilder();
        private readonly KeptTable<string, ImmutableSortedSet<Naming>>.Builder _namingBelow = tables.NamingBelow.ToBuilder();
        private readonly KeptTable<string, ImmutableSortedSet<Naming>>.Builder _namingAt = tables.NamingAt.ToBuilder();
        private readonly KeptTable<string, FileNamed>.Builder _names = tables.Names.ToBuilder();
        private readonly KeptPrefixes.Builder _fileEndings = tables.FileEndings.ToBuilder();
        private readonly KeptPrefixes.Builder _directoryEndings = tables.DirectoryEndings.ToBuilder();
        private readonly KeptTable<string, ImmutableSortedSet<string>>.Builder _embedded = tables.Embedded.ToBuilder();
        private readonly KeptPrefixes.Builder _embeddedBegins = tables.EmbeddedBegins.ToBuilder();
        private readonly KeptPrefixes.Builder _embeddedEnds = tables.EmbeddedEnds.ToBuilder();

        /// <summary>
        /// A file or a copy now standing at <paramref name="place"/>, where none did, or none any more: the place among the
        /// places, its last name, its endings, and each directory above it - the tree's root among them - counted once more or
        /// once less, each altering what stands below it, a directory come or gone with its own name and endings.
        /// </summary>
        public void Located(string place, bool was, bool now)
        {
            if (was == now)
            {
                return;
            }

            var by = now ? 1 : -1;
            _ = now ? _places.Add(place) : _places.Remove(place);
            Last(CodeGraphIds.FileName(place), by);
            Keep(_fileEndings, Lookup.FileEnding, PathFromLast(place), place, now);

            for (var directory = CodeGraphIds.DirectoryOf(place); ; directory = CodeGraphIds.DirectoryOf(directory))
            {
                Work.Step();
                Altered.Add((Lookup.Below, directory));

                if (_directories.Move(directory, by))
                {
                    Altered.Add((Lookup.At, directory));

                    if (directory.Length > 0)
                    {
                        Last(CodeGraphIds.FileName(directory), by);
                        Keep(_directoryEndings, Lookup.DirectoryEnding, PathFromLast(directory), directory, now);
                    }
                }

                if (directory.Length == 0)
                {
                    break;
                }
            }
        }

        /// <summary>Keeps <paramref name="naming"/> where the files it names are found by - the directory its set begins with, or the one file it names - or takes it out.</summary>
        public void Name(Naming naming, bool add)
        {
            if (naming.Set is { } set)
            {
                Put(_namingBelow, set.Directory, naming, add, NoNamings);
            }
            else
            {
                Put(_namingAt, naming.Named!, naming, add, NoNamings);
            }
        }

        /// <summary>The names the items above the file at <paramref name="path"/> give it, as the tables being changed hold them.</summary>
        public FileNamed? NamesOf(string path)
        {
            var namings = new List<Naming>();

            for (var directory = CodeGraphIds.DirectoryOf(path); ; directory = CodeGraphIds.DirectoryOf(directory))
            {
                Work.Step();

                if (_namingBelow.TryGetValue(directory, out var below))
                {
                    namings.AddRange(below);
                }

                if (directory.Length == 0)
                {
                    break;
                }
            }

            if (_namingAt.TryGetValue(path, out var at))
            {
                namings.AddRange(at);
            }

            namings.Sort(NamingOrder);
            return CodeFileJoin.Named(path, namings);
        }

        /// <summary>
        /// Gives the file at <paramref name="path"/> the names <paramref name="now"/>: where they are not the ones it had, the
        /// places it is copied to and the names it is embedded by changed by those it gains and loses.
        /// </summary>
        public void Named(string path, FileNamed? now)
        {
            var was = _names.TryGetValue(path, out var held) ? held : null;

            if (FileNamed.Same(was, now))
            {
                return;
            }

            if (now is null)
            {
                _names.Remove(path);
            }
            else
            {
                _names.Set(path, now);
            }

            Altered.Add((Lookup.Names, path));

            ImmutableArray<string> copiedWas = was?.Copied ?? [], copiedNow = now?.Copied ?? [];

            foreach (var at in copiedWas.Except(copiedNow, StringComparer.Ordinal))
            {
                Copy(at, path, add: false);
            }

            foreach (var at in copiedNow.Except(copiedWas, StringComparer.Ordinal))
            {
                Copy(at, path, add: true);
            }

            ImmutableArray<string> embeddedWas = was?.Embedded ?? [], embeddedNow = now?.Embedded ?? [];

            foreach (var name in embeddedWas.Except(embeddedNow, StringComparer.Ordinal))
            {
                Put(_embedded, name, path, add: false, NoPaths);
                Altered.Add((Lookup.Embedded, name));
            }

            foreach (var name in embeddedNow.Except(embeddedWas, StringComparer.Ordinal))
            {
                Put(_embedded, name, path, add: true, NoPaths);
                Altered.Add((Lookup.Embedded, name));
            }

            // The names it gains put in before those it loses are taken out, so a beginning or ending both share is never
            // altered: the file passes its place once more, then once less.
            foreach (var name in embeddedNow.Except(embeddedWas, StringComparer.Ordinal))
            {
                Keep(_embeddedBegins, Lookup.EmbeddedBegins, Beginnings(name), path, add: true);
                Keep(_embeddedEnds, Lookup.EmbeddedEnds, Endings(name), path, add: true);
            }

            foreach (var name in embeddedWas.Except(embeddedNow, StringComparer.Ordinal))
            {
                Keep(_embeddedBegins, Lookup.EmbeddedBegins, Beginnings(name), path, add: false);
                Keep(_embeddedEnds, Lookup.EmbeddedEnds, Endings(name), path, add: false);
            }
        }

        /// <summary>The tables as the changes left them, with <paramref name="paths"/> the paths made.</summary>
        public Tables ToTables(ImmutableSortedSet<string> paths)
            => new(
                Files.ToImmutable(),
                paths,
                _places.ToImmutable(),
                _directories.ToImmutable(),
                _last.ToImmutable(),
                Projects.ToImmutable(),
                NamingsOf.ToImmutable(),
                _namingBelow.ToImmutable(),
                _namingAt.ToImmutable(),
                _names.ToImmutable(),
                Copies.ToImmutable(),
                _fileEndings.ToImmutable(),
                _directoryEndings.ToImmutable(),
                _embedded.ToImmutable(),
                _embeddedBegins.ToImmutable(),
                _embeddedEnds.ToImmutable());

        /// <summary>
        /// Puts <paramref name="value"/> in <paramref name="tree"/> by <paramref name="names"/>, or takes it out: each key of
        /// the tree it alters altered for <paramref name="lookup"/>, what reads the tree.
        /// </summary>
        private void Keep(KeptPrefixes.Builder tree, Lookup lookup, IReadOnlyList<string> names, string value, bool add)
        {
            if (add)
            {
                tree.Put(names, value, key => Altered.Add((lookup, key)));
            }
            else
            {
                tree.Take(names, value, key => Altered.Add((lookup, key)));
            }
        }

        /// <summary>Counts the last name <paramref name="name"/> once more or once less: altered where it came or went.</summary>
        private void Last(string name, int by)
        {
            if (_last.Move(name, by))
            {
                Altered.Add((Lookup.Last, name));
            }
        }

        /// <summary>The file at <paramref name="path"/> copied to <paramref name="at"/>, or no longer: the place one stands at where it is the first, or none is left.</summary>
        private void Copy(string at, string path, bool add)
        {
            var had = Copies.TryGetValue(at, out var held) ? held : NoPaths;
            Put(Copies, at, path, add, NoPaths);
            Altered.Add((Lookup.At, at));
            var has = Copies.TryGetValue(at, out var now) ? now : NoPaths;
            var file = Files.ContainsKey(at);

            Located(at, file || !had.IsEmpty, file || !has.IsEmpty);
        }
    }

    /// <summary>
    /// A glob of an item of the file at <see cref="Path"/> that names the files it takes in - copies or embeds them - with what
    /// the item leaves out of it: the files whose names it gives are found by the directory its set begins with
    /// (<see cref="Set"/>), or the one file it names (<see cref="Named"/>).
    /// </summary>
    /// <param name="Path">The file that says the item.</param>
    /// <param name="Item">The item's place among the file's.</param>
    /// <param name="Glob">The glob's place among those the item takes in.</param>
    /// <param name="Directory">The directory of the file that says it, which what it writes is read from.</param>
    /// <param name="Said">The item.</param>
    /// <param name="Set">The set of the globs of the item that begin in one directory; none where it names one file.</param>
    /// <param name="Named">The file it names; none where it is a set.</param>
    /// <param name="Left">What the item leaves out of it.</param>
    private sealed record Naming(string Path, int Item, int Glob, string Directory, ExtractItem Said, CodeFileSet? Set, string? Named, CodeFilesLeft Left)
    {
        /// <summary>Its set's patterns, whatever it leaves out, asked once of each file below where it begins.</summary>
        private CodeFileSets? Patterns { get; } = Set is null ? null : new CodeFileSets([Set with { Except = null }]);

        /// <summary>Everything of it the names it gives are made of, as one text: two alike give each file one name.</summary>
        public string Says { get; } = string.Create(CultureInfo.InvariantCulture, $"{Item}\n{Glob}\n{Set?.Id ?? Named}\n{string.Join('\t', Left.Globs)}\n{Said.Copies}\n{Said.Embedded}\n{Said.Seen}");

        /// <summary>
        /// Where it takes the file at <paramref name="path"/> in, the directories between the one its set begins with and the
        /// file, each followed by a separator - none where it names the file alone; <see langword="null"/> where it does not
        /// take it in. Every file of a graph is one a pattern reads - the sync keeps no other, and says why (Sync.Unkept) -
        /// so none is left out here unsaid: the check keeps a set's patterns from a path they cannot be asked of.
        /// </summary>
        public string? Between(string path)
        {
            if (Patterns is null)
            {
                return string.Equals(Named, path, StringComparison.Ordinal) ? string.Empty : null;
            }

            if (!GlobPattern.Reads(path) || Patterns.Holding(path, null).Count == 0)
            {
                return null;
            }

            var first = Set!.Directory.Length == 0 ? 0 : Set.Directory.Length + 1;
            return path[first..(path.LastIndexOf('/') + 1 is var last && last > first ? last : first)];
        }
    }

    /// <summary>The names a file is known by besides its path, each list in ordinal order, and what its node shows of them.</summary>
    /// <param name="Copied">The places its projects copy it to.</param>
    /// <param name="Embedded">The names its projects embed it by.</param>
    /// <param name="Signs">What its node shows: each place it is copied to that no pattern reads.</param>
    private sealed record FileNamed(ImmutableArray<string> Copied, ImmutableArray<string> Embedded, ImmutableArray<string> Signs)
    {
        /// <summary>The names as a graph says them (<see cref="CodeFileNames"/>).</summary>
        public CodeFileNames Said => new([.. Copied], [.. Embedded]);

        /// <summary>Whether <paramref name="one"/> and <paramref name="other"/> give the same names and signs.</summary>
        public static bool Same(FileNamed? one, FileNamed? other)
            => one is null || other is null ? one is null && other is null
                : one.Copied.SequenceEqual(other.Copied, StringComparer.Ordinal) && one.Embedded.SequenceEqual(other.Embedded, StringComparer.Ordinal) && one.Signs.SequenceEqual(other.Signs, StringComparer.Ordinal);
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
                "{dotted}" when seen is not null => string.Concat(CodeGraphIds.DirectoryOf(CodeGraphIds.Slashed(seen)).Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Identifier)),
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

    /// <summary>
    /// What <paramref name="file"/>'s code reads: an edge for each place each string and each path names something the tree
    /// holds; and, into <paramref name="bound"/> where it is given, each such read that binds what it reads to a type.
    /// </summary>
    private IEnumerable<CodeEdge> Reading(CodeGraphFile file, List<CodeFileBound>? bound)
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

                if (place.Binds is { } binds && !place.Joined)
                {
                    Bound(bound, file, from, binds, named);
                    Bound(bound, file, from, binds, embedded);
                }
            }
        }

        foreach (var path in extract.Paths ?? [])
        {
            Work.Step();

            // A path that begins at a value the reader does not see names what it may in the tree only where that value is
            // the tree, which nothing says: a doubt where it is made, never a link (ExtractPath.Open).
            var meant = Meant(reader, path.Names, path.Beside, directory: true, path.Within);

            foreach (var edge in Edges(path.Node?.Whole() ?? itself, path.Open ? meant with { Confidence = CodeConfidences.Doubted } : meant, path.Line))
            {
                yield return edge;
            }

            if (path.Binds is { } binds && !path.Open)
            {
                Bound(bound, file, path.Node?.Whole() ?? itself, binds, meant);
            }
        }
    }

    /// <summary>
    /// Keeps in <paramref name="bound"/>, where it is given, the read from <paramref name="from"/> of what <paramref name="found"/>
    /// holds as binding it to the type <paramref name="binds"/> names: none of nothing, and none in doubt.
    /// </summary>
    private static void Bound(List<CodeFileBound>? bound, CodeGraphFile file, string from, ExtractBinding binds, Found found)
    {
        if (bound is not null && found.Ids.Count > 0 && found.Confidence != CodeConfidences.Doubted)
        {
            bound.Add(new CodeFileBound(file, from, binds, found.Ids, found.Confidence));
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
        var lastName = last.ToString();
        Told(Lookup.Last, lastName);

        if (!_tables.Last.Contains(lastName))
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

            Told(Lookup.At, at);

            // What is copied to one path, and the file that stands there, are one set: that path's.
            var copies = directories ? null : _tables.Copies.GetValueOrDefault(at);
            var files = (copies?.Count ?? 0) + (!directories && _tables.Files.ContainsKey(at) ? 1 : 0);

            var found = directories ? (_tables.Directories.Contains(at) ? Keep(CodeFileSet.Under(at, within!)) : null)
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
        var names = PathFromLast(named);
        var ends = named.Length > 0 && (!directories || names.Length > 1);

        bool Ended(string below)
        {
            var lookup = directories ? Lookup.DirectoryEnding : Lookup.FileEnding;
            var places = (directories ? _tables.DirectoryEndings : _tables.FileEndings).Of(names, stands: false, key => Told(lookup, key));
            var (from, to) = Range(places, below);
            var (count, first) = (to - from, to > from ? places[from] : null);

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
                if (at is not null && !(ended && IsBelow(at, reader.Project)))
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
        Told(Lookup.Embedded, value);

        if (_tables.Embedded.TryGetValue(value, out var whole))
        {
            return whole.Count == 1 ? new Found([CodeGraphIds.FileId(whole[0])], CodeConfidences.Unique) : Several(value, CodeConfidences.Candidates);
        }

        // An ending may be written with the separator it begins after: ".Templates.a.json".
        var ending = value.Length > 1 && CodeFileSets.IsBoundary(value[0]) ? value[1..] : value;

        if (Ends(ending, out var one))
        {
            return one is not null ? new Found([CodeGraphIds.FileId(one)], CodeConfidences.Unique) : Several($"*{ending}", CodeConfidences.Candidates);
        }

        return Begins(value) ? Several($"{value}*", CodeConfidences.Unique) : Found.Nothing;

        Found Several(string pattern, string confidence)
            => Keep(new CodeFileSet(pattern) { Embedded = true }) is { } set ? new Found([set], confidence) : Found.Nothing;
    }

    /// <summary>
    /// The id of <paramref name="set"/>, kept as one of the graph's - by a reading of one file (<see cref="FileOf"/>), as that reading's own, the join's left as it was; <see langword="null"/> where it is none a graph holds.
    /// </summary>
    private string? Keep(CodeFileSet set)
    {
        var id = set.Id;
        var own = _readingSets ?? _sets;

        if (own.ContainsKey(id))
        {
            return id;
        }

        if (set.Problem() is not null)
        {
            return null;
        }

        own[id] = set;
        return id;
    }

    /// <summary>Where the code of the files of <paramref name="directory"/> runs from, found once.</summary>
    private Reader ReaderOf(string directory)
    {
        // Each directory above is read for a project, whether the reader was found before or not.
        if (_told is not null)
        {
            for (var above = directory; ; above = CodeGraphIds.DirectoryOf(above))
            {
                Work.Step();
                Told(Lookup.Project, above);

                if (above.Length == 0)
                {
                    break;
                }
            }
        }

        if (_readers.TryGetValue(directory, out var reader))
        {
            return reader;
        }

        List<string> places = [directory];
        string? project = null;

        for (var above = directory; ; above = CodeGraphIds.DirectoryOf(above))
        {
            Work.Step();
            if (_tables.Projects.Contains(above))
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

    /// <summary>Whether <paramref name="value"/>, which ends with the separator it goes on after, begins a name files are embedded by: one it is not the whole of, which is looked up first.</summary>
    private bool Begins(string value)
    {
        if (value.Length == 0 || !CodeFileSets.IsBoundary(value[^1]))
        {
            return false;
        }

        return !_tables.EmbeddedBegins.Of(NamesFromFirst(value), stands: true, key => Told(Lookup.EmbeddedBegins, key)).IsEmpty;
    }

    /// <summary>
    /// Whether <paramref name="ending"/>, of two names or more, ends a name files are embedded by after a boundary of its
    /// names: one name alone - an extension, a word - ends too many to be read as the end of one. <paramref name="file"/> is
    /// the one file of all it ends, or <see langword="null"/> where they are several files'.
    /// </summary>
    private bool Ends(string ending, out string? file)
    {
        file = null;

        if (!ending.AsSpan().ContainsAny('.', '/'))
        {
            return false;
        }

        var found = false;
        var several = false;

        foreach (var boundary in Boundaries)
        {
            var files = _tables.EmbeddedEnds.Of(NamesFromLast(boundary + ending), stands: false, key => Told(Lookup.EmbeddedEnds, key));

            if (files.IsEmpty)
            {
                continue;
            }

            several |= files.Count > 1 || (found && file != files[0]);
            file = files[0];
            found = true;
        }

        if (several)
        {
            file = null;
        }

        return found;
    }

    /// <summary>What a string or a path was found to name: the ids of files and of sets of files, and how sure each is.</summary>
    private sealed record Found(IReadOnlyList<string> Ids, string Confidence)
    {
        public static Found Nothing { get; } = new([], CodeConfidences.Candidates);
    }

}

/// <summary>What the files' join made of a tree (<see cref="CodeFileJoin"/>).</summary>
/// <param name="Edges">Its edges: each place code reads something, and each item a project takes in.</param>
/// <param name="Sets">The sets of files those edges reach, by the id of each one's node.</param>
/// <param name="Names">The names each file is known by besides its path, where a project gives it some, by path.</param>
internal sealed record CodeFilesJoined(
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyDictionary<string, CodeFileSet> Sets,
    IReadOnlyDictionary<string, CodeFileNames> Names)
{
    /// <summary>The reads among <see cref="Edges"/> that bind what they read to a type (<see cref="ExtractBinding"/>), which the keys' join follows.</summary>
    public IReadOnlyList<CodeFileBound> Bound { get; init; } = [];

    /// <summary>
    /// For each file's node, what it shows the join does not see (<see cref="CodeGraphLinked.Signs"/>): a place a project
    /// copies it to that no pattern reads, whose sets of files cannot be asked. A node that shows none is not here.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Signs { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
}

/// <summary>A read that binds what it reads to a type (<see cref="ExtractBinding"/>), as the files' join found it.</summary>
/// <param name="Reader">The file whose code reads.</param>
/// <param name="From">The id of the node whose code reads, as its extract names it; the file's own where none does.</param>
/// <param name="Binds">The type it binds what it reads to.</param>
/// <param name="Read">The ids of the files, and of the sets of files, it reads.</param>
/// <param name="Confidence">How sure the join is that it reads them: never in doubt.</param>
internal sealed record CodeFileBound(CodeGraphFile Reader, string From, ExtractBinding Binds, IReadOnlyList<string> Read, string Confidence);
