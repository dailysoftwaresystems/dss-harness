using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Whether another program holds a file or directory so that Windows would not delete it, asked by opening it as
/// a deletion opens it and letting it go at once - and whether an open Windows refused was refused for another handle's
/// hold. Nothing is changed.
/// </summary>
/// <remarks>
/// Measured on Windows 11: a deletion is refused where a handle to the entry does not share deleting it - a
/// process's current directory, a file opened without <see cref="FileShare.Delete"/> - and, for a file, where a
/// program is running from it: its image shares deleting, and refuses writing. A watcher on a directory, and a
/// file opened sharing deletion and writing, hold nothing, and the deletion goes through them. Moving the directory
/// aside answers neither way: a watcher on a directory under it refuses the move, and a program running from it
/// does not.
/// <para>
/// What opening cannot tell apart is said as it is taken. A file another program has open sharing its deletion and
/// not its writing refuses the writing as a program running from it does, and is taken as held, though a deletion
/// would go through it. A read-only file refuses writing to anyone, so one a program is running from is not found.
/// And where Windows keeps a deleted file until every handle to it is closed - older versions do, and filesystems
/// other than NTFS - a handle sharing deletion still keeps the directory it is in from going, and is not found:
/// git then stops part way, as it did before anything was looked for.
/// </para>
/// <para>
/// While a look is open - a moment - it refuses what a deletion refuses: a program starting in a directory in that
/// moment is refused the directory as its own and runs holding nothing there, so no later look finds it.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class WindowsHolds
{
    /// <summary>DELETE, which a deletion opens an entry with.</summary>
    private const uint DeleteAccess = 0x00010000;

    /// <summary>FILE_WRITE_DATA, which the file a program is running from refuses.</summary>
    private const uint WriteDataAccess = 0x00000002;

    /// <summary>ERROR_ACCESS_DENIED.</summary>
    private const int AccessDenied = 5;

    /// <summary>ERROR_SHARING_VIOLATION: another handle refuses what this one asks for.</summary>
    internal const int SharingViolation = 32;

    /// <summary>ERROR_LOCK_VIOLATION: another handle has locked a part of the file this one asks for.</summary>
    private const int LockViolation = 33;

    /// <summary>What Windows says of a sharing violation, in the language it speaks here.</summary>
    private static readonly string SharingViolationMessage = new Win32Exception(SharingViolation).Message;

    /// <summary>
    /// Whether <paramref name="refusal"/> - what .NET raised for an open Windows refused, its <see cref="Exception.HResult"/>
    /// the system's error as an HRESULT - says another handle holds the file: a sharing or a lock violation, never any
    /// other reason the open was refused.
    /// </summary>
    /// <param name="refusal">What the open raised.</param>
    public static bool HeldBy(IOException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return refusal.HResult == HResultOf(SharingViolation) || refusal.HResult == HResultOf(LockViolation);
    }

    /// <summary>ERROR_FILE_EXISTS: a create of a new file met one there.</summary>
    private const int FileExists = 80;

    /// <summary>ERROR_ALREADY_EXISTS: a create of a new file met something there.</summary>
    private const int AlreadyExists = 183;

    /// <summary>
    /// Whether <paramref name="refusal"/> - what .NET raised for a create of a new file Windows refused, its
    /// <see cref="Exception.HResult"/> the system's error as an HRESULT - says something stands at the path already, and
    /// nothing else: read by that number alone, whatever type carries it.
    /// </summary>
    /// <param name="refusal">What the create raised.</param>
    public static bool Exists(Exception refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return refusal.HResult == HResultOf(FileExists) || refusal.HResult == HResultOf(AlreadyExists);
    }

    /// <summary>ERROR_HANDLE_DISK_FULL: the disk took no more of what was written to a file.</summary>
    private const int HandleDiskFull = 39;

    /// <summary>ERROR_DISK_FULL: the disk has no room.</summary>
    private const int DiskFull = 112;

    /// <summary>ERROR_DISK_QUOTA_EXCEEDED: the disk gives this user no more room.</summary>
    private const int QuotaExceeded = 1295;

    /// <summary>
    /// Whether <paramref name="refusal"/> - what .NET raised for a write Windows refused, its <see cref="Exception.HResult"/>
    /// the system's error as an HRESULT - says there is no room for it: the disk full, or this user's share of it. Read back as
    /// <see cref="RefusesName"/> reads a name refused (<see cref="ErrorOf"/>).
    /// </summary>
    /// <param name="refusal">What the write raised.</param>
    public static bool NoRoom(IOException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return ErrorOf(refusal.HResult) is HandleDiskFull or DiskFull or QuotaExceeded;
    }

    /// <summary>ERROR_INVALID_NAME: no file can be named so.</summary>
    private const int InvalidName = 123;

    /// <summary>ERROR_BAD_PATHNAME: the path is none Windows takes.</summary>
    private const int BadPathName = 161;

    /// <summary>
    /// Whether Windows' <paramref name="error"/> says no entry can have the name asked of it - a form or characters Windows
    /// takes in none (ERROR_INVALID_NAME, ERROR_BAD_PATHNAME), never its length, which has an error and a type of its own:
    /// the one owner of those codes, which the reading of what .NET raised (<see cref="RefusesName"/>) and the held walk's own
    /// reading of a failed call by a name (<c>WindowsHeld.Failed</c>) both ask.
    /// </summary>
    /// <param name="error">The system's error, as Windows gave it.</param>
    internal static bool NamesNoEntry(int error) => error is InvalidName or BadPathName;

    /// <summary>
    /// Whether <paramref name="refusal"/> - what .NET raised for an act on a file, its <see cref="Exception.HResult"/> the
    /// system's error as an HRESULT - says no file can be named so: an invalid name or path (<see cref="NamesNoEntry"/>), for
    /// which .NET raises no type of its own, as it does for one too long (<see cref="PathTooLongException"/>).
    /// </summary>
    /// <param name="refusal">What the act raised.</param>
    public static bool RefusesName(IOException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return ErrorOf(refusal.HResult) is { } error && NamesNoEntry(error);
    }

    /// <summary>ERROR_CANT_RESOLVE_FILENAME: the name cannot be resolved - the system's word for links that lead round.</summary>
    private const int CantResolveFileName = 1921;

    /// <summary>
    /// Whether <paramref name="met"/> - what .NET raised for an act on a path, its <see cref="Exception.HResult"/> the system's
    /// error as an HRESULT - is Windows' word that the links on the path lead round (ERROR_CANT_RESOLVE_FILENAME), for which
    /// .NET raises no type of its own: read back as <see cref="RefusesName"/> reads a name refused (<see cref="ErrorOf"/>).
    /// </summary>
    /// <param name="met">What the act raised.</param>
    public static bool LeadsRound(IOException met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return ErrorOf(met.HResult) == CantResolveFileName;
    }

    /// <summary>
    /// The HRESULT .NET gives a Win32 <paramref name="error"/>: its code in the Win32 facility, marked a failure; one that is
    /// already an HRESULT - a bit of its upper half set - as it is. The runtime's own conversion (dotnet/runtime,
    /// <c>src/libraries/Common/src/System/IO/Win32Marshal.cs</c>, <c>MakeHRFromErrorCode</c>), the one place here that
    /// knows it: every <see cref="IOException"/> a failed Windows file call raises for an error given no type of its own
    /// carries it (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>), ERROR_OPERATION_ABORTED's while the
    /// caller's stop stands among them - the types it gives carry their own, the caller's stop raised for an abort the
    /// runtime's COR_E_OPERATIONCANCELED, as the runtime's own does - and <see cref="HeldBy"/> reads it, and
    /// <see cref="RefusesName"/> reads it back (<see cref="ErrorOf"/>).
    /// </summary>
    /// <param name="error">The system's error, as Windows gave it.</param>
    internal static int HResultOf(int error) => (error & ~Win32Code) != 0 ? error : Win32Failure | error;

    /// <summary>
    /// The system's error an HRESULT .NET gave carries - the code in its lower half, where it is one of the Win32 facility
    /// marked a failure, as <see cref="HResultOf"/> makes it - or null where it carries none: the one reading back of that
    /// conversion.
    /// </summary>
    /// <param name="hresult">The HRESULT, as an exception carries it.</param>
    internal static int? ErrorOf(int hresult) => (hresult & ~Win32Code) == Win32Failure ? hresult & Win32Code : null;

    /// <summary>The bits of an HRESULT of the Win32 facility that hold the system's error.</summary>
    private const int Win32Code = 0xFFFF;

    /// <summary>The upper half of an HRESULT of the Win32 facility marked a failure, which <see cref="HResultOf"/> sets over the system's error.</summary>
    private const int Win32Failure = unchecked((int)0x80070000);

    /// <summary>The entry at <paramref name="path"/> where another program holds it; otherwise <see langword="null"/>.</summary>
    /// <param name="path">A fully qualified path.</param>
    /// <param name="isDirectory">Whether it is a directory.</param>
    public static HeldEntry? Held(string path, bool isDirectory) => Held(path, isDirectory, (access, flags) => Open(path, access, flags));

    /// <summary>
    /// <see cref="Held(string, bool)"/>, the entry opened by <paramref name="open"/> - given the access asked for and the
    /// Win32 flags beside a link opened as itself, and answering the error that refused it, or zero - as an entry of a held
    /// directory is opened relative to it (<see cref="IHeldNative.HeldAt"/>).
    /// </summary>
    /// <param name="path">The entry, as what is held names it.</param>
    /// <param name="isDirectory">Whether it is a directory.</param>
    /// <param name="open">Opens the entry as a deletion opens it, sharing everything, and closes it.</param>
    public static HeldEntry? Held(string path, bool isDirectory, Func<uint, uint, int> open)
    {
        ArgumentNullException.ThrowIfNull(open);

        var error = isDirectory
            ? open(DeleteAccess, Win32Files.BackupSemantics)
            : open(DeleteAccess | WriteDataAccess, 0);

        // A read-only file, or one this user may not write, refuses the writing alone, which is no hold: it is asked
        // again for its deletion only, as git deletes it once it has cleared the attribute.
        if (error == AccessDenied && !isDirectory)
        {
            error = open(DeleteAccess, 0);
        }

        return error == SharingViolation ? new HeldEntry(path, SharingViolationMessage) : null;
    }

    /// <summary>FILE_ADD_FILE and FILE_ADD_SUBDIRECTORY, which a folder grants whoever may put a file or a directory in it.</summary>
    private const uint AddFile = 0x00000002, AddDirectory = 0x00000004;

    /// <summary>FILE_DELETE_CHILD, which a folder grants whoever may remove what is in it, whatever the entry's own access says.</summary>
    private const uint DeleteChild = 0x00000040;

    /// <summary>
    /// Whether a rename of <paramref name="source"/> over <paramref name="destination"/> that Windows denied
    /// (ERROR_ACCESS_DENIED) wants something this user lacks, so no wait changes it: the file there is read-only, either of
    /// the two may not be removed - by its own access nor by its folder's - or the folder takes nothing new. Where none of
    /// it is so, the denial was for what another program does: a file being deleted refuses every open, whatever this user's
    /// rights, until its last handle is closed, a running program's image denies its replacement, and Windows' own move says any hold so. Measured on
    /// Windows 11; asked by opening each for the right alone
    /// (<see cref="WindowsHeld.Asked"/>), nothing changed.
    /// </summary>
    /// <param name="source">What was to be put in place, fully qualified; null where its caller holds it open to rename it.</param>
    /// <param name="destination">Where it was to go, fully qualified.</param>
    /// <param name="isDirectory">Whether it is a directory.</param>
    public static bool RightMissing(string? source, string destination, bool isDirectory)
    {
        var folder = Path.GetDirectoryName(destination);

        return (new FileInfo(destination) is { Exists: true } there && there.IsReadOnly)
            || (folder is not null && Denies(folder, isDirectory ? AddDirectory : AddFile))
            || (source is not null && Unremovable(source))
            || Unremovable(destination);
    }

    /// <summary>
    /// Whether this user may not remove the entry at <paramref name="path"/>, by its own access nor by its folder's, which no wait changes. Where they may, a removal Windows denied (ERROR_ACCESS_DENIED) was denied for
    /// what another program does: it deletes the file, which keeps its name and refuses every open until the last handle of it is closed, or runs it.
    /// </summary>
    /// <param name="path">The entry, fully qualified.</param>
    internal static bool Unremovable(string path)
        => Denies(path, DeleteAccess) && (Path.GetDirectoryName(path) is not { } folder || Denies(folder, DeleteChild));

    /// <summary>
    /// Whether this user may not read the file at <paramref name="path"/>, which no wait changes - never one another program
    /// holds or deletes, which says nothing of a right.
    /// </summary>
    /// <param name="path">The file, fully qualified.</param>
    public static bool ReadMissing(string path) => Denies(path, ReadData);

    /// <summary>
    /// What a name answers now whose open Windows has just denied (ERROR_ACCESS_DENIED), asked once: that it is gone, or its file,
    /// or a directory on its way, being deleted - which refuses every open in the words of a right denied, and is there for nobody
    /// any more -, that it is still denied, or that it opens. Asked as the open that was denied asks: of the name itself, a link
    /// as the link, so one that stands is never said to be gone, whatever it leads to - or, where that open follows a link
    /// (<paramref name="followed"/>), of what the link leads to, by the system's own following of it, so a file being deleted is
    /// gone for whoever opens it by a link too, as one a link leads to no more is.
    /// </summary>
    /// <param name="path">The file, fully qualified.</param>
    /// <param name="followed">Whether the open that was denied follows a link at the name.</param>
    public static DeniedName AfterADenial(string path, bool followed = false) => WindowsHeld.Asked(path, ReadData, followed) switch
    {
        FileNotFound or PathNotFound or WindowsHeld.DeletePending => DeniedName.Gone,
        0 => DeniedName.Opens,
        _ => DeniedName.Refused,
    };

    /// <summary>Whether the file at <paramref name="path"/> is being deleted, and keeps its name until its last handle is closed.</summary>
    /// <param name="path">The file, fully qualified.</param>
    public static bool BeingDeleted(string path) => WindowsHeld.Asked(path, ReadData) == WindowsHeld.DeletePending;

    /// <summary>
    /// The other processes that have the file at <paramref name="path"/> open, each as a line names it: <c>pid 4242 (MsMpEng)</c>, or
    /// by its id alone where it ended meanwhile. This process is none of them, whichever thread of it holds the file.
    /// </summary>
    /// <param name="path">The file.</param>
    public static IEnumerable<string> Others(string path)
        => WindowsHeld.ProcessesAt(Path.GetFullPath(path)).Where(id => id != Environment.ProcessId).Select(id => $"pid {id.ToString(CultureInfo.InvariantCulture)}{NameOf(id)}");

    /// <summary>The name of the process <paramref name="id"/>, in brackets after a space; empty where it has gone or is not told.</summary>
    private static string NameOf(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return $" ({process.ProcessName})";
        }
        catch (Exception untold) when (untold is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>ERROR_FILE_NOT_FOUND.</summary>
    internal const int FileNotFound = 2;

    /// <summary>ERROR_PATH_NOT_FOUND.</summary>
    internal const int PathNotFound = 3;

    /// <summary>Whether <paramref name="access"/> of <paramref name="path"/> is denied this user: a file being deleted, which refuses every open in the same words, denies nothing of a right (<see cref="WindowsHeld.DeletePending"/>).</summary>
    private static bool Denies(string path, uint access) => WindowsHeld.Asked(path, access) == AccessDenied;

    /// <summary>FILE_READ_DATA.</summary>
    private const uint ReadData = 0x00000001;

    /// <summary>
    /// Opens <paramref name="path"/> as a deletion opens it - a link as the link, which is what a deletion removes -
    /// sharing everything, and closes it; the error that refused it, or zero.
    /// </summary>
    private static int Open(string path, uint access, uint flags)
    {
        using var handle = Win32Files.Open(path, access, flags);

        return handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
    }
}

/// <summary>What a name answers whose open Windows has just denied (<see cref="WindowsHolds.AfterADenial"/>).</summary>
internal enum DeniedName
{
    /// <summary>Its open is refused still: a right this user lacks, or another program's hold.</summary>
    Refused,

    /// <summary>Nothing is there, or its file, or a directory on its way, is being deleted.</summary>
    Gone,

    /// <summary>It opens: another file was put there since, or it is one its open refuses for what it is, as a directory's.</summary>
    Opens,
}
