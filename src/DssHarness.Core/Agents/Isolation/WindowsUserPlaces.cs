using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The places the user of the Windows machine a WSL distribution runs on keeps credentials in, as the distribution reaches
/// them through its mounts of that machine's files: the one list's (<see cref="UserCredentials.Of"/>), read as Windows
/// declares it in that user's profile, and its Claude Code directory. The distribution's own user is another, with places of
/// their own (<see cref="HiddenGroundReader"/>), so without these an agent's work reads the Windows user's under
/// <c>/mnt/c</c>.
/// </summary>
/// <remarks>
/// Whose profile it is that machine tells (<see cref="IWindowsHost"/>), asked once for the process. Where it cannot be asked,
/// or names one no mount here reaches or this user may not list, every profile below <c>Users</c> on each drive mounted whole that this user may list is taken. A place one of that user's
/// own variables moves there is not known here, and is not among them; nor is GnuPG's directory where that user's registry names
/// another. Where no mount says what it mounts, no place is known, which is said (<see cref="WindowsUserGround.Untold"/>).
/// </remarks>
/// <param name="fileSystem">Reads the table of mounts and lists the profiles.</param>
/// <param name="platform">This system.</param>
/// <param name="windows">What the Windows machine tells of itself.</param>
/// <param name="signIns">Finds the credential slots of that user's own checkouts; none where left out.</param>
public sealed class WindowsUserPlaces(IFileSystem fileSystem, IHostPlatform platform, IWindowsHost windows, KeptSignIns? signIns = null)
{
    /// <summary>The directory Windows keeps every user's profile in, on the drive it is installed on.</summary>
    private const string Users = "Users";

    /// <summary>
    /// The places, each by every path a mount here reaches it at, whether or not one is there; none on a system that is no
    /// WSL distribution, or one that mounts nothing of that machine's.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.hiddenPlaces</c> adds places, read there as Windows reads them.</param>
    /// <param name="cancellationToken">Stops the ask of that machine.</param>
    public async Task<WindowsUserGround> OfAsync(HarnessConfig config, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (platform.Current != PlatformId.Linux)
        {
            return WindowsUserGround.None;
        }

        var (mounts, unlisted) = WindowsDriveMounts.Listed(fileSystem);
        var table = mounts is null ? null : WindowsMountTable.Read(mounts);

        if (!WslKernel.Says(platform.Current, fileSystem, table))
        {
            return WindowsUserGround.None;
        }

        if (table is null)
        {
            return new WindowsUserGround([], unlisted);
        }

        if (table is { Mounts.Count: 0, Untold: null })
        {
            return WindowsUserGround.None;
        }

        var told = await windows.TellAsync(cancellationToken).ConfigureAwait(false);
        var (homes, roaming, unfound) = Homes(table, told);
        var slots = await SlotsAsync(table, homes, cancellationToken).ConfigureAwait(false);
        var places = homes
            .SelectMany(home => In(config, home, roaming))
            .OfType<HiddenPlace>()
            .SelectMany(place => table.PathsOf(place.Path).Select(path => new HiddenPlace(path, place.Directory)
            {
                Readable = [.. place.Readable.Select(file => $"{path}/{SpeltPath.WindowsForward(file[(place.Path.Length + 1)..])}")],
            }))
            .Concat(slots)
            .DistinctBy(place => place.Path, StringComparer.Ordinal)
            .ToList();

        return new WindowsUserGround(places, table.Untold ?? unfound) { Told = told };
    }

