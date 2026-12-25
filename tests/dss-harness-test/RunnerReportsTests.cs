using System.Text;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What the runners that write a report of each test in a form no earlier reader owns - doctest's XML, Boost.Test's XML and
/// Mocha's JSON - named of a project's whole run and of a run of some of it (<c>fixtures/shards</c>), read as a leg's shards
/// read it (<see cref="ResultFiles.ReadTests"/>): every test once, and one that did not run told from one that did, whatever
/// it came to. So, too, is the first real report of Catch2's own XML, whose reader was written from its documentation.
/// </summary>
public sealed class RunnerReportsTests
{
    /// <summary>Where Mocha's capture says its project stood, as its JSON spells a whole path: with <c>\\</c>.</summary>
    private const string Root = @"D:\a\app\app";

    private const string Cart = Root + @"\test\cart.spec.js";

    private const string Sub = Root + @"\test\sub\b.spec.js";

    /// <summary>
    /// Every test case doctest's report names, in its order: the file's, each suite's, and one marked to skip among the file's.
    /// A name written across two lines comes back with a blank in place of the break, for the report writes it in an attribute.
    /// </summary>
    private static readonly string[] Doctest =
    [
        "adds", "  Scenario: a cart empties", "in a suite", "decorated", "  Scenario: nested scenario", "in a begun suite", "in a decorated suite",
        "holds a fixture", "sizes<int>", "sizes<double>", "shapes<char>", "shapes<long>", "shapes<float>", "shapes<short>", "skips", "expected failure", "fails",
        "with a, comma and \\ backslash", "with * stars? and", "Adds", "a \"quoted\" name", "with : colons and / slashes", "over two lines", "café ✓", "twice", "twice",
    ];

    /// <summary>Every test case Boost.Test's report of the whole run names, in its order, by its path: the disabled one is nowhere.</summary>
    private static readonly string[] Boost =
    [
        "shop/adds", "shop/cart/holds", "shop/cart/decorated", "sizes<int>", "sizes<char>", "fills<int>", "fills<char>", "prices/_0", "prices/_1", "prices/_2",
        "pairs/_0", "pairs/_1", "totals/_0", "totals/_1", "named/_0", "named/_1", "expected", "fails", "outside_every_suite", "outer/inner/deep", "registered",
        "adds two", "Shop__sell", "with_value_0", "with_value_1", "grows<int>", "grows<long>", "a_ b _ c _ d _ e _ f _ g_ h",
    ];

    /// <summary>
    /// doctest's report names each test case once, under its suites; one that ran is told as one, whatever it came to - a
    /// failure among them - and one marked to skip, named with no results, as loaded, not run. The one whose results say it
    /// did not pass is red, and the expected failure, which passed so, is not.
    /// </summary>
    [Fact]
    public void A_doctest_report_names_each_test_case_once_and_one_that_did_not_run_from_one_that_did()
    {
        var tests = Read(ShardFixtures.Text("doctest", "whole-report.xml"));

        Assert.Equal(Doctest, tests.Select(test => test.Name));
        Assert.Equal([.. Doctest.Where(name => name != "skips")], tests.Where(test => test.Ran).Select(test => test.Name));
        Assert.Equal([new ReportedTest("skips", null, null, Ran: false) { Loaded = true }], tests.Where(test => test.Loaded));
        Assert.Equal(["fails"], tests.Where(test => test.Red).Select(test => test.Name));
        Assert.All(tests, test => Assert.Null(test.Class));
        Assert.All(tests, test => Assert.Null(test.Seconds));
        Assert.All(tests, test => Assert.Null(test.Source));
    }

    /// <summary>
    /// A report of a run of some of the program names every test case of it, as 2.5.3 measured of <c>--test-case=adds</c>,
    /// which runs <c>adds</c> and <c>Adds</c>: those the filter left out are told as loaded, not run, so that a shard is
    /// held to the tests it was given; a run that chose nothing tells them all so.
    /// </summary>
    /// <param name="capture">The capture of the run.</param>
    /// <param name="ran">The names that ran, by a <c>|</c>.</param>
    [Theory]
    [InlineData("filter-one.xml", "adds|Adds")]
    [InlineData("filter-none.xml", "")]
    public void A_doctest_report_of_a_run_of_some_names_every_test_case_and_tells_the_rest_as_loaded_not_run(string capture, string ran)
    {
        var chosen = ran.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var tests = Read(ShardFixtures.Text("doctest", capture));

        Assert.Equal(Doctest, tests.Select(test => test.Name));
        Assert.Equal(chosen, tests.Where(test => test.Ran).Select(test => test.Name));
        Assert.Equal([.. Doctest.Where(name => !chosen.Contains(name, StringComparer.Ordinal))], tests.Where(test => test.Loaded).Select(test => test.Name));
        Assert.All(tests.Where(test => test.Loaded), test => Assert.False(test.Ran));
        Assert.All(tests.Where(test => test.Ran), test => Assert.False(test.Loaded));
    }

