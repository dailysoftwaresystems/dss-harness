using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The one table of how the places the isolation hides on the Windows machine's files, in a WSL distribution, are held by a
/// mechanism whose rules hold the one spelling they are made at: a drive finds a name in any case, and by its short one, so a
/// rule at the place holds one name of many. Each mount that opens a place is made anew instead, name by name along the way to
/// it, without it (<see cref="HollowedMount"/>): what is there inside is what was listed, by its listed name alone, so no
/// spelling reaches what was left out, and everything else of the drive is read as it stands. A mount that is a place, or lies
/// inside one, is hidden whole at its own point, a name of the distribution's.
/// </summary>
/// <param name="Mounts">The mounts made anew.</param>
/// <param name="Openings">Each path that opens a place, once, with why it is not held where it is not.</param>
/// <param name="Untold">Each mount that may open a place, where the Windows machine does not tell whether it does, with why.</param>
internal sealed record HollowedMounts(IReadOnlyList<HollowedMount> Mounts, IReadOnlyList<HollowedOpening> Openings, IReadOnlyList<string> Untold)
{
    /// <summary>
    /// The table of <paramref name="places"/>: each by every mount that really opens it, told by the place of the Windows
    /// machine each mounts, its drive letters read as that machine tells them - by how a path ends only on a mount nothing there
    /// tells, which is said as well. A path that cannot be
    /// held gives up itself alone: what the work needs is on its mount, or its mount is inside what the work writes, which stays
    /// written; a directory on the way could not be listed; or a name on the way is not listed as the path spells it. A place
    /// that is not there is held as one that is: what is listed on the way to it holds no such name, so what comes to be there
    /// while the work runs is not there inside.
    /// </summary>
    /// <param name="fileSystem">Lists what is on the way.</param>
    /// <param name="table">What is mounted here.</param>
    /// <param name="places">The places, at their real spelling, each first asked of the first that names it.</param>
    /// <param name="onWindows">The place of the Windows machine a path really is, raised with why where it cannot be told.</param>
    /// <param name="stands">What the work needs there, at its real spelling: a mount holding one is not made anew.</param>
    /// <param name="written">What the work writes, at its real spelling: a mount inside one is not made anew.</param>
    /// <param name="unseen">Whether a mount is not there inside, a directory of the child's own standing over it: passed over.</param>
    public static HollowedMounts Of(
        IFileSystem fileSystem,
        WindowsMountTable table,
        IReadOnlyList<string> places,
        Func<string, string?> onWindows,
        IReadOnlyList<string> stands,
        IReadOnlyList<string> written,
        Func<string, bool> unseen)
    {
        // A point another mount of the distribution's own was made over since is none of that machine's.
        var points = table.Mounts
            .Select(mount => mount.Mount)
            .Distinct(StringComparer.Ordinal)
            .Where(point => table.PlaceOf(point) is not null && !unseen(point) && fileSystem.StandsAtNameOrUnlooked(point))
            .OrderBy(IsolationProfile.Depth)
            .Select(Told)
            .ToList();
        var openings = new Dictionary<string, HollowedOpening>(StringComparer.Ordinal);
        var untold = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var place in places.Distinct(StringComparer.Ordinal).Select(Told))
        {
            if (place.Spelt is null)
            {
                openings.TryAdd(place.Path, new HollowedOpening(place.Path, place.Path, Whole: false) { Why = place.Why ?? "the mount it is on does not say what it mounts" });
                continue;
            }

            var stood = fileSystem.StandsAtNameOrUnlooked(place.Path);

            foreach (var point in points)
            {
                if (point.Opens(place) is not { } rest)
                {
                    if (!point.Decides(place))
                    {
                        // No better word is there, so the end of the place's path is taken for it wherever it stands on the mount:
                        // held more than it may need, and the mount said all the same, for one put over the place has no such end.
                        foreach (var path in place.Ends().Select(end => $"{point.Path.TrimEnd('/')}/{SpeltPath.WindowsForward(end)}").Where(path => OpensThere(point, path) && fileSystem.StandsAtNameOrUnlooked(path)))
                        {
                            openings.TryAdd(path, new HollowedOpening(place.Path, path, Whole: false));
                        }

                        untold.TryAdd(point.Path, $"'{point.Path}' mounts '{point.Spelt}' there, and whether that opens one cannot be told{((point.Why ?? place.Why) is { } why ? $": {why}" : string.Empty)}");
                    }

                    continue;
                }

                // The place's own spelling where this is the mount it lies on: another may stand on its way, over other files.
                var spelt = rest.Length == 0 ? point.Path : $"{point.Path.TrimEnd('/')}/{SpeltPath.WindowsForward(rest)}";
                var opened = string.Equals(spelt, place.Path, StringComparison.OrdinalIgnoreCase) ? place.Path : spelt;

                if (rest.Length > 0 && !OpensThere(point, opened))
                {
                    continue;
                }

                var absent = !fileSystem.StandsAtNameOrUnlooked(opened);

                // One that stands, by a path nothing stands at: that path opens nothing of it.
                if (absent && stood)
                {
                    continue;
                }

                openings.TryAdd(opened, new HollowedOpening(place.Path, opened, Whole: rest.Length == 0)
                {
                    Absent = absent,
                    Why = rest.Length == 0 && stands.FirstOrDefault(needed => IsolationProfile.Covers(opened, needed)) is { } needed ? $"the work needs '{needed}', which is in one" : null,
                });
            }
        }

