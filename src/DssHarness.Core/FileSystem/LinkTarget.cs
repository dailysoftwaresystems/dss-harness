namespace DssHarness.Core.FileSystem;

/// <summary>What a link says it leads to (<see cref="LinkPaths.TargetOf"/>).</summary>
/// <param name="Path">Where it leads: from the directory the link is in, where that is relative.</param>
/// <param name="Kind">What <paramref name="Path"/> is.</param>
internal sealed record LinkTarget(string Path, LinkTargetKind Kind)
{
    /// <summary>
    /// Whether the link is a junction - a directory a volume is mounted on, which Windows keeps as a reparse point of its own tag
    /// (<see cref="WindowsLinks.MountPointTag"/>) - which no commit holds: never a symbolic link, and never off Windows.
    /// </summary>
    public bool Junction { get; init; }
}

/// <summary>What kind of path a link leads to, as the system that keeps the link says it and never as the path reads.</summary>
internal enum LinkTargetKind
{
    /// <summary>A path from the directory the link is in - on Windows, from the root of the drive that is on where it says so.</summary>
    Relative,

    /// <summary>A whole path: on Windows, on a drive or a share.</summary>
    Whole,

    /// <summary>A volume by its number, as Windows mounts one on a directory: no path that can be followed, but one Windows names.</summary>
    MountedVolume,

    /// <summary>What no path says that this tool can follow, such as a device.</summary>
    NoPlace,
}
