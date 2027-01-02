using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Output;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// The tests a work item's own changes affect, leg by leg: the one owner of how the codebase graph's answer becomes the
/// units each leg runs. It knows two contracts and no language or runner by name - what the graph says a change reaches
/// (<see cref="CodebaseAffected"/>), and what a runner's strategy says of its own listing
/// (<see cref="ITestShardStrategy.Holding"/>, <see cref="ITestShardStrategy.Frameworks"/>) - so a new language or runner is a new implementation that simply works.
/// It spends no model tokens and starts no process.
/// </summary>
/// <remarks>
/// <para>
/// What could not be told chooses no test: it is said with why. Where a language's tool is missing, failed or could not be
/// isolated, so that a project of it is bound to nothing whole, every test of that project runs, saying why
/// (<see cref="AffectedAnswer.Lacking"/>). A leg runs whole only where it is given no choice at all -
/// what changed could not be told, there is no graph, no strategy serves its runner - and says so. Nothing is capped: every test reached and every unit holding one
/// is chosen, each once - a group of units that run in one process chosen once, however many of its tests are reached - in
/// work linear in the tests, the units and what is chosen.
/// </para>
/// <para>
/// The units named for an item - by its plan, its builder, a check - never come from the graph: they are the ask's
/// (<see cref="AffectedAsk.Named"/>), each found as it is written in what the leg's runner listed, by the one rule a name
/// given for a leg is (<see cref="Finding"/>) - never given to the runner as its filter or read as a pattern, for they are
/// an agent's text. They join the units chosen here, so a test is run once; a name the listing holds neither as a unit's
/// nor as a test's is said on the leg, and runs nowhere there.
/// </para>
/// </remarks>
public static class AffectedTests
{
    /// <summary>Why it is not known whether a leg's runner lists a unit named for the item: nothing of it was listed to find it in.</summary>
    private const string NotListed = "nothing its runner listed was there to find it in";

    /// <summary>
    /// The graph's answer in the selection's words: its tests, what could not be told, each change that reaches no test with
    /// all it reached, every change asked of, and every other test the graph knows.
    /// </summary>
    /// <param name="affected">What the graph says the changes affect.</param>
    /// <param name="programs">
    /// Whether a leg of the repository starts programs (<see cref="AffectedRunners.StartPrograms"/>), so the files one may be
    /// made of are asked of the graph too (<see cref="AffectedAnswer.Files"/>), and that is said (<see cref="AffectedAnswer.ProgramsAsked"/>).
    /// </param>
    public static AffectedAnswer Of(CodebaseAffected affected, bool programs = false)
    {
        ArgumentNullException.ThrowIfNull(affected);

        var unbounded = affected.Unbounded.ToHashSet();
        var changes = affected.Changes.Distinct().ToList();
        var orders = changes.Select((change, order) => (change, order)).ToDictionary(one => one.change, one => one.order);

        return new AffectedAnswer(
            [.. affected.Tests.Select(test => Reach(affected, test))],
            [.. affected.Doubts.Select(doubt => AffectedDoubt.Of(TellsByItsBuild(doubt) ? doubt with { Why = ToldByTheBuild } : doubt, unbounded.Contains(doubt)))],
            [.. affected.Untested.Where(change => !programs || !FileBefore.MaySay(change.Path)).Select(change => new AffectedUntested(AffectedChange.Of(change), [.. affected.ReachedBy(change).Select(AffectedStep.Of)]))],
            [.. changes.Select(AffectedChange.Of)])
        {
            Known = [.. affected.Known.Select(AffectedTest.Of)],
            Lacking = [.. affected.Lacking.Select(AffectedLack.From)],

            // Said first of the doubts, in their order.
            Unstated = [.. affected.Unstated.Select((unstated, at) => new AffectedUnstated(at, unstated.Files, unstated.Languages))],
            Files = programs
                ? [.. affected.Files.Select(file => new AffectedFile(file.Path, file.Begins, [.. file.Changes.Select(AffectedChange.Of)], [.. file.Way.Select(AffectedStep.Of)])
                {
                    Ends = [.. file.Ends.Select(end => new AffectedEnd(end.At, end.Begins) { Loads = end.Loads })],
                })]
                : [],
            Places = programs
                ? [.. affected.Places.Select(place => new AffectedPlace(place.Files, [.. place.From.Select(link => new AffectedLink(link.Place, link.Change is { } change ? orders[affected.Changes[change]] : null, [.. link.Said.Select(AffectedStep.Of)]))]) { Defined = place.Defined })]
                : [],
            Programs = programs ? affected.Programs : [],
            Edited = programs ? [.. affected.Changes.Where(change => !change.Rebound).Select(change => change.Path).Distinct(StringComparer.Ordinal)] : [],
            ProgramsAsked = programs,
        };

        // Before a leg is built nothing says what such a file changes, and each leg's build does then.
        bool TellsByItsBuild(GraphAffectedDoubt doubt) => programs && doubt.Kind == GraphAffectedDoubts.UnreadLanguage && FileBefore.MaySay(doubt.Path);
    }

    /// <summary>What is said of a changed file that may say how CMake makes a build, before any leg is built.</summary>
    internal const string ToldByTheBuild = "it may say how CMake makes a build, which the graph does not read: each leg whose tests ctest runs, or a program of its build that runs its own, says by its build, before the change and after it, what that changes, and runs the tests of that; a leg of another runner runs none for it";

