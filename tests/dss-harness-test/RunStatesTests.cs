using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>
/// What a run is doing, or what it came to, read from what it keeps as it goes (<c>read-run-state</c>): each count, time and
/// line it can tell, and why it cannot tell the rest.
/// </summary>
public sealed partial class RunStatesTests
{
    private static readonly RunId Run = RunId.Parse("20260930-163214-0a1b2c3d");

    /// <summary>The run a host runs a leg under.</summary>
    private static readonly RunId Theirs = RunId.Parse("20260930-163215-00112233");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A leg whose tests run says how many passed and failed so far, which run now and for how long, and the last line printed
    /// and when, read from its log and the stamps beside it; a leg not begun says what it waits for, one a host runs which run
    /// that is, and one that ended its verdict.
    /// </summary>
    [Fact]
    public async Task ARunningRun_SaysWhatEachLegDoes_AndTheTestsRunningNow()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false), new("arm", true) { Host = "ssh pi" }, new("queued", true)]);
        kept.Log.Ended(new LegEntry { Leg = "win", Verdict = LegVerdict.SkippedUnavailable, Detail = "no host" });
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Run, "~/repo");
        kept.Log.Admitting("queued", "queued", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/them"])));
        kept.Clock.Advance(TimeSpan.FromSeconds(10));

        var test = kept.Begin("native", "test", LegTestsRun.Whole, "ctest");

        test.Write("    Start 1: net.Retry");
        kept.Clock.Advance(TimeSpan.FromSeconds(30));
        test.Write("    Start 2: io.Pipe");
        test.Write("1/3 Test #2: io.Pipe ..........................   Passed    0.02 sec");
        kept.Clock.Advance(TimeSpan.FromSeconds(5));

        var state = kept.States.Read(kept.Directory);

        Assert.Equal((RunStanding.Running, "test", 45d), (state.State, state.Command, state.For.Seconds));
        Assert.Equal(["native Running", "arm OnAHost", "queued Admitting", "win Ended"], state.Legs.Select(leg => $"{leg.Leg} {leg.State}"));
        Assert.Equal(
            [
                $"run {Run.Value}: test, running for 45s (pid {Environment.ProcessId})",
                "native  running",
                "  tests: 1 passed, 0 failed, 0 skipped, of 3",
                "  now: net.Retry for 35s",
                $"  test running for 35s, log '{test.Log}'",
                "    last: 1/3 Test #2: io.Pipe ..........................   Passed    0.02 sec (line 4, 5s ago)",
                $"arm  running on ssh pi: run {Run.Value} in '~/repo'",
                $"  untold: its phases are kept by ssh pi, which ran them: 'dssharness read-run-state {Run.Value} --hosts' reads them there",
                "queued  waiting for its machine",
                "  waiting: in its machine's queue, behind local/them",
                "win  skipped-unavailable in 0s: no host",
                $"records: {kept.Directory}",
            ],
            RunStateReports.Lines(state, path => path));
    }

    /// <summary>
    /// The JSON answer holds each thing once: one test phase's counts are its leg's, a reason is said once with every count it
    /// is of, and what is null is left out.
    /// </summary>
    [Fact]
    public async Task TheJsonAnswer_SaysEachThingOnce_AndWhatIsUntoldWithWhy()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false)]);

        var test = kept.Begin("native", "test", LegTestsRun.Whole, "dotnet-test");

        test.Write("Failed Net.Parse.Empty [12 ms]");

        var leg = RunStateReports.Node(kept.States.Read(kept.Directory), _ => "shown")["legs"]![0]!.AsObject();
        var phase = leg["phases"]![0]!.AsObject();

        Assert.Equal(["leg", "state", "tests", "phases"], leg.Select(member => member.Key));
        Assert.Equal(["phase", "state", "seconds", "last", "log"], phase.Select(member => member.Key));
        Assert.Equal("shown", phase["log"]!.GetValue<string>());
        Assert.All(
            leg["tests"]!["untold"]!.AsArray().GroupBy(why => why!["why"]!.GetValue<string>(), StringComparer.Ordinal),
            reason => Assert.Single(reason));
        Assert.Contains("current", leg["tests"]!["untold"]!.AsArray().SelectMany(why => why!["of"]!.AsArray()).Select(of => of!.GetValue<string>()));
    }

    /// <summary>
    /// Shards' counts are added, ended and running alike; how many there are in all is told once every one dealt has begun; the
    /// whole command run once more is counted in none.
    /// </summary>
    [Fact]
    public async Task ShardsAreAdded_AndTheTotalIsUntoldUntilEachHasBegun()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false)]);

        var one = kept.Begin("native", "test.s1of2", LegTestsRun.Shard, "ctest");

        one.Write("1/1 Test #1: a ..........................   Passed    0.02 sec");
        one.End(0);

        var begun = Assert.Single(kept.States.Read(kept.Directory).Legs);

        var two = kept.Begin("native", "test.s2of2", LegTestsRun.Shard, "ctest");

        two.Write("1/2 Test #1: b ..........................***Failed    0.02 sec");

        var running = Assert.Single(kept.States.Read(kept.Directory).Legs);

        two.Write("2/2 Test #2: c ..........................   Passed    0.02 sec");
        two.End(8);

        var whole = kept.Begin("native", "test.whole", LegTestsRun.Again, "ctest");

        whole.Write("1/3 Test #1: a ..........................   Passed    0.02 sec");
        whole.End(0);
        kept.Log.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Detail = "1 test failed", Duration = TimeSpan.FromSeconds(3) });

        var ended = Assert.Single(kept.States.Read(kept.Directory).Legs);

        Assert.Equal((1L, null), (begun.Tests!.Passed, begun.Tests.Total));
        Assert.Equal("1 of the 2 process(es) its shards run in began, with 1 test(s)", begun.Tests.Untold["total"]);
        Assert.Equal((1L, 1L, 0L, 3L), (running.Tests!.Passed, running.Tests.Failed, running.Tests.Skipped, running.Tests.Total));
        Assert.Equal(["test.s2of2"], running.Phases.Select(phase => phase.Phase));
        Assert.Equal((2L, 1L, 0L, 3L), (ended.Tests!.Passed, ended.Tests.Failed, ended.Tests.Skipped, ended.Tests.Total));
        Assert.Equal(["test.s1of2", "test.s2of2", "test.whole"], ended.Phases.Select(phase => phase.Phase));
    }

    /// <summary>
    /// Why the time of a test that runs is untold is said of that test alone, and once for them all where it is every one's. Red
    /// where each is given every other's reason.
    /// </summary>
    [Theory]
    [InlineData("one", "two")]
    [InlineData("one", "one")]
    public void TheUntoldTimeOfARunningTest_IsSaidWithItsOwnReason(string first, string second)
    {
        var tests = new TestCounts(0, 0, 0, null, null, [new("a", 1, new PhaseSpan(null, first), "test.s1of2"), new("b", 1, new PhaseSpan(null, second), "test.s2of2")], new Dictionary<string, string>());
        var leg = new LegState { Leg = "native", State = LegStanding.Running, Tests = tests, Phases = [] };
        var state = new RunState { Run = Run.Value, RunDirectory = "there", State = RunStanding.Abandoned, For = new PhaseSpan(null, "gone"), Legs = [leg] };
        var node = RunStateReports.Node(state, path => path)["legs"]![0]!["tests"]!;

        Assert.Equal([$"  now: a for a time untold: {first}", $"  now: b for a time untold: {second}"], RunStateReports.Lines(state, path => path).Where(line => line.StartsWith("  now:", StringComparison.Ordinal)));
        Assert.Equal(first == second, node["untold"] is not null);
        Assert.Equal(first != second, node["current"]![0]!["untold"] is not null);
    }

    /// <summary>
    /// A leg that ended, or whose run was ended, with a shard that never began - refused its slot, or stopped as it waited for
    /// it - tells what its others came to, and never their number as how many tests it has. Red where the total is told once
    /// the leg is over.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegWithAShardThatNeverBegan_TellsNoTotal(bool ended)
    {
        using var kept = new Kept();

        await kept.ClaimAsync(gone: !ended);
        kept.Log.Placed([new("native", false)]);

        var one = kept.Begin("native", "test.s1of2", LegTestsRun.Shard, "ctest");

        one.Write("1/1 Test #1: a ..........................   Passed    0.02 sec");
        one.End(0);

        if (ended)
        {
            kept.Log.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.NotAdmitted, Detail = "s2of2: no slot" });
        }

        var tests = Assert.Single(kept.States.Read(kept.Directory).Legs).Tests!;

        Assert.Equal((1L, 0L, null), (tests.Passed, tests.Failed, tests.Total));
        Assert.Equal("1 of the 2 process(es) its shards run in began, with 1 test(s)", tests.Untold["total"]);
    }

    /// <summary>
    /// A test phase that ended is counted by the result files it left, and by its log where one of them could not be read whole
    /// or they are of several forms, each of which may name every test.
    /// </summary>
    [Theory]
    [InlineData("whole", 2, 1)]
    [InlineData("cut", 1, 0)]
    [InlineData("two forms", 1, 0)]
    public async Task AnEndedPhasesTests_AreItsReports_ElseItsLogs(string reports, int passed, int failed)
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false)]);

        const string JUnit = """<testsuite><testcase name="a"/><testcase name="b"/><testcase name="c"><failure message="no"/></testcase></testsuite>""";
        const string Jest = """{"numTotalTests":1,"testResults":[{"name":"/t/a.test.js","status":"passed","assertionResults":[{"fullName":"a","title":"a","ancestorTitles":[],"status":"passed"}]}]}""";
        List<string> files = [kept.Write("native/results/test/junit.xml", reports == "cut" ? JUnit[..^20] : JUnit)];

        if (reports == "two forms")
        {
            files.Add(kept.Write("native/results/test/jest.json", Jest));
        }

        var test = kept.Begin("native", "test", LegTestsRun.Whole, "ctest", () => files);

        test.Write("1/1 Test #1: a ..........................   Passed    0.02 sec");
        test.End(0);
        kept.Log.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed });

        var tests = Assert.Single(kept.States.Read(kept.Directory).Legs).Tests!;

        Assert.Equal((passed, failed), (tests.Passed, tests.Failed));
    }

    /// <summary>
    /// A report of a phase whose program died is no more whole than its log: it holds the tests that ended, and not the one
    /// the program died in. How many failed, and how many there are, is untold, by the log's own word where it says so -
    /// a test host that crashed - and by the exit where nothing here reads the runner's console; and the log's counts stand
    /// where it names every test that ran. A log a test printed a run into tells no count, and the report stands but where
    /// the exit says more. Red where the report's tests are taken for all of them.
    /// </summary>
    [Theory]
    [InlineData("dotnet-test", "The active test run was aborted. Reason: Test host process crashed", 1, "2 passed, untold failed, of untold: dotnet test says a run of its was cut short")]
    [InlineData("gcc", "Fatal Python error: Segmentation fault", 139, "2 passed, untold failed, of untold: its program ended 139, and its report names no test that failed")]
    [InlineData("gcc", "2 passed", 0, "2 passed, 0 failed, of 2: ")]
    [InlineData("ctest", "    Start 1: a", 1, "0 passed, 1 failed, of untold: ")]
    [InlineData(
        "gtest",
        "[==========] Running 2 tests from 1 test suite.\n[ RUN      ] S.A\n[==========] Running 2 tests from 1 test suite.\n[ RUN      ] T.A\n[       OK ] T.A (0 ms)\n[ RUN      ] T.B\n"
            + "[       OK ] T.B (0 ms)\n[==========] 2 tests from 1 test suite ran. (0 ms total)\n[  PASSED  ] 2 tests.",
        0,
        "2 passed, untold failed, of untold: a GoogleTest program died in a test, with no word of its end")]
    [InlineData(
        "gtest",
        "[==========] Running 2 tests from 1 test suite.\n[ RUN      ] S.A\n[==========] 1 test from 1 test suite ran. (0 ms total)\n[  PASSED  ] 1 test.\n[       OK ] S.A (1 ms)\n"
            + "[ RUN      ] S.B\n[       OK ] S.B (0 ms)\n[==========] 2 tests from 1 test suite ran. (1 ms total)\n[  PASSED  ] 2 tests.",
        0,
        "2 passed, 0 failed, of 2: ")]
    [InlineData("go-panic", "=== RUN   TestRuns\nok  \texample.com/inner\t0.002s", 0, "2 passed, 0 failed, of 2: ")]
    [InlineData("go-panic", "=== RUN   TestRuns\nok  \texample.com/inner\t0.002s", 1, "2 passed, untold failed, of untold: its program ended 1, and its report names no test that failed")]
    public async Task AReportOfAPhaseThatDied_IsNoMoreWholeThanItsLog(string parser, string printed, int exit, string counts)
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false)]);

        var report = kept.Write("native/results/test/junit.xml", """<testsuite><testcase name="a"/><testcase name="b"/></testsuite>""");
        var test = kept.Begin("native", "test", LegTestsRun.Whole, parser, () => [report]);

        test.Write(printed);
        test.End(exit);
        kept.Log.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.Failed });

        var tests = Assert.Single(kept.States.Read(kept.Directory).Legs).Tests!;

        Assert.Equal(counts, $"{tests.Passed} passed, {tests.Failed?.ToString() ?? "untold"} failed, of {tests.Total?.ToString() ?? "untold"}: {tests.Untold.GetValueOrDefault("failed")}");
    }

    /// <summary>
    /// What closes the log of a phase that is over is its runner's line, and none the program printed; while the phase runs, a
    /// line of that form is the program's. A phase that ended well and ran no tests is said with no reading of its log.
    /// </summary>
    [Fact]
    public async Task ThePhasesLastLine_IsItsPrograms_NeverTheRunnersOwn()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false)]);

        var configure = kept.Begin("native", "configure", null, "gcc");

        configure.Write("fine");
        configure.End(0);

        var build = kept.Begin("native", "build", null, "gcc");

        build.Write("[1/2] Building a.o");
        build.Write("# exit 0 after 00:00:01.0000000");

        var running = Assert.Single(Assert.Single(kept.States.Read(kept.Directory).Legs).Phases);

        build.Write("[2/2] \u001b[31mBuilding b.o\u001b[0m");
        build.Write("  ");
        build.End(1);
        kept.Log.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.Failed });

        var ended = Assert.Single(kept.States.Read(kept.Directory).Legs).Phases;

        Assert.Equal("# exit 0 after 00:00:01.0000000", running.Last!.Text);
        Assert.Null(running.Tests);
        Assert.Equal([null, "[2/2] Building b.o"], ended.Select(phase => phase.Last?.Text));
        Assert.Equal([0, 1], ended.Select(phase => phase.ExitCode));
    }

    /// <summary>
    /// A run whose dispatcher has gone with no end written is abandoned: what was open is unfinished, no time is measured to
    /// now, and nothing its dispatcher left is touched.
    /// </summary>
    [Fact]
    public async Task ARunWhoseDispatcherHasGone_IsAbandoned_AndNothingItLeftIsTouched()
    {
        using var kept = new Kept();

        await kept.ClaimAsync(gone: true);
        kept.Log.Placed([new("native", false)]);
        kept.Begin("native", "test", LegTestsRun.Whole, "ctest").Write("    Start 1: net.Retry");

        var state = kept.States.Read(kept.Directory);
        var leg = Assert.Single(state.Legs);
        var phase = Assert.Single(leg.Phases);

        Assert.Equal((RunStanding.Abandoned, false, LegStanding.Unfinished, PhaseStanding.Unfinished), (state.State, state.Dispatcher!.Stands, leg.State, phase.State));
        Assert.Equal("its dispatcher ended without writing how the run ended", state.For.Untold);
        Assert.Equal(("what wrote its log ended before it wrote how the phase ended", null), (phase.For.Untold, phase.Last!.Ago.Seconds));
        Assert.Equal(["net.Retry"], leg.Tests!.Current!.Select(test => test.Test));
        Assert.Equal((0L, 0L), (leg.Tests.Passed, leg.Tests.Failed));
        Assert.True(File.Exists(LogOwnership.OwnerFile(kept.Directory)));
    }

    /// <summary>
    /// A leg a stop left with no line says how far it had come by then: how many of its tests had ended, which were red, named
    /// once each, and which ran - which is no red one, for the stop ended it. What its runner does not say is untold, never 0,
    /// and none is said to have passed. Red where the test that ran is counted among those that failed.
    /// </summary>
    /// <param name="parser">What the log is read by.</param>
    /// <param name="printed">What the tests had printed, by line.</param>
    /// <param name="said">What is said of the leg.</param>
    [Theory]
    [InlineData("ctest", "    Start 1: a|1/3 Test #1: a ....   Passed    0.02 sec|    Start 2: b", "1 test(s) had ended of 3; none red by then; running: b")]
    [InlineData("ctest", "    Start 1: a|1/3 Test #1: a ....***Failed    0.02 sec|    Start 2: b", "1 test(s) had ended of 3; 1 red by then: a; running: b")]
    [InlineData("gtest", "[ RUN      ] S.A|[       OK ] S.A (0 ms)|[ RUN      ] S.B", "1 test(s) had ended; none red by then; running: S.B")]
    [InlineData("dotnet-test", "running... 412 completed, 0 failed | active: 2 tests running", "412 test(s) had ended; none red by then")]
    [InlineData("dotnet-test", "failed A.B (2ms)|  no|running... 412 completed, 3 failed | active: 2 tests running", "412 test(s) had ended; 3 red by then: A.B")]
    [InlineData("dotnet-test", "running... 1 completed, 0 failed | active: x|failed A.B (2ms)|  no|failed A.C (2ms)|  no", "2 test(s) had ended; 2 red by then: A.B, A.C")]
    [InlineData("dotnet-test", "  A.dll", "how many of its tests had ended is untold: its output holds no test as dotnet test prints one, so far; none printed as red by then")]
    public async Task ALegAStopLeft_SaysHowFarItHadCome_AndTheTestThatRanIsNoRedOne(string parser, string printed, string said)
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false)]);

        var test = kept.Begin("native", "test", LegTestsRun.Whole, parser);

        foreach (var line in printed.Split('|', StringSplitOptions.None).Aggregate(new List<string>(), Joined))
        {
            test.Write(line);
        }

        kept.Clock.Advance(TimeSpan.FromSeconds(1203));
        test.Cut();
        kept.Log.End(HarnessExit.Cancelled, "the run was cancelled", unfinished: ["native"]);

        var state = kept.States.Read(kept.Directory);
        var leg = Assert.Single(state.Legs);

        Assert.Equal((LegStanding.Unfinished, null), (leg.State, leg.Verdict));
        Assert.Equal([$"native: stopped after 20m03s in test: {said}; log '{test.Log}'"], RunStateReports.LeftUnfinished(state, path => path));
        Assert.Contains($"native  unfinished: stopped after 20m03s in test: {said}", RunStateReports.Lines(state, path => path));

        // The bar a line of the runner's own holds before what is active is no end of a line.
        static List<string> Joined(List<string> lines, string next)
        {
            if (next.StartsWith(" active: ", StringComparison.Ordinal))
            {
                lines[^1] = $"{lines[^1]}|{next}";
            }
            else
            {
                lines.Add(next);
            }

            return lines;
        }
    }

    /// <summary>A leg stopped before anything of it began, between its phases, and as it built, says so.</summary>
    [Fact]
    public async Task ALegStoppedBeforeItsTests_SaysWhatItWasIn()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("waited", false), new("between", false), new("built", false)]);
        kept.Begin("between", "configure", null, "gcc").End(0);

        var build = kept.Begin("built", "build", null, "gcc");

        kept.Clock.Advance(TimeSpan.FromSeconds(5));
        build.Cut();
        kept.Log.End(HarnessExit.Cancelled, "the run was cancelled", unfinished: ["waited", "between", "built"]);

        Assert.Equal(
            [
                "waited: stopped before any of its work began",
                "between: stopped after its configure, with none of its phases open",
                $"built: stopped after 5s in build; log '{build.Log}'",
            ],
            RunStateReports.LeftUnfinished(kept.States.Read(kept.Directory), path => path));
    }

    /// <summary>A run killed before it kept a line of its record, its owner file left standing for a process that has gone, is abandoned. Red where it is told ended.</summary>
    [Fact]
    public async Task ARunKilledWithNoRecord_ItsOwnerFileLeft_IsAbandoned()
    {
        using var kept = new Kept();

        await kept.ClaimAsync(gone: true);
        kept.Log.Dispose();
        File.Delete(RunLog.FileOf(kept.Directory));

        var state = kept.States.Read(kept.Directory);

        Assert.Equal((RunStanding.Abandoned, false), (state.State, state.Dispatcher!.Stands));
        Assert.Equal([RunStates.NoRecord], state.Untold);
    }

    /// <summary>
    /// A leg whose host named no run before it ended - its copy held by another run, its sync failed - is said so: nothing of
    /// it is kept there, and the host is not asked. Red where its phases are said to be kept by its host.
    /// </summary>
    [Fact]
    public async Task AHostsLegThatEndedBeforeAnyRunBeganThere_IsSaidSo_AndItsHostIsNotAsked()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("arm", true) { Host = "ssh pi" }]);
        kept.Log.Ended(new LegEntry { Leg = "arm", Verdict = LegVerdict.Failed, Detail = "its sync failed" });

        var outcome = await kept.Service.ReadAsync(new RunStateRequest(kept.Tree, Run.Value) { Hosts = true }, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains("  untold: ssh pi named no run of it before it ended, so no phase of it is known to have begun there", outcome.Data);
        Assert.DoesNotContain(outcome.Data, line => line.Contains("--hosts", StringComparison.Ordinal));
        Assert.Empty(kept.Asked);
    }

    /// <summary>
    /// A run that ended says the code and the line it ended on, its verdict and each leg's; a leg a host ran, how many tests its
    /// line counted, and where the rest is kept.
    /// </summary>
    [Fact]
    public void ARunThatEnded_SaysWhatItCameTo()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("arm", true) { Host = "ssh pi" }]);
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Run, "~/repo");
        kept.Log.Ended(new LegEntry { Leg = "arm", Verdict = LegVerdict.Passed, TestCount = 12, Duration = TimeSpan.FromSeconds(75) });
        kept.Clock.Advance(TimeSpan.FromSeconds(80));
        kept.Log.End(0, "PASS", LegVerdict.Passed);

        Assert.Equal(
            [
                $"run {Run.Value}: test, ended passed, exit 0 after 1m20s: PASS",
                "arm  passed on ssh pi in 1m15s: 12 tests",
                "  tests: of 12; passed, failed and skipped untold: its results are kept by ssh pi, which ran them",
                $"  untold: its phases are kept by ssh pi, which ran them: 'dssharness read-run-state {Run.Value} --hosts' reads them there",
                $"records: {kept.Directory}",
            ],
            RunStateReports.Lines(kept.States.Read(kept.Directory), path => path));
    }

    /// <summary>A file of one phase's that has gone leaves that phase untold, with why, and every other thing told.</summary>
    [Fact]
    public async Task APhaseWhoseFilesHaveGone_IsUntoldWithWhy()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false), new("arm", false)]);

        var gone = kept.Begin("native", "test", LegTestsRun.Whole, "ctest");
        var unstamped = kept.Begin("arm", "test", LegTestsRun.Whole, "ctest", stamped: false);

        unstamped.Write("    Start 1: net.Retry");
        gone.Write("    Start 1: net.Retry");
        gone.Close();
        File.Delete(gone.Log);

        var legs = kept.States.Read(kept.Directory).Legs;

        Assert.Equal(["its log is not there"], legs[0].Phases[0].Untold);
        Assert.Equal("its log is not there", legs[0].Tests!.Untold["passed"]);
        Assert.Equal((null, "its stamp record could not be made"), (legs[1].Tests!.Current![0].For.Seconds, legs[1].Tests!.Current![0].For.Untold));
        Assert.Equal("net.Retry", legs[1].Tests!.Current![0].Test);
    }

    /// <summary>
    /// A run that is not there is refused, and a leg it does not tell of is a usage error naming those it does; asked for some
    /// legs, it tells of those alone; a run that kept no record says so.
    /// </summary>
    [Fact]
    public void ARunNotThere_AndALegItDoesNotTellOf_AreRefusedEachInItsCode()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("native", false), new("arm", false)]);

        var none = Assert.Throws<HarnessException>(() => kept.States.Read(Path.Combine(Path.GetDirectoryName(kept.Directory)!, "20260930-163214-ffffffff")));
        var unknown = Assert.Throws<HarnessException>(() => kept.States.Read(kept.Directory, ["native", "win"]));
        var recordless = Path.Combine(Path.GetDirectoryName(kept.Directory)!, "20260930-163214-aaaaaaaa");

        Directory.CreateDirectory(recordless);

        Assert.Equal(HarnessExit.Refused, none.ExitCode);
        Assert.StartsWith("There is no run '20260930-163214-ffffffff' here: ", none.Message, StringComparison.Ordinal);
        Assert.Equal((HarnessExit.UsageError, $"Run '{Run.Value}' tells of no leg 'win': its legs are native and arm."), (unknown.ExitCode, unknown.Message));
        Assert.Equal(["arm"], kept.States.Read(kept.Directory, ["arm"]).Legs.Select(leg => leg.Leg));
        // Neither a record nor an owner file: nothing says whether it ended by itself or was killed.
        var left = kept.States.Read(recordless);
        var node = RunStateReports.Node(left, path => path);

        Assert.Equal((RunStanding.Ended, RunStates.NoRecord, RunStates.NothingLeft), (left.State, Assert.Single(left.Untold), left.EndUntold));
        Assert.Equal($"run 20260930-163214-aaaaaaaa: how it ended is untold: {RunStates.NothingLeft}", RunStateReports.Line(left));
        Assert.Equal(("runExitCode", RunStates.NothingLeft), (node["untold"]![0]!["of"]![0]!.GetValue<string>(), node["untold"]![0]!["why"]!.GetValue<string>()));
    }

    /// <summary>
    /// <c>read-run-state</c> reads a record raw: the run's own as JSON values, a phase's log as its lines, each read on from
    /// where the last reading ended; and what goes together, or names nothing, is a usage error before anything is read.
    /// </summary>
    [Fact]
    public async Task TheCommand_ReadsARecordRaw_OnFromWhereTheLastReadingEnded()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("native", false)]);

        var build = kept.Begin("native", "build", null, "gcc");

        build.Write("one");

        var request = new RunStateRequest(kept.Tree, Run.Value) { Raw = RunStateService.RawLog, Phase = "native/build", Json = true };
        var first = await Raw(request);

        build.Write("two");
        build.Write("three");

        var then = await Raw(request with { From = first["next"]!.GetValue<string>(), Lines = 1 });
        var own = await Raw(new RunStateRequest(kept.Tree, Run.Value) { Raw = RunStateService.RawRun, Json = true });
        var lines = await kept.Service.ReadAsync(request with { Json = false }, Token);

        Assert.Equal("one", first["lines"]!.AsArray()[^1]!.GetValue<string>());
        Assert.Equal(["two"], then["lines"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.True(then["more"]!.GetValue<bool>());
        Assert.Equal(["Began", "Placed", "Phase"], own["lines"]!.AsArray().Select(line => line!["kind"]!.GetValue<string>()));
        Assert.Equal(["one", "two", "three"], lines.Data.TakeLast(3));

        // A line a power loss damaged is given as the text it is, as a reading of a record as it was written must.
        var damaged = Path.Combine(kept.Directory, "..", "20260930-163214-bbbbbbbb");

        Directory.CreateDirectory(damaged);
        File.WriteAllText(RunLog.FileOf(damaged), "{\"kind\":\"Began\"}\n\0\0\n");

        var read = await Raw(new RunStateRequest(kept.Tree, "20260930-163214-bbbbbbbb") { Raw = RunStateService.RawRun, Json = true });

        Assert.Equal(["Began", "\0\0"], read["lines"]!.AsArray().Select(line => line is JsonObject held ? held["kind"]!.GetValue<string>() : line!.GetValue<string>()));
        Assert.EndsWith($": read on with --from {(await Raw(request))["next"]}", lines.Message, StringComparison.Ordinal);

        foreach (var (asked, why) in new (RunStateRequest, string)[]
        {
            (new(kept.Tree, "r1"), "'r1' is no run: "),
            (new(kept.Tree, Run.Value) { From = "0" }, "'--from' and '--lines' go with '--raw'."),
            (new(kept.Tree, Run.Value) { Raw = "log" }, "'--raw log' and '--phase <leg>/<phase>' go together."),
            (new(kept.Tree, Run.Value) { Raw = "run", Phase = "native/build" }, "'--raw log' and '--phase <leg>/<phase>' go together."),
            (new(kept.Tree, Run.Value) { Raw = "ledger" }, "'--raw ledger' is none of what is read raw: run, log, affected."),
            (new(kept.Tree, Run.Value) { Raw = "run", Legs = ["native"] }, "'--legs' goes with no '--raw' but affected: "),
            (new(kept.Tree, Run.Value) { Raw = "run", Lines = 0 }, "'--lines' is 1 or more."),
            (new(kept.Tree, Run.Value) { Legs = ["a b"] }, "'a b' names no leg: "),
            (new(kept.Tree, Run.Value) { Raw = "log", Phase = "native/test" }, $"Run '{Run.Value}' tells of no phase 'native/test': it tells of native/build."),
        })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => kept.Service.ReadAsync(asked, Token));

            Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
            Assert.StartsWith(why, refused.Message, StringComparison.Ordinal);
        }

        async Task<JsonObject> Raw(RunStateRequest asked)
        {
            var outcome = await kept.Service.ReadAsync(asked, Token);

            Assert.True(outcome.Quiet);

            return JsonNode.Parse(Assert.Single(outcome.Data))!["raw"]!.AsObject();
        }
    }

    /// <summary>
    /// <c>--hosts</c> asks each host of its own run of a leg, by the same command there, in the tree and of the run the record
    /// names, and gives its answer under the leg: in JSON as it came, and in lines in the words this machine says its own in.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hosts_AreAskedOfTheirOwnRuns_ByTheSameCommandThere(bool json)
    {
        using var theirs = new Kept();
        using var kept = new Kept();

        // What a host answers, written there by this same command.
        await theirs.ClaimAsync();
        theirs.Log.Placed([new("arm", false)]);

        var test = theirs.Begin("arm", "test", LegTestsRun.Whole, "ctest");

        test.Write("    Start 1: net.Retry");
        theirs.Clock.Advance(TimeSpan.FromSeconds(9));

        var there = await theirs.Service.ReadAsync(new RunStateRequest(theirs.Tree, Run.Value) { Json = true }, Token);
        var said = await theirs.Service.ReadAsync(new RunStateRequest(theirs.Tree, Run.Value), Token);

        kept.Log.Placed([new("native", false), new("arm", true) { Host = "ssh pi" }]);
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Theirs, "~/repo");
        kept.Log.End(0, "PASS", LegVerdict.Passed);
        kept.Answers = command =>
        {
            ScriptedHostCommands.Answer(command, Assert.Single(there.Data));

            return HostResults.Finished(command, HarnessExit.Success);
        };

        var outcome = await kept.Service.ReadAsync(new RunStateRequest(kept.Tree, Run.Value) { Hosts = true, Json = json }, Token);
        var asked = Assert.Single(kept.Asked);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("~/repo", asked.Directory);
        Assert.Equal([RunStateService.CommandName, Theirs.Value, "--legs", "arm", "--json"], asked.Arguments);

        if (json)
        {
            var arm = JsonNode.Parse(Assert.Single(outcome.Data))!["run"]!["legs"]![1]!.AsObject();

            Assert.Equal("net.Retry", arm["there"]!["legs"]![0]!["tests"]!["current"]![0]!["test"]!.GetValue<string>());
            Assert.False(arm.ContainsKey("untold"));
        }
        else
        {
            Assert.Contains("  now: net.Retry for 9s", said.Data);

            // Its host's run has not ended, so nothing says that the leg was stopped there.
            Assert.Contains("arm  unfinished on ssh pi: this run ended with no line of it, and its host's run of it goes on there", outcome.Data);
            Assert.Equal([.. said.Data.Select(line => $"  {line}")], outcome.Data.SkipLast(1).TakeLast(said.Data.Count));
        }
    }

    /// <summary>
    /// Of a run that was killed, <c>--hosts</c> tells how far the leg a host ran had come, and names the command that reads its
    /// log there: the reading itself copies nothing here. Red where the log is left for whoever reads to look for.
    /// </summary>
    [Fact]
    public async Task ARunKilledWhileAHostRanItsLeg_IsAskedOfTheHost_AndTheLogsCommandIsNamed()
    {
        using var theirs = new Kept();
        using var kept = new Kept();

        await theirs.ClaimAsync();
        theirs.Log.Placed([new("arm", false)]);

        var test = theirs.Begin("arm", "test", LegTestsRun.Whole, "dotnet-test");

        test.Write("running... 412 completed, 0 failed | active: 2 tests running");
        test.Cut();
        theirs.Log.End(HarnessExit.Cancelled, "the run was cancelled", unfinished: ["arm"]);

        var there = await theirs.Service.ReadAsync(new RunStateRequest(theirs.Tree, Run.Value) { Json = true }, Token);

        await kept.ClaimAsync(gone: true);
        kept.Log.Placed([new("arm", true) { Host = "ssh pi" }]);
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Theirs, "~/repo");
        kept.Answers = command =>
        {
            ScriptedHostCommands.Answer(command, Assert.Single(there.Data));

            return HostResults.Finished(command, HarnessExit.Success);
        };

        var before = Directory.EnumerateFileSystemEntries(kept.Directory, "*", SearchOption.AllDirectories).Order().ToList();
        var outcome = await kept.Service.ReadAsync(new RunStateRequest(kept.Tree, Run.Value) { Hosts = true }, Token);

        Assert.Contains("arm  unfinished on ssh pi: stopped after 0s in test: 412 test(s) had ended; none red by then", outcome.Data);
        Assert.Contains($"  read its log there: dssharness read-run-state {Run.Value} --raw log --phase \"arm/test\" --hosts", outcome.Data);
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(kept.Directory, "*", SearchOption.AllDirectories).Order());
    }

    /// <summary>The command's document as a host writes it where it stops, holding <paramref name="code"/> and <paramref name="summary"/>.</summary>
    private static string StoppedThere(int code, string summary) => RunStateReports.Document(code, summary);

    /// <summary>
    /// A host that is not reached, or whose build has no such command, leaves the rest told, that leg untold with why, in the
    /// code of a host that did not answer; one that answers why it tells nothing is told in its own words, and in its own code.
    /// Another build is told by the shape of what it answers, and never where the connection was lost as the command ended and its document arrived cut; one that
    /// arrived whole is read all the same. Red where it is told by the code, or a host's failure is success.
    /// </summary>
    [Theory]
    [InlineData("unreached", 0, HarnessExit.HostUnavailable, "ssh pi cannot be asked: no route to it")]
    [InlineData("another document", HarnessExit.UsageError, HarnessExit.HostUnavailable, "ssh pi gave no answer this build reads (exit 10): its DssHarness is another build, which may not have 'read-run-state'")]
    [InlineData("words", 0, HarnessExit.HostUnavailable, "ssh pi gave no answer this build reads (exit 0): its DssHarness is another build, which may not have 'read-run-state'")]
    [InlineData("cut", 0, HarnessExit.HostUnavailable, "ssh pi: the connection was lost as the command ended there, so the end of what it printed may be missing here, and what arrived of its answer is not the whole of it: ask again")]
    [InlineData("whole, then lost", HarnessExit.Refused, HarnessExit.Refused, "ssh pi answered, exit 13: Run 'x' tells of no leg 'arm': it tells of none")]
    [InlineData("document", HarnessExit.UsageError, HarnessExit.UsageError, "ssh pi answered, exit 10: Run 'x' tells of no leg 'arm': it tells of none")]
    [InlineData("document", HarnessExit.Refused, HarnessExit.Refused, "ssh pi answered, exit 13: Run 'x' tells of no leg 'arm': it tells of none")]
    [InlineData("document", HarnessExit.FileFailed, HarnessExit.FileFailed, "ssh pi answered, exit 16: Run 'x' tells of no leg 'arm': it tells of none")]
    [InlineData("document", HarnessExit.InternalError, HarnessExit.InternalError, "ssh pi answered, exit 70: Run 'x' tells of no leg 'arm': it tells of none")]
    [InlineData("error", HarnessExit.Refused, HarnessExit.Refused, "ssh pi answered, exit 13: read-run-state: FAIL - no such directory")]
    public async Task AHostThatTellsNothing_LeavesTheRestTold_InItsOwnCode(string how, int there, int code, string why)
    {
        using var kept = new Kept();

        kept.Log.Placed([new("arm", true) { Host = "ssh pi" }]);
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Theirs, "~/repo");
        kept.Reached = how != "unreached";
        kept.Answers = command =>
        {
            if (how == "error")
            {
                command.OnErrorLine?.Invoke("read-run-state: FAIL - no such directory.");
            }
            else
            {
                ScriptedHostCommands.Answer(command, how switch
                {
                    "cut" => """{"exitCode":0,"summary":"1 line(s)","run":{"id":""",
                    "document" or "whole, then lost" => StoppedThere(there, "Run 'x' tells of no leg 'arm': it tells of none."),
                    "another document" => """{"exitCode":10,"summary":"'read-run-state' was not matched.","legs":[]}""",
                    _ => "no document",
                });
            }

            var finished = HostResults.Finished(command, there);

            return how is "cut" or "whole, then lost" ? HostResults.Lost(command) : finished;
        };

        var request = new RunStateRequest(kept.Tree, Run.Value) { Hosts = true, Json = true };
        var state = await kept.Service.ReadAsync(request, Token);
        var raw = await kept.Service.ReadAsync(request with { Raw = RunStateService.RawLog, Phase = "arm/test" }, Token);
        var document = JsonNode.Parse(Assert.Single(state.Data))!;
        var stopped = JsonNode.Parse(Assert.Single(raw.Data))!;

        Assert.Equal((code, code), (state.ExitCode, document["exitCode"]!.GetValue<int>()));
        Assert.Equal(why, document["run"]!["legs"]![0]!["untold"]![0]!["why"]!.GetValue<string>());
        Assert.EndsWith(why, state.Message, StringComparison.Ordinal);
        Assert.Equal((code, code, why, why), (raw.ExitCode, stopped["exitCode"]!.GetValue<int>(), raw.Message, stopped["summary"]!.GetValue<string>()));
        Assert.Null(stopped["raw"]);
    }

    /// <summary>
    /// A control character in a phase's log - what an agent's program printed among it - is shown as its escape, of a log read here
    /// and of one a host keeps, so it steers no terminal; the document holds it as it was written.
    /// </summary>
    [Fact]
    public async Task AControlCharacterOfALog_IsShownAsItsEscape_HereAndFromAHost_AndHeldByTheDocument()
    {
        const string Said = "\u001b[2Jgone\u0007";
        using var kept = new Kept();
        kept.Log.Placed([new("native", false), new("arm", true) { Host = "ssh pi" }]);
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Theirs, "~/repo");
        kept.Begin("native", "build", null, "gcc").Write(Said);
        kept.Answers = command =>
        {
            ScriptedHostCommands.Answer(command, """{"exitCode":0,"summary":"1 line(s)","run":null,"raw":{"file":"~/repo/test.log","first":7,"lines":["\u001b[2Jgone\u0007"],"next":"n","more":false}}""");

            return HostResults.Finished(command, HarnessExit.Success);
        };
        var here = new RunStateRequest(kept.Tree, Run.Value) { Raw = RunStateService.RawLog, Phase = "native/build" };
        var there = here with { Phase = "arm/test", Hosts = true };

        Assert.Equal(@"\u001b[2Jgone\u0007", (await kept.Service.ReadAsync(here, Token)).Data[^1]);
        Assert.Equal([@"\u001b[2Jgone\u0007"], (await kept.Service.ReadAsync(there, Token)).Data);

        foreach (var asked in new[] { here, there })
        {
            var document = JsonNode.Parse(Assert.Single((await kept.Service.ReadAsync(asked with { Json = true }, Token)).Data))!;

            Assert.Equal(Said, document["raw"]!["lines"]!.AsArray()[^1]!.GetValue<string>());
        }
    }

    /// <summary>With <c>--raw log --hosts</c> the log is read where the host keeps it, the cursor handed on as given.</summary>
    [Fact]
    public async Task ALogAHostKeeps_IsReadRawThere()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("native", false), new("arm", true) { Host = "ssh pi" }]);
        kept.Log.HostRunNamed("arm", HostId.Ssh("pi"), Theirs, "~/repo");
        kept.Answers = command =>
        {
            ScriptedHostCommands.Answer(command, """{"exitCode":0,"summary":"1 line(s)","run":null,"raw":{"file":"~/repo/test.log","first":7,"lines":["seven"],"next":"n","more":true}}""");

            return HostResults.Finished(command, HarnessExit.Success);
        };

        var request = new RunStateRequest(kept.Tree, Run.Value) { Raw = RunStateService.RawLog, Phase = "arm/test", From = "c", Lines = 1, Hosts = true };
        var outcome = await kept.Service.ReadAsync(request, Token);
        var elsewhere = await Assert.ThrowsAsync<HarnessException>(() => kept.Service.ReadAsync(request with { Phase = "native/test" }, Token));

        Assert.Equal([RunStateService.CommandName, Theirs.Value, "--raw", "log", "--phase", "arm/test", "--from", "c", "--lines", "1", "--json"], Assert.Single(kept.Asked).Arguments);
        Assert.Equal(["seven"], outcome.Data);
        Assert.Equal("ssh pi: 1 line(s)", outcome.Message);
        Assert.Equal(HarnessExit.UsageError, elsewhere.ExitCode);
    }

    /// <summary>The command's document has the same members where it answered, and where it stopped before it read anything; a run that failed is read with success.</summary>
    [Fact]
    public async Task TheDocument_HasTheSameMembersOnEveryExit()
    {
        using var kept = new Kept();

        kept.Log.End(HarnessExit.CommandFailed, "FAIL", LegVerdict.Failed);

        var outcome = await kept.Service.ReadAsync(new RunStateRequest(kept.Tree, Run.Value) { Json = true }, Token);
        var read = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        var stopped = JsonNode.Parse(RunStateReports.Document(HarnessExit.Refused, "no"))!.AsObject();

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["exitCode", "summary", "run", "raw"], read.Select(member => member.Key));
        Assert.Equal(read.Select(member => member.Key), stopped.Select(member => member.Key));
        Assert.Equal(HarnessExit.CommandFailed, read["run"]!["runExitCode"]!.GetValue<int>());
    }

    /// <summary>A run in a tree of its own, its record written as a run writes it, by a clock that moves when told.</summary>
    private sealed class Kept : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();
        private readonly List<Phase> _phases = [];

        public Kept()
        {
            var ownership = new LogOwnership(_harness.FileSystem, _harness.Output, _harness.Identity);

            Directory = new HarnessLayout(_temp.Path, _temp.Path).RunDirectory(Run.Value);
            System.IO.Directory.CreateDirectory(Directory);
            Ownership = ownership;
            Log = new RunLog(_harness.FileSystem, _harness.Output, Clock, "test", watch: null);
            Log.Began(Run, Directory);
            States = new RunStates(_harness.FileSystem, ownership, _harness.Identity, Clock);
            Hosts = new ScriptedHostCommands((host, command) =>
            {
                Asked.Add(JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!);

                return Answers(command);
            });

            var config = new HarnessConfig();

            config.Hosts.Ssh["pi"] = new SshHostConfig { RepositoryPath = "~/repo" };
            Service = new RunStateService(
                HostDoubles.Loader(config, _temp.Path),
                States,
                new HostRunStates(new RecordingInspector(host => Reached ? Reachable(host) : new HostReport { Host = host, Reason = "no route to it" }), Hosts, _harness.Output),
                _harness.FileSystem);
        }

        public string Tree => _temp.Path;

        public string Directory { get; }

        public ManualClock Clock { get; } = new();

        public RunLog Log { get; }

        public RunStates States { get; }

        public RunStateService Service { get; }

        /// <summary>Whether the host is reached.</summary>
        public bool Reached { get; set; } = true;

        /// <summary>What the host's DssHarness answers.</summary>
        public Func<HostCommand, ProcessResult> Answers { get; set; } = command => throw HostResults.Unexpected(command);

        /// <summary>Each request the host was sent.</summary>
        public List<HostAgentRequest> Asked { get; } = [];

        private ScriptedHostCommands Hosts { get; }

        private LogOwnership Ownership { get; }

        private static HostReport Reachable(HostId host) => new()
        {
            Host = host,
            Os = "linux",
            Processor = "aarch64",
            Session = new HostSession(
                new HostConnection { Host = host, Address = "host.invalid", User = "harness", KeyFile = "/repo/.key", KnownHostsFile = "/repo/known_hosts" },
                ".dotnet/tools/dssharness"),
        };

        /// <summary>Has this process hold the run, or one that has gone.</summary>
        public async Task ClaimAsync(bool gone = false)
        {
            if (gone)
            {
                await File.WriteAllTextAsync(
                    LogOwnership.OwnerFile(Directory),
                    System.Text.Json.JsonSerializer.Serialize(new LogOwner(Environment.MachineName, int.MaxValue - 1, Run.Value, Clock.GetUtcNow(), "a-process-that-has-gone"), JsonStateFile.Options),
                    Token);
            }
            else
            {
                Assert.True((await Ownership.ClaimAsync(Directory, Run, cancellationToken: Token)).Taken);
            }
        }

        public string Write(string file, string text)
        {
            var path = Path.Combine(Directory, file);

            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);

            return Path.GetFullPath(path);
        }

        /// <summary>Begins a phase of <paramref name="leg"/>, its header written as its runner writes one.</summary>
        public Phase Begin(string leg, string phase, LegTestsRun? tests, string parser, Func<IReadOnlyList<string>>? reports = null, bool stamped = true)
        {
            var begun = new Phase(this, leg, phase, stamped, new PhaseRequest
            {
                Leg = leg,
                Phase = phase,
                FileName = "make",
                LogFile = Path.GetFullPath(new LegRecords(Directory, leg).PhaseLog(phase)),
                Reads = [ResultParsers.Of(parser)!],
                Tests = tests is { } which ? new PhaseTests(which, reports ?? (() => []), Dealt: 2) : null,
            });

            _phases.Add(begun);

            return begun;
        }

        public void Dispose()
        {
            foreach (var phase in _phases)
            {
                phase.Close();
            }

            Log.Dispose();
            _temp.Dispose();
        }

        /// <summary>A phase of the run, its log and its stamps written as its program prints.</summary>
        internal sealed class Phase
        {
            private readonly Kept _run;
            private readonly PhaseRequest _request;
            private readonly IPhaseWatch _watch;
            private readonly FileStream _log;
            private readonly FileStream _stamps;
            private readonly TimeSpan _began;

            public Phase(Kept run, string leg, string phase, bool stamped, PhaseRequest request)
            {
                _run = run;
                _request = request;
                _watch = run.Log.PhasesOf(leg);
                _began = run.Clock.Moved;
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(request.LogFile)!);
                _log = new FileStream(request.LogFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                _stamps = new FileStream(PhaseLogs.ClockOf(request.LogFile), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                Write($"# {leg} {phase}");
                _watch.Began(request, logged: true, stamped, _log.Position);
            }

            public string Log => _request.LogFile;

            public void Write(string line)
            {
                _log.Write(Encoding.UTF8.GetBytes(line + PhaseRunner.LogLineEnding));
                _log.Flush();
                PhaseClock.Write(_stamps, _log.Position, PhaseClock.Now(_run.Clock));
                _stamps.Flush();
            }

            public void End(int exitCode)
            {
                var took = _run.Clock.Moved - _began;

                Write(PhaseExitLine.Of(exitCode, took));
                Close();
                _watch.Ended(_request, exitCode, PhaseStop.None, took);
            }

            /// <summary>The phase is ended from outside: nothing more is printed, and no exit line.</summary>
            public void Cut()
            {
                Close();
                _watch.Cut(_request);
            }

            public void Close()
            {
                _log.Dispose();
                _stamps.Dispose();
            }
        }
    }
}
