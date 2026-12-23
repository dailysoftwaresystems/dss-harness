using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A list every process on the machine decides by - the run lock, the heavy legs admitted onto a machine - read, decided
/// on and written back as one step, what is said of it said once it is let go, and an entry this process gave back never
/// counted by it again, whether or not the file could be changed just then.
/// </summary>
public sealed class MachineWideListTests
{
    /// <summary>
    /// What a change has to say is said once the file is let go: said while it was held, a console with text selected in
    /// its window would hold every other process's change of the file until it was refused.
    /// </summary>
    [Fact]
    public void WhatAChangeSays_IsSaidOnceTheFileIsLetGo()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("list.json");
        bool? freeWhenSaid = null;

        MachineWideFile.Update(TestFiles.Here, path, TimeSpan.FromSeconds(5), afterwards =>
        {
            afterwards(() =>
            {
                // A thread of its own, never this one: a machine-wide section is the thread's that took it, taken again
                // freely - so only another thread's take tells a file let go from one still held.
                var other = TestThread.Start(() => freeWhenSaid = MachineWideFile.Update(TestFiles.Here, path, TimeSpan.FromMilliseconds(100), () => true));
                Assert.True(other.Join(TimeSpan.FromMinutes(1)), "the other thread's update never ended");
            });
            Assert.Null(freeWhenSaid);
            return 0;
        },
        giveBack: null);

