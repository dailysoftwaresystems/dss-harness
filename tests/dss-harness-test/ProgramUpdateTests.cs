using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The update sequence every program's updater shares: the change is run only under the machine-wide lock on the place
/// it writes, the change and the reading of what it left are run never stopped and waited for to their end, and what the
/// reading says is told three ways apart.
/// </summary>
public sealed class ProgramUpdateTests
{
    /// <summary>
    /// A change and the listing after it carry no bound of the code's own: each is waited for to its end, however long an
    /// install over a slow link takes, and told every five minutes while it lasts. Refused unless each carried a bound,
    /// an install of two hours was cut off part way, leaving half a program.
    /// </summary>
    [Fact]
    public async Task AChangeAndItsListing_AreWaitedForToTheirEnd_AndTold()
    {
        var clock = new TimerClock();
        var told = new List<string>();
        var runner = NSubstitute.Substitute.For<IProcessRunner>();
        var changing = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        runner.RunAsync(NSubstitute.Arg.Any<ProcessRequest>(), NSubstitute.Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ProcessRequest>().FileName == "change" ? changing.Task : Task.FromResult(ProcessResultOf("listed")));

        var update = Update(runner);
        using var held = update.TryHold(Place());

        var change = await FourMinutes.WaitedAndToldAsync(
            clock,
            update.ChangeAsync(held!, Request("change", bounded: false), Request("list", bounded: false), _ => ListedRelease.Read("1.2.3"), line => told.Add(line.Line()), clock),
            () => changing.SetResult(ProcessResultOf("changed")),
            TestContext.Current.CancellationToken);

        Assert.True(change.Ran.Succeeded);
        Assert.Equal((true, "1.2.3"), (change.Now.Readable, change.Now.Release));
        Assert.Equal(["has waited 5m00s for 'change' to change what is installed"], told);
    }
    /// <summary>
    /// What is installed since the change is told three ways apart: a listing that failed is unreadable, whatever the
    /// reader would have made of it; and one that ran is what the reader says - a release, absent, or unreadable.
    /// </summary>
    [Fact]
    public async Task WhatIsListedSince_IsUnreadableWhereTheListingFailed_AndTheReadersOtherwise()
    {
        var failed = await ChangeAsync(new RecordingRunner(Listing: new ProcessResult(1, string.Empty, "locked\n", TimeSpan.Zero, TimedOut: false)), _ => ListedRelease.Read("1.2.3"));
        var absent = await ChangeAsync(new RecordingRunner(Listing: ProcessResultOf("{}")), _ => ListedRelease.Read(null));
        var named = await ChangeAsync(
            new RecordingRunner(Listing: ProcessResultOf("{}")),
            listing => string.Equals(listing, "{}", StringComparison.Ordinal) ? ListedRelease.Read("1.2.3") : ListedRelease.Unreadable);

        Assert.Equal((false, (string?)null), (failed.Now.Readable, failed.Now.Release));
        Assert.Same(ListedRelease.Absent, absent.Now);
        Assert.Equal((true, (string?)null), (absent.Now.Readable, absent.Now.Release));
        Assert.Equal((true, "1.2.3"), (named.Now.Readable, named.Now.Release));
    }

    /// <summary>
    /// A change begun and not finished - ended by its bound, or its download not reached - exits incomplete whichever
    /// program's it is, since running it again can finish it; a change its program refused exits with its updater's own
    /// code. Each updater once answered the same timed-out change with a code of its own.
    /// </summary>
    [Theory]
    [InlineData(true, false, HarnessExit.CommandFailed, HarnessExit.Incomplete)]
    [InlineData(true, false, HarnessExit.ToolMissing, HarnessExit.Incomplete)]
    [InlineData(false, true, HarnessExit.ToolMissing, HarnessExit.Incomplete)]
    [InlineData(false, false, HarnessExit.CommandFailed, HarnessExit.CommandFailed)]
    [InlineData(false, false, HarnessExit.ToolMissing, HarnessExit.ToolMissing)]
    public void AChangeBegunAndNotFinished_ExitsIncomplete_WhicheverProgramsItIs(bool timedOut, bool unreached, int refused, int expected)
    {
        var ran = new ProcessResult(timedOut ? -1 : 1, string.Empty, "failed\n", TimeSpan.FromMinutes(1), TimedOut: timedOut);

        Assert.Equal(expected, ProgramUpdate.FailedExit(ran, unreached, refused));
    }

    /// <summary>A change that succeeded has no failure's code, and asking for one is refused rather than answered.</summary>
    [Fact]
    public void AChangeThatSucceeded_HasNoFailuresCode()
    {
        var refused = Assert.Throws<ArgumentException>(() => ProgramUpdate.FailedExit(ProcessResultOf("done"), unreached: false, HarnessExit.CommandFailed));

        Assert.Equal("A change that succeeded has no failure's code. (Parameter 'ran')", refused.Message);
    }

