using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The file a machine-wide mutex is held by besides itself on Linux and macOS (<see cref="MutexFile"/>), in a directory of the
/// test's own: one lock with the mutex and one wait, and the mutex alone where it cannot be held.
/// </summary>
public sealed class MachineWideLockTests
{
    private const string OnWindows = "Windows keeps a named mutex in the user's own objects, whatever the environment: no file goes with it.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The file held by another that has not this mutex - a process started with another place for its mutexes - keeps the lock
    /// from being held: a look is refused, a wait lasts no longer than its own window or its token, and each lets the mutex go
    /// again; let go, the waiting take has it, and nothing is left in the directory.
    /// </summary>
    [Fact]
    public async Task AFileAnotherHolds_KeepsTheLock_WithinTheMutexsOwnWait()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        using var elsewhere = opener.FileOf(name)!;

        Assert.True(elsewhere.Take(TimeSpan.Zero));
        Assert.Null(MachineWideMutex.TryHold(name, "a test's subject", opener));

        using (var here = MachineWideMutex.TryHoldHere(name, "a test's subject", opener))
        {
            Assert.False(here.Held);
        }

        Assert.Null(await MachineWideMutex.HoldAsync(name, "a test's subject", TimeSpan.FromMilliseconds(200), opener, Token, everyRunDecidesBy: false));
        Assert.True(MutexIsFree(name));

        using var ended = new CancellationTokenSource();
        var began = MachineWideHold.WaitBegins(name);
        var stopped = MachineWideMutex.HoldAsync(name, "a test's subject", Timeout.InfiniteTimeSpan, opener, ended.Token, everyRunDecidesBy: false);
        await began.WaitAsync(Token);
        await ended.CancelAsync();
        Assert.Null(await stopped);
        Assert.True(MutexIsFree(name));

        began = MachineWideHold.WaitBegins(name);
        var waiting = MachineWideMutex.HoldAsync(name, "a test's subject", Timeout.InfiniteTimeSpan, opener, Token, everyRunDecidesBy: false);
        await began.WaitAsync(Token);

        // The mutex first, and kept while the file is waited for.
        Assert.False(MutexIsFree(name));
        Assert.False(waiting.IsCompleted);

        elsewhere.Dispose();

        using (var taken = await waiting)
        {
            Assert.True(taken!.Waited > TimeSpan.Zero, $"waited {taken.Waited}");
            Assert.Equal([MutexFile.NameOf(name, new HostPlatform().MachineId.Id)], FilesOf(locks));
        }