        // A mount below another is read with it, so the outer one alone is made anew, down through it.
        var mounts = new List<HollowedMount>();
        var outer = new List<string>();

        foreach (var point in points.Select(point => point.Path))
        {
            if (outer.Any(above => IsolationProfile.Covers(above, point)))
            {
                continue;
            }

            outer.Add(point);

            var on = stands.FirstOrDefault(needed => IsolationProfile.Covers(point, needed)) is { } there ? $"the work writes '{there}', on a mount that reaches them"
                : written.FirstOrDefault(root => IsolationProfile.Covers(root, point)) is { } holder ? $"'{point}', a mount that reaches them, is inside '{holder}', which the work writes"
                : null;
            var ways = new List<HollowedOpening>();

            foreach (var opening in openings.Values.Where(opening => opening is { Whole: false, Why: null } && IsolationProfile.Covers(point, opening.Path)).ToList())
            {
                if (on is { } why)
                {
                    openings[opening.Path] = opening with { Why = why };
                }
                else
                {
                    ways.Add(opening);
                }
            }

            if (ways.Count > 0 && Made(fileSystem, point, ways, openings) is { } mount)
            {
                mounts.Add(mount);
            }
        }

        return new HollowedMounts(mounts, [.. openings.Values], [.. untold.Values]);

        // Another mount made below this one is what a path beneath it opens, and answers for itself.
        bool OpensThere(Reached point, string path)
            => string.Equals(table.PlaceOf(path), PlatformPaths.WindowsPlaceBelow(point.Spelt!, [path[point.Path.TrimEnd('/').Length..].Trim('/')]), StringComparison.OrdinalIgnoreCase);

