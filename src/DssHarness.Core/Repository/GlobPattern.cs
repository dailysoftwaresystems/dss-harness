using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Repository;

/// <summary>
/// One path pattern as the agent clients' rules take it - a restriction's path - and as a workflow's <c>codebaseGraph.include</c> and <c>codebaseGraph.exclude</c> say which
/// paths are graphed, or one entry of a list of a tree's own paths, read from its root - a step's
/// <c>writes</c> among them (<see cref="FromRoot"/>): read once and matched against many paths.
/// </summary>
/// <remarks>
/// <para>
/// The grammar of a rule the engine hands to a client as one of its own deny rules, which is
/// gitignore's: segments joined by <c>/</c>; <c>*</c> standing for any run of characters within one
/// segment and never across a separator; <c>?</c> for one character of a segment; <c>**</c> a whole
/// segment of its own, standing for any number of segments, leading, middle or trailing. A pattern
/// that holds a separator at its start or in its middle - a <c>./</c> prefix among them - is matched
/// from the root of what it is matched against; one that holds none, or only a trailing one, matches
/// that name at any depth. A trailing separator says the pattern names a directory: it matches only
/// what is beneath a directory it matches, and never a path's last segment itself, which is all a
/// rule asked about a path can know is not a directory. Everything else - brackets among them - is an
/// ordinary character of a name.
/// </para>
/// <para>
/// Beside gitignore's grammar a pattern written for this tool - an agent's glob, a restriction, a list of a tree's paths, a
/// graph's or a web source's <c>include</c> - holds a choice <c>{a,b}</c>, whose alternatives may hold any of the grammar, and
/// a class <c>[ch]</c>, <c>[a-z]</c> or <c>[!x]</c> (<see cref="GlobPlaces"/>); a name that holds brackets or braces is
/// matched by its own letters too, and a brace or a bracket nothing closes is refused (<see cref="Problem"/>). A pattern of
/// another tool's file - MSBuild's, a tsconfig's, pnpm's, a YAML's - keeps that tool's grammar: read by
/// <see cref="OfFiles"/>, checked by <see cref="ProblemOfFiles"/>, a brace and a bracket ordinary characters in it, as they
/// are in a path read as the path it is (<see cref="PathFromRoot"/>, <see cref="Below"/>). A <c>!</c> that begins one of a
/// list's patterns is refused: beside others it would take everything but what follows, where its writer means less.
/// </para>
/// <para>
/// A check that refuses - a rule refusing a read or a write, git's own files, the tool's own policy, the protected paths -
/// matches over the key it compares names by (<see cref="Refuses"/>, <see cref="PathCase.Refusing"/>): each name of the
/// path keyed, each segment's literal text keyed a run at a time, a <c>*</c> any run of the key's characters and a
/// <c>?</c> what one character of a name may key to (<see cref="KeyedSegment"/>), so every spelling a file system takes
/// for a name the pattern matches is matched, and refusing more than the pattern's letters say is the safe side. A
/// pattern the key cannot match soundly - literal text beside a wildcard that begins or ends with what the key may join
/// to the wildcard's match - is said by <see cref="RefusingProblem"/>, and a rule holding one is refused where it is
/// read.
/// </para>
/// <para>
/// Deliberately not <see cref="PathPatterns"/>, which stays the one matcher of the path lists of
/// <c>config.json</c> (<c>sync.neverTransfer</c>, <c>sync.exclude</c>, <c>lineEndings.exclude</c>, the
/// roots an anchor cites): that grammar is poorer on purpose - an entry is rooted and <c>*</c> is
/// refused - and no list of <c>config.json</c> is read by this, and no rule nor workflow pattern by
/// that. A pattern that would mean one thing as each of the two is a pattern nobody can read. What the two share is the spelling rule
/// (<see cref="PathPatterns.Misspelling"/>) and the rule that a path climbing out of the tree names
/// nothing in it (<see cref="PlatformPaths.ClimbsOut"/>), which a pattern here and a path matched
/// against it are both held to. The one list of <c>config.json</c> this does read is a test
/// invocation's <c>keepOnFailure</c>, whose entries name files a failing run kept by pattern - a
/// whole tree of them, at any depth, which the poorer grammar cannot say.
/// </para>
/// <para>
/// A pattern is written with either separator on every system, as a configuration read anywhere is. A path matched against
/// one is a path of this system, its names separated as this system's file system separates them
/// (<see cref="PathPatterns.NormalizePath"/>): on Linux and macOS a <c>\</c> is a character of a name, so <c>a\b</c> there
/// is one name in the root, never a path beneath <c>a</c> - matched by <c>a?b</c>, and by neither <c>a/**</c> nor
/// <c>a/b</c>.
/// </para>
/// <para>
/// A trailing <c>/**</c> matches everything <em>beneath</em> what precedes it and not that path
/// itself, as gitignore reads it: a rule refuses what is written <em>in</em> a place, and a rule
/// that also matched the place would refuse a directory nobody can write.
/// </para>
/// <para>
/// A list of a tree's own paths is read the other way, from the tree's root (<see cref="FromRoot"/>): a work item's owned
/// and forbidden paths, the files an issue being fixed holds, a step's <c>writes</c> and a fold's <c>within</c> - the
/// plan's ownedPaths flow into the last two, so what the plan's check found no two items to share is what each item's
/// agent may write and its fold carry. There every entry is anchored at the root - a name with no separator is the
/// root's own, never one at any depth - and a path, an entry holding no wildcard, names that one path, holding what is
/// beneath it only where it names a directory: so the root's <c>Makefile</c> and <c>calc.c</c> never meet through a
/// <c>Makefile/calc.c</c> no tree can hold. Whether it names one is asked of one tree for a whole run, its start commit's
/// (<see cref="TreeDirectories"/>), and a refusal that reading causes says how to write what an entry once meant
/// (<see cref="WrittenFor(string, string, StringComparison)"/>).
/// </para>
/// </remarks>
public sealed class GlobPattern
{
    /// <summary>What a pattern written for this tool is read by, as help and the README say it.</summary>
    internal const string Grammar =
        "A pattern written for this tool - a restriction, a step's writes, a fold's within, a plan's ownedPaths and forbiddenPaths, codebaseGraph's include and exclude, a web source's, keepOnFailure, results, test.inputs - "
        + "takes '*' and '?' within a name, '**' for any directories (test.inputs matches the files of one directory by their names alone, in any case), a choice '{a,b}' and a class '[ch]', '[a-z]' or '[!x]', and a name that holds brackets or braces matches itself. "
        + "One whose brace or bracket nothing closes is refused where its file is read, and so is one that begins with '!', which would take everything but what follows it: a list names what it takes. "
        + "A restriction refuses its own letters beside what its choices and classes stand for, and takes no '[!x]', which could leave open another spelling of a name it means. "
        + "sync.neverTransfer, sync.exclude and lineEndings.exclude are lists of paths and no patterns: a choice is refused there as '*' is, one entry each written in its place.";

    /// <summary>Why a pattern holding a <c>..</c> segment is refused, to follow its own text.</summary>
    internal const string Climbs = "holds a '..' segment, which no path inside the tree holds, so it would name nothing; "
        + "name the path from the tree's root";

    /// <summary>Why a pattern holding <c>**</c> beside a character of a name is refused, to follow its own text.</summary>
    internal const string NamesInsideAName = "holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments";

    /// <summary>
    /// The pattern's segments, each read of one a counted step (<see cref="Work.Looked{T}"/>), by its place or in turn: so a
    /// reader that scans them again for each name it reads - here or through any member - is seen to do the work it does.
    /// </summary>
    private readonly IReadOnlyList<string> _segments;
    private readonly bool _anchored;
    private readonly bool _directoriesOnly;

    /// <summary>
    /// How many of the segments, from the first, are names written out - no wildcard (<see cref="IsPattern"/>) - where the
    /// pattern is anchored; none where it is not: read once, as the pattern is read, and never again, for the pattern does not
    /// change (<see cref="Literal"/>, <see cref="NamesAPath"/>).
    /// </summary>
    private readonly int _literal;

    /// <summary>
    /// Whether the pattern matches whole paths and nothing beneath one: a path read from the root (<see cref="FromRoot"/>)
    /// that names no directory, whose segments hold no wildcard, and a pattern of files' own paths
    /// (<see cref="OfFiles"/>), whose may. Such a pattern is anchored, and names no directory.
    /// </summary>
    private readonly bool _exact;

