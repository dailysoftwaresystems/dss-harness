namespace DssHarness.Core.FileSystem;

/// <summary>
/// File system access. A seam rather than a full abstraction: services that do
/// real file work are tested against real temporary directories, while services
/// that merely consult the file system are tested with a substitute.
/// </summary>
public interface IFileSystem
{
    /// <summary>Whether a file exists at <paramref name="path"/>.</summary>
    bool FileExists(string path);

    /// <summary>Whether a directory exists at <paramref name="path"/>.</summary>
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
    /// <paramref name="path"/> as an absolute path with every symbolic link and junction along it
    /// followed, the form git reports paths in. The part of the path that does not exist is kept
    /// as spelled.
    /// </summary>
    /// <exception cref="IOException">A link could not be read.</exception>
    /// <exception cref="LinkCycleException">The links form a cycle.</exception>
    string ResolveLinks(string path);

    /// <summary>
    /// As <see cref="ResolveLinks(string)"/>, by the same one walk, telling <paramref name="followed"/> each link it follows
    /// on the way, once, as it ends following it: by where the link is, with no link on the way to it, and where it leads,
    /// every link after it followed too - a link its target leads through, and one on the way of what it says, before it,
    /// and the path's own link, where it ends at one, last. A link whose following ends in a hidden place is not told.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="followed">Told each link followed, and where it leads.</param>
    /// <exception cref="IOException">A link could not be read.</exception>
    /// <exception cref="LinkCycleException">The links form a cycle.</exception>
    string ResolveLinks(string path, Action<string, string> followed);

    /// <summary>Creates a directory and any missing parents. No-op when it exists.</summary>
    void CreateDirectory(string path);

    /// <summary>Deletes a file, one git or anyone else marked read only included. No-op when it is already absent.</summary>
    void DeleteFile(string path);

    /// <summary>
    /// The directory this user's temporary files go to, as the system names it: where a copy of a moment's own is made
    /// (<see cref="CopyToTemporaryFile(string)"/>) and a scratch of one use's own (<see cref="ScratchDirectory"/>), where its
    /// user names no other directory for it.
    /// </summary>
    string TemporaryDirectory { get; }

    /// <summary>Copies a file to a new file in the temporary directory, and returns the copy's path: the file opened as
    /// <see cref="OpenRead"/> opens one, so a pipe put at its path is never waited on, then copied from what was opened
    /// (<see cref="CopyToTemporaryFile(Stream)"/>).
    /// </summary>
    /// <param name="path">The file to copy.</param>
    string CopyToTemporaryFile(string path);

    /// <summary>
    /// Copies what <paramref name="opened"/> is open on to a new file in the temporary directory, as
    /// <see cref="CopyFile(Stream, string, bool)"/> copies it, and returns the copy's path; nothing of a copy that failed part
    /// way is left behind.
    /// </summary>
    /// <param name="opened">A file this file system opened to read (<see cref="OpenRead"/>), copied from where it is read.</param>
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
    /// stays one - its attributes on Windows - a file marked read only stays so - and when it was last written.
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
    /// own rename is used only where a volume cannot. Windows refusing for a moment, while another process holds the
    /// destination without sharing its deletion, is tried again a few times before it is reported.
    /// </summary>
    /// <param name="source">A file written beside the destination, on the same volume.</param>
    /// <param name="destination">The file it replaces, or where it goes.</param>
    void ReplaceFile(string source, string destination);

    /// <summary>
    /// Deletes a directory and everything under it, including files git has marked
    /// read only, and never anything a link or junction under it leads to, nor anything on a volume mounted on a directory
    /// in it, which is refused and never unmounted, on every system (<see cref="HeldDirectory.IsMountedOn"/>). No-op when
    /// absent.
    /// </summary>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it, or on a directory in it; what was removed before stays removed.</exception>
    /// <exception cref="IOException">An entry could not be removed; what was removed before it stays removed.</exception>
    void DeleteDirectory(string path);

    /// <summary>
    /// Deletes everything in the directory at <paramref name="path"/> but the entries <paramref name="keeping"/> names,
    /// each as <see cref="DeleteDirectory"/> deletes it - however far past 260 characters a path below it runs, the files
    /// marked read only among it, and a link or junction removed as itself, never what it leads to - and leaves the
    /// directory, and those entries, standing: so whatever is to go last of it can be, once the rest is gone. No-op when
    /// absent.
    /// </summary>
    /// <param name="path">The directory; one that is itself a link is refused, and nothing it leads to removed.</param>
    /// <param name="keeping">The names of the entries directly in it that stay, as they are spelt there.</param>
    /// <param name="cancellationToken">Stops the removal between one entry and the next, at any depth.</param>
    /// <exception cref="JunctionRemovalException">
    /// A volume is mounted on a directory in it, on any system - on Linux a bind mount of a directory on the same volume
    /// among them (<see cref="HeldDirectory.IsMountedOn"/>) - which is never gone into nor unmounted; what was removed before
    /// stays removed.
    /// </exception>
    /// <exception cref="IOException">
    /// An entry could not be removed, or the directory is a link (<see cref="LinkOnTheWayException"/>); what was removed
    /// before stays removed.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove an entry; what was removed before stays removed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped; what was removed before stays removed.</exception>
    void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the directory at <paramref name="source"/> to <paramref name="destination"/>, on the same
    /// volume: a rename, which writes no file's contents and so needs no room the volume does not have.
    /// </summary>
    /// <param name="source">The directory to move.</param>
    /// <param name="destination">Where it goes, which must not exist.</param>
    void MoveDirectory(string source, string destination);

