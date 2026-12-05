using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// What a symbolic link or a junction says it leads to on Windows, as Windows itself reads that: by what is kept on the
/// link (its reparse point's own data), which says whether it is a path from where the link is. A junction's never is.
/// </summary>
/// <remarks>
/// The runtime says it as a path alone, without the four characters a whole one starts with in Windows' own form. So one
/// that names no drive and no share there - a device, or a volume by its number - reads as a path from where the link is,
/// and one shorter than those four characters cannot be read at all. And of a link that it could not read, it says that
/// there is none: whoever then asks something by its path has the system follow it.
/// </remarks>
internal static class WindowsLinks
{
    /// <summary>IO_REPARSE_TAG_MOUNT_POINT, the tag of a junction and of a volume mounted on a directory.</summary>
    internal const uint MountPointTag = 0xA0000003;

    /// <summary>IO_REPARSE_TAG_SYMLINK, the tag of a symbolic link.</summary>
    private const uint SymbolicLinkTag = 0xA000000C;

    /// <summary>Where a symbolic link's names begin in its data: after its tag, its sizes and its flags.</summary>
    private const int SymbolicLinkNames = 20;

    /// <summary>Where a junction's names begin in its data, which has no flags.</summary>
    private const int JunctionNames = 16;

    /// <summary>SYMLINK_FLAG_RELATIVE: what a symbolic link says is a path from where it is.</summary>
    private const uint RelativeFlag = 1;

    /// <summary>What a whole path starts with in Windows' own form.</summary>
    private const string WholePrefix = @"\??\";

    /// <summary>What a share's path starts with there, after <see cref="WholePrefix"/>.</summary>
    private const string SharePrefix = @"UNC\";

    /// <summary>What a volume's path by its number starts with there, after <see cref="WholePrefix"/>.</summary>
    private const string VolumePrefix = "Volume{";

    /// <summary>ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND and ERROR_NOT_A_REPARSE_POINT: nothing is there, or what is there is no link.</summary>
    private static readonly int[] None = [2, 3, 4390];

    /// <summary>What the link at <paramref name="path"/> says it leads to; null where no link is there.</summary>
    /// <param name="path">A fully qualified path.</param>
    /// <exception cref="IOException">The link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look there, so whether one is cannot be told.</exception>
    [SupportedOSPlatform("windows")]
    public static LinkTarget? TargetOf(string path)
    {
        using var handle = Win32Files.Open(path, access: 0, Win32Files.BackupSemantics);

        return handle.IsInvalid ? Unread(path, Marshal.GetLastPInvokeError()) : TargetOf(handle, path);
    }

    /// <summary>What the link that <paramref name="handle"/> holds says it leads to; null where that is no link.</summary>
    /// <param name="handle">A handle of the entry itself, opened as no link is followed.</param>
    /// <param name="path">The entry, as a refusal says it, and where what Windows lists of it is read.</param>
    /// <exception cref="IOException">The link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it, so whether it is one cannot be told.</exception>
    [SupportedOSPlatform("windows")]
    public static LinkTarget? TargetOf(SafeFileHandle handle, string path)
    {
        var data = ArrayPool<byte>.Shared.Rent(Win32Files.ReparsePointSize);

        try
        {
            var error = Win32Files.ReadReparsePoint(handle, data, out var length);

            return error == 0 ? Parse(data.AsSpan(0, length), path) : Unread(path, error);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(data);
        }
    }

