using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The settings each file of a tree is read with (<see cref="FileSettings"/>), of each kind its implementation takes
/// (<see cref="ICodeGraphExtractor.Takes"/>). A tool takes the first configuration of its own it finds from where a run starts,
/// and nothing says where a run starts: so a file is read with every configuration a run may take for it, whole - of each
/// directory above it, its own first, that holds a file giving the kind (<see cref="FileExtract.Gives"/>), the one of the
/// lowest rank there, the first by its path between two of one rank - and with none, the tool's defaults, where no
/// configuration stands at the tree's root, so a run started there finds none. What the file holds is what one of those runs
/// would take, which never leaves out what any of them takes. Made once of a tree's extracts, a step a file; what a directory's
/// files are read with made once, of its parent's and its own configuration's, at a step - its parent's shared, never copied -
/// and asked of a file at a step.
/// </summary>
public sealed class CodeGraphSettings
{
    /// <summary>The runs of a root that holds no configuration of a kind: one that finds none, the tool's defaults.</summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> FindsNone = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The unions of a root that holds no configuration.</summary>
    private static readonly IReadOnlyDictionary<string, Union> NoUnions = new Dictionary<string, Union>(StringComparer.Ordinal);

    /// <summary>By each directory that holds a file giving settings, the settings of each kind it holds taken there, with that file's path.</summary>
    private readonly Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> _byFolder;

    /// <summary>By each directory asked of, or above one, what its files are read with of each kind some configuration at it or above it gives.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, Union>> _unions = new(StringComparer.Ordinal);

    /// <summary>By each directory asked of and the kinds asked, what a file there is read with.</summary>
    private readonly ConcurrentDictionary<(string Folder, string Kinds), GivenSettings> _given = new();

    private CodeGraphSettings(Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> byFolder) => _byFolder = byFolder;

    /// <summary>Where no file gives any: every file is read with none.</summary>
    public static CodeGraphSettings None { get; } = new(new(StringComparer.Ordinal));

    /// <summary>Whether a file of the tree gives settings.</summary>
    public bool Any => _byFolder.Count > 0;

    /// <summary>The settings <paramref name="files"/> give, each file with its extract where it has one.</summary>
    /// <param name="files">A tree's files, by their paths relative to the tree with forward separators.</param>
    public static CodeGraphSettings Of(IEnumerable<(string Path, FileExtract? Extract)> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var byFolder = new Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>>(StringComparer.Ordinal);

        foreach (var (path, extract) in files)
        {
            Work.Step();

            if (extract?.Gives is not { } gives)
            {
                continue;
            }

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

        return byFolder.Count == 0 ? None : new CodeGraphSettings(byFolder);
    }

    /// <summary>
    /// What the file at <paramref name="path"/> is read with, of each of <paramref name="kinds"/> in their order: every
    /// configuration of the kind a run may take for it, where one sets anything; none of a kind no configuration above it sets
    /// anything of - the tool's defaults - so a file no configuration sets anything for is read, and named, as it always was.
    /// The same for every file of one directory, made once for it.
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

        var key = (Folder: CodeGraphIds.DirectoryOf(path), Kinds: kinds.Count == 1 ? kinds[0] : string.Join('\n', kinds));

        if (_given.TryGetValue(key, out var known))
        {
            return known;
        }

        var unions = UnionsOf(key.Folder);
        List<Union> found = [.. kinds.Select(kind => unions.GetValueOrDefault(kind)).OfType<Union>().Where(union => union.Sets)];

        return _given.GetOrAdd(
            key,
            found.Count == 0 ? GivenSettings.None
                : new GivenSettings([.. found.Select(union => union.Settings)], found.Count == 1 ? found[0].Digest : CodeGraphIds.Sha256(string.Join('\n', found.Select(union => $"{union.Settings.Kind}:{union.Digest}")))));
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
    /// What one kind's files of a directory are read with: every configuration a run may take there, the outermost first, a list
    /// each directory below shares and adds its own to without a copy; whether any of them sets anything; and the digest of them,
    /// nearest first, each one's settings alone hashed with the digest of those above it.
    /// </summary>
    private sealed record Union(FileSettings Settings, ImmutableList<IReadOnlyDictionary<string, IReadOnlyList<string>>> Runs, bool Sets, string Digest)
    {
        /// <summary>
        /// <paramref name="settings"/>, a configuration below those of <paramref name="outer"/>, added to them; where there is none
        /// outer, its own, after a run that finds none where it is <paramref name="open"/> - below the root, which holds none.
        /// </summary>
        public static Union Of(ExtractSettings settings, Union? outer, bool open)
        {
            var runs = (outer?.Runs ?? (open ? ImmutableList.Create(FindsNone) : ImmutableList<IReadOnlyDictionary<string, IReadOnlyList<string>>>.Empty)).Add(settings.Values);

            return new Union(
                new FileSettings(settings.Kind, runs),
                runs,
                outer?.Sets == true || settings.Values.Count > 0,
                CodeGraphIds.Sha256($"{Canonical(settings)}\n{outer?.Digest ?? (open ? "open" : "root")}"));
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
                    Part(word);
                }
            }

            return text.ToString();

            void Part(string part) => text.Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part);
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
public sealed record FileSettings(string Kind, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>> Runs);

/// <summary>What a file is read with (<see cref="CodeGraphSettings.For"/>): its settings of each kind, and their digest, which its extract's name holds.</summary>
/// <param name="Settings">Of each kind its implementation takes that a configuration above it sets anything of, what it is read with.</param>
/// <param name="Digest">
/// Their digest (<see cref="CodeGraphIds.ExtractName"/>): of the configurations a run may take, nearest first, and whether a run
/// may find none; <see langword="null"/> where it is read with none, so a file no configuration sets anything for is named as it
/// always was.
/// </param>
public sealed record GivenSettings(IReadOnlyList<FileSettings> Settings, string? Digest)
{
    /// <summary>Read with none: each tool's defaults.</summary>
    public static GivenSettings None { get; } = new([], null);
}
