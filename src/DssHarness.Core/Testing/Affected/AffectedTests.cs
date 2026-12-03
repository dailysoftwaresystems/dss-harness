using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// The tests a work item's own changes affect, leg by leg: the one owner of how the codebase graph's answer becomes the
/// units each leg runs. It knows two contracts and no language or runner by name - what the graph says a change reaches
/// (<see cref="CodebaseAffected"/>), and what a runner's strategy says of its own listing
/// (<see cref="ITestShardStrategy.Holding"/>, <see cref="ITestShardStrategy.Frameworks"/>,
/// <see cref="ITestShardStrategy.RunsPrograms"/>) - so a new language or runner is a new implementation that simply works.
/// It spends no model tokens and starts no process.
/// </summary>
/// <remarks>
/// <para>
/// A doubt adds tests and never takes one away. Where what a change affects cannot be told, the graph adds the tests of
/// its projects; where even that cannot be told - a doubt no project bounds, a test of the leg's runner no unit of its
/// listing holds, a program its units run where nothing says which, a runner no strategy serves, no graph at all - every
/// test of the leg runs, and the leg says what made it so. Nothing is capped: every test reached and every unit holding one
/// is chosen, each once - a group of units that run in one process chosen once, however many of its tests are reached - in
/// work linear in the tests, the units and what is chosen.
/// </para>
/// <para>
/// The units named for an item - by its plan, its builder, a check - never come from the graph: they are the ask's
/// (<see cref="AffectedAsk.Named"/>), and the leg's runner, given them together as the step's filter is given, says which
/// of its units they name. They join the units chosen here, so a test is run once; a name the runner is known to list
/// nothing for is said on the leg, and so are those of which that is not known.
/// </para>
/// </remarks>
public static class AffectedTests
{
    /// <summary>Why it is not known whether a leg's runner lists anything for a unit named for the item that it was never given.</summary>
    private const string NotListed = "its runner was not given it to list";

    /// <summary>
    /// The graph's answer in the selection's words: its tests, those its doubts add, its doubts with the tests each adds,
    /// each change read in full that reaches no test with all it reached, the programs reached, and every change asked of.
    /// </summary>
    /// <param name="affected">What the graph says the changes affect, the doubts given of what could not be told among them.</param>
    public static AffectedAnswer Of(CodebaseAffected affected)
    {
        ArgumentNullException.ThrowIfNull(affected);

        var added = new Dictionary<GraphAffectedDoubt, List<string>>();
        var unbounded = affected.Unbounded.ToHashSet();

        foreach (var test in affected.Tests.Concat(affected.DoubtTests))
        {
            foreach (var doubt in affected.DoubtsOf(test))
            {
                if (!added.TryGetValue(doubt, out var tests))
                {
                    added[doubt] = tests = [];
                }

                tests.Add(test.Id);
            }
        }

        return new AffectedAnswer(
            [.. affected.Tests.Select(test => Reach(affected, test))],
            [.. affected.DoubtTests.Select(test => Reach(affected, test))],
            [.. affected.Doubts.Select(doubt => AffectedDoubt.Of(doubt, added.TryGetValue(doubt, out var tests) ? [.. tests.Distinct(StringComparer.Ordinal)] : [], unbounded.Contains(doubt)))],
            [.. affected.Untested.Select(change => new AffectedUntested(AffectedChange.Of(change), [.. affected.ReachedBy(change).Select(AffectedStep.Of)]))],
            [.. affected.Programs.Select(program => new AffectedProgram(program, [.. affected.PathOf(program).Select(AffectedStep.Of)]))],
            [.. affected.Changes.Distinct().Select(AffectedChange.Of)]);
    }

    /// <summary>
    /// The doubt that leaves every test of a leg <paramref name="strategy"/> serves whole for <paramref name="ask"/> alone,
    /// before anything of the leg is listed: a doubt of the ask no project bounds, or a program the changes reach where the
    /// leg's units run programs, for nothing says which unit runs which. <see langword="null"/> where only the leg's listing
    /// can tell what it runs - which is then listed, and nothing else is until it is.
    /// </summary>
    /// <param name="ask">The item's ask.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    public static AffectedDoubt? WholeBy(AffectedAsk ask, ITestShardStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(strategy);

