namespace DssHarness.Core.Platform;

/// <summary>
/// What Windows says of where a place of this machine really is, which no path's text tells: what a drive letter's device
/// is linked to, the volume a path is on and every place that volume is mounted at, the long and the short name a directory
/// keeps for each entry, the folder a share this machine serves holds, and whether a server's name is this machine. The one seam every such question
/// goes through, so a test stands a double in for the system; on every other system each answers that it knows nothing.
/// </summary>
public interface IWindowsPlaces : IDriveLetters
{
    /// <summary>
    /// The place <paramref name="path"/> is reached through - the root of its volume, or the folder that volume is mounted at,
    /// which a path is read through on its way (<c>GetVolumePathNameW</c>) - and every place that volume is mounted at, its
    /// drive letters' roots and its NTFS folder mount points alike (<c>GetVolumePathNamesForVolumeNameW</c>), each with a
    /// backslash at its end. <see langword="null"/> where the system cannot say, and on another system.
    /// </summary>
    /// <param name="path">A whole path.</param>
    WindowsVolume? VolumeOf(string path);

    /// <summary>
    /// The names of the entry <paramref name="path"/>'s last name names, as the directory above it keeps them - its long
    /// name, and its short 8.3 one where it has one of its own - asked of that directory alone, so nothing of the entry
    /// itself is opened (<c>FindFirstFileW</c>, whose search "includes the long and short file names", the long one in
    /// <c>WIN32_FIND_DATAW.cFileName</c> and the 8.3 one in <c>cAlternateFileName</c>, which is empty where the file has no
    /// long name; a link's own names, never its target's). Nothing where nothing is there by that name - none found, a
    /// directory on the way missing, or a name holding a character no file's name holds; why where the system cannot say,
    /// and on another system, which keeps no short name beside a long one.
    /// </summary>
    /// <param name="path">A whole path of a drive's or a share's, one name at least below its root, no separator at its end.</param>
    NamesTold NamesOf(string path);

    /// <summary>
    /// The folder of this machine the share <paramref name="share"/> it serves holds (<c>NetShareGetInfo</c>, level 2), or why
    /// that cannot be told: no share of that name, the system refusing to say, or another system.
    /// </summary>
    /// <param name="share">The share's name.</param>
    WindowsTold SharedFolder(string share);

    /// <summary>
    /// Whether <paramref name="server"/>, as a share's path names its server, is this machine: by one of its own names or
    /// addresses, no resolver asked; or why that cannot be told.
    /// </summary>
    /// <param name="server">The server, by a name or an address.</param>
    ServerTold Server(string server);
}

/// <summary>
/// What each drive letter of a Windows machine is linked to: this machine's, as its own Windows says
/// (<see cref="IWindowsPlaces"/>), or, on a WSL distribution, those of the Windows machine it runs on, as that machine told
/// them (<see cref="Hosts.WindowsHostTold.Letters"/>) - read by one rule whichever system asks
/// (<see cref="Execution.SpeltPath"/>).
/// </summary>
public interface IDriveLetters
{
    /// <summary>
    /// What the DOS device <paramref name="letter"/> - a letter with its colon - is linked to in the object namespace, as
    /// Windows names it (<c>QueryDosDeviceW</c>): a volume's, a directory <c>subst</c> put the letter over, or a redirector's
    /// for a letter mapped to a share. <see langword="null"/> where there is none, and on a system that keeps no letters.
    /// </summary>
    /// <param name="letter">The letter, with its colon.</param>
    string? DosDevice(string letter);
}

/// <summary>The volume a path is on, as <see cref="IWindowsPlaces.VolumeOf"/> tells it.</summary>
/// <param name="MountPoint">The place the path is reached through: its volume's root, or the folder it is mounted at.</param>
/// <param name="MountPoints">Every place the volume is mounted at, that one among them.</param>
public sealed record WindowsVolume(string MountPoint, IReadOnlyList<string> MountPoints);

/// <summary>A place Windows told, or why it could not: exactly one of the two.</summary>
public sealed record WindowsTold
{
    private WindowsTold(string? place, string? why)
    {
        Place = place;
        Why = why;
    }

    /// <summary>The place told; <see langword="null"/> where it could not be.</summary>
    public string? Place { get; }

    /// <summary>Why the place could not be told; <see langword="null"/> where it was.</summary>
    public string? Why { get; }

    /// <summary>The place <paramref name="place"/>, told.</summary>
    /// <param name="place">The place.</param>
    public static WindowsTold Of(string place)
    {
        ArgumentException.ThrowIfNullOrEmpty(place);

        return new WindowsTold(place, null);
    }

    /// <summary>No place, for <paramref name="why"/>.</summary>
    /// <param name="why">Why none could be told.</param>
    public static WindowsTold Not(string why)
    {
        ArgumentException.ThrowIfNullOrEmpty(why);

        return new WindowsTold(null, why);
    }
}

/// <summary>
/// The names an entry of a directory has, as <see cref="IWindowsPlaces.NamesOf"/> tells them: its long name and its short one
/// of its own where it has one; nothing, where nothing is there by the name asked; or why the system cannot say.
/// </summary>
public sealed record NamesTold
{
    private NamesTold(string? longName, string? shortName, string? why)
    {
        Long = longName;
        Short = shortName;
        Why = why;
    }

    /// <summary>Nothing is there by the name asked.</summary>
    public static NamesTold Nothing { get; } = new(null, null, null);

    /// <summary>The entry's long name; <see langword="null"/> where nothing is there, or its names could not be told.</summary>
    public string? Long { get; }

    /// <summary>
    /// The entry's short 8.3 name of its own; <see langword="null"/> where it has none - none kept, or one that is its long
    /// name in another letter case, which opens nothing the long one does not.
    /// </summary>
    public string? Short { get; }

    /// <summary>Why the names could not be told; <see langword="null"/> where they were, or nothing is there.</summary>
    public string? Why { get; }

    /// <summary>The names <paramref name="longName"/> and <paramref name="shortName"/>, told.</summary>
    /// <param name="longName">The long name.</param>
    /// <param name="shortName">The short name the system keeps; empty or null where it keeps none.</param>
    public static NamesTold Of(string longName, string? shortName)
    {
        ArgumentException.ThrowIfNullOrEmpty(longName);

        return new NamesTold(longName, string.IsNullOrEmpty(shortName) || string.Equals(shortName, longName, StringComparison.OrdinalIgnoreCase) ? null : shortName, null);
    }

    /// <summary>No names, for <paramref name="why"/>.</summary>
    /// <param name="why">Why none could be told.</param>
    public static NamesTold Not(string why)
    {
        ArgumentException.ThrowIfNullOrEmpty(why);

        return new NamesTold(null, null, why);
    }
}
