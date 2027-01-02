using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The closed vocabulary a leg's result is reported in. Every declared leg reaches exactly one of
/// these, and nothing else: a report whose words are invented per command cannot be compared across
/// commands, and a leg with no word for what happened to it silently vanishes from the table.
/// </summary>
public enum LegVerdict
{
    /// <summary>Ran to completion, succeeded, and its success pattern matched.</summary>
    Passed,

    /// <summary>
    /// Ran to completion and reported failure. The code is broken. Of a mutation arm: its build failed at a step that
    /// is no object depending on its site - a link, another object - or named no step that failed. Never a copy of a leg's
    /// tree that could not be made for a cause no command failed for - git could not answer in the tree or make the copy a
    /// repository, a link or something of the other kind in the way, the copy not holding what was read - which is refused, a
    /// refusal of the run
    /// (<see cref="Sync.SyncRefusals.Unmade"/>, <see cref="HarnessExit.Refused"/>): a leg's failure is its wrapped command's alone.
    /// </summary>
    Failed,

    /// <summary>
    /// Exited zero, but its success pattern never matched its own output. Measured three ways: a
    /// suite that printed <c>failed=0</c> while exiting 2, an exit code read after a pipe, and a
    /// test command that exited zero having run no tests at all. Or its tests passed and prove nothing
    /// of its build: <c>dotnet test</c> ran another, or not all of it, or they ran without building
    /// and nothing proves that the build there is given as one now would be, and has the same tests.
    /// Of a mutation arm: its build, or its paired control's, passed with an object that depends on a
    /// site not rebuilt.
    /// </summary>
    Unwitnessed,

    /// <summary>
    /// Files the tests read changed while they ran, so some tests saw the old files and some the
    /// new. Measured: eight failures, all passing seconds later on the unchanged tree. For a leg on
    /// another machine, also: a file its copy needed changed, or was removed, after the run read
    /// the tree as it began and before the file was carried there - or went while the tree was
    /// being read - so the copy could not be made the tree the run began with, and nothing of the
    /// leg ran.
    /// </summary>
    InputsMoved,

    /// <summary>
    /// Whether those files held still could not be established. Never reported as passed: an
    /// unreadable snapshot is not evidence that nothing moved. Where they could not be watched at
    /// all, none of the work is run: it ends here before its first phase. So too a leg on a copy of its tree where a file
    /// of the tree, or of the copy, is there and could not be read as the copy was to be made - another program held it,
    /// this account may not read it, the system ended the call - or where the copy could not be written, here or at a host -
    /// its root, its marker, a piece of its history, a file, a piece of one, one put in place from its pieces, or the removal
    /// of a file, an emptied directory, a file's pieces or an earlier pack, for another program's hold on what was there, a
    /// full disk or the system's refusal: nothing says the tree moved, and none of the leg ran. Nor is anything decided on
    /// a phase's output that could not be read back whole from its log, nor on a child whose output could be read no more as
    /// it ran - the system ended a read of it - which was stopped there, what it wrote no result. Of a mutation arm: ninja's log could
    /// not be read around its build, so nothing witnessed what it rebuilt; or the report its run wrote
    /// could not be read from its file, so nothing says which cases failed.
    /// </summary>
    Unmeasured,

    /// <summary>Another process used the leg's build directory while it ran.</summary>
    Contended,

    /// <summary>
    /// Filtered out by <c>--legs</c>. Not a failure: nobody asked for it. Of a mutation arm: left out of
    /// the leg by <c>--arms</c> or by its S row - and of a leg whose sweep drives no arm. Of a leg's tests given a work
    /// item's ask: its changes chose none of them, or none its runner runs.
    /// </summary>
    SkippedNotSelected,

    /// <summary>
    /// No host can take the leg, its host or its tree could not be reached, whether a program it
    /// starts is there - or whether a copy of a declared tool is at least its minVersion - could not be
    /// established, or git could not answer in its tree. A warning: a
    /// switched-off machine is normal. Of a sweep: no worker fits the room left or the path limit, and
    /// every arm of the leg is skipped with it.
    /// </summary>
    SkippedUnavailable,

    /// <summary>
    /// A required tool is not installed, or no copy of a declared one a leg would start is at least the
    /// minVersion it is declared with. A warning, and named: executables are resolved, and held to their
    /// minimum versions, before a leg starts so this is never a failure halfway through a build.
    /// </summary>
    SkippedToolMissing,

    /// <summary>Another run holds the lock for this leg, so nothing ran.</summary>
    RefusedLocked,

    /// <summary>
    /// A heavy leg waited as long as its machine allows for a heavy-leg slot, or holding one for the memory in use to
    /// fall below the machine's limit, or for room for its build beside what the other admitted legs claim, and nothing
    /// of it ran. Never a failure of the code: the machine could not take it. Of a sweep: a unit of it - a worker, an
    /// arm, a build or run of one - waited so, and each arm the sweep had left once its machine refused one. Or a heavy
    /// program of a leg - a phase of its build, its tests whole, a runner's step, a set-up's up command - waited so for one of
    /// its machine's process slots (<see cref="ProcessSlotRefusedException"/>), and never started.
    /// </summary>
    NotAdmitted,

