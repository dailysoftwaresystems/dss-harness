using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What a run of legs answers as text, word for word: each error once with its place and its code, why the leg failed, and
/// one way to its log. A program that reads the answer pays for every word of it, so a word more is a change these rows show.
/// </summary>
public sealed class ShortAnswerTests
{
    private const string Log = "runs/r1/native/build.log";

    /// <summary>
    /// A red build of one leg answers one line for each error and the line it ends on, however many errors there are: no table,
    /// no line of its last lines, nothing said twice. Red where any of it is said again.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(20)]
    public void ARedBuildOfOneLeg_SaysEachErrorOnce_AndEndsOnOneLine(int errors)
    {
        var report = LedgerReport.From([RedBuild("native", errors)], durationWarningFactor: 0);

        Assert.Equal(
            Enumerable.Range(1, errors).Select(at => $"d{Text(at)} src/Shop/Cart.cs({Text(at)},9) CS0103: The name 'Total{Text(at)}' does not exist"),
            report.RenderAlone(Told));
        Assert.Equal(
            "native failed after 2m11s: build exited 1. Its log: top/runs/r1/native/build.log",
            report.Closing(cancelled: false, [], HostId.Local, "runs/r1", Told));
    }

    /// <summary>
    /// A red test run of one leg answers each failure once with its place and its message, how many tests are red, and in two
    /// words that more may have failed where nothing says it did not; the long sentence of why, and the last lines printed, stand only where how the
    /// run ended shows that more did.
    /// </summary>
    [Theory]
    [InlineData(null, "1 test(s) red", new string[0])]
    [InlineData(false, "1 test(s) red, maybe more", new string[0])]
    [InlineData(true, "1 test(s) red, maybe more", new[] { "native: its run may have failed beyond the tests its reports name red: it ended 9", "native: the last 2 line(s) its phase printed", "  | Test run summary: Failed!", "  |   total: 1" })]
    public void ARedTestRunOfOneLeg_SaysEachFailureOnce_AndHowSureItIs(bool? shown, string red, string[] why)
    {
        var report = LedgerReport.From(
        [
            new LegEntry
            {
                Leg = "native",
                Verdict = LegVerdict.Failed,
                Duration = TimeSpan.FromSeconds(112),
                Detail = "test exited 2",
                LogTail = ["Test run summary: Failed!", "  total: 1"],
                TailPhase = "test",
                Digest = ResultDigest.Of([], [new TestFailure("trx", "Shop.CartTests.Adds", File: "tests/CartTests.cs", Line: 12, Message: "Assert.Equal() Failure\nExpected: 3\nActual:   9")], []),
                Red = new LegRed([new LegRedTest("Shop.CartTests.Adds")]) { Beyond = shown is { } known ? new LegRedBeyond(null, "it ended 9") { Shown = known } : null },
            },
        ],
        durationWarningFactor: 0);

        Assert.Equal(
            ["f1 Shop.CartTests.Adds (tests/CartTests.cs:12): Assert.Equal() Failure", "  | Expected: 3", "  | Actual:   9", .. why],
            report.RenderAlone(Told));
        Assert.Equal($"native failed after 1m52s: test exited 2; {red}. The run's records: top/runs/r1", report.Closing(cancelled: false, [], HostId.Local, "runs/r1", Told));
    }

    /// <summary>
    /// Several legs stand in a table, where they are compared, and below it each red leg's errors under its name, each once.
    /// </summary>
    [Fact]
    public void SeveralLegs_StandInATable_AndEachRedOneSaysItsErrorsOnce()
    {
        var report = LedgerReport.From(
            [RedBuild("native", 2), new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed, Duration = TimeSpan.FromSeconds(96) }],
            durationWarningFactor: 0);

