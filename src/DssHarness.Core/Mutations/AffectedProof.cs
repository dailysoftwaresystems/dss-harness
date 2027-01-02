using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Mutations;

/// <summary>What <c>prove-affected-tests</c> was asked: the legs, and the arms of the registry.</summary>
public sealed record AffectedProofRequest : LegCommandRequest
{
    /// <summary>Only these arms of the registry, by id; <see langword="null"/> for every arm.</summary>
    public IReadOnlyList<string>? ArmNames { get; init; }
}

/// <summary>
/// The proof that the tests a work item's changes select miss none its changes break: for every selected leg and every
/// arm of the registry the tree's configuration names, the arm's change is made in the leg's own copy of the tree, given
/// to the selection the shipped flow makes of an item's changes - the codebase graph's view of the copy, the walk, the
/// leg's runner choosing among what it lists - and the leg is run twice through its own build: the units selected, then
/// every test. The arm is caught where every test it reddened in the whole run ran in the selected one, and missed
/// otherwise, each such test named with what the graph knows of it and what the change reached, each with the walk's
/// path, so the fix starts there. Nothing of it runs in an ordinary test run.
/// </summary>
/// <remarks>
/// <para>
/// The copy is the leg's own (<see cref="LocalTrees.Copy"/>): made, synced from the tree as it stands and built by the
/// machinery every leg command shares, so any leg whose tests the harness runs is proved as it is built and run, and the
/// tree's own files are only ever read. Each arm's texts are replaced together (<see cref="SiteEdit.ApplyAll"/>), and the
/// files put back and held to what they were before the next arm - however the arm ended, a stop among it.
/// </para>
/// <para>
/// The graph is the proof's own, kept under its records as a side-task's is (<see cref="OrchestratorLayout"/>): the
/// tree's base, seeded from the newest graph of the repository's runs, and a view of each leg's copy, synced as each arm
/// is told. The arm's change is made and asked of by the one owner of both (<see cref="ArmChange"/>): told as a fold's is
/// and asked as a work item's is, so what is proved is what a run chooses.
/// </para>
/// <para>
/// Which tests reddened, and which ran, is read from every report each run wrote (<see cref="ResultFiles.ReadTests"/>,
/// <see cref="ReportedTest.Red"/>), never from a digest's first failures.
/// </para>
/// <para>
/// A leg another machine runs is proved there, as <c>check-mutations</c> sweeps one there (<see cref="Workload"/>,
/// <see cref="MutationService.RemoteArguments"/>): the host's own tool proves the same arms in a copy of the leg's own that
/// a sync made there from this machine's tree, by the graph it makes of that copy, and answers with the leg's line, each
/// arm's proof beneath it. What the host kept stays there, each arm's line naming where.
/// </para>
/// </remarks>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="listings">Reads and verifies the registry, as every reader of it does.</param>
/// <param name="legRuns">Runs each selected leg through the machinery every leg command shares.</param>
/// <param name="builds">Builds a leg, as <c>test</c> builds it first.</param>
/// <param name="tests">Tests a leg.</param>
/// <param name="toolchains">Reads the compilers a leg's build identified.</param>
/// <param name="graph">The one graph service every graph is read and written by.</param>
/// <param name="fileSystem">Reads and writes the copy's sites, the arm's sides and the proof's records.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Says each arm's verdict as it is reached.</param>
public sealed class AffectedProof(
    IHarnessContextLoader contextLoader,
    ArmListingReader listings,
    LegRunService legRuns,
    IBuildService builds,
    ITestService tests,
    CMakeToolchainReader toolchains,
    ICodebaseGraphService graph,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output)
{
    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly ArmListingReader _listings = listings;
    private readonly LegRunService _legRuns = legRuns;
    private readonly IBuildService _builds = builds;
    private readonly ITestService _tests = tests;
    private readonly CMakeToolchainReader _toolchains = toolchains;
    private readonly ICodebaseGraphService _graphs = graph;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;

    /// <summary>The command's name.</summary>
    public const string CommandName = "prove-affected-tests";

    /// <summary>The directory of a run's records the proof keeps its own in: its graph, and each arm's records on each leg.</summary>
    public const string RecordsDirectoryName = "proof";

    /// <summary>The document each arm's records on a leg hold of it: its <see cref="ProofEntry"/>.</summary>
    public const string ArmDocumentName = "proof.json";

    /// <summary>What a leg's records of an arm call the run of what its change selects.</summary>
    public const string SelectedRun = "selected";

    /// <summary>What a leg's records of an arm call the leg's whole run.</summary>
    public const string WholeRun = "whole";

    /// <summary>
    /// What the proof has each leg do: build and test, as <c>test</c> does - and, on another machine, in a copy of its own
    /// there (<see cref="LegWorkload.CopyOnHosts"/>), as a sweep's leg works: an arm is made in that copy, and one made in
    /// the host's copy of the tree would be built by whatever other variant is built there meanwhile.
    /// </summary>
    public static LegWorkload Workload { get; } = LegWorkload.BuildAndTest with { CopyOnHosts = true };

    /// <summary>
    /// Proves every selected leg over every selected arm, and answers what the run reached: each leg's line carries each
    /// arm's <see cref="ProofEntry"/>, and the leg's verdict is the worst of them - failed where an arm was missed,
    /// unwitnessed where one could not be judged.
    /// </summary>
    /// <param name="request">What was asked.</param>
    /// <param name="runId">The run, begun before anything could refuse it.</param>
    /// <param name="cancellationToken">Stops the proof, each arm's files put back.</param>
    /// <exception cref="HarnessException">The registry cannot be read, as every reader of it is refused.</exception>
    public async Task<LegRunResult> ExecuteAsync(AffectedProofRequest request, RunId runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(runId);

        var forcing = await _legRuns.ForcingAsync(request.Directory, request.ForceLock, runId, cancellationToken).ConfigureAwait(false);
        var context = await _contextLoader.LoadAsync(request.Directory, cancellationToken).ConfigureAwait(false);
        var arms = await _listings.ReadAsync(context, request.ArmNames, CommandName, cancellationToken, sweeps: false).ConfigureAwait(false);
        var records = Path.Combine(context.Layout.RunDirectory(runId.Value), RecordsDirectoryName);
        var proof = new Proving(this, context, arms, records, runId, request.Isolation is not null ? new GraphAgentsWork(context.Config, context.Layout) : GraphAgentsWork.OfCheckout(context, platform), platform.PathComparison);

        // A host proving a leg for another machine is heard on that machine, beside its own line of this: it says whose they are.
        _output.Info(CommandName, request.Here is { } host ? $"records on {host}: '{records}'" : $"records: '{records}'");

        return await _legRuns
            .ExecuteAsync(
                CommandName,
                runId,
                new LegRunRequest(request.Directory, request.LegNames, forcing, request.Json, UseStaged: false, Time: false, request.Here, MutationService.RemoteArguments(request.ArmNames, selfTest: false))
                {
                    Workload = Workload,

                    // In the leg's own copy, which the arms are made in one at a time: the tree is only ever read. On a host a
                    // leg was sent to, the tree it was sent to is that copy.
                    LocalTrees = LocalTrees.Copy,
                    Watch = request.Watch,
                    BringsLeftBack = request.BringsLeftBack,
                    Isolation = request.Isolation,
                    Priority = request.Priority,
                },
                proof.LegAsync,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The arm's verdict on a leg in one line, as the command says it and the leg's line names it: what it came to, the
    /// units selected of those listed, and the time of both runs.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="entry">What the proof found of the arm there.</param>
    public static string Said(string leg, ProofEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var chosen = entry.WholeBecause is { } why ? $"the selection ran it whole ({why})"
            : entry.Listed is { } listed ? $"{ReportText.Counted(entry.Selected.Count, "unit")} selected of {listed.ToString(CultureInfo.InvariantCulture)} listed"
            : null;
        var timed = entry.SelectedSeconds is { } selected && entry.WholeSeconds is { } whole
            ? $"{Seconds(selected)} against {Seconds(whole)} whole"
            : null;

        return string.Join(
            "; ",
            new[] { $"arm '{entry.Arm}' on leg '{leg}': {entry.Verdict}", entry.Detail, chosen, timed }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>
    /// The tests <paramref name="whole"/> says reddened that <paramref name="selected"/> did not run, each once, in the order
    /// the whole run named them; and those it says reddened that the listing holds by no name: the judge of an
    /// arm. A test is held to what ran by the name it is found by in the listing the selection was chosen of
    /// (<see cref="AffectedLeg.Found"/>: by its source file, its project and its name, as its runner's listing keys
    /// it) - never by its name alone, which two files or two projects may share, nor by the name one report's form gives it,
    /// for the whole run writes the report the leg's command asks for and the selected one the harness's own. It counts as run
    /// where a test, or a source file's loading, the selected run reported as run is found by the same name: a unit chosen runs
    /// every test of it. A red one found by none - a hook's failure, a test no listing holds, a name its report's form writes
    /// otherwise than the runner lists it - is placed nowhere, and nothing of the arm can be judged by it. Linear: each test once.
    /// </summary>
    /// <param name="whole">Every test and loaded file the reports of the leg's whole run named.</param>
    /// <param name="selected">Every test and loaded file the reports of the run of what the arm selected named.</param>
    /// <param name="found">The name a reported test is found by in the listing the units were chosen of; none where it holds none.</param>
    public static (IReadOnlyList<ReportedTest> Outside, IReadOnlyList<ReportedTest> Unplaced) RedOutside(
        IEnumerable<ReportedTest> whole,
        IEnumerable<ReportedTest> selected,
        Func<ReportedTest, string?> found)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(found);

        var ran = new HashSet<string>(StringComparer.Ordinal);

        foreach (var test in selected)
        {
            if ((test.Ran || test.Loaded) && found(test) is { } name)
            {
                ran.Add(name);
            }
        }

        var outside = new List<ReportedTest>();
        var unplaced = new List<ReportedTest>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var test in whole)
        {
            if (!test.Red)
            {
                continue;
            }

            if (found(test) is not { } name)
            {
                if (seen.Add($"\0{Said(test)}"))
                {
                    unplaced.Add(test);
                }
            }
            else if (!ran.Contains(name) && seen.Add(name))
            {
                outside.Add(test);
            }
        }

        return (outside, unplaced);
    }

    /// <summary>A reported test as the proof says it: its name, and the file and the project its report names it in, where it names them.</summary>
    /// <param name="test">The test.</param>
    public static string Said(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Joined
            + (test.Source is { } source && source != test.Joined ? $" in '{source}'" : string.Empty)
            + (test.Project is { } project ? $" of project '{project}'" : string.Empty);
    }

    /// <summary>
    /// What the proof finds of an arm on a leg, from both its runs: the one judge of an arm. Only a run of what the changes
    /// choose is judged: a selection that ran the leg whole proves nothing of them, and is not judged. The whole run is
    /// judged only where every red it had is seen - none is where a report could not be read whole, the run came to no
    /// pass or failure its reports say, a process of it crashed, it failed with no red test read, or a red test names no
    /// unit its runner lists it by (a hook's failure) - and where each test the arm's C rows name reddened. Then every
    /// red test must have run in the selected run (<see cref="RedOutside"/>): caught where each did, missed otherwise,
    /// each such test named with where the graph knows it. A selection of nothing - the changes reach no test and
    /// no unit is named (<see cref="AffectedLeg.ReachedNothing"/>) - ran no test, and every red one is
    /// outside it: the proof selects as the flow selects, through the one owner of it beneath both.
    /// </summary>
    /// <param name="arm">The arm's id.</param>
    /// <param name="reds">The tests its C rows name.</param>
    /// <param name="ask">What its change was asked of.</param>
    /// <param name="chose">What the test service chose of the leg for it.</param>
    /// <param name="selected">The leg's line of the run of what it chose.</param>
    /// <param name="whole">The leg's line of its whole run; <see langword="null"/> where the selection ran it whole, which needs none.</param>
    /// <param name="ran">What the reports of the selected run name.</param>
    /// <param name="ranUnread">Why none of them read, where none did.</param>
    /// <param name="reported">What the reports of the whole run name.</param>
    /// <param name="wholeUnread">Why a report of the whole run did not read whole, where one did not.</param>
    internal static ProofEntry Judged(
        string arm,
        IReadOnlyList<string> reds,
        AffectedAsk ask,
        AffectedLeg chose,
        LegEntry selected,
        LegEntry? whole,
        IReadOnlyList<ReportedTest> ran,
        string? ranUnread,
        IReadOnlyList<ReportedTest> reported,
        string? wholeUnread)
    {
        var proved = new ProofEntry
        {
            Arm = arm,
            Verdict = ProofVerdicts.Caught,
            Listed = chose.Whole || chose.ReachedNothing ? null : chose.Listed,
            Selected = chose.Names,
            WholeBecause = chose.WholeBecause,
            Red = [.. reported.Where(test => test.Red).Select(test => test.Joined).Distinct(StringComparer.Ordinal)],
            SelectedSeconds = selected.TestCount is null ? null : selected.CommandTime.TotalSeconds,
            WholeSeconds = whole is { TestCount: not null } ? whole.CommandTime.TotalSeconds : null,
        };

        ProofEntry Unjudged(string why) => proved with { Verdict = ProofVerdicts.Unjudged, Detail = why };

        // A selection that ran the leg whole chose nothing to hold the reds to.
        if (chose.Whole || whole is null)
        {
            return Unjudged("the selection ran the leg whole, so it proves nothing of what the changes choose");
        }

        if (reported.Count == 0)
        {
            return Unjudged($"the leg's whole run wrote no report the proof reads, so which tests reddened is not known: {wholeUnread ?? "its invocation declares no test.results"}");
        }

        // Every red the whole run had is seen, or none of the arm is judged by part of them.
        if (wholeUnread is { } unread)
        {
            return Unjudged($"a report of the leg's whole run could not be read whole, so a test it reddened may be on none: {unread}");
        }

        if (whole.Verdict is not (LegVerdict.Passed or LegVerdict.Failed))
        {
            return Unjudged($"the leg's whole run came to {Verdicts.Display(whole.Verdict)}, not to a pass or a failure its reports say whole: {whole.Detail}");
        }

        if (whole.Digest is { Crashed: > 0 } crashed)
        {
            return Unjudged($"{ReportText.Counted(crashed.Crashed, "test")} of the leg's whole run crashed, and what a crashed process ran may be on no report");
        }

        if (whole.Verdict == LegVerdict.Failed && proved.Red.Count == 0)
        {
            return Unjudged($"the leg's whole run failed, and its reports name no test that did not pass, so what reddened is on none of them: {whole.Detail}");
        }

        // The arm says which tests its change reddens: one that did not proves nothing of it.
        var red = proved.Red.Select(Comparable).ToHashSet(StringComparer.Ordinal);

        if (reds.FirstOrDefault(declared => !red.Contains(Comparable(declared))) is { } quiet)
        {
            return Unjudged($"its C row's test '{quiet}' did not redden in the leg's whole run, so the arm proves nothing of it");
        }

        IReadOnlyList<ReportedTest> outside;

        if (chose.ReachedNothing)
        {
            // Nothing selected, nothing ran: every red test is outside the selection, each once.
            outside = [.. reported.Where(test => test.Red).DistinctBy(test => Said(test), StringComparer.Ordinal)];
        }
        else
        {
            if (chose.Found is not { } found)
            {
                return Unjudged($"no listing says which unit of {chose.Runner ?? "its runner"} a reported test is of, so what ran is not known");
            }

            if (ran.Count == 0 && ranUnread is { } unreadSelected && chose.Names.Count > 0)
            {
                return Unjudged($"the run of what it selects wrote no report the proof reads, so which tests it ran is not known: {unreadSelected}");
            }

            (outside, var unplaced) = RedOutside(reported, ran, found);

            if (unplaced.Count > 0)
            {
                return Unjudged(
                    $"the leg's whole run says {string.Join(", ", unplaced.Select(test => $"'{Said(test)}'"))} did not pass, and names no unit {chose.Runner} "
                    + "lists it by - a hook's failure, a test no listing holds, or a name its report's form writes otherwise - so which tests the arm reddens is not wholly known");
            }
        }

        if (outside.Count == 0)
        {
            return proved with { Detail = $"{ReportText.Counted(proved.Red.Count, "test")} reddened, each run by the selection" };
        }

        var known = ask.Answer.Known.Concat(ask.Answer.Tests.Select(reach => reach.Test))
            .GroupBy(test => Comparable(test.Qualified), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        return proved with
        {
            Verdict = ProofVerdicts.Missed,
            Detail = chose.ReachedNothing
                ? $"{ReportText.Counted(outside.Count, "red test")} the selection did not run: {AffectedAsk.SelectsNone}, so it ran none"
                : $"{ReportText.Counted(outside.Count, "red test")} the selection did not run",
            Missed =
            [
                .. outside.Select(test => new ProofMiss(
                    Said(test),
                    known.TryGetValue(Comparable(test.Joined), out var held) ? $"'{held.Path}' line {held.Start.ToString(CultureInfo.InvariantCulture)}" : null)),
            ],
            Reached = [.. ask.Answer.Tests.Select(reach => new ProofReach(reach.Test.Qualified, [.. reach.Path.Select(step => $"{step.Name} {step.Said}".Trim())]))],
        };
    }

    /// <summary>A test's name as a report and the graph both say it: a nested class's '+' read as the '.' the graph writes.</summary>
    internal static string Comparable(string test) => test.Replace('+', '.');

    /// <summary>Seconds as a line says them.</summary>
    private static string Seconds(double seconds) => $"{seconds.ToString("0.0", CultureInfo.InvariantCulture)} s";

    /// <summary>One proof, from its context and registry to each leg's line; of a tree whose legs run isolated, or one below the worktrees root, as one that may hold agents' work.</summary>
    private sealed class Proving(AffectedProof owner, HarnessContext context, SweepArms arms, string records, RunId runId, GraphAgentsWork? agentsWork, StringComparison comparison)
    {
        /// <summary>The proof's own graph, under its records: the tree's base, and a view of each leg's copy beside it.</summary>
        private readonly OrchestratorLayout _proofGraph = OrchestratorLayout.RecordLessGraph($"{CommandName}-{runId.Value}", records);

        /// <summary>Proves one leg: each arm its scope gives it, in the registry's order.</summary>
        public async Task<LegEntry> LegAsync(LegWork work, CancellationToken cancellationToken)
        {
            var started = Stopwatch.GetTimestamp();
            var leg = work.Leg;
            var entries = new List<ProofEntry>();

            foreach (var arm in ArmSelection.For(leg.Name, arms.Registry, arms.Selected, arms.Scopes).Driven)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var entry = arm.Kind == RedKind.BuildRed
                    ? new ProofEntry
                    {
                        Arm = arm.Id,
                        Verdict = ProofVerdicts.LeftOut,
                        Detail = $"it is {MutationRegistryParser.BuildRed}, and reddens no test: the proof judges the tests an arm reddens",
                    }
                    : await ArmAsync(work, arm, cancellationToken).ConfigureAwait(false);

                entries.Add(entry);
                Say(leg.Name, entry);
            }

            var missed = entries.Count(entry => entry.Verdict == ProofVerdicts.Missed);
            var unjudged = entries.Count(entry => entry.Verdict == ProofVerdicts.Unjudged);
            var caught = entries.Count(entry => entry.Verdict == ProofVerdicts.Caught);

            return new LegEntry
            {
                Leg = leg.Name,
                Verdict = missed > 0 ? LegVerdict.Failed : unjudged > 0 ? LegVerdict.Unwitnessed : LegVerdict.Passed,
                Detail = $"{ReportText.Counted(caught, "arm")} caught, {missed.ToString(CultureInfo.InvariantCulture)} missed, "
                    + $"{unjudged.ToString(CultureInfo.InvariantCulture)} not judged",
                Duration = Stopwatch.GetElapsedTime(started),
                Records = records,
                Proofs = entries,
            };
        }

        /// <summary>Says <paramref name="entry"/> as it is reached: a pass as one, a miss with what it missed and what was reached.</summary>
        private void Say(string leg, ProofEntry entry)
        {
            var line = Said(leg, entry);

            switch (entry.Verdict)
            {
                case ProofVerdicts.Caught or ProofVerdicts.LeftOut:
                    owner._output.Ok(CommandName, line);
                    break;

                default:
                    owner._output.Fail(CommandName, line);
                    break;
            }

            foreach (var miss in entry.Missed)
            {
                owner._output.Info(CommandName, miss.Known is { } known
                    ? $"  missed '{miss.Test}': the graph knows it at {known}, and the walk from the arm's change did not reach it"
                    : $"  missed '{miss.Test}': the graph knows no test of that name, so nothing of it was walked");
            }

            if (entry.Missed.Count > 0)
            {
                foreach (var reach in entry.Reached)
                {
                    owner._output.Info(CommandName, $"  reached '{reach.Test}': {string.Join(", then ", reach.Path)}");
                }

                if (entry.Reached.Count == 0)
                {
                    owner._output.Info(CommandName, "  the change reached no test");
                }
            }

            if (entry.Records is { } kept)
            {
                owner._output.Info(CommandName, $"  records: '{kept}'");
            }
        }

        /// <summary>
        /// Proves <paramref name="arm"/> on the leg of <paramref name="work"/>: made in its copy, asked of, run selected and
        /// whole, judged, and its files put back - however it ended.
        /// </summary>
        private async Task<ProofEntry> ArmAsync(LegWork work, MutationArm arm, CancellationToken cancellationToken)
        {
            var leg = work.Leg;
            var copy = leg.HostTreeRoot;
            var kept = Path.Combine(records, leg.Name, arm.Id);

            owner._fileSystem.CreateDirectory(kept);

            // The registry was held to the tree as it was read, and the copy is that tree, so a text that does not apply
            // says the tree moved.
            var (made, unmade) = ArmChange.Made(owner._fileSystem, copy, arm);

            if (unmade is { } why)
            {
                return new ProofEntry { Arm = arm.Id, Verdict = ProofVerdicts.Unjudged, Detail = $"it was not made in the leg's copy: {why}", Records = kept };
            }

            try
            {
                foreach (var file in made)
                {
                    await owner._fileSystem.WriteAllBytesAtomicAsync(TreeRegistryFiles.In(copy, file.Site), file.Edited, cancellationToken).ConfigureAwait(false);
                }

                return await JudgedAsync(work, arm, made, kept, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Put back whatever ended the arm, and held to what the copy held: a copy left mutated would be read by the
                // next arm, and by the leg's next run until a sync makes it the tree's again.
                foreach (var file in made)
                {
                    var path = TreeRegistryFiles.In(copy, file.Site);

                    await owner._fileSystem.WriteAllBytesAtomicAsync(path, file.Pristine, CancellationToken.None).ConfigureAwait(false);

                    if (!owner._fileSystem.ReadAllBytes(path).AsSpan().SequenceEqual(file.Pristine))
                    {
                        throw new HarnessException(
                            HarnessExit.InternalError,
                            $"'{path}' could not be put back as it was before arm '{arm.Id}': the leg's copy holds the mutant, until a "
                            + "sync makes it the tree's again.");
                    }
                }
            }
        }

        /// <summary>
        /// The arm, made in the leg's copy: its change asked of, the units it selects run, every test run, and what reddened
        /// held to what ran.
        /// </summary>
        private async Task<ProofEntry> JudgedAsync(
            LegWork work,
            MutationArm arm,
            IReadOnlyList<ArmFile> made,
            string kept,
            CancellationToken cancellationToken)
        {
            var leg = work.Leg;

            // The copy's view of the proof's graph, the arm made in it, asked of as a work item's test step asks of its
            // item's: what is proved is what a run chooses. A leg proved in the tree itself - the copy a host was sent it
            // in - is asked of the graph's base, which is that tree's: a view of it would be a second graph of one tree.
            var ask = await ArmChange.AskAsync(
                owner._graphs,
                owner._fileSystem,
                new CodebaseGraphSync(
                    context.Layout,
                    _proofGraph,
                    CodebaseGraphShape.Default,
                    context.Config.Worktrees.Root,
                    Rebuild: false,
                    $"{CommandName}: arm '{arm.Id}' on leg '{leg.Name}'")
                {
                    Worktree = string.Equals(leg.HostTreeRoot, context.Layout.MainCheckoutRoot, comparison)
                        ? null
                        : new CodebaseGraphWorktree($"leg-{leg.Name}", leg.HostTreeRoot),
                    AgentsWork = agentsWork,
                },
                arm.Id,
                made,
                Path.Combine(kept, "sides"),
                AffectedRunners.StartPrograms(context.Config, leg.HostTreeRoot, owner._fileSystem),
                cancellationToken).ConfigureAwait(false);

            owner._fileSystem.WriteAllTextAtomic(Path.Combine(kept, OrchestratorLayout.AffectedAskFileName), JsonSerializer.Serialize(ask, ReportJson.Options), cancellationToken);

            // The units the change selects, run as a work item's test step runs them: built first, then chosen among what
            // the leg's runner lists of the build.
            var selectedRun = Path.Combine(kept, SelectedRun);
            var selected = await LegTestRun.RunAsync(
                owner._builds,
                owner._tests,
                owner._toolchains,
                work with { RunDirectory = selectedRun },
                [],
                new TestLegsRequest { Directory = leg.HostTreeRoot, LegNames = [leg.Name], Affected = ask, Finds = true },
                cancellationToken).ConfigureAwait(false);

            if (selected.Affected is not { } chose)
            {
                return Done(new ProofEntry
                {
                    Arm = arm.Id,
                    Verdict = ProofVerdicts.Unjudged,
                    Detail = $"the run of what it selects made no choice - its build or its listing ended first: {selected.Detail}",
                });
            }

            // Every test, run as the build the selected run made left them - but where the selection ran the leg whole, which
            // proves nothing of the arm (Judged), and would only run the same again.
            var wholeRun = Path.Combine(kept, WholeRun);
            var whole = chose.Whole
                ? null
                : await LegTestRun.RunAsync(
                    owner._builds,
                    owner._tests,
                    owner._toolchains,
                    work with { RunDirectory = wholeRun },
                    [],
                    new TestLegsRequest { Directory = leg.HostTreeRoot, LegNames = [leg.Name], SkipBuild = true },
                    cancellationToken).ConfigureAwait(false);

            var (ran, ranUnread) = Reported(owner._fileSystem, selectedRun, leg.Name);
            (IReadOnlyList<ReportedTest> reported, string? wholeUnread) = whole is null ? ([], null) : Reported(owner._fileSystem, wholeRun, leg.Name);

            return Done(Judged(arm.Id, arm.Reds, ask, chose, selected, whole, ran, ranUnread, reported, wholeUnread));

            ProofEntry Done(ProofEntry entry)
            {
                var told = entry with { Records = kept };

                owner._fileSystem.WriteAllTextAtomic(Path.Combine(kept, ArmDocumentName), JsonSerializer.Serialize(told, ReportJson.Options), cancellationToken);

                return told;
            }
        }
    }

    /// <summary>
    /// Every test the reports a run of the leg wrote name, and every source file they say was loaded, each report read
    /// whole as far as it reads; and why none read, where none did.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="runDirectory">The run's records.</param>
    /// <param name="leg">The leg, by its name.</param>
    internal static (IReadOnlyList<ReportedTest> Tests, string? Why) Reported(IFileSystem fileSystem, string runDirectory, string leg)
    {
        var directory = new LegRecords(runDirectory, leg).Under(TestResults.DirectoryName);
        var told = new List<ReportedTest>();
        var problems = new List<string>();

        if (!fileSystem.IsDirectoryOrUnlooked(directory))
        {
            return (told, $"'{directory}' is not there");
        }

        foreach (var file in fileSystem.EnumerateFiles(directory, recursive: true).Order(StringComparer.Ordinal))
        {
            var tests = new List<ReportedTest>();

            try
            {
                if (ResultFiles.ReadTests(() => fileSystem.OpenRead(file), tests.Add) is { } problem)
                {
                    problems.Add($"'{file}': {problem}");
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                problems.Add($"'{file}': {ex.Message}");
            }

            told.AddRange(tests);
        }

        return (told, problems.Count > 0 ? ReportText.Apart(problems) : told.Count == 0 ? $"no file under '{directory}' names a test" : null);
    }
}
