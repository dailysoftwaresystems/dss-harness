using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Execution;

/// <summary>One row of the per-leg table.</summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Verdict">The one verdict it reached.</param>
/// <param name="Duration">Its wall time, or <see cref="TimeSpan.Zero"/> when it never ran.</param>
/// <param name="Detail">
/// What produced the verdict, and nothing else. Deliberately without the timing mark: the mark is
/// composed where the table is rendered, so a ledger carried from one machine to another is not
/// marked again by each of them.
/// </param>
/// <param name="TimingsSuspect">
/// Whether its durations mean anything. Never part of the verdict: a host that slept, or a clock
/// that stepped, makes a duration meaningless, and whether the code passed is a separate fact.
/// </param>
/// <param name="TimingNotes">Why the timings are suspect, one reason per note.</param>
/// <param name="CommandTime">The time the leg's own commands took.</param>
/// <param name="Overhead">What the harness spent on syncing, fingerprinting and sampling.</param>
/// <param name="TestCount">How many tests it reported running, where a count pattern extracted one.</param>
/// <param name="Timings">What its phases reported about their own timing under <c>--time</c>: every mark, read as it is asked for.</param>
public sealed record LedgerLine(
    string Leg,
    LegVerdict Verdict,
    TimeSpan Duration,
    string Detail,
    bool TimingsSuspect,
    IReadOnlyList<string> TimingNotes,
    TimeSpan CommandTime,
    TimeSpan Overhead,
    int? TestCount,
    IEnumerable<TimingMark> Timings)
{
    /// <summary>
    /// Where the leg's records are when another host ran it, or <see langword="null"/> when they are
    /// in this run's own directory.
    /// </summary>
    public string? RunDirectory { get; init; }

    /// <summary>The run a host ran the leg under; <see langword="null"/> for a leg this machine ran.</summary>
    public RunId? HostRunId { get; init; }

    /// <summary>
    /// The code the line's verdict was reached in where the verdict alone does not say it, as the one rule of a line's code
    /// gives it of the entry's (<see cref="Verdicts.CodeCarried"/>, <see cref="LegEntry.ExitCode"/>); <see langword="null"/>
    /// where the entry holds none, or one beside a pass, the code of success or the verdict's own. Read by the run's exit
    /// (<see cref="LedgerReport.ExitCodeGiven"/>), and written in the line's <c>--json</c> as <c>exitCode</c> where it is
    /// there, which a host answers the machine that dispatched the leg in (<see cref="LedgerDocumentLeg.ExitCode"/>).
    /// </summary>
    public int? ExitCode { get; init; }

    /// <summary>
    /// The directory the run kept this leg's own records in, wherever the leg ran; <see langword="null"/> for a leg that
    /// kept none.
    /// </summary>
    public string? Records { get; init; }

    /// <summary>Each phase log in <see cref="Records"/>, by phase, in the order of their names; empty where none are.</summary>
    public IReadOnlyList<PhaseLogFile> Logs { get; init; } = [];

    /// <summary>The log of the phase a leg another machine ran did not pass, brought back to this one, as <see cref="LegEntry.LogBroughtBack"/> says.</summary>
    public string? LogBroughtBack { get; init; }

    /// <summary>Where this machine keeps the line another machine answered for the leg, as <see cref="LegEntry.HostLedger"/> says.</summary>
    public string? HostLedger { get; init; }

    /// <summary>
    /// The log of <see cref="TailPhase"/> among the leg's own records, wherever it ran - a host's spelled as the host spells
    /// it - found as every log is named for its phase (<see cref="PhaseLogs.NameFor"/>): a runner's step
    /// <c>build (2/2)</c> is kept as <c>build (2-2)</c>; <see langword="null"/> where the leg holds no failing phase, or no
    /// log of it.
    /// </summary>
    public string? TailLog => TailPhase is { } phase ? LogOf(phase) : null;

    /// <summary>
    /// The whole log of the phase the leg did not pass, as it is on this machine - the one place that says where: a leg
    /// this machine ran keeps it among its own records (<see cref="TailLog"/>), and the one a host ran is brought back
    /// into this run's (<see cref="LogBroughtBack"/>); <see langword="null"/> where neither is, as of a leg with no failing
    /// phase, or a host's whose log could not be brought back.
    /// </summary>
    public string? FailingLog => HostRunId is null ? TailLog : LogBroughtBack;

    /// <summary>
    /// The whole log of each phase the leg did not pass, with that phase, each as it is on this machine: the one that stands
    /// for the leg first (<see cref="FailingLog"/>), then each other shard's of its tests that did not pass, in order, and
    /// their whole command's where they were held to it and it did not pass. None that is not here.
    /// </summary>
    public IReadOnlyList<PhaseLogFile> FailingLogs
        =>
        [
            .. new[] { (Phase: TailPhase, Log: FailingLog) }
                .Concat((Shards?.Ran ?? [])
                    .Select(shard => (shard.Phase, shard.LogBroughtBack))
                    .Append((Shards?.Whole?.Phase, Shards?.Whole?.LogBroughtBack))
                    .Where(ran => ran.Phase != TailPhase)
                    .Select(ran => (ran.Phase, Log: HostRunId is not null ? ran.LogBroughtBack : ran.Phase is { } phase ? LogOf(phase) : null)))
                .Where(failing => failing is { Phase: not null, Log: not null })
                .Select(failing => new PhaseLogFile(failing.Phase!, failing.Log!)),
        ];

    /// <summary>The log of <paramref name="phase"/> among the leg's records, as the machine that ran it spells it.</summary>
    private string? LogOf(string phase) => Logs.FirstOrDefault(log => log.Phase == PhaseLogs.NameFor(phase))?.File;

    /// <summary>Each phase the leg ran, with its own time, as <see cref="LegEntry.Phases"/> says.</summary>
    public IReadOnlyList<PhaseRecord> Phases { get; init; } = [];

    /// <summary>The steps the leg's operating system does not run, by name.</summary>
    public IReadOnlyList<string> SkippedSteps { get; init; } = [];

    /// <summary>The steps the leg ran - its runner's action's, or the runner's own phases - by name, in the order they ran.</summary>
    public IReadOnlyList<string> RanSteps { get; init; } = [];

    /// <summary>The manual steps the leg ran, by name.</summary>
    public IReadOnlyList<string> ManualSteps { get; init; } = [];

    /// <summary>The steps of the runner's action the run did not select, by name.</summary>
    public IReadOnlyList<string> UnselectedSteps { get; init; } = [];

    /// <summary>Every item the detail stands for, whole, as <see cref="LegEntry.Named"/> says.</summary>
    public IReadOnlyList<string> Named { get; init; } = [];

    /// <summary>What the leg's build lacks, as <see cref="LegEntry.Lacks"/> says.</summary>
    public BuildLacks? Lacks { get; init; }

    /// <summary>Who can mend what the leg ended on, as <see cref="LegEntry.Mend"/> says.</summary>
    public EndMend? Mend { get; init; }

    /// <summary>Whether nothing of the leg ran for a copy too deep for its machine, as <see cref="LegEntry.PathTooLong"/> says.</summary>
    public bool PathTooLong { get; init; }

    /// <summary>The last lines the leg's last phase that did not pass printed, as <see cref="LegEntry.LogTail"/> says.</summary>
    public IReadOnlyList<string> LogTail { get; init; } = [];

    /// <summary>Which line of its phase's output the last of <see cref="LogTail"/> is, as <see cref="LegEntry.LogTailEnds"/> says.</summary>
    public long? LogTailEnds { get; init; }

    /// <summary>Whether the phase of <see cref="LogTail"/> was ended before it ended itself, as <see cref="LegEntry.CutShort"/> says.</summary>
    public bool CutShort { get; init; }

    /// <summary>The phase <see cref="LogTail"/>'s lines are of, as <see cref="LegEntry.TailPhase"/> says.</summary>
    public string? TailPhase { get; init; }

    /// <summary>The compilers CMake configured the leg's build with.</summary>
    public IReadOnlyList<Build.CompilerFact> Compilers { get; init; } = [];

    /// <summary>The developer environment the leg's processes started in, where it was set up.</summary>
    public Hosts.DeveloperEnvironmentFact? DeveloperEnvironment { get; init; }

    /// <summary>What the leg did with each set-up its work named, as <see cref="LegEntry.SetUps"/> says.</summary>
    public IReadOnlyList<SetUps.SetUpFact> SetUps { get; init; } = [];

    /// <summary>Why the leg was placed where it ran, as <see cref="LegEntry.Chosen"/> says.</summary>
    public LegChosen? Chosen { get; init; }

    /// <summary>How the leg's machine took it, as <see cref="LegEntry.Admission"/> says.</summary>
    public AdmissionFact? Admission { get; init; }

    /// <summary>The line as a model is told it: neither its detail nor one of an arm or a shard names another leg or run that holds the machine (<see cref="SlotEntry.Unnamed"/>).</summary>
    internal LedgerLine ForAModel()
        => this with
        {
            Detail = SlotEntry.Unnamed(Detail),
            Arms = [.. Arms.Select(arm => arm with { Detail = SlotEntry.Unnamed(arm.Detail) })],
            Shards = Shards is null ? null : Shards with { Ran = [.. Shards.Ran.Select(shard => shard with { Detail = shard.Detail is { } detail ? SlotEntry.Unnamed(detail) : null })] },
        };

    /// <summary>What the leg's build directory held and the room on its filesystem, as <see cref="LegEntry.Space"/> says.</summary>
    public BuildSpace? Space { get; init; }

    /// <summary>Each file the leg's steps kept, as <see cref="LegEntry.KeptOutputs"/> says.</summary>
    public IReadOnlyList<string> KeptOutputs { get; init; } = [];

    /// <summary>What the leg's test invocation kept as failure evidence, as <see cref="LegEntry.KeptOnFailure"/> says.</summary>
    public KeptOnFailure? KeptOnFailure { get; init; }

    /// <summary>The units the leg's build failed to build, as <see cref="LegEntry.FailedUnits"/> says.</summary>
    public Build.FailedUnits? FailedUnits { get; init; }

    /// <summary>The shards the leg's tests were split into, as <see cref="LegEntry.Shards"/> says.</summary>
    public Testing.Shards.LegShards? Shards { get; init; }

    /// <summary>What a work item's changes chose of the leg's tests, as <see cref="LegEntry.Affected"/> says.</summary>
    public Testing.Affected.AffectedLeg? Affected { get; init; }

    /// <summary>Every test the leg's run reported red, as <see cref="LegEntry.Red"/> says.</summary>
    public Testing.LegRed? Red { get; init; }

    /// <summary>Of a run again of the leg's red tests, how each came out, as <see cref="LegEntry.Again"/> says.</summary>
    public IReadOnlyList<Testing.Affected.LegAgainTest>? Again { get; init; }

    /// <summary>Of a run of tests named to run that ran, how each name came out, as <see cref="LegEntry.Asked"/> says.</summary>
    public IReadOnlyList<Testing.Affected.LegAgainTest>? Asked { get; init; }

    /// <summary>
    /// Of a leg whose tests ran under a filter given their runner as written, or in a work item's own run, every test its
    /// reports named, as <see cref="LegEntry.Reported"/> says.
    /// </summary>
    public Testing.LegReported? Reported { get; init; }

    /// <summary>Of a leg that ran inside the operating system's isolation, what its runner was given to leave out for it, as <see cref="LegEntry.NotRunIsolated"/> says.</summary>
    public IReadOnlyList<string> NotRunIsolated { get; init; } = [];

    /// <summary>Where a call asked for the leg's listing, each unit its runner listed, as <see cref="LegEntry.Listed"/> says.</summary>
    public IReadOnlyList<Testing.Affected.LegListedUnit>? Listed { get; init; }

    /// <summary>What the leg's failing phase digested to, as <see cref="LegEntry.Digest"/> says: the typed errors, whole.</summary>
    public ResultDigest? Digest { get; init; }

    /// <summary>Each mutation arm the leg was asked about, as <see cref="LegEntry.Arms"/> says.</summary>
    public IReadOnlyList<ArmEntry> Arms { get; init; } = [];

    /// <summary>Each arm the proof of affected tests proved on the leg, as <see cref="LegEntry.Proofs"/> says.</summary>
    public IReadOnlyList<Mutations.ProofEntry> Proofs { get; init; } = [];

    /// <summary>The tree the leg worked in, as <see cref="LegEntry.Tree"/> says.</summary>
    public WorkedTree? Tree { get; init; }

    /// <summary>What <c>check-mutations --pending</c> made of the leg's arms, as <see cref="LegEntry.PendingSweep"/> says.</summary>
    public PendingSweep? PendingSweep { get; init; }

    /// <summary>Each control of the leg's sweep that did not pass, as <see cref="LegEntry.Controls"/> says.</summary>
    public IReadOnlyList<ControlEntry> Controls { get; init; } = [];

    /// <summary>What each start of the leg's command on its host that failed before anything ran said, as <see cref="LegEntry.Retried"/> says.</summary>
    public IReadOnlyList<string> Retried { get; init; } = [];

    /// <summary>Each try the leg's work made of an ssh host lost under it, as <see cref="LegEntry.Outages"/> says.</summary>
    public IReadOnlyList<Hosts.HostOutage> Outages { get; init; } = [];

    /// <summary>Where this machine kept <see cref="Outages"/>, as <see cref="LegEntry.OutagesRecord"/> says.</summary>
    public string? OutagesRecord { get; init; }

    /// <summary>
    /// The project whose tests the leg counted, as the test that reached its runner recorded it;
    /// <see langword="null"/> where no test counted any, or the leg resolves no project.
    /// </summary>
    public string? Project { get; init; }

    /// <summary>Which of <see cref="Project"/>'s test sets the count belongs to; <see langword="null"/> for its shared set.</summary>
    public string? TestSet { get; init; }

    /// <summary>
    /// Why the leg's test count stands apart from the others of its project and test set - how many it
    /// ran, and how many the rest ran - or <see langword="null"/> where it does not. Never part of the
    /// verdict, and never a timing mark: a count says nothing about the clock.
    /// </summary>
    public string? TestCountNote { get; init; }

    /// <summary>Whether the leg's test count stands apart from the others of its project and test set.</summary>
    public bool TestCountDiffers => TestCountNote is not null;
}

