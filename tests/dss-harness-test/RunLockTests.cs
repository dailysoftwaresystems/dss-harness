using System.Diagnostics;
using System.Globalization;
using NSubstitute;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// The lock is what keeps two runs off one tree. A held lock refuses immediately and names its
/// holder, staleness is decided by liveness rather than by a timeout, and a lock is released by the
/// run that took it. Each of those is a different way for two runs to corrupt each other's results.
/// </summary>
public sealed class RunLockTests
{
    [Fact]
    public async Task AHeldLock_RefusesAtOnce_AndNamesItsHolder()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        await using var held = await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken);

        // It never waits: held to the end of this row, a lock it waited for would never come, and blocking for hours is
        // worse than a refusal somebody can act on.
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "build"),
            TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

        // Named by its process and run, never by this machine's name, which only the lock file keeps.
        Assert.Contains(
            string.Create(CultureInfo.InvariantCulture, $"is held by pid {Environment.ProcessId}, run {held.Entry.Holder.RunId}, since "),
            refusal.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.MachineName, refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("running 'sync'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A lock another run holds is an answer, returned as one and written nowhere, which a caller can
    /// turn into a verdict for the legs on that tree; a lock file nobody can use is not, and is still
    /// raised, since it stops every run on every tree alike.
    /// </summary>
    [Fact]
    public async Task AHeldLock_IsAnAnswer_AndALockFileNobodyCanUse_IsNot()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        await using (var held = await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken))
        {
            var before = File.ReadAllText(layout.LockFile);

            var attempt = await runLock.TryAcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), TestContext.Current.CancellationToken);

            Assert.Null(attempt.Handle);
            Assert.Contains(held.Entry.Holder.RunId, attempt.HeldBy, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllText(layout.LockFile));
        }

        File.WriteAllText(layout.LockFile, "not a lock file");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "build"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

        // The parser's reason is joined into the sentence, not closed twice.
        Assert.DoesNotContain("..", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A lock file that cannot be written stops every run on every tree alike: raised in the code of a
    /// file failure the harness met, naming the file, and the claim beside it that the first write of its change makes - never a refusal
    /// of what was asked, nor an error the leg executor records as a defect in this tool.
    /// </summary>
    [Fact]
    public async Task ALockFileThatCannotBeWritten_EndsInTheCodeOfAFileFailure_NamingIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);

        // Where the directory holding the lock file belongs, a file: nothing can be written there.
        temp.WriteFile(".harness-config", "not a directory");

        var layout = Layout(temp);
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "build"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.StartsWith(
            $"The claim '{SystemsClaim.Of(layout.LockFile)}' that keeps each change of '{layout.LockFile}' whole could not be taken: ",
            refusal.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(" Until it can be, that record is not changed.", refusal.Message, StringComparison.Ordinal);

        // The system's reason is joined into the sentence, not closed twice.
        Assert.DoesNotContain("..", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture says what a lock file, or the file recording who owns a run's logs, that cannot be used ends the
    /// run in as the rows above and the log owner's own end it: the disk's failure in the code of a file failure the
    /// harness met (16), a file that does not read refused (13) - never each leg locked, each leg failed or a defect - but
    /// where a removal asks what one copy alone is held by, a worker's claim or a copy's own lock, which leaves that copy
    /// alone, the rest going on; the repository's own lock file ends a clean where it is met.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysALockFileTheDiskWouldNotGiveEndsTheRunInTheCodeOfAFileFailure()
    {
        Assert.Contains(
            "A lock file, or the file that records who owns a run's logs, that the disk would not give or write ends the run in "
                + $"the code of a file failure the harness met, exit {HarnessExit.FileFailed}, and one that does not read as this "
                + $"build's JSON refuses it, exit {HarnessExit.Refused}, each naming the file - a runs directory an earlier run under "
                + "sudo left to root is the usual cause. It stops every run on every tree alike, so it is never reported as each leg "
                + "being locked by a run that does not exist, nor as each leg failed, nor as a defect in this tool. The one "
                + "exception is what one copy alone is held by, asked by whatever would remove that copy - a clean, a worktree's "
                + "deletion, a host: a mutation worker's claim, or the own lock of a leg copy or of a host's copy, that cannot be "
                + $"read leaves that copy alone, in the same code, {HarnessExit.FileFailed} or {HarnessExit.Refused}, and the rest of "
                + $"the removal goes on (`{nameof(WorkerLeft)}.{nameof(WorkerLeft.Untold)}`; a copy, or what was aside of one, whose removal a stop ended part "
                + $"way is left by one maker too, `{nameof(WorkerLeft)}.{nameof(WorkerLeft.PartWay)}`), while the repository's own lock file "
                + "ends a clean where it is met.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A command that has <c>--force-lock</c> offers it whether it was given or not, so a holder it cannot ask after is named
    /// with that option; given, the holder in the way is taken.
    /// </summary>
    [Fact]
    public void ACommandThatHasForceLock_OffersIt_GivenOrNot()
        => Assert.Equal((LockForce.Offered, LockForce.Given), (LockForces.Of(false), LockForces.Of(true)));

    /// <summary>
    /// A lock that could not be given up is said, and never stands in for the verdict of the work it
    /// guarded: the entry names this process, and is reclaimed once this run has ended; to the other system of the
    /// machine, which cannot ask after this run, it says each way out a command there has - <c>--force-lock</c>, and the
    /// lock file removed once this run has ended to a command without that option.
    /// </summary>
    [Fact]
    public async Task ALockThatCouldNotBeReleased_IsSaid_AndNotRaised()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        var handle = HeldLock.Of(await runLock.TryAcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), TestContext.Current.CancellationToken));

        // The lock file replaced by a directory: nothing can be written where it was.
        File.Delete(layout.LockFile);
        Directory.CreateDirectory(layout.LockFile);

        await handle.DisposeAsync();

        Assert.Contains("could not be released", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            "sees it held until a run there given --force-lock takes it; for a command there without that option, once it has ended, "
                + $"'{Path.GetFullPath(layout.LockFile)}' may be removed: removing it forgets every hold it records",
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What naming the record of a hold asks of another system of this machine is asked with the attempt's token, before the
    /// attempt: for a copy on another machine, and for the place of one kept here; a tree of this machine's own asks nothing.
    /// </summary>
    [Fact]
    public async Task WhatNamingARecordAsks_IsAskedWithTheAttemptsToken_ForACopyAlone()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        List<string?> asked = [];
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => state.Combine(RunLock.HostCopiesPrefix + ".json"))
        {
            Asks = (place, token) =>
            {
                asked.Add(place);
                token.ThrowIfCancellationRequested();

                return Task.CompletedTask;
            },
        };
        var own = new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "run" };
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        await using (await runLock.AcquireAsync(layout, own, stopped.Token))
        {
            Assert.Empty(asked);
        }

        await using (await runLock.AcquireAsync(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/copy", RunId.New()), stopped.Token))
        {
            Assert.Equal<string?>([null], asked);
        }

        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runLock.TryHoldPlaceAsync(own, why => why, stopped.Token));
        Assert.Equal<string?>([null, temp.Path], asked);
    }

    /// <summary>
    /// Copies taken together, one of them held by another run, whose take is written in the repository's own lock file and
    /// then fails in this machine's record of holds, are given back from the lock file; and where that cannot be written
    /// either, only the copy taken there is said to be one that could not be released - never the one another run holds,
    /// which this run never took, and which a line would tell the other system is held by it.
    /// </summary>
    [Fact]
    public async Task ATakeOfCopiesWhoseRecordCannotBeWritten_SaysUnreleasedOnlyWhatItTookInTheLockFile()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        var record = state.Combine(RunLock.HostCopiesPrefix + ".json");
        var disk = new RecordThenLockFileUnwritable(factory.FileSystem, record, layout.LockFile);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, () => record);
        var token = TestContext.Current.CancellationToken;

        LockRequest Removing(string copy) => HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy, RunId.New());

        await using var held = await runLock.AcquireAsync(layout, Removing("/home/pi/repo.worktree-b"), token);
        disk.Armed = true;

        var failure = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireEachAsync(layout, [Removing("/home/pi/repo.worktree-a"), Removing("/home/pi/repo.worktree-b")], LockForce.Unoffered, token));
        var said = factory.StandardError.ToString();

        Assert.Equal(HarnessExit.FileFailed, failure.ExitCode);
        Assert.Equal(1, said.Split("could not be released").Length - 1);
        Assert.Contains("'/home/pi/repo.worktree-a' on ssh pi could not be released: ", said, StringComparison.Ordinal);
        Assert.DoesNotContain("'/home/pi/repo.worktree-b' on ssh pi could not be released", said, StringComparison.Ordinal);
        disk.Armed = false;
    }

    /// <summary>
    /// A copy taken in the record of holds and in the repository's own lock file, whose line from the lock file's change -
    /// the holder it was reclaimed from - cannot be told, and whose lock file then cannot be written, is given back from
    /// each file once: that the copy could not be released is said once, though both the lock file's change and the
    /// record's around it give back what was taken. Given back at each change, it was said twice of the one entry.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseReclaimCannotBeTold_AndWhoseLockFileCannotThenBeWritten_IsSaidUnreleasedOnce()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        var record = state.Combine(RunLock.HostCopiesPrefix + ".json");
        var disk = new RecordThenLockFileUnwritable(factory.FileSystem, state.Combine("never-written.json"), layout.LockFile) { Armed = true };
        var output = new UntellableOutput(factory.Output, line => line.StartsWith("Reclaimed ", StringComparison.Ordinal), new IOException("The pipe has been ended."));
        var runLock = new RunLock(disk, output, factory.Identity, () => record);

        Write(layout, Entry(Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone"));

        var failure = await Record.ExceptionAsync(() => runLock.AcquireAsync(
            layout,
            HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/repo.worktree-a", RunId.New()),
            TestContext.Current.CancellationToken));
        var said = factory.StandardError.ToString();
        disk.Armed = false;

        Assert.NotNull(failure);
        Assert.Single(output.Untold);
        Assert.Equal(1, said.Split("could not be released").Length - 1);
        Assert.Contains("'/home/pi/repo.worktree-a' on ssh pi could not be released: ", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// The real file system, but that once armed every whole write of one file fails and every one of another but the first,
    /// as a disk that fills does.
    /// </summary>
    private sealed class RecordThenLockFileUnwritable(IFileSystem inner, string always, string afterOne) : PassThroughFileSystem(inner)
    {
        private int _written;

        public bool Armed { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Armed && (Same(path, always) || (Same(path, afterOne) && _written++ > 0)))
            {
                throw new IOException("There is not enough space on the disk.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        private static bool Same(string path, string file) => string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A lock this run could not release - a full disk - never refuses this run's own later legs, which would otherwise
    /// be refused by a lock their own run has done with; it leaves the lock file with the next change this run makes.
    /// </summary>
    [Fact]
    public async Task ALockThatCouldNotBeReleased_NeverRefusesThisRunsOwnLaterLegs()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var disk = new FullDiskFileSystem(factory.FileSystem);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        var sync = HeldLock.Of(await runLock.TryAcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken));
        disk.Full = true;
        await sync.DisposeAsync();
        disk.Full = false;

        Assert.Contains("could not be released", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Equal("sync", Assert.Single(runLock.Read(layout)).Holder.Command);

        var build = await runLock.TryAcquireAsync(layout, Request(LockScope.TreeShared, "build") with { Variant = "debug" }, TestContext.Current.CancellationToken);

        Assert.Null(build.HeldBy);
        Assert.Equal("build", Assert.Single(runLock.Read(layout)).Holder.Command);
        HeldLock.Of(build).Release();
    }

    [Fact]
    public async Task ARecycledProcessId_IsNotMistakenForALiveHolder()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        // This process's own id, recorded with a start time it cannot have: exactly what a run sees
        // after the operating system has handed the id out again.
        Write(layout, Entry(Environment.MachineName, Environment.ProcessId, "some-other-process"));

        await using var taken = await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken);

        Assert.Single(runLock.Read(layout));
        Assert.Equal(Environment.ProcessId, runLock.Read(layout).Single().Holder.ProcessId);
        Assert.Contains("Reclaimed", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeadHolderOnThisMachine_IsReclaimedAndTheReclaimIsReported()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        // An id no process on any platform carries.
        Write(layout, Entry(Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone"));

        await using var taken = await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken);

        Assert.Single(runLock.Read(layout));
        Assert.Contains("Reclaimed", factory.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Contains("no longer running", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A lock taken whose line about the holder it was reclaimed from cannot be told - the output failing - is given back as
    /// that failure is raised: its run never learns it holds the tree, and this process runs on. Red where the failure alone
    /// is raised, the tree held by this process until it ends.
    /// </summary>
    [Fact]
    public async Task ALockTakenWhoseReclaimCannotBeTold_IsGivenBack_AndTheFailureRaised()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(factory.Output, line => line.StartsWith("Reclaimed ", StringComparison.Ordinal), unwritable);
        var runLock = new RunLock(factory.FileSystem, output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, Entry(Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone"));

        Assert.Same(unwritable, await Assert.ThrowsAsync<IOException>(
            async () => await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken)));
        Assert.Single(output.Untold);
        Assert.Empty(runLock.Read(layout));
    }

    /// <summary>
    /// A take of two trees, a run holding one, whose line about the ended holder it reclaimed cannot be told is still refused
    /// naming that run, the line's failure beside it, and the tree it did take given back; a defect met there is raised as it
    /// is, over the refusal, the tree given back all the same. Red where only a claim left is said beside a refusal
    /// (RunLock.Took.Beside), the take ending in the line's failure and the run in the way named by nothing; or where a defect
    /// is kept beside it.
    /// </summary>
    /// <param name="defect">Whether telling the line meets a defect, rather than a closed pipe.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATakeARunIsInTheWayOf_WhoseReclaimCannotBeTold_KeepsTheRefusal_AndRaisesADefectAsItIs(bool defect)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        Exception met = defect ? new InvalidOperationException("a defect met as the line is told") : new IOException("The pipe is being closed.");
        var output = new UntellableOutput(factory.Output, line => line.StartsWith("Reclaimed ", StringComparison.Ordinal), met);
        var plain = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var runLock = new RunLock(factory.FileSystem, output, factory.Identity, factory.HostCopyRecord);
        var held = Request(LockScope.TreeExclusive, "test") with { Tree = "/held" };
        var ask = new[] { Request(LockScope.TreeExclusive, "fold-agent") with { Tree = "/free" }, Request(LockScope.TreeExclusive, "fold-agent") with { Tree = "/held" } };
        await using var run = await plain.AcquireAsync(layout, held, TestContext.Current.CancellationToken);
        var holder = plain.HeldBy(layout, ask[1]);

        // Beside the run's entry, the one an ended run left.
        var entries = File.ReadAllText(layout.LockFile).TrimEnd();
        File.WriteAllText(layout.LockFile, $"{entries[..^1]},{Entry(Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone")}]");

        LockAttempts? answered = null;
        var raised = await Record.ExceptionAsync(async () => answered = await runLock.TryAcquireEachAsync(layout, ask, LockForce.Unoffered, TestContext.Current.CancellationToken));

        Assert.Single(output.Untold);
        Assert.NotNull(holder);

        if (defect)
        {
            Assert.Same(met, raised);
        }
        else
        {
            Assert.Null(raised);
            Assert.Same(met, answered!.Met);
            Assert.Equal([(null, null), (null, holder)], answered.Each.Select(each => (each.Handle, each.HeldBy)));
        }

        Assert.Equal(run.Entry.Holder.RunId, Assert.Single(plain.Read(layout)).Holder.RunId);
    }

    /// <summary>
    /// Everywhere else this tool reads JSON, a shape it does not recognise is a hard failure rather
    /// than silent data loss. This file is no exception: a member nobody declared is a file written
    /// by something else, or by a build from the future, and quietly dropping half of it is how a
    /// lock gets judged on what survived the read.
    /// </summary>
    [Fact]
    public async Task ALockFileWithAMemberThisBuildDoesNotKnow_IsRefused_RatherThanPartlyRead()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, Entry(Environment.MachineName, int.MaxValue - 1, processStamp: null).Replace(
            "\"command\": \"test\"",
            "\"command\": \"test\", \"somethingNobodyDeclared\": 1",
            StringComparison.Ordinal));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
    }

    /// <summary>
    /// An entry recorded with no stamp can only be judged by whether anything at all carries its id - which is the check the
    /// stamp exists to retire. Kept while something does, because taking what a live run holds is the worse of the two mistakes.
    /// </summary>
    [Fact]
    public async Task AnEntryFromAnOlderBuild_IsKeptWhileItsIdIsCarried_AndSaysWhySoItCanBeForced()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, Entry(Environment.MachineName, Environment.ProcessId, processStamp: null));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "build"),
            LockForce.Offered,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

        // Told apart from an ordinary holder, because waiting for this one could mean waiting for a
        // run that finished before the upgrade - with the way out the asking command has: a build has --force-lock, a
        // sync does not, and is told the lock file instead.
        Assert.Contains("(recorded without the time its process started, so a reused id cannot be told from it; --force-lock takes it)", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"(recorded without the time its process started, so a reused id cannot be told from it; once it has ended, '{Path.GetFullPath(layout.LockFile)}' may be removed: ",
            runLock.HeldBy(layout, Request(LockScope.TreeExclusive, "sync")),
            StringComparison.Ordinal);

        await using var forced = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            LockForce.Given,
            TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// An entry recorded with no stamp, whose id nothing carries, is still reclaimed once its process is gone, said with the
    /// way out the asking command has: a sync, which has no <c>--force-lock</c>, is told the lock file, never that option.
    /// </summary>
    [Fact]
    public async Task AnEntryFromAnOlderBuild_WhoseIdNothingCarries_IsStillReclaimed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, Entry(Environment.MachineName, int.MaxValue - 1, processStamp: null));

        await using var taken = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken);

        Assert.Contains("Reclaimed", factory.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            $"; once it has ended, '{Path.GetFullPath(layout.LockFile)}' may be removed: removing it forgets every hold it records",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("--force-lock", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An entry only a build older than 0.7.2 wrote - holding the wall-clock start time a build before process stamps recorded
    /// (processStartedUtc) - is no shape this build reads: refused, 13, naming the lock file and that member, with the file left
    /// as it was, never read by a path of its own. Red where the member is declared again (LockHolder).
    /// </summary>
    [Fact]
    public async Task AnEntryOnlyABuildOlderThan072Wrote_IsRefusedNamingIt_WithNothingChanged()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, LegacyEntry(Environment.MachineName, int.MaxValue - 1));
        var before = await File.ReadAllTextAsync(layout.LockFile, TestContext.Current.CancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"'{Path.GetFullPath(layout.LockFile)}' is not readable as JSON", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("processStartedUtc", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllTextAsync(layout.LockFile, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AHolderOnThisMachineThatStillReadsAlive_CanStillBeForced()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        // Held by this very process under this very process's stamp, so it is alive by every test
        // this machine can apply and is never reclaimed on its own. Without a way to force it, an id
        // that has come back around to something live holds a tree for ever and only editing the
        // file by hand recovers it.
        Write(layout, Entry(Environment.MachineName, factory.Identity.CurrentId, factory.Identity.Current));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

        await using var forced = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            LockForce.Given,
            TestContext.Current.CancellationToken);

        Assert.Contains("--force-lock was given", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHolderOnAnotherMachine_StandsUntilItIsForced()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        // Dead by every test this machine can apply, and still not reclaimed: nothing here can ask
        // that machine whether the run is still going.
        Write(layout, Entry("another-machine", int.MaxValue - 1, "a-process-elsewhere"));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

        // Said to be another machine's, never named: the record keeps the name, which is how the two are told apart. A
        // machine renamed since - a Mac, by the network it joined - reads as another: the reader is told the way out the
        // asking command has - a sync, which has no --force-lock, the lock file to remove once that run has ended.
        Assert.Contains($"is held by pid {int.MaxValue - 1} on another machine, run ", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(
            "(that machine - or this one, under an earlier name - cannot be asked whether it still runs; once it has ended, "
                + $"'{Path.GetFullPath(layout.LockFile)}' may be removed: removing it forgets every hold it records, so remove it only once no "
                + "run of either system is using it)",
            refusal.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("another-machine", refusal.Message, StringComparison.Ordinal);

        await using var forced = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            LockForce.Given,
            TestContext.Current.CancellationToken);

        Assert.Single(runLock.Read(layout));
        Assert.Contains($"from pid {int.MaxValue - 1} on another machine, run ", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains("--force-lock", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("another-machine", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run lock taken inside one isolation stands to a run inside another, which cannot ask whether its holder still runs, said so with the way out; and is taken back from
    /// outside once that process has ended - as the run that starts the next isolation takes the lock itself first, so nothing a killed one left is in the next one's way.
    /// </summary>
    [Fact]
    public async Task ALockTakenInsideAnIsolation_StandsToAnother_AndIsTakenBackFromOutsideOnceItsProcessEnded()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        var token = TestContext.Current.CancellationToken;
        RunLock Seen(string? own, params int[] here) => new(factory.FileSystem, factory.Output, new ProcessIdentity(new HostPlatform(), view: new ProcessIdentityTests.View(own, here)), factory.HostCopyRecord);

        // Never let go, as a killed process lets go of nothing: this test's own process, by whose id a view says who runs.
        var left = await Seen("7").AcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), token);

        var beside = await Assert.ThrowsAsync<HarnessException>(() => Seen("8").AcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), token));
        Assert.Contains($"pid {Environment.ProcessId} outside this isolation", beside.Message, StringComparison.Ordinal);
        Assert.Contains("it runs outside the isolation this runs in", beside.Message, StringComparison.Ordinal);

        var running = await Assert.ThrowsAsync<HarnessException>(() => Seen(null, Environment.ProcessId).AcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), token));
        Assert.Contains($"pid {Environment.ProcessId} inside an isolation", running.Message, StringComparison.Ordinal);

        await using var taken = await Seen(null).AcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), token);

        Assert.Single(Seen(null).Read(layout));
        Assert.Contains("which is no longer running", factory.StandardError.ToString() + factory.StandardOutput, StringComparison.Ordinal);
        GC.KeepAlive(left);
    }

    /// <summary>
    /// A hold on a host's copy the other system of this machine took - kept in this machine's record of holds and in the
    /// tree's own lock file alike - is named, to a sync, with every file it is kept in, each removed once that holder has
    /// ended: removing one alone leaves it held by the other, so naming one would leave the sync no way out.
    /// </summary>
    [Fact]
    public async Task AHoldOnAHostsCopyTheOtherSystemTook_NamesEveryFileItIsKeptIn_ToASync()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        var record = state.Combine(RunLock.HostCopiesPrefix + ".json");
        var other = Substitute.For<IProcessIdentity>();

        other.CurrentMachine.Returns(factory.Identity.CurrentMachine);
        other.CurrentSystem.Returns("the-other-system");
        other.CurrentId.Returns(7);
        other.Current.Returns("seven");

        LockRequest Synced() => new() { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        await using var held = await new RunLock(factory.FileSystem, factory.Output, other, () => record).AcquireAsync(layout, Synced(), TestContext.Current.CancellationToken);
        var said = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => record).HeldBy(layout, Synced());
        var removing = "may be removed: removing it forgets every hold it records, so remove it only once no run of either system is using it";

        Assert.EndsWith(
            $"once it has ended, '{Path.GetFullPath(record)}' {removing}, and '{Path.GetFullPath(layout.LockFile)}' {removing}).",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A holder this process cannot ask after is named with the way out the asking command has, given with its take:
    /// <c>--force-lock</c> only to a command that has the option - a build's leg, its take offering it - and to every
    /// other - a sync, a worktree's deletion, a clean's look at a sweep, an agent's hold of its trees, and every question of
    /// who holds a lock, which takes nothing: one asked, many asked at once, and the holders a command's --apply would meet,
    /// read and refused - the lock file to remove once that holder has ended, and what removing it does; never an option
    /// the command would refuse.
    /// </summary>
    [Fact]
    public async Task AHolderThisProcessCannotAskAfter_IsNamedWithTheWayOutTheAskingCommandHas()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var family = DssHarness.Core.Mutations.WorkerFamily.Of("/repo", "abc1234");
        var removal = "once it has ended, "
            + $"'{Path.GetFullPath(layout.LockFile)}' may be removed: removing it forgets every hold it records, so remove it only once no "
            + "run of either system is using it)";

        Write(layout, Entry("another-machine", int.MaxValue - 1, "a-process-elsewhere"));

        Assert.EndsWith(removal + ".", runLock.HeldBy(layout, Request(LockScope.TreeExclusive, "sync")), StringComparison.Ordinal);
        Assert.EndsWith(removal + ".", runLock.HeldBy(layout, HostCopyRemover.RemovalLock(HostId.Local, "/repo", RunId.New())), StringComparison.Ordinal);
        Assert.EndsWith(removal + ".", runLock.HeldBy(layout, Assert.Single(runLock.LocalTreesWhole("fold", RunId.New(), "/repo"))), StringComparison.Ordinal);
        Assert.EndsWith(removal + ".", runLock.HeldBy(layout, Request(LockScope.TreeExclusive, "build")), StringComparison.Ordinal);

        // Every other question of who holds it alike, through the one owner of a question's way out: many asked at once,
        // and the holders a command's --apply would meet, read and refused.
        var holders = new TreeHolders(runLock, factory.Slots, factory.Identity);

        Assert.EndsWith(removal + ".", Assert.Single(runLock.HeldByEach(layout, [Request(LockScope.TreeExclusive, "build")]))!, StringComparison.Ordinal);
        Assert.Contains(removal, Assert.Single(holders.Read(layout, [Request(LockScope.TreeExclusive, "build")], [], KeptCopiesAsked.None).Holders).Said, StringComparison.Ordinal);
        Assert.Contains(removal, holders.Refused(layout, Request(LockScope.TreeExclusive, "build"), new LockAttempt(null, null, Assert.Single(runLock.Read(layout)))).Said, StringComparison.Ordinal);
        Assert.EndsWith(
            "; --force-lock takes it).",
            (await runLock.TryAcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), LockForce.Offered, TestContext.Current.CancellationToken)).HeldBy,
            StringComparison.Ordinal);

        Write(layout, Entry("another-machine", int.MaxValue - 1, "a-process-elsewhere", tree: family.SweepKey));

        Assert.EndsWith(
            removal + ".",
            runLock.HeldBy(layout, DssHarness.Core.Mutations.MutationWorkers.SweepLock(HostId.Local, family, RunId.New(), "clean")),
            StringComparison.Ordinal);
        Assert.Contains(
            $"names the way out the asking command has (`{nameof(ProcessHolders)}.ElsewhereNote`, `{nameof(WayOut)}`), carried with the lock's "
                + $"take (`{nameof(RunLock)}.{nameof(RunLock.TryAcquireAsync)}`, `{nameof(LockForce)}`): `--force-lock` only where that "
                + "command has the option",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>--force-lock</c> takes what stood as its command began, told by the entry whole: a hold taken since is in its way as
    /// without the option - another run's, and the very run's that held it then, given up and taken again.
    /// </summary>
    /// <param name="again">Whether what stands now is the run that held it as the command began, which took it again.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForcingALock_TakesWhatStoodAsTheCommandBegan_AndNothingTakenSince(bool again)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var token = TestContext.Current.CancellationToken;
        var other = Request(LockScope.TreeExclusive, "test");
        var first = await runLock.AcquireAsync(layout, other, token);
        var forcing = LockForceKit.Now(LockForce.Given, runLock, layout);

        await first.DisposeAsync();

        // The hold taken since begins at a later time, however coarse this machine's clock is.
        await TestWaits.UntilAsync(() => DateTimeOffset.UtcNow > first.Entry.Holder.TakenUtc.AddMilliseconds(1), token);
        await using var since = await runLock.AcquireAsync(layout, again ? other : Request(LockScope.TreeExclusive, "test"), token);

        var refused = await runLock.TryAcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), forcing, token);

        Assert.False(refused.Taken);
        Assert.NotNull(runLock.HeldBy(layout, Request(LockScope.TreeExclusive, "build")));

        var taken = await runLock.TryAcquireAsync(layout, Request(LockScope.TreeExclusive, "build"), LockForceKit.Now(LockForce.Given, runLock, layout), token);

        Assert.True(taken.Taken);
        RunLockHandle.ReleaseTogether([taken.Handle!]);
    }

    [Fact]
    public async Task ForcingALock_TakesOnlyTheOneInTheWay()
    {
        // --force-lock says "this lock is stale, take it", about the lock that is refusing this
        // run. Taking every other machine's lock as well would drop holds on trees and variants
        // this run never asked about — including one another run is part way through syncing.
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, Entry("another-machine", int.MaxValue - 1, "a-process-elsewhere", tree: "/other-repo"));

        await using var forced = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            LockForce.Given,
            TestContext.Current.CancellationToken);

        var kept = runLock.Read(layout);

        Assert.Equal(2, kept.Count);
        Assert.Contains(kept, entry => entry.Tree == "/other-repo");
        Assert.DoesNotContain("--force-lock", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task VariantsShareATree_ButNeverTheSameVariant()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        await using var msvc = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeShared, "build") with { Variant = "x86_64-msvc-release" },
            TestContext.Current.CancellationToken);

        // Another variant of the same tree builds beside it: each has its own build directory.
        await using var gcc = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeShared, "build") with { Variant = "x86_64-gcc-release" },
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeShared, "test") with { Variant = "x86_64-msvc-release" },
            TestContext.Current.CancellationToken));

        Assert.Equal(2, runLock.Read(layout).Count);
    }

    [Fact]
    public async Task ASyncTakesTheWholeTree_AndABuildKeepsASyncOut()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        await using (await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, "sync"), TestContext.Current.CancellationToken))
        {
            // Nothing may build while its sources are being replaced.
            await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
                layout,
                Request(LockScope.TreeShared, "build") with { Variant = "x86_64-msvc-release" },
                TestContext.Current.CancellationToken));
        }

        await using var build = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeShared, "build") with { Variant = "x86_64-msvc-release" },
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ALockIsReleasedOnlyByTheRunThatTookIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        // Another run, on another machine, holding another variant of the same tree.
        Write(layout, Entry("another-machine", 4321, "a-process-elsewhere", variant: "x86_64-gcc-release", scope: "TreeShared"));

        var handle = await runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeShared, "build") with { Variant = "x86_64-msvc-release" },
            TestContext.Current.CancellationToken);

        handle.Release();

        var remaining = runLock.Read(layout).Single();
        Assert.Equal("another-machine", remaining.Holder.Machine);
        Assert.Equal("x86_64-gcc-release", remaining.Variant);

        // Releasing twice is not an error, and takes nothing else with it.
        handle.Release();
        Assert.Single(runLock.Read(layout));
    }

    [Fact]
    public async Task ALockFileThatCannotBeRead_IsNeverReadAsFree()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        await File.WriteAllTextAsync(layout.LockFile, "{ this is not the lock file }", TestContext.Current.CancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            layout,
            Request(LockScope.TreeExclusive, "sync"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
    }

    [Fact]
    public async Task TwoRunsAskingAtOnce_LeaveExactlyOneHolder()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);

        // Separate instances, as two processes would be: the file is read, decided and written as
        // one step, or both would read "free" and both would write themselves in.
        var attempts = Enumerable.Range(0, 8).Select(index => Task.Run(async () =>
        {
            var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);

            try
            {
                await runLock.AcquireAsync(layout, Request(LockScope.TreeExclusive, $"sync {index}"), TestContext.Current.CancellationToken);
                return true;
            }
            catch (HarnessException)
            {
                return false;
            }
        }));

        var taken = await Task.WhenAll(attempts);

        Assert.Equal(1, taken.Count(success => success));
        Assert.Single(new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord).Read(layout));
    }

    [Fact]
    public async Task ASharedLockWithNoVariant_IsRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.AcquireAsync(
            Layout(temp),
            Request(LockScope.TreeShared, "build"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
    }

    /// <summary>
    /// Asking which run holds a lock writes nothing - no lock file, no directory for one - and does what
    /// it was given to do while nothing holds it: what removes a build directory from a full disk asks this.
    /// </summary>
    [Fact]
    public void AskingWhoHoldsALock_WritesNothing_AndDoesTheWork_WhereNothingHoldsIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var done = false;

        Assert.Null(runLock.HeldBy(layout, Building("x86_64-gcc-debug"), () => done = true));

        Assert.True(done);
        Assert.False(File.Exists(layout.LockFile));
        Assert.False(Directory.Exists(Path.GetDirectoryName(layout.LockFile)));
    }

    /// <summary>
    /// A variant a run holds is named as a refusal names it, and nothing is done under it; another variant
    /// of the same tree is free. The lock file is left exactly as it was.
    /// </summary>
    [Fact]
    public async Task AskingWhoHoldsALock_NamesTheRunHoldingIt_AndDoesNothingUnderIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        await using var held = await runLock.AcquireAsync(layout, Building("x86_64-gcc-debug") with { Command = "build" }, TestContext.Current.CancellationToken);
        var before = File.ReadAllText(layout.LockFile);
        var done = false;

        var holder = runLock.HeldBy(layout, Building("x86_64-gcc-debug"), () => done = true);

        Assert.NotNull(holder);
        Assert.Contains(held.Entry.Holder.RunId, holder, StringComparison.Ordinal);
        Assert.Contains("'build'", holder, StringComparison.Ordinal);
        Assert.False(done);

        Assert.Null(runLock.HeldBy(layout, Building("x86_64-gcc-release"), () => done = true));
        Assert.True(done);
        Assert.Equal(before, File.ReadAllText(layout.LockFile));
    }

    /// <summary>
    /// The entry of a run that has ended holds nothing, and is passed over without a word and left in the
    /// file: taking it back, as a run taking the lock does, would write the file.
    /// </summary>
    [Fact]
    public void AskingWhoHoldsALock_PassesOverADeadHoldersEntry_AndLeavesIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);

        Write(layout, Entry(Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone"));
        var before = File.ReadAllText(layout.LockFile);

        Assert.Null(runLock.HeldBy(layout, Building("x86_64-gcc-debug")));

        Assert.Equal(before, File.ReadAllText(layout.LockFile));
        Assert.DoesNotContain("Reclaimed", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// What is done while nothing holds the lock is done before any run can take it: a run asking for it
    /// meanwhile waits for the work to end, and takes it after.
    /// </summary>
    [Fact]
    public async Task ARunAskingForALock_WaitsForWhatIsDoneWhileNothingHoldsIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        Task<LoneLockAttempt>? taking = null;

        Assert.Null(runLock.HeldBy(layout, Building("x86_64-gcc-debug"), () =>
        {
            taking = Task.Run(() => runLock.TryAcquireAsync(layout, Building("x86_64-gcc-debug"), CancellationToken.None));

            // Held off for as long as the work runs.
            Assert.False(taking.Wait(TimeSpan.FromMilliseconds(500)), "a run took the lock while the work under it ran");
        }));

        var attempt = await taking!;

        Assert.NotNull(attempt.Handle);
        HeldLock.Of(attempt).Release();
    }

    /// <summary>
    /// The requests a command makes to take trees whole on this machine: one for each tree, in order, each keyed where it
    /// leads, so one asked through a link meets a hold taken on the tree it leads to - and one on another tree does not.
    /// </summary>
    [Fact]
    public async Task TheRequestsToTakeTreesWhole_AreKeyedWhereEachLeads()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var reached = Directory.CreateDirectory(temp.Combine("elsewhere", "o1--ag")).FullName;
        var other = Directory.CreateDirectory(temp.Combine("other")).FullName;
        TestLinks.DirectoryLink(temp.Combine("linked"), temp.Combine("elsewhere"));
        var run = RunId.New();

        var requests = runLock.LocalTreesWhole("fold-agent", run, temp.Combine("linked", "o1--ag"), other);

        Assert.Equal([runLock.Key(HostId.Local.ToString(), reached), runLock.Key(HostId.Local.ToString(), other)], requests.Select(request => request.Tree));
        Assert.All(requests, request =>
        {
            Assert.Equal(HostId.Local.ToString(), request.Host);
            Assert.Equal(LockScope.TreeExclusive, request.Scope);
            Assert.Equal(run, request.RunId);
            Assert.Equal("fold-agent", request.Command);
        });

        await using (await runLock.AcquireAsync(layout, Whole(reached), TestContext.Current.CancellationToken))
        {
            Assert.NotNull(runLock.HeldBy(layout, requests[0]));
            Assert.Null(runLock.HeldBy(layout, requests[1]));
        }
    }

    /// <summary>
    /// A tree on this machine is one key however it is reached: an entry written through a link - as a worktree under a
    /// worktrees root that is a junction to another disk is spelled from the main checkout - and a request spelled as
    /// git spells it, every link followed, meet, whichever writes and whichever asks, and the entry records the tree as
    /// it was spelled.
    /// </summary>
    [Fact]
    public async Task ATreeReachedThroughALink_IsOneKeyWithTheTreeItLeadsTo()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var reached = Directory.CreateDirectory(temp.Combine("elsewhere", "o1--ag")).FullName;
        TestLinks.DirectoryLink(temp.Combine("linked"), temp.Combine("elsewhere"));
        var linked = temp.Combine("linked", "o1--ag");
        var copy = Path.Combine(linked, ".legs", "357e24c");
        var copyReached = Path.Combine(reached, ".legs", "357e24c");

        await using (var throughTheLink = await runLock.AcquireAsync(layout, Whole(copy), TestContext.Current.CancellationToken))
        {
            Assert.Equal(copy, throughTheLink.Entry.Tree);
            Assert.False((await runLock.TryAcquireAsync(layout, Whole(copyReached), TestContext.Current.CancellationToken)).Taken);
            Assert.StartsWith($"'{copyReached}' on local is held by pid ", runLock.HeldBy(layout, Whole(copyReached)), StringComparison.Ordinal);
        }

        await using (await runLock.AcquireAsync(layout, Whole(copyReached), TestContext.Current.CancellationToken))
        {
            Assert.False((await runLock.TryAcquireAsync(layout, Whole(copy), TestContext.Current.CancellationToken)).Taken);
            Assert.NotNull(runLock.HeldBy(layout, Whole(copy)));
        }
    }

    /// <summary>
    /// Only this machine's trees are keyed by where they lead: a host's - a WSL distribution's or an ssh host's - whose links
    /// this machine cannot follow, is the key it is spelled as, though a link of this machine's lies along that spelling.
    /// And asked for several things at once, the lock tells each live entry to every request it is in the way of, and to no
    /// other: the same tree whole, and a removal of a tree it is kept inside, but never another tree or another variant.
    /// </summary>
    [Fact]
    public async Task OnlyThisMachinesTreesAreKeyedByWhereTheyLead_AndEachEntryIsToldToWhatItIsInTheWayOf()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var reached = Directory.CreateDirectory(temp.Combine("elsewhere", "tree")).FullName;
        TestLinks.DirectoryLink(temp.Combine("linked"), temp.Combine("elsewhere"));
        var tree = temp.Combine("linked", "tree");

        Assert.Equal(tree, runLock.Key("ssh pi", tree));
        Assert.Equal(tree, runLock.Key("wsl ubuntu", tree));
        Assert.Equal(reached, runLock.Key("local", tree));

        await using var held = await runLock.AcquireAsync(layout, Whole(tree) with { Scope = LockScope.TreeShared, Variant = "debug" }, TestContext.Current.CancellationToken);

        var whole = Whole(tree);
        var removing = Whole(temp.Combine("linked")) with { Command = RunLock.RemovalCommand };
        var holding = Assert.Single(runLock.Holders(
            layout,
            [Whole(temp.Combine("elsewhere")), whole, Whole(reached) with { Scope = LockScope.TreeShared, Variant = "release" }, removing]));

        Assert.Equal(held.Entry, holding.Entry);
        Assert.Equal([whole, removing], holding.Of);
    }

    /// <summary>
    /// What is asked within a run meets none of that run's holds - a removal of the tree it holds whole, what is kept inside a
    /// tree it removes - however the lock is asked: taken, or only asked, one by one or together; and meets every other run's
    /// as ever, and that run's own where it is not asked within it. Red where the run a request is asked within is not looked
    /// at, or passes over another run's hold as well (Reading.InTheWay).
    /// </summary>
    [Fact]
    public async Task WhatIsAskedWithinARun_MeetsNoneOfItsHolds_AndEveryOtherRuns()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var deleting = Whole("/repo/wt") with { Command = "delete-agent" };
        var removing = Whole("/repo/wt") with { Command = RunLock.RemovalCommand };
        var copy = Whole("/repo/wt/.legs/357e24c") with { Command = RunLock.RemovalCommand };

        await using var agent = await runLock.AcquireAsync(layout, deleting, token);

        Assert.Contains($"run {deleting.RunId.Value}", runLock.HeldBy(layout, removing), StringComparison.Ordinal);
        Assert.Null(runLock.HeldBy(layout, removing with { Within = deleting.RunId }));
        Assert.Contains($"run {deleting.RunId.Value}", (await runLock.TryAcquireAsync(layout, removing, token)).HeldBy, StringComparison.Ordinal);

        await using var removal = HeldLock.Of(await runLock.TryAcquireAsync(layout, removing with { Within = deleting.RunId }, token));

        Assert.Contains($"run {removing.RunId.Value}", runLock.HeldBy(layout, copy), StringComparison.Ordinal);
        Assert.Equal([null], runLock.HeldByEach(layout, [copy with { Within = removing.RunId }]));
        Assert.Contains($"run {removing.RunId.Value}", runLock.HeldBy(layout, copy with { Within = deleting.RunId }), StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the links along a tree on this machine cannot be followed - they form a cycle - the lock cannot key it, so it
    /// refuses, naming the tree, rather than key it as spelled and miss a run holding it by another spelling.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseLinksCannotBeFollowed_IsRefused_NeverKeyedAsSpelled()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        TestLinks.DirectoryLink(temp.Combine("one"), temp.Combine("two"));
        TestLinks.DirectoryLink(temp.Combine("two"), temp.Combine("one"));
        var tree = temp.Combine("one", "tree");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(Layout(temp), Whole(tree), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.StartsWith($"The run lock keys '{tree}' by where it leads, and that cannot be told: ", refusal.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Layout(temp).LockFile), "a request the lock cannot key writes nothing");
    }

    /// <summary>
    /// Where the walk of a tree's links fails for another cause than links that lead nowhere - the disk would not give a
    /// link on the way - the lock cannot key it either, and ends in the code of a file failure the harness met (16), naming
    /// the tree, never a refusal of what was asked; nothing is written.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseWalkTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_NeverKeyedAsSpelled()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var tree = temp.Combine("tree");
        var runLock = new RunLock(new WalkFails(factory.FileSystem, tree), factory.Output, factory.Identity, factory.HostCopyRecord);

        var failure = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(Layout(temp), Whole(tree), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, $"The run lock keys '{tree}' by where it leads, and that cannot be told: {WalkFails.Why} Until it can be, a run "
                + "holding it by another spelling cannot be told from none."),
            (failure.ExitCode, failure.Message));
        Assert.False(File.Exists(Layout(temp).LockFile), "a request the lock cannot key writes nothing");
    }

    /// <summary>
    /// Every reader of the lock keys each live entry on the host asked before it weighs any, as a take of it does: a run holding
    /// a tree, then an entry naming a tree whose walk the disk would not give, ends the question of who holds the first tree
    /// (RunLock.HeldBy) in the code and words its take ends in - never answered by the holder found before that entry, so a dry
    /// run and its --apply never part over it. Red where that question keys only as far as its first holder (RunLock.HeldIn).
    /// </summary>
    [Fact]
    public async Task AnEntryWhoseTreeCannotBeKeyed_AfterTheRunHoldingTheTreeAsked_EndsTheQuestionOfWhoHoldsIt_AsItEndsTheTake()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        var token = TestContext.Current.CancellationToken;
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var plain = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);

        await using var holder = await plain.AcquireAsync(layout, Whole(tree), token);
        await using var after = await plain.AcquireAsync(layout, Whole(elsewhere), token);

        var runLock = new RunLock(new WalkFails(factory.FileSystem, elsewhere), factory.Output, factory.Identity, factory.HostCopyRecord);
        var asked = Assert.Throws<HarnessException>(() => runLock.HeldBy(layout, Whole(tree)));
        var taken = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(layout, Whole(tree), token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {WalkFails.Why} Until it can be, a run "
                + "holding it by another spelling cannot be told from none."),
            (asked.ExitCode, asked.Message));
        Assert.Equal((taken.ExitCode, taken.Message), (asked.ExitCode, asked.Message));
        Assert.Equal([tree, elsewhere], plain.Read(layout).Select(entry => entry.Tree));
    }

    /// <summary>
    /// A take of the own lock of a host's copy on this machine reads the record of the places of hosts' copies for
    /// the removals standing there alone: a sync's write holding a place there, whose tree the disk would not walk, holds
    /// nothing that take asks, so it never ends the take, which takes the copy - nor the question of who holds the copy, which
    /// reads that record (RunLock.HeldBy). Red where every live entry of that record is keyed with the files the take is kept in
    /// (RunLock.Weighing): the take then ends in the write's walk, a false refusal of every run in the copy.
    /// </summary>
    [Fact]
    public async Task ASyncsWriteInTheRecordOfPlaces_WhoseTreeCannotBeWalked_NeverEndsATakeOfACopysOwnLock()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var copy = temp.Combine("hosts", "repo");
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        await factory.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, token);
        var layout = new HarnessLayout(copy, copy);

        await using var writing = await factory.RunLock.HoldPlaceAsync(LegCopies.Whole(elsewhere, SyncService.CommandName), token);
        var runLock = new RunLock(new WalkFails(factory.FileSystem, elsewhere), factory.Output, factory.Identity, factory.HostCopyRecord);

        // Nor does any question of who holds the copy: the write holds nothing it asks.
        Assert.Null(runLock.HeldBy(layout, Whole(copy)));
        Assert.Empty(runLock.Holders(layout, [Whole(copy)]));

        var taken = await runLock.TryAcquireAsync(layout, Whole(copy), token);
        await using var held = HeldLock.Of(taken);

        // The copy is one a host keeps here, so its take reads the record, and the write stands in that record.
        Assert.True(File.Exists(layout.SyncedCopyMarkerFile));
        Assert.NotNull(factory.RunLock.PlaceHeldBy(LegCopies.Whole(elsewhere, RunLock.RemovalCommand)));
        Assert.NotNull(taken.Handle);
        Assert.Null(taken.HeldBy);
    }

    /// <summary>
    /// A sync's write holding a place on this machine in the record of the places of hosts' copies, whose tree the disk would
    /// not walk, ends the holders a dry run reads - of a local take and of a removal of a copy on an ssh host, in one question of
    /// the repository's lock - as it ends that hold's --apply: not at all. Each entry of a record is judged only against what is
    /// asked of its own host in the files it is kept in, so the write, on another host than the removal and in no file the
    /// take is kept in, is never walked. Red where every entry of a file read is keyed against every request
    /// (RunLock.Standing): the dry run then ends at the hold over a tree its --apply never reads.
    /// </summary>
    [Fact]
    public async Task ASyncsWriteOnATreeThatCannotBeWalked_EndsADryRunsHoldersAndItsApplyAlike()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var layout = Layout(temp);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;

        await using var writing = await factory.RunLock.HoldPlaceAsync(LegCopies.Whole(elsewhere, SyncService.CommandName), token);
        var runLock = new RunLock(new WalkFails(factory.FileSystem, elsewhere), factory.Output, factory.Identity, factory.HostCopyRecord);
        LockRequest[] asked = [Request(LockScope.TreeExclusive, "build"), HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/repo", RunId.New())];

        var read = new TreeHolders(runLock, factory.Slots, factory.Identity).Read(layout, [asked[0]], [asked[1]], KeptCopiesAsked.None);
        var (attempts, met) = await runLock.TryAcquireEachAsync(layout, asked, LockForce.Unoffered, token);

        foreach (var attempt in attempts)
        {
            await using var held = HeldLock.Of(attempt);
        }

        Assert.Equal((0, 0), (read.Holders.Count, read.Failed.Count));
        Assert.Equal((true, true), (attempts[0].Taken, attempts[1].Taken));
        Assert.Null(met);
    }

    /// <summary>
    /// A removal standing in the record of the places of hosts' copies, of the place of a host's copy on this machine,
    /// holds off a run's take of the copy's own lock; every question of who holds that lock - of one (RunLock.HeldBy), of many
    /// (RunLock.HeldByEach, RunLock.Holders) - names that removal as the take does, in the take's words, with that record as its
    /// way out, its tree as this system spells it where the record spells it as another system does - and the removal asking
    /// within its own hold is held by nothing. Nothing is written in the copy's own lock. Red where a question reads only the files
    /// the copy's lock is kept in, answering that nobody holds a copy no run could take (RunLock.AskingOf), and where the take, or
    /// a question, hands the removal with its tree as the record spells it (RunLock.Named).
    /// </summary>
    [Fact]
    public async Task ARemovalStandingInTheRecordOfPlaces_IsNamedByEveryQuestionOfWhoHoldsACopysOwnLock_AsItsTakeMeetsIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var copy = temp.Combine("hosts", "repo");
        await factory.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, token);
        var layout = new HarnessLayout(copy, copy);
        var removal = RunId.New();

        // The record a system the copy lies on keeps, spelling it as that system does.
        const string there = "/home/u/repo";
        var record = new PlaceRecord(temp.Combine("host-copy-locks.json"), place => place == copy ? there : place, place => place == there ? copy : place);
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord, _ => record);

        await using var removing = await runLock.HoldPlaceAsync(LegCopies.Whole(copy, RunLock.RemovalCommand) with { RunId = removal }, token);

        var taken = await runLock.TryAcquireAsync(layout, Whole(copy), token);
        var asked = Whole(copy);
        var holders = runLock.Holders(layout, [asked]);

        Assert.Null(taken.Handle);
        Assert.NotNull(taken.HeldBy);
        Assert.Equal(taken.HeldBy, runLock.HeldBy(layout, asked));
        Assert.Equal([taken.HeldBy], runLock.HeldByEach(layout, [asked]));
        Assert.Equal(
            [(copy, RunLock.RemovalCommand, removal.Value)],
            holders.Select(holding => (holding.Entry.Tree, holding.Entry.Holder.Command, holding.Entry.Holder.RunId)));
        Assert.Equal([asked], Assert.Single(holders).Of);

        // The holder itself too, handed by the take and by a question, and as an --apply's refusal names it after.
        var refused = new TreeHolders(runLock, factory.Slots, factory.Identity).Refused(layout, asked, taken).Held;

        Assert.Equal(holders[0].Entry, taken.Holder);
        Assert.Equal(holders[0].Entry, Assert.Single(runLock.AskEach([new LockAsked(layout, asked)])).Holder);
        Assert.Equal((copy, holders[0].Entry), (Assert.Single(refused.Holders).Path, refused.Holders[0].Entry));
        Assert.Null(runLock.HeldBy(layout, asked with { Within = removal }));
        Assert.Empty(runLock.Read(layout));
    }

    /// <summary>
    /// A removal standing in the record of the place of a host's copy whose run cannot be told from a reused id - recorded with
    /// no stamp - is said by every question of who holds the copy's own lock - of one, of many, and of the holders a command's
    /// --apply would meet - as the take it holds off says it: with that record as the file to remove once it has ended, never
    /// the copy's own lock, which holds nothing of it - and so does an --apply's refusal said again of the take
    /// (TreeHolders.Refused). Red where a question says such a removal with the files its entry would be kept in
    /// (RunLock.AskedWayOutOf of the bare entry, TreeHolders.Read), or the refusal said again loses the record the take met
    /// (LockAttempt.PlacedIn).
    /// </summary>
    [Fact]
    public async Task ARemovalWhoseRunCannotBeToldInTheRecordOfPlaces_IsSaidByEveryQuestion_WithThatRecordAsItsWayOut()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var copy = temp.Combine("hosts", "repo");
        await factory.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, token);
        var layout = new HarnessLayout(copy, copy);
        var placed = factory.RunLock.PlaceAsked(LegCopies.Whole(copy, RunLock.RemovalCommand));
        var record = Path.GetFullPath(factory.HostCopyRecord());

        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "[" + Entry(Environment.MachineName, Environment.ProcessId, processStamp: null)
            .Replace("\"tree\": \"/repo\"", "\"tree\": " + System.Text.Json.JsonSerializer.Serialize(placed.Request.Tree), StringComparison.Ordinal)
            .Replace("\"command\": \"test\"", "\"command\": \"" + RunLock.RemovalCommand + "\"", StringComparison.Ordinal) + "]");

        var taken = await factory.RunLock.TryAcquireAsync(layout, Whole(copy), token);
        var asked = Whole(copy);
        var holders = new TreeHolders(factory.RunLock, factory.Slots, factory.Identity).Read(layout, [asked], [], KeptCopiesAsked.None);

        Assert.Null(taken.Handle);
        Assert.Contains($"once it has ended, '{record}' may be removed", taken.HeldBy, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFullPath(layout.LockFile), taken.HeldBy, StringComparison.Ordinal);
        Assert.Equal(taken.HeldBy, factory.RunLock.HeldBy(layout, asked));
        Assert.Equal([taken.HeldBy], factory.RunLock.HeldByEach(layout, [asked]));
        Assert.Contains($"once it has ended, '{record}' may be removed", Assert.Single(holders.Holders).Said, StringComparison.Ordinal);
        Assert.Contains(
            $"once it has ended, '{record}' may be removed",
            new TreeHolders(factory.RunLock, factory.Slots, factory.Identity).Refused(layout, asked, taken).Said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A question of who holds a leg copy kept in a host's copy on this machine reads its files in the one order every take
    /// reads them: this machine's record of the holds and places of hosts' copies, then the repository's own lock, then the
    /// copy's own - as a take of a host's copy on the repository reads the record, then that lock. Never the repository's lock
    /// with the record read inside its window, which a take holding the record and waiting on the repository's lock would wait
    /// on for ever, as that question would wait on it. Red where the question of the copy's own lock is asked inside the window
    /// of the repository's (LegCopies.Asked through RunLock.HeldBy).
    /// </summary>
    [Fact]
    public async Task AQuestionOfALegCopy_ReadsTheRecordOfHoldsBeforeTheRepositorysLock_AsEveryTakeDoes()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var layout = Layout(temp);
        var copy = temp.Combine("hosts", "repo");
        await factory.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, token);
        var record = Path.GetFullPath(factory.HostCopyRecord());
        var own = Path.GetFullPath(new HarnessLayout(copy, copy).LockFile);
        var disk = new KindsAsked(factory.FileSystem, [record, Path.GetFullPath(layout.LockFile), own]);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, factory.HostCopyRecord);
        var free = false;

        var left = LegCopies.Asked(runLock, layout, [new HostCopyFound("357e24c", copy, CopyOrigin.Made, 0)], "clean", (_, _) => free = true);

        Assert.Null(Assert.Single(left));
        Assert.True(free);
        Assert.Equal([record, Path.GetFullPath(layout.LockFile), own], disk.Asked.Distinct());

        disk.Asked.Clear();

        await using (await runLock.AcquireAsync(
            layout,
            new LockRequest { Host = "ssh pi", Tree = "/home/u/repo", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" },
            token))
        {
            Assert.Equal([record, Path.GetFullPath(layout.LockFile)], disk.Asked.Distinct());
        }
    }

    /// <summary>
    /// A clone a host's copy was made of, on a system whose files keep a record of their own - a WSL distribution's - is read
    /// with two records: this machine's record of holds and the one its place is held in. Who holds what a deletion takes and
    /// removes - a local tree and a copy on an ssh host, the tree asked first - and a take of a copy on an ssh host open them in
    /// one order: this machine's record, the place's, then the clone's own lock. Red where two records are read as they are asked
    /// (RunLock.InOrder): the question then holds the place's record and waits for the machine's, which the take holds waiting for
    /// the place's, and neither ever goes on.
    /// </summary>
    [Fact]
    public async Task TwoRecordsOfHolds_AreReadInOneOrder_ByAQuestionAndATake_WhicheverEachAsksFirst()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var clone = temp.Combine("clone");
        await factory.LocalTransport.CreateRootAsync(clone, CopyMark.Complete, token);
        var layout = new HarnessLayout(clone, clone);

        // Named to come before the machine's record by its path, which never puts it first.
        var machines = temp.Combine("records", "machine.json");
        var places = temp.Combine("records", "distribution.json");
        string[] order = [machines, places, Path.GetFullPath(layout.LockFile)];
        var disk = new KindsAsked(factory.FileSystem, order);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, () => machines, _ => new PlaceRecord(places, place => place, place => place));
        var removal = HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/repo", RunId.New());

        var read = new TreeHolders(runLock, factory.Slots, factory.Identity).Read(layout, [Whole(clone)], [removal], KeptCopiesAsked.None);

        Assert.Equal((0, 0), (read.Holders.Count, read.Failed.Count));
        Assert.Equal(order, disk.Asked.Distinct());

        disk.Asked.Clear();

        await using (await runLock.AcquireAsync(layout, removal, token))
        {
            Assert.Equal(order, disk.Asked.Distinct());
        }
    }

    /// <summary>
    /// The own locks of several copies asked in one question are opened in one order whichever is asked first, and each
    /// question is answered in the order asked. Red where they are opened as they are asked (RunLock.InOrder): two questions of
    /// the same copies, each naming them its own way round, would each hold the lock the other waits for.
    /// </summary>
    [Fact]
    public async Task TheOwnLocksOfSeveralCopies_AreReadInOneOrder_WhicheverIsAskedFirst()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var first = new HarnessLayout(temp.Combine("a"), temp.Combine("a"));
        var second = new HarnessLayout(temp.Combine("b"), temp.Combine("b"));
        string[] order = [Path.GetFullPath(first.LockFile), Path.GetFullPath(second.LockFile)];
        var disk = new KindsAsked(factory.FileSystem, order);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, factory.HostCopyRecord);
        LockAsked[] asked = [new(first, Whole(first.MainCheckoutRoot)), new(second, Whole(second.MainCheckoutRoot))];

        await using var held = await factory.RunLock.AcquireAsync(second, Whole(second.MainCheckoutRoot), token);

        foreach (var (questions, holders) in new[] { (asked, new[] { null, held.Entry }), ([asked[1], asked[0]], [held.Entry, null]) })
        {
            disk.Asked.Clear();

            Assert.Equal(holders, runLock.AskEach(questions).Select(answer => answer.Holder));
            Assert.Equal(order, disk.Asked.Distinct());
        }
    }

    /// <summary>
    /// A copy asked about through a link - as a worktree is from the main checkout, under a worktrees root that is one - and by the
    /// place it leads to, as a run inside it asks, is opened in one order beside another lock, though the two spellings stand on
    /// either side of that lock's: the order is made of the place each mutex is named by. Red where the files are ordered as they
    /// are spelt (RunLock.InOrder): each question then holds the mutex the other waits for, and neither ever goes on.
    /// </summary>
    [Fact]
    public void TheOwnLockOfACopyReachedThroughALink_IsReadInTheOneOrderOfItsPlace_HoweverItIsSpelt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var place = Directory.CreateDirectory(temp.Combine("z", "copy")).FullName;
        TestLinks.DirectoryLink(temp.Combine("a"), temp.Combine("z"));
        var linked = temp.Combine("a", "copy");
        var main = Directory.CreateDirectory(temp.Combine("m")).FullName;
        var lockOf = (string tree) => Path.GetFullPath(new HarnessLayout(tree, tree).LockFile);
        var disk = new KindsAsked(factory.FileSystem, [lockOf(main), lockOf(place), lockOf(linked)]);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, factory.HostCopyRecord);

        foreach (var copy in new[] { place, linked })
        {
            foreach (var asked in new[] { new[] { main, copy }, [copy, main] })
            {
                disk.Asked.Clear();

                Assert.All(runLock.AskEach([.. asked.Select(tree => new LockAsked(new HarnessLayout(tree, tree), Whole(tree)))]), answer => Assert.Equal(new LockHeldBy(null, null, null), answer));
                Assert.Equal([lockOf(main), lockOf(copy)], disk.Asked.Distinct());
            }
        }
    }

    /// <summary>
    /// A lock among several asked whose own directory the disk would not walk is untold by itself, in the code of the failure the
    /// harness met, and every other is answered: where its file comes among them cannot be told, nor its mutex named, so it is not
    /// opened. Red where that failure ends the question of them all (RunLock.InOrder, RunLock.ReadEach).
    /// </summary>
    [Fact]
    public async Task ALockWhosePlaceCannotBeWalked_IsUntoldByItself_TheOthersAskedWithItAnswered()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var untold = new HarnessLayout(temp.Combine("a"), temp.Combine("a"));
        var other = new HarnessLayout(temp.Combine("b"), temp.Combine("b"));
        await using var held = await factory.RunLock.AcquireAsync(other, Whole(other.MainCheckoutRoot), TestContext.Current.CancellationToken);
        var disk = new WalkFails(factory.FileSystem, Path.GetDirectoryName(Path.GetFullPath(untold.LockFile))!);
        var runLock = new RunLock(disk, factory.Output, factory.Identity, factory.HostCopyRecord);

        var answers = runLock.AskEach([new(untold, Whole(untold.MainCheckoutRoot)), new(other, Whole(other.MainCheckoutRoot))]);

        Assert.Equal(HarnessExit.FileFailed, Assert.IsType<HarnessException>(answers[0].Untold).ExitCode);
        Assert.Contains(WalkFails.Why, answers[0].Untold!.Message, StringComparison.Ordinal);
        Assert.Equal((held.Entry, null), (answers[1].Holder, answers[1].Untold));
    }

    /// <summary>A file system that says, in order, each of <paramref name="watched"/> whose kind was asked, each time it was.</summary>
    internal sealed class KindsAsked(IFileSystem inner, IReadOnlyList<string> watched) : PassThroughFileSystem(inner)
    {
        private readonly System.Threading.Lock _gate = new();

        /// <summary>Each watched path whose kind was asked, as a full path, in the order asked.</summary>
        public List<string> Asked { get; } = [];

        /// <summary>How many times the kind of <paramref name="path"/> was asked.</summary>
        public int Count(string path)
        {
            lock (_gate)
            {
                return Asked.Count(one => string.Equals(one, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            }
        }

        public override PathKind KindOf(string path)
        {
            var full = Path.GetFullPath(path);

            if (watched.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                lock (_gate)
                {
                    Asked.Add(full);
                }
            }

            return base.KindOf(path);
        }
    }

    /// <summary>A file system whose walk of the links along one path fails as a disk that would not give them does.</summary>
    internal sealed class WalkFails(IFileSystem inner, string failing) : PassThroughFileSystem(inner)
    {
        /// <summary>What the walk fails with.</summary>
        public const string Why = "The disk would not give a link on the way.";

        public override string ResolveLinks(string path) => path == failing ? throw new IOException(Why) : base.ResolveLinks(path);
    }

    /// <summary>
    /// A file system whose walk of the links along one path cannot see past the directory it lies in, as one this user may not
    /// look in: a place (<see cref="UntoldPathException"/>), never a file failure.
    /// </summary>
    internal sealed class WalkUnplaced(IFileSystem inner, string failing) : PassThroughFileSystem(inner)
    {
        /// <summary>What the place is, as the walk says it.</summary>
        public const string Why = "is a directory this process may not look in";

        public override string ResolveLinks(string path)
            => path == failing ? throw new UntoldPathException(path, System.IO.Path.GetDirectoryName(failing)!, Why) : base.ResolveLinks(path);
    }

    /// <summary>
    /// A take on one host never tells a tree on another: a live entry of a tree on this machine whose walk fails stands in
    /// the lock file, and copies on a host, taken together - forced or not - are taken all the same, the entry on this
    /// machine left as it was. Nothing on another host is in the way of what is asked; walking its tree could only end
    /// a take on a tree it never asked about, refused or failed in that tree's words.
    /// </summary>
    [Theory]
    [InlineData(LockForce.Unoffered)]
    [InlineData(LockForce.Given)]
    public async Task AnEntryOnAnotherHost_WhoseTreeCannotBeWalked_NeverTouchesATakeOfCopies(LockForce force)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = Layout(temp);
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var token = TestContext.Current.CancellationToken;

        await using var held = await new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord).AcquireAsync(layout, Whole(tree), token);

        var runLock = new RunLock(new WalkFails(factory.FileSystem, tree), factory.Output, factory.Identity, factory.HostCopyRecord);
        var first = HostCopyRemover.RemovalLock(HostId.Ssh("pi"), "/home/pi/repo.worktree-a", RunId.New());
        var (attempts, _) = await runLock.TryAcquireEachAsync(layout, [first, first with { Tree = "/home/pi/repo.worktree-b" }], force, token);

        Assert.Equal([true, true], attempts.Select(attempt => attempt.Taken));
        Assert.Equal(
            [("local", tree), ("ssh pi", "/home/pi/repo.worktree-a"), ("ssh pi", "/home/pi/repo.worktree-b")],
            runLock.Read(layout).Select(entry => (entry.Host, entry.Tree)));

        RunLockHandle.ReleaseTogether([.. attempts.Select(attempt => attempt.Handle!)]);
        Assert.Equal([("local", tree)], runLock.Read(layout).Select(entry => (entry.Host, entry.Tree)));
    }

    /// <summary>
    /// The trees a deep tree lies inside are told where they lie in it, never made: asking who holds a removal inside a
    /// host's copy two thousand levels deep, which a removal of that copy holds, allocates a few megabytes - the lock file
    /// read, its trees a hundred thousand characters each - where each part of either tree made as a text, for its index,
    /// its lookup and its rule alike, allocated hundreds.
    /// </summary>
    [Fact]
    public async Task TheTreesADeepTreeLiesInside_AreToldWhereTheyLie_NeverMade()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var deep = string.Concat(Enumerable.Range(0, 2_000).Select(at => "/" + new string('n', 46) + at.ToString("D4", CultureInfo.InvariantCulture)));

        await using var held = await runLock.AcquireAsync(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), deep, RunId.New()), TestContext.Current.CancellationToken);
        IReadOnlyList<LockRequest> asked = [HostCopyRemover.RemovalLock(HostId.Ssh("pi"), deep + "/inner", RunId.New())];

        var before = GC.GetAllocatedBytesForCurrentThread();
        var holders = runLock.Holders(layout, asked);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(held.Entry, Assert.Single(holders).Entry);
        Assert.True(allocated < 32 * 1024 * 1024, $"allocated {allocated:N0} bytes");
    }

    /// <summary>
    /// The trees a deep tree lies inside are found in work linear in its length, however deep: asking who holds a removal
    /// inside a host's copy a removal of it holds, its index built and looked up a step for each character hashed and
    /// compared (<c>RunLock.TreeParts</c>), the steps grow as the depth does. Keyed by each tree it lies inside whole, each
    /// of those hashed in full on its way in and on its lookup, the steps grew as the length times the depth.
    /// </summary>
    [Fact]
    public async Task TheTreesADeepTreeLiesInside_AreFoundInWorkLinearInItsLength_HoweverDeep()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var token = TestContext.Current.CancellationToken;
        var asked = new Dictionary<int, (HarnessLayout Layout, IReadOnlyList<LockRequest> Requests)>();
        var held = new List<HeldLock>();

        foreach (var depth in new[] { 1, 200, 400, 600 })
        {
            var root = Directory.CreateDirectory(temp.Combine(string.Create(CultureInfo.InvariantCulture, $"d{depth:D3}"))).FullName;
            var layout = new HarnessLayout(root, root);

            // Each named apart from its first directory on: a host's copies are held in one record, whichever repository asks, so a
            // tree inside another's would be held by that one's removal.
            var deep = string.Create(CultureInfo.InvariantCulture, $"/d{depth:D3}") + string.Concat(Enumerable.Range(0, depth).Select(at => "/" + new string('n', 46) + at.ToString("D4", CultureInfo.InvariantCulture)));

            held.Add(await runLock.AcquireAsync(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), deep, RunId.New()), token));
            asked[depth] = (layout, [HostCopyRemover.RemovalLock(HostId.Ssh("pi"), deep + "/inner", RunId.New())]);
        }

        try
        {
            // Asked once before it is counted, so what a first reading of the machine does once is no step of a depth.
            Assert.Single(runLock.Holders(asked[1].Layout, asked[1].Requests));

            LinearWork.Holds(
                depth => () => Assert.Single(runLock.Holders(asked[depth].Layout, asked[depth].Requests)),
                200,
                "the trees a deep tree lies inside");
        }
        finally
        {
            RunLockHandle.ReleaseTogether([.. held.Select(one => one.Handle)]);
        }
    }

    /// <summary>
    /// A root - "/", or a drive's "C:\" - is a tree as any other to the index of what stands (RunLock.Standing): told with no
    /// separator after it, it is the part every tree on its host lies inside - on a drive, every tree of that drive - so a
    /// removal of it holds a run asking for a tree inside it, and a run holding one holds a removal asked of it, while a tree
    /// of another drive is in the way of neither; a run's hold of the root itself holds another's. Kept apart from the parts
    /// of the trees inside it, a root was met by nothing asked inside it, and two runs worked in one tree.
    /// </summary>
    [Theory]
    [InlineData("/", "/home/pi/repo", null)]
    [InlineData(@"C:\", @"C:\Users\pi\repo", @"D:\repo")]
    public async Task ARoot_IsATreeEveryTreeOnItsHostLiesInside(string root, string inside, string? apart)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var token = TestContext.Current.CancellationToken;
        var host = HostId.Ssh("pi");
        var removal = HostCopyRemover.RemovalLock(host, root, RunId.New());
        var work = new LockRequest { Host = host.ToString(), Tree = inside, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        LockRequest[] asked = apart is null ? [work] : [work, work with { Tree = apart, RunId = RunId.New() }];

        await using (var removing = await runLock.AcquireAsync(layout, removal, token))
        {
            var holds = Assert.Single(runLock.Holders(layout, asked));

            Assert.Equal(removing.Entry, holds.Entry);
            Assert.Equal([work], holds.Of);
        }

        await using (var working = await runLock.AcquireAsync(layout, work, token))
        {
            var holds = Assert.Single(runLock.Holders(layout, [removal]));

            Assert.Equal(working.Entry, holds.Entry);
            Assert.Equal([removal], holds.Of);
        }

        await using var holding = await runLock.AcquireAsync(layout, work with { Tree = root }, token);

        Assert.Equal(holding.Entry, Assert.Single(runLock.Holders(layout, [work with { Tree = root, RunId = RunId.New() }])).Entry);
    }

    /// <summary>
    /// A tree added to the index of what stands (RunLock.Standing) is hashed once for each of its parts as it is added -
    /// found or made in one look (RunLock.TreePart.Made) - so asked of another tree, which meets none of its parts, an ask's
    /// steps grow by the characters of the tree standing, once each: 1,200 more characters, 1,200 more steps. Looked up, then
    /// set, each new part was hashed twice, and the architecture's "every character hashed and compared once" was false. Each
    /// tree stands in a lock file of its own, on this machine, so it is indexed in that file alone.
    /// </summary>
    [Fact]
    public async Task ATreeAddedToTheIndex_IsHashedOnceForEachOfItsCharacters()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var token = TestContext.Current.CancellationToken;

        async Task<long> StepsOver(int depth)
        {
            // A tree of no whole path here is keyed as it is spelled, on every system alike, and walked by none.
            var tree = string.Concat(Enumerable.Range(0, depth).Select(at => "n" + at.ToString("D4", CultureInfo.InvariantCulture) + "/"));
            var root = Directory.CreateDirectory(temp.Combine(string.Create(CultureInfo.InvariantCulture, $"d{depth:D3}"))).FullName;
            var layout = new HarnessLayout(root, root);

            await using var held = await runLock.AcquireAsync(layout, Whole(tree), token);

            return DssHarness.Core.Work.Counted(() => Assert.Empty(runLock.Holders(layout, [Whole("x")])));
        }

        // Asked once before it is counted, so what a first reading of the machine does once is no step of a depth.
        await StepsOver(1);

        var shallow = await StepsOver(100);

        Assert.Equal(1_200, await StepsOver(300) - shallow);
    }

    /// <summary>
    /// A tree is told with no separator after it: a run holding a host's tree spelled with one holds off a run asking for
    /// it spelled without, and the other way round, in a POSIX spelling and a Windows one alike - asked to take it, and
    /// asked who holds it - and the holder keeps its tree as its run spelled it. Compared as spelled, both were taken, and
    /// two runs worked in one tree.
    /// </summary>
    [Theory]
    [InlineData("/home/pi/repo/", "/home/pi/repo")]
    [InlineData("/home/pi/repo", "/home/pi/repo/")]
    [InlineData(@"C:\Users\pi\repo\", @"C:\Users\pi\repo")]
    [InlineData(@"C:\Users\pi\repo", @"C:\Users\pi\repo\")]
    public async Task AHostsTreeSpelledWithASeparatorAfterIt_IsTheTreeSpelledWithout(string held, string asked)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var holding = new LockRequest { Host = "ssh pi", Tree = held, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var asking = holding with { Tree = asked, RunId = RunId.New() };

        await using var taken = await runLock.AcquireAsync(layout, holding, TestContext.Current.CancellationToken);

        var refused = await runLock.TryAcquireAsync(layout, asking, TestContext.Current.CancellationToken);

        Assert.False(refused.Taken);
        Assert.Equal(taken.Entry, refused.Holder);
        Assert.StartsWith($"'{asked}' on ssh pi is held by pid ", refused.HeldBy, StringComparison.Ordinal);
        Assert.Equal(taken.Entry, Assert.Single(runLock.Holders(layout, [asking])).Entry);
        Assert.Equal([held], runLock.Read(layout).Select(entry => entry.Tree));
    }

    /// <summary>
    /// What holds each of many requests is told from one reading in work linear in the entries standing and the requests
    /// asked: each entry standing judged by the lock's one rule (<c>Reading.InTheWay</c>, a step each) only against the
    /// requests the index of what is asked finds it could meet - on its own tree, on one it lies inside, and, for a removal,
    /// inside its own - so as many entries as requests, each in the way of one, take a step each. Judged against every
    /// request asked, the steps grew as the square of the entries. So is which run holds each of them (RunLock.HeldByEach), each
    /// a question of its own: what stands is indexed once for them all, never once for each (RunLock.Weighing).
    /// </summary>
    [Fact]
    public async Task TheHoldersOfManyRequests_AreToldInWorkLinearInTheEntriesAndTheRequests()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var token = TestContext.Current.CancellationToken;
        var asked = new Dictionary<int, (HarnessLayout Layout, IReadOnlyList<LockRequest> Requests)>();
        var held = new List<IReadOnlyList<RunLockHandle>>();

        foreach (var size in new[] { 1, 50, 100, 150 })
        {
            var root = Directory.CreateDirectory(temp.Combine(string.Create(CultureInfo.InvariantCulture, $"s{size:D3}"))).FullName;
            var layout = new HarnessLayout(root, root);
            IReadOnlyList<LockRequest> requests = [.. Enumerable.Range(0, size).Select(at => Whole(Path.Combine(root, string.Create(CultureInfo.InvariantCulture, $"t{at:D4}"))))];
            var (attempts, _) = await runLock.TryAcquireEachAsync(layout, requests, LockForce.Unoffered, token);

            Assert.All(attempts, attempt => Assert.True(attempt.Taken));
            held.Add([.. attempts.Select(attempt => attempt.Handle!)]);
            asked[size] = (layout, [.. requests.Select(request => request with { RunId = RunId.New() })]);
        }

        try
        {
            // Asked once before it is counted, so what a first reading of the machine does once is no step of a size.
            Assert.Single(runLock.Holders(asked[1].Layout, asked[1].Requests));

            LinearWork.Holds(
                size => () => Assert.Equal(size, runLock.Holders(asked[size].Layout, asked[size].Requests).Count(holding => holding.Of.Count == 1)),
                50,
                "the holders of many requests");

            LinearWork.Holds(
                size => () => Assert.Equal(size, runLock.HeldByEach(asked[size].Layout, asked[size].Requests).OfType<string>().Count()),
                50,
                "who holds each of many requests");
        }
        finally
        {
            foreach (var handles in held)
            {
                RunLockHandle.ReleaseTogether(handles);
            }
        }
    }

    /// <summary>
    /// What holds each of many copies kept in a tree that many builds hold a variant of each is told in work linear in both: a
    /// build of a tree is in the way of nothing inside it, so of the entries on a tree a request lies inside only the removals
    /// are weighed (RunLock.TreePart.Removals) - none here - and nobody is found, while a removal of that tree standing beside
    /// the builds holds every one. Red where every entry of an outer tree is weighed against each request inside it: the steps
    /// grow as the builds times the copies.
    /// </summary>
    [Fact]
    public async Task ManyCopiesAskedInsideATreeManyBuildsHold_AreToldInWorkLinearInBoth()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var token = TestContext.Current.CancellationToken;
        var asked = new Dictionary<int, (HarnessLayout Layout, IReadOnlyList<LockRequest> Requests)>();
        var held = new List<IReadOnlyList<RunLockHandle>>();

        foreach (var size in new[] { 1, 50, 100, 150 })
        {
            var root = Directory.CreateDirectory(temp.Combine(string.Create(CultureInfo.InvariantCulture, $"m{size:D3}"))).FullName;
            var layout = new HarnessLayout(root, root);
            var (attempts, _) = await runLock.TryAcquireEachAsync(
                layout,
                [.. Enumerable.Range(0, size).Select(at => Building(string.Create(CultureInfo.InvariantCulture, $"v{at:D4}")) with { Tree = root })],
                LockForce.Unoffered,
                token);

            Assert.All(attempts, attempt => Assert.True(attempt.Taken));
            held.Add([.. attempts.Select(attempt => attempt.Handle!)]);
            asked[size] = (layout, [.. Enumerable.Range(0, size).Select(at => Whole(Path.Combine(root, ".legs", string.Create(CultureInfo.InvariantCulture, $"c{at:D4}"))))]);
        }

        try
        {
            // Asked once before it is counted, so what a first reading of the machine does once is no step of a size.
            Assert.Empty(runLock.Holders(asked[1].Layout, asked[1].Requests));

            LinearWork.Holds(
                size => () => Assert.Empty(runLock.Holders(asked[size].Layout, asked[size].Requests)),
                50,
                "the holders of many copies in a tree many builds hold");
        }
        finally
        {
            foreach (var handles in held)
            {
                RunLockHandle.ReleaseTogether(handles);
            }
        }

        // A removal of the tree is what holds what lies inside it.
        var (tree, copies) = asked[50];

        await using var removing = await runLock.AcquireAsync(tree, Whole(tree.MainCheckoutRoot) with { Command = RunLock.RemovalCommand }, token);
        var holds = Assert.Single(runLock.Holders(tree, copies));

        Assert.Equal(removing.Entry, holds.Entry);
        Assert.Equal(copies, holds.Of);
    }

    /// <summary>
    /// Where a tree on this machine leads cannot be told past a place the walk could not see past, the lock lets the place
    /// through, naming the tree and that place, to end the command refused (13) by its one owner, and writes nothing: the
    /// harness could not run, which is neither a failure nor a defect, and a run holding the tree by another spelling would
    /// otherwise be missed.
    /// </summary>
    [Fact]
    public async Task ATreeUntoldPastAPlace_IsRefused_NamingThePlace_AndNothingIsWritten()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var untold = new UntoldPast(factory.FileSystem, temp.Combine("locked"));
        var runLock = new RunLock(untold, factory.Output, factory.Identity, factory.HostCopyRecord);
        var tree = temp.Combine("locked", "tree");

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => runLock.TryAcquireAsync(Layout(temp), Whole(tree), TestContext.Current.CancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal((HarnessExit.Refused, untold.Message(tree)), (KnownCauses.Refusal(raised).ExitCode, raised.Message));
        Assert.False(File.Exists(Layout(temp).LockFile), "a request the lock cannot key writes nothing");
    }

    /// <summary>
    /// A removal of a host's copy takes it with everything kept inside it: a sweep holding its key there - one more copy
    /// in the copy's <c>.m</c> - is in the way of removing that copy, on that host only, and of nothing beside it
    /// whose name only begins the same; while a sync or a build of the copy, which a sweep never holds off, still takes it.
    /// </summary>
    [Fact]
    public async Task ARemovalOfAHostsCopy_IsHeldByASweepInsideIt_OnThatHostOnly()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var copy = "/home/pi/repo--wt--o1--ag";
        var sweep = new LockRequest { Host = "ssh pi", Tree = copy + "/.m/357e24c", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "check-mutations" };

        await using var swept = await runLock.AcquireAsync(layout, sweep, TestContext.Current.CancellationToken);

        var refused = await runLock.TryAcquireAsync(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy, RunId.New()), TestContext.Current.CancellationToken);

        Assert.False(refused.Taken);
        Assert.Equal(swept.Entry, refused.Holder);
        Assert.StartsWith($"'{copy}' on ssh pi is held by pid ", refused.HeldBy, StringComparison.Ordinal);
        Assert.Contains("running 'check-mutations'", refused.HeldBy, StringComparison.Ordinal);
        Assert.NotNull(runLock.HeldBy(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy + "/", RunId.New())));

        Assert.Null(runLock.HeldBy(layout, HostCopyRemover.RemovalLock(HostId.Ssh("other"), copy, RunId.New())));
        Assert.Null(runLock.HeldBy(layout, HostCopyRemover.RemovalLock(HostId.Wsl("pi"), copy, RunId.New())));
        Assert.Null(runLock.HeldBy(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy + "-2", RunId.New())));

        await using (await runLock.AcquireAsync(
            layout,
            new LockRequest { Host = "ssh pi", Tree = copy, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" },
            TestContext.Current.CancellationToken))
        {
        }
    }

    /// <summary>
    /// An entry keeps the tree as its run spelled it, and is told from a request by where each leads only when the lock is
    /// read - so a copy recorded through a slot that is a link to another disk, as a build before this one records it, and
    /// a request for it spelled where it leads, meet, and the other way round; and one recorded through the slot is kept as
    /// spelled, so a build before this one, which compares trees as spelled, meets it asking as its run spelled it.
    /// </summary>
    [Fact]
    public async Task AnEntryKeepsItsRunsSpelling_AndMeetsARequestSpelledEitherWay_ThroughASlotThatIsALink()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var disk = Directory.CreateDirectory(temp.Combine("disk", "legs")).FullName;
        var spelled = Path.Combine(tree, ".legs", "357e24c");
        var reached = Path.Combine(disk, "357e24c");

        await using (await runLock.AcquireAsync(layout, Whole(spelled), TestContext.Current.CancellationToken))
        {
            TestLinks.DirectoryLink(Path.Combine(tree, ".legs"), disk);
            Directory.CreateDirectory(reached);

            Assert.Equal(spelled, Assert.Single(runLock.Read(layout)).Tree);
            Assert.False((await runLock.TryAcquireAsync(layout, Whole(reached), TestContext.Current.CancellationToken)).Taken);
            Assert.NotNull(runLock.HeldBy(layout, Whole(reached)));
        }

        await using (await runLock.AcquireAsync(layout, Whole(reached), TestContext.Current.CancellationToken))
        {
            Assert.False((await runLock.TryAcquireAsync(layout, Whole(spelled), TestContext.Current.CancellationToken)).Taken);
            Assert.NotNull(runLock.HeldBy(layout, Whole(spelled)));
        }

        await using (var throughTheSlot = await runLock.AcquireAsync(layout, Whole(spelled), TestContext.Current.CancellationToken))
        {
            Assert.Equal(spelled, throughTheSlot.Entry.Tree);
            Assert.Equal(spelled, Assert.Single(runLock.Read(layout)).Tree);
        }
    }

    /// <summary>
    /// A removal's entry - a host's copy taken whole by its removal - holds off whatever is asked inside the copy while it
    /// stands, as a removal asked is held off by whatever is held inside it: a sweep cannot take its key in the copy's
    /// <c>.m</c>, and is named the removal; on that host only, and nothing beside the copy whose name only begins
    /// the same; and a copy taken whole by anything but a removal - a sync - holds off nothing kept inside it.
    /// </summary>
    [Fact]
    public async Task ARemovalsEntry_HoldsOffWhateverIsAskedInsideItsTree_OnThatHostOnly()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var layout = Layout(temp);
        var copy = "/home/pi/repo" + HostCopies.WorktreeSuffix + "o1--ag";
        var sweep = new LockRequest { Host = "ssh pi", Tree = copy + "/.m/357e24c", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "check-mutations" };

        await using (var removing = await runLock.AcquireAsync(layout, HostCopyRemover.RemovalLock(HostId.Ssh("pi"), copy, RunId.New()), TestContext.Current.CancellationToken))
        {
            var refused = await runLock.TryAcquireAsync(layout, sweep, TestContext.Current.CancellationToken);

            Assert.False(refused.Taken);
            Assert.Equal(removing.Entry, refused.Holder);
            Assert.StartsWith($"'{sweep.Tree}' on ssh pi is held by pid ", refused.HeldBy, StringComparison.Ordinal);
            Assert.Contains($"running '{WorktreeService.DeleteCommand}'", refused.HeldBy, StringComparison.Ordinal);
            Assert.NotNull(runLock.HeldBy(layout, sweep));
            Assert.Equal(removing.Entry, Assert.Single(runLock.Holders(layout, [sweep])).Entry);

            await using (await runLock.AcquireAsync(layout, sweep with { Host = "ssh other" }, TestContext.Current.CancellationToken))
            await using (await runLock.AcquireAsync(layout, sweep with { Tree = copy + "-2/.m/357e24c" }, TestContext.Current.CancellationToken))
            {
            }
        }

        await using (await runLock.AcquireAsync(
            layout,
            new LockRequest { Host = "ssh pi", Tree = copy, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" },
            TestContext.Current.CancellationToken))
        await using (await runLock.AcquireAsync(layout, sweep, TestContext.Current.CancellationToken))
        {
        }
    }

    /// <summary>A leg's copy on this machine, taken whole.</summary>
    private static LockRequest Whole(string copy) => new()
    {
        Host = "local",
        Tree = copy,
        Scope = LockScope.TreeExclusive,
        RunId = RunId.New(),
        Command = "test",
    };

    /// <summary>
    /// A run lock being written leaves nothing git lists: a status asked while each write of it is under way, as one is that
    /// makes an agent beside a run, names no file. Red where the write's temporary is made beside the lock, which git
    /// ignores by its name alone.
    /// </summary>
    [Fact]
    public async Task TheLockBeingWritten_IsNoFileGitLists()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        await factory.InitializeHarnessAsync(temp.Path, token);
        await factory.CommitAllAsync(temp.Path, "files", token);
        var layout = Layout(temp);
        var listed = new List<string>();
        var writes = 0;
        var files = new LookedAtAsWritten(factory.FileSystem, layout.LockFile, () =>
        {
            writes++;
            listed.AddRange(factory.GitClient.GetStatusAsync(temp.Path, token).GetAwaiter().GetResult().Select(entry => entry.Path.Text));
        });
        var runLock = new RunLock(files, factory.Output, factory.Identity, factory.HostCopyRecord);

        await using (await runLock.AcquireAsync(layout, Building("x86_64-gcc-debug"), token))
        {
        }

        Assert.True(writes > 0, "the lock was never written");
        Assert.Empty(listed);
    }

    /// <summary>
    /// No file of a tree's harness directory itself that the file system writes whole by its path is listed by git while it
    /// is written: its temporary lies in the sync pieces directory, whatever name git ignores or tracks. Red
    /// where it is made beside the file. Nor is one of any other file of the tree, its temporary beside it, whether it is written by its
    /// path or in its directory held open, as a fold writes each file it brings: init's block ignores the name itself. Red
    /// without that rule.
    /// </summary>
    [Theory]
    [InlineData(HarnessLayout.DirectoryName + "/" + HarnessLayout.LockFileName, false)]
    [InlineData(HarnessLayout.DirectoryName + "/" + HarnessLayout.SyncedCopyMarkerName, false)]
    [InlineData(HarnessLayout.DirectoryName + "/config.json", false)]
    [InlineData(".gitignore", false)]
    [InlineData(".plans/_deferred-anchor-registry.md", false)]
    [InlineData("src/new/its.txt", false)]
    [InlineData("src/new/its.txt", true)]
    [InlineData("src/brought.txt", true)]
    public async Task AFileBeingWritten_IsNoFileGitLists(string name, bool asAFold)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        await factory.InitializeHarnessAsync(temp.Path, token);
        temp.WriteFile("src/new/its.txt", "its\n");
        await factory.CommitAllAsync(temp.Path, "files", token);
        var file = temp.Combine(name.Split('/'));
        var held = File.Exists(file) ? await File.ReadAllBytesAsync(file, token) : "{}\n"u8.ToArray();

        if (BesideRecord.InSyncPieces(file))
        {
            BesideRecord.MakeDirectoryOf(factory.FileSystem, file);
        }

        IReadOnlyList<string>? listed = null;

        void Write(Stream stream)
        {
            stream.Write(held);
            listed = [.. factory.GitClient.GetStatusAsync(temp.Path, token).GetAwaiter().GetResult().Select(entry => entry.Path.Text)];
        }

        if (asAFold)
        {
            UnfollowedFiles.Written(factory.FileSystem, temp.Path, file, Write, mode: null, over: HeldBaseline.AsFound);
        }
        else
        {
            factory.FileSystem.WriteAtomic(file, Write, token);
        }

        Assert.Empty(listed!);
        Assert.Equal(held, await File.ReadAllBytesAsync(file, token));
        Assert.DoesNotContain(Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories), made => made.Contains(".tmp-", StringComparison.Ordinal));
    }

    /// <summary>
    /// A sync pieces directory that is a link takes no temporary: it may lead to another volume, which no rename crosses, so a file of the
    /// harness directory is written from beside it, as where no such directory stands, and what the link leads to is left as it was. Red
    /// where the temporary is made through the link.
    /// </summary>
    [Fact]
    public void ALinkedSyncPiecesDirectory_TakesNoTemporary()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var harness = temp.Combine(HarnessLayout.DirectoryName);
        var file = Path.Combine(harness, "config.json");
        _ = Directory.CreateDirectory(harness);
        TestLinks.DirectoryLink(Path.Combine(harness, HarnessLayout.SyncPiecesDirectoryName), elsewhere.Path);
        string[] beside = [];
        string[] through = [];

        files.WriteAtomic(
            file,
            stream =>
            {
                stream.Write("{}\n"u8);
                beside = Directory.GetFiles(harness);
                through = Directory.GetFileSystemEntries(elsewhere.Path);
            },
            TestContext.Current.CancellationToken);

        Assert.StartsWith(file + ".tmp-", Assert.Single(beside), StringComparison.Ordinal);
        Assert.Empty(through);
        Assert.Equal([file], Directory.GetFiles(harness));
        Assert.Equal("{}\n", File.ReadAllText(file));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere.Path));
    }

    /// <summary>Calls <paramref name="look"/> while each whole write of <paramref name="file"/> is under way, its temporary made and not yet in place.</summary>
    private sealed class LookedAtAsWritten(IFileSystem inner, string file, Action look) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(
                path,
                stream =>
                {
                    write(stream);

                    if (path == file)
                    {
                        look();
                    }
                },
                cancellationToken);
    }

    private static LockRequest Building(string variant) => new()
    {
        Host = "local",
        Tree = "/repo",
        Variant = variant,
        Scope = LockScope.TreeShared,
        RunId = RunId.New(),
        Command = "clean",
    };

    /// <summary>
    /// A host's copy is one lock whichever repository asks: two separate clones - each its own main checkout, with a lock
    /// file of its own - naming one copy on one host meet each other's hold there, kept in this machine's record of the
    /// holds on hosts' copies, and written in the asking repository's own lock file as well, and a tree on this machine is
    /// still held in its own repository's lock file.
    /// </summary>
    [Fact]
    public async Task AHostsCopy_IsOneLock_WhicheverRepositoryAsks()
    {
        using var main = new TempDirectory();
        using var clone = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var machine = Path.Combine(state.Path, "host-copy-locks.json");
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => machine);
        var copy = Request(LockScope.TreeExclusive, "sync") with { Host = "ssh pi", Tree = "~/src/app" };

        await using var held = await runLock.AcquireAsync(Layout(main), copy, TestContext.Current.CancellationToken);
        await using var here = await runLock.AcquireAsync(Layout(main), Request(LockScope.TreeExclusive, "build"), TestContext.Current.CancellationToken);

        var other = await runLock.TryAcquireAsync(Layout(clone), copy with { RunId = RunId.New(), Command = "build" }, TestContext.Current.CancellationToken);
        await using var cloneHere = HeldLock.Of(await runLock.TryAcquireAsync(Layout(clone), Request(LockScope.TreeExclusive, "build"), TestContext.Current.CancellationToken));

        Assert.Null(other.Handle);
        Assert.NotNull(cloneHere);
        Assert.True(File.Exists(machine));

        // Written as well where a build before this one looks for it, so a run of that build never takes the copy.
        Assert.Contains("ssh pi", File.ReadAllText(Layout(main).LockFile), StringComparison.Ordinal);

        // Read from wherever each is kept, the repository's own entries and the copies' alike.
        Assert.Equal(
            [("ssh pi", "~/src/app"), ("local", "/repo")],
            runLock.Read(Layout(main)).Select(entry => (entry.Host, entry.Tree)).OrderBy(entry => entry.Host == "local"));
    }

    /// <summary>
    /// The holds on the places of the copies hosts keep on this machine are kept in the record of the holds on hosts' copies
    /// the lock is given - the very file production keeps them in, which every process of this user reads - and no lock is
    /// made without that record. Red where a lock built without one is made and keeps them in a file of its process's own,
    /// which no other process reads, so a deletion and a sync's write in two processes would each go on.
    /// </summary>
    [Fact]
    public async Task APlacesHold_IsKeptInTheRecordTheLockIsGiven_AndNoLockIsMadeWithoutOne()
    {
        using var state = new TempDirectory();
        using var copy = new TempDirectory();
        var factory = new HarnessFactory();
        var record = state.Combine(RunLock.HostCopiesPrefix + ".json");
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => record);

        await using (await runLock.HoldPlaceAsync(LegCopies.Whole(copy.Path, SyncService.CommandName), TestContext.Current.CancellationToken))
        {
            // Another lock given the same record - another process's - meets the hold there.
            var said = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => record).PlaceHeldBy(LegCopies.Whole(copy.Path, RunLock.RemovalCommand));

            Assert.True(File.Exists(record));
            Assert.NotNull(said);
            Assert.Contains($"running '{SyncService.CommandName}'", said, StringComparison.Ordinal);
        }

        var refused = Assert.Throws<ArgumentNullException>(() => new RunLock(factory.FileSystem, factory.Output, factory.Identity, null!));

        Assert.Equal("hostCopies", refused.ParamName);
    }

    private static HarnessLayout Layout(TempDirectory temp) => new(temp.Path, temp.Path);

    private static LockRequest Request(LockScope scope, string command) => new()
    {
        Host = "local",
        Tree = "/repo",
        Scope = scope,
        RunId = RunId.New(),
        Command = command,
    };

    /// <summary>A lock file holding one entry, written as another run would have left it.</summary>
    private static void Write(
        HarnessLayout layout,
        string entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(layout.LockFile, "[" + entry + "]");
    }

    /// <summary>
    /// One entry exactly as a build before the process stamp wrote it - a shape older than 0.7.2: a wall-clock start time under
    /// its old name, and no stamp at all.
    /// </summary>
    private static string LegacyEntry(string machine, int processId)
    {
        var stamp = DateTimeOffset.UtcNow.AddHours(-1).ToString("O", CultureInfo.InvariantCulture);
        var id = processId.ToString(CultureInfo.InvariantCulture);

        return "{ \"host\": \"local\", \"tree\": \"/repo\", \"scope\": \"TreeExclusive\", "
            + "\"holder\": { \"machine\": \"" + machine + "\", \"processId\": " + id + ", "
            + "\"processStartedUtc\": \"" + stamp + "\", \"runId\": \"20250101-120000-deadbeef\", "
            + "\"takenUtc\": \"" + stamp + "\", \"command\": \"test\" } }";
    }

    private static string Entry(
        string machine,
        int processId,
        string? processStamp,
        string? variant = null,
        string scope = "TreeExclusive",
        string tree = "/repo")
    {
        var taken = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var id = processId.ToString(CultureInfo.InvariantCulture);
        var variantField = variant is null ? string.Empty : $"\"variant\": \"{variant}\",";
        var stampField = processStamp is null ? string.Empty : "\"processStamp\": \"" + processStamp + "\", ";

        return "{ \"host\": \"local\", \"tree\": \"" + tree + "\", " + variantField + " \"scope\": \"" + scope + "\", "
            + "\"holder\": { \"machine\": \"" + machine + "\", \"processId\": " + id + ", "
            + stampField + "\"runId\": \"20250101-120000-deadbeef\", "
            + "\"takenUtc\": \"" + taken + "\", \"command\": \"test\" } }";
    }
}

