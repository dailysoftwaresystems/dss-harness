using System.Runtime.ExceptionServices;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A directory held open by its handle, reached from an anchor with no link below it, and the one owner of every file
/// operation the tool performs outside the isolation in a place isolated work writes: each open, make, removal, rename and
/// listing is done relative to the directory held - never by a path looked up again - so a link put on the way, or swapped
/// in by a command still running while the operation runs, reaches nothing. Linux and macOS by a descriptor and the C
/// library's <c>*at</c> calls, <c>O_NOFOLLOW</c> on every name (<see cref="UnixHeld"/>); Windows by a handle and
/// <c>NtCreateFile</c> relative to it, every entry opened as itself and a name surrogate refused (<see cref="WindowsHeld"/>).
/// </summary>
/// <remarks>
/// The anchor is the one place taken as it is, its links followed: a writable root of the isolation, or a place above every
/// one, which no process inside moves. Below it a link is never entered, and an entry that is one is removed, renamed or
/// replaced as itself. What a directory holds is named by its handle on Windows, by its descriptor's own link under
/// <c>/proc</c> on Linux, and on macOS by a duplicate of the descriptor held, read from its first entry - never by a path,
/// which on macOS a deep directory's outgrows, nor by a name looked up in it, which needs the right to search it where a
/// listing needs the right to read it alone. A tree is walked - listed or removed - holding one directory below the one asked at a
/// time, however deep it is, each held again as itself on the way back up (<see cref="Walk"/>). Where isolated work's view
/// asks about a path, it is walked a name at a time through directories held so (<see cref="HeldLinkWalk"/>), and what is
/// asked is asked of what the walk holds: how an entry stands, where a link leads and the name the system gives one are
/// read through the directory it is in, nothing opened that can wait or answer for another.
/// </remarks>
public sealed class HeldDirectory : IDisposable
{
    /// <summary>This system's way of acting relative to a held directory: what every directory is held by but a test's.</summary>
    internal static readonly IHeldNative SystemNative = OperatingSystem.IsWindows() ? new WindowsHeld() : new UnixHeld();

    /// <summary>
    /// Whether <paramref name="exception"/>, raised as an entry was made, opened or written, says no entry can have the name
    /// asked - more characters than this system's names or paths hold (<see cref="PathTooLongException"/>), a text or a
    /// name in it the system opens nothing by (<see cref="NoPathException"/>, as a held walk raises it), or a form this
    /// system refuses by its error alone (<see cref="IHeldNative.RefusesName"/>): the one owner of the question in the
    /// file-system layer, asked of this system's own native calls, so nothing above it asks which system it runs on.
    /// </summary>
    /// <param name="exception">What was raised.</param>
    public static bool NoEntryNamed(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is PathTooLongException or NoPathException || (exception is IOException refusal && SystemNative.RefusesName(refusal));
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, raised by a walk of a path's links or by an act on a path of this system, says the
    /// path's links lead round to one still being followed: the walk's own word (<see cref="LinkCycleException"/>), or the
    /// system's, met where the system followed the links itself (<see cref="IHeldNative.LeadsRound"/>): the one owner of the
    /// question in the file-system layer, so nothing above it asks which system it runs on nor which error that system gives.
    /// </summary>
    /// <param name="exception">What was raised.</param>
    public static bool LeadsRound(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is LinkCycleException || (exception is IOException met && SystemNative.LeadsRound(met));
    }

    /// <summary>
    /// What this system holds in no name of an entry, as its runtime says: the one set of them in the tool
    /// (<see cref="NotOneNameHere"/>), which every reader of such a name asks.
    /// </summary>
    private static readonly System.Buffers.SearchValues<char> NotInANameHere = System.Buffers.SearchValues.Create(System.IO.Path.GetInvalidFileNameChars());

    // How this directory, and every one held below it, is acted on: the system's, or what a test stands in for it.
    private readonly IHeldNative _native;
    private readonly SafeFileHandle _handle;

    private HeldDirectory(IHeldNative native, SafeFileHandle handle, string path)
        : this(native, handle, WalkedPath.Whole(path))
    {
    }

    private HeldDirectory(IHeldNative native, SafeFileHandle handle, WalkedPath path)
    {
        _native = native;
        _handle = handle;
        Reached = path;
    }

    /// <summary>The directory's path, as it was reached: the anchor, then each name below it - made where it is first asked for (<see cref="WalkedPath.Text"/>).</summary>
    public string Path => Reached.Text;

    /// <summary>The directory's path as a walk made it a name at a time, nothing of it made until it is asked for (<see cref="HeldLinkWalk"/>).</summary>
    internal WalkedPath Reached { get; private set; }

    /// <summary>
    /// Holds <paramref name="directory"/>, <paramref name="anchor"/> or below it: the anchor opened as it is, then each name
    /// below it as itself - a link refused (<see cref="LinkOnTheWayException"/>), a missing directory made where
    /// <paramref name="make"/>.
    /// </summary>
    /// <param name="anchor">The anchor, absolute: a place no isolated process moves or replaces.</param>
    /// <param name="directory">The directory, absolute, the anchor itself or below it.</param>
    /// <param name="make">Whether a directory missing on the way is made.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it; <paramref name="directory"/> where none is given.</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is not the anchor or below it.</exception>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the directory.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there, and was not to be made; or a file stands there.</exception>
    /// <exception cref="IOException">A directory could not be opened or made.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open or make one.</exception>
    internal static HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => Hold(SystemNative, anchor, directory, make, asked);

    /// <summary>
    /// <see cref="Hold(string, string, bool, string?)"/>, the directory and every one held below it acted on through
    /// <paramref name="native"/>: the seam a test stands an answer of the system's in on - a volume mounted on a directory,
    /// which no test may mount, and whose contents a removal that went into it would destroy.
    /// </summary>
    /// <param name="native">How the directories are acted on.</param>
    /// <param name="anchor">The anchor, absolute: a place no isolated process moves or replaces.</param>
    /// <param name="directory">The directory, absolute, the anchor itself or below it.</param>
    /// <param name="make">Whether a directory missing on the way is made.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it; <paramref name="directory"/> where none is given.</param>
    internal static HeldDirectory Hold(IHeldNative native, string anchor, string directory, bool make, string? asked = null)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentException.ThrowIfNullOrWhiteSpace(anchor);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!System.IO.Path.IsPathFullyQualified(anchor))
        {
            throw new ArgumentException($"'{anchor}' is no whole path, and only a whole path anchors a place.", nameof(anchor));
        }