    /// <summary>
    /// What a doctest test case took is its results' <c>duration</c>, in seconds, which doctest writes given
    /// <c>--duration=true</c> as each shard is (its source, <c>XmlReporter::test_case_end</c>): read as the number it is, and
    /// none for a case that did not run.
    /// </summary>
    [Fact]
    public void A_doctest_report_given_its_durations_says_what_each_test_case_took()
        => Assert.Equal(
            [new ReportedTest("adds", null, 0.000123), new ReportedTest("later", null, null, Ran: false) { Loaded = true }],
            Read("""
                <?xml version="1.0" encoding="UTF-8"?>
                <doctest binary="units" version="2.5.3">
                  <TestSuite>
                    <TestCase name="adds" filename="units.cpp" line="27">
                      <OverallResultsAsserts successes="1" failures="0" test_case_success="true" duration="0.000123"/>
                    </TestCase>
                    <TestCase name="later" filename="units.cpp" line="32" skipped="true"/>
                  </TestSuite>
                </doctest>
                """));

    /// <summary>doctest's listing has the report's root and its test cases directly under it: read as a report it is refused, and names none that ran.</summary>
    [Fact]
    public void A_doctest_listing_read_as_a_report_names_none_that_ran()
    {
        var tests = new List<ReportedTest>();

        Assert.Equal(
            "it is a listing of tests, and names none that ran",
            ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(ShardFixtures.Text("doctest", "list.xml"))), tests.Add));
        Assert.Empty(tests);
    }

    /// <summary>
    /// A doctest report a crash cut short gives every whole test case before the break and says it: one read whole as its end
    /// is reached, so a break inside the next one loses that one alone, and a break before the first names none.
    /// </summary>
    [Fact]
    public void A_doctest_report_cut_short_gives_each_whole_test_case_before_the_break()
    {
        var whole = ShardFixtures.Text("doctest", "whole-report.xml");

        foreach (var (cut, told) in new (string, string[])[]
                 {
                     (whole[..(whole.IndexOf("<TestCase name=\"  Scenario: a cart empties\"", StringComparison.Ordinal) + "<TestCase n".Length)], ["adds"]),
                     (whole[..(whole.IndexOf("<TestCase name=\"adds\"", StringComparison.Ordinal) + "<TestCase n".Length)], []),
                     (whole[..(whole.IndexOf("<TestCase name=\"fails\"", StringComparison.Ordinal) + "<TestCase n".Length)], Doctest[..16]),
                 })
        {
            var tests = ReadCut(cut, out var problem);

            Assert.StartsWith("it is no XML: ", problem, StringComparison.Ordinal);
            Assert.Equal(told, tests.Select(test => test.Name));
        }
    }

    /// <summary>
    /// Boost.Test's report names each test case that ran once, by its path from the master suite, with no class and no time;
    /// the one whose result is <c>failed</c> is red, and the one that passed with its expected failure is not.
    /// </summary>
    [Fact]
    public void A_boost_report_names_each_test_case_that_ran_once_by_its_path()
    {
        var tests = Read(ShardFixtures.Text("boost", "whole-report.xml"));

        Assert.Equal([.. Boost.Select(path => new ReportedTest(path, null, null) { Red = path == "fails" })], tests);
    }

    /// <summary>
    /// A test case told to depend on another has that one run first wherever it runs, as 1.92.0 measured of
    /// <c>--run_test=shop/cart/holds</c>: the report names the dependency too, which the strategy tells of (<see cref="BoostTestShardsTests"/>).
    /// </summary>
    [Fact]
    public void A_boost_report_of_one_test_case_names_the_one_it_depends_on_too()
        => Assert.Equal(
            [new ReportedTest("shop/adds", null, null), new ReportedTest("shop/cart/holds", null, null)],
            Read(ShardFixtures.Text("boost", "run-one-report.xml")));

    /// <summary>A Boost.Test report a crash cut short gives each test case before the break and says it.</summary>
    [Fact]
    public void A_boost_report_cut_short_gives_each_test_case_before_the_break()
    {
        var whole = ShardFixtures.Text("boost", "whole-report.xml");
        var at = whole.IndexOf("<TestCase name=\"sizes&lt;char&gt;\"", StringComparison.Ordinal) + "<TestCase na".Length;
        var tests = ReadCut(whole[..at], out var problem);

        Assert.StartsWith("it is no XML: ", problem, StringComparison.Ordinal);
        Assert.Equal([.. Boost.Take(4).Select(path => new ReportedTest(path, null, null))], tests);
    }

    /// <summary>
    /// Mocha's report names each test once by its full title, with its file and what it took; the ones its pending list names
    /// again did not run and took nothing, and one that failed ran, and is red: each its failures list names again.
    /// </summary>
    [Fact]
    public void A_mocha_report_names_each_test_once_by_its_full_title_with_its_file()
    {
        const string special = @"special (chars) [here] + * ? ^ $ | \ / ";

        var tests = Read(ShardFixtures.Text("mocha", "whole.json"));

        Assert.Equal(
            [
                new ReportedTest("cart adds", null, 0) { Source = Cart },
                new ReportedTest("cart removes", null, 0) { Source = Cart },
                new ReportedTest("cart waits", null, 0) { Source = Cart },
                new ReportedTest("cart fails", null, 0.001) { Source = Cart, Red = true },
                new ReportedTest("cart when empty counts nothing", null, 0) { Source = Cart },
                new ReportedTest("cart when empty deeply counts nothing", null, 0) { Source = Cart },
                new ReportedTest("order adds", null, 0) { Source = Cart },
                new ReportedTest(special + @"a.b|c (d) [e] f+ g* h? i$ j^ k\l /m", null, 0) { Source = Cart },
                new ReportedTest(special + "adds", null, 0) { Source = Cart },
                new ReportedTest(special + "adds more", null, 0) { Source = Cart },
                new ReportedTest(special + "café ✓", null, 0) { Source = Cart },
                new ReportedTest("pending is pending by name", null, 0) { Source = Sub, Red = true },
                new ReportedTest("pending is pending by xit", null, 0, Ran: false) { Source = Sub },
                new ReportedTest("pending skips itself", null, 0, Ran: false) { Source = Sub },
                new ReportedTest("pending multiplies", null, 0) { Source = Sub },
                new ReportedTest("a pending group never runs", null, 0, Ran: false) { Source = Sub },
                new ReportedTest("rows holds a|b", null, 0) { Source = Sub },
                new ReportedTest("rows holds c & d", null, 0) { Source = Sub },
            ],
            tests);
    }

    /// <summary>
    /// A test of Mocha's did not run where its pending list names one of its file and full title, as many as it names: of two
    /// alike in two files, the one of the file the list names; of two alike in one file, one.
    /// </summary>
    [Fact]
    public void A_mocha_test_did_not_run_as_often_as_its_pending_list_names_its_file_and_full_title()
        => Assert.Equal(
            [
                new ReportedTest("cart adds", null, 0.001) { Source = "a.spec.js" },
                new ReportedTest("cart adds", null, 0, Ran: false) { Source = "b.spec.js" },
                new ReportedTest("cart waits", null, 0, Ran: false) { Source = "a.spec.js" },
                new ReportedTest("cart waits", null, null) { Source = "a.spec.js" },
            ],
            Read("""
                {"stats":{"tests":4},"tests":[
                {"title":"adds","fullTitle":"cart adds","file":"a.spec.js","duration":1},
                {"title":"adds","fullTitle":"cart adds","file":"b.spec.js"},
                {"title":"waits","fullTitle":"cart waits","file":"a.spec.js"},
                {"title":"waits","fullTitle":"cart waits","file":"a.spec.js"}],
                "pending":[{"title":"adds","fullTitle":"cart adds","file":"b.spec.js"},{"title":"waits","fullTitle":"cart waits","file":"a.spec.js"}]}
                """));

    /// <summary>
    /// A test of Mocha's is red where its failures list names one of its file and full title, as many as it names: of two
    /// alike in one file, one failed, one is red; of two alike in two files, the one of the file the list names. A hook's
    /// failure, whose full title is the hook's, names no test: it is told after the tests as a red failure of its file that
    /// is no test, so a reader holding reds to the tests that ran sees one it cannot place.
    /// </summary>
    [Fact]
    public void A_mocha_test_is_red_as_often_as_its_failures_list_names_its_file_and_full_title()
        => Assert.Equal(
            [
                ("cart adds", "a.spec.js", true, false),
                ("cart adds", "a.spec.js", false, false),
                ("cart adds", "b.spec.js", false, false),
                ("cart keeps", "b.spec.js", false, false),
                ("cart \"before all\" hook", "b.spec.js", true, true),
            ],
            Read("""
                {"stats":{"tests":4},"tests":[
                {"title":"adds","fullTitle":"cart adds","file":"a.spec.js","duration":1},
                {"title":"adds","fullTitle":"cart adds","file":"a.spec.js","duration":1},
                {"title":"adds","fullTitle":"cart adds","file":"b.spec.js","duration":1},
                {"title":"keeps","fullTitle":"cart keeps","file":"b.spec.js","duration":1}],
                "pending":[],
                "failures":[{"title":"adds","fullTitle":"cart adds","file":"a.spec.js"},{"title":"\"before all\" hook","fullTitle":"cart \"before all\" hook","file":"b.spec.js"}]}
                """).Select(test => (test.Name, test.Source, test.Red, test.Loaded)));

    /// <summary>
    /// A Mocha report a crash cut short gives the tests its list held before the break - as far as its pending ones were read -
    /// and says the break.
    /// </summary>
    [Fact]
    public void A_mocha_report_cut_short_gives_the_tests_it_held_and_says_the_break()
    {
        var tests = ReadCut(
            """{"stats":{"tests":3},"tests":[{"title":"adds","fullTitle":"cart adds","file":"D:\\a\\app\\app\\test\\cart.spec.js","duration":0},{"title":"waits","fullTitle":"cart waits","file":"D:\\a\\app\\app\\test\\cart.spec.js"},{"title":"rem""",
            out var problem);

        Assert.StartsWith("it is no whole JSON document: ", problem, StringComparison.Ordinal);
        Assert.Equal([new ReportedTest("cart adds", null, 0) { Source = Cart }, new ReportedTest("cart waits", null, null) { Source = Cart }], tests);
    }

    /// <summary>
    /// Catch2 3.16.1's XML report of its whole run names each test case that ran once, in the order it ran them, with what each
    /// took; one that skipped itself as one that did not run, and one that failed as one that did, and red. A name written across two
    /// lines comes back with a blank in place of the break, for the report writes it in an attribute; a hidden test is nowhere.
    /// </summary>
    [Fact]
    public void A_catch2_report_names_each_test_case_that_ran_once_with_what_it_took()
        => Assert.Equal(
            [
                new ReportedTest("sizes - int", null, 0.000174), new ReportedTest("counts - 1", null, 0.000103),
                new ReportedTest("Anonymous test case 1", null, 8.7e-05), new ReportedTest("café ✓", null, 0.000512),
                new ReportedTest("with * stars? and", null, 4.6e-05), new ReportedTest("fills - std::vector<int>", null, 4.2e-05),
                new ReportedTest("adds by itself", null, 4.2e-05), new ReportedTest("with a, comma", null, 4.2e-05),
                new ReportedTest("over two lines", null, 4.2e-05), new ReportedTest("fails", null, 0.000273) { Red = true },
                new ReportedTest("two [brackets] in the name", null, 4.4e-05), new ReportedTest("counts - 2", null, 4.2e-05),
                new ReportedTest("Scenario: a cart empties", null, 0.000241), new ReportedTest("fills - std::list<int>", null, 4.3e-05),
                new ReportedTest("a \"quoted\" \\ backslash", null, 6.5e-05), new ReportedTest("checks", null, 7.2e-05),
                new ReportedTest("keeps", null, 4.6e-05), new ReportedTest("sizes - double", null, 4.3e-05),
                new ReportedTest("asserts nothing", null, 4.1e-05), new ReportedTest("adds", null, 0.000283),
                new ReportedTest("Adds", null, 4.3e-05), new ReportedTest("skips", null, 0.000127, Ran: false),
                new ReportedTest("Scenario: sells", null, 4.3e-05),
            ],
            Read(ShardFixtures.Text("catch2", "report.xml")));

    /// <summary>A report of one of the three forms that names no test is said to be, and names none.</summary>
    [Theory]
    [InlineData("<doctest/>", "it is a listing of tests, and names none that ran")]
    [InlineData("""{"stats":{"tests":1},"pending":[{"title":"a","fullTitle":"a"}]}""", "it is JSON, and names no test results")]
    public void A_report_that_names_no_test_is_said_to_be(string text, string problem)
        => Assert.Equal(problem, ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), _ => Assert.Fail("It names no test.")));

    private static List<ReportedTest> Read(string text)
    {
        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), tests.Add));
        return tests;
    }

    private static List<ReportedTest> ReadCut(string text, out string? problem)
    {
        var tests = new List<ReportedTest>();

        problem = ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), tests.Add);
        return tests;
    }
}
