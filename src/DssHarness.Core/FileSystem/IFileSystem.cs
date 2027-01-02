using DssHarness.Core.Git;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// File system access. A seam rather than a full abstraction: services that do
/// real file work are tested against real temporary directories, while services
/// that merely consult the file system are tested with a substitute.
/// </summary>
public interface IFileSystem
{
    /// <summary>
    /// Whether a file exists at <paramref name="path"/>: false for a path this process may not look at, one past a place
    /// where it leads cannot be told among them (<see cref="UntoldPathException"/>), which every file system answers alike.
    /// </summary>
    bool FileExists(string path);

    /// <summary>
    /// Whether a directory exists at <paramref name="path"/>: false for a path this process may not look at, one past a
    /// place where it leads cannot be told among them (<see cref="UntoldPathException"/>), which every file system answers
    /// alike.
    /// </summary>
    bool DirectoryExists(string path);

    /// <summary>
    /// What is at <paramref name="path"/> itself - a file, a directory, a link or junction, or nothing - raised where
    /// that cannot be told. <see cref="FileExists"/> and <see cref="DirectoryExists"/> answer false for a path this process
    /// may not look at, and a caller deciding from that what may be deleted, or skipped as empty, reads "cannot tell" as
    /// "nothing there".
    /// </summary>
    /// <param name="path">The path to look at.</param>
    /// <exception cref="IOException">What is there could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    PathKind KindOf(string path);

    /// <summary>
    /// As <see cref="KindOf(string)"/>, the same one look at what is there itself, never followed; where
    /// <paramref name="linkKind"/> is set, a link is told by the kind it is of itself: on Windows, which keeps a link a
    /// file's or a directory's, a file or a directory - a junction a directory - as the link itself stands, whatever it
    /// leads to or whether it leads anywhere; elsewhere, where a link is of no kind of its own, a link.
    /// </summary>
    /// <param name="path">The path to look at.</param>
    /// <param name="linkKind">Whether a link is told by the kind it is of itself.</param>
    /// <exception cref="IOException">What is there could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    PathKind KindOf(string path, bool linkKind);

    /// <summary>
    /// Whether what the system opens at <paramref name="path"/>, every link on the way and at its end followed as an open
    /// follows it, is a special file - a FIFO, a character or block device, a socket - which an open waits on, has a device
    /// act on, or reads what no file holds: told by one look at what it is (<c>stat</c>), never by opening it. False where
    /// nothing is there, a name on the way is no directory, and for a regular file or a directory; Windows keeps no such
    /// file among a directory's.
    /// </summary>
    /// <param name="path">The path, whole.</param>
    /// <exception cref="IOException">What is there could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    bool IsSpecialFile(string path);

    /// <summary>
    /// Whether the system opens nothing at <paramref name="path"/>, every link on the way and at its end followed as an open
    /// follows it: nothing is there, or the links lead round, or to a name no system takes. Told by what an open would reach
    /// and never by a link's text alone, since a link of the system's own may name what is at no path - the file an open
    /// descriptor is on whose name has been removed, a pipe - which an open reaches all the same. False where something is
    /// there, and where a place on the way cannot be seen past, which says nothing of what is there.
    /// </summary>
    /// <param name="path">The path, whole.</param>
    /// <exception cref="IOException">What is there could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    bool OpensNothing(string path);

    /// <summary>
    /// <paramref name="path"/> as an absolute path with every symbolic link and junction along it
    /// followed, the form git reports paths in. The part of the path that does not exist is kept
    /// as spelled; a place the walk cannot see past - a step this process may not look up or pass through, which the system
    /// may still - is untold, raised naming it, never kept as spelled. Made whole by its text first, then walked once a
    /// name at a time, each name asked of the directory the names before it reached, by its handle, never by a path spelt
    /// from the root again (<see cref="LinkPaths.Resolve(string)"/>).
    /// </summary>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named, never kept as spelled: a step this process may not look up or pass
    /// through, which the system may still, or that could not be opened for a fault of the system's, a link whose target
    /// could not be read or that leads to no place that can be followed, a root, a volume or the directory a
    /// <c>..</c> leads to on the way that could not be held, the name the system gives a root or a volume that could not be
    /// taken (<see cref="HeldDirectory.Named"/>), or the path, or what a link says, from a root its text cannot place, which
    /// no walk holds.
    /// </exception>
    /// <exception cref="IOException">
    /// The path, or a name in it or in what a link says, is none the system takes (<see cref="NoPathException"/>); or, while
    /// isolated, the name a directory keeps for an entry on the way could not
    /// be asked, or a place the walk took moved while it was judged, or whether it did cannot be told.
    /// </exception>
    /// <exception cref="LinkCycleException">The links form a cycle.</exception>
    /// <exception cref="UnauthorizedAccessException">While isolated, this process may not ask the name a directory keeps for an entry on the way.</exception>
    string ResolveLinks(string path);

    /// <summary>
    /// As <see cref="ResolveLinks(string)"/>, by the same one walk, telling <paramref name="followed"/> each link it follows
    /// on the way, once, as it ends following it: by where the link is, with no link on the way to it, and where it leads,
    /// every link after it followed too - a link its target leads through, and one on the way of what it says, before it,
    /// and the path's own link, where it ends at one, last. A link whose following ends in a hidden place is not told.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="followed">Told each link followed, and where it leads.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named, never kept as spelled: a step this process may not look up or pass
    /// through, which the system may still, or that could not be opened for a fault of the system's, a link whose target
    /// could not be read or that leads to no place that can be followed, a root, a volume or the directory a
    /// <c>..</c> leads to on the way that could not be held, the name the system gives a root or a volume that could not be
    /// taken (<see cref="HeldDirectory.Named"/>), or the path, or what a link says, from a root its text cannot place, which
    /// no walk holds.
    /// </exception>
    /// <exception cref="IOException">
    /// The path, or a name in it or in what a link says, is none the system takes (<see cref="NoPathException"/>); or, while
    /// isolated, the name a directory keeps for an entry on the way could not
    /// be asked, or a place the walk took moved while it was judged, or whether it did cannot be told.
    /// </exception>
    /// <exception cref="LinkCycleException">The links form a cycle.</exception>
    /// <exception cref="UnauthorizedAccessException">While isolated, this process may not ask the name a directory keeps for an entry on the way.</exception>
    string ResolveLinks(string path, Action<string, string> followed);

