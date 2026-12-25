using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// The machine-wide lock every read-decide-write here is taken under, opened through the race the
/// runtime's own first opening has on Linux and macOS.
/// </summary>
public sealed class MachineWideMutexTests
{
    /// <summary>
    /// The lock is named for the tool, the subject's kind and a digest of its paths - one name for the same paths in any
    /// order, and, where the platform ignores case, in any case.
    /// </summary>
    [Fact]
    public void TheName_IsTheToolsTheKindsAndADigestOfThePaths()
    {
        var paths = new[] { Path.Combine(Path.GetTempPath(), "b"), Path.Combine(Path.GetTempPath(), "a") };
        var name = MachineWideMutex.NameFor("run", paths, ignoreCase: true);

        Assert.Matches(@"^Global\\dss-harness-run-[0-9a-f]{32}$", name);
        Assert.Equal(name, MachineWideMutex.NameFor("run", [.. paths.Reverse()], ignoreCase: true));
        Assert.Equal(name, MachineWideMutex.NameFor("run", [.. paths.Select(path => path.ToUpperInvariant())], ignoreCase: true));
    }

    /// <summary>
    /// An open that fails for a moment - as two processes racing to create the runtime's directory for named mutexes make
    /// it fail - is tried again after a wait that doubles from the first, and the mutex it then opens is the one returned.
    /// </summary>
    [Fact]
    public async Task AnOpenThatFailsForAMoment_IsTriedAgain_ALittleLaterEachTime()
    {
        var name = MachineWideMutex.NameFor("test", [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], ignoreCase: true);
        var clock = new TimerClock();
        var tries = 0;

        using var mutex = await ClockDrive.UntilEndedAsync(
            clock,
            Task.Run(() => MachineWideMutex.Open(
                name,
                "a test's subject",
                new MutexOpener(_ => ++tries switch
                {
                    1 => throw new IOException("One or more system calls failed: stat(\"/tmp/.dotnet/shm\", ...) == -1; errno == ENOENT;"),
                    2 => throw new IOException("One or more system calls failed: mkdir(\"/tmp/.dotnet/shm\", ...) == -1; errno == EEXIST;"),
                    _ => new Mutex(initiallyOwned: false, name),
                },
                clock))),
            MachineWideMutex.FirstWait,
            mostSteps: 10,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, tries);
        Assert.Equal(MachineWideMutex.FirstWait * 3, clock.Moved);
        Assert.True(MachineWideMutex.Wait(mutex, TimeSpan.FromSeconds(5)));
        mutex.ReleaseMutex();
    }

    /// <summary>
    /// An open the system fails in a new way each time is tried again for as long as it does - past any count of tries:
    /// nine failures, each saying something new, the system's abort of the open among them, and then the mutex.
    /// </summary>
    [Fact]
    public async Task TheMutexOpen_IsRetriedWhileTransient()
    {
        var name = MachineWideMutex.NameFor("test", [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], ignoreCase: true);
        var clock = new TimerClock();
        var tries = 0;

        using var mutex = await ClockDrive.UntilEndedAsync(
            clock,
            Task.Run(() => MachineWideMutex.Open(
                name,
                "a test's subject",
                new MutexOpener(_ => ++tries switch
                {
                    5 => throw new OperationCanceledException("the system ended the open."),
                    <= 9 => throw new IOException($"One or more system calls failed: mkdir(\"/tmp/.dotnet/shm/global\", ...) == -1; errno == EEXIST; try {tries}"),
                    _ => new Mutex(initiallyOwned: false, name),
                },
                clock))),
            Waits.SaidEvery,
            mostSteps: 20,
            TestContext.Current.CancellationToken);

        Assert.Equal(10, tries);
        Assert.True(MachineWideMutex.Wait(mutex, TimeSpan.FromSeconds(5)));
        mutex.ReleaseMutex();
    }

