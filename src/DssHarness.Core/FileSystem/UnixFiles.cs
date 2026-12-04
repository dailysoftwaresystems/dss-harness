using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// What .NET does not say on Linux and macOS: what an open file is - a pipe, a socket or a device reads as an ordinary
/// file by its attributes, and opening a pipe waits for a writer, past any stop - which error refused an open, how an
/// entry stands itself, and what a directory lists, no link followed to say either. Read by the runtime's own
/// System.Native, shipped with every .NET on those systems: its stat of a descriptor and of a path not followed at its end
/// (<c>SystemNative_FStat</c>, <c>SystemNative_LStat</c>), whose status keeps the type's bits as POSIX writes them, its
/// listing of a directory (<c>SystemNative_OpenDir</c>, <c>SystemNative_ReadDir</c>, <c>SystemNative_CloseDir</c>: three
/// exports of <c>libSystem.Native</c> as its <c>entrypoints.c</c> names them at release/10.0, commit
/// <c>bc2f6acd3e876a7cf1fdb35750f674fa1fa8ad3f</c>), and its table of error numbers; on macOS, which has no link of a
/// descriptor to stat a name below, by the C library's <c>fstatat</c>.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal static class UnixFiles
{
    /// <summary>S_IFMT: the bits of a mode that say a file's type.</summary>
    private const int TypeBits = 0xF000;

    /// <summary>S_IFREG: a regular file.</summary>
    private const int RegularFile = 0x8000;

    /// <summary>S_IFDIR: a directory, which an open refuses rather than waits on.</summary>
    private const int Directory = 0x4000;

    /// <summary>S_IFLNK: a link.</summary>
    private const int LinkType = 0xA000;

    /// <summary>ENOENT, the same on every system: nothing is there.</summary>
    private const int NoSuchEntry = 2;

    /// <summary>
    /// EINVAL and ENOTDIR, the same on every system: what a link was read of is none, or a name on the way to it is no
    /// directory - with <see cref="NoSuchEntry"/>, the system's word that no link is there.
    /// </summary>
    private const int NotALink = 22, NotADirectory = 20;

    /// <summary>EACCES, the same on every system, as EPERM (<see cref="NotPermitted"/>) is: this process may not look there.</summary>
    private const int NoAccess = 13;

    /// <summary>
    /// ENAMETOOLONG, as each system numbers it: the path, a name in it, or what a link on its way says with the rest of it, is
    /// longer than the system takes.
    /// </summary>
    private static readonly int NameTooLong = OperatingSystem.IsMacOS() ? 63 : 36;

    /// <summary>FILESTATUS_FLAGS_HAS_BIRTHTIME: System.Native's status holds a time of birth.</summary>
    private const int HasBirthTime = 1;

    /// <summary>AT_EMPTY_PATH, Linux's: a call asks of the descriptor itself, its path empty.</summary>
    internal const int EmptyPath = 0x1000;

    /// <summary>
    /// MAX_HANDLE_SZ, Linux's: the room a file system's handle of a file is asked into first (<see cref="HandleOf"/>); one
    /// that says it needs more is asked again with the room it says.
    /// </summary>
    private const int HandleRoom = 128;

    /// <summary>EOVERFLOW, Linux's on every architecture .NET runs on: the handle needs more room than it was given, and says how much.</summary>
    private const int Overflow = 75;

    /// <summary>
    /// EOPNOTSUPP, ENOSYS and EPERM, Linux's on every architecture .NET runs on: the file system names its files by no handle,
    /// the kernel has no such call, or a filter of calls - a container's - refuses it.
    /// </summary>
    private const int NoHandles = 95, NoSuchCall = 38, NotPermitted = 1;

    /// <summary>The size of macOS's struct stat of 64-bit inodes.</summary>
    private const int MacStatSize = 144;

    /// <summary>AT_SYMLINK_NOFOLLOW, as macOS spells it.</summary>
    private const int MacNoFollow = 0x20;

    /// <summary>EAGAIN in System.Native's own numbering, the one every system's number is turned into: EWOULDBLOCK, which is EAGAIN.</summary>
    private const int WouldBlockError = 0x10006;

    /// <summary>O_RDONLY, O_NONBLOCK, O_NOCTTY and O_CLOEXEC, as each system spells them: an open that never waits on a pipe.</summary>
    private static readonly int ReadNotWaiting = OperatingSystem.IsMacOS() ? 0x4 | 0x20000 | 0x1000000 : 0x800 | 0x100 | 0x80000;

    /// <summary>
    /// O_EVTONLY, O_NONBLOCK and O_CLOEXEC, as macOS spells them: an open that reads nothing, keeps no volume from being
    /// unmounted, and never waits on a pipe.
    /// </summary>
    private const int ForEventsNotWaiting = 0x8000 | 0x4 | 0x1000000;

    /// <summary>PATH_MAX, as each system spells it: the bytes of the longest path a call takes, the one that ends it among them.</summary>
    internal static readonly int LongestPath = OperatingSystem.IsMacOS() ? 1024 : 4096;

    /// <summary>
    /// <paramref name="path"/> as the system takes it: one holding a NUL is refused before anything is asked, for the NUL
    /// ends a path for the system and the rest of it would be cut off silently - the system asked for another name. Refused
    /// as the runtime refuses one; a held directory's own name is held to the same rule where it is checked.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    private static string Told(string path)
        => path.Contains('\0', StringComparison.Ordinal)
            ? throw new ArgumentException($"'{path}' holds a character no path can: a path is one name to the system, ended by its NUL.", nameof(path))
            : path;

    /// <summary>
    /// What the link at <paramref name="path"/> says, byte for byte as the system keeps it; <see langword="null"/> where the
    /// system says no link is there: nothing is, what is there is no link, or a name on the way is no directory. Linux keeps
    /// any bytes there, and .NET reads them as UTF-8, a byte that forms no character as U+FFFD: a name that leads elsewhere
    /// than the one the system follows.
    /// </summary>
    /// <remarks>
    /// Whatever else kept it from being read is raised, never taken for no link, and told by the system's own word, which the
    /// path's length alone cannot say: macOS counts what a link on the way says with the rest of the path against its bound
    /// (<see cref="LongestPath"/>), as BSD's lookup does, so a path well under that bound can still be more than it takes;
    /// Linux bounds the path as given and what each link says, each alone.
    /// </remarks>
    /// <param name="path">A whole path.</param>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    /// <exception cref="PathTooLongException">
    /// The system would not look it up at once: it, a name in it, or what a link on its way says with the rest of it is longer
    /// than the system takes, so whether a link is there cannot be told.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look there.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static byte[]? LinkBytesOf(string path)
    {
        Told(path);

        // A link longer than the room given is read as far as the room goes, the whole room filled: read again with more.
        for (var room = LongestPath; ; room *= 2)
        {
            var buffer = new byte[room];
            var read = ReadLink(path, buffer, (nuint)buffer.Length);

            if (read < 0)
            {
                return Unread(Marshal.GetLastPInvokeError(), path);
            }

            if (read < buffer.Length)
            {
                return buffer[..(int)read];
            }
        }
    }

    /// <summary>
    /// What a link that could not be read at <paramref name="path"/> says: none where the system says none is there;
    /// otherwise why it was not read, raised (<see cref="LinkBytesOf"/>).
    /// </summary>
    /// <param name="error">The system's error number.</param>
    /// <param name="path">The path.</param>
    private static byte[]? Unread(int error, string path)
    {
        if (error is NoSuchEntry or NotALink or NotADirectory)
        {
            return null;
        }

        if (error == NameTooLong)
        {
            throw new PathTooLongException(
                $"The system would not look up '{path}' at once: it, a name in it, or what a link on its way says with the rest of it is longer than the system takes, so whether a link is there cannot be told.");
        }

        if (error is NoAccess or NotPermitted)
        {
            throw new UnauthorizedAccessException($"This process may not look up '{path}', so whether a link is there cannot be told.");
        }

        throw new IOException($"Whether a link is at '{path}' cannot be told: {Marshal.GetPInvokeErrorMessage(error)}", error);
    }

    /// <summary>
    /// Opens what is at <paramref name="path"/> on macOS, its links followed, for it to be named and nothing of it read:
    /// a directory, a file or a pipe, on which it never waits.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static SafeFileHandle OpenToName(string path)
    {
        var descriptor = Open(Told(path), ForEventsNotWaiting);

        return descriptor < 0 ? throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path) : new SafeFileHandle((IntPtr)descriptor, ownsHandle: true);
    }

    /// <summary>
    /// Whether <paramref name="number"/> - this system's own error number, as .NET raises it for the <see cref="IOException"/>
    /// of a refused open (its <see cref="Exception.HResult"/>) - is EWOULDBLOCK: the lock an open sharing nothing asks for
    /// is held by another open, in this process or another. Read by the runtime's own table (System.Native's
    /// <c>SystemNative_ConvertErrorPlatformToPal</c>), as the number differs between systems - 11 on Linux, 35 on macOS.
    /// </summary>
    /// <param name="number">The error number.</param>
    public static bool WouldBlock(int number) => ConvertErrorPlatformToPal(number) == WouldBlockError;

    /// <summary>A file's type, by the type's bits of its mode, as a refusal says it.</summary>
    /// <param name="type">The type's bits.</param>
    public static string TypeOf(int type) => type switch
    {
        RegularFile => "a regular file",
        Directory => "a directory",
        0x1000 => "a pipe",
        0x2000 => "a character device",
        0x6000 => "a block device",
        0xA000 => "a link",
        0xC000 => "a socket",
        _ => "no regular file",
    };

    /// <summary>The mode of what <paramref name="handle"/> is open on, its type's bits among it; null where it could not be read, the error in <see cref="Marshal.GetLastPInvokeError"/>.</summary>
    /// <param name="handle">An open descriptor.</param>
    public static int? StatusOf(SafeFileHandle handle) => FStat(handle, out var status) == 0 ? status.Mode : null;

    /// <summary>
    /// The device what <paramref name="handle"/> is open on is on, as the system numbers it (<c>st_dev</c>): two directories
    /// on one volume answer alike, and a directory a volume is mounted on answers as that volume, never as the directory
    /// it is in.
    /// </summary>
    /// <param name="handle">An open descriptor.</param>
    /// <param name="path">What it is open on, as a fault names it.</param>
    /// <exception cref="IOException">It could not be asked.</exception>
    public static long DeviceOf(SafeFileHandle handle, string path)
        => FStat(handle, out var status) == 0 ? status.Device : throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);

    /// <summary>
    /// The device what <paramref name="handle"/> is open on is on and its inode there (<c>st_dev</c>, <c>st_ino</c>), which no
    /// other file holds at once - though a file made after it is gone may be given its inode again, which
    /// <see cref="HeldIdentity"/> tells.
    /// </summary>
    /// <param name="handle">An open descriptor.</param>
    /// <param name="path">What it is open on, as a fault names it.</param>
    /// <exception cref="IOException">It could not be asked.</exception>
    public static (long Device, long Inode) IdentityOf(SafeFileHandle handle, string path)
        => FStat(handle, out var status) == 0 ? (status.Device, status.Inode) : throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);

    /// <summary>What tells what <paramref name="handle"/> is open on from every other file this machine holds or held (<see cref="Identity"/>), read by the handle.</summary>
    /// <param name="handle">An open descriptor.</param>
    /// <param name="path">What it is open on, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">It could not be asked.</exception>
    public static byte[] HeldIdentity(SafeFileHandle handle, string path)
    {
        var (device, inode) = IdentityOf(handle, path);

        return Generational(Identity(device, inode), handle, string.Empty, path) ?? throw UnixHeld.Failed(NoSuchEntry, path);
    }

    /// <summary>
    /// What tells the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds from every other file
    /// this machine holds or held (<see cref="Identity"/>), a link at its end never followed and nothing opened; null where
    /// nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static byte[]? EntryIdentityAt(SafeFileHandle parent, string name, string path)
        => EntryAt(parent, name, path) is { } entry ? Generational(entry.Identity, parent, name, path) : null;

    /// <summary>
    /// Opens <paramref name="path"/> to read, its links followed, without ever waiting on a pipe: opened not to wait, then
    /// asked by its descriptor what it is - so a pipe put at the path between a look and the open is met here, never
    /// waited on - and refused where it is no regular file, before a byte is read. A directory is refused as the runtime
    /// refuses one.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The open file, which then reads as any file does.</returns>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, or it is a directory.</exception>
    /// <exception cref="IOException">It is a pipe, a socket or a device, or could not be opened.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static SafeFileHandle OpenRegular(string path)
    {
        var descriptor = Open(Told(path), ReadNotWaiting);

        if (descriptor < 0)
        {
            var error = Marshal.GetLastPInvokeError();

            // A socket refuses an open of its own (ENXIO): said as one, as a stat would say it.
            throw error == 6 ? new IOException($"'{path}' is a socket, which is no file to read") : UnixHeld.Failed(error, path);
        }

        var handle = new SafeFileHandle((IntPtr)descriptor, ownsHandle: true);

        try
        {
            RequireRegular(handle, path);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Refuses what <paramref name="handle"/> is open on - opened not to wait - where it is no regular file, before a byte is
    /// read: a directory as the runtime refuses one, a pipe, a socket or a device said; and lets a regular file's reads wait
    /// as any file's do.
    /// </summary>
    /// <param name="handle">A descriptor opened with O_NONBLOCK.</param>
    /// <param name="path">The file, as a refusal names it.</param>
    /// <exception cref="UnauthorizedAccessException">It is a directory.</exception>
    /// <exception cref="IOException">It is no regular file, or what it is could not be read.</exception>
    public static void RequireRegular(SafeFileHandle handle, string path)
    {
        var mode = (StatusOf(handle) ?? throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path)) & TypeBits;

        if (mode == Directory)
        {
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }

        if (mode != RegularFile)
        {
            throw new IOException($"'{path}' is {TypeOf(mode)}, which is no file to read");
        }

        if (SetNonBlocking(handle, 0) != 0)
        {
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <summary>
    /// How what is at <paramref name="path"/> stands itself, a link at its end never followed and nothing opened, by the
    /// runtime's own lstat; null where nothing is there.
    /// </summary>
    /// <param name="path">A path, the last name of which is asked about.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static HeldStanding? StandingAt(string path)
    {
        if (LStat(Told(path), out var status) == 0)
        {
            return Standing(status);
        }

        var error = Marshal.GetLastPInvokeError();

        return error == NoSuchEntry ? null : throw UnixHeld.Failed(error, path);
    }

    /// <summary>How what <paramref name="handle"/> is open on stands, by the runtime's own stat of a descriptor.</summary>
    /// <param name="handle">An open descriptor.</param>
    /// <param name="path">What it is open on, as a fault names it.</param>
    /// <exception cref="IOException">It could not be asked.</exception>
    public static HeldStanding StandingOf(SafeFileHandle handle, string path)
        => FStat(handle, out var status) == 0 ? Standing(status) : throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);

    /// <summary>How the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds stands itself; null where nothing is there (<see cref="EntryAt"/>).</summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => EntryAt(parent, name, path)?.Standing;

    /// <summary>
    /// How the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds stands itself, and what tells it
    /// from every other file on this machine now (its device and inode; <see cref="EntryIdentityAt"/> tells it from every
    /// file there was too), a link at its end never followed and nothing opened: on
    /// Linux by the runtime's own lstat of the name below the descriptor's link under <c>/proc</c>, which is the directory
    /// held whatever was put at its path since; on macOS, which has no link of a descriptor, by <c>fstatat</c> with
    /// <c>AT_SYMLINK_NOFOLLOW</c> into macOS's struct stat of 64-bit inodes - <c>fstatat$INODE64</c> on Intel, plain on
    /// Apple's own processors, whose C library has only that one. Null where nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static (HeldStanding Standing, byte[] Identity)? EntryAt(SafeFileHandle parent, string name, string path)
    {
        if (OperatingSystem.IsLinux())
        {
            if (LStat(OpenedFiles.DescriptorPath(parent) + "/" + name, out var status) != 0)
            {
                var error = Marshal.GetLastPInvokeError();

                return error == NoSuchEntry ? null : throw UnixHeld.Failed(error, path);
            }

            return (Standing(status), Identity(status.Device, status.Inode));
        }

        if (MacStat(parent, Spoken(name), path) is not { } told)
        {
            return null;
        }

        // struct stat: st_dev, 32 bits, at 0 and st_ino at 8; st_mode, 16 bits, at 4; st_mtimespec at 48, st_ctimespec at 64
        // and st_birthtimespec at 80, each the seconds then the nanoseconds as 64-bit numbers; st_size at 96. macOS keeps a
        // time of birth on every volume, as the runtime takes it there.
        return (MacStanding(told), Identity(BitConverter.ToInt32(told, 0), BitConverter.ToInt64(told, 8)));
    }

    /// <summary>How an entry stands, from macOS's struct stat of it (<see cref="MacStat"/>): each time its seconds then its nanoseconds, its creation its time of birth, as macOS keeps one.</summary>
    private static HeldStanding MacStanding(byte[] told)
        => Standing(
            BitConverter.ToUInt16(told, 4),
            BitConverter.ToInt64(told, 96),
            (BitConverter.ToInt64(told, 48), BitConverter.ToInt64(told, 56)),
            (BitConverter.ToInt64(told, 64), BitConverter.ToInt64(told, 72)),
            (BitConverter.ToInt64(told, 80), BitConverter.ToInt64(told, 88)));

    /// <summary>
    /// How the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds stands itself, by the bytes the
    /// listing gave it (<see cref="HeldName.Bytes"/>): on macOS by <c>fstatat</c>; Linux asks such an entry by a descriptor
    /// of its own instead (<see cref="UnixHeld.StandingAt(SafeFileHandle, byte[], string)"/>). Null where nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">The name's bytes, as the listing gave them.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path)
        => MacStat(parent, Spoken(name), path) is { } told ? MacStanding(told) : null;

    /// <summary>
    /// The type's bits of the mode of the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds, by
    /// its bytes, on macOS by <c>fstatat</c>, which opens nothing of it; null where nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">The name's bytes.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static int? MacTypeAt(SafeFileHandle parent, byte[] name, string path)
        => MacStat(parent, Spoken(name), path) is { } told ? BitConverter.ToUInt16(told, 4) & TypeBits : null;

    /// <summary>
    /// What tells the entry <paramref name="name"/> of the directory <paramref name="parent"/> from every other file, by the
    /// bytes the listing gave it: on macOS by <c>fstatat</c> (<see cref="EntryAt"/>'s layout); Linux asks such an entry by a
    /// descriptor of its own instead (<see cref="UnixHeld.EntryIdentityOf(SafeFileHandle, byte[], string)"/>). Null where
    /// nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">The name's bytes, as the listing gave them.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static byte[]? IdentityAt(SafeFileHandle parent, byte[] name, string path)
        => MacStat(parent, Spoken(name), path) is { } told ? Identity(BitConverter.ToInt32(told, 0), BitConverter.ToInt64(told, 8)) : null;

    /// <summary>
    /// A name as the C library takes it, for a call that takes it as bytes (<see cref="MacStat"/>): its bytes ended by a NUL -
    /// a name spelt as the tool spells one, or one the listing gave as its bytes (<see cref="HeldName.Bytes"/>), which no
    /// string carries.
    /// </summary>
    /// <param name="name">The name, as it is spelt.</param>
    internal static byte[] Spoken(string name) => [.. Encoding.UTF8.GetBytes(name), 0];

    /// <summary><see cref="Spoken(string)"/>, for a name the listing gave as its bytes.</summary>
    /// <param name="name">The name's bytes, as the listing gave them, holding no NUL.</param>
    internal static byte[] Spoken(byte[] name) => [.. name, 0];

    /// <summary>macOS's struct stat of the entry <paramref name="name"/> of <paramref name="parent"/>, read by fstatat with the name's bytes ended by a NUL (<see cref="Spoken(byte[])"/>); null where nothing is there.</summary>
    private static byte[]? MacStat(SafeFileHandle parent, byte[] name, string path)
    {
        var status = new byte[MacStatSize];
        var added = false;
        int done;

        try
        {
            parent.DangerousAddRef(ref added);

            var descriptor = parent.DangerousGetHandle().ToInt32();

            done = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? FStatAt64(descriptor, name, status, MacNoFollow)
                : FStatAt(descriptor, name, status, MacNoFollow);
        }
        finally
        {
            if (added)
            {
                parent.DangerousRelease();
            }
        }

        if (done != 0)
        {
            var error = Marshal.GetLastPInvokeError();

            return error == NoSuchEntry ? null : throw UnixHeld.Failed(error, path);
        }

        return status;
    }

    /// <summary>
    /// What tells a file from every other this machine holds or held: its device and inode as 16 bytes, the device then the
    /// inode, each as the machine writes it - and on Linux after them the handle its file system names it by
    /// (<see cref="Generational"/>). A file made after another is gone may be given that one's inode again - Linux's ext4
    /// may give a freed one to the next file made at once - and only the handle, which holds the inode's generation, tells
    /// the two apart; macOS gives no inode of a volume again (APFS numbers each anew; HFS+ only once its count wrapped).
    /// Where the file system names its files by no handle, the device and inode alone.
    /// </summary>
    private static byte[] Identity(long device, long inode)
    {
        var identity = new byte[16];

        BitConverter.TryWriteBytes(identity.AsSpan(0, 8), device);
        BitConverter.TryWriteBytes(identity.AsSpan(8), inode);
        return identity;
    }

    /// <summary>
    /// <paramref name="identity"/> - a file's device and inode (<see cref="Identity"/>) - and on Linux after it the handle
    /// the file system names the file by (<see cref="HandleOf"/>); null where the entry is no longer there.
    /// </summary>
    private static byte[]? Generational(byte[] identity, SafeFileHandle at, string name, string path)
        => !OperatingSystem.IsLinux() ? identity : HandleOf(at, name, path) is { } handle ? [.. identity, .. handle] : null;

    /// <summary>
    /// The handle the file system names the entry <paramref name="name"/> of <paramref name="at"/> by - the entry itself,
    /// never what a link at its end leads to, and <paramref name="at"/> itself where the name is empty - by Linux's
    /// <c>name_to_handle_at</c>: the handle's type, then its bytes, which hold the inode's generation, so a file given an
    /// inode another had is told from it. Empty where the file system names its files by no handle, the kernel or the C
    /// library has no such call, or a filter of calls refuses it; null where nothing is there.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be asked.</exception>
    private static byte[]? HandleOf(SafeFileHandle at, string name, string path)
    {
        var room = HandleRoom;

        while (true)
        {
            // struct file_handle: handle_bytes, then handle_type, each 32 bits, then the handle's bytes.
            var handle = new byte[8 + room];
            BitConverter.TryWriteBytes(handle.AsSpan(0, 4), room);
            var added = false;
            int done;

            try
            {
                at.DangerousAddRef(ref added);
                done = NameToHandleAt(at.DangerousGetHandle().ToInt32(), name, handle, out _, name.Length == 0 ? EmptyPath : 0);
            }
            catch (EntryPointNotFoundException)
            {
                return [];
            }
            finally
            {
                if (added)
                {
                    at.DangerousRelease();
                }
            }

            if (done == 0)
            {
                return handle.AsSpan(4, 4 + BitConverter.ToInt32(handle, 0)).ToArray();
            }

            var error = Marshal.GetLastPInvokeError();

            if (error == Overflow && BitConverter.ToInt32(handle, 0) > room)
            {
                room = BitConverter.ToInt32(handle, 0);
                continue;
            }

            // EOVERFLOW with no more room asked: the file system could make no handle of this file (an overlay's, where it
            // is not made to export them, answers so), which is as one that names its files by none.
            return error == NoSuchEntry ? null
                : error is NoHandles or NoSuchCall or NotPermitted or Overflow ? []
                : throw UnixHeld.Failed(error, path);
        }
    }

    /// <summary>
    /// Every entry of the directory at <paramref name="path"/> but <c>.</c> and <c>..</c>, each name as the system gave it,
    /// its bytes (<see cref="HeldName.Of(byte[], PathKind)"/> reads them), with its type as the listing gives it
    /// (<c>d_type</c>: 4 a directory, 10 a link, 0 where the file system gives none), read by the runtime's own listing -
    /// which, unlike its enumeration, asks nothing of an entry, so a link in it is never followed.
    /// </summary>
    /// <param name="path">The directory, which on Linux can be the link of a descriptor under <c>/proc</c>.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    /// <exception cref="IOException">It could not be listed.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static List<(byte[] Name, int Type)> Listed(string path)
    {
        var stream = OpenDirectory(Told(path));

        if (stream == IntPtr.Zero)
        {
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);
        }

        try
        {
            var entries = new List<(byte[] Name, int Type)>();

            // One entry at a time, each read into room of the caller's and its name held in the stream's own buffer until the
            // next is read: 0 an entry, -1 the end, else the error number the system set.
            int read;

            while ((read = ReadDirectory(stream, out var entry)) == 0)
            {
                // Where the system's dirent gives the name's length it is given; where not, -1, and the name ends at a NUL.
                var length = entry.NameLength >= 0 ? entry.NameLength : LengthUpToNull(entry.Name);

                if (length == 0 || IsDot(entry.Name, length, 1) || IsDot(entry.Name, length, 2))
                {
                    continue;
                }

                var name = new byte[length];
                Marshal.Copy(entry.Name, name, 0, length);
                entries.Add((name, entry.InodeType));
            }

            return read < 0 ? entries : throw UnixHeld.Failed(read, path);
        }
        finally
        {
            _ = CloseDirectory(stream);
        }
    }

    /// <summary>How many bytes <paramref name="name"/> holds before its NUL.</summary>
    private static int LengthUpToNull(IntPtr name)
    {
        var length = 0;

        while (Marshal.ReadByte(name, length) != 0)
        {
            length++;
        }

        return length;
    }

    /// <summary>Whether <paramref name="name"/> is <paramref name="dots"/> dots and nothing more: <c>.</c> or <c>..</c>.</summary>
    private static bool IsDot(IntPtr name, int length, int dots)
        => length == dots && Enumerable.Range(0, dots).All(at => Marshal.ReadByte(name, at) == (byte)'.');

    /// <summary>How a status System.Native read stands, as the runtime reads each of its parts of a path.</summary>
    private static HeldStanding Standing(in Status status)
        => Standing(
            status.Mode,
            status.Size,
            (status.WriteTime, status.WriteTimeNanoseconds),
            (status.ChangeTime, status.ChangeTimeNanoseconds),
            (status.Flags & HasBirthTime) != 0 ? (status.BirthTime, status.BirthTimeNanoseconds) : null);

    /// <summary>
    /// How an entry stands, from its mode, its size and its times, as the runtime reads them of a path (FileStatus): each time
    /// its seconds since 1970 and its nanoseconds; its creation its time of birth where the system keeps one, and the older of
    /// its last write and its last change where it does not.
    /// </summary>
    private static HeldStanding Standing(int mode, long size, (long Seconds, long Nanoseconds) written, (long Seconds, long Nanoseconds) changed, (long Seconds, long Nanoseconds)? born)
    {
        var type = mode & TypeBits;
        var older = written.Seconds < changed.Seconds || (written.Seconds == changed.Seconds && written.Nanoseconds < changed.Nanoseconds) ? written : changed;

        return new HeldStanding(size, Time(written), Time(born ?? older), Link: type == LinkType, Directory: type == Directory, Regular: type == RegularFile, Changed: Time(changed));

        static DateTime Time((long Seconds, long Nanoseconds) time)
            => DateTimeOffset.FromUnixTimeSeconds(time.Seconds).AddTicks(time.Nanoseconds / TimeSpan.NanosecondsPerTick).UtcDateTime;
    }

    /// <summary>
    /// The head of System.Native's FileStatus, as the runtime lays it out on every system it runs on - its flags, its mode,
    /// its owner and group, then its size and its six times as 64-bit numbers, then its device, the device a special file
    /// is, and its inode - in room enough for the whole of it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Size = 512)]
    private struct Status
    {
        public int Flags;
        public int Mode;
        public uint Owner;
        public uint Group;
        public long Size;
        public long AccessTime;
        public long AccessTimeNanoseconds;
        public long WriteTime;
        public long WriteTimeNanoseconds;
        public long ChangeTime;
        public long ChangeTimeNanoseconds;
        public long BirthTime;
        public long BirthTimeNanoseconds;
        public long Device;
        public long SpecialDevice;
        public long Inode;
    }

    /// <summary>
    /// System.Native's <c>DirectoryEntry</c>, as <c>pal_io.h</c> of the runtime's <c>release/10.0</c> lays it out (read at
    /// commit <c>bc2f6acd3e876a7cf1fdb35750f674fa1fa8ad3f</c>, 2026-11-27; the same layout as the runtime's managed
    /// <c>Interop.Sys.DirectoryEntry</c>): the address of the entry's name, which is where the system keeps it in the
    /// directory stream's own buffer until the next entry is read; its length in characters where the system's dirent gives
    /// one (<c>d_namlen</c>, on macOS), and -1 where it does not, the name then ending at a NUL; and the inode's type as
    /// dirent's <c>d_type</c>, 0 where the file system gives none.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DirectoryEntry
    {
        public IntPtr Name;
        public int NameLength;
        public int InodeType;
    }

    /// <summary>SystemNative_FStat: a descriptor's status into <paramref name="status"/>; 0, or -1 with the error set.</summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_FStat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FStat(SafeFileHandle descriptor, out Status status);

    /// <summary>SystemNative_LStat: a path's status itself, its last name not followed; 0, or -1 with the error set.</summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_LStat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Status status);

    /// <summary>
    /// SystemNative_OpenDir: a directory stream over <paramref name="path"/> (the C library's <c>opendir</c>, its EINTR
    /// retried), or <see cref="IntPtr.Zero"/> with the error set. Every entry of the three below is an export of the
    /// runtime's <c>libSystem.Native</c> as its <c>entrypoints.c</c> names them at the commit above; neither
    /// <c>SystemNative_ReadDirR</c> nor <c>SystemNative_GetReadDirRBufferSize</c> is among them.
    /// </summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_OpenDir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern IntPtr OpenDirectory([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    /// <summary>
    /// SystemNative_ReadDir: the next entry of the stream into <paramref name="entry"/> - 0 with one, -1 at the end of the
    /// stream (the entry set to nothing), else the error number the system set. The name it tells is where the system keeps
    /// it in the stream's own buffer, and is gone with the next call.
    /// </summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_ReadDir")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ReadDirectory(IntPtr directory, out DirectoryEntry entry);

    /// <summary>SystemNative_CloseDir: closes the stream (the C library's <c>closedir</c>, its EINTR taken as done); 0, or -1 with the error set.</summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_CloseDir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int CloseDirectory(IntPtr directory);

    [DllImport("libc", EntryPoint = "fstatat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FStatAt64(int directory, byte[] name, byte[] status, int flags);

    [DllImport("libc", EntryPoint = "fstatat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FStatAt(int directory, byte[] name, byte[] status, int flags);

    [DllImport("libc", EntryPoint = "name_to_handle_at", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int NameToHandleAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] handle, out int mount, int flags);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_FcntlSetIsNonBlocking", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SetNonBlocking(SafeFileHandle descriptor, int nonBlocking);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "readlink", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint ReadLink([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] buffer, nuint size);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_ConvertErrorPlatformToPal")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ConvertErrorPlatformToPal(int number);
}
