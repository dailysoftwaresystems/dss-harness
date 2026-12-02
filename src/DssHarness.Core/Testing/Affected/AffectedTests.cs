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
/// is chosen, each once, linear in the tests and the units.
/// </para>
/// <para>
/// The units named for an item - by its plan, its builder, a check - never come from the graph: they are the ask's
/// (<see cref="AffectedAsk.Named"/>), and the leg's runner, given each alone as its filter, says which of its units it
/// names. They join the units chosen here, so a test is run once; a name the runner lists nothing for is said on the leg.
/// </para>
/// </remarks>
public static class AffectedTests
{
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
    /// The units <paramref name="leg"/> runs for <paramref name="ask"/>, as <paramref name="strategy"/> - the one that serves
    /// its runner - says which of <paramref name="listing"/>'s units hold each test, those the changes reach first, then
    /// those a doubt adds. Each unit a test is held by is chosen once, in the listing's order, with the units it must run in
    /// one process with (<see cref="TestUnit.Together"/>); only a unit of the listing is ever chosen. A test held by none is
    /// passed over where it is of a framework the leg's runner does not run - another leg's - and otherwise leaves the leg in
    /// doubt; so does a doubt of the ask that no project bounds, and a program the changes reach where the leg's units run
    /// programs. A leg in doubt runs whole, saying why.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">What it listed of the leg's own build, whole: every unit the leg's command chooses.</param>
    /// <param name="named">
    /// What it listed for each unit named for the item, given that name alone as its filter, in the order they were named;
    /// <see langword="null"/> where it was not asked - nothing was named, or the caller lists them once it knows the leg is
    /// not whole.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="named"/> holds a listing for more or fewer names than were named.</exception>
    public static AffectedLeg Units(string leg, AffectedAsk ask, ITestShardStrategy strategy, TestListing listing, IReadOnlyList<TestListing>? named = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(listing);

        if (named is not null && named.Count != ask.Named.Count)
        {
            throw new ArgumentException($"{named.Count} listings were given for the {ask.Named.Count} units named for the item.", nameof(named));
        }

        // Only a unit of the listing is ever chosen, by itself: a strategy's answer is held to it.
        var listed = new Dictionary<TestUnit, int>(ReferenceEqualityComparer.Instance);

        for (var at = 0; at < listing.Units.Count; at++)
        {
            listed.TryAdd(listing.Units[at], at);
        }

        var together = listing.Units.Where(unit => unit.Together is not null).ToLookup(unit => unit.Together!, StringComparer.Ordinal);
        var chosen = new Choosing?[listing.Units.Count];
        var elsewhere = new List<string>();
        var doubts = new List<AffectedDoubt>(ask.Answer.Doubts);

        foreach (var (reach, source) in ask.Answer.Tests.Select(one => (one, AffectedSources.Changes))
            .Concat(ask.Answer.DoubtTests.Select(one => (one, AffectedSources.Doubt))))
        {
            var held = strategy.Holding(listing, reach.Test).Where(listed.ContainsKey).ToHashSet<TestUnit>(ReferenceEqualityComparer.Instance);

            if (held.Count == 0)
            {
                if (IsElsewhere(strategy, reach.Test))
                {
                    elsewhere.Add(reach.Test.Id);
                }
                else
                {
                    doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Match, reach.Test.Path, $"no unit {strategy.Runner} listed holds the test '{reach.Test.Qualified}'") { Id = reach.Test.Id, Tests = [reach.Test.Id], Unbounded = true });
                }

                continue;
            }

            // Each unit with every one it must run in one process with, itself among them: a group once for each test, however
            // many of it hold the test, so the work stays linear in the units.
            var groups = new HashSet<string>(StringComparer.Ordinal);

