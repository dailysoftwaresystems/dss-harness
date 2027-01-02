using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The one file system of the tool, which shows isolated work's own view of the machine while the tool acts for that work
/// (<see cref="PhaseIsolation"/>): then nothing is in a hidden place (<see cref="HiddenPlaces"/>), whichever way a path
/// leads into one or through one, whether something is there or not. So no file that such work writes - a link, a record,
/// a makefile - has the tool read for it, or tell by what it then does, what that work is kept from itself. Held nowhere, it
/// is the whole file system.
/// </summary>
/// <remarks>
/// What is asked of a path is walked afresh, by handles, before the system is asked anything of it, no answer kept from one
/// question to the next: what isolated work leaves running, and another leg's work, write on while the tool asks. Each
/// question is then asked of what the walk holds - whether something is there and what, how it stands and when it was
/// written, what a directory lists, a file opened - never of the path again, so nothing put on the way between the two
/// reaches a hidden place, nor another machine. What hands on what is in a file, or where one is, is told again by what the
/// system reached: a file opened, before a byte of it is read or copied, and the name the system gives what it holds. What
/// is written, moved or removed is what the tool's own rules name, and passes through, as does what is asked of a directory
/// that is held open with no link on its way. A name that is no UTF-8, which Linux keeps, a listing hands on by its bytes
/// escaped (<see cref="HeldName.Said"/>), as no text names it, and asks how its file stands by them; a directory so named is
/// walked into by them; a link so named is followed nowhere.
/// <para>
/// A place past which the walk cannot see (<see cref="UntoldPathException"/>) is answered as the whole file system answers
/// this process for the same place, by the one contract of <see cref="IFileSystem"/>: where that answers what it may not
/// look at - no file and no directory there, nothing counted in a measure, a link through it no directory in a list - so
/// does this - a file failure or such a place, taken as one rule (<see cref="KnownCauses.FileFailureOrUntoldPlace"/>) and
/// answered by one receiver (<see cref="AsTheWholeFileSystemAnswers{T}"/>); where
/// that raises - what is there itself, where it leads, a list of it - this
/// raises, naming the place. Where the system may still follow what the walk cannot - a link whose target this
/// process may not read, or that says what is no path here - the whole file system may answer what is past it; this answers nothing there, never what lies
/// past a place that may be hidden.
/// </para>
/// </remarks>
/// <param name="whole">
/// The whole file system. What Windows says of where a place is - whether a drive letter is another machine's, and what a
/// place really opens - is the held isolation's own (<see cref="PhaseIsolation.Enter(Processes.ProcessIsolation, IWindowsPlaces)"/>),
/// the one every path read while it is held is judged by, its hidden places among them: no other is given here, so the two
/// can never differ.
/// </param>
public sealed class IsolatedFiles(IFileSystem whole) : IFileSystem
{
    private readonly ConditionalWeakTable<HeldIsolation, Told> _hidden = [];

    /// <inheritdoc/>
    public bool FileExists(string path) => Is(path, whole.FileExists, reach => reach.Kind == PathKind.File);

    /// <inheritdoc/>
    public bool DirectoryExists(string path) => Is(path, whole.DirectoryExists, reach => reach.Kind == PathKind.Directory);

    /// <inheritdoc/>
    public PathKind KindOf(string path) => KindOf(path, linkKind: false);

    /// <inheritdoc/>
    /// <remarks>
    /// Asked of what the one walk holds: what it reached, as itself; where a link's kind of its own is asked, how the entry
    /// stands itself, read once by the directory held that it is in (<see cref="HeldReach.Standing"/>), never by its path
    /// again. Where nothing is hidden, the same question of the whole file system.
    /// </remarks>
    public PathKind KindOf(string path, bool linkKind)
        => Asked(path, itself: true, one => linkKind ? whole.KindOf(one, linkKind: true) : whole.KindOf(one), reach => linkKind ? OwnKind(reach) : reach.Kind);

    /// <inheritdoc/>
    /// <remarks>
    /// Asked of what the one walk reached, every link followed as far as a hidden place, as it stands itself, read by the
    /// directory held that it is in (<see cref="HeldReach.Standing"/>): a hidden place answers as nothing there does. Where
    /// nothing is hidden, the same question of the whole file system.
    /// </remarks>
    public bool IsSpecialFile(string path)
        => Asked(path, itself: false, whole.IsSpecialFile, reach => reach.Standing() is { Regular: false, Directory: false, Link: false });

