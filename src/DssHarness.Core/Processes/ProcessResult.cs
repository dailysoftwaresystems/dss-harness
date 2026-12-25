namespace DssHarness.Core.Processes;

/// <summary>What of a beat, or of the further lines, a child's held-open input did not take while the child was still running.</summary>
/// <param name="Why">Why the first that could not be written could not, in the system's words.</param>
/// <param name="Ended">
/// Whether the child stopped taking its input and went on: nothing more was written to it, and whatever counts on the beat
/// at the child's far end hears no more of this process. <see langword="false"/> where the system aborted or denied single
/// writes alone: those lines were lost, and the next ones went on.
/// </param>
public sealed record BeatLoss(string Why, bool Ended);

/// <summary>Outcome of a child process.</summary>
/// <param name="ExitCode">Process exit code. Meaningless when <paramref name="TimedOut"/> is set.</param>
/// <param name="StandardOutput">
/// Captured stdout: all of it, or its end where the request kept it as a <see cref="StreamKept.Tail"/>.
/// </param>
/// <param name="StandardError">
/// Captured stderr: all of it, or its end where the request kept it as a <see cref="StreamKept.Tail"/>.
/// </param>
/// <param name="Duration">Wall clock time the process ran for.</param>
/// <param name="TimedOut">Whether the process was killed for exceeding its budget.</param>
public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    TimeSpan Duration,
    bool TimedOut)
{
    /// <summary>
    /// What an earlier call said on standard error where this result is of that call made again, having run nothing - an ssh
    /// call to a pinned address that took no connection, then made without the pin; empty where none was. For a reader shown
    /// all that was said (<see cref="SaidOnError"/>), and never any evidence of how this result's own call ended, which
    /// <see cref="StandardError"/> alone holds.
    /// </summary>
    public string EarlierError { get; init; } = string.Empty;

    /// <summary>All that was said on standard error for the one thing asked: <see cref="EarlierError"/>, then <see cref="StandardError"/>.</summary>
    public string SaidOnError => EarlierError + StandardError;

    /// <summary>
    /// That the beat, or a further line, could not be written on the child's held-open input while the child was still
    /// running, and whether any more was, or <see langword="null"/> where each was written.
    /// </summary>
    public BeatLoss? BeatLost { get; init; }

    /// <summary>
    /// What the child's end could not reach or end, and why, or <see langword="null"/> where it reached and ended
    /// everything it was to: what a contained child's container could not reach when it was ended - at the child's own
    /// end or at a stop - a session ended on Linux or macOS without the process table it is read from ending the child's
    /// group and nothing outside it; and what of the child's tree a stop could not end - a process running as another
    /// user, or one whose own security refuses this process its end - each passed over, every other ended. Data of the
    /// run, said once by the caller that owns the operation's output (<see cref="UnreachedSaying"/>).
    /// </summary>
    public string? Uncontained { get; init; }

    /// <summary>
    /// The id of each process of the child's tree a stop could not end, of those <see cref="Uncontained"/> names, for whoever
    /// is to know whether one still runs; empty where there is none, and where what was not reached has no id to name.
    /// </summary>
    public IReadOnlyList<int> Unended { get; init; } = [];

    /// <summary>
    /// The id of the process the runner started for the request - the program itself, or, for a contained, bound or
    /// isolated child, <c>contain-exec</c>, which runs it - or <see langword="null"/> where the runner names none: what a
    /// caller that started a program to read the machine's processes knows it by among them
    /// (<see cref="Platform.ProcessTableReading.Reader"/>).
    /// </summary>
    public int? ProcessId { get; init; }

    /// <summary>The file stdout was written whole to, as the request named it (<see cref="ProcessRequest.OutputLog"/>).</summary>
    public string? OutputLog { get; init; }

    /// <summary>The file stderr was written whole to, as the request named it (<see cref="ProcessRequest.ErrorLog"/>).</summary>
    public string? ErrorLog { get; init; }

    /// <summary>
    /// Where a process the child left running holds its output once the child has ended - a server its build started,
    /// kept for the next phase by design - what that says: every character the child wrote was read, and what the process
    /// it left writes from then on is its own, never the child's, and is not read; <see langword="null"/> where the output
    /// ended with the child. Never a process a stop or a container's end ended: each is waited for until it has gone before
    /// the output's end is looked for (<see cref="EndedProcesses"/>). Where the end could not reach or end a process it was
    /// to (<see cref="Uncontained"/>), it says the holder is that process or one the child left running, never that the
    /// child left it.
    /// </summary>
    public string? OutputHeld { get; init; }

    /// <summary>True only when the process ran to completion and reported success.</summary>
    public bool Succeeded => !TimedOut && ExitCode == 0;

    /// <summary>stdout with surrounding whitespace removed, for single line probes.</summary>
    public string TrimmedOutput => StandardOutput.Trim();

    /// <summary>
    /// What a program that never ran is reported as, <paramref name="why"/> on its standard error: so a caller reads
    /// a start that failed as it reads a run that did.
    /// </summary>
    /// <param name="why">Why it never ran.</param>
    public static ProcessResult NotRun(string why) => new(-1, string.Empty, why, TimeSpan.Zero, TimedOut: false);
}
