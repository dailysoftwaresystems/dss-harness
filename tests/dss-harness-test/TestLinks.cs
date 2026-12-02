using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>The links tests make, each made one way.</summary>
internal static class TestLinks
{
    /// <summary>Makes <paramref name="link"/> a directory junction leading to <paramref name="target"/>: Windows only, where it needs no privilege.</summary>
    /// <param name="link">Where the junction goes.</param>
    /// <param name="target">The directory it leads to.</param>
    public static void Junction(string link, string target)
    {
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
/// follow. What is that far down is removed as it was made, as no whole path of it can be.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal sealed class DeepLink : IDisposable
{
    private readonly string _made;

    /// <summary>Makes a link to <paramref name="target"/> there, and in <paramref name="temp"/> one called <c>near</c>.</summary>
    /// <param name="temp">Where the directories on the way are made.</param>
    /// <param name="target">What both links lead to.</param>
    public DeepLink(TempDirectory temp, string target)
    {
        // Each half is short enough with what it is in, and both are not.
        var half = Path.Combine([.. Enumerable.Repeat(new string('n', 99), UnixFiles.LongestPath * 3 / 5 / 100)]);

        Directory.CreateDirectory(temp.Combine(half));
        Directory.CreateSymbolicLink(temp.Combine("half"), temp.Combine(half));
        _made = temp.Combine("half", new string('n', 99));
        Directory.CreateDirectory(temp.Combine("half", half));
        Link = temp.Combine("half", half, "link");
        Whole = temp.Combine(half, half, "link");
        File.CreateSymbolicLink(Link, target);
        File.CreateSymbolicLink(temp.Combine("near"), target);
    }

    /// <summary>The link, by the path the system follows.</summary>
    public string Link { get; }

    /// <summary>The same with no link on the way, which is too long to look up.</summary>
    public string Whole { get; }

    public void Dispose() => Directory.Delete(_made, recursive: true);
}
