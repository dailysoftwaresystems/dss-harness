using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static DssHarness.Core.Platform.UnixErrors;
using static DssHarness.Core.Platform.UnixFileTypes;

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
/// descriptor to stat a name below, by the C library's <c>fstatat</c>, and the name its volume keeps for one by its
/// <c>getattrlistat</c>.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal static class UnixFiles
{
    /// <summary>FILESTATUS_FLAGS_HAS_BIRTHTIME: System.Native's status holds a time of birth.</summary>
    private const int HasBirthTime = 1;

    /// <summary>AT_EMPTY_PATH, Linux's: a call asks of the descriptor itself, its path empty.</summary>
    internal const int EmptyPath = 0x1000;

    /// <summary>
    /// MAX_HANDLE_SZ, Linux's: the room a file system's handle of a file is asked into first (<see cref="HandleOf"/>); one
    /// that says it needs more is asked again with the room it says.
    /// </summary>
    private const int HandleRoom = 128;

    /// <summary>The size of macOS's struct stat of 64-bit inodes.</summary>
    private const int MacStatSize = 144;

    /// <summary>AT_SYMLINK_NOFOLLOW, as macOS spells it.</summary>
    private const int MacNoFollow = 0x20;

    /// <summary>The size of macOS's struct attrlist: its count of bitmaps and a word kept, then its five bitmaps.</summary>
    private const int MacAttributeListSize = 24;

    /// <summary>ATTR_BIT_MAP_COUNT: how many bitmaps a struct attrlist holds.</summary>
    private const ushort MacAttributeBitmaps = 5;

    /// <summary>ATTR_CMN_NAME: the name an entry is kept by, among its common attributes.</summary>
    private const uint MacCommonName = 0x1;

    /// <summary>FSOPT_NOFOLLOW: an entry that is a link asked about as itself.</summary>
    private const ulong MacAttributesNoFollow = 0x1;

    /// <summary>
    /// Room for an answer of a name alone: its length, the name's reference, and the name's bytes ended by a NUL - as many as
    /// the longest name macOS keeps, 255 UTF-16 code units, takes in UTF-8, three bytes each at most.
    /// </summary>
    private const int MacNameRoom = 4 + 8 + (255 * 3) + 1;

    /// <summary>EAGAIN in System.Native's own numbering, the one every system's number is turned into: EWOULDBLOCK, which is EAGAIN.</summary>
    private const int WouldBlockError = 0x10006;

    /// <summary>EEXIST in System.Native's own numbering.</summary>
    private const int ExistsError = 0x10014;

    /// <summary>EPERM in System.Native's own numbering: what Linux's <c>link</c> answers on a file system that keeps no second name for a file.</summary>
    private const int NotPermittedError = 0x10042;

    /// <summary>ENOTSUP in System.Native's own numbering: what macOS's <c>link</c> answers on such a file system.</summary>
    private const int NotSupportedError = 0x1003D;

    /// <summary>O_RDONLY, O_NONBLOCK, O_NOCTTY and O_CLOEXEC, as each system spells them: an open that never waits on a pipe.</summary>
    private static readonly int ReadNotWaiting = OperatingSystem.IsMacOS() ? 0x4 | 0x20000 | 0x1000000 : 0x800 | 0x100 | 0x80000;

    /// <summary>
    /// An open that reads nothing of what it opens, only names it, and never waits on a pipe: on macOS O_EVTONLY, O_NONBLOCK
    /// and O_CLOEXEC, which keep no volume from being unmounted; on Linux O_PATH and O_CLOEXEC, a descriptor that stands for
    /// a place alone (open(2)).
    /// </summary>
    private static readonly int ToNameAlone = OperatingSystem.IsMacOS() ? 0x8000 | 0x4 | 0x1000000 : 0x200000 | 0x80000;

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
    /// What a link that could not be read at <paramref name="path"/> says: none where the system says none is there -
    /// nothing there, what was read is no link, or a name on the way to it is no directory; otherwise why it was not read,
    /// raised (<see cref="LinkBytesOf"/>).
    /// </summary>
    /// <param name="error">The system's error number.</param>
    /// <param name="path">The path.</param>
    private static byte[]? Unread(int error, string path)
    {
        if (error is NoSuchEntry or Invalid or NotADirectory)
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

        throw new IOException($"Whether a link is at '{path}' cannot be told: {Said(error)}", error);
    }

    /// <summary>
    /// Opens what is at <paramref name="path"/> on macOS or Linux, its links followed, for it to be named and nothing of it
    /// read: a directory, a file or a pipe, on which it never waits.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <exception cref="FileNotFoundException">Nothing is there.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    /// <exception cref="IOException">It could not be opened.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static SafeFileHandle OpenToName(string path)
    {
        var descriptor = Open(Told(path), ToNameAlone);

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

    /// <summary>
    /// Whether <paramref name="number"/> - this system's own error number, as .NET raises it for the <see cref="IOException"/>
    /// of a refused create (its <see cref="Exception.HResult"/>) - is EEXIST: an open that makes the file or fails found
    /// something there. Read by the runtime's own table, as <see cref="WouldBlock"/> is.
    /// </summary>
    /// <param name="number">The error number.</param>
    public static bool Exists(int number) => ConvertErrorPlatformToPal(number) == ExistsError;

    /// <summary>
    /// Whether <paramref name="number"/> - this system's own error number, as <see cref="Link"/> raises it (its
    /// <see cref="Exception.HResult"/>) - says the file system keeps no second name for a file: EPERM, as Linux answers on
    /// exFAT or FAT, or ENOTSUP, as macOS does. Read by the runtime's own table, as <see cref="WouldBlock"/> is.
    /// </summary>
    /// <param name="number">The error number.</param>
    public static bool LinksRefused(int number) => ConvertErrorPlatformToPal(number) is NotPermittedError or NotSupportedError;

    /// <summary>The mode of what <paramref name="handle"/> is open on, its type's bits among it; null where it could not be read, the error in <see cref="Marshal.GetLastPInvokeError"/>.</summary>
    /// <param name="handle">An open descriptor.</param>
    public static int? StatusOf(SafeFileHandle handle) => FStat(handle, out var status) == 0 ? status.Mode : null;

    /// <summary>The user what <paramref name="path"/> leads to belongs to, by its number; null where the system does not say.</summary>
    /// <param name="path">The path.</param>
    public static long? OwnerOf(string path) => Stat(path, out var status) == 0 ? status.Owner : null;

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
    /// <param name="path">What it is open on, as a fault names it: its text made only where one does.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">It could not be asked.</exception>
    public static byte[] HeldIdentity(SafeFileHandle handle, WalkedPath path)
    {
        if (FStat(handle, out var status) != 0)
        {
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path.Text);
        }

        return Generational(Identity(status.Device, status.Inode), handle, string.Empty, path) ?? throw UnixHeld.Failed(NoSuchEntry, path.Text);
    }

    /// <summary>
    /// What tells the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds from every other file
    /// this machine holds or held (<see cref="Identity"/>), a link at its end never followed and nothing opened; null where
    /// nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it: its text made only where one does.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static byte[]? EntryIdentityAt(SafeFileHandle parent, string name, WalkedPath path)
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

            // A socket refuses an open of its own (SocketNotOpened, as each system answers it): said as one, as a stat would say it.
            throw error == SocketNotOpened ? new IOException($"'{path}' is a socket, which is no file to read") : UnixHeld.Failed(error, path);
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

        if (mode == DirectoryType)
        {
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }

        if (mode != RegularType)
        {
            throw new IOException($"'{path}' is {TypeOf(mode)}, which is no file to read");
        }

        if (SetNonBlocking(handle, 0) != 0)
        {
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);
        }
    }

    /// <summary>
    /// Whether what the system opens at <paramref name="path"/>, every link followed, is none of a regular file, a directory
    /// and a link - a FIFO, a device, a socket - by the runtime's own stat, nothing opened; false where nothing is there or a
    /// name on the way is no directory.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up - a cycle of links among the reasons.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static bool IsSpecialAt(string path)
    {
        if (Stat(Told(path), out var status) == 0)
        {
            return Standing(status) is { Regular: false, Directory: false, Link: false };
        }

        var error = Marshal.GetLastPInvokeError();

        return error is NoSuchEntry or NotADirectory ? false : throw UnixHeld.Failed(error, path);
    }

    /// <summary>
    /// Whether the system opens nothing at <paramref name="path"/>, every link followed, by the runtime's own stat, nothing
    /// opened: no entry there, a name on the way no directory, links that lead round, or a name no system takes.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static bool NothingAt(string path)
    {
        if (Stat(Told(path), out _) == 0)
        {
            return false;
        }

        var error = Marshal.GetLastPInvokeError();

        return error is NoSuchEntry or NotADirectory || error == Loop || error == NameTooLong ? true : throw UnixHeld.Failed(error, path);
    }

    /// <summary>How what <paramref name="handle"/> is open on stands, by the runtime's own stat of a descriptor.</summary>
    /// <param name="handle">An open descriptor.</param>
    /// <param name="path">What it is open on, as a fault names it.</param>
    /// <exception cref="IOException">It could not be asked.</exception>
    public static HeldStanding StandingOf(SafeFileHandle handle, string path)
        => FStat(handle, out var status) == 0 ? Standing(status) : throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);

    /// <summary>How the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds stands itself; null where nothing is there (<see cref="EntryAt(SafeFileHandle, string, string)"/>).</summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => EntryAt(parent, name, WalkedPath.Whole(path))?.Standing;

    /// <summary><see cref="StandingAt(SafeFileHandle, string, string)"/>, the entry as a walk made it: its text made only where a fault names it.</summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    internal static HeldStanding? StandingAt(SafeFileHandle parent, string name, WalkedPath path) => EntryAt(parent, name, path)?.Standing;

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
    public static (HeldStanding Standing, byte[] Identity)? EntryAt(SafeFileHandle parent, string name, string path) => EntryAt(parent, name, WalkedPath.Whole(path));

    /// <summary><see cref="EntryAt(SafeFileHandle, string, string)"/>, the entry as a walk made it: its text made only where a fault names it.</summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    internal static (HeldStanding Standing, byte[] Identity)? EntryAt(SafeFileHandle parent, string name, WalkedPath path)
    {
        if (OperatingSystem.IsLinux())
        {
            if (LStat(OpenedFiles.DescriptorPath(parent) + "/" + name, out var status) != 0)
            {
                var error = Marshal.GetLastPInvokeError();

                return error == NoSuchEntry ? null : throw UnixHeld.Failed(error, path.Text);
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

    /// <summary>How an entry stands, from macOS's struct stat of it (<see cref="MacStat(SafeFileHandle, byte[], string)"/>): each time its seconds then its nanoseconds, its creation its time of birth, as macOS keeps one; its links, st_nlink, 16 bits at 6, beside its mode.</summary>
    private static HeldStanding MacStanding(byte[] told)
        => Standing(
            BitConverter.ToUInt16(told, 4),
            BitConverter.ToInt64(told, 96),
            (BitConverter.ToInt64(told, 48), BitConverter.ToInt64(told, 56)),
            (BitConverter.ToInt64(told, 64), BitConverter.ToInt64(told, 72)),
            (BitConverter.ToInt64(told, 80), BitConverter.ToInt64(told, 88))) with { Marks = (BitConverter.ToUInt16(told, 4), BitConverter.ToUInt16(told, 6)) };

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
    /// The device the entry <paramref name="name"/> of the directory <paramref name="parent"/> holds is on, on macOS by
    /// <c>fstatat</c>, which opens nothing of it: a volume's own where one is mounted there. Null where nothing is there.
    /// </summary>
    /// <param name="parent">A directory's descriptor.</param>
    /// <param name="name">One name in it.</param>
    /// <param name="path">The entry, as a fault names it: its text made only where one does.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public static long? MacDeviceAt(SafeFileHandle parent, string name, WalkedPath path)
        => MacStat(parent, Spoken(name), path) is { } told ? BitConverter.ToInt32(told, 0) : null;

    /// <summary>
    /// What tells the entry <paramref name="name"/> of the directory <paramref name="parent"/> from every other file, by the
    /// bytes the listing gave it: on macOS by <c>fstatat</c> (<see cref="EntryAt(SafeFileHandle, string, string)"/>'s layout); Linux asks such an entry by a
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
    /// A name as the C library takes it, for a call that takes it as bytes (<see cref="MacStat(SafeFileHandle, byte[], string)"/>): its bytes ended by a NUL -
    /// a name spelt as the tool spells one, or one the listing gave as its bytes (<see cref="HeldName.Bytes"/>), which no
    /// string carries.
    /// </summary>
    /// <param name="name">The name, as it is spelt.</param>
    internal static byte[] Spoken(string name) => [.. Encoding.UTF8.GetBytes(name), 0];

    /// <summary><see cref="Spoken(string)"/>, for a name the listing gave as its bytes.</summary>
    /// <param name="name">The name's bytes, as the listing gave them, holding no NUL.</param>
    internal static byte[] Spoken(byte[] name) => [.. name, 0];

    /// <summary>macOS's struct stat of the entry <paramref name="name"/> of <paramref name="parent"/>, read by fstatat with the name's bytes ended by a NUL (<see cref="Spoken(byte[])"/>); null where nothing is there.</summary>
    private static byte[]? MacStat(SafeFileHandle parent, byte[] name, string path) => MacStat(parent, name, WalkedPath.Whole(path));

    /// <summary><see cref="MacStat(SafeFileHandle, byte[], string)"/>, the entry as a walk made it: its text made only where a fault names it.</summary>
    private static byte[]? MacStat(SafeFileHandle parent, byte[] name, WalkedPath path)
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

            return error == NoSuchEntry ? null : throw UnixHeld.Failed(error, path.Text);
        }

        return status;
    }

    /// <summary>
    /// The name macOS keeps for the entry <paramref name="name"/> of <paramref name="parent"/>, as its volume keeps it
    /// whatever letter case or form of its accents it was asked by: read by <c>getattrlistat</c> with the entry asked about
    /// as itself (<c>FSOPT_NOFOLLOW</c>) for its name alone (<c>ATTR_CMN_NAME</c>) - nothing of it opened, and nothing of
    /// the path above it read. The answer: its length; then the name's reference, where its bytes begin, counted from the
    /// reference, and how many they are, the NUL that ends them among them.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up, or nothing is there.</exception>
    internal static string MacName(SafeFileHandle parent, string name, WalkedPath path)
    {
        var asked = new byte[MacAttributeListSize];
        var answer = new byte[MacNameRoom];
        var added = false;
        int done;

        BitConverter.TryWriteBytes(asked.AsSpan(0, 2), MacAttributeBitmaps);
        BitConverter.TryWriteBytes(asked.AsSpan(4, 4), MacCommonName);

        try
        {
            parent.DangerousAddRef(ref added);

            done = GetAttributeListAt(parent.DangerousGetHandle().ToInt32(), Spoken(name), asked, answer, (nuint)answer.Length, MacAttributesNoFollow);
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
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path.Text);
        }

        var at = 4 + BitConverter.ToInt32(answer, 4);

        return Encoding.UTF8.GetString(answer.AsSpan(at, (int)BitConverter.ToUInt32(answer, 8)).TrimEnd((byte)0));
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
        var identity = new byte[DeviceAndInode];

        BitConverter.TryWriteBytes(identity.AsSpan(0, 8), device);
        BitConverter.TryWriteBytes(identity.AsSpan(8), inode);
        return identity;
    }

    /// <summary>How many of an identity's bytes are the device and the inode (<see cref="Identity"/>).</summary>
    private const int DeviceAndInode = 16;

    /// <summary>The device and inode of <paramref name="identity"/>, without the handle Linux's file system adds to them (<see cref="Identity"/>).</summary>
    /// <param name="identity">What tells a file, as <see cref="HeldIdentity"/> or <see cref="EntryIdentityAt"/> told it.</param>
    public static ReadOnlySpan<byte> DeviceAndInodeOf(byte[] identity) => identity.AsSpan(0, DeviceAndInode);

    /// <summary>
    /// <paramref name="identity"/> - a file's device and inode (<see cref="Identity"/>) - and on Linux after it the handle
    /// the file system names the file by (<see cref="HandleOf"/>); null where the entry is no longer there.
    /// </summary>
    private static byte[]? Generational(byte[] identity, SafeFileHandle at, string name, WalkedPath path)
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
    private static byte[]? HandleOf(SafeFileHandle at, string name, WalkedPath path)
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

            // The handle needs more room than it was given, and says how much.
            if (error == Overflow && BitConverter.ToInt32(handle, 0) > room)
            {
                room = BitConverter.ToInt32(handle, 0);
                continue;
            }

            // The file system names its files by no handle, the kernel has no such call, or a filter of calls - a
            // container's - refuses it; or EOVERFLOW with no more room asked: the file system could make no handle of this
            // file (an overlay's, where it is not made to export them, answers so), which is as one that names its files by
            // none.
            return error == NoSuchEntry ? null
                : error == NotSupported || error == NoSuchCall || error == NotPermitted || error == Overflow ? []
                : throw UnixHeld.Failed(error, path.Text);
        }
    }

    /// <summary>
    /// Every entry of the directory at <paramref name="path"/> but <c>.</c> and <c>..</c>, each name as the system gave it,
    /// its bytes (<see cref="HeldName.Of(byte[], PathKind)"/> reads them), with its type as the listing gives it
    /// (<c>d_type</c>: 4 a directory, 10 a link, 0 where the file system gives none), read by the runtime's own listing -
    /// which, unlike its enumeration, asks nothing of an entry, so a link in it is never followed.
    /// </summary>
    /// <param name="path">The directory, which on Linux can be the link of a descriptor under <c>/proc</c>.</param>
    /// <param name="named">The directory as a fault names it, where <paramref name="path"/> is not how its caller knows it - a
    /// descriptor's link, which names nothing the caller asked; else <paramref name="path"/>.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    /// <exception cref="IOException">It could not be listed.</exception>
    /// <exception cref="ArgumentException">It holds a NUL.</exception>
    public static List<(byte[] Name, int Type)> Listed(string path, string? named = null)
    {
        var stream = OpenDirectory(Told(path));

        if (stream == IntPtr.Zero)
        {
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), named ?? path);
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

            return read < 0 ? entries : throw UnixHeld.Failed(read, named ?? path);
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

        return new HeldStanding(size, Time(written), Time(born ?? older), Link: type == LinkType, Directory: type == DirectoryType, Regular: type == RegularType, Changed: Time(changed));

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

    /// <summary>SystemNative_Stat: the status of what a path leads to, every link followed; 0, or -1 with the error set.</summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_Stat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Stat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Status status);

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

    [DllImport("libc", EntryPoint = "getattrlistat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int GetAttributeListAt(int directory, byte[] name, byte[] attributes, byte[] answer, nuint size, ulong options);

    [DllImport("libc", EntryPoint = "name_to_handle_at", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int NameToHandleAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] handle, out int mount, int flags);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_FcntlSetIsNonBlocking", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SetNonBlocking(SafeFileHandle descriptor, int nonBlocking);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    /// <summary>
    /// Makes <paramref name="name"/> a second name of the file <paramref name="existing"/> names (<c>link</c>), in one step
    /// refused where anything stands at it - never replacing it, as a rename would.
    /// </summary>
    /// <param name="existing">The file.</param>
    /// <param name="name">Its second name, in the same volume.</param>
    /// <exception cref="IOException">It could not be made; its <see cref="Exception.HResult"/> the system's number of why, which <see cref="Exists"/> reads as something standing there.</exception>
    public static void Link(string existing, string name)
    {
        if (LinkName(existing, name) != 0)
        {
            var number = Marshal.GetLastPInvokeError();

            throw new IOException($"'{name}' could not be made a name of '{existing}': {Marshal.GetPInvokeErrorMessage(number)}", number);
        }
    }

    /// <summary>
    /// Whether <paramref name="from"/> was renamed <paramref name="to"/>, replacing nothing, in one step no other process
    /// takes beside it (<see cref="UnixHeld.RenamedReplacingNothing"/>); <see langword="false"/> where no such rename is had
    /// here - the C library has no such call, or the kernel or the file system takes no such flag.
    /// </summary>
    /// <param name="from">What is renamed, a whole path.</param>
    /// <param name="to">Its new name, a whole path.</param>
    /// <exception cref="IOException">Something stands at <paramref name="to"/> - EEXIST, its own error number - or the rename failed, in the system's words.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not rename it.</exception>
    public static bool RenamedReplacingNothing(string from, string to)
        => UnixHeld.RenamedReplacingNothing(UnixHeld.CurrentDirectory, Told(from), UnixHeld.CurrentDirectory, Told(to)) switch
        {
            null => false,
            0 => true,
            var error => throw UnixHeld.Failed(error.Value, to),
        };

    /// <summary>
    /// The identifier the file system <paramref name="path"/> lies on gives itself (<c>statfs</c>'s <c>f_fsid</c>), as sixteen
    /// lower-case hexadecimal digits of its eight bytes, in the order the system keeps them - on 64-bit Linux, whose
    /// <c>struct statfs</c> holds seven words of eight bytes before it (<see cref="FileSystemIdAt"/>).
    /// </summary>
    /// <param name="path">A path on the file system, whole.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">The system would not say it, in its own words.</exception>
    public static string FileSystemIdOf(string path)
    {
        var answer = new byte[FileSystemAnswerRoom];

        if (StatFileSystem(Told(path), answer) != 0)
        {
            throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path);
        }

        return Convert.ToHexStringLower(answer, FileSystemIdAt, 8);
    }

    /// <summary>
    /// Whether what <paramref name="handle"/> holds lies on a file system of a kind a WSL distribution mounts its Windows
    /// machine's files by, as <c>fstatfs</c>'s <c>f_type</c> says it: 9p's, FUSE's - <c>virtiofs</c> among them - or WSL 1's
    /// own (statfs(2); Linux's <c>include/uapi/linux/magic.h</c>).
    /// </summary>
    /// <param name="handle">A descriptor of Linux's.</param>
    /// <param name="path">What is asked of, as a fault names it.</param>
    /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
    /// <exception cref="IOException">The system would not say it, in its own words.</exception>
    public static bool IsOnAWindowsMount(SafeFileHandle handle, WalkedPath path)
    {
        var answer = new byte[FileSystemAnswerRoom];

        return StatFileSystemOf(handle, answer) != 0
            ? throw UnixHeld.Failed(Marshal.GetLastPInvokeError(), path.Text)
            : BitConverter.ToUInt32(answer, BitConverter.IsLittleEndian ? 0 : 4) is NinePKind or FuseKind or Wsl1Kind;
    }

    /// <summary>V9FS_MAGIC: 9p, by which WSL 2 mounts a drive.</summary>
    private const uint NinePKind = 0x01021997;

    /// <summary>FUSE_SUPER_MAGIC, which <c>virtiofs</c> gives too.</summary>
    private const uint FuseKind = 0x65735546;

    /// <summary>What WSL 1's file systems give, <c>drvfs</c> among them.</summary>
    private const uint Wsl1Kind = 0x53464846;

    [DllImport("libc", EntryPoint = "fstatfs", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatFileSystemOf(SafeFileHandle handle, byte[] answer);

    /// <summary>Where <c>f_fsid</c> lies in 64-bit Linux's <c>struct statfs</c>: after <c>f_type</c>, <c>f_bsize</c>, <c>f_blocks</c>, <c>f_bfree</c>, <c>f_bavail</c>, <c>f_files</c> and <c>f_ffree</c>, eight bytes each.</summary>
    private const int FileSystemIdAt = 7 * 8;

    /// <summary>Room for 64-bit Linux's <c>struct statfs</c> (120 bytes) and more.</summary>
    private const int FileSystemAnswerRoom = 256;

    [DllImport("libc", EntryPoint = "statfs", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatFileSystem([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] answer);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int LinkName([MarshalAs(UnmanagedType.LPUTF8Str)] string existing, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport("libc", EntryPoint = "readlink", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint ReadLink([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] buffer, nuint size);

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_ConvertErrorPlatformToPal")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ConvertErrorPlatformToPal(int number);
}