    /// <inheritdoc/>
    /// <remarks>
    /// Where something is hidden, by the one walk every path is read by while it is (<see cref="PathContainment.EndsAtNothing"/>):
    /// a hidden place answers as nothing there does. Where nothing is hidden, the same question of the whole file system.
    /// </remarks>
    public bool OpensNothing(string path) => Held(path) is null ? whole.OpensNothing(path) : PathContainment.EndsAtNothing(this, path);

    /// <inheritdoc/>
    /// <remarks>Where the walk led, its links followed as far as a hidden place: from there on, as it is spelt.</remarks>
    public string ResolveLinks(string path) => Asked(path, itself: false, whole.ResolveLinks, reach => reach.Path);

    /// <inheritdoc/>
    /// <remarks>Where the walk led, as <see cref="ResolveLinks(string)"/>; a link whose following ends in a hidden place is not told.</remarks>
    public string ResolveLinks(string path, Action<string, string> followed)
        => Asked(path, itself: false, one => whole.ResolveLinks(one, followed), reach => reach.Path, followed);

    /// <inheritdoc/>
    /// <remarks>Where the walk led, as <see cref="ResolveLinks(string)"/>, its names taken as the system takes a path handed it as it stands.</remarks>
    public OpenedPath Opened(string spelt, string directory)
    {
        if (Held(spelt) is not { } places)
        {
            return whole.Opened(spelt, directory);
        }

        return OpenedPath.Walked(lookingIn =>
        {
            using var reach = places.Opened(spelt, directory, lookingIn);

            return reach.Path;
        });
    }

    /// <inheritdoc/>
    public void CreateDirectory(string path) => whole.CreateDirectory(path);

    /// <inheritdoc/>
    public IDisposable MadeOnce(string place) => whole.MadeOnce(place);

    /// <inheritdoc/>
    public void DeleteFile(string path) => whole.DeleteFile(path);

    /// <inheritdoc/>
    public string TemporaryDirectory => whole.TemporaryDirectory;

    public IReadOnlyList<string> LocalDrives() => whole.LocalDrives();

    /// <inheritdoc/>
    /// <remarks>Copied from the file opened (<see cref="OpenRead"/>), which is told before a byte of it is copied.</remarks>
    public string CopyToTemporaryFile(string path)
    {
        using var opened = OpenRead(path);

        return whole.CopyToTemporaryFile(opened);
    }

    /// <inheritdoc/>
    public string CopyToTemporaryFile(Stream opened) => whole.CopyToTemporaryFile(opened);

    /// <inheritdoc/>
    /// <remarks>Copied from the file opened (<see cref="OpenRead"/>), which is told before a byte of it is copied.</remarks>
    public void CopyFile(string source, string destination, bool overwrite = false)
    {
        using var opened = OpenRead(source);

        whole.CopyFile(opened, destination, overwrite);
    }

    /// <inheritdoc/>
    public void CopyFile(Stream opened, string destination, bool overwrite = false) => whole.CopyFile(opened, destination, overwrite);

    /// <inheritdoc/>
    public Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        => whole.ReplaceFileAsync(source, destination, cancellationToken);

    /// <inheritdoc/>
    public void DeleteDirectory(string path) => whole.DeleteDirectory(path);

    /// <inheritdoc/>
    public void CreateDirectoryLink(string path, string target) => whole.CreateDirectoryLink(path, target);

    /// <inheritdoc/>
    public void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        => whole.EmptyDirectory(path, keeping, cancellationToken);

    /// <inheritdoc/>
    public Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        => whole.MoveDirectoryAsync(source, destination, cancellationToken);

    /// <inheritdoc/>
    public bool IsLink(string path) => Asked(path, itself: true, whole.IsLink, reach => reach.Kind == PathKind.Link);

