using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The hidden places (<see cref="IsolationHidden.Places"/>), for many paths that something isolated work wrote names: each
/// place is told once, by every name a path in it can have. Where a path leads is walked a name at a time by handles, and
/// each step asked whether it is in one before the system is asked anything of what is there (<see cref="Reach"/>); what
/// the walk holds where it ends is what is then asked of.
/// </summary>
/// <param name="fileSystem">Resolves and names each place, and holds the root of each path walked.</param>
/// <param name="hidden">The hidden places.</param>
/// <param name="own">
/// Places that are the isolation's own, as its trees are: a path on another machine, by a name that says which, leads
/// nowhere unless one of them is there too, as asking a machine for one hands it who asks.
/// </param>
/// <param name="dosDevice">
/// What a drive letter's device is linked to (<see cref="SpeltPath.DosDeviceOf"/>): the system's own where left out, or what
/// a test stands in for it, as no test maps a drive.
/// </param>
public sealed class HiddenPlaces(IFileSystem fileSystem, IReadOnlyList<IsolatedPath> hidden, IReadOnlyList<string>? own = null, Func<string, string?>? dosDevice = null)
{
    /// <summary>What macOS names its data volume by: what is in it is named without it too, as a home directory is.</summary>
    private const string DataVolume = "/System/Volumes/Data";

    /// <summary>What macOS names any file by, with its volume's number and its own, which say nothing of where it is.</summary>
    private const string ByNumber = "/.vol/";

