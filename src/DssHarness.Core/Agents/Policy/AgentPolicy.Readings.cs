using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The readings of a path the policy decides, read one segment at a time and kept one of each way they may stand: a path
/// whose segments may each be read as several names - a Windows short name as every guarded name it may shorten
/// (<see cref="WindowsNames.Lengthenings"/>) - has readings past counting, and every decision of one asks the same few
/// things of it, so two readings that stand alike to every one of them are decided alike, and one of them is decided.
/// </summary>
/// <remarks>
/// <para>
/// What every decision of a path asks of it (<see cref="Placed"/>): where it stands to each place the policy guards, roots
/// and reaches (<see cref="Tracked"/>) - the place itself, one that holds it, one it holds, one beside it - which for a path
/// that is neither one of them, nor holds one, nor is on the disk is where the nearest of its directories that is stands to
/// them, the path lying beneath that one by names nothing guards; whether a name beneath that one is <c>.git</c> or a
/// Windows device, and where; where it resolves, read alike; and
/// for a file tool, where each path rule, worktree rule, protected path and step write stands to it, read a segment at a
/// time as the rule's pattern reads a path (<see cref="GlobPattern.Next"/>, and over the key a refusal compares names by,
/// <see cref="GlobPattern.NextRefused"/>). Two readings alike in all of it are alike to
/// every decision: the first, in the order the readings are spelled, is decided, and a refusal of any of them is a refusal
/// of it, said in its words.
/// </para>
/// <para>
/// What it costs: each segment's names against the ways the readings before it stand - at most one way for each place a
/// path may be and each depth and index of the names it holds - so a path of n segments of k names each is read in time
/// polynomial in n and k, never k^n.
/// </para>
/// </remarks>
public sealed partial class AgentPolicy
{
    /// <summary>Every place a decision of a path compares it with, by its key (<see cref="Placed"/>).</summary>
    private IReadOnlyList<RefusingKey>? _tracked;

    /// <summary>
    /// Every place a decision of a path compares it with, each by the key a refusal compares it by
    /// (<see cref="PathCase.Refusing"/>), once: the places no action reaches, the tool's state, every tree and its
    /// <c>.git</c>, every root, the working directory and the reporter's root - one of them, a directory that holds one, or
    /// one on the disk is a place a reading is read at as it is spelled.
    /// </summary>
    private IReadOnlyList<RefusingKey> Tracked => _tracked ??=
    [
        .. new[]
        {
            _unreachable.SelectMany(kind => kind.Places), _state, _gitTrees, _gitTrees.Select(tree => Path.Combine(tree, ".git")),
            _allRoots, _readRoots, _refusalReadRoots, _writableRoots, [_workingRoot, _ground.WorkingDirectory],
            new[] { _reporterRoot, _resolvedReporterRoot }.OfType<string>(),
        }.SelectMany(places => places).Select(place => PathCase.Refusing(Whole(place))).Distinct(),
    ];

    /// <summary>Every pattern a <c>Read</c> decision of a path matches a path by, with the root it is matched beneath and how it matches a name (<see cref="Matcher"/>).</summary>
    private IReadOnlyList<Matcher>? _readMatchers;

    /// <summary>Every pattern a write of a path matches a path by, with the root it is matched beneath and how names compare, as <see cref="_readMatchers"/> holds them.</summary>
    private IReadOnlyList<Matcher>? _writeMatchers;

    /// <summary>
    /// The patterns a read of a path (<see cref="Read"/>) is decided by: each <c>Read</c> rule's path
    /// pattern beneath the roots its verb reads. The readings such a decision keeps one of each way of
    /// (<see cref="Lengthenings"/>) are keyed by where these stand and no other pattern, for no other pattern is asked of
    /// the readings a read decides - so the ways a write's patterns alone would tell apart, a read never spells apart.
    /// </summary>
    private IReadOnlyList<Matcher> ReadMatchers => _readMatchers ??=
    [
        .. _rules.Where(pair => pair.Rule.PathPattern is not null && pair.Rule.Verb is AgentRuleVerb.Read)
            .SelectMany(pair => _refusalReadRoots.Select(root => Matcher.Refusing(pair.Rule.PathPattern!, root))),
    ];

