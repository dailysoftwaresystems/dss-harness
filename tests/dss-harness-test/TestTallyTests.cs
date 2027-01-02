using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>
/// The tests a phase's log tells, counted by the parsers it is read by (<see cref="PhaseParsers.CountsOf"/>), as the runner
/// prints them and while it still does: how many passed, failed and were skipped, of how many, and which run now - each a
/// number, or why it is not told.
/// </summary>
public sealed partial class TestTallyTests
{
    /// <summary>
    /// Each runner's console, whole, gives the counts it printed: by the tests it names as they end, or by the summary it
    /// ends with - never the two together. Red where a runner's lines are counted twice, or a summary is left unread.
    /// </summary>
    [Theory]
    [InlineData("ctest", "ctest", "ctest: 2 passed, 3 failed, 0 skipped, of 5 (5/5)")]
    [InlineData("gtest", "build/store_tests", "GoogleTest: 2 passed, 2 failed, 0 skipped, of 4 (Running 4 tests)")]
    [InlineData("mtp", "dotnet", "dotnet test: 2 passed, 3 failed, 1 skipped, of 6")]
    [InlineData("vstest", "dotnet", "dotnet test: 2 passed, 3 failed, 1 skipped, of 6")]
    [InlineData("vstest-normal", "dotnet", "dotnet test: 2 passed, 3 failed, 1 skipped, of 6")]
    [InlineData("rust", "cargo", "cargo test: 1 passed, 2 failed, 0 skipped, of 3 (running 3 tests)")]
    [InlineData("jest", "jest", "jest: 1 passed, 2 failed, 0 skipped, of 3")]
    [InlineData("vitest", "vitest", "vitest: 1 passed, 2 failed, 0 skipped, of 3")]
    [InlineData("dart-test", "dart", "dart test: 1 passed, 2 failed, 0 skipped, of 3")]
    [InlineData(
        "go",
        "go",
        "go test: passed untold (go test prints a test that passed only with -v), "
            + "failed untold (go test names a test as it starts only with -v, and a program's output ends with no summary of those it ran: 4 said failed), skipped untold (go test prints a test that passed only with -v), of untold (go test says no total)")]
    public void ARunnersConsole_GivesTheCountsItPrinted(string fixture, string runner, string counts)
        => Assert.Equal(counts + "; now: none", Said(Counts(Fixture(fixture), runner, ended: true)));

    /// <summary>
    /// While a runner prints, what it has not said is untold with why, and never 0: which tests passed under dotnet test's
    /// own verbosity, how many there are, which runs now. Red where a count nothing printed is 0.
    /// </summary>
    [Theory]
    [InlineData(
        "mtp",
        19,
        "dotnet",
        "dotnet test: passed untold (dotnet test has printed none so far, and prints each only at a verbosity that says so), 2 failed, 1 skipped, "
            + "of untold (dotnet test says how many tests an application ran only as it ends); now: untold (dotnet test prints no line as a test starts)")]
    [InlineData(
        "vstest-normal",
        43,
        "dotnet",
        "dotnet test: 1 passed, 0 failed, 0 skipped, "
            + "of untold (dotnet test says how many tests an application ran only as it ends); now: untold (dotnet test prints no line as a test starts)")]
    [InlineData("ctest", 8, "ctest", "ctest: 1 passed, 2 failed, 0 skipped, of 5 (3/5); now: waits_for_lock (line 8)")]
    [InlineData("gtest", 12, "build/store_tests", "GoogleTest: 0 passed, 1 failed, 0 skipped, of 4 (Running 4 tests); now: StoreTest.KeepsItsBounds (line 12)")]
    [InlineData(
        "rust",
        6,
        "cargo",
        "cargo test: 1 passed, 0 failed, 0 skipped, of untold (cargo test says how many tests each test program runs only as that program starts: 3 said so far, by 1 test program(s)); "
            + "now: untold (cargo test prints a test only as it ends)")]
    [InlineData("dart-test", 10, "dart", @"dart test: 0 passed, 1 failed, 0 skipped, of untold (dart test says no total as it runs); now: test\store_test.dart: load finds its record (line 10)")]
    [InlineData(
        "jest",
        34,
        "jest",
        "nothing: passed untold (its output holds no test as jest or vitest prints one, so far), failed untold (its output holds no test as jest or vitest prints one, so far), "
            + "skipped untold (its output holds no test as jest or vitest prints one, so far), of untold (its output holds no test as jest or vitest prints one, so far); "
            + "now: untold (its output holds no test as jest or vitest prints one, so far)")]
    public void WhileARunnerPrints_WhatItHasNotSaidIsUntold_WithWhy(string fixture, int lines, string runner, string counts)
        => Assert.Equal(counts, Said(Counts(Fixture(fixture)[..lines], runner, ended: false)));

    /// <summary>
    /// CTest running several tests at once names each as it starts, and each runs until its own status line, whatever order
    /// they end in: told by its number, with the line and the place in the log that said it began. Red where one test alone
    /// is held open, or a test's name is lost at its start.
    /// </summary>
    [Fact]
    public void CtestsTestsAtOnce_EachRunUntilItsOwnStatusLine()
    {
        string[] lines =
        [
            "    Start 1: net.Retry",
            "    Start 2: io.Pipe",
            "    Start 3: io.Off",
            "1/4 Test #2: io.Pipe ..........................   Passed    0.02 sec",
            "2/4 Test #3: io.Off ...........................***Not Run (Disabled)   0.00 sec",
            "    Start 4: parse",
        ];

        var counts = Counts(lines, "ctest", ended: false);

        Assert.Equal("ctest: 1 passed, 0 failed, 1 skipped, of 4 (2/4); now: net.Retry (line 1), parse (line 6)", Said(counts));
        Assert.Equal([0, lines[..5].Sum(line => line.Length + 1)], counts.Started!.Select(test => test.At));
    }

    /// <summary>
    /// A test program's own tests, printed under the CTest test that ran it, are no tests of the phase: CTest's are. Red
    /// where the two are added, or the program's stand for CTest's.
    /// </summary>
    [Fact]
    public void WhatATestPrinted_IsNoTestOfItsRunner()
        => Assert.Equal(
            "ctest: 0 passed, 1 failed, 0 skipped, of 2 (1/2); now: folds (line 7)",
            Said(Counts(
                [
                    "    Start 1: store",
                    "1/2 Test #1: store .......................***Failed    0.02 sec",
                    "[==========] Running 9 tests from 1 test suite.",
                    "[ RUN      ] StoreTest.Loads",
                    "[  FAILED  ] StoreTest.Loads (0 ms)",
                    string.Empty,
                    "    Start 2: folds",
                ],
                "ctest",
                ended: false)));