    /// <summary>
    /// Another live run owns this run's log path. Distinct from <see cref="RefusedLocked"/> because
    /// the remedies differ: one waits for the other run, the other points this run elsewhere.
    /// </summary>
    LogHeld,

    /// <summary>
    /// The harness could not produce a verdict. Deliberately distinct from <see cref="Failed"/>:
    /// "your code is broken" and "the harness broke" call for different responses. Of a mutation arm:
    /// a site could not be put back as it was, or a failure nobody named ended its driving.
    /// </summary>
    Poisoned,

    /// <summary>
    /// The harness could not carry the leg on this machine, for a failure of a file it met itself - a full disk, a denied path, a
    /// pipe that closed, the system's abort of a call - or its own memory that ran out, that ended the leg's work: nothing says the code is broken, and the harness
    /// broke nowhere. Deliberately distinct from <see cref="Failed"/>, which is the wrapped command's, and from
    /// <see cref="Poisoned"/>, a defect of this tool's: free or allow what its line names, then run again. A run it decides
    /// exits as a command such a failure ends does (<see cref="HarnessExit.FileFailed"/>). Of a mutation arm, a worker or a
    /// binary's control: its driving, its making, or its build and run ended so.
    /// </summary>
    FileFailed,

    /// <summary>
    /// Its work was begun or due, and was stopped before it reached a verdict of its own. Something stopped its build
    /// from outside before it finished: ninja, which says why whenever it ends a build itself, said nothing of why, or
    /// said it was interrupted; or a filesystem a heavy leg's build fills had less free than its machine keeps
    /// (<see cref="RoomFloor"/>). Or its clean was ended by a refusal of the run once something of it had gone, which its line
    /// says. Or a mutation arm was not driven to a verdict: its sweep was stopped, or ended by a
    /// refusal of the run, while it was driven or before; its own build, or its paired control's, was stopped from
    /// outside; no worker was left to run it; or the unmutated run of its test binary did not pass, leaving nothing to
    /// judge its own run against. Says
    /// nothing about the code: distinct from <see cref="Failed"/>, which running again repeats, where running again
    /// finishes this one. Not a failure, and not a pass: a run whose legs include one, and nothing failed, is
    /// incomplete.
    /// </summary>
    Stopped,

    /// <summary>
    /// A mutation arm's declaration did not hold: a site or a cited text is not there, or a site is spelt otherwise than
    /// the tree spells it or is no file the sweep's reading of the tree holds; the text it mutates is not in its site exactly once, or is replaced by itself; its target or
    /// its runner is not built, or no object they build depends on a site; its mutation reddened other cases than it
    /// declares, ran another number of cases, left a neighbour declared green unrun or skipped, or left out its diagnostic; a
    /// mutation declared to redden a test does not compile; or one declared to stop the build built, or its paired
    /// control did not. The registry's words, or the code the arm guards, are wrong - distinct from
    /// <see cref="Survived"/>, where the declaration held and the tests did not fail.
    /// </summary>
    Violated,

    /// <summary>
    /// A mutation arm's mutation built and ran, and no case reddened: the tests that guard the mutated code never
    /// failed, so they prove nothing about it. The finding mutation testing exists to make.
    /// </summary>
    Survived,

    /// <summary>
    /// A mutation arm's run failed, and nothing ties the failure to a case: the runner wrote no report, or one that
    /// is no JUnit report, or exited failing with a report naming no failing case - a crash after it was written, a leak
    /// checker at exit - or ran past its bound, or printed nothing for as long as a phase may, and was stopped. Something
    /// failed, and nothing says which case did.
    /// </summary>
    Unattributed,
}

/// <summary>Everything the report and the exit code need to know about one verdict.</summary>
/// <param name="Verdict">The verdict.</param>
/// <param name="Display">Its name as the ledger and docs/architecture.md spell it.</param>
/// <param name="IsFailure">Whether it makes the run red.</param>
/// <param name="Rank">
/// How fundamental it is; the smaller number wins when legs disagree. A leg whose inputs moved is
/// not reported as failed even if its tests failed, because what failed was a tree that never existed.
/// </param>
/// <param name="ExitCode">The process exit code a run reports when this verdict decides it.</param>
public sealed record VerdictInfo(LegVerdict Verdict, string Display, bool IsFailure, int Rank, int ExitCode)
{
    /// <summary>
    /// Whether only a sweep of mutation arms reaches it - what an arm's judge alone decides - so that no build, test or
    /// run ever exits with its code, that code is free to mean something else of theirs, and no refusal carrying it is
    /// read as it (<see cref="Verdicts.ForRefusal"/>).
    /// </summary>
    public bool OfASweep { get; init; }
}