            foreach (var unit in held.SelectMany(one => one.Together is not { } key ? Enumerable.Repeat(one, 1) : groups.Add(key) ? together[key] : Enumerable.Empty<TestUnit>()))
            {
                var at = listed[unit];
                var choosing = chosen[at] ??= new Choosing(unit, source, reach.Path);

                // A unit a test of its own selected is told so, whatever a sibling's selection told of it first.
                if (held.Contains(unit))
                {
                    choosing.Holds(reach.Test.Id);
                }

                choosing.SelectedBy(reach.Changes);
            }
        }

        // A program its units run, where nothing says which unit runs which: every one may.
        if (strategy.RunsPrograms)
        {
            doubts.AddRange(ask.Answer.Programs.Select(program =>
                new AffectedDoubt(AffectedDoubtKinds.Program, string.Empty, $"the changes reach the program '{program.Id}', and nothing says which unit {strategy.Runner} listed runs it") { Id = program.Id, Unbounded = true }));
        }

        // The units its runner lists for each name given for the item, each of the leg's own listing by its name, with the
        // units it must run in one process with. A name it lists nothing for is said; a unit it lists that the leg's own
        // listing does not hold leaves the leg in doubt, as a test no unit holds does.
        var unlisted = new List<string>();
        var byName = listing.Units.ToLookup(unit => unit.Name, StringComparer.Ordinal);

        for (var at = 0; at < (named?.Count ?? 0); at++)
        {
            if (named![at].Units.Count == 0)
            {
                unlisted.Add(ask.Named[at].Unit);
                continue;
            }

            var groups = new HashSet<string>(StringComparer.Ordinal);

            foreach (var unit in named[at].Units)
            {
                if (!byName.Contains(unit.Name))
                {
                    doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Match, unit.Source ?? string.Empty, $"{strategy.Runner} lists the unit '{unit.Name}' for the name '{ask.Named[at].Unit}', and not among every unit of the leg") { Unbounded = true });
                    continue;
                }

                foreach (var one in byName[unit.Name].SelectMany(own => own.Together is not { } key ? Enumerable.Repeat(own, 1) : groups.Add(key) ? together[key] : Enumerable.Empty<TestUnit>()))
                {
                    chosen[listed[one]] ??= new Choosing(one, AffectedSources.Named, []);
                }
            }
        }

        var whole = doubts.FirstOrDefault(doubt => doubt.Unbounded);

        return new AffectedLeg(
            leg,
            listing.Units.Count,
            [.. chosen.OfType<Choosing>().Select(one => one.Unit())],
            doubts,
            whole is not null,
            [.. ask.Answer.Programs.Select(program => program.Id)],
            [])
        {
            WholeBecause = whole?.Said,
            Elsewhere = [.. elsewhere.Distinct(StringComparer.Ordinal)],
            Unlisted = [.. unlisted],
        };
    }

    /// <summary>
    /// The leg <paramref name="leg"/>, whose runner no one strategy of this build serves, for <paramref name="ask"/>: nothing
    /// says which tests it runs of the changes', so it runs whole, saying so - never fewer.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask.</param>
    /// <param name="why">Why no one strategy serves it, as a clause: none does, or each of several might.</param>
    public static AffectedLeg Unserved(string leg, AffectedAsk ask, string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        var runner = new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, why) { Unbounded = true };

        return new AffectedLeg(leg, 0, [], [.. ask.Answer.Doubts, runner], true, [.. ask.Answer.Programs.Select(program => program.Id)], []) { WholeBecause = runner.Said };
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

    /// <summary>A test the graph says a change reaches or a doubt adds, in the selection's words, with what reaches it.</summary>
    private static AffectedReach Reach(CodebaseAffected affected, GraphAffectedTest test)
        => new(AffectedTest.Of(test), [.. affected.ChangesOf(test).Select(AffectedChange.Of)], [.. affected.PathOf(test).Select(AffectedStep.Of)]);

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

        /// <summary>Was selected by <paramref name="changes"/>.</summary>
        public void SelectedBy(IEnumerable<AffectedChange> changes)
        {
            foreach (var change in changes)
            {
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
