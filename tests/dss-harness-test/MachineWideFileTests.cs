using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// A file of state read without stopping the command: what it holds, nothing where no file is there, or why it could
/// not be read - by the same rules, and from the same failure, as the read that refuses.
/// </summary>
public sealed class MachineWideFileTests
{
    /// <summary>
    /// The mutex a file every run decides by is changed under, that the system will not open the same way twice, ends every
    /// run alike (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>) in the code of a file failure the harness met, the work
    /// never run: the file's own update asks the open so (<c>MachineWideMutex.HoldAsync</c>'s <c>everyRunDecidesBy</c>), so the
    /// run ends on it once (<see cref="KnownCauses.RefusalOfTheRun"/>), never each leg failed by it as one command's file
    /// failure. Red where the update asks the open as any other lock's.
    /// </summary>
    [Fact]
    public async Task AFilesMutexTheSystemWillNotOpen_EndsEveryRunAlike_TheWorkNeverRun()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lock.json");
        var clock = new TimerClock();
        var worked = false;

        // The open's tries alone wait on the test's clock; the wait for another process's change is told on the system's,
        // which never comes to its first word here.
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => ClockDrive.UntilEndedAsync(
            clock,
            Task.Run(() => MachineWideFile.Update(
                TestFiles.Here,
                path,
                MachineWideFile.Window,
                _ => worked = true,
                giveBack: null,
                claim: null,
                beside: null,
                _ => { },
                TimeProvider.System,
                new MutexOpener(_ => throw new IOException("No space left on device."), clock),
                TestContext.Current.CancellationToken)),
            Waits.SaidEvery,
            mostSteps: 10,
            TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, true, false), (refusal.ExitCode, refusal.EndsEveryRun, worked));
        Assert.Same(refusal, KnownCauses.RefusalOfTheRun(refusal));
    }

    /// <summary>
    /// A file every run decides by that another program holds as it is read - a scanner's look at an owner file, at the run
    /// lock - refuses no run: it is read once it is let go. A stop of the work ends the wait, and the hold is then why it could
    /// not be read, in the code of a file failure. Red where the first refusal is the answer.
    /// </summary>
    [Fact]
    public void AFileAnotherProgramHolds_IsReadOnceItIsLetGo()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("kept.json", "[1, 2]");
        var files = new HeldReads(TestFiles.Here, path) { Refusals = 2 };

        Assert.Equal([1, 2], MachineWideFile.Read<List<int>>(files, path, ex => ex.Message, "Remove it."));
        Assert.Equal(0, files.Refusals);

        files.Refusals = int.MaxValue;

        using (Core.FileSystem.FileHolds.StoppedBy(new CancellationToken(canceled: true)))
        {
            var unread = Assert.Throws<HarnessException>(() => MachineWideFile.Read<List<int>>(files, path, ex => ex.Message, "Remove it."));
            Assert.Equal((HarnessExit.FileFailed, HeldReads.Why + "."), (unread.ExitCode, unread.Message));
        }
    }

    /// <summary>
    /// A line told while a file is changed is said once the outermost change has let its file go, in the order told, whether that change
    /// stands or fails, and at once where none is held. Red where it is said inside: a reader that stopped would hold the file.
    /// </summary>
    [Fact]
    public void ALineToldAfterwards_WaitsForTheOutermostChange_WhetherItStandsOrFails()
    {
        using var temp = new TempDirectory();
        var (outer, inner) = (temp.Combine("outer.json"), temp.Combine("inner.json"));
        var said = new List<string>();
        void Tell(string line) => MachineWideFile.Afterwards(() => said.Add($"{line}, held elsewhere: {!FreeForAnother(outer)}"));

        Tell("none held");

        MachineWideFile.Update(TestFiles.Here, outer, MachineWideFile.Window, () =>
        {
            Tell("outer");
            return MachineWideFile.Update(TestFiles.Here, inner, MachineWideFile.Window, () =>
            {
                Tell("inner");
                Assert.Single(said);
                return 0;
            });
        });

        _ = Assert.Throws<InvalidOperationException>(() => MachineWideFile.Update<int>(TestFiles.Here, outer, MachineWideFile.Window, () =>
        {
            Tell("failed");
            throw new InvalidOperationException("the work failed");
        }));

        Assert.Equal(["none held, held elsewhere: False", "outer, held elsewhere: False", "inner, held elsewhere: False", "failed, held elsewhere: False"], said);

        // Another thread's change goes through while the line is said, so the file is let go by then.
        static bool FreeForAnother(string path)
            => Task.Run(() => MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, () => true)).WaitAsync(TestBound.Hang).GetAwaiter().GetResult();
    }

    /// <summary>
    /// The lines an update gives to say once the file is let go are each said in turn whatever came before, and what could
    /// not be said is raised together once, in one step - every line's failure kept, the first first - in work linear in how
    /// many lines there are, never each raised again beside all before it (MachineWideFile.Update, EachPart.Met). Red where
    /// what could not be said is gathered a line at a time.
    /// </summary>
    [Fact]
    public void TheLinesAnUpdateSaysAfterwards_ThatCannotBeSaid_AreRaisedTogetherOnce_InWorkLinearInHowMany()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("said.json");

        LinearWork.Holds(
            size =>
            {
                var lines = Enumerable.Range(0, size).Select(index => new IOException($"line {index} could not be said")).ToList();

                return () => Assert.ThrowsAny<Exception>(() => MachineWideFile.Update(
                    TestFiles.Here,
                    path,
                    MachineWideFile.Window,
                    said =>
                    {
                        foreach (var line in lines)
                        {
                            said(() => throw line);
                        }

                        return 0;
                    },
                    giveBack: null));
            },
            100,
            "the lines said once the file is let go");

        var three = Enumerable.Range(0, 3).Select(index => new IOException($"line {index} could not be said")).ToList();
        var raised = Assert.ThrowsAny<Exception>(() => MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, said => { three.ForEach(line => said(() => throw line)); return 0; }, giveBack: null));

        Assert.Equal<Exception>(three, KnownCauses.EachKept(raised));
    }

    /// <summary>
    /// A change that fails says what the changes inside it handed it once this thread holds no change, as one that succeeds
    /// does: an inner change's line that cannot be said - a closed pipe - has what it took given back, and that give-back,
    /// itself a change of a file, is a change of its own, its line said then. Said while the outer change was still this
    /// thread's, the give-back handed its line to the very list being said, which ended in "collection was modified" in place
    /// of the failure and every line after it.
    /// </summary>
    [Fact]
    public void AnInnerChangesLineThatCannotBeSaid_AfterTheOuterChangeFails_IsGivenBackAsAChangeOfItsOwn()
    {
        using var temp = new TempDirectory();
        var failure = new IOException("There is not enough space on the disk.");
        var gaveBack = new List<string>();

        var raised = Assert.ThrowsAny<Exception>(() => MachineWideFile.Update<int>(
            TestFiles.Here,
            temp.Combine("outer.json"),
            MachineWideFile.Window,
            _ =>
            {
                MachineWideFile.Update(
                    TestFiles.Here,
                    temp.Combine("inner.json"),
                    MachineWideFile.Window,
                    say =>
                    {
                        say(() => throw new IOException("The pipe is being closed."));
                        return 7;
                    },
                    answer => MachineWideFile.Update(
                        TestFiles.Here,
                        temp.Combine("given-back.json"),
                        MachineWideFile.Window,
                        say =>
                        {
                            say(() => gaveBack.Add($"gave back {answer}"));
                            return 0;
                        },
                        null));

                throw failure;
            },
            null));

        Assert.IsNotType<InvalidOperationException>(raised);
        Assert.Equal(["gave back 7"], gaveBack);
    }

    /// <summary>No file there is nothing to read, which is an answer and no failure.</summary>
    [Fact]
    public void AFileThatIsNotThere_IsReadAsNothing_AndIsNoFailure()
    {
        using var temp = new TempDirectory();

        var read = MachineWideFile.TryRead<Kept>(new HarnessFactory().FileSystem, temp.Combine("kept.json"), out var value, out var unread);

        Assert.True(read);
        Assert.Null(value);
        Assert.Null(unread);
    }

    /// <summary>A file of the shape asked for is what it holds.</summary>
    [Fact]
    public void AFileOfTheShapeAsked_IsWhatItHolds()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("kept.json");
        File.WriteAllText(path, """{ "name": "first", "count": 3 }""");

        var read = MachineWideFile.TryRead<Kept>(new HarnessFactory().FileSystem, path, out var value, out var unread);

        Assert.True(read);
        Assert.Equal(new Kept("first", 3), value);
        Assert.Null(unread);
    }

    /// <summary>
    /// A file that is there and is not this build's JSON - no JSON at all, null, a member no type declares, a member
    /// the type needs left out - is answered with why, never thrown, and never read as absent: read as absent, whatever
    /// decides by it would write over it.
    /// </summary>
    [Theory]
    [InlineData("{ not json", "'n' is an invalid start of a property name")]
    [InlineData("null", "it holds null")]
    [InlineData("""{ "name": "first", "count": 3, "later": true }""", "later")]
    [InlineData("""{ "name": "first" }""", "count")]
    public void AFileThatIsNotThisBuildsJson_IsAnsweredWithWhy_NeverThrownAndNeverReadAsAbsent(string contents, string why)
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("kept.json");
        File.WriteAllText(path, contents);

        var read = MachineWideFile.TryRead<Kept>(new HarnessFactory().FileSystem, path, out var value, out var unread);

        Assert.False(read);
        Assert.Null(value);
        Assert.IsType<JsonException>(unread, exactMatch: false);
        Assert.Contains(why, unread.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file another process holds, or one this user may not read, is answered with what the system said, as the two
    /// kinds it raises them as.
    /// </summary>
    [Theory]
    [InlineData(false, typeof(IOException))]
    [InlineData(true, typeof(UnauthorizedAccessException))]
    public void AFileThatCannotBeLookedAt_IsAnsweredWithWhatTheSystemSaid(bool denied, Type raised)
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("kept.json");
        File.WriteAllText(path, """{ "name": "first", "count": 3 }""");

        var read = MachineWideFile.TryRead<Kept>(new Held(new HarnessFactory().FileSystem, path, denied), path, out var value, out var unread);

        Assert.False(read);
        Assert.Null(value);
        Assert.IsType(raised, unread);
        Assert.Equal(Held.Why, unread.Message);
    }

    /// <summary>
    /// A file removed between the look and the read - another process's deleting it - is nothing there to read, as where
    /// the look found none: never a file that could not be read.
    /// </summary>
    [Fact]
    public void AFileGoneBetweenTheLookAndTheRead_IsNothingThere()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("kept.json");
        File.WriteAllText(path, """{ "name": "first", "count": 3 }""");

        var read = MachineWideFile.TryRead<Kept>(new GoneAtOpen(new HarnessFactory().FileSystem, path), path, out var value, out var unread);

        Assert.True(read);
        Assert.Null(value);
        Assert.Null(unread);
        Assert.False(File.Exists(path));
    }

    /// <summary>
    /// The read that refuses is the same read: it refuses exactly what the other could not read, in its caller's words
    /// made from that failure with what to do about it after them, and gives what the other gives everywhere else.
    /// </summary>
    [Fact]
    public void TheReadThatRefuses_RefusesWhatTheOtherCouldNotRead_InItsCallersWords()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var path = temp.Combine("kept.json");

        Assert.Null(MachineWideFile.Read<Kept>(fileSystem, path, ex => "never asked", "Remove it."));

        File.WriteAllText(path, """{ "name": "first", "count": 3 }""");

        Assert.Equal(new Kept("first", 3), MachineWideFile.Read<Kept>(fileSystem, path, ex => "never asked", "Remove it."));

        File.WriteAllText(path, "null");

        var refusal = Assert.Throws<HarnessException>(() => MachineWideFile.Read<Kept>(fileSystem, path, ex => $"The kept file cannot be read: {ex.Message}.", "Remove it."));

        Assert.False(MachineWideFile.TryRead<Kept>(fileSystem, path, out _, out var unread));
        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal("The kept file cannot be read: it holds null. Remove it.", refusal.Message);
        Assert.IsType<JsonException>(refusal.InnerException);
        Assert.Equal(unread.Message, refusal.InnerException.Message);
    }

    /// <summary>
    /// A machine-wide file the disk would not give, or would not write - a run lock denied to this user, a full disk - ends
    /// in the code of a file failure the harness met (16), in its caller's words: never a refusal of what was asked (13),
    /// which a file that is not this build's JSON stays - and never told to remove it, which only one that does not read
    /// as this build's JSON is: nothing says one the disk would not give is damaged.
    /// </summary>
    [Fact]
    public void AFileTheDiskWouldNotGiveOrWrite_EndsInTheCodeOfAFileFailure_InItsCallersWords()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("kept.json");
        File.WriteAllText(path, """{ "name": "first", "count": 3 }""");

        var unread = Assert.Throws<HarnessException>(() => MachineWideFile.Read<Kept>(new Held(new HarnessFactory().FileSystem, path), path, ex => $"The kept file cannot be read: {ex.Message}", "Remove it."));
        var unwritten = Assert.Throws<HarnessException>(() => MachineWideFile.Written("The kept file", "Nothing may run until it can be.", () => throw new IOException("There is not enough space on the disk.")));

        Assert.Equal((HarnessExit.FileFailed, $"The kept file cannot be read: {Held.Why}"), (unread.ExitCode, unread.Message));
        Assert.Equal(
            (HarnessExit.FileFailed, "The kept file could not be written: There is not enough space on the disk. Nothing may run until it can be."),
            (unwritten.ExitCode, unwritten.Message));
    }

    /// <summary>
    /// An update of a file another process - here another thread - is updating waits for as long as that holder holds
    /// it, twelve seconds here, and then makes its change: no bound of the code's own refuses it, as ten seconds once did
    /// whatever the holder was doing.
    /// </summary>
    [Fact]
    public void MachineWideFile_WaitsWhileTheHolderLives()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("held.json");
        using var holding = new ManualResetEventSlim();
        using var asking = new ManualResetEventSlim();

        // Held for twelve seconds from where the update is about to ask, however late that is.
        var holder = TestThread.Start(() => MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, () =>
        {
            holding.Set();
            asking.Wait(TestBound.Hang.Span);
            Thread.Sleep(TimeSpan.FromSeconds(12));
            return 0;
        }));

        Assert.True(holding.Wait(TestBound.Hang.Span, TestContext.Current.CancellationToken), "the holder never took the file");

        var waited = System.Diagnostics.Stopwatch.StartNew();
        asking.Set();
        var changed = MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, () => true);

        Assert.True(changed);
        Assert.True(waited.Elapsed > TimeSpan.FromSeconds(10), $"the update waited {waited.Elapsed}, so the holder had let go before the old bound");
        Assert.True(holder.Join(TestBound.Hang.Span), "the holder never ended");
    }

    /// <summary>
    /// An update given a bound of its caller's own for another process's is refused there, saying so, and changes nothing.
    /// </summary>
    [Fact]
    public void AnUpdateWaitingForAnother_IsRefusedAtItsCallersBound()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("held.json");
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        var holder = TestThread.Start(() => MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, () =>
        {
            holding.Set();
            release.Wait(TestBound.Hang.Span);
            return 0;
        }));

        Assert.True(holding.Wait(TestBound.Hang.Span, TestContext.Current.CancellationToken), "the holder never took the file");

        try
        {
            var changed = false;
            var refused = Assert.Throws<HarnessException>(() => MachineWideFile.Update(TestFiles.Here, path, TimeSpan.FromMilliseconds(300), () => changed = true));

            Assert.Equal(
                (HarnessExit.Refused, $"Another {DssHarness.Core.Hosts.ToolPackage.Id} process has been updating '{path}' for 0 seconds, so nothing was changed."),
                (refused.ExitCode, refused.Message));
            Assert.False(changed);
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(TestBound.Hang.Span), "the holder never ended");
        }
    }

    /// <summary>What the test's file holds.</summary>
    /// <param name="Name">A member the file must give.</param>
    /// <param name="Count">Another.</param>
    private sealed record Kept(string Name, int Count);
}