/// <summary>
/// The per-leg ledger a run ends with: the table a reader sees, and the same facts as data.
/// </summary>
/// <remarks>
/// One table, whatever command produced it, because a gate is read by whoever is on call and not
/// by the person who wrote the command. <c>--json</c> emits the same ledger, so a leg that
/// silently skipped its emulated arm is as visible to a script as to a reader.
/// </remarks>
public sealed class LedgerReport
{
    /// <summary>The table's column headings, in order.</summary>
    public static IReadOnlyList<string> Headings { get; } = ["LEG", "VERDICT", "DURATION", "DETAIL"];

    private static readonly JsonSerializerOptions JsonOptions = ReportJson.Options;

    /// <summary>Tells each text as it was written: a document read on the machine that wrote it.</summary>
    private static readonly Func<string, string> AsWritten = text => text;

    private LedgerReport(
        IReadOnlyList<LedgerLine> lines,
        IReadOnlyList<(string Leg, SetUps.SetUpFact SetUp)> lineless,
        IReadOnlyList<(string Leg, string Record)> outageRecords,
        IReadOnlyList<LegCopy> copies)
    {
        Lines = lines;
        Lineless = lineless;
        OutageRecords = outageRecords;
        Copies = copies;
        Verdict = Verdicts.Worst(lines.Select(line => line.Verdict));
    }

    /// <summary>What each leg that ended with no line - stopped before its work reached a verdict - did with its set-ups.</summary>
    public IReadOnlyList<(string Leg, SetUps.SetUpFact SetUp)> Lineless { get; }

    /// <summary>One row per leg, in the order the legs were recorded.</summary>
    public IReadOnlyList<LedgerLine> Lines { get; }

    /// <summary>
    /// Where each leg's tries of a lost host were kept as they were made (<see cref="LegRecords.Outages"/>) - one with a line,
    /// or one stopped with none - in the order the first of each was kept: told in the text and the data however the run ended.
    /// </summary>
    public IReadOnlyList<(string Leg, string Record)> OutageRecords { get; }

    /// <summary>
    /// Each leg the run placed and the place it works in - for a leg a host runs, which tree syncs to which of its copies -
    /// as the run said them before anything synced (<see cref="LegLedger.Copies"/>); none where no leg reached a host.
    /// </summary>
    public IReadOnlyList<LegCopy> Copies { get; }

    /// <summary>
    /// The verdict that decides the run: the most fundamental one any leg reached. A leg whose
    /// inputs moved is not reported as failed even if its tests failed, because what failed was a
    /// tree that never existed.
    /// </summary>
    public LegVerdict Verdict { get; }

    /// <summary>
    /// The verdict of a run that left <paramref name="unfinished"/> with no line: a failure one of its legs reached, and
    /// otherwise <see langword="null"/>, for a run some leg of which was never judged did not pass.
    /// </summary>
    /// <param name="unfinished">The legs a stop left with no line; none where every leg has one.</param>
    public LegVerdict? VerdictGiven(IReadOnlyList<string> unfinished)
    {
        ArgumentNullException.ThrowIfNull(unfinished);

        return unfinished.Count == 0 || Verdicts.IsFailure(Verdict) ? Verdict : null;
    }

    /// <summary>The exit code the run reports.</summary>
    /// <remarks>
    /// Computed here rather than at each caller so that the table, the JSON and the process agree.
    /// A run where nothing failed but a leg reached no verdict of its own is <see cref="HarnessExit.Incomplete"/>,
    /// read from which legs reached none (<see cref="Complete"/>) rather than from the worst verdict alone: a skip
    /// once mapped to success, and reading the worst verdict's code alone is how a leg nobody could reach came to
    /// print as a pass.
    /// </remarks>
    public int ExitCode => ExitCodeGiven(cancelled: false, unfinished: []);

    /// <summary>The exit code this run reports, given what only its caller knows.</summary>
    /// <remarks>
    /// The rows cannot show a run that stopped early or left a leg running, so the caller that can
    /// see those supplies them here rather than deciding a code of its own. One derivation, read by
    /// the summary and by the JSON alike, so the two cannot drift apart.
    /// </remarks>
    /// <param name="cancelled">Whether the run was interrupted before it finished.</param>
    /// <param name="unfinished">The legs still running when it stopped.</param>
    public int ExitCodeGiven(bool cancelled, IReadOnlyList<string> unfinished)
    {
        ArgumentNullException.ThrowIfNull(unfinished);

        // A failure's own code where anything failed - of the lines of the verdict ranked first, the highest code among
        // them, each line's the code it carries where its verdict alone does not say it (LedgerLine.ExitCode), by the one
        // rule of a removal that leaves copies (Verdicts.OfARemoval), so a clean whose hosts' copies a refusal left ends in
        // 13 and never in the failed verdict's 20, and lines that carry none end in their verdict's code; otherwise
        // incomplete wherever a leg reached no verdict of its own, read from the same rows the summary names them from. A
        // leg still running when the run stopped has no row, and reached none either.
        return cancelled ? HarnessExit.Cancelled
            : !Passed ? Verdicts.OfARemoval([.. Lines.Select(line => (line.Verdict, line.ExitCode ?? Verdicts.ExitCodeFor(line.Verdict)))], interrupted: false).ExitCode!.Value
            : Complete && unfinished.Count == 0 ? HarnessExit.Success
            : HarnessExit.Incomplete;
    }

    /// <summary>
    /// Why this run ended as its code says, where the code alone cannot: <see cref="OutcomeCause.LockHeld"/> where that
    /// code is <see cref="HarnessExit.Refused"/> and every leg that did not pass was refused-locked - a lock another run
    /// holds turned each away, and nothing else went wrong, which a caller that can wait waits out - and
    /// <see cref="OutcomeCause.None"/> otherwise.
    /// </summary>
    /// <param name="cancelled">Whether the run was interrupted before it finished.</param>
    /// <param name="unfinished">The legs still running when it stopped.</param>
    /// <remarks>
    /// Derived beside <see cref="ExitCodeGiven"/> and from it, so a run interrupted, or one a worse verdict decides,
    /// never reads as waiting on a lock its code does not say. Refused-locked ranks above a failure of the code, so a run
    /// where one leg failed and another met a held lock exits 13 as well: waited out, it would fail again, so it is no
    /// lock to wait on - nor is one with a leg left unreached, still running, or a set-up it left up.
    /// </remarks>
    public OutcomeCause CauseGiven(bool cancelled, IReadOnlyList<string> unfinished)
        => ExitCodeGiven(cancelled, unfinished) == HarnessExit.Refused
            && unfinished.Count == 0
            && LeftRunning.Count == 0
            && Lines.All(line => line.Verdict == LegVerdict.RefusedLocked || Verdicts.Describe(line.Verdict).ExitCode == HarnessExit.Success)
                ? OutcomeCause.LockHeld
                : OutcomeCause.None;

    /// <summary>
    /// The one line that says how this run ended: interrupted, a failing verdict, legs that did no
    /// work or were stopped before finishing, or a plain pass.
    /// </summary>
    /// <param name="cancelled">Whether the run was interrupted before it finished.</param>
    /// <param name="unfinished">The legs still running when it stopped.</param>
    /// <remarks>
    /// Derived the way <see cref="ExitCodeGiven"/> is and beside it, so the line and the code can
    /// never describe two different runs. Composed here rather than by each caller because a
    /// caller that composed it on one branch only is exactly how a failing run came to print
    /// <c>FAIL - </c> with nothing after it: the table said why and the JSON branch said nothing,
    /// and a host is always asked for JSON, so every failure on another machine read that way.
    /// </remarks>
    public string Summarize(bool cancelled, IReadOnlyList<string> unfinished)
    {
        ArgumentNullException.ThrowIfNull(unfinished);

        if (cancelled)
        {
            // Not a red verdict. A caller reading a failure code for an interrupted run would
            // report the code as broken when nothing reached a verdict at all.
            return string.Join("; ", [$"interrupted after {ReportText.Counted(Lines.Count, "leg")}", .. LeftRunningSaid]);
        }

        if (!Passed)
        {
            // The run's verdict with the count that reached it, then the rest. The worst verdict
            // beside the total read as every leg having it: "poisoned: 8 leg(s) reported" was
            // taken for eight poisoned legs when two were, three had failed and three had passed.
            var worst = Lines.Count(line => line.Verdict == Verdict);
            var others = Lines
                .Where(line => line.Verdict != Verdict)
                .GroupBy(line => line.Verdict)
                .OrderBy(group => Verdicts.Rank(group.Key))
                .Select(group => $"{group.Count()} {Verdicts.Display(group.Key)}")
                .ToList();

            // What a leg left running is said whatever the verdicts: it runs on after the run, failed or not.
            return ReportText.Apart(
                [
                    $"{Verdicts.Display(Verdict)}: {worst} of {ReportText.Counted(Lines.Count, "leg")}",
                    .. others.Count == 0 ? Array.Empty<string>() : [string.Join(", ", others)],
                    .. LeftRunningSaid,
                ]);
        }

        if (ExitCodeGiven(cancelled, unfinished) == HarnessExit.Success)
        {
            return $"{ReportText.Counted(Lines.Count, "leg")} passed";
        }

        // A leg that did no work, or whose work was stopped, is not a leg that passed. Nothing failed, so this is not a
        // red run; but an unqualified success would put "OK - 8 leg(s) passed" in front of a reader when none of those
        // eight ran, which is the one thing a gate reads. The legs are named, because which of them went unreported is
        // the first thing to ask, and the two kinds apart, because what to do differs: every leg that reached no verdict
        // of its own, as the exit code reads them, and did work was stopped before finishing.
        var withoutWork = WithoutVerdict.Where(line => Verdicts.IsSkip(line.Verdict)).Select(line => line.Leg).Concat(unfinished).ToList();
        var stopped = WithoutVerdict.Where(line => !Verdicts.IsSkip(line.Verdict)).Select(line => line.Leg).ToList();

        IEnumerable<string> unreported =
        [
            .. withoutWork.Count > 0 ? [$"{withoutWork.Count} did no work: {string.Join(", ", withoutWork)}"] : Array.Empty<string>(),
            .. stopped.Count > 0 ? [$"{stopped.Count} stopped before finishing: {string.Join(", ", stopped)}"] : Array.Empty<string>(),
            .. LeftRunningSaid,
        ];

        return $"{Reported} of {ReportText.Counted(Lines.Count, "leg")} passed; {ReportText.Apart(unreported)}";
    }

