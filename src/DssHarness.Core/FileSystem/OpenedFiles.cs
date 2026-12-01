using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Platform;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Where an open file stands, as each system names the file a handle holds - never by a path looked up again, which a link
/// put in place since would answer for: Windows by <c>GetFinalPathNameByHandleW</c>, its device prefix taken off; Linux by
/// the link <c>/proc/self/fd/&lt;descriptor&gt;</c>, its removal mark taken off (<see cref="ProcessKernel.Unmarked"/>);
/// macOS by libproc's <c>proc_pidfdinfo</c>, the path the kernel keeps for the descriptor's vnode. The one reader of it,
/// behind <see cref="IFileSystem.FinalPathOf"/>.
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

    /// <summary>The prefix Windows puts before a drive path it answers whole.</summary>
    private const string DevicePrefix = @"\\?\";

    /// <summary>The prefix Windows puts before a share's path it answers whole, which stands for the share's own <c>\\</c>.</summary>
    private const string SharePrefix = @"\\?\UNC\";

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
    /// <exception cref="IOException">The system would not name it, or named no file.</exception>
    public static string FinalPath(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        var named = OperatingSystem.IsWindows() ? OnWindows(handle)
            : OperatingSystem.IsMacOS() ? OnMacOs(handle)
            : OnLinux(handle);

        return Path.IsPathFullyQualified(named)
            ? named
            : throw new IOException($"the open file is named '{named}', which is no whole path");
    }

    /// <summary>
    /// The whole path of the directory or the file at <paramref name="path"/>, every link followed, as the system names it
    /// opened to read nothing: Windows by a handle with backup semantics, which a directory takes, sharing every access so
    /// nothing it holds is kept from anyone; macOS by a descriptor for events alone (<see cref="UnixFiles.OpenToName"/>).
    /// Each takes a name under spellings of its own - another letter case, a short name, an accent written apart from its
    /// letter - which only the system tells. Linux takes a name as it is, so there it is where its links lead.
    /// </summary>
    /// <param name="path">The directory or the file, absolute.</param>
    /// <exception cref="IOException">It could not be opened, or the system would not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    public static string FinalPathAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            return LinkPaths.Resolve(path);
        }

        using var handle = OperatingSystem.IsWindows() ? OpenToName(path) : UnixFiles.OpenToName(path);

        return FinalPath(handle);
    }

    /// <summary>A handle of what is at <paramref name="path"/>, every link followed, which reads nothing of it.</summary>
    [SupportedOSPlatform("windows")]
    private static SafeFileHandle OpenToName(string path)
    {
        var handle = CreateFileW(path, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

        return handle.IsInvalid ? throw new IOException($"Windows would not open '{path}'", new Win32Exception(Marshal.GetLastPInvokeError())) : handle;
    }

    /// <summary>FILE_SHARE_READ, FILE_SHARE_WRITE and FILE_SHARE_DELETE.</summary>
    private const uint ShareAll = 7;

    /// <summary>OPEN_EXISTING.</summary>
    private const uint OpenExisting = 3;

    /// <summary>FILE_FLAG_BACKUP_SEMANTICS, which opens a directory.</summary>
    private const uint BackupSemantics = 0x02000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    /// <summary>The path Windows names the file by, every link followed, without its device prefix.</summary>
    [SupportedOSPlatform("windows")]
    private static string OnWindows(SafeFileHandle handle)
    {
        var buffer = new char[512];

        while (true)
        {
            var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, NormalizedDosName);

            if (length == 0)
            {
                throw new IOException("Windows would not name the open file", new Win32Exception(Marshal.GetLastPInvokeError()));
            }

            // Too short, it answers the room the path needs, its NUL counted; else the path's length, without it.
            if (length >= buffer.Length)
            {
                buffer = new char[length];
                continue;
            }

            var named = new string(buffer, 0, (int)length);

            return named.StartsWith(SharePrefix, StringComparison.OrdinalIgnoreCase) ? @"\\" + named[SharePrefix.Length..]
                : named.StartsWith(DevicePrefix, StringComparison.Ordinal) ? named[DevicePrefix.Length..]
                : named;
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
