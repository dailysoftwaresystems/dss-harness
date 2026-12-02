using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How Boost.Test's tests are listed, given, held and reported, as 1.92.0 measured them (<c>fixtures/shards/boost</c>);
/// what its capture holds is read by <see cref="RunnerReportsTests"/>.
/// </summary>
public sealed class BoostTestShardsTests : IDisposable, IListsItsFixture<BoostTestShards>
{
    /// <summary>
    /// The paths Boost.Test's listing gives its enabled test cases, in their order: a suite's children under its name, a data
    /// test's cases by their index. <c>shop/cart/sells</c>, which it lists as disabled, is none.
    /// </summary>
    private static readonly string[] Paths =
    [
        "shop/adds", "shop/cart/holds", "shop/cart/decorated", "sizes<int>", "sizes<char>", "fills<int>", "fills<char>",
        "prices/_0", "prices/_1", "prices/_2", "pairs/_0", "pairs/_1", "totals/_0", "totals/_1", "named/_0", "named/_1", "expected", "fails",
        "outside_every_suite", "outer/inner/deep", "registered", "adds two", "Shop__sell", "with_value_0", "with_value_1", "grows<int>", "grows<long>",
        "a_ b _ c _ d _ e _ f _ g_ h",
    ];

    private readonly TempDirectory _temp = new();