    /// <summary>
    /// The Claude Code directories that user's checkouts sign in from, as this tool's record in the profile names them, and the credential slots of those checkouts: near the profile and each drive's root, and wherever a record of this tool's in the profile names one, each by every path
    /// a mount here reaches it at.
    /// </summary>
    private async Task<IEnumerable<HiddenPlace>> SlotsAsync(WindowsMountTable table, IReadOnlyList<string> homes, CancellationToken cancellationToken)
    {
        if (signIns is null)
        {
            return [];
        }

        var drives = Enumerable.Range('A', 26).Select(letter => table.Drive($@"{(char)letter}:\")).OfType<string>();

        var found = await signIns.SlotsNearAsync(
                [.. drives, .. homes.SelectMany(table.PathsOf)],
                [.. homes.Select(home => PlatformPaths.Joined(windows: true, home, ["AppData", "Local", ToolPackage.Command])).SelectMany(table.PathsOf)],
                table.PathsOf,
                cancellationToken).ConfigureAwait(false);

        return found
            .SelectMany(
                place => table.PlaceOf(place.Path) is { } there ? table.PathsOf(there).Append(place.Path) : [place.Path],
                (place, path) => place with { Path = path });
    }

    /// <summary>The one list's places in the profile <paramref name="home"/>, as Windows declares them with no variable set, its Claude Code directory and this tool's folder for sign-ins.</summary>
    private static IEnumerable<ReadPlace> In(HarnessConfig config, string home, string? roaming)
    {
        const string Claude = ".claude";
        var namer = PlaceNamer.Home(windows: true);

        return
        [
            .. UserCredentials.Of(config, home, PlatformId.Windows, static _ => null, new SystemKept(roaming)),
            UserCredentials.PlaceOf(home, [Claude], namer, HiddenGroundReader.Holds, directory: true, readable: [], windows: true),
            UserCredentials.PlaceOf(home, [IsolationHidden.ClaudeFileName], namer, HiddenGroundReader.Holds, directory: false, readable: [], windows: true),
            UserCredentials.PlaceOf(home, ["AppData", "Local", ToolPackage.Command, UserState.SignInsDirectoryName], namer, "this tool's sign-ins", directory: true, readable: [], windows: true),
        ];
    }

    /// <summary>
    /// The profiles, as Windows names them, with the roaming folder that machine told for its one: the one it told, else every
    /// one listed; and why one drive's could not be listed.
    /// </summary>
    private (IReadOnlyList<string> Homes, string? Roaming, string? Unfound) Homes(WindowsMountTable table, WindowsHostTold told)
    {
        if (told.Profile is { } profile && table.PathsOf(profile).Any(MayList))
        {
            return ([profile], told.RoamingApplicationData, null);
        }

        var homes = new List<string>();
        string? unfound = null;

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            if (table.Drive($@"{letter}:\") is not { } mount)
            {
                continue;
            }

            var users = $"{mount.TrimEnd('/')}/{Users}";

            try
            {
                homes.AddRange(fileSystem.EnumerateDirectories(users).Where(MayList).Select(home => $@"{letter}:\{Users}\{home[(home.LastIndexOf('/') + 1)..]}"));
            }
            catch (DirectoryNotFoundException)
            {
                // Windows is not installed on that drive.
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                unfound ??= $"the profiles in '{users}' could not be listed: {ex.Message.TrimEnd('.')}";
            }
        }

        return (homes, null, unfound);
    }

    /// <summary>Whether this user may list <paramref name="home"/>: the work, run as the same user, reads nothing of one they may not.</summary>
    private bool MayList(string home)
    {
        try
        {
            _ = fileSystem.EnumerateDirectories(home).Any();
            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }
}

/// <summary>
/// The places the Windows machine's user keeps credentials in, as a WSL distribution reaches them (<see cref="WindowsUserPlaces"/>).
/// Kept from every action of an agent's file tools; hidden from the agents' work where the mounts let them be, and said where
/// they do not, never a reason to refuse it.
/// </summary>
/// <param name="Places">Each place by each path that reaches it, whether or not it is there.</param>
/// <param name="Untold">Why there may be more of them than are named, or why none can be; null where every one is.</param>
public sealed record WindowsUserGround(IReadOnlyList<HiddenPlace> Places, string? Untold)
{
    /// <summary>What that machine told of itself, its drive letters among it; null where it was not asked.</summary>
    public WindowsHostTold? Told { get; init; }

    /// <summary>None: this system is no WSL distribution, or reaches nothing of that machine's.</summary>
    public static WindowsUserGround None { get; } = new([], null);
}
