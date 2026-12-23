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
    /// <summary>The directories hidden whole for a place in them, which are empty inside (<see cref="HollowedBounds.Idle"/>).</summary>
    public IReadOnlyList<string> Emptied { get; init; } = [];

    /// <summary>
    /// The directories a place is below that could not be looked at as the way was walked and then could: left out whole, for what
    /// is in them was not told apart.
    /// </summary>
    public IReadOnlyList<string> Closed { get; init; } = [];

    /// <summary>The directories made anew of so many names that a start waits on them, which is said and bounds nothing.</summary>
    public IReadOnlyList<HollowedSlow> Slow { get; init; } = [];

    /// <summary>How many arguments the mounts and the rules of the places on them take at most.</summary>
    public int Taken { get; init; }

    /// <summary>The same places held with room for so many arguments, with nothing listed again; null where nothing is made anew.</summary>
    public Func<int, HollowedMounts>? Within { get; init; }

    /// <summary>The names above which a directory made anew is said to make a start slow: the mechanism lays each by itself, at some hundredth of a second and more.</summary>
    private const int SlowNames = 300;

    /// <summary>
    /// The table of <paramref name="places"/>: each by every mount that really opens it, told by the place of the Windows
    /// machine each mounts, its drive letters read as that machine tells them - by how a path ends only on a mount nothing there
    /// tells, which is said as well. A path that cannot be
    /// held so gives up itself alone: what the work needs is on its mount, or its mount is inside what the work writes, which stays
    /// written; a directory on the way could not be listed; or a name on the way is not listed as the path spells it. It is hidden at
    /// its own spelling and said all the same (<see cref="HollowedOpening.Covered"/>), where a rule can lie on it. A place
    /// that is not there is held as one that is: what is listed on the way to it holds no such name, so what comes to be there
    /// while the work runs is not there inside. A directory on the way the work has no business in is empty inside, hidden whole and
    /// never listed; and one whose names the mechanism's command line has no room for is read as it stands, known by its listing
    /// alone, each place in it - and in no other - hidden so.
    /// So is a mount's own point.
    /// </summary>
    /// <param name="fileSystem">Looks at the places.</param>
    /// <param name="listings">Lists what is on the way.</param>
    /// <param name="table">What is mounted here.</param>
    /// <param name="places">The places, at their real spelling, each first asked of the first that names it.</param>
    /// <param name="onWindows">The place of the Windows machine a path really is, raised with why where it cannot be told.</param>
    /// <param name="stands">What the work needs there, at its real spelling: a mount holding one is not made anew.</param>
    /// <param name="written">What the work writes, at its real spelling: a mount inside one is not made anew.</param>
    /// <param name="unseen">Whether a mount is not there inside, a directory of the child's own standing over it: passed over.</param>
    /// <param name="bounds">What the mechanism takes of the names, and which directories on the way the work has no business in.</param>
    /// <param name="late">Why no mount is made anew for them, where they came to be once the mounts were: every path that opens one is then hidden at its own spelling, and at the one the drive lists.</param>
    /// <param name="once">What is told of the mounts and of the directories places are in, told once for all the places of one command line; null where this is the one asking.</param>
    /// <param name="looked">What stood at the places looked at for this start already, for a look at one that is not there walks its whole way; null where none was.</param>
    public static HollowedMounts Of(
        IFileSystem fileSystem,
        WindowsListings listings,
        WindowsMountTable table,
        IReadOnlyList<string> places,
        Func<string, string?> onWindows,
        IReadOnlyList<string> stands,
        IReadOnlyList<string> written,
        Func<string, bool> unseen,
        HollowedBounds bounds,
        string? late = null,
        IReadOnlyDictionary<string, PathKind?>? looked = null,
        HollowedOnce? once = null)
    {
        once ??= new HollowedOnce();

        // A point another mount of the distribution's own was made over since is none of that machine's.
        var points = once.Points ??= table.Mounts
            .Select(mount => mount.Mount)
            .Distinct(StringComparer.Ordinal)
            .Where(point => table.PlaceOf(point) is not null && !unseen(point) && fileSystem.StandsAtNameOrUnlooked(point))
            .OrderBy(IsolationProfile.Depth)
            .Select(Told)
            .ToList();
        var openings = new Dictionary<string, HollowedOpening>(StringComparer.Ordinal);
        var untold = new Dictionary<string, string>(StringComparer.Ordinal);

        // The way of each directory places stand in is walked once: one that is no link is where its name is.
        var above = once.Above;

        foreach (var (place, kind) in places.Distinct(StringComparer.Ordinal).Select(path => (path, looked?.TryGetValue(path, out var stood) == true ? stood : fileSystem.KindAtNameOrUnlooked(path))).Select(one => (ToldIn(one.path, one.Item2), one.Item2)))
        {
            if (place.Spelt is null)
            {
                openings.TryAdd(place.Path, Given(Opening(place.Path, place.Path, whole: false, kind), place.Why ?? "the mount it is on does not say what it mounts"));
                continue;
            }

            var stood = kind != PathKind.None;

            foreach (var point in points)
            {
                if (point.Opens(place) is not { } rest)
                {
                    if (!point.Decides(place))
                    {
                        // No better word is there, so the end of the place's path is taken for it wherever it stands on the mount:
                        // held more than it may need, and said (Untold); not of a place that is not there, for the same files would
                        // show nothing there by any path.
                        foreach (var path in !stood ? [] : place.Ends().Select(end => $"{point.Path.TrimEnd('/')}/{SpeltPath.WindowsForward(end)}").Where(path => OpensThere(point, path) && fileSystem.StandsAtNameOrUnlooked(path)))
                        {
                            openings.TryAdd(path, Opening(place.Path, path, whole: false, fileSystem.KindAtNameOrUnlooked(path)) with { Guessed = true });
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

                var there = opened == place.Path ? kind : fileSystem.KindAtNameOrUnlooked(opened);
                var absent = there == PathKind.None;

                // One that stands, by a path nothing stands at: that path opens nothing of it.
                if (absent && stood)
                {
                    continue;
                }

                openings.TryAdd(opened, Opening(place.Path, opened, whole: rest.Length == 0, there) with
                {
                    Why = rest.Length == 0 && stands.FirstOrDefault(needed => IsolationProfile.Covers(opened, needed)) is { } needed ? $"the work needs '{needed}', which is in one" : null,
                });
            }
        }

        if (late is not null)
        {
            foreach (var opening in openings.Values.Where(opening => opening.Why is null).ToList())
            {
                // What may be no hidden place at all is left to the work that writes there: its mount is said by itself.
                if (opening.Guessed && written.Any(root => IsolationProfile.Covers(root, opening.Path)))
                {
                    openings.Remove(opening.Path);
                    continue;
                }

                openings[opening.Path] = Given(opening, late);

                if (!opening.Absent && AsListed(opening.Path) is { } name && name != opening.Path)
                {
                    openings.TryAdd(name, Given(opening with { Path = name }, late));
                }
            }

            return new HollowedMounts([], [.. openings.Values], Said(openings.Values));
        }

        // A mount below another is read with it, so the outer one alone is made anew, down through it.
        var roots = new List<Way>();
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
                    // What may be no hidden place at all is left to the work that writes there.
                    openings[opening.Path] = opening.Guessed ? opening with { Why = why } : Given(opening, why);
                }
                else
                {
                    ways.Add(opening);
                }
            }

            if (ways.Count > 0)
            {
                roots.Add(new Way(point, [.. ways.Select(way => (way.Path, way.Path[point.TrimEnd('/').Length..].Split('/', StringSplitOptions.RemoveEmptyEntries)))]));
            }
        }

        var listed = Listed(fileSystem, listings, roots, openings, bounds, Given, directory => points.Last(point => IsolationProfile.Covers(point.Path, directory)).Path);

        return Fitted(bounds.Arguments);

        HollowedMounts Fitted(int? room)
        {
            var held = new Dictionary<string, HollowedOpening>(openings, StringComparer.Ordinal);
            var (kept, taken) = Kept(roots, held, bounds, room);

            // Every name of one made anew is looked at: what the listing says is a file may be one this process may not look at,
            // over which the mechanism starts nothing.
            listings.Look(kept.SelectMany(way => way.Listing.Names.Select(name => (way.Listing, name))));

            var closed = new List<string>();

            return new HollowedMounts([.. roots.Where(kept.Contains).Select(root => Made(listings, root, held, kept, closed))], [.. held.Values], Said(held.Values))
            {
                Closed = closed,
                Emptied = [.. listed.Where(way => way.Empty && kept.Contains(way.Above!)).Select(way => way.Directory)],
                Slow = [.. listed.Where(way => kept.Contains(way) && way.Listing.Names.Count > SlowNames).Select(way => new HollowedSlow(way.Directory, way.Listing.Names.Count, way.Below[0].Path))],
                Taken = taken,
                Within = kept.Count == 0 ? null : fewer => Fitted(fewer),
            };
        }

        // Each mount nothing tells, with what stands on it that is hidden for want of a better word: it may be the user's own folder.
        IReadOnlyList<string> Said(IEnumerable<HollowedOpening> opened)
        {
            var guessed = opened.Where(opening => opening is { Guessed: true, Why: null }).ToLookup(opening => points.Last(point => IsolationProfile.Covers(point.Path, opening.Path)).Path, opening => $"'{opening.Path}'", StringComparer.Ordinal);

            return [.. untold.Select(one => guessed.Contains(one.Key) ? $"{one.Value}, so {string.Join(" and ", guessed[one.Key])}, spelt as one ends, is hidden from it, whatever it is" : one.Value)];
        }

        // One that opens a place, with whether a rule of its own can lie on it.
        HollowedOpening Opening(string place, string path, bool whole, PathKind? kind) => new(place, path, whole)
        {
            Absent = kind == PathKind.None,
            Link = kind == PathKind.Link,
            Unruled = kind is null || stands.Any(needed => IsolationProfile.Covers(path, needed)),
        };

        // One whose mount is not made anew for it: hidden at its own spelling where a rule can lie on it, by no path a link is on,
        // and else not held.
        HollowedOpening Given(HollowedOpening opening, string why)
        {
            try
            {
                return opening.Ruled && fileSystem.ResolveLinks(opening.Path) == opening.Path ? opening with { Covered = why } : opening with { Why = why };
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                return opening with { Why = $"{why}, and whether a link is on its way could not be told: {ex.Message.TrimEnd('.')}" };
            }
        }

        // The path as the drive lists each of its names, by which a mount made anew holds it; as it is where one is not listed.
        string AsListed(string path)
        {
            var point = points.Last(point => IsolationProfile.Covers(point.Path, path)).Path;
            var at = point;

            foreach (var name in path[point.TrimEnd('/').Length..].Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var names = listings.Of(at, point).Names;
                    var key = PathCase.Refusing(name);

                    at = $"{at.TrimEnd('/')}/{(names.Contains(name, StringComparer.Ordinal) ? name : names.FirstOrDefault(other => PathCase.Refusing(other).Equals(key)) ?? name)}";
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    at = $"{at.TrimEnd('/')}/{name}";
                }
            }

            return at;
        }

        // Another mount made below this one is what a path beneath it opens, and answers for itself.
        bool OpensThere(Reached point, string path)
            => string.Equals(table.PlaceOf(path), PlatformPaths.WindowsPlaceBelow(point.Spelt!, [path[point.Path.TrimEnd('/').Length..].Trim('/')]), StringComparison.OrdinalIgnoreCase);

        Reached ToldIn(string path, PathKind? kind)
        {
            if (kind is not (PathKind.File or PathKind.Directory or PathKind.None) || SpeltPath.WindowsForward(Path.GetDirectoryName(path) ?? string.Empty) is not { Length: > 1 } directory || table.PlaceOf(directory) is null || table.Mounts.Any(mount => mount.Mount == path))
            {
                return Told(path);
            }

            var parent = above.TryGetValue(directory, out var told) ? told : above[directory] = Told(directory);

            return parent.Really is { } really ? new Reached(path, table.PlaceOf(path), PlatformPaths.WindowsPlaceBelow(really, [Path.GetFileName(path)]), null) : Told(path);
        }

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
    /// Every directory on the way from <paramref name="roots"/>, listed, one before what is in it: of its names, only one on the
    /// way is looked at. One that could not be listed, or whose way leads on through no directory, gives up what is below it; one
    /// the work has no business in is empty, and not listed.
    /// </summary>
    private static List<Way> Listed(IFileSystem fileSystem, WindowsListings listings, IReadOnlyList<Way> roots, Dictionary<string, HollowedOpening> openings, HollowedBounds bounds, Func<HollowedOpening, string, HollowedOpening> given, Func<string, string> mountOf)
    {
        var all = new List<Way>();
        var waiting = new Stack<Way>(roots.Reverse());

        while (waiting.TryPop(out var at))
        {
            all.Add(at);

            if (at.Above is not null && bounds.Idle(at.Directory))
            {
                at.Empty = true;
                continue;
            }

            try
            {
                at.Listing = listings.Of(at.Directory, mountOf(at.Directory));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                GiveUp(at.Below, $"'{at.Directory}', on the way to them, could not be listed: {ex.Message.TrimEnd('.')}");
                at.Unread = true;
                continue;
            }

            // Compared as a check that refuses compares names, so two entries the drive may take for one are both on the way.
            var next = at.Below.GroupBy(way => PathCase.Refusing(way.Names[0])).ToDictionary(way => way.Key, way => way.ToList());
            var met = new HashSet<RefusingKey>();

            foreach (var name in at.Listing.Names)
            {
                var key = PathCase.Refusing(name);

                if (!next.TryGetValue(key, out var way))
                {
                    continue;
                }

                met.Add(key);
                at.Met[name] = way;

                var path = at.Listing.PathOf(name);
                var (kind, _) = listings.Look(at.Listing, name);

                if (kind is null || way.Any(one => one.Names.Length == 1))
                {
                    continue;
                }

                if (kind == PathKind.Directory)
                {
                    var below = new Way(path, [.. way.Select(one => (one.Path, one.Names[1..]))]) { Above = at };

                    at.Next[name] = below;
                    waiting.Push(below);
                    continue;
                }

                GiveUp(way, $"'{path}', on the way to them, is no directory of its own");
            }

            // A name the directory does not list, not there inside: a short name, where its long one is, or one of a place that is
            // not there, which nothing on the way to it stands for.
            foreach (var way in next.Where(way => !met.Contains(way.Key)).Select(way => way.Value))
            {
                if (way.Any(one => !openings[one.Path].Absent) || fileSystem.StandsAtNameOrUnlooked(at.Listing.PathOf(way[0].Names[0])))
                {
                    GiveUp(way, $"'{at.Directory}' lists no '{way[0].Names[0]}', which may be a short name");
                    at.Unlisted.AddRange(way);
                }
            }
        }

        return all;

        void GiveUp(IEnumerable<(string Path, string[] Names)> ways, string why)
        {
            foreach (var (path, _) in ways)
            {
                openings[path] = given(openings[path], why);
            }
        }
    }

    /// <summary>
    /// The directories made anew within <paramref name="room"/>, with how many arguments they take beside the rule of each place in
    /// none of them: from the mounts' points down, those on the way to a place of this user's own first and then the one of fewest
    /// names, each kept where there is room for it. So one of more names than there is room for is passed over whatever is in it,
    /// and none is where there is room beside those kept. A place below one passed over, a mount's own point among them, is
    /// hidden at its own spelling alone, and one that is not there, or is a link, not at all.
    /// </summary>
    private static (HashSet<Way> Kept, int Taken) Kept(IReadOnlyList<Way> roots, Dictionary<string, HollowedOpening> openings, HollowedBounds bounds, int? room)
    {
        var kept = new HashSet<Way>();
        var taken = openings.Values.Sum(Rule);
        var next = new PriorityQueue<Way, (bool Others, int Names)>();
        var passed = new PriorityQueue<Way, int>();

        Offer(roots);

        // One passed over is asked again once there is room: one kept frees what the rule of each place left out of it took.
        while (passed.TryPeek(out var way, out var takes) && taken + takes <= room ? passed.TryDequeue(out way, out _) : next.TryDequeue(out way, out _))
        {
            takes = way.Arguments - way.LeftOut.Sum(path => Rule(openings[path]));

            if (room is null || taken + takes <= room)
            {
                kept.Add(way);
                taken += takes;
                Offer(way.Next.Values);
            }
            else
            {
                passed.Enqueue(way, takes);
            }
        }

        foreach (var (way, _) in passed.UnorderedItems)
        {
            var why = way.Arguments > room
                ? $"'{way.Directory}' holds more names than {bounds.Mechanism} takes on one command line"
                : $"'{way.Directory}' holds {way.Listing.Names.Count} names, more than {bounds.Mechanism}'s command line has room for beside the others";

            foreach (var (path, _) in way.Below.Where(below => openings[below.Path].Why is null))
            {
                openings[path] = openings[path] is { Ruled: true } opening ? opening with { Covered = why } : openings[path] with { Why = why };
            }
        }

        return (kept, taken);

        void Offer(IEnumerable<Way> ways)
        {
            foreach (var way in ways.Where(way => !way.Empty && !way.Unread))
            {
                next.Enqueue(way, (!way.Below.Any(below => bounds.Own(openings[below.Path].Place)), way.Arguments));
            }
        }

        static int Rule(HollowedOpening opening) => opening.Ruled ? RuleArguments : 0;
    }

    /// <summary>
    /// The mount at <paramref name="root"/> made anew without what is below it, each directory on the way of <paramref name="kept"/>
    /// before what is in it, each left out whole for want of a look added to <paramref name="closed"/>. What this process may not look at, a link it may not read, and a name that is no UTF-8 are left out
    /// alone: the work, run as the same user, is given none of it to read.
    /// </summary>
    private static HollowedMount Made(WindowsListings listings, Way root, Dictionary<string, HollowedOpening> openings, HashSet<Way> kept, List<string> closed)
    {
        var entries = new List<HollowedEntry>();
        var leftOut = root.Below.Select(way => way.Path).Where(path => openings[path] is { Why: null, Covered: null }).ToList();
        var waiting = new Stack<Way>([root]);

        while (waiting.TryPop(out var at))
        {
            leftOut.AddRange(at.Unlisted.Select(way => way.Path));

            foreach (var name in at.Listing.Names)
            {
                var path = at.Listing.PathOf(name);
                var (kind, target) = listings.Look(at.Listing, name);

                if (at.Met.TryGetValue(name, out var met))
                {
                    if (kind is null || met.Any(one => one.Names.Length == 1))
                    {
                        continue;
                    }

                    if (at.Next.TryGetValue(name, out var below) && (below.Empty || kept.Contains(below)))
                    {
                        entries.Add(new HollowedEntry(path, HollowedAs.Way, null));

                        if (below.Empty)
                        {
                            leftOut.Add(path);
                        }
                        else
                        {
                            waiting.Push(below);
                        }

                        continue;
                    }

                    // One not looked at as the way was walked, and there by now: nothing was found below it to leave out.
                    if (below is null && met.Any(one => openings[one.Path] is { Why: null, Covered: null }))
                    {
                        leftOut.AddRange(met.Select(one => one.Path));
                        closed.Add(path);
                        continue;
                    }
                }

                if (kind == PathKind.Link)
                {
                    // Made again as the link it is: bound, what it leads to would stand here, the place left out in it.
                    if (target is not null)
                    {
                        entries.Add(new HollowedEntry(path, HollowedAs.Link, target));
                    }
                }
                else if (kind is PathKind.File or PathKind.Directory)
                {
                    entries.Add(new HollowedEntry(path, HollowedAs.Read, null));
                }
            }
        }

        return new HollowedMount(root.Directory, entries) { LeftOut = leftOut };
    }

    /// <summary>How many arguments a name takes on a command line at most: how it is made, what of, and where.</summary>
    private const int NameArguments = 3;

    /// <summary>How many arguments the rule of a place hidden at its own spelling takes at most, and a mount made anew beside its names.</summary>
    private const int RuleArguments = 4;

    /// <summary>One directory on the way to a place, a mount's point first.</summary>
    /// <param name="directory">The directory.</param>
    /// <param name="below">The paths below it that open a place, each with its names from here.</param>
    private sealed class Way(string directory, IReadOnlyList<(string Path, string[] Names)> below)
    {
        public string Directory => directory;

        public IReadOnlyList<(string Path, string[] Names)> Below => below;

        /// <summary>The directory it is in; null for a mount's point.</summary>
        public Way? Above { get; init; }

        /// <summary>Whether the work has no business in it, so it is empty inside and not listed.</summary>
        public bool Empty { get; set; }

        /// <summary>Whether it could not be listed, so it is read as it stands.</summary>
        public bool Unread { get; set; }

        /// <summary>What it lists.</summary>
        public WindowsListings.Listing Listing { get; set; } = WindowsListings.Listing.None;

        /// <summary>What is below each of its names that is on the way.</summary>
        public Dictionary<string, List<(string Path, string[] Names)>> Met { get; } = new(StringComparer.Ordinal);

        /// <summary>The directories in it that are on the way.</summary>
        public Dictionary<string, Way> Next { get; } = new(StringComparer.Ordinal);

        /// <summary>What is below a name it does not list.</summary>
        public List<(string Path, string[] Names)> Unlisted { get; } = [];

        /// <summary>The paths left out of it where it is made anew: a place in it, or one in a directory of it that is empty then.</summary>
        public IEnumerable<string> LeftOut
            => Met.Where(met => !Next.ContainsKey(met.Key)).SelectMany(met => met.Value.Where(one => one.Names.Length == 1)).Select(one => one.Path)
                .Concat(Next.Values.Where(way => way.Empty).SelectMany(way => way.Below).Select(one => one.Path))
                .Distinct(StringComparer.Ordinal);

        /// <summary>How many arguments it takes, a mount's point its own among them, and the names left out of it none.</summary>
        public int Arguments
            => (Above is null ? RuleArguments : 0) + (NameArguments * (Listing.Names.Count - Met.Count(met => !Next.ContainsKey(met.Key) && met.Value.Any(one => one.Names.Length == 1))));
    }

    /// <summary>A path on the Windows machine's files: the place the table of mounts names, and the one it really is.</summary>
    /// <param name="Path">The path.</param>
    /// <param name="Spelt">The place as its mount spells it; null where the table does not say.</param>
    /// <param name="Really">The place with its drive letters read as that machine tells them; null where that cannot be told.</param>
    /// <param name="Why">Why it cannot be told; null where it is.</param>
    internal sealed record Reached(string Path, string? Spelt, string? Really, string? Why)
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

