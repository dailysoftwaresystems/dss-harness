using System.Text;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>Every test a structured results file names, whatever it came to, with its class and how long it took.</summary>
public sealed class ReportedTestsTests
{
    /// <summary>
    /// A TRX names a test's class and method in its definitions and not in its results, whose names are only shown: a test
    /// shown by a name of its own, one skipped and each row of a theory are all read by the class and method they are of.
    /// </summary>
    [Theory]
    [InlineData("vstest")]
    [InlineData("testing-platform")]
    [InlineData("xunit-v3")]
    public void A_trx_names_each_result_by_its_class_and_method(string runner)
    {
        var tests = Read(ShardFixtures.Text(runner, "T.trx"));

        Assert.Equal(18, tests.Count);
        Assert.Equal(
            [
                "Alpha.Named.Said", "Alpha.Named.Skipped", "Alpha.OfInt.Inherited", "Alpha.OfInt.Own", "Alpha.OfText.Inherited",
                "Alpha.Outer+Inner.Deep", "Alpha.Outer.Shallow", "Alpha.Plain.One", "Alpha.Plain.Two", "Alpha.Plainer.One",
                "Alpha.Rows.Each", "Alpha.Rows.Each", "Alpha.Rows.Each", "Alpha.Rows.Each",
                "Beta.Alpha.Plain.One", "Beta.Alpha.Plain.Three", "Global.Here", "Réservé.Ça",
            ],
            tests.Select(test => test.Full).Order(StringComparer.Ordinal));
        Assert.All(tests, test => Assert.NotNull(test.Seconds));
        Assert.Equal(["Alpha.Named.Skipped"], tests.Where(test => !test.Ran).Select(test => test.Full));
    }

    /// <summary>A JUnit report of ctest's names a test once, whatever its name holds, one disabled and one red among them.</summary>
    [Fact]
    public void A_ctest_report_names_each_test_once()
    {
        var tests = Read(ShardFixtures.Text("ctest", "results.xml"));

        Assert.Equal(["plain", "a b (c) [d].*+?^$|", "né 你好", "off", "fails"], tests.Select(test => test.Full));
        Assert.Equal(0.0189919, tests[0].Seconds);
        Assert.All(tests, test => Assert.Null(test.Class));
        Assert.Equal(["off"], tests.Where(test => !test.Ran).Select(test => test.Full));
    }