    /// <summary>
    /// A parallel Go test runs from where go says it does: set aside at its <c>PAUSE</c>, it runs no longer until its
    /// <c>CONT</c>, and a package's end leaves none running. Red where a paused test is said to run, or one of a package
    /// that ended.
    /// </summary>
    [Fact]
    public void AGoTestSetAside_RunsNoLonger_UntilItGoesOn()
    {
        string[] lines =
        [
            "=== RUN   TestA",
            "=== PAUSE TestA",
            "=== RUN   TestB",
            "--- PASS: TestB (0.00s)",
            "=== CONT  TestA",
            "--- PASS: TestA (0.00s)",
            "ok  \texample.com/app/store\t0.004s",
        ];

        string Now(int upTo) => Said(Counts(lines[..upTo], "go", ended: false)).Split("; now: ")[1];

        Assert.Equal(["TestA (line 1)", "none", "TestB (line 3)", "none", "TestA (line 5)", "none", "none"], Enumerable.Range(1, 7).Select(Now));
    }

    /// <summary>
    /// A test whose program died in it is over where its phase is, and failed; while the phase runs, it is the one running.
    /// Red where a phase that ended is said to run a test still.
    /// </summary>
    [Fact]
    public void ATestItsProgramDiedIn_RunsWhileThePhaseDoes_AndFailedOnceItEnded()
    {
        string[] lines = ["[==========] Running 2 tests from 1 test suite.", "[ RUN      ] StoreTest.Loads"];

        Assert.Equal("GoogleTest: 0 passed, 0 failed, 0 skipped, of 2 (Running 2 tests); now: StoreTest.Loads (line 2)", Said(Counts(lines, "build/store_tests", ended: false)));
        Assert.Equal("GoogleTest: 0 passed, 1 failed, 0 skipped, of 2 (Running 2 tests); now: none", Said(Counts(lines, "build/store_tests", ended: true)));
    }

    /// <summary>A console no parser here reads the tests of says so, for every count. Red where it is said to have none.</summary>
    [Fact]
    public void AConsoleNothingReadsTheTestsOf_SaysSo()
    {
        var counts = Counts(["3 passed in 0.02s"], "pytest", ended: true);

        Assert.Null(counts.Runner);
        Assert.Equal(["current", "failed", "passed", "skipped", "total"], counts.Untold.Keys.Order(StringComparer.Ordinal));
        Assert.All(counts.Untold.Values, why => Assert.Equal("nothing here reads the tests its console prints", why));
    }

    /// <summary>
    /// The tests a phase's results files report are its counts, each once by what it came to, a file's loading none of
    /// them, and its log is asked only where they report none. Red where the log is read beside them.
    /// </summary>
    [Fact]
    public void AnEndedPhasesReports_AreItsCounts_AndItsLogOnlyWhereTheyNameNone()
    {
        ReportedTest[] reported =
        [
            new("a", null, 1),
            new("b", null, 1) { Red = true },
            new("c", null, null, Ran: false),
            new("hook", null, null, Ran: false) { Red = true },
            new("file.test.ts", null, 2, Ran: false) { Loaded = true },
        ];

        Assert.Equal("ctest: 1 passed, 2 failed, 1 skipped, of 4; now: none", Said(TalliedTests.Ended("ctest", reported, () => throw new InvalidOperationException("the log was read"))));

        var log = TalliedTests.None("why");

        Assert.Same(log, TalliedTests.Ended("ctest", [reported[^1]], () => log));
    }

    /// <summary>
    /// Shards joined are their sum where each tells a count, and the tests each runs; a count one does not tell is untold,
    /// for its reason. Red where an untold count is added as 0.
    /// </summary>
    [Fact]
    public void ShardsJoined_AreTheirSum_AndUntoldWhereOneIs()
    {
        var first = Counts(["    Start 1: a", "1/2 Test #1: a ....   Passed    0.02 sec", "    Start 2: b"], "ctest", ended: false);
        var second = Counts(["    Start 1: c"], "ctest", ended: false);

        Assert.Equal(
            "ctest: 1 passed, 0 failed, 0 skipped, of untold (ctest says how many tests it runs with the first that ends); now: b (line 3), c (line 1)",
            Said(TalliedTests.Joined([first, second])));
        Assert.Equal("ctest: 2 passed, 0 failed, 0 skipped, of 4; now: b (line 3), b (line 3)", Said(TalliedTests.Joined([first, first])));
    }

    /// <summary>
    /// The parsers a phase is read by are kept by name, a configured matcher by its whole definition, and read back the
    /// same - so what a configuration says now never changes how a log written before is read; what names none is refused.
    /// Red where a matcher is kept by its name alone.
    /// </summary>
    [Fact]
    public void ThePhasesParsers_AreKeptAsTheyWere_AndReadBackTheSame()
    {
        var matcher = new ProblemMatcher("house", "^(?<sev>\\w+) in (?<file>\\S+): (?<text>.+)$", Severity: "sev", File: "file", Message: "text", Stack: new MatcherStack("^ at (?<symbol>.+)$"));

        matcher.Compile();

        var config = new HarnessConfig { Results = new ResultsConfig { Matchers = [matcher] } };
        var said = PhaseParsers.Said(PhaseParsers.ForTests(config, "ctest", null)).ToJsonString();
        var named = PhaseParsers.Named(JsonNode.Parse(said));

        Assert.Equal(["ctest", "gtest", "sanitizer", "backtrace", "cmake", "house"], named.Select(parser => parser.Name));
        Assert.Equal(said, PhaseParsers.Said(named).ToJsonString());

        var read = ResultParsersTests.Digested(["warning in a.c: slow", " at main"], named)!;

        Assert.Equal([("house", "warning", "slow", "a.c")], read.Diagnostics.Select(diagnostic => (diagnostic.Tool, diagnostic.Severity, diagnostic.Message, diagnostic.File)));

        Assert.Equal("a phase's log is read by 'later', a parser this build has none of", Refused("""["later"]"""));
        Assert.Equal("the parsers a phase's log is read by are no list", Refused("""{}"""));
        Assert.Equal("a parser a phase's log is read by is neither a name nor a matcher", Refused("[3]"));
        Assert.Equal(
            "a matcher a phase's log is read by does not read: matcher 'house': its pattern names no group 'text'",
            Refused("""[{"name":"house","pattern":"^x$","message":"text"}]"""));

        static string Refused(string json) => Assert.Throws<JsonException>(() => PhaseParsers.Named(JsonNode.Parse(json))).Message;
    }

