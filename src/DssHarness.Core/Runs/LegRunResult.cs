using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>
/// What a run of legs reached: every line of its ledger, the code its caller exits with and the line it ends on, and
/// where its records are - the answer of a command that runs legs, in the terms its caller answers in.
/// </summary>
/// <param name="Command">The command the run reports under.</param>
/// <param name="Run">
/// The run, begun before anything could refuse it; <see langword="null"/> for a command that keeps no runs - clean, which
/// writes nothing on a machine before it has removed what it came to remove.
/// </param>
/// <param name="RunDirectory">Where the run keeps its records, once it has a directory; <see langword="null"/> before.</param>
/// <param name="Report">The ledger, every leg's line in it.</param>
/// <param name="ExitCode">The code its caller exits with.</param>
/// <param name="Message">The line its caller ends on.</param>
/// <param name="Cancelled">Whether the run was interrupted before it finished.</param>
/// <param name="Unfinished">
/// The legs a stop of the run left without a verdict, by name (<see cref="LegLedger.Unfinished"/>), a refusal met beside that
/// stop or not; empty of a run nothing stopped, which ends once each leg has a line or has ended it.
/// </param>
/// <param name="Details">What the table form says beneath the line.</param>
/// <param name="Stopped">Whether something other than the run's legs ended it, which its document says.</param>
/// <param name="MutationRecord">
/// The directory this run's verdicts of its mutation arms are recorded in, where it records them;
/// <see langword="null"/> for a command that records none.
/// </param>
public sealed record LegRunResult(
    string Command,
    RunId? Run,
    string? RunDirectory,
    LedgerReport Report,
    int ExitCode,
    string Message,
    bool Cancelled,
    IReadOnlyList<string> Unfinished,
    IReadOnlyList<string> Details,
    bool Stopped = false,
    string? MutationRecord = null)
{
    /// <summary>
    /// Why the run ended as it did, where its exit code and its lines cannot say: <see cref="OutcomeCause.LockHeld"/>
    /// where its code is <see cref="HarnessExit.Refused"/> because a lock another run holds refused its legs and nothing
    /// else went wrong - every leg of its ledger that did not pass <see cref="LegVerdict.RefusedLocked"/>, as
    /// <see cref="LedgerReport.CauseGiven"/> reads it - which a caller that can try again waits out;
    /// <see cref="OutcomeCause.None"/> otherwise, a run where a leg failed beside one a lock refused and a run whose
    /// logs another run owns (<see cref="LegExit.LogHeld"/>) among them, which is pointed elsewhere and never retried.
    /// </summary>
    public OutcomeCause Cause { get; init; }

    /// <summary>
    /// The line the text form of a run of one leg ends on, in place of <see cref="Message"/> (<see cref="LedgerReport.Closing"/>);
    /// <see langword="null"/> for every other run, whose text ends on <see cref="Message"/>. A document holds
    /// <see cref="Message"/> whichever it is.
    /// </summary>
    public string? Closing { get; init; }

    /// <summary>
    /// The run as its own record tells it, where a stop left legs of it without a line (<see cref="Unfinished"/>): how far
    /// each had come by then, which is said beneath the ledger and never on a line of it - no leg it is of was judged;
    /// <see langword="null"/> where none was left, or it could not be read.
    /// </summary>
    public RunState? AsLeft { get; init; }

    /// <summary>
    /// The end raised that ended the run where something other than its legs raised it (<see cref="Stopped"/>) - a refusal
    /// of the whole run, or a stop raised beside what was met on its way out - as it was raised: its code and its words are
    /// the run's (<see cref="ExitCode"/>, <see cref="Message"/>), and what it carries beside them - a place the walk could
    /// not see past, what a stop left, what was met beside a stop - is read off it by whoever composes the run into an
    /// answer of its own (a step of an orchestrator's, through <c>FlowStepResult.Refused</c>), never off its words, which
    /// an end that replaces the answer - a stop's drain, a time limit - does not say. Null where the run ended otherwise -
    /// a leg's defect among it: a poisoned line decides a run nothing stopped, the refusal said beside its ledger's summary.
    /// </summary>
    public HarnessException? EndedBy { get; init; }

    /// <summary>
    /// What a run of legs comes to where its legs raised an end of the whole run (<see cref="LegExecutor"/>), each leg's
    /// line kept beside it: the one answer for every command that runs legs, a build, a test, a sweep and a clean alike. The
    /// ledger is said first, then the end, in its own code and words - a leg that had finished, or a directory already
    /// removed, is so whatever ended the rest - and what a leg with no line left running is said too. But where a leg's line
    /// is a defect (<see cref="LegVerdict.Poisoned"/>) and the end is no stop (<see cref="KnownCauses.Stopped"/>), the run
    /// ends as its ledger does, 70, its summary first and the refusal said beside it (<see cref="KnownCauses.Then"/>), and
    /// no refusal is what ended it (<see cref="EndedBy"/>): a defect is never hidden behind another leg's refusal. The end
    /// alone says whether the run was stopped, for the executor raises the stop first wherever a leg could have seen it.
    /// </summary>
    /// <param name="command">The command the run reports under.</param>
    /// <param name="run">The run; <see langword="null"/> for a command that keeps none.</param>
    /// <param name="runDirectory">Where the run keeps its records; <see langword="null"/> for a command that keeps none.</param>
    /// <param name="ledger">Every leg's line, as its work left it.</param>
    /// <param name="durationWarningFactor">How many times longer than its siblings a phase may take (<see cref="LegLedger.Build"/>).</param>
    /// <param name="end">The end the legs raised, kept as it was raised.</param>
    /// <param name="beneath">What the table form says beneath the ledger, of the report made of it.</param>
    /// <param name="mutationRecord">The directory the run's verdicts of its arms are recorded in, where it records them.</param>
    public static LegRunResult OfAnEnd(
        string command,
        RunId? run,
        string? runDirectory,
        LegLedger ledger,
        double durationWarningFactor,
        HarnessException end,
        Func<LedgerReport, IEnumerable<string>> beneath,
        string? mutationRecord = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(end);
        ArgumentNullException.ThrowIfNull(beneath);

        var reached = ledger.Build(durationWarningFactor);
        var defect = reached.Verdict == LegVerdict.Poisoned && !KnownCauses.Stopped(end);
        var (code, said) = defect
            ? (reached.ExitCodeGiven(cancelled: false, unfinished: []), KnownCauses.Then(reached.Summarize(cancelled: false, unfinished: []), end.Message))
            : (end.ExitCode, end.Message);

        return Ended(command, run, runDirectory, reached, code, said, ledger.Unfinished, [.. reached.Render(), .. beneath(reached)], mutationRecord) with
        {
            EndedBy = defect ? null : end,
        };
    }

    /// <summary>
    /// What a run of legs comes to where something ended it before its ledger alone decided it - an end its legs raised
    /// (<see cref="OfAnEnd"/>), or one met before any leg began: the ledger so far, in <paramref name="exitCode"/> and
    /// <paramref name="message"/>, cancelled where that is a stop's code, and said beneath the table with what a leg with no
    /// line left running (<see cref="LedgerReport.LeftRunningSaid"/>). The one maker of a stopped result, for every command
    /// that runs legs, a build, a test, a sweep and a clean alike.
    /// </summary>
    /// <param name="command">The command the run reports under.</param>
    /// <param name="run">The run; <see langword="null"/> for a command that keeps none.</param>
    /// <param name="runDirectory">Where the run keeps its records, once it has a directory; <see langword="null"/> before, and for a command that keeps none.</param>
    /// <param name="reached">The ledger so far.</param>
    /// <param name="exitCode">What the process exits with.</param>
    /// <param name="message">The line it ends on.</param>
    /// <param name="unfinished">The legs it left without a verdict.</param>
    /// <param name="details">What the table form says beneath the line, before what was left running.</param>
    /// <param name="mutationRecord">The directory the run's verdicts of its arms are recorded in, where it records them.</param>
    internal static LegRunResult Ended(
        string command,
        RunId? run,
        string? runDirectory,
        LedgerReport reached,
        int exitCode,
        string message,
        IReadOnlyList<string> unfinished,
        IEnumerable<string> details,
        string? mutationRecord = null)
        => new(
            command,
            run,
            runDirectory,
            reached,
            exitCode,
            message,
            Cancelled: exitCode == HarnessExit.Cancelled,
            unfinished,
            [.. details, .. reached.LeftRunningSaid],
            Stopped: true,
            mutationRecord);

    /// <summary>
    /// The answer a command gives of this run: asked for data, the ledger is the whole of standard output whatever
    /// ended the run; as text, a table of what reached a verdict and the line it ends on.
    /// </summary>
    /// <param name="json">Whether the ledger was asked for as data.</param>
    /// <param name="shown">
    /// How the document's reader is told a path or a line of the harness's own: the session's own output's
    /// <see cref="Output.IHarnessOutput.Shown"/>, so a host answering another machine writes its home as <c>~</c> in the
    /// ledger that machine reads, as in every line it writes.
    /// </param>
    /// <returns>The command's outcome.</returns>
    public CommandOutcome ToOutcome(bool json, Func<string, string> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);

        var answer = json
            ? new CommandOutcome(ExitCode, Message)
            {
                Data = [ToDocument(shown)],

                // The document is the whole answer; one more line would be one more thing for a reader to strip.
                Quiet = true,
                Cause = Cause,
            }
            : new CommandOutcome(ExitCode, Closing ?? Message, Details) { Cause = Cause };

        // A place the walk could not see past that ended the run is carried on by the answer, never left in its words alone.
        return EndedBy is { } raised ? KnownCauses.Carrying(answer, raised) : answer;
    }

    /// <summary>
    /// The ledger as data, as <c>--json</c> gives it whatever ended the run: what a command answers asked for data, and
    /// what a step of an orchestrator run keeps of its legs.
    /// </summary>
    /// <param name="shown">How the document's reader is told a path or a line of the harness's own, as <see cref="ToOutcome"/> says.</param>
    /// <param name="attempt">The attempt of a workflow's step the run is of, which its ledger names; <see langword="null"/> of every other run.</param>
    public string ToDocument(Func<string, string> shown, int? attempt = null)
    {
        ArgumentNullException.ThrowIfNull(shown);

        var left = AsLeft is { } run ? RunStateReports.LegsLeft(run, shown) : null;

        return Stopped
            ? Report.ToJson(
                ExitCode,
                Message,
                RunDirectory,
                shown,
                Run,
                MutationRecord,
                Unfinished,
                EndedBy is { } ended && KnownCauses.Stopped(ended) ? KnownCauses.RefusalAmong(ended) : null,
                attempt,
                left,
                EndedBy is { } raised ? EndMends.Of(raised) : null)
            : Report.ToJson(Cancelled, Unfinished, RunDirectory, shown, Run, MutationRecord, attempt, left);
    }
}