    /// <summary>
    /// One that fails the same way twice is said as the file failure the harness met that it is (16), naming the lock, what
    /// the system said and the fix, the failure kept as its cause - never an internal error, never a refusal that would end a
    /// run of which this machine is one host, and never a run that goes on without the lock: the same answer twice is one
    /// no further try changes. The anchors topic says it among its 16s.
    /// </summary>
    [Fact]
    public async Task AnOpenThatKeepsFailing_IsAFileFailure_NamingTheLockAndWhatTheSystemSaid()
    {
        var clock = new TimerClock();
        var tries = 0;

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => ClockDrive.UntilEndedAsync(
            clock,
            Task.Run(() => MachineWideMutex.Open(
                @"Global\dss-harness-test-lock",
                "a test's subject",
                new MutexOpener(_ =>
                {
                    tries++;
                    throw new IOException("One or more system calls failed: mkdir(\"/tmp/.dotnet/shm/global\", ...) == -1; errno == ENOSPC.");
                },
                clock))),
            Waits.SaidEvery,
            mostSteps: 10,
            TestContext.Current.CancellationToken));

        Assert.Equal(2, tries);
        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.IsType<IOException>(refusal.InnerException);
        Assert.False(refusal.EndsEveryRun);
        Assert.Contains(
            $"  {HarnessExit.FileFailed}  a registry, or a file git lists, cannot be read, the directories at the",
            DssHarness.Core.Help.HelpTopics.Render("anchors"),
            StringComparison.Ordinal);
        Assert.Contains("or the machine-wide lock on the registries", DssHarness.Core.Help.HelpTopics.Render("anchors"), StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words($"A lock that belongs to another user writes nothing and exits {HarnessExit.Refused}, and one the system will not open exits {HarnessExit.FileFailed}, a file failure of the harness's own."),
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("anchors")),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("A lock that belongs to another user writes nothing and exits 13, and one the system will not open stops the command (exit 16, a file failure the harness met)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Equal(
            "The lock 'Global\\dss-harness-test-lock' on a test's subject could not be opened, the system refusing it the same way twice, saying: "
            + "One or more system calls failed: mkdir(\"/tmp/.dotnet/shm/global\", ...) == -1; errno == ENOSPC. Nothing it guards was read or changed, "
            + "and nothing can run on this machine until it opens: fix what the system said, and run the command again.",
            refusal.Message);
    }

    /// <summary>
    /// A wait the system ends before the window has passed is waited again, for what is left of the window by a clock that
    /// never steps. Linux ends a wait for a named mutex at a deadline on the wall clock, which a WSL clock stepping forward
    /// by 24.8 seconds passes at once: a wait half a second old ended as though the whole window had passed.
    /// </summary>
    [Fact]
    public void AWaitEndedBeforeItsWindow_IsWaitedAgain_ForWhatIsLeftOfIt()
    {
        var elapsed = TimeSpan.Zero;
        var asked = new List<TimeSpan>();

        var taken = MachineWideMutex.Wait(
            slice =>
            {
                asked.Add(slice);
                elapsed += TimeSpan.FromMilliseconds(500);
                return asked.Count == 2;
            },
            TimeSpan.FromSeconds(10),
            () => elapsed);

        Assert.True(taken);
        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(9.5)], asked);
    }

    /// <summary>
    /// A mutex nobody lets go of is given up on once the window has passed by that clock, and not before: a wait the system
    /// ends early is waited again, and one that lasts to the end of the window is the last. A window of nothing is one try.
    /// </summary>
    [Theory]
    [InlineData(10_000, new[] { 10_000.0, 9_800.0 })]
    [InlineData(0, new[] { 0.0 })]
    public void AMutexNobodyLetsGoOf_IsGivenUpOnOnceTheWindowHasPassed(int windowMilliseconds, double[] expected)
    {
        var elapsed = TimeSpan.Zero;
        var asked = new List<TimeSpan>();

        var taken = MachineWideMutex.Wait(
            slice =>
            {
                asked.Add(slice);

                // The first wait ended early, by a step; any after it lasts what it was given.
                elapsed += asked.Count == 1 && slice > TimeSpan.Zero ? TimeSpan.FromMilliseconds(200) : slice;
                return false;
            },
            TimeSpan.FromMilliseconds(windowMilliseconds),
            () => elapsed);

        Assert.False(taken);
        Assert.Equal(expected.Select(TimeSpan.FromMilliseconds), asked);
    }

    /// <summary>
    /// A window already passed when the wait first looks - its thread held up past it - is one try that does not wait: what
    /// is left of it is never handed to the system below nothing, which reads one millisecond below as for ever, and
    /// refuses the rest.
    /// </summary>
    [Fact]
    public void AWindowAlreadyPassedAtTheFirstLook_IsOneTryThatDoesNotWait()
    {
        var asked = new List<TimeSpan>();

        var taken = MachineWideMutex.Wait(
            slice =>
            {
                asked.Add(slice);
                return false;
            },
            TimeSpan.FromMilliseconds(500),
            () => TimeSpan.FromSeconds(1));

        Assert.False(taken);
        Assert.Equal([TimeSpan.Zero], asked);
    }

    /// <summary>
    /// A mutex whose holder ended holding it - a thread here, as a process killed holding one is elsewhere - is taken, as one
    /// let go is: everything it guards is written by replacing a whole file, so nothing its holder left is half written.
    /// Taken once: one release lets it go, for whoever waits next. Waited for again, as one not taken, it would be this
    /// thread's twice, and still held once the lock was let go.
    /// </summary>
    [Fact]
    public void AMutexItsHolderEndedHolding_IsTakenOnce()
    {
        using var mutex = new Mutex();
        var takenNext = false;

        TestThread.Start(() => mutex.WaitOne()).Join();

        Assert.True(MachineWideMutex.Wait(mutex, TimeSpan.FromSeconds(5)));
        mutex.ReleaseMutex();

        TestThread.Start(() =>
        {
            takenNext = mutex.WaitOne(0);

            if (takenNext)
            {
                mutex.ReleaseMutex();
            }
        }).Join();

        Assert.True(takenNext, "the mutex was still held once it was let go: it had been taken twice");
    }

    /// <summary>
    /// A hold, for work that awaits while it holds the mutex, keeps every other holder out until it is let go, and is let
    /// go from whichever thread lets it go: a mutex is released by the thread that took it, and the work's last await may
    /// end on any thread. Let go twice, it is let go once.
    /// </summary>
    [Fact]
    public void AHold_KeepsEveryOtherOutUntilLetGo_FromWhicheverThreadLetsItGo()
    {
        var name = MachineWideMutex.NameFor("test", [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], ignoreCase: true);
        var hold = MachineWideMutex.TryHold(name, "a test's subject");

        Assert.NotNull(hold);
        Assert.Null(MachineWideMutex.TryHold(name, "a test's subject"));

        TestThread.Start(hold.Dispose).Join();

        Assert.True(hold.Released);

        hold.Dispose();

        using var next = MachineWideMutex.TryHold(name, "a test's subject");

        Assert.NotNull(next);
        Assert.False(next.Released);
    }

    /// <summary>
    /// The mutex of a file every run reads and writes to decide - the run lock's among them - that the system will not open
    /// the same way twice ends every run alike (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), in the code of a file
    /// failure the harness met: the run ends on it once (<see cref="KnownCauses.RefusalOfTheRun"/>), never each leg failed
    /// by it in turn. The architecture says so.
    /// </summary>
    [Fact]
    public async Task AnOpenThatKeepsFailing_UnderAFileEveryRunDecidesBy_EndsEveryRunAlike()
    {
        var clock = new TimerClock();

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => ClockDrive.UntilEndedAsync(
            clock,
            Task.Run(() => MachineWideMutex.Open(
                @"Global\dss-harness-test-lock",
                "'lock.json'",
                new MutexOpener(_ => throw new IOException("No space left on device."),
                clock),
                everyRunDecidesBy: true)),
            Waits.SaidEvery,
            mostSteps: 10,
            TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, true), (refusal.ExitCode, refusal.EndsEveryRun));
        Assert.Same(refusal, KnownCauses.RefusalOfTheRun(refusal));
        Assert.Contains(
            Prose.Words("the mutex its change is made under that the system will not open among them (`MachineWideMutex.HoldAsync`'s `everyRunDecidesBy`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>A mutex another user holds is refused at once: no retry makes it this user's.</summary>
    [Fact]
    public void AMutexAnotherUserHolds_IsRefusedAtOnce()
    {
        var tries = 0;

        var refusal = Assert.Throws<HarnessException>(() => MachineWideMutex.Open(
            @"Global\dss-harness-test-lock",
            "a test's subject",
            new MutexOpener(_ =>
            {
                tries++;
                throw new UnauthorizedAccessException();
            },
            TimeProvider.System)));

        Assert.Equal(1, tries);
        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("belongs to another user", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A take that holds only where nobody holds opens the mutex through the one open of a named mutex, its opener the seam a
    /// test faults it through (<see cref="MutexOpener"/>): an open another user's mutex refuses is that refusal, the open tried
    /// once and nothing held - never an open of the system's spelt out beside it.
    /// </summary>
    [Fact]
    public void ATakeThatHoldsOnlyWhereFree_OpensThroughTheOneOpener()
    {
        var name = MachineWideMutex.NameFor("test", [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], ignoreCase: true);
        var asked = new List<string>();

        var refusal = Assert.Throws<HarnessException>(() => MachineWideMutex.TryHold(
            name,
            "a test's subject",
            new MutexOpener(
                opened =>
                {
                    asked.Add(opened);
                    throw new UnauthorizedAccessException();
                },
                TimeProvider.System)));

        Assert.Equal(
            (HarnessExit.Refused, $"The lock '{name}' on a test's subject belongs to another user on this machine, so nothing it guards was read or changed."),
            (refusal.ExitCode, refusal.Message));
        Assert.Equal([name], asked);
    }

    /// <summary>
    /// A waiting take waits for the mutex and says it waited, taking it where its holder let it go before the wait's whole
    /// window passed - the caller awaiting the hold, so the thread that waits is the hold's own; a take whose first look
    /// found it free says it waited not at all.
    /// </summary>
    [Fact]
    public async Task AWaitingTake_WaitsForTheMutex_AndSaysItWaited()
    {
        var name = Name();
        using var held = MachineWideMutex.TryHold(name, "a test's subject");

        Assert.NotNull(held);
        Assert.Equal(TimeSpan.Zero, held.Waited);

        var began = MachineWideHold.WaitBegins(name);
        var waiting = MachineWideMutex.HoldAsync(name, "a test's subject", Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken);

        // Let go only once the take met the hold and waits: it has waited then, however loaded the machine is.
        await began.WaitAsync(TestContext.Current.CancellationToken);
        Assert.False(waiting.IsCompleted, "the take answered while the mutex was held");

        held.Dispose();

        using var taken = await waiting;

        Assert.NotNull(taken);
        Assert.True(taken.Waited > TimeSpan.Zero, $"waited {taken.Waited}");
    }

    /// <summary>
    /// A waiting take whose window passes without the mutex answers null, and one a token ends while it waits answers null:
    /// neither holds what it did not take, so the mutex is free the moment its one holder lets it go.
    /// </summary>
    [Fact]
    public async Task AWaitingTake_ItsWindowPassedOrItsTokenEnded_AnswersNull_HoldingNothing()
    {
        var name = Name();
        using var held = MachineWideMutex.TryHold(name, "a test's subject");

        Assert.NotNull(held);
        Assert.Null(await MachineWideMutex.HoldAsync(name, "a test's subject", TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));

        using var ended = new CancellationTokenSource();
        var began = MachineWideHold.WaitBegins(name);
        var waiting = MachineWideMutex.HoldAsync(name, "a test's subject", Timeout.InfiniteTimeSpan, ended.Token);

        await began.WaitAsync(TestContext.Current.CancellationToken);
        await ended.CancelAsync();

        Assert.Null(await waiting);

        held.Dispose();

        using var next = MachineWideMutex.TryHold(name, "a test's subject");

        Assert.NotNull(next);
    }

    private static string Name()
        => MachineWideMutex.NameFor("test", [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], ignoreCase: true);
}
