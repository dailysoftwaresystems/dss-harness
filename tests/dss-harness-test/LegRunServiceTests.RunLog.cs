using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>What a run of legs keeps in its own record (<see cref="RunLog"/>), whatever ends it.</summary>
public sealed partial class LegRunServiceTests
{
    /// <summary>
    /// A run's own record holds its legs from the start to its end: that it began, each leg and the host it was sent to, the run
    /// that host ran it under with the tree there, each leg's line, and the code, the verdict and the line it ended on - which
    /// its caller is answered with too.
    /// </summary>
    [Fact]
    public async Task ARunsOwnRecord_HoldsItsLegsAndWhatItCameTo()
    {
        const string HostRun = "20261012-150240-9f8e7d6c";

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0, $"test: run {HostRun}\n");
        });

        var outcome = await OutcomeAsync(
            temp, harness, TwoLegs(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy }, hosts: hosts, runId: run);

        var (lines, torn) = RunLog.Read(harness.FileSystem, new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Null(torn);
        Assert.Equal((run.Value, "test"), (lines[0].Run, lines[0].Command));
        Assert.Equal(
            [new RunLogPlace("native", false, null), new RunLogPlace("arm", true, HostId.Ssh(HostName).ToString())],
            lines.Single(line => line.Kind == RunLogKind.Placed).Legs!.OrderByDescending(leg => leg.Leg, StringComparer.Ordinal));

        var named = lines.Single(line => line.Kind == RunLogKind.HostRun);

        Assert.Equal(("arm", HostId.Ssh(HostName).ToString(), HostRun, HostTree), (named.Leg, named.Host, named.Run, named.Tree));
        Assert.Equal(["arm", "native"], lines.Where(line => line.Kind == RunLogKind.Ended).Select(line => line.Leg).Order(StringComparer.Ordinal));
        Assert.Equal(
            (RunLogKind.End, (int?)HarnessExit.Success, "passed", outcome.Message),
            (lines[^1].Kind, lines[^1].ExitCode, lines[^1].Verdict, lines[^1].Summary));
        Assert.Empty(lines[^1].Unfinished!);
    }

    /// <summary>
    /// A run a stop ended says so as its record's last line, in the stop's own code, with the leg left without a line - and with
    /// no verdict, which nothing gave it.
    /// </summary>
    [Fact]
    public async Task ARunsOwnRecord_EndsInTheStopsCode_WithTheLegsItLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            workAsync: async (_, token) =>
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();

                return new LegEntry { Leg = "native", Verdict = LegVerdict.Passed };
            },
            cancellationToken: stop.Token,
            runId: run);

        var last = RunLog.Read(harness.FileSystem, new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value)).Lines[^1];

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Equal((RunLogKind.End, (int?)HarnessExit.Cancelled), (last.Kind, last.ExitCode));
        Assert.Equal(["native"], last.Unfinished!);
    }

    /// <summary>Every phase a leg's work starts is told its run's record under the leg's name, and none once the leg's work is done.</summary>
    [Fact]
    public async Task ARunsOwnRecord_HoldsEachPhaseOfItsLegsWork()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();

        await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            workAsync: async (work, token) =>
            {
                var child = TestHost.ChildRequest("exit", "0");

                await new PhaseRunner(harness.ProcessRunner, harness.FileSystem, harness.Output).RunAsync(
                    new PhaseRequest
                    {
                        Leg = work.Leg.Name,
                        Phase = "test",
                        FileName = child.FileName,
                        Arguments = child.Arguments,
                        Environment = child.Environment,
                        LogFile = new LegRecords(work.RunDirectory, work.Leg.Name).PhaseLog("test"),
                    },
                    token);

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            },
            runId: run);

        var phases = RunLog.Read(harness.FileSystem, new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value)).Lines
            .Where(line => line.Kind is RunLogKind.Phase or RunLogKind.PhaseEnded)
            .Select(line => (line.Kind, line.Leg, line.Phase, line.Log, line.ExitCode));

        Assert.Equal([(RunLogKind.Phase, "native", "test", "native/test.log", null), (RunLogKind.PhaseEnded, "native", "test", null, 0)], phases);
        Assert.Null(PhaseWatch.Current);
    }

    /// <summary>What a run raises with no result of its own ends its record too, in the code its command ends in.</summary>
    [Fact]
    public async Task ARunsOwnRecord_EndsInTheCodeOfWhatTheRunRaised()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();

        await Assert.ThrowsAsync<InvalidOperationException>(() => OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, Watch = new FailingAsItBegins(asItClaimed: false) },
            runId: run));

        var last = RunLog.Read(harness.FileSystem, new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value)).Lines[^1];

        Assert.Equal((RunLogKind.End, (int?)HarnessExit.InternalError), (last.Kind, last.ExitCode));
        Assert.Contains(FailingAsItBegins.Why, last.Summary, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stage of an admission on a host is told twice where two ask: the run's own watch there, and the machine that dispatched
    /// the leg, by its note - the host's record of its run never takes the note's place.
    /// </summary>
    [Fact]
    public void AStageOfAnAdmission_IsToldTheRunsWatchAndTheDispatcher()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lines = new StringWriter();
        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Arguments = ["test"], Nonce = "0123456789abcdef0123456789abcdef" }));
        var watch = new SaidWatch();

        LegRunService.Told("arm", "arm", watch, new HostNotes(origin, new ConsoleHarnessOutput(new StringWriter(), lines, verbose: false)), origin)!(new AdmissionTold(AdmissionStage.Taken));

        Assert.Equal(["arm of arm: Taken"], watch.Said);
        Assert.NotEqual(string.Empty, lines.ToString());
    }
}