        Reached Told(string path)
        {
            try
            {
                return new Reached(path, table.PlaceOf(path), onWindows(path), null);
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                return new Reached(path, table.PlaceOf(path), null, ex.Message.TrimEnd('.'));
            }
        }
    }

    /// <summary>
    /// The mount at <paramref name="point"/> made anew without <paramref name="ways"/>, each directory on the way before what is
    /// in it; null where it could not be listed. What this process may not look at, a link it may not read, and a name that is
    /// no UTF-8 are left out alone: the work, run as the same user, is given none of it to read.
    /// </summary>
    /// <param name="fileSystem">Lists what is on the way.</param>
    /// <param name="point">Where it is mounted.</param>
    /// <param name="ways">The paths below it that open a place.</param>
    /// <param name="openings">Every path that opens a place, where one that cannot be held is given why.</param>
    private static HollowedMount? Made(IFileSystem fileSystem, string point, IReadOnlyList<HollowedOpening> ways, Dictionary<string, HollowedOpening> openings)
    {
        var entries = new List<HollowedEntry>();
        var leftOut = new List<string>();
        var waiting = new Stack<(string Directory, int Entry, List<(HollowedOpening Opening, string[] Names)> Below)>(
            [(point, -1, [.. ways.Select(way => (way, way.Path[point.TrimEnd('/').Length..].Split('/', StringSplitOptions.RemoveEmptyEntries)))])]);

        while (waiting.TryPop(out var at))
        {
            List<string> names;

            try
            {
                names = [.. fileSystem.EnumerateFiles(at.Directory, recursive: false).Concat(fileSystem.EnumerateDirectories(at.Directory)).Select(entry => Path.GetFileName(entry)!).Distinct(StringComparer.Ordinal)];
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                GiveUp(at.Below, $"'{at.Directory}', on the way to them, could not be listed: {ex.Message.TrimEnd('.')}");

                if (at.Entry < 0)
                {
                    return null;
                }

                entries[at.Entry] = new HollowedEntry(at.Directory, HollowedAs.Read, null);
                continue;
            }

            // Compared as a check that refuses compares names, so two entries the drive may take for one are both on the way.
            var next = at.Below.GroupBy(way => PathCase.Refusing(way.Names[0])).ToDictionary(way => way.Key, way => way.ToList());
            var met = new HashSet<RefusingKey>();

            foreach (var name in names)
            {
                var path = $"{at.Directory.TrimEnd('/')}/{name}";
                var key = PathCase.Refusing(name);
                var kind = fileSystem.KindAtNameOrUnlooked(path);

                if (next.TryGetValue(key, out var way))
                {
                    met.Add(key);

                    if (kind is null || way.Any(one => one.Names.Length == 1))
                    {
                        continue;
                    }

                    if (kind == PathKind.Directory)
                    {
                        entries.Add(new HollowedEntry(path, HollowedAs.Way, null));
                        waiting.Push((path, entries.Count - 1, [.. way.Select(one => (one.Opening, one.Names[1..]))]));
                        continue;
                    }

                    GiveUp(way, $"'{path}', on the way to them, is no directory of its own");
                }

                if (kind == PathKind.Link)
                {
                    // Made again as the link it is: bound, what it leads to would stand here, the place left out in it.
                    if (TargetOf(fileSystem, path) is { } target)
                    {
                        entries.Add(new HollowedEntry(path, HollowedAs.Link, target));
                    }
                }
                else if (kind is PathKind.File or PathKind.Directory)
                {
                    entries.Add(new HollowedEntry(path, HollowedAs.Read, null));
                }
            }

            // A name the directory does not list, not there inside: a short name, where its long one is, or one of a place that is
            // not there, which nothing on the way to it stands for.
            foreach (var way in next.Where(way => !met.Contains(way.Key)).Select(way => way.Value))
            {
                if (way.Any(one => !one.Opening.Absent) || fileSystem.StandsAtNameOrUnlooked($"{at.Directory.TrimEnd('/')}/{way[0].Names[0]}"))
                {
                    GiveUp(way, $"'{at.Directory}' lists no '{way[0].Names[0]}', which may be a short name");
                    leftOut.AddRange(way.Select(one => one.Opening.Path));
                }
            }
        }

        return new HollowedMount(point, entries) { LeftOut = [.. ways.Select(way => way.Path).Where(path => openings[path].Why is null), .. leftOut] };

        void GiveUp(IEnumerable<(HollowedOpening Opening, string[] Names)> given, string why)
        {
            foreach (var (opening, _) in given)
            {
                openings[opening.Path] = opening with { Why = why };
            }
        }
    }

    /// <summary>Where the link at <paramref name="path"/> leads, as it names it; null where it cannot be read.</summary>
    private static string? TargetOf(IFileSystem fileSystem, string path)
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

    /// <summary>A path on the Windows machine's files: the place the table of mounts names, and the one it really is.</summary>
    /// <param name="Path">The path.</param>
    /// <param name="Spelt">The place as its mount spells it; null where the table does not say.</param>
    /// <param name="Really">The place with its drive letters read as that machine tells them; null where that cannot be told.</param>
    /// <param name="Why">Why it cannot be told; null where it is.</param>
    private sealed record Reached(string Path, string? Spelt, string? Really, string? Why)
    {
        /// <summary>
        /// The rest of <paramref name="place"/> below what this mounts; empty where what it mounts is the place, or in it; null
        /// where it does not open it, so far as either spelling of the two tells: one letter is one drive, whatever it stands for.
        /// </summary>
        /// <param name="place">The place.</param>
        public string? Opens(Reached place) => Opens(Spelt, place.Spelt) ?? Opens(Really, place.Really);

        /// <summary>
        /// Whether what this mounts was told from <paramref name="place"/>: both on one drive or one share, or both really on
        /// drives; which folder of which machine another share is, nothing here tells.
        /// </summary>
        /// <param name="place">The place.</param>
        public bool Decides(Reached place)
            => OnOne(Spelt, place.Spelt)
                || (Really is { } mounted && place.Really is { } asked && (OnOne(mounted, asked) || !(PlatformPaths.NamesAShare(mounted) || PlatformPaths.NamesAShare(asked))));

        /// <summary>Each end of the place's path, from below its drive or its share down to its last name.</summary>
        public IEnumerable<string> Ends()
        {
            var names = (Really ?? Spelt!)[RootOf(Really ?? Spelt!).Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);

            return names.Select((_, from) => string.Join('\\', names[from..]));
        }

        private static string? Opens(string? mounted, string? place)
            => mounted is null || place is null ? null
                : WindowsMountTable.WindowsHolding(mounted, place) ?? (WindowsMountTable.WindowsHolding(place, mounted) is null ? null : string.Empty);

        private static bool OnOne(string? mounted, string? place)
            => mounted is not null && place is not null && string.Equals(RootOf(mounted), RootOf(place), StringComparison.OrdinalIgnoreCase);

        /// <summary>The drive a place is on, or its share, its machine's name and its own.</summary>
        private static string RootOf(string place) => PlatformPaths.NamesAShare(place) ? string.Join('\\', place.Split('\\').Take(4)) : place[..2];
    }
}

/// <summary>One path that opens a hidden place on the Windows machine's files (<see cref="HollowedMounts"/>).</summary>
/// <param name="Place">The place, as it was asked.</param>
/// <param name="Path">The path that opens it: its own, or that of another mount.</param>
/// <param name="Whole">Whether the path is a mount's own point, the whole of what it mounts being the place or in it: hidden where it is mounted.</param>
internal sealed record HollowedOpening(string Place, string Path, bool Whole)
{
    /// <summary>Why it is not held, as the end of a sentence; null where it is.</summary>
    public string? Why { get; init; }

    /// <summary>Whether nothing is there: held for what comes to be there while the work runs, by no rule of its own, which would find nothing to lie on.</summary>
    public bool Absent { get; init; }
}
