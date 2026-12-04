using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The one file system of the tool, which shows isolated work's own view of the machine while the tool acts for that work
/// (<see cref="PhaseIsolation"/>): then nothing is in a hidden place (<see cref="HiddenPlaces"/>), whichever way a path
/// leads into one or through one, whether something is there or not. So no file that such work writes - a link, a record,
/// a makefile - has the tool read for it, or tell by what it then does, what that work is kept from itself. Held nowhere, it
/// is the whole file system.
/// </summary>
/// <remarks>
/// What is asked of a path is walked afresh, by handles, before the system is asked anything of it, nothing kept from one
/// question to the next: what isolated work leaves running, and another leg's work, write on while the tool asks. Each
/// question is then asked of what the walk holds - whether something is there and what, how it stands and when it was
/// written, what a directory lists, a file opened - never of the path again, so nothing put on the way between the two
/// reaches a hidden place, nor another machine. What hands on what is in a file, or where one is, is told again by what the
/// system reached: a file opened, before a byte of it is read or copied, and the name the system gives what it holds. What
/// is written, moved or removed is what the tool's own rules name, and passes through, as does what is asked of a directory
/// that is held open with no link on its way. A name that is no UTF-8, which Linux keeps, a listing hands on by its bytes
/// escaped (<see cref="HeldName.Said"/>), as no text names it, and asks how its file stands by them; a directory so named is
/// walked into by them; a link so named is followed nowhere.
/// </remarks>
/// <param name="whole">The whole file system.</param>
/// <param name="dosDevice">
/// What a drive letter's device is linked to (<see cref="SpeltPath.DosDeviceOf"/>), which says whether the letter is another
/// machine's; the system's own where left out, or what a test stands in for it, as no test maps a drive.
/// </param>
public sealed class IsolatedFiles(IFileSystem whole, Func<string, string?>? dosDevice = null) : IFileSystem
{
    private readonly ConditionalWeakTable<HeldIsolation, HiddenPlaces> _hidden = [];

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
    /// <remarks>Where the walk led, its links followed as far as a hidden place: from there on, as it is spelt.</remarks>
    public string ResolveLinks(string path) => Asked(path, itself: false, whole.ResolveLinks, reach => reach.Path);

    /// <inheritdoc/>
    /// <remarks>Where the walk led, as <see cref="ResolveLinks(string)"/>; a link whose following ends in a hidden place is not told.</remarks>
    public string ResolveLinks(string path, Action<string, string> followed)
        => Asked(path, itself: false, one => whole.ResolveLinks(one, followed), reach => reach.Path, followed);

    /// <inheritdoc/>
    public void CreateDirectory(string path) => whole.CreateDirectory(path);

    /// <inheritdoc/>
    public void DeleteFile(string path) => whole.DeleteFile(path);

    /// <inheritdoc/>
    public string TemporaryDirectory => whole.TemporaryDirectory;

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
    public void ReplaceFile(string source, string destination) => whole.ReplaceFile(source, destination);

    /// <inheritdoc/>
    public void DeleteDirectory(string path) => whole.DeleteDirectory(path);

    /// <inheritdoc/>
    public void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        => whole.EmptyDirectory(path, keeping, cancellationToken);

    /// <inheritdoc/>
    public void MoveDirectory(string source, string destination) => whole.MoveDirectory(source, destination);

    /// <inheritdoc/>
    public bool IsLink(string path) => Asked(path, itself: true, whole.IsLink, reach => reach.Kind == PathKind.Link);

