using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// The ask of a run again of one leg's red tests (<see cref="AffectedSources.Again"/>): the tests a run of it reported red,
/// each by its name and as its report named it, to be run again to tell who broke it. The leg lists its tests on its own
/// build, runs only the units that hold them, and says each its listing holds no unit for as absent, never run under a
/// filter; where nothing names a red test of it - its build failed, or its runner wrote no report of each test - the leg
/// itself is the one red test, and it runs again as the run that found it red ran it (<see cref="AsRan"/>): the units that
/// run chose, found again by their names, and those it listed under a filter as a person wrote it listed under it again; or
/// every test its filter gave it - whole only where that run ran it whole.
/// Leg-independent and storable, so it travels to a host that runs the leg.
/// </summary>
/// <param name="Tests">The red tests, each once, as the leg's line named them (<see cref="LegRed.Tests"/>).</param>
public sealed record AgainAsk(IReadOnlyList<LegRedTest> Tests)
{
    /// <summary>The record's schema this build writes.</summary>
    public const int CurrentSchema = 1;

    /// <summary>
    /// The hidden option of <c>test</c> that carries it, as the bytes it is kept as read as their base64 text, to the host that
    /// runs the leg for the machine that asked (<see cref="Carried"/>): typed by nobody.
    /// </summary>
    public const string Option = "--again";

    /// <summary>Why a leg whose ask names no red test runs whole: the leg itself is the one red test.</summary>
    public const string ItsLeg = "no test of it was named red - its build failed, or its tests write no report of each test the harness reads - so the leg itself is the one red test";

    /// <summary>The record's schema.</summary>
    public int Schema { get; init; } = CurrentSchema;

    /// <summary>
    /// Of an ask that names no red test, what the run that found the leg red chose of it, which it runs again so
    /// (<see cref="AsRan"/>): the units it chose, each found again by its name in what the leg's runner lists now, the
    /// units named for its work item, found as they are written, and the filters as a person wrote them it listed under,
    /// listed under again as written (<see cref="AffectedTogether.Filters"/>) - run as what the run's work items
    /// kept on a leg is (<see cref="AffectedTests.Kept"/>), never whole. <see langword="null"/> where that run chose nothing.
    /// </summary>
    public AffectedTogether? Ran { get; init; }

    /// <summary>
    /// Of an ask that names no red test, the filter the run that found the leg red was given where it chose nothing, which
    /// the leg runs again under (<see cref="AsRan"/>); none where it was given none, and where it chose.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// Whether it names no red test, so the leg itself is the one red test (<see cref="ItsLeg"/>), run again as the run that
    /// found it red ran it (<see cref="AsRan"/>).
    /// </summary>
    [JsonIgnore]
    public bool Whole => Tests.Count == 0;

    /// <summary>
    /// Why the leg of an ask that names no red test runs as it does: the leg itself is the one red test, run under the
    /// filter the run that found it red was given, where it was given one.
    /// </summary>
    [JsonIgnore]
    public string Why => Filters.Count == 0 ? ItsLeg : $"{ItsLeg}, run under the filter the run that found it red was given: {string.Join(", ", Filters)}";

    /// <summary>
    /// The ask that runs again a leg whose one red test is the leg itself as the run that found it red ran it - the one owner
    /// of what that run ran: the units it chose (<paramref name="chose"/>), those named for its work item given again as
    /// they were, and the filters as a person wrote them its runner listed under (<see cref="AffectedLeg.Filters"/>) given
    /// again as written, so every unit listed so is found again as that run found it - never a unit of them looked up by its
    /// name, which one listed only under the filter would be gone; else every test the filter it was given chooses
    /// (<paramref name="filters"/>) - every test of the leg where it was given none, or where it ran whole for its work item.
    /// </summary>
    /// <param name="chose">What that run chose of the leg, as its line kept it (<see cref="Execution.LegEntry.Affected"/>); <see langword="null"/> where it chose nothing.</param>
    /// <param name="filters">The filter that run was given, where it chose nothing.</param>
    public static AgainAsk AsRan(AffectedLeg? chose, IReadOnlyList<string> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);

