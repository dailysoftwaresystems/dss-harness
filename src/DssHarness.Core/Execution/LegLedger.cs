using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Execution;

/// <summary>One phase of a leg, as the ledger records it.</summary>
/// <param name="Phase">The phase's name, which is what sibling legs are compared by.</param>
/// <param name="Duration">The command's own time, from the monotonic clock.</param>
/// <param name="ClockStepped">
/// Whether wall-clock time and monotonic time disagreed across the phase by more than the
/// tolerance, meaning it spanned a clock step or a host sleep. A host that slept once reported a
/// 4 millisecond test at 729 seconds.
/// </param>
public sealed record PhaseRecord(string Phase, TimeSpan Duration, bool ClockStepped);

/// <summary>
/// One timing a phase reported about itself, pulled from its output under <c>--time</c>.
/// </summary>
/// <remarks>
/// Carries the phase as well as the value because a leg runs several, and a list of bare numbers
/// with nothing saying which phase produced them is not a measurement anyone can act on. The
/// matched text is kept beside the captured value so a reader can see what the pattern actually
/// found, rather than trusting a number whose units the pattern alone decided.
/// </remarks>
/// <param name="Phase">The phase whose output carried the mark.</param>
/// <param name="Text">The whole match, as the phase printed it.</param>
/// <param name="Value">The first captured group, or the whole match when the pattern captures none.</param>
public sealed record TimingMark(string Phase, string Text, string Value);

/// <summary>One leg's line in the ledger.</summary>
public sealed record LegEntry
{
    /// <summary>The leg, as the configuration names it.</summary>
    public required string Leg { get; init; }

    /// <summary>The one verdict it reached.</summary>
    public required LegVerdict Verdict { get; init; }

    /// <summary>
    /// The code its verdict was reached in, where the verdict alone does not say it: a clean's line of a host whose copies
    /// of gone trees were dealt with carries the code its removal ends in (<see cref="Worktrees.HostCopyRemoval.ExitCode"/>),
    /// or the refusal's own where one refused the whole removal; a clean's line of
    /// a leg on this machine the code its workers' and copies' removal ends in, a worker or a copy left because whether a run holds it cannot be told among
    /// them (<see cref="Sync.WorkerLeft.Untold"/>) - so a copy left failed for a refusal (13) ends the clean in 13, never in
    /// the failed verdict's 20; a clean's line of a leg a host cleaned the code that host's line carried
    /// (<see cref="LedgerDocumentLeg.ExitCode"/>), so the host's 13 stays 13 here. <see langword="null"/> where it was not
    /// given; it may be the verdict's own (<see cref="Verdicts.ExitCodeFor"/>), which no line carries. The line takes of it
    /// only what the one rule of a line's code gives (<see cref="Verdicts.CodeCarried"/>, <see cref="LedgerLine.ExitCode"/>):
    /// none beside a pass, for the code of success, or for the verdict's own. The run's exit reads the line's
    /// (<see cref="LedgerReport.ExitCodeGiven"/>), and a line's <c>--json</c> carries it as <c>exitCode</c>; no column of
    /// the table says it.
    /// </summary>
    public int? ExitCode { get; init; }

    /// <summary>What produced the verdict, in the words the DETAIL column shows.</summary>
    public string Detail { get; init; } = string.Empty;

    /// <summary>
    /// The whole leg's time, from the monotonic clock. Zero for a leg that never ran, which the
    /// table then leaves blank rather than reporting as an instant run.
    /// </summary>
    public TimeSpan Duration { get; init; }

    /// <summary>
    /// The time the leg's own commands took. Reported apart from the whole, because the difference
    /// is what the harness itself spent on syncing, fingerprinting and sampling, and a leg that
    /// looks slow for that reason is a different problem from one whose build is slow.
    /// </summary>
    public TimeSpan CommandTime { get; init; }

    /// <summary>
    /// Whether the leg ran under emulation. An emulated leg is never compared with a native one:
    /// the two have no common scale, and comparing them marks every emulated leg suspect forever.
    /// </summary>
    public bool Emulated { get; init; }

    /// <summary>How many tests the leg reported running, where a count pattern extracted one.</summary>
    public int? TestCount { get; init; }

    /// <summary>
    /// The project whose tests <see cref="TestCount"/> counts, by name: recorded with the count by a
    /// test that reached its runner, and <see langword="null"/> on every other leg - a build, a run, a
    /// test stopped before its runner - and where the leg resolves no project. A count is compared only
    /// with the others of the same project and <see cref="TestSet"/>, and one with no project with nothing.
    /// </summary>
    /// <remarks>
    /// Recorded where the count is made, on the host that ran the leg, rather than looked up again
    /// wherever a report is built, as <see cref="Emulated"/> is for the duration comparison: a report
    /// composed from another host's <c>--json</c> has only the entries that arrived, and a host running
    /// what it has staged may have run another test set than this machine's configuration now names.
    /// </remarks>
    public string? Project { get; init; }

    /// <summary>
    /// Which of <see cref="Project"/>'s test sets <see cref="TestCount"/> belongs to, as the test
    /// invocation that produced it names it with <c>testSet</c>; <see langword="null"/> for the
    /// project's own shared set.
    /// </summary>
    public string? TestSet { get; init; }

    /// <summary>Each phase, for the comparison that marks a slow one suspect.</summary>
    public IReadOnlyList<PhaseRecord> Phases { get; init; } = [];

