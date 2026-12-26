using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>What a failure of a file call is read as by the number the system gave it (<see cref="FileHolds"/>).</summary>
public sealed class FileHoldsTests
{
    /// <summary>
    /// A write there was no room for - the disk full, or this user's share of it - is told from every other failure, by the
    /// system's number alone, as it was raised and as an answer says it in words of its own; the same words without the number,
    /// a denial, and another open's hold are no want of room. Red where one of the numbers goes unread, where what carries the
    /// failure is not read through, or where any file failure is taken for one.
    /// </summary>
    [Fact]
    public void AWriteThereWasNoRoomFor_IsToldFromEveryOtherFailure()
    {
        int[] numbers = OperatingSystem.IsWindows()
            ? [unchecked((int)0x80070027), FullDisks.Number, unchecked((int)0x8007050F)]
            : [FullDisks.Number, OperatingSystem.IsMacOS() ? 69 : 122];

        Assert.All(numbers, number =>
        {
            var met = new IOException("what the system said", number);

            Assert.True(FileHolds.NoRoom(met));
            Assert.True(FileHolds.NoRoom(KnownCauses.InAFileEveryRunDecidesBy(met, why => $"The run lock could not be written: {why}")));
        });
        Assert.False(FileHolds.NoRoom(new IOException(FullDisks.Why)));
        Assert.False(FileHolds.NoRoom(HeldRefusals.Of(FullDisks.Why)));
        Assert.False(FileHolds.NoRoom(new UnauthorizedAccessException(FullDisks.Why)));
        Assert.False(FileHolds.NoRoom(new HarnessException(HarnessExit.FileFailed, FullDisks.Why)));
    }

    /// <summary>
    /// A failure is another program's hold where that is all it says: a read a hold refused, said in other words too, and two
    /// such reads together, the first told; one beside anything else, and anything else, is none. Red where one hold among
    /// other failures is taken for a wait's to look past, or where other words lose it.
    /// </summary>
    [Fact]
    public void AFailureIsAHold_WhereNothingElseIsAmongIt()
    {
        var owner = new FileHeld("owner.json", "it is in use");
        var held = new HarnessException(HarnessExit.FileFailed, "'owner.json' could not be read.") { Held = owner };
        var other = new HarnessException(HarnessExit.FileFailed, "'flow.json' could not be read.") { Held = new FileHeld("flow.json", "it is in use") };
        var denied = new HarnessException(HarnessExit.FileFailed, "'stop.json' could not be read: access is denied.");

        Assert.Same(owner, FileHeld.Among(held));
        Assert.Same(owner, FileHeld.Among(KnownCauses.InOtherWords(held, why => $"nothing was asked: {why}")));
        Assert.Same(owner, FileHeld.Among(KnownCauses.UnplacedInOtherWords(held, why => $"nothing was asked: {why}")));
        Assert.Same(owner, FileHeld.Among(KnownCauses.BesideFailure(held, other)!));
        Assert.Null(FileHeld.Among(KnownCauses.BesideFailure(held, denied)!));
        Assert.Null(FileHeld.Among(denied));
        Assert.Null(FileHeld.Among(new IOException("it is in use")));
    }

    /// <summary>
    /// Every record that says how work stands is removed once a scanner that looks at it lets go, nothing failing and nothing
    /// said to be left: a child's session at its end, a claim given up, a request to stop forgotten or taken from the store,
    /// each with the file that tells its system. Red where one is removed by a single try.
    /// </summary>
    /// <param name="record">The record.</param>
    [Theory]
    [InlineData("session")]
    [InlineData("claim")]
    [InlineData("stop")]
    [InlineData("stop.json")]
    public void ARecordAScannerHoldsForAMoment_IsRemovedOnceItLetsGo(string record)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new HeldRemovals(harness.FileSystem, _ => true);
        var run = temp.Combine("runs", "r1");
        Directory.CreateDirectory(run);

        switch (record)
        {
            case "session":
                var session = new ChildSessions(files, harness.Identity, new LeftSessions(harness.Platform, harness.ProcessTable), harness.Output, new EndedChildSessions()).For(run);
                session.Placed(Environment.ProcessId, started: null, "program", group: false);
                session.Ended();
                break;

            case "claim":
                var claims = new DirectoryClaims(files, harness.Output, harness.Identity, MutationWorkers.Claims("check-mutations"));
                var mine = RunId.New();
                Assert.True(claims.Claim(run, mine, LockForce.Unoffered).Taken);
                claims.Release(run, mine);
                break;

            case "stop":
                var stops = new RunStops(files, harness.Identity, harness.Output, new LogOwnership(files, harness.Output, harness.Identity));
                File.WriteAllText(RunStops.FileOf(run), "{}");
                stops.Forget(run, "run");
                break;

            default:
                var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "o1");
                Directory.CreateDirectory(layout.Directory);
                File.WriteAllText(layout.StopFile, "{}");
                new OrchestrationStore(files, harness.Output).RemoveStopFile(layout);
                break;
        }

        Assert.NotEmpty(files.Met);
        Assert.DoesNotContain(Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories), path => files.Met.Contains(Path.GetFileName(path)));
        Assert.Equal(string.Empty, harness.StandardError.ToString());
    }
}
