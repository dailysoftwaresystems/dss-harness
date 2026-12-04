using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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
/// <param name="WithoutAgain">Run there once more, on that build; null where it was not run.</param>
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
public sealed record FlowProofLeg(string Leg, IReadOnlyList<FlowProofTest> Tests, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Whole);

/// <summary>A view of the step's tree a proof wrote into its copy: without which work item's changes, and what of them could not be taken out.</summary>
/// <param name="Without">The work item whose changes were taken out.</param>
/// <param name="Copy">The copy that held it.</param>
/// <param name="TakenOut">Each path a side of the item's change was taken out of.</param>
/// <param name="Untaken">Each path that may hold otherwise than the tree without the item's changes, with why.</param>
/// <param name="Untold">What of the item's changes could not be told and names no path; null where everything was.</param>
public sealed record FlowProofView(string Without, string Copy, IReadOnlyList<string> TakenOut, IReadOnlyList<RerunUntaken> Untaken, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Untold);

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
    /// (<see cref="FlowProofVerdicts.Before"/>): the leg does not fail the step, as a red leg under <c>failOn: never</c>
    /// does not, and its red stays said. Never of a proof that did not end.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public bool HeldOnly(string leg)
        => Ended && Legs.FirstOrDefault(proved => string.Equals(proved.Leg, leg, StringComparison.Ordinal)) is { Tests: [_, ..] tests }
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
public sealed record RedProofAsk(FlowRunPlace Place, HarnessContext Context, string Instance, int Attempt, string? Agent, string? ItemName, string Tree, string Directory, IReadOnlyList<LedgerLine> Lines);

