using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>
/// What each start of a leg's command on its host that failed before anything ran there said, in order - its check before
/// this machine takes its slot first (<see cref="RemoteLegRunner.CheckAsync"/>), then its run there - and the one rule by
/// which that is said on whatever the leg then reaches: on its line (<see cref="LegEntry.Retried"/>), or in the refusal or
/// failure that ended it with none. A failure a later start did not meet is never hidden: a leg that passed after a start
/// that failed still says the host's DssHarness failed there once.
/// </summary>
public sealed class HostRestarts
{
    private HostRestarts(IReadOnlyList<string> said) => Said = said;

    /// <summary>No start that failed before anything ran.</summary>
    public static HostRestarts None { get; } = new([]);

    /// <summary>
    /// How starts that failed before anything ran are said, on a leg's line and in the failure that ended it alike: retried,
    /// how many times (<see cref="ReportText.Times"/>), then what each said, in order - the one wording of it
    /// (<see cref="On(Exception)"/>, <see cref="LedgerReport"/>).
    /// </summary>
    /// <param name="said">What each such start said, in order; one at least.</param>
    public static string Retried(IReadOnlyList<string> said)
    {
        ArgumentNullException.ThrowIfNull(said);
        return $"retried {ReportText.Times(said.Count)}: {ReportText.Apart(said)}";
    }

    /// <summary>What each such start said, in order.</summary>
    public IReadOnlyList<string> Said { get; }

    /// <summary>Whether any start failed so.</summary>
    public bool Any => Said.Count > 0;

    /// <summary>These, then the start that said <paramref name="said"/>.</summary>
    /// <param name="said">What the later start said as it failed.</param>
    public HostRestarts Then(string said)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(said);

        return new([.. Said, said]);
    }

    /// <summary><paramref name="entry"/>, its line saying these before anything it says of later starts.</summary>
    /// <param name="entry">The line the leg reached.</param>
    public LegEntry On(LegEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return Any ? entry with { Retried = [.. Said, .. entry.Retried] } : entry;
    }

    /// <summary>
    /// <paramref name="ex"/>, saying these: what ended a later start never leaves them behind - a host not reached the second
    /// time is still a host whose DssHarness failed the first - nor loses the place it names: a refusal or a failure
    /// (<see cref="HarnessException"/>), or a place the walk could not see past (<see cref="UntoldPathException"/>), said
    /// as the place's refusal, each said in these words by the one owner of that (<see cref="KnownCauses.InOtherWords"/>) -
    /// and the end a host's run ended on (<see cref="HarnessException.OfAHost"/>) made again by its own maker, saying these
    /// (<see cref="HostsEnd.Retried"/>), so it stays the end of that host, known for the one other legs of it met alike.
    /// <see langword="null"/> where there are none to say, or <paramref name="ex"/> is anything else - a defect, an end of this
    /// tool's raised in a defect's code among them as the one reader of an end reads it (<see cref="KnownCauses.Meaning"/>), a
    /// cancellation - which is raised as it came.
    /// </summary>
    /// <param name="ex">What ended the leg with no line.</param>
    public HarnessException? On(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);

        return !Any ? null
            : ex is HarnessException { OfAHost: { } end } ? KnownCauses.EndOfAHostsRun(end.After(Said))
            : KnownCauses.Answerable(ex) || ex is UntoldPathException && !KnownCauses.Meaning(ex).Defect ? KnownCauses.InOtherWords(ex, said => $"{said} ({Retried(Said)})")
            : null;
    }
}

/// <summary>What a host's check of a leg before this machine takes its slot came to (<see cref="RemoteLegRunner.CheckAsync"/>).</summary>
/// <param name="Ended">
/// The line the leg ends with, as its run there would have ended: <c>poisoned</c> where the host's DssHarness failed as a
/// defect as it checked, started once more, and <c>unmeasured</c> where the check ended on what that machine could not do
/// (<see cref="LegExit.UnmeasuredAtAHost"/>); <see langword="null"/> where the host refused nothing.
/// </param>
/// <param name="Restarts">
/// What each start of the check that failed before anything ran said, which the leg's line says whatever the leg then
/// reaches.
/// </param>
public sealed record HostCheck(LegEntry? Ended, HostRestarts Restarts)
{
    /// <summary>A check that refused nothing, no start of it failing: what a leg nothing asks of before its slot comes to.</summary>
    public static HostCheck Passed { get; } = new(null, HostRestarts.None);
}
