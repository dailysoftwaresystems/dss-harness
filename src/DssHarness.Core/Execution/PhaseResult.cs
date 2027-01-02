namespace DssHarness.Core.Execution;

/// <summary>One value a timing pattern pulled out of a phase's output.</summary>
/// <param name="Pattern">The pattern that matched, so a reader knows which measurement this is.</param>
/// <param name="Text">The whole match, exactly as the command printed it.</param>
/// <param name="Value">
/// The first capturing group when the pattern has one, and the whole match otherwise, so a pattern
/// can name the number without the words around it.
/// </param>
public sealed record PhaseTiming(string Pattern, string Text, string Value);

/// <summary>Which bound stopped a phase, where one did.</summary>
public enum PhaseStop
{
    /// <summary>No bound stopped it: the child ran until it exited.</summary>
    None,

    /// <summary>
    /// Its silence bound: the child went <see cref="PhaseResult.StallSeconds"/> without a line on
    /// either stream, or took several times that to start, and was stopped as hung.
    /// </summary>
    Silence,

    /// <summary>The wall-clock bound its request declared: the child ran past it and was stopped.</summary>
    WallClock,

    /// <summary>None of its bounds: whoever asked for the phase asked for its end while it ran (<see cref="PhaseRequest.EndAsked"/>).</summary>
    Asked,
}

