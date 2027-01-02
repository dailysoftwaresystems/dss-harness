using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Platform;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Opening a file or directory as Windows itself sees it, for the questions the runtime has no call for: whether
/// another program holds an entry (<see cref="WindowsHolds"/>), what kind of link one is
/// (<see cref="WindowsJunctions"/>), and what a link says it leads to (<see cref="WindowsLinks"/>) - and replacing a file
/// as POSIX does (<see cref="TryReplace(string, string, CancellationToken)"/>). One definition of how an entry is opened, so none of them can
/// open it differently.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Win32Files
{
    /// <summary>FILE_SHARE_READ, FILE_SHARE_WRITE and FILE_SHARE_DELETE: a handle that refuses nothing another does.</summary>
    internal const uint ShareAll = 0x00000007;

    /// <summary>FILE_FLAG_BACKUP_SEMANTICS, without which a directory cannot be opened.</summary>
    internal const uint BackupSemantics = 0x02000000;

    /// <summary>FILE_FLAG_OPEN_REPARSE_POINT: a link is opened as itself, never as what it leads to.</summary>
    internal const uint OpenReparsePoint = 0x00200000;

    /// <summary>MAXIMUM_REPARSE_DATA_BUFFER_SIZE, the most Windows keeps on a link, in bytes.</summary>
    internal const int ReparsePointSize = 16 * 1024;

    /// <summary>FSCTL_GET_REPARSE_POINT: reads what is kept on a link, which takes no access of its own.</summary>
    private const uint GetReparsePoint = 0x000900A8;

    /// <summary>OPEN_EXISTING.</summary>
    private const uint OpenExisting = 3;

    /// <summary>DELETE and SYNCHRONIZE: what renaming a file through its handle asks for.</summary>
    private const uint RenameAccess = 0x00010000 | 0x00100000;

    /// <summary>FileRenameInfoEx, the class of SetFileInformationByHandle that takes a rename's flags.</summary>
    private const int FileRenameInfoEx = 22;

    /// <summary>FILE_RENAME_FLAG_REPLACE_IF_EXISTS and FILE_RENAME_FLAG_POSIX_SEMANTICS.</summary>
    private const uint ReplacePosix = 0x1 | 0x2;

    /// <summary>The key of a refusal's data that holds the path Windows refused (<see cref="Refused"/>).</summary>
    private const string RefusedPathKey = "refusedPath";

    /// <summary>
    /// ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED and ERROR_INVALID_PARAMETER: what a volume or a Windows that cannot rename
    /// as POSIX does answers; and ERROR_NOT_SAME_DEVICE, a file to go to another volume, which no rename takes it to.
    /// </summary>
    private static readonly int[] Unsupported = [1, 17, 50, 87];

    /// <summary>ERROR_INSUFFICIENT_BUFFER and ERROR_MORE_DATA: what a call answers where what it has to say is longer than the room it was given.</summary>
    private static readonly int[] TooSmall = [122, 234];

    /// <summary>
    /// ERROR_OPERATION_ABORTED: the system ended the call before it was done - a file system's filter cancelling it among
    /// the causes - which the runtime raises as a stop whoever asked for one; read here as the caller's stop only where its
    /// own token is cancelled, else as a failure like any other (<see cref="Failed(int, string, CancellationToken)"/>).
    /// </summary>
    internal const int OperationAborted = 995;

    /// <summary>
    /// Opens <paramref name="path"/> itself, sharing everything, a link as the link. The handle is invalid where it
    /// could not be opened, with the reason in <see cref="Marshal.GetLastPInvokeError"/>.
    /// </summary>
    /// <param name="path">A fully qualified path.</param>
    /// <param name="access">The access asked for.</param>
    /// <param name="flags">Flags beside <see cref="OpenReparsePoint"/>, which is always given.</param>
    internal static SafeFileHandle Open(string path, uint access, uint flags)
        => CreateFileW(Extended(path), access, ShareAll, IntPtr.Zero, OpenExisting, flags | OpenReparsePoint, IntPtr.Zero);

    /// <summary>
    /// Opens the directory <paramref name="path"/> leads to, sharing everything and asking for no right of it, so an entry of it can be
    /// opened by its name relative to it: a link followed, as every open below one follows it. The handle is invalid where it could not
    /// be opened, with the reason in <see cref="Marshal.GetLastPInvokeError"/>.
    /// </summary>
    /// <param name="path">A fully qualified path.</param>
    internal static SafeFileHandle OpenDirectory(string path)
        => CreateFileW(Extended(path), 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

    /// <summary>What is kept on the link that <paramref name="handle"/> holds, as itself: the error Windows gave, or 0 where it was read.</summary>
    /// <param name="handle">A handle of the link.</param>
    /// <param name="data">Where it is put, at least <see cref="ReparsePointSize"/> bytes long.</param>
    /// <param name="length">How many bytes of it are what was read.</param>
    internal static int ReadReparsePoint(SafeFileHandle handle, byte[] data, out int length)
    {
        var read = DeviceIoControl(handle, GetReparsePoint, IntPtr.Zero, 0, data, ReparsePointSize, out var written, IntPtr.Zero);
        length = (int)written;

        return read ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>
    /// <paramref name="path"/> as Windows reads it past 260 characters, as the runtime's own calls write it: a
    /// worktree's build directory holds paths that long. A drive path and a UNC path are given the prefix each
    /// takes; a path that already names a device, as either prefix and Windows' own form do by either separator
    /// (<see cref="PlatformPaths.HasWindowsDevicePrefix"/>), and one from a root its text cannot place
    /// (<see cref="PlatformPaths.WindowsRoot"/>), are left as they are.
    /// </summary>
    /// <param name="path">A fully qualified path.</param>
    /// <remarks>
    /// The prefix turns off everything Windows would otherwise do to a path, so what it would have done is done here
    /// first: a <c>.</c> or <c>..</c> part is resolved and a forward slash made a backslash. Left in, a path spelt
    /// with <c>..</c> - a sibling of a tree, named from inside it - is refused as a name that is not one. Nothing
    /// else is changed, a name ending in a dot or a space among it, which only the prefix reaches.
    /// </remarks>
    internal static string Extended(string path)
    {
        // A device's prefix, by either separator, as the one test of one reads it.
        if (PlatformPaths.HasWindowsDevicePrefix(path))
        {
            return path;
        }

        // The root as Windows reads it, the one reading of one (PlatformPaths.WindowsRoot).
        if (PlatformPaths.WindowsRoot(path) is not { } root)
        {
            return path;
        }

        var parts = new List<string>();

        foreach (var part in path[root.Length..].Split('\\', '/'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }

                continue;
            }

            parts.Add(part);
        }

        var whole = root.Replace('/', '\\').TrimEnd('\\') + '\\' + string.Join('\\', parts);

        return whole.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + whole[2..] : @"\\?\" + whole;
    }

    /// <summary>
    /// What the DOS device <paramref name="device"/> is linked to in the object namespace, as Windows names it: a volume's
    /// (<c>\Device\HarddiskVolume3</c>), a directory a letter stands for by <c>subst</c> (<c>\??\C:\temp</c>), or a
    /// redirector's, for a letter Windows mapped to a share (<c>\Device\LanmanRedirector\;Z:0\server\share</c>). Asked of the
    /// namespace alone - a lookup, which opens no file - so a share is not reached by asking, and nothing waits. Null where
    /// there is no such device, or where it cannot be said.
    /// </summary>
    /// <param name="device">The device's name, as Windows spells it: a letter with its colon.</param>
    internal static string? DosDevice(string device)
    {
        // The call stores its strings, each ended by a null and the last by one more, and answers how many characters that is,
        // the nulls counted, read by the one reader of that answer (DosDeviceAnswer); given too little room it fails. Either
        // way a buffer twice as long is asked again, to the longest a path takes.
        for (var room = 512; room <= 1 << 16; room *= 2)
        {
            var buffer = new char[room];
            var stored = QueryDosDeviceW(device, buffer, (uint)buffer.Length);

            if (stored > 0 && stored <= buffer.Length)
            {
                return DosDeviceAnswer.Mapping(buffer.AsSpan(0, (int)stored));
            }

            if (stored == 0 && !TooSmall.Contains(Marshal.GetLastPInvokeError()))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Renames <paramref name="source"/> over <paramref name="destination"/> as POSIX does: the name moves to the new file
    /// while whoever holds the old one open - sharing its deletion, as every read of a file here does - goes on reading the
    /// old one. Windows' own replace is refused while the old file is open at all, however it is shared, so a record
    /// streamed by one reader could not be written by another while it was read.
    ///
    /// One try: a refusal is raised as Windows gave it. Waiting out a holder that shares no deletion - a scanner's or an
    /// indexer's brief look at a file nobody here holds - is the write's own, the one wait every replace takes
    /// (<see cref="PhysicalFileSystem.ReplaceWithAsync(string, string, Action{string, string, CancellationToken}, Action{Waiting.WaitTold}, TimeProvider, CancellationToken)"/>):
    /// no bound of its own, its waits doubling up to a look every second (<see cref="Waiting.Waits.LooksAgainEvery"/>) and
    /// kept there for as long as the hold lasts, only the caller's stop ending it.
    /// </summary>
    /// <param name="source">The file to put in place, fully qualified.</param>
    /// <param name="destination">Where to put it, fully qualified.</param>
    /// <param name="stop">
    /// The caller's own stop: the system's abort of the rename (<see cref="OperationAborted"/>) is that stop only where it is
    /// cancelled (<see cref="Failed(int, string, CancellationToken)"/>).
    /// </param>
    /// <returns>
    /// False where the volume or this Windows cannot rename so - a FAT volume, a share - or the file is to go to another
    /// volume, for the caller to replace it Windows' own way, which copies it there.
    /// </returns>
    /// <exception cref="FileNotFoundException">The source is not there.</exception>
    /// <exception cref="DirectoryNotFoundException">A folder on the way to the source or the destination is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">Windows refused the rename, as a file held without its deletion shared is.</exception>
    /// <exception cref="PathTooLongException">A path is longer than the volume takes.</exception>
    /// <exception cref="OperationCanceledException">
    /// The system ended the rename before it was done (<see cref="OperationAborted"/>) while <paramref name="stop"/> is
    /// cancelled: the caller's own stop, on its token.
    /// </exception>
    /// <exception cref="IOException">
    /// It failed for any other reason - the system ending the rename while <paramref name="stop"/> stands among them, no stop
    /// anyone asked for.
    /// </exception>
    internal static bool TryReplace(string source, string destination, CancellationToken stop) => TryReplace(source, destination, Rename, stop);

    /// <summary>
    /// <see cref="TryReplace(string, string, CancellationToken)"/>, renaming through <paramref name="rename"/> - which sets
    /// the rename's information on the source's handle and answers the error Windows gave, or 0 where it was done - a test's
    /// where it stands in for Windows' own.
    /// </summary>
    internal static bool TryReplace(string source, string destination, Func<SafeFileHandle, byte[], int> rename, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(rename);

        using var handle = Open(source, RenameAccess, 0);

        if (handle.IsInvalid)
        {
            throw Failed(Marshal.GetLastPInvokeError(), source, stop);
        }

        // FILE_RENAME_INFO: the flags, padded to a pointer; the root directory, none; the name's length in bytes; the name,
        // ended by a null.
        var name = Encoding.Unicode.GetBytes(Extended(destination));
        var named = IntPtr.Size * 2;
        var info = new byte[named + sizeof(uint) + name.Length + sizeof(char)];
        BinaryPrimitives.WriteUInt32LittleEndian(info, ReplacePosix);
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(named), name.Length);
        name.CopyTo(info, named + sizeof(uint));

        var error = rename(handle, info);

        if (error == 0)
        {
            return true;
        }

        return Unsupported.Contains(error) ? false : throw Failed(error, destination, stop);
    }

    /// <summary>Windows' own rename through <paramref name="handle"/>: the error it gave, or 0 where it was done.</summary>
    private static int Rename(SafeFileHandle handle, byte[] info)
        => SetFileInformationByHandle(handle, FileRenameInfoEx, info, (uint)info.Length) ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>
    /// What a failed Windows call on <paramref name="path"/> raises, of the type the runtime's own file calls raise
    /// (dotnet/runtime, <c>src/libraries/Common/src/System/IO/Win32Marshal.cs</c>, <c>GetExceptionForWin32Error</c>), in
    /// Windows' own words naming the path: ERROR_FILE_NOT_FOUND a <see cref="FileNotFoundException"/> naming the file,
    /// ERROR_PATH_NOT_FOUND - a folder on the way not there - a <see cref="DirectoryNotFoundException"/>,
    /// ERROR_ACCESS_DENIED an <see cref="UnauthorizedAccessException"/>, ERROR_FILENAME_EXCED_RANGE a
    /// <see cref="PathTooLongException"/>, and any other - a sharing or a lock violation among them - an
    /// <see cref="IOException"/> whose HRESULT is the error's, as the runtime gives it (<see cref="WindowsHolds.HResultOf"/>)
    /// - so a caller tells a file gone from a refusal by its type alone, and a hold by its HRESULT
    /// (<see cref="WindowsHolds.HeldBy"/>), as it does of every other file call. Beside the runtime's, which walks no path by
    /// handles, ERROR_DIRECTORY - an entry on the way that is no directory, which a walk through held directories meets
    /// (<see cref="WindowsHeld"/>) - is a <see cref="DirectoryNotFoundException"/> too: nothing there to reach.
    /// ERROR_OPERATION_ABORTED (<see cref="OperationAborted"/>), which the runtime raises as a stop whoever asked for one, is
    /// the caller's stop only where <paramref name="stop"/> - its own - is cancelled, an <see cref="OperationCanceledException"/>
    /// on that token, which the one reading of a cancellation (<see cref="Results.KnownCauses.Stop"/>) reads as the stop it is;
    /// else a failure like any other, an <see cref="IOException"/> in Windows' words - never a stop nobody gave. The runtime's
    /// own calls raise the abort on no token, which that reading reads as no stop. A call that takes no stop of its caller's
    /// hands <see cref="CancellationToken.None"/>, so its abort is always a failure. The one reading of a failed Windows file
    /// call of the tool's own that reaches its entry by a name: every call here, a held directory's opens, removals and
    /// renames (<see cref="WindowsHeld"/>) - whose reading of a name no entry can have, which a walk tells apart
    /// (<see cref="NoPathException"/>), stands before it - the open of what a path names (<see cref="OpenedFiles"/>), a link's read
    /// (<see cref="WindowsLinks"/>) and a junction's look and removal (<see cref="WindowsJunctions"/>) raise through it; of
    /// Windows' own move a rename falls back to, which the runtime makes, only its abort (<see cref="PhysicalFileSystem"/>),
    /// every other failure of it raised as the runtime raises it. A question asked of what a handle already holds - its name,
    /// its tag, its dates, its listing - is of what is there, whatever Windows' words, and raises through
    /// <see cref="FailedHeld"/>.
    /// </summary>
    /// <param name="error">The system's error, as Windows gave it.</param>
    /// <param name="path">The path the call was given, which its words name.</param>
    /// <param name="stop">
    /// The caller's own stop, which alone makes the system's abort of the call a stop; <see cref="CancellationToken.None"/>
    /// where the call takes none.
    /// </param>
    internal static Exception Failed(int error, string path, CancellationToken stop)
    {
        var message = Said(error, path);

        return error switch
        {
            2 => new FileNotFoundException(message, path),
            3 or 267 => new DirectoryNotFoundException(message),
            5 => Denied(message, path),
            206 => new PathTooLongException(message),
            OperationAborted when stop.IsCancellationRequested => new OperationCanceledException(message, stop),
            _ => Refused(error, path),
        };
    }

    /// <summary>
    /// What a failed Windows question of an entry held open, asked by its handle alone, raises: ERROR_ACCESS_DENIED an
    /// <see cref="UnauthorizedAccessException"/>, and any other a refusal (<see cref="Refused"/>) - the errors
    /// <see cref="Failed(int, string, CancellationToken)"/> raises as nothing there among them, for what a handle holds is
    /// there: ERROR_PATH_NOT_FOUND of the name of an open file says its volume has no drive letter to name it by
    /// (<c>GetFinalPathNameByHandleW</c>), and no reader is to take it for a file that is gone.
    /// </summary>
    /// <param name="error">The system's error, as Windows gave it.</param>
    /// <param name="path">The path the entry was opened by, which its words name.</param>
    internal static Exception FailedHeld(int error, string path)
        => error == 5 ? Denied(Said(error, path), path) : Refused(error, path);

    /// <summary>A denial, saying <paramref name="message"/>, <paramref name="path"/> kept in its data as the one refused (<see cref="RefusedPath"/>).</summary>
    private static UnauthorizedAccessException Denied(string message, string path)
    {
        var denied = new UnauthorizedAccessException(message);
        denied.Data[RefusedPathKey] = path;
        return denied;
    }

    /// <summary>
    /// A failed Windows call on <paramref name="path"/> raised as a refusal whatever its error: an <see cref="IOException"/>
    /// in Windows' own words naming the path, carrying the error's HRESULT as the runtime gives it
    /// (<see cref="WindowsHolds.HResultOf"/>). What <see cref="Failed(int, string, CancellationToken)"/> raises for an error
    /// given no type of its own, the system's abort of a call whose caller's stop stands among them, and
    /// <see cref="FailedHeld"/> for every error but a denial.
    /// </summary>
    /// <param name="error">The system's error, as Windows gave it.</param>
    /// <param name="path">The path the call was given, which its words name - kept in its data as the one refused (<see cref="RefusedPath"/>).</param>
    private static IOException Refused(int error, string path)
    {
        var refusal = new IOException(Said(error, path), WindowsHolds.HResultOf(error));
        refusal.Data[RefusedPathKey] = path;
        return refusal;
    }

    /// <summary>
    /// The path Windows refused that <paramref name="refusal"/> names - one raised here (<see cref="Refused"/>): of a rename,
    /// the source where its open was refused, the destination where the rename itself was; none where it is no refusal of
    /// a call here - the runtime's own move's, which names no file.
    /// </summary>
    /// <param name="refusal">What a failed file call raised.</param>
    internal static string? RefusedPath(Exception refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return refusal.Data[RefusedPathKey] as string;
    }

    /// <summary>Windows' own words for <paramref name="error"/>, naming <paramref name="path"/>, as the runtime's own file calls say them.</summary>
    internal static string Said(int error, string path) => $"{new Win32Exception(error).Message} : '{path}'";

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint code,
        IntPtr input,
        uint inputSize,
        byte[] output,
        uint outputSize,
        out uint written,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, byte[] information, uint size);

    /// <summary>QueryDosDeviceW: what <paramref name="deviceName"/>, a DOS device, is linked to, stored in <paramref name="targetPath"/>; how many characters were stored, or 0.</summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint QueryDosDeviceW(string deviceName, [Out] char[] targetPath, uint maximum);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);
}
