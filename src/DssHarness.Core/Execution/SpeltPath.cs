using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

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
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException or NotSupportedException)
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
    /// <param name="directory">
    /// The directory it is from, whole; null for the one this process is in, read only for a path that is not whole
    /// (<see cref="CurrentDirectory.From"/>).
    /// </param>
    /// <exception cref="ArgumentException">It can be no path.</exception>
    /// <exception cref="IOException">It is too long to be one, or is not whole and this process's directory cannot be read.</exception>
    public static string ByName(string path, string? directory = null)
        => directory is null ? ByNameFrom(path, static () => Environment.CurrentDirectory) : Named(path, directory);

    /// <summary><see cref="ByName"/> of <paramref name="path"/> from the directory <paramref name="here"/> reads, asked only where the path is not whole.</summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="here">Reads the directory this process is in.</param>
    internal static string ByNameFrom(string path, Func<string> here) => Named(path, CurrentDirectory.From(path, here)!);

    private static string Named(string path, string from)
    {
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
    /// walk tells what a link on Windows says from where it is from the root the link's path is below, and a search a path
    /// it looks for from where it starts: one from the root of no drive is from that directory's root, and a whole one from
    /// none.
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
        var names = path[root..].Split(PathContainment.Separators);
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
            => whole[root..].Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries);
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
    /// What the drive letter <paramref name="letter"/> stands for, as far as this tool can tell it by the device it is
    /// linked to (<see cref="IDriveLetters.DosDevice"/>): a disk of this machine's (<see cref="DriveTold.Disk"/>); a share of another
    /// machine's, which a redirector's device names as the LAN Manager's does (<see cref="DriveTold.Share"/>); or a directory
    /// another letter stands for by <c>subst</c>, judged again by this same rule - one of a mapped drive's is mapped to what
    /// that drive is, with the directory's folders below it (<see cref="DriveTold.Mapped"/>). Every other device - one that names no
    /// share, one this tool cannot tell, none at all - is neither, and is another machine's (<see cref="Machine"/>).
    /// </summary>
    /// <param name="letter">The letter, with its colon, as Windows spells the device.</param>
    /// <param name="windows">What Windows says of where a place is: the one owner of what a letter's device is linked to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="windows"/> is null.</exception>
    internal static DriveTold DriveOf(string letter, IDriveLetters windows) => DriveOf(letter, windows, []);

    /// <summary><see cref="DriveOf(string, IDriveLetters)"/>, each letter asked once: two that stand for each other are neither's.</summary>
    private static DriveTold DriveOf(string letter, IDriveLetters windows, HashSet<string> asked)
    {
        ArgumentNullException.ThrowIfNull(windows);

        var device = windows.DosDevice(letter);

        if (device is null)
        {
            return DriveTold.Unlinked(letter);
        }

        if (Disks.Any(disk => device.StartsWith(disk, StringComparison.OrdinalIgnoreCase)))
        {
            return DriveTold.OfDisk(letter, device);
        }

        // What a letter stands for by subst is linked as a path of a drive's behind the object manager's prefix, read as every
        // device prefix is (PlatformPaths.WindowsUndeviced).
        if (PlatformPaths.HasWindowsDevicePrefix(device)
            && PlatformPaths.WindowsUndeviced(device) is { } substituted
            && PlatformPaths.WindowsRoot(substituted) is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', ..] other
            && asked.Add(letter))
        {
            return DriveTold.Substituted(letter, device, DriveOf(other[..2], windows, asked), substituted[2..]);
        }

        // Past the device's own name, an element that starts with a semicolon is the letter's marker there, not a name: the
        // server, the share, and every folder below it the letter is mapped to (net use H: \\server\share\folder), the whole
        // of what the link stands for, for the object manager reads H:\x as the link's target followed by \x.
        string[] names = [.. device.Split('\\', StringSplitOptions.RemoveEmptyEntries).Skip(2).SkipWhile(name => name.StartsWith(';'))];

        return names.Length >= 2 ? DriveTold.MappedTo(letter, device, names[0], names[1], names[2..]) : DriveTold.OfOther(letter, device);
    }

    /// <summary>
    /// The place the drive letter <paramref name="letter"/> stands for, where it stands for one, as the device it is linked to
    /// tells it (<see cref="IDriveLetters.DosDevice"/>): the directory <c>subst</c> put it over - <c>\??\C:\Users\u</c> is
    /// <c>C:\Users\u</c> - read through what the letter that directory is spelt by stands for in turn, or the share Windows
    /// mapped it to with every folder below the share the mapping names, as <see cref="DriveOf(string, IDriveLetters)"/>
    /// reads one; always whole, joined by the one owner (<see cref="PlatformPaths.WindowsPlaceBelow"/>), so a directory
    /// that is a drive's root is <c>D:\</c>, never the letter and colon alone Windows reads as the directory current on
    /// it. Null for a disk of this machine's - whose places only the system tells, as it opens them, a letter defined
    /// onto a folder of one among them - for no device, for one this tool cannot tell, and for letters that stand for each other.
    /// </summary>
    /// <param name="letter">The letter, with its colon, as Windows spells the device.</param>
    /// <param name="windows">What Windows says of where a place is: the one owner of what a letter's device is linked to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="windows"/> is null.</exception>
    internal static string? StandsFor(string letter, IDriveLetters windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

        return StandsFor(letter, windows, []).Place;
    }

    /// <summary>
    /// <paramref name="path"/> spelt from the place its drive letter stands for (<see cref="StandsFor(string, IDriveLetters)"/>) -
    /// <c>S:\repo</c> as <c>D:\work\repo</c> where <c>subst</c> put <c>S:</c> over <c>D:\work</c>, or as a path of the share
    /// the letter is mapped to - so one place spelt by either is one; <see langword="null"/> where it is spelt from none, or
    /// its letter stands for no other place: a disk, another device of its own, or nothing at all.
    /// </summary>
    /// <param name="path">The path, whole.</param>
    /// <param name="windows">What Windows says of where a place is: the one owner of what a letter's device is linked to.</param>
    /// <exception cref="UntoldPathException">
    /// The letter stands for another place that cannot be told: one naming no drive or share, or letters that stand for each other.
    /// </exception>
    internal static string? FromWhatItsLetterStandsFor(string path, IDriveLetters windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

        if (!PlatformPaths.NamesADrive(path) || windows.DosDevice(path[..2]) is not { } device)
        {
            return null;
        }

        var (place, loops) = StandsFor(path[..2], windows, []);

        return place is not null ? PlatformPaths.WindowsPlaceBelow(place, [path[2..]])
            : loops ? throw new UntoldPathException(path, path[..2], "stands for a drive letter that stands for it in turn")
            : PlatformPaths.HasWindowsDevicePrefix(device) ? throw new UntoldPathException(path, path[..2], $"stands for '{device}', which names no drive and no share")
            : null;
    }

    /// <summary>
    /// <see cref="StandsFor(string, IDriveLetters)"/>, each letter asked once, and whether the letters it is read
    /// through come round to one asked already - so a letter standing for another that stands for it stands for nothing,
    /// and what one stands for never begins with a letter that stands for something.
    /// </summary>
    private static (string? Place, bool Loops) StandsFor(string letter, IDriveLetters windows, HashSet<string> asked)
    {
        if (!asked.Add(letter.ToUpperInvariant()))
        {
            return (null, true);
        }

        if (windows.DosDevice(letter) is not { } device)
        {
            return (null, false);
        }

        // What a letter stands for by subst is linked as a path behind the object manager's prefix, read as every device prefix
        // is (PlatformPaths.WindowsUndeviced); a path of another such letter's is read through what that one stands for.
        if (PlatformPaths.HasWindowsDevicePrefix(device))
        {
            if (PlatformPaths.WindowsUndeviced(device) is not { } substituted)
            {
                return (null, false);
            }

            if (!PlatformPaths.NamesADrive(substituted))
            {
                return (substituted, false);
            }

            var (further, loops) = StandsFor(substituted[..2], windows, asked);

            return loops ? (null, true) : (PlatformPaths.WindowsPlaceBelow(further ?? substituted[..2], [substituted[2..]]), false);
        }

        return (DriveOf(letter, windows) is { Disk: false, Mapped: { } mapped } ? mapped : null, false);
    }

    /// <summary>
    /// The first of <paramref name="places"/> that stands by a drive letter whose device is neither a disk of this machine's
    /// as Windows names one nor one that names a share (<see cref="DriveOf(string, IDriveLetters)"/>): while isolation
    /// is held, the place would be hidden as a path on another machine is, and the tool could not work over what is its own
    /// there. What the isolation refuses to be held over, by name (<see cref="IsolationNotHeldException"/>); null where none does.
    /// </summary>
    /// <param name="places">The places, each absolute as the file system names it.</param>
    /// <param name="windows">What Windows says of where a place is: the one owner of what a letter's device is linked to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="windows"/> is null.</exception>
    internal static (string Path, DriveTold Drive)? UntoldDrive(IEnumerable<string?> places, IWindowsPlaces windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

        foreach (var place in places)
        {
            if (place is not null
                && PlatformPaths.Root(place) is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', ..] root
                && DriveOf(root[..2], windows) is { Disk: false, Share: null } told)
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
    /// directory of such a one's that another letter stands for (<see cref="DriveOf(string, IDriveLetters)"/>); every
    /// other device is another machine's - a redirector's of any name, by the share it names where it names one, so a place
    /// is the same machine's whichever way it is spelt; and a device this tool cannot tell, by what it is called. A drive or
    /// a volume by a device's prefix is that device, by its root. A path from a root its text cannot place
    /// (<see cref="PlatformPaths.Root"/>) - any other device, even one through which a share can be reached - is its own whole
    /// spelling, so no other path is ever on the same machine as it.
    /// </remarks>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="windows">What Windows says of where a place is: the one owner of what a letter's device is linked to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="windows"/> is null.</exception>
    public static string? Machine(string path, IWindowsPlaces windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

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
            var drive = DriveOf(root[..2], windows);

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
        => PhaseIsolation.Held is { } held
            && Machine(path, held.Windows) is { } machine
            && !string.Equals(machine, Machine(directory, held.Windows), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="path"/>, a path as Windows spells one, read on any system - a backslash parting its names as Windows
    /// parts them - with each backslash written <c>/</c>: a process's program or command line as Windows gives it (one
    /// Linux or macOS gives read by <c>/</c> alone, <see cref="ForwardOn"/>), the place below a Windows directory a
    /// distribution mounts, a drive's or a share's path made a URL, a name Windows reads as a device's, a path an agent's
    /// settings write in Windows' way, a pattern a test runner on Windows reads, a resource's name as a build on Windows
    /// embedded it, a path of a tree either system spelt, a file CMake's files name, and what a build tool on Windows writes - make's makefiles and directories, a ninja manifest's
    /// paths as CMake writes them there. The one owner of that reading; a path of this system is
    /// <see cref="PathContainment.Forward"/>'s.
    /// </summary>
    /// <param name="path">The path, as Windows spells it.</param>
    internal static string WindowsForward(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Replace('\\', '/');
    }

    /// <summary>
    /// <paramref name="path"/>, a path as the system that gave it spells one, written with <c>/</c> between its names: one
    /// Windows gave (<paramref name="windows"/>) through <see cref="WindowsForward"/>, one Linux or macOS gave as it is,
    /// <c>/</c> alone parting its names there and a <c>\</c> a character of one - whichever system reads it, so a Windows
    /// machine's program is named by its last name on Linux too, and a Linux machine's <c>x\dotnet</c> is never
    /// <c>dotnet</c> on Windows.
    /// </summary>
    /// <param name="path">The path, as the system that gave it spells it.</param>
    /// <param name="windows">Whether that system is Windows.</param>
    internal static string ForwardOn(string path, bool windows) => windows ? WindowsForward(path) : path;

    /// <summary>
    /// The last name of <paramref name="path"/>, a path as the system that gave it spells one (<see cref="ForwardOn"/>):
    /// what follows its last separator there, the whole of it where it has none.
    /// </summary>
    /// <param name="path">The path, as the system that gave it spells it.</param>
    /// <param name="windows">Whether that system is Windows.</param>
    internal static string LastNameOn(string path, bool windows)
    {
        var forward = ForwardOn(path, windows);

        return forward[(forward.LastIndexOf('/') + 1)..];
    }
}

/// <summary>
/// What a drive letter stands for, as far as <see cref="SpeltPath.DriveOf(string, IDriveLetters)"/> can tell: made only
/// by the one way each kind is told - linked to nothing, a disk, a share mapped, any other device, a directory <c>subst</c>
/// put it over - so the share it is mapped to and what it is mapped to whole are told together, or neither is.
/// </summary>
internal sealed record DriveTold
{
    private DriveTold(string letter, string? device, bool disk, string? share, string? mapped)
    {
        Letter = letter;
        Device = device;
        Disk = disk;
        Share = share;
        Mapped = mapped;
    }

    /// <summary>The letter, with its colon.</summary>
    public string Letter { get; }

    /// <summary>What it is linked to, as Windows names it; null where nothing is.</summary>
    public string? Device { get; }

    /// <summary>Whether it is a disk of this machine's, or a directory of one's that another letter stands for.</summary>
    public bool Disk { get; }

    /// <summary>
    /// The share of another machine it is mapped to - its own, or the one of the drive whose directory <c>subst</c> put it
    /// over - spelled as the runtime spells a share's root, with no separator at its end; null where it is mapped to none.
    /// </summary>
    public string? Share { get; }

    /// <summary>
    /// What it is mapped to whole, where it is mapped to a share (<see cref="Share"/>): the share and every folder below it
    /// the mapping names (<c>\\server\share\folder</c>), then the folders of the directory <c>subst</c> put it over, which a
    /// path by the letter is read below, spelled as a share's path is, with no separator at its end; null where it is mapped
    /// to none.
    /// </summary>
    public string? Mapped { get; }

    /// <summary>A letter linked to nothing.</summary>
    /// <param name="letter">The letter, with its colon.</param>
    internal static DriveTold Unlinked(string letter) => new(letter, null, disk: false, share: null, mapped: null);

    /// <summary>A letter of a disk of this machine's.</summary>
    /// <param name="letter">The letter, with its colon.</param>
    /// <param name="device">The disk's device, as Windows names it.</param>
    internal static DriveTold OfDisk(string letter, string device) => new(letter, device, disk: true, share: null, mapped: null);

    /// <summary>A letter linked to a device that is no disk of this machine's and names no share.</summary>
    /// <param name="letter">The letter, with its colon.</param>
    /// <param name="device">The device, as Windows names it.</param>
    internal static DriveTold OfOther(string letter, string device) => new(letter, device, disk: false, share: null, mapped: null);

    /// <summary>A letter mapped to <paramref name="server"/>'s <paramref name="share"/>, and every folder below it the mapping names.</summary>
    /// <param name="letter">The letter, with its colon.</param>
    /// <param name="device">The redirector's device, as Windows names it.</param>
    /// <param name="server">The machine the share is on.</param>
    /// <param name="share">The share's name.</param>
    /// <param name="below">The folders below the share the mapping names, outermost first.</param>
    internal static DriveTold MappedTo(string letter, string device, string server, string share, IEnumerable<string> below)
    {
        var root = $@"\\{server}\{share}";

        return new(letter, device, disk: false, root, PlatformPaths.WindowsPlaceBelow(root, below));
    }

    /// <summary>
    /// A letter <c>subst</c> put over the directory <paramref name="below"/> of the drive <paramref name="onto"/>: a disk's,
    /// mapped to a share, or neither, as that drive is - and mapped to what that drive is, with the directory's folders below it.
    /// </summary>
    /// <param name="letter">The letter, with its colon.</param>
    /// <param name="device">What it is linked to, as Windows names it.</param>
    /// <param name="onto">What the letter the directory is spelt by stands for.</param>
    /// <param name="below">The directory, past that letter and its colon.</param>
    internal static DriveTold Substituted(string letter, string device, DriveTold onto, string below)
        => new(letter, device, onto.Disk, onto.Share, onto.Mapped is { } mapped ? PlatformPaths.WindowsPlaceBelow(mapped, [below]) : null);
}
