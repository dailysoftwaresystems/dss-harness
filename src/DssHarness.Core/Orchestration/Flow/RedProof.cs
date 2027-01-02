using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Anchors;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a red test of a test step was proved to be (<see cref="FlowProofTest.Verdict"/>).</summary>
public static class FlowProofVerdicts
{
    /// <summary>It passed without its work item's own changes, twice: they broke it, and the item's mend repairs it.</summary>
    public const string Own = "own";

    /// <summary>
    /// It is red without its work item's own changes too, twice: something else is enough to make it red, so the item's
    /// mend is never given it.
    /// </summary>
    public const string Before = "before";

    /// <summary>
    /// Its result changed from run to run - it passed when run again in its tree, or it passed once and was red once
    /// without the item's changes: the item's mend is given it, to make stable.
    /// </summary>
    public const string Changing = "changing";

    /// <summary>
    /// It could not be told - a change that could not be taken out, a copy that did not build, a test that is not there, a
    /// run that stopped - which is said, and the item's mend is given it: never taken for not its own.
    /// </summary>
    public const string Untold = "untold";

    /// <summary>
    /// At a step of no work item - the gate - it was red again in the same tree, which holds no item's own changes to take
    /// out: who broke it is told by the work items that selected it (<see cref="FlowProofTest.Evidence"/>), each with its
    /// own result of it, each whose folded changes the tree holds tried without them.
    /// </summary>
    public const string Red = "red";

    /// <summary>Every verdict, in the order a record counts them.</summary>
    public static IReadOnlyList<string> All { get; } = [Own, Before, Changing, Load, Untold, Red];

    /// <summary>
    /// It passed its time limit beside the rest of its leg, and passed run again with the red tests alone, or with those alone
    /// that had passed theirs: what its machine carried then, and no finding of the code.
    /// </summary>
    public const string Load = "load";
}

/// <summary>
/// How a red test came out in one run of its proof (<see cref="FlowProofRuns"/>): the words a run again says of a test
/// (<see cref="AgainOutcomes"/>), and those of the proof's own for a run that told nothing of it.
/// </summary>
public static class FlowProofOutcomes
{
    /// <summary>Its leg's build failed there, so none of its tests ran.</summary>
    public const string Unbuilt = "unbuilt";

    /// <summary>Its leg's run ended otherwise than by its tests: stopped, refused, or with a verdict that proves nothing of them.</summary>
    public const string Stopped = "stopped";

    /// <summary>A leg red at its build is not built again in the tree it failed in: a build reads the same inputs there.</summary>
    public const string NotRun = "notRun";

    /// <summary>
    /// A leg whose one red test is the leg itself - its step's run's red not named - failed there by the tests its run
    /// named, its reports read whole (<see cref="LegRed.Named"/>), whether or not it may have failed beyond them: another
    /// failure than the step's run's, so it tells neither that the leg was red there as it was, nor that it passed.
    /// </summary>
    public const string NamedOnly = "namedOnly";

    /// <summary>
    /// A test of a unit, or of a leg run whole, that came out passed in a work item's own run - or red there, its run naming
    /// others red and not it - where what that run's reports said of each test does not say the test ran - its run kept none,
    /// or none named it - so how the test itself came out is not known: never passed from its unit's pass, nor red from its
    /// unit's red (<see cref="FlowAffectedResults.RanOf"/>).
    /// </summary>
    public const string Unknown = "unknown";
}

/// <summary>What another work item was proved to be to a red test it selected (<see cref="FlowProofCandidate.Verdict"/>).</summary>
public static class FlowProofCandidateVerdicts
{
    /// <summary>The test passed without that item's changes, twice: they are needed to make it red.</summary>
    public const string Needed = "needed";

    /// <summary>The test is red without that item's changes too, twice.</summary>
    public const string NotNeeded = "notNeeded";
}

/// <summary>How a red test came out in each run of its proof (<see cref="AgainOutcomes"/>, <see cref="FlowProofOutcomes"/>).</summary>
/// <param name="With">The step's own run, which named it red: always <see cref="AgainOutcomes.Red"/>.</param>
/// <param name="Again">Run again in the same tree, on the build the step's run made; null where it was not run.</param>
/// <param name="Without">Run in a copy of the tree without the work item's own changes, built there; null where it was not run.</param>
/// <param name="WithoutAgain">
/// Run there once more, on that build; null where it was not run, and <see cref="FlowProofOutcomes.NotRun"/> for a leg whose
/// one red test is its build, built there once.
/// </param>
public sealed record FlowProofRuns(
    string With,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Again,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Without,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? WithoutAgain)
{
    /// <summary>
    /// How it came out run once more in the same tree with nothing beside it but the tests that passed their time limit as it did,
    /// where it was red by its limit again among the red ones; null where that was not asked.
    /// </summary>
    public string? Quiet { get; init; }

    /// <summary>
    /// Run in the copy of the tree with every change still in it, built there, before any change is taken out of it: only a
    /// test red there as it was in the tree is told anything by the copy, which holds no file git ignores. Null where it was
    /// not run.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? InCopy { get; init; }
}

/// <summary>Another work item a red test was tried without, as a candidate for the one that broke it (<see cref="RedProof.OwnerOf"/>).</summary>
/// <param name="Item">The item, as the run's record keeps it: the instance that first carried it.</param>
/// <param name="Name">How the item is said.</param>
/// <param name="Verdict">What it was proved to be to the test (<see cref="FlowProofCandidateVerdicts"/>, or changing or untold as a test's).</param>
/// <param name="Why">Why, as a clause.</param>
/// <param name="Known">Whether all that was taken out of the tree for it is known to be its own, so it can be named.</param>
/// <param name="Without">How the test came out without its changes, built there; null where it was not run.</param>
/// <param name="WithoutAgain">How it came out there once more; null where it was not run.</param>
public sealed record FlowProofCandidate(
    string Item,
    string Name,
    string Verdict,
    string Why,
    bool Known,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Without,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? WithoutAgain);

/// <summary>
/// Whether the changes of the work items a red test was found to need - taking out each one's alone made it pass - make it
/// red alone: how it came out in the tree with every other work item's folded changes taken out, the step's own item's too
/// (<see cref="RedProof.OwnerOf"/>). Needing an item is not being red with it alone: a test that passed there needs
/// another's changes as well, and is never put on those items alone.
/// </summary>
/// <param name="Items">The items whose changes alone were kept, as the run's records keep them.</param>
/// <param name="Without">How it came out there, built there; null where it was not run.</param>
/// <param name="WithoutAgain">How it came out there once more, on that build - not run for a leg whose one red test is its build; null where it was not run.</param>
/// <param name="Untold">Why that tree could not be made, or told nothing; null where it was.</param>
public sealed record FlowProofAlone(
    IReadOnlyList<string> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Without,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? WithoutAgain,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Untold);

/// <summary>
/// A work item - another than the step's own - whose own record of affected tests selected a red test, with what
/// selected it and how the test came out in its own test steps.
/// </summary>
/// <param name="Item">The item, as the run's record keeps it.</param>
/// <param name="Name">How the item is said.</param>
/// <param name="Source">
/// What selected the test's unit for it (<see cref="AffectedSources"/>); <c>whole</c> where it ran the leg whole, and
/// <c>units</c> where it ran units of a leg whose one red test is the leg itself.
/// </param>
/// <param name="Path">The way from its changes to the unit, as its choice keeps it; none where it ran the leg whole or the leg is the red test.</param>
public sealed record FlowProofReach(string Item, string Name, string Source, IReadOnlyList<AffectedStep> Path)
{
    /// <summary>
    /// How the test came out in the newest of the item's own test steps that ran it (<see cref="FlowAffectedTests.RanOf"/>):
    /// passed, red, skipped, unknown, unbuilt, unreported or stopped; null where none of them kept how.
    /// </summary>
    public string? Came { get; init; }

    /// <summary>What that step's proof made of it, where it was red there and the proof ended; null otherwise.</summary>
    public string? Verdict { get; init; }

    /// <summary>Why how the test itself came out is not known, where it is not (<see cref="FlowProofOutcomes.Unknown"/>); null otherwise.</summary>
    public string? Why { get; init; }

    /// <summary>That step; null where none kept how it came out.</summary>
    public string? By { get; init; }

    /// <summary>The reach as a clause says it: the item, what selected the test for it, and how it came out in its own run where that is kept.</summary>
    public string Said() => $"{Name} ({Selected()}{(OwnRun() is { } own ? $"; {own}" : string.Empty)})";

    /// <summary>The reach as a clause says it without its own run: the item, and what selected the test for it.</summary>
    public string SaidAlone() => $"{Name} ({Selected()})";

    /// <summary>What selected the test for the item.</summary>
    private string Selected()
        => Source == RedProof.WholeSource ? "it ran the leg whole"
            : Source == RedProof.UnitsSource ? "it ran units of the leg"
            : Path.Count == 0 ? Source
            : $"{Source}: {string.Join(" > ", Path.Select(step => step.Name))}";

    /// <summary>How the test came out in the item's own run, as a clause; null where that is not kept.</summary>
    private string? OwnRun() => Came switch
    {
        null => null,
        AgainOutcomes.Passed => "passed in its own run",
        AgainOutcomes.Red => Verdict is { } verdict ? $"red in its own run ({verdict})" : "red in its own run",
        AgainOutcomes.Skipped => "skipped in its own run",
        FlowProofOutcomes.Unknown => $"how it came out in its own run is not known: {Why}",
        FlowProofOutcomes.Unbuilt => "its leg did not build in its own run",
        AgainOutcomes.Unreported => "its own run was red and named no test of it",
        _ => "its own run of it stopped",
    };
}

/// <summary>One red test of a red leg, and what its proof made of it.</summary>
/// <param name="Test">The test, as the run that named it red named it; the leg's name where the leg itself is the one red test.</param>
/// <param name="Unit">The unit of the leg's listing that holds it, where the run named one.</param>
/// <param name="Verdict">What it was proved to be (<see cref="FlowProofVerdicts"/>).</param>
/// <param name="Owner">The work item proved to have broken it; null where none is proved.</param>
/// <param name="Why">Why the verdict, and why the owner is not known where it is not, as clauses.</param>
/// <param name="Runs">How it came out in each run of the proof.</param>
public sealed record FlowProofTest(
    string Test,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Unit,
    string Verdict,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Owner,
    string Why,
    FlowProofRuns Runs)
{
    /// <summary>Whether it is no test but its leg's build, the leg's one red test: a build alone is not run again in the tree it failed in (<see cref="FlowProofOutcomes.NotRun"/>).</summary>
    [JsonIgnore]
    public bool OfABuild => Runs.Again == FlowProofOutcomes.NotRun;

    /// <summary>
    /// Whether the step's own names chose it - by its unit's name or its own - rather than its work item's changes alone. Of a leg
    /// that is its own one red test: whether they chose any test of it.
    /// </summary>
    public bool Named { get; init; }

    /// <summary>The first error its leg's build met in the step's own run, where it is that build; null otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public FlowProofError? Error { get; init; }

    /// <summary>
    /// The first error its leg's build met without the item's own changes, where it is that build and it met another there: what it shows
    /// now stood behind that one, or is the item's own; null otherwise.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public FlowProofError? ErrorWithout { get; init; }

    /// <summary>
    /// Whether it is an older failure that blocks the step's work item: red without the item's own changes too, and no result of
    /// the item can be had while it is - its leg does not build, or the item's own step names the test. One the item's changes
    /// alone chose blocks nothing: it is held (<see cref="FlowProof.HeldOnly"/>).
    /// </summary>
    [JsonIgnore]
    public bool Blocks => Verdict == FlowProofVerdicts.Before && (OfABuild || Named);

    /// <summary>Each other work item the test was tried without, to find which broke it.</summary>
    public IReadOnlyList<FlowProofCandidate> Candidates { get; init; } = [];

    /// <summary>
    /// The other work items whose folded changes it was proved to need to be red, as each is said: only those of which all that was
    /// taken out is known to be their own (<see cref="FlowProofCandidate.Known"/>), for a name is never given on a doubt.
    /// </summary>
    [JsonIgnore]
    public IEnumerable<string> Breakers => Candidates.Where(candidate => candidate is { Verdict: FlowProofCandidateVerdicts.Needed, Known: true }).Select(candidate => candidate.Name);

    /// <summary>
    /// Each other work item whose own record selected the test, with what selected it and how the test came out in its own
    /// run: evidence, never blame.
    /// </summary>
    public IReadOnlyList<FlowProofReach> Evidence { get; init; } = [];

    /// <summary>
    /// Whether, at a step of no work item, it is red only in the combined code: at least one work item selected it, it
    /// passed in each one's own run, and every other item's selection of it is known - or, where one is not, that item kept
    /// runs of its leg that each passed, the test itself passing in each that ran it and some run naming it - the leg itself,
    /// where it is the one red test, passing in each - which tell how it came out there if it selected it
    /// (<see cref="SelectedUnknown"/>, <see cref="FlowAffectedResults.PassedOn"/>).
    /// </summary>
    public bool CombinedOnly { get; init; }

    /// <summary>
    /// Whether which work items selected it is not known. Where none is known to have: an entry of the run's record of
    /// affected tests, as the engine hands the step its entries, may have selected it and whether it did cannot be told -
    /// an item whose entry leaves its leg whole at the gate - its step
    /// ran every test of its legs, or its choice keeps none on the leg or owes it one, said in the entry's own words
    /// (<see cref="FlowAffectedTests.WholeOnSaid"/>) - a choice of its leg's units no listing ties it to, or a filter as a person
    /// wrote it whose run's reports may not name every test it ran - its <see cref="Why"/> saying which; then it is
    /// never said selected by no work item (<see cref="Said"/>). Where some are: the same unknowns of the other items, its
    /// <see cref="Why"/> saying so last - one rule for each (<c>RedProof</c> <c>Unknown</c>); then it is held red only in
    /// the combined code only where each item whose selection is not known kept runs of its leg that each passed, the test
    /// itself passing in each that ran it and some run naming it (<see cref="CombinedOnly"/>).
    /// </summary>
    public bool SelectedUnknown { get; init; }

    /// <summary>
    /// Whether the changes of the other work items it was found to need make it red alone, where that was asked; null where
    /// none was needed, or no other item's change was there to take out.
    /// </summary>
    public FlowProofAlone? Alone { get; init; }

    /// <summary>
    /// What the run's red results say of it after its leg: its verdict and why, and the work items its record names. The one
    /// owner of these words: the step's output, <c>{run.red}</c> and the report say them as written here.
    /// </summary>
    /// <param name="item">How the work item the step is of is said; null for a step of no work item.</param>
    public string Said(string? item)
    {
        var said = Verdict switch
        {
            FlowProofVerdicts.Own => $"{item}'s own: {Why}",
            FlowProofVerdicts.Before => $"red without {item}'s own changes too: {Why}",
            FlowProofVerdicts.Changing => $"changes from run to run: {Why}",
            FlowProofVerdicts.Load => $"no finding: {Why}",
            FlowProofVerdicts.Red when CombinedOnly => $"red only in the combined code: {string.Join(", ", Evidence.Select(reach => reach.SaidAlone()))}, each green in its own run; {Why}",
            FlowProofVerdicts.Red when Evidence.Count == 0 && !SelectedUnknown => $"red, and selected by no work item: {Why}",
            FlowProofVerdicts.Red => $"red: {Why}",
            _ => $"could not be told: {Why}",
        };

        return Evidence.Count == 0 || CombinedOnly ? said : $"{said}; {(item is null ? "selected" : "also selected")} by {string.Join(", ", Evidence.Select(reach => reach.Said()))}";
    }
}