    /// <summary>
    /// Where the system opens <paramref name="spelt"/> handed it as it stands - as a program hands it <c>open</c> or
    /// <c>chdir</c>, git a repository's path - read from <paramref name="directory"/> where it is not whole: every symbolic
    /// link and junction along it followed as the system follows each, and each <c>..</c> of its own taken as the system
    /// takes it - on Linux and macOS the directory above where the names before it led, through every link among them, and
    /// after what is no directory, by which they reach nothing, the directory that is in, as the path's text says, where it
    /// leads once the names before it are made; on Windows the name before it taken off, the path made whole first, as
    /// Win32 makes it. The part of the path that does not exist is kept as spelled. With it, each directory a name of it is
    /// looked up in on the way (<see cref="OpenedPath.LookedIn"/>): whoever may change a name in one may move where the path
    /// leads. Walked once, a name at a time, each name asked of the directory the names before it reached, by its handle -
    /// never the names before each <c>..</c> asked again - so the walk's work grows as the path's names do, however deep its
    /// <c>..</c> climb and however many links it follows.
    /// </summary>
    /// <param name="spelt">The path, as it is handed the system.</param>
    /// <param name="directory">The directory a path that is not whole is read from, whole.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named, never kept as spelled: a step this process may not look up or pass
    /// through, which the system may still, or that could not be opened for a fault of the system's, a link whose target
    /// could not be read or that leads to no place that can be followed, a root, a volume or the directory a
    /// <c>..</c> leads to on the way that could not be held, the name the system gives a root or a volume that could not be
    /// taken (<see cref="HeldDirectory.Named"/>), or the path, or what a link says, from a root its text cannot place, which
    /// no walk holds.
    /// </exception>
    /// <exception cref="IOException">
    /// The path, or a name in it or in what a link says, is none the system takes (<see cref="NoPathException"/>); or, while
    /// isolated, the name a directory keeps for an entry on the way could not
    /// be asked, or a place the walk took moved while it was judged, or cannot be told from every other; or the path goes
    /// on by a <c>..</c> past a place the walk does not look into, where no place can be said.
    /// </exception>
    /// <exception cref="LinkCycleException">The links form a cycle.</exception>
    /// <exception cref="UnauthorizedAccessException">While isolated, this process may not ask the name a directory keeps for an entry on the way.</exception>
    OpenedPath Opened(string spelt, string directory);

    /// <summary>Creates a directory and any missing parents. No-op when it exists.</summary>
    void CreateDirectory(string path);

    /// <summary>
    /// Holds <paramref name="place"/> as made once, by its caller, through the door of what it lies in - a run's ask or
    /// analysis, made inside the run's own section where the run still stands: until the hold is let go, no write of this
    /// file system makes it, or anything above it, again. A directory beneath it - one a write's file goes into among them -
    /// is made only through a handle on it as it stands (<see cref="Hold"/>), and once it is gone nothing beneath it is made
    /// or written (<see cref="PlaceRemovedException"/>), so a place another process removed as its writers worked stays
    /// removed, whichever writer comes after - and whatever failure a write beneath it meets once it is gone, wherever in
    /// the write, is raised as that removal, never as a failure of the write's own step.
    /// </summary>
    /// <param name="place">The place, already made.</param>
    /// <returns>The hold, let go when disposed.</returns>
    IDisposable MadeOnce(string place);

    /// <summary>
    /// Deletes a file, one git or anyone else marked read only included; a link there is removed as itself wherever it leads -
    /// to a file, to a directory or to nothing - and never what it leads to. No-op where the file system looked and found
    /// neither at that name; where the look at it failed, what kept it is raised, never taken for a file already gone
    /// (<see cref="LookedFiles.KindAtName"/>).
    /// </summary>
    /// <exception cref="IOException">It could not be looked at or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it or remove it.</exception>
    void DeleteFile(string path);

    /// <summary>
    /// The directory this user's temporary files go to, as the system names it: where a copy of a moment's own is made
    /// (<see cref="CopyToTemporaryFile(string)"/>) and a scratch of one use's own (<see cref="ScratchDirectory"/>), where its
    /// user names no other directory for it.
    /// </summary>
    string TemporaryDirectory { get; }

    /// <summary>
    /// The root of each drive of this machine's own that Windows gives a letter and that is ready: no share, no disc and nothing a person plugs in. None on a system that has
    /// no such drives.
    /// </summary>
    IReadOnlyList<string> LocalDrives() => [];

    /// <summary>Copies a file to a new file in the temporary directory, and returns the copy's path: the file opened as
    /// <see cref="OpenRead"/> opens one, so a pipe put at its path is never waited on, then copied from what was opened
    /// (<see cref="CopyToTemporaryFile(Stream)"/>).
    /// </summary>
    /// <param name="path">The file to copy.</param>
    string CopyToTemporaryFile(string path);

    /// <summary>
    /// Copies what <paramref name="opened"/> is open on to a new file in the temporary directory, as
    /// <see cref="CopyFile(Stream, string, bool)"/> copies it, and returns the copy's path. Whatever ends a copy part way, the
    /// part copied is removed, and one that cannot be is said beside why the copy ended, never in its place nor dropped
    /// (<see cref="TemporaryBeside.TakeBack"/>): a file failure raised as a file failure in its words, then what was left.
    /// </summary>
    /// <param name="opened">A file this file system opened to read (<see cref="OpenRead"/>), copied from where it is read.</param>
    /// <exception cref="TemporaryLeftException">The copy failed, and its part copied could not be removed: the failure within, as it came.</exception>
    string CopyToTemporaryFile(Stream opened);

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/>: the file opened as <see cref="OpenRead"/> opens one,
    /// so a pipe put at its path is never waited on, then copied from what was opened
    /// (<see cref="CopyFile(Stream, string, bool)"/>).
    /// </summary>
    /// <param name="source">The file to copy.</param>
    /// <param name="destination">Where the copy goes. Its directory must exist.</param>
    /// <param name="overwrite">Whether an existing file there is replaced.</param>
    void CopyFile(string source, string destination, bool overwrite = false);

    /// <summary>
    /// Copies what <paramref name="opened"/> is open on to <paramref name="destination"/>, from what was opened and never by a
    /// path looked up again, and keeps on the copy what the system's own copy keeps: its mode on Linux and macOS - a program
    /// stays one - its attributes on Windows - a file marked read only stays so - and when it was last written. What ends a
    /// copy part way is what is raised: the copy's close after it, failing, is no end of its own
    /// (<see cref="TemporaryBeside.Closed"/>).
    /// </summary>
    /// <param name="opened">A file this file system opened to read (<see cref="OpenRead"/>), copied from where it is read.</param>
    /// <param name="destination">Where the copy goes. Its directory must exist.</param>
    /// <param name="overwrite">Whether an existing file there is replaced; never the file being copied, which is refused.</param>
    /// <exception cref="IOException">A file is there and is not to be replaced, or is the one being copied.</exception>
    /// <exception cref="NotSupportedException">The stream is open on no file this file system opened.</exception>
    void CopyFile(Stream opened, string destination, bool overwrite = false);