    /// <summary>
    /// What leaves every test of a leg to run for <paramref name="ask"/> alone, before
    /// anything of the leg is listed: what the ask says leaves every leg whole. <see langword="null"/> where only the leg's listing
    /// can tell what it runs - which is then listed, and nothing else is until it is.
    /// </summary>
    /// <param name="ask">The item's ask.</param>
    public static AffectedDoubt? WholeBy(AffectedAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return ask.Answer.Unbounded.FirstOrDefault();
    }

    /// <summary>
    /// The units <paramref name="leg"/> runs for <paramref name="ask"/>, as <paramref name="strategy"/> - the one that serves
    /// its runner - says which of <paramref name="listing"/>'s units hold each test, of those the changes reach. Each unit a test is held by is chosen once, in the listing's order, with the units it must run in
    /// one process with (<see cref="TestUnit.Together"/>), each group once; only a unit of the listing is ever chosen, for a
    /// test or for a name given for the item, found in it as it is written (<see cref="Finding"/>) - a name it holds neither
    /// as a unit's nor as a test's is <see cref="AffectedLeg.Unlisted"/>, and runs nowhere, a leg run whole too. A
    /// test held by none is passed over where it is of a framework the leg's runner does not run - another leg's - and
    /// otherwise said (<see cref="AffectedDoubtKinds.Match"/>), choosing nothing. The units whose tests the strategy cannot tell
    /// (<see cref="ITestShardStrategy.MayHold"/>), any of which may hold a test reached, are said once, each by its name with
    /// why, and none is chosen for that: a doubt adds no test. Each unit that runs a program made of a
    /// file the changes come to, which is no test the graph knows, is chosen too (<see cref="ITestShardStrategy.Reached"/>),
    /// and each the runner does not say that of is said. A leg left whole before it is listed
    /// (<see cref="WholeBy"/>) runs whole, saying why. The work is a step for each unit indexed, each test asked
    /// of, each unit that holds it, each change that reaches it there and each unit of a group chosen
    /// (<see cref="Work.Step"/>): linear in what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="ask">The item's ask.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">
    /// What it listed of the leg's own build, its command as its tests run: every unit that command chooses, with what the
    /// leg's settings leave out left out. <see langword="null"/> where the ask alone leaves the leg whole
    /// (<see cref="WholeBy"/>) and no unit is named for the item, which is then not listed; where one is, the leg is listed
    /// to find each name in.
    /// </param>
    /// <param name="narrowed">
    /// Whether the leg's settings leave tests out of what its command runs - its excludes, its labels, a host's own - so a
    /// test no unit of <paramref name="listing"/> holds may be one they leave out, which is said with it.
    /// </param>
    /// <param name="collectsBy">
    /// The options of the leg's command that change what its runner collects in a way the graph does not read
    /// (<see cref="ITestShardStrategy.CollectsBy"/>): any is said, naming them, and so is each unit told to hold no test the graph
    /// knows, none of which is chosen for it.
    /// </param>
    /// <param name="filtered">
    /// The units its runner listed under the ask's filters as a person wrote them (<see cref="AffectedAsk.Filters"/>), by
    /// their names, each a unit of <paramref name="listing"/>: each chosen, with its group (<see cref="Filtered"/>), and the
    /// filters kept with what it chose where it is not whole (<see cref="AffectedLeg.Filters"/>). Null where the leg was not
    /// listed under them; empty where it was, and they selected none.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="listing"/> is not given, and the ask alone does not leave the leg whole.</exception>
    public static AffectedLeg Units(
        string leg,
        AffectedAsk ask,
        ITestShardStrategy strategy,
        TestListing? listing,
        bool narrowed = false,
        IReadOnlyList<string>? collectsBy = null,
        IReadOnlyList<string>? filtered = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(strategy);

        var doubts = new List<AffectedDoubt>(ask.Answer.Doubts);
        IReadOnlyList<string> given = [.. ask.Named.Select(one => one.Unit)];

        if (doubts.FirstOrDefault(doubt => doubt.Unbounded) is { } before)
        {
            // Run whole, it runs every unit it lists: each name is found in that, or said to be in none of it.
            var (notHeld, found) = Found(given, listing, chooser: null);

            return new AffectedLeg(leg, listing?.Units.Count ?? 0, [], doubts, true)
            {
                WholeBecause = before.Said,
                Unlisted = notHeld,
                Untold = listing is null ? [.. given.Select(name => new AffectedUntold(name, NotListed))] : [],
                NamedUnits = found,
                Runner = strategy.Runner,
            };
        }

        if (listing is null)
        {
            throw new ArgumentException($"Leg '{leg}' is given no listing, and its ask alone does not leave it whole.", nameof(listing));
        }

        // Only a unit of the listing is ever chosen, by itself: a strategy's answer is held to it.
        var chooser = new Chooser(listing, strategy.TakesWhole);
        var elsewhere = new List<string>();
        var unbuilt = new List<string>();
        var reached = new List<AffectedTest>();
        var unheld = new List<AffectedTest>();
        var collects = collectsBy ?? [];

        // What the graph says holds a test is read from what it read of the tree; a command that has its runner collect by
        // another configuration, a plugin or a naming rule of its own may run what the graph does not call a test.
        if (collects.Count > 0)
        {
            doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Runner, string.Empty, $"{strategy.Runner} is given {string.Join(", ", collects.Select(option => $"'{option}'"))}, which change what it collects as a test in a way the codebase graph does not read, so a test it collects by them alone is chosen for no change"));
        }

        foreach (var reach in ask.Answer.Tests)
        {
            Work.Step();

            var held = strategy.Holding(listing, reach.Test).Where(chooser.Holds).ToHashSet<TestUnit>(ReferenceEqualityComparer.Instance);

            if (held.Count == 0)
            {
                if (IsElsewhere(strategy, reach.Test))
                {
                    elsewhere.Add(reach.Test.Id);
                }
                else if (reach.Test.BuiltUntold)
                {
                    // Built only where what is not seen takes it in, and the listing of what is built holds it in no unit: no
                    // build takes it in.
                    unbuilt.Add(reach.Test.Id);
                }
                else
                {
                    var left = narrowed ? " - the leg's excludes, labels, a host's remoteExcludes or, inside an isolation, its ownIsolation may leave it out of what its command runs" : string.Empty;
                    reached.Add(reach.Test);
                    unheld.Add(reach.Test);
                    doubts.Add(new AffectedDoubt(AffectedDoubtKinds.Match, reach.Test.Path, $"no unit {strategy.Runner} listed holds the test '{reach.Test.Qualified}'{left}") { Id = reach.Test.Id });
                }

                continue;
            }

            reached.Add(reach.Test);

            foreach (var unit in held)
            {
                Work.Step();

                var choosing = chooser.Choose(unit, AffectedSources.Changes, reach.Path);

                choosing.Holds(reach.Test.Id);
                choosing.SelectedBy(reach.Changes);
                chooser.Take(unit, strategy.NameIn(unit, reach.Test), reach.Test.Qualified);
            }
        }

        // The units whose tests cannot be told, where a test that may be the leg's is reached: any may hold one, so each is
        // said, and none runs for it - a doubt adds no test.
        if (reached.Count > 0)
        {
            var untold = strategy.MayHold(listing, new UntoldAsk(reached, unheld, ask.Answer.Known, collects.Count > 0)).Where(one => chooser.Holds(one.Unit)).ToList();

            doubts.AddRange(untold.GroupBy(one => one.Why, StringComparer.Ordinal).Select(same => new AffectedDoubt(
                AffectedDoubtKinds.Match,
                string.Empty,
                $"which tests these hold cannot be told, so none is chosen for it: {AffectedLeg.Quoted(same.Select(one => one.Unit.Name).Distinct(StringComparer.Ordinal))} - {same.Key}; one named for the item runs")));
        }

        // The units that run a program made of a file the changes come to, which is no test the graph knows, and what the
        // runner does not say of the others.
        var programs = strategy.Reached(listing, ask.Answer);

        if (programs.Whole is { } because)
        {
            var (notHeld, found) = Found(given, listing, chooser: null);
            var whole = new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, because) { Unbounded = true };

            return new AffectedLeg(leg, listing.Units.Count, [], [.. ask.Answer.Doubts, whole], true) { WholeBecause = whole.Said, Unlisted = notHeld, NamedUnits = found, Runner = strategy.Runner };
        }

        foreach (var one in programs.Units.Where(one => chooser.Holds(one.Unit)))
        {
            Work.Step();
            chooser.Choose(one.Unit, AffectedSources.Changes, one.Path).SelectedBy(one.Changes);
            chooser.TakeWhole(one.Unit, "it runs a program the changes come to");
        }

        chooser.Bring();
        doubts.AddRange(programs.Said);
        Lacked(ask.Answer, strategy, listing, chooser);

        // Each name given for the item, found as it is written in the listing, its unit chosen with the units it must run in
        // one process with; one it holds neither as a unit's nor as a test's runs nowhere, and is said.
        var (unlisted, namedUnits) = Found(given, listing, chooser);
        Filtered(filtered ?? [], listing, chooser);

        return new AffectedLeg(leg, listing.Units.Count, chooser.Picked(), doubts, false)
        {
            ListedTests = chooser.Tests,
            Elsewhere = [.. elsewhere.Distinct(StringComparer.Ordinal)],
            Unbuilt = [.. unbuilt.Distinct(StringComparer.Ordinal)],
            Unlisted = unlisted,
            NamedUnits = namedUnits,
            Runner = strategy.Runner,

            // The filters it listed under, kept with what it chose, so a run again of it as it ran lists under them again
            // (AgainAsk.AsRan): a unit listed only so is found again, never gone.
            Filters = filtered is not null ? ask.Filters : [],
        };
    }

    /// <summary>
    /// Why none of a leg's tests is chosen for the changes, to follow that: what its runner does not say of the units that may
    /// run a program the changes come to (<see cref="ITestShardStrategy.Reached"/>), so a leg that runs nothing names them;
    /// <see langword="null"/> where nothing is left unsaid.
    /// </summary>
    /// <param name="affected">The leg's choice.</param>
    public static string? UntoldOf(AffectedLeg affected)
    {
        ArgumentNullException.ThrowIfNull(affected);

        // One of a test says the test's id; one of the units says none.
        var said = affected.Doubts.Where(doubt => doubt is { Kind: AffectedDoubtKinds.Match, Id: null }).Select(doubt => doubt.Why).ToList();

        return said.Count == 0 ? null : ReportText.Apart(said);
    }

    /// <summary>
    /// The leg <paramref name="leg"/>, whose work item's changes select nothing at all (<see cref="AffectedAsk.SelectsNothingOf"/>):
    /// its changes reach no test, and no unit is named for it, so nothing of it is listed and none of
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

        return new AffectedLeg(leg, 0, [], [.. ask.Answer.Doubts], false) { ReachedNothing = true };
    }

    /// <summary>
    /// The units of <paramref name="leg"/>'s own listing a step that runs the run's work items together runs on it (a
    /// <c>test</c> step's <c>filterFrom: items</c>), as the test service runs them: each unit the items kept on it, found by its
    /// name in what its runner lists now - with the units it must run in one process with - and each name every leg is
    /// given, found in it as an item's step finds those named for it (<see cref="Units"/>, <see cref="Finding"/>). All of
    /// them are given as a shard of them is given (<see cref="ITestShardStrategy.Give"/>), never as the runner's filter: a
    /// name is never read as a pattern. A unit kept that its runner lists no more ran nowhere here, and so did a name given
    /// every leg that it holds neither as a unit's nor as a test's, which its line says. The work is a step for each unit
    /// indexed, each name asked of, each unit it finds and each unit of a group chosen (<see cref="Work.Step"/>): linear in
    /// what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="kept">What the run's work items kept on it, not whole.</param>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="listing">What it listed of the leg's own build, its command as its tests run.</param>
    /// <param name="asRan">
    /// Whether <paramref name="kept"/> is what the run that found the leg red chose of it, run again so (<see cref="AgainAsk.Ran"/>):
    /// the choice says so (<see cref="AffectedLeg.AsRan"/>), not that the run's work items kept it.
    /// </param>
    /// <param name="filtered">
    /// The units its runner listed under <paramref name="kept"/>'s filters as a person wrote them
    /// (<see cref="AffectedTogether.Filters"/>), by their names, each a unit of <paramref name="listing"/>: each chosen, with
    /// its group (<see cref="Filtered"/>), and the filters kept with what it chose (<see cref="AffectedLeg.Filters"/>). Null
    /// where the leg was not listed under them; empty where it was, and they selected none.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="kept"/> runs the leg whole.</exception>
    public static AffectedLeg Kept(
        string leg,
        AffectedTogether kept,
        ITestShardStrategy strategy,
        TestListing listing,
        bool asRan = false,
        IReadOnlyList<string>? filtered = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(listing);

        if (kept.Whole)
        {
            throw new ArgumentException($"Leg '{leg}' is given what the run's work items kept on it, and that runs it whole: nothing is chosen.", nameof(kept));
        }

        var chooser = new Chooser(listing, strategy.TakesWhole);
        var find = Finding(listing);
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
                chooser.TakeWhole(own, "a work item kept all of it");
            }

            // One kept in part is kept by the names of its tests.
            foreach (var own in found || find(name) is not { } unit ? [] : ListingIndex.Named(listing, unit))
            {
                Work.Step();
                found = true;
                chooser.Choose(own, AffectedSources.Kept, []);
                chooser.Take(own, name, name);
            }

            if (!found)
            {
                gone.Add(name);
            }
        }

        var (unlisted, namedUnits) = Found(kept.Named, listing, chooser);
        Filtered(filtered ?? [], listing, chooser);

        return new AffectedLeg(leg, listing.Units.Count, chooser.Picked(), [], false)
        {
            ListedTests = chooser.Tests,
            Unlisted = unlisted,
            Gone = [.. gone.Distinct(StringComparer.Ordinal)],
            NamedUnits = namedUnits,
            Runner = strategy.Runner,
            ByItems = !asRan && !kept.Step,
            Given = !asRan && kept.Step,
            Again = asRan,
            AsRan = asRan,

            // As Units keeps them: a run again of it as it ran lists under them again.
            Filters = filtered is not null ? kept.Filters : [],
        };
    }

    /// <summary>
    /// The units a leg's choice <paramref name="affected"/> gives its runner, the one owner of what is dealt: each unit of
    /// the leg's own listing whose name it chose, in the listing's order, with the tests of it that run alone where it is run
    /// in part (<see cref="AffectedUnit.Only"/>). None where the leg runs whole, which is given no
    /// choice.
    /// </summary>
    /// <param name="affected">The leg's choice (<see cref="Units"/>).</param>
    /// <param name="listing">What the leg's runner listed of its own build.</param>
    public static IReadOnlyList<TestUnit> Dealt(AffectedLeg affected, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(affected);
        ArgumentNullException.ThrowIfNull(listing);

        var chosen = affected.Whole ? [] : affected.Units.ToDictionary(unit => unit.Name, unit => unit.Only?.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        return [.. listing.Units.Where(unit => chosen.ContainsKey(unit.Name)).Select(unit => chosen[unit.Name] is { } only ? unit.Of(only) : unit)];
    }

    /// <summary>
    /// The one rule a name given for a leg - by a call, or for a work item by its plan, its builder or a check - is found in
    /// what its runner listed, <paramref name="listing"/>, by: as it is written, a unit's own name, or a name a unit's tests
    /// are listed by (<see cref="Shards.TestUnit.Names"/>), the first unit that lists it; never read as its runner's filter
    /// or pattern, so one the listing does not hold names nothing. Answers the unit's name, or null. Made once for the
    /// listing, a step for each unit indexed (<see cref="Work.Step"/>).
    /// </summary>
    private static Func<string, string?> Finding(TestListing listing)
    {
        var unitOf = ShardedTests.UnitsOf(listing);
        var units = new HashSet<string>(StringComparer.Ordinal);

        foreach (var unit in listing.Units)
        {
            Work.Step();
            units.Add(unit.Name);
        }

        return name => units.Contains(name) ? name : unitOf.GetValueOrDefault(name);
    }

    /// <summary>
    /// Each of <paramref name="names"/> - named for a work item, or given every leg - found in <paramref name="listing"/>
    /// (<see cref="Finding"/>), each once in the order given: those it holds with the unit each is found in, each unit of the
    /// listing of that name chosen by <paramref name="chooser"/>, where one is given, as named for the item, with the group it
    /// runs in; and those it holds neither as a unit's nor as a test's, which run nowhere. None where nothing was listed. A
    /// step for each name and each unit chosen (<see cref="Work.Step"/>).
    /// </summary>
    private static (IReadOnlyList<string> Unlisted, IReadOnlyList<AffectedNamedUnits> Found) Found(IReadOnlyList<string> names, TestListing? listing, Chooser? chooser)
    {
        if (listing is null || names.Count == 0)
        {
            return ([], []);
        }

        var find = Finding(listing);
        var unlisted = new List<string>();
        var found = new List<AffectedNamedUnits>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            Work.Step();

            if (!seen.Add(name))
            {
                continue;
            }

            if (find(name) is not { } unit)
            {
                unlisted.Add(name);
                continue;
            }

            found.Add(new AffectedNamedUnits(name, [unit]));

            if (chooser is null)
            {
                continue;
            }

            foreach (var own in ListingIndex.Named(listing, unit))
            {
                Work.Step();
                chooser.Choose(own, AffectedSources.Named, []);

                // Named by its own name it is wanted whole; by a test's, that test is.
                if (name == own.Name)
                {
                    chooser.TakeWhole(own, "it was named whole");
                }
                else
                {
                    chooser.Take(own, name, name);
                }
            }
        }

        return (unlisted, found);
    }

    /// <summary>
    /// Each of <paramref name="units"/> - what a leg's runner listed under a filter as a person wrote it, by their names, as
    /// it listed them - chosen by <paramref name="chooser"/> with the group it runs in, as listed under a filter
    /// (<see cref="AffectedSources.Filter"/>): the runner read the filter, and nothing here reads it. Each is a unit of the
    /// listing the chooser was made of, which holds every unit listed under the filter. A step for each unit and each unit
    /// chosen (<see cref="Work.Step"/>).
    /// </summary>
    private static void Filtered(IReadOnlyList<string> units, TestListing listing, Chooser chooser)
    {
        foreach (var name in units)
        {
            Work.Step();

            foreach (var own in ListingIndex.Named(listing, name))
            {
                Work.Step();
                chooser.Choose(own, AffectedSources.Filter, []);
                chooser.TakeWhole(own, "a filter as a person wrote it selects it");
            }
        }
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

        return new AffectedLeg(leg, 0, [], [.. ask.Answer.Doubts, runner], true)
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

            if (ShardedTests.UnitOf(strategy, unitOf, test.Reported())?.Unit is not { } unit)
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

        return new AffectedLeg(leg, listing.Units.Count, WithTheirGroups(listing, held, AffectedSources.Again), [], false) { Again = true, Absent = absent };
    }

    /// <summary>
    /// The units <paramref name="leg"/> runs to run the tests <paramref name="asked"/> names, of <paramref name="listing"/> -
    /// what its runner listed on the leg's own build, as its command runs its tests: each name found in it by the one rule a
    /// name given for a leg is (<see cref="Finding"/>) - each unit that holds one chosen once, in the listing's order, with the names it holds
    /// and the units it must run in one process with (<see cref="Shards.TestUnit.Together"/>). A unit's own name runs it whole; a
    /// test's, that test alone, or the whole unit, saying why, where its runner is given no less (<see cref="AffectedUnit.WholeBecause"/>). Where the listing holds any
    /// name neither as a unit's nor as a test's, or any whose tests it says its runner runs none of - a unit's every test,
    /// or each test of that name in the unit it is found in, skipped, disabled or run only where that is asked for
    /// (<see cref="Shards.ListedTest.Off"/>) - nothing is chosen, and each such name is <see cref="AffectedLeg.Absent"/> or
    /// <see cref="AffectedLeg.Off"/>, once, in the order asked: a name is never read as its runner's filter or pattern, so
    /// one the listing does not hold names nothing, and one it runs none of would run nothing it names. A step for each unit
    /// indexed, each test of a unit a name is found in, each name asked of and each unit of a group chosen
    /// (<see cref="Work.Step"/>): linear in what is given.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="asked">The tests named.</param>
    /// <param name="strategy">The strategy that listed it: whether its runner can be given one test.</param>
    /// <param name="listing">What its runner listed of the leg's own build.</param>
    public static AffectedLeg Asked(string leg, NamedTestsAsk asked, ITestShardStrategy strategy, TestListing listing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(listing);

        var find = Finding(listing);
        var found = new List<(string Unit, string Test)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var absent = new List<string>();
        var off = new List<string>();
        var running = Running(listing);

        foreach (var name in asked.Tests)
        {
            Work.Step();

            if (!seen.Add(name))
            {
                continue;
            }

            var unit = find(name);

            if (unit is null)
            {
                absent.Add(name);
                continue;
            }

            if (!running(unit, name))
            {
                off.Add(name);
                continue;
            }

            found.Add((unit, name));
        }

        if (absent.Count > 0 || off.Count > 0)
        {
            return new AffectedLeg(leg, listing.Units.Count, [], [], false) { Asked = true, Absent = absent, Off = off };
        }

        var chooser = new Chooser(listing, strategy.TakesWhole);

        foreach (var (name, test) in found)
        {
            Work.Step();
            var unit = chooser.Named(name);
            chooser.Choose(unit, AffectedSources.Asked, []).Holds(test);
            chooser.Take(unit, test, test);
        }

        return new AffectedLeg(leg, listing.Units.Count, chooser.Picked(), [], false) { Asked = true, ListedTests = chooser.Tests };
    }

    /// <summary>
    /// Whether a name found in a unit of <paramref name="listing"/> (<see cref="Finding"/>) names a test its runner runs: the
    /// unit's own name, where any of its tests runs (<see cref="Shards.TestUnit.RunsNone"/>); else a name its tests are
    /// listed by, where it is none of those the unit runs no test of, as the one owner of that reads them
    /// (<see cref="Shards.TestUnit.NamesOff"/>), which <c>list_tests</c> says of it too. Read once for each unit, the first
    /// time a name is found in it: a step for each unit indexed, and each test of a unit asked of (<see cref="Work.Step"/>).
    /// </summary>
    private static Func<string, string, bool> Running(TestListing listing)
    {
        var units = new Dictionary<string, Shards.TestUnit>(StringComparer.Ordinal);
        var offOf = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var unit in listing.Units)
        {
            Work.Step();
            units.TryAdd(unit.Name, unit);
        }

        return (unit, name) =>
        {
            var held = units[unit];

            if (name == unit)
            {
                return !held.RunsNone;
            }

            if (!offOf.TryGetValue(unit, out var off))
            {
                offOf[unit] = off = held.NamesOff().ToHashSet(StringComparer.Ordinal);
            }

            return !off.Contains(name);
        };
    }

    /// <summary>
    /// Each unit of <paramref name="listing"/> that <paramref name="held"/> chooses, by its name with the names it holds, and
    /// each unit it must run in one process with (<see cref="Shards.TestUnit.Together"/>) - a unit chosen brings each other of
    /// its group - each once, in the listing's order, of <paramref name="source"/>: the one owner of a choice by name pulling
    /// in its groups. A step for each unit indexed and each unit of a group chosen (<see cref="Work.Step"/>).
    /// </summary>
    private static IReadOnlyList<AffectedUnit> WithTheirGroups(TestListing listing, IReadOnlyDictionary<string, List<string>> held, string source)
    {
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

        return
        [
            .. listing.Units
                .Where(unit => chosen.Contains(unit.Name) && named.Add(unit.Name))
                .Select(unit => new AffectedUnit(unit.Name, source, held.TryGetValue(unit.Name, out var tests) ? [.. tests] : [], [], [])),
        ];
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

        return new AffectedLeg(leg, listed, [], [], true) { WholeBecause = why, Again = true };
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

        return new AffectedLeg(leg, 0, [], [runner], true)
        {
            WholeBecause = runner.Said,
            Untold = [.. kept.Named.Select(name => new AffectedUntold(name, NotListed))],
            ByItems = !asRan && !kept.Step,
            Given = !asRan && kept.Step,
            Again = asRan,
            AsRan = asRan,
        };
    }

    /// <summary>Whether the runner <paramref name="strategy"/> serves may run a test of the projects taken whole for <paramref name="lack"/>: one of a framework they may be of, or where either names none.</summary>
    internal static bool MayRun(ITestShardStrategy strategy, AffectedLack lack)
        => strategy.Frameworks.Count == 0 || lack.Frameworks.Count == 0 || lack.Frameworks.Intersect(strategy.Frameworks, StringComparer.Ordinal).Any();

    /// <summary>
    /// Chooses each unit of the projects taken whole as a language's resolver lacked what binds one (<see cref="AffectedAnswer.Lacking"/>),
    /// by the files they are built of and the types they declare (<see cref="ITestShardStrategy.OfProjects"/>), so one that runs a
    /// test the graph does not know - a class that only inherits its tests - is chosen as those it knows are. A unit of any other
    /// project is not: what the graph does not know of one is said as it is where nothing is lacking - but where one of the projects is of a language nothing
    /// reads (<see cref="AffectedLack.Unread"/>), each unit that holds no test the graph knows is chosen, as any may be that project's.
    /// Each runs whole, though a change reaches a test of it the graph knows too (<see cref="AffectedUnit.WholeBecause"/>).
    /// </summary>
    private static void Lacked(AffectedAnswer answer, ITestShardStrategy strategy, TestListing listing, Chooser chooser)
    {
        List<TestUnit>? unknown = null;

        foreach (var lack in answer.Lacking.Where(lack => MayRun(strategy, lack)))
        {
            foreach (var unit in strategy.OfProjects(listing, lack).Where(chooser.Holds))
            {
                Work.Step();
                Choose(lack, unit, "is of a project taken whole for it", $"it is of a project taken whole, for {lack.Of} is bound to nothing here");
            }

            // What a project of a language nothing reads declares is told by none: its units are among those that hold no test the graph knows.
            foreach (var unit in lack.Unread.Count == 0 ? [] : (unknown ??= [.. new UntoldAsk([.. answer.Tests.Select(reach => reach.Test)], [], answer.Known).UnknownTo(strategy, listing).Select(one => one.Unit).Where(chooser.Holds)]))
            {
                Work.Step();
                Choose(lack, unit, $"holds no test the graph knows, as one of {AffectedLeg.Quoted(lack.Unread)} does", $"it may be of a project of a language nothing reads, {AffectedLeg.Quoted(lack.Unread)}");
            }
        }

        // Whole, whatever test of it a change reaches besides: the others are what the graph does not know.
        void Choose(AffectedLack lack, TestUnit unit, string why, string whole)
        {
            chooser.Choose(unit, AffectedSources.Changes, [new AffectedStep($"lacking:{lack.Of}", lack.Of, "is bound to nothing here"), new AffectedStep($"unit:{unit.Name}", unit.Name, why)]).SelectedBy(lack.Changes);
            chooser.TakeWhole(unit, whole);
        }
    }

    /// <summary>
    /// Whether <paramref name="test"/>, which no unit holds, is of a framework the runner <paramref name="strategy"/> serves
    /// does not run - so another leg's: the graph names its frameworks and the strategy its own, and they
    /// share none. Where either names none, it may be this leg's, and is not passed over.
    /// </summary>
    internal static bool IsElsewhere(ITestShardStrategy strategy, AffectedTest test)
        => test.Frameworks.Count > 0
            && strategy.Frameworks.Count > 0
            && !test.Frameworks.Intersect(strategy.Frameworks, StringComparer.Ordinal).Any();

    /// <summary>A test the graph says a change reaches, in the selection's words, with what reaches it.</summary>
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

        // How many tests the units of a name hold, together: a name chosen is given every unit of it. None where one names none.
        private readonly Dictionary<string, int?> _holds = new(StringComparer.Ordinal);

        // How many units each name has.
        private readonly Dictionary<string, int> _alike = new(StringComparer.Ordinal);

        // Where the units of each name are, and, of each asked for a part, the names its tests are listed by, each with whether its runner can be given that alone.
        private readonly Dictionary<string, List<int>> _named = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, bool>> _parts = new(StringComparer.Ordinal);
        private readonly string? _takesWhole;

        public Chooser(TestListing listing, string? takesWhole)
        {
            _takesWhole = takesWhole;
            _units = listing.Units;
            _chosen = new Choosing?[_units.Count];

            for (var at = 0; at < _units.Count; at++)
            {
                Work.Step();

                var unit = _units[at];
                int? holds = unit.Tests.Count == 0 ? null : unit.Tests.Count;

                _holds[unit.Name] = _holds.TryGetValue(unit.Name, out var others) ? others + holds : holds;
                Tests = at == 0 ? holds : Tests + holds;
                _alike[unit.Name] = _alike.GetValueOrDefault(unit.Name) + 1;

                if (!_named.TryGetValue(unit.Name, out var places))
                {
                    _named[unit.Name] = places = [];
                }

                places.Add(at);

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

        /// <summary>How many tests the listing holds; <see langword="null"/> where it names none of some unit's, or holds no unit.</summary>
        public long? Tests { get; }

        /// <summary>The first unit of the listing by <paramref name="name"/>, one it holds.</summary>
        public TestUnit Named(string name) => _units[_named[name][0]];

        /// <summary>Whether <paramref name="unit"/> is one of the listing's own.</summary>
        public bool Holds(TestUnit unit) => _place.ContainsKey(unit);

        /// <summary>Chooses <paramref name="unit"/>, one of the listing's own.</summary>
        public Choosing Choose(TestUnit unit, string source, IReadOnlyList<AffectedStep> path) => Choose(_place[unit], source, path);

        /// <summary>Chooses the unit at <paramref name="at"/> of the listing, and the group it runs in with it, once.</summary>
        public Choosing Choose(int at, string source, IReadOnlyList<AffectedStep> path)
        {
            var choosing = _chosen[at] ??= Named(at, source, path);

            choosing.Itself(source, path);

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

        /// <summary>
        /// Gives each unit that needs or cleans up a fixture the changes and the way of the unit that sets it up, where that has any and it has none: it runs what that left. On through a set-up that needs another;
        /// each fixture is followed once, from the first unit that brings it. Such units are one group (<see cref="TestUnit.Together"/>), so this chooses none: it says what brought each.
        /// </summary>
        public void Bring()
        {
            var needing = Keyed(fixtures => fixtures.Needs);
            var cleaning = Keyed(fixtures => fixtures.CleansUp);
            var brought = new HashSet<string>(StringComparer.Ordinal);
            var left = new Queue<int>(needing.Count + cleaning.Count == 0 ? [] : Enumerable.Range(0, _units.Count).Where(at => _units[at].Fixtures is not null && _chosen[at] is { IsChanged: true }));

            while (left.TryDequeue(out var at))
            {
                foreach (var fixture in _units[at].Fixtures!.SetsUp.Where(brought.Add))
                {
                    foreach (var (other, how) in needing[fixture].Select(other => (other, "needs")).Concat(cleaning[fixture].Select(other => (other, "cleans up"))))
                    {
                        Work.Step();

                        // All of it runs what that left, whatever test of it a change reaches besides.
                        _chosen[other]?.Whole($"it {how} what '{_units[at].Name}' sets up, which the changes come to", besides: true);

                        if (_chosen[other] is { IsChanged: false } choosing)
                        {
                            var fixtures = _units[other].Fixtures!;

                            choosing.By(_chosen[at]!, new AffectedStep(fixtures.Id, fixtures.Said, $"{how} the fixture that '{_units[at].Name}' sets up"));
                            left.Enqueue(other);
                        }
                    }
                }
            }

            ILookup<string, int> Keyed(Func<UnitFixtures, IReadOnlyList<string>> of)
                => Enumerable.Range(0, _units.Count).Where(at => _units[at].Fixtures is not null).SelectMany(at => of(_units[at].Fixtures!).Select(fixture => (fixture, at))).ToLookup(one => one.fixture, one => one.at, StringComparer.Ordinal);
        }

        /// <summary>
        /// Runs of <paramref name="unit"/>, one chosen, the tests listed by <paramref name="name"/>, with whatever else is
        /// taken of it; or all of it, saying why, where its runner is given no less, or it lists no test by that name.
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <param name="name">What it lists the test by; null where that cannot be told.</param>
        /// <param name="said">The test, as a line names it.</param>
        public void Take(TestUnit unit, string? name, string said)
        {
            var choosing = _chosen[_place[unit]]!;

            if (_takesWhole is { } whole)
            {
                choosing.Whole(whole);
                return;
            }

            if (!_parts.TryGetValue(unit.Name, out var parts))
            {
                _parts[unit.Name] = parts = new(StringComparer.Ordinal);

                foreach (var test in _named[unit.Name].SelectMany(at => Work.Each(_units[at].Tests)))
                {
                    parts[test.Name] = parts.GetValueOrDefault(test.Name, true) && test.Alone is not null;
                }
            }

            // One test, or none its runner lists by name, or the test is the unit itself: it is the least there is.
            if (parts.Count <= 1 || name == unit.Name)
            {
                choosing.Whole(null);
            }
            else if (name is null || !parts.TryGetValue(name, out var alone))
            {
                choosing.Whole($"it lists no test by the name '{name ?? said}', which it is to run");
            }
            else if (alone)
            {
                choosing.Take(name);
            }
            else
            {
                choosing.Whole("its runner cannot be given that test alone by a name it reads as written");
            }
        }

        /// <summary>Runs all of <paramref name="unit"/>, one chosen, whatever of it is taken besides.</summary>
        /// <param name="unit">The unit.</param>
        /// <param name="why">Why, as a clause.</param>
        public void TakeWhole(TestUnit unit, string why) => _chosen[_place[unit]]!.Whole(why, besides: true);

        /// <summary>Every unit chosen, each name once, in the listing's order. A step for each test of one run in part (<see cref="Work.Step"/>).</summary>
        public IReadOnlyList<AffectedUnit> Picked() => [.. _chosen.OfType<Choosing>().Distinct().Select(Parted).Select(unit => unit with { Holds = _holds[unit.Name], Alike = _alike[unit.Name] is > 1 and var alike ? alike : null })];

        private AffectedUnit Parted(Choosing choosing)
        {
            var unit = choosing.Unit();

            if (choosing.Taken is not { } taken)
            {
                return unit with { WholeBecause = choosing.WholeBecause };
            }

            var tests = _named[unit.Name].SelectMany(at => Work.Each(_units[at].Tests)).ToList();
            var run = tests.Where(test => taken.Contains(test.Name)).ToList();

            return run.Count == tests.Count ? unit : unit with { Only = [.. run.Select(test => test.Name).Distinct(StringComparer.Ordinal)], Runs = run.Count };
        }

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
        private string _source = source;
        private IReadOnlyList<AffectedStep> _path = path;
        private bool _itself;
        private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
        private (string? Why, bool Besides)? _whole;

        /// <summary>The names of the tests of it that run; null where all do - one of them what brought it takes, or none, as of a unit that only runs in one process with another.</summary>
        public IReadOnlySet<string>? Taken => _whole is not null || _taken.Count == 0 ? null : _taken;

        /// <summary>Why it runs whole, where what chose it names some of its tests; null where nothing does.</summary>
        public string? WholeBecause => _whole is { } whole && (!whole.Besides || _taken.Count > 0) ? whole.Why : null;

        /// <summary>Runs the tests of it listed by <paramref name="name"/>.</summary>
        public void Take(string name) => _taken.Add(name);

        /// <summary>Runs all of it: the first reason given is said - one that stands <paramref name="besides"/> what the changes reach, only where they reach some of its tests.</summary>
        public void Whole(string? why, bool besides = false) => _whole ??= (why, besides);

        /// <summary>
        /// Chooses the unit for itself: the first that does says what it is chosen by and the way to it, whatever a unit it
        /// runs in one process with was chosen by before.
        /// </summary>
        public void Itself(string source, IReadOnlyList<AffectedStep> path)
        {
            if (!_itself)
            {
                (_itself, _source, _path) = (true, source, path);
            }
        }

        /// <summary>Whether a change selected it.</summary>
        public bool IsChanged => _changes.Count > 0;

        /// <summary>Chooses it by what chose <paramref name="other"/>, with one step more.</summary>
        public void By(Choosing other, AffectedStep step)
        {
            Itself(other._source, [.. other._path, step]);
            SelectedBy(other._changes);
        }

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
        public AffectedUnit Unit() => new(unit.Name, _source, [.. _tests], [.. _changes], _path);
    }
}
