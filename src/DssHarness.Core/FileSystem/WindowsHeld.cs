using System.Buffers.Binary;
using System.ComponentModel;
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
/// where a link leads and the name the system keeps for one are read by its handle opened as itself, so what a walk
/// passes through is never a path looked up again, and a link to another machine is never followed to say.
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

    /// <summary>FILE_FLAG_OPEN_REPARSE_POINT: Win32's flag for what <see cref="OpenReparsePoint"/> asks of NtCreateFile.</summary>
    private const uint OpenReparsePointFlag = 0x00200000;

    private const uint CaseInsensitive = 0x40;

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

    /// <summary>FILE_DISPOSITION_FLAG_DELETE, _POSIX_SEMANTICS and _IGNORE_READONLY_ATTRIBUTE.</summary>
    private const uint DeletePosix = 0x1 | 0x2 | 0x10;

    /// <summary>FILE_RENAME_FLAG_REPLACE_IF_EXISTS and FILE_RENAME_FLAG_POSIX_SEMANTICS.</summary>
    private const uint ReplaceFlag = 0x1;
    private const uint PosixFlag = 0x2;

    private const int FileNotFound = 2;
    private const int PathNotFound = 3;
    private const int AccessDenied = 5;
    private const int SharingViolation = 32;
    private const int NoMoreFiles = 18;
    private const int FileExists = 80;
    private const int DirectoryNotEmpty = 145;
    private const int AlreadyExists = 183;
    private const int NotADirectoryError = 267;

    /// <summary>What a volume or a Windows that cannot take a call's class answers: ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED, ERROR_INVALID_PARAMETER.</summary>
    private static readonly int[] Unsupported = [1, 50, 87];

    /// <inheritdoc/>
    public SafeFileHandle OpenAnchor(string path)
    {
        var handle = CreateFileW(Win32Files.Extended(Path.GetFullPath(path)), ListDirectory | Traverse | ReadAttributes | Synchronize, ShareAll, IntPtr.Zero, 3, Win32Files.BackupSemantics, IntPtr.Zero);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw Failed(error, path);
        }

        return handle;
    }

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => Opened(parent, name, path, passing: false);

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
    /// reads it, to pass through it and name it alone - which reads nothing of it, and so is refused by no sharing.
    /// </remarks>
    public HeldOpen OpenToPass(SafeFileHandle parent, string name, string path) => Opened(parent, name, path, passing: true);

    /// <summary>
    /// The directory <paramref name="name"/> of <paramref name="parent"/> opened as itself, and as a directory alone
    /// (<c>FILE_DIRECTORY_FILE</c>), so a file there is never opened as one: to be listed, and where
    /// <paramref name="passing"/> and that is refused, to pass through it and be named alone. What is there instead is
    /// asked how it stands.
    /// </summary>
    private HeldOpen Opened(SafeFileHandle parent, string name, string path, bool passing)
    {
        const uint options = DirectoryFile | OpenReparsePoint | SynchronousIo | ForBackup;

        var status = Create(parent, name, ListDirectory | Traverse | ReadAttributes | Synchronize, ShareAll, OpenExisting, options, out var handle);

        if (passing && status != 0 && RtlNtStatusToDosError(status) is AccessDenied or SharingViolation)
        {
            handle.Dispose();
            status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, options, out handle);
        }

        if (status != 0)
        {
            handle.Dispose();
            var error = RtlNtStatusToDosError(status);

            return error is FileNotFound or PathNotFound ? HeldOpen.Missing
                : error == NotADirectoryError ? HeldOpen.Not(HeldStanding.KindOf(StandingAt(parent, name, path)))
                : throw Failed(error, path);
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
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path)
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
            throw Failed(error, path);
        }

        // Made by someone else in the meantime: opened as any directory on the way is, a link put there refused.
        var opened = OpenDirectory(parent, name, path);

        return opened.Handle ?? throw HeldDirectory.NotADirectory(opened.Kind, path, path);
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
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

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

        return !wait && error == LockViolation ? false : throw Failed(error, path);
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
            throw Failed(Marshal.GetLastPInvokeError(), path);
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
    public PathKind KindOf(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = RtlNtStatusToDosError(status);

                return error is FileNotFound or PathNotFound ? PathKind.None : throw Failed(error, path);
            }

            var (attributes, tag) = Tag(handle, path);

            return IsLink(attributes, tag) ? PathKind.Link
                : (attributes & DirectoryAttribute) != 0 ? PathKind.Directory
                : PathKind.File;
        }
    }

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

                return error == NoMoreFiles ? entries : throw Failed(error, path);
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
    public SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, GenericRead | ReadAttributes | Synchronize, ShareAll, OpenExisting, NonDirectoryFile | OpenReparsePoint | SynchronousIo | SequentialOnly, out var handle);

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
    public SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path)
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
    public void KeepMode(SafeFileHandle parent, string name, SafeFileHandle written)
    {
        // Nothing to keep: a file written in place of another takes its directory's access, as the one it replaces did.
    }

    /// <inheritdoc/>
    public void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
        => RenameHandle(written, parent, name, replace: true, path);

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
    {
        var status = Create(fromParent, fromName, Delete | ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                throw Failed(RtlNtStatusToDosError(status), from);
            }

            RenameHandle(handle, toParent, toName, replace, to);
        }
    }

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, string name, bool directory, string path)
    {
        var status = Create(parent, name, Delete | ReadAttributes | WriteAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = RtlNtStatusToDosError(status);

                throw error is FileNotFound or PathNotFound ? new FileNotFoundException($"Could not find '{path}'.", path) : Failed(error, path);
            }

            var (attributes, tag) = Tag(handle, path);
            var isDirectory = (attributes & DirectoryAttribute) != 0 && !IsLink(attributes, tag);

            // A volume mounted on a directory is the same kind of entry as a junction, and removing it would unmount it:
            // never done here, told by the entry that is held.
            if (tag == WindowsLinks.MountPointTag && (attributes & ReparsePointAttribute) != 0 && WindowsJunctions.IsMountedVolume(handle, path))
            {
                throw new JunctionRemovalException(path, HeldDirectory.MountedThere, []);
            }

            if (isDirectory != directory)
            {
                throw isDirectory ? new HeldIsADirectoryException(path) : new HeldNotADirectoryException(path);
            }

            var info = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(info, DeletePosix);

            if (SetFileInformationByHandle(handle, FileDispositionInfoEx, info, (uint)info.Length))
            {
                return;
            }

            var error2 = Marshal.GetLastPInvokeError();

            if (error2 == DirectoryNotEmpty)
            {
                throw new HeldNotEmptyException(path);
            }

            if (!Unsupported.Contains(error2))
            {
                throw Failed(error2, path);
            }

            // A volume that takes no POSIX removal: the read-only mark cleared through the handle, then Windows' own.
            if ((attributes & ReadOnlyAttribute) != 0)
            {
                var basic = new byte[40];
                BinaryPrimitives.WriteUInt32LittleEndian(basic.AsSpan(32), (attributes & ~ReadOnlyAttribute) == 0 ? NormalAttribute : attributes & ~ReadOnlyAttribute);

                if (!SetFileInformationByHandle(handle, FileBasicInfo, basic, (uint)basic.Length))
                {
                    throw Failed(Marshal.GetLastPInvokeError(), path);
                }
            }

            if (!SetFileInformationByHandle(handle, FileDispositionInfo, [1], 1))
            {
                var error3 = Marshal.GetLastPInvokeError();
                throw error3 == DirectoryNotEmpty ? new HeldNotEmptyException(path) : Failed(error3, path);
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Never: a volume mounted on a directory is a reparse point, which is never held as a directory here - opened, it is
    /// answered as a link - and its removal as an entry is refused (<see cref="Remove(SafeFileHandle, string, bool, string)"/>), the volume never unmounted.
    /// </remarks>
    public bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path) => false;

    /// <inheritdoc/>
    /// <remarks>
    /// Its volume's serial number and its 128-bit file id (<c>FILE_ID_INFO</c>); none on a volume that keeps no such id - FAT,
    /// a share that does not pass it on.
    /// </remarks>
    public byte[]? IdentityOf(SafeFileHandle directory, string path)
    {
        var info = new byte[24];

        return GetFileInformationByHandleEx(directory, FileIdInfo, info, (uint)info.Length) && info.AsSpan(8).ContainsAnyExcept((byte)0) ? info : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By its file id on the volume the directory below is on (<c>OpenFileById</c>), as itself: the very directory it was,
    /// wherever it stands now, its volume's serial number checked as it was.
    /// </remarks>
    public SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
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
            throw Failed(error, path);
        }

        if (IdentityOf(handle, path) is { } reached && reached.AsSpan().SequenceEqual(identity))
        {
            return handle;
        }

        handle.Dispose();
        throw new IOException($"'{path}' is no longer the directory a directory walked below it stood in: it was replaced while that was walked, so nothing more is done through it");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By its handle opened as itself, what is kept on it read through that (<c>FSCTL_GET_REPARSE_POINT</c>): never by a path,
    /// which Windows follows. A name surrogate Windows keeps no symbolic link and no junction in - one a filter of its own
    /// follows - leads to no place that can be told.
    /// </remarks>
    public LinkTarget? LinkAt(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = RtlNtStatusToDosError(status);

                return error is FileNotFound or PathNotFound ? null : throw Failed(error, path);
            }

            var (attributes, tag) = Tag(handle, path);

            if (!IsLink(attributes, tag))
            {
                return null;
            }

            var data = new byte[Win32Files.ReparsePointSize];
            var read = Win32Files.ReadReparsePoint(handle, data, out var length);

            return read != 0
                ? throw new IOException($"The link at '{path}' could not be read: {new Win32Exception(read).Message}")
                : WindowsLinks.Parse(data.AsSpan(0, length), path) ?? new LinkTarget(path, LinkTargetKind.NoPlace);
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
                var error = RtlNtStatusToDosError(status);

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
            throw Failed(Marshal.GetLastPInvokeError(), path);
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
                var error = RtlNtStatusToDosError(status);

                throw error == AccessDenied && StandingAt(parent, name, path) is { Directory: true } ? new IOException($"'{path}' is a directory, which is never hard-linked")
                    : Failed(error, path);
            }

            Named(handle, into, newName, FileLinkInformation, 0, path);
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
    /// <paramref name="parent"/> as itself for its attributes alone, nothing of it read; NTFS keeps a sequence number in each
    /// id, so a file made anew in a record the volume gave again is told from the one that had it.
    /// </remarks>
    public byte[]? EntryIdentityOf(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            if (status != 0)
            {
                var error = RtlNtStatusToDosError(status);

                return error is FileNotFound or PathNotFound ? null : throw Failed(error, path);
            }

            return IdentityOf(handle, path);
        }
    }

    /// <inheritdoc/>
    public string NameAt(SafeFileHandle parent, string name, string path)
    {
        var status = Create(parent, name, ReadAttributes | Synchronize, ShareAll, OpenExisting, OpenReparsePoint | SynchronousIo | ForBackup, out var handle);

        using (handle)
        {
            return status == 0 ? OpenedFiles.FinalPath(handle) : throw Failed(RtlNtStatusToDosError(status), path);
        }
    }

    /// <inheritdoc/>
    public string FinalPathOf(SafeFileHandle handle, string path) => OpenedFiles.FinalPath(handle);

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

            return status == 0 ? 0 : RtlNtStatusToDosError(status);
        });

    /// <inheritdoc/>
    public bool TellsHolds => true;

    /// <summary>
    /// Renames what <paramref name="handle"/> holds to <paramref name="name"/> in the directory <paramref name="into"/> holds,
    /// replacing what is there only where <paramref name="replace"/> - a link there replaced as itself.
    /// </summary>
    private static void RenameHandle(SafeFileHandle handle, SafeFileHandle into, string name, bool replace, string path)
    {
        if (!Named(handle, into, name, FileRenameInformationEx, (replace ? ReplaceFlag : 0) | PosixFlag, path, unsupported: true))
        {
            Named(handle, into, name, FileRenameInformation, replace ? 1u : 0u, path);
        }
    }

    /// <summary>
    /// Gives what <paramref name="handle"/> holds the name <paramref name="name"/> in the directory <paramref name="into"/>
    /// holds, by the information class <paramref name="informationClass"/> - a rename's, or a hard link's - with
    /// <paramref name="flags"/>; false where <paramref name="unsupported"/> and the volume takes no such class, so the caller
    /// gives the one it does.
    /// </summary>
    /// <exception cref="IOException">Something is there already, which is not replaced; or the system refused it.</exception>
    private static bool Named(SafeFileHandle handle, SafeFileHandle into, string name, int informationClass, uint flags, string path, bool unsupported = false)
    {
        var added = false;

        try
        {
            into.DangerousAddRef(ref added);

            var error = Rename(handle, into.DangerousGetHandle(), name, informationClass, flags);

            if (error != 0 && unsupported && Unsupported.Contains(error))
            {
                return false;
            }

            if (error is AlreadyExists or FileExists && (flags & ReplaceFlag) == 0)
            {
                throw new IOException($"'{path}' is there already, and it is not replaced");
            }

            return error == 0 ? true : throw Failed(error, path);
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

    /// <summary>A handle's attributes and its reparse tag.</summary>
    private static (uint Attributes, uint Tag) Tag(SafeFileHandle handle, string path)
    {
        var info = new byte[8];

        return GetFileInformationByHandleEx(handle, FileAttributeTagInfo, info, (uint)info.Length)
            ? (BinaryPrimitives.ReadUInt32LittleEndian(info), BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(4)))
            : throw Failed(Marshal.GetLastPInvokeError(), path);
    }

    /// <summary>Whether what has <paramref name="attributes"/> and <paramref name="tag"/> is a link: a reparse point that stands for another named entity.</summary>
    private static bool IsLink(uint attributes, uint tag) => (attributes & ReparsePointAttribute) != 0 && (tag & NameSurrogate) != 0;

    /// <summary>What a failed Windows call on <paramref name="path"/> raises, as the runtime's own file calls raise it.</summary>
    private static Exception Failed(int error, string path)
    {
        var words = new Win32Exception(error).Message;

        return error switch
        {
            FileNotFound => new FileNotFoundException($"Could not find '{path}': {words}", path),
            PathNotFound or NotADirectoryError => new DirectoryNotFoundException($"Could not find a part of the path '{path}': {words}"),
            AccessDenied => new UnauthorizedAccessException($"Access to the path '{path}' is denied: {words}"),
            _ => new IOException($"'{path}': {words}", error),
        };
    }

    /// <summary>NtCreateFile of <paramref name="name"/> in the directory <paramref name="parent"/> holds; the NTSTATUS it answered.</summary>
    private static int Create(SafeFileHandle parent, string name, uint access, uint share, uint disposition, uint options, out SafeFileHandle handle)
    {
        var added = false;
        var text = Marshal.StringToHGlobalUni(name);
        var unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());

        try
        {
            parent.DangerousAddRef(ref added);

            Marshal.StructureToPtr(new UnicodeString { Length = (ushort)(name.Length * 2), MaximumLength = (ushort)(name.Length * 2), Buffer = text }, unicode, fDeleteOld: false);

            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                RootDirectory = parent.DangerousGetHandle(),
                ObjectName = unicode,
                Attributes = CaseInsensitive,
            };

            return NtCreateFile(out handle, access, ref attributes, out _, IntPtr.Zero, NormalAttribute, share, disposition, options, IntPtr.Zero, 0);
        }
        finally
        {
            if (added)
            {
                parent.DangerousRelease();
            }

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
