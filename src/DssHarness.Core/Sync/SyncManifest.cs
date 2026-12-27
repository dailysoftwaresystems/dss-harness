using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Sync;

/// <summary>One file in a tree, identified by what it holds rather than by when it was written.</summary>
/// <param name="Path">The file's path relative to the tree root, with forward separators.</param>
/// <param name="Size">Its length in bytes, none or more.</param>
/// <param name="ContentHash">
/// Lowercase hex SHA-256 of its bytes. Content, never a timestamp: one host this tool serves has a
/// wall clock that steps forward by about 25 seconds every few seconds, and the steps reach file
/// modification times, so a file written after a marker can carry a stamp from before it. Equality
/// of content carries the same distortion on both sides and a clock cannot bend it.
/// </param>
/// <param name="Executable">
/// Whether it is a file that can be run, as the side that holds it says; <see langword="null"/> where that side keeps no such
/// thing with a file - Windows, or a file system git found to keep no execute bit (<see cref="Git.IGitClient.TrustsExecutableAsync"/>) -
/// so nothing of it is compared there (<see cref="RunsOtherwise"/>).
/// </param>
public sealed record SyncEntry(string Path, long Size, string ContentHash, bool? Executable = null)
{
    /// <summary>
    /// Its length in bytes: none or more, refused below none as it is set (<see cref="SyncServe.FileLength"/>) - a host's
    /// manifest answering one so is one no build of this tool gives, refused as a shape this build cannot read
    /// (<see cref="SyncServe.ReadAnswer{T}"/>) before any plan is made of it.
    /// </summary>
    /// <exception cref="ArgumentException">It is below none.</exception>
    public long Size { get; } = SyncServe.FileLength(Size);

    /// <summary>What the file holds, as everything that compares files compares it.</summary>
    /// <remarks>
    /// Never written out: it is <see cref="Size"/> and <see cref="ContentHash"/> again, and an entry crosses to and
    /// from every host in a manifest.
    /// </remarks>
    [JsonIgnore]
    public FileContent Identity => new(Size, ContentHash);

    /// <summary>
    /// Whether two sides hold a file otherwise in whether it can be run: both say, and say otherwise. A side that keeps no such
    /// thing (<see cref="Executable"/>) differs from none, so a copy that cannot be mended is never one that differs for good.
    /// The one rule of it, for a sync's plan and its confirming, and for what a carry finds standing.
    /// </summary>
    /// <param name="one">What the one side says.</param>
    /// <param name="other">What the other says.</param>
    public static bool RunsOtherwise(bool? one, bool? other) => one is { } first && other is { } second && first != second;
}