/// <summary>What a removal of several copies ends in, as the one rule of it gives it (<see cref="Verdicts.OfARemoval"/>).</summary>
/// <param name="Verdict">What became of the copies: passed where nothing keeps what they were removed from.</param>
/// <param name="ExitCode">The code a command that removes them ends in where they keep it; null where the verdict is passed.</param>
/// <param name="KeptAt">Where among the copies left is the one that keeps it; null where none does - nothing was left, or the interruption alone ranks first.</param>
public sealed record RemovalEnd(LegVerdict Verdict, int? ExitCode, int? KeptAt);

/// <summary>
/// What a build that ended <see cref="LegVerdict.Unwitnessed"/> lacks: a closed set, for whoever acts on it. The first two
/// are the configuration's to put right, which no change of the code does.
/// </summary>
public enum BuildLacks
{
    /// <summary>Its project declares no <c>buildOutputs</c>, and nothing else told what the build makes.</summary>
    Undeclared,

    /// <summary>CMake identified no compiler for a language its toolchain's <c>compilerId</c> names.</summary>
    Compiler,

    /// <summary>A file the build was to make is not there.</summary>
    Missing,
}

/// <summary>How <see cref="BuildLacks"/> is written on a leg's line: <c>undeclared</c>, <c>compiler</c>, <c>missing</c>.</summary>
public static class BuildLack
{
    /// <summary>The word of <paramref name="lacks"/>.</summary>
    /// <param name="lacks">What the build lacks.</param>
    public static string Word(BuildLacks lacks) => lacks switch
    {
        BuildLacks.Undeclared => "undeclared",
        BuildLacks.Compiler => "compiler",
        BuildLacks.Missing => "missing",
        _ => throw new ArgumentOutOfRangeException(nameof(lacks), lacks, "nothing a build lacks"),
    };

    /// <summary>What <paramref name="word"/> says; null where it is none of the words, as a later release may write one.</summary>
    /// <param name="word">The word a line holds.</param>
    public static BuildLacks? Read(string? word)
        => Enum.GetValues<BuildLacks>().Cast<BuildLacks?>().FirstOrDefault(lacks => string.Equals(Word(lacks!.Value), word, StringComparison.Ordinal));
}

/// <summary>
/// A verdict together with the sentence that explains it, produced so that a leg which reached no
/// verdict cannot be dropped: there is no way to build one of these without saying what happened.
/// </summary>
/// <param name="Verdict">The verdict the leg reached.</param>
/// <param name="Detail">What produced it, as the ledger's DETAIL column shows it.</param>
public sealed record ReachedVerdict(LegVerdict Verdict, string Detail)
{
    /// <summary>A leg that reached <paramref name="verdict"/>.</summary>
    /// <param name="verdict">The verdict.</param>
    /// <param name="detail">What produced it.</param>
    public static ReachedVerdict Of(LegVerdict verdict, string detail = "") => new(verdict, detail);

    /// <summary>
    /// Every item <see cref="Detail"/> stands for, whole and in order, where it stands for a list - the inputs that moved,
    /// or that could not be measured: the sentence names as many as fit its line and says the rest are here, which the
    /// leg's line keeps whole in the ledger and its <c>--json</c> (<see cref="LegEntry.Named"/>). Empty where it names no
    /// list.
    /// </summary>
    public IReadOnlyList<string> Named { get; init; } = [];

    /// <summary>What an <see cref="LegVerdict.Unwitnessed"/> build lacks, where that is the configuration's to say or a file the build owed; null for every other verdict.</summary>
    public BuildLacks? Lacks { get; init; }

    /// <summary>Who can mend it, where the verdict does not tell, or tells it otherwise (<see cref="EndMends"/>); null where the verdict does.</summary>
    public EndMend? Mend { get; init; }

    /// <summary>Whether nothing of it ran for a copy a path in which would be too long for its machine, which no time and no other run frees: a sweep none of whose workers can be made.</summary>
    public bool PathTooLong { get; init; }

    /// <summary>The first of <paramref name="reached"/> whose verdict is the worst of them (<see cref="Verdicts.Worst"/>): the one its whole is named by.</summary>
    /// <param name="reached">What was reached, at least one, in the order a tie is settled by.</param>
    /// <exception cref="ArgumentException"><paramref name="reached"/> is empty.</exception>
    public static ReachedVerdict WorstOf(IReadOnlyList<ReachedVerdict> reached)
    {
        ArgumentNullException.ThrowIfNull(reached);

        if (reached.Count == 0)
        {
            throw new ArgumentException("A span of work that decided nothing has no verdict to reach.", nameof(reached));
        }

        var worst = Verdicts.Worst(reached.Select(candidate => candidate.Verdict));

        return reached.First(candidate => candidate.Verdict == worst);
    }

    /// <summary>
    /// <paramref name="verdict"/> when the leg reached one, and <see cref="LegVerdict.Poisoned"/>
    /// naming the leg when it did not. A leg that finishes with no verdict is a defect in the
    /// harness itself, and it fails the run rather than silently vanishing from the report.
    /// </summary>
    /// <param name="verdict">The verdict the leg reached, if it reached one.</param>
    /// <param name="leg">The leg's name, so the poisoned entry says which one it was.</param>
    /// <param name="detail">What produced the verdict, when there is one.</param>
    public static ReachedVerdict OrPoisoned(LegVerdict? verdict, string leg, string? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        return verdict is { } reached
            ? new ReachedVerdict(reached, detail ?? string.Empty)
            : new ReachedVerdict(
                LegVerdict.Poisoned,
                $"leg '{leg}' finished without reaching a verdict; this is a defect in the harness");
    }
}