        return chose switch
        {
            null => new AgainAsk([]) { Filters = filters },
            { Whole: true } => new AgainAsk([]),

            // A unit named for its item is found again by the name it was named by, and one listed under a filter as a
            // person wrote it by listing under the filter again, where its runner lists it then: as a unit of the listing
            // alone, one its command runs only where it is named, or only under the filter, would be gone.
            _ => new AgainAsk([])
            {
                Ran = new AffectedTogether([.. chose.Units.Where(unit => unit.Source is not (AffectedSources.Named or AffectedSources.Filter)).SelectMany(unit => unit.Naming)], chose.NamedFor) { Filters = chose.Filters },
            },
        };
    }

    /// <summary>
    /// The names it asks of, each once, as the run that named each red named it: what a run again says how each came out by
    /// (<see cref="AgainOutcomes"/>).
    /// </summary>
    [JsonIgnore]
    public AskedTests Asked => AskedTests.Reported(Tests.Select(test => test.Name).ToHashSet(StringComparer.Ordinal));

    /// <summary>It as the bytes a dispatch carries to a host that runs the leg (<see cref="Option"/>): its record's own shape on one line.</summary>
    public byte[] Carried() => JsonSerializer.SerializeToUtf8Bytes(this, JsonStateFile.LineOptions);

    /// <summary>The ask <paramref name="carried"/> holds, as a host reads what the machine that asked gave it as <see cref="Option"/>.</summary>
    /// <param name="carried">The base64 text of the bytes <see cref="Carried"/> made.</param>
    /// <exception cref="HarnessException">It is no ask this build reads, saying why: nothing was run.</exception>
    public static AgainAsk OfCarried(string carried)
    {
        ArgumentNullException.ThrowIfNull(carried);

        AgainAsk? ask;

        try
        {
            ask = JsonSerializer.Deserialize<AgainAsk>(Convert.FromBase64String(carried), JsonStateFile.Options);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw Refused(ex.Message, ex);
        }

        return ask is null ? throw Refused("it holds nothing", null)
            : ask.Problem() is { } problem ? throw Refused(problem, null)
            : ask;

        static HarnessException Refused(string why, Exception? inner)
            => new(HarnessExit.UsageError, $"{Option} carries no red tests to run again this build reads, so no test was run: {why}.", inner);
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Tests is null ? "it says no list of red tests"
            : Tests.Any(test => test is null || string.IsNullOrWhiteSpace(test.Name)) ? "it names a red test by nothing"
            : Filters is null || Filters.Any(string.IsNullOrWhiteSpace) ? "it says the filter the run that found the leg red was given, and not all of it"
            : !Whole && (Ran is not null || Filters.Count > 0) ? "it names red tests, and what the run that found the leg red ran of it beside them, which is asked only where the leg itself is the one red test"
            : Ran is not null && Filters.Count > 0 ? "it says both the units the run that found the leg red chose and a filter it was given, and that run was given a filter only where it chose nothing"
            : Ran?.Problem() is { } ran ? $"what the run that found the leg red chose of it: {ran}"
            : null);
}

/// <summary>
/// The tests a run asks how each came out, and which of them a test a report named tells (<see cref="AgainOutcomes.Tell"/>):
/// a run again's red tests, each as the run that named it red named it (<see cref="Reported"/>), or tests named to run, each
/// as the leg's listing names it (<see cref="Listed"/>).
/// </summary>
public sealed class AskedTests
{
    private readonly Func<ReportedTest, IEnumerable<string>> _of;

    private AskedTests(Func<ReportedTest, IEnumerable<string>> of) => _of = of;

    /// <summary>
    /// A run again's red tests, by <paramref name="names"/>, each as a report named it: a test a report names tells its own
    /// name (<see cref="ReportedTest.Full"/>), where it is one of them - a file's word that it was loaded among them, which a
    /// red test of that name was.
    /// </summary>
    /// <param name="names">The names asked of, each as the run that named it red named it.</param>
    public static AskedTests Reported(IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return new(test => names.Contains(test.Full) ? [test.Full] : []);
    }

