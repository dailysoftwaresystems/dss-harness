using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Execution;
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
/// <c>/proc</c> on Linux, and on macOS by a descriptor of its own opened from the one held - never by a path, which on
/// macOS a deep directory's outgrows. A tree is walked - listed or removed - holding one directory below the one asked at a
/// time, however deep it is, each held again as itself on the way back up (<see cref="Walk"/>). Where isolated work's view
/// asks about a path, it is walked a name at a time through directories held so (<see cref="HeldLinkWalk"/>), and what is
/// asked is asked of what the walk holds: how an entry stands, where a link leads and the name the system gives one are
/// read through the directory it is in, nothing opened that can wait or answer for another.
/// </remarks>
public sealed class HeldDirectory : IDisposable
{
    /// <summary>This system's way of acting relative to a held directory: what every directory is held by but a test's.</summary>
    internal static readonly IHeldNative SystemNative = OperatingSystem.IsWindows() ? new WindowsHeld() : new UnixHeld();

    // How this directory, and every one held below it, is acted on: the system's, or what a test stands in for it.
    private readonly IHeldNative _native;
    private readonly SafeFileHandle _handle;

    private HeldDirectory(IHeldNative native, SafeFileHandle handle, string path)
    {
        _native = native;
        _handle = handle;
        Path = path;
    }

    /// <summary>The directory's path, as it was reached: the anchor, then each name below it.</summary>
    public string Path { get; }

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
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(anchor);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var whole = System.IO.Path.TrimEndingDirectorySeparator(SpeltPath.ByName(path));
        var given = System.IO.Path.TrimEndingDirectorySeparator(SpeltPath.ByName(anchor));

