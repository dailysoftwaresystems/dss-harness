using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How ctest's tests are listed, given and reported, by what ctest 4.3.2 and 3.29.2 were measured to do.</summary>
public sealed class CtestShardsTests : IDisposable
{
    /// <summary>
    /// Nothing it defines tells a failure of its run by its red tests alone from one beside them, so each is left untold,
    /// naming why, whatever the run ended with.
    /// </summary>
    [Theory]
    [InlineData(8)]
    [InlineData(1)]
    public async Task ItsFailure_IsNeverToldItsRedTestsAlone_NamingWhy(int exitCode)
    {
        const string Untold = "ctest ends 8 where a test failed, as it does where every test passed and a command its CTestCustom.cmake has it run before or after them failed, or a file of its tests raised an error, so its code does not tell a run that failed by its red tests alone from one that failed beside them too";
        ITestShardStrategy strategy = new CtestShards();

        Assert.Equal((null, Untold, Untold), (strategy.Tells, strategy.Untold, await strategy.BeyondAsync(Shards.Ended(exitCode), TestContext.Current.CancellationToken)));
    }

    private readonly TempDirectory _temp = new();
    private readonly CtestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each test is a unit named as ctest names it, whatever its name holds, and the listing runs none. Of one that is
    /// disabled it says that ctest would not run it.
    /// </summary>
    [Fact]
    public async Task Each_test_is_a_unit()
    {
        var asked = new List<TestCommand>();
        var units = await ListAsync(ShardFixtures.Text("ctest", "show-only.json"), asked);

        Assert.Equal(
            [
                "plain", "plainer", "a b (c) [d].*+?^$|", "#hash", "  led", "trail  ", "né 你好", "back\\slash", "labelled", "off",
                "db.up", "db.down", "db.one", "db.two", "first", "second", "locked.one", "locked.two", "alone", "fails",
            ],
            units.Select(unit => unit.Name));
        Assert.All(units, unit => Assert.Equal([new ListedTest(unit.Name, unit.Name) { Off = unit.Name == "off" }], unit.Tests));
        Assert.Equal([["--version"], ["--test-dir", "b", "-L", "net", CtestEntries.ShowOnly]], asked.Select(command => command.Arguments));
    }

    /// <summary>
    /// What only holds inside one ctest keeps its tests in one shard - a fixture's, a dependency's, a lock's - and no more
    /// than those; a test that must run serially runs while no other shard does.
    /// </summary>
    [Fact]
    public async Task Tests_one_ctest_must_run_together_are_kept_together()
    {
        var units = await ListAsync(ShardFixtures.Text("ctest", "show-only.json"));
        var together = units.Where(unit => unit.Together is not null).GroupBy(unit => unit.Together).Select(group => group.Select(unit => unit.Name));

        Assert.Equal([["db.up", "db.down", "db.one", "db.two"], ["first", "second"], ["locked.one", "locked.two"]], together);
        Assert.Equal(["alone"], units.Where(unit => unit.Alone).Select(unit => unit.Name));
    }

    /// <summary>
    /// Tests tied one to the next are one group to its end, and one that must run serially makes its whole group do so,
    /// since they run in one ctest.
    /// </summary>
    [Fact]
    public async Task Tests_tied_through_another_are_one_group()
    {
        var units = await ListAsync(
            """
            {"kind":"ctestInfo","version":{"major":1,"minor":0},"tests":[
            {"name":"a","properties":[{"name":"RESOURCE_LOCK","value":["x"]}]},
            {"name":"b","properties":[{"name":"RESOURCE_LOCK","value":["x","y"]}]},
            {"name":"c","properties":[{"name":"RESOURCE_LOCK","value":["y"]},{"name":"RUN_SERIAL","value":true}]},
            {"name":"d","properties":[{"name":"RESOURCE_GROUPS","value":[{"requirements":[{".type":"gpu","slots":1}]}]}]},
            {"name":"e","properties":[{"name":"RESOURCE_GROUPS","value":[{"requirements":[{".type":"cpu","slots":1}]}]}]},
            {"name":"f","properties":[{"name":"FIXTURES_REQUIRED","value":["x"]}]},
            {"name":"g","properties":[{"name":"DEPENDS","value":["not-chosen"]}]},
            {"name":"h"}]}
            """);

        Assert.Equal(
            [["a", "b", "c"], ["d", "e"]],
            units.Where(unit => unit.Together is not null).GroupBy(unit => unit.Together).Select(group => group.Select(unit => unit.Name)));
        Assert.Equal(["a", "b", "c"], units.Where(unit => unit.Alone).Select(unit => unit.Name));
    }