    /// <summary>
    /// What the leg's phases reported about their own timing under <c>--time</c>. Empty without it,
    /// and empty with it where no timing pattern is configured or none matched. Every mark: where the phases kept them in
    /// their timing records, read from there each time the marks are asked for, never held (<see cref="PhaseTimings"/>).
    /// </summary>
    public IEnumerable<TimingMark> Timings { get; init; } = [];

    /// <summary>
    /// Anything already known to make this leg's timings meaningless, such as a phase that spanned a
    /// clock step or a host sleep.
    /// </summary>
    public IReadOnlyList<string> TimingNotes { get; init; } = [];

    /// <summary>
    /// Where this leg's records are when another host ran it: that host's own run directory, since a
    /// host runs a leg under a run of its own. Null for a leg this machine ran, whose records are in
    /// this run's directory.
    /// </summary>
    public string? RunDirectory { get; init; }

    /// <summary>
    /// The run a host ran the leg under, which the host's command named as it began: <see langword="null"/> for a leg
    /// this machine ran, whose run is the reader's own.
    /// </summary>
    public RunId? HostRunId { get; init; }

    /// <summary>
    /// The directory the run kept this leg's own records in, as its machine spells it - a host's with its home as
    /// <c>~</c> - wherever the leg ran. <see langword="null"/> for a leg that kept none: refused, not admitted,
    /// skipped, before its work began.
    /// </summary>
    public string? Records { get; init; }

    /// <summary>Each phase log in <see cref="Records"/>, by phase, in the order of their names.</summary>
    public IReadOnlyList<PhaseLogFile>? Logs { get; init; }

    /// <summary>
    /// Where another machine ran the leg, the log of its phase that did not pass (<see cref="TailPhase"/>), brought back
    /// to this machine as the leg ended - read through the host's copy a piece at a time - and kept in this run's records
    /// as a local leg's own logs are (<see cref="LegRecords.PhaseLog"/>), so the whole of what that phase printed is one
    /// read away here too. <see langword="null"/> for a leg this machine ran, whose <see cref="Logs"/> hold it, and where
    /// none was brought back: the host listed no log of that phase, or it could not be read, which the leg's progress said.
    /// </summary>
    public string? LogBroughtBack { get; init; }

    /// <summary>
    /// Where another machine ran the leg, where this machine keeps the line that machine answered for it - a ledger of the
    /// one leg (<see cref="LegRecords.HostLedger"/>), naming where the leg's records and each of its logs are on that machine,
    /// as it spells them - in the issuing tree's records of the run, so what ran there is found from where it was asked
    /// for whatever the leg reached. <see langword="null"/> for a leg this machine ran, and where it could not be kept,
    /// which the run warned of.
    /// </summary>
    public string? HostLedger { get; init; }

    /// <summary>
    /// The last lines the leg's last phase that did not pass printed, on either stream in the order they
    /// came, secrets masked: what a reader who cannot open its log needs first. Empty for a leg that passed,
    /// and for one whose every phase passed, whatever else decided its verdict.
    /// </summary>
    public IReadOnlyList<string> LogTail { get; init; } = [];

    /// <summary>
    /// Which line of its phase's output the last of <see cref="LogTail"/> is, never less than its number in the log: by it, what
    /// was printed after the last thing <see cref="Digest"/> says is told apart. Null where no phase of its own failed, or it is not known.
    /// </summary>
    public long? LogTailEnds { get; init; }

    /// <summary>
    /// Whether <see cref="TailPhase"/> was ended before it ended itself - by a limit of the harness's, by a signal or a
    /// crash its exit code says (<see cref="PhaseResult.CutShort"/>), or, of tests, with a code their runner does not end with where
    /// a test failed (<see cref="Testing.Shards.ITestShardStrategy.FailsWith"/>) - so that its last lines tell where it stood, whatever
    /// <see cref="Digest"/> says of what came before.
    /// </summary>
    public bool CutShort { get; init; }

    /// <summary>
    /// The phase <see cref="LogTail"/>'s lines are of - the leg's last phase that did not pass - or <see langword="null"/>
    /// where it holds none: what a reader is told first of where the leg stopped.
    /// </summary>
    public string? TailPhase { get; init; }

    /// <summary>
    /// The steps of the runner's action this leg's operating system does not run, by name, in the order
    /// they are declared: left out on purpose, and said so, rather than simply absent.
    /// </summary>
    public IReadOnlyList<string> SkippedSteps { get; init; } = [];

    /// <summary>
    /// The steps this leg ran - its runner's action's, or the runner's own phases - by name, in the order
    /// they ran: each one whose work began, in this attempt or an earlier one of the same run, and none
    /// after the one that stopped it.
    /// </summary>
    public IReadOnlyList<string> RanSteps { get; init; } = [];

    /// <summary>
    /// The manual steps this leg ran, by name, in the order they are declared: work that runs only where a
    /// run names it, marked so, so a line that measured something says which of its steps did.
    /// </summary>
    public IReadOnlyList<string> ManualSteps { get; init; } = [];

    /// <summary>
    /// The steps of the runner's action this run did not select, by name, in the order they are declared:
    /// a manual step a plain run leaves out, or a step a run naming others does not reach. Listed, so a
    /// run that left a step out is never read as having run it.
    /// </summary>
    public IReadOnlyList<string> UnselectedSteps { get; init; } = [];

    /// <summary>
    /// Every item the verdict's detail stands for, whole and in order (<see cref="ReachedVerdict.Named"/>): the detail
    /// names as many as fit its line, and the rest are here, in the ledger and as the leg's <c>named</c> in
    /// <c>--json</c>. Empty where the detail names no list.
    /// </summary>
    public IReadOnlyList<string> Named { get; init; } = [];

