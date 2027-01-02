using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;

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
    /// Shared holds stand together, told no wait, and stamp nothing; an exclusive hold makes a shared one wait until it is let
    /// go, told through the seam, and through the teller given only once it has lasted: a wait of a moment is no line of a
    /// run's console. Red where the wait is said as it begins. The stamp is the last exclusive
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
        var clock = new TimerClock();
        var next = MirrorLock.TakeTimedAsync(native, locks, place, shared: true, told => said.Add(told.Line()), () => waits++, clock, token);

        // The blocking take is reached, its wait told through the seam first: one that did not wait would end instead.
        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, next));
        Assert.False(next.IsCompleted);
        Assert.Equal(1, waits);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, token);
        Assert.Empty(said);

        clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, token);
        Assert.Equal([$"has waited 5m00s for another git of the tool's to let go of the mirror at '{place}'"], said);

        writing.Dispose();
        using var after = await next;

        Assert.Equal(48, stamp.Length);
        Assert.Equal(stamp, after.Stamp);
        Assert.Equal(1L, after.Writes);
    }

    /// <summary>
    /// A hold let go is let go for every copy of its handle: a program the process starts on another thread holds a copy of
    /// each handle from its start until it runs its own code, and the next take a hold let go stood in the way of is had at
    /// once all the same - neither said nor told a wait - while the copy stands open. The copy is closed after, so a take that
    /// waited for it ends.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AHoldLetGo_IsLetGoForEveryCopyOfItsHandle_AsAProgramStartedMeanwhileHoldsOne(bool heldShared, bool nextShared)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var place = temp.Combine("place");
        var locks = temp.Combine("locks");
        var copying = new CopiedWhenHeld();
        var said = new List<string>();
        var waits = 0;
        Task<MirrorLock>? next = null;

        try
        {
            (await MirrorLock.TakeAsync(copying, locks, place, heldShared, told => said.Add(told.Line()), () => waits++, token)).Dispose();
            next = MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, nextShared, told => said.Add(told.Line()), () => waits++, token);

            Assert.Equal((1, 0, 0, true), (copying.Copies, waits, said.Count, next.IsCompletedSuccessfully));
        }
        finally
        {
            copying.Dispose();

            if (next is not null)
            {
                (await next).Dispose();
            }
        }
    }

    /// <summary>
    /// A sweep's own hold of a lock it keeps - its place's directory standing - is let go for every copy of its handle, as a
    /// taker's is: the next take is had at once while the copy stands open.
    /// </summary>
    [Fact]
    public async Task ASweepsHoldOfALockItKeeps_IsLetGoForEveryCopyOfItsHandle()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var locks = temp.Combine("locks");
        var place = temp.Combine("standing", "place");
        Directory.CreateDirectory(temp.Combine("standing"));

        using (var holder = await MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, null, token))
        {
            holder.Restamp(writes: true);
        }

        var copying = new CopiedWhenHeld();
        var waits = 0;
        Task<MirrorLock>? next = null;

        try
        {
            MirrorLock.Sweep(copying, locks);
            next = MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, () => waits++, token);

            Assert.Equal((1, 0, true, true), (copying.Copies, waits, next.IsCompletedSuccessfully, File.Exists(MirrorLock.PathOf(locks, place))));
        }
        finally
        {
            copying.Dispose();

            if (next is not null)
            {
                (await next).Dispose();
            }
        }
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

    /// <summary>
    /// A take makes the directory of locks alone, below the account's isolation directory, which a launch makes below the
    /// account's home as it records what its work writes: where that is not there - an account whose home is not there
    /// among it - nothing is made, the home least of all, and the take is refused, said; where it is, the directory of locks
    /// is made in it and the place's lock held there.
    /// </summary>
    [Fact]
    public async Task ATake_MakesTheDirectoryOfLocksAlone_NothingAboveIt_ARemovedHomeLeftUnmade()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var home = temp.Combine("home");
        var isolation = Path.Combine(home, "cache", UserState.IsolationDirectoryName);
        var locks = Path.Combine(isolation, GitWorkRecords.LocksName);
        var place = temp.Combine("place");

        var refused = await Assert.ThrowsAsync<DirectoryNotFoundException>(() => MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, null, token));

        Assert.Equal($"'{isolation}', which the mirrors' locks are kept in, is not there: a launch makes it below the account's home, and a lock's take makes nothing above its own directory", refused.Message);
        Assert.False(Directory.Exists(home));

        // The launch has made the account's isolation directory: the take makes the directory of locks in it.
        Directory.CreateDirectory(isolation);

        using (var taken = await MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, null, token))
        {
            Assert.False(taken.Shared);
        }

        Assert.Equal([MirrorLock.PathOf(locks, place)], Directory.GetFiles(locks));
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
    /// A sweep removes, in one pass that opens each lock once and nothing else, the lock of every place whose directory is
    /// gone and every lock that records no place; it keeps one whose place's directory stands, one another holds - its
    /// place's directory gone or not - and every file that is no lock.
    /// </summary>
    [Fact]
    public async Task ASweep_RemovesTheLocksOfPlacesGone_InOnePass_KeepingThoseStandingOrHeld()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var locks = temp.Combine("locks");
        var native = new LockOpensCounted();
        var gone = temp.Combine("gone", "place");
        var standing = temp.Combine("standing", "place");
        var held = temp.Combine("held", "place");
        var unrecorded = temp.Combine("unrecorded", "place");
        Directory.CreateDirectory(temp.Combine("standing"));
        Directory.CreateDirectory(temp.Combine("unrecorded"));

        foreach (var place in new[] { gone, standing, held })
        {
            using var holder = await MirrorLock.TakeAsync(native, locks, place, shared: false, _ => { }, null, token);
            holder.Restamp(writes: true);
        }

        (await MirrorLock.TakeAsync(native, locks, unrecorded, shared: false, _ => { }, null, token)).Dispose();
        var other = temp.WriteFile(Path.Combine("locks", "other.txt"), "no lock");
        using var holding = await MirrorLock.TakeAsync(native, locks, held, shared: true, _ => { }, null, token);
        var opened = native.Opened;

        MirrorLock.Sweep(native, locks);

        Assert.Equal(4, native.Opened - opened);
        Assert.Equal(
            new[] { MirrorLock.PathOf(locks, standing), MirrorLock.PathOf(locks, held), other }.Order(StringComparer.Ordinal),
            Directory.GetFiles(locks).Order(StringComparer.Ordinal));
        Assert.Equal(1L, holding.Writes);
    }

    /// <summary>
    /// A lock whose record is no whole path records no place, and a sweep removes it as it does one that records none, in the
    /// same one pass that keeps the lock of a place whose directory stands: a torn record - its length written, its bytes
    /// never, so NULs - one that is no whole path, and a whole one with a NUL in it, which read raw would name a directory
    /// that stands.
    /// </summary>
    [Theory]
    [InlineData("torn")]
    [InlineData("relative")]
    [InlineData("nul")]
    public async Task ASweep_ReadsARecordThatIsNoWholePath_AsNoPlace_AndRemovesItsLock(string shape)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var locks = temp.Combine("locks");
        var native = new LockOpensCounted();
        var standing = temp.Combine("standing");
        var kept = Path.Combine(standing, "place");
        var torn = temp.Combine("standingX", "place");
        Directory.CreateDirectory(standing);

        foreach (var place in new[] { kept, torn })
        {
            using var holder = await MirrorLock.TakeAsync(native, locks, place, shared: false, _ => { }, null, token);
            holder.Restamp(writes: true);
        }

        // The record is the file's last bytes, the place whole as its holder wrote it.
        var path = MirrorLock.PathOf(locks, torn);
        var bytes = File.ReadAllBytes(path);
        var record = bytes.Length - Encoding.UTF8.GetByteCount(torn);

        switch (shape)
        {
            case "torn":
                bytes.AsSpan(record).Clear();
                break;
            case "relative":
                bytes.AsSpan(record, Path.GetPathRoot(torn)!.Length).Fill((byte)'x');
                break;
            default:
                bytes[record + Encoding.UTF8.GetByteCount(standing)] = 0;
                break;
        }

        File.WriteAllBytes(path, bytes);
        var opened = native.Opened;

        MirrorLock.Sweep(native, locks);

        Assert.Equal(2, native.Opened - opened);
        Assert.Equal([MirrorLock.PathOf(locks, kept)], Directory.GetFiles(locks));
    }

    /// <summary>
    /// A taker whose file is swept after it opened it and before it held it lets that file go once it holds it, and holds the
    /// one its name holds then: the next exclusive take waits for it, and one file stands at the name.
    /// </summary>
    [Fact]
    public async Task ATakerWhoseFileIsSweptBeforeItHoldsIt_HoldsTheOneItsNameHoldsNow()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var locks = temp.Combine("locks");
        var place = temp.Combine("gone", "place");

        using (var first = await MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, null, token))
        {
            first.Restamp(writes: true);
        }

        var sweeping = new SweptBeforeItsFirstHold(locks);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var taken = await MirrorLock.TakeAsync(sweeping, locks, place, shared: false, _ => { }, null, token);
        var next = MirrorLock.TakeAsync(new LockWaitReached(blocking), locks, place, shared: false, _ => { }, null, token);

        // The blocking take is reached: one that took the name's file at once would end instead.
        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, next));
        Assert.Equal(2, sweeping.Locks);
        Assert.Equal([MirrorLock.PathOf(locks, place)], Directory.GetFiles(locks));

        taken.Dispose();
        (await next).Dispose();
    }

    /// <summary>
    /// A sweep removes only the very file it holds: one made at its name after it opened its own - by another process's
    /// taker - is kept, and swept by the next sweep, as it records no place.
    /// </summary>
    [Fact]
    public async Task ASweep_RemovesOnlyTheFileItHolds_NeverOneMadeAtItsNameSince()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var locks = temp.Combine("locks");
        var place = temp.Combine("gone", "place");

        using (var holder = await MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, null, token))
        {
            holder.Restamp(writes: true);
        }

        var path = MirrorLock.PathOf(locks, place);
        var replacing = new ReplacedOnceHeld(locks, Path.GetFileName(path));

        MirrorLock.Sweep(replacing, locks);

        Assert.Equal((1, true), (replacing.Locks, File.Exists(path)));

        MirrorLock.Sweep(HeldDirectory.SystemNative, locks);

        Assert.False(File.Exists(path));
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