    /// <summary>
    /// Puts the file at <paramref name="source"/> in place of <paramref name="destination"/> in one step - a rename over
    /// whatever is there - so a reader never sees a file half written. On every system it is renamed as POSIX renames: one
    /// who holds the old file open, sharing its deletion as every read here does, goes on reading the old one, and Windows'
    /// own rename is used only where a volume cannot. Windows refusing while another program holds either file - the
    /// destination or the file just written - without sharing its deletion, a scanner or an indexer, is waited out for as
    /// long as it holds - no count of tries ends it, each wait told as it begins and while it lasts, naming the file held -
    /// without blocking a thread between tries; any other refusal is tried once more and raised where it meets the same
    /// state again, and one where a directory stands at the destination at once. The first rename is made whatever stop was
    /// asked; a stop ends only a wait after a refused one, and the system ending the rename as aborted is that stop only
    /// where it was asked.
    /// </summary>
    /// <param name="source">A file written beside the destination, on the same volume.</param>
    /// <param name="destination">The file it replaces, or where it goes.</param>
    /// <param name="cancellationToken">Ends a wait for a holder, the file left where it was.</param>
    /// <exception cref="FileNotFoundException">No file is at <paramref name="source"/>.</exception>
    /// <exception cref="DirectoryNotFoundException">A folder on the way is not there - on Windows, the source's too.</exception>
    /// <exception cref="UnauthorizedAccessException">The system refused the rename.</exception>
    /// <exception cref="IOException">
    /// It failed for any other reason - the system ending the rename as aborted while <paramref name="cancellationToken"/>
    /// stands among them, which is no stop anyone asked for.
    /// </exception>
    /// <exception cref="Results.StoppedLeavingException">
    /// <paramref name="cancellationToken"/> ended a wait for a holder: the destination as it was, nothing put there, and what
    /// the rename waited on, said (<see cref="Results.StoppedLeavingException.Undone"/>).
    /// </exception>
    Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a directory and everything under it, including files git has marked
    /// read only, and never anything a link or junction under it leads to, nor anything on a volume mounted on a directory
    /// in it, which is refused and never unmounted, on every system (<see cref="HeldDirectory.IsMountedOn"/>). A link at the
    /// path itself is removed as itself wherever it leads, to nothing too. No-op where the file system looked and found
    /// neither at that name; where the look at it failed, what kept it is raised, never taken for a directory already gone
    /// (<see cref="LookedFiles.KindAtName"/>).
    /// </summary>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it, or on a directory in it; what was removed before stays removed.</exception>
    /// <exception cref="IOException">It could not be looked at, or an entry could not be removed; what was removed before it stays removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it, or remove an entry; what was removed before stays removed.</exception>
    void DeleteDirectory(string path);

    /// <summary>
    /// Deletes everything in the directory at <paramref name="path"/> but the entries <paramref name="keeping"/> names,
    /// each as <see cref="DeleteDirectory"/> deletes it - however far past 260 characters a path below it runs, the files
    /// marked read only among it, and a link or junction removed as itself, never what it leads to - and leaves the
    /// directory, and those entries, standing: so whatever is to go last of it can be, once the rest is gone. No-op where
    /// the file system looked and found no directory or link at that name; where the look at it failed, what kept it is
    /// raised, as <see cref="DeleteDirectory"/> raises it.
    /// </summary>
    /// <param name="path">The directory; one that is itself a link is refused wherever it leads, to nothing too - a directory it would leave standing is none - and nothing it leads to removed.</param>
    /// <param name="keeping">The names of the entries directly in it that stay, as they are spelt there.</param>
    /// <param name="cancellationToken">Stops the removal between one entry and the next, at any depth.</param>
    /// <exception cref="JunctionRemovalException">
    /// A volume is mounted on a directory in it, on any system - on Linux a bind mount of a directory on the same volume
    /// among them (<see cref="HeldDirectory.IsMountedOn"/>) - which is never gone into nor unmounted; what was removed before
    /// stays removed.
    /// </exception>
    /// <exception cref="IOException">
    /// It could not be looked at, an entry could not be removed, or the directory is a link
    /// (<see cref="LinkOnTheWayException"/>); what was removed before stays removed.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it, or remove an entry; what was removed before stays removed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the directory at <paramref name="source"/> to <paramref name="destination"/>, on the same
    /// volume: a rename, which writes no file's contents and so needs no room the volume does not have. A
    /// refusal while another program holds an entry in it - a virus scanner, an indexer on Windows - is
    /// waited out as a file's rename is (<see cref="ReplaceFileAsync"/>), each wait told, without blocking a thread between
    /// tries; a directory standing at the destination refuses it at once. The first move is made whatever stop was asked; a
    /// stop ends only a wait after a refused one.
    /// </summary>
    /// <param name="source">The directory to move.</param>
    /// <param name="destination">Where it goes, which must not exist.</param>
    /// <param name="cancellationToken">Ends a wait for a holder, the directory left where it was.</param>
    /// <exception cref="IOException">The destination stands, or the move was refused for anything but a hold.</exception>
    /// <exception cref="Results.StoppedLeavingException">
    /// <paramref name="cancellationToken"/> ended a wait for a holder: nothing put at the destination, and what the move
    /// waited on, said (<see cref="Results.StoppedLeavingException.Undone"/>).
    /// </exception>
    Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="path"/> is itself a link or a junction, whatever the directories above it are;
    /// false where nothing is there.
    /// </summary>
    /// <param name="path">The path to look at.</param>
    bool IsLink(string path);

    /// <summary>
    /// Whether what is at <paramref name="path"/> itself is kept from the work the tool acts for
    /// (<see cref="Agents.Isolation.IsolatedFiles"/>), so that nothing is there, and nothing that happens to it is a change:
    /// what nothing else here tells from a path where nothing is. Nothing is, of the machine's own file system. Where links
    /// on the way lead round to each other nothing is kept, as the system opens nothing there either; where whether it is
    /// kept cannot be told it is raised, never answered as not kept, and each caller takes it as kept or refuses, naming it.
    /// </summary>
    /// <param name="path">The path, whose own name is all that is looked at where it is a link.</param>
    /// <exception cref="UntoldPathException">
    /// Whether it is kept cannot be told past a place the walk could not see past, named: a directory on the way this
    /// process may not pass through or look a name up in, a place that could not be opened for a fault of the system's, a link
    /// whose target could not be read or that leads to no place that can be followed, which the system may still follow, a
    /// root or the directory a <c>..</c> leads to on the way that cannot be held, a root whose name the system gives cannot be taken
    /// (<see cref="HeldDirectory.Named"/>) - as on a volume that keeps no file's number.
    /// </exception>
    /// <exception cref="IOException">
    /// Whether it is kept cannot be told otherwise: a name the system will not give, a text on the way that is no path the
    /// system takes, or a place the
    /// walk took that moved while it was judged, or that cannot be told from every other.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">Whether it is kept cannot be told: this process may not ask the name a directory keeps for an entry.</exception>
    bool IsHidden(string path);

    /// <summary>
    /// What <see cref="IsHidden"/> says of the entries below <paramref name="directory"/>, for a walk of it by held directories
    /// (<see cref="Hold"/>), which is the machine's own whoever asks: by an entry's path relative to it, in this system's
    /// separators, no link on its way, whether it is kept from the work the tool acts for, and so is not there - neither met
    /// nor entered. Null where nothing below it is kept, as of the machine's own file system. Asked once for a walk, and each
    /// entry then in steps linear in its path.
    /// </summary>
    /// <param name="directory">The directory walked, whole.</param>
    /// <exception cref="DirectoryNotFoundException">It is kept itself, or no directory is there.</exception>
    /// <exception cref="IOException">Where it leads cannot be told.</exception>
    Func<string, bool>? HiddenBelow(string directory);