    /// <summary>
    /// The patterns a write of a path (<see cref="Write"/>) is decided by: each <c>Write</c> rule's path pattern beneath
    /// every root, the worktree rules and protected paths beneath every root, each matched over the key a refusal compares
    /// names by, and the step's writes beneath every root and its worktree, each as the root's file system compares names
    /// (<see cref="Permits"/>) - never a <c>Read</c> rule's, which no write's decision asks of the readings it decides.
    /// </summary>
    private IReadOnlyList<Matcher> WriteMatchers => _writeMatchers ??=
    [
        .. _rules.Where(pair => pair.Rule.PathPattern is not null && pair.Rule.Verb is AgentRuleVerb.Write)
            .SelectMany(pair => _allRoots.Select(root => Matcher.Refusing(pair.Rule.PathPattern!, root))),
        .. _worktreePolicyWrites.Concat(_protectedPaths).SelectMany(pair => _allRoots.Select(root => Matcher.Refusing(pair.Pattern, root))),
        .. _writes.SelectMany(pair => _allRoots.Append(_workingRoot).Select(root => Matcher.Permitting(pair.Pattern, root, Permits(root)))),
    ];

    /// <summary>
    /// Where a path stands to every decision of it, read from its root a segment at a time: a place one of them names, holds
    /// or the disk holds, by its spelling; past the nearest such directory, the <paramref name="Anchor"/>, by what its names
    /// beneath it are - how many, at which of them the first <c>.git</c> stands, and which are Windows devices. Nothing
    /// beneath a directory that is not on the disk is, and none of those names is a place compared, so two paths alike in all
    /// of it stand alike to each place compared, and to each place a step back from them reaches.
    /// </summary>
    /// <param name="Path">The path, as spelled.</param>
    /// <param name="Anchor">The nearest directory of it that is a place compared, holds one, or is on the disk; null where the path itself is.</param>
    /// <param name="Depth">How many names lie beneath the anchor; 0 beneath one for a path that stands apart from every other (<see cref="Apart"/>).</param>
    /// <param name="FirstGit">Where the first <c>.git</c> beneath the anchor stands, counted from 1; 0 where none.</param>
    /// <param name="Devices">Where each Windows device's name stands, joined by commas.</param>
    private readonly record struct Placed(string Path, string? Anchor, int Depth, int FirstGit, string Devices)
    {
        /// <summary>Whether the path stands apart from every other (<see cref="Apart"/>): no place can be told of it.</summary>
        public bool StandsApart => Anchor is not null && Depth == 0;

        /// <summary>
        /// The text two paths standing alike share: the path itself where it is a place compared, holds one or is on the
        /// disk, and where it stands apart from every other; else what its names beneath the anchor are.
        /// </summary>
        public string Key => Anchor is null ? "C" + Path
            : StandsApart ? "X" + Path
            : $"O{Depth}|{FirstGit}|{Devices}|{Anchor}";
    }

    /// <summary>One reading being read: its text so far, where it stands and where it resolves, and - for a file tool - where each of its patterns stands to both.</summary>
    private sealed record Reading(string Text, Placed Asked, Placed Resolved, IReadOnlyList<GlobPattern.Progress?>? AskedRules, IReadOnlyList<GlobPattern.Progress?>? ResolvedRules)
    {
        /// <summary>What two readings standing alike to every decision share (<see cref="Placed"/>), spelled once.</summary>
        public string Key => _key ??= Asked.Anchor is null
            ? Asked.Key
            : string.Join('\n', [Asked.Key, Resolved.Key, Rules(AskedRules), Rules(ResolvedRules)]);

        /// <summary><see cref="Key"/>, built once: a reading asked of the decisions again answers with what it spelled first.</summary>
        private string? _key;

