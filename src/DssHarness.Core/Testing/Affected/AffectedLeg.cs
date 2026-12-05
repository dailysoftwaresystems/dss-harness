using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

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
    /// its units each hold red tests it runs again (<see cref="AffectedSources.Again"/>), by their names - or, where the leg
    /// itself is its one red test, are those the run that found it red chose (<see cref="AsRan"/>).
    /// </summary>
    public bool Again { get; init; }

    /// <summary>
    /// Whether it is the choice of a run again of a leg whose one red test is the leg itself, as the run that found it red
    /// chose its units (<see cref="AgainAsk.Ran"/>): each found again by its name, and those named for its work item listed
    /// again as they were named - a unit of them its runner lists no more ran nowhere (<see cref="Gone"/>). It never runs
    /// whole: where the units cannot be chosen so, none of its tests runs.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AsRan { get; init; }

    /// <summary>
    /// Of a run again, the red tests no unit of its listing holds, in the order they were asked: none ran, and none is ever
    /// given to its runner as a filter - an item may have added it, or the tree it runs in may have changed.
    /// </summary>
    public IReadOnlyList<string> Absent { get; init; } = [];

    /// <summary>
    /// The units the run's work items kept on it that its runner lists no more, in the order they were kept: each ran nowhere
    /// here, which its line says. None where it chose for a work item's changes.
    /// </summary>
    public IReadOnlyList<string> Gone { get; init; } = [];

    /// <summary>
    /// What each unit named for the item chose of its listing, where its runner says it (<see cref="AffectedNamedUnits"/>),
    /// in the order named: none for a name it lists nothing for, nor for one of which that is not known.
    /// </summary>
    public IReadOnlyList<AffectedNamedUnits> NamedUnits { get; init; } = [];

    /// <summary>
    /// The strategy that chose its units, by the name of the runner it serves (<see cref="Shards.ITestShardStrategy.Runner"/>):
    /// what holds a test its runner reports to the unit it is listed by (<see cref="Shards.ITestShardStrategy.ListedAs"/>).
    /// <see langword="null"/> where no one strategy served it, and where it was not listed.
    /// </summary>
    public string? Runner { get; init; }

    /// <summary>
    /// Whether it was given what the run's work items kept on it (<see cref="AffectedTests.Kept"/>) rather than chosen for one
    /// item's changes: its line says which.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByItems { get; init; }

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

    /// <summary>The units the leg is given, each once: none where it runs whole, which is given no choice.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Names => Whole ? [] : [.. Units.Select(unit => unit.Name)];

    /// <summary>
    /// Of a choice that is not whole, the units named for its work item - or given every leg - as its runner takes them after
    /// its filter option, each once: every name it was given, whatever it listed for each - something
    /// (<see cref="NamedUnits"/>), not known (<see cref="Untold"/>) or nothing (<see cref="Unlisted"/>).
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> NamedFor => [.. NamedUnits.Select(named => named.Unit).Concat(Untold.Select(untold => untold.Unit)).Concat(Unlisted).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The choice as the leg's line says it: that its item's changes select nothing, so nothing of it was listed; that it ran
    /// whole, and why; or how many of its listed units were chosen - for the item's changes, or kept by the run's work items
    /// - those named for the item among them, and those that hold no test the codebase graph knows
    /// (<see cref="AffectedDoubt.Units"/>); each name its runner lists nothing for, and those of which that is not known; and
    /// each unit kept that its runner lists no more.
    /// </summary>
    public string Describe()
    {
        if (ReachedNothing)
        {
            return $"{AffectedAsk.SelectsNone}: nothing of it was listed, and none of its tests runs";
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
            ? $"ran whole for {(ByItems ? "the run's work items" : "its changes")}: {WholeBecause}"
            : $"{(ByItems ? "the run's work items kept" : "its changes chose")} {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")}";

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

        if (Gone.Count > 0)
        {
            said += $"; the run's work items kept {Quoted(Gone)}, which its runner lists no more: {(Gone.Count == 1 ? "it" : "each")} ran nowhere here";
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
    /// What is wrong with it, read as it may be from another machine's ledger, where a list it is made of may be missing, or
    /// where what it says cannot hold together - a run again as the red run ran it that is no run again, or that was given
    /// what the run's work items kept, units kept on it listed no more where it was given none kept - so a record read back
    /// never says a run that never was; <see langword="null"/> where nothing is.
    /// </summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a leg's selection names no leg"
            : Units is null || Doubts is null || Programs is null || Elsewhere is null || Unlisted is null || Untold is null || Absent is null || Gone is null || NamedUnits is null
                ? $"leg '{Leg}' says its selection and not every list it is made of"
            : NamedUnits.Any(named => named is null || string.IsNullOrWhiteSpace(named.Unit) || named.Chose is null || named.Chose.Any(string.IsNullOrWhiteSpace))
                ? $"leg '{Leg}' says what a name named for its item chose, and not which name, or a unit it chose that is empty"
            : Gone.Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says a unit kept on it that is empty is listed no more"
            : Listed < 0 ? $"leg '{Leg}' says it listed {Number(Listed)} units"
            : Whole != (WholeBecause is not null) ? $"leg '{Leg}' says it runs whole and not why, or why and not that it does"
            : Units.Select(one => one is null ? $"leg '{Leg}' chooses a unit it says nothing of" : one.Problem()).FirstOrDefault(problem => problem is not null) is { } unit ? unit
            : Units.GroupBy(one => one.Name, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"leg '{Leg}' chooses the unit '{same.Key}' twice"
            : Doubts.Select(one => one is null ? $"leg '{Leg}' holds a doubt it says nothing of" : one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Untold.Any(untold => untold is null || string.IsNullOrWhiteSpace(untold.Why)) ? $"leg '{Leg}' says of a name named for its item that it is not known whether its runner lists it, and not why"
            : Unlisted.Concat(Untold.Select(untold => untold.Unit)).Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says of a name named for its item that is empty"
            : Unlisted.Intersect(Untold.Select(untold => untold.Unit), StringComparer.Ordinal).FirstOrDefault() is { } both ? $"leg '{Leg}' says both that its runner lists nothing for '{both}' and that it is not known"
            : Absent.Count > 0 && !Again ? $"leg '{Leg}' says red tests absent from its listing, and is no run of them again"
            : AsRan && !Again ? $"leg '{Leg}' says it ran again as the run that found it red ran it, and is no run again"
            : AsRan && ByItems ? $"leg '{Leg}' says it ran again as the run that found it red ran it, and that it was given what the run's work items kept"
            : Gone.Count > 0 && !AsRan && !ByItems ? $"leg '{Leg}' says units kept on it are listed no more, and was given none kept: it chose for its work item's changes"
            : Units.Any(unit => unit.Source == AffectedSources.Again) != (Again && !AsRan && Units.Count > 0) ? $"leg '{Leg}' says a unit holds red tests it runs again, and is no run of them again, or the reverse"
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
/// units of its own listing the items kept on it, and the units every leg is given - a step's filter's units, those named
/// for an item - as the test service runs them (<see cref="AffectedTests.Kept"/>): the units kept found by their names in
/// what its runner lists after its build, those given every leg listed by its runner as an item's step lists the units
/// named for it, and all of them given as a shard of them is (<see cref="Shards.ITestShardStrategy.Give"/>), never as the
/// runner's filter. Or every test of it, where an item ran it whole, or an item that chose leg by leg holds no choice for
/// it now, saying which items and why. Made by the one owner of the run's record of affected tests read together.
/// </summary>
/// <param name="Units">The units of its listing the items kept on it, by their names, each once; none where it runs whole.</param>
/// <param name="Named">The units every leg is given, as its runner takes them after its filter option, each once; none where it runs whole.</param>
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

    /// <summary>Whether it runs no test: nothing was kept for it, nothing is given every leg and nothing leaves it whole, so it ends not selected, nothing of it started.</summary>
    [JsonIgnore]
    public bool RunsNothing => !Whole && Units.Count == 0 && Named.Count == 0;

    /// <summary>
    /// What its line says of it where it runs whole: that it ran whole for the run's work items, and why, kept on its line
    /// however its work then ends; <see langword="null"/> where it is given its units, which the test service says as it
    /// finds them.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public AffectedLeg? Line(string leg) => Whole ? new AffectedLeg(leg, 0, [], [], Whole: true, []) { WholeBecause = WholeBecause, ByItems = true } : null;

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
        => Units is null || Named is null ? "it says what a leg runs and not every list it is made of"
            : Units.Concat(Named).Any(string.IsNullOrWhiteSpace) ? "it gives a unit that is empty, or spaces alone"
            : WholeBecause is { } why && (string.IsNullOrWhiteSpace(why) || Units.Count + Named.Count > 0) ? "it runs the leg whole and says not why, or gives it units beside"
            : null;
}

/// <summary>A unit named for a work item of which it is not known whether a leg's runner lists anything, and why.</summary>
/// <param name="Unit">The unit, as it was named.</param>
/// <param name="Why">Why it is not known, as a clause.</param>
public sealed record AffectedUntold(string Unit, string Why);