    private readonly BoostTestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Boost.Test is known by the parameters only its programs take, and not by a name another program may take, nor in a
    /// command another runner is known by from how it starts.
    /// </summary>
    [Theory]
    [InlineData("units|--run_test=shop/*", true)]
    [InlineData("units|--log_level=test_suite", true)]
    [InlineData("units|--list_content", true)]
    [InlineData("units|--no_color_output", true)]
    [InlineData("units|--help|--version", false)]
    [InlineData("units|--random|--logger=HRF", false)]
    [InlineData("units", false)]
    [InlineData("dotnet|test|--run_test=x", false)]
    [InlineData("pytest|--log_level=all", false)]
    public void It_is_known_by_its_own_parameters_alone(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// A listing is asked of the command, written by the report sink to a file, and each enabled test case is a unit by its
    /// path from the master suite; a suite is no unit, and a test code added to the master suite stands at the top level. A
    /// case it lists as disabled is no unit, for named by its path it would run, where the whole run runs none of it; so is a
    /// suite with no enabled case, which it lists as disabled too.
    /// </summary>
    [Fact]
    public async Task Each_enabled_test_case_boost_lists_is_a_unit_by_its_path()
    {
        var asked = new List<string>();
        var listing = await _strategy.ListAsync(Tests("units|--log_level=test_suite", Writing(asked)), TestContext.Current.CancellationToken);

        Assert.Equal(Paths, listing.Units.Select(unit => unit.Name));
        Assert.All(listing.Units, unit => Assert.False(Assert.Single(unit.Tests).Off));
        Assert.Equal("units --log_level=test_suite --list_content --report_sink={list}", asked.Single());
        Assert.All(listing.Units, unit => Assert.Equal(unit.Name, unit.Given));
    }

    /// <summary>
    /// A shard is given its units by their paths joined by the filter's separator, with the command's own filter and report
    /// taken out, and its XML report below the shard's results.
    /// </summary>
    [Fact]
    public void A_shards_tests_are_given_by_path_with_a_report_of_their_own()
    {
        var tests = Tests("units|--report_level=no|--log_level=test_suite");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("shop/adds"), Unit("outer/inner/deep")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, BoostTestShards.ReportName), run.Report);
        Assert.Equal($"units --log_level=test_suite --run_test=shop/adds:outer/inner/deep --report_format=XML --report_level=detailed --report_sink={run.Report}", Line(run.Command));
    }

    /// <summary>
    /// What has Boost.Test list or wait, choose its tests - which its listing does not read - pass whatever its tests came to,
    /// name the log and the report together, or write its log where every shard writes it, is refused.
    /// </summary>
    [Theory]
    [InlineData("units|--list_content", "its args give 'list_content', with which it lists its tests and runs none")]
    [InlineData("units|--list_labels", "its args give 'list_labels', with which it lists its labels and runs none")]
    [InlineData("units|--version", "its args give 'version', with which it prints its version and runs none")]
    [InlineData("units|--wait_for_debugger", "its args give 'wait_for_debugger', with which it does not end")]
    [InlineData("units|--logger=HRF,all", "its args give 'logger', with which it names the log and the report together, and each shard is given a report of its own")]
    [InlineData("units|--run_test=shop/adds", "its args give 'run_test', with which it chooses its tests again in each shard, and its listing lists every test whatever that chooses: the shards would run what it leaves out")]
    [InlineData("units|--run_test=@slow", "its args give 'run_test', with which it chooses its tests again in each shard, and its listing lists every test whatever that chooses: the shards would run what it leaves out")]
    [InlineData("units|--result_code=no", "its args give '--result_code=no', with which it ends as one that passed, whatever its tests came to")]
    [InlineData("units|--no_result_code", "its args give '--no_result_code', with which it ends as one that passed, whatever its tests came to")]
    [InlineData("units|--log_sink=boost.log", "its args write a report to 'boost.log', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("units|--result_code=yes|--log_sink=stdout|--no_color_output", null)]
    public void What_boost_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A variable of the environment Boost.Test reads as a parameter is refused, for each shard would inherit it over what it is given.</summary>
    [Fact]
    public void A_variable_of_its_environment_is_refused()
        => Assert.Equal(
            "its environment sets BOOST_TEST_LOG_LEVEL, which each shard would read over the report and the choice it is given: unset it, or give the option in args",
            _strategy.Problem(Tests("units|--run_test=shop/adds") with { Variable = name => name == "BOOST_TEST_LOG_LEVEL" ? "test_suite" : null }));

    /// <summary>A listing that is no list of units, or that Boost.Test does not write, is refused and no test is read as none.</summary>
    [Fact]
    public async Task A_listing_boost_does_not_write_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("units", new Answers((command, _) => new ShardAnswer(200, string.Empty, string.Empty))), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("Boost.Test did not list its tests as --list_content writes them: it exited 200 and said nothing. No test was run.", refused.Message);
    }

    /// <summary>A test was listed by its path, as its XML report names it.</summary>
    [Fact]
    public void A_test_was_listed_by_its_path()
        => Assert.Equal(["shop/cart/holds"], _strategy.ListedAs(new ReportedTest("shop/cart/holds", null, null)));

    /// <summary>
    /// A graph test is held by the unit of its path, each part as Boost.Test normalizes a name; a test of several cases by those
    /// under its path - a data test's, a template's and a parameterized test's - and a test in a suite code names by the unit
    /// of its name, or its cases, under any suite. A name code makes holds nothing.
    /// </summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_unit_of_its_path()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["shop/adds"], Named(_strategy.Holding(listing, ["shop"], "adds", cases: false)));
        Assert.Equal(["shop/cart/holds"], Named(_strategy.Holding(listing, ["shop", "cart"], "holds", cases: false)));
        Assert.Equal(["prices/_0", "prices/_1", "prices/_2"], Named(_strategy.Holding(listing, null, "prices", cases: true)));
        Assert.Equal(["sizes<int>", "sizes<char>"], Named(_strategy.Holding(listing, [], "sizes", cases: true)));
        Assert.Equal(["with_value_0", "with_value_1"], Named(_strategy.Holding(listing, null, "with_value", cases: true)));
        Assert.Empty(_strategy.Holding(listing, null, "with_value", cases: false));
        Assert.Equal(["prices/_0", "prices/_1", "prices/_2"], Named(_strategy.Holding(listing, [null], "prices", cases: true)));
        Assert.Equal(["adds two"], Named(_strategy.Holding(listing, [null], "adds two", cases: false)));
        Assert.Equal(["a_ b _ c _ d _ e _ f _ g_ h"], Named(_strategy.Holding(listing, [null], "a: b * c @ d + e ! f / g, h", cases: false)));
        Assert.Empty(_strategy.Holding(listing, ["cart"], "holds", cases: false));
        Assert.Empty(_strategy.Holding(listing, null, null, cases: false));
        Assert.Equal("a_ b _ c _ d _ e _ f _ g_ h", BoostTestShards.Normal(" a: b * c @ d + e ! f / g, h "));
        Assert.Equal("adds", BoostTestShards.Normal("&adds"));
    }

    /// <summary>
    /// A test case told to depend on another has that one run first wherever it runs, as the capture of a run of
    /// <c>shop/cart/holds</c> holds (<see cref="RunnerReportsTests"/>): a shard given the dependent reports a unit of
    /// another's, and the strategy says why, for its listing says no dependency. A report that names nothing it was not
    /// given, or names one that is not listed, says nothing; so does one that cannot be read, whose reading says it.
    /// </summary>
    [Fact]
    public async Task A_test_case_that_depends_on_another_has_it_run_in_its_shard_which_is_said()
    {
        var listing = await _strategy.ListAsync(Tests("units", Writing([])), TestContext.Current.CancellationToken);
        var tests = Tests("units|--log_level=test_suite");
        var run = _strategy.Give(tests, listing, [Unit("shop/cart/holds")], Shards.Next(tests)).Single();

        File.WriteAllText(run.Report!, ShardFixtures.Text("boost", "run-one-report.xml"));

        Assert.Equal(
            "it ran 1 test case(s) of other shards, which a test case it was given depends on: shop/adds. A listing of Boost.Test's says no test's dependencies, "
            + "so run the leg's tests without --shards",
            _strategy.Otherwise(tests, listing, run));

        foreach (var report in (string[])[
                     "<TestResult><TestSuite name=\"Master Test Suite\"><TestCase name=\"shop/cart/holds\" result=\"passed\"/></TestSuite></TestResult>",
                     "<TestResult><TestSuite name=\"Master Test Suite\"><TestCase name=\"shop/cart/holds\" result=\"skipped\"/><TestCase name=\"made/by/code\" result=\"passed\"/></TestSuite></TestResult>",
                 ])
        {
            File.WriteAllText(run.Report!, report);

            Assert.Null(_strategy.Otherwise(tests, listing, run));
        }

        File.Delete(run.Report!);

        Assert.Null(_strategy.Otherwise(tests, listing, run));
    }

    /// <inheritdoc/>
    /// <remarks>The program of the fixture lists itself as its capture shows, wherever its project is.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests("units", Writing([])), cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(BoostTestShards));

    private static TestUnit Unit(string path) => new(path, [new ListedTest(path, path)]) { Given = path };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Says what Boost.Test says of its listing: writes it where it is asked to, exits 0, and keeps the command's line with the listing's path taken out.</summary>
    private Answers Writing(List<string> asked)
        => new((command, _) =>
        {
            var list = command.Arguments.Single(argument => argument.StartsWith("--report_sink=", StringComparison.Ordinal))["--report_sink=".Length..];

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            File.WriteAllText(list, ShardFixtures.Text("boost", "list-content-sink.txt"));

            return new ShardAnswer(0, string.Empty, string.Empty);
        });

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