    /// <summary>
    /// What is held grows with the tests running at once, never with those that ended, and each line costs the same: ten
    /// thousand tests, each ended before the next, leave the last alone. Red where an ended test is kept.
    /// </summary>
    [Fact]
    public void TestsThatEnded_AreHeldNoLonger()
    {
        const int Tests = 10_000;

        var tally = new TestTally();

        for (var test = 1; test <= Tests; test++)
        {
            tally.Began($"{test}", $"t{test}", new NumberedLine(test, test, string.Empty));
            tally.Ended($"{test - 1}", TestOutcome.Passed);
        }

        tally.PrintsEach();

        var counts = tally.Told(new TestTells("ctest", "o", "t", null), ended: false);

        Assert.Equal([$"t{Tests}"], counts.Started!.Select(test => test.Name));
        Assert.Equal(Tests, counts.Passed);
    }

    private const string DotnetNone = "dotnet test has printed none so far, and prints each only at a verbosity that says so";

    private const string DotnetTotal = "dotnet test says how many tests an application ran only as it ends";

    /// <summary>
    /// Several programs or applications of one runner are counted together, each once, as each says its own: their totals
    /// added, and said in no one's words. Red where the last one's stand for them all.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "dotnet test: 6 passed, 1 failed, 1 skipped, of 8")]
    [InlineData("cargo", "cargo test: 4 passed, 0 failed, 1 skipped, of 5")]
    [InlineData("build/store_tests", "GoogleTest: 2 passed, 0 failed, 0 skipped, of 2")]
    [InlineData("ctest", "ctest: 2 passed, 0 failed, 0 skipped, of 2")]
    public void SeveralPrograms_AreCountedTogether_InNoOnesWords(string runner, string counts)
        => Assert.Equal(counts + "; now: none", Said(Counts(SeveralPrograms(runner), runner, ended: true)));

    /// <summary>
    /// While several programs run, what one of them said is not the whole's: the total is untold, with how many were said
    /// so far, and an application that ended leaves the counts of the others untold. Red where the first program's total, or
    /// an ended application's counts, are said as the phase's.
    /// </summary>
    [Theory]
    [InlineData(
        "dotnet",
        2,
        "dotnet test: passed untold (" + DotnetNone + "), 1 failed, skipped untold (" + DotnetNone + "), of untold (" + DotnetTotal + "); "
            + "now: untold (dotnet test prints no line as a test starts)")]
    [InlineData(
        "cargo",
        8,
        "cargo test: 3 passed, 0 failed, 1 skipped, "
            + "of untold (cargo test says how many tests each test program runs only as that program starts: 5 said so far, by 2 test program(s)); "
            + "now: untold (cargo test prints a test only as it ends)")]
    [InlineData(
        "build/store_tests",
        7,
        "GoogleTest: 1 passed, 0 failed, 0 skipped, "
            + "of untold (GoogleTest says how many tests a program runs as that program starts: 2 said so far, by 2 test program(s)); now: B.Runs (line 7)")]
    [InlineData(
        "ctest",
        6,
        "ctest: 1 passed, 0 failed, 0 skipped, "
            + "of untold (ctest says how many tests it runs with the first that ends: 1 said so far, by 1 test program(s)); now: b (line 6)")]
    public void WhileSeveralProgramsRun_NoOnesTotalIsTheWholes(string runner, int lines, string counts)
        => Assert.Equal(counts, Said(Counts(SeveralPrograms(runner)[..lines], runner, ended: false)));

    /// <summary>What two programs of one runner print, one after the other.</summary>
    private static string[] SeveralPrograms(string runner) => runner switch
    {
        "dotnet" =>
        [
            "  Failed App.Tests.Store.Loads [5 ms]",
            "Failed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)",
            "Passed!  - Failed:     0, Passed:     4, Skipped:     1, Total:     5, Duration: 9 ms - Lib.Tests.dll (net10.0)",
        ],
        "cargo" =>
        [
            "running 3 tests",
            "test store::loads ... ok",
            "test store::keeps ... ok",
            "test store::asks ... ignored, needs a server",
            "test result: ok. 2 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out; finished in 0.00s",
            "   Doc-tests app",
            "running 2 tests",
            "test src/lib.rs - load (line 3) ... ok",
            "test src/lib.rs - keep (line 9) ... ok",
            "test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.21s",
        ],
        "ctest" =>
        [
            "Test project /w/first",
            "    Start 1: a",
            "1/1 Test #1: a ................................   Passed    0.01 sec",
            "Total Test time (real) =   0.01 sec",
            "Test project /w/second",
            "    Start 1: b",
            "1/1 Test #1: b ................................   Passed    0.01 sec",
        ],
        _ =>
        [
            "[==========] Running 1 test from 1 test suite.",
            "[ RUN      ] A.Runs",
            "[       OK ] A.Runs (0 ms)",
            "[==========] 1 test from 1 test suite ran. (0 ms total)",
            "[  PASSED  ] 1 test.",
            "[==========] Running 1 test from 1 test suite.",
            "[ RUN      ] B.Runs",
            "[       OK ] B.Runs (0 ms)",
            "[==========] 1 test from 1 test suite ran. (0 ms total)",
            "[  PASSED  ] 1 test.",
        ],
    };

    /// <summary>
    /// A library crate's documentation tests are a program of their own, which says it runs none: the total is the sum, and
    /// never "running 0 tests". Red where the last program's words are the total's.
    /// </summary>
    [Fact]
    public void ACratesDocumentationTests_AreNoWordsOfItsTotal()
        => Assert.Equal(
            "cargo test: 1 passed, 0 failed, 0 skipped, of 1; now: none",
            Said(Counts(
                [
                    "running 1 test",
                    "test loads ... ok",
                    "test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s",
                    "   Doc-tests app",
                    "running 0 tests",
                    "test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s",
                ],
                "cargo",
                ended: true)));

