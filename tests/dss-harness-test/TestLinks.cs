using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>The links tests make, each made one way.</summary>
internal static class TestLinks
{
    /// <summary>READ_CONTROL: the right to read what an entry's security is.</summary>
    private const uint ReadControl = 0x00020000;

    /// <summary>WRITE_DAC: the right to change who may do what to an entry.</summary>
    private const uint WriteDac = 0x00040000;

    /// <summary>FILE_SHARE_READ, FILE_SHARE_WRITE and FILE_SHARE_DELETE: nothing else refused while it is open.</summary>
    private const uint ShareAll = 7;

    /// <summary>OPEN_EXISTING.</summary>
    private const uint OpenExisting = 3;

    /// <summary>FILE_FLAG_BACKUP_SEMANTICS: a directory opened as any entry is.</summary>
    private const uint BackupSemantics = 0x02000000;

    /// <summary>FILE_FLAG_OPEN_REPARSE_POINT: a link opened as itself, never followed.</summary>
    private const uint OpenReparsePoint = 0x00200000;

    /// <summary>DACL_SECURITY_INFORMATION: the discretionary list alone.</summary>
    private const uint DiscretionaryAclInformation = 4;

    /// <summary>Makes <paramref name="link"/> a directory junction leading to <paramref name="target"/>: Windows only, where it needs no privilege.</summary>
    /// <param name="link">Where the junction goes.</param>
    /// <param name="target">The directory it leads to.</param>
    public static void Junction(string link, string target)
    {
        // Inside Windows' container Windows makes no junction for any program: a symbolic link stands in for it there.
        if (ProcessView.InAContainer)
        {
            Directory.CreateSymbolicLink(Path.GetFullPath(link), Path.GetFullPath(target));
            TestContext.Current.TestOutputHelper?.WriteLine($"'{link}' is a symbolic link: Windows makes no junction inside its container, so what holds of a junction alone is not shown here");
            return;
        }

        // Both in Windows' own separators: mklink reads what cmd hands it, and cmd reads a name of forward slashes as a
        // switch - a path git answers with, as `rev-parse --absolute-git-dir` does, would be read as its first part.
        using var mklink = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            ArgumentList = { "/c", "mklink", "/J", Path.GetFullPath(link), Path.GetFullPath(target) },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;

        var error = mklink.StandardError.ReadToEnd();
        mklink.WaitForExit();

        Assert.True(mklink.ExitCode == 0, $"mklink /J failed: {error}");
    }

