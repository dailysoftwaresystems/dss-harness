using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The settings each file of a tree is read with (<see cref="FileSettings"/>), of each kind its implementation takes
/// (<see cref="ICodeGraphExtractor.Takes"/>). A tool takes the first configuration of its own it finds from where a run starts,
/// and nothing says where a run starts: so a file is read with every configuration a run may take for it, whole - of each
/// directory above it, its own first, that holds a file giving the kind (<see cref="FileExtract.Gives"/>), the one of the
/// lowest rank there, the first by its path between two of one rank - and with none, the tool's defaults, where no
/// configuration stands at the tree's root, so a run started there finds none. What the file holds is what one of those runs
/// would take, which never leaves out what any of them takes. Besides, every configuration of the kind any run of the tree may
/// take (<see cref="FileSettings.Anywhere"/>), each once however many directories hold one alike, for what one file declares
/// another file's may be built on and be run by that one's runs. Made once of a tree's extracts, a step a file, and changed by
/// the files a change changed alone (<see cref="With"/>) - kept whole where none of them gives settings, else made again from
/// those that give them; what a
/// directory's files are read with made once, of its parent's and its own configuration's, at a step - its parent's shared, never
/// copied - and asked of a file at a step. A file that may give a kind whose settings are untold (<see cref="Untold"/>) is no
/// configuration of the tree: what it governs - each file of a kind it may give at its directory or below - is read with
/// settings that are not known (<see cref="UntoldFor"/>), and no other file is.
/// </summary>
public sealed class CodeGraphSettings
{
    /// <summary>The runs of a root that holds no configuration of a kind: one that finds none, the tool's defaults.</summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> FindsNone = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The runs of a file no configuration above gives the kind: one that finds none.</summary>
    private static readonly IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>> OnlyNone = [FindsNone];

    /// <summary>The unions of a root that holds no configuration.</summary>
    private static readonly IReadOnlyDictionary<string, Union> NoUnions = new Dictionary<string, Union>(StringComparer.Ordinal);

    /// <summary>Each file of the tree that gives settings, with what it gives, by its path: what a change of the tree's files changes (<see cref="With"/>).</summary>
    private readonly ImmutableSortedDictionary<string, ExtractSettings> _givers;

    /// <summary>Each file of <see cref="Untold"/>, by its path.</summary>
    private readonly ImmutableSortedDictionary<string, UntoldSettings> _untold;

    /// <summary>By each directory that holds a file giving settings, the settings of each kind it holds taken there, with that file's path.</summary>
    private readonly Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> _byFolder;

    /// <summary>By each kind a configuration of the tree gives, every configuration of it any run of the tree may take (<see cref="Tree"/>).</summary>
    private readonly Dictionary<string, Tree> _tree;

    /// <summary>By each directory asked of, or above one, what its files are read with of each kind some configuration at it or above it gives.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, Union>> _unions = new(StringComparer.Ordinal);

    /// <summary>By each directory asked of and the kinds asked, what a file there is read with.</summary>
    private readonly ConcurrentDictionary<(string Folder, string Kinds), GivenSettings> _given = new();

    /// <summary>By each directory that holds a file of <see cref="Untold"/>, those it holds, by their paths.</summary>
    private readonly Dictionary<string, List<UntoldSettings>> _untoldIn;

    /// <summary>By each directory asked of, or above one, and the kinds asked, the file of <see cref="Untold"/> that governs a file there (<see cref="UntoldFor"/>), or null.</summary>
    private readonly ConcurrentDictionary<(string Folder, string Kinds), UntoldSettings?> _governing = new();

    /// <summary>The settings <paramref name="givers"/> give, with <paramref name="untold"/>: a step each giver and each untold file.</summary>
    private CodeGraphSettings(ImmutableSortedDictionary<string, ExtractSettings> givers, ImmutableSortedDictionary<string, UntoldSettings> untold)
    {
        (_givers, _untold, _byFolder) = (givers, untold, ByFolder(givers));
        (_tree, Untold) = (Tree.Of(_byFolder), [.. untold.Values]);
        _untoldIn = UntoldIn(Untold);
    }

    /// <summary>Where no file gives any: every file is read with none.</summary>
    public static CodeGraphSettings None { get; } = new(ImmutableSortedDictionary.Create<string, ExtractSettings>(StringComparer.Ordinal), ImmutableSortedDictionary.Create<string, UntoldSettings>(StringComparer.Ordinal));

    /// <summary>Whether a file of the tree gives settings.</summary>
    public bool Any => _byFolder.Count > 0;