    /// <summary>
    /// Where the symbolic link at <paramref name="path"/> itself leads, never followed, as git stores it: as the link names
    /// it, on Windows with forward slashes, whichever it names it with. Null where <paramref name="path"/> is no symbolic
    /// link - where nothing is there, and where what is there is a file, a directory or a junction, which is a link no
    /// commit holds.
    /// </summary>
    /// <param name="path">The path to look at, fully qualified.</param>
    /// <exception cref="IOException">What is there could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    string? SymbolicLinkTarget(string path);

    /// <summary>Makes a symbolic link to a directory at <paramref name="path"/>, whose own directory is there and where nothing is, naming <paramref name="target"/> as given, there or not.</summary>
    /// <param name="path">Where the link is made, fully qualified.</param>
    /// <param name="target">Where it leads.</param>
    /// <exception cref="IOException">Something is there, or it could not be made.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not make it.</exception>
    void CreateDirectoryLink(string path, string target);

    /// <summary>
    /// How many bytes the files under <paramref name="path"/> hold: each link counted as itself, and none walked, and a
    /// directory below it this user cannot read counted as nothing, so a leftover another user made never ends the count; nor
    /// does one gone by the time it is listed - the directory itself, or one below it, removed as it is measured - which holds
    /// nothing.
    /// Zero where the file system looked and found no directory there - nothing, a file, a link that leads to none, a place
    /// hidden while isolated - or where the look's failure says the path is the asker's, at which no directory is for any
    /// process (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>). Any other look that failed is never a size of zero: where the
    /// look at the directory itself, or its listing, failed, the failure is raised, and where it is past a place whose way
    /// cannot be told, that place - every file system alike, so each caller answers it in its own shape.
    /// </summary>
    /// <param name="path">The directory to measure.</param>
    /// <exception cref="IOException">The directory, or the way to it, could not be looked at or listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at or list the directory.</exception>
    /// <exception cref="UntoldPathException">The directory is past a place whose way cannot be told.</exception>
    long DirectorySize(string path);

    /// <summary>
    /// The room on the filesystem <paramref name="path"/> is on - or would be on, measured at the nearest
    /// directory on the way up to it that exists, as for a copy not made yet.
    /// </summary>
    /// <param name="path">The path to measure the filesystem of.</param>
    /// <exception cref="IOException">The filesystem could not be asked.</exception>
    /// <exception cref="UntoldPathException">
    /// Where the path leads cannot be told past a place the walk could not see past: never measured where it is written.
    /// </exception>
    DiskSpace SpaceAt(string path);

    /// <summary>Enumerates files under <paramref name="path"/>, recursively when asked.</summary>
    /// <remarks>
    /// A directory reached through a link or a junction is never walked: a link inside a tree leads
    /// out of it, or back into it and round again. <see cref="EnumerateDirectoryLinks"/> names the
    /// ones a walk passed over, for a caller whose reader has to be told.
    /// </remarks>
    IEnumerable<string> EnumerateFiles(string path, bool recursive);

