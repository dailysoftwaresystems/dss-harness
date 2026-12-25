using System.Runtime.InteropServices;

namespace DssHarness.Core.Platform;

/// <summary>
/// The error numbers a call answers on Linux and macOS that this tool tells apart, each as the system it runs on numbers
/// it - Linux's the same on every architecture .NET runs on - and the system's own words for one: the one table of them,
/// read by the calls a held directory and a file's standing are made through (<see cref="FileSystem.UnixHeld"/>,
/// <see cref="FileSystem.UnixFiles"/>), by inotify's (<see cref="Execution.InotifyHub"/>), by a signal or a reading of a
/// process (<see cref="Processes.Containment"/>, <see cref="Processes.ProcessGoing"/>) and by a reading of an account's
/// entry (<see cref="HostPlatform"/>) - no error number of these systems is spelt anywhere else. A number both systems
/// share is a constant; one they number apart is read as the system running.
/// </summary>
internal static class UnixErrors
{
    private static readonly bool OnMac = OperatingSystem.IsMacOS();

    /// <summary>EPERM: the call is not permitted - by the system, or by a filter of calls, a container's.</summary>
    public const int NotPermitted = 1;

    /// <summary>ENOENT: nothing is there.</summary>
    public const int NoSuchEntry = 2;

    /// <summary>ESRCH: no process, or no group, carries the id asked about or signalled.</summary>
    public const int NoSuchProcess = 3;

    /// <summary>EINTR: a signal ended the call before it was done; it is made again.</summary>
    public const int Interrupted = 4;

    /// <summary>ENXIO: no device, or none at the address - what Linux answers an open of a socket.</summary>
    public const int NoSuchDevice = 6;

    /// <summary>
    /// EBADF: a descriptor that is none, or is not open for what was asked of it - a read of one held to search alone.
    /// </summary>
    public const int BadDescriptor = 9;

    /// <summary>EACCES: this process may not look there, or read it.</summary>
    public const int NoAccess = 13;

    /// <summary>EEXIST: something is there already.</summary>
    public const int Exists = 17;

    /// <summary>ENOTDIR: a name on the way, or the one asked, is no directory.</summary>
    public const int NotADirectory = 20;

    /// <summary>EISDIR: what is there is a directory.</summary>
    public const int IsADirectory = 21;

    /// <summary>EINVAL: an argument the call does not take - a link read of what is none among them.</summary>
    public const int Invalid = 22;

    /// <summary>EMFILE: this process's descriptors are all taken - at <c>inotify_init1</c>, this user's instances.</summary>
    public const int TooManyOpen = 24;

    /// <summary>ENOSPC: no room is left - on the disk, for what is written; at <c>inotify_add_watch</c>, for this user's watches.</summary>
    public const int NoRoom = 28;

    /// <summary>EDQUOT: the disk gives this user no more room.</summary>
    public static readonly int QuotaExceeded = OnMac ? 69 : 122;

    /// <summary>ERANGE: the room given is too short for what is read into it - an account's entry.</summary>
    public const int TooShort = 34;

    /// <summary>EWOULDBLOCK: a lock asked for at once that another holds.</summary>
    public static readonly int WouldWait = OnMac ? 35 : 11;

    /// <summary>
    /// ENAMETOOLONG: the path, a name in it, or what a link on its way says with the rest of it, is longer than the system
    /// takes.
    /// </summary>
    public static readonly int NameTooLong = OnMac ? 63 : 36;

    /// <summary>ENOSYS: the kernel has no such call.</summary>
    public static readonly int NoSuchCall = OnMac ? 78 : 38;

    /// <summary>ENOTEMPTY: a directory that is to be empty holds something.</summary>
    public static readonly int NotEmpty = OnMac ? 66 : 39;

    /// <summary>ELOOP: a link is on the way where none is to be followed, or links lead round.</summary>
    public static readonly int Loop = OnMac ? 62 : 40;

    /// <summary>EOVERFLOW: what the call answers needs more room than it was given.</summary>
    public static readonly int Overflow = OnMac ? 84 : 75;

    /// <summary>EOPNOTSUPP: what is asked is not done there - a file system that names its files by no handle.</summary>
    public static readonly int NotSupported = OnMac ? 102 : 95;

    /// <summary>
    /// ENOTSUP: the call takes no such option there - what macOS's <c>renamex_np</c> answers a flag the file system does not
    /// take with (its rename(2)); on Linux the same number as EOPNOTSUPP.
    /// </summary>
    public static readonly int OptionNotSupported = OnMac ? 45 : 95;

    /// <summary>
    /// Whether <paramref name="error"/>, answered by a rename asked to replace nothing (<c>renameat2</c>'s
    /// <c>RENAME_NOREPLACE</c>, <c>renamex_np</c>'s and <c>renameatx_np</c>'s <c>RENAME_EXCL</c>), says no such rename is
    /// had here, and nothing of the rename itself: EINVAL, Linux's answer where the file system takes no such flag; ENOSYS,
    /// a kernel with no <c>renameat2</c>; ENOTSUP, macOS's answer where the file system takes no such flag. The one reading
    /// of it, for every rename that never replaces.
    /// </summary>
    /// <param name="error">What the rename answered.</param>
    public static bool RenameFlagRefused(int error) => error == Invalid || error == NoSuchCall || error == OptionNotSupported;

    /// <summary>
    /// What an open of a socket answers, which opens none: ENXIO on Linux (<see cref="NoSuchDevice"/>), EOPNOTSUPP on macOS
    /// (<see cref="NotSupported"/>, XNU's <c>vn_open_auth</c>). Read after both, which it is.
    /// </summary>
    public static readonly int SocketNotOpened = OnMac ? NotSupported : NoSuchDevice;

    /// <summary>The system's own words for <paramref name="error"/>.</summary>
    /// <param name="error">An error number a call answered.</param>
    public static string Said(int error) => Marshal.GetPInvokeErrorMessage(error);
}