    /// <summary>Each set-up a leg brought up and did not bring down, as the run's last line says it, and how to.</summary>
    /// <remarks>
    /// Said wherever the run ends - its last line, or after the refusal that ended it - since a set-up left running runs
    /// on after the run whatever ended it.
    /// </remarks>
    public IReadOnlyList<string> LeftRunningSaid
        => [.. LeftRunning.Select(left => $"{left.Leg} did not bring set-up '{left.SetUp.Name}' down; {SetUps.SetUpFact.Remedy(left.SetUp.Name, left.SetUp.Inputs)}")];

    /// <summary>Whether every leg reached a verdict that is not a failure.</summary>
    public bool Passed => !Lines.Any(line => Verdicts.IsFailure(line.Verdict));

    /// <summary>The legs that reached no verdict of their own, each with why, in the order they were recorded.</summary>
    /// <remarks>
    /// A skip is not a failure — a switched-off machine is normal — and nor is a leg whose build something stopped from
    /// outside, but neither is a pass either, and the difference is the whole of what a gate reads. Kept apart from
    /// <see cref="Passed"/> rather than folded into it: a run where one leg passed and another was
    /// never reached is neither wholly green nor red, and saying so is the only honest summary.
    /// </remarks>
    public IReadOnlyList<LedgerLine> WithoutVerdict
        => [.. Lines.Where(line => Verdicts.ReachedNone(line.Verdict))];

    /// <summary>How many legs actually reached a verdict of their own.</summary>
    public int Reported => Lines.Count - WithoutVerdict.Count;

    /// <summary>
    /// Whether every leg with a row reached a verdict of its own, and brought down every set-up it brought up.
    /// </summary>
    /// <remarks>
    /// Orthogonal to <see cref="Passed"/> on purpose: "did everything report" and "did anything
    /// fail" are separate questions, and folding them into one boolean made a run where all eight
    /// legs ran and two failed report as incomplete — which reads as a run that did not finish,
    /// when it finished and found bugs. A set-up left up is a change begun and not finished, whatever
    /// the verdicts: what it started may still run, and bringing it down finishes it. Interruption is not visible from the rows at all, so the
    /// caller that can see it supplies it to <see cref="ExitCodeGiven"/> and <see cref="ToJson(bool, IReadOnlyList{string}, string, Func{string, string}, RunId, string, int?, IReadOnlyList{JsonObject})"/>.
    /// </remarks>
    public bool Complete => WithoutVerdict.Count == 0 && LeftRunning.Count == 0;

    /// <summary>
    /// Each set-up a leg brought up and did not bring down, with the leg - one with a line, or one stopped with none:
    /// what it started may still run, so the run did not finish what it began, whatever its legs' verdicts -
    /// <see cref="HarnessExit.Incomplete"/> where nothing failed.
    /// </summary>
    public IReadOnlyList<(string Leg, SetUps.SetUpFact SetUp)> LeftRunning
        => [.. Lines.SelectMany(line => line.SetUps.Select(setUp => (Leg: line.Leg, SetUp: setUp))).Concat(Lineless).Where(left => left.SetUp.LeftRunning)];

    /// <summary>
    /// This report with each line's digest as <paramref name="digestOf"/> gives it, every other fact of each line and of
    /// the report as it was: a leg step's red legs' digests joined to the declarations of the run's graph where the graph
    /// is (<see cref="ResultDigest.Declared"/>), once the legs that made them have ended.
    /// </summary>
    /// <param name="digestOf">A line's digest as the report is to hold it.</param>
    public LedgerReport WithDigests(Func<LedgerLine, ResultDigest?> digestOf)
    {
        ArgumentNullException.ThrowIfNull(digestOf);

        return new LedgerReport([.. Lines.Select(line => line with { Digest = digestOf(line) })], Lineless, OutageRecords, Copies);
    }

    /// <summary>
    /// Builds the report, marking a phase that took more than
    /// <paramref name="durationWarningFactor"/> times what its siblings took, and a test count that
    /// stands apart from its siblings'.
    /// </summary>
    /// <param name="entries">Each leg's line.</param>
    /// <param name="durationWarningFactor">The factor; zero or less disables the mark.</param>
    /// <param name="lineless">What each leg stopped with no line did with its set-ups; none where none was.</param>
    /// <param name="outageRecords">
    /// Where each leg's tries of a lost host were kept, with a line or not, a leg once (<see cref="LegOutageRecords"/>); none
    /// where none were. Taken as they stand now.
    /// </param>
    /// <param name="copies">Each leg placed and the place it works in, where a leg reached a host; none where none did.</param>
    public static LedgerReport From(
        IReadOnlyList<LegEntry> entries,
        double durationWarningFactor,
        IReadOnlyList<(string Leg, SetUps.SetUpFact SetUp)>? lineless = null,
        LegOutageRecords? outageRecords = null,
        IReadOnlyList<LegCopy>? copies = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var suspect = Compare(entries, durationWarningFactor);
        var counts = CompareCounts(entries);

        return new LedgerReport(
        [
            .. entries.Select(entry =>
            {
                // A count that stands apart is its own note, never a timing one: a Windows-only test
                // made a Windows leg's timings read as suspect, which says nothing about its clock.
                var notes = entry.TimingNotes
                    .Concat(entry.Phases.Where(phase => phase.ClockStepped).Select(phase => $"the clock stepped during {phase.Phase}"))
                    .Concat(suspect.TryGetValue(entry.Leg, out var slow) ? slow : [])
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                return new LedgerLine(
                    entry.Leg,
                    entry.Verdict,
                    entry.Duration,
                    DetailOf(entry),
                    notes.Count > 0,
                    notes,
                    entry.CommandTime,
                    entry.Overhead,
                    entry.TestCount,
                    entry.Timings)
                {
                    RunDirectory = entry.RunDirectory,
                    HostRunId = entry.HostRunId,
                    ExitCode = Verdicts.CodeCarried(entry.Verdict, entry.ExitCode),
                    Records = entry.Records,
                    Logs = entry.Logs ?? [],
                    LogBroughtBack = entry.LogBroughtBack,
                    HostLedger = entry.HostLedger,
                    Phases = entry.Phases,
                    SkippedSteps = entry.SkippedSteps,
                    RanSteps = entry.RanSteps,
                    ManualSteps = entry.ManualSteps,
                    UnselectedSteps = entry.UnselectedSteps,
                    Named = entry.Named,
                    Lacks = entry.Lacks,
                    Mend = entry.Mend,
                    PathTooLong = entry.PathTooLong,
                    LogTail = entry.LogTail,
                    LogTailEnds = entry.LogTailEnds,
                    CutShort = entry.CutShort,
                    TailPhase = entry.TailPhase,
                    Compilers = entry.Compilers,
                    DeveloperEnvironment = entry.DeveloperEnvironment,
                    SetUps = entry.SetUps,
                    Admission = entry.Admission,
                    Chosen = entry.Chosen,
                    Space = entry.Space,
                    KeptOutputs = entry.KeptOutputs,
                    KeptOnFailure = entry.KeptOnFailure,
                    FailedUnits = entry.FailedUnits,
                    Shards = entry.Shards,
                    Affected = entry.Affected,
                    Red = entry.Red,
                    Again = entry.Again,
                    Asked = entry.Asked,
                    Reported = entry.Reported,
                    NotRunIsolated = entry.NotRunIsolated,
                    Listed = entry.Listed,
                    Digest = entry.Digest,
                    Arms = entry.Arms,
                    Proofs = entry.Proofs,
                    Tree = entry.Tree,
                    PendingSweep = entry.PendingSweep,
                    Controls = entry.Controls,
                    Retried = entry.Retried,
                    Outages = entry.Outages,
                    OutagesRecord = entry.OutagesRecord,
                    Project = entry.Project,
                    TestSet = entry.TestSet,
                    TestCountNote = counts.GetValueOrDefault(entry.Leg),
                };
            }),
        ],
        lineless ?? [],
        [.. outageRecords?.Kept ?? []],
        copies ?? []);
    }

