using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Anchors;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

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
    public static IReadOnlyList<string> All { get; } = [Own, Before, Changing, Untold, Red];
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? WithoutAgain);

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
    /// passed, red, unbuilt, unreported or stopped; null where none of them kept how.
    /// </summary>
    public string? Came { get; init; }

    /// <summary>What that step's proof made of it, where it was red there and the proof ended; null otherwise.</summary>
    public string? Verdict { get; init; }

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
    /// <summary>Each other work item the test was tried without, to find which broke it.</summary>
    public IReadOnlyList<FlowProofCandidate> Candidates { get; init; } = [];

    /// <summary>
    /// Each other work item whose own record selected the test, with what selected it and how the test came out in its own
    /// run: evidence, never blame.
    /// </summary>
    public IReadOnlyList<FlowProofReach> Evidence { get; init; } = [];

    /// <summary>
    /// Whether, at a step of no work item, it is red only in the combined code: at least one work item selected it, and it
    /// passed in each one's own run.
    /// </summary>
    public bool CombinedOnly { get; init; }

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
            FlowProofVerdicts.Red when CombinedOnly => $"red only in the combined code: {string.Join(", ", Evidence.Select(reach => reach.SaidAlone()))}, each green in its own run; {Why}",
            FlowProofVerdicts.Red when Evidence.Count == 0 => $"red, and selected by no work item: {Why}",
            FlowProofVerdicts.Red => $"red: {Why}",
            _ => $"could not be told: {Why}",
        };

        return Evidence.Count == 0 || CombinedOnly ? said : $"{said}; {(item is null ? "selected" : "also selected")} by {string.Join(", ", Evidence.Select(reach => reach.Said()))}";
    }
}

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
/// <param name="Without">The work item whose changes were taken out: the first, where several were (<see cref="Also"/>).</param>
/// <param name="Copy">The copy that held it.</param>
/// <param name="TakenOut">Each path a side of the items' changes was taken out of.</param>
/// <param name="Untaken">Each path that may hold otherwise than the tree without the items' changes, with why.</param>
/// <param name="Untold">What of the items' changes could not be told and names no path; null where everything was.</param>
public sealed record FlowProofView(string Without, string Copy, IReadOnlyList<string> TakenOut, IReadOnlyList<RerunUntaken> Untaken, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Untold)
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
    /// of a leg whose run may have failed beyond the tests it named (<see cref="FlowProofLeg.Said"/>).
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public bool HeldOnly(string leg)
        => Ended && Legs.FirstOrDefault(proved => string.Equals(proved.Leg, leg, StringComparison.Ordinal)) is { Tests: [_, ..] tests, Said: null }
            && tests.All(test => test.Verdict == FlowProofVerdicts.Before);

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => Schema != CurrentSchema ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : !FlowInstanceId.IsWellFormed(Step) ? $"it names '{Step}', which is not an instance id"
            : Legs is null || Runs is null || Views is null || Legs.Any(leg => leg is null || string.IsNullOrWhiteSpace(leg.Leg) || leg.Tests is null) ? "it says what it proved and not every list it is made of"
            : Legs.SelectMany(leg => leg.Tests).Any(test => test is null || string.IsNullOrWhiteSpace(test.Test) || test.Runs is null) ? "it holds a red test it says nothing of"
            : Legs.SelectMany(leg => leg.Tests).FirstOrDefault(test => !FlowProofVerdicts.All.Contains(test.Verdict, StringComparer.Ordinal)) is { } unknown
                ? $"its red test '{unknown.Test}' was proved '{unknown.Verdict}', which is none of {string.Join(", ", FlowProofVerdicts.All)}"
            : null;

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
}