    /// <summary>What the leg's build lacks, where it ended unwitnessed for it (<see cref="ReachedVerdict.Lacks"/>); null on every other leg.</summary>
    public BuildLacks? Lacks { get; init; }

    /// <summary>Who can mend what the leg ended on, where its verdict does not tell (<see cref="ReachedVerdict.Mend"/>); null on every other leg.</summary>
    public EndMend? Mend { get; init; }

    /// <summary>Whether nothing of the leg ran for a copy a path in which would be too long for its machine (<see cref="ReachedVerdict.PathTooLong"/>).</summary>
    public bool PathTooLong { get; init; }

    /// <summary>
    /// The compilers CMake configured the leg's build with, as it reported them: named on its line
    /// with whatever verdict it reached, so every verdict says which compiler produced what it judged.
    /// </summary>
    public IReadOnlyList<Build.CompilerFact> Compilers { get; init; } = [];

    /// <summary>
    /// The developer environment the leg's processes started in, where its toolchain names one and it
    /// was set up: which Visual Studio instance and tools, for which processor. Named on its line with
    /// whatever verdict it reached, as the compilers are.
    /// </summary>
    public Hosts.DeveloperEnvironmentFact? DeveloperEnvironment { get; init; }

    /// <summary>
    /// What the leg did with each set-up its work named, where its run was asked to set up: how each came up for it, and
    /// how it let go of it. Named on its line with whatever verdict it reached.
    /// </summary>
    public IReadOnlyList<SetUps.SetUpFact> SetUps { get; init; } = [];

    /// <summary>
    /// How the leg's machine took it, where it is heavy and that machine declares admission: how long it waited, and
    /// the memory in use it started at. An admitted leg's line names both, whatever verdict it then reached; a leg not
    /// admitted says why as its detail.
    /// </summary>
    public AdmissionFact? Admission { get; init; }

    /// <summary>
    /// What the leg's build directory held and the room on its filesystem, where the command measured
    /// them: <c>clean</c>, whether it removed the directory or only looked.
    /// </summary>
    public BuildSpace? Space { get; init; }

    /// <summary>
    /// Each file the leg's steps kept, relative to its tree with forward slashes: the path <c>sync --pull</c>
    /// takes to bring it back from the host that kept it.
    /// </summary>
    public IReadOnlyList<string> KeptOutputs { get; init; } = [];

    /// <summary>
    /// What the leg's test invocation kept of the files it named when it did not pass, as evidence beside its verdict -
    /// never an output, which a later step reads. <see langword="null"/> where it named nothing, or passed.
    /// </summary>
    public KeptOnFailure? KeptOnFailure { get; init; }

    /// <summary>
    /// What the leg's failing phase digested to, where its failure is the leg's verdict (<see cref="Results.PhaseDigest"/>):
    /// a test's structured results files first - a TRX, a JUnit XML, Dart's JSON stream, a SARIF log - and the phase's
    /// own log, a build's, a test's or a runner's failing step's, read by the parsers chosen for it beside them, what it
    /// says that the files lack added; of a leg a host ran, the host's own, as its ledger carried it. The typed diagnostics and test failures, folded, every
    /// one held, with the counts of each over the whole output and the first error in the order the tool met it;
    /// each diagnostic's log range numbers the lines of that phase's log as the file numbers them. What the parsers did
    /// not understand, and what a results path could not give, stays in its unparsed lines. <see langword="null"/> where
    /// the leg passed, where something else decided its verdict, and where nothing was read and nothing said.
    /// </summary>
    public ResultDigest? Digest { get; init; }

    /// <summary>
    /// What the leg's tests ran as where they were split into shards (<see cref="Testing.Shards.ShardedTests"/>): how many,
    /// of how many units, and each shard's time and verdict. <see langword="null"/> on every other leg.
    /// </summary>
    public Testing.Shards.LegShards? Shards { get; init; }

    /// <summary>
    /// What a work item's changes chose of the leg's tests, where it was given their ask (<see cref="Testing.Affected.AffectedTests.Units"/>):
    /// each unit chosen and why, or that it ran whole and why - kept as it was chosen (<see cref="LegLedger.Chose"/>), so a
    /// leg whose tests then threw says it too. <see langword="null"/> on every other leg, and on one that ended before its
    /// tests were chosen.
    /// </summary>
    public Testing.Affected.AffectedLeg? Affected { get; init; }

    /// <summary>
    /// Every test the leg's run reported red, by its name, however many, each with the listed unit that holds it and the
    /// shard that ran it, and why which tests are red is not known where it is not (<see cref="Testing.LegRed"/>): read from
    /// the reports of each test the leg's tests wrote, where its tests failed and that is its verdict. <see langword="null"/>
    /// on every other leg - one that passed, one whose build failed, one something other than its tests decided.
    /// </summary>
    public Testing.LegRed? Red { get; init; }

    /// <summary>
    /// Of a run again of the leg's red tests (<see cref="Testing.TestRequest.Again"/>), how each came out, in the order they
    /// were asked: passed, red or skipped as its reports said, absent where no unit of its listing holds it, unreported where
    /// it ran and no report read whole named it (<see cref="Testing.Affected.LegAgainTest"/>). <see langword="null"/> on every
    /// other leg.
    /// </summary>
    public IReadOnlyList<Testing.Affected.LegAgainTest>? Again { get; init; }