/// <summary>
/// The facts about each verdict, in one place: what it is called, whether it is a failure, how it
/// ranks against the others, and what a run exits with when it decides the run.
/// </summary>
/// <remarks>
/// Kept here rather than spread over the commands that report verdicts, because three commands
/// reporting the same verdict under three spellings, or with three exit codes, is exactly what a
/// closed vocabulary exists to prevent.
/// </remarks>
public static class Verdicts
{
    private static readonly IReadOnlyDictionary<LegVerdict, VerdictInfo> Table = new Dictionary<LegVerdict, VerdictInfo>
    {
        // Ranks 0-12 are the failures, in the order docs/architecture.md gives for disagreeing legs, each
        // deciding the exit code of a run it is the worst verdict of; unmeasured shares inputs-moved's. The
        // harness that broke, then the harness that could not do its work here for a file it met, come first:
        // neither says anything of the code, and the remedy of each is the harness's or the machine's. A
        // finding about the code outranks the absence of evidence: failed, and the three a mutation arm
        // reaches, come before unwitnessed. Every failure outranks everything that is none, and every verdict
        // a leg reaches without one of its own - a stopped build and the two skips, whose code is incomplete -
        // outranks a pass, so the worst verdict of a run is a failure wherever one failed, and one of those
        // wherever it is incomplete: a run with an unavailable leg summarises as that, never as an unqualified
        // success. A leg nobody asked for outranks nothing at all.
        [LegVerdict.Poisoned] = new(LegVerdict.Poisoned, "poisoned", true, 0, HarnessExit.InternalError),
        [LegVerdict.FileFailed] = new(LegVerdict.FileFailed, "file-failed", true, 1, HarnessExit.FileFailed),
        [LegVerdict.Unmeasured] = new(LegVerdict.Unmeasured, "unmeasured", true, 2, LegExit.InputsMoved),
        [LegVerdict.InputsMoved] = new(LegVerdict.InputsMoved, "inputs-moved", true, 3, LegExit.InputsMoved),
        [LegVerdict.Contended] = new(LegVerdict.Contended, "contended", true, 4, LegExit.Contended),
        [LegVerdict.LogHeld] = new(LegVerdict.LogHeld, "log-held", true, 5, LegExit.LogHeld),
        [LegVerdict.RefusedLocked] = new(LegVerdict.RefusedLocked, "refused-locked", true, 6, HarnessExit.Refused),
        [LegVerdict.NotAdmitted] = new(LegVerdict.NotAdmitted, "not-admitted", true, 7, LegExit.NotAdmitted),
        [LegVerdict.Failed] = new(LegVerdict.Failed, "failed", true, 8, HarnessExit.CommandFailed),
        [LegVerdict.Violated] = new(LegVerdict.Violated, "violated", true, 9, LegExit.Violated) { OfASweep = true },
        [LegVerdict.Survived] = new(LegVerdict.Survived, "survived", true, 10, LegExit.Survived) { OfASweep = true },
        [LegVerdict.Unattributed] = new(LegVerdict.Unattributed, "unattributed", true, 11, LegExit.Unattributed) { OfASweep = true },
        [LegVerdict.Unwitnessed] = new(LegVerdict.Unwitnessed, "unwitnessed", true, 12, LegExit.Unwitnessed),

        // Above the skips, since its leg's work was begun or due and was stopped, where theirs never began.
        [LegVerdict.Stopped] = new(LegVerdict.Stopped, "stopped", false, 13, HarnessExit.Incomplete),
        [LegVerdict.SkippedUnavailable] = new(LegVerdict.SkippedUnavailable, "skipped-unavailable", false, 14, HarnessExit.Incomplete),
        [LegVerdict.SkippedToolMissing] = new(LegVerdict.SkippedToolMissing, "skipped-tool-missing", false, 15, HarnessExit.Incomplete),
        [LegVerdict.Passed] = new(LegVerdict.Passed, "passed", false, 16, HarnessExit.Success),
        [LegVerdict.SkippedNotSelected] = new(LegVerdict.SkippedNotSelected, "skipped-not-selected", false, 17, HarnessExit.Success),
    };

    /// <summary>Every verdict, most fundamental first.</summary>
    public static IReadOnlyList<VerdictInfo> All { get; } = [.. Table.Values.OrderBy(info => info.Rank)];

