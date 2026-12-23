using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// What holds each hidden place on a command line made now (<see cref="IsolationProfile.Standing"/>): the one owner of what a
/// place is by then. The way of each name, whoever's, is walked afresh for every command, each directory on it looked at once for
/// all of them, and a rule stands where the name really leads, of the kind that is there; nothing found as the work began says
/// where a name leads, which mounts there are, or which files are read again. "Nothing is there" and "it cannot be told" are two answers, and the second is always said.
/// </summary>
/// <param name="fileSystem">Looks at the places.</param>
/// <param name="mechanism">The mechanism the rules are for.</param>
/// <param name="found">The places something was at as the profile was made: one that is gone is said.</param>
/// <param name="own">This user's own places, by name and where each led as the profile was made: what one leaves read was judged then.</param>
/// <param name="openings">Every path that opens a place on the Windows machine's files, as the profile was made with it and said what it leaves read.</param>
/// <param name="needs">What the work needs, at its real spelling: no rule is laid over one.</param>
/// <param name="windows">What the Windows machine's files are reached by, asked once for each command line that has a use for it.</param>
/// <param name="credentials">The places that hold files read again where their directory is hidden.</param>
/// <param name="foldsCase">Whether the file system a place stands on finds it by another case of its name.</param>
internal sealed class HiddenStanding(
    IFileSystem fileSystem,
    IIsolationMechanism mechanism,
    IReadOnlySet<string> found,
    IReadOnlySet<string> own,
    IReadOnlyList<HollowedOpening> openings,
    IReadOnlyList<string> needs,
    Func<WindowsNow> windows,
    IReadOnlyList<HiddenPlace> credentials,
    Func<IsolatedPath, bool> foldsCase)
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IIsolationMechanism _mechanism = mechanism;
    private readonly IReadOnlySet<string> _found = found;
    private readonly IReadOnlySet<string> _own = own;
    private readonly IReadOnlyList<string> _needs = needs;
    private readonly Func<WindowsNow> _windows = windows;
    private readonly IReadOnlyList<HiddenPlace> _credentials = credentials;
    private readonly Func<IsolatedPath, bool> _foldsCase = foldsCase;

    /// <summary>What was judged of each path that opened a place as the profile was made, which holds while the same mounts do (<see cref="WindowsNow.Same"/>).</summary>
    private readonly Dictionary<string, HollowedOpening> _opened = openings
        .Where(opening => !opening.Absent && !opening.Link)
        .DistinctBy(opening => opening.Path, StringComparer.Ordinal)
        .ToDictionary(opening => opening.Path, StringComparer.Ordinal);

    /// <summary>What answers for each name on one command line: made anew for the next.</summary>
    public Func<IsolatedPath, HiddenNow> OnACommand() => new Command(this).Of;

    private sealed class Command(HiddenStanding owner)
    {
        private readonly HiddenWays _ways = new(owner._fileSystem);

        private readonly Lazy<WindowsNow> _onWindows = new(owner._windows);

        private Dictionary<string, List<string>>? _reopened;

        /// <summary>What holds <paramref name="place"/> now.</summary>
        /// <param name="place">A hidden place, by the name it was declared or found by.</param>
        public HiddenNow Of(IsolatedPath place)
        {
            ArgumentNullException.ThrowIfNull(place);

            var was = owner._found.Contains(place.Path);
            var way = _ways.Of(Path.TrimEndingDirectorySeparator(place.Path));

            if (way.Round is { } round)
            {
                return HiddenNow.Untold(AgentIsolation.ReadOncePutRight(place.Path, round));
            }

            if (way.Why is { } why)
            {
                return HiddenNow.Untold($"where '{place.Path}' leads now could not be told, so the agents' work may read what is hidden there: {why}");
            }

            return way.Kind switch
            {
                PathKind.File => At(place.Path, way.Real, directory: false),
                PathKind.Directory => At(place.Path, way.Real, directory: true),

                // A mount is laid at a name that may not be looked at only where something was at it, by that very name; a mechanism
                // that holds names holds it with all below, for it may be a directory.
                null when owner._mechanism.HoldsAnAbsentFile || (was && way.Real == place.Path) => HiddenNow.Held([new HiddenRule(new IsolatedPath(way.Real, place.Directory || owner._mechanism.HoldsAnAbsentFile))]),
                null => HiddenNow.Untold($"whether anything is at '{place.Path}' now, which is to be hidden from the agents' work, could not be told, so the work may read it: {owner._mechanism.Name} holds no path that is not there"),
                _ => Nothing(place, way.Real, was),
            };
        }

        /// <summary>
        /// What is at <paramref name="real"/>, held there. One the profile was made with is held as it was then, what it leaves read
        /// said then, every other path that opens it a name of its own. Any other on the Windows machine's files is held by every path
        /// that opens it, each at its own spelling, with what that leaves read; so is every one there once a mount of them is another.
        /// One that came to hold what the work needs has no rule, which would hide that too, and is said.
        /// </summary>
        private HiddenNow At(string name, string real, bool directory)
        {
            var here = new IsolatedPath(real, directory);

            // One of this user's own that leads by now to one that was none of theirs is judged afresh: what is made anew without it
            // holds it, and any rule it has beside that leaves it read by another spelling. So is every place where a mount is another
            // by now, but no path that only opens one: its place's own name answers for the mounts there are.
            if (!(owner._own.Contains(name) && !owner._own.Contains(real)) && owner._opened.TryGetValue(real, out var known) && (known.Place != known.Path || _onWindows.Value.Same))
            {
                return HiddenNow.Held([new HiddenRule(here) { Laid = known.Why is null || owner._found.Contains(real), Reopened = Reopened(real) }]);
            }

            if (_onWindows.Value.Of(real) is not { } there)
            {
                if (!owner._found.Contains(real) && owner._needs.FirstOrDefault(need => string.Equals(need, real, PathCase.Compared) || PathContainment.IsBelow(real, need, PathCase.Compared)) is { } needed)
                {
                    return HiddenNow.Held([new HiddenRule(here) { Laid = false, Folds = true, Open = $"the agents' work can read what is hidden at '{name}': it leads to '{real}' now, which holds '{needed}', which the work needs, so hiding it would hide that too" }]);
                }

                return HiddenNow.Held([new HiddenRule(here) { Reopened = Reopened(real) }]);
            }

            if (there.Openings.Count == 0)
            {
                return HiddenNow.Unseen;
            }

            // Of this user's own alone is it asked, for no other is refused.
            var folds = owner._own.Contains(name) && owner._foldsCase(here);

            IReadOnlyList<HiddenRule> rules =
            [
                .. there.Openings.Where(opening => opening is not { Absent: true, Why: null }).Select(opening => new HiddenRule(new IsolatedPath(opening.Path, directory))
                {
                    // One that had a rule as the work began keeps it, whatever else opens the place by now.
                    Laid = opening.Why is null || (opening.Path == real && owner._found.Contains(real)),
                    Reopened = Reopened(opening.Path),
                    Open = opening.Why is { } why ? $"the agents' work can read '{opening.Path}', which is to be hidden from it: {why}" : AgentIsolation.ReadToo(opening, opening.Covered!),
                    Folds = folds || opening.Why is not null,
                }),
            ];

            // Every path to it found nothing: it went while it was looked at.
            return rules.Count == 0 ? HiddenNow.NothingThere(said: null) : HiddenNow.Held(
                rules,
                said: there.Untold.Count == 0 ? null : AgentIsolation.ReadByAnotherWay(string.Join("; ", there.Untold)));
        }

        /// <summary>
        /// Nothing is at <paramref name="real"/>, where <paramref name="place"/> leads: held for whatever comes to be there, below it
        /// too, by a mechanism that holds such a path, and else said where something was.
        /// </summary>
        private HiddenNow Nothing(IsolatedPath place, string real, bool was)
            => owner._mechanism.HoldsAnAbsentFile && (owner._mechanism.HoldsBelowNothing || PlatformPaths.DirectoryAbove(real) is not { } holder || owner._fileSystem.KindAtNameOrUnlooked(holder) is PathKind.Directory or null)
                ? HiddenNow.Held([new HiddenRule(new IsolatedPath(real, Directory: true))])
                : HiddenNow.NothingThere(was
                    ? $"nothing is at '{place.Path}' any more, and the agents' work can read what comes to be there while a command of it runs: {owner._mechanism.Name} holds no path that is not there{(owner._mechanism.HoldsAnAbsentFile ? ", nor is the directory it was in" : string.Empty)}"
                    : null);

        /// <summary>The files read again in the hidden directory <paramref name="directory"/>: told of every credential once a command.</summary>
        private List<string> Reopened(string directory)
        {
            if (_reopened is null)
            {
                _reopened = new(StringComparer.Ordinal);

                foreach (var credential in owner._credentials.Where(credential => credential.Readable.Count > 0))
                {
                    if (_ways.Of(Path.TrimEndingDirectorySeparator(credential.Path)) is { Kind: PathKind.Directory } way)
                    {
                        (_reopened.TryGetValue(way.Real, out var files) ? files : _reopened[way.Real] = [])
                            .AddRange(credential.Readable.Select(file => HiddenWays.In(way.Real, file)));
                    }
                }
            }

            return _reopened.GetValueOrDefault(directory) ?? [];
        }
    }
}

/// <summary>What the Windows machine's files are reached by as one command line is made.</summary>
/// <param name="Same">Whether each mount of them is as it was as the profile was made: what was judged of a path then holds.</param>
/// <param name="Of">Every path that opens a place on them, each as it stands now; null for a place that is on none.</param>
internal sealed record WindowsNow(bool Same, Func<string, HollowedMounts?> Of)
{
    /// <summary>No such machine, or none of its files here.</summary>
    public static WindowsNow None { get; } = new(Same: true, _ => null);
}
