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
    /// The last lines the leg's last phase that did not pass printed, on either stream in the order they
    /// came, secrets masked: what a reader who cannot open its log needs first. Empty for a leg that passed,
    /// and for one whose every phase passed, whatever else decided its verdict.
    /// </summary>
    public IReadOnlyList<string> LogTail { get; init; } = [];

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
    /// says that the files lack added; of a leg a host ran, the host's own, as its ledger carried it. The typed diagnostics and test failures, folded and held to the
    /// digest's bounds, with the counts of each over the whole output and the first error in the order the tool met it;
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
    /// arms a sweep had judged: this line is recorded, and then the refusal ends the run, as one raised from a leg's work
    /// does. <see langword="null"/> on every line a ledger holds, and nothing a ledger writes: the refusal is the run's.
    /// </summary>
    public Results.HarnessException? EndsTheRun { get; init; }

    /// <summary>
    /// What each start of the leg's command on its host said, in order, where the host's DssHarness failed there as a
    /// defect before anything ran and the command was started once more, for each cause not met before -
    /// its check's before this machine took its slot first, then its run's: said on the line whatever the leg then
    /// reached, so a failure the next start did not meet is never hidden (<see cref="Runs.HostRestarts"/>, the one owner of
    /// how it is said). Empty where each was started once.
    /// </summary>
    public IReadOnlyList<string> Retried { get; init; } = [];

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
public sealed record PendingSweep(int Held, int Swept);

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
}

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
public sealed class LegLedger(IHarnessOutput output, string commandName, bool dispatched = false, ILegRunWatch? watch = null)
{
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
            _output.Publish(new LegStarting(_commandName, leg, host, worksIn));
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

    /// <summary>
    /// Records a leg's verdict, and says it - unless the machine that dispatched it here says so itself. A leg is
    /// recorded exactly once; recording it twice is a defect, because the second entry would give one leg two verdicts
    /// in a table that promises one. What it did with its set-ups (<see cref="SetUpsEnded"/>), and what a work item's
    /// changes chose of its tests (<see cref="Chose"/>), go on its line, whatever made that line.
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

            _entries.Add(entry);
        }

        // Its line is kept: whatever of its tree the leg was to read, it has read.
        watch?.Ended(entry);

        // The machine that dispatched the leg here says its verdict as it records it from this one's ledger.
        if (_dispatched)
        {
            return;
        }

        _output.Publish(new LegFinished(_commandName, entry));

        // Where the leg's own records are, said as its verdict is - and in the same words the run's closing lines say
        // it, so the two cannot drift: a reader who follows the line finds the leg's logs, here or on a host.
        if (entry.Records is { Length: > 0 } records)
        {
            HostId? ranOn;

            lock (_gate)
            {
                ranOn = _where.GetValueOrDefault(entry.Leg);
            }

            Transition(entry.Leg, LegRecords.Said(entry.Leg, ranOn, records, [.. (entry.Logs ?? []).Select(log => Path.GetFileName(log.File))]));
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

            return LedgerReport.From([.. _entries], durationWarningFactor, lineless);
        }
    }
}
