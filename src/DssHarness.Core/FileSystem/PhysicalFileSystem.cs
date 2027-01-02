using System.Globalization;
using System.IO.Enumeration;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.FileSystem;

/// <inheritdoc cref="IFileSystem"/>
/// <param name="filePermissions">How this platform expresses a file's permissions.</param>
/// <param name="told">
/// Told each wait a rename makes while another program holds a file it needs, as it begins and while it lasts; nothing is
/// told where none is given.
/// </param>
public sealed class PhysicalFileSystem(IFilePermissions filePermissions, Action<WaitTold>? told = null) : IFileSystem
{
    /// <summary>Makes a second name for a file (<see cref="CreateNew"/>); <see langword="null"/> for the system's <c>link</c>.</summary>
    private readonly Action<string, string>? _secondName;

    /// <summary>Renames a file replacing nothing (<see cref="CreateNew"/>); <see langword="null"/> for the system's.</summary>
    private readonly Func<string, string, bool>? _renaming;

    /// <summary>
    /// The disk, its second names for a file made by <paramref name="secondName"/> and its renames that replace nothing by
    /// <paramref name="renaming"/>: a file system that refuses them, as exFAT does, stood for where none is at hand.
    /// </summary>
    /// <param name="filePermissions">Sets and reads permissions.</param>
    /// <param name="secondName">Makes a second name for a file, raising as <see cref="UnixFiles.Link"/> does.</param>
    /// <param name="renaming">Renames a file replacing nothing, answering and raising as <see cref="UnixFiles.RenamedReplacingNothing"/> does; <see langword="null"/> for the system's.</param>
    internal PhysicalFileSystem(IFilePermissions filePermissions, Action<string, string> secondName, Func<string, string, bool>? renaming = null)
        : this(filePermissions)
        => (_secondName, _renaming) = (secondName, renaming);

    /// <summary>
    /// The first wait before a refused rename is tried again, doubled each wait after it up to
    /// <see cref="Waits.LooksAgainEvery"/>: a holder of a file just written - a virus scanner, an indexer - mostly lets go in
    /// moments, and one that holds longer is waited for as long as it holds.
    /// </summary>
    internal static readonly TimeSpan FirstReplaceWait = TimeSpan.FromMilliseconds(10);

    private readonly IFilePermissions _filePermissions = filePermissions;
    private readonly Action<WaitTold> _told = told ?? (static _ => { });

    /// <summary>
    /// Writes what a file <see cref="CreateNew"/> makes holds into it - all of it in the file once it answers, since each is
    /// opened with nothing held back (<see cref="Temporary"/>, <see cref="MadeInPlace"/>): the system's own, or what a test
    /// stands in for a disk that fills.
    /// </summary>
    internal Action<FileStream, byte[]> Writing { get; init; } = static (made, contents) => made.Write(contents);

    /// <summary>Asks the system for a file <see cref="CreateNew"/> wrote whole to be on the disk once it answers: its own, or what a test stands in for a disk that will not say so.</summary>
    internal Action<FileStream> Settling { get; init; } = static made => made.Flush(flushToDisk: true);

    /// <summary>
    /// How held directories are acted on, and the name the system gives an open file asked and checked
    /// (<see cref="FinalPathOf"/>, <see cref="FinalPathAt"/>): this system's own, or what a test stands in for it.
    /// </summary>
    internal IHeldNative Native { get; init; } = HeldDirectory.SystemNative;

    /// <summary>Told each directory a measure (<see cref="DirectorySize"/>) is about to list, so a test changes the tree there; <see langword="null"/> for nobody.</summary>
    internal Action<string>? Measuring { get; init; }

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public string ResolveLinks(string path) => LinkPaths.Resolve(path);

    public string ResolveLinks(string path, Action<string, string> followed) => LinkPaths.Resolve(path, followed);

    public OpenedPath Opened(string spelt, string directory) => LinkPaths.Opened(spelt, directory);

    public void CreateDirectory(string path) => Made(path);

    public IDisposable MadeOnce(string place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(place));

        lock (_madeOnce)
        {
            _madeOnce[whole] = _madeOnce.GetValueOrDefault(whole) + 1;
        }