/// <summary>
/// What running one phase established. Every field here is evidence: the exit code came from the
/// process itself, the witness from the command's own output, and the duration from the monotonic
/// clock rather than from two readings of a wall clock that may have stepped between them.
/// </summary>
/// <param name="Leg">The leg this phase belongs to.</param>
/// <param name="Phase">The phase's name, which also names its log file.</param>
/// <param name="ExitCode">The code the process reported, read from the process and not through a pipe or a wrapper.</param>
/// <param name="Stopped">
/// Which bound stopped the phase, if one did: its silence bound, when it went
/// <see cref="StallSeconds"/> without a line on either stream and was stopped as hung, or the
/// wall-clock bound its request declared, when it ran past that. A silence bound rather than a time
/// budget is the default: output cadence stays stable even when total duration does not, so an
/// honest run that simply takes longer than someone guessed is never killed - unless the phase
/// itself declared the guess.
/// </param>
/// <param name="StallSeconds">
/// The silence bound the phase ran under, in seconds, or zero where it ran under none - a
/// wall-clock bound of its own may still have been in force, and <see cref="Stopped"/> says which
/// bound, if any, stopped it.
/// </param>
/// <param name="Witnessed">
/// Whether the declared success pattern matched the command's own output, or <see langword="null"/>
/// when the phase declared no pattern, or is asked for no match: a process of a leg's shards whose own reports say that
/// none of its tests ran, beside one whose output did match, and one of a runner whose summary its report takes the place
/// of on its console, held to that report (<see cref="Testing.Shards.ShardedTests"/>,
/// <see cref="Testing.Shards.ITestShardStrategy.PrintsItsSummary"/>). A pattern is never matched against anything the
/// harness wrote.
/// </param>
/// <param name="Duration">The command's own time, from the monotonic clock.</param>
/// <param name="ClockDrift">
/// How far wall-clock time moved from monotonic time across this phase. Reported even when it is
/// within tolerance, because it is the measurement <see cref="ClockStepped"/> is decided from.
/// </param>
/// <param name="ClockStepped">
/// Whether the drift exceeded <c>defaults.clockStepToleranceMilliseconds</c>, meaning the phase
/// spanned a clock step or a host sleep. Its durations are suspect, and so is every file
/// modification time it stamped, which is what an incremental build would otherwise trust.
/// </param>
/// <param name="Timings">
/// The matches of the phase's timing patterns, pattern by pattern, each in the order they appeared: every one, kept in the
/// phase's timing record beside its log and read back from there when asked for (<see cref="PhaseTimings"/>).
/// </param>
/// <param name="LogFile">Where the whole of the child's output was written, for a reader or a regex.</param>
/// <param name="Output">
/// The child's own lines, both streams in the order they came, with any secret the run declared already
/// masked: read back from <see cref="LogFile"/> whenever they are asked for, and never held. Only the
/// child's own: the log also carries the header the harness wrote, and a header that echoes the command
/// line contains the success pattern whenever the command does. Masked as each line was kept rather than
/// by each reader, because what reads this outlives the child — it reaches the ledger's detail, an expected
/// exception's message and the verdict — and a redaction every reader has to remember is one a new reader
/// will not.
/// </param>
public sealed record PhaseResult(
    string Leg,
    string Phase,
    int ExitCode,
    PhaseStop Stopped,
    int StallSeconds,
    bool? Witnessed,
    TimeSpan Duration,
    TimeSpan ClockDrift,
    bool ClockStepped,
    PhaseTimings Timings,
    string LogFile,
    PhaseOutput Output)
{
    /// <summary>
    /// Whether the phase passed: it ran to completion, reported success, and where a pattern was
    /// declared that pattern matched its own output. A zero exit code alone is not proof a command
    /// ran, which was measured three separate ways.
    /// </summary>
    public bool Passed => Stopped == PhaseStop.None && ExitCode == 0 && Witnessed != false && MissingOutputs.Count == 0;

    /// <summary>
    /// The code the phase's program ended with, where it ended on its own; null where a bound stopped it, for the code a
    /// stopped child reports says how it was stopped, never how its program would have ended - as its log's exit line says
    /// <c>(stopped)</c>. What the parsers of its log are told of how it ended (<see cref="Results.PhaseDigest.Of"/>).
    /// </summary>
    public int? ProgramExit => Stopped == PhaseStop.None ? ExitCode : null;

    /// <summary>
    /// Why the phase ended otherwise than on its own, by the bound that stopped it, as its verdict says it: it hung, going
    /// <see cref="StallSeconds"/> without a line, or it ran past its own wall-clock bound; <see langword="null"/> where its
    /// program ended on its own. The one owner of what a stopped phase is said to have met - its verdict's reason, and why
    /// what its tests reported may not be every test it was to run (<see cref="Testing.LegReported.Stopped"/>).
    /// </summary>
    public string? StoppedWhy
        => Stopped switch
        {
            // Named by the bound that stopped it, whichever others were in force: a phase stopped by its own clock with a
            // silence bound beside it was not hung, and is not said to be.
            PhaseStop.Silence => $"{Phase} hung: no output for {StallSeconds}s",
            PhaseStop.WallClock => $"{Phase} passed its own wall-clock bound and was stopped",
            PhaseStop.Asked => $"{Phase} was ended as it was asked to be",
            _ => null,
        };

    /// <summary>
    /// The characters the last lines a phase is shown by may take, each with its ending: a page of a tool's answer
    /// (<see cref="Pages.PageRoom"/>), the one owner of how much one look gives - what a reader is shown first, never what
    /// there is: the whole output is in <see cref="LogFile"/>, read by page.
    /// </summary>
    public static int TailRoom { get; } = Pages.PageRoom.For(Pages.PageRoom.ModelAnswer, []);

    /// <summary>
    /// The last lines the child printed that fit <see cref="TailRoom"/>, on either stream, in the order they came, with
    /// the run's secrets masked as in <see cref="Output"/>: kept as the phase ran, a page of them, so that what a reader is
    /// shown first - where the output ended, which is where a failure says itself - needs no read of the log, and the rest
    /// is in the log, whole.
    /// </summary>
    public IReadOnlyList<string> LastLines { get; init; } = [];

    /// <summary>Which line of the phase's output the last of <see cref="LastLines"/> is (<see cref="LastLinesRing.Ends"/>); 0 where it printed none.</summary>
    public long LastLinesEnd { get; init; }

    /// <summary>
    /// What the phase's end could not reach or end, and why (<see cref="Processes.ProcessResult.Uncontained"/>) - a contained
    /// phase's container, a process of its tree a stop could not end - for what it started may still run, warned as the
    /// phase ends, as it is where the phase's caller stopped it and no result is made; null where its end reached and ended
    /// everything it was to.
    /// </summary>
    public string? Uncontained { get; init; }

    /// <summary>The id of each process the phase's stop could not end (<see cref="Processes.ProcessResult.Unended"/>).</summary>
    public IReadOnlyList<int> Unended { get; init; } = [];

    /// <summary>
    /// The directory the child ran in, which a relative path it printed is read from; <see langword="null"/> where it ran
    /// in the directory this process did.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// <see cref="LastLines"/> where the phase did not pass; empty where it did. What a reader needs first,
    /// before the whole log - this machine's, or another host's once its run brings it back.
    /// </summary>
    public IReadOnlyList<string> Tail => Passed ? [] : LastLines;

    /// <summary>
    /// The <see cref="Tail"/> of the last of <paramref name="phases"/> that did not pass - the one a build
    /// stopped at, or a run's last failure - and none where every one passed.
    /// </summary>
    /// <param name="phases">The phases, in the order they ran.</param>
    public static IReadOnlyList<string> TailOf(IEnumerable<PhaseResult> phases) => LastFailing(phases)?.Tail ?? [];

    /// <summary>Which line of its phase's output the last line <see cref="TailOf"/> takes is; null where every one passed.</summary>
    /// <param name="phases">The phases, in the order they ran.</param>
    public static long? TailEndOf(IEnumerable<PhaseResult> phases) => LastFailing(phases)?.LastLinesEnd;

    /// <summary>
    /// Whether the phase was ended before it ended itself: stopped by a limit of the harness's (<see cref="StoppedWhy"/>), or
    /// ended by a signal, as a shell's code of 128 and the signal's number says, or by a crash, as Windows' negative codes say.
    /// Of tests their runner says more, by the codes it ends with (<see cref="Testing.LegRed.FailsWith"/>).
    /// </summary>
    public bool CutShort => StoppedWhy is not null || ExitCode is < 0 or (> 128 and <= 128 + 64);

    /// <summary>
    /// Whether a phase whose programs are not known from the outside, a build's or a step's, was cut short: as
    /// <see cref="CutShort"/> says, or by the codes a program that gave up ends with whatever it is - 255, and on Windows the 3
    /// its C runtime aborts with.
    /// </summary>
    private bool GaveUp => CutShort || ExitCode == 255 || (ExitCode == 3 && OperatingSystem.IsWindows());

    /// <summary>Whether the phase of a build or of a step <see cref="TailOf"/> takes its lines from was cut short (<see cref="GaveUp"/>); false where every one passed.</summary>
    /// <param name="phases">The phases, in the order they ran.</param>
    public static bool TailCutShort(IEnumerable<PhaseResult> phases) => LastFailing(phases)?.GaveUp ?? false;

    /// <summary>
    /// The name of the phase <see cref="TailOf"/> takes its lines from - the last of <paramref name="phases"/> that did not
    /// pass - and <see langword="null"/> where every one passed.
    /// </summary>
    /// <param name="phases">The phases, in the order they ran.</param>
    public static string? TailPhaseOf(IEnumerable<PhaseResult> phases) => LastFailing(phases)?.Phase;

    /// <summary>
    /// The last of <paramref name="phases"/> that did not pass - the one a build stopped at, or a run's last failure, whose
    /// tail and digest a leg's line carries - or <see langword="null"/> where every one passed.
    /// </summary>
    /// <param name="phases">The phases, in the order they ran.</param>
    public static PhaseResult? LastFailing(IEnumerable<PhaseResult> phases)
    {
        ArgumentNullException.ThrowIfNull(phases);

        return phases.LastOrDefault(phase => !phase.Passed);
    }

    /// <summary>
    /// What this phase declared it would produce and did not, or empty when it produced everything
    /// it named.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="Witnessed"/> so the verdict can say which witness failed. A pattern
    /// that never matched and a file that was never written are both "exited zero having done
    /// nothing", and a reader who is told only the first goes looking in the output.
    /// </remarks>
    public IReadOnlyList<string> MissingOutputs { get; init; } = [];

    /// <summary>
    /// The verdict this phase gives its leg, with the sentence the ledger shows for it. A phase that
    /// exited zero with no match is <c>unwitnessed</c> rather than passed, and a hung phase is
    /// reported as failed and says what it was doing: neither is a defect in the harness.
    /// </summary>
    public ReachedVerdict Verdict()
    {
        if (StoppedWhy is { } stopped)
        {
            return ReachedVerdict.Of(LegVerdict.Failed, stopped);
        }

        if (ExitCode != 0)
        {
            return ReachedVerdict.Of(LegVerdict.Failed, $"{Phase} exited {ExitCode}{(Unstarted() is { } why ? $"; {why}" : string.Empty)}");
        }

        if (MissingOutputs.Count > 0)
        {
            // Exited zero having written nothing it said it would. A step that declares an output
            // is a step that can prove it did its work, and this is that proof failing rather than
            // a program failing: the distinction is what an exit code alone can never make.
            return ReachedVerdict.Of(
                LegVerdict.Unwitnessed,
                $"{Phase} exited 0 without producing {string.Join(", ", MissingOutputs)}");
        }

        return Witnessed == false
            ? ReachedVerdict.Of(LegVerdict.Unwitnessed, $"{Phase} exited 0 and its success pattern never matched its output")
            : ReachedVerdict.Of(LegVerdict.Passed, string.Empty);
    }

    /// <summary>The mechanism of the isolation the phase ran inside; null where it ran inside none.</summary>
    public Processes.IIsolationMechanism? Inside { get; init; }

    /// <summary>What the mechanism says kept a program of the phase's from starting; null where nothing did, or its log cannot be read back, which its failure says elsewhere.</summary>
    private string? Unstarted()
    {
        try
        {
            return Inside?.Unstarted(ExitCode, Output.Lines());
        }
        catch (PhaseOutputUnreadException)
        {
            return null;
        }
    }
}
