using DssHarness.Core.Codebase;
using DssHarness.Core.Output;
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
    /// each change read in full that reaches no test with all it reached, the programs reached, every change asked of, and
    /// every other test the graph knows.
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
            [.. affected.Changes.Distinct().Select(AffectedChange.Of)])
        {
            Known = [.. affected.Known.Select(AffectedTest.Of)],
        };
    }

    /// <summary>
    /// The doubt that leaves every test of a leg <paramref name="strategy"/> serves whole for <paramref name="ask"/> alone,
    /// before anything of the leg is listed: a doubt of the ask no project bounds, or a program the changes reach where the
    /// leg's units run programs, for nothing says which unit runs which. <see langword="null"/> where only the leg's listing
    /// can tell what it runs - which is then listed, and nothing else is until it is.
    /// </summary>
    /// <param name="ask">The item's ask.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="collectsBy">
    /// The options of the leg's command that change what its runner collects in a way the graph does not read, as the
    /// strategy read them (<see cref="ITestShardStrategy.CollectsBy"/>): any leaves the leg whole, naming them.
    /// </param>
    public static AffectedDoubt? WholeBy(AffectedAsk ask, ITestShardStrategy strategy, IReadOnlyList<string>? collectsBy = null)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(strategy);

        return DoubtsOf(ask, strategy, collectsBy ?? []).FirstOrDefault(doubt => doubt.Unbounded);
    }

    /// <summary>
    /// The units <paramref name="leg"/> runs for <paramref name="ask"/>, as <paramref name="strategy"/> - the one that serves
    /// its runner - says which of <paramref name="listing"/>'s units hold each test, those the changes reach first, then
    /// those a doubt adds. Each unit a test is held by is chosen once, in the listing's order, with the units it must run in
    /// one process with (<see cref="TestUnit.Together"/>), each group once; only a unit of the listing is ever chosen for a
    /// test, and a unit named for the item that its command runs only where it is named is chosen as its runner listed it
    /// for the names, and dealt from there (<see cref="Dealt"/>) - or, on a leg run whole, said to have run nowhere. A
    /// test held by none is passed over where it is of a framework the leg's runner does not run - another leg's - and
    /// otherwise leaves the leg in doubt; so does what leaves it whole before it is listed (<see cref="WholeBy"/>). A leg in
    /// doubt runs whole, saying why. A unit no test the graph knows is held by - those reached and added, and every other
    /// (<see cref="AffectedAnswer.Known"/>), asked of as a reached one is - runs unless it runs already, under one match
    /// doubt that names each (<see cref="AffectedDoubt.Units"/>). The work is a step for each unit indexed, each test asked
    /// of, each unit that holds it, each change that reaches it there and each unit of a group chosen
    /// (<see cref="Work.Step"/>): linear in what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">
    /// What it listed of the leg's own build, its command as its tests run: every unit that command chooses, with what the
    /// leg's settings leave out left out. <see langword="null"/> where the ask alone leaves the leg whole
    /// (<see cref="WholeBy"/>) and nothing named for the item is listed, which is then not listed.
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
    /// <param name="collectsBy">
    /// The options of the leg's command that change what its runner collects in a way the graph does not read
    /// (<see cref="ITestShardStrategy.CollectsBy"/>): any leaves the leg whole, naming them (<see cref="WholeBy"/>).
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
        bool narrowed = false,
        IReadOnlyList<string>? collectsBy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(strategy);

        if (named is not null && namedBy is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given what its runner listed of the units named for the item, and not what each chose of it.", nameof(namedBy));
        }

        var doubts = DoubtsOf(ask, strategy, collectsBy ?? []);
        var (unlisted, untold, namedUnits) = NamesOf([.. ask.Named.Select(one => one.Unit)], named, namedBy, unnamed);

        // The units its runner lists for the names given for the item that the leg's own listing does not hold: units its
        // command runs only where they are named - a test case disabled by default, which naming enables - for the named
        // listing is made with the leg's own settings, so none is one they leave out.
        var outside = OnlyNamed(listing, named);

        if (unnamed is not null)
        {
            doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, $"{strategy.Runner} cannot be given the units named for its work item as its filter: {unnamed}") { Unbounded = true });
        }

        IReadOnlyList<string> programs = [.. ask.Answer.Programs.Select(program => program.Id)];

        if (doubts.FirstOrDefault(doubt => doubt.Unbounded) is { } before)
        {
            return new AffectedLeg(leg, listing?.Units.Count ?? 0, [], doubts, true, programs)
            {
                WholeBecause = before.Said,
                Unlisted = unlisted,
                Untold = [.. untold, .. RanNowhere(strategy, outside)],
                NamedUnits = namedUnits,
                Runner = strategy.Runner,
            };
        }

        if (listing is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given no listing, and its ask alone does not leave it whole.", nameof(listing));
        }

        // Only a unit of the listing is ever chosen, by itself: a strategy's answer is held to it.
        var chooser = new Chooser(listing);
        var elsewhere = new List<string>();

        // The units some test the graph knows is held by: those of the tests reached and added, then of every other one.
        var placed = new HashSet<TestUnit>(ReferenceEqualityComparer.Instance);

        foreach (var (reach, source) in ask.Answer.Tests.Select(one => (one, AffectedSources.Changes))
            .Concat(ask.Answer.DoubtTests.Select(one => (one, AffectedSources.Doubt))))
        {
            Work.Step();

            var held = strategy.Holding(listing, reach.Test).Where(chooser.Holds).ToHashSet<TestUnit>(ReferenceEqualityComparer.Instance);
            placed.UnionWith(held);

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

                var choosing = chooser.Choose(unit, source, reach.Path);

                choosing.Holds(reach.Test.Id);
                choosing.SelectedBy(reach.Changes);
            }
        }

        // The units its runner lists for the names given for the item, each of the leg's own listing by its name, with the
        // units it must run in one process with; one its command runs only where it is named is chosen as the named listing
        // holds it, and dealt from there (Dealt), so it runs.
        foreach (var unit in named?.Units ?? [])
        {
            Work.Step();

            foreach (var own in ListingIndex.Named(listing, unit.Name))
            {
                Work.Step();
                chooser.Choose(own, AffectedSources.Named, []);
            }
        }

        // A unit of the listing no test the graph knows is held by - one of a language or a framework it does not read, one
        // code makes as it runs - may hold a test the changes reach, and nothing says it does not: unless it runs already,
        // it runs for a doubt that names each such unit by its name, and so does the group it runs in. A name is known
        // where any unit of it is; a test of another framework is never asked of; a leg run whole asks of none.
        if (!doubts.Any(doubt => doubt.Unbounded))
        {
            foreach (var test in ask.Answer.Known)
            {
                Work.Step();

                if (!IsElsewhere(strategy, test))
                {
                    placed.UnionWith(strategy.Holding(listing, test).Where(chooser.Holds));
                }
            }

            var known = placed.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
            var unknown = Enumerable.Range(0, listing.Units.Count).Where(at => !chooser.IsChosen(at) && !known.Contains(listing.Units[at].Name)).ToList();

            foreach (var at in unknown)
            {
                Work.Step();
                chooser.Choose(at, AffectedSources.Doubt, []);
            }

            if (unknown.Select(at => listing.Units[at].Name).Distinct(StringComparer.Ordinal).ToList() is [_, ..] names)
            {
                doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, $"{strategy.Runner} listed {ReportText.Counted(names.Count, "unit")} that no test the codebase graph knows is held by, so whether the changes reach {(names.Count == 1 ? "it" : "them")} is not known: {string.Join(", ", names.Select(name => $"'{name}'"))}") { Units = names });
            }
        }

        var whole = doubts.FirstOrDefault(doubt => doubt.Unbounded);

        // A leg run whole runs its command as written, which runs no unit that runs only where it is named: each such unit
        // is said on its line to have run nowhere there, never counted as run.
        var picked = chooser.Picked();

        return new AffectedLeg(leg, listing.Units.Count, whole is null ? [.. picked, .. outside.Select(unit => new AffectedUnit(unit.Name, AffectedSources.Named, [], [], []))] : picked, doubts, whole is not null, programs)
        {
            WholeBecause = whole?.Said,
            Elsewhere = [.. elsewhere.Distinct(StringComparer.Ordinal)],
            Unlisted = unlisted,
            Untold = whole is null ? untold : [.. untold, .. RanNowhere(strategy, outside)],
            NamedUnits = namedUnits,
            Runner = strategy.Runner,
        };
    }

    /// <summary>
    /// The leg <paramref name="leg"/>, whose work item's changes select nothing at all (<see cref="AffectedAsk.SelectsNothing"/>):
    /// its changes reach no test and leave none in doubt, and no unit is named for it, so nothing of it is listed and none of
    /// its tests runs - the one owner of that, which every caller of the test service with an ask takes: a flow's test step,
    /// the command, and the proof of affected tests, which so proves what a run chooses.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask, which selects nothing.</param>
    /// <exception cref="ArgumentException"><paramref name="ask"/> selects something.</exception>
    public static AffectedLeg Nothing(string leg, AffectedAsk ask)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);

        if (!ask.SelectsNothing)
        {
            throw new ArgumentException($"Leg '{leg}' is said to be given nothing by an ask that selects something.", nameof(ask));
        }

        return new AffectedLeg(leg, 0, [], [.. ask.Answer.Doubts], false, []) { ReachedNothing = true };
    }

    /// <summary>
    /// The units of <paramref name="leg"/>'s own listing a step that runs the run's work items together runs on it (a
    /// <c>test</c> step's <c>filterFrom: items</c>), as the test service runs them: each unit the items kept on it, found by its
    /// name in what its runner lists now - with the units it must run in one process with - and the units its runner lists
    /// for the units every leg is given, chosen as an item's step chooses those named for it (<see cref="Units"/>); a unit of
    /// those its command runs only where it is named, dealt from what was listed for the names (<see cref="Dealt"/>). All of
    /// them are given as a shard of them is given (<see cref="ITestShardStrategy.Give"/>), never as the runner's filter: a
    /// unit's name is its listing's key, which a runner reads in another language after its filter option. A unit kept
    /// that its runner lists no more ran nowhere here, which its line says. Where its runner cannot be given the units every
    /// leg is given as its filter, it runs whole, saying why, so each runs. The work is a step for each unit indexed, each
    /// name asked of, each unit it finds and each unit of a group chosen (<see cref="Work.Step"/>): linear in what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="kept">What the run's work items kept on it, not whole.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">What it listed of the leg's own build, its command as its tests run; <see langword="null"/> only where <paramref name="unnamed"/> leaves the leg whole.</param>
    /// <param name="named">What it listed of the units every leg is given, given them together as a filter is given; <see langword="null"/> where it was not asked them.</param>
    /// <param name="namedBy">What each of those names alone chooses of <paramref name="named"/> (<see cref="ITestShardStrategy.Named"/>).</param>
    /// <param name="unnamed">Why the leg's runner cannot be given the units every leg is given as its filter, where it cannot.</param>
    /// <param name="asRan">
    /// Whether <paramref name="kept"/> is what the run that found the leg red chose of it, run again so (<see cref="AgainAsk.Ran"/>):
    /// the choice says so (<see cref="AffectedLeg.AsRan"/>), not that the run's work items kept it.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="kept"/> runs the leg whole; or <paramref name="listing"/> is not given, and nothing leaves the leg whole; or <paramref name="named"/> is given without <paramref name="namedBy"/>.</exception>
    public static AffectedLeg Kept(
        string leg,
        AffectedTogether kept,
        ITestShardStrategy strategy,
        TestListing? listing,
        TestListing? named = null,
        Func<string, NamedChoice>? namedBy = null,
        string? unnamed = null,
        bool asRan = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(strategy);

        if (kept.Whole)
        {
            throw new ArgumentException($"Leg '{leg}' is given what the run's work items kept on it, and that runs it whole: nothing is chosen.", nameof(kept));
        }

        if (named is not null && namedBy is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given what its runner listed of the units every leg is given, and not what each chose of it.", nameof(namedBy));
        }

        var (unlisted, untold, namedUnits) = NamesOf(kept.Named, named, namedBy, unnamed);
        var outside = OnlyNamed(listing, named);

        if (unnamed is not null)
        {
            var runner = new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, $"{strategy.Runner} cannot be given the units every leg is given as its filter: {unnamed}") { Unbounded = true };

            return new AffectedLeg(leg, listing?.Units.Count ?? 0, [], [runner], true, [])
            {
                WholeBecause = runner.Said,
                Unlisted = unlisted,
                Untold = [.. untold, .. RanNowhere(strategy, outside)],
                Runner = strategy.Runner,
                ByItems = !asRan,
                Again = asRan,
                AsRan = asRan,
            };
        }

        if (listing is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given no listing to find the units the run's work items kept on it in.", nameof(listing));
        }

        var chooser = new Chooser(listing);
        var gone = new List<string>();

        foreach (var name in kept.Units)
        {
            Work.Step();

            var found = false;

            foreach (var own in ListingIndex.Named(listing, name))
            {
                Work.Step();
                found = true;
                chooser.Choose(own, AffectedSources.Kept, []);
            }

            if (!found)
            {
                gone.Add(name);
            }
        }

        foreach (var unit in named?.Units ?? [])
        {
            Work.Step();

            foreach (var own in ListingIndex.Named(listing, unit.Name))
            {
                Work.Step();
                chooser.Choose(own, AffectedSources.Named, []);
            }
        }

        return new AffectedLeg(leg, listing.Units.Count, [.. chooser.Picked(), .. outside.Select(unit => new AffectedUnit(unit.Name, AffectedSources.Named, [], [], []))], [], false, [])
        {
            Unlisted = unlisted,
            Untold = untold,
            Gone = [.. gone.Distinct(StringComparer.Ordinal)],
            NamedUnits = namedUnits,
            Runner = strategy.Runner,
            ByItems = !asRan,
            Again = asRan,
            AsRan = asRan,
        };
    }

    /// <summary>
    /// The units a leg's choice <paramref name="affected"/> gives its runner, the one owner of what is dealt: each unit of
    /// the leg's own listing whose name it chose, in the listing's order, then each unit of what the runner listed for the
    /// names given for the item that the leg's own listing does not hold - one its command runs only where it is named -
    /// in that listing's order. None where the leg runs whole, which is given no choice.
    /// </summary>
    /// <param name="affected">The leg's choice (<see cref="Units"/>).</param>
    /// <param name="listing">What the leg's runner listed of its own build.</param>
    /// <param name="named">What it listed for the names given for the item; <see langword="null"/> where it was not asked them.</param>
    public static IReadOnlyList<TestUnit> Dealt(AffectedLeg affected, TestListing listing, TestListing? named)
    {
        ArgumentNullException.ThrowIfNull(affected);
        ArgumentNullException.ThrowIfNull(listing);

        var names = affected.Names.ToHashSet(StringComparer.Ordinal);

        return [.. listing.Units.Where(unit => names.Contains(unit.Name)), .. OnlyNamed(listing, named).Where(unit => names.Contains(unit.Name))];
    }

    /// <summary>
    /// The units of <paramref name="named"/> - what a leg's runner listed for the names given for its item - whose name the
    /// leg's own <paramref name="listing"/> holds no unit of, each name once, in <paramref name="named"/>'s order: units its
    /// command runs only where they are named. None where either was not listed. A step for each unit asked of
    /// (<see cref="Work.Step"/>).
    /// </summary>
    private static IReadOnlyList<TestUnit> OnlyNamed(TestListing? listing, TestListing? named)
    {
        if (listing is null || named is null)
        {
            return [];
        }

        var outside = new List<TestUnit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var unit in named.Units)
        {
            Work.Step();

            if (!ListingIndex.Named(listing, unit.Name).Any() && seen.Add(unit.Name))
            {
                outside.Add(unit);
            }
        }

        return outside;
    }

    /// <summary>Each unit of <paramref name="outside"/>, which runs only where it is named, said to have run nowhere on a leg run whole.</summary>
    private static IEnumerable<AffectedUntold> RanNowhere(ITestShardStrategy strategy, IReadOnlyList<TestUnit> outside)
        => outside.Select(unit => new AffectedUntold(unit.Name, $"{strategy.Runner} runs it only where it is named, and the leg ran whole, which does not run it: it ran nowhere here"));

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
    /// The leg <paramref name="leg"/>, given what the run's work items kept on it (<paramref name="kept"/>), whose runner
    /// cannot be given a choice of its tests - as <see cref="Unserved(string, AffectedAsk, string)"/> says it of an ask: it
    /// runs whole, saying why, never fewer; whether its runner lists anything for the units every leg is given is not known.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="kept">What the run's work items kept on it.</param>
    /// <param name="why">Why its runner is given no choice, as a clause.</param>
    /// <param name="asRan">
    /// Whether <paramref name="kept"/> is what the run that found the leg red chose of it, run again so (<see cref="Kept"/>):
    /// none of its tests then runs, for what that run chose is never run whole (<see cref="AffectedLeg.AsRan"/>).
    /// </param>
    public static AffectedLeg Unserved(string leg, AffectedTogether kept, string why, bool asRan = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        var runner = new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, why) { Unbounded = true };

        return new AffectedLeg(leg, 0, [], [runner], true, [])
        {
            WholeBecause = runner.Said,
            Untold = [.. kept.Named.Select(name => new AffectedUntold(name, NotListed))],
            ByItems = !asRan,
            Again = asRan,
            AsRan = asRan,
        };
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
    private static List<AffectedDoubt> DoubtsOf(AffectedAsk ask, ITestShardStrategy strategy, IReadOnlyList<string> collectsBy)
    {
        var doubts = new List<AffectedDoubt>(ask.Answer.Doubts);

        // What the graph says holds a test is read from what it read of the tree; a command that has its runner collect by
        // another configuration, a plugin or a naming rule of its own may run what the graph does not call a test.
        if (collectsBy.Count > 0)
        {
            doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, $"{strategy.Runner} is given {string.Join(", ", collectsBy.Select(option => $"'{option}'"))}, which change what it collects as a test in a way the codebase graph does not read, so which of its units hold the tests the changes reach is not known") { Unbounded = true });
        }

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
    private static (IReadOnlyList<string> Unlisted, IReadOnlyList<AffectedUntold> Untold, IReadOnlyList<AffectedNamedUnits> Chose) NamesOf(IReadOnlyList<string> names, TestListing? named, Func<string, NamedChoice>? namedBy, string? unnamed)
    {
        if (names.Count == 0 || named is null || namedBy is null)
        {
            return ([], [.. names.Select(name => new AffectedUntold(name, unnamed is null ? NotListed : $"its runner cannot be given it as its filter: {unnamed}"))], []);
        }

        if (named.Units.Count == 0)
        {
            return (names, [], []);
        }

        if (names.Count == 1)
        {
            return ([], [], [new AffectedNamedUnits(names[0], NamesOfUnits(named.Units))]);
        }

        var unlisted = new List<string>();
        var untold = new List<AffectedUntold>();
        var chose = new List<AffectedNamedUnits>();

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
            else
            {
                chose.Add(new AffectedNamedUnits(name, NamesOfUnits(choice.Units)));
            }
        }

        return (unlisted, untold, chose);
    }

    /// <summary>The names of <paramref name="units"/>, each once, in their order: a step for each (<see cref="Work.Step"/>).</summary>
    private static IReadOnlyList<string> NamesOfUnits(IEnumerable<TestUnit> units)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var unit in units)
        {
            Work.Step();

            if (seen.Add(unit.Name))
            {
                names.Add(unit.Name);
            }
        }

        return names;
    }

    /// <summary>A test the graph says a change reaches or a doubt adds, in the selection's words, with what reaches it.</summary>
    private static AffectedReach Reach(CodebaseAffected affected, GraphAffectedTest test)
        => new(AffectedTest.Of(test), [.. affected.ChangesOf(test).Select(AffectedChange.Of)], [.. affected.PathOf(test).Select(AffectedStep.Of)]);

    /// <summary>
    /// Units of one listing being chosen: each by itself, and the group it runs in with it (<see cref="TestUnit.Together"/>)
    /// once - the group's other units hold no test of theirs for it - and units of one name as one choice, for a leg's line
    /// names a unit by its name and is given every unit of it (<see cref="AffectedLeg.Problem"/> holds it). Made with a step
    /// for each unit indexed; each choice a step for each unit of a group it chooses (<see cref="Work.Step"/>).
    /// </summary>
    private sealed class Chooser
    {
        private readonly IReadOnlyList<TestUnit> _units;
        private readonly Dictionary<TestUnit, int> _place = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, Group> _groups = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Choosing> _byName = new(StringComparer.Ordinal);
        private readonly Choosing?[] _chosen;

        public Chooser(TestListing listing)
        {
            _units = listing.Units;
            _chosen = new Choosing?[_units.Count];

            for (var at = 0; at < _units.Count; at++)
            {
                Work.Step();

                var unit = _units[at];

                if (_place.TryAdd(unit, at) && unit.Together is { } key)
                {
                    if (!_groups.TryGetValue(key, out var group))
                    {
                        _groups[key] = group = new Group();
                    }

                    group.Places.Add(at);
                }
            }
        }

        /// <summary>Whether <paramref name="unit"/> is one of the listing's own.</summary>
        public bool Holds(TestUnit unit) => _place.ContainsKey(unit);

        /// <summary>Whether the unit at <paramref name="at"/> of the listing is chosen.</summary>
        public bool IsChosen(int at) => _chosen[at] is not null;

        /// <summary>Chooses <paramref name="unit"/>, one of the listing's own.</summary>
        public Choosing Choose(TestUnit unit, string source, IReadOnlyList<AffectedStep> path) => Choose(_place[unit], source, path);

        /// <summary>Chooses the unit at <paramref name="at"/> of the listing, and the group it runs in with it, once.</summary>
        public Choosing Choose(int at, string source, IReadOnlyList<AffectedStep> path)
        {
            var choosing = _chosen[at] ??= Named(at, source, path);

            if (_units[at].Together is { } key && _groups[key] is { Chosen: false } group)
            {
                group.Chosen = true;

                foreach (var other in group.Places)
                {
                    Work.Step();
                    _chosen[other] ??= Named(other, source, path);
                }
            }

            return choosing;
        }

        /// <summary>Every unit chosen, each name once, in the listing's order.</summary>
        public IReadOnlyList<AffectedUnit> Picked() => [.. _chosen.OfType<Choosing>().Distinct().Select(one => one.Unit())];

        private Choosing Named(int at, string source, IReadOnlyList<AffectedStep> path)
            => _byName.TryGetValue(_units[at].Name, out var same) ? same : _byName[_units[at].Name] = new Choosing(_units[at], source, path);
    }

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
