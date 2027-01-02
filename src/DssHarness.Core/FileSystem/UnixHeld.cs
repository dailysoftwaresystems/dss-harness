using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using DssHarness.Core.Results;
using static DssHarness.Core.Platform.UnixErrors;
using static DssHarness.Core.Platform.UnixFileTypes;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// <see cref="HeldDirectory"/> on Linux and macOS: every entry opened, made, removed or renamed relative to a directory's
/// descriptor by the C library's <c>*at</c> calls, never by a path looked up again - <c>openat</c> with
/// <c>O_NOFOLLOW</c>, <c>mkdirat</c>, <c>unlinkat</c>, <c>renameat</c> (<c>renameat2</c>'s <c>RENAME_NOREPLACE</c> on
/// Linux, <c>renameatx_np</c>'s <c>RENAME_EXCL</c> on macOS, where a rename is to replace nothing) - and what a descriptor
/// holds read by the runtime's own System.Native (<c>SystemNative_FStat</c>), whose status keeps the type's bits as POSIX
/// writes them. What a walk passes through is opened for that alone - on Linux by <c>O_PATH</c>, which opens nothing of
/// it, and on macOS, where this process may not read it, by <c>O_SEARCH</c>, which asks to search it alone - an entry is
/// asked how it stands without being opened (<see cref="UnixFiles.StandingAt(SafeFileHandle, string, string)"/>), a
/// link read by <c>readlinkat</c>, and a directory listed through the descriptor held itself, no name looked up in it to
/// list it and no entry of it asked anything - on Linux by the runtime's own listing of the descriptor's link under
/// <c>/proc</c>, on macOS by a duplicate of the descriptor read by <c>fdopendir</c> - so one this process may list and not
/// search is listed alike on both. An
/// entry is told by its inode, its device and inode read without opening it, and linked as itself into a mirror, a link
/// made again by <c>symlinkat</c> (<see cref="TreeMirror"/>).
/// </summary>
/// <remarks>
/// The flags of <c>open</c> differ between the systems and, on Linux, between architectures: ARM's and POWER's
/// <c>O_DIRECTORY</c> and <c>O_NOFOLLOW</c> are not the generic ones. <c>openat</c> takes the mode of a file it makes as a
/// C variadic argument, which Apple's arm64 calling convention reads from the stack and not from a register as every other
/// does: <see cref="MadeAt"/> alone passes one, where each reads it, so a file has its mode from the moment it is made.
/// </remarks>
[UnsupportedOSPlatform("windows")]
internal sealed class UnixHeld : IHeldNative
{
    private const int ReadOnly = 0;
    private const int WriteOnly = 1;
    private const int ReadWrite = 2;

    /// <summary>flock's LOCK_SH, LOCK_EX, LOCK_NB and LOCK_UN, the same on Linux and macOS.</summary>
    private const int LockShared = 1;
    private const int LockExclusive = 2;
    private const int LockAtOnce = 4;
    private const int LockLetGo = 8;

    /// <summary>SEEK_SET as System.Native takes it (<c>PAL_SEEK_SET</c>): an offset from the start.</summary>
    private const int FromStart = 0;

    private static readonly bool OnMac = OperatingSystem.IsMacOS();

    /// <summary>O_NONBLOCK: an open of a pipe never waits for a writer.</summary>
    private static readonly int NonBlocking = OnMac ? 0x4 : 0x800;

    private static readonly int Create = OnMac ? 0x200 : 0x40;

    private static readonly int Exclusive = OnMac ? 0x800 : 0x80;

    private static readonly int NoControllingTerminal = OnMac ? 0x20000 : 0x100;

    private static readonly int CloseOnExec = OnMac ? 0x1000000 : 0x80000;

    private static readonly bool ArmLayout = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm or Architecture.Ppc64le;

    private static readonly int OnlyDirectory = OnMac ? 0x100000 : ArmLayout ? 0x4000 : 0x10000;

    private static readonly int NoFollow = OnMac ? 0x100 : ArmLayout ? 0x8000 : 0x20000;

    private static readonly int RemoveDirectoryFlag = OnMac ? 0x80 : 0x200;

    /// <summary>AT_EACCESS: <c>faccessat</c> checks by the effective ids, as an open is checked.</summary>
    private static readonly int EffectiveIds = OnMac ? 0x10 : 0x200;

    /// <summary>F_OK: <c>faccessat</c> asks only that the name be reached.</summary>
    private const int Reachable = 0;

    /// <summary>O_PATH, Linux's, the same on every architecture .NET runs on: a descriptor that names a place and opens nothing of it.</summary>
    private const int OnlyPath = 0x200000;

    /// <summary>O_EVTONLY, macOS's: a descriptor that reads nothing, and keeps no volume from being unmounted.</summary>
    private const int EventsOnly = 0x8000;

    /// <summary>
    /// O_SEARCH, macOS's - O_EXEC (0x40000000) with O_DIRECTORY (0x00100000), as its <c>fcntl.h</c> spells it: a directory
    /// opened to look names up in alone, which asks the right to search it and not to read it.
    /// </summary>
    private const int SearchOnly = 0x40000000 | 0x00100000;

    /// <summary>The size of Linux's struct statx, the same on every architecture.</summary>
    private const int StatxSize = 256;

    /// <summary>AT_SYMLINK_NOFOLLOW: with <see cref="UnixFiles.EmptyPath"/>, statx asks of the descriptor itself, and follows nothing.</summary>
    private const int NoFollowLinks = 0x100;

    /// <summary>STATX_ATTR_MOUNT_ROOT: the directory is the root of a mount.</summary>
    private const ulong MountRootAttribute = 0x2000;

