using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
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

    /// <summary>
    /// IO_REPARSE_TAG_APPEXECLINK, the tag of an app execution alias: the entry in <c>WindowsApps</c> a program of the Store, or of
    /// Python's install manager, is started by. It is no link - no open follows it, and the system refuses one that would - and
    /// starting it starts the program its data names.
    /// </summary>
    private const uint AppAliasTag = 0x8000001B;

    /// <summary>The one version of an alias' data: its package, the application, the program's file, and more, each ended by a zero.</summary>
    private const uint AppAliasVersion = 3;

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
    /// <exception cref="UnauthorizedAccessException">
    /// This process may not look there, so whether one is cannot be told, or may not read the link that is there.
    /// </exception>
    [SupportedOSPlatform("windows")]
    public static LinkTarget? TargetOf(string path)
    {
        using var handle = Win32Files.Open(path, access: 0, Win32Files.BackupSemantics);

        return handle.IsInvalid ? Unread(path, Marshal.GetLastPInvokeError(), File.GetAttributes) : TargetOf(handle, path);
    }

    /// <summary>What the link that <paramref name="handle"/> holds says it leads to; null where that is no link.</summary>
    /// <param name="handle">A handle of the entry itself, opened as no link is followed.</param>
    /// <param name="path">The entry, as a refusal says it, and where what Windows lists of it is read.</param>
    /// <exception cref="IOException">The link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read the link, or may not look whether it is one.</exception>
    [SupportedOSPlatform("windows")]
    public static LinkTarget? TargetOf(SafeFileHandle handle, string path)
    {
        var data = ArrayPool<byte>.Shared.Rent(Win32Files.ReparsePointSize);

        try
        {
            var error = Win32Files.ReadReparsePoint(handle, data, out var length);

            return error == 0 ? Parse(data.AsSpan(0, length), WalkedPath.Whole(path)) : Unread(path, error, File.GetAttributes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(data);
        }
    }

    /// <summary>The program's file the app execution alias at <paramref name="path"/> starts, whole; null where none is there.</summary>
    /// <param name="path">A fully qualified path.</param>
    /// <exception cref="IOException">One is there and what it starts could not be read; or what is there could not be looked at, in the system's own words, for nothing says it is one.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look there.</exception>
    [SupportedOSPlatform("windows")]
    public static string? AliasTargetOf(string path)
    {
        using var handle = Win32Files.Open(path, access: 0, Win32Files.BackupSemantics);
        var data = ArrayPool<byte>.Shared.Rent(Win32Files.ReparsePointSize);

        try
        {
            var length = 0;
            var error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : Win32Files.ReadReparsePoint(handle, data, out length);

            return error == 0 ? ParseAlias(data.AsSpan(0, length), path) : AliasUnread(path, error, File.GetAttributes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(data);
        }
    }

    /// <summary>Null where nothing is at <paramref name="path"/>, or no reparse point is; else what the system said of the failed look (<see cref="Unread"/>), never that an alias is there.</summary>
    /// <param name="path">The entry whose data could not be read.</param>
    /// <param name="error">The system's error, as Windows gave it.</param>
    /// <param name="attributesOf">What the system says of the entry at a path, looked up again.</param>
    [SupportedOSPlatform("windows")]
    internal static string? AliasUnread(string path, int error, Func<string, FileAttributes> attributesOf) => Unread(path, error, attributesOf)?.Path;

    /// <summary>What <paramref name="data"/>, a reparse point's, says its app execution alias starts; null where it is of none.</summary>
    /// <param name="data">What is kept on the entry.</param>
    /// <param name="path">The entry, as a refusal says it.</param>
    /// <exception cref="IOException">It is one, and names no program's file this tool can read.</exception>
    internal static string? ParseAlias(ReadOnlySpan<byte> data, string path)
    {
        if (data.Length < sizeof(uint) || BinaryPrimitives.ReadUInt32LittleEndian(data) != AppAliasTag)
        {
            return null;
        }

        // After its tag and its size.
        var kept = data[Math.Min(8, data.Length)..];

        if (kept.Length < sizeof(uint) || BinaryPrimitives.ReadUInt32LittleEndian(kept) is var version && version != AppAliasVersion)
        {
            throw new UnreadAliasException(path, "Its data is of a form this tool does not know.");
        }

        // Each name ends with a zero, so the last part is what follows the last of them.
        return new string(MemoryMarshal.Cast<byte, char>(kept[sizeof(uint)..])).Split('\0') is [_, _, { } starts, _, ..] && PlatformPaths.IsWindowsAbsolute(starts) && !PlatformPaths.HasWindowsDevicePrefix(starts)
            ? starts : throw new UnreadAliasException(path, "Its data names no program's file.");
    }

    /// <summary>An app execution alias whose program cannot be told, with what a person can do of it.</summary>
    private sealed class UnreadAliasException(string path, string why)
        : IOException($"'{path}' is an app execution alias of Windows, and which program it starts could not be read. {why} Name the program by its whole path, or turn the alias off in Windows' settings, under App execution aliases");

    /// <summary>
    /// Whether a link is at <paramref name="path"/>: one that cannot be read is one, whatever keeps it from being read - a
    /// failure, the system's abort of the call, a denial of its data - and none is told where this process may not look at
    /// the entry either.
    /// </summary>
    /// <param name="path">A fully qualified path.</param>
    [SupportedOSPlatform("windows")]
    public static bool IsLink(string path) => IsLink(path, TargetOf, File.GetAttributes);

    /// <summary>
    /// <see cref="IsLink(string)"/>, the link read by <paramref name="targetOf"/> and the entry looked at by
    /// <paramref name="attributesOf"/>: a link this process may not read is one all the same, as the look at it says
    /// (<see cref="Stands"/>) - a walk that took it for none would follow it - and only where this process may not look
    /// either is none told.
    /// </summary>
    /// <param name="path">A fully qualified path.</param>
    /// <param name="targetOf">What the link at a path says it leads to (<see cref="TargetOf(string)"/>).</param>
    /// <param name="attributesOf">What the system says of the entry at a path.</param>
    internal static bool IsLink(string path, Func<string, LinkTarget?> targetOf, Func<string, FileAttributes> attributesOf)
    {
        ArgumentNullException.ThrowIfNull(targetOf);
        ArgumentNullException.ThrowIfNull(attributesOf);

        try
        {
            return targetOf(path) is not null;
        }
        catch (UnauthorizedAccessException)
        {
            // Denied, its data or the look itself: the look again says which.
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }

        try
        {
            return Stands(path, attributesOf);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }
    }

    /// <summary>
    /// Whether the look at <paramref name="path"/> says a link of any kind is there: none where nothing is there; any other
    /// failure of the look is no answer, and passes.
    /// </summary>
    /// <param name="path">The entry looked at.</param>
    /// <param name="attributesOf">What the system says of the entry at a path.</param>
    private static bool Stands(string path, Func<string, FileAttributes> attributesOf)
    {
        try
        {
            return (attributesOf(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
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
    /// where it is from the root of <paramref name="path"/> as each walk spells the link - below a volume reached by its
    /// number, the root of the name the system gives that volume, never the number the walk by handles holds it by, by which
    /// Windows takes nothing off a name - as the walks take its <c>..</c> off the link's directory by its names, never past
    /// that root (<see cref="PlatformPaths.WindowsLinkSays"/>), so the names it says and the kind of root they are below
    /// alone decide, and nothing of the directory's own names is read; and a drive's or a share's path from its root; never
    /// from where this process is.
    /// </remarks>
    /// <param name="data">What is kept on the entry.</param>
    /// <param name="path">
    /// The entry, whole, as a walk made it (<see cref="WalkedPath"/>) and as a refusal says it - its text made only where a
    /// fault names it: what it says from where it is is told from its root, read off the start the walk made it from.
    /// </param>
    /// <exception cref="IOException">It is cut short, or says what can be no path.</exception>
    /// <exception cref="ArgumentException">On Windows, the entry's root is no whole path.</exception>
    internal static LinkTarget? Parse(ReadOnlySpan<byte> data, WalkedPath path) => Parse(data, path, SpeltPath.TakesForAnother);

    /// <summary>
    /// <see cref="Parse(ReadOnlySpan{byte}, WalkedPath)"/>, the names a link says judged by <paramref name="takenForAnother"/>.
    /// </summary>
    /// <param name="data">What is kept on the entry.</param>
    /// <param name="path">The entry, whole, as a refusal says it.</param>
    /// <param name="takenForAnother">The rule of a name taken for another, asked of names from a whole directory.</param>
    /// <exception cref="IOException">It is cut short, or says what can be no path.</exception>
    internal static LinkTarget? Parse(ReadOnlySpan<byte> data, WalkedPath path, Func<string, string, bool> takenForAnother)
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
            ? new LinkTarget(said, said.Length > 0 && !PlatformPaths.IsWindowsAbsolute(said) && PlatformPaths.Root(path.Top.Text) is { } root && AreNames(said, root, takenForAnother)
                ? LinkTargetKind.Relative
                : LinkTargetKind.NoPlace)
            : Whole(said, takenForAnother) with { Junction = tag == MountPointTag };
    }

    /// <summary>
    /// What is at <paramref name="path"/>, whose data could not be read: null where that is no link, or nothing is there;
    /// else what the one reading of a failed Windows file call raises of <paramref name="error"/>
    /// (<see cref="Win32Files.Failed"/>) - a <see cref="PathTooLongException"/> where the system would not look it up at
    /// once, as <see cref="LinkPaths.TargetOf"/> promises, never taken for no link.
    /// </summary>
    /// <param name="path">The entry whose data could not be read.</param>
    /// <param name="error">The system's error, as Windows gave it.</param>
    /// <param name="attributesOf">What the system says of the entry at a path, looked up again: the runtime's own look.</param>
    [SupportedOSPlatform("windows")]
    internal static LinkTarget? Unread(string path, int error, Func<string, FileAttributes> attributesOf)
    {
        ArgumentNullException.ThrowIfNull(attributesOf);

        return None.Contains(error) || !Stands(path, attributesOf) ? null : throw Win32Files.Failed(error, path, CancellationToken.None);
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
    /// <param name="directory">The directory it says them from, whole - for what a link says from where it is, the root of its own.</param>
    /// <param name="takenForAnother">The rule of a name taken for another.</param>
    private static bool AreNames(string names, string directory, Func<string, string, bool> takenForAnother)
        => !names.Contains(':', StringComparison.Ordinal) && !takenForAnother(names, directory);
}