    /// <summary>
    /// A skipped test is counted as skipped, and as no other, by each runner, while the phase runs and once it ended. Red
    /// where one is counted passed, or not at all.
    /// </summary>
    [Theory]
    [InlineData("build/store_tests", "[==========] Running 2 tests from 1 test suite.|[ RUN      ] A.Off|[  SKIPPED ] A.Off (0 ms)|[ RUN      ] A.On|[       OK ] A.On (0 ms)", true)]
    [InlineData("go", "=== RUN   TestOff|--- SKIP: TestOff (0.00s)|=== RUN   TestOn|--- PASS: TestOn (0.00s)|PASS|ok  \texample.com/app\t0.004s", true)]
    [InlineData("cargo", "running 2 tests|test off ... ignored|test on ... ok|test result: ok. 1 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out; finished in 0.00s", true)]
    [InlineData("dart", "00:00 +0: test/a_test.dart: off|00:00 +0 ~1: test/a_test.dart: on|00:00 +1 ~1: All tests passed!", true)]
    [InlineData("jest", "Tests:       1 skipped, 1 passed, 2 total", false)]
    [InlineData("jest", "Tests:       1 todo, 1 passed, 2 total", false)]
    [InlineData("vitest", "      Tests  1 passed | 1 skipped (2)", false)]
    [InlineData("vitest", "      Tests  1 passed | 1 todo (2)", false)]
    public void ASkippedTest_IsCountedSkipped_ByEachRunner(string runner, string printed, bool live)
    {
        // vitest prints a bar between its own counts.
        string[] lines = runner == "vitest" ? [printed] : printed.Split('|');
        var ended = Counts(lines, runner, ended: true);
        var running = Counts(lines, runner, ended: false);

        Assert.Equal<long?>([1, 0, 1, 2], [ended.Passed, ended.Failed, ended.Skipped, ended.Total]);
        Assert.Equal<long?>(live ? [1, 0, 1] : [null, null, null], [running.Passed, running.Failed, running.Skipped]);
    }

    /// <summary>
    /// A test still open when its phase ended failed, and is one of the total, whichever runner named it - a hang its phase
    /// was stopped in, a program that died in it - and where the runner says no total, how many had still to run is untold,
    /// never the number that ended; so is how many failed, where the runner does not name every test that runs. Red where such a test is in no count, or the total is what was seen.
    /// </summary>
    [Theory]
    [InlineData("ctest", "    Start 1: a", "ctest: 0 passed, 1 failed, 0 skipped, of untold (ctest says how many tests it runs with the first that ends)")]
    [InlineData(
        "ctest",
        "    Start 1: a|1/3 Test #1: a ....   Passed    0.02 sec|    Start 2: b",
        "ctest: 1 passed, 1 failed, 0 skipped, of 3 (1/3)")]
    [InlineData(
        "go",
        "=== RUN   TestA|--- PASS: TestA (0.00s)|=== RUN   TestHang|panic: test timed out after 1s|running tests:|\tTestHang (1s)||goroutine 17 [running]:"
            + "|testing.(*M).startAlarm.func1()|\t/usr/local/go/src/testing/testing.go:2366 +0x265|created by time.goFunc|\t/usr/local/go/src/time/sleep.go:215 +0x2d"
            + "|FAIL\texample.com/app/store\t1.005s|FAIL",
        "go test: 1 passed, 1 failed, 0 skipped, of untold (go test says no total)")]
    [InlineData(
        "go",
        "=== RUN   TestA|=== PAUSE TestA|=== RUN   TestExits|FAIL\texample.com/app/store\t0.005s",
        "go test: 0 passed, 2 failed, 0 skipped, of untold (go test says no total)")]
    [InlineData("go", "=== RUN   TestA|--- PASS: TestA (0.00s)|PASS|ok  \texample.com/app/store\t0.004s", "go test: 1 passed, 0 failed, 0 skipped, of 1")]
    [InlineData(
        "go",
        "=== RUN   TestA|--- FAIL: TestA (0.00s)|FAIL|exit status 1|FAIL\texample.com/app/store\t0.004s",
        "go test: 0 passed, 1 failed, 0 skipped, of 1")]
    [InlineData(
        "dart",
        "00:00 +0: test/a_test.dart: adds|00:01 +1: test/a_test.dart: hangs",
        "dart test: 1 passed, failed untold (dart test names one test at a time of those it runs, and a program's output ends with no summary of those it ran), 0 skipped, of untold (dart test says no total as it runs)")]
    [InlineData("dart", "00:00 +0: loading test/a_test.dart", "dart test: 0 passed, failed untold (dart test names one test at a time of those it runs, and a program's output ends with no summary of those it ran), 0 skipped, of untold (dart test says no total as it runs)")]
    [InlineData(
        "cargo",
        "running 3 tests|test a ... ok",
        "cargo test: 1 passed, failed untold (cargo test prints a test only as it ends, and a program's output ends with no summary of those it ran), 0 skipped, of untold (cargo test says how many tests each test program runs only as that program starts: 3 said so far, by 1 test program(s))")]
    [InlineData("cargo", "running 3 tests|test a ... ok|test b ... asks", "cargo test: 1 passed, 1 failed, 0 skipped, of untold (cargo test says how many tests each test program runs only as that program starts: 3 said so far, by 1 test program(s))")]
    [InlineData(
        "dotnet",
        "  Failed App.Tests.Store.Loads [5 ms]",
        "dotnet test: passed untold (" + DotnetNone + "), failed untold (dotnet test prints no line as a test starts, and a program's output ends with no summary of those it ran: 1 said failed), "
            + "skipped untold (" + DotnetNone + "), of untold (" + DotnetTotal + ")")]
    public void ATestOpenAsItsPhaseEnded_Failed_AndNoTotalIsGuessed(string runner, string printed, string counts)
        => Assert.Equal(counts + "; now: none", Said(Counts(printed.Split('|'), runner, ended: true)));