    /// <summary>
    /// The files of the tree that may give settings - an implementation the graph uses that gives a kind claims them
    /// (<see cref="ICodeGraphExtractor.Gives"/>) - and whose settings are untold: one the graph could not give to an
    /// implementation (<see cref="CodeFileStates.Untold"/>: its read failed, its claimants each say it is theirs), in a sync
    /// and in a read of its records alike, and of a read of the records one held as read whose extract is not there or does
    /// not read, taken out (<see cref="CodebaseGraphService"/>'s <c>SettingsOf</c>). What each gives is untold, so a file it
    /// governs is read with settings that are not known, never with those the rest give as if it gave none
    /// (<see cref="UntoldFor"/>). None where every one reads; by their paths otherwise.
    /// </summary>
    public IReadOnlyList<UntoldSettings> Untold { get; }

    /// <summary>
    /// The file of <see cref="Untold"/> that governs the file at <paramref name="path"/>, whose implementation takes
    /// <paramref name="kinds"/> - one that may give a kind of those, at the file's directory or above it, the nearest, the first
    /// of one directory by its path - or null where none does: the one rule of which file a configuration that is untold
    /// leaves untold. A run of a file below it may take it, so what the file is read with is not known; a file elsewhere takes it
    /// in no run, and is read with the configurations that are told. What a configuration gives the files it stands above none of
    /// (<see cref="FileSettings.Anywhere"/>) names the members a class built on theirs inherits, run by a run of the file that
    /// class stands in - one the configuration stands above, governed by it, so untold with it: leaving it out of the rest leaves
    /// out nothing the graph holds. Made once a directory and the kinds asked, of its parent's and its own, and asked of a file
    /// at a step.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="kinds">The kinds its implementation takes.</param>
    public UntoldSettings? UntoldFor(string path, IReadOnlyList<string> kinds)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kinds);

        Work.Step();

        if (kinds.Count == 0 || _untoldIn.Count == 0)
        {
            return null;
        }

        var key = KindsKey(kinds);
        var unmade = new List<string>();
        UntoldSettings? above = null;

        // Each directory looked up from the file's until one already made, or the root; each made once on the way back down.
        for (var at = CodeGraphIds.DirectoryOf(path); ; at = CodeGraphIds.DirectoryOf(at))
        {
            Work.Step();

            if (_governing.TryGetValue((at, key), out above))
            {
                break;
            }

            unmade.Add(at);

            if (at.Length == 0)
            {
                break;
            }
        }

        for (var index = unmade.Count - 1; index >= 0; index--)
        {
            var folder = unmade[index];
            var own = _untoldIn.TryGetValue(folder, out var here) ? here.FirstOrDefault(untold => untold.Kinds.Any(kind => kinds.Contains(kind, StringComparer.Ordinal))) : null;
            above = _governing.GetOrAdd((folder, key), own ?? above);
        }

        return above;
    }

    /// <summary>Each of <paramref name="untold"/> by the directory that holds it, in its order: a step each.</summary>
    private static Dictionary<string, List<UntoldSettings>> UntoldIn(IReadOnlyList<UntoldSettings> untold)
    {
        var byFolder = new Dictionary<string, List<UntoldSettings>>(StringComparer.Ordinal);

        foreach (var one in untold)
        {
            Work.Step();
            var folder = CodeGraphIds.DirectoryOf(one.Path);

            if (!byFolder.TryGetValue(folder, out var here))
            {
                byFolder[folder] = here = [];
            }

            here.Add(one);
        }

        return byFolder;
    }

    /// <summary>The key of <paramref name="kinds"/> what a directory's files are read with is made once for.</summary>
    private static string KindsKey(IReadOnlyList<string> kinds) => kinds.Count == 1 ? kinds[0] : string.Join('\n', kinds);

    /// <summary>The settings <paramref name="files"/> give, each file with its extract where it has one, with <paramref name="untold"/> (<see cref="Untold"/>).</summary>
    /// <param name="files">A tree's files, by their paths relative to the tree with forward separators.</param>
    /// <param name="untold">The files that may give settings whose extract none reads, each once; held by their paths.</param>
    public static CodeGraphSettings Of(IEnumerable<(string Path, FileExtract? Extract)> files, IReadOnlyList<UntoldSettings> untold)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(untold);

        var givers = ImmutableSortedDictionary.CreateBuilder<string, ExtractSettings>(StringComparer.Ordinal);

        foreach (var (path, extract) in files)
        {
            Work.Step();

            if (extract?.Gives is { } gives)
            {
                givers[path] = gives;
            }
        }

        var untoldByPath = ImmutableSortedDictionary.CreateBuilder<string, UntoldSettings>(StringComparer.Ordinal);

        foreach (var one in untold)
        {
            Work.Step();
            untoldByPath[one.Path] = one;
        }

        return givers.Count == 0 && untoldByPath.Count == 0 ? None : new CodeGraphSettings(givers.ToImmutable(), untoldByPath.ToImmutable());
    }

    /// <summary>
    /// The settings of the tree once each file of <paramref name="changed"/> - by its path, its extract now and, where it may
    /// give settings whose settings are untold, that (<see cref="Untold"/>); none of either where it is gone - holds what it holds
    /// now: this very one where each gives the very settings it gave - none where it gave none - and is untold alike, or is not
    /// untold - what every file is read with, and what was made of it, kept - a step each; else made again from the files that
    /// give settings and those untold alone, a step each, never from every file of the tree. Each file read with settings that
    /// moved is read again with them anyway.
    /// </summary>
    /// <param name="changed">Each path whose file may have changed since these were made, each once: one that did not changes nothing.</param>
    public CodeGraphSettings With(IEnumerable<(string Path, FileExtract? Extract, UntoldSettings? Untold)> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);

        var (givers, untold) = (_givers.ToBuilder(), _untold.ToBuilder());

        foreach (var (path, extract, unread) in changed)
        {
            Work.Step();

            // Settings given alike - by what they hold (ExtractSettings.Equals) - are the ones it holds: nothing moved.
            if (extract?.Gives is { } gives)
            {
                givers[path] = gives;
            }
            else
            {
                givers.Remove(path);
            }

            // One untold alike - the same kinds, untold for the same reason - is the one it holds: nothing moved.
            if (unread is null)
            {
                untold.Remove(path);
            }
            else if (!untold.TryGetValue(path, out var had) || had.Why != unread.Why || !had.Kinds.SequenceEqual(unread.Kinds, StringComparer.Ordinal))
            {
                untold[path] = unread;
            }
        }

        var (nowGivers, nowUntold) = (givers.ToImmutable(), untold.ToImmutable());

        return ReferenceEquals(nowGivers, _givers) && ReferenceEquals(nowUntold, _untold) ? this
            : nowGivers.Count == 0 && nowUntold.Count == 0 ? None
            : new CodeGraphSettings(nowGivers, nowUntold);
    }

    /// <summary>
    /// What <paramref name="givers"/> give, by each directory that holds one: of each kind, the one of the lowest rank there, the
    /// first by its path between two of one rank. A step each.
    /// </summary>
    private static Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> ByFolder(ImmutableSortedDictionary<string, ExtractSettings> givers)
    {
        var byFolder = new Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>>(StringComparer.Ordinal);

        foreach (var (path, gives) in givers)
        {
            Work.Step();

            var folder = CodeGraphIds.DirectoryOf(path);

            if (!byFolder.TryGetValue(folder, out var given))
            {
                byFolder[folder] = given = new Dictionary<string, (string Path, ExtractSettings Settings)>(StringComparer.Ordinal);
            }

            if (!given.TryGetValue(gives.Kind, out var other) || gives.Rank < other.Settings.Rank || (gives.Rank == other.Settings.Rank && string.CompareOrdinal(path, other.Path) < 0))
            {
                given[gives.Kind] = (path, gives);
            }
        }

        return byFolder;
    }

    /// <summary>
    /// What the file at <paramref name="path"/> is read with, of each of <paramref name="kinds"/> in their order: every
    /// configuration of the kind a run may take for it - one that finds none where no configuration above it gives the kind -
    /// with every one any run of the tree may take (<see cref="FileSettings.Anywhere"/>), where one of the tree sets anything;
    /// none of a kind no configuration of the tree sets anything of - the tool's defaults - so a file of such a tree is read, and
    /// named, as it always was. The same for every file of one directory, made once for it.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="kinds">The kinds its implementation takes.</param>
    public GivenSettings For(string path, IReadOnlyList<string> kinds)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kinds);

        Work.Step();

        if (kinds.Count == 0 || _byFolder.Count == 0)
        {
            return GivenSettings.None;
        }

        var key = (Folder: CodeGraphIds.DirectoryOf(path), Kinds: KindsKey(kinds));

        if (_given.TryGetValue(key, out var known))
        {
            return known;
        }

        var unions = UnionsOf(key.Folder);
        List<(FileSettings Settings, string Digest)> found = [];

        // A kind no configuration of the tree sets anything of is read with none; any other, with the runs above the file - one
        // that finds none where no configuration above gives it - and every one of the tree's.
        foreach (var kind in kinds)
        {
            Work.Step();

            if (_tree.GetValueOrDefault(kind) is { Sets: true } tree)
            {
                var union = unions.GetValueOrDefault(kind);
                found.Add((
                    new FileSettings(kind, union?.Runs ?? OnlyNone) { Anywhere = tree.Runs },
                    FileContentHash.OfText($"{union?.Digest ?? "none"}\n{tree.Digest}")));
            }
        }

        return _given.GetOrAdd(
            key,
            found.Count == 0 ? GivenSettings.None
                : new GivenSettings([.. found.Select(one => one.Settings)], found.Count == 1 ? found[0].Digest : FileContentHash.OfText(string.Join('\n', found.Select(one => $"{one.Settings.Kind}:{one.Digest}")))));
    }

    /// <summary>
    /// What the files of <paramref name="folder"/> are read with, its parent's made first: each directory looked up from it until
    /// one already made, or the root, and each made once on the way back down.
    /// </summary>
    private IReadOnlyDictionary<string, Union> UnionsOf(string folder)
    {
        var unmade = new List<string>();
        IReadOnlyDictionary<string, Union>? above = null;

        for (var at = folder; ; at = CodeGraphIds.DirectoryOf(at))
        {
            Work.Step();

            if (_unions.TryGetValue(at, out above))
            {
                break;
            }

            unmade.Add(at);

            if (at.Length == 0)
            {
                break;
            }
        }

        for (var index = unmade.Count - 1; index >= 0; index--)
        {
            above = _unions.GetOrAdd(unmade[index], Down(unmade[index], above));
        }

        return above!;
    }

    /// <summary>
    /// What the files of <paramref name="folder"/> are read with, its parent's being <paramref name="above"/> (none for the root):
    /// its parent's, but of each kind its own configuration gives, that configuration besides those a run may take above it -
    /// or, where none above gives the kind, besides a run that finds none, where it stands below the root.
    /// </summary>
    private IReadOnlyDictionary<string, Union> Down(string folder, IReadOnlyDictionary<string, Union>? above)
    {
        // A directory that holds no configuration shares its parent's.
        if (!_byFolder.TryGetValue(folder, out var given))
        {
            return above ?? NoUnions;
        }

        var unions = above is null ? new Dictionary<string, Union>(StringComparer.Ordinal) : new Dictionary<string, Union>(above, StringComparer.Ordinal);

        foreach (var (kind, (_, settings)) in given)
        {
            Work.Step();
            unions[kind] = Union.Of(settings, above?.GetValueOrDefault(kind), open: folder.Length > 0);
        }

        return unions;
    }

    /// <summary>
    /// <paramref name="settings"/> written so that two settings alike are written alike and two others never: each part its
    /// length first, the settings by their names, each one's words in the order the file writes them.
    /// </summary>
    private static string Canonical(ExtractSettings settings)
    {
        var text = new StringBuilder();
        Part(settings.Kind);

        foreach (var (name, words) in settings.Values.OrderBy(value => value.Key, StringComparer.Ordinal))
        {
            Part(name);
            Part(words.Count.ToString(CultureInfo.InvariantCulture));

            foreach (var word in words)
            {
                Work.Step();
                Part(word);
            }
        }

        return text.ToString();

        void Part(string part) => text.Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part);
    }

    /// <summary>
    /// What one kind's files of a directory are read with: every configuration a run may take there, the outermost first, a list
    /// each directory below shares and adds its own to without a copy; and the digest of them, nearest first, each one's settings
    /// alone hashed with the digest of those above it.
    /// </summary>
    private sealed record Union(ImmutableList<IReadOnlyDictionary<string, IReadOnlyList<string>>> Runs, string Digest)
    {
        /// <summary>
        /// <paramref name="settings"/>, a configuration below those of <paramref name="outer"/>, added to them; where there is none
        /// outer, its own, after a run that finds none where it is <paramref name="open"/> - below the root, which holds none.
        /// </summary>
        public static Union Of(ExtractSettings settings, Union? outer, bool open)
            => new(
                (outer?.Runs ?? (open ? ImmutableList.Create(FindsNone) : ImmutableList<IReadOnlyDictionary<string, IReadOnlyList<string>>>.Empty)).Add(settings.Values),
                FileContentHash.OfText($"{Canonical(settings)}\n{outer?.Digest ?? (open ? "open" : "root")}"));
    }

    /// <summary>
    /// Every configuration of one kind any run of the tree may take: each directory's that gives the kind, once however many
    /// write it alike, in the order of how they are written, and one that finds none where the root gives none; whether any of
    /// them sets anything; and the digest of them all.
    /// </summary>
    private sealed record Tree(IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>> Runs, bool Sets, string Digest)
    {
        /// <summary>Of each kind <paramref name="byFolder"/> gives, every configuration of it: a step a directory's configuration, and each word of it.</summary>
        public static Dictionary<string, Tree> Of(Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> byFolder)
        {
            var byKind = new Dictionary<string, SortedDictionary<string, ExtractSettings>>(StringComparer.Ordinal);

            foreach (var (_, given) in byFolder)
            {
                foreach (var (kind, (_, settings)) in given)
                {
                    Work.Step();

                    if (!byKind.TryGetValue(kind, out var alike))
                    {
                        byKind[kind] = alike = new SortedDictionary<string, ExtractSettings>(StringComparer.Ordinal);
                    }

                    alike.TryAdd(Canonical(settings), settings);
                }
            }

            var root = byFolder.GetValueOrDefault("");
            var tree = new Dictionary<string, Tree>(StringComparer.Ordinal);

            foreach (var (kind, alike) in byKind)
            {
                var open = root?.ContainsKey(kind) != true;
                List<IReadOnlyDictionary<string, IReadOnlyList<string>>> runs = open ? [FindsNone] : [];
                runs.AddRange(alike.Values.Select(settings => settings.Values));
                tree[kind] = new Tree(
                    runs,
                    alike.Values.Any(settings => settings.Values.Count > 0),
                    FileContentHash.OfText(string.Join('\n', alike.Keys.Prepend(open ? "open" : "root"))));
            }

            return tree;
        }
    }
}