    /// <summary>
    /// The ends named by their type alone, each with the verdict it comes to: a heavy program given no process slot in the
    /// time its machine's rule allows <c>not-admitted</c> (<see cref="ProcessSlotRefusedException"/>); what a phase printed
    /// not read back from its log, inputs that could not be watched and a child whose output could be read no more
    /// <c>unmeasured</c> (<see cref="PhaseOutputUnreadException"/>, <see cref="InputsUnwatchedException"/>,
    /// <see cref="ChildOutputUnreadException"/>). The one table of them, for the verdict a leg's or a sweep's unit's end comes
    /// to (<see cref="ForFailure"/>) and for what one means, alone or beside another end (<see cref="KnownCauses.Meaning"/>,
    /// <see cref="KnownCauses.UnplacedCode"/>): never a defect, in the code its verdict ends a run in - so the two never
    /// read one end apart, and one met beside a place is never read as a defect of this tool's.
    /// </summary>
    internal static IReadOnlyList<(Type End, LegVerdict Verdict)> ByTheirType { get; } =
    [
        (typeof(ProcessSlotRefusedException), LegVerdict.NotAdmitted),
        (typeof(PhaseOutputUnreadException), LegVerdict.Unmeasured),
        (typeof(InputsUnwatchedException), LegVerdict.Unmeasured),
        (typeof(ChildOutputUnreadException), LegVerdict.Unmeasured),
    ];

    /// <summary>
    /// The verdict <paramref name="end"/> comes to by its type alone (<see cref="ByTheirType"/>); <see langword="null"/>
    /// where its type names none.
    /// </summary>
    /// <param name="end">An end, as it was raised.</param>
    internal static LegVerdict? OfItsType(Exception end)
        => ByTheirType.Where(named => named.End.IsInstanceOfType(end)).Select(named => (LegVerdict?)named.Verdict).FirstOrDefault();

