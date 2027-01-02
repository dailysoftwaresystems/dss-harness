using DssHarness.Core.Execution;

namespace DssHarness.Core.Results;

/// <summary>How a phase stands.</summary>
public enum PhaseStanding
{
    /// <summary>Its program runs.</summary>
    Running,

    /// <summary>It ended.</summary>
    Ended,

    /// <summary>What wrote its log went before it wrote how the phase ended.</summary>
    Unfinished,
}

/// <summary>The last line a phase's program printed that holds anything.</summary>
/// <param name="Text">The line, whole and masked, as the log holds it, but for what only a terminal reads.</param>
/// <param name="Line">Its number in the log.</param>
/// <param name="Ago">How long ago it was printed, or why that is not told.</param>
public sealed record LastLine(string Text, long Line, PhaseSpan Ago);

/// <summary>A test that has started and not ended.</summary>
/// <param name="Test">The test, as its runner names it.</param>
/// <param name="Line">The number of the line that started it, in the log of <paramref name="Phase"/>.</param>
/// <param name="For">How long it has run, or why that is not told.</param>
/// <param name="Phase">The phase that runs it.</param>
public sealed record CurrentTest(string Test, long Line, PhaseSpan For, string Phase);

/// <summary>
/// A phase's tests, as its runner printed them or its report holds them. A count nothing tells is <see langword="null"/> and
/// <paramref name="Untold"/> says why, by the count's name - never 0, never a guess.
/// </summary>
/// <param name="Passed">How many passed.</param>
/// <param name="Failed">How many failed.</param>
/// <param name="Skipped">How many were skipped.</param>
/// <param name="Total">How many there are, where that is told.</param>
/// <param name="TotalSaid">The words it was told in; <see langword="null"/> where it was counted.</param>
/// <param name="Current">Each test that runs now, or that ran as the phase was stopped; <see langword="null"/> where the runner prints no line as one starts.</param>
/// <param name="Untold">Why each count, or <c>current</c>, that is null is not told, by its name.</param>
public sealed record TestCounts(
    long? Passed,
    long? Failed,
    long? Skipped,
    long? Total,
    string? TotalSaid,
    IReadOnlyList<CurrentTest>? Current,
    IReadOnlyDictionary<string, string> Untold)
{
    /// <summary>How many had ended, whatever each came to, where the runner said that and the counts do not (<see cref="TalliedTests.EndedSoFar"/>).</summary>
    public long? EndedSoFar { get; init; }
}

/// <summary>What one phase of a leg's work is doing, or what it came to, read from its log and the stamps beside it.</summary>
public sealed record PhaseState
{
    /// <summary>The phase.</summary>
    public required string Phase { get; init; }

    /// <summary>What it is of, where that is a part of the leg's work kept apart: an arm, a control.</summary>
    public string? Of { get; init; }

    /// <summary>Its log; <see langword="null"/> where it could not be written.</summary>
    public string? Log { get; init; }

    /// <summary>How it stands.</summary>
    public required PhaseStanding State { get; init; }

    /// <summary>The code its program ended in; <see langword="null"/> where it runs, or was stopped.</summary>
    public int? ExitCode { get; init; }

    /// <summary>What ended it, where that was no exit of its program.</summary>
    public RunLogStop? Stop { get; init; }

    /// <summary>How long it has run, or ran, by the monotonic clock - or why that is not told.</summary>
    public required PhaseSpan For { get; init; }

    /// <summary>
    /// The last line its program printed - of a build, its tool's own word of how far it is, where the tool prints one:
    /// nothing is read out of it that it does not say itself; <see langword="null"/> where it printed none, or its log was
    /// not read: that of a phase that ended well and runs no tests of its leg is not.
    /// </summary>
    public LastLine? Last { get; init; }

    /// <summary>Its tests; <see langword="null"/> where it runs none as its leg's and its log tells of none.</summary>
    public TestCounts? Tests { get; init; }

    /// <summary>
    /// Whether it was ended from outside as it ran - by a stop of its run, or with what ran it - so nothing of it is a verdict:
    /// its tests are as they stood by then, and one that was running came to nothing.
    /// </summary>
    public bool Stopped => Stop == RunLogStop.Cut || State == PhaseStanding.Unfinished;

    /// <summary>The tests its log names as failed by then, of a phase that was <see cref="Stopped"/>, each once in the order they failed; none of any other, whose leg's line names them.</summary>
    public IReadOnlyList<string> Red { get; init; } = [];

    /// <summary>Which of its leg's tests it runs; <see langword="null"/> where it runs none as the leg's.</summary>
    public LegTestsRun? Runs { get; init; }

    /// <summary>What else of it is not told, and why, each a sentence.</summary>
    public IReadOnlyList<string> Untold { get; init; } = [];
}
