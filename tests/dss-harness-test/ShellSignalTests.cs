using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>
/// A shell's word of a program a signal ended is why a log's program failed only where its exit code says the same signal; said
/// otherwise it is told as it was said, or, where it names no command, left alone.
/// </summary>
public sealed class ShellSignalTests
{
    /// <summary>The last word of the signal the exit code says is the error; every other a note, and bare words nothing.</summary>
    /// <param name="lines">What the log holds.</param>
    /// <param name="exit">What its program exited with; null where it is not known.</param>
    /// <param name="said">Each thing said, its severity before it.</param>
    [Theory]
    [InlineData("run.sh: line 3:  42 Killed                  ./tests --all", 137, "error: a program was ended by SIGKILL (Killed), exit code 137: ./tests --all")]
    [InlineData("/bin/sh: line 1:  42 Segmentation fault      (core dumped) ./tests a b c d e f g h", 139, "error: a program was ended by SIGSEGV (Segmentation fault), exit code 139: ./tests a b c d e f g \u2026")]
    [InlineData("Segmentation fault (core dumped)", 139, "error: a program was ended by SIGSEGV (Segmentation fault), exit code 139")]
    [InlineData("run.sh: line 3:  42 Killed                  ./tests --all", 1, "note: a shell said 'Killed': ./tests --all")]
    [InlineData("run.sh: line 3:  42 Killed                  ./tests --all", null, "note: a shell said 'Killed': ./tests --all")]
    [InlineData("run.sh: line 3:  42 Killed                  ./one|run.sh: line 4:  43 Killed                  ./two", 137, "note: a shell said 'Killed': ./one|error: a program was ended by SIGKILL (Killed), exit code 137: ./two")]
    [InlineData("Killed|Terminated", 1, "")]
    [InlineData("the row 'Bus error: 10' is said", 138, "")]
    [InlineData("run.sh: line 3:  42 Killed                  ./tests", 143, "note: a shell said 'Killed': ./tests")]
    public void AShellsWordOfASignal_IsWhyOnlyWhereTheExitCodeSaysTheSame(string lines, int? exit, string said)
    {
        var findings = PhaseParsers.FindingsOf(
            lines.Split('|').Select((line, at) => new NumberedLine(at + 1, at + 1, line)),
            PhaseParsers.ForCi([]),
            _ => { },
            () => exit);

        Assert.Equal(said, string.Join('|', findings!.Diagnostics.Select(diagnostic => $"{diagnostic.Severity}: {diagnostic.Message}")));
    }

    /// <summary>
    /// The log of a leg's tests or of a runner's step says nothing by such a line, whatever its exit code: no shell stands
    /// between the harness and what a leg starts, so a test may have printed it, and as an error it would take the place of
    /// the last lines, which say where the program died.
    /// </summary>
    [Fact]
    public void ALegsLog_SaysNothingByAShellsWordOfASignal()
    {
        var config = new HarnessConfig();
        IReadOnlyList<IResultParser>[] plans = [PhaseParsers.ForTests(config, "./tests", null), PhaseParsers.ForTests(config, "pytest", null), PhaseParsers.ForRun(config, new RunnerConfig())];

        Assert.All(plans, plan => Assert.Empty(
            PhaseParsers.FindingsOf([new NumberedLine(1, 1, "run.sh: line 3:  42 Killed                  ./x")], plan, _ => { }, () => 137)?.Diagnostics ?? []));
    }

    /// <summary>A leg's last lines leave out the rows of tests that passed or were skipped, with why each was, and keep every other line.</summary>
    [Fact]
    public void TheRowsOfTestsThatPassedOrWereSkipped_AreNoneOfTheLastLines()
        => Assert.Equal(
            ["[ RUN      ] Cart.Adds", "  set in, of no row", "failed App.B (2ms)", "  1 is not 2"],
            TestRows.Without(
            [
                "passed App.A (1ms)", "skipped App.C (0ms)", "  not here", "    nor there", "[       OK ] Cart.Sums (0 ms)", " 1/12 Test  #1: rates ............   Passed    0.01 sec",
                "[ RUN      ] Cart.Adds", "  set in, of no row", "failed App.B (2ms)", "  1 is not 2",
            ]));
}
