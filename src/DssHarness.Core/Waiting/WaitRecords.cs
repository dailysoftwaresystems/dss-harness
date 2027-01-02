using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Waiting;

/// <summary>What a wait is told as, how long the user lets it last, and the clock it is measured on.</summary>
/// <param name="Subject">
/// What is waited for, as a line names it after <c>waits for</c>: <c>the run's lock</c>, <c>vcvarsall to end</c>.
/// </param>
/// <param name="Tell">Told where the wait stands, each time in the one form <see cref="WaitTold.Line"/> gives.</param>
/// <param name="Bound">
/// The bound the user configured - a step's <c>timeoutMinutes</c>, <c>stallSeconds</c>, a budget's minutes - or
/// <see langword="null"/> where none was, and the wait then lasts as long as what it waits for. Never a number of the
/// code's own: a slow thing is waited for, and only the person says how long is too long.
/// </param>
/// <param name="Clock">Measures the wait and times its pauses.</param>
public sealed record WaitWatch(string Subject, Action<WaitTold> Tell, TimeSpan? Bound, TimeProvider Clock)
{
    /// <summary>
    /// Whether what is waited for is held on this machine - a record's lock another process holds - rather than a work that
    /// takes its time: such a wait ends in moments where all is well, so it is first told after <see cref="Waits.SaidSoon"/>.
    /// </summary>
    public bool Held { get; init; }
}

/// <summary>Where a wait stands as it is told: what it waits for, how long it has, who holds it, and what it has to add.</summary>
/// <param name="Subject">What is waited for (<see cref="WaitWatch.Subject"/>).</param>
/// <param name="Waited">How long the wait has lasted so far.</param>
/// <param name="Holder">Who holds what is waited for, as a line names it; <see langword="null"/> where no holder is named.</param>
/// <param name="Progress">
/// What the wait has to add - why it waits and when it tries again, or what became of the holder;
/// <see langword="null"/> where it has nothing to add.
/// </param>
public sealed record WaitTold(string Subject, TimeSpan Waited, string? Holder, string? Progress)
{
    /// <summary>
    /// The one sentence every wait is told in, lowercase and without a full stop, as a progress line that its command
    /// names is: <c>waits for the run's lock, held by pid 4242 (dssharness run)</c> as the wait begins, and
    /// <c>has waited 5m00s for vcvarsall to end</c> once it has lasted, the time as the ledger's table says it. The holder
    /// follows after a comma and the progress after a colon, where there are any:
    /// <c>has waited 2s for the forge's checks: it answered 503; tries again in 4s</c>. A wait said as no time - none, or
    /// under the half second a line rounds to <c>0s</c> - is said as beginning, since <c>has waited 0s</c> says nothing.
    /// A method, not a property, so a record's printing of its members never prints it.
    /// </summary>
    public string Line()
    {
        if (Did is { } did)
        {
            return $"{did} {Subject}: {Progress}";
        }

        var said = LedgerReport.FormatDuration(Waited);
        var lead = said is "" or "0s" ? "waits for" : $"has waited {said} for";
        var held = Holder is null ? string.Empty : $", held by {Holder}";
        var progress = Progress is null ? string.Empty : $": {Progress}";

        return $"{lead} {Subject}{held}{progress}";
    }

    /// <summary>
    /// What was done, as the line names it, where this tells something done once (<see cref="Removed"/>, <see cref="Left"/>)
    /// rather than a wait; <see langword="null"/> for a wait.
    /// </summary>
    private string? Did { get; init; }

    /// <summary>
    /// <paramref name="subject"/>, which stood in a wait's way and held nothing - a claim its maker left behind - removed
    /// before any wait for it, told once in its own form: <c>removes the claim '...' on '...': it was left by pid 300, which
    /// has ended</c> (<see cref="Line"/>). Never told as a wait, nor as another program's hold: nothing was waited on.
    /// </summary>
    /// <param name="subject">What was removed, as the line names it after <c>removes</c>.</param>
    /// <param name="why">Why it held nothing, as the line says it after a colon.</param>
    public static WaitTold Removed(string subject, string why) => new(subject, TimeSpan.Zero, null, why) { Did = "removes" };

    /// <summary>
    /// <paramref name="subject"/>, found where a file of this process's own was to be removed and not that file, left as it
    /// stands, told once: <c>leaves the file at '...': it is not the one this process made there: it names ...</c> (<see cref="Line"/>).
    /// </summary>
    /// <param name="subject">What was left, as the line names it after <c>leaves</c>.</param>
    /// <param name="why">Why it was left, as the line says it after a colon.</param>
    public static WaitTold Left(string subject, string why) => new(subject, TimeSpan.Zero, null, why) { Did = "leaves" };