        foreach (var from in new[] { given, System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(anchor)) }.Distinct(StringComparer.Ordinal))
        {
            var relative = SpeltPath.Relative(from, whole, NamesCompared);

            if (relative == ".")
            {
                return [];
            }

            if (relative != ".." && !relative.StartsWith(".." + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal) && !System.IO.Path.IsPathRooted(relative))
            {
                return relative.Split([System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            }
        }

        throw new ArgumentException($"'{path}' is not below '{anchor}'.", nameof(path));
    }

    /// <summary>
    /// How names are compared wherever the tool asks whether two paths are one place, or one inside another - a path told
    /// below an anchor, the pins, the mirrors and their locks, the agents' repositories inside the main checkout, the places a
    /// launch's isolation names: in any letter case where the system takes one for another, as Windows and macOS do, and on
    /// any system whose rule the tool does not know, where taking two spellings for one place errs safe; letter by letter on
    /// Linux alone. The one rule of it: the agents' repositories, the main checkout a mark names and the trees an engine's
    /// session keeps ask it, and so does the machine's comparison of paths (<see cref="Platform.IHostPlatform.PathComparison"/>),
    /// which answers it - never another rule beside it.
    /// </summary>
    internal static readonly StringComparison NamesCompared = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// The same rule as a comparer (<see cref="NamesCompared"/>): what a set or a dictionary of places is keyed by, so one
    /// place spelt in two cases is one key where the system takes one for the other.
    /// </summary>
    internal static readonly StringComparer NamesComparer = StringComparer.FromComparison(NamesCompared);

    /// <summary>
    /// <paramref name="name"/> spelt one way for every spelling the system takes for it (<see cref="NamesCompared"/>): in
    /// capitals where it takes any letter case for another, as that comparison compares, else as it is - what a name made of
    /// a place, a lock's or a mirror's, is made from, so every spelling of the place makes the one name.
    /// </summary>
    /// <param name="name">A name or a path.</param>
    internal static string Folded(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return NamesCompared == StringComparison.OrdinalIgnoreCase ? name.ToUpperInvariant() : name;
    }

    /// <summary>
    /// A name made of the place <paramref name="place"/>, whole: the SHA-256 of its spelling folded as the system compares
    /// names (<see cref="Folded"/>), in hexadecimal - one name for every spelling of the place, and never one of another.
    /// </summary>
    /// <param name="place">The place, whole.</param>
    internal static string KeyOf(string place) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Folded(place))));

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
        var path = Child(name);
        var opened = _native.OpenDirectory(_handle, name, path);

        if (opened.Handle is { } handle)
        {
            return new HeldDirectory(_native, handle, path);
        }

        if (opened.Kind == PathKind.None && make)
        {
            return new HeldDirectory(_native, _native.MakeDirectory(_handle, name, path), path);
        }

        throw NotADirectory(opened.Kind, path, asked ?? path);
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
    /// <exception cref="IOException">It could not be listed.</exception>
    public IReadOnlyList<HeldName> Entries() => _native.Entries(_handle, Path);

    /// <summary>
    /// The entry <paramref name="name"/> of this directory, passed into where it is a directory: opened as itself - a link
    /// never followed - to reach what is below it, to name it and, where this process may, to list it; or what is there
    /// instead, nothing where nothing is.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <returns>The directory held, where one is there and was opened; and what is there.</returns>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    internal (HeldDirectory? Directory, PathKind Kind) Pass(string name)
    {
        var path = Child(name);
        var opened = _native.OpenToPass(_handle, name, path);

        return (opened.Handle is { } handle ? new HeldDirectory(_native, handle, path) : null, opened.Kind);
    }

    /// <summary>
    /// The directory this one stands in now, held: reached by its <c>..</c>, as Linux and macOS follow one in what a link
    /// says - never on Windows, which takes a <c>..</c> off with the name before it. The root's is the root.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    internal HeldDirectory Up()
    {
        var path = System.IO.Path.GetDirectoryName(Path) ?? Path;
        var opened = _native.OpenToPass(_handle, "..", path);

        return opened.Handle is { } handle ? new HeldDirectory(_native, handle, path) : throw new IOException($"'{Path}' stands in no directory that could be held");
    }

    /// <summary>What the link <paramref name="name"/> of this directory says it leads to, read as itself; null where no link is there.</summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, so where it leads cannot be told.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    internal LinkTarget? LinkOf(string name) => LinkOf(name, Child(name));

    /// <summary>
    /// <see cref="LinkOf(string)"/>, the link spelt <paramref name="path"/>: what it says from where it is is told from the
    /// directory that path is in (<see cref="WindowsLinks.Parse(ReadOnlySpan{byte}, string)"/>). So a walk that spells a
    /// directory otherwise than it holds it - below a volume it reached by its number, held by that number and spelt by the
    /// name the system gives the volume - has what a link there says told where it makes that whole.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="path">The link, whole, as the caller spells it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, so where it leads cannot be told.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    internal LinkTarget? LinkOf(string name, string path) => _native.LinkAt(_handle, Checked(name), path);

    /// <summary>How the entry <paramref name="name"/> of this directory stands itself, a link as the link; null where nothing is there.</summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    internal HeldStanding? StandingOf(string name) => _native.StandingAt(_handle, Checked(name), Child(name));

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

    /// <summary>
    /// The whole path the system names the entry <paramref name="name"/> of this directory by, opened as itself and nothing
    /// of it read: the spelling the system keeps, which another letter case or a short name stands for.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened, or the system would not name it.</exception>
    internal string NameOf(string name) => _native.NameAt(_handle, Checked(name), Child(name));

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
    /// Opens the regular file <paramref name="name"/> of this directory as itself to hold a lock on, made where nothing is
    /// there (<see cref="IHeldNative.OpenLock"/>): what a mirror's lock is held by (<see cref="MirrorLock"/>).
    /// </summary>
    /// <param name="name">One name.</param>
    /// <exception cref="IOException">It could not be opened or made, or what stands there is no regular file.</exception>
    internal SafeFileHandle OpenLock(string name) => _native.OpenLock(_handle, name, Child(name));

    /// <summary>
    /// Writes the file <paramref name="name"/> of this directory whole: <paramref name="write"/> writes a file made new
    /// beside it, in this directory, which <paramref name="check"/> then reads back where it is given, and which is then
    /// renamed over it - a link at its place replaced as itself, never written through, and a file replaced keeping its
    /// mode, or given what <paramref name="mode"/> answers where it is given. What <paramref name="write"/> or
    /// <paramref name="check"/> raises leaves the file as it was and the one begun gone.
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
    public void Write(string name, Action<Stream> write, Func<UnixFileMode, UnixFileMode>? mode = null, Action<Stream>? check = null, bool durable = false, DateTime? written = null)
    {
        ArgumentNullException.ThrowIfNull(write);

        var path = Child(name);
        var temporary = Checked(name) + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        var stream = new FileStream(_native.CreateFile(_handle, temporary, Child(temporary)), FileAccess.Write, 4096);
        var placed = false;

        try
        {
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
                _native.KeepMode(_handle, name, stream.SafeFileHandle);
            }

            _native.Replace(_handle, temporary, stream.SafeFileHandle, name, path);
            placed = true;

            if (durable)
            {
                _native.Synced(_handle, Path);
            }
        }
        finally
        {
            if (!placed)
            {
                TakeBack(stream, temporary);
            }

            stream.Dispose();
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
    /// one is held at a time, however deep the tree (<see cref="Emptied"/>).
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
    public void DeleteDirectory(HeldName entry, CancellationToken cancellationToken)
    {
        switch (entry.Kind)
        {
            case PathKind.None:
                return;
            case PathKind.Link or PathKind.File:
                RemoveEntry(entry, cancellationToken);
                return;
        }

        HeldDirectory below;

        try
        {
            below = Below(entry, make: false);
        }
        catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
        {
            // Put in its place since it was looked at, or gone: a link or a file there is removed as itself, as itself alone -
            // never through the whole removal, which would ask again by the name that did not reach it.
            RemoveItself(entry);
            return;
        }

        try
        {
            RefuseAMount(below);
        }
        catch
        {
            below.Dispose();
            throw;
        }

        Emptied(below, cancellationToken);
        Remove(entry, directory: true, below.Path);
    }

    /// <summary>
    /// Empties <paramref name="top"/> and every directory below it, at any depth, and lets it go: walked as every held tree
    /// is (<see cref="Walk"/>), one directory held at a time, a directory below entered by its name in the one held, a
    /// volume mounted on it refused (<see cref="RefuseAMount"/>), and once emptied removed by its name from the one it is in,
    /// held again as itself. A link or a file put in place of a directory since it was listed is removed as itself, and an
    /// entry named by bytes that are no UTF-8 (<see cref="HeldName.Bytes"/>), at any depth, is removed by them.
    /// </summary>
    /// <param name="top">The directory to empty, which this takes over: let go once it is empty, or where the removal ends early.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <exception cref="IOException">
    /// An entry could not be removed, or a directory being emptied is no longer in the one it was entered from; what was
    /// removed before stays removed.
    /// </exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    private static void Emptied(HeldDirectory top, CancellationToken cancellationToken)
    {
        foreach (var step in Walk(top, static (entry, _) => entry.Kind == PathKind.Directory, cancellationToken))
        {
            switch (step.Kind)
            {
                case HeldWalkKind.Met:
                    step.Directory.RemoveEntry(step.Entry, cancellationToken);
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
                    step.Directory.Remove(step.Entry, directory: true, step.Directory.Child(step.Entry));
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
    /// itself (<see cref="IHeldNative.OpenAbove"/>). So a tree however deep is walked with the handles of two directories
    /// open at most, and never by a path looked up again. A directory's entries are met as its listing names them, those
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
    /// <exception cref="UnauthorizedAccessException">This process may not list <paramref name="top"/>.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal static IEnumerable<HeldWalkStep> WalkWhere(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, CancellationToken cancellationToken)
        => WalkWhere(top, enters, listed: null, cancellationToken);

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
    /// <exception cref="UnauthorizedAccessException">This process may not list <paramref name="top"/>.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal static IEnumerable<HeldWalkStep> WalkWhere(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, Func<HeldDirectory, IReadOnlyList<HeldName>?>? listed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(enters);

        return Walked(top, enters, listed, cancellationToken);
    }

    /// <summary>The walk <see cref="WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, CancellationToken)"/> makes, a listing of whoever walks taken where one is given, its arguments checked.</summary>
    private static IEnumerable<HeldWalkStep> Walked(HeldDirectory top, Func<HeldDirectory, HeldName, string, bool> enters, Func<HeldDirectory, IReadOnlyList<HeldName>?>? listed, CancellationToken cancellationToken)
    {
        var current = top;
        var levels = new Stack<WalkedLevel>();

        try
        {
            levels.Push(new WalkedLevel(Entry: null, top.Path, string.Empty, Ordered(top, top.Entries(), string.Empty, enters)));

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
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
                        level.Identity = current._native.IdentityOf(current._handle, current.Path);

                        try
                        {
                            // Its entries are judged in it, the directory they are in: never in the one it is in.
                            below = Ordered(child, listed?.Invoke(child) ?? child.Entries(), relative, enters);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            unread = ex;
                        }

                        if (below is not null)
                        {
                            // Let go while what is below it is walked, where it can be held again as itself; kept where it cannot.
                            if (level.Identity is null)
                            {
                                level.Kept = current;
                            }
                            else
                            {
                                current.Dispose();
                            }

                            levels.Push(new WalkedLevel(pending.Entry, child.Path, relative, below));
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

                _ = levels.Pop();

                if (!levels.TryPeek(out var above))
                {
                    yield break;
                }

                var held = above.Kept ?? new HeldDirectory(current._native, current._native.OpenAbove(current._handle, above.Identity!, above.Path), above.Path);
                above.Kept = null;
                current.Dispose();
                current = held;

                yield return new HeldWalkStep(HeldWalkKind.Left, current, above.Relative, level.Entry!);
            }
        }
        finally
        {
            current.Dispose();

            foreach (var level in levels)
            {
                level.Kept?.Dispose();
            }
        }
    }

    /// <summary>The entries of the directory <paramref name="parent"/> a walk lists, each with whether it is entered: those that are not first, each as the listing named it.</summary>
    private static Queue<(HeldName Entry, bool Entered)> Ordered(HeldDirectory parent, IReadOnlyList<HeldName> entries, string relative, Func<HeldDirectory, HeldName, string, bool> enters)
    {
        var marked = entries.Select(entry => (Entry: entry, Entered: entry.Kind == PathKind.Directory && enters(parent, entry, relative))).ToList();

        return new Queue<(HeldName Entry, bool Entered)>([.. marked.Where(one => !one.Entered), .. marked.Where(one => one.Entered)]);
    }

    /// <summary>
    /// One directory a walk is in (<see cref="Walk"/>): its entry in the directory it is in, its path, its path from where
    /// the walk began, and what is left of it to meet - and, once a directory below it is entered, what tells it from every
    /// other, or its handle kept where nothing can.
    /// </summary>
    /// <param name="Entry">Its entry in the directory it is in; null for the directory the walk began at.</param>
    /// <param name="Path">Its path, as a fault names it.</param>
    /// <param name="Relative">Its path from the directory the walk began at; empty for that one.</param>
    /// <param name="Pending">The entries of it not yet met, each with whether it is entered.</param>
    private sealed record WalkedLevel(HeldName? Entry, string Path, string Relative, Queue<(HeldName Entry, bool Entered)> Pending)
    {
        /// <summary>What tells it from every other directory, read as a directory below it was entered (<see cref="IHeldNative.IdentityOf"/>).</summary>
        public byte[]? Identity { get; set; }

        /// <summary>It, held, where nothing tells it apart and so it could not be let go while a directory below it was walked.</summary>
        public HeldDirectory? Kept { get; set; }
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
    /// Refuses to go into <paramref name="below"/>, a directory of this one a removal is about to empty, where a volume is
    /// mounted on it (<see cref="IsMountedOn"/>): emptied, everything on that volume would go, and it is never unmounted.
    /// </summary>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it; nothing of it has been removed.</exception>
    private void RefuseAMount(HeldDirectory below)
    {
        if (_native.IsMountedOn(_handle, below._handle, below.Path))
        {
            throw new JunctionRemovalException(below.Path, MountedThere, []);
        }
    }

    /// <summary>Why a removal does not go into a directory a volume is mounted on, as a refusal says it, on every system.</summary>
    internal const string MountedThere = "a volume is mounted there, and it is never unmounted here";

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
            _native.Remove(_handle, Checked(name), directory: true, Child(name));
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

        _native.Rename(_handle, Checked(name), into._handle, Checked(newName), replace, Child(name), into.Child(newName));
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

        _native.Link(_handle, Checked(name), into._handle, Checked(newName), Child(name));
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

        _native.CopyLink(_handle, Checked(name), into._handle, Checked(newName), Child(name));
    }

    /// <summary>
    /// What tells the entry <paramref name="name"/> of this directory from every other file this machine holds or held,
    /// without opening it (<see cref="IHeldNative.EntryIdentityOf(SafeFileHandle, string, string)"/>). Null where nothing is
    /// there, or this system cannot say.
    /// </summary>
    /// <param name="name">One name.</param>
    internal byte[]? IdentityOf(string name) => _native.EntryIdentityOf(_handle, Checked(name), Child(name));

    /// <summary>What tells this directory from every other on this machine, read by its handle (<see cref="IHeldNative.IdentityOf"/>).</summary>
    internal byte[]? Identity() => _native.IdentityOf(_handle, Path);

    /// <summary>Where the directory held stands, as the system names it by its handle (<see cref="OpenedFiles"/>).</summary>
    /// <exception cref="IOException">The system would not name it.</exception>
    public string FinalPath() => _native.FinalPathOf(_handle, Path);

    /// <summary>
    /// A link to the directory held, on Linux alone (<see cref="OpenedFiles.DescriptorPath"/>): for what asks the system by
    /// a path, while it is held.
    /// </summary>
    internal string DescriptorPath => OpenedFiles.DescriptorPath(_handle);

    /// <inheritdoc/>
    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// What a name on the way that is no directory raises: a link refused naming it, else a part of the path not found, as
    /// the runtime says of a file where a directory should be.
    /// </summary>
    /// <param name="kind">What is there.</param>
    /// <param name="path">The entry.</param>
    /// <param name="asked">The path the caller asked about.</param>
    internal static Exception NotADirectory(PathKind kind, string path, string asked)
        => kind == PathKind.Link
            ? new LinkOnTheWayException(path, asked)
            : new DirectoryNotFoundException($"Could not find a part of the path '{asked}': '{path}' is {(kind == PathKind.None ? "not there" : "no directory")}.");

    /// <summary>Removes an entry that is no directory as itself, or a directory put in its place since, whole.</summary>
    private void RemoveEntry(HeldName entry, CancellationToken cancellationToken)
    {
        try
        {
            DeleteFile(entry);
        }
        catch (HeldIsADirectoryException)
        {
            DeleteDirectory(entry, cancellationToken);
        }
        catch (FileNotFoundException)
        {
        }
    }

    /// <summary>
    /// Removes an entry as itself alone - one that could not be held as a directory - and nothing where nothing is there; a
    /// directory met so is said by the refusal that meets it, never emptied from here.
    /// </summary>
    private void RemoveItself(HeldName entry)
    {
        try
        {
            DeleteFile(entry);
        }
        catch (FileNotFoundException)
        {
        }
    }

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
    /// Copies the regular file <paramref name="name"/> of this directory into <paramref name="into"/> as <paramref name="newName"/>,
    /// by its bytes and keeping its mode: read from the file opened as itself (<see cref="OpenRead"/>), written whole and at once
    /// as every write into a held directory is (<see cref="Write"/>) - a file made beside, renamed over. For a mirror where the
    /// system refuses a hard link of the file (<see cref="TreeMirror"/>).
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
        using var digest = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);

        // The mode is read through the handle where the system keeps one; Write asks for it on those systems alone.
        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(opened.SafeFileHandle);

        into.Write(newName, stream => Copied(opened, stream, digest), mode: mode is { } kept ? _ => kept : null, written: written);

        return digest.GetHashAndReset();
    }

    /// <summary>Copies <paramref name="from"/> into <paramref name="to"/> to its end, each piece added to <paramref name="digest"/> as it goes.</summary>
    private static void Copied(Stream from, Stream to, System.Security.Cryptography.IncrementalHash digest)
    {
        var buffer = new byte[81920];
        int read;

        while ((read = from.Read(buffer)) > 0)
        {
            digest.AppendData(buffer.AsSpan(0, read));
            to.Write(buffer.AsSpan(0, read));
        }
    }

    /// <summary>Removes a file begun and not put in place; one that cannot be is left, and never hides why it was not placed.</summary>
    private void TakeBack(Stream stream, string temporary)
    {
        try
        {
            stream.Dispose();
            _native.Remove(_handle, temporary, directory: false, Child(temporary));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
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
            _native.Link(_handle, bytes, into._handle, Checked(newName), Child(entry));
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
            _native.CopyLink(_handle, bytes, into._handle, Checked(newName), Child(entry));
            return;
        }

        CopyLink(entry.Name, into, newName);
    }

    /// <summary>What the link named by bytes that are no UTF-8 says, byte for byte; null where no link is there. A told name's link is read by <see cref="LinkOf(string)"/>.</summary>
    /// <param name="entry">The entry, in this directory, named by bytes that are no UTF-8.</param>
    /// <exception cref="ArgumentException">Its name is told.</exception>
    internal byte[]? LinkSays(HeldName entry)
        => entry.Bytes is { } bytes ? _native.LinkSays(_handle, bytes, Child(entry)) : throw new ArgumentException($"'{entry.Name}' is a told name, whose link is read as it says where it leads.", nameof(entry));

    /// <summary><see cref="CopyInto(string, HeldDirectory, string, DateTime?)"/> of a regular file by the name a listing gave it: its bytes where those are no UTF-8.</summary>
    /// <param name="entry">The file, in this directory.</param>
    /// <param name="into">The directory the copy is made in.</param>
    /// <param name="newName">Its name there, told.</param>
    /// <exception cref="IOException">It is no regular file, or could not be read or copied.</exception>
    internal void CopyInto(HeldName entry, HeldDirectory into, string newName)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (entry.Bytes is not { } bytes)
        {
            CopyInto(entry.Name, into, newName);
            return;
        }

        using var opened = new FileStream(_native.OpenFile(_handle, bytes, Child(entry)), FileAccess.Read, 4096);
        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(opened.SafeFileHandle);

        into.Write(newName, stream => opened.CopyTo(stream), mode: mode is { } kept ? _ => kept : null);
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
    private string Child(string name) => System.IO.Path.Join(Path, Checked(name));

    /// <summary>The path of the entry <paramref name="entry"/> of this directory, its name as a path says it (<see cref="HeldName.Said"/>).</summary>
    private string Child(HeldName entry) => System.IO.Path.Join(Path, entry.Said);

    /// <summary><paramref name="name"/>, where it is one name: no separator, no NUL, and neither <c>.</c> nor <c>..</c>.</summary>
    private static string Checked(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        return name is "." or ".." || name.Contains('\0', StringComparison.Ordinal) || name.Contains('/', StringComparison.Ordinal)
            || (OperatingSystem.IsWindows() && name.Contains('\\', StringComparison.Ordinal))
            ? throw new ArgumentException($"'{name}' is no one name of an entry.", nameof(name))
            : name;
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
    /// <summary>What an entry that stands as <paramref name="standing"/> is itself: nothing where it is not there, and a link as a link.</summary>
    /// <param name="standing">How it stands; null where it is not there.</param>
    internal static PathKind KindOf(HeldStanding? standing)
        => standing is null ? PathKind.None : standing.Link ? PathKind.Link : standing.Directory ? PathKind.Directory : PathKind.File;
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
}

/// <summary>
/// A link on the way to a place the tool reads, writes or removes in, which it never follows: raised naming the link and
/// the path asked about.
/// </summary>
/// <param name="link">The link.</param>
/// <param name="asked">The path asked about.</param>
public sealed class LinkOnTheWayException(string link, string asked)
    : IOException($"'{asked}' is reached through the link '{link}', which the tool never follows in a place an isolated process writes")
{
    /// <summary>The link.</summary>
    public string Link { get; } = link;
}

/// <summary>A directory a removal of a file met.</summary>
/// <param name="path">The directory.</param>
public sealed class HeldIsADirectoryException(string path) : IOException($"'{path}' is a directory");

/// <summary>A file a removal of a directory met.</summary>
/// <param name="path">The file.</param>
public sealed class HeldNotADirectoryException(string path) : IOException($"'{path}' is no directory");

/// <summary>A directory a removal found holding something.</summary>
/// <param name="path">The directory.</param>
public sealed class HeldNotEmptyException(string path) : IOException($"'{path}' is not empty");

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
    /// <summary>Opens the anchor as it is, its links followed.</summary>
    SafeFileHandle OpenAnchor(string path);

    /// <summary>
    /// Opens the directory <paramref name="name"/> of <paramref name="parent"/> as itself; or says what is there instead.
    /// </summary>
    HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path);

    /// <summary>
    /// <see cref="OpenDirectory(SafeFileHandle, string, string)"/> for an entry the listing named by bytes that are no UTF-8
    /// (<see cref="HeldName.Bytes"/>): by them, never by the name it reads as, which the system takes for no name. Linux and
    /// macOS alone keep such a name; where none is kept, this is never asked.
    /// </summary>
    HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path);

    /// <summary>Makes the directory <paramref name="name"/> of <paramref name="parent"/> and holds it; one made in the meantime held as any is.</summary>
    SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path);

    /// <summary>What the entry <paramref name="name"/> of <paramref name="parent"/> is itself.</summary>
    PathKind KindOf(SafeFileHandle parent, string name, string path);

    /// <summary>Every entry of the directory <paramref name="directory"/> holds.</summary>
    IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path);

    /// <summary>
    /// Opens the regular file <paramref name="name"/> of <paramref name="parent"/> to read, as itself: where it stands as a
    /// pipe, a socket or a device, refused before anything opens it (<see cref="HeldDirectory.OpenRead"/>).
    /// </summary>
    SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path);

    /// <summary>Makes the file <paramref name="name"/> of <paramref name="parent"/>, new, to write.</summary>
    SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path);

    /// <summary>Gives <paramref name="written"/> the mode of the regular file <paramref name="name"/> of <paramref name="parent"/>, where one is there.</summary>
    void KeepMode(SafeFileHandle parent, string name, SafeFileHandle written);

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

    /// <summary>Renames an entry as itself from one held directory into another, replacing only where asked.</summary>
    void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to);

    /// <summary>Removes the entry <paramref name="name"/> of <paramref name="parent"/> as itself: an empty directory where <paramref name="directory"/>, else anything else.</summary>
    void Remove(SafeFileHandle parent, string name, bool directory, string path);

    /// <summary>
    /// <see cref="Remove(SafeFileHandle, string, bool, string)"/> for an entry the listing named by bytes that are no UTF-8: by
    /// them, never by the name it reads as (<see cref="OpenDirectory(SafeFileHandle, byte[], string)"/>).
    /// </summary>
    void Remove(SafeFileHandle parent, byte[] name, bool directory, string path);

    /// <summary>Whether a volume is mounted on <paramref name="child"/>, a directory held in <paramref name="parent"/> (<see cref="HeldDirectory.IsMountedOn"/>).</summary>
    bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path);

    /// <summary>
    /// What tells the directory <paramref name="directory"/> holds - or the file, as a mirror's lock asks of its own
    /// (<see cref="MirrorLock"/>) - from every other this machine holds or held, read by its handle, so it can be held again
    /// as itself once its handle is let go (<see cref="OpenAbove"/>), and told from what an entry's name holds
    /// (<see cref="EntryIdentityOf(SafeFileHandle, string, string)"/>) - on Linux its device,
    /// its inode and the handle its file system names it by, which tells one given an inode another had; null where this
    /// system cannot tell it, and its handle is then kept.
    /// </summary>
    byte[]? IdentityOf(SafeFileHandle directory, string path);

    /// <summary>
    /// Holds again the directory <paramref name="child"/> was opened in, which <paramref name="identity"/> tells: refused
    /// where the directory reached is another - moved, or put in its place, while it was let go.
    /// </summary>
    /// <exception cref="IOException">The directory reached is not the one <paramref name="identity"/> tells, or none could be.</exception>
    SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path);

    /// <summary>
    /// Opens the directory <paramref name="name"/> of <paramref name="parent"/> as itself to pass through it - to reach what
    /// is below, to name it, and to list it where this process may - or says what is there instead, never opening a device
    /// or a pipe to say it. On Linux and macOS <c>..</c> names the directory <paramref name="parent"/> stands in.
    /// </summary>
    HeldOpen OpenToPass(SafeFileHandle parent, string name, string path);

    /// <summary>What the link <paramref name="name"/> of <paramref name="parent"/> says it leads to, read as itself; null where no link is there.</summary>
    LinkTarget? LinkAt(SafeFileHandle parent, string name, string path);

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

    /// <summary>The whole path the system names what <paramref name="handle"/> holds by (<see cref="OpenedFiles.FinalPath"/>).</summary>
    string FinalPathOf(SafeFileHandle handle, string path);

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
    /// held, read without opening it - its device and inode, and on Linux the handle its file system names it by, so a file
    /// made anew under an inode the system gave again is told from the one that had it
    /// (<see cref="HeldDirectory.IdentityOf(string)"/>); null where nothing is there, or this system cannot say.
    /// </summary>
    byte[]? EntryIdentityOf(SafeFileHandle parent, string name, string path);
}
