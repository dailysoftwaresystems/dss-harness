using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// When a step that ended incomplete is run again, and how long it waits first: every row of the retry table, and the
/// codes no row names - which fail and are never run again.
/// </summary>
public sealed class FlowRetryTests
{
    /// <summary>An incomplete run is tried again at once, then after 5 s, then 10 s.</summary>
    [Fact]
    public void AnIncompleteRun_IsTriedAgainAtOnceThen5sThen10s()
    {
        Assert.Equal(TimeSpan.Zero, FlowRetry.Wait(HarnessExit.Incomplete, OutcomeCause.None, 0));
        Assert.Equal(TimeSpan.FromSeconds(5), FlowRetry.Wait(HarnessExit.Incomplete, OutcomeCause.None, 1));
        Assert.Equal(TimeSpan.FromSeconds(10), FlowRetry.Wait(HarnessExit.Incomplete, OutcomeCause.None, 2));
        Assert.Null(FlowRetry.Wait(HarnessExit.Incomplete, OutcomeCause.None, 3));
        Assert.Equal(TimeSpan.FromSeconds(30), FlowRetry.Wait(HarnessExit.Incomplete, OutcomeCause.APersons, 0));
        Assert.Null(FlowRetry.Wait(HarnessExit.Incomplete, OutcomeCause.APersons, 1));
    }

    /// <summary>A leg whose inputs moved or could not be measured is tried again after 10 s, 30 s, 60 s: the tree settles.</summary>
    [Fact]
    public void AnInputsMovedLeg_IsTriedAgainAfter10s30s60s()
    {
        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)],
            new[] { 0, 1, 2 }.Select(attempt => FlowRetry.Wait(LegExit.InputsMoved, OutcomeCause.None, attempt)));
        Assert.Null(FlowRetry.Wait(LegExit.InputsMoved, OutcomeCause.None, 3));
    }

    /// <summary>
    /// A step whose work's child could have its output read no more ends as such a leg does, 3, and is tried again as one
    /// - by itself, and beside what was met on its way out (FlowStepResult.Raised, KnownCauses.UnplacedCode). Red where it
    /// is read as any failure of a file, 16, which no row runs again.
    /// </summary>
    [Fact]
    public void AStepWhoseChildsOutputCouldBeReadNoMore_IsTriedAgainAsALegWhoseInputsMoved()
    {
        var unread = new DssHarness.Core.Processes.ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null);

        foreach (var raised in new[] { unread, KnownCauses.BesideFailure(unread, new IOException("the disk is full")) })
        {
            var result = FlowStepResult.Raised(raised);

            Assert.Equal((false, LegExit.InputsMoved), (result.Passed, result.Exit));
            Assert.True(FlowRetry.RunsAgain(result.Exit, result.Cause));
        }
    }

    /// <summary>
    /// A step whose work met a failure of a file no catch answered - a full disk, by itself or beside a pipe that closed -
    /// ends in a file failure's own code, 16, never the wrapped command's 20 nor the engine's defect, and is not tried again:
    /// the machine refused a file, which running the step again does not change, unlike a leg whose inputs moved
    /// (FlowStepResult.Raised, KnownCauses.UnplacedCode, FlowRetry). Red where a file failure is coded as the step's command
    /// failing, or retried.
    /// </summary>
    [Fact]
    public void AStepWhoseWorkMetAFileFailure_EndsInAFileFailuresCode_AndIsNotTriedAgain()
    {
        var full = new IOException("There is not enough space on the disk.");

        foreach (var raised in new[] { full, KnownCauses.BesideFailure(full, new IOException("The pipe has been ended.")) })
        {
            var result = FlowStepResult.Raised(raised);

            Assert.Equal((false, HarnessExit.FileFailed), (result.Passed, result.Exit));
            Assert.False(FlowRetry.RunsAgain(result.Exit, result.Cause));
        }
    }

    /// <summary>
    /// The reader of what a step's work raised says a failure no place made ends in the code its one owner gives it -
    /// KnownCauses.UnplacedCode: a file's 16, a child's unread output's 3 - never one code of its own for every file failure.
    /// Red where FlowStepResult.Raised's summary names a code apart from that owner.
    /// </summary>
    [Fact]
    public void TheStepsReader_SaysAFailureNoPlaceMadeEndsInTheCodeItsOneOwnerGives()
        => Assert.Contains(
            "a failure no /// place made in the code its one owner gives it (<see cref=\"Results.KnownCauses.UnplacedCode\"/>: a file's /// "
            + "<see cref=\"Results.HarnessExit.FileFailed\"/>, a child's unread output's <see cref=\"Execution.LegExit.InputsMoved\"/>),",
            Prose.Document("src", "DssHarness.Core", "Orchestration", "Flow", "FlowStepRun.cs"),
            StringComparison.Ordinal);

    /// <summary>A build directory another process used, and a leg not admitted, are tried again after 30 s, 60 s, 120 s.</summary>
    [Fact]
    public void AContendedOrNotAdmittedLeg_IsTriedAgainAfter30s60s120s()
    {
        foreach (var exit in new[] { LegExit.Contended, LegExit.NotAdmitted })
        {
            Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120)],
                new[] { 0, 1, 2 }.Select(attempt => FlowRetry.Wait(exit, OutcomeCause.None, attempt)));
            Assert.Null(FlowRetry.Wait(exit, OutcomeCause.None, 3));
        }
    }

    /// <summary>
    /// A refusal whose only obstacle ends by itself - a held lock, files another program holds open - is tried again after 5 s,
    /// doubling to 60 s. Red where the table retries one of them alone (OutcomeCauses.IsWaited).
    /// </summary>
    [Theory]
    [InlineData(OutcomeCause.LockHeld)]
    [InlineData(OutcomeCause.FilesHeld)]
    [InlineData(OutcomeCause.FoldUnfinished)]
    public void ARefusalThatEndsByItself_IsTriedAgainAfter5sDoublingTo60s(OutcomeCause cause)
    {
        Assert.Equal(
            [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(60)],
            new[] { 0, 1, 2, 3, 4 }.Select(attempt => FlowRetry.Wait(HarnessExit.Refused, cause, attempt)));
        Assert.Null(FlowRetry.Wait(HarnessExit.Refused, cause, 5));
    }

    /// <summary>Every other code is a failure or a refusal running again does not change: no retry, whatever its cause.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(HarnessExit.FileFailed)]
    [InlineData(70)]
    public void AnyOtherCode_IsNotTriedAgain(int exit)
    {
        Assert.False(FlowRetry.RunsAgain(exit, OutcomeCause.None));
        Assert.Null(FlowRetry.Wait(exit, OutcomeCause.None, 0));
    }

    /// <summary>A 13 whose cause is not a held lock is a refusal running again would repeat: it is not retried.</summary>
    [Fact]
    public void ARefusalThatIsNotAHeldLock_IsNotTriedAgain()
    {
        Assert.False(FlowRetry.RunsAgain(HarnessExit.Refused, OutcomeCause.None));
        Assert.Null(FlowRetry.Wait(HarnessExit.Refused, OutcomeCause.None, 0));
    }
}