        Assert.Equal(
            [
                "LEG     VERDICT  DURATION  DETAIL",
                "native  failed      2m11s  build exited 1",
                "wsl     passed      1m36s",
                string.Empty,
                "native:",
                "  d1 src/Shop/Cart.cs(1,9) CS0103: The name 'Total1' does not exist",
                "  d2 src/Shop/Cart.cs(2,9) CS0103: The name 'Total2' does not exist",
            ],
            report.Render(Told));
        Assert.Null(report.Closing(cancelled: false, [], null, "runs/r1", Told));
    }

    /// <summary>
    /// The closing line of one leg names the host where another machine ran it, and the run's directory where no log of a
    /// failed phase is there to name; a run stopped before its leg ended has no such line, for its legs say what became of each.
    /// </summary>
    [Fact]
    public void TheClosingLineOfOneLeg_NamesTheHostThatRanIt_AndWhereItsRecordsAre()
    {
        var passed = LedgerReport.From(
            [new LegEntry { Leg = "arm", Verdict = LegVerdict.Passed, Duration = TimeSpan.FromSeconds(60), TestCount = 412, HostRunId = RunId.Parse("20260101-000000-0a1b2c3d"), Records = "~/shop/runs/r9/arm" }],
            durationWarningFactor: 0);

        Assert.Equal("arm passed on ssh vps after 1m00s: 412 tests; runs/r1", passed.Closing(cancelled: false, [], HostId.Ssh("vps"), "runs/r1", path => path));
        Assert.Null(passed.Closing(cancelled: true, [], HostId.Ssh("vps"), "runs/r1", Told));
        Assert.Null(passed.Closing(cancelled: false, ["arm"], HostId.Ssh("vps"), "runs/r1", Told));
    }

    /// <summary>
    /// The last lines after the last failure the answer names stand wherever the test program ended with a code it does not end
    /// with for a failed test: a crash, a fatal error. Where it ended as its runner does for one, they are left out.
    /// </summary>
    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, null, false)]
    public void TheLastLines_StandWhereMoreThanTheNamedTestsFailed(bool cut, bool? beyond, bool shown)
    {
        var digest = ResultDigest.Of([], [new TestFailure("trx", "Shop.CartTests.Adds")], []).Document();
        digest["saidTo"] = 7;

        var report = LedgerReport.From(
        [
            new LegEntry
            {
                Leg = "native",
                Verdict = LegVerdict.Failed,
                Detail = "test exited 255",
                LogTail = ["FAILED Shop.CartTests.Adds", "PHP Fatal error:  Allowed memory size exhausted"],
                LogTailEnds = 8,
                CutShort = cut,
                TailPhase = "test",
                Digest = ResultDigest.Read(digest),
                Red = new LegRed([new LegRedTest("Shop.CartTests.Adds")]) { Beyond = beyond is { } known ? new LegRedBeyond(null, "it ended 255") { Shown = known } : null },
            },
        ],
        durationWarningFactor: 0);

        Assert.Equal(shown, report.RenderAlone(Told).Contains("  | PHP Fatal error:  Allowed memory size exhausted"));
        Assert.DoesNotContain("  | FAILED Shop.CartTests.Adds", report.RenderAlone(Told));
    }

    /// <summary>Which codes a runner ends with where a test failed: its own, 1 for most; of one no strategy serves, 1 or Rust's 101. No other.</summary>
    [Fact]
    public void ACodeNoRunnerEndsWithForAFailedTest_IsNeverTakenForOne()
    {
        (ITestShardStrategy? Strategy, int[] Codes)[] own =
        [
            (new PhpUnitShards(), [1, 2]), (new PestShards(), [1, 2]), (new XunitShards(), [1, 2]), (new TestingPlatformShards(), [2]), (new PytestShards(), [1]), (new UnittestShards(), [1]),
            (new CtestShards(), [8]), (new Catch2Shards(), [42]), (new BoostTestShards(), [201]), (new JasmineShards(), [3]), (new VstestShards(), [1]), (new JestShards(), [1]), (null, [1, 101]),
        ];

        foreach (var (strategy, codes) in own)
        {
            Assert.Equal(codes, Enumerable.Range(0, 256).Where(code => LegRed.FailsWith(strategy, code)));
            Assert.False(LegRed.FailsWith(strategy, null));
        }
    }

    /// <summary>
    /// A leg admitted at once, or within a minute, says nothing of it in the line its run ends on; one that waited longer says how long.
    /// </summary>
    [Theory]
    [InlineData(0, "native passed after 1m00s, top/runs/r1")]
    [InlineData(59, "native passed after 1m00s, top/runs/r1")]
    [InlineData(192, "native passed after 1m00s: admitted after 3m12s, memory 71% in use; top/runs/r1")]
    public void ALegAdmittedAtOnce_SaysNothingOfIt(int waited, string said)
    {
        var report = LedgerReport.From(
            [new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Duration = TimeSpan.FromSeconds(60), Admission = new AdmissionFact(true, waited, 71, "71% in use") }],
            durationWarningFactor: 0);

        Assert.Equal(said, report.Closing(cancelled: false, [], HostId.Local, "runs/r1", Told));
    }

    /// <summary>
    /// That a run's one leg starts, what it waits for and its verdict are shown to one who watches at a terminal, and to no
    /// program that reads the output - but whatever else is said of it, as a retry or a host lost, both are told. Of several
    /// legs every line is shown to both, and beside a document as well.
    /// </summary>
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, false, true)]
    public void WhatOnlyOneWhoWatchesNeeds_IsShownAtATerminal_AndToNoProgramThatReads(bool alone, bool watched, bool document, bool shown)
    {
        using var written = new StringWriter();
        var console = new ConsoleHarnessOutput(written, written, verbose: false, watched: watched);
        using var beside = document ? console.DataOnly() : null;
        var ledger = new LegLedger(console, "build") { OneLeg = alone };

        ledger.Starting("native", HostId.Local, ", in 'shop' itself");

        using (var wait = ledger.Wait("native"))
        {
            wait.Say("waits for a slot");
        }

        ledger.Transition("native", "the host was lost, and is tried again");
        ledger.Record(new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Detail = "build exited 1" });

        Assert.Equal(
            shown
                ?
                [
                    "build: native: starting on local, in 'shop' itself",
                    "build: native: waits for a slot",
                    "build: native: the host was lost, and is tried again",
                    "build: native: failed (build exited 1)",
                ]
                : ["build: native: the host was lost, and is tried again"],
            Lines(written));
    }

    /// <summary>
    /// A program that reads the output is told once of a wait that has stood for a minute, with who holds what is waited for;
    /// not again while only its time or the memory's measure moves, once more where another holds it, and never of one that ended before.
    /// </summary>
    [Fact]
    public void AWaitOfAMinute_IsToldOnceToAProgramThatReads_AndAgainOnlyWhereItIsAnother()
    {
        var clock = new TimedClock();
        using var written = new StringWriter();
        var ledger = new LegLedger(new ConsoleHarnessOutput(written, written, verbose: false, watched: false), "build", clock: clock) { OneLeg = true };

        using (var wait = ledger.Wait("native"))
        {
            wait.Say("waits for a slot, 1 leg(s) ahead; held by 'shop'");
            clock.Advance(TimeSpan.FromSeconds(59));
            Assert.Empty(Lines(written));

            clock.Advance(TimeSpan.FromSeconds(1));
            wait.Say("still waits for a slot, after 5m00s of the 12m00s it may wait, 1 leg(s) ahead; held by 'shop'");
            clock.Advance(TimeSpan.FromMinutes(9));
            Assert.Equal(["build: native: waits for a slot, 1 leg(s) ahead; held by 'shop'"], Lines(written));

            wait.Say("waits for a slot, 1 leg(s) ahead; held by 'till'");
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal("build: native: waits for a slot, 1 leg(s) ahead; held by 'till'", Lines(written)[^1]);

            wait.Say("waits for the memory 91.2% in use to fall below 85%");
            clock.Advance(TimeSpan.FromSeconds(30));
        }

        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(2, Lines(written).Count);
    }

    /// <summary>
    /// A wait whose words change more often than once a minute is told a minute after its first word all the same, as it then
    /// stands, and then at most once a minute; what was done meanwhile is no wait, and never told as one.
    /// </summary>
    [Fact]
    public void AWaitThatChangesEveryHalfMinute_IsToldAtOneMinute_AndAtMostOnceAMinuteAfter()
    {
        var clock = new TimedClock();
        using var written = new StringWriter();
        var ledger = new LegLedger(new ConsoleHarnessOutput(written, written, verbose: false, watched: false), "build", clock: clock) { OneLeg = true };
        using var wait = ledger.Wait("native");
        var told = new List<int>();

        for (var half = 0; half < 10; half++)
        {
            wait.Say($"waits for a slot; held by 'tree-{Text(half)}'");
            wait.Did("dropped the page cache, and 12s later the memory read 80%");
            clock.Advance(TimeSpan.FromSeconds(30));
            told.Add(Lines(written).Count);
        }

        Assert.Equal([0, 1, 1, 2, 2, 3, 3, 4, 4, 5], told);
        Assert.Equal(new[] { 1, 3, 5, 7, 9 }.Select(half => $"build: native: waits for a slot; held by 'tree-{Text(half)}'"), Lines(written));
    }

    /// <summary>Of the parts of a leg's red, a doubt never stands in front of what is shown.</summary>
    [Fact]
    public void WhatIsShownOfARed_StandsBeforeADoubt()
    {
        var shown = new LegRedBeyond("s2of3", "it ended 255") { Shown = true };

        Assert.Equal(shown, LegRed.Of([([], null, new LegRedBeyond("s1of3", "nothing tells")), ([], null, shown), ([], null, new LegRedBeyond("s3of3", "it ended 9") { Shown = true })]).Beyond);
    }

    private static List<string> Lines(StringWriter written)
        => [.. written.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    private static LegEntry RedBuild(string leg, int errors) => new()
    {
        Leg = leg,
        Verdict = LegVerdict.Failed,
        Duration = TimeSpan.FromSeconds(131),
        Detail = "build exited 1",
        LogTail = ["Time Elapsed 00:00:29.81"],
        LogTailEnds = 99,
        TailPhase = "build",
        Records = Path.GetDirectoryName(Log),
        Logs = [new PhaseLogFile("build", Log)],
        Digest = ResultDigest.Of(
            [.. Enumerable.Range(1, errors).Select(at => new Diagnostic("msbuild", "error", "CS0103", $"The name 'Total{Text(at)}' does not exist", "src/Shop/Cart.cs", at, 9) { Count = 2 })],
            [],
            []),
    };

    private static string Told(string path) => $"top/{path}";

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
