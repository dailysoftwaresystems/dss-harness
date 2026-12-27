using System.Text.RegularExpressions;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How PHPUnit's tests are listed, given and reported, as the source of 11.5, 12.5 and 13.4 says; what its captures
/// hold is in <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class PhpUnitShardsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly PhpUnitShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each class is a unit, once however many suites hold it, with its tests by the names its report says and its source
    /// file; a listing is of what the whole command chooses, and writes none of the command's reports.
    /// </summary>
    [Fact]
    public async Task Each_class_is_a_unit()
    {
        var answers = Listing($"""
            <?xml version="1.0"?>
            <testSuite xmlns="https://xml.phpunit.de/testSuite">
              <tests>
                <testClass name="App\Tests\CartTest" file="{_temp.Combine("tests", "CartTest.php")}">
                  <testMethod id="App\Tests\CartTest::testAdds#one" name="testAdds"/>
                  <testMethod id="App\Tests\CartTest::testAdds#two" name="testAdds"/>
                </testClass>
                <testClass name="StoreTest" file="{_temp.Combine("tests", "StoreTest.php")}">
                  <testMethod id="StoreTest::testKeeps" name="testKeeps"/>
                </testClass>
                <testClass name="App\Tests\CartTest" file="{_temp.Combine("tests", "CartTest.php")}">
                  <testMethod id="App\Tests\CartTest::testClears" name="testClears"/>
                </testClass>
              </tests>
              <groups><group name="default"><test id="StoreTest::testKeeps"/></group></groups>
            </testSuite>
            """);
        var listing = await _strategy.ListAsync(
            Tests("php|vendor/bin/phpunit|--testsuite|unit|--log-junit|{results}/j.xml|--filter|test|--log-teamcity={results}/t.txt|tests", answers),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("App\\Tests\\CartTest", "tests/CartTest.php", "App\\\\Tests\\\\CartTest", "App.Tests.CartTest.testAdds|App.Tests.CartTest.testAdds|App.Tests.CartTest.testClears"),
                ("StoreTest", "tests/StoreTest.php", "StoreTest", "StoreTest.testKeeps"),
            ],
            listing.Units.Select(unit => (unit.Name, unit.Source, unit.Given, string.Join('|', unit.Tests.Select(test => test.Name)))));
        Assert.Equal("a data provider may have had other sets when it ran", listing.MayBeGone);
        Assert.Equal(["php vendor/bin/phpunit --testsuite unit --filter test --list-tests-xml={list} tests"], answers.Asked.Select(Listed));
    }

    /// <summary>PHPUnit 10, told by its listing's form, is refused, naming the least whose tests are split; no test is run.</summary>
    [Fact]
    public async Task A_listing_of_PHPUnit_10_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(
            Tests("vendor/bin/phpunit", Listing("""
                <?xml version="1.0"?>
                <tests>
                  <testCaseClass name="App\CartTest">
                    <testCaseMethod id="App\CartTest::testAdds#0" name="testAdds" groups="default" dataSet="#0"/>
                  </testCaseClass>
                </tests>
                """)),
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, "PHPUnit lists its tests as one of version 10 does, whatever its command chooses among them, and 11.5 is the least whose tests are split: install it or a later one. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// What is no whole listing of what the command chooses is refused and said, with what PHPUnit said past the line it
    /// begins with; so is what no filter chooses alone: a PHPT, or a class whose name an expression would read otherwise.
    /// </summary>
    [Theory]
    [InlineData(2, null, "PHPUnit 13.4.8 by Sebastian Bergmann and contributors.\n\nCannot open bootstrap script \"x.php\"\n", "could not list its tests as XML: it exited 2: Cannot open bootstrap script \"x.php\"")]
    [InlineData(0, null, "", "could not list its tests as XML: it exited 0 and said nothing")]
    [InlineData(1, "<testSuite><tests/></testSuite>", "", "could not list its tests as XML: it exited 1 and said nothing")]
    [InlineData(0, "<testsuites/>", "", "wrote a listing that could not be read: its root is 'testsuites', and a listing's is 'testSuite'")]
    [InlineData(0, "<testSuite><tests><phpt file=\"a.phpt\"/></tests></testSuite>", "", "lists the PHPT test 'a.phpt', which no '--filter' chooses alone")]
    [InlineData(0, "<testSuite><tests><testClass name=\"Test@anonymous\"/></tests></testSuite>", "", "lists the class 'Test@anonymous', which no '--filter' chooses alone")]
    public async Task A_listing_that_is_not_of_what_can_be_given_is_refused(int exit, string? listing, string output, string why)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("phpunit", Listing(listing, exit, output)), TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"PHPUnit {why}. No test was run."), (refused.ExitCode, refused.Message));
    }

    /// <summary>A listing that breaks off is refused with where: what stands before the break is never read as all of it.</summary>
    [Fact]
    public async Task A_listing_that_breaks_off_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(
            Tests("phpunit", Listing("<testSuite><tests><testClass name=\"ATest\"><testMethod name=\"testA\"/></testClass>")),
            TestContext.Current.CancellationToken));

        Assert.StartsWith("PHPUnit wrote a listing that could not be read: it is no XML: ", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard's classes are given by their whole names, beside the command's own filter, which stands before them; and its
    /// report and its log are the run's own, where the command writes them or among its results.
    /// </summary>
    [Theory]
    [InlineData(
        "php|vendor/bin/phpunit|--testsuite|unit|tests",
        "php vendor/bin/phpunit --testsuite unit --log-junit={report} --log-teamcity={log} --filter=/^(?:App\\\\CartTest|StoreTest)::/ tests",
        "phpunit-junit.xml",
        "phpunit-teamcity.txt")]
    [InlineData(
        "phpunit|--filter|adds.*one|--log-junit|{results}/own.xml|--log-team|{results}/own.txt|--|tests",
        "phpunit --log-junit={results}/own.xml --log-teamcity={results}/own.txt --filter=/^(?=(?s:.*)(?i:adds.*one))(?:App\\\\CartTest|StoreTest)::/ -- tests",
        "own.xml",
        "own.txt")]
    [InlineData(
        "composer|exec|phpunit",
        "composer exec phpunit -- --log-junit={report} --log-teamcity={log} --filter=/^(?:App\\\\CartTest|StoreTest)::/",
        "phpunit-junit.xml",
        "phpunit-teamcity.txt")]
    public void A_shards_classes_are_given_by_their_whole_names(string command, string given, string report, string log)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("App\\\\CartTest"), Unit("StoreTest")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, report), run.Report);
        Assert.Equal([Path.Combine(run.Results, log), "App\\\\CartTest", "StoreTest"], run.About);
        Assert.Equal(
            given.Replace("{report}", run.Report, StringComparison.Ordinal)
                .Replace("{log}", run.About[0], StringComparison.Ordinal)
                .Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
    }

    /// <summary>
    /// What a shard is given is, as an expression, every test of its classes the command's own filter finds anywhere and
    /// whatever its case, each data set's among them, and none of a class whose name begins or ends as one of them.
    /// </summary>
    [Theory]
    [InlineData("App\\CartTest::testAdds", true, true)]
    [InlineData("App\\CartTest::testAdds with data set \"one\"", true, true)]
    [InlineData("App\\CartTest::testClears with data set \"adds\nmore\"", true, true)]
    [InlineData("App\\CartTest::testClears", true, false)]
    [InlineData("App\\CartTestAdds::testAdds", false, false)]
    [InlineData("My\\App\\CartTest::testAdds", false, false)]
    [InlineData("App.CartTest::testAdds", false, false)]
    [InlineData("App\\Other::testAdds with data set \"App\\CartTest::\"", false, false)]
    public void What_a_shard_is_given_is_its_classes_alone(string test, bool alone, bool beside)
    {
        Assert.Equal((alone, beside), (Chosen("phpunit"), Chosen("phpunit|--filter|ADDS")));

        bool Chosen(string command)
        {
            var tests = Tests(command);
            var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("App\\\\CartTest")], Shards.Next(tests)));
            var filter = run.Command.Arguments.Single(argument => argument.StartsWith("--filter=", StringComparison.Ordinal))["--filter=".Length..];

            return Regex.IsMatch(test, filter.Trim('/'), RegexOptions.CultureInvariant);
        }
    }

    /// <summary>Classes one line does not hold are given to several runs of one shard, each once and in order, beside the command's own filter every time.</summary>
    [Fact]
    public void Classes_one_line_does_not_hold_are_given_to_several_runs()
    {
        var tests = Tests("phpunit|--filter|adds");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 400).Select(at => Unit($"App{at:D4}{new string('x', 90)}"))];
        var runs = _strategy.Give(tests, new TestListing([]), units, Shards.Next(tests));

        Assert.InRange(runs.Count, 2, 4);
        Assert.Equal(units.Select(unit => unit.Given), runs.SelectMany(run => run.About.Skip(1)));
        Assert.All(runs, run => Assert.EndsWith($"--filter=/^(?=(?s:.*)(?i:adds))(?:{string.Join('|', run.About.Skip(1))})::/", Line(run.Command), StringComparison.Ordinal));
        Assert.All(runs, run => Assert.InRange(Line(run.Command).Length, 1, GivenText.Longest + 500));
        Assert.Equal(runs.Count, runs.Select(run => run.Report).Distinct().Count());
    }

    /// <summary>A command whose own filter or reports could not be each shard's, or that cannot be given one, is refused before anything is built; any other is not.</summary>
    [Theory]
    [InlineData("vendor\\bin\\phpunit.bat", null)]
    [InlineData("composer|ends|--|unit", "its composer.json script ends with '--testsuite', which takes what follows it: give it its value there")]
    [InlineData("composer|filters", "its composer.json script gives '--filter', which each shard is given its own of, and PHPUnit takes it once: give it in args, after '--'")]
    [InlineData("composer|reports", "its composer.json script gives '--log-junit', which each shard is given its own of, and PHPUnit takes it once: give it in args, after '--'")]
    [InlineData("phpunit|--no-log", "its args give '--no-logging', with which it writes no report, by which each shard is read")]
    [InlineData("phpunit|--filter|a|--filter=b", "its args give '--filter' more than once, and PHPUnit takes the last alone: give one that chooses what they all do")]
    [InlineData("phpunit|--filter=/adds/", "its args give '--filter' as '/adds/', and each shard's own holds one that begins with a letter or a digit, and has no '/', '@' or '#' in it: give it so")]
    [InlineData("phpunit|--filter|testAdds#1-2", "its args give '--filter' as 'testAdds#1-2', and each shard's own holds one that begins with a letter or a digit, and has no '/', '@' or '#' in it: give it so")]
    [InlineData("phpunit|--filter|testAdds@one", "its args give '--filter' as 'testAdds@one', and each shard's own holds one that begins with a letter or a digit, and has no '/', '@' or '#' in it: give it so")]
    [InlineData("phpunit|--filter|::testAdds", "its args give '--filter' as '::testAdds', and each shard's own holds one that begins with a letter or a digit, and has no '/', '@' or '#' in it: give it so")]
    [InlineData("phpunit|--log-junit|j.xml", "its args write a report to 'j.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("phpunit|--log-teamcity=t.txt", "its args write a report to 't.txt', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("phpunit|--unheard-of|x", "its args give '--unheard-of x', and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first")]
    [InlineData("composer|plain|--|--filter|adds", null)]
    [InlineData("php|vendor/bin/phpunit|-c|x.xml|--testsuite|unit|--filter|testAdds::.*one|--log-junit|{results}/j.xml|--colors=never|--stop-on-failure|tests", null)]
    public void What_would_not_be_the_shards_own_is_refused(string command, string? problem)
    {
        _temp.WriteFile("composer.json", """
            {
              "scripts": {
                "ends": "phpunit --testsuite",
                "filters": "phpunit --filter adds",
                "reports": "phpunit --log-junit=j.xml",
                "plain": "phpunit --testsuite unit"
              }
            }
            """);

        Assert.Equal(problem, _strategy.Problem(Tests(command)));
    }

    /// <summary>
    /// A test was listed by its class and its name, whichever set its provider gave it and whichever time it ran: and as
    /// its class twice, where its report names it once.
    /// </summary>
    [Theory]
    [InlineData("testAdds", "App.CartTest", "App.CartTest.testAdds")]
    [InlineData("testAdds with data set \"a b.c\"", "App.CartTest", "App.CartTest.testAdds")]
    [InlineData("testAdds with data set #1 (repetition 2 of 3)", "App.CartTest", "App.CartTest.testAdds")]
    [InlineData("testAdds", null, "testAdds|testAdds.testAdds")]
    public void A_test_was_listed_by_its_class_and_its_name(string name, string? owner, string listed)
        => Assert.Equal(listed.Split('|'), _strategy.ListedAs(new ReportedTest(name, owner, 1)));

    /// <summary>
    /// A run that skipped a test because one of another class had not passed is said where another run was given that
    /// class: the whole run would have run both. Not where this run was given it, where nothing lists it, or where a test
    /// was skipped for anything else. The log is as PHPUnit's source writes it.
    /// </summary>
    [Theory]
    [InlineData("This test depends on \"App\\StoreTest::testKeeps\" to pass", "App\\StoreTest::testKeeps")]
    [InlineData("This test depends on \"App\\StoreTest::class\" to pass", "App\\StoreTest::class")]
    [InlineData("This test depends on \"App\\CartTest::testAdds\" to pass", null)]
    [InlineData("This test depends on \"App\\StoreTest::testGone\" to pass", null)]
    [InlineData("Not today", null)]
    public void A_test_skipped_for_one_of_another_shards_is_said(string message, string? named)
    {
        var run = Ran($"""
            ##teamcity[testCount count='2' flowId='1']
            ##teamcity[testStarted name='testNeeds' locationHint='php_qn:///app/tests/CartTest.php::\App\CartTest::testNeeds' flowId='1']
            ##teamcity[testIgnored name='testNeeds' message='{message}' details=' ' duration='0' flowId='1']
            ##teamcity[testFinished name='testNeeds' duration='0' flowId='1']

            """);

        Assert.Equal(
            named is null
                ? null
                : $"it skipped tests that depend on ones of other classes, which it was not given: {named}. A listing of PHPUnit's says no test's "
                    + "dependencies, so run the leg's tests without --shards",
            _strategy.Otherwise(Tests("phpunit"), TwoClasses(), run));
    }

    /// <summary>A run whose log cannot be read may have skipped any test of its, and is said.</summary>
    [Fact]
    public void A_log_that_cannot_be_read_is_said()
    {
        var run = Ran(null);

        Assert.StartsWith(
            "its log 'phpunit-teamcity.txt', by which a test skipped for want of one another shard runs is told, could not be read: ",
            _strategy.Otherwise(Tests("phpunit"), TwoClasses(), run),
            StringComparison.Ordinal);
    }

    private static TestUnit Unit(string given) => new(given, []) { Given = given };

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Two classes, of one test each.</summary>
    private static TestListing TwoClasses()
        => new(
        [
            new TestUnit("App\\CartTest", [new ListedTest("App.CartTest.testAdds", string.Empty)]) { Given = "App\\\\CartTest" },
            new TestUnit("App\\StoreTest", [new ListedTest("App.StoreTest.testKeeps", string.Empty)]) { Given = "App\\\\StoreTest" },
        ]);

    /// <summary>A listing's command, with where it goes taken out.</summary>
    private static string Listed(TestCommand command) => Line(command).Replace(ListOf(command), "{list}", StringComparison.Ordinal);

    private static string ListOf(TestCommand command)
        => command.Arguments.Single(argument => argument.StartsWith("--list-tests-xml=", StringComparison.Ordinal))["--list-tests-xml=".Length..];

    /// <summary>Writes <paramref name="listing"/> where it is told to, unless that is null, and ends.</summary>
    private static Answers Listing(string? listing, int exit = 0, string output = "")
        => new((command, _) =>
        {
            if (listing is not null)
            {
                File.WriteAllText(ListOf(command), listing);
            }

            return new ShardAnswer(exit, output, string.Empty);
        });

    /// <summary>A run that was given the first of <see cref="TwoClasses"/> and has ended, having written <paramref name="log"/> unless that is null.</summary>
    private ShardRun Ran(string? log)
    {
        var results = _temp.Combine("s1");
        var path = Path.Combine(results, "phpunit-teamcity.txt");

        Directory.CreateDirectory(results);

        if (log is not null)
        {
            File.WriteAllText(path, log);
        }

        return new ShardRun(new TestCommand("phpunit", [], new EnvironmentVariables()), results) { About = [path, "App\\\\CartTest"] };
    }

    /// <summary>
    /// A failed run's failure is its red tests' alone where PHPUnit ended 1 or 2 as it counts, is a release whose code was
    /// read, and counts at its end nothing but tests, assertions, errors and failures, as many of those as its report does;
    /// anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="version">The version its output names.</param>
    /// <param name="counts">What it counts at its end.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests, after what it ends so for; empty where it did not.</param>
    [Theory]
    [InlineData(1, "13.4.8", "Tests: 6, Assertions: 5, Failures: 2.", "")]
    [InlineData(2, "11.5.58", "Tests: 6, Assertions: 5, Errors: 1, Failures: 1.", "")]
    [InlineData(1, "12.4.1", "Tests: 6, Assertions: 5, Failures: 2.", "it is PHPUnit 12.4.1, a version whose rules are not read here: those of its final releases of 11.5, 12.5, 13.4 are")]
    [InlineData(1, "13.4.8", "Tests: 6, Assertions: 5, Failures: 2, PHPUnit Warnings: 1, Skipped: 1.", "it counts at its end what it may be asked to fail for too, PHPUnit Warnings: 1, Skipped: 1")]
    [InlineData(2, "13.4.8", "Tests: 6, Assertions: 5, Errors: 1, Failures: 2.", "it counts 3 errors and failures at its end and 2 in its report, which counts none of what a class set up or took down")]
    [InlineData(2, "13.4.8", "Tests: 6, Assertions: 5, Failures: 2.", "it ended 2 where it counts 0 errors")]
    [InlineData(1, "13.4.8", "", "its output shows no count of how its tests came out")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereItCountsNothingElse(int exitCode, string version, string counts, string beyond)
    {
        var output = $"PHPUnit {version} by Sebastian Bergmann and contributors.\n\nF.F...\n\nFAILURES!\n{counts}\n";
        var report = _temp.WriteFile("red.xml", ShardFixtures.Text("phpunit", "report.xml").Replace("errors=\"0\" failures=\"0\"", "errors=\"0\" failures=\"2\"", StringComparison.Ordinal));

        Assert.Equal(
            beyond.Length == 0 ? null : $"PHPUnit ends 1 where a test failed and 2 where one errored, and {beyond}",
            await new PhpUnitShards().BeyondAsync(Shards.Ended(exitCode, output) with { Reported = true, Report = report }, TestContext.Current.CancellationToken));
    }

    /// <summary>Another code of its own, a run stopped by its own time limit or by an error of its own, is no test's.</summary>
    [Fact]
    public async Task ARunEndedOtherwise_MayHaveFailedBeyondItsRedTests()
        => Assert.Equal(
            "PHPUnit ended 124, and it ends 1 where a test failed and 2 where one errored",
            await new PhpUnitShards().BeyondAsync(Shards.Ended(124) with { Reported = true }, TestContext.Current.CancellationToken));

    /// <summary>How help says PHPUnit tells it, whole.</summary>
    [Fact]
    public void PhpUnit_says_what_tells_that_its_red_tests_alone_failed_it()
        => Assert.Equal(
            "its exit code 1 where a test failed, 2 where one errored, where its output begins by naming a final release of 11.5, 12.5, 13.4 and counts at its end nothing but tests, assertions, errors "
                + "and failures - no warning, notice or deprecation, no risky, skipped or incomplete test, each of which it may be asked to fail for - and as many errors and failures as its JUnit "
                + "report, which holds an outcome of each test it was dealt and counts none of what a class set up or took down",
            new PhpUnitShards().Tells);

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(
            _temp.Path,
            words[0],
            results => [.. words[1..].Select(word => word.Replace("{results}", results, StringComparison.Ordinal))],
            answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
