using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.Output;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What one leg runs for a work item's changes (<see cref="AffectedTests.Units"/>): the units of its own listing - its
/// command as its tests run, with what its settings leave out - that hold a test the changes reach or a doubt adds, or that
/// its runner lists for the units named for the item, each with what selected it; or the whole leg, where something leaves
/// every test of it in doubt, saying what. Made once the leg is built, before any of its tests runs, and kept then in the
/// leg's records and on its line, whatever ends it.
/// </summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Listed">How many units its runner listed; 0 where it was not listed.</param>
/// <param name="Units">The units chosen, each once, in the listing's order.</param>
/// <param name="Doubts">The ask's doubts, then those of this leg's match, each once with why.</param>
/// <param name="Whole">Whether every test of the leg runs, saying why (<see cref="WholeBecause"/>): a whole leg is given no choice.</param>
/// <param name="Programs">The programs the changes reach, by the graph's id.</param>
public sealed record AffectedLeg(
    string Leg,
    int Listed,
    IReadOnlyList<AffectedUnit> Units,
    IReadOnlyList<AffectedDoubt> Doubts,
    bool Whole,
    IReadOnlyList<string> Programs)
{
    /// <summary>What leaves every test of it in doubt (<see cref="AffectedDoubt.Said"/>); <see langword="null"/> where it is not whole.</summary>
    public string? WholeBecause { get; init; }

    /// <summary>
    /// The tests the changes reach or a doubt adds that are of no framework the leg's runner runs, by the graph's id: tests of
    /// another leg's, which this one neither holds nor is in doubt of.
    /// </summary>
    public IReadOnlyList<string> Elsewhere { get; init; } = [];

    /// <summary>
    /// The units named for the item its runner, given them as the step's filter is given, is known to list no unit for, in
    /// the order they were named: of another leg's runner, or of no runner's. A name every leg of a run leaves here ran
    /// nowhere, which the item's record says.
    /// </summary>
    public IReadOnlyList<string> Unlisted { get; init; } = [];

    /// <summary>
    /// The units named for the item of which it is not known whether its runner lists a unit, in the order they were named,
    /// each with why: given to it together, in the one listing of them a leg makes, it listed some unit for them, and its
    /// strategy does not read its runner's filter to say which name chose which (<see cref="Shards.ITestShardStrategy.Named"/>);
    /// or it was never given them - no one strategy serves its runner, or the runner could not list.
    /// </summary>
    public IReadOnlyList<AffectedUntold> Untold { get; init; } = [];

    /// <summary>
    /// Whether it is the choice of a run again of the leg's red tests (<see cref="AgainAsk"/>), not of a work item's changes:
    /// its units each hold red tests it runs again (<see cref="AffectedSources.Again"/>), by their names.
    /// </summary>
    public bool Again { get; init; }

    /// <summary>
    /// Of a run again, the red tests no unit of its listing holds, in the order they were asked: none ran, and none is ever
    /// given to its runner as a filter - an item may have added it, or the tree it runs in may have changed.
    /// </summary>
    public IReadOnlyList<string> Absent { get; init; } = [];

    /// <summary>The units the leg is given, each once: none where it runs whole, which is given no choice.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Names => Whole ? [] : [.. Units.Select(unit => unit.Name)];

    /// <summary>
    /// The choice as the leg's line says it: that it ran whole, and why; or how many of its listed units were chosen - those
    /// named for the item among them, and those that hold no test the codebase graph knows (<see cref="AffectedDoubt.Units"/>);
    /// and each name its runner lists nothing for, and those of which that is not known.
    /// </summary>
    public string Describe()
    {
        if (Again)
        {
            return (Whole
                    ? $"ran whole to run its red tests again: {WholeBecause}"
                    : $"ran its red tests again in {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")}")
                + (Absent.Count == 0 ? string.Empty : $"; no unit it lists holds {Quoted(Absent)}, so it did not run");
        }

        var said = Whole
            ? $"ran whole for its changes: {WholeBecause}"
            : $"its changes chose {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")}";

        if (!Whole && Units.Count(unit => unit.Source == AffectedSources.Named) is > 0 and var named)
        {
            said += $", {Number(named)} of them named for it";
        }

        if (!Whole && Doubts.SelectMany(doubt => doubt.Units).Distinct(StringComparer.Ordinal).Count() is > 0 and var unknown)
        {
            said += $", {Number(unknown)} of them holding no test the codebase graph knows";
        }

        if (Unlisted.Count > 0)
        {
            said += $"; its runner lists nothing for {Quoted(Unlisted)}, named for it";
        }

        // Each reason once, with every name it is said of.
        return said + string.Concat(Untold
            .GroupBy(untold => untold.Why, StringComparer.Ordinal)
            .Select(why => $"; whether its runner lists anything for {Quoted(why.Select(untold => untold.Unit))}, named for it, is not known: {why.Key}"));
    }

    /// <summary>
    /// It with each text a runner or a harness wrote of it read through <paramref name="said"/> - why it ran whole, why each
    /// doubt is one, why a name is not known - as every other text of a leg's line is where the line is shown or read back.
    /// </summary>
    /// <param name="said">What each such text becomes.</param>
    public AffectedLeg Through(Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return this with
        {
            WholeBecause = WholeBecause is { } why ? said(why) : null,
            Doubts = [.. Doubts.Select(doubt => doubt with { Why = said(doubt.Why) })],
            Untold = [.. Untold.Select(untold => untold with { Why = said(untold.Why) })],
        };
    }

    /// <summary>
    /// What is wrong with it, read as it may be from another machine's ledger, where a list it is made of may be missing;
    /// <see langword="null"/> where nothing is.
    /// </summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a leg's selection names no leg"
            : Units is null || Doubts is null || Programs is null || Elsewhere is null || Unlisted is null || Untold is null || Absent is null
                ? $"leg '{Leg}' says its selection and not every list it is made of"
            : Listed < 0 ? $"leg '{Leg}' says it listed {Number(Listed)} units"
            : Whole != (WholeBecause is not null) ? $"leg '{Leg}' says it runs whole and not why, or why and not that it does"
            : Units.Select(one => one is null ? $"leg '{Leg}' chooses a unit it says nothing of" : one.Problem()).FirstOrDefault(problem => problem is not null) is { } unit ? unit
            : Units.GroupBy(one => one.Name, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"leg '{Leg}' chooses the unit '{same.Key}' twice"
            : Doubts.Select(one => one is null ? $"leg '{Leg}' holds a doubt it says nothing of" : one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Untold.Any(untold => untold is null || string.IsNullOrWhiteSpace(untold.Why)) ? $"leg '{Leg}' says of a name named for its item that it is not known whether its runner lists it, and not why"
            : Unlisted.Concat(Untold.Select(untold => untold.Unit)).Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says of a name named for its item that is empty"
            : Unlisted.Intersect(Untold.Select(untold => untold.Unit), StringComparer.Ordinal).FirstOrDefault() is { } both ? $"leg '{Leg}' says both that its runner lists nothing for '{both}' and that it is not known"
            : Absent.Count > 0 && !Again ? $"leg '{Leg}' says red tests absent from its listing, and is no run of them again"
            : Units.Any(unit => unit.Source == AffectedSources.Again) != (Again && Units.Count > 0) ? $"leg '{Leg}' says a unit holds red tests it runs again, and is no run of them again, or the reverse"
            : null;

    private static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(name => $"'{name}'"));

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One unit a leg runs for a work item's changes, with what selected it.</summary>
/// <param name="Name">The unit, as its runner's listing names it.</param>
/// <param name="Source">Why it runs (<see cref="AffectedSources"/>): a test the changes reach, one a doubt adds, or a name given for the item.</param>
/// <param name="Tests">
/// The tests the graph reached that it holds, by the graph's id; none for a unit named, or one chosen only as it runs in one
/// process with a unit that holds a test (<see cref="Shards.TestUnit.Together"/>).
/// </param>
/// <param name="Changes">
/// The changes that reach the tests it holds, each once, in the order they were asked of; none where it holds none - a unit
/// named, or one chosen with another.
/// </param>
/// <param name="Path">One path that selected it: the best to the first test that chose it, or one it runs with; none for a unit named.</param>
public sealed record AffectedUnit(string Name, string Source, IReadOnlyList<string> Tests, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path)
{
    /// <summary>What is wrong with it, read as it may be from another machine's ledger; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Name) ? "a chosen unit names nothing"
            : !AffectedSources.All.Contains(Source, StringComparer.Ordinal) ? $"the unit '{Name}' comes from '{Source}', which is none of {string.Join(", ", AffectedSources.All)}"
            : Tests is null || Changes is null || Path is null ? $"the unit '{Name}' says it was chosen and not every list of what chose it"
            : null;
}

/// <summary>
/// What one leg of a step that runs a run's work items together runs (a <c>test</c> step's <c>filterFrom: items</c>): the
/// units the items kept on it, given as its filter as written units are; or every test of it, where an item ran it whole
/// or an item that chose leg by leg chose nothing on it, saying which items and why. Made by the one owner of the run's
/// record of affected tests read together.
/// </summary>
/// <param name="Units">The units it is given, each once; none where it runs whole, and none where nothing was kept for it.</param>
/// <param name="WholeBecause">Why every test of it runs, naming each item that leaves it whole; <see langword="null"/> where it is given its units.</param>
public sealed record AffectedTogether(IReadOnlyList<string> Units, string? WholeBecause)
{
    /// <summary>Why a leg the run's work items kept no unit on, and none left whole, runs no test: its line's detail.</summary>
    public const string Nothing = "the run's work items kept no unit on it, and none ran it whole";

    /// <summary>Whether every test of it runs: given no filter, its line saying why (<see cref="Line"/>).</summary>
    [JsonIgnore]
    public bool Whole => WholeBecause is not null;

    /// <summary>Whether it runs no test: nothing was kept for it and nothing leaves it whole, so it ends not selected, nothing of it started.</summary>
    [JsonIgnore]
    public bool RunsNothing => !Whole && Units.Count == 0;

    /// <summary>
    /// What its line says of it where it runs whole: that it ran whole, and why - as a leg a work item's changes leave whole
    /// says it - kept on its line however its work then ends; <see langword="null"/> where it is given its units.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public AffectedLeg? Line(string leg) => Whole ? new AffectedLeg(leg, 0, [], [], Whole: true, []) { WholeBecause = WholeBecause } : null;
}

/// <summary>A unit named for a work item of which it is not known whether a leg's runner lists anything, and why.</summary>
/// <param name="Unit">The unit, as it was named.</param>
/// <param name="Why">Why it is not known, as a clause.</param>
public sealed record AffectedUntold(string Unit, string Why);