    /// <inheritdoc/>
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
        catch (IOException)
        {
            // A link on the way to it that leads nowhere, or one the walk cannot follow, which is no hidden place, as the
            // system may still follow it (LinkWalk.Nowhere): this tells nothing hidden there.
            return false;
        }
    }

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

        var total = 0L;

        try
        {
            if (DirectoryAt(places, path) is not { } reach)
            {
                return 0;
            }

            // What cannot be read counts as nothing, as the whole file system counts it: a directory in it, a file in it, and
            // the directory itself.
            foreach (var met in Below(places, reach, path, recursive: true, hidden: null, CancellationToken.None))
            {
                if (met.Step.Kind == HeldWalkKind.Met && met.Directory == false)
                {
                    total += Told(() => Standing(met.Step)?.Length ?? 0);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        return total;

        static long Told(Func<long> length)
        {
            try
            {
                return length();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 0;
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
    public IEnumerable<string> EnumerateDirectoryLinks(string path)
        => Listed(path, () => whole.EnumerateDirectoryLinks(path), (places, reach) => DirectoryLinks(places, reach, path));

    /// <inheritdoc/>
    public IReadOnlyList<string> RemoveJunctions(string path) => whole.RemoveJunctions(path);

    /// <inheritdoc/>
    /// <remarks>
    /// The directory, then every entry below it, each asked of by its handle's directory as a deletion opens it; none in a
    /// hidden place.
    /// </remarks>
    public IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
    {
        if (Held(path) is not { } places)
        {
            return whole.FindHeld(path, cancellationToken);
        }

        HeldReach? reach;

        try
        {
            reach = DirectoryAt(places, path);
        }
        catch (IOException)
        {
            return [];
        }

        if (reach is null)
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
    public IEnumerable<string> EnumerateDirectories(string path)
        => Listed(path, () => whole.EnumerateDirectories(path), (places, reach) => Directories(places, reach, path));

    /// <inheritdoc/>
    /// <remarks>
    /// Opened by the directory the walk holds it in, as itself - a link put in its place since refused, and anything but a
    /// regular file refused before a byte is read - and held to what is hidden by the name the system gives what it opened.
    /// </remarks>
    public Stream OpenRead(string path)
    {
        if (Held(path) is not { } places)
        {
            return whole.OpenRead(path);
        }

        Stream opened;

        using (var reach = places.Reach(path, itself: false))
        {
            opened = reach switch
            {
                { Hidden: true } or { Kind: PathKind.None } => throw NoFile(path),
                { Kind: PathKind.Directory } => throw new UnauthorizedAccessException($"Access to the path '{path}' is denied."),
                { Parent: { } parent, Name: { } name } => parent.OpenRead(name),
                _ => throw NoFile(path),
            };
        }

        try
        {
            return places.Holding(whole.FinalPathOf(opened)) is null ? opened : throw NoFile(path);
        }
        catch
        {
            opened.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public string FinalPathOf(Stream opened) => whole.FinalPathOf(opened);

    /// <inheritdoc/>
    /// <remarks>The name the system gives what the walk holds, told only where that is no hidden place.</remarks>
    public string FinalPathAt(string path)
    {
        if (Held(path) is not { } places)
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
    public HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => whole.Hold(anchor, directory, make, asked);

    /// <inheritdoc/>
    public IAppendFile OpenForAppend(string path) => whole.OpenForAppend(path);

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
    public void WriteAtomic(string path, Action<Stream> write) => whole.WriteAtomic(path, write);

    /// <inheritdoc/>
    public void ProtectSecretFile(string path) => whole.ProtectSecretFile(path);

    /// <summary>
    /// What is hidden while isolation is held; <see langword="null"/> where none is, or <paramref name="path"/> names nothing,
    /// which the whole file system says.
    /// </summary>
    private HiddenPlaces? Held(string path)
        => PhaseIsolation.Held is { } held && !string.IsNullOrWhiteSpace(path) && !path.Contains('\0', StringComparison.Ordinal) ? _hidden.GetValue(held, OfHeld) : null;

    private HiddenPlaces OfHeld(HeldIsolation held)
    {
        var profile = held.Isolation.Profile;

        return new HiddenPlaces(whole, profile.Hidden, [.. profile.Writes.Select(write => write.Path), .. profile.Reads], dosDevice);
    }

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

    /// <summary>Whether what <paramref name="path"/> leads to is what <paramref name="what"/> asks: nothing is where it cannot be told.</summary>
    private bool Is(string path, Func<string, bool> unheld, Func<HeldReach, bool> what)
    {
        try
        {
            return Asked(path, itself: false, unheld, what);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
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
    private static IEnumerable<WrittenFile> Written(HiddenPlaces places, HeldReach reach, string path)
    {
        foreach (var met in Below(places, reach, path, recursive: true, hidden: null, CancellationToken.None))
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
            var anyBelow = places.AnyBelow(reach.Named);

            bool IsHidden(string relative) => anyBelow && places.Holding(Path.Join(reach.Named, relative)) is not null;

            foreach (var step in HeldDirectory.Walk(reach.Directory!, (entry, relative) => recursive && !IsHidden(Path.Join(relative, entry.Said)), cancellationToken))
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

    /// <summary>
    /// Whether the entry a walk met is a directory, as the whole file system lists it: a link by what its own listing says of
    /// it, as Windows' does, and else by where it leads, walked - and one that leads to a hidden place, which would say what
    /// is there, or that the walk will not follow elsewhere, is neither, and so in no list. A link that cannot be followed is no directory, as the runtime takes one; so is
    /// a link whose name is no UTF-8 (<see cref="HeldName.Bytes"/>), by which no walk goes.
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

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
