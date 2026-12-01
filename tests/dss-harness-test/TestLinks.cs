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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, StringBuilder volume, uint length);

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
