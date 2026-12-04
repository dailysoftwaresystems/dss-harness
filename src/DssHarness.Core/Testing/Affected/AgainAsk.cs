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
/// run chose, found again by their names, or every test its filter gave it - whole only where that run ran it whole.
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
    /// (<see cref="AsRan"/>): the units it chose, each found again by its name in what the leg's runner lists now, and the
    /// units named for its work item, as its runner takes them after its filter option - run as what the run's work items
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
    /// they were; else every test the filter it was given chooses (<paramref name="filters"/>) - every test of the leg where
    /// it was given none, or where it ran whole for its work item.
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

            // A unit named for its item is found again by the name it was named by, where its runner lists it then: as a
            // unit of the listing alone, one its command runs only where it is named would be gone.
            _ => new AgainAsk([]) { Ran = new AffectedTogether([.. chose.Units.Where(unit => unit.Source != AffectedSources.Named).Select(unit => unit.Name)], chose.NamedFor) },
        };
    }

    /// <summary>The names it asks of, each once: what a run again says how each came out by (<see cref="AgainOutcomes"/>).</summary>
    [JsonIgnore]
    public IReadOnlySet<string> Names => Tests.Select(test => test.Name).ToHashSet(StringComparer.Ordinal);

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
        => Schema != CurrentSchema ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : Tests is null ? "it says no list of red tests"
            : Tests.Any(test => test is null || string.IsNullOrWhiteSpace(test.Name)) ? "it names a red test by nothing"
            : Filters is null || Filters.Any(string.IsNullOrWhiteSpace) ? "it says the filter the run that found the leg red was given, and not all of it"
            : !Whole && (Ran is not null || Filters.Count > 0) ? "it names red tests, and what the run that found the leg red ran of it beside them, which is asked only where the leg itself is the one red test"
            : Ran is not null && Filters.Count > 0 ? "it says both the units the run that found the leg red chose and a filter it was given, and that run was given a filter only where it chose nothing"
            : Ran?.Problem() is { } ran ? $"what the run that found the leg red chose of it: {ran}"
            : null;
}

/// <summary>
/// How a test a run again asked of came out (<see cref="LegAgainTest.Came"/>): told by what the run's reports say of every
/// test of that name - red where any says it red, else passed where any says it ran, else skipped - or said where nothing
/// of the run could tell it.
/// </summary>
public static class AgainOutcomes
{
    /// <summary>A report says it ran, and none says it red.</summary>
    public const string Passed = "passed";

    /// <summary>A report says it red.</summary>
    public const string Red = "red";

    /// <summary>Every report that names it says it did not run: skipped, disabled, or left for a run that asks for it.</summary>
    public const string Skipped = "skipped";

    /// <summary>No unit of the leg's listing holds it, so nothing ran it: an item may have added it, or the tree has changed.</summary>
    public const string Absent = "absent";

    /// <summary>Its unit ran, or the leg ran whole, and no report read whole names it.</summary>
    public const string Unreported = "unreported";

    /// <summary>Every outcome, in the order a record counts them.</summary>
    public static IReadOnlyList<string> All { get; } = [Passed, Red, Skipped, Absent, Unreported];

    /// <summary>
    /// Tells <paramref name="test"/> into <paramref name="came"/>, where <paramref name="asked"/> asks of its name: what it
    /// came to joins what reports already said of that name, red over passed over skipped. A file a report says was loaded
    /// is red where it says the file failed, else passed.
    /// </summary>
    /// <param name="came">What each name came to so far.</param>
    /// <param name="asked">The names a run again asks of; <see langword="null"/> where none is asked, and nothing is told.</param>
    /// <param name="test">A test a report named.</param>
    internal static void Tell(Dictionary<string, string> came, IReadOnlySet<string>? asked, ReportedTest test)
    {
        if (asked is null || !asked.Contains(test.Full))
        {
            return;
        }

        var now = test.Red ? Red : test.Ran || test.Loaded ? Passed : Skipped;

        came[test.Full] = came.TryGetValue(test.Full, out var before) ? Worse(before, now) : now;
    }

    /// <summary>What each name came to over every part of a run - each shard's, and the whole command's - each joined as <see cref="Tell"/> joins.</summary>
    /// <param name="parts">What each part's reports said.</param>
    internal static Dictionary<string, string> Together(IEnumerable<IReadOnlyDictionary<string, string>> parts)
    {
        var came = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var part in parts)
        {
            foreach (var (name, now) in part)
            {
                came[name] = came.TryGetValue(name, out var before) ? Worse(before, now) : now;
            }
        }

        return came;
    }

    /// <summary>Of two outcomes reports said of one name, the one it came to: red over passed over skipped.</summary>
    private static string Worse(string one, string other)
        => one == Red || other == Red ? Red : one == Passed || other == Passed ? Passed : Skipped;
}

/// <summary>One red test a run again asked of, and how it came out.</summary>
/// <param name="Name">The test, as the run that named it red named it.</param>
/// <param name="Unit">The unit of the leg's listing that holds it, which was run; <see langword="null"/> where none does, or the leg ran whole.</param>
/// <param name="Came">How it came out (<see cref="AgainOutcomes"/>).</param>
public sealed record LegAgainTest(string Name, string? Unit, string Came)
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

        return [.. ask.Tests.Select(test => new LegAgainTest(
            test.Name,
            unitOf.GetValueOrDefault(test.Name),
            absent.Contains(test.Name) ? AgainOutcomes.Absent : came.GetValueOrDefault(test.Name) ?? AgainOutcomes.Unreported))];
    }
}
