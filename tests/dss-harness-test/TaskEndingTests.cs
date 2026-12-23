using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a task that has ended raised, read without waiting on it: the cancellation it ended with, as it was raised, so a
/// stop is told from the system's abort of a call by its own token - never one made up in its place, which would say a
/// stop nobody gave.
/// </summary>
public sealed class TaskEndingTests
{
    /// <summary>
    /// A task cancelled by its work's stop says that stop, on the token that gave it; one whose work met the system's abort
    /// of a call - raised by the runtime as a cancellation on no token - says that abort as it was raised, which is no stop:
    /// each the very exception its work raised.
    /// </summary>
    [Fact]
    public async Task ACancelledTask_SaysTheCancellationItsWorkRaised_ItsTokenAndAll()
    {
        using var given = new CancellationTokenSource();
        await given.CancelAsync();
        var stop = new OperationCanceledException(given.Token);
        var abort = new OperationCanceledException();

        var stopped = Ended(stop);
        var aborted = Ended(abort);
        await Task.WhenAll(stopped, aborted).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        Assert.Equal((true, true), (stopped.IsCanceled, aborted.IsCanceled));
        Assert.Same(stop, TaskEnding.RaisedBy(stopped));
        Assert.Same(abort, TaskEnding.RaisedBy(aborted));
        Assert.Equal((true, false), (KnownCauses.Stop(TaskEnding.RaisedBy(stopped)!), KnownCauses.Stop(TaskEnding.RaisedBy(aborted)!)));
    }

    /// <summary>
    /// A task that failed says the first exception its work raised; one that ran to its end says none; and one that has not
    /// ended is refused, for it has said nothing yet.
    /// </summary>
    [Fact]
    public async Task AFailedTask_SaysItsFault_OneDoneNone_AndOneStillRunningIsRefused()
    {
        var fault = new IOException("the disk is full.");
        var failed = Ended(fault);
        await failed.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        var running = new TaskCompletionSource();

        Assert.Same(fault, TaskEnding.RaisedBy(failed));
        Assert.Null(TaskEnding.RaisedBy(Task.CompletedTask));
        Assert.Equal(
            "only a task that has ended says what it raised",
            Assert.Throws<InvalidOperationException>(() => TaskEnding.RaisedBy(running.Task)).Message);
    }

    /// <summary>An async method that raises <paramref name="raised"/>, as a task its caller holds.</summary>
    private static async Task Ended(Exception raised)
    {
        await Task.Yield();
        throw raised;
    }
}
