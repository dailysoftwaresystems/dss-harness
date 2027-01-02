using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Where an open file stands, as each system names the file a handle holds - never by a path looked up again, which a link
/// put in place since would answer for: Windows by <c>GetFinalPathNameByHandleW</c>, its device prefix taken off; Linux by
/// the link <c>/proc/self/fd/&lt;descriptor&gt;</c>, its removal mark taken off (<see cref="ProcessKernel.Unmarked"/>);
/// macOS by libproc's <c>proc_pidfdinfo</c>, the path the kernel keeps for the descriptor's vnode. The one reader of it,
/// behind <see cref="IFileSystem.FinalPathOf"/>: what it reads is taken only once it is checked to name what is open
/// (<see cref="HeldDirectory.Named"/>), as macOS names a path deeper than it keeps by its last names alone.
/// </summary>
/// <remarks>
/// On macOS <c>fcntl(F_GETPATH)</c> answers the same path, but <c>fcntl</c> takes its third argument as a C variadic one,
/// which a P/Invoke cannot pass on Apple's arm64 calling convention; <c>proc_pidfdinfo</c> has a fixed signature, and
/// libproc is read for a process's program already (<see cref="ProcessKernel"/>).
/// </remarks>
internal static class OpenedFiles
{
    /// <summary>FILE_NAME_NORMALIZED and VOLUME_NAME_DOS: the path as its drive letter or share names it, every link followed.</summary>
    private const uint NormalizedDosName = 0;

    /// <summary>FILE_NAME_NORMALIZED and VOLUME_NAME_NT: the same path by the device its volume is.</summary>
    private const uint NormalizedDeviceName = 2;

    /// <summary>FILE_NAME_NORMALIZED and VOLUME_NAME_NONE: the same path from its volume's root.</summary>
    private const uint NormalizedBareName = 4;

    /// <summary>PROC_PIDFDVNODEPATHINFO: what <c>proc_pidfdinfo</c> answers of a descriptor on a vnode, its path among it.</summary>
    private const int VnodePathInfo = 2;

    /// <summary>
    /// sizeof(struct vnode_fdinfowithpath): the descriptor's proc_fileinfo (24 bytes), the vnode's vnode_info (152 bytes)
    /// and its path, MAXPATHLEN (1024 bytes) long.
    /// </summary>
    private const int VnodePathInfoSize = 1200;

    /// <summary>Where the vnode's path begins in struct vnode_fdinfowithpath: past its proc_fileinfo and its vnode_info.</summary>
    private const int VnodePathOffset = 24 + 152;

    /// <summary>The whole path of the file <paramref name="handle"/> holds, as this system names it.</summary>
    /// <param name="handle">An open file's handle.</param>
    /// <param name="path">The path it was opened by, which a refusal names.</param>
    /// <exception cref="IOException">
    /// The system would not name it - on Windows in its own words, naming <paramref name="path"/>, and never of a type that
    /// says nothing is there, for what is open is (<see cref="Win32Files.FailedHeld"/>) - or named no file.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">Windows would not name it to this process.</exception>
    public static string FinalPath(SafeFileHandle handle, string path)
    {
        ArgumentNullException.ThrowIfNull(handle);

        var named = OperatingSystem.IsWindows() ? OnWindows(handle, path)
            : OperatingSystem.IsMacOS() ? OnMacOs(handle)
            : OnLinux(handle);

        return Path.IsPathFullyQualified(named)
            ? named
            : throw new IOException($"the open file is named '{named}', which is no whole path");
    }