    /// <summary>
    /// A fixture's tests are one group by what each says of it - that it sets it up, needs it or cleans it up - and not only
    /// by the dependencies the ctests measured also list for them. One that nothing chosen sets up or cleans up ties none.
    /// </summary>
    [Fact]
    public async Task A_fixtures_tests_are_one_group_by_the_fixture_alone()
    {
        var units = await ListAsync(
            """
            {"kind":"ctestInfo","version":{"major":1,"minor":0},"tests":[
            {"name":"up","properties":[{"name":"FIXTURES_SETUP","value":["db"]}]},
            {"name":"one","properties":[{"name":"FIXTURES_REQUIRED","value":["db"]}]},
            {"name":"two","properties":[{"name":"FIXTURES_REQUIRED","value":["db"]}]},
            {"name":"writes","properties":[{"name":"FIXTURES_REQUIRED","value":["files"]}]},
            {"name":"tidies","properties":[{"name":"FIXTURES_CLEANUP","value":["files"]}]},
            {"name":"lone.one","properties":[{"name":"FIXTURES_REQUIRED","value":["unmade"]}]},
            {"name":"lone.two","properties":[{"name":"FIXTURES_REQUIRED","value":["unmade"]}]}]}
            """);

        Assert.Equal(
            [["up", "one", "two"], ["writes", "tidies"]],
            units.Where(unit => unit.Together is not null).GroupBy(unit => unit.Together).Select(group => group.Select(unit => unit.Name)));
    }

    /// <summary>Two tests one name names are one unit: ctest is given both by it, and could be given neither without the other.</summary>
    [Fact]
    public async Task Tests_of_one_name_are_one_unit()
    {
        var units = await ListAsync("""{"kind":"ctestInfo","version":{"major":1,"minor":0},"tests":[{"name":"same"},{"name":"same"}]}""");

        Assert.Equal(["same"], units.Select(unit => unit.Name));
        Assert.Equal(2, units[0].Tests.Count);
    }

