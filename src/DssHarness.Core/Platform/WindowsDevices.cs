namespace DssHarness.Core.Platform;

/// <summary>
/// The paths of this Windows machine's files as a person spells them, told from the names the system itself keeps them by,
/// which begin with a device: <c>\Device\HarddiskVolume3\tools\a.exe</c> is <c>C:\tools\a.exe</c> where <c>C:</c> is that
/// volume's letter. A volume with no letter is told by the folder it is mounted at, and one mounted nowhere by its own
/// name (<c>\\?\Volume{...}\</c>); a file of a share by the share's path.
/// </summary>
/// <remarks>
/// What each device is mounted as is asked once, as the first name is told - the letters first, the volumes only for a
/// device no letter is linked to - of the system's own names alone, which opens no file and reaches no share. Held for one
/// reading of the process table, never longer: a letter may be given to another device.
/// </remarks>
/// <param name="letters">What each drive letter is linked to.</param>
/// <param name="drives">The letters this machine has, each with its colon.</param>
/// <param name="volumes">Every volume's device, with the place it is mounted at, a backslash at its end or none.</param>
internal sealed class WindowsDevices(IDriveLetters letters, Func<IEnumerable<string>> drives, Func<IEnumerable<(string Device, string Place)>> volumes)
{
    /// <summary>What the name of every device begins with.</summary>
    private const string Devices = @"\Device\";

    /// <summary>The device every share is reached through, whichever redirector serves it: its server and share follow.</summary>
    private const string Shares = Devices + @"Mup\";

    private readonly Lazy<Dictionary<string, string>> _letters = new(() => First(drives().Select(drive => (Device: letters.DosDevice(drive), Place: drive))));
    private readonly Lazy<Dictionary<string, string>> _volumes = new(() => First(volumes().Select(volume => ((string?)volume.Device, volume.Place))));

    /// <summary>The devices of this machine.</summary>
    public static WindowsDevices ThisMachines()
        => new(new WindowsPlaces(), () => Environment.GetLogicalDrives().Select(drive => drive[..2]), WindowsPlaces.Volumes);

    /// <summary>
    /// The path of the file the system names <paramref name="name"/>; <see langword="null"/> where its device is none this
    /// machine has a place for, which is never guessed.
    /// </summary>
    /// <param name="name">The file's name as the system keeps it, its device first.</param>
    public string? PathOf(string name)
    {
        if (name.StartsWith(Shares, StringComparison.OrdinalIgnoreCase))
        {
            // An element that starts with a semicolon is a letter's marker there, not a name.
            string[] names = [.. name[Shares.Length..].Split('\\').SkipWhile(element => element.StartsWith(';'))];

            return names.Length > 2 ? @"\\" + string.Join('\\', names) : null;
        }

        return name.StartsWith(Devices, StringComparison.OrdinalIgnoreCase) ? Below(name, _letters.Value) ?? Below(name, _volumes.Value) : null;
    }

    /// <summary>
    /// <paramref name="name"/> below the place its device has in <paramref name="places"/> - the shortest device it begins
    /// with, at whole names, so a volume's before a folder's of it, and <c>HarddiskVolume3</c> never for <c>HarddiskVolume30</c>.
    /// </summary>
    private static string? Below(string name, Dictionary<string, string> places)
    {
        for (var end = name.IndexOf('\\', Devices.Length); end >= 0; end = name.IndexOf('\\', end + 1))
        {
            if (places.TryGetValue(name[..end], out var place))
            {
                return place.TrimEnd('\\') + name[end..];
            }
        }

        return null;
    }

    /// <summary>Each device with the first place it has.</summary>
    private static Dictionary<string, string> First(IEnumerable<(string? Device, string Place)> places)
    {
        var first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (device, place) in places)
        {
            if (device is not null)
            {
                _ = first.TryAdd(device, place);
            }
        }

        return first;
    }
}
