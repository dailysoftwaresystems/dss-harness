using System.Collections.Frozen;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Text;
using Microsoft.Win32;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>Where WSL keeps a distribution's disk on this machine.</summary>
public interface IWslDiskImages
{
    /// <summary>
    /// The directory on this machine holding <paramref name="distribution"/>'s disk, or <see langword="null"/>
    /// where WSL names none: this machine is not Windows, or no distribution of that name is registered.
    /// </summary>
    /// <param name="distribution">The distribution, by name, in whatever case.</param>
    string? DirectoryOf(string distribution);
}

/// <summary>Reads where WSL keeps each distribution's disk from what WSL registers for this user.</summary>
/// <remarks>
/// A WSL 2 distribution's filesystem is a virtual disk file that grows on the Windows drive holding it, and
/// what the distribution measures is the virtual disk's own room - a terabyte, by default - whatever that drive
/// has left. WSL registers each distribution under the user's <c>Lxss</c> key, its name as
/// <c>DistributionName</c> and the directory holding its disk as <c>BasePath</c>.
/// </remarks>
public sealed class WslDiskImages : IWslDiskImages
{
    private const string LxssKey = @"Software\Microsoft\Windows\CurrentVersion\Lxss";

    public string? DirectoryOf(string distribution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distribution);

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var lxss = Registry.CurrentUser.OpenSubKey(LxssKey);