    /// <summary>
    /// A test's end is read where the runner printed it at the end of a line the test's own output left unended: a passed
    /// test is counted passed, and none runs on. Red where the end is read at a line's start alone.
    /// </summary>
    [Theory]
    [InlineData(
        "build/store_tests",
        "[==========] Running 4 tests from 1 test suite.|[ RUN      ] S.A|x[       OK ] S.A (0 ms)|[ RUN      ] S.B|half a line [  FAILED  ] S.B (1 ms)"
            + "|[ RUN      ] S.C/0|x[  FAILED  ] S.C/0, where GetParam() = 3 (1 ms)|set-up[ RUN      ] S.D|[       OK ] S.D (0 ms)",
        "GoogleTest: 2 passed, 2 failed, 0 skipped, of 4 (Running 4 tests); now: none")]
    [InlineData(
        "go",
        "=== RUN   TestA|x--- PASS: TestA (0.00s)|=== RUN   TestB|x=== RUN   TestB/one|y    --- SKIP: TestB/one (0.00s)|x=== PAUSE TestB|=== RUN   TestC"
            + "|x=== CONT  TestB|x--- FAIL: TestB (0.00s)|x--- PASS: TestC (0.00s)|FAIL|FAIL\texample.com/app\t0.004s",
        "go test: 2 passed, 1 failed, 1 skipped, of untold (go test says no total); now: none")]
    [InlineData(
        "go",
        "x--- FAIL: TestA (0.00s)|    a_test.go:9: want --- FAIL: TestB (0.00s)|FAIL|FAIL\texample.com/app\t0.004s",
        "go test: passed untold (go test prints a test that passed only with -v), 1 failed, skipped untold (go test prints a test that passed only with -v), "
            + "of untold (go test says no total); now: untold (go test names a test as it starts only with -v)")]
    [InlineData(
        "cargo",
        "running 4 tests|test a ... x|ok|test b ... yFAILED|test c ... all ok|more|FAILED|test d ... ignored",
        "cargo test: 1 passed, 2 failed, 1 skipped, "
            + "of untold (cargo test says how many tests each test program runs only as that program starts: 4 said so far, by 1 test program(s)); "
            + "now: untold (cargo test prints a test only as it ends)")]
    [InlineData(
        "cargo",
        "running 2 tests|xtest a ... ok|test b ... ok",
        "cargo test: 2 passed, 0 failed, 0 skipped, "
            + "of untold (cargo test says how many tests each test program runs only as that program starts: 2 said so far, by 1 test program(s)); "
            + "now: untold (cargo test prints a test only as it ends)")]
    public void ATestsEnd_IsRead_AfterWhatItLeftOnItsLine(string runner, string printed, string counts)
        => Assert.Equal(counts, Said(Counts(printed.Split('|'), runner, ended: false)));

    /// <summary>
    /// A red phase's digest names no test that passed as crashed for a line its output left unended, and says one that
    /// failed there. Red where a passed test is a failure.
    /// </summary>
    [Fact]
    public void ADigest_ReadsATestsEnd_AfterWhatItLeftOnItsLine()
    {
        string[] Failed(string runner, params string[] lines)
            => [.. ResultParsersTests.Digested(lines, PhaseParsers.ForTests(new HarnessConfig(), runner, null))!.Failures.Select(failure => $"{failure.Id} {failure.Outcome}")];

        Assert.Equal(["S.B failed"], Failed("build/store_tests", "[ RUN      ] S.A", "x[       OK ] S.A (0 ms)", "[ RUN      ] S.B", "x[  FAILED  ] S.B (1 ms)"));
        Assert.Equal(["TestB failed"], Failed("go", "=== RUN   TestA", "x--- PASS: TestA (0.00s)", "=== RUN   TestB", "x--- FAIL: TestB (0.00s)", "FAIL", "FAIL\texample.com/app\t0.004s"));
        Assert.Equal(["b failed"], Failed("cargo", "running 2 tests", "test a ... x", "ok", "test b ... yFAILED", "test result: FAILED. 1 passed; 1 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s"));
    }

    /// <summary>
    /// A test CTest repeats is counted once, by its last run: failed then passed, passed; passed then failed, failed; run
    /// again, running, and not among those that ended. Its place is read where CTest printed one, on one of the runs alone.
    /// Red where each run is counted, or a run with no place is not read.
    /// </summary>
    [Fact]
    public void ATestCtestRepeats_IsCountedOnce_ByItsLastRun()
    {
        string[] untilPass =
        [
            "    Start 1: a",
            "1/2 Test #1: a ................................***Failed    0.02 sec",
            "    Start 1: a",
            "    Test #1: a ................................   Passed    0.02 sec",
            "    Start 2: b",
            "2/2 Test #2: b ................................   Passed    0.02 sec",
        ];

        string[] untilFail =
        [
            "    Start 1: a",
            "    Test #1: a ................................   Passed    0.02 sec",
            "    Start 1: a",
            "    Test #1: a ................................***Failed    0.02 sec",
            "said by a",
            "    Start 2: b",
            "    Test #2: b ................................   Passed    0.02 sec",
            "    Start 2: b",
            "2/2 Test #2: b ................................   Passed    0.02 sec",
        ];

        Assert.Equal("ctest: 0 passed, 0 failed, 0 skipped, of 2 (1/2); now: a (line 3)", Said(Counts(untilPass[..3], "ctest", ended: false)));
        Assert.Equal("ctest: 0 passed, 1 failed, 0 skipped, of 2 (1/2); now: none", Said(Counts(untilPass[..3], "ctest", ended: true)));
        Assert.Equal("ctest: 2 passed, 0 failed, 0 skipped, of 2 (2/2); now: none", Said(Counts(untilPass, "ctest", ended: true)));
        Assert.Equal(
            "ctest: 0 passed, 1 failed, 0 skipped, of untold (ctest says how many tests it runs with the first that ends); now: b (line 6)",
            Said(Counts(untilFail[..6], "ctest", ended: false)));
        Assert.Equal("ctest: 1 passed, 1 failed, 0 skipped, of 2 (2/2); now: none", Said(Counts(untilFail, "ctest", ended: true)));

        (string, (int, int))[] Failed(string[] lines)
            => [.. ResultParsersTests.Digested(lines, PhaseParsers.ForTests(new HarnessConfig(), "ctest", null))!.Failures.Select(failure => (failure.Id, failure.Log!.Value))];

        Assert.Equal([("a", (4, 5))], Failed(untilFail));
        Assert.Empty(Failed([.. untilPass, "a line of no parser's: error: x"]));
    }

