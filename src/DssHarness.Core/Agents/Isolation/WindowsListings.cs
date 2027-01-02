using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// What directories of the Windows machine's files list, in a WSL distribution, and what stands at the names looked at, kept
/// for the process until the directory is written: every leg asks the same few, and each ask waits on that machine. A drive
/// dates a folder whenever a name in it is made, removed or renamed, but for FAT, whose folders' dates tell nothing and which
/// keeps no links and denies no look: so the names of a mount no link was seen on are listed afresh each time, and what was
/// seen at one is kept, for a name there is a file or a directory, and is bound as either stands.
/// </summary>
/// <param name="fileSystem">Lists, and looks.</param>
internal sealed class WindowsListings(IFileSystem fileSystem)
{
    /// <summary>What was listed for one command line, or why it could not be, by the directory; null where this is no such asking.</summary>
    private readonly ConcurrentDictionary<string, Lazy<Listing>>? _once;

    private readonly WindowsListings? _behind;

    private WindowsListings(IFileSystem fileSystem, WindowsListings behind)
        : this(fileSystem) => (_once, _behind) = (new(StringComparer.Ordinal), behind);

    /// <summary>These, each directory asked of once however many places are in it: for one command line.</summary>
    public WindowsListings ForOneCommand() => new(fileSystem, this);

    /// <summary>Held while many names are looked at: how many looks wait at once is bounded for every command these serve together.</summary>
    private readonly Lock _looking = new();

    /// <summary>How many looks wait on that machine at once.</summary>
    private const int LooksAtOnce = 16;

    private readonly ConcurrentDictionary<string, Listing> _kept = new(StringComparer.Ordinal);

    /// <summary>The mounts a link was seen on, whose folders' dates tell what is made in them.</summary>
    private readonly ConcurrentDictionary<string, bool> _dating = new(StringComparer.Ordinal);

    /// <summary>What <paramref name="directory"/> lists now.</summary>
    /// <param name="directory">The directory.</param>
    /// <param name="mount">Where the mount it is on is mounted.</param>
    /// <exception cref="IOException">It could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public Listing Of(string directory, string mount)
    {
        if (_once is not null)
        {
            return _once.GetOrAdd(directory, _ => new Lazy<Listing>(() => _behind!.Of(directory, mount))).Value;
        }

        // Dated before it is listed: what changes between the two is met by the next ask.
        var written = fileSystem.DirectoryLastWriteTimeUtc(directory);
        var same = _kept.TryGetValue(directory, out var kept) && kept.Written == written;

        if (same && _dating.ContainsKey(mount))
        {
            return kept!;
        }

        var listing = new Listing(directory, mount, written, [.. fileSystem.EnumerateNames(directory).Distinct(StringComparer.Ordinal)]);

        if (same)
        {
            return listing with { Looks = kept!.Looks };
        }

        _kept[directory] = listing;

        return listing;
    }

    /// <summary>Looks at each of <paramref name="names"/> not looked at yet, several at once: as many for every command together as for one.</summary>
    /// <param name="names">The names, each of one listing.</param>
    public void Look(IEnumerable<(Listing Listing, string Name)> names)
    {
        var left = names.Where(one => !one.Listing.Looks.ContainsKey(one.Name)).ToList();

        if (left.Count <= LooksAtOnce)
        {
            left.ForEach(one => _ = Look(one.Listing, one.Name));
        }
        else
        {
            lock ((_behind ?? this)._looking)
            {
                // Each already looked at while another held it answers from what was seen.
                _ = OwnThreads.Each(left, one => Look(one.Listing, one.Name), CancellationToken.None, LooksAtOnce);
            }
        }
    }

    /// <summary>
    /// What stands at <paramref name="name"/>, and where it leads where it is a link this process may read; no kind where it may
    /// not be looked at, which is asked again each time, for no write of the directory says that it may be now.
    /// </summary>
    /// <param name="listing">The listing it is of.</param>
    /// <param name="name">The name.</param>
    public (PathKind? Kind, string? Target) Look(Listing listing, string name)
    {
        if (listing.Looks.TryGetValue(name, out var looked))
        {
            return looked;
        }

        var path = listing.PathOf(name);
        var kind = fileSystem.KindAtNameOrUnlooked(path);
        looked = (kind, kind == PathKind.Link ? TargetOf(path) : null);

        if (kind is not null)
        {
            listing.Looks[name] = looked;
        }

        if (kind == PathKind.Link)
        {
            _dating[listing.Mount] = true;
        }

        return looked;
    }

    /// <summary>Where the link at <paramref name="path"/> leads, as it names it; null where it cannot be read.</summary>
    private string? TargetOf(string path)
    {
        try
        {
            return fileSystem.SymbolicLinkTarget(path) is { Length: > 0 } target ? target : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>What a directory lists.</summary>
    /// <param name="Directory">The directory.</param>
    /// <param name="Mount">Where the mount it is on is mounted.</param>
    /// <param name="Written">When it was last written, as it was listed.</param>
    /// <param name="Names">Its names, each once.</param>
    internal sealed record Listing(string Directory, string Mount, DateTime Written, IReadOnlyList<string> Names)
    {
        /// <summary>None: a directory that is not listed.</summary>
        public static Listing None { get; } = new(string.Empty, string.Empty, default, []);

        /// <summary>What stands at each name looked at.</summary>
        internal ConcurrentDictionary<string, (PathKind? Kind, string? Target)> Looks { get; init; } = new(StringComparer.Ordinal);

        /// <summary>The path of <paramref name="name"/>.</summary>
        public string PathOf(string name) => $"{Directory.TrimEnd('/')}/{name}";
    }
}