    /// <summary>
    /// Tests named to run, by <paramref name="names"/>, each as <paramref name="listing"/> names it - a unit's own name, or a
    /// name its tests are listed by (<see cref="NamedTestsAsk"/>): a test a report names is found in the listing through the
    /// one rule a test a report named is (<see cref="Shards.ShardedTests.UnitOf"/>), which answers the name it is found by and
    /// the unit that holds it, and tells that name, where it was named and is no unit's own, and the unit, where that was
    /// named. A file's word that it was loaded tells nothing of a name unless it is red:
    /// that a file loaded says no test of it ran. Made once for the listing, a step for each name a unit lists
    /// (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="strategy">The strategy that serves the leg's runner, which listed it.</param>
    /// <param name="listing">What its runner listed of the leg's own build.</param>
    /// <param name="names">The names asked of, each as the listing names it.</param>
    public static AskedTests Listed(Shards.ITestShardStrategy strategy, Shards.TestListing listing, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(names);

        var named = names.ToHashSet(StringComparer.Ordinal);
        var unitOf = Shards.ShardedTests.UnitsOf(listing);
        var units = new HashSet<string>(StringComparer.Ordinal);

        foreach (var unit in listing.Units)
        {
            Work.Step();
            units.Add(unit.Name);
        }

        return new(Telling);

        IEnumerable<string> Telling(ReportedTest test)
        {
            if ((test.Loaded && !test.Red) || Shards.ShardedTests.UnitOf(strategy, unitOf, test) is not var (name, unit))
            {
                yield break;
            }

            if (named.Contains(unit))
            {
                yield return unit;
            }

            if (name != unit && !units.Contains(name) && named.Contains(name))
            {
                yield return name;
            }
        }
    }

    /// <summary>The names asked of that <paramref name="test"/>, as a report named it, tells.</summary>
    /// <param name="test">
    /// A test a report named: its source named from where the leg's tests start where they are found in a listing
    /// (<see cref="Listed"/>), as each part's reports of a run of tests named are read (<c>ShardReports.Read</c>); a run
    /// again's, told by name alone (<see cref="Reported"/>), reads no source.
    /// </param>
    internal IEnumerable<string> Of(ReportedTest test) => _of(test);
}

/// <summary>
/// How a test a run asked of came out - a red test run again, or a test named to run (<see cref="LegAgainTest.Came"/>): told
/// by what the run's reports say of every test that tells its name (<see cref="AskedTests"/>) - red where any says it red,
/// else passed where any says it ran, else skipped - or said where nothing of the run could tell it.
/// </summary>
public static class AgainOutcomes
{
    /// <summary>A report says it ran, and none says it red.</summary>
    public const string Passed = "passed";

    /// <summary>A report says it red.</summary>
    public const string Red = "red";

    /// <summary>Every report that names it says it did not run: skipped, disabled, or left for a run that asks for it.</summary>
    public const string Skipped = "skipped";

    /// <summary>No unit of the leg's listing holds it, so nothing ran it: an item may have added it, or the tree has changed, or a call named what its listing does not hold.</summary>
    public const string Absent = "absent";

    /// <summary>Its unit ran, or the leg ran whole, and no report read whole names it.</summary>
    public const string Unreported = "unreported";

    /// <summary>Every outcome, in the order a record counts them.</summary>
    public static IReadOnlyList<string> All { get; } = [Passed, Red, Skipped, Absent, Unreported];

    /// <summary>
    /// Tells <paramref name="test"/> into <paramref name="came"/>, of each name <paramref name="asked"/> says it tells
    /// (<see cref="AskedTests"/>): what it came to joins what reports already said of that name, red over passed over
    /// skipped. A file a report says was loaded is red where it says the file failed, else passed.
    /// </summary>
    /// <param name="came">What each name came to so far.</param>
    /// <param name="asked">The tests a run asks of; <see langword="null"/> where none is asked, and nothing is told.</param>
    /// <param name="test">A test a report named, its source named as <see cref="AskedTests.Of"/> reads it.</param>
    internal static void Tell(Dictionary<string, string> came, AskedTests? asked, ReportedTest test)
    {
        if (asked is null)
        {
            return;
        }

        var now = Of(test);

        foreach (var name in asked.Of(test))
        {
            came[name] = Worse(came.GetValueOrDefault(name), now);
        }
    }