        /// <summary>Whether the reading stands and resolves alike (<see cref="AgentPolicy.Stepped"/>): its two sides step as one, asked once.</summary>
        public bool Alike => _alike ??= Resolved.Equals(Asked) && Rules(ResolvedRules) == Rules(AskedRules);

        /// <summary><see cref="Alike"/>, read once.</summary>
        private bool? _alike;

        private static string Rules(IReadOnlyList<GlobPattern.Progress?>? rules)
            => rules is null ? string.Empty : string.Join(';', rules.Select(rule => rule is { } stands ? $"{stands.Places}/{(stands.MatchedAbove ? 1 : 0)}{(stands.MatchedHere ? 1 : 0)}" : "-"));
    }

    /// <summary>
    /// <paramref name="whole"/>, and every reading of it a short name gives (<see cref="WindowsNames.Lengthened"/>) that
    /// stands to some decision as none before it does: the readings read a segment at a time from its root, each segment's
    /// names against each way the readings before it stand, one reading kept of each way - the first spelled, so the path
    /// itself comes first and a refusal of any reading is said of the first one refused.
    /// </summary>
    /// <param name="whole">A whole path, made plain (<see cref="Plain"/>).</param>
    /// <param name="matchers">The patterns the decision asking matches a path by, so where each stands to a reading tells two apart; null where none does.</param>
    private IReadOnlyList<string> Lengthenings(string whole, IReadOnlyList<Matcher>? matchers)
    {
        var parts = WindowsNames.Lengthenings(whole, _guardedNames);
        var first = 0;

        while (first < parts.Count && parts[first].Count == 1)
        {
            first++;
        }

        if (first == parts.Count)
        {
            return [whole];
        }

        var start = string.Concat(parts.Take(first).Select(part => part[0]));
        List<Reading> readings = [Began(start, matchers)];

        foreach (var part in parts.Skip(first))
        {
            // A run of separators joins what follows: no decision reads it.
            if (part[0].Length > 0 && part[0].All(character => character is '/' or '\\'))
            {
                readings = [.. readings.Select(reading => reading with { Text = reading.Text + part[0] })];
                continue;
            }

            var ways = new HashSet<string>(StringComparer.Ordinal);
            var next = new List<Reading>();

            foreach (var reading in readings)
            {
                foreach (var name in part)
                {
                    if (Stepped(reading, name, matchers) is var stepped && ways.Add(stepped.Key))
                    {
                        next.Add(stepped);
                    }
                }
            }

            readings = next;
        }

        return [.. readings.Select(reading => reading.Text)];
    }

    /// <summary>A reading of <paramref name="start"/>, the path's text before its first name that may be read as another, where it stands read from its root.</summary>
    private Reading Began(string start, IReadOnlyList<Matcher>? matchers)
    {
        var path = Path.TrimEndingDirectorySeparator(start);

        return Stood(start, Classified(path), matchers);
    }

    /// <summary>A reading of a path that stands where <paramref name="asked"/> says: where it resolves read anew, and its patterns' standing read whole.</summary>
    private Reading Stood(string text, Placed asked, IReadOnlyList<Matcher>? matchers)
    {
        var resolved = ResolvedPlace(asked.Path);

        return new Reading(text, asked, resolved, RulesAt(matchers, asked.Path), RulesAt(matchers, resolved.Path));
    }

    /// <summary>
    /// <paramref name="reading"/> with <paramref name="name"/> its next segment: where it stands read anew while it is a place
    /// compared, and past one stepped a name further - where it resolves, and each pattern's standing, alike. A reading that
    /// stands and resolves alike steps its two sides as one: both are asked of the disk's answer once.
    /// </summary>
    private Reading Stepped(Reading reading, string name, IReadOnlyList<Matcher>? matchers)
    {
        var text = reading.Text + name;
        var asked = Advanced(reading.Asked, name, Path.TrimEndingDirectorySeparator(text));

        // A place compared is read whole; past one, where it resolves and each pattern's standing step a name on.
        return asked.Anchor is null
            ? Stood(text, asked, matchers)
            : new Reading(
                text,
                asked,
                reading.Alike ? asked : Advanced(reading.Resolved, name, Path.Join(reading.Resolved.Path, name)),
                Next(matchers, reading.AskedRules!, name),
                reading.Alike ? Next(matchers, reading.AskedRules!, name) : Next(matchers, reading.ResolvedRules!, name));
    }