        Assert.True(MutexIsFree(name));
        Assert.Empty(FilesOf(locks));
    }

    /// <summary>
    /// One that waited on a file its holder removed as it let it go holds nothing by it: a third that took the file made at the name since
    /// keeps it out until it lets go, and then it holds that one. Red where a lock on a file that no longer stands is taken for the lock.
    /// </summary>
    [Fact]
    public void AWaitOnAFileRemovedSince_TakesTheOneTheNameHolds()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        using var first = opener.FileOf(name)!;
        using var third = opener.FileOf(name)!;
        using var waits = new ManualResetEventSlim();
        using var came = new ManualResetEventSlim();
        Assert.True(first.Take(TimeSpan.Zero));

        // As the wait's lock comes, before the wait hears of it, the third takes the name's own.
        var native = new Between { Waits = waits.Set, Came = () =>
        {
            Assert.True(third.Take(TimeSpan.Zero));
            came.Set();
        } };
        using var second = (opener with { Native = native }).FileOf(name)!;
        var taken = false;
        var taking = TestThread.Start(() =>
        {
            while (!came.IsSet && !taken)
            {
                taken = second.Take(TimeSpan.FromMilliseconds(50));
            }

            taken |= second.Take(TimeSpan.FromMilliseconds(50));
        });
        waits.Wait(Token);
        first.Dispose();
        taking.Join();

        Assert.False(taken);
        Assert.Single(Directory.GetFileSystemEntries(locks));

        native.Came = () => { };
        third.Dispose();
        Assert.True(second.Take(TimeSpan.FromSeconds(30)));

        using var fourth = opener.FileOf(name)!;
        Assert.False(fourth.Take(TimeSpan.Zero));
    }

    /// <summary>
    /// Many that take the lock at once, each by a mutex of its own as processes started with places of their own have, are in it one at
    /// a time, though each removes the file as it lets it go. Red where one takes a file its last holder removed.
    /// </summary>
    [Fact]
    public void ManyTakesOfAFileEachRemoves_AreInItOneAtATime()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        var (within, most, times) = (0, 0, 0);

        var takers = Enumerable.Range(0, 8).Select(_ => TestThread.Start(() =>
        {
            for (var time = 0; time < 50; time++)
            {
                using var file = opener.FileOf(name)!;

                while (!file.Take(TimeSpan.FromSeconds(1)))
                {
                    Token.ThrowIfCancellationRequested();
                }

                most = Math.Max(most, Interlocked.Increment(ref within));
                times++;
                Interlocked.Decrement(ref within);
            }
        })).ToList();

        takers.ForEach(taker => taker.Join());

        Assert.Equal((1, 400), (most, times));
        Assert.Empty(Directory.GetFileSystemEntries(locks));
    }

    /// <summary>
    /// Where the file cannot be held - no home of the account, a directory that cannot be made, a file system that keeps no lock - the
    /// mutex is the lock alone, as it was, and that is said once, with why and what it leaves open; never refused.
    /// </summary>
    [Theory]
    [InlineData("home")]
    [InlineData("directory")]
    [InlineData("locks")]
    public void WhereTheFileCannotBeHeld_TheMutexIsTheLockAlone_SaidOnce(string missing)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        File.WriteAllText(temp.Combine("file"), string.Empty);
        opener = missing switch
        {
            "home" => opener with { Locks = () => null },
            "directory" => opener with { Locks = () => temp.Combine("file", "locks") },
            _ => opener with { Native = new KeepsNoLock() },
        };
        var told = new List<string>();

        using (Waits.TellingTo(one => told.Add(one.Line())))
        {
            for (var time = 0; time < 2; time++)
            {
                using var held = MachineWideMutex.TryHold(name, "a test's subject", opener);

                Assert.NotNull(held);
                Assert.Null(MachineWideMutex.TryHold(name, "a test's subject", opener));
            }

            using var here = MachineWideMutex.TryHoldHere(name, "a test's subject", opener);
            Assert.True(here.Held);
        }

        var line = Assert.Single(told);
        Assert.StartsWith("holds each machine-wide lock by the system's named mutex alone, with no file of it below the account's home: ", line, StringComparison.Ordinal);
        Assert.EndsWith(
            $"; a process of this account started with another {(OperatingSystem.IsMacOS() ? "TMPDIR" : "XDG_RUNTIME_DIR")} may hold the same lock beside it",
            line,
            StringComparison.Ordinal);
        Assert.Contains(missing switch { "home" => "the system keeps no home for this account", "directory" => temp.Combine("file"), _ => "no locks here" }, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// The files are kept where the mirrors' locks are, below the home the system keeps for the account, which every launch's isolation
    /// hides; and a test's own processes keep theirs in the test's state, never there.
    /// </summary>
    [Fact]
    public void TheFiles_AreKeptWithTheAccountsLocks_AndATestsInItsOwnState()
    {
        var host = new HostPlatform();

        Assert.Equal(UserState.AccountIsolationDirectory(host) is { } account ? GitWorkRecords.LocksIn(account) : null, MutexOpener.LocksOf(host));
        TestHost.IsKeptInTheProcesssOwnState(MutexOpener.OfTheSystem.Locks()!);
    }

    /// <summary>
    /// A home several machines share keeps a file of the mutex for each, and the mutex's scope is no part of its name; Windows,
    /// whose mutex is one whatever the environment, keeps none.
    /// </summary>
    [Fact]
    public void AFile_IsNamedByTheMutexAndTheMachine_AndWindowsKeepsNone()
    {
        Assert.Equal("dss-harness-run-0a1b-machine-1", MutexFile.NameOf(@"Global\dss-harness-run-0a1b", "machine/1"));
        Assert.Equal(OperatingSystem.IsWindows(), MutexOpener.OfTheSystem.FileOf(@"Global\dss-harness-run-0a1b") is null);
    }

    /// <summary>A sweep of the locks removes the file a killed holder left, and leaves one that is held and what is none of the tool's.</summary>
    [Fact]
    public void ASweep_RemovesTheFileAKilledHolderLeft_NeverOneHeld()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        using var held = MachineWideMutex.TryHold(name, "a test's subject", opener);

        // The sweep of 0.7.3 and 0.7.4 opens a file named by a digest in capitals alone, as a mirror's lock is: none of these.
        Assert.False(FileContentHash.SpellsInCapitals(MutexFile.NameOf(name, new HostPlatform().MachineId.Id)));

        File.WriteAllText(Path.Combine(locks, "dss-harness-run-left-machine"), string.Empty);
        File.WriteAllText(Path.Combine(locks, "another"), string.Empty);

        MirrorLock.Sweep(HeldDirectory.SystemNative, locks);

        Assert.Equal(
            new[] { "another", MutexFile.NameOf(name, new HostPlatform().MachineId.Id) }.Order(StringComparer.Ordinal),
            FilesOf(locks));
    }

    /// <summary>
    /// A look at a lock nobody holds takes it while a sweep holds the file a killed holder left for its own look: it waits for that
    /// look alone. Red where the sweep's hold is answered as another's.
    /// </summary>
    [Fact]
    public void ALook_WhileASweepHoldsTheFile_TakesTheLock()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        var path = Path.Combine(locks, MutexFile.NameOf(name, new HostPlatform().MachineId.Id));
        Directory.CreateDirectory(locks);
        File.WriteAllText(path, string.Empty);

        using var holds = new ManualResetEventSlim();
        using var goes = new ManualResetEventSlim();
        var sweeping = TestThread.Start(() => MirrorLock.Sweep(
            new Told
            {
                After = (of, wait) =>
                {
                    if (of == path && !wait)
                    {
                        holds.Set();
                        goes.Wait();
                    }
                },
            },
            locks));
        holds.Wait(Token);

        // The sweep goes on once the look waits for it, or has answered.
        using var file = (opener with { Native = new Told { Before = (_, wait) => { if (wait) { goes.Set(); } } } }).FileOf(name)!;
        var taken = file.Take(TimeSpan.Zero);
        goes.Set();
        sweeping.Join();

        Assert.True(taken);

        using var other = opener.FileOf(name)!;
        Assert.False(other.Take(TimeSpan.Zero));
    }

    /// <summary>
    /// A look that opened the file its holder then removed, and meets another's lock on that file, takes the lock: the file is nobody's
    /// lock any longer. Red where the hold of a file that no longer stands is answered as another's.
    /// </summary>
    [Fact]
    public void ALook_AtAFileRemovedSince_ThatAnotherHasLocked_TakesTheLock()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        using var first = opener.FileOf(name)!;
        Assert.True(first.Take(TimeSpan.Zero));

        var native = HeldDirectory.SystemNative;
        var path = Path.Combine(locks, MutexFile.NameOf(name, new HostPlatform().MachineId.Id));
        using var directory = HeldDirectory.Hold(native, temp.Path, locks, make: false);
        using var opened = directory.OpenLock(Path.GetFileName(path));
        var met = false;
        using var file = (opener with
        {
            Native = new Told
            {
                Before = (of, _) =>
                {
                    if (of == path && !met)
                    {
                        met = true;
                        first.Dispose();
                        Assert.True(native.Lock(opened, shared: false, wait: false, path));
                    }
                },
            },
        }).FileOf(name)!;

        Assert.True(file.Take(TimeSpan.Zero));
        Assert.True(met);
    }

    /// <summary>
    /// A wait for a file another holds that the system fails - a file system of a network that went - leaves the lock the other's: it is said and nothing is
    /// held, the mutex let go. Red where the mutex alone is taken for the lock beside that holder.
    /// </summary>
    [Fact]
    public async Task AWaitForAnothersHoldThatFails_IsSaid_AndHoldsNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, _, opener) = Scene(temp);
        using var elsewhere = opener.FileOf(name)!;
        Assert.True(elsewhere.Take(TimeSpan.Zero));
        var failing = opener with { Native = new Told { Before = (_, wait) => { if (wait) { throw new IOException("the locks are gone."); } } } };

        var failed = await Assert.ThrowsAsync<HarnessException>(async () => await MachineWideMutex.HoldAsync(name, "a test's subject", Timeout.InfiniteTimeSpan, failing, Token, everyRunDecidesBy: false));

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"The lock '{name}' on a test's subject is held by another process, and the wait for it failed, the system saying: the locks are gone. "
                + "Nothing it guards was read or changed: fix what the system said, and run the command again."),
            (failed.ExitCode, failed.Message));
        Assert.True(MutexIsFree(name));
    }

    /// <summary>
    /// Where the file that keeps looks and sweeps apart cannot be opened, a lock another holds is another's all the same: a look is refused,
    /// and a take that waits waits on and has it once it is let go. Red where that failure ends the take.
    /// </summary>
    [Fact]
    public async Task WhereNoSweepCanBeKeptApart_ALockAnotherHolds_IsRefusedOrWaitedFor()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        var (name, locks, opener) = Scene(temp);
        using var elsewhere = opener.FileOf(name)!;
        Assert.True(elsewhere.Take(TimeSpan.Zero));
        var asked = 0;
        var full = opener with
        {
            Native = new Told
            {
                Opens = file =>
                {
                    if (file == MutexFile.SweepName)
                    {
                        Interlocked.Increment(ref asked);
                        throw new IOException("no space left.");
                    }
                },
            },
        };

        Assert.Null(MachineWideMutex.TryHold(name, "a test's subject", full));

        var began = MachineWideHold.WaitBegins(name);
        var waiting = MachineWideMutex.HoldAsync(name, "a test's subject", Timeout.InfiniteTimeSpan, full, Token, everyRunDecidesBy: true);
        await Task.WhenAny(began, waiting);
        Assert.False(waiting.IsCompleted);
        elsewhere.Dispose();

        using var taken = await waiting;
        Assert.NotNull(taken);
        Assert.Equal([MutexFile.NameOf(name, new HostPlatform().MachineId.Id)], FilesOf(locks));
        Assert.True(asked > 0);
    }

    /// <summary>A lock's file is not made in a directory that is gone, which is said, never tried without an end.</summary>
    [Fact]
    public void ALocksFile_InADirectoryThatIsGone_IsSaidNotToBeFound()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), OnWindows);

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("locks"));
        using var directory = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Combine("locks"), make: false);
        Directory.Delete(temp.Combine("locks"));

        Assert.Throws<FileNotFoundException>(() => directory.OpenLock("lock"));
    }

    /// <summary>What stands in the directory of the locks, but the file that keeps looks and sweeps apart.</summary>
    private static IEnumerable<string?> FilesOf(string locks)
        => Directory.GetFileSystemEntries(locks).Select(Path.GetFileName).Where(file => file != MutexFile.SweepName).Order(StringComparer.Ordinal);

    private static (string Name, string Locks, MutexOpener Opener) Scene(TempDirectory temp)
    {
        var locks = temp.Combine("account", "locks");

        return (
            MachineWideMutex.NameFor("test", [temp.Path], ignoreCase: true),
            locks,
            new MutexOpener(MutexOpener.OfTheSystem.Create, TimeProvider.System) { Locks = () => locks });
    }

    /// <summary>Whether nobody holds the mutex itself, asked from a thread of its own.</summary>
    private static bool MutexIsFree(string name)
    {
        var free = false;

        TestThread.Start(() =>
        {
            using var mutex = new Mutex(initiallyOwned: false, name);
            free = MachineWideMutex.Wait(mutex, TimeSpan.Zero);

            if (free)
            {
                mutex.ReleaseMutex();
            }
        }).Join();

        return free;
    }

    /// <summary>A system that says as a wait for a lock begins, and as it comes, before whoever waits hears of it.</summary>
    private sealed class Between : PassThroughNative
    {
        public Action Waits { get; init; } = () => { };

        public Action Came { get; set; } = () => { };

        public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
        {
            if (!wait)
            {
                return base.Lock(file, shared, wait, path);
            }

            Waits();
            var held = base.Lock(file, shared, wait, path);
            Came();
            return held;
        }
    }

    /// <summary>A system that says of each lock asked for its file and whether it is waited for, before it is asked, and once it is taken.</summary>
    private sealed class Told : PassThroughNative
    {
        public Action<string> Opens { get; init; } = _ => { };

        public override SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path)
        {
            Opens(name);
            return base.OpenLock(parent, name, path);
        }

        public Action<string, bool> Before { get; init; } = (_, _) => { };

        public Action<string, bool> After { get; init; } = (_, _) => { };

        public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
        {
            Before(path, wait);

            if (!base.Lock(file, shared, wait, path))
            {
                return false;
            }

            After(path, wait);
            return true;
        }
    }

    /// <summary>A file system that keeps no lock.</summary>
    private sealed class KeepsNoLock : PassThroughNative
    {
        public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path) => throw new IOException($"'{path}': no locks here");
    }
}