    /// <summary>
    /// Of a run of tests named to run (<see cref="Testing.TestRequest.Tests"/>) that ran, how each name came out, in the order
    /// they were named, each once - the unit that holds it, or the one it names: passed, red or skipped as its reports said,
    /// unreported where its unit ran and no report read whole named it (<see cref="Testing.Affected.LegAgainTest"/>) - what
    /// says a name ran, which the leg's verdict, of every unit that ran, never says of one. <see langword="null"/> on every
    /// other leg, and where none of the leg's tests ran: a name its listing does not hold, or one whose tests its runner says
    /// it runs none of, ran nothing, which its choice says (<see cref="Testing.Affected.AffectedLeg.Absent"/>,
    /// <see cref="Testing.Affected.AffectedLeg.Off"/>).
    /// </summary>
    public IReadOnlyList<Testing.Affected.LegAgainTest>? Asked { get; init; }

    /// <summary>
    /// Of a leg whose tests ran under a filter given their runner as written (<c>TestService.Filtered</c>), or in a work
    /// item's own run, whatever it chose of them (<see cref="Testing.TestRequest.EachTest"/>) - whatever they came to, every
    /// test its run's reports named, each once by its name, those it skipped apart, and why they may not be every test it
    /// ran, where they may not (<see cref="Testing.LegReported"/>): what a filter selected, known from its own run, for no
    /// listing says it; and how each test of what the item's run ran came out, which its unit's outcome, or the leg's, does
    /// not say. <see langword="null"/> on every other leg, and on one none of whose tests ran.
    /// </summary>
    public Testing.LegReported? Reported { get; init; }

    /// <summary>
    /// Of a leg whose tests ran inside the operating system's isolation, the exclusions its test invocation's
    /// <c>ownIsolation</c> gave its runner, as declared: the tests they name were not run, for each starts an isolation of its
    /// own, which the system makes none of inside another. Owed to a run outside every isolation, whatever this leg came to.
    /// Empty on every other leg.
    /// </summary>
    public IReadOnlyList<string> NotRunIsolated { get; init; } = [];

    /// <summary>
    /// Where a call asked for the leg's listing (<see cref="Testing.TestRequest.ListTests"/>), each unit its runner listed on
    /// the leg's own build, in its order, with the names its tests are listed by (<see cref="Testing.Affected.LegListedUnit"/>):
    /// what a call may name to run. <see langword="null"/> on every other leg, and where it could not be listed.
    /// </summary>
    public IReadOnlyList<Testing.Affected.LegListedUnit>? Listed { get; init; }

    /// <summary>
    /// The units the leg's build failed to build, where its build's own tool failed it and that failure is its verdict:
    /// each by its source, how many, and how far a tool that stops at its first failures got (<see cref="Build.FailedUnits"/>).
    /// <see langword="null"/> on every other leg.
    /// </summary>
    public Build.FailedUnits? FailedUnits { get; init; }

    /// <summary>
    /// Each mutation arm the leg was asked about, in the registry's order, with the verdict it reached there: empty for
    /// every command but <c>check-mutations</c>. The leg's own verdict is the worst of its own and these.
    /// </summary>
    public IReadOnlyList<ArmEntry> Arms { get; init; } = [];

    /// <summary>
    /// Each arm <c>prove-affected-tests</c> proved on the leg, in the registry's order, with what it came to: empty for every
    /// other command. The leg's verdict is the worst of them: failed where one was missed, unwitnessed where one could not
    /// be judged.
    /// </summary>
    public IReadOnlyList<Mutations.ProofEntry> Proofs { get; init; } = [];

    /// <summary>
    /// What <c>check-mutations --pending</c> made of the leg's arms: how many held a recorded <c>passed</c>, and how many it
    /// swept; <see langword="null"/> for every leg of every other command, and of a sweep without it.
    /// </summary>
    public PendingSweep? PendingSweep { get; init; }

    /// <summary>
    /// Each control of the leg's sweep that did not pass - the unmutated run of a test binary that reddened, hung or could
    /// not run - with the cases it reddened, where its records are and what ctest registers for them that a sweep does not
    /// apply; empty for every leg of every command but <c>check-mutations</c>.
    /// </summary>
    public IReadOnlyList<ControlEntry> Controls { get; init; } = [];

    /// <summary>
    /// The refusal of the run this leg's work was ended by, where the leg had reached verdicts worth keeping by then - the
    /// arms a sweep had judged - or done what nothing else would say, what a clean of it had removed: this line is recorded, and then the refusal ends the run, as one raised from a leg's work
    /// does. <see langword="null"/> on every line a ledger holds, and nothing a ledger writes: the refusal is the run's.
    /// </summary>
    public Results.HarnessException? EndsTheRun { get; init; }

