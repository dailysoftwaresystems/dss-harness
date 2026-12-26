using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DssHarness.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.Platform;

/// <summary>
/// What Windows says of where a place of this machine really is (<see cref="IWindowsPlaces"/>), asked of Windows itself; on
/// every other system nothing is asked, and each answers that it knows nothing.
/// </summary>
public sealed class WindowsPlaces : IWindowsPlaces
{
    /// <inheritdoc/>
    public string? DosDevice(string letter)
    {
        ArgumentException.ThrowIfNullOrEmpty(letter);

        return OperatingSystem.IsWindows() ? Win32Files.DosDevice(letter) : null;
    }

    /// <summary>
    /// Every volume of this machine by the device it is, each with the first place it is mounted at - a letter's root or a
    /// folder - or, mounted nowhere, by its own name (<c>\\?\Volume{...}\</c>); none on another system. Asked of the
    /// system's list of volumes, which opens none of them.
    /// </summary>
    internal static IEnumerable<(string Device, string Place)> Volumes() => OperatingSystem.IsWindows() ? WindowsVolumes.All() : [];

    /// <inheritdoc/>
    public WindowsVolume? VolumeOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        return OperatingSystem.IsWindows() ? WindowsVolumes.Of(path) : null;
    }

    /// <inheritdoc/>
    public NamesTold NamesOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        return OperatingSystem.IsWindows() ? WindowsVolumes.Names(path) : NamesTold.Not("only Windows keeps a short name beside a long one");
    }

    /// <inheritdoc/>
    public WindowsTold SharedFolder(string share)
    {
        ArgumentException.ThrowIfNullOrEmpty(share);

        return OperatingSystem.IsWindows() ? WindowsVolumes.Shared(share) : WindowsTold.Not("this system keeps no table of the shares Windows serves");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By this machine's own names and addresses as its system is configured with them now, the one owner of the question
    /// (<see cref="MachineNames.Tell(string)"/>): <c>localhost</c> and the names under it, its own names - its NetBIOS name,
    /// its DNS host name, its fully qualified name - a loopback, the unspecified address and every address of its
    /// interfaces; no resolver asked of the server's name, so a check makes no network contact and waits on none. Any
    /// other is another machine's - a name only the hosts file or DNS points here as a set-up's word's host is - but one a
    /// reading of this machine's own that could have named it could not be read is untold, saying why, the one answer the
    /// owner gives.
    /// </remarks>
    public ServerTold Server(string server)
    {
        ArgumentException.ThrowIfNullOrEmpty(server);

        if (!OperatingSystem.IsWindows())
        {
            return ServerTold.Untold("only Windows serves shares by the names its paths give them");
        }

        return MachineNames.OfThisMachine().Tell(server);
    }

    /// <summary>Windows' own answers, each by the call that gives it.</summary>
    [SupportedOSPlatform("windows")]
    private static class WindowsVolumes
    {
        /// <summary>How many characters the longest path Windows takes holds, with the null that ends it: room for any answer.</summary>
        private const int LongestPath = 32_768;

        /// <summary>How many characters a volume's own name takes, <c>\\?\Volume{</c>, its GUID and <c>}\</c>, with the null that ends it.</summary>
        private const int VolumeName = 50;

        /// <summary>INVALID_HANDLE_VALUE: the search of volumes that could not begin.</summary>
        private const nint NoSearch = -1;

        /// <summary>ERROR_ACCESS_DENIED.</summary>
        private const int AccessDenied = 5;

        /// <summary>ERROR_FILE_NOT_FOUND.</summary>
        private const int FileNotFound = 2;

        /// <summary>ERROR_PATH_NOT_FOUND: a directory on the way is not there.</summary>
        private const int PathNotFound = 3;

        /// <summary>ERROR_INVALID_NAME: no file can be named so.</summary>
        private const int InvalidName = 123;

        /// <summary>The characters no file's name holds that a search reads as wildcards: <c>*</c>, <c>?</c>, and the DOS ones <c>&lt;</c>, <c>&gt;</c>, <c>"</c>.</summary>
        private static readonly SearchValues<char> NoFilesCharacters = SearchValues.Create("*?<>\"");

        public static WindowsVolume? Of(string path)
        {
            var room = new char[LongestPath];

            if (!GetVolumePathNameW(path, room, (uint)room.Length))
            {
                return null;
            }

            var mountPoint = Ended(new string(room, 0, Array.IndexOf(room, '\0')));
            var volume = new char[LongestPath];

            // A share's root, and a volume the system names by no number, is mounted where it is reached alone.
            if (!GetVolumeNameForVolumeMountPointW(mountPoint, volume, (uint)volume.Length))
            {
                return new WindowsVolume(mountPoint, [mountPoint]);
            }

            var all = MountedAt(new string(volume, 0, Array.IndexOf(volume, '\0')));

            return new WindowsVolume(mountPoint, all.Contains(mountPoint, StringComparer.OrdinalIgnoreCase) ? all : [mountPoint, .. all]);
        }

        /// <summary>Every place the volume <paramref name="named"/> is mounted at; none where it is mounted nowhere, or the system will not say.</summary>
        private static string[] MountedAt(string named)
        {
            var points = new char[LongestPath];

            // A list of names, each ended by a null, the list by another (GetVolumePathNamesForVolumeNameW).
            return GetVolumePathNamesForVolumeNameW(named, points, (uint)points.Length, out var length)
                ? [.. new string(points, 0, (int)length).Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(Ended)]
                : [];
        }

        /// <summary>Every volume, by its device, with the first place it is mounted at, or its own name.</summary>
        public static List<(string Device, string Place)> All()
        {
            var all = new List<(string Device, string Place)>();
            var name = new char[VolumeName];
            var search = FindFirstVolumeW(name, (uint)name.Length);

            if (search == NoSearch)
            {
                return all;
            }

            try
            {
                do
                {
                    var named = new string(name, 0, Array.IndexOf(name, '\0'));

                    // The device is asked by the volume's name without its prefix, \\?\, and without the backslash at its end.
                    if (Win32Files.DosDevice(named[4..^1]) is { } device)
                    {
                        all.Add((device, MountedAt(named) is [var place, ..] ? place : named));
                    }
                }
                while (FindNextVolumeW(search, name, (uint)name.Length));
            }
            finally
            {
                _ = FindVolumeClose(search);
            }

            return all;
        }

        /// <remarks>
        /// One search of the directory above for the entry's own name, which "includes the long and short file names" and
        /// fails with ERROR_FILE_NOT_FOUND where none matches (FindFirstFileW, Remarks and Return value), the names read off
        /// what it found (WIN32_FIND_DATAW: <c>cAlternateFileName</c> empty where the file has no long name). A name holding a
        /// character no file's name holds - <c>*</c> and <c>?</c>, which the search reads as wildcards, and <c>&lt;</c>,
        /// <c>&gt;</c> and <c>"</c>, which it reads as the DOS ones - names nothing ("Naming Files, Paths, and Namespaces",
        /// the reserved characters), so it is not searched for. Asked by the path's own spelling, as each reader of it opens it.
        /// </remarks>
        public static NamesTold Names(string path)
        {
            var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

            if (name.Length == 0 || name.AsSpan().IndexOfAny(NoFilesCharacters) >= 0)
            {
                return NamesTold.Nothing;
            }

            using var found = FindFirstFileW(path, out var data);

            if (found.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();

                return error switch
                {
                    FileNotFound or PathNotFound or InvalidName => NamesTold.Nothing,
                    AccessDenied => NamesTold.Not($"this account may not read the names the directory holding '{path}' keeps"),
                    _ => NamesTold.Not($"the names of '{path}' could not be read (error {error})"),
                };
            }

            return NamesTold.Of(data.FileName, data.AlternateFileName);
        }

        /// <remarks>
        /// Level 2 says the folder a share holds (<c>SHARE_INFO_2.shi2_path</c>), read with the status by the one reader of
        /// the answer (<see cref="SharedFolderAnswer"/>), which says who may ask it.
        /// </remarks>
        public static WindowsTold Shared(string share)
        {
            var status = NetShareGetInfo(null, share, 2, out var buffer);

            try
            {
                return SharedFolderAnswer.Of(share, status, status == SharedFolderAnswer.Success ? Marshal.PtrToStructure<ShareInfo2>(buffer).Path : null);
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    _ = NetApiBufferFree(buffer);
                }
            }
        }

        private static string Ended(string place) => place.EndsWith('\\') ? place : place + @"\";

        /// <summary>SHARE_INFO_2, as lmshare.h lays it out.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShareInfo2
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string NetName;

            public uint Type;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string Remark;

            public uint Permissions;

            public uint MaxUses;

            public uint CurrentUses;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string Path;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string Password;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern nint FindFirstVolumeW([Out] char[] volumeName, uint length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindNextVolumeW(nint search, [Out] char[] volumeName, uint length);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindVolumeClose(nint search);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumePathNameW(string fileName, [Out] char[] volumePathName, uint length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, [Out] char[] volumeName, uint length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumePathNamesForVolumeNameW(string volumeName, [Out] char[] pathNames, uint length, out uint returned);

        /// <summary>
        /// WIN32_FIND_DATAW as minwinbase.h lays it out for Windows: each FILETIME its two DWORDs, the name in MAX_PATH
        /// characters and the 8.3 one in 14; the fields after them are the Macintosh build's alone (<c>#ifdef _MAC</c>).
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public uint Attributes;

            public uint CreatedLow;

            public uint CreatedHigh;

            public uint AccessedLow;

            public uint AccessedHigh;

            public uint WrittenLow;

            public uint WrittenHigh;

            public uint SizeHigh;

            public uint SizeLow;

            public uint Reserved0;

            public uint Reserved1;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string FileName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string AlternateFileName;
        }

        /// <summary>A search's handle, closed by <c>FindClose</c>, as FindFirstFileW says one is, never by <c>CloseHandle</c>.</summary>
        private sealed class FoundHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public FoundHandle()
                : base(ownsHandle: true)
            {
            }

            protected override bool ReleaseHandle() => FindClose(handle);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern FoundHandle FindFirstFileW(string fileName, out FindData found);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindClose(IntPtr search);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int NetShareGetInfo(string? serverName, string netName, int level, out IntPtr buffer);

        [DllImport("netapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int NetApiBufferFree(IntPtr buffer);
    }
}