    /// <summary>
    /// Whether <paramref name="path"/> is itself a link or a junction, whatever the directories above it are;
    /// false where nothing is there.
    /// </summary>
    /// <param name="path">The path to look at.</param>
    bool IsLink(string path);

    /// <summary>
    /// Whether what is at <paramref name="path"/> itself is kept from the work the tool acts for
    /// (<see cref="Agents.Isolation.IsolatedFiles"/>), so that nothing is there, and nothing that happens to it is a change:
    /// what nothing else here tells from a path where nothing is. Nothing is, of the machine's own file system.
    /// </summary>
    /// <param name="path">The path, whose own name is all that is looked at where it is a link.</param>
    bool IsHidden(string path);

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

    /// <summary>
    /// How many bytes the files under <paramref name="path"/> hold: each link counted as itself, and none
    /// walked, and a directory this user cannot read counted as nothing. Zero where it does not exist.
    /// </summary>
    /// <param name="path">The directory to measure.</param>
    long DirectorySize(string path);

    /// <summary>
    /// The room on the filesystem <paramref name="path"/> is on - or would be on, measured at the nearest
    /// directory on the way up to it that exists, as for a copy not made yet.
    /// </summary>
    /// <param name="path">The path to measure the filesystem of.</param>
    /// <exception cref="IOException">The filesystem could not be asked.</exception>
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

    /// <summary>Enumerates immediate subdirectories of <paramref name="path"/>.</summary>
    IEnumerable<string> EnumerateDirectories(string path);

    /// <summary>
    /// Opens a file for reading its bytes: the one way a file is read, a whole one included (<see cref="WholeFiles"/>).
    /// Streamed rather than read whole, because a tree sync hashes every file in a repository and holding one in memory
    /// per file bounds nothing, and a record read straight from it is never held as a text besides.
    /// </summary>
    /// <param name="path">The file to open.</param>
    Stream OpenRead(string path);

    /// <summary>
    /// Where the file <paramref name="opened"/> is open on stands, as the system names the open file itself: its whole path,
    /// every link on its way followed as they stood when it was opened - whatever was put in place of the file, or of a
    /// directory above it, after its path was looked at. The one way a caller that decided a path before opening it decides
    /// again what it holds, before a byte passes. A file the system marks as removed since its open is named where it was
    /// opened, the mark taken off.
    /// </summary>
    /// <param name="opened">A stream this file system opened on a file: one <see cref="OpenRead"/> gave, or the one <see cref="WriteAtomic"/> hands its writer.</param>
    /// <exception cref="IOException">The system would not name it, or named no file.</exception>
    /// <exception cref="NotSupportedException">The stream is open on no file this file system opened.</exception>
    string FinalPathOf(Stream opened);

    /// <summary>
    /// Where the directory or the file at <paramref name="path"/> stands, as the system names it opened, without reading it -
    /// the form <see cref="FinalPathOf"/> names an open file in: every link followed, on Windows and macOS by what it opens,
    /// whichever of the spellings the system takes for a name it is asked by - another letter case and, on Windows, a
    /// short name, a substituted drive, and a mapped one named by its share. Linux takes a name as it is. The one way a
    /// place an open file is named by is held to one spelled otherwise.
    /// </summary>
    /// <param name="path">The directory or the file, absolute.</param>
    /// <exception cref="IOException">It could not be opened, or the system would not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    string FinalPathAt(string path);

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
    /// <exception cref="IOException">It could not be opened for any other reason.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    IAppendFile OpenForAppend(string path);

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
    /// its mode.
    /// </summary>
    /// <param name="path">The file to write, its directory made where it is not there.</param>
    /// <param name="contents">The bytes to write.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <remarks>
    /// A file whose content is unchanged is never rewritten by a caller, so its modification time
    /// does not move: an incremental build decides what is stale by ordering timestamps, and a sync
    /// that touched every file would either rebuild everything or, worse, leave a source looking
    /// older than the object built from it.
    /// </remarks>
    Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a file through <paramref name="write"/>, which is given a sibling temporary file to write, and renames
    /// that over the target once it returns (<see cref="ReplaceFile"/>), so a reader never observes a half-written file, a
    /// crash never truncates one, and one who is reading the old file goes on reading it. The way a file is written whole
    /// from what is made as it is written - a record, a text (<see cref="WholeFiles"/>); bytes already in hand are written
    /// by <see cref="WriteAllBytesAtomicAsync"/>. What <paramref name="write"/> raises leaves the target as it was and the
    /// temporary file gone; a file it replaces keeps its mode.
    /// </summary>
    /// <param name="path">The file to write, its directory made where it is not there.</param>
    /// <param name="write">Writes the file's bytes, a little at a time, so a large record is never held whole.</param>
    void WriteAtomic(string path, Action<Stream> write);

    /// <summary>
    /// Restricts a file to the current user: mode 0600 on Unix, which SSH requires of
    /// a private key, and an owner-only access list on Windows, with inherited
    /// permissions removed.
    /// </summary>
    void ProtectSecretFile(string path);
}
