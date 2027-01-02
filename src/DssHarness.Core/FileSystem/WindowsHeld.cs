using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// <see cref="HeldDirectory"/> on Windows: every entry opened or made relative to a directory's handle by
/// <c>NtCreateFile</c> (its object attributes' root directory), as itself (<c>FILE_OPEN_REPARSE_POINT</c>), then asked
/// what it is by its handle (<c>FileAttributeTagInfo</c>) - a name surrogate, a symbolic link or a junction, being a link -
/// and listed, removed and renamed through handles alone: <c>FileFullDirectoryInfo</c>, <c>FileDispositionInfoEx</c>,
/// and a rename or a hard link naming the directory it lands in by its handle (<c>NtSetInformationFile</c>'s
/// <c>FileRenameInformationEx</c> and <c>FileLinkInformation</c>, which Win32's own calls do not pass on with a relative
/// name). How an entry stands, what tells it from every other file (<c>FILE_ID_INFO</c>),
/// where a link leads and the name the system keeps for one are read by its handle opened as itself - or, for the name
/// alone, asked of the directory it is in by that name (<c>NtQueryDirectoryFile</c>) - so what a walk passes through is
/// never a path looked up again, and a link to another machine is never followed to say.
/// </summary>
/// <remarks>
/// A name is found as Win32 finds one, whatever its letter case (<c>OBJ_CASE_INSENSITIVE</c>). A volume that cannot take a
/// removal or a rename as POSIX does - FAT, a share - is given Windows' own of the same class, through the same handles.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class WindowsHeld : IHeldNative
{
    private const uint ListDirectory = 0x1;
    private const uint Traverse = 0x20;
    private const uint ReadAttributes = 0x80;
    private const uint WriteAttributes = 0x100;
    private const uint Delete = 0x10000;
    private const uint ReadControl = 0x20000;
    private const uint WriteAccessList = 0x40000;
    private const uint Synchronize = 0x100000;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;

    private const uint ShareAll = 7;
    private const uint ShareReadDelete = 1 | 4;

    private const uint OpenExisting = 1;
    private const uint CreateNew = 2;

    private const uint DirectoryFile = 0x1;
    private const uint SequentialOnly = 0x4;
    private const uint SynchronousIo = 0x20;
    private const uint NonDirectoryFile = 0x40;
    private const uint ForBackup = 0x4000;
    private const uint OpenReparsePoint = 0x200000;

    /// <summary>FILE_OPEN_BY_FILE_ID: the name given is a file's id on the volume of the handle it is opened from.</summary>
    private const uint OpenByFileId = 0x2000;

    /// <summary>FILE_FLAG_OPEN_REPARSE_POINT: Win32's flag for what <see cref="OpenReparsePoint"/> asks of NtCreateFile.</summary>
    private const uint OpenReparsePointFlag = 0x00200000;

    private const uint CaseInsensitive = 0x40;

    /// <summary>OBJ_DONT_REPARSE: an open that meets a reparse point - a link, a junction, a mounted volume - anywhere on its name fails, and follows none.</summary>
    private const uint DontReparse = 0x1000;

    private const uint DirectoryAttribute = 0x10;
    private const uint ReparsePointAttribute = 0x400;
    private const uint ReadOnlyAttribute = 0x1;
    private const uint NormalAttribute = 0x80;

    /// <summary>The bit of a reparse tag that says it stands for another named entity: a symbolic link or a junction.</summary>
    private const uint NameSurrogate = 0x20000000;

    private const int FileBasicInfo = 0;
    private const int FileStandardInfo = 1;
    private const int FileDispositionInfo = 4;
    private const int FileAttributeTagInfo = 9;
    private const int FileFullDirectoryInfo = 14;
    private const int FileFullDirectoryRestartInfo = 15;
    private const int FileDispositionInfoEx = 21;
    private const int FileIdInfo = 18;

    /// <summary>ExtendedFileIdType: a file id of 128 bits, as FILE_ID_INFO gives it.</summary>
    private const int ExtendedFileIdType = 2;

    /// <summary>The native information classes of a rename: FileRenameInformation and FileRenameInformationEx.</summary>
    private const int FileRenameInformation = 10;
    private const int FileRenameInformationEx = 65;

    /// <summary>The native information class of a hard link: FileLinkInformation, laid out as a rename's.</summary>
    private const int FileLinkInformation = 11;

    /// <summary>The native information class of a listing of names alone: FileNamesInformation.</summary>
    private const int FileNamesInformation = 12;

    /// <summary>
    /// Room for one entry of FILE_NAMES_INFORMATION - the next entry's offset, its index and its name's length in bytes, then
    /// its name - with the longest name a Windows file system keeps, 255 UTF-16 code units.
    /// </summary>
    private const int NamesInformationRoom = 12 + (255 * sizeof(char));

    /// <summary>FILE_DISPOSITION_FLAG_DELETE, _POSIX_SEMANTICS and _IGNORE_READONLY_ATTRIBUTE.</summary>
    private const uint DeletePosix = 0x1 | 0x2 | 0x10;

    /// <summary>FILE_RENAME_FLAG_REPLACE_IF_EXISTS and FILE_RENAME_FLAG_POSIX_SEMANTICS.</summary>
    private const uint ReplaceFlag = 0x1;
    private const uint PosixFlag = 0x2;

    private const int FileNotFound = 2;
    private const int PathNotFound = 3;
    private const int AccessDenied = 5;
    private const int InvalidHandle = 6;
    private const int SharingViolation = 32;
    private const int NoMoreFiles = 18;
    private const int FileExists = 80;
    private const int DirectoryNotEmpty = 145;
    private const int AlreadyExists = 183;
    private const int NameTooLong = 206;

    /// <summary>ERROR_INVALID_PARAMETER: what an open by a file id answers, besides a file not found, for an id that names nothing any more.</summary>
    private const int InvalidParameter = 87;
    private const int NotADirectoryError = 267;

    /// <summary>ERROR_NOT_A_REPARSE_POINT: nothing is kept on the entry, so it is no link.</summary>
    private const int NotAReparsePoint = 4390;

    /// <summary>What a volume or a Windows that cannot take a call's class answers: ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED, ERROR_INVALID_PARAMETER.</summary>
    private static readonly int[] Unsupported = [1, 50, 87];

    /// <summary>
    /// The weakest opens that still hold an entry, in turn, each where the one before is denied: to pass through it alone
    /// (<c>FILE_TRAVERSE</c>, a directory's right to be passed), then to wait on it alone (<c>SYNCHRONIZE</c>) - each opening
    /// nothing of what it holds, so no sharing refuses it. The one ladder a step of a walk (<see cref="Weakly"/>) and an
    /// anchor (<see cref="AnchorOpens"/>) both climb.
    /// </summary>
    private static readonly uint[] WeakOpens = [Traverse | Synchronize, Synchronize];

    /// <summary>
    /// What an anchor is opened asking, in turn, each where the one before is denied: the listing open, then the weakest
    /// opens a step takes (<see cref="WeakOpens"/>, <see cref="Weakly"/>).
    /// </summary>
    private static readonly uint[] AnchorOpens = [ListDirectory | Traverse | ReadAttributes | Synchronize, .. WeakOpens];

    /// <inheritdoc/>
    /// <remarks>
    /// Asked to list it too; where this process may not, by the weakest opens that still hold it, as every step of a walk is
    /// held (<see cref="WeakOpens"/>): to pass through it alone, and where that is refused too with nothing of it asked but to
    /// wait on it - so a root a walk begins at that this process may pass through but not list, as the system passes it,
    /// is held, and raised only where no open at all holds it.
    /// </remarks>
    public SafeFileHandle OpenAnchor(string path)
    {
        var whole = Win32Files.Extended(Path.GetFullPath(path));
        var error = AccessDenied;

        foreach (var access in AnchorOpens)
        {
            var handle = CreateFileW(whole, access, ShareAll, IntPtr.Zero, 3, Win32Files.BackupSemantics, IntPtr.Zero);

            if (!handle.IsInvalid)
            {
                return handle;
            }

            error = Marshal.GetLastPInvokeError();
            handle.Dispose();

            if (error != AccessDenied)
            {
                break;
            }
        }

        // A directory being deleted denies this open too, whose own status Win32 does not say: asked once, where it leads.
        throw Failed(error == AccessDenied && WindowsHolds.AfterADenial(Path.GetFullPath(path), followed: true) == DeniedName.Gone ? FileNotFound : error, path);
    }

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => OpenDirectory(parent, name, WalkedPath.Whole(path));

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, string name, WalkedPath path) => Opened(parent, name, path, passing: false);

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path) => throw NoBytes();

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, byte[] name, bool directory, string path) => throw NoBytes();

    /// <inheritdoc/>
    public HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path) => throw NoBytes();

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, byte[] name, string path) => throw NoBytes();

    /// <inheritdoc/>
    public byte[]? EntryIdentityOf(SafeFileHandle parent, byte[] name, string path) => throw NoBytes();

    /// <inheritdoc/>
    public void Link(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path) => throw NoBytes();

    /// <inheritdoc/>
    public void CopyLink(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path) => throw NoBytes();

    /// <inheritdoc/>
    public byte[]? LinkSays(SafeFileHandle parent, byte[] name, string path) => throw NoBytes();

    /// <inheritdoc/>
    public SafeFileHandle OpenFile(SafeFileHandle parent, byte[] name, string path) => throw NoBytes();

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, byte[] toName, string from, string to) => throw NoBytes();

    /// <summary>
    /// What a name given as bytes is refused by: this system's listing names every entry in UTF-16 (<see cref="Entries"/>),
    /// which is always whole, so no entry here is named by bytes, and nothing is ever asked of one.
    /// </summary>
    private static Exception NoBytes()
        => new InvalidOperationException("A name that is no UTF-8 is kept by Linux and macOS alone; this system's listings give none, so nothing here is asked by bytes.");

    /// <inheritdoc/>
    /// <remarks>
    /// Asked to list it too; where this process may not, or what is there shares nothing of its data with an open that
    /// reads it, to pass through it and name it alone - which reads nothing of it, and so is refused by no sharing; and
    /// where this process may not read its attributes either, by the weakest opens that still hold it as itself
    /// (<see cref="Passed"/>), as the system passes through it.
    /// </remarks>
    public HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path) => Opened(parent, name, path, passing: true);

    /// <summary>
    /// The directory <paramref name="name"/> of <paramref name="parent"/> opened as itself, and as a directory alone
    /// (<c>FILE_DIRECTORY_FILE</c>), so a file there is never opened as one: to be listed, and where
    /// <paramref name="passing"/> and that is refused, to pass through it and be named alone - by the weakest opens that hold
    /// it where this process may not read its attributes (<see cref="Passed"/>). What is there instead is asked what it is
    /// (<see cref="KindOf"/>). Its path, as a walk made it, is made only where something is said of it.
    /// </summary>
    private HeldOpen Opened(SafeFileHandle parent, string name, WalkedPath path, bool passing, uint more = 0)
    {
        const uint options = DirectoryFile | OpenReparsePoint | SynchronousIo | ForBackup;

        var status = Create(parent, name, ListDirectory | Traverse | ReadAttributes | Synchronize | more, ShareAll, OpenExisting, options, out var handle);

        if (passing && status != 0 && ErrorOf(status) is AccessDenied or SharingViolation)
        {
            handle.Dispose();
            status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, options, out handle);
        }

        if (passing && status != 0 && ErrorOf(status) == AccessDenied)
        {
            handle.Dispose();
            return Passed(parent, name, path);
        }

        if (status != 0)
        {
            handle.Dispose();
            var error = ErrorOf(status);

            return error is FileNotFound or PathNotFound ? HeldOpen.Missing
                : error == NotADirectoryError ? HeldOpen.Not(KindOf(parent, name, path.Text))
                : throw Failed(error, path.Text);
        }

        var (attributes, tag) = Tag(handle, path);

        if (IsLink(attributes, tag))
        {
            handle.Dispose();
            return HeldOpen.Not(PathKind.Link);
        }

        return HeldOpen.Of(handle);
    }

    /// <inheritdoc/>
    /// <remarks>By one open of all the names (<see cref="DontReparse"/>), asking what a step of a walk first asks (<see cref="Opened"/>), but that a link at the last name fails it too: an empty directory made a junction in its place keeps its identity; null where the system answers it with anything but the directory.</remarks>
    public SafeFileHandle? OpenStraight(SafeFileHandle root, string below, string path)
    {
        var status = Create(root, below, ListDirectory | Traverse | ReadAttributes | Synchronize, ShareAll, OpenExisting, DirectoryFile | SynchronousIo | ForBackup, out var handle, DontReparse);

        if (status == 0)
        {
            return handle;
        }

        handle.Dispose();
        return null;
    }

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path) => MakeDirectory(parent, name, WalkedPath.Whole(path));

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, WalkedPath path)
    {
        var status = Create(parent, name, ListDirectory | Traverse | ReadAttributes | Synchronize, ShareAll, CreateNew, DirectoryFile | OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        if (status == 0)
        {
            return handle;
        }

        handle.Dispose();
        var error = RtlNtStatusToDosError(status);

        if (error is not (FileExists or AlreadyExists))
        {
            throw Failed(error, path.Text);
        }

        // Made by someone else in the meantime: opened as any directory on the way is, a link put there refused.
        var opened = OpenDirectory(parent, name, path);

        return opened.Handle ?? throw HeldDirectory.NotADirectory(opened.Kind, path.Text, path.Text);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A file's bytes by <c>FlushFileBuffers</c>. A directory's entries are NTFS's metadata, which it keeps in its own log as
    /// each rename is made; a directory held to be read cannot be flushed, so one is left as the volume keeps it.
    /// </remarks>
    public void Synced(SafeFileHandle handle, string path)
    {
        if (HeldStanding.KindOf(StandingOf(handle, path)) == PathKind.Directory)
        {
            return;
        }

        if (!FlushFileBuffers(handle))
        {
            throw Win32Files.FailedHeld(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>FlushFileBuffers</c> of the directory opened to add a file to, the right that call asks for: NTFS writes its log up to that directory's last change, every one before it among it. A volume that flushes no
    /// directory, or a user who may add nothing there, leaves them to the volume's own log.
    /// </remarks>
    public void EntriesSynced(string directory)
    {
        using var opened = Win32Files.Open(directory, AddFile, Win32Files.BackupSemantics);

        if (opened.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();

            throw Win32Files.FailedHeld(error, directory);
        }

        _ = FlushFileBuffers(opened);
    }

    /// <summary>FILE_ADD_FILE: the right to add a file to a directory.</summary>
    private const uint AddFile = 0x0002;

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlushFileBuffers(SafeFileHandle handle);

    /// <inheritdoc/>
    public SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, GenericRead | GenericWrite | ReadAttributes | Synchronize, ShareAll, OpenIf, NonDirectoryFile | OpenReparsePoint | SynchronousIo, out var handle);

        if (status != 0)
        {
            handle.Dispose();
            throw Failed(RtlNtStatusToDosError(status), path);
        }

        var (attributes, tag) = Tag(handle, path);

        if (IsLink(attributes, tag))
        {
            handle.Dispose();
            throw new LinkOnTheWayException(path, path);
        }

        return handle;
    }

    /// <inheritdoc/>
    public bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
    {
        // One byte far past anything the file holds: a range locked denies the other handles its bytes, and what the file
        // holds is read and written by its holders.
        var at = new Overlapped { Internal = IntPtr.Zero, InternalHigh = IntPtr.Zero, Offset = 0, OffsetHigh = 0x100, Event = IntPtr.Zero };
        var flags = (shared ? 0u : LockExclusiveFlag) | (wait ? 0u : LockAtOnceFlag);

        if (LockFileEx(file, flags, 0, 1, 0, ref at))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();

        return !wait && error == LockViolation ? false : throw Win32Files.FailedHeld(error, path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The range <see cref="Lock"/> locks, unlocked through the handle: the system lets a closed handle's locks go only when it
    /// gets to it, and asks a process to unlock what it locked.
    /// </remarks>
    public void Unlock(SafeFileHandle file, string path)
    {
        var at = new Overlapped { Internal = IntPtr.Zero, InternalHigh = IntPtr.Zero, Offset = 0, OffsetHigh = 0x100, Event = IntPtr.Zero };

        if (!UnlockFileEx(file, 0, 1, 0, ref at))
        {
            throw Win32Files.FailedHeld(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <summary>LOCKFILE_EXCLUSIVE_LOCK and LOCKFILE_FAIL_IMMEDIATELY.</summary>
    private const uint LockExclusiveFlag = 2;
    private const uint LockAtOnceFlag = 1;

    /// <summary>ERROR_LOCK_VIOLATION: a lock asked for at once that another handle holds.</summary>
    private const int LockViolation = 33;

    /// <summary>FILE_OPEN_IF: the file opened where it is there, made where it is not.</summary>
    private const uint OpenIf = 3;

    /// <summary>OVERLAPPED, for the offset a lock's range begins at; no event, as the handle is synchronous.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public IntPtr Internal;
        public IntPtr InternalHigh;
        public uint Offset;
        public uint OffsetHigh;
        public IntPtr Event;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockFileEx(SafeFileHandle file, uint flags, uint reserved, uint lengthLow, uint lengthHigh, ref Overlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnlockFileEx(SafeFileHandle file, uint reserved, uint lengthLow, uint lengthHigh, ref Overlapped overlapped);

    /// <inheritdoc/>
    /// <remarks>
    /// By its attributes, read by its handle; where this process may not read them, by the weakest opens that hold it as
    /// itself (<see cref="Passed"/>) - a directory by one that opens nothing else, a link by what is kept on it - as the
    /// system tells what it passes through without asking its attributes.
    /// </remarks>
    public PathKind KindOf(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        if (status != 0 && ErrorOf(status) == AccessDenied)
        {
            handle.Dispose();
            var passed = Passed(parent, name, WalkedPath.Whole(path));
            passed.Handle?.Dispose();

            return passed.Kind;
        }

        using (handle)
        {
            if (status != 0)
            {
                var error = ErrorOf(status);

                return error is FileNotFound or PathNotFound ? PathKind.None : throw Failed(error, path);
            }

            var (attributes, tag) = Tag(handle, path);

            return IsLink(attributes, tag) ? PathKind.Link
                : (attributes & DirectoryAttribute) != 0 ? PathKind.Directory
                : PathKind.File;
        }
    }

    /// <summary>
    /// The entry <paramref name="name"/> of <paramref name="parent"/> where this process may neither list it nor read its
    /// attributes, as the system passes through it all the same - its traverse check bypassed, a right every user holds by
    /// default: a directory held by the weakest opens that hold it as itself (<see cref="Weakly"/>), whether it is a link
    /// told by what is kept on it (<see cref="Surrogate"/>), never by its attributes; what is there instead told the same
    /// way, a file where it is no directory and no link.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not open it even so: what it is cannot be told.</exception>
    /// <exception cref="IOException">It could not be opened, or what is kept on it could not be read.</exception>
    private static HeldOpen Passed(SafeFileHandle parent, string name, WalkedPath path)
    {
        var status = Weakly(parent, name, DirectoryFile, out var handle);

        if (status == 0)
        {
            bool linked;

            try
            {
                linked = Surrogate(handle, path) is not null;
            }
            catch
            {
                handle.Dispose();
                throw;
            }

            if (!linked)
            {
                return HeldOpen.Of(handle);
            }

            handle.Dispose();
            return HeldOpen.Not(PathKind.Link);
        }

        handle.Dispose();
        var error = ErrorOf(status);

        if (error != NotADirectoryError)
        {
            return error is FileNotFound or PathNotFound ? HeldOpen.Missing : throw Failed(error, path.Text);
        }

        status = Weakly(parent, name, 0, out handle);

        using (handle)
        {
            if (status != 0)
            {
                error = ErrorOf(status);

                return error is FileNotFound or PathNotFound ? HeldOpen.Missing : throw Failed(error, path.Text);
            }

            return HeldOpen.Not(Surrogate(handle, path) is null ? PathKind.File : PathKind.Link);
        }
    }

    /// <summary>
    /// NtCreateFile of the entry <paramref name="name"/> of <paramref name="parent"/> as itself, its attributes to be read
    /// (<c>FILE_READ_ATTRIBUTES</c>), and by the weakest opens that hold it where this process may not read them
    /// (<see cref="Weakly"/>): what a link's target, the name the system keeps and what tells it from every other
    /// (<see cref="EntryIdentityOf(SafeFileHandle, string, WalkedPath)"/>) are asked of, none of any right of the handle.
    /// The NTSTATUS the last answered.
    /// </summary>
    /// <param name="parent">The directory it is in, held.</param>
    /// <param name="name">One name.</param>
    /// <param name="handle">What was opened; invalid where nothing was.</param>
    private static int AsItself(SafeFileHandle parent, string name, out SafeFileHandle handle)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out handle);

        if (status != 0 && ErrorOf(status) == AccessDenied)
        {
            handle.Dispose();
            status = Weakly(parent, name, 0, out handle);
        }

        return status;
    }

    /// <summary>
    /// NtCreateFile of the entry <paramref name="name"/> of <paramref name="parent"/> as itself where this process may not
    /// read its attributes: by the weakest opens that still hold it, each where the one before is denied
    /// (<see cref="WeakOpens"/>). The NTSTATUS the last answered.
    /// </summary>
    /// <param name="parent">The directory it is in, held.</param>
    /// <param name="name">One name.</param>
    /// <param name="options">The options beside its own: <c>FILE_DIRECTORY_FILE</c>, where it is opened as a directory alone.</param>
    /// <param name="handle">What was opened; invalid where nothing was.</param>
    private static int Weakly(SafeFileHandle parent, string name, uint options, out SafeFileHandle handle)
    {
        var status = Create(parent, name, WeakOpens[0], ShareAll, OpenExisting, options | OpenReparsePoint | SynchronousIo | ForBackup, out handle);

        foreach (var access in WeakOpens.AsSpan(1))
        {
            if (status == 0 || ErrorOf(status) != AccessDenied)
            {
                break;
            }

            handle.Dispose();
            status = Create(parent, name, access, ShareAll, OpenExisting, options | OpenReparsePoint | SynchronousIo | ForBackup, out handle);
        }

        return status;
    }

    /// <summary>
    /// What is kept on the entry <paramref name="handle"/> holds where it is a link - a reparse point that stands for another
    /// named entity - read by <c>FSCTL_GET_REPARSE_POINT</c>, which asks no right of the handle, so an entry held by the
    /// weakest open is told too; null where nothing is kept on it, or what is kept stands for no other entity.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not read what is kept on it.</exception>
    /// <exception cref="IOException">What is kept on it could not be read.</exception>
    private static byte[]? Surrogate(SafeFileHandle handle, WalkedPath path)
    {
        var data = new byte[Win32Files.ReparsePointSize];
        var read = Win32Files.ReadReparsePoint(handle, data, out var length);

        return read == NotAReparsePoint ? null
            : read != 0 ? throw Win32Files.FailedHeld(read, path.Text)
            : (BinaryPrimitives.ReadUInt32LittleEndian(data) & NameSurrogate) != 0 ? data[..length]
            : null;
    }

    /// <summary>
    /// Whether <paramref name="error"/>, of a listing of a directory held open, says it lists no more: ERROR_NO_MORE_FILES, and
    /// ERROR_FILE_NOT_FOUND, which Windows answers of a volume's root that holds nothing at all - as the runtime's own listing
    /// takes it (dotnet/runtime, <c>FileSystemEnumerator.Windows.cs</c>) - and never says the directory is gone, for it is held.
    /// </summary>
    /// <param name="error">The error Windows gave.</param>
    internal static bool ListsNoMore(int error) => error is NoMoreFiles or FileNotFound;

    /// <inheritdoc/>
    public IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
    {
        var entries = new List<HeldName>();
        var buffer = new byte[64 * 1024];
        var restart = true;

        while (true)
        {
            if (!GetFileInformationByHandleEx(directory, restart ? FileFullDirectoryRestartInfo : FileFullDirectoryInfo, buffer, (uint)buffer.Length))
            {
                var error = Marshal.GetLastPInvokeError();

                return ListsNoMore(error) ? entries : throw Win32Files.FailedHeld(error, path);
            }

            restart = false;

            // FILE_FULL_DIR_INFO: the next entry's offset; its creation time at 8, its last write at 24 and its last change at 32,
            // as FILETIMEs; its length at 40; its attributes at 56, its name's length in bytes at 60, the reparse tag of a reparse
            // point where its extended attributes' size is kept at 64, its name from 68.
            for (var at = 0; ; )
            {
                var next = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(at));
                var created = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(at + 8));
                var written = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(at + 24));
                var changed = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(at + 32));
                var size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(at + 40));
                var attributes = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(at + 56));
                var length = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(at + 60));
                var tag = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(at + 64));
                var name = Encoding.Unicode.GetString(buffer, at + 68, length);

                if (name is not ("." or ".."))
                {
                    entries.Add(new HeldName(
                        name,
                        IsLink(attributes, tag) ? PathKind.Link : (attributes & DirectoryAttribute) != 0 ? PathKind.Directory : PathKind.File)
                    {
                        Standing = new HeldStanding(size, DateTime.FromFileTimeUtc(written), DateTime.FromFileTimeUtc(created), IsLink(attributes, tag), (attributes & DirectoryAttribute) != 0, !IsLink(attributes, tag) && (attributes & DirectoryAttribute) == 0, DateTime.FromFileTimeUtc(changed)),
                    });
                }

                if (next == 0)
                {
                    break;
                }

                at += next;
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Opened as itself, so no link is ever followed. A file whose contents another part of the system gives - one a
    /// deduplicated volume or a cloud's files keep - is a reparse point too, and so opened gives none of them: it is opened
    /// again for them by its file id (<see cref="ContentsOf"/>), which looks no name up: a link put at its name between the two
    /// leads the second open nowhere.
    /// </remarks>
    public SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, GenericRead | ReadAttributes | Synchronize, ShareAll, OpenExisting, NonDirectoryFile | OpenReparsePoint | SynchronousIo | SequentialOnly, out var handle);

        if (status != 0)
        {
            handle.Dispose();

            throw Failed(ErrorOf(status), path);
        }

        var (attributes, tag) = Tag(handle, path);

        if (IsLink(attributes, tag))
        {
            handle.Dispose();
            throw new LinkOnTheWayException(path, path);
        }

        if ((attributes & ReparsePointAttribute) == 0)
        {
            return handle;
        }

        using (handle)
        {
            return ContentsOf(handle, path);
        }
    }

    /// <summary>
    /// The file <paramref name="itself"/> holds as the reparse point it is, opened again so that whatever of Windows gives its
    /// contents is asked for them: by its file id on its volume, checked as <see cref="OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>
    /// checks one, and never by a name.
    /// </summary>
    /// <param name="itself">The file, opened as itself.</param>
    /// <param name="path">Where it is, which a failure names.</param>
    /// <exception cref="FileNotFoundException">It was removed meanwhile.</exception>
    /// <exception cref="IOException">Its volume gives no file's number, or nothing gives its contents.</exception>
    private SafeFileHandle ContentsOf(SafeFileHandle itself, string path)
    {
        var place = WalkedPath.Whole(path);
        var identity = IdentityOf(itself, place)
            ?? throw new IOException($"The contents of '{path}' cannot be asked for without following its name: its volume gives no file's number.");

        var status = Create(itself, IdOf(identity), GenericRead | ReadAttributes | Synchronize, ShareAll, OpenExisting, NonDirectoryFile | OpenByFileId | SynchronousIo | SequentialOnly, out var contents);

        try
        {
            if (status != 0)
            {
                throw status == StatusDeletePending || IdNamesNothing(ErrorOf(status)) ? new FileNotFoundException($"Could not find '{path}'.", path) : Failed(ErrorOf(status), path);
            }

            return IdentityOf(contents, place) is { } given && given.AsSpan().SequenceEqual(identity)
                ? contents
                : throw new IOException($"'{path}' is no longer the file it was opened as, so none of it is read.");
        }
        catch
        {
            contents.Dispose();
            throw;
        }
    }

    /// <summary>The file id <paramref name="identity"/> holds (<see cref="IdentityOf"/>), as the name an open by it is handed.</summary>
    private static string IdOf(byte[] identity) => new(MemoryMarshal.Cast<byte, char>(identity.AsSpan(8, 16)));

    /// <inheritdoc/>
    public SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
    {
        var status = Create(parent, name, GenericWrite | Delete | ReadAttributes | Synchronize, ShareReadDelete, CreateNew, NonDirectoryFile | SynchronousIo, out var handle);

        if (status != 0)
        {
            handle.Dispose();
            throw Failed(RtlNtStatusToDosError(status), path);
        }

        return handle;
    }

    /// <inheritdoc/>
    public void KeepMode(SafeFileHandle parent, string name, string temporary, SafeFileHandle written)
    {
        // Nothing there, a link, or one this user may not ask: nothing whose access the file written keeps.
        if (Create(parent, name, ReadControl | ReadAttributes | Synchronize, ShareAll, OpenExisting, NonDirectoryFile | OpenReparsePoint | SynchronousIo, out var replaced) != 0)
        {
            replaced.Dispose();
            return;
        }

        using var there = new FileStream(replaced, FileAccess.Read, 1);
        var (attributes, tag) = Tag(replaced, name);

        if (IsLink(attributes, tag))
        {
            return;
        }

        if (OwnAccess(there.GetAccessControl) is not { } access)
        {
            return;
        }

        var status = Create(parent, temporary, ReadControl | WriteAccessList | Synchronize, ShareAll, OpenExisting, NonDirectoryFile | OpenReparsePoint | SynchronousIo, out var given);

        // Where this process may write the file and not its list, as inside a container, or in a folder that keeps its files' lists from their owners, the file takes what its directory gives.
        if (status != 0 && ErrorOf(status) == AccessDenied)
        {
            given.Dispose();
            return;
        }

        if (status != 0)
        {
            given.Dispose();
            throw Failed(ErrorOf(status), temporary);
        }

        using var made = new FileStream(given, FileAccess.Read, 1);
        var kept = new System.Security.AccessControl.FileSecurity();
        kept.SetSecurityDescriptorSddlForm(access.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access), System.Security.AccessControl.AccessControlSections.Access);
        made.SetAccessControl(kept);
    }

    /// <summary>
    /// The access list <paramref name="asked"/> answers of a file, where it has one of its own; null where it has only what its directory gives, which any file written there has - and where the place keeps no lists, as a distribution's files read from Windows
    /// and some shares do not: the runtime raises that as what is not supported, or as an answer it did not expect, and either is no failure of the file's.
    /// </summary>
    internal static System.Security.AccessControl.FileSecurity? OwnAccess(Func<System.Security.AccessControl.FileSecurity> asked)
    {
        try
        {
            var access = asked();

            return access.AreAccessRulesProtected || access.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(System.Security.Principal.SecurityIdentifier)).Count > 0 ? access : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
        => RenameHandle(written, parent, name, replace: true, WalkedPath.Whole(path), stays: true);

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        => Rename(fromParent, fromName, toParent, toName, replace, WalkedPath.Whole(from), WalkedPath.Whole(to));

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, WalkedPath from, WalkedPath to)
    {
        var status = Create(fromParent, fromName, Delete | ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                throw Failed(ErrorOf(status), from.Text);
            }

            RenameHandle(handle, toParent, toName, replace, to, stays: ReferenceEquals(fromParent, toParent));
        }
    }

    /// <inheritdoc/>
    /// <remarks>With <c>DELETE</c> beside what a directory is held by, which renaming it by its handle asks (<see cref="RenameHeld"/>).</remarks>
    public HeldOpen OpenToRename(SafeFileHandle parent, string name, WalkedPath path) => Opened(parent, name, path, passing: false, more: Delete);

    /// <inheritdoc/>
    /// <remarks>
    /// By the handle held (<c>FileRenameInformationEx</c> on it, as a whole write is put in place): the directory held is
    /// renamed wherever it stands, and whatever was put at <paramref name="name"/> since is never touched.
    /// </remarks>
    public void RenameHeld(SafeFileHandle parent, string name, SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to)
        => RenameHandle(held, parent, newName, replace, to, stays: true);

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, string name, bool directory, string path) => Remove(parent, name, directory, WalkedPath.Whole(path));

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, string name, bool directory, WalkedPath path) => Removed(parent, name, directory, path, counted: false);

    /// <inheritdoc/>
    public long RemoveCounted(SafeFileHandle parent, string name, WalkedPath path) => Removed(parent, name, directory: false, path, counted: true);

    /// <summary>Removes the entry through one open of it, and where it is <paramref name="counted"/> says what that frees, asked of the same open.</summary>
    private long Removed(SafeFileHandle parent, string name, bool directory, WalkedPath path, bool counted)
    {
        var status = Create(parent, name, Delete | ReadAttributes | WriteAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = ErrorOf(status);

                throw error is FileNotFound or PathNotFound ? new FileNotFoundException($"Could not find '{path.Text}'.", path.Text) : Failed(error, path.Text);
            }

            var (attributes, tag) = Tag(handle, path);
            var isDirectory = (attributes & DirectoryAttribute) != 0 && !IsLink(attributes, tag);

            // A volume mounted on a directory is the same kind of entry as a junction, and removing it would unmount it:
            // never done here, told by the entry that is held.
            if (tag == WindowsLinks.MountPointTag && (attributes & ReparsePointAttribute) != 0 && WindowsJunctions.IsMountedVolume(handle, path.Text))
            {
                throw JunctionRemovalException.Mounted(path.Text, []);
            }

            if (isDirectory != directory)
            {
                throw isDirectory ? new HeldIsADirectoryException(path.Text) : new HeldNotADirectoryException(path.Text);
            }

            // FILE_STANDARD_INFO's length at 8 and its count of names at 16.
            var standard = counted && !IsLink(attributes, tag) ? new byte[24] : [];
            var freed = standard.Length > 0 && GetFileInformationByHandleEx(handle, FileStandardInfo, standard, (uint)standard.Length)
                && BinaryPrimitives.ReadUInt32LittleEndian(standard.AsSpan(16)) == 1
                    ? BinaryPrimitives.ReadInt64LittleEndian(standard.AsSpan(8))
                    : 0;

            var info = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(info, DeletePosix);

            if (SetFileInformationByHandle(handle, FileDispositionInfoEx, info, (uint)info.Length))
            {
                return freed;
            }

            var error2 = Marshal.GetLastPInvokeError();

            if (error2 == DirectoryNotEmpty)
            {
                throw new HeldNotEmptyException(path.Text);
            }

            if (!Unsupported.Contains(error2))
            {
                throw Failed(error2, path.Text);
            }

            // A volume that takes no POSIX removal: the read-only mark cleared through the handle, then Windows' own.
            if ((attributes & ReadOnlyAttribute) != 0)
            {
                var basic = new byte[40];
                BinaryPrimitives.WriteUInt32LittleEndian(basic.AsSpan(32), (attributes & ~ReadOnlyAttribute) == 0 ? NormalAttribute : attributes & ~ReadOnlyAttribute);

                if (!SetFileInformationByHandle(handle, FileBasicInfo, basic, (uint)basic.Length))
                {
                    throw Failed(Marshal.GetLastPInvokeError(), path.Text);
                }
            }

            if (!SetFileInformationByHandle(handle, FileDispositionInfo, [1], 1))
            {
                var error3 = Marshal.GetLastPInvokeError();
                throw error3 == DirectoryNotEmpty ? new HeldNotEmptyException(path.Text) : Failed(error3, path.Text);
            }

            return freed;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Never: a volume mounted on a directory is a reparse point, which is never held as a directory here - opened, it is
    /// answered as a link - and its removal as an entry is refused (<see cref="Remove(SafeFileHandle, string, bool, string)"/>), the volume never unmounted.
    /// </remarks>
    public bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path) => false;

    /// <inheritdoc/>
    /// <remarks>Never, as <see cref="IsMountedOn"/> says: a mount here is a link, told by what is kept on it.</remarks>
    public bool IsMountedAt(SafeFileHandle parent, string name, WalkedPath path) => false;

    /// <inheritdoc/>
    /// <remarks>
    /// Its volume's serial number and its 128-bit file id (<c>FILE_ID_INFO</c>), one answer of
    /// <c>GetFileInformationByHandleEx</c>: <c>FileIdInfo</c> is <c>NtQueryInformationFile</c>'s
    /// <c>FileIdInformation</c>, which the table of what each class asks of the handle - <c>NtQueryInformationFile</c>'s
    /// and <c>ZwQueryInformationFile</c>'s - lists among none that ask <c>FILE_READ_ATTRIBUTES</c>
    /// (<c>FileBasicInformation</c>, <c>FileNetworkOpenInformation</c>, <c>FileAttributeTagInformation</c> and others do),
    /// nor does MS-SMB2's handling of an <c>SMB2_0_INFO_FILE</c> query for a share; and the volume's serial number is part
    /// of the same answer (<c>FILE_ID_INFORMATION</c>), so no query of the volume is made. So a handle held by the weakest
    /// open a walk takes - to pass through it, or to wait on it (<see cref="Weakly"/>) - and a stream open to write alone
    /// are told as any other is. None where the system will not answer, and on a volume that keeps no such id - FAT, a
    /// share that does not pass it on: what tells it cannot be told, which every caller refuses.
    /// </remarks>
    public byte[]? IdentityOf(SafeFileHandle directory, WalkedPath path) => Told(directory);

    /// <summary>What <see cref="IdentityOf"/> answers of what <paramref name="handle"/> holds.</summary>
    private static byte[]? Told(SafeFileHandle handle)
    {
        var info = new byte[24];

        return GetFileInformationByHandleEx(handle, FileIdInfo, info, (uint)info.Length) && info.AsSpan(8).ContainsAnyExcept((byte)0) ? info : null;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> ToldAtOnce(byte[] identity) => identity;

    /// <inheritdoc/>
    public SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => OpenAbove(child, identity, WalkedPath.Whole(path));

    /// <inheritdoc/>
    /// <remarks>
    /// By its file id on the volume the directory below is on (<c>OpenFileById</c>), as itself: the very directory it was,
    /// wherever it stands now, its volume's serial number checked as it was. An id that names nothing any more - the
    /// directory removed - is answered as a file not found, or as a parameter refused (<see cref="IdNamesNothing"/>), and one of a
    /// directory being deleted as a right denied (<see cref="IdIsBeingDeleted"/>): raised
    /// as one not found either way, so a walk coming back to it ends as one not there does
    /// (<see cref="HeldDirectory.LeftAbove.Back"/>), never as a failure of the system.
    /// </remarks>
    public SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, WalkedPath path)
    {
        ArgumentNullException.ThrowIfNull(identity);

        var descriptor = new byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(descriptor, descriptor.Length);
        BinaryPrimitives.WriteInt32LittleEndian(descriptor.AsSpan(4), ExtendedFileIdType);
        identity.AsSpan(8, 16).CopyTo(descriptor.AsSpan(8));

        var handle = OpenFileById(child, descriptor, ListDirectory | Traverse | ReadAttributes | Synchronize, ShareAll, IntPtr.Zero, Win32Files.BackupSemantics | OpenReparsePointFlag);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw IdNamesNothing(error) || (error == AccessDenied && IdIsBeingDeleted(child, identity)) ? new FileNotFoundException($"Could not find '{path.Text}'.", path.Text) : Failed(error, path.Text);
        }

        if (IdentityOf(handle, path) is { } reached && reached.AsSpan().SequenceEqual(identity))
        {
            return handle;
        }

        handle.Dispose();
        throw new IOException($"'{path.Text}' is no longer the directory a directory walked below it stood in: it was replaced while that was walked, so nothing more is done through it");
    }

    /// <summary>
    /// Whether the directory <paramref name="identity"/> tells is being deleted, asked once by that id, as
    /// <c>OpenFileById</c> asks it, of the call that gives Windows' own status: by its id alone, so one that stands, wherever it
    /// was moved, is never said to be gone.
    /// </summary>
    /// <param name="child">A handle on its volume.</param>
    /// <param name="identity">What tells it (<see cref="IdentityOf"/>).</param>
    private static bool IdIsBeingDeleted(SafeFileHandle child, byte[] identity)
    {
        var status = Create(child, IdOf(identity), Synchronize, ShareAll, OpenExisting, OpenByFileId | OpenReparsePoint | SynchronousIo | ForBackup, out var handle);
        handle.Dispose();

        return status == StatusDeletePending;
    }

    /// <summary>
    /// Whether <paramref name="error"/>, answered by an open by a file id (<c>OpenFileById</c>), says the id names nothing any
    /// more: a file not found, or the parameter refused, as Windows answers an id whose file was removed.
    /// </summary>
    /// <param name="error">The system's error, as Windows gave it.</param>
    internal static bool IdNamesNothing(int error) => error is FileNotFound or PathNotFound or InvalidParameter;

    /// <inheritdoc/>
    /// <remarks>Always: the one above is held again by its file id (<see cref="OpenAbove(SafeFileHandle, byte[], WalkedPath)"/>), no name looked up in the one below.</remarks>
    public bool ClimbsOutOf(SafeFileHandle directory) => true;

    /// <inheritdoc/>
    /// <remarks>
    /// By its handle opened as itself, what is kept on it read through that (<c>FSCTL_GET_REPARSE_POINT</c>, which asks no
    /// right of the handle): never by a path, which Windows follows. Where this process may not read its attributes it is
    /// held by the weakest opens that hold it as itself (<see cref="Weakly"/>), as the system follows a link there all the
    /// same. A name surrogate Windows keeps no symbolic link and no junction in - one a filter of its own follows - leads
    /// to no place that can be told.
    /// </remarks>
    public LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path)
    {
        var status = AsItself(parent, name, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = ErrorOf(status);

                return error is FileNotFound or PathNotFound ? null : throw Failed(error, path.Text);
            }

            // What a link says from where it is is told from the root its path is below, as the walk takes its '..' off the
            // link's directory by its names, never past that root (HeldLinkWalk): its path's text is made only where a fault
            // names it.
            return Surrogate(handle, path) is { } data
                ? WindowsLinks.Parse(data, path) ?? new LinkTarget(path.Text, LinkTargetKind.NoPlace)
                : null;
        }
    }

    /// <inheritdoc/>
    public HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = ErrorOf(status);

                return error is FileNotFound or PathNotFound ? null : throw Failed(error, path);
            }

            return StandingOf(handle, path);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// FILE_BASIC_INFO's creation time at 0, last write at 16 and last change at 24, FILE_STANDARD_INFO's length at 8, and what
    /// the entry is by its attributes and reparse tag: each as the runtime reads it of a path.
    /// </remarks>
    public HeldStanding StandingOf(SafeFileHandle handle, string path)
    {
        var basic = new byte[40];
        var standard = new byte[24];

        if (!GetFileInformationByHandleEx(handle, FileBasicInfo, basic, (uint)basic.Length)
            || !GetFileInformationByHandleEx(handle, FileStandardInfo, standard, (uint)standard.Length))
        {
            throw Win32Files.FailedHeld(Marshal.GetLastPInvokeError(), path);
        }

        var (attributes, tag) = Tag(handle, path);

        return new HeldStanding(
            BinaryPrimitives.ReadInt64LittleEndian(standard.AsSpan(8)),
            DateTime.FromFileTimeUtc(BinaryPrimitives.ReadInt64LittleEndian(basic.AsSpan(16))),
            DateTime.FromFileTimeUtc(BinaryPrimitives.ReadInt64LittleEndian(basic)),
            IsLink(attributes, tag),
            (attributes & DirectoryAttribute) != 0,
            !IsLink(attributes, tag) && (attributes & DirectoryAttribute) == 0,
            DateTime.FromFileTimeUtc(BinaryPrimitives.ReadInt64LittleEndian(basic.AsSpan(24))));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Never: Windows keeps no pipe, socket or device among a directory's entries, so no open waits there, and a mirror is
    /// made of git directories alone (<see cref="TreeMirror"/>).
    /// </remarks>
    public bool WaitsOnOpens => false;

    /// <inheritdoc/>
    /// <remarks>
    /// Always: a link is made as a file's or a directory's, and a junction is a directory, by the attributes it keeps itself.
    /// </remarks>
    public bool LinksKeepAKind => true;

    /// <inheritdoc/>
    /// <remarks>
    /// Always, as the directory keeps it of the entry: of a file that a program still has open for writing, or that was
    /// changed by another hard link of it, that is how it stood before - until the file is opened by that name and closed,
    /// which measured brought each such listing up to date.
    /// </remarks>
    public bool ListsStandings => true;

    /// <inheritdoc/>
    public bool ListsLetContainersIn => true;

    /// <inheritdoc/>
    /// <remarks>Opened to read its list alone, which who may write an entry may; to write it, which its owner may keep for himself, only where something is to go.</remarks>
    public void CloseToContainers(SafeFileHandle parent, string name, WalkedPath path)
    {
        if (Opened(WindowsLists.Reads, WindowsLists.LetsContainersWrite))
        {
            _ = Opened(WindowsLists.Access, static handle => (WindowsLists.CloseToContainers(handle), false));
        }

        bool Opened(uint access, Func<SafeFileHandle, (int Error, bool Lets)> ask)
        {
            var status = Create(parent, name, access | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

            using (handle)
            {
                var (error, lets) = status == 0 ? ask(handle) : (ErrorOf(status), false);

                return error is 0 or WindowsHolds.FileNotFound or WindowsHolds.PathNotFound ? lets : throw Failed(error, path.Text);
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The entry opened relative to <paramref name="parent"/> as itself - a link not followed, no directory - for its
    /// attributes alone, and linked by that handle into the directory <paramref name="into"/> holds
    /// (<c>FileLinkInformation</c>), so no name on either way is looked up again.
    /// </remarks>
    public void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, NonDirectoryFile | OpenReparsePoint | SynchronousIo, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = ErrorOf(status);

                throw error == AccessDenied && StandingAt(parent, name, path) is { Directory: true } ? new IOException($"'{path}' is a directory, which is never hard-linked")
                    : Failed(error, path);
            }

            Named(handle, into, newName, FileLinkInformation, 0, WalkedPath.Whole(path));
        }
    }

    /// <inheritdoc/>
    /// <exception cref="PlatformNotSupportedException">Always: a mirror is made on no Windows (<see cref="WaitsOnOpens"/>).</exception>
    public void MakeLink(SafeFileHandle parent, string target, string name, string path)
        => throw new PlatformNotSupportedException("A link is made in a mirror on Linux and macOS alone, where an open can wait.");

    /// <inheritdoc/>
    /// <exception cref="PlatformNotSupportedException">Always: a mirror is made on no Windows (<see cref="WaitsOnOpens"/>).</exception>
    public void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        => throw new PlatformNotSupportedException("A link is made again in a mirror on Linux and macOS alone, where an open can wait.");

    /// <inheritdoc/>
    /// <remarks>
    /// Its volume's serial number and its 128-bit file id (<see cref="IdentityOf"/>), read by the entry opened relative to
    /// <paramref name="parent"/> as itself, nothing of it read (<see cref="AsItself"/>): for its attributes, and by the
    /// weakest opens that hold it where this process may not read them - as a walk holds it, and as the id asks no right of
    /// the handle - so an entry the walk took is told again wherever it could be taken. NTFS keeps a sequence number in each
    /// id, so a file made anew in a record the volume gave again is told from the one that had it.
    /// </remarks>
    public byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path)
    {
        var status = AsItself(parent, name, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = ErrorOf(status);

                return error is FileNotFound or PathNotFound ? null : throw Failed(error, path.Text);
            }

            return IdentityOf(handle, path);
        }
    }

    /// <inheritdoc/>
    public string NameAt(SafeFileHandle parent, string name, string path) => FinalPathAt(parent, name, WalkedPath.Whole(path));

    /// <inheritdoc/>
    /// <remarks>
    /// Asked of the directory itself, opened anew to list it - so the listing of the handle held is never narrowed - by the
    /// name alone (<c>NtQueryDirectoryFile</c>, one entry of <c>FileNamesInformation</c>): a short name, or another letter
    /// case, answered by the name it stands for as it was made. The name was just found by the system, so it holds nothing
    /// such a query reads as a wildcard, which no Windows file system keeps in a name. Where this process may not list the
    /// directory, which it may still pass through, the last name of the whole path the system names the entry by
    /// (<see cref="NameAt"/>), which says a short name's long one too.
    /// </remarks>
    public string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path)
    {
        var status = Create(parent, string.Empty, ListDirectory | Synchronize, ShareAll, OpenExisting, DirectoryFile | SynchronousIo | ForBackup, out var listing);

        using (listing)
        {
            if (status == 0)
            {
                return Listed(listing, name, path);
            }

            var error = ErrorOf(status);

            if (error != AccessDenied)
            {
                throw Failed(error, path.Text);
            }
        }

        return Path.GetFileName(FinalPathAt(parent, name, path));
    }

    /// <summary>
    /// The name of the entry <paramref name="name"/> as the directory <paramref name="listing"/> holds lists it: one entry of
    /// FILE_NAMES_INFORMATION, its name's length in bytes at 8 and its name from 12.
    /// </summary>
    private static string Listed(SafeFileHandle listing, string name, WalkedPath path)
    {
        var info = new byte[NamesInformationRoom];
        var status = WithName(name, named => NtQueryDirectoryFile(listing, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out _, info, (uint)info.Length, FileNamesInformation, returnSingleEntry: true, named, restartScan: true));

        return status == 0
            ? Encoding.Unicode.GetString(info, 12, BinaryPrimitives.ReadInt32LittleEndian(info.AsSpan(8)))
            : throw Failed(ErrorOf(status), path.Text);
    }

    /// <summary>
    /// The whole path the system names the entry <paramref name="name"/> of <paramref name="parent"/> by, opened as itself and
    /// nothing of it read - by the weakest opens that hold it (<see cref="Weakly"/>) where this process may not read its
    /// attributes, as the name is asked of no right of the handle; its path, as a walk made it, made only where a fault
    /// names it.
    /// </summary>
    private static string FinalPathAt(SafeFileHandle parent, string name, WalkedPath path)
    {
        var status = AsItself(parent, name, out var handle);

        using (handle)
        {
            return status == 0 ? OpenedFiles.FinalPath(handle, path.Text) : throw Failed(ErrorOf(status), path.Text);
        }
    }

    /// <inheritdoc/>
    public string FinalPathOf(SafeFileHandle handle, WalkedPath path) => OpenedFiles.FinalPath(handle, path.Text);

    /// <inheritdoc/>
    /// <remarks>
    /// Opened relative to <paramref name="parent"/> as Win32 would open it by its path to delete it (<see cref="WindowsHolds"/>):
    /// for reading its attributes too, and synchronously; backup semantics an open for backup, and none a file's alone.
    /// </remarks>
    public HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path)
        => WindowsHolds.Held(path, isDirectory, (access, flags) =>
        {
            var status = Create(
                parent,
                name,
                access | ReadAttributes | Synchronize,
                ShareAll,
                OpenExisting,
                OpenReparsePoint | SynchronousIo | ((flags & Win32Files.BackupSemantics) != 0 ? ForBackup : NonDirectoryFile),
                out var handle);

            handle.Dispose();

            return status == 0 ? 0 : ErrorOf(status);
        });

    /// <summary>
    /// Opens the entry at <paramref name="path"/> for <paramref name="access"/> alone, sharing everything, and closes it: the
    /// error Windows answered, or zero. The access is checked as a rename's is, never as a backup's: a directory is opened by
    /// Win32 only for backup, which grants a user who may restore files - an administrator's session - what that user is
    /// denied otherwise, so it is held so for nothing, and opened again from there. An entry being deleted is told as that
    /// (<see cref="DeletePending"/>), and one below a directory being deleted, where nothing is any more, as not there.
    /// </summary>
    /// <param name="path">The entry, fully qualified.</param>
    /// <param name="access">The rights asked for.</param>
    /// <param name="followed">Whether a link there is followed, as an open of what it leads to follows it, and that is asked; else the link is, as itself.</param>
    internal static int Asked(string path, uint access, bool followed = false)
    {
        // By its name in its folder where that can be held - the one a link there leads to, for Windows opens nothing relative to a
        // link - so Windows' own status is heard: of a file being deleted, Win32's open says only that access was denied.
        if (Path.GetDirectoryName(path) is { } folder && Path.GetFileName(path) is { Length: > 0 } name)
        {
            using var parent = Win32Files.OpenDirectory(folder);

            if (!parent.IsInvalid)
            {
                return Asked(parent, name);
            }

            // A directory being deleted refuses every open below it in the same words, and holds nothing any more: Windows deletes
            // none that is not empty, and makes nothing in one it deletes. So what is asked below it is asked of it, one
            // directory up at a time.
            if (Marshal.GetLastPInvokeError() == AccessDenied && WindowsHeld.Asked(folder, 0, followed: true) is DeletePending or FileNotFound or PathNotFound)
            {
                return PathNotFound;
            }
        }

        using var held = Win32Files.Open(path, 0, Win32Files.BackupSemantics);

        return held.IsInvalid ? Marshal.GetLastPInvokeError() : Asked(held, string.Empty);

        int Asked(SafeFileHandle from, string name)
        {
            var status = Create(from, name, access | Synchronize, ShareAll, OpenExisting, (followed ? 0 : OpenReparsePoint) | SynchronousIo, out var handle);
            handle.Dispose();

            return status switch
            {
                0 => 0,
                StatusDeletePending => DeletePending,
                _ => RtlNtStatusToDosError(status),
            };
        }
    }

    /// <summary>
    /// The system's error for the <paramref name="status"/> an open of an entry that must be there answered, by its name in a
    /// directory held: an entry being deleted, and whatever is asked of a directory that is or was, is there for nobody any
    /// more, so it is not found, as every other system says it - told by Windows' own status, which its error turns into a
    /// right denied. One that stands never answers so. An open that makes an entry keeps the denial, for Windows makes none
    /// while the one before it goes.
    /// </summary>
    /// <param name="status">What the open answered.</param>
    private static int ErrorOf(int status) => status == StatusDeletePending ? FileNotFound : RtlNtStatusToDosError(status);

    /// <summary>STATUS_DELETE_PENDING: the file is being deleted, and is gone once its last handle is closed; Win32 gives it ERROR_ACCESS_DENIED.</summary>
    private const int StatusDeletePending = unchecked((int)0xC0000056);

    /// <summary>ERROR_DELETE_PENDING: what <see cref="Asked"/> answers of a file being deleted, told apart from a right denied.</summary>
    internal const int DeletePending = 303;

    /// <inheritdoc/>
    public bool TellsHolds => true;

    /// <inheritdoc/>
    /// <remarks>Never: Windows says the long name itself (<see cref="KeptNameAt"/>).</remarks>
    public bool IsOnAWindowsMount(SafeFileHandle directory, WalkedPath path) => false;

    /// <inheritdoc/>
    public bool RefusesName(IOException refusal) => WindowsHolds.RefusesName(refusal);

    /// <inheritdoc/>
    public bool LeadsRound(IOException met) => WindowsHolds.LeadsRound(met);

    /// <summary>
    /// Renames what <paramref name="handle"/> holds to <paramref name="name"/> in the directory <paramref name="into"/> holds,
    /// replacing what is there only where <paramref name="replace"/> - a link there replaced as itself.
    /// </summary>
    private static void RenameHandle(SafeFileHandle handle, SafeFileHandle into, string name, bool replace, WalkedPath path, bool stays)
    {
        if (!Named(handle, into, name, FileRenameInformationEx, (replace ? ReplaceFlag : 0) | PosixFlag, path, unsupported: true, stays))
        {
            Named(handle, into, name, FileRenameInformation, replace ? 1u : 0u, path, stays: stays);
        }
    }

    /// <summary>
    /// Gives what <paramref name="handle"/> holds the name <paramref name="name"/> in the directory <paramref name="into"/>
    /// holds, by the information class <paramref name="informationClass"/> - a rename's, or a hard link's - with
    /// <paramref name="flags"/>; false where <paramref name="unsupported"/> and the volume takes no such class, so the caller
    /// gives the one it does. Inside MXC's container Windows takes no directory held for a name's place, by any handle and of
    /// either class (ERROR_INVALID_HANDLE, asked of MXC 1.3.0 on 2026-12-29): there, and nowhere else, one that
    /// <paramref name="stays"/> in the directory it is in is given its name alone, which goes by the file held, and one that goes to another its whole path
    /// (<see cref="ByPath"/>). A directory turned into a link since it was held is refused before either: Windows resolves no name in it by its handle.
    /// </summary>
    /// <exception cref="IOException">Something is there already, which is not replaced; or the system refused it.</exception>
    private static bool Named(SafeFileHandle handle, SafeFileHandle into, string name, int informationClass, uint flags, WalkedPath path, bool unsupported = false, bool stays = false)
    {
        var added = false;

        try
        {
            into.DangerousAddRef(ref added);

            var error = Rename(handle, into.DangerousGetHandle(), name, informationClass, flags);

            if (error == InvalidHandle && Platform.ProcessView.InAContainer)
            {
                error = stays ? Rename(handle, IntPtr.Zero, name, informationClass, flags) : ByPath(handle, into, name, informationClass, flags, path);
            }

            if (error != 0 && unsupported && Unsupported.Contains(error))
            {
                return false;
            }

            if (error is AlreadyExists or FileExists && (flags & ReplaceFlag) == 0)
            {
                throw new IOException($"'{path.Text}' is there already, and it is not replaced");
            }

            return error == 0 ? true : throw Failed(error, path.Text);
        }
        finally
        {
            if (added)
            {
                into.DangerousRelease();
            }
        }
    }

    /// <summary>
    /// Renames, or links, what <paramref name="handle"/> holds by the whole path the directory <paramref name="into"/> holds has at that moment: for a process inside
    /// Windows' container alone. A link put on the way in the instant between is followed, and what bounds it is the container, which lets nothing in it
    /// write a place outside the work's; where it led to another of the work's own, that is a failure said, never a success.
    /// </summary>
    /// <returns>Windows' error; 0 where it stands in that directory.</returns>
    /// <exception cref="IOException">It stands where a link on the way led.</exception>
    internal static int ByPath(SafeFileHandle handle, SafeFileHandle into, string name, int informationClass, uint flags, WalkedPath path)
    {
        var error = Rename(handle, IntPtr.Zero, Whole(into, name, path), informationClass, flags);

        if (error == 0)
        {
            InPlace(handle, into, name, path);
        }

        return error;
    }

    /// <summary>
    /// Looks, by the directory <paramref name="into"/> holds, that <paramref name="name"/> in it is what <paramref name="renamed"/> holds: by what tells each
    /// (<see cref="IdentityOf"/>), for another of that name may have stood there before. Where the volume tells none, it is not known to be.
    /// </summary>
    /// <exception cref="IOException">It is not: the directory at the path was another by then.</exception>
    internal static void InPlace(SafeFileHandle renamed, SafeFileHandle into, string name, WalkedPath path)
    {
        var status = Create(into, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var there);

        using (there)
        {
            if (status != 0 || Told(there) is not { } stands || Told(renamed) is not { } moved || !stands.AsSpan().SequenceEqual(moved))
            {
                throw new IOException($"'{path.Text}' is not known to be in its place: the directory it goes into became another while it was renamed, or a link, and what was renamed stands where that leads");
            }
        }
    }

    /// <summary>The whole path <paramref name="name"/> has in the directory <paramref name="into"/> holds, as the system's own calls read one.</summary>
    private static string Whole(SafeFileHandle into, string name, WalkedPath path)
    {
        var directory = OpenedFiles.FinalPath(into, path.Text);

        return NativeRoot + (directory.StartsWith(ShareRoot, StringComparison.Ordinal) ? "UNC" + directory[1..] : directory).TrimEnd('\\') + "\\" + name;
    }

    /// <summary>How the system's own calls write the root every drive and share is found from, and how a share's path begins.</summary>
    private const string NativeRoot = @"\??\";
    private const string ShareRoot = @"\\";

    /// <summary>
    /// NtSetInformationFile's rename or hard link of <paramref name="handle"/>: FILE_RENAME_INFORMATION, or
    /// FILE_LINK_INFORMATION, laid out alike - the flags, or the replace flag, padded to a pointer; the root directory; the
    /// name's length in bytes; the name, ended by a null. Called natively, as
    /// Win32's SetFileInformationByHandle makes a relative name a full path of the current directory's and refuses it beside
    /// a root directory. The error Windows gave, or 0 where it was done.
    /// </summary>
    private static int Rename(SafeFileHandle handle, IntPtr root, string name, int informationClass, uint flags)
    {
        var bytes = Encoding.Unicode.GetBytes(name);
        var named = IntPtr.Size * 2;
        var info = new byte[named + sizeof(uint) + bytes.Length + sizeof(char)];
        BinaryPrimitives.WriteUInt32LittleEndian(info, flags);

        if (IntPtr.Size == 8)
        {
            BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(IntPtr.Size), root.ToInt64());
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(IntPtr.Size), root.ToInt32());
        }

        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(named), bytes.Length);
        bytes.CopyTo(info, named + sizeof(uint));

        var status = NtSetInformationFile(handle, out _, info, (uint)info.Length, informationClass);

        return status == 0 ? 0 : RtlNtStatusToDosError(status);
    }

    /// <summary>A handle's attributes and its reparse tag: the one asking of what kind of entry is open.</summary>
    /// <param name="handle">A handle of the entry itself, open to read its attributes.</param>
    /// <param name="path">The entry, as a fault says it.</param>
    /// <exception cref="IOException">They could not be read (<see cref="Win32Files.FailedHeld"/>).</exception>
    internal static (uint Attributes, uint Tag) Tag(SafeFileHandle handle, string path) => Tag(handle, WalkedPath.Whole(path));

    /// <summary><see cref="Tag(SafeFileHandle, string)"/>, the entry as a walk made it: its text made only where a fault names it.</summary>
    private static (uint Attributes, uint Tag) Tag(SafeFileHandle handle, WalkedPath path)
    {
        var info = new byte[8];

        return GetFileInformationByHandleEx(handle, FileAttributeTagInfo, info, (uint)info.Length)
            ? (BinaryPrimitives.ReadUInt32LittleEndian(info), BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(4)))
            : throw Win32Files.FailedHeld(Marshal.GetLastPInvokeError(), path.Text);
    }

    /// <summary>Whether what has <paramref name="attributes"/> and <paramref name="tag"/> is a link: a reparse point that stands for another named entity.</summary>
    private static bool IsLink(uint attributes, uint tag) => (attributes & ReparsePointAttribute) != 0 && (tag & NameSurrogate) != 0;

    /// <summary>
    /// What a failed Windows call that reaches its entry by a name - of <paramref name="path"/>, from a handle that holds its
    /// directory - raises: a name no entry can have - characters or a form Windows takes in none, or more of them than a name
    /// holds - the refusal the walk tells apart from a place that is there and cannot be reached
    /// (<see cref="NoPathException"/>), as a held directory of the other systems raises it (<see cref="UnixHeld"/>); any
    /// other as the one reading of a failed Windows file call raises it
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>), of a call that takes no stop.
    /// </summary>
    private static Exception Failed(int error, string path)
        => error is NameTooLong || WindowsHolds.NamesNoEntry(error)
            ? new NoPathException(Win32Files.Said(error, path))
            : Win32Files.Failed(error, path, CancellationToken.None);

    /// <summary>NtCreateFile of <paramref name="name"/> in the directory <paramref name="parent"/> holds; the NTSTATUS it answered.</summary>
    private static int Create(SafeFileHandle parent, string name, uint access, uint share, uint disposition, uint options, out SafeFileHandle handle, uint more = 0)
    {
        var added = false;

        try
        {
            parent.DangerousAddRef(ref added);

            var (status, opened) = WithName(name, unicode =>
            {
                var attributes = new ObjectAttributes
                {
                    Length = Marshal.SizeOf<ObjectAttributes>(),
                    RootDirectory = parent.DangerousGetHandle(),
                    ObjectName = unicode,
                    Attributes = CaseInsensitive | more,
                };

                var answered = NtCreateFile(out var made, access, ref attributes, out _, IntPtr.Zero, NormalAttribute, share, disposition, options, IntPtr.Zero, 0);

                return (answered, made);
            });

            handle = opened;
            return status;
        }
        finally
        {
            if (added)
            {
                parent.DangerousRelease();
            }
        }
    }

    /// <summary>
    /// What <paramref name="call"/> answers, handed <paramref name="name"/> as a UNICODE_STRING in memory of its own, which is
    /// let go once it returns: the one way a name is handed to a native call here.
    /// </summary>
    private static T WithName<T>(string name, Func<IntPtr, T> call)
    {
        var text = Marshal.StringToHGlobalUni(name);
        var unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());

        try
        {
            Marshal.StructureToPtr(new UnicodeString { Length = (ushort)(name.Length * 2), MaximumLength = (ushort)(name.Length * 2), Buffer = text }, unicode, fDeleteOld: false);

            return call(unicode);
        }
        finally
        {
            Marshal.FreeHGlobal(unicode);
            Marshal.FreeHGlobal(text);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    /// <summary><c>FileProcessIdsUsingFileInformation</c>: the processes that have a file open.</summary>
    private const int ProcessIdsUsingFile = 47;

    /// <summary>STATUS_INFO_LENGTH_MISMATCH: the room given is too small for what the class answers.</summary>
    private const int TooSmall = unchecked((int)0xC0000004);

    /// <summary>
    /// The ids of the processes that have the entry at <paramref name="path"/> open, this one's among them, for it is opened to ask;
    /// none where it cannot be opened or its file system does not say.
    /// </summary>
    /// <param name="path">The entry, fully qualified.</param>
    internal static IReadOnlyList<int> ProcessesAt(string path)
    {
        using var handle = Win32Files.Open(path, ReadAttributes, Win32Files.BackupSemantics);

        if (handle.IsInvalid)
        {
            return [];
        }

        // The count, padded to a pointer, then that many ids, each as wide as a pointer.
        for (var room = 64 * IntPtr.Size; ; room *= 2)
        {
            var answer = new byte[room];
            var status = NtQueryInformationFile(handle, out _, answer, (uint)room, ProcessIdsUsingFile);

            if (status == TooSmall)
            {
                continue;
            }

            return status < 0 ? []
                : [.. Enumerable.Range(1, BitConverter.ToInt32(answer)).Select(at => IntPtr.Size == 8 ? (int)BitConverter.ToInt64(answer, at * 8) : BitConverter.ToInt32(answer, at * 4))];
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public IntPtr Status;
        public IntPtr Information;
    }

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtCreateFile(
        out SafeFileHandle handle,
        uint access,
        ref ObjectAttributes attributes,
        out IoStatusBlock status,
        IntPtr allocationSize,
        uint fileAttributes,
        uint share,
        uint disposition,
        uint options,
        IntPtr extendedAttributes,
        uint extendedAttributesLength);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtSetInformationFile(SafeFileHandle handle, out IoStatusBlock status, byte[] information, uint length, int informationClass);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryInformationFile(SafeFileHandle handle, out IoStatusBlock status, byte[] information, uint length, int informationClass);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryDirectoryFile(
        SafeFileHandle handle,
        IntPtr eventHandle,
        IntPtr apcRoutine,
        IntPtr apcContext,
        out IoStatusBlock status,
        byte[] information,
        uint length,
        int informationClass,
        [MarshalAs(UnmanagedType.U1)] bool returnSingleEntry,
        IntPtr fileName,
        [MarshalAs(UnmanagedType.U1)] bool restartScan);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RtlNtStatusToDosError(int status);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, byte[] information, uint size);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, byte[] information, uint size);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle volumeHint, byte[] fileId, uint access, uint share, IntPtr security, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