    /// <summary>
    /// This line, ending the run once it is recorded where <paramref name="met"/> - what letting the leg go met beside the
    /// line it came to, or the end it raised, kept beside what was met so - holds a refusal of the run
    /// (<see cref="KnownCauses.RefusalAmong"/>, a place the walk could not see past among them): after any refusal the line
    /// ends the run with already, said beside it (<see cref="KnownCauses.BesideFailure"/>). As it is where
    /// <paramref name="met"/> holds none, and where a defect of this tool's is among it, as the one reader of several things
    /// met together reads them (<see cref="KnownCauses.MeaningAmong"/>): a defect is never hidden behind a place, so no
    /// refusal among them ends the run - the line read from them is <c>poisoned</c>, each said on it
    /// (<see cref="Verdicts.ForFailure"/>), and the run ends <c>70</c> by it where nothing stopped it - and a line a leg came
    /// to is never kept beside one: its set-ups raise it beside the line's own refusal instead
    /// (<see cref="SetUps.LegSetUps.AroundAsync"/>). A leg's line kept beside a refusal of the run, for an end the leg raised
    /// (<see cref="LegExecutor"/>) and a line it came to (<see cref="SetUps.LegSetUps.AroundAsync"/>) alike, read by the one
    /// rule of a line kept so (<see cref="KnownCauses.RefusalAfterTheLine"/>), which a sweep's units are kept by too.
    /// </summary>
    /// <param name="met">What letting the leg go met, or the end it raised.</param>
    public LegEntry WithRefusalMet(Exception met)
        => this with { EndsTheRun = KnownCauses.RefusalAfterTheLine(EndsTheRun, met) };

    /// <summary>
    /// This line once the leg was let go - its set-ups brought down (<see cref="SetUps.LegSetUps.AroundAsync"/>), its lock
    /// given up (<see cref="RunLockHandle"/>) - and letting it go met <paramref name="met"/>: ending the run once it is
    /// recorded where a refusal of the run is among that (<see cref="WithRefusalMet"/>), and as it is where none is. A defect
    /// of this tool's among it is raised in the line's place, after the refusal of the run the line carried, which would be
    /// dropped with it: the leg's line is then read from them as from a defect its work raised, never a line that hides it.
    /// </summary>
    /// <param name="met">What letting the leg go met.</param>
    public LegEntry AfterLettingGo(Exception met)
    {
        if (KnownCauses.MeaningAmong(met).Defect)
        {
            ExceptionDispatchInfo.Throw(KnownCauses.BesideFailure(EndsTheRun, met));
        }

        return WithRefusalMet(met);
    }

    /// <summary>
    /// What each start of the leg's command on its host said, in order, where the host's DssHarness failed there as a
    /// defect before anything ran and the command was started once more, for each cause not met before -
    /// its check's before this machine took its slot first, then its run's: said on the line whatever the leg then
    /// reached, so a failure the next start did not meet is never hidden (<see cref="Runs.HostRestarts"/>, the one owner of
    /// how it is said). Empty where each was started once.
    /// </summary>
    public IReadOnlyList<string> Retried { get; init; } = [];

    /// <summary>
    /// Each try the leg's work made of an ssh host lost under it - the connection, ssh or the machine, with no report - in
    /// the order they were made: its copy's sync, its holder's sync, its check and its run there, its logs brought back
    /// (<see cref="Hosts.HostOutages"/>). Kept for its line whatever ended the leg (<see cref="LegLedger.Outage"/>); empty
    /// where no host was lost.
    /// </summary>
    public IReadOnlyList<Hosts.HostOutage> Outages { get; init; } = [];

    /// <summary>
    /// Why the machine that placed the leg placed it where it ran, where that is not simply the first host that takes it;
    /// <see langword="null"/> otherwise, and on the line of a host another machine sent it to.
    /// </summary>
    public LegChosen? Chosen { get; init; }

    /// <summary>
    /// Whether its work ran to its end, so the memory it took is what such work takes: it passed, or its tests ended and are what failed - every red one is
    /// known, or, where its runner writes no report, its last lines counted them. One stopped, not built or cut short may have taken less.
    /// </summary>
    internal bool RanToItsEnd
        => Verdict == LegVerdict.Passed
            || (Verdict == LegVerdict.Failed && !CutShort && Red is { } red && (red.Named || (red.Unknown == LegRed.NoReport && TestCount > 0)));

    /// <summary>
    /// Where this machine kept <see cref="Outages"/> as each was made (<see cref="LegRecords.Outages"/>); <see langword="null"/>
    /// where it kept none. This machine's own, as <see cref="Tree"/> is, and never read from a host's answer.
    /// </summary>
    public string? OutagesRecord { get; init; }

    /// <summary>
    /// The tree the leg worked in: its path, and for a copy a sync made, the tree it is a copy of and which reading it
    /// holds. Filled by the run that placed the leg - it made the copy - and never read from a host's answer.
    /// <see langword="null"/> for a leg that was never placed.
    /// </summary>
    public WorkedTree? Tree { get; init; }

    /// <summary>What the harness spent outside the leg's own commands.</summary>
    public TimeSpan Overhead => Duration > CommandTime ? Duration - CommandTime : TimeSpan.Zero;
}

/// <summary>What <c>check-mutations --pending</c> made of one leg's arms.</summary>
/// <param name="Held">How many held a recorded <c>passed</c>, and were left out.</param>
/// <param name="Swept">How many were pending, and swept.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="LedgerDocument"/>) - each member must be there, as every release that wrote one wrote each.</remarks>
public sealed record PendingSweep([property: JsonRequired] int Held, [property: JsonRequired] int Swept);

/// <summary>
/// The tree a leg worked in: its path as its machine spells it, and for a copy a sync made of it, the tree it is a copy
/// of and the reading it holds.
/// </summary>
/// <param name="Path">The tree, as the machine the leg ran on spells it - a host's as the configuration spells it.</param>
public sealed record WorkedTree(string Path)
{
    /// <summary>The tree the copy was made of; <see langword="null"/> for a leg that worked in its tree itself.</summary>
    public string? CopyOf { get; init; }