/// <summary>
/// The settings of one kind a file is read with (<see cref="CodeFileInput.Settings"/>): every configuration a run may take for
/// the file, each whole, for a tool takes one configuration and reads all of it - the outermost first, each nearer one after,
/// and first of all one that sets nothing where a run may find none, from the tree's root. A setting a configuration does not
/// set is, where a run takes it, the tool's default; what the file holds is what one of the runs takes.
/// </summary>
/// <param name="Kind">The kind (<see cref="ExtractSettings.Kind"/>).</param>
/// <param name="Runs">Of each configuration a run may take, each setting it sets, by its name, with its words (<see cref="ExtractSettings.Values"/>).</param>
public sealed record FileSettings(string Kind, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>> Runs)
{
    /// <summary>
    /// Of each configuration of the kind any run of the tree may take, each once - one that finds none among them where the
    /// tree's root holds none - what it sets, as <see cref="Runs"/> holds it: what a run of another file takes, which may run
    /// what the file declares where that file's own declarations are built on it (a class's methods, by a class built on it).
    /// Empty where it is not given: the file's own runs alone.
    /// </summary>
    public IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>> Anywhere { get; init; } = [];
}

/// <summary>What a file is read with (<see cref="CodeGraphSettings.For"/>): its settings of each kind, and their digest, which its extract's name holds.</summary>
/// <param name="Settings">Of each kind its implementation takes that a configuration above it sets anything of, what it is read with.</param>
/// <param name="Digest">
/// Their digest (<see cref="CodeGraphIds.ExtractName"/>): of the configurations a run may take, nearest first, and whether a run
/// may find none, with that of every configuration of the tree (<see cref="FileSettings.Anywhere"/>); <see langword="null"/>
/// where it is read with none, so a file of a tree no configuration of whose sets anything is named as it always was.
/// </param>
public sealed record GivenSettings(IReadOnlyList<FileSettings> Settings, string? Digest)
{
    /// <summary>Read with none: each tool's defaults.</summary>
    public static GivenSettings None { get; } = new([], null);
}

/// <summary>A file that may give settings whose settings are untold (<see cref="CodeGraphSettings.Untold"/>): what it gives is untold.</summary>
/// <param name="Path">The file, relative to the tree with forward separators.</param>
/// <param name="Kinds">The kinds an implementation that claims it says it may give (<see cref="ICodeGraphExtractor.Gives"/>).</param>
/// <param name="Why">Why what it gives is untold, as a clause that follows the file's name.</param>
public sealed record UntoldSettings(string Path, IReadOnlyList<string> Kinds, string Why);