    /// <summary>Everything known about <paramref name="verdict"/>.</summary>
    /// <param name="verdict">The verdict.</param>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a declared verdict.</exception>
    public static VerdictInfo Describe(LegVerdict verdict)
        => Table.TryGetValue(verdict, out var info)
            ? info
            : throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "Not a declared verdict.");

    /// <summary>The verdict's name as the ledger prints it and docs/architecture.md spells it.</summary>
    /// <param name="verdict">The verdict.</param>
    public static string Display(LegVerdict verdict) => Describe(verdict).Display;

    /// <summary>
    /// Whether the verdict makes the run red. <c>skipped-unavailable</c> and
    /// <c>skipped-tool-missing</c> are warnings rather than failures; a command asked for such a leg
    /// by name decides for itself what that means, as <c>legs</c> does.
    /// </summary>
    /// <param name="verdict">The verdict.</param>
    public static bool IsFailure(LegVerdict verdict) => Describe(verdict).IsFailure;

    /// <summary>
    /// Whether the leg was asked to run and did no work: no host could run it, or a tool it needs
    /// is missing.
    /// </summary>
    /// <remarks>
    /// Neither a failure nor a pass, and the run's summary needs all three: a leg that was asked
    /// for and could not run proves nothing about the code, so counting it as passed reports
    /// evidence nobody gathered. <c>skipped-not-selected</c> is deliberately not one of these —
    /// nobody asked for that leg, so its absence is an answer rather than a gap in one, and counting
    /// it would make every run narrowed by <c>--legs</c> report as incomplete. Listed by verdict
    /// rather than by a flag on the table, because these are exactly the verdicts a leg reaches
    /// after being asked to run and not running, and a new verdict should have to say which it is.
    /// </remarks>
    /// <param name="verdict">The verdict.</param>
    public static bool IsSkip(LegVerdict verdict) => verdict
        is LegVerdict.SkippedUnavailable
        or LegVerdict.SkippedToolMissing;

    /// <summary>
    /// Whether the leg reached no verdict of its own: it did no work (<see cref="IsSkip"/>), or something stopped its
    /// work from outside before it finished. A run whose legs include one, and nothing failed, is incomplete - read from
    /// the code the table gives the verdict, and read alike by the run's exit code and by the legs its summary names, so
    /// the two cannot disagree about which they are.
    /// </summary>
    /// <param name="verdict">The verdict.</param>
    public static bool ReachedNone(LegVerdict verdict) => Describe(verdict) is { IsFailure: false, ExitCode: HarnessExit.Incomplete };

    /// <summary>How fundamental the verdict is; the smaller number decides when legs disagree.</summary>
    /// <param name="verdict">The verdict.</param>
    public static int Rank(LegVerdict verdict) => Describe(verdict).Rank;

    /// <summary>The exit code a run reports when <paramref name="verdict"/> decides it.</summary>
    /// <param name="verdict">The verdict.</param>
    public static int ExitCodeFor(LegVerdict verdict) => Describe(verdict).ExitCode;

    /// <summary>
    /// The code a ledger line carries beside <paramref name="verdict"/>: <paramref name="code"/>, the code the verdict was
    /// reached in, where the verdict alone does not say it; <see langword="null"/> where there is none, the verdict is
    /// passed, the code is success, or it is the verdict's own (<see cref="ExitCodeFor"/>). The one rule of a line's code,
    /// for the line that writes it in its <c>--json</c> (<see cref="LedgerLine.ExitCode"/>) and the reader that refuses a
    /// line carrying one this rule would not write (<see cref="LedgerDocumentLeg.CodeProblem"/>), so a host never writes a
    /// line the machine that dispatched its leg refuses.
    /// </summary>
    /// <param name="verdict">The line's verdict.</param>
    /// <param name="code">The code it was reached in, as its entry holds it (<see cref="LegEntry.ExitCode"/>).</param>
    public static int? CodeCarried(LegVerdict verdict, int? code)
        => code is { } carried && verdict != LegVerdict.Passed && carried != HarnessExit.Success && carried != ExitCodeFor(verdict) ? carried : null;

    /// <summary>
    /// The verdict a display name belongs to, or <see langword="null"/> when nothing is spelled that
    /// way.
    /// </summary>
    /// <param name="display">The name as a ledger writes it, such as <c>inputs-moved</c>.</param>
    /// <remarks>
    /// Read back from the same table that writes it, so a ledger this build produced is one this
    /// build can read — which is what lets a host report its leg's verdict to the machine that asked
    /// for it. A name this build does not know is not guessed at: the caller decides what an
    /// unreadable answer means, and every caller here treats it as no verdict at all.
    /// </remarks>
    public static LegVerdict? Parse(string? display)
        => display is null
            ? null
            : All
                .Where(info => string.Equals(info.Display, display, StringComparison.Ordinal))
                .Select(info => (LegVerdict?)info.Verdict)
                .FirstOrDefault();

    /// <summary>
    /// The verdict that decides a run over <paramref name="verdicts"/>: the most fundamental one
    /// present. An empty sequence is <see cref="LegVerdict.Passed"/>, because no leg failed; a run
    /// that selected no leg at all is refused where the legs are selected, not scored here.
    /// </summary>
    /// <param name="verdicts">Every selected leg's verdict.</param>
    public static LegVerdict Worst(IEnumerable<LegVerdict> verdicts)
    {
        ArgumentNullException.ThrowIfNull(verdicts);

        LegVerdict? worst = null;
        var rank = int.MaxValue;

        foreach (var verdict in verdicts)
        {
            var candidate = Rank(verdict);

            if (candidate < rank)
            {
                worst = verdict;
                rank = candidate;
            }
        }

        return worst ?? LegVerdict.Passed;
    }

    /// <summary>
    /// What a removal of several copies ends in: the one rule of which copy it left sets it, for every removal that leaves
    /// copies - a tree's mutation workers and leg copies (<see cref="Sync.WorkersRemoval"/>), a worktree's copies on hosts
    /// (<see cref="Worktrees.HostCopyRemoval"/>), each copy left carrying the verdict and the code set where what left it is
    /// known (<see cref="Sync.WorkerLeft.Verdict"/>, <see cref="Worktrees.CopyLeft"/>). The verdict is the one the verdicts rank first (<see cref="Worst"/>) among
    /// each copy left's and, where the removal was interrupted before each had been dealt with, stopped; of the copies of
    /// that kind, the one with the highest code keeps it - the first in the order given where two carry it - and its code is
    /// the removal's, but a stop's: a removal stopped, by its interruption or by a copy a stop left part way (130), ends in
    /// the stopped verdict's code (<see cref="ExitCodeFor"/>, <see cref="HarnessExit.Incomplete"/>) as every stop a command
    /// carries does - a deletion stopped part way - never in 130, which says the command itself was interrupted and which
    /// such a command says by its own word. Where the interruption alone is of that kind, no copy keeps it. Passed, with no
    /// code and no copy, where nothing was left and nothing stopped it.
    /// </summary>
    /// <param name="left">Each copy left, its verdict and its code, in the order met.</param>
    /// <param name="interrupted">Whether the removal was interrupted before each copy had been dealt with.</param>
    /// <remarks>Linear in the copies left: the verdicts ranked once, the copies read once more.</remarks>
    public static RemovalEnd OfARemoval(IReadOnlyList<(LegVerdict Verdict, int ExitCode)> left, bool interrupted)
    {
        ArgumentNullException.ThrowIfNull(left);

        var verdict = Worst([.. left.Select(copy => copy.Verdict), interrupted ? LegVerdict.Stopped : LegVerdict.Passed]);

        if (verdict == LegVerdict.Passed)
        {
            return new RemovalEnd(verdict, null, null);
        }

        int? kept = null;

        for (var at = 0; at < left.Count; at++)
        {
            if (left[at].Verdict == verdict && (kept is not { } before || left[at].ExitCode > left[before].ExitCode))
            {
                kept = at;
            }
        }

        var code = verdict == LegVerdict.Stopped || kept is not { } keeps ? ExitCodeFor(verdict) : left[keeps].ExitCode;

        return new RemovalEnd(verdict, code, kept);
    }

    /// <summary>
    /// The verdict a copy, or a family of copies, left not removed with <paramref name="exitCode"/> comes to - the one map of
    /// such a code, for every removal that leaves copies (<see cref="OfARemoval"/>): a mutation worker or a leg copy left so
    /// (<see cref="Sync.WorkerLeft.Verdict"/>), a family that could not be looked for, a copy on a host a refusal left or
    /// whose marker could not be read (<see cref="Worktrees.CopyLeft"/>), a host whose copies could not be dealt with at
    /// all. A stop - <see cref="HarnessExit.Cancelled"/>, or the stopped verdict's code (<see cref="HarnessExit.Incomplete"/>),
    /// a removal stopped part way - stopped, never a defect; a refusal (<see cref="HarnessExit.RefusesTheRun"/>) - a marker that
    /// does not hold what the harness writes, a tree that cannot be told gone, a lock or a record that does not read -
    /// failed, which waiting never ends; any other the verdict a refusal carrying it gives (<see cref="ForRefusal"/>): a file
    /// the harness met file-failed (16), a program it ran failed (20), a host it could not reach skipped-unavailable (15), a
    /// defect's code or one nobody gave a meaning poisoned. A copy a run or a sweep holds is never read from a code: it is
    /// typed held where that is met, refused-locked, which ends by waiting.
    /// </summary>
    /// <param name="exitCode">The code the copy, or the family, was left with.</param>
    public static LegVerdict OfACopyLeft(int exitCode) => exitCode switch
    {
        HarnessExit.Cancelled or HarnessExit.Incomplete => LegVerdict.Stopped,
        _ when HarnessExit.RefusesTheRun(exitCode) => LegVerdict.Failed,
        _ => ForRefusal(exitCode),
    };

    /// <summary>
    /// The verdict work that ended in <paramref name="exception"/> comes to - a leg's, or a unit's of a sweep - where the
    /// exception neither stopped it nor refuses the run: the verdict a refusal names; <c>not-admitted</c> where a heavy
    /// program of it was given no process slot in the time its machine's rule allows, and never started
    /// (<see cref="ProcessSlotRefusedException"/>); <c>unmeasured</c> where what a
    /// phase printed could not be read back from its log, since nothing is decided on what is left of one, where
    /// its inputs could not be watched, so that none of it was run, where a file a sync was to read for its copy could
    /// not be, or the copy could not be written, so that none of it was either (<see cref="HarnessException.Unmeasured"/>),
    /// where a question the harness asked git for itself had no answer, or the system had no room to start a program
    /// (<see cref="Unanswered"/>) - whatever code either ends a command in, neither says the work is wrong -
    /// and where what a child of it wrote could be read no more as it ran, so it was stopped
    /// (<see cref="ChildOutputUnreadException"/>) - each of those named by its type read from the one table the one reading
    /// of what an end means reads too (<see cref="ByTheirType"/>, <see cref="KnownCauses.Meaning"/>), so none is a defect
    /// alone or beside another end; the verdict the code it means gives (<see cref="ForRefusal"/>), in its words, where it is
    /// a refusal, a failure of a file or memory that ran out, read by the one reading of what an end means (<see cref="KnownCauses.Meaning"/>) -
    /// a bare full disk, denied path or closed pipe the work met is the file failure it means a command ends in
    /// (<see cref="HarnessExit.FileFailed"/>), so <c>file-failed</c> in its own words, as the same failure said in that code
    /// is - never <c>failed</c>, which is the wrapped command's, nor a defect: what a leg's line says of an end and the code a
    /// command it ended exits with come from one reading;
    /// and <c>failed</c> where its cause is one this build
    /// can name. <see langword="null"/> where nobody named it, which is <c>poisoned</c>, said by whoever caught it in
    /// the words <see cref="Unnamed"/> gives, after its own. An end kept beside what was met on the way out of the work (<see cref="KnownCauses.KeptBeside"/>) comes
    /// to what that end comes to alone, read by its own type - never by the type the two were raised together as - what was
    /// met said after its words in its own (<see cref="KnownCauses.Words"/>): a full disk in the disk's words, never as a
    /// defect's; but where a defect of this tool's is among them, the end's or what was met beside it, they come to none, as
    /// the one reader of several things met together reads them (<see cref="KnownCauses.MeaningAmong"/>): a defect is never
    /// hidden behind the verdict, the refusal or the place it was met beside, so the work is <c>poisoned</c>, each said
    /// (<see cref="Unnamed"/>), asked once of the whole, never again of each end it keeps. An end said in other words (<see cref="KnownCauses.InOtherWords"/>) is the refusal it was
    /// said as, its code the end's own - but where the end it says is a file a sync could not read, or one named by its type
    /// (<see cref="ByTheirType"/>), read back to it through the words (<see cref="KnownCauses.FirstEnd"/>): <c>unmeasured</c>
    /// or <c>not-admitted</c> however many starts of the host were said on it, never the <c>inputs-moved</c> whose code
    /// unmeasured shares - the arms that read each, by itself or said otherwise. The other end whose type names another verdict than its code, a program that
    /// would not start, never reaches a leg so, for a host whose own transport would not start is raised as the host
    /// unreached before its starts are said on it (<see cref="Runs.HostRestarts.On(Exception)"/>).
    /// </summary>
    /// <param name="exception">What the work raised.</param>
    public static ReachedVerdict? ForFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return KnownCauses.KeptBeside(exception) is not null && KnownCauses.MeaningAmong(exception).Defect ? null
            : Named(exception) is { } named ? named with { Mend = EndMends.Of(exception) }
            : null;
    }

    /// <summary>
    /// What <paramref name="exception"/> comes to where no defect is among it (<see cref="ForFailure"/>): each end it keeps
    /// read so in turn, by its own type.
    /// </summary>
    private static ReachedVerdict? Named(Exception exception)
    {
        return exception switch
        {
            _ when KnownCauses.KeptBeside(exception) is { } kept => Named(kept.End) is { } alone
                ? alone with { Detail = KnownCauses.Then(alone.Detail, KnownCauses.Words(kept.Met)) }
                : null,
            _ when KnownCauses.FirstEnd(exception) is HarnessException { Unmeasured: true } => ReachedVerdict.Of(LegVerdict.Unmeasured, exception.Message),
            _ when Unanswered.Is(KnownCauses.FirstEnd(exception)) => ReachedVerdict.Of(LegVerdict.Unmeasured, exception.Message),
            _ when OfItsType(KnownCauses.FirstEnd(exception)) is { } named => ReachedVerdict.Of(named, exception.Message),
            _ when (KnownCauses.Answerable(exception) || KnownCauses.FileFailure(exception) || KnownCauses.OutOfMemory(exception)) && KnownCauses.Meaning(exception) is var meaning
                => ReachedVerdict.Of(ForRefusal(meaning.ExitCode), meaning.Message),
            _ when KnownCauses.Names(exception) => ReachedVerdict.Of(LegVerdict.Failed, exception.Message),
            _ => null,
        };
    }

    /// <summary>
    /// What work that ended in <paramref name="exception"/> is said in where nobody named it (<see cref="ForFailure"/> gives
    /// it no verdict, so it is <c>poisoned</c>): its type, then its words. An end kept beside what was met on the way out of
    /// the work (<see cref="KnownCauses.KeptBeside"/>) is said as that end alone - by its own type and in its own words, each
    /// end it keeps in turn read so - what was met said after them, never as the type the two were raised together as. The
    /// one reading of a failure nobody named, a leg's line (<see cref="LegExecutor"/>) and a unit's of a sweep alike, as
    /// <see cref="ForFailure"/> is of one a cause names.
    /// </summary>
    /// <param name="exception">What the work raised.</param>
    public static string Unnamed(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return KnownCauses.KeptBeside(exception) is { } kept
            ? KnownCauses.Then(Unnamed(kept.End), KnownCauses.Words(kept.Met))
            : $"{exception.GetType().Name}: {exception.Message}";
    }

    /// <summary>
    /// The verdict a refusal carrying <paramref name="exitCode"/> gives the leg it stopped. A leg
    /// that refuses is still a leg with a verdict: reported as poisoned, a host that is merely
    /// switched off would read as a defect in the tool. The one reading of the verdict a code gives: a failure of a file the
    /// harness met itself, in its own code (<see cref="HarnessExit.FileFailed"/>) - said so, or a bare one read by what it
    /// means (<see cref="ForFailure"/>, through <see cref="KnownCauses.Meaning"/>) - is <c>file-failed</c>, whose code is that
    /// code, so the leg's line and the run it decides say what a command such a failure ends says: the harness could not
    /// carry the leg, never <c>failed</c>, which is the wrapped command's (<see cref="HarnessExit.CommandFailed"/>) alone,
    /// nor a defect. A host's DssHarness that ended so with nothing of its own to say of the work is the machine's failure
    /// there, raised unmeasured (<see cref="LegExit.UnmeasuredAtAHost"/>), which <see cref="ForFailure"/> reads before this.
    /// </summary>
    /// <remarks>
    /// Never one only a sweep reaches (<see cref="VerdictInfo.OfASweep"/>): those are what an arm's judge alone decides,
    /// and a refusal may carry any code - what a program a host ran exited with, among them - so one carrying such a
    /// verdict's code names nothing a judge decided, and is poisoned as any other code nobody gave a meaning is.
    /// </remarks>
    /// <param name="exitCode">The code the refusal carried, as <see cref="HarnessException.ExitCode"/> reports it.</param>
    public static LegVerdict ForRefusal(int exitCode) => exitCode switch
    {
        HarnessExit.ToolMissing => LegVerdict.SkippedToolMissing,
        HarnessExit.HostUnavailable => LegVerdict.SkippedUnavailable,
        HarnessExit.FileFailed => LegVerdict.FileFailed,
        _ when HarnessExit.Failed(exitCode) => LegVerdict.Failed,
        LegExit.InputsMoved => LegVerdict.InputsMoved,
        LegExit.Contended => LegVerdict.Contended,
        LegExit.Unwitnessed => LegVerdict.Unwitnessed,
        LegExit.LogHeld => LegVerdict.LogHeld,
        LegExit.NotAdmitted => LegVerdict.NotAdmitted,
        _ => LegVerdict.Poisoned,
    };
}
