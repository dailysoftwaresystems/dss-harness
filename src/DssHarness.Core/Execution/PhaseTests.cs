using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Execution;

/// <summary>Which of its leg's tests a phase runs, as a run's record holds it.</summary>
public enum LegTestsRun
{
    /// <summary>Every one the leg runs, in this one process.</summary>
    Whole,

    /// <summary>Those dealt to it, others to the phases beside it.</summary>
    Shard,

    /// <summary>Every one, once more beside the shards it is held to: none of them counted twice for the leg.</summary>
    Again,
}

/// <summary>What a phase that runs tests of its leg says of them (<see cref="PhaseRequest.Tests"/>).</summary>
/// <param name="Which">Which of the leg's tests it runs.</param>
/// <param name="Reports">Finds the result files it left, whole, each naming the tests it ran: asked once it has ended.</param>
/// <param name="Dealt">How many phases the leg's tests were dealt to, this one among them: 1 where one runs them all.</param>
public sealed record PhaseTests(LegTestsRun Which, Func<IReadOnlyList<string>> Reports, int Dealt = 1);

/// <summary>
/// The line a phase's runner closes its log with: how the program ended and, to the tick, how long it ran. The one owner of
/// its form, for its writer and for a reader that tells it from the program's own last line.
/// </summary>
internal static class PhaseExitLine
{
    private static readonly Regex Form = LinearRegex.Compile(@"\A# exit (?:-?[0-9]+|\(stopped\)) after (?:[0-9]+\.)?[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{7})?\z");

    /// <summary>The line.</summary>
    /// <param name="exitCode">The code the program ended in; <see langword="null"/> where a bound stopped it.</param>
    /// <param name="after">How long it ran.</param>
    public static string Of(int? exitCode, TimeSpan after)
        => $"# exit {(exitCode is { } code ? code.ToString(CultureInfo.InvariantCulture) : "(stopped)")} after {after}";

    /// <summary>Whether <paramref name="line"/> has its form.</summary>
    /// <param name="line">A line of a phase's log.</param>
    public static bool Is(string line) => Form.IsMatch(line);
}