    /// <inheritdoc/>
    public SafeFileHandle OpenAnchor(string path)
    {
        var descriptor = Open(path, ReadOnly | OnlyDirectory | CloseOnExec);

        return descriptor >= 0 ? Owned(descriptor) : throw Failed(Marshal.GetLastPInvokeError(), path);
    }

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => OpenDirectory(parent, name, WalkedPath.Whole(path));

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, string name, WalkedPath path)
    {
        var descriptor = At(parent, name, ReadOnly | OnlyDirectory | NoFollow | CloseOnExec | NonBlocking);

        if (descriptor >= 0)
        {
            return HeldOpen.Of(Owned(descriptor));
        }

        var error = Marshal.GetLastPInvokeError();

        // Linux answers ENOTDIR for a link opened as a directory not to be followed, macOS ELOOP: either way, what is there is
        // told by how it stands itself, the path made where a fault names it alone: a way made is missing at each step of it.
        return NotOpened(error, StandingAt(parent, name, path), path);
    }

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path)
    {
        var descriptor = AtBytes(parent, name, ReadOnly | OnlyDirectory | NoFollow | CloseOnExec | NonBlocking);

        if (descriptor >= 0)
        {
            return HeldOpen.Of(Owned(descriptor));
        }

        var error = Marshal.GetLastPInvokeError();

        return NotOpened(error, StandingAt(parent, name, path), path);
    }

    /// <summary>
    /// What opening an entry as a directory to hold or to pass through answered, where it opened nothing: nothing is there, or
    /// what is there instead - told by how it stands (<paramref name="standing"/>), never by opening it, as a device opened
    /// can act as it is opened.
    /// </summary>
    /// <param name="error">The error the system set.</param>
    /// <param name="standing">How the entry stands itself, where anything is there.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    private static HeldOpen NotOpened(int error, HeldStanding? standing, string path) => NotOpened(error, standing, WalkedPath.Whole(path));

    /// <summary><see cref="NotOpened(int, HeldStanding?, string)"/>, the entry as a walk made it: its text made only where a fault names it.</summary>
    /// <param name="error">The error the system set.</param>
    /// <param name="standing">How the entry stands itself, where anything is there.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    private static HeldOpen NotOpened(int error, HeldStanding? standing, WalkedPath path)
        => error == NoSuchEntry ? HeldOpen.Missing
            : error == NotADirectory || error == Loop ? HeldOpen.Not(HeldStanding.KindOf(standing))
            : throw Failed(error, path.Text);

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path) => MakeDirectory(parent, name, WalkedPath.Whole(path));

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, WalkedPath path)
    {
        if (MakeDirectoryAt(parent, name, 0x1FF) != 0)
        {
            var error = Marshal.GetLastPInvokeError();

            if (error != Exists)
            {
                throw Failed(error, path.Text);
            }
        }

        // Made, or made by someone else in the meantime: opened as any directory on the way is, a link put there refused.
        var opened = OpenDirectory(parent, name, path);

        return opened.Handle ?? throw HeldDirectory.NotADirectory(opened.Kind, path.Text, path.Text);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By how it stands itself (<see cref="StandingAt(SafeFileHandle, string, string)"/>), never by opening it: a device opened can act as it is opened, and a
    /// file this user may not open is a file all the same.
    /// </remarks>
    public PathKind KindOf(SafeFileHandle parent, string name, string path) => HeldStanding.KindOf(StandingAt(parent, name, path));

    /// <inheritdoc/>
    public IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
    {
        // Through the descriptor held, never a name looked up in the directory - which needs the right to search it, where a
        // listing needs the right to read it alone. On Linux the descriptor's own link under /proc names the directory it
        // holds, whatever was put at its path since, in a path as short however deep it is - and opens one held by O_PATH,
        // which reads nothing, to read it. On macOS, whose descriptors have no such link and whose path for one is bounded
        // by MAXPATHLEN, the descriptor held is read itself, by a duplicate of it.
        return OperatingSystem.IsLinux() ? LinuxEntries(directory, path) : MacEntries(directory, path);
    }

    /// <summary>
    /// The entries of the directory <paramref name="directory"/> holds, on Linux: listed through its descriptor's link
    /// under <c>/proc</c> by the runtime's own listing, each with the type the listing gives - or, where the file system
    /// gives none, how it stands itself (<see cref="StandingAt(SafeFileHandle, string, string)"/>), asked by its name only where that is UTF-8, as the
    /// system takes it (<see cref="HeldName.Of(byte[], PathKind)"/>). Nothing is asked of a link in it: the runtime's own
    /// enumeration would ask the system what each leads to, following it. The link opens the directory the descriptor holds
    /// again, by no name in it, so one this process may list and not search is listed; a fault names the directory.
    /// </summary>
    private List<HeldName> LinuxEntries(SafeFileHandle directory, string path)
        => [.. UnixFiles.Listed(OpenedFiles.DescriptorPath(directory), path).Select(entry => HeldName.Of(entry.Name, entry.Type switch
        {
            4 => PathKind.Directory,
            10 => PathKind.Link,
            0 when HeldName.Of(entry.Name, PathKind.File) is { Told: true } told
                => HeldStanding.KindOf(StandingAt(directory, told.Name, Path.Join(path, told.Name))),
            _ => PathKind.File,
        }))];

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux by <c>O_PATH</c>, which opens nothing of it: a directory this process may pass through and not list is held
    /// too. On macOS as a directory is held to list it, a pipe never waited on - and where this process may not read it,
    /// by <c>O_SEARCH</c>, which asks the right to search it alone (<c>KAUTH_VNODE_SEARCH</c>), as the system passes
    /// through it: so a directory this process may search and not list - mode 0111 - is held, its names looked up as the
    /// system looks them up. What is there instead is asked how it stands, never opened: <c>O_DIRECTORY</c> refuses it
    /// before anything of it is.
    /// </remarks>
    public HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
    {
        var descriptor = At(parent, name, (OperatingSystem.IsLinux() ? OnlyPath : ReadOnly | NonBlocking) | OnlyDirectory | NoFollow | CloseOnExec);

        if (descriptor < 0 && OnMac && Marshal.GetLastPInvokeError() == NoAccess)
        {
            descriptor = At(parent, name, SearchOnly | NoFollow | CloseOnExec);
        }

        if (descriptor >= 0)
        {
            return HeldOpen.Of(Owned(descriptor));
        }

        var error = Marshal.GetLastPInvokeError();

        // Linux answers ENOTDIR for a link opened as a directory not to be followed, macOS ELOOP. The path is made where a
        // fault names it alone, as a link met at every step is asked how it stands here.
        return NotOpened(error, StandingAt(parent, name, path), path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>readlinkat</c>, what the link says byte for byte, read again with more room where it fills what it was given;
    /// read as <see cref="LinkPaths.TargetFrom"/> reads it.
    /// </remarks>
    public LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path)
        => LinkSays(parent, name, path) is { } said ? LinkPaths.TargetFrom(said) : null;

    /// <summary>
    /// What the link <paramref name="name"/> of <paramref name="parent"/> says, byte for byte; null where no link is there,
    /// or nothing is.
    /// </summary>
    private byte[]? LinkSays(SafeFileHandle parent, string name, string path) => LinkSays(parent, name, WalkedPath.Whole(path));

    /// <summary><see cref="LinkSays(SafeFileHandle, string, string)"/>, the link as a walk made it: its text made only where a fault names it.</summary>
    private byte[]? LinkSays(SafeFileHandle parent, string name, WalkedPath path)
    {
        var added = false;

        try
        {
            parent.DangerousAddRef(ref added);

            for (var room = UnixFiles.LongestPath; ; room *= 2)
            {
                var buffer = new byte[room];
                var read = ReadLinkAt(Descriptor(parent), name, buffer, (nuint)buffer.Length);

                if (read < 0)
                {
                    var error = Marshal.GetLastPInvokeError();

                    // EINVAL: what is there is no link.
                    return error is Invalid or NoSuchEntry ? null : throw Failed(error, path.Text);
                }

                if (read < buffer.Length)
                {
                    return buffer[..(int)read];
                }
            }
        }
        finally
        {
            if (added)
            {
                parent.DangerousRelease();
            }
        }
    }

    /// <inheritdoc/>
    public bool WaitsOnOpens => true;

    /// <inheritdoc/>
    /// <remarks>Never: a link here is of no kind but a link's, whatever it leads to.</remarks>
    public bool LinksKeepAKind => false;

    /// <inheritdoc/>
    /// <remarks>Never: a directory's entry keeps its name, its inode's number and its kind.</remarks>
    public bool ListsStandings => false;

    /// <inheritdoc/>
    public bool ListsLetContainersIn => false;

    /// <inheritdoc/>
    public void CloseToContainers(SafeFileHandle parent, string name, WalkedPath path)
    {
        // No container is let in by an entry's own list here.
    }

    /// <inheritdoc/>
    public void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
    {
        if (Kept(parent, from => Kept(into, to => LinkEntry(from, name, to, newName, 0))) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    public void MakeLink(SafeFileHandle parent, string target, string name, string path)
    {
        // The target is given to the system as a name in a C string: a NUL in it would end it early, naming another place.
        if (target.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{target}' holds a character no path can: what a link says is one name to the system.", nameof(target));
        }

        if (Kept(parent, from => MakeLinkAt(target, from, name)) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    public void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
    {
        var said = LinkSays(parent, name, path) ?? throw Failed(NoSuchEntry, path);

        if (Kept(into, to => MakeLinkSaying([.. said, 0], to, newName)) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    public byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path) => UnixFiles.EntryIdentityAt(parent, name, path);

    /// <inheritdoc/>
    public ReadOnlySpan<byte> ToldAtOnce(byte[] identity) => UnixFiles.DeviceAndInodeOf(identity);

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, byte[] name, string path)
    {
        if (Kept(parent, at => MkdirAtByBytes(at, UnixFiles.Spoken(name), 0x1FF)) != 0)
        {
            var error = Marshal.GetLastPInvokeError();

            if (error != Exists)
            {
                throw Failed(error, path);
            }
        }

        // Made, or made by someone else in the meantime: opened as any directory on the way is, a link put there refused.
        var opened = OpenDirectory(parent, name, path);

        return opened.Handle ?? throw HeldDirectory.NotADirectory(opened.Kind, path, path);
    }

    /// <inheritdoc/>
    /// <remarks>On Linux by a descriptor of the entry itself opened with <c>O_PATH</c>, which opens nothing of it; on macOS by <c>fstatat</c> with the bytes.</remarks>
    public byte[]? EntryIdentityOf(SafeFileHandle parent, byte[] name, string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return UnixFiles.IdentityAt(parent, name, path);
        }

        var descriptor = AtBytes(parent, name, OnlyPath | NoFollow | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            return error == NoSuchEntry ? null : throw Failed(error, path);
        }

        using var opened = Owned(descriptor);

        return IdentityOf(opened, WalkedPath.Whole(path));
    }

    /// <inheritdoc/>
    public void Link(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path)
    {
        if (Kept(parent, from => Kept(into, to => LinkEntryFromBytes(from, UnixFiles.Spoken(name), to, newName, 0))) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    public void CopyLink(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path)
    {
        var said = LinkSays(parent, name, path) ?? throw Failed(NoSuchEntry, path);

        if (Kept(into, to => MakeLinkSaying([.. said, 0], to, newName)) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    public byte[]? LinkSays(SafeFileHandle parent, byte[] name, string path)
    {
        var spoken = UnixFiles.Spoken(name);

        for (var room = UnixFiles.LongestPath; ; room *= 2)
        {
            var buffer = new byte[room];
            var read = Kept(parent, at => ReadLinkAtByBytes(at, spoken, buffer, (nuint)buffer.Length));

            if (read < 0)
            {
                var error = Marshal.GetLastPInvokeError();

                // EINVAL: what is there is no link.
                return error is Invalid or NoSuchEntry ? null : throw Failed(error, path);
            }

            if (read < buffer.Length)
            {
                return buffer[..(int)read];
            }
        }
    }

    /// <inheritdoc/>
    public SafeFileHandle OpenFile(SafeFileHandle parent, byte[] name, string path)
    {
        RefuseUnopened(parent, name, path);

        var descriptor = AtBytes(parent, name, ReadOnly | NoFollow | NonBlocking | NoControllingTerminal | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            throw error == Loop ? new LinkOnTheWayException(path, path) : Failed(error, path);
        }

        var handle = Owned(descriptor);

        try
        {
            UnixFiles.RequireRegular(handle, path);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, byte[] toName, string from, string to)
    {
        var spoken = UnixFiles.Spoken(toName);

        if (Kept(fromParent, at => Kept(toParent, into => RenameAtToBytes(at, fromName, into, spoken))) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), from);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>fsync</c> of its descriptor, which on Linux and macOS a directory opened to read takes as a file does - on macOS
    /// by <c>fcntl(F_FULLFSYNC)</c> first, which Apple's <c>fsync(2)</c> documents as what asks the drive to write its own
    /// cache to its medium, where <c>fsync</c> leaves what it wrote in that cache; and by <c>fsync</c> where the file system
    /// takes no <c>F_FULLFSYNC</c>, as a network one may not. Not proved: no macOS machine has run it, and no test can tell
    /// a drive's cache written.
    /// </remarks>
    public void Synced(SafeFileHandle handle, string path)
    {
        if (Kept(handle, descriptor => OperatingSystem.IsMacOS() && Control(descriptor, FullSync) == 0 ? 0 : Fsync(descriptor)) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    /// <remarks>By <see cref="Synced"/> of the directory, opened: its file system writes its log up to that change, every one before it, wherever on the volume, among it.</remarks>
    public void EntriesSynced(string directory)
    {
        using var opened = OpenAnchor(directory);
        Synced(opened, directory);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// On macOS an <c>openat</c> that makes what is not there is refused as finding nothing where the file it found was removed under it, as a
    /// lock's file is by the holder that lets it go. Whether the directory itself is gone is asked by making the file as a new one
    /// alone: that is refused so in a directory that is gone, and as standing already where another made it since, which is opened then.
    /// </remarks>
    public SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path)
    {
        RefuseUnopened(parent, System.Text.Encoding.UTF8.GetBytes(name), path);

        const int OwnersAlone = 0x180;
        var flags = ReadWrite | NoFollow | NonBlocking | NoControllingTerminal | CloseOnExec;
        var descriptor = MadeAt(parent, name, flags, OwnersAlone);

        while (descriptor < 0 && Marshal.GetLastPInvokeError() == NoSuchEntry
            && (descriptor = MadeAt(parent, name, flags | Exclusive, OwnersAlone)) < 0 && Marshal.GetLastPInvokeError() == Exists)
        {
            descriptor = MadeAt(parent, name, flags, OwnersAlone);
        }

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            throw error == Loop ? new LinkOnTheWayException(path, path) : Failed(error, path);
        }

        var handle = Owned(descriptor);

        try
        {
            UnixFiles.RequireRegular(handle, path);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
    {
        var operation = (shared ? LockShared : LockExclusive) | (wait ? 0 : LockAtOnce);

        while (true)
        {
            if (Kept(file, descriptor => Flock(descriptor, operation)) == 0)
            {
                return true;
            }

            var error = Marshal.GetLastPInvokeError();

            // A signal that arrived while it waited: waited again, as nothing was taken.
            if (error == Interrupted)
            {
                continue;
            }

            if (!wait && error == WouldWait)
            {
                return false;
            }

            throw Failed(error, path);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// flock's lock is the open file's, which every copy of the descriptor - a fork's among them - shares: one LOCK_UN through
    /// any of them lets it go.
    /// </remarks>
    public void Unlock(SafeFileHandle file, string path)
    {
        while (Kept(file, descriptor => Flock(descriptor, LockLetGo)) != 0)
        {
            var error = Marshal.GetLastPInvokeError();

            if (error != Interrupted)
            {
                throw Failed(error, path);
            }
        }
    }

    /// <summary>A call on a descriptor, the handle it belongs to held open through it.</summary>
    private static T Kept<T>(SafeFileHandle handle, Func<int, T> call)
    {
        var added = false;

        try
        {
            handle.DangerousAddRef(ref added);
            return call(Descriptor(handle));
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux by the runtime's own lstat of the name below the descriptor's link under <c>/proc</c>, which is the directory
    /// held whatever was put at its path since; on macOS by <c>fstatat</c> (<see cref="UnixFiles.StandingAt(SafeFileHandle, string, string)"/>,
    /// the one owner of both) - a fault named by the entry's own path on each, never by that link.
    /// </remarks>
    public HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => StandingAt(parent, name, WalkedPath.Whole(path));

    /// <summary><see cref="StandingAt(SafeFileHandle, string, string)"/>, the entry as a walk made it: its text made only where a fault names it.</summary>
    private static HeldStanding? StandingAt(SafeFileHandle parent, string name, WalkedPath path) => UnixFiles.StandingAt(parent, name, path);

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux by a descriptor of the entry itself opened with <c>O_PATH</c>, which opens nothing of it - a pipe is never
    /// waited on, a device never acts - and the runtime's own <c>fstat</c> of that; on macOS by <c>fstatat</c> with the bytes.
    /// </remarks>
    public HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return UnixFiles.StandingAt(parent, name, path);
        }

        var descriptor = AtBytes(parent, name, OnlyPath | NoFollow | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            return error == NoSuchEntry ? null : throw Failed(error, path);
        }

        using var opened = Owned(descriptor);

        return UnixFiles.StandingOf(opened, path);
    }

    /// <inheritdoc/>
    public HeldStanding StandingOf(SafeFileHandle handle, string path) => UnixFiles.StandingOf(handle, path);

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux the name below where the directory held stands, as it was asked: a folded directory (<c>chattr +F</c>) takes
    /// other spellings of it, which a check that refuses covers by its key (<see cref="PathCase.Refusing"/>). On macOS, which
    /// takes one in another letter case or with an accent written apart, by a descriptor of its own that reads nothing and never waits
    /// on a pipe; a link there, which no such descriptor opens as itself, is named below where the directory stands.
    /// </remarks>
    public string NameAt(SafeFileHandle parent, string name, string path)
    {
        if (OperatingSystem.IsLinux())
        {
            return Path.Join(OpenedFiles.FinalPath(parent, Path.GetDirectoryName(path) ?? path), name);
        }

        var descriptor = At(parent, name, EventsOnly | NonBlocking | NoFollow | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            return error == Loop ? Path.Join(OpenedFiles.FinalPath(parent, Path.GetDirectoryName(path) ?? path), name) : throw Failed(error, path);
        }

        using var opened = Owned(descriptor);

        return OpenedFiles.FinalPath(opened, path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux the name as it was asked: a folded directory (<c>chattr +F</c>) takes other spellings of it, which a check
    /// that refuses covers by its key (<see cref="PathCase.Refusing"/>). On macOS, which takes one in another letter case or
    /// with its accents written otherwise, as its volume keeps it (<see cref="UnixFiles.MacName"/>).
    /// </remarks>
    public string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path) => OnMac ? UnixFiles.MacName(parent, name, path) : name;

    /// <inheritdoc/>
    public string FinalPathOf(SafeFileHandle handle, WalkedPath path) => OpenedFiles.FinalPath(handle, path.Text);

    /// <inheritdoc/>
    /// <remarks>Never: Linux and macOS remove an entry whatever holds it open.</remarks>
    public HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => null;

    /// <inheritdoc/>
    public bool TellsHolds => false;

    /// <inheritdoc/>
    public bool IsOnAWindowsMount(SafeFileHandle directory, WalkedPath path) => OperatingSystem.IsLinux() && UnixFiles.IsOnAWindowsMount(directory, path);

    /// <inheritdoc/>
    public bool RefusesName(IOException refusal) => false;

    /// <inheritdoc/>
    /// <remarks>
    /// .NET gives an error it raises no type of its own for as the system's error itself (<see cref="Exception.HResult"/>),
    /// so ELOOP is read as the system numbers it (<see cref="Platform.UnixErrors.Loop"/>).
    /// </remarks>
    public bool LeadsRound(IOException met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return met.HResult == Loop;
    }

    /// <inheritdoc/>
    public byte[]? IdentityOf(SafeFileHandle directory, WalkedPath path) => UnixFiles.HeldIdentity(directory, path);

    /// <inheritdoc/>
    public SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => OpenAbove(child, identity, WalkedPath.Whole(path));

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>..</c> of the directory below, which names the directory it stands in now: where it was moved into another,
    /// that one answers, which <paramref name="identity"/> tells apart.
    /// </remarks>
    public SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, WalkedPath path)
    {
        var descriptor = At(child, "..", ReadOnly | OnlyDirectory | NoFollow | CloseOnExec | NonBlocking);

        if (descriptor < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path.Text);
        }

        var above = Owned(descriptor);

        if (IdentityOf(above, path) is { } reached && reached.AsSpan().SequenceEqual(identity))
        {
            return above;
        }

        above.Dispose();
        throw new IOException($"'{path.Text}' is no longer the directory a directory walked below it stood in: it was moved while that was walked, so nothing more is done through it");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>faccessat</c> of <c>..</c> in it, by this process's effective ids (<c>AT_EACCESS</c>): the very name
    /// <see cref="OpenAbove(SafeFileHandle, byte[], WalkedPath)"/> looks up there, which the system looks up only where this process may search it.
    /// </remarks>
    public bool ClimbsOutOf(SafeFileHandle directory) => Kept(directory, descriptor => AccessAt(descriptor, "..", Reachable, EffectiveIds)) == 0;

    /// <summary>
    /// The entries of the directory <paramref name="directory"/> holds, on macOS: read through the descriptor held itself -
    /// a duplicate of it, close-on-exec from the start (<c>SystemNative_Dup</c>), the open directory the two share rewound
    /// to its first entry (<c>SystemNative_LSeek</c>), then <c>fdopendir</c>, <c>readdir</c> and <c>closedir</c>, which
    /// closes the duplicate - no name looked up in it, not even <c>.</c>. So a directory this process may list and not
    /// search (mode <c>r--</c>) is listed as the whole file system and Linux list it. Each entry with what it is itself - by
    /// the type the listing gives, or by how it stands itself where the listing gives none (<see cref="StandingAt(SafeFileHandle, string, string)"/>).
    /// </summary>
    /// <remarks>
    /// The duplicate shares where it reads with the descriptor held, so a listing is read whole from the first entry, one
    /// of a held directory at a time (<see cref="HeldDirectory.Entries"/>). Nothing else done through a held descriptor
    /// reads where it stands - every other call names an entry in it, or asks of the descriptor itself. A descriptor held to
    /// search alone (<c>O_SEARCH</c>, <see cref="OpenToPass"/>) reads nothing, so the system answers its duplicate
    /// <c>EBADF</c>: that is the system's word that this process may not list the directory, refused as a listing of it by
    /// path is refused, its access denied (<see cref="Listing"/>).
    /// </remarks>
    private List<HeldName> MacEntries(SafeFileHandle directory, string path)
    {
        var duplicate = Kept(directory, held => Duplicate(held));

        if (duplicate < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }

        var stream = Seek(duplicate, 0, FromStart) < 0 ? IntPtr.Zero : OpenDirectoryStream((int)duplicate);

        if (stream == IntPtr.Zero)
        {
            var error = Marshal.GetLastPInvokeError();
            Owned((int)duplicate).Dispose();
            throw Failed(Listing(error), path);
        }

        try
        {
            return MacListed(directory, stream, path);
        }
        finally
        {
            _ = CloseDirectoryStream(stream);
        }
    }

    /// <summary>What <c>fdopendir</c> or <c>readdir</c> of a duplicate just made answered, as a listing's fault: <c>EBADF</c>, the descriptor held reading nothing, is <see cref="Platform.UnixErrors.NoAccess"/>.</summary>
    /// <param name="error">The error the system set.</param>
    private static int Listing(int error) => error == BadDescriptor ? NoAccess : error;

    /// <summary>Every entry of the open directory stream <paramref name="stream"/> over <paramref name="directory"/>, <c>.</c> and <c>..</c> left out (<see cref="MacEntries"/>).</summary>
    private List<HeldName> MacListed(SafeFileHandle directory, IntPtr stream, string path)
    {
        var entries = new List<HeldName>();

        while (true)
        {
            // errno cleared, since readdir leaves it as it was at the listing's end and sets it only on a fault.
            Marshal.SetLastSystemError(0);
            var entry = ReadDirectoryStream(stream);

            if (entry == IntPtr.Zero)
            {
                var error = Marshal.GetLastPInvokeError();
                return error == 0 ? entries : throw Failed(Listing(error), path);
            }

            // struct dirent with 64-bit inodes, as macOS lays it out: d_ino and d_seekoff, d_reclen, d_namlen at 18,
            // d_type at 20, d_name at 21. The name is taken as the bytes the system gave it (<see cref="HeldName.Of(byte[], PathKind)"/>).
            var length = (ushort)Marshal.ReadInt16(entry, 18);
            var name = new byte[length];
            Marshal.Copy(entry + 21, name, 0, length);
            var told = HeldName.Of(name, PathKind.File);

            if (told is { Told: true, Name: "." or ".." })
            {
                continue;
            }

            entries.Add(told with
            {
                Kind = Marshal.ReadByte(entry, 20) switch
                {
                    4 => PathKind.Directory,
                    10 => PathKind.Link,
                    0 when told.Told => HeldStanding.KindOf(StandingAt(directory, told.Name, Path.Join(path, told.Name))),
                    _ => PathKind.File,
                },
            });
        }
    }

    /// <summary>
    /// Refuses the entry <paramref name="name"/> of <paramref name="parent"/> where it stands as a pipe, a socket or a device,
    /// before anything opens it - told on Linux by a descriptor opened with <c>O_PATH</c>, on macOS by <c>fstatat</c>, each
    /// of which opens nothing of it - as an open of one acts on it even where it waits on nothing: a pipe's writer let
    /// through, a device's driver asked. Nothing there, a link or a directory is left to the open to say, as is what could
    /// not be asked; one put there after is refused by the open's own check (<see cref="UnixFiles.RequireRegular"/>), never
    /// waited on.
    /// </summary>
    /// <exception cref="IOException">It is a pipe, a socket or a device.</exception>
    private static void RefuseUnopened(SafeFileHandle parent, byte[] name, string path)
    {
        int? type;

        if (OperatingSystem.IsLinux())
        {
            var descriptor = AtBytes(parent, name, OnlyPath | NoFollow | CloseOnExec);

            if (descriptor < 0)
            {
                return;
            }

            using var opened = Owned(descriptor);
            type = UnixFiles.StatusOf(opened) & TypeBits;
        }
        else
        {
            try
            {
                type = UnixFiles.MacTypeAt(parent, name, path);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return;
            }
        }

        if (type is { } told && told is not (RegularType or DirectoryType or LinkType))
        {
            throw new IOException($"'{path}' is {TypeOf(told)}, which is no file to read");
        }
    }

    /// <summary>
    /// <c>fdopendir</c>, by the name macOS gives the one of 64-bit inodes: <c>fdopendir$INODE64</c> on Intel, plain on
    /// Apple's own processors, whose C library has only that one.
    /// </summary>
    private static IntPtr OpenDirectoryStream(int descriptor)
        => RuntimeInformation.ProcessArchitecture == Architecture.X64 ? FdOpenDir64(descriptor) : FdOpenDir(descriptor);

    /// <summary><c>readdir</c>, by the name macOS gives the one of 64-bit inodes, as <see cref="OpenDirectoryStream"/> names its pair.</summary>
    private static IntPtr ReadDirectoryStream(IntPtr stream)
        => RuntimeInformation.ProcessArchitecture == Architecture.X64 ? ReadDir64(stream) : ReadDir(stream);

    /// <inheritdoc/>
    public SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
    {
        RefuseUnopened(parent, System.Text.Encoding.UTF8.GetBytes(name), path);

        var descriptor = At(parent, name, ReadOnly | NoFollow | NonBlocking | NoControllingTerminal | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            throw error == Loop ? new LinkOnTheWayException(path, path) : Failed(error, path);
        }

        var handle = Owned(descriptor);

        try
        {
            UnixFiles.RequireRegular(handle, path);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
    {
        var descriptor = MadeAt(parent, name, WriteOnly | Exclusive | NoFollow | NoControllingTerminal | CloseOnExec, ownersAlone ? 0x180 : 0x1B6);

        if (descriptor < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }

        return Owned(descriptor);
    }

    /// <inheritdoc/>
    public void KeepMode(SafeFileHandle parent, string name, string temporary, SafeFileHandle written)
    {
        var descriptor = At(parent, name, ReadOnly | NoFollow | NonBlocking | NoControllingTerminal | CloseOnExec);

        // Nothing there, a link, or one this user may not read: nothing whose mode the file written keeps.
        if (descriptor < 0)
        {
            return;
        }

        using var replaced = Owned(descriptor);

        if ((Mode(replaced, name) & TypeBits) == RegularType)
        {
            File.SetUnixFileMode(written, File.GetUnixFileMode(replaced));
        }
    }

    /// <inheritdoc/>
    public void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
    {
        if (RenameAt(parent, temporary, parent, name) != 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        => Rename(fromParent, fromName, toParent, toName, replace, WalkedPath.Whole(from), WalkedPath.Whole(to));

    /// <inheritdoc/>
    public void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, WalkedPath from, WalkedPath to)
    {
        if (replace)
        {
            if (RenameAt(fromParent, fromName, toParent, toName) != 0)
            {
                throw Failed(Marshal.GetLastPInvokeError(), from.Text);
            }

            return;
        }

        if (RenameExclusive(fromParent, fromName, toParent, toName) is { } error and not 0)
        {
            throw error == Exists ? new IOException($"'{to.Text}' is there already, and it is not replaced") : Failed(error, from.Text);
        }
    }

    /// <inheritdoc/>
    public HeldOpen OpenToRename(SafeFileHandle parent, string name, WalkedPath path) => OpenDirectory(parent, name, path);

    /// <inheritdoc/>
    /// <remarks>
    /// By its name (<c>renameat</c>), as these systems rename nothing by a descriptor; then the entry at the new name, a link
    /// never followed, is told by its device and inode (with the handle its file system names it by, on Linux) against the
    /// directory held: another, put at <paramref name="name"/> since it was held and renamed in its place, is refused naming
    /// both - a link as one on the way (<see cref="LinkOnTheWayException"/>), anything else as not the directory held
    /// (<see cref="NotTheHeldDirectoryException"/>) - so a sync refuses the copy for it (13) as for the same link met at the hold;
    /// nothing there, moved or removed since, is the machine's, run again (<see cref="HeldDirectory.NotRenamedAsHeld"/>).
    /// </remarks>
    public void RenameHeld(SafeFileHandle parent, string name, SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to)
    {
        Rename(parent, name, parent, newName, replace, from, to);

        if (EntryIdentityOf(parent, newName, to) is { } renamed && renamed.AsSpan().SequenceEqual(IdentityOf(held, from)))
        {
            return;
        }

        throw HeldDirectory.NotRenamedAsHeld(KindOf(parent, newName, to.Text), to, from);
    }

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, string name, bool directory, string path) => Remove(parent, name, directory, WalkedPath.Whole(path));

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, string name, bool directory, WalkedPath path)
    {
        if (UnlinkAt(parent, name, directory ? RemoveDirectoryFlag : 0) == 0)
        {
            return;
        }

        throw NotRemoved(Marshal.GetLastPInvokeError(), directory, () => KindOf(parent, name, path.Text), path.Text);
    }

    /// <inheritdoc/>
    public long RemoveCounted(SafeFileHandle parent, string name, WalkedPath path)
    {
        var freed = AloneAt(parent, name, path);

        Remove(parent, name, directory: false, path);
        return freed;
    }

    /// <summary>
    /// The length of the regular file <paramref name="name"/> where that is its one name, and nothing otherwise: on Linux by
    /// <c>statx</c>, whose answer is laid out alike on every architecture, on macOS by its struct stat. A look that fails counts
    /// nothing: the removal after it says what kept it.
    /// </summary>
    private static long AloneAt(SafeFileHandle parent, string name, WalkedPath path)
    {
        if (OnMac)
        {
            try
            {
                return UnixFiles.StandingAt(parent, name, path.Text) is { Regular: true, Marks.Links: 1 } standing ? standing.Length : 0;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return 0;
            }
        }

        var status = new byte[StatxSize];

        try
        {
            if (Statx(Descriptor(parent), name, NoFollowLinks, SizeModeAndLinks, status) != 0 || (BitConverter.ToUInt32(status, 0) & SizeModeAndLinks) != SizeModeAndLinks)
            {
                return 0;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // A C library with no statx.
            return 0;
        }

        // struct statx: stx_mask at 0, stx_nlink at 16, stx_mode at 28, stx_size at 40, in the machine's order.
        return BitConverter.ToUInt32(status, 16) == 1 && (BitConverter.ToUInt16(status, 28) & 0xF000) == 0x8000 ? BitConverter.ToInt64(status, 40) : 0;
    }

    /// <summary>STATX_TYPE, STATX_NLINK and STATX_SIZE: all that is asked of a file to be counted.</summary>
    private const uint SizeModeAndLinks = 0x1 | 0x4 | 0x200;

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, byte[] name, bool directory, string path)
    {
        if (UnlinkAtByBytes(Descriptor(parent), UnixFiles.Spoken(name), directory ? RemoveDirectoryFlag : 0) == 0)
        {
            return;
        }

        throw NotRemoved(Marshal.GetLastPInvokeError(), directory, () => HeldStanding.KindOf(StandingAt(parent, name, path)), path);
    }

    /// <summary>
    /// Why an entry was not removed. macOS answers EPERM for a directory unlinked as a file, as it does for a file it will
    /// not let go: told apart by what is there (<paramref name="kindThere"/>), asked only for that answer.
    /// </summary>
    /// <param name="error">The error the system set.</param>
    /// <param name="directory">Whether an empty directory was to be removed.</param>
    /// <param name="kindThere">What stands at the name, itself.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    private static Exception NotRemoved(int error, bool directory, Func<PathKind> kindThere, string path)
        => error == NoSuchEntry ? new FileNotFoundException($"Could not find '{path}'.", path)
            : error == NotEmpty || error == Exists ? new HeldNotEmptyException(path)
            : error == IsADirectory || (OnMac && error == NotPermitted && !directory && kindThere() == PathKind.Directory) ? new HeldIsADirectoryException(path)
            : error == NotADirectory && directory ? new HeldNotADirectoryException(path)
            : Failed(error, path);

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux by what the system marks the directory - the root of a mount, by <c>statx</c>'s <c>STATX_ATTR_MOUNT_ROOT</c>,
    /// so a bind mount of a directory on the same volume is told too, and a btrfs subvolume, on another device and no
    /// mount, is not; where the system cannot say (a kernel before 5.8, a C library with no <c>statx</c>), and on macOS, by
    /// the device each is on, as <c>rm --one-file-system</c> tells one.
    /// </remarks>
    public bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path)
    {
        if (OperatingSystem.IsLinux() && MountRoot(child) is { } root)
        {
            return root;
        }

        return UnixFiles.DeviceOf(child, path) != UnixFiles.DeviceOf(parent, path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// On Linux by a descriptor opened with <c>O_PATH</c>, which asks no right to the directory itself, and
    /// <see cref="IsMountedOn"/> of it; on macOS, which opens nothing so, by the device <c>fstatat</c> says the name is on
    /// beside its parent's, the one thing that tells a mount there.
    /// </remarks>
    public bool IsMountedAt(SafeFileHandle parent, string name, WalkedPath path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return UnixFiles.MacDeviceAt(parent, name, path) is { } device && device != UnixFiles.DeviceOf(parent, path.Text);
        }

        var descriptor = At(parent, name, OnlyPath | OnlyDirectory | NoFollow | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            return error == NoSuchEntry || error == NotADirectory || error == Loop ? false : throw Failed(error, path.Text);
        }

        using var passed = Owned(descriptor);

        return IsMountedOn(parent, passed, path.Text);
    }

    /// <summary>
    /// Whether the system marks the directory <paramref name="directory"/> holds the root of a mount; null where it cannot
    /// say - no <c>statx</c> in the C library, or a kernel that does not keep the mark.
    /// </summary>
    private static bool? MountRoot(SafeFileHandle directory)
    {
        var added = false;
        var status = new byte[StatxSize];

        try
        {
            directory.DangerousAddRef(ref added);

            if (Statx(Descriptor(directory), string.Empty, UnixFiles.EmptyPath | NoFollowLinks, 0, status) != 0)
            {
                return null;
            }
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (added)
            {
                directory.DangerousRelease();
            }
        }

        // struct statx: stx_attributes at 8, stx_attributes_mask - which marks this kernel keeps - at 56, in the machine's order.
        var attributes = BitConverter.ToUInt64(status, 8);
        var kept = BitConverter.ToUInt64(status, 56);

        return (kept & MountRootAttribute) == 0 ? null : (attributes & MountRootAttribute) != 0;
    }

    /// <summary>
    /// Renames, replacing nothing: by <c>renameat2</c> on Linux and <c>renameatx_np</c> on macOS; where the C library or
    /// the file system has neither, by looking first, so the one thing the instant between reaches is an entry of the same
    /// held directory, never a place a link leads to. 0 where it was renamed; else the error.
    /// </summary>
    private int RenameExclusive(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName)
    {
        if (RenamedReplacingNothing(Descriptor(fromParent), fromName, Descriptor(toParent), toName) is { } answered)
        {
            return answered;
        }

        if (KindOf(toParent, toName, toName) != PathKind.None)
        {
            return Exists;
        }

        return RenameAt(fromParent, fromName, toParent, toName) == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>
    /// <c>AT_FDCWD</c>: the directory a path a call is given is read from where it names none - the process's own, which a
    /// whole path never reads.
    /// </summary>
    internal static readonly int CurrentDirectory = OnMac ? -2 : -100;

    /// <summary>
    /// Renames <paramref name="from"/> in <paramref name="fromDirectory"/> as <paramref name="to"/> in
    /// <paramref name="toDirectory"/>, replacing nothing: by <c>renameat2</c>'s <c>RENAME_NOREPLACE</c> on Linux and
    /// <c>renameatx_np</c>'s <c>RENAME_EXCL</c> on macOS, one step no other process takes beside it. 0 where it was renamed;
    /// the error where it was not - EEXIST where something stands there; <see langword="null"/> where no such rename is had:
    /// the C library has no such call, or the kernel or the file system takes no such flag (<see cref="RenameFlagRefused"/>).
    /// </summary>
    /// <param name="fromDirectory">The directory <paramref name="from"/> is read from, or <see cref="CurrentDirectory"/>.</param>
    /// <param name="from">What is renamed.</param>
    /// <param name="toDirectory">The directory <paramref name="to"/> is read from, or <see cref="CurrentDirectory"/>.</param>
    /// <param name="to">Its new name.</param>
    internal static int? RenamedReplacingNothing(int fromDirectory, string from, int toDirectory, string to)
    {
        try
        {
            if ((OnMac ? RenameX(fromDirectory, from, toDirectory, to, RenameExcl) : Rename2(fromDirectory, from, toDirectory, to, RenameNoReplace)) == 0)
            {
                return 0;
            }
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }

        var error = Marshal.GetLastPInvokeError();

        return RenameFlagRefused(error) ? null : error;
    }

    /// <summary><c>RENAME_NOREPLACE</c>, <c>renameat2</c>'s flag that it replace nothing (Linux's uapi linux/fs.h).</summary>
    private const uint RenameNoReplace = 0x1;

    /// <summary><c>RENAME_EXCL</c>, <c>renameatx_np</c>'s flag that it replace nothing (XNU's bsd/sys/stdio.h).</summary>
    private const uint RenameExcl = 0x4;

    /// <summary>The mode of what <paramref name="handle"/> is open on.</summary>
    private static int Mode(SafeFileHandle handle, string path)
        => UnixFiles.StatusOf(handle) is { } mode ? mode : throw Failed(Marshal.GetLastPInvokeError(), path);

    /// <summary>
    /// What a failed call on <paramref name="path"/> raises, as the runtime's own file calls raise it: not found, refused, or
    /// any other fault with the system's own words - a name longer than an entry's can be, by which nothing is there, told
    /// apart from the others (<see cref="NoPathException"/>).
    /// </summary>
    internal static Exception Failed(int error, string path)
    {
        var words = Said(error);

        return error switch
        {
            NoSuchEntry => new FileNotFoundException($"Could not find '{path}': {words}.", path),
            NotADirectory => new DirectoryNotFoundException($"Could not find a part of the path '{path}': {words}."),
            NoAccess or NotPermitted => new UnauthorizedAccessException($"Access to the path '{path}' is denied: {words}."),
            _ when error == Loop => new LinkOnTheWayException(path, path),
            _ when error == NameTooLong => new NoPathException($"'{path}': {words}"),
            _ => new IOException($"'{path}': {words}", error),
        };
    }

    private static SafeFileHandle Owned(int descriptor) => new((IntPtr)descriptor, ownsHandle: true);

    private static int Descriptor(SafeFileHandle handle) => handle.DangerousGetHandle().ToInt32();

    /// <summary>
    /// openat on <paramref name="parent"/> of a file made where none stands, given <paramref name="mode"/> less this process's
    /// umask as it is made; the descriptor, or -1 with the error set. Apple's arm64 passes a variadic argument on the stack,
    /// each in eight bytes, and the first eight arguments in registers: there five of nothing fill the registers left, and
    /// the mode, the ninth, stands where <c>openat</c> reads it. Everywhere else it goes in the register it would as a named one.
    /// </summary>
    /// <param name="parent">The directory held.</param>
    /// <param name="name">The file's name in it.</param>
    /// <param name="flags">What else it is opened by.</param>
    /// <param name="mode">Its mode, before the umask.</param>
    internal static int MadeAt(SafeFileHandle parent, string name, int flags, int mode)
        => Kept(parent, at => OnMac && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? OpenMakingOnApple(at, name, flags | Create, 0, 0, 0, 0, 0, mode)
            : OpenMaking(at, name, flags | Create, mode));

    /// <summary>openat on <paramref name="parent"/> of what stands there, holding it open through the call; it makes nothing (<see cref="MadeAt"/>).</summary>
    private static int At(SafeFileHandle parent, string name, int flags)
    {
        var added = false;

        try
        {
            parent.DangerousAddRef(ref added);
            return OpenAt(Descriptor(parent), name, flags);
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
    /// <see cref="At"/>, with the name as the listing gave it (<see cref="HeldName.Bytes"/>): its bytes ended by a NUL, the
    /// same <c>openat</c> taking it.
    /// </summary>
    private static int AtBytes(SafeFileHandle parent, byte[] name, int flags)
    {
        var added = false;

        try
        {
            parent.DangerousAddRef(ref added);
            return OpenAtByBytes(Descriptor(parent), UnixFiles.Spoken(name), flags);
        }
        finally
        {
            if (added)
            {
                parent.DangerousRelease();
            }
        }
    }

    private static int MakeDirectoryAt(SafeFileHandle parent, string name, int mode) => MkdirAt(Descriptor(parent), name, mode);

    private static int UnlinkAt(SafeFileHandle parent, string name, int flags) => UnlinkAtNative(Descriptor(parent), name, flags);

    private static int RenameAt(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName)
        => RenameAtNative(Descriptor(fromParent), fromName, Descriptor(toParent), toName);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int OpenAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);

    /// <summary>openat with the mode of the file it makes, passed as every calling convention but Apple's arm64 passes a variadic argument (<see cref="MadeAt"/>).</summary>
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int OpenMaking(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, int mode);

    /// <summary><see cref="OpenMaking"/> on Apple's arm64: the five between fill the registers left, so the mode is on the stack (<see cref="MadeAt"/>).</summary>
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int OpenMakingOnApple(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, nint fourth, nint fifth, nint sixth, nint seventh, nint eighth, nint mode);

    /// <summary>openat with the name as the listing gave it: its bytes ended by a NUL (<see cref="UnixFiles.Spoken(byte[])"/>), the same call and the same arguments as <see cref="OpenAt"/>.</summary>
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int OpenAtByBytes(int directory, byte[] name, int flags);

    [DllImport("libc", EntryPoint = "readlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint ReadLinkAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] buffer, nuint size);

    /// <summary><c>faccessat(int fd, const char *path, int mode, int flag)</c>: whether this process may reach the name below the directory, as the mode asks.</summary>
    [DllImport("libc", EntryPoint = "faccessat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int AccessAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int mode, int flags);

    /// <summary>linkat with no flag: the entry itself is linked, a link not followed.</summary>
    [DllImport("libc", EntryPoint = "linkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int LinkEntry(int from, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int into, [MarshalAs(UnmanagedType.LPUTF8Str)] string newName, int flags);

    /// <summary>
    /// symlinkat: the link <paramref name="name"/> made in <paramref name="parent"/>, saying <paramref name="target"/> - the
    /// target first, as <c>symlinkat(const char *target, int newdirfd, const char *linkpath)</c> takes them, then the
    /// directory's descriptor, then the link's name. Each name a C string, ended by its NUL.
    /// </summary>
    [DllImport("libc", EntryPoint = "symlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MakeLinkAt([MarshalAs(UnmanagedType.LPUTF8Str)] string target, int parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    /// <summary>symlinkat with what the link says as bytes ended by a NUL: what another link says, kept as the system keeps it; the arguments in the system call's order (<see cref="MakeLinkAt"/>).</summary>
    [DllImport("libc", EntryPoint = "symlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MakeLinkSaying(byte[] target, int parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MkdirAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int mode);

    /// <summary>mkdirat with the name as its bytes ended by a NUL (<see cref="UnixFiles.Spoken(byte[])"/>), the same call as <see cref="MkdirAt"/>.</summary>
    [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MkdirAtByBytes(int directory, byte[] name, int mode);

    /// <summary>linkat from a name as its bytes ended by a NUL to a told name, the same call as <see cref="LinkEntry"/>.</summary>
    [DllImport("libc", EntryPoint = "linkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int LinkEntryFromBytes(int from, byte[] name, int into, [MarshalAs(UnmanagedType.LPUTF8Str)] string newName, int flags);

    /// <summary>readlinkat of a name as its bytes ended by a NUL, the same call as <see cref="ReadLinkAt"/>.</summary>
    [DllImport("libc", EntryPoint = "readlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint ReadLinkAtByBytes(int directory, byte[] name, byte[] buffer, nuint size);

    /// <summary>renameat from a told name to a name as its bytes ended by a NUL, the same call as <see cref="RenameAtNative"/>.</summary>
    [DllImport("libc", EntryPoint = "renameat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameAtToBytes(int fromDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string from, int toDirectory, byte[] to);

    [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int UnlinkAtNative(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);

    /// <summary>unlinkat with the name as the listing gave it: its bytes ended by a NUL (<see cref="UnixFiles.Spoken(byte[])"/>), the same call as <see cref="UnlinkAtNative"/>.</summary>
    [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int UnlinkAtByBytes(int directory, byte[] name, int flags);

    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Fsync(int descriptor);

    /// <summary>macOS's <c>F_FULLFSYNC</c> command of <c>fcntl</c> (<c>sys/fcntl.h</c>): what the descriptor's file wrote, written past the drive's own cache.</summary>
    private const int FullSync = 51;

    /// <summary>
    /// <c>fcntl(int fd, int cmd, ...)</c> with a command that takes no argument (<see cref="FullSync"/>): no variadic
    /// argument passed, so its fixed two are where every calling convention puts them.
    /// </summary>
    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Control(int descriptor, int command);

    /// <summary><c>flock(int fd, int operation)</c>: a lock of the open file the descriptor holds, its own however many others the file has.</summary>
    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Flock(int descriptor, int operation);

    [DllImport("libc", EntryPoint = "renameat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameAtNative(int fromDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string from, int toDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);

    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Rename2(int fromDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string from, int toDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Statx(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] status);

    [DllImport("libc", EntryPoint = "fdopendir$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr FdOpenDir64(int descriptor);

    [DllImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr FdOpenDir(int descriptor);

    [DllImport("libc", EntryPoint = "readdir$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr ReadDir64(IntPtr stream);

    [DllImport("libc", EntryPoint = "readdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr ReadDir(IntPtr stream);

    /// <summary>
    /// SystemNative_Dup: a new descriptor of the open file <paramref name="descriptor"/> holds, close-on-exec from the start
    /// (<c>fcntl</c>'s <c>F_DUPFD_CLOEXEC</c>, its EINTR retried), so no program started meanwhile inherits it; or -1 with the
    /// error set. An export of the runtime's <c>libSystem.Native</c>, as <see cref="UnixFiles"/> names its others.
    /// </summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_Dup", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint Duplicate(nint descriptor);

    /// <summary>SystemNative_LSeek: where the open file <paramref name="descriptor"/> holds is read from, set (<see cref="FromStart"/>); the new offset, or -1 with the error set.</summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_LSeek", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern long Seek(nint descriptor, long offset, int whence);

    [DllImport("libc", EntryPoint = "closedir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int CloseDirectoryStream(IntPtr stream);

    [DllImport("libc", EntryPoint = "renameatx_np", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameX(int fromDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string from, int toDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);
}