/// <summary>The first error of a build that failed, as whoever meets it says it: never by a line, which another's change moves.</summary>
/// <param name="Code">The tool's code for it; null where it gives none.</param>
/// <param name="File">The file it names, as the tree names it; null where it names none.</param>
/// <param name="Message">Its message, any path of the tree it was met in said from the tree where it has no code (<see cref="ResultDigest.WithInTree(DigestTree)"/>).</param>
public sealed record FlowProofError(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? File,
    string Message);

/// <summary>One red leg of a test step, and what the proof made of each of its red tests.</summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Tests">Each red test, in the order its run named them; the leg itself where its run named none.</param>
/// <param name="Whole">Why the leg itself is its one red test; null where its run named its red tests.</param>
public sealed record FlowProofLeg(string Leg, IReadOnlyList<FlowProofTest> Tests, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Whole)
{
    /// <summary>
    /// Why its run may have failed beyond the red tests it named, as its line says it (<see cref="LegRed.Beyond"/>):
    /// then its red is more than they stand for, and the leg fails the step whatever they were proved (<see cref="FlowProof.HeldOnly"/>).
    /// Null where its run's failure is known to be theirs alone, or the leg itself is its one red test.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Beyond { get; init; }

    /// <summary>
    /// Whether what wrote it was told whether its run failed beyond the tests it named: written by each record this build
    /// writes, so that one without reads as one that may have (<see cref="Said"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Told { get; init; }

    /// <summary>
    /// Why its run may have failed beyond the red tests it named, as the record is read: <see cref="Beyond"/>, or, where what
    /// wrote it does not say it was told, that it was not (<see cref="LegRed.Unsaid"/>). The one reading of it.
    /// </summary>
    [JsonIgnore]
    public string? Said => Told ? Beyond : Beyond ?? LegRed.Unsaid;
}

