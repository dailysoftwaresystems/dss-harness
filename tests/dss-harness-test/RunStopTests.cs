using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>
/// <c>stop-run</c>: a running build, test, run or mutation sweep stopped from another terminal - asked of its dispatcher
/// through a request beside its records, waited for, or its process ended where it stands - and the dispatcher's watch for
/// the request.
/// </summary>
public sealed class RunStopTests
{
    private const string Run = "20261022-035935-e6571255";

    /// <summary>Every member of the command's document, on every exit, in order.</summary>
    private static readonly string[] Members = ["exitCode", "summary", "run", "runDirectory", "dispatcher", "stopped", "records", "legsLeft"];

    /// <summary>What no run is named as is refused before anything is read, as a usage error, its document saying nothing stopped.</summary>
    [Fact]
    public async Task WhatNoRunIsNamedAs_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var (service, _, _) = Service(temp);

        var outcome = await service.StopAsync(temp.Path, "r1", now: false, json: true, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var root = document.RootElement;

        Assert.Equal(HarnessExit.UsageError, outcome.ExitCode);
        Assert.Equal("'r1' is no run: a run is named as the line its command began with names it, 'run 20261022-035935-e6571255'", outcome.Message);
        Assert.Equal(Members, root.EnumerateObject().Select(member => member.Name));
        Assert.Equal((JsonValueKind.Null, false, 0), (root.GetProperty("run").ValueKind, root.GetProperty("stopped").GetBoolean(), root.GetProperty("records").EnumerateObject().Count()));
    }

    /// <summary>The document the command answers with where it stops before reaching a run has every member its own document has.</summary>
    [Fact]
    public void TheStoppedDocument_HasTheMembersOfTheCommandsOwn()
    {
        using var document = JsonDocument.Parse(RunStopReports.Stopped(HarnessExit.Cancelled, "cancelled"));

        Assert.Equal(Members, document.RootElement.EnumerateObject().Select(member => member.Name));
    }