        return new MadeOnceHold(this, whole);
    }

    /// <summary>The places held made once (<see cref="MadeOnce"/>), each with how many holds stand on it.</summary>
    private readonly Dictionary<string, int> _madeOnce = new(PathCase.Comparer);

    /// <summary>
    /// Makes <paramref name="directory"/> and every directory on its way that is not there - the one maker of directories of
    /// this file system, a write's own among them: one at or beneath a place held made once (<see cref="MadeOnce"/>) only
    /// through a handle on that place as it stands (<see cref="Hold"/>), never the place or anything above it, so a place
    /// removed stays removed.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="making">What the directory is made for, which the place's removal names as not made - a whole write's file (<see cref="Beside"/>); null for the directory itself.</param>
    /// <exception cref="PlaceRemovedException">The place held made once it lies at or beneath was removed: nothing was made.</exception>
    /// <exception cref="IOException">
    /// The directory, or one on its way, is being deleted: Windows keeps its name until the last program at it lets go, so
    /// nothing stands there and nothing can be made there until then. Raised as another program's hold
    /// (<see cref="FileHolds.HeldElsewhere"/>), which it is, so whoever waits for one waits for it.
    /// </exception>
    private void Made(string directory, string? making = null)
    {
        if (HeldPlaceOf(directory) is not { } place)
        {
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception met) when (KnownCauses.FileFailure(met) && FileHolds.BeingDeletedOnTheWay(directory))
            {
                throw FileHolds.StillGoing(directory);
            }

            // The runtime takes a name that is listed for a directory that stands, and one being deleted is listed still.
            if (FileHolds.BeingDeleted(directory))
            {
                throw FileHolds.StillGoing(directory);
            }

            return;
        }

        try
        {
            using var held = Hold(place.Place, place.Directory, make: true);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(making ?? directory, met);
            throw;
        }
    }

    /// <summary>
    /// Raises what a file failure (<see cref="KnownCauses.FileFailure"/>) <paramref name="met"/> comes to where
    /// <paramref name="path"/> lies at or beneath a place held made once (<see cref="MadeOnce"/>) that no longer stands: the
    /// place removed (<see cref="PlaceRemovedException"/>), the failure kept as its cause. The one reading of a failure a
    /// write met beneath such a place, wherever in the write it was met - a directory's make (<see cref="Made"/>), a whole
    /// write's temporary or its put in place, a file opened to append or to write, a copy, a directory moved or a file renamed
    /// there (<see cref="PutInPlaceAsync"/>) - so a place removed as its writers
    /// worked is one thing to each of them. Nothing where the place stands, where the path lies beneath none, or where what
    /// was met is no file failure: it is raised as it came.
    /// </summary>
    /// <param name="path">The directory or file the write was to make or write.</param>
    /// <param name="met">What the write met.</param>
    /// <exception cref="PlaceRemovedException">The place held made once the path lies at or beneath no longer stands.</exception>
    private void RaiseWhereRemoved(string path, Exception met)
    {
        if (KnownCauses.FileFailure(met) && met is not PlaceRemovedException && HeldPlaceOf(path) is { } place && !Directory.Exists(place.Place))
        {
            throw new PlaceRemovedException(place.Place, place.Directory, met);
        }
    }

    /// <summary>
    /// The place held made once that <paramref name="directory"/> is at or beneath, nearest first, and the directory whole;
    /// null where it lies beneath none - found by the directory's own way up, so the asking is as long as its path whatever
    /// number of places are held.
    /// </summary>
    /// <param name="directory">The directory.</param>
    private (string Place, string Directory)? HeldPlaceOf(string directory)
    {
        lock (_madeOnce)
        {
            if (_madeOnce.Count == 0)
            {
                return null;
            }

            var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

            for (var at = whole; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
            {
                if (_madeOnce.ContainsKey(at))
                {
                    return (at, whole);
                }
            }

            return null;
        }
    }

    /// <summary>One hold of a place made once, let go once.</summary>
    /// <param name="files">The file system that holds it.</param>
    /// <param name="place">The place, whole.</param>
    private sealed class MadeOnceHold(PhysicalFileSystem files, string place) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
            {
                return;
            }

            lock (files._madeOnce)
            {
                if (files._madeOnce[place] == 1)
                {
                    files._madeOnce.Remove(place);
                }
                else
                {
                    files._madeOnce[place]--;
                }
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// What stands at the name itself is asked (<see cref="LookedFiles.KindAtName"/>), which raises what kept the look. A link
    /// is removed as <see cref="DeleteDirectory"/> removes one: Windows deletes no link to a directory as the file it is asked for.
    /// </remarks>
    public void DeleteFile(string path)
    {
        switch (this.KindAtName(path))
        {
            case PathKind.None or PathKind.Directory:
                return;
            case PathKind.Link:
                DeleteMarked(path);
                return;
        }

        try
        {
            File.Delete(path);
        }
        catch (UnauthorizedAccessException denied) when (FileHolds.DeniedAsItWent(denied, path))
        {
            // Another's deletion of it goes on: it is gone as this one was to make it, though Windows keeps its name until the
            // last handle to it is closed.
        }
        catch (UnauthorizedAccessException) when ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
        {
            // Windows refuses to delete a read-only file, as git marks the ones under .git/objects; cleared only once
            // the delete refuses, as DeleteDirectory clears them.
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
    }

    public PathKind KindOf(string path) => KindOf(path, linkKind: false);

    /// <inheritdoc/>
    /// <remarks>
    /// One look at the attributes of what is there itself, which on Windows are a link's own, never what it leads to: a
    /// link's kind of its own is read from them where links keep one (<see cref="IHeldNative.LinksKeepAKind"/>).
    /// </remarks>
    public PathKind KindOf(string path, bool linkKind)
    {
        FileAttributes attributes;

        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return PathKind.None;
        }
        catch (UnauthorizedAccessException denied)
        {
            // Below a directory being deleted Windows denies the look itself; elsewhere nothing is there.
            if (FileHolds.DeniedAsItWent(denied, path))
            {
                return PathKind.None;
            }

            throw;
        }

        // A reparse point that is no link - a file a cloud or deduplication service keeps - is what it looks like.
        return (attributes & FileAttributes.ReparsePoint) != 0 && !(linkKind && HeldDirectory.SystemNative.LinksKeepAKind) && IsLink(path) ? PathKind.Link
            : (attributes & FileAttributes.Directory) != 0 ? PathKind.Directory
            : PathKind.File;
    }

    /// <inheritdoc/>
    /// <remarks>On Linux and macOS the runtime's own <c>stat</c> of the path (<see cref="UnixFiles.IsSpecialAt"/>); on Windows, which keeps none, false.</remarks>
    public bool IsSpecialFile(string path) => !OperatingSystem.IsWindows() && UnixFiles.IsSpecialAt(path);

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux and macOS the runtime's own <c>stat</c> of the path, which follows each link as an open does
    /// (<see cref="UnixFiles.NothingAt"/>); on Windows, which keeps no link of its own to what is at no path, the harness's
    /// walk of the links and one look where it ends (<see cref="PathContainment.EndsAtNothing"/>).
    /// </remarks>
    public bool OpensNothing(string path) => OperatingSystem.IsWindows() ? PathContainment.EndsAtNothing(this, path) : UnixFiles.NothingAt(path);

    /// <inheritdoc/>
    public string TemporaryDirectory => Path.GetTempPath();

    /// <inheritdoc/>
    public string CopyToTemporaryFile(string path)
    {
        using var opened = OpenRead(path);

        return CopyToTemporaryFile(opened);
    }

    /// <inheritdoc/>
    public string CopyToTemporaryFile(Stream opened)
    {
        var copy = Path.Combine(TemporaryDirectory, "dssharness-" + Guid.NewGuid().ToString("N"));

        try
        {
            CopyFile(opened, copy);
        }
        catch (Exception ex)
        {
            // A copy that failed part way must not stay behind as a partial file: whatever ended it, the part copied goes,
            // and one that cannot be removed is said beside why the copy ended, never in its place, nor dropped
            // (TemporaryBeside.TakeBack) - a copy of a moment's own, put nowhere.
            TemporaryBeside.TakeBack(ex, copy, destination: null, () => Remove(copy));
            throw;
        }

        return copy;
    }

    public void CopyFile(string source, string destination, bool overwrite = false)
    {
        using var opened = OpenRead(source);

        CopyFile(opened, destination, overwrite);
    }

    public void CopyFile(Stream opened, string destination, bool overwrite = false)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        var source = opened is FileStream { SafeFileHandle: var handle }
            ? handle
            : throw new NotSupportedException($"a {opened.GetType().Name} is open on no file this file system opened, so what the copy keeps of it cannot be read");

        // Opened without cutting it first, so the file being copied - the same file by another name - is told before any of
        // it is lost; Windows refuses it itself, as what holds it open shares no deletion with this. Whatever ends the copy
        // is what is raised: its close after it - its last bytes flushed to a full disk - is no end of its own, by the one
        // rule of a close after an ending (TemporaryBeside.Written), so a read that failed with bytes still in the copy's
        // buffer is never said as what their flush met; a close once the copy returned is the copy's own failure. A failure
        // met beneath a place held made once that is gone is the place's removal (RaiseWhereRemoved).
        try
        {
            CopyInto(source, opened, destination, overwrite);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(destination, met);
            throw;
        }
    }

    /// <summary>The copy of <see cref="CopyFile(Stream, string, bool)"/>, made into <paramref name="destination"/>.</summary>
    /// <param name="source">The handle of the file copied.</param>
    /// <param name="opened">The file copied, open.</param>
    /// <param name="destination">The copy.</param>
    /// <param name="overwrite">Whether a file there is written over.</param>
    private static void CopyInto(Microsoft.Win32.SafeHandles.SafeFileHandle source, Stream opened, string destination, bool overwrite)
        => TemporaryBeside.Written(new FileStream(destination, overwrite ? FileMode.OpenOrCreate : FileMode.CreateNew, FileAccess.Write, FileShare.None), copy =>
        {
            if (overwrite && !OperatingSystem.IsWindows() && UnixFiles.IdentityOf(copy.SafeFileHandle, destination) == UnixFiles.IdentityOf(source, destination))
            {
                throw new IOException($"'{destination}' is the file it is to be a copy of, which is left as it is.");
            }

            copy.SetLength(0);
            opened.CopyTo(copy);
            copy.Flush();

            // Kept as the system's own copy keeps them: dated last, after the last byte is written.
            if (OperatingSystem.IsWindows())
            {
                File.SetLastWriteTimeUtc(copy.SafeFileHandle, File.GetLastWriteTimeUtc(source));
                File.SetAttributes(copy.SafeFileHandle, File.GetAttributes(source) & Copied);
            }
            else
            {
                File.SetUnixFileMode(copy.SafeFileHandle, File.GetUnixFileMode(source));
                File.SetLastWriteTimeUtc(copy.SafeFileHandle, File.GetLastWriteTimeUtc(source));
            }
        });

    /// <summary>The attributes a copy keeps on Windows, as Windows' own copy keeps them: those a file can be given.</summary>
    private const FileAttributes Copied = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed;

    /// <inheritdoc/>
    /// <remarks>What stands at the name itself is asked (<see cref="LookedFiles.KindAtName"/>), which raises what kept the look.</remarks>
    public void DeleteDirectory(string path)
    {
        if (this.KindAtName(path) is PathKind.Directory or PathKind.Link)
        {
            DeleteMarked(path);
        }
    }

    /// <summary>
    /// Removes the directory at <paramref name="path"/> and all in it, the files marked read-only among them - git marks
    /// those under <c>.git/objects</c> so - each entry relative to the directory it is in, held from the directory's own
    /// parent (<see cref="HeldDirectory"/>): a link or a junction anywhere in it removed as itself and never entered, a
    /// volume mounted on a directory in it refused and never unmounted, and a link a process still writing there swaps in
    /// while the removal runs reaching nothing. The directory itself, where it is a link, is removed as the link.
    /// </summary>
    /// <param name="path">The directory, which is there, or the link there in its place.</param>
    /// <exception cref="JunctionRemovalException">A volume is mounted on a directory in it; what was removed before stays removed.</exception>
    /// <exception cref="IOException">An entry could not be removed; what was removed before it stays removed.</exception>
    private static void DeleteMarked(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.GetDirectoryName(full) ?? throw new IOException($"'{path}' is a volume's own root, which is never removed");

        using var held = HeldDirectory.Hold(parent, parent, make: false);

        held.DeleteDirectory(Path.GetFileName(full));
    }

    /// <inheritdoc/>
    /// <remarks>Looked at as <see cref="DeleteDirectory"/> looks at one.</remarks>
    public void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keeping);

        if (this.KindAtName(path) is not (PathKind.Directory or PathKind.Link))
        {
            return;
        }

        // Held from its parent, as DeleteMarked holds a directory it removes: a link at the directory itself is refused
        // there wherever it leads, to nothing too, never entered, and everything below it is reached relative to a handle,
        // however long its path.
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.GetDirectoryName(full) ?? throw new IOException($"'{path}' is a volume's own root, which is never emptied");

        using var held = HeldDirectory.Hold(parent, full, make: false);

        held.Empty(keeping, cancellationToken);
    }

    public Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        => PutInPlaceAsync(destination, ReplaceWithAsync(source, destination, (from, to, _) => Renaming(() => Directory.Move(from, to)), _told, TimeProvider.System, cancellationToken));

    public Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        => PutInPlaceAsync(destination, ReplaceWithAsync(source, destination, cancellationToken));

    /// <summary>
    /// Awaits <paramref name="put"/>, a directory moved or a file renamed to <paramref name="destination"/>: a failure it
    /// meets beneath a place held made once that is gone is that place's removal (<see cref="RaiseWhereRemoved"/>), as every
    /// other write's is; anything else is raised as it came.
    /// </summary>
    /// <param name="destination">Where it is put.</param>
    /// <param name="put">The put in place, under way.</param>
    private async Task PutInPlaceAsync(string destination, Task put)
    {
        try
        {
            await put.ConfigureAwait(false);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(destination, met);
            throw;
        }
    }

    public bool IsLink(string path) => LinkPaths.IsLinkAt(path);

    public bool IsHidden(string path) => false;

    public Func<string, bool>? HiddenBelow(string directory) => null;

    public string? SymbolicLinkTarget(string path) => LinkPaths.StoredTargetOf(path);

    /// <inheritdoc/>
    public void CreateDirectoryLink(string path, string target) => Directory.CreateSymbolicLink(path, target);

    /// <inheritdoc/>
    /// <remarks>
    /// Looked at by the one rule of every reader that lists a directory it was told of (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>),
    /// and listed as any listing is where the look failed, so the listing raises what kept it - neither failure measured as
    /// nothing; below it, a directory this user cannot read counts as nothing, rather than ending the count: a leftover of a
    /// build run as another user would otherwise stop every clean of the directory it is in. Each entry is listed once.
    /// </remarks>
    public long DirectorySize(string path)
    {
        if (!this.IsDirectoryOrUnlooked(path))
        {
            return 0;
        }

        return SizeIn(
            path,
            directory => Walk(directory, recursive: false, static (ref FileSystemEntry _) => true, (ref FileSystemEntry entry) => (entry.IsDirectory, entry.Length, entry.IsDirectory && !IsLink(ref entry) ? entry.ToSpecifiedFullPath() : null)),
            entry => !entry.IsDirectory ? entry.Length
                : entry.Item3 is not { } entered ? 0
                : SizeIn(
                    entered,
                    directory => Walk(directory, recursive: true, (ref FileSystemEntry entry) => !entry.IsDirectory, (ref FileSystemEntry entry) => entry.Length, ignoreInaccessible: true),
                    static length => length));
    }

    /// <summary>
    /// What each entry <paramref name="walk"/> lists in <paramref name="directory"/> holds, together: nothing more where the
    /// directory is gone by the time it is listed - removed since it was looked at, or since the directory above it was listed,
    /// by whatever else works there - as one that was never there holds nothing.
    /// </summary>
    private long SizeIn<T>(string directory, Func<string, IEnumerable<T>> walk, Func<T, long> holds)
    {
        var total = 0L;

        try
        {
            Measuring?.Invoke(directory);

            foreach (var entry in walk(directory))
            {
                total += holds(entry);
            }
        }
        catch (DirectoryNotFoundException)
        {
            // Gone meanwhile: what was counted of it before stands, and the rest of the measure goes on.
        }

        return total;
    }

    public DiskSpace SpaceAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var existing = MeasuredAt(path);

        try
        {
            // Windows measures a volume through its root (PlatformPaths.Root), and refuses a longer path - and a path whose
            // root its text cannot place; elsewhere the call answers for any path on the filesystem.
            var drive = new DriveInfo(OperatingSystem.IsWindows() ? PlatformPaths.Root(existing) ?? existing : existing);

            return new DiskSpace(drive.AvailableFreeSpace, drive.TotalSize, MountOf(existing));
        }
        catch (ArgumentException ex)
        {
            throw new IOException($"The room on the filesystem of '{path}' cannot be asked: {ReportText.Sentence(ex.Message)}", ex);
        }
    }

    /// <summary>
    /// The directory whose filesystem <see cref="SpaceAt"/> measures <paramref name="path"/> by: where the path leads,
    /// through every link along it, then the nearest directory there that exists.
    /// </summary>
    /// <remarks>
    /// Followed through <see cref="LinkPaths.Resolve(string)"/>, the one walk of links, before any directory along it is asked
    /// whether it exists, so a chain of links however long is followed by that walk and never by the system's, whose bound
    /// on a chain would leave the path as written. A build directory linked onto another disk is on that disk, and
    /// measured through the path as written it was the room of the disk the link sits on. A directory not made yet will be
    /// made on the filesystem of the nearest one above it that exists, which is the room it has: a copy a first sync has
    /// still to create, the build directory of a leg that never built. Links that lead back to themselves leave the path
    /// measured where it is written: it is still somewhere. A walk that met a place it could not see past - a link whose
    /// target this process may not read or that it cannot follow, a directory it may not pass,
    /// a root it cannot hold or place, the directory a <c>..</c> leads to where no open holds one - leaves it nowhere that
    /// can be told, as a link past that place may lead onto any disk: it is raised, naming the place, never measured where
    /// it is written.
    /// </remarks>
    /// <param name="path">The path asked about.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place the walk could not see past.</exception>
    internal static string MeasuredAt(string path)
    {
        var existing = Path.GetFullPath(path);

        try
        {
            existing = LinkPaths.Resolve(existing);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Measured where it is written.
        }

        while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } parent)
        {
            existing = parent;
        }

        return existing;
    }

    /// <summary>
    /// Where the filesystem <paramref name="path"/> is on is mounted, as a reader would look it up: its
    /// drive on Windows, and elsewhere the deepest mount point above it.
    /// </summary>
    private static string MountOf(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // In upper case, as Windows spells a drive: as a path spelled it - 'c:\' where somebody typed it so - one drive
            // would be two filesystems to everything that keys room by its name.
            return (PlatformPaths.Root(path) ?? path).ToUpperInvariant();
        }

        try
        {
            return DriveInfo.GetDrives()
                .Select(drive => Path.TrimEndingDirectorySeparator(drive.RootDirectory.FullName))
                .Where(root => root == "/" || path == root || path.StartsWith(root + "/", StringComparison.Ordinal))
                .OrderByDescending(root => root.Length)
                .FirstOrDefault() ?? path;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Named by the path itself where the mounts cannot be listed: the room is still measured.
            return path;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> LocalDrives()
        => OperatingSystem.IsWindows() ? [.. DriveInfo.GetDrives().Where(drive => drive is { DriveType: DriveType.Fixed, IsReady: true }).Select(drive => drive.RootDirectory.FullName)] : [];

    public IEnumerable<string> EnumerateFiles(string path, bool recursive)
        => Walk(path, recursive, (ref FileSystemEntry entry) => !entry.IsDirectory, (ref FileSystemEntry entry) => entry.ToSpecifiedFullPath());

    /// <inheritdoc/>
    /// <remarks>Nothing is hidden here, so none is told.</remarks>
    public IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return EnumerateFiles(path, recursive);
    }

    public IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(unread);

        // A directory at a time, so one that cannot be read is passed by alone where one walk would stop at it.
        var waiting = new Stack<string>([path]);

        while (waiting.TryPop(out var directory))
        {
            List<string> files;
            List<string> beneath;

            try
            {
                files = [.. Walk(directory, recursive: false, (ref FileSystemEntry entry) => !entry.IsDirectory, (ref FileSystemEntry entry) => entry.ToSpecifiedFullPath())];
                beneath = [.. Walk(directory, recursive: false, (ref FileSystemEntry entry) => entry.IsDirectory && !IsLink(ref entry), (ref FileSystemEntry entry) => entry.ToSpecifiedFullPath())];
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) && !ReferenceEquals(directory, path))
            {
                unread(directory, ex);
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }

            foreach (var next in Enumerable.Reverse(beneath))
            {
                waiting.Push(next);
            }
        }
    }

    public IEnumerable<WrittenFile> EnumerateWrittenFiles(string path)
        => Dated(Walk(
            path,
            recursive: true,
            (ref FileSystemEntry entry) => !entry.IsDirectory,
            (ref FileSystemEntry entry) => new WrittenFile(entry.ToSpecifiedFullPath(), entry.LastWriteTimeUtc.UtcDateTime) { Length = entry.Length }));

    /// <inheritdoc/>
    public (IReadOnlyList<WrittenFile> Files, IReadOnlyList<string> Directories) ListWritten(string path)
    {
        var entries = Walk(
            path,
            recursive: false,
            (ref FileSystemEntry entry) => !entry.IsDirectory || !IsLink(ref entry),
            (ref FileSystemEntry entry) => (entry.IsDirectory, File: new WrittenFile(entry.ToSpecifiedFullPath(), entry.LastWriteTimeUtc.UtcDateTime) { Length = entry.IsDirectory ? 0 : entry.Length })).ToList();

        return ([.. Dated(entries.Where(entry => !entry.IsDirectory).Select(entry => entry.File))], [.. entries.Where(entry => entry.IsDirectory).Select(entry => entry.File.Path)]);
    }

    /// <summary>
    /// <paramref name="walked"/>, each dated by the walk's own reading of its time where the walk had one,
    /// and by asking it again directly where it had none; a file gone since the walk listed it is left out.
    /// </summary>
    /// <param name="walked">The files a walk listed, with the times it read for them.</param>
    /// <remarks>
    /// The walk's own reading costs nothing more on Windows. Where the runtime could not stat an entry it
    /// answers 1601, and the file is asked again directly. On Linux and macOS a walk lists a directory
    /// before it stats what is in it, so a file something else removes in between - a compiler's
    /// temporary, a test's scratch file - is one it could not stat, and asked again it is not there. It is
    /// no longer in the directory at all, and the walk describes what is: raised, one file deleted at the
    /// wrong moment left a build nothing to date its changes against. One that is there, and whose time
    /// still cannot be read, raises what kept it.
    /// </remarks>
    internal IEnumerable<WrittenFile> Dated(IEnumerable<WrittenFile> walked)
    {
        ArgumentNullException.ThrowIfNull(walked);

        foreach (var file in walked)
        {
            if (file.LastWriteTimeUtc != Unstatted)
            {
                yield return file;
                continue;
            }

            DateTime written;
            long length;

            try
            {
                written = LastWriteTimeUtc(file.Path);
                length = new FileInfo(file.Path).Length;
            }
            catch (FileNotFoundException)
            {
                continue;
            }

            yield return file with { LastWriteTimeUtc = written, Length = length };
        }
    }

    public IEnumerable<string> EnumerateDirectoryLinks(string path)
        => Walk(path, recursive: true, (ref FileSystemEntry entry) => entry.IsDirectory && IsLink(ref entry), (ref FileSystemEntry entry) => entry.ToSpecifiedFullPath());

    public IReadOnlyList<string> RemoveJunctions(string path)
    {
        // A root that is itself a link is not walked: listing it would list what it leads to.
        if (!OperatingSystem.IsWindows() || !Directory.Exists(path) || IsLink(path))
        {
            return [];
        }

        // Every junction is found before any is removed, so the walk never meets a directory it just changed.
        var removed = new List<string>();

        foreach (var link in EnumerateDirectoryLinks(path).ToList())
        {
            try
            {
                switch (WindowsJunctions.KindOf(link))
                {
                    case JunctionKind.Junction:
                        WindowsJunctions.Remove(link);
                        removed.Add(link);
                        break;

                    case JunctionKind.MountedVolume:
                        throw JunctionRemovalException.Mounted(link, [.. removed]);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) && ex is not JunctionRemovalException)
            {
                throw new JunctionRemovalException(link, ex.Message, [.. removed]);
            }
        }

        return removed;
    }

    public IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default) => HeldUnder(path, cancellationToken);

    /// <summary>
    /// What another program holds of the directory at <paramref name="path"/> - the directory first, then each entry under
    /// it - on Windows; nothing elsewhere, or where no directory is there (<see cref="IFileSystem.FindHeld"/>).
    /// </summary>
    private static IReadOnlyList<HeldEntry> HeldUnder(string path, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(path))
        {
            return [];
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var held = new List<HeldEntry>();

        // The directory itself first, then everything under it, as a deletion reaches each. The directory is looked
        // at before the walk is made, which opens it to list it: an interruption then leaves nothing open.
        Look(root, isDirectory: true);

        foreach (var (entryPath, isDirectory) in Walk(root, recursive: true, static (ref FileSystemEntry _) => true, (ref FileSystemEntry entry) => (entry.ToSpecifiedFullPath(), entry.IsDirectory)))
        {
            Look(entryPath, isDirectory);
        }

        return held;

        [SupportedOSPlatform("windows")]
        void Look(string entryPath, bool isDirectory)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (WindowsHolds.Held(entryPath, isDirectory) is { } found)
            {
                held.Add(found);
            }
        }
    }

    /// <summary>The time the runtime gives an entry it could not stat.</summary>
    private static readonly DateTime Unstatted = DateTime.FromFileTimeUtc(0);

    /// <summary>
    /// The entries under <paramref name="path"/> that <paramref name="include"/> accepts, as
    /// <paramref name="transform"/> reads each, never walking a directory reached through a link.
    /// </summary>
    /// <remarks>
    /// What the plain overload did - nothing skipped, and a directory that cannot be read said so -
    /// with one difference: a directory reached through a link or a junction is never walked. A link
    /// inside a tree leads either out of it, to files that tree does not contain, or back into it,
    /// which a walk follows until the stack goes. One walk for the files and for the links it passed
    /// over, so the links a caller is told about are exactly the directories it did not see.
    /// A directory being deleted is not there to be listed, as on every system (<see cref="FileHolds.OrNotThere"/>), nor is
    /// one beneath it the walk comes to: the walk is opened as it is made.
    /// </remarks>
    private static IEnumerable<T> Walk<T>(
        string path,
        bool recursive,
        FileSystemEnumerable<T>.FindPredicate include,
        FileSystemEnumerable<T>.FindTransform transform,
        bool ignoreInaccessible = false)
        => FileHolds.OrNotThere(path, () => new DirectoryWalk<T>(
            path,
            include,
            transform,
            static (ref FileSystemEntry entry) => !IsLink(ref entry),
            new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                AttributesToSkip = 0,
                IgnoreInaccessible = ignoreInaccessible,
                MatchType = MatchType.Win32,
            }), directory: true, followed: true);

    /// <inheritdoc/>
    public IReadOnlyList<string> GitEntriesAndDirectories(string path)
    {
        try
        {
            return [.. new DirectoryWalk<string>(
                path,
                static (ref FileSystemEntry entry) => entry.FileName.Equals(GitFile.Name, StringComparison.OrdinalIgnoreCase) || (entry.IsDirectory && !IsLink(ref entry)),
                static (ref FileSystemEntry entry) => entry.ToFullPath(),
                static (ref FileSystemEntry _) => false,
                new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, MatchType = MatchType.Win32 })];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<(string Entry, bool Link)> LinksAndDirectories(string path)
    {
        try
        {
            return
            [
                .. FileHolds.OrNotThere(path, () => new FileSystemEnumerable<(string Entry, bool Link)>(
                    path,
                    static (ref FileSystemEntry entry) => (entry.ToFullPath(), IsLink(ref entry)),
                    new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, MatchType = MatchType.Win32 })
                {
                    ShouldIncludePredicate = static (ref FileSystemEntry entry) => IsLink(ref entry) || entry.IsDirectory,
                }, directory: true, followed: true),
            ];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static bool IsLink(ref FileSystemEntry entry) => (entry.Attributes & FileAttributes.ReparsePoint) != 0;

    public IEnumerable<string> EnumerateDirectories(string path) => FileHolds.OrNotThere(path, () => Directory.EnumerateDirectories(path), directory: true, followed: true);

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateNames(string path)
        => Walk(path, recursive: false, static (ref FileSystemEntry _) => true, static (ref FileSystemEntry entry) => entry.FileName.ToString());

    public void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        => WrittenWhole(path, write, makeDirectory: true, cancellationToken);

    public void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        => WrittenWhole(path, write, makeDirectory: false, cancellationToken);

    public bool WriteAtomicOver(string path, Action<Stream> write, Func<bool> stands, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stands);

        return WrittenWhole(path, write, makeDirectory: true, cancellationToken, stands);
    }

    /// <summary>
    /// A whole write (<see cref="WholeAsync"/>) of a writer that writes as it is handed its stream, its caller's thread
    /// held through the put in place's waits, as the synchronous members are.
    /// </summary>
    private bool WrittenWhole(string path, Action<Stream> write, bool makeDirectory, CancellationToken cancellationToken, Func<bool>? stands = null)
    {
        ArgumentNullException.ThrowIfNull(write);

        return WholeAsync(
            path,
            stream =>
            {
                write(stream);
                return Task.CompletedTask;
            },
            makeDirectory,
            cancellationToken,
            stands).GetAwaiter().GetResult();
    }

    /// <summary>
    /// How the file made beside <paramref name="path"/> is opened: where one stands there, its owner's alone until it is given
    /// that one's mode, so a file kept to its owner is never read by another as it is made.
    /// </summary>
    private static FileStreamOptions Begun(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.Read };

        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    /// <summary>
    /// Writes a file whole - the one body of every whole write, <see cref="IFileSystem.WriteAtomic"/>,
    /// <see cref="IFileSystem.WriteAtomicIntoExisting"/> and <see cref="IFileSystem.WriteAllBytesAtomicAsync"/> - its
    /// directory made first where <paramref name="makeDirectory"/> says so, and otherwise never: a directory that is not
    /// there fails the temporary file's making, and one removed meanwhile its renaming. Beneath a place held made once that
    /// is gone, whatever it met is the place's removal naming the file, from its directory's make on
    /// (<see cref="Made"/>, <see cref="RaiseWhereRemoved"/>). <paramref name="cancellationToken"/> ends the put in place's
    /// wait on a holder, which holds no thread (<see cref="ReplaceWithAsync(string, string, CancellationToken)"/>).
    /// </summary>
    /// <param name="path">The file written.</param>
    /// <param name="write">What writes its bytes into the temporary's stream.</param>
    /// <param name="makeDirectory">Whether its directory is made where it is not there.</param>
    /// <param name="cancellationToken">The stop of the put in place's wait.</param>
    /// <param name="stands">Asked before each try of the put in place, which is not made where it answers false (<see cref="IFileSystem.WriteAtomicOver"/>); none where it is made whatever stands there.</param>
    /// <returns>Whether it was put in place.</returns>
    private async Task<bool> WholeAsync(string path, Func<Stream, Task> write, bool makeDirectory, CancellationToken cancellationToken, Func<bool>? stands = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var temporary = Beside(path, makeDirectory);
        FileStream? stream = null;

        try
        {
            stream = new FileStream(temporary, Begun(path));
            await write(stream).ConfigureAwait(false);

            // Closed once the writer returned, its last bytes flushed: a close that fails here is the write's own failure.
            stream.Dispose();
            _filePermissions.CopyMode(path, temporary);

            var put = true;

            await ReplaceWithAsync(
                temporary,
                path,
                (from, to, stop) =>
                {
                    // Asked within the try, so a look the holder keeps from being made is waited out as the rename is.
                    if (put = stands?.Invoke() ?? true)
                    {
                        Replace(from, to, stop);
                    }
                },
                _told,
                TimeProvider.System,
                cancellationToken).ConfigureAwait(false);

            if (!put)
            {
                Remove(temporary);
            }

            return put;
        }
        catch (Exception ex)
        {
            // Whatever ended it - a failure, a stop, what the writer raised of its own, a defect - the temporary is taken
            // back, its stream closed first by the one rule of a close after an ending, whose failure never takes the
            // ending's place (TemporaryBeside.Closed), and one that cannot be removed is said beside why the write ended,
            // never in its place, nor dropped.
            TemporaryBeside.TakeBack(ex, temporary, path, () =>
            {
                if (stream is not null)
                {
                    TemporaryBeside.Closed(stream);
                }

                Remove(temporary);
            });
            RaiseWhereRemoved(path, ex);
            throw;
        }
    }

    public void PutOnDisk(Stream written)
    {
        ArgumentNullException.ThrowIfNull(written);

        if (written is not FileStream file)
        {
            throw new NotSupportedException($"a {written.GetType().Name} is open on no file this file system opened, so what it holds cannot be put on the disk");
        }

        file.Flush(flushToDisk: true);
    }

    public DateTime LastWriteTimeUtc(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);

        // Refreshed, so it answers for now; Refresh() itself raises nothing. A path with nothing at it, a
        // directory, and a file the runtime could not look up all read as no file there. Asked for its
        // time, the runtime then raises what kept it from looking the last up - measured on Linux, a file
        // in a directory that can be listed but not searched raised UnauthorizedAccessException - and
        // answers for the others: 1601-01-01 for nothing, which reads as a real time, and a directory's
        // own time, which is no file's. Those two are raised here as not found.
        info.Refresh();

        if (info.Exists || FileStanding.IsLinkToAnything(info))
        {
            return info.LastWriteTimeUtc;
        }

        _ = FileHolds.OrNotThere(path, () => info.LastWriteTimeUtc, directory: false, followed: false);

        throw new FileNotFoundException($"'{path}' is not there to be asked when it was last written.", path);
    }

    public DateTime DirectoryLastWriteTimeUtc(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new DirectoryInfo(path);

        // As a file is asked its own.
        info.Refresh();

        if (info.Exists && !FileStanding.IsLinkToAnything(info))
        {
            return info.LastWriteTimeUtc;
        }

        _ = FileHolds.OrNotThere(path, () => info.LastWriteTimeUtc, directory: true, followed: false);

        throw new DirectoryNotFoundException($"'{path}' is no directory to be asked when it was last written.");
    }

    public FileStanding? StandingOf(string path)
    {
        try
        {
            return FileStanding.Of(path);
        }
        catch (UnauthorizedAccessException denied)
        {
            // As a look at what is there answers it (KindOf).
            if (FileHolds.DeniedAsItWent(denied, path))
            {
                return null;
            }

            throw;
        }
    }

    public DateTime CreationTimeUtc(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);

        // Asked as LastWriteTimeUtc asks, so it raises what that raises rather than answering 1601.
        info.Refresh();

        if (info.Exists || FileStanding.IsLinkToAnything(info))
        {
            return info.CreationTimeUtc;
        }

        _ = FileHolds.OrNotThere(path, () => info.CreationTimeUtc, directory: false, followed: false);

        throw new FileNotFoundException($"'{path}' is not there to be asked when it was created.", path);
    }

    public void SetLastWriteTimeUtc(string path, DateTime writtenUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // The runtime would date a directory as readily, on Linux and macOS, and on Windows raise that access was denied:
        // either way not what a caller dating a file it wrote should be told about a path holding none.
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"'{path}' is not there to be dated.", path);
        }

        File.SetLastWriteTimeUtc(path, writtenUtc);
    }

    public string FinalPathOf(Stream opened)
    {
        ArgumentNullException.ThrowIfNull(opened);

        return opened is FileStream { SafeFileHandle: var handle } file
            ? HeldDirectory.OpenedName(Native, handle, file.Name)
            : throw new NotSupportedException($"a {opened.GetType().Name} is open on no file this file system opened, so where it stands cannot be named");
    }

    public string FinalPathAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return OpenedFiles.FinalPathAt(Native, path);
    }

    public string? OpensAt(string path) => OpenedFiles.OpensAt(path);

    /// <inheritdoc/>
    public string? AliasTargetOf(string path) => OperatingSystem.IsWindows() ? WindowsLinks.AliasTargetOf(OpenedFiles.Whole(path)) : null;

    public Stream OpenRead(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // A pipe, a socket or a device opens as a file does, and a pipe's open waits for a writer past any stop: opened never
        // to wait, then refused by what the descriptor is open on before a byte is read - so one put at the path after a
        // look is met here too, never waited on.
        if (!OperatingSystem.IsWindows())
        {
            return new FileStream(UnixFiles.OpenRegular(path), FileAccess.Read, 4096);
        }

        try
        {
            return OpenedToRead(path);
        }
        catch (UnauthorizedAccessException)
        {
            // Windows denies every open of a file being deleted that moment, or in a directory that is, in the words of a right this
            // user lacks, by a link to it too; elsewhere such a file is not there. So the name is asked once what became of it,
            // followed as this open follows it: one that is gone is not
            // found, one that opens now - a file put there since - is opened, once, and what still refuses is raised as the system
            // said it.
            switch (WindowsHolds.AfterADenial(Path.GetFullPath(path), followed: true))
            {
                case DeniedName.Gone:
                    throw Win32Files.Failed(WindowsHolds.FileNotFound, path, CancellationToken.None);
                case DeniedName.Opens:
                    return OpenedToRead(path);
                default:
                    throw;
            }
        }
    }

    /// <summary>
    /// The file at <paramref name="path"/> opened to read on Windows: sequential, and sharing read access, since a tree sync walks
    /// every file in a repository while other tools legitimately hold some of them open for reading.
    /// </summary>
    private static FileStream OpenedToRead(string path)
        => new(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                Options = FileOptions.SequentialScan | FileOptions.Asynchronous,
            });

    public HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => HeldDirectory.Hold(Native, anchor, directory, make, asked);

    public IAppendFile OpenForAppend(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Read and written by its one writer, and read beside it: a live step's record is read while it grows, and a
        // second writer would interleave its lines with the first's - or cut one the first is still writing.
        try
        {
            return PhysicalAppendFile.Open(path);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(path, met);
            throw;
        }
    }

    public IAppendFile OpenExistingForAppend(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            return PhysicalAppendFile.Open(path, existing: true);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(path, met);
            throw;
        }
    }

    public Stream OpenToWrite(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Shared for reading and writing while it is open: a reader shares writing with whoever writes it, and a phase that
        // hangs must have a log that can be read while it hangs, which is the only evidence of what it was doing.
        try
        {
            return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(path, met);
            throw;
        }
    }

    public FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentException.ThrowIfNullOrWhiteSpace(making);

        if (held is not null && held.Length != contents.Length)
        {
            throw new ArgumentException($"What '{path}' holds once its hold is told is {held.Length} bytes and what it is made holding {contents.Length}, so the one cannot be written over the other.", nameof(held));
        }

        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(making)), Path.GetDirectoryName(Path.GetFullPath(path)), StringComparison.Ordinal))
        {
            throw new ArgumentException($"The temporary '{making}' of '{path}' is not beside it, so it cannot be put in place in one step.", nameof(making));
        }

        // Made only where nothing stands: one standing there is refused and left as it stands, its removal its caller's,
        // which alone can know its maker ended. Sharing nothing but its renaming: on Windows a reader of a claim its
        // holder still keeps open is refused it, which is the claim held, the system removing it as its last handle closes, at
        // whichever name it then has; elsewhere the exclusive lock .NET asks of an open that shares nothing, which stays on the
        // file at its second name but which this class's own reads ask nothing of (UnixFiles.OpenRegular), so the claim reads
        // whole there and its holder is judged by whether it stands.
        FileStream made;

        try
        {
            made = Temporary(making);
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            RaiseWhereRemoved(making, met);
            throw;
        }

        // Whether the file stands at its second name: a step after that fails takes it back from there before anything is
        // raised, since it names its maker, alive - left there, another system's process, which cannot ask after this one,
        // waits on it as a live holder's until this system next changes the record, and so does this system's own where the
        // file system keeps no lock to tell by that nothing holds it.
        var placed = false;

        try
        {
            // Told from the first on Windows, where the open itself refuses every other at whichever name the file has.
            Writing(made, OperatingSystem.IsWindows() ? held ?? contents : contents);
            Settling(made);

            if (OperatingSystem.IsWindows())
            {
                File.Move(making, path, overwrite: false);
                return new FileMade(made);
            }

            if (Named(making, path))
            {
                placed = true;

                // Said before anything after it can fail: one then left there says so itself.
                SaysItsHold(made, path, held);
                File.Delete(making);

                return new RemovedOnClose(Native, made, path);
            }

            // A file system that keeps no second name for a file - exFAT, FAT - still takes a rename that never replaces,
            // where the kernel and the C library have one: the open stays on the file at its new name.
            if (Renamed(making, path))
            {
                SaysItsHold(made, path, held);

                return new RemovedOnClose(Native, made, path);
            }
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            // What it raises is raised beside what was met, neither hidden: a take-back that fails leaves the file naming its
            // live maker at its place, which the failure names. Once the file stands at its second name, what was met is its
            // temporary's own removal: never asked again, its one failure said twice. A place held made once that was removed
            // beneath them is what all of it met - its temporary's removal failing there too - raised as that.
            RaiseBeside(
                path,
                met,
                placed ? EachPart.Met(met, () => TakenBack(path, () => File.Delete(path), NamingItsMaker), made.Dispose) : EachPart.Met(met, () => Abandon(made, making)));

            if (FileHolds.MadeAlready(met))
            {
                throw new FileStandsException(path, met);
            }

            throw;
        }

        // Neither a second name nor a rename that never replaces: made in place by an exclusive create, the one step left
        // that no other process takes beside it - part-made until written, so a reader that cannot read it waits on it,
        // naming it, and never removes it (Execution.SystemsClaim).
        Abandon(made, making);

        return MadeInPlace(path, contents, held);
    }

    /// <summary>
    /// Writes <paramref name="held"/> over what <paramref name="made"/> was made holding, once the file stands at
    /// <paramref name="path"/> and its hold is told there: the lock its open holds (<see cref="HeldAlone"/>) is of the very file
    /// that name holds (<see cref="HeldDirectory.StillHolds"/>). Left as it was made anywhere else, where
    /// <paramref name="held"/> is <see langword="null"/>, and where it cannot be asked or written: the file stands whole and
    /// held all the same, and only whether its hold still lasts is then told to nobody by it.
    /// </summary>
    private void SaysItsHold(FileStream made, string path, byte[]? held)
    {
        if (held is null || !HeldAlone(made, path))
        {
            return;
        }

        var whole = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(whole)!;

        try
        {
            using var directory = HeldDirectory.Hold(Native, parent, parent, make: false);

            if (directory.StillHolds(Path.GetFileName(whole), made.SafeFileHandle) is true)
            {
                made.Position = 0;
                Writing(made, held);
            }
        }
        catch (Exception unsaid) when (KnownCauses.FileFailure(unsaid))
        {
            // No end of the make: whoever meets the file waits on it, as on one whose file system keeps no lock.
        }
    }

    /// <summary>
    /// Whether <paramref name="made"/>, a file <see cref="CreateNew"/> made, is held alone in the way every other open of
    /// this system is told by (<see cref="RemoveUnheld"/>): on Windows by its open, which shares nothing of it; elsewhere by the
    /// system's lock of it, asked here by itself, since .NET, whose open asks it too, says nothing where a file system keeps none
    /// or where its locks are turned off. Let go as the open is closed.
    /// </summary>
    private bool HeldAlone(FileStream made, string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            return Native.Lock(made.SafeFileHandle, shared: false, wait: false, path);
        }
        catch (Exception refused) when (KnownCauses.FileFailure(refused))
        {
            // A file system that keeps no lock stops no make: the file says itself that its hold cannot be told.
            return false;
        }
    }

    public UnheldRemoval RemoveUnheld(string path, Func<byte[], bool> itIs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(itIs);

        var opened = OpenedToHold(path, FileAccess.ReadWrite, out var instead);

        if (opened is null && instead.End == UnheldEnd.Untold)
        {
            // One this process may read and not write, another user's: held by a lock all the same wherever the system gives one to
            // an open that only reads. Asked to write first, since a network mount gives it to no other.
            opened = OpenedToHold(path, FileAccess.Read, out instead);
        }

        if (opened is null)
        {
            return instead;
        }

        using (opened)
        {
            byte[] contents;

            try
            {
                // Asked by itself, as its maker's is (HeldAlone). Let go as the open is closed.
                if (!Native.Lock(opened.SafeFileHandle, shared: false, wait: false, path))
                {
                    return new UnheldRemoval(UnheldEnd.Held);
                }

                contents = new byte[opened.Length];
                opened.ReadExactly(contents);
            }
            catch (Exception untold) when (KnownCauses.FileFailure(untold))
            {
                return new UnheldRemoval(UnheldEnd.Untold, ReportText.Sentence(untold.Message));
            }

            if (!itIs(contents))
            {
                return new UnheldRemoval(UnheldEnd.NotIt);
            }

            return RemovedFrom(Native, opened, path) switch
            {
                true => new UnheldRemoval(UnheldEnd.Removed),
                false => new UnheldRemoval(UnheldEnd.NotIt),
                null => new UnheldRemoval(UnheldEnd.Untold, "Its file system tells no file from another."),
            };
        }
    }

    /// <summary>
    /// <paramref name="path"/> opened as a hold of it is asked (<see cref="RemoveUnheld"/>), with nothing held back; or
    /// <see langword="null"/>, and what the asking came to <paramref name="instead"/>: another open's hold, nothing there, or why
    /// it could not be opened.
    /// </summary>
    private static FileStream? OpenedToHold(string path, FileAccess access, out UnheldRemoval instead)
    {
        instead = new UnheldRemoval(UnheldEnd.NotIt);

        try
        {
            return new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = access,
                // On Windows the maker's open refuses this one whatever it shares, and the removal's own open is let in beside it.
                Share = OperatingSystem.IsWindows() ? FileShare.ReadWrite | FileShare.Delete : FileShare.None,
                BufferSize = 0,
            });
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            // One being deleted is there for nobody any more, as a read of it says (OpenRead).
            if (met is not (FileNotFoundException or DirectoryNotFoundException) && !FileHolds.DeniedAsItWent(met, path, followed: true))
            {
                instead = FileHolds.HeldWhy(met) is null ? new UnheldRemoval(UnheldEnd.Untold, ReportText.Sentence(met.Message)) : new UnheldRemoval(UnheldEnd.Held);
            }

            return null;
        }
    }

    /// <summary>
    /// Removes the file <paramref name="held"/> is open on from <paramref name="path"/>, where that name holds it still
    /// (<see cref="HeldDirectory.StillHolds"/>): <see langword="true"/> where nothing of it is left there, removed here or gone
    /// already, alone or with the directory it stood in; <see langword="false"/> where the name holds another file, left as it
    /// stands; <see langword="null"/> where this system tells no file from another there, and nothing was removed.
    /// </summary>
    private static bool? RemovedFrom(IHeldNative native, FileStream held, string path)
    {
        var whole = Path.GetFullPath(path);
        var name = Path.GetFileName(whole);
        var parent = Path.GetDirectoryName(whole)!;

        try
        {
            using var directory = HeldDirectory.Hold(native, parent, parent, make: false);
            var still = directory.StillHolds(name, held.SafeFileHandle);

            if (still is true)
            {
                directory.DeleteFile(name);
            }

            return still is false && directory.IdentityOf(name) is null ? true : still;
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            // Met at the hold of the directory or at the removal alike, in whichever of the two the system says it
            // (UnixHeld.Failed): nothing of the file is left to remove.
            return true;
        }
    }

    /// <summary>
    /// <paramref name="making"/>, a temporary of <see cref="CreateNew"/>, made and opened sharing nothing but its renaming, and
    /// with nothing held back: what a full disk did not take is not written again as it is closed, its one failure said twice.
    /// </summary>
    /// <exception cref="IOException">Something stands there, or it could not be made.</exception>
    private static FileStream Temporary(string making)
        => new(making, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = OperatingSystem.IsWindows() ? FileShare.Delete : FileShare.None,
            Options = OperatingSystem.IsWindows() ? FileOptions.DeleteOnClose : FileOptions.None,
            BufferSize = 0,
        });

    /// <summary>
    /// Whether <paramref name="making"/> was renamed <paramref name="path"/>, replacing nothing (<see cref="UnixFiles.RenamedReplacingNothing"/>);
    /// <see langword="false"/> where the kernel, the C library or the file system has no such rename.
    /// </summary>
    /// <exception cref="IOException">Something stands at <paramref name="path"/> (EEXIST), or the rename failed.</exception>
    [UnsupportedOSPlatform("windows")]
    private bool Renamed(string making, string path)
        => _renaming is { } rename ? rename(making, path) : UnixFiles.RenamedReplacingNothing(making, path);

    public string FileSystemIdOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return OperatingSystem.IsLinux() && Environment.Is64BitProcess
            ? UnixFiles.FileSystemIdOf(path)
            : throw new PlatformNotSupportedException($"What file system '{path}' lies on is told by its identifier on 64-bit Linux alone.");
    }

    /// <summary>
    /// Whether <paramref name="path"/> was made a second name of <paramref name="making"/>; <see langword="false"/> where the
    /// file system keeps no second name for a file (<see cref="UnixFiles.LinksRefused"/>).
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private bool Named(string making, string path)
    {
        try
        {
            if (_secondName is { } name)
            {
                name(making, path);
            }
            else
            {
                UnixFiles.Link(making, path);
            }

            return true;
        }
        catch (Exception refused) when (KnownCauses.FileFailure(refused))
        {
            // Read in the catch, never its filter: a filter's own failure would be lost, and the failure taken for none.
            if (UnixFiles.LinksRefused(refused.HResult))
            {
                return false;
            }

            throw;
        }
    }

    /// <summary>
    /// <paramref name="path"/> made holding <paramref name="contents"/> by an exclusive create, on a file system that keeps no
    /// second name for a file and takes no rename that never replaces (<see cref="CreateNew"/>), so never on Windows: part-made
    /// until it is written, as whoever reads it meanwhile finds it - this class's reads ask for no lock, so its open keeps none
    /// off - and whole from then; removed by its holder before that open is let go. Opened with nothing held back: what a full
    /// disk did not take would be written again, and fail again, as the file's handle is asked for, which its removal does
    /// first, so the file would never be removed and would stand there part-made.
    /// </summary>
    /// <exception cref="FileStandsException">Something stands at the path already.</exception>
    private RemovedOnClose MadeInPlace(string path, byte[] contents, byte[]? told)
    {
        FileStream held;

        try
        {
            held = new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None, BufferSize = 0 });
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            if (FileHolds.MadeAlready(met))
            {
                throw new FileStandsException(path, met);
            }

            RaiseWhereRemoved(path, met);
            throw;
        }

        var made = new RemovedOnClose(Native, held, path);

        // How it stands where it cannot be taken back: part-made, nobody could read whose it is, so every later change of the
        // record would wait on it until it is removed by hand; written whole, and only not known to be on the disk, it names its
        // maker, whose next change of the record removes it.
        var standing = "part-made";

        try
        {
            // Opened by the very name it stands at, so its hold is told there from the first.
            Writing(held, HeldAlone(held, path) ? told ?? contents : contents);
            standing = NamingItsMaker;
            Settling(held);

            return made;
        }
        catch (Exception met) when (KnownCauses.FileFailure(met))
        {
            // What kept it from going is said beside what ended its make, neither hidden.
            RaiseBeside(path, met, EachPart.Met(met, () => TakenBack(path, made.Dispose, standing)));
            throw;
        }
    }

    /// <summary>
    /// Raises what <paramref name="met"/>, which ended a make of <paramref name="path"/>, is raised as: the removal of a place
    /// made once, where that is what it met (<see cref="RaiseWhereRemoved"/>); or <paramref name="raised"/>, where taking back
    /// what was made met more beside it. Nothing where it is raised as it came.
    /// </summary>
    private void RaiseBeside(string path, Exception met, Exception? raised)
    {
        RaiseWhereRemoved(path, met);

        if (raised is not null && !ReferenceEquals(raised, met))
        {
            ExceptionDispatchInfo.Throw(raised);
        }
    }

    /// <summary>
    /// A file <see cref="CreateNew"/> made at <paramref name="path"/>, taken back from there by <paramref name="remove"/> as a
    /// step after it stood there failed - its temporary's removal, or, where it is made in place, its writing or the request
    /// to hold it on the disk.
    /// </summary>
    /// <param name="path">Where it stands.</param>
    /// <param name="remove">Removes it.</param>
    /// <param name="standing">How it stands where it cannot be: <see cref="NamingItsMaker"/>, or <c>part-made</c>.</param>
    /// <exception cref="IOException">It could not be taken back, so it is left at its place: the words say so, and how it stands.</exception>
    private static void TakenBack(string path, Action remove, string standing)
    {
        try
        {
            remove();
        }
        catch (Exception unremoved) when (KnownCauses.FileFailure(unremoved))
        {
            throw new IOException(
                $"'{path}' is left standing, {standing}: it could not be taken back as its make failed: {ReportText.Sentence(unremoved.Message)}",
                unremoved);
        }
    }

    /// <summary>How a file <see cref="CreateNew"/> made stands once it was written whole, as the words of a take-back that failed say it.</summary>
    private const string NamingItsMaker = "naming its maker";

    /// <summary>A file <see cref="CreateNew"/> made and never put in place, gone with nothing of it left: on Windows by the system as it is closed.</summary>
    private static void Abandon(FileStream made, string making)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                File.Delete(making);
            }
        }
        finally
        {
            made.Dispose();
        }
    }

    /// <summary>
    /// A file <see cref="CreateNew"/> put in place where the system removes nothing as it is closed: removed by its holder
    /// before its open is let go, and only where its name still holds the very file held (<see cref="HeldDirectory.StillHolds"/>)
    /// - one put at that name since, after another removed this one there, is that other's, never removed by its path here,
    /// and answered as left (<see cref="FileMade.AnotherStands"/>): no end of the work it was held for.
    /// </summary>
    /// <param name="native">How the directory it stands in is acted on.</param>
    /// <param name="held">The file, open.</param>
    /// <param name="path">Where it stands.</param>
    private sealed class RemovedOnClose(IHeldNative native, FileStream held, string path) : FileMade(held)
    {
        private readonly FileStream _held = held;
        private bool _another;

        public override bool AnotherStands => _another;

        protected override void LetGo()
        {
            try
            {
                _another = RemovedFrom(native, _held, path) is false;
            }
            finally
            {
                base.LetGo();
            }
        }
    }

    public Task WriteAllBytesAtomicAsync(
        string path,
        byte[] contents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contents);

        // Written whatever stop came, as every whole write's file is: the stop ends only the put in place's wait on a
        // holder, so bytes of what already happened are never dropped by a stop asked before them.
        return WholeAsync(path, stream => stream.WriteAsync(contents, CancellationToken.None).AsTask(), makeDirectory: true, cancellationToken);
    }

    public void ProtectSecretFile(string path) => _filePermissions.ProtectSecret(path);

    /// <summary>
    /// A temporary file's name beside <paramref name="path"/> (<see cref="Execution.BesideRecord.TemporaryOf"/>), its directory made where
    /// it is not there and <paramref name="makeDirectory"/> says so (<see cref="Made"/>, whose place's removal names the
    /// file): an atomic write renames the one over the other, which only one volume can do.
    /// </summary>
    private string Beside(string path, bool makeDirectory)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (makeDirectory && !string.IsNullOrEmpty(directory))
        {
            Made(directory, path);
        }

        return Execution.BesideRecord.TemporaryOf(path);
    }

    /// <summary>
    /// Renames <paramref name="source"/> over <paramref name="destination"/> in a single
    /// operation that replaces any existing file.
    /// </summary>
    /// <remarks>
    /// Checking whether the destination exists and then choosing between a replace and
    /// a move races: two writers can both see it absent, and the second move throws.
    /// One overwriting rename has no such window. Windows can still refuse the rename
    /// while another program holds the destination or the file just written - a concurrent
    /// writer, a virus scanner, an indexer - so a refusal is tried again while it can change
    /// (<see cref="ReplaceWithAsync(string, string, Action{string, string, CancellationToken}, Action{WaitTold}, TimeProvider, CancellationToken)"/>):
    /// the one wait every replace takes, which the rename itself never adds to, and which
    /// <paramref name="cancellationToken"/> - the stop of the whole write's caller - ends, as the asynchronous form's
    /// caller's ends it. The wait holds no thread between tries: a tree sync writes thousands of files, and the parallel
    /// legs above it are sharing the thread pool, so a blocked wait would make a hold on one file look like a stall in every
    /// other leg - only a synchronous whole write's caller holds its own through it (<see cref="WrittenWhole"/>).
    /// </remarks>
    private Task ReplaceWithAsync(string source, string destination, CancellationToken cancellationToken)
        => ReplaceWithAsync(source, destination, Replace, _told, TimeProvider.System, cancellationToken);

    /// <summary>
    /// Renames <paramref name="source"/> over <paramref name="destination"/> through <paramref name="replace"/> - a file
    /// over whatever file is there, or a directory moved whole to where none is (<see cref="MoveDirectoryAsync"/>) - trying
    /// again while the refusal can change (<see cref="Retrying"/>): for as long as another program holds the file there,
    /// the file just written or an entry of the directory moved - a holder Windows reports by a sharing or a lock
    /// violation, or one a look at either file, or at each entry of the directory, finds - each wait told, the held entry
    /// named; for as long as Windows denies the rename (ERROR_ACCESS_DENIED) though this user lacks no right to it
    /// (<see cref="WindowsHolds.RightMissing"/>), as it does over a file another program is deleting, and of a program that ran
    /// from it, or a holder a move of Windows' own met, gone before the look; at once where a right is missing - a read-only
    /// file, a file or a folder this user may not change - for no wait gives one; and once more after any other refusal,
    /// which is raised where it meets the same state again. A directory
    /// standing at the destination is refused at once: no wait moves it. No count of tries ends it - an indexer holding a
    /// file for two minutes is waited out - and the last refusal is raised as it was raised where the tries end. The first
    /// rename is made whatever <paramref name="cancellationToken"/> says, so what is written of what already happened is put in
    /// place; the stop ends only a wait after a refused rename, said as the stop that left the destination as it was, with
    /// what the rename waited on (<see cref="StoppedLeavingException.LeftUndone"/>). A rename the system ends as aborted -
    /// ERROR_OPERATION_ABORTED, which the runtime raises as a stop whoever asked for one, of Windows' own move as of a failed
    /// Windows file call - is read as every failed Windows file call is
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>): the stop of <paramref name="cancellationToken"/>
    /// where it is cancelled, raised at once as the stop that left the destination as it was, no wait told; while it stands,
    /// no stop anyone asked for but a refusal like any other, said in Windows' words, so whoever reads the rename's failure
    /// as a failure - a take-out that leaves the file marked, a write that fails naming it - reads it so, and no command ends
    /// as interrupted for it.
    /// </summary>
    /// <param name="source">The file to put in place, or the directory to move.</param>
    /// <param name="destination">Where to put it.</param>
    /// <param name="replace">
    /// Renames the one over the other once, handed <paramref name="cancellationToken"/> as its caller's stop
    /// (<see cref="Replace"/>, or <see cref="Directory.Move"/> for a directory, which takes none): a test's where it stands
    /// in for the rename.
    /// </param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits: a test's where it stands in for the clock.</param>
    /// <param name="cancellationToken">Stops it, in a wait after a refused rename or where the system aborts the rename; none where the put must stand whatever stop came, as <see cref="IFileSystem.WriteAtomic"/> says.</param>
    /// <exception cref="StoppedLeavingException">
    /// <paramref name="cancellationToken"/> stopped it, as it waited to try again or as the system aborted the rename: the
    /// destination as it was, and what it waited on, or the abort, said.
    /// </exception>
    /// <exception cref="IOException">The rename was refused, the system's abort of it while the caller's stop stands among the refusals.</exception>
    internal static async Task ReplaceWithAsync(
        string source,
        string destination,
        Action<string, string, CancellationToken> replace,
        Action<WaitTold> told,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(replace);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(clock);

        Exception? refusal = null;
        var end = await Retrying.RunAsync(
            (_, _) => Task.FromResult(Tried()),
            FileHolds.Watch($"the rename over '{destination}'", told, FirstReplaceWait, clock, [source, destination]),
            cancellationToken).ConfigureAwait(false);

        if (end.Kind == RetryEndKind.Done)
        {
            return;
        }

        // The first rename is always tried, so a stop ends only a wait after a refused one - leaving the destination as it
        // was, which is said, with what the rename waited on, never a stop that says nothing of the put it left undone.
        if (end.Kind == RetryEndKind.Cancelled)
        {
            throw StoppedLeavingException.LeftUndone(
                $"nothing was put at '{destination}', which stands as it stood: the stop came as the put waited to try again - {end.Failure ?? refusal?.Message.TrimEnd('.')}",
                cancellationToken);
        }

        ExceptionDispatchInfo.Throw(refusal ?? throw new InvalidOperationException($"the rename over '{destination}' ended {end.Kind} without a refusal"));

        RetryTry<bool> Tried()
        {
            try
            {
                replace(source, destination, cancellationToken);
                return new RetryTry<bool>.Done(true);
            }
            catch (OperationCanceledException aborted)
            {
                // The system ended the rename - Windows' own move's abort, which the runtime raises as a stop whoever asked
                // for one, among it: the caller's stop only where its own is given - said, as a stop in the wait is, as what
                // it left undone, and why - else a refusal like any other.
                var read = Aborted(aborted, destination, cancellationToken);

                return read is IOException refused
                    ? Refused(refused)
                    : throw StoppedLeavingException.LeftUndone(
                        $"nothing was put at '{destination}', which stands as it stood: the stop came as the system ended the rename - {read.Message.TrimEnd('.')}",
                        cancellationToken);
            }
            catch (Exception refused) when (KnownCauses.FileFailure(refused))
            {
                return Refused(refused);
            }
        }

        RetryTry<bool> Refused(Exception refused)
        {
            refusal = refused;

            if (Directory.Exists(destination))
            {
                return new RetryTry<bool>.Final(refused.Message);
            }

            var ofTheRename = refused.Data.Contains(OfTheRename);

            return WaitsOn(refused, source, destination, ofTheRename) is { } cause ? new RetryTry<bool>.Passing(cause, After: null)
                : OperatingSystem.IsWindows() && ofTheRename ? new RetryTry<bool>.Final(refused.Message)
                : new RetryTry<bool>.Failed(refused.Message, $"{refused.GetType().Name} {refused.HResult}: {refused.Message} - {StateOf(source)} - {StateOf(destination)}");
        }
    }

    /// <summary>
    /// What a rename to <paramref name="destination"/> that the system ended as aborted is -
    /// <paramref name="aborted"/>, which the runtime raises as a stop whoever asked for one: on Windows its error,
    /// ERROR_OPERATION_ABORTED, read as every failed Windows file call is
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>) - the stop of <paramref name="cancellationToken"/>,
    /// the caller's own, where it is cancelled; else a refusal in Windows' own words naming the destination, as every other
    /// refusal of the rename is said. Elsewhere, where no rename is ended so, a refusal in its own words, as of a call that
    /// takes no stop: the caller's own is raised by its wait.
    /// </summary>
    private static Exception Aborted(OperationCanceledException aborted, string destination, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return Win32Files.Failed(Win32Files.OperationAborted, Path.GetFullPath(destination), cancellationToken);
        }

        return new IOException(aborted.Message, aborted);
    }

    /// <summary>
    /// What a rename over <paramref name="destination"/> refused as <paramref name="refused"/> says waits on, as a line says it;
    /// null where no wait changes it: the one rule of every whole write's put in place, by a path here and by a held
    /// directory's handle (<see cref="HeldDirectory.Write"/>). Another program's hold (<see cref="HolderOf"/>), and a denial of
    /// the rename itself where this user lacks no right to it (<see cref="WindowsHolds.RightMissing"/>).
    /// </summary>
    /// <param name="refused">What the rename raised.</param>
    /// <param name="source">What was to be put in place; null where the caller holds it open itself, so nothing about it is asked.</param>
    /// <param name="destination">Where it was to go.</param>
    /// <param name="ofTheRename">Whether the rename itself raised it, never a look made in the same try.</param>
    internal static string? WaitsOn(Exception refused, string? source, string destination, bool ofTheRename)
    {
        if (HolderOf(refused, source, destination) is { } held)
        {
            return held;
        }

        if (!OperatingSystem.IsWindows() || !ofTheRename || refused is not UnauthorizedAccessException)
        {
            return null;
        }

        var full = Path.GetFullPath(destination);

        return WindowsHolds.RightMissing(source is null ? null : Path.GetFullPath(source), full, source is not null && Directory.Exists(source))
            ? null
            : $"another program runs, deletes or held '{full}'{(source is null ? string.Empty : ", or what goes there")}, for this user lacks no right to it ({refused.Message.TrimEnd('.')})";
    }

    /// <summary>
    /// What a wait says another program holds, where <paramref name="refused"/> - a refused rename of
    /// <paramref name="source"/> over <paramref name="destination"/> - was refused for one: on Windows, the entry a look finds
    /// held, with what holds it - at either file, or, for a directory moved whole, which Windows refuses while any entry in it
    /// is held, at the directory and each entry under it (<see cref="HeldUnder"/>); or, where Windows said a sharing or a lock
    /// violation and the holder let go before the look, what Windows refused, in its own words - the one its refusal names
    /// (<see cref="Win32Files.RefusedPath"/>): the source where the rename's open of it was refused, the destination where the
    /// rename itself was - and, where it names none, as the runtime's own move names none, the directory moved, or either of
    /// the two files. None elsewhere, where a rename is never refused for another program's hold.
    /// </summary>
    private static string? HolderOf(Exception refused, string? source, string destination)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var full = (Source: source is null ? null : Path.GetFullPath(source), Destination: Path.GetFullPath(destination));
        var directory = full.Source is not null && Directory.Exists(full.Source);
        var held = directory
            ? HeldUnder(full.Source!, CancellationToken.None).FirstOrDefault()
            : (full.Source is null ? null : WindowsHolds.Held(full.Source, isDirectory: false)) ?? WindowsHolds.Held(full.Destination, isDirectory: false);

        if (held is { } found)
        {
            return Holds($"'{found.Path}'", found.Reason);
        }

        if (refused is not IOException io || !WindowsHolds.HeldBy(io))
        {
            return null;
        }

        return Holds(
            Win32Files.RefusedPath(io) is { } named ? $"'{named}'" : directory ? $"'{full.Source}'" : full.Source is null ? $"'{full.Destination}'" : $"'{full.Source}' or '{full.Destination}'",
            io.Message);

        static string Holds(string held, string reason) => $"another program holds {held} ({reason.TrimEnd('.')})";
    }

    /// <summary>
    /// What a refused rename met at <paramref name="path"/>, which tells one refusal's state from another's: its length and
    /// its last write where a file stands there, else that none does.
    /// </summary>
    private static string StateOf(string path)
    {
        try
        {
            var file = new FileInfo(path);

            return file.Exists
                ? $"{file.Length.ToString(CultureInfo.InvariantCulture)} bytes written at {file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)}"
                : "no file";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"unread ({ex.Message})";
        }
    }

    /// <summary>
    /// Renames <paramref name="source"/> over <paramref name="destination"/> once: on Windows as POSIX does, so a file a
    /// reader holds open is replaced all the same and the reader goes on reading the old one, as on every other system -
    /// a record is streamed while it is read, and a writer may replace it meanwhile - and Windows' own way where the volume
    /// cannot (<see cref="Win32Files.TryReplace(string, string, CancellationToken)"/>). A refusal is raised at once; the
    /// wait is the caller's.
    /// </summary>
    /// <param name="source">The file to put in place.</param>
    /// <param name="destination">Where to put it.</param>
    /// <param name="stop">The caller's own stop, which alone makes the system's abort of the rename a stop.</param>
    internal static void Replace(string source, string destination, CancellationToken stop)
        => Renaming(() => Replaced(source, destination, stop));

    /// <summary>The key of a denial's data that says the rename itself was denied (<see cref="Renaming"/>), never a look made in the same try.</summary>
    private const string OfTheRename = "ofTheRename";

    /// <summary>
    /// Runs <paramref name="rename"/>, marking a denial of it as the rename's own: what the wait reads this user's rights for
    /// (<see cref="WindowsHolds.RightMissing"/>), for a look its caller makes in the same try needs others.
    /// </summary>
    internal static void Renaming(Action rename)
    {
        try
        {
            rename();
        }
        catch (UnauthorizedAccessException denied)
        {
            denied.Data[OfTheRename] = true;
            throw;
        }
    }

    /// <summary>The rename of <see cref="Replace"/>.</summary>
    private static void Replaced(string source, string destination, CancellationToken stop)
    {
        if (OperatingSystem.IsWindows() && Win32Files.TryReplace(Path.GetFullPath(source), Path.GetFullPath(destination), stop))
        {
            return;
        }

        File.Move(source, destination, overwrite: true);
    }

    /// <summary>
    /// Removes a temporary file. A cleanup failure must never replace the failure that
    /// caused it: losing "there is not enough space on the disk" behind "cannot access
    /// the temporary file" sends the reader after the wrong problem entirely.
    /// </summary>
    /// <summary>Removes a temporary file where one is there, raising why it cannot be.</summary>
    private static void Remove(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

}
