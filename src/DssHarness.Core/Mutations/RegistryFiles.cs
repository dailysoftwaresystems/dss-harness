using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Mutations;

/// <summary>
/// The files of a tree as a registry's validation reads them: the texts and sites its rows cite, and the text
/// directory's listing. A view, so a registry's text can be judged by the tree as it stands or by the tree as a command
/// is about to leave it, and by one validation either way.
/// </summary>
/// <remarks>
/// A path is relative to the tree's root, with forward separators, as a row spells it.
/// </remarks>
public interface IRegistryFiles
{
    /// <summary>How the tree's own file system compares the names of its files (<see cref="PathCase.In"/>).</summary>
    StringComparer Names { get; }

    /// <summary>Whether <paramref name="path"/> is a file of the tree.</summary>
    /// <param name="path">The path, relative to the root.</param>
    bool Exists(string path);

    /// <summary>The bytes <paramref name="path"/> holds.</summary>
    /// <param name="path">The path, relative to the root.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">The file could not be read, as any file that cannot be read fails.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is not this user's to read.</exception>
    Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>Whether a sync withholds <paramref name="path"/> from every copy of the tree, so no worker would hold it.</summary>
    /// <param name="path">The path, relative to the root.</param>
    bool IsWithheld(string path);

    /// <summary>
    /// The files directly in <paramref name="textDirectory"/> that a copy of the tree holds, as the cover check reads
    /// them, or <see langword="null"/> where no text directory is configured.
    /// </summary>
    /// <param name="textDirectory">The configured text directory, relative to the root, or <see langword="null"/>.</param>
    /// <exception cref="HarnessException">
    /// The directory is there and the disk would not list it - another program's hold, a right this account lacks: a file
    /// failure the harness met (<see cref="HarnessExit.FileFailed"/>, through <see cref="KnownCauses.UnplacedInOtherWords"/>),
    /// as a cited text the disk would not give is, never a problem of the registry's.
    /// </exception>
    TextDirectoryListing? List(string? textDirectory);
}

/// <summary>A tree as it stands: its files as its file system holds them, and what a sync of it withholds.</summary>
/// <remarks>
/// Made one way, by <see cref="OfAsync"/>, which asks what a sync withholds in that tree - by the rules its
/// configuration names and by git's, which only the tree itself says - once. So whoever reads a registry in a tree, or
/// is about to write one into it, asks "withheld" the same way, of that tree.
/// </remarks>
public sealed class TreeRegistryFiles : IRegistryFiles
{
    private readonly IFileSystem _fileSystem;
    private readonly string _root;
    private readonly SyncExclusions _carried;
    private StringComparer? _names;

    private TreeRegistryFiles(IFileSystem fileSystem, string root, SyncExclusions carried)
    {
        _fileSystem = fileSystem;
        _root = root;
        _carried = carried;
    }

    /// <inheritdoc/>
    public StringComparer Names => _names ??= PathCase.In(_fileSystem, _root);