    /// <summary>
    /// What the reading from the root says of the tree it asked, where that tree could not be read and so made the pattern
    /// name no directory (<see cref="FromRoot"/>): said once after every sentence of <see cref="WrittenFor(IEnumerable{ValueTuple{GlobPattern, string}}, IEnumerable{string}, StringComparison)"/>
    /// that reading caused; null where the tree was read, or the question was not what may be written beneath it.
    /// </summary>
    private readonly string? _unread;

    /// <summary>
    /// The pattern's reading where it holds a choice or a class, and null where it holds neither. Then
    /// <see cref="_segments"/> are the names written out it begins with alone (<see cref="Literal"/>), and
    /// <see cref="_spelled"/> what it is written as.
    /// </summary>
    private readonly GlobPlaces? _places;

    /// <summary>A pattern that holds a choice or a class as it is written, its separators forward, one first where it is held to the root whatever it holds; null for any other.</summary>
    private readonly string? _spelled;

    /// <summary><see cref="_places"/> over the key a check that refuses compares names by, read as a refusal first asks it.</summary>
    private GlobPlaces? _keyedPlaces;

    /// <summary>
    /// Each segment read to be matched over the key a check that refuses compares names by (<see cref="Refuses"/>), null
    /// for a <c>**</c>: read as a refusal first asks one of the pattern.
    /// </summary>
    private KeyedSegment?[]? _keyed;

    private GlobPattern(string[] segments, bool anchored, bool directoriesOnly, bool exact = false, string? unread = null)
    {
        _segments = Work.Looked(segments);
        _anchored = anchored;
        _directoriesOnly = directoriesOnly;
        _literal = anchored ? _segments.TakeWhile(segment => !IsPattern(segment)).Count() : 0;
        _exact = exact;
        _unread = exact ? unread : null;
    }

    /// <summary>A pattern that holds a choice or a class, <paramref name="spelled"/> read as <paramref name="places"/>.</summary>
    private GlobPattern(string spelled, GlobPlaces places, bool anchored)
    {
        // The names it begins with before the first that holds a wildcard, a choice or a class: from the root, for a
        // separator follows each.
        var until = spelled.AsSpan().IndexOfAny("{}[*?");
        var names = spelled.AsSpan(0, until).LastIndexOf('/');

        _places = places;
        _spelled = anchored ? "/" + spelled : spelled;
        _segments = Work.Looked<string>(names < 0 ? [] : spelled[..names].Split('/'));
        _literal = _segments.Count;
        _anchored = anchored || names >= 0;
        _directoriesOnly = spelled.EndsWith('/');
    }

    /// <summary>Whether the pattern holds a choice or a class (<see cref="GlobPlaces"/>).</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(_places), nameof(_spelled))]
    private bool Chooses => _places is not null;

    /// <summary>
    /// The same text with its braces and brackets characters of a name, read once: what a refusal holds beside its choices and
    /// classes, so that it refuses no less than the text did before either was read (<see cref="Refuses"/>).
    /// </summary>
    private GlobPattern Letters => LazyInitializer.EnsureInitialized(
        ref _letters,
        () => new GlobPattern(Folded(_spelled!.Trim('/').Split('/')), _anchored || _spelled.TrimEnd('/').Contains('/', StringComparison.Ordinal), _directoriesOnly));

    private GlobPattern? _letters;

    /// <summary><see cref="_places"/> over the key a refusal compares names by.</summary>
    /// <exception cref="NotSupportedException">The key cannot match it soundly (<see cref="RefusingProblem"/>).</exception>
    private GlobPlaces KeyedPlaces => LazyInitializer.EnsureInitialized(
        ref _keyedPlaces,
        () => _places!.Keyed() is { Read: { } read } keyed ? read : throw new NotSupportedException($"the pattern '{this}' {_places.Keyed().Unsound}"));

    /// <summary>
    /// The pattern in the one spelling that reads back as the same matcher, by the reading that made it - <see cref="Parse"/>,
    /// or <see cref="FromRoot"/> asked of the same tree: its segments joined by <c>/</c>, led by one where the pattern is
    /// anchored and its one segment would not say so, and ended by one where it names a directory.
    /// </summary>
    public override string ToString()
        => _spelled ?? ((_anchored && _segments.Count == 1 ? "/" : string.Empty)
            + string.Join('/', _segments)
            + (_directoriesOnly ? "/" : string.Empty));

    /// <summary>
    /// The pattern as gitignore's grammar - which this one is - spells it written after a directory's path, so that it
    /// means there what it means matched against what is beneath that directory: anchored at the directory, as gitignore
    /// reads every pattern holding a separator before its end, so one this does not anchor is led by <c>**/</c>, which
    /// matches its names at any depth; ended by <c>/**</c> where it names a directory, which matches what is beneath one
    /// alone, never the directory itself; each <c>**</c> segment as it is, and every other segment as
    /// <paramref name="segment"/> writes it - its literal text escaped as the reader of the gitignore pattern reads it, its
    /// <c>*</c> and <c>?</c> kept. Written for a pattern <see cref="Parse"/> read: one of files' own paths
    /// (<see cref="OfFiles"/>), which matches no path beneath what it matches, means in gitignore that path's beneath as
    /// well, a broader match.
    /// </summary>
    /// <param name="segment">A segment of the pattern, other than <c>**</c>, as the gitignore pattern writes it.</param>
    /// <exception cref="InvalidOperationException">It holds a choice or a class, which gitignore spells no way that means the same: it is <see cref="Broader"/> that is written.</exception>
    internal string Beneath(Func<string, string> segment)
    {
        ArgumentNullException.ThrowIfNull(segment);

        if (Chooses)
        {
            throw new InvalidOperationException($"the pattern '{this}' holds a choice or a class, which gitignore's grammar does not read as this one");
        }

        return (_anchored ? string.Empty : "**/")
            + string.Join('/', _segments.Select(one => one == "**" ? one : segment(one)))
            + (_directoriesOnly ? "/**" : string.Empty);
    }

    /// <summary>
    /// The pattern with neither a choice nor a class, matching no less: itself where it holds neither, else each written as
    /// the wildcard that takes whatever it does (<see cref="GlobPlaces.Broader"/>). For a reader of gitignore's grammar alone,
    /// where matching more is the safe side.
    /// </summary>
    internal GlobPattern Broader() => Chooses ? ParseOfFiles(GlobPlaces.Broader(_spelled)) : this;

    /// <summary>
    /// Reads <paramref name="pattern"/> into a matcher.
    /// </summary>
    /// <param name="pattern">The pattern, as a rule gives it, or a tool's glob that holds no choice and no class.</param>
    /// <exception cref="HarnessException">
    /// The pattern is empty or the root alone, begins with <c>!</c>, holds a <c>.</c> or <c>..</c> segment or a doubled
    /// separator, holds <c>**</c> inside a segment, or a brace or a bracket nothing closes.
    /// </exception>
    public static GlobPattern Parse(string pattern)
        => Problem(pattern) is { } problem
            ? throw new HarnessException(HarnessExit.ConfigInvalid, $"the pattern '{pattern}' {problem}")
            : Read(pattern).Read!;

    /// <summary>
    /// Reads <paramref name="pattern"/> as <see cref="Parse"/> does, a <c>!</c> first in it a character as any other: what is
    /// left of an agent's glob past its own; or why it cannot be read.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="fromRoot">Whether it is matched from the root whatever it holds.</param>
    internal static (GlobPattern? Read, string? Problem) Read(string pattern, bool fromRoot = false)
    {
        if (!GlobPlaces.Holds(pattern))
        {
            return ProblemOfFiles(pattern) is { } wrong ? (null, wrong) : (ParseOfFiles(pattern), null);
        }

        // The spelling rules every pattern is held to, asked of it as written: a doubled separator, a '.' name and a '..' name
        // are its own letters wherever they stand in it.
        if (PlatformPaths.ClimbsOut(pattern))
        {
            return (null, Climbs);
        }

        if (PathPatterns.Misspelling(pattern) is { } misspelled)
        {
            return (null, misspelled);
        }

        var written = PathPatterns.Slashed(pattern);
        var spelled = PathPatterns.Normalize(pattern) + (written.EndsWith('/') ? "/" : string.Empty);
        var anchored = fromRoot || written.StartsWith('/') || written.StartsWith("./", StringComparison.Ordinal);
        var (places, problem) = GlobPlaces.Read(spelled, anchored);

        return places is null ? (null, problem) : (new GlobPattern(spelled, places, anchored), null);
    }

