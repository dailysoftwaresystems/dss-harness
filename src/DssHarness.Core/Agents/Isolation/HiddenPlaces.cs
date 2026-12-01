using System.Collections.Concurrent;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The hidden places (<see cref="IsolationHidden.Places"/>), for many paths that something isolated work wrote names: each
/// place is told once, by every name a path in it can have. Where a path leads is worked out a name at a time, and asked
/// whether it is in one before the system is asked anything of what is there (<see cref="Of"/>).
/// </summary>
/// <param name="fileSystem">Resolves and names each place, and what is on the way to a path.</param>
/// <param name="hidden">The hidden places.</param>
/// <param name="own">
/// Places that are the isolation's own, as its trees are: a path on another machine, by a name that says which, leads
/// nowhere unless one of them is there too, as asking a machine for one hands it who asks.
/// </param>
public sealed class HiddenPlaces(IFileSystem fileSystem, IReadOnlyList<IsolatedPath> hidden, IReadOnlyList<string>? own = null)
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

    /// <summary>The other machines' shares that the isolation's own places are on.</summary>
    private readonly IReadOnlySet<string> _shares = (own ?? []).Select(SpeltPath.Machine).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    private Answers _answers = new(new object(), new(StringComparer.Ordinal));

    /// <summary>
    /// The hidden place <paramref name="opened"/> lies in, as the system names it or as it is spelt, the innermost where one
    /// is in another; null where none. Each is compared whatever the letter case, as a link that leads into one is followed
    /// to it under any spelling the system takes.
    /// </summary>
    /// <param name="opened">A path with no link on the way.</param>
    public string? Holding(string opened)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(opened);

        for (var way = _spelt.Value.Count > 0 ? Compared(opened) : null; way is not null; way = Path.GetDirectoryName(way))
        {
            if (_spelt.Value.TryGetValue(way, out var place))
            {
                return place;
            }
        }

        return null;
    }

    /// <summary>Whether a hidden place is below <paramref name="directory"/>.</summary>
    /// <param name="directory">A directory, as the system names it.</param>
    public bool AnyBelow(string directory)
    {
        var above = Compared(directory);

        return _spelt.Value.Keys.Any(place => PathContainment.IsBelow(above, place, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Where <paramref name="path"/> leads, and whether that is in a hidden place, or beyond one that the way leads through:
    /// then as it is spelt from there on, which is what is said of a path where nothing is, so nobody learns from it
    /// whether something is.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <param name="since">
    /// The same for as long as nothing on the way to a path changes: where a directory leads is worked out once under each.
    /// </param>
    /// <exception cref="IOException">A link on the way could not be read, or they lead round to each other.</exception>
    internal LinkWalk.Place Of(string path, bool itself, object since) => new Walk(this, fileSystem, Known(since)).To(path, itself);

    /// <summary>Whether <paramref name="spelt"/> says another machine, or a device, that none of the isolation's own places is on.</summary>
    private bool IsElsewhere(string spelt) => SpeltPath.Machine(spelt) is { } machine && !_shares.Contains(machine);

    /// <summary>
    /// What is at <paramref name="step"/>, which is no link that is followed, as the system names it: a directory, which a
    /// short name, a drive made of one or a volume mounted there can stand for, and a file beside one that is hidden. Where
    /// a volume is mounted, its number says nothing of where that is, so one that the system does not name is hidden.
    /// </summary>
    private LinkWalk.Place Standing(string step, string named, bool mounted)
    {
        try
        {
            if (mounted
                || fileSystem.DirectoryExists(step)
                || (_spelt.Value.Keys.Any(place => Path.GetDirectoryName(place) is { } holder && string.Equals(holder, Path.GetDirectoryName(Compared(named)), StringComparison.OrdinalIgnoreCase))
                    && fileSystem.FileExists(step)))
            {
                named = fileSystem.FinalPathAt(step);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // One that cannot be opened is held to what it is spelt by.
            return new LinkWalk.Place(step, named, mounted || Holding(named) is not null);
        }

        return new LinkWalk.Place(step, named, Holding(named) is not null);
    }

    /// <summary>
    /// Whether <paramref name="step"/> names something by no place of its own: a stream of a file, or a file by its number.
    /// </summary>
    private static bool IsByNoPlace(string step)
        => (Path.GetPathRoot(step) is { } root && root != "/" && step.IndexOf(':', root.Length) >= 0) || step.StartsWith(ByNumber, StringComparison.Ordinal);

    private ConcurrentDictionary<string, LinkWalk.Place> Known(object since)
    {
        var answers = Volatile.Read(ref _answers);

        if (!ReferenceEquals(answers.Since, since))
        {
            Volatile.Write(ref _answers, answers = new Answers(since, new(StringComparer.Ordinal)));
        }

        return answers.Places;
    }

    /// <summary>Where each directory, and each link, asked about leads, under one <paramref name="Since"/>.</summary>
    private sealed record Answers(object Since, ConcurrentDictionary<string, LinkWalk.Place> Places);

    /// <summary>The walk of the links along a path, as far as a hidden place.</summary>
    private sealed class Walk(HiddenPlaces places, IFileSystem fileSystem, IDictionary<string, LinkWalk.Place> known) : LinkWalk(known)
    {
        protected override bool IsElsewhere(string spelt) => places.IsElsewhere(spelt);

        protected override string Whole(string spelt, string? directory) => SpeltPath.ByName(spelt, directory);

        protected override bool Hides(string step, string named) => IsByNoPlace(step) || places.Holding(named) is not null;

        /// <summary>The system can still follow a link there, so what it leads to is as unknown as one that leads to no place.</summary>
        protected override LinkTarget? Unseen(string step) => new(step, LinkTargetKind.NoPlace);

        protected override Place Standing(string step, string named, bool mounted) => places.Standing(step, named, mounted);

        protected override Place Nowhere(string step, string named) => new(step, named, Hidden: true);

        protected override bool IsDirectory(string path) => fileSystem.DirectoryExists(path);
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
