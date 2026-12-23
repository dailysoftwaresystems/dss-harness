using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>What a directory entry is, as far as removing it as a link goes.</summary>
internal enum JunctionKind
{
    /// <summary>Not a junction: a directory, a file, a symbolic link, or a link of another kind.</summary>
    None,

    /// <summary>A directory junction, which is removed as the link it is.</summary>
    Junction,

    /// <summary>A volume mounted on the directory: the same kind of link as a junction, naming a volume.</summary>
    MountedVolume,
}

/// <summary>
/// Directory junctions, told from every other kind of entry by the tag Windows keeps on the entry itself, and removed
/// as links: removing one never touches what it leads to.
/// </summary>
/// <remarks>
/// Measured with git 2.55.0.windows.5: removing a worktree leaves every junction in it, and every directory above
/// one, while reporting the worktree removed, its .git file and git's record of it already deleted. A symbolic link
/// to a directory, and one to a file, it removes. And the runtime's recursive delete removes a junction but reports
/// it as refused - it unmounts every entry with this tag before removing it, and a junction is no mounted volume
/// - leaving the directories above it. So a junction is removed here first, by the call that removes an empty
/// directory, which removes a junction as the link it is.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class WindowsJunctions
{
    /// <summary>FILE_READ_ATTRIBUTES, all the access asking for an entry's tag needs.</summary>
    private const uint ReadAttributes = 0x00000080;

    /// <summary>FILE_ATTRIBUTE_REPARSE_POINT.</summary>
    private const uint ReparsePointAttribute = 0x00000400;

    /// <summary>What the entry at <paramref name="path"/> is, asked of the entry itself and never of what it leads to.</summary>
    /// <param name="path">A fully qualified path.</param>
    /// <exception cref="IOException">
    /// The entry could not be opened, as the one reading of a failed Windows file call raises it
    /// (<see cref="Win32Files.Failed"/>) - a <see cref="FileNotFoundException"/> where nothing is there - or, opened, its tag
    /// could not be read (<see cref="Win32Files.FailedHeld"/>), or what a junction keeps.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open the entry.</exception>
    public static JunctionKind KindOf(string path)
    {
        using var handle = Win32Files.Open(path, ReadAttributes, Win32Files.BackupSemantics);

        if (handle.IsInvalid)
        {
            throw Win32Files.Failed(Marshal.GetLastPInvokeError(), path, CancellationToken.None);
        }

        var (attributes, tag) = WindowsHeld.Tag(handle, path);

        return (attributes & ReparsePointAttribute) == 0 || tag != WindowsLinks.MountPointTag ? JunctionKind.None
            : IsMountedVolume(handle, path) ? JunctionKind.MountedVolume
            : JunctionKind.Junction;
    }

    /// <summary>
    /// Whether <paramref name="handle"/>, of an entry that has a junction's tag, holds a volume mounted on a directory,
    /// which removing would unmount: what it says it leads to is that volume, by its number.
    /// </summary>
    /// <param name="handle">A handle of the entry itself.</param>
    /// <param name="path">The entry, as a refusal says it.</param>
    /// <exception cref="IOException">What it says could not be read.</exception>
    internal static bool IsMountedVolume(SafeFileHandle handle, string path)
        => WindowsLinks.TargetOf(handle, path) is { Kind: LinkTargetKind.MountedVolume };

    /// <summary>Removes the junction at <paramref name="path"/>: the link, never what it leads to.</summary>
    /// <param name="path">A fully qualified path to a junction.</param>
    /// <exception cref="IOException">
    /// Windows refused, saying why, as the one reading of a failed Windows file call raises it (<see cref="Win32Files.Failed"/>):
    /// a hold another program keeps on it told as one (<see cref="FileHolds.HeldElsewhere"/>), a
    /// <see cref="FileNotFoundException"/> where nothing is there.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove it.</exception>
    public static void Remove(string path)
    {
        if (!RemoveDirectoryW(Win32Files.Extended(path)))
        {
            throw Win32Files.Failed(Marshal.GetLastPInvokeError(), path, CancellationToken.None);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveDirectoryW(string path);
}