    /// <summary>
    /// A failed test that ran a CTest of its own prints that one's lines as the outer one prints its own: they are none of
    /// the outer's, in the counts and in a digest alike, however that inner run ended - and where its end is not there, what
    /// the outer's lines do not settle is untold. Red where the inner tests are counted, or its total is taken.
    /// </summary>
    [Fact]
    public void ACtestAFailedTestRan_IsNoneOfTheOuters()
    {
        string[] lines =
        [
            "Test project /w/outer",
            "    Start 1: package",
            "1/3 Test #1: package ..........................***Failed    0.50 sec",
            "Test project /w/inner",
            "    Start 1: x",
            "1/2 Test #1: x ................................   Passed    0.01 sec",
            "    Start 2: y",
            "2/2 Test #2: y ................................***Failed    0.01 sec",
            string.Empty,
            "50% tests passed, 1 tests failed out of 2",
            string.Empty,
            "Total Test time (real) =   0.02 sec",
            string.Empty,
            "The following tests FAILED:",
            "\t  2 - y (Failed)",
            "Errors while running CTest",
            "    Start 2: io",
            "2/3 Test #2: io ...............................   Passed    0.02 sec",
            "    Start 3: fs",
        ];

        const string Unended = "a failed test's output holds the lines of a ctest it ran, and not their end";

        string Now(IEnumerable<string> read) => Said(Counts([.. read], "ctest", ended: false));

        Assert.Equal("ctest: 1 passed, 1 failed, 0 skipped, of 3 (2/3); now: fs (line 19)", Now(lines));
        Assert.Equal("ctest: 0 passed, 1 failed, 0 skipped, of 3 (1/3); now: io (line 17)", Now(lines[..17]));

        // The inner one cut short, after its first test ended.
        Assert.Equal(
            $"ctest: passed untold ({Unended}), failed untold ({Unended}), skipped untold ({Unended}), of 3 (1/3); now: untold ({Unended})",
            Now([.. lines[..7], lines[16]]));
        Assert.Equal($"ctest: 1 passed, 1 failed, 0 skipped, of 3 (2/3); now: untold ({Unended})", Now([.. lines[..7], .. lines[16..]]));

        var digest = ResultParsersTests.Digested(lines, PhaseParsers.ForTests(new HarnessConfig(), "ctest", null))!;

        Assert.Equal([("package", (3, 16))], digest.Failures.Select(failure => (failure.Id, failure.Log!.Value)));
    }

    /// <summary>
    /// GoogleTest's brief mode prints a failed test alone, with no line as it began: it is counted from its own end, once,
    /// and never again from a summary's line of it, and the rest from what the program says as it ends. Red where the
    /// summary's is counted too, or the end is not.
    /// </summary>
    [Theory]
    [InlineData("[  FAILED  ] StoreTest.Loads (0 ms)")]
    [InlineData("[  FAILED  ] StoreTest.Loads")]
    public void GoogleTestsBriefMode_CountsAFailedTestOnce(string end)
        => Assert.Equal(
            "GoogleTest: 2 passed, 1 failed, 1 skipped, of 4; now: none",
            Said(Counts(
                [
                    "/w/store_test.cc:14: Failure",
                    end,
                    "[==========] 4 tests from 1 test suite ran. (1 ms total)",
                    "[  PASSED  ] 2 tests.",
                    "[  SKIPPED ] 1 test.",
                    "[  FAILED  ] 1 test, listed below:",
                    "[  FAILED  ] StoreTest.Loads",
                ],
                "build/store_tests",
                ended: true)));