    /// <summary>Each pattern's standing a segment further on (<see cref="Matcher.Step"/>): one the path is not beneath the root of stays so.</summary>
    private IReadOnlyList<GlobPattern.Progress?> Next(IReadOnlyList<Matcher>? matchers, IReadOnlyList<GlobPattern.Progress?> standing, string name)
        => matchers is null ? [] : [.. matchers.Select((matcher, at) => standing[at] is { } stands ? matcher.Step(stands, name) : (GlobPattern.Progress?)null)];

    /// <summary>
    /// Where each pattern stands to <paramref name="path"/>, read whole: begun at its root, stepped through each segment of
    /// the path beneath it; null where the path is neither its root nor beneath it. Readings are read on Windows alone (a
    /// short name's, <see cref="Lengthenings"/>), where no path has a second name by macOS's data volume, so the path's
    /// own is the one it stands by.
    /// </summary>
    private IReadOnlyList<GlobPattern.Progress?> RulesAt(IReadOnlyList<Matcher>? matchers, string path)
        => matchers is null ? [] : [.. matchers.Select(matcher =>
        {
            if (RefusingBeneathOf(matcher.Root, path).FirstOrDefault() is { } relative)
            {
                var stands = matcher.Pattern.Begin();

                foreach (var segment in relative.Split('/'))
                {
                    stands = matcher.Step(stands, segment);
                }

                return stands;
            }

            return RefusingAtOrBelowOf(matcher.Root, path) ? matcher.Pattern.Begin() : (GlobPattern.Progress?)null;
        })];

    /// <summary>
    /// Where <paramref name="path"/> resolves, standing as <see cref="Classified"/> reads it; where it does not resolve as a
    /// place - a device, a path this cannot read - its own text, standing apart from every other.
    /// </summary>
    private Placed ResolvedPlace(string path)
    {
        try
        {
            return Classified(Resolved(path));
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Unresolved(path, exception);
        }
    }

    /// <summary>
    /// Where <paramref name="path"/> stands where it could not be resolved (<paramref name="unresolved"/>: a path or a command
    /// this cannot read, a file system that would not answer, or a place the walk could not see past): apart from every
    /// other, as its own text (<see cref="Apart"/>), which no rule naming another place reaches. The one receiver of such a
    /// place in a path's reading: it is answered here, never raised.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="unresolved">What stopped its resolving.</param>
    private static Placed Unresolved(string path, Exception unresolved) => Apart(path);

    /// <summary><paramref name="path"/>'s own text, standing apart from every other: where no place can be told of it.</summary>
    private static Placed Apart(string path) => new(path, Anchor: path, 0, 0, string.Empty);

    /// <summary>
    /// Where <paramref name="path"/> stands (<see cref="Placed"/>), read from its root as this system reads it
    /// (<see cref="PlatformPaths.Root"/>) a segment at a time, its names parted by this system's separators
    /// (<see cref="PathContainment.Separators"/>); apart from every other where its text cannot place that root.
    /// </summary>
    private Placed Classified(string path)
    {
        if (PlatformPaths.Root(path) is not { } root)
        {
            return Apart(path);
        }

        var placed = new Placed(root, null, 0, 0, string.Empty);
        var at = root.Length;

        while (at < path.Length)
        {
            var end = path.IndexOfAny(PathContainment.Separators, at);
            var segment = end < 0 ? path[at..] : path[at..end];

            if (segment.Length > 0)
            {
                placed = Advanced(placed, segment, end < 0 ? path : path[..end]);
            }

            if (end < 0)
            {
                break;
            }

            at = end + 1;
        }

        return placed;
    }