    /// <summary>
    /// That this machine's locks are held without the file that goes with each on Linux and macOS
    /// (<see cref="Platform.MachineWideMutex"/>), told once, with why and what it leaves open.
    /// </summary>
    /// <param name="why">What keeps the files from being held.</param>
    public static WaitTold Alone(string why)
        => new(
            "each machine-wide lock by the system's named mutex alone, with no file of it below the account's home",
            TimeSpan.Zero,
            null,
            $"{why.TrimEnd('.')}; a process of this account started with another {(OperatingSystem.IsMacOS() ? "TMPDIR" : "XDG_RUNTIME_DIR")} may hold the same lock beside it")
        { Did = "holds" };
}

/// <summary>Where a work a wait watches for silence stands (<see cref="Waits.WhileMovingAsync"/>): when it last moved, and what it has to add.</summary>
/// <param name="At">When it last moved - a byte read, a line written - as a timestamp of the watch's clock.</param>
/// <param name="Progress">Where it stands, as a line says it after a colon; <see langword="null"/> where it has nothing to add.</param>
public readonly record struct WaitMoved(long At, string? Progress);

/// <summary>Who holds what a wait waits for: its process, what tells that process from a later one, and its name.</summary>
/// <param name="ProcessId">The holder's process id, as its record gives it.</param>
/// <param name="Stamp">
/// What tells that process from a later one given its id (<see cref="IProcessIdentity.Current"/>), as its record gives it;
/// <see langword="null"/> where the record has none.
/// </param>
/// <param name="Name">The holder as a line names it: <c>pid 4242 (dssharness run)</c>.</param>
public sealed record WaitHolder(int ProcessId, string? Stamp, string Name)
{
    /// <summary>
    /// Whether the look that found the holder is all that tells of it, so nothing is asked whether it lives: it holds for as
    /// long as each look finds it. False for a process, which may end holding what it held.
    /// </summary>
    public bool AsLooked { get; private init; }

    /// <summary>
    /// The program that holds a file a look had to read (<see cref="FileHeld"/>), whose process Windows does not say: told
    /// from any other holder by the file.
    /// </summary>
    /// <param name="held">The file.</param>
    public static WaitHolder OfAFile(FileHeld held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return new(0, held.Path, held.Holder) { AsLooked = true };
    }
}

/// <summary>How a wait ended, what it gave, and how long it lasted.</summary>
/// <typeparam name="T">What the wait gives.</typeparam>
/// <param name="Kind">How it ended.</param>
/// <param name="Value">
/// What it gave where it ended <see cref="WaitEndKind.Done"/>: the work's answer, or, for a wait on a holder, whether the
/// holder was found ended (<see cref="Waits.WhileHeldAsync"/>). The type's default where it ended otherwise.
/// </param>
/// <param name="Waited">How long it lasted.</param>
public sealed record WaitEnd<T>(WaitEndKind Kind, T? Value, TimeSpan Waited)
{
    /// <summary>
    /// What the work a stop ended - the user's bound's or the caller's - said it left made on its way out
    /// (<see cref="StoppedLeavingException.PartsOf"/>); <see langword="null"/> where it left nothing made, or ended otherwise.
    /// </summary>
    public string? Left { get; init; }

    /// <summary>
    /// What the work a stop ended said it left undone, as it waited to make it (<see cref="StoppedLeavingException.Undone"/>);
    /// <see langword="null"/> where it left nothing undone, or ended otherwise.
    /// </summary>
    public string? Undone { get; init; }

    /// <summary>
    /// Everything the work said it left, undone then made, as one clause; <see langword="null"/> where it said nothing.
    /// Who answers the wait's end in words of its own says it after them (<see cref="StoppedLeavingException.Told(string, string?)"/>).
    /// </summary>
    public string? Said => StoppedLeavingException.Joined(Undone, Left);

    /// <summary>
    /// The stop a wait that <paramref name="token"/> ended is raised as: one that carries what the work left made
    /// (<see cref="Left"/>) and undone (<see cref="Undone"/>), each as it said it, so nothing it left is lost by the wait
    /// having answered, and nothing undone is read as something made.
    /// </summary>
    /// <param name="token">The caller's token that ended the wait.</param>
    public OperationCanceledException Stopped(CancellationToken token) => StoppedLeavingException.Raised(Left, Undone, token);
}

/// <summary>How a wait ended.</summary>
public enum WaitEndKind
{
    /// <summary>What it waited for came: the work ended, or the holder let go or ended.</summary>
    Done,

    /// <summary>The bound the user configured came first.</summary>
    Bound,

    /// <summary>The caller's token ended it.</summary>
    Cancelled,
}