/// <summary>The content of a tree, as the identity sync compares and confirms.</summary>
/// <param name="Root">The tree this manifest describes.</param>
/// <param name="Entries">Every transferable file, keyed by relative path.</param>
public sealed record SyncManifest(string Root, IReadOnlyDictionary<string, SyncEntry> Entries)
{
    /// <summary>This manifest with what <paramref name="executable"/> answers of each file in place of whether it says the file can be run.</summary>
    /// <param name="executable">Whether an entry's file can be run, or null where nothing says.</param>
    public SyncManifest Running(Func<SyncEntry, bool?> executable)
    {
        ArgumentNullException.ThrowIfNull(executable);

        return this with
        {
            Entries = Entries.ToDictionary(entry => entry.Key, entry => entry.Value with { Executable = executable(entry.Value) }, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// Every link the walk refused to follow, by relative path. Not content, and never compared with
    /// anything: a link is neither transferred nor deleted. Recorded because a reader deciding
    /// whether to let this tool take a directory over cannot see them any other way — a link is in
    /// no entry, so a file written at its name replaces it and is reported as an ordinary write,
    /// and a directory behind one hides everything under it from the list entirely.
    /// </summary>
    public IReadOnlyList<string> Links { get; init; } = [];

    /// <summary>
    /// Every directory the walk went into, below the root, that holds a <c>.git</c> of its own - a submodule's work tree, or
    /// another repository's - by relative path: whose index records its files, where git goes by that
    /// (<see cref="Git.IGitClient.RecordedExecutableAsync"/>) - or, read of a copy, where a repository stands that was a
    /// submodule's the tree may have no longer.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> Repositories { get; init; } = [];

    /// <summary>
    /// The directories of the tree's submodules, which a copy keeps whether they hold a file the sync carries or none: one
    /// not checked out is an empty directory, and git reads one not there as a submodule deleted. Set of a tree alone, and
    /// never written out.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> Kept { get; init; } = [];

    /// <summary>
    /// Every directory the walk went into that holds nothing at all - no file, no directory, no link - by relative path, in
    /// order. Not content: a manifest holds files, and a directory holding nothing is no file. Read of a copy because a
    /// directory that holds no file at any depth is one each of these is at the bottom of, and two things leave one, which
    /// no file the copy's manifest names would ever point the next sync at: a removal of the sync's own that was refused or
    /// cut off part way - between a kind change's removals and its write, or of a directory the deletions emptied - and
    /// anything else that made a directory in the copy and put nothing in it, a leg's work among them - where the tree has
    /// a file, or anywhere else. The plan removes each (<see cref="SyncPlan.Cleared"/>, <see cref="SyncPlan.Emptied"/>):
    /// each removed from the bottom up takes every one above it that it leaves holding nothing.
    /// </summary>
    public IReadOnlyList<string> Hollow { get; init; } = [];

    /// <summary>
    /// Every directory the walk went into, below the root, that holds no directory it went into and no file, link or
    /// directory it names, though it holds something: what it holds the reading withholds (<c>sync.neverTransfer</c>), by
    /// relative path, in order. Not content. Read of a copy for its spelling alone: every directory the walk went into is on
    /// the way to a file, a link or a hollow directory it names, or is one of these, so a plan on a copy that finds names
    /// in any case knows how the copy spells each (<see cref="SyncPlan.Respelt"/>) - one holding only what is withheld
    /// included, which a write of the tree's below it would otherwise land in under the copy's spelling.
    /// </summary>
    public IReadOnlyList<string> Withholding { get; init; } = [];

    /// <summary>
    /// Whether the file system the tree is on finds a name in any case where its root is - Windows', and macOS's by
    /// default - asked of that file system by the side that holds the tree, as it is read (<see cref="PathCase.Nearest"/>,
    /// the one owner of how names compare). Two names a plan compares as places of the copy compare so
    /// (<see cref="SyncPlan.Between"/>): a file of the copy in another case than the source's is the place the source's
    /// file is written to, and is removed before it.
    /// </summary>
    public bool NamesIgnoreCase { get; init; }

    /// <summary>
    /// The names the copy's file system takes for another though the two differ in more than case, each with that other
    /// (<see cref="NamesTaken"/>): asked of it by the sync, of the names of the tree and of this copy that could be one, before
    /// it plans by them; none where none could. Never written out: what a side holds says nothing of the other's names.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string> Taken { get; init; } = NamesTaken.None;

    /// <summary>
    /// How two names of this copy compare as its file system finds them (<see cref="NamesIgnoreCase"/>, <see cref="Taken"/>):
    /// the one owner every place of the plan that compares the copy's names reads - the deletions, the copy's links and its
    /// spellings (<see cref="SyncPlan.Between"/>). Never written out: it is those two read.
    /// </summary>
    [JsonIgnore]
    public StringComparer Names => NamesTaken.Comparer(NamesIgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal, Taken);

    /// <summary>
    /// The root the files of the tree's <see cref="Repository.HarnessLayout.DirectoryName"/> this manifest lists are read
    /// from, where they are not <see cref="Root"/>'s: a leg tool's run's commit of them, as its copy in the run's own place
    /// holds it (<see cref="Overlaid"/>); <see langword="null"/> where every file is read from <see cref="Root"/>. Never written out:
    /// what is carried is read on this machine alone.
    /// </summary>
    [JsonIgnore]
    public string? HarnessFrom { get; init; }

    /// <summary>The root the file <paramref name="path"/> lists is read from: <see cref="HarnessFrom"/> for one it gives, else <see cref="Root"/>.</summary>
    /// <param name="path">A path this manifest lists, relative, with forward separators.</param>
    public string RootOf(string path)
        => HarnessFrom is { } from && HarnessDirectorySync.IsAt(path, Repository.HarnessLayout.DirectoryName) ? from : Root;

    /// <summary>
    /// This manifest with the files of the tree's <see cref="Repository.HarnessLayout.DirectoryName"/> that
    /// <paramref name="harness"/> lists in place of its own, each read from <paramref name="harness"/>'s root
    /// (<see cref="HarnessFrom"/>): a copy given a leg tool's run's commit of the directory, the rest of the tree as it is.
    /// </summary>
    /// <param name="harness">The commit's directory, written out, as a manifest of the same reading reads it.</param>
    public SyncManifest Overlaid(SyncManifest harness)
    {
        ArgumentNullException.ThrowIfNull(harness);

        bool Of(string path) => HarnessDirectorySync.IsAt(path, Repository.HarnessLayout.DirectoryName);

        return new SyncManifest(
            Root,
            Entries.Where(entry => !Of(entry.Key)).Concat(harness.Entries.Where(entry => Of(entry.Key))).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal))
        {
            Links = [.. Links.Where(link => !Of(link)), .. harness.Links.Where(Of)],
            Hollow = [.. Hollow.Where(directory => !Of(directory)), .. harness.Hollow.Where(Of)],
            Withholding = [.. Withholding.Where(directory => !Of(directory)), .. harness.Withholding.Where(Of)],
            NamesIgnoreCase = NamesIgnoreCase,
            Kept = Kept,
            HarnessFrom = harness.Root,
        };
    }

    /// <summary>An empty manifest, for a destination that does not exist yet.</summary>
    /// <param name="root">The tree the manifest would describe.</param>
    public static SyncManifest Empty(string root)
        => new(root, new Dictionary<string, SyncEntry>(StringComparer.Ordinal));

    /// <summary>
    /// An empty manifest of a copy that is not there yet, whose names will compare as <paramref name="namesIgnoreCase"/>
    /// says the file system it is to be made on finds them (<see cref="SyncInspectAnswer.NamesIgnoreCase"/>): a plan made
    /// against it compares the tree's names as the copy will, before anything of it is written.
    /// </summary>
    /// <param name="root">The copy's root, not there yet.</param>
    /// <param name="namesIgnoreCase">Whether the file system where it is to be made finds a name in any case.</param>
    public static SyncManifest Uncreated(string root, bool namesIgnoreCase) => Empty(root) with { NamesIgnoreCase = namesIgnoreCase };

    /// <summary>The paths in this manifest, in a stable order.</summary>
    public IEnumerable<string> Paths => Entries.Keys.OrderBy(path => path, StringComparer.Ordinal);

    /// <summary>
    /// This manifest less every file and link <paramref name="isWithheld"/> withholds: the reading as a sync that withholds
    /// more than the reading did carries it.
    /// </summary>
    /// <param name="isWithheld">Decides whether a relative path is withheld, as for <see cref="IManifestBuilder.BuildAsync"/>.</param>
    public SyncManifest Without(Func<string, bool> isWithheld)
    {
        ArgumentNullException.ThrowIfNull(isWithheld);

        return new SyncManifest(
            Root,
            Entries.Where(entry => !isWithheld(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal))
        {
            Links = [.. Links.Where(link => !isWithheld(link))],
            Hollow = [.. Hollow.Where(directory => !isWithheld(directory))],
            Withholding = [.. Withholding.Where(directory => !isWithheld(directory))],
            NamesIgnoreCase = NamesIgnoreCase,
            Taken = Taken,
            HarnessFrom = HarnessFrom,
        };
    }
}

/// <summary>
/// What a manifest's walk looks for beside the files it reads, as it reads them (<see cref="IManifestBuilder"/>): what
/// it meets, told as it meets it, and the withheld directories it goes into only for that - so a tree read for its
/// manifest is not read again for what its names say.
/// </summary>
public interface IManifestLook
{
    /// <summary>
    /// Whether the walk goes into the directory at <paramref name="relativePath"/>, which the manifest withholds: its files
    /// are met, and none is read into the manifest. Never asked of a link, which is never gone into.
    /// </summary>
    /// <param name="relativePath">The directory, relative to the root, with forward separators.</param>
    bool Enters(string relativePath);

    /// <summary>Told each file and directory the walk meets in a directory it goes into, withheld or not.</summary>
    /// <param name="relativePath">What it met, relative to the root, with forward separators.</param>
    void Met(string relativePath);
}

/// <summary>Builds a manifest of a tree.</summary>
public interface IManifestBuilder
{
    /// <summary>Reads every transferable file under <paramref name="root"/> and hashes its content.</summary>
    /// <param name="root">The tree root.</param>
    /// <param name="isWithheld">
    /// Decides whether a relative path is withheld. Consulted on directories as well as files, so a
    /// withheld directory is never walked: walking a build tree to discard it costs the whole tree.
    /// </param>
    /// <param name="look">What the walk looks for as it reads, and where else it goes for it; <see langword="null"/> where nothing.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <exception cref="HarnessException">
    /// A file or a directory listed could not be read, named with why (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    Task<SyncManifest> BuildAsync(
        string root,
        Func<string, bool> isWithheld,
        IManifestLook? look = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the tree as <see cref="BuildAsync"/> does, then looks at it once more, without hashing: the same files, each
    /// standing as it did as it was hashed - or refuses the reading, naming the first path that moved.
    /// </summary>
    /// <param name="root">The tree root.</param>
    /// <param name="isWithheld">Decides whether a relative path is withheld, as for <see cref="BuildAsync"/>.</param>
    /// <param name="look">What the first walk looks for as it reads, as for <see cref="BuildAsync"/>.</param>
    /// <param name="cancellationToken">Stops the walks.</param>
    /// <exception cref="HarnessException">
    /// A file was written after it was hashed, one appeared, or one went, before the second look reached it: the tree
    /// changed while it was read (<see cref="LegExit.InputsMoved"/>). Or a file or a directory is there and could not be
    /// read, named with why (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    /// <remarks>
    /// One pass reads each file once, at its own moment, so a write that begins and ends while the tree is read gives a
    /// manifest holding some files as they were before it and some as after - a tree that never existed. Every hash
    /// precedes every second look, so a reading that passes is the tree as it stood the instant the hashing ended. How
    /// each file stood is taken before its bytes are hashed: taken after, a write in between would be recorded as how
    /// the file stood, beside a hash of what it held before.
    /// </remarks>
    Task<SyncManifest> BuildSettledAsync(
        string root,
        Func<string, bool> isWithheld,
        IManifestLook? look = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the files <paramref name="files"/> names under <paramref name="root"/>, and no other, as
    /// <see cref="BuildSettledAsync"/> reads a tree's: each one <paramref name="isWithheld"/> withholds left out, one that
    /// is a link, or reached through one, listed among the links and never read, and every hash confirmed by a second look
    /// at each file, reading no byte. What a directory written from a list holds of it - never what else the directory
    /// holds by then, which nothing listed. Linear in the files listed.
    /// </summary>
    /// <param name="root">The directory the files are named from.</param>
    /// <param name="files">Each file, by its name from <paramref name="root"/> with forward separators.</param>
    /// <param name="isWithheld">
    /// Decides whether a relative path is withheld, as for <see cref="BuildAsync"/>, asked of each file listed: a file below
    /// a directory it withholds, withheld by it (<see cref="Repository.PathPatterns.Matches"/>, <see cref="HarnessDirectorySync.Withholds"/>).
    /// </param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// A file listed was not there as it was opened, or was written, or went, after it was hashed and before the second look
    /// reached it (<see cref="LegExit.InputsMoved"/>). Or a file is there and could not be read, named with why
    /// (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    Task<SyncManifest> BuildListedAsync(
        string root,
        IEnumerable<string> files,
        Func<string, bool> isWithheld,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IManifestBuilder"/>
public sealed class ManifestBuilder(IFileSystem fileSystem, IHostPlatform platform) : IManifestBuilder
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;

    /// <summary>
    /// Whether the file system finds a name in any case where <paramref name="root"/> is - or, where it is not there yet,
    /// where it is to be made: asked of its nearest directory that is (<see cref="PathCase.Nearest"/>, the one owner of how
    /// names compare). How a copy's names compare where none of it is read (<see cref="SyncInspectAnswer.NamesIgnoreCase"/>);
    /// a manifest's (<see cref="SyncManifest.NamesIgnoreCase"/>) is asked the same way of its root by the names its walk
    /// listed there (<see cref="PathCase.InListed"/>), so the widest root is listed once.
    /// </summary>
    /// <param name="fileSystem">The file system the copy is, or is to be, on.</param>
    /// <param name="root">The copy's root, whole.</param>
    internal static bool FindsNamesInAnyCase(IFileSystem fileSystem, string root)
        => PathCase.ComparisonOf(PathCase.Nearest(fileSystem, root)) == StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Turns an absolute path into the form a manifest keys by: relative to the root, with forward
    /// separators - the one owner of a key a path of this system makes, which every path a sync keys or names
    /// reads through.
    /// </summary>
    /// <param name="root">The tree root.</param>
    /// <param name="path">A path inside it.</param>
    /// <remarks>
    /// Forward separators on every platform, because the two sides of a sync frequently do not agree
    /// about separators: a Windows machine syncing to a WSL distribution would otherwise find no
    /// path in common and rewrite the whole tree on every run. Only this system's separators are
    /// turned (<see cref="PathContainment.Forward"/>): on Linux and macOS a '\' is a character a name
    /// may hold, so 'a\b' is one name there, planned, written, removed and said as one.
    /// </remarks>
    public static string Relative(string root, string path)
        => PathContainment.Forward(System.IO.Path.GetRelativePath(root, path));

    /// <inheritdoc/>
    public async Task<SyncManifest> BuildAsync(
        string root,
        Func<string, bool> isWithheld,
        IManifestLook? look = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isWithheld);

        return (await WalkedAsync(
            root,
            settled: false,
            reached => ReadAsync(root, isWithheld, look, standings: null, reached, cancellationToken)).ConfigureAwait(false)).Manifest;
    }

    /// <inheritdoc/>
    public Task<SyncManifest> BuildSettledAsync(
        string root,
        Func<string, bool> isWithheld,
        IManifestLook? look = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isWithheld);

        return WalkedAsync(root, settled: true, reached => SettledAsync(root, isWithheld, look, reached, cancellationToken));
    }

    /// <summary>The reading <see cref="BuildSettledAsync"/> answers, its two walks saying in <paramref name="reached"/> where they are.</summary>
    private async Task<SyncManifest> SettledAsync(string root, Func<string, bool> isWithheld, IManifestLook? look, Reached reached, CancellationToken cancellationToken)
    {
        var standings = new Dictionary<string, FileStanding?>(StringComparer.Ordinal);
        var (manifest, links) = await ReadAsync(root, isWithheld, look, standings, reached, cancellationToken).ConfigureAwait(false);

        // Every hash is taken by now. The second look lists the tree again and looks at each file, reading no byte.
        var now = new Dictionary<string, FileStanding?>(StringComparer.Ordinal);

        if (_fileSystem.IsDirectoryOrUnlooked(root))
        {
            Look(root, isWithheld, links, now, reached, cancellationToken);
        }

        var moved = manifest.Entries.Keys
            .Select(path => (Path: path, What: Moved(standings[path], now.TryGetValue(path, out var stands) ? stands : null)))
            .Concat(now.Keys.Where(path => !manifest.Entries.ContainsKey(path)).Select(path => (Path: path, What: (string?)"appeared")));

        return Settled(root, manifest, moved);
    }

    /// <inheritdoc/>
    public Task<SyncManifest> BuildListedAsync(
        string root,
        IEnumerable<string> files,
        Func<string, bool> isWithheld,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(isWithheld);

        return WalkedAsync(root, settled: true, reached => ListedAsync(root, files, isWithheld, reached, cancellationToken));
    }

    /// <summary>The reading <see cref="BuildListedAsync"/> answers, its two looks at each file saying in <paramref name="reached"/> which they are at.</summary>
    private async Task<SyncManifest> ListedAsync(string root, IEnumerable<string> files, Func<string, bool> isWithheld, Reached reached, CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, SyncEntry>(StringComparer.Ordinal);
        var standings = new Dictionary<string, FileStanding?>(StringComparer.Ordinal);
        var links = new List<string>();

        foreach (var relative in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Work.Step();

            if (isWithheld(relative))
            {
                continue;
            }

            var file = reached.Path = At(root, relative);

            // Never followed, as the walk follows none: a link listed, or one a directory on its way became, is no file
            // the directory holds by its name.
            if (IsLink(file))
            {
                links.Add(relative);
                continue;
            }

            standings[relative] = _fileSystem.StandingOf(file);
            entries[relative] = await DescribeAsync(relative, file, cancellationToken).ConfigureAwait(false);
        }

        links.Sort(StringComparer.Ordinal);

        // Every hash is taken by now: each file looked at once more, reading no byte.
        var moved = entries.Keys.Select(path => (Path: path, What: Moved(standings[path], _fileSystem.StandingOf(reached.Path = At(root, path)))));

        return Settled(root, new SyncManifest(root, entries) { Links = links }, moved);

        // The file a name with forward separators names under the root, in this system's separators.
        static string At(string root, string relative)
            => System.IO.Path.Join(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// <paramref name="manifest"/>, where nothing of <paramref name="moved"/> moved: else the refusal naming the first path,
    /// in order, that did.
    /// </summary>
    /// <exception cref="HarnessException">A file moved while it was read (<see cref="LegExit.InputsMoved"/>).</exception>
    private static SyncManifest Settled(string root, SyncManifest manifest, IEnumerable<(string Path, string? What)> moved)
    {
        // The least by its path, in one pass: none where nothing moved.
        var first = moved
            .Where(change => change.What is not null)
            .Select(change => ((string Path, string What)?)(change.Path, change.What!))
            .MinBy(change => change!.Value.Path, StringComparer.Ordinal);

        return first is not { } moving ? manifest : throw SyncRefusals.MovedAsRead(root, moving.Path, moving.What);
    }

    /// <summary>What is said of a file a reading listed, or hashed, that is not there any more.</summary>
    private const string Went = "went";

    /// <summary>Where a walk of a tree is: the file or the directory it last asked the system of, which a failure of it is said by.</summary>
    private sealed class Reached(string root)
    {
        /// <summary>The path, the tree's root until the walk goes on.</summary>
        public string Path { get; set; } = root;
    }

    /// <summary>
    /// What <paramref name="walk"/> reads of <paramref name="root"/>, with what the system ended a read of it by said as
    /// what it is, naming where the walk was: something listed and gone when it was opened is a tree that moved, where the
    /// reading is one that says the tree stood still (<paramref name="settled"/>) - and what is there and could not be
    /// read, or what a copy no longer holds as it is read, is a reading nobody can take (<see cref="SyncRefusals.Unread"/>).
    /// Raised as it came, either read as a defect in this tool, and gave a leg <c>poisoned</c>.
    /// </summary>
    /// <typeparam name="T">What the walk reads.</typeparam>
    /// <param name="root">The tree.</param>
    /// <param name="settled">Whether the reading answers for the tree having stood still.</param>
    /// <param name="walk">Reads it, saying where it is as it goes.</param>
    private static async Task<T> WalkedAsync<T>(string root, bool settled, Func<Reached, Task<T>> walk)
    {
        var reached = new Reached(root);

        try
        {
            return await walk(reached).ConfigureAwait(false);
        }
        catch (Exception ex) when (settled && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw At() is { } path ? SyncRefusals.MovedAsRead(root, path, Went, ex) : SyncRefusals.Gone(root, ex);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread(At() is { } path ? $"'{ReportText.Printable(path)}' could not be read in '{root}'" : $"'{root}' could not be read", ex);
        }

        // Where the walk was, relative to the tree; null for the tree itself.
        string? At() => Relative(root, reached.Path) is var path && path != "." ? path : null;
    }

    /// <summary>
    /// What became of a file hashed, by how it stood then and how it stands now; nothing where it stands as it did.
    /// </summary>
    private static string? Moved(FileStanding? was, FileStanding? now)
        => now is null ? Went : was is not null && was.StandsAs(now) ? null : "was written";

    /// <summary>
    /// The first walk: every file's entry, and where <paramref name="standings"/> is given, how each stood as it was
    /// about to be hashed. <paramref name="reached"/> is told where it is, before each look at the tree.
    /// </summary>
    private async Task<(SyncManifest Manifest, HashSet<string> Links)> ReadAsync(
        string root,
        Func<string, bool> isWithheld,
        IManifestLook? look,
        Dictionary<string, FileStanding?>? standings,
        Reached reached,
        CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, SyncEntry>(StringComparer.Ordinal);

        if (!_fileSystem.IsDirectoryOrUnlooked(root))
        {
            return (SyncManifest.Empty(root), []);
        }

        var links = new List<string>();
        var hollow = new List<string>();
        var withholding = new List<string>();
        var repositories = new List<string>();

        // The directories the manifest reads in which it named a file or a link: one holding none of these, no directory it
        // goes into and something withheld is withholding.
        var naming = new HashSet<string>(StringComparer.Ordinal);

        // The directories below the root the manifest reads that were listed holding no file: each one whose listing of
        // directories then holds none is hollow. Every directory's files are listed before its directories are.
        var fileless = new HashSet<string>(StringComparer.Ordinal);

        // What the root holds, by name, as the walk lists it - its directories, then its files - for how the copy's names
        // compare to be asked by (PathCase.InListed), never by a listing of the root again.
        var rootDirectories = new List<string>();
        var rootFiles = new List<string>();

        // Each directory once, on the walk's own stack (Walk.Visit): a tree thousands of directories deep is read as a
        // shallow one is, and no depth of it reaches past this thread's stack. A directory gone into only for what the
        // look asks reads nothing into the manifest, and nor does any below it.
        foreach (var directory in Walk.Visit([new Walked(root, ForTheLook: false)], directory => directory.Path, Children, comparer: StringComparer.Ordinal))
        {
            reached.Path = directory.Path;

            // Listed whole before any is looked at, as everywhere here: a listing the system ends part way is the
            // directory's failure, and never said of the file listed before it.
            var files = _fileSystem.EnumerateFiles(directory.Path, recursive: false).ToList();

            if (string.Equals(directory.Path, root, StringComparison.Ordinal))
            {
                rootFiles.AddRange(files.Select(System.IO.Path.GetFileName).OfType<string>());
            }
            else if (files.Count == 0 && !directory.ForTheLook)
            {
                fileless.Add(directory.Path);
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                reached.Path = file;

                var relative = Relative(root, file);

                look?.Met(relative);
                Repository(directory, relative);

                if (directory.ForTheLook || isWithheld(relative))
                {
                    continue;
                }

                naming.Add(directory.Path);

                // A link is not followed, for a file as much as for a directory. Opening one reads
                // whatever it points at, so a link committed to the repository and aimed outside it
                // would have its target's bytes hashed here and written to another machine under the
                // link's own name — the repository's content deciding what leaves this machine.
                if (IsLink(file))
                {
                    links.Add(relative);
                    continue;
                }

                // Before its bytes: a write between the hash and the look would otherwise be recorded as how it stood.
                if (standings is not null)
                {
                    standings[relative] = _fileSystem.StandingOf(file);
                }

                entries[relative] = await DescribeAsync(relative, file, cancellationToken).ConfigureAwait(false);
            }
        }

        links.Sort(StringComparer.Ordinal);
        hollow.Sort(StringComparer.Ordinal);
        withholding.Sort(StringComparer.Ordinal);
        repositories.Sort(StringComparer.Ordinal);

        // How the copy's names compare, asked of the file system the tree is on where its root is, by the side that holds it -
        // by the names the walk listed the root holding.
        var namesIgnoreCase = PathCase.ComparisonOf(PathCase.InListed(_fileSystem, System.IO.Path.GetFullPath(root), [.. rootDirectories, .. rootFiles]))
            == StringComparison.OrdinalIgnoreCase;

        return (
            new SyncManifest(root, entries) { Links = links, Hollow = hollow, Withholding = withholding, NamesIgnoreCase = namesIgnoreCase, Repositories = repositories },
            new HashSet<string>(links, StringComparer.Ordinal));

        // Told each entry of a directory: one named .git makes the directory, below the root, a repository's work tree.
        void Repository(Walked directory, string relative)
        {
            if (!directory.ForTheLook && relative.EndsWith("/" + GitFile.Name, StringComparison.Ordinal))
            {
                repositories.Add(relative[..^(GitFile.Name.Length + 1)]);
            }
        }

        // The directories the walk goes into below one, each met as it is listed: those the manifest reads, and those it
        // withholds that the look goes into. A directory link is never gone into - inside the tree it would lead the walk
        // round, and one that leaves the tree would put files outside it into the manifest - and is recorded where the
        // manifest reads its directory.
        List<Walked> Children(Walked directory)
        {
            var children = new List<Walked>();

            reached.Path = directory.Path;

            var listed = _fileSystem.EnumerateDirectories(directory.Path).ToList();

            if (string.Equals(directory.Path, root, StringComparison.Ordinal))
            {
                rootDirectories.AddRange(listed.Select(System.IO.Path.GetFileName).OfType<string>());
            }

            // Holding no file, no directory and no link: hollow.
            if (listed.Count == 0 && fileless.Contains(directory.Path))
            {
                hollow.Add(Relative(root, directory.Path));
            }

            foreach (var child in listed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                reached.Path = child;

                var relative = Relative(root, child);
                look?.Met(relative);
                Repository(directory, relative);

                var withheld = directory.ForTheLook || isWithheld(relative);

                if (withheld && look?.Enters(relative) != true)
                {
                    continue;
                }

                if (IsLink(child))
                {
                    if (!withheld)
                    {
                        links.Add(relative);
                        naming.Add(directory.Path);
                    }

                    continue;
                }

                children.Add(new Walked(child, withheld));
            }

            // Read, not the root, neither hollow nor naming anything, and going into no directory it reads: what it holds is
            // all withheld, and its spelling is carried by this list alone.
            if (!directory.ForTheLook
                && listed.Count + (fileless.Contains(directory.Path) ? 0 : 1) > 0
                && !string.Equals(directory.Path, root, StringComparison.Ordinal)
                && !naming.Contains(directory.Path)
                && children.TrueForAll(child => child.ForTheLook))
            {
                withholding.Add(Relative(root, directory.Path));
            }

            return children;
        }
    }

    /// <summary>
    /// The second walk of <see cref="BuildSettledAsync"/>: each file the first walk would read, by how it stands now, each
    /// directory once on the walk's own stack. A path the first found to be a link is passed over by name, and a directory
    /// is asked again whether it is one: one that became a link is not followed, and the files below it read as gone.
    /// <paramref name="reached"/> is told where it is, as the first walk tells it.
    /// </summary>
    private void Look(
        string root,
        Func<string, bool> isWithheld,
        HashSet<string> links,
        Dictionary<string, FileStanding?> now,
        Reached reached,
        CancellationToken cancellationToken)
    {
        foreach (var directory in Walk.Visit([root], directory => directory, Children, comparer: StringComparer.Ordinal))
        {
            reached.Path = directory;

            foreach (var file in _fileSystem.EnumerateFiles(directory, recursive: false).ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                reached.Path = file;

                var relative = Relative(root, file);

                if (!isWithheld(relative) && !links.Contains(relative))
                {
                    now[relative] = _fileSystem.StandingOf(file);
                }
            }
        }

        List<string> Children(string directory)
        {
            reached.Path = directory;

            return [.. _fileSystem.EnumerateDirectories(directory).ToList().Where(child =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                reached.Path = child;

                var relative = Relative(root, child);

                return !isWithheld(relative) && !links.Contains(relative) && !IsLink(child);
            })];
        }
    }

    /// <summary>A directory the first walk goes into, and whether only for what its look asks, the manifest withholding it.</summary>
    /// <param name="Path">The directory.</param>
    /// <param name="ForTheLook">Whether it is gone into only for the look, so none of its files is read into the manifest.</param>
    private readonly record struct Walked(string Path, bool ForTheLook);

    private async Task<SyncEntry> DescribeAsync(string relative, string file, CancellationToken cancellationToken)
    {
        var stream = _fileSystem.OpenRead(file);

        await using (stream.ConfigureAwait(false))
        {
            var content = await FileContentHash.OfStreamAsync(stream, cancellationToken).ConfigureAwait(false);

            // By the handle its bytes were read by: nothing more is opened or looked at for it.
            return new SyncEntry(relative, stream.Length, content, UnfollowedFiles.ExecutableOf(stream));
        }
    }

    /// <summary>
    /// Whether <paramref name="path"/> reaches somewhere other than itself, so that reading or
    /// walking it would act on something the tree does not contain.
    /// </summary>
    /// <remarks>
    /// Asked of a file as well as a directory. Every link along the path is followed and the answer
    /// compared with the path as spelled, so a link whose target happens to sit inside the tree is
    /// still not transferred: what would arrive on the other machine is a copy of the target under
    /// the link's name, which is not what the source holds.
    /// </remarks>
    private bool IsLink(string path) => LinkPaths.IsLink(_fileSystem, path, _platform.PathComparison);
}