    /// <summary>
    /// A run never begun in the tree, and one that has ended - nothing holds its records - is nothing to stop, refused
    /// naming where its records are looked for; a stop left beside an ended run goes with it, and nothing is written.
    /// </summary>
    [Fact]
    public async Task ARunNeverBegunHere_OrEnded_IsNothingToStop()
    {
        using var temp = new TempDirectory();
        var (service, stops, layout) = Service(temp);

        var never = await service.StopAsync(temp.Path, Run, now: false, json: false, TestContext.Current.CancellationToken);

        Directory.CreateDirectory(layout.RunDirectory(Run));
        stops.Ask(layout.RunDirectory(Run));
        var ended = await service.StopAsync(temp.Path, Run, now: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(
            (HarnessExit.Refused, $"no run {Run} was begun in '{layout.RunsDirectory}': a run's records are kept in the tree it ran in, so stop it from there ('--directory')"),
            (never.ExitCode, never.Message));
        Assert.Equal((HarnessExit.Refused, $"run {Run} has ended: nothing holds '{layout.RunDirectory(Run)}', so there is nothing to stop"), (ended.ExitCode, ended.Message));
        Assert.False(File.Exists(RunStops.FileOf(layout.RunDirectory(Run))), "the stop left beside the ended run stayed");
    }

    /// <summary>
    /// A run whose dispatcher ended without giving its records up - killed - is nothing to stop either: its claim is
    /// released there, as the next run in its tree would release it, with any stop asked of it.
    /// </summary>
    [Fact]
    public async Task ARunWhoseDispatcherWasKilled_IsNothingToStop_AndItsClaimIsReleased()
    {
        using var temp = new TempDirectory();
        var (service, stops, layout) = Service(temp);
        var directory = layout.RunDirectory(Run);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone");
        stops.Ask(directory);

        var outcome = await service.StopAsync(temp.Path, Run, now: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.StartsWith($"run {Run}'s dispatcher (pid {int.MaxValue - 1}, run {Run}, since 2026-10-22 03:59:35Z) has ended without giving up its records", outcome.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(LogOwnership.OwnerFile(directory)));
        Assert.False(File.Exists(RunStops.FileOf(directory)));
    }

    /// <summary>
    /// The stop is asked of a live dispatcher and waited for: once it has taken the request and given its records up, the
    /// run is said stopped, exit 0, naming its records and the run's record of the stop in text and document, and the
    /// request is gone.
    /// </summary>
    [Fact]
    public async Task AStopAskedOfALiveDispatcher_IsWaitedFor_UntilItGivesItsRecordsUp()
    {
        using var temp = new TempDirectory();
        var (service, stops, layout) = Service(temp);
        var harness = new HarnessFactory();
        var directory = layout.RunDirectory(Run);
        var ownership = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);

        Assert.True((await ownership.ClaimAsync(directory, RunId.Parse(Run), cancellationToken: TestContext.Current.CancellationToken)).Taken);

        // The dispatcher: takes the request at a look of its own, then gives its records up.
        var dispatcher = Task.Run(
            async () =>
            {
                await TestWaits.UntilAsync(() => stops.Take(directory, "test") is not null, TestContext.Current.CancellationToken);

                await ownership.ReleaseAsync(directory, RunId.Parse(Run), TestContext.Current.CancellationToken);
            },
            TestContext.Current.CancellationToken);

        var outcome = await service.StopAsync(temp.Path, Run, now: false, json: true, TestContext.Current.CancellationToken);
        await dispatcher;

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var root = document.RootElement;

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith($"run {Run} stopped: its dispatcher (pid {Environment.ProcessId}, run {Run}, since ", outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(") took the stop and gave up its records", outcome.Message, StringComparison.Ordinal);
        Assert.Equal([$"logs: {directory}", $"stop: {RunStops.TakenFileOf(directory)}"], outcome.Details);
        Assert.Equal(Members, root.EnumerateObject().Select(member => member.Name));
        Assert.Equal(
            (Run, directory, outcome.Message[$"run {Run} stopped: its dispatcher (".Length..outcome.Message.IndexOf(") took the stop", StringComparison.Ordinal)]),
            (root.GetProperty("run").GetString(), root.GetProperty("runDirectory").GetString(), root.GetProperty("dispatcher").GetString()));
        Assert.True(root.GetProperty("stopped").GetBoolean());
        Assert.Equal(RunStops.TakenFileOf(directory), root.GetProperty("records").GetProperty("stop").GetString());
        Assert.False(File.Exists(RunStops.FileOf(directory)), "the request was left behind the stopped run");
        Assert.True(File.Exists(RunStops.TakenFileOf(directory)), "the run's record of the stop it took was not kept");
    }

    /// <summary>
    /// Two terminals ask the same run to stop at once: its dispatcher takes one request, and both hear that the run was
    /// stopped - the stop taken is the run's own record, never one asker's to read and remove.
    /// </summary>
    [Fact]
    public async Task TwoAskingAtOnce_BothHearTheRunStopped()
    {
        using var temp = new TempDirectory();
        var (service, stops, layout) = Service(temp);
        var harness = new HarnessFactory();
        var directory = layout.RunDirectory(Run);
        var ownership = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);

        Assert.True((await ownership.ClaimAsync(directory, RunId.Parse(Run), cancellationToken: TestContext.Current.CancellationToken)).Taken);

        var first = service.StopAsync(temp.Path, Run, now: false, json: false, TestContext.Current.CancellationToken);
        var second = service.StopAsync(temp.Path, Run, now: false, json: false, TestContext.Current.CancellationToken);

        await TestWaits.UntilAsync(() => stops.Take(directory, "test") is not null, TestContext.Current.CancellationToken);

        await ownership.ReleaseAsync(directory, RunId.Parse(Run), TestContext.Current.CancellationToken);
        var outcomes = await Task.WhenAll(first, second);

        Assert.All(outcomes, outcome => Assert.Equal(HarnessExit.Success, outcome.ExitCode));
        Assert.All(outcomes, outcome => Assert.EndsWith(") took the stop and gave up its records", outcome.Message, StringComparison.Ordinal));
        Assert.False(File.Exists(RunStops.FileOf(directory)), "a request was left behind the stopped run");
    }

    /// <summary>
    /// A run that ends on its own before its dispatcher takes the stop is never said to have been stopped: its dispatcher's
    /// end takes back the request it never took, and the command, finding it untaken, says nothing was stopped (13) -
    /// naming no request, for none stands.
    /// </summary>
    [Fact]
    public async Task ARunThatEndsBeforeItTakesTheStop_IsNotSaidStopped()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        // The dispatcher's clock never moves: it looks once, at its start, and never again.
        var dispatcherStops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), new TimerClock());
        var (service, _, layout) = Service(temp);
        var directory = layout.RunDirectory(Run);
        var ownership = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);

        Assert.True((await ownership.ClaimAsync(directory, RunId.Parse(Run), cancellationToken: TestContext.Current.CancellationToken)).Taken);
        var watch = dispatcherStops.Watch(directory, "test", TestContext.Current.CancellationToken);

        // The dispatcher ends, its work done, once the stop is asked and before it looks again.
        var dispatcher = Task.Run(
            async () =>
            {
                await TestWaits.UntilAsync(() => File.Exists(RunStops.FileOf(directory)), TestContext.Current.CancellationToken);

                await watch.EndThenAsync(() => ownership.ReleaseAsync(directory, RunId.Parse(Run), TestContext.Current.CancellationToken));
            },
            TestContext.Current.CancellationToken);

        var outcome = await service.StopAsync(temp.Path, Run, now: false, json: true, TestContext.Current.CancellationToken);
        await dispatcher;

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.StartsWith($"run {Run} ended on its own, so the stop asked of its dispatcher (pid {Environment.ProcessId}, run {Run}, since ", outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(") stopped nothing; the stop was taken back", outcome.Message, StringComparison.Ordinal);
        Assert.Equal([$"logs: {directory}"], outcome.Details);
        Assert.Empty(document.RootElement.GetProperty("records").EnumerateObject());
        Assert.False(document.RootElement.GetProperty("stopped").GetBoolean());
        Assert.False(watch.Stopping.IsCancellationRequested, "the run that ended was stopped");
        Assert.False(File.Exists(RunStops.FileOf(directory)));
    }

    /// <summary>
    /// A dispatcher that takes the stop and is still stopping - a set-up's down command, a build's last step, among what it
    /// waits for - is waited for while it lives, however long that takes, said every five minutes it lasts, and said
    /// stopped once it has given up its records. Held to sixty seconds, a dispatcher still stopping was refused as one that
    /// had not stopped in time, and the person told to end it part way through.
    /// </summary>
    [Fact]
    public async Task StopRun_WaitsWhileTheDispatcherLives()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new TimerClock();
        var claims = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, claims);
        var service = new RunStopService(HostDoubles.Loader(new HarnessConfig(), temp.Path), claims, stops, harness.Identity, harness.FileSystem, harness.RunStates(), clock, harness.Output);
        var directory = new Core.Repository.HarnessLayout(temp.Path, temp.Path).RunDirectory(Run);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, Environment.ProcessId, new ProcessIdentity(new Core.Platform.HostPlatform()).Current);
        TookTheStop(directory);

        var stopping = service.StopAsync(temp.Path, Run, now: false, json: true, TestContext.Current.CancellationToken);

        // Six minutes of a dispatcher that lives, a minute at a time: each look finds it still there, and the fifth minute
        // is said.
        for (var minute = 0; minute < 6; minute++)
        {
            await clock.WaitingAsync(2).WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        await clock.WaitingAsync(2).WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
        Assert.False(stopping.IsCompleted, "the stop was not waited for while its dispatcher lived");

        // It gives up its records, and the next look finds it gone.
        File.Delete(LogOwnership.OwnerFile(directory));
        clock.Advance(StopCadence.WatchEvery);

        var outcome = await stopping.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.EndsWith(") took the stop and gave up its records", outcome.Message, StringComparison.Ordinal);
        Assert.True(document.RootElement.GetProperty("stopped").GetBoolean());
        Assert.Contains(
            $"stop-run: has waited 5m00s for run {Run}'s dispatcher (pid {Environment.ProcessId}, run {Run}, since ",
            $"{harness.StandardOutput}{harness.StandardError}",
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A wait the caller interrupts ends cancelled (130), said as the stop stands: asked still, for the dispatcher's next
    /// look, naming the request; or taken, the run stopping, naming the run's record of it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitTheCallerInterrupts_EndsCancelled_SaidAsTheStopStands(bool tookTheStop)
    {
        using var temp = new TempDirectory();
        var clock = new TimerClock();
        var (service, _, layout) = Service(temp, clock);
        var directory = layout.RunDirectory(Run);
        using var interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, Environment.ProcessId, new ProcessIdentity(new Core.Platform.HostPlatform()).Current);

        if (tookTheStop)
        {
            TookTheStop(directory);
        }

        // Interrupted once the wait has begun, on a clock nothing moves: never before the stop was asked.
        var stopping = service.StopAsync(temp.Path, Run, now: false, json: true, interrupt.Token);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
        await interrupt.CancelAsync();
        var outcome = await stopping.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var record = tookTheStop ? RunStops.TakenFileOf(directory) : RunStops.FileOf(directory);

        Assert.Equal(
            (HarnessExit.Cancelled, tookTheStop
                ? $"waiting for run {Run} to stop was cancelled; its dispatcher took the stop and is stopping"
                : $"waiting for run {Run} to stop was cancelled; the stop stays asked, and its dispatcher takes it at its next look"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"stop: {record}"], outcome.Details);
        Assert.Equal(record, document.RootElement.GetProperty("records").GetProperty("stop").GetString());
    }

    /// <summary>
    /// --now ends no process of another machine, and never this one: each refused, nothing changed.
    /// </summary>
    [Fact]
    public async Task Now_EndsNoProcessOfAnotherMachine_NorThisOne()
    {
        using var temp = new TempDirectory();
        var (service, _, layout) = Service(temp);
        var directory = layout.RunDirectory(Run);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, Environment.ProcessId, new ProcessIdentity(new Core.Platform.HostPlatform()).Current);
        var itself = await service.StopAsync(temp.Path, Run, now: true, json: false, TestContext.Current.CancellationToken);

        Owned(directory, "another-machine", 4242, "a-stamp");
        var elsewhere = await service.StopAsync(temp.Path, Run, now: true, json: false, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, $"run {Run}'s dispatcher is this very process; --now ends another process. Nothing was changed."), (itself.ExitCode, itself.Message));
        Assert.Equal(HarnessExit.Refused, elsewhere.ExitCode);
        Assert.StartsWith($"run {Run}'s dispatcher runs on another machine (pid 4242 on another machine, run {Run}, since ", elsewhere.Message, StringComparison.Ordinal);
        Assert.EndsWith($"; --now ends only a process of this machine. stop-run {Run} without --now asks it to stop, or end it on its own machine. Nothing was changed.", elsewhere.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(LogOwnership.OwnerFile(directory)));
    }

    /// <summary>
    /// --now never ends a process it cannot tell is the dispatcher - one whose owner file holds no start to tell it by -
    /// however alive it is: refused, the process and the claim left as they were, the dispatcher named with the way out stop
    /// has - it has no <c>--force-lock</c>, so the owner file removed once that dispatcher has ended, never that option.
    /// </summary>
    [Fact]
    public async Task Now_NeverEndsAProcessItCannotTellIsTheDispatcher()
    {
        using var temp = new TempDirectory();
        var (service, _, layout) = Service(temp);
        var directory = layout.RunDirectory(Run);
        using var sleeper = Sleeper();

        try
        {
            Directory.CreateDirectory(directory);
            Owned(directory, Environment.MachineName, sleeper.Id, stamp: null);

            var outcome = await service.StopAsync(temp.Path, Run, now: true, json: false, TestContext.Current.CancellationToken);

            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
            Assert.EndsWith(
                $") cannot be told to be run {Run}'s dispatcher - its start cannot be read beside the one its owner file recorded - so it was not ended. Nothing was changed.",
                outcome.Message,
                StringComparison.Ordinal);
            Assert.Contains(
                $" (recorded without the time its process started, so a reused id cannot be told from it; once it has ended, '{LogOwnership.OwnerFile(directory)}' may be removed: removing it lets ",
                outcome.Message,
                StringComparison.Ordinal);
            Assert.DoesNotContain("--force-lock", outcome.Message, StringComparison.Ordinal);
            Assert.False(sleeper.HasExited, "a process nobody could tell was the dispatcher was ended");
            Assert.True(File.Exists(LogOwnership.OwnerFile(directory)));
        }
        finally
        {
            Ended(sleeper);
        }
    }

    /// <summary>
    /// --now ends the dispatcher its owner file names by its start where it stands, with all it started, releases its
    /// claim and takes back any stop asked of it.
    /// </summary>
    [Fact]
    public async Task Now_EndsTheDispatcherWhereItStands_AndReleasesItsClaim()
    {
        using var temp = new TempDirectory();
        var (service, stops, layout) = Service(temp);
        var directory = layout.RunDirectory(Run);
        var identity = new ProcessIdentity(new Core.Platform.HostPlatform());
        using var dispatcher = Sleeper();

        try
        {
            Directory.CreateDirectory(directory);
            Owned(directory, Environment.MachineName, dispatcher.Id, identity.StampOf(dispatcher.Id)!);
            stops.Ask(directory);

            var outcome = await service.StopAsync(temp.Path, Run, now: true, json: true, TestContext.Current.CancellationToken);

            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.StartsWith($"ended run {Run}'s dispatcher (pid {dispatcher.Id}, run {Run}, since ", outcome.Message, StringComparison.Ordinal);
            Assert.True(document.RootElement.GetProperty("stopped").GetBoolean());
            Assert.True(dispatcher.WaitForExit(TestBound.Hang.Span), "the dispatcher was not ended");
            Assert.False(File.Exists(LogOwnership.OwnerFile(directory)));
            Assert.False(File.Exists(RunStops.FileOf(directory)), "the stop asked of the ended dispatcher stayed");
        }
        finally
        {
            Ended(dispatcher);
        }
    }

    /// <summary>
    /// Whoever stops a run is told how far each leg it left had come - how long its tests ran, how many had ended and which
    /// were red by then - read from the run's own record, whether its dispatcher took the stop or was ended where it stood; a
    /// leg that had its line is not among them. Red where the answer names the run's directory alone.
    /// </summary>
    /// <param name="now">Whether the dispatcher is ended where it stands.</param>
    /// <param name="at">What the leg is said to have come to.</param>
    [Theory]
    [InlineData(false, "stopped after 20m03s in test: 2 test(s) had ended; none red by then")]
    [InlineData(true, "stopped in test: 2 test(s) had ended; none red by then")]
    public async Task WhoeverStopsARun_IsToldHowFarEachLegItLeftHadCome(bool now, string at)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var identity = new StandsUntilTold(harness.Identity, Recorded);
        var (service, stops, layout) = Service(temp, identity: now ? null : identity);
        var directory = layout.RunDirectory(Run);
        using var dispatcher = now ? Sleeper() : null;

        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "native"));
            await File.WriteAllTextAsync(Path.Combine(directory, "native", "test.log"), "running... 2 completed, 0 failed | active: App.Tests.Slow\n", TestContext.Current.CancellationToken);
            Keep(directory, cut: !now);
            Owned(directory, Environment.MachineName, dispatcher?.Id ?? Recorded, dispatcher is null ? "a-stamp" : new ProcessIdentity(new Core.Platform.HostPlatform()).StampOf(dispatcher.Id));

            var stopping = service.StopAsync(temp.Path, Run, now, json: false, TestContext.Current.CancellationToken);

            if (!now)
            {
                await TestWaits.UntilAsync(() => File.Exists(RunStops.FileOf(directory)), TestContext.Current.CancellationToken);
                Assert.NotNull(stops.Take(directory, "test"));
                identity.Gone = true;
            }

            var outcome = await stopping.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal($"native: {at}; log '{Path.Combine(directory, "native", "test.log")}'", outcome.Details![0]);
            Assert.DoesNotContain(outcome.Details!, line => line.StartsWith("done", StringComparison.Ordinal));

            // The end of a dispatcher reaches no run a host holds, so it is said to go on there; a stop the dispatcher took does.
            Assert.Equal(now, outcome.Details!.Any(line => line.StartsWith("a leg's run on a host may go on there", StringComparison.Ordinal)));
        }
        finally
        {
            if (dispatcher is not null)
            {
                Ended(dispatcher);
            }
        }
    }

    /// <summary>
    /// Writes the record of a run of three legs in <paramref name="directory"/>: one whose tests run, their end written where they
    /// were <paramref name="cut"/> and not where their dispatcher was killed, one a host runs, and one that has its line.
    /// </summary>
    private static void Keep(string directory, bool cut)
    {
        var clock = new ManualClock();
        var harness = new HarnessFactory();

        using (var log = new RunLog(harness.FileSystem, harness.Output, clock, "test", watch: null))
        {
            log.Began(RunId.Parse(Run), directory);
            log.Placed([new("native", false), new("far", true) { Host = "ssh pi" }, new("done", false)]);
            log.HostRunNamed("far", Core.Hosts.HostId.Ssh("pi"), RunId.Parse(Run), "~/repo");
            log.Ended(new LegEntry { Leg = "done", Verdict = LegVerdict.Passed });

            var request = new PhaseRequest
            {
                Leg = "native",
                Phase = "test",
                FileName = "tests",
                LogFile = Path.GetFullPath(Path.Combine(directory, "native", "test.log")),
                Reads = [ResultParsers.Of("dotnet-test")!],
                Tests = new PhaseTests(LegTestsRun.Whole, () => [], Dealt: 1),
            };
            var watch = log.PhasesOf("native");

            clock.Advance(TimeSpan.FromSeconds(10));
            watch.Began(request, logged: true, stamped: false, 0);

            if (cut)
            {
                clock.Advance(TimeSpan.FromSeconds(1203.2));
                watch.Cut(request);
            }
        }
    }

    /// <summary>
    /// A dispatcher found gone by --now itself - it ended between the command's look at its owner and the end - is the
    /// abandoned run it is: nothing to stop (13), its claim released.
    /// </summary>
    [Fact]
    public async Task Now_ADispatcherThatHadAlreadyGone_IsNothingToStop()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var identity = new GoneOnceLookedAt(harness.Identity);
        var stops = new RunStops(harness.FileSystem, identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, identity));
        var service = new RunStopService(
            HostDoubles.Loader(new HarnessConfig(), temp.Path),
            new LogOwnership(harness.FileSystem, harness.Output, identity),
            stops,
            identity,
            harness.FileSystem,
            harness.RunStates());
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var directory = layout.RunDirectory(Run);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, int.MaxValue - 1, "a-stamp");

        var outcome = await service.StopAsync(temp.Path, Run, now: true, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.EndsWith(") has ended without giving up its records, so there is nothing to stop; its claim was released", outcome.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(LogOwnership.OwnerFile(directory)));
    }

    /// <summary>
    /// Ending a recorded process where it stands decides alone what every stop's --now may end: another machine's, this
    /// very one, a process that cannot be told by its start and one that has gone are each left as they are; the one the
    /// record names is ended and waited for; and a caller that has given up ends nothing, its interrupt thrown as one.
    /// </summary>
    [Fact]
    public async Task EndingWhereItStands_EndsOnlyTheRecordedProcessOfThisMachine_AndAnInterruptIsTheCallers()
    {
        var identity = new ProcessIdentity(new Core.Platform.HostPlatform());
        var wait = TimeSpan.FromSeconds(30);
        var token = TestContext.Current.CancellationToken;
        using var told = Sleeper();
        using var untold = Sleeper();
        using var interrupted = Sleeper();

        try
        {
            Assert.Equal(ProcessEnded.Elsewhere, (await identity.EndWhereItStandsAsync("another-machine", told.Id, "a-stamp", wait, token)).How);
            Assert.Equal(ProcessEnded.Itself, (await identity.EndWhereItStandsAsync(Environment.MachineName, Environment.ProcessId, identity.Current, wait, token)).How);
            Assert.Equal(ProcessEnded.CannotTell, (await identity.EndWhereItStandsAsync(Environment.MachineName, untold.Id, null, wait, token)).How);
            Assert.Equal(ProcessEnded.AlreadyGone, (await identity.EndWhereItStandsAsync(Environment.MachineName, int.MaxValue - 1, "a-stamp", wait, token)).How);
            Assert.False(untold.HasExited);

            Assert.Equal(ProcessEnded.Ended, (await identity.EndWhereItStandsAsync(Environment.MachineName, told.Id, identity.StampOf(told.Id), wait, token)).How);
            Assert.True(told.HasExited);

            using var interrupt = new CancellationTokenSource();
            await interrupt.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => identity.EndWhereItStandsAsync(Environment.MachineName, interrupted.Id, identity.StampOf(interrupted.Id), wait, interrupt.Token));
            Assert.False(interrupted.HasExited, "a process was ended for a caller that had given up");
        }
        finally
        {
            Ended(told);
            Ended(untold);
            Ended(interrupted);
        }
    }

    /// <summary>
    /// A live process whose start is not the one recorded took the recorded id after the process recorded had gone: --now
    /// takes the one recorded as gone, and never ends the one that took its id.
    /// </summary>
    [Fact]
    public async Task EndingWhereItStands_NeverEndsAProcessThatTookTheRecordedId()
    {
        var identity = new ProcessIdentity(new Core.Platform.HostPlatform());
        using var other = Sleeper();

        try
        {
            var ending = await identity.EndWhereItStandsAsync(Environment.MachineName, other.Id, "not-its-own", TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(ProcessEnded.AlreadyGone, ending.How);
            Assert.False(other.WaitForExit(TimeSpan.FromMilliseconds(500)), "the process that took the recorded id was ended");
        }
        finally
        {
            Ended(other);
        }
    }

    /// <summary>
    /// A --now asked from inside the very tree it would end - a step of a run stopping that run's dispatcher, an agent its
    /// engine - ends nothing: the walk is refused before it holds still or ends any process, and the stop says it could not
    /// end it, its record kept. Run where it would act on itself: a child asks it of its own parent, both this test's to
    /// start and end. Its answer, the parent's own line once the child has gone and the parent standing after, say that
    /// neither was held still nor ended; a walk that went on would hold both still - or end both - and say nothing.
    /// </summary>
    [Fact]
    public async Task EndingWhereItStands_FromInsideTheTreeItWouldEnd_EndsNothing_AndSaysItCouldNotEnd()
    {
        var start = TestHost.StartOf(TestHost.ChildRequest("spawn-holder", "outlive", "300000", "end-own-parent"));
        var lines = new List<string>();
        var errors = new List<string>();
        var caller = LearnedProcess.None;
        var told = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;

        using var parent = Process.Start(start)!;

        try
        {
            parent.OutputDataReceived += (_, line) =>
            {
                lock (lines)
                {
                    if (line.Data is not { } said)
                    {
                        _ = told.TrySetResult(false);
                        return;
                    }

                    lines.Add(said);

                    if (LearnedProcess.In(said, "caller=") is { } learned)
                    {
                        caller = learned;
                    }

                    if (said.StartsWith("after=", StringComparison.Ordinal))
                    {
                        _ = told.TrySetResult(true);
                    }
                }
            };

            parent.ErrorDataReceived += (_, line) =>
            {
                lock (lines)
                {
                    if (line.Data is { } said)
                    {
                        errors.Add(said);
                    }
                }
            };

            parent.BeginOutputReadLine();
            parent.BeginErrorReadLine();

            var after = await told.Task.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

            lock (lines)
            {
                Assert.True(after, $"the parent ended before it said the child's end: {string.Join(" | ", lines.Concat(errors))}");
                Assert.Equal(
                    [
                        "after=0",
                        $"caller={caller}",
                        $"ended={ProcessEnded.CouldNotEnd}: the tree of pid {parent.Id} holds this very process (pid {caller}), and no process ends a tree it runs in",
                        $"holder={caller}",
                    ],
                    lines.Order(StringComparer.Ordinal));
            }

            Assert.False(parent.HasExited, $"the parent {parent.Id} was ended by a stop asked from inside its tree");
        }
        finally
        {
            lock (lines)
            {
                caller.TryEnding();
            }

            Ended(parent);
        }
    }

    /// <summary>What every stop's --now answers where ending the process left it nothing more to do, worded once for each.</summary>
    [Fact]
    public void WhatAStopsNowAnswers_WhereThereIsNothingMoreToDo_IsWordedOnce()
    {
        CommandOutcome? Of(ProcessEnded how, string? why = null)
            => new ProcessEnding(how, why).NothingMoreToDo("the holder", "pid 7", "owner file", "stop-it x", TimeSpan.FromSeconds(60));

        Assert.Equal(
            (HarnessExit.Refused, "the holder runs on another machine (pid 7); --now ends only a process of this machine. stop-it x without --now asks it to stop, or end it on its own machine. Nothing was changed."),
            (Of(ProcessEnded.Elsewhere)!.ExitCode, Of(ProcessEnded.Elsewhere)!.Message));
        Assert.Equal((HarnessExit.Refused, "the holder is this very process; --now ends another process. Nothing was changed."), (Of(ProcessEnded.Itself)!.ExitCode, Of(ProcessEnded.Itself)!.Message));
        Assert.Equal(
            (HarnessExit.Refused, "pid 7 cannot be told to be the holder - its start cannot be read beside the one its owner file recorded - so it was not ended. Nothing was changed."),
            (Of(ProcessEnded.CannotTell)!.ExitCode, Of(ProcessEnded.CannotTell)!.Message));
        Assert.Equal(
            (HarnessExit.CommandFailed, "pid 7, the holder, was ended and had not gone within 60 s; its owner file is kept"),
            (Of(ProcessEnded.NotGone)!.ExitCode, Of(ProcessEnded.NotGone)!.Message));
        Assert.Equal(
            (HarnessExit.CommandFailed, "pid 7, the holder, could not be ended: access is denied; its owner file is kept"),
            (Of(ProcessEnded.CouldNotEnd, "access is denied")!.ExitCode, Of(ProcessEnded.CouldNotEnd, "access is denied")!.Message));
        Assert.Null(Of(ProcessEnded.Ended));
        Assert.Null(Of(ProcessEnded.AlreadyGone));
    }

    /// <summary>
    /// The dispatcher's watch takes the request at its look - recorded taken among the run's records, the request removed,
    /// said who asked - and stops the run by its token. A stop asked again once it took one is taken back by its end, and
    /// every process that asked reads the run's record as taken, however many read it.
    /// </summary>
    [Fact]
    public async Task TheWatch_TakesTheRequest_AndRecordsItTakenForEveryProcessThatAsked()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new TimerClock();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), clock);
        var directory = temp.Combine("runs", Run);
        Directory.CreateDirectory(directory);

        var watch = stops.Watch(directory, "test", TestContext.Current.CancellationToken);

        Assert.False(watch.Stopping.IsCancellationRequested);

        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (watch.Stopping.Register(() => stopped.TrySetResult()))
        {
            stops.Ask(directory);
            await clock.WaitingAsync().WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
            clock.Advance(StopCadence.PollEvery);

            await stopped.Task.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        }

        Assert.Equal(Environment.ProcessId, watch.Taken!.Asked.ProcessId);
        Assert.Equal(harness.Identity.CurrentSystem, watch.Taken.Asked.System);

        // The record holds the request as it was asked, the system it was asked on kept beside the request alone.
        Assert.Equal(
            watch.Taken with { Asked = watch.Taken.Asked with { System = null } },
            JsonSerializer.Deserialize<RunStopTaken>(File.ReadAllText(RunStops.TakenFileOf(directory)), Core.FileSystem.JsonStateFile.Options));
        Assert.Contains($"test: WARN - pid {Environment.ProcessId} asked this run to stop (stop-run)", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(RunStops.FileOf(directory)), "the request a run took stayed asked");

        // Asked again while the run stops: nothing takes it, and the run's end takes it back.
        stops.Ask(directory);
        await watch.EndThenAsync(() => Task.CompletedTask);

        Assert.False(File.Exists(RunStops.FileOf(directory)), "a request the run never took stayed behind it");
        Assert.True(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken), "the first process that asked did not read the stop as taken");
        Assert.True(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken), "a second process that asked did not read the stop as taken");
        Assert.True(File.Exists(RunStops.TakenFileOf(directory)), "reading the run's record of the stop removed it");
    }

    /// <summary>
    /// A stop whose taking cannot be recorded among the run's records is not taken: said once however many looks meet it,
    /// the run not stopped and the request left asked - so no process that asked hears that nothing was stopped of a run
    /// that stopped - and taken at the first look once the record can be written.
    /// </summary>
    [Fact]
    public async Task AStopWhoseTakingCannotBeRecorded_StaysAsked_UntilItCanBe()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new TimerClock();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), clock);
        var directory = temp.Combine("runs", Run);
        var record = RunStops.TakenFileOf(directory);

        // Something that is no file stands where the record goes.
        Directory.CreateDirectory(record);
        File.WriteAllText(Path.Combine(record, "in-the-way"), "x");
        stops.Ask(directory);

        var watch = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        await LookedAgainAsync(clock);

        var said = harness.StandardError.ToString();

        Assert.False(watch.Stopping.IsCancellationRequested, "a stop whose taking was not recorded stopped the run");
        Assert.Null(watch.Taken);
        Assert.True(File.Exists(RunStops.FileOf(directory)), "a stop whose taking was not recorded was removed");
        Assert.Equal(1, Occurrences(said, $"test: WARN - '{record}', the run's record of the stop it took, could not be written: "));
        Assert.Contains("The stop stays asked, untaken, and is taken at a later look once it can be: a run is said stopped only where its record says so.", said, StringComparison.Ordinal);
        Assert.DoesNotContain("asked this run to stop", said, StringComparison.Ordinal);

        Directory.Delete(record, recursive: true);
        await TakenAtTheNextLookAsync(clock, watch);

        Assert.Equal(Environment.ProcessId, watch.Taken!.Asked.ProcessId);
        Assert.False(File.Exists(RunStops.FileOf(directory)), "the request a run took stayed asked");
        Assert.True(stops.IsTaken(directory, "test", TestContext.Current.CancellationToken));

        await watch.EndThenAsync(() => Task.CompletedTask);
    }

    /// <summary>
    /// A request the watch cannot read just then - another process holding it - is no request that does not read as one:
    /// said once however many looks meet it, never removed, and taken at the first look that can read it.
    /// </summary>
    [Fact]
    public async Task ARequestThatCannotBeReadJustThen_StaysAsked_UntilItCanBe()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new TimerClock();
        var directory = temp.Combine("runs", Run);
        var files = new FailingReads(harness.FileSystem) { Failing = RunStops.FileOf(directory) };
        var stops = new RunStops(files, harness.Identity, harness.Output, new LogOwnership(files, harness.Output, harness.Identity), clock);

        Directory.CreateDirectory(directory);
        stops.Ask(directory);

        var watch = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        await LookedAgainAsync(clock);

        var said = harness.StandardError.ToString();

        Assert.False(watch.Stopping.IsCancellationRequested);
        Assert.True(File.Exists(RunStops.FileOf(directory)), "a request that could not be read just then was removed");
        Assert.Equal(
            1,
            Occurrences(said, $"test: WARN - '{RunStops.FileOf(directory)}', the stop asked of a run, could not be read: it is in use. It stays asked, untaken, and is read again at a later look."));
        Assert.DoesNotContain("It was removed, and stops nothing.", said, StringComparison.Ordinal);

        files.Failing = null;
        await TakenAtTheNextLookAsync(clock, watch);

        Assert.Equal(Environment.ProcessId, watch.Taken!.Asked.ProcessId);

        await watch.EndThenAsync(() => Task.CompletedTask);
    }

    /// <summary>
    /// A request, or the file beside it that tells its asker's system, that cannot be read just then is a failure of a file
    /// the harness met, raised by its one owner in that code (16) - never a refusal of what was asked made by hand - in the
    /// words the watch says: nothing is taken, and the request stays asked. Red where either read answers it in a code of
    /// its own.
    /// </summary>
    /// <param name="beside">Whether the file beside the request fails, rather than the request itself.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARequestOrTheFileBesideItThatCannotBeReadJustThen_IsAFileFailureTheHarnessMet(bool beside)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var directory = temp.Combine("runs", Run);
        var request = RunStops.FileOf(directory);
        var files = new FailingReads(harness.FileSystem);
        var stops = new RunStops(files, harness.Identity, harness.Output, new LogOwnership(files, harness.Output, harness.Identity), new TimerClock());

        Directory.CreateDirectory(directory);
        stops.Ask(directory);
        Assert.True(File.Exists(RecordedSystems.FileOf(request)), "the asker's system was not kept beside the request");
        files.Failing = beside ? RecordedSystems.FileOf(request) : request;

        var refused = Assert.Throws<HarnessException>(() => stops.Take(directory, "test"));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            beside
                ? $"'{RecordedSystems.FileOf(request)}', beside {RunStops.RecordKind}, could not be read: it is in use. It stays asked, untaken, and is read again at a later look."
                : $"'{request}', {RunStops.RecordKind}, could not be read: it is in use. It stays asked, untaken, and is read again at a later look.",
            refused.Message);
        Assert.True(File.Exists(request), "a request that could not be read just then was removed");
        Assert.False(File.Exists(RunStops.TakenFileOf(directory)), "a request that could not be read just then was taken");
    }

    /// <summary>
    /// The run's record of the stop it took, held by another program as it is read, is read once it is let go, never taken for
    /// a stop nobody took; where the wait is stopped, or the record cannot be read at all, whether the run took a stop is not
    /// known, and is said so.
    /// </summary>
    [Fact]
    public void ARecordOfAStopTakenThatIsHeld_IsReadOnceLetGo_AndNeverTakenForNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var directory = temp.Combine("runs", Run);
        var record = RunStops.TakenFileOf(directory);
        var files = new HeldReads(harness.FileSystem, record) { Refusals = 2 };
        var stops = new RunStops(files, harness.Identity, harness.Output, new LogOwnership(files, harness.Output, harness.Identity));

        Directory.CreateDirectory(directory);
        TookTheStop(directory);

        Assert.True(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken));
        Assert.Equal(0, files.Refusals);
        Assert.Empty(harness.StandardError.ToString());

        files.Refusals = int.MaxValue;
        Assert.Null(stops.IsTaken(directory, "test", new CancellationToken(canceled: true)));
        Assert.Contains($"test: WARN - '{record}', the run's record of the stop it took, could not be read: {HeldReads.Why}. Whether the run took a stop is not known.", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A dispatcher gone whose record of the stop it took cannot be read is said to have stopped nothing by no one: the
    /// command ends in the code of a file that could not be read, naming the record.
    /// </summary>
    [Fact]
    public async Task AStopWhoseRecordCannotBeRead_IsNeverSaidToHaveStoppedNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var directory = layout.RunDirectory(Run);
        var record = RunStops.TakenFileOf(directory);
        var files = new UnreadFile(harness.FileSystem, record);
        var ownership = new LogOwnership(files, harness.Output, harness.Identity);
        var stops = new RunStops(files, harness.Identity, harness.Output, ownership);
        var service = new RunStopService(HostDoubles.Loader(new HarnessConfig(), temp.Path), ownership, stops, harness.Identity, files, harness.RunStates(files));

        Assert.True((await ownership.ClaimAsync(directory, RunId.Parse(Run), cancellationToken: TestContext.Current.CancellationToken)).Taken);

        var dispatcher = Task.Run(
            async () =>
            {
                await TestWaits.UntilAsync(() => stops.Take(directory, "test") is not null, TestContext.Current.CancellationToken);

                await ownership.ReleaseAsync(directory, RunId.Parse(Run), TestContext.Current.CancellationToken);
            },
            TestContext.Current.CancellationToken);

        var outcome = await service.StopAsync(temp.Path, Run, now: false, json: true, TestContext.Current.CancellationToken);
        await dispatcher;

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
        Assert.EndsWith($") has gone, and whether it took the stop could not be read, as said above: '{record}' says so once it can be read", outcome.Message, StringComparison.Ordinal);
        Assert.False(document.RootElement.GetProperty("stopped").GetBoolean());
        Assert.Equal(record, document.RootElement.GetProperty("records").GetProperty("stop").GetString());
    }

    /// <summary>The real file system, whose file at <paramref name="path"/> this user may not read.</summary>
    private sealed class UnreadFile(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string asked)
            => asked == path ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.") : base.OpenRead(asked);
    }

    /// <summary>
    /// The run's record of a stop taken is read as the shape of its own file: one that is not a record of a stop taken - an
    /// empty object, a request, a schema this build does not read, a request in it that names no process - is said, is no
    /// stop taken, and stays, the run's own.
    /// </summary>
    [Theory]
    [InlineData("{}", "could not be read as one")]
    [InlineData("{ \"schema\": 1, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \"m\", \"processId\": 7, \"processStamp\": null }", "could not be read as one")]
    [InlineData(
        "{ \"schema\": 2, \"takenUtc\": \"2026-10-22T04:00:00+00:00\", \"asked\": { \"schema\": 1, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \"m\", \"processId\": 7, \"processStamp\": null } }",
        "does not read as one: its schema is 2, and this build reads 1")]
    [InlineData(
        "{ \"schema\": 1, \"takenUtc\": \"2026-10-22T04:00:00+00:00\", \"asked\": { \"schema\": 1, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \"m\", \"processId\": 0, \"processStamp\": null } }",
        "does not read as one: the request it took does not read as one: it names no process as the one that asked")]
    public void ARecordOfAStopTakenThatIsNotOne_IsSaid_AndIsNoStopTaken(string text, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity));
        var directory = temp.Combine("runs", Run);

        Directory.CreateDirectory(directory);
        File.WriteAllText(RunStops.TakenFileOf(directory), text);

        Assert.False(stops.IsTaken(directory, "test", TestContext.Current.CancellationToken));
        Assert.False(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken));
        Assert.Contains($"test: WARN - '{RunStops.TakenFileOf(directory)}' is the run's record of the stop it took, and {said}", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains("It is no stop taken.", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(RunStops.TakenFileOf(directory)), "the run's own record was removed");
    }

    /// <summary>
    /// A request the command could not take back once the run ended - its file in use - is named as it stands, the command
    /// saying it could not be taken back, beside the line that says why.
    /// </summary>
    [Fact]
    public async Task ARequestThatCouldNotBeTakenBack_IsNamedAsItStands()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var files = new FailingDeletes(harness.FileSystem);
        var claims = new LogOwnership(files, harness.Output, harness.Identity);
        var stops = new RunStops(files, harness.Identity, harness.Output, claims);
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var service = new RunStopService(HostDoubles.Loader(new HarnessConfig(), temp.Path), claims, stops, harness.Identity, files, harness.RunStates(files));
        var directory = layout.RunDirectory(Run);

        Assert.True((await claims.ClaimAsync(directory, RunId.Parse(Run), cancellationToken: token)).Taken);
        files.Failing = (RunStops.FileOf(directory), () => new IOException("it is in use"));

        // The run ends on its own once the stop is asked, never having looked.
        var dispatcher = Task.Run(
            async () =>
            {
                await TestWaits.UntilAsync(() => File.Exists(RunStops.FileOf(directory)), token);

                await claims.ReleaseAsync(directory, RunId.Parse(Run), token);
            },
            token);

        var outcome = await service.StopAsync(temp.Path, Run, now: false, json: true, token);
        await dispatcher;

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.EndsWith(") stopped nothing; the stop could not be taken back, as said above", outcome.Message, StringComparison.Ordinal);
        Assert.Contains(" ended on its own, so the stop asked of its dispatcher (", outcome.Message, StringComparison.Ordinal);
        Assert.Equal([$"logs: {directory}", $"stop: {RunStops.FileOf(directory)}"], outcome.Details);
        Assert.Equal(RunStops.FileOf(directory), document.RootElement.GetProperty("records").GetProperty("stop").GetString());
        Assert.Contains($"'{RunStops.FileOf(directory)}', the stop asked of a run, could not be removed: it is in use.", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(RunStops.FileOf(directory)));
    }

    /// <summary>
    /// Ended, the watch takes back a request it never took before the run's directory is given up - so none stays behind
    /// the run, and none asked as the directory is given up is ever taken by the run that ended.
    /// </summary>
    [Fact]
    public async Task TheWatchsEnd_TakesBackWhatNothingWillRead_BeforeTheDirectoryIsGivenUp()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), new TimerClock());
        var directory = temp.Combine("runs", Run);
        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);

        var untaken = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        stops.Ask(directory);
        bool? leftAtGivingUp = null;

        await untaken.EndThenAsync(() =>
        {
            leftAtGivingUp = File.Exists(RunStops.FileOf(directory));

            // Asked as the directory is given up: the run that ended never takes it.
            stops.Ask(directory);
            return Task.CompletedTask;
        });

        Assert.False(leftAtGivingUp, "a request the run never took was left at its directory's giving up");
        Assert.False(untaken.Stopping.IsCancellationRequested);
        Assert.False(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken), "a stop asked as the directory was given up was taken by the run that ended");
    }

    /// <summary>
    /// Ended as the run's work ends, before its report, the watch takes back what was asked and takes nothing asked while
    /// the report is made - the directory still the run's - and its end at the giving up takes back what was asked since,
    /// before the directory goes.
    /// </summary>
    [Fact]
    public async Task AWatchEndedAsTheWorkEnds_TakesNothingAskedWhileTheRunReports()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), new TimerClock());
        var directory = temp.Combine("runs", Run);
        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);

        var watch = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        stops.Ask(directory);

        await watch.EndAsync(stopped: false);

        Assert.False(File.Exists(RunStops.FileOf(directory)), "a request asked before the work ended was left asked");

        // Asked while the run reports: never taken, and taken back as the directory is given up.
        stops.Ask(directory);
        bool? leftAtGivingUp = null;

        await watch.EndThenAsync(() =>
        {
            leftAtGivingUp = File.Exists(RunStops.FileOf(directory));
            return Task.CompletedTask;
        });

        Assert.False(leftAtGivingUp, "a request asked while the run reported was left at its directory's giving up");
        Assert.Null(watch.Taken);
        Assert.False(watch.Stopping.IsCancellationRequested);
    }

    /// <summary>
    /// A stop the watch took that no leg saw - each had ended as it was taken - is taken back as the watch ends: the run's
    /// record of it goes, said, so whoever asked hears that nothing was stopped; one never taken is nothing to take back, and
    /// one the run ended by stays. Held here, on the watch, and by no row through the service where every leg passed: nothing
    /// a row can act on runs between the legs' executor's last look at the stop and the end of the watch. Red where the end
    /// of the run's work does not decide it.
    /// </summary>
    [Fact]
    public async Task AStopNoLegSaw_IsTakenBack_AndWhoeverAskedHearsNothingWasStopped()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), new TimerClock());
        var directory = temp.Combine("runs", Run);
        Directory.CreateDirectory(directory);

        stops.Ask(directory);
        var watch = stops.Watch(directory, "test", TestContext.Current.CancellationToken);

        Assert.NotNull(watch.Taken);

        await watch.EndAsync(stopped: false);

        Assert.Null(watch.Taken);
        Assert.False(File.Exists(RunStops.TakenFileOf(directory)));
        Assert.False(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken), "a stop no leg saw was still said taken");
        Assert.Contains("test: WARN - The run ended on its own as the stop was taken: nothing was stopped, and the run's record of the stop is taken back.", harness.StandardError.ToString(), StringComparison.Ordinal);

        var untaken = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        await untaken.EndAsync(stopped: false);
        await untaken.EndThenAsync(() => Task.CompletedTask);

        Assert.Equal(1, Occurrences(harness.StandardError.ToString(), "The run ended on its own"));
        await watch.EndThenAsync(() => Task.CompletedTask);

        stops.Ask(directory);
        var seen = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        await seen.EndAsync(stopped: true);

        // Ended by the stop once, it stays so, whatever ends the watch again.
        await seen.EndAsync(stopped: false);
        await seen.EndThenAsync(() => Task.CompletedTask);

        Assert.NotNull(seen.Taken);
        Assert.True(stops.TakenBack(directory, "test", TestContext.Current.CancellationToken), "the stop the run ended by was taken back");
        Assert.Equal(1, Occurrences(harness.StandardError.ToString(), "The run ended on its own"));
    }

    /// <summary>A request that does not read as one is said, removed, and stops nothing: no run is stopped on a record nobody can say who wrote.</summary>
    [Theory]
    [InlineData("{ \"schema\": 1 }", "")]
    [InlineData("{ \"schema\": 1, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \"m\", \"processId\": 7, \"processStamp\": null, \"takenUtc\": \"2026-10-22T04:00:00+00:00\" }", "")]
    [InlineData("{ \"schema\": 2, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \"m\", \"processId\": 7, \"processStamp\": null }", "its schema is 2, and this build reads 1")]
    [InlineData("{ \"schema\": 1, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \" \", \"processId\": 7, \"processStamp\": null }", "it names no process as the one that asked")]
    [InlineData("{ \"schema\": 1, \"askedUtc\": \"2026-10-22T03:59:35+00:00\", \"machine\": \"m\", \"processId\": 0, \"processStamp\": null }", "it names no process as the one that asked")]
    public void ARequestThatDoesNotReadAsOne_IsSaidAndRemoved_AndStopsNothing(string text, string problem)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity));
        var directory = temp.Combine("runs", Run);

        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
        File.WriteAllText(RunStops.FileOf(directory), text);

        Assert.Null(stops.Take(directory, "test"));
        Assert.False(File.Exists(RunStops.FileOf(directory)));
        Assert.Contains($"test: WARN - '{RunStops.FileOf(directory)}' is the stop asked of a run, and does not read as one: {problem}", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains("It was removed, and stops nothing.", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A dispatcher that ends without giving its records up while the stop is waited for - killed - has its claim released
    /// there, as the next run in its tree would release it: stopped (0) where it took the stop first, saying it ended
    /// without giving its records up; nothing to stop (13) where it never took it, its untaken request taken back and
    /// named no more.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADispatcherKilledWhileTheStopIsWaitedFor_HasItsClaimReleased(bool tookTheStop)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var identity = new StandsUntilTold(harness.Identity, Recorded);
        var (service, stops, layout) = Service(temp, identity: identity);
        var directory = layout.RunDirectory(Run);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, Recorded, "a-stamp");

        var stopping = service.StopAsync(temp.Path, Run, now: false, json: true, TestContext.Current.CancellationToken);

        await TestWaits.UntilAsync(() => File.Exists(RunStops.FileOf(directory)), TestContext.Current.CancellationToken);

        if (tookTheStop)
        {
            Assert.NotNull(stops.Take(directory, "test"));
        }

        identity.Gone = true;
        var outcome = await stopping.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        if (tookTheStop)
        {
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.EndsWith(") took the stop and ended without giving up its records; its claim was released", outcome.Message, StringComparison.Ordinal);
            Assert.True(document.RootElement.GetProperty("stopped").GetBoolean());
            Assert.Equal(RunStops.TakenFileOf(directory), document.RootElement.GetProperty("records").GetProperty("stop").GetString());
        }
        else
        {
            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
            Assert.EndsWith(") has ended without giving up its records, so there is nothing to stop; its claim was released", outcome.Message, StringComparison.Ordinal);
            Assert.Empty(outcome.Details!);
            Assert.Empty(document.RootElement.GetProperty("records").EnumerateObject());
            Assert.False(document.RootElement.GetProperty("stopped").GetBoolean());
        }

        Assert.False(File.Exists(LogOwnership.OwnerFile(directory)), "the killed dispatcher's claim was left");
        Assert.False(File.Exists(RunStops.FileOf(directory)), "a request was left behind the killed dispatcher's run");
    }

    /// <summary>Who asked a stop is named as every holder is: by its process id, and one of another machine said to be, never naming it.</summary>
    [Fact]
    public void WhoAskedAStop_IsNamedAsEveryHolderIs_NeverNamingAnotherMachine()
    {
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity));

        Assert.Equal("pid 7", stops.Asker(new RunStopRequest(RunStopRequest.Version, DateTimeOffset.UnixEpoch, Environment.MachineName, 7)));
        Assert.Equal("pid 7 on another machine", stops.Asker(new RunStopRequest(RunStopRequest.Version, DateTimeOffset.UnixEpoch, "another-machine", 7)));
        Assert.Equal(
            "pid 7 in another system",
            stops.Asker(new RunStopRequest(RunStopRequest.Version, DateTimeOffset.UnixEpoch, harness.Identity.CurrentMachine, 7, null) { System = "another-system" }));
        Assert.Equal(
            "pid 7",
            stops.Asker(new RunStopRequest(RunStopRequest.Version, DateTimeOffset.UnixEpoch, "a-name-this-machine-once-had", 7, null) { System = harness.Identity.CurrentSystem }));
    }

    /// <summary>
    /// A watch ended twice ends once, and gives the run's directory up each time; a request it cannot take back is said and
    /// never fails the run's end; and it gives the directory up however its end went, a fault nothing expected among them,
    /// which is the caller's to hear.
    /// </summary>
    [Fact]
    public async Task AWatchsEnd_GivesTheDirectoryUpHoweverItWent_AndEndsOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new FailingDeletes(harness.FileSystem);
        var stops = new RunStops(files, harness.Identity, harness.Output, new LogOwnership(files, harness.Output, harness.Identity), new TimerClock());
        var directory = temp.Combine("runs", Run);
        Directory.CreateDirectory(directory);
        var givenUp = 0;

        Task GiveUp()
        {
            givenUp++;
            return Task.CompletedTask;
        }

        var twice = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        await twice.EndThenAsync(GiveUp);
        await twice.EndThenAsync(GiveUp);

        Assert.Equal(2, givenUp);

        var locked = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        files.Failing = (RunStops.FileOf(directory), () => new IOException("it is in use"));
        await locked.EndThenAsync(GiveUp);

        Assert.Equal(3, givenUp);
        Assert.Contains($"test: WARN - '{RunStops.FileOf(directory)}', the stop asked of a run, could not be removed: it is in use.", harness.StandardError.ToString(), StringComparison.Ordinal);

        var faulted = stops.Watch(directory, "test", TestContext.Current.CancellationToken);
        files.Failing = (RunStops.FileOf(directory), () => new InvalidOperationException("nothing expected this"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => faulted.EndThenAsync(GiveUp));
        Assert.Equal(4, givenUp);
    }

    /// <summary>
    /// A claim that cannot be released - its owner file in use - is never said released: the command says it could not be,
    /// beside the line that says why.
    /// </summary>
    [Fact]
    public async Task AClaimThatCannotBeReleased_IsNeverSaidReleased()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new FailingDeletes(harness.FileSystem);
        var claims = new LogOwnership(files, harness.Output, harness.Identity);
        var stops = new RunStops(files, harness.Identity, harness.Output, claims);
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var service = new RunStopService(HostDoubles.Loader(new HarnessConfig(), temp.Path), claims, stops, harness.Identity, files, harness.RunStates(files));
        var directory = layout.RunDirectory(Run);

        Directory.CreateDirectory(directory);
        Owned(directory, Environment.MachineName, int.MaxValue - 1, "a-process-that-has-gone");
        files.Failing = (LogOwnership.OwnerFile(directory), () => new IOException("it is in use"));

        var outcome = await service.StopAsync(temp.Path, Run, now: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.EndsWith(") has ended without giving up its records, so there is nothing to stop; its claim could not be released, as said above", outcome.Message, StringComparison.Ordinal);
        Assert.Contains($"Its owner file '{LogOwnership.OwnerFile(directory)}' could not be removed: it is in use.", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(LogOwnership.OwnerFile(directory)));
    }

    /// <summary>
    /// --now waits for the process it ended to go no longer than its bound - not gone, its record kept - says a process it
    /// could not end, takes one gone meanwhile as ended, and leaves an interrupt that comes while it waits the caller's own.
    /// </summary>
    [Fact]
    public async Task Now_WaitsForTheProcessNoLongerThanItsBound_AndLeavesAnInterruptTheCallers()
    {
        var harness = new HarnessFactory();
        var identity = new StandsUntilTold(harness.Identity, Recorded);
        var token = TestContext.Current.CancellationToken;

        Task<ProcessEnding> EndAsync(Func<int, CancellationToken, Task> killAndWait, TimeSpan wait, CancellationToken cancellation)
            => identity.EndWhereItStandsWithAsync(Environment.MachineName, Recorded, "a-stamp", wait, killAndWait, cancellation);

        var notGone = await EndAsync((_, bound) => Task.Delay(Timeout.InfiniteTimeSpan, bound), TimeSpan.FromMilliseconds(50), token);
        var refused = await EndAsync((_, _) => throw new System.ComponentModel.Win32Exception(5, "access is denied."), TimeSpan.FromSeconds(60), token);
        var goneMeanwhile = await EndAsync((_, _) => throw new ArgumentException("no such process"), TimeSpan.FromSeconds(60), token);

        Assert.Equal(ProcessEnded.NotGone, notGone.How);
        Assert.Equal((ProcessEnded.CouldNotEnd, "access is denied"), (refused.How, refused.Why));
        Assert.Equal(ProcessEnded.Ended, goneMeanwhile.How);

        using var interrupt = CancellationTokenSource.CreateLinkedTokenSource(token);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ending = EndAsync(
            (_, bound) =>
            {
                waiting.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, bound);
            },
            TimeSpan.FromMinutes(5),
            interrupt.Token);

        await waiting.Task.WaitAsync(TestBound.Hang, token);
        await interrupt.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ending);
    }

    /// <summary>Moves the clock past the watch's wait, once it waits, and returns once it waits again: it has looked again.</summary>
    private static async Task LookedAgainAsync(TimerClock clock)
    {
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        clock.Advance(StopCadence.PollEvery);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
    }

    /// <summary>Moves the clock past the watch's wait and returns once the look that follows has stopped the run.</summary>
    private static async Task TakenAtTheNextLookAsync(TimerClock clock, RunStopWatch watch)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (watch.Stopping.Register(() => stopped.TrySetResult()))
        {
            await clock.WaitingAsync().WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
            clock.Advance(StopCadence.PollEvery);
            await stopped.Task.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>How many times <paramref name="part"/> stands in <paramref name="text"/>.</summary>
    private static int Occurrences(string text, string part) => text.Split(part).Length - 1;

    /// <summary>Writes the run's record that its dispatcher took a stop, as its dispatcher writes it.</summary>
    private static void TookTheStop(string directory)
        => File.WriteAllText(
            RunStops.TakenFileOf(directory),
            JsonSerializer.Serialize(
                new RunStopTaken(
                    RunStopTaken.Version,
                    new DateTimeOffset(2026, 10, 22, 4, 0, 0, TimeSpan.Zero),
                    new RunStopRequest(RunStopRequest.Version, new DateTimeOffset(2026, 10, 22, 3, 59, 59, TimeSpan.Zero), Environment.MachineName, 7)),
                Core.FileSystem.JsonStateFile.Options));

    /// <summary>The process id a test records as a dispatcher of this machine that no process has.</summary>
    private const int Recorded = int.MaxValue - 2;

    /// <summary>The service over a tree at <paramref name="temp"/>, with the requests it asks and the tree's layout.</summary>
    private static (RunStopService Service, RunStops Stops, Core.Repository.HarnessLayout Layout) Service(TempDirectory temp, TimeProvider? clock = null, IProcessIdentity? identity = null)
    {
        var harness = new HarnessFactory();
        var claims = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, claims);

        return (
            new RunStopService(
                HostDoubles.Loader(new HarnessConfig(), temp.Path),
                claims,
                stops,
                identity ?? harness.Identity,
                harness.FileSystem,
                harness.RunStates(),
                clock),
            stops,
            new Core.Repository.HarnessLayout(temp.Path, temp.Path));
    }

    /// <summary>Writes the owner file of the run at <paramref name="directory"/> naming a process, as a dispatcher writes it.</summary>
    private static void Owned(string directory, string machine, int processId, string? stamp)
        => File.WriteAllText(
            LogOwnership.OwnerFile(directory),
            JsonSerializer.Serialize(
                new LogOwner(machine, processId, Run, new DateTimeOffset(2026, 10, 22, 3, 59, 35, TimeSpan.Zero), stamp),
                Core.FileSystem.JsonStateFile.Options));

    /// <summary>A process of this test's own that sleeps five minutes: a dispatcher to end, or one to leave alone.</summary>
    private static Process Sleeper() => Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;

    /// <summary>Ends a sleeper of this test's own, wherever its test left it.</summary>
    private static void Ended(Process sleeper)
    {
        if (!sleeper.HasExited)
        {
            sleeper.Kill(entireProcessTree: true);
            sleeper.WaitForExit(TestBound.Hang.Span);
        }
    }

    /// <summary>
    /// This process's identity, but for one recorded process, told to be the one its record names, which stands until the
    /// test says it has gone: a dispatcher killed while it is waited for.
    /// </summary>
    private sealed class StandsUntilTold(IProcessIdentity inner, int recorded) : IProcessIdentity
    {
        public volatile bool Gone;

        public int CurrentId => inner.CurrentId;

        public string CurrentMachine => inner.CurrentMachine;

        public string CurrentSystem => inner.CurrentSystem;

        public string? Current => inner.Current;

        public bool IsAlive(int processId, string? stamp) => processId == recorded ? !Gone : inner.IsAlive(processId, stamp);

        public string? StampOf(int processId) => processId == recorded ? "a-stamp" : inner.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => inner.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => processId == recorded ? !Gone : inner.IsSame(processId, stamp);
    }

    /// <summary>The file system, but that removing the path <see cref="Failing"/> names, once it names one, fails with what it makes.</summary>
    private sealed class FailingDeletes(Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public (string Path, Func<Exception> Fault)? Failing;

        public override void DeleteFile(string path)
        {
            if (Failing is { } failing && path == failing.Path)
            {
                throw failing.Fault();
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>The file system, but that opening the path <see cref="Failing"/> names, while it names one, fails as a file another process holds.</summary>
    private sealed class FailingReads(Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public volatile string? Failing;

        public override Stream OpenRead(string path)
            => path == Failing ? throw new IOException("it is in use") : base.OpenRead(path);
    }

    /// <summary>
    /// This process's identity, but for a recorded process that stands once - when the command first looks at the owner -
    /// and has gone at every look after: a dispatcher that ends between the command's look and its end.
    /// </summary>
    private sealed class GoneOnceLookedAt(IProcessIdentity inner) : IProcessIdentity
    {
        private int _looks;

        public int CurrentId => inner.CurrentId;

        public string CurrentMachine => inner.CurrentMachine;

        public string CurrentSystem => inner.CurrentSystem;

        public string? Current => inner.Current;

        public bool IsAlive(int processId, string? stamp) => processId == inner.CurrentId ? inner.IsAlive(processId, stamp) : Interlocked.Increment(ref _looks) == 1;

        public string? StampOf(int processId) => inner.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => inner.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => processId == inner.CurrentId && inner.IsSame(processId, stamp);
    }
}