    /// <summary>The view of <paramref name="tree"/> as it stands.</summary>
    /// <param name="sync">Says what a sync of the tree withholds from every copy of it.</param>
    /// <param name="fileSystem">Reads the tree.</param>
    /// <param name="tree">The tree, and the configuration a sync of it decides by.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="Results.HarnessException">git could not be asked what it ignores in the tree.</exception>
    public static async Task<TreeRegistryFiles> OfAsync(ISyncService sync, IFileSystem fileSystem, HarnessContext tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(tree);

        return new TreeRegistryFiles(fileSystem, tree.Layout.RepositoryRoot, await sync.ExclusionsAsync(tree, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Where <paramref name="relative"/>, as a row cites it - its names parted by <c>/</c> - is in <paramref name="root"/>.</summary>
    internal static string In(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Where <paramref name="configured"/> - <c>mutations.registry</c> or <c>mutations.textDirectory</c> as <c>config.json</c>
    /// writes it - is in <paramref name="root"/>: read with either slash parting its names (<see cref="PathPatterns.Normalize"/>),
    /// as its check at load reads it, so a registry written <c>plans\arms.md</c> is the file <c>plans/arms.md</c> on every
    /// system, the one the load held to the tree and git is asked about.
    /// </summary>
    /// <param name="root">The tree, whole.</param>
    /// <param name="configured">The path, as the configuration writes it.</param>
    internal static string Configured(string root, string configured) => In(root, PathPatterns.Normalize(configured));

    /// <inheritdoc/>
    public bool Exists(string path) => _fileSystem.IsFileOrUnlooked(In(_root, path));

    /// <inheritdoc/>
    /// <remarks>Read whole, as a sweep reads the texts its registry cites - each is a few lines - and stopped by the token.</remarks>
    public Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken) => _fileSystem.ReadAllBytesAsync(In(_root, path), cancellationToken);

    /// <inheritdoc/>
    public bool IsWithheld(string path) => _carried.IsWithheldFromTransfer(path);

    /// <inheritdoc/>
    /// <remarks>
    /// A file a sync withholds - what git ignores, as a desktop's or an editor's leftover is, or what the configuration
    /// keeps from a sync - is counted and left out: no worker holds it, so it is no text anybody could drive.
    /// </remarks>
    public TextDirectoryListing? List(string? textDirectory)
    {
        if (textDirectory is null)
        {
            return null;
        }

        var directory = Configured(_root, textDirectory);
        var named = PathPatterns.Normalize(textDirectory);

        // A directory that could not be looked at is never taken for none: raised, as one that could not be listed is - a
        // path that leads nowhere, the registry's to put right (12).
        if (!_fileSystem.IsDirectory(directory, out var unlooked))
        {
            return unlooked is null
                ? new TextDirectoryListing(named, null)
                : throw KnownCauses.Unwalked(unlooked, HarnessExit.ConfigInvalid, why => $"the text directory '{named}' could not be looked at, so whether every text in it is cited cannot be read: {why}");
        }

        try
        {
            var carried = _fileSystem.EnumerateFiles(directory, recursive: false)
                .Select(Path.GetFileName)
                .OfType<string>()
                .ToLookup(name => !IsWithheld(PathPatterns.Normalize(named + "/" + name)));

            return new TextDirectoryListing(named, [.. carried[true]]) { Withheld = carried[false].Count() };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"the text directory '{named}' could not be listed, so whether every text in it is cited cannot be read: {why}");
        }
    }
}

/// <summary>
/// A tree with some paths written and some removed: the tree a command is about to leave, before it has written
/// anything.
/// </summary>
/// <remarks>
/// <para>
/// Each written path is given as what reads its new bytes when they are asked for, never as the bytes: a command that
/// writes hundreds of paths has a registry cite a few of them, and some - a blob only git reads - cost a process to
/// read. Nothing of a written path is read until the validation asks for that path, and nothing of it twice: the read
/// begun the first time it is asked for is the answer every time after, each caller waiting with its own token, and a
/// read that failed fails each. Only a read the caller that began it stopped is forgotten, so the next caller reads the
/// path again with its own token.
/// </para>
/// <para>
/// A written path is there, read as written, listed in its directory, and not withheld: it is what the command puts in
/// the tree, whatever stood under that path before. A removed path is not there. Every other path is the tree's. Paths
/// are found as the tree's own file system compares names.
/// </para>
/// </remarks>
public sealed class OverlaidRegistryFiles : IRegistryFiles
{
    private readonly IRegistryFiles _under;
    private readonly Dictionary<string, Func<CancellationToken, Task<byte[]>>?> _written;

    /// <summary>The read of each written path asked for so far, by its path: begun once, and answering each ask after.</summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _read;

    /// <summary>The tree <paramref name="under"/> as it would be with <paramref name="written"/> applied.</summary>
    /// <param name="under">The tree as it stands.</param>
    /// <param name="written">
    /// Each path the command writes, relative to the root, with what reads its new bytes when they are asked for; and
    /// each path it removes, with <see langword="null"/>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Two of the paths are one file as the tree's file system compares names: one file cannot be written twice over.
    /// </exception>
    public OverlaidRegistryFiles(IRegistryFiles under, IReadOnlyDictionary<string, Func<CancellationToken, Task<byte[]>>?> written)
    {
        ArgumentNullException.ThrowIfNull(under);
        ArgumentNullException.ThrowIfNull(written);

        _under = under;
        _written = new Dictionary<string, Func<CancellationToken, Task<byte[]>>?>(written, under.Names);
        _read = new ConcurrentDictionary<string, Lazy<Task<byte[]>>>(under.Names);
    }

    /// <inheritdoc/>
    public StringComparer Names => _under.Names;

    /// <inheritdoc/>
    public bool Exists(string path) => _written.TryGetValue(path, out var read) ? read is not null : _under.Exists(path);

    /// <inheritdoc/>
    public async Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!_written.TryGetValue(path, out var read))
        {
            return await _under.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        }

        if (read is null)
        {
            throw new FileNotFoundException($"'{path}' is removed from the tree.", path);
        }

        while (true)
        {
            // Begun outside any lock, once: a read that throws before it returns is kept as its answer as much as one
            // whose task fails.
            var begun = _read.GetOrAdd(path, _ => new Lazy<Task<byte[]>>(() => read(cancellationToken)));

            try
            {
                return await begun.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (KnownCauses.Stop(ex) && !cancellationToken.IsCancellationRequested)
            {
                // Stopped by the caller that began it, not by this one, which still wants it: that read is forgotten -
                // only if it is still the one kept - and this caller begins its own.
                _read.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]>>>(path, begun));
            }
        }
    }

    /// <inheritdoc/>
    public bool IsWithheld(string path) => !(_written.TryGetValue(path, out var read) && read is not null) && _under.IsWithheld(path);

    /// <inheritdoc/>
    /// <remarks>
    /// The tree's listing, without each file the command removes or writes over and with each it writes directly into
    /// the directory. A directory the tree does not hold is one once a file is written into it; one that could not be
    /// listed raises as the tree's own listing does, since what else it holds cannot be told.
    /// </remarks>
    public TextDirectoryListing? List(string? textDirectory)
    {
        var under = _under.List(textDirectory);

        if (under is null)
        {
            return under;
        }

        var within = under.Directory + "/";
        var changed = _written
            .Where(entry => entry.Key.Length > within.Length && Names.Equals(entry.Key[..within.Length], within) && entry.Key.IndexOf('/', within.Length) < 0)
            .Select(entry => (Path: entry.Key, Name: entry.Key[within.Length..], Written: entry.Value is not null))
            .ToList();
        IReadOnlyList<string> written = [.. changed.Where(entry => entry.Written).Select(entry => entry.Name)];

        if (under.Files is null)
        {
            return written.Count == 0 ? under : new TextDirectoryListing(under.Directory, written);
        }

        var names = new HashSet<string>(changed.Select(entry => entry.Name), Names);

        // A file the tree's listing counted as withheld, which the command writes or removes, is withheld no longer.
        var withheld = changed.Count(entry => _under.Exists(entry.Path) && _under.IsWithheld(PathPatterns.Normalize(entry.Path)));

        return new TextDirectoryListing(under.Directory, [.. under.Files.Where(name => !names.Contains(name)), .. written]) { Withheld = under.Withheld - withheld };
    }
}
