using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// What the harness keeps in a variant's build directory about the build that last ran there: what the
/// build system was given, whether anything doubted the build, and, once it finished, the newest file it
/// left.
/// </summary>
/// <param name="Unordered">
/// Why nothing the build stamped can be ordered, which the next build gives as its reason for starting
/// from clean; <see langword="null"/> where nothing doubted it.
/// </param>
/// <param name="Variant">
/// The variant's directory name (<see cref="VariantKey.DirectoryName"/>): which variant built here - in a mutation worker's
/// build directory, named by a key two variants can share, what says whose its objects are; read by the next build, which
/// starts from clean where it names another.
/// </param>
/// <param name="Newest">
/// The newest file the build left in the directory, relative to it, and when it was written: read as the
/// build finished, and <see langword="null"/> for a build that never finished, or whose directory could
/// not then be read.
/// </param>
/// <param name="Contents">The content hash of every input the build system was given, by path.</param>
/// <param name="Written">When each input had last been written as the build began, by path.</param>
/// <remarks>
/// Written as lines an earlier version still reads the parts of that it knew. The first line is the mark,
/// <c>clock-stepped</c> for an unordered build as it always was - 0.5.8 looks for that word anywhere in
/// the file - with the reason on a line of its own; each input's hash is a line of its own, as before; and
/// what an earlier version never wrote, it passes over.
/// </remarks>
internal sealed record BuildRecord(
    string? Unordered,
    string Variant,
    WrittenFile? Newest,
    IReadOnlyDictionary<string, string> Contents,
    IReadOnlyDictionary<string, DateTime> Written)
{
    /// <summary>The record's name in a build directory.</summary>
    public const string FileName = ".harness-build";

    /// <summary>The project the build was of, by its name: several can be built in one directory, and what one's build took up says nothing of another's. <see langword="null"/> where an earlier version recorded it.</summary>
    public string? Project { get; init; }

    /// <summary>The configuration the build was told, where its generator may hold several (<see cref="CMakeAdapter.ConfigurationTold"/>): no file of the build's own says which it made. By its name, which its directories and CMake's cache beside this hold too. <see langword="null"/> where it was told none, and where an earlier version recorded it.</summary>
    public string? Configuration { get; init; }

    /// <summary>
    /// What the directory's files held together as the build finished; <see langword="null"/> for a build
    /// that never finished, whose directory could not then be read, or that an earlier version recorded.
    /// </summary>
    public long? Bytes { get; init; }

    /// <summary>
    /// The length of the longest path the build left below the directory, but for what no target of it makes any more: what a build of the variant in another tree is counted to need
    /// (<see cref="Worktrees.PathReserves"/>). <see langword="null"/> where <see cref="Bytes"/> is.
    /// </summary>
    public int? Deepest { get; init; }

    /// <summary>
    /// What the build was given that its build system does not wholly work out again (<see cref="IBuildAdapter.GivenUnkept"/>), each by
    /// its name and the hash of what it was, never what it was: a variable's value can be a secret. What could not all be
    /// told is <see cref="Untold"/>. Empty where there is none of it, and where an earlier version recorded the build.
    /// </summary>
    public IReadOnlyDictionary<string, string> Given { get; init; } = new Dictionary<string, string>();

    /// <summary>What a hash here is where what was to be read could not all be told, which is the hash of nothing.</summary>
    public const string Untold = "untold";

    /// <summary>What a hash here is where there was nothing to read, which is the hash of nothing.</summary>
    public const string Absent = "absent";

    /// <summary>
    /// How many bytes each file of the tree held, by path, git tracking it or not, as each build began since the directory
    /// was started: which are gone, or came, is told from them, and a build that stopped, or a step that did not run
    /// again, leaves a copy of one as it was. A link's are those of the file it leads to. <see langword="null"/> where they
    /// could not be told, or an earlier version recorded the build.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<long>>? Tree { get; init; }

    /// <summary>
    /// When each of them had last been written as the build began, likewise: none of one whose date could not be told. It
    /// says by being the same that a file is the one it was, and nothing by being earlier or later.
    /// </summary>
    public IReadOnlyDictionary<string, DateTime> Dated { get; init; } = new Dictionary<string, DateTime>();

    /// <summary>What ends where a link leads, as <see cref="Links"/> says it, that leads to a directory.</summary>
    public const string ToDirectory = "/";

    /// <summary>
    /// Where each link of the tree led as the build began, by path and by a hash of that, git tracking it or not, with
    /// <see cref="ToDirectory"/> after it where a directory was there; <see cref="Absent"/> for one that led nowhere.
    /// </summary>
    public IReadOnlyDictionary<string, string> Links { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The content hash, by path, of each file that said what there was to build (<see cref="IBuildAdapter.DefinitionKinds"/>),
    /// what one of them brought in (<see cref="MadeImports"/>) among them, as the build began. Empty where they could not be told, and where an earlier version recorded the build.
    /// </summary>
    public IReadOnlyDictionary<string, string> Defined { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The content hash of each file the configure of a CMake build read (<see cref="CMakeToolchainReader.ConfiguredFrom"/>),
    /// as the tree names it, or whole where it is not in it, and of a directory, the hash of the names in it;
    /// <see cref="Untold"/> for one that cannot be said to be what that configure read, and <see cref="Absent"/> for one
    /// that is not there. <see langword="null"/> where none of them are known: the configure did not finish or did not
    /// say, nothing is configured, or an earlier version recorded the build.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Configured { get; init; }

    /// <summary>
    /// What the configuration had that configure given (<see cref="CMakeAdapter.Resolved"/>), by its hash: a value can be a secret. <see langword="null"/> where <see cref="Configured"/> is, and where an earlier
    /// version recorded the build.
    /// </summary>
    public string? Resolved { get; init; }

    /// <summary>
    /// The content hash of each source a CMake build generates outside its build directory
    /// (<see cref="CMakeToolchainReader.GeneratedOutside"/>), as the last build that ended left it, whole. What another
    /// leg's build generated there since is not what this one's did. Empty where there are none, or they could not be told.
    /// </summary>
    public IReadOnlyDictionary<string, string> Generated { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// What each file in the build directory held, by its whole path, that a CMake build wrote as it ran, as none of the
    /// rules of one that reads it say, and the date it had with that: what was made of it is of that. Written again with
    /// that in it, it changes nothing, but only where it had that date still before: with another, it can have held
    /// something else since, and what was made of it can be of that. Only of one that is there, and that a step reads:
    /// what was kept of one that is gone, or that nothing reads any more, is not, as one that comes back is not that.
    /// </summary>
    public IReadOnlyDictionary<string, HeldContent> Unsaid { get; init; } = new Dictionary<string, HeldContent>();

    /// <summary>The names of the directories a build directory holds that are the harness's, and nothing a build left.</summary>
    private static readonly string[] Kept = [BuildProof.DirectoryName, MSBuildWitness.DirectoryName, BuildService.BeforeDirectoryName];

    /// <summary>Whether <paramref name="relative"/>, below a build directory, is in one of the harness's directories there.</summary>
    /// <param name="relative">A path relative to a build directory, spelled with either separator.</param>
    public static bool Holds(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);

        return Kept.Contains(relative.Split('/', '\\')[0], StringComparer.Ordinal);
    }

    /// <summary>
    /// Why a record an earlier version marked unordered starts the next build from clean: it never said
    /// what made it so.
    /// </summary>
    public const string Unexplained = "an unordered build: an earlier version recorded that nothing the previous build "
        + "stamped can be ordered, without saying why";

    /// <summary>What the first line says when nothing doubted the build.</summary>
    private const string OrderedMark = "clean";

    /// <summary>What the first line says when nothing the build stamped can be ordered.</summary>
    private const string UnorderedMark = "clock-stepped";

    /// <summary>What the line saying why a build is unordered starts with.</summary>
    private const string WhyPrefix = "why ";

    /// <summary>What the line naming the newest file the build left starts with.</summary>
    private const string NewestPrefix = "newest ";

    /// <summary>What every line holding an input's content hash starts with.</summary>
    private const string ContentPrefix = "in ";

    /// <summary>What every line holding when an input had last been written starts with.</summary>
    private const string WrittenPrefix = "at ";

    private const string BytesPrefix = "size ";

    /// <summary>What the line saying how long the longest path left there is starts with.</summary>
    private const string DeepestPrefix = "deepest ";

    /// <summary>What the line naming the project starts with, a word before the name as every line of a name has.</summary>
    private const string ProjectPrefix = "built ";
    private const string OfProject = "for";

    /// <summary>What the line naming the configuration the build was told starts with, a word before the name likewise.</summary>
    private const string ConfigurationPrefix = "told ";
    private const string OfConfiguration = "config";

    /// <summary>What every line holding the hash of what the build was given starts with, its name after it.</summary>
    private const string GivenPrefix = "given ";

    /// <summary>What every line holding the hash of a file that said what there was to build starts with, its path after it.</summary>
    private const string DefinedPrefix = "defined ";

    /// <summary>What the line counting the tree's files starts with: that they were told, though there be none.</summary>
    private const string TreePrefix = "tree ";

    /// <summary>
    /// What every line holding how many bytes one of them held, at each build, starts with, and then, after
    /// <see cref="At"/>, when it had last been written where that is known, and its path.
    /// </summary>
    private const string FilePrefix = "file ";

    private const char At = '@';

    /// <summary>What every line holding the hash of where a link of the tree led starts with, its path after it.</summary>
    private const string LinkPrefix = "link ";

    /// <summary>What the line counting the files a configure read starts with: that they are known, though there be none.</summary>
    private const string ConfiguredPrefix = "configured ";

    /// <summary>What every line holding the hash of one of them starts with, its name after it.</summary>
    private const string ReadPrefix = "read ";

    /// <summary>What the line holding the hash of what the configuration had that configure given starts with.</summary>
    private const string ResolvedPrefix = "resolved ";

    private const string GeneratedPrefix = "generated ";

    /// <summary>
    /// What every line holding what a file a build wrote unsaid held starts with, and then its hash, its date after
    /// <see cref="At"/>, and its path.
    /// </summary>
    private const string UnsaidPrefix = "unsaid ";

    /// <summary>What starts a name that is not as it is, as a line cannot hold it, or it starts so itself.</summary>
    private const char Spelt = '"';

    /// <summary>The record as the file holds it.</summary>
    public string Write()
    {
        var text = new StringBuilder()
            .Append(Unordered is null ? OrderedMark : UnorderedMark).Append('\n');

        if (Unordered is not null)
        {
            text.Append(WhyPrefix).Append(Unordered.ReplaceLineEndings(" ")).Append('\n');
        }

        text.Append(Variant).Append('\n');

        if (Newest is not null)
        {
            text.Append(NewestPrefix).Append(Ticks(Newest.LastWriteTimeUtc)).Append(' ').Append(Name(Newest.Path)).Append('\n');
        }

        if (Bytes is { } bytes)
        {
            text.Append(BytesPrefix).Append(bytes.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        if (Deepest is { } deepest)
        {
            text.Append(DeepestPrefix).Append(deepest.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        if (Project is { Length: > 0 } project)
        {
            text.Append(ProjectPrefix).Append(OfProject).Append(' ').Append(Name(project)).Append('\n');
        }

        if (Configuration is { Length: > 0 } configuration)
        {
            text.Append(ConfigurationPrefix).Append(OfConfiguration).Append(' ').Append(Name(configuration)).Append('\n');
        }

        Add(GivenPrefix, Given);
        Add(DefinedPrefix, Defined);

        if (Tree is { } tree)
        {
            text.Append(TreePrefix).Append(tree.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');

            foreach (var (path, lengths) in tree.OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                text.Append(FilePrefix).AppendJoin(',', lengths.Select(length => length.ToString(CultureInfo.InvariantCulture)));

                if (Dated.TryGetValue(path, out var dated))
                {
                    text.Append(At).Append(Ticks(dated));
                }

                text.Append(' ').Append(Name(path)).Append('\n');
            }
        }

        Add(LinkPrefix, Links);

        if (Configured is not null)
        {
            text.Append(ConfiguredPrefix).Append(Configured.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            Add(ReadPrefix, Configured);
        }

        if (Resolved is { } resolved)
        {
            text.Append(ResolvedPrefix).Append(resolved).Append('\n');
        }

        Add(GeneratedPrefix, Generated);
        Add(UnsaidPrefix, Unsaid.ToDictionary(file => file.Key, file => $"{file.Value.Hash}{At}{Ticks(file.Value.LastWriteTimeUtc)}"));
        Add(ContentPrefix, Contents);

        foreach (var (path, written) in Written.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            text.Append(WrittenPrefix).Append(Ticks(written)).Append(' ').Append(Name(path)).Append('\n');
        }

        return text.ToString();

        void Add(string prefix, IReadOnlyDictionary<string, string> hashes)
        {
            foreach (var (name, hash) in hashes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                text.Append(prefix).Append(hash).Append(' ').Append(Name(name)).Append('\n');
            }
        }

        static string Name(string name)
            => name[0] != Spelt && !name.AsSpan().ContainsAny('\r', '\n')
                ? name
                : Spelt + name
                    .Replace("%", "%25", StringComparison.Ordinal)
                    .Replace("\r", "%0D", StringComparison.Ordinal)
                    .Replace("\n", "%0A", StringComparison.Ordinal);
    }

    /// <summary>
    /// What each of <paramref name="files"/> holds, by its hash, and of a directory, which names are in it:
    /// <see cref="Absent"/> where one is not there, and <see cref="Untold"/> where it cannot be read.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="files">Each as its tree names it, or whole.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static async Task<IReadOnlyDictionary<string, string>> HeldAsync(
        IFileSystem fileSystem,
        string root,
        IEnumerable<string> files,
        CancellationToken cancellationToken)
    {
        var held = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            var whole = Path.Combine(root, file);

            try
            {
                held[file] = NamesIn(fileSystem, whole) ?? (await FileContentHash.OfAsync(fileSystem, whole, cancellationToken).ConfigureAwait(false)).Content;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                held[file] = NotHeld(ex);
            }
        }

        return held;
    }

    /// <summary>What one holds, as <see cref="HeldAsync"/> says it, read at once: of the few and small a configure reads.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="whole">Where it is, whole.</param>
    internal static string Held(IFileSystem fileSystem, string whole)
    {
        try
        {
            if (NamesIn(fileSystem, whole) is { } names)
            {
                return names;
            }

            using var stream = fileSystem.OpenRead(whole);
            return FileContentHash.Spelt(FileContentHash.BytesOfStream(stream));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
        {
            return NotHeld(ex);
        }
    }

    private static string NotHeld(Exception ex) => ex is FileNotFoundException or DirectoryNotFoundException ? Absent : Untold;

    /// <summary>The digest of the names in a directory; null of what is none.</summary>
    private static string? NamesIn(IFileSystem fileSystem, string whole)
        => !fileSystem.IsDirectoryOrUnlooked(whole) ? null
            : FileContentHash.OfText(string.Join('\n', fileSystem.EnumerateFiles(whole, recursive: false).Concat(fileSystem.EnumerateDirectories(whole)).Select(Path.GetFileName).Order(StringComparer.Ordinal)));

    /// <summary>
    /// What the build that last finished in <paramref name="buildDirectory"/> recorded it came to, or
    /// <see langword="null"/> where nothing did: a record nobody can read says no more than none.
    /// </summary>
    /// <param name="fileSystem">Reads the record.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static long? BytesIn(IFileSystem fileSystem, string buildDirectory) => In(fileSystem, buildDirectory)?.Bytes;

    /// <summary>
    /// How long the longest path is that the build that last finished in <paramref name="buildDirectory"/> recorded it left there, or <see langword="null"/> where nothing did. Read to its line
    /// alone, which stands before all a build lists of its tree: every worktree made asks it of each tree there is.
    /// </summary>
    /// <param name="fileSystem">Reads the record.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static int? DeepestIn(IFileSystem fileSystem, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            using var reader = new StreamReader(UnfollowedFiles.OpenRead(fileSystem, buildDirectory, Path.Combine(buildDirectory, FileName)));

            while (reader.ReadLine() is { } line && !line.StartsWith(ProjectPrefix, StringComparison.Ordinal))
            {
                if (line.StartsWith(DeepestPrefix, StringComparison.Ordinal)
                    && int.TryParse(line.AsSpan(DeepestPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var length))
                {
                    return length;
                }
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// When the newest file the build that last finished in <paramref name="buildDirectory"/> left was written, as it
    /// recorded it, or <see langword="null"/> where nothing did: what a file dated forward must be dated past, so no
    /// output of that build is dated after it.
    /// </summary>
    /// <param name="fileSystem">Reads the record.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static DateTime? NewestIn(IFileSystem fileSystem, string buildDirectory) => In(fileSystem, buildDirectory)?.Newest?.LastWriteTimeUtc;

    /// <summary>
    /// The variant the build that last ran in <paramref name="buildDirectory"/> recorded it built
    /// (<see cref="VariantKey.DirectoryName"/>), or <see langword="null"/> where no record names one: none is there, it
    /// cannot be read, or its variant's line is empty.
    /// </summary>
    /// <param name="fileSystem">Reads the record.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static string? VariantIn(IFileSystem fileSystem, string buildDirectory)
        => In(fileSystem, buildDirectory)?.Variant is { Length: > 0 } variant ? variant : null;

    /// <summary>
    /// The record in <paramref name="buildDirectory"/>, or <see langword="null"/> where there is none, it cannot be read, or
    /// what is there is a link: what it leads to is no record, and some of one is said.
    /// </summary>
    /// <param name="fileSystem">Reads the record.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static BuildRecord? In(IFileSystem fileSystem, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            using var reader = new StreamReader(UnfollowedFiles.OpenRead(fileSystem, buildDirectory, Path.Combine(buildDirectory, FileName)));

            // No path that one holds has a NUL in it.
            return reader.ReadToEnd() is var text && !text.Contains('\0', StringComparison.Ordinal) ? Parse(text) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The record <paramref name="text"/> holds, in this version's words or an earlier one's.</summary>
    /// <param name="text">What the file holds.</param>
    public static BuildRecord Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var next = 1;
        string? why = null;

        if (next < lines.Count && lines[next].StartsWith(WhyPrefix, StringComparison.Ordinal))
        {
            why = lines[next][WhyPrefix.Length..];
            next++;
        }

        var variant = next < lines.Count ? lines[next] : string.Empty;
        WrittenFile? newest = null;
        string? project = null;
        string? configuration = null;
        long? bytes = null;
        int? deepest = null;
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        var written = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        var defined = new Dictionary<string, string>(StringComparer.Ordinal);
        var tree = new Dictionary<string, IReadOnlyList<long>>(StringComparer.Ordinal);
        var dated = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        int? treeCount = null;
        var links = new Dictionary<string, string>(StringComparer.Ordinal);
        var configured = new Dictionary<string, string>(StringComparer.Ordinal);
        string? resolved = null;
        int? configuredCount = null;
        var generated = new Dictionary<string, string>(StringComparer.Ordinal);
        var unsaid = new Dictionary<string, HeldContent>(StringComparer.Ordinal);

        foreach (var line in lines.Skip(next + 1))
        {
            if (Split(line, NewestPrefix) is (var newestTicks, var newestPath) && Time(newestTicks) is { } newestTime)
            {
                newest = new WrittenFile(newestPath, newestTime);
            }
            else if (line.StartsWith(BytesPrefix, StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(BytesPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            {
                bytes = size;
            }
            else if (line.StartsWith(DeepestPrefix, StringComparison.Ordinal)
                && int.TryParse(line.AsSpan(DeepestPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var length))
            {
                deepest = length;
            }
            else if (Split(line, ProjectPrefix) is (OfProject, var built))
            {
                project = built;
            }
            else if (Split(line, ConfigurationPrefix) is (OfConfiguration, var toldOne))
            {
                configuration = toldOne;
            }
            else if (Split(line, GivenPrefix) is (var hash, var name))
            {
                given[name] = hash;
            }
            else if (Split(line, DefinedPrefix) is (var says, var definedPath))
            {
                defined[definedPath] = says;
            }
            else if (line.StartsWith(TreePrefix, StringComparison.Ordinal)
                && int.TryParse(line.AsSpan(TreePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            {
                treeCount = count;
            }
            else if (Split(line, FilePrefix) is (var held, var filePath) && held.Split(At) is var parts && Lengths(parts[0]) is { } lengths)
            {
                tree[filePath] = lengths;

                if (parts.Length == 2 && Time(parts[1]) is { } date)
                {
                    dated[filePath] = date;
                }
            }
            else if (Split(line, LinkPrefix) is (var leads, var linkPath))
            {
                links[linkPath] = leads;
            }
            else if (line.StartsWith(ConfiguredPrefix, StringComparison.Ordinal)
                && int.TryParse(line.AsSpan(ConfiguredPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var readCount))
            {
                configuredCount = readCount;
            }
            else if (Split(line, ReadPrefix) is (var readHash, var readName))
            {
                configured[readName] = readHash;
            }
            else if (line.StartsWith(ResolvedPrefix, StringComparison.Ordinal) && FileContentHash.Spells(line.AsSpan(ResolvedPrefix.Length)))
            {
                resolved = line[ResolvedPrefix.Length..];
            }
            else if (Split(line, GeneratedPrefix) is (var generatedHash, var generatedPath))
            {
                generated[generatedPath] = generatedHash;
            }
            else if (Split(line, UnsaidPrefix) is (var left, var unsaidPath)
                && left.Split(At) is [var unsaidHash, var leftTicks] && Time(leftTicks) is { } leftAt)
            {
                unsaid[unsaidPath] = new(unsaidHash, leftAt);
            }
            else if (Split(line, ContentPrefix) is (var content, var path))
            {
                contents[path] = content;
            }
            else if (Split(line, WrittenPrefix) is (var ticks, var writtenPath) && Time(ticks) is { } time)
            {
                written[writtenPath] = time;
            }
        }

        // A first line saying neither is no record this build can read, and says nothing about the
        // build it describes: read as unordered, which costs one clean rebuild and nothing else.
        var unordered = lines[0] switch
        {
            OrderedMark => null,
            UnorderedMark => why ?? Unexplained,
            _ => "an unreadable record: its first line says neither that the previous build can be ordered nor that it cannot",
        };

        return new BuildRecord(unordered, variant, newest, contents, written)
        {
            Project = project,
            Configuration = configuration,
            Bytes = bytes,
            Deepest = deepest,
            Given = given,
            Defined = defined,

            // Fewer than it counts is a record something cut short, which says nothing of them.
            Tree = treeCount == tree.Count ? tree : null,
            Dated = dated,
            Links = links,
            Configured = configuredCount == configured.Count ? configured : null,
            Resolved = resolved,
            Generated = generated,
            Unsaid = unsaid,
        };
    }

    /// <summary>
    /// The word after <paramref name="prefix"/> on <paramref name="line"/>, and the name that is the rest of the line after
    /// it; <see langword="null"/> where the line does not start with the prefix or holds no rest.
    /// </summary>
    private static (string Word, string Remainder)? Split(string line, string prefix)
    {
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var separator = line.IndexOf(' ', prefix.Length);

        return separator > prefix.Length && separator + 1 < line.Length
            ? (line[prefix.Length..separator], Name(line[(separator + 1)..]))
            : null;

        static string Name(string spelt)
            => spelt[0] != Spelt
                ? spelt
                : spelt[1..]
                    .Replace("%0A", "\n", StringComparison.Ordinal)
                    .Replace("%0D", "\r", StringComparison.Ordinal)
                    .Replace("%25", "%", StringComparison.Ordinal);
    }

    /// <summary>The numbers in <paramref name="text"/>, a comma between two; <see langword="null"/> where one is none.</summary>
    private static List<long>? Lengths(string text)
    {
        var lengths = new List<long>();

        foreach (var one in text.Split(','))
        {
            if (!long.TryParse(one, NumberStyles.None, CultureInfo.InvariantCulture, out var length))
            {
                return null;
            }

            lengths.Add(length);
        }

        return lengths;
    }

    private static string Ticks(DateTime time) => time.Ticks.ToString(CultureInfo.InvariantCulture);

    private static DateTime? Time(string ticks)
        => long.TryParse(ticks, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value >= DateTime.MinValue.Ticks
            && value <= DateTime.MaxValue.Ticks
            ? new DateTime(value, DateTimeKind.Utc)
            : null;
}