    /// <summary>
    /// A table read whole is answered by nothing; one read by names alone by what the update needs of it that could not be
    /// read, and why the table was read so - its own trailing full stop dropped - as the opening of a refusal's sentence.
    /// </summary>
    [Fact]
    public void ATableReadByNamesAlone_IsSaidAsWhatCouldNotBeRead_AndWhy()
    {
        Assert.Null(ProgramUpdate.Unread(new ProcessTableReading([], null), "what each process runs"));
        Assert.Equal(
            "what each process runs could not be read - the query was refused -",
            ProgramUpdate.Unread(new ProcessTableReading([], "the query was refused."), "what each process runs"));
    }

    /// <summary>
    /// The lock on a place is had by one update at a time, however the place is spelled: a second update of it finds the
    /// lock held while the first holds it, and takes it once the first has let it go. An update of another place is not
    /// held up by it - one program kept in two places is two changes that touch nothing of each other's.
    /// </summary>
    [Fact]
    public void ThePlacesLock_IsHadByOneUpdateAtATime_HoweverThePlaceIsSpelled_AndHoldsUpNoOtherPlace()
    {
        var update = Update(new RecordingRunner(Listing: ProcessResultOf("{}")));
        var place = Place();
        var first = update.TryHold(place);

        try
        {
            Assert.NotNull(first);
            Assert.Null(update.TryHold(place));
            Assert.Null(update.TryHold(Path.Combine(place, ".")));

            using var elsewhere = update.TryHold(Place());

            Assert.NotNull(elsewhere);
        }
        finally
        {
            first?.Dispose();
        }

        using var next = update.TryHold(place);

        Assert.NotNull(next);
    }

    /// <summary>
    /// A change is run only under a lock that is held: given one already let go, it is refused before anything runs, since
    /// a second update of the place could hold it by then.
    /// </summary>
    [Fact]
    public async Task AChangeUnderALockLetGo_IsRefused_AndNothingRuns()
    {
        var runner = new RecordingRunner(Listing: ProcessResultOf("{}"));
        var update = Update(runner);
        var held = update.TryHold(Place())!;

        held.Dispose();

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => update.ChangeAsync(
            held,
            Request("change", bounded: true),
            Request("list", bounded: true),
            _ => ListedRelease.Absent));

        Assert.Equal(
            ("held", "A change is run under the lock on the place it writes, and this one has been let go. (Parameter 'held')"),
            (refused.ParamName, refused.Message));
        Assert.Empty(runner.Ran);
    }

    /// <summary>
    /// A lock whose holder ended holding it - a process killed part way through its change, a thread here - is taken by
    /// the next update, which reads what that change left as it reads anything installed: never refused for good.
    /// </summary>
    [Fact]
    public void ALockWhoseHolderEndedHoldingIt_IsTakenByTheNextUpdate()
    {
        var update = Update(new RecordingRunner(Listing: ProcessResultOf("{}")));
        var place = Place();

        // Kept open here, so the mutex outlives the thread that ends holding it, as a lock outlives a killed process
        // while any other process has it open.
        using var kept = MachineWideMutex.Open(update.LockName(place), "a test's place");
        using var taken = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        var holder = TestThread.Start(() =>
        {
            kept.WaitOne();
            taken.Set();
            end.Wait();
        });

        taken.Wait(TestContext.Current.CancellationToken);

        Assert.Null(update.TryHold(place));

        end.Set();
        holder.Join();

        using var next = update.TryHold(place);

        Assert.NotNull(next);
    }

    private static ProgramUpdate Update(IProcessRunner runner) => new(runner, HostDoubles.Platform());

    /// <summary>A place no other test, and no other run of this suite, holds the lock on.</summary>
    private static string Place() => Path.Combine(TestHost.TemporaryRoot, "tools-" + Guid.NewGuid().ToString("N"));

    /// <summary>A change through <paramref name="runner"/>, under a lock of its own.</summary>
    private static async Task<ProgramChange> ChangeAsync(RecordingRunner runner, Func<string, ListedRelease> readRelease)
    {
        var update = Update(runner);
        using var held = update.TryHold(Place());

        return await update.ChangeAsync(held!, Request("change", bounded: true), Request("list", bounded: true), readRelease);
    }

    private static ProcessRequest Request(string program, bool bounded) => new()
    {
        FileName = program,
        Timeout = bounded ? TimeSpan.FromMinutes(1) : null,
    };

    private static ProcessResult ProcessResultOf(string output) => new(0, output, string.Empty, TimeSpan.Zero, TimedOut: false);

    /// <summary>A runner that answers every change with success and every listing with <paramref name="Listing"/>, recording what it ran.</summary>
    private sealed record RecordingRunner(ProcessResult Listing) : IProcessRunner
    {
        public List<string> Ran { get; } = [];

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Ran.Add(request.FileName);

            return Task.FromResult(string.Equals(request.FileName, "list", StringComparison.Ordinal) ? Listing : ProcessResultOf("changed"));
        }
    }
}