        return DoubtsOf(ask, strategy).FirstOrDefault(doubt => doubt.Unbounded);
    }

    /// <summary>
    /// The units <paramref name="leg"/> runs for <paramref name="ask"/>, as <paramref name="strategy"/> - the one that serves
    /// its runner - says which of <paramref name="listing"/>'s units hold each test, those the changes reach first, then
    /// those a doubt adds. Each unit a test is held by is chosen once, in the listing's order, with the units it must run in
    /// one process with (<see cref="TestUnit.Together"/>), each group once; only a unit of the listing is ever chosen. A
    /// test held by none is passed over where it is of a framework the leg's runner does not run - another leg's - and
    /// otherwise leaves the leg in doubt; so does what leaves it whole before it is listed (<see cref="WholeBy"/>). A leg in
    /// doubt runs whole, saying why. The work is a step for each unit indexed, each test asked of, each unit that holds it,
    /// each change that reaches it there and each unit of a group chosen (<see cref="Work.Step"/>): linear in what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">
    /// What it listed of the leg's own build, its command as its tests run: every unit that command chooses, with what the
    /// leg's settings leave out left out. <see langword="null"/> where the ask alone leaves the leg whole
    /// (<see cref="WholeBy"/>), which is then not listed.
    /// </param>
    /// <param name="named">
    /// What it listed of the units named for the item, given them together as the step's filter is given;
    /// <see langword="null"/> where it was not asked them: none was named, or it could not be.
    /// </param>
    /// <param name="namedBy">
    /// What each name alone chooses of <paramref name="named"/>, as the strategy reads its runner's filter
    /// (<see cref="ITestShardStrategy.Named"/>); given with <paramref name="named"/>, and asked only of several names whose
    /// listing holds something.
    /// </param>
    /// <param name="unnamed">
    /// Why the leg's runner cannot be given the units named for the item as its filter, where it cannot: none is listed,
    /// each is not known with that why, and the leg runs whole, so each runs.
    /// </param>
    /// <param name="narrowed">
    /// Whether the leg's settings leave tests out of what its command runs - its excludes, its labels, a host's own - so a
    /// test no unit of <paramref name="listing"/> holds may be one they leave out, which its doubt says.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="listing"/> is not given, and the ask alone does not leave the leg whole; or <paramref name="named"/> is
    /// given without <paramref name="namedBy"/>.
    /// </exception>
    public static AffectedLeg Units(
        string leg,
        AffectedAsk ask,
        ITestShardStrategy strategy,
        TestListing? listing,
        TestListing? named = null,
        Func<string, NamedChoice>? namedBy = null,
        string? unnamed = null,
        bool narrowed = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(strategy);

        if (named is not null && namedBy is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given what its runner listed of the units named for the item, and not what each chose of it.", nameof(namedBy));
        }

        var doubts = DoubtsOf(ask, strategy);
        var (unlisted, untold) = NamesOf(ask, named, namedBy, unnamed);

        if (unnamed is not null)
        {
            doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, $"{strategy.Runner} cannot be given the units named for its work item as its filter: {unnamed}") { Unbounded = true });
        }

        IReadOnlyList<string> programs = [.. ask.Answer.Programs.Select(program => program.Id)];

        if (doubts.FirstOrDefault(doubt => doubt.Unbounded) is { } before)
        {
            return new AffectedLeg(leg, listing?.Units.Count ?? 0, [], doubts, true, programs) { WholeBecause = before.Said, Unlisted = unlisted, Untold = untold };
        }

        if (listing is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given no listing, and its ask alone does not leave it whole.", nameof(listing));
        }

        // Only a unit of the listing is ever chosen, by itself: a strategy's answer is held to it. Each group of units that run
        // in one process, by the places of its units.
        var units = listing.Units;
        var place = new Dictionary<TestUnit, int>(ReferenceEqualityComparer.Instance);
        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);

        for (var at = 0; at < units.Count; at++)
        {
            Work.Step();

            var unit = units[at];

            if (place.TryAdd(unit, at) && unit.Together is { } key)
            {
                if (!groups.TryGetValue(key, out var group))
                {
                    groups[key] = group = new Group();
                }

                group.Places.Add(at);
            }
        }

        var chosen = new Choosing?[units.Count];
        var elsewhere = new List<string>();

        // Units of one name are one choice: the leg's line names a unit by its name, and the runner's filter is given the
        // name, which runs every unit of it - so their tests and changes are one unit's (AffectedLeg.Problem holds it).
        var byName = new Dictionary<string, Choosing>(StringComparer.Ordinal);

        Choosing Named(int at, string source, IReadOnlyList<AffectedStep> path)
            => byName.TryGetValue(units[at].Name, out var same) ? same : byName[units[at].Name] = new Choosing(units[at], source, path);

        // A unit chosen, and the group it runs in with it, once: the group's other units hold no test of theirs for it.
        Choosing Choose(int at, string source, IReadOnlyList<AffectedStep> path)
        {
            var choosing = chosen[at] ??= Named(at, source, path);

            if (units[at].Together is { } key && groups[key] is { Chosen: false } group)
            {
                group.Chosen = true;

                foreach (var other in group.Places)
                {
                    Work.Step();
                    chosen[other] ??= Named(other, source, path);
                }
            }

            return choosing;
        }

        foreach (var (reach, source) in ask.Answer.Tests.Select(one => (one, AffectedSources.Changes))
            .Concat(ask.Answer.DoubtTests.Select(one => (one, AffectedSources.Doubt))))
        {
            Work.Step();

            var held = strategy.Holding(listing, reach.Test).Where(place.ContainsKey).ToHashSet<TestUnit>(ReferenceEqualityComparer.Instance);

            if (held.Count == 0)
            {
                if (IsElsewhere(strategy, reach.Test))
                {
                    elsewhere.Add(reach.Test.Id);
                }
                else
                {
                    var left = narrowed ? " - the leg's excludes, labels or a host's remoteExcludes may leave it out of what its command runs" : string.Empty;
                    doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Match, reach.Test.Path, $"no unit {strategy.Runner} listed holds the test '{reach.Test.Qualified}'{left}") { Id = reach.Test.Id, Tests = [reach.Test.Id], Unbounded = true });
                }

                continue;
            }

            foreach (var unit in held)
            {
                Work.Step();

                var choosing = Choose(place[unit], source, reach.Path);

                choosing.Holds(reach.Test.Id);
                choosing.SelectedBy(reach.Changes);
            }
        }

        // The units its runner lists for the names given for the item, each of the leg's own listing by its name, with the
        // units it must run in one process with. A unit it lists that the leg's own listing does not hold leaves the leg in
        // doubt, as a test no unit holds does.
        foreach (var unit in named?.Units ?? [])
        {
            Work.Step();

            var mine = ListingIndex.Named(listing, unit.Name).ToList();

            if (mine.Count == 0)
            {
                doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Match, unit.Source ?? string.Empty, $"{strategy.Runner} lists the unit '{unit.Name}' for the units named for the item, and not among every unit of the leg") { Unbounded = true });
                continue;
            }

            foreach (var own in mine)
            {
                Work.Step();
                Choose(place[own], AffectedSources.Named, []);
            }
        }

        var whole = doubts.FirstOrDefault(doubt => doubt.Unbounded);

        return new AffectedLeg(leg, units.Count, [.. chosen.OfType<Choosing>().Distinct().Select(one => one.Unit())], doubts, whole is not null, programs)
        {
            WholeBecause = whole?.Said,
            Elsewhere = [.. elsewhere.Distinct(StringComparer.Ordinal)],
            Unlisted = unlisted,
            Untold = untold,
        };
    }

    /// <summary>
    /// The leg <paramref name="leg"/>, whose runner is given no choice of its tests for <paramref name="ask"/> - no one
    /// strategy of this build serves it, it cannot be given one, or it could not list its tests: nothing says which of them
    /// the changes reach, so it runs whole, saying why - never fewer. Whether its runner lists anything for the units named
    /// for the item is not known, for they were not listed.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask.</param>
    /// <param name="why">Why its runner is given no choice, as a clause.</param>
    public static AffectedLeg Unserved(string leg, AffectedAsk ask, string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        var runner = new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, why) { Unbounded = true };

        return new AffectedLeg(leg, 0, [], [.. ask.Answer.Doubts, runner], true, [.. ask.Answer.Programs.Select(program => program.Id)])
        {
            WholeBecause = runner.Said,
            Untold = [.. ask.Named.Select(named => new AffectedUntold(named.Unit, NotListed))],
        };
    }

    /// <summary>
    /// The units <paramref name="leg"/> runs to run <paramref name="again"/>'s red tests again, of <paramref name="listing"/> -
    /// what its runner listed on the leg's own build, as its command runs its tests: each red test is found in it by the one
    /// rule a test a report named is (<see cref="ShardedTests.UnitOf"/>), each unit that holds one chosen once, in the
    /// listing's order, with the red tests it holds and the units it must run in one process with
    /// (<see cref="TestUnit.Together"/>); a red test no unit holds is absent, and never given to the runner. A step for each
    /// unit indexed, each red test, and each unit of a group chosen (<see cref="Work.Step"/>): linear in what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="again">The red tests to run again.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">What it listed of the leg's own build.</param>
    public static AffectedLeg Again(string leg, AgainAsk again, ITestShardStrategy strategy, TestListing listing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(again);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(listing);

        var unitOf = ShardedTests.UnitsOf(listing);
        var held = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var seen = new HashSet<(string Unit, string Test)>();
        var absent = new List<string>();
        var gone = new HashSet<string>(StringComparer.Ordinal);

        foreach (var test in again.Tests)
        {
            Work.Step();

            if (ShardedTests.UnitOf(strategy, unitOf, test.Reported()) is not { } unit)
            {
                if (gone.Add(test.Name))
                {
                    absent.Add(test.Name);
                }

                continue;
            }

            if (!held.TryGetValue(unit, out var tests))
            {
                held[unit] = tests = [];
            }

            if (seen.Add((unit, test.Name)))
            {
                tests.Add(test.Name);
            }
        }

        // The groups of units that run in one process: a unit chosen brings each other of its group.
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var unit in listing.Units)
        {
            Work.Step();

            if (unit.Together is { } key)
            {
                if (!groups.TryGetValue(key, out var group))
                {
                    groups[key] = group = [];
                }

                group.Add(unit.Name);
            }
        }

        var chosen = new HashSet<string>(held.Keys, StringComparer.Ordinal);

        foreach (var unit in listing.Units)
        {
            if (held.ContainsKey(unit.Name) && unit.Together is { } key && groups.Remove(key, out var group))
            {
                foreach (var other in group)
                {
                    Work.Step();
                    chosen.Add(other);
                }
            }
        }

        var named = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<AffectedUnit> units =
        [
            .. listing.Units
                .Where(unit => chosen.Contains(unit.Name) && named.Add(unit.Name))
                .Select(unit => new AffectedUnit(unit.Name, AffectedSources.Again, held.TryGetValue(unit.Name, out var tests) ? [.. tests] : [], [], [])),
        ];

        return new AffectedLeg(leg, listing.Units.Count, units, [], false, []) { Again = true, Absent = absent };
    }

    /// <summary>
    /// The leg <paramref name="leg"/> run whole to run its red tests again, saying why: the leg itself is the one red test
    /// (<see cref="AgainAsk.ItsLeg"/>), no one strategy serves its runner, or it could not list its tests - what its reports
    /// then say of each red test is how it came out.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="why">Why it runs whole, as a clause.</param>
    /// <param name="listed">How many units its runner listed; 0 where it was not listed.</param>
    public static AffectedLeg AgainWhole(string leg, string why, int listed = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return new AffectedLeg(leg, listed, [], [], true, []) { WholeBecause = why, Again = true };
    }

    /// <summary>
    /// Whether <paramref name="test"/>, which no unit holds, is of a framework the runner <paramref name="strategy"/> serves
    /// does not run - so another leg's, and no doubt here: the graph names its frameworks and the strategy its own, and they
    /// share none. Where either names none, it may be this leg's, and is not passed over.
    /// </summary>
    internal static bool IsElsewhere(ITestShardStrategy strategy, AffectedTest test)
        => test.Frameworks.Count > 0
            && strategy.Frameworks.Count > 0
            && !test.Frameworks.Intersect(strategy.Frameworks, StringComparer.Ordinal).Any();

    /// <summary>
    /// The ask's doubts for a leg <paramref name="strategy"/> serves, each once: its own, then a program the changes reach where
    /// the leg's units run programs (<see cref="ITestShardStrategy.RunsPrograms"/>), for nothing says which unit runs which.
    /// </summary>
    private static List<AffectedDoubt> DoubtsOf(AffectedAsk ask, ITestShardStrategy strategy)
    {
        var doubts = new List<AffectedDoubt>(ask.Answer.Doubts);

        if (strategy.RunsPrograms)
        {
            doubts.AddRange(ask.Answer.Programs.Select(program =>
                new AffectedDoubt(AffectedDoubtKinds.Program, string.Empty, $"the changes reach the program '{program.Id}', and nothing says which unit {strategy.Runner} listed runs it") { Id = program.Id, Unbounded = true }));
        }

        return doubts;
    }

    /// <summary>
    /// Of the units named for the item, those the leg's runner is known to list nothing for, and those of which that is not
    /// known, with why, from what it listed of them together (<paramref name="named"/>): every name, where it listed nothing;
    /// none, where it listed something for the one name given; and of several, what each chose as the strategy reads its
    /// runner's filter (<paramref name="namedBy"/>) - one it reads that chose nothing listed nothing, and one it does not read
    /// is not known. Where it was not asked them, none is known. A step for each name read (<see cref="Work.Step"/>).
    /// </summary>
    private static (IReadOnlyList<string> Unlisted, IReadOnlyList<AffectedUntold> Untold) NamesOf(AffectedAsk ask, TestListing? named, Func<string, NamedChoice>? namedBy, string? unnamed)
    {
        IReadOnlyList<string> names = [.. ask.Named.Select(one => one.Unit)];

        if (names.Count == 0 || named is null || namedBy is null)
        {
            return ([], [.. names.Select(name => new AffectedUntold(name, unnamed is null ? NotListed : $"its runner cannot be given it as its filter: {unnamed}"))]);
        }

        if (named.Units.Count == 0)
        {
            return (names, []);
        }

        if (names.Count == 1)
        {
            return ([], []);
        }

        var unlisted = new List<string>();
        var untold = new List<AffectedUntold>();

        foreach (var name in names)
        {
            Work.Step();

            var choice = namedBy(name);

            if (choice.Units is { Count: 0 })
            {
                unlisted.Add(name);
            }
            else if (choice.Units is null)
            {
                untold.Add(new AffectedUntold(name, choice.Untold ?? $"{name} was read as nothing"));
            }
        }

        return (unlisted, untold);
    }

    /// <summary>A test the graph says a change reaches or a doubt adds, in the selection's words, with what reaches it.</summary>
    private static AffectedReach Reach(CodebaseAffected affected, GraphAffectedTest test)
        => new(AffectedTest.Of(test), [.. affected.ChangesOf(test).Select(AffectedChange.Of)], [.. affected.PathOf(test).Select(AffectedStep.Of)]);

    /// <summary>The units that run in one process: where they are in the listing, and whether they are chosen.</summary>
    private sealed class Group
    {
        public List<int> Places { get; } = [];

        public bool Chosen { get; set; }
    }

    /// <summary>A unit being chosen: what selected it so far.</summary>
    private sealed class Choosing(TestUnit unit, string source, IReadOnlyList<AffectedStep> path)
    {
        private readonly List<string> _tests = [];
        private readonly HashSet<string> _held = new(StringComparer.Ordinal);
        private readonly List<AffectedChange> _changes = [];
        private readonly HashSet<AffectedChange> _seen = [];

        /// <summary>Holds the test <paramref name="id"/>.</summary>
        public void Holds(string id)
        {
            if (_held.Add(id))
            {
                _tests.Add(id);
            }
        }

        /// <summary>Holds a test <paramref name="changes"/> reach: each a step.</summary>
        public void SelectedBy(IEnumerable<AffectedChange> changes)
        {
            foreach (var change in changes)
            {
                Work.Step();

                if (_seen.Add(change))
                {
                    _changes.Add(change);
                }
            }
        }

        /// <summary>The unit as chosen.</summary>
        public AffectedUnit Unit() => new(unit.Name, source, [.. _tests], [.. _changes], path);
    }
}