    /// <summary>Whether a link is at <paramref name="path"/>: one that cannot be read is one.</summary>
    /// <param name="path">A fully qualified path.</param>
    [SupportedOSPlatform("windows")]
    public static bool IsLink(string path)
    {
        try
        {
            return TargetOf(path) is not null;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>
    /// What <paramref name="data"/>, a reparse point's, says it leads to; null where that is of no symbolic link and no
    /// junction.
    /// </summary>
    /// <remarks>
    /// A drive, a share and a volume by its number are the whole paths this tool can follow, each read by Windows' own
    /// form of it - <c>\??\C:\</c>, <c>\??\UNC\machine\share</c>, <c>\??\Volume{...}</c>. Anything else a whole one says -
    /// a device, <c>\??\GLOBALROOT</c> or any other form, whichever way it is spelt - is no place. What a symbolic link says
    /// from where it is is names alone or no place: one Windows reads as a whole path wherever it is said
    /// (<see cref="PlatformPaths.IsWindowsAbsolute"/>, the one reading of that from a path's text, on every system, as what
    /// a link keeps is Windows' wherever it is read) - a drive, a share, a device, any form of the object manager's names -
    /// is never opened from where the link is, and nor is a drive's place by its own directory or a stream of a file, by
    /// their colon. So is a name the system takes for another where a path is asked for
    /// (<see cref="SpeltPath.TakesForAnother(string, string)"/>, the one rule of such a name) - a dot or a space at its end,
    /// a device's name where it does so - as the walks here ask for what a link says by a path, and the system follows the
    /// link by what it says. It is told where the walks make that whole: what a link says from
    /// where it is from the directory of <paramref name="path"/>, which each walk gives as it spells the link, the directory
    /// it makes what the link says whole from - below a volume reached by its number, the name the system gives that volume,
    /// never the number the walk by handles holds it by, by which Windows takes nothing off a name - and a drive's or a
    /// share's path from its root; never from where this process is.
    /// </remarks>
    /// <param name="data">What is kept on the entry.</param>
    /// <param name="path">
    /// The entry, whole, as a refusal says it and as the caller spells it: what it says from where it is is told from its
    /// directory.
    /// </param>
    /// <exception cref="IOException">It is cut short, or says what can be no path.</exception>
    /// <exception cref="ArgumentException">On Windows, the entry's directory is no whole path.</exception>
    internal static LinkTarget? Parse(ReadOnlySpan<byte> data, string path) => Parse(data, path, SpeltPath.TakesForAnother);

    /// <summary>
    /// <see cref="Parse(ReadOnlySpan{byte}, string)"/>, the names a link says judged by <paramref name="takenForAnother"/>.
    /// </summary>
    /// <param name="data">What is kept on the entry.</param>
    /// <param name="path">The entry, whole, as a refusal says it.</param>
    /// <param name="takenForAnother">The rule of a name taken for another, asked of names from a whole directory.</param>
    /// <exception cref="IOException">It is cut short, or says what can be no path.</exception>
    internal static LinkTarget? Parse(ReadOnlySpan<byte> data, string path, Func<string, string, bool> takenForAnother)
    {
        if (data.Length < sizeof(uint))
        {
            throw new IOException($"What the link at '{path}' keeps is cut short.");
        }

        var tag = BinaryPrimitives.ReadUInt32LittleEndian(data);

        if (tag is not (SymbolicLinkTag or MountPointTag))
        {
            return null;
        }

        var names = tag == SymbolicLinkTag ? SymbolicLinkNames : JunctionNames;

        if (data.Length < names)
        {
            throw new IOException($"What the link at '{path}' keeps is cut short.");
        }

        // Where the name Windows follows begins, and how long it is, in bytes; the one it shows people comes after.
        var start = names + BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        var length = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);

        if (length % sizeof(char) != 0 || start + length > data.Length)
        {
            throw new IOException($"What the link at '{path}' keeps is cut short.");
        }

        var said = new string(MemoryMarshal.Cast<byte, char>(data.Slice(start, length)));

        if (said.Contains('\0', StringComparison.Ordinal))
        {
            throw new IOException($"The link at '{path}' leads to what can be no path.");
        }

        // A junction says a whole path too, as a symbolic link with a whole target does: the tag alone tells them apart, and is read here alone.
        return tag == SymbolicLinkTag && (BinaryPrimitives.ReadUInt32LittleEndian(data[16..]) & RelativeFlag) != 0
            ? new LinkTarget(said, said.Length > 0 && !PlatformPaths.IsWindowsAbsolute(said) && Path.GetDirectoryName(path) is { } directory && AreNames(said, directory, takenForAnother)
                ? LinkTargetKind.Relative
                : LinkTargetKind.NoPlace)
            : Whole(said, takenForAnother) with { Junction = tag == MountPointTag };
    }

    /// <summary>
    /// What is at <paramref name="path"/>, whose data could not be read: null where that is no link, or nothing is there.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static LinkTarget? Unread(string path, int error)
    {
        if (None.Contains(error))
        {
            return null;
        }

        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
            {
                return null;
            }
        }
        catch (IOException)
        {
            // Nothing that can be reached is there.
            return null;
        }

        throw new IOException($"The link at '{path}' could not be read: {new Win32Exception(error).Message}");
    }

    /// <summary>What a whole path, in Windows' own form, leads to: each name it says judged by <paramref name="takenForAnother"/>.</summary>
    private static LinkTarget Whole(string said, Func<string, string, bool> takenForAnother)
    {
        var from = said.StartsWith(WholePrefix, StringComparison.Ordinal) ? said[WholePrefix.Length..] : string.Empty;

        return from.StartsWith(VolumePrefix, StringComparison.OrdinalIgnoreCase) ? new LinkTarget(said, LinkTargetKind.MountedVolume)
            : from.Length > 2 && char.IsAsciiLetter(from[0]) && from[1..3] == @":\" && AreNames(from[3..], from[..3], takenForAnother) ? new LinkTarget(from, LinkTargetKind.Whole)
            : from.StartsWith(SharePrefix, StringComparison.OrdinalIgnoreCase) && IsShare(from[SharePrefix.Length..], takenForAnother) ? new LinkTarget(@"\\" + from[SharePrefix.Length..], LinkTargetKind.Whole)
            : new LinkTarget(said, LinkTargetKind.NoPlace);
    }

    /// <summary>
    /// Whether <paramref name="path"/> starts with a machine and a share of it, each a name, and says names below it: a
    /// machine called <c>?</c> or <c>.</c> would read as a device.
    /// </summary>
    private static bool IsShare(string path, Func<string, string, bool> takenForAnother)
        => path.Split('\\') is [{ Length: > 0 } machine, { Length: > 0 } share, .. var below]
            && machine is not ("?" or ".")
            && !(machine + share).Contains(':', StringComparison.Ordinal)
            && AreNames(string.Join('\\', below), $@"\\{machine}\{share}", takenForAnother);

    /// <summary>
    /// Whether Windows, asked for <paramref name="names"/> from <paramref name="directory"/>, is given each name as it is:
    /// none is a drive's or a stream of a file, and the system takes none for another (<paramref name="takenForAnother"/>).
    /// </summary>
    /// <param name="names">What a link says below a directory.</param>
    /// <param name="directory">The directory it says them from, whole, as the walks make them whole from it.</param>
    /// <param name="takenForAnother">The rule of a name taken for another.</param>
    private static bool AreNames(string names, string directory, Func<string, string, bool> takenForAnother)
        => !names.Contains(':', StringComparison.Ordinal) && !takenForAnother(names, directory);
}