    /// <summary>Reads <paramref name="pattern"/>, one <see cref="ProblemOfFiles"/> finds none in, as gitignore's grammar has it, a brace and a bracket characters of a name.</summary>
    private static GlobPattern ParseOfFiles(string pattern)
    {
        // Read from the pattern as written, with either separator, before normalising takes the
        // separators that say these things away: one at its start or in its middle anchors it, and
        // one at its end says it names a directory.
        var written = PathPatterns.Slashed(pattern);

        return new GlobPattern(
            Folded(PathPatterns.Normalize(pattern).Split('/')),
            anchored: written.TrimEnd('/').Contains('/', StringComparison.Ordinal),
            directoriesOnly: written.EndsWith('/'));
    }

    /// <summary>
    /// Reads <paramref name="entry"/>, one entry of a list of a tree's own paths, from the root of that tree: a work item's
    /// owned or forbidden paths, the files an issue being fixed holds, a step's <c>writes</c>, a fold's <c>within</c> - the
    /// one reading of them all, for the plan's ownedPaths flow into the last two, and what the plan's check found no two
    /// items to share must be what each may write and fold. The entry is anchored at the root whatever it holds, so a name
    /// with no separator is the root's own, never one at any depth. A path - an entry holding no wildcard
    /// (<see cref="IsPattern"/>) - names that one path, and holds what is beneath it only where it names a directory: one
    /// <paramref name="namesDirectory"/> says the tree holds, or one written with a trailing separator, which names what is
    /// beneath it alone, as <see cref="Parse"/> reads one. A pattern keeps its meaning, anchored at the root: a directory
    /// it matches covers what is beneath it.
    /// </summary>
    /// <param name="entry">The entry, as the list writes it, with either separator.</param>
    /// <param name="namesDirectory">
    /// Whether a path relative to the tree's root, spelled with forward separators, names a directory there: of a run's
    /// lists, the answer of the one tree the run reads them against, its start commit's (<see cref="TreeDirectories"/>).
    /// </param>
    /// <param name="unread">
    /// Where that tree could not be read, and <paramref name="namesDirectory"/> answers no for every path - the reading of
    /// what may be written beneath an entry (<see cref="TreeDirectories.Writing"/>) - what is said of it after every
    /// sentence of <see cref="WrittenFor(string, string, StringComparison)"/> that reading caused
    /// (<see cref="TreeDirectories.UnreadForWriting"/>); null where it was read.
    /// </param>
    /// <exception cref="HarnessException">The entry cannot be read, as <see cref="Problem"/> says why.</exception>
    public static GlobPattern FromRoot(string entry, Func<string, bool> namesDirectory, string? unread = null)
    {
        ArgumentNullException.ThrowIfNull(namesDirectory);

        if (Problem(entry) is { } problem)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"the pattern '{entry}' {problem}");
        }

        return GlobPlaces.Holds(entry) ? Read(entry, fromRoot: true).Read! : PathFromRoot(entry, namesDirectory, unread);
    }

    /// <summary>
    /// Reads <paramref name="entry"/> as <see cref="FromRoot"/> reads an entry that holds no choice and no class, a brace and a
    /// bracket in it characters of a name: a path a run tells of, never one a person or an agent wrote a pattern in.
    /// </summary>
    /// <param name="entry">The path, from the root, with either separator.</param>
    /// <param name="namesDirectory">Whether a path names a directory of the tree, as <see cref="FromRoot"/> asks it.</param>
    /// <param name="unread">What is said where that tree could not be read, as <see cref="FromRoot"/> takes it.</param>
    /// <exception cref="HarnessException">The entry cannot be read, as <see cref="ProblemOfFiles"/> says why.</exception>
    public static GlobPattern PathFromRoot(string entry, Func<string, bool> namesDirectory, string? unread = null)
    {
        ArgumentNullException.ThrowIfNull(namesDirectory);

        if (ProblemOfFiles(entry) is { } problem)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"the pattern '{entry}' {problem}");
        }

        var segments = Folded(PathPatterns.Normalize(entry).Split('/'));
        var directoriesOnly = PathPatterns.Slashed(entry).EndsWith('/');

        return new GlobPattern(
            segments,
            anchored: true,
            directoriesOnly,
            exact: !directoriesOnly && !IsPattern(entry) && !namesDirectory(string.Join('/', segments)),
            unread);
    }

    /// <summary>
    /// Everything beneath <paramref name="directory"/>, a directory a run found: its names the characters they are, a brace, a
    /// bracket and a wildcard among them.
    /// </summary>
    /// <param name="directory">The directory, from where the paths begin, with forward separators.</param>
    internal static GlobPattern Below(string directory) => new(directory + "/**", GlobPlaces.Below(directory), anchored: true);

    /// <summary>
    /// Reads <paramref name="pattern"/> as a pattern of files' own paths - the codebase graph's sets of files, another tool's
    /// pattern, a brace and a bracket in it characters of a name: matched
    /// against the whole of a path from where the paths begin, and never by a directory above a file, so
    /// <c>data/*.json</c> matches <c>data/a.json</c>, and neither <c>data/b/a.json</c> nor anything in a directory
    /// <c>data/b.json</c>.
    /// </summary>
    /// <param name="pattern">The pattern, with either separator.</param>
    /// <exception cref="HarnessException">The pattern cannot be read, as <see cref="ProblemOfFiles"/> says why.</exception>
    public static GlobPattern OfFiles(string pattern)
        => ProblemOfFiles(pattern) is { } problem
            ? throw new HarnessException(HarnessExit.ConfigInvalid, $"the pattern '{pattern}' {problem}")
            : new GlobPattern(Folded(PathPatterns.Normalize(pattern).Split('/')), anchored: true, directoriesOnly: false, exact: true);

    /// <summary>
    /// How to write what <paramref name="written"/> - an entry this pattern was read from by <see cref="FromRoot"/> - meant
    /// before the reading from the root, where <paramref name="path"/>, which it does not match, lies where the entry would
    /// once have reached: beneath a path that names no directory - <c>'docs/generated' names a file: a directory to be made
    /// is written 'docs/generated/'</c> - or at a depth below the root an entry of one name matched at -
    /// <c>'*.md' names the root's own: '**/*.md' names any depth</c>. The one wording of the change, said by every refusal
    /// the reading from the root causes: a step's writes, a fold's within and the plan's check of a class's home and sites.
    /// Where the entry names a file because the tree it was read against could not be read, what was said of that tree
    /// follows (<see cref="FromRoot"/>'s <c>unread</c>).
    /// </summary>
    /// <param name="written">The entry as written.</param>
    /// <param name="path">A path from the root the entry does not match.</param>
    /// <param name="comparison">How names are compared: the case rule of the tree the path is in.</param>
    /// <returns>The sentence; null where the entry matches the path, or would not have reached it either way.</returns>
    public string? WrittenFor(string written, string path, StringComparison comparison = StringComparison.Ordinal)
        => Said(Saying(written, path, comparison) is { } saying ? [saying] : []);

    /// <summary>
    /// What each of <paramref name="entries"/> - each read from the root (<see cref="FromRoot"/>), with the entry it was
    /// read from - says of how to write what it once meant where a path of <paramref name="paths"/> is matched by none of
    /// them (<see cref="WrittenFor(string, string, StringComparison)"/>), each sentence once, joined by <c>; </c>, and then
    /// once each what was said of a tree that could not be read, where a sentence was caused by it; null where none says
    /// anything.
    /// </summary>
    /// <param name="entries">The entries, each read and as written.</param>
    /// <param name="paths">Paths from the root, each one the entries leave out.</param>
    /// <param name="comparison">How names are compared.</param>
    public static string? WrittenFor(IEnumerable<(GlobPattern Read, string Written)> entries, IEnumerable<string> paths, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(paths);

        var read = entries.ToList();

        return Said([.. paths.SelectMany(path => read.Select(entry => entry.Read.Saying(entry.Written, path, comparison))).OfType<(string, string?)>()]);
    }

    /// <summary>
    /// How to write <paramref name="written"/> - an entry this pattern was read from by <see cref="FromRoot"/>, a path that
    /// names no directory of the tree it was read against - where it names a directory of another tree its writer meets:
    /// <c>'src/feature' names a file of the run's start tree, which the run's lists of paths are read against, and a
    /// directory of the main tree: write it 'src/feature/'</c>, followed by what was said of the start tree where it could
    /// not be read. What the plan's check says of an entry naming a directory the run made since it began, or one the start
    /// tree could not say it holds, before a builder's every write beneath it is refused. Null where the entry names a
    /// directory as it was read, ends in a separator, or is a pattern.
    /// </summary>
    /// <param name="written">The entry as written.</param>
    public string? WrittenForDirectory(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return _exact
            ? Said([($"'{written}' names a file of the run's start tree, which the run's lists of paths are read against, and a directory of the main tree: write it '{PathPatterns.Slashed(written)}/'", _unread)])
            : null;
    }

    /// <summary>
    /// The sentence <see cref="WrittenFor(string, string, StringComparison)"/> says of <paramref name="path"/>, with what
    /// was said of the tree it was read against where the sentence was caused by that tree being unread; null where it says none.
    /// </summary>
    private (string Sentence, string? Unread)? Saying(string written, string path, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(written);

        if (!Reads(path) || Matches(path, comparison))
        {
            return null;
        }

        var segments = PathPatterns.NormalizePath(path).Split('/');
        var entry = PathPatterns.Slashed(written);

        if (_exact && segments.Length > _segments.Count && _segments.Select((name, at) => string.Equals(name, segments[at], comparison)).All(same => same))
        {
            return ($"'{written}' names a file: a directory to be made is written '{entry.TrimEnd('/')}/'", _unread);
        }

        return (Chooses || _segments.Count == 1) && !entry.TrimEnd('/').Contains('/', StringComparison.Ordinal) && Parse(written).Matches(path, comparison)
            ? ($"'{written}' names the root's own: '**/{entry}' names any depth", null)
            : null;
    }

    /// <summary>
    /// <paramref name="sayings"/> said as one: each sentence once, joined by <c>; </c>, then each thing said of a tree that
    /// could not be read once, after them; null where there is none.
    /// </summary>
    private static string? Said(IReadOnlyList<(string Sentence, string? Unread)> sayings)
        => sayings.Count == 0
            ? null
            : string.Join("; ", sayings.Select(saying => saying.Sentence).Concat(sayings.Select(saying => saying.Unread).OfType<string>()).Distinct(StringComparer.Ordinal));

    /// <summary>
    /// The names every path this pattern matches begins with, from the root, as written: its first segments that hold no
    /// wildcard (<see cref="IsPattern"/>), each a name a path must have there; none for a pattern that is not anchored,
    /// which matches at any depth. Two patterns whose names here differ at one place - compared as the two are
    /// (<see cref="Overlaps"/>) - match no path both: what an index of patterns finds the ones that may meet a pattern by,
    /// a directory at a time, before <see cref="Overlaps"/> decides. Each name given is a counted step, as every read of a
    /// segment is (<see cref="_segments"/>), so a reader that asks for them again for each one it reads is seen to do work
    /// that grows as the square of a path's depth: it is asked once of a pattern, and the list walked.
    /// </summary>
    internal IReadOnlyList<string> Literal
    {
        get
        {
            var literal = new string[_literal];

            for (var at = 0; at < _literal; at++)
            {
                literal[at] = _segments[at];
            }

            return literal;
        }
    }

    /// <summary>
    /// <paramref name="segments"/> with each run of <c>**</c> made one: two runs of any number of segments side by side
    /// are one, and a trailing run of one or more after any number is one or more still. A matcher then goes no deeper
    /// into a pattern than into the path it is matched against.
    /// </summary>
    private static string[] Folded(string[] segments)
        => [.. segments.Where((segment, at) => !(segment == "**" && at + 1 < segments.Length && segments[at + 1] == "**"))];

    /// <summary>Whether <paramref name="entry"/>, a pattern written for this tool, holds a choice or a class.</summary>
    /// <param name="entry">The entry, as written.</param>
    internal static bool IsChoice(string entry) => GlobPlaces.Holds(entry);

    /// <summary>
    /// The path every file <paramref name="entry"/> names lies at or beneath: the names it begins with before the first that holds a wildcard, a choice or a
    /// class, the entry itself where it holds none of them; empty for the root.
    /// </summary>
    /// <param name="entry">The entry, from the root, with forward separators.</param>
    internal static string Begins(string entry)
        => entry.IndexOfAny(['*', '?', '{', '[']) is var wild and >= 0 ? entry[..Math.Max(0, entry.LastIndexOf('/', wild))] : entry;

    /// <summary>
    /// Whether <paramref name="entry"/>, a pattern written for this tool, stands for more than the path it is written as: it
    /// holds a wildcard (<see cref="IsPattern"/>), a choice or a class.
    /// </summary>
    /// <param name="entry">The entry, as written.</param>
    public static bool IsGlob(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return IsPattern(entry) || GlobPlaces.Holds(entry);
    }

    /// <summary>
    /// Whether <paramref name="entry"/> holds a wildcard, the two gitignore's grammar reads - <c>*</c> and <c>?</c> - and so
    /// is a pattern to match rather than a path to take as written: the one answer, for every reader that has to tell
    /// an entry naming a file from one naming whatever matches.
    /// </summary>
    /// <param name="entry">The entry, as written.</param>
    public static bool IsPattern(string entry)
        => entry.Contains('*', StringComparison.Ordinal) || entry.Contains('?', StringComparison.Ordinal);

    /// <summary>
    /// Why <paramref name="pattern"/>, one of a list written for this tool, cannot be read, or <see langword="null"/> when it
    /// can: as <see cref="ProblemOfFiles"/> says it, or a brace or a bracket nothing closes, or a <c>!</c> first in it. An
    /// agent's glob, given alone, reads that <c>!</c> as everything but what follows; a list takes what any of its patterns
    /// does, so one such would make it take all but something - a step writing the whole tree but a directory, where its writer
    /// means the others less that one.
    /// </summary>
    /// <param name="pattern">The pattern, as written.</param>
    public static string? Problem(string? pattern)
        => BeginsWithNot(pattern) ?? Read(pattern ?? string.Empty).Problem;

    /// <summary>Why <paramref name="pattern"/>, one of a list, is refused where it begins with <c>!</c>, to follow its own text; null where it does not.</summary>
    /// <param name="pattern">The pattern, as written.</param>
    internal static string? BeginsWithNot(string? pattern) => pattern is ['!', ..]
        ? "begins with '!', which would take everything but what follows it: a list names what it takes, so write that, or '?' where the name itself begins with '!'"
        : null;

    /// <summary>
    /// Why <paramref name="pattern"/> cannot be read as gitignore's grammar has it, or <see langword="null"/> when it can.
    /// </summary>
    /// <param name="pattern">The pattern, as written.</param>
    /// <remarks>
    /// A <c>..</c> segment, which no path inside the tree holds, is refused by the rule that owns it,
    /// as the configured path lists refuse a path outside the tree; a misspelling - a <c>.</c> segment
    /// or a doubled separator, which the file system reads past - by the one spelling rule the two
    /// share. Both are asked of the pattern as written: a pattern that looks right and matches nothing
    /// is a rule that silently protects nothing.
    /// </remarks>
    public static string? ProblemOfFiles(string? pattern)
    {
        var normalized = PathPatterns.Normalize(pattern);

        if (normalized.Length == 0)
        {
            return "is empty";
        }

        if (normalized == ".")
        {
            return "is '.', the root itself, which no path in it is; write '**' for everything beneath it";
        }

        if (PlatformPaths.ClimbsOut(pattern!))
        {
            return Climbs;
        }

        if (PathPatterns.Misspelling(pattern) is { } misspelled)
        {
            return misspelled;
        }

        foreach (var segment in normalized.Split('/'))
        {
            if (segment.Contains("**", StringComparison.Ordinal) && segment != "**")
            {
                return NamesInsideAName;
            }
        }

        return null;
    }

    /// <summary>
    /// Why the key a check that refuses compares names by (<see cref="Refuses"/>) cannot match <paramref name="pattern"/>
    /// soundly, or <see langword="null"/> where it can: a segment holding literal text right beside a wildcard that begins
    /// or ends, where it meets the wildcard, with a mark of a canonical class other than 0 once decomposed (an accented
    /// letter's), an iota or half of a surrogate pair - what the key may join to the wildcard's match, so that no match of
    /// it over the key is sure (<see cref="KeyedSegment.Read"/>); or, of one that holds a choice or a class, the same of what
    /// may stand beside each, or a class of what it does not hold (<see cref="GlobPlaces.Keyed"/>).
    /// </summary>
    /// <param name="pattern">The pattern, as written: one <see cref="Problem"/> finds none in.</param>
    internal static string? RefusingProblem(string pattern)
        => Folded(PathPatterns.Normalize(pattern).Split('/'))
            .Where(segment => segment != "**")
            .Select(segment => KeyedSegment.Read(segment).Unsound)
            .FirstOrDefault(unsound => unsound is not null)
            ?? (Read(pattern).Read is { Chooses: true } read ? read._places!.Keyed().Unsound : null);

    /// <summary>
    /// Whether <paramref name="relativePath"/> is a path <see cref="Matches"/> reads: one inside the tree spelled as its
    /// owner spells one, its names separated as this system separates them (<see cref="PathPatterns.NormalizePath"/>) -
    /// neither blank nor the root alone, with no <c>.</c> or <c>..</c> name, no name of white space alone wherever it
    /// stands, and no doubled separator: so a name is read alike whichever directory the path is read from, a listing of
    /// its directory or of one above it. On Linux and macOS a <c>\</c> is a character of a name, so <c>a\..\b</c> there is
    /// one name, and read. Why one is not, where it is not: <see cref="Unread"/>.
    /// </summary>
    /// <param name="relativePath">A path relative to what a pattern is matched against.</param>
    public static bool Reads(string relativePath) => Unread(relativePath) is null;

    /// <summary>
    /// Why <paramref name="relativePath"/> is no path <see cref="Matches"/> reads (<see cref="Reads"/>), the first of the
    /// causes that hold in the order <see cref="UnreadPath"/> lists them; null where it is one. Each said by
    /// <see cref="Cause"/>, by every caller that leaves such a path out, or refuses it, where that reaches anyone: a
    /// pattern's own refusal (<see cref="Names"/>, which the policy's undecided denial names), an agent's listing and
    /// history answer (<c>AgentNamesLeftOut</c>, a note for each cause), a test invocation's results and kept evidence
    /// (<c>DeclaredFiles.Unnamed</c>), a fold's question of the paths outside its within (<c>FoldWithin.Said</c>), a web
    /// source's fill (<c>SitemapSettings.Unasked</c>), the graph's sync (<c>CodebaseGraphService.Sync.Unkept</c>) and its
    /// join (a sign on the node of a file copied to such a place, <c>CodeFileJoin</c>), and the plan's check
    /// (<c>PlanValidator</c>). One that reaches no one leaves it out unsaid and its doc says why that is safe
    /// (<c>CodeFileSets.Matches</c>, <c>DeclaredFiles.Names</c>, the witness's files read, <c>ClaudeSettings</c>' deny
    /// rules).
    /// </summary>
    /// <param name="relativePath">A path relative to what a pattern is matched against.</param>
    internal static UnreadPath? Unread(string? relativePath)
    {
        var candidate = PathPatterns.NormalizePath(relativePath);
        var names = candidate.Split('/');

        return candidate.Length == 0 || candidate == "." ? UnreadPath.Root
            : PlatformPaths.NamesClimbOut(names) ? UnreadPath.Climbing
            : names.Any(name => name.Length > 0 && string.IsNullOrWhiteSpace(name)) ? UnreadPath.WhiteSpaceName
            : PathPatterns.PathMisspelling(relativePath) is not null ? UnreadPath.Misspelt
            : null;
    }

    /// <summary>What a path <see cref="Unread"/> answers <paramref name="why"/> of holds, as a refusal or a listing says it.</summary>
    /// <param name="why">Why it is no path a pattern reads.</param>
    internal static string Cause(UnreadPath why) => why switch
    {
        UnreadPath.Root => "it is the root alone",
        UnreadPath.Climbing => "it holds a '..' segment",
        UnreadPath.WhiteSpaceName => "it holds a name of white space alone",
        UnreadPath.Misspelt => "it holds a '.' segment or a doubled separator",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Not a cause of a path no pattern reads."),
    };

    /// <summary>
    /// Whether <paramref name="relativePath"/> is matched: whole path from the root where the
    /// pattern is anchored, any one segment of it where it is not - and so everything beneath a
    /// matched name, as gitignore reads it, which matches a directory by matching what is written
    /// inside it. A pattern naming a directory matches no path's last segment itself; a path read
    /// from the root that names no directory (<see cref="FromRoot"/>) matches itself alone.
    /// </summary>
    /// <param name="relativePath">
    /// A path relative to what the pattern is matched against, its names separated as this system
    /// separates them (<see cref="Reads"/>): a leading separator, a <c>./</c> prefix and a trailing
    /// separator are read past, as they always are.
    /// </param>
    /// <param name="comparison">
    /// How a name in the pattern and a name in the path are compared: the case rule of the tree the
    /// path is in, <see cref="StringComparison.OrdinalIgnoreCase"/> where its file system folds case.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="relativePath"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="relativePath"/> is no path a pattern reads (<see cref="Unread"/>: empty or the root alone, a
    /// <c>.</c> or <c>..</c> segment, a name of white space alone - a path of white space alone among them - a doubled
    /// separator), the cause said - no path of the tree as its owner spells it, so whether it is matched is the caller's
    /// mistake to mend, never an answer to give; or <paramref name="comparison"/> is not ordinal, which no name of a path
    /// is compared by.
    /// </exception>
    public bool Matches(string relativePath, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        if (comparison is not (StringComparison.Ordinal or StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"a path's names are compared ordinally, with or without case, never by {comparison}", nameof(comparison));
        }

        return Chooses
            ? _places.Matches(Names(relativePath), comparison)
            : Covered(Names(relativePath), (at, name) => SegmentMatches(_segments[at], name, comparison));
    }

    /// <summary>
    /// Whether <paramref name="relativePath"/> is matched as a check that refuses matches it - a rule refusing a read or a
    /// write, git's own files, the tool's own policy, the protected paths: as <see cref="Matches"/> reads the path, each of
    /// its names and each segment of the pattern compared over the key a refusal compares names by
    /// (<see cref="PathCase.Refusing"/>, <see cref="KeyedSegment"/>), so no spelling a file system takes for a name the
    /// pattern matches escapes it. One that holds a choice or a class refuses what each stands for, and what the pattern's
    /// letters match with every brace and bracket a character of a name (<see cref="Letters"/>): never less than the same text
    /// refused before either was read.
    /// </summary>
    /// <param name="relativePath">A path relative to what the pattern is matched against, as <see cref="Matches"/> takes one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="relativePath"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="relativePath"/> is no path of the tree, as <see cref="Matches"/> refuses one, the cause said.</exception>
    /// <exception cref="NotSupportedException">
    /// The key cannot match the pattern soundly (<see cref="RefusingProblem"/>): no refusal holds such a pattern, for a rule
    /// holding one is refused where it is read, and a decision asked of one is no decision.
    /// </exception>
    internal bool Refuses(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        string[] names = [.. Names(relativePath).Select(name => PathCase.Refusing(name).Text)];

        return Chooses
            ? KeyedPlaces.Matches(names, StringComparison.Ordinal) || Letters.RefusesKeyed(names)
            : RefusesKeyed(names);
    }

    /// <summary>Whether the path of <paramref name="names"/>, each keyed, is matched over the key by a pattern that holds no choice and no class.</summary>
    private bool RefusesKeyed(string[] names)
    {
        var keyed = Keyed;

        return Covered(names, (at, name) => KeyMatches(keyed, at, name));
    }

    /// <summary>
    /// Whether the pattern's segment at <paramref name="place"/>, read to be matched over the key, matches
    /// <paramref name="keyedName"/>, the key of one name: a <c>**</c> - met as a segment only where it is the whole of a
    /// pattern that names a segment at any depth - matches every name, as <see cref="SegmentMatches"/> matches it.
    /// </summary>
    private static bool KeyMatches(KeyedSegment?[] keyed, int place, string keyedName)
        => keyed[place] is not { } segment || segment.Matches(keyedName);

    /// <summary>Each segment read to be matched over the key (<see cref="_keyed"/>), read once.</summary>
    /// <exception cref="NotSupportedException">The key cannot match a segment soundly (<see cref="RefusingProblem"/>).</exception>
    private KeyedSegment?[] Keyed => LazyInitializer.EnsureInitialized(ref _keyed, () => [.. _segments.Select(KeyedOf)]);

    /// <summary><paramref name="segment"/> read to be matched over the key; null for a <c>**</c>.</summary>
    /// <exception cref="NotSupportedException">The key cannot match it soundly (<see cref="RefusingProblem"/>).</exception>
    private KeyedSegment? KeyedOf(string segment)
    {
        if (segment == "**")
        {
            return null;
        }

        var (keyed, unsound) = KeyedSegment.Read(segment);

        return keyed ?? throw new NotSupportedException($"the pattern '{this}' {unsound}");
    }

    /// <summary>The names of <paramref name="relativePath"/>, read as <see cref="Matches"/> reads a path.</summary>
    /// <exception cref="ArgumentException">It is no path a pattern reads (<see cref="Unread"/>), the cause said.</exception>
    internal static string[] Names(string relativePath)
    {
        if (Unread(relativePath) is { } why)
        {
            throw new ArgumentException($"'{relativePath}' is no path a pattern reads: {Cause(why)}", nameof(relativePath));
        }

        return PathPatterns.NormalizePath(relativePath).Split('/');
    }

    /// <summary>
    /// Whether the path of <paramref name="segments"/> is matched, <paramref name="matches"/> saying whether a name of it
    /// is matched by the pattern's segment at a place: whole from the root where the pattern is anchored, any one name of
    /// it where it is not, and everything beneath a matched name. The one reading of a path both <see cref="Matches"/> and
    /// <see cref="Refuses"/> decide by.
    /// </summary>
    private bool Covered(string[] segments, Func<int, string, bool> matches)
    {
        // A pattern naming a directory matches what is beneath one, so the path's last segment is
        // never the match itself.
        var deepest = _directoriesOnly ? segments.Length - 1 : segments.Length;

        if (!_anchored)
        {
            // No separator in the pattern but a trailing one, so it names one segment, at any depth:
            // a name it matches anywhere in the path carries everything beneath it, which is how a
            // rule that names a directory refuses what is written inside it.
            return segments.Take(deepest).Any(segment => matches(0, segment));
        }

        // A directory the pattern matches is matched all the way down, so each directory above the
        // path is tried as the match itself: 'src/cache/x.tmp' is covered by '**/cache' as
        // gitignore covers it, through the 'src/cache' the pattern matches. Every depth at once, each
        // place in the pattern against each place in the path decided once, in one pass from their
        // ends: the ways a pattern of many '**' splits a path among them are past counting, the places
        // are not.
        var covers = new bool[_segments.Count + 1, deepest + 1];

        // The pattern spent, what is left of the path is covered: all of it beneath a matched name, and none of it where
        // the pattern names its one path and nothing beneath.
        for (var candidateIndex = _exact ? deepest : 1; candidateIndex <= deepest; candidateIndex++)
        {
            covers[_segments.Count, candidateIndex] = true;
        }

        for (var patternIndex = _segments.Count - 1; patternIndex >= 0; patternIndex--)
        {
            var any = _segments[patternIndex] == "**";

            for (var candidateIndex = deepest; candidateIndex >= 0; candidateIndex--)
            {
                Work.Step();
                covers[patternIndex, candidateIndex] = any

                    // A trailing '**' stands for one segment or more, never for the path itself: see the
                    // class remarks. A '**' anywhere else stands for any number of segments, none included.
                    ? patternIndex == _segments.Count - 1
                        ? candidateIndex < deepest
                        : covers[patternIndex + 1, candidateIndex] || (candidateIndex < deepest && covers[patternIndex, candidateIndex + 1])
                    : candidateIndex < deepest
                        && matches(patternIndex, segments[candidateIndex])
                        && covers[patternIndex + 1, candidateIndex + 1];
            }
        }

        return covers[0, 0];
    }

    /// <summary>
    /// How far a path read one segment at a time from its start has gone in being matched, as <see cref="Matches"/> reads
    /// the whole path: the places in the pattern its segments so far may stand at, each <c>**</c> that may take no segment
    /// passed; whether the pattern was matched by a directory above the segment read last; and whether by the path read so
    /// far itself. Two paths whose readings stand alike are matched alike by every continuation of them, so a reader that
    /// follows many spellings of one path at once - each segment of it one of several names - keeps one spelling of each
    /// way the pattern can stand, never every spelling (the agents' policy, reading a Windows short name as each name it
    /// may shorten). Read by <see cref="Begin"/>, <see cref="Next"/> and <see cref="Ends"/>, which decide what
    /// <see cref="Matches"/> decides of the same path.
    /// </summary>
    /// <param name="Places">The places in the pattern, ascending, joined by commas; empty once a directory above is matched.</param>
    /// <param name="MatchedAbove">Whether a directory above the segment read last - a path of fewer segments - is matched.</param>
    /// <param name="MatchedHere">Whether the segments read so far are matched.</param>
    internal readonly record struct Progress(string Places, bool MatchedAbove, bool MatchedHere);

    /// <summary>Where a path stands before its first segment is read (<see cref="Progress"/>).</summary>
    internal Progress Begin() => new(Chooses ? GlobPlaces.Beginning : _anchored ? Joined(Passed([0])) : string.Empty, MatchedAbove: false, MatchedHere: false);

    /// <summary>
    /// Where a path stands once <paramref name="segment"/> is read after <paramref name="progress"/>: a segment's pattern
    /// it matches passed, a <c>**</c> taking it, a trailing <c>**</c> - one segment or more - matched by it.
    /// </summary>
    /// <param name="progress">Where the path stood.</param>
    /// <param name="segment">Its next segment.</param>
    /// <param name="comparison">How names are compared, as <see cref="Matches"/> compares them.</param>
    internal Progress Next(Progress progress, string segment, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(segment);

        if (Chooses)
        {
            return progress.MatchedAbove || progress.MatchedHere ? MatchedBelow : Stood(_places.Step(progress.Places, segment, comparison));
        }

        return Stepped(progress, place => SegmentMatches(_segments[place], segment, comparison));
    }

    /// <summary>
    /// Where a path stands once <paramref name="segment"/> is read after <paramref name="progress"/>, as a check that refuses
    /// reads it: <see cref="Next"/>'s step with the segment's key matched over the key (<see cref="Refuses"/>), so the path
    /// read a segment at a time is decided as <see cref="Refuses"/> decides it whole.
    /// </summary>
    /// <param name="progress">Where the path stood.</param>
    /// <param name="segment">Its next segment.</param>
    /// <exception cref="NotSupportedException">The key cannot match the pattern soundly (<see cref="RefusingProblem"/>).</exception>
    internal Progress NextRefused(Progress progress, string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);

        var name = PathCase.Refusing(segment).Text;

        return Chooses ? ChoosesRefused(progress, name) : NextKeyed(progress, name);
    }

    /// <summary>Where a path stands to a pattern that holds no choice and no class once a name, keyed as <paramref name="name"/>, is read after <paramref name="progress"/>.</summary>
    private Progress NextKeyed(Progress progress, string name)
    {
        var keyed = Keyed;

        return Stepped(progress, place => KeyMatches(keyed, place, name));
    }

    /// <summary>
    /// <see cref="NextRefused"/> of a pattern that holds a choice or a class: where the path stands to what they stand for, and
    /// to the pattern's own letters (<see cref="Letters"/>), the two spelled side by side.
    /// </summary>
    private Progress ChoosesRefused(Progress progress, string name)
    {
        if (progress.MatchedAbove || progress.MatchedHere)
        {
            return MatchedBelow;
        }

        // The letters' own standing: a pattern that names a directory is matched by what is beneath it alone, so that a name of
        // it is matched is kept with the places.
        var (places, letters) = progress.Places.Split('|') is [var stood, var spelled, var here]
            ? (stood, new Progress(spelled, MatchedAbove: false, MatchedHere: here == "1"))
            : (progress.Places, Letters.Begin());
        var chosen = Stood(KeyedPlaces.Step(places, name, StringComparison.Ordinal));
        var read = Letters.NextKeyed(letters, name);

        return chosen.MatchedAbove || read.MatchedAbove
            ? MatchedBelow
            : new Progress($"{chosen.Places}|{read.Places}|{(read.MatchedHere ? 1 : 0)}", MatchedAbove: false, MatchedHere: chosen.MatchedHere || Letters.Ends(read));
    }

    /// <summary>Where a path stands beneath a directory the pattern matched.</summary>
    private static Progress MatchedBelow => new(string.Empty, MatchedAbove: true, MatchedHere: false);

    /// <summary>Where a path stands to a pattern that holds a choice or a class, as its places say it.</summary>
    private static Progress Stood((string Places, bool Above, bool Here) stands) => new(stands.Places, stands.Above, stands.Here);

    /// <summary>
    /// Where a path stands once a segment is read after <paramref name="progress"/>, <paramref name="matches"/> saying
    /// whether the pattern's segment at a place matches it: the one step <see cref="Next"/> and <see cref="NextRefused"/>
    /// take.
    /// </summary>
    private Progress Stepped(Progress progress, Func<int, bool> matches)
    {
        var above = progress.MatchedAbove || progress.MatchedHere;

        if (above && _exact)
        {
            // A path that names nothing beneath it is past once a segment follows it: nothing deeper is matched.
            return new Progress(string.Empty, MatchedAbove: false, MatchedHere: false);
        }

        if (above)
        {
            // A matched directory is matched all the way down: nothing below it changes that.
            return new Progress(string.Empty, MatchedAbove: true, MatchedHere: false);
        }

        if (!_anchored)
        {
            return new Progress(string.Empty, MatchedAbove: false, MatchedHere: matches(0));
        }

        var reached = new HashSet<int>();
        var matched = false;

        foreach (var place in progress.Places.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse))
        {
            if (place >= _segments.Count)
            {
                continue;
            }

            if (_segments[place] == "**")
            {
                // A trailing '**' is matched by one segment or more; any other takes this one and stays.
                matched |= place == _segments.Count - 1;
                reached.Add(place);
            }
            else if (matches(place))
            {
                matched |= place + 1 == _segments.Count;
                reached.Add(place + 1);
            }
        }

        return new Progress(Joined(Passed(reached)), MatchedAbove: false, MatchedHere: matched);
    }

    /// <summary>
    /// Whether the path read to <paramref name="progress"/> is matched, as <see cref="Matches"/> decides it: a directory
    /// above it matched, or - where the pattern does not name a directory, which matches only what lies beneath one - the
    /// path itself. A pattern that names its one path and nothing beneath it is never matched above.
    /// </summary>
    internal bool Ends(Progress progress) => progress.MatchedAbove || ((Chooses || !_directoriesOnly) && progress.MatchedHere);

    /// <summary>The places <paramref name="places"/> stand for once each <c>**</c> but a trailing one is passed, taking no segment.</summary>
    private SortedSet<int> Passed(IEnumerable<int> places)
    {
        var passed = new SortedSet<int>(places);
        var waiting = new Stack<int>(passed);

        while (waiting.TryPop(out var place))
        {
            if (place < _segments.Count - 1 && _segments[place] == "**" && passed.Add(place + 1))
            {
                waiting.Push(place + 1);
            }
        }

        return passed;
    }

    /// <summary>The places, ascending, joined by commas: a progress's own spelling of them.</summary>
    private static string Joined(SortedSet<int> places) => string.Join(',', places);

    /// <summary>
    /// Whether some path is matched by this pattern and by <paramref name="other"/> both - one that exists or one that
    /// does not yet - so two patterns that would each let a different owner write a file are told apart from two that
    /// never meet. A path read from the root that names no directory (<see cref="FromRoot"/>) holds nothing beneath it,
    /// for no path is beneath a file - unless the other names only paths beneath it, by its own names, which are real only
    /// where it is a directory: <c>src/new</c> and <c>src/new/a.cs</c> name one place, and meet.
    /// </summary>
    /// <param name="other">The other pattern.</param>
    /// <param name="comparison">How names are compared: the case rule of the tree the paths would be in.</param>
    /// <exception cref="ArgumentException"><paramref name="comparison"/> is not ordinal.</exception>
    /// <remarks>
    /// Each place of the two spellings weighed against each other is one counted step: work that grows as the product of their
    /// lengths, walked on a stack of its own (<see cref="SpellingsMeet"/>), so two patterns however deep never spend the
    /// thread's.
    /// </remarks>
    public bool Overlaps(GlobPattern other, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (comparison is not (StringComparison.Ordinal or StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"a path's names are compared ordinally, with or without case, never by {comparison}", nameof(comparison));
        }

        if (Chooses || other.Chooses)
        {
            return PlacesOf(this).Meets(PlacesOf(other), comparison, !_exact, !other._exact);
        }

        var mine = Spelled(!_exact || other.LiesBeneath(this, comparison));
        var theirs = other.Spelled(!other._exact || LiesBeneath(other, comparison));

        // A run of any segments on either side takes nothing or takes one of the other's, and two names meet where one name
        // both would take.
        return SpellingsMeet(
            mine.Count,
            theirs.Count,
            at => mine[at] is null,
            against => theirs[against] is null,
            (at, against) => NamesMeet(mine[at]!, theirs[against]!, comparison),
            counted: true);
    }

    /// <summary><paramref name="pattern"/> read into places, a brace and a bracket characters of a name in one that holds no choice and no class: for one that does to be weighed against it.</summary>
    private static GlobPlaces PlacesOf(GlobPattern pattern)
        => pattern._places ?? GlobPlaces.Read(pattern.ToString().TrimStart('/'), pattern._anchored, groups: false).Read!;

    /// <summary>
    /// Whether the pattern names a path written out: anchored, and every segment a name but a last <c>**</c>. Two such, the
    /// names of one the first of the other's, always meet (<see cref="Overlaps"/>): the shorter holds what is beneath it -
    /// where it names a directory, as a directory's separator or a last <c>**</c> says, and where it names a file, for the
    /// longer then lies beneath it by its names - and two of the same names match one path. So what such a pattern meets is
    /// told by its names alone (<see cref="GlobMeetings"/>), never by matching its spelling against another's. Told by the count
    /// of its names written out, read as the pattern was read, and at most its last segment: no other is looked at again.
    /// </summary>
    internal bool NamesAPath
        => !Chooses && _anchored && (_literal == _segments.Count || (_literal == _segments.Count - 1 && _segments[^1] == "**"));

    /// <summary>
    /// Names compared as <see cref="Overlaps"/> compares two written out - of one length, each character alike by
    /// <paramref name="comparison"/> - and hashed so that names alike share a hash: the key a tree of names is keyed by.
    /// </summary>
    /// <param name="comparison">How names are compared: the case rule of the tree the paths would be in.</param>
    internal static IEqualityComparer<string> NamesAlike(StringComparison comparison)
        => EqualityComparer<string>.Create(
            (left, right) => left!.Length == right!.Length && left.Select((character, at) => Same(character, right[at], comparison)).All(same => same),
            name =>
            {
                var hash = new HashCode();

                foreach (var character in name)
                {
                    hash.Add(string.GetHashCode(new ReadOnlySpan<char>(in character), comparison));
                }

                return hash.ToHashCode();
            });

    /// <summary>
    /// Whether every path this pattern matches lies beneath the one path <paramref name="path"/> names, by names of its
    /// own: anchored, and its first segments the path's own names, each written out - no wildcard among them - and
    /// followed by more of it, or by the separator that says it names a directory.
    /// </summary>
    /// <param name="path">A pattern that names one path and nothing beneath it.</param>
    /// <param name="comparison">How names are compared.</param>
    private bool LiesBeneath(GlobPattern path, StringComparison comparison)
        => _anchored
            && (_segments.Count > path._segments.Count || (_segments.Count == path._segments.Count && _directoriesOnly))
            && path._segments.Select((name, at) => !IsPattern(_segments[at]) && string.Equals(name, _segments[at], comparison)).All(same => same);

    /// <summary>
    /// The paths this pattern matches, spelled whole from the root: each name a segment's pattern, and null for a run of
    /// any number of segments. A pattern that is not anchored is preceded by such a run; what a matched directory holds
    /// follows, one segment or more where the pattern names a directory or ends in <c>**</c>, any number otherwise - and
    /// none where <paramref name="holdsBeneath"/> says the pattern holds nothing beneath its one path.
    /// </summary>
    /// <param name="holdsBeneath">Whether what is beneath a matched path is matched too: false only for a pattern that names its one path.</param>
    private List<string?> Spelled(bool holdsBeneath)
    {
        var spelled = new List<string?>();

        if (!_anchored)
        {
            spelled.Add(null);
        }

        for (var at = 0; at < _segments.Count; at++)
        {
            // A trailing '**' stands for one segment or more, as Covers reads it; anywhere else, for any number.
            if (_segments[at] == "**" && at < _segments.Count - 1)
            {
                spelled.Add(null);
            }
            else if (_segments[at] == "**")
            {
                spelled.Add("*");
                spelled.Add(null);
            }
            else
            {
                spelled.Add(_segments[at]);
            }
        }

        if (_directoriesOnly)
        {
            spelled.Add("*");
        }

        if (holdsBeneath)
        {
            spelled.Add(null);
        }

        return spelled;
    }

    /// <summary>Whether one name is matched by two segments' patterns both, under <c>*</c> and <c>?</c>.</summary>
    private static bool NamesMeet(string left, string right, StringComparison comparison)
        => SpellingsMeet(
            left.Length,
            right.Length,
            at => left[at] == '*',
            against => right[against] == '*',
            (at, against) => left[at] == '?' || right[against] == '?' || Same(left[at], right[against], comparison),
            counted: false);

    /// <summary>
    /// Whether two spellings can be spelled alike to their ends: each place a run of any number of the other's places, which
    /// takes none of them or takes one and stays, or one that meets one of the other's (<paramref name="alike"/>) and passes
    /// it - the one walk of two patterns' segments (<see cref="Overlaps"/>) and of two names' characters
    /// (<see cref="NamesMeet"/>). Each pair of places is decided once, in the order, and with the stops, a call for each pair
    /// would take, on a stack of its own: two spellings however long never spend the thread's.
    /// </summary>
    /// <param name="left">How many places the first spelling has.</param>
    /// <param name="right">How many places the second has.</param>
    /// <param name="leftRun">Whether the first's place at an index is a run.</param>
    /// <param name="rightRun">Whether the second's place at an index is a run.</param>
    /// <param name="alike">Whether two places, neither a run, meet: asked only of two such.</param>
    /// <param name="counted">Whether each pair of places decided is a counted step (<see cref="Work"/>).</param>
    private static bool SpellingsMeet(int left, int right, Func<int, bool> leftRun, Func<int, bool> rightRun, Func<int, int, bool> alike, bool counted)
    {
        var seen = new bool?[left + 1, right + 1];
        var frames = new Stack<SpellingsFrame>();
        var returned = Open(0, 0);

        while (frames.TryPeek(out var frame))
        {
            if (returned is true)
            {
                Close(true);
                continue;
            }

            if (returned is false)
            {
                frame.Tried++;
            }

            if (frame.Tried == frame.Next.Count)
            {
                Close(false);
                continue;
            }

            returned = Open(frame.Next[frame.Tried].At, frame.Next[frame.Tried].Against);
        }

        return returned ?? throw new InvalidOperationException("the walk of two spellings ended with no pair decided");

        // The answer of a pair already decided, or of one decided as it is opened; null where its frame was pushed, its
        // answer the first of the pairs after it to meet. A run on the left is tried first, then one on the right, then the
        // two places passed together, as the call for each pair tried them.
        bool? Open(int at, int against)
        {
            if (seen[at, against] is { } known)
            {
                return known;
            }

            if (counted)
            {
                Work.Step();
            }

            if (at == left && against == right)
            {
                seen[at, against] = true;
                return true;
            }

            var next = new List<(int At, int Against)>();

            if (at < left && leftRun(at))
            {
                next.Add((at + 1, against));

                if (against < right)
                {
                    next.Add((at, against + 1));
                }
            }

            if (against < right && rightRun(against))
            {
                next.Add((at, against + 1));

                if (at < left)
                {
                    next.Add((at + 1, against));
                }
            }

            if (at < left && against < right && !leftRun(at) && !rightRun(against) && alike(at, against))
            {
                next.Add((at + 1, against + 1));
            }

            if (next.Count == 0)
            {
                seen[at, against] = false;
                return false;
            }

            frames.Push(new SpellingsFrame(at, against, next));
            return null;
        }

        // The pair on top decided: its answer kept, and given to the pair that opened it.
        void Close(bool meets)
        {
            var closed = frames.Pop();
            seen[closed.At, closed.Against] = meets;
            returned = meets;
        }
    }

    /// <summary>A pair of places of two spellings being decided (<see cref="SpellingsMeet"/>): the pairs after it, in the order tried, and how many of them did not meet.</summary>
    /// <param name="at">The first spelling's place.</param>
    /// <param name="against">The second's.</param>
    /// <param name="next">The pairs after it, in the order tried.</param>
    private sealed class SpellingsFrame(int at, int against, List<(int At, int Against)> next)
    {
        /// <summary>The first spelling's place.</summary>
        public int At { get; } = at;

        /// <summary>The second's.</summary>
        public int Against { get; } = against;

        /// <summary>The pairs after it, in the order tried.</summary>
        public List<(int At, int Against)> Next { get; } = next;

        /// <summary>How many of <see cref="Next"/> were tried and did not meet.</summary>
        public int Tried { get; set; }
    }

    /// <summary>Whether one segment matches another under <c>*</c> and <c>?</c>, and nothing else.</summary>
    private static bool SegmentMatches(string pattern, string candidate, StringComparison comparison)
    {
        var patternAt = 0;
        var candidateAt = 0;
        var star = -1;
        var starAt = 0;

        while (candidateAt < candidate.Length)
        {
            // A '*' of the pattern is one before it is a character: a name may hold a '*' of its own, which it meets as any
            // other character, never as the place a run begins.
            if (patternAt < pattern.Length && pattern[patternAt] == '*')
            {
                star = patternAt++;
                starAt = candidateAt;
            }
            else if (patternAt < pattern.Length && (pattern[patternAt] == '?' || Same(pattern[patternAt], candidate[candidateAt], comparison)))
            {
                patternAt++;
                candidateAt++;
            }
            else if (star >= 0)
            {
                patternAt = star + 1;
                candidateAt = ++starAt;
            }
            else
            {
                return false;
            }
        }

        while (patternAt < pattern.Length && pattern[patternAt] == '*')
        {
            patternAt++;
        }

        return patternAt == pattern.Length;
    }

    /// <summary>
    /// Whether two characters of a name are the same under <paramref name="comparison"/>, compared as
    /// two names of one character each are, so a pattern folds case exactly as a comparison of whole
    /// names does.
    /// </summary>
    internal static bool Same(char pattern, char candidate, StringComparison comparison)
        => new ReadOnlySpan<char>(in pattern).Equals(new ReadOnlySpan<char>(in candidate), comparison);
}

/// <summary>A path left out because no pattern reads it (<see cref="GlobPattern.Unread"/>), with why.</summary>
/// <param name="Path">The path, as its listing names it.</param>
/// <param name="Cause">Why no pattern reads it, as <see cref="GlobPattern.Cause"/> says it.</param>
public sealed record UnreadName(string Path, string Cause);

/// <summary>
/// Why a path is no path a pattern reads (<see cref="GlobPattern.Unread"/>): no path of the tree spelled as its owner spells
/// one, so a pattern matched against it would answer of another path, or of none. In the order they are asked; each said
/// by <see cref="GlobPattern.Cause"/>.
/// </summary>
internal enum UnreadPath
{
    /// <summary>Empty, or the root alone.</summary>
    Root,

    /// <summary>A <c>..</c> segment.</summary>
    Climbing,

    /// <summary>
    /// A name of white space alone, wherever it stands: a path of white space alone is one such name, and a name is read
    /// alike from whichever directory its path is read.
    /// </summary>
    WhiteSpaceName,

    /// <summary>
    /// A <c>.</c> segment or a doubled separator, which the file system reads past and a comparison of paths never does
    /// (<see cref="PathPatterns.PathMisspelling"/>).
    /// </summary>
    Misspelt,
}
