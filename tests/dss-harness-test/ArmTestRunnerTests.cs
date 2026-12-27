using System.Diagnostics;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// One whole run of a test binary in a worker, against a child whose output, report and timing this test controls: told
/// where to write its report, which is read once it ends - never one an earlier run left - stopped past its bound or as
/// hung, each said as what it was, and its diagnostic read from what it printed, a line at a time.
/// </summary>
public sealed partial class ArmTestRunnerTests
{
    /// <summary>A report of two cases, one red.</summary>
    private const string Report = "<testsuites><testsuite name=\"Fixture\"><testcase classname=\"Fixture\" name=\"Charge\"><failure message=\"red\"/></testcase>"
        + "<testcase classname=\"Fixture\" name=\"Depth\"/></testsuite></testsuites>";

    /// <summary>
    /// The run is told where to write its report, among the arm's records, which is read once it ends, with what it
    /// exited; its output is kept beside the report.
    /// </summary>
    [Fact]
    public async Task ARun_WritesItsReportWhereItIsTold_AndItIsReadWithItsExit()
    {
        using var temp = new TempDirectory();
        var records = temp.Combine("arms", "charge-bound");

        var result = await RunAsync(Child("write-file", records, "{report}", Report));

        Assert.Equal(0, result.Run.ExitCode);
        Assert.True(result.Run.Report.Written);
        Assert.Equal(["Fixture.Charge"], result.Run.Report.Read?.Reds);
        Assert.Equal(2, result.Run.Report.Read?.Ran);
        Assert.True(File.Exists(Path.Combine(records, ArmTestRunner.ReportFileName)));
        Assert.True(File.Exists(Path.Combine(records, ArmTestRunner.PhaseName + ".log")));
        Assert.Null(result.Run.PastBound);
        Assert.Null(result.Run.StalledAfterSeconds);
        Assert.True(result.Duration > TimeSpan.Zero);
    }

    /// <summary>
    /// The run's log is named, in the arm's records, as every phase's log is named in a leg's: what lists the logs of
    /// those records finds it, with its phase.
    /// </summary>
    [Fact]
    public async Task ARunsLog_IsNamedAmongItsRecords_AsAPhasesLogIsNamedAmongALegs()
    {
        using var temp = new TempDirectory();
        var records = new LegRecords(temp.Path, "native").Under(MutationRecords.ArmsDirectory, "charge-bound");

        await RunAsync(Child("write-file", records, "{report}", Report));

        Assert.Equal(
            [new PhaseLogFile(ArmTestRunner.PhaseName, PhaseLogs.In(records, ArmTestRunner.PhaseName))],
            new LegRecords(Path.GetDirectoryName(records)!, "charge-bound").Logs(new HarnessFactory().FileSystem));
    }

    /// <summary>A report an earlier run left is removed before the run starts: a run that writes none is never judged by it.</summary>
    [Fact]
    public async Task AReportAnEarlierRunLeft_IsRemovedBeforeTheRun()
    {
        using var temp = new TempDirectory();
        var records = temp.Combine("arms", "charge-bound");
        var left = temp.WriteFile(Path.Combine("arms", "charge-bound", ArmTestRunner.ReportFileName), Report);

        var result = await RunAsync(Child("exit", records, "3"));

        Assert.Equal(3, result.Run.ExitCode);
        Assert.Same(RunReport.None, result.Run.Report);
        Assert.False(File.Exists(left));
    }

    /// <summary>A report written that is no report is said as written, and read as none, with why it is none.</summary>
    [Fact]
    public async Task AReportThatIsNoReport_IsWrittenAndNone_AndWhyIsSaid()
    {
        using var temp = new TempDirectory();

        var result = await RunAsync(Child("write-file", temp.Combine("arms", "charge-bound"), "{report}", "Segmentation fault"));

        Assert.True(result.Run.Report.Written);
        Assert.Null(result.Run.Report.Read);
        Assert.StartsWith("it is no XML: ", result.Run.Report.Problem, StringComparison.Ordinal);
        Assert.Null(result.Run.Report.Unread);
    }