/// <summary>
/// The one owner of who broke a red test: for each red leg of a test step of a work item, each test its run reported red
/// - or the leg itself, where its run named none - run again by the engine, with no model: once more in the step's own
/// tree, on the build its run made; then twice in a copy of that tree with the item's own changes taken out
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
/// <param name="store">Reads the run's record of affected tests: the other items that selected a red test.</param>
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

        _fileSystem.DeleteFile(file);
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
    /// changes to take out.
    /// </summary>
    /// <param name="runs">How it came out in each run.</param>
    /// <param name="untold">Why the tree without the item's changes could not be made; null where it was.</param>
    /// <param name="ofItem">Whether the step is of a work item.</param>
    public static (string Verdict, string Why) VerdictOf(FlowProofRuns runs, string? untold, bool ofItem = true)
    {
        ArgumentNullException.ThrowIfNull(runs);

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

        var together = $"it is red only with {Joined(needed)} changes together: {(needed.Count == 2 ? "taking out either made it pass, so neither is blamed alone" : "taking out any one of them made it pass, so none is blamed alone")}";

        if (alone is { } check && (check.Untold is not null || Both(check.Without, check.WithoutAgain) != AgainOutcomes.Red))
        {
            var keep = check.Items.ToHashSet(StringComparer.Ordinal);
            var kept = needed.Where(candidate => keep.Contains(candidate.Item)).ToList();
            var said = Joined(kept);
            var each = kept is [var one] ? one.Why : $"taking out each of {said} changes alone made it pass";

            return Short(check)
                ? needed.Count > kept.Count
                    ? (null, together)
                    : (null, $"{each}, but it passed with {said} changes alone too, every other work item's taken out: it is red only with another's changes as well, and taking out no other's alone made it pass, so who broke it is not known")
                : (null, $"{each}, but whether {said} changes alone make it red could not be told: {check.Untold ?? (Both(check.Without, check.WithoutAgain) == FlowProofVerdicts.Changing ? "without every other work item's changes it passed once and was red once" : WithoutWhy("every other work item's", check.Without, check.WithoutAgain))}");
        }

        return needed switch
        {
            [{ Known: true } one] => (one.Item, $"{one.Name} broke it: {one.Why}"),
            [var one] => (null, $"{one.Why}, but some of what was taken out for it may be another's, so it is not named"),
            _ => (null, together),
        };
    }

    /// <summary>The changes of <paramref name="items"/>, as a possessive: each item's name with its 's, joined by "and".</summary>
    private static string Joined(IEnumerable<FlowProofCandidate> items) => string.Join(" and ", items.Select(candidate => $"{candidate.Name}'s"));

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

    /// <summary>
    /// <paramref name="output"/> - a test step's - with what <paramref name="proof"/> made of each red leg: each red entry's
    /// <c>tests</c>, each red test with its verdict, its owner and why, whether it is red only in the combined code, each work
    /// item that selected it with how it came out in that item's own run, and what the run's red results say of it; and the
    /// output's <c>proof</c>, how many red tests each verdict holds and where the proof is kept; and each entry's <c>beyond</c>,
    /// why its run may have failed beyond the tests it named, so it fails the step whatever they were proved. A step whose red
    /// legs were not proved says no test under each entry, and no proof.
    /// </summary>
    /// <param name="output">The step's output.</param>
    /// <param name="proof">The proof of its red legs; null where none was made.</param>
    /// <param name="record">Where the proof is kept.</param>
    public static void Tell(JsonObject output, FlowProof? proof, string? record)
    {
        ArgumentNullException.ThrowIfNull(output);

        foreach (var entry in (output["red"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var leg = entry["leg"]?.GetValue<string>();
            var proved = proof?.Legs.FirstOrDefault(each => string.Equals(each.Leg, leg, StringComparison.Ordinal));

            entry["beyond"] = proved?.Said;
            entry["tests"] = new JsonArray([.. (proved?.Tests ?? []).Select(test => (JsonNode)new JsonObject
            {
                ["test"] = test.Test,
                ["unit"] = test.Unit,
                ["verdict"] = test.Verdict,
                ["owner"] = test.Owner,
                ["why"] = test.Why,
                ["combinedOnly"] = test.CombinedOnly,
                ["selectedBy"] = new JsonArray([.. test.Evidence.Select(reach => (JsonNode)new JsonObject
                {
                    ["item"] = reach.Item,
                    ["name"] = reach.Name,
                    ["source"] = reach.Source,
                    ["path"] = new JsonArray([.. reach.Path.Select(step => (JsonNode?)JsonValue.Create(step.Name))]),
                    ["came"] = reach.Came,
                    ["verdict"] = reach.Verdict,
                })]),
                ["said"] = test.Said(proof!.ItemSaid),
            })]);
        }

        output["proof"] = proof is null
            ? null
            : new JsonObject
            {
                [FlowProofVerdicts.Own] = proof.Counted[FlowProofVerdicts.Own],
                [FlowProofVerdicts.Before] = proof.Counted[FlowProofVerdicts.Before],
                [FlowProofVerdicts.Changing] = proof.Counted[FlowProofVerdicts.Changing],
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
            var item = FlowInstanceId.ItemOrNone(ask.Instance);

            if (item is not null)
            {
                try
                {
                    own = await owner._changes.OfAsync(ask.Place, ask.Context, ask.Instance, reach: false, sides: true, cancellationToken).ConfigureAwait(false);
                }
                catch (HarnessException unread)
                {
                    unknown = $"what the work item changed itself could not be told: {unread.Message.TrimEnd('.')}";
                }
            }

            _item = own?.Item ?? item;
            _itemSaid = _item is null ? null : FlowAffectedTests.ItemSaid(_item, ask.ItemName);
            Keep(ended: false);

            // Run again in the same tree, on the build the step's run made: a test that passes changes from run to run.
            // A leg red at its build is not built again there.
            foreach (var test in Tests.Where(test => test.Leg.Build))
            {
                test.Again = FlowProofOutcomes.NotRun;
            }

            await RunAsync(ask.Tree, [.. _legs.Where(leg => !leg.Build)], build: false, skipBuild: true, "run again in the step's own tree, on the build its run made", (test, came) => test.Again = came, cancellationToken).ConfigureAwait(false);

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

                if (untold is null)
                {
                    (view, untold) = await ViewAsync([inTree!], "its", cancellationToken).ConfigureAwait(false);
                    untold ??= NothingTaken(view!, "the item's own");
                }

                if (untold is null)
                {
                    await WithoutAsync(
                            view!.Copy,
                            still,
                            (test, came) => test.Without = came,
                            (test, came) => test.WithoutAgain = came,
                            test => test.Untold = OtherBuildError(test, "the item's own"),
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
        private List<TestState> StillRed() => [.. Tests.Where(test => test.Again is AgainOutcomes.Red or FlowProofOutcomes.NotRun)];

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
            var whose = _item is null ? "work item" : "other work item";

            if (before.Count == 0)
            {
                return;
            }

            IReadOnlyList<Selector> selectors;

            try
            {
                selectors =
                [
                    .. (owner._store.ReadAffectedTests(layout)?.Entries ?? [])
                        .Where(entry => entry.Item is { } item && !string.Equals(item, _item, StringComparison.Ordinal))
                        .GroupBy(entry => entry.Item!, StringComparer.Ordinal)
                        .Select(Selector.Of),
                ];
            }
            catch (HarnessException unread)
            {
                foreach (var test in before)
                {
                    test.OwnerWhy = $"the run's record of affected tests could not be read, so no {whose} could be tried: {unread.Message.TrimEnd('.')}";
                }

                return;
            }

            var names = selectors.ToDictionary(selector => selector.Item, selector => selector.Name, StringComparer.Ordinal);

            string NameOf(string item) => names.TryGetValue(item, out var name) ? name : FlowAffectedTests.ItemSaid(item, null);

            foreach (var test in before)
            {
                test.Evidence = [.. selectors.Select(selector => selector.Reach(test)).OfType<FlowProofReach>()];
                test.CombinedOnly = _item is null && test.Evidence.Count > 0 && test.Evidence.All(reach => reach.Came == AgainOutcomes.Passed);

                // A test no listing named the unit of is matched to no item's choice of units: who selected it is not known.
                if (test is { Unit: null, Evidence: [] } && !test.Leg.Whole && selectors.Where(selector => selector.ChoseUnitsOf(test.Leg.Leg)).Select(selector => $"{selector.Name}'s").ToList() is [_, ..] unmatched)
                {
                    test.OwnerWhy = $"no listing of its leg named the unit that holds it, so whether {string.Join(" or ", unmatched)} choice of the leg's units selected it is not known, and who broke it is not told";
                }
            }

            // Each item whose record selected a test, tried once for all the tests it selected.
            var tried = before.SelectMany(test => test.Evidence.Select(reach => reach.Item)).Distinct(StringComparer.Ordinal).ToList();
            var selected = before.SelectMany(test => test.Evidence.Select(reach => (reach.Item, Test: test))).ToLookup(pair => pair.Item, pair => pair.Test, StringComparer.Ordinal);
            var held = new List<ItemOwnChanges>();
            ItemsFolded? folded = null;

            if (tried.Count > 0)
            {
                try
                {
                    folded = await owner._changes.FoldedAsync(ask.Place, ask.Context, tried, [], cancellationToken).ConfigureAwait(false);
                }
                catch (HarnessException unread)
                {
                    foreach (var item in tried)
                    {
                        Candidate(selected[item], item, NameOf(item), FlowProofVerdicts.Untold, $"what it changed itself could not be told: {unread.Message.TrimEnd('.')}", known: false);
                    }
                }
            }

            foreach (var theirs in folded?.Items ?? [])
            {
                if (await TryAsync(theirs, [.. selected[theirs.Item]], NameOf(theirs.Item), cancellationToken).ConfigureAwait(false))
                {
                    held.Add(theirs);
                }
            }

            var needing = before.Where(test => test.OwnerWhy is null && test.Candidates.Any(candidate => candidate.Verdict == FlowProofCandidateVerdicts.Needed)).ToList();

            if (needing.Count > 0)
            {
                await AloneAsync(own, needing, held, tried, NameOf, cancellationToken).ConfigureAwait(false);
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
        /// Whether the changes of the items each of <paramref name="needing"/> needs make it red alone: the tree with every
        /// other item's folded changes taken out - <paramref name="held"/>, the items tried that the tree may hold, one whose
        /// own try could not be told among them (<see cref="TryAsync"/>), and every
        /// other item the run's ledger records folds of but <paramref name="tried"/> - and the step's own item's
        /// (<paramref name="own"/>), built and run twice, once for all the tests that need the same items. None is run where
        /// there is no other item's change to take out: the tree without the own item's changes, or the tree itself at a
        /// step of no item, is red already. Each test that passed there too needs another's changes as well: each other item
        /// not tried for it yet is tried once for all such tests.
        /// </summary>
        private async Task AloneAsync(ItemOwnChanges? own, IReadOnlyList<TestState> needing, IReadOnlyList<ItemOwnChanges> held, List<string> tried, Func<string, string> nameOf, CancellationToken cancellationToken)
        {
            ItemsFolded? rest = null;
            string? restUntold;

            try
            {
                List<string> except = own is null ? tried : [.. tried, own.Item];

                rest = await owner._changes.FoldedAsync(ask.Place, ask.Context, null, except, cancellationToken).ConfigureAwait(false);
                restUntold = rest.Untold is { } why ? $"which other work items folded changes could not be told: {why}" : null;
            }
            catch (HarnessException unread)
            {
                restUntold = $"what the other work items changed themselves could not be told: {unread.Message.TrimEnd('.')}";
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
                var said = string.Join(" and ", kept.Select(candidate => $"{candidate.Name}'s"));
                var (view, untold) = await ViewAsync(without, "every other work item's", cancellationToken).ConfigureAwait(false);
                var first = new Dictionary<TestState, string>();
                var second = new Dictionary<TestState, string>();
                var otherwise = new Dictionary<TestState, string>();

                if (untold is null)
                {
                    await WithoutAsync(
                            view!.Copy,
                            tests,
                            (test, came) => first[test] = came,
                            (test, came) => second[test] = came,
                            test => otherwise[test] = OtherBuildError(test, "every other work item's"),
                            $"with {said} changes alone, every other work item's taken out",
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                foreach (var test in tests)
                {
                    test.Alone = new FlowProofAlone(items, first.GetValueOrDefault(test), second.GetValueOrDefault(test), untold ?? otherwise.GetValueOrDefault(test));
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

            await WithoutAsync(
                    view!.Copy,
                    tests,
                    (test, outcome) => first[test] = outcome,
                    (test, outcome) => second[test] = outcome,
                    test => otherwise[test] = OtherBuildError(test, $"{name}'s"),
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
                        _ => (FlowProofVerdicts.Untold, WithoutWhy($"{name}'s", without, again)),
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
        /// <paramref name="whose"/>, as a possessive - and why it is not the tree without them where it is not: a path not
        /// taken out, something of them not told, a copy not made.
        /// </summary>
        private async Task<(RerunView? View, string? Untold)> ViewAsync(IReadOnlyList<ItemOwnChanges> without, string whose, CancellationToken cancellationToken)
        {
            RerunView view;

            try
            {
                var commit = await owner._git.ResolveCommitAsync(ask.Tree, "HEAD", cancellationToken).ConfigureAwait(false);

                if (commit is null)
                {
                    return (null, "the tree stands on no commit, so no copy of it could be made");
                }

                view = await owner._copies.ViewAsync(layout, ask.Context.Layout.MainCheckoutRoot, ask.Tree, ask.Agent, commit, without, AnchorIdRules.From(ask.Context.Config.Anchors), cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException refused)
            {
                return (null, $"the copy without {whose} changes could not be made: {refused.Message.TrimEnd('.')}");
            }

            _views.Add(new FlowProofView(without[0].Item, view.Copy, view.TakenOut, view.Untaken, view.Untold) { Also = [.. without.Skip(1).Select(theirs => theirs.Item)] });
            Keep(ended: false);

            if (view.Whole)
            {
                return (view, null);
            }

            var why = string.Join(
                "; ",
                [
                    .. view.Untaken.Select(untaken => $"'{untaken.Path}' could not be taken out: {untaken.Why}"),
                    .. view.Untold is { } untold ? new[] { untold } : [],
                ]);

            return (view, $"the tree without {whose} changes could not be made: {why}");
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

            var result = await run(new RedRun(tree, asks, build, skipBuild, kept), cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            // Each leg's line, and each test its run again said, read once.
            var lines = (result?.Report.Lines ?? []).GroupBy(line => line.Leg, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

            foreach (var (leg, tests) in asked)
            {
                var line = lines.GetValueOrDefault(leg.Leg);
                var said = (line?.Again ?? []).GroupBy(again => again.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

                foreach (var test in tests)
                {
                    var again = leg.Whole ? null : said.GetValueOrDefault(test.Name);

                    test.Unit ??= again?.Unit;
                    test.BuildError = build ? line?.Digest?.First : null;
                    told(test, CameOf(line, again, leg.Whole, leg.Build));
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
    /// its file, as each build's digest gives it (<see cref="ResultDigest.First"/>). Never where either's is not known.
    /// </summary>
    private static bool SameError(Diagnostic? tree, Diagnostic? copy)
        => tree is not null && copy is not null && string.Equals(tree.Code, copy.Code, StringComparison.Ordinal) && string.Equals(tree.File, copy.File, StringComparison.Ordinal);

    /// <summary>
    /// Why <paramref name="test"/> - a leg red at its build, whose build failed without <paramref name="whose"/> changes too
    /// - is not told by it: that build failed with another first error than the step's tree's, or either's is not known
    /// (<see cref="SameError"/>), so the copy's build may fail for a reason of its own; both errors are named.
    /// </summary>
    private static string OtherBuildError(TestState test, string whose)
        => $"its build failed without {whose} changes too, but {(test.BuildError is { } copy ? $"there its first error is {ErrorSaid(copy)}" : "no first error of that build is known")}, and {(test.Leg.FirstError is { } tree ? $"in the step's tree {ErrorSaid(tree)}" : "none of its build's in the step's tree is known")}: the copy's build may fail for a reason of its own";

    /// <summary>How a build's first error is said: its code, and the file it names.</summary>
    private static string ErrorSaid(Diagnostic error)
        => $"{error.Code ?? "an error with no code"}{(error.File is { } path ? $" in '{path}'" : ", naming no file")}";

    /// <summary>
    /// One other work item's entries of the run's record of affected tests, read once for every red test: what each chose
    /// on each leg, by unit, the units each gives every leg, and the results each keeps - so what selected a test, and how
    /// it came out in the item's own run, is looked up and never searched for again.
    /// </summary>
    private sealed class Selector
    {
        /// <summary>The item, as the run's record keeps it.</summary>
        public required string Item { get; init; }

        /// <summary>How the item is said: by the name a step of it filled its <c>affected</c> with, where one did.</summary>
        public required string Name { get; init; }

        /// <summary>Its entries, its choice first.</summary>
        private IReadOnlyList<Kept> Entries { get; init; } = [];

        /// <summary>The item <paramref name="entries"/> - every entry the run's record keeps for it - are of.</summary>
        public static Selector Of(IGrouping<string, FlowAffectedTests> entries)
        {
            var kept = entries.OrderBy(entry => entry.Legs is null ? 1 : 0).ToList();

            return new Selector
            {
                Item = entries.Key,
                Name = FlowAffectedTests.ItemSaid(entries.Key, kept.Select(entry => entry.ItemName).FirstOrDefault(named => named is { Length: > 0 })),
                Entries = [.. kept.Select(Kept.Of)],
            };
        }

        /// <summary>Whether an entry of it chose units of <paramref name="leg"/>, or gives units to every leg: a choice a test is matched to by its unit alone.</summary>
        public bool ChoseUnitsOf(string leg)
            => Entries.Any(entry => entry.Everywhere.Count > 0 || (entry.Legs.TryGetValue(leg, out var chosen) && !chosen.Leg.Whole && chosen.Leg.Units.Count > 0));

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
                ? reach with { Came = own.Came, Verdict = own.Verdict, By = own.By }
                : reach;
        }

        /// <summary>What one entry chose on one leg, its units by name.</summary>
        private sealed record Chose(AffectedLeg Leg, IReadOnlyDictionary<string, AffectedUnit> Units);

        /// <summary>One entry, read once: the units it gives every leg, what it chose on each leg, and its results.</summary>
        private sealed record Kept(IReadOnlySet<string> Everywhere, IReadOnlyDictionary<string, Chose> Legs, FlowAffectedResults Results)
        {
            public static Kept Of(FlowAffectedTests entry) => new(
                entry.Everywhere.ToHashSet(StringComparer.Ordinal),
                (entry.Legs ?? [])
                    .GroupBy(leg => leg.Leg, StringComparer.Ordinal)
                    .ToDictionary(
                        group => group.Key,
                        group => new Chose(group.First(), group.First().Units.GroupBy(unit => unit.Name, StringComparer.Ordinal).ToDictionary(units => units.Key, units => units.First(), StringComparer.Ordinal)),
                        StringComparer.Ordinal),
                entry.Results);

            /// <summary>What it selected of <paramref name="test"/>'s leg that holds it, for <paramref name="item"/>; null where it selected nothing of it.</summary>
            public FlowProofReach? Selected(TestState test, string item, string name)
                => test.Unit is { } unit && Everywhere.Contains(unit) ? new FlowProofReach(item, name, AffectedSources.Named, [])
                    : !Legs.TryGetValue(test.Leg.Leg, out var chosen) ? null
                    : chosen.Leg.Whole ? new FlowProofReach(item, name, WholeSource, [])
                    : test.Leg.Whole && chosen.Leg.Units.Count > 0 ? new FlowProofReach(item, name, UnitsSource, [])
                    : test.Unit is { } held && chosen.Units.TryGetValue(held, out var picked) ? new FlowProofReach(item, name, picked.Source, picked.Path)
                    : null;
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
            };

            if (named is null)
            {
                state.Tests.Add(new TestState { Leg = state, Name = line.Leg });
            }
            else
            {
                state.Tests.AddRange(named.Select(test => new TestState { Leg = state, Name = test.Name, Unit = test.Unit, Named = test }));
            }

            return state;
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

        public string? Without { get; set; }

        public string? WithoutAgain { get; set; }

        /// <summary>Of a leg built alone, the first error its newest build in the proof met; null where none is known.</summary>
        public Diagnostic? BuildError { get; set; }

        /// <summary>Why the tree without the item's changes could not be made, or told nothing, where it could not.</summary>
        public string? Untold { get; set; }

        public string? Verdict { get; private set; }

        public string? Why { get; private set; }

        public string? Owner { get; set; }

        /// <summary>Why the owner is who it is, or not known; null where nothing is said of it.</summary>
        public string? OwnerWhy { get; set; }

        /// <summary>Each other work item it was tried without, in the order tried.</summary>
        public IReadOnlyList<FlowProofCandidate> Candidates => _candidates;

        /// <summary>Each item it was tried without, by the item.</summary>
        public IReadOnlySet<string> Tried => _tried;

        /// <summary>Whether the changes of the items it needs make it red alone (<see cref="FlowProofTest.Alone"/>); null where that was not asked.</summary>
        public FlowProofAlone? Alone { get; set; }

        public IReadOnlyList<FlowProofReach> Evidence { get; set; } = [];

        /// <summary>Whether it is red only in the combined code (<see cref="FlowProofTest.CombinedOnly"/>).</summary>
        public bool CombinedOnly { get; set; }

        private FlowProofRuns Runs => new(AgainOutcomes.Red, Again, Without, WithoutAgain);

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
            (Verdict, Why) = VerdictOf(Runs, Untold, ofItem: item is not null);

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

        /// <summary>The test as the proof keeps it: of a proof that did not end, untold so far, and owned by none.</summary>
        public FlowProofTest Proved(bool ended)
            => new(Name, Unit, ended && Verdict is { } verdict ? verdict : FlowProofVerdicts.Untold, ended ? Owner : null, ended && Why is { } why ? OwnerWhy is { } owner ? $"{why}; {owner}" : why : "its proof has not ended", Runs)
            {
                Candidates = [.. Candidates],
                Evidence = Evidence,
                CombinedOnly = ended && CombinedOnly,
                Alone = Alone,
            };
    }
}