    /// <summary>
    /// A duration as the table writes it: <c>2m14s</c>, <c>12m40s</c>, <c>1h04m</c>. Whole seconds,
    /// because a column that shows a build's milliseconds invites a reader to compare two numbers
    /// that a clock step can move by 25 seconds.
    /// </summary>
    /// <param name="duration">The duration.</param>
    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return string.Empty;
        }

        var rounded = TimeSpan.FromSeconds(Math.Round(duration.TotalSeconds));

        if (rounded.TotalHours >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)rounded.TotalHours}h{rounded.Minutes:00}m");
        }

        return rounded.TotalMinutes >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)rounded.TotalMinutes}m{rounded.Seconds:00}s")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)rounded.TotalSeconds}s");
    }

    /// <summary>
    /// A duration as a sentence says it - a wait, a pause, what is left of a bound: as the table writes it
    /// (<see cref="FormatDuration"/>), and a duration of none as <c>0s</c>, where the table leaves a leg that took none
    /// blank. The one spelling of a duration in a line, beside the table's.
    /// </summary>
    /// <param name="duration">The duration.</param>
    public static string SaidDuration(TimeSpan duration) => FormatDuration(duration) is { Length: > 0 } said ? said : "0s";

    /// <summary>
    /// The table, heading first: <c>LEG / VERDICT / DURATION / DETAIL</c>; nothing when no leg has a row.
    /// </summary>
    /// <remarks>
    /// Each column is as wide as what it holds, so a long verdict such as
    /// <c>skipped-unavailable</c> never pushes a detail into the duration column and nothing is
    /// truncated. The duration is right-aligned, so two legs' times can be compared down the column.
    /// <para>
    /// A command that stopped before any leg reached a verdict has no table: the heading alone, above
    /// the line saying why it stopped, read as a table whose rows had gone missing.
    /// </para>
    /// </remarks>
    /// <param name="told">How a path of this machine's is written, as the closing lines write them; each whole where it is left out.</param>
    public IReadOnlyList<string> Render(Func<string, string>? told = null)
    {
        if (Lines.Count == 0)
        {
            return [];
        }

        var leg = Width(Headings[0], Lines.Select(line => line.Leg));
        var verdict = Width(Headings[1], Lines.Select(line => Verdicts.Display(line.Verdict)));
        var duration = Width(Headings[2], Lines.Select(line => FormatDuration(line.Duration)));

        var rows = new List<string>
        {
            Row(Headings[0], Headings[1], Headings[2], Headings[3], leg, verdict, duration),
        };

        rows.AddRange(Lines.Select(line => Row(
            line.Leg,
            Verdicts.Display(line.Verdict),
            FormatDuration(line.Duration),
            Marked(line),
            leg,
            verdict,
            duration)));

        rows.AddRange(Below(told ?? AsWritten, alone: false));

        return rows;
    }

    /// <summary>
    /// What a run of one leg says above its closing line (<see cref="Closing"/>): what the table's blocks say below it, and no
    /// table - the closing line holds the leg's verdict, its time and why - nor a blank line between them.
    /// </summary>
    /// <param name="told">How a path of this machine's is written.</param>
    public IReadOnlyList<string> RenderAlone(Func<string, string> told)
    {
        ArgumentNullException.ThrowIfNull(told);

        return [.. Below(told, alone: true).Where(row => row.Length > 0)];
    }

    /// <summary>
    /// The line a run of one leg ends on, in place of a table of one row: the leg, its verdict, the host where another machine
    /// ran it, its time and all its line says of why, then where to read more, once - the log of the phase it did not pass, or
    /// the run's directory of records, either of which holds the run's id. <see langword="null"/> for a run of several legs or of none, and for one stopped before its leg ended,
    /// whose lines say what became of each.
    /// </summary>
    /// <param name="cancelled">Whether the run was interrupted before it finished.</param>
    /// <param name="unfinished">The legs still running when it stopped.</param>
    /// <param name="host">The host the leg was placed on; <see langword="null"/> where that is not known.</param>
    /// <param name="run">The run's directory.</param>
    /// <param name="told">How a path of this machine's is written.</param>
    public string? Closing(bool cancelled, IReadOnlyList<string> unfinished, Hosts.HostId? host, string run, Func<string, string> told)
    {
        ArgumentNullException.ThrowIfNull(unfinished);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);
        ArgumentNullException.ThrowIfNull(told);

        if (cancelled || unfinished.Count > 0 || Lines is not [var line])
        {
            return null;
        }

        var there = host is { } named && named != Hosts.HostId.Local ? $" on {named}" : string.Empty;
        var took = FormatDuration(line.Duration) is { Length: > 0 } time ? $" after {time}" : string.Empty;
        var why = ReportText.Apart([.. new[] { Marked(line with { Admission = line.Admission is { IsNews: true } news ? news : null }) }.Where(said => said.Length > 0), .. LeftRunningSaid]);
        var said = $"{line.Leg} {Verdicts.Display(line.Verdict)}{there}{took}{(why.Length > 0 ? $": {why}" : string.Empty)}";

        // A green run is named by the directory of its records alone, which holds its id.
        if (Passed)
        {
            return $"{said}{(why.Length > 0 ? ";" : ",")} {told(run)}";
        }

        var more = line.FailingLog is { } log ? $"Its log: {told(log)}" : $"The run's records: {told(run)}";

        return said
            + $"{(why.EndsWith('.') ? string.Empty : ".")} {more}";
    }

    /// <summary>The blocks below the table, or above the closing line of a run of one leg, in the order a reader needs them.</summary>
    private IEnumerable<string> Below(Func<string, string> told, bool alone)
        =>
        [
            .. RenderArms(),
            .. RenderTimings(),
            .. RenderDigests(alone),
            .. RenderFailedUnits(),
            .. RenderRedTests(),
            .. RenderAgain(),
            .. RenderShards(told),
            .. RenderTails(told, alone),
            .. RenderKeptOnFailure(told),
        ];

    /// <summary>
    /// What each leg's digest holds, as a block below the table: the leg, then every item the digest holds, the first error
    /// first - the place a reader starts, before the units, the tails or any log - one indented line each, none left out
    /// (<see cref="ResultDigest.ShortRows"/>), and under it the rest of its message, where that has more lines
    /// (<see cref="ResultDigest.MoreSaid"/>). Of a run of one leg the items alone. Nothing where the leg digested nothing, for
    /// a verdict that failed without a tool's saying why is said by its detail alone.
    /// </summary>
    private IReadOnlyList<string> RenderDigests(bool alone)
    {
        var rows = new List<string>();

        foreach (var line in Lines.Where(line => line.Digest is not null))
        {
            var digest = line.Digest!;
            var items = digest.ShortRows()
                .SelectMany(row => digest.MoreSaid(row.Id).Prepend($"{(alone ? string.Empty : "  ")}{row.Id} {row.Said}"))
                .ToList();

            if (items.Count == 0)
            {
                continue;
            }

            if (!alone)
            {
                rows.Add(string.Empty);
                rows.Add($"{line.Leg}:");
            }

            rows.AddRange(items);
        }

        return rows;
    }

    /// <summary>
    /// Each unit each leg's build failed to build, as a block below the table: the count under the leg, then each unit by
    /// its source - or by its step, where the build names no source - in the order the build said them. Below rather than
    /// in the table, as the timings are: a build can fail hundreds of units, and the leg's line says how many.
    /// </summary>
    private IReadOnlyList<string> RenderFailedUnits()
    {
        var rows = new List<string>();

        foreach (var line in Lines.Where(line => line.FailedUnits is { Units.Count: > 0 }))
        {
            var units = line.FailedUnits!.Units;

            rows.Add(string.Empty);
            rows.Add($"{line.Leg}: {ReportText.Counted(units.Count, "unit")} failed to build");
            rows.AddRange(units.Select(unit => "  " + unit.Named));
        }

        return rows;
    }

    /// <summary>
    /// What is left to say of each red leg's red tests, as a block below the table, its line having counted them
    /// (<see cref="Marked(LedgerLine)"/>): each test the block of what the leg digested has not named with its message and its
    /// place (<see cref="SaidByTheDigest"/>), by its name, with the unit of the leg's listing that holds it and the shard that
    /// ran it where it has them - every one, however many, as the leg's line keeps them (<see cref="LegEntry.Red"/>); why which
    /// are red is not known, or not all of it, where it is not; and why its run failed beyond them where how it ended or what it
    /// reported shows it (<see cref="Testing.LegRedBeyond.Shown"/>). That nothing says whether it did is the leg's line's few
    /// words, and its why <c>--json</c>'s (<c>red.beyond</c>). A run that named no red test is given no count of them: "0 red" beside
    /// a leg that failed reads as if none of its tests had, where which did is what is not known. No block where nothing is left.
    /// </summary>
    private IReadOnlyList<string> RenderRedTests()
    {
        var rows = new List<string>();

        foreach (var line in Lines.Where(line => line.Red is not null))
        {
            var red = line.Red!;
            var above = SaidByTheDigest(line);
            var listed = red.Tests.Where(test => !above.Contains(test.Name)).ToList();
            var named = red.Tests.Count - listed.Count;
            IReadOnlyList<string> said =
            [
                .. listed.Count == 0 ? Array.Empty<string>()
                    : [$"{ReportText.Counted(red.Tests.Count, "test")} reported red{(named > 0 ? $", {named} of them named above" : string.Empty)}"],
                .. red.Unknown is { } unknown ? [unknown] : Array.Empty<string>(),
                .. red.Beyond is { Shown: true } beyond ? [beyond.Describe()] : Array.Empty<string>(),
            ];

            if (said.Count == 0)
            {
                continue;
            }

            rows.Add(string.Empty);
            rows.Add($"{line.Leg}: {string.Join("; ", said)}");
            rows.AddRange(listed.Select(test => "  " + test.Describe()));
        }

        return rows;
    }

    /// <summary>
    /// The names of the red tests the block of the leg's digest names, each failure by its test's name with the values of its
    /// case after it or with none: none where this leg's list says more of its tests than their names - a unit, a shard, or
    /// which of several projects ran each.
    /// </summary>
    private static HashSet<string> SaidByTheDigest(LedgerLine line)
        => line.Digest is not { Failures: { Count: > 0 } failures }
            || line.Red!.Tests.Any(test => test.Unit is not null || test.Shard is not null)
            || line.Red.Tests.Select(test => test.Project).Distinct(StringComparer.Ordinal).Skip(1).Any()
                ? []
                : failures.SelectMany(failure => new[] { failure.Id, failure.Id.IndexOf('(', StringComparison.Ordinal) is var at and > 0 ? failure.Id[..at] : failure.Id })
                    .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Of each leg whose red tests were run again, or that ran tests named to run, how each came out, as a block below the
    /// table: how many under the leg, then each test by its name, with the unit that held it where one did, and what it came
    /// to - every one, however many (<see cref="LegEntry.Again"/>, <see cref="LegEntry.Asked"/>).
    /// </summary>
    private IReadOnlyList<string> RenderAgain()
    {
        var rows = new List<string>();

        foreach (var line in Lines)
        {
            Block(line.Leg, line.Again, "red test", "run again");
            Block(line.Leg, line.Asked, "test", "named to run");
        }

        return rows;

        // One block of a leg's tests, each as it came out, where the line holds them.
        void Block(string leg, IReadOnlyList<Testing.Affected.LegAgainTest>? tests, string noun, string said)
        {
            if (tests is null)
            {
                return;
            }

            rows.Add(string.Empty);
            rows.Add($"{leg}: {ReportText.Counted(tests.Count, noun)} {said}");
            rows.AddRange(tests.Select(test => $"  {test.Name}{(test.Unit is { } unit ? $" (unit '{unit}')" : string.Empty)}: {test.Came}"));
        }
    }

    /// <summary>
    /// Each leg's shards, as a block below the table: how many of how many units under the leg, then each shard with its
    /// verdict, its time, what it was dealt and why it did not pass, with its whole log where it is on this machine, and
    /// the whole command so where they were held to it. Its leg's own line says what decided the leg.
    /// </summary>
    private IReadOnlyList<string> RenderShards(Func<string, string> told)
    {
        var rows = new List<string>();

        foreach (var line in Lines)
        {
            if (line.Shards is { } shards)
            {
                rows.Add(string.Empty);
                rows.Add($"{line.Leg}: {shards.Describe()}");
                rows.AddRange(shards.Ran.Select(shard => $"  {shard.Describe()}{Log(line, shard.Phase)}"));

                if (shards.Whole is { } whole)
                {
                    rows.Add($"  {whole.Describe()}{Log(line, whole.Phase)}");
                }
            }
        }

        return rows;

        string Log(LedgerLine line, string? phase)
            => line.FailingLogs.FirstOrDefault(log => log.Phase == phase) is { } log ? $", the whole in {WholeAt(line, log.File, told)}" : string.Empty;
    }

    /// <summary>
    /// What each leg's test invocation kept as failure evidence, as a block below the table: one line a leg, naming the
    /// directory, how many files were kept and their size, and how many were refused over the cap, could not be read, were
    /// left as links, named nothing or were left uncopied by a stop, how many directories a walk could not read, how
    /// many paths a pattern met that no pattern reads, by why, and how many files left a part-copy that could not be
    /// removed - the counts a reader needs before opening anything, beside the verdict they belong to.
    /// </summary>
    private IReadOnlyList<string> RenderKeptOnFailure(Func<string, string> told)
    {
        var rows = new List<string>();

        foreach (var line in Lines.Where(line => line.KeptOnFailure is not null))
        {
            var kept = line.KeptOnFailure!;
            var said = $"{line.Leg}: kept {ReportText.Counted(kept.Kept.Count, "file")} ({DiskSpace.Size(kept.Bytes)}) as "
                + $"failure evidence in '{told(kept.Directory)}'";

            if (kept.RefusedOverCap.Count > 0)
            {
                said += $", {ReportText.Counted(kept.RefusedOverCap.Count, "file")} refused over the cap";
            }

            if (kept.Unreadable.Count > 0)
            {
                said += $", {ReportText.Counted(kept.Unreadable.Count, "file")} could not be read";
            }

            if (kept.UnreadableDirectories.Count > 0)
            {
                said += $", {ReportText.Counted(kept.UnreadableDirectories.Count, "directory")} could not be read";
            }

            foreach (var unnamed in kept.Unnamed.GroupBy(name => name.Cause, StringComparer.Ordinal))
            {
                said += $", {ReportText.Counted(unnamed.Count(), "path")} no pattern reads ({unnamed.Key})";
            }

            if (kept.Links.Count > 0)
            {
                said += $", {ReportText.Counted(kept.Links.Count, "link")} left as links";
            }

            if (kept.NamedNothing.Count > 0)
            {
                said += $", {ReportText.Counted(kept.NamedNothing.Count, "path")} named nothing";
            }

            if (kept.LeftAtStop.Count > 0)
            {
                said += $", {ReportText.Counted(kept.LeftAtStop.Count, "file")} left uncopied by the stop";
            }

            if (kept.PartCopiesLeft.Count > 0)
            {
                said += $", {ReportText.Counted(kept.PartCopiesLeft.Count, "file")} left a part-copy that could not be removed";
            }

            rows.Add(string.Empty);
            rows.Add(said);
        }

        return rows;
    }

    /// <summary>
    /// Each mutation arm that reached a verdict other than passed, as a block below the table: the arm and why, under the
    /// leg it ran on, so a sweep of a hundred arms shows the ones to act on. An arm the sweep did not select is left out,
    /// as it was asked; each arm is in the data form whatever it reached.
    /// </summary>
    /// <remarks>
    /// Below rather than in the table, as the timings are: a leg's line says the worst its arms reached and how many
    /// reached what, and the arms behind it would push every other leg's line apart.
    /// </remarks>
    private IReadOnlyList<string> RenderArms()
    {
        var arms = Lines
            .SelectMany(line => line.Arms
                .Where(arm => arm.Verdict is not (LegVerdict.Passed or LegVerdict.SkippedNotSelected))
                .Select(arm => (line.Leg, Arm: arm)))
            .ToList();

        if (arms.Count == 0)
        {
            return [];
        }

        var leg = Width(Headings[0], arms.Select(item => item.Leg));
        var arm = Width("ARM", arms.Select(item => item.Arm.Arm));
        var verdict = Width(Headings[1], arms.Select(item => Verdicts.Display(item.Arm.Verdict)));

        return
        [
            string.Empty,
            "ARMS",
            $"  {Headings[0].PadRight(leg)}  {"ARM".PadRight(arm)}  {Headings[1].PadRight(verdict)}  {Headings[3]}",
            .. arms.Select(item =>
                $"  {item.Leg.PadRight(leg)}  {item.Arm.Arm.PadRight(arm)}  {Verdicts.Display(item.Arm.Verdict).PadRight(verdict)}  {item.Arm.Detail}".TrimEnd()),
        ];
    }

    /// <summary>
    /// The last lines each leg's last phase that did not pass printed - a page of them - as a block below the table: what
    /// a reader needs first, and where the whole is, the phase's log, read by page: on this machine where it is here
    /// (<see cref="LedgerLine.FailingLog"/>) - a host's brought back - else where the leg's records name it
    /// (<see cref="LedgerLine.TailLog"/>). Below rather than in the table, as the timings are, so no row is pushed apart.
    /// Of a leg whose digest holds an error or a failure they are shown only where its phase was cut short
    /// (<see cref="LedgerLine.CutShort"/>) or its tests failed otherwise than by those it names, and those alone printed after the last of its log the digest says
    /// (<see cref="Unsaid"/>): where a run hung or was ended after an earlier failure, what tells where is there. One that ended
    /// itself with its errors named says no more in them. Its log is named here only where nothing else names it: one brought
    /// back from a host, of a run of several legs.
    /// </summary>
    private IReadOnlyList<string> RenderTails(Func<string, string> told, bool alone)
    {
        var rows = new List<string>();

        foreach (var line in Lines.Where(line => line.LogTail.Count > 0))
        {
            var whole = line.FailingLog ?? line.TailLog;
            IReadOnlyList<string> last = [.. TestRows.Without(Unsaid(line))];
            var where = whole is null || alone ? string.Empty : WholeAt(line, whole, told);

            if (last.Count == 0)
            {
                if (where.StartsWith('\''))
                {
                    rows.AddRange([string.Empty, $"{line.Leg}: its log is {where}"]);
                }

                continue;
            }

            rows.Add(string.Empty);
            rows.Add($"{line.Leg}: the last {ReportText.Counted(last.Count, "line")} its phase printed{(where.Length == 0 ? string.Empty : $", the whole in {where}")}");
            rows.AddRange(last.Select(QuotedLine.Of));
        }

        return rows;
    }

    /// <summary>
    /// Where the log <paramref name="file"/> of a leg is, as a line below the table names it: by its name alone where it is
    /// among the records the closing lines name the leg's directory of (<see cref="LegRecords.Said"/>), so that path is said
    /// once; whole where it is anywhere else, as a host's brought back is.
    /// </summary>
    private static string WholeAt(LedgerLine line, string file, Func<string, string> told)
        => line.HostRunId is null && line.Records is { Length: > 0 } records && string.Equals(Path.GetDirectoryName(file), records, StringComparison.Ordinal)
            ? $"its {Path.GetFileName(file)}"
            : $"'{told(file)}'";

    /// <summary>
    /// The last lines of a leg its digest says nothing of: every one where that holds no error and no failure; none where it
    /// holds one and its phase ended itself, its red tests known; and of one cut short, or whose tests failed otherwise than by those, every one where the digest tells no place in
    /// the log, or it is not known which line the last one is, else those after the last line of the log it says (<see cref="ResultDigest.SaidTo"/>).
    /// </summary>
    private static IReadOnlyList<string> Unsaid(LedgerLine line)
    {
        if (line.Digest is not { HoldsAProblem: true } digest)
        {
            return line.LogTail;
        }

        if (!line.CutShort && line.Red is not ({ Unknown: not null } or { Beyond.Shown: true }))
        {
            return [];
        }

        if (line.LogTailEnds is not { } ends)
        {
            return line.LogTail;
        }

        return digest.SaidTo is { } to ? [.. line.LogTail.TakeLast((int)Math.Clamp(ends - to, 0, line.LogTail.Count))] : line.LogTail;
    }

    /// <summary>
    /// What each leg's phases reported about their own timing, as a block below the table.
    /// </summary>
    /// <remarks>
    /// Below rather than in the table: a leg can report many marks, and a column wide enough for all
    /// of them would push the verdict a reader came for off the edge. Empty without <c>--time</c>,
    /// and empty with it where no pattern is configured or none matched, so the block appears only
    /// when there is something in it. Each row names the leg and the phase that printed it, because
    /// legs run at the same time and a number with neither is a measurement of nothing.
    /// </remarks>
    private IReadOnlyList<string> RenderTimings()
    {
        // Read as they are asked for, never gathered first: once for the columns' widths, and once for the rows.
        var marks = Lines
            .SelectMany(line => line.Timings.Select(timing => (line.Leg, timing.Phase, timing.Text, timing.Value)));
        var (leg, phase, text, any) = ("LEG".Length, "PHASE".Length, "REPORTED".Length, false);

        foreach (var mark in marks)
        {
            (leg, phase, text, any) = (Math.Max(leg, mark.Leg.Length), Math.Max(phase, mark.Phase.Length), Math.Max(text, mark.Text.Length), true);
        }

        if (!any)
        {
            return [];
        }

        return
        [
            string.Empty,
            "TIMINGS",
            $"  {"LEG".PadRight(leg)}  {"PHASE".PadRight(phase)}  {"REPORTED".PadRight(text)}  VALUE",
            .. marks.Select(mark =>
                $"  {mark.Leg.PadRight(leg)}  {mark.Phase.PadRight(phase)}  {mark.Text.PadRight(text)}  {mark.Value}"),
        ];
    }

    /// <summary>The same ledger as data, for <c>--json</c>.</summary>
    /// <remarks>
    /// An interrupted run is told, not inferred. The report is built from the legs that finished,
    /// so on its own it would describe a run stopped after its first leg as a clean pass of one
    /// leg, with the others simply absent — and the process would meanwhile exit 130. A script
    /// reading this instead of the shell's status would take that for a green run, which is the
    /// failure the whole ledger exists to prevent.
    /// </remarks>
    /// <param name="cancelled">Whether the run was interrupted before it finished.</param>
    /// <param name="unfinished">The legs that were still running when it stopped.</param>
    /// <param name="runDirectory">
    /// Where this run keeps its records, so a caller reading the document never has to work it out;
    /// <see langword="null"/> for a command that keeps none.
    /// </param>
    /// <param name="shown">
    /// How the document's reader is told a path or a line of the harness's own, as
    /// <see cref="IHarnessOutput.Shown"/> tells it; <see langword="null"/> to write each as it is.
    /// </param>
    /// <param name="run">
    /// The run this is, for a command that keeps runs, which a caller can cite it by whatever ended it;
    /// <see langword="null"/> for a command that keeps none.
    /// </param>
    /// <param name="mutationRecord">
    /// The directory this run's verdicts of its mutation arms are recorded in, where it records them; <see langword="null"/>
    /// for a command that records none.
    /// </param>
    /// <param name="attempt">The attempt of a workflow's step the run is of, which the ledger the step keeps names; <see langword="null"/> of every other run.</param>
    /// <param name="legsLeft">How far each leg of <paramref name="unfinished"/> had come, as the run's state holds it, and no line of the ledger's; <see langword="null"/> where none was left.</param>
    public string ToJson(bool cancelled, IReadOnlyList<string> unfinished, string? runDirectory = null, Func<string, string>? shown = null, RunId? run = null, string? mutationRecord = null, int? attempt = null, IReadOnlyList<JsonObject>? legsLeft = null)
        => Json(ExitCodeGiven(cancelled, unfinished), Summarize(cancelled, unfinished), cancelled, unfinished, stopped: false, run, runDirectory, shown ?? AsWritten, mutationRecord, attempt: attempt, legsLeft: legsLeft);

    /// <summary>
    /// The ledger as data for a run something other than its legs ended - a refusal of the whole run,
    /// a selection no host could take, or a log another run holds - with the code the process exits
    /// with and the line it ends on.
    /// </summary>
    /// <param name="exitCode">What the process exits with.</param>
    /// <param name="stoppedBecause">The line the command ends on.</param>
    /// <param name="runDirectory">
    /// Where the run keeps its records, when it got as far as having a directory; otherwise
    /// <see langword="null"/>.
    /// </param>
    /// <param name="shown">
    /// How the document's reader is told a path or a line of the harness's own, as
    /// <see cref="IHarnessOutput.Shown"/> tells it; <see langword="null"/> to write each as it is.
    /// </param>
    /// <param name="run">
    /// The run this is, for a command that keeps runs, which a caller can cite it by whatever ended it;
    /// <see langword="null"/> for a command that keeps none.
    /// </param>
    /// <param name="mutationRecord">
    /// The directory this run's verdicts of its mutation arms are recorded in, where it records them; <see langword="null"/>
    /// for a command that records none.
    /// </param>
    /// <param name="unfinished">The legs the run's interruption left without a line; <see langword="null"/> where none was left.</param>
    /// <param name="metBesideTheStop">
    /// The refusal of the run met beside its stop, where a stopped run met one: said apart, with its own code, so the machine that
    /// dispatched the leg here ends its run on it (<see cref="LedgerDocument.MetBesideTheStop"/>);
    /// <see langword="null"/> of any other run.
    /// </param>
    /// <param name="attempt">The attempt of a workflow's step the run is of, which the ledger the step keeps names; <see langword="null"/> of every other run.</param>
    /// <param name="legsLeft">How far each leg of <paramref name="unfinished"/> had come, as the run's state holds it, and no line of the ledger's; <see langword="null"/> where none was left.</param>
    /// <param name="mend">Who can mend what ended the run (<see cref="EndMends"/>); <see langword="null"/> where <paramref name="exitCode"/> tells.</param>
    /// <remarks>
    /// Whatever ended the run, a reader who asked for data is answered with data: the machine that
    /// dispatched a leg reads a host's standard output as this document, and text there - a table, a
    /// list of reasons - read as a host whose answer could not be read, where the host had said
    /// exactly what happened. The legs that had a line by then are in it, and nothing is claimed of
    /// the run itself: it neither passed nor completed, and reached no verdict of its own. An
    /// interruption is said as one, from the code it ends with, so a script never reads it as red.
    /// </remarks>
    public string ToJson(
        int exitCode,
        string stoppedBecause,
        string? runDirectory = null,
        Func<string, string>? shown = null,
        RunId? run = null,
        string? mutationRecord = null,
        IReadOnlyList<string>? unfinished = null,
        HarnessException? metBesideTheStop = null,
        int? attempt = null,
        IReadOnlyList<JsonObject>? legsLeft = null,
        EndMend? mend = null)
    {
        ArgumentNullException.ThrowIfNull(stoppedBecause);

        return Json(
            exitCode,
            stoppedBecause,
            cancelled: exitCode == HarnessExit.Cancelled,
            unfinished ?? [],
            stopped: true,
            run,
            runDirectory,
            shown ?? AsWritten,
            mutationRecord,
            metBesideTheStop,
            attempt,
            legsLeft,
            mend);
    }

    /// <summary>
    /// The ledger as data for a command that stopped before any leg had a line - a leg nobody
    /// declared, a configuration that does not load, a runner nobody declared - with none, and the
    /// code the process exits with and the line it ends on.
    /// </summary>
    /// <param name="exitCode">What the process exits with.</param>
    /// <param name="stoppedBecause">The line the command ends on.</param>
    /// <param name="shown">
    /// How the document's reader is told a path or a line of the harness's own, as
    /// <see cref="IHarnessOutput.Shown"/> tells it; <see langword="null"/> to write each as it is.
    /// </param>
    /// <param name="run">
    /// The run this is, for a command that keeps runs, which a caller can cite it by whatever ended it;
    /// <see langword="null"/> for a command that keeps none.
    /// </param>
    public static string Stopped(int exitCode, string stoppedBecause, Func<string, string>? shown = null, RunId? run = null)
        => From([], new HarnessDefaults().DurationWarningFactor).ToJson(exitCode, stoppedBecause, shown: shown, run: run);

    /// <summary>The document, with every path and every line of the harness's own told as <paramref name="show"/> tells it.</summary>
    /// <remarks>
    /// A host answering another machine writes its home as <c>~</c> in what the harness wrote - where the
    /// records are, why a leg ended as it did, what a timing pattern matched, a build directory and its room,
    /// the developer environment it started in - as the same ledger's text form writes each of its rows. The
    /// last lines a phase printed are that program's own lines, beneath the table as here, and stay as it
    /// printed them.
    /// </remarks>
    private string Json(int exitCode, string summary, bool cancelled, IReadOnlyList<string> unfinished, bool stopped, RunId? run, string? runDirectory, Func<string, string> show, string? mutationRecord = null, HarnessException? metBesideTheStop = null, int? attempt = null, IReadOnlyList<JsonObject>? legsLeft = null, EndMend? mend = null) => JsonSerializer.Serialize(
        new
        {
            Verdict = !stopped && VerdictGiven(unfinished) is { } verdict ? Verdicts.Display(verdict) : null,
            ExitCode = exitCode,

            // The line the command ends on, beside the code it exits with, so a script reading the
            // document has what a reader of the terminal has.
            Summary = show(summary),

            // Which run this is, as the text form's first line says, whatever ended it: a run refused
            // before it had a directory keeps no records, and is cited by this alone.
            RunId = run?.Value,

            // Where the records are, as the text form's 'logs:' line says: a caller is told rather
            // than left to work out which tree a run wrote into.
            RunDirectory = runDirectory is null ? null : show(runDirectory),

            // Which attempt of its step a workflow's ledger is of, for the reader that finds it where every attempt keeps its own.
            Attempt = attempt,

            // Where the verdicts of a sweep's arms are kept, for the one command that records them: a
            // caller reading them back needs no rule to work out which tree they were kept in.
            MutationRecord = mutationRecord is null ? null : show(mutationRecord),
            Passed = !stopped && !cancelled && Passed,
            Cancelled = cancelled,
            Unfinished = unfinished,

            // How far each of those had come, apart from the lines below: what reads a leg as passed, or a test as chosen or
            // proven, reads those lines, and nothing here is one.
            LegsLeft = legsLeft is { Count: > 0 } ? legsLeft : null,

            // What refused the run beside its stop, in its own code, which the summary says after the stop's words: a machine
            // that dispatched the leg here reads it by this, never out of the words.
            MetBesideTheStop = metBesideTheStop is null ? null : new { metBesideTheStop.ExitCode, Said = show(metBesideTheStop.Message) },

            // Who can mend what ended the run, where its code does not tell: a machine that dispatched the leg here reads it by this.
            Mend = LedgerMend.Of(mend),

            // Beside Passed rather than folded into it: a script comparing two runs has to be able
            // to tell "nothing failed" from "nothing failed and everything reported", and those are
            // the same boolean only when every leg ran. A run that was interrupted, or that left a
            // leg running, reported on fewer legs than it was asked about whatever its rows say.
            Complete = !stopped && !cancelled && Complete && unfinished.Count == 0,

            // Each set-up a leg left running - on its line, or stopped with none - and the command that brings it down:
            // a script told the run did not complete is told what it left behind.
            SetUpsLeftRunning = LeftRunning.Count == 0
                ? null
                : LeftRunning.Select(left => new
                {
                    left.Leg,
                    SetUp = left.SetUp.Name,
                    left.SetUp.Up,
                    left.SetUp.Inputs,
                    left.SetUp.Detail,
                    Remedy = SetUps.SetUpFact.Remedy(left.SetUp.Name, left.SetUp.Inputs),
                }),

            // Where each leg's tries of a lost host were kept as they were made - one with a line, or one stopped mid-wait
            // with none - however the run ended: a caller is told where the records land.
            OutageRecords = OutageRecords.Count == 0 ? null : OutageRecords.Select(kept => new { kept.Leg, Record = show(kept.Record) }),

            // Which tree each leg's host copy is synced from and where that copy is, said before anything synced: a caller
            // reads which copy its legs wrote into, and whose. A copy's path is as its setting writes it, never resolved.
            Copies = Copies.Count == 0 ? null : Copies.Select(copy => new { copy.Leg, copy.Host, Tree = show(copy.Tree), copy.Copy, copy.Said }),
            Legs = Lines.Select(line => new
            {
                line.Leg,
                Verdict = Verdicts.Display(line.Verdict),
                Failure = Verdicts.IsFailure(line.Verdict),

                // Only where the verdict alone does not say the code it was reached in: a host's clean of a leg answers the
                // machine that dispatched it in this, so that machine's clean ends in the host's code, never one read back.
                line.ExitCode,
                DurationSeconds = Seconds(line.Duration),
                CommandSeconds = Seconds(line.CommandTime),
                OverheadSeconds = Seconds(line.Overhead),
                Detail = show(line.Detail),
                line.TimingsSuspect,
                TimingNotes = line.TimingNotes.Select(show),
                line.TestCount,

                // What the count belongs to, carried from where it was made, so a ledger read back
                // from another host groups it as it was counted; and whether it stands apart.
                line.Project,
                line.TestSet,
                line.TestCountDiffers,
                TestCountNote = line.TestCountNote is null ? null : show(line.TestCountNote),

                // Only for a leg another host ran, whose records are in that host's own run.
                RunDirectory = line.RunDirectory is null ? null : show(line.RunDirectory),

                // The run a host ran the leg under, where another did.
                HostRunId = line.HostRunId?.Value,

                // Where the leg's own records are, wherever it ran, and each phase log in it by name: a host's paths as
                // the host spelled them, its home as ~.
                Records = line.Records is null ? null : show(line.Records),
                Logs = line.Logs.Count > 0 ? line.Logs.Select(log => new { log.Phase, File = show(log.File) }) : null,

                // Only for a leg another host ran whose failing phase's log was brought back: where it is kept here.
                LogBroughtBack = line.LogBroughtBack is { } brought ? show(brought) : null,

                // Only for a leg another host ran: where this machine keeps the line that host answered, in this run's records.
                HostLedger = line.HostLedger is { } kept ? show(kept) : null,

                // Each phase the leg ran, with its own time - what a reader of the leg's run, the one that keeps a step's
                // ledger among them, reads back of how long each phase took, and whether the clock stepped across it.
                Phases = line.Phases.Count > 0
                    ? line.Phases.Select(phase => new { phase.Phase, DurationSeconds = Seconds(phase.Duration), phase.ClockStepped })
                    : null,

                // Only where a step was left out for the leg's operating system.
                SkippedSteps = line.SkippedSteps.Count > 0 ? line.SkippedSteps : null,

                // Each only where it names something: the steps the leg began, the manual ones among
                // them, and the steps the run left out - a plain run lists the manual steps it did not
                // run, so it is never read as having run them.
                RanSteps = line.RanSteps.Count > 0 ? line.RanSteps : null,
                ManualSteps = line.ManualSteps.Count > 0 ? line.ManualSteps : null,
                UnselectedSteps = line.UnselectedSteps.Count > 0 ? line.UnselectedSteps : null,

                // Only where the detail stands for a list: every item of it, whole, where the line names those that fit.
                Named = line.Named.Count > 0 ? line.Named : null,

                // Only for a leg whose build is unwitnessed for one of the three: what it lacks, for whoever acts on it.
                Unwitnessed = line is { Verdict: LegVerdict.Unwitnessed, Lacks: { } lacks } ? BuildLack.Word(lacks) : null,

                // Only where the verdict does not tell who can mend it: the code, a person, or its own time.
                Mend = LedgerMend.Of(line.Mend),

                // Only where nothing of the leg ran for a copy too deep for its machine, for whoever puts that right.
                PathTooLong = line.PathTooLong ? true : (bool?)null,

                // Only for a leg that has one: a phase of its own did not pass.
                LogTail = line.LogTail.Count > 0 ? line.LogTail : null,
                line.TailPhase,
                line.LogTailEnds,

                // Only where that phase was ended before it ended itself, by a limit, a signal or a crash.
                CutShort = line.CutShort ? true : (bool?)null,

                // The digest of the phase that did not pass, whole and typed, where one was read - the errors a model
                // reads rendered, and everything kept for a reader that asks.
                digest = line.Digest?.Document(),

                // Only where CMake named the compilers it configured the leg's build with.
                Compilers = line.Compilers.Count > 0
                    ? line.Compilers.Select(compiler => new { compiler.Language, compiler.Id, compiler.Version })
                    : null,

                // Only where the leg's toolchain names a developer environment and it was set up.
                DeveloperEnvironment = line.DeveloperEnvironment is { } environment
                    ? environment with { InstallationPath = show(environment.InstallationPath) }
                    : null,

                // Only where the run was asked to set up and the leg's work named a set-up: how each came up, and went.
                SetUps = line.SetUps.Count > 0 ? line.SetUps : null,

                // Only where the leg is heavy and its machine declares admission: taken or not, how long it waited,
                // the memory in use, the room it claimed, what held the slots or claimed the room where it was not taken
                // for want of either, and the record they are kept in.
                Admission = line.Admission is { } admission
                    ? admission with
                    {
                        Holders = admission.Holders?.Select(show).ToList(),
                        Record = admission.Record is { } record ? show(record) : null,
                        Room = admission.Room is { } room ? show(room) : null,
                    }
                    : null,

                // Only where the leg names no host and it was not simply the first that takes it: which machine, why, and what
                // each machine weighed for it was reckoned to need.
                Placed = line.Chosen,

                // Only where the command measured the leg's build directory: clean.
                Space = line.Space is { } space
                    ? space with { Directory = show(space.Directory), Disk = space.Disk is { } disk ? disk with { Filesystem = show(disk.Filesystem) } : null }
                    : null,

                // Only where a step kept something, each as sync --pull takes it.
                KeptOutputs = line.KeptOutputs.Count > 0 ? line.KeptOutputs : null,

                // Only where the leg's test invocation did not pass and named paths to keep: where the evidence is, how
                // much was kept, and each file by name - kept, refused over the cap, unreadable, a directory unread, a path no
                // pattern reads with why, a link left as one, a
                // path that named nothing, a file a stop left uncopied, or one whose part-copy could not be removed. A host's
                // directory is spelled as that host spells it, as its records are.
                KeptOnFailure = line.KeptOnFailure is { } keptEvidence ? new
                {
                    Directory = show(keptEvidence.Directory),
                    Files = keptEvidence.Kept.Count,
                    keptEvidence.Bytes,
                    keptEvidence.Kept,
                    keptEvidence.RefusedOverCap,
                    keptEvidence.Unreadable,
                    keptEvidence.UnreadableDirectories,
                    keptEvidence.Unnamed,
                    keptEvidence.Links,
                    keptEvidence.NamedNothing,
                    keptEvidence.LeftAtStop,
                    keptEvidence.PartCopiesLeft,
                } : null,

                // Only where the leg's build was failed by its own tool: each unit it failed to build, by its source where the
                // build says one and its step always, how many - or why which is not known - and how far a tool that stops at
                // its first failures got, so a unit it never reached is never read as one that built.
                FailedUnits = line.FailedUnits?.Document(show),

                // Only where the leg's tests were split: how many shards were asked for, the one run alone where one was, how
                // many units they were dealt and what from, why they ran one at a time where they did, and each that ran -
                // what it was dealt, its time and verdict, why it did not pass, every unit it did not report whole, every
                // test it reported and was not dealt, the phase whose log says why, and that log where it was brought back
                // from the machine that ran the leg. And where they were held to their whole command, what it came to, how
                // many tests it reported, and each that it or they reported and the other did not.
                Shards = line.Shards is { } shards
                    ? new
                    {
                        shards.Asked,
                        shards.Shard,
                        shards.Units,
                        shards.Chosen,
                        shards.Listing,
                        shards.OneAtATime,
                        Ran = shards.Ran.Select(shard => new
                        {
                            shard.Index,
                            shard.Count,
                            shard.Units,
                            shard.Tests,
                            shard.Seconds,
                            shard.Verdict,
                            Detail = shard.Detail is null ? null : show(shard.Detail),
                            shard.Unreported,
                            shard.Undealt,
                            shard.Phase,
                            LogBroughtBack = shard.LogBroughtBack is { } kept ? show(kept) : null,
                        }),
                        Whole = shards.Whole is { } whole
                            ? new
                            {
                                whole.Tests,
                                whole.Seconds,
                                whole.Verdict,
                                Detail = whole.Detail is null ? null : show(whole.Detail),
                                whole.Missed,
                                whole.Added,
                                whole.Phase,
                                LogBroughtBack = whole.LogBroughtBack is { } here ? show(here) : null,
                            }
                            : null,
                    }
                    : null,

                // Only where the leg was given a work item's ask: what its changes chose of its tests - each unit, why and by
                // which changes, the doubts, each name its runner lists nothing for - or that it ran whole and why, its texts
                // shown as every other's are.
                Affected = line.Affected?.Through(show),

                // Only where the leg's tests failed and that is its verdict: every test its run reported red, by its name,
                // however many, each with the listed unit that holds it and the shard that ran it, and why which are red is
                // not known, or not all of it, where it is not, and why its run may have failed beyond them, where it may -
                // shown as every other text is - and that it was told, which a line without says it was not (LedgerDocumentRed).
                Red = line.Red is { } red
                    ? new
                    {
                        red.Tests,
                        Unknown = red.Unknown is { } unknown ? show(unknown) : null,
                        Beyond = red.Beyond is { } beyond ? new { beyond.Part, Why = show(beyond.Why) } : null,
                        Told = true,
                    }
                    : null,

                // Of a run again of its red tests, how each came out, in the order they were asked; and of tests named to run
                // that ran, how each name came out, in the order named.
                line.Again,
                line.Asked,

                // Only where its tests ran under a filter given their runner as written, or ran a choice - a work item's
                // changes', or units given by name (LegEntry.Reported): every test its reports named, each once, those no
                // report said ran apart where any is, and why they may not be every test that filter or choice selected,
                // shown as every other text is: the record itself, whole, which its reader reads back.
                Reported = line.Reported?.Through(show),

                // Only where it ran inside an isolation and left out the tests that start one of their own.
                NotRunIsolated = line.NotRunIsolated.Count > 0 ? line.NotRunIsolated.Select(show) : null,

                // Where a call asked for its listing, each unit its runner listed, with the names its tests are listed by.
                line.Listed,

                // Where the leg worked: its path alone for a leg in its tree, and for a copy the tree it is a copy of and the
                // reading it holds, where that is known - this run's, or what a run on what is staged found there.
                Tree = line.Tree is { } tree
                    ? new
                    {
                        Path = show(tree.Path),
                        CopyOf = tree.CopyOf is { } copyOf ? show(copyOf) : null,
                        tree.Reading?.Commit,
                        tree.Reading?.UncommittedChanges,
                        tree.Reading?.ReadBy,
                    }
                    : null,

                // Only for a leg a sweep asked about arms: each arm, whatever it reached, an arm not selected among them, with
                // what its run measured beside what it declares, and where its records are.
                Arms = line.Arms.Count > 0 ? line.Arms.Select(arm => ArmDocument(arm, show)) : null,

                // Only for a leg prove-affected-tests proved: each arm, what it came to, the units its change selected of
                // those listed, the tests it reddened, each it missed with what the graph knows of it and what the change
                // reached, the hand-off notes that widened its selection, the time of both runs, and where its records are.
                Proofs = line.Proofs.Count > 0 ? line.Proofs.Select(proof => ProofDocument(proof, show)) : null,

                // Only for a leg check-mutations --pending swept: how many of its arms held a passed, and how many it swept.
                line.PendingSweep,

                // Only for a leg a sweep stopped a control of: each control that did not pass, with what ctest registers for its red cases.
                Controls = line.Controls.Count > 0 ? line.Controls.Select(control => ControlDocument(control, show)) : null,

                // Only for a leg whose host's DssHarness failed as it started and was started once more: what each such start said.
                Retried = line.Retried.Count > 0 ? line.Retried.Select(show) : null,

                // Only for a leg whose work lost an ssh host: each try made, in the shape its file of tries keeps it.
                Outages = line.Outages.Count > 0 ? line.Outages.Select(outage => OutageDocument(outage, show)) : null,
                Timings = line.Timings.Select(timing => new
                {
                    timing.Phase,
                    Text = show(timing.Text),
                    Value = show(timing.Value),
                }),
            }),
        },
        JsonOptions);

    /// <summary>
    /// An arm's proof as data: what it came to and why, the units selected of those listed, the tests it reddened, each it
    /// missed and what the change reached, the hand-off notes that widened its selection, the time of both runs and where its
    /// records are - each text of the harness's own told as <paramref name="show"/> tells it.
    /// </summary>
    private static object ProofDocument(Mutations.ProofEntry proof, Func<string, string> show)
        => new
        {
            proof.Arm,
            proof.Verdict,
            Detail = show(proof.Detail),
            proof.Listed,
            proof.Selected,
            WholeBecause = proof.WholeBecause is { } why ? show(why) : null,
            proof.Red,
            Missed = proof.Missed.Select(miss => new { miss.Test, Known = miss.Known is { } known ? show(known) : null }),
            Reached = proof.Reached.Select(reach => new { reach.Test, Path = reach.Path.Select(show) }),
            proof.SelectedSeconds,
            proof.WholeSeconds,
            Records = proof.Records is { } records ? show(records) : null,
        };

    /// <summary>
    /// A try of a host lost as the record it leaves among its leg's records holds it (<see cref="LegRecords.Outages"/>): the
    /// very shape it has beneath its leg in the ledger's data, so one reader reads both, on one line.
    /// </summary>
    /// <param name="outage">The try.</param>
    internal static string OutageJson(Hosts.HostOutage outage)
    {
        ArgumentNullException.ThrowIfNull(outage);

        return JsonSerializer.Serialize(OutageDocument(outage, AsWritten), ReportJson.LineOptions);
    }

    /// <summary>
    /// A try of a host lost as data: its stage, which try, the wait before it, how it lost the host and what it came to -
    /// how it lost the host told as <paramref name="show"/> tells it.
    /// </summary>
    private static object OutageDocument(Hosts.HostOutage outage, Func<string, string> show) => new
    {
        outage.Stage,
        outage.Try,
        outage.WaitedSeconds,
        Cause = outage.Cause is { } cause ? show(cause) : null,
        outage.Came,
    };

    /// <summary>
    /// A control's line as data: what it came to and why, the cases it reddened, where its records are, and what ctest
    /// registers for them - each path and line of the harness's own told as <paramref name="show"/> tells it.
    /// </summary>
    private static object ControlDocument(ControlEntry control, Func<string, string> show) => new
    {
        control.Runner,
        control.Verdict,
        Detail = show(control.Detail),
        control.Reds,
        Records = show(control.Records),
        Ctest = control.Ctest is { } ctest
            ? new
            {
                ctest.Matched,
                ctest.Unread,
                Tests = ctest.Tests.Select(test => new
                {
                    test.Test,
                    test.Cases,
                    NotApplied = test.NotApplied.Select(notApplied => new { notApplied.Name, notApplied.Value, notApplied.SetUpBy }),
                }),
            }
            : null,
    };

    /// <summary>
    /// A leg's line as the run's own record holds it (<see cref="RunLog"/>): the very shape it has in the ledger's data, each
    /// path and line as this machine spells it, so one reader reads both (<see cref="LedgerDocument.ReadLeg"/>).
    /// </summary>
    /// <param name="entry">The leg's line.</param>
    internal static JsonObject LegDocument(LegEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // Taken out of the ledger of the one leg, whose one writer says a line's shape; detached, so it is written alone.
        var legs = JsonDepth.ParseNode(From([entry], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []))!["legs"]!.AsArray();
        var line = legs[0]!.AsObject();

        legs.RemoveAt(0);

        return line;
    }

    /// <summary>
    /// An arm's line as the record it leaves among its records holds it: the very shape it has beneath its leg in the
    /// ledger's data, so one reader reads both.
    /// </summary>
    /// <param name="arm">The arm's line.</param>
    internal static string ArmJson(ArmEntry arm)
    {
        ArgumentNullException.ThrowIfNull(arm);

        return JsonSerializer.Serialize(ArmDocument(arm, AsWritten), JsonOptions);
    }

    /// <summary>
    /// An arm's line as data: what it reached and why, with what its run measured beside what it declares, and where its
    /// records are - each path and line of the harness's own told as <paramref name="show"/> tells it.
    /// </summary>
    private static object ArmDocument(ArmEntry arm, Func<string, string> show) => new
    {
        arm.Arm,
        Verdict = Verdicts.Display(arm.Verdict),
        Failure = Verdicts.IsFailure(arm.Verdict),
        Detail = show(arm.Detail),
        DurationSeconds = Seconds(arm.Duration),
        arm.Worker,
        arm.Cases,
        arm.DeclaredCases,
        arm.Reds,
        arm.DeclaredReds,
        Records = arm.Records is { } records ? show(records) : null,
        arm.Key,
        arm.Held,
        Pending = arm.Pending is { } pending ? new { pending.Code, Said = show(pending.Said), pending.Paths } : null,
    };

    /// <summary>
    /// Which legs ran a different number of tests from the rest of their project and test set, and
    /// what the rest ran.
    /// </summary>
    /// <remarks>
    /// Legs running the same suite are meant to run the same tests. A leg that reports three where
    /// its siblings report four hundred is green on both the exit code and the success pattern, and
    /// neither of those can see the difference — a filter that matched almost nothing, a discovery
    /// step that failed quietly, a test project excluded by a stale glob. The count is the only
    /// thing in the ledger that can, so a leg disagreeing with the others is marked.
    /// <para>
    /// The same suite is the same project and the same test set: a leg testing another project runs
    /// another suite, and so does one whose test settings name a set of its own - a platform's own
    /// tests, a sanitizer leg's subset - where a count that differs is expected. A leg that resolves no
    /// project is compared with nothing. Within one, compared only where at least three legs reported a
    /// count: with two, "which one is wrong" has no answer, and marking both says nothing a reader can
    /// act on. Emulated legs are compared with the rest here, because a count does not depend on how
    /// fast the machine is.
    /// </para>
    /// </remarks>
    private static Dictionary<string, string> CompareCounts(IReadOnlyList<LegEntry> entries)
    {
        var marks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // One project at a time, and one test set within it, each named as configuration keys are.
        var suites = entries
            .Where(entry => entry.TestCount is not null && entry.Project is not null && !Verdicts.IsFailure(entry.Verdict))
            .GroupBy(entry => entry.Project, StringComparer.OrdinalIgnoreCase)
            .SelectMany(project => project.GroupBy(entry => entry.TestSet, StringComparer.OrdinalIgnoreCase));

        foreach (var suite in suites)
        {
            var counted = suite.ToList();

            if (counted.Count < 3)
            {
                continue;
            }

            var agreed = counted
                .GroupBy(entry => entry.TestCount!.Value)
                .OrderByDescending(group => group.Count())
                .First();

            if (agreed.Count() == counted.Count)
            {
                continue;
            }

            foreach (var entry in counted.Where(entry => entry.TestCount != agreed.Key))
            {
                marks[entry.Leg] = $"it ran {ReportText.Counted(entry.TestCount!.Value, "test")}, where {ReportText.Counted(agreed.Count(), "other leg")} ran {agreed.Key}";
            }
        }

        return marks;
    }

    /// <summary>
    /// Which legs have a phase slower than its siblings, and by how much. Phases are compared only
    /// with the same phase on legs of the same kind this machine ran: an emulated leg is never compared
    /// with a native one, because the two have no common scale and every emulated leg would be marked
    /// forever - and a leg another machine ran is compared on that machine, among the legs it ran, never
    /// against another machine's clock and speed.
    /// </summary>
    private static Dictionary<string, List<string>> Compare(IReadOnlyList<LegEntry> entries, double factor)
    {
        var marks = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        if (factor <= 0)
        {
            return marks;
        }

        // One kind at a time, and one phase within it, named as configuration keys are.
        var groups = entries
            .Where(entry => entry.HostRunId is null)
            .SelectMany(entry => entry.Phases.Select(phase => (entry.Leg, entry.Emulated, Phase: phase)))
            .GroupBy(item => item.Emulated)
            .SelectMany(kind => kind.GroupBy(item => item.Phase.Phase, StringComparer.OrdinalIgnoreCase));

        foreach (var group in groups)
        {
            var members = group.ToList();

            if (members.Count < 2)
            {
                continue;
            }

            for (var index = 0; index < members.Count; index++)
            {
                var member = members[index];

                // Measured against the middle of its siblings rather than the fastest: with three
                // legs where one is slow, the fastest alone would mark the two honest ones too.
                // Excluded by position, since two legs can legitimately record identical phases.
                var baseline = Median(members.Where((_, other) => other != index).Select(other => other.Phase.Duration));

                if (baseline <= TimeSpan.Zero || member.Phase.Duration <= baseline * factor)
                {
                    continue;
                }

                if (!marks.TryGetValue(member.Leg, out var notes))
                {
                    notes = [];
                    marks[member.Leg] = notes;
                }

                notes.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{member.Phase.Phase} took {FormatDuration(member.Phase.Duration)} against {FormatDuration(baseline)} on sibling legs"));
            }
        }

        return marks;
    }

    /// <summary>The middle of <paramref name="durations"/> by length - the mean of the two middle ones where they are even - or nothing where there are none.</summary>
    /// <param name="durations">The durations.</param>
    internal static TimeSpan Median(IEnumerable<TimeSpan> durations)
    {
        var ordered = durations.Order().ToList();

        return ordered.Count switch
        {
            0 => TimeSpan.Zero,
            _ when ordered.Count % 2 == 1 => ordered[ordered.Count / 2],
            _ => (ordered[(ordered.Count / 2) - 1] + ordered[ordered.Count / 2]) / 2,
        };
    }

    /// <summary>
    /// What one leg has to say for itself, as the leg said it.
    /// </summary>
    /// <param name="entry">The leg's entry.</param>
    /// <remarks>
    /// The count where the leg has one and nothing more urgent to say. A passing leg's detail is
    /// the evidence it passed on, and two legs running the same tests that report different counts
    /// are only comparable if the table shows both: one of them quietly skipped a group, and a
    /// blank column beside a green verdict hides exactly that.
    /// <para>
    /// Deliberately without the timing mark. The notes travel beside the detail, not inside it, so
    /// a reader that receives this ledger and reports it again — which is every remote leg, whose
    /// host runs this same code and answers with <c>--json</c> — composes the mark once rather than
    /// once per machine the answer passed through. Measured on a consumer's two-leg run: the whole
    /// explanation appeared twice, concatenated, in the one column a reader actually looks at.
    /// </para>
    /// </remarks>
    internal static string DetailOf(LegEntry entry)
        => entry.Detail.Length == 0 && entry.TestCount is { } count
            ? $"{count} test{(count == 1 ? string.Empty : "s")}"
            : entry.Detail;

    /// <summary>All a leg's line says beside its verdict and its time, in the table's row and in the closing line of a run of one leg.</summary>
    private static string Marked(LedgerLine line)
        => Marked(
            line.Detail,
            line.Tree,
            line.TimingNotes,
            line.Compilers,
            line.DeveloperEnvironment,
            line.SetUps,
            line.Admission,
            line.TestCountNote,
            Build.FailedUnits.SaidBeside(line.FailedUnits, line.Digest),
            line.Retried,
            line.Shards,
            line.Affected,
            line.Outages,
            line.OutagesRecord,
            line.Red,
            line.Chosen,
            line.NotRunIsolated);

    /// <summary>
    /// <paramref name="detail"/> with what its build said of the units it failed to build, the shards its tests were
    /// split into, the compilers the leg built with, the developer environment it started in, how its machine admitted it, a test
    /// count that stands apart and the timing mark, for a line that shows one leg.
    /// </summary>
    /// <param name="detail">What the leg said.</param>
    /// <param name="tree">The tree it worked in, whose reading it says where it worked in a copy.</param>
    /// <param name="notes">Why its timings are suspect, if they are.</param>
    /// <param name="compilers">The compilers CMake configured its build with.</param>
    /// <param name="developerEnvironment">The developer environment its processes started in, if one was set up.</param>
    /// <param name="setUps">What it did with each set-up its work named.</param>
    /// <param name="admission">How its machine took it, where it is heavy and the machine declares admission.</param>
    /// <param name="testCountNote">Why its test count stands apart from its siblings', if it does.</param>
    /// <param name="failedUnits">What it says of the units its build failed to build (<see cref="Build.FailedUnits.SaidBeside"/>).</param>
    /// <param name="retried">What each start of its command on its host that failed before anything ran said, if any did.</param>
    /// <param name="shards">The shards its tests were split into, if they were.</param>
    /// <param name="affected">What a work item's changes chose of its tests, if it was given their ask.</param>
    /// <param name="outages">Each try its work made of an ssh host lost under it, if any was lost.</param>
    /// <param name="outagesRecord">Where this machine kept those tries, if it kept them.</param>
    /// <param name="red">Its red tests, of a leg whose run reported any.</param>
    /// <param name="chosen">Why it was placed where it ran, where that is said.</param>
    /// <param name="notRunIsolated">What its runner was given to leave out as it ran inside an isolation, if anything was.</param>
    /// <remarks>
    /// Composed here, from fields that travel beside the detail rather than inside it, so a ledger a
    /// host reported and this machine reports again names each once.
    /// </remarks>
    internal static string Marked(
        string detail,
        WorkedTree? tree,
        IReadOnlyList<string> notes,
        IReadOnlyList<Build.CompilerFact> compilers,
        Hosts.DeveloperEnvironmentFact? developerEnvironment,
        IReadOnlyList<SetUps.SetUpFact> setUps,
        AdmissionFact? admission,
        string? testCountNote,
        Build.FailedUnits? failedUnits = null,
        IReadOnlyList<string>? retried = null,
        Testing.Shards.LegShards? shards = null,
        Testing.Affected.AffectedLeg? affected = null,
        IReadOnlyList<Hosts.HostOutage>? outages = null,
        string? outagesRecord = null,
        Testing.LegRed? red = null,
        LegChosen? chosen = null,
        IReadOnlyList<string>? notRunIsolated = null)
    {
        var parts = new List<string>();

        if (detail.Length > 0)
        {
            parts.Add(detail);
        }

        // Beside the failure it explains: how many units failed, and how far a tool that stops at its first failures got.
        if (failedUnits is not null)
        {
            parts.Add(failedUnits.Describe());
        }

        // How many of its tests are red, and in a few words that they may not be all of what failed, where that is not known
        // to be so: what is not known is never read as known.
        if (red is { Tests.Count: > 0 })
        {
            parts.Add($"{ReportText.Counted(red.Tests.Count, "test")} red{(red is { Unknown: null, Beyond: null } ? string.Empty : ", maybe more")}");
        }

        // Whatever the leg reached: a pass says nothing of these, which are owed to a run outside.
        if (notRunIsolated is { Count: > 0 })
        {
            parts.Add($"not run, so not proved here, for each needs an isolation of its own and this leg ran inside one: {string.Join(", ", notRunIsolated)}");
        }

        // What a work item's changes chose of its tests, where it was given their ask: how many units, or that it ran whole.
        if (affected is not null)
        {
            parts.Add(affected.Describe());
        }

        // What the leg's tests ran as, where they were split: fewer shards than were asked for among it.
        if (shards is not null)
        {
            parts.Add(shards.Describe());
        }

        // Which tree a leg on a copy tested, as its machine was told it: a run's legs here and on hosts can be read for
        // the same reading by this alone.
        if (tree?.Said is { } read)
        {
            parts.Add(read);
        }

        if (Build.CompilerFacts.Describe(compilers) is { } compiler)
        {
            parts.Add(compiler);
        }

        if (developerEnvironment is not null)
        {
            parts.Add(developerEnvironment.Describe());
        }

        parts.AddRange(setUps.Select(setUp => setUp.Describe()));

        if (chosen is not null)
        {
            parts.Add(chosen.Describe());
        }

        // A leg not let start says why as its detail; one let start says how, beside it.
        if (admission?.Describe() is { } admitted)
        {
            parts.Add(admitted);
        }

        if (testCountNote is { Length: > 0 })
        {
            parts.Add("test count differs: " + testCountNote);
        }

        // Whatever the leg reached: a host whose DssHarness failed as it started, and answered the next start, is a failure
        // that happened, and a reader seeing it twice knows the host's tool is not settled.
        if (retried is { Count: > 0 })
        {
            parts.Add(HostRestarts.Retried(retried));
        }

        // Whatever the leg reached: a host lost under its work and taken up again is told, and where every try is kept.
        if (Hosts.HostOutages.Describe(outages ?? [], outagesRecord) is { } lost)
        {
            parts.Add(lost);
        }

        if (notes.Count > 0)
        {
            parts.Add("timings suspect: " + ReportText.Apart(notes));
        }

        return ReportText.Apart(parts);
    }

    private static int Width(string heading, IEnumerable<string> values)
        => Math.Max(heading.Length, values.Select(value => value.Length).DefaultIfEmpty(0).Max());

    private static string Row(string leg, string verdict, string duration, string detail, int legWidth, int verdictWidth, int durationWidth)
        => (leg.PadRight(legWidth) + "  " + verdict.PadRight(verdictWidth) + "  " + duration.PadLeft(durationWidth) + "  " + detail).TrimEnd();

    /// <summary>A duration as every seconds field of <c>--json</c> gives it: to the millisecond.</summary>
    /// <param name="duration">The duration.</param>
    internal static double Seconds(TimeSpan duration) => Math.Round(duration.TotalSeconds, 3);
}

/// <summary>
/// One leg a run placed and the place it works in, as the run says it before anything syncs: for a leg a host runs, the tree
/// synced to that host and the copy there, as the host's copy place says it (<see cref="Sync.HostCopyPlace.Describe"/>).
/// </summary>
/// <param name="Leg">The leg.</param>
/// <param name="Host">The host it runs on, as the command line names it.</param>
/// <param name="Tree">The tree on this machine its copy is synced from, or the tree it works in where it runs here.</param>
/// <param name="Copy">The copy it works in on that host, as its setting writes it; the tree itself where it runs here.</param>
/// <param name="Said">The line that says it, after the leg's name.</param>
public sealed record LegCopy(string Leg, string Host, string Tree, string Copy, string Said);
