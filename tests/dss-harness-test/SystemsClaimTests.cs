using System.Runtime.Versioning;
using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The claim that keeps one change of a record every system of a machine changes whole - Windows and its WSL, whose named
/// mutexes are each their own system's - is one file made by one create: whoever makes it holds the change, every other
/// waits until it is let go, and only the system of a holder that ended takes its claim back.
/// </summary>
public sealed class SystemsClaimTests
{
    private const string Machine = "the-machine";

    private const string ThisSystem = "the-windows-machine-guid";

    private const string OtherSystem = "the-distributions-machine-id";

    /// <summary>
    /// This system's mutex of <paramref name="record"/>, held until disposed: the token a claim of it is taken with
    /// (<see cref="SystemsClaim.Take"/>), which only a take of the record's own mutex gives. Each of these tests stands in
    /// for many processes of two systems in one process, which each hold their own system's mutex of the record; the one
    /// hold stands for each of theirs.
    /// </summary>
    /// <param name="record">The record whose claim is taken.</param>
    internal static RecordMutex MutexOf(string record)
        => Taken(record)!;

    /// <summary>This system's mutex of <paramref name="record"/>, asked with no wait by a thread that holds <paramref name="held"/> already.</summary>
    private static RecordMutex? Taken(string record, params string[] held)
        => RecordMutex.Take(TestFiles.Here, record, held.ToHashSet(StringComparer.Ordinal), TimeSpan.Zero, _ => { }, TimeProvider.System, MutexOpener.OfTheSystem, CancellationToken.None);