    /// <summary>
    /// A report that is there and cannot be read is read again: one another program holds as the run ends,
    /// <see cref="ArmTestRunner.ReadRetry"/> apart for as long as the hold lasts, and read as it is once let go; one refused
    /// otherwise - a right this user lacks - once more, and said, where that read meets the same refusal on the file as it
    /// stands, as written and unread, with why, never as no report, which would be a finding about the binary - and so where
    /// this user may not look at it either, its directory closed to them too. Red where that look ends the arm (ArmTestRunner.Standing).
    /// </summary>
    /// <param name="heldFor">How many reads of it are refused.</param>
    /// <param name="denied">Whether they are refused for a right this user lacks, else for another process's hold.</param>
    /// <param name="unlooked">Whether a look at how it stands is refused too.</param>
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(int.MaxValue, true, false)]
    [InlineData(int.MaxValue, true, true)]
    public async Task AReportThatCannotBeReadFromItsFile_IsReadAgain_AndSaidAsUnread_NeverAsNoReport(int heldFor, bool denied, bool unlooked)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var held = new HeldReport(harness.FileSystem, heldFor, denied, unlooked);
        var clock = new JumpingClock();

        var result = await RunAsync(Child("write-file", temp.Combine("arms", "charge-bound"), "{report}", Report), fileSystem: held, clock: clock);

        Assert.True(result.Run.Report.Written);
        Assert.Null(result.Run.Report.Problem);

        if (denied)
        {
            // The second read met the first's refusal on a file that did not change, which a third would only meet again.
            Assert.Equal([ArmTestRunner.ReadRetry], clock.Waits);
            Assert.Null(result.Run.Report.Read);
            Assert.Equal("'report.xml' is held by another process", result.Run.Report.Unread);
            Assert.Equal(2, held.Reads);
        }
        else
        {
            // Waited between two reads, each time as long: what holds a report lets go within moments, never at once.
            Assert.Equal(Enumerable.Repeat(ArmTestRunner.ReadRetry, heldFor), clock.Waits);
            Assert.Equal(["Fixture.Charge"], result.Run.Report.Read?.Reds);
            Assert.Null(result.Run.Report.Unread);
            Assert.Equal(heldFor + 1, held.Reads);
        }
    }

    /// <summary>
    /// A report another program holds is read again for as long as the hold lasts, never a count of tries of the code's
    /// own: held through a thousand reads, it is read on the thousand and first, and the wait is told by the report's
    /// name as it begins. Red with the five reads put back.
    /// </summary>
    [Fact]
    public async Task AHeldReportXml_IsRetriedWhileHeld()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var held = new HeldReport(harness.FileSystem, heldFor: 1000, denied: false);
        var clock = new JumpingClock();
        var told = new List<string>();
        var request = Child("write-file", temp.Combine("arms", "charge-bound"), "{report}", Report) with { Told = wait => told.Add(wait.Line()) };

        var result = await RunAsync(request, fileSystem: held, clock: clock);

        Assert.Equal(["Fixture.Charge"], result.Run.Report.Read?.Reds);
        Assert.Null(result.Run.Report.Unread);
        Assert.Equal(1001, held.Reads);
        Assert.Equal(1000, clock.Waits.Count);
        Assert.All(clock.Waits, wait => Assert.Equal(ArmTestRunner.ReadRetry, wait));
        Assert.StartsWith($"waits for the report '{Path.Combine(temp.Combine("arms", "charge-bound"), ArmTestRunner.ReportFileName)}' to be read: another program holds it", told[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// A report another program holds, read by a run handed no stop of its own, is waited for until the stop of the work the
    /// run is made for (<see cref="FileHolds.StoppedBy"/>), and no further: ended by it as a stop, after the one read a stop
    /// never keeps from being made.
    /// </summary>
    [Fact]
    public async Task AHeldReport_IsWaitedForUntilTheWorksStop_WhereTheRunIsHandedNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var held = new HeldReport(harness.FileSystem, heldFor: 3, denied: false);
        using var stop = new CancellationTokenSource();
        var request = Child("write-file", temp.Combine("arms", "charge-bound"), "{report}", Report) with { Told = _ => stop.Cancel() };
        Task<ArmRunResult> running;

        using (FileHolds.StoppedBy(stop.Token))
        {
            running = RunAsync(request, CancellationToken.None, fileSystem: held, clock: new JumpingClock());
        }

        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        Assert.Equal((stop.Token, 1), (stopped.CancellationToken, held.Reads));
    }

    /// <summary>
    /// A run starts where it is told, with the directories it is given on its PATH.
    /// </summary>
    [Fact]
    public async Task ARun_StartsWhereItIsTold_AndFindsProgramsInTheDirectoriesItIsGiven()
    {
        using var temp = new TempDirectory();
        var where = Directory.CreateDirectory(temp.Combine("where it starts")).FullName;
        var given = temp.Combine("toolchain", "bin");

        var started = await RunAsync(Child("write-file", temp.Combine("arms", "starts"), Path.Combine("made", "here.txt"), "here") with { WorkingDirectory = where });

        Assert.Equal(0, started.Run.ExitCode);
        Assert.True(File.Exists(Path.Combine(where, "made", "here.txt")), "the run did not start where it was told");

        var printed = await RunAsync(Child("print-env", temp.Combine("arms", "path"), "PATH") with { ProgramDirectories = ProgramDirectories.After([given]) });

        Assert.Equal(0, printed.Run.ExitCode);
        Assert.Contains(
            given,
            await File.ReadAllTextAsync(Path.Combine(temp.Combine("arms", "path"), ArmTestRunner.PhaseName + ".log"), TestContext.Current.CancellationToken),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run whose log no longer holds what it printed, once it has ended, is not read for its diagnostic as one that
    /// printed nothing - which would be a mutation whose red never said why: it is said as unread.
    /// </summary>
    [Fact]
    public async Task ARunWhoseOutputCouldNotBeReadBack_IsSaidAsUnread_NeverAsOneThatDidNotSayItsDiagnostic()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var records = temp.Combine("arms", "charge");
        var writtenAgain = new LogWrittenAgain(harness.FileSystem, Path.Combine(records, ArmTestRunner.PhaseName + ".log"));

        var unread = await Assert.ThrowsAsync<PhaseOutputUnreadException>(
            () => RunAsync(Child("echo-args", records, "the charge exceeded its bound") with { Diagnostic = "charge exceeded" }, fileSystem: writtenAgain));

        Assert.Contains("it was written again since", unread.Message, StringComparison.Ordinal);
    }

    /// <summary>A run past its bound is stopped and said as one, with the bound it had and what set it.</summary>
    [Fact]
    public async Task ARunPastItsBound_IsStopped_AndSaidAsOne()
    {
        using var temp = new TempDirectory();
        var bound = new RunBound(TimeSpan.FromSeconds(1), "10x the unmutated run");

        var result = await RunAsync(Child("sleep", temp.Combine("arms", "loop"), "600000") with { Bound = bound }).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Same(bound, result.Run.PastBound);
        Assert.Null(result.Run.ExitCode);
        Assert.Same(RunReport.None, result.Run.Report);
    }

    /// <summary>
    /// A run past its bound whose process slot could not then be given back - the stop raised with that beside it - is still
    /// said as one stopped at its bound, read as the stop it began as (KnownCauses.Stopped), the failure carried to be said
    /// after the stop (ArmRun.MetBesideTheStop), and no refusal of the run met. Red where only a bare cancellation is read as
    /// the bound's stop, or where what was met beside it is dropped with it.
    /// </summary>
    [Fact]
    public async Task ARunPastItsBound_WhoseSlotCouldNotBeGivenBack_IsStillStoppedAtItsBound()
    {
        using var temp = new TempDirectory();
        var bound = new RunBound(TimeSpan.FromSeconds(1), "10x the unmutated run");
        var given = 0;
        var slot = Admission.Lent(
            new AdmissionFact(true, 0),
            () =>
            {
                given++;
                throw new IOException("There is not enough space on the disk.");
            });

        var result = await RunAsync(Child("sleep", temp.Combine("arms", "loop"), "600000") with { Bound = bound, ProcessSlot = _ => Task.FromResult<Admission?>(slot) });

        Assert.Same(bound, result.Run.PastBound);
        Assert.Null(result.Run.ExitCode);
        Assert.Equal(1, given);
        Assert.Equal(("There is not enough space on the disk.", (HarnessException?)null), (result.Run.MetBesideTheStop, result.EndsTheRun));
    }

    /// <summary>
    /// A run past its bound whose process slot's giving back then met a defect of this tool's raises it as it came - read by
    /// the one reader of several met together, 70 - never hidden behind the arm's verdict of a run stopped at its bound.
    /// Red where every stop at the bound is answered as one, whatever was met beside it (ArmTestRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task ARunPastItsBound_WhoseSlotsGivingBackMetADefect_RaisesItAsItCame()
    {
        using var temp = new TempDirectory();
        var bound = new RunBound(TimeSpan.FromSeconds(1), "10x the unmutated run");
        var defect = new InvalidOperationException("the slots' table is broken");
        var slot = Admission.Lent(new AdmissionFact(true, 0), () => throw defect);

        var raised = await Assert.ThrowsAnyAsync<Exception>(
            () => RunAsync(Child("sleep", temp.Combine("arms", "loop"), "600000") with { Bound = bound, ProcessSlot = _ => Task.FromResult<Admission?>(slot) }));
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.True(KnownCauses.Stopped(raised));
        Assert.Contains(defect, KnownCauses.EachKept(raised));
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
    }

    /// <summary>
    /// A run past its bound whose process slot's giving back then met a place the walk could not see past is still said as
    /// one stopped at its bound, the place's refusal said after the stop, and that refusal carried to end the run once the
    /// arm's line is kept (ArmRunResult.EndsTheRun), 13 naming the place. Red where a place met beside the bound's stop is
    /// swallowed with it.
    /// </summary>
    [Fact]
    public async Task ARunPastItsBound_WhoseSlotsGivingBackMetAPlace_RefusesTheRunOnceItsLineIsKept()
    {
        using var temp = new TempDirectory();
        var bound = new RunBound(TimeSpan.FromSeconds(1), "10x the unmutated run");
        var place = new UntoldPathException(temp.Combine("locked", "slots.json"), temp.Combine("locked"), "is a directory this process may not look in");
        var slot = Admission.Lent(new AdmissionFact(true, 0), () => throw place);

        var result = await RunAsync(Child("sleep", temp.Combine("arms", "loop"), "600000") with { Bound = bound, ProcessSlot = _ => Task.FromResult<Admission?>(slot) });

        Assert.Same(bound, result.Run.PastBound);
        Assert.Equal(KnownCauses.Refusal(place).Message, result.Run.MetBesideTheStop);
        Assert.Equal((HarnessExit.Refused, (UntoldPathException?)place), (result.EndsTheRun?.ExitCode, result.EndsTheRun?.Untold));
    }

    /// <summary>A run that prints nothing for <c>defaults.stallSeconds</c> is stopped as hung, as every phase is, and said as that.</summary>
    [Fact]
    public async Task ARunSilentForTheStallBound_IsStoppedAsHung()
    {
        using var temp = new TempDirectory();

        var result = await RunAsync(Child("sleep", temp.Combine("arms", "silent"), "600000") with { StallSeconds = 1, Bound = new RunBound(TimeSpan.FromMinutes(10), "10x the unmutated run") });

        Assert.Equal(1, result.Run.StalledAfterSeconds);
        Assert.Null(result.Run.PastBound);
        Assert.Null(result.Run.ExitCode);
    }

    /// <summary>
    /// The diagnostic is read from what the run printed, a line at a time: found within a line, or across two, and not
    /// found where it was not said or nothing was watched for.
    /// </summary>
    [Theory]
    [InlineData("charge exceeded", true)]
    [InlineData("compiling]\n[the charge", true)]
    [InlineData("compiling]\r\n[the charge", true)]
    [InlineData("depth exceeded", false)]
    [InlineData(null, false)]
    public async Task TheDiagnostic_IsReadFromWhatTheRunPrinted(string? diagnostic, bool said)
    {
        using var temp = new TempDirectory();

        var result = await RunAsync(Child("echo-args", temp.Combine("arms", "charge"), "compiling", "the charge exceeded its bound") with { Diagnostic = diagnostic });

        Assert.Equal(said, result.Run.DiagnosticSaid);
    }

    /// <summary>
    /// A run is timed on both clocks, and says how far they disagreed where that is past the tolerance it was given -
    /// the clock stepped, forward or back, or the host slept, while it ran - however it ended: at its own exit, stopped
    /// as hung, or stopped at its bound, where no phase is left to say it.
    /// </summary>
    [Theory]
    [InlineData("exit", 90)]
    [InlineData("exit", -90)]
    [InlineData("stall", 90)]
    [InlineData("bound", 90)]
    public async Task ARunThatSpannedAClockStep_SaysByHowMuch_HoweverItEnded(string ended, int steppedSeconds)
    {
        using var temp = new TempDirectory();
        var records = temp.Combine("arms", "charge-bound");
        var request = ended switch
        {
            "stall" => Child("sleep", records, "600000") with { StallSeconds = 1 },
            "bound" => Child("sleep", records, "600000") with { Bound = new RunBound(TimeSpan.FromSeconds(1), "10x the unmutated run") },
            _ => Child("exit", records, "0"),
        };

        var result = await RunAsync(request with { ClockStepToleranceMilliseconds = 2000 }, steppedAsItRuns: TimeSpan.FromSeconds(steppedSeconds));

        Assert.Equal(ended == "bound", result.Run.PastBound is not null);
        Assert.Equal(ended == "stall" ? 1 : (int?)null, result.Run.StalledAfterSeconds);
        Assert.NotNull(result.SteppedBy);
        Assert.InRange(result.SteppedBy.Value, TimeSpan.FromSeconds(89), TimeSpan.FromSeconds(91));
    }

    /// <summary>
    /// A run whose clocks agree within its tolerance says no step, and neither does one given no tolerance, which
    /// watches for none.
    /// </summary>
    [Theory]
    [InlineData(0, 2000)]
    [InlineData(1, 2000)]
    [InlineData(90, 0)]
    public async Task ARunWithinItsTolerance_OrGivenNone_SaysNoStep(int steppedSeconds, int tolerance)
    {
        using var temp = new TempDirectory();

        var result = await RunAsync(
            Child("exit", temp.Combine("arms", "charge-bound"), "0") with { ClockStepToleranceMilliseconds = tolerance },
            steppedAsItRuns: TimeSpan.FromSeconds(steppedSeconds));

        Assert.Equal(0, result.Run.ExitCode);
        Assert.Null(result.SteppedBy);
    }

    /// <summary>
    /// The real runner, save that <paramref name="clock"/> is stepped by <paramref name="step"/> as the run asks for its
    /// program: after the run read both clocks and before it reads them again, however it ends - a clock that stepped
    /// while a run went, and at no other moment, whichever readings are taken of it and whatever this machine's own wall
    /// clock does meanwhile. Not once the child has started: a run stopped at its bound on a loaded machine can be
    /// stopped before its child starts, and would then never see the step at all.
    /// </summary>
    private sealed class SteppingAsItRuns(IProcessRunner inner, SteppingClock clock, TimeSpan step) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            clock.Step(step);

            return inner.RunAsync(request, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// A run's length is measured over the window a bound is held against - from the moment it is begun, where a bounded
    /// run's timer starts, to the moment its phase ends - so the unmutated run a bound is made from counts what a mutated
    /// run's timer counts: what this tool takes to start the binary as well as what the binary takes. A start this tool
    /// took seven seconds over is in the run's length, never only the binary's own milliseconds.
    /// </summary>
    [Fact]
    public async Task ARunsLength_IsMeasuredOverTheWindowItsBoundIsHeldAgainst()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new AdvancingClock();
        var heldBack = TimeSpan.FromSeconds(7);
        var runner = new ArmTestRunner(
            new PhaseRunner(new AdvancingAsItRuns(harness.ProcessRunner, clock, heldBack), harness.FileSystem, harness.Output),
            harness.FileSystem,
            clock);

        var result = await runner.RunAsync(Child("exit", temp.Combine("controls", "fixture_tests"), "0"), TestContext.Current.CancellationToken);

        Assert.Equal(0, result.Run.ExitCode);
        Assert.True(result.Duration >= heldBack, $"its length was said as {result.Duration}");
    }

    /// <summary>A clock whose time, on both of its clocks, is the machine's moved on by however far it was advanced.</summary>
    private sealed class AdvancingClock : TimeProvider
    {
        private long _ahead;

        /// <summary>Moves both clocks on by <paramref name="by"/>.</summary>
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);

        public override long GetTimestamp()
            => Stopwatch.GetTimestamp() + (long)(Interlocked.Read(ref _ahead) * (double)Stopwatch.Frequency / TimeSpan.TicksPerSecond);

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));
    }

    /// <summary>The real runner, save that <paramref name="clock"/> is advanced by <paramref name="by"/> as the run asks for its program: a start this tool took that long over.</summary>
    private sealed class AdvancingAsItRuns(IProcessRunner inner, AdvancingClock clock, TimeSpan by) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            clock.Advance(by);

            return inner.RunAsync(request, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>A sweep stopped while a run goes is the sweep's to say: the run is not said as one past its bound.</summary>
    [Fact]
    public async Task ASweepStoppedMidRun_IsTheSweeps_NeverABound()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var records = temp.Combine("arms", "loop");
        var run = RunAsync(Child("say-pid-and-sleep", records, "600000") with { Bound = new RunBound(TimeSpan.FromMinutes(10), "10x the unmutated run") }, stop.Token);

        await TestWaits.UntilAsync(
            () => TestFiles.Written(Path.Combine(records, ArmTestRunner.PhaseName + ".log"))?.Contains("pid=", StringComparison.Ordinal) == true,
            TestContext.Current.CancellationToken,
            beside: run);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Runs <paramref name="request"/> as a sweep runs an arm's binary, timed by <paramref name="clock"/> - or, where
    /// the test says <paramref name="steppedAsItRuns"/>, by a wall clock of the test's own, stepped by that much as
    /// the binary is asked for.
    /// </summary>
    private static Task<ArmRunResult> RunAsync(
        ArmRunRequest request,
        CancellationToken? cancellationToken = null,
        IFileSystem? fileSystem = null,
        TimeProvider? clock = null,
        TimeSpan? steppedAsItRuns = null)
    {
        var harness = new HarnessFactory();
        var stepping = new SteppingClock();
        IProcessRunner processes = steppedAsItRuns is { } step ? new SteppingAsItRuns(harness.ProcessRunner, stepping, step) : harness.ProcessRunner;

        return new ArmTestRunner(
                new PhaseRunner(processes, harness.FileSystem, harness.Output),
                fileSystem ?? harness.FileSystem,
                steppedAsItRuns is null ? clock ?? TimeProvider.System : stepping)
            .RunAsync(request, cancellationToken ?? TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The real file system, save that a run's log is written over, as long as it was, once the run has ended: as its
    /// report is looked for.
    /// </summary>
    private sealed class LogWrittenAgain(IFileSystem inner, string log) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string path)
        {
            if (Path.GetFileName(path) == ArmTestRunner.ReportFileName && File.Exists(log))
            {
                File.WriteAllBytes(log, [.. File.ReadAllBytes(log).Select(_ => (byte)'x')]);
            }

            return base.FileExists(path);
        }
    }

    /// <summary>
    /// The real file system, save that a run's report cannot be read the first <paramref name="heldFor"/> times it is
    /// tried, as one another process holds cannot - or, where <paramref name="denied"/>, as one this user may not read.
    /// </summary>
    private sealed class HeldReport(IFileSystem inner, int heldFor, bool denied, bool unlooked = false) : PassThroughFileSystem(inner)
    {
        private const string Held = "'report.xml' is held by another process";

        private int _reads;

        /// <summary>How many times the report was read, or tried.</summary>
        public int Reads => _reads;

        public override FileStanding? StandingOf(string path)
            => unlooked && Path.GetFileName(path) == ArmTestRunner.ReportFileName ? throw new UnauthorizedAccessException(Held) : base.StandingOf(path);

        public override Stream OpenRead(string path)
        {
            if (Path.GetFileName(path) != ArmTestRunner.ReportFileName)
            {
                return base.OpenRead(path);
            }

            if (Interlocked.Increment(ref _reads) > heldFor)
            {
                return base.OpenRead(path);
            }

            throw denied ? new UnauthorizedAccessException(Held) : HeldRefusals.Of(Held);
        }
    }

    /// <summary>
    /// A run of this assembly as a child doing <paramref name="mode"/>, its arguments given as the report arguments are -
    /// <c>{report}</c> among them filled in with the report's path - and its records in <paramref name="records"/>.
    /// </summary>
    private static ArmRunRequest Child(string mode, string records, params string[] arguments)
    {
        var child = TestHost.ChildRequest(mode);

        return new ArmRunRequest
        {
            Leg = "native/arms/charge-bound",
            Program = child.FileName,
            ReportArgs = [.. child.Arguments, .. arguments],
            RecordDirectory = records,
            WorkingDirectory = Path.GetDirectoryName(records)!,
            Environment = child.Environment,
        };
    }
}
