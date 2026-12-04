using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Execution;

/// <summary>
/// The one way a path that something else than this tool spelt - a file of a tree or its build, or what a build tool says
/// of one - is made whole: so one that can name no file says so, and never ends what reads it. Two that are whole are
/// compared here by what they say alone (<see cref="Holds"/>, <see cref="Relative"/>), where making one whole again would
/// ask what this does not.
/// </summary>
/// <remarks>
/// Where the tool acts for isolated work (<see cref="PhaseIsolation"/>), a path on another machine, by a name that says
/// which, names nothing either, unless what it is from is on that machine too. Windows asks a machine for a short name's
/// long one as it makes such a path whole, and hands it who asks. Nor does a device. What names something is made whole by
/// what it says alone then (<see cref="ByName"/>): where a link on the way leads is not known yet.
/// </remarks>
internal static class SpeltPath
{
    /// <summary>What every short name that Windows makes has in it.</summary>
    private const char ShortNameMark = '~';

    /// <summary><paramref name="path"/> from <paramref name="directory"/>, whole; <see langword="null"/> where it names nothing.</summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory, whole; <see langword="null"/> where there is none, which leaves it naming nothing.</param>
    public static string? Whole(string? path, string? directory)
    {
        if (path is null || directory is null || IsElsewhere(path, directory))
        {
            return null;
        }

        try
        {
            // Asked of it whole too: a name alone can say a device.
            var whole = Path.TrimEndingDirectorySeparator(PhaseIsolation.Current is null ? Path.GetFullPath(path, directory) : ByName(path, directory));

            return IsElsewhere(whole, directory) ? null : whole;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// <paramref name="path"/> whole by what it says alone, a short name left as it is. Windows is asked for the long name of
    /// one by what makes a path whole otherwise, and follows every link on the way to it: to another machine, or to a place
    /// that whoever spelt it is shown nothing of.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole; null for the one this process is in.</param>
    /// <exception cref="ArgumentException">It can be no path.</exception>
    /// <exception cref="IOException">It is too long to be one.</exception>
    public static string ByName(string path, string? directory = null)
    {
        var from = directory ?? Environment.CurrentDirectory;

        if (!path.Contains(ShortNameMark) && !from.Contains(ShortNameMark))
        {
            return Path.GetFullPath(path, from);
        }

        // Only a name with the mark is asked about, so each is made whole with another in its place that none of them has.
        var standIn = StandIn(path + from);

        return Path.GetFullPath(path.Replace(ShortNameMark, standIn), from.Replace(ShortNameMark, standIn)).Replace(standIn, ShortNameMark);
    }

    /// <summary>
    /// Whether the system takes a name of <paramref name="path"/> for another where the path is asked for: as Windows takes
    /// a dot off the end of a name, and where it ends the path a space or every dot too, and a device's name for that device
    /// where it does so - before Windows 11 with any extension too. What is there is then asked of by another name than its
    /// own - another entry, which can be a link that leads anywhere, or a device - and nothing asked so tells what is at
    /// that name. Told by making the path whole by the system's own rule, as it is asked for, and again with each name kept
    /// as it is spelt, as what asks by exact names does (Node): a <c>.</c> or a <c>..</c> is no name but a step, which both
    /// take as it says. Nothing is read of where this process is: a path is told whole, or from a whole directory
    /// (<see cref="TakesForAnother(string, string)"/>). On Linux and macOS no name is taken for another; on Windows every name
    /// of a path from a root its text cannot place is (<see cref="PlatformPaths.Root"/>), as nothing tells what is there.
    /// </summary>
    /// <param name="path">A whole path, as a directory read gives an entry's or a walk makes a step.</param>
    /// <exception cref="ArgumentException">On Windows, it is no whole path, or can be no path.</exception>
    /// <exception cref="IOException">It is too long to be one.</exception>
    public static bool TakesForAnother(string path)
        => OperatingSystem.IsWindows()
            && (PlatformPaths.Root(Told(path, nameof(path))) is not { } root || TakesForAnother(path, root, ByName));

    /// <summary>
    /// <see cref="TakesForAnother(string)"/> of <paramref name="path"/> made whole from <paramref name="directory"/>, as a
    /// walk makes what a link says whole from the link's own directory, and a search a path it looks for from where it
    /// starts: one from the root of no drive is from that directory's root, and a whole one from none.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole.</param>
    /// <exception cref="ArgumentException">On Windows, the directory is no whole path, or either can be no path.</exception>
    /// <exception cref="IOException">It is too long to be one.</exception>
    public static bool TakesForAnother(string path, string directory)
        => OperatingSystem.IsWindows() && TakesForAnother(path, Told(directory, nameof(directory)), ByName);

    /// <summary>
    /// <see cref="TakesForAnother(string, string)"/> by <paramref name="whole"/>, which makes a path whole from a directory as
    /// the system does: the one comparison, whatever reading of a name it is given. Each name past the path's root as this
    /// system reads it (<see cref="PlatformPaths.Root"/>) is compared; every one is taken for another where its text cannot
    /// place that root.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole.</param>
    /// <param name="whole">What makes a path whole from a directory by the system's rule.</param>
    /// <exception cref="ArgumentException">It can be no path.</exception>
    /// <exception cref="IOException">It is too long to be one.</exception>
    internal static bool TakesForAnother(string path, string directory, Func<string, string, string> whole)
    {
        // The root as the system takes it either way, as every root is read.
        if (PlatformPaths.Root(path)?.Length is not { } root)
        {
            return true;
        }

        var asked = whole(path, directory);

        // Each name kept by a character that none of them has, nor the directory, before and after it: after it, so the
        // system takes no dot or space off its end; before it, so it reads none as a device's, which it tells by the name
        // up to its first dot, an extension and all.
        var keep = StandIn(path + directory);
        var names = path[root..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        var kept = path[..root] + string.Join(Path.DirectorySeparatorChar, names.Select(name => name is "" or "." or ".." ? name : keep + name + keep));

        return !string.Equals(asked, whole(kept, directory).Replace(keep.ToString(), string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    /// <summary>
    /// <paramref name="path"/>, which a name is told from, where it is whole; refused where it is not, as nothing is read of
    /// where this process is.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="name">The name of the parameter it was given as.</param>
    /// <exception cref="ArgumentException">It is no whole path.</exception>
    private static string Told(string path, string name)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException($"'{path}' is no whole path, and a name is told from no directory this process is in.", name);
        }

        return path;
    }

    /// <summary>A character that none of <paramref name="said"/> is, to stand in a path for one that the system would read.</summary>
    /// <param name="said">What the path says, and what it is made whole from.</param>
    /// <exception cref="PathTooLongException">It says every character that could stand in.</exception>
    private static char StandIn(string said)
    {
        var told = new HashSet<char>(said);
        var standIn = Enumerable.Range('\u0100', '\uD7FF' - '\u0100').Select(one => (char)one).FirstOrDefault(one => !told.Contains(one));

        return standIn == default
            ? throw new PathTooLongException($"A path that says {told.Count} different characters is too long to be one.")
            : standIn;
    }

    /// <summary><see cref="Whole"/>, where one that names nothing leaves what is read unknown.</summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <exception cref="IOException">It names nothing.</exception>
    public static string WholeOrThrow(string? path, string directory)
        => Whole(path, directory) ?? throw new IOException($"what is named from '{directory}' can be no file");

    /// <summary>Whether <paramref name="path"/> is <paramref name="directory"/> or in it, by what each says alone.</summary>
    /// <param name="directory">The directory, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="path">The path, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="comparison">How paths are compared where they are.</param>
    public static bool Holds(string directory, string path, StringComparison comparison)
        => string.Equals(directory, path, comparison) || PathContainment.IsBelow(directory, path, comparison);

    /// <summary>
    /// <paramref name="path"/> from <paramref name="directory"/>, by what each says alone, as
    /// <see cref="Path.GetRelativePath(string, string)"/> says it: <c>.</c> where they are the same, and itself where they
    /// are on different drives or machines, their roots read as this system reads every root
    /// (<see cref="PlatformPaths.Root"/>) - or where the text of either cannot place its root.
    /// </summary>
    /// <param name="directory">The directory, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="path">The path, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="comparison">How paths are compared where they are.</param>
    public static string Relative(string directory, string path, StringComparison comparison)
    {
        if (PlatformPaths.Root(directory) is not { } root || !string.Equals(root, PlatformPaths.Root(path), comparison))
        {
            return path;
        }

        var from = Names(directory, root.Length);
        var to = Names(path, root.Length);
        var shared = 0;

        while (shared < from.Length && shared < to.Length && string.Equals(from[shared], to[shared], comparison))
        {
            shared++;
        }

        string[] names = [.. Enumerable.Repeat("..", from.Length - shared), .. to[shared..]];

        return names.Length == 0 ? "." : string.Join(Path.DirectorySeparatorChar, names);

        static string[] Names(string whole, int root)
            => whole[root..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// The devices Windows names for a disk of this machine, as a drive letter's device is linked to in the object namespace:
    /// a volume's, a disk's own (a storage space's, a virtual disk Windows names so), a CD's, a RAM disk's and a floppy's.
    /// </summary>
    private static readonly string[] Disks = [@"\Device\HarddiskVolume", @"\Device\Harddisk", @"\Device\CdRom", @"\Device\Ramdisk", @"\Device\Floppy"];

    /// <summary>
    /// Linux's kernel file systems, which say what this process and every other holds - its environment, its open files,
    /// its memory: a device's each, as far as this tool is concerned, and never a place of work's. <c>/dev</c> is not among
    /// them: <c>/dev/null</c> is a name work writes in earnest.
    /// </summary>
    private static readonly string[] Kernel = ["/proc", "/sys"];

    /// <summary>
    /// What the DOS device <paramref name="device"/> - a letter with its colon - is linked to, as Windows names it; null
    /// where there is none, and on another system, which has none. Asked of the object namespace alone, so no file is
    /// opened and no share is reached by asking (<see cref="Win32Files.DosDevice"/>).
    /// </summary>
    /// <param name="device">The device's name, as Windows spells it.</param>
    internal static string? DosDeviceOf(string device) => OperatingSystem.IsWindows() ? Win32Files.DosDevice(device) : null;

    /// <summary>
    /// What the drive letter <paramref name="letter"/> stands for, as far as this tool can tell it by the device it is
    /// linked to (<see cref="DosDeviceOf"/>): a disk of this machine's (<see cref="DriveTold.Disk"/>); a share of another
    /// machine's, which a redirector's device names as the LAN Manager's does (<see cref="DriveTold.Share"/>); or a directory
    /// another letter stands for by <c>subst</c>, judged again by this same rule. Every other device - one that names no
    /// share, one this tool cannot tell, none at all - is neither, and is another machine's (<see cref="Machine(string)"/>).
    /// </summary>
    /// <param name="letter">The letter, with its colon, as Windows spells the device.</param>
    /// <param name="dosDevice">What the device of a letter is linked to; null where there is none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dosDevice"/> is null.</exception>
    internal static DriveTold DriveOf(string letter, Func<string, string?> dosDevice) => DriveOf(letter, dosDevice, []);

    /// <summary><see cref="DriveOf(string, Func{string, string})"/>, each letter asked once: two that stand for each other are neither's.</summary>
    private static DriveTold DriveOf(string letter, Func<string, string?> dosDevice, HashSet<string> asked)
    {
        ArgumentNullException.ThrowIfNull(dosDevice);

        var device = dosDevice(letter);

        if (device is null)
        {
            return new DriveTold(letter, null, Disk: false, Share: null);
        }

        if (Disks.Any(disk => device.StartsWith(disk, StringComparison.OrdinalIgnoreCase)))
        {
            return new DriveTold(letter, device, Disk: true, Share: null);
        }

        // What a letter stands for by subst is linked as a path of a drive's behind the object manager's prefix, read as every
        // device prefix is (PlatformPaths.WindowsUndeviced).
        if (PlatformPaths.HasWindowsDevicePrefix(device)
            && PlatformPaths.WindowsUndeviced(device) is { } substituted
            && PlatformPaths.WindowsRoot(substituted) is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', ..] other
            && asked.Add(letter))
        {
            var told = DriveOf(other[..2], dosDevice, asked);

            return new DriveTold(letter, device, told.Disk, told.Share);
        }

        // Past the device's own name, an element that starts with a semicolon is the letter's marker there, not a name. The
        // share is spelled as the runtime spells a share's root: with no separator at its end.
        var share = device.Split('\\', StringSplitOptions.RemoveEmptyEntries).Skip(2).SkipWhile(name => name.StartsWith(';')).Take(2).ToArray();

        return new DriveTold(letter, device, Disk: false, share.Length == 2 ? @"\\" + string.Join('\\', share) : null);
    }

    /// <summary>
    /// The first of <paramref name="places"/> that stands by a drive letter whose device is neither a disk of this machine's
    /// as Windows names one nor one that names a share (<see cref="DriveOf(string, Func{string, string})"/>): while isolation
    /// is held, the place would be hidden as a path on another machine is, and the tool could not work over what is its own
    /// there. What the isolation refuses to be held over, by name (<see cref="IsolationNotHeldException"/>); null where none does.
    /// </summary>
    /// <param name="places">The places, each absolute as the file system names it.</param>
    /// <param name="dosDevice">What a drive letter's device is linked to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dosDevice"/> is null.</exception>
    internal static (string Path, DriveTold Drive)? UntoldDrive(IEnumerable<string?> places, Func<string, string?> dosDevice)
    {
        ArgumentNullException.ThrowIfNull(dosDevice);

        foreach (var place in places)
        {
            if (place is not null
                && PlatformPaths.Root(place) is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', ..] root
                && DriveOf(root[..2], dosDevice) is { Disk: false, Share: null } told)
            {
                return (place, told);
            }
        }

        return null;
    }

    /// <summary>
    /// The share of another machine, or the device, that <paramref name="path"/> starts with, as Windows spells one, or as
    /// Linux names a kernel file system; <see langword="null"/> where it starts with none, as a path of this machine's does
    /// on another system, where its root is <c>/</c>.
    /// </summary>
    /// <remarks>
    /// Windows takes either separator, and more than one way to say a share: each that it takes for one is that share here,
    /// as a path from it is. A drive letter is this machine's only where its device is a disk's as Windows names one, or a
    /// directory of such a one's that another letter stands for (<see cref="DriveOf(string, Func{string, string})"/>); every
    /// other device is another machine's - a redirector's of any name, by the share it names where it names one, so a place
    /// is the same machine's whichever way it is spelt; and a device this tool cannot tell, by what it is called. A drive or
    /// a volume by a device's prefix is that device, by its root. A path from a root its text cannot place
    /// (<see cref="PlatformPaths.Root"/>) - any other device, even one through which a share can be reached - is its own whole
    /// spelling, so no other path is ever on the same machine as it.
    /// </remarks>
    /// <param name="path">The path, as it is spelt.</param>
    public static string? Machine(string path) => Machine(path, DosDeviceOf);

    /// <summary>
    /// <see cref="Machine(string)"/>, asking <paramref name="dosDevice"/> what a drive letter's device is linked to
    /// (<see cref="DosDeviceOf"/>), which a test stands in for, as no test maps a drive.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="dosDevice">What the device of a letter, given with its colon, is linked to; null where there is none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dosDevice"/> is null.</exception>
    public static string? Machine(string path, Func<string, string?> dosDevice)
    {
        ArgumentNullException.ThrowIfNull(dosDevice);

        // Linux: the kernel's file systems are a device's by their names alone.
        if (OperatingSystem.IsLinux() && Kernel.Any(place => path == place || path.StartsWith(place + "/", StringComparison.Ordinal)))
        {
            return Kernel.First(place => path == place || path.StartsWith(place + "/", StringComparison.Ordinal));
        }

        // Only Windows spells another machine, or a device, in a path.
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        // The root as every root is read (PlatformPaths.Root): a path from one its text cannot place - a device that is no
        // drive, share or volume - is its own, so nothing else is ever on the same machine as it, and it names nothing.
        var spelt = path.Replace('/', '\\');

        if (PlatformPaths.Root(spelt) is not { } root)
        {
            return spelt;
        }

        if (root.Length > 2 && root[0] == '\\')
        {
            // A share is spelled as the runtime spells the root of a path below it, with no separator at its end, whichever way
            // it is named - by its own two separators, or by a device's prefix and UNC in any case, as the one reader of a
            // device's prefix reads it (PlatformPaths.WindowsUndeviced); a drive or a volume by a device's prefix keeps its own.
            return !PlatformPaths.HasWindowsDevicePrefix(spelt) ? Path.TrimEndingDirectorySeparator(root)
                : PlatformPaths.WindowsUndeviced(spelt) is { } undeviced && PlatformPaths.NamesAShare(undeviced)
                    && PlatformPaths.Root(undeviced) is { } share
                    ? Path.TrimEndingDirectorySeparator(share)
                    : root;
        }

        if (root is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', ..])
        {
            var drive = DriveOf(root[..2], dosDevice);

            // A disk of this machine's is no machine's; every other device is another machine's, by the share it names where it names one.
            return drive.Disk ? null : drive.Share ?? drive.Device ?? root;
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/>, which isolated work can have spelt, is on another machine than
    /// <paramref name="directory"/>, or a device.
    /// </summary>
    private static bool IsElsewhere(string path, string directory)
        => PhaseIsolation.Current is not null && Machine(path) is { } machine && !string.Equals(machine, Machine(directory), StringComparison.OrdinalIgnoreCase);
}

/// <summary>What a drive letter stands for, as far as <see cref="SpeltPath.DriveOf(string, Func{string, string})"/> can tell.</summary>
/// <param name="Letter">The letter, with its colon.</param>
/// <param name="Device">What it is linked to, as Windows names it; null where nothing is.</param>
/// <param name="Disk">Whether it is a disk of this machine's, or a directory of one's that another letter stands for.</param>
/// <param name="Share">The share of another machine it is mapped to, where its device names one; null where it names none.</param>
internal readonly record struct DriveTold(string Letter, string? Device, bool Disk, string? Share);