        var root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(anchor));
        var held = new HeldDirectory(native, native.OpenAnchor(root), root);

        try
        {
            foreach (var name in Names(anchor, directory))
            {
                var below = held.Below(name, make, asked ?? directory);
                held.Dispose();
                held = below;
            }

            return held;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The names on the way from <paramref name="anchor"/> to <paramref name="path"/>, in order; none where it is the anchor.
    /// </summary>
    /// <remarks>
    /// The path is made whole by what it says alone (<see cref="SpeltPath.ByName"/>): below the anchor its names are what
    /// isolated work wrote, and the runtime's own way of making one whole has Windows ask for a short name's long one,
    /// following every link on the way to it - to another machine too - before any is refused. So a short name stays as it is
    /// spelt, and the path is below the anchor where it is spelt from it: as it is given, or as the runtime makes it whole,
    /// which the anchor, the one place taken as it is, can be asked for.
    /// </remarks>
    /// <param name="anchor">The anchor, absolute.</param>
    /// <param name="path">A path, absolute, the anchor or below it.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is neither.</exception>
    public static IReadOnlyList<string> Names(string anchor, string path)
        => NamesOrNone(anchor, path) ?? throw new ArgumentException($"'{path}' is not below '{anchor}'.", nameof(path));

    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="anchor"/> or below it, as <see cref="Names"/> reads it: the one
    /// answer, for a caller that asks before it holds anything - git's own answer of where it keeps a copy's repository,
    /// outside the copy where it is a linked worktree's.
    /// </summary>
    /// <param name="anchor">The anchor, absolute.</param>
    /// <param name="path">A path, absolute.</param>
    public static bool IsAtOrBelow(string anchor, string path) => NamesOrNone(anchor, path) is not null;

    /// <summary>
    /// Whether <paramref name="path"/> is below <paramref name="anchor"/>, never the anchor itself, as <see cref="Names"/>
    /// reads it: the one answer of "below the root" for a walk that holds what it acts on from that root, so what it asks
    /// before it holds is what the hold then reads.
    /// </summary>
    /// <param name="anchor">The anchor, absolute.</param>
    /// <param name="path">A path, absolute.</param>
    public static bool IsBelow(string anchor, string path) => NamesBelow(anchor, path) is not null;

    /// <summary>
    /// The names on the way from <paramref name="anchor"/> to <paramref name="path"/> where it is below it, as
    /// <see cref="Names"/> reads them; null where it is the anchor itself or not below it (<see cref="IsBelow"/>): the one
    /// reading of both, for a walk that asks whether a path is below its root and then walks its names.
    /// </summary>
    /// <param name="anchor">The anchor, absolute.</param>
    /// <param name="path">A path, absolute.</param>
    internal static IReadOnlyList<string>? NamesBelow(string anchor, string path) => NamesOrNone(anchor, path) is { Length: > 0 } names ? names : null;

    /// <summary><see cref="Names"/>, or <see langword="null"/> where <paramref name="path"/> is neither the anchor nor below it.</summary>
    private static string[]? NamesOrNone(string anchor, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(anchor);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var whole = System.IO.Path.TrimEndingDirectorySeparator(SpeltPath.ByName(path));
        var given = System.IO.Path.TrimEndingDirectorySeparator(SpeltPath.ByName(anchor));

        foreach (var from in new[] { given, System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(anchor)) }.Distinct(StringComparer.Ordinal))
        {
            var relative = SpeltPath.Relative(from, whole, PathCase.Compared);

            if (relative == ".")
            {
                return [];
            }

            if (relative != ".." && !relative.StartsWith(".." + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal) && !System.IO.Path.IsPathRooted(relative))
            {
                return relative.Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="name"/> spelt one way for every spelling the system takes for it (<see cref="PathCase.Compared"/>): in
    /// capitals where it takes any letter case for another, as that comparison compares, else as it is - what a name made of
    /// a place, a lock's or a mirror's, is made from, so every spelling of the place makes the one name.
    /// </summary>
    /// <param name="name">A name or a path.</param>
    internal static string Folded(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return PathCase.Compared == StringComparison.OrdinalIgnoreCase ? name.ToUpperInvariant() : name;
    }

    /// <summary>
    /// A name made of the place <paramref name="place"/>, whole: the digest of its spelling folded as the system compares
    /// names (<see cref="Folded"/>) - the one digest of a text (<see cref="FileContentHash.OfText"/>) - in capitals, as its
    /// owner spells one so (<see cref="FileContentHash.InCapitals"/>): one name for every spelling of the place, and never
    /// one of another.
    /// </summary>
    /// <param name="place">The place, whole.</param>
    internal static string KeyOf(string place) => FileContentHash.InCapitals(FileContentHash.OfText(Folded(place)));

    /// <summary>
    /// A name of the same place by half its digest (<see cref="FileContentHash.HalfOf"/>), for a directory in a mirror's place: git on Windows follows
    /// no store of borrowed objects whose path is as long as the system's limit, and no git directory it is given that is nearly so, whatever its settings say of long ones, and two of
    /// these stand in the path of one below the user's folder.
    /// </summary>
    /// <param name="place">The place, whole.</param>
    internal static string ShortKeyOf(string place) => FileContentHash.HalfOf(FileContentHash.OfText(Folded(place)));

    /// <summary>
    /// The directory <paramref name="name"/> in this one, held: opened as itself, a link refused, made where it is not there
    /// and <paramref name="make"/>.
    /// </summary>
    /// <param name="name">One name, no separator in it.</param>
    /// <param name="make">Whether it is made where it is not there.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it.</param>
    /// <exception cref="LinkOnTheWayException">It is a link.</exception>
    /// <exception cref="DirectoryNotFoundException">It is not there and was not to be made, or it is a file.</exception>
    public HeldDirectory Below(string name, bool make, string? asked = null)
    {
        // One name after this directory's path, carried as the walk made it: a walk down holds each level with no level's
        // whole path made, which a fault alone makes.
        var path = Walked(name);
        var opened = _native.OpenDirectory(_handle, name, path);

        if (opened.Handle is { } handle)
        {
            return new HeldDirectory(_native, handle, path);
        }

        if (opened.Kind == PathKind.None && make)
        {
            return new HeldDirectory(_native, _native.MakeDirectory(_handle, name, path), path);
        }

        throw NotADirectory(opened.Kind, path.Text, asked ?? path.Text);
    }

    /// <summary>
    /// <see cref="Below(string, bool, string?)"/> for an entry a listing named (<see cref="Entries"/>): by the name the listing
    /// gave it - its name where that is told, else its bytes (<see cref="HeldName.Bytes"/>), never a name it reads as. Such a
    /// directory is never made where it is not there, as no path spells it.
    /// </summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <param name="make">Whether it is made where it is not there; never one whose name is no UTF-8.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it.</param>
    /// <exception cref="LinkOnTheWayException">It is a link.</exception>
    /// <exception cref="DirectoryNotFoundException">It is not there and was not to be made, or it is a file.</exception>
    public HeldDirectory Below(HeldName entry, bool make, string? asked = null)
    {
        if (entry.Bytes is not { } bytes)
        {
            return Below(entry.Name, make, asked);
        }

        var path = Child(entry);
        var opened = _native.OpenDirectory(_handle, bytes, path);

        return opened.Handle is { } handle ? new HeldDirectory(_native, handle, path) : throw NotADirectory(opened.Kind, path, asked ?? path);
    }

    /// <summary>What the entry <paramref name="name"/> of this directory is, itself: a link is never followed to say.</summary>
    /// <param name="name">One name.</param>
    public PathKind KindOf(string name) => _native.KindOf(_handle, name, Child(name));

    /// <summary>Every entry of this directory, each name with what it is itself, in no order; a name that is no UTF-8, which Linux keeps, as the bytes the system gave it (<see cref="HeldName.Bytes"/>).</summary>
    /// <remarks>
    /// Listed through the handle held (<see cref="IHeldNative.Entries"/>), which on Windows and macOS reads from where the
    /// handle stands in the directory, rewound first: so one listing of a held directory is read at a time, whole, and two
    /// at once never read past each other.
    /// </remarks>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    /// <exception cref="IOException">It could not be listed.</exception>
    public IReadOnlyList<HeldName> Entries()
    {
        lock (_handle)
        {
            return _native.Entries(_handle, Path);
        }
    }

    /// <summary>
    /// The entry <paramref name="name"/> of this directory, passed into where it is a directory: opened as itself - a link
    /// never followed - to reach what is below it, to name it and, where this process may, to list it; or what is there
    /// instead, nothing where nothing is. Held to be listed where this process may, else by the weakest open that holds it
    /// as itself, as the system passes it - on Linux by <c>O_PATH</c>, the weakest, every time: one this process may search
    /// and not list on macOS by <c>O_SEARCH</c>, on Windows by a handle to pass through it alone or to wait on it, whether
    /// it is a link told by what is kept on it.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <returns>The directory held, where one is there and was opened; and what is there.</returns>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    internal (HeldDirectory? Directory, PathKind Kind) Pass(string name)
    {
        // The entry spelt as a walk made it, a name at a time, after this directory: the directory held by that, nothing
        // of its text made (Reached), and named by the one name opened.
        var path = Reached.Then(Checked(name));
        var opened = _native.OpenToPass(_handle, path.Name, path);

        return (opened.Handle is { } handle ? new HeldDirectory(_native, handle, path) : null, opened.Kind);
    }

    /// <summary>
    /// The directory this one stands in now, held: reached by its <c>..</c>, as Linux and macOS follow one in what a link
    /// says - never on Windows, which takes a <c>..</c> off with the name before it, and opens nothing by one kept in a path
    /// by a device's prefix. The root's is the root, which the walk asks of nobody.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    internal HeldDirectory Up()
    {
        var path = Reached.Parent ?? Reached;
        var opened = _native.OpenToPass(_handle, "..", path);

        return opened.Handle is { } handle ? new HeldDirectory(_native, handle, path) : throw new IOException($"'{Path}' stands in no directory that could be held");
    }

    /// <summary>What the link <paramref name="name"/> of this directory says it leads to, read as itself; null where no link is there.</summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, so where it leads cannot be told.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    internal LinkTarget? LinkOf(string name) => LinkOf(name, Reached.Then(Checked(name)));

    /// <summary>
    /// <see cref="LinkOf(string)"/>, the link spelt <paramref name="path"/>: what it says from where it is is told from the
    /// root that path is below (<see cref="WindowsLinks.Parse(ReadOnlySpan{byte}, WalkedPath)"/>). So a walk that spells a
    /// directory otherwise than it holds it - below a volume it reached by its number, held by that number and spelt by the
    /// name the system gives the volume - has what a link there says told below the root it walks it from.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="path">The link, as the caller spells it, its text made only where a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, so where it leads cannot be told.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    internal LinkTarget? LinkOf(string name, WalkedPath path) => _native.LinkAt(_handle, Checked(name), path);

    /// <summary>How the entry <paramref name="name"/> of this directory stands itself, a link as the link; null where nothing is there.</summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    internal HeldStanding? StandingOf(string name) => _native.StandingAt(_handle, Checked(name), Child(name));

    /// <summary>Whether <see cref="Entries"/> says how each entry stands (<see cref="IHeldNative.ListsStandings"/>).</summary>
    internal bool ListsStandings => _native.ListsStandings;

    /// <summary>How the directory held stands, read by its handle.</summary>
    /// <exception cref="IOException">It could not be read.</exception>
    internal HeldStanding Standing() => _native.StandingOf(_handle, Path);

    /// <summary>
    /// <see cref="StandingOf(string)"/> for an entry a listing named: by the name the listing gave it, its bytes where those
    /// are no UTF-8 (<see cref="HeldName.Bytes"/>).
    /// </summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    internal HeldStanding? StandingOf(HeldName entry)
        => entry.Bytes is { } bytes ? _native.StandingAt(_handle, bytes, Child(entry)) : StandingOf(entry.Name);

    /// <summary>How the file <paramref name="opened"/> stands, read by its own handle, as <see cref="StandingOf(string)"/> reads it by its name.</summary>
    /// <param name="opened">The entry <paramref name="name"/> of this directory, opened here.</param>
    /// <param name="name">Its name, which a failure names.</param>
    /// <exception cref="IOException">It could not be read.</exception>
    internal HeldStanding StandingOf(FileStream opened, string name) => _native.StandingOf(opened.SafeFileHandle, Child(name));

    /// <summary>
    /// The whole path the system names the entry <paramref name="name"/> of this directory by, opened as itself and nothing
    /// of it read: the spelling the system keeps, which another letter case or a short name stands for - taken only once it
    /// is checked to name that very entry (<see cref="Named"/>).
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not open it, or tell it from every other.</exception>
    /// <exception cref="IOException">It could not be opened, the system would not name it, or the name it gives does not name it.</exception>
    internal string NameOf(string name)
    {
        var named = _native.NameAt(_handle, Checked(name), Child(name));

        return Named(_native, IdentityOf(name), named);
    }

    /// <summary>
    /// The name this directory keeps for its entry <paramref name="name"/> - the one a listing of it gives, which another
    /// letter case of it, another form of its accents or a short name stands for - asked of that entry alone, or on Windows,
    /// where this process may not list this directory, as the last name of the whole path the system names the entry by
    /// (<see cref="IHeldNative.KeptNameAt"/>). On a WSL distribution's mount of the Windows machine's files
    /// (<see cref="IHeldNative.IsOnAWindowsMount"/>), where Windows finds an entry by its short name and Linux does not say so,
    /// one spelled as a short name is the name the listing gives it by: itself where the listing holds it, else the entry
    /// that is the very one it opens.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="path">The entry, as a walk made it, its text made only where a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">It could not be asked, or nothing is there now.</exception>
    internal string KeptNameOf(string name, WalkedPath path)
    {
        var kept = _native.KeptNameAt(_handle, Checked(name), path);

        return Agents.Policy.WindowsNames.IsShortName(kept) && _native.IsOnAWindowsMount(_handle, path) ? ListedNameOf(kept, path) : kept;
    }

    /// <summary>
    /// The name a listing of this directory gives its entry <paramref name="name"/>: <paramref name="name"/> where it holds
    /// one so spelt, else that of the entry that is the same one, told from every other as itself (<see cref="IdentityOf(HeldName)"/>) -
    /// the names Windows may have made the short one of asked first, each once.
    /// </summary>
    /// <exception cref="IOException">No entry the listing gives is told to be it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list this directory.</exception>
    private string ListedNameOf(string name, WalkedPath path)
    {
        var told = Entries().Where(entry => entry.Told).ToList();

        if (told.Any(entry => string.Equals(entry.Name, name, StringComparison.Ordinal)))
        {
            return name;
        }

        return IdentityOf(name) is { } identity
            && told.OrderBy(entry => !Agents.Policy.WindowsNames.MayShorten(name, entry.Name)).FirstOrDefault(entry => IdentityOf(entry) is { } one && one.AsSpan().SequenceEqual(identity)) is { } listed
                ? listed.Name
                : throw new IOException($"'{path.Text}' is no name its directory lists, and which entry it stands for cannot be told");
    }

    /// <summary>
    /// The entry <paramref name="name"/> of this directory where another program holds it so that it could not be deleted;
    /// null where none does, and on a system where no program holds an entry so (<see cref="TellsHolds"/>).
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="isDirectory">Whether it is a directory, as a deletion opens one.</param>
    internal HeldEntry? HeldBy(string name, bool isDirectory) => _native.HeldAt(_handle, Checked(name), isDirectory, Child(name));

    /// <summary>Whether a program can hold an entry so that it cannot be deleted, as one can on Windows alone.</summary>
    internal bool TellsHolds => _native.TellsHolds;

    /// <summary>
    /// Opens the file <paramref name="name"/> of this directory to read: opened as itself - a link refused, a pipe, a socket
    /// or a device refused before anything opens it, as an open acts on one, and one put there meanwhile before a byte is
    /// read, a pipe never waited on.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <returns>The file, opened to read; a <see cref="FileStream"/>, whose handle tells its mode (<see cref="CopyInto(string, HeldDirectory, string, DateTime?)"/>).</returns>
    /// <exception cref="LinkOnTheWayException">It is a link.</exception>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="IOException">It is no regular file, or could not be opened.</exception>
    public FileStream OpenRead(string name)
        => new FileStream(_native.OpenFile(_handle, name, Child(name)), FileAccess.Read, 4096);

    /// <summary>
    /// Makes the file <paramref name="name"/> in this directory, new, and opens it to write, with the mode the system gives a
    /// new file: written where it lies, for a caller that takes away the whole of what it was making where it ends early.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="IOException">Something is there (<see cref="FileHolds.MadeAlready"/>), or it could not be made.</exception>
    internal FileStream CreateNew(string name)
        => new(_native.CreateFile(_handle, Checked(name), Child(name), ownersAlone: false), FileAccess.Write, 1);

    /// <summary>
    /// Opens the regular file <paramref name="name"/> of this directory as itself to hold a lock on, made where nothing is
    /// there (<see cref="IHeldNative.OpenLock"/>): what a mirror's lock is held by (<see cref="MirrorLock"/>).
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="IOException">It could not be opened or made, or what stands there is no regular file.</exception>
    internal SafeFileHandle OpenLock(string name) => _native.OpenLock(_handle, name, Child(name));

    /// <summary>Takes the lock of a file of this directory opened by <see cref="OpenLock"/> (<see cref="IHeldNative.Lock"/>); false where one holds it so and it is not waited for.</summary>
    /// <param name="file">The file, opened.</param>
    /// <param name="name">Its name, for a refusal.</param>
    /// <param name="shared">Whether to hold it beside other shared holds, or alone.</param>
    /// <param name="wait">Whether to wait for those it cannot be held beside.</param>
    /// <exception cref="IOException">The system could not take the lock.</exception>
    internal bool Lock(SafeFileHandle file, string name, bool shared, bool wait) => _native.Lock(file, shared, wait, Child(name));

    /// <summary>Lets go of the lock <see cref="Lock"/> took (<see cref="IHeldNative.Unlock"/>).</summary>
    /// <param name="file">The file, opened.</param>
    /// <param name="name">Its name, for a refusal.</param>
    /// <exception cref="IOException">The system could not let it go.</exception>
    internal void Unlock(SafeFileHandle file, string name) => _native.Unlock(file, Child(name));

    /// <summary>
    /// Writes the file <paramref name="name"/> of this directory whole: <paramref name="write"/> writes a file made new
    /// beside it, in this directory, which <paramref name="check"/> then reads back where it is given, and which is then
    /// renamed over it - a link at its place replaced as itself, never written through, and a file replaced keeping its
    /// mode, or given what <paramref name="mode"/> answers where it is given. Whatever ends the write before its file is in
    /// place - what <paramref name="write"/> or <paramref name="check"/> raises, a failure, a stop - leaves the file as it
    /// was and the one begun gone, one that cannot be removed said beside why the write ended, never in its place
    /// (<see cref="TemporaryBeside.TakeBack"/>). The rename waits as every whole write's does, by the one rule of it
    /// (<see cref="PhysicalFileSystem.WaitsOn"/>): for as long as another program holds the file there, or deletes it, each
    /// wait told, and a right this user lacks raised at once.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="write">Writes what the file is to hold; given the file begun, which <see cref="IFileSystem.FinalPathOf"/> names.</param>
    /// <param name="mode">
    /// The mode the file is given on Linux and macOS, from the mode it was made with - a copy's source's, a file made one
    /// to run - in place of the replaced file's; null to keep that.
    /// </param>
    /// <param name="check">Reads the file written back before it is put in place, raising where it is not what was meant; null for none.</param>
    /// <param name="durable">
    /// Whether the file is to outlive a machine that stops once this returns: its bytes made durable before it is put in
    /// place, and this directory's entries after (<see cref="IHeldNative.Synced"/>) - as a journal is, before what it plans.
    /// </param>
    /// <param name="written">
    /// The time the file is given as its last write once written, in UTC - a copy's source's, so a write in place since,
    /// which the system gives the time it is made at, moves it; null for the time the system gives it.
    /// </param>
    /// <param name="executable">
    /// Whether the file is one that can be run, set on Linux and macOS upon the mode it is given otherwise and never wider than
    /// that lets it be read (<see cref="Platform.PosixFilePermissions.Executable"/>): a file kept to its owner alone stays so.
    /// Left as it is on a file system that keeps no such thing. Null to leave it.
    /// </param>
    /// <param name="stop">
    /// Ends a wait for the file there, raised as the stop. Null where the caller has none to give: the stop of the work it is
    /// made for ends the wait then (<see cref="FileHolds.StopOf"/>), raised as what the file met, as the file's own failure.
    /// </param>
    /// <param name="over">
    /// What the file there was as this write was decided, given by whoever decided it, from what they read
    /// (<see cref="HeldBaseline"/>): asked again after each wait, so one that is no longer that is left as it stands
    /// (<see cref="HeldChangedException"/>) - an edit's, a merge's. Null where what is written was decided of nothing there.
    /// </param>
    /// <param name="waits">
    /// Whether the rename waits at all: false where its caller holds a lock others wait for and writes a place of the tool's
    /// own under it, a mirror's (<see cref="MirrorLock"/>), a refusal then raised as it came.
    /// </param>
    /// <exception cref="HeldIsADirectoryException">A directory is at the name.</exception>
    /// <exception cref="HeldChangedException">The file there is no longer what <paramref name="over"/> says, asked once the rename was refused; or the wait ended with it unread.</exception>
    /// <exception cref="StoppedLeavingException">The stop ended a wait for the file there, which stands as it stood.</exception>
    public void Write(
        string name,
        Action<Stream> write,
        Func<UnixFileMode, UnixFileMode>? mode = null,
        Action<Stream>? check = null,
        bool durable = false,
        DateTime? written = null,
        bool? executable = null,
        CancellationToken? stop = null,
        HeldBaseline? over = null,
        bool waits = true)
    {
        ArgumentNullException.ThrowIfNull(write);

        var path = Child(name);
        var temporary = TemporaryBeside.For(Checked(name));

        // One that is the file as this write finds it is taken here, before a byte is written, never once the rename is refused.
        var decided = over is null ? null : new Decided(over, over.Found ? Stands(name) : null);

        // Its owner's alone until it is given the mode of the file it replaces: written open to everyone meanwhile, one kept to
        // its owner would be read as it was made. Windows keeps no such mode, and may not say what stands at a name whose file is
        // being deleted, which the rename waits for.
        var stream = new FileStream(_native.CreateFile(_handle, temporary, Child(temporary), ownersAlone: mode is null && !OperatingSystem.IsWindows() && KindOf(name) == PathKind.File), FileAccess.Write, 4096);
        var placed = false;

        try
        {
            // The mode given in its place is given before a byte is written, so it is never read wider than it ends.
            if (mode is not null && !OperatingSystem.IsWindows())
            {
                var given = mode(File.GetUnixFileMode(stream.SafeFileHandle));

                File.SetUnixFileMode(stream.SafeFileHandle, given | (check is null ? UnixFileMode.None : UnixFileMode.UserRead));
                mode = _ => given;
            }

            write(stream);
            stream.Flush();

            if (written is { } at)
            {
                File.SetLastWriteTimeUtc(stream.SafeFileHandle, at);
            }

            if (durable)
            {
                _native.Synced(stream.SafeFileHandle, Child(temporary));
            }

            if (check is not null)
            {
                using var back = new FileStream(_native.OpenFile(_handle, temporary, Child(temporary)), FileAccess.Read, 4096);
                check(back);
            }

            if (mode is not null && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(stream.SafeFileHandle, mode(File.GetUnixFileMode(stream.SafeFileHandle)));
            }
            else
            {
                _native.KeepMode(_handle, name, temporary, stream.SafeFileHandle);
            }

            if (executable is { } runs && !OperatingSystem.IsWindows())
            {
                MakeExecutable(stream.SafeFileHandle, runs);
            }

            PutInPlace(name, path, temporary, stream.SafeFileHandle, stop, decided, waits);
            placed = true;

            if (durable)
            {
                _native.Synced(_handle, Path);
            }
        }
        catch (Exception ex) when (!placed)
        {
            // Whatever ended it - a failure, a stop, what the writer or the check raised of its own, a defect - the file
            // begun is taken back, and one that cannot be is said beside why the write ended, never in its place, nor dropped.
            TemporaryBeside.TakeBack(ex, Child(temporary), path, () => TakenBack(stream, temporary));
            throw;
        }
        finally
        {
            stream.Dispose();
        }
    }

    /// <summary>
    /// Writes a file whose name is known only once it is written - one named by what it holds - whole and atomically: made
    /// new beside where it goes, written, then renamed into place under the name <paramref name="write"/> answers. A file
    /// that is at that name already is never written over: where it holds the very bytes written it is the answer, and the
    /// one begun goes; anything else there is refused. Whatever ends the write before its file is in place leaves nothing of
    /// it, as <see cref="Write"/> says. The file is data: made with no right to be run, on a system that keeps one.
    /// </summary>
    /// <param name="begun">The name the file begun is made beside, which the file never has.</param>
    /// <param name="write">Writes what the file is to hold, and answers its name with the hash of what was written (<see cref="FileContentHash"/>).</param>
    /// <param name="cancellationToken">Ends a wait for another program at the name.</param>
    /// <returns>The name the file is kept by, as this directory spells it.</returns>
    /// <exception cref="IOException">It could not be written, or what is at its name does not hold what was written.</exception>
    internal async Task<string> WriteNamedAsync(string begun, Func<Stream, Task<(string Name, string Content)>> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);

        var temporary = TemporaryBeside.For(Checked(begun));
        var goesTo = Child(begun);
        var stream = new FileStream(_native.CreateFile(_handle, temporary, Child(temporary), ownersAlone: false), FileAccess.Write, 4096);
        var ended = false;

        try
        {
            var (name, content) = await write(stream).ConfigureAwait(false);

            goesTo = Child(name);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            if (KindOf(name) == PathKind.None)
            {
                // Put there by the one rename every whole write makes: another put of the very same bytes, made meanwhile,
                // is the only file it can meet, for the name says what the file holds.
                PutInPlace(name, goesTo, temporary, stream.SafeFileHandle, cancellationToken, decided: null, waits: true);
                ended = true;

                return name;
            }

            if (KindOf(name) != PathKind.File || !Holds(name, content))
            {
                throw new IOException($"'{goesTo}' is there and does not hold what was written, and nothing is written over it");
            }

            TakenBack(stream, temporary);
            ended = true;

            // The name it is kept by, which on a file system that folds case may be spelt in another.
            return KeptNameOf(name, Walked(name));
        }
        catch (Exception ex) when (!ended)
        {
            TemporaryBeside.TakeBack(ex, Child(temporary), goesTo, () => TakenBack(stream, temporary));
            throw;
        }
        finally
        {
            stream.Dispose();
        }

        bool Holds(string name, string content)
        {
            using var there = OpenRead(name);

            return FileContentHash.OfStream(there) == content;
        }
    }

    /// <summary>
    /// Renames the file begun over <paramref name="name"/>, waiting for another program there as <see cref="Write"/> says: one
    /// given no stop ends its wait with the work's, and then says what the file itself met (<see cref="FileHolds.OrAtOnce"/>).
    /// </summary>
    private void PutInPlace(string name, string path, string temporary, SafeFileHandle begun, CancellationToken? stop, Decided? decided, bool waits)
    {
        // What the last try waited for, and the refusal it was read from; null until one was refused.
        (string Cause, Exception Refused)? waited = null;

        if (!waits)
        {
            Put();
        }
        else if (stop is { } given)
        {
            _ = OnceFree(given);
        }
        else
        {
            _ = FileHolds.OrAtOnce(
                () => OnceFree(FileHolds.StopOf(CancellationToken.None)),
                () =>
                {
                    if (!AsDecided())
                    {
                        ExceptionDispatchInfo.Throw(waited!.Value.Refused);
                    }

                    Put();
                    return path;
                });
        }

        string OnceFree(CancellationToken until)
            => FileHolds.OnceFree<string>(
                $"the rename over '{path}'",
                () =>
                {
                    if (!AsDecided())
                    {
                        return new RetryTry<string>.Passing(waited!.Value.Cause, After: null);
                    }

                    try
                    {
                        Put();
                        return new RetryTry<string>.Done(path);
                    }
                    catch (Exception ex) when (ex is not HeldIsADirectoryException && KnownCauses.FileFailure(ex))
                    {
                        if (Place() is not { } place || PhysicalFileSystem.WaitsOn(ex, source: null, System.IO.Path.Join(place, name), ofTheRename: true) is not { } cause)
                        {
                            throw;
                        }

                        waited = (cause, ex);
                        return new RetryTry<string>.Passing(cause, After: null);
                    }
                },
                Waits.Told,
                TimeProvider.System,
                until,
                GivenNone.Stands,
                [path]);

        // Whether the file is what the write was decided on, once a try was refused: false while another program keeps it from
        // being read, so nothing is put over what cannot be told.
        bool AsDecided()
        {
            if (waited is null || decided is null)
            {
                return true;
            }

            return AsItWas(name, decided) switch
            {
                true => true,
                false => throw new HeldChangedException(path),
                null => false,
            };
        }

        void Put()
        {
            try
            {
                _native.Replace(_handle, temporary, begun, name, path);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) && KindOf(name) == PathKind.Directory)
            {
                // A directory at the name, said as what it is on every system: Linux and macOS answer that it is one, Windows
                // only that the rename was refused.
                throw new HeldIsADirectoryException(path, ex);
            }
        }

        // Where the directory held stands now, never where it was reached: one moved since is asked about where it is, and one
        // removed since, which denies every rename into it for as long as this very handle is open, is null and waited for never.
        string? Place()
        {
            try
            {
                return FinalPath();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Whether the entry <paramref name="name"/> is still what a write over it was decided on: null while another program keeps
    /// that from being told - one that shares nothing of the file, deletes it, or wrote it while it was read. Its bytes are read only where it does not
    /// stand as it stood when they were last proved what was decided. Gone where a file was, and there where none was, is
    /// changed; a directory is the rename's to refuse.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This user may not read it, which no wait changes.</exception>
    /// <exception cref="IOException">It could not be read for a reason no wait changes.</exception>
    private bool? AsItWas(string name, Decided decided)
    {
        try
        {
            var now = StandingOf(name);

            if (now is { Directory: true, Link: false })
            {
                return true;
            }

            if (now is null || decided.Nothing)
            {
                return now is null && decided.Nothing;
            }

            if (decided.Stood is { } stood && Same(now, stood))
            {
                return true;
            }

            if (decided.Over.Digest is not { } digest || !now.Regular)
            {
                return false;
            }

            using var read = OpenRead(name);

            // How it stands is taken before its bytes and again after them, by the file read itself: one written in a part read
            // already stands otherwise after, and what was read says nothing of what it holds now - it is asked again.
            var standing = _native.StandingOf(read.SafeFileHandle, Child(name));

            if (!string.Equals(FileContentHash.OfStream(read), digest, StringComparison.Ordinal))
            {
                return false;
            }

            if (!Same(_native.StandingOf(read.SafeFileHandle, Child(name)), standing))
            {
                return null;
            }

            decided.Stood = standing;
            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && _native.TellsHolds)
        {
            if (ex is IOException refusal && FileHolds.HeldElsewhere(refusal))
            {
                return null;
            }

            // Gone between the look and the open: the next look says so.
            if (ex is FileNotFoundException or DirectoryNotFoundException || (OperatingSystem.IsWindows() && ex is UnauthorizedAccessException && !WindowsHolds.ReadMissing(System.IO.Path.Join(FinalPath(), name))))
            {
                return null;
            }

            throw;
        }

        static bool Same(HeldStanding one, HeldStanding other) => (one.Length, one.Written, one.Created, one.Link) == (other.Length, other.Written, other.Created, other.Link);
    }

    /// <summary>How the entry <paramref name="name"/> stands; null where nothing does, or the system does not say, as of a file being deleted.</summary>
    private HeldStanding? Stands(string name)
    {
        try
        {
            return StandingOf(name);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>What a write was decided on, as it is asked again: the baseline given, and how the file stood when it was last known to be that.</summary>
    /// <param name="Over">The baseline given.</param>
    /// <param name="Stood">How it stood as this write found it, for a baseline that is that; null for one by content until it is proved.</param>
    private sealed record Decided(HeldBaseline Over, HeldStanding? Stood)
    {
        /// <summary>Whether no file was there.</summary>
        public bool Nothing { get; } = Over is { Found: false, Digest: null } || (Over.Found && Stood is null);

        /// <summary>How the file stood when it was last known to be what was decided; null until it is.</summary>
        public HeldStanding? Stood { get; set; } = Stood;
    }

    /// <summary>Makes the file just made here one that can be run, or one that cannot, where its file system keeps that.</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void MakeExecutable(SafeFileHandle made, bool executable)
    {
        var mode = File.GetUnixFileMode(made);
        var wanted = Platform.PosixFilePermissions.Executable(mode, executable);

        if (wanted == mode)
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(made, wanted);
        }
        catch (UnauthorizedAccessException)
        {
            // This process made the file, so it may set its mode: refused, the file system keeps none - exFAT, FAT, a Windows
            // drive mounted without one - and gives every file the mode its mount says.
        }
    }

    /// <summary>Removes the file <paramref name="name"/> of this directory; a link there is removed itself, never what it leads to.</summary>
    /// <param name="name">One name.</param>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="HeldIsADirectoryException">A directory is there.</exception>
    public void DeleteFile(string name) => _native.Remove(_handle, Checked(name), directory: false, Child(name));

    /// <summary>
    /// <see cref="DeleteFile(string)"/> for an entry a listing named: by the name the listing gave it, its bytes where those are
    /// no UTF-8 (<see cref="HeldName.Bytes"/>), never a name it reads as.
    /// </summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="HeldIsADirectoryException">A directory is there.</exception>
    public void DeleteFile(HeldName entry) => Remove(entry, directory: false, Child(entry));

    /// <summary>
    /// Removes the directory <paramref name="name"/> of this directory and everything in it, at any depth, each entry
    /// relative to the directory it is in: a link anywhere among them removed itself, never entered; nothing where nothing
    /// is there. A link at <paramref name="name"/> itself is removed as a link. An entry named by bytes that are no UTF-8,
    /// which Linux keeps, is removed by them: never by the name it reads as, and never failed on. One directory below this
    /// one is held at a time, however deep the tree (<see cref="Emptied"/>). An entry gone by the time the removal reaches
    /// it - another removal of the same tree reached it first - is taken as removed, the directory itself among them
    /// (<see cref="RemoveIfThere"/>); and where a directory the removal was to come back to is gone meanwhile - that other
    /// removed it with all it held (<see cref="HeldAboveGoneException"/>) - what is left of the tree is walked again from
    /// this directory, so the removal ends with the tree gone whichever of the two removed the rest.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="IOException">An entry could not be removed; what was removed before it stays removed.</exception>
    public void DeleteDirectory(string name) => DeleteDirectory(name, CancellationToken.None);

    /// <summary>
    /// <see cref="DeleteDirectory(string)"/>, stopped between one entry and the next where <paramref name="cancellationToken"/>
    /// asks: what was removed before stays removed, and the rest stays.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <exception cref="IOException">An entry could not be removed; what was removed before it stays removed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    public void DeleteDirectory(string name, CancellationToken cancellationToken)
        => DeleteDirectory(new HeldName(Checked(name), KindOf(name)), cancellationToken);

    /// <summary>
    /// <see cref="DeleteDirectory(string, CancellationToken)"/> for an entry a listing named (<see cref="Entries"/>): by the
    /// name the listing gave it - its name where that is told, else its bytes (<see cref="HeldName.Bytes"/>), so a tree
    /// holding a name that is no UTF-8 is emptied and removed whole. Taken as it was listed, and as it stands where that
    /// changed: a link or a file removed as itself, nothing where nothing is.
    /// </summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <exception cref="IOException">An entry could not be removed; what was removed before stays removed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    public void DeleteDirectory(HeldName entry, CancellationToken cancellationToken, HeldFreed? freed = null)
    {
        switch (entry.Kind)
        {
            case PathKind.None:
                return;
            case PathKind.Link or PathKind.File:
                RemoveEntry(entry, cancellationToken, freed);
                return;
        }

        // Each walk again follows a directory another removal took away meanwhile, so this ends once none is left to take.
        while (true)
        {
            HeldDirectory below;

            try
            {
                below = BelowToEmpty(entry);
            }
            catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
            {
                // Put in its place since it was looked at, or gone: a link or a file there is removed as itself, as itself alone -
                // never through the whole removal, which would ask again by the name that did not reach it.
                RemoveItself(entry);
                return;
            }

            var path = below.Path;

            try
            {
                Emptied(below, cancellationToken, freed);
            }
            catch (HeldAboveGoneException)
            {
                // Another removal of the same tree took away, with all it held, a directory this walk was to come back to,
                // and may not have reached what this one had not: what is left is walked again from here, held still.
                continue;
            }

            RemoveIfThere(entry, directory: true, path);
            return;
        }
    }

    /// <summary>
    /// Empties <paramref name="top"/> and every directory below it, at any depth, and lets it go: walked as every held tree
    /// is (<see cref="Walk"/>), one directory held at a time, a directory below entered by its name in the one held, a
    /// volume mounted on it refused (<see cref="RefuseAMount"/>), and once emptied removed by its name from the one it is in,
    /// held again as itself. A link or a file put in place of a directory since it was listed is removed as itself, and an
    /// entry named by bytes that are no UTF-8 (<see cref="HeldName.Bytes"/>), at any depth, is removed by them. A directory
    /// the walk comes back to, found gone, ends the emptying there (<see cref="HeldAboveGoneException"/>), and whoever asked
    /// for it walks what is left again (<see cref="DeleteDirectory(HeldName, CancellationToken, HeldFreed?)"/>).
    /// </summary>
    /// <param name="top">The directory to empty, which this takes over: let go once it is empty, or where the removal ends early.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <exception cref="IOException">
    /// An entry could not be removed, or a directory being emptied is no longer in the one it was entered from; what was
    /// removed before stays removed.
    /// </exception>
    /// <exception cref="HeldAboveGoneException">A directory it was to come back to is gone; what was removed before stays removed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    private static void Emptied(HeldDirectory top, CancellationToken cancellationToken, HeldFreed? freed)
    {
        foreach (var step in Walk(top, static (entry, _) => entry.Kind == PathKind.Directory, cancellationToken))
        {
            switch (step.Kind)
            {
                case HeldWalkKind.Met:
                    step.Directory.RemoveEntry(step.Entry, cancellationToken, freed);
                    break;

                // Put in its place since it was listed: removed as itself.
                case HeldWalkKind.Fell when step.Why is LinkOnTheWayException or DirectoryNotFoundException:
                    step.Directory.RemoveItself(step.Entry);
                    break;

                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    ExceptionDispatchInfo.Throw(step.Why!);
                    break;

                case HeldWalkKind.Entering:
                    step.Directory.RefuseAMount(step.Child!);
                    break;

                case HeldWalkKind.Left:
                    step.Directory.RemoveIfThere(step.Entry, directory: true, step.Directory.Child(step.Entry));
                    break;
            }
        }
    }

    /// <summary><see cref="WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, CancellationToken)"/>, asked of each entry alone: the directory it is in is not given.</summary>
    /// <param name="top">The directory to walk, which this takes over: let go once the walk ends, however it ends.</param>
    /// <param name="enters">
    /// Whether a directory is entered, given its entry and the path of the directory it is in from <paramref name="top"/>,
    /// empty for that one; one that is not is met as any other entry.
    /// </param>
    /// <param name="cancellationToken">Stops the walk between entries.</param>
    internal static IEnumerable<HeldWalkStep> Walk(HeldDirectory top, Func<HeldName, string, bool> enters, CancellationToken cancellationToken)
        => WalkWhere(top, (_, entry, relative) => enters(entry, relative), cancellationToken);

    /// <summary>
    /// Walks <paramref name="top"/> and every directory below it that <paramref name="enters"/> enters, at any depth, a step
    /// at each entry: worked on a stack of its own, never a recursion, holding one directory at a time - the one whose
    /// entries are being met. A directory below is entered by its name in the one held, and the one it is in let go, kept
    /// only as what tells it from every other directory; once every entry of it is met, the one it is in is held again as
    /// itself (<see cref="IHeldNative.OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>), or, found gone meanwhile, the walk ends saying so
    /// (<see cref="HeldAboveGoneException"/>). So a tree however deep is walked with the handles of two directories
    /// open at most, and never by a path looked up again - three where the one entered may be listed and not searched
    /// (mode <c>r--</c>), whose <c>..</c> cannot be looked up: the one it is in is kept held while it is walked
    /// (<see cref="IHeldNative.ClimbsOutOf"/>), so such a directory never ends the walk, and nothing below it is entered;
    /// and every level above the one being walked on a volume that keeps nothing to tell a directory by, a Windows volume
    /// that keeps no file id, where each one it is in is kept held rather than let go (<see cref="LetGoBelow"/>). A directory's entries are met as its listing names them, those
    /// not entered before those entered. An entry whose name is no UTF-8 (<see cref="HeldName.Bytes"/>), which Linux keeps, is
    /// entered and handed on by the bytes the system gave it, and a step's path names it as such a name is said
    /// (<see cref="HeldName.Said"/>), never by what it reads as.
    /// </summary>
    /// <remarks>
    /// A step's directory is held until the next step is asked for, so what is asked of it is asked then. What whoever walks
    /// raises at a step ends the walk, every handle let go.
    /// </remarks>
    /// <param name="top">The directory to walk, which this takes over: let go once the walk ends, however it ends.</param>
    /// <param name="enters">
    /// Whether a directory is entered, given the directory it is in, held, so how it stands may be asked first
    /// (<see cref="StandingOf(string)"/>); its entry; and the path of the directory it is in from <paramref name="top"/>,
    /// empty for that one. One that is not entered is met as any other entry, and nothing below it is walked.
    /// </param>
    /// <param name="cancellationToken">Stops the walk between entries.</param>
    /// <exception cref="IOException"><paramref name="top"/> could not be listed, or a directory walked is no longer in the one it was entered from.</exception>
    /// <exception cref="HeldAboveGoneException">A directory the walk was to come back to is gone: removed, with all it held, while the walk was below it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list <paramref name="top"/>.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal static IEnumerable<HeldWalkStep> WalkWhere(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, CancellationToken cancellationToken)
        => WalkWhere(top, enters, listed: null, again: null, cancellationToken);

    /// <summary>
    /// <see cref="WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, CancellationToken)"/>, where whoever walks
    /// may say what a directory entered below <paramref name="top"/> holds instead of having it listed: <paramref name="listed"/>,
    /// given the directory entered, held, answers the entries to meet in it, or null to have it listed - for one known not
    /// to have changed since it was listed before (<see cref="TreeMirror.Sync"/>), whose directories alone are to be looked at.
    /// </summary>
    /// <param name="top">The directory to walk, which this takes over: let go once the walk ends, however it ends. It is always listed.</param>
    /// <param name="enters">
    /// Whether a directory is entered, given the directory it is in, held, so how it stands may be asked first
    /// (<see cref="StandingOf(string)"/>); its entry; and the path of the directory it is in from <paramref name="top"/>,
    /// empty for that one. One that is not entered is met as any other entry, and nothing below it is walked.
    /// </param>
    /// <param name="listed">What a directory entered holds, as whoever walks says it, asked once it is entered and before anything of it is met; null where it is to be listed, as it is where this is null.</param>
    /// <param name="cancellationToken">Stops the walk between entries.</param>
    /// <exception cref="IOException"><paramref name="top"/> could not be listed, or a directory walked is no longer in the one it was entered from.</exception>
    /// <exception cref="HeldAboveGoneException">A directory the walk was to come back to is gone: removed, with all it held, while the walk was below it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list <paramref name="top"/>.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal static IEnumerable<HeldWalkStep> WalkWhere(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, Func<HeldDirectory, IReadOnlyList<HeldName>?>? listed, CancellationToken cancellationToken)
        => WalkWhere(top, enters, listed, again: null, cancellationToken);

    /// <summary>
    /// <see cref="WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, Func{HeldDirectory, IReadOnlyList{HeldName}?}, CancellationToken)"/>,
    /// where whoever walks may say how <paramref name="top"/> is held anew: then a directory removed, with all it held, while
    /// the walk was below it does not end the walk. It goes on from the nearest directory on the way that still stands as
    /// itself, found from <paramref name="top"/> down, and nothing met before is met again: each directory given up is said
    /// (<see cref="HeldWalkKind.Gone"/>), deepest first; then the outermost of them, by its entry, as one that fell
    /// (<see cref="HeldWalkKind.Fell"/>) - or, where a directory stands under its name by now, entered as any other, once: one
    /// that goes again while it is so entered fell, so the walk ends however often what it walks goes.
    /// </summary>
    /// <param name="top">The directory to walk, which this takes over: let go once the walk ends, however it ends. It is always listed.</param>
    /// <param name="enters">Whether a directory is entered, as the walk without <paramref name="again"/> asks it.</param>
    /// <param name="listed">What a directory entered holds, as whoever walks says it; null where it is to be listed.</param>
    /// <param name="again">Holds <paramref name="top"/> anew, for the walk to let go; null where a directory gone ends the walk.</param>
    /// <param name="cancellationToken">Stops the walk between entries.</param>
    /// <exception cref="IOException"><paramref name="top"/> could not be listed or held anew, or a directory walked is no longer in the one it was entered from.</exception>
    /// <exception cref="HeldAboveGoneException"><paramref name="top"/> itself is gone, or, where <paramref name="again"/> is null, a directory the walk was to come back to.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list <paramref name="top"/>.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal static IEnumerable<HeldWalkStep> WalkWhere(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, Func<HeldDirectory, IReadOnlyList<HeldName>?>? listed, Func<HeldDirectory>? again, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(enters);

        return Walked(top, enters, listed, again, cancellationToken);
    }

    /// <summary>The walk <see cref="WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, CancellationToken)"/> makes, a listing of whoever walks taken where one is given, its arguments checked.</summary>
    private static IEnumerable<HeldWalkStep> Walked(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, Func<HeldDirectory, IReadOnlyList<HeldName>?>? listed, Func<HeldDirectory>? again, CancellationToken cancellationToken)
    {
        var current = top;
        var levels = new Stack<WalkedLevel>();

        try
        {
            levels.Push(new WalkedLevel(Entry: null, string.Empty, Ordered(top, top.Entries(), string.Empty, enters)));

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var level = levels.Peek();

                if (level.Pending.TryDequeue(out var pending))
                {
                    if (!pending.Entered)
                    {
                        yield return new HeldWalkStep(HeldWalkKind.Met, current, level.Relative, pending.Entry);
                        continue;
                    }

                    HeldDirectory? child = null;
                    Exception? fell = null;

                    try
                    {
                        child = current.Below(pending.Entry, make: false);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        fell = ex;
                    }

                    if (child is null)
                    {
                        yield return new HeldWalkStep(HeldWalkKind.Fell, current, level.Relative, pending.Entry, Why: fell);
                        continue;
                    }

                    var relative = System.IO.Path.Join(level.Relative, pending.Entry.Said);
                    Exception? unread = null;
                    var handed = false;

                    try
                    {
                        yield return new HeldWalkStep(HeldWalkKind.Entering, current, level.Relative, pending.Entry, child);

                        Queue<(HeldName Entry, bool Entered)>? below = null;

                        try
                        {
                            // Its entries are judged in it, the directory they are in: never in the one it is in.
                            below = Ordered(child, listed?.Invoke(child) ?? child.Entries(), relative, enters);
                        }
                        catch (Exception ex) when (KnownCauses.FileFailure(ex))
                        {
                            unread = ex;
                        }

                        if (below is not null)
                        {
                            // Let go while what is below it is walked, where it can be held again as itself; kept where it
                            // cannot: nothing tells it, or the one entered may be listed and not searched, so nothing climbs
                            // out of it - which would end the walk.
                            level.Above = current.LetGoBelow(child);
                            levels.Push(new WalkedLevel(pending.Entry, relative, below) { Renewed = level.Renewed || (pending.Entry.Told && level.Renews.Contains(pending.Entry.Name)) });
                            current = child;
                            handed = true;
                        }
                    }
                    finally
                    {
                        if (!handed)
                        {
                            child.Dispose();
                        }
                    }

                    if (unread is not null)
                    {
                        yield return new HeldWalkStep(HeldWalkKind.Unread, current, level.Relative, pending.Entry, Why: unread);
                    }

                    continue;
                }

                var went = levels.Pop();

                if (!levels.TryPeek(out var above))
                {
                    yield break;
                }

                HeldDirectory? held = null;
                HeldAboveGoneException? gone = null;

                try
                {
                    held = above.Above!.Back(current);
                }
                catch (HeldAboveGoneException ex) when (again is not null)
                {
                    gone = ex;
                }

                if (held is null)
                {
                    current.Dispose();
                    (current, var standing) = NearestStanding(again!(), [.. levels.Reverse()], gone!);

                    yield return new HeldWalkStep(HeldWalkKind.Gone, current, above.Relative, went.Entry!);

                    while (levels.Count > standing)
                    {
                        went = levels.Pop();
                        went.Above?.Dispose();

                        yield return new HeldWalkStep(HeldWalkKind.Gone, current, levels.Peek().Relative, went.Entry!);
                    }

                    var nearest = levels.Peek();
                    var entry = went.Entry!;

                    // A directory made under the name since is another, none of which was met: entered as any other, once.
                    if (!went.Renewed && entry.Told && current.KindOf(entry.Name) == PathKind.Directory)
                    {
                        nearest.Renews.Add(entry.Name);
                        nearest.Pending.Enqueue((entry, enters(current, entry, nearest.Relative)));
                    }
                    else
                    {
                        yield return new HeldWalkStep(HeldWalkKind.Fell, current, nearest.Relative, entry, Why: gone);
                    }

                    continue;
                }

                above.Above = null;
                current.Dispose();
                current = held;

                yield return new HeldWalkStep(HeldWalkKind.Left, current, above.Relative, went.Entry!);
            }
        }
        finally
        {
            current.Dispose();

            foreach (var level in levels)
            {
                level.Above?.Dispose();
            }
        }
    }

    /// <summary>
    /// The nearest directory of <paramref name="way"/> - the directories a walk stands in, the one it began at first, each let
    /// go as the one below it was entered - that still stands as itself: each entered from <paramref name="top"/> down by its
    /// entry in the one above and told by what tells it, never by its name alone, up to the last or to the one before the
    /// first that is gone or is another by now. Each one passed is let go again as a walk lets one go.
    /// </summary>
    /// <param name="top">The directory the walk began at, held anew: taken over, let go where another is answered.</param>
    /// <param name="way">The directories on the way, let go.</param>
    /// <param name="gone">What the walk met, raised where the directory it began at is itself another by now.</param>
    /// <returns>The directory, held, and how many of the way stand.</returns>
    private static (HeldDirectory Held, int Standing) NearestStanding(HeldDirectory top, IReadOnlyList<WalkedLevel> way, HeldAboveGoneException gone)
    {
        var current = top;

        try
        {
            if (!way[0].Above!.Is(current))
            {
                throw gone;
            }

            for (var at = 0; ; at++)
            {
                way[at].Above!.Dispose();
                way[at].Above = null;

                if (at == way.Count - 1)
                {
                    return (current, at + 1);
                }

                HeldDirectory below;

                try
                {
                    below = current.Below(way[at + 1].Entry!, make: false);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    return (current, at + 1);
                }

                try
                {
                    if (!way[at + 1].Above!.Is(below))
                    {
                        below.Dispose();
                        return (current, at + 1);
                    }

                    way[at].Above = current.LetGoBelow(below);
                }
                catch
                {
                    below.Dispose();
                    throw;
                }

                current = below;
            }
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    /// <summary>The entries of the directory <paramref name="parent"/> a walk lists, each with whether it is entered: those that are not first, each as the listing named it.</summary>
    private static Queue<(HeldName Entry, bool Entered)> Ordered(HeldDirectory parent, IReadOnlyList<HeldName> entries, string relative, Func<HeldDirectory, HeldName, string, bool> enters)
    {
        var marked = entries.Select(entry => (Entry: entry, Entered: entry.Kind == PathKind.Directory && enters(parent, entry, relative))).ToList();

        return new Queue<(HeldName Entry, bool Entered)>([.. marked.Where(one => !one.Entered), .. marked.Where(one => one.Entered)]);
    }

    /// <summary>
    /// One directory a walk is in (<see cref="Walk"/>): its entry in the directory it is in, its path from where
    /// the walk began, and what is left of it to meet - and, once a directory below it is entered, it let go
    /// (<see cref="LetGoBelow"/>).
    /// </summary>
    /// <param name="Entry">Its entry in the directory it is in; null for the directory the walk began at.</param>
    /// <param name="Relative">Its path from the directory the walk began at; empty for that one.</param>
    /// <param name="Pending">The entries of it not yet met, each with whether it is entered.</param>
    private sealed record WalkedLevel(HeldName? Entry, string Relative, Queue<(HeldName Entry, bool Entered)> Pending)
    {
        /// <summary>It, let go while a directory below it is walked, or kept held where it could not be (<see cref="LetGoBelow"/>); null until one is entered.</summary>
        public LeftAbove? Above { get; set; }

        /// <summary>The names in it entered again, each a directory made under the name of one that went while the walk was below it.</summary>
        public HashSet<string> Renews { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether it was so entered again, or lies in one that was: gone once more, it is not entered a third time.</summary>
        public bool Renewed { get; init; }
    }

    /// <summary>
    /// Whether a volume is mounted on the directory <paramref name="name"/> of this one, which a removal never goes into: on
    /// Windows one is a reparse point, never held as a directory here, and is refused as itself when it is removed; on Linux
    /// a directory the system marks the root of a mount, a bind mount of a directory on the same volume among them, or one
    /// on another device where the system cannot say; on macOS one on another device.
    /// </summary>
    /// <param name="name">One name, a directory of this one.</param>
    /// <exception cref="LinkOnTheWayException">It is a link.</exception>
    /// <exception cref="DirectoryNotFoundException">It is not there, or it is a file.</exception>
    /// <exception cref="IOException">What it is could not be read.</exception>
    public bool IsMountedOn(string name)
    {
        using var below = Below(name, make: false);

        return _native.IsMountedOn(_handle, below._handle, below.Path);
    }

    /// <summary>
    /// Whether a volume is mounted on <paramref name="entry"/>, a directory of this one as a listing named it, asked without
    /// opening it to read (<see cref="IHeldNative.IsMountedAt"/>): what tells a volume this process may not open, as one of
    /// another user's is, from a directory it may not look in. Never one whose name is no UTF-8, which is then refused as what
    /// could not be looked in; nor, on Windows, any directory, whose mounts are links (<see cref="MountsAVolume"/>).
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">What it is could not be read.</exception>
    internal bool IsMountedUnopened(HeldName entry)
        => entry.Bytes is null && _native.IsMountedAt(_handle, entry.Name, Reached.Then(Checked(entry.Name)));

    /// <summary>
    /// Whether <paramref name="entry"/>, an entry of this directory as a listing named it, is a link that mounts a volume - a
    /// folder mount point, the link Windows keeps for a volume mounted on a directory, which is never held as a directory
    /// here (<see cref="IsMountedOn"/>): a walk that goes into no mount meets one as a link, and asks this of it. Never one
    /// that is no link, nor one whose name is no UTF-8, which Linux alone keeps and where no mount is a link.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not read the link, so what it is cannot be told.</exception>
    /// <exception cref="IOException">The link could not be read.</exception>
    internal bool MountsAVolume(HeldName entry)
        => entry is { Kind: PathKind.Link, Bytes: null } && LinkOf(entry.Name) is { Kind: LinkTargetKind.MountedVolume };

    /// <summary>
    /// The directory <paramref name="entry"/> of this one, held as itself (<see cref="Below(HeldName, bool, string?)"/>) for a
    /// removal to empty, all of it or all but what it keeps: refused where a volume is mounted on it (<see cref="RefuseAMount"/>),
    /// so nothing on that volume is removed. The way a removal goes into the first level below the directory it holds: this
    /// directory's own (<see cref="DeleteDirectory(HeldName, CancellationToken, HeldFreed?)"/>), a removal that keeps entries below it and
    /// empties the directories on their way (a host's copy's, all but its marker), and a removal given a place by name
    /// (<see cref="BelowToEmpty(string)"/>). Every deeper level is gone into by the removal's own walk, which refuses a
    /// mount there alike, from the directory it holds.
    /// </summary>
    /// <param name="entry">The entry, in this directory, as a listing named it.</param>
    /// <exception cref="LinkOnTheWayException">It is a link.</exception>
    /// <exception cref="DirectoryNotFoundException">It is not there, or it is a file.</exception>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it; nothing of it has been removed.</exception>
    public HeldDirectory BelowToEmpty(HeldName entry) => ToEmpty(Below(entry, make: false));

    /// <summary>
    /// The directory named <paramref name="name"/> in this one, held as <see cref="BelowToEmpty(HeldName)"/> holds an entry
    /// a listing named: for a removal given a place by name - the slot a tree keeps its mutation workers in - rather than
    /// one it listed.
    /// </summary>
    /// <param name="name">The directory's name, in this directory.</param>
    /// <exception cref="LinkOnTheWayException">It is a link.</exception>
    /// <exception cref="DirectoryNotFoundException">It is not there, or it is a file.</exception>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it; nothing of it has been removed.</exception>
    public HeldDirectory BelowToEmpty(string name) => ToEmpty(Below(name, make: false));

    /// <summary><paramref name="below"/>, held, refused and let go where a volume is mounted on it (<see cref="RefuseAMount"/>).</summary>
    private HeldDirectory ToEmpty(HeldDirectory below)
    {
        try
        {
            RefuseAMount(below);
        }
        catch
        {
            below.Dispose();
            throw;
        }

        return below;
    }

    /// <summary>
    /// Refuses to go into <paramref name="below"/>, a directory of this one a removal is about to empty, where a volume is
    /// mounted on it (<see cref="IsMountedOn"/>): emptied, everything on that volume would go, and it is never unmounted.
    /// </summary>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it; nothing of it has been removed.</exception>
    private void RefuseAMount(HeldDirectory below)
    {
        if (_native.IsMountedOn(_handle, below._handle, below.Path))
        {
            throw JunctionRemovalException.Mounted(below.Path, []);
        }
    }

    /// <summary>Why a removal does not go into a directory a volume is mounted on, as a refusal says it, on every system.</summary>
    internal const string MountedThere = "a mounted volume is there, and it is never unmounted here";

    /// <summary>Removes everything in this directory, each entry as <see cref="DeleteDirectory(string)"/> removes it, and leaves it standing.</summary>
    public void Empty() => Empty([], CancellationToken.None);

    /// <summary>
    /// Removes everything in this directory but the entries <paramref name="keeping"/> names, each as
    /// <see cref="DeleteDirectory(string)"/> removes it, and leaves it standing with them; stopped between one entry and
    /// the next, at any depth, where <paramref name="cancellationToken"/> asks. An entry named by bytes that are no UTF-8
    /// goes by them, never by the name it reads as.
    /// </summary>
    /// <param name="keeping">The names of the entries that stay, as a path says them (<see cref="HeldName.Said"/>).</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <exception cref="IOException">An entry could not be removed; what was removed before it stays removed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    public void Empty(IReadOnlyCollection<string> keeping, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keeping);

        foreach (var entry in Entries())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (keeping.Contains(entry.Said, StringComparer.Ordinal))
            {
                continue;
            }

            if (entry.Kind == PathKind.Directory)
            {
                DeleteDirectory(entry, cancellationToken);
            }
            else
            {
                RemoveEntry(entry, cancellationToken);
            }
        }
    }

    /// <summary>Removes the directory <paramref name="name"/> of this directory where it is empty; false where it holds anything, or is no directory.</summary>
    /// <param name="name">One name.</param>
    /// <exception cref="IOException">It could not be removed for any other reason.</exception>
    public bool RemoveIfEmpty(string name)
    {
        try
        {
            _native.Remove(_handle, Checked(name), directory: true, Walked(name));
            return true;
        }
        catch (Exception ex) when (ex is HeldNotEmptyException or HeldNotADirectoryException or FileNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Renames the entry <paramref name="name"/> of this directory to <paramref name="newName"/> in <paramref name="into"/>,
    /// the entry renamed as itself - a link moved as the link - replacing what is there only where <paramref name="replace"/>.
    /// </summary>
    /// <param name="name">One name in this directory.</param>
    /// <param name="into">The directory it goes into; this one for a rename in place.</param>
    /// <param name="newName">Its name there.</param>
    /// <param name="replace">Whether an entry there is replaced; refused where false and one is.</param>
    /// <exception cref="IOException">It could not be renamed, or an entry is there and it was not to be replaced.</exception>
    public void Move(string name, HeldDirectory into, string newName, bool replace)
    {
        ArgumentNullException.ThrowIfNull(into);

        _native.Rename(_handle, Checked(name), into._handle, into.Checked(newName), replace, Walked(name), into.Walked(newName));
    }

    /// <summary>
    /// The directory <paramref name="name"/> of this one, held as itself - a link or a file there refused, never renamed nor
    /// gone through, as <see cref="Below(string, bool, string?)"/> refuses one - then renamed <paramref name="newName"/> in
    /// place as the very directory held (<see cref="IHeldNative.RenameHeld"/>): on Windows by its handle, on Linux and macOS
    /// by its name, the entry at the new name then checked to be the directory held and refused otherwise; replacing what is
    /// there only where <paramref name="replace"/>, and returned held by its new name. The one way a directory is renamed and
    /// then entered: what is renamed and entered is the directory held, or the rename is refused - a link put at its name
    /// since it was held is never renamed unsaid.
    /// </summary>
    /// <param name="name">One name in this directory.</param>
    /// <param name="newName">Its new name.</param>
    /// <param name="replace">Whether an entry at the new name is replaced: on a file system that finds names in any case, the directory itself.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it.</param>
    /// <exception cref="LinkOnTheWayException">It is a link, or a link put at its name since it was held was what the rename took.</exception>
    /// <exception cref="NotTheHeldDirectoryException">What the rename took was something else put at its name since it was held.</exception>
    /// <exception cref="DirectoryNotFoundException">It is not there, or it is a file.</exception>
    /// <exception cref="IOException">It could not be renamed.</exception>
    internal HeldDirectory Renamed(string name, string newName, bool replace, string? asked = null)
    {
        var path = Walked(name);
        var opened = _native.OpenToRename(_handle, Checked(name), path);
        var held = opened.Handle is { } handle ? new HeldDirectory(_native, handle, path) : throw NotADirectory(opened.Kind, path.Text, asked ?? path.Text);

        try
        {
            var renamed = Walked(newName);

            _native.RenameHeld(_handle, Checked(name), held._handle, Checked(newName), replace, held.Reached, renamed);
            held.Reached = renamed;

            return held;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Hard-links the entry <paramref name="name"/> of this directory as <paramref name="newName"/> in <paramref name="into"/>:
    /// the entry itself, a link not followed, so what <paramref name="into"/> then holds is the very inode this one does,
    /// and how it stands is the tree's own (<see cref="TreeMirror"/>). What there is instead is told by how it stands in
    /// <paramref name="into"/> once linked, as an inode's kind cannot change.
    /// </summary>
    /// <param name="name">One name in this directory.</param>
    /// <param name="into">The directory the link is made in.</param>
    /// <param name="newName">Its name there.</param>
    /// <exception cref="IOException">It could not be linked: a directory, or gone since it was listed.</exception>
    internal void Link(string name, HeldDirectory into, string newName)
    {
        ArgumentNullException.ThrowIfNull(into);

        _native.Link(_handle, Checked(name), into._handle, into.Checked(newName), Child(name));
    }

    /// <summary>
    /// Takes from the entry <paramref name="name"/> of this directory what its own access list lets the programs of containers write, a link itself and
    /// never what it leads to: so what is made in it afterwards is born with none of it either. Only Windows lets a container in by
    /// such a list, which work may give what it makes; elsewhere nothing is asked. Nothing where nothing is there.
    /// </summary>
    /// <param name="name">One name in this directory.</param>
    /// <param name="below">Whether everything below it is closed so too, the directory before what is in it.</param>
    /// <param name="cancellationToken">Stops the walk between entries.</param>
    /// <exception cref="IOException">The list of an entry could not be read or written, or a directory below could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not.</exception>
    internal void CloseToContainers(string name, bool below, CancellationToken cancellationToken)
    {
        if (!_native.ListsLetContainersIn)
        {
            return;
        }

        Close(this, name);

        if (!below || KindOf(name) != PathKind.Directory)
        {
            return;
        }

        foreach (var step in Walk(Below(name, make: false), static (entry, _) => entry.Kind == PathKind.Directory, cancellationToken))
        {
            switch (step.Kind)
            {
                case HeldWalkKind.Met or HeldWalkKind.Entering:
                    Close(step.Directory, step.Entry.Name);
                    break;

                // Gone, or put in its place, since it was listed.
                case HeldWalkKind.Fell when step.Why is LinkOnTheWayException or DirectoryNotFoundException:
                    Close(step.Directory, step.Entry.Name);
                    break;

                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    ExceptionDispatchInfo.Throw(step.Why!);
                    break;
            }
        }

        static void Close(HeldDirectory held, string name) => held._native.CloseToContainers(held._handle, held.Checked(name), held.Walked(name));
    }

    /// <summary>Makes in this directory the link <paramref name="name"/> that says it leads to <paramref name="target"/>, as it is spelt.</summary>
    /// <param name="target">What the link says, as it is spelt.</param>
    /// <param name="name">One name in this directory.</param>
    /// <exception cref="IOException">It could not be made, or something is there already.</exception>
    internal void MakeLink(string target, string name) => _native.MakeLink(_handle, target, Checked(name), Child(name));

    /// <summary>
    /// Makes in <paramref name="into"/> the link <paramref name="newName"/>, saying what the link <paramref name="name"/> of this
    /// directory says, byte for byte as the system keeps it.
    /// </summary>
    /// <param name="name">One name in this directory, a link.</param>
    /// <param name="into">The directory the link is made in.</param>
    /// <param name="newName">Its name there.</param>
    /// <exception cref="FileNotFoundException">No link is there.</exception>
    /// <exception cref="IOException">It could not be read or made.</exception>
    internal void CopyLink(string name, HeldDirectory into, string newName)
    {
        ArgumentNullException.ThrowIfNull(into);

        _native.CopyLink(_handle, Checked(name), into._handle, into.Checked(newName), Child(name));
    }

    /// <summary>
    /// What tells the entry <paramref name="name"/> of this directory from every other file this machine holds or held,
    /// without opening it (<see cref="IHeldNative.EntryIdentityOf(SafeFileHandle, string, WalkedPath)"/>), its path made only
    /// where a fault names it. Null where nothing is there, or this system cannot say.
    /// </summary>
    /// <param name="name">One name.</param>
    internal byte[]? IdentityOf(string name) => _native.EntryIdentityOf(_handle, Checked(name), Reached.Then(Checked(name)));

    /// <summary>
    /// Whether the name <paramref name="name"/> of this directory still holds the very file <paramref name="file"/> is open
    /// on - what a removal of a file held asks before it removes by name, so one put at that name since, another's, is
    /// never removed (<see cref="MirrorLock"/>, <see cref="IFileSystem.CreateNew"/>); <see langword="null"/> where this
    /// system cannot tell one file from another there. Told by what tells files there are at once
    /// (<see cref="IHeldNative.ToldAtOnce"/>), the file being held open. Opened by this very name, the file is told so on
    /// every file system; by another it had, not on one that numbers files by their names: there the one file reads as
    /// another at this name, and only what it holds can tell (<see cref="Execution.SystemsClaim"/>).
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="file">The file, opened by that name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">It could not be asked.</exception>
    internal bool? StillHolds(string name, SafeFileHandle file)
    {
        byte[]? held;

        try
        {
            held = _native.IdentityOf(file, Reached.Then(Checked(name)));
        }
        catch (FileNotFoundException)
        {
            // No name holds what it is open on any more.
            return false;
        }

        return held is null ? null : IdentityOf(name) is { } named && _native.ToldAtOnce(named).SequenceEqual(_native.ToldAtOnce(held));
    }

    /// <summary>
    /// What tells this directory from every other on this machine, read by its handle (<see cref="IHeldNative.IdentityOf"/>),
    /// its path made only where a fault names it.
    /// </summary>
    internal byte[]? Identity() => _native.IdentityOf(_handle, Reached);

    /// <summary>
    /// What tells <paramref name="opened"/>, a file this directory opened by <paramref name="name"/>
    /// (<see cref="OpenRead"/>), from every other, read by its handle - as <see cref="IdentityOf(string)"/> tells the entry
    /// there - its path made only where a fault names it.
    /// </summary>
    /// <param name="opened">The file, open.</param>
    /// <param name="name">The name it was opened by.</param>
    internal byte[]? IdentityOf(FileStream opened, string name) => _native.IdentityOf(opened.SafeFileHandle, Reached.Then(Checked(name)));

    /// <summary>
    /// Where the directory held stands, as the system names it by its handle (<see cref="OpenedFiles"/>): taken only once it
    /// is checked to name this very directory (<see cref="Named"/>) - the name a walk takes for a root or a volume it holds
    /// too (<see cref="HeldLinkWalk"/>), each place below it held a name at a time, and checked before the walk answers.
    /// </summary>
    /// <exception cref="IOException">The system would not name it, or the name it gives does not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not tell it from every other.</exception>
    public string FinalPath() => Named(_native, Identity(), _native.FinalPathOf(_handle, Reached));

    /// <summary>
    /// The whole path the system names what <paramref name="handle"/> holds by - a file or a directory this process opened -
    /// as <paramref name="native"/> asks it (<see cref="IHeldNative.FinalPathOf"/>), taken only once it is checked to name
    /// that very file (<see cref="Named"/>): the one way a name the system gives an open file is taken
    /// (<see cref="IFileSystem.FinalPathOf"/>, <see cref="IFileSystem.FinalPathAt"/>).
    /// </summary>
    /// <param name="native">How the name is asked, and each directory on its way acted on: this system's own, or what a test stands in for it.</param>
    /// <param name="handle">What is open.</param>
    /// <param name="path">What was opened, as its opener spelt it: said only where something is said of it.</param>
    /// <exception cref="IOException">The system would not name it, or the name it gives does not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not tell it from every other.</exception>
    internal static string OpenedName(IHeldNative native, SafeFileHandle handle, string path)
    {
        ArgumentNullException.ThrowIfNull(native);

        var named = native.FinalPathOf(handle, WalkedPath.Whole(path));

        return Named(native, native.IdentityOf(handle, WalkedPath.Whole(named)), named);
    }

    /// <summary>
    /// <paramref name="named"/>, the whole path the system gave what <paramref name="identity"/> tells from every other, once
    /// it is checked to name that very file or directory: walked back by name from its root as the system follows it, each
    /// directory on the way passed into as itself (<see cref="Pass(string)"/>) - a link there never followed, but a folder
    /// a volume is mounted in, which the system names a volume with no letter of its own through, followed into the root of
    /// the volume it mounts (<see cref="MountedAt"/>) - and what its last name holds told from every other as what was named
    /// is (<see cref="IdentityOf(string)"/>), the root's own where it is a root, the mounted volume's root where it is a
    /// folder mount that is not what was named. So no name the system gives is taken unchecked: macOS names a path deeper
    /// than it keeps by its last names alone, and an answer cut short on any system names another place. One that leads
    /// elsewhere, to nothing, or through what is no directory, and one whose place cannot be told from another - on a
    /// volume that cannot tell a file from every other, as FAT and a share that passes no file's number cannot, every one -
    /// is refused, naming why.
    /// </summary>
    /// <param name="native">How each directory on its way is acted on.</param>
    /// <param name="identity">What tells what was named from every other; null where that cannot be told.</param>
    /// <param name="named">The whole path the system gave it.</param>
    /// <exception cref="IOException">The name does not lead to it, or whether it does cannot be told.</exception>
    internal static string Named(IHeldNative native, byte[]? identity, string named)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(named);

        string? why;
        Exception? cause = null;

        try
        {
            why = identity is null ? "what it is given for cannot be told from every other" : Unled(native, identity, named);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
        {
            (why, cause) = ($"it could not be walked: {ex.Message}", ex);
        }

        return why is null ? named : throw new IOException(ReportText.Sentence($"'{named}', the name the system gives, is not taken: {why}"), cause);
    }

    /// <summary>
    /// Why <paramref name="path"/>, a whole path, walked by name from its root as <see cref="Named"/> walks a name the system
    /// gives - each directory on the way passed into as itself, no link followed but a folder a volume is mounted in - does
    /// not lead to what <paramref name="identity"/> tells; null where it does. Each name opened once, so linear in the path:
    /// what tells a directory a walk borrowed still stands at its own path (<see cref="HeldLinkWalk"/>).
    /// </summary>
    /// <param name="path">The path, whole.</param>
    /// <param name="identity">What tells what should stand there from every other.</param>
    /// <exception cref="IOException">It could not be walked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not pass a directory on the way.</exception>
    /// <exception cref="ArgumentException">A name on it is no name an entry can have: <c>.</c> or <c>..</c>.</exception>
    internal string? Unled(string path, byte[] identity) => Unled(_native, identity, path);

    /// <summary>The directory at the names <paramref name="below"/> below this one, held by one open that follows no link; null where it cannot be so held (<see cref="IHeldNative.OpenStraight"/>).</summary>
    /// <param name="below">The names, parted as this system parts them.</param>
    /// <param name="path">Its whole path.</param>
    internal HeldDirectory? Straight(string below, string path) => _native.OpenStraight(_handle, below, path) is { } handle ? new HeldDirectory(_native, handle, path) : null;

    /// <summary>
    /// Why <paramref name="named"/>, walked by name as <see cref="Named"/> walks it, does not lead to what
    /// <paramref name="identity"/> tells; null where it does.
    /// </summary>
    private static string? Unled(IHeldNative native, byte[] identity, string named)
    {
        if (PlatformPaths.Root(named) is not { Length: > 0 } root)
        {
            return "it is no whole path";
        }

        var names = named[root.Length..].Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries);
        var anchor = System.IO.Path.TrimEndingDirectorySeparator(root);
        var at = new HeldDirectory(native, native.OpenAnchor(anchor), anchor);

        try
        {
            for (var each = 0; each < names.Length - 1; each++)
            {
                var (below, kind) = at.Pass(names[each]);

                below ??= kind == PathKind.Link ? at.MountedAt(names[each]) : null;

                if (below is null)
                {
                    return $"'{System.IO.Path.Join([root, .. names[..(each + 1)]])}' is {(kind == PathKind.None ? "not there" : kind == PathKind.Link ? "a link" : "no directory")}";
                }

                at.Dispose();
                at = below;
            }

            if (names.Length == 0)
            {
                return Unlike(at.Identity(), identity);
            }

            if (Unlike(at.IdentityOf(names[^1]), identity) is not { } unlike)
            {
                return null;
            }

            using var mounted = at.MountedAt(names[^1]);

            return mounted is null ? unlike : Unlike(mounted.Identity(), identity);
        }
        finally
        {
            at.Dispose();
        }
    }

    /// <summary>Why <paramref name="told"/>, what is there, is not what <paramref name="identity"/> tells; null where it is.</summary>
    private static string? Unlike(byte[]? told, byte[] identity)
        => told is null ? "nothing there can be told from every other"
            : told.AsSpan().SequenceEqual(identity) ? null
            : "another is there";

    /// <summary>
    /// The root of the volume the entry <paramref name="name"/> of this directory mounts, held, where it is a folder mount
    /// point - a link Windows keeps that says a volume's root by its number and nothing below it - as the system follows
    /// one; null where no such link is there, as a link that says anything else is no folder a volume is mounted in.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not read the link, or hold the volume's root.</exception>
    /// <exception cref="IOException">The link could not be read, or the volume's root could not be held.</exception>
    private HeldDirectory? MountedAt(string name)
    {
        if (LinkOf(name) is not { Kind: LinkTargetKind.MountedVolume } target)
        {
            return null;
        }

        // What the link says starts with Windows' own \??\, which a path opened by Win32 spells \\?\: a folder mount point
        // says the volume's root, its separator kept, and nothing below it.
        var spelt = @"\\?\" + target.Path[4..];

        return PlatformPaths.Root(spelt) is { } root && root == spelt && PathContainment.IsSeparator(root[^1])
            ? new HeldDirectory(_native, _native.OpenAnchor(root), root)
            : null;
    }

    /// <summary>
    /// A link to the directory held, on Linux alone (<see cref="OpenedFiles.DescriptorPath"/>): for what asks the system by
    /// a path, while it is held.
    /// </summary>
    internal string DescriptorPath => OpenedFiles.DescriptorPath(_handle);

    /// <inheritdoc/>
    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// What a name on the way that is no directory raises: a link refused naming it, else a part of the path not found, as
    /// the runtime says of a file where a directory should be - something there told apart from nothing
    /// (<see cref="NoDirectoryOnTheWayException"/>).
    /// </summary>
    /// <param name="kind">What is there.</param>
    /// <param name="path">The entry.</param>
    /// <param name="asked">The path the caller asked about.</param>
    internal static Exception NotADirectory(PathKind kind, string path, string asked) => kind switch
    {
        PathKind.Link => new LinkOnTheWayException(path, asked),
        PathKind.None => new DirectoryNotFoundException($"Could not find a part of the path '{asked}': '{path}' is not there."),
        _ => new NoDirectoryOnTheWayException(path, asked),
    };

    /// <summary>
    /// Why a rename by a held directory's name is refused, by what stands at the new name once renamed: a link, put at the
    /// name since the directory was held (<see cref="LinkOnTheWayException"/>); nothing, which something moved or removed
    /// since - what the rename took is not told, so it is the machine's, run again (a plain <see cref="IOException"/>); or
    /// anything else, put there since (<see cref="NotTheHeldDirectoryException"/>).
    /// </summary>
    /// <param name="standing">What stands at the new name, itself.</param>
    /// <param name="to">The new name's path.</param>
    /// <param name="from">Where the directory was held.</param>
    internal static IOException NotRenamedAsHeld(PathKind standing, WalkedPath to, WalkedPath from) => standing switch
    {
        PathKind.Link => new LinkOnTheWayException(to, from),
        PathKind.None => new IOException($"'{to.Text}' is not there once '{from.Text}' was renamed to it: what was renamed was moved or removed since"),
        _ => new NotTheHeldDirectoryException(to.Text, from.Text),
    };

    /// <summary>Removes an entry that is no directory as itself, or a directory put in its place since, whole.</summary>
    private void RemoveEntry(HeldName entry, CancellationToken cancellationToken, HeldFreed? freed = null)
    {
        try
        {
            RemoveIfThere(entry, directory: false, Child(entry), freed);
        }
        catch (HeldIsADirectoryException)
        {
            DeleteDirectory(entry, cancellationToken, freed);
        }
    }

    /// <summary>
    /// Removes an entry as itself alone - one that could not be held as a directory - and nothing where nothing is there; a
    /// directory met so is said by the refusal that meets it, never emptied from here.
    /// </summary>
    private void RemoveItself(HeldName entry) => RemoveIfThere(entry, directory: false, Child(entry));

    /// <summary>
    /// Removes the entry <paramref name="entry"/> of this directory by the name the listing gave it: its name where that is
    /// told, else its bytes (<see cref="HeldName.Bytes"/>) - never a name it reads as, which the system takes for no name.
    /// </summary>
    private void Remove(HeldName entry, bool directory, string path)
    {
        if (entry.Bytes is { } bytes)
        {
            _native.Remove(_handle, bytes, directory, path);
            return;
        }

        _native.Remove(_handle, Checked(entry.Name), directory, path);
    }

    /// <summary>
    /// <see cref="Remove(HeldName, bool, string)"/>, nothing there taken as removed: an entry another removal of the same
    /// tree reached first - two agents removing one at once - is gone as this one was to make it, an empty directory the
    /// other finished removing among them. The one owner of that rule for every entry a removal of a tree reaches.
    /// </summary>
    private void RemoveIfThere(HeldName entry, bool directory, string path, HeldFreed? freed = null)
    {
        try
        {
            if (freed is not null && !directory && entry is { Kind: PathKind.File, Told: true })
            {
                freed.Bytes += _native.RemoveCounted(_handle, Checked(entry.Name), WalkedPath.Whole(path));
                return;
            }

            Remove(entry, directory, path);
        }
        catch (FileNotFoundException)
        {
        }
    }

    /// <summary>
    /// This directory, let go while <paramref name="below"/> - a directory held in it - is walked, where it can be held again
    /// as itself from that one: kept only as what tells it from every other directory, read now; or kept held where it
    /// cannot be - nothing tells it, as a Windows volume that keeps no file id, or nothing climbs out of the one below to it
    /// (<see cref="IHeldNative.ClimbsOutOf"/>). The one owner of letting go of the directory above on the way down a walk
    /// and holding it again on the way back (<see cref="LeftAbove.Back"/>), so a walk however deep holds a few directories
    /// at once - but on a volume that keeps nothing to tell a directory by, where every level stays held. This one is the
    /// returned one's from here on: whoever let it go no longer disposes it.
    /// </summary>
    /// <param name="below">A directory held in this one.</param>
    /// <exception cref="IOException">What tells it could not be read.</exception>
    internal LeftAbove LetGoBelow(HeldDirectory below)
    {
        ArgumentNullException.ThrowIfNull(below);

        var identity = _native.IdentityOf(_handle, Reached);

        if (identity is null || !below._native.ClimbsOutOf(below._handle))
        {
            return LeftAbove.Kept(Reached, identity, this);
        }

        Dispose();
        return LeftAbove.LetGo(Reached, identity);
    }

    /// <summary>
    /// A directory a walk went below and let go (<see cref="LetGoBelow"/>): what tells it, and its path as the walk made it,
    /// or it, held, where it could not be let go. Two shapes, each made by its own maker: let go, what tells it always there
    /// (<see cref="LetGo"/>); or kept (<see cref="Kept"/>), handed back once, then held again by what tells it where something
    /// does - so nothing that tells no directory is ever handed to the system to hold one by.
    /// </summary>
    internal sealed class LeftAbove : IDisposable
    {
        private readonly WalkedPath _path;
        private readonly byte[]? _identity;
        private HeldDirectory? _kept;

        private LeftAbove(WalkedPath path, byte[]? identity, HeldDirectory? kept)
        {
            _path = path;
            _identity = identity;
            _kept = kept;
        }

        /// <summary>A directory let go, held again as itself by what tells it.</summary>
        /// <param name="path">Its path as the walk made it.</param>
        /// <param name="identity">What tells it.</param>
        internal static LeftAbove LetGo(WalkedPath path, byte[] identity)
        {
            ArgumentNullException.ThrowIfNull(identity);
            return new LeftAbove(path, identity, null);
        }

        /// <summary>A directory kept held where it could not be let go.</summary>
        /// <param name="path">Its path as the walk made it.</param>
        /// <param name="identity">What tells it; null where nothing does, and then it is handed back once alone.</param>
        /// <param name="kept">It, held.</param>
        internal static LeftAbove Kept(WalkedPath path, byte[]? identity, HeldDirectory kept)
        {
            ArgumentNullException.ThrowIfNull(kept);
            return new LeftAbove(path, identity, kept);
        }

        /// <summary>
        /// The directory, held again as the walk comes back to it from <paramref name="child"/>, the one it went below to -
        /// still held, as what reaches it is asked of that one: kept, or held again as itself
        /// (<see cref="IHeldNative.OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>), its path made only where a fault names
        /// it; one the system finds gone - removed, with all it held, while the walk was below it - raised as such
        /// (<see cref="HeldAboveGoneException"/>), so whoever walks tells it from any other failure. Whoever asks disposes it.
        /// </summary>
        /// <param name="child">The directory the walk went below to, held.</param>
        /// <exception cref="HeldAboveGoneException">It is gone.</exception>
        /// <exception cref="IOException">It is no longer the directory the child was entered from, or could not be held.</exception>
        /// <exception cref="InvalidOperationException">It was kept, nothing tells it, and it was handed back already.</exception>
        public HeldDirectory Back(HeldDirectory child)
        {
            ArgumentNullException.ThrowIfNull(child);

            if (_kept is { } kept)
            {
                _kept = null;
                return kept;
            }

            if (_identity is null)
            {
                throw new InvalidOperationException($"'{_path.Text}' was kept, as nothing tells it, and handed back already: it is held again by nothing.");
            }

            try
            {
                return new HeldDirectory(child._native, child._native.OpenAbove(child._handle, _identity, _path), _path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new HeldAboveGoneException(_path.Text, ex);
            }
        }

        /// <summary>Whether <paramref name="held"/> is this directory, by what tells it; never where nothing does.</summary>
        /// <param name="held">A directory held.</param>
        /// <exception cref="IOException">What tells it could not be read.</exception>
        public bool Is(HeldDirectory held)
        {
            ArgumentNullException.ThrowIfNull(held);

            return _identity is not null && held.Identity() is { } told && told.AsSpan().SequenceEqual(_identity);
        }

        /// <summary>Lets go of it where it was kept held and not taken back.</summary>
        public void Dispose()
        {
            _kept?.Dispose();
            _kept = null;
        }
    }

    /// <summary>
    /// Copies the regular file <paramref name="name"/> of this directory into <paramref name="into"/> as <paramref name="newName"/>,
    /// by its bytes and keeping its mode: read from the file opened as itself (<see cref="OpenRead"/>), written whole and at once
    /// as a whole write into a held directory is (<see cref="Write"/>) - a file made beside, renamed over; unlike a copy made
    /// as the caller's own temporary (<see cref="CopyAs"/>), which is made in place. For a mirror where the system refuses a
    /// hard link of the file (<see cref="TreeMirror"/>), under its lock, so its rename waits for nothing.
    /// </summary>
    /// <param name="name">One name in this directory, a regular file.</param>
    /// <param name="into">The directory the copy is made in.</param>
    /// <param name="newName">Its name there.</param>
    /// <param name="written">The time the copy is given as its last write (<see cref="Write"/>); null for the time the system gives it.</param>
    /// <returns>What the copy holds, by its SHA-256, taken from the bytes as they were copied: read once.</returns>
    /// <exception cref="LinkOnTheWayException">A link stands at <paramref name="name"/>.</exception>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="IOException">It is no regular file, or could not be read or copied.</exception>
    internal byte[] CopyInto(string name, HeldDirectory into, string newName, DateTime? written = null)
    {
        ArgumentNullException.ThrowIfNull(into);

        using var opened = OpenRead(name);
        using var digest = FileContentHash.Running();

        // The mode is read through the handle where the system keeps one; Write asks for it on those systems alone.
        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(opened.SafeFileHandle);

        into.Write(newName, stream => Copied(opened, stream, digest), mode: mode is { } kept ? _ => kept : null, written: written, waits: false);

        return digest.Bytes();
    }

    /// <summary>Copies <paramref name="from"/> into <paramref name="to"/> to its end, each piece added to <paramref name="digest"/> as it goes.</summary>
    private static void Copied(Stream from, Stream to, RunningHash digest)
    {
        var buffer = new byte[81920];
        int read;

        while ((read = from.Read(buffer)) > 0)
        {
            digest.Append(buffer.AsSpan(0, read));
            to.Write(buffer.AsSpan(0, read));
        }
    }

    /// <summary>
    /// Removes the file begun, <paramref name="temporary"/>, its stream closed first by the one rule of a close after an
    /// ending (<see cref="TemporaryBeside.Closed"/>), nothing where nothing is there: raises why it cannot be removed, the
    /// removal's own failure alone.
    /// </summary>
    private void TakenBack(Stream stream, string temporary)
    {
        TemporaryBeside.Closed(stream);
        RemoveIfThere(new HeldName(temporary, PathKind.File), directory: false, Child(temporary));
    }

    /// <summary><see cref="KindOf(string)"/> for an entry by the name a listing gave it: its bytes where those are no UTF-8 (<see cref="HeldName.Bytes"/>).</summary>
    /// <param name="entry">The entry, in this directory.</param>
    internal PathKind KindOf(HeldName entry) => entry.Bytes is null ? KindOf(entry.Name) : HeldStanding.KindOf(StandingOf(entry));

    /// <summary><see cref="IdentityOf(string)"/> for an entry by the name a listing gave it: its bytes where those are no UTF-8.</summary>
    /// <param name="entry">The entry, in this directory.</param>
    internal byte[]? IdentityOf(HeldName entry) => entry.Bytes is { } bytes ? _native.EntryIdentityOf(_handle, bytes, Child(entry)) : IdentityOf(entry.Name);

    /// <summary><see cref="RemoveIfEmpty(string)"/> for an entry by the name a listing gave it: its bytes where those are no UTF-8.</summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <exception cref="IOException">It could not be removed for any reason but that it holds something or is no directory.</exception>
    internal bool RemoveIfEmpty(HeldName entry)
    {
        if (entry.Bytes is not { } bytes)
        {
            return RemoveIfEmpty(entry.Name);
        }

        try
        {
            _native.Remove(_handle, bytes, directory: true, Child(entry));
            return true;
        }
        catch (Exception ex) when (ex is HeldNotEmptyException or HeldNotADirectoryException or FileNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Makes the directory <paramref name="entry"/> of this directory where it is not there - by its bytes where those are no
    /// UTF-8, as git can make one in a mirror (<see cref="TreeMirror"/>) - and lets it go.
    /// </summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <exception cref="IOException">It could not be made, or what is there is no directory.</exception>
    internal void MakeBelow(HeldName entry)
    {
        if (entry.Bytes is { } bytes)
        {
            _native.MakeDirectory(_handle, bytes, Child(entry)).Dispose();
            return;
        }

        Below(entry.Name, make: true).Dispose();
    }

    /// <summary><see cref="Link(string, HeldDirectory, string)"/> of an entry by the name a listing gave it: its bytes where those are no UTF-8.</summary>
    /// <param name="entry">The entry, in this directory.</param>
    /// <param name="into">The directory the link is made in.</param>
    /// <param name="newName">Its name there, told.</param>
    /// <exception cref="IOException">It could not be linked.</exception>
    internal void Link(HeldName entry, HeldDirectory into, string newName)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (entry.Bytes is { } bytes)
        {
            _native.Link(_handle, bytes, into._handle, into.Checked(newName), Child(entry));
            return;
        }

        Link(entry.Name, into, newName);
    }

    /// <summary><see cref="CopyLink(string, HeldDirectory, string)"/> of a link by the name a listing gave it: its bytes where those are no UTF-8.</summary>
    /// <param name="entry">The link, in this directory.</param>
    /// <param name="into">The directory the link is made in.</param>
    /// <param name="newName">Its name there, told.</param>
    /// <exception cref="IOException">It could not be read or made.</exception>
    internal void CopyLink(HeldName entry, HeldDirectory into, string newName)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (entry.Bytes is { } bytes)
        {
            _native.CopyLink(_handle, bytes, into._handle, into.Checked(newName), Child(entry));
            return;
        }

        CopyLink(entry.Name, into, newName);
    }

    /// <summary>What the link named by bytes that are no UTF-8 says, byte for byte; null where no link is there. A told name's link is read by <see cref="LinkOf(string)"/>.</summary>
    /// <param name="entry">The entry, in this directory, named by bytes that are no UTF-8.</param>
    /// <exception cref="ArgumentException">Its name is told.</exception>
    internal byte[]? LinkSays(HeldName entry)
        => entry.Bytes is { } bytes ? _native.LinkSays(_handle, bytes, Child(entry)) : throw new ArgumentException($"'{entry.Name}' is a told name, whose link is read as it says where it leads.", nameof(entry));

    /// <summary>
    /// Copies the regular file <paramref name="entry"/> of this directory, by the name a listing gave it - its bytes where
    /// those are no UTF-8 - into <paramref name="into"/> as the new file <paramref name="temporary"/>, by its bytes and keeping
    /// its mode, read from the file opened as itself: made there itself (<see cref="Made"/>), never through a whole write of
    /// its own, whose file beside it a crash would leave under a name of that write's - for a caller whose
    /// <paramref name="temporary"/> is its own, which it renames over its entry or takes back, so what a crash leaves is
    /// found by that name (<see cref="TreeMirror"/>'s step whose hard link the system refused).
    /// </summary>
    /// <param name="entry">The file, in this directory.</param>
    /// <param name="into">The directory the copy is made in.</param>
    /// <param name="temporary">Its name there, told: nothing stands there.</param>
    /// <exception cref="LinkOnTheWayException">A link stands at <paramref name="entry"/>.</exception>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="IOException">It is no regular file, something stands at <paramref name="temporary"/>, or it could not be read or copied.</exception>
    internal void CopyAs(HeldName entry, HeldDirectory into, string temporary)
    {
        ArgumentNullException.ThrowIfNull(into);

        using var opened = entry.Bytes is { } bytes ? new FileStream(_native.OpenFile(_handle, bytes, Child(entry)), FileAccess.Read, 4096) : OpenRead(entry.Name);
        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(opened.SafeFileHandle);

        into.Made(temporary, stream => opened.CopyTo(stream), mode);
    }

    /// <summary>
    /// Makes the new file <paramref name="name"/> of this directory and writes it by <paramref name="write"/>, given
    /// <paramref name="mode"/> where the system keeps one: made there itself, no file made beside it first and renamed over
    /// it as <see cref="Write"/> makes one - the caller's own temporary (<see cref="CopyAs"/>). What ends the writing is what
    /// is raised, the file's close after it no end of its own, and the file left for the caller to take back; a close once
    /// the writing returned is the write's own, its failure the write's (<see cref="TemporaryBeside.Written"/>).
    /// </summary>
    /// <param name="name">One name, at which nothing stands.</param>
    /// <param name="write">Writes the file.</param>
    /// <param name="mode">The mode the file is given; null for the one the system gives a new file.</param>
    /// <exception cref="IOException">Something stands at <paramref name="name"/>, or it could not be made or written.</exception>
    private void Made(string name, Action<Stream> write, UnixFileMode? mode)
    {
        TemporaryBeside.Written(new FileStream(_native.CreateFile(_handle, Checked(name), Child(name), ownersAlone: mode is not null), FileAccess.Write, 4096), stream =>
        {
            write(stream);
            stream.Flush();

            if (mode is { } kept && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(stream.SafeFileHandle, kept);
            }
        });
    }

    /// <summary>
    /// <see cref="Move(string, HeldDirectory, string, bool)"/> of the told entry <paramref name="name"/> over the entry
    /// <paramref name="newEntry"/> of <paramref name="into"/>, replacing it: by its bytes where those are no UTF-8.
    /// </summary>
    /// <param name="name">One told name in this directory.</param>
    /// <param name="into">The directory it goes into.</param>
    /// <param name="newEntry">Its name there.</param>
    /// <exception cref="IOException">It could not be renamed.</exception>
    internal void Move(string name, HeldDirectory into, HeldName newEntry)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (newEntry.Bytes is { } bytes)
        {
            _native.Rename(_handle, Checked(name), into._handle, bytes, Child(name), into.Child(newEntry));
            return;
        }

        Move(name, into, newEntry.Name, replace: true);
    }

    /// <summary>The path of the entry <paramref name="name"/> of this directory.</summary>
    private string Child(string name) => Walked(name).Text;

    /// <summary>
    /// The path of the entry <paramref name="name"/> of this directory as a walk makes it: one name after this directory's,
    /// its text made only where it is asked for (<see cref="WalkedPath.Text"/>) - the one way a child's path is made.
    /// </summary>
    private WalkedPath Walked(string name) => Reached.Then(Checked(name));

    /// <summary>The path of the entry <paramref name="entry"/> of this directory, its name as a path says it (<see cref="HeldName.Said"/>).</summary>
    private string Child(HeldName entry) => System.IO.Path.Join(Path, entry.Said);

    /// <summary>
    /// <paramref name="name"/>, where it is one name (<see cref="IsOneName"/>): one that is no name of an entry on any system
    /// (<see cref="IsAName"/>) is a caller's defect; one this system holds in no name (<see cref="NotOneNameHere"/>) - on
    /// Windows a name holding a <c>:</c>, <c>*</c> or <c>?</c>, as a Linux host's file may - is raised as what this system's
    /// own calls raise for a name no entry can have (<see cref="NoPathException"/>, <see cref="NoEntryNamed"/>), so every
    /// held caller reads it as it reads the system's refusal of such a name, never as a defect - naming the entry's path, as
    /// the system names what it refuses, its text made only then.
    /// </summary>
    /// <exception cref="ArgumentException">It is no name of an entry on any system.</exception>
    /// <exception cref="NoPathException">This system holds it in no name.</exception>
    private string Checked(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (!IsAName(name))
        {
            throw new ArgumentException($"'{name}' is no one name of an entry.", nameof(name));
        }

        return NotOneNameHere(name) ? throw new NoPathException($"'{name}' is no name this system holds an entry by : '{Reached.Then(name).Text}'") : name;
    }

    /// <summary>
    /// Whether <paramref name="name"/> is one name of an entry, as every held directory takes one: not empty, no separator, no
    /// NUL, neither <c>.</c> nor <c>..</c>, and nothing this system reads otherwise in a name (<see cref="NotOneNameHere"/>) -
    /// the one test of it, for a caller that reads names given from elsewhere before any is acted on.
    /// </summary>
    /// <param name="name">The name.</param>
    internal static bool IsOneName(string name)
        => IsAName(name) && !NotOneNameHere(name);

    /// <summary>
    /// Whether this system cannot hold <paramref name="name"/> as one name of an entry: whether it holds a character this
    /// system holds in no name (<see cref="System.IO.Path.GetInvalidFileNameChars"/>) - one it parts the name at, a separator of it,
    /// or one it reads otherwise. On Windows that is a <c>\</c>, read as a separator; a <c>:</c>, read as a drive's root or
    /// a stream of a file (<c>a:b</c>, <c>C:</c>); and <c>*</c>, <c>?</c>, <c>"</c>, <c>&lt;</c>, <c>&gt;</c>, <c>|</c> and
    /// each control character, which it holds in no name - each a character of a name on Linux and macOS
    /// (<see cref="IsAName"/>), whose systems hold every character but <c>/</c> and NUL. The one rule of a name a tree on
    /// another system holds that this one takes for another by what it holds - and of a name this system holds nothing by,
    /// which a reader asking what is there finds nothing at (git's legacy remotes, <see cref="Git.GitMirrors"/>; a Cypress spec
    /// file, <see cref="Testing.Shards.CypressShards"/>).
    /// </summary>
    /// <param name="name">The name.</param>
    internal static bool NotOneNameHere(ReadOnlySpan<char> name) => name.ContainsAny(NotInANameHere);

    /// <summary>
    /// Whether <paramref name="name"/> is a name of an entry as every system reads one: not empty, no <c>/</c>, no NUL, and
    /// neither <c>.</c> nor <c>..</c> - what a name of a way a request carries is wherever it is read, a <c>\</c> in it a
    /// character on Linux and macOS and a separator on Windows (<see cref="IsOneName"/> adds every character this system holds
    /// in no name, <see cref="NotOneNameHere"/>).
    /// </summary>
    /// <param name="name">The name.</param>
    internal static bool IsAName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name is { Length: > 0 } and not "." and not ".."
            && !name.Contains('\0', StringComparison.Ordinal)
            && !name.Contains('/', StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="way"/> is a way of names as a sync's plan and its requests carry one - the one test of it,
    /// a rename's and a removal's alike: its names parted by <c>/</c>, each a name of an entry on every system
    /// (<see cref="IsAName"/>) and, where the way is acted on a name at a time <paramref name="here"/>, one name as this
    /// system reads names too (<see cref="IsOneName"/>).
    /// </summary>
    /// <param name="way">The way, its names joined by <c>/</c>.</param>
    /// <param name="here">
    /// Whether it is acted on here a name at a time, as a rename is; a removal walks a path, so a way a plan made for another
    /// system's copy - a name holding <c>\</c> on Linux - is one its request carries whichever system made it.
    /// </param>
    internal static bool IsWayOfNames(string way, bool here)
    {
        ArgumentNullException.ThrowIfNull(way);

        return way.Split('/').All(here ? IsOneName : IsAName);
    }
}

/// <summary>An entry of a held directory: its name, and what it is itself.</summary>
/// <param name="Name">Its name, as UTF-8 where its bytes are UTF-8.</param>
/// <param name="Kind">What it is: a file, a directory or a link, never followed.</param>
/// <param name="Bytes">
/// Its name as the system gave it, where those bytes are no UTF-8 - on Linux a name may be any bytes - and then
/// <paramref name="Name"/> stands for no name the system takes, each byte that is no UTF-8 replaced; null where the name
/// is UTF-8 and <paramref name="Name"/> is it exactly.
/// </param>
public sealed record HeldName(string Name, PathKind Kind, byte[]? Bytes = null)
{
    /// <summary>How it stood as it was listed, where the listing says that, as Windows' does; null where it does not.</summary>
    public HeldStanding? Standing { get; init; }

    /// <summary>Whether the name is told: UTF-8, so the system takes <see cref="Name"/> for it. What is not, nothing is done through (<see cref="Bytes"/>).</summary>
    public bool Told => Bytes is null;

    /// <summary>
    /// The name as a path says it: <see cref="Name"/> where it is told, and where it is not, its bytes escaped
    /// (<see cref="Escaped(byte[])"/>) - so a listing that hands paths on as text names such an entry exactly, as
    /// <c>caf\xE9.txt</c>, and never by what it reads as, which is no name the system takes.
    /// </summary>
    public string Said => Bytes is { } bytes ? Escaped(bytes) : Name;

    /// <summary>
    /// A name's bytes as the system gave them, to be said (<see cref="Said"/>): each printable ASCII character as it is, a
    /// backslash doubled, and every other byte as <c>\xNN</c> - so a name that is no UTF-8 is named exactly, and read. Every
    /// listing of the tool that says such a name says it in this one form.
    /// </summary>
    /// <param name="name">The name's bytes, as the listing gave them.</param>
    internal static string Escaped(byte[] name)
    {
        var said = new System.Text.StringBuilder(name.Length);

        foreach (var one in name)
        {
            if (one is >= 0x20 and < 0x7F && one != Backslash)
            {
                said.Append((char)one);
            }
            else if (one == Backslash)
            {
                said.Append("\\\\");
            }
            else
            {
                said.Append(@"\x").Append(one.ToString("X2"));
            }
        }

        return said.ToString();
    }

    /// <summary>A backslash, as a byte: the one printable character a said name doubles.</summary>
    private const byte Backslash = 0x5C;

    /// <summary>
    /// The entry a listing names by <paramref name="name"/>, its bytes as the system gave them: read as UTF-8 where they
    /// are, and where they are not, kept as they are (<see cref="Bytes"/>), as a link that says no UTF-8 is kept
    /// (<see cref="LinkTargetKind.NoPlace"/>), for nothing to be done through a told name to it.
    /// </summary>
    /// <param name="name">The name's bytes, as the listing gave them.</param>
    /// <param name="kind">What it is, as the listing says.</param>
    public static HeldName Of(byte[] name, PathKind kind)
        => Utf8Text.TryDecode(name, out var text, out _)
            ? new HeldName(text, kind)
            : new HeldName(System.Text.Encoding.UTF8.GetString(name), kind, name);
}

/// <summary>
/// How an entry of a held directory stands itself, a link as the link: how many bytes it holds - a link on Linux and macOS
/// as many as it says - when it was last written and created, each as the runtime reads it of a path, and what it is.
/// </summary>
/// <param name="Length">How many bytes it holds.</param>
/// <param name="Written">When it was last written, in UTC.</param>
/// <param name="Created">
/// When it was created, in UTC: where the system keeps no such time, the older of when it was last written and last
/// changed, as the runtime says.
/// </param>
/// <param name="Link">Whether it is a link.</param>
/// <param name="Directory">
/// Whether it is a directory, as the system says of the entry itself: on Windows a link made for a directory is one, and on
/// Linux and macOS no link is.
/// </param>
/// <param name="Regular">
/// Whether it is a regular file, told by its inode: what an open never waits on and no device acts as it is opened. What is
/// none of the three is a pipe, a socket or a device, which Linux and macOS keep among a directory's files and Windows
/// does not.
/// </param>
/// <param name="Changed">
/// When its inode last changed, in UTC, as the system keeps it: a directory's moves each time an entry is made, removed or
/// renamed in it, beside its time of last write, which is how a walk tells a directory nothing changed in (<see cref="TreeMirror.Sync"/>).
/// </param>
public sealed record HeldStanding(long Length, DateTime Written, DateTime Created, bool Link, bool Directory, bool Regular, DateTime Changed)
{
    /// <summary>
    /// Its mode and how many hard links it has, where the look that read it says both: macOS's look at an entry of a directory
    /// by its name; null of any other. What moves its change time and nothing it holds (<see cref="Execution.InputWatch"/>).
    /// </summary>
    public (int Mode, int Links)? Marks { get; init; }

    /// <summary>What an entry that stands as <paramref name="standing"/> is itself: nothing where it is not there, and a link as a link.</summary>
    /// <param name="standing">How it stands; null where it is not there.</param>
    internal static PathKind KindOf(HeldStanding? standing)
        => standing is null ? PathKind.None : standing.Link ? PathKind.Link : standing.Directory ? PathKind.Directory : PathKind.File;
}

/// <summary>What a removal freed, added up by it as each file goes, so nothing is walked a second time to be counted.</summary>
public sealed class HeldFreed
{
    /// <summary>The lengths of the files whose last name went: one another name holds still frees nothing.</summary>
    public long Bytes { get; internal set; }
}

/// <summary>One step of a walk of a held tree (<see cref="HeldDirectory.Walk"/>).</summary>
/// <param name="Kind">What the step is.</param>
/// <param name="Directory">The directory the entry is in, held until the next step is asked for.</param>
/// <param name="Relative">That directory's path from the one the walk began at; empty for that one.</param>
/// <param name="Entry">The entry.</param>
/// <param name="Child">The directory being entered, held, at <see cref="HeldWalkKind.Entering"/>.</param>
/// <param name="Why">Why a directory could not be entered or listed, at <see cref="HeldWalkKind.Fell"/> and <see cref="HeldWalkKind.Unread"/>.</param>
internal readonly record struct HeldWalkStep(HeldWalkKind Kind, HeldDirectory Directory, string Relative, HeldName Entry, HeldDirectory? Child = null, Exception? Why = null);

/// <summary>What a step of a walk of a held tree is.</summary>
internal enum HeldWalkKind
{
    /// <summary>An entry the walk does not enter: a file, a link, or a directory it does not enter.</summary>
    Met,

    /// <summary>A directory about to be entered, held, before anything below it is listed.</summary>
    Entering,

    /// <summary>A directory every entry of which was met, the walk back in the one it is in.</summary>
    Left,

    /// <summary>A directory that could not be held: gone since it was listed, a link or a file put in its place, or refused.</summary>
    Fell,

    /// <summary>A directory that was held and could not be listed.</summary>
    Unread,

    /// <summary>
    /// A directory entered and never left, gone while the walk was in it or below it: said of each such, deepest first, the
    /// walk back in the nearest directory that stands - which <see cref="HeldWalkStep.Directory"/> is, not the one the entry was in.
    /// </summary>
    Gone,
}

/// <summary>
/// A link on the way to a place the tool reads, writes or removes in, which it never follows: raised naming the link and
/// the path asked about - or a link put at a directory's name since it was held, which a rename by that name then took in
/// its place (<see cref="IHeldNative.RenameHeld"/>), naming the link where it now stands and where the directory was held.
/// </summary>
public sealed class LinkOnTheWayException : IOException
{
    /// <summary>A link met on the way to <paramref name="asked"/>.</summary>
    /// <param name="link">The link.</param>
    /// <param name="asked">The path asked about.</param>
    public LinkOnTheWayException(string link, string asked)
        : base($"'{asked}' is reached through the link '{link}', which the tool never follows in a place an isolated process writes")
        => Link = link;

    /// <summary>A link put at <paramref name="held"/> since the directory there was held, renamed <paramref name="link"/> in its place.</summary>
    /// <param name="link">Where the link now stands.</param>
    /// <param name="held">Where the directory was held.</param>
    internal LinkOnTheWayException(WalkedPath link, WalkedPath held)
        : base($"'{link.Text}' is a link put at '{held.Text}' since the directory there was held, and was renamed in its place: the tool never follows a link in a place an isolated process writes")
        => Link = link.Text;

    /// <summary>The link.</summary>
    public string Link { get; }
}

/// <summary>
/// What a file was as a write over it was decided, handed from whoever read it down to the write (<see cref="HeldDirectory.Write"/>),
/// so a change made at any moment after that read - before the write's first try as much as while it waits - is never written
/// over once the write had to wait.
/// </summary>
public sealed record HeldBaseline
{
    private HeldBaseline(string? digest, bool found) => (Digest, Found) = (digest, found);

    /// <summary>The file's content as it was read, by its SHA-256 (<see cref="FileContentHash"/>); null where no file was there, or <see cref="Found"/>.</summary>
    public string? Digest { get; }

    /// <summary>Whether it is the file as the write finds it as it begins.</summary>
    public bool Found { get; }

    /// <summary>The file as the write finds it as it begins, for one decided to go over whatever is there: only what changes after that is kept.</summary>
    public static HeldBaseline AsFound { get; } = new(digest: null, found: true);

    /// <summary>The file read as <paramref name="digest"/>; none there where it is null.</summary>
    /// <param name="digest">The SHA-256 of what was read, as <see cref="FileContentHash"/> spells it.</param>
    public static HeldBaseline Of(string? digest) => new(digest, found: false);
}

/// <summary>
/// A whole write into a held directory waited for another program to let go of the file there, which is no longer what the
/// write was decided on (<see cref="HeldBaseline"/>): nothing was written over it.
/// </summary>
/// <param name="path">The file.</param>
public sealed class HeldChangedException(string path) : IOException($"'{path}' changed after this write was decided, while another program held it, and it is left as it stands");

/// <summary>A directory a removal of a file met, or a write of a file met at its name (<see cref="HeldDirectory.Write"/>).</summary>
/// <param name="path">The directory.</param>
/// <param name="inner">What the system said, where it said it in its own words.</param>
public sealed class HeldIsADirectoryException(string path, Exception? inner = null) : IOException($"'{path}' is a directory", inner);

/// <summary>
/// Something that is neither a directory nor a link - a file - met on the way to a path where a directory is to be: a part of
/// the path not found, as the runtime says of a file where a directory should be, told apart from nothing there.
/// </summary>
/// <param name="path">What is there.</param>
/// <param name="asked">The path asked about.</param>
public sealed class NoDirectoryOnTheWayException(string path, string asked)
    : DirectoryNotFoundException($"Could not find a part of the path '{asked}': '{path}' is no directory.");

/// <summary>
/// A directory a walk was to come back to, found gone: removed, with all it held, while the walk was below it - another
/// removal of the same tree, as two agents removing one journal at once. A file not found, as the system said it.
/// </summary>
/// <remarks>
/// A held run's journal meets it on Linux and macOS alone: the one directory a journal holds is that of the records of its
/// keeper's children (<see cref="Orchestration.ChildSessions"/>), and a child's record is made only there - on Windows no
/// child is recorded, so a journal holds no directory, and its removal never comes back to one. A removal of what a sync's
/// deletions emptied meets it on every system (<see cref="EmptyDirectories"/>): on Windows, where a directory removed is
/// held again by its id (<see cref="IHeldNative.OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>), every answer Windows
/// gives for an id that names nothing any more is raised as a file not found (<c>WindowsHeld.IdNamesNothing</c>).
/// </remarks>
/// <param name="path">The directory.</param>
/// <param name="inner">What the system said.</param>
public sealed class HeldAboveGoneException(string path, Exception inner)
    : FileNotFoundException($"'{path}', which a walk below it was to come back to, is gone", path, inner);

/// <summary>A file a removal of a directory met.</summary>
/// <param name="path">The file.</param>
public sealed class HeldNotADirectoryException(string path) : IOException($"'{path}' is no directory");

/// <summary>A directory a removal found holding something.</summary>
/// <param name="path">The directory.</param>
public sealed class HeldNotEmptyException(string path) : IOException($"'{path}' is not empty")
{
    /// <summary>The directory.</summary>
    public string Directory { get; } = path;
}

/// <summary>
/// What a rename by a held directory's name took in its place, other than a link (<see cref="LinkOnTheWayException"/>): a
/// directory or a file put at its name since it was held - work in the place renamed since it was held, never the directory
/// held (<see cref="IHeldNative.RenameHeld"/>). Nothing at the new name once renamed is no such thing: what the rename took
/// is not told, and it is a plain failure of the machine's (<see cref="HeldDirectory.NotRenamedAsHeld"/>).
/// </summary>
/// <param name="path">The new name, where what was renamed stands.</param>
/// <param name="held">Where the directory was held.</param>
public sealed class NotTheHeldDirectoryException(string path, string held)
    : IOException($"'{path}' is not the directory '{held}' held before it was renamed: what stood at '{held}' was put there since, and was renamed in its place");

/// <summary>A directory opened on the way, or why not: nothing there, or what is there instead.</summary>
/// <param name="Handle">The directory's handle; null where it was not opened.</param>
/// <param name="Kind">What is there where it was not opened: nothing, a link or a file.</param>
internal sealed record HeldOpen(SafeFileHandle? Handle, PathKind Kind)
{
    /// <summary>Nothing is there.</summary>
    public static HeldOpen Missing { get; } = new(null, PathKind.None);

    /// <summary>The directory, held.</summary>
    public static HeldOpen Of(SafeFileHandle handle) => new(handle, PathKind.Directory);

    /// <summary>What is there, which is no directory.</summary>
    public static HeldOpen Not(PathKind kind) => new(null, kind);
}

/// <summary>One system's way of acting relative to a held directory: the calls <see cref="HeldDirectory"/> is made of.</summary>
internal interface IHeldNative
{
    /// <summary>
    /// Whether <paramref name="refusal"/>, what .NET raised for an act on a file of this system, says no entry can have the
    /// name asked of it in a way this system tells by its error alone - Windows' invalid name or path
    /// (<see cref="WindowsHolds.RefusesName"/>); never on the other systems, which refuse a name only by its length, raised
    /// as a type of its own, or by a byte .NET refuses before the system is asked.
    /// </summary>
    /// <param name="refusal">What the act raised.</param>
    bool RefusesName(IOException refusal);

    /// <summary>
    /// Whether <paramref name="met"/>, what .NET raised for an act on a path of this system, is the system's own word that the
    /// links on the path lead round - ELOOP on Linux and macOS, ERROR_CANT_RESOLVE_FILENAME on Windows - for which .NET raises
    /// no type of its own: read by its error alone, as <see cref="RefusesName"/> reads a name refused.
    /// </summary>
    /// <param name="met">What the act raised.</param>
    bool LeadsRound(IOException met);

    /// <summary>
    /// Opens the anchor as it is, its links followed: to be listed, and on Windows, where this process may not list it, by the
    /// weakest open that still holds it, as a step of a walk is held - so a walk's root it may pass but not list is held, and
    /// so is the root of a volume a folder mount point leads a name the system gives into (<see cref="HeldDirectory.Named"/>).
    /// </summary>
    SafeFileHandle OpenAnchor(string path);

    /// <summary>
    /// Opens the directory <paramref name="name"/> of <paramref name="parent"/> as itself; or says what is there instead.
    /// </summary>
    HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// <see cref="OpenDirectory(SafeFileHandle, string, string)"/>, the directory's path as a walk made it a name at a time:
    /// its text made only where a fault names it, so a walk down a deep tree never makes each level's whole path. Where what
    /// acts on the directories takes the path as text alone - a test's stand-in - its text is made for it.
    /// </summary>
    HeldOpen OpenDirectory(SafeFileHandle parent, string name, WalkedPath path) => OpenDirectory(parent, name, path.Text);

    /// <summary>
    /// The directory at the names <paramref name="below"/>, parted as this system parts them, below <paramref name="root"/>, held by one open that follows no link on the way;
    /// null where a link is on it, or no directory is there, or this process may not list it - and on a system that offers no such open: it is walked a name at a time then.
    /// </summary>
    SafeFileHandle? OpenStraight(SafeFileHandle root, string below, string path) => null;

    /// <summary>
    /// <see cref="OpenDirectory(SafeFileHandle, string, string)"/> for an entry the listing named by bytes that are no UTF-8
    /// (<see cref="HeldName.Bytes"/>): by them, never by the name it reads as, which the system takes for no name. Linux and
    /// macOS alone keep such a name; where none is kept, this is never asked.
    /// </summary>
    HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path);

    /// <summary>Makes the directory <paramref name="name"/> of <paramref name="parent"/> and holds it; one made in the meantime held as any is.</summary>
    SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// <see cref="MakeDirectory(SafeFileHandle, string, string)"/>, the path as a walk made it: its text made only where a
    /// fault names it (<see cref="OpenDirectory(SafeFileHandle, string, WalkedPath)"/>).
    /// </summary>
    SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, WalkedPath path) => MakeDirectory(parent, name, path.Text);

    /// <summary>What the entry <paramref name="name"/> of <paramref name="parent"/> is itself.</summary>
    PathKind KindOf(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// Every entry of the directory <paramref name="directory"/> holds, listed through that handle itself - never by a name
    /// looked up in it, which needs the right to search it where a listing needs the right to read it alone - so what this
    /// process may list and not search is listed as the whole file system lists it, and what it may not list is refused as
    /// the system refuses it, naming <paramref name="path"/>.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    /// <exception cref="IOException">It could not be listed.</exception>
    IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path);

    /// <summary>
    /// Opens the regular file <paramref name="name"/> of <paramref name="parent"/> to read, as itself: where it stands as a
    /// pipe, a socket or a device, refused before anything opens it (<see cref="HeldDirectory.OpenRead"/>).
    /// </summary>
    SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// Makes the file <paramref name="name"/> of <paramref name="parent"/>, new, to write: with the mode the system gives a new
    /// file, or, where <paramref name="ownersAlone"/>, one its owner alone may read and write from the moment it is there.
    /// Windows keeps no such mode, a file's access there being its directory's to give.
    /// </summary>
    SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone);

    /// <summary>
    /// Gives <paramref name="written"/>, the file <paramref name="temporary"/> of <paramref name="parent"/>, the mode of the regular file <paramref name="name"/> there, where one is; on Windows, the access list that file has of its own, where it has one beside
    /// what its directory gives.
    /// </summary>
    void KeepMode(SafeFileHandle parent, string name, string temporary, SafeFileHandle written);

    /// <summary>Renames the file written, <paramref name="temporary"/>, over <paramref name="name"/> in <paramref name="parent"/>.</summary>
    void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path);

    /// <summary>
    /// Makes what <paramref name="handle"/> holds durable - a file's bytes, or a directory's entries, a name renamed into it
    /// among them - before this returns, so a machine that stops after it keeps it.
    /// </summary>
    /// <param name="handle">A file or a directory, held.</param>
    /// <param name="path">What it is, for a refusal.</param>
    /// <exception cref="IOException">The system could not make it durable.</exception>
    void Synced(SafeFileHandle handle, string path);

    /// <summary>
    /// Makes the entries of the directory at <paramref name="directory"/> durable, what was renamed into it, made in it or removed from it, and below it, before this returns: for a change that must be on one volume before
    /// the next is made on another, whose order no volume's own log keeps.
    /// </summary>
    /// <param name="directory">The directory, whole.</param>
    /// <exception cref="IOException">The system could not make them durable, or the directory is not there.</exception>
    void EntriesSynced(string directory);

    /// <summary>
    /// Opens the regular file <paramref name="name"/> of <paramref name="parent"/> as itself to read and write, made where
    /// nothing is there - a link never followed, and a pipe, a socket or a device refused before anything opens it - for a
    /// lock to be held on (<see cref="Lock"/>).
    /// </summary>
    /// <exception cref="IOException">It could not be opened or made, or what stands there is no regular file.</exception>
    SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// Takes the lock of the file <paramref name="file"/> holds, <paramref name="shared"/> or exclusive, until it is let go
    /// (<see cref="Unlock"/>) or the handle and every copy of it are closed: each handle opened of the file is a holder of
    /// its own, in this process as in another, so two opens exclude each other as two processes do; and a process that ends
    /// lets go of what it held by the system's own hand.
    /// Where <paramref name="wait"/>, it waits for the holders it cannot be held beside; else it answers false at once where one
    /// holds the file so.
    /// </summary>
    /// <exception cref="IOException">The system could not take the lock.</exception>
    bool Lock(SafeFileHandle file, bool shared, bool wait, string path);

    /// <summary>
    /// Lets go of the lock <see cref="Lock"/> took through <paramref name="file"/>, for every copy of the handle at once: a
    /// program this process starts holds a copy of each handle it has open from its start until it runs its own code (on Linux
    /// and macOS, from its fork to its exec), and closing the handle alone lets go only once the last copy is closed.
    /// </summary>
    /// <exception cref="IOException">The system could not let it go.</exception>
    void Unlock(SafeFileHandle file, string path);

    /// <summary>
    /// <see cref="OpenDirectory(SafeFileHandle, string, WalkedPath)"/> for a directory then renamed as itself
    /// (<see cref="RenameHeld"/>): on Windows held with the right to delete it as well, which a rename by its handle asks.
    /// </summary>
    HeldOpen OpenToRename(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// Renames the directory <paramref name="held"/> holds, which stands as <paramref name="name"/> in
    /// <paramref name="parent"/>, to <paramref name="newName"/> there, replacing only where asked. On Windows the directory
    /// held itself, by its handle, opened to be renamed (<see cref="OpenToRename"/>), never what was put at its name since it
    /// was held; on Linux and macOS, which rename by a name alone, by its name, so what was put there since is renamed in its
    /// place - the entry at the new name is then checked to be the directory held
    /// (<see cref="EntryIdentityOf(SafeFileHandle, string, WalkedPath)"/>, <see cref="IdentityOf"/>) and the rename refused
    /// otherwise, naming both.
    /// </summary>
    /// <exception cref="LinkOnTheWayException">What the rename took was a link put at the name since the directory was held.</exception>
    /// <exception cref="NotTheHeldDirectoryException">What the rename took was something else put there since.</exception>
    /// <exception cref="IOException">It could not be renamed, or nothing stands at the new name once renamed, moved or removed since.</exception>
    void RenameHeld(SafeFileHandle parent, string name, SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to);

    /// <summary>Renames an entry as itself from one held directory into another, replacing only where asked.</summary>
    void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to);

    /// <summary>
    /// <see cref="Rename(SafeFileHandle, string, SafeFileHandle, string, bool, string, string)"/>, the two paths as a walk
    /// made them: their text made only where a fault names them (<see cref="OpenDirectory(SafeFileHandle, string, WalkedPath)"/>).
    /// </summary>
    void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, WalkedPath from, WalkedPath to)
        => Rename(fromParent, fromName, toParent, toName, replace, from.Text, to.Text);

    /// <summary>Removes the entry <paramref name="name"/> of <paramref name="parent"/> as itself: an empty directory where <paramref name="directory"/>, else anything else.</summary>
    void Remove(SafeFileHandle parent, string name, bool directory, string path);

    /// <summary>
    /// <see cref="Remove(SafeFileHandle, string, bool, string)"/>, the path as a walk made it: its text made only where a fault
    /// names it (<see cref="OpenDirectory(SafeFileHandle, string, WalkedPath)"/>).
    /// </summary>
    void Remove(SafeFileHandle parent, string name, bool directory, WalkedPath path) => Remove(parent, name, directory, path.Text);

    /// <summary>
    /// <see cref="Remove(SafeFileHandle, string, bool, string)"/> for an entry the listing named by bytes that are no UTF-8: by
    /// them, never by the name it reads as (<see cref="OpenDirectory(SafeFileHandle, byte[], string)"/>).
    /// </summary>
    void Remove(SafeFileHandle parent, byte[] name, bool directory, string path);

    /// <summary>
    /// Removes the file or the link <paramref name="name"/> of <paramref name="parent"/> as <see cref="Remove(SafeFileHandle, string, bool, WalkedPath)"/> does, and
    /// says how many bytes that frees, told by the entry as it goes: a file's length where this was its last name, and nothing where
    /// another name holds it still, where it is no regular file, or where the system does not say.
    /// </summary>
    long RemoveCounted(SafeFileHandle parent, string name, WalkedPath path)
    {
        Remove(parent, name, directory: false, path);
        return 0;
    }

    /// <summary>Whether a volume is mounted on <paramref name="child"/>, a directory held in <paramref name="parent"/> (<see cref="HeldDirectory.IsMountedOn"/>).</summary>
    bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path);

    /// <summary>
    /// Whether a volume is mounted on the directory <paramref name="name"/> of <paramref name="parent"/>, told without opening it
    /// to read, so of one this process may not open too (<see cref="HeldDirectory.IsMountedUnopened"/>); false where no
    /// directory is there.
    /// </summary>
    /// <param name="parent">A directory held.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it: its text made only where one does.</param>
    bool IsMountedAt(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// What tells the directory <paramref name="directory"/> holds - or the file, as a mirror's lock asks of its own
    /// (<see cref="MirrorLock"/>) - from every other this machine holds or held, read by its handle, so it can be held again
    /// as itself once its handle is let go (<see cref="OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>), and told from what an entry's name holds
    /// (<see cref="EntryIdentityOf(SafeFileHandle, string, WalkedPath)"/>) - on Linux its device,
    /// its inode and the handle its file system names it by, which tells one given an inode another had; null where this
    /// system cannot tell it, and its handle is then kept.
    /// </summary>
    byte[]? IdentityOf(SafeFileHandle directory, WalkedPath path);

    /// <summary>
    /// Holds again the directory <paramref name="child"/> was opened in, which <paramref name="identity"/> tells: refused
    /// where the directory reached is another - moved, or put in its place, while it was let go.
    /// </summary>
    /// <exception cref="IOException">The directory reached is not the one <paramref name="identity"/> tells, or none could be.</exception>
    SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path);

    /// <summary>
    /// <see cref="OpenAbove(SafeFileHandle, byte[], string)"/>, the path of the directory held again as a walk made it: its
    /// text made only where a fault names it (<see cref="OpenDirectory(SafeFileHandle, string, WalkedPath)"/>).
    /// </summary>
    SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, WalkedPath path) => OpenAbove(child, identity, path.Text);

    /// <summary>
    /// Whether the directory <paramref name="directory"/> was opened in can be held again from it (<see cref="OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>):
    /// false where that asks a name in it and this process may not search it - a directory it may list and not search,
    /// mode <c>r--</c> - so a walk keeps the one above held while it is below, rather than letting it go. Never raised:
    /// where the system will not say, false, which costs a handle held and never a failure.
    /// </summary>
    bool ClimbsOutOf(SafeFileHandle directory);

    /// <summary>
    /// Opens the directory <paramref name="name"/> of <paramref name="parent"/> as itself to pass through it - to reach what
    /// is below, to name it, and to list it where this process may - or says what is there instead, never opening a device
    /// or a pipe to say it. On Linux and macOS <c>..</c> names the directory <paramref name="parent"/> stands in. Its path,
    /// <paramref name="path"/>, as a walk made it, is made only where something is said of it (<see cref="WalkedPath.Text"/>).
    /// </summary>
    HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// What the link <paramref name="name"/> of <paramref name="parent"/> says it leads to, read as itself; null where no
    /// link is there. Its path, <paramref name="path"/>, is made only where something is said of it; what the link says
    /// from where it is is told from the root that path is below, as Windows reads one (<see cref="WindowsLinks.Parse(ReadOnlySpan{byte}, WalkedPath)"/>).
    /// </summary>
    LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// How the entry <paramref name="name"/> of <paramref name="parent"/> stands itself, a link never followed and nothing
    /// opened that could wait or answer for another; null where nothing is there.
    /// </summary>
    HeldStanding? StandingAt(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// <see cref="StandingAt(SafeFileHandle, string, string)"/> for an entry the listing named by bytes that are no UTF-8: by
    /// them, never by the name it reads as (<see cref="OpenDirectory(SafeFileHandle, byte[], string)"/>).
    /// </summary>
    HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path);

    /// <summary>How what <paramref name="handle"/> holds stands, read by the handle.</summary>
    HeldStanding StandingOf(SafeFileHandle handle, string path);

    /// <summary>The whole path the system names the entry <paramref name="name"/> of <paramref name="parent"/> by, opened as itself and nothing of it read.</summary>
    string NameAt(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// The name <paramref name="parent"/> keeps for its entry <paramref name="name"/> - the one a listing of it gives, which
    /// another letter case of it, another form of its accents or a short name stands for - asked of that entry alone, so a
    /// walk that tells each place by these names asks the system for one name a step. One step costs the path's length
    /// rather than the name's: on Windows, where this process may not list <paramref name="parent"/>, the name is the last
    /// of the whole path the system names the entry by, as no other answer of the system says a short name's long one
    /// without the listing. Its path, <paramref name="path"/>, as a walk made it, is made only where a fault names it.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">It could not be asked, or nothing is there now.</exception>
    string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// Whether what <paramref name="directory"/> holds lies on a WSL distribution's mount of its Windows machine's files, by
    /// the kind its file system gives itself - 9p, <c>virtiofs</c>, or WSL 1's <c>drvfs</c> - which finds an entry by a short
    /// name Windows keeps for it and lists it by its long one alone: never on Windows or macOS.
    /// </summary>
    /// <param name="directory">The directory held.</param>
    /// <param name="path">An entry of it, as a walk made it, its text made only where a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">It could not be asked.</exception>
    bool IsOnAWindowsMount(SafeFileHandle directory, WalkedPath path);

    /// <summary>
    /// The whole path the system names what <paramref name="handle"/> holds by (<see cref="OpenedFiles.FinalPath"/>); its path,
    /// <paramref name="path"/>, as a walk made it, made only where something is said of it.
    /// </summary>
    string FinalPathOf(SafeFileHandle handle, WalkedPath path);

    /// <summary>The entry <paramref name="name"/> of <paramref name="parent"/> where another program holds it so that it could not be deleted; null otherwise.</summary>
    HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path);

    /// <summary>Whether a program can hold an entry so that it cannot be deleted, as on Windows alone.</summary>
    bool TellsHolds { get; }

    /// <summary>
    /// <see cref="MakeDirectory(SafeFileHandle, string, string)"/> for a name of bytes that are no UTF-8 - one git made in a
    /// mirror, carried to the tree (<see cref="TreeMirror"/>): by them, never by the name it reads as
    /// (<see cref="OpenDirectory(SafeFileHandle, byte[], string)"/>).
    /// </summary>
    SafeFileHandle MakeDirectory(SafeFileHandle parent, byte[] name, string path);

    /// <summary>What tells the entry named by bytes that are no UTF-8 from every other file, by them; null where nothing is there.</summary>
    byte[]? EntryIdentityOf(SafeFileHandle parent, byte[] name, string path);

    /// <summary>Hard-links the entry named by bytes that are no UTF-8, as itself, as the told name <paramref name="newName"/> in <paramref name="into"/>.</summary>
    /// <exception cref="IOException">It could not be linked.</exception>
    void Link(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path);

    /// <summary>Makes in <paramref name="into"/> the link <paramref name="newName"/> saying what the link named by bytes that are no UTF-8 says, byte for byte.</summary>
    /// <exception cref="IOException">It could not be read or made.</exception>
    void CopyLink(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path);

    /// <summary>What the link named by bytes that are no UTF-8 says, byte for byte; null where no link is there.</summary>
    byte[]? LinkSays(SafeFileHandle parent, byte[] name, string path);

    /// <summary><see cref="OpenFile(SafeFileHandle, string, string)"/> for a regular file named by bytes that are no UTF-8.</summary>
    SafeFileHandle OpenFile(SafeFileHandle parent, byte[] name, string path);

    /// <summary>
    /// Renames the entry <paramref name="fromName"/> of <paramref name="fromParent"/> as itself to the name of bytes that are
    /// no UTF-8 <paramref name="toName"/> in <paramref name="toParent"/>, replacing what is there.
    /// </summary>
    void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, byte[] toName, string from, string to);

    /// <summary>Whether the system lets a container's programs write an entry by that entry's own access list, as Windows alone does: an isolation elsewhere goes by paths and mounts.</summary>
    bool ListsLetContainersIn { get; }

    /// <summary>Takes from the entry <paramref name="name"/> of <paramref name="parent"/>, itself, what its access list lets a container's programs write (<see cref="ListsLetContainersIn"/>); nothing where nothing is there.</summary>
    /// <exception cref="IOException">Its list could not be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not.</exception>
    void CloseToContainers(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// Whether the open of a file can wait, as the system keeps files that are no regular files, no directories and no
    /// links among a directory's entries: a pipe with no writer waits for one, and a device acts as it is opened. So on
    /// Linux and macOS; Windows keeps none, so nothing waits there and no mirror is made (<see cref="TreeMirror"/>).
    /// </summary>
    bool WaitsOnOpens { get; }

    /// <summary>
    /// Whether a link keeps a kind of its own apart from where it leads, a file's or a directory's, told by how it stands
    /// itself: so on Windows, where a link is made as one or the other and a junction is a directory; on Linux and macOS a
    /// link is of no kind but a link's (<see cref="IFileSystem.KindOf(string, bool)"/>).
    /// </summary>
    bool LinksKeepAKind { get; }

    /// <summary>
    /// Whether <see cref="Entries"/> says how each entry stands (<see cref="HeldName.Standing"/>), so a look at many of one
    /// directory costs one listing and no open of each: so on Windows, whose listing keeps it; on Linux and macOS a listing
    /// says names and kinds alone.
    /// </summary>
    bool ListsStandings { get; }

    /// <summary>
    /// Hard-links the entry <paramref name="name"/> of <paramref name="parent"/> as <paramref name="newName"/> in
    /// <paramref name="into"/>: the entry itself, a link not followed.
    /// </summary>
    /// <exception cref="IOException">It could not be linked: a directory, or nothing is there.</exception>
    void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path);

    /// <summary>Makes in <paramref name="parent"/> the link <paramref name="name"/> that says it leads to <paramref name="target"/>, as it is spelt.</summary>
    /// <exception cref="IOException">It could not be made, or something is there already.</exception>
    void MakeLink(SafeFileHandle parent, string target, string name, string path);

    /// <summary>
    /// Makes in <paramref name="into"/> the link <paramref name="newName"/> saying what the link <paramref name="name"/> of
    /// <paramref name="parent"/> says, byte for byte as the system keeps it.
    /// </summary>
    /// <exception cref="FileNotFoundException">No link is there.</exception>
    /// <exception cref="IOException">It could not be read or made.</exception>
    void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path);

    /// <summary>
    /// What tells the entry <paramref name="name"/> of <paramref name="parent"/> from every other file this machine holds or
    /// held, read without opening it to read anything - its device and inode, and on Linux the handle its file system names
    /// it by, so a file made anew under an inode the system gave again is told from the one that had it - asking no more
    /// of it than the weakest open a walk holds it by, so an entry a walk took is told again wherever it could be taken
    /// (<see cref="HeldDirectory.IdentityOf(string)"/>); null where nothing is there, or this system cannot say.
    /// </summary>
    byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path);

    /// <summary>
    /// What of <paramref name="identity"/> (<see cref="IdentityOf"/>, <see cref="EntryIdentityOf(SafeFileHandle, string, WalkedPath)"/>)
    /// tells a file from every other there is at once. On Linux and macOS its device and inode alone, which no other file is
    /// given while it is held open, and never the handle after them: that tells a file from one gone before it, and a file
    /// system that keeps its files by their paths - a FUSE mount that keeps hard links - gives one file another at each of
    /// its names. Two files are so never told as one; one file may be told as two, by a mount that gives each of its names an
    /// inode of its own - sshfs keeping hard links, CIFS without the server's numbers.
    /// </summary>
    /// <param name="identity">What this system's way told of a file or an entry.</param>
    ReadOnlySpan<byte> ToldAtOnce(byte[] identity);
}