        foreach (var id in lxss?.GetSubKeyNames() ?? [])
        {
            using var entry = lxss!.OpenSubKey(id);

            if (string.Equals(entry?.GetValue("DistributionName") as string, distribution, StringComparison.OrdinalIgnoreCase)
                && entry?.GetValue("BasePath") is string { Length: > 0 } basePath)
            {
                return Plain(basePath);
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="basePath"/> without the <c>\\?\</c> WSL writes before some of them, which no drive lookup takes: the
    /// drive's or the share's path it names, as every device prefix is read (<see cref="PlatformPaths.WindowsUndeviced"/>);
    /// one naming neither as it was registered.
    /// </summary>
    /// <param name="basePath">A <c>BasePath</c> as WSL registered it.</param>
    public static string Plain(string basePath)
    {
        ArgumentNullException.ThrowIfNull(basePath);

        return PlatformPaths.WindowsUndeviced(basePath) ?? basePath;
    }
}

/// <summary>
/// Where a WSL distribution reaches the drives of the Windows machine it runs on: each one's mount there, read from the
/// table it lists its mounts in (<see cref="WindowsMountTable"/>), which the machine it runs on judges each mount of
/// (<see cref="WindowsMountReach"/>). The one owner of reading that table inside a distribution.
/// </summary>
/// <remarks>
/// WSL mounts each drive as a filesystem of its own - <c>C:\</c> at <c>/mnt/c</c>, by default, or under the root its
/// configuration names - whose room is the drive's, where the distribution's own root is its virtual disk's: measured, a
/// terabyte where the drive had 477 GiB free.
/// </remarks>
public static class WindowsDriveMounts
{
    /// <summary>
    /// Where the system lists what is mounted for the process that reads it, and where in its file system each mount starts:
    /// Linux's <c>/proc/self/mountinfo</c> (Documentation/filesystems/proc.rst, "/proc/&lt;pid&gt;/mountinfo"), whose fourth
    /// field is the folder of the mounted file system a mount's root is - a bind mount of a drive's folder starts there -
    /// which <c>/proc/mounts</c> does not say, writing a bind mount as the mount of the whole file system it binds from.
    /// </summary>
    public const string MountsFile = "/proc/self/mountinfo";

    /// <summary>What <see cref="MountsFile"/> holds, or <see langword="null"/> where it could not be read, with why.</summary>
    /// <param name="fileSystem">Reads the mounts.</param>
    public static (string? Mounts, string? Why) Listed(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            return (fileSystem.ReadAllText(MountsFile), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, $"what is mounted here could not be read from '{MountsFile}': {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// What this system's table of mounts says of the Windows machine's files (<see cref="WindowsMountTable"/>), or
    /// <see langword="null"/> where it lists none to read - a system that keeps no such table, or one that could not be
    /// read: no tree here is then told to be a place of that machine, and a reader of it compares trees as they are spelt.
    /// </summary>
    /// <param name="fileSystem">Reads the mounts.</param>
    public static WindowsMountTable? Table(IFileSystem fileSystem)
        => Listed(fileSystem).Mounts is { } mounts ? WindowsMountTable.Read(mounts) : null;

    /// <summary>
    /// Where <paramref name="drive"/> is mounted here - <c>/mnt/c</c> for <c>C:\</c> - or <see langword="null"/> where it is
    /// mounted nowhere, with why.
    /// </summary>
    /// <param name="fileSystem">Reads the mounts.</param>
    /// <param name="drive">The drive, as Windows names it: <c>C:\</c>.</param>
    public static (string? Mount, string? Why) Of(IFileSystem fileSystem, string drive)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(drive);

        var (mounts, why) = Listed(fileSystem);

        return mounts is null ? (null, why)
            : In(mounts, drive) is { } mount ? (mount, null)
            : (null, $"'{MountsFile}' lists no mount of it");
    }

    /// <summary>
    /// Where the whole of <paramref name="drive"/> is mounted, by <paramref name="mounts"/> (<see cref="WindowsMountTable"/>
    /// reads them), or <see langword="null"/> where no line mounts the whole of it: a mount of one of its folders - one of
    /// its own, or a bind mount of a folder of the drive's mount - is no mount of the drive.
    /// </summary>
    /// <param name="mounts">What <see cref="MountsFile"/> holds.</param>
    /// <param name="drive">
    /// The drive, as Windows names it: <c>C:\</c>, in either case, with or without its backslash. Anything else is mounted
    /// nowhere: what else a line names as mounted - <c>none</c>, a device - is no drive.
    /// </param>
    public static string? In(string mounts, string drive) => WindowsMountTable.Read(mounts).Drive(drive);
}

/// <summary>
/// Whether this system is a WSL distribution, by WSL's own marks of one: its interop entry among the kernel's handlers of
/// programs' formats (<c>/proc/sys/fs/binfmt_misc/WSLInterop</c>, or <c>WSLInterop-late</c> where WSL registers it once the
/// distribution has started), the directory WSL keeps its own state in (<c>/run/WSL</c>), or a mount of a drive of the
/// Windows machine, by whatever type (<see cref="WindowsMountTable.MountsADrive"/>: <c>drvfs</c>, 9p's <c>aname=drvfs</c>, a
/// <c>virtiofs</c> mount of a <c>drvfs</c> tag, a drive's letter for its source). Never by the kernel's name alone, which WSL's
/// own kernels carry (<c>microsoft</c>) and so does every container run on one - Docker Desktop's, a distribution's own -
/// which is no distribution of that Windows machine and keeps its own records; nor by a share of some Windows machine a
/// system mounts. The one owner of whether a system is WSL's.
/// </summary>
public static class WslKernel
{
    /// <summary>WSL's interop entry among the kernel's handlers of programs' formats, as WSL registers it at the distribution's start.</summary>
    public const string InteropMarker = "/proc/sys/fs/binfmt_misc/WSLInterop";

    /// <summary>The same entry as WSL registers it where it does so once the distribution has started.</summary>
    public const string LateInteropMarker = "/proc/sys/fs/binfmt_misc/WSLInterop-late";

    /// <summary>The directory WSL keeps its own state of the distribution in, as its init makes it.</summary>
    public const string StateDirectory = "/run/WSL";

    /// <summary>
    /// Whether this system is WSL's by WSL's own marks: a Linux system - only Linux runs in a WSL distribution, and Windows
    /// would read a mark's path from its current drive, <c>/run/WSL</c> as <c>D:\run\WSL</c> - with its interop entry, its
    /// state directory, or a mount of a drive of the Windows machine in <paramref name="mounts"/>. An entry or a directory
    /// that is not there says nothing, and nor does a table that could not be read.
    /// </summary>
    /// <param name="platform">This system's platform.</param>
    /// <param name="fileSystem">Looks for the marks.</param>
    /// <param name="mounts">This system's table of mounts as it was read once (<see cref="WindowsDriveMounts.Table"/>); <see langword="null"/> where it could not be.</param>
    public static bool Says(PlatformId platform, IFileSystem fileSystem, WindowsMountTable? mounts)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return platform == PlatformId.Linux
            && (fileSystem.FileExists(InteropMarker)
            || fileSystem.FileExists(LateInteropMarker)
            || fileSystem.DirectoryExists(StateDirectory)
            || mounts is { MountsADrive: true });
    }

    /// <summary>Whether this system is WSL's by WSL's own marks (<see cref="Says(PlatformId, IFileSystem, WindowsMountTable?)"/>), its table of mounts read here.</summary>
    /// <param name="platform">This system's platform.</param>
    /// <param name="fileSystem">Looks for the marks and reads the mounts.</param>
    public static bool Says(PlatformId platform, IFileSystem fileSystem) => Says(platform, fileSystem, WindowsDriveMounts.Table(fileSystem));
}

/// <summary>
/// What a WSL distribution has mounted of the Windows machine it runs on, read from its mount table
/// (<see cref="WindowsDriveMounts.MountsFile"/>): each mount of that machine's files - where it is mounted, and the place of
/// that machine it starts at as the table spells it (<see cref="WindowsMount"/>) - and the first mount of that machine's files
/// whose place there the table does not say (<see cref="Untold"/>), which leaves where a place of that machine is reached
/// untold here, for no reader can tell whether that mount reaches it. Whose files a path of the distribution lies on is told
/// by the deepest mount holding it alone (<see cref="OnWindows"/>). Where each place really is on that machine is that
/// machine's to judge (<see cref="WindowsMountReach"/>).
/// </summary>
/// <remarks>
/// Each line is read as Linux writes it (fs/proc_namespace.c, <c>show_mountinfo</c>): the mount's id, its parent's, the
/// device, the root - the folder of the mounted file system the mount starts at, <c>/</c> for the whole of it and
/// <c>/Users</c> for a bind mount of <c>/mnt/c/Users</c> - the mount point and its options, optional fields up to a lone
/// <c>-</c>, then the file system's type, its source and its own options. The root and the mount point are written by
/// <c>show_path</c> and <c>seq_path_root</c>, the type and the source by <c>mangle</c>, each a space, a tab, a line feed and
/// a backslash (and, by <c>mangle</c>, a <c>#</c>) as a backslash and three octal digits, which are read back here. The file
/// system's own options are written as each file system writes them: 9p's <c>aname</c> by a plain <c>seq_printf</c>
/// (fs/9p/v9fs.c, <c>v9fs_show_options</c>), so the <c>path=</c> in it is read as it stands, never decoded, the line's
/// last field running to its end, a space in it included - the <c>aname</c> to the last option after it that is none of
/// 9p's own, a comma in it its own, and the path to the first item WSL writes after it, a semicolon in it its own
/// (<see cref="Aname"/>).
/// <para>
/// What a mount mounts of the Windows machine is told by its source - <c>C:\</c>, <c>\\server\share</c>, either separator,
/// a device's prefix read as every one is (<see cref="PlatformPaths.WindowsUndeviced"/>), so <c>\\?\C:\Users</c> is
/// <c>C:\Users</c> - or, where WSL mounts a drive by 9p over virtio with a tag for its source (<c>drvfs</c>), by the
/// <c>path=</c> its <c>aname=drvfs</c> gives (WSL's src/linux/init/drvfs.cpp, <c>MountPlan9</c>). A mount of that machine's
/// files whose place neither tells - WSL 1's <c>drvfs</c>, a 9p share of <c>drvfs</c>, or a <c>virtiofs</c> mount, which WSL
/// sources by a tag and whose place the table never says; one by a device's prefix that names no drive or share, a volume
/// by its number among them - leaves the paths it holds untold, and no other. So do both mounts of a place WSL 1's
/// <c>drvfs</c> mounts more than once, each from its root: WSL 1 writes the table itself, and a bind mount of a folder of a
/// drive's mount there written from its root cannot be told from a second mount of the whole drive. A line in no shape the
/// system writes one in, which could mount anything anywhere, leaves every path untold. A 9p share served under another name than
/// <c>drvfs</c> (WSL's <c>drivers</c>, the GPU's drivers it lends read-only) mounts no drive or folder a path names, and no
/// place is kept in it.
/// </para>
/// </remarks>
public sealed class WindowsMountTable
{
    /// <summary>What WSL names the share of a drive or a folder by, in a 9p mount's <c>aname</c>.</summary>
    private const string DrvfsShare = "drvfs";

    /// <summary>The file system WSL 1 mounts that machine's files by, and writes the table of itself.</summary>
    private const string Wsl1Drvfs = "drvfs";

    /// <summary>The file system a WSL distribution may mount that machine's drives by, each by a tag (<c>drvfsC</c>) for its source.</summary>
    private const string VirtioFs = "virtiofs";

    /// <summary>The item of a <c>drvfs</c> share's <c>aname</c> that names the place it serves.</summary>
    private const string PathItem = "path=";

    /// <summary>
    /// The names of 9p's own options, as the kernel reads them (fs/9p/v9fs.c, <c>v9fs_param_spec</c>), the <c>aname</c> and
    /// the source aside: what <c>v9fs_show_options</c> and the transport write after the <c>aname</c> is among them alone.
    /// </summary>
    private static readonly FrozenSet<string> NinePOptions = FrozenSet.ToFrozenSet(
        ["debug", "dfltuid", "dfltgid", "afid", "uname", "nodevmap", "noxattr", "directio", "ignoreqv", "cache", "cachetag", "access",
         "posixacl", "locktimeout", "negtimeout", "msize", "noextend", "trans", "version", "rfdno", "wfdno", "sq", "rq", "timeout",
         "port", "privport"],
        StringComparer.Ordinal);

    /// <summary>
    /// The items WSL writes after a <c>drvfs</c> share's path in its <c>aname</c> (WSL's src/linux/init/drvfs.cpp,
    /// <c>ConvertDrvfsMountOptionsToPlan9</c>): <c>metadata</c> whole, each other by its name and <c>=</c>, and
    /// <c>symlinkroot=</c> always, last.
    /// </summary>
    private static readonly string[] DrvfsItems = ["metadata", "case=", "uid=", "gid=", "umask=", "dmask=", "fmask=", "symlinkroot="];

    private WindowsMountTable(
        IReadOnlyList<WindowsMount> mounts,
        IReadOnlyList<(string Point, WindowsTold? Mounts)> points,
        string? unread,
        string? untold,
        bool mountsADrive)
    {
        Mounts = mounts;
        _points = points;
        _unread = unread;
        Untold = untold;
        MountsADrive = mountsADrive;
    }

    /// <summary>
    /// Whether a line mounts a drive of the Windows machine, by whatever type, its place said or not: <c>drvfs</c>, 9p's
    /// <c>aname=drvfs</c>, a <c>virtiofs</c> mount of a <c>drvfs</c> tag, or a source naming a drive by its letter - WSL's own
    /// mounts of that machine's drives, one of WSL's marks (<see cref="WslKernel"/>); never a share of a Windows machine
    /// (<c>\\server\share</c>), which any system may mount.
    /// </summary>
    public bool MountsADrive { get; }

    /// <summary>Each mount of that machine's files the table places, in the order its lines list them, one for each place a line names.</summary>
    public IReadOnlyList<WindowsMount> Mounts { get; }

    /// <summary>
    /// Every mount the table lists, in the order its lines list them: where it is mounted, and the place of that machine it
    /// mounts, or why the table does not say which, or none for the distribution's own - what is mounted at or below a mount of
    /// that machine's files, later, is not that machine's there.
    /// </summary>
    private readonly IReadOnlyList<(string Point, WindowsTold? Mounts)> _points;

    /// <summary>Why no path's mount can be told - the first line in no shape the system writes one in, which could mount anything anywhere; null where there is none.</summary>
    private readonly string? _unread;

    /// <summary>
    /// Why the table does not place every mount of the Windows machine's files - the first mount of that machine's files whose place there it
    /// does not say, or the first line in no shape the system writes one in, which could be such a mount - so where a place of
    /// that machine is reached cannot all be told; or <see langword="null"/> where it places every one.
    /// </summary>
    public string? Untold { get; }

    /// <summary>The table <paramref name="mounts"/> - what <see cref="WindowsDriveMounts.MountsFile"/> holds - says, each line once.</summary>
    /// <param name="mounts">What <see cref="WindowsDriveMounts.MountsFile"/> holds.</param>
    public static WindowsMountTable Read(string mounts)
    {
        ArgumentNullException.ThrowIfNull(mounts);

        var mountsADrive = false;
        var told = new List<WindowsMount>();
        var points = new List<(string Point, WindowsTold? Mounts)>();
        var wholeByWsl1 = new Dictionary<string, (string Mount, int At)>(StringComparer.OrdinalIgnoreCase);
        string? unread = null;
        string? untold = null;
        var number = 0;

        foreach (var line in mounts.Split('\n'))
        {
            number++;

            if (line.Length == 0)
            {
                continue;
            }

            // Six fields before the optional ones, a lone '-' after them, and the type and the source after it; the file
            // system's own options, the last field, run to the line's end.
            var fields = line.Split(' ');
            var separator = fields.Length > 6 ? Array.IndexOf(fields, "-", 6) : -1;

            if (separator < 0 || separator + 2 >= fields.Length)
            {
                unread ??= $"line {number} of '{WindowsDriveMounts.MountsFile}' is in no shape the system writes one in, so whether it mounts that machine's files cannot be told";
                untold ??= unread;
                continue;
            }

            var root = Unescaped(fields[3]);
            var mount = Unescaped(fields[4]);
            var type = Unescaped(fields[separator + 1]);
            var source = Unescaped(fields[separator + 2]);
            var aname = Aname(string.Join(' ', fields[(separator + 3)..]));
            var drvfs = aname is [DrvfsShare, ..];
            var read = (drvfs ? aname.Where(item => item.StartsWith(PathItem, StringComparison.Ordinal)).Select(item => item[PathItem.Length..]) : [])
                .Prepend(source)
                .Select(name => (Name: name, Told: Windows(name)))
                .Where(name => name.Told is not null)
                .ToArray();
            string[] names = [.. read.Select(name => name.Told!.Place).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

            // WSL's own mounts of a drive, whatever the type: no other system mounts a Windows machine's drive by its letter.
            mountsADrive |= type == Wsl1Drvfs
                || drvfs
                || (type == VirtioFs && source.StartsWith(DrvfsShare, StringComparison.OrdinalIgnoreCase))
                || names.Any(name => !PlatformPaths.NamesAShare(name));

            if (read.FirstOrDefault(name => name.Told!.Place is null).Name is { } device)
            {
                Untell($"'{mount}' mounts that machine's files from '{device}', a device whose place on a drive or a share its name cannot tell");
                continue;
            }

            if (names.Length == 0)
            {
                if (type is Wsl1Drvfs or VirtioFs || drvfs)
                {
                    Untell($"'{mount}' mounts that machine's files as {type} from '{source}', and the table does not say which place of that machine it mounts");
                }
                else
                {
                    points.Add((mount, null));
                }

                continue;
            }

            foreach (var name in names)
            {
                var windows = new WindowsMount(PlatformPaths.WindowsPlaceBelow(name, [root]), mount);

                told.Add(windows);

                if (type == Wsl1Drvfs && root == "/" && !wholeByWsl1.TryAdd(name, (mount, points.Count)))
                {
                    var (first, at) = wholeByWsl1[name];
                    var both = $"WSL 1's drvfs mounts '{name}' from its root at both '{first}' and '{mount}', and its table writes a bind mount of a folder of it so too, so which folder each mounts cannot be told";

                    // Neither is told from the other, so the first is as untold as this one.
                    points[at] = (first, WindowsTold.Not(both));
                    Untell(both);
                    continue;
                }

                points.Add((mount, WindowsTold.Of(windows.Place)));
            }

            // What is mounted here is that machine's, and the table does not say which place of it.
            void Untell(string why)
            {
                untold ??= why;
                points.Add((mount, WindowsTold.Not(why)));
            }
        }

        return new WindowsMountTable(told, points, unread, untold, mountsADrive);
    }

    /// <summary>
    /// Whose files <paramref name="path"/> - a whole path of the distribution, from <c>/</c> - lies on, told by the deepest
    /// mount that holds it, the last listed of those at one point: the place of the Windows machine it is, as that machine
    /// names it, where that mount is one of that machine's files - its place, then the rest of the path, a backslash before
    /// each name (<see cref="PlatformPaths.WindowsPlaceBelow"/>): <c>D:\work\repo</c> for <c>/mnt/d/work/repo</c>;
    /// <see langword="null"/> where it is the distribution's own, or no mount holds it; or why that cannot be told: that mount
    /// is one of that machine's files whose place the table does not say, or a line of the table is in no shape the system
    /// writes one in, which could be the mount that holds any path. The one reading of which tree of that machine a tree of the
    /// distribution is, so a checkout reached from Windows and from its WSL is one tree; a mount elsewhere the table does not
    /// place leaves every other path told.
    /// </summary>
    /// <param name="path">The path, whole, as the distribution spells it.</param>
    public WindowsTold? OnWindows(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!path.StartsWith('/'))
        {
            return null;
        }

        if (_unread is { } unread)
        {
            return WindowsTold.Not(unread);
        }

        var (mounts, below) = Deepest(path);

        return mounts is { Place: { } place } ? WindowsTold.Of(PlatformPaths.WindowsPlaceBelow(place, [below])) : mounts;
    }

    /// <summary>What the deepest mount holding <paramref name="path"/> mounts of that machine, and the rest of the path below it.</summary>
    private (WindowsTold? Mounts, string Below) Deepest(string path)
    {
        (WindowsTold? Mounts, string Below) lies = (null, string.Empty);
        var deepest = -1;

        // The deepest mount holding it is what the path opens, and of two at one point the later, which is mounted over the
        // earlier: a mount of the distribution's own there, or inside one of that machine's, hides that machine's files.
        foreach (var (point, mounts) in _points)
        {
            if (Holding(point, path) is { } rest && point.TrimEnd('/').Length >= deepest)
            {
                deepest = point.TrimEnd('/').Length;
                lies = (mounts, rest);
            }
        }

        return lies;
    }

    /// <summary>
    /// Whether the mount <paramref name="path"/> lies on names the place it mounts by a name that may be a short one
    /// (<see cref="WindowsNames.HoldsAShortName"/>), which no walk below the mount meets.
    /// </summary>
    /// <param name="path">The path, whole, as the distribution spells it.</param>
    public bool IsMountedByAShortName(string path) => Deepest(path).Mounts?.Place is { } place && WindowsNames.HoldsAShortName(place);

    /// <summary>
    /// The place of the Windows machine <paramref name="path"/> lies on (<see cref="OnWindows"/>); <see langword="null"/> where
    /// it lies on the distribution's own files, or that cannot be told: for a reader that compares a tree told no such place as
    /// it is spelt. Whoever holds a place there asks <see cref="OnWindows"/>, which tells the two apart.
    /// </summary>
    /// <param name="path">The path, whole, as the distribution spells it.</param>
    public string? PlaceOf(string path) => OnWindows(path)?.Place;

    /// <summary>
    /// Where the distribution reaches <paramref name="place"/>, a place of the Windows machine as that machine names it: below
    /// the mount of the deepest place of that machine holding it, by the rest of it, a slash before each name - the one
    /// spelling whose reading back (<see cref="PlaceOf"/>) is that place, whatever the letter case; <see langword="null"/>
    /// where no mount reaches it so.
    /// </summary>
    /// <param name="place">The place, whole, as Windows names it.</param>
    /// <param name="byLongNames">Whether to pass over each mount that names what it mounts by a name that may be a short one, so a walk from the mount meets every such name.</param>
    public string? PathOf(string place, bool byLongNames = false)
    {
        ArgumentNullException.ThrowIfNull(place);

        if (!PlatformPaths.IsWindowsAbsolute(place))
        {
            return null;
        }

        var wanted = PlatformPaths.WindowsPlaceBelow(place, []);
        WindowsMount? best = null;

        foreach (var mount in Mounts)
        {
            if (WindowsHolding(mount.Place, wanted) is not null && !(byLongNames && WindowsNames.HoldsAShortName(mount.Place)) && (best is null || mount.Place.Length >= best.Place.Length))
            {
                best = mount;
            }
        }

        return best is null ? null : Reached(best, wanted);
    }

    /// <summary>
    /// Every path the distribution reaches <paramref name="place"/> at, as <see cref="PathOf"/> tells one: below each mount
    /// of a place holding it, but one another mount is made over. None where no mount reaches it.
    /// </summary>
    /// <param name="place">The place, whole, as Windows names it.</param>
    public IReadOnlyList<string> PathsOf(string place)
    {
        ArgumentNullException.ThrowIfNull(place);

        if (!PlatformPaths.IsWindowsAbsolute(place))
        {
            return [];
        }

        var wanted = PlatformPaths.WindowsPlaceBelow(place, []);

        return [.. Mounts.Select(mount => Reached(mount, wanted)).OfType<string>().Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Where <paramref name="wanted"/> is reached below <paramref name="mount"/>; null where it is not in what is mounted there, or another mount hides it.</summary>
    private string? Reached(WindowsMount mount, string wanted)
    {
        if (WindowsHolding(mount.Place, wanted) is not { } rest)
        {
            return null;
        }

        var path = rest.Length == 0 ? mount.Mount : $"{mount.Mount.TrimEnd('/')}/{SpeltPath.WindowsForward(rest)}";

        return PlaceOf(path) is { } back && string.Equals(back, wanted, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    /// <summary>
    /// The rest of <paramref name="path"/> below <paramref name="mount"/> - a mount point of the distribution - with no
    /// separator at either end, empty where it is the mount itself; <see langword="null"/> where it is not in it.
    /// </summary>
    private static string? Holding(string mount, string path)
    {
        var point = mount.TrimEnd('/');
        var whole = path.TrimEnd('/');

        return string.Equals(point, whole, StringComparison.Ordinal) ? string.Empty
            : whole.Length > point.Length && whole[point.Length] == '/' && whole.StartsWith(point, StringComparison.Ordinal) ? whole[(point.Length + 1)..]
            : null;
    }

    /// <summary>
    /// The rest of <paramref name="place"/> below <paramref name="holder"/>, both places of the Windows machine, with no
    /// backslash at either end, empty where it is the holder itself, compared whatever the letter case, as Windows compares
    /// them; <see langword="null"/> where it is not in it.
    /// </summary>
    internal static string? WindowsHolding(string holder, string place)
    {
        var top = holder.TrimEnd('\\');
        var whole = place.TrimEnd('\\');

        return string.Equals(top, whole, StringComparison.OrdinalIgnoreCase) ? string.Empty
            : whole.Length > top.Length && whole[top.Length] == '\\' && whole.StartsWith(top, StringComparison.OrdinalIgnoreCase) ? whole[(top.Length + 1)..]
            : null;
    }

    /// <summary>
    /// Where the whole of <paramref name="drive"/> is mounted, the first line that mounts it from its root; null where none
    /// does.
    /// </summary>
    /// <param name="drive">The drive, as Windows names it: <c>C:\</c>, in either case, with or without its backslash.</param>
    public string? Drive(string drive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(drive);

        var wanted = PlatformPaths.WindowsPlaceBelow(drive, []);

        return wanted is [var letter, ':', '\\'] && char.IsAsciiLetter(letter)
            ? Mounts.FirstOrDefault(mounted => string.Equals(mounted.Place, wanted, StringComparison.OrdinalIgnoreCase))?.Mount
            : null;
    }

    /// <summary>
    /// The items of the <c>aname</c> a 9p mount names among <paramref name="options"/> - the file system's own options, as 9p
    /// writes them, read as they stand - the share's name first and each after a semicolon; none where it names none. The
    /// kernel writes the <c>aname</c> it holds as it stands and only its own options after it (fs/9p/v9fs.c,
    /// <c>v9fs_show_options</c>), so the <c>aname</c> runs to the last option after it that is none of 9p's own
    /// (<see cref="NinePOptions"/>), a comma in it its own. WSL writes a <c>drvfs</c> share's path raw after <c>path=</c>,
    /// and only its own items after it (src/linux/init/drvfs.cpp, <c>MountPlan9</c>: <c>"{};path={}"</c>), so the path
    /// runs to the first of those (<see cref="DrvfsItems"/>), a semicolon in it its own.
    /// </summary>
    private static string[] Aname(string options)
    {
        var pieces = options.Split(',');
        var at = Array.FindIndex(pieces, piece => piece.StartsWith("aname=", StringComparison.Ordinal));

        if (at < 0)
        {
            return [];
        }

        var last = Math.Max(at, Array.FindLastIndex(pieces, piece => !NinePOptions.Contains(piece.Split('=')[0])));
        var items = string.Join(',', pieces[at..(last + 1)])["aname=".Length..].Split(';');

        if (items[0] != DrvfsShare)
        {
            return items;
        }

        var read = new List<string>(items.Length);

        for (var item = 0; item < items.Length; item++)
        {
            var end = item + 1;

            if (items[item].StartsWith(PathItem, StringComparison.Ordinal))
            {
                while (end < items.Length && !DrvfsItems.Any(written => written[^1] == '=' ? items[end].StartsWith(written, StringComparison.Ordinal) : items[end] == written))
                {
                    end++;
                }
            }

            read.Add(string.Join(';', items[item..end]));
            item = end - 1;
        }

        return [.. read];
    }

    /// <summary>
    /// What <paramref name="name"/> mounts, where it names a place of Windows: a drive, by its letter and colon, or a share, by
    /// two backslashes and its machine's name, either separator - read through a device's prefix as every one is
    /// (<see cref="PlatformPaths.WindowsUndeviced"/>), so one whose device names no drive or share is told with no place;
    /// null where it names no place of Windows at all. Spelt whole by the one joining of a place Windows names
    /// (<see cref="PlatformPaths.WindowsPlaceBelow"/>): a drive mounted whole is its root, <c>C:\</c>, for a mount names no
    /// directory current on a drive.
    /// </summary>
    private static WindowsTold? Windows(string name)
    {
        var spelt = name.Replace('/', '\\');

        if (PlatformPaths.HasWindowsDevicePrefix(spelt))
        {
            return PlatformPaths.WindowsUndeviced(spelt) is { } undeviced && Windows(undeviced) is { Place: { } place }
                ? WindowsTold.Of(place)
                : WindowsTold.Not("a device that names no drive or share");
        }

        spelt = spelt.TrimEnd('\\');

        return (spelt.Length >= 2 && spelt[1] == ':' && char.IsAsciiLetter(spelt[0]) && (spelt.Length == 2 || spelt[2] == '\\'))
            || (spelt.Length > 2 && spelt.StartsWith(@"\\", StringComparison.Ordinal) && spelt[2] != '\\')
            ? WindowsTold.Of(PlatformPaths.WindowsPlaceBelow(spelt, []))
            : null;
    }

    /// <summary><paramref name="field"/> as it is, each three octal digits after a backslash read back into what they stand for.</summary>
    private static string Unescaped(string field)
        => Escaped.Replace(field, match => ((char)Convert.ToInt32(match.Groups[1].Value, 8)).ToString());

    /// <summary>Three octal digits after a backslash, as the mount table escapes a character.</summary>
    private static readonly Regex Escaped = LinearRegex.Compile(@"\\([0-7]{3})");
}

/// <summary>One mount of a Windows machine's files in a WSL distribution, as its table says it (<see cref="WindowsMountTable"/>).</summary>
/// <param name="Place">
/// The place of that machine it starts at, as the table spells it: what it mounts, and below that the folder its root is, a
/// backslash before each name, none at its end but a drive's root's (<c>C:\</c>) - never a drive's letter and colon alone
/// (<see cref="PlatformPaths.WindowsPlaceBelow"/>).
/// </param>
/// <param name="Mount">Where it is mounted in the distribution.</param>
public sealed record WindowsMount(string Place, string Mount);

/// <summary>
/// Where a WSL distribution reaches the places of the Windows machine it runs on that the isolation hides there - the one owner
/// of it, judged on that machine, which alone can ask where a place there really is: for each mount of the distribution's
/// table (<see cref="WindowsMountTable"/>), the place of that machine it really opens (<see cref="Opened"/>), judged against
/// the spellings told of each hidden place, read by that same owner (<see cref="Agents.Isolation.PlaceSpellings"/>) once, as
/// the isolation judged them and handed them back - a place whose spellings cannot all be told refused there
/// (<see cref="Agents.Isolation.IAgentIsolation.HiddenAsync"/>) - and never spelt again here. A mount whose
/// place holds a hidden place hides it below the mount, by the rest of that name; one whose place lies inside a hidden place
/// is hidden whole, for all it reaches is in it.
/// </summary>
public static class WindowsMountReach
{
    /// <summary>
    /// Every place in the distribution's spelling a read there reaches one of <paramref name="hidden"/> by, each once, in the
    /// order the table lists its mounts: below each mount whose opened place is one of them or holds one, the rest of that
    /// place after the mount's, a slash before each name; and each mount whose opened place lies inside one, whole, as a
    /// directory.
    /// </summary>
    /// <param name="host">The distribution, as the command line names it, for the refusal.</param>
    /// <param name="mounts">What its mount table holds, as it read it, or why it could not.</param>
    /// <param name="hidden">Each hidden place of the Windows machine by its spellings, as the isolation handed them, whole by each short name (<see cref="Agents.Isolation.HiddenSpelt.WholeByShortNames"/>).</param>
    /// <param name="files">This machine's files, which open a place as the system opens it.</param>
    /// <param name="windows">What Windows says of where a place really is.</param>
    /// <exception cref="HarnessException">
    /// The table could not be read, or holds a mount of that machine's files whose place it does not say, or a mount whose
    /// place cannot be told on that machine (<see cref="HarnessExit.Refused"/>): where a read there reaches a hidden place
    /// cannot be told, and no read is let reach one.
    /// </exception>
    public static IReadOnlyList<Processes.IsolatedPath> Of(string host, Sync.SyncMountsAnswer mounts, IReadOnlyList<Processes.IsolatedPath> hidden, IFileSystem files, IWindowsPlaces windows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(windows);

        // A table that could not be read always says why (SyncMountsAnswer): that reason is the refusal's.
        var table = mounts.Table is { } listed ? WindowsMountTable.Read(listed) : throw Untold(host, mounts.Why!);

        if (table.Untold is { } why)
        {
            throw Untold(host, why);
        }

        var reached = new List<Processes.IsolatedPath>();

        foreach (var mount in table.Mounts)
        {
            var opened = Opened(mount.Place, files, windows);

            if (opened.Place is not { } place)
            {
                throw Untold(host, $"'{mount.Mount}' mounts '{mount.Place}', and which place of this machine that opens cannot be told: {opened.Why}");
            }

            var at = Compared(place);

            foreach (var one in hidden)
            {
                var named = Compared(one.Path);

                if (named.Length >= at.Length && Holds(at, named))
                {
                    reached.Add(one with { Path = Below(mount.Mount, named[at.Length..]) });
                }
                else if (Holds(named, at))
                {
                    reached.Add(new Processes.IsolatedPath(mount.Mount, Directory: true));
                }
            }
        }

        return [.. reached.Distinct()];
    }

    /// <summary>
    /// The place of this machine <paramref name="place"/> really opens, by its long names, or why that cannot be told - the one
    /// owner of it, which reads what a mount mounts and each place the isolation hides alike. A drive letter that is not a disk
    /// of this machine's (<see cref="SpeltPath.DriveOf(string, IDriveLetters)"/>) is read through what the system links it
    /// to (<see cref="SpeltPath.StandsFor(string, IDriveLetters)"/>): a directory <c>subst</c> put it over, or the share and
    /// the folders below it a mapping names. A share of this machine's - its server one of this machine's names or addresses
    /// (<see cref="IWindowsPlaces.Server"/>) - is read as the folder it serves (<see cref="IWindowsPlaces.SharedFolder"/>).
    /// A place of a disk of this machine's, and one of a system that spells a path from <c>/</c>, is the one the system opens:
    /// the nearest of it and the directories above it that is there, opened and named by its handle's final path
    /// (<see cref="IFileSystem.FinalPathAt"/>) - every link, junction, mount point, short name and letter defined onto a
    /// folder read by the system - with the names below it that are not there after it, as they are spelt, for nothing of
    /// theirs can lead elsewhere; only what the system says is not there is passed over, and an entry it will not open is
    /// told why (<see cref="FinalAt"/>). A share of a WSL distribution's files, and one of another machine, are as they are spelt,
    /// for nothing of this machine's is opened by them. Each letter and share read once, so ones that stand for each other
    /// are told as such; what cannot be opened, or named, is told why. Each place it is read through is whole - a letter's
    /// or a share's joined to the names below it by the one owner (<see cref="PlatformPaths.WindowsPlaceBelow"/>) - and one
    /// that is not, a drive's letter and colon alone among them, which Windows reads as whatever directory is current on
    /// it, is never opened: told why, at every step.
    /// </summary>
    /// <param name="place">The place, whole: a drive's or a share's - a device's prefix read as every one is - or one from <c>/</c>.</param>
    /// <param name="files">This machine's files, which open a place as the system opens it.</param>
    /// <param name="windows">What Windows says of where a place really is.</param>
    public static WindowsTold Opened(string place, IFileSystem files, IWindowsPlaces windows) => Opening(place, files, windows).Told;

    /// <summary>
    /// As <see cref="Opened"/>, by the same one reading, and whether the system said the place itself is not there - so it
    /// was opened as the nearest directory above it that is, the names below that as they are spelt.
    /// </summary>
    /// <param name="place">The place, whole: a drive's or a share's - a device's prefix read as every one is - or one from <c>/</c>.</param>
    /// <param name="files">This machine's files, which open a place as the system opens it.</param>
    /// <param name="windows">What Windows says of where a place really is.</param>
    internal static (WindowsTold Told, bool Missing) Opening(string place, IFileSystem files, IWindowsPlaces windows)
    {
        ArgumentException.ThrowIfNullOrEmpty(place);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(windows);

        var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var at = PlatformPaths.WindowsUndeviced(place) ?? place;
        var missing = false;

        while (true)
        {
            if (at.StartsWith('/'))
            {
                return FinalOf(at, files);
            }

            at = at.Replace('/', '\\');

            // A path that is not whole - a drive's letter and colon alone, C:x, \x - is read by Windows from whatever
            // directory is current, so which place it opens is never asked: it is a defect of whoever spelt it, told as
            // untold, so no read is let through by it.
            if (!PlatformPaths.IsWindowsAbsolute(at))
            {
                return (WindowsTold.Not(OpenedFiles.NeverOpened(at)), missing);
            }

            if (PlatformPaths.NamesADrive(at))
            {
                var letter = at[..2];

                if (SpeltPath.DriveOf(letter, windows) is { Disk: true })
                {
                    var final = FinalOf(at, files);

                    if (final.Told.Place is not { } opened || !opened.StartsWith(@"\\", StringComparison.Ordinal))
                    {
                        return final;
                    }

                    at = opened;
                    missing = final.Missing;
                    continue;
                }

                if (!asked.Add(letter))
                {
                    return (WindowsTold.Not("the drive letters it is read through stand for each other"), missing);
                }

                if (SpeltPath.StandsFor(letter, windows) is { } standsFor)
                {
                    at = PlatformPaths.WindowsPlaceBelow(standsFor, [at[2..]]);
                    continue;
                }

                return (WindowsTold.Not($"the drive letter {letter} stands for nothing this machine can tell ({windows.DosDevice(letter) ?? "no device"})"), missing);
            }

            var names = at.Length > 2 && at.StartsWith(@"\\", StringComparison.Ordinal) ? at[2..].Split('\\') : [];

            if (names.Length < 2 || names[0].Length == 0 || names[1].Length == 0)
            {
                return (WindowsTold.Not($"'{at}' names no drive and no share"), missing);
            }

            if (WslShares.ByTheOtherName(at) is not null)
            {
                return (WindowsTold.Of(at), missing);
            }

            var server = windows.Server(names[0]);

            switch (server.Is)
            {
                case ServerIs.AnotherMachine:
                    return (WindowsTold.Of(at), missing);

                case ServerIs.ThisMachine:
                    if (!asked.Add($@"\\{names[0]}\{names[1]}"))
                    {
                        return (WindowsTold.Not("the shares it is read through serve each other"), missing);
                    }

                    var folder = windows.SharedFolder(names[1]);

                    if (folder.Place is not { } served)
                    {
                        return (WindowsTold.Not(folder.Why!), missing);
                    }

                    at = PlatformPaths.WindowsPlaceBelow(served, names[2..]);
                    continue;

                default:
                    return (WindowsTold.Not($"whether its server '{names[0]}' is this machine cannot be told: {server.Why}"), missing);
            }
        }
    }

    /// <summary>
    /// <paramref name="place"/> as the system opens it: the nearest of it and the directories above it that is there, named by
    /// its handle's final path (<see cref="FinalAt"/>), then each name below that is not there, as spelt, and whether any is
    /// not; why, where nothing on its way is there, or the one that is cannot be opened or named. Only what the system says
    /// is not there is passed over: an entry it will not open is no missing one, for where it leads cannot be told.
    /// </summary>
    private static (WindowsTold Told, bool Missing) FinalOf(string place, IFileSystem files)
    {
        var there = place;
        var rest = string.Empty;
        WindowsTold? final;

        while ((final = FinalAt(there, files)) is null)
        {
            if (Above(there) is not { } above)
            {
                return (WindowsTold.Not($"nothing on the way to '{place}' is there to open"), true);
            }

            rest = there.TrimEnd('\\', '/')[above.TrimEnd('\\', '/').Length..] + rest;
            there = above;
        }

        return (final.Place is { } named && rest.Length > 0 ? WindowsTold.Of(named.TrimEnd('\\', '/') + rest) : final, rest.Length > 0);
    }

    /// <summary>
    /// What the system names <paramref name="path"/> opened, every link on its way followed (<see cref="IFileSystem.FinalPathAt"/>);
    /// <see langword="null"/> only where it says nothing is there to open - no entry by a name on its way, or a link there
    /// leading where nothing is; why, where something is there that it will not open, or will not name, or whose way leads
    /// past a place that cannot be seen past (<see cref="UntoldPathException"/>), or the path is no
    /// whole one, which is never opened. The one question of whether a place of this machine is there.
    /// </summary>
    private static WindowsTold? FinalAt(string path, IFileSystem files)
    {
        try
        {
            return WindowsTold.Of(files.FinalPathAt(path));
        }
        catch (ArgumentException ex) when (ex.ParamName == "path")
        {
            // A path no system reads whole reaching the file system is a defect of whoever spelt it: told as untold.
            return WindowsTold.Not(OpenedFiles.NeverOpened(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return WindowsTold.Not($"'{path}' could not be opened and named: {ex.Message.TrimEnd().TrimEnd('.')}");
        }
    }

    /// <summary>
    /// The directory <paramref name="path"/> is in, by Windows' reading of a drive's or a share's path wherever this runs, and by
    /// this system's of one from <c>/</c>; null at a root.
    /// </summary>
    private static string? Above(string path)
    {
        if (path.StartsWith('/'))
        {
            return PlatformPaths.DirectoryAbove(path);
        }

        if (PlatformPaths.WindowsRoot(path) is not { } root)
        {
            return null;
        }

        var trimmed = path.TrimEnd('\\');
        var top = root.TrimEnd('\\').Length;

        if (trimmed.Length <= top)
        {
            return null;
        }

        var end = trimmed.LastIndexOf('\\');

        return end <= top ? root : trimmed[..end];
    }

    /// <summary>
    /// The refusal of a pull out of <paramref name="host"/> where it reaches this machine's hidden places by a way no reader
    /// can tell, for <paramref name="why"/>.
    /// </summary>
    private static HarnessException Untold(string host, string why)
        => new(
            HarnessExit.Refused,
            $"Nothing is read out of what isolated work wrote: where {host} reaches the places this machine's isolation hides "
            + $"cannot be told, for {why}, and no read may reach a place the isolation hides.");

    /// <summary>
    /// The place below <paramref name="mount"/> - a mount point of the distribution - that <paramref name="rest"/> names, a
    /// backslash before each of its names: each after a slash; the mount itself where it names none.
    /// </summary>
    private static string Below(string mount, string rest)
        => rest.Length == 0 ? mount : $"{mount.TrimEnd('/')}{SpeltPath.WindowsForward(rest)}";

    /// <summary><paramref name="place"/> as places are compared here: a backslash for each separator, none at its end.</summary>
    private static string Compared(string place) => place.Replace('/', '\\').TrimEnd('\\');

    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="holder"/> or in it, each as <see cref="Compared"/> makes one,
    /// whatever the letter case, as Windows compares them.
    /// </summary>
    private static bool Holds(string holder, string path)
        => string.Equals(holder, path, StringComparison.OrdinalIgnoreCase)
            || (path.Length > holder.Length && path[holder.Length] == '\\' && path.StartsWith(holder, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The names Windows serves a WSL distribution's own files under, as shares of a server of WSL's own:
/// <c>\\wsl$\&lt;distribution&gt;</c> and <c>\\wsl.localhost\&lt;distribution&gt;</c>, the same files by either. The one
/// reading of a place spelt so.
/// </summary>
public static class WslShares
{
    /// <summary>The servers' names, each naming the same files.</summary>
    private static readonly string[] Servers = ["wsl$", "wsl.localhost"];

    /// <summary>
    /// <paramref name="path"/> by the other server's name, where it is a place in a distribution's files by one of them - a
    /// device's prefix read as every one is (<see cref="PlatformPaths.WindowsUndeviced"/>), either separator; null else.
    /// </summary>
    /// <param name="path">The path, as Windows spells it.</param>
    public static string? ByTheOtherName(string path)
        => Read(path) is { } read ? $@"\\{Servers[1 - read.Server]}\{read.Distribution}{read.Below}" : null;

    /// <summary>
    /// Where <paramref name="path"/> is a place in <paramref name="distribution"/>'s own files by either name, that place as the
    /// distribution names it - <c>\\wsl$\Ubuntu\home\u\.ssh</c> is <c>/home/u/.ssh</c> in Ubuntu - the server's name and the
    /// distribution's compared whatever the letter case, as Windows compares them; null for a place of another
    /// distribution's, which it reaches by no path of its own, or one spelt otherwise.
    /// </summary>
    /// <param name="path">The path, as Windows spells it.</param>
    /// <param name="distribution">The distribution, by its name.</param>
    public static string? InDistribution(string path, string distribution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distribution);

        return Read(path) is { } read && string.Equals(read.Distribution, distribution, StringComparison.OrdinalIgnoreCase)
            ? (read.Below.Length == 0 ? "/" : SpeltPath.WindowsForward(read.Below))
            : null;
    }

    /// <summary>
    /// The distribution whose own files <paramref name="path"/> is a place in, by either name, as the path names it; null for
    /// a path spelt otherwise.
    /// </summary>
    /// <param name="path">The path, as Windows spells it.</param>
    public static string? DistributionOf(string path) => Read(path)?.Distribution;

    /// <summary>
    /// <paramref name="place"/>, a place of the distribution <paramref name="path"/> lies in as the distribution names it
    /// (<c>/home/u/.local/share</c>), as Windows reaches it by the same server's name and the same distribution's as
    /// <paramref name="path"/> - the way back of <see cref="InDistribution"/>; null where <paramref name="path"/> is in no
    /// distribution's files, or <paramref name="place"/> is no whole path there.
    /// </summary>
    /// <param name="path">A path in the distribution's files, as Windows spells it.</param>
    /// <param name="place">The place, as the distribution names it.</param>
    public static string? Beside(string path, string place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return Read(path) is { } read && place.StartsWith('/')
            ? $@"\\{Servers[read.Server]}\{read.Distribution}{string.Concat(place.Split('/').Where(name => name.Length > 0).Select(name => @"\" + name))}"
            : null;
    }

    /// <summary>
    /// Which server <paramref name="path"/> names, its distribution, and the rest of it - a backslash before each name, none
    /// at its end - where it is a place in a distribution's files; null else.
    /// </summary>
    private static (int Server, string Distribution, string Below)? Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var spelt = (PlatformPaths.WindowsUndeviced(path) ?? path).Replace('/', '\\');

        if (!spelt.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        var names = spelt[2..].Split('\\');
        var server = names.Length >= 2 && names[1].Length > 0
            ? Array.FindIndex(Servers, one => string.Equals(one, names[0], StringComparison.OrdinalIgnoreCase))
            : -1;

        return server < 0 ? null : (server, names[1], string.Concat(names[2..].Where(name => name.Length > 0).Select(name => @"\" + name)));
    }
}
