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
    /// that ran, whatever that came to.
    /// </summary>
    [Theory]
    [InlineData("""<testsuite><testcase name="a" status="run"/></testsuite>""", true)]
    [InlineData("""<testsuite><testcase name="a" status="fail"><failure/></testcase></testsuite>""", true)]
    [InlineData("""<testsuite><testcase name="a" status="disabled"/></testsuite>""", false)]
    [InlineData("""<testsuite><testcase name="a" status="notrun"/></testsuite>""", false)]
    [InlineData("""<testsuite><testcase name="a"><skipped message="not today"/></testcase></testsuite>""", false)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Passed"/></Results></TestRun>""", true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="Failed"/></Results></TestRun>""", true)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="NotExecuted"/></Results></TestRun>""", false)]
    [InlineData("""<TestRun><Results><UnitTestResult testName="a" outcome="NotRunnable"/></Results></TestRun>""", false)]
    public void A_test_that_did_not_run_is_told_from_one_that_did(string report, bool ran)
        => Assert.Equal([new ReportedTest("a", null, null, ran)], Read(report));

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

    /// <summary>A file of none of the forms that name every test is said to be, and names none.</summary>
    [Theory]
    [InlineData("<html/>", "its root is 'html', which names no test results")]
    [InlineData("{}", "it is no XML, which every report of each test is")]
    [InlineData("", "it is no XML, which every report of each test is")]
    public void A_file_that_names_no_tests_is_said_to_be(string text, string problem)
        => Assert.Equal(problem, ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), _ => Assert.Fail("It names no test.")));

    private static List<ReportedTest> Read(string text)
    {
        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), tests.Add));
        return tests;
    }
}