    /// <summary>What a report says <paramref name="test"/> came to.</summary>
    /// <param name="test">A test, or a file a report says was loaded.</param>
    internal static string Of(ReportedTest test) => test.Red ? Red : test.Ran || test.Loaded ? Passed : Skipped;

    /// <summary>What each name came to over every part of a run - each shard's, and the whole command's - each joined as <see cref="Tell"/> joins.</summary>
    /// <param name="parts">What each part's reports said.</param>
    internal static Dictionary<string, string> Together(IEnumerable<IReadOnlyDictionary<string, string>> parts)
    {
        var came = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var part in parts)
        {
            foreach (var (name, now) in part)
            {
                came[name] = Worse(came.GetValueOrDefault(name), now);
            }
        }

        return came;
    }

    /// <summary>Of two outcomes reports said of one name, the one it came to: red over passed over skipped.</summary>
    /// <param name="one">What was said before; <see langword="null"/> where nothing was.</param>
    /// <param name="other">What is said now.</param>
    internal static string Worse(string? one, string other)
        => one == Red || other == Red ? Red : one == Passed || other == Passed ? Passed : Skipped;
}

/// <summary>
/// How each name the leg's listing gives came out of one part of its run - a shard, or the leg's one process - beside the names
/// its reports give, which a test's own outcome says: the unit that holds a test and the name it is listed by, found through
/// the one rule a test a report named is (<see cref="Shards.ShardedTests.UnitOf"/>). The one owner of it, for a leg in shards
/// and in one process.
/// </summary>
/// <remarks>
/// A run given a filter as written ran some tests of a unit, and none knows which it left; and a unit chosen in part ran those
/// alone: a unit is told by either only where a test of it is red, never as a whole, for a part that passed is no unit that did. Where nothing was listed, the names are the first its runner says it lists such a test
/// by (<see cref="Shards.ITestShardStrategy.ListedAs"/>) - never a later one, which only a listing tells from another test's -
/// and the class its report names it of. A file's word that it was loaded tells nothing unless it is red.
/// </remarks>
/// <param name="strategy">The strategy that serves the leg's runner.</param>
/// <param name="unitOf">Each name the listing's units list, with the unit that holds it (<see cref="Shards.ShardedTests.UnitsOf"/>); <see langword="null"/> where nothing was listed.</param>
/// <param name="filtered">Whether the leg ran under a filter given as written.</param>
/// <param name="parts">The units that ran in part (<see cref="AffectedUnit.Only"/>), by name; none where every one ran whole.</param>
internal sealed class NamesCame(Shards.ITestShardStrategy strategy, IReadOnlyDictionary<string, string>? unitOf, bool filtered, IReadOnlySet<string> parts)
{
    private readonly Dictionary<string, string> _came = new(StringComparer.Ordinal);

    /// <summary>Each title a source file's tests are named by, with that file - none where several give it - and how it came out.</summary>
    private readonly Dictionary<string, (string? File, string Came)> _titles = new(StringComparer.Ordinal);

    /// <summary>Tells what <paramref name="test"/> came to of each name that is its.</summary>
    /// <param name="test">A test a report named, its source named from where the leg's tests start.</param>
    public void Tell(ReportedTest test)
    {
        if (test.Loaded && !test.Red)
        {
            return;
        }

        var now = AgainOutcomes.Of(test);

        foreach (var name in Names(test))
        {
            _came[name] = AgainOutcomes.Worse(_came.GetValueOrDefault(name), now);
        }

        if (!test.Loaded && test is { Class: null, Source: { } file })
        {
            Titled(test.Name, file, now);
        }
    }

