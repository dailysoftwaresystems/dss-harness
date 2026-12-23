using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Sync;

/// <summary>
/// The volumes mounted in a tree that the walk of it for the copies hosts keep passed over
/// (<see cref="LocalSyncTransport.HostCopiesInOff"/>), and which of them a path of the tree lies on: held as a tree of their
/// names, compared as this platform compares a path's, so asking is one walk along the path's own names however many volumes
/// are mounted.
/// </summary>
public sealed class MountsPassed
{
    /// <summary>None passed over.</summary>
    public static MountsPassed None { get; } = new([], StringComparer.Ordinal);

    private readonly Node _top = new();

    /// <summary>Holds <paramref name="mounts"/>.</summary>
    /// <param name="mounts">The directory, or the link, each volume is mounted at, relative to the tree.</param>
    /// <param name="names">How this platform compares the names of a path.</param>
    public MountsPassed(IEnumerable<string> mounts, StringComparer names)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(names);

        Mounts = [.. mounts.Select(PathContainment.Forward).Order(StringComparer.Ordinal)];

        foreach (var mount in Mounts)
        {
            var at = _top;

            foreach (var part in KeyedPlaces<string>.Parts(mount))
            {
                at = at.Made(mount[part], names);
            }

            at.Mount ??= mount;
        }
    }

    /// <summary>Where each volume is mounted, relative to the tree, in the order of their paths.</summary>
    public IReadOnlyList<string> Mounts { get; }

    /// <summary>Where the volume <paramref name="path"/> lies on is mounted, or the mount it is; null where it lies on none of them.</summary>
    /// <param name="path">A path of the tree, relative to it.</param>
    public string? Holding(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (Mounts.Count == 0)
        {
            return null;
        }

        var at = _top;

        foreach (var part in KeyedPlaces<string>.Parts(path))
        {
            if (at.Named(path[part]) is not { } below)
            {
                return null;
            }

            if (below.Mount is { } mount)
            {
                return mount;
            }

            at = below;
        }

        return null;
    }

    /// <summary>One name on the way to a mount: the names below it, and the mount it is where it is one.</summary>
    private sealed class Node
    {
        private Dictionary<string, Node>? _below;

        /// <summary>The mount this is, or null.</summary>
        public string? Mount { get; set; }

        /// <summary>The name <paramref name="name"/> below this one, made where it is not there.</summary>
        public Node Made(string name, StringComparer names)
        {
            _below ??= new Dictionary<string, Node>(names);

            if (!_below.TryGetValue(name, out var below))
            {
                _below[name] = below = new Node();
            }

            return below;
        }

        /// <summary>The name <paramref name="name"/> below this one, or null.</summary>
        public Node? Named(string name) => _below?.GetValueOrDefault(name);
    }
}