/// <summary>What is told once for all the places asked of for one command line (<see cref="HollowedMounts.Of"/>).</summary>
internal sealed class HollowedOnce
{
    /// <summary>Each mount of the Windows machine's files, and what it opens there.</summary>
    public List<HollowedMounts.Reached>? Points { get; set; }

    /// <summary>What each directory a place is in opens there.</summary>
    public Dictionary<string, HollowedMounts.Reached> Above { get; } = new(StringComparer.Ordinal);
}

/// <summary>One path that opens a hidden place on the Windows machine's files (<see cref="HollowedMounts"/>).</summary>
/// <param name="Place">The place, as it was asked.</param>
/// <param name="Path">The path that opens it: its own, or that of another mount.</param>
/// <param name="Whole">Whether the path is a mount's own point, the whole of what it mounts being the place or in it: hidden where it is mounted.</param>
internal sealed record HollowedOpening(string Place, string Path, bool Whole)
{
    /// <summary>Why it is not held, as the end of a sentence; null where it is.</summary>
    public string? Why { get; init; }

    /// <summary>
    /// Why it is hidden at its own spelling alone, no mount being made anew without it: another spelling of a name on
    /// its way reads it. As the end of a sentence; null where it is hidden under every one, or is not held (<see cref="Why"/>).
    /// </summary>
    public string? Covered { get; init; }