/// <summary>
/// Takes a lock, or refuses naming its holder: how these tests ask for one, where a held lock is the
/// refusal a test is about.
/// </summary>
internal static class RunLockTaking
{
    public static Task<HeldLock> AcquireAsync(
        this RunLock runLock,
        HarnessLayout layout,
        LockRequest request,
        CancellationToken cancellationToken = default)
        => runLock.AcquireAsync(layout, request, LockForce.Unoffered, cancellationToken);

    /// <summary>Takes a lock as a command whose <c>--force-lock</c> comes to <paramref name="force"/> takes it, or refuses naming its holder.</summary>
    public static async Task<HeldLock> AcquireAsync(
        this RunLock runLock,
        HarnessLayout layout,
        LockRequest request,
        LockForce force,
        CancellationToken cancellationToken = default)
    {
        var attempt = await runLock.TryAcquireAsync(layout, request, force, cancellationToken);

        return attempt.Handle is { } handle ? new HeldLock(handle) : throw new HarnessException(HarnessExit.Refused, attempt.HeldBy!);
    }

    /// <summary>Holds the place of a host's copy on this machine as <paramref name="request"/> asks (<see cref="RunLock.TryHoldPlaceAsync"/>), or refuses naming its holder.</summary>
    public static async Task<HeldLock> HoldPlaceAsync(this RunLock runLock, LockRequest request, CancellationToken cancellationToken = default)
    {
        var attempt = await runLock.TryHoldPlaceAsync(request, static said => said, cancellationToken);

        return attempt.Asked.Handle is { } handle ? new HeldLock(handle) : throw new HarnessException(HarnessExit.Refused, attempt.Asked.HeldBy!);
    }
}
