using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Hosts;

/// <summary>
/// Where a place a request to this host names lies here - absolute, or from the home directory as host configuration
/// writes a path - and the room it is in: the one reading of either that an agent serving the request, the held runs it
/// keeps, and a sync served on this host's copy (<see cref="Sync.LocalSyncTransport"/>,
/// <see cref="Application.Hosting.SyncServeHandler"/>) go by, so a sync and the run after it look in one place.
/// </summary>
/// <param name="fileSystem">Measures the room.</param>
/// <param name="platform">This host, whose home a place from the home directory is under.</param>
public sealed class HostPlaces(IFileSystem fileSystem, IHostPlatform platform)
{
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly IHostPlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));

    /// <summary>
    /// <paramref name="asked"/> as this host reads it: <c>~</c> its home directory, a path from <c>~/</c> under it, and any
    /// other path as it is - as is every path where this host names no home directory, never read below whatever directory is
    /// current.
    /// </summary>
    /// <param name="asked">The place as the request names it.</param>
    public string Of(string asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        if ((asked != "~" && !PlatformPaths.IsHomeRelative(asked)) || _platform.HomeDirectory is not { Length: > 0 } home)
        {
            return asked;
        }

        return asked == "~" ? home : Path.GetFullPath(Path.Combine(home, asked[2..]));
    }

    /// <summary>
    /// The room <paramref name="asked"/> is in: the filesystem it is on, as its room is measured (<see cref="DiskSpace.Measure"/>)
    /// - the nearest directory of it there is, followed through links. <see langword="null"/> where no place is named, or
    /// its room could not be measured: a room nothing is known of is the same as none.
    /// </summary>
    /// <param name="asked">The place as the request names it - a leg's build directory - or <see langword="null"/>.</param>
    public string? RoomOf(string? asked)
        => asked is { Length: > 0 } ? DiskSpace.Measure(_fileSystem, Of(asked)).Space?.Filesystem : null;
}