    /// <summary>
    /// Where a path stands once <paramref name="name"/> is read after <paramref name="placed"/>, <paramref name="path"/> the
    /// path so far: a place compared, or one that holds one or is on the disk, by its spelling; past the last such, by what
    /// its names beneath it are; apart from every other, however far it is read, where it stood apart.
    /// </summary>
    private Placed Advanced(Placed placed, string name, string path)
    {
        if (placed.StandsApart)
        {
            return Apart(path);
        }

        if (placed.Anchor is null)
        {
            return Compared(path)
                ? placed with { Path = path }
                : new Placed(path, placed.Path, 1, IsGit(name) ? 1 : 0, IsDeviceName(name) ? "1" : string.Empty);
        }

        var depth = placed.Depth + 1;

        return new Placed(
            path,
            placed.Anchor,
            depth,
            placed.FirstGit > 0 ? placed.FirstGit : IsGit(name) ? depth : 0,
            IsDeviceName(name) ? (placed.Devices.Length > 0 ? placed.Devices + "," : string.Empty) + depth : placed.Devices);
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a place a decision compares a path with or holds one, by the key a refusal
    /// compares by, or is on the disk - read at as it is spelled.
    /// </summary>
    private bool Compared(string path)
    {
        var keyed = PathCase.Refusing(Whole(path));

        if (Tracked.Any(place => PathCase.RefusingAtOrBelow(keyed, place)))
        {
            return true;
        }

        try
        {
            return KindAt(path) is not PathKind.None;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A name the system cannot hold is on no disk.
            return false;
        }
    }

    /// <summary>Whether <paramref name="name"/> is git's own directory's, as a refusal compares names: by its key (<see cref="PathCase.Refusing"/>).</summary>
    private static bool IsGit(string name) => string.Equals(PathCase.Refusing(name).Text, ".git", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="name"/> is a Windows device's, on Windows.</summary>
    private bool IsDeviceName(string name) => OnWindows && IsDevice(name);

    /// <summary>
    /// A pattern a decision of a path matches it by, the root it is matched beneath, and how it matches a name - the one
    /// owner of that choice: over the key a refusal compares names by where it refuses (<see cref="Refusing"/>,
    /// <see cref="GlobPattern.NextRefused"/>), as its root's file system compares them where it lets something through
    /// (<see cref="Permitting"/>, <see cref="GlobPattern.Next"/>).
    /// </summary>
    private sealed class Matcher
    {
        /// <summary>How names compare where the pattern lets something through; null where it refuses.</summary>
        private readonly StringComparison? _permitting;

        private Matcher(GlobPattern pattern, string root, StringComparison? permitting)
        {
            Pattern = pattern;
            Root = root;
            _permitting = permitting;
        }

        /// <summary>The pattern.</summary>
        public GlobPattern Pattern { get; }

        /// <summary>The root it is matched beneath.</summary>
        public string Root { get; }

        /// <summary>A pattern that refuses, matched beneath <paramref name="root"/> over the key a refusal compares names by.</summary>
        /// <param name="pattern">The pattern.</param>
        /// <param name="root">The root it is matched beneath.</param>
        public static Matcher Refusing(GlobPattern pattern, string root) => new(pattern, root, null);

        /// <summary>A pattern that lets something through, matched beneath <paramref name="root"/> as its file system compares names.</summary>
        /// <param name="pattern">The pattern.</param>
        /// <param name="root">The root it is matched beneath.</param>
        /// <param name="comparison">How the root's file system compares names.</param>
        public static Matcher Permitting(GlobPattern pattern, string root, StringComparison comparison) => new(pattern, root, comparison);

        /// <summary>Where the pattern stands once <paramref name="name"/> is read after <paramref name="stands"/>, matched as this matcher matches a name.</summary>
        /// <param name="stands">Where it stood.</param>
        /// <param name="name">The name read.</param>
        public GlobPattern.Progress Step(GlobPattern.Progress stands, string name)
            => _permitting is { } comparison ? Pattern.Next(stands, name, comparison) : Pattern.NextRefused(stands, name);
    }
}
