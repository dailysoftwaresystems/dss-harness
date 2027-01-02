using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What one leg runs for a work item's changes (<see cref="AffectedTests.Units"/>): the units of its own listing - its
/// command as its tests run, with what its settings leave out - that hold a test the changes reach, or that
/// its listing holds of the names named for the item, each found as written (<see cref="AffectedTests.Units"/>), each with
/// what selected it; or the whole leg, where it is given
/// no choice, saying why. Made once the leg is built, before any of its tests runs, and kept then in the
/// leg's records and on its line, whatever ends it.
/// </summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Listed">How many units its runner listed; 0 where it was not listed.</param>
/// <param name="Units">The units chosen, each once, in the listing's order.</param>
/// <param name="Doubts">What the ask says could not be told, then what this leg's match does, each once with why.</param>
/// <param name="Whole">Whether every test of the leg runs, saying why (<see cref="WholeBecause"/>): a whole leg is given no choice.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there but <see cref="WholeBecause"/>, <see cref="Runner"/>, <see cref="ByItems"/>, <see cref="Given"/>, <see cref="ReachedNothing"/>, <see cref="Owed"/>, <see cref="Asked"/>, <see cref="AsRan"/>, <see cref="Unbuilt"/>, <see cref="Filters"/>, <see cref="Off"/>, <see cref="ListedTests"/>, <see cref="ChosenTests"/> and <see cref="Newest"/>, as every writer of one writes each of the rest; the first two and the last three are left out where they are null, the next six where they are false, and each is read so; the three between are always written, and read as none from a line that says nothing of them.</remarks>
public sealed record AffectedLeg(
    [property: JsonRequired] string Leg,
    [property: JsonRequired] int Listed,
    [property: JsonRequired] IReadOnlyList<AffectedUnit> Units,
    [property: JsonRequired] IReadOnlyList<AffectedDoubt> Doubts,
    [property: JsonRequired] bool Whole)
{
    /// <summary>Why every test of it runs (<see cref="AffectedDoubt.Said"/>); <see langword="null"/> where it is not whole.</summary>
    public string? WholeBecause { get; init; }

    /// <summary>
    /// The tests the changes reach that are of no framework the leg's runner runs, by the graph's id: tests of
    /// another leg's, which this one does not hold.
    /// </summary>
    [JsonRequired]
    public IReadOnlyList<string> Elsewhere { get; init; } = [];

    /// <summary>
    /// The tests the changes reach, by the graph's id, that only what is not seen builds - only projects kept
    /// whole hold them, what they import saying more of their code than their items do, which leave them out, or every
    /// project above them leaves them out by its own items (<see cref="AffectedTest.BuiltUntold"/>) - and that no unit of its
    /// listing holds: what was built holds none of them.
    /// </summary>
    public IReadOnlyList<string> Unbuilt { get; init; } = [];

    /// <summary>
    /// The units named for the item - or given every leg - that what its runner listed holds neither as a unit's name nor as
    /// a test's, found as they are written and never read as a pattern, in the order they were named: of another leg's
    /// runner, or of no runner's. Each ran nowhere here; a name every leg of a run leaves here ran nowhere, which the item's
    /// record says.
    /// </summary>
    [JsonRequired]
    public IReadOnlyList<string> Unlisted { get; init; } = [];

    /// <summary>
    /// The units named for the item of which it is not known whether its runner lists a unit, in the order they were named,
    /// each with why: nothing of it was listed to find them in - no one strategy serves its runner, or the runner could not
    /// list - and it ran whole.
    /// </summary>
    [JsonRequired]
    public IReadOnlyList<AffectedUntold> Untold { get; init; } = [];

    /// <summary>
    /// Whether it is the choice of a run again of the leg's red tests (<see cref="AgainAsk"/>), not of a work item's changes:
    /// its units each hold red tests it runs again (<see cref="AffectedSources.Again"/>), by their names - or, where the leg
    /// itself is its one red test, are those the run that found it red chose (<see cref="AsRan"/>).
    /// </summary>
    [JsonRequired]
    public bool Again { get; init; }

    /// <summary>
    /// Whether it is the choice of a run again of a leg whose one red test is the leg itself, as the run that found it red
    /// chose its units (<see cref="AgainAsk.Ran"/>): each found again by its name, and those named for its work item found
    /// again in its listing as they were named - a unit of them its runner lists no more ran nowhere (<see cref="Gone"/>). It never runs
    /// whole: where the units cannot be chosen so, none of its tests runs.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AsRan { get; init; }

    /// <summary>
    /// Whether it is the choice of a call that named the tests to run as the leg's own listing names them
    /// (<see cref="NamedTestsAsk"/>, <see cref="AffectedTests.Asked"/>), not of a work item's changes: its units each hold a
    /// name it was asked or are named so (<see cref="AffectedSources.Asked"/>), with those they run in one process with; a
    /// name its listing holds neither as a unit's nor as a test's is <see cref="Absent"/>, one whose tests it says its runner
    /// runs none of is <see cref="Off"/>, and none of its tests runs then.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Asked { get; init; }

    /// <summary>
    /// Of a run again, the red tests no unit of its listing holds, in the order they were asked: none ran, and none is ever
    /// given to its runner as a filter - an item may have added it, or the tree it runs in may have changed. Of tests named
    /// (<see cref="Asked"/>), the names its listing holds neither as a unit's nor as a test's, in the order asked: none of
    /// its tests ran.
    /// </summary>
    [JsonRequired]
    public IReadOnlyList<string> Absent { get; init; } = [];

    /// <summary>
    /// Of tests named (<see cref="Asked"/>), the names its listing holds whose tests it says its runner runs none of - a unit
    /// every test of which, or each test of that name, is skipped or disabled, or runs only where that is asked for
    /// (<see cref="Shards.ListedTest.Off"/>) - in the order asked: none of its tests ran, for a run of the units that hold
    /// them would run nothing they name. None of every other choice.
    /// </summary>
    public IReadOnlyList<string> Off { get; init; } = [];

    /// <summary>
    /// The units the run's work items kept on it that its runner lists no more, in the order they were kept: each ran nowhere
    /// here, which its line says. None where it chose for a work item's changes.
    /// </summary>
    [JsonRequired]
    public IReadOnlyList<string> Gone { get; init; } = [];

    /// <summary>
    /// What each name named for the item chose of the leg's one listing, each found in it as written
    /// (<see cref="AffectedNamedUnits"/>), in the order named: none for a name the listing holds nothing of, nor for one of
    /// which that is not known.
    /// </summary>
    [JsonRequired]
    public IReadOnlyList<AffectedNamedUnits> NamedUnits { get; init; } = [];

    /// <summary>
    /// The filters as a person wrote them in the flow configuration its runner listed its tests under, as written, each once,
    /// where it chose: every unit listed so chosen (<see cref="AffectedSources.Filter"/>), and a run again of it as the run
    /// that found it red ran it lists under them again (<see cref="AgainAsk.AsRan"/>), so a unit listed only so is found
    /// again. None where it was given none, and where it runs whole.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// The strategy that chose its units, by the name of the runner it serves (<see cref="Shards.ITestShardStrategy.Runner"/>):
    /// what holds a test its runner reports to the unit it is listed by (<see cref="Shards.ITestShardStrategy.ListedAs"/>).
    /// <see langword="null"/> where no one strategy served it, and where it was not listed.
    /// </summary>
    public string? Runner { get; init; }

    /// <summary>
    /// How a test a report names is found in the listing it was chosen of (<see cref="Shards.ShardedTests.FoundIn"/>), for who
    /// holds a run's reports to what was chosen (<c>AffectedProof</c>): of the process that listed it, and no record's.
    /// <see langword="null"/> where it was not listed, where the run was not asked for it (<see cref="TestRequest.Finds"/>), and
    /// of one read back.
    /// </summary>
    [JsonIgnore]
    internal Func<Results.ReportedTest, string?>? Found { get; init; }

    /// <summary>
    /// Whether it was given what the run's work items kept on it (<see cref="AffectedTests.Kept"/>) rather than chosen for one
    /// item's changes: its line says which.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByItems { get; init; }

    /// <summary>
    /// Whether it was given the names its test step's filter read - an expression's, an agent's, under <c>filterFrom: named</c>
    /// (<see cref="AffectedTogether.Given"/>) - each found in its listing, rather than chosen for a work item's changes or
    /// kept by the run's work items: its line says which.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Given { get; init; }

    /// <summary>
    /// Whether its work item's changes select nothing at all (<see cref="AffectedAsk.SelectsNothing"/>): nothing of it was
    /// listed, and none of its tests runs - the one owner of that, which a flow's step and the proof of affected tests both
    /// reach through the test service.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReachedNothing { get; init; }

    /// <summary>
    /// Whether the newest visit of its work item's test steps owes it a choice - it started, and it ended before it chose
    /// here, or ran every test as its <c>filterWhen</c> said - so what the item's changes need on it now is not known, and the
    /// run's gate runs it whole; its units are what earlier visits chose, kept for the record. Said only in a run's record
    /// of affected tests (<c>FlowAffectedTests.With</c>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Owed { get; init; }

    /// <summary>
    /// How many tests its runner listed, each as often as it did; <see langword="null"/> where it was not listed, where its
    /// listing names no test of some unit, and of a choice that says none: a run again, tests named, an earlier release's.
    /// </summary>
    public long? ListedTests { get; init; }

    /// <summary>
    /// How many of <see cref="ListedTests"/> run: all a unit chosen holds, or those of one run in part
    /// (<see cref="AffectedUnit.Runs"/>); <see langword="null"/> where that is not told of each of them, and where the leg runs whole.
    /// </summary>
    public long? ChosenTests => Whole || ListedTests is null || Units is null || Units.Any(unit => unit?.Holds is null) ? null : Units.Sum(unit => (long)(unit.Runs ?? unit.Holds!.Value));

    /// <summary>
    /// How many of <see cref="Listed"/> the newest of the visits joined in it was given, where that is not what the joined choice itself says: it holds what earlier visits chose too, which the newest did not run.
    /// Said only in a run's record of affected tests (<c>FlowAffectedTests.Joined</c>), and read through <see cref="Run"/>.
    /// </summary>
    public int? Newest { get; init; }

    /// <summary>How many of the units it listed its newest visit was given: every one where it ran whole, and each a name of several units stands for.</summary>
    [JsonIgnore]
    public int Run => Newest ?? (Whole ? Listed : Units.Sum(unit => unit.Alike ?? 1));

    /// <summary>The units the leg is given, each once: none where it runs whole, which is given no choice.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Names => Whole ? [] : [.. Units.Select(unit => unit.Name)];

    /// <summary>
    /// Whether the tests a call named ran none, for it named any its listing holds neither as a unit's nor as a test's
    /// (<see cref="Absent"/>) or any whose tests its runner runs none of (<see cref="Off"/>) - which leaves every test of the
    /// leg unrun. Why is said in the one wording of it, <see cref="Describe"/>'s, which a measure call answers as the leg's
    /// detail.
    /// </summary>
    [JsonIgnore]
    public bool NamedRanNone => Asked && (Absent.Count > 0 || Off.Count > 0);

    /// <summary>
    /// Of a choice that is not whole, the units named for its work item - or given every leg - as they were named, each once:
    /// every name it was given, whatever its listing held of each - the unit found (<see cref="NamedUnits"/>), not known
    /// (<see cref="Untold"/>) or none (<see cref="Unlisted"/>).
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> NamedFor => [.. NamedUnits.Select(named => named.Unit).Concat(Untold.Select(untold => untold.Unit)).Concat(Unlisted).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The choice as the leg's line says it: that its item's changes select nothing, so nothing of it was listed; that it ran
    /// whole, and why; or how many of its listed units were chosen - for the item's changes, or kept by the run's work items
    /// - those named for the item among them, and how many of its listed tests they hold; the tests only what is not seen builds that no unit it lists holds
    /// (<see cref="Unbuilt"/>); each name its runner lists nothing for, and those of which that is not known; and each unit
    /// kept that its runner lists no more.
    /// </summary>
    public string Describe()
    {
        if (ReachedNothing)
        {
            return $"{AffectedAsk.SelectsNone}: nothing of it was listed, and none of its tests runs";
        }

        if (Asked)
        {
            return NamedRanNone
                ? "ran none of its tests: " + ReportText.Apart((IEnumerable<string>)[
                    .. Absent.Count == 0 ? [] : (IEnumerable<string>)[$"its {ReportText.Counted(Listed, "unit")} hold no unit and no test named {Quoted(Absent)}, and a name is taken only as its listing names it"],
                    .. Off.Count == 0 ? [] : (IEnumerable<string>)[$"its listing says its runner runs none of the tests of {Quoted(Off)}: each is skipped or disabled, or runs only where that is asked for"]])
                : Names.Count == 0
                    ? "ran none of its tests: nothing found which of its units hold those it was asked to run"
                    : $"ran the {Number(Names.Count)} of its {ReportText.Counted(Listed, "unit")} that hold the tests it was asked to run{Parts()}";
        }

        if (AsRan)
        {
            return (Whole
                    ? $"ran none of its tests again: the run that found it red chose units of it, which cannot be chosen so now: {WholeBecause}"
                    : $"ran {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")} again, those the run that found it red chose, to run its one red test - the leg itself - as that run ran it")
                + (Gone.Count == 0 ? string.Empty : $"; that run ran {Quoted(Gone)}, which its runner lists no more: {(Gone.Count == 1 ? "it" : "each")} ran nowhere here");
        }

        if (Again)
        {
            return (Whole
                    ? $"ran whole to run its red tests again: {WholeBecause}"
                    : $"ran its red tests again in {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")}")
                + (Absent.Count == 0 ? string.Empty : $"; no unit it lists holds {Quoted(Absent)}, so it did not run");
        }

        var said = Whole
            ? $"ran whole for {(ByItems ? "the run's work items" : Given ? "its step" : "its changes")}: {WholeBecause}"
            : $"{(ByItems ? "the run's work items kept" : Given ? "the names its step gave chose" : "its changes chose")} {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")}";

        if (!Whole && !Given && Units.Count(unit => unit.Source == AffectedSources.Named) is > 0 and var named)
        {
            said += $", {Number(named)} of them named for it";
        }

        if (!Whole && Units.Count(unit => unit.Source == AffectedSources.Filter) is > 0 and var filtered)
        {
            said += $", {Number(filtered)} of them listed under a filter as a person wrote it";
        }

        said += Parts();

        if (Unbuilt.Count > 0)
        {
            said += $"; no unit it lists holds the {ReportText.Counted(Unbuilt.Count, "test")} only what is not seen builds: none is built";
        }

        if (Unlisted.Count > 0)
        {
            said += $"; it lists no unit and no test named {Quoted(Unlisted)}, named for it, and a name is taken only as its listing names it";
        }

        if (Gone.Count > 0)
        {
            said += $"; the run's work items kept {Quoted(Gone)}, which its runner lists no more: {(Gone.Count == 1 ? "it" : "each")} ran nowhere here";
        }

        // A leg its step does not name says why it ran.
        said += string.Concat(Doubts.Where(doubt => doubt is { Kind: AffectedDoubtKinds.Mended, Unbounded: false }).Select(doubt => $"; {doubt.Why}"));

        // Each reason once, with every name it is said of.
        return said + string.Concat(Untold
            .GroupBy(untold => untold.Why, StringComparer.Ordinal)
            .Select(why => $"; whether its runner lists anything for {Quoted(why.Select(untold => untold.Unit))}, named for it, is not known: {why.Key}"));

        // How many tests of all run, and each reason a unit runs whole for some of its tests once, with how many units: which they are is said where the choice is read (AffectedChoices).
        string Parts()
            => (ChosenTests is > 0 and var chosen && ListedTests is { } tests ? $", running {chosen.ToString(CultureInfo.InvariantCulture)} of its {ReportText.Counted(tests, "test")}" : string.Empty)
                + (Whole ? string.Empty : string.Concat(Units.Where(unit => unit.WholeBecause is not null)
                    .GroupBy(unit => unit.WholeBecause!, StringComparer.Ordinal)
                    .Select(why => $"; {ReportText.Counted(why.Count(), "unit")} whole, for some of the tests alone: {why.Key}")));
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
    /// What is wrong with it, read as it may be from another machine's ledger, where a list it is made of may be missing, or
    /// where what it says cannot hold together - a run again as the red run ran it that is no run again, or that was given
    /// what the run's work items kept, units kept on it listed no more where it was given none kept - so a record read back
    /// never says a run that never was; <see langword="null"/> where nothing is.
    /// </summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a leg's selection names no leg"
            : Units is null || Doubts is null || Elsewhere is null || Unbuilt is null || Unlisted is null || Untold is null || Absent is null || Gone is null || NamedUnits is null || Filters is null || Off is null
                ? $"leg '{Leg}' says its selection and not every list it is made of"
            : NamedUnits.Any(named => named is null || string.IsNullOrWhiteSpace(named.Unit) || named.Chose is null || named.Chose.Any(string.IsNullOrWhiteSpace))
                ? $"leg '{Leg}' says what a name named for its item chose, and not which name, or a unit it chose that is empty"
            : Gone.Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says a unit kept on it that is empty is listed no more"
            : Filters.Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says it listed under a filter as a person wrote it that is empty"
            : Units.Any(unit => unit?.Source == AffectedSources.Filter) && Filters.Count == 0 ? $"leg '{Leg}' chose units its runner listed under a filter as a person wrote it, and says no such filter"
            : Listed < 0 ? $"leg '{Leg}' says it listed {Number(Listed)} units"
            : Newest is < 0 ? $"leg '{Leg}' says its newest visit was given {Number(Newest.Value)} units"
            : Whole != (WholeBecause is not null) ? $"leg '{Leg}' says it runs whole and not why, or why and not that it does"
            : Units.Select(one => one is null ? $"leg '{Leg}' chooses a unit it says nothing of" : one.Problem()).FirstOrDefault(problem => problem is not null) is { } unit ? unit
            : Units.GroupBy(one => one.Name, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"leg '{Leg}' chooses the unit '{same.Key}' twice"
            : Doubts.Select(one => one is null ? $"leg '{Leg}' holds a doubt it says nothing of" : one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Untold.Any(untold => untold is null || string.IsNullOrWhiteSpace(untold.Why)) ? $"leg '{Leg}' says of a name named for its item that it is not known whether its runner lists it, and not why"
            : Unlisted.Concat(Untold.Select(untold => untold.Unit)).Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says of a name named for its item that is empty"
            : Unlisted.Intersect(Untold.Select(untold => untold.Unit), StringComparer.Ordinal).FirstOrDefault() is { } both ? $"leg '{Leg}' says both that its runner lists nothing for '{both}' and that it is not known"
            : Absent.Count > 0 && !Again && !Asked ? $"leg '{Leg}' says red tests absent from its listing, and is no run of them again"
            : Given && (Again || ByItems || Asked) ? $"leg '{Leg}' says it ran the names its step gave, and that it ran again, ran what the run's work items kept, or ran the tests a call named"
            : Asked && (Again || ByItems || Whole) ? $"leg '{Leg}' says it ran the tests a call named, and that it ran again, ran what the run's work items kept, or ran whole"
            : Off.Count > 0 && !Asked ? $"leg '{Leg}' says names whose tests its runner runs none of, and is no run of tests named"
            : Off.Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says a name whose tests its runner runs none of that is empty"
            : NamedRanNone && Units.Count > 0 ? $"leg '{Leg}' says names its listing does not hold, or whose tests its runner runs none of, and units it chose for the rest"
            : Units.Any(unit => unit.Source == AffectedSources.Asked) != (Asked && Units.Count > 0) ? $"leg '{Leg}' says a unit holds a test a call named, and is no run of tests named, or the reverse"
            : AsRan && !Again ? $"leg '{Leg}' says it ran again as the run that found it red ran it, and is no run again"
            : AsRan && ByItems ? $"leg '{Leg}' says it ran again as the run that found it red ran it, and that it was given what the run's work items kept"
            : Gone.Count > 0 && !AsRan && !ByItems ? $"leg '{Leg}' says units kept on it are listed no more, and was given none kept: it chose for its work item's changes"
            : Units.Any(unit => unit.Source == AffectedSources.Again) != (Again && !AsRan && Units.Count > 0) ? $"leg '{Leg}' says a unit holds red tests it runs again, and is no run of them again, or the reverse"
            : null;

    /// <summary>Names as a line of a leg says them: each in single quotes, joined by commas, in the order given.</summary>
    /// <param name="names">The names, as they were asked or reported.</param>
    internal static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(name => $"'{name}'"));

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One unit a leg runs for a work item's changes, with what selected it.</summary>
/// <param name="Name">The unit, as its runner's listing names it.</param>
/// <param name="Source">Why it runs (<see cref="AffectedSources"/>): a test the changes reach, or a name given for the item.</param>
/// <param name="Tests">
/// The tests the graph reached that it holds, by the graph's id; none for a unit named, or one chosen only as it runs in one
/// process with a unit that holds a test (<see cref="Shards.TestUnit.Together"/>).
/// </param>
/// <param name="Changes">
/// The changes that reach the tests it holds, or a program it runs that is no test the graph knows, each once, in the order
/// they were asked of; none where neither is so - a unit named, or one chosen with another.
/// </param>
/// <param name="Path">One path that selected it: the best to the first test that chose it, or to the program it runs, or one it runs with; none for a unit named.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there but <see cref="Holds"/> and <see cref="Alike"/>, as every writer of one writes each of the rest: it is left out where it is null, and read so.</remarks>
public sealed record AffectedUnit([property: JsonRequired] string Name, [property: JsonRequired] string Source, [property: JsonRequired] IReadOnlyList<string> Tests, [property: JsonRequired] IReadOnlyList<AffectedChange> Changes, [property: JsonRequired] IReadOnlyList<AffectedStep> Path)
{
    /// <summary>How many tests its runner listed in it, each of which runs with it but where it is run in part (<see cref="Only"/>); <see langword="null"/> where it lists none by name, and where that is not told.</summary>
    public int? Holds { get; init; }

    /// <summary>How many units of its listing are of its name, each of which runs with it, where more than one is; <see langword="null"/> where it is the one.</summary>
    public int? Alike { get; init; }

    /// <summary>
    /// The tests of it that run, each once by the name its runner lists it by, in the listing's order: those the changes
    /// reach and those named for the item; <see langword="null"/> where it runs whole.
    /// </summary>
    public IReadOnlyList<string>? Only { get; init; }

    /// <summary>How many of <see cref="Holds"/> run where it is run in part, a theory's rows each one; <see langword="null"/> where it runs whole.</summary>
    public int? Runs { get; init; }

    /// <summary>Why it runs whole though what chose it names some of its tests, as a clause; <see langword="null"/> where it is run in part, and where it was chosen whole.</summary>
    public string? WholeBecause { get; init; }

    /// <summary>The names that choose it again as it was chosen: its own, or those of the tests of it that run - a name given for a leg is found in its listing as either.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Naming => Only ?? [Name];

    /// <summary>
    /// Whether it runs the test a report names <paramref name="reported"/>: any, where it runs whole; else one of
    /// <see cref="Only"/>, alone or with a case's values after it. One a report names by no name of the unit's own - a title
    /// - may be any, so it is never said not to run.
    /// </summary>
    /// <param name="reported">The test, as a report of the leg names it.</param>
    public bool RunsTest(string reported)
    {
        ArgumentNullException.ThrowIfNull(reported);

        return Only is not { } only || !reported.StartsWith($"{Name}.", StringComparison.Ordinal)
            || only.Contains(reported.Split('(')[0], StringComparer.Ordinal) || only.Contains(reported, StringComparer.Ordinal);
    }

    /// <summary>
    /// It with what <paramref name="earlier"/>, the same unit as another visit chose it, runs besides, never smaller: whole
    /// where either is; else each test either runs, once. How many that is, no listing of both says, so it is not told but
    /// where one runs all the other does.
    /// </summary>
    /// <param name="earlier">The unit as the other visit chose it.</param>
    public AffectedUnit With(AffectedUnit earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);

        if (Only is not { } only)
        {
            return this;
        }

        if (earlier.Only is not { } others)
        {
            return this with { Only = null, Runs = null, WholeBecause = earlier.WholeBecause };
        }

        IReadOnlyList<string> both = [.. only.Concat(others).Distinct(StringComparer.Ordinal)];

        return both.Count == only.Count ? this : this with { Only = both, Runs = both.Count == others.Count ? earlier.Runs : null };
    }

    /// <summary>What is wrong with it, read as it may be from another machine's ledger; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Name) ? "a chosen unit names nothing"
            : Only is { } only && (only.Count == 0 || only.Any(string.IsNullOrWhiteSpace)) ? $"the unit '{Name}' is run in part, and names no test of it, or one that is empty"
            : Only is null ? Runs is not null ? $"the unit '{Name}' says how many of its tests run and not which" : Rest()
            : WholeBecause is not null ? $"the unit '{Name}' says why it runs whole, and is run in part"
            : Rest();

    private string? Rest()
        => string.IsNullOrWhiteSpace(Name) ? "a chosen unit names nothing"
            : Alike is < 2 ? $"the unit '{Name}' says {Alike} units are of its name, and it says so of two or more alone"
            : !AffectedSources.All.Contains(Source, StringComparer.Ordinal) ? $"the unit '{Name}' comes from '{Source}', which is none of {string.Join(", ", AffectedSources.All)}"
            : Tests is null || Changes is null || Path is null ? $"the unit '{Name}' says it was chosen and not every list of what chose it"
            : null;
}

/// <summary>
/// What one leg of a step that runs a run's work items together runs (a <c>test</c> step's <c>filterFrom: items</c>): the
/// units of its own listing the items kept on it, the names every leg is given - an agent's, through a step's filter or
/// named for an item - and the filters every leg is given as a person wrote them in the flow configuration, as the test
/// service runs them (<see cref="AffectedTests.Kept"/>): the units kept found by their names in what its runner lists after
/// its build, the names found in it as an item's step finds the units named for it - never given to the runner as its
/// filter - and the units its runner lists under the filters as written chosen with them, and all of them given as a shard
/// of them is (<see cref="Shards.ITestShardStrategy.Give"/>). Or every test of it, where an item ran it whole, or an item
/// that chose leg by leg holds no choice for it now, saying which items and why. Made by the one owner of the run's record
/// of affected tests read together - or, for a step whose filter is an expression, by its names and the filters as a person
/// wrote them it read back from the run's record (<see cref="Given"/>).
/// </summary>
/// <param name="Units">The units of its listing the items kept on it, by their names, each once; none where it runs whole.</param>
/// <param name="Named">The names every leg is given, an agent's, as they were named, each once; none where it runs whole.</param>
/// <param name="WholeBecause">
/// Why every test of it runs, naming each item that leaves it whole; <see langword="null"/> where it is given its units,
/// which its carried line leaves out, as a state file leaves out every null, and reads back as null.
/// </param>
public sealed record AffectedTogether(IReadOnlyList<string> Units, IReadOnlyList<string> Named, string? WholeBecause = null)
{
    /// <summary>Why a leg the run's work items kept no unit on, and none left whole, runs no test: its line's detail.</summary>
    public const string Nothing = "the run's work items kept no unit on it, and none ran it whole";

    /// <summary>
    /// The option that carries what one leg runs to a host that runs it for the machine that asked
    /// (<see cref="Carried"/>): typed by nobody.
    /// </summary>
    public const string Option = "--together";

    /// <summary>Whether every test of it runs: given no units, its line saying why (<see cref="Line"/>).</summary>
    [JsonIgnore]
    public bool Whole => WholeBecause is not null;

    /// <summary>
    /// The filters every leg is given as a person wrote them in the flow configuration - a step's own filter, written out as
    /// a list - each once: given to the leg's runner as written, never found in its listing as a name, and every unit its
    /// runner lists under them chosen beside the rest (<see cref="AffectedSources.Filter"/>). None where it runs whole.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// Whether its names are a step's own - the names an expression of a test step's filter read under <c>filterFrom: named</c>,
    /// an agent's, found in the leg's listing as the gate finds them (<see cref="Given"/>) - and not what the run's work items
    /// kept: its line says which (<see cref="AffectedLeg.Given"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Step { get; init; }

    /// <summary>Whether it runs no test: nothing was kept for it, nothing is given every leg and nothing leaves it whole, so it ends not selected, nothing of it started.</summary>
    [JsonIgnore]
    public bool RunsNothing => !Whole && Units.Count == 0 && Named.Count == 0 && Filters.Count == 0;

    /// <summary>
    /// What a leg of a test step whose filter is an expression runs, under <c>filterFrom: named</c>: the names it read - an
    /// agent's, a plan's or a builder's - each found in the leg's listing as the gate finds a name given every leg, never
    /// handed to its runner as text; a name its listing does not hold runs nowhere, and its line says it. Beside them, the
    /// filters as a person wrote them it read back from the run's record, each listed under as written and every unit listed
    /// so chosen with them (<see cref="AffectedSources.Filter"/>).
    /// </summary>
    /// <param name="names">The names the expression read, each once.</param>
    /// <param name="filters">The filters as a person wrote them the expression read, each once.</param>
    public static AffectedTogether Given(IReadOnlyList<string> names, IReadOnlyList<string> filters)
        => new([], names ?? throw new ArgumentNullException(nameof(names))) { Step = true, Filters = filters ?? throw new ArgumentNullException(nameof(filters)) };

    /// <summary>
    /// What its line says of it where it runs whole: that it ran whole for the run's work items, or for its own step's sake, and why, kept on its line
    /// however its work then ends; <see langword="null"/> where it is given its units, which the test service says as it
    /// finds them.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public AffectedLeg? Line(string leg) => Whole ? new AffectedLeg(leg, 0, [], [], Whole: true) { WholeBecause = WholeBecause, ByItems = !Step, Given = Step } : null;

    /// <summary>
    /// It as the bytes a dispatch carries to a host that runs the leg (<see cref="Option"/>): its own shape on one line, so the
    /// host finds exactly the units kept in what its runner lists after its own build.
    /// </summary>
    public byte[] Carried() => JsonSerializer.SerializeToUtf8Bytes(this, JsonStateFile.LineOptions);

    /// <summary>What <paramref name="carried"/> holds, as a host reads what the machine that asked gave it as <see cref="Option"/>.</summary>
    /// <param name="carried">The base64 text of the bytes <see cref="Carried"/> made.</param>
    /// <exception cref="HarnessException">It is nothing this build reads, saying why: nothing was run.</exception>
    public static AffectedTogether OfCarried(string carried)
    {
        ArgumentNullException.ThrowIfNull(carried);

        AffectedTogether? together;

        try
        {
            together = JsonSerializer.Deserialize<AffectedTogether>(Convert.FromBase64String(carried), JsonStateFile.Options);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw Refused(ex.Message, ex);
        }

        return together is null ? throw Refused("it holds nothing", null)
            : together.Problem() is { } problem ? throw Refused(problem, null)
            : together;

        static HarnessException Refused(string why, Exception? inner)
            => new(HarnessExit.UsageError, $"{Option} carries nothing this build reads as what the run's work items kept on a leg, so no test was run: {why}.", inner);
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Units is null || Named is null || Filters is null ? "it says what a leg runs and not every list it is made of"
            : Units.Concat(Named).Any(string.IsNullOrWhiteSpace) ? "it gives a unit that is empty, or spaces alone"
            : Filters.Any(string.IsNullOrWhiteSpace) ? "it gives a filter that is empty, or spaces alone"
            : WholeBecause is { } why && (string.IsNullOrWhiteSpace(why) || Units.Count + Named.Count + Filters.Count > 0) ? "it runs the leg whole and says not why, or gives it units beside"
            : Step && Units.Count > 0 ? "it says the names a step gave, and units kept beside them"
            : null;
}

/// <summary>A unit named for a work item of which it is not known whether a leg's runner lists anything, and why.</summary>
/// <param name="Unit">The unit, as it was named.</param>
/// <param name="Why">Why it is not known, as a clause.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there, as every writer of one writes each.</remarks>
public sealed record AffectedUntold([property: JsonRequired] string Unit, [property: JsonRequired] string Why);
