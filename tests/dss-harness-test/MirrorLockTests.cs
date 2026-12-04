using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The lock of a mirror's place (<see cref="MirrorLock"/>), on this system's own natives: each hold an open of the lock's
/// file of its own, so two holds in this process exclude each other as two processes' do. Every wait of a test is on a step
/// the code cannot skip - the blocking take, counted by the native it is given - or on the test's own token: a break that
/// does not tell a wait fails an assertion, and one that does not wait ends the take; none waits for ever.
/// </summary>
public sealed class MirrorLockTests
{
    /// <summary>
    /// Shared holds stand together, told no wait, and stamp nothing; an exclusive hold makes a shared one wait, said as it
    /// begins through the teller given and told through the seam, until it is let go; and the stamp is the last exclusive
    /// holder's, read by the next holder. The file is the place's in the directory of locks, never in the place.
    /// </summary>
    [Fact]
    public async Task SharedHoldsStandTogether_AnExclusiveOneMakesTheNextWait_SaidAndTold_AndItsStampIsReadAfter()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var place = temp.Combine("place");
        var locks = temp.Combine("locks");
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var native = new LockWaitReached(blocking);
        var said = new List<string>();
        var waits = 0;

        using (var reading = await MirrorLock.TakeAsync(native, locks, place, shared: true, told => said.Add(told.Line()), () => waits++, token))
        using (var alsoReading = await MirrorLock.TakeAsync(native, locks, place, shared: true, told => said.Add(told.Line()), () => waits++, token))
        {
            Assert.Equal((0, 0), (waits, said.Count));
            Assert.Equal((true, true), (reading.Shared, alsoReading.Shared));
            Assert.Equal(string.Empty, reading.Stamp);
            Assert.Equal(
                $"'{MirrorLock.PathOf(locks, place)}' is held shared, and only its exclusive holder stamps it",
                Assert.Throws<InvalidOperationException>(() => reading.Restamp(writes: false)).Message);
        }

        Assert.Equal([Path.GetFileName(MirrorLock.PathOf(locks, place))], Directory.GetFileSystemEntries(locks).Select(Path.GetFileName));
        Assert.False(Directory.Exists(place));

        var writing = await MirrorLock.TakeAsync(native, locks, place, shared: false, told => said.Add(told.Line()), () => waits++, token);
        var stamp = writing.Restamp(writes: true);
        var next = MirrorLock.TakeAsync(native, locks, place, shared: true, told => said.Add(told.Line()), () => waits++, token);

        // The blocking take is reached, its wait said and told first: one that did not wait would end instead.
        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, next));
        Assert.False(next.IsCompleted);
        Assert.Equal(1, waits);
        Assert.Equal([$"waits for another git of the tool's to let go of the mirror at '{place}'"], said);

        writing.Dispose();
        using var after = await next;

        Assert.Equal(48, stamp.Length);
        Assert.Equal(stamp, after.Stamp);
        Assert.Equal(1L, after.Writes);
    }

    /// <summary>
    /// A stamp counts the holders that wrote the place otherwise than by bringing it up to date: each exclusive holder writes
    /// a stamp no other holds, one more in its count where it writes the place and the same where it only syncs; none is
    /// counted before any stamp, and a shared holder reads the count the last exclusive one left.
    /// </summary>
    [Fact]
    public async Task AStamp_CountsTheHoldersThatWroteThePlace_NotThoseThatOnlySynced()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var place = temp.Combine("place");
        var locks = temp.Combine("locks");
        var native = new LockWaitReached(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var stamps = new List<string>();
        var counts = new List<long>();

        foreach (var writes in new[] { false, true, false, true, true })
        {
            using var holder = await MirrorLock.TakeAsync(native, locks, place, shared: false, _ => { }, null, token);
            counts.Add(holder.Writes);
            stamps.Add(holder.Restamp(writes));
        }

        using var reading = await MirrorLock.TakeAsync(native, locks, place, shared: true, _ => { }, null, token);

        Assert.Equal([0L, 0L, 1L, 1L, 2L], counts);
        Assert.Equal(3L, reading.Writes);
        Assert.Equal(stamps[^1], reading.Stamp);
        Assert.Equal(stamps.Count, stamps.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>One place, one lock: two spellings of a place name one file, and two places two.</summary>
    [Fact]
    public void APlacesLock_IsNamedByThePlaceItself_WhateverSpellingLeadsThere()
    {
        using var temp = new TempDirectory();
        var locks = temp.Combine("locks");
        var place = temp.Combine("a", "place");

        Assert.Equal(MirrorLock.PathOf(locks, place), MirrorLock.PathOf(locks, temp.Combine("a", "b", "..", "place") + Path.DirectorySeparatorChar));
        Assert.NotEqual(MirrorLock.PathOf(locks, place), MirrorLock.PathOf(locks, temp.Combine("a", "other")));
        Assert.Equal(locks, Path.GetDirectoryName(MirrorLock.PathOf(locks, place)));

        // Where the system takes one letter case for another, the one place under either spelling.
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), MirrorLock.PathOf(locks, place) == MirrorLock.PathOf(locks, place.ToUpperInvariant()));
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
        var locks = temp.Combine("locks");
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var native = new LockWaitReached(blocking);
        var held = await MirrorLock.TakeAsync(native, locks, place, shared: false, _ => { }, null, token);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cancelled = MirrorLock.TakeAsync(native, locks, place, shared: false, _ => { }, null, ending.Token);

        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, cancelled));

        await ending.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        held.Dispose();
        using var again = await MirrorLock.TakeAsync(native, locks, place, shared: false, _ => { }, null, token);

        Assert.False(again.Shared);
    }
}