/// <summary>
/// The one owner of who broke a red test: for each red leg of a test step of a work item, each test its run reported red
/// - or the leg itself, where its run named none - run again by the engine, with no model: once more in the step's own
/// tree, on the build its run made; then twice in a copy of that tree with the item's own changes taken out
/// (<see cref="RerunTree"/>), built there, then on that build. Each red test gets one verdict by <see cref="VerdictOf"/>,
/// and an owner only where it is proved: the item, where it passed twice without its changes and all that was taken out
/// is known to be its own; another work item, where the test is red without the item's changes too and taking out that
/// other item's folded changes alone made it pass twice (<see cref="OwnerOf"/>). At a step of no work item - the gate - a
/// test red again in its tree has no item's changes to take out (<see cref="FlowProofVerdicts.Red"/>): each work item
/// whose record selected it is named with its own result of it, it is red only in the combined code where each of them
/// passed it in its own run, and each whose folded changes the tree holds is tried as at an item's step, so the one that
/// is needed is named there too.
/// </summary>
/// <remarks>
/// <para>
/// Every run goes through the step's own legs, so each leg runs as any leg does: admitted by the machine's queue, under the
/// step's process scope, in the operating system's isolation. Each run takes every test it is for at once, each other work
/// item is tried once for all its tests, and nothing is repeated per test: what is run grows with what is still to be told,
/// linearly, with no count capped and nothing bounded by the clock.
/// </para>
/// <para>
/// A leg red at its build - its run named no test and read no report - is proved as one test, its build: it is not built
/// again in the tree it failed in, and built once without the item's changes, for a build reads the same inputs. The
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
    /// item's changes could not be made (<paramref name="untold"/>), it could not be told; passed twice without them, it is
    /// the item's own; red twice, it was red before them; passed once and red once, it changes; anything else there - not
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

        return (runs.Without, runs.WithoutAgain) switch
        {
            (AgainOutcomes.Passed, AgainOutcomes.Passed) => (FlowProofVerdicts.Own, "it passed without its changes, twice"),
            (AgainOutcomes.Red, AgainOutcomes.Red) => (FlowProofVerdicts.Before, "it was red without them, twice"),
            (AgainOutcomes.Passed, AgainOutcomes.Red) or (AgainOutcomes.Red, AgainOutcomes.Passed) => (FlowProofVerdicts.Changing, "without the item's own changes it passed once and was red once"),
            _ => (FlowProofVerdicts.Untold, $"without the item's own changes it was {Words(runs.Without is AgainOutcomes.Passed or AgainOutcomes.Red ? runs.WithoutAgain : runs.Without)}"),
        };
    }

    /// <summary>
    /// The owner of a red test among the other work items it was tried without, and why: the one that is needed - the test
    /// passed twice without its changes alone - where exactly one is, and all that was taken out for it is known to be its
    /// own; none where none is, where it may not be named, or where two or more are, for the test is red only with their
    /// changes together and neither is blamed alone.
    /// </summary>
    /// <param name="candidates">Each other item it was tried without.</param>
    /// <param name="other">Whether they are other than the step's own work item; false at a step of no work item.</param>
    public static (string? Owner, string Why) OwnerOf(IReadOnlyList<FlowProofCandidate> candidates, bool other = true)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var needed = candidates.Where(candidate => candidate.Verdict == FlowProofCandidateVerdicts.Needed).ToList();
        var whose = other ? "other work item" : "work item";

        return needed switch
        {
            [] when candidates.Count == 0 => (null, $"no {whose} whose folded changes this tree holds selected it, so who broke it is not known"),
            [] => (null, $"taking out no {whose}'s changes alone made it pass, so who broke it is not known"),
            [{ Known: true } one] => (one.Item, $"{one.Name} broke it: it passed without {one.Name}'s changes, twice"),
            [var one] => (null, $"it passed without {one.Name}'s changes, twice, but some of what was taken out for it may be another's, so it is not named"),
            _ => (null, $"it is red only with {string.Join(" and ", needed.Select(candidate => $"{candidate.Name}'s"))} changes together: taking out either made it pass, so neither is blamed alone"),
        };
    }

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
        _ => outcome,
    };

    /// <summary>
    /// How <paramref name="test"/> came out in a run whose line of its leg is <paramref name="line"/>: stopped where the
    /// leg has none, or one that is neither passed nor failed; a leg whose one red test is its build, red where its build
    /// failed and passed where it built; a leg whose one red test is its tests, by its verdict, not built where its build
    /// failed; a named test, as the run again said it, not built where the leg's build failed.
    /// </summary>
    /// <param name="line">The leg's line in the run; null where it has none.</param>
    /// <param name="test">The test's name; the leg's where the leg itself is its one red test.</param>
    /// <param name="whole">Whether the leg itself is its one red test.</param>
    /// <param name="build">Whether that one red test is the leg's build.</param>
    public static string Came(LedgerLine? line, string test, bool whole, bool build)
    {
        ArgumentNullException.ThrowIfNull(test);

        if (line is null || line.Verdict is not (LegVerdict.Passed or LegVerdict.Failed))
        {
            return FlowProofOutcomes.Stopped;
        }

        var built = line.Verdict == LegVerdict.Passed || line.Red is not null || line.Again is not null;

        if (whole)
        {
            return build ? built ? AgainOutcomes.Passed : AgainOutcomes.Red
                : line.Verdict == LegVerdict.Passed ? AgainOutcomes.Passed
                : built ? AgainOutcomes.Red
                : FlowProofOutcomes.Unbuilt;
        }

        return line.Again?.FirstOrDefault(again => string.Equals(again.Name, test, StringComparison.Ordinal)) is { } came ? came.Came
            : built ? AgainOutcomes.Unreported
            : FlowProofOutcomes.Unbuilt;
    }

    /// <summary>
    /// <paramref name="output"/> - a test step's - with what <paramref name="proof"/> made of each red leg: each red entry's
    /// <c>tests</c>, each red test with its verdict, its owner and why, whether it is red only in the combined code, each work
    /// item that selected it with how it came out in that item's own run, and what the run's red results say of it; and the
    /// output's <c>proof</c>, how many red tests each verdict holds and where the proof is kept. A step whose red legs were not
    /// proved says no test under each entry, and no proof.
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
        private readonly List<LegState> _legs = [.. red.Select(LegState.Of)];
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

                await CandidatesAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (still.Count > 0)
            {
                var untold = unknown;
                RerunView? view = null;

                if (untold is null)
                {
                    (view, untold) = await ViewAsync(own!, ofAgent: true, cancellationToken).ConfigureAwait(false);
                }

                if (untold is null)
                {
                    await WithoutAsync(view!.Copy, still, (test, came) => test.Without = came, (test, came) => test.WithoutAgain = came, $"without {_itemSaid}'s own changes", cancellationToken).ConfigureAwait(false);
                }

                foreach (var test in still)
                {
                    test.Untold = untold;
                }

                var known = view is not null && own!.Sides.Where(side => view.TakenOut.Contains(side.Path, StringComparer.Ordinal)).All(side => side.OwnerKnown);

                foreach (var test in Tests)
                {
                    test.Decide(_item, known);
                }

                await CandidatesAsync(cancellationToken).ConfigureAwait(false);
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
        /// the tree holds tried once, for all its tests: the tree without its changes, built and run twice. A test with
        /// exactly one needed - its changes known its own - is that item's.
        /// </summary>
        private async Task CandidatesAsync(CancellationToken cancellationToken)
        {
            var before = Tests.Where(test => test.Verdict == (_item is null ? FlowProofVerdicts.Red : FlowProofVerdicts.Before)).ToList();
            var whose = _item is null ? "work item" : "other work item";

            if (before.Count == 0)
            {
                return;
            }

            IReadOnlyList<FlowAffectedTests> entries;

            try
            {
                entries = [.. (owner._store.ReadAffectedTests(layout)?.Entries ?? []).Where(entry => entry.Item is { } item && !string.Equals(item, _item, StringComparison.Ordinal))];
            }
            catch (HarnessException unread)
            {
                foreach (var test in before)
                {
                    test.OwnerWhy = $"the run's record of affected tests could not be read, so no {whose} could be tried: {unread.Message.TrimEnd('.')}";
                }

                return;
            }

            foreach (var test in before)
            {
                test.Evidence = [.. entries.GroupBy(entry => entry.Item!, StringComparer.Ordinal).Select(item => Reach([.. item], test)).OfType<FlowProofReach>()];
                test.CombinedOnly = _item is null && test.Evidence.Count > 0 && test.Evidence.All(reach => reach.Came == AgainOutcomes.Passed);
            }

            var tried = before.SelectMany(test => test.Evidence.Select(reach => reach.Item)).Distinct(StringComparer.Ordinal).ToList();

            foreach (var item in tried)
            {
                var of = before.Where(test => test.Evidence.Any(reach => reach.Item == item)).ToList();
                var name = of[0].Evidence.First(reach => reach.Item == item).Name;
                ItemOwnChanges? theirs;

                try
                {
                    theirs = await owner._changes.OfAsync(ask.Place, ask.Context, item, reach: false, sides: true, cancellationToken).ConfigureAwait(false);
                }
                catch (HarnessException unread)
                {
                    Candidate(of, item, name, FlowProofVerdicts.Untold, $"what it changed itself could not be told: {unread.Message.TrimEnd('.')}", known: false);
                    continue;
                }

                if (theirs is null)
                {
                    continue;
                }

                // Its folded changes alone: what its agents have not folded is in no tree but theirs.
                var folded = theirs with { Sides = [.. theirs.Sides.Where(side => side.Fold is not null)], Doubts = [.. theirs.Doubts.Where(doubt => doubt.Fold is not null || doubt.Path is null)] };
                var (view, untold) = await ViewAsync(folded, ofAgent: false, cancellationToken).ConfigureAwait(false);

                if (untold is not null)
                {
                    Candidate(of, item, name, FlowProofVerdicts.Untold, untold, known: false);
                    continue;
                }

                // A tree that holds none of its folded changes is no tree it could have broken a test in.
                if (view!.TakenOut.Count == 0)
                {
                    continue;
                }

                var known = folded.Sides.Where(side => view.TakenOut.Contains(side.Path, StringComparer.Ordinal)).All(side => side.OwnerKnown);
                var first = new Dictionary<TestState, string>();
                var second = new Dictionary<TestState, string>();

                await WithoutAsync(view.Copy, of, (test, outcome) => first[test] = outcome, (test, outcome) => second[test] = outcome, $"without {name}'s folded changes", cancellationToken).ConfigureAwait(false);

                foreach (var test in of)
                {
                    var without = first.GetValueOrDefault(test);
                    var again = second.GetValueOrDefault(test);
                    var (verdict, why) = (without, again) switch
                    {
                        (AgainOutcomes.Passed, AgainOutcomes.Passed) => (FlowProofCandidateVerdicts.Needed, $"it passed without {name}'s changes, twice"),
                        (AgainOutcomes.Red, AgainOutcomes.Red) => (FlowProofCandidateVerdicts.NotNeeded, $"it was red without {name}'s changes too, twice"),
                        (AgainOutcomes.Passed, AgainOutcomes.Red) or (AgainOutcomes.Red, AgainOutcomes.Passed) => (FlowProofVerdicts.Changing, $"without {name}'s changes it passed once and was red once"),
                        _ => (FlowProofVerdicts.Untold, $"without {name}'s changes it was {Words(without is AgainOutcomes.Passed or AgainOutcomes.Red ? again : without)}"),
                    };

                    test.Candidates.Add(new FlowProofCandidate(item, name, verdict, why, known, without, again));
                }
            }

            foreach (var test in before)
            {
                if (test.OwnerWhy is null)
                {
                    (test.Owner, test.OwnerWhy) = OwnerOf(test.Candidates, other: _item is not null);
                }
            }
        }

        /// <summary>Marks each of <paramref name="tests"/> as tried without <paramref name="item"/> to one end, for all of them.</summary>
        private static void Candidate(IEnumerable<TestState> tests, string item, string name, string verdict, string why, bool known)
        {
            foreach (var test in tests)
            {
                test.Candidates.Add(new FlowProofCandidate(item, name, verdict, why, known, null, null));
            }
        }

        /// <summary>
        /// What another work item selected of <paramref name="test"/>'s leg that holds it, read from every entry of the run's
        /// record kept for that item - <paramref name="entries"/>, each naming it as its item: what its test steps chose, and
        /// the units a step of it kept under the key it filled - the choice first: the leg whole, the test's unit by what
        /// chose it, the unit named for the item, or - where the leg itself is the one red test - any unit of the leg; with
        /// how the test came out in the item's own run (<see cref="FlowAffectedTests.RanOf"/>), and the item named as a step
        /// of it filled its <c>affected</c> (<see cref="FlowAffectedTests.ItemName"/>). Null where none selected it: one
        /// reach for each item, however many entries it keeps.
        /// </summary>
        private static FlowProofReach? Reach(IReadOnlyList<FlowAffectedTests> entries, TestState test)
        {
            var kept = entries.OrderBy(entry => entry.Legs is null ? 1 : 0).ToList();
            var item = kept[0].Item!;
            var name = FlowAffectedTests.ItemSaid(item, kept.Select(entry => entry.ItemName).FirstOrDefault(named => named is { Length: > 0 }));

            if (kept.Select(entry => SelectedBy(entry, test, item, name)).FirstOrDefault(found => found is not null) is not { } reach)
            {
                return null;
            }

            return kept.Select(entry => entry.RanOf(test.Leg.Leg, test.Unit, test.Name, itself: test.Leg.Whole)).FirstOrDefault(ran => ran is not null) is { } own
                ? reach with { Came = own.Came, Verdict = own.Verdict, By = own.By }
                : reach;
        }

        /// <summary>What <paramref name="entry"/>, one of <paramref name="item"/>'s, selected of <paramref name="test"/>'s leg that holds it; null where it selected nothing of it.</summary>
        private static FlowProofReach? SelectedBy(FlowAffectedTests entry, TestState test, string item, string name)
        {
            var chosen = (entry.Legs ?? []).FirstOrDefault(leg => string.Equals(leg.Leg, test.Leg.Leg, StringComparison.Ordinal));

            return test.Unit is { } unit && entry.Everywhere.Contains(unit, StringComparer.Ordinal) ? new FlowProofReach(item, name, AffectedSources.Named, [])
                : chosen is null ? null
                : chosen.Whole ? new FlowProofReach(item, name, WholeSource, [])
                : test.Leg.Whole && chosen.Units.Count > 0 ? new FlowProofReach(item, name, UnitsSource, [])
                : test.Unit is { } held && chosen.Units.FirstOrDefault(each => string.Equals(each.Name, held, StringComparison.Ordinal)) is { } selected ? new FlowProofReach(item, name, selected.Source, selected.Path)
                : null;
        }

        /// <summary>
        /// The copy brought to a view of the step's tree without <paramref name="without"/>'s changes - the item's own, of
        /// every part that can be in the tree where <paramref name="ofAgent"/>, else as given - and why it is not the tree
        /// without them where it is not: a path not taken out, something of them not told, a copy not made.
        /// </summary>
        private async Task<(RerunView? View, string? Untold)> ViewAsync(ItemOwnChanges without, bool ofAgent, CancellationToken cancellationToken)
        {
            // What another agent of the same item has not folded is in no tree but its own.
            var inTree = ofAgent ? without with { Sides = [.. without.Sides.Where(side => side.Fold is not null || string.Equals(side.Agent, ask.Agent, StringComparison.Ordinal))] } : without;
            RerunView view;

            try
            {
                var commit = await owner._git.ResolveCommitAsync(ask.Tree, "HEAD", cancellationToken).ConfigureAwait(false);

                if (commit is null)
                {
                    return (null, "the tree stands on no commit, so no copy of it could be made");
                }

                view = await owner._copies.ViewAsync(layout, ask.Context.Layout.MainCheckoutRoot, ask.Tree, ask.Agent, commit, inTree, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException refused)
            {
                return (null, $"the copy without {(ofAgent ? "its" : "those")} changes could not be made: {refused.Message.TrimEnd('.')}");
            }

            _views.Add(new FlowProofView(inTree.Item, view.Copy, view.TakenOut, view.Untaken, view.Untold));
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

            return (view, $"the tree without {(ofAgent ? "its" : "those")} changes could not be made: {why}");
        }

        /// <summary>
        /// Runs <paramref name="tests"/> twice in the copy <paramref name="copy"/>: built there, then on that build - a leg
        /// whose one red test is its build built once, for a build reads the same inputs.
        /// </summary>
        private async Task WithoutAsync(string copy, IReadOnlyList<TestState> tests, Action<TestState, string> first, Action<TestState, string> second, string why, CancellationToken cancellationToken)
        {
            var legs = tests.Select(test => test.Leg).Distinct().ToList();
            var built = legs.Where(leg => leg.Build).ToList();
            var tested = legs.Where(leg => !leg.Build).ToList();

            await RunAsync(copy, built, build: true, skipBuild: false, $"{why}: its build", (test, came) =>
            {
                first(test, came);
                second(test, came);
            }, cancellationToken, tests).ConfigureAwait(false);
            await RunAsync(copy, tested, build: false, skipBuild: false, $"{why}, built there", first, cancellationToken, tests).ConfigureAwait(false);
            await RunAsync(copy, tested, build: false, skipBuild: true, $"{why}, once more on that build", second, cancellationToken, tests).ConfigureAwait(false);
        }

        /// <summary>
        /// One run of <paramref name="legs"/> in <paramref name="tree"/>, each asked of its red tests among
        /// <paramref name="only"/> (every one of them where none is given), each test told how it came out; nothing run where
        /// no leg is given. Its ledger is kept under the proof's records, and the proof written as it ends.
        /// </summary>
        private async Task RunAsync(string tree, IReadOnlyList<LegState> legs, bool build, bool skipBuild, string why, Action<TestState, string> told, CancellationToken cancellationToken, IReadOnlyList<TestState>? only = null)
        {
            var asked = legs
                .Select(leg => (Leg: leg, Tests: leg.Tests.Where(test => only is null || only.Contains(test)).ToList()))
                .Where(leg => leg.Tests.Count > 0)
                .ToList();

            if (asked.Count == 0)
            {
                return;
            }

            var number = _runs.Count + 1;
            var kept = Path.Combine(records, number.ToString(CultureInfo.InvariantCulture));
            var asks = asked.ToDictionary(leg => leg.Leg.Leg, leg => new AgainAsk(leg.Leg.Whole ? [] : [.. leg.Tests.Select(test => test.Named!)]), StringComparer.Ordinal);

            _runs.Add(new FlowProofRun(number, tree, why, [.. asks.Keys], build, skipBuild, kept));

            var result = await run(new RedRun(tree, asks, build, skipBuild, kept), cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            foreach (var (leg, tests) in asked)
            {
                var line = result?.Report.Lines.FirstOrDefault(each => string.Equals(each.Leg, leg.Leg, StringComparison.Ordinal));

                foreach (var test in tests)
                {
                    told(test, Came(line, test.Name, leg.Whole, leg.Build));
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

    /// <summary>One red leg as its proof goes: whether it named its red tests, and whether its one red test is its build.</summary>
    private sealed class LegState
    {
        public required string Leg { get; init; }

        /// <summary>Why the leg itself is its one red test; null where its run named its red tests.</summary>
        public string? WholeWhy { get; init; }

        public bool Whole => WholeWhy is not null;

        /// <summary>Whether its one red test is its build: its run named no test and read no report.</summary>
        public bool Build { get; init; }

        public List<TestState> Tests { get; } = [];

        /// <summary>
        /// The leg as its line names its red: each test its run reported red, each once - or the leg itself, where its run
        /// named none or not all of them, or read no report, its build failing.
        /// </summary>
        public static LegState Of(LedgerLine line)
        {
            var named = line.Red is { Unknown: null, Tests: [_, ..] } red ? red.Tests.DistinctBy(test => test.Name, StringComparer.Ordinal).ToList() : null;
            var state = new LegState
            {
                Leg = line.Leg,
                WholeWhy = named is not null ? null
                    : line.Red is null ? $"its run named no test red and read no report: it was red at {line.TailPhase ?? "its build"}, so its build is its one red test"
                    : line.Red.Unknown is { } unknown ? $"{unknown}, so the leg itself is its one red test"
                    : "its run named no test red, so the leg itself is its one red test",
                Build = named is null && line.Red is null,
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
        public FlowProofLeg Proved(bool ended) => new(Leg, [.. Tests.Select(test => test.Proved(ended))], WholeWhy);
    }

    /// <summary>One red test as its proof goes.</summary>
    private sealed class TestState
    {
        public required LegState Leg { get; init; }

        public required string Name { get; init; }

        public string? Unit { get; init; }

        /// <summary>The test as its run named it red; null where the leg itself is the one red test.</summary>
        public LegRedTest? Named { get; init; }

        public string? Again { get; set; }

        public string? Without { get; set; }

        public string? WithoutAgain { get; set; }

        /// <summary>Why the tree without the item's changes could not be made, where it could not.</summary>
        public string? Untold { get; set; }

        public string? Verdict { get; private set; }

        public string? Why { get; private set; }

        public string? Owner { get; set; }

        /// <summary>Why the owner is who it is, or not known; null where nothing is said of it.</summary>
        public string? OwnerWhy { get; set; }

        public List<FlowProofCandidate> Candidates { get; } = [];

        public IReadOnlyList<FlowProofReach> Evidence { get; set; } = [];

        /// <summary>Whether it is red only in the combined code (<see cref="FlowProofTest.CombinedOnly"/>).</summary>
        public bool CombinedOnly { get; set; }

        private FlowProofRuns Runs => new(AgainOutcomes.Red, Again, Without, WithoutAgain);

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
            };
    }
}
