using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing;

/// <summary>
/// What the harness knows of the words <c>dart test</c> ends a run in, and <c>flutter test</c>, which prints package:test's
/// too: the reporter it is given says them, and where it is given none it chooses one by the variables it is started with.
/// </summary>
/// <remarks>
/// Read of package:test's source (test_core's <c>reporters.dart</c>, <c>io.dart</c>) and measured with test_core 0.6.18:
/// <c>github</c> where <c>GITHUB_ACTIONS</c> is <c>true</c>, whose last line is <c>1 test passed, 1 skipped.</c> after a mark
/// of its own; in later versions <c>failures-only</c> where a coding agent's variables are set, which says <c>All other tests
/// passed!</c> where it skipped one; <c>compact</c> at a terminal, which says that too; and <c>expanded</c> otherwise, which
/// ends every green run <c>All tests passed!</c>.
/// </remarks>
internal static class DartTest
{
    /// <summary>The option that names the reporter whose words end a run, wherever it runs, as init writes it.</summary>
    internal const string ReporterArg = "--reporter=expanded";

    /// <summary>What <see cref="ReporterArg"/>'s reporter ends a green run with, a skipped test among its tests or not.</summary>
    internal const string Passed = "All tests passed!";

    /// <summary>
    /// The line the <c>github</c> reporter ends a run with, as a pattern with no anchors: its mark, and how many passed,
    /// failed, passed only as they were run again, and were skipped.
    /// </summary>
    internal const string GithubSummaryPattern =
        @"(?:🎉 |::error::|::warning::)(?<passed>\d+) tests? passed(?:, (?<failed>\d+) failed)?(?:, (?<flaky>\d+) flaky)?(?:, (?<skipped>\d+) skipped)?\.";

    /// <summary>A green run's last line in the words of a reporter other than <see cref="ReporterArg"/>'s.</summary>
    private static readonly Regex OtherWords = LinearRegex.Compile($@"^(?:{GithubSummaryPattern}|(?:\d+:\d+ )?\+\d+(?: ~\d+)?: All other tests passed!(?: \(\d+ flaky\))?)$");

    /// <summary>
    /// Why a run that ended well was not witnessed, where <paramref name="output"/> ends it in the words of a reporter that was
    /// chosen by where it ran: the line, and the option that names one. <see langword="null"/> where it holds no such line, or
    /// could not be read back.
    /// </summary>
    /// <param name="output">What the runner printed.</param>
    internal static string? ChosenReporter(PhaseOutput output)
    {
        try
        {
            return output.Lines().SelectMany(line => TextLines.Split(line)).Select(part => part.Text.Trim()).LastOrDefault(line => OtherWords.IsMatch(line)) is { } said
                ? $"it ended '{said}', in the words of a reporter dart test and flutter test choose by themselves where they run - "
                    + "'github' where GITHUB_ACTIONS is true, 'failures-only' under a coding agent - so its args name the one the "
                    + $"pattern reads: '{ReporterArg}'"
                : null;
        }
        catch (PhaseOutputUnreadException)
        {
            // It only explains a verdict the phase already reached.
            return null;
        }
    }
}