    /// <summary>
    /// A program that died inside a test, or was cut short, in each form its runner prints where the test it was in is on no
    /// line: how many failed, and how many there are, is untold with why, however whole the summary of the rest reads - and
    /// what was said to pass is still told where it was said. Red where a phase that died tells "3 passed, 0 failed, of 3".
    /// </summary>
    [Theory]
    [InlineData(
        "dotnet",
        "The active test run was aborted. Reason: Test host process crashed|Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)|Test Run Aborted.",
        "3, -, 0, -: dotnet test prints no line as a test starts, and dotnet test says a run of its was cut short")]
    [InlineData(
        "dotnet",
        "  Passed App.Tests.Store.Keeps [2 ms]|  Failed App.Tests.Store.Loads [5 ms]|The active test run was aborted. Reason: Test host process crashed|Test Run Aborted with error System.IO.IOException.|Total tests: Unknown|     Passed: 1|     Failed: 1",
        "1, -, 0, -: dotnet test prints no line as a test starts, and dotnet test says a run of its was cut short: 1 said failed")]
    [InlineData(
        "dotnet",
        "Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 12 ms - App.Tests.dll (net10.0)|Test Run Canceled.",
        "3, -, 0, -: dotnet test prints no line as a test starts, and dotnet test says a run of its was cut short")]
    [InlineData(
        "dotnet",
        "Test run summary: Failed!|  error: 1||  total: 3|  failed: 0|  succeeded: 3|  skipped: 0|  duration: 208ms",
        "3, -, 0, -: dotnet test prints no line as a test starts, and dotnet test says a run of its was cut short")]
    [InlineData(
        "dotnet",
        "failed App.Tests.Store.Loads (2ms)|  no||Exit code: 134||Test run summary: Failed!|  total: 3|  failed: 1|  succeeded: 2|  skipped: 0|  duration: 208ms",
        "2, -, 0, -: dotnet test prints no line as a test starts, and dotnet test says a run of its was cut short: 1 said failed")]
    [InlineData(
        "dotnet",
        "Exit code: 8||Test run summary: Failed!|  error: 2||  total: 3|  failed: 0|  succeeded: 3|  skipped: 0|  duration: 208ms",
        "3, -, 0, -: dotnet test prints no line as a test starts, and dotnet test says a run of its was cut short")]
    [InlineData(
        "go",
        "PASS|panic: leaked||goroutine 1 [running]:|main.stop()|\t/w/a_test.go:3 +0x1|FAIL\tb\t0.004s|FAIL",
        "-, -, -, -: go test names a test as it starts only with -v, and a program's output ends with no summary of those it ran")]
    [InlineData(
        "dart",
        "00:05 +1: test/a_test.dart: hangs - did not complete [E]|00:05 +1: Some tests failed.",
        "1, -, 0, -: dart test names one test at a time of those it runs, and dart test says 'test/a_test.dart: hangs' did not complete")]
    [InlineData(
        "vitest",
        "Error: [vitest-pool]: Worker forks emitted error.| Test Files  1 passed (1)|      Tests  3 passed (3)",
        "3, -, 0, -: vitest prints a test file only as it ends, and vitest says a worker of its died, or a test file never ran to its end")]
    [InlineData(
        "build/store_tests",
        "/w/a.cc:1: Failure|[  FAILED  ] A.Loads (0 ms)|[==========] 2 tests from 1 test suite ran. (1 ms total)|[  PASSED  ] 1 test.|/w/b.cc:1: Failure|[  FAILED  ] B.Loads (0 ms)",
        "-, -, -, -: GoogleTest in its brief mode prints no line as a test starts, and a program's output ends with no summary of those it ran: 2 said failed")]
    [InlineData(
        "go",
        "--- FAIL: TestA (0.00s)|FAIL|FAIL\ta\t0.003s|FAIL\tb\t0.004s|FAIL",
        "-, -, -, -: go test names a test as it starts only with -v, and a program's output ends with no summary of those it ran: 1 said failed")]
    [InlineData(
        "cargo",
        "running 2 tests|..|test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s|running 3 tests|.|error: test failed, to rerun pass `--lib`",
        "-, -, -, -: cargo test prints a test only as it ends, and a program's output ends with no summary of those it ran")]
    [InlineData(
        "cargo",
        "running 2 tests|test a ... ok|error: bench failed, to rerun pass `--bench x`|running 1 test|test b ... ok|test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s",
        "2, -, 0, -: cargo test prints a test only as it ends, and a program's output ends with no summary of those it ran")]
    [InlineData(
        "cargo",
        "running 2 tests|test a ... ok|error: test failed, to rerun pass `--lib`|running 1 test|test b ... ok|test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s",
        "2, -, 0, -: cargo test prints a test only as it ends, and a program's output ends with no summary of those it ran")]
    [InlineData(
        "jest",
        "FAIL src/store.test.js|  \u25CF Test suite failed to run||    A jest worker process (pid=71) was terminated by another process: signal=SIGSEGV, exitCode=null.||Test Suites: 1 failed, 1 passed, 2 total|Tests:       3 passed, 3 total",
        "3, -, 0, -: jest prints a test file only as it ends, and jest says a worker of its died, or a test file never ran to its end")]
    [InlineData(
        "jest",
        "Test Suites: 1 passed, 1 of 3 total|Tests:       3 passed, 3 total",
        "3, -, 0, -: jest prints a test file only as it ends, and jest says a worker of its died, or a test file never ran to its end")]
    [InlineData(
        "vitest",
        "Error: Worker exited unexpectedly| Test Files  1 passed (1)|      Tests  3 passed (3)",
        "3, -, 0, -: vitest prints a test file only as it ends, and vitest says a worker of its died, or a test file never ran to its end")]
    [InlineData(
        "vitest",
        " Test Files  1 passed (2)|      Tests  3 passed (3)",
        "3, -, 0, -: vitest prints a test file only as it ends, and vitest says a worker of its died, or a test file never ran to its end")]
    [InlineData(
        "vitest",
        " Test Files  1 passed (1)|      Tests  3 passed (4)",
        "3, -, 0, -: vitest prints a test file only as it ends, and a program's output ends with no summary of those it ran")]
    [InlineData(
        "dart",
        "00:00 +0: test/a_test.dart: adds\r00:01 +1: test/a_test.dart: folds\r00:02 +2 -1: test/a_test.dart: hangs",
        "2, -, 0, -: dart test names one test at a time of those it runs, and a program's output ends with no summary of those it ran: 1 said failed")]
    public void AProgramThatDied_LeavesUntoldWhatItsLinesDoNotSay(string runner, string printed, string expected)
    {
        var counts = Counts(printed.Split('|'), runner, ended: true);

        Assert.Equal(
            expected,
            $"{string.Join(", ", new[] { counts.Passed, counts.Failed, counts.Skipped, counts.Total }.Select(count => count?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"))}: {counts.Untold["failed"]}");
        Assert.Contains($", and {counts.Cut!}", counts.Untold["failed"], StringComparison.Ordinal);
    }

    /// <summary>
    /// What is no death leaves its counts told: a package never built ran no test, so how many failed stands and the total
    /// alone is untold; an application whose exit says a test failed, and one test that failed as it was expected to.
    /// Red where every exit, or every package that failed, is taken for one.
    /// </summary>
    [Theory]
    [InlineData("go", "--- FAIL: TestA (0.00s)|FAIL|FAIL\ta\t0.003s|FAIL\tb [build failed]|FAIL", 1L, null)]
    [InlineData("dotnet", "failed App.Tests.Store.Loads (2ms)|  no||Exit code: 2||Test run summary: Failed!|  total: 3|  failed: 1|  succeeded: 2|  skipped: 0|  duration: 208ms", 1L, 3L)]
    [InlineData("vitest", " Test Files  1 passed (1)\n      Tests  2 passed | 1 expected fail (3)", 0L, 3L)]
    public void WhatIsNoDeath_LeavesItsCountsTold(string runner, string printed, long failed, long? total)
    {
        var counts = Counts(printed.Split(runner == "vitest" ? '\n' : '|'), runner, ended: true);

        Assert.Equal((failed, total, null), (counts.Failed, counts.Total, counts.Cut));
    }

    /// <summary>
    /// A phase that was stopped is cut short however whole its log reads, for another program may have been running: the
    /// counts of a runner that names each test stand, and how many failed of one that names none is untold for the stop.
    /// Red where the summary of one application stands for them all.
    /// </summary>
    [Fact]
    public void AStoppedPhase_IsCutShort_HoweverWholeItsLogReads()
    {
        const string Stopped = "the phase was stopped as it ran";

        var dotnet = Counts(SeveralPrograms("dotnet"), "dotnet", ended: true, Stopped);
        var ctest = Counts(["    Start 1: a", "1/2 Test #1: a ....   Passed    0.02 sec", "    Start 2: b"], "ctest", ended: true, Stopped);

        Assert.Equal((null, null, Stopped), (dotnet.Failed, dotnet.Total, dotnet.Cut));
        Assert.Equal($"dotnet test prints no line as a test starts, and {Stopped}: 1 said failed", dotnet.Untold["failed"]);
        Assert.Equal((1L, 1L, 2L, Stopped), (ctest.Passed, ctest.Failed, ctest.Total, ctest.Cut));
    }

    /// <summary>
    /// How many of its tests ended is told by Microsoft's testing platform's word of it as it goes, whatever each came to,
    /// until it sums them: how many passed stays untold, and a failure printed since is counted beside it. Red where the word
    /// is read as so many passed, or stands beside the sum.
    /// </summary>
    /// <param name="lines">What it printed.</param>
    /// <param name="ended">Whether it has ended.</param>
    /// <param name="many">How many ended by its word; <see langword="null"/> where the counts say it.</param>
    /// <param name="passed">How many passed.</param>
    /// <param name="failed">How many failed.</param>
    [Theory]
    [InlineData("running... 5 completed, 1 failed \u00a6 active: a", false, 5L, null, 1L)]
    [InlineData("running... 5 completed, 0 failed \u00a6 active: a|running... 9 completed, 0 failed \u00a6 active: b", false, 9L, null, 0L)]
    [InlineData("running... 5 completed, 0 failed \u00a6 active: a||Test run summary: Failed!|  total: 7|  failed: 1|  succeeded: 6|  skipped: 0|  duration: 2ms", true, null, 6L, 1L)]
    public void WhatTheRunnerSaysAsItGoes_IsHowManyEnded_NeverHowManyPassed(string lines, bool ended, long? many, long? passed, long? failed)
    {
        var counts = PhaseParsers.CountsOf(
            lines.Split('|').Select((line, at) => new NumberedLine(at + 1, at + 1, line.Replace('\u00a6', '|')) { At = at }),
            PhaseParsers.ForTests(new HarnessConfig(), "dotnet", null),
            ended);

        Assert.Equal((many, passed, failed), (counts.EndedSoFar, counts.Passed, counts.Failed));
    }

    /// <summary>
    /// The one test dart names as running keeps the line that first named it, however often a count line names it again, and
    /// none runs once dart says its tests are over. Red where its time begins again at each count line.
    /// </summary>
    [Fact]
    public void ATestDartNamesAgain_KeepsTheLineItBeganAt()
    {
        string[] lines =
        [
            "00:00 +0: test/a_test.dart: slow",
            "00:01 +1: test/a_test.dart: slow",
            "00:02 +2: test/a_test.dart: slow",
            "00:03 +3: All tests passed!",
        ];

        Assert.Equal([1], Counts(lines[..3], "dart", ended: false).Started!.Select(test => test.Line));
        Assert.Empty(Counts(lines, "dart", ended: false).Started!);
        Assert.Equal("dart test: 3 passed, 0 failed, 0 skipped, of 3; now: none", Said(Counts(lines, "dart", ended: true)));
    }

    /// <summary>
    /// dart test's counts are told by each of its reporters' last line: the github one's, which counts apart what passed as it
    /// was run again, and the failures-only one's, whose lines tell no clock; a line of that form a test prints beside lines
    /// that tell one is the test's own.
    /// </summary>
    /// <param name="lines">What it printed, by line.</param>
    /// <param name="counts">What is told of it.</param>
    [Theory]
    [InlineData("::group::✅ Passing tests|✅ b|::endgroup::||🎉 1 test passed, 1 skipped.", "dart test: 1 passed, 0 failed, 1 skipped, of 2; now: none")]
    [InlineData("::error::2 tests passed, 2 failed, 1 flaky, 2 skipped.", "dart test: 3 passed, 2 failed, 2 skipped, of 7; now: none")]
    [InlineData("🎉 2 tests passed.|🎉 3 tests passed.", "dart test: 5 passed, 0 failed, 0 skipped, of 5; now: none")]
    [InlineData("+2 ~1: test/a_test.dart: b|+2 ~2 -2: Some tests failed.", "dart test: 2 passed, 2 failed, 2 skipped, of 6; now: none")]
    [InlineData("00:00 +0: a|+9: mine|00:00 +1: All tests passed!", "dart test: 1 passed, 0 failed, 0 skipped, of 1; now: none")]
    public void EachOfDartsReporters_TellsItsCounts(string lines, string counts)
        => Assert.Equal(counts, Said(Counts(lines.Split('|'), "dart", ended: true)));

    private static string[] Fixture(string name)
        => File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "results", name, "output.txt")).ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    /// <summary>The counts of <paramref name="lines"/>, a phase's output, read by the parsers of a test phase run by <paramref name="runner"/>, each line where it stands in a log of one-byte endings.</summary>
    private static TalliedTests Counts(IReadOnlyList<string> lines, string runner, bool ended, string? cut = null)
    {
        var numbered = new List<NumberedLine>();
        var at = 0L;

        foreach (var line in lines)
        {
            numbered.Add(new NumberedLine(numbered.Count + 1, numbered.Count + 1, line) { At = at });
            at += System.Text.Encoding.UTF8.GetByteCount(line) + 1;
        }

        var parsers = PhaseParsers.ForTests(new HarnessConfig(), runner, null);
        var counted = PhaseParsers.Counting(parsers);
        (long? Done, long? Total) running = (null, null);

        foreach (var line in numbered)
        {
            running = counted.Read(line.Text, line.Number);
        }

        // Counted a line at a time, as a call's progress shows them, they are what the same lines tell read as one log.
        var told = PhaseParsers.CountsOf(numbered, parsers, ended: false);
        Assert.Equal((told.Passed + (told.Failed ?? 0) + (told.Skipped ?? 0), told.Total), running);

        return PhaseParsers.CountsOf(numbered, parsers, ended, cut);
    }

    /// <summary>The counts in one line, each untold one with why.</summary>
    private static string Said(TalliedTests counts)
    {
        string Count(long? count, string name, string after) => count is { } told ? $"{told}{after}" : $"{name}untold ({counts.Untold[name.Trim() is { Length: > 0 } key ? key : "total"]})";

        var now = counts.Started is not { } started ? $"untold ({counts.Untold["current"]})"
            : started.Count == 0 ? "none"
            : string.Join(", ", started.Select(test => $"{test.Name} (line {test.Line})"));

        return $"{counts.Runner ?? "nothing"}: {Count(counts.Passed, "passed ", " passed")}, {Count(counts.Failed, "failed ", " failed")}, {Count(counts.Skipped, "skipped ", " skipped")}, "
            + $"of {Count(counts.Total, string.Empty, string.Empty)}{(counts.TotalSaid is { } said ? $" ({said})" : string.Empty)}; now: {now}";
    }
}
