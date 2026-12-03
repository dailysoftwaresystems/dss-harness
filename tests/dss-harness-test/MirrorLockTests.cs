using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The lock of a mirror's place (<see cref="MirrorLock"/>), on this system's own natives: each hold an open of the lock's
/// file of its own, so two holds in this process exclude each other as two processes' do. Every wait of a test is on a task
/// that ends whatever the code does, or on the test's own token.
/// </summary>
public sealed class MirrorLockTests
{
    /// <summary>
    /// Shared holds stand together, told no wait, and stamp nothing; an exclusive hold makes a shared one wait, told, until it
    /// is let go; and the stamp is the last exclusive holder's, read by the next holder.
    /// </summary>
    [Fact]
    public async Task SharedHoldsStandTogether_AnExclusiveOneMakesTheNextWait_AndItsStampIsReadAfter()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var place = temp.Combine("place");
        var native = HeldDirectory.SystemNative;
        var waits = 0;

        using (var reading = await MirrorLock.TakeAsync(native, place, shared: true, () => waits++, token))
        using (var alsoReading = await MirrorLock.TakeAsync(native, place, shared: true, () => waits++, token))
        {
            Assert.Equal(0, waits);
            Assert.Equal((true, true), (reading.Shared, alsoReading.Shared));
            Assert.Equal(string.Empty, reading.Stamp);
            Assert.Equal(
                $"'{Path.Combine(place, MirrorLock.Name)}' is held shared, and only its exclusive holder stamps it",
                Assert.Throws<InvalidOperationException>(() => reading.Restamp()).Message);
        }

        var writing = await MirrorLock.TakeAsync(native, place, shared: false, () => waits++, token);
        var stamp = writing.Restamp();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = MirrorLock.TakeAsync(native, place, shared: true, () => waiting.TrySetResult(), token);

        Assert.Same(waiting.Task, await Task.WhenAny(waiting.Task, next));
        Assert.False(next.IsCompleted);

        writing.Dispose();
        using var after = await next;

        Assert.Equal(0, waits);
        Assert.Equal(32, stamp.Length);
        Assert.Equal(stamp, after.Stamp);
    }

    /// <summary>
    /// A wait the token ends holds nothing: the take is cancelled, and once the hold it waited for is let go, an exclusive
    /// take is had.
    /// </summary>
    [Fact]
    public async Task AWaitTheTokenEnds_HoldsNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var place = temp.Combine("place");
        var native = HeldDirectory.SystemNative;
        var held = await MirrorLock.TakeAsync(native, place, shared: false, null, token);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(token);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = MirrorLock.TakeAsync(native, place, shared: false, () => waiting.TrySetResult(), ending.Token);

        Assert.Same(waiting.Task, await Task.WhenAny(waiting.Task, cancelled));

        await ending.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        held.Dispose();
        using var again = await MirrorLock.TakeAsync(native, place, shared: false, null, token);

        Assert.False(again.Shared);
    }
}
