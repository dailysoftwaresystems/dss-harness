using System.Diagnostics;
using System.Globalization;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// A phase is where a green result stops meaning anything: an exit code read through a wrapper, a
/// pattern that witnessed the harness's own log header, a hung command killed by a time budget
/// somebody guessed. Each rule is exercised here against a child whose output this test controls.
/// </summary>
public sealed class PhaseRunnerTests
{
    [Fact]
    public async Task APhasePasses_OnItsExitCodeAndItsOwnOutput()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("echo-args", temp.Combine("build.log"), "ready", "OK-MARKER") with { SuccessPattern = "OK-MARKER" },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Witnessed);
        Assert.True(result.Passed);
        Assert.Equal(LegVerdict.Passed, result.Verdict().Verdict);
        Assert.Equal(PhaseStop.None, result.Stopped);
    }

    /// <summary>
    /// A pattern ending in $ matches a line a program ended with CRLF, as it matches one ended with LF: matched
    /// against the raw text, the carriage return stood between the line and the end, and a consumer's Windows
    /// leg was unwitnessed having printed exactly the line its pattern described - which its log showed.
    /// </summary>
    [Fact]
    public async Task APatternEndingInADollar_MatchesALineEndedWithCrlf()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("echo-crlf", temp.Combine("write.log"), "census: repaired 14 figure(s). Re-run to verify.") with
            {
                SuccessPattern = @"^census: repaired [0-9]+ figure\(s\)\. Re-run to verify\.$",
            },
            TestContext.Current.CancellationToken);

        Assert.True(result.Witnessed);
        Assert.Equal(LegVerdict.Passed, result.Verdict().Verdict);
    }

    [Fact]
    public async Task APatternThatOnlyMatchesWhatTheHarnessWrote_LeavesThePhaseUnwitnessed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var log = temp.Combine("build.log");

        // "exec" is in the command line the log header echoes, and nowhere in the child's own
        // output: the child prints nothing at all. A pattern matched against the log would pass
        // this phase, which is how a command that never ran witnesses itself.
        var result = await Runner(factory).RunAsync(
            Child("exit", log, "0") with { SuccessPattern = "exec" },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.Witnessed);
        Assert.False(result.Passed);
        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict().Verdict);
        Assert.Equal(LegExit.Unwitnessed, Verdicts.ExitCodeFor(result.Verdict().Verdict));

        Assert.Contains("exec", await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptySuccessPattern_IsRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Runner(factory).RunAsync(
            Child("exit", temp.Combine("build.log"), "0") with { SuccessPattern = "  " },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("matches anything", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStallBound_StopsAPhaseThatGoesQuiet()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var quiet = new QuietProcessRunner(TestBound.Hang.Span);

        // A phase that writes one line and then says nothing. Nothing about its total duration is
        // wrong; its silence is.
        //
        // Measured against a runner rather than a real child, for the reason PacedRunner below gives:
        // the stall clock starts before the child is spawned, so with a bound of one second this once
        // raced `dotnet` starting up, and on a loaded machine over a slow filesystem the race was
        // sometimes lost. That made the test report on how fast a process launches. Stopping a real
        // process tree is covered where it belongs, in ProcessRunnerTests.
        var result = await new PhaseRunner(quiet, factory.FileSystem, factory.Output).RunAsync(
            Child("stream", temp.Combine("test.log"), temp.Combine("never")) with { StallSeconds = 1 },
            TestContext.Current.CancellationToken);

        Assert.Equal(PhaseStop.Silence, result.Stopped);
        Assert.False(result.Passed);
        Assert.Equal((LegVerdict.Failed, "build hung: no output for 1s"), (result.Verdict().Verdict, result.Verdict().Detail));

        // The claim without a clock in it: the phase was told to stop rather than left to finish on
        // its own. Had the bound never fired, the runner would have run its whole life out and
        // reported that it was not stopped.
        Assert.True(quiet.Stopped, "the bound fired and the phase was not actually stopped");
    }

    /// <summary>
    /// A phase its silence bound stopped whose line handler failed raises what the handler raised alone, as a phase the bound
    /// never stopped does: the runner says a caller's stop first with the handlers' failures after it, and the bound is the
    /// phase's own stop, never the caller's, so neither a stopped phase's result nor the caller's 130 hides the failure. Red
    /// where the phase reads only a lone stop as its bound's, or reads the stop with failures beside it as its result.
    /// </summary>
    [Fact]
    public async Task AStallBound_WhoseStoppedRunsHandlerFailed_RaisesTheHandlersFailureAlone()
    {
        const string Full = "There is not enough space on the disk.";

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var failed = new IOException(Full);

        var raised = await Assert.ThrowsAsync<IOException>(() => new PhaseRunner(new StoppedBesideRunner(failed), factory.FileSystem, factory.Output).RunAsync(
            Child("stream", temp.Combine("full.log"), temp.Combine("never")) with { StallSeconds = 1 },
            TestContext.Current.CancellationToken));

        Assert.Same(failed, raised);
    }

    /// <summary>
    /// A phase its silence bound stopped whose line handler met a defect of this tool's raises the defect with the bound's stop
    /// beside it, as a stop beside a defect is raised everywhere: never a stopped phase's result hiding the defect, nor the
    /// defect alone with the stop dropped. Red where the bound's catch reads a stop beside a defect as its bound's stop
    /// (PhaseRunner.RunBoundedAsync, KnownCauses.StoppedWithoutDefect).
    /// </summary>
    [Fact]
    public async Task AStallBound_WhoseStoppedRunsHandlerMetADefect_RaisesTheDefectWithTheStopBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var defect = new InvalidOperationException("the handler's table is broken.");

        var raised = await Assert.ThrowsAsync<AggregateException>(() => new PhaseRunner(new StoppedBesideRunner(defect), factory.FileSystem, factory.Output).RunAsync(
            Child("stream", temp.Combine("defect.log"), temp.Combine("never")) with { StallSeconds = 1 },
            TestContext.Current.CancellationToken));
        var each = KnownCauses.EachKept(raised).ToList();

        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Defect));
        Assert.Equal(2, each.Count);
        Assert.IsType<ProcessStoppedException>(each[0]);
        Assert.Same(defect, each[1]);
    }

    /// <summary>
    /// A child that starts and then never says anything is the plainest hung command there is, and
    /// the one the bound must still catch now that the time before a child starts is not counted
    /// against it. It is caught because starting is itself something the clock is told about — take
    /// that away and silence never begins, so nothing is ever bounded.
    /// </summary>
    [Fact]
    public async Task AStallBound_StopsAPhaseThatNeverSaysAnythingAtAll()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var mute = new QuietProcessRunner(TestBound.Hang.Span, speaks: false);

        var result = await new PhaseRunner(mute, factory.FileSystem, factory.Output).RunAsync(
            Child("stream", temp.Combine("mute.log"), temp.Combine("never")) with { StallSeconds = 1 },
            TestContext.Current.CancellationToken);

        Assert.Equal(PhaseStop.Silence, result.Stopped);
        Assert.True(mute.Stopped, "the bound fired and the phase was not actually stopped");
    }

    /// <summary>A phase asked to end while its child runs is a stopped phase, never a stop of its caller's: its child is ended, and its result says why.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(600)]
    public async Task APhaseAskedToEnd_IsStoppedAsAsked_WithItsResult(int stallSeconds)
    {
        using var temp = new TempDirectory();
        using var asked = new CancellationTokenSource();
        var factory = new HarnessFactory();
        var mute = new QuietProcessRunner(TestBound.Hang.Span, speaks: false);

        var run = new PhaseRunner(mute, factory.FileSystem, factory.Output).RunAsync(
            Child("stream", temp.Combine("mute.log"), temp.Combine("never")) with { StallSeconds = stallSeconds, EndAsked = asked.Token },
            TestContext.Current.CancellationToken);
        await asked.CancelAsync();
        var result = await run.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal((PhaseStop.Asked, true), (result.Stopped, mute.Stopped));
        Assert.EndsWith("was ended as it was asked to be", result.StoppedWhy, StringComparison.Ordinal);
    }

    /// <summary>
    /// Starting a process is bounded by the stall bound itself, never by a multiple of it of the code's own: a start
    /// that takes three times the bound is a child that said nothing for as long as its user allows, and is stopped as
    /// one. A grace of the code's own invention - four times the bound, say - is a number nobody set, and this bound
    /// carries none.
    /// </summary>
    [Fact]
    public async Task AStallBound_BoundsAStartByTheBoundItself_NeverAMultipleOfItsOwn()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // Three times the bound before the child is running: past the bound, though a former grace of
        // four times it would have let it run. Red with such a grace restored.
        var clock = new TimerClock();
        var slow = new SlowToStartRunner(TimeSpan.FromSeconds(3), clock);

        var run = new PhaseRunner(slow, factory.FileSystem, factory.Output, clock) { Monotonic = clock }.RunAsync(
            Child("echo-args", temp.Combine("slow.log")) with { StallSeconds = 1 },
            TestContext.Current.CancellationToken);

        // Its own start and the bound's next look are what it waits on at once.
        var result = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromMilliseconds(250), mostSteps: 20, TestContext.Current.CancellationToken, waits: 2);

        Assert.Equal((PhaseStop.Silence, TimeSpan.FromSeconds(1)), (result.Stopped, result.Duration));
    }

    /// <summary>
    /// Not counted as silence is not the same as not counted. Resolving a program walks every entry
    /// of PATH, and one naming an unreachable share blocks for that platform's own timeout per
    /// entry; a working directory on a mount that has gone away does the same. Unbounded, that is a
    /// phase which never ends and never reports, and only the operator interrupting the run gets it
    /// back — with no verdict for the leg.
    /// </summary>
    [Fact]
    public async Task AChildThatNeverStartsAtAll_IsStillBounded()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var never = new SlowToStartRunner(Timeout.InfiniteTimeSpan, TimeProvider.System);

        var result = await new PhaseRunner(never, factory.FileSystem, factory.Output).RunAsync(
            Child("echo-args", temp.Combine("never-starts.log")) with { StallSeconds = 1 },
            TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(PhaseStop.Silence, result.Stopped);
    }

    [Fact]
    public async Task AStallBound_NeverFiresWhileOutputKeepsArriving()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // Twenty lines, 200 milliseconds apart, against a bound of three seconds: no gap comes
        // near the bound, and the whole phase runs for longer than it. A wall-clock budget would
        // have killed it; a stall bound does not, which is the entire reason the bound is on
        // silence rather than on duration.
        //
        // The margin is fifteen times the gap on purpose. At one second it was under seven, and a
        // contended arm64 runner paused a single Task.Delay past the bound often enough to turn
        // this red — measuring that machine's scheduler rather than this rule. Fifteen times over,
        // a pause long enough to fire the bound is a stall by any reading.
        var clock = new TimerClock();
        var runner = new PhaseRunner(
            new PacedRunner(TimeSpan.FromMilliseconds(200), lines: 20, clock),
            factory.FileSystem,
            factory.Output,
            clock) { Monotonic = clock };
        var began = clock.GetTimestamp();

        var run = runner.RunAsync(
            Child("echo-args", temp.Combine("paced.log")) with { StallSeconds = 3 },
            TestContext.Current.CancellationToken);

        // Its next line and the bound's next look are what it waits on at once.
        var result = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromMilliseconds(50), mostSteps: 100, TestContext.Current.CancellationToken, waits: 2);

        Assert.Equal((PhaseStop.None, 0), (result.Stopped, result.ExitCode));
        Assert.True(clock.GetElapsedTime(began) >= TimeSpan.FromSeconds(4), $"the phase's lines took {clock.GetElapsedTime(began)} of its clock");
    }

    [Fact]
    public async Task AStallBoundOfZero_BoundsNothing()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("sleep", temp.Combine("sleep.log"), "300") with { StallSeconds = 0 },
            TestContext.Current.CancellationToken);

        Assert.Equal(PhaseStop.None, result.Stopped);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task TimingPatterns_PullEveryMatchOutOfTheOutput()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("echo-args", temp.Combine("time.log"), "compile took 1.5s", "link took 12.25s") with
            {
                TimingPatterns = ["took ([0-9.]+)s"],
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(["1.5", "12.25"], result.Timings.Select(timing => timing.Value));
        Assert.All(result.Timings, timing => Assert.Equal("took ([0-9.]+)s", timing.Pattern));
    }

    /// <summary>
    /// The success pattern is matched against each line as it arrives, on either stream, and so never against two lines at
    /// once: a pattern that only matches across a line break witnesses nothing.
    /// </summary>
    [Fact]
    public async Task TheSuccessPattern_IsMatchedAgainstEachLine_OnEitherStream_NeverAcrossTwo()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var lines = new ScriptedLines(("compiling", false), ("all 12 checks passed", true), ("done", false));

        var onError = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("a.log")) with { SuccessPattern = "^all [0-9]+ checks passed$" },
            TestContext.Current.CancellationToken);

        var across = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("b.log")) with { SuccessPattern = "compiling\nall" },
            TestContext.Current.CancellationToken);

        Assert.True(onError.Witnessed);
        Assert.False(across.Witnessed);
        Assert.Equal(LegVerdict.Unwitnessed, across.Verdict().Verdict);
    }

    /// <summary>
    /// A phase that asks for it keeps what its child wrote to stderr apart, beside its log and named for it, held to the
    /// same exit line its log is - and read as its output's errors, while its output is both streams as they came; one that
    /// does not ask keeps nothing beside its log and its output tells no errors apart.
    /// </summary>
    [Fact]
    public async Task APhaseThatKeepsErrorsApart_KeepsWhatItsChildWroteToStderr_BesideItsLog_HeldToItsExitLine()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var lines = new ScriptedLines(("collected 2 items", false), ("Traceback (most recent call last):", true), ("1 failed in 0.05s", false), ("KeyError: 'rate'", true));

        var apart = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("test.log")) with { ErrorsApart = true },
            TestContext.Current.CancellationToken);
        var woven = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("other.log")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["collected 2 items", "Traceback (most recent call last):", "1 failed in 0.05s", "KeyError: 'rate'"], apart.Output.Lines());
        Assert.Equal(["Traceback (most recent call last):", "KeyError: 'rate'"], apart.Output.Errors!.Lines());
        Assert.Equal(["Traceback (most recent call last):", "KeyError: 'rate'"], Lines(File.ReadAllText(temp.Combine("test.stderr")))[..^1]);
        Assert.StartsWith("# exit 0 after ", Lines(File.ReadAllText(temp.Combine("test.stderr")))[^1], StringComparison.Ordinal);
        Assert.Null(woven.Output.Errors);
        Assert.False(File.Exists(temp.Combine("other.stderr")));

        // Written again since: no longer held to the exit line it closed with, so it is said as unread, never read as what is there.
        await File.WriteAllTextAsync(temp.Combine("test.stderr"), "warning\n", TestContext.Current.CancellationToken);

        Assert.Throws<PhaseOutputUnreadException>(() => apart.Output.Errors!.Lines().ToList());
    }

    /// <summary>
    /// Every phase is bound to the process that runs it - on Windows that process ending in any way ends what the phase
    /// started - but one whose processes are to outlive it, a set-up's up command, which is left running on purpose.
    /// </summary>
    [Fact]
    public async Task APhase_IsBoundToTheProcessThatRunsIt_ButOneLeftRunning()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var lines = new ScriptedLines(("done", false));

        await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(Child("exit", temp.Combine("a.log")), TestContext.Current.CancellationToken);
        var bound = lines.Asked!.Bound;

        await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("b.log")) with { LeftRunning = true },
            TestContext.Current.CancellationToken);

        Assert.Equal((true, false), (bound, lines.Asked!.Bound));
    }

    /// <summary>
    /// A success pattern written in a form that backtracks is decided against every line in linear time, never given up
    /// as unknown after five seconds, as once; and one using what the linear engine lacks - a backreference - is refused
    /// by name as the phase's configuration.
    /// </summary>
    [Fact]
    public async Task ABacktrackingSuccessPattern_IsDecidedInLinearTime_AndALinearlessOneRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var lines = new ScriptedLines((new string('a', 40_000) + "!", false), (new string('a', 40), false), ("after it", false));

        var result = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("slow.log")) with { SuccessPattern = "^(a+)+$" },
            TestContext.Current.CancellationToken);

        Assert.True(result.Witnessed);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => new PhaseRunner(new ScriptedLines(("x", false)), factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("refused.log")) with { SuccessPattern = "(a)\\1" },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.StartsWith("'(a)\\1' is not a success pattern: ", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A child still starting is as quiet as one that says nothing, under the one stall bound its user set: a start that
    /// takes the whole bound is past it, never given four times the bound of the code's own.
    /// </summary>
    [Fact]
    public void ASlowStartingChild_IsBoundByTheStallAlone()
    {
        var time = new ManualClock();
        var clock = new StallClock(time);
        var bound = TimeSpan.FromMilliseconds(200);

        time.Advance(bound - TimeSpan.FromTicks(1));
        Assert.False(clock.Overdue(bound), $"a launch quiet for {clock.Quiet} was past a stall bound of 200 ms");

        time.Advance(TimeSpan.FromTicks(1));
        Assert.True(clock.Overdue(bound), $"a launch quiet for {clock.Quiet} was not past a stall bound of 200 ms");

        clock.Saw();
        Assert.False(clock.Overdue(bound), "a child seen just now was past its stall bound");
        Assert.Equal((TimeSpan.Zero, bound), (clock.Quiet, clock.Elapsed));
    }

    /// <summary>
    /// Every timing mark is recorded - two million of one pattern among them - each written to the phase's timing record
    /// beside its log as it is found, none held, and read back pattern by pattern, each in the order it appeared, with
    /// nothing said: a cap once kept the first ten thousand of a pattern and said the rest were dropped.
    /// </summary>
    [Fact]
    public async Task TwoMillionTimingMarks_AreRecorded()
    {
        const int PerLine = 1000;
        const int Marks = 2_000_000;
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var log = temp.Combine("time.log");

        // A thousand marks a line, so the flood is two thousand lines long.
        var lines = new GeneratedLines(
            (Marks / PerLine) + 2,
            line => line == 0 ? ("link took 7s", true)
                : line == (Marks / PerLine) + 1 ? ("link took 9s", true)
                : (string.Join(' ', Enumerable.Range((line - 1) * PerLine, PerLine).Select(mark => $"case {mark} took {mark}ms")), false));

        var result = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", log) with { TimingPatterns = ["took ([0-9]+)ms", "link took ([0-9]+)s"] },
            TestContext.Current.CancellationToken);

        Assert.Equal(Marks + 2, result.Timings.Count);
        Assert.Equal(temp.Combine("time" + PhaseTimings.Extension), result.Timings.Record);

        long at = 0;

        foreach (var timing in result.Timings)
        {
            var (pattern, value) = at < Marks
                ? ("took ([0-9]+)ms", at.ToString(CultureInfo.InvariantCulture))
                : ("link took ([0-9]+)s", at == Marks ? "7" : "9");

            if (!string.Equals(timing.Pattern, pattern, StringComparison.Ordinal) || !string.Equals(timing.Value, value, StringComparison.Ordinal))
            {
                Assert.Fail($"mark {at} was ({timing.Pattern}, {timing.Value}), not ({pattern}, {value})");
            }

            at++;
        }

        Assert.Equal(Marks + 2, at);
        Assert.Empty(factory.StandardError.ToString());
    }

    /// <summary>
    /// A phase that declares no timing pattern writes no timing record and has no marks; one whose record was written again
    /// since is never read as holding its marks, saying where.
    /// </summary>
    [Fact]
    public async Task APhasesTimingRecord_IsWrittenOnlyWhereItDeclaresAPattern_AndReadOnlyWhileItHoldsItsMarks()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var lines = new ScriptedLines(("link took 7s", false), ("link took 9s", false));

        var plain = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(Child("exit", temp.Combine("plain.log")), TestContext.Current.CancellationToken);
        var timed = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("timed.log")) with { TimingPatterns = ["link took ([0-9]+)s"] },
            TestContext.Current.CancellationToken);

        Assert.Same(PhaseTimings.None, plain.Timings);
        Assert.False(File.Exists(temp.Combine("plain" + PhaseTimings.Extension)), "a phase with no timing pattern wrote a timing record");
        Assert.Equal(["7", "9"], timed.Timings.Select(timing => timing.Value));

        await File.WriteAllTextAsync(timed.Timings.Record!, string.Empty, TestContext.Current.CancellationToken);

        var unread = Assert.Throws<InvalidDataException>(() => timed.Timings.ToList());
        Assert.Equal($"the timing marks of the phase could not be read back from '{timed.Timings.Record}': it holds 0 marks, where the phase wrote 2", unread.Message);
    }

    /// <summary>
    /// A phase's log, its stamps and its timing record are written through the file system the runner is given, as everything the
    /// tool writes is: each is opened there, the log first, and what the phase read back from either is what was written
    /// there - never a file opened past it, which a double standing for the disk would not see.
    /// </summary>
    [Fact]
    public async Task APhasesLogAndTimingRecord_AreWrittenThroughTheFileSystemItIsGiven()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var files = new OpenedToWrite(factory.FileSystem);
        var log = temp.Combine("timed.log");

        var result = await new PhaseRunner(new ScriptedLines(("link took 7s", false)), files, factory.Output).RunAsync(
            Child("exit", log) with { TimingPatterns = ["link took ([0-9]+)s"] },
            TestContext.Current.CancellationToken);

        Assert.Equal([log, PhaseLogs.ClockOf(log), PhaseTimings.RecordOf(log)], files.Written);
        Assert.Equal(["7"], result.Timings.Select(timing => timing.Value));
        Assert.Equal(["link took 7s"], result.Output.Lines());
    }

    /// <summary>The real file system, which names each file opened to be written as it is made, in order.</summary>
    private sealed class OpenedToWrite(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private readonly Lock _gate = new();
        private readonly List<string> _opened = [];

        /// <summary>Each file opened to be written, in order.</summary>
        public IReadOnlyList<string> Written
        {
            get
            {
                lock (_gate)
                {
                    return [.. _opened];
                }
            }
        }

        public override Stream OpenToWrite(string path)
        {
            lock (_gate)
            {
                _opened.Add(path);
            }

            return base.OpenToWrite(path);
        }
    }

    /// <summary>
    /// A phase whose child left a process running that holds its output says so in its output, with what the runner said
    /// of it: every character the child wrote is in the log, and what that process writes from then on is not read - left
    /// unsaid, a log ending where the child's output did read as all a server its build started went on to write.
    /// </summary>
    [Fact]
    public async Task APhaseWhoseChildLeftItsOutputHeld_SaysSo()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        const string Held = "'build' left a process running that holds its output: every character it wrote was read, and what that process writes from now on is its own, and is not read";

        var result = await new PhaseRunner(new HeldRunner(Held), factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("held.log")),
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal([$"build: WARN - win-msvc-release: {Held}"], Lines(factory.StandardError.ToString()));

        // A child whose output ended with it says nothing of the kind.
        var plain = new HarnessFactory();
        await new PhaseRunner(new ScriptedLines(("done", false)), plain.FileSystem, plain.Output).RunAsync(
            Child("exit", temp.Combine("plain.log")),
            TestContext.Current.CancellationToken);
        Assert.Empty(plain.StandardError.ToString());
    }

    /// <summary>
    /// A phase whose end could not reach or end a process it was to - a contained child's container, a process of its tree
    /// that refuses its end at a stop - says so as a warning of the phase's, with what the runner said of it, ahead of what
    /// it says of a process holding the output, which may be that very process: what it started may still run.
    /// </summary>
    [Fact]
    public async Task APhaseWhoseEndCouldNotReachOrEndAProcess_SaysSo_AheadOfWhatHoldsItsOutput()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        const string Unreached = "not every process of the tree of pid 41 could be ended: pid 42 could not be ended: Access is denied";
        const string Held = "the output of 'build' is held by a process its end could not reach or end, or one it left running: every character it wrote was read, and what that process writes from now on is its own, and is not read";

        var result = await new PhaseRunner(new HeldRunner(Held) { Unreached = Unreached }, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("unreached.log")),
            TestContext.Current.CancellationToken);

        Assert.Equal(Unreached, result.Uncontained);
        Assert.Equal([$"build: WARN - win-msvc-release: {Unreached}", $"build: WARN - win-msvc-release: {Held}"], Lines(factory.StandardError.ToString()));
    }

    /// <summary>
    /// A phase its caller stops - an interrupt, a stop of the run, the engine's end - is handed no result, and what the stop
    /// could not reach or end comes in the stop itself (<see cref="ProcessStoppedException.Uncontained"/>): the phase says it
    /// as it says a result's, bounded by its silence or not, and the stop goes on to its caller as it came.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(600)]
    public async Task APhaseItsCallerStops_SaysWhatTheStopCouldNotReachOrEnd_AndTheStopGoesOn(int stallSeconds)
    {
        using var temp = new TempDirectory();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var factory = new HarnessFactory();
        const string Unreached = "not every process of the tree of pid 41 could be ended: pid 42 could not be ended: Access is denied";

        var raised = await Assert.ThrowsAsync<ProcessStoppedException>(() => new PhaseRunner(new StoppedRunner(Unreached, caller), factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("stopped.log")) with { StallSeconds = stallSeconds },
            caller.Token));

        Assert.Equal((Unreached, $"The run was stopped, and {Unreached}."), (raised.Uncontained, raised.Message));
        Assert.Equal([$"build: WARN - win-msvc-release: {Unreached}"], Lines(factory.StandardError.ToString()));
    }

    /// <summary>
    /// A timing pattern written in a form that backtracks is read in linear time against every line, its marks kept as
    /// any pattern's are, never left unmeasured for the time a match took, as once.
    /// </summary>
    [Fact]
    public async Task ABacktrackingTimingPattern_IsReadInLinearTime()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var lines = new ScriptedLines(("compile took 3s", false), (new string('a', 40_000) + "!", false), ("link took 9s", false));

        var result = await new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", temp.Combine("time.log")) with { TimingPatterns = ["^(a+)+$|compile took ([0-9]+)s", "link took ([0-9]+)s"] },
            TestContext.Current.CancellationToken);

        Assert.Equal(["compile took 3s", "9"], result.Timings.Select(timing => timing.Value));
        Assert.DoesNotContain("timing pattern", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, result.ExitCode);
    }

    /// <summary>
    /// A line longer than a line is kept in, carrying a secret where the line is cut, has that secret masked all the same:
    /// cut where the mask says no secret is parted, every piece is masked whole, in the log, in what the phase read and in
    /// its output read back.
    /// </summary>
    [Fact]
    public async Task ASecretInALineTooLongToKeepWhole_IsMaskedWhereverTheLineIsCut()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory(verbose: true);
        const string Secret = "s3cr3t-T0KEN-value";
        const int Piece = 32 * 1024;
        using var cut = ProcessRunner.LinesHandedOnIn(Piece);

        // The secret spans the first place the line would be cut, were it cut where it is full.
        var line = new string('x', Piece - 5) + Secret + new string('y', Piece) + Secret + "z";
        var file = temp.WriteFile("long.txt", "before\n" + line + "\nafter\n");
        var values = new Core.Runners.ActionValues(
            new Core.Platform.EnvironmentVariables(),
            new Core.Platform.EnvironmentVariables { ["TOKEN"] = Secret });

        var result = await Runner(factory).RunAsync(
            Child("print-file", temp.Combine("long.log"), file) with { Mask = values, SuccessPattern = "after" },
            TestContext.Current.CancellationToken);

        var log = await File.ReadAllTextAsync(temp.Combine("long.log"), TestContext.Current.CancellationToken);
        var read = result.Output.Lines().ToList();

        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardOutput.ToString() + factory.StandardError, StringComparison.Ordinal);
        Assert.Equal(values.Redact(line), string.Concat(read.Skip(1).SkipLast(1)));
        Assert.Equal(["before", "after"], [read[0], read[^1]]);
        Assert.All(read, piece => Assert.True(piece.Length <= Piece, $"a piece of {piece.Length} characters"));
        Assert.True(result.Witnessed);
    }

    /// <summary>
    /// A line its mask makes longer than a line is kept in is read as the phase runs in the pieces its log is read back in:
    /// what the phase read of its output and what a later reader of it finds are the same lines.
    /// </summary>
    [Fact]
    public async Task ALineItsMaskLengthensPastALine_IsReadAsItsLogIsReadBack()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        const string Secret = "ab";
        const int Piece = 32 * 1024;
        using var cut = ProcessRunner.LinesHandedOnIn(Piece);

        // Every two characters masked as three: a line exactly as long as a line is kept in comes out half as long again.
        var line = string.Concat(Enumerable.Repeat(Secret, Piece / 2));
        var file = temp.WriteFile("short.txt", line + "\n");
        var values = new Core.Runners.ActionValues(
            new Core.Platform.EnvironmentVariables(),
            new Core.Platform.EnvironmentVariables { ["TOKEN"] = Secret });

        var result = await Runner(factory).RunAsync(
            Child("print-file", temp.Combine("short.log"), file) with { Mask = values },
            TestContext.Current.CancellationToken);

        var read = result.Output.Lines().ToList();

        Assert.Equal(values.Redact(line), string.Concat(read));
        Assert.Equal(2, read.Count);

        // The last lines the phase kept as it ran are those the pieces read back keep, piece for piece.
        var readBack = new LastLinesRing(PhaseResult.TailRoom);

        foreach (var piece in read)
        {
            readBack.Add(piece);
        }

        Assert.Equal(readBack.ToList(), result.LastLines);
    }

    [Fact]
    public async Task ChildOutput_GoesToTheLog_AndToTheConsoleOnlyWhenVerbose()
    {
        using var temp = new TempDirectory();
        var quiet = new HarnessFactory();
        var loud = new HarnessFactory(verbose: true);

        var quietLog = temp.Combine("quiet.log");
        var loudLog = temp.Combine("loud.log");

        await Runner(quiet).RunAsync(Child("echo-args", quietLog, "CHILD-LINE"), TestContext.Current.CancellationToken);
        await Runner(loud).RunAsync(Child("echo-args", loudLog, "CHILD-LINE"), TestContext.Current.CancellationToken);

        Assert.Contains("CHILD-LINE", await File.ReadAllTextAsync(quietLog, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("CHILD-LINE", await File.ReadAllTextAsync(loudLog, TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Progress is one line per leg transition, not a stream of child output.
        Assert.DoesNotContain("CHILD-LINE", quiet.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Contains("CHILD-LINE", loud.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailingExitCode_IsReadFromTheProcess()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("exit", temp.Combine("fail.log"), "7"),
            TestContext.Current.CancellationToken);

        Assert.Equal(7, result.ExitCode);
        Assert.Equal(LegVerdict.Failed, result.Verdict().Verdict);
        Assert.Null(result.Witnessed);
    }

    [Fact]
    public async Task AnHonestPhase_RecordsNoClockStep()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        using var clock = new ClockWatch();

        var result = await Runner(factory).RunAsync(
            Child("echo-args", temp.Combine("clock.log"), "quick") with { ClockStepToleranceMilliseconds = 2000 },
            TestContext.Current.CancellationToken);

        // What this machine's own clock did while the phase ran. On a clock that stepped, the phase
        // rightly records the step - measured in WSL, a run that took 26 seconds instead of a fraction of
        // one - and this case is not the one under test.
        Assert.SkipUnless(clock.Held, $"The phase did not run on an honest clock: {clock.Seen}.");

        // Both readings cover the same window, so on a machine whose clock is honest they agree. The
        // other side of this rule, a clock that steps mid-phase, is the next test, which steps the
        // runner's own wall clock rather than this machine's.
        Assert.False(result.ClockStepped);
        Assert.True(result.ClockDrift < TimeSpan.FromSeconds(1), $"wall and monotonic time disagreed by {result.ClockDrift}");
    }

    /// <summary>
    /// A wall clock that steps while a phase runs - by 25 seconds, as the measured host's does, and
    /// back as well as forward - disagrees with the monotonic clock by the step, and the phase says it
    /// spanned one. What stamps an object during a step can no longer be ordered against anything,
    /// and this is the reading everything downstream of that rests on.
    /// </summary>
    [Theory]
    [InlineData(25)]
    [InlineData(-25)]
    public async Task APhaseTheWallClockStepsDuring_RecordsTheStep(int seconds)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var clock = new SteppingClock();
        var step = TimeSpan.FromSeconds(seconds);

        var result = await new PhaseRunner(new SteppingRunner(clock, step), factory.FileSystem, factory.Output, clock).RunAsync(
            Child("echo-args", temp.Combine("clock.log"), "stepped") with { ClockStepToleranceMilliseconds = 2000 },
            TestContext.Current.CancellationToken);

        Assert.True(result.ClockStepped, $"a step of {step} went unrecorded; the phase measured a drift of {result.ClockDrift}");
        Assert.True(result.ClockDrift >= step.Duration() - TimeSpan.FromSeconds(1), $"a step of {step} measured as {result.ClockDrift}");
    }

    /// <summary>
    /// A phase hands its child the standard input it declares: the child reads it to its end, which
    /// is how a phase's child is driven by what it is given rather than by what is typed at a
    /// terminal nobody is watching.
    /// </summary>
    [Fact]
    public async Task AChildIsGivenTheStandardInputItsPhaseDeclares_AndSeesItsEnd()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("echo-stdin", temp.Combine("input.log")) with
            {
                StandardInput = ChildInput.Of("written into the child's input"),
                SuccessPattern = @"\[written into the child's input\]",
            },
            TestContext.Current.CancellationToken);

        Assert.True(result.Witnessed, "the child did not read back what the phase wrote to it");
        Assert.True(result.Passed);
    }

    /// <summary>
    /// A phase that declares a line callback is handed each line of either stream as it is kept -
    /// masked, as the log holds it - for a reader that takes each line as one answer. A callback
    /// handed the line before the mask would be the one place a secret reached whole.
    /// </summary>
    [Fact]
    public async Task APhaseThatDeclaresALineCallback_IsHandedEachLineAsItIsKept_Masked()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // The callback is raised on the reader threads of the child's streams, so the test's list
        // is guarded as the callback's contract says an implementation must be.
        var gate = new Lock();
        var seen = new List<string>();

        var result = await Runner(factory).RunAsync(
            Child("echo-args", temp.Combine("lines.log"), "plain", "hunter2") with
            {
                Mask = ValuesWithSecret("hunter2"),
                OnLine = line => { lock (gate) { seen.Add(line); } },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        lock (gate)
        {
            Assert.Equal(["[plain]", "[***]"], seen);
        }
    }

    /// <summary>
    /// A phase that declares a wall-clock bound of its own is stopped by it, with a silence bound in
    /// force that never fires or with none, and is said to have passed that bound - never to have
    /// hung, which a phase stopped by its clock while a silence bound stood beside it was once said
    /// to: a child that says nothing and never ends is bounded by what asked for it, not by a guess
    /// about how long its work should take.
    /// </summary>
    [Theory]
    [InlineData(60)]
    [InlineData(0)]
    public async Task APhaseThatDeclaresAWallClockBound_IsStoppedByIt_AndSaysThatBound(int stallSeconds)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var result = await Runner(factory).RunAsync(
            Child("sleep", temp.Combine("bound.log"), "600000") with
            {
                Timeout = TimeSpan.FromSeconds(2),

                // Where one is given, a silence bound far past the wall-clock one, so the test proves
                // it is the wall-clock bound that stops the child and not the silence machinery.
                StallSeconds = stallSeconds,
            },
            TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(PhaseStop.WallClock, result.Stopped);
        Assert.False(result.Passed);
        Assert.Equal(
            (LegVerdict.Failed, "build passed its own wall-clock bound and was stopped"),
            (result.Verdict().Verdict, result.Verdict().Detail));
    }

    /// <summary>
    /// A phase's verdict names the bound that stopped it, whatever else was in force: the silence
    /// bound as a hang, with its seconds, and the phase's own clock as that - with a silence bound
    /// beside it or without one - so a phase stopped by its clock is never said to have hung.
    /// </summary>
    [Theory]
    [InlineData(PhaseStop.Silence, 60, "build hung: no output for 60s")]
    [InlineData(PhaseStop.WallClock, 60, "build passed its own wall-clock bound and was stopped")]
    [InlineData(PhaseStop.WallClock, 0, "build passed its own wall-clock bound and was stopped")]
    public void AStoppedPhasesVerdict_NamesTheBoundThatStoppedIt(PhaseStop stopped, int stallSeconds, string detail)
    {
        var phase = new PhaseResult(
            "win-msvc-release", "build", -1, stopped, stallSeconds, null, TimeSpan.Zero, TimeSpan.Zero, false, [], "build.log", PhaseOutput.Of(string.Empty));

        Assert.Equal(ReachedVerdict.Of(LegVerdict.Failed, detail), phase.Verdict());
    }

    /// <summary>
    /// A line callback that throws stops none of what the phase keeps: every line is still logged -
    /// and so read by the witness and counted against the silence bound, which each line is as it is
    /// logged - the log ends with its exit line, and what the callback raised first is raised once
    /// the phase has ended. Let through, it stopped the log where the callback failed and left it
    /// without its exit line, the witness and the silence clock stopped with it.
    /// </summary>
    [Fact]
    public async Task ALineCallbackThatThrows_LeavesTheLogWhole_AndIsRaisedOnceThePhaseHasEnded()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var log = temp.Combine("callback.log");
        var lines = new ScriptedLines(("first", false), ("second", false), ("third", true));
        var handed = 0;

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => new PhaseRunner(lines, factory.FileSystem, factory.Output).RunAsync(
            Child("exit", log) with
            {
                OnLine = line =>
                {
                    handed++;
                    throw new InvalidOperationException($"the reader could not take '{line}'");
                },
            },
            TestContext.Current.CancellationToken));

        Assert.Equal("the reader could not take 'first'", raised.Message);

        // Handed the first line alone: a callback that failed is handed nothing more.
        Assert.Equal(1, handed);
        Assert.True(lines.Finished, "the child was not left to end");

        var kept = await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken);

        Assert.Equal(["first", "second", "third"], kept[3..^1]);
        Assert.StartsWith("# exit 0 after ", kept[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// What a phase says beside its log that cannot be told - the output failing - stops none of what the phase keeps: the
    /// echo of its child's output ends at the line that could not be, on that stream alone - its error output echoed on until
    /// a line of it cannot be either (Echoes) - every line still logged, its other lines - the warning of a process holding
    /// its output, what giving its slot back says - are each still tried, the log ends with its exit line, the slot is given
    /// back, and every failure is raised together once the phase has ended, a place the walk could not see past - what giving
    /// the slot back met - above the lines, the lines in the order tried (PhaseRunner.LinesSaid), each carried with what it
    /// was, the slot's told apart (UntoldLines.Of), the same failure said once.
    /// Red where one raised as it is met: the log stopped at the line echoed, or the warning's failure ending the phase
    /// before its exit line; where only the first is raised, the place dropped; and where one stream's failure ends the
    /// other's echo, or its echo goes on past it.
    /// </summary>
    [Fact]
    public async Task LinesAPhaseCannotTell_LeaveItsLogWhole_AndAreRaisedTogetherOnceItHasEnded()
    {
        using var temp = new TempDirectory();
        var log = temp.Combine("untold.log");
        var lines = new ScriptedLines(("first", false), ("second", false), ("third", true), ("fourth", true), ("fifth", false), ("sixth", true))
        {
            Held = "a process it left running holds its output",
        };
        var unwritable = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(
            new HarnessFactory(verbose: true).Output,
            line => line is "second" or "fourth" or "win-msvc-release: a process it left running holds its output",
            unwritable);
        var place = new UntoldPathException("/state/slots.process.json", "/state", UntoldPast.Why);
        var returned = 0;
        var slot = Admission.Lent(
            new AdmissionFact(true, 0),
            () =>
            {
                returned++;
                throw place;
            });

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => new PhaseRunner(lines, new HarnessFactory().FileSystem, output).RunAsync(
            Child("exit", log) with { ProcessSlot = _ => Task.FromResult<Admission?>(slot) },
            TestContext.Current.CancellationToken));

        Assert.Equal([place, unwritable], KnownCauses.EachKept(raised));
        Assert.Same(place, KnownCauses.PlaceAmong(raised));
        Assert.Equal(
            [
                new UntoldLine("what giving its process slot back said", place, Slot: true),
                new UntoldLine("line 2 of what 'build' printed, echoed no further, each line in its log 'untold.log'", unwritable, Slot: false),
                new UntoldLine("line 4 of what 'build' printed to its error output, echoed no further, each line in its log 'untold.log'", unwritable, Slot: false),
                new UntoldLine("'win-msvc-release: a process it left running holds its output'", unwritable, Slot: false),
            ],
            UntoldLines.Of(raised));
        Assert.Equal(["second", "fourth", "win-msvc-release: a process it left running holds its output"], output.Untold);
        Assert.Equal(["first", "third"], output.Told);
        Assert.Equal(1, returned);
        Assert.True(lines.Finished, "the child was not left to end");

        var kept = await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken);

        Assert.Equal(["first", "second", "third", "fourth", "fifth", "sixth"], kept[3..^1]);
        Assert.StartsWith("# exit 0 after ", kept[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A phase whose request takes the lines that could not be told is answered as it would have been: each handed to it
    /// with why, in the order they were said, once the phase has ended - what giving its slot back says, the last - the line
    /// echoed named by its place in the log, never by its words; and one that did not start, what could not be told handed on
    /// all the same beside its own end (PhaseRequest.Unsaid). Red where one of them ends the phase.
    /// </summary>
    [Fact]
    public async Task LinesAPhaseCannotTell_AreHandedToARequestThatTakesThem_AndThePhaseAnswersItsResult()
    {
        using var temp = new TempDirectory();
        var lines = new ScriptedLines(("first", false), ("second", false), ("third", true)) { Held = "a process it left running holds its output" };
        var unwritable = new IOException("There is not enough space on the disk.");
        var slotsLine = new InvalidOperationException("the slot's line could not be told.");
        var output = new UntellableOutput(
            new HarnessFactory(verbose: true).Output,
            line => line is "second" or "win-msvc-release: a process it left running holds its output",
            unwritable);
        var unsaid = new List<(string Said, Exception Why)>();
        var phases = new PhaseRunner(lines, new HarnessFactory().FileSystem, output);
        var request = Child("exit", temp.Combine("untold.log")) with
        {
            ProcessSlot = _ => Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => throw slotsLine)),
            Unsaid = (said, why) => unsaid.Add((said, why)),
        };

        var result = await phases.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.Passed);
        Assert.Equal(
            [
                ("line 2 of what 'build' printed, echoed no further, each line in its log 'untold.log'", unwritable),
                ("'win-msvc-release: a process it left running holds its output'", unwritable),
                ("what giving its process slot back said", slotsLine),
            ],
            unsaid);

        var stopped = new OperationCanceledException("the leg was stopped");

        unsaid.Clear();

        Assert.Same(stopped, await Assert.ThrowsAsync<OperationCanceledException>(() => phases.RunAsync(
            request with { LogFile = temp.Combine("stopped.log"), Starting = (_, _) => throw stopped },
            TestContext.Current.CancellationToken)));
        Assert.Equal([("what giving its process slot back said", slotsLine)], unsaid);

        // Where nobody takes them, beside the end, which is kept as it came.
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => phases.RunAsync(
            request with { LogFile = temp.Combine("raised.log"), Unsaid = null, Starting = (_, _) => throw stopped },
            TestContext.Current.CancellationToken));

        Assert.Equal(new KnownCauses.EndBeside(stopped, slotsLine), KnownCauses.KeptBeside(raised));
    }

    /// <summary>
    /// What a phase's own files do not hold is handed to a request that takes what could not be told, once each file, with
    /// why, from the first that could not be written - the log's directory, its making, its header, a line, how the phase
    /// ended or its closing alone, the log of its error output and its timing record - and its child runs to its end all the same, the result
    /// its own, its last lines read as they came; what a file does not hold is never read short, but said unread. A request
    /// that takes none has it raised, as it came (PhaseRequest.Unsaid). Red where such a failure ends the phase, or is
    /// said of every write after it.
    /// </summary>
    [Theory]
    [InlineData("directory", "what 'build' printed, which its log 'full.log' does not hold")]
    [InlineData("open", "what 'build' printed, which its log 'full.log' does not hold")]
    [InlineData("header", "what 'build' printed, which its log 'full.log' does not hold")]
    [InlineData("line", "what 'build' printed from its line 2 on, which its log 'full.log' does not hold")]
    [InlineData("end", "how 'build' ended, which its log 'full.log' does not hold")]
    [InlineData("close", "how 'build' ended, which its log 'full.log' does not hold")]
    [InlineData("errors", "what 'build' printed, which the log of its error output '{errors}' does not hold")]
    [InlineData("stamps", "when 'build' printed its lines, which its stamp record '{stamps}' does not hold")]
    [InlineData("timings", "what the timing patterns of 'build' matched, which its timing record '{timings}' does not hold")]
    public async Task WhatAPhasesFilesDoNotHold_IsHandedToARequestThatTakesIt_AndItsChildRunsAllTheSame(string unwritten, string said)
    {
        using var temp = new TempDirectory();
        var log = temp.Combine("logs", "full.log");
        var full = new IOException("There is not enough space on the disk.");
        var file = unwritten switch
        {
            "errors" => PhaseLogs.ErrorsOf(log),
            "timings" => PhaseTimings.RecordOf(log),
            "stamps" => PhaseLogs.ClockOf(log),
            _ => log,
        };

        // The header's three lines, then the child's three, each a write of its own, then how it ended.
        int? writes = unwritten switch
        {
            "header" => 0,
            "line" => 4,
            "end" => 6,
            _ => null,
        };

        var unsaid = new List<(string Said, Exception Why)>();
        var request = Child("exit", log) with
        {
            ErrorsApart = true,
            TimingPatterns = ["ir"],
            Unsaid = (line, why) => unsaid.Add((line, why)),
        };

        PhaseRunner Runs(ScriptedLines child)
            => new(child, new UnwritableFiles(new HarnessFactory().FileSystem, path => path == file, full, writes, unmade: unwritten == "directory", unclosed: unwritten == "close"), new HarnessFactory().Output);

        var lines = new ScriptedLines(("first", false), ("second", false), ("third", true));
        var result = await Runs(lines).RunAsync(request, TestContext.Current.CancellationToken);
        var expected = said.Replace("{errors}", Path.GetFileName(PhaseLogs.ErrorsOf(log)), StringComparison.Ordinal)
            .Replace("{stamps}", Path.GetFileName(PhaseLogs.ClockOf(log)), StringComparison.Ordinal)
            .Replace("{timings}", Path.GetFileName(PhaseTimings.RecordOf(log)), StringComparison.Ordinal);

        Assert.True(lines.Finished, "the child was not run to its end");
        Assert.True(result.Passed);
        Assert.Equal(["first", "second", "third"], result.LastLines);

        // With no directory for it, none of them can be made: each is said, the log first.
        Assert.Equal((expected, full), unsaid[0]);

        if (unwritten != "directory")
        {
            Assert.Single(unsaid);
        }

        // One whose closing alone failed took every line, read back from it as it stands.
        if (file == log && unwritten != "close")
        {
            Assert.Throws<PhaseOutputUnreadException>(() => result.Output.Lines().ToList());
        }
        else
        {
            Assert.Equal(["first", "second", "third"], result.Output.Lines());
        }

        if (unwritten is "timings" or "directory")
        {
            Assert.Throws<InvalidDataException>(() => result.Timings.ToList());
        }
        else
        {
            Assert.Equal(["ir", "ir"], result.Timings.Select(mark => mark.Text));
        }

        // Its stamps are no evidence of it, so their failure is never its own (ARefusedStampWrite_IsSaidOnce_AndThePhaseGoesOn).
        if (unwritten == "stamps")
        {
            return;
        }

        // Where nobody takes it, it is the phase's own failure, raised as it came.
        Assert.Same(full, await Assert.ThrowsAsync<IOException>(() => Runs(new ScriptedLines(("first", false), ("second", false), ("third", true)))
            .RunAsync(request with { Unsaid = null }, TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// Every write to a phase's log has one stamp: where in the log it ended, and the monotonic clock once it was made - the
    /// header one write of three lines, then each line of the child, then how the phase ended. A header argument that holds
    /// a line feed moves no later line off its own stamp. Red where a write goes unstamped, is stamped by where it began, or
    /// is counted by lines.
    /// </summary>
    [Fact]
    public async Task EveryWriteToTheLog_HasOneStamp_OfWhereItEndedAndWhen()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var clock = new ManualClock();
        var log = temp.Combine("build.log");
        var request = Child("exit", log);

        await new PhaseRunner(new TickingLines(clock, "first", "second"), factory.FileSystem, factory.Output, clock).RunAsync(
            request with { Arguments = [.. request.Arguments, "two\nlines"] },
            TestContext.Current.CancellationToken);

        var bytes = await File.ReadAllBytesAsync(log, TestContext.Current.CancellationToken);
        var text = System.Text.Encoding.UTF8.GetString(bytes);

        long At(string line) => System.Text.Encoding.UTF8.GetByteCount(text[..text.IndexOf(line, StringComparison.Ordinal)]);

        var stamps = await File.ReadAllBytesAsync(PhaseLogs.ClockOf(log), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                (At("first"), 0),
                (At("second"), TimeSpan.TicksPerSecond),
                (At("# exit"), 3 * TimeSpan.TicksPerSecond),
                (bytes.Length, 3 * TimeSpan.TicksPerSecond),
            ],
            stamps.Chunk(PhaseClock.Size).Select(stamp => (BitConverter.ToInt64(stamp, 0), BitConverter.ToInt64(stamp, 8))));

        using var read = PhaseClock.Open(factory.FileSystem, PhaseLogs.ClockOf(log), clock);

        Assert.Equal(
            [0, 0, 0, TimeSpan.TicksPerSecond, 3 * TimeSpan.TicksPerSecond],
            new[] { "# leg", "lines", "# started", "first", "second" }.Select(line => read.StampOf(At(line))?.Ticks));
    }

    /// <summary>
    /// A stamp record that cannot be made, or that takes no more, is said once and ends nothing: the phase passes, its log
    /// whole, and nothing is raised though its request takes no such line. Red where the failure is the phase's, or is said
    /// of each line after it.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public async Task ARefusedStampWrite_IsSaidOnce_AndThePhaseGoesOn(int? writes)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var log = temp.Combine("build.log");
        var files = new UnwritableFiles(factory.FileSystem, path => path == PhaseLogs.ClockOf(log), new IOException("There is not enough space on the disk."), writes);

        var result = await new PhaseRunner(new ScriptedLines(("first", false), ("second", false), ("third", false)), files, factory.Output)
            .RunAsync(Child("exit", log), TestContext.Current.CancellationToken);

        Assert.True(result.Passed);
        Assert.Equal(["first", "second", "third"], result.Output.Lines());

        const string Said = "win-msvc-release: when 'build' printed its lines, which its stamp record 'build.clock' does not hold: There is not enough space on the disk.";

        Assert.Single(Lines(factory.StandardError.ToString()), line => line.Contains(Said, StringComparison.Ordinal));
        Assert.Single(Lines(factory.StandardError.ToString()));
    }

    /// <summary>
    /// A log that stopped taking lines is stamped no further: its last stamp is of the last write it took whole. Red where a
    /// line it does not hold is stamped as one it does.
    /// </summary>
    [Fact]
    public async Task ALogThatTakesNoMore_IsStampedNoFurther()
    {
        using var temp = new TempDirectory();
        var log = temp.Combine("full.log");
        var phases = new PhaseRunner(
            new ScriptedLines(("first", false), ("second", false), ("third", false)),
            new UnwritableFiles(new HarnessFactory().FileSystem, path => path == log, new IOException("There is not enough space on the disk."), writes: 4),
            new HarnessFactory().Output);

        await phases.RunAsync(Child("exit", log) with { Unsaid = (_, _) => { } }, TestContext.Current.CancellationToken);

        var stamps = await File.ReadAllBytesAsync(PhaseLogs.ClockOf(log), TestContext.Current.CancellationToken);

        Assert.Equal(2 * PhaseClock.Size, stamps.Length);
        Assert.Equal(new FileInfo(log).Length, BitConverter.ToInt64(stamps, PhaseClock.Size));
    }

    /// <summary>A runner whose child prints its first line after a second, its next two seconds after that, each a second later than the last, and exits 0.</summary>
    private sealed class TickingLines(ManualClock clock, params string[] lines) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();

            for (var index = 0; index < lines.Length; index++)
            {
                clock.Advance(TimeSpan.FromSeconds(index + 1));
                request.OnOutputLine?.Invoke(lines[index]);
            }

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A line not echoed is said with each line of the output in the log only where the log holds every one: beside a log
    /// that filled after it, the two are said, neither for the other. Red where the echo's still says the log holds it all.
    /// </summary>
    [Fact]
    public async Task ALineNotEchoed_IsSaidToBeInTheLog_OnlyWhereTheLogHoldsEveryLine()
    {
        using var temp = new TempDirectory();
        var log = temp.Combine("full.log");
        var full = new IOException("There is not enough space on the disk.");
        var closed = new IOException("The pipe is being closed.");
        var unsaid = new List<(string Said, Exception Why)>();
        var output = new UntellableOutput(new HarnessFactory(verbose: true).Output, line => line == "second", closed);
        var phases = new PhaseRunner(
            new ScriptedLines(("first", false), ("second", false), ("third", true)),
            new UnwritableFiles(new HarnessFactory().FileSystem, path => path == log, full, writes: 5),
            output);

        await phases.RunAsync(Child("exit", log) with { Unsaid = (line, why) => unsaid.Add((line, why)) }, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("line 2 of what 'build' printed, echoed no further", closed),
                ("what 'build' printed from its line 3 on, which its log 'full.log' does not hold", full),
            ],
            unsaid);
    }

    /// <summary>
    /// A phase that declares whole lines is handed each line whole, however long: a reader that
    /// takes each line as one answer entire - a line of it is one answer - must not be handed a
    /// piece of one, which is what a line past the runner's own line bound would otherwise arrive
    /// as.
    /// </summary>
    [Fact]
    public async Task APhaseThatDeclaresWholeLines_IsHandedEachLineWholeHoweverLong()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // The callback is raised on the reader threads of the child's streams, so the test's list
        // is guarded as the callback's contract says an implementation must be.
        var gate = new Lock();
        var seen = new List<string>();

        var result = await Runner(factory).RunAsync(
            Child("flood", temp.Combine("whole.log"), "0", "0", "40000") with
            {
                WholeLines = true,
                OnLine = line => { lock (gate) { seen.Add(line); } },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);

        lock (gate)
        {
            var line = Assert.Single(seen);
            Assert.Equal(new string('g', 40000), line);
        }
    }

    /// <summary>The mask of a phase carrying one secret, for a test of what a line callback is handed.</summary>
    private static ActionValues ValuesWithSecret(string secret)
        => new(
            new Core.Platform.EnvironmentVariables(),
            new Core.Platform.EnvironmentVariables { ["credential"] = secret });

    private static PhaseRunner Runner(HarnessFactory factory)
        => new(factory.ProcessRunner, factory.FileSystem, factory.Output);

    /// <summary>What was written, as its lines, without the ending the last one closes with.</summary>
    private static string[] Lines(string written) => written.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    /// <summary>
    /// A runner that prints <paramref name="count"/> lines, each made by <paramref name="line"/> as it is printed - never held
    /// all at once - on standard error where it says so and standard output otherwise, and exits 0.
    /// </summary>
    private sealed class GeneratedLines(int count, Func<int, (string Line, bool Error)> line) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();

            for (var index = 0; index < count; index++)
            {
                var (text, error) = line(index);
                (error ? request.OnErrorLine : request.OnOutputLine)?.Invoke(text);
            }

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>A runner whose child exits 0 having said nothing, and left a process running that holds its output, as <paramref name="held"/> says.</summary>
    private sealed class HeldRunner(string held) : IProcessRunner
    {
        /// <summary>What the child's end could not reach or end, as the result says it; none where it reached everything.</summary>
        public string? Unreached { get; init; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false) { OutputHeld = held, Uncontained = Unreached });
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A runner whose caller stops the child once it has started: the caller's own token cancelled, and the stop thrown
    /// carrying what it could not reach or end, as the real runner throws it where its caller gave up.
    /// </summary>
    private sealed class StoppedRunner(string unreached, CancellationTokenSource caller) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();
            await caller.CancelAsync();

            throw new ProcessStoppedException(unreached, caller.Token);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// While the work a phase is part of holds a watch, the phase tells it as it begins, its log open - and whether its log and
    /// its stamps are its own - and as it ends: the code its program ended in, and, of one its caller stopped, that it was cut.
    /// One that never began is told of neither way, and a phase outside that work tells nobody.
    /// </summary>
    [Fact]
    public async Task APhase_TellsTheWatchOfItsWork_AsItBeginsAndAsItEnds()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        using var caller = new CancellationTokenSource();
        var watch = new PhasesHeard();
        var token = TestContext.Current.CancellationToken;

        using (PhaseWatch.Enter(watch))
        {
            await Runner(factory).RunAsync(Child("exit", temp.Combine("build.log"), "3"), token);
            Assert.StartsWith("# exit 3 after ", File.ReadAllText(temp.Combine("build.log"))[(int)watch.From..], StringComparison.Ordinal);
            await Assert.ThrowsAsync<ProcessStoppedException>(() => new PhaseRunner(new StoppedRunner("a process of it still runs", caller), factory.FileSystem, factory.Output)
                .RunAsync(Child("exit", temp.Combine("test.log")) with { Phase = "test" }, caller.Token));
            await Assert.ThrowsAsync<HarnessException>(() => Runner(factory).RunAsync(Child("exit", temp.Combine("run.log")) with { Phase = "run", SuccessPattern = " " }, token));
        }

        var after = await Runner(factory).RunAsync(Child("exit", temp.Combine("after.log"), "0") with { Phase = "after" }, token);

        Assert.Equal(0, after.ExitCode);
        Assert.Equal(["build began: logged True, stamped True", "build ended: 3, None", "test began: logged True, stamped True", "test cut"], watch.Said);
        Assert.Null(PhaseWatch.Current);
    }

    /// <summary>
    /// The line that closes a phase's log is told by its form from any other a program prints, whatever it ended in and however
    /// long it ran.
    /// </summary>
    [Theory]
    [InlineData(0, 1.25, "# exit 0 after 00:00:01.2500000")]
    [InlineData(-1073741819, 90000, "# exit -1073741819 after 1.01:00:00")]
    [InlineData(null, 0, "# exit (stopped) after 00:00:00")]
    public void TheLineThatClosesALog_IsToldByItsForm(int? exitCode, double seconds, string line)
    {
        Assert.Equal(line, PhaseExitLine.Of(exitCode, TimeSpan.FromSeconds(seconds)));
        Assert.True(PhaseExitLine.Is(line));
        Assert.False(PhaseExitLine.Is(line + " of it"));
        Assert.False(PhaseExitLine.Is("#" + line));
    }

    /// <summary>
    /// A phase whose stamps could not be made, and one whose log could not, tell the watch so as they begin: what an earlier
    /// phase left at their place is none of theirs.
    /// </summary>
    [Theory]
    [InlineData("build.clock", "build began: logged True, stamped False")]
    [InlineData("build.log", "build began: logged False, stamped True")]
    public async Task APhase_TellsItsWatchWhichOfItsFilesAreItsOwn(string refused, string said)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var watch = new PhasesHeard();
        var files = new RefusesToMake(factory.FileSystem, temp.Combine(refused));

        using (PhaseWatch.Enter(watch))
        {
            await new PhaseRunner(factory.ProcessRunner, files, factory.Output).RunAsync(
                Child("exit", temp.Combine("build.log"), "0") with { Unsaid = (_, _) => { } }, TestContext.Current.CancellationToken);
        }

        Assert.Equal([said, "build ended: 0, None"], watch.Said);
    }

    /// <summary>A watch of a leg's phases, saying what it is told, in order.</summary>
    private sealed class PhasesHeard : IPhaseWatch
    {
        public List<string> Said { get; } = [];

        public void Began(PhaseRequest request, bool logged, bool stamped, long from)
        {
            Said.Add($"{request.Phase} began: logged {logged}, stamped {stamped}");
            From = from;
        }

        /// <summary>Where the lines of the phase that began last begin in its log.</summary>
        public long From { get; private set; }

        public void Ended(PhaseRequest request, int? exitCode, PhaseStop stopped, TimeSpan took) => Said.Add($"{request.Phase} ended: {exitCode}, {stopped}");

        public void Cut(PhaseRequest request) => Said.Add($"{request.Phase} cut");
    }

    /// <summary>The file system, but that <paramref name="refused"/> is never made.</summary>
    private sealed class RefusesToMake(IFileSystem inner, string refused) : PassThroughFileSystem(inner)
    {
        public override Stream OpenToWrite(string path) => path == refused ? throw new IOException("There is not enough space on the disk.") : base.OpenToWrite(path);
    }

    /// <summary>A phase that runs this assembly as a child, exactly as the process tests do.</summary>
    private static PhaseRequest Child(string mode, string logFile, params string[] arguments)
    {
        var request = TestHost.ChildRequest(mode, arguments);

        return new PhaseRequest
        {
            Leg = "win-msvc-release",
            Phase = "build",
            FileName = request.FileName,
            Arguments = request.Arguments,
            Environment = request.Environment,
            LogFile = logFile,
        };
    }

    /// <summary>
    /// A runner that prints <paramref name="lines"/>, each on standard error where it says so and standard output otherwise,
    /// and exits 0 having kept none of them, as the real runner keeps no more than a stream's end of what its caller reads.
    /// </summary>
    private sealed class ScriptedLines(params (string Line, bool Error)[] lines) : IProcessRunner
    {
        /// <summary>Whether every line was printed and the child ended.</summary>
        public bool Finished { get; private set; }

        /// <summary>The request last run.</summary>
        public ProcessRequest? Asked { get; private set; }

        /// <summary>What a process the child left running holds, as the result says it; null where its output ended with it.</summary>
        public string? Held { get; init; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            Asked = request;
            request.OnStarted?.Invoke();

            foreach (var (line, error) in lines)
            {
                (error ? request.OnErrorLine : request.OnOutputLine)?.Invoke(line);
            }

            Finished = true;

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false) { OutputHeld = Held });
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A runner that starts, steps <paramref name="clock"/> by <paramref name="step"/> while it runs,
    /// and exits 0 having said nothing.
    /// </summary>
    private sealed class SteppingRunner(SteppingClock clock, TimeSpan step) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();
            clock.Step(step);

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A runner that takes <paramref name="launch"/> to get the child running and then finishes at
    /// once, so what the bound sees is a slow start rather than a silent child.
    /// </summary>
    private sealed class SlowToStartRunner(TimeSpan launch, TimeProvider clock) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            var watch = Stopwatch.StartNew();

            await Task.Delay(launch, clock, cancellationToken);
            request.OnStarted?.Invoke();

            const string Line = "done";
            request.OnOutputLine?.Invoke(Line);

            return new ProcessResult(0, Line + "\n", string.Empty, watch.Elapsed, TimedOut: false);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A runner that emits lines at a fixed cadence, so the stall bound can be measured against
    /// output that keeps arriving rather than against a child whose timing the machine decides.
    /// </summary>
    /// <param name="gap">How long between lines.</param>
    /// <param name="lines">How many lines to write.</param>
    /// <param name="clock">What the time between them is counted by.</param>
    private sealed class PacedRunner(TimeSpan gap, int lines, TimeProvider clock) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            var captured = new StringBuilder();
            var watch = Stopwatch.StartNew();

            // As the real runner does, and before any line: without it this stands for a runner
            // that never reports the start, which is a different thing to measure.
            request.OnStarted?.Invoke();

            try
            {
                for (var index = 0; index < lines; index++)
                {
                    await Task.Delay(gap, clock, cancellationToken);

                    var line = $"line {index}";
                    captured.Append(line).Append('\n');
                    request.OnOutputLine?.Invoke(line);
                }
            }
            catch (OperationCanceledException)
            {
                // What the real runner reports when it stopped the child: the exit code is
                // meaningless and the phase is marked as stopped.
                return new ProcessResult(-1, captured.ToString(), string.Empty, watch.Elapsed, TimedOut: true);
            }

            return new ProcessResult(0, captured.ToString(), string.Empty, watch.Elapsed, TimedOut: false);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A runner whose run, once its caller stops it, raises what the process runner raises for a caller-stopped run whose
    /// line handler failed: the stop first, <c>failed</c> beside it.
    /// </summary>
    private sealed class StoppedBesideRunner(Exception failed) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.OnStarted?.Invoke();

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw KnownCauses.Together([new ProcessStoppedException(cancellationToken), failed]);
            }

            throw new InvalidOperationException("the run ended without its caller's stop");
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
