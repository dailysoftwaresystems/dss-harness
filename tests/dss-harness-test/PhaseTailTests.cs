using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a phase that did not pass shows of itself where its log is not to hand: its last lines that fit a page, in
/// the order the child printed them on either stream, with its secrets masked - the whole being in its log, read by page.
/// </summary>
public sealed class PhaseTailTests
{
    /// <summary>
    /// A phase that failed shows its last lines, however it ended them, and no empty line after the
    /// last; one that printed more than a page holds shows only the last of them that fit it.
    /// </summary>
    [Fact]
    public void APhaseThatFailed_ShowsItsLastLines()
    {
        // Lines of nine characters and an ending: ten to a line, so a page's room holds a tenth of its characters' worth.
        var lines = PhaseResult.TailRoom;
        var many = string.Concat(Enumerable.Range(0, lines).Select(line => $"line {line % 10_000:0000}\r\n"));
        var fit = PhaseResult.TailRoom / 10;

        Assert.Equal(["compiling", "error: expected ';'"], Phase(2, "compiling\r\nerror: expected ';'\n\n").Tail);
        Assert.Equal(
            [.. Enumerable.Range(lines - fit, fit).Select(line => $"line {line % 10_000:0000}")],
            Phase(1, many).Tail);
    }

    /// <summary>
    /// A phase that did not pass is shown by the last of its lines that fit a page, however many that is - a thousand
    /// short ones, where fifty once were all - and its whole output is in its log, which the ledger names below the
    /// leg's line for a reader to page through: the last page first, and every other in the log.
    /// </summary>
    [Fact]
    public async Task ARedPhasesLog_IsReferencedAndPaged()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var log = temp.Combine("test.log");
        string[] printed = [.. Enumerable.Range(0, 1000).Select(line => $"case {line} failed")];

        var result = await new PhaseRunner(new Printing(printed), factory.FileSystem, factory.Output).RunAsync(
            new PhaseRequest { Leg = "native", Phase = "test", FileName = "suite", Arguments = [], LogFile = log },
            TestContext.Current.CancellationToken);

        Assert.Equal(printed, result.Tail);
        Assert.Equal(1000, result.LastLinesEnd);
        Assert.Equal(printed, result.Output.Lines());

        var report = LedgerReport.From(
        [
            new LegEntry
            {
                Leg = "native",
                Verdict = LegVerdict.Failed,
                Duration = TimeSpan.FromSeconds(3),
                Detail = "test exited 1",
                LogTail = result.Tail,
                TailPhase = result.Phase,
                Logs = [new PhaseLogFile("build", temp.Combine("build.log")), new PhaseLogFile(result.Phase, log)],
            },
        ],
        durationWarningFactor: 0);