        Assert.True(freeWhenSaid);
    }

    /// <summary>A change that failed says nothing of itself: what it would have said was never done.</summary>
    [Fact]
    public void AChangeThatFailed_SaysNothing()
    {
        using var temp = new TempDirectory();
        var said = false;

        Assert.Throws<InvalidOperationException>(() => MachineWideFile.Update<int>(
            TestFiles.Here,
            temp.Combine("list.json"),
            TimeSpan.FromSeconds(5),
            afterwards =>
            {
                afterwards(() => said = true);
                throw new InvalidOperationException("the change failed");
            },
            giveBack: _ => said = true));

        Assert.False(said);
    }

    /// <summary>
    /// A line of a change that cannot be said never leaves what the change took with a caller never told it: every other
    /// line is still said, what it took is given back by its answer, and the first line's failure is raised once it is, each
    /// failure after it - another line's, the giving back's - kept beside it (MachineWideFile.Update). Red where the first
    /// failure is raised as it is met: the lines after it unsaid, and the change's answer lost with what it took.
    /// </summary>
    [Fact]
    public void ALineThatCannotBeSaid_IsRaisedOnceEveryOtherIsSaid_AndWhatTheChangeTookIsGivenBack()
    {
        using var temp = new TempDirectory();
        var first = new IOException("the first line could not be said");
        var last = new IOException("the last line could not be said");
        var stuck = new IOException("it could not be given back");
        var done = new List<string>();

        var raised = Assert.ThrowsAny<Exception>(() => MachineWideFile.Update(
            TestFiles.Here,
            temp.Combine("list.json"),
            TimeSpan.FromSeconds(5),
            afterwards =>
            {
                afterwards(() => throw first);
                afterwards(() => done.Add("the middle line said"));
                afterwards(() => throw last);
                return "the turn";
            },
            giveBack: answer =>
            {
                done.Add($"{answer} given back");
                throw stuck;
            }));

        Assert.Equal(["the middle line said", "the turn given back"], done);

        var kept = KnownCauses.KeptBeside(raised);

        Assert.Same(stuck, kept?.Met);
        Assert.Equal(new KnownCauses.EndBeside(first, last), KnownCauses.KeptBeside(kept!.End));
    }

    /// <summary>
    /// A line that cannot be said of a change that took nothing is raised as it came, and where every line is said nothing is
    /// given back: the change stands with the caller its answer goes to. Red where a change all of whose lines were said is
    /// given back.
    /// </summary>
    [Fact]
    public void ALineThatCannotBeSaidOfAChangeThatTookNothing_IsRaisedAsItCame_AndAChangeSaidWholeIsNeverGivenBack()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("list.json");
        var unsaid = new IOException("the line could not be said");
        var givenBack = false;

        Assert.Same(unsaid, Assert.Throws<IOException>(() => MachineWideFile.Update(
            TestFiles.Here,
            path,
            TimeSpan.FromSeconds(5),
            afterwards =>
            {
                afterwards(() => throw unsaid);
                return 0;
            },
            giveBack: null)));
        Assert.Equal("taken", MachineWideFile.Update(
            TestFiles.Here,
            path,
            TimeSpan.FromSeconds(5),
            afterwards =>
            {
                afterwards(() => { });
                return "taken";
            },
            giveBack: _ => givenBack = true));
        Assert.False(givenBack);
    }

    /// <summary>
    /// An entry given back while the file could not be written - a full disk - leaves this process's reading at once,
    /// and the file with the next change this process writes: one kept instead would stand in front of this process's
    /// own later entries for as long as it runs.
    /// </summary>
    [Fact]
    public void AnEntryGivenBackUnwritten_LeavesThisProcessesReading_AndTheFileWithItsNextChange()
    {
        using var temp = new TempDirectory();
        var disk = new FullDiskFileSystem(new HarnessFactory().FileSystem);
        var list = new MachineWideList<string>(disk, temp.Combine("list.json"), "The test's list", "Until it can be, the test cannot go on.", "Remove it.");
        HarnessException? couldNot = null;

        list.Update(_ => ((IReadOnlyList<string>?)["first", "kept"], 0));
        disk.Full = true;
        list.GiveBack(entry => entry == "first", ex => couldNot = ex);
        disk.Full = false;

        Assert.Contains("could not be written: There is not enough space on the disk", couldNot?.Message, StringComparison.Ordinal);
        Assert.Equal(["first", "kept"], list.Read());
        Assert.Equal(["kept"], list.Update(standing => ((IReadOnlyList<string>?)null, standing)));

        list.Update(standing => ((IReadOnlyList<string>?)[.. standing, "later"], 0));

        Assert.Equal(["kept", "later"], list.Read());
    }

    /// <summary>
    /// A lock whose entry leaves out a member it needs - written by hand, or by something else - is refused, never read
    /// in as a holder of no machine that no run could take; one that leaves out only its stamp, which the platform may not say,
    /// still reads.
    /// </summary>
    [Fact]
    public void AnEntryLeavingOutAMemberItNeeds_IsRefused_AndOneLeavingOutItsStampStillReads()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);

        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(
            layout.LockFile,
            """[{ "host": "local", "tree": "/repo", "scope": "TreeExclusive", "holder": { "processId": 7, "runId": "r", "takenUtc": "2026-09-30T16:29:42+00:00", "command": "test" } }]""");

        var refusal = Assert.Throws<HarnessException>(() => runLock.Read(layout));

        Assert.Contains("is not readable as JSON", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("machine", refusal.Message, StringComparison.Ordinal);

        File.WriteAllText(
            layout.LockFile,
            """[{ "host": "local", "tree": "/repo", "scope": "TreeExclusive", "holder": { "machine": "box", "processId": 7, "runId": "r", "takenUtc": "2026-09-30T16:29:42+00:00", "command": "test" } }]""");

        var entry = Assert.Single(runLock.Read(layout));

        Assert.Null(entry.Holder.ProcessStamp);
        Assert.Null(entry.Variant);
    }

    /// <summary>A file holding null holds no list, and is refused as one that is not this build's JSON, never read as empty.</summary>
    [Fact]
    public void AFileHoldingNull_IsRefused_NeverReadAsEmpty()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("list.json");
        File.WriteAllText(path, "null");
        var list = new MachineWideList<string>(new HarnessFactory().FileSystem, path, "The test's list", "Until it can be, the test cannot go on.", "Remove it.");

        var refusal = Assert.Throws<HarnessException>(() => list.Read());

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal($"The test's list '{path}' is not readable as JSON: it holds null. Remove it.", refusal.Message);
    }
}