    /// <summary>Each place by each name it has, compared whatever the letter case.</summary>
    private readonly Lazy<IReadOnlyDictionary<string, string>> _spelt = new(() =>
    {
        var spelt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var place in hidden)
        {
            foreach (var name in Spellings(fileSystem, place))
            {
                spelt.TryAdd(Compared(name), place.Path);
            }
        }

        return spelt;
    });

    /// <summary>The other machines' shares that the isolation's own places are on, by whichever name: a share's own, or a letter Windows mapped it to.</summary>
    private readonly IReadOnlySet<string> _shares = (own ?? []).Select(place => SpeltPath.Machine(place, dosDevice ?? SpeltPath.DosDeviceOf)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The hidden place <paramref name="opened"/> lies in, as the system names it or as it is spelt, the innermost where one
    /// is in another; null where none. Each is compared whatever the letter case, as a link that leads into one is followed
    /// to it under any spelling the system takes.
    /// </summary>
    /// <param name="opened">A path with no link on the way.</param>
    public string? Holding(string opened)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(opened);

        for (var way = _spelt.Value.Count > 0 ? Compared(opened) : null; way is not null; way = PlatformPaths.DirectoryAbove(way))
        {
            if (_spelt.Value.TryGetValue(way, out var place))
            {
                return place;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a hidden place is below <paramref name="directory"/>: by its name, and, for one on macOS's data volume, by the
    /// name that volume gives it too, which <c>/System/Volumes</c> and <c>/System</c> hold.
    /// </summary>
    /// <param name="directory">A directory, as the system names it.</param>
    public bool AnyBelow(string directory)
    {
        var above = Compared(directory);

        return _spelt.Value.Keys.Any(place => PathContainment.IsBelow(above, place, StringComparison.OrdinalIgnoreCase)
            || (place.StartsWith('/') && PathContainment.IsBelow(above, DataVolume + place, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Where <paramref name="path"/> leads, held, and whether that is in a hidden place, or beyond one that the way leads
    /// through: then as it is spelt from there on, which is what is said of a path where nothing is, so nobody learns from it
    /// whether something is. Walked afresh each time it is asked, by handles, nothing kept from one time to the next: what
    /// isolated work leaves running, and the work of another leg, can put a link on the way at any moment, and no moment is
    /// told when none can. What is asked of what is there is asked of what the walk holds, never of the path again.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <param name="telling">Told each link the walk follows, and where it leads (<see cref="HeldLinkWalk.To"/>); none where nobody asks.</param>
    /// <exception cref="IOException">A link on the way could not be read or followed, or they lead round to each other.</exception>
    internal HeldReach Reach(string path, bool itself, Action<string, string>? telling = null) => new Walk(this, fileSystem).To(path, itself, telling);

    /// <summary>
    /// Where the entry <paramref name="name"/> of <paramref name="directory"/> leads, held - a directory already held and
    /// judged, as a list of it holds it, which this borrows.
    /// </summary>
    /// <param name="directory">The directory, held.</param>
    /// <param name="path">Its path, as it was reached.</param>
    /// <param name="named">Its path, as the system names it.</param>
    /// <param name="name">One name in it.</param>
    /// <exception cref="IOException">A link on the way could not be read or followed, or they lead round to each other.</exception>
    internal HeldReach ReachFrom(HeldDirectory directory, string path, string named, string name) => new Walk(this, fileSystem).From(directory, path, named, name);

    /// <summary>Where <paramref name="path"/> leads, and whether that is hidden (<see cref="Reach"/>), nothing of it held.</summary>
    /// <param name="path">A path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <exception cref="IOException">A link on the way could not be read or followed, or they lead round to each other.</exception>
    internal (string Path, bool Hidden) Of(string path, bool itself)
    {
        using var reach = Reach(path, itself);

        return (reach.Path, reach.Hidden);
    }

    /// <summary>
    /// Whether <paramref name="spelt"/> says another machine, or a device, that none of the isolation's own places is on: by
    /// a share's name, by a device's, or by a drive letter Windows mapped to a share.
    /// </summary>
    private bool IsElsewhere(string spelt) => SpeltPath.Machine(spelt, dosDevice ?? SpeltPath.DosDeviceOf) is { } machine && !_shares.Contains(machine);

    /// <summary>
    /// Whether a hidden place is a file in the directory the system names <paramref name="directory"/>: a file beside it is
    /// told by the name the system gives it, which a short name or another spelling of that one can stand for.
    /// </summary>
    private bool IsBeside(string directory)
        => _spelt.Value.Keys.Any(place => Path.GetDirectoryName(place) is { } holder && string.Equals(holder, Compared(directory), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether <paramref name="step"/> names something by no place of its own: a stream of a file, a file by its number, or
    /// whatever is from a root its text cannot place (<see cref="PlatformPaths.Root"/>).
    /// </summary>
    private static bool IsByNoPlace(string step)
        => PlatformPaths.Root(step) is not { } root
            || (root != "/" && step.IndexOf(':', root.Length) >= 0)
            || step.StartsWith(ByNumber, StringComparison.Ordinal);

    /// <summary>The walk of the links along a path, by handles, as far as a hidden place.</summary>
    private sealed class Walk(HiddenPlaces places, IFileSystem fileSystem) : HeldLinkWalk
    {
        protected override HeldDirectory HoldRoot(string root) => fileSystem.Hold(root, root, make: false);

        protected override bool IsElsewhere(string spelt) => places.IsElsewhere(spelt);

        protected override string Whole(string spelt, string? directory) => SpeltPath.ByName(spelt, directory);

        /// <remarks>
        /// So is one whose name the system takes for another where it is the last of a path it is asked for, as Windows takes a
        /// space or every dot off the end of one, and a device's name for that device where it does so, before Windows 11 with
        /// any extension, though it keeps a space and more than one dot on a name before another, as a whole path has them:
        /// the step would be judged by one entry and asked of by another, which can be a link that nothing judged - to another
        /// machine, or a device. Told by the one rule of such a name (<see cref="SpeltPath.TakesForAnother(string)"/>), which
        /// makes it whole and keeps each name as it is spelt. And so is a step on another machine or a device by its own whole
        /// path (<see cref="IsElsewhere"/>): on Linux a link that
        /// leads by <c>..</c> or by a whole path into <c>/proc</c> - another process's environment, this tool's own - is
        /// followed nowhere, step by step.
        /// </remarks>
        protected override bool Hides(string step, string named)
            => SpeltPath.TakesForAnother(step) || IsByNoPlace(step) || places.IsElsewhere(step) || places.Holding(named) is not null;

        protected override bool Holds(string named) => places.Holding(named) is not null;

        protected override bool NamedBeside(string directory) => places.IsBeside(directory);
    }

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary><paramref name="path"/> whole, as it is compared.</summary>
    private static string Compared(string path)
        => Whole(path) is var whole && whole.StartsWith(DataVolume + "/", StringComparison.OrdinalIgnoreCase) ? whole[DataVolume.Length..] : whole;

    /// <summary>A hidden place as given, where it resolves, and - where it is there - as the system names it opened.</summary>
    private static IEnumerable<string> Spellings(IFileSystem fileSystem, IsolatedPath place)
        => new[]
        {
            place.Path,
            Told(() => fileSystem.ResolveLinks(place.Path)),
            Told(() => (place.Directory ? fileSystem.DirectoryExists(place.Path) : fileSystem.FileExists(place.Path)) ? fileSystem.FinalPathAt(place.Path) : null),
        }.OfType<string>();

    /// <summary>
    /// What <paramref name="name"/> says; <see langword="null"/> where it cannot: what cannot be followed is held to its
    /// other names, and what was opened is a real path, never through it.
    /// </summary>
    private static string? Told(Func<string?> name)
    {
        try
        {
            return name();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