    /// <summary>
    /// A claim is taken only with this system's mutex of its record held: one asked with a hold already let go - which
    /// guards nothing, so another maker of this system could be writing the temporary the take would remove as a killed
    /// maker's - is refused before anything is made or removed, the temporary such a maker left standing as it stands.
    /// </summary>
    [Fact]
    public void AClaimAskedWithAMutexLetGo_IsRefused_BeforeAnythingIsMadeOrRemoved()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!).FullName;
        var making = TemporaryOf(claimPath, ThisSystem);
        File.WriteAllText(making, "being made");
        var letGo = MutexOf(record);
        letGo.Dispose();

        var refused = Assert.Throws<ArgumentException>(() => new SystemsClaim(new HarnessFactory().FileSystem, new Processes(100, ThisSystem))
            .Take(letGo, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken));

        Assert.Equal(
            $"The claim of '{record}' is taken under this system's mutex of it, held, and that mutex was let go. (Parameter 'mutex')",
            refused.Message);
        Assert.Equal([making], Directory.GetFiles(directory));
        Assert.Equal("being made", File.ReadAllText(making));
    }

    /// <summary>
    /// Two holders racing through the claim: the other system's makes it first - its create answers, and this one's finds
    /// it there - so this one waits, never reading the record beside it, and takes the claim only once the other has let it
    /// go; while this one holds it, a holder of the other system is held off in its turn. One wins at a time: two systems
    /// each changing the record in the same instant was what a mutex of each system's own let through.
    /// </summary>
    [Fact]
    public void TwoHoldersRacingThroughTheClaim_OneWins_AndTheOtherTakesItOnlyOnceItIsLetGo()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var files = new Racing(new HarnessFactory().FileSystem, claimPath, new ClaimHolder(Machine, 200, "stamp-200", OtherSystem));
        var told = new List<string>();

        using (new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.True(File.Exists(claimPath));

            // The other system's holder, asking now, is held off: its stop ends its wait, with nothing taken.
            using var stop = new CancellationTokenSource();
            stop.Cancel();

            Assert.Throws<StoppedLeavingException>(() => new SystemsClaim(new HarnessFactory().FileSystem, new Processes(200, OtherSystem)).Take(
                mutex,
                _ => { },
                TimeProvider.System,
                stop.Token));
            Assert.True(File.Exists(claimPath));
        }

        // Its create, the other's that answered first and found it there, then its own; its reads, the other's holder and
        // the claim gone as it was read.
        Assert.Equal((3, 2), (files.Creates, files.ClaimReads));
        // The other system's holder, which this one cannot ask after, is waited for naming the way out of a change asked by
        // a command with no --force-lock: the claim, removed once its holder has ended or is known to hold nothing.
        Assert.StartsWith(
            $"waits for the claim '{claimPath}' on '{record}' to be let go: another program holds it (pid 200 in another system holds its claim '{claimPath}' "
                + $"(that system - Windows, or a WSL distribution of it - cannot be asked from this one whether it still runs; once it has ended, or is known to hold nothing, '{claimPath}' "
                + "may be removed: removing it lets the next change of the record go on; removed while a change of the record still holds it, two changes of "
                + "the record would each write over the other's))",
            told[0],
            StringComparison.Ordinal);

        // Let go, it is gone: the next change of either system makes it anew.
        Assert.False(File.Exists(claimPath));
    }

    /// <summary>
    /// A claim whose maker was killed on one side of this machine's own isolation is taken back on the other by the file's own hold, which the kernel keeps for both: one left
    /// inside met outside, and one left outside met inside, where nothing can ask after that process. One a live process outside holds is waited on inside, said to be outside this isolation.
    /// Red where a claim is judged by its maker alone: it is waited on for good.
    /// </summary>
    [Fact]
    public async Task AClaimLeftAcrossTheSystemsOwnIsolation_IsTakenBack_AndALiveOneIsWaitedOn()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, temp.Path, system: true, string.Empty, "isolation");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var token = TestContext.Current.CancellationToken;

        // Windows takes a claim away with the process that held it open, however it ended; elsewhere it is left. Left inside, met outside.
        var left = Path.Combine(launch.Worktree, "left-inside.json");
        Assert.Equal("taken", await InsideAsync(left, "leave"));
        Assert.Equal(!OperatingSystem.IsWindows(), File.Exists(SystemsClaim.Of(left)));
        Assert.Equal("taken", Take(left, line => throw new InvalidOperationException(line)));

        // Left outside, met inside.
        var met = Path.Combine(launch.Worktree, "left-outside.json");
        var leaving = TestHost.ChildRequest(TakesAClaim, met, "leave");
        Assert.Equal("taken", (await new HarnessFactory().ProcessRunner.RunAsync(leaving, token)).StandardOutput.Trim());
        Assert.Equal(!OperatingSystem.IsWindows(), File.Exists(SystemsClaim.Of(met)));
        Assert.Equal("taken", await InsideAsync(met, "take"));

        // Held outside by a live process: waited on inside.
        var live = Path.Combine(launch.Worktree, "live-outside.json");
        using var mutex = MutexOf(live);
        using var held = new SystemsClaim(new HarnessFactory().FileSystem, new ProcessIdentity(new HostPlatform())).Take(mutex, _ => { }, TimeProvider.System, token);
        Assert.StartsWith("waits for", await InsideAsync(live, "take"), StringComparison.Ordinal);
        Assert.True(File.Exists(SystemsClaim.Of(live)));

        async Task<string> InsideAsync(string record, string then)
        {
            var child = TestHost.ChildRequest(TakesAClaim, record, then);
            var ran = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, child.Environment, child.FileName, [.. child.Arguments]);

            return $"{ran.StandardOutput}{ran.StandardError}".Trim();
        }
    }

    /// <summary>The child that takes the claim of the record its first argument names, and ends still holding it where its second is <c>leave</c>.</summary>
    internal const string TakesAClaim = "take-a-claim";

    /// <summary>What <see cref="TakesAClaim"/> runs.</summary>
    internal static int TakeAClaim(TextWriter output, string[] arguments)
    {
        void Ends(string said)
        {
            output.WriteLine(said);
            output.Flush();

            // As a killed process ends: nothing it holds is let go.
            Environment.Exit(0);
        }

        var said = Take(arguments[0], Ends, () => { if (arguments[1] == "leave") { Ends("taken"); } });
        output.WriteLine(said);

        return 0;
    }

    /// <summary>Takes the claim of <paramref name="record"/> and lets it go, telling <paramref name="waits"/> the wait where it is waited for.</summary>
    private static string Take(string record, Action<string> waits, Action? held = null)
    {
        using var mutex = MutexOf(record);
        using var claimed = new SystemsClaim(TestFiles.Here, new ProcessIdentity(new HostPlatform())).Take(
            mutex,
            told =>
            {
                if (told.Line() is var line && !line.StartsWith("removes", StringComparison.Ordinal))
                {
                    waits(line);
                }
            },
            TimeProvider.System,
            TestContext.Current.CancellationToken);
        held?.Invoke();

        return "taken";
    }

    /// <summary>
    /// A live claim of the other system is never taken, however many looks find it standing and whatever the asking command
    /// was given: a forced take of a host's copy waits on the claim on the record of holds, its wait naming the claim's file,
    /// removed once its holder has ended or is known to hold nothing, never --force-lock, until the work's stop ends it at the
    /// fourth look - nothing
    /// taken, nothing written, the claim as its holder made it. A take that took it once its mark outlived a ten
    /// milliseconds' wait took a claim a live change of the other system held, and both changed the record at once.
    /// </summary>
    [Fact]
    public async Task ALiveClaimOfTheOtherSystem_IsNeverTaken_ByAForcedTake_HoweverManyLooksFindIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var record = Path.Combine(state.Path, "host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        using var stop = new CancellationTokenSource();
        var files = new Looked(factory.FileSystem, claimPath, stopAtLook: 4, stop);
        var told = new List<string>();
        var runLock = new RunLock(files, factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" };
        var live = new ClaimHolder(factory.Identity.CurrentMachine, 200, "stamp-200", OtherSystem);

        Left(claimPath, live);

        using (FileHolds.StoppedBy(stop.Token))
        using (Waits.TellingTo(wait => told.Add(wait.Line())))
        {
            await Assert.ThrowsAsync<StoppedLeavingException>(() => runLock.TryAcquireAsync(layout, request, LockForce.Given, TestContext.Current.CancellationToken));
        }

        Assert.Equal(4, files.Looks);
        Assert.Equal(live, Holder(claimPath));
        Assert.False(File.Exists(record));
        Assert.DoesNotContain("--force-lock", factory.StandardError.ToString() + factory.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            $"pid 200 in another system holds its claim '{claimPath}' (that system - Windows, or a WSL distribution of it - cannot be asked from this one "
                + $"whether it still runs; once it has ended, or is known to hold nothing, '{claimPath}' may be removed: removing it lets the next change of the record go on; removed "
                + "while a change of the record still holds it, two changes of the record would each write over the other's))",
            told[0],
            StringComparison.Ordinal);
    }

    /// <summary>
    /// On a file system that keeps no second name for a file - exFAT or FAT off Windows, whose <c>link</c> answers EPERM - the
    /// claim is born whole by a rename that never replaces (<c>renameat2</c>'s <c>RENAME_NOREPLACE</c>, <c>renamex_np</c>'s
    /// <c>RENAME_EXCL</c>): taken naming its maker from the moment it stands, held off from another - whose rename finds it
    /// standing - nothing of it left beside it, and gone once let go. Made in place there, a claim whose maker was killed
    /// as it wrote it stood part-made, and was removed by whoever found it so twice - a live maker's among them.
    /// </summary>
    [Fact]
    public void AClaimOnAFileSystemThatKeepsNoSecondName_IsBornWholeByARenameThatNeverReplaces()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename that never replaces, on any file system.");
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var directory = Path.GetDirectoryName(claimPath)!;
        var renames = new List<string>();
        var refusing = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (_, name) => throw new IOException($"'{name}' could not be made a second name: Operation not permitted", 1),
            (from, to) =>
            {
                renames.Add(to);
                return !OperatingSystem.IsWindows() && UnixFiles.RenamedReplacingNothing(from, to);
            });
        Directory.CreateDirectory(directory);

        var files = new KeepsMade(refusing);

        using (new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal([claimPath], Directory.GetFiles(directory));
            Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true), HeldBy(files.Made));

            using var stop = new CancellationTokenSource();
            stop.Cancel();

            Assert.Throws<StoppedLeavingException>(() => new SystemsClaim(refusing, new Processes(200, OtherSystem)).Take(
                mutex,
                _ => { },
                TimeProvider.System,
                stop.Token));
            Assert.Equal([claimPath], Directory.GetFiles(directory));
        }

        Assert.Equal([claimPath, claimPath], renames);
        Assert.Empty(Directory.GetFiles(directory));
    }

    /// <summary>
    /// A <c>link</c> answered ENOTSUP - macOS's answer on a file system that keeps no second name for a file, as the system
    /// running numbers it (<see cref="Core.Platform.UnixErrors.OptionNotSupported"/>) - is read as that file system's refusal,
    /// as Linux's EPERM is: the claim is born whole by a rename that never replaces, and gone once let go. Read as EPERM
    /// alone, every change of a lock in such a checkout on macOS ended 16 with no remedy.
    /// </summary>
    [Fact]
    public void AClaimWhoseLinkIsAnsweredNotSupported_AsMacOSAnswers_IsBornWholeByARenameThatNeverReplaces()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename that never replaces, on any file system.");
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var directory = Path.GetDirectoryName(claimPath)!;
        var renames = new List<string>();
        var refusing = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (_, name) => throw new IOException($"'{name}' could not be made a second name: Operation not supported", Core.Platform.UnixErrors.OptionNotSupported),
            (from, to) =>
            {
                renames.Add(to);
                return !OperatingSystem.IsWindows() && UnixFiles.RenamedReplacingNothing(from, to);
            });
        Directory.CreateDirectory(directory);

        var files = new KeepsMade(refusing);

        using (new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal([claimPath], Directory.GetFiles(directory));
            Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true), HeldBy(files.Made));
        }

        Assert.Equal([claimPath], renames);
        Assert.Empty(Directory.GetFiles(directory));
    }

    /// <summary>
    /// On a file system that keeps no second name for a file and takes no rename that never replaces - a kernel or a C
    /// library with none, or a file system answering the flag EINVAL or ENOTSUP - the claim is made in place by an exclusive
    /// create, the one step left: taken, held off from another, nothing of it left beside it, and gone once let go. Made by
    /// <c>link</c> alone, every change of a lock in such a checkout ended 16 with no remedy.
    /// </summary>
    [Fact]
    public void AClaimOnAFileSystemThatTakesNeitherStep_IsMadeInPlace_HeldOff_AndGoneOnceLetGo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename that never replaces, on any file system.");
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var directory = Path.GetDirectoryName(claimPath)!;
        var refusing = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (_, name) => throw new IOException($"'{name}' could not be made a second name: Operation not permitted", 1),
            (_, _) => false);
        Directory.CreateDirectory(directory);

        using (new SystemsClaim(refusing, new Processes(100, ThisSystem)).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal([claimPath], Directory.GetFiles(directory));

            using var stop = new CancellationTokenSource();
            stop.Cancel();

            Assert.Throws<StoppedLeavingException>(() => new SystemsClaim(refusing, new Processes(200, OtherSystem)).Take(
                mutex,
                _ => { },
                TimeProvider.System,
                stop.Token));
        }

        Assert.Empty(Directory.GetFiles(directory));
    }

    /// <summary>
    /// A claim made in place whose make fails - its writing, as a full disk's does, or, written whole, the disk asked to hold
    /// it - is taken back from there and why it failed said; and where it cannot be taken back either, both are said, and how
    /// it stands: part-made, nobody can read whose it is, so every later change of the record waits on it until it is removed
    /// by hand; whole, it names this process, whose next change of the record removes it. Red where its removal is asked with
    /// nothing said beside it (PhysicalFileSystem.MadeInPlace): only why it could not be removed was said, and neither why the
    /// make failed nor that a claim stands there; or where one written whole is said to stand part-made.
    /// </summary>
    /// <param name="whole">Whether it was written whole, and only the disk would not say it holds it.</param>
    /// <param name="stays">Whether it cannot be removed either.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AClaimMadeInPlaceWhoseMakeFails_SaysWhy_AndHowItIsLeftStanding(bool whole, bool stays)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename that never replaces, on any file system.");
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var filling = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (_, name) => throw new IOException($"'{name}' could not be made a second name: Operation not permitted", 1),
            (_, _) => false)
        {
            Native = new RemovalRefused(stays ? Path.GetFileName(claimPath) : null),
            Writing = (made, contents) =>
            {
                made.Write(whole ? contents : contents.AsSpan(0, 8));

                if (!whole && Path.GetFileName(made.Name) == Path.GetFileName(claimPath))
                {
                    throw new IOException("There is not enough space on the disk.");
                }
            },
            Settling = made =>
            {
                if (whole && Path.GetFileName(made.Name) == Path.GetFileName(claimPath))
                {
                    throw new IOException("There is not enough space on the disk.");
                }
            },
        };

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        var failed = Assert.Throws<HarnessException>(
            () => new SystemsClaim(filling, new Processes(100, ThisSystem)).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken));
        var left = stays
            ? $" Then, met beside it: '{claimPath}' is left standing, {(whole ? "naming its maker" : "part-made")}: it could not be taken back as its make failed: The directory may no longer be written."
            : string.Empty;

        Assert.Equal(
            (HarnessExit.FileFailed, true, $"The claim '{claimPath}' that keeps each change of '{record}' whole could not be taken: There is not enough space on the disk.{left} Until it can be, that record is not changed."),
            (failed.ExitCode, failed.EndsEveryRun, failed.Message));
        Assert.Equal(stays ? [claimPath] : [], Directory.GetFiles(Path.GetDirectoryName(claimPath)!));

        if (whole && stays)
        {
            Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true), Holder(claimPath));

            var told = new List<string>();

            using (new SystemsClaim(new HarnessFactory().FileSystem, new Processes(100, ThisSystem)).Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken))
            {
                Assert.Equal([$"removes the claim '{claimPath}' on '{record}': it was left by this very process, which holds no change of it"], told);
            }
        }
    }

    /// <summary>
    /// What a claim holds is in its file once it is written, before anything asks the disk to hold it, in its temporary and in
    /// place alike: nothing is held back for the close to write. Red where either is opened with a buffer
    /// (PhysicalFileSystem.Temporary, PhysicalFileSystem.MadeInPlace): on a full disk what was held back is written again and
    /// fails again - as the temporary is closed, so one full disk was said twice; and as the handle of one made in place is
    /// asked for, which its removal does first, so that claim was never removed.
    /// </summary>
    [Fact]
    public void WhatAClaimHolds_IsInItsFileOnceWritten_NothingHeldBackForItsClose()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename, never in place, and lets no other open read how long one is.");
        using var temp = new TempDirectory();
        var claimPath = SystemsClaim.Of(temp.Combine("host-copy-locks.json"));
        var contents = Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem));
        var making = TemporaryOf(claimPath, ThisSystem);
        var written = new List<(string Name, long Holds)>();
        var files = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (_, name) => throw new IOException($"'{name}' could not be made a second name: Operation not permitted", 1),
            (_, _) => false)
        {
            Settling = made => written.Add((made.Name, new FileInfo(made.Name).Length)),
        };

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        using (files.CreateNew(claimPath, contents, making))
        {
            Assert.Equal([(making, (long)contents.Length), (claimPath, (long)contents.Length)], written);
        }

        Assert.False(File.Exists(claimPath));
    }

    /// <summary>
    /// A claim that cannot be read is never removed, however many looks find it so: part-made - made in place, where the
    /// file system takes neither step that is born whole, by a maker still writing it or one that ended as it wrote it - or
    /// whole in a shape this build does not read, a later release's. Whose it is cannot be told, so it is waited on until
    /// the work's stop, its wait naming its file, removed once its holder has ended, and what removing it does - the claim
    /// as it was found. Removed once a second look found it part-made, a live maker's claim was taken from it, and a later
    /// release's, read as part-made, was removed while its holder changed the record. One still empty is said as that, never as what a
    /// power cut left, for its maker may live.
    /// </summary>
    [Theory]
    [InlineData("{\"machine\": \"the-mach")]
    [InlineData("", "It is empty: its maker has not written yet whose it is, or ended before it did.")]
    [InlineData("{\"machine\": \"the-machine\", \"processId\": 200, \"processStamp\": \"stamp-200\", \"system\": \"the-distributions-machine-id\", \"since\": \"2026-12-19T10:00:00Z\"}")]
    public void AClaimThatCannotBeRead_IsNeverRemoved_ButWaitedOn_NamingItsFile(string found, string? why = null)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        using var stop = new CancellationTokenSource();
        var files = new Looked(new HarnessFactory().FileSystem, claimPath, stopAtLook: 4, stop);
        var told = new List<string>();

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);
        File.WriteAllText(claimPath, found);

        using (FileHolds.StoppedBy(stop.Token))
        {
            Assert.Throws<StoppedLeavingException>(() => new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, CancellationToken.None));
        }

        Assert.Equal(4, files.Looks);
        Assert.Equal(found, File.ReadAllText(claimPath));
        Assert.StartsWith($"waits for the claim '{claimPath}' on '{record}' to be let go: another program holds it (its claim '{claimPath}' cannot be read, so whose it is cannot be told: {why}", told[0], StringComparison.Ordinal);
        Assert.Contains(
            $" Nothing here can ask its holder whether it still runs; once it has ended, '{claimPath}' may be removed: removing it lets the next change of the record go on; "
                + "removed while a change of the record still holds it, two changes of the record would each write over the other's); tries again ",
            told[0],
            StringComparison.Ordinal);
    }

    /// <summary>
    /// On Windows a claim let go while another program still has its file open keeps its name until that program closes it, and takes no
    /// other: it is waited on as any holder is, longer each time, and made once the name goes. Red where it is asked again at once, for
    /// as long as that program has it (SystemsClaim.LetGo).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AClaimBeingDeleted_IsWaitedOn_NeverAskedWithoutARest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps the name of a file being deleted.");

        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var told = new List<string>();

        Left(claimPath, new ClaimHolder(Machine, 200, "stamp-200", ThisSystem, Told: true));
        var going = PhysicalFileSystemTests.DeletedOnceClosed(claimPath);
        var clock = new Passing { OnTheThird = going.Dispose };

        using (new SystemsClaim(TestFiles.Here, new Processes(100, ThisSystem)).Take(
            mutex,
            wait => told.Add(wait.Line()),
            clock,
            TestContext.Current.CancellationToken))
        {
            Assert.True(File.Exists(claimPath));
        }

        // Told once as it begins: the next line is due only five seconds on.
        Assert.StartsWith(
            $"waits for the claim '{claimPath}' on '{record}' to be let go: another program holds it (its claim '{claimPath}' is being deleted, and keeps its name until every program that has it open closes it)",
            Assert.Single(told),
            StringComparison.Ordinal);
        Assert.Equal([FileHolds.FirstWait, FileHolds.FirstWait * 2, FileHolds.FirstWait * 4], clock.Waited);
    }

    /// <summary>
    /// A claim let go as it was read, and taken by another before it is looked at again, is read again at once and waited on as its new
    /// holder's; and a link at its name that leads to no file is waited on longer each time, never asked again without a rest. Red
    /// where the first rests, or its new holder is not named in the next line, or the second does not rest (SystemsClaim.LetGo).
    /// </summary>
    /// <param name="link">Whether a link that leads nowhere stands at the claim's name; else another takes it as it was let go.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClaimLetGoAsItWasRead_IsReadAgainAtOnce_AndALinkInItsPlaceRestedOn(bool link)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var told = new List<string>();
        var clock = new Passing { OnTheThird = () => { if (link) { File.Delete(claimPath); } } };
        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        if (link)
        {
            TestLinks.OrSkip(() => TestLinks.FileLink(claimPath, temp.Combine("none")));
        }
        else
        {
            File.WriteAllText(claimPath, "{}");
        }

        // The first read finds the claim let go, and another's stands there at once.
        var files = new LetGoAsRead(TestFiles.Here, claimPath, link ? null : () => Left(claimPath, new ClaimHolder(Machine, 200, "stamp-200", OtherSystem, Told: true)));

        using (new SystemsClaim(files, new Processes(100, ThisSystem)).Take(
            mutex,
            wait =>
            {
                told.Add(wait.Line());

                if (!link && told.Count == 2)
                {
                    File.Delete(claimPath);
                }
            },
            clock,
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(link ? 1 : 2, told.Count);
        }

        var let = $"the claim '{claimPath}' on '{record}' to be let go: another program holds it (";

        if (link)
        {
            Assert.StartsWith($"waits for {let}a link stands at its claim '{claimPath}' and leads to no file)", told[0], StringComparison.Ordinal);
            Assert.Equal([FileHolds.FirstWait, FileHolds.FirstWait * 2, FileHolds.FirstWait * 4], clock.Waited);
        }
        else
        {
            Assert.StartsWith($"waits for {let}its claim '{claimPath}' was let go as it was read)", told[0], StringComparison.Ordinal);
            Assert.StartsWith($"has waited 5s for {let}pid 200 in another system holds its claim '{claimPath}'", told[1], StringComparison.Ordinal);
            Assert.Equal([FileHolds.FirstWait, FileHolds.FirstWait * 2], clock.Waited.Take(2));
        }
    }

    /// <summary>A file system whose first read of <paramref name="path"/> finds it gone, <paramref name="taken"/> done right after; none is where that is null.</summary>
    private sealed class LetGoAsRead(IFileSystem inner, string path, Action? taken) : PassThroughFileSystem(inner)
    {
        private Action? _taken = taken;

        public override Stream OpenRead(string other)
        {
            if (other == path && Interlocked.Exchange(ref _taken, null) is { } take)
            {
                take();
                throw new FileNotFoundException($"'{path}' was let go.", path);
            }

            return base.OpenRead(other);
        }
    }

    /// <summary>A clock on which each wait passes as it is begun, kept as long as it was asked for.</summary>
    private sealed class Passing : ManualClock
    {
        public List<TimeSpan> Waited { get; } = [];

        /// <summary>What happens as the third wait passes, for a row that asks how often and how long a wait rests, not what is told of it.</summary>
        public Action? OnTheThird { get; init; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waited.Add(dueTime);
            Advance(dueTime);

            if (Waited.Count == 3)
            {
                OnTheThird?.Invoke();
            }

            return TimeProvider.System.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    /// <summary>
    /// The temporary a claim is written into first is named by its maker's system, so one left beside the claim by a maker
    /// of this system killed as it made it - the system's mutex of the record held, no other maker of it is making one - is
    /// removed and made again, and the claim taken; another system's, named apart, is never touched. Named by what it held,
    /// a killed maker's temporary was never made again, and stood beside the claim for good.
    /// </summary>
    [Fact]
    public void ATemporaryLeftByAKilledMakerOfThisSystem_IsMadeAgain_AndAnotherSystemsNeverTouched()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var mine = TemporaryOf(claimPath, ThisSystem);
        var theirs = TemporaryOf(claimPath, OtherSystem);

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);
        File.WriteAllText(mine, "{\"machine\": \"the-mach");
        File.WriteAllText(theirs, "{\"machine\": \"the-mach");

        var files = new KeepsMade(new HarnessFactory().FileSystem);

        using (new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true), HeldBy(files.Made));
            Assert.Equal([claimPath, theirs], Directory.GetFiles(temp.Path).Order(StringComparer.Ordinal));
        }

        Assert.Equal([theirs], Directory.GetFiles(temp.Path));
        Assert.Equal("{\"machine\": \"the-mach", File.ReadAllText(theirs));
    }

    /// <summary>
    /// A claim left by a holder that has ended is taken back by that holder's own system alone, whose process table tells
    /// it ended: removed and made again there, at once, the removal said once as what it is - never as a wait, nor as
    /// another program's hold; the other system, which cannot ask after that process, waits for it.
    /// </summary>
    [Fact]
    public void AClaimLeftByAnEndedHolder_IsTakenBackByItsOwnSystemAlone()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var left = new ClaimHolder(Machine, 300, "stamp-300", ThisSystem);

        Left(claimPath, left);

        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<StoppedLeavingException>(() => new SystemsClaim(new HarnessFactory().FileSystem, new Processes(200, OtherSystem)).Take(
            mutex,
            _ => { },
            TimeProvider.System,
            stop.Token));
        Assert.Equal(left, Holder(claimPath));

        var told = new List<string>();

        using (new SystemsClaim(new HarnessFactory().FileSystem, new Processes(100, ThisSystem)).Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.True(File.Exists(claimPath));
        }

        Assert.False(File.Exists(claimPath));
        Assert.Equal($"removes the claim '{claimPath}' on '{record}': it was left by pid 300, which has ended", Assert.Single(told));
    }

    /// <summary>
    /// A claim left at its place naming this very process - its create's take-back failed beside what the create met, or
    /// its removal as it was let go - ends that take in the code of a file failure, naming the claim, and is removed at that
    /// process's next change of the record, which takes it at once: none of the claims that process holds now, it is held by
    /// no change of it - said once as a removal, as a claim left by an ended holder is, never as a wait nor as another
    /// program's hold. Judged as any live holder's, it was waited on by its own maker for as long as it ran; told through the
    /// wait's words, the line said another program held it and that it was waited on (WaitTold.Removed).
    /// </summary>
    [Fact]
    public void AClaimLeftNamingThisVeryProcess_IsRemovedAtItsNextChange_NeverWaitedOn()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        using var stop = new CancellationTokenSource();
        var files = new LeftByItsTakeBack(new HarnessFactory().FileSystem, claimPath, stop);
        var kept = new KeepsMade(files);
        var claims = new SystemsClaim(kept, new Processes(100, ThisSystem));
        var told = new List<string>();

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        var failed = Assert.Throws<HarnessException>(() => claims.Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.True(failed.EndsEveryRun);
        Assert.Equal(
            $"The claim '{claimPath}' that keeps each change of '{record}' whole could not be taken: '{claimPath}.making' could not be removed: Permission denied. "
                + $"Then, met beside it: '{claimPath}' is left standing, naming its maker: it could not be taken back as its make failed: Permission denied. "
                + "Until it can be, that record is not changed.",
            failed.Message);
        Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true), Holder(claimPath));

        using (FileHolds.StoppedBy(stop.Token))
        using (claims.Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true), HeldBy(kept.Made));
        }

        // The first create, the second finding the claim left standing, the third once it was removed; one look at it.
        Assert.Equal((3, 1), (files.Creates, files.Looks));
        Assert.Equal(
            $"removes the claim '{claimPath}' on '{record}': it was left by this very process, which holds no change of it",
            Assert.Single(told));
        Assert.False(File.Exists(claimPath));
    }

    /// <summary>
    /// One record reached by two spellings - its directory through a link (a junction on Windows) and as it stands - has one
    /// mutex of this system and one claim: a change of the one spelling nested in a change of the other, on one thread, goes
    /// on inside the outer change's hold, making no claim of its own and leaving the outer's standing as it ends - and that
    /// while another thread's change of the inner spelling waits, which waits on that one mutex and holds nothing the nested
    /// change needs. Red where the mutex is named by the record's path as it is spelt (RecordMutex.NamesOf): the other
    /// thread held the inner spelling's mutex as it waited on the outer change's claim, and the nested change waited on that
    /// mutex for ever; or the inner change let the outer's claim go.
    /// </summary>
    [Fact]
    public void ARecordReachedByTwoSpellings_NestedOnOneThread_GoesOnInsideTheOuterChangesHold_WhileAnotherThreadWaitsOnTheInner()
    {
        using var temp = new TempDirectory();
        var (outer, inner) = TwoSpellings(temp);
        var factory = new HarnessFactory();
        var files = new Racing(factory.FileSystem, claimPath: null, other: null);
        var claims = new SystemsClaim(files, factory.Identity);
        var told = new List<string>();
        using var stop = new CancellationTokenSource();
        using var othersWait = new ManualResetEventSlim();
        TestThread? other = null;
        var othersInside = false;
        bool? nested = null;
        bool? standsAfter = null;

        // The other thread waits on the one mutex where it is one, and is told its wait on the claim where it is not.
        _ = MachineWideHold.WaitBegins(MachineWideFile.NameFor(files, outer)).ContinueWith(_ => othersWait.Set(), TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);

        // A wait told on this thread ends the wait at once, and the nested change asks with no window, so one that waits
        // fails here rather than for ever.
        void Tell(WaitTold wait)
        {
            told.Add(wait.Line());
            stop.Cancel();
        }

        try
        {
            MachineWideFile.Update(
                files,
                outer,
                MachineWideFile.Window,
                _ =>
                {
                    other = TestThread.Start(() =>
                    {
                        try
                        {
                            othersInside = MachineWideFile.Update(
                                files,
                                inner,
                                MachineWideFile.Window,
                                _ => true,
                                giveBack: null,
                                claims,
                                beside: null,
                                _ => othersWait.Set(),
                                TimeProvider.System,
                                MutexOpener.OfTheSystem,
                                TestContext.Current.CancellationToken);
                        }
                        finally
                        {
                            othersWait.Set();
                        }
                    });

                    othersWait.Wait(TestContext.Current.CancellationToken);
                    nested = MachineWideFile.Update(files, inner, TimeSpan.Zero, _ => File.Exists(SystemsClaim.Of(outer)), giveBack: null, claims, beside: null, Tell, TimeProvider.System, MutexOpener.OfTheSystem, stop.Token);
                    standsAfter = File.Exists(SystemsClaim.Of(outer));
                    Assert.Equal([SystemsClaim.Of(outer)], files.Made);

                    return 0;
                },
                giveBack: null,
                claims,
                beside: null,
                Tell,
                TimeProvider.System,
                MutexOpener.OfTheSystem,
                stop.Token);
        }
        finally
        {
            other?.Join();
        }

        Assert.Equal((true, true), (nested, standsAfter));
        Assert.Empty(told);
        Assert.True(othersInside);
        Assert.Equal([SystemsClaim.Of(outer), SystemsClaim.Of(inner)], files.Made);
        Assert.False(File.Exists(SystemsClaim.Of(outer)));
    }

    /// <summary>
    /// A record reached through a link - a junction on Windows - and as it stands is named by one mutex of this system, the
    /// one of its place, taken first; the link's spelling names the one every release before this one takes for it as well,
    /// held beside the first for as long as the change is, so a change of such a release through that link never runs beside
    /// this one's. Red where only the place's is taken, or only the spelling's.
    /// </summary>
    [Fact]
    public void ARecordsMutex_IsItsPlaces_AndTheSpellingsAnEarlierReleaseTakesIsHeldBesideIt()
    {
        using var temp = new TempDirectory();
        var (real, alias) = TwoSpellings(temp);
        var ofPlace = MachineWideMutex.NameFor("file", [Path.Combine(TestFiles.Here.ResolveLinks(Path.GetDirectoryName(real)!), Path.GetFileName(real))], ignoreCase: true);
        var ofAlias = MachineWideMutex.NameFor("file", [alias], ignoreCase: true);

        Assert.Equal(ofPlace, RecordMutex.NamesOf(TestFiles.Here, real)[0]);
        Assert.Equal([ofPlace, ofAlias], RecordMutex.NamesOf(TestFiles.Here, alias));

        bool Free(string name)
        {
            var free = false;
            TestThread.Start(() =>
            {
                using var hold = MachineWideMutex.TryHold(name, "the mutex looked at");
                free = hold is not null;
            }).Join();

            return free;
        }

        Assert.Equal((false, false), MachineWideFile.Update(TestFiles.Here, alias, MachineWideFile.Window, () => (Free(ofPlace), Free(ofAlias))));
        Assert.Equal((true, true), (Free(ofPlace), Free(ofAlias)));
    }

    /// <summary>
    /// A take of a record's mutex names what it takes itself, of the path it is given: the record's place and its spelling,
    /// less what the asking thread holds already - and takes nothing where that is the place's, whichever spelling asks. Red
    /// where it asks again for a name its thread holds (RecordMutex.Take), which waits on itself.
    /// </summary>
    [Fact]
    public void ATakeOfARecordsMutex_NamesItOfThePathItself_LessWhatItsThreadHolds()
    {
        using var temp = new TempDirectory();
        var (_, alias) = TwoSpellings(temp);
        var names = RecordMutex.NamesOf(TestFiles.Here, alias);

        using (var whole = Taken(alias))
        {
            Assert.Equal((alias, 2), (whole?.Path, names.Count));
            Assert.Equal(names, whole?.Names);
        }

        using (var place = Taken(alias, names[1]))
        {
            Assert.Equal([names[0]], place?.Names);
        }

        Assert.Null(Taken(alias, names[0]));
    }

    /// <summary>
    /// A take of a record through a link whose spelling's mutex another holds - a release before this one changing it so -
    /// and that ends there, at its own bound or at the work's stop, holds nothing: the place's mutex, taken first, is free
    /// again. Red where what was taken is not let go as the take ends (RecordMutex.Take): the place's stayed held until the
    /// process ended, and every later change of that record waited on it.
    /// </summary>
    /// <param name="stopped">Whether the work's stop ends the take, asked as it opens the second mutex, or its own bound.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATakeThatEndsAtItsSecondMutex_HoldsNeither(bool stopped)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var (_, alias) = TwoSpellings(temp);
        var names = RecordMutex.NamesOf(TestFiles.Here, alias);
        using var another = MachineWideMutex.TryHold(names[1], "the mutex held beside the take");
        Assert.NotNull(another);

        void Take() => RecordMutex.Take(
            TestFiles.Here,
            alias,
            new HashSet<string>(StringComparer.Ordinal),
            stopped ? MachineWideFile.Window : TimeSpan.Zero,
            _ => { },
            TimeProvider.System,
            new MutexOpener(
                name =>
                {
                    if (stopped && string.Equals(name, names[1], StringComparison.Ordinal))
                    {
                        stop.Cancel();
                    }

                    return MutexOpener.OfTheSystem.Create(name);
                },
                TimeProvider.System),
            stop.Token);

        if (stopped)
        {
            Assert.ThrowsAny<OperationCanceledException>(Take);
        }
        else
        {
            var refused = Assert.Throws<HarnessException>(Take);

            Assert.Equal(
                (HarnessExit.Refused, $"Another {DssHarness.Core.Hosts.ToolPackage.Id} process has been updating '{alias}' for 0 seconds, so nothing was changed."),
                (refused.ExitCode, refused.Message));
        }

        using var place = MachineWideMutex.TryHold(names[0], "the place's mutex");
        Assert.NotNull(place);
    }

    /// <summary>
    /// A record whose directory's way cannot be walked - on a volume the system gives no name, past a place no reader sees -
    /// is changed all the same, under the mutex its spelling names and the claim: a place that only cannot be named stops no
    /// change, and the claim is never asked where it leads. Red where a claim is kept by its place's name, and made and
    /// refused (16) where it has none. A way that could not be walked for a reason that says nothing of where it leads - a
    /// disk that will not answer - is a file failure the harness met, said so, the record untouched.
    /// </summary>
    [Fact]
    public void ARecordWhosePlaceCannotBeNamed_IsChangedUnderItsClaim_AndOneWhoseWayFailsIsNot()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var factory = new HarnessFactory();
        var unnamed = new Unwalked(factory.FileSystem, path => new UntoldPathException(path, path, "stands on a volume the system gives no name"));
        var failing = new Unwalked(factory.FileSystem, _ => new IOException("The device is not ready."));
        var claims = new SystemsClaim(unnamed, factory.Identity);

        Assert.Equal([MachineWideMutex.NameFor("file", [record], ignoreCase: true)], RecordMutex.NamesOf(unnamed, record));
        Assert.True(MachineWideFile.Update(unnamed, record, MachineWideFile.Window, _ => File.Exists(SystemsClaim.Of(record)), giveBack: null, claims));
        Assert.False(File.Exists(SystemsClaim.Of(record)));

        var changed = false;
        var refused = Assert.Throws<HarnessException>(() => MachineWideFile.Update(failing, record, MachineWideFile.Window, _ => changed = true, giveBack: null, claims));

        Assert.False(changed);
        Assert.Equal(
            (HarnessExit.FileFailed, true, $"Where '{temp.Path}' leads, which the lock on '{record}' is named by, could not be told: The device is not ready. Until it can be, that file is not changed."),
            (refused.ExitCode, refused.EndsEveryRun, refused.Message));
    }

    /// <summary>
    /// A claim whose removal fails as its change ends is raised in the code of a file failure the harness met (16), the end
    /// of every run, naming the claim left - and beside what the change's work raised, never in its place: the work's own
    /// refusal is said first. Red where the removal's failure is raised as it came, or replaces the work's.
    /// </summary>
    [Fact]
    public void AClaimWhoseRemovalFails_IsRaisedNamingTheClaimLeft_BesideWhatTheWorkRaised()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var factory = new HarnessFactory();
        var claims = new SystemsClaim(new Unremoved(factory.FileSystem), factory.Identity);

        var alone = Assert.Throws<HarnessException>(() => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => true, giveBack: null, claims));
        var beside = Assert.Throws<HarnessException>(() => MachineWideFile.Update<bool>(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            _ => throw new HarnessException(HarnessExit.Refused, "The work's own refusal."),
            giveBack: null,
            claims));

        Assert.Equal(
            (HarnessExit.FileFailed, true, LeftSaid(record)),
            (alone.ExitCode, alone.EndsEveryRun, alone.Message));
        Assert.Equal($"The work's own refusal. Then, met beside it: {alone.Message}", beside.Message);
        Assert.True(File.Exists(claimPath), "the claim whose removal failed stands at its place");
    }

    /// <summary>
    /// A claim whose removal failed, whose place holds something else once what its change took is given back, is said by what
    /// stands there: gone where another holder's claim does - the other system's, or an earlier process's of this very id - and,
    /// where it cannot be read, that whose it is cannot be told, and why. Red where one that cannot be read is said gone, or said
    /// to be this process's own, to be removed by hand; or where any holder there is read as this process
    /// (SystemsClaim.Claimed.AtItsPlace): whoever removed that claim let two changes of one record run at once.
    /// </summary>
    /// <param name="stamp">When the process the file there names began; none where it cannot be read.</param>
    /// <param name="system">The system it runs on.</param>
    [Theory]
    [InlineData("stamp-100", OtherSystem)]
    [InlineData("stamp-old", ThisSystem)]
    [InlineData(null, null)]
    public void AClaimWhoseRemovalFailed_IsSaidByWhatStandsAtItsPlace_OnceWhatItsChangeTookIsGivenBack(string? stamp, string? system)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var theirs = stamp is null ? System.Text.Encoding.UTF8.GetBytes("{\"machine\": \"the-mach") : Encoded(new ClaimHolder(Machine, 100, stamp, system!));
        var claims = new SystemsClaim(new Unremoved(new HarnessFactory().FileSystem), new Processes(100, ThisSystem));

        var left = Assert.Throws<HarnessException>(() => MachineWideFile.Update(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            _ => true,
            giveBack: _ => File.WriteAllBytes(claimPath, theirs),
            claims));

        var read = MachineWideFile.TryRead<ClaimHolder>(TestFiles.Here, claimPath, out _, out var unread);

        Assert.Equal(stamp is not null, read);
        Assert.Equal(
            (HarnessExit.FileFailed, true, read ? GoneSinceSaid(record) : UntoldSaid(record, ReportText.Sentence(unread!.Message))),
            (left.ExitCode, left.EndsEveryRun, left.Message));
        Assert.Equal(theirs, File.ReadAllBytes(claimPath));
    }

    /// <summary>
    /// A claim whose removal failed is never told by a claim another thread of this process holds at its place, which names this
    /// process as it did: an open holds it, and whose that is cannot be told. Nor does the look wait for that thread's change of the
    /// record, which here lasts until the look is done. Red where a claim naming this process is said left whatever holds it
    /// (SystemsClaim.Claimed.AtItsPlace): the live claim was said to be removed by hand.
    /// </summary>
    [Fact]
    public void AClaimWhoseRemovalFailed_IsNeverToldByOneAnotherThreadHoldsThere()
    {
        using var temp = new TempDirectory();
        using var othersInside = new ManualResetEventSlim();
        using var looked = new ManualResetEventSlim();
        var stop = TestContext.Current.CancellationToken;
        var record = temp.Combine("host-copy-locks.json");
        var first = true;
        var files = new Unremoved(new HarnessFactory().FileSystem) { Leaves = () => first && !(first = false) };
        var claims = new SystemsClaim(files, new Processes(100, ThisSystem));
        TestThread? other = null;
        var waited = false;

        bool OthersChange(Action<Action> afterwards)
        {
            othersInside.Set();
            looked.Wait(stop);

            return true;
        }

        void GiveBack(bool taken)
        {
            other = TestThread.Start(() =>
            {
                try
                {
                    MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, OthersChange, giveBack: null, claims, beside: null, _ => { }, TimeProvider.System, MutexOpener.OfTheSystem, stop);
                }
                finally
                {
                    othersInside.Set();
                }
            });

            othersInside.Wait(stop);

            // Held by the other thread's change by now: a look that waits for it waits for good, so the wait itself lets it go.
            _ = MachineWideHold.WaitBegins(MachineWideFile.NameFor(TestFiles.Here, record)).ContinueWith(
                _ =>
                {
                    waited = true;
                    looked.Set();
                },
                stop,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }

        HarnessException left;

        try
        {
            left = Assert.Throws<HarnessException>(() => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => true, GiveBack, claims));
        }
        finally
        {
            looked.Set();
            other?.Join();
        }

        Assert.Equal((HarnessExit.FileFailed, true, UntoldSaid(record, HeldThere)), (left.ExitCode, left.EndsEveryRun, left.Message));
        Assert.False(waited, "the look waited for the other thread's change of the record");
    }

    /// <summary>
    /// A claim left that another process holds as it is looked at, asking whether it is held, is never said to be gone: it stands,
    /// and whose the hold is cannot be told. Red where any open's hold is read as another change's claim
    /// (SystemsClaim.Claimed.AtItsPlace): the claim was said to be gone, and another system still waited on it.
    /// </summary>
    [Fact]
    public void AClaimLeftThatAnAskerHoldsAsItIsLookedAt_IsNeverSaidToBeGone()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        FileStream? asker = null;
        var files = new BeforeARemoval(
            new Unremoved(new HarnessFactory().FileSystem),
            () => asker ??= new FileStream(claimPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None));

        try
        {
            var left = Assert.Throws<HarnessException>(() => MachineWideFile.Update(
                TestFiles.Here,
                record,
                MachineWideFile.Window,
                _ => true,
                giveBack: null,
                new SystemsClaim(files, new Processes(100, ThisSystem))));

            Assert.Equal((HarnessExit.FileFailed, true, UntoldSaid(record, HeldThere)), (left.ExitCode, left.EndsEveryRun, left.Message));
            Assert.NotNull(asker);
        }
        finally
        {
            asker?.Dispose();
        }

        Assert.True(File.Exists(claimPath), "the claim left stands");
    }

    /// <summary>
    /// A claim a live process left as its change ended is removed by the next process of its system that changes the record, said
    /// once as a removal, never waited on, though that process runs on: its way out may wait for a record the one that waits on its
    /// claim holds - the claim's own, or the one around it - and each then waits on the other for good. Red where a claim whose
    /// maker lives is waited on whatever holds it (SystemsClaim.Attempt).
    /// </summary>
    /// <param name="nested">Whether each change is made inside one of another record, as a hold on a host's copy is taken (RunLock.Take).</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClaimALiveProcessOfThisSystemLeft_IsRemovedByTheNextOfItsSystem_NeverWaitedOn(bool nested)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var record = temp.Combine("lock.json");
        var around = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var files = new HarnessFactory().FileSystem;
        var closed = 0;
        var leaving = new Unremoved(files) { Leaves = () => closed++ == 0 };
        var one = new SystemsClaim(leaving, new Processes(100, ThisSystem, 200));
        var other = new SystemsClaim(files, new Processes(200, ThisSystem, 100));
        var told = new List<string>();
        var changed = 0;

        // One wait told is the end of the change that waits: it would wait for a process that waits for it.
        void Told(WaitTold wait)
        {
            told.Add(wait.Line());

            if (wait.Line().StartsWith("waits", StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        }

        bool Of(string path, SystemsClaim claims, Func<bool> work, Action<bool>? giveBack)
            => MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, _ => work(), giveBack, claims, beside: null, Told, TimeProvider.System, MutexOpener.OfTheSystem, stop.Token);

        bool OthersChange() => Of(record, other, () => ++changed == 1, giveBack: null);

        // The other process' change, made whole as this one gives back what it took, so before it looks at what it left.
        void GiveBack(bool taken)
            => TestThread.Start(() => Assert.True(nested ? Of(around, other, OthersChange, giveBack: null) : OthersChange())).Join();

        bool Change() => Of(record, one, () => true, GiveBack);

        var left = Assert.Throws<HarnessException>(() => nested ? Of(around, one, Change, giveBack: null) : Change());

        Assert.Equal((HarnessExit.FileFailed, true, GoneSinceSaid(record)), (left.ExitCode, left.EndsEveryRun, left.Message));
        Assert.Equal([$"removes the claim '{claimPath}' on '{record}': it was left by pid 100, whose hold of it has ended"], told);
        Assert.Equal(1, changed);
        Assert.False(File.Exists(claimPath));
    }

    /// <summary>
    /// The place of a claim left is looked at with nothing held: another process of its system that holds the record's mutex - one
    /// that waits on that very claim holds it - is never waited for, at the look nor before it. The other's change lasts here until
    /// the look is done, and a look that waits for it lets it go as the wait begins. Red where the look takes the mutex
    /// (MachineWideFile.Changed).
    /// </summary>
    [Fact]
    public void TheLookAtAClaimLeft_WaitsForNoProcessThatHoldsItsRecord()
    {
        using var temp = new TempDirectory();
        using var held = new ManualResetEventSlim();
        using var looked = new ManualResetEventSlim();
        var stop = TestContext.Current.CancellationToken;
        var record = temp.Combine("host-copy-locks.json");
        var claims = new SystemsClaim(new Unremoved(new HarnessFactory().FileSystem), new Processes(100, ThisSystem));
        TestThread? other = null;
        var waited = false;

        void GiveBack(bool taken)
        {
            other = TestThread.Start(() =>
            {
                using (MutexOf(record))
                {
                    held.Set();
                    looked.Wait(stop);
                }
            });

            held.Wait(stop);
            _ = MachineWideHold.WaitBegins(MachineWideFile.NameFor(TestFiles.Here, record)).ContinueWith(
                _ =>
                {
                    waited = true;
                    looked.Set();
                },
                stop,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }

        HarnessException left;

        try
        {
            left = Assert.Throws<HarnessException>(() => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => true, GiveBack, claims));
        }
        finally
        {
            looked.Set();
            other?.Join();
        }

        Assert.Equal((HarnessExit.FileFailed, true, LeftSaid(record)), (left.ExitCode, left.EndsEveryRun, left.Message));
        Assert.False(waited, "the look waited for the change that holds the record");
    }

    /// <summary>
    /// Where a claim's file system keeps no lock, nothing tells whether its live maker holds it still, so another process of its
    /// system never removes it, and waits - with the record's mutex let go between two tries, so the maker's next change of the
    /// record goes on, and removes the claim it left. Held through the wait, the maker waited for the mutex and the waiter for
    /// the maker, for good. The wait says that removing the claim by hand ends it, since nothing else does where the maker waits
    /// for a record the waiter holds. Taken again before the next try, the mutex is held as the record is changed: a release
    /// before this one takes it alone, and would change the record at once with this one. Red where the mutex is kept between two
    /// tries, or is not taken again (SystemsClaim.Take), and where the claim is removed by what it names alone.
    /// </summary>
    [Fact]
    public void AClaimWhoseHoldNothingTells_IsWaitedOn_WithTheRecordsMutexLetGoBetweenTwoTries()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var files = new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()) { Native = new NoLocks() };
        var told = new List<string>();
        Exception? refused = null;
        var held = false;

        Left(claimPath, new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: OperatingSystem.IsWindows()));

        // Whether the record's mutex is held as the record is changed: asked by another thread, with no wait.
        bool MutexIsHeld() => TestThread.Run(() =>
        {
            using var asked = MachineWideMutex.TryHold(MachineWideFile.NameFor(TestFiles.Here, record), "the record's mutex");

            return asked is null;
        });

        // The maker's next change of the record, made as the wait is told: asked with no wait, so it is refused where the mutex is held.
        void Told(WaitTold wait)
        {
            told.Add(wait.Line());

            if (told.Count == 1)
            {
                var maker = new SystemsClaim(files, new Processes(100, ThisSystem, 200));

                refused = TestThread.Run(() => Record.Exception(() => MachineWideFile.Update(TestFiles.Here, record, TimeSpan.Zero, _ => true, giveBack: null, maker)));

                if (refused is not null)
                {
                    stop.Cancel();
                }
            }
        }

        var changed = Record.Exception(() => MachineWideFile.Update(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            _ => held = MutexIsHeld(),
            giveBack: null,
            new SystemsClaim(files, new Processes(200, ThisSystem, 100)),
            beside: null,
            Told,
            TimeProvider.System,
            MutexOpener.OfTheSystem,
            stop.Token));

        Assert.Null(refused);
        Assert.Null(changed);
        Assert.True(held, "the record was changed with its mutex let go, which a release before this one takes alone");
        Assert.StartsWith(
            $"waits for the claim '{claimPath}' on '{record}' to be let go: another program holds it (pid 100 holds its claim '{claimPath}', or left it there as its change ended, "
                + $"and which cannot be told: {(OperatingSystem.IsWindows() ? "The file system keeps no lock." : "It does not say that its hold can be told.")} "
                + WaitedOnUntil(claimPath),
            Assert.Single(told),
            StringComparison.Ordinal);
        Assert.False(File.Exists(claimPath));
    }

    /// <summary>
    /// A claim says that its hold is told only where it is: not on a file system that keeps no lock, nor on a mount that numbers
    /// files by their names, whose lock of the name it was written at says nothing at the name it stands at, nor where a disk with
    /// no room would not take the words - no end of the take in any of them, the claim standing whole, held, and removed as it is let
    /// go. Said where it is not told, a live claim reached under another mutex was removed as one left. Red where the words are
    /// written without asking (PhysicalFileSystem.SaysItsHold), and where a write of them that fails ends the make.
    /// </summary>
    /// <param name="why">What keeps the hold from being told: no lock, a number for each name, or no room.</param>
    [Theory]
    [InlineData("no lock")]
    [InlineData("a number for each name")]
    [InlineData("no room")]
    [InlineData(null)]
    public void AClaim_SaysItsHoldIsTold_OnlyWhereItIs(string? why)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows the open itself refuses every other, whatever the file system keeps.");
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var lengths = new List<long>();
        var files = new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create())
        {
            Native = why switch
            {
                "no lock" => new NoLocks(),
                "a number for each name" => new AnotherInodeAtEachName(),
                _ => new PassThroughNative(),
            },
            Writing = (made, contents) =>
            {
                if (made.Length > 0 && why == "no room")
                {
                    throw new IOException("There is not enough space on the disk.");
                }

                made.Write(contents);
                lengths.Add(made.Length);
            },
        };
        var told = new List<string>();

        using (new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: why is null), Holder(claimPath));
            Assert.Equal([claimPath], Directory.GetFiles(Path.GetDirectoryName(claimPath)!));
        }

        // Written over, the words ask no room of the disk: as many bytes as stood there.
        Assert.Equal(why is null ? 2 : 1, lengths.Count);
        Assert.Single(lengths.Distinct());
        Assert.Empty(told);
        Assert.False(File.Exists(claimPath));
    }

    /// <summary>
    /// A claim whose disk would not take the words of its hold, and whose removal then failed, is said alike by the failure of that
    /// removal and by the wait of the next of its system: that it does not say its hold can be told, and who waits until when. Red
    /// where either lays it to a file system that keeps no lock, which this one does (SystemsClaim.HoldNotSaid), and where
    /// another system's wait is said to end with the process that left it, whose end only this system is told of.
    /// </summary>
    [Fact]
    public void AClaimWhoseDiskWouldNotTakeTheWordsOfItsHold_IsSaidNotToSayIt_ByItsRemovalAndByItsWaiter()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a claim is written once, saying its hold is told, before it is put in place.");
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var untold = new ClaimHolder(Machine, 100, "stamp-100", ThisSystem);
        var files = new KeepsMade(new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create())
        {
            Writing = (made, contents) =>
            {
                if (made.Length > 0)
                {
                    throw new IOException("There is not enough space on the disk.");
                }

                made.Write(contents);
            },
        });
        ClaimHolder? born = null;
        var told = new List<string>();

        // The removal that fails leaves the claim as it was made: naming its maker, and not saying its hold is told.
        var left = Assert.Throws<HarnessException>(() => MachineWideFile.Update(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            _ => born = HeldBy(files.Made),
            giveBack: _ => Left(claimPath, born!),
            new SystemsClaim(new Unremoved(files), new Processes(100, ThisSystem))));

        Assert.Equal(untold, born);
        Assert.Equal((HarnessExit.FileFailed, UntoldSaid(record, HoldUntold("It does not say that its hold can be told."))), (left.ExitCode, left.Message));

        void Told(WaitTold wait)
        {
            told.Add(wait.Line());
            stop.Cancel();
        }

        Assert.ThrowsAny<OperationCanceledException>(() => MachineWideFile.Update(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            _ => true,
            giveBack: null,
            new SystemsClaim(new HarnessFactory().FileSystem, new Processes(200, ThisSystem, 100)),
            beside: null,
            Told,
            TimeProvider.System,
            MutexOpener.OfTheSystem,
            stop.Token));

        Assert.StartsWith(
            $"waits for the claim '{claimPath}' on '{record}' to be let go: another program holds it (pid 100 holds its claim '{claimPath}', or left it there as its change ended, "
                + "and which cannot be told: It does not say that its hold can be told. "
                + WaitedOnUntil(claimPath),
            Assert.Single(told),
            StringComparison.Ordinal);
        Assert.Equal(untold, Holder(claimPath));
    }

    /// <summary>
    /// A live claim that takes the place of the one left as it is about to be removed stands as it was made, and is waited on until
    /// its holder lets it go: a claim left is removed as the very file that was read, its own hold taken first, never by its name -
    /// whether the process that left it runs on or has ended, and where the one put there is another system's, whose hold this
    /// one's open is not told of, so that what it holds alone tells the two apart. Red where it is removed by its name, where what
    /// it holds is not asked, or where an ended holder's is removed by its name (SystemsClaim.Attempt): two changes of one record
    /// ran at once.
    /// </summary>
    /// <param name="ended">Whether the process that left the claim has ended.</param>
    /// <param name="others">Whether the one put there is another system's, which no open of this one is refused by.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ALiveClaimPutWhereALeftOneStood_IsNeverRemovedInItsPlace(bool ended, bool others)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var files = new HarnessFactory().FileSystem;
        var live = new ClaimHolder(Machine, 300, "stamp-300", others ? OtherSystem : ThisSystem, Told: true);
        var put = false;
        FileMade? made = null;
        var told = new List<string>();
        var stood = new List<bool>();

        Left(claimPath, new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, Told: true));

        // Another process, under another mutex, removes the one left and takes the claim just before this one's removal is asked.
        var racing = new BeforeARemoval(files, () =>
        {
            if (put)
            {
                return;
            }

            put = true;
            File.Delete(claimPath);

            if (others)
            {
                Left(claimPath, live);
            }
            else
            {
                made = files.CreateNew(claimPath, Encoded(live), TemporaryOf(claimPath, OtherSystem), Encoded(live));
            }
        });

        // What each line says of the claim it meets: the one read, as its hold or its absence is met; then, five seconds on, the other system's, read.
        string[] waited = others
            ? [$"its claim '{claimPath}' was let go as it was read)", $"pid 300 in another system holds its claim '{claimPath}' ("]
            : [$"pid 100 holds its claim '{claimPath}')"];

        using (new SystemsClaim(racing, ended ? new Processes(200, ThisSystem, 300) : new Processes(200, ThisSystem, 100, 300)).Take(
            mutex,
            wait =>
            {
                told.Add(wait.Line());
                stood.Add(others ? live.Equals(Holder(claimPath)) : File.Exists(claimPath));

                // Its holder lets it go once it was waited on.
                made?.Dispose();

                if (others && told.Count == waited.Length)
                {
                    File.Delete(claimPath);
                }
            },
            new Passing(),
            TestContext.Current.CancellationToken))
        {
            Assert.All(stood, Assert.True);
            Assert.Equal(waited.Length, told.Count);
            Assert.All(
                told.Zip(waited, ["waits for", "has waited 5s for"]),
                line => Assert.StartsWith($"{line.Third} the claim '{claimPath}' on '{record}' to be let go: another program holds it ({line.Second}", line.First, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A file is removed where no open holds it, as the very file that was read: one another open holds is left, and nothing asked of
    /// it, as it is of one a second asker meets while the first still asks; one that is not the one asked for is left; and one put at
    /// its name as it is asked of is left there, the one that was read gone from it. Red where any is removed by its name
    /// (PhysicalFileSystem.RemoveUnheld).
    /// </summary>
    [Fact]
    public void AFileNoOpenHolds_IsRemovedAsTheVeryFileRead_AndNoOther()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("records.json.lock");
        var moved = temp.Combine("moved");
        var files = new HarnessFactory().FileSystem;
        var asked = 0;

        bool Asked(byte[] contents)
        {
            asked++;
            return contents.SequenceEqual(new byte[] { 1, 2 });
        }

        using (files.CreateNew(path, [1, 2], temp.Combine(".records.json.lock.making")))
        {
            Assert.Equal(new UnheldRemoval(UnheldEnd.Held), files.RemoveUnheld(path, Asked));
        }

        Assert.Equal(new UnheldRemoval(UnheldEnd.NotIt), files.RemoveUnheld(path, Asked));
        Assert.Equal(0, asked);

        File.WriteAllBytes(path, [3]);
        Assert.Equal(new UnheldRemoval(UnheldEnd.NotIt), files.RemoveUnheld(path, Asked));
        Assert.Equal(1, asked);
        Assert.Equal([3], File.ReadAllBytes(path));

        File.WriteAllBytes(path, [1, 2]);

        // Another put at its name once it was read.
        Assert.Equal(new UnheldRemoval(UnheldEnd.NotIt), files.RemoveUnheld(path, contents =>
        {
            File.Move(path, moved);
            File.WriteAllBytes(path, contents);
            return Asked(contents);
        }));
        Assert.Equal([1, 2], File.ReadAllBytes(path));

        UnheldRemoval? second = null;

        Assert.Equal(new UnheldRemoval(UnheldEnd.Removed), files.RemoveUnheld(path, contents =>
        {
            second = files.RemoveUnheld(path, Asked);
            return Asked(contents);
        }));
        Assert.Equal(new UnheldRemoval(UnheldEnd.Held), second);
        Assert.Equal(3, asked);
        Assert.False(File.Exists(path));
    }

    /// <summary>
    /// A file this process may read and not write, as a claim another user of the machine left is, is told held by an open and
    /// removed where none holds it, as any other is: opened to read alone where it cannot be to write. Red where the one open that
    /// is refused is the last (PhysicalFileSystem.RemoveUnheld): its hold was told by nothing, and the claim waited on until its
    /// maker ended.
    /// </summary>
    [Fact]
    public void AFileThisProcessMayOnlyRead_IsToldHeld_AndRemovedWhereNoOpenHoldsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A file's mode refuses a write only where the system keeps one.");
        Assert.SkipWhen(Environment.UserName == "root", "No file's mode refuses root.");
        using var temp = new TempDirectory();
        var path = temp.Combine("records.json.lock");
        var files = new HarnessFactory().FileSystem;

        void ReadOnly()
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
        }

        using (files.CreateNew(path, [1, 2], temp.Combine(".records.json.lock.making")))
        {
            ReadOnly();
            Assert.Equal(new UnheldRemoval(UnheldEnd.Held), files.RemoveUnheld(path, _ => true));
        }

        File.WriteAllBytes(path, [1, 2]);
        ReadOnly();
        Assert.Equal(new UnheldRemoval(UnheldEnd.Removed), files.RemoveUnheld(path, contents => contents.SequenceEqual(new byte[] { 1, 2 })));
        Assert.False(File.Exists(path));
    }

    /// <summary>
    /// A claim whose removal failed, whose hold nothing tells as its place is looked at, is said so with why, in the one failure of
    /// its removal: neither left nor gone, and who waits on it, for how long, where it is the one left. Red where it is said to
    /// stand, or to be gone (SystemsClaim.Claimed.AtItsPlace), or where the look's failure is raised beside it.
    /// </summary>
    /// <param name="told">Whether the claim says its hold is told, which is then refused as it is asked; it does not otherwise, as on a file system that keeps no lock.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClaimWhoseRemovalFailed_WhosePlaceCannotBeLookedAt_SaysSo_AndWhy(bool told)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var claims = new SystemsClaim(new Unremoved(new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()) { Native = new NoLocks() }), new Processes(100, ThisSystem));

        var left = Assert.Throws<HarnessException>(() => MachineWideFile.Update(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            _ => true,
            giveBack: _ => Left(claimPath, new ClaimHolder(Machine, 100, "stamp-100", ThisSystem, told)),
            claims));

        Assert.Equal(
            (HarnessExit.FileFailed, true, UntoldSaid(record, HoldUntold(told ? "The file system keeps no lock." : "It does not say that its hold can be told."))),
            (left.ExitCode, left.EndsEveryRun, left.Message));
        Assert.IsType<ClaimLeftException>(left.InnerException);
        Assert.True(File.Exists(claimPath), "the claim stands as it was found");
    }

    /// <summary>
    /// A run lock given back whose claims could not be removed is released: its entry left every file it was kept in, each
    /// given back whatever the one before it met, and what is raised is the claims left, each named (16, the end of every
    /// run) - never a warning that the lock could not be released. The next change of each file removes the claim left. Red
    /// where a claim left is read as a change that failed (MachineWideList.GiveBack): the lock was said not released, and
    /// the command went on past the claim; or where the first file's claim ends the giving back of the second. So too where
    /// nothing tells whether each still stands: why is said in the one failure of its removal, never as another beside it, which
    /// read as a change that failed (SystemsClaim.Claimed.AsItStands).
    /// </summary>
    /// <param name="untold">Whether nothing tells whether each claim left still stands: their file system keeps no lock.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALockGivenBackWhoseClaimsCannotBeRemoved_IsReleased_AndRaisesTheClaimsLeft(bool untold)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var files = new Unremoved(untold ? new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()) { Native = new NoLocks() } : factory.FileSystem) { LeavesFrom = int.MaxValue };
        var record = state.Combine("host-copy-locks.json");
        var runLock = new RunLock(files, factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var handle = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken);

        files.LeavesFrom = 1;
        var left = await Assert.ThrowsAsync<HarnessException>(async () => await handle.DisposeAsync());

        Assert.Equal((HarnessExit.FileFailed, true), (left.ExitCode, left.EndsEveryRun));
        Assert.Equal($"{Said(record)} Then, met beside it: {Said(layout.LockFile)}", left.Message);
        Assert.DoesNotContain("could not be released", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Empty(runLock.Read(layout));
        Assert.True(File.Exists(SystemsClaim.Of(record)) && File.Exists(SystemsClaim.Of(layout.LockFile)), "each claim left stands at its place");

        files.LeavesFrom = int.MaxValue;
        await (await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken)).DisposeAsync();

        Assert.False(File.Exists(SystemsClaim.Of(record)) || File.Exists(SystemsClaim.Of(layout.LockFile)), "the next change of each file removes the claim left");

        string Said(string of)
            => untold ? UntoldSaid(of, HoldUntold(OperatingSystem.IsWindows() ? "The file system keeps no lock." : "It does not say that its hold can be told.")) : LeftSaid(of);
    }

    /// <summary>
    /// A defect met as the place of a claim left is looked at is raised as it is, never as why that place cannot be told. Red
    /// where the look takes whatever it meets for its answer (SystemsClaim.Claimed.AtItsPlace).
    /// </summary>
    [Fact]
    public void ADefectMetAsAClaimLeftIsLookedAt_IsRaisedAsItIs()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var looks = 0;
        var files = new BeforeARemoval(new Unremoved(new HarnessFactory().FileSystem), () => _ = ++looks < 2 ? looks : throw new InvalidOperationException("the look's defect"));

        var raised = Assert.Throws<InvalidOperationException>(
            () => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => true, giveBack: null, new SystemsClaim(files, new Processes(100, ThisSystem))));

        Assert.Equal(("the look's defect", 2), (raised.Message, looks));
    }

    /// <summary>
    /// A lock taken whose claims could not be removed as its changes ended was never handed to its run, so what it took is
    /// given back in every file it was written in, and the claims left are raised, each said once though giving back leaves
    /// each again. Red where a claim left is raised as a failure of the change: the machine's record kept an entry no run
    /// was told it holds.
    /// </summary>
    [Fact]
    public async Task ALockTakenWhoseClaimsCannotBeRemoved_IsGivenBackInEveryFile_AndRaisesTheClaimsLeftOnceEach()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var record = state.Combine("host-copy-locks.json");
        var runLock = new RunLock(new Unremoved(factory.FileSystem), factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        var left = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, true), (left.ExitCode, left.EndsEveryRun));
        Assert.Equal($"{LeftSaid(layout.LockFile)} Then, met beside it: {LeftSaid(record)}", left.Message);
        Assert.Empty(runLock.Read(layout));
        Assert.DoesNotContain("could not be released", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Work done while locks are held gives each back as it ends, and a claim that giving back leaves is raised beside what
    /// the work raised, never in its place: the work's own refusal is said first, in its own code's answer. Red where the
    /// lock is given back by a disposal (RunLockHandle.WhileHeldAsync), whose failure hides the work's.
    /// </summary>
    [Fact]
    public async Task WorkUnderALock_WhoseGivingBackLeavesAClaim_StillRaisesItsOwnFailureFirst()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var files = new Unremoved(factory.FileSystem) { LeavesFrom = int.MaxValue };
        var runLock = new RunLock(files, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "local", Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var handle = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken);

        files.LeavesFrom = 1;
        var raised = await Assert.ThrowsAsync<HarnessException>(() => RunLockHandle.WhileHeldAsync(
            [handle.Handle],
            Task () => throw new HarnessException(HarnessExit.Refused, "The work's own refusal.")));

        Assert.Equal($"The work's own refusal. Then, met beside it: {LeftSaid(layout.LockFile)}", raised.Message);
        Assert.Empty(runLock.Read(layout));
    }

    /// <summary>
    /// Work that answers nothing, done while a lock is held, and whose giving back then leaves a claim raises that claim (16),
    /// the end of every run: there is no answer to say it beside, so a sync of a tree to a host that went well would go on with
    /// it said by nothing. Red where what giving back meets is dropped once such work is done (RunLockHandle.WhileHeldAsync).
    /// </summary>
    [Fact]
    public async Task WorkUnderALockThatAnswersNothing_WhoseGivingBackLeavesAClaim_RaisesTheClaim()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(new Unremoved(factory.FileSystem) { LeavesFrom = 2 }, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "local", Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var handle = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken);
        var done = false;

        var left = await Assert.ThrowsAsync<HarnessException>(() => RunLockHandle.WhileHeldAsync(
            [handle.Handle],
            Task () =>
            {
                done = true;
                return Task.CompletedTask;
            }));

        Assert.True(done);
        Assert.Equal((HarnessExit.FileFailed, true, LeftSaid(layout.LockFile)), (left.ExitCode, left.EndsEveryRun, left.Message));
        Assert.Empty(runLock.Read(layout));
    }

    /// <summary>
    /// A defect of this tool's met as a command's lock is given back is raised as the defect it is, though the command's work
    /// answered: no answer hides one. Red where it is said beside the answer as a claim left is (RunLockHandle.WhileHeldAsync):
    /// the command ended in a file failure's words, and nothing said this tool broke.
    /// </summary>
    [Fact]
    public async Task ADefectMetAsACommandsLockIsGivenBack_IsRaisedAsItIs_NeverSaidBesideItsAnswer()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var defect = new InvalidOperationException("a defect met as the line is told");
        var told = new UntellableOutput(factory.Output, line => line.Contains(" could not be released: ", StringComparison.Ordinal), defect);
        var runLock = new RunLock(new UnwrittenAt(factory.FileSystem, layout.LockFile) { From = 2 }, told, factory.Identity, factory.HostCopyRecord);
        var request = new LockRequest { Host = "local", Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var handle = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken);

        var raised = await Record.ExceptionAsync(() => RunLockHandle.WhileHeldAsync(
            [handle.Handle],
            () => Task.FromResult(CommandOutcome.Ok("the work's own answer"))));

        Assert.Same(defect, raised);
    }

    /// <summary>
    /// One record reached by two spellings, changed by two threads of this process at once, or by two processes of this
    /// system: the second change waits for the first's, on the one mutex of the record's place, and goes in only once the
    /// first has let it go - never both inside, and never looking at the first's claim, which only a holder of that mutex
    /// may judge and remove. Red where the mutex is named by the record's path as it is spelt (RecordMutex.NamesOf): the
    /// second held its own spelling's and went to the claim.
    /// </summary>
    /// <param name="processes">Whether two processes of this system change it, rather than two threads of one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecordReachedByTwoSpellings_IsChangedByOneOfThisSystemAtATime(bool processes)
    {
        using var temp = new TempDirectory();
        var (first, second) = TwoSpellings(temp);
        var factory = new HarnessFactory();
        var holders = new SystemsClaim(factory.FileSystem, new Processes(100, ThisSystem));
        var files = new Racing(factory.FileSystem, claimPath: null, other: null);
        var askers = processes ? new SystemsClaim(files, new Processes(200, ThisSystem)) : new SystemsClaim(files, new Processes(100, ThisSystem));
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var entered = new ManualResetEventSlim();
        using var waited = new ManualResetEventSlim();
        var inside = 0;
        var both = 0;
        var madeBefore = -1;

        void Enter()
        {
            if (Interlocked.Increment(ref inside) > 1)
            {
                Interlocked.Exchange(ref both, 1);
            }
        }

        // Each thread lets the other on whatever it meets, so a change that fails never leaves the other waiting.
        var holding = TestThread.Start(() =>
        {
            try
            {
                MachineWideFile.Update(
                    TestFiles.Here,
                    first,
                    MachineWideFile.Window,
                    _ =>
                    {
                        Enter();
                        entered.Set();

                        // Held until the other change has waited, or has gone in beside it.
                        waited.Wait(TestContext.Current.CancellationToken);
                        madeBefore = files.Holders.Count;
                        Interlocked.Decrement(ref inside);
                        return 0;
                    },
                    giveBack: null,
                    holders);
            }
            finally
            {
                entered.Set();
            }
        });

        entered.Wait(TestContext.Current.CancellationToken);

        var onTheMutex = MachineWideHold.WaitBegins(MachineWideFile.NameFor(TestFiles.Here, second));
        _ = onTheMutex.ContinueWith(_ => waited.Set(), TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);

        var asking = TestThread.Start(() =>
        {
            try
            {
                MachineWideFile.Update(
                    TestFiles.Here,
                    second,
                    MachineWideFile.Window,
                    _ =>
                    {
                        Enter();
                        waited.Set();
                        Interlocked.Decrement(ref inside);
                        return 0;
                    },
                    giveBack: null,
                    askers,
                    beside: null,
                    wait =>
                    {
                        told.Enqueue(wait.Line());
                        waited.Set();
                    },
                    TimeProvider.System,
                    MutexOpener.OfTheSystem,
                    TestContext.Current.CancellationToken);
            }
            finally
            {
                waited.Set();
            }
        });

        asking.Join();
        holding.Join();

        Assert.Equal((0, 0), (both, madeBefore));
        Assert.True(onTheMutex.IsCompletedSuccessfully, "the second change never waited on the mutex of the record's place");
        Assert.Empty(told);
        Assert.Single(files.Holders);
        Assert.False(File.Exists(SystemsClaim.Of(first)));
    }

    /// <summary>
    /// A claim let go removes only the very file it holds: one put at its name since - after another removed it there, as
    /// a leftover or as its holder's that ended - is that other's, and stands as it was put, answered as left there. Red on
    /// Linux and macOS where the claim is removed by its path alone (PhysicalFileSystem.RemovedOnClose): the other's claim
    /// went, and the next change of either system went in beside its live holder; or where it is left and nothing says so.
    /// Windows removes the file held itself, by its handle.
    /// </summary>
    [Fact]
    public void AClaimLetGo_RemovesOnlyTheFileItHolds_NeverOnePutAtItsNameSince()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows removes the file a claim holds by its handle, as it is closed: nothing is removed by its path there.");
        using var temp = new TempDirectory();
        var claimPath = SystemsClaim.Of(temp.Combine("host-copy-locks.json"));
        var making = TemporaryOf(claimPath, ThisSystem);
        var theirs = new ClaimHolder(Machine, 200, "stamp-200", ThisSystem);

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        var made = new HarnessFactory().FileSystem.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), making);

        using (made)
        {
            File.Delete(claimPath);
            Left(claimPath, theirs);
        }

        Assert.Equal(theirs, Holder(claimPath));
        Assert.True(made.AnotherStands, "the other's file was left at the claim's place, and the answer does not say so");
    }

    /// <summary>
    /// Another's file found at a claim's place as the change it was made for ends is said with the change's own lines once the
    /// record is let go - another thread changes it meanwhile - and where the change failed too, whose own lines are never
    /// said. Red where it is told as the claim is let go, with the record's mutex held (SystemsClaim.Claimed): every process
    /// of this system waited on the record for as long as the line took to write; where a change around it that has nothing to
    /// say of its own is no outermost change (MachineWideFile.Update), the line then told with that one's file held; or where a
    /// failed change drops it.
    /// </summary>
    /// <param name="fails">Whether the change's work fails.</param>
    /// <param name="inside">Whether the change runs inside one of another file that has nothing to say of its own, which holds that file until it ends.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnothersFileAtAClaimsPlace_IsSaidOnceTheRecordIsLetGo_WhateverTheChangeCameTo(bool fails, bool inside)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var theirs = new ClaimHolder(Machine, 200, "stamp-200", OtherSystem);
        var claims = new SystemsClaim(new AnotherPutAtItsPlace(new HarnessFactory().FileSystem, theirs), new Processes(100, ThisSystem));
        var told = new List<string>();

        var around = temp.Combine("around.json");

        // Another thread's change of the record, and of the file around it, which waits for nothing, goes in as each line is told.
        void Tell(WaitTold one)
        {
            Assert.True(TestThread.Run(() => MachineWideFile.Update(TestFiles.Here, record, TimeSpan.Zero, () => true)));
            Assert.True(TestThread.Run(() => MachineWideFile.Update(TestFiles.Here, around, TimeSpan.Zero, () => true)));
            told.Add(one.Line());
        }

        bool Change() => MachineWideFile.Update(
            TestFiles.Here,
            record,
            MachineWideFile.Window,
            lines =>
            {
                lines(() => told.Add("the change's own line"));
                return fails ? throw new HarnessException(HarnessExit.Refused, "The work's own refusal.") : true;
            },
            giveBack: null,
            claims);

        Exception? raised;

        using (Waits.TellingTo(Tell))
        {
            raised = Record.Exception(() => inside ? MachineWideFile.Update(TestFiles.Here, around, MachineWideFile.Window, Change) : Change());
        }

        Assert.Equal(fails ? "The work's own refusal." : null, raised?.Message);
        Assert.Equal(fails ? [StandsSaid(record)] : ["the change's own line", StandsSaid(record)], told);
        Assert.Equal(theirs, Holder(SystemsClaim.Of(record)));
    }

    /// <summary>
    /// A file at a claim's place naming this process's id, held by the process of that id of the other system of this machine, or
    /// by one of this system that had it before this process began, is another's: left as it stands, and said. Red where it is
    /// told by the id alone (SystemsClaim.Claimed.Judged): the other system's live claim was removed, and two changes of one
    /// record could run at once.
    /// </summary>
    /// <param name="stamp">When the process the file names began.</param>
    /// <param name="system">The system it runs on.</param>
    /// <param name="named">How the line names it.</param>
    [Theory]
    [InlineData("stamp-100", OtherSystem, "pid 100 in another system")]
    [InlineData("stamp-old", ThisSystem, "pid 100")]
    public void AnothersFileAtAClaimsPlace_OfThisProcessesIdAlone_IsLeftAndSaid(string stamp, string system, string named)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var theirs = new ClaimHolder(Machine, 100, stamp, system);
        var claims = new SystemsClaim(new AnotherPutAtItsPlace(new HarnessFactory().FileSystem, theirs), new Processes(100, ThisSystem));
        var told = new List<string>();

        using (Waits.TellingTo(wait => told.Add(wait.Line())))
        {
            Assert.True(MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => true, giveBack: null, claims));
        }

        Assert.Equal([$"leaves the file at '{SystemsClaim.Of(record)}': it is not the one this process made there: it names {named}"], told);
        Assert.Equal(theirs, Holder(SystemsClaim.Of(record)));
    }

    /// <summary>
    /// The line saying another's file stands at a claim's place, which cannot be told, is a line that could not be told: what
    /// the change took is given back, and the telling's own failure raised as it came. Red where it is told as the claim is
    /// let go (SystemsClaim.Claimed): its failure was raised as a claim left naming this process, which no claim there did.
    /// </summary>
    [Fact]
    public void AnothersFileAtAClaimsPlace_WhoseLineCannotBeTold_IsALineUntold_NeverAClaimLeft()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var theirs = new ClaimHolder(Machine, 200, "stamp-200", OtherSystem);
        var claims = new SystemsClaim(new AnotherPutAtItsPlace(new HarnessFactory().FileSystem, theirs), new Processes(100, ThisSystem));
        var closed = new IOException("The pipe is being closed.");
        var givenBack = new List<int>();
        Exception? raised;

        using (Waits.TellingTo(_ => throw closed))
        {
            raised = Record.Exception(() => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => 7, givenBack.Add, claims));
        }

        Assert.Same(closed, raised);
        Assert.Equal([7], givenBack);
        Assert.Equal(theirs, Holder(SystemsClaim.Of(record)));
    }

    /// <summary>
    /// A claim whose file system gives one file another handle at each of its names - a FUSE mount that keeps hard links, the
    /// claim written at its temporary's name and put in place at a second - is removed as it is let go, and nothing is said
    /// left: held open, it keeps its device and inode, which no other file has meanwhile. Red on Linux and macOS where the
    /// handle is compared as well (HeldDirectory.StillHolds): the claim stood, naming a live process, and every other process
    /// waited on it.
    /// </summary>
    [Fact]
    public void AClaimItsFileSystemNamesAnewAtEachName_IsStillRemovedAsItIsLetGo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows removes the file a claim holds by its handle, as it is closed: no identity is asked there.");
        using var temp = new TempDirectory();
        var claimPath = SystemsClaim.Of(temp.Combine("host-copy-locks.json"));
        var files = new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()) { Native = new AnotherHandleAtEachName() };

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        var made = files.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), TemporaryOf(claimPath, ThisSystem));
        made.Dispose();

        Assert.Equal((false, false), (File.Exists(claimPath), made.AnotherStands));
    }

    /// <summary>
    /// A claim on a mount that numbers files by their names - sshfs keeping hard links, CIFS without the server's numbers, the
    /// claim written at its temporary's name and put in place at a second - is removed as it is let go, and nothing is said:
    /// what stands there names this very process, and no other change of it can have made it while the record's mutex is held.
    /// Red on Linux and macOS where its place is judged by what its file system tells alone (SystemsClaim.Claimed): the claim
    /// stood, naming a live process, at every change of the record, and was said to be another's.
    /// </summary>
    [Fact]
    public void AClaimItsFileSystemNumbersAnewAtEachName_IsStillRemovedAsItIsLetGo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows removes the file a claim holds by its handle, as it is closed: no identity is asked there.");
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var files = new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()) { Native = new AnotherInodeAtEachName() };
        var claims = new SystemsClaim(files, new Processes(100, ThisSystem));
        var told = new List<string>();
        var stood = false;

        using (Waits.TellingTo(one => told.Add(one.Line())))
        {
            MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => stood = File.Exists(claimPath), giveBack: null, claims);
        }

        Assert.Equal((true, false), (stood, File.Exists(claimPath)));
        Assert.Empty(told);

        // The file system's own answer, which the claim is read for: the very file, told as another.
        var made = files.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), TemporaryOf(claimPath, ThisSystem));
        made.Dispose();
        Assert.Equal((true, true), (made.AnotherStands, File.Exists(claimPath)));
    }

    /// <summary>
    /// What stands at a claim's place as it is let go and cannot be read is left as it stands, said so and why: whose it is
    /// cannot be told, so it is never removed as this process's own.
    /// </summary>
    [Fact]
    public void AFileAtAClaimsPlaceThatCannotBeRead_IsLeft_AndSaidSo()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var claims = new SystemsClaim(new AnotherPutAtItsPlace(new HarnessFactory().FileSystem, path => File.WriteAllText(path, "{\"machine\": \"the-mach")), new Processes(100, ThisSystem));
        var told = new List<string>();

        using (Waits.TellingTo(one => told.Add(one.Line())))
        {
            MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, _ => true, giveBack: null, claims);
        }

        Assert.StartsWith(
            $"leaves the file at '{claimPath}': it is not the one this process made there, and whose it is cannot be told: ",
            Assert.Single(told),
            StringComparison.Ordinal);
        Assert.Equal("{\"machine\": \"the-mach", File.ReadAllText(claimPath));
    }

    /// <summary>
    /// A claim let go once it is gone from its place - with the directory it stood in, removed beneath it, or alone, removed
    /// by hand before the look at its name or between that look and its removal - ends quietly: nothing of it is left, so
    /// nothing is raised, nor another's said to stand there. Red on Linux and macOS where only one of the two kinds a system
    /// says "not there" by is read as gone, or only at the directory's hold (PhysicalFileSystem.RemovedOnClose): the change
    /// ended every run 16, saying the claim is left there; or where a name that holds nothing is told as holding another's.
    /// </summary>
    /// <param name="gone">How it went.</param>
    [Theory]
    [InlineData(WithItsDirectory)]
    [InlineData(BeforeTheLook)]
    [InlineData(AsItIsRemoved)]
    public void AClaimGoneFromItsPlace_AloneOrWithItsDirectory_IsLetGoQuietly(string gone)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows removes the file a claim holds by its handle, as it is closed, and removes no directory one is open in.");
        using var temp = new TempDirectory();
        var place = Directory.CreateDirectory(temp.Combine("state")).FullName;
        var claimPath = SystemsClaim.Of(Path.Combine(place, "host-copy-locks.json"));
        var native = new GoneAsItIsRemoved(claimPath);
        var files = new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()) { Native = native };
        var held = files.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), TemporaryOf(claimPath, ThisSystem));

        if (gone == WithItsDirectory)
        {
            Directory.Delete(place, recursive: true);
        }
        else if (gone == BeforeTheLook)
        {
            File.Delete(claimPath);
        }

        Assert.Null(Record.Exception(held.Dispose));
        Assert.Equal((gone != WithItsDirectory, gone == AsItIsRemoved ? 1 : 0), (Directory.Exists(place), native.Removals));
        Assert.Equal((false, false), (held.AnotherStands, File.Exists(claimPath)));
    }

    /// <summary>
    /// A claim let go lets the file it holds go once, on every system: as it is disposed, disposed by another thread before
    /// that ends, and disposed again after it - and it is gone from its place. So does the file itself. Red where a second disposal lets it go again
    /// (FileMade.Dispose, SystemsClaim.Claimed.Dispose): off Windows the removal ran a second time over a closed file, and every
    /// change of a record ended 70.
    /// </summary>
    [Fact]
    public void AClaimLetGo_LetsTheFileItHoldsGoOnce_HoweverOftenItIsDisposed()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var files = new CountingLetGo(new HarnessFactory().FileSystem);
        using var mutex = MutexOf(record);
        var held = new SystemsClaim(files, new Processes(100, ThisSystem)).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken);
        Exception? besides = null;

        files.AsItIsLetGo = () =>
        {
            var other = new Thread(() => besides = Record.Exception(held.Dispose));
            other.Start();
            other.Join();
        };

        held.Dispose();

        Assert.Equal((1, (Exception?)null, false), (files.LetGo, besides, File.Exists(SystemsClaim.Of(record))));

        held.Dispose();

        Assert.Equal(1, files.LetGo);

        // The file a claim is over, disposed again itself.
        var made = files.CreateNew(SystemsClaim.Of(record), Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), TemporaryOf(SystemsClaim.Of(record), ThisSystem));
        made.Dispose();
        made.Dispose();

        Assert.Equal((2, true), (files.LetGo, File.Exists(SystemsClaim.Of(record))));
    }

    /// <summary>
    /// A claim disposed again looks at nothing: one of a later change of this very process, standing at its place by then, stays.
    /// Red where each disposal judges what stands there (SystemsClaim.Claimed.Dispose): it names this process, so it was removed
    /// as this claim by another number, and two changes of one record could run at once.
    /// </summary>
    [Fact]
    public void AClaimDisposedAgain_LeavesALaterClaimOfThisProcess()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        var claims = new SystemsClaim(new AnotherPutAtItsPlace(new HarnessFactory().FileSystem, new ClaimHolder(Machine, 200, "stamp-200", OtherSystem)), new Processes(100, ThisSystem));
        using var mutex = MutexOf(record);
        var held = claims.Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken);
        var later = new ClaimHolder(Machine, 100, "stamp-100", ThisSystem);

        held.Dispose();
        Left(SystemsClaim.Of(record), later);
        held.Dispose();

        Assert.Equal(later, Holder(SystemsClaim.Of(record)));
    }

    /// <summary>The claim's directory is removed beneath it.</summary>
    private const string WithItsDirectory = "with its directory";

    /// <summary>The claim alone is removed, before its holder looks at its name.</summary>
    private const string BeforeTheLook = "alone, before the look";

    /// <summary>The claim alone is removed, between that look and its removal.</summary>
    private const string AsItIsRemoved = "alone, as it is removed";

    /// <summary>
    /// The record of the holds on hosts' copies and a repository's own lock file - each a file Windows and its WSL both
    /// change, the second where both reach the checkout - are each changed under its own claim, the lock file's in the tree's
    /// sync pieces directory; a question of either takes none, so it writes nothing.
    /// </summary>
    [Fact]
    public async Task TheRecordOfHoldsAndARepositorysLockFile_AreEachChangedUnderItsClaim_AndAskedUnderNone()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var files = new Racing(factory.FileSystem, claimPath: null, other: null);
        var record = Path.Combine(state.Path, "host-copy-locks.json");
        var runLock = new RunLock(files, factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var local = request with { Host = "local", Tree = "/repo", RunId = RunId.New() };
        var held = SystemsClaim.Of(record);
        var own = Path.Combine(layout.HarnessDirectory, HarnessLayout.SyncPiecesDirectoryName, HarnessLayout.LockFileName + ".lock");

        Assert.Equal(own, SystemsClaim.Of(layout.LockFile));

        await using (await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken))
        {
            Assert.NotNull(runLock.HeldBy(layout, request with { RunId = RunId.New() }));
            Assert.Single(runLock.Holders(layout, [request with { RunId = RunId.New() }]));
        }

        await using (await runLock.AcquireAsync(layout, local, TestContext.Current.CancellationToken))
        {
            Assert.NotNull(runLock.HeldBy(layout, local with { RunId = RunId.New() }));
        }

        // Taken inside the record's change, then given back from each; the local hold taken and given back in the lock file
        // alone; asked, none.
        Assert.Equal([held, own, held, own, own, own], files.Made);
        Assert.False(File.Exists(held));
        Assert.False(File.Exists(own));
    }

    /// <summary>
    /// A hold on a host's copy given back in a run being stopped, whose change of this machine's record of holds meets the
    /// other system's claim on it, is said not released there - the stop met as the change waited is the record's could-not,
    /// never a leave - and is still given back from the repository's own lock file, so no file holds it past the run but the
    /// one that could not be changed, said so.
    /// </summary>
    [Fact]
    public async Task AGiveBackInAStoppedRun_MeetingTheOtherSystemsClaim_SaysTheRecordUnreleased_AndStillGivesBackTheLockFile()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var record = Path.Combine(state.Path, "host-copy-locks.json");
        var claimPath = SystemsClaim.Of(record);
        var output = Substitute.For<IHarnessOutput>();
        var runLock = new RunLock(factory.FileSystem, output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var held = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken);

        Left(claimPath, new ClaimHolder(factory.Identity.CurrentMachine, 200, "stamp-200", OtherSystem));

        using var stop = new CancellationTokenSource();
        stop.Cancel();

        using (FileHolds.StoppedBy(stop.Token))
        {
            held.Release();
        }

        Assert.Empty(JsonStateFile.Read<List<LockEntry>>(factory.FileSystem, layout.LockFile) ?? []);
        Assert.Single(JsonStateFile.Read<List<LockEntry>>(factory.FileSystem, record) ?? []);
        output.Received(1).Warn(
            RunLock.CommandName,
            Arg.Is<string>(line => line.Contains(
                $"could not be released: The work was stopped, and the wait for the claim '{claimPath}' on '{record}' to be let go was stopped, so it was not done",
                StringComparison.Ordinal)));

        File.Delete(claimPath);
    }

    /// <summary>
    /// A hold on a host's copy whose write of this machine's record of holds fails after the repository's own lock file,
    /// changed inside the record's change, took it, is given back from that lock file: the run is refused in the code of
    /// the failure, and no file is left holding what it was never told it took - neither the record, never written, nor the
    /// lock file a release before this one reads. A dead hold a release before this one left in that lock file, which the
    /// lock file's change reclaimed and wrote, is said reclaimed once - the inner change stood though the outer failed.
    /// </summary>
    [Fact]
    public async Task AHoldWhoseRecordCannotBeWritten_AfterTheLockFileTookIt_IsGivenBackFromTheLockFile()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var record = Path.Combine(state.Path, "host-copy-locks.json");
        var runLock = new RunLock(new UnwrittenAt(factory.FileSystem, record), factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        // A hold 0.7.2 left on this machine by a process no system carries: an id past any a system hands out.
        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(
            layout.LockFile,
            "[{ \"host\": \"local\", \"tree\": \"/repo\", \"scope\": \"TreeExclusive\", \"holder\": { \"machine\": \""
                + factory.Identity.CurrentMachine
                + "\", \"processId\": 2147483646, \"processStamp\": \"gone\", \"runId\": \"20250101-120000-deadbeef\", "
                + "\"takenUtc\": \"2026-12-19T10:00:00.0000000+00:00\", \"command\": \"test\" } }]");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(layout, request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Single(
            (factory.StandardOutput.ToString() + factory.StandardError.ToString()).Split('\n'),
            line => line.Contains("Reclaimed ", StringComparison.Ordinal) && line.Contains("no longer running", StringComparison.Ordinal));
        Assert.Empty(JsonStateFile.Read<List<LockEntry>>(factory.FileSystem, layout.LockFile) ?? []);
        Assert.False(File.Exists(record));
        Assert.False(File.Exists(SystemsClaim.Of(record)));
        Assert.False(File.Exists(SystemsClaim.Of(layout.LockFile)));
    }

    /// <summary>
    /// A hold on a host's copy whose write of this machine's record of holds fails, and whose giving back from the repository's
    /// own lock file then leaves that file's claim, says why the take failed first - the record that could not be written - and
    /// the claim left beside it; the hold still leaves the lock file. Red where the giving back is done bare in the take's
    /// catch (RunLock.Take): the claim was raised in the place of the write's failure, which nothing then said.
    /// </summary>
    [Fact]
    public async Task AHoldWhoseRecordCannotBeWritten_AndWhoseGiveBackLeavesAClaim_SaysWhyTheTakeFailed_TheClaimBesideIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var record = Path.Combine(state.Path, "host-copy-locks.json");

        // The record's claim, then the lock file's inside it, both let go whole; the third is the give-back's, of the lock file.
        var files = new Unremoved(new UnwrittenAt(factory.FileSystem, record)) { LeavesFrom = 3 };
        var runLock = new RunLock(files, factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(layout, request, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, true), (refused.ExitCode, refused.EndsEveryRun));
        Assert.Contains($"'{record}' could not be written: There is not enough space on the disk. ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith($" Then, met beside it: {LeftSaid(layout.LockFile)}", refused.Message, StringComparison.Ordinal);
        Assert.Empty(JsonStateFile.Read<List<LockEntry>>(factory.FileSystem, layout.LockFile) ?? []);
        Assert.False(File.Exists(record));
        Assert.False(File.Exists(SystemsClaim.Of(record)));
        Assert.True(File.Exists(SystemsClaim.Of(layout.LockFile)), "the give-back's claim of the lock file is the one left");
    }

    /// <summary>
    /// The first hold taken where the record of holds has no directory yet - a user's state on a machine the tool never ran
    /// on - is taken: the directory is made before the claim, which is made in it, so the claim's create never meets a
    /// directory that is not there, which ended every run in a file failure until some other write made it.
    /// </summary>
    [Fact]
    public async Task TheFirstHoldTaken_WhereTheRecordHasNoDirectoryYet_IsTaken()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var record = Path.Combine(state.Path, "never-made", "host-copy-locks.json");
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => record);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var request = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        await using (var held = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken))
        {
            Assert.Equal(held.Entry, Assert.Single(runLock.Read(layout)));
        }

        Assert.Empty(runLock.Read(layout));
        Assert.False(File.Exists(SystemsClaim.Of(record)));
    }

    /// <summary>
    /// A hold taken where the claim's directory goes after the change was asked for and before its turn - a tree's leg copy moved
    /// aside as it is removed, while a run sent into it waits for the record - is taken, the directory made again at the claim's
    /// try. Red where the directory is made once, before the wait for the record (MachineWideList.Update): the claim's create met
    /// a directory that was not there, and ended the run in a file failure.
    /// </summary>
    [Fact]
    public async Task AHoldWhoseClaimsDirectoryWentAsItWaited_IsTaken_TheDirectoryMadeAgain()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var pieces = Path.GetDirectoryName(SystemsClaim.Of(layout.LockFile))!;
        var runLock = new RunLock(new PiecesGoneAsTheRecordIsNamed(factory.FileSystem, layout.LockFile, pieces), factory.Output, factory.Identity, factory.HostCopyRecord);
        var request = new LockRequest { Host = "local", Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" };

        // Made by an earlier change of the record, as in a tree runs have used.
        Directory.CreateDirectory(pieces);

        await using (var held = await runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken))
        {
            Assert.Equal(held.Entry, Assert.Single(runLock.Read(layout)));
        }

        Assert.Empty(runLock.Read(layout));
        Assert.False(File.Exists(SystemsClaim.Of(layout.LockFile)));
        Assert.True(Directory.Exists(pieces), "the claim's directory was made again at its try");
    }

    /// <summary>
    /// The claim's directory that cannot be made fails in the claim's own words, a file failure (16) every run decides by -
    /// made at the claim's try under the mutex (BesideRecord.MakeDirectoryOf, SystemsClaim.Take), never before the wait
    /// for the record in the record's own words. Red where the directory is made outside the claim's take, or not made at all
    /// (the claim's create then meets a directory that is not there, never the full disk).
    /// </summary>
    [Fact]
    public async Task AClaimsDirectoryThatCannotBeMade_FailsInTheClaimsOwnWords_AFileFailureEveryRunDecidesBy()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var claim = SystemsClaim.Of(layout.LockFile);
        var runLock = new RunLock(new DirectoryDenied(factory.FileSystem, Path.GetDirectoryName(claim)!), factory.Output, factory.Identity, factory.HostCopyRecord);
        var request = new LockRequest { Host = "local", Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" };

        var failed = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(layout, request, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, true), (failed.ExitCode, failed.EndsEveryRun));
        Assert.StartsWith($"The claim '{claim}' that keeps each change of '{layout.LockFile}' whole could not be taken: ", failed.Message, StringComparison.Ordinal);
        Assert.EndsWith(" Until it can be, that record is not changed.", failed.Message, StringComparison.Ordinal);
        Assert.Contains($": There is not enough space on the disk to make '{Path.GetDirectoryName(claim)}'.", failed.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(claim));
    }

    /// <summary>A disk that will not make <paramref name="denied"/>, as a full one.</summary>
    private sealed class DirectoryDenied(IFileSystem inner, string denied) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException($"There is not enough space on the disk to make '{path}'.");
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>
    /// The machine's file system, on which the directory <c>pieces</c>, holding files alone, is removed where it stands as the
    /// place of <c>record</c>'s directory is first asked - as the record's mutex is named, before the wait for it.
    /// </summary>
    private sealed class PiecesGoneAsTheRecordIsNamed(IFileSystem inner, string record, string pieces) : PassThroughFileSystem(inner)
    {
        private int _asked;

        public override string ResolveLinks(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetDirectoryName(Path.GetFullPath(record)), StringComparison.OrdinalIgnoreCase)
                && Interlocked.Exchange(ref _asked, 1) == 0
                && Directory.Exists(pieces))
            {
                foreach (var file in Directory.GetFiles(pieces))
                {
                    File.Delete(file);
                }

                Directory.Delete(pieces);
            }

            return base.ResolveLinks(path);
        }
    }

    /// <summary>
    /// A claim is born naming its maker - its system, its process and that process's start - so one whose maker was killed
    /// is always one to take back, never one being written to wait for: it stands whole from the moment it stands, and
    /// nothing is left beside it, made or refused.
    /// </summary>
    [Fact]
    public void AClaim_IsBornNamingItsMaker_AndLeavesNothingBesideIt()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("host-copy-locks.json");
        using var mutex = MutexOf(record);
        var claimPath = SystemsClaim.Of(record);
        var files = new Racing(new HarnessFactory().FileSystem, claimPath: null, other: null);
        var claims = new SystemsClaim(files, new Processes(100, ThisSystem));

        using (claims.Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken))
        {
            Assert.Equal([new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)], files.Holders);
            Assert.Equal([claimPath], Directory.GetFiles(temp.Path));
        }

        var other = new HarnessFactory().FileSystem;
        var mine = Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem));

        using (var made = other.CreateNew(claimPath, mine, TemporaryOf(claimPath, ThisSystem)))
        {
            Assert.Throws<FileStandsException>(() => other.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 200, "stamp-200", OtherSystem)), TemporaryOf(claimPath, OtherSystem)));
            Assert.Equal([claimPath], Directory.GetFiles(temp.Path));

            // What stands is what it was born holding, read through its maker's own open.
            var held = new byte[mine.Length];
            made.Position = 0;
            made.ReadExactly(held);
            Assert.Equal(mine, held);
        }

        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// A create whose temporary finds something standing at its name is refused, and leaves that file as it stands: whose it
    /// is, and whether its maker has ended, only the claim's taker can know, under its system's mutex of the record - the
    /// create, asked by anyone, never removes a temporary another maker may still be writing. Removed by the create
    /// itself, a live maker's temporary was taken from under it by any create of the same name.
    /// </summary>
    [Fact]
    public void ACreateWhoseTemporaryFindsAFileAtItsName_IsRefused_AndLeavesThatFileAsItStands()
    {
        using var temp = new TempDirectory();
        var claimPath = SystemsClaim.Of(temp.Combine("host-copy-locks.json"));
        var making = TemporaryOf(claimPath, ThisSystem);

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);
        File.WriteAllText(making, "{\"machine\": \"the-mach");

        Assert.Throws<IOException>(() => new HarnessFactory().FileSystem.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), making));
        Assert.Equal([making], Directory.GetFiles(temp.Path));
        Assert.Equal("{\"machine\": \"the-mach", File.ReadAllText(making));
    }

    /// <summary>
    /// A claim put in place at its second name whose temporary then cannot be removed is taken back from its place before
    /// the failure is raised: left there, it names its maker, alive, and every other process waits on it as a live holder's
    /// until that process's next change of the record removes it: its own system's, where the file system keeps no lock, until that process ends at the latest,
    /// another system's, which cannot ask after it, until its system next changes the record. The temporary's name is taken
    /// here, once the claim stands at its second name, by a directory, which no removal of a file takes, as a disk that would
    /// not let the temporary go refuses it. Raised as it came, a failure of the file system's: red where the temporary's
    /// removal is asked again as the claim is taken back, and its one failure raised twice over as a refusal of the harness's. It
    /// says its hold before that removal is asked, so one that cannot be taken back either says so as it stands: red where it is
    /// said after (PhysicalFileSystem.CreateNew).
    /// </summary>
    [Fact]
    public void AClaimAtItsSecondNameWhoseTemporaryCannotThenGo_IsTakenBackFromThere_BeforeTheFailureIsRaised()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename, which leaves no temporary behind.");
        using var temp = new TempDirectory();
        var claimPath = SystemsClaim.Of(temp.Combine("host-copy-locks.json"));
        var making = TemporaryOf(claimPath, ThisSystem);
        var moved = making + ".moved";
        var stuck = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (from, name) =>
            {
                if (!OperatingSystem.IsWindows())
                {
                    UnixFiles.Link(from, name);
                }

                File.Move(from, moved);
                Directory.CreateDirectory(from);
            });

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        // As many bytes each, as a claim's two forms are.
        var length = Math.Max(Encoded(Holding(told: false)).Length, Encoded(Holding(told: true)).Length);
        byte[] held = [.. Encoded(Holding(told: true)).Concat(Enumerable.Repeat((byte)' ', length)).Take(length)];
        byte[] contents = [.. Encoded(Holding(told: false)).Concat(Enumerable.Repeat((byte)' ', length)).Take(length)];

        static ClaimHolder Holding(bool told) => new(Machine, 100, "stamp-100", ThisSystem, told);

        var failure = Record.Exception(() => stuck.CreateNew(claimPath, contents, making, held));

        // The very file, by the name its temporary was moved to: its hold was said before the temporary's removal was asked.
        Assert.True(File.Exists(moved), "the claim was made at its second name before its temporary's name was taken");
        Assert.Equal(held, File.ReadAllBytes(moved));
        Assert.True(failure is IOException or UnauthorizedAccessException, $"the create failed as the disk would not let its temporary go, raised as it came: {failure}");
        Assert.False(File.Exists(claimPath), "a claim naming its live maker was left at its place");
        Assert.Equal([moved], Directory.GetFiles(Path.GetDirectoryName(claimPath)!));
    }

    /// <summary>
    /// A claim at its second name whose temporary cannot then go, and which cannot be taken back from its place either, is
    /// raised with both failures, in the code of a file failure the harness met, the take-back's naming the claim left - so
    /// its maker knows the claim it must take back as its own. The temporary's and the claim's names are each taken here by a
    /// directory, which no removal of a file takes, as a directory this process may no longer write refuses both. Raised as
    /// the take-back's failure alone, or the temporary's, the other was lost, and with it what was left where.
    /// </summary>
    [Fact]
    public void AClaimAtItsSecondNameThatCannotBeTakenBackEither_IsRaisedWithBothFailures_NamingTheClaimLeft()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a claim in place by a rename, which leaves no temporary behind.");
        using var temp = new TempDirectory();
        var claimPath = SystemsClaim.Of(temp.Combine("host-copy-locks.json"));
        var making = TemporaryOf(claimPath, ThisSystem);
        var stuck = new PhysicalFileSystem(
            Core.Platform.FilePermissionsFactory.Create(),
            (from, name) =>
            {
                if (!OperatingSystem.IsWindows())
                {
                    UnixFiles.Link(from, name);
                }

                File.Move(from, from + ".moved");
                Directory.CreateDirectory(from);
                File.Move(name, name + ".moved");
                Directory.CreateDirectory(name);
            });

        Directory.CreateDirectory(Path.GetDirectoryName(claimPath)!);

        var failure = Assert.Throws<HarnessException>(() => stuck.CreateNew(claimPath, Encoded(new ClaimHolder(Machine, 100, "stamp-100", ThisSystem)), making));
        var each = KnownCauses.EachKept(failure).ToList();

        Assert.Equal(HarnessExit.FileFailed, failure.ExitCode);
        Assert.Equal(2, each.Count);
        Assert.True(KnownCauses.FileFailure(each[0]), $"the first is the temporary's failure to go: {each[0]}");
        Assert.IsType<IOException>(each[1]);
        Assert.StartsWith($"'{claimPath}' is left standing, naming its maker: it could not be taken back as its make failed: ", each[1].Message, StringComparison.Ordinal);
        Assert.True(KnownCauses.FileFailure(each[1].InnerException!), $"the take-back's own failure is kept: {each[1].InnerException}");
        Assert.True(Directory.Exists(claimPath) && Directory.Exists(making), "the claim's and the temporary's places were left as the disk kept them");
    }

    /// <summary>What is raised of a claim of <paramref name="record"/> an <see cref="Unremoved"/> file system would not remove, and which the give-back after it then did.</summary>
    internal static string GoneSinceSaid(string record)
        => $"The claim '{SystemsClaim.Of(record)}' that keeps each change of '{record}' whole could not be removed as the change ended: The directory may no longer be written. "
            + "It is no longer there: a change of the record since removed it.";

    /// <summary>What is raised of a claim of <paramref name="record"/> an <see cref="Unremoved"/> file system would not remove, where what stands at its place cannot be told, and <paramref name="why"/>.</summary>
    private static string UntoldSaid(string record, string why)
        => $"The claim '{SystemsClaim.Of(record)}' that keeps each change of '{record}' whole could not be removed as the change ended: The directory may no longer be written. "
            + $"Whether it still stands there, or another's claim does, cannot be told: {why}";

    /// <summary>What is raised of a claim of <paramref name="record"/> an <see cref="Unremoved"/> file system would not remove, and which still stands.</summary>
    internal static string LeftSaid(string record)
        => $"The claim '{SystemsClaim.Of(record)}' that keeps each change of '{record}' whole could not be removed as the change ended: The directory may no longer be written. "
            + "It is left there with nothing holding it, and this system's next change of that record removes it. Until then, those of "
            + "another system of this machine wait on it, or until it is removed by hand.";

    /// <summary>Why whose a claim an open holds at the place of one left is cannot be told.</summary>
    private const string HeldThere = "An open holds it: another change's of the record, or that of a process asking whether it is held, to remove it where it is not.";

    /// <summary>Why a claim left naming this process cannot be told from a live one, as <paramref name="why"/> its hold is told by nothing, and who waits on it then.</summary>
    private static string HoldUntold(string why)
        => $"{why} It names this process: where it is the one left, this system's other processes wait on it until this process ends or next changes the record, "
            + "and those of another system of this machine until a process of this system next changes it; either, until it is removed by hand.";

    /// <summary>How the wait for the claim at <paramref name="claimPath"/>, of a live process of this system whose hold of it nothing tells, ends what it says.</summary>
    private static string WaitedOnUntil(string claimPath)
        => $"It is waited on until that process ends or removes it; once it has ended, or is known to hold nothing, '{claimPath}' may be removed: "
            + "removing it lets the next change of the record go on; removed while a change of the record still holds it, two changes of the record would each write over the other's)";

    /// <summary>What is said of another's file left at the place of a claim of <paramref name="record"/> as that claim is let go.</summary>
    private static string StandsSaid(string record)
        => $"leaves the file at '{SystemsClaim.Of(record)}': it is not the one this process made there: it names pid 200 in another system";

    /// <summary>One record of <paramref name="temp"/> by two spellings: as it stands, and its directory through a link - a junction on Windows.</summary>
    private static (string AsItStands, string ThroughALink) TwoSpellings(TempDirectory temp)
    {
        var real = Directory.CreateDirectory(temp.Combine("real")).FullName;
        var alias = temp.Combine("alias");
        TestLinks.DirectoryLink(alias, real);

        return (Path.Combine(real, "host-copy-locks.json"), Path.Combine(alias, "host-copy-locks.json"));
    }

    /// <summary>The temporary a claim made by <paramref name="system"/> is written into first, as that system's taker names it.</summary>
    private static string TemporaryOf(string claimPath, string system) => TemporaryBeside.For(claimPath, System.Text.Encoding.UTF8.GetBytes(system));

    /// <summary><paramref name="holder"/> as a claim holds it.</summary>
    private static byte[] Encoded(ClaimHolder holder)
    {
        using var bytes = new MemoryStream();
        JsonStateFile.Encode(bytes, holder);
        return bytes.ToArray();
    }

    /// <summary>A claim as a holder that ended, or another system's, left it.</summary>
    private static void Left(string claimPath, ClaimHolder holder)
    {
        using var stream = File.Create(claimPath);
        JsonStateFile.Encode(stream, holder);
    }

    /// <summary>The holder a claim names, read through its holder's own open, which refuses every other.</summary>
    private static ClaimHolder? HeldBy(Stream held)
    {
        held.Position = 0;
        return JsonSerializer.Deserialize<ClaimHolder>(held, JsonStateFile.Options);
    }

    /// <summary>The holder a claim names.</summary>
    private static ClaimHolder? Holder(string claimPath) => JsonStateFile.Read<ClaimHolder>(new HarnessFactory().FileSystem, claimPath);

    /// <summary>
    /// This system's way of acting on held directories, over a file system that names its files by their paths: an entry is told
    /// by its device and inode and a handle of its name's own, never the one an open of it by another name has.
    /// </summary>
    private sealed class AnotherHandleAtEachName : PassThroughNative
    {
        public override byte[]? EntryIdentityOf(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, WalkedPath path)
            => base.EntryIdentityOf(parent, name, path) is { } identity ? [.. identity, .. System.Text.Encoding.UTF8.GetBytes(name)] : null;
    }

    /// <summary>This system's way of acting on held directories, where nothing named <c>name</c> is removed, as a directory this process may no longer write refuses it.</summary>
    private sealed class RemovalRefused(string? name) : PassThroughNative
    {
        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string asked, bool directory, string at)
        {
            if (asked == name)
            {
                throw new IOException("The directory may no longer be written.");
            }

            base.Remove(parent, asked, directory, at);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, over a mount that numbers its files by their names: an entry is told by
    /// an inode of its name's own, never the one the file open by another name has.
    /// </summary>
    private sealed class AnotherInodeAtEachName : PassThroughNative
    {
        public override byte[]? EntryIdentityOf(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, WalkedPath path)
        {
            var identity = base.EntryIdentityOf(parent, name, path);

            // The device's eight bytes, then the inode's.
            if (identity is not null)
            {
                identity[8] ^= 0xFF;
            }

            return identity;
        }
    }

    /// <summary>This system's way of acting on held directories, over a file system that keeps no lock.</summary>
    private sealed class NoLocks : PassThroughNative
    {
        public override bool Lock(Microsoft.Win32.SafeHandles.SafeFileHandle file, bool shared, bool wait, string path)
            => throw new IOException("The file system keeps no lock.");
    }

    /// <summary>The machine's file system, where <c>before</c> happens just before a file no open holds is asked to be removed.</summary>
    private sealed class BeforeARemoval(IFileSystem inner, Action before) : PassThroughFileSystem(inner)
    {
        public override UnheldRemoval RemoveUnheld(string path, Func<byte[], bool> itIs)
        {
            before();
            return base.RemoveUnheld(path, itIs);
        }
    }

    /// <summary>This system's way of acting on held directories, where <c>path</c> is removed by another just before its own removal is asked.</summary>
    private sealed class GoneAsItIsRemoved(string path) : PassThroughNative
    {
        /// <summary>How many removals were asked.</summary>
        public int Removals { get; private set; }

        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, bool directory, string at)
        {
            Removals++;
            File.Delete(path);
            base.Remove(parent, name, directory, at);
        }
    }

    /// <summary>
    /// The machine's file system, where a file made new is let go and left at its place as it is closed, raising what a
    /// removal raises in a directory this process may no longer write: a claim whose removal fails as its change ends.
    /// </summary>
    internal sealed class Unremoved(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private int _made;

        /// <summary>The first of the files made new, counted from one, whose removal fails as it is closed, and each after it.</summary>
        public int LeavesFrom { get; set; } = 1;

        /// <summary>Asked as each of those is closed: whether its removal fails; every one's where null.</summary>
        public Func<bool>? Leaves { get; init; }

        /// <summary>The one of those files whose removal fails, by its place; every one's where null.</summary>
        public string? LeavesAt { get; init; }

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
        {
            return new FailsAsItCloses(base.CreateNew(path, contents, making, held), path, ++_made, this);
        }

        private sealed class FailsAsItCloses(FileMade held, string path, int at, Unremoved files) : FileMade(held)
        {
            protected override void LetGo()
            {
                // Left as it stood, read through its own open, the one Windows lets read it: whether it says that its hold is
                // told is its making's to say, by the file system it was made on.
                Position = 0;
                var contents = new byte[Length];
                ReadExactly(contents);
                base.LetGo();

                if (at >= files.LeavesFrom && (files.LeavesAt is not { } left || string.Equals(left, path, StringComparison.OrdinalIgnoreCase)) && (files.Leaves?.Invoke() ?? true))
                {
                    File.WriteAllBytes(path, contents);
                    throw new IOException("The directory may no longer be written.");
                }
            }
        }
    }

    /// <summary>The machine's file system, keeping the last file made new: what a claim holds is read through it, the one open Windows lets read it.</summary>
    private sealed class KeepsMade(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private FileMade? _made;

        /// <summary>The last file made new.</summary>
        public FileMade Made => _made ?? throw new InvalidOperationException("No file was made new.");

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null) => _made = base.CreateNew(path, contents, making, held);
    }

    /// <summary>The machine's file system, where a file made new is let go and another's, which <c>puts</c> writes, is found at its place, and left there.</summary>
    private sealed class AnotherPutAtItsPlace(IFileSystem inner, Action<string> puts) : PassThroughFileSystem(inner)
    {
        /// <summary>The file system where that other's is a claim naming <paramref name="theirs"/>.</summary>
        public AnotherPutAtItsPlace(IFileSystem inner, ClaimHolder theirs)
            : this(inner, path => Left(path, theirs))
        {
        }

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
            => new Replaced(base.CreateNew(path, contents, making, held), path, puts);

        private sealed class Replaced(FileMade held, string path, Action<string> puts) : FileMade(held)
        {
            private bool _another;

            public override bool AnotherStands => _another;

            protected override void LetGo()
            {
                base.LetGo();
                puts(path);
                _another = true;
            }
        }
    }

    /// <summary>
    /// The machine's file system, where each file made new is counted as it is let go: every disposal of the open it is over,
    /// however many, the first of them running <see cref="AsItIsLetGo"/> as it is made.
    /// </summary>
    private sealed class CountingLetGo(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times a file made here was let go.</summary>
        public int LetGo { get; private set; }

        /// <summary>What else happens as a file is first let go.</summary>
        public Action? AsItIsLetGo { get; set; }

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null) => new(new Counted(base.CreateNew(path, contents, making, held), this));

        private sealed class Counted(FileMade held, CountingLetGo files) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing && ++files.LetGo == 1)
                {
                    files.AsItIsLetGo?.Invoke();
                    held.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// The machine's file system, where another holder wins the race for <c>claimPath</c>: its first create makes the
    /// claim as <c>other</c> left it, and answers that it stands, as a create the other system made a moment before is
    /// answered; the second read of it finds the other let it go. Every create's path is kept, and how many there were.
    /// </summary>
    private sealed class Racing(IFileSystem inner, string? claimPath, ClaimHolder? other) : PassThroughFileSystem(inner)
    {
        public List<string> Made { get; } = [];

        public int Creates { get; private set; }

        public int ClaimReads { get; private set; }

        public List<ClaimHolder?> Holders { get; } = [];

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
        {
            Creates++;
            Made.Add(path);
            Holders.Add(JsonSerializer.Deserialize<ClaimHolder>(contents, JsonStateFile.Options));

            if (Creates == 1 && other is not null && string.Equals(path, claimPath, StringComparison.Ordinal))
            {
                Left(path, other);
                throw new FileStandsException(path, new IOException("made by the other system a moment before"));
            }

            return base.CreateNew(path, contents, making, held);
        }

        public override Stream OpenRead(string path)
        {
            if (string.Equals(path, claimPath, StringComparison.Ordinal) && ++ClaimReads == 2)
            {
                File.Delete(path);
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// The machine's file system, where the first create of the claim <c>claimPath</c> leaves it at its place naming its
    /// maker and raises what a create raises whose temporary and then whose take-back would not go, as a directory this
    /// process may no longer write refuses both; the second look at the claim stops the work's waits. Every create and every
    /// look counted.
    /// </summary>
    private sealed class LeftByItsTakeBack(IFileSystem inner, string claimPath, CancellationTokenSource stop) : PassThroughFileSystem(inner)
    {
        public int Creates { get; private set; }

        public int Looks { get; private set; }

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
        {
            if (++Creates == 1 && string.Equals(path, claimPath, StringComparison.Ordinal))
            {
                File.WriteAllBytes(path, held ?? contents);

                throw KnownCauses.Together(
                [
                    new IOException($"'{path}.making' could not be removed: Permission denied"),
                    new IOException($"'{path}' is left standing, naming its maker: it could not be taken back as its make failed: Permission denied"),
                ]);
            }

            return base.CreateNew(path, contents, making, held);
        }

        public override Stream OpenRead(string path)
        {
            if (string.Equals(path, claimPath, StringComparison.Ordinal) && ++Looks == 2)
            {
                stop.Cancel();
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>The machine's file system, where no path's way is walked nor a place named: each raises what <c>raised</c> makes of the path.</summary>
    private sealed class Unwalked(IFileSystem inner, Func<string, Exception> raised) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => throw raised(path);

        public override string? OpensAt(string path) => throw raised(path);
    }

    /// <summary>The machine's file system, where a whole write of <c>record</c> fails as a full disk's would.</summary>
    internal sealed class UnwrittenAt(IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        private int _writes;

        /// <summary>The first whole write of it that fails, counted from one, and each after it.</summary>
        public int From { get; init; } = 1;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, record, StringComparison.Ordinal) && ++_writes >= From)
            {
                throw new IOException("There is not enough space on the disk.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// The machine's file system, where the look <c>stopAtLook</c> at the claim <c>claimPath</c> stops the work's waits; every
    /// look counted, and every claim made kept.
    /// </summary>
    private sealed class Looked(IFileSystem inner, string claimPath, int stopAtLook, CancellationTokenSource stop) : PassThroughFileSystem(inner)
    {
        public int Looks { get; private set; }

        public List<ClaimHolder> Holders { get; } = [];

        public override FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null)
        {
            Holders.Add(JsonSerializer.Deserialize<ClaimHolder>(contents, JsonStateFile.Options)!);

            return base.CreateNew(path, contents, making, held);
        }

        public override Stream OpenRead(string path)
        {
            if (string.Equals(path, claimPath, StringComparison.Ordinal))
            {
                if (++Looks == stopAtLook)
                {
                    stop.Cancel();
                }
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// This process as <paramref name="current"/> of <paramref name="system"/> on one machine, every other process of its
    /// system ended, and nothing of another system askable.
    /// </summary>
    private sealed class Processes(int current, string system, params int[] running) : IProcessIdentity
    {
        public int CurrentId => current;

        public string CurrentMachine => Machine;

        public string CurrentSystem => system;

        public string? Current => $"stamp-{current}";

        public bool IsAlive(int processId, string? stamp) => processId == current || running.Contains(processId);

        public string? StampOf(int processId) => processId == current ? Current : null;

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids)
        {
            ids = [];

            return false;
        }

        public bool IsSame(int processId, string stamp) => processId == current && string.Equals(stamp, Current, StringComparison.Ordinal);
    }
}