    /// <summary>Turns the empty directory at <paramref name="directory"/> into a symbolic link to <paramref name="target"/> where it stands, which a program inside Windows' container may do where this user makes links.</summary>
    /// <returns>Whether Windows let it.</returns>
    [SupportedOSPlatform("windows")]
    public static bool Turned(string directory, string target)
    {
        using var held = CreateFileW(directory, 0x100, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        var (native, said) = (Encoding.Unicode.GetBytes(@"\??\" + target), Encoding.Unicode.GetBytes(target));
        var point = new byte[20 + native.Length + said.Length];

        BinaryPrimitives.WriteUInt32LittleEndian(point, 0xA000000C);
        BinaryPrimitives.WriteUInt16LittleEndian(point.AsSpan(4), (ushort)(12 + native.Length + said.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(point.AsSpan(10), (ushort)native.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(point.AsSpan(12), (ushort)native.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(point.AsSpan(14), (ushort)said.Length);
        native.CopyTo(point, 20);
        said.CopyTo(point, 20 + native.Length);

        return !held.IsInvalid && DeviceIoControl(held, 0x000900A4, point, (uint)point.Length, null, 0, out _, IntPtr.Zero);
    }

    /// <summary>
    /// Makes <paramref name="link"/> lead to the directory <paramref name="target"/>: a junction on Windows, which needs no
    /// privilege there, and a symbolic link elsewhere.
    /// </summary>
    /// <param name="link">Where the link goes.</param>
    /// <param name="target">The directory it leads to.</param>
    public static void DirectoryLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Junction(link, target);
        }
        else
        {
            Directory.CreateSymbolicLink(link, target);
        }
    }

    /// <summary>
    /// Makes <paramref name="link"/> the file <paramref name="target"/> as well, nothing of it written: a hard link where both
    /// are on one volume, else a symbolic link where the system lets this user make one, else a copy. Removing the link
    /// removes nothing of the file.
    /// </summary>
    /// <param name="link">Where the link goes.</param>
    /// <param name="target">The file it is.</param>
    public static void FileLink(string link, string target)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(target);

        if (OperatingSystem.IsWindows()
            ? CreateHardLinkW(link, target, IntPtr.Zero)
            : HardLink([.. Encoding.UTF8.GetBytes(target), 0], [.. Encoding.UTF8.GetBytes(link), 0]) == 0)
        {
            return;
        }

        if (!Try(() => File.CreateSymbolicLink(link, target)))
        {
            File.Copy(target, link);
        }
    }

    /// <summary>Removes <paramref name="link"/>, one that <see cref="DirectoryLink"/> made, and nothing of what it leads to.</summary>
    /// <param name="link">The link.</param>
    public static void RemoveDirectoryLink(string link)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.Delete(link);
        }
        else
        {
            File.Delete(link);
        }
    }

    /// <summary>
    /// Renames <paramref name="from"/> to <paramref name="to"/> as Win32 does, each taken as it is spelt: a
    /// <paramref name="to"/> in Windows' own form (under <c>\\?\</c>) keeps a name the runtime's own move refuses, as one
    /// ending in a space or a dot, which it reads as a root apart. Windows only, as such a name is.
    /// </summary>
    /// <param name="from">What is renamed, by its whole path.</param>
    /// <param name="to">Its new name, by its whole path.</param>
    public static void Renamed(string from, string to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (!MoveFileW(from, to))
        {
            throw new IOException($"'{from}' could not be renamed to '{to}': {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
        }
    }

    /// <summary>
    /// <paramref name="path"/> by the number of the volume it is on, as Windows mounts one on a directory, for
    /// <see cref="Junction"/>: Windows only.
    /// </summary>
    /// <param name="path">A whole path on a drive.</param>
    public static string OnItsVolume(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var volume = new StringBuilder(50);

        Assert.True(GetVolumeNameForVolumeMountPointW(root, volume, (uint)volume.Capacity));

        return volume + path[root.Length..];
    }

    /// <summary>
    /// <paramref name="path"/> by the short name Windows keeps for what is there, as cmd spells it; null where it cannot be
    /// asked: Windows only.
    /// </summary>
    /// <param name="path">What is there, by a whole path.</param>
    public static string? ShortOf(string path)
    {
        // cmd reads its command line as it is written, quotes and all: the line is handed whole, never quoted again.
        var start = new ProcessStartInfo("cmd.exe", $"/d /c for %I in (\"{path}\") do @echo %~sI")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        using var process = Process.Start(start);

        if (process is null)
        {
            return null;
        }

        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();

        return process.ExitCode == 0 && text.Length > 0 ? text : null;
    }

    /// <summary>
    /// Closes <paramref name="directory"/> to this user's listing while the scope lasts, as the system still passes through
    /// it: on Linux and macOS by its mode, searched alone (0100); on Windows by a denial of its listing, and of reading the
    /// attributes of each of its <paramref name="entries"/> or passing through one - the entry itself, a link never
    /// followed, so what one leads to keeps them. Null, nothing left closed, where this user lists it all the same, as root
    /// reads past a mode, and an elevated process with the right to back files up past an access list.
    /// </summary>
    /// <param name="directory">The directory, by a whole path.</param>
    /// <param name="entries">The names of the entries in it denied on Windows.</param>
    public static IDisposable? Unlisted(string directory, params string[] entries)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(entries);

        IDisposable closed;

        if (OperatingSystem.IsWindows())
        {
            closed = WindowsDenied(directory, entries, FileSystemRights.ListDirectory, FileSystemRights.ReadAttributes | FileSystemRights.Traverse);
        }
        else
        {
            closed = UnixUnlisted(directory);
        }

        try
        {
            Directory.GetFileSystemEntries(directory);
        }
        catch (UnauthorizedAccessException)
        {
            return closed;
        }

        closed.Dispose();
        return null;
    }

    /// <summary>
    /// Has Windows deny the removal of the directory or junction at <paramref name="path"/> - a link itself, never what it
    /// leads to - while the scope lasts, whoever asks: it is read-only, which the file system refuses to remove (access
    /// denied) whatever the account may do. An access list denies nothing to a process holding the right to restore files,
    /// as an administrator's elevated one does where what started it turned that right on - Git's bash, as on a CI machine.
    /// </summary>
    /// <param name="path">What is not to be removed, by a whole path.</param>
    [SupportedOSPlatform("windows")]
    public static IDisposable Undeletable(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var attributes = File.GetAttributes(path);

        File.SetAttributes(path, attributes | FileAttributes.ReadOnly);

        return new Ending(() =>
        {
            // Gone where the denial did not hold, which is the test's to say.
            if (Directory.Exists(path))
            {
                File.SetAttributes(path, attributes);
            }
        });
    }

    /// <summary><see cref="Unlisted"/> on Linux and macOS: the directory's mode search alone, its own mode back after.</summary>
    [UnsupportedOSPlatform("windows")]
    private static IDisposable UnixUnlisted(string directory)
    {
        var mode = File.GetUnixFileMode(directory);

        File.SetUnixFileMode(directory, UnixFileMode.UserExecute);

        return new Ending(() => File.SetUnixFileMode(directory, mode));
    }

    /// <summary>
    /// The denials of <see cref="Unlisted"/> on Windows: <paramref name="ofDirectory"/> of the
    /// directory, and <paramref name="ofEntries"/> of each entry, whose own security is read and written by a handle to it
    /// opened as itself (<c>FILE_FLAG_OPEN_REPARSE_POINT</c>) - the runtime's own way of setting it follows a link - and kept
    /// open, so its security is put back by the right it was opened with, whatever was denied since.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static IDisposable WindowsDenied(string directory, string[] entries, FileSystemRights ofDirectory, FileSystemRights ofEntries)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        var kept = new List<(SafeFileHandle Handle, byte[] Security)>();
        var denial = new FileSystemAccessRule(user, ofDirectory, AccessControlType.Deny);
        var info = new DirectoryInfo(directory);
        var own = info.GetAccessControl();
        var closed = new Ending(() =>
        {
            own.RemoveAccessRule(denial);
            info.SetAccessControl(own);

            foreach (var (handle, security) in kept)
            {
                SetDiscretionaryAcl(handle, new RawSecurityDescriptor(security, 0));
                handle.Dispose();
            }
        });

        try
        {
            foreach (var entry in entries)
            {
                var handle = CreateFileW(Path.Combine(directory, entry), ReadControl | WriteDac, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);

                if (handle.IsInvalid)
                {
                    var error = Marshal.GetLastPInvokeError();
                    handle.Dispose();

                    throw new IOException($"'{entry}' in '{directory}' could not be opened: {Marshal.GetPInvokeErrorMessage(error)}");
                }

                var security = DiscretionaryAclOf(handle);
                var denied = new RawSecurityDescriptor(security, 0);

                kept.Add((handle, security));
                denied.DiscretionaryAcl!.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessDenied, (int)ofEntries, user, isCallback: false, opaque: null));
                SetDiscretionaryAcl(handle, denied);
            }

            own.AddAccessRule(denial);
            info.SetAccessControl(own);
        }
        catch
        {
            closed.Dispose();
            throw;
        }