    /// <summary>
    /// The reading the copy holds, where that is known: this run's, or what a run on what is staged found recorded there;
    /// <see langword="null"/> where neither says.
    /// </summary>
    public Sync.CopyReading? Reading { get; init; }

    /// <summary>Whether <see cref="Reading"/> is what a run on what is staged found there, rather than one its own run made.</summary>
    public bool Staged { get; init; }

    /// <summary>What the leg's line says of the reading it tested, or <see langword="null"/> where none is known.</summary>
    public string? Said => Reading?.Said(Staged);

    /// <summary>
    /// What the leg built of each file of its tree its digest's places name, by the file's path relative to the tree with
    /// forward separators: for a copy, the file as the run's reading of the tree it was made of read it - what the copy was
    /// made from and checked against file by file as it was made, wherever the work then ran; for the tree itself, the file
    /// as the tree held it as the leg's line was made, while the leg - and a step of an orchestrator run that ran it - still
    /// held the tree. A named file it holds nothing of is one nothing proves the leg built as the tree holds it: one its copy
    /// was not given, gone, or unreadable. <see langword="null"/> where nothing was taken: a line with no place in its tree,
    /// a run on what is staged - which made no reading - and a leg a host ran for another machine, whose line that machine
    /// makes. Never written out: it is the placing run's own, read where the run's digests are joined to the tree's graph
    /// (<see cref="Orchestration.Flow.FlowStepLegs"/>).
    /// </summary>
    public IReadOnlyDictionary<string, FileSystem.FileContent>? Built { get; init; }

    /// <summary>
    /// Where the leg builds in the tree, and each file its project declares the build to make; null for a leg that builds
    /// nothing. Never written out: it is said to the agent whose call built the leg (<see cref="Agents.AgentLegCalls.BuiltIn"/>).
    /// </summary>
    public WorkedBuild? Build { get; init; }
}

/// <summary>Where a leg builds, as the machine it ran on spells it.</summary>
/// <param name="Directory">Its build directory.</param>
/// <param name="Outputs">Each file its project declares the build to make there (<see cref="Configuration.ProjectConfig.DeclaredOutputs"/>), whole; empty where it declares none.</param>
public sealed record WorkedBuild(string Directory, IReadOnlyList<string> Outputs);

