using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// <see cref="HeldDirectory"/> on Linux and macOS: every entry opened, made, removed or renamed relative to a directory's
/// descriptor by the C library's <c>*at</c> calls, never by a path looked up again - <c>openat</c> with
/// <c>O_NOFOLLOW</c>, <c>mkdirat</c>, <c>unlinkat</c>, <c>renameat</c> (<c>renameat2</c>'s <c>RENAME_NOREPLACE</c> on
/// Linux, <c>renameatx_np</c>'s <c>RENAME_EXCL</c> on macOS, where a rename is to replace nothing) - and what a descriptor
/// holds read by the runtime's own System.Native (<c>SystemNative_FStat</c>), whose status keeps the type's bits as POSIX
/// writes them. What a walk passes through is opened for that alone - on Linux by <c>O_PATH</c>, which opens nothing of
/// it - an entry is asked how it stands without being opened (<see cref="UnixFiles.StandingAt(string)"/>, and
/// <c>fstatat</c> on macOS), a link read by <c>readlinkat</c>, and a directory listed by the runtime's own listing, no
/// entry of it asked anything. An entry is told by its inode, its device and inode read without opening it, and linked
/// as itself into a mirror, a link made again by <c>symlinkat</c> (<see cref="TreeMirror"/>).
/// </summary>
/// <remarks>
/// The flags of <c>open</c> differ between the systems and, on Linux, between architectures: ARM's and POWER's
/// <c>O_DIRECTORY</c> and <c>O_NOFOLLOW</c> are not the generic ones. <c>openat</c> takes the mode of a file it makes as a
/// C variadic argument, which a P/Invoke cannot pass on Apple's arm64 calling convention, so on macOS a file made is given
/// its mode through its descriptor once it is made (<c>fchmod</c>); nothing is written to it before.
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

    /// <summary>EINTR, the same on Linux and macOS: a call a signal ended before it was done.</summary>
    private const int Interrupted = 4;

    private const int NoSuchEntry = 2;
    private const int NoAccess = 13;
    private const int NotPermitted = 1;
    private const int Exists = 17;
    private const int NotADirectory = 20;
    private const int IsADirectory = 21;
    private const int Invalid = 22;

    /// <summary>S_IFMT and S_IFREG, S_IFDIR and S_IFLNK: the bits of a mode that say a file's type, the one this reads, and two an open says itself.</summary>
    private const int TypeBits = 0xF000;
    private const int RegularType = 0x8000;
    private const int DirectoryType = 0x4000;
    private const int LinkType = 0xA000;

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

    private static readonly int Loop = OnMac ? 62 : 40;

    private static readonly int NotEmpty = OnMac ? 66 : 39;

    private static readonly int NotImplemented = OnMac ? 78 : 38;

    /// <summary>EWOULDBLOCK: a lock asked for at once that another holds.</summary>
    private static readonly int WouldWait = OnMac ? 35 : 11;

    /// <summary>O_PATH, Linux's, the same on every architecture .NET runs on: a descriptor that names a place and opens nothing of it.</summary>
    private const int OnlyPath = 0x200000;

    /// <summary>O_EVTONLY, macOS's: a descriptor that reads nothing, and keeps no volume from being unmounted.</summary>
    private const int EventsOnly = 0x8000;

    /// <summary>The size of Linux's struct statx, the same on every architecture.</summary>
    private const int StatxSize = 256;

    /// <summary>AT_SYMLINK_NOFOLLOW: with <see cref="UnixFiles.EmptyPath"/>, statx asks of the descriptor itself, and follows nothing.</summary>
    private const int NoFollowLinks = 0x100;

    /// <summary>STATX_ATTR_MOUNT_ROOT: the directory is the root of a mount.</summary>
    private const ulong MountRootAttribute = 0x2000;

    /// <summary>The mode a file this process makes is given, its umask applied: read once, from a file made as the runtime makes one.</summary>
    private static readonly Lazy<UnixFileMode> NewFileMode = new(MadeFileMode);

    /// <inheritdoc/>
    public SafeFileHandle OpenAnchor(string path)
    {
        var descriptor = Open(path, ReadOnly | OnlyDirectory | CloseOnExec);

        return descriptor >= 0 ? Owned(descriptor) : throw Failed(Marshal.GetLastPInvokeError(), path);
    }

    /// <inheritdoc/>
    public HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path)
    {
        var descriptor = At(parent, name, ReadOnly | OnlyDirectory | NoFollow | CloseOnExec | NonBlocking);

        if (descriptor >= 0)
        {
            return HeldOpen.Of(Owned(descriptor));
        }

        var error = Marshal.GetLastPInvokeError();

        // Linux answers ENOTDIR for a link opened as a directory not to be followed, macOS ELOOP: either way, what is there is
        // told by opening it as itself.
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
    private static HeldOpen NotOpened(int error, HeldStanding? standing, string path)
        => error == NoSuchEntry ? HeldOpen.Missing
            : error == NotADirectory || error == Loop ? HeldOpen.Not(HeldStanding.KindOf(standing))
            : throw Failed(error, path);

    /// <inheritdoc/>
    public SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path)
    {
        if (MakeDirectoryAt(parent, name, 0x1FF) != 0)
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
    /// <remarks>
    /// By how it stands itself (<see cref="StandingAt(SafeFileHandle, string, string)"/>), never by opening it: a device opened can act as it is opened, and a
    /// file this user may not open is a file all the same.
    /// </remarks>
    public PathKind KindOf(SafeFileHandle parent, string name, string path) => HeldStanding.KindOf(StandingAt(parent, name, path));

    /// <inheritdoc/>
    public IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
    {
        // On Linux the descriptor's own link under /proc names the directory it holds, whatever was put at its path since,
        // in a path as short however deep it is. On macOS, whose descriptors have no such link and whose path for one is
        // bounded by MAXPATHLEN, the directory is read by a descriptor of its own, opened from the one held.
        return OperatingSystem.IsLinux() ? LinuxEntries(directory, path) : MacEntries(directory, path);
    }

    /// <summary>
    /// The entries of the directory <paramref name="directory"/> holds, on Linux: listed through its descriptor's link
    /// under <c>/proc</c> by the runtime's own listing, each with the type the listing gives - or, where the file system
    /// gives none, how it stands itself (<see cref="StandingAt(SafeFileHandle, string, string)"/>), asked by its name only where that is UTF-8, as the
    /// system takes it (<see cref="HeldName.Of(byte[], PathKind)"/>). Nothing is asked of a link in it: the runtime's own
    /// enumeration would ask the system what each leads to, following it.
    /// </summary>
    private List<HeldName> LinuxEntries(SafeFileHandle directory, string path)
        => [.. UnixFiles.Listed(OpenedFiles.DescriptorPath(directory)).Select(entry => HeldName.Of(entry.Name, entry.Type switch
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
    /// too. On macOS, which has no such open, as a directory is held to list it, a pipe never waited on. What is there
    /// instead is asked how it stands, never opened: <c>O_DIRECTORY</c> refuses it before anything of it is.
    /// </remarks>
    public HeldOpen OpenToPass(SafeFileHandle parent, string name, string path)
    {
        var descriptor = At(parent, name, (OperatingSystem.IsLinux() ? OnlyPath : ReadOnly | NonBlocking) | OnlyDirectory | NoFollow | CloseOnExec);

        if (descriptor >= 0)
        {
            return HeldOpen.Of(Owned(descriptor));
        }

        var error = Marshal.GetLastPInvokeError();

        // Linux answers ENOTDIR for a link opened as a directory not to be followed, macOS ELOOP.
        return NotOpened(error, StandingAt(parent, name, path), path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>readlinkat</c>, what the link says byte for byte, read again with more room where it fills what it was given;
    /// read as <see cref="LinkPaths.TargetFrom"/> reads it.
    /// </remarks>
    public LinkTarget? LinkAt(SafeFileHandle parent, string name, string path)
        => LinkSays(parent, name, path) is { } said ? LinkPaths.TargetFrom(said) : null;

    /// <summary>
    /// What the link <paramref name="name"/> of <paramref name="parent"/> says, byte for byte; null where no link is there,
    /// or nothing is.
    /// </summary>
    private byte[]? LinkSays(SafeFileHandle parent, string name, string path)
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
                    return error is Invalid or NoSuchEntry ? null : throw Failed(error, path);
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
    public byte[]? EntryIdentityOf(SafeFileHandle parent, string name, string path) => UnixFiles.EntryIdentityAt(parent, name, path);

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

        return IdentityOf(opened, path);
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
    public SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path)
    {
        RefuseUnopened(parent, System.Text.Encoding.UTF8.GetBytes(name), path);

        var descriptor = At(parent, name, ReadWrite | Create | NoFollow | NonBlocking | NoControllingTerminal | CloseOnExec, 0x180);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            throw error == Loop ? new LinkOnTheWayException(path, path) : Failed(error, path);
        }

        var handle = Owned(descriptor);

        try
        {
            UnixFiles.RequireRegular(handle, path);

            // macOS on Apple's processors reads openat's mode from where its variadic arguments are not passed: set after.
            if (OnMac)
            {
                File.SetUnixFileMode(handle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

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
    /// held whatever was put at its path since; on macOS by <c>fstatat</c> (<see cref="UnixFiles.StandingAt(SafeFileHandle, string, string)"/>).
    /// </remarks>
    public HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
        => OperatingSystem.IsLinux()
            ? UnixFiles.StandingAt(OpenedFiles.DescriptorPath(parent) + "/" + name)
            : UnixFiles.StandingAt(parent, name, path);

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
    /// On Linux, which takes a name as it is spelt, the name below where the directory held stands. On macOS, which takes one
    /// in another letter case or with an accent written apart, by a descriptor of its own that reads nothing and never waits
    /// on a pipe; a link there, which no such descriptor opens as itself, is named below where the directory stands.
    /// </remarks>
    public string NameAt(SafeFileHandle parent, string name, string path)
    {
        if (OperatingSystem.IsLinux())
        {
            return Path.Join(OpenedFiles.FinalPath(parent), name);
        }

        var descriptor = At(parent, name, EventsOnly | NonBlocking | NoFollow | CloseOnExec);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            return error == Loop ? Path.Join(OpenedFiles.FinalPath(parent), name) : throw Failed(error, path);
        }

        using var opened = Owned(descriptor);

        return OpenedFiles.FinalPath(opened);
    }

    /// <inheritdoc/>
    public string FinalPathOf(SafeFileHandle handle, string path) => OpenedFiles.FinalPath(handle);

    /// <inheritdoc/>
    /// <remarks>Never: Linux and macOS remove an entry whatever holds it open.</remarks>
    public HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => null;

    /// <inheritdoc/>
    public bool TellsHolds => false;

    /// <inheritdoc/>
    public byte[]? IdentityOf(SafeFileHandle directory, string path) => UnixFiles.HeldIdentity(directory, path);

    /// <inheritdoc/>
    /// <remarks>
    /// By <c>..</c> of the directory below, which names the directory it stands in now: where it was moved into another,
    /// that one answers, which <paramref name="identity"/> tells apart.
    /// </remarks>
    public SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
    {
        var descriptor = At(child, "..", ReadOnly | OnlyDirectory | NoFollow | CloseOnExec | NonBlocking);

        if (descriptor < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }

        var above = Owned(descriptor);

        if (IdentityOf(above, path) is { } reached && reached.AsSpan().SequenceEqual(identity))
        {
            return above;
        }

        above.Dispose();
        throw new IOException($"'{path}' is no longer the directory a directory walked below it stood in: it was moved while that was walked, so nothing more is done through it");
    }

    /// <summary>
    /// The entries of the directory <paramref name="directory"/> holds, on macOS: read by a descriptor of its own, opened
    /// from the one held (<c>openat</c> of <c>.</c>, <c>fdopendir</c>, <c>readdir</c>), each with what it is itself - by the
    /// type the listing gives, or by how it stands itself where the listing gives none (<see cref="StandingAt(SafeFileHandle, string, string)"/>).
    /// </summary>
    private List<HeldName> MacEntries(SafeFileHandle directory, string path)
    {
        var descriptor = At(directory, ".", ReadOnly | OnlyDirectory | CloseOnExec);

        if (descriptor < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }

        var stream = OpenDirectoryStream(descriptor);

        if (stream == IntPtr.Zero)
        {
            var error = Marshal.GetLastPInvokeError();
            Owned(descriptor).Dispose();
            throw Failed(error, path);
        }

        try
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
                    return error == 0 ? entries : throw Failed(error, path);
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
        finally
        {
            _ = CloseDirectoryStream(stream);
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }

        if (type is { } told && told is not (RegularType or DirectoryType or LinkType))
        {
            throw new IOException($"'{path}' is {UnixFiles.TypeOf(told)}, which is no file to read");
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
    public SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path)
    {
        var descriptor = At(parent, name, WriteOnly | Create | Exclusive | NoFollow | NoControllingTerminal | CloseOnExec, 0x1B6);

        if (descriptor < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError(), path);
        }

        var handle = Owned(descriptor);

        if (OnMac)
        {
            File.SetUnixFileMode(handle, NewFileMode.Value);
        }

        return handle;
    }

    /// <inheritdoc/>
    public void KeepMode(SafeFileHandle parent, string name, SafeFileHandle written)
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
    {
        if (replace)
        {
            if (RenameAt(fromParent, fromName, toParent, toName) != 0)
            {
                throw Failed(Marshal.GetLastPInvokeError(), from);
            }

            return;
        }

        if (RenameExclusive(fromParent, fromName, toParent, toName) is { } error and not 0)
        {
            throw error == Exists ? new IOException($"'{to}' is there already, and it is not replaced") : Failed(error, from);
        }
    }

    /// <inheritdoc/>
    public void Remove(SafeFileHandle parent, string name, bool directory, string path)
    {
        if (UnlinkAt(parent, name, directory ? RemoveDirectoryFlag : 0) == 0)
        {
            return;
        }

        throw NotRemoved(Marshal.GetLastPInvokeError(), directory, () => KindOf(parent, name, path), path);
    }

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
        try
        {
            var done = OnMac
                ? RenameX(Descriptor(fromParent), fromName, Descriptor(toParent), toName, 0x4)
                : Rename2(Descriptor(fromParent), fromName, Descriptor(toParent), toName, 1);

            if (done == 0)
            {
                return 0;
            }

            var error = Marshal.GetLastPInvokeError();

            if (error != Invalid && error != NotImplemented)
            {
                return error;
            }
        }
        catch (EntryPointNotFoundException)
        {
        }

        if (KindOf(toParent, toName, toName) != PathKind.None)
        {
            return Exists;
        }

        return RenameAt(fromParent, fromName, toParent, toName) == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>The mode of what <paramref name="handle"/> is open on.</summary>
    private static int Mode(SafeFileHandle handle, string path)
        => UnixFiles.StatusOf(handle) is { } mode ? mode : throw Failed(Marshal.GetLastPInvokeError(), path);

    /// <summary>
    /// What a failed call on <paramref name="path"/> raises, as the runtime's own file calls raise it: not found, refused, or
    /// any other fault with the system's own words.
    /// </summary>
    internal static Exception Failed(int error, string path)
    {
        var words = Marshal.GetPInvokeErrorMessage(error);

        return error switch
        {
            NoSuchEntry => new FileNotFoundException($"Could not find '{path}': {words}.", path),
            NotADirectory => new DirectoryNotFoundException($"Could not find a part of the path '{path}': {words}."),
            NoAccess or NotPermitted => new UnauthorizedAccessException($"Access to the path '{path}' is denied: {words}."),
            _ when error == Loop => new LinkOnTheWayException(path, path),
            _ => new IOException($"'{path}': {words}", error),
        };
    }

    /// <summary>The mode the runtime gives a file it makes here, the umask applied: a file made in the temporary directory, read and removed.</summary>
    private static UnixFileMode MadeFileMode()
    {
        var probe = Path.Combine(Path.GetTempPath(), "dssharness-mode-" + Guid.NewGuid().ToString("N"));

        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write))
            {
            }

            return File.GetUnixFileMode(probe);
        }
        finally
        {
            File.Delete(probe);
        }
    }

    private static SafeFileHandle Owned(int descriptor) => new((IntPtr)descriptor, ownsHandle: true);

    private static int Descriptor(SafeFileHandle handle) => handle.DangerousGetHandle().ToInt32();

    /// <summary>openat on <paramref name="parent"/>, holding it open through the call.</summary>
    private static int At(SafeFileHandle parent, string name, int flags, int mode = 0)
    {
        var added = false;

        try
        {
            parent.DangerousAddRef(ref added);
            return OpenAt(Descriptor(parent), name, flags, mode);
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
    private static int AtBytes(SafeFileHandle parent, byte[] name, int flags, int mode = 0)
    {
        var added = false;

        try
        {
            parent.DangerousAddRef(ref added);
            return OpenAtByBytes(Descriptor(parent), UnixFiles.Spoken(name), flags, mode);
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
    private static extern int OpenAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, int mode);

    /// <summary>openat with the name as the listing gave it: its bytes ended by a NUL (<see cref="UnixFiles.Spoken(byte[])"/>), the same call and the same arguments as <see cref="OpenAt"/>.</summary>
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int OpenAtByBytes(int directory, byte[] name, int flags, int mode);

    [DllImport("libc", EntryPoint = "readlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint ReadLinkAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] buffer, nuint size);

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

    [DllImport("libc", EntryPoint = "closedir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int CloseDirectoryStream(IntPtr stream);

    [DllImport("libc", EntryPoint = "renameatx_np", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameX(int fromDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string from, int toDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);
}