    /// <summary>
    /// A test each form says was not run - skipped, disabled, or left for a run that asks for it by name - is told from one
    /// that ran, whatever that came to; and one that ran and did not pass is red - by the rule the form's failures are read
    /// by, so a case JUnit names a failure or an error of, and a TRX result that failed, errored, timed out, was aborted or
    /// lost its runner, each is red, and one that passed, was skipped or was never run is not.
    /// </summary>
    [Theory]
    [InlineData("""<testsuite><testcase name="a" status="run"/></testsuite>""", true, false)]
    [InlineData("""<testsuite><testcase name="a" status="fail"><failure/></testcase></testsuite>""", true, true)]
    [InlineData("""<testsuite><testcase name="a"><error message="it threw"/></testcase></testsuite>""", true, true)]
    [InlineData("""<testsuite><testcase name="a" status="disabled"/></testsuite>""", false, false)]
    [InlineData("""<testsuite><testcase name="a" status="notrun"/></testsuite>""", false, false)]
    [InlineData("""<testsuite><testcase name="a"><skipped message="not today"/></testcase></testsuite>""", false, false)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Passed"/></Results></TestRun>""", true, false)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Failed"/></Results></TestRun>""", true, true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Error"/></Results></TestRun>""", true, true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Timeout"/></Results></TestRun>""", true, true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Aborted"/></Results></TestRun>""", true, true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Disconnected"/></Results></TestRun>""", true, true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="NotExecuted"/></Results></TestRun>""", false, false)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="NotRunnable"/></Results></TestRun>""", false, false)]
    public void A_test_that_did_not_run_is_told_from_one_that_did(string report, bool ran, bool red)
        => Assert.Equal([new ReportedTest("a", null, null, ran) { Red = red }], Read(report));

    /// <summary>
    /// Every test a report says red is named, however many: a JUnit report and a TRX of 120 red tests each name 120, where
    /// the digest beside them keeps the first 50 for a reader - nothing that names them for a run again is cut.
    /// </summary>
    [Fact]
    public void Every_red_test_of_a_report_is_named_however_many()
    {
        var names = Enumerable.Range(1, 120).Select(at => $"t{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        var junit = $"<testsuite>{string.Concat(names.Select(name => $"<testcase classname=\"Suite\" name=\"{name}\"><failure message=\"no\"/></testcase>"))}</testsuite>";
        var trx = $"<TestRun><Results>{string.Concat(names.Select(name => $"<UnitTestResult testName=\"Suite.{name}\" outcome=\"Failed\"/>"))}</Results></TestRun>";

        Assert.Equal([.. names.Select(name => $"Suite.{name}")], Read(junit).Where(test => test.Red).Select(test => test.Full));
        Assert.Equal([.. names.Select(name => $"Suite.{name}")], Read(trx).Where(test => test.Red).Select(test => test.Full));
        Assert.True(names.Count > ResultDigest.Bound, "the report names more red tests than the digest keeps");
    }

    /// <summary>
    /// Catch2's, doctest's and Boost.Test's own reports each say which test reddened, by the word each writes for it, in the
    /// least of each form: a Boost.Test case that aborted is red as one that failed, and one skipped is not.
    /// </summary>
    [Theory]
    [InlineData("""<Catch2TestRun><TestCase name="a"><OverallResult success="false" skips="0"/></TestCase></Catch2TestRun>""", true)]
    [InlineData("""<Catch2TestRun><TestCase name="a"><OverallResult success="true" skips="0"/></TestCase></Catch2TestRun>""", false)]
    [InlineData("""<doctest><TestSuite><TestCase name="a"><OverallResultsAsserts successes="0" failures="1" test_case_success="false"/></TestCase></TestSuite></doctest>""", true)]
    [InlineData("""<doctest><TestSuite><TestCase name="a"><OverallResultsAsserts successes="1" failures="0" test_case_success="true"/></TestCase></TestSuite></doctest>""", false)]
    [InlineData("""<TestResult><TestSuite name="master"><TestCase name="a" result="failed"/></TestSuite></TestResult>""", true)]
    [InlineData("""<TestResult><TestSuite name="master"><TestCase name="a" result="aborted"/></TestSuite></TestResult>""", true)]
    [InlineData("""<TestResult><TestSuite name="master"><TestCase name="a" result="passed"/></TestSuite></TestResult>""", false)]
    [InlineData("""<TestResult><TestSuite name="master"><TestCase name="a" result="skipped"/></TestSuite></TestResult>""", false)]
    public void A_frameworks_own_report_says_which_test_reddened(string report, bool red)
        => Assert.Equal([red], Read(report).Select(test => test.Red));

    /// <summary>A result whose definition the file does not hold - a run cut short before it wrote them - is read by its shown name.</summary>
    [Fact]
    public void A_trx_result_without_its_definition_is_read_by_its_shown_name()
    {
        var tests = Read(
            """
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
            <UnitTestResult testId="1" testName="A.B.C" duration="00:00:01.5000000" outcome="Passed" />
            </Results></TestRun>
            """);

        Assert.Equal([new ReportedTest("A.B.C", null, 1.5)], tests);
    }

    /// <summary>
    /// What a file a crash cut short named before its break is read, and the break is said: a JUnit report's, and a TRX's.
    /// A whole element with nothing between it and the break is read too, however it ends, and one the break is in is not.
    /// </summary>
    [Theory]
    [InlineData("<testsuite><testcase name=\"a\" classname=\"a\"/><testcase na")]
    [InlineData("<testsuite><testcase name=\"a\" classname=\"a\"><system-out>a</system-out></testcase><testcase na")]
    [InlineData("<testsuite><testcase name=\"a\" classname=\"a\"></testcase><testcase name=\"b\"><system-out>b")]
    [InlineData("<testsuite><testcase name=\"a\" classname=\"a\"/>")]
    [InlineData("<testsuite><testcase name=\"a\" classname=\"a\"/>\n<testcase na")]
    [InlineData("<TestRun><Results><UnitTestResult testId=\"1\" testName=\"a\"/><UnitTestRes")]
    [InlineData("<TestRun><Results><UnitTestResult testId=\"1\" testName=\"a\"><Output/></UnitTestResult><UnitTestRes")]
    [InlineData("<TestRun><Results><UnitTestResult testId=\"1\" testName=\"a\"/><UnitTestResult testId=\"2\" testName=\"b\"><Output>")]
    [InlineData("<TestRun><Results><UnitTestResult testId=\"1\" testName=\"a\"/>")]
    [InlineData("<TestRun><Results><UnitTestResult testId=\"1\" testName=\"a\"/>\n<UnitTestRes")]
    public void A_file_cut_short_gives_what_it_held_and_says_the_break(string cut)
    {
        var tests = new List<ReportedTest>();
        var problem = ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(cut)), tests.Add);

        Assert.Equal([new ReportedTest("a", null, null)], tests);
        Assert.StartsWith("it is no XML: ", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stream of Dart's, captured from test 1.31.1, names each test once with its source file as Dart wrote it and the
    /// time between its start and its end; the hidden test that is a file's loading is told as that, and is no test that ran.
    /// </summary>
    [Fact]
    public void A_dart_stream_names_each_test_and_each_file_it_loaded()
    {
        const string source = "test\\store_test.dart";

        var tests = Read(File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "results", "dart-json", "output.jsonl")));

        Assert.Equal(
            [
                new ReportedTest(source, null, 0.248, Ran: false) { Source = source, Loaded = true },
                new ReportedTest("charge adds one", null, 0.012) { Source = source, Red = true },
                new ReportedTest("load finds its record", null, 0.001) { Source = source, Red = true },
                new ReportedTest("keeps its records", null, 0) { Source = source },
            ],
            tests);
    }

    /// <summary>
    /// A test of Dart's stream is red by the rule its failures are read by: one that ended other than in success, and one an
    /// error names after it ended in success, as the protocol says such an error fails it; one skipped, and one that passed
    /// with no error after, are not. A file that could not be loaded is red too, by the loading test Dart shows where it
    /// ends in error.
    /// </summary>
    [Fact]
    public void A_dart_test_is_red_where_it_failed_or_an_error_named_it_after_it_passed()
    {
        var stream = string.Join(
            '\n',
            """{"protocolVersion":"0.1.1","type":"start","time":0}""",
            """{"suite":{"id":0,"platform":"vm","path":"test/a_test.dart"},"type":"suite","time":0}""",
            """{"suite":{"id":1,"platform":"vm","path":"test/b_test.dart"},"type":"suite","time":0}""",
            """{"test":{"id":2,"name":"loading test/b_test.dart","suiteID":1},"type":"testStart","time":1}""",
            """{"testID":2,"error":"it does not compile","stackTrace":"","isFailure":false,"type":"error","time":2}""",
            """{"testID":2,"result":"error","skipped":false,"hidden":false,"type":"testDone","time":2}""",
            """{"test":{"id":3,"name":"adds","suiteID":0},"type":"testStart","time":3}""",
            """{"testID":3,"result":"success","skipped":false,"hidden":false,"type":"testDone","time":4}""",
            """{"test":{"id":4,"name":"leaks","suiteID":0},"type":"testStart","time":5}""",
            """{"testID":4,"result":"success","skipped":false,"hidden":false,"type":"testDone","time":6}""",
            """{"testID":4,"error":"This test failed after it had already completed.","stackTrace":"","isFailure":false,"type":"error","time":7}""",
            """{"test":{"id":5,"name":"fails","suiteID":0},"type":"testStart","time":8}""",
            """{"testID":5,"result":"failure","skipped":false,"hidden":false,"type":"testDone","time":9}""",
            """{"test":{"id":6,"name":"waits","suiteID":0},"type":"testStart","time":10}""",
            """{"testID":6,"result":"success","skipped":true,"hidden":false,"type":"testDone","time":10}""",
            """{"success":false,"type":"done","time":11}""");

        Assert.Equal(
            [("loading test/b_test.dart", true), ("adds", false), ("leaks", true), ("fails", true), ("waits", false)],
            Read(stream).Select(test => (test.Name, test.Red)));
    }

    /// <summary>
    /// A stream of Dart's is whole only where its last event says how the run ended: without it, or where the runner was
    /// closed first, what stands before is told, and that the rest is missing. A line that is no event is said, and a test
    /// that was skipped did not run. What each event holds is as Dart documents its reporter.
    /// </summary>
    [Theory]
    [InlineData("", "it ends before its run did")]
    [InlineData("""{"success":null,"type":"done","time":9}""", "it ends before its run did")]
    [InlineData("""{"success":true,"type":"done","time":9}""", null)]
    [InlineData("""{"success":false,"type":"done","time":9}""", null)]
    [InlineData("""{"testID":7,"result":"success","type":"testDone","time":9}""", "1 of its lines is no event of the stream, the first line 5")]
    [InlineData("{\"succ", "1 of its lines is no event of the stream, the first line 5")]
    public void A_dart_stream_is_whole_where_it_says_how_its_run_ended(string last, string? problem)
    {
        var tests = new List<ReportedTest>();
        var stream = string.Join(
            '\n',
            """{"protocolVersion":"0.1.1","type":"start","time":0}""",
            """{"suite":{"id":0,"platform":"vm","path":"test/a_test.dart"},"type":"suite","time":0}""",
            """{"test":{"id":3,"name":"adds","suiteID":0},"type":"testStart","time":1}""",
            """{"testID":3,"result":"success","skipped":true,"hidden":false,"type":"testDone","time":2}""",
            last);

        Assert.Equal(problem, ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(stream)), tests.Add));
        Assert.Equal([new ReportedTest("adds", null, 0.001, Ran: false) { Source = "test/a_test.dart" }], tests);
    }

    /// <summary>
    /// jest's report, which vitest writes too, names each test of each file by its whole name, with the file; one that did
    /// not run - left out by a name, or still to be written - took no time, and one that ran and says none is not timed.
    /// Each file is told too, with what it took beside its tests, which may be nothing, and so is one whose tests are none:
    /// it could not be loaded, and is red. One that failed is red, and so is a file that failed of itself, none of its tests
    /// red. The form is the one jest 30.5.2's source and vitest 4.1.12's write; what each wrote of a
    /// project's whole run is read in <see cref="ShardCapturesTests"/>.
    /// </summary>
    [Fact]
    public void A_jest_report_names_each_test_and_each_file()
        => Assert.Equal(
            [
                new ReportedTest("store keeps", null, 0.25) { Source = "/app/a.test.js" },
                new ReportedTest("store loses", null, null) { Source = "/app/a.test.js", Red = true },
                new ReportedTest("store waits", null, 0, Ran: false) { Source = "/app/a.test.js" },
                new ReportedTest("untold", null, 0, Ran: false) { Source = "/app/a.test.js" },
                new ReportedTest("/app/a.test.js", null, 0.75, Ran: false) { Source = "/app/a.test.js", Loaded = true },
                new ReportedTest("/app/b.test.js", null, 0, Ran: false) { Source = "/app/b.test.js", Loaded = true, Red = true },
            ],
            Read("""
                {"numTotalTests":4,"coverageMap":{"testResults":[1]},"success":false,"testResults":[
                {"name":"/app/a.test.js","status":"failed","startTime":1000,"endTime":2000,"assertionResults":[
                {"fullName":"store keeps","title":"keeps","status":"passed","duration":250},
                {"fullName":"store loses","title":"loses","status":"failed"},
                {"fullName":"store waits","title":"waits","status":"pending","duration":null},
                {"title":"untold","status":"todo"}]},
                {"name":"/app/b.test.js","status":"failed","assertionResults":[],"message":"it could not be loaded"}],"openHandles":[]}
                """));

    /// <summary>
    /// Playwright's report names each test of each of its projects, by its titles, with its project and its file below
    /// where the report says its files are; each try adds to its time, and one that was never started - with no try, as in a
    /// listing - is not reported. The form is the one Playwright 1.65.1's source writes; what it wrote of a project's whole
    /// run is read in <see cref="ShardCapturesTests"/>.
    /// </summary>
    [Fact]
    public void A_playwright_report_names_each_test_of_each_project_that_started()
        => Assert.Equal(
            [
                new ReportedTest("opens", null, 0.5) { Source = "/app/e2e/a.spec.ts", Project = "chromium" },
                new ReportedTest("opens", null, 0, Ran: false) { Source = "/app/e2e/a.spec.ts", Project = "" },
                new ReportedTest("menu > closed > opens", null, 0.75) { Source = "/app/e2e/a.spec.ts", Project = "chromium" },
                new ReportedTest("signs in", null, 0) { Source = "/app/e2e/sub/b.spec.ts", Project = "chromium", Red = true },
            ],
            Read("""
                {"config":{"rootDir":"/app/e2e","version":"1.65.1","projects":[]},"suites":[
                {"title":"a.spec.ts","file":"a.spec.ts","specs":[
                {"title":"opens","tests":[
                {"projectName":"chromium","results":[{"status":"passed","duration":500}]},
                {"projectName":"","results":[{"status":"skipped","duration":0}]},
                {"projectName":"webkit","results":[]}]}],
                "suites":[{"title":"menu","specs":[],"suites":[{"title":"closed","specs":[{"title":"opens","tests":[
                {"projectName":"chromium","results":[{"status":"failed","duration":250},{"status":"passed","duration":500}]}]}]}]}]},
                {"title":"sub/b.spec.ts","file":"sub/b.spec.ts","specs":[{"title":"signs in","tests":[{"projectName":"chromium","results":[{"status":"interrupted"}]}]}]}],
                "errors":[],"stats":{}}
                """));

    /// <summary>
    /// Catch2's own report names each test case once, whatever it holds, with how long it took where it says so; one that
    /// skipped is told from one that ran. One a crash cut short gives every test case before it. The form is the one
    /// Catch2 3.16.1's source writes; no capture is here yet.
    /// </summary>
    [Fact]
    public void A_catch2_report_names_each_test_case_once()
    {
        const string report = """
            <?xml version="1.0" encoding="UTF-8"?>
            <Catch2TestRun name="tests" rng-seed="1" xml-format-version="3" catch2-version="3.16.1">
              <TestCase name="adds, &quot;twice&quot;" tags="[math]" filename="a.cpp" line="3">
                <Section name="once" filename="a.cpp" line="5"><OverallResults successes="1" failures="0" expectedFailures="0" skipped="false"/></Section>
                <OverallResult success="true" skips="0" durationInSeconds="0.25"/>
              </TestCase>
              <TestCase name="waits" filename="a.cpp" line="9"><Skip filename="a.cpp" line="10">not today</Skip><OverallResult success="true" skips="1"/></TestCase>
              <TestCase name="crashes" filename="a.cpp" line="12"><FatalErrorCondition filename="a.cpp" line="13">SIGSEGV</FatalErrorCondition>
            """;
        IReadOnlyList<ReportedTest> before = [new("adds, \"twice\"", null, 0.25), new("waits", null, null, Ran: false)];
        var cut = new List<ReportedTest>();
        var problem = ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(report)), cut.Add);

        Assert.StartsWith("it is no XML: ", problem, StringComparison.Ordinal);
        Assert.Equal(before, cut);
        Assert.Equal([.. before, new ReportedTest("crashes", null, null)], Read(report + "</TestCase></Catch2TestRun>"));
    }

    /// <summary>A report in JSON that breaks off gives every file before the break, and the break is said.</summary>
    [Theory]
    [InlineData("""{"testResults":[{"name":"a","assertionResults":[]},{"name":"b","asser""", "a")]
    [InlineData("""{"config":{"rootDir":"/r"},"suites":[{"file":"a","specs":[{"title":"t","tests":[{"results":[{}]}]}]},{"file":"b""", "/r/a")]
    public void A_json_report_cut_short_gives_what_it_held_and_says_the_break(string cut, string source)
    {
        var tests = new List<ReportedTest>();
        var problem = ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(cut)), tests.Add);

        Assert.Equal([source], tests.Select(test => test.Source));
        Assert.StartsWith("it is no whole JSON document: ", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A report in JSON one of whose strings or member names is no Unicode text - half of a surrogate pair escaped alone, as
    /// JavaScript writes a lone one - gives every file before it and says it, in each family a report is read as, and nothing
    /// is thrown.
    /// </summary>
    [Theory]
    [InlineData("""{"testResults":[{"name":"a","assertionResults":[]},{"name":"b \ud800","assertionResults":[]}]}""", "a")]
    [InlineData("""{"testResults":[{"name":"a","assertionResults":[]},{"name":"b","\udc00":[]}]}""", "a")]
    [InlineData("""{"config":{"rootDir":"/r"},"suites":[{"file":"a","specs":[{"title":"t","tests":[{"results":[{}]}]}]},{"file":"b\ud83d","specs":[]}]}""", "/r/a")]
    public void A_json_report_of_a_string_that_is_no_unicode_text_gives_what_it_held_and_says_it(string report, string source)
    {
        var tests = new List<ReportedTest>();
        var problem = ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(report)), tests.Add);

        Assert.Equal([source], tests.Select(test => test.Source));
        Assert.Equal(
            "it is no whole JSON document: a string of it is no Unicode text: half of a surrogate pair stands alone in it, or a byte that "
                + "is no UTF-8 does",
            problem);
    }

    /// <summary>A report in JSON one of whose strings holds a byte that is no UTF-8 gives every file before it and says it, and nothing is thrown.</summary>
    [Fact]
    public void A_json_report_of_a_byte_that_is_no_utf8_gives_what_it_held_and_says_it()
    {
        byte[] report =
        [
            .. Encoding.UTF8.GetBytes("{\"testResults\":[{\"name\":\"a\",\"assertionResults\":[]},{\"name\":\"b"),
            0xC3,
            .. Encoding.UTF8.GetBytes("\",\"assertionResults\":[]}]}"),
        ];
        var tests = new List<ReportedTest>();
        var problem = ResultFiles.ReadTests(() => new MemoryStream(report), tests.Add);

        Assert.Equal(["a"], tests.Select(test => test.Source));
        Assert.StartsWith("it is no whole JSON document: ", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a runner may have listed a test by is its class and its name, and its name twice where the report names no
    /// class, as a JUnit report of a test named as its class is read.
    /// </summary>
    [Fact]
    public void A_test_named_as_its_class_may_be_listed_by_its_name_twice()
    {
        Assert.Equal(["A.b"], new ReportedTest("b", "A", null).Fulls);
        Assert.Equal(["A", "A.A"], Assert.Single(Read("""<testsuite><testcase name="A" classname="A"/></testsuite>""")).Fulls);
    }

    /// <summary>A file of none of the forms that name every test is said to be, and names none.</summary>
    [Theory]
    [InlineData("<html/>", "its root is 'html', which names no test results")]
    [InlineData("{}", "it is JSON, and names no test results")]
    [InlineData("[]", "it is no XML and no JSON, one of which every report of each test is")]
    [InlineData("""{"config":{}}""", "it is no report of Playwright's")]
    [InlineData("", "it is no XML and no JSON, one of which every report of each test is")]
    public void A_file_that_names_no_tests_is_said_to_be(string text, string problem)
        => Assert.Equal(problem, ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), _ => Assert.Fail("It names no test.")));

    private static List<ReportedTest> Read(string text)
    {
        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), tests.Add));
        return tests;
    }
}