    /// <summary>A listing that failed, or is none, is refused with what ctest said: it is never read as no tests.</summary>
    [Theory]
    [InlineData(1, "", "CMake Error: Invalid value used with --union", "it exited 1: CMake Error: Invalid value used with --union")]
    [InlineData(0, "{}", "", "it is no ctest test description: its kind is not ctestInfo")]
    [InlineData(0, "", "", "it wrote nothing")]
    public async Task A_listing_that_failed_is_refused(int exit, string output, string error, string said)
    {
        var tests = Tests(new Answers((_, at) => at == 0 ? new ShardAnswer(0, "ctest version 4.3.2", string.Empty) : new ShardAnswer(exit, output, error)));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"ctest could not list the tests to split into shards: {said}. No test was run.", refused.Message);
    }

    /// <summary>The listing says which ctest made it, whatever else the line it says so on holds.</summary>
    [Theory]
    [InlineData("ctest version 4.3.2\n\nCMake suite", "4.3.2")]
    [InlineData("ctest version 3.29.0-rc1", "3.29.0")]
    [InlineData("ctest3 version 3.30.1", "3.30.1")]
    public async Task A_listing_says_which_ctest_made_it(string said, string version)
    {
        var listing = await _strategy.ListAsync(
            Tests(new Answers((_, at) => new ShardAnswer(0, at == 0 ? said : """{"kind":"ctestInfo","tests":[]}""", string.Empty))),
            TestContext.Current.CancellationToken);

        Assert.Equal([version], listing.About);
        Assert.Empty(listing.Units);
    }

    /// <summary>
    /// ctest 3.29 and later is given the names in a file, each as it is and on a line of its own, whole as ctest reads a
    /// relative one against its build directory; and its report is written into the run's results directory. It is told last,
    /// as it keeps the last it is told, to fail over no tests: it counts a disabled one as none, and the report names it.
    /// </summary>
    [Theory]
    [InlineData("4.3.2")]
    [InlineData("3.29.0")]
    public void A_ctest_that_reads_a_file_is_given_one(string version)
    {
        var run = Assert.Single(Give(version, Unit("#hash"), Unit("  led"), Unit("né 你好")));

        Assert.Equal(
            [
                "--test-dir", "b", "-L", "net",
                "--tests-from-file", run.Given,
                "--output-junit", Path.Combine(run.Results, CtestShards.ReportName),
                "--no-tests=ignore",
            ],
            run.Command.Arguments);
        Assert.Equal(run.Command.Arguments[7], run.Report);
        Assert.True(Path.IsPathFullyQualified(run.Given));
        Assert.Equal("#hash\n  led\nné 你好\n", File.ReadAllText(run.Given));
        Assert.Equal((byte)'#', File.ReadAllBytes(run.Given)[0]);
    }

    /// <summary>
    /// An older ctest passes over an option it does not know and would run every test in every shard, so its version is
    /// asked first, and it is given the names as one pattern, after any the leg's command gives: ctest keeps the last.
    /// </summary>
    [Fact]
    public void An_older_ctest_is_given_a_pattern()
    {
        var run = Assert.Single(Give("3.28.3", Unit("a b (c) [d].*+?^$|"), Unit("back\\slash"), Unit("plain-er")));

        Assert.Equal(
            [
                "-R", """^(a b \(c\) \[d\]\.\*\+\?\^\$\||back\\slash|plain\-er)$""",
                "--output-junit", Path.Combine(run.Results, CtestShards.ReportName),
                "--no-tests=ignore",
            ],
            run.Command.Arguments.Skip(4));
    }

    /// <summary>
    /// More names than one pattern holds are given over several runs, every one of them once, and those that must run in
    /// one ctest never apart.
    /// </summary>
    [Fact]
    public void More_names_than_a_pattern_holds_are_several_runs()
    {
        List<TestUnit> units = [.. Enumerable.Range(0, 900).Select(at => Unit($"test{at:000}.{new string('x', 60)}") with { Together = at is >= 200 and < 320 ? "db" : null })];
        var runs = Give("3.28.3", [.. units]);
        var given = runs.Select(run => run.Command.Arguments[5][2..^2].Replace("\\", "", StringComparison.Ordinal).Split('|')).ToList();

        Assert.True(runs.Count > 1);
        Assert.All(runs, run => Assert.InRange(run.Command.Arguments[5].Length, 1, GivenText.Longest));
        Assert.Equal(units.Select(unit => unit.Name), given.SelectMany(names => names).Order(StringComparer.Ordinal));
        Assert.Single(given, names => names.Intersect(units.Where(unit => unit.Together is not null).Select(unit => unit.Name)).Any());
        Assert.Equal(runs.Count, runs.Select(run => run.Results).Distinct().Count());
    }

    /// <summary>Tests that must run in one ctest and do not fit in one pattern are refused with the ctest that reads a file, none left out.</summary>
    [Fact]
    public void A_group_no_pattern_holds_is_refused()
    {
        List<TestUnit> units = [.. Enumerable.Range(0, 900).Select(at => Unit($"test{at:000}.{new string('x', 60)}") with { Together = "db" })];
        var refused = Assert.Throws<HarnessException>(() => Give("3.28.3", [.. units]));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            "ctest 3.28.3 reads no file of the tests it is given, and the names of 900 of them, which must run in one ctest, are longer "
            + "than one command line holds. Nothing of them was run. Use ctest 3.29 or later, which does.",
            refused.Message);
        Assert.Equal(
            "ctest reads no name of several lines from a file of the tests it is given, and the name of one of them is longer than "
            + "one command line holds. Nothing of them was run. Give it a name of one line.",
            Assert.Throws<HarnessException>(() => Give("4.3.2", Unit(new string('x', GivenText.Longest) + "\nmore"))).Message);
    }

    /// <summary>
    /// A file narrows what the leg's command chooses however it chooses it, and a pattern does not: beside a union of its
    /// filters ctest runs more, a preset that chooses by name is not overruled by it, and what is chosen by its number is
    /// chosen of the tests the pattern leaves, and so is another. So a ctest that reads a file is given one there too, and
    /// one that does not is refused, as is a name no file holds.
    /// </summary>
    [Theory]
    [InlineData("--union|1", "its args give '--union'")]
    [InlineData("-U|1", "its args give '-U'")]
    [InlineData("-I|2,2", "its args give '-I'")]
    [InlineData("--tests-information=2,2", "its args give '--tests-information=2,2'")]
    [InlineData("--preset|numbered", "its test preset 'numbered' chooses tests by their numbers")]
    [InlineData("--preset|union", "its test preset 'union' takes the union of what its filters choose")]
    [InlineData("--preset=named", "its test preset 'named' chooses tests by name itself")]
    [InlineData("--preset|none", "its test preset 'none' cannot be read to say what it chooses, for no test preset 'none' is in the preset files in '{0}'")]
    public void Where_a_pattern_would_not_narrow_the_commands_choice_only_a_file_is_given(string args, string why)
    {
        _temp.WriteFile(
            "CMakePresets.json",
            """
            {"version": 6, "testPresets": [
              {"name": "numbered", "filter": {"include": {"index": {"start": 2, "end": 2}}}},
              {"name": "union", "filter": {"include": {"useUnion": true, "label": "net"}}},
              {"name": "named", "filter": {"include": {"name": "a"}}}
            ]}
            """);

        var tests = Tests(Unasked, _ => args.Split('|'));

        Assert.Null(_strategy.Problem(tests));
        Assert.Contains("--tests-from-file", Assert.Single(Given("3.29.0", "a")).Command.Arguments);

        var old = Assert.Throws<HarnessException>(() => Given("3.28.3", "a"));
        var lines = Assert.Throws<HarnessException>(() => Given("4.3.2", "two\nlines"));

        Assert.Equal((HarnessExit.CommandFailed, HarnessExit.CommandFailed), (old.ExitCode, lines.ExitCode));
        Assert.Equal(
            $"ctest 3.28.3 reads no file of the tests it is given, and {Why()}, beside which a pattern of them may choose others. "
            + "Nothing of them was run. Use ctest 3.29 or later, which does.",
            old.Message);
        Assert.Equal(
            $"ctest reads no name of several lines from a file of the tests it is given, and {Why()}, beside which a pattern of them "
            + "may choose others. Nothing of them was run. Give it a name of one line.",
            lines.Message);

        string Why() => string.Format(null, why, _temp.Path);

        IReadOnlyList<ShardRun> Given(string version, string name)
            => _strategy.Give(tests, new TestListing([], version), [Unit(name)], Shards.Next(tests));
    }

    /// <summary>A ctest that does not say which it is is refused, rather than given what it might pass over.</summary>
    [Fact]
    public async Task A_ctest_of_no_known_version_is_refused()
    {
        var tests = Tests(new Answers((_, _) => new ShardAnswer(0, "something else", string.Empty)));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            "ctest did not say which version it is - it exited 0: something else - so nothing says how it is given the tests of a "
            + "shard. No test was run.",
            refused.Message);
    }

    /// <summary>A name that holds a line's end cannot be written as a line, and is given as a pattern whatever the version.</summary>
    [Fact]
    public void A_name_of_two_lines_is_given_as_a_pattern()
        => Assert.Equal(["-R", "^(two\nlines)$"], Assert.Single(Give("4.3.2", Unit("two\nlines"))).Command.Arguments.Skip(4).Take(2));

    /// <summary>A report the leg's command already writes into its results directory is the one read, and no other is asked for.</summary>
    [Theory]
    [InlineData("--output-junit", "{0}/junit.xml")]
    [InlineData("--output-junit={0}/junit.xml", null)]
    public void A_report_the_command_writes_is_kept(string option, string? value)
    {
        var tests = Tests(Unasked, results => [.. new[] { option, value }.OfType<string>().Select(text => string.Format(null, text, results))]);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([], "4.3.2"), [Unit("a")], Shards.Next(tests)));

        Assert.Null(_strategy.Problem(tests));
        Assert.Single(run.Command.Arguments, argument => argument.StartsWith("--output-junit", StringComparison.Ordinal));
        Assert.Equal(Path.Combine(run.Results, "junit.xml"), run.Report);
        Assert.Equal("--no-tests=ignore", run.Command.Arguments[^1]);
    }

    /// <summary>
    /// What would have every shard run the same tests, or write its report over another's, is refused by name before
    /// anything is built.
    /// </summary>
    [Theory]
    [InlineData("--rerun-failed", "its args give '--rerun-failed', with which ctest passes over the tests it is given and runs those that failed last")]
    [InlineData("--tests-from-file=mine.txt", "its args give '--tests-from-file', which is how each shard is given its tests, and ctest takes it once")]
    [InlineData("--output-junit=/elsewhere/r.xml", "its args write a report to '/elsewhere/r.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    public void What_would_break_the_shards_is_refused(string argument, string problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(Unasked, _ => [argument])));

    /// <summary>It serves ctest and no other runner.</summary>
    [Theory]
    [InlineData("ctest", true)]
    [InlineData("/usr/bin/ctest3", true)]
    [InlineData("dotnet", false)]
    [InlineData("my-ctest-wrapper", false)]
    public void It_serves_ctest(string runner, bool serves)
        => Assert.Equal(serves, _strategy.Matches(Shards.Tests(_temp.Path, runner, _ => [], Unasked)));

    /// <summary>ctest's report names a test as ctest lists it.</summary>
    [Fact]
    public void A_reported_test_is_named_as_it_was_listed() => Assert.Equal(["a.b"], _strategy.ListedAs(new ReportedTest("a.b", null, 1)));

    private async Task<IReadOnlyList<TestUnit>> ListAsync(string answer, List<TestCommand>? asked = null)
        => (await _strategy.ListAsync(
            Tests(new Answers((command, at) =>
            {
                asked?.Add(command);
                return new ShardAnswer(0, at == 0 ? "ctest version 4.3.2" : answer, string.Empty);
            })),
            TestContext.Current.CancellationToken))!.Units;

    private static Answers Unasked => new((_, _) => throw new InvalidOperationException("Nothing is asked of ctest here."));

    private IReadOnlyList<ShardRun> Give(string version, params TestUnit[] units)
    {
        var tests = Tests(Unasked);

        return _strategy.Give(tests, new TestListing(units, version), units, Shards.Next(tests));
    }

    private SplitTests Tests(Answers answers, Func<string, IReadOnlyList<string>>? more = null)
        => Shards.Tests(_temp.Path, "ctest", results => ["--test-dir", "b", "-L", "net", .. more?.Invoke(results) ?? []], answers);

    private static TestUnit Unit(string name) => new(name, [new ListedTest(name, name)]);

    /// <summary>A command that names the build directory names the side before in its stead, which stands within it, once: named again within itself there is no such directory, and ctest says nothing of why.</summary>
    [Theory]
    [InlineData("/x/build", "/x/build", "/x/build/.harness-before/b")]
    [InlineData("--test-dir=/x/build", "/x/build", "--test-dir=/x/build/.harness-before/b")]
    [InlineData("/x", "/x/build", "/x")]
    public void TheSideBefore_IsNamedOnce_InTheBuildsStead(string word, string build, string named)
        => Assert.Equal(named, CtestShards.InStead(word, build, build + "/.harness-before/b", StringComparison.Ordinal));
}