    /// <inheritdoc/>
    /// <remarks>
    /// Walked as every question is (<see cref="HiddenPlaces.Of"/>). Links on the way that lead round to one still being
    /// followed lead nowhere - the system, following them, opens nothing there either (<see cref="LinkCycleException"/>) - so
    /// nothing there is hidden: raised only once every place the walk took still stands where it was judged, so a cycle met
    /// in a directory swapped since is raised as moved, never answered. Every other walk that cannot tell where the path
    /// leads - a link the walk cannot follow, which the system may still follow, a directory or a root this process may not
    /// pass or hold, a name the system will not give - is raised as the walk raised it, never answered "not hidden": the
    /// unsafe answer, which a caller would act on.
    /// </remarks>
    public bool IsHidden(string path)
    {
        if (Held(path) is not { } places)
        {
            return false;
        }

        try
        {
            return places.Of(path, itself: true).Hidden;
        }
        catch (LinkCycleException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    /// <remarks>By the hidden places' names alone, as this file system's own lists leave an entry out: a link that leads into one is an entry of its own, which whoever walks never follows.</remarks>
    public Func<string, bool>? HiddenBelow(string directory)
    {
        if (Held(directory) is not { } places)
        {
            return null;
        }

        using var reach = places.Reach(directory, itself: false);

        return reach.Hidden || reach.Kind != PathKind.Directory ? throw NoDirectory(directory) : HiddenBelow(places, reach.Named);
    }

    /// <summary>Whether an entry, by its path below the directory the system names <paramref name="named"/>, is in a hidden place's name; null where no hidden place is below it.</summary>
    private static Func<string, bool>? HiddenBelow(HiddenPlaces places, string named)
        => places.AnyBelow(named) ? relative => places.Holding(Path.Join(named, relative)) is not null : null;

    /// <inheritdoc/>
    /// <remarks>
    /// Read of the link the walk holds, by its handle in the directory it is in (<see cref="HeldDirectory.LinkOf(string)"/>), never of the
    /// path again: a link in a hidden place, or beyond one, says nothing, as the walk reaches nothing there.
    /// </remarks>
    public string? SymbolicLinkTarget(string path)
        => Asked(path, itself: true, whole.SymbolicLinkTarget, reach =>
        {
            if (reach.Kind != PathKind.Link || reach.Parent is not { } parent || reach.Name is not { } name)
            {
                return null;
            }

            return LinkPaths.StoredTarget(parent.LinkOf(name));
        });

    /// <inheritdoc/>
    public long DirectorySize(string path)
    {
        if (Held(path) is not { } places)
        {
            return whole.DirectorySize(path);
        }

        // The one rule of a reader that lists a directory it was told of, as the whole file system measures by it: none there,
        // nothing; a look that failed, listed, so what kept it is raised.
        if (!this.IsDirectoryOrUnlooked(path))
        {
            return 0;
        }

        var total = 0L;
        var reach = places.Reach(path, itself: false);

        if (reach.Hidden || reach.Kind != PathKind.Directory)
        {
            reach.Dispose();
            return 0;
        }

        if (reach.Directory is null)
        {
            reach.Dispose();
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }

        // As the whole file system measures it: the look at the directory and its listing raised where they fail, never a size
        // of nothing; what cannot be read below it - a directory in it, a file in it - counts as nothing.
        foreach (var met in Below(places, reach, path, recursive: true, hidden: null, CancellationToken.None))
        {
            if (met.Step.Kind == HeldWalkKind.Met && met.Directory == false)
            {
                total += Told(() => Standing(met.Step)?.Length ?? 0);
            }
        }

        return total;

        static long Told(Func<long> length)
        {
            try
            {
                return length();
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                return AsTheWholeFileSystemAnswers(ex, 0L);
            }
        }
    }

    /// <inheritdoc/>
    public DiskSpace SpaceAt(string path) => whole.SpaceAt(path);

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateFiles(string path, bool recursive)
        => Listed(path, () => whole.EnumerateFiles(path, recursive), (places, reach) => Files(places, reach, path, recursive, hidden: null));

    /// <inheritdoc/>
    /// <remarks>
    /// Told by the one walk of the list (<see cref="Below"/>), over what it holds, nothing past the entry opened, no path
    /// looked at again: an entry in a hidden place's name; and where the listing says no standing of an entry's own, as on
    /// Linux and macOS, a link the walk of links finds leads into one, or will not follow elsewhere - into <c>/proc</c> or
    /// <c>/sys</c> on Linux, to a file by its number on macOS (<see cref="IsDirectory"/>). Windows' listing says how a link
    /// stands, a file's or a directory's, by which it is listed and never told.
    /// </remarks>
    public IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return Listed(path, () => whole.EnumerateFiles(path, recursive, hidden), (places, reach) => Files(places, reach, path, recursive, hidden));
    }

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
    {
        ArgumentNullException.ThrowIfNull(unread);

        return Listed(path, () => whole.EnumerateReachableFiles(path, unread), (places, reach) => Reachable(places, reach, path, unread));
    }

    /// <inheritdoc/>
    public IEnumerable<WrittenFile> EnumerateWrittenFiles(string path)
        => Listed(path, () => whole.EnumerateWrittenFiles(path), (places, reach) => Written(places, reach, path));

    /// <inheritdoc/>
    public (IReadOnlyList<WrittenFile> Files, IReadOnlyList<string> Directories) ListWritten(string path)
        => Held(path) is null
            ? whole.ListWritten(path)
            : ([.. Listed(path, () => [], (places, reach) => Written(places, reach, path, recursive: false))], [.. EnumerateDirectories(path).Where(directory => !IsLink(directory))]);

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateDirectoryLinks(string path)
        => Listed(path, () => whole.EnumerateDirectoryLinks(path), (places, reach) => DirectoryLinks(places, reach, path));

    /// <inheritdoc/>
    public IReadOnlyList<string> RemoveJunctions(string path) => whole.RemoveJunctions(path);

    /// <inheritdoc/>
    /// <remarks>
    /// The directory, then every entry below it, each asked of by its handle's directory as a deletion opens it; none in a
    /// hidden place. A way that cannot be walked raises, an <see cref="IOException"/> and an
    /// <see cref="UnauthorizedAccessException"/> alike, as the contract does - never answered as nothing held, which would
    /// let a deletion go on to stop part-way: its caller says the place could not be looked through instead.
    /// </remarks>
    public IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
    {
        if (Held(path) is not { } places)
        {
            return whole.FindHeld(path, cancellationToken);
        }

        if (DirectoryAt(places, path) is not { } reach)
        {
            return [];
        }

        using (reach)
        {
            if (reach.Directory is not { TellsHolds: true })
            {
                return [];
            }

            var held = new List<HeldEntry>();

            // The directory itself first, then everything under it, as a deletion reaches each.
            if (reach.Parent is { } parent && reach.Name is { } name && parent.HeldBy(name, isDirectory: true) is { } itself)
            {
                held.Add(itself with { Path = path });
            }

            foreach (var met in Below(places, reach, path, recursive: true, hidden: null, cancellationToken))
            {
                switch (met.Step.Kind)
                {
                    case HeldWalkKind.Entering or HeldWalkKind.Met:
                        if (met.Step.Directory.HeldBy(met.Step.Entry.Name, met.Step.Entry.Standing?.Directory ?? met.Step.Entry.Kind == PathKind.Directory) is { } entry)
                        {
                            held.Add(entry with { Path = met.Path });
                        }

                        break;

                    case HeldWalkKind.Fell or HeldWalkKind.Unread:
                        Unreached(met.Step);
                        break;
                }
            }

            return held;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Told by the listing, as the whole file system tells it, never by a look at each entry: a git directory holds a file for each loose object.</remarks>
    public IReadOnlyList<(string Entry, bool Link)> LinksAndDirectories(string path)
        => Entries(path, () => whole.LinksAndDirectories(path), met => (met.Path, met.Step.Entry.Kind == PathKind.Link), met => met.Step.Entry.Kind is PathKind.Link or PathKind.Directory);

    /// <inheritdoc/>
    public IReadOnlyList<string> GitEntriesAndDirectories(string path)
    {
        try
        {
            return Entries(path, () => whole.GitEntriesAndDirectories(path), met => met.Path, met => met.Step.Entry.Kind == PathKind.Directory || GitFile.Names(met.Path));
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>What <paramref name="told"/> reads of each entry of a directory that <paramref name="given"/> takes; what the whole file system answers where nothing is hidden, and none where no directory is there.</summary>
    private IReadOnlyList<T> Entries<T>(string path, Func<IReadOnlyList<T>> unheld, Func<Seen, T> told, Func<Seen, bool> given)
    {
        try
        {
            return
            [
                .. Listed(path, unheld, (places, reach) => Below(places, reach, path, recursive: false, hidden: null, CancellationToken.None)
                    .Where(met => met.Step.Kind == HeldWalkKind.Met && given(met)).Select(told)),
            ];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateDirectories(string path)
        => Listed(path, () => whole.EnumerateDirectories(path), (places, reach) => Directories(places, reach, path));

    /// <inheritdoc/>
    /// <remarks>
    /// Opened by the directory the walk holds it in, as itself - a link put in its place since refused, and anything but a
    /// regular file refused before a byte is read - before the walk answers, so the pass that checks every place the walk
    /// took checks the file opened too (<see cref="HiddenPlaces.Read"/>): one moved, or swapped for another, while the walk
    /// judged it is raised, never read. No name the system gives what was opened is asked: the pass is the one check.
    /// </remarks>
    public Stream OpenRead(string path)
    {
        if (Held(path) is not { } places)
        {
            return whole.OpenRead(path);
        }

        using var reach = places.Read(path);

        return reach switch
        {
            { Opened: { } opened } => opened,
            { Hidden: false, Kind: PathKind.Directory } => throw new UnauthorizedAccessException($"Access to the path '{path}' is denied."),
            _ => throw NoFile(path),
        };
    }

    /// <inheritdoc/>
    public string FinalPathOf(Stream opened) => whole.FinalPathOf(opened);

    /// <inheritdoc/>
    /// <remarks>
    /// The name the system gives what the walk holds, told only where that is no hidden place. A path that is no whole one is
    /// refused before anything is walked, held or not, as the whole file system refuses it (<see cref="OpenedFiles.Whole"/>):
    /// the walk would read it against whatever directory is current.
    /// </remarks>
    public string FinalPathAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (Held(OpenedFiles.Whole(path)) is not { } places)
        {
            return whole.FinalPathAt(path);
        }

        using var reach = places.Reach(path, itself: false);

        var named = reach switch
        {
            { Hidden: true } or { Kind: PathKind.None } => throw NoFile(path),
            { Directory: { } directory } => directory.FinalPath(),
            { Parent: { } parent, Name: { } name } => parent.NameOf(name),
            _ => throw NoFile(path),
        };

        return places.Holding(named) is null ? named : throw NoFile(path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The whole file system's answer where the path is in no place the isolation holds; in one, the name the system gives
    /// what the walk holds there (<see cref="FinalPathAt"/>), and none where nothing is there or it is hidden, as the
    /// system opens nothing there for a process the isolation holds.
    /// </remarks>
    public string? OpensAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (Held(OpenedFiles.Whole(path)) is null)
        {
            return whole.OpensAt(path);
        }

        try
        {
            return FinalPathAt(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    /// <remarks>None where the entry is hidden, as nothing is there to a process the isolation holds.</remarks>
    public string? AliasTargetOf(string path)
    {
        if (Held(OpenedFiles.Whole(path)) is { } places)
        {
            using var reach = places.Reach(path, itself: true);

            if (reach is { Hidden: true } or { Kind: PathKind.None })
            {
                return null;
            }
        }

        return whole.AliasTargetOf(path);
    }

    /// <inheritdoc/>
    public HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => whole.Hold(anchor, directory, make, asked);

    /// <inheritdoc/>
    public IAppendFile OpenForAppend(string path) => whole.OpenForAppend(path);

    /// <inheritdoc/>
    public IAppendFile OpenExistingForAppend(string path) => whole.OpenExistingForAppend(path);

    /// <inheritdoc/>
    public Stream OpenToWrite(string path) => whole.OpenToWrite(path);

    /// <inheritdoc/>
    public FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null) => whole.CreateNew(path, contents, making, held);

    /// <inheritdoc/>
    public UnheldRemoval RemoveUnheld(string path, Func<byte[], bool> itIs) => whole.RemoveUnheld(path, itIs);

    /// <inheritdoc/>
    public string FileSystemIdOf(string path) => whole.FileSystemIdOf(path);

    /// <inheritdoc/>
    public DateTime LastWriteTimeUtc(string path)
        => Asked(path, itself: true, whole.LastWriteTimeUtc, reach => reach.Standing() is { Directory: false } standing ? standing.Written : throw NoFile(path));

    /// <inheritdoc/>
    /// <remarks>Of a directory itself: on Windows of a link made for one too, as the whole file system answers it.</remarks>
    public DateTime DirectoryLastWriteTimeUtc(string path)
        => Asked(path, itself: true, whole.DirectoryLastWriteTimeUtc, reach => reach.Standing() is { Directory: true } standing ? standing.Written : throw NoDirectory(path));

    /// <inheritdoc/>
    public FileStanding? StandingOf(string path)
        => Asked(
            path,
            itself: true,
            whole.StandingOf,
            reach => reach.Standing() is { Directory: false } standing ? new FileStanding(standing.Length, standing.Written, standing.Created) { Link = standing.Link } : null);

    /// <inheritdoc/>
    public DateTime CreationTimeUtc(string path)
        => Asked(path, itself: true, whole.CreationTimeUtc, reach => reach.Standing() is { Directory: false } standing ? standing.Created : throw NoFile(path));

    /// <inheritdoc/>
    public void SetLastWriteTimeUtc(string path, DateTime writtenUtc) => whole.SetLastWriteTimeUtc(path, writtenUtc);

    /// <inheritdoc/>
    public Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
        => whole.WriteAllBytesAtomicAsync(path, contents, cancellationToken);

    /// <inheritdoc/>
    public void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken) => whole.WriteAtomic(path, write, cancellationToken);

    /// <inheritdoc/>
    public void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        => whole.WriteAtomicIntoExisting(path, write, cancellationToken);

    /// <inheritdoc/>
    public bool WriteAtomicOver(string path, Action<Stream> write, Func<bool> stands, CancellationToken cancellationToken)
        => whole.WriteAtomicOver(path, write, stands, cancellationToken);

    /// <inheritdoc/>
    public void PutOnDisk(Stream written) => whole.PutOnDisk(written);

    /// <inheritdoc/>
    public void ProtectSecretFile(string path) => whole.ProtectSecretFile(path);

    /// <summary>
    /// What is hidden while isolation is held; <see langword="null"/> where none is, or <paramref name="path"/> names nothing,
    /// which the whole file system says.
    /// </summary>
    private HiddenPlaces? Held(string path)
        => PhaseIsolation.Held is { } held && !string.IsNullOrWhiteSpace(path) && !path.Contains('\0', StringComparison.Ordinal) ? OfHeld(held) : null;

    /// <summary>
    /// The hidden places by each name of them, and by where each has come to lead as the last command line was made: told again only
    /// where that is another (<see cref="HiddenSince"/>).
    /// </summary>
    private HiddenPlaces OfHeld(HeldIsolation held)
    {
        var profile = held.Isolation.Profile;
        var since = profile.Since.Places;

        if (_hidden.TryGetValue(held, out var told) && ReferenceEquals(told.Since, since))
        {
            return told.Places;
        }

        told = new Told(since, new HiddenPlaces(whole, held.Windows, [.. profile.Hidden, .. profile.Watched, .. since], [.. profile.Writes.Select(write => write.Path), .. profile.Reads]));
        _hidden.AddOrUpdate(held, told);

        return told.Places;
    }

    /// <summary>The hidden places as they were told, and what of them had come to be since the start by then.</summary>
    private sealed record Told(IReadOnlyList<IsolatedPath> Since, HiddenPlaces Places);

    /// <summary>
    /// What <paramref name="answer"/> says of where <paramref name="path"/> leads, walked, each link the walk follows told to
    /// <paramref name="telling"/> where something asks; what <paramref name="unheld"/> says where nothing is hidden.
    /// </summary>
    private T Asked<T>(string path, bool itself, Func<string, T> unheld, Func<HeldReach, T> answer, Action<string, string>? telling = null)
    {
        if (Held(path) is not { } places)
        {
            return unheld(path);
        }

        using var reach = places.Reach(path, itself, telling);

        return answer(reach);
    }

    /// <summary>
    /// The kind what the walk reached as itself is of, told by the one look at how it stands: nothing where nothing is, or
    /// it is hidden; a link, where links keep a kind of their own (<see cref="IHeldNative.LinksKeepAKind"/>), a directory
    /// where it stands as one, else a file; anything else as it stands.
    /// </summary>
    private static PathKind OwnKind(HeldReach reach) => reach.Standing() switch
    {
        null => PathKind.None,
        { Link: true } link when HeldDirectory.SystemNative.LinksKeepAKind => link.Directory ? PathKind.Directory : PathKind.File,
        var standing => HeldStanding.KindOf(standing),
    };

    /// <summary>
    /// Whether what <paramref name="path"/> leads to is what <paramref name="what"/> asks: nothing is where it cannot be
    /// told, past a place the walk could not see past too, as the whole file system finds nothing where it may not look.
    /// </summary>
    private bool Is(string path, Func<string, bool> unheld, Func<HeldReach, bool> what)
    {
        try
        {
            return Asked(path, itself: false, unheld, what);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return AsTheWholeFileSystemAnswers(ex, false);
        }
    }

    /// <summary>
    /// The directory <paramref name="path"/> leads to, held; <see langword="null"/> where it is hidden or none is there, or
    /// it cannot be held.
    /// </summary>
    private static HeldReach? DirectoryAt(HiddenPlaces places, string path)
    {
        var reach = places.Reach(path, itself: false);

        if (reach is { Hidden: false, Kind: PathKind.Directory, Directory: not null })
        {
            return reach;
        }

        reach.Dispose();
        return null;
    }

    /// <summary>
    /// What <paramref name="held"/> lists of the directory <paramref name="path"/> leads to, held; what <paramref name="unheld"/>
    /// lists where nothing is hidden. Where it is hidden, or no directory is there, it is not found.
    /// </summary>
    private IEnumerable<T> Listed<T>(string path, Func<IEnumerable<T>> unheld, Func<HiddenPlaces, HeldReach, IEnumerable<T>> held)
    {
        if (Held(path) is not { } places)
        {
            return unheld();
        }

        var reach = places.Reach(path, itself: false);

        try
        {
            if (reach.Hidden || reach.Kind != PathKind.Directory)
            {
                throw NoDirectory(path);
            }

            return reach.Directory is null ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.") : held(places, reach);
        }
        catch
        {
            reach.Dispose();
            throw;
        }
    }

    /// <summary>The files below <paramref name="path"/>, as the whole file system lists them; each entry left out as hidden told to <paramref name="hidden"/>, where it asks.</summary>
    private static IEnumerable<string> Files(HiddenPlaces places, HeldReach reach, string path, bool recursive, Action<string>? hidden)
    {
        foreach (var met in Below(places, reach, path, recursive, hidden, CancellationToken.None))
        {
            switch (met.Step.Kind)
            {
                case HeldWalkKind.Met when met.Directory == false:
                    yield return met.Path;
                    break;

                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    Unreached(met.Step);
                    break;
            }
        }
    }

    /// <summary>The files below <paramref name="path"/>, a directory that cannot be read told to <paramref name="unread"/> and passed by.</summary>
    private static IEnumerable<string> Reachable(HiddenPlaces places, HeldReach reach, string path, Action<string, Exception> unread)
    {
        foreach (var met in Below(places, reach, path, recursive: true, hidden: null, CancellationToken.None))
        {
            switch (met.Step.Kind)
            {
                case HeldWalkKind.Met when met.Directory == false:
                    yield return met.Path;
                    break;

                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    unread(met.Path, met.Step.Why!);
                    break;
            }
        }
    }

    /// <summary>The files below <paramref name="path"/>, each with when it was last written and how long it is; one gone since it was listed left out.</summary>
    private static IEnumerable<WrittenFile> Written(HiddenPlaces places, HeldReach reach, string path, bool recursive = true)
    {
        foreach (var met in Below(places, reach, path, recursive, hidden: null, CancellationToken.None))
        {
            switch (met.Step.Kind)
            {
                case HeldWalkKind.Met when met.Directory == false:
                    if (Standing(met.Step) is { } standing)
                    {
                        yield return new WrittenFile(met.Path, standing.Written) { Length = standing.Length };
                    }

                    break;

                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    Unreached(met.Step);
                    break;
            }
        }
    }

    /// <summary>The links below <paramref name="path"/> that are to directories, which no list goes into.</summary>
    private static IEnumerable<string> DirectoryLinks(HiddenPlaces places, HeldReach reach, string path)
    {
        foreach (var met in Below(places, reach, path, recursive: true, hidden: null, CancellationToken.None))
        {
            switch (met.Step.Kind)
            {
                case HeldWalkKind.Met when met.Directory == true && met.Step.Entry.Kind == PathKind.Link:
                    yield return met.Path;
                    break;

                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    Unreached(met.Step);
                    break;
            }
        }
    }

    /// <summary>The directories in <paramref name="path"/>, the links to directories among them.</summary>
    private static IEnumerable<string> Directories(HiddenPlaces places, HeldReach reach, string path)
    {
        foreach (var met in Below(places, reach, path, recursive: false, hidden: null, CancellationToken.None))
        {
            if (met.Step.Kind == HeldWalkKind.Met && met.Directory == true)
            {
                yield return met.Path;
            }
        }
    }

    /// <summary>
    /// Each step of a walk below the directory <paramref name="reach"/> holds (<see cref="HeldDirectory.Walk"/>), which this
    /// takes over, but for what is hidden, which is neither met nor entered: each entry's path as the caller spelt
    /// <paramref name="path"/>, and, of an entry met, whether it is a directory. Each entry met that is hidden, which is in
    /// no list, is told to <paramref name="hidden"/> by that path, where it asks: the one place that decides it, over what
    /// this walk holds. That is an entry in a hidden place's name, and where the listing says no standing of an entry's own,
    /// as on Linux and macOS, a link that leads into one or that the walk of links will not follow elsewhere, as
    /// <see cref="HiddenPlaces"/> hides a step (<see cref="IsDirectory"/>); on Windows a link is listed by how it stands.
    /// </summary>
    private static IEnumerable<Seen> Below(HiddenPlaces places, HeldReach reach, string path, bool recursive, Action<string>? hidden, CancellationToken cancellationToken)
    {
        using (reach)
        {
            var hiddenBelow = HiddenBelow(places, reach.Named);

            bool IsHidden(string relative) => hiddenBelow?.Invoke(relative) == true;

            // A directory that goes while the walk is below it is passed by, as one gone since it was listed is: the walk goes on
            // from what stands, the directory listed held anew where it leads now.
            using var anew = new Anew(places, path);

            foreach (var step in HeldDirectory.WalkWhere(reach.Directory!, (_, entry, relative) => recursive && !IsHidden(Path.Join(relative, entry.Said)), listed: null, anew.Hold, cancellationToken))
            {
                var relative = Path.Join(step.Relative, step.Entry.Said);
                var met = step.Kind == HeldWalkKind.Met;

                if (IsHidden(relative))
                {
                    if (met)
                    {
                        hidden?.Invoke(Path.Join(path, relative));
                    }

                    continue;
                }

                var directory = met ? IsDirectory(places, step, reach.Named) : null;

                if (met && directory is null)
                {
                    hidden?.Invoke(Path.Join(path, relative));
                }

                yield return new Seen(Path.Join(path, relative), directory, step);
            }
        }
    }

    /// <summary>The directory a walk began at, held anew each time the walk asks: the last such reach kept until the next, or the walk's end.</summary>
    private sealed class Anew(HiddenPlaces places, string path) : IDisposable
    {
        private HeldReach? _last;

        public HeldDirectory Hold()
        {
            _last?.Dispose();
            _last = DirectoryAt(places, path);

            return _last?.Directory ?? throw NoDirectory(path);
        }

        public void Dispose() => _last?.Dispose();
    }

    /// <summary>
    /// Whether the entry a walk met is a directory, as the whole file system lists it: a link by what its own listing says of
    /// it, as Windows' does, and else by where it leads, walked - and one that leads to a hidden place, which would say what
    /// is there, or that the walk will not follow elsewhere, is neither, and so in no list. A link that cannot be followed -
    /// past a place the walk could not see past too - is no directory, as the runtime takes one; so is a link whose name is
    /// no UTF-8 (<see cref="HeldName.Bytes"/>), by which no walk goes.
    /// </summary>
    private static bool? IsDirectory(HiddenPlaces places, HeldWalkStep step, string named)
    {
        if (step.Entry.Kind != PathKind.Link)
        {
            return step.Entry.Kind == PathKind.Directory;
        }

        if (!step.Entry.Told)
        {
            return false;
        }

        if (step.Entry.Standing is { } standing)
        {
            return standing.Directory;
        }

        try
        {
            using var led = places.ReachFrom(step.Directory, step.Directory.Path, Path.Join(named, step.Relative), step.Entry.Name);

            return led.Hidden ? null : led.Kind == PathKind.Directory;
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return AsTheWholeFileSystemAnswers(ex, false);
        }
    }

    /// <summary>
    /// What a question the whole file system answers rather than raises comes to where the walk met what this process may
    /// not look at - a file failure, or a place it could not see past (<paramref name="unseen"/>): <paramref name="nothing"/>,
    /// no file and no directory there and nothing counted, as <see cref="IFileSystem"/>'s one contract has every file system
    /// answer it. The one receiver of such a place in this file system's answers: it is answered here, never raised, and
    /// nothing past it is told.
    /// </summary>
    /// <param name="unseen">What the walk met.</param>
    /// <param name="nothing">The answer that finds nothing there.</param>
    private static T AsTheWholeFileSystemAnswers<T>(Exception unseen, T nothing) => nothing;

    /// <summary>How the entry a walk met stands itself: as its listing says, or asked of the directory it is in, by the name the listing gave it (<see cref="HeldDirectory.StandingOf(HeldName)"/>); null where it is gone.</summary>
    private static HeldStanding? Standing(HeldWalkStep step) => step.Entry.Standing ?? step.Directory.StandingOf(step.Entry);

    /// <summary>
    /// A directory a list could not go into, as the whole file system's lists meet one: one gone since it was listed, or put
    /// in place of one, is passed by, and any other raises why.
    /// </summary>
    private static void Unreached(HeldWalkStep step)
    {
        if (step.Why is not (DirectoryNotFoundException or FileNotFoundException or LinkOnTheWayException))
        {
            ExceptionDispatchInfo.Throw(step.Why!);
        }
    }

    private static FileNotFoundException NoFile(string path) => new($"Could not find file '{path}'.", path);

    private static DirectoryNotFoundException NoDirectory(string path) => new($"Could not find a part of the path '{path}'.");

    /// <summary>An entry a walk below a directory met or entered: its path as the caller spelt the directory, whether it is a directory where it was met - null where that is not told - and the step.</summary>
    /// <param name="Path">Its path.</param>
    /// <param name="Directory">Whether it is a directory, where it was met: null where it was not, or that is not told.</param>
    /// <param name="Step">The step.</param>
    private readonly record struct Seen(string Path, bool? Directory, HeldWalkStep Step);
}