        Assert.Contains($"native: the last 1000 line(s) its phase printed, the whole in '{log}'", report.Render());
    }

    /// <summary>A phase that passed shows nothing, and neither does one that printed nothing.</summary>
    [Fact]
    public void APhaseThatPassed_OrPrintedNothing_ShowsNothing()
    {
        Assert.Empty(Phase(0, "all 412 tests passed\n").Tail);
        Assert.Empty(Phase(1, string.Empty).Tail);
    }

    /// <summary>
    /// A build that did not pass shows the last lines of the phase that failed - configure's, where
    /// configure failed - and names that phase; one whose phases all passed shows none, and names none.
    /// </summary>
    [Fact]
    public void ABuildThatFailed_ShowsTheLastLinesOfThePhaseThatFailed()
    {
        var failed = new BuildResult(
            ReachedVerdict.Of(LegVerdict.Failed, "configure exited 1"),
            "build/x86_64-gcc-debug",
            [Phase(1, "CMake Error at CMakeLists.txt:3 (project):\n  No CMAKE_CXX_COMPILER could be found.\n", "configure")],
            RebuiltFromClean: null,
            Dependencies: null);
        var built = failed with
        {
            Verdict = ReachedVerdict.Of(LegVerdict.Failed, "build exited 1"),
            Phases = [Phase(0, "-- Configuring done\n", "configure"), Phase(1, "[1/2] Building C object main.c.o\nmain.c:3: error: expected ';'\n", "build")],
        };
        var passed = failed with
        {
            Verdict = ReachedVerdict.Of(LegVerdict.Passed, string.Empty),
            Phases = [Phase(0, "-- Configuring done\n", "configure"), Phase(0, "[2/2] Linking C executable app\n", "build")],
        };

        Assert.Equal(["CMake Error at CMakeLists.txt:3 (project):", "  No CMAKE_CXX_COMPILER could be found."], failed.Tail);
        Assert.Equal(["[1/2] Building C object main.c.o", "main.c:3: error: expected ';'"], built.Tail);
        Assert.Empty(passed.Tail);
        Assert.Equal(("configure", "build", null), (failed.TailPhase, built.TailPhase, passed.TailPhase));
    }

    /// <summary>
    /// The lines are the ones the child printed last, in the order they came, whichever stream carried
    /// each - a summary on standard output after errors on standard error is the last thing shown - and so
    /// is the output read back from the log, which keeps the lines in that order too.
    /// </summary>
    [Fact]
    public async Task ThePhaseRunnerTakesTheLastLines_InTheOrderTheyCame()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await new PhaseRunner(new Interleaved(), factory.FileSystem, factory.Output).RunAsync(
            new PhaseRequest { Leg = "native", Phase = "test", FileName = "suite", Arguments = [], LogFile = temp.Combine("test.log") },
            TestContext.Current.CancellationToken);

        Assert.Equal(["[1/2] check", "warning: slow fixture", "1 of 2 checks failed"], result.Tail);
        Assert.Equal(["[1/2] check", "warning: slow fixture", "1 of 2 checks failed"], result.Output.Lines());
    }

    /// <summary>
    /// The last lines are kept to a page's room, whatever the child prints: a line divided by a carriage return alone, or
    /// a form feed, is shown as the lines it divides into, while one ended by a carriage return before its line feed is
    /// one line; empty lines after the last that is not are not shown, however many came - even more than the room
    /// holds; and a line wider than the whole room is shown by its end, marked where it went on.
    /// </summary>
    [Fact]
    public void TheLastLines_AreKeptToAPagesRoom_ShownAsTheyDivide_WithNoEmptyOneAfterTheLast()
    {
        var many = string.Concat(Enumerable.Range(0, 100_000).Select(line => $"line {line:00000}\n"));
        var fit = PhaseResult.TailRoom / 11;

        Assert.Equal(
            [.. Enumerable.Range(100_000 - fit, fit).Select(line => $"line {line:00000}")],
            LastLinesOf(many + string.Concat(Enumerable.Repeat("\n", PhaseResult.TailRoom * 2))));
        Assert.Equal(
            [DssHarness.Core.Output.TextCut.Ellipsis + new string('w', PhaseResult.TailRoom - 2)],
            LastLinesOf("before\n" + new string('w', PhaseResult.TailRoom * 3) + "\n"));

        Assert.Equal(["50%", "100%", "page", "next", "done", "", "end"], LastLinesOf("50%\r100%\npage\fnext\ndone\r\r\n\nend\n\n"));
        Assert.Empty(LastLinesOf("\n\n\n"));
    }

    /// <summary>
    /// The last lines a phase that printed <paramref name="output"/> keeps, each line read into the ring as the runner
    /// reads it: for a phase made up rather than run.
    /// </summary>
    private static IReadOnlyList<string> LastLinesOf(string output)
    {
        var last = new LastLinesRing(PhaseResult.TailRoom);

        foreach (var line in PhaseOutput.Of(output).Lines())
        {
            last.Add(line);
        }

        return last.ToList();
    }

    private static PhaseResult Phase(int exitCode, string output, string phase = "test")
        => new(
            "native",
            phase,
            exitCode,
            Stopped: PhaseStop.None,
            StallSeconds: 0,
            Witnessed: null,
            TimeSpan.FromSeconds(1),
            TimeSpan.Zero,
            ClockStepped: false,
            [],
            "test.log",
            PhaseOutput.Of(output))
        {
            LastLines = LastLinesOf(output),
        };

    /// <summary>A runner that prints <paramref name="lines"/> on standard output, and fails.</summary>
    private sealed class Printing(IReadOnlyList<string> lines) : DssHarness.Core.Processes.IProcessRunner
    {
        public Task<DssHarness.Core.Processes.ProcessResult> RunAsync(DssHarness.Core.Processes.ProcessRequest request, CancellationToken cancellationToken = default)
        {
            foreach (var line in lines)
            {
                request.OnOutputLine?.Invoke(line);
            }

            return Task.FromResult(new DssHarness.Core.Processes.ProcessResult(1, string.Empty, string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>A runner that prints on standard output, then standard error, then standard output again, and fails.</summary>
    private sealed class Interleaved : DssHarness.Core.Processes.IProcessRunner
    {
        public Task<DssHarness.Core.Processes.ProcessResult> RunAsync(DssHarness.Core.Processes.ProcessRequest request, CancellationToken cancellationToken = default)
        {
            request.OnOutputLine?.Invoke("[1/2] check");
            request.OnErrorLine?.Invoke("warning: slow fixture");
            request.OnOutputLine?.Invoke("1 of 2 checks failed");

            return Task.FromResult(new DssHarness.Core.Processes.ProcessResult(
                1,
                "[1/2] check\n1 of 2 checks failed\n",
                "warning: slow fixture\n",
                TimeSpan.FromMilliseconds(5),
                TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