    /// <summary>Whether nothing is there: held for what comes to be there while the work runs, by no rule of its own, which would find nothing to lie on.</summary>
    public bool Absent { get; init; }

    /// <summary>Whether a link is there, wherever it leads: left out by its name, by no rule of its own, which would lie where it leads - another opening, where that is a place.</summary>
    public bool Link { get; init; }

    /// <summary>Whether what is there has no rule of its own all the same: this process may not look at it, or something the work needs is in it.</summary>
    public bool Unruled { get; init; }

    /// <summary>Whether it is taken for the place by how its path ends alone, no better word being there.</summary>
    public bool Guessed { get; init; }

    /// <summary>Whether a rule of its own can lie on it.</summary>
    public bool Ruled => !(Absent || Link || Unruled);
}

/// <summary>A directory made anew of so many names that a start waits on them (<see cref="HollowedMounts.Slow"/>).</summary>
/// <param name="Directory">The directory.</param>
/// <param name="Names">How many it lists.</param>
/// <param name="Place">A path in it, or below it, that opens a hidden place.</param>
internal sealed record HollowedSlow(string Directory, int Names, string Place);

/// <summary>What bounds how mounts are made anew (<see cref="HollowedMounts.Of"/>).</summary>
/// <param name="Mechanism">The mechanism's name, as it is said.</param>
/// <param name="Arguments">How many arguments its command line has room for beside every other rule; null where it bounds none.</param>
/// <param name="Own">Whether a place is this user's own, held before the Windows machine's user's.</param>
/// <param name="Idle">Whether the work has no business in a directory, so it is hidden whole where a place is in it.</param>
internal sealed record HollowedBounds(string Mechanism, int? Arguments, Func<string, bool> Own, Func<string, bool> Idle);
