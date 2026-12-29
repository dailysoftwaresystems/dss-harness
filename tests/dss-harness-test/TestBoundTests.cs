namespace DssHarness.Tests;

/// <summary>
/// The bound every wait of a row ends at where what it waits for never comes: past it, the row says what never came and
/// how long it waited, rather than that some operation timed out.
/// </summary>
public sealed class TestBoundTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A wait whose bound is met names what was waited for as the row spells it, on one line, and the bound; one whose task
    /// ended gives what it gave; and one whose task failed fails as the task did, a timeout of its own among them.
    /// </summary>
    [Fact]
    public async Task AWaitThatMeetsItsBound_SaysWhatNeverCame()
    {
        var never = new TaskCompletionSource<int>();
        var bound = TestBound.Of(TimeSpan.FromMilliseconds(1));

        Assert.Equal("waited 0.001 s for 'never.Task', which never came", (await Assert.ThrowsAsync<TimeoutException>(() => never.Task.WaitAsync(bound, Token))).Message);
        Assert.Equal(
            "waited 0.001 s for 'Task .WhenAll(never.Task)', which never came",
            (await Assert.ThrowsAsync<TimeoutException>(() => Task
                .WhenAll(never.Task).WaitAsync(bound, Token))).Message);
        Assert.Equal(7, await Task.FromResult(7).WaitAsync(bound, Token));
        Assert.Equal("its own", (await Assert.ThrowsAsync<TimeoutException>(() => Task.FromException(new TimeoutException("its own")).WaitAsync(bound, Token))).Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => never.Task.WaitAsync(TestBound.Hang, new CancellationToken(canceled: true)));
    }

    /// <summary>A wait that meets its bound says what the row kept to be told of its work as it then stands, and what kept a part from being told.</summary>
    [Fact]
    public async Task AWaitThatMeetsItsBound_SaysWhatStandsOfTheRowsWork()
    {
        var steps = 1;
        TestStands.Keep(() => $"run 'r1': step {steps}");
        TestStands.Keep(() => throw new IOException("held"));
        steps = 2;
        var never = new TaskCompletionSource();

        var ended = await Assert.ThrowsAsync<TimeoutException>(() => never.Task.WaitAsync(TestBound.Of(TimeSpan.FromMilliseconds(1)), TestContext.Current.CancellationToken));

        Assert.EndsWith("which never came\nrun 'r1': step 2\nnot told: IOException: held", ended.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A state nothing tells of is waited for until it holds, and what is read until it is there; past the bound the wait
    /// says what never came and what stood instead, and where the work it comes of ended without it, it says that at once -
    /// or how that work failed.
    /// </summary>
    [Fact]
    public async Task AStateNothingTellsOf_IsWaitedForUntilItHolds()
    {
        var looks = 0;
        await TestWaits.UntilAsync(() => ++looks == 3, Token, Task.FromResult(1).ContinueWith(_ => Task.Delay(Timeout.Infinite, Token), TaskScheduler.Default).Unwrap());
        Assert.Equal(3, looks);
        TestWaits.Until(() => ++looks == 6);
        Assert.Equal(6, looks);
        Assert.Equal("7", await TestWaits.FoundAsync(() => ++looks == 9 ? "7" : null, Token));

        // It came as the work it comes of ended: come all the same.
        await TestWaits.UntilAsync(() => true, Token, Task.CompletedTask);

        Assert.Equal(
            "waited 0.001 s for '() => looks == 0', which never came: 9 looks",
            (await Assert.ThrowsAsync<TimeoutException>(() => TestWaits.UntilAsync(() => looks == 0, Token, seen: () => $"{looks} looks", bound: TestBound.Of(TimeSpan.FromMilliseconds(1))))).Message);
        Assert.Equal(
            "'() => looks == 0' never came: the work it comes of ended without it",
            (await Assert.ThrowsAsync<TimeoutException>(() => TestWaits.UntilAsync(() => looks == 0, Token, Task.CompletedTask))).Message);
        Assert.Equal(
            "its own",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => TestWaits.UntilAsync(() => looks == 0, Token, Task.FromException(new InvalidOperationException("its own"))))).Message);
    }
}