    /// <summary>
    /// The files under <paramref name="path"/>, as <see cref="EnumerateFiles(string, bool)"/> lists them, each entry this
    /// file system leaves out of every list because it hides it told to <paramref name="hidden"/> by its path as
    /// <paramref name="path"/> spells it: never what it is, where it leads, or why it is hidden. So a caller can tell what
    /// it may not see from what is not there. Where nothing is hidden, none is told. On every system that is an entry in a
    /// hidden place's own name; on Linux and macOS, where a list takes a link for what it leads to, also a link that leads
    /// into one, and one its walk will not follow elsewhere - into <c>/proc</c> or <c>/sys</c> on Linux, to a file by its
    /// number on macOS. On Windows, which keeps a link a file's or a directory's, a link is listed by that kind of its own
    /// and never told: whether where it leads is hidden is <see cref="IsHidden"/>'s answer, asked of it.
    /// </summary>
    /// <param name="path">The directory to list.</param>
    /// <param name="recursive">Whether the directories below it are listed too.</param>
    /// <param name="hidden">Told of each entry left out because it is hidden, as the list reaches it.</param>
    IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden);

    /// <summary>
    /// Every file under <paramref name="path"/>, recursively, as <see cref="EnumerateFiles(string, bool)"/> walks - never through a
    /// directory link - passing by a directory beneath it that cannot be read, which <paramref name="unread"/> is told of
    /// with why, where the walk as a whole would fail on it.
    /// </summary>
    /// <param name="path">The directory to walk; one that cannot be read itself fails the walk.</param>
    /// <param name="unread">Told of each directory passed by, and why.</param>
    /// <exception cref="IOException"><paramref name="path"/> could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read <paramref name="path"/>.</exception>
    IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread);

    /// <summary>
    /// Every file under <paramref name="path"/>, recursively, with when it was last written, as
    /// <see cref="EnumerateFiles(string, bool)"/> walks: never through a directory link, and a link dated as itself.
    /// A file removed while the walk runs never fails it: on Windows, whose listing carries each file's
    /// time, it is given as the listing saw it; on Linux and macOS, where its time is asked of the file
    /// itself, it is left out, as a directory removed then is.
    /// </summary>
    /// <param name="path">The directory to walk.</param>
    /// <exception cref="IOException">A directory under it, or the date of a file still in it, could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read a directory under it, or a file's date.</exception>
    /// <remarks>
    /// One walk for both, where asking each file its date afterwards would stat every file twice: a
    /// build directory can hold a hundred thousand of them, and it is walked at the end of every build.
    /// </remarks>
    IEnumerable<WrittenFile> EnumerateWrittenFiles(string path);

    /// <summary>
    /// What stands directly in <paramref name="path"/>, by one listing of it: each file as <see cref="EnumerateWrittenFiles"/> gives it, and
    /// each directory that is no link - one level of that walk, for a walk that parts its work or passes by what it walked already.
    /// </summary>
    /// <param name="path">The directory to list.</param>
    /// <exception cref="IOException">It, or the date of a file still in it, could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, or a file's date.</exception>
    (IReadOnlyList<WrittenFile> Files, IReadOnlyList<string> Directories) ListWritten(string path);

    /// <summary>
    /// The directory links and junctions anywhere under <paramref name="path"/>: exactly the
    /// directories a recursive <see cref="EnumerateFiles(string, bool)"/> does not walk.
    /// </summary>
    /// <param name="path">The directory to look under.</param>
    IEnumerable<string> EnumerateDirectoryLinks(string path);

    /// <summary>
    /// Removes every directory junction anywhere under <paramref name="path"/>, each as the link it is, never what
    /// it leads to: git for Windows leaves a junction when it removes the tree around it, and the runtime's
    /// recursive delete reports one as refused. Symbolic links are left, as are directories reached only through a
    /// link. Nothing on Linux and macOS, which have no junctions, and nothing where the directory is not there or is
    /// itself a link.
    /// </summary>
    /// <param name="path">The directory to look under.</param>
    /// <returns>The junctions removed, in the order they were.</returns>
    /// <exception cref="JunctionRemovalException">
    /// One could not be removed, or is a volume mounted on a directory, which is never unmounted; it names those
    /// removed before it.
    /// </exception>
    /// <exception cref="IOException">A directory under it could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read a directory under it.</exception>
    IReadOnlyList<string> RemoveJunctions(string path);

    /// <summary>
    /// What another program holds under <paramref name="path"/>, itself included, so that Windows would not delete
    /// it: a directory that is a process's current directory, a file or directory open without sharing its
    /// deletion, and a file a program is running from. Each entry is opened as a deletion opens it and let go at
    /// once, and nothing is changed; a link is asked about as itself and never walked. Empty on Linux and macOS,
    /// where none of these stops a deletion, and empty where the directory is not there.
    /// </summary>
    /// <param name="path">The directory to look through.</param>
    /// <param name="cancellationToken">Stops the looking, between one entry and the next.</param>
    /// <exception cref="IOException">A directory under it could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read a directory under it.</exception>
    IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every link in <paramref name="path"/>, to a file or a directory, and every directory that is no link, each whole and with whether it is a link,
    /// told by the listing alone. None where the directory is gone; one this process may not list is raised, never passed over, for a file in it can still be opened by its name.
    /// </summary>
    /// <param name="path">The directory, whole.</param>
    /// <exception cref="IOException">It could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    IReadOnlyList<(string Entry, bool Link)> LinksAndDirectories(string path)
        => [.. EnumerateNames(path).Select(name => Path.Combine(path, name)).Select(entry => (Entry: entry, Kind: KindOf(entry)))
            .Where(entry => entry.Kind is PathKind.Link or PathKind.Directory).Select(entry => (entry.Entry, entry.Kind == PathKind.Link))];

    /// <summary>
    /// What a walk after repositories meets in <paramref name="path"/>, each whole and told by the listing alone: every entry named
    /// <c>.git</c> - a file, a directory or a link - and every directory that is no link. None where it is gone, or this process may
    /// not list it.
    /// </summary>
    /// <param name="path">The directory, whole.</param>
    IReadOnlyList<string> GitEntriesAndDirectories(string path)
        => [.. EnumerateNames(path).Select(name => Path.Combine(path, name)).Where(entry => GitFile.Names(entry) || KindOf(entry) == PathKind.Directory)];

    /// <summary>Enumerates immediate subdirectories of <paramref name="path"/>.</summary>
    IEnumerable<string> EnumerateDirectories(string path);

    /// <summary>The name of every entry of <paramref name="path"/>, by its listing alone: none is looked at, a link's end among them.</summary>
    /// <param name="path">The directory.</param>
    /// <exception cref="IOException">It could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    IEnumerable<string> EnumerateNames(string path)
        => EnumerateFiles(path, recursive: false).Concat(EnumerateDirectories(path)).Select(entry => Path.GetFileName(entry)!);

    /// <summary>
    /// Opens a file for reading its bytes: the one way a file is read, a whole one included (<see cref="WholeFiles"/>).
    /// Streamed rather than read whole, because a tree sync hashes every file in a repository and holding one in memory
    /// per file bounds nothing, and a record read straight from it is never held as a text besides. A file being deleted,
    /// or in a directory that is, is not found, on every system; on Windows one that a link leads to is denied for as long as it is.
    /// </summary>
    /// <param name="path">The file to open.</param>
    Stream OpenRead(string path);

    /// <summary>
    /// Where the file <paramref name="opened"/> is open on stands, as the system names the open file itself: its whole path,
    /// every link on its way followed as they stood when it was opened - whatever was put in place of the file, or of a
    /// directory above it, after its path was looked at. The one way a caller that decided a path before opening it decides
    /// again what it holds, before a byte passes. The name is taken only once it is walked back by name, a directory at a
    /// time and no link followed but a folder a volume is mounted in, followed into that volume as the system follows it, to
    /// that very file (<see cref="HeldDirectory.Named"/>): one cut short - as macOS names a path deeper than it keeps by its
    /// last names alone - or that leads elsewhere, to nothing, or through any other link, is refused, naming why; so is one
    /// for a file removed since its open, and one on a volume that cannot tell a file from every other. What tells the file
    /// from every other is read by the stream's own handle, of no right of it (<see cref="IHeldNative.IdentityOf"/>), so the
    /// stream <see cref="WriteAtomic"/> hands its writer, open to write alone, is told as one open to read is; where the
    /// system will not tell it, it is refused.
    /// </summary>
    /// <param name="opened">A stream this file system opened on a file: one <see cref="OpenRead"/> gave, or the one <see cref="WriteAtomic"/> hands its writer.</param>
    /// <exception cref="IOException">The system would not name it, named no file, or the name it gives does not lead to it, or whether it does cannot be told.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not tell it from every other.</exception>
    /// <exception cref="NotSupportedException">The stream is open on no file this file system opened.</exception>
    string FinalPathOf(Stream opened);

    /// <summary>
    /// Where the directory or the file at <paramref name="path"/> stands, as the system names it opened, without reading it -
    /// the form <see cref="FinalPathOf"/> names an open file in: every link followed, on Windows and macOS by what it opens,
    /// whichever of the spellings the system takes for a name it is asked by - another letter case and, on Windows, a
    /// short name, a substituted drive, and a mapped one named by its share. Linux takes a name as it is. The one way a
    /// place an open file is named by is held to one spelled otherwise. The name is checked as <see cref="FinalPathOf"/>
    /// checks one, and refused where it does not lead to what was opened. A path that is no whole one on this system is never
    /// opened: the system would read it against whatever directory is current - on Windows a drive's letter and colon alone
    /// as the directory current on that drive - so it is refused, naming it, as a defect of whoever spelt it. One this process
    /// may not open is named on macOS by the system's <c>realpath</c>, which opens nothing, as on Linux; nothing past one is.
    /// </summary>
    /// <param name="path">The directory or the file, whole on this system.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is no whole path on this system, so nothing is opened.</exception>
    /// <exception cref="FileNotFoundException">
    /// Where it is opened (Windows, macOS), the system says nothing is there to open: no entry by a name on its way, or a link
    /// on it that leads where nothing is - each system raising this or a <see cref="DirectoryNotFoundException"/> as the
    /// runtime's own file calls do.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Where it is opened, the system says a name on its way that would be a directory is none there: missing, or a file.
    /// </exception>
    /// <exception cref="IOException">
    /// It is there and could not be opened, the system would not name it, or the name it gives does not lead to it, or whether
    /// it does cannot be told.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it, nor, on macOS, pass a directory on its way.</exception>
    string FinalPathAt(string path);

    /// <summary>
    /// Where the directory or the file at <paramref name="path"/> stands as the system opens it by that whole path, to read
    /// nothing of it - every link followed as the system follows it, and on Windows past a folder on the way this process may
    /// not open, which the system passes where the account may bypass traverse checking, as it passes one to start a program
    /// found there - by the name the system gives what it opened, never walked back by name as <see cref="FinalPathAt"/>
    /// takes one, which such a folder would stop: what a place a walk of links could not see past is read as where the
    /// system itself would open it. Null where the system opens nothing there: nothing is at it, or a directory on its way is
    /// none. One this process may not open is there, and where it stands cannot be told: raised, never answered as nothing
    /// there.
    /// </summary>
    /// <param name="path">The directory or the file, whole on this system.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is no whole path on this system, so nothing is opened.</exception>
    /// <exception cref="IOException">It is there and could not be opened, or the system would not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    string? OpensAt(string path);

    /// <summary>
    /// The program's file an app execution alias of Windows at <paramref name="path"/> starts, as the alias names it: the entry
    /// a program of the Store, or of Python's install manager, is started by. It is no link - <see cref="IsLink"/>,
    /// <see cref="FinalPathAt"/> and <see cref="OpensAt"/> each take it for the entry it is, for the system opens nothing through
    /// it - so whoever asks what is started there asks this too. Null where no alias is there, and on every other system.
    /// </summary>
    /// <param name="path">The entry, whole on this system.</param>
    /// <exception cref="IOException">One is there and what it starts could not be read: said with what to do of it.</exception>
    string? AliasTargetOf(string path);

    /// <summary>
    /// Holds <paramref name="directory"/> open by its handle, reached from <paramref name="anchor"/> with no link below it
    /// (<see cref="HeldDirectory"/>): the one way the tool opens, makes, removes or renames anything in a place an isolated
    /// process writes, each relative to a directory held, so a link put on the way - or swapped in while it acts - reaches
    /// nothing.
    /// </summary>
    /// <param name="anchor">The place's root, absolute, taken as it is: a writable root of the isolation, or a place above every one.</param>
    /// <param name="directory">The directory, absolute: the anchor or below it.</param>
    /// <param name="make">Whether a directory missing on the way is made.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it; <paramref name="directory"/> where none is given.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the directory.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there, and was not to be made, or a file stands there.</exception>
    /// <exception cref="IOException">A directory could not be opened or made.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open or make one.</exception>
    HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null);

    /// <summary>
    /// Opens a file of lines that only grows, made where it is not there: read back from any place and cut to a length
    /// while its writer recovers it, and appended to with each write on the disk before the next is taken. Others may
    /// read it while it is open, and no one else may write it, on every system: a second writer, in this process or
    /// another, is refused before it reads or cuts a byte, by a claim the writer holds on <c>&lt;file&gt;.lock</c> beside
    /// it, which is left in place.
    /// </summary>
    /// <param name="path">The file, its directory already there.</param>
    /// <returns>The file, open for its one writer.</returns>
    /// <exception cref="AppendFileHeldException">Another writer holds it.</exception>
    /// <exception cref="IOException">Its claim could not be taken, or it could not be opened, for any other reason.</exception>
    /// <exception cref="UnauthorizedAccessException">Its claim is the caller's, and this process may not write the file itself.</exception>
    IAppendFile OpenForAppend(string path);

    /// <summary>
    /// Opens a file of lines that only grows as <see cref="OpenForAppend"/> does, only where it is there: where it is not,
    /// that is raised and nothing is made - neither the file nor its writer's claim - so a writer whose record names lines of
    /// it never makes one in its place. A path this process may not look at, or one past a place that cannot be told, is
    /// raised as what it is, never as a file that is not there.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The file, open for its one writer.</returns>
    /// <exception cref="FileNotFoundException">The file is not there; nothing was made.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on its way is not there; nothing was made.</exception>
    /// <exception cref="AppendFileHeldException">Another writer holds it.</exception>
    /// <exception cref="IOException">Its claim could not be taken, or it could not be opened, for any other reason.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it, or write it.</exception>
    IAppendFile OpenExistingForAppend(string path);

    /// <summary>
    /// Opens a file to be written from its start as it is made, never renamed into place: made where it is not there, its
    /// bytes gone where it is. What is flushed is in the file at once, and anyone may read it - or write it - while it is
    /// open, so a log another process reads while its phase hangs shows what was written up to then. The way a file is
    /// written that is read as it grows; one written whole is written by <see cref="WriteAtomic"/>, and one that is
    /// recovered and appended to by <see cref="OpenForAppend"/>.
    /// </summary>
    /// <param name="path">The file, its directory already there.</param>
    /// <returns>The file, open to write; its position is where the next byte goes.</returns>
    /// <exception cref="IOException">It could not be made or opened.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    Stream OpenToWrite(string path);

    /// <summary>
    /// Makes <paramref name="path"/> holding <paramref name="contents"/>, born whole, only where nothing stands there: the
    /// contents written into its temporary beside it first (<paramref name="making"/>), then put in place by one
    /// step no other process takes beside it - of this system or of another that reaches the same disk: Windows' rename that
    /// never replaces; elsewhere a second name made for it (<c>link</c>), which WSL's mount of a Windows drive hands Windows
    /// as that one step, and where the file system keeps no second name for a file, a rename that never replaces
    /// (<c>renameat2</c>'s <c>RENAME_NOREPLACE</c> on Linux, <c>renamex_np</c>'s <c>RENAME_EXCL</c> on macOS) - so no process
    /// ever finds it part-made, and one whose maker was killed names that maker whole. Only where the file system takes
    /// neither - exFAT or FAT under a kernel or a C library with no such rename - is it made in place by an exclusive
    /// create, the one such step left, and part-made until its contents are written. Kept open and sharing nothing, and
    /// removed when it is closed - the very file it holds alone, never one put at its name since another removed it there,
    /// which is left, and no failure, the answer saying so once it is disposed (<see cref="FileMade.AnotherStands"/>) off
    /// Windows. There the system removes it by its handle, its place not looked at, so the answer never says so - and even
    /// where its holder is killed, as its temporary is where the holder is killed before it is in place. The one way a claim both systems of a machine honour is taken
    /// (<see cref="Execution.SystemsClaim"/>).
    /// </summary>
    /// <remarks>
    /// The temporary is named by the caller, and nothing may stand at its name: one standing there is refused and never
    /// removed, whoever left it - whether its maker has ended, and so whether it may go, only the caller can know, holding
    /// what keeps every other maker of that name off (<see cref="Execution.SystemsClaim"/>, under its system's mutex of the
    /// path).
    /// <para>
    /// Held alone from before it is written until it is closed, in a way every other open of this system is told by
    /// (<see cref="RemoveUnheld"/>): on Windows by the open itself, which shares nothing of it; elsewhere by the system's lock
    /// of the file, taken as it is made. Where its file system keeps no such lock, or may not tell it at the place the file was
    /// put by a second name - a mount that numbers files by their names keeps a lock of each - it is made all the same, and
    /// never holds <paramref name="held"/>: that is written over <paramref name="contents"/>, as many bytes, in one write that
    /// asks no room of the disk, only once the hold is known to be told there. So a file that says so says it truly.
    /// </para>
    /// </remarks>
    /// <param name="path">The file, its directory already there.</param>
    /// <param name="contents">What it holds from the moment it stands.</param>
    /// <param name="making">Its temporary, in the directory of <paramref name="path"/>, nothing standing there.</param>
    /// <param name="held">What it holds instead, as long, wherever every other open of this system is told that it is held; <see langword="null"/> for <paramref name="contents"/> there as well.</param>
    /// <returns>The file, open, removed when disposed.</returns>
    /// <exception cref="FileStandsException">Something stands at the path already: nothing was made there, and nothing left beside it.</exception>
    /// <exception cref="IOException">
    /// Something stands at <paramref name="making"/>, left as it stands, or it could not be made for any other reason - one
    /// that stood at its second name when a step after it failed, its temporary's removal among them, taken back from there
    /// first.
    /// </exception>
    /// <exception cref="Results.HarnessException">
    /// A step after the file stood at its second name failed, and so did its take-back from there: the file is left at the
    /// path naming its live maker, and both failures are raised together (<see cref="Results.EachPart.Met"/>), in the code
    /// of a file failure the harness met, the take-back's naming the file left - its caller removes it as its own
    /// (<see cref="Execution.SystemsClaim"/>). So where it is made in place and its make fails, and then its removal: left
    /// part-made where its writing failed, as the words say, which nobody can read whose it is, so it is removed by hand; or
    /// naming its maker, as they say then, where it was written whole and only asking for it to be on the disk failed, which
    /// its caller removes as its own.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not make it, or remove its temporary once it stands: taken back from the path alike.</exception>
    FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null);

    /// <summary>
    /// Removes the file at <paramref name="path"/> where no open holds it alone (<see cref="CreateNew"/>) and it is the one
    /// <paramref name="itIs"/> says of what it holds: the very file that was read, never one put at its name since. Its hold is
    /// taken first, never waited for, and kept until it is gone - so of two that ask at once one alone removes it, and no
    /// file is made at its name while it stands there.
    /// </summary>
    /// <param name="path">The file, whose maker held it alone (<see cref="CreateNew"/>).</param>
    /// <param name="itIs">Whether what the file holds is the one to remove, asked once its hold is taken: never of a file another open holds.</param>
    /// <returns>What it came to: the file gone; held; another, or none; or why nothing here can tell.</returns>
    /// <exception cref="IOException">The file, held by nothing and the one asked for, could not be removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove it.</exception>
    UnheldRemoval RemoveUnheld(string path, Func<byte[], bool> itIs);

    /// <summary>
    /// The identifier the file system <paramref name="path"/> lies on gives itself (<c>statfs</c>'s <c>f_fsid</c>), as sixteen
    /// hexadecimal digits of its eight bytes: what every process reading that file system reads alike, whatever started it.
    /// On ext4 it is made of the file system's own UUID, so it stays through every restart and every order its disk is
    /// attached in, and a file system made anew - a WSL distribution installed, or imported from an archive - has its own;
    /// a byte copy of a disk carries the one it was copied from. Asked on Linux alone (<see cref="Execution.SystemIdentity"/>),
    /// whose 64-bit <c>struct statfs</c> it reads.
    /// </summary>
    /// <param name="path">A path on the file system, whole.</param>
    /// <returns>The identifier, lower-case.</returns>
    /// <exception cref="IOException">The system would not say it; the message holds the system's own words of why.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="PlatformNotSupportedException">Asked on a system other than 64-bit Linux.</exception>
    string FileSystemIdOf(string path);

    /// <summary>
    /// When <paramref name="path"/> was last written, in UTC.
    /// </summary>
    /// <param name="path">The file to ask about.</param>
    /// <exception cref="FileNotFoundException">Nothing, or a directory, is at the path.</exception>
    /// <exception cref="IOException">The path could not be looked up, whether or not a file is there.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look the path up, whether or not a file is there.</exception>
    /// <remarks>
    /// Behind the seam with everything else, and it raises rather than answering with a sentinel:
    /// the runtime returns the year 1601 for a path that is not there, and a caller comparing that
    /// against a build output concludes the file is older than everything and stops looking.
    /// <para>
    /// A link is dated as itself, when it was made, and never as what it points at, on every
    /// platform: a link a build made to a file in the source tree was written when the build made
    /// it, and the source file's own date is not one the build wrote. So it is a file here whatever
    /// it leads to, or whether that is there; Windows alone has links that are directories.
    /// </para>
    /// </remarks>
    DateTime LastWriteTimeUtc(string path);

    /// <summary>When the directory at <paramref name="path"/> last had something put in it, taken out of it or renamed there, in UTC.</summary>
    /// <param name="path">The directory.</param>
    /// <exception cref="DirectoryNotFoundException">Nothing, or a file, is at the path.</exception>
    /// <exception cref="IOException">The path could not be looked up, whether or not a directory is there.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look the path up, whether or not a directory is there.</exception>
    /// <remarks>Raised and dated as <see cref="LastWriteTimeUtc"/> is, and for the same reasons.</remarks>
    DateTime DirectoryLastWriteTimeUtc(string path);

    /// <summary>
    /// How the file at <paramref name="path"/> stands now - its length, and when it was last written and created - read
    /// in one look (<see cref="FileStanding.Of"/>); <see langword="null"/> where no file is there.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <exception cref="IOException">It could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    FileStanding? StandingOf(string path);

    /// <summary>When the file at <paramref name="path"/> was created, in UTC.</summary>
    /// <param name="path">The file.</param>
    /// <exception cref="FileNotFoundException">Nothing is there, or what is there is a directory.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look the path up, whether or not a file is there.</exception>
    /// <remarks>Raised and dated as <see cref="LastWriteTimeUtc"/> is, and for the same reasons.</remarks>
    DateTime CreationTimeUtc(string path);

    /// <summary>Dates the file at <paramref name="path"/> as last written at <paramref name="writtenUtc"/>.</summary>
    /// <param name="path">The file to date.</param>
    /// <param name="writtenUtc">When it is to read as last written, in UTC.</param>
    /// <exception cref="FileNotFoundException">Nothing, or a directory, is at the path.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not date the file.</exception>
    /// <remarks>
    /// For a file whose bytes the harness itself just wrote into a tree it builds, so that an incremental build, which
    /// orders timestamps, cannot read the file as older than an object built from what it held before: a mutation
    /// sweep writes a site and puts it back within seconds - inside the resolution some file systems date a file to,
    /// and on a machine whose clock steps - and each write is dated past everything the build made. Only a file:
    /// nothing here dates a directory, and a directory's date is no file's.
    /// </remarks>
    void SetLastWriteTimeUtc(string path, DateTime writtenUtc);

    /// <summary>
    /// Writes bytes to a sibling temporary file and renames it over the target, so a reader never
    /// observes a half-written file and an interruption never truncates one; a file it replaces keeps
    /// its mode. Whatever ends the write before its file is in place - a failure, a stop, a defect - leaves the target as
    /// it was and the temporary file gone, one that cannot be removed said beside why the write ended, never in its place
    /// (<see cref="TemporaryBeside.TakeBack"/>).
    /// </summary>
    /// <param name="path">The file to write, its directory made where it is not there.</param>
    /// <param name="contents">The bytes to write.</param>
    /// <param name="cancellationToken">
    /// Ends the put in place where it waits on another program that holds the file or its temporary, as
    /// <see cref="WriteAtomic"/>'s stop does: never the write itself, nor the first put, which are made whatever stop was asked.
    /// </param>
    /// <exception cref="Results.StoppedLeavingException">
    /// It was stopped as its put waited on a holder: the target as it was, nothing put there, and what it waited on, said
    /// (<see cref="Results.StoppedLeavingException.Undone"/>); and its temporary file, where it could not be removed
    /// (<see cref="Results.StoppedLeavingException.Left"/>).
    /// </exception>
    /// <exception cref="TemporaryLeftException">It failed, and its temporary file could not be removed: the failure within, as it came.</exception>
    /// <remarks>
    /// A file whose content is unchanged is never rewritten by a caller, so its modification time
    /// does not move: an incremental build decides what is stale by ordering timestamps, and a sync
    /// that touched every file would either rebuild everything or, worse, leave a source looking
    /// older than the object built from it.
    /// </remarks>
    Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a file through <paramref name="write"/>, which is given a sibling temporary file to write, and renames
    /// that over the target once it returns (<see cref="ReplaceFileAsync"/>), so a reader never observes a half-written file, a
    /// crash never truncates one, and one who is reading the old file goes on reading it. The way a file is written whole
    /// from what is made as it is written - a record, a text (<see cref="WholeFiles"/>); bytes already in hand are written
    /// by <see cref="WriteAllBytesAtomicAsync"/>. Whatever ends the write before its file is in place - what
    /// <paramref name="write"/> raises of its own, a failure, a stop, a defect - leaves the target as it was and the
    /// temporary file gone, one that cannot be removed said beside why the write ended, never in its place
    /// (<see cref="TemporaryBeside.TakeBack"/>): a file failure's ending read back through <see cref="TemporaryBeside.Ending"/>,
    /// a stop raised as the stop it is, and a refusal or a defect - what <paramref name="write"/> raised of its own among
    /// them - with its temporary left, as the second failure beside it (<see cref="Results.KnownCauses.BesideFailure"/>);
    /// a file it replaces keeps its mode. Its bytes are the system's when it returns, and on the disk when the system puts
    /// them there, unless <paramref name="write"/> puts them there itself (<see cref="PutOnDisk"/>).
    /// </summary>
    /// <param name="path">The file to write, its directory made where it is not there.</param>
    /// <param name="write">Writes the file's bytes, a little at a time, so a large record is never held whole.</param>
    /// <param name="cancellationToken">
    /// The stop of the work the file is written for, which ends the put in place where it waits on another program that
    /// holds the file or its temporary, as <see cref="ReplaceFileAsync"/>'s wait ends - and nothing else: the file is
    /// written, and its first put in place made, whatever stop was asked before, so a record of what already happened is
    /// never dropped by a stop. Where the stop ends that wait, the target is as it was, the stop says so and what it waited
    /// on (<see cref="Results.StoppedLeavingException.Undone"/>), and the temporary is taken back or, where it cannot be,
    /// carried by the stop too (<see cref="Results.StoppedLeavingException.Left"/>). Required of every caller, so none
    /// leaves a wait it could have ended unstoppable: <see cref="CancellationToken.None"/> where no stop reaches the writer,
    /// or where what is written must stand whatever stop came. <paramref name="write"/> asks its own stop where it may end
    /// on one.
    /// </param>
    /// <exception cref="Results.StoppedLeavingException">
    /// <paramref name="cancellationToken"/> ended the put's wait on a holder: the target as it was and what it waited on said,
    /// and its temporary file, where it could not be removed.
    /// </exception>
    /// <exception cref="TemporaryLeftException">A file failure ended it, and its temporary file could not be removed: the failure within, as it came.</exception>
    void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a file whole, as <see cref="WriteAtomic"/> does, into its directory as it stands: never making it, so a
    /// directory another process removed stays removed, and the write fails - a record written into a place another
    /// process owns the end of, which a writer that comes too late must never bring back.
    /// </summary>
    /// <param name="path">The file to write, in a directory that is there.</param>
    /// <param name="write">Writes the file's bytes, a little at a time, so a large record is never held whole.</param>
    /// <param name="cancellationToken">The stop of the work the file is written for, as <see cref="WriteAtomic"/> takes it.</param>
    /// <exception cref="DirectoryNotFoundException">Its directory is not there, or was removed as the file was written.</exception>
    /// <exception cref="FileNotFoundException">Its directory was removed as the file was written.</exception>
    /// <exception cref="Results.StoppedLeavingException"><paramref name="cancellationToken"/> ended the put's wait on a holder, as <see cref="WriteAtomic"/>'s does.</exception>
    void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a file whole, as <see cref="WriteAtomic"/> does, over what its writer looked at and nothing else:
    /// <paramref name="stands"/> is asked right before each try of its put in place, the ones after a wait on a holder among
    /// them, for what a holder does with the file it holds may be to save it.
    /// </summary>
    /// <param name="path">The file to write.</param>
    /// <param name="write">Writes the file's bytes, a little at a time, so a large record is never held whole.</param>
    /// <param name="stands">Whether what is at <paramref name="path"/> is still what the writer looked at. What it raises is read as the put's own failure.</param>
    /// <param name="cancellationToken">The stop of the work the file is written for, as <see cref="WriteAtomic"/> takes it.</param>
    /// <returns>Whether the file was put in place: false where something else stands there, left as it is.</returns>
    /// <exception cref="Results.StoppedLeavingException"><paramref name="cancellationToken"/> ended the put's wait on a holder, as <see cref="WriteAtomic"/>'s does.</exception>
    bool WriteAtomicOver(string path, Action<Stream> write, Func<bool> stands, CancellationToken cancellationToken);

    /// <summary>
    /// Puts everything written to <paramref name="written"/> on the disk, asked by the writer of a file that is to stand where
    /// the only other copy of what it holds stood, before it is moved there (<see cref="WriteAtomic"/>): a file is in its new
    /// place by name before its bytes are on the disk, so a power loss soon after leaves it there without them.
    /// </summary>
    /// <param name="written">The stream <see cref="WriteAtomic"/> or <see cref="WriteAtomicIntoExisting"/> hands its writer, still the writer's.</param>
    /// <exception cref="IOException">It could not be put on the disk.</exception>
    /// <exception cref="NotSupportedException">The stream is open on no file this file system opened.</exception>
    void PutOnDisk(Stream written);

    /// <summary>
    /// Restricts a file to the current user: mode 0600 on Unix, which SSH requires of
    /// a private key, and an owner-only access list on Windows, with inherited
    /// permissions removed.
    /// </summary>
    void ProtectSecretFile(string path);
}