    /// <summary>
    /// What each name came to over every part of the run, red over passed over skipped: with the title of a test where one source
    /// file alone gives it, of a run of every test of the leg - of any other, a title another file may hold too tells only that
    /// it is red.
    /// </summary>
    /// <param name="parts">Each part's.</param>
    /// <param name="whole">Whether they ran every test of the leg.</param>
    public static IReadOnlyDictionary<string, string> Together(IReadOnlyList<NamesCame> parts, bool whole)
    {
        ArgumentNullException.ThrowIfNull(parts);

        if (parts.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var first = parts[0];

        foreach (var part in parts.Skip(1))
        {
            foreach (var (name, now) in part._came)
            {
                first._came[name] = AgainOutcomes.Worse(first._came.GetValueOrDefault(name), now);
            }

            foreach (var (title, (file, now)) in part._titles)
            {
                first.Titled(title, file, now);
            }
        }

        foreach (var (title, (file, now)) in first._titles.Where(title => title.Value.Came == AgainOutcomes.Red || (whole && title.Value.File is not null)))
        {
            first._came[title] = AgainOutcomes.Worse(first._came.GetValueOrDefault(title), now);
        }

        return first._came;
    }

    private void Titled(string title, string? file, string now)
        => _titles[title] = _titles.TryGetValue(title, out var before)
            ? (before.File == file ? file : null, AgainOutcomes.Worse(before.Came, now))
            : (file, now);

    private IEnumerable<string> Names(ReportedTest test)
    {
        // A red test is its unit's whatever the run left out; anything else says nothing of a unit a filter may have cut, or
        // of which only a part ran.
        if (unitOf is null)
        {
            return !filtered || test.Red ? strategy.ListedAs(test).Take(1).Concat(test.Class is { } of ? [of] : []).Distinct(StringComparer.Ordinal) : [];
        }

        if (Shards.ShardedTests.UnitOf(strategy, unitOf, test) is not var (name, unit))
        {
            return [];
        }

        var unitToo = test.Red || (!filtered && !parts.Contains(unit));

        return name == unit ? unitToo ? [unit] : []
            : unitToo ? [unit, name] : [name];
    }
}

/// <summary>One test a run asked of - a red test run again, or a test named to run - and how it came out.</summary>
/// <param name="Name">The test, as the run that named it red named it, or as the call that named it to run named it: a unit's name or a test's, as the leg's listing names it.</param>
/// <param name="Unit">The unit of the leg's listing that holds it, which was run; <see langword="null"/> where none does, or the leg ran whole.</param>
/// <param name="Came">How it came out (<see cref="AgainOutcomes"/>).</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Name"/> and <paramref name="Came"/> must be there, as every writer of one writes both; <paramref name="Unit"/> is left out where it is null, and read so.</remarks>
public sealed record LegAgainTest([property: JsonRequired] string Name, string? Unit, [property: JsonRequired] string Came)
{
    /// <summary>
    /// How each test <paramref name="ask"/> names came out: absent where the choice found no unit for it, else what the run's
    /// reports said of its name, or unreported where none read whole said anything.
    /// </summary>
    /// <param name="ask">The red tests asked of.</param>
    /// <param name="choice">What the leg chose to run them by: each unit with the names it holds, and the names absent.</param>
    /// <param name="came">What the run's reports said of each name asked of.</param>
    public static IReadOnlyList<LegAgainTest> Of(AgainAsk ask, AffectedLeg? choice, IReadOnlyDictionary<string, string> came)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return Of(ask.Tests.Select(test => test.Name), choice, came);
    }

    /// <summary>
    /// How each of <paramref name="names"/> came out, in the order given: absent where the choice found no unit for it, else
    /// what the run's reports said of it, or unreported where none read whole said anything - the one reader of how each test
    /// a run asked of came out, of a run again and of tests named to run alike.
    /// </summary>
    /// <param name="names">The tests asked of, each once.</param>
    /// <param name="choice">What the leg chose to run them by: each unit with the names it holds, and the names absent.</param>
    /// <param name="came">What the run's reports said of each name asked of.</param>
    public static IReadOnlyList<LegAgainTest> Of(IEnumerable<string> names, AffectedLeg? choice, IReadOnlyDictionary<string, string> came)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(came);

        var absent = (choice?.Absent ?? []).ToHashSet(StringComparer.Ordinal);
        var unitOf = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var unit in choice?.Units ?? [])
        {
            foreach (var test in unit.Tests)
            {
                unitOf.TryAdd(test, unit.Name);
            }
        }

        return [.. names.Select(name => new LegAgainTest(
            name,
            unitOf.GetValueOrDefault(name),
            absent.Contains(name) ? AgainOutcomes.Absent : came.GetValueOrDefault(name) ?? AgainOutcomes.Unreported))];
    }
}