    /// <summary>
    /// The whole path of the directory or the file at <paramref name="path"/>, every link followed, as the system names it
    /// opened to read nothing of what it holds: Windows by a handle with backup semantics, which a directory takes, to read
    /// its attributes alone, sharing every access so nothing it holds is kept from anyone; macOS by a descriptor for events
    /// alone (<see cref="UnixFiles.OpenToName"/>) - the name asked through <paramref name="native"/>, and taken only once it
    /// is checked to name what was opened (<see cref="HeldDirectory.OpenedName"/>). Each takes a name under spellings of its
    /// own - another letter case, a short name, an accent written apart from its letter - which only the system tells. Linux
    /// takes a name as it is, so there it is where its links lead.
    /// </summary>
    /// <param name="native">How the name is asked and checked: this system's own, or what a test stands in for it.</param>
    /// <param name="path">The directory or the file, whole (<see cref="Whole"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is no whole path, so nothing is opened (<see cref="NotWhole"/>).</exception>
    /// <exception cref="IOException">It could not be opened, the system would not name it, or the name it gives does not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    public static string FinalPathAt(IHeldNative native, string path)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var whole = Whole(path);

        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            return LinkPaths.Resolve(whole);
        }

        SafeFileHandle opened;

        try
        {
            opened = OperatingSystem.IsWindows() ? OpenToName(whole) : UnixFiles.OpenToName(whole);
        }
        catch (UnauthorizedAccessException)
        {
            // macOS opens nothing closed to this process, not to name it alone, as Linux does; its realpath names it unopened.
            if (OperatingSystem.IsMacOS() && MacSandboxHost.RealOrUntold(whole) is { } named)
            {
                return named;
            }

            throw;
        }

        using var handle = opened;

        return HeldDirectory.OpenedName(native, handle, path);
    }

    /// <summary>
    /// Where the directory or the file at <paramref name="path"/> stands as the system opens it by that whole path - every
    /// link followed as the system follows it, and on Windows past a folder on the way this process may not open, which the
    /// system passes where the account may bypass traverse checking, as it passes one to start a program found there - by
    /// the name the system gives what it opened (<see cref="FinalPath"/>), never walked back by name as
    /// <see cref="FinalPathAt"/> takes one, which such a folder would stop. Opened on every system, to read nothing of it:
    /// Windows by a handle with backup semantics, macOS and Linux by a descriptor that only names it
    /// (<see cref="UnixFiles.OpenToName"/>) - on Linux too, where <see cref="FinalPathAt"/> opens nothing and follows the
    /// name's links as it is spelt, so there it is the system's open that says where a place stands, and its descriptor's
    /// link that names it. Null where the system opens nothing there: nothing is at it, or a directory on its way is none. One
    /// this process may not open is there, and where it stands cannot be told: raised, never answered as nothing there.
    /// </summary>
    /// <param name="path">The directory or the file, whole (<see cref="Whole"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is no whole path, so nothing is opened (<see cref="NotWhole"/>).</exception>
    /// <exception cref="IOException">It is there and could not be opened, or the system would not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    public static string? OpensAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var whole = Whole(path);
        SafeFileHandle handle;

        try
        {
            handle = OperatingSystem.IsWindows() ? OpenToName(whole) : UnixFiles.OpenToName(whole);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        using (handle)
        {
            return FinalPath(handle, whole);
        }
    }

    /// <summary>
    /// <paramref name="path"/>, where it is whole on this system (<see cref="Path.IsPathFullyQualified(string)"/>); refused
    /// where it is not (<see cref="NotWhole"/>). The one test every opener of a place asks before the system is asked
    /// anything of it.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is no whole path.</exception>
    internal static string Whole(string path) => Path.IsPathFullyQualified(path) ? path : throw NotWhole(path);

    /// <summary>
    /// The refusal of <paramref name="path"/>, no whole path, by an opener of a place: an argument no caller may give, for
    /// the system reads such a path against whatever directory is current - on Windows a drive's letter and colon alone as
    /// the directory current on that drive, and <c>\x</c> on the current drive - so which place it opens depends on where a
    /// process happens to stand, and nothing is opened by it (<see cref="NeverOpened"/>).
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    internal static ArgumentException NotWhole(string path) => new(NeverOpened(path), nameof(path));

    /// <summary>
    /// Why <paramref name="path"/>, no whole path, is never opened: the one saying of it, which the refusal of such a path
    /// (<see cref="NotWhole"/>) and every reader that tells a place opened by one as untold say alike.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    internal static string NeverOpened(string path)
        => $"'{path}' is no whole path, which is read against whatever directory is current, so it is never opened";

    /// <summary>
    /// A handle of what is at <paramref name="path"/>, every link followed, which reads nothing of it but what tells it from
    /// every other; where Windows will not open it, raised as the runtime's own file calls raise its error
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>), so a place with nothing at it - ERROR_FILE_NOT_FOUND, or ERROR_PATH_NOT_FOUND for a
    /// directory on its way, a link there leading where nothing is among them - is told apart from one that is there and
    /// will not open.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static SafeFileHandle OpenToName(string path)
    {
        var handle = CreateFileW(path, ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

        if (!handle.IsInvalid)
        {
            return handle;
        }

        var error = Marshal.GetLastPInvokeError();

        handle.Dispose();

        // An app execution alias is no link, and no open passes it: it is the entry it is, opened as itself. Whatever else no open passes stays refused.
        if (error == CannotAccess && WindowsLinks.AliasTargetOf(path) is not null)
        {
            handle = CreateFileW(path, ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | Win32Files.OpenReparsePoint, IntPtr.Zero);

            if (!handle.IsInvalid)
            {
                return handle;
            }

            error = Marshal.GetLastPInvokeError();
            handle.Dispose();
        }

        // One being deleted, or below a directory that is, is opened by nobody any more, as every other system says it.
        return FileHolds.OrNotThere<SafeFileHandle>(path, () => throw Win32Files.Failed(error, path, CancellationToken.None), directory: false, followed: true);
    }

    /// <summary>FILE_SHARE_READ, FILE_SHARE_WRITE and FILE_SHARE_DELETE.</summary>
    private const uint ShareAll = 7;

    /// <summary>FILE_READ_ATTRIBUTES: what reads what tells a file from every other, and nothing of what it holds.</summary>
    private const uint ReadAttributes = 0x80;

    /// <summary>ERROR_CANT_ACCESS_FILE: a reparse point no open follows, for nothing on the machine answers for its tag in an open.</summary>
    private const int CannotAccess = 1920;

    /// <summary>OPEN_EXISTING.</summary>
    private const uint OpenExisting = 3;

    /// <summary>FILE_FLAG_BACKUP_SEMANTICS, which opens a directory.</summary>
    private const uint BackupSemantics = 0x02000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    /// <summary>
    /// The path Windows names the file by, every link followed, without its device prefix. The letter of its drive is the mount manager's to tell, which an
    /// application's container may not ask on every Windows: denied there, it is told by the volume's device (<see cref="ByDevice(SafeFileHandle, string)"/>).
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string OnWindows(SafeFileHandle handle, string path)
    {
        try
        {
            return Named(handle, path, NormalizedDosName);
        }
        catch (UnauthorizedAccessException)
        {
            if (ByDevice(handle, path) is { } named)
            {
                return named;
            }

            throw;
        }
    }

    /// <summary>
    /// The same path told by what the open file says of itself alone, the device its volume is and its path from that volume's root, under the letter of the
    /// drive whose own root is on that device - the one <paramref name="path"/> names, else another; null where Windows does not say it, or no drive's is.
    /// </summary>
    /// <param name="handle">The open file.</param>
    /// <param name="path">The path it was opened by.</param>
    [SupportedOSPlatform("windows")]
    internal static string? ByDevice(SafeFileHandle handle, string path) => ByDevice(handle, path, Environment.GetLogicalDrives(), Win32Files.DosDevice);

    /// <summary><see cref="ByDevice(SafeFileHandle, string)"/>, of <paramref name="drives"/>, each linked to what <paramref name="linked"/> says: a test's where they stand in for the machine's.</summary>
    /// <param name="handle">The open file.</param>
    /// <param name="path">The path it was opened by.</param>
    /// <param name="drives">The root of each drive, its letter first.</param>
    /// <param name="linked">What a letter with its colon is linked to; null where it cannot be told.</param>
    [SupportedOSPlatform("windows")]
    internal static string? ByDevice(SafeFileHandle handle, string path, IReadOnlyList<string> drives, Func<string, string?> linked)
    {
        if (Volume(handle, path) is not var (device, bare))
        {
            return null;
        }

        var own = Path.GetPathRoot(PlatformPaths.WindowsUndeviced(path) ?? path);

        foreach (var root in drives.OrderBy(drive => string.Equals(drive, own, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            // What a letter is linked to tells it with nothing opened, for a drive's root may be closed to a container: this very volume, or none of it - a share,
            // which opening it would wait for, or a directory the letter is put over, a drive's root among them.
            if (linked(root[..2]) is { } link)
            {
                if (string.Equals(link, device, StringComparison.OrdinalIgnoreCase))
                {
                    return root[..^1] + bare;
                }

                continue;
            }

            using var opened = CreateFileW(root, ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

            // A letter that stands for a directory of another drive's is no volume's: its root has a path of its own.
            if (!opened.IsInvalid && Volume(opened, root) is (var its, @"\") && string.Equals(its, device, StringComparison.OrdinalIgnoreCase))
            {
                return root[..^1] + bare;
            }
        }

        return null;
    }

    /// <summary>The device the volume of the open <paramref name="handle"/> is, and its path from that volume's root; null where Windows does not say both.</summary>
    [SupportedOSPlatform("windows")]
    private static (string Device, string Bare)? Volume(SafeFileHandle handle, string path)
    {
        try
        {
            var whole = Named(handle, path, NormalizedDeviceName);
            var bare = Named(handle, path, NormalizedBareName);

            return bare.StartsWith('\\') && whole.Length > bare.Length && whole.EndsWith(bare, StringComparison.Ordinal) ? (whole[..^bare.Length], bare) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string Named(SafeFileHandle handle, string path, uint kind)
        => NamedByWindows(path, buffer => GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, kind) is > 0 and var length ? (length, 0) : (0, Marshal.GetLastPInvokeError()));

    /// <summary>
    /// <see cref="OnWindows"/>, the name asked through <paramref name="ask"/> - which fills the room it is handed and answers
    /// how long the name is, or 0 and the error Windows gave - a test's where it stands in for Windows' own.
    /// </summary>
    /// <param name="path">The path the file was opened by, which a refusal names.</param>
    /// <param name="ask">Asks the name.</param>
    /// <exception cref="IOException">Windows would not name it: as on a volume with no drive letter, which says nothing of whether the file is there.</exception>
    /// <exception cref="UnauthorizedAccessException">Windows would not name it to this process.</exception>
    [SupportedOSPlatform("windows")]
    internal static string NamedByWindows(string path, Func<char[], (uint Length, int Error)> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        var buffer = new char[512];

        while (true)
        {
            var (length, error) = ask(buffer);

            if (length == 0)
            {
                throw Win32Files.FailedHeld(error, path);
            }

            // Too short, it answers the room the path needs, its NUL counted; else the path's length, without it.
            if (length >= buffer.Length)
            {
                buffer = new char[length];
                continue;
            }

            var named = new string(buffer, 0, (int)length);

            // Answered whole by a device's prefix - \\?\C:\ or \\?\UNC\ - and read as every such prefix is: the drive's or the
            // share's path (PlatformPaths.WindowsUndeviced); one naming neither is kept as Windows gave it.
            return PlatformPaths.WindowsUndeviced(named) ?? named;
        }
    }

    /// <summary>
    /// The link Linux keeps to what <paramref name="handle"/> is open on, whatever was put at its path since: there for as
    /// long as that is open, and short however deep it is.
    /// </summary>
    /// <param name="handle">An open descriptor.</param>
    public static string DescriptorPath(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        return "/proc/self/fd/" + handle.DangerousGetHandle().ToInt32().ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The path the link <c>/proc/self/fd/&lt;descriptor&gt;</c> names, its removal mark taken off.</summary>
    [UnsupportedOSPlatform("windows")]
    private static string OnLinux(SafeFileHandle handle)
        => DescriptorPath(handle) is var link && new FileInfo(link).LinkTarget is { Length: > 0 } target
            ? ProcessKernel.Unmarked(target)
            : throw new IOException($"the link '{link}' of an open descriptor names nothing");

    /// <summary>The path libproc keeps for the descriptor's vnode.</summary>
    [SupportedOSPlatform("macos")]
    private static string OnMacOs(SafeFileHandle handle)
    {
        var buffer = new byte[VnodePathInfoSize];
        var descriptor = handle.DangerousGetHandle().ToInt32();
        var written = ProcPidFdInfo(Environment.ProcessId, descriptor, VnodePathInfo, buffer, buffer.Length);

        if (written < VnodePathInfoSize)
        {
            throw new IOException($"libproc would not name the file descriptor {descriptor.ToString(CultureInfo.InvariantCulture)} is open on", new Win32Exception(Marshal.GetLastPInvokeError()));
        }

        var path = buffer.AsSpan(VnodePathOffset);
        var end = path.IndexOf((byte)0);

        return Encoding.UTF8.GetString(end < 0 ? path : path[..end]);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("libc", EntryPoint = "proc_pidfdinfo", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ProcPidFdInfo(int pid, int descriptor, int flavor, byte[] buffer, int size);
}