/// <summary>A view of the step's tree a proof wrote into its copy: without which work items' changes, and what of them could not be taken out.</summary>
/// <param name="Without">The work item whose changes were taken out: the first, where several were (<see cref="Also"/>); null for the whole tree, every change still in it.</param>
/// <param name="Copy">The copy that held it.</param>
/// <param name="TakenOut">Each path a side of the items' changes was taken out of.</param>
/// <param name="Untaken">Each path that may hold otherwise than the tree without the items' changes, with why.</param>
/// <param name="Untold">What of the items' changes could not be told and names no path; null where everything was.</param>
public sealed record FlowProofView([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Without, string Copy, IReadOnlyList<string> TakenOut, IReadOnlyList<RerunUntaken> Untaken, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Untold)
{
    /// <summary>
    /// Each other work item whose changes it took out with <see cref="Without"/>'s, in order: of a view that keeps only the
    /// changes of the items a red test needs (<see cref="FlowProofAlone"/>); none of a view without one item's.
    /// </summary>
    public IReadOnlyList<string> Also { get; init; } = [];
}

/// <summary>One run of legs a proof made.</summary>
/// <param name="Number">Its number among the proof's runs, from 1: its records are kept under it.</param>
/// <param name="Tree">The tree its legs ran in.</param>
/// <param name="Why">What it was run for.</param>
/// <param name="Legs">The legs it ran.</param>
/// <param name="Build">Whether it built the legs alone, for a leg whose one red test is its build.</param>
/// <param name="SkipBuild">Whether it tested what was built there already.</param>
/// <param name="Records">Where its ledger is kept.</param>
public sealed record FlowProofRun(int Number, string Tree, string Why, IReadOnlyList<string> Legs, bool Build, bool SkipBuild, string Records);

/// <summary>
/// What a test step's red legs were proved of: kept as the step's <c>proof.json</c>, written as each run of it ends and
/// whole once it ended, and handed with the step's result to the one owner of its ending (<see cref="HeldOnly"/>).
/// </summary>
/// <param name="Schema">The record's schema: <see cref="CurrentSchema"/>.</param>
/// <param name="Step">The step's instance.</param>
/// <param name="Attempt">The attempt whose red legs it proves.</param>
/// <param name="Item">The work item the step is of, as the run's records keep it.</param>
/// <param name="Legs">Each red leg, in the order its line was kept.</param>
public sealed record FlowProof(int Schema, string Step, int Attempt, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Item, IReadOnlyList<FlowProofLeg> Legs)
{
    /// <summary>The schema this build writes.</summary>
    public const int CurrentSchema = 1;

    /// <summary>How the work item is said.</summary>
    public string? ItemSaid { get; init; }

    /// <summary>Whether the proof ended: one cut off by a stop or a crash names no owner and holds no leg.</summary>
    public bool Ended { get; init; }

    /// <summary>Each run of legs it made, in order.</summary>
    public IReadOnlyList<FlowProofRun> Runs { get; init; } = [];

    /// <summary>Each view of the tree it wrote into its copy, in order.</summary>
    public IReadOnlyList<FlowProofView> Views { get; init; } = [];

    /// <summary>
    /// Whether every red test of <paramref name="leg"/> is red without the work item's own changes too
    /// (<see cref="FlowProofVerdicts.Before"/>), and its run's failure is known to be theirs alone: the leg does not fail the
    /// step, as a red leg under <c>failOn: never</c> does not, and its red stays said. Never of a proof that did not end, nor
    /// of a leg whose run may have failed beyond the tests it named (<see cref="FlowProofLeg.Said"/>), nor of one that holds an
    /// older failure that blocks the item (<see cref="FlowProofTest.Blocks"/>), whoever it is of: nothing is known of the item there.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public bool HeldOnly(string leg)
        => Ended && Legs.FirstOrDefault(proved => string.Equals(proved.Leg, leg, StringComparison.Ordinal)) is { Tests: [_, ..] tests, Said: null }
            && tests.All(test => test is { Verdict: FlowProofVerdicts.Load } or { Verdict: FlowProofVerdicts.Before, Blocks: false });

    /// <summary>
    /// The older failures that block the step's work item (<see cref="FlowProofTest.Blocks"/>), each once, in the order met: as the
    /// engine reports each, in words made of what failed alone, so every work item that meets one names it the same - a build by its
    /// first error, a test by its name, whichever legs show it. What each leg said of it, and the other work items whose folded
    /// changes broke it, are its evidence. None of a proof that did not end.
    /// </summary>
    public IReadOnlyList<FlowOlderFailure> Older()
        => Ended
            ? [.. Legs.SelectMany(leg => leg.Tests.Where(test => test.Blocks).Select(test => (Leg: leg, Test: test, Of: FlowOlderFailure.Named(leg, test))))
                .GroupBy(met => (met.Of.Title, met.Of.Where))
                .Select(each => each.First().Of with { Evidence = ReportText.Apart(each.Select(met => $"leg '{met.Leg.Leg}': {met.Test.Said(ItemSaid)}")), BrokenBy = [.. each.SelectMany(met => met.Test.Breakers).Distinct(StringComparer.Ordinal)], Legs = [.. each.Select(met => met.Leg.Leg).Distinct(StringComparer.Ordinal)] })]
            : [];

    /// <summary>
    /// Whether older failures are all that fails the step: every leg that fails it named all that failed there, each of it red
    /// without the work item's own changes too. Then its builder has nothing to mend.
    /// </summary>
    public bool OnlyOlder
        => Ended && Legs.Any(leg => leg.Tests.Any(test => test.Blocks))
            && Legs.All(leg => leg is { Said: null, Tests.Count: > 0 } && leg.Tests.All(test => test.Verdict is FlowProofVerdicts.Before or FlowProofVerdicts.Load));

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (!FlowInstanceId.IsId(Step) ? $"it names '{Step}', which is not an instance id"
            : Legs is null || Runs is null || Views is null || Legs.Any(leg => leg is null || string.IsNullOrWhiteSpace(leg.Leg) || leg.Tests is null) ? "it says what it proved and not every list it is made of"
            : Legs.SelectMany(leg => leg.Tests).Any(test => test is null || string.IsNullOrWhiteSpace(test.Test) || test.Runs is null) ? "it holds a red test it says nothing of"
            : Legs.SelectMany(leg => leg.Tests).FirstOrDefault(test => !FlowProofVerdicts.All.Contains(test.Verdict, StringComparer.Ordinal)) is { } unknown
                ? $"its red test '{unknown.Test}' was proved '{unknown.Verdict}', which is none of {string.Join(", ", FlowProofVerdicts.All)}"
            : null);

    /// <summary>How many red tests each verdict holds, every verdict named.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, int> Counted
        => FlowProofVerdicts.All.ToDictionary(verdict => verdict, verdict => Legs.Sum(leg => leg.Tests.Count(test => test.Verdict == verdict)), StringComparer.Ordinal);
}

/// <summary>What a run of a proof asks of the step's legs (<see cref="RedProof"/>).</summary>
/// <param name="Tree">The tree the legs run in: the step's own, or its copy without one work item's changes.</param>
/// <param name="Asks">The red tests each leg runs again, by the leg's name: an ask that names none runs the leg whole. Of a run that builds alone, the legs.</param>
/// <param name="Build">Whether the legs are built alone - each a leg whose one red test is its build - and not tested.</param>
/// <param name="SkipBuild">Whether the legs test what is built there already, as <c>test --no-build</c> does.</param>
/// <param name="Records">Where the run's ledger is kept.</param>
public sealed record RedRun(string Tree, IReadOnlyDictionary<string, AgainAsk> Asks, bool Build, bool SkipBuild, string Records);

/// <summary>What a test step's red legs are proved of (<see cref="RedProof.ProveAsync"/>).</summary>
/// <param name="Place">The run's place.</param>
/// <param name="Context">The repository's context.</param>
/// <param name="Instance">The step's instance.</param>
/// <param name="Attempt">The step's attempt.</param>
/// <param name="Agent">The agent whose worktree the step's legs ran in; null for the main tree.</param>
/// <param name="ItemName">The work item's name as the step's <c>affected</c> filled it, for a reader; null where none was given.</param>
/// <param name="Tree">The tree the step's legs ran in.</param>
/// <param name="Directory">The step's own directory, which keeps the proof.</param>
/// <param name="Lines">Each line the step's legs' run kept.</param>
public sealed record RedProofAsk(FlowRunPlace Place, HarnessContext Context, string Instance, int Attempt, string? Agent, string? ItemName, string Tree, string Directory, IReadOnlyList<LedgerLine> Lines)
{
    /// <summary>
    /// The filter the step's legs were given, where they chose nothing (<see cref="Application.Legs.TestLegsRequest.Filters"/>): a leg whose
    /// one red test is the leg itself, and that chose nothing, runs again under it, as its run ran it (<see cref="AgainAsk.AsRan"/>).
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// What the run holds of its steps, as the step is handed it (<see cref="FlowStepRun.Held"/>): whether
    /// <see cref="Instance"/> is a step of a work item, what each item has folded, and the entries of the run's record of
    /// affected tests, with whose each is.
    /// </summary>
    public required FlowRunHeld Held { get; init; }

    /// <summary>The room on the disk the copy its red tests are run again in takes; null where none is asked for.</summary>
    public StepCopyRoom? Room { get; init; }

    /// <summary>The run's work items.</summary>
    public FlowItems Items => Held.Items;

    /// <summary>The run's instances (<see cref="FlowInstanceTree"/>).</summary>
    public FlowInstanceTree Ids => Items.Ids;
}

/// <summary>
/// The one owner of who broke a red test: for each red leg of a test step of a work item, each test its run reported red
/// - or the leg itself, where its run named none - run again by the engine, with no model: once more in the step's own
/// tree, on the build its run made; then once in a copy of that tree with every change still in it, all the tests a copy is
/// to tell of together, for the copy holds no file git ignores: a test not red there as it was in its tree is told nothing by
/// the copy, and nobody is named for it; then twice in that copy with the item's own changes taken out
/// (<see cref="RerunTree"/>), built there, then on that build. Each red test gets one verdict by <see cref="VerdictOf"/>,
/// and an owner only where it is proved: the item, where it passed twice without its changes and all that was taken out
/// - something, never nothing - is known to be its own; another work item, where the test is red without the item's
/// changes too, taking out that other item's folded changes alone made it pass twice, and its changes alone - every other
/// item's folded changes taken out, the step's own item's too - make it red (<see cref="OwnerOf"/>). Where they do not,
/// the test needs another's changes as well: each other item whose folded changes the tree may hold is tried, and those
/// it needs are named together, never one alone. At a step of no work item - the gate - a test red again in its tree has
/// no item's changes to take out (<see cref="FlowProofVerdicts.Red"/>): each work item whose record selected it is named
/// with its own result of it, it is red only in the combined code where each of them passed it in its own run, and each
/// whose folded changes the tree holds is tried as at an item's step, so the one that broke it is named there too.
/// </summary>
/// <remarks>
/// <para>
/// Every run goes through the step's own legs, so each leg runs as any leg does: admitted by the machine's queue, under the
/// step's process scope, in the operating system's isolation. Each run takes every test it is for at once, each other work
/// item is tried once for all its tests, the needed items' changes alone once for all the tests that need the same items,
/// and nothing is repeated per test: what is run grows with what is still to be told - linearly in the work items whose
/// folded changes the tree holds, for each red test - with no count capped and nothing bounded by the clock.
/// </para>
/// <para>
/// A leg red at its build - its run named no test and read no report - is proved as one test, its build: it is not built
/// again in the tree it failed in, and built once without the item's changes, for a build reads the same inputs; its build
/// failing there too says it was red before them only where it failed with the same first error, its code in its file, as
/// each build's digest gives it - otherwise the copy's build may fail for a reason of its own, and it could not be told. The
/// proof is part of the step's attempt and the step holds its tree through it: a stop or a crash cuts it, and the next
/// attempt proves again from the start. A proof that did not end names no owner and holds no leg.
/// </para>
/// </remarks>
/// <param name="changes">Tells what a work item changed itself, with both sides of each file.</param>
/// <param name="copies">Brings the copy of the tree to a view of it without one item's changes.</param>
/// <param name="git">Reads the commit the tree stands on.</param>
/// <param name="store">Writes the proof a red test leaves.</param>
/// <param name="fileSystem">Keeps the proof in the step's directory.</param>
public sealed class RedProof(ItemChanges changes, RerunTree copies, IGitClient git, OrchestrationStore store, IFileSystem fileSystem)
{
    /// <summary>The source a reach says where the other item ran the red test's leg whole.</summary>
    public const string WholeSource = "whole";

    /// <summary>The source a reach says where the other item ran units of a leg whose one red test is the leg itself.</summary>
    public const string UnitsSource = "units";

    private readonly ItemChanges _changes = changes;
    private readonly RerunTree _copies = copies;
    private readonly IGitClient _git = git;
    private readonly OrchestrationStore _store = store;
    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>
    /// The proof of the red legs of <paramref name="ask"/>'s step, each run made by <paramref name="run"/>; null where no
    /// leg is red. Whatever an earlier attempt of the step kept is taken away first, so the step's directory holds this
    /// attempt's proof alone.
    /// </summary>
    /// <param name="ask">The step and its legs' lines.</param>
    /// <param name="run">Runs legs as the step runs its own, answering what they reached; null where nothing ran.</param>
    /// <param name="cancellationToken">Stops the proof: it is cut, and the step's attempt with it.</param>
    /// <exception cref="OperationCanceledException">The proof was stopped.</exception>
    public async Task<FlowProof?> ProveAsync(RedProofAsk ask, Func<RedRun, CancellationToken, Task<LegRunResult?>> run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(run);

        var file = Path.Combine(ask.Directory, OrchestratorLayout.ProofFileName);
        var records = Path.Combine(ask.Directory, OrchestratorLayout.ProofDirectoryName);

        FileHolds.RemoveRecord(_fileSystem, file);
        _fileSystem.DeleteDirectory(records);

        var red = ask.Lines.Where(line => FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.Red).ToList();

        if (red.Count == 0)
        {
            return null;
        }

        var proving = new Proving(this, ask, OrchestratorLayout.Of(ask.Context.Layout, ask.Place.Run), file, records, run, red);

        return await proving.ProveAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The verdict of one red test from its runs, and why - the one table every red test is judged by: passed when run again
    /// in its tree, it changes from run to run; anything but red there, it could not be told; where the tree without the
    /// item's changes could not be made or told nothing (<paramref name="untold"/>), it could not be told; passed twice
    /// without them - a leg whose one red test is its build, built there once - it is the item's own; red twice, or its
    /// build failed there too, it was red before them; passed once and red once, it changes; anything else there - not
    /// built, not there, skipped, stopped - it could not be told. At a step of no work item, red again in its tree - or a
    /// build red there, not built again - it is red there (<see cref="FlowProofVerdicts.Red"/>): there are no item's own
    /// changes to take out. One red by its time limit alone that passed with less beside it is no finding, at either step.
    /// </summary>
    /// <param name="runs">How it came out in each run.</param>
    /// <param name="untold">Why the tree without the item's changes could not be made; null where it was.</param>
    /// <param name="ofItem">Whether the step is of a work item.</param>
    /// <param name="timedOut">Whether its step's run was red by its time limit, and in no other way.</param>
    public static (string Verdict, string Why) VerdictOf(FlowProofRuns runs, string? untold, bool ofItem = true, bool timedOut = false)
    {
        ArgumentNullException.ThrowIfNull(runs);

        if (timedOut && runs.Again == AgainOutcomes.Passed)
        {
            return (FlowProofVerdicts.Load, "it passed its time limit beside the rest of its leg, and passed run again with the red tests alone");
        }

        if (timedOut && runs.Quiet == AgainOutcomes.Passed)
        {
            return (FlowProofVerdicts.Load, "it passed its time limit beside other tests, twice, and passed with nothing beside it but those that had passed theirs");
        }

        if (runs.Again == AgainOutcomes.Passed)
        {
            return (FlowProofVerdicts.Changing, "it passed when run again in the same tree");
        }

        if (runs.Again is not (AgainOutcomes.Red or FlowProofOutcomes.NotRun))
        {
            return (FlowProofVerdicts.Untold, $"run again in the same tree it was {Words(runs.Again)}");
        }

        if (!ofItem)
        {
            return (FlowProofVerdicts.Red, runs.Again == FlowProofOutcomes.NotRun ? "its build failed, and a build reads the same inputs in the same tree" : "it was red when run again in the same tree");
        }

        if (untold is not null)
        {
            return (FlowProofVerdicts.Untold, untold);
        }

        var build = runs.Again == FlowProofOutcomes.NotRun;

        return Both(runs.Without, runs.WithoutAgain) switch
        {
            AgainOutcomes.Passed => (FlowProofVerdicts.Own, build ? "it built without its changes" : "it passed without its changes, twice"),
            AgainOutcomes.Red => (FlowProofVerdicts.Before, build ? "its build failed without them too" : "it was red without them, twice"),
            FlowProofVerdicts.Changing => (FlowProofVerdicts.Changing, "without the item's own changes it passed once and was red once"),
            _ => (FlowProofVerdicts.Untold, WithoutWhy("the item's own", runs.Without, runs.WithoutAgain)),
        };
    }

    /// <summary>
    /// How a red test came out in its two runs without some changes, as one: passed where it passed both - a leg whose one
    /// red test is its build, built there once, where it built - red where it was red both, or that build failed; changing
    /// where it passed once and was red once; null where it was anything else.
    /// </summary>
    private static string? Both(string? first, string? second) => (first, second) switch
    {
        (AgainOutcomes.Passed, AgainOutcomes.Passed or FlowProofOutcomes.NotRun) => AgainOutcomes.Passed,
        (AgainOutcomes.Red, AgainOutcomes.Red or FlowProofOutcomes.NotRun) => AgainOutcomes.Red,
        (AgainOutcomes.Passed, AgainOutcomes.Red) or (AgainOutcomes.Red, AgainOutcomes.Passed) => FlowProofVerdicts.Changing,
        _ => null,
    };

    /// <summary>Whether <paramref name="alone"/> says the needed items' changes alone do not make the test red: it passed there.</summary>
    private static bool Short(FlowProofAlone? alone) => alone is { Untold: null } && Both(alone.Without, alone.WithoutAgain) == AgainOutcomes.Passed;

    /// <summary>
    /// Why a test that did not come out passed or red twice without <paramref name="whose"/> changes could not be told: one
    /// not there without them - no unit of its leg's listing holds it, or no report of what ran names it - is said to be
    /// not there, never stopped; else how it came out where it was neither passed nor red.
    /// </summary>
    /// <param name="whose">Whose changes, as a possessive: "the item's own", or another item's name with its 's.</param>
    /// <param name="first">How it came out without them, built there.</param>
    /// <param name="second">How it came out there once more.</param>
    private static string WithoutWhy(string whose, string? first, string? second) => first switch
    {
        AgainOutcomes.Absent => $"the test is not there without {whose} changes: no unit of its leg's listing holds it",
        AgainOutcomes.Unreported => $"the test is not there without {whose} changes: no report of what ran of its leg names it",
        AgainOutcomes.Passed or AgainOutcomes.Red => $"without {whose} changes it was {Words(second)}",
        _ => $"without {whose} changes it was {Words(first)}",
    };

    /// <summary>
    /// The owner of a red test among the other work items it was tried without, and why: the one that is needed - the test
    /// passed without its changes alone - where exactly one is, all that was taken out for it is known to be its own, and
    /// its changes alone make the test red (<paramref name="alone"/>); none where none is, where it may not be named, where
    /// two or more are, for the test is red only with their changes together and none is blamed alone, and where the
    /// needed items' changes alone do not make it red - each other item it needs as well is named with them, and where
    /// none is found, who broke it is not known - or whether they do could not be told.
    /// </summary>
    /// <param name="candidates">Each other item it was tried without.</param>
    /// <param name="other">Whether they are other than the step's own work item; false at a step of no work item.</param>
    /// <param name="alone">
    /// How it came out with the needed items' changes alone, every other item's taken out; null where that was not asked -
    /// no other item's change was there to take out, so the tree it is red in is that one already.
    /// </param>
    public static (string? Owner, string Why) OwnerOf(IReadOnlyList<FlowProofCandidate> candidates, bool other = true, FlowProofAlone? alone = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var needed = candidates.Where(candidate => candidate.Verdict == FlowProofCandidateVerdicts.Needed).ToList();
        var whose = other ? "other work item" : "work item";

        if (needed.Count == 0)
        {
            return (null, candidates.Count == 0
                ? $"no {whose} whose folded changes this tree holds selected it, so who broke it is not known"
                : $"taking out no {whose}'s changes alone made it pass, so who broke it is not known");
        }

        string Together() => $"it is red only with {Joined(needed)} changes together: taking out {ReportText.AnyOf(needed.Count)} made it pass, so {ReportText.NoneOf(needed.Count)} is blamed alone";

        if (alone is { } check && (check.Untold is not null || Both(check.Without, check.WithoutAgain) != AgainOutcomes.Red))
        {
            var keep = check.Items.ToHashSet(StringComparer.Ordinal);
            var kept = needed.Where(candidate => keep.Contains(candidate.Item)).ToList();
            var said = Joined(kept);
            var each = kept is [var one] ? one.Why : $"taking out each of {said} changes alone made it pass";

            return Short(check)
                ? needed.Count > kept.Count
                    ? (null, Together())
                    : (null, $"{each}, but it passed with {said} changes alone too, every other work item's taken out: it is red only with another's changes as well, and taking out no other's alone made it pass, so who broke it is not known")
                : (null, $"{each}, but whether {said} changes alone make it red could not be told: {check.Untold ?? (Both(check.Without, check.WithoutAgain) == FlowProofVerdicts.Changing ? "without every other work item's changes it passed once and was red once" : WithoutWhy("every other work item's", check.Without, check.WithoutAgain))}");
        }

        return needed switch
        {
            [{ Known: true } one] => (one.Item, $"{one.Name} broke it: {one.Why}"),
            [var one] => (null, $"{one.Why}, but some of what was taken out for it may be another's, so it is not named"),
            _ => (null, Together()),
        };
    }

    /// <summary>What a run that told nothing of a test ended on, closing what is said of it; nothing where it told, or did not say.</summary>
    private static string AndWhy(string? stopped) => stopped is null ? string.Empty : $" - {stopped}";

    /// <summary>
    /// Why a run told nothing of the tests of a leg whose line is <paramref name="line"/>: what the line says, or that it has
    /// none; null where it is one a run of its tests ends in.
    /// </summary>
    private static string? Ended(LedgerLine? line)
        => line is null ? "it has no line of it"
            : line.Verdict is LegVerdict.Passed or LegVerdict.Failed ? null
            : $"{Verdicts.Display(line.Verdict)}{(line.Detail.Length > 0 ? $": {line.Detail.TrimEnd('.')}" : string.Empty)}";

    /// <summary>The changes of <paramref name="items"/>, as a possessive: each item's name with its 's, joined by "and".</summary>
    private static string Joined(IEnumerable<FlowProofCandidate> items) => ReportText.Listed(items.Select(candidate => $"{candidate.Name}'s"), "and");

    /// <summary>How an outcome of a run is said in a verdict's why.</summary>
    private static string Words(string? outcome) => outcome switch
    {
        null => "not run",
        AgainOutcomes.Passed => "passed",
        AgainOutcomes.Red => "red",
        AgainOutcomes.Skipped => "skipped: every report that names it says it did not run",
        AgainOutcomes.Absent => "absent: no unit of its leg's listing holds it",
        AgainOutcomes.Unreported => "unreported: no report read whole names it",
        FlowProofOutcomes.Unbuilt => "not built: its leg's build failed",
        FlowProofOutcomes.Stopped => "stopped: its leg's run ended otherwise than by its tests",
        FlowProofOutcomes.NamedOnly => "red only by tests its run named, where the step's run was not",
        _ => outcome,
    };

    /// <summary>
    /// How <paramref name="test"/> came out in a run whose line of its leg is <paramref name="line"/>: absent where the run
    /// again found it in no unit its leg lists - a named test no unit holds, or a leg whose one red test is its tests none of
    /// whose units the run that found it red chose its runner lists - whatever the leg came to, for that is told by the
    /// listing and not by a run; else stopped where the leg has no line, or one that is neither passed nor failed; a leg
    /// whose one red test is its build, red where its build failed and passed where it built; a leg whose one red test is
    /// its tests, by its verdict, not built where its build failed - and failed by the tests its run named, its reports read
    /// whole (<see cref="LegRed.Named"/>), neither red nor passed (<see cref="FlowProofOutcomes.NamedOnly"/>), whatever it
    /// says of failing beyond them, a doubt and no evidence, for the leg is its one red test only where its step's run's red
    /// was not so; a named test, as the run again said it, not built where the leg's build failed.
    /// </summary>
    /// <param name="line">The leg's line in the run; null where it has none.</param>
    /// <param name="test">The test's name; the leg's where the leg itself is its one red test.</param>
    /// <param name="whole">Whether the leg itself is its one red test.</param>
    /// <param name="build">Whether that one red test is the leg's build.</param>
    public static string Came(LedgerLine? line, string test, bool whole, bool build)
    {
        ArgumentNullException.ThrowIfNull(test);

        return CameOf(line, whole ? null : line?.Again?.FirstOrDefault(again => string.Equals(again.Name, test, StringComparison.Ordinal)), whole, build);
    }

    /// <summary>
    /// How a test came out in a run whose line of its leg is <paramref name="line"/>, as <see cref="Came"/> says - the
    /// test's entry in the line's run again, <paramref name="said"/>, found once for all of the leg's tests; null for a leg
    /// whose one red test is itself, and where the line names it not.
    /// </summary>
    private static string CameOf(LedgerLine? line, LegAgainTest? said, bool whole, bool build)
    {
        if (said?.Came == AgainOutcomes.Absent || (whole && !build && line?.Affected is { AsRan: true, Whole: false, Units: [] }))
        {
            return AgainOutcomes.Absent;
        }

        if (line is null || line.Verdict is not (LegVerdict.Passed or LegVerdict.Failed))
        {
            return FlowProofOutcomes.Stopped;
        }

        var built = line.Verdict == LegVerdict.Passed || line.Red is not null || line.Again is not null;

        if (whole)
        {
            return build ? built ? AgainOutcomes.Passed : AgainOutcomes.Red
                : line.Verdict == LegVerdict.Passed ? AgainOutcomes.Passed
                : line.Red is { Named: true } ? FlowProofOutcomes.NamedOnly
                : built ? AgainOutcomes.Red
                : FlowProofOutcomes.Unbuilt;
        }

        return said?.Came ?? (built ? AgainOutcomes.Unreported : FlowProofOutcomes.Unbuilt);
    }

    /// <summary>Whether <paramref name="test"/> is counted and not handed on to be mended: red without its work item's changes too, and in no way of the item's (<see cref="FlowProofTest.Blocks"/>).</summary>
    private static bool IsAside(FlowProofTest test) => test is { Verdict: FlowProofVerdicts.Before, Blocks: false };

    /// <summary>
    /// <paramref name="line"/> as a red entry is made of it once <paramref name="proof"/> ended: at a step of a work item each
    /// failure of a test red without the item's changes too that does not stand in its way is older (<see cref="ResultDigest.Older"/>), so who mends the
    /// item's own reds is handed those alone, and how many older ones there are. As it is at a step of no work item, of a
    /// proof that did not end, and where the leg itself is its one red test, whose failures no verdict tells apart.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    /// <param name="proof">The proof of the step's red legs; null where none was made.</param>
    public static LedgerLine WithOlder(LedgerLine line, FlowProof? proof)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (line.Digest is not { } digest || proof is not { Ended: true, Item: not null }
            || proof.Legs.FirstOrDefault(leg => string.Equals(leg.Leg, line.Leg, StringComparison.Ordinal)) is not { Whole: null } leg)
        {
            return line;
        }

        var aside = leg.Tests.Where(IsAside).Select(test => test.Test).ToHashSet(StringComparer.Ordinal);
        var older = LegFailures.ByName(line).Where(named => aside.Contains(named.Key)).SelectMany(named => named.Value.Select(found => found.Index)).ToHashSet();

        return line with { Digest = digest.WithOlder(older) };
    }

    /// <summary>
    /// <paramref name="output"/> - a test step's - with what <paramref name="proof"/> made of each red leg: each red entry's
    /// <c>tests</c>, each red test with its verdict, its owner and why, whether it is red only in the combined code, whether it blocks the item, each work
    /// item that selected it with how it came out in that item's own run, and what the run's red results say of it; and the
    /// output's <c>proof</c>, how many red tests each verdict holds and where the proof is kept; its <c>older</c>, the older failures
    /// that block its work item (<see cref="FlowProof.Older"/>), and whether they are all that fails it; and each entry's <c>beyond</c>,
    /// why its run may have failed beyond the tests it named, so it fails the step whatever they were proved. A step whose red
    /// legs were not proved says no test under each entry, and no proof. At a step of a work item a test red without the item's
    /// changes too that does not stand in its way is not among an entry's <c>tests</c>, which are what is to be mended:
    /// <c>olderTests</c> counts them, and the proof's record names each.
    /// </summary>
    /// <param name="output">The step's output.</param>
    /// <param name="proof">The proof of its red legs; null where none was made.</param>
    /// <param name="record">Where the proof is kept.</param>
    /// <param name="ids">The run's instances, which each work item is named by the spelling of.</param>
    public static void Tell(JsonObject output, FlowProof? proof, string? record, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(ids);

        foreach (var entry in (output["red"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var leg = entry["leg"]?.GetValue<string>();
            var proved = proof?.Legs.FirstOrDefault(each => string.Equals(each.Leg, leg, StringComparison.Ordinal));

            var older = proof is { Ended: true, Item: not null } ? (proved?.Tests ?? []).Count(IsAside) : 0;

            entry["beyond"] = proved?.Said;
            entry["olderTests"] = older;
            entry["tests"] = new JsonArray([.. (proved?.Tests ?? []).Where(test => older == 0 || !IsAside(test)).Select(test => (JsonNode)new JsonObject
            {
                ["test"] = test.Test,
                ["unit"] = test.Unit,
                ["verdict"] = test.Verdict,
                ["owner"] = test.Owner is { } owner ? ids.Said(owner) : null,
                ["why"] = test.Why,
                ["combinedOnly"] = test.CombinedOnly,
                ["blocks"] = test.Blocks,
                ["failure"] = FlowOlderFailure.FailureOf(proved!, test),
                ["selectedBy"] = new JsonArray([.. test.Evidence.Select(reach => (JsonNode)new JsonObject
                {
                    ["item"] = ids.Said(reach.Item),
                    ["name"] = reach.Name,
                    ["source"] = reach.Source,
                    ["path"] = new JsonArray([.. reach.Path.Select(step => (JsonNode?)JsonValue.Create(step.Name))]),
                    ["came"] = reach.Came,
                    ["verdict"] = reach.Verdict,
                    ["why"] = reach.Why,
                })]),
                ["said"] = test.Said(proof!.ItemSaid),
            })]);
        }

        output[FlowOlderFailure.Member] = new JsonArray([.. (proof?.Older() ?? []).Select(older => (JsonNode)older.Told())]);
        output[FlowOlderFailure.Only] = proof?.OnlyOlder ?? false;
        output["proof"] = proof is null
            ? null
            : new JsonObject
            {
                [FlowProofVerdicts.Own] = proof.Counted[FlowProofVerdicts.Own],
                [FlowProofVerdicts.Before] = proof.Counted[FlowProofVerdicts.Before],
                [FlowProofVerdicts.Changing] = proof.Counted[FlowProofVerdicts.Changing],
                [FlowProofVerdicts.Load] = proof.Counted[FlowProofVerdicts.Load],
                [FlowProofVerdicts.Untold] = proof.Counted[FlowProofVerdicts.Untold],
                [FlowProofVerdicts.Red] = proof.Counted[FlowProofVerdicts.Red],
                ["record"] = record,
            };
    }

    /// <summary>One proof as it goes: what is still to be told of each red test, and the record it keeps.</summary>
    private sealed class Proving(RedProof owner, RedProofAsk ask, OrchestratorLayout layout, string file, string records, Func<RedRun, CancellationToken, Task<LegRunResult?>> run, IReadOnlyList<LedgerLine> red)
    {
        private readonly List<LegState> _legs = [.. red.Select(line => LegState.Of(line, ask.Filters))];
        private readonly List<FlowProofRun> _runs = [];
        private readonly List<FlowProofView> _views = [];
        private string? _item;
        private string? _itemSaid;

        /// <summary>Every red test of every red leg.</summary>
        private IEnumerable<TestState> Tests => _legs.SelectMany(leg => leg.Tests);

        public async Task<FlowProof> ProveAsync(CancellationToken cancellationToken)
        {
            ItemOwnChanges? own = null;
            string? unknown = null;

            try
            {
                // None for a step of no work item, which has no changes of its own (ItemChanges.HasOwn).
                own = await owner._changes.OfAsync(ask.Place, ask.Context, ask.Instance, ask.Items, reach: false, sides: true, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception unread) when (KnownCauses.Answerable(unread) || unread is ProgramStartException)
            {
                unknown = $"what the work item changed itself could not be told: {HarnessException.CauseOf(unread).TrimEnd('.')}";
            }

            _item = own?.Item ?? ask.Ids.ItemOrNone(ask.Instance);
            _itemSaid = _item is null ? null : FlowAffectedTests.ItemSaid(ask.Ids.Said(_item), ask.ItemName);
            Keep(ended: false);

            // Run again in the same tree, on the build the step's run made: a test that passes changes from run to run.
            // A leg red at its build is not built again there.
            foreach (var test in Tests.Where(test => test.Leg.Build))
            {
                test.Again = FlowProofOutcomes.NotRun;
            }

            await RunAsync(
                    ask.Tree,
                    [.. _legs.Where(leg => !leg.Build)],
                    build: false,
                    skipBuild: true,
                    "run again in the step's own tree, on the build its run made",
                    (test, came) =>
                    {
                        (test.Again, test.Stopped) = (came, test.StoppedBy);
                        test.FailedInTree.UnionWith(test.FailedNow);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // A test that passed its time limit again may have met what its machine carries, the other red tests among it: once
            // more, with those alone that did as it did, before it counts.
            await RunAsync(
                    ask.Tree,
                    [.. _legs.Where(leg => !leg.Whole)],
                    build: false,
                    skipBuild: true,
                    "the tests that passed their time limit run once more, nothing else beside them",
                    (test, came) => (test.Quiet, test.Stopped) = (came, test.Stopped ?? test.StoppedBy),
                    cancellationToken,
                    [.. Tests.Where(test => test.TimedOut && test.Again == AgainOutcomes.Red && test.FailedNow.All(kind => kind.TimedOut))])
                .ConfigureAwait(false);

            var still = StillRed();

            if (_item is null)
            {
                // A step of no work item has no own changes to take out: what is red again is told by the items that
                // selected it.
                foreach (var test in Tests)
                {
                    test.Decide(null, known: false);
                }

                await CandidatesAsync(null, cancellationToken).ConfigureAwait(false);
            }
            else if (still.Count > 0)
            {
                var inTree = own?.InTreeOf(ask.Agent);
                var untold = unknown;
                RerunView? view = null;

                // Where the tree without the item's changes cannot be made, no copy tells anything of them, trusted or not.
                IReadOnlyList<TestState> trusted = untold is null && Tellable(inTree!) ? await TrustedAsync(still, cancellationToken).ConfigureAwait(false) : still;

                if (untold is null && trusted.Count > 0)
                {
                    (view, untold) = await ViewAsync([inTree!], "its", cancellationToken).ConfigureAwait(false);
                    untold ??= NothingTaken(view!, "the item's own");
                }

                if (untold is null && trusted.Count > 0)
                {
                    await WithoutAsync(
                            view!.Copy,
                            trusted,
                            (test, came) => (test.Without, test.Stopped) = (came, test.StoppedBy),
                            (test, came) => (test.WithoutAgain, test.Stopped) = (came, test.Stopped ?? test.StoppedBy),
                            test => (test.Untold, test.ErrorWithout) = (OtherBuildError(test, "without the item's own changes"), test.BuildError),
                            $"without {_itemSaid}'s own changes",
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                foreach (var test in still)
                {
                    test.Untold ??= untold;
                }

                var known = view is not null && Known(inTree!, view);

                foreach (var test in Tests)
                {
                    test.Decide(_item, known);
                }

                await CandidatesAsync(inTree, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                foreach (var test in Tests)
                {
                    test.Decide(_item, known: false);
                }
            }

            return Keep(ended: true);
        }

        /// <summary>The red tests a run in the same tree left to be told: those red there, and every leg's build not run again.</summary>
        private List<TestState> StillRed() => [.. Tests.Where(test => test.Again is (AgainOutcomes.Red or FlowProofOutcomes.NotRun) && test.Quiet != AgainOutcomes.Passed)];

        /// <summary>
        /// Each other work item whose own record selected a test red without this item's changes too - at a step of no work
        /// item, each one that selected a test red again in its tree - as evidence, with how the test came out in its own
        /// run, a test every one of them passed being red only in the combined code; and each of them whose folded changes
        /// the tree holds tried once, for all its tests: the tree without its changes, built and run twice. Where taking
        /// out the changes of some made a test pass, whether their changes alone make it red: the tree with every other
        /// item's folded changes taken out - the step's own item's too (<paramref name="own"/>) - built and run twice, once
        /// for all the tests that need the same items. Where it passed there too, each other item whose folded changes the
        /// tree may hold is tried once for all such tests, so each item it needs as well is found and named with them. A
        /// test with exactly one needed - its changes known its own, and enough alone - is that item's.
        /// </summary>
        private async Task CandidatesAsync(ItemOwnChanges? own, CancellationToken cancellationToken)
        {
            var before = Tests.Where(test => test.Verdict == (_item is null ? FlowProofVerdicts.Red : FlowProofVerdicts.Before)).ToList();

            if (before.Count == 0)
            {
                return;
            }

            // The run's entries and its work items as they stand now, the runs before this having taken their time.
            var held = ask.Held.Now();
            var items = held.Items;
            var others = new Selectors(held.Affected, items, _item);

            string NameOf(string item) => others.NameOf(item);

            foreach (var test in before)
            {
                var reached = others.MaySelect(test).Select(selector => (Selector: selector, Reach: selector.Reach(test))).ToList();
                var unknown = Unknown(test, [.. reached.Where(each => each.Reach is null).Select(each => each.Selector)]);

                // Red only in the combined code where every item's selection of it is known, each that selected it passed it in
                // its own run, and each that may have, its selection not known, kept runs of its leg that passed it: any other
                // unknown - a choice or a filter's run with no kept run that passed it - may have
                // selected it and been red there.
                test.Evidence = [.. reached.Select(each => each.Reach).OfType<FlowProofReach>()];
                test.SelectedUnknown = unknown.Count > 0;
                test.CombinedOnly = _item is null && test.Evidence.Count > 0 && test.Evidence.All(reach => reach.Came == AgainOutcomes.Passed) && unknown.All(each => each.Passed);

                // Said in place of who broke it where no item is known to have selected it; else last in its why, beside the items
                // known to have, whose candidates still tell who broke it.
                if (unknown is [_, ..] && test.Evidence is [_, ..])
                {
                    test.Beside = ReportText.Apart(unknown.Select(each => each.Said(beside: true)));
                }
                else if (unknown is [_, ..])
                {
                    test.OwnerWhy = ReportText.Apart(unknown.Select(each => each.Said(beside: false)));
                }
            }

            // Each item whose record selected a test, tried once for all the tests it selected.
            var tried = before.SelectMany(test => test.Evidence.Select(reach => reach.Item)).Distinct(StringComparer.Ordinal).ToList();
            var selected = before.SelectMany(test => test.Evidence.Select(reach => (reach.Item, Test: test))).ToLookup(pair => pair.Item, pair => pair.Test, StringComparer.Ordinal);
            var reds = new List<ItemOwnChanges>();
            ItemsFolded? folded = null;

            if (tried.Count > 0)
            {
                try
                {
                    folded = await owner._changes.FoldedAsync(ask.Place, ask.Context, items, tried, [], cancellationToken).ConfigureAwait(false);
                }
                catch (Exception unread) when (KnownCauses.Answerable(unread) || unread is ProgramStartException)
                {
                    foreach (var item in tried)
                    {
                        Candidate(selected[item], item, NameOf(item), FlowProofVerdicts.Untold, $"what it changed itself could not be told: {HarnessException.CauseOf(unread).TrimEnd('.')}", known: false);
                    }
                }
            }

            if (_item is null && (folded?.Items ?? []).Where(Tellable).SelectMany(theirs => selected[theirs.Item]).Distinct().ToList() is [_, ..] asked)
            {
                // At a step of no item no copy was asked yet; at an item's, each of these was red there with every change in it.
                foreach (var test in asked.Except(await TrustedAsync(asked, cancellationToken).ConfigureAwait(false)))
                {
                    test.OwnerWhy = test.Untold;
                }
            }

            foreach (var theirs in folded?.Items ?? [])
            {
                var tests = selected[theirs.Item].Where(test => test.OwnerWhy is null).ToList();

                // One none of whose tests a copy can tell of is not tried, and may be held by the tree all the same: it is taken
                // out with every other where the changes of the items another test needs are weighed alone.
                if (tests.Count == 0 || await TryAsync(theirs, tests, NameOf(theirs.Item), cancellationToken).ConfigureAwait(false))
                {
                    reds.Add(theirs);
                }
            }

            var needing = before.Where(test => test.OwnerWhy is null && test.Candidates.Any(candidate => candidate.Verdict == FlowProofCandidateVerdicts.Needed)).ToList();

            if (needing.Count > 0)
            {
                await AloneAsync(own, needing, reds, tried, items, NameOf, cancellationToken).ConfigureAwait(false);
            }

            foreach (var test in before)
            {
                if (test.OwnerWhy is null)
                {
                    (test.Owner, test.OwnerWhy) = OwnerOf(test.Candidates, other: _item is not null, test.Alone);
                }
            }
        }

        /// <summary>
        /// Who may have selected <paramref name="test"/> though whether they did is not known - the one rule of every unknown
        /// selection - each kind once, its items together: each of
        /// <paramref name="unreached"/> - an item none of whose entries selected it - whose entry leaves the test's leg whole
        /// at the gate: its step ran every test of its legs, or its choice keeps none on the leg or owes it one, said in the
        /// entry's own words (<see cref="Selector.WholeAtGate"/>, <see cref="Selector.WholeBecause"/>); each that
        /// may have chosen units of its leg no
        /// listing ties it to (<see cref="Selector.ChoseUnitsOf"/>): a test no listing named the unit of, or the leg itself, where
        /// its own listing of the leg chose units; where it kept none, a name it gives every leg the gate's own listing of the
        /// leg did not say the units of, or, for a test no listing named the unit of, one that chose units there; and each whose
        /// filter as a person wrote it, given its runner as written on a leg no line of its step listed, ran with reports that
        /// may not name every test it ran (<see cref="Selector.FilterUnknown"/>) - for a filter is never matched to a unit as
        /// text, and where the step's line listed the leg, that listing alone says what it selected. Each kind with whether
        /// every item of it kept runs of the test's leg that passed it (<see cref="Selector.PassedOn"/>), which tell how it came
        /// out there if they selected it.
        /// </summary>
        private static List<Unknowing> Unknown(TestState test, IReadOnlyList<Selector> unreached)
        {
            var unknown = new List<Unknowing>();

            if (unreached.Where(selector => selector.WholeAtGate(test)).ToList() is [_, ..] whole)
            {
                // Each why in its entry's own words, true wherever it is said: at the gate and at an item's own step alike.
                unknown.Add(new Unknowing(
                    $"whether {ReportText.Listed(whole.Select(selector => selector.Name), "or")} selected it",
                    string.Join("; ", whole.SelectMany(selector => selector.WholeBecause(test))),
                    whole.All(selector => selector.PassedOn(test))));
            }

            if (unreached.Where(selector => selector.ChoseUnitsOf(test)).ToList() is [_, ..] chose)
            {
                var head = test is { Unit: null, Leg.Whole: false } ? "no listing of its leg named the unit that holds it" : "no listing of the leg says which of its units the names given every leg are";

                unknown.Add(new Unknowing($"{head}, so whether {ReportText.Listed(chose.Select(selector => $"{selector.Name}'s"), "or")} choice of the leg's units selected it", null, chose.All(selector => selector.PassedOn(test))));
            }

            if (unreached.Select(selector => (Selector: selector, Why: selector.FilterUnknown(test))).Where(each => each.Why is not null).ToList() is [var first, ..] filtered)
            {
                unknown.Add(new Unknowing($"whether {ReportText.Listed(filtered.Select(each => $"{each.Selector.Name}'s"), "or")} filter as a person wrote it, given its runner as written, selected it", first.Why, filtered.All(each => each.Selector.PassedOn(test))));
            }

            return unknown;
        }

        /// <summary>
        /// One kind of who may have selected a test though whether they did is not known (<see cref="Unknown"/>): what is not
        /// known, said up to its verb (<paramref name="Whether"/>); why, where the kind says it apart
        /// (<paramref name="Why"/>); and whether every item of it kept runs of the test's leg in each of which the test itself
        /// passed or did not run - each run came out passed, or red naming only other tests red - and some run naming it - the
        /// leg itself, where it is the one red test, passing in each (<paramref name="Passed"/>,
        /// <see cref="FlowAffectedResults.PassedOn"/>), which tell how it came out there if they selected it.
        /// </summary>
        private sealed record Unknowing(string Whether, string? Why, bool Passed)
        {
            /// <summary>
            /// It said: in place of who broke the test, where no item is known to have selected it; else last in its why,
            /// <paramref name="beside"/> the items known to have, with how it came out there if they selected it.
            /// </summary>
            public string Said(bool beside)
            {
                var why = Why is null ? string.Empty : $" - {Why} -";

                return beside
                    ? $"{Whether} too is not known{why}{(Why is null ? "," : string.Empty)} {(Passed ? "but it passed in every run of the leg they kept that ran it" : "nor how it came out there")}"
                    : $"{Whether} is not known{why}{(Why is null ? "," : string.Empty)} and who broke it is not told";
            }
        }

        /// <summary>
        /// Whether the changes of the items each of <paramref name="needing"/> needs make it red alone: the tree with every
        /// other item's folded changes taken out - <paramref name="held"/>, the items tried that the tree may hold, one whose
        /// own try could not be told among them (<see cref="TryAsync"/>), and every
        /// other item the run's ledger records folds of but <paramref name="tried"/> - and the step's own item's
        /// (<paramref name="own"/>), built and run twice, once for all the tests that need the same items. None is run where
        /// there is no other item's change to take out: the tree without the own item's changes, or the tree itself at a
        /// step of no item, is red already. Each test that passed there too needs another's changes as well: each other item
        /// not tried for it yet is tried once for all such tests.
        /// </summary>
        private async Task AloneAsync(ItemOwnChanges? own, IReadOnlyList<TestState> needing, IReadOnlyList<ItemOwnChanges> held, List<string> tried, FlowItems run, Func<string, string> nameOf, CancellationToken cancellationToken)
        {
            ItemsFolded? rest = null;
            string? restUntold;

            try
            {
                List<string> except = own is null ? tried : [.. tried, own.Item];

                rest = await owner._changes.FoldedAsync(ask.Place, ask.Context, run, null, except, cancellationToken).ConfigureAwait(false);
                restUntold = rest.Untold is { } why ? $"which other work items folded changes could not be told: {why}" : null;
            }
            catch (Exception unread) when (KnownCauses.Answerable(unread) || unread is ProgramStartException)
            {
                restUntold = $"what the other work items changed themselves could not be told: {HarnessException.CauseOf(unread).TrimEnd('.')}";
            }

            List<ItemOwnChanges> others = [.. held, .. rest?.Items ?? []];

            foreach (var group in needing.GroupBy(test => string.Join('\n', Needed(test).Select(candidate => candidate.Item)), StringComparer.Ordinal))
            {
                var tests = group.ToList();
                var kept = Needed(tests[0]).ToList();
                var keep = kept.Select(candidate => candidate.Item).ToHashSet(StringComparer.Ordinal);
                List<string> items = [.. kept.Select(candidate => candidate.Item)];
                var taken = others.Where(theirs => !keep.Contains(theirs.Item)).ToList();

                if (restUntold is not null)
                {
                    foreach (var test in tests)
                    {
                        test.Alone = new FlowProofAlone(items, null, null, restUntold);
                    }

                    continue;
                }

                if (taken.Count == 0)
                {
                    continue;
                }

                List<ItemOwnChanges> without = own is null ? taken : [own, .. taken];
                var said = ReportText.Listed(kept.Select(candidate => $"{candidate.Name}'s"), "and");
                var (view, untold) = await ViewAsync(without, "every other work item's", cancellationToken).ConfigureAwait(false);
                var first = new Dictionary<TestState, string>();
                var second = new Dictionary<TestState, string>();
                var otherwise = new Dictionary<TestState, string>();
                var stopped = new Dictionary<TestState, string?>();

                if (untold is null)
                {
                    await WithoutAsync(
                            view!.Copy,
                            tests,
                            (test, came) => (first[test], stopped[test]) = (came, test.StoppedBy),
                            (test, came) => (second[test], stopped[test]) = (came, stopped.GetValueOrDefault(test) ?? test.StoppedBy),
                            test => otherwise[test] = OtherBuildError(test, "without every other work item's changes"),
                            $"with {said} changes alone, every other work item's taken out",
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                foreach (var test in tests)
                {
                    test.Alone = new FlowProofAlone(items, first.GetValueOrDefault(test), second.GetValueOrDefault(test), untold ?? otherwise.GetValueOrDefault(test) ?? (stopped.GetValueOrDefault(test) is { } why
                        ? WithoutWhy("every other work item's", first.GetValueOrDefault(test), second.GetValueOrDefault(test)) + AndWhy(why)
                        : null));
                }
            }

            // A test those items' changes alone do not make red needs another's too.
            var wanting = needing.Where(test => Short(test.Alone)).ToList();

            if (wanting.Count == 0)
            {
                return;
            }

            foreach (var theirs in others)
            {
                var tests = wanting.Where(test => !test.Tried.Contains(theirs.Item)).ToList();

                if (tests.Count > 0)
                {
                    await TryAsync(theirs, tests, nameOf(theirs.Item), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>Each item taking out whose changes alone made <paramref name="test"/> pass, in the order tried.</summary>
        private static IEnumerable<FlowProofCandidate> Needed(TestState test) => test.Candidates.Where(candidate => candidate.Verdict == FlowProofCandidateVerdicts.Needed);

        /// <summary>
        /// Tries <paramref name="tests"/> without <paramref name="theirs"/>'s folded changes - the tree's copy without them,
        /// built and run twice - each told whether the item is needed to make it red; answers whether the tree may hold any
        /// of those changes: every time but where a whole view took none out (<see cref="NothingTaken"/>), which shows the
        /// tree holds none. A view that could not be made, or not whole, shows nothing of what the tree holds of them, so
        /// the item is taken out wherever the needed items' changes are weighed alone, and a doubt of it leaves that untold.
        /// </summary>
        private async Task<bool> TryAsync(ItemOwnChanges theirs, IReadOnlyList<TestState> tests, string name, CancellationToken cancellationToken)
        {
            var item = theirs.Item;
            var (view, untold) = await ViewAsync([theirs], "those", cancellationToken).ConfigureAwait(false);

            if ((untold ?? NothingTaken(view!, $"{name}'s")) is { } why)
            {
                Candidate(tests, item, name, FlowProofVerdicts.Untold, why, known: false);
                return untold is not null;
            }

            var known = Known(theirs, view!);
            var first = new Dictionary<TestState, string>();
            var second = new Dictionary<TestState, string>();
            var otherwise = new Dictionary<TestState, string>();
            var stopped = new Dictionary<TestState, string?>();

            await WithoutAsync(
                    view!.Copy,
                    tests,
                    (test, outcome) => (first[test], stopped[test]) = (outcome, test.StoppedBy),
                    (test, outcome) => (second[test], stopped[test]) = (outcome, stopped.GetValueOrDefault(test) ?? test.StoppedBy),
                    test => otherwise[test] = OtherBuildError(test, $"without {name}'s changes"),
                    $"without {name}'s folded changes",
                    cancellationToken)
                .ConfigureAwait(false);

            foreach (var test in tests)
            {
                var without = first.GetValueOrDefault(test);
                var again = second.GetValueOrDefault(test);
                var built = test.Leg.Build;
                var (verdict, said) = otherwise.TryGetValue(test, out var other)
                    ? (FlowProofVerdicts.Untold, other)
                    : Both(without, again) switch
                    {
                        AgainOutcomes.Passed => (FlowProofCandidateVerdicts.Needed, built ? $"it built without {name}'s changes" : $"it passed without {name}'s changes, twice"),
                        AgainOutcomes.Red => (FlowProofCandidateVerdicts.NotNeeded, built ? $"its build failed without {name}'s changes too" : $"it was red without {name}'s changes too, twice"),
                        FlowProofVerdicts.Changing => (FlowProofVerdicts.Changing, $"without {name}'s changes it passed once and was red once"),
                        _ => (FlowProofVerdicts.Untold, WithoutWhy($"{name}'s", without, again) + AndWhy(stopped.GetValueOrDefault(test))),
                    };

                test.AddCandidate(new FlowProofCandidate(item, name, verdict, said, known, without, again));
            }

            return true;
        }

        /// <summary>Marks each of <paramref name="tests"/> as tried without <paramref name="item"/> to one end, for all of them.</summary>
        private static void Candidate(IEnumerable<TestState> tests, string item, string name, string verdict, string why, bool known)
        {
            foreach (var test in tests)
            {
                test.AddCandidate(new FlowProofCandidate(item, name, verdict, why, known, null, null));
            }
        }

        /// <summary>
        /// Those of <paramref name="tests"/> the copy can tell of: each run once in the copy with every change still in it, all
        /// together, built there, and red there as it was in the step's tree. Every other is told why no copy tells who broke it
        /// (<see cref="TestState.Untold"/>): it was not so there (<see cref="Distrust"/>), or that copy could not be made, which is
        /// said as what it is.
        /// </summary>
        private async Task<IReadOnlyList<TestState>> TrustedAsync(IReadOnlyList<TestState> tests, CancellationToken cancellationToken)
        {
            var (view, untold) = await ViewAsync([], string.Empty, cancellationToken).ConfigureAwait(false);

            if (untold is not null)
            {
                foreach (var test in tests)
                {
                    test.Untold = untold;
                }

                return [];
            }

            const string Why = "in the copy with every change still in it, to tell whether the copy can be trusted";
            var legs = tests.Select(test => test.Leg).Distinct().ToList();

            void Told(TestState test, string came) => (test.InCopy, test.Untold) = (came, Distrust(test, came));

            await RunAsync(view!.Copy, [.. legs.Where(leg => leg.Build)], build: true, skipBuild: false, $"{Why}: its build", Told, cancellationToken, tests).ConfigureAwait(false);
            await RunAsync(view.Copy, [.. legs.Where(leg => !leg.Build)], build: false, skipBuild: false, $"{Why}, built there", Told, cancellationToken, tests).ConfigureAwait(false);

            return [.. tests.Where(test => test.Untold is null)];
        }

        /// <summary>Whether a copy may tell of <paramref name="without"/>: something of it can be taken out, and no doubt of it leaves the view untold whatever it holds.</summary>
        private static bool Tellable(ItemOwnChanges without) => without.Sides.Count > 0 && without.Doubts.Count == 0;

        /// <summary>
        /// Why a view tells nothing of the changes it took out, where it took none out: none of them is in this tree, so a
        /// test red there is told nothing by taking them out, and nobody is named by it - the one rule of the item's own
        /// changes and of each other item's. Null where it took some out.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="whose">Whose changes, as a possessive.</param>
        private static string? NothingTaken(RerunView view, string whose)
            => view.TakenOut.Count == 0 ? $"nothing of {whose} changes is in this tree, so taking them out tells nothing" : null;

        /// <summary>
        /// Whether all <paramref name="view"/> took out of the tree is known to be <paramref name="without"/>'s own. What a
        /// view that took nothing out tells is decided by <see cref="NothingTaken"/> alone, before this is read: untold,
        /// naming no one.
        /// </summary>
        private static bool Known(ItemOwnChanges without, RerunView view)
        {
            var taken = view.TakenOut.ToHashSet(StringComparer.Ordinal);

            return without.Sides.Where(side => taken.Contains(side.Path)).All(side => side.OwnerKnown);
        }

        /// <summary>
        /// The copy brought to a view of the step's tree without the changes of each of <paramref name="without"/> at once -
        /// <paramref name="whose"/>, as a possessive - or whole, every change still in it, where none is given; and why it is not the tree without them where it is not: a path not
        /// taken out, something of them not told, a copy not made. A copy whose making a refusal of the run stopped - a place
        /// the walk could not see past among them - is raised, and ends the step (<see cref="KnownCauses.RefusalOfTheRun"/>).
        /// </summary>
        private async Task<(RerunView? View, string? Untold)> ViewAsync(IReadOnlyList<ItemOwnChanges> without, string whose, CancellationToken cancellationToken)
        {
            RerunView view;
            var which = without.Count == 0 ? "with every change still in it" : $"without {whose} changes";

            try
            {
                var commit = await owner._git.ResolveCommitAsync(ask.Tree, "HEAD", cancellationToken).ConfigureAwait(false);

                if (commit is null)
                {
                    return (null, "the tree stands on no commit, so no copy of it could be made");
                }

                view = await owner._copies.ViewAsync(layout, ask.Context.Layout.MainCheckoutRoot, ask.Tree, ask.Agent, commit, without, AnchorIdRules.From(ask.Context.Config.Anchors), cancellationToken, ask.Room).ConfigureAwait(false);
            }
            catch (Exception refused) when (refused is ProgramStartException || (KnownCauses.Answerable(refused) && KnownCauses.RefusalOfTheRun(refused) is null))
            {
                // A copy git could not make tells nothing of the tree without them; one whose making a refusal of the run
                // stopped - a place the walk could not see past among them (13) - is the harness unable to prove, never a
                // verdict: it ends the step.
                return (null, $"the copy {which} could not be made: {HarnessException.CauseOf(refused).TrimEnd('.')}");
            }

            _views.Add(new FlowProofView(without.Count == 0 ? null : without[0].Item, view.Copy, view.TakenOut, view.Untaken, view.Untold) { Also = [.. without.Skip(1).Select(theirs => theirs.Item)] });
            Keep(ended: false);

            if (view.Whole)
            {
                return (view, null);
            }

            var why = string.Join(
                "; ",
                [
                    .. view.Untaken.Select(untaken => $"'{untaken.Path}' could not be {(without.Count == 0 ? "copied" : "taken out")}: {untaken.Why}"),
                    .. view.Untold is { } untold ? new[] { untold } : [],
                ]);

            return (view, $"the tree {which} could not be made: {why}");
        }

        /// <summary>
        /// Runs <paramref name="tests"/> twice in the copy <paramref name="copy"/>: built there, then on that build - a leg
        /// whose one red test is its build built once, its second run not run, and told <paramref name="otherwise"/> where
        /// its build failed there with another first error than in the step's tree (<see cref="SameError"/>).
        /// </summary>
        private async Task WithoutAsync(string copy, IReadOnlyList<TestState> tests, Action<TestState, string> first, Action<TestState, string> second, Action<TestState> otherwise, string why, CancellationToken cancellationToken)
        {
            var legs = tests.Select(test => test.Leg).Distinct().ToList();
            var built = legs.Where(leg => leg.Build).ToList();
            var tested = legs.Where(leg => !leg.Build).ToList();

            await RunAsync(
                    copy,
                    built,
                    build: true,
                    skipBuild: false,
                    $"{why}: its build",
                    (test, came) =>
                    {
                        if (came == AgainOutcomes.Red && !SameError(test.Leg.FirstError, test.BuildError))
                        {
                            otherwise(test);
                        }

                        first(test, came);
                        second(test, FlowProofOutcomes.NotRun);
                    },
                    cancellationToken,
                    tests)
                .ConfigureAwait(false);
            await RunAsync(copy, tested, build: false, skipBuild: false, $"{why}, built there", first, cancellationToken, tests).ConfigureAwait(false);
            await RunAsync(copy, tested, build: false, skipBuild: true, $"{why}, once more on that build", second, cancellationToken, tests).ConfigureAwait(false);
        }

        /// <summary>
        /// One run of <paramref name="legs"/> in <paramref name="tree"/>, each asked of its red tests among
        /// <paramref name="only"/> (every one of them where none is given), each test told how it came out - and given the
        /// unit the run's listing holds it in, where the run that named it red named none, and of a leg built alone the
        /// first error its build met; nothing run where no leg is given. Its ledger is kept under the proof's records, and
        /// the proof written as it ends.
        /// </summary>
        private async Task RunAsync(string tree, IReadOnlyList<LegState> legs, bool build, bool skipBuild, string why, Action<TestState, string> told, CancellationToken cancellationToken, IReadOnlyList<TestState>? only = null)
        {
            var among = only?.ToHashSet();
            var asked = legs
                .Select(leg => (Leg: leg, Tests: leg.Tests.Where(test => among is null || among.Contains(test)).ToList()))
                .Where(leg => leg.Tests.Count > 0)
                .ToList();

            if (asked.Count == 0)
            {
                return;
            }

            var number = _runs.Count + 1;
            var kept = Path.Combine(records, number.ToString(CultureInfo.InvariantCulture));
            var asks = asked.ToDictionary(leg => leg.Leg.Leg, leg => leg.Leg.AsRan ?? new AgainAsk([.. leg.Tests.Select(test => test.Named!)]), StringComparer.Ordinal);

            _runs.Add(new FlowProofRun(number, tree, why, [.. asks.Keys], build, skipBuild, kept));

            LegRunResult? result;
            string? nothing = null;

            try
            {
                result = await run(new RedRun(tree, asks, build, skipBuild, kept), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception raised) when ((KnownCauses.Answerable(raised) || raised is ProgramStartException)
                && (Unanswered.Ending(raised) is not null
                    || raised is HarnessException { ExitCode: HarnessExit.HostUnavailable }
                    || (KnownCauses.Answerable(raised) && raised is HarnessException { PathTooLong: true })
                    || (tree != ask.Tree && KnownCauses.RefusalOfTheRun(raised) is null)))
            {
                // The machine did not answer what the run was asked with, the host its legs run on was lost or a leg's copy is too deep for this machine, whichever tree they
                // run in, or the copy could not be made where its legs run: nothing is known of any test there, and each is told so - never as red or
                // passed. A refusal of the run ends the step, as one of the copy's making does (ViewAsync).
                result = null;
                nothing = HarnessException.CauseOf(raised).TrimEnd('.');
                _runs[^1] = _runs[^1] with { Why = $"{why}; nothing of it ran: {nothing}" };
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Each leg's line, and each test its run again said, read once.
            var lines = (result?.Report.Lines ?? []).GroupBy(line => line.Leg, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

            foreach (var (leg, tests) in asked)
            {
                var line = lines.GetValueOrDefault(leg.Leg);
                var failed = FailuresOf(line);
                var said = (line?.Again ?? []).GroupBy(again => again.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

                foreach (var test in tests)
                {
                    var again = leg.Whole ? null : said.GetValueOrDefault(test.Name);

                    test.Unit ??= again?.Unit;

                    var came = CameOf(line, again, leg.Whole, leg.Build);

                    test.BuildError = build || came == FlowProofOutcomes.Unbuilt ? line?.Digest?.First : null;
                    test.FailedNow = came == AgainOutcomes.Red ? failed.GetValueOrDefault(test.Name) ?? [] : [];

                    test.StoppedBy = came == FlowProofOutcomes.Stopped ? nothing ?? Ended(line) : null;
                    told(test, came);
                }
            }

            Keep(ended: false);
        }

        /// <summary>The proof as it stands, written whole over the step's <c>proof.json</c>.</summary>
        private FlowProof Keep(bool ended)
        {
            var proof = new FlowProof(FlowProof.CurrentSchema, ask.Instance, ask.Attempt, _item, [.. _legs.Select(leg => leg.Proved(ended))])
            {
                ItemSaid = _itemSaid,
                Ended = ended,
                Runs = [.. _runs],
                Views = [.. _views],
            };

            owner._fileSystem.CreateDirectory(ask.Directory);
            owner._store.WriteProof(file, proof);
            return proof;
        }
    }

    /// <summary>
    /// Whether a leg red at its build failed in the copy as it failed in the step's tree: the same first error, its code in
    /// its file - of a tool that gives it no code, its message - as each build's digest gives it (<see cref="ResultDigest.First"/>).
    /// Never where either's is not known.
    /// </summary>
    private static bool SameError(Diagnostic? tree, Diagnostic? copy)
        => tree is not null && copy is not null && string.Equals(tree.Code, copy.Code, StringComparison.Ordinal) && string.Equals(tree.File, copy.File, StringComparison.Ordinal)
            && (tree.Code is not null || string.Equals(tree.Message, copy.Message, StringComparison.Ordinal));

    /// <summary>
    /// Why <paramref name="test"/> - a leg red at its build, whose build failed in the copy <paramref name="which"/> too
    /// - is not told by it: that build failed with another first error than the step's tree's, or either's is not known
    /// (<see cref="SameError"/>), so the copy's build may fail for a reason of its own; both errors are named.
    /// </summary>
    private static string OtherBuildError(TestState test, string which)
        => $"its build failed {which} too, but {(test.BuildError is { } copy ? $"there its first error is {ErrorSaid(copy)}" : "no first error of that build is known")}, and {(test.Leg.FirstError is { } tree ? $"in the step's tree {ErrorSaid(tree)}" : "none of its build's in the step's tree is known")}: the copy's build may fail for a reason of its own";

    /// <summary>
    /// Why the copy cannot tell who broke <paramref name="test"/>, which came out <paramref name="came"/> in it with every
    /// change still in it; null where it can: the test was red there as in the step's tree - a build by the same first error
    /// (<see cref="SameError"/>), a named test by a failure of the kind its tree's runs reported (<see cref="FailureKind"/>), or,
    /// where a run of either says nothing of how it failed, red alone. One that did not build there, or whose run stopped, is said as that, for
    /// neither is an outcome of the test; any other may need a file git ignores, of which the copy holds none, or does not fail
    /// every time - and a test red twice in its own tree speaks for the first.
    /// </summary>
    private static string? Distrust(TestState test, string came)
    {
        const string Whole = "in a copy of this tree with every change still in it";

        if (came == FlowProofOutcomes.Unbuilt)
        {
            return $"{Whole}, its leg did not build{(test.BuildError is { } error ? $", its first error {ErrorSaid(error)}" : string.Empty)}, so no copy tells who broke it";
        }

        if (came == FlowProofOutcomes.Stopped)
        {
            return $"{Whole}, its run told nothing of it{AndWhy(test.StoppedBy)}, so no copy tells who broke it";
        }

        string there;

        if (came != AgainOutcomes.Red)
        {
            there = test.Leg.Build ? "it built" : came == AgainOutcomes.Passed ? "it passed" : $"it was {Words(came)}";
        }
        else if (test.Leg.Build)
        {
            if (test.Leg.FirstError is null || test.BuildError is null || SameError(test.Leg.FirstError, test.BuildError))
            {
                return null;
            }

            return $"{OtherBuildError(test, Whole)}, so the copy is not trusted to tell who broke it and nobody is blamed: it may need a file git ignores, of which the copy holds none";
        }
        else if (test.FailedNow.Count == 0 || test.FailedInTree.Count == 0 || test.FailedInTree.Overlaps(test.FailedNow))
        {
            return null;
        }
        else
        {
            there = $"it failed otherwise - {Kinds(test.FailedNow)}, and in its own tree {Kinds(test.FailedInTree)}";
        }

        return $"{Whole}, {there}, so the copy is not trusted to tell who broke it and nobody is blamed: it may need a file git ignores, of which the copy holds none, or it does not fail every time"
            + (test.Again == AgainOutcomes.Red ? " - it was red a second time in its own tree, which speaks for the ignored file" : string.Empty);

        static string Kinds(IEnumerable<FailureKind> kinds) => ReportText.Listed(kinds.Select(kind => kind.Said()), "and");
    }

    /// <summary>
    /// How a test failed, as its run's report says it and as a run of the same code in another place says it again: its outcome,
    /// the type of what it threw and where in the tree - never its message, which may hold a time or a path.
    /// </summary>
    private readonly record struct FailureKind(string Outcome, string? Thrown, string? File, int? Line)
    {
        /// <summary>Whether it ended at a time limit: its runner says so, or what it threw is an error of that name, which every language here spells so.</summary>
        public bool TimedOut => Outcome == "timedOut" || Thrown is { } type && (type.EndsWith("TimeoutException", StringComparison.Ordinal) || type.EndsWith("TimeoutError", StringComparison.Ordinal));

        /// <summary>The kind as a clause says it.</summary>
        public string Said() => $"{Outcome}{(Thrown is null ? string.Empty : $" by {Thrown}")}{(File is null ? string.Empty : $" at '{File}'{(Line is { } line ? $" line {line.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}")}";
    }

    /// <summary>
    /// How each test <paramref name="line"/>'s digest says failed did, by every name a red test may be given there: its id, and
    /// its class and its name. Read once for all the leg's tests.
    /// </summary>
    private static Dictionary<string, List<FailureKind>> FailuresOf(LedgerLine? line)
        => LegFailures.ByName(line).ToDictionary(
            named => named.Key,
            named => named.Value.Select(found => new FailureKind(found.Failure.Outcome, found.Failure.Exception?.Type, found.Failure.File, found.Failure.Line)).ToList(),
            StringComparer.Ordinal);

    /// <summary>How a build's first error is said: its code, and the file it names.</summary>
    private static string ErrorSaid(Diagnostic error)
        => $"{error.Code ?? "an error with no code"}{(error.File is { } path ? $" in '{path}'" : ", naming no file")}";

    /// <summary>
    /// What the names one entry of the run's record of affected tests gives every leg (<see cref="FlowAffectedTests.Everywhere"/>)
    /// chose of a leg's units in the gate's own run, as that run's listing of the leg found them
    /// (<see cref="AffectedLeg.NamedUnits"/>, <see cref="AffectedLeg.Unlisted"/>): the units they chose, and whether any is a
    /// name of which that is not known - the line kept no choice of the leg, or its listing did not find that name. Told once
    /// for each line's choice it is asked of, by that choice itself - never by the leg's name, so two lines of one leg each
    /// answer by their own - however many red tests of the leg ask: a step for each name and each unit it chose
    /// (<see cref="Work.Step"/>), linear in them. A memo of the entry, kept apart from what the entry is.
    /// </summary>
    /// <param name="names">The names the entry gives every leg, each once.</param>
    internal sealed class NamesGivenEveryLeg(IReadOnlySet<string> names)
    {
        private static readonly IReadOnlySet<string> NoUnits = new HashSet<string>(StringComparer.Ordinal);

        private readonly Dictionary<IReadOnlyDictionary<string, IReadOnlyList<string>>, (IReadOnlySet<string> Units, bool Unknown)> _told = new(ReferenceEqualityComparer.Instance);

        /// <summary>The names the entry gives every leg, each once.</summary>
        public IReadOnlySet<string> Names { get; } = names;

        /// <summary>
        /// What the names chose of the units of a leg whose line's choice found <paramref name="chose"/>: each name with the
        /// units it chose, a name the listing held nothing for choosing none (<see cref="LegState.NamesChose"/>); none where
        /// the line kept no choice, so that each name is one of which it is not known.
        /// </summary>
        /// <param name="chose">What each name the line's listing found chose, by the name as given; <see langword="null"/> where it kept no choice.</param>
        public (IReadOnlySet<string> Units, bool Unknown) On(IReadOnlyDictionary<string, IReadOnlyList<string>>? chose)
        {
            if (chose is null)
            {
                return (NoUnits, Names.Count > 0);
            }

            if (_told.TryGetValue(chose, out var told))
            {
                return told;
            }

            var units = new HashSet<string>(StringComparer.Ordinal);
            var unknown = false;

            foreach (var name in Names)
            {
                Work.Step();

                if (!chose.TryGetValue(name, out var chosen))
                {
                    unknown = true;
                    continue;
                }

                foreach (var unit in chosen)
                {
                    Work.Step();
                    units.Add(unit);
                }
            }

            return _told[chose] = (units, unknown);
        }
    }

    /// <summary>
    /// The work items other than the step's own whose entries of the run's record of affected tests may have selected a red
    /// test: those <see cref="FlowAffectedOnLeg"/> finds, each read whole the first time it is (<see cref="Selector"/>) and
    /// never again, and none read for a test no entry of it may have selected.
    /// </summary>
    /// <param name="kept">The record's entries.</param>
    /// <param name="items">The run's work items, as they stood with them.</param>
    /// <param name="item">The work item of the step whose red tests are proved; null for a step of none.</param>
    private sealed class Selectors(FlowAffectedKept kept, FlowItems items, string? item)
    {
        private readonly string? _own = item is null ? null : items.ItemOf(item);
        private readonly Dictionary<string, Selector> _read = new(StringComparer.Ordinal);

        /// <summary>What finds the entries of each red leg, by the leg itself: two lines of one leg each answer by their own.</summary>
        private readonly Dictionary<LegState, FlowAffectedOnLeg> _onLeg = new(ReferenceEqualityComparer.Instance);

        /// <summary>How the work item <paramref name="item"/> is said: as its entries name it, where it is another than the step's own and keeps any.</summary>
        /// <param name="item">The item.</param>
        public string NameOf(string item)
            => items.ItemOf(item) is { } owner && owner != _own && kept.PlacesOf(owner, items).Count > 0 ? Of(owner).Name : FlowAffectedTests.ItemSaid(items.Ids.Said(item), null);

        /// <summary>Each other item an entry of which may have selected <paramref name="test"/>, in the order the record first holds an entry of each.</summary>
        /// <param name="test">The test.</param>
        public IReadOnlyList<Selector> MaySelect(TestState test)
        {
            if (!_onLeg.TryGetValue(test.Leg, out var onLeg))
            {
                _onLeg.Add(test.Leg, onLeg = kept.On(test.Leg.Leg, test.Leg.NamesChose));
            }

            return
            [
                .. onLeg.MaySelect(test.Unit, test.Name, itself: test.Leg.Whole)
                    .Select(entry => entry.OwnerAmong(items))
                    .OfType<string>()
                    .Where(owner => owner != _own)
                    .Distinct(StringComparer.Ordinal)
                    .Select(Of)
                    .OrderBy(selector => selector.Place),
            ];
        }

        private Selector Of(string owner)
        {
            if (!_read.TryGetValue(owner, out var selector))
            {
                _read.Add(owner, selector = Selector.Of(owner, kept, items));
            }

            return selector;
        }
    }

    /// <summary>
    /// One other work item's entries of the run's record of affected tests, read once for every red test: what each chose
    /// on each leg, by unit, the units each gives every leg, and the results each keeps - so what selected a test, and how
    /// it came out in the item's own run, is looked up and never searched for again.
    /// </summary>
    private sealed class Selector
    {
        /// <summary>The item whose units its entries hold, as the run's steps read it now (<see cref="FlowAffectedTests.OwnerAmong"/>).</summary>
        public required string Item { get; init; }

        /// <summary>How the item is said: by the name a step of it filled its <c>affected</c> with, where one did.</summary>
        public required string Name { get; init; }

        /// <summary>Where the first of its entries stands in the record's order.</summary>
        public required long Place { get; init; }

        /// <summary>Its entries, its choice first.</summary>
        private IReadOnlyList<Kept> Entries { get; init; } = [];

        /// <summary>The item <paramref name="owner"/>, with every entry the run's record keeps for it.</summary>
        /// <param name="owner">The item, as the run's work items name it, of which the record keeps an entry.</param>
        /// <param name="record">The record's entries.</param>
        /// <param name="items">The run's work items, by whose instances the item is said.</param>
        public static Selector Of(string owner, FlowAffectedKept record, FlowItems items)
        {
            var places = record.PlacesOf(owner, items);
            var kept = record.At(places).OrderBy(entry => entry.Chosen ? 0 : 1).ToList();

            return new Selector
            {
                Item = owner,
                Place = places.Min,
                Name = FlowAffectedTests.ItemSaid(items.Ids.Said(owner), kept.Select(entry => entry.ItemName).FirstOrDefault(named => named is { Length: > 0 })),
                Entries = [.. kept.Select(Kept.Of)],
            };
        }

        /// <summary>
        /// Whether an entry of it may have chosen units of <paramref name="test"/>'s leg that no listing ties the test to
        /// (<see cref="Kept.ChoseUnitsOf"/>), so whether it selected the test is not known.
        /// </summary>
        public bool ChoseUnitsOf(TestState test) => Entries.Any(entry => entry.ChoseUnitsOf(test));

        /// <summary>
        /// Why whether it selected <paramref name="test"/> is not known, where an entry of it ran the test's leg under a filter
        /// as a person wrote it, given its runner as written, and kept no listing of that leg - a step's own filter under
        /// <c>filterFrom: named</c> with no names beside it - and that run's reports name not it, and may not name every test
        /// it ran (<see cref="FlowAffectedResults.UnderFilter"/>); null where none did so. Never where that leg's line listed
        /// what it was given, whose listing tells what the filter selected.
        /// </summary>
        /// <param name="test">The test.</param>
        public string? FilterUnknown(TestState test) => Entries.Select(entry => entry.FilterUnknown(test)).FirstOrDefault(why => why is not null);

        /// <summary>
        /// Whether an entry of it leaves <paramref name="test"/>'s leg whole at the gate though it did not select the test
        /// (<see cref="Kept.WholeAtGate"/>), so whether it selected the test is not known.
        /// </summary>
        public bool WholeAtGate(TestState test) => Entries.Any(entry => entry.WholeAtGate(test));

        /// <summary>
        /// Why each entry of it leaves <paramref name="test"/>'s leg whole at the gate (<see cref="Kept.WholeBecause"/>), in
        /// its order, each said after the entry's own name.
        /// </summary>
        public IEnumerable<string> WholeBecause(TestState test) => Entries.SelectMany(entry => entry.WholeBecause(test));

        /// <summary>
        /// Whether each entry of it whose selection of <paramref name="test"/> is not known - one that may have chosen units of
        /// its leg (<see cref="Kept.ChoseUnitsOf"/>), whose filter's run may not report every test
        /// (<see cref="Kept.FilterUnknown"/>), or that leaves its leg whole at the gate (<see cref="Kept.WholeAtGate"/>) - kept
        /// runs of the test's leg in each of which the test itself passed or did not
        /// run - each run came out passed, or red naming only other tests red - and passed in one, its runs read by the one rule
        /// of a test's own outcome in a run, not known no pass - the leg itself, where it is the one red test, as each run came
        /// out (<see cref="FlowAffectedResults.PassedOn"/>): how the test came out there if it selected it.
        /// </summary>
        /// <param name="test">The test.</param>
        public bool PassedOn(TestState test)
            => Entries.Where(entry => entry.ChoseUnitsOf(test) || entry.FilterUnknown(test) is not null || entry.WholeAtGate(test)).All(entry => entry.Results.PassedOn(test.Leg.Leg, test.Name, itself: test.Leg.Whole));

        /// <summary>
        /// What it selected of <paramref name="test"/>'s leg that holds it, read from every entry of the run's record kept
        /// for it: what its test steps chose, and the units a step of it kept under the key it filled - the choice first: the
        /// leg whole, the test's unit by what chose it, the unit named for the item, or - where the leg itself is the one red
        /// test - any unit of the leg; with how the test came out in the newest of the item's own test steps that ran it,
        /// whichever entry keeps it (<see cref="FlowAffectedResults.RanOf"/>), the newest by the record's own order
        /// (<see cref="FlowAffectedResult.Order"/>), never by a clock. Null where none selected it: one reach for each item,
        /// however many entries it keeps.
        /// </summary>
        public FlowProofReach? Reach(TestState test)
        {
            if (Entries.Select(entry => entry.Selected(test, Item, Name)).FirstOrDefault(found => found is not null) is not { } reach)
            {
                return null;
            }

            return Entries.Select(entry => entry.Results.RanOf(test.Leg.Leg, test.Unit, test.Name, itself: test.Leg.Whole)).OfType<FlowAffectedResult>().MaxBy(ran => ran.Order) is { } own
                ? reach with { Came = own.Came, Verdict = own.Verdict, By = own.By, Why = own.Why }
                : reach;
        }

        /// <summary>What one entry chose on one leg, its units by name.</summary>
        private sealed record Chose(AffectedLeg Leg, IReadOnlyDictionary<string, AffectedUnit> Units);

        /// <summary>
        /// One entry, read once: the names it gives every leg, with what they chose of each leg in the gate's own run, told
        /// once for each line's choice (<see cref="NamesGivenEveryLeg"/>); what each leg listed or chose of it - a work item's
        /// choice and a step's filter's units alike, one shape - and its results, those of each leg it ran under a filter as a
        /// person wrote it given its runner as written among them.
        /// Read, never compared: a class, so the memo it holds is no part of what it is.
        /// </summary>
        private sealed class Kept(NamesGivenEveryLeg everywhere, IReadOnlyDictionary<string, Chose> legs, FlowAffectedResults results, FlowAffectedTests entry)
        {
            /// <summary>The entry it reads, whose own rule says which legs the gate runs whole for it (<see cref="FlowAffectedTests.WholeOn"/>).</summary>
            private FlowAffectedTests Entry { get; } = entry;

            /// <summary>The names it gives every leg, with what they chose of each leg in the gate's own run.</summary>
            public NamesGivenEveryLeg Everywhere { get; } = everywhere;

            /// <summary>What each leg listed or chose of it, by the leg's name.</summary>
            public IReadOnlyDictionary<string, Chose> Legs { get; } = legs;

            /// <summary>Its results, read by the leg and the test.</summary>
            public FlowAffectedResults Results { get; } = results;

            // A name given every leg selects what a listing of the leg found it to be - a unit's name or a test's, the one
            // matcher a listing uses (AffectedTests.Finding): the entry's own listing of the leg, where it kept one, whose
            // choice holds the units the names chose; else the gate's own listing of the leg, which found every name given
            // every leg in its run (LegState.NamesChose), and in which a name that is the red test's unit's own is that unit.
            // A filter as a person wrote it selects what its own listing selected - the units a leg's line holds under it
            // (AffectedSources.Filter), found by their names among what the leg listed, whoever's step listed it - and is
            // never matched to a unit as text: one given its runner as written on a leg no line of the entry listed selects
            // the tests its run there reported (UnderFilter).
            public static Kept Of(FlowAffectedTests entry) => new(
                new NamesGivenEveryLeg(entry.Everywhere.ToHashSet(StringComparer.Ordinal)),
                (entry.Legs ?? [])
                    .GroupBy(leg => leg.Leg, StringComparer.Ordinal)
                    .ToDictionary(
                        group => group.Key,
                        group => new Chose(group.First(), group.First().Units.GroupBy(unit => unit.Name, StringComparer.Ordinal).ToDictionary(units => units.Key, units => units.First(), StringComparer.Ordinal)),
                        StringComparer.Ordinal),
                entry.Results,
                entry);

            /// <summary>
            /// What it selected of <paramref name="test"/>'s leg that holds it, for <paramref name="item"/> - on a leg it listed
            /// nothing of, the test its run under a filter as a person wrote it reported, or any where the leg itself is the one
            /// red test; null where it selected nothing of it.
            /// </summary>
            public FlowProofReach? Selected(TestState test, string item, string name)
            {
                if (Legs.TryGetValue(test.Leg.Leg, out var chosen))
                {
                    // Its own listing of the leg, kept as its choice, alone says what it selected there.
                    return chosen switch
                    {
                        { Leg.Whole: true } => new FlowProofReach(item, name, WholeSource, []),
                        _ when test.Leg.Whole && chosen.Leg.Units.Count > 0 => new FlowProofReach(item, name, UnitsSource, []),
                        _ when test.Unit is { } held && chosen.Units.TryGetValue(held, out var picked) && picked.RunsTest(test.Name) => new FlowProofReach(item, name, picked.Source, picked.Path),
                        _ => null,
                    };
                }

                // It listed nothing of the leg: the names it gives every leg, by the gate's own listing of it, or the tests its
                // run under a filter as a person wrote it reported.
                var units = Everywhere.On(test.Leg.NamesChose).Units;

                return test switch
                {
                    { Leg.Whole: true } when units.Count > 0 => new FlowProofReach(item, name, UnitsSource, []),
                    { Unit: { } unit } when Everywhere.Names.Contains(unit) || units.Contains(unit) => new FlowProofReach(item, name, AffectedSources.Named, []),
                    _ when UnderFilter(test) is { Selected: true } => new FlowProofReach(item, name, test.Leg.Whole ? UnitsSource : AffectedSources.Filter, []),
                    _ => null,
                };
            }

            /// <summary>
            /// Whether it may have chosen units of <paramref name="test"/>'s leg that no listing ties the test to: where it kept
            /// its own listing of the leg, that listing says it - units of it chosen there, by its changes or by the names it
            /// gives every leg, which a test no listing named the unit of, or the leg itself, may be in; where it kept none, a
            /// name it gives every leg that the gate's own listing of the leg did not say the units of, which may be any, or,
            /// for a test no listing named the unit of, one that chose units there. Asked only of a test no entry selected
            /// (<see cref="Selected"/>), so never of a leg it ran whole, which selected every test of it; never where it
            /// leaves the test's leg whole at the gate (<see cref="WholeAtGate"/>), which says it.
            /// </summary>
            public bool ChoseUnitsOf(TestState test)
                => !WholeAtGate(test) && (Legs.TryGetValue(test.Leg.Leg, out var chosen) ? test.Unit is null && chosen.Leg.Units.Count > 0
                    : Everywhere.Names.Count > 0 && Everywhere.On(test.Leg.NamesChose) is var (units, unknown) && (unknown || (test is { Unit: null, Leg.Whole: false } && units.Count > 0)));

            /// <summary>
            /// Why whether it selected <paramref name="test"/> is not known: on a leg it listed nothing of, its run under a
            /// filter as a person wrote it did not report it, and may not have reported every test it ran; null otherwise,
            /// and where it leaves the test's leg whole at the gate (<see cref="WholeAtGate"/>), which says it. Asked only of a
            /// test nothing selected (<see cref="Selected"/>), and of the same answer.
            /// </summary>
            public string? FilterUnknown(TestState test)
                => Legs.ContainsKey(test.Leg.Leg) || WholeAtGate(test) ? null : UnderFilter(test) is { Selected: false, Unknown: { } why } ? why : null;

            /// <summary>
            /// Whether the gate runs <paramref name="test"/>'s leg whole for it, by the entry's own rule
            /// (<see cref="FlowAffectedTests.WholeOn"/>) of its choice of the leg: its step ran every test of its legs, or its
            /// item's choice keeps none on the leg or owes it one - so whether it selected the test is not known. Asked only of
            /// a test nothing selected (<see cref="Selected"/>): a leg it ran whole is kept as its whole choice, which selected
            /// every test of it, and an owed leg's earlier choice selects what it held.
            /// </summary>
            public bool WholeAtGate(TestState test) => WholeBecause(test).Count > 0;

            /// <summary>
            /// Why the gate runs <paramref name="test"/>'s leg whole for it, each said after its own name, by the entry's own
            /// rule and words (<see cref="FlowAffectedTests.WholeOnSaid"/>), as the gate's line says it; none where it does not
            /// (<see cref="WholeAtGate"/>).
            /// </summary>
            public IReadOnlyList<string> WholeBecause(TestState test) => Entry.WholeOnSaid(Legs.TryGetValue(test.Leg.Leg, out var chosen) ? chosen.Leg : null);

            /// <summary>
            /// What its runs of <paramref name="test"/>'s leg under a filter as a person wrote it say of the test
            /// (<see cref="FlowAffectedResults.UnderFilter"/>): whether one reported it - of a leg whose one red test is the leg
            /// itself, whether one reported any test - and where none did, why that is not known. The one question
            /// <see cref="Selected"/> and <see cref="FilterUnknown"/> both ask.
            /// </summary>
            private (bool Selected, string? Unknown)? UnderFilter(TestState test) => Results.UnderFilter(test.Leg.Leg, test.Leg.Whole ? null : test.Name);
        }
    }

    /// <summary>One red leg as its proof goes: whether it named its red tests, and whether its one red test is its build.</summary>
    private sealed class LegState
    {
        public required string Leg { get; init; }

        /// <summary>Why the leg itself is its one red test; null where its run named its red tests.</summary>
        public string? WholeWhy { get; init; }

        public bool Whole => WholeWhy is not null;

        /// <summary>Why its run may have failed beyond the red tests it named, as its line says it; null where it named none, or its failure is theirs alone.</summary>
        public string? Beyond { get; init; }

        /// <summary>Whether its one red test is its build: its run named no test and read no report.</summary>
        public bool Build { get; init; }

        /// <summary>The first error its build met in the step's own run, as the build's digest gives it; null where none is known.</summary>
        public Diagnostic? FirstError { get; init; }

        /// <summary>
        /// Where the leg itself is its one red test, the ask that runs it again as its run ran it (<see cref="AgainAsk.AsRan"/>):
        /// never more of it than that run ran, so a red elsewhere in the leg never stands for it. Null where its run named its red tests.
        /// </summary>
        public AgainAsk? AsRan { get; init; }

        public List<TestState> Tests { get; } = [];

        /// <summary>
        /// What each name given every leg chose of the leg's units in this run, as its own listing of the leg found it
        /// (<see cref="AffectedLeg.NamedUnits"/>) - a name it lists nothing for (<see cref="AffectedLeg.Unlisted"/>) chose
        /// none - by the name as given; a name absent is one of which that is not known. Null where its line kept no choice.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>>? NamesChose { get; init; }

        /// <summary>The strategy its units were listed by, which says what a test its runner reports is listed as; null where none is known.</summary>
        public ITestShardStrategy? Listing { get; init; }

        /// <summary>
        /// The leg as its line names its red: each test its run reported red, each once - or the leg itself, where its run
        /// named none or not all of them, or read no report, its build failing - run again as its run ran it, with what it
        /// chose or under <paramref name="filters"/>, the filter its step gave it.
        /// </summary>
        public static LegState Of(LedgerLine line, IReadOnlyList<string> filters)
        {
            var named = line.Red is { Named: true } red ? red.Tests.DistinctBy(test => test.Name, StringComparer.Ordinal).ToList() : null;
            var state = new LegState
            {
                Leg = line.Leg,
                WholeWhy = named is not null ? null
                    : line.Red is null ? $"its run named no test red and read no report: it was red at {line.TailPhase ?? "its build"}, so its build is its one red test"
                    : line.Red.Unknown is { } unknown ? $"{unknown}, so the leg itself is its one red test"
                    : "its run named no test red, so the leg itself is its one red test",
                Beyond = named is null ? null : line.Red!.Beyond?.Describe(),
                Build = named is null && line.Red is null,
                FirstError = named is null && line.Red is null ? line.Digest?.First : null,
                AsRan = named is null ? AgainAsk.AsRan(line.Affected, filters) : null,
                NamesChose = line.Affected is { } affected ? NamesChoseOf(affected) : null,
                Listing = line.Affected?.Runner is { } runner ? TestShardStrategies.All.FirstOrDefault(strategy => string.Equals(strategy.Runner, runner, StringComparison.Ordinal)) : null,
            };

            if (named is null)
            {
                state.Tests.Add(new TestState { Leg = state, Name = line.Leg });
            }
            else
            {
                var failed = FailuresOf(line);

                state.Tests.AddRange(named.Select(test => new TestState { Leg = state, Name = test.Name, Unit = test.Unit, Named = test, FailedInTree = [.. failed.GetValueOrDefault(test.Name) ?? []], TimedOut = failed.GetValueOrDefault(test.Name) is [_, ..] kinds && kinds.All(kind => kind.TimedOut) }));
            }

            return state;
        }

        /// <summary>
        /// Whether a name given for the step chose <paramref name="test"/>: its unit named, or the test itself - each case of it, where
        /// its cases are told apart by what follows its name -, never another test of its unit. The test is known by the name its report
        /// gives it and by those its runner lists it by (<see cref="ITestShardStrategy.ListedAs"/>), for a name is given as the listing
        /// spells it. The leg itself, where any name chose any of it.
        /// </summary>
        public bool Names(TestState test)
        {
            _named ??= Chosen();
            return Whole ? _named.Count > 0 : test.Unit is { } unit && _named.TryGetValue(unit, out var names) && Spelt(test).ToList() is var spelt && names.Any(name => string.Equals(name, unit, StringComparison.Ordinal) || spelt.Any(said => Is(said, name)));

            static bool Is(string said, string name)
                => said.StartsWith(name, StringComparison.Ordinal) && (said.Length == name.Length || !(char.IsLetterOrDigit(said[name.Length]) || said[name.Length] == '_'));

            IEnumerable<string> Spelt(TestState test)
                => test.Named is { } named && Listing is { } listing ? listing.ListedAs(named.Reported()).Append(test.Name).Distinct(StringComparer.Ordinal) : [test.Name];

            // Each unit a name chose, by the names that did: read once of the leg's choice.
            Dictionary<string, List<string>> Chosen()
            {
                var by = new Dictionary<string, List<string>>(StringComparer.Ordinal);

                foreach (var (name, units) in NamesChose ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))
                {
                    foreach (var unit in units)
                    {
                        Work.Step();
                        (by.TryGetValue(unit, out var names) ? names : by[unit] = []).Add(name);
                    }
                }

                return by;
            }
        }

        private Dictionary<string, List<string>>? _named;

        /// <summary>What each name <paramref name="affected"/> found in its listing chose, each once, the first saying of it kept: linear in what it holds.</summary>
        private static Dictionary<string, IReadOnlyList<string>> NamesChoseOf(AffectedLeg affected)
        {
            var chose = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

            foreach (var named in affected.NamedUnits)
            {
                chose.TryAdd(named.Unit, named.Chose);
            }

            foreach (var unlisted in affected.Unlisted)
            {
                chose.TryAdd(unlisted, []);
            }

            return chose;
        }

        /// <summary>The leg as the proof keeps it.</summary>
        public FlowProofLeg Proved(bool ended) => new(Leg, [.. Tests.Select(test => test.Proved(ended))], WholeWhy) { Beyond = Beyond, Told = true };
    }

    /// <summary>One red test as its proof goes.</summary>
    private sealed class TestState
    {
        private readonly List<FlowProofCandidate> _candidates = [];
        private readonly HashSet<string> _tried = new(StringComparer.Ordinal);

        public required LegState Leg { get; init; }

        public required string Name { get; init; }

        /// <summary>
        /// The unit of its leg's listing that holds it: as the run that named it red named it, else as the first of the
        /// proof's runs whose listing held it gave it; null where none did.
        /// </summary>
        public string? Unit { get; set; }

        /// <summary>The test as its run named it red; null where the leg itself is the one red test.</summary>
        public LegRedTest? Named { get; init; }

        public string? Again { get; set; }

        /// <summary>How it came out with nothing beside it but the tests that passed their time limit as it did (<see cref="FlowProofRuns.Quiet"/>); null where it was not asked.</summary>
        public string? Quiet { get; set; }

        /// <summary>Whether its step's run says it failed by a time limit, and in no other way.</summary>
        public bool TimedOut { get; init; }

        /// <summary>How it came out in the copy with every change still in it; null where it was not run there.</summary>
        public string? InCopy { get; set; }

        /// <summary>How its runs in the step's tree say it failed; none where their reports do not say.</summary>
        public HashSet<FailureKind> FailedInTree { get; init; } = [];

        /// <summary>How the newest run of the proof says it failed; none where it was not red there, or its report does not say.</summary>
        public IReadOnlyList<FailureKind> FailedNow { get; set; } = [];

        public string? Without { get; set; }

        public string? WithoutAgain { get; set; }

        /// <summary>Of a leg built alone, the first error its newest build in the proof met; null where none is known.</summary>
        public Diagnostic? BuildError { get; set; }

        /// <summary>Of a leg built alone, the first error its build met without the item's own changes, where that is another than in the step's tree; null otherwise.</summary>
        public Diagnostic? ErrorWithout { get; set; }

        /// <summary>Why the newest run of the proof told nothing of it, where its leg ended there otherwise than by its tests; null where it told.</summary>
        public string? StoppedBy { get; set; }

        /// <summary>The first such why of the runs its own verdict is read from; null where each told.</summary>
        public string? Stopped { get; set; }

        /// <summary>Why the tree without the item's changes could not be made, or told nothing, where it could not - or why no copy is trusted to tell who broke it (<see cref="Distrust"/>).</summary>
        public string? Untold { get; set; }

        public string? Verdict { get; private set; }

        public string? Why { get; private set; }

        public string? Owner { get; set; }

        /// <summary>Why the owner is who it is, or not known; null where nothing is said of it.</summary>
        public string? OwnerWhy { get; set; }

        /// <summary>
        /// Who else may have selected it, beside the items known to have, and why whether they did is not known - an item whose entry leaves its leg
        /// whole at the gate (its step ran every test of its legs, or its choice keeps none on the leg or owes it one), said in
        /// the entry's own words, a choice no listing ties it to, a filter's run that may not report every test
        /// (<c>Unknown</c>); said last in its why, beside what selected it. Null
        /// where nothing is said of it.
        /// </summary>
        public string? Beside { get; set; }

        /// <summary>Each other work item it was tried without, in the order tried.</summary>
        public IReadOnlyList<FlowProofCandidate> Candidates => _candidates;

        /// <summary>Each item it was tried without, by the item.</summary>
        public IReadOnlySet<string> Tried => _tried;

        /// <summary>Whether the changes of the items it needs make it red alone (<see cref="FlowProofTest.Alone"/>); null where that was not asked.</summary>
        public FlowProofAlone? Alone { get; set; }

        public IReadOnlyList<FlowProofReach> Evidence { get; set; } = [];

        /// <summary>Whether it is red only in the combined code (<see cref="FlowProofTest.CombinedOnly"/>).</summary>
        public bool CombinedOnly { get; set; }

        /// <summary>Whether which work items selected it is not known (<see cref="FlowProofTest.SelectedUnknown"/>).</summary>
        public bool SelectedUnknown { get; set; }

        private FlowProofRuns Runs => new(AgainOutcomes.Red, Again, Without, WithoutAgain) { InCopy = InCopy, Quiet = Quiet };

        /// <summary>Keeps that it was tried without <paramref name="candidate"/>'s item, and how that came out.</summary>
        public void AddCandidate(FlowProofCandidate candidate)
        {
            _candidates.Add(candidate);
            _tried.Add(candidate.Item);
        }

        /// <summary>
        /// Its verdict by the one table (<see cref="VerdictOf"/>), and the item as its owner where it is its own and all
        /// that was taken out is <paramref name="known"/> to be the item's; <paramref name="item"/> null at a step of no work
        /// item.
        /// </summary>
        public void Decide(string? item, bool known)
        {
            (Verdict, Why) = VerdictOf(Runs, Untold, ofItem: item is not null, TimedOut);

            if (Verdict == FlowProofVerdicts.Untold && Untold is null)
            {
                Why += AndWhy(Stopped);
            }

            if (Verdict != FlowProofVerdicts.Own)
            {
                return;
            }

            if (known)
            {
                Owner = item;
            }
            else
            {
                OwnerWhy = "some of what was taken out may be another's, so who broke it is not known";
            }
        }

        private static FlowProofError? Said(Diagnostic? error) => error is null ? null : new(error.Code, error.File, error.Message);

        /// <summary>The test as the proof keeps it: of a proof that did not end, untold so far, and owned by none.</summary>
        public FlowProofTest Proved(bool ended)
            => new(Name, Unit, ended && Verdict is { } verdict ? verdict : FlowProofVerdicts.Untold, ended ? Owner : null, ended && Why is { } why ? ReportText.Apart(new[] { why, OwnerWhy, Beside }.OfType<string>()) : "its proof has not ended", Runs)
            {
                Candidates = [.. Candidates],
                Evidence = Evidence,
                CombinedOnly = ended && CombinedOnly,
                SelectedUnknown = ended && SelectedUnknown,
                Alone = Alone,
                Named = Leg.Names(this),
                Error = Said(Leg.FirstError),
                ErrorWithout = Said(ErrorWithout),
            };
    }
}
