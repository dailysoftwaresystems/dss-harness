using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;

namespace DssHarness.Tests;

public sealed partial class ArmTestRunnerTests
{
    /// <summary>
    /// A run's process slot is taken before its bound starts - no wait for one counts against the run the bound is held
    /// against - held while its program runs, and given back once as the program ends, before its report is read.
    /// </summary>
    [Fact]
    public async Task ARunsProcessSlot_IsTakenBeforeItsBoundStarts_AndGivenBackOnceItsProgramEnds()
    {
        using var temp = new TempDirectory();
        var clock = new TimersCounted();
        var (timersAsAsked, asked, given, givenAsReportIsRead) = (-1, 0, 0, -1);
        var files = new ReportLookedFor(new HarnessFactory().FileSystem, () => givenAsReportIsRead = given);

        var result = await RunAsync(
            Child("write-file", temp.Combine("arms", "charge-bound"), "{report}", Report) with
            {
                Bound = new RunBound(TimeSpan.FromMinutes(10), "10x the unmutated run"),
                ProcessSlot = _ =>
                {
                    (timersAsAsked, asked) = (clock.Created, asked + 1);
                    return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => given++));
                },
            },
            fileSystem: files,
            clock: clock);

        Assert.Equal((0, 1, 1, 1), (timersAsAsked, asked, givenAsReportIsRead, given));
        Assert.True(clock.Created > 0, "the run's bound made no timer, so nothing told when it started");
        Assert.Equal(0, result.Run.ExitCode);
        Assert.Null(result.Run.PastBound);
    }

    /// <summary>A run its machine does not let start starts nothing and writes no log: the refusal is raised, saying why.</summary>
    [Fact]
    public async Task ARunGivenNoProcessSlot_StartsNothing_AndSaysWhy()
    {
        using var temp = new TempDirectory();
        var records = temp.Combine("arms", "charge-bound");

        var refused = await Assert.ThrowsAsync<ProcessSlotRefusedException>(() => RunAsync(Child("exit", records, "0") with
        {
            ProcessSlot = _ => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 3600), "not admitted after 1h0m00s")),
        }));

        Assert.Equal(
            ("native/arms/charge-bound", ArmTestRunner.PhaseName, $"its {ArmTestRunner.PhaseName} phase was not let start: not admitted after 1h0m00s"),
            (refused.Leg, refused.Phase, refused.Message));
        Assert.False(File.Exists(PhaseLogs.In(records, ArmTestRunner.PhaseName)));
    }

    /// <summary>The real file system, telling <paramref name="lookedFor"/> each time whether the run's report is there is asked.</summary>
    private sealed class ReportLookedFor(IFileSystem inner, Action lookedFor) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string path)
        {
            if (Path.GetFileName(path) == ArmTestRunner.ReportFileName)
            {
                lookedFor();
            }

            return base.FileExists(path);
        }
    }

    /// <summary>This machine's clock, counting each timer made on it.</summary>
    private sealed class TimersCounted : TimeProvider
    {
        private int _created;

        /// <summary>How many timers were made on it.</summary>
        public int Created => Volatile.Read(ref _created);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _created);
            return TimeProvider.System.CreateTimer(callback, state, dueTime, period);
        }
    }
}