/// <summary>
/// Collects what each leg did while the run is going on, and hands the whole set to the report at
/// the end.
/// </summary>
/// <remarks>
/// Progress is one line per leg transition, not a stream of child process output: with several legs
/// running at once, interleaved build output says nothing about which leg is where. Legs run in
/// parallel, so every method here is safe to call from any of them.
/// </remarks>
/// <param name="output">Where the lines go.</param>
/// <param name="commandName">The command every line is reported under.</param>
/// <param name="dispatched">
/// Whether this run is a leg another machine dispatched here (<c>--here</c>). That machine says for itself that its
/// legs are starting, where each starts and the verdict each reaches, and relays every line this one says: said here
/// as well, each was said twice. What only this machine can say - each step, and what it waited for - is said still.
/// </param>
/// <param name="watch">Who is told of each leg as its line is recorded; <see langword="null"/> where nobody is.</param>
/// <param name="outageRecords">
/// Where each try a leg's work makes of a host lost under it is kept as it is made (<see cref="Outage"/>); nowhere where
/// none is given.
/// </param>
/// <param name="clock">Times how long a leg waits (<see cref="Wait"/>); the system's where none is given.</param>
public sealed class LegLedger(IHarnessOutput output, string commandName, bool dispatched = false, ILegRunWatch? watch = null, OutageRecords? outageRecords = null, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly List<LegEntry> _entries = [];
    private readonly IHarnessOutput _output = output;
    private readonly string _commandName = commandName;
    private readonly bool _dispatched = dispatched;

    /// <summary>
    /// Which host runs each leg, as its starting line named it: what names the leg's records where another machine ran
    /// it. Said once, where the leg starts, for the machine that says its records is the one that named its host.
    /// </summary>
    private readonly Dictionary<string, HostId> _where = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What each leg did with its set-ups, as it let the last of them go: put on the leg's line as it is recorded, and
    /// said in the run's own where the leg ends with none - stopped, its work never reaching a verdict.
    /// </summary>
    private readonly Dictionary<string, IReadOnlyList<SetUps.SetUpFact>> _setUps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a work item's changes chose of each leg's tests, as it was chosen and before any of them ran: put on the leg's
    /// line as it is recorded, whatever made that line.
    /// </summary>
    private readonly Dictionary<string, Testing.Affected.AffectedLeg> _chosen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each try each leg's work made of a host lost under it, as it was made: put on the leg's line as it is recorded,
    /// whatever made that line - a sync spent ends the leg with a line the executor makes.
    /// </summary>
    private readonly Dictionary<string, List<Hosts.HostOutage>> _outages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RunId> _begunThere = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why each leg was placed where it was, by its name, where that is said (<see cref="Placed"/>).</summary>
    private readonly Dictionary<string, LegChosen> _placed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each leg whose tries of a lost host were kept, and where, in the order the first of each was kept: told on every exit,
    /// whether the leg has a line or not (<see cref="LedgerReport.OutageRecords"/>).
    /// </summary>
    private readonly LegOutageRecords _outageRecords = new();

    /// <summary>Each leg placed and the place it works in, as the run said them before anything synced (<see cref="Copies"/>).</summary>
    private IReadOnlyList<LegCopy> _copies = [];

    /// <summary>
    /// The legs the run's interruption left without a line, in the order they were selected
    /// (<see cref="LeftWithoutALine"/>): none of a run that was not stopped. Kept here, beside the lines, so a run that ended
    /// on a refusal met beside its stop, which answers with no <see cref="LegExecution"/>, says them too.
    /// </summary>
    public IReadOnlyList<string> Unfinished { get; private set; } = [];

    /// <summary>
    /// Whether one leg alone is run, whose verdict the run's closing line follows at once: that line says its verdict, where
    /// it ran and its log, so that it starts, what it waits for and its verdict are shown only to one who watches.
    /// </summary>
    internal bool OneLeg { get; set; }

    /// <summary>The command every line is reported under, so interleaved output stays attributable.</summary>
    public string CommandName => _commandName;

    /// <summary>
    /// Every leg recorded so far, in the order they finished. The table is rendered from the
    /// selection's order instead, so two runs of one gate print their rows the same way round.
    /// </summary>
    public IReadOnlyList<LegEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>
    /// Reports that a leg moved on: started, synced, built, testing, finished. One line, so the
    /// progress of a run with eight legs still fits on a screen.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="message">What it is now doing.</param>
    public void Transition(string leg, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        _output.Publish(new LegProgressed(_commandName, leg, message));
    }

    /// <summary>
    /// A wait of a leg before its work goes on - for a slot, a lock, the memory, its tree's sync - told through what is given
    /// back, whose disposal is its end (<see cref="ToldWait"/>).
    /// </summary>
    /// <param name="leg">The leg.</param>
    public ToldWait Wait(string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        return new ToldWait(_output, _commandName, leg, OneLeg, _clock);
    }

    /// <summary>
    /// Says what is about to run, and where, before any of it starts - unless the machine that dispatched it here says
    /// so itself.
    /// </summary>
    /// <param name="message">What is starting, across which machines.</param>
    public void Announce(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        if (!_dispatched)
        {
            _output.Publish(new LegsAnnounced(_commandName, message));
        }
    }

    /// <summary>Says a leg is starting, and where - unless the machine that dispatched it here says so itself.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="host">The host that runs it, as the placement names it.</param>
    /// <param name="worksIn">
    /// Where this machine's leg works, as its starting line says it (<see cref="LegPlan.WorksIn"/>), or empty for a leg
    /// another machine runs.
    /// </param>
    public void Starting(string leg, HostId host, string worksIn = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(host);

        lock (_gate)
        {
            _where[leg] = host;
        }

        if (!_dispatched)
        {
            _output.Publish(new LegStarting(_commandName, leg, host, worksIn, OneLeg));
        }
    }

    /// <summary>
    /// Keeps what <paramref name="leg"/> did with its set-ups once it let the last go, whatever ended its work: its line
    /// says it as it is recorded, and where it is never recorded, the run's last line does.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="facts">What it did with each.</param>
    public void SetUpsEnded(string leg, IReadOnlyList<SetUps.SetUpFact> facts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(facts);

        lock (_gate)
        {
            _setUps[leg] = facts;
        }
    }

    /// <summary>
    /// Keeps what a work item's changes chose of <paramref name="leg"/>'s tests (<see cref="Testing.Affected.AffectedTests.Units"/>),
    /// as it is chosen and before any of them runs: its line says it as it is recorded, whatever ended its work - an
    /// exception its runner threw after the choice among the ways.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="chosen">What was chosen.</param>
    public void Chose(string leg, Testing.Affected.AffectedLeg chosen)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(chosen);

        lock (_gate)
        {
            _chosen[leg] = chosen;
        }
    }

    /// <summary>Keeps why <paramref name="leg"/> was placed where it runs, for its line, whatever makes that line.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="chosen">Why.</param>
    public void Placed(string leg, LegChosen chosen)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(chosen);

        lock (_gate)
        {
            _placed[leg] = chosen;
        }
    }

    /// <summary>
    /// Keeps a try <paramref name="leg"/>'s work made of a host lost under it, as it is made (<see cref="Hosts.HostOutages"/>):
    /// in the leg's records at once, where the ledger keeps them (<see cref="OutageRecords"/>), and on its line as it is
    /// recorded, after any its own answer carried, whatever made that line.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="outage">The try.</param>
    public void Outage(string leg, Hosts.HostOutage outage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(outage);

        var record = outageRecords?.Keep(leg, outage);
        var first = false;

        lock (_gate)
        {
            if (!_outages.TryGetValue(leg, out var tries))
            {
                _outages[leg] = tries = [];
            }

            tries.Add(outage);

            first = record is not null && _outageRecords.Keep(leg, record);
        }

        // Told once a leg, outside the gate, as each leg's end is: a record kept as the run goes names it from now on.
        if (first)
        {
            watch?.OutagesKept(leg, record!);
        }
    }

    /// <summary>
    /// Keeps that a host began a run of <paramref name="leg"/> under this machine's <paramref name="run"/>: where that host then never
    /// hands back the leg's line, the line made here names the command that asks it how far the run there had come.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="run">This run.</param>
    public void BegunThere(string leg, RunId run)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(run);

        lock (_gate)
        {
            _begunThere[leg] = run;
        }
    }

    /// <summary>Whether the host <paramref name="leg"/> ran on was lost under it and not reached again (<see cref="Hosts.HostOutages.LeftLost"/>).</summary>
    /// <param name="leg">The leg.</param>
    public bool LeftLost(string leg)
    {
        lock (_gate)
        {
            return _outages.GetValueOrDefault(leg) is { } tries && Hosts.HostOutages.LeftLost(tries);
        }
    }

    /// <summary>
    /// Records a leg's verdict, and says it - unless the machine that dispatched it here says so itself. A leg is
    /// recorded exactly once; recording it twice is a defect, because the second entry would give one leg two verdicts
    /// in a table that promises one. What it did with its set-ups (<see cref="SetUpsEnded"/>), what a work item's
    /// changes chose of its tests (<see cref="Chose"/>), and each try its work made of a host lost under it
    /// (<see cref="Outage"/>), go on its line, whatever made that line.
    /// </summary>
    /// <param name="entry">The leg's line.</param>
    /// <exception cref="InvalidOperationException">The leg was already recorded.</exception>
    public void Record(LegEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (_gate)
        {
            if (_entries.Any(existing => string.Equals(existing.Leg, entry.Leg, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Leg '{entry.Leg}' already has a verdict in this run's ledger.");
            }

            // Its work may have ended in an exception, its line made from that by whoever caught it.
            if (entry.SetUps.Count == 0 && _setUps.GetValueOrDefault(entry.Leg) is { Count: > 0 } facts)
            {
                entry = entry with { SetUps = facts };
            }

            if (entry.Affected is null && _chosen.GetValueOrDefault(entry.Leg) is { } chosen)
            {
                entry = entry with { Affected = chosen };
            }

            if (_placed.GetValueOrDefault(entry.Leg) is { } placed)
            {
                entry = entry with { Chosen = placed };
            }

            if (_outages.GetValueOrDefault(entry.Leg) is { Count: > 0 } tries)
            {
                entry = entry with { Outages = [.. entry.Outages, .. tries], OutagesRecord = _outageRecords.Of(entry.Leg) };
            }

            if (entry is { Verdict: LegVerdict.SkippedUnavailable, HostRunId: null } && _begunThere.GetValueOrDefault(entry.Leg) is { } run)
            {
                entry = entry with { Detail = $"{entry.Detail.TrimEnd('.')}; how far its run there had come, '{Hosts.ToolPackage.Command} {Runs.RunStateService.CommandName} {run.Value} --hosts' tells once the host answers" };
            }

            _entries.Add(entry);
        }

        // Its line is kept: whatever of its tree the leg was to read, it has read.
        watch?.Ended(entry);

        // The machine that dispatched the leg here says its verdict as it records it from this one's ledger.
        if (_dispatched)
        {
            return;
        }

        _output.Publish(new LegFinished(_commandName, entry, OneLeg));

        // Where the leg's own records are, said as its verdict is while other legs still run - and in the same words the
        // run's closing lines say it, so the two cannot drift: a reader who follows the line finds the leg's logs, here or
        // on a host.
        if (!OneLeg && entry.Records is { Length: > 0 } records)
        {
            HostId? ranOn;

            lock (_gate)
            {
                ranOn = _where.GetValueOrDefault(entry.Leg);
            }

            // Only one who watches needs it now: the closing lines name it to whoever reads the run once it has ended.
            _output.Publish(new LegProgressed(_commandName, entry.Leg, LegRecords.Said(entry.Leg, ranOn, records, [.. (entry.Logs ?? []).Select(log => Path.GetFileName(log.File))]), WatchedOnly: true));
        }
    }

    /// <summary>
    /// Keeps which of <paramref name="selected"/> have no line, once the legs of a stopped run have all ended: what
    /// <see cref="Unfinished"/> says from then on. Linear in the legs.
    /// </summary>
    /// <param name="selected">The legs the run selected, in order.</param>
    /// <returns>Those with no line.</returns>
    public IReadOnlyList<string> LeftWithoutALine(IEnumerable<string> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);

        lock (_gate)
        {
            var recorded = _entries.Select(entry => entry.Leg).ToHashSet(StringComparer.OrdinalIgnoreCase);

            return Unfinished = [.. selected.Where(leg => !recorded.Contains(leg))];
        }
    }

    /// <summary>
    /// The report for everything recorded, with a phase slower than its siblings marked suspect.
    /// </summary>
    /// <param name="durationWarningFactor">
    /// How many times longer than the same phase on a sibling leg a phase may take before its
    /// timings are marked suspect; zero or less disables the mark.
    /// </param>
    public LedgerReport Build(double durationWarningFactor)
    {
        lock (_gate)
        {
            // A leg that ended with no line - stopped - still did what it did with its set-ups, and one it left running
            // runs on after the run.
            var lineless = _setUps
                .Where(pair => !_entries.Any(entry => string.Equals(entry.Leg, pair.Key, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(pair => pair.Value.Select(fact => (pair.Key, fact)))
                .ToList();

            return LedgerReport.From([.. _entries], durationWarningFactor, lineless, _outageRecords, _copies);
        }
    }

    /// <summary>
    /// Says each leg the run placed and the place it works in - for a leg a host runs, which tree syncs to which of its
    /// copies - each on a line of its own, and keeps them for the run's data (<see cref="LedgerReport.Copies"/>): said once,
    /// before anything syncs, so whoever typed the command reads where its legs will write before they do.
    /// </summary>
    /// <param name="copies">Each leg and its place, in the order the legs were placed.</param>
    public void Copies(IReadOnlyList<LegCopy> copies)
    {
        ArgumentNullException.ThrowIfNull(copies);

        lock (_gate)
        {
            _copies = copies;
        }

        foreach (var copy in copies)
        {
            _output.Info(_commandName, $"{copy.Leg}: {copy.Said}");
        }
    }
}