        return closed;
    }

    /// <summary>The security descriptor of what <paramref name="handle"/> holds, its discretionary list alone, self-relative.</summary>
    [SupportedOSPlatform("windows")]
    private static byte[] DiscretionaryAclOf(SafeFileHandle handle)
    {
        _ = GetKernelObjectSecurity(handle, DiscretionaryAclInformation, null, 0, out var needed);
        var descriptor = new byte[needed];

        return GetKernelObjectSecurity(handle, DiscretionaryAclInformation, descriptor, needed, out _)
            ? descriptor
            : throw new IOException($"The security of what was opened could not be read: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
    }

    /// <summary>Sets the discretionary list of what <paramref name="handle"/> holds to <paramref name="descriptor"/>'s, as it is given.</summary>
    [SupportedOSPlatform("windows")]
    private static void SetDiscretionaryAcl(SafeFileHandle handle, RawSecurityDescriptor descriptor)
    {
        var bytes = new byte[descriptor.BinaryLength];

        descriptor.GetBinaryForm(bytes, 0);

        if (!SetKernelObjectSecurity(handle, DiscretionaryAclInformation, bytes))
        {
            throw new IOException($"The security of what was opened could not be set: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        }
    }

    /// <summary>
    /// Makes a symbolic link at <paramref name="link"/> that says <paramref name="target"/>, each by the bytes of a path,
    /// which need not be UTF-8: Linux and macOS only, where a name is bytes. Whether it was made: a file system can refuse a
    /// name that is no UTF-8, as macOS's does.
    /// </summary>
    /// <param name="target">What the link says.</param>
    /// <param name="link">Where it goes.</param>
    [UnsupportedOSPlatform("windows")]
    public static bool ByBytes(byte[] target, byte[] link)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(link);

        return SymbolicLink([.. target, 0], [.. link, 0]) == 0;
    }

    /// <summary>Removes the link that <see cref="ByBytes"/> made at <paramref name="link"/>, by the bytes of its path.</summary>
    /// <param name="link">Where it is.</param>
    [UnsupportedOSPlatform("windows")]
    public static void RemoveByBytes(byte[] link)
    {
        ArgumentNullException.ThrowIfNull(link);

        Assert.True(Unlink([.. link, 0]) == 0, $"unlink failed: {Marshal.GetLastPInvokeError()}");
    }

    /// <summary>
    /// Makes the file at <paramref name="path"/> one whose contents another part of the system is to give, as a deduplicated
    /// volume's or a cloud's files are, and is no link: a reparse point of a tag no part of this system knows, so an open that
    /// asks for its contents is refused, and only one of the reparse point itself is not. Windows only.
    /// </summary>
    /// <param name="path">The file.</param>
    [SupportedOSPlatform("windows")]
    public static void GivenByAnother(string path)
    {
        // FSCTL_SET_REPARSE_POINT with a REPARSE_GUID_DATA_BUFFER: the tag, neither Microsoft's nor a name's surrogate; the
        // length of its data; the maker's own id; and the data.
        byte[] point = [.. BitConverter.GetBytes(0x42u), 4, 0, 0, 0, .. new Guid("6d1f3a52-0c0e-4a7e-9a55-3f0f6f0c9b11").ToByteArray(), 1, 2, 3, 4];

        using var handle = CreateFileW(Path.GetFullPath(path), 0x40000000, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);

        Assert.True(
            !handle.IsInvalid && DeviceIoControl(handle, 0x900A4, point, (uint)point.Length, null, 0, out _, IntPtr.Zero),
            $"no reparse point was made at '{path}': {Marshal.GetLastPInvokeErrorMessage()}");
    }

    /// <summary>
    /// Makes the empty directory at <paramref name="directory"/> a junction to <paramref name="target"/> in its place, by which it stays the entry it was, under the same number. Windows only.
    /// </summary>
    /// <param name="directory">The directory, with nothing in it.</param>
    /// <param name="target">The directory it is to lead to, whole.</param>
    [SupportedOSPlatform("windows")]
    public static void JunctionInPlace(string directory, string target)
    {
        // FSCTL_SET_REPARSE_POINT with a mount point's REPARSE_DATA_BUFFER: the tag, the length of what follows it, then where the name it leads to and the one it is shown by are, and both.
        var name = Encoding.Unicode.GetBytes(@"\??\" + Path.GetFullPath(target));
        byte[] point =
        [
            .. BitConverter.GetBytes(0xA0000003u), .. BitConverter.GetBytes((ushort)(name.Length + 12)), 0, 0,
            0, 0, .. BitConverter.GetBytes((ushort)name.Length), .. BitConverter.GetBytes((ushort)(name.Length + 2)), 0, 0,
            .. name, 0, 0, 0, 0,
        ];

        using var handle = CreateFileW(Path.GetFullPath(directory), 0x40000000, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);

        Assert.True(
            !handle.IsInvalid && DeviceIoControl(handle, 0x900A4, point, (uint)point.Length, null, 0, out _, IntPtr.Zero),
            $"'{directory}' was made no junction: {Marshal.GetLastPInvokeErrorMessage()}");
    }

    /// <summary>
    /// Registers <paramref name="directory"/> with Windows as a cloud's folder and makes <paramref name="file"/> in it a cloud's
    /// file, its contents on the disk, until the answer is disposed - on the thread that asked, which alone is shown until then
    /// that such a file is a reparse point: Windows tells most programs, this one among them, that it is a plain one. Null,
    /// with why, where Windows makes none here. Windows only.
    /// </summary>
    /// <param name="directory">The folder.</param>
    /// <param name="file">A file in it.</param>
    /// <param name="refused">Why there is none.</param>
    [SupportedOSPlatform("windows")]
    public static IDisposable? CloudFolder(string directory, string file, out string refused)
    {
        CloudRegistration? registration = null;

        try
        {
            registration = new CloudRegistration(directory, RtlSetThreadPlaceholderCompatibilityMode(ShowPlaceholders));

            // CF_SYNC_POLICIES: its size; the contents and the list of files always whole; the rest as Windows has them.
            var provider = new CloudProvider { Size = (uint)Marshal.SizeOf<CloudProvider>(), Name = "dssharness-test", Version = "1", Id = Guid.NewGuid() };
            var status = CfRegisterSyncRoot(directory, ref provider, [24, 3, 3, 0, 0, 0], 0);

            if (status == 0)
            {
                using var handle = CreateFileW(file, 0xC0000000, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                status = handle.IsInvalid ? Marshal.GetLastPInvokeError() : CfConvertToPlaceholder(handle, [1], 1, 1, IntPtr.Zero, IntPtr.Zero);
            }

            refused = status == 0 ? "" : $"it answered 0x{status:X8}";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            refused = ex.Message;
        }

        if (refused.Length == 0)
        {
            return registration;
        }

        registration?.Dispose();
        return null;
    }

    /// <summary>How many bytes of its volume the file at <paramref name="path"/> takes, compressed as it may be. Windows only.</summary>
    /// <param name="path">The file.</param>
    [SupportedOSPlatform("windows")]
    public static long RoomOf(string path)
    {
        var low = GetCompressedFileSizeW(path, out var high);

        return ((long)high << 32) | low;
    }

    /// <summary>A folder registered as a cloud's, until it is disposed.</summary>
    private sealed class CloudRegistration(string directory, sbyte shown) : IDisposable
    {
        public void Dispose()
        {
            _ = RtlSetThreadPlaceholderCompatibilityMode(shown);

            try
            {
                _ = CfUnregisterSyncRoot(directory);
            }
            catch (DllNotFoundException)
            {
                // Windows keeps no cloud's folders here, so none was registered.
            }
        }
    }

    /// <summary>PHCM_EXPOSE_PLACEHOLDERS: a cloud's file is shown as the reparse point it is.</summary>
    private const sbyte ShowPlaceholders = 2;

    /// <summary>CF_SYNC_REGISTRATION: who keeps a cloud's folder.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CloudProvider
    {
        public uint Size;
        public string Name;
        public string Version;
        public IntPtr RootIdentity;
        public uint RootIdentityLength;
        public IntPtr FileIdentity;
        public uint FileIdentityLength;
        public Guid Id;
    }

    /// <summary>Removes the empty directory at <paramref name="path"/>, by the bytes of a path, which need not be UTF-8: Linux and macOS only, where a name is bytes.</summary>
    /// <param name="path">Where it is.</param>
    [UnsupportedOSPlatform("windows")]
    public static void RemoveDirectoryByBytes(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);

        Assert.True(RemoveEmptyDirectory([.. path, 0]) == 0, $"rmdir failed: {Marshal.GetLastPInvokeError()}");
    }

    /// <summary>
    /// Makes a file at <paramref name="path"/>, by the bytes of a path, which need not be UTF-8, holding
    /// <paramref name="contents"/> where any is given and nothing where none is: Linux and macOS only, where a name is
    /// bytes. Whether it was made: a file system can refuse a name that is no UTF-8, as macOS's does.
    /// </summary>
    /// <param name="path">Where it goes.</param>
    /// <param name="contents">What it holds; nothing where left out.</param>
    [UnsupportedOSPlatform("windows")]
    public static bool FileByBytes(byte[] path, byte[]? contents = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        // open for writing, made anew and only where nothing stands there: O_WRONLY, O_CREAT and O_EXCL as each system numbers them.
        var made = OperatingSystem.IsMacOS() ? 0x01 | 0x200 | 0x800 : 0x01 | 0x40 | 0x80;
        var opened = Open([.. path, 0], made, 0x1A4);

        if (opened < 0)
        {
            return false;
        }

        // Apple's arm64 reads open's mode, a variadic argument, from where this call does not pass it: given again.
        using (var file = new Microsoft.Win32.SafeHandles.SafeFileHandle(opened, ownsHandle: false))
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        if (contents is { } bytes)
        {
            Assert.True(WriteBytes(opened, bytes, (nuint)bytes.Length) == bytes.Length, $"write failed: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        }

        _ = Close(opened);
        return true;
    }

    /// <summary>
    /// Makes a directory at <paramref name="path"/>, by the bytes of a path, which need not be UTF-8: Linux and macOS
    /// only, where a name is bytes. Whether it was made: a file system can refuse a name that is no UTF-8, as macOS's does.
    /// </summary>
    /// <param name="path">Where it goes.</param>
    [UnsupportedOSPlatform("windows")]
    public static bool DirectoryByBytes(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return MakeDirectory([.. path, 0], 0x1FF) == 0;
    }

    /// <summary>
    /// Whether something stands at <paramref name="path"/>, asked by the bytes of the path, which need not be UTF-8: Linux
    /// and macOS only, where a name is bytes. Nothing of it is read: opened to read without waiting, as a pipe with no
    /// writer would otherwise wait for ever, and closed at once.
    /// </summary>
    /// <param name="path">Where to look.</param>
    [UnsupportedOSPlatform("windows")]
    public static bool ThereByBytes(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // O_RDONLY, with O_NONBLOCK as each system numbers it.
        var opened = Open([.. path, 0], OperatingSystem.IsMacOS() ? 0x4 : 0x800, 0);

        if (opened < 0)
        {
            return false;
        }

        _ = Close(opened);
        return true;
    }

    /// <summary>
    /// Makes a pipe at <paramref name="path"/>, as the work can by <c>mkfifo</c>: Linux and macOS only, where an open of one
    /// with no writer waits for ever.
    /// </summary>
    /// <param name="path">Where it is made.</param>
    [UnsupportedOSPlatform("windows")]
    public static void Fifo(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (MkFifo(path, 0x180) != 0)
        {
            throw new IOException($"mkfifo failed for '{path}': {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        }
    }

    /// <summary>
    /// Makes a pipe at <paramref name="path"/> (<see cref="Fifo"/>) with a witness of whether anything opens it to read
    /// (<see cref="Witness"/>): a name git would open where it opened one the work could have written.
    /// </summary>
    /// <param name="path">Where it is made.</param>
    [UnsupportedOSPlatform("windows")]
    public static Witness Witnessed(string path)
    {
        Fifo(path);

        return new Witness(path);
    }

    /// <summary>
    /// <see cref="Witnessed(string)"/> by the bytes of a path, which need not be UTF-8: null where the file system refuses
    /// the name, as macOS's refuses one that is no UTF-8.
    /// </summary>
    /// <param name="path">Where it is made.</param>
    [UnsupportedOSPlatform("windows")]
    public static Witness? Witnessed(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return MkFifoByBytes([.. path, 0], 0x180) == 0 ? new Witness([.. path, 0]) : null;
    }

    /// <summary>
    /// A witness of a pipe (<see cref="Witnessed(string)"/>): its write end opened on a thread of the witness's own, again each time
    /// an open lets it through, so a reader that opens the pipe - git, where it opened a name the work could have written - is
    /// let through at once, reads nothing and is counted, and none is ever held; until <see cref="Release"/> opens it to read
    /// itself without waiting (O_NONBLOCK), which lets the thread's last open through and ends it. Nothing is timed, and
    /// nothing waits for ever: the thread's open waits on a reader, the release is one, and the release waits on that open
    /// alone. While a reader holds the pipe open, the thread's opens each pass at once: a reader that keeps it is counted
    /// over and over until it lets it go, never held.
    /// </summary>
    /// <remarks>
    /// Who opened it is asked before the write end is closed, so a reader that reads is still there to be named: a machine may
    /// run a program that opens each file it meets - an indexer, a scanner - and that is no git's open. One is passed over
    /// only where every process that holds the pipe is named and none is this process's, started below it or a git or a tool
    /// of this suite's by its name; where none is named - gone since, another account's, or this process itself, whose write
    /// end is always there - it is counted. One passed over is waited on until it lets the pipe go, which the write end's
    /// close has it do, so its last moment is not met again with nobody left to name. <see cref="Release"/> tells each in the
    /// test's output.
    /// </remarks>
    [UnsupportedOSPlatform("windows")]
    public sealed class Witness
    {
        private readonly byte[] _path;
        private readonly TestThread _thread;
        private int _opened;
        private int _releasing;
        private string? _failed;
        private readonly List<string> _told = [];

        /// <summary>Who opened the pipe, a line for each open let through; whole once <see cref="Release"/> has returned.</summary>
        public IReadOnlyList<string> Told => _told;

        /// <summary>Starts the witness of the pipe at <paramref name="path"/>.</summary>
        /// <param name="path">The pipe.</param>
        internal Witness(string path)
            : this([.. Encoding.UTF8.GetBytes(path), 0])
        {
        }

        /// <summary>Starts the witness of the pipe at the path <paramref name="spoken"/> spells, its bytes ended by a NUL.</summary>
        /// <param name="spoken">The pipe's path.</param>
        internal Witness(byte[] spoken)
        {
            _path = spoken;
            _thread = TestThread.Start(Hold, name: "pipe witness", background: true);
        }

        /// <summary>
        /// Opens the pipe to read without waiting, which lets the thread's open through, and waits on the thread's end alone;
        /// the read end closed after.
        /// </summary>
        /// <returns>How many times a reader opened the pipe before the release, those named as no process of the suite's left out.</returns>
        /// <exception cref="IOException">The pipe could not be opened, by the release or by the thread.</exception>
        public int Release()
        {
            Volatile.Write(ref _releasing, 1);

            // O_RDONLY, with O_NONBLOCK as each system numbers it.
            var reader = Open(_path, (OperatingSystem.IsMacOS() ? 0x4 : 0x800) | CloseOnExec, 0);

            if (reader < 0)
            {
                throw new IOException($"the witness could not open its pipe to read: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
            }

            try
            {
                _thread.Join();
            }
            finally
            {
                _ = Close(reader);
            }

            foreach (var opener in _told.GroupBy(line => line, StringComparer.Ordinal))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"the pipe '{Spelt}' was opened by {opener.Key}, {opener.Count().ToString(CultureInfo.InvariantCulture)} time(s)");
            }

            return Volatile.Read(ref _failed) is { } failed ? throw new IOException(failed) : Volatile.Read(ref _opened);
        }

        /// <summary>Opens the write end, which waits until a reader opens the pipe, and closes it at once, until the release.</summary>
        private void Hold()
        {
            while (Volatile.Read(ref _releasing) == 0)
            {
                // O_WRONLY.
                var writer = Open(_path, 0x1 | CloseOnExec, 0);

                if (writer < 0)
                {
                    // EINTR: the open is asked again.
                    if (Marshal.GetLastPInvokeError() == 4)
                    {
                        continue;
                    }

                    Volatile.Write(ref _failed, $"the witness could not open its pipe to write: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
                    return;
                }

                int[] passedOver = [];

                if (Volatile.Read(ref _releasing) == 0 && Counted(out passedOver))
                {
                    Interlocked.Increment(ref _opened);
                }

                _ = Close(writer);

                while (passedOver.Length > 0 && Volatile.Read(ref _releasing) == 0 && Holding().Intersect(passedOver).Any())
                {
                    Thread.Yield();
                }
            }
        }

        /// <summary>O_CLOEXEC, as each system numbers it: no git started meanwhile is handed an end of the pipe.</summary>
        private static int CloseOnExec => OperatingSystem.IsMacOS() ? 0x1000000 : 0x80000;

        /// <summary>The pipe's path, its bytes read as UTF-8.</summary>
        private string Spelt => Encoding.UTF8.GetString(_path.AsSpan(..^1));

        /// <summary>The processes that hold the pipe open, this one left out, whose write end is there.</summary>
        private int[] Holding() => [.. (OperatingSystem.IsMacOS() ? HoldingOnMac() : HoldingOnLinux()).Where(id => id != Environment.ProcessId).Distinct()];

        /// <summary>Whether the open just let through is counted, who made it told (<see cref="Told"/>); where it is not, by whom.</summary>
        private bool Counted(out int[] passedOver)
        {
            passedOver = [];

            try
            {
                var others = Holding();

                if (others.Length == 0)
                {
                    _told.Add("this process, or one no longer there or not this account's");
                    return true;
                }

                var platform = new HostPlatform();
                var table = ProcessTableFactory.Create(platform, new ProcessRunner(platform, FilePermissionsFactory.Create())).ReadAsync().GetAwaiter().GetResult().Processes
                    .GroupBy(process => process.Id).ToDictionary(group => group.Key, group => group.First());
                var ours = others.Where(id => IsOurs(id, table)).ToHashSet();

                _told.AddRange(others.Select(id => $"process {id.ToString(CultureInfo.InvariantCulture)} ({table.GetValueOrDefault(id)?.Name ?? "gone"}, {(ours.Contains(id) ? "of this suite" : "none of this suite's")})"));
                passedOver = ours.Count > 0 ? [] : others;
                return ours.Count > 0;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Who it was is not known, and an open is never passed over for that.
                _told.Add($"a process that could not be asked for: {ex.Message}");
                return true;
            }
        }

        /// <summary>Whether <paramref name="id"/> is a process this one started, at any depth, or a git or a tool of the suite's by its name; one gone from the table is taken for one.</summary>
        private static bool IsOurs(int id, Dictionary<int, SampledProcess> table)
        {
            if (!table.TryGetValue(id, out var process)
                || new[] { "git", "dotnet", "dssharness", "dss-harness" }.Any(name => Path.GetFileName(process.Name).StartsWith(name, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            var met = new HashSet<int>();

            for (int? at = id; at is { } step && met.Add(step); at = table.GetValueOrDefault(step)?.ParentId)
            {
                if (step == Environment.ProcessId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The processes libproc finds holding the pipe open, this account's alone.</summary>
        private int[] HoldingOnMac()
        {
            // PROC_ALL_PIDS; asked with no buffer first, for how many bytes the answer may take.
            var room = ProcListPidsPath(1, 0, _path, 0, null, 0);
            var ids = new int[Math.Max(0, room) / sizeof(int)];
            var written = ids.Length == 0 ? room : ProcListPidsPath(1, 0, _path, 0, ids, ids.Length * sizeof(int));

            return written < 0
                ? throw new IOException($"libproc would not say who holds the pipe: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}")
                : ids[..Math.Min(ids.Length, written / sizeof(int))];
        }

        /// <summary>The processes whose open files, as <c>/proc</c> lists them, hold the pipe, this account's alone.</summary>
        private IEnumerable<int> HoldingOnLinux()
        {
            foreach (var process in Directory.EnumerateDirectories("/proc"))
            {
                if (int.TryParse(Path.GetFileName(process), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Holds(process))
                {
                    yield return id;
                }
            }

            bool Holds(string process)
            {
                try
                {
                    return Directory.EnumerateFileSystemEntries(Path.Combine(process, "fd")).Any(open => new FileInfo(open).LinkTarget == Spelt);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Gone since, or another account's.
                    return false;
                }
            }
        }
    }

    /// <summary>What ends a scope: <paramref name="end"/>, run once it is disposed.</summary>
    /// <param name="end">What it runs.</param>
    private sealed class Ending(Action end) : IDisposable
    {
        public void Dispose() => end();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, StringBuilder volume, uint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileW(string existing, string newName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint length, byte[]? output, uint room, out uint given, IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCompressedFileSizeW(string path, out uint high);

    [DllImport("cldapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CfRegisterSyncRoot(string path, ref CloudProvider provider, uint[] policies, uint flags);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);

    [DllImport("cldapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CfUnregisterSyncRoot(string path);

    [DllImport("cldapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CfConvertToPlaceholder(SafeFileHandle file, byte[] identity, uint length, uint flags, IntPtr number, IntPtr overlapped);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKernelObjectSecurity(SafeFileHandle handle, uint requested, byte[]? descriptor, uint length, out uint needed);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKernelObjectSecurity(SafeFileHandle handle, uint information, byte[] descriptor);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newName, string existing, IntPtr security);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int HardLink(byte[] existing, byte[] link);

    [DllImport("libc", EntryPoint = "symlink", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SymbolicLink(byte[] target, byte[] link);

    [DllImport("libc", EntryPoint = "unlink", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Unlink(byte[] path);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open(byte[] path, int flags, uint mode);

    /// <summary>The processes that hold a path open, by libproc: how many bytes of ids it wrote, or, with no buffer, how many it may write.</summary>
    [DllImport("libc", EntryPoint = "proc_listpidspath", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ProcListPidsPath(uint type, uint typeInfo, byte[] path, uint pathFlags, int[]? ids, int size);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Close(int descriptor);

    [DllImport("libc", EntryPoint = "write", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint WriteBytes(int descriptor, byte[] buffer, nuint count);

    [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MakeDirectory(byte[] path, uint mode);

    [DllImport("libc", EntryPoint = "rmdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RemoveEmptyDirectory(byte[] path);

    [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MkFifo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);

    [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MkFifoByBytes(byte[] path, uint mode);

    /// <summary>
    /// Makes the links <paramref name="make"/> makes, or skips the test where this machine does not let this user make a
    /// symbolic link - Windows without developer mode.
    /// </summary>
    /// <param name="make">Makes them.</param>
    public static void OrSkip(Action make)
    {
        ArgumentNullException.ThrowIfNull(make);

        try
        {
            make();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"This machine does not allow creating symbolic links: {ex.Message}");
        }
    }

    /// <summary>Makes the links <paramref name="make"/> makes, where this machine lets this user; whether it did.</summary>
    /// <param name="make">Makes them.</param>
    public static bool Try(Action make)
    {
        ArgumentNullException.ThrowIfNull(make);

        try
        {
            make();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// A link that is further down than the system looks up at once, reached by a path through another link, which it does
/// follow. macOS counts what a link on the way says with the rest of the path against its bound, as BSD's lookup does
/// (ENAMETOOLONG where the two reach PATH_MAX), and Linux counts no such sum: the link on the way says the short way down
/// from where it is, which both follow, and <see cref="ThroughWhole"/> goes through one that says the whole way. What is
/// that far down is made where its whole path is short and moved below, and moved back up to be removed, as no whole path
/// of it can be asked.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal sealed class DeepLink : IDisposable
{
    private readonly string _lower;
    private readonly string _moved;
    private readonly string _name;

    /// <summary>
    /// Makes a link to <paramref name="target"/> there, and in <paramref name="temp"/> one called <c>near</c>, and one called
    /// <c>half</c> to the directory above the deep half.
    /// </summary>
    /// <param name="temp">Where the directories on the way are made.</param>
    /// <param name="target">What both links lead to.</param>
    public DeepLink(TempDirectory temp, string target)
    {
        // Each half is short enough with what it is in, and both are not.
        _name = new string('n', 99);
        var half = Path.Combine([.. Enumerable.Repeat(_name, UnixFiles.LongestPath * 3 / 5 / 100)]);
        var upper = temp.Combine(half);

        // The lower half is made where its whole path is short, then moved below the upper one, where no whole path reaches.
        _lower = temp.Combine("lower");
        _moved = Path.Combine(upper, _name);
        Directory.CreateDirectory(Path.Combine(_lower, half));
        Directory.CreateDirectory(upper);
        Directory.Move(Path.Combine(_lower, _name), _moved);
        Directory.CreateSymbolicLink(Path.Combine(upper, "on"), half);
        Directory.CreateSymbolicLink(temp.Combine("half"), upper);
        Link = Path.Combine(upper, "on", "link");
        ThroughWhole = temp.Combine("half", half, "link");
        Whole = temp.Combine(half, half, "link");
        File.CreateSymbolicLink(Link, target);
        File.CreateSymbolicLink(temp.Combine("near"), target);
    }

    /// <summary>The link, through a link that says the short way down from where it is, which both systems follow.</summary>
    public string Link { get; }

    /// <summary>
    /// The link, through <c>half</c>, which says the whole way to the directory above the deep half: Linux follows it, and
    /// macOS, counting what it says with the rest of the path, does not.
    /// </summary>
    public string ThroughWhole { get; }

    /// <summary>The same with no link on the way, which is too long to look up.</summary>
    public string Whole { get; }

    /// <summary>Moves what is too far down back up, where its whole path is short, and removes it there.</summary>
    public void Dispose()
    {
        Directory.Move(_moved, Path.Combine(_lower, _name));
        Directory.Delete(_lower, recursive: true);
    }
}
